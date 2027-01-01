using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Http.Timeouts;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[Route("api/site-statistics")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class SiteStatisticsController(SiteStatisticsService statistics, AthleteDataService athletes, EventDataService events) : ControllerBase
{
    private readonly SiteStatisticsService _statistics = statistics;

    [HttpPost("event")]
    public async Task<IActionResult> RecordEvent([FromBody] SiteStatisticsEventRequest? request, CancellationToken ct)
    {
        // Check the raw beacon before it can create a session or affect first-touch attribution.
        if (request is null || IsDirectScript(Request.Headers) ||
            !SiteStatisticsService.IsBrowserSource(request.Source) ||
            !SiteStatisticsService.IsBrowserSource(request.FirstSource) ||
            (request.EventName is "site_page_viewed" or "calculator_used" or "application_started" &&
             !MatchesPageViewOrStart(request)) ||
            !IsPublishedRoute(request.Route) ||
            (request.LandingRoute != request.Route && !IsPublishedRoute(request.LandingRoute)))
            return NoContent();

        await _statistics.RecordClientEventAsync(request, HttpContext, ct).ConfigureAwait(false);
        return NoContent();
    }

    // Browser-only telemetry. A missing referrer alone is normal for privacy-conscious browsers.
    private static bool IsDirectScript(IHeaderDictionary headers)
    {
        if (headers.Referer.Count != 0) return false;
        var agent = headers.UserAgent.ToString();
        return agent.StartsWith("curl/", StringComparison.OrdinalIgnoreCase) ||
               agent.StartsWith("Wget/", StringComparison.OrdinalIgnoreCase) ||
               agent.StartsWith("python-requests/", StringComparison.OrdinalIgnoreCase) ||
               agent.StartsWith("Go-http-client/", StringComparison.OrdinalIgnoreCase);
    }

    // These beacons include first touch and elapsed time but no custom fields. Validate starts
    // before a bad event can take the session's one calculator use or application start.
    private static bool MatchesPageViewOrStart(SiteStatisticsEventRequest request)
    {
        if (request is not
            {
                Step: null, ErrorCode: null, Metadata: null or { Count: 0 },
                SessionId: { Length: > 0 and <= 64 }, Source: { Length: > 0 },
                DurationMs: >= 0, Route: not null, LandingRoute: not null, FirstSource: not null,
                DeviceClass: "desktop" or "mobile" or "tablet", BrowserFamily: "Chrome" or "Firefox" or "Edge" or "Safari" or "other"
            } || !request.SessionId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            return false;

        if (request.EventName == "site_page_viewed")
            return request is { Flow: "site", Component: "site", Outcome: "viewed" } && !request.Route.Contains('?');

        // Calculator entry-mode queries are projected into metadata by the server.
        return request.Outcome == "started" &&
            (request.EventName, request.Flow, request.Component, RouteCanonicalization.GetCanonicalPath(request.Route)) is
                ("calculator_used", "pheno", "calculator", "/pheno-age") or
                ("calculator_used", "bortz", "calculator", "/bortz-age") or
                ("application_started", "application", "application", "/apply");
    }

    // Match published documents, including historical aliases and archived athletes.
    // analyticsRoute redacts sensitive paths to "" and keeps calculator entry-mode queries.
    private bool IsPublishedRoute(string? route)
    {
        if (string.IsNullOrEmpty(route)) return true;
        if (!route.StartsWith('/') || route.Length > 1024 || route.Contains('#')) return false;
        var path = RouteCanonicalization.NormalizePath(route);
        if (RouteCanonicalization.TryGetPage(path, out _)) return true;
        if (path.Length > 160 || path.Split('/') is not ["", var section, { Length: > 0 } slug]) return false;

        return section switch
        {
            "athlete" => athletes.HasPublicProfile(AthleteSlug.Normalize(Uri.UnescapeDataString(slug))),
            "league" => SitemapService.PublicLeaguePaths.Contains(path),
            "flag" => athletes.TryResolvePublicFlag(slug, out _),
            "highlights" => events.PublicFeed.Highlights.ContainsKey(slug),
            _ => false
        };
    }

    [HttpGet("dashboard")]
    [EnableRateLimiting(PublicWorkLimits.Analytics)]
    public async Task<IActionResult> Dashboard([FromQuery] SiteStatisticsDashboardQuery query, CancellationToken ct)
    {
        var canViewEvents = User.IsInRole(InternalToolsController.Role);
        var data = await _statistics.GetDashboardAsync(query, ct, includeEvents: canViewEvents).ConfigureAwait(false);
        if (canViewEvents) return Ok(data);

        // Keep the public response an explicit allowlist, even if diagnostics gain new fields.
        return Ok(new { data.GeneratedAtUtc, data.Filters, data.TrafficSummary, data.AiReferrals, canViewEvents });
    }

    [HttpGet("dashboard/events")]
    [Authorize(Roles = InternalToolsController.Role)]
    [EnableRateLimiting(PublicWorkLimits.AnalyticsPages)]
    public async Task<IActionResult> DashboardEvents(
        [FromQuery] SiteStatisticsDashboardEventsPageQuery query,
        CancellationToken ct)
    {
        try
        {
            return Ok(await _statistics.GetDashboardEventsPageAsync(query, ct).ConfigureAwait(false));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid dashboard event window",
                Detail = ex.Message,
                Status = StatusCodes.Status400BadRequest
            });
        }
    }
}
