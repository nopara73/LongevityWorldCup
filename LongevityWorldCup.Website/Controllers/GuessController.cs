using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace LongevityWorldCup.Website.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
    public class GuessController(
        AthleteDataService svc,
        CrowdAgeGuessRateLimiter crowdAgeGuessRateLimiter,
        CrowdAgeTickets tickets,
        ILogger<GuessController> logger) : Controller
    {
        private readonly AthleteDataService _svc = svc;
        private readonly CrowdAgeGuessRateLimiter _crowdAgeGuessRateLimiter = crowdAgeGuessRateLimiter;
        private readonly ILogger<GuessController> _logger = logger;

        [HttpPost("ticket")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public IActionResult IssueTicket([FromQuery] string athleteName, [FromQuery] string profileImageId)
        {
            var key = athleteName.Replace('-', '_');
            if (!IsSha256Hex(profileImageId)) return BadRequest();
            if (!_svc.TryGetProfileImageId(key, out var current) ||
                !string.Equals(current, profileImageId, StringComparison.OrdinalIgnoreCase))
                return ProfileImageChanged();
            return Ok(new { Ticket = tickets.Issue(HttpContext, key, current) });
        }

        [HttpPost("athlete-age")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public IActionResult PostAthleteAgeGuess(
            [FromQuery] string athleteName,
            [FromQuery] int ageGuess,
            [FromQuery] string? profileImageId,
            [FromHeader(Name = "Idempotency-Key")] Guid? submissionId = null)
        {
            // normalize incoming name (hyphens → underscores)
            var key = athleteName.Replace('-', '_');
            var actualAge = _svc.GetActualAge(key);
            if (actualAge <= 0)
            {
                return NotFound(new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Athlete not found."
                });
            }

            if (!IsSha256Hex(profileImageId))
            {
                return BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "A valid profile image ID is required."
                });
            }

            var normalizedProfileImageId = profileImageId!.ToLowerInvariant();
            if (!_svc.TryGetProfileImageId(key, out var currentProfileImageId) ||
                !string.Equals(currentProfileImageId, normalizedProfileImageId, StringComparison.Ordinal))
            {
                return ProfileImageChanged();
            }

            // rejection rules ─ hard limits + asymmetric “too old” cap
            const int MinGuess = 10;
            const int MaxGuess = 110;
            const double UpwardPct = 0.30;

            bool unrealistic =
                ageGuess < MinGuess ||
                ageGuess > MaxGuess ||
                (ageGuess > actualAge &&
                 (ageGuess - actualAge) > actualAge * UpwardPct);

            var accepted = false;
            double? previousCrowdAge = null;

            // A missing or invalid ticket still gets the ordinary game reveal.
            if (tickets.Verify(HttpContext, key, normalizedProfileImageId) is { } voter)
            {
                var retryAfter = TimeSpan.Zero;
                try
                {
                    var outcome = _svc.SubmitAgeGuess(key, normalizedProfileImageId, ageGuess, submissionId,
                        () => _crowdAgeGuessRateLimiter.TryReserve(voter.Source, key, normalizedProfileImageId, DateTimeOffset.UtcNow, out retryAfter),
                        out previousCrowdAge, voter, unrealistic);
                    if (outcome == AthleteDataService.GuessOutcome.ProfileChanged) return ProfileImageChanged();
                    accepted = outcome is AthleteDataService.GuessOutcome.Recorded or AthleteDataService.GuessOutcome.Replayed;
                }
                catch (FormSubmissionConflictException ex)
                {
                    return BadRequest(new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = ex.Message });
                }
                if (retryAfter > TimeSpan.Zero)
                {
                    Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                    _logger.LogDebug(
                        "Skipped rate-limited Crowd Age guess for {AthleteSlug}. Retry after {RetryAfterSeconds}s.",
                        key,
                        Math.Ceiling(retryAfter.TotalSeconds));
                }
            }

            // Recheck the portrait before disclosing age, including on a replay.
            if (!_svc.TryGetCrowdStatsForProfileImage(
                    key,
                    normalizedProfileImageId,
                    out var crowdStats))
            {
                return ProfileImageChanged();
            }

            if (!accepted && crowdStats.Count > 0)
                previousCrowdAge = crowdStats.Median;

            return Ok(new
            {
                PreviousCrowdAge = previousCrowdAge,
                CrowdAge = crowdStats.Median,
                CrowdCount = crowdStats.Count,
                ActualAge = actualAge,
                GuessAccepted = accepted,
                ProfileImageId = normalizedProfileImageId
            });
        }

        private IActionResult ProfileImageChanged()
            => Conflict(new
            {
                Code = "profile_image_changed",
                Message = "This athlete's profile picture changed. Please guess again from the current picture."
            });

        private static bool IsSha256Hex(string? value)
            => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    }
}
