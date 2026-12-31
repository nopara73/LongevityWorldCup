using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class BitcoinDataServiceTests
{
    [Fact]
    public async Task ConcurrentPrizeRequestsShareEachRefreshEvenWhenTheFirstVisitorLeaves()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(request => request.RequestUri!.Host switch
        {
            "api.coingecko.com" => JsonResponse("""{"bitcoin":{"usd":70000}}"""),
            "blockchain.info" => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
            "api.blockcypher.com" => JsonResponse("""{"balance":9000}"""),
            _ => throw new InvalidOperationException()
        }, _ => release.Task);
        var service = CreateService(handler);
        using var visitor = new CancellationTokenSource();
        var first = service.GetBtcUsdAsync(visitor.Token);
        var prices = Enumerable.Range(0, 8).Select(_ => service.GetBtcUsdAsync()).ToArray();
        var balances = Enumerable.Range(0, 8).Select(_ => service.GetTotalReceivedSatoshisAsync()).ToArray();

        visitor.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Contains(handler.Requests, url => url.Contains("/q/addressbalance/"));
        release.SetResult();

        Assert.All(await Task.WhenAll(prices), price => Assert.Equal(70000m, price));
        Assert.All(await Task.WhenAll(balances), balance => Assert.Equal(9000L, balance));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task InvalidPrimaryValuesUseTheFallbackAndAZeroBalanceIsCacheable()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v3/simple/price" => JsonResponse("""{"bitcoin":{"usd":0}}"""),
            "/ticker" => JsonResponse("""{"USD":{"last":64000}}"""),
            var path when path.StartsWith("/q/addressbalance/") => TextResponse("-1"),
            var path when path.EndsWith("/balance") => JsonResponse("""{"balance":0}"""),
            _ => throw new InvalidOperationException()
        });
        var service = CreateService(handler);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            Assert.Equal(64000m, await service.GetBtcUsdAsync());
            Assert.Equal(0L, await service.GetTotalReceivedSatoshisAsync());
        }
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task FailedRefreshIsSharedAndTheNextRequestCanRetry()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered = false;
        var handler = new RecordingHandler(request => request.RequestUri!.Host == "blockchain.info"
            ? TextResponse(recovered ? "4000" : "unavailable")
            : JsonResponse("""{"balance":-1}"""), _ => release.Task);
        var service = CreateService(handler);
        var first = service.GetTotalReceivedSatoshisAsync();
        var second = service.GetTotalReceivedSatoshisAsync();
        release.SetResult();

        Assert.Null(await first);
        Assert.Null(await second);
        Assert.Equal(2, handler.Requests.Count);
        recovered = true;
        Assert.Equal(4000L, await service.GetTotalReceivedSatoshisAsync());
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task StalledPrimaryLeavesTimeForTheFallbackBeforeTheBrowserDeadline()
    {
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(_ => JsonResponse("""{"USD":{"last":54000}}"""),
            request => request.RequestUri!.Host == "api.coingecko.com" ? stalled.Task : Task.CompletedTask);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        Assert.Equal(54000m, await CreateService(handler).GetBtcUsdAsync(deadline.Token));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task GetBtcUsdAsync_UsesPrimaryPriceApiAndCachesResult()
    {
        var handler = new RecordingHandler(request => request.RequestUri?.Host switch
        {
            "api.coingecko.com" when !request.Headers.UserAgent.ToString().Contains("LongevityWorldCup") =>
                new HttpResponseMessage(HttpStatusCode.Forbidden),
            "api.coingecko.com" => JsonResponse("""{"bitcoin":{"usd":65432.10}}"""),
            _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
        });
        var service = CreateService(handler);

        var first = await service.GetBtcUsdAsync();
        var second = await service.GetBtcUsdAsync();

        Assert.Equal(65432.10m, first);
        Assert.Equal(first, second);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.coingecko.com/api/v3/simple/price?ids=bitcoin&vs_currencies=usd", request);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBtcUsdAsync_FallsBackToBlockchainTickerWhenPrimaryFails(bool timedOut)
    {
        var handler = new RecordingHandler(request => request.RequestUri?.Host switch
        {
            "api.coingecko.com" when timedOut => throw new TaskCanceledException("Provider timed out"),
            "api.coingecko.com" => new HttpResponseMessage(HttpStatusCode.BadGateway),
            "blockchain.info" => JsonResponse("""{"USD":{"last":54321.98}}"""),
            _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
        });
        var service = CreateService(handler);

        var result = await service.GetBtcUsdAsync();

        Assert.Equal(54321.98m, result);
        Assert.Equal(
            [
                "https://api.coingecko.com/api/v3/simple/price?ids=bitcoin&vs_currencies=usd",
                "https://blockchain.info/ticker"
            ],
            handler.Requests);
    }

    [Fact]
    public async Task PrizeEndpoints_ReturnUncached503WhenBothProvidersFailThenRecover()
    {
        var recovered = false;
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v3/simple/price" => recovered
                ? JsonResponse("""{"bitcoin":{"usd":65000}}""")
                : new HttpResponseMessage(HttpStatusCode.Forbidden),
            var path when path.StartsWith("/q/addressbalance/") => TextResponse(recovered ? "0" : "unavailable"),
            _ => throw new TaskCanceledException("Fallback timed out")
        });
        await using var app = new TestWebApplicationFactory(builder => builder.UseEnvironment("Production")
            .ConfigureTestServices(services => services.AddSingleton<IHttpClientFactory>(new StaticHttpClientFactory(handler))));
        using var client = app.CreateClient();

        foreach (var path in new[] { "/api/bitcoin/btcusd", "/api/bitcoin/total-received" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.NotNull(response.Headers.RetryAfter);
        }
        Assert.Equal(4, handler.Requests.Count);

        recovered = true;
        var price = await client.GetFromJsonAsync<JsonElement>("/api/bitcoin/btcusd");
        var balance = await client.GetFromJsonAsync<JsonElement>("/api/bitcoin/total-received");
        Assert.Equal(65000m, price.GetProperty("btcToUsdRate").GetDecimal());
        Assert.Equal(0L, balance.GetProperty("totalReceivedSatoshis").GetInt64());
    }

    [Fact]
    public async Task GetTotalReceivedSatoshisAsync_UsesPrimaryBalanceApiAndCachesResult()
    {
        var handler = new RecordingHandler(request => request.RequestUri?.Host switch
        {
            "blockchain.info" => TextResponse("123456789"),
            _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
        });
        var service = CreateService(handler);

        var first = await service.GetTotalReceivedSatoshisAsync();
        var second = await service.GetTotalReceivedSatoshisAsync();

        Assert.Equal(123456789L, first);
        Assert.Equal(first, second);
        var request = Assert.Single(handler.Requests);
        Assert.StartsWith("https://blockchain.info/q/addressbalance/", request, StringComparison.Ordinal);
        Assert.EndsWith("?confirmations=3", request, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetTotalReceivedSatoshisAsync_FallsBackToBlockCypherBalance()
    {
        var handler = new RecordingHandler(request => request.RequestUri?.Host switch
        {
            "blockchain.info" => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
            "api.blockcypher.com" => JsonResponse("""{"balance":987654321}"""),
            _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
        });
        var service = CreateService(handler);

        var result = await service.GetTotalReceivedSatoshisAsync();

        Assert.Equal(987654321L, result);
        Assert.Equal(2, handler.Requests.Count);
        Assert.StartsWith(
            "https://api.blockcypher.com/v1/btc/main/addrs/",
            handler.Requests[1],
            StringComparison.Ordinal);
        Assert.EndsWith("/balance?confirmations=3", handler.Requests[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task DonationPoll_UsesFallbackConfirmationsAndPreservesTheReceiptInstantWhenHeightIsUnavailable()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/q/getblockcount" => TextResponse("unavailable"),
            var path when path.StartsWith("/rawaddr/", StringComparison.Ordinal) => JsonResponse("""{"txs":[]}"""),
            var path when path.EndsWith("/full", StringComparison.Ordinal) => JsonResponse($$"""
                {"txs":[{"hash":"abc","confirmations":3,"received":"2026-09-14T08:30:00-04:00",
                  "outputs":[{"addresses":["{{request.RequestUri.Segments[^2].TrimEnd('/')}}"],"value":4000}]}]}
                """),
            _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
        });
        var service = CreateService(handler, fixture.Events);

        Assert.Equal(1, await service.CheckDonationAddressAndCreateEventsAsync());
        var donation = Assert.Single(fixture.Events.GetEvents(type: EventType.DonationReceived));
        Assert.Equal("tx[abc] sats[4000]", donation.Text);
        Assert.Equal(new DateTime(2026, 9, 14, 12, 30, 0, DateTimeKind.Utc), donation.OccurredAtUtc);
    }

    [Fact]
    public async Task DonationPoll_OnlyAnnouncesANewTransactionOnceAcrossProviders()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var fallback = false;
        var handler = new RecordingHandler(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/q/getblockcount") return TextResponse(fallback ? "unavailable" : "200");
            if (uri.AbsolutePath.StartsWith("/rawaddr/", StringComparison.Ordinal))
            {
                var address = uri.Segments[^1];
                return JsonResponse($$"""
                    {"txs":[
                      {"hash":"abc","time":1700000000,"block_height":198,
                       "out":[{"addr":"{{address}}","value":1000},{"addr":"other","value":50},{"addr":"{{address}}","value":2000}]},
                      {"hash":"def","time":1700000050,"block_height":199,"out":[{"addr":"{{address}}","value":10}]}
                    ]}
                    """);
            }
            var destination = uri.Segments[^2].TrimEnd('/');
            return JsonResponse($$"""
                {"txs":[{"hash":"ABC","received":"2023-11-14T22:13:22Z","confirmations":4,
                  "outputs":[{"addresses":["{{destination}}"],"value":1000}]}]}
                """);
        });
        var service = CreateService(handler, fixture.Events);
        Assert.Equal(1, await service.CheckDonationAddressAndCreateEventsAsync());
        var first = Assert.Single(fixture.Events.GetEvents(type: EventType.DonationReceived));
        Assert.Equal("tx[abc] sats[3000]", first.Text);
        var repeated = await service.CheckDonationAddressAndCreateEventsAsync();

        fallback = true;
        var alternative = await service.CheckDonationAddressAndCreateEventsAsync();

        Assert.Equal(first, Assert.Single(fixture.Events.GetEvents(type: EventType.DonationReceived)));
        Assert.Equal(0, repeated);
        Assert.Equal(0, alternative);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DonationPoll_IgnoresIncompleteEntriesWithoutLosingValidReceipts(bool fallback)
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var handler = new RecordingHandler(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/q/getblockcount") return TextResponse(fallback ? "unavailable" : "500");
            if (uri.AbsolutePath.EndsWith("/full", StringComparison.Ordinal))
            {
                var address = uri.Segments[^2].TrimEnd('/');
                return JsonResponse($$"""
                    {"txs":[
                      {"hash":"def","confirmations":8,"outputs":[{"addresses":["{{address}}"],"value":6000}]},
                      {"hash":"feed","vout_sz":1,"confirmations":3,"received":"invalid","confirmed":"2026-02-20T07:52:11Z",
                       "outputs":[{"addresses":["{{address}}"],"value":4000}]},
                      {"hash":"bad","confirmations":4,"received":"07:52:12",
                       "outputs":[{"addresses":["{{address}}"],"value":5000}]},
                      {"hash":"ace","confirmations":5,"received":"2026-02-21T09:10:11Z","next_outputs":"/more",
                       "outputs":[{"addresses":["{{address}}"],"value":1000}]},
                      {"hash":"dad","confirmations":4,"received":"2026-02-20T07:52:12Z",
                       "outputs":[{"addresses":["{{address}}"],"value":4000},{"addresses":["{{address}}"],"value":null}]}
                    ]}
                    """);
            }
            var destination = uri.Segments[^1];
            return JsonResponse($$"""
                {"txs":[
                  {"hash":"abc","block_height":495,"out":[{"addr":"{{destination}}","value":6000}]},
                  {"hash":"feed","vout_sz":1,"time":1700000000,"block_height":498,"out":[{"addr":"{{destination}}","value":4000}]},
                  {"hash":"ace","time":1700000000,"block_height":498,"vout_sz":2,
                   "out":[{"addr":"{{destination}}","value":1000}]},
                  {"hash":"dad","time":1700000001,"block_height":498,
                   "out":[{"addr":"{{destination}}","value":4000},{"addr":"{{destination}}","value":"unknown"}]}
                ]}
                """);
        });
        var service = CreateService(handler, fixture.Events);

        Assert.Equal(1, await service.CheckDonationAddressAndCreateEventsAsync());

        var donation = Assert.Single(fixture.Events.GetEvents(type: EventType.DonationReceived));
        Assert.Equal("tx[feed] sats[4000]", donation.Text);
        var timestamp = fallback ? new DateTime(2026, 2, 20, 7, 52, 11, DateTimeKind.Utc)
            : DateTimeOffset.FromUnixTimeSeconds(1700000000).UtcDateTime;
        Assert.Equal(timestamp, donation.OccurredAtUtc);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DonationPoll_PropagatesCallerCancellation()
    {
        using var stop = new CancellationTokenSource();
        var handler = new RecordingHandler(_ =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService(handler).CheckDonationAddressAndCreateEventsAsync(stop.Token));
        Assert.Single(handler.Requests);
    }

    private static BitcoinDataService CreateService(RecordingHandler handler, EventDataService? events = null)
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        return new BitcoinDataService(
            new StaticHttpClientFactory(handler),
            cache,
            events!,
            NullLogger<BitcoinDataService>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json)
        };

    private static HttpResponseMessage TextResponse(string text)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(text)
        };

    private sealed class StaticHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory,
        Func<HttpRequestMessage, Task>? pause = null) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
                Requests.Add(request.RequestUri?.AbsoluteUri ?? string.Empty);
            if (pause is not null)
                await pause(request).WaitAsync(cancellationToken);
            return responseFactory(request);
        }
    }
}
