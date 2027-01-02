using System.Net;
using System.Net.Http.Json;
using System.Text;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class PublicPostRateLimitingTests
{
    [Fact]
    public async Task BlockedMailboxesCannotSubmitOrRequestLinksButCanUnsubscribe()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        const string email = "visitor+signup@Maildrop.CC";
        const string wrapped = "Test <mailto:" + email + ".?subject=Test>";
        var requests = new (string path, object body, string error)[]
        {
            ("home/subscribe", new { email }, "Enter a deliverable email address."),
            ("longevitymaxxing/signup", new { email = wrapped, displayName = "Test", timeZoneId = "UTC" }, "Valid email is required."),
            ("longevitymaxxing/signup", new { email = "visitor@BwMyGa.com.", displayName = "Visitor", timeZoneId = "UTC" }, "Valid email is required."),
            ("longevitymaxxing/signup", new { email = "visitor@RipeLane.COM", displayName = "Visitor", timeZoneId = "UTC" }, "Valid email is required."),
            ("longevitymaxxing/signup", new { email = "Visitor <mailto:test@TanPony.COM.>", displayName = "Visitor", timeZoneId = "UTC" }, "Valid email is required."),
            ("longevitymaxxing/signup", new { email = "visitor@ReplyLoop.COM.", displayName = "Visitor", timeZoneId = "UTC" }, "Valid email is required."),
            ("longevitymaxxing/signup", new { email = "visitor@Gmeenramy.COM", displayName = "Visitor", timeZoneId = "UTC" }, "Valid email is required."),
            ("longevitymaxxing/resend", new { email = "test@YOPmail.com" }, "Valid email is required."),
            ("application/application", new { name = "Test", accountEmail = wrapped }, "Account email is invalid."),
            ("application/application", new { name = "Test", mediaContact = "mailto:test@MAILINATOR.com" }, "Media contact is invalid."),
            ("application/application", new { name = "Test", accountEmail = "test@sharklasers.com", biomarkers = Array.Empty<object>(), proofPics = Array.Empty<string>() }, "Account email is invalid."),
            ("longevitymaxxing/signup", new { email = "test@mailto.plus", displayName = "Visitor", timeZoneId = "UTC" }, "Valid email is required.")
        };
        foreach (var (path, body, error) in requests)
        {
            using var response = await client.PostAsJsonAsync("/api/" + path, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(error, await response.Content.ReadAsStringAsync());
        }
        using var unsubscribe = await client.PostAsJsonAsync("/api/home/unsubscribe", new { email });
        Assert.Equal(HttpStatusCode.OK, unsubscribe.StatusCode);
        Assert.True(SubmissionEmail.IsBlocked("visitor@maildrop\u3002cc"));
        Assert.True(SubmissionEmail.IsBlocked("visitor@mailnesia.com"));
        Assert.True(SubmissionEmail.IsBlocked("visitor@discardmail.com"));
        Assert.True(SubmissionEmail.IsBlocked("visitor@OoYnIb.Com."));
        Assert.True(SubmissionEmail.IsBlocked("test@leop-probe.io"));
        Assert.True(SubmissionEmail.IsBlocked("visitor@Robot-Mail.COM."));
        Assert.True(SubmissionEmail.IsBlocked("visitor@1secmail\u3002net"));
        Assert.True(SubmissionEmail.IsBlocked("visitor@10minutemail.com"));
        Assert.True(SubmissionEmail.IsBlocked("visitor@dropmail.me"));
        foreach (var address in new[]
        {
            "leop@example.test", "a82b47@privaterelay.appleid.com", "random.alias@private.icloud.com",
            "words.42@icloud.com", "alias@mozmail.com", "tag+signup@simplelogin.com",
            "alias@duck.com", "test@fastmail.com", "alias@addy.io", "user@proton.me",
            "visitor@private.robot-mail.com", "visitor@1secmail.net.example.test",
            "maildrop.cc@domain.test", "visitor@notmaildrop.cc", "visitor@maildrop.cc.example.test",
            "visitor@private.mailinator.com", "visitor@bücher.example",
            "visitor@discardmail.de", "visitor@spambog.de", "visitor@bwmyga.com.example.test",
            "visitor@private.ooynib.com", "visitor@ripelane.com.example.test", "visitor@leop-probe.io.example.test",
            "visitor@private.tanpony.com", "visitor@tanpony.com.example.test",
            "visitor@private.replyloop.com", "visitor@replyloop.com.example.test"
        })
            Assert.Equal(address, LongevitymaxxingChallengeService.NormalizeEmail(address));
    }

    [Fact]
    public async Task SubmissionBudgetsAreSeparateAndSignupSharesItsLimitWithResend()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        foreach (var (path, count) in new[]
        {
            ("application/application", 10), ("application/submission-report", 30),
            ("longevitymaxxing/signup", 8), ("longevitymaxxing/check-in", 30)
        })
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
    public async Task ChallengePausesOnlyRepeatedDisposableSignupsOrFailuresAcrossMultipleActions()
    {
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        using var factory = new TestWebApplicationFactory(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock)));
        async Task<int> Post(string ip, string path, string email = "visitor@example.com")
        {
            // A one-character name fails validation before any mail can be sent.
            var body = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
                email, displayName = "X", timeZoneId = "UTC", token = "expired", accessToken = "expired"
            });
            var result = await factory.Server.SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
                context.Request.Scheme = "https";
                context.Request.Host = new HostString("localhost");
                context.Request.Path = "/api/longevitymaxxing/" + path;
                context.Request.Method = "POST";
                context.Request.ContentType = "application/json";
                context.Request.ContentLength = body.Length;
                context.Request.Body = new MemoryStream(body);
            });
            if (result.Response.StatusCode == 429) Assert.NotEmpty(result.Response.Headers.RetryAfter.ToString());
            return result.Response.StatusCode;
        }

        const string first = "192.0.2.40", second = "192.0.2.41";
        foreach (var email in new[] { "one@guerrillamailblock.com", "two@sharklasers.com", "three@yopmail.com", "ONE@guerrillamailblock.com" })
            Assert.Equal(400, await Post(first, "signup", email));
        Assert.Equal(429, await Post(first, "signup", "Visitor <mailto:four@MAILDROP.CC>"));
        Assert.Equal(400, await Post(first, "signup"));
        Assert.Equal(400, await Post(second, "signup", "four@maildrop.cc"));

        for (var i = 0; i < 6; i++) Assert.Equal(401, await Post(second, "participant"));
        Assert.Equal(400, await Post(second, "signup"));
        Assert.Equal(401, await Post(second, "confirm"));
        Assert.Equal(429, await Post(second, "signup"));
        Assert.Equal(429, await Post(second, "check-in"));
        Assert.Equal(401, await Post(second, "participant"));
        Assert.Equal(400, await Post(first, "signup"));

        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(400, await Post(first, "signup", "four@maildrop.cc"));
        Assert.Equal(401, await Post(second, "check-in"));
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
        Assert.Equal(404, await Request("/AppData/subscriptions.txt"));
        Assert.Equal(429, await Request(submit, true));
        foreach (var path in new[] { "/api/application/submission-report",
                     "/api/home/subscribe", "/api/web-push/subscribe" })
            Assert.Equal(429, await Request(path, true));
        Assert.Equal(400, await Request("/api/home/unsubscribe", true));
        Assert.Equal(400, await Request("/api/web-push/unsubscribe", true));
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
