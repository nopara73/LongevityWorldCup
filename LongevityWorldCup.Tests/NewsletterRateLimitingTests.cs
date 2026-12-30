using System.Net;
using System.Net.Http.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class NewsletterRateLimitingTests
{
    [Fact]
    public void SimultaneousRequestsCannotExceedFiveAcceptedAttempts()
    {
        var limiter = new NewsletterRateLimiter(new Clock());
        var accepted = 0;
        Parallel.For(0, 64, _ =>
        {
            if (limiter.TryAccept("203.0.113.1", "reader@example.test"))
                Interlocked.Increment(ref accepted);
        });
        Assert.Equal(5, accepted);
    }

    [Fact]
    public void AttemptsExpireIndividuallyAndRejectedRequestsDoNotExtendTheWindow()
    {
        var clock = new Clock();
        var limiter = new NewsletterRateLimiter(clock);
        bool TryRequest() => limiter.TryAccept("203.0.113.1", "reader@example.test");

        Assert.True(TryRequest());
        clock.Elapsed = TimeSpan.FromSeconds(30);
        for (var i = 0; i < 4; i++)
            Assert.True(TryRequest());

        clock.Elapsed = TimeSpan.FromSeconds(59);
        Assert.False(TryRequest());
        clock.Elapsed = TimeSpan.FromMinutes(1);
        Assert.True(TryRequest());
        Assert.False(TryRequest());
        clock.Elapsed = TimeSpan.FromSeconds(90);
        for (var i = 0; i < 4; i++)
            Assert.True(TryRequest());
        Assert.False(TryRequest());
    }

    [Fact]
    public async Task BothActionsShareOneLimitPerAddressAndClientBehindTheProxy()
    {
        var root = Directory.CreateTempSubdirectory("lwc-newsletter-");
        try
        {
            var webRoot = root.CreateSubdirectory("wwwroot");
            webRoot.CreateSubdirectory("athletes");
            await using var factory = new TestWebApplicationFactory(builder =>
            {
                builder.UseContentRoot(root.FullName);
                builder.UseWebRoot(webRoot.FullName);
            });
            factory.UseKestrel(0);
            using var client = factory.CreateClient();
            Assert.Equal(root.FullName, factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath);
            client.DefaultRequestHeaders.Add("CF-Connecting-IP", "203.0.113.1");
            const string email = "Reader@example.test";
            var path = Path.Combine(root.FullName, "AppData", "subscriptions.txt");

            for (var i = 0; i < 4; i++)
            {
                using var removal = await client.PostAsJsonAsync("/api/home/unsubscribe", new { email });
                removal.EnsureSuccessStatusCode();
            }
            using var signup = await client.PostAsJsonAsync("/api/home/subscribe", new { email });
            signup.EnsureSuccessStatusCode();

            using var blockedRemoval = await client.PostAsJsonAsync("/api/home/unsubscribe", new { email = "reader@example.test" });
            Assert.Equal(HttpStatusCode.BadRequest, blockedRemoval.StatusCode);
            Assert.Equal("Too many newsletter attempts. Please try again later.", await blockedRemoval.Content.ReadAsStringAsync());
            using var blockedSignup = await client.PostAsJsonAsync("/api/home/subscribe", new { email });
            Assert.Equal(HttpStatusCode.BadRequest, blockedSignup.StatusCode);
            Assert.Equal("Too many subscription attempts. Please try again later.", await blockedSignup.Content.ReadAsStringAsync());
            Assert.Equal([email], File.ReadAllLines(path));

            using var otherAddress = await client.PostAsJsonAsync("/api/home/subscribe", new { email = "other@example.test" });
            otherAddress.EnsureSuccessStatusCode();
            for (var i = 0; i < 5; i++)
            {
                using var example = await client.PostAsJsonAsync("/api/home/subscribe", new { email = $"sample-{i}@Example.COM" });
                Assert.Equal(i == 4 ? HttpStatusCode.TooManyRequests : HttpStatusCode.BadRequest, example.StatusCode);
                if (i == 4) Assert.True(example.Headers.RetryAfter?.Delta > TimeSpan.Zero);
            }
            using var otherClient = factory.CreateClient();
            otherClient.DefaultRequestHeaders.Add("CF-Connecting-IP", "203.0.113.2");
            using var allowed = await otherClient.PostAsJsonAsync("/api/home/unsubscribe", new { email });
            allowed.EnsureSuccessStatusCode();
            Assert.Equal(["other@example.test"], File.ReadAllLines(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
    }
}
