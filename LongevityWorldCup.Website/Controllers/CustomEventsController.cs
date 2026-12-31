using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[EnableRateLimiting(PublicWorkLimits.Operator)]
[Route("api/custom-events")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class CustomEventsController(EventDataService events, Config config, ILogger<CustomEventsController> log,
    RedditDeliveryStore? reddit = null, WebPushTransport? webPush = null, OperatorPasskeys? keys = null) : ControllerBase
{
    private const int MaxRequestBytes = 16 * 1024;
    private const int MaxSecretLength = 1024;
    private const int MaxTitleLength = 500;
    private const int MaxContentLength = 10_000;

    private readonly EventDataService _events = events;
    private readonly Config _config = config;
    private readonly ILogger<CustomEventsController> _log = log;

    public sealed record CreateCustomEventRequest(
        string? Secret,
        string? Title,
        string? Content,
        bool SendToWebpage,
        bool SendToSlack,
        bool SendToX,
        bool SendToThreads,
        bool SendToFacebook,
        bool SendToMastodon = false,
        bool SendToNostr = false,
        bool SendToReddit = false,
        bool SendToBluesky = false,
        bool SendToWebPush = false,
        bool SendToInstagram = false,
        bool SendToTelegram = false);

    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    public IActionResult Create([FromBody] CreateCustomEventRequest? request,
        [FromHeader(Name = "Idempotency-Key")] Guid? submissionId = null)
    {
        if (request is null)
            return BadRequest("Request body is required.");

        // Direct publishing must not remain a password-only path after enrollment.
        if (keys?.Read() is { } enrolled &&
            (!User.IsInRole(InternalToolsController.Role) ||
             User.FindFirst(OperatorPasskeys.VersionClaim)?.Value != enrolled.Version))
            return Unauthorized("Unlock the Social Post Manager before publishing.");

        if (string.IsNullOrEmpty(request.Secret) || request.Secret.Length > MaxSecretLength)
        {
            _log.LogWarning("Custom Event Designer direct queue rejected because the secret was missing or too long.");
            return Unauthorized("Invalid secret.");
        }

        var verification = SecretHashVerifier.Verify(request.Secret, _config.CustomEventDesignerSecretHash);
        if (verification == SecretVerificationResult.NotConfigured)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Custom Event Designer direct queueing is not configured.");
        if (verification == SecretVerificationResult.InvalidHash)
        {
            _log.LogError("Custom Event Designer direct queueing is disabled because CustomEventDesignerSecretHash is invalid.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Custom Event Designer direct queueing is not configured.");
        }
        if (verification != SecretVerificationResult.Verified)
        {
            _log.LogWarning("Custom Event Designer direct queue rejected because the secret did not match.");
            return Unauthorized("Invalid secret.");
        }

        var title = request.Title?.Trim() ?? "";
        var content = request.Content?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(title))
            return BadRequest("Title is required.");
        if (title.Length > MaxTitleLength)
            return BadRequest($"Title must be {MaxTitleLength} characters or fewer.");
        if (content.Length > MaxContentLength)
            return BadRequest($"Content must be {MaxContentLength} characters or fewer.");

        var targets = new CustomEventDeliveryTargets(
            request.SendToWebpage,
            request.SendToSlack,
            request.SendToX,
            request.SendToThreads,
            request.SendToFacebook,
            request.SendToMastodon,
            request.SendToNostr,
            request.SendToReddit,
            request.SendToBluesky,
            request.SendToWebPush,
            request.SendToInstagram,
            request.SendToTelegram);
        var blockedRedditLink = targets.SendToReddit
            ? RedditLinkPolicy.FindBlockedLink($"{title}\n\n{content}", reddit?.GetBlockedLinks(_config.RedditBlockedLinks) ?? _config.RedditBlockedLinks)
            : null;
        if (blockedRedditLink is not null)
            targets = targets with { SendToReddit = false };

        var selectedTargets = GetSelectedTargets(targets);
        if (selectedTargets.Count == 0)
        {
            if (blockedRedditLink is not null)
                return BadRequest(new { message = "Change the blocked link or select another destination.", blockedRedditLink });
            return BadRequest("Select at least one destination.");
        }
        if (targets.SendToReddit && (!_config.RedditDispatchEnabled || reddit?.IsActive != true))
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Reddit announcements are not active yet.");
        if (targets.SendToWebPush && webPush?.IsConfigured != true)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Website notifications are not configured.");
        if (targets.SendToInstagram && (string.IsNullOrWhiteSpace(_config.InstagramAccountId) || string.IsNullOrWhiteSpace(_config.InstagramAccessToken)))
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Instagram announcements are not configured.");
        if (targets.SendToTelegram && _config.Telegram is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Telegram announcements are not configured.");

        string eventId;
        try
        {
            eventId = _events.CreateCustomEvent(title, content, deliveryTargets: targets, submissionId: submissionId);
        }
        catch (FormSubmissionConflictException ex)
        {
            return Conflict(new { message = ex.Message });
        }

        _log.LogInformation(
            "Custom Event Designer direct queue acknowledged event {EventId} for targets {Targets}.",
            eventId,
            string.Join(",", selectedTargets));

        return Ok(new
        {
            success = true,
            eventId,
            queuedTargets = selectedTargets,
            selectedTargets,
            blockedRedditLink
        });
    }

    private static List<string> GetSelectedTargets(CustomEventDeliveryTargets targets)
    {
        var selected = new List<string>();
        if (targets.SendToWebpage) selected.Add("webpage");
        if (targets.SendToSlack) selected.Add("slack");
        if (targets.SendToX) selected.Add("x");
        if (targets.SendToThreads) selected.Add("threads");
        if (targets.SendToFacebook) selected.Add("facebook");
        if (targets.SendToMastodon) selected.Add("mastodon");
        if (targets.SendToNostr) selected.Add("nostr");
        if (targets.SendToReddit) selected.Add("reddit");
        if (targets.SendToBluesky) selected.Add("bluesky");
        if (targets.SendToWebPush) selected.Add("webpush");
        if (targets.SendToInstagram) selected.Add("instagram");
        if (targets.SendToTelegram) selected.Add("telegram");
        return selected;
    }
}
