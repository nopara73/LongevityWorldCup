using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using LongevityWorldCup.Website.Middleware;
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
        => Ok(await _statistics.GetDashboardAsync(query, ct).ConfigureAwait(false));

    [HttpGet("dashboard/events")]
    [EnableRateLimiting(PublicWorkLimits.Analytics)]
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
