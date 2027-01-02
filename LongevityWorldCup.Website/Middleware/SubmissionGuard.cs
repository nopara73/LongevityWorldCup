using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;

namespace LongevityWorldCup.Website.Middleware;

// Tickets are spent before MVC reads a body. Idempotency keys still belong to the
// underlying operation, so a retry with a new ticket can recover the same receipt.
internal sealed class SubmissionGuard(IDataProtectionProvider protection, TimeProvider clock) : IMiddleware, IDisposable
{
    internal const string IssuePath = "/api/submission-ticket";
    private const string BrowserCookie = "LwcFormBrowser";
    private static readonly HashSet<string> Forms = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/home/subscribe", "/api/labs/submit", "/api/application/application",
        "/api/longevitymaxxing/signup", "/api/longevitymaxxing/resend", "/api/longevitymaxxing/edit",
        "/api/longevitymaxxing/profile-picture", "/api/longevitymaxxing/check-in",
        "/api/longevitymaxxing/discussion/post/edit", "/api/longevitymaxxing/discussion/replies",
        "/api/longevitymaxxing/discussion/replies/edit"
    };
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 32768 });
    private readonly Lock _gate = new();
    private readonly HashSet<string> _operatorAttempts = new(StringComparer.Ordinal);
    private readonly IDataProtector _cooldown = protection.CreateProtector("Lwc.SubmissionCooldown.v1");
    private sealed record Ticket(string Token, DateTimeOffset Until);
    private sealed record Question(string Answer, DateTimeOffset Until);
    private sealed record Failures(int Count, DateTimeOffset Until, DateTimeOffset Retry);
    internal bool RequireTickets { get; init; } = true;

    private void Keep(object key, object value, TimeSpan duration) =>
        _cache.Set(key, value, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = duration });

    private static CookieOptions Cookie(HttpContext http, TimeSpan duration) => new()
    {
        Path = "/", Secure = http.Request.IsHttps, HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = duration
    };

    private static string? Browser(HttpContext http) =>
        http.Request.Cookies[BrowserCookie] is { Length: 32 } id && Guid.TryParseExact(id, "N", out _) ? id : null;

    private static string? Source(HttpContext http, bool op)
    {
        if (op) return ClientIdentifier.From(http);
        var address = ClientIdentifier.Address(http);
        if (address is not null && !IPAddress.IsLoopback(address)) return address.ToString();
        // Local checks can also arrive over loopback. Keep public form budgets per browser.
        return Browser(http);
    }

    private Failures? Recent(string? source, bool op) =>
        source is not null && _cache.Get<Failures>((source, op)) is { } state && state.Until > clock.GetUtcNow() ? state : null;

    private static string CookieName(bool op) => op ? "LwcOperatorWait" : "LwcFormWait";

    private bool Paused(HttpContext http, bool op)
    {
        var now = clock.GetUtcNow();
        var retry = Recent(Source(http, op), op)?.Retry ?? DateTimeOffset.MinValue;
        if (http.Request.Cookies[CookieName(op)] is { Length: > 0 and < 512 } token)
        {
            try
            {
                var ticks = _cooldown.CreateProtector(CookieName(op)).Unprotect(token);
                if (long.TryParse(ticks, CultureInfo.InvariantCulture, out var value) && value > retry.UtcTicks)
                    retry = new DateTimeOffset(value, TimeSpan.Zero);
            }
            catch (CryptographicException) { } // An invalid cookie cannot clear the server deadline.
        }
        if (retry <= now) return false;
        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.Headers.RetryAfter = Math.Ceiling((retry - now).TotalSeconds).ToString(CultureInfo.InvariantCulture);
        http.Response.Headers.CacheControl = "no-store";
        return true;
    }

    private void Failed(HttpContext http, bool op)
    {
        var source = Source(http, op);
        if (source is null) return;
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            var prior = Recent(source, op);
            if (prior?.Retry > now) return;
            var count = (prior?.Count ?? 0) + 1;
            // Operator failures double from 5 seconds to 15 minutes. Only a new
            // failed check moves the one-hour expiry. Early retries never do.
            var wait = op ? Math.Min(900, 5 << Math.Min(8, count - 1))
                : count < 3 ? 0 : Math.Min(300, 15 << Math.Min(5, count - 3));
            var until = op ? now.AddHours(1) : prior?.Until ?? now.AddMinutes(10);
            var retry = now.AddSeconds(wait);
            if (retry > until) until = retry;
            Keep((source, op), new Failures(count, until, retry), until - now);
            if (wait == 0) return;
            var token = _cooldown.CreateProtector(CookieName(op)).Protect(retry.UtcTicks.ToString(CultureInfo.InvariantCulture));
            http.Response.Cookies.Append(CookieName(op), token, Cookie(http, TimeSpan.FromSeconds(wait)));
            http.Response.Headers.RetryAfter = wait.ToString(CultureInfo.InvariantCulture);
        }
    }

    internal IResult Issue(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        var headers = http.Request.Headers;
        var form = headers["X-Lwc-Form"].ToString().ToLowerInvariant();
        if (!Forms.Contains(form) || headers["Sec-Fetch-Site"] is { Count: > 0 } site && site != "same-origin")
            return Results.BadRequest();
        if (Paused(http, false)) return Results.StatusCode(429);
        var browser = Browser(http);
        if (browser is null)
        {
            browser = Guid.NewGuid().ToString("N");
            http.Response.Cookies.Append(BrowserCookie, browser, Cookie(http, TimeSpan.FromHours(2)));
        }

        var now = clock.GetUtcNow();
        var key = (browser, form);
        lock (_gate)
        {
            _cache.Remove(key);
            var questionKey = (browser, form, "question");
            var previous = _cache.Get<Question>(questionKey);
            _cache.Remove(questionKey);
            var answer = headers["X-Lwc-Answer"].ToString();
            if (Recent(Source(http, false), false)?.Count >= 2 && !IsQuiet(http) &&
                (previous is null || previous.Until <= now || previous.Answer != answer))
            {
                if (answer.Length != 0) { Failed(http, false); return Results.BadRequest(); }
                var a = RandomNumberGenerator.GetInt32(10, 50);
                var b = RandomNumberGenerator.GetInt32(1, 10);
                Keep(questionKey, new Question((a + b).ToString(CultureInfo.InvariantCulture), now.AddMinutes(2)), TimeSpan.FromMinutes(2));
                return Results.Ok(new { question = $"{a} + {b}" });
            }
            var ticket = new Ticket(Guid.NewGuid().ToString("N"), now.AddSeconds(90));
            Keep(key, ticket, TimeSpan.FromSeconds(90));
            return Results.Ok(new { ticket = ticket.Token });
        }
    }

    private bool Spend(HttpContext http, string form)
    {
        if (Browser(http) is not { } browser) return false;
        var key = (browser, form);
        lock (_gate)
        {
            if (_cache.Get<Ticket>(key) is not { } ticket || ticket.Until <= clock.GetUtcNow() ||
                ticket.Token != http.Request.Headers["X-Lwc-Ticket"].ToString()) return false;
            _cache.Remove(key);
        }

        // Both Challenge link forms already send a stable ID on each retry. Without
        // it the mailer skips its in-flight check and the stored delivery receipt.
        if (form is "/api/longevitymaxxing/signup" or "/api/longevitymaxxing/resend")
            return Guid.TryParse(http.Request.Headers["Idempotency-Key"].ToString(), out var id) && id != Guid.Empty;
        return true;
    }

    internal bool IsQuiet(HttpContext http) => Browser(http) is { } browser &&
        _cache.Get<DateTimeOffset>((browser, "quiet")) > clock.GetUtcNow();

    internal bool ConfirmRepeat(HttpContext http, string address)
    {
        if (Browser(http) is not { } browser) return false;
        lock (_gate)
        {
            var key = (browser, "mailbox");
            var now = clock.GetUtcNow();
            var previous = _cache.Get<(int Hash, DateTimeOffset Until)>(key);
            // A transport retry must not establish a second independent signal.
            var id = http.Request.Headers["Idempotency-Key"].ToString();
            var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(address + "|" + id);
            if (previous.Until <= now || (id.Length > 0 && previous.Hash == hash))
            {
                Keep(key, (hash, now.AddMinutes(10)), TimeSpan.FromMinutes(10));
                return false;
            }
            Keep((browser, "quiet"), now.AddMinutes(30), TimeSpan.FromMinutes(30));
            return true;
        }
    }

    private async Task OperatorAttempt(HttpContext http, RequestDelegate next)
    {
        // Both sign-in and direct publishing verify the same secret. Admit
        // one check per address, so a burst cannot race the first failure.
        var source = ClientIdentifier.From(http);
        lock (_gate)
        {
            if (!_operatorAttempts.Add(source))
            {
                http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                http.Response.Headers.RetryAfter = "1";
                return;
            }
        }
        // The caller can retry as soon as it receives the headers. Record
        // the result and release the address together, even for empty bodies.
        var finished = false;
        void Finish(bool recordResult)
        {
            lock (_gate)
            {
                if (finished) return;
                finished = true;
                _operatorAttempts.Remove(source);
                if (!recordResult) return;
                if (http.Response.StatusCode is 401 or 403) Failed(http, true);
                else if (http.Response.StatusCode is >= 200 and < 300) _cache.Remove((source, true));
            }
        }
        try
        {
            if (Paused(http, true)) return;
            http.Response.OnStarting(() =>
            {
                Finish(true);
                return Task.CompletedTask;
            });
            await next(http);
            Finish(true);
        }
        finally
        {
            Finish(false);
        }
    }

    public async Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        if (!HttpMethods.IsPost(http.Request.Method)) { await next(http); return; }
        if (http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == PublicWorkLimits.Operator)
        {
            await OperatorAttempt(http, next);
            return;
        }
        var path = http.Request.Path.Value!.TrimEnd('/').ToLowerInvariant();
        if (IsQuiet(http) && QuietSubmission.Result(path) is { } finish)
        {
            http.Response.Headers.CacheControl = "no-store";
            await finish.ExecuteAsync(http);
            return;
        }
        if (!RequireTickets || !Forms.Contains(path)) { await next(http); return; }
        if (Paused(http, false)) return;
        if (!Spend(http, path))
        {
            Failed(http, false);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            await http.Response.WriteAsJsonAsync(new { message = "Please refresh the page and try again." });
            return;
        }
        http.Items[typeof(SubmissionGuard)] = true;
        http.Response.OnStarting(() =>
        {
            var status = http.Response.StatusCode;
            if (status is 401 or 403 || status == 400 && http.Items.ContainsKey(typeof(QuietSubmission)))
                Failed(http, false);
            return Task.CompletedTask;
        });
        await next(http);
    }

    public void Dispose() => _cache.Dispose();
}
