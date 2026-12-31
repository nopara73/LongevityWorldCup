using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Middleware;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
[Route("api/labs")]
public sealed class LabsController(LabSubmissionStore labs, TimeProvider time,
    ApplicationPaymentStore payments, IBtcpayInvoiceClient invoices, Config config,
    IAthleteSnapshotProvider athletes, ILogger<LabsController> logger) : ControllerBase
{
    private readonly ApplicationImages _images = new(logger);
    public sealed record Intake(string Token, string Clock, DateOfBirthData DateOfBirth, string DrawDate,
        string AccountEmail, List<string> ProofPics, PaymentOfferData? PaymentOffer = null,
        string? FreePass = null, string? Discount = null);
    public sealed record Access(string Token);
    public sealed record Save(string Token, int Version, LabDraft Draft, string? Portrait);
    public sealed record Review(BiomarkerData Panel, List<string> ProofPics, bool ProofChecked);

    [HttpPost("submit")]
    [EnableRateLimiting(SubmissionLimits.AthleteSubmission)]
    [RequestSizeLimit(ApplicationUploadLimitMiddleware.MaxBodyBytes)]
    [RequestTimeout(PublicRequestTimeoutPolicies.ApplicationSubmission)]
    public IActionResult Submit(Intake request, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (!LabSubmissionStore.ValidToken(request.Token) || request.Clock is not ("pheno" or "bortz"))
            return BadRequest("Please reopen the calculator and try again.");
        var email = SubmissionEmail.Normalize(request.AccountEmail);
        if (email is null || email.Length > 254 || email != request.AccountEmail.Trim() ||
            email.Any(char.IsWhiteSpace) || !MimeKit.MailboxAddress.TryParse(email, out var parsed) ||
            parsed.Address != email || SubmissionEmail.IsBlocked(email))
            return BadRequest("Enter a valid private email address.");
        var birth = request.DateOfBirth;
        if (birth.Year is < 1908 or > 9999 || birth.Month is < 1 or > 12 ||
            birth.Day < 1 || birth.Day > DateTime.DaysInMonth(birth.Year, birth.Month) ||
            !DateOnly.TryParseExact(request.DrawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var draw) || draw < new DateOnly(birth.Year, birth.Month, birth.Day) ||
            draw > DateOnly.FromDateTime(now.UtcDateTime.AddHours(14)))
            return BadRequest("Check your birth date and blood draw date.");
        if (request.Clock == "bortz" && draw.Year != SeasonFinalizerService.SeasonYear)
            return BadRequest($"Pro entries need a blood draw from {SeasonFinalizerService.SeasonYear}.");
        if (request.FreePass?.Length > 256 || request.Discount?.Length > 128 || request.PaymentOffer?.Source?.Length > 64 ||
            request.PaymentOffer?.DiscountCode?.Length > 128)
            return BadRequest("Please choose your track again.");
        if (ReadPages(request.ProofPics, ct) is not { } pages)
            return BadRequest("Choose up to 37 readable images or PDF pages.");

        var entry = new LabSubmission(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("D"),
            request.Clock, birth, request.DrawDate, email, pages.Count, now, new LabDraft(),
            Offer: new(request.PaymentOffer?.Source, request.Discount ?? request.PaymentOffer?.DiscountCode,
                request.FreePass, request.PaymentOffer?.PerfectGuessDiscount == true));
        using var hash = SHA256.Create();
        using (var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write))
            JsonSerializer.Serialize(stream, request);
        var received = labs.Receive(request.Token, Convert.ToHexString(hash.Hash!), entry, pages);
        return received is null ? Conflict("This upload was already received with different details.")
            : Ok(new { received.ApplicationId });
    }

    private List<ApplicationImage>? ReadPages(List<string> data, CancellationToken ct)
    {
        if (data.Count is < 1 or > 37) return null;
        var pages = new List<ApplicationImage>();
        foreach (var source in data.Distinct(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (ApplicationImages.Decode(source) is not { } bytes ||
                _images.OptimizeProof(bytes, null, pages.Count + 1) is not { } image) return null;
            pages.Add(image);
        }
        return pages;
    }

    [HttpPost("resume")]
    [EnableRateLimiting(PublicWorkLimits.Status)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Resume(Access request, CancellationToken ct)
    {
        if (labs.ForApplicant(request.Token) is not { } entry) return NotFound();
        var receipt = labs.Receipt(entry);
        var payment = await CheckPaymentAsync(entry, receipt, ct);
        if (payment == "checking") return StatusCode(StatusCodes.Status503ServiceUnavailable);
        var portrait = entry.Application is null ? labs.Image(entry.Id, 0) : null;
        return Ok(new
        {
            entry.ApplicationId, entry.Clock, entry.Email, entry.Draft, entry.Version,
            portrait = portrait is null ? null : $"data:image/webp;base64,{Convert.ToBase64String(portrait.Bytes)}",
            submitted = entry.Application is not null, paid = payment == "review",
            checkoutLink = payment == "payment" ? receipt?.Response.CheckoutLink : null,
            profileImageId = receipt?.Response.ProfileImageId,
            invoiceId = receipt?.Response.InvoiceId, name = entry.Application?.Data.Name
        });
    }

    [HttpPost("progress")]
    [EnableRateLimiting(PublicWorkLimits.Status)]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public IActionResult Progress(Save request)
    {
        if (labs.ForApplicant(request.Token) is not { } entry) return NotFound();
        var draft = request.Draft;
        if (draft.Stage is not (1 or 2 or 3 or 4 or 6) || draft.Name?.Length > 256 || draft.Division?.Length > 128 ||
            draft.Flag?.Length > 256 || draft.Why?.Length > 12000 || draft.PersonalLink?.Length > 4096 ||
            draft.MediaContact?.Length > 1024) return BadRequest("Check your profile details.");
        ApplicationImage? photo = null;
        if (request.Portrait is not null)
        {
            if (ApplicationImages.Decode(request.Portrait) is not { } bytes ||
                _images.OptimizeProfile(bytes, null) is not { } image)
                return BadRequest("Please choose your profile picture again.");
            photo = image;
        }
        return labs.SaveProgress(entry.Id, request.Version, draft, photo) is { } next
            ? Ok(new { next.Version }) : Conflict("Your saved application changed. Reload to continue.");
    }

    // The applicant can return from checkout before the reconciliation worker
    // observes payment. Verify an outstanding invoice before offering it again.
    // Only the worker records durable payment evidence and sends notifications.
    private async Task<string> CheckPaymentAsync(LabSubmission entry, SubmissionConfirmation? receipt, CancellationToken ct)
    {
        if (entry.Application is null) return "draft";
        if (receipt?.Response.PaymentRequired == false) return "review";
        var payment = payments.GetUniqueBySubmission(entry.ApplicationId);
        if (payment?.PaidInvoice?.IsPaid == true) return "review";
        if (payment?.InvoiceId is not { } invoiceId || !payment.BelongsToStore(config))
            return "follow-up";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var invoice = await invoices.GetInvoiceAsync(config, invoiceId, timeout.Token);
            if (!invoice.Success) return "checking";
            if (invoice.IsPaid) return "review";
            if (invoice.Status is "Expired" or "Invalid" || receipt?.Response.InvoiceId != invoiceId ||
                receipt.ExpiresAtUtc <= time.GetUtcNow() || string.IsNullOrEmpty(receipt.Response.CheckoutLink))
                return "follow-up";
            return "payment";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return "checking";
        }
    }

    [HttpPost("result")]
    [EnableRateLimiting(PublicWorkLimits.Status)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Result(Access request, CancellationToken ct)
    {
        if (labs.ForResult(request.Token) is not { Panel: not null } entry) return NotFound();
        var amounts = SubmittedAgeDifferenceCalculator.Calculate(entry.Birth, [entry.Panel], true, entry.Pro);
        if ((entry.Pro ? amounts.BortzDifference : amounts.PhenoDifference) is not double difference)
            return Problem("The reviewed result is unavailable.");
        var birth = new DateTime(entry.Birth.Year, entry.Birth.Month, entry.Birth.Day, 0, 0, 0, DateTimeKind.Utc);
        var age = AthleteBirthDate.AgeAt(birth, DateTime.ParseExact(entry.DrawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture));
        var receipt = labs.Receipt(entry);
        var field = athletes.GetPublicLeaderboard().Order(entry.Clock);
        var own = receipt?.Response.ProfileImageId is { Length: > 0 } imageId
            ? field.FirstOrDefault(a => a.Source["ProfileImageId"]?.GetValue<string>() == imageId &&
                string.Equals(a.Stats.Name, entry.Application?.Data.Name, StringComparison.OrdinalIgnoreCase)) : null;
        var scores = field.Where(a => a.Metric(entry.Clock) is double d && double.IsFinite(d)).ToList();
        var rank = own is null
            ? 1 + scores.Count(a => a.Metric(entry.Clock) < difference ||
                (a.Metric(entry.Clock) == difference && a.Stats.DobUtc <= birth))
            : scores.IndexOf(own) + 1;
        var state = own is not null ? "approved" : await CheckPaymentAsync(entry, receipt, ct);
        return Ok(new
        {
            entry.Clock, chronologicalAge = age, phenoAge = age + amounts.PhenoDifference,
            bortzAge = age + amounts.BortzDifference, rank, count = scores.Count + (own is null ? 1 : 0),
            distribution = scores.Select(a => a.Metric(entry.Clock)),
            state,
            free = receipt?.Response.PaymentRequired == false, profile = own?.Row.AthletePath, entry.Draft.Stage,
            name = entry.Draft.Name ?? entry.Application?.Data.Name,
            amount = entry.Application?.Data.PaymentOffer?.AmountUsd
        });
    }

    [HttpGet("/api/internal-tools/labs")]
    [Authorize(Roles = InternalToolsController.Role)]
    public IActionResult Pending() => Ok(labs.Pending().Select(x => new { x.Id, x.Clock, x.ReceivedAt, x.PageCount }));

    [HttpGet("/api/internal-tools/labs/{id}")]
    [Authorize(Roles = InternalToolsController.Role)]
    public async Task<IActionResult> Inspect(string id, CancellationToken ct)
    {
        if (labs.ForReview(id) is not { } entry) return NotFound();
        var receipt = labs.Receipt(entry);
        return Ok(new
        {
            entry.Clock, entry.Birth, entry.DrawDate, entry.Email, entry.PageCount, entry.ReceivedAt,
            approvedPages = entry.Panel is not null, applied = entry.Application is not null,
            name = entry.Application?.Data.Name, paid = await CheckPaymentAsync(entry, receipt, ct) == "review",
            paymentDue = entry.Application?.PaymentDue
        });
    }

    [HttpGet("/api/internal-tools/labs/{id}/pages/{page:int:min(1)}")]
    [Authorize(Roles = InternalToolsController.Role)]
    public IActionResult PageImage(string id, int page)
    {
        if (labs.ForReview(id) is null || labs.Image(id, page) is not { } image) return NotFound();
        return File(image.Bytes, "image/" + (image.Extension == "jpg" ? "jpeg" : image.Extension));
    }

    [HttpGet("/api/internal-tools/labs/{id}/archive")]
    [Authorize(Roles = InternalToolsController.Role)]
    public IActionResult Archive(string id)
    {
        if (labs.ForReview(id) is not { Application: not null, Panel: not null } entry) return NotFound();
        return File(labs.Archive(entry), "application/zip", entry.Application.FolderKey + ".zip");
    }

    [HttpPost("/api/internal-tools/labs/{id}/review")]
    [Authorize(Roles = InternalToolsController.Role)]
    [RequestSizeLimit(ApplicationUploadLimitMiddleware.MaxBodyBytes)]
    [RequestTimeout(PublicRequestTimeoutPolicies.ApplicationSubmission)]
    public IActionResult Complete(string id, Review request, CancellationToken ct)
    {
        if (labs.ForReview(id) is not { } entry) return NotFound();
        if (entry.Panel is not null) return Conflict("This result has already been queued.");
        var panel = request.Panel;
        var markers = entry.Pro ? BiomarkerPanelRequirements.Bortz : BiomarkerPanelRequirements.Pheno;
        if (!request.ProofChecked || panel.Date != entry.DrawDate ||
            markers.Any(m => m.Read(panel) is not double n || !double.IsFinite(n) || n < 0) ||
            (!entry.Pro && BiomarkerPanelRequirements.Bortz.Except(markers).Any(m => m.Read(panel) is not null)) ||
            BiomarkerDraws.HasExcessDifferentials(panel))
            return BadRequest("Check the proof, collection date and all required biomarkers.");
        var result = SubmittedAgeDifferenceCalculator.Calculate(entry.Birth, [panel], true, entry.Pro);
        if (result.PhenoDifference is null || (entry.Pro && result.BortzDifference is null))
            return BadRequest("Check the biomarker values and units.");
        if (ReadPages(request.ProofPics, ct) is not { } pages) return BadRequest("Check the reviewed proof images.");
        return labs.Review(id, panel, pages) ? NoContent() : Conflict("This result has already been queued.");
    }
}
