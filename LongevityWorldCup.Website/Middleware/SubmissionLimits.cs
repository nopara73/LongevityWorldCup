using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;

namespace LongevityWorldCup.Website.Middleware;

internal sealed class SubmissionLimits(RequestDelegate next, IMemoryCache cache, TimeProvider clock)
{
    internal const string AthleteSubmission = "athlete-submission";
    internal const string InterviewRequest = "interview-request";
    internal const string ClientReport = "submission-report";
    internal const string ChallengeLink = "challenge-link";
    internal const string ChallengePost = "challenge-post";

    internal static void Register(RateLimiterOptions options)
    {
        Add(AthleteSubmission, 10, TimeSpan.FromMinutes(10));
        Add(InterviewRequest, 6, TimeSpan.FromMinutes(10));
        Add(ClientReport, 30, TimeSpan.FromMinutes(1));
        Add(ChallengeLink, 8, TimeSpan.FromMinutes(10));
        Add(ChallengePost, 30, TimeSpan.FromMinutes(1));

        void Add(string name, int count, TimeSpan window) =>
            options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
                ClientIdentifier.From(context), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = count, Window = window, QueueLimit = 0
                }));
    }

    // Count only private server files. Crawling public URLs, discovering .well-known
    // resources and following broken links must never count against a visitor.
    internal static bool IsPrivateFile(PathString path) =>
        path.StartsWithSegments("/.git") || path.StartsWithSegments("/.env") || path.StartsWithSegments("/AppData") ||
        path.Equals("/web.config") || path.Equals("/config.json") || path.Equals("/runtime-config.json") ||
        path.Equals("/LongevityWorldCup.Website.dll") ||
        path.Equals("/appsettings.json") || path.Equals("/appsettings.Production.json");

    private static bool PauseAfterPrivateFileRequests(HttpContext context)
    {
        var policy = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        // Subscriptions share a limiter with removals. Always allow people to opt out.
        return policy is AthleteSubmission or InterviewRequest or ClientReport or ChallengeLink or ChallengePost ||
            context.Request.Path.StartsWithSegments("/api/home/subscribe") ||
            context.Request.Path.StartsWithSegments("/api/web-push/subscribe");
    }

    private readonly Lock _gate = new();

    public Task InvokeAsync(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (IsPrivateFile(context.Request.Path))
        {
            // Forwarded headers have already resolved the client. Onion visitors
            // share a loopback address, so never penalize the whole listener.
            if (address is not null && !IPAddress.IsLoopback(address))
            {
                lock (_gate)
                {
                    var key = (typeof(SubmissionLimits), address);
                    var attempts = cache.Get<int>(key) + 1;
                    cache.Set(key, attempts, TimeSpan.FromMinutes(10));
                    if (attempts >= 4)
                        cache.Set((typeof(SubmissionLimits), address, "pause"), clock.GetUtcNow().AddHours(1), TimeSpan.FromHours(1));
                }
            }
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            return Task.CompletedTask;
        }

        if (HttpMethods.IsPost(context.Request.Method) && address is not null && PauseAfterPrivateFileRequests(context) &&
            cache.TryGetValue((typeof(SubmissionLimits), address, "pause"), out DateTimeOffset until) &&
            until > clock.GetUtcNow())
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = Math.Ceiling((until - clock.GetUtcNow()).TotalSeconds).ToString(CultureInfo.InvariantCulture);
            return Task.CompletedTask;
        }
        return next(context);
    }
}
