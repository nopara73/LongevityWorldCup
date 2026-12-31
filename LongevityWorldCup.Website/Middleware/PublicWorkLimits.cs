using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

namespace LongevityWorldCup.Website.Middleware;

internal static class PublicWorkLimits
{
    internal const string Images = "share-images";
    internal const string Proofs = "proof-previews";
    internal const string Links = "link-previews";
    internal const string Newsletter = "newsletter";
    internal const string Status = "application-status";
    internal const string Analytics = "statistics-read";
    internal const string AnalyticsPages = "statistics-pages";
    internal const string Operator = "operator-access";
    internal static readonly TimeSpan OperatorWindow = TimeSpan.FromMinutes(1);

    internal static void Register(RateLimiterOptions options)
    {
        // One budget per type of work, even when callers change slugs, URLs or addresses.
        Add(Images, 60);
        Add(Proofs, 180);
        Add(Links, 30);
        Add(Newsletter, 12);
        Add(Status, 60);
        Add(Analytics, 30);
        // An operator's all-time export can already span more than 30 pages of 5,000 events.
        Add(AnalyticsPages, 120);
        // Sign-in and publishing share one rolling budget. A minute boundary
        // must not grant a second burst immediately after the first.
        options.AddPolicy(Operator, context =>
            RateLimitPartition.GetSlidingWindowLimiter(ClientIdentifier.From(context),
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 10, Window = OperatorWindow, SegmentsPerWindow = 60, QueueLimit = 0
                }));
        Add(YouTubePreviewService.RateLimitPolicy, 60);
        Add(BioageResultOgImageService.RateLimitPolicy, 60);
        options.AddPolicy(WebPushTransport.RateLimitPolicy, context => HttpMethods.IsPost(context.Request.Method)
            ? PerMinute(context, 10)
            : RateLimitPartition.GetNoLimiter("web-push-read"));

        void Add(string policy, int limit) => options.AddPolicy(policy, context => PerMinute(context, limit));
    }

    private static RateLimitPartition<string> PerMinute(HttpContext context, int limit)
        => RateLimitPartition.GetFixedWindowLimiter(ClientIdentifier.From(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        });

    // MCP initialization, discovery and tool calls all use the same URL.
    // Charge only work that needs live data, after the SDK has parsed the request.
    internal sealed class McpQueries : IDisposable
    {
        private readonly PartitionedRateLimiter<HttpContext> _limiter =
            PartitionedRateLimiter.Create<HttpContext, string>(context => PerMinute(context, 60));

        internal bool TryAcquire(HttpContext context)
        {
            using var lease = _limiter.AttemptAcquire(context);
            return lease.IsAcquired;
        }

        public void Dispose() => _limiter.Dispose();
    }
}
