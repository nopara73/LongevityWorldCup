using System.Globalization;
using System.Net;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;

namespace LongevityWorldCup.Website.Middleware;

// Apply after binding so we never buffer a second copy of a request or inspect uploaded files.
internal sealed class ChallengeSubmissionLimits(IMemoryCache cache, TimeProvider clock) : IAsyncActionFilter
{
    private sealed class Window(DateTimeOffset until)
    {
        internal readonly DateTimeOffset Until = until;
        internal readonly HashSet<int> Mailboxes = [];
        internal readonly HashSet<string> FailedRoutes = [];
        internal int Failures;
    }

    private readonly Lock _gate = new();

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var ip = http.Connection.RemoteIpAddress;
        // Tor users share a single listener. Do not give one visitor the power to pause the others.
        if (ip is null || IPAddress.IsLoopback(ip) || !HttpMethods.IsPost(http.Request.Method))
        {
            await next();
            return;
        }

        var signup = context.ActionArguments.Values.OfType<LongevitymaxxingSignupRequest>().FirstOrDefault();
        var post = http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == SubmissionLimits.ChallengePost;
        if ((signup is not null || post) && RetryAfter(ip, signup?.Email) is int seconds)
        {
            http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            context.Result = new StatusCodeResult(StatusCodes.Status429TooManyRequests);
            return;
        }

        var result = await next();
        if (result.Result is UnauthorizedObjectResult or UnauthorizedResult)
        {
            lock (_gate)
            {
                var window = Current(ip);
                window.Failures++;
                window.FailedRoutes.Add(context.ActionDescriptor.Id);
            }
        }
    }

    private int? RetryAfter(IPAddress ip, string? email)
    {
        int? mailbox = null;
        if (email is not null)
        {
            try { email = LongevitymaxxingChallengeService.NormalizeEmail(email); }
            catch (InvalidOperationException) { return null; } // Let the form report the invalid address.
            if (email.EndsWith("@guerrillamailblock.com", StringComparison.OrdinalIgnoreCase) ||
                email.EndsWith("@maildrop.cc", StringComparison.OrdinalIgnoreCase))
                mailbox = StringComparer.OrdinalIgnoreCase.GetHashCode(email);
        }

        lock (_gate)
        {
            var key = (typeof(ChallengeSubmissionLimits), ip);
            if (!mailbox.HasValue && !cache.TryGetValue(key, out _)) return null;
            var window = Current(ip);
            var paused = window.Failures >= 6 && window.FailedRoutes.Count >= 2;
            if (!paused && mailbox is int id && !window.Mailboxes.Contains(id))
            {
                if (window.Mailboxes.Count >= 3) paused = true;
                else window.Mailboxes.Add(id);
            }
            return paused ? Math.Max(1, (int)Math.Ceiling((window.Until - clock.GetUtcNow()).TotalSeconds)) : null;
        }
    }

    private Window Current(IPAddress ip)
    {
        var key = (typeof(ChallengeSubmissionLimits), ip);
        var now = clock.GetUtcNow();
        if (cache.Get<Window>(key) is { } current && current.Until > now) return current;
        var duration = TimeSpan.FromMinutes(10);
        return cache.Set(key, new Window(now + duration), duration);
    }
}
