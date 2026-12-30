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
public sealed class SiteStatisticsController(SiteStatisticsService statistics) : ControllerBase
{
    private readonly SiteStatisticsService _statistics = statistics;

    [HttpPost("event")]
    public async Task<IActionResult> RecordEvent([FromBody] SiteStatisticsEventRequest? request, CancellationToken ct)
    {
        await _statistics.RecordClientEventAsync(request, HttpContext, ct).ConfigureAwait(false);
        return NoContent();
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
