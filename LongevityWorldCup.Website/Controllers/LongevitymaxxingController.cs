using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Middleware;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[ServiceFilter(typeof(ChallengeSubmissionLimits))]
[Route("api/longevitymaxxing")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class LongevitymaxxingController(LongevitymaxxingChallengeService challenge) : ControllerBase
{
    private readonly LongevitymaxxingChallengeService _challenge = challenge;

    [HttpGet("state")]
    public IActionResult GetPublicState()
        => Ok(_challenge.GetPublicState());

    [HttpGet("discussion/thread")]
    public IActionResult GetDiscussionThread(string? postParticipantId = null, int challengeDay = 0, string? systemPostId = null)
    {
        try
        {
            return Ok(_challenge.GetDiscussionThread(postParticipantId, challengeDay, systemPostId));
        }
        catch (InvalidOperationException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [HttpPost("discussion/feed")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult GetDiscussionFeed([FromBody] LongevitymaxxingDiscussionFeedRequest request)
    {
        try
        {
            return Ok(_challenge.GetDiscussionFeed(request));
        }
        catch (LongevitymaxxingDiscussionFeedChangedException ex) { return Conflict(new { message = ex.Message, code = "discussion_feed_changed" }); }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("discussion/search")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult SearchDiscussion([FromBody] LongevitymaxxingDiscussionSearchRequest request)
    {
        try { return Ok(_challenge.SearchDiscussion(request)); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("discussion/thread")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult GetPrivateDiscussionThread([FromBody] LongevitymaxxingDiscussionThreadRequest request)
    {
        try { return Ok(_challenge.GetDiscussionThread(request)); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("discussion/read")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult MarkDiscussionRead([FromBody] LongevitymaxxingDiscussionReadRequest request)
    {
        try { return Ok(_challenge.MarkDiscussionRead(request)); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("signup")]
    [EnableRateLimiting(SubmissionLimits.ChallengeLink)]
    public async Task<IActionResult> Signup([FromBody] LongevitymaxxingSignupRequest request, CancellationToken ct,
        [FromHeader(Name = "Idempotency-Key")] Guid? submissionId = null)
    {
        try
        {
            var result = await _challenge.SignupAsync(request, context: HttpContext, ct: ct, submissionId: submissionId).ConfigureAwait(false);
            return Ok(result);
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm([FromBody] LongevitymaxxingTokenRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await _challenge.ConfirmAsync(request.Token, ct: ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
    }

    [HttpPost("participant")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult GetParticipantState([FromBody] LongevitymaxxingTokenRequest request)
    {
        try
        {
            return Ok(_challenge.GetParticipantState(request.Token));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
    }

    [HttpPost("resend")]
    [EnableRateLimiting(SubmissionLimits.ChallengeLink)]
    public async Task<IActionResult> Resend([FromBody] LongevitymaxxingEmailRequest request, CancellationToken ct,
        [FromHeader(Name = "Idempotency-Key")] Guid? submissionId = null)
    {
        try
        {
            return Ok(await _challenge.ResendAccessLinkAsync(request.Email, ct: ct, submissionId: submissionId).ConfigureAwait(false));
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("edit")]
    public IActionResult Edit([FromBody] LongevitymaxxingParticipantEditRequest request)
    {
        try
        {
            return Ok(_challenge.EditParticipant(request));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("profile-picture")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [RequestSizeLimit(LongevitymaxxingChallengeService.MaxProfilePictureUploadBytes + 64 * 1024)]
    public async Task<IActionResult> UploadProfilePicture(
        [FromForm] string accessToken,
        [FromForm(Name = "profilePicture")] IFormFile? profilePicture,
        CancellationToken ct)
    {
        try
        {
            return Ok(await _challenge.UploadParticipantProfilePictureAsync(accessToken, profilePicture, ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("check-in/receipt")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult CheckInReceipt([FromBody] LongevitymaxxingCheckInReceiptRequest request)
    {
        try
        {
            if (!request.IncludePhotoNames) return Ok(_challenge.HasSubmittedCheckIn(request.AccessToken, request.SubmissionId));
            var names = _challenge.GetSubmittedCheckInPhotoNames(request.AccessToken, request.SubmissionId);
            return Ok(new { received = names is not null, photoNames = names ?? [] });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("check-in")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [Consumes("application/json")]
    public async Task<IActionResult> CheckIn(
        [FromBody] LongevitymaxxingCheckInRequest request,
        CancellationToken ct)
    {
        try
        {
            return Ok(await _challenge.SubmitCheckInAsync(request, [], context: HttpContext, ct: ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("check-in")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(LongevitymaxxingChallengeService.MaxCheckInPhotoRequestBytes)]
    public async Task<IActionResult> CheckInWithPhotos(
        [FromForm] LongevitymaxxingCheckInFormRequest request,
        [FromForm(Name = "notePhotos")] List<IFormFile>? notePhotos,
        CancellationToken ct)
    {
        try
        {
            var checkIn = new LongevitymaxxingCheckInRequest(
                request.AccessToken,
                request.ChallengeDay,
                request.Sleep,
                request.Exercise,
                request.Nutrition,
                request.Vices,
                request.Note,
                request.SubmissionId,
                request.RemovedPhotoNames);
            return Ok(await _challenge.SubmitCheckInAsync(checkIn, notePhotos, context: HttpContext, ct: ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("discussion/post/edit")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [Consumes("application/json")]
    public IActionResult EditDiscussionPost([FromBody] LongevitymaxxingDiscussionPostEditRequest request)
    {
        try { return Ok(_challenge.EditDiscussionPost(request)); }
        catch (LongevitymaxxingDiscussionPostChangedException ex) { return Conflict(new { message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("discussion/post/edit")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(LongevitymaxxingChallengeService.MaxCheckInPhotoRequestBytes)]
    public async Task<IActionResult> EditDiscussionPostWithPhotos([FromForm] LongevitymaxxingDiscussionPostEditRequest request,
        [FromForm] List<IFormFile> photos, [FromForm] List<string> photoIds, CancellationToken ct)
    {
        try { return Ok(await _challenge.EditDiscussionPostWithPhotosAsync(request, photos, photoIds, ct: ct).ConfigureAwait(false)); }
        catch (LongevitymaxxingDiscussionPostChangedException ex) { return Conflict(new { message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { message = ex.Message }); }
        catch (Exception ex) when (IsClientError(ex)) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("discussion/replies")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [Consumes("application/json")]
    public IActionResult ReplyToDiscussion([FromBody] LongevitymaxxingDiscussionReplyRequest request)
    {
        try
        {
            return Ok(_challenge.SubmitDiscussionReply(request));
        }
        catch (LongevitymaxxingAdviceChangedException ex) { return Conflict(new { message = ex.Message, code = "advice_changed" }); }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("discussion/replies")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(LongevitymaxxingChallengeService.MaxCheckInPhotoRequestBytes)]
    public async Task<IActionResult> ReplyToDiscussionWithPhotos(
        [FromForm] LongevitymaxxingDiscussionReplyFormRequest request,
        [FromForm(Name = "photos")] List<IFormFile>? photos,
        CancellationToken ct)
    {
        try
        {
            var reply = new LongevitymaxxingDiscussionReplyRequest(
                request.AccessToken, request.PostParticipantId ?? "", request.ChallengeDay,
                request.Body ?? "", request.ReplyId, request.SystemPostId, request.ReplyToId, request.IsAdvice, request.AdviceRootId);
            return Ok(await _challenge.SubmitDiscussionReplyWithPhotosAsync(reply, photos, ct: ct).ConfigureAwait(false));
        }
        catch (LongevitymaxxingAdviceChangedException ex) { return Conflict(new { message = ex.Message, code = "advice_changed" }); }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("discussion/replies/page")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult GetDiscussionReplyPage([FromBody] LongevitymaxxingDiscussionReplyPageRequest request)
    {
        try
        {
            return Ok(_challenge.GetDiscussionReplyPage(request));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("discussion/replies/edit")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [Consumes("application/json")]
    public IActionResult EditDiscussionReply([FromBody] LongevitymaxxingDiscussionReplyEditRequest request)
    {
        try
        {
            return Ok(_challenge.EditDiscussionReply(request));
        }
        catch (LongevitymaxxingDiscussionReplyChangedException ex) { return Conflict(new { message = ex.Message, ex.CurrentBody }); }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("discussion/replies/edit")]
    [EnableRateLimiting(SubmissionLimits.ChallengePost)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(LongevitymaxxingChallengeService.MaxCheckInPhotoRequestBytes)]
    public async Task<IActionResult> EditDiscussionReplyWithPhotos([FromForm] LongevitymaxxingDiscussionReplyEditRequest request,
        [FromForm] List<IFormFile> photos, [FromForm] List<string> photoIds, CancellationToken ct)
    {
        // Form binding turns an explicitly empty original caption into null.
        if (request.OriginalBody is null && Request.Form.ContainsKey("originalBody")) request = request with { OriginalBody = "" };
        try { return Ok(await _challenge.EditDiscussionReplyWithPhotosAsync(request, photos, photoIds, ct: ct).ConfigureAwait(false)); }
        catch (LongevitymaxxingDiscussionReplyChangedException ex) { return Conflict(new { message = ex.Message, ex.CurrentBody }); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { message = ex.Message }); }
        catch (Exception ex) when (IsClientError(ex)) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("discussion/replies/delete")]
    public IActionResult DeleteDiscussionReply([FromBody] LongevitymaxxingDiscussionReplyDeleteRequest request)
    {
        try
        {
            return Ok(_challenge.DeleteDiscussionReply(request));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("advice/publish")]
    public IActionResult PublishAdviceStory([FromBody] LongevitymaxxingAdviceStoryRequest request)
        => ChangeAdviceStory(() => _challenge.PublishAdviceStory(request));

    [HttpPost("advice/dismiss")]
    public IActionResult DismissAdviceStory([FromBody] LongevitymaxxingAdviceStoryRequest request)
        => ChangeAdviceStory(() => _challenge.DismissAdviceStory(request));

    [HttpPost("advice/edit")]
    public IActionResult EditAdviceStory([FromBody] LongevitymaxxingAdviceStoryRequest request)
        => ChangeAdviceStory(() => _challenge.EditAdviceStory(request));

    private IActionResult ChangeAdviceStory(Func<LongevitymaxxingParticipantState> change)
    {
        try
        {
            return Ok(change());
        }
        catch (LongevitymaxxingAdviceChangedException ex) { return Conflict(new { message = ex.Message, code = "advice_changed" }); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("stop-emails")]
    public IActionResult StopEmails([FromBody] LongevitymaxxingTokenRequest request)
    {
        try
        {
            _challenge.StopChallengeEmails(request.Token);
            return Ok(new { success = true, message = "Challenge reminder emails stopped." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
    }

    private static bool IsClientError(Exception ex)
        => ex is InvalidOperationException or ArgumentException;
}

public sealed record LongevitymaxxingTokenRequest(string Token);

public sealed record LongevitymaxxingCheckInReceiptRequest(string AccessToken, string SubmissionId, bool IncludePhotoNames = false);

public sealed record LongevitymaxxingEmailRequest(string Email);

public sealed class LongevitymaxxingCheckInFormRequest
{
    public string AccessToken { get; set; } = "";
    public int ChallengeDay { get; set; }
    public int Sleep { get; set; }
    public int Exercise { get; set; }
    public int Nutrition { get; set; }
    public int Vices { get; set; }
    public string? Note { get; set; }
    public string? SubmissionId { get; set; }
    public List<string>? RemovedPhotoNames { get; set; }
}

public sealed class LongevitymaxxingDiscussionReplyFormRequest
{
    public string AccessToken { get; set; } = "";
    public string? PostParticipantId { get; set; }
    public int ChallengeDay { get; set; }
    public string? Body { get; set; }
    public string ReplyId { get; set; } = "";
    public string? SystemPostId { get; set; }
    public string? ReplyToId { get; set; }
    public bool IsAdvice { get; set; }
    public string? AdviceRootId { get; set; }
}
