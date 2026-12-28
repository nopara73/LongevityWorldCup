using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class PublicPostRateLimitingTests
{
    [Fact]
    public async Task SubmissionBudgetsAreSeparateAndSignupSharesItsLimitWithResend()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        foreach (var (path, count) in new[] { ("application/application", 10), ("longevitymaxxing/signup", 8), ("longevitymaxxing/check-in", 30) })
        {
            for (var i = 0; i <= count; i++)
            {
                var url = path.EndsWith("signup") && i % 2 == 0 ? "longevitymaxxing/resend" : path;
                using var response = await client.PostAsync("/api/" + url, new StringContent("{}", Encoding.UTF8, "application/json"));
                if (i < count) Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
                else
                {
                    Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
                    Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
                }
            }
        }
        using var status = await client.PostAsync("/api/application/submission-status", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, status.StatusCode);
    }

    [Fact]
    public async Task RepeatedPrivateFileRequestsPauseOnlyThatClientsSubmissionsAndKeepPublicPagesOpen()
    {
        using var factory = new TestWebApplicationFactory();
        async Task<int> Request(string path, bool submit = false, string ip = "192.0.2.30")
        {
            var result = await factory.Server.SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
                context.Request.Scheme = "https";
                context.Request.Host = new HostString("localhost");
                context.Request.Path = path;
                context.Request.Method = submit ? "POST" : "GET";
                if (submit) context.Request.ContentType = "application/json";
            });
            return result.Response.StatusCode;
        }

        const string submit = "/api/application/application";
        for (var i = 0; i < 5; i++) Assert.Equal(404, await Request("/missing-public-page"));
        Assert.Equal(400, await Request(submit, true));
        foreach (var path in new[] { "/.env", "/.git/config", "/appsettings.json" })
            Assert.Equal(404, await Request(path));
        Assert.Equal(400, await Request(submit, true));
        Assert.Equal(404, await Request("/.git/HEAD"));
        Assert.Equal(429, await Request(submit, true));
        Assert.Equal(200, await Request("/api/data/flags"));
        Assert.Equal(400, await Request(submit, true, "192.0.2.31"));
    }

    [Fact]
    public async Task PublicPostEndpointsAreRateLimitedPerClient()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        for (var i = 0; i < 120; i++)
        {
            using var response = await PostEmptyPhenoAgeRequest(client);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }

        using var limitedResponse = await PostEmptyPhenoAgeRequest(client);
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedResponse.StatusCode);
        Assert.True(limitedResponse.Headers.RetryAfter?.Delta > TimeSpan.Zero);
    }

    [Fact]
    public async Task NonPostRequestsAreNotRateLimitedByPublicPostLimiter()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        for (var i = 0; i < 125; i++)
        {
            using var response = await client.GetAsync("/api/data/flags");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task AnalyticsRateLimitPreservesTooManyRequestsStatusOverKestrel()
    {
        await using var app = await BrowserTestApp.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = app.BaseAddress
        };

        for (var i = 0; i < 240; i++)
        {
            using var response = await PostEmptyAnalyticsEvent(client);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }

        using var limitedResponse = await PostEmptyAnalyticsEvent(client);
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedResponse.StatusCode);
        Assert.True(limitedResponse.Headers.RetryAfter?.Delta > TimeSpan.Zero);
    }

    private static Task<HttpResponseMessage> PostEmptyPhenoAgeRequest(HttpClient client)
        => client.PostAsync(
            "/api/data/pheno-age",
            new StringContent("{}", Encoding.UTF8, "application/json"));

    private static Task<HttpResponseMessage> PostEmptyAnalyticsEvent(HttpClient client)
        => client.PostAsync(
            "/api/site-statistics/event",
            new StringContent("{}", Encoding.UTF8, "application/json"));
}
