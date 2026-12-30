using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;

namespace LongevityWorldCup.Website.Middleware;

// Only fixed, server-defined categories and counts reach the logs. In particular, do
// not include the target URI, raw tool name, credentials, form values or client IDs.
internal sealed class SecurityEvents(ILogger<SecurityEvents> log, TimeProvider clock) : IMiddleware, IDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly RateLimitKeys _keys = new();
    private readonly MemoryCache _groups = new(new MemoryCacheOptions { SizeLimit = 2048 });
    private readonly Lock _gate = new();

    private sealed class Group(DateTimeOffset until)
    {
        internal readonly DateTimeOffset Until = until;
        internal readonly HashSet<string> Sources = [];
        internal int Count;
        internal bool Reported;
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path;
        var operation = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        if (SubmissionLimits.IsPrivateFile(path)) operation = "private-file";
        else if (path.StartsWithSegments("/mcp")) operation = "mcp-transport";
        else if (path.StartsWithSegments("/api/application/application")) operation = "application";
        else if (path.StartsWithSegments("/api/application/submission-status")) operation = "submission-status";
        else if (path.StartsWithSegments("/api/application/payment-status")) operation = "payment-status";
        else if (path.StartsWithSegments("/api/longevitymaxxing")) operation ??= "challenge";
        else if (path.StartsWithSegments("/api/reddit/ifttt")) operation = "social-receipt";

        if (operation is not null || HttpMethods.IsPost(context.Request.Method))
        {
            context.Response.OnStarting(() =>
            {
                var status = context.Response.StatusCode;
                if (status == 429 || operation is not null &&
                    (status is 400 or 401 or 403 or 413 or 415 or 422 || status == 404 && operation == "private-file"))
                    Rejected(context, operation ?? "post", status);
                return Task.CompletedTask;
            });
        }
        await next(context);
    }

    // Same operation, rejection and client signature from multiple addresses is
    // evidence worth recording, never grounds for blocking a shared browser or proxy.
    internal void Rejected(HttpContext context, string operation, int code, string? rejectedResource = null)
    {
        var agent = context.Request.Headers.UserAgent.ToString();
        if (agent.Length > 512) agent = agent[..512];
        var signature = _keys.For(rejectedResource ?? agent);
        var source = _keys.For(ClientIdentifier.From(context));
        bool correlated;
        int count;
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            var key = (operation, code, signature);
            if (!_groups.TryGetValue(key, out Group? group) || group is null || group.Until <= now)
                group = _groups.Set(key, new Group(now + Window),
                    new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Window, Size = 1 });
            count = ++group.Count;
            if (group.Sources.Count < 3) group.Sources.Add(source);
            correlated = !group.Reported && group.Sources.Count >= 3 && count >= 5 &&
                (rejectedResource is not null || agent.Length > 0);
            if (correlated) group.Reported = true;
        }

        if (correlated)
            log.LogWarning("Repeated rejections across at least three clients. Operation={Operation} Code={Code} Count={Count}",
                operation, code, count);
        else if (count <= 3 || (count & (count - 1)) == 0)
            log.LogWarning("Request rejected. Operation={Operation} Code={Code} Count={Count}", operation, code, count);
    }

    public void Dispose() => _groups.Dispose();
}
