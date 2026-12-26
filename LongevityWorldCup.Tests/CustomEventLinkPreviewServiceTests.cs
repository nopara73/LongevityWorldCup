using System.Net;
using System.Text;
using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class CustomEventLinkPreviewServiceTests
{
    [Fact]
    public async Task StoryPreview_KeepsTheProvidedHeaderAndCopyWhenMediumMetadataIsUnavailable()
    {
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        var (service, youtube) = CreateService(handler);
        using var cleanup = youtube;
        var preview = await service.FetchAsync("https://nopara73.medium.com/crossfit-vs-hyrox-4d151061c611");
        Assert.NotNull(preview);
        Assert.Equal("CrossFit vs HYROX", preview.Title);
        Assert.Equal("What can Longevity World Cup learn from their growth?", preview.Description);
        Assert.Equal("nopara73.medium.com", preview.Domain);
        Assert.Equal("https://longevityworldcup.com/assets/social/crossfit-vs-hyrox.png", preview.Image);
        Assert.DoesNotContain("Rejuvenation", preview.Title);
    }

    [Fact]
    public async Task LinkedPagePreview_KeepsTheOriginalArtworkWhenTheMetadataProviderFails()
    {
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        var (service, youtube) = CreateService(handler);
        using var cleanup = youtube;
        var preview = await service.FetchAsync("https://longevityworldcup.com/rejuvenation-olympics");
        Assert.NotNull(preview);
        Assert.Equal("https://longevityworldcup.com/rejuvenation-olympics", preview.Url);
        Assert.Equal("https://longevityworldcup.com/assets/social/rejuvenation-olympics.png", preview.Image);
    }

    [Theory]
    [InlineData("https://example.com/post")]
    [InlineData("https://www.youtube.com/watch?list=abc")]
    public async Task FetchAsync_UsesMicrolinkMetadataForGenericExternalUrl(string url)
    {
        var handler = new RoutingHandler(request =>
        {
            Assert.Equal("api.microlink.io", request.RequestUri?.Host);
            return Json(HttpStatusCode.OK, """
                {
                  "data": {
                    "publisher": "Example",
                    "title": "Example title",
                    "description": "Example description",
                    "image": { "url": "https://example.com/card.jpg" }
                  }
                }
                """);
        });
        var (service, youtube) = CreateService(handler);
        using var cleanup = youtube;

        var preview = await service.FetchAsync(url);

        Assert.NotNull(preview);
        Assert.Equal(url, preview.Url);
        Assert.Equal("Example", preview.Domain);
        Assert.Equal("Example title", preview.Title);
        Assert.Equal("Example description", preview.Description);
        Assert.Equal("https://example.com/card.jpg", preview.Image);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task VideoPreview_UsesApprovedArtworkAlongsideTheYouTubeMetadata()
    {
        const string url = "https://www.youtube.com/watch?v=MOn4UzMVJkk";
        using var handler = new RoutingHandler(_ => Json(HttpStatusCode.OK, """{"title":"Talk","author_name":"RAADfest"}"""));
        var (service, youtube) = CreateService(handler);
        using var cleanup = youtube;

        var preview = await service.FetchAsync(url);

        Assert.NotNull(preview);
        Assert.Equal(url, preview.Url);
        Assert.Equal("Talk", preview.Title);
        Assert.Equal("RAADfest", preview.Description);
        Assert.Equal("https://longevityworldcup.com/assets/social/valerie-orsoni-raadfest-20261217-v2.png", preview.Image);
        Assert.Equal("www.youtube.com", Assert.Single(handler.Requests).Host);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("empty")]
    [InlineData("blank")]
    [InlineData("oversized")]
    public async Task UnusableMetadataPreservesTheLocalPreview(string failure)
    {
        using var handler = new RoutingHandler(_ => failure switch
        {
            "timeout" => throw new TaskCanceledException("Provider timed out."),
            "empty" => Json(HttpStatusCode.OK, """{"data":null}"""),
            "blank" => Json(HttpStatusCode.OK, """{"data":{"title":"  ","description":""}}"""),
            _ => Json(HttpStatusCode.OK, "{\"data\":{\"title\":\"" + new string('x', 300_000) + "\"}}")
        });
        var (service, youtube) = CreateService(handler);
        using var cleanup = youtube;

        var preview = await service.FetchAsync("https://longevityworldcup.com/rejuvenation-olympics");

        Assert.NotNull(preview);
        Assert.Equal("Coming from the Rejuvenation Olympics?", preview.Title);
        Assert.Equal("Keep competing at Longevity World Cup.", preview.Description);
        Assert.Equal("https://longevityworldcup.com/assets/social/rejuvenation-olympics.png", preview.Image);
    }

    [Fact]
    public async Task CredentialsAreNotForwardedToPreviewProviders()
    {
        using var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));
        var (service, youtube) = CreateService(handler);
        using var cleanup = youtube;

        Assert.Null(await service.FetchAsync("https://user:password@youtube.com/watch?v=k3Fr8YtH3hU"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task CallerCancellationStopsPreviewEvenWhenLocalArtworkExists()
    {
        using var cancellation = new CancellationTokenSource();
        using var handler = new RoutingHandler(_ =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        var (service, youtube) = CreateService(handler);
        using var cleanup = youtube;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.FetchAsync("https://longevityworldcup.com/rejuvenation-olympics", cancellation.Token));
    }

    [Fact]
    public async Task FetchAsync_UsesSharedYouTubeMetadataBeforeGenericProviders()
    {
        var handler = new RoutingHandler(request =>
        {
            if (request.RequestUri?.Host == "api.microlink.io")
            {
                return Json(HttpStatusCode.BadRequest, """
                    {
                      "status": "fail",
                      "code": "EPROXYNEEDED",
                      "message": "The request has not been processed."
                    }
                    """);
            }

            Assert.Equal("www.youtube.com", request.RequestUri?.Host);
            Assert.Equal("/oembed", request.RequestUri?.AbsolutePath);
            return Json(HttpStatusCode.OK, """
                {
                  "title": "Martin Helstáb, The Hungarian Athlete in 7th at the Longevity World Cup",
                  "author_name": "Longevity World Cup",
                  "provider_name": "YouTube",
                  "thumbnail_url": "https://i.ytimg.com/vi/k3Fr8YtH3hU/hqdefault.jpg"
                }
                """);
        });
        var (service, youtube) = CreateService(handler);
        using var cleanup = youtube;

        var preview = await service.FetchAsync("https://www.youtube.com/watch?v=k3Fr8YtH3hU");

        Assert.NotNull(preview);
        Assert.Equal("YouTube", preview.Domain);
        Assert.Equal("Martin Helstáb, The Hungarian Athlete in 7th at the Longevity World Cup", preview.Title);
        Assert.Equal("Longevity World Cup", preview.Description);
        Assert.Equal("https://i.ytimg.com/vi/k3Fr8YtH3hU/hqdefault.jpg", preview.Image);
        Assert.Single(handler.Requests);
    }

    private static (CustomEventLinkPreviewService, YouTubePreviewService) CreateService(HttpMessageHandler handler)
    {
        var factory = new StubHttpClientFactory(new HttpClient(handler));
        var youtube = new YouTubePreviewService(factory, NullLogger<YouTubePreviewService>.Instance);
        return (new CustomEventLinkPreviewService(factory,
            NullLogger<CustomEventLinkPreviewService>.Instance, youtube), youtube);
    }

    private static HttpResponseMessage Json(HttpStatusCode statusCode, string json)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond = respond;

        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null)
                Requests.Add(request.RequestUri);

            return Task.FromResult(_respond(request));
        }
    }
}
