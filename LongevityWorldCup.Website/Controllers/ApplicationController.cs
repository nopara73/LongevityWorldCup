using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Middleware;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.RateLimiting;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Mvc;
using MimeKit;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
    public partial class ApplicationController(
        IWebHostEnvironment environment,
        ILogger<ApplicationController> logger,
        ApplicationSubmissionRetryStore applicationSubmissionRetries,
        ApplicationPaymentStore applicationPayments,
        IBtcpayInvoiceClient btcpayInvoices,
        DiscountSignupReportService? discountSignupReports = null,
        SiteStatisticsService? statistics = null,
        IAthleteSnapshotProvider? athleteSnapshots = null,
        LabSubmissionStore? labs = null,
        TimeProvider? clock = null) : ControllerBase
    {
        private readonly IWebHostEnvironment _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        private readonly ILogger<ApplicationController> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        private readonly ApplicationImages _images = new(logger);
        private readonly ApplicationSubmissionRetryStore _applicationSubmissionRetries = applicationSubmissionRetries ?? throw new ArgumentNullException(nameof(applicationSubmissionRetries));
        private readonly DiscountSignupReportService? _discountSignupReports = discountSignupReports;
        private readonly IBtcpayInvoiceClient _btcpayInvoices = btcpayInvoices;
        private readonly ApplicationPaymentStore _applicationPayments = applicationPayments;
        private readonly SiteStatisticsService? _statistics = statistics;
        private readonly IAthleteSnapshotProvider? _athleteSnapshots = athleteSnapshots;
        private static readonly JsonSerializerOptions CachedJsonSerializerOptions = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        // Helper method to slugify file/folder names:
        //  - compatibility-decompose (FormKD) to split accents & ligatures
        //  - strip all non-spacing marks (accents)
        //  - allow only ASCII letters, digits, hyphens/underscores
        //  - convert spaces to single underscores while preserving meaningful hyphens
        //  - collapse multiple underscores, trim edges
        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            // 1) Trim, lowercase, compatibility-decompose
            var normalized = name
                .Trim()
                .ToLowerInvariant()
                .Normalize(NormalizationForm.FormKD);

            var sb = new StringBuilder();
            foreach (var c in normalized)
            {
                // 2) Skip diacritical marks
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                    continue;

                // 3) Keep ASCII letters or digits
                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9')
                {
                    sb.Append(c);
                }
                // 4) Treat whitespace as underscores
                else if (char.IsWhiteSpace(c))
                {
                    sb.Append('_');
                }
                else if (c == '-')
                {
                    sb.Append(c);
                }
                // everything else dropped
            }

            // 5) Collapse multiple underscores & trim
            var result = Regex.Replace(sb.ToString(), "_+", "_")
                              .Trim('_');

            return result;
        }

        private const int MaxProofImages = 37;
        private const string MightyKlausDiscountCode = DiscountCodes.MightyKlaus;
        private const decimal MightyKlausDiscountPercent = DiscountCodes.MightyKlausPercent;

        [HttpPost("application")]
        [EnableRateLimiting(SubmissionLimits.AthleteSubmission)]
        [RequestSizeLimit(Middleware.ApplicationUploadLimitMiddleware.MaxBodyBytes)]
        [RequestTimeout(PublicRequestTimeoutPolicies.ApplicationSubmission)]
        public async Task<IActionResult> Application([FromBody] ApplicantData applicantData, CancellationToken ct)
        {
            Response.Headers.CacheControl = "no-store";
            var startedAt = Stopwatch.GetTimestamp();
            var submissionKind = "unknown";
            bool? paymentRequiredForStats = null;

            Task TrackSubmitFailedAsync(string errorCode)
                => TrackApplicationSubmitEventAsync(
                    outcome: "failed",
                    submissionKind: submissionKind,
                    paymentRequired: paymentRequiredForStats,
                    errorCode: errorCode,
                    durationMs: ElapsedMilliseconds(startedAt),
                    metadata: null,
                    ct: ct);

            async Task<IActionResult> BadRequestWithStatsAsync(string errorCode, string message)
            {
                await TrackSubmitFailedAsync(errorCode).ConfigureAwait(false);
                return BadRequest(message);
            }

            async Task<IActionResult> ProfileBadRequestWithStatsAsync(string errorCode, string message)
            {
                await TrackSubmitFailedAsync(errorCode).ConfigureAwait(false);
                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Check your profile picture",
                    Detail = message
                };
                problem.Extensions["code"] = errorCode;
                problem.Extensions["field"] = "profilePic";
                return BadRequest(problem);
            }

            async Task<IActionResult> StatusCodeWithStatsAsync(int statusCode, string errorCode, string message)
            {
                await TrackSubmitFailedAsync(errorCode).ConfigureAwait(false);
                return StatusCode(statusCode, message);
            }

            async Task<IActionResult> ProofBadRequestWithStatsAsync(string errorCode, string message, int? proofIndex = null)
            {
                await TrackApplicationProofEventAsync(
                    outcome: "failed",
                    submissionKind: submissionKind,
                    proofCount: applicantData?.ProofPics?.Count ?? 0,
                    errorCode: errorCode,
                    proofIndex: proofIndex,
                    durationMs: ElapsedMilliseconds(startedAt),
                    ct: ct).ConfigureAwait(false);
                await TrackSubmitFailedAsync(errorCode).ConfigureAwait(false);
                return BadRequest(message);
            }

            if (!ModelState.IsValid)
            {
                await TrackSubmitFailedAsync("model_validation_failed").ConfigureAwait(false);
                return ValidationProblem(ModelState);
            }

            if (applicantData == null)
            {
                return await BadRequestWithStatsAsync("missing_applicant_data", "Applicant data is null.").ConfigureAwait(false);
            }

            // The browser may present a receipt, never a "skip validation" flag. A lab
            // submission owns one application ID, draw, track and contact address.
            LabSubmission? lab = null;
            if (applicantData.LabToken is not null)
            {
                lab = labs?.ForApplicant(applicantData.LabToken);
                if (lab is null || applicantData.SubmissionId != lab.ApplicationId ||
                    applicantData.Biomarkers is not null || applicantData.ProofPics is not null ||
                    applicantData.ChronoBortzDifference is not null || applicantData.ChronoPhenoDifference is not null ||
                    applicantData.DateOfBirth is not null || applicantData.CrpReports is not null ||
                    !string.Equals(applicantData.AccountEmail, lab.Email, StringComparison.OrdinalIgnoreCase))
                    return await BadRequestWithStatsAsync("invalid_lab_receipt", "The lab receipt is invalid or expired.");
                applicantData.LabToken = null;
                applicantData.DateOfBirth = lab.Birth;
                applicantData.AccountEmail = lab.Email;
                applicantData.PaymentOffer = new PaymentOfferData
                {
                    Source = lab.Offer.Source, PerfectGuessDiscount = lab.Offer.PerfectGuessDiscount
                };
                applicantData.FreePass = lab.Offer.FreePass;
                applicantData.Discount = lab.Offer.Discount;
            }

            var submissionId = NormalizeSubmissionId(applicantData.SubmissionId);
            applicantData.SubmissionId = submissionId;
            var diagnosticId = DiagnosticSubmissionId(submissionId);

            if (string.IsNullOrWhiteSpace(applicantData.Name))
            {
                return await BadRequestWithStatsAsync("missing_name", "Applicant name is required.").ConfigureAwait(false);
            }

            var submittedProofCount = applicantData.ProofPics?.Count ?? 0;
            applicantData.ProofPics = applicantData.ProofPics?
                .Where(proof => !string.IsNullOrWhiteSpace(proof))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var duplicateProofCount = submittedProofCount - (applicantData.ProofPics?.Count ?? 0);
            if (duplicateProofCount > 0)
            {
                _logger.LogInformation(
                    "Duplicate or blank application proofs were removed before processing. SubmissionId={SubmissionId} RemovedProofCount={RemovedProofCount}",
                    diagnosticId,
                    duplicateProofCount);
            }

            if (applicantData.ProofPics?.Count > MaxProofImages)
            {
                return await ProofBadRequestWithStatsAsync("too_many_proofs", $"You can upload a maximum of {MaxProofImages} proof images.").ConfigureAwait(false);
            }

            var hasSubmittedBiomarkers = applicantData.Biomarkers?.Any() is true;
            var hasSubmittedProofs = applicantData.ProofPics?.Any() is true;
            var hasOnlyResultSubmissionProfileFields =
                   !string.IsNullOrWhiteSpace(applicantData.Name)
                && applicantData.ProfilePic is null
                && applicantData.DateOfBirth is null
                && string.IsNullOrWhiteSpace(applicantData.MediaContact)
                && string.IsNullOrWhiteSpace(applicantData.Division)
                && string.IsNullOrWhiteSpace(applicantData.Flag)
                && string.IsNullOrWhiteSpace(applicantData.Why)
                && string.IsNullOrWhiteSpace(applicantData.PersonalLink);

            // Missing collections identify an edit. Empty collections still
            // belong to the application validation path.
            var kind = SubmissionKind.Application;
            if (hasOnlyResultSubmissionProfileFields && hasSubmittedBiomarkers && hasSubmittedProofs)
                kind = SubmissionKind.ResultUpload;
            else if (applicantData is { Biomarkers: null, ProofPics: null, DateOfBirth: null })
                kind = SubmissionKind.EditRequest;

            submissionKind = kind switch
            {
                SubmissionKind.ResultUpload => "result-upload",
                SubmissionKind.EditRequest => "edit-request",
                _ => "full-application"
            };

            var submittedAccountEmail = applicantData.AccountEmail?.Trim();
            string? accountEmail = SubmissionEmail.Normalize(submittedAccountEmail);
            string? chronoPhenoDifference = applicantData.ChronoPhenoDifference?.Trim();
            string? chronoBortzDifference = applicantData.ChronoBortzDifference?.Trim();
            if (SubmissionEmail.IsBlocked(accountEmail) ||
                (kind != SubmissionKind.EditRequest && !string.IsNullOrWhiteSpace(submittedAccountEmail) && accountEmail is null))
            {
                return await BadRequestWithStatsAsync("invalid_account_email", "Account email is invalid.").ConfigureAwait(false);
            }

            if (SubmissionEmail.IsBlocked(SubmissionEmail.Normalize(applicantData.MediaContact)))
            {
                return await BadRequestWithStatsAsync("invalid_media_contact", "Media contact is invalid.").ConfigureAwait(false);
            }

            if (kind != SubmissionKind.ResultUpload && hasOnlyResultSubmissionProfileFields && (hasSubmittedBiomarkers || hasSubmittedProofs))
            {
                if (!hasSubmittedBiomarkers)
                {
                    return await BadRequestWithStatsAsync("missing_biomarkers", "Biomarker data is required.").ConfigureAwait(false);
                }

                if (!hasSubmittedProofs)
                {
                    return await ProofBadRequestWithStatsAsync("missing_proof", "Proof attachment is required.").ConfigureAwait(false);
                }
            }

            if (kind == SubmissionKind.Application)
            {
                if (string.IsNullOrWhiteSpace(accountEmail))
                {
                    return await BadRequestWithStatsAsync("missing_account_email", "Account email is required.").ConfigureAwait(false);
                }

                if (applicantData.DateOfBirth is null)
                {
                    return await BadRequestWithStatsAsync("missing_date_of_birth", "Date of birth is required.").ConfigureAwait(false);
                }

                if (!IsValidDateOfBirth(applicantData.DateOfBirth))
                {
                    if (IsFutureDateOfBirth(applicantData.DateOfBirth))
                    {
                        return await BadRequestWithStatsAsync("future_date_of_birth", "Date of birth cannot be in the future.").ConfigureAwait(false);
                    }

                    return await BadRequestWithStatsAsync("invalid_date_of_birth", "Date of birth is invalid.").ConfigureAwait(false);
                }

                if (lab is null && !hasSubmittedBiomarkers)
                {
                    return await BadRequestWithStatsAsync("missing_biomarkers", "Biomarker data is required.").ConfigureAwait(false);
                }

                if (lab is null && !hasSubmittedProofs)
                {
                    return await ProofBadRequestWithStatsAsync("missing_proof", "Proof attachment is required.").ConfigureAwait(false);
                }

                if (string.IsNullOrWhiteSpace(applicantData.ProfilePic))
                {
                    return await ProfileBadRequestWithStatsAsync("missing_profile_picture", "Profile picture is required.").ConfigureAwait(false);
                }

                if (string.IsNullOrWhiteSpace(applicantData.Division))
                {
                    return await BadRequestWithStatsAsync("missing_division", "Division is required.").ConfigureAwait(false);
                }

                if (string.IsNullOrWhiteSpace(applicantData.Flag))
                {
                    return await BadRequestWithStatsAsync("missing_flag", "Flag is required.").ConfigureAwait(false);
                }

                if (string.IsNullOrWhiteSpace(applicantData.Why))
                {
                    return await BadRequestWithStatsAsync("missing_why", "Why is required.").ConfigureAwait(false);
                }

                if (string.IsNullOrWhiteSpace(applicantData.MediaContact))
                {
                    return await BadRequestWithStatsAsync("missing_media_contact", "Media contact is required.").ConfigureAwait(false);
                }
            }

            if (applicantData.Biomarkers?.Any() is true && !HasRequiredBiomarkerDates(applicantData.Biomarkers))
            {
                return await BadRequestWithStatsAsync("missing_biomarker_date", "Biomarker date is required.").ConfigureAwait(false);
            }

            if (applicantData.Biomarkers?.Any() is true && !HasValidBiomarkerDates(applicantData.Biomarkers))
            {
                return await BadRequestWithStatsAsync("invalid_biomarker_date", "Biomarker date is invalid.").ConfigureAwait(false);
            }

            foreach (var panel in applicantData.Biomarkers ?? [])
            {
                var hasValue = false;
                foreach (var (_, value) in SubmittedBiomarkerValues(panel))
                {
                    if (!double.IsFinite(value))
                        return await BadRequestWithStatsAsync("invalid_biomarker_value", "Biomarker results must be finite numbers.").ConfigureAwait(false);
                    hasValue = true;
                }
                if (!hasValue)
                    return await BadRequestWithStatsAsync("missing_biomarker_value", "Biomarker result value is required.").ConfigureAwait(false);
            }

            var requestFingerprint = CreateApplicationSubmissionFingerprint(applicantData);
            ApplicationSubmissionRetryStore.Lease lease;
            try
            {
                lease = await _applicationSubmissionRetries.AcquireAsync(submissionId, requestFingerprint, ct)
                    .ConfigureAwait(false);
            }
            catch (SubmissionRecoveryException)
            {
                Response.Headers.CacheControl = "no-store";
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
            await using var submissionLease = lease;

            if (submissionLease.HasFingerprintConflict)
            {
                _logger.LogWarning(
                    "Application submission ID was reused with a different payload. SubmissionId={SubmissionId}",
                    diagnosticId);
                return Conflict("This application submission ID was already used for different data. Please reload and try again.");
            }

            if (submissionLease.CachedResponse is not null)
            {
                _logger.LogInformation(
                    "Application submission retry returned the cached successful response. SubmissionId={SubmissionId}",
                    diagnosticId);
                return Ok(submissionLease.CachedResponse);
            }

            // The mailed result can outlive the usual checkout retry window.
            if (lab is not null && labs!.Receipt(lab) is { } previous)
                return previous.RequestFingerprint == requestFingerprint
                    ? Ok(previous.Response)
                    : Conflict("This application has already been received.");

            // Once the complete request body has been accepted, finish the bounded server-side
            // work even if a mobile browser drops its response connection. An identical retry
            // waits on the submission lease and receives the cached successful response.
            using var processingTimeout = new CancellationTokenSource(PublicRequestTimeoutPolicies.ApplicationSubmissionWorkTimeout);
            ct = processingTimeout.Token;
            using var submissionWorkspace = ApplicationSubmissionWorkspace.Create();
            string? recoverableZipPath = null;
            string? recoverableFolderKey = null;
            ApplicationSubmissionResponse? acceptedResponse = null;

            try
            {
                var requestedFolder = SanitizeFileName(applicantData.Name ?? "noname");
                var existingAthlete = kind != SubmissionKind.Application
                    ? ReadExistingAthlete(_environment, requestedFolder, applicantData.Name, _athleteSnapshots)
                    : null;
                // The reviewer uses the archive name as the destination directory.
                var folderKey = existingAthlete?.FolderKey ?? requestedFolder;
                var existingAthleteFields = existingAthlete?.Fields ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                // Reconstruct the draw from this athlete's approved file. Keep
                // applicantData.Biomarkers scoped to the new proof images.
                var scoringPanels = BiomarkerDraws.ForSubmission(applicantData.Biomarkers ?? [],
                    kind == SubmissionKind.ResultUpload ? ApplicationPaymentPolicy.ApprovedBiomarkers(existingAthleteFields) : null);
                if (scoringPanels.Any(BiomarkerDraws.HasExcessDifferentials))
                {
                    return await BadRequestWithStatsAsync("invalid_differential_total", "Combined total exceeds 100% of WBC.").ConfigureAwait(false);
                }
                if (scoringPanels.Count > 0 &&
                    !HasCompleteSubmittedBiomarkerResults(scoringPanels, chronoPhenoDifference, chronoBortzDifference, out var biomarkerResultError))
                {
                    return await BadRequestWithStatsAsync("incomplete_biomarker_results", biomarkerResultError).ConfigureAwait(false);
                }
                if (ApplicationPaymentPolicy.HasCompleteBortzPanelWithoutResult(applicantData, scoringPanels))
                {
                    return await BadRequestWithStatsAsync(
                        "missing_bortz_result",
                        "A complete Bortz panel requires a Bortz age result.").ConfigureAwait(false);
                }

                var expectedAthleteSlug = existingAthlete?.Slug ?? BuildExpectedAthleteSlug(folderKey);
                applicantData.FreePass = NormalizeFreePassValue(applicantData.FreePass);
                applicantData.Discount = NormalizeDiscountValue(applicantData.Discount)
                    ?? NormalizeDiscountValue(applicantData.PaymentOffer?.DiscountCode);

                var submittedPaymentOffer = applicantData.PaymentOffer;
                var paymentDecision = ApplicationPaymentPolicy.Evaluate(
                    applicantData,
                    kind,
                    existingAthleteFields,
                    existingAthlete?.Snapshot,
                    (clock ?? TimeProvider.System).GetUtcNow(),
                    lab);
                if (!paymentDecision.Success)
                {
                    return await BadRequestWithStatsAsync(
                        paymentDecision.ErrorCode!,
                        paymentDecision.ErrorMessage!).ConfigureAwait(false);
                }

                LogAuthoritativePaymentDecision(
                    diagnosticId,
                    paymentDecision,
                    submittedPaymentOffer);
                applicantData.PaymentOffer = paymentDecision.PaymentOffer;
                paymentRequiredForStats = paymentDecision.PaymentRequired;
                var hasFreePass = applicantData.FreePass is not null;

                // Load SMTP configuration
                Config config;
                try
                {
                    config = await LoadSubmissionConfigAsync() ?? throw new InvalidOperationException("Loaded configuration is null.");
                }
                catch (Exception ex)
                {
                    _logger.LogError("Application submission failed before processing because configuration could not be loaded. ExceptionType={ExceptionType}", ex.GetType().Name);
                    return await StatusCodeWithStatsAsync(500, "config_load_failed", "Failed to load configuration.").ConfigureAwait(false);
                }

                var proofLengths = GetDataUrlLengths(applicantData.ProofPics);
                var profilePicLength = GetDataUrlLength(applicantData.ProfilePic);

                _logger.LogInformation(
                    "Application submission started. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ProofDataUrlLengths={ProofDataUrlLengths} ProfilePicDataUrlLength={ProfilePicDataUrlLength}",
                    diagnosticId,
                    submissionKind,
                    applicantData.ProofPics?.Count ?? 0,
                    string.Join(",", proofLengths),
                    profilePicLength);

                // Prepare the email body (excluding the images)
                // Moved this block after processing images to include paths

                // Create the email message
                using var message = new MimeMessage();
                message.From.Add(CreateConfiguredFromAddress(config, applicantData.Name));
                message.To.Add(CreateConfiguredToAddress(config));
                var applicationSubject = BuildApplicationSubject(applicantData.Name);
                message.Subject = applicationSubject;

                var builder = new BodyBuilder();

                var correctedPersonalLink = NormalizeSubmittedPersonalLink(applicantData.PersonalLink);
                var trimmedDisplayName = string.IsNullOrWhiteSpace(applicantData.DisplayName) ? null : applicantData.DisplayName.Trim();
                var displayNameOrName = trimmedDisplayName ?? applicantData.Name?.Trim();

                async Task CompleteSubmissionAsync(ApplicationSubmissionResponse response)
                {
                    // Persist the existing receipt with completion, before any cache hit can
                    // bypass it. SMTP runs independently of request retries and cancellation.
                    using var confirmation = BuildSubmissionConfirmationMessage(config, accountEmail,
                        displayNameOrName, kind, paymentDecision.IsPro,
                        response.CheckoutLink, response.PaymentUnavailable == true, lab?.Id);
                    submissionLease.Complete(response, confirmation);
                    acceptedResponse = response;

                    // Returning athletes keep their existing newsletter preference.
                    if (kind == SubmissionKind.Application && accountEmail is not null)
                        await SubscribeApplicantAsync(accountEmail, ct).ConfigureAwait(false);
                }

                var includePhenoDifference = BiomarkerPanelRequirements.HasCompletePhenoPanel(scoringPanels.LastOrDefault());
                var includeBortzDifference = !string.IsNullOrWhiteSpace(chronoBortzDifference);
                var canonicalDifferences = SubmittedAgeDifferenceCalculator.Calculate(
                    applicantData.DateOfBirth ?? TryReadExistingAthleteDateOfBirth(existingAthleteFields),
                    scoringPanels,
                    includePhenoDifference,
                    includeBortzDifference);
                if (includePhenoDifference && canonicalDifferences.PhenoDifference is double phenoDifference)
                {
                    chronoPhenoDifference = FormatSubmittedAgeDifference(phenoDifference);
                }
                else if (includePhenoDifference)
                {
                    _logger.LogWarning(
                        "Could not recompute submitted pheno age difference. SubmissionId={SubmissionId}",
                        diagnosticId);
                }

                if (includeBortzDifference && canonicalDifferences.BortzDifference is double bortzDifference)
                {
                    chronoBortzDifference = FormatSubmittedAgeDifference(bortzDifference);
                }
                else if (includeBortzDifference)
                {
                    _logger.LogWarning(
                        "Could not recompute submitted bortz age difference. SubmissionId={SubmissionId}",
                        diagnosticId);
                }
                AddReplyToIfValid(message, accountEmail, displayNameOrName);

                string? applicationProfileImageId = null;
                ApplicationImage? profileImage = null;
                var hasSubmittedProfileImage = ApplicationImages.IsSubmittedImageData(applicantData.ProfilePic);
                if (!string.IsNullOrWhiteSpace(applicantData.ProfilePic) && !hasSubmittedProfileImage
                    && (kind != SubmissionKind.EditRequest || applicantData.ProfilePic.AsSpan().TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase)))
                {
                    _logger.LogWarning(
                        "Application submission rejected because profile image was present but was not image data. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProfilePicDataUrlLength={ProfilePicDataUrlLength}",
                        diagnosticId,
                        submissionKind,
                        profilePicLength);
                    return await ProfileBadRequestWithStatsAsync("invalid_profile_image", "Please choose your profile picture again.").ConfigureAwait(false);
                }

                if (hasSubmittedProfileImage)
                {
                    var parsedProfile = ApplicationImages.Decode(applicantData.ProfilePic);
                    if (parsedProfile is null)
                    {
                        _logger.LogWarning(
                            "Application submission rejected because profile image could not be parsed. SubmissionId={SubmissionId} ProfilePicDataUrlLength={ProfilePicDataUrlLength}",
                            diagnosticId,
                            profilePicLength);
                        return await ProfileBadRequestWithStatsAsync("profile_image_parse_failed", "Please choose your profile picture again.").ConfigureAwait(false);
                    }

                    profileImage = _images.OptimizeProfile(parsedProfile, diagnosticId);
                    if (profileImage is null)
                        return await ProfileBadRequestWithStatsAsync("profile_image_processing_failed", "The profile image could not be processed. Please try another photo.").ConfigureAwait(false);

                    // Match the published portrait after optimization, including on a recovered receipt.
                    if (kind == SubmissionKind.Application)
                        applicationProfileImageId = Convert.ToHexStringLower(SHA256.HashData(profileImage.Bytes));
                }

                var paymentAmountUsd = hasFreePass ? 0m : applicantData.PaymentOffer?.AmountUsd ?? 0m;
                var paymentCurrency = string.IsNullOrWhiteSpace(applicantData.PaymentOffer?.Currency)
                    ? "USD"
                    : applicantData.PaymentOffer!.Currency!.Trim().ToUpperInvariant();
                var paymentDueText = hasFreePass
                    ? $"free pass ({paymentCurrency})"
                    : paymentAmountUsd <= 0m
                        ? $"free ({paymentCurrency})"
                        : $"{paymentCurrency} {paymentAmountUsd:0.##}";

                var requestedAmountUsd = paymentDecision.PaymentOffer?.AmountUsd ?? 0m;
                var paymentRequired = paymentDecision.PaymentRequired;
                paymentRequiredForStats = paymentRequired;
                string? archivedSubmissionPath = null;
                var auditEmailDelivered = false;

                long zipSizeBytes = 0;
                if (lab is not null)
                {
                    // Only the reviewed panel and redacted evidence may enter the reviewer ZIP.
                    applicantData.ProfilePic = null;
                    applicantData.PersonalLink = correctedPersonalLink;
                    applicantData.DisplayName = trimmedDisplayName;
                    var application = new LabApplication(folderKey, paymentDueText, applicantData, requestFingerprint);
                    if (!labs!.Apply(lab, application, profileImage!))
                        return Conflict("This lab application has already been submitted.");
                }
                else
                {
                    object? athleteJsonObject;
                    if (kind == SubmissionKind.ResultUpload)
                    {
                        athleteJsonObject = new { applicantData.Name, DisplayName = trimmedDisplayName, applicantData.Biomarkers };
                    }
                    else if (kind == SubmissionKind.EditRequest)
                    {
                        athleteJsonObject = new
                        {
                            applicantData.Name,
                            DisplayName = trimmedDisplayName,
                            applicantData.MediaContact,
                            applicantData.Division,
                            applicantData.Flag,
                            applicantData.Why,
                            PersonalLink = correctedPersonalLink
                        };
                    }
                    else
                    {
                        athleteJsonObject = PublicApplication(applicantData, trimmedDisplayName, correctedPersonalLink);
                    }

                    var attachmentFilename = $"{folderKey}.zip";
                    var zipPath = Path.Combine(submissionWorkspace.RootPath, attachmentFilename);
                    var crpNotes = GetReportedCrpNotes(applicantData);
                    await using (var archive = await ZipFile.OpenAsync(zipPath, ZipArchiveMode.Create, ct))
                    {
                        // Recovery can have just the ZIP. Keep private lab wording outside
                        // the files the reviewer extracts for publication.
                        archive.Comment = string.Join(Environment.NewLine, crpNotes);
                        await using (var json = await archive.CreateEntry("athlete.json").OpenAsync(ct))
                            await JsonSerializer.SerializeAsync(json, athleteJsonObject, CachedJsonSerializerOptions, ct);

                        if (profileImage is not null) await profileImage.WriteAsync(archive, folderKey, ct);

                        if (applicantData.ProofPics != null)
                        {
                            int idx = 1;
                            foreach (var b64 in applicantData.ProofPics)
                            {
                                var parsedProof = ApplicationImages.Decode(b64);
                                if (parsedProof is null)
                                {
                                    _logger.LogWarning(
                                        "Application submission rejected because proof image could not be parsed. SubmissionId={SubmissionId} ProofIndex={ProofIndex} ProofDataUrlLength={ProofDataUrlLength}",
                                        diagnosticId,
                                        idx,
                                        b64?.Length ?? 0);
                                    return await ProofBadRequestWithStatsAsync("proof_parse_failed", $"Proof image {idx} could not be read. Please upload a smaller image or PDF page and try again.", idx).ConfigureAwait(false);
                                }

                                var proofImage = _images.OptimizeProof(parsedProof, diagnosticId, idx);
                                if (proofImage is null)
                                    return await ProofBadRequestWithStatsAsync("proof_processing_failed", $"Proof image {idx} could not be processed. Please try another image or PDF page.", idx).ConfigureAwait(false);

                                await proofImage.WriteAsync(archive, $"proof_{idx}", ct);
                                idx++;
                            }

                            await TrackApplicationProofEventAsync(
                                outcome: "succeeded",
                                submissionKind: submissionKind,
                                proofCount: applicantData.ProofPics.Count,
                                errorCode: null,
                                proofIndex: null,
                                durationMs: ElapsedMilliseconds(startedAt),
                                ct: ct).ConfigureAwait(false);
                        }
                    }

                    // Only a finalized ZIP is eligible for timeout recovery.
                    recoverableZipPath = zipPath;
                    recoverableFolderKey = folderKey;
                    zipSizeBytes = new FileInfo(zipPath).Length;

                    // Read the ZIP directly while MailKit sends it. The workspace outlives the message.
                    await using var attachment = System.IO.File.OpenRead(zipPath);
                    builder.Attachments.Add(new MimePart("application", "zip")
                    {
                        Content = new MimeContent(attachment),
                        ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                        ContentTransferEncoding = ContentEncoding.Base64,
                        FileName = attachmentFilename
                    });

                    var emailBody = BuildApplicationAuditEmailBody(
                        applicantData,
                        accountEmail,
                        correctedPersonalLink,
                        folderKey,
                        attachmentFilename,
                        crpNotes,
                        paymentDueText,
                        chronoPhenoDifference,
                        chronoBortzDifference,
                        kind,
                        existingAthlete);
                    builder.TextBody = emailBody;

                    message.Body = builder.ToMessageBody();

                    // Send the admin notification email. If email auth is misconfigured, keep the
                    // already-packaged submission on disk and let the applicant continue.
                    try
                    {
                        await SendEmailThroughSmtpAsync(config, message, ct);
                        auditEmailDelivered = true;
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        try
                        {
                            archivedSubmissionPath = await PersistApplicationSubmissionArchiveAsync(zipPath, folderKey, submissionId, ct);
                        }
                        catch (Exception archiveEx) when (archiveEx is not OperationCanceledException)
                        {
                            _logger.LogError(
                                "Application submission email failed and archive could not be saved. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ExceptionType={ExceptionType}",
                                diagnosticId,
                                submissionKind,
                                archiveEx.GetType().Name);
                            return await StatusCodeWithStatsAsync(500, "application_archive_failed", "Internal server error: application could not be saved.").ConfigureAwait(false);
                        }

                        _logger.LogError(
                            "Application submission email failed after archive was saved. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ExceptionType={ExceptionType}",
                            diagnosticId,
                            submissionKind,
                            ex.GetType().Name);
                    }
                }

                try
                {
                    if (!paymentRequired)
                    {
                        var freeSubmissionResponse = new ApplicationSubmissionResponse(
                            Success: true,
                            PaymentRequired: false,
                            CheckoutLink: null,
                            InvoiceId: null,
                            ProfileImageId: applicationProfileImageId);
                        await CompleteSubmissionAsync(freeSubmissionResponse).ConfigureAwait(false);

                        await TryRecordDiscountSignupAsync(
                            applicantData,
                            accountEmail,
                            expectedAthleteSlug,
                            submissionId,
                            submissionKind,
                            requestedAmountUsd,
                            paymentCurrency,
                            paymentRequired: false,
                            invoiceId: null,
                            checkoutLink: null,
                            ct);

                        _logger.LogInformation(
                            "Application submission succeeded. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ZipSizeBytes={ZipSizeBytes} PaymentRequired={PaymentRequired} AuditEmailDelivered={AuditEmailDelivered} ArchiveSaved={ArchiveSaved}",
                            diagnosticId,
                            submissionKind,
                            applicantData.ProofPics?.Count ?? 0,
                            zipSizeBytes,
                            false,
                            auditEmailDelivered,
                            archivedSubmissionPath is not null);

                        await TrackApplicationSubmitEventAsync(
                            outcome: "succeeded",
                            submissionKind: submissionKind,
                            paymentRequired: false,
                            errorCode: null,
                            durationMs: ElapsedMilliseconds(startedAt),
                            metadata: new Dictionary<string, object?>
                            {
                                ["proofCount"] = applicantData.ProofPics?.Count ?? 0,
                                ["auditEmailDelivered"] = auditEmailDelivered,
                                ["archivedFallback"] = archivedSubmissionPath is not null
                            },
                            ct: ct).ConfigureAwait(false);

                        return Ok(freeSubmissionResponse);
                    }

                    var invoiceResult = await CreateBtcpayInvoiceAsync(
                        config,
                        applicantData,
                        requestedAmountUsd,
                        accountEmail,
                        kind,
                        ct, lab?.Id);

                    if (!invoiceResult.Success)
                    {
                        _logger.LogError(
                            "Application submission was saved but BTCPay invoice creation failed. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ZipSizeBytes={ZipSizeBytes} AuditEmailDelivered={AuditEmailDelivered} ArchiveSaved={ArchiveSaved}",
                            diagnosticId,
                            submissionKind,
                            zipSizeBytes,
                            auditEmailDelivered,
                            archivedSubmissionPath is not null);
                        var paymentUnavailableResponse = new ApplicationSubmissionResponse(
                            Success: true,
                            PaymentRequired: true,
                            CheckoutLink: null,
                            InvoiceId: null,
                            PaymentUnavailable: true,
                            ProfileImageId: applicationProfileImageId);
                        await CompleteSubmissionAsync(paymentUnavailableResponse).ConfigureAwait(false);

                        await TryRecordDiscountSignupAsync(
                            applicantData,
                            accountEmail,
                            expectedAthleteSlug,
                            submissionId,
                            submissionKind,
                            requestedAmountUsd,
                            paymentCurrency,
                            paymentRequired: true,
                            invoiceId: null,
                            checkoutLink: null,
                            ct);

                        await TrackApplicationPaymentEventAsync(
                            eventName: "payment_unavailable",
                            outcome: "failed",
                            submissionKind: submissionKind,
                            paymentRequired: true,
                            errorCode: "invoice_create_failed",
                            durationMs: ElapsedMilliseconds(startedAt),
                            ct: ct).ConfigureAwait(false);

                        await TrackApplicationSubmitEventAsync(
                            outcome: "succeeded",
                            submissionKind: submissionKind,
                            paymentRequired: true,
                            errorCode: null,
                            durationMs: ElapsedMilliseconds(startedAt),
                            metadata: new Dictionary<string, object?>
                            {
                                ["proofCount"] = applicantData.ProofPics?.Count ?? 0,
                                ["auditEmailDelivered"] = auditEmailDelivered,
                                ["archivedFallback"] = archivedSubmissionPath is not null,
                                ["paymentState"] = "unavailable"
                            },
                            ct: ct).ConfigureAwait(false);

                        return Ok(paymentUnavailableResponse);
                    }

                    var paidSubmissionResponse = new ApplicationSubmissionResponse(
                        Success: true,
                        PaymentRequired: invoiceResult.CheckoutLink is not null,
                        CheckoutLink: invoiceResult.CheckoutLink,
                        InvoiceId: invoiceResult.InvoiceId,
                        ProfileImageId: applicationProfileImageId);
                    await CompleteSubmissionAsync(paidSubmissionResponse).ConfigureAwait(false);

                    await TryRecordDiscountSignupAsync(
                        applicantData,
                        accountEmail,
                        expectedAthleteSlug,
                        submissionId,
                        submissionKind,
                        requestedAmountUsd,
                        paymentCurrency,
                        paymentRequired: true,
                        invoiceResult.InvoiceId,
                        invoiceResult.CheckoutLink,
                        ct);

                    _logger.LogInformation(
                        "Application submission succeeded. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ZipSizeBytes={ZipSizeBytes} PaymentRequired={PaymentRequired} AuditEmailDelivered={AuditEmailDelivered} ArchiveSaved={ArchiveSaved}",
                        diagnosticId,
                        submissionKind,
                        applicantData.ProofPics?.Count ?? 0,
                        zipSizeBytes,
                        true,
                        auditEmailDelivered,
                        archivedSubmissionPath is not null);

                    await TrackApplicationPaymentEventAsync(
                        eventName: "checkout_redirect_started",
                        outcome: "succeeded",
                        submissionKind: submissionKind,
                        paymentRequired: true,
                        errorCode: null,
                        durationMs: ElapsedMilliseconds(startedAt),
                        ct: ct).ConfigureAwait(false);

                    await TrackApplicationSubmitEventAsync(
                        outcome: "succeeded",
                        submissionKind: submissionKind,
                        paymentRequired: true,
                        errorCode: null,
                        durationMs: ElapsedMilliseconds(startedAt),
                        metadata: new Dictionary<string, object?>
                        {
                            ["proofCount"] = applicantData.ProofPics?.Count ?? 0,
                            ["auditEmailDelivered"] = auditEmailDelivered,
                            ["archivedFallback"] = archivedSubmissionPath is not null,
                            ["paymentState"] = "checkout_created"
                        },
                        ct: ct).ConfigureAwait(false);

                    return Ok(paidSubmissionResponse);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (acceptedResponse is not null)
                        return Ok(acceptedResponse);
                    _logger.LogError(
                        "Application submission failed. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ProofDataUrlLengths={ProofDataUrlLengths} ProfilePicDataUrlLength={ProfilePicDataUrlLength} ZipSizeBytes={ZipSizeBytes} ExceptionType={ExceptionType}",
                        diagnosticId,
                        submissionKind,
                        applicantData.ProofPics?.Count ?? 0,
                        string.Join(",", proofLengths),
                        profilePicLength,
                        zipSizeBytes,
                        ex.GetType().Name);
                    return await StatusCodeWithStatsAsync(500, "application_processing_failed", "Internal server error.").ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (acceptedResponse is not null)
            {
                return Ok(acceptedResponse);
            }
            catch (OperationCanceledException ex) when (processingTimeout.IsCancellationRequested)
            {
                string? recoveredArchivePath = null;
                if (!string.IsNullOrWhiteSpace(recoverableZipPath)
                    && !string.IsNullOrWhiteSpace(recoverableFolderKey)
                    && System.IO.File.Exists(recoverableZipPath))
                {
                    try
                    {
                        using var archiveTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        recoveredArchivePath = await PersistApplicationSubmissionArchiveAsync(
                            recoverableZipPath,
                            recoverableFolderKey,
                            submissionId,
                            archiveTimeout.Token).ConfigureAwait(false);
                    }
                    catch (Exception archiveEx)
                    {
                        _logger.LogError(
                            "Timed-out application package could not be preserved. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ExceptionType={ExceptionType}",
                            diagnosticId,
                            submissionKind,
                            archiveEx.GetType().Name);
                    }
                }

                _logger.LogError(
                    "Application submission exceeded its processing budget. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ArchiveSaved={ArchiveSaved} ExceptionType={ExceptionType}",
                    diagnosticId,
                    submissionKind,
                    applicantData.ProofPics?.Count ?? 0,
                    recoveredArchivePath is not null,
                    ex.GetType().Name);

                try
                {
                    using var statsTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await TrackApplicationSubmitEventAsync(
                        outcome: "failed",
                        submissionKind: submissionKind,
                        paymentRequired: paymentRequiredForStats,
                        errorCode: "application_processing_timeout",
                        durationMs: ElapsedMilliseconds(startedAt),
                        metadata: new Dictionary<string, object?>
                        {
                            ["proofCount"] = applicantData.ProofPics?.Count ?? 0,
                            ["archivedFallback"] = recoveredArchivePath is not null
                        },
                        ct: statsTimeout.Token).ConfigureAwait(false);
                }
                catch (Exception statsEx)
                {
                    _logger.LogWarning(
                        "Failed to record timed-out application submission statistics. SubmissionId={SubmissionId} ExceptionType={ExceptionType}",
                        diagnosticId,
                        statsEx.GetType().Name);
                }

                return StatusCode(
                    StatusCodes.Status504GatewayTimeout,
                    "The application submission took too long and was canceled.");
            }
        }

        [HttpPost("submission-status")]
        [EnableRateLimiting(PublicWorkLimits.Status)]
        [RequestTimeout(PublicRequestTimeoutPolicies.ApplicationSubmission)]
        public async Task<IActionResult> SubmissionStatus(
            [FromBody] ApplicationSubmissionStatusRequest request,
            CancellationToken ct)
        {
            Response.Headers.CacheControl = "no-store";

            var submissionId = request?.SubmissionId?.Trim();
            if (string.IsNullOrWhiteSpace(submissionId) || submissionId.Length > 80)
            {
                return BadRequest("A valid application submission ID is required.");
            }

            try
            {
                var completedResponse = await _applicationSubmissionRetries
                    .GetCompletedResponseAsync(submissionId, ct)
                    .ConfigureAwait(false);

                return completedResponse is null
                    ? NotFound(new { status = "pending" })
                    : Ok(completedResponse);
            }
            catch (SubmissionRecoveryException)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }

        [HttpGet("/api/payments/stripe/checkout/{orderId}")]
        public IActionResult RetiredStripeCheckout(string orderId)
        {
            Response.Headers.CacheControl = "no-store";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            var payment = _applicationPayments.GetByOrder(orderId);
            return payment?.InvoiceId?.StartsWith("stripe_", StringComparison.Ordinal) == true
                ? LocalRedirect("/review?checkout=unavailable")
                : NotFound();
        }

        private Task TrackApplicationSubmitEventAsync(
            string outcome,
            string submissionKind,
            bool? paymentRequired,
            string? errorCode,
            long? durationMs,
            IReadOnlyDictionary<string, object?>? metadata,
            CancellationToken ct)
        {
            var eventMetadata = BuildApplicationStatsMetadata(submissionKind, paymentRequired, metadata);
            return TrackApplicationEventAsync(
                "application_submit_" + outcome,
                component: "application",
                step: "submit",
                outcome: outcome,
                errorCode: errorCode,
                durationMs: durationMs,
                metadata: eventMetadata,
                ct: ct);
        }

        private Task TrackApplicationProofEventAsync(
            string outcome,
            string submissionKind,
            int proofCount,
            string? errorCode,
            int? proofIndex,
            long? durationMs,
            CancellationToken ct)
        {
            var metadata = BuildApplicationStatsMetadata(
                submissionKind,
                paymentRequired: null,
                new Dictionary<string, object?>
                {
                    ["proofCount"] = proofCount,
                    ["proofIndex"] = proofIndex
                });

            return TrackApplicationEventAsync(
                "proof_processing_" + outcome,
                component: "proof",
                step: "process",
                outcome: outcome,
                errorCode: errorCode,
                durationMs: durationMs,
                metadata: metadata,
                ct: ct);
        }

        private Task TrackApplicationPaymentEventAsync(
            string eventName,
            string outcome,
            string submissionKind,
            bool paymentRequired,
            string? errorCode,
            long? durationMs,
            CancellationToken ct)
        {
            var metadata = BuildApplicationStatsMetadata(
                submissionKind,
                paymentRequired,
                new Dictionary<string, object?>
                {
                    ["paymentProvider"] = "btcpay"
                });

            return TrackApplicationEventAsync(
                eventName,
                component: "payment",
                step: "checkout",
                outcome: outcome,
                errorCode: errorCode,
                durationMs: durationMs,
                metadata: metadata,
                ct: ct);
        }

        internal virtual Task TrackApplicationEventAsync(
            string eventName,
            string component,
            string step,
            string outcome,
            string? errorCode,
            long? durationMs,
            IReadOnlyDictionary<string, object?>? metadata,
            CancellationToken ct)
            => _statistics?.RecordServerEventAsync(
                eventName,
                HttpContext,
                flow: "application",
                route: Request?.Path.Value,
                component: component,
                step: step,
                outcome: outcome,
                errorCode: errorCode,
                durationMs: durationMs,
                metadata: metadata,
                ct: ct) ?? Task.CompletedTask;

        private static Dictionary<string, object?> BuildApplicationStatsMetadata(
            string submissionKind,
            bool? paymentRequired,
            IReadOnlyDictionary<string, object?>? extra)
        {
            var metadata = new Dictionary<string, object?>
            {
                ["submissionKind"] = string.IsNullOrWhiteSpace(submissionKind) ? "unknown" : submissionKind
            };

            if (paymentRequired.HasValue)
                metadata["paymentRequired"] = paymentRequired.Value;

            if (extra is not null)
            {
                foreach (var (key, value) in extra)
                    metadata[key] = value;
            }

            return metadata;
        }

        private static long ElapsedMilliseconds(long startTimestamp)
            => (long)Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;

        internal virtual async Task<string> PersistApplicationSubmissionArchiveAsync(
            string zipPath,
            string folderKey,
            string submissionId,
            CancellationToken ct)
        {
            var archiveRoot = Path.Combine(EnvironmentHelpers.GetDataDir(), "ApplicationSubmissions");
            PrivateFiles.CreateDirectory(archiveRoot);

            var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            var safeSubmissionId = SanitizeArchiveFilePart(submissionId, "submission");
            var safeFolderKey = SanitizeArchiveFilePart(folderKey, "athlete");
            var archivePath = Path.Combine(archiveRoot, $"{timestamp}_{safeSubmissionId}_{safeFolderKey}.zip");

            await using var source = System.IO.File.OpenRead(zipPath);
            await PrivateFiles.CopyNewAsync(source, archivePath, ct);
            return archivePath;
        }

        private static string SanitizeArchiveFilePart(string? value, string fallback)
        {
            var sanitized = SanitizeFileName(value ?? "");
            if (string.IsNullOrWhiteSpace(sanitized))
                sanitized = fallback;

            return sanitized.Length <= 80 ? sanitized : sanitized[..80].Trim('-', '_');
        }

        private async Task TryRecordDiscountSignupAsync(
            ApplicantData applicantData,
            string? accountEmail,
            string expectedAthleteSlug,
            string submissionId,
            string submissionKind,
            decimal requestedAmountUsd,
            string paymentCurrency,
            bool paymentRequired,
            string? invoiceId,
            string? checkoutLink,
            CancellationToken ct)
        {
            if (_discountSignupReports is null)
                return;
            if (!DiscountSignupReportService.ShouldTrackDiscountSignup(applicantData.Discount, submissionKind))
                return;

            try
            {
                await _discountSignupReports.RecordApplicationAsync(
                    new DiscountSignupApplication(
                        SubmissionId: submissionId,
                        DiscountCode: applicantData.Discount ?? "",
                        SubmittedAtUtc: DateTimeOffset.UtcNow,
                        ApplicantName: applicantData.Name?.Trim(),
                        DisplayName: string.IsNullOrWhiteSpace(applicantData.DisplayName) ? null : applicantData.DisplayName.Trim(),
                        AccountEmail: accountEmail,
                        ExpectedAthleteSlug: expectedAthleteSlug,
                        SubmissionKind: submissionKind,
                        RequestedAmount: requestedAmountUsd < 0m ? 0m : requestedAmountUsd,
                        RequestedCurrency: paymentCurrency,
                        PaymentRequired: paymentRequired,
                        InvoiceId: invoiceId,
                        CheckoutLink: checkoutLink),
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("Failed to record discount signup attribution. SubmissionId={SubmissionId} ExceptionType={ExceptionType}",
                    DiagnosticSubmissionId(submissionId), ex.GetType().Name);
            }
        }

        [HttpPost("submission-report")]
        [EnableRateLimiting(SubmissionLimits.ClientReport)]
        [RequestSizeLimit(32768)]
        public IActionResult SubmissionReport([FromBody] SubmissionReportData report)
        {
            if (report is null)
            {
                _logger.LogWarning("Empty application submission report received.");
                return BadRequest("Report is required.");
            }

            // Older clients include free-form server responses. Log only known labels
            // and upload sizes so a report cannot copy form data into diagnostics.
            var failed = string.Equals(report.Phase, "failed", StringComparison.OrdinalIgnoreCase);
            var phase = report.Phase is "started" or "payment-unavailable" ? report.Phase : "unknown";
            var page = report.PagePath is "/apply" or "/proofs" or "/edit-profile" ? report.PagePath : "unknown";
            var kind = report.SubmissionKind is "full-application" or "result-upload" or "edit-request"
                ? report.SubmissionKind : "unknown";
            var proofLengths = report.ProofDataUrlLengths is null
                ? ""
                : string.Join(",", report.ProofDataUrlLengths.Take(MaxProofImages));

            _logger.Log(failed ? LogLevel.Warning : LogLevel.Information,
                "Application submission client report {Result}. SubmissionId={SubmissionId} Phase={Phase} PagePath={PagePath} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ProofDataUrlLengths={ProofDataUrlLengths} ProfilePicDataUrlLength={ProfilePicDataUrlLength} JsonBodyLength={JsonBodyLength} ErrorType={ErrorType}",
                failed ? "failed" : "received",
                DiagnosticSubmissionId(report.SubmissionId),
                failed ? "failed" : phase, page, kind, report.ProofCount, proofLengths, report.ProfilePicDataUrlLength, report.JsonBodyLength,
                report.ErrorType is { } type && ReportErrorType().IsMatch(type) ? type : null);

            return Ok(new { success = true });
        }

        [GeneratedRegex(@"\A(?:HTTP [1-5][0-9]{2}|(?:Abort|Network|Syntax|Timeout|Type)?Error)\z")]
        private static partial Regex ReportErrorType();

        [GeneratedRegex(@"\Asubmission-[a-z0-9]{6,12}-[a-z0-9]{1,8}\z")]
        private static partial Regex LegacySubmissionId();

        // A valid receipt can resume a checkout. Correlate retries during this process
        // without giving readers of application or error logs the receipt itself.
        private static readonly RateLimitKeys SubmissionLogKeys = new();

        private static string? DiagnosticSubmissionId(string? value)
        {
            var normalized = Guid.TryParse(value, out var id) ? id.ToString("D")
                : value is not null && LegacySubmissionId().IsMatch(value) ? value : null;
            return normalized is null ? null : "ref-" + SubmissionLogKeys.For(normalized)[..16];
        }

        internal MimeMessage? BuildSubmissionConfirmationMessage(
            Config config,
            string? accountEmail,
            string? applicantName,
            SubmissionKind kind,
            bool isPro,
            string? checkoutLink = null,
            bool paymentUnavailable = false,
            string? labId = null)
        {
            if (string.IsNullOrWhiteSpace(accountEmail))
                return null;

            var trimmedEmail = accountEmail.Trim();
            if (!new EmailAddressAttribute().IsValid(trimmedEmail))
            {
                _logger.LogWarning("Skipping submission confirmation email because applicant email is invalid.");
                return null;
            }

            try
            {
                var message = new MimeMessage();
                message.From.Add(CreateConfiguredFromAddress(config, "Longevity World Cup"));
                message.To.Add(CreateSubmissionConfirmationRecipient(trimmedEmail));
                var content = SubmissionConfirmationEmail.Create(kind, applicantName, checkoutLink, paymentUnavailable, isPro, labId: labId);
                message.Subject = content.Subject;
                message.Body = new BodyBuilder
                {
                    TextBody = content.Text,
                    HtmlBody = content.Html
                }.ToMessageBody();

                return message;
            }
            catch (Exception ex)
            {
                _logger.LogError("Failed to prepare submission confirmation. ExceptionType={ExceptionType}", ex.GetType().Name);
                return null;
            }
        }

        internal static MailboxAddress CreateSubmissionConfirmationRecipient(string email)
        {
            return new MailboxAddress(string.Empty, email);
        }

        [HttpPost("payment-status")]
        [EnableRateLimiting(PublicWorkLimits.Status)]
        public async Task<IActionResult> PaymentStatus([FromBody] PaymentStatusRequest request, CancellationToken ct)
        {
            Response.Headers.CacheControl = "no-store";
            if (request == null || string.IsNullOrWhiteSpace(request.InvoiceId))
            {
                return BadRequest("invoiceId is required.");
            }

            var invoiceId = request.InvoiceId.Trim();
            if (invoiceId.Length > 128 || request.SubmissionId?.Length > 80 ||
                !_applicationPayments.MatchesCheckout(invoiceId, request.SubmissionId?.Trim()))
                return Unauthorized();

            Config config;
            try
            {
                config = await Config.LoadAsync() ?? throw new InvalidOperationException("Loaded configuration is null.");
            }
            catch (Exception ex)
            {
                _logger.LogError("Payment status check failed because configuration could not be loaded. ExceptionType={ExceptionType}", ex.GetType().Name);
                return StatusCode(500, "Failed to load configuration.");
            }

            using var dependencyTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            dependencyTimeout.CancelAfter(PublicRequestTimeoutPolicies.ApplicationExternalDependencyTimeout);
            var invoiceResult = await _btcpayInvoices.GetInvoiceAsync(config, invoiceId, dependencyTimeout.Token);
            if (!invoiceResult.Success)
            {
                return Ok(new
                {
                    checkedInvoice = false,
                    isPaid = false,
                    notificationSent = false,
                    alreadyNotified = false,
                    error = "Payment status unavailable."
                });
            }

            await TryUpdateDiscountSignupPaymentStatusAsync(invoiceId, invoiceResult, ct);

            // Browser callbacks only report status. The durable worker owns all notifications,
            // including when the applicant never comes back. Client-supplied names/emails cannot
            // enqueue historical invoices or alter the notification identity.
            var alreadyNotified = _applicationPayments.HasSentNotification(invoiceId)
                || await ApplicationPaymentStore.WasLegacyNotificationSentAsync(_environment.ContentRootPath, invoiceId, ct);

            return Ok(new
            {
                checkedInvoice = true,
                isPaid = invoiceResult.IsPaid,
                status = invoiceResult.Status,
                additionalStatus = invoiceResult.AdditionalStatus,
                notificationSent = false,
                alreadyNotified
            });
        }

        private async Task TryUpdateDiscountSignupPaymentStatusAsync(string invoiceId, BtcpayInvoiceLookupResult invoiceResult, CancellationToken ct)
        {
            if (_discountSignupReports is null)
                return;

            try
            {
                await _discountSignupReports.UpdatePaymentStatusForInvoiceAsync(
                    invoiceId,
                    invoiceResult,
                    DateTimeOffset.UtcNow,
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("Failed to update discount signup payment attribution. ExceptionType={ExceptionType}", ex.GetType().Name);
            }
        }

        internal async Task<(bool Success, string? CheckoutLink, string? InvoiceId, string? Error)> CreateBtcpayInvoiceAsync(
            Config config,
            ApplicantData applicantData,
            decimal requestedAmountUsd,
            string? accountEmail,
            SubmissionKind kind,
            CancellationToken ct,
            string? labId = null)
        {
            if (string.IsNullOrWhiteSpace(config.BTCPayBaseUrl))
                return (false, null, null, "BTCPayBaseUrl is missing in config.");
            if (string.IsNullOrWhiteSpace(config.BTCPayStoreId))
                return (false, null, null, "BTCPayStoreId is missing in config.");
            if (string.IsNullOrWhiteSpace(config.BTCPayGreenfieldApiKey))
                return (false, null, null, "BTCPayGreenfieldApiKey is missing in config.");

            var amount = requestedAmountUsd < 0m ? 0m : requestedAmountUsd;
            if (amount <= 0m)
                return (false, null, null, "Requested amount must be greater than zero.");

            var orderId = $"lwc-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
            var offerType = applicantData.PaymentOffer?.OfferType?.Trim();
            var source = applicantData.PaymentOffer?.Source?.Trim();
            var currency = string.IsNullOrWhiteSpace(applicantData.PaymentOffer?.Currency)
                ? "USD"
                : applicantData.PaymentOffer!.Currency!.Trim().ToUpperInvariant();

            var invoiceRequest = new BtcpayInvoiceCreateRequest(
                amount,
                currency,
                orderId,
                accountEmail,
                applicantData.Name?.Trim(),
                new Dictionary<string, object?>
                {
                    ["source"] = source,
                    ["offerType"] = offerType,
                    ["discountCode"] = applicantData.Discount,
                    ["discountPercent"] = applicantData.PaymentOffer?.DiscountPercent,
                    ["perfectGuessDiscount"] = applicantData.PaymentOffer?.PerfectGuessDiscount is true,
                    ["submissionType"] = kind switch
                    {
                        SubmissionKind.EditRequest => "edit",
                        SubmissionKind.ResultUpload => "result",
                        _ => "application"
                    },
                    ["submissionId"] = applicantData.SubmissionId,
                    ["athleteName"] = applicantData.Name?.Trim(),
                    ["buyerEmail"] = accountEmail
                },
                RedirectUrl: BuildReviewRedirectUrlForCurrentRequest(kind),
                RedirectAutomatically: true,
                ExpirationMinutes: BtcpayInvoiceClient.MaximumInvoiceExpirationMinutes);

            var registered = _applicationPayments.Register(config, invoiceRequest, DateTimeOffset.UtcNow, labId);

            using var dependencyTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            dependencyTimeout.CancelAfter(PublicRequestTimeoutPolicies.ApplicationExternalDependencyTimeout);

            try
            {
                if (!registered)
                {
                    // The provider may already have accepted an order when the server
                    // stopped before saving its receipt. Never issue a second invoice.
                    var existing = _applicationPayments.GetUniqueBySubmission(applicantData.SubmissionId!);
                    if (existing is null || !existing.BelongsToStore(config) ||
                        (existing.LabId is not null && existing.LabId != labId) ||
                        !string.Equals(existing.AccountEmail, accountEmail, StringComparison.OrdinalIgnoreCase))
                        return (false, null, null, "Could not identify the original lab order.");

                    var id = existing.InvoiceId;
                    if (id is null)
                    {
                        var found = await _btcpayInvoices.FindInvoiceByOrderIdAsync(config, existing.OrderId, dependencyTimeout.Token);
                        if (!found.Success || found.InvoiceId is null)
                            return (false, null, null, "Could not confirm the original lab invoice.");
                        id = found.InvoiceId;
                        _applicationPayments.AttachInvoice(existing.OrderId, id);
                    }
                    var original = existing.PaidInvoice ?? await _btcpayInvoices.GetInvoiceAsync(config, id, dependencyTimeout.Token);
                    if (original.Success && original.IsPaid) return (true, null, id, null);
                    if (!original.Success || original.Status != "New" || original.Amount != amount ||
                        !string.Equals(original.Currency, currency, StringComparison.OrdinalIgnoreCase) ||
                        string.IsNullOrWhiteSpace(original.CheckoutLink))
                        return (false, null, null, "Original lab checkout unavailable.");
                    return (true, BtcpayInvoiceClient.PreferDefaultPaymentMethod(original.CheckoutLink), id, null);
                }
                var invoiceResult = await _btcpayInvoices.CreateInvoiceAsync(config, invoiceRequest, dependencyTimeout.Token);
                if (invoiceResult.Success)
                    _applicationPayments.AttachInvoice(orderId, invoiceResult.InvoiceId!);
                return (invoiceResult.Success, invoiceResult.CheckoutLink, invoiceResult.InvoiceId, invoiceResult.Error);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return (false, null, null, "BTCPay invoice creation timed out.");
            }
        }

        internal string BuildReviewRedirectUrlForCurrentRequest(SubmissionKind kind)
        {
            var publicHost = Request.Host.Host.Equals("longevityworldcup.com", StringComparison.OrdinalIgnoreCase)
                || Request.Host.Host.Equals("www.longevityworldcup.com", StringComparison.OrdinalIgnoreCase);
            var origin = publicHost ? "https://longevityworldcup.com" : $"{Request.Scheme}://{Request.Host.Value}".TrimEnd('/');
            if (kind == SubmissionKind.ResultUpload)
                return $"{origin}/review?from=proof-upload";
            if (kind == SubmissionKind.EditRequest)
                return $"{origin}/review?from=edit-profile";
            return $"{origin}/review";
        }

        private static string? NormalizeSubmittedPersonalLink(string? value)
        {
            var trimmed = value?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
                return null;

            if (HasUriScheme(trimmed))
                return trimmed;

            if (LooksLikeSchemeLessDomain(trimmed))
                return "https://" + trimmed;

            return trimmed;
        }

        private static bool HasUriScheme(string value)
            => value.IndexOf(':') is var separator
               && separator > 0
               && Uri.CheckSchemeName(value[..separator]);

        private static bool LooksLikeSchemeLessDomain(string value)
        {
            if (value.Any(char.IsWhiteSpace) || value.StartsWith('/') || value.StartsWith('?') || value.StartsWith('#'))
                return false;

            var hostEnd = value.IndexOfAny(new[] { '/', '?', '#' });
            var host = hostEnd >= 0 ? value[..hostEnd] : value;
            return host.Contains('.') && !host.StartsWith('.') && !host.EndsWith('.');
        }

        private async Task SubscribeApplicantAsync(string email, CancellationToken ct)
        {
            try
            {
                var error = await NewsletterService.SubscribeAsync(email, _logger, _environment, ct).ConfigureAwait(false);
                if (error is null)
                    _logger.LogInformation("Successfully subscribed applicant email to the newsletter.");
                else if (error.Contains("already subscribed", StringComparison.OrdinalIgnoreCase))
                    _logger.LogInformation("The applicant email is already subscribed to the newsletter.");
                else
                    _logger.LogWarning("Failed to subscribe applicant email to the newsletter.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("Failed to subscribe applicant email to the newsletter. ExceptionType={ExceptionType}", ex.GetType().Name);
            }
        }

        private static DateOfBirthData? TryReadExistingAthleteDateOfBirth(
            IReadOnlyDictionary<string, string?> existingFields)
        {
            if (!existingFields.TryGetValue("DateOfBirth", out var serializedDateOfBirth)
                || string.IsNullOrWhiteSpace(serializedDateOfBirth))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<DateOfBirthData>(serializedDateOfBirth);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string FormatSubmittedAgeDifference(double difference)
            => difference.ToString("0.00", CultureInfo.InvariantCulture);

        private static void AddReplyToIfValid(MimeMessage message, string? accountEmail, string? displayName)
        {
            var normalizedEmail = SubmissionEmail.Normalize(accountEmail);
            if (normalizedEmail is null)
                return;

            message.ReplyTo.Clear();
            message.ReplyTo.Add(new MailboxAddress(displayName?.Trim() ?? string.Empty, normalizedEmail));
        }

        private static string BuildApplicationSubject(string? applicantName)
        {
            return SmtpApplicationPaymentEmailSender.BuildSubject(applicantName);
        }

        internal static object PublicApplication(ApplicantData data, string? displayName, string? link) => new
        {
            data.Name, DisplayName = displayName, data.MediaContact, data.DateOfBirth, data.Biomarkers,
            data.Division, data.Flag, data.Why, PersonalLink = link
        };

        internal static string BuildApplicationAuditEmailBody(
            ApplicantData applicantData,
            string? accountEmail,
            string? correctedPersonalLink,
            string folderKey,
            string? attachmentFilename,
            List<string> crpNotes,
            string paymentDueText,
            string? chronoPhenoDifference,
            string? chronoBortzDifference,
            SubmissionKind kind,
            ExistingApplicationAthlete? existingAthlete,
            int? labPageCount = null,
            DateTimeOffset? submittedAt = null)
        {
            // The reviewer publishes the ZIP's folder key. A second pass over
            // the name can collapse separators and point to a different athlete.
            var profileSlug = BuildExpectedAthleteSlug(folderKey).Replace('_', '-');
            var profileUrl = $"{SitemapService.SiteBaseUrl}/athlete/{profileSlug}";
            var submittedAtUtc = submittedAt ?? DateTimeOffset.UtcNow;
            var updateType = kind switch
            {
                SubmissionKind.ResultUpload => "Results submission",
                SubmissionKind.EditRequest => "Profile metadata update",
                _ => "Full athlete application"
            };
            var submissionKind = kind != SubmissionKind.Application
                ? "Update"
                : "New submission";

            var changedFields = BuildChangedFieldSummary(
                applicantData,
                correctedPersonalLink,
                kind,
                existingAthlete?.Fields);

            var sb = new StringBuilder();
            // Assisted applications already include the contact above this audit.
            if (labPageCount is null)
                AppendLegacyApplicationEmailIntro(
                    sb,
                    accountEmail,
                    paymentDueText,
                    chronoPhenoDifference,
                    chronoBortzDifference,
                    kind);

            sb.AppendLine("Audit summary")
                .AppendLine()
                .AppendLine($"Athlete name: {FormatAuditValue(applicantData.Name)}");
            if (labPageCount is null)
                sb.AppendLine($"Account email: {FormatAuditValue(accountEmail)}");
            sb.AppendLine($"Profile URL: {profileUrl}")
                .AppendLine($"Profile slug: {profileSlug}")
                .AppendLine($"Archive folder key: {folderKey}")
                .AppendLine($"Update type: {updateType}")
                .AppendLine($"Submission kind: {submissionKind}")
                .AppendLine($"Submitted at: {submittedAtUtc:yyyy-MM-dd HH:mm:ss 'UTC'}");
            if (attachmentFilename is not null)
                sb.AppendLine($"Attachment filename: {attachmentFilename}");
            sb.AppendLine($"Payment due: {paymentDueText}")
                .AppendLine($"Payment source: {FormatAuditValue(applicantData.PaymentOffer?.Source)}")
                .AppendLine($"Payment offer type: {FormatAuditValue(applicantData.PaymentOffer?.OfferType)}")
                .AppendLine($"Free pass: {FormatFreePassAuditValue(applicantData.FreePass)}")
                .AppendLine($"Discount: {FormatDiscountAuditValue(applicantData.Discount)}")
                .AppendLine($"Perfect guess discount: {(applicantData.PaymentOffer?.PerfectGuessDiscount is true ? "yes" : "no")}")
                .AppendLine()
                .AppendLine("Changed fields:")
                .AppendLine(changedFields)
                .AppendLine()
                .AppendLine("Submitted biomarkers/results summary:")
                .AppendLine(BuildBiomarkerResultsSummary(
                    applicantData,
                    chronoPhenoDifference,
                    chronoBortzDifference,
                    labPageCount));
            foreach (var note in crpNotes)
                sb.AppendLine(note);

            return sb.ToString();
        }

        private static string FormatFreePassAuditValue(string? freePass)
        {
            if (freePass is null)
                return "none";

            var trimmed = freePass.Trim();
            return string.IsNullOrEmpty(trimmed)
                ? "present (empty value)"
                : FormatAuditValue(TrimForLog(trimmed, 500));
        }

        private static string FormatDiscountAuditValue(string? discount)
        {
            if (discount is null)
                return "none";

            return discount == MightyKlausDiscountCode
                ? $"{MightyKlausDiscountCode} ({MightyKlausDiscountPercent:0.##}% reusable Pro discount)"
                : FormatAuditValue(TrimForLog(discount, 500));
        }

        private static void AppendLegacyApplicationEmailIntro(
            StringBuilder sb,
            string? accountEmail,
            string paymentDueText,
            string? chronoPhenoDifference,
            string? chronoBortzDifference,
            SubmissionKind kind)
        {
            if (kind == SubmissionKind.ResultUpload)
            {
                sb.AppendLine("New biological age result received.")
                    .AppendLine($"Payment due: {paymentDueText}");
            }
            else if (kind == SubmissionKind.EditRequest)
            {
                sb.AppendLine("Update profile request...");
            }
            else
            {
                sb.AppendLine($"Account email: {FormatAuditValue(accountEmail)}")
                    .AppendLine($"Payment due: {paymentDueText}");
            }

            if (!string.IsNullOrWhiteSpace(chronoPhenoDifference))
                sb.AppendLine($"Pheno age difference: {chronoPhenoDifference.Trim()}");
            if (!string.IsNullOrWhiteSpace(chronoBortzDifference))
                sb.AppendLine($"Bortz age difference: {chronoBortzDifference.Trim()}");

            sb.AppendLine();
        }

        private static string BuildChangedFieldSummary(
            ApplicantData applicantData,
            string? correctedPersonalLink,
            SubmissionKind kind,
            IReadOnlyDictionary<string, string?>? existing)
        {
            var fields = new List<string>();

            if (kind == SubmissionKind.ResultUpload)
            {
                if (applicantData.Biomarkers?.Any() is true)
                    fields.Add($"- Biomarkers/results: {applicantData.Biomarkers.Count} record(s) submitted");
                if (applicantData.ProofPics?.Any() is true)
                    fields.Add($"- Proof attachments: {applicantData.ProofPics.Count} file(s) submitted");
                if (!string.IsNullOrWhiteSpace(applicantData.ChronoPhenoDifference))
                    fields.Add("- Pheno age result");
                if (!string.IsNullOrWhiteSpace(applicantData.ChronoBortzDifference))
                    fields.Add("- Bortz age result");
            }
            else if (kind == SubmissionKind.EditRequest)
            {
                if (ApplicationImages.IsSubmittedImageData(applicantData.ProfilePic))
                    fields.Add("- Profile picture: new image submitted");

                if (existing is { Count: > 0 })
                {
                    AddChangedField(fields, "Division", existing.GetValueOrDefault("Division"), applicantData.Division);
                    AddChangedField(fields, "Flag", existing.GetValueOrDefault("Flag"), applicantData.Flag);
                    AddChangedField(fields, "Personal link", existing.GetValueOrDefault("PersonalLink"), correctedPersonalLink);
                    AddChangedField(fields, "Media contact", existing.GetValueOrDefault("MediaContact"), applicantData.MediaContact);
                    AddChangedField(fields, "Why", existing.GetValueOrDefault("Why"), applicantData.Why);
                    AddChangedField(fields, "Display name", existing.GetValueOrDefault("DisplayName"), applicantData.DisplayName);
                }
                else
                {
                    AddSubmittedField(fields, "Division", applicantData.Division);
                    AddSubmittedField(fields, "Flag", applicantData.Flag);
                    AddSubmittedField(fields, "Personal link", correctedPersonalLink);
                    AddSubmittedField(fields, "Media contact", applicantData.MediaContact);
                    AddSubmittedField(fields, "Why", applicantData.Why);
                    AddSubmittedField(fields, "Display name", applicantData.DisplayName);
                    if (fields.Count == 0)
                        fields.Add("- Current athlete record was not found for comparison");
                }
            }
            else
            {
                AddSubmittedField(fields, "Name", applicantData.Name);
                AddSubmittedField(fields, "Display name", applicantData.DisplayName);
                AddSubmittedField(fields, "Division", applicantData.Division);
                AddSubmittedField(fields, "Flag", applicantData.Flag);
                AddSubmittedField(fields, "Personal link", correctedPersonalLink);
                AddSubmittedField(fields, "Media contact", applicantData.MediaContact);
                AddSubmittedField(fields, "Why", applicantData.Why);
                if (applicantData.DateOfBirth is not null)
                    fields.Add("- Date of birth");
                if (ApplicationImages.IsSubmittedImageData(applicantData.ProfilePic))
                    fields.Add("- Profile picture");
                if (applicantData.Biomarkers?.Any() is true)
                    fields.Add($"- Biomarkers/results: {applicantData.Biomarkers.Count} record(s) submitted");
                if (applicantData.ProofPics?.Any() is true)
                    fields.Add($"- Proof attachments: {applicantData.ProofPics.Count} file(s) submitted");
            }

            return fields.Count == 0
                ? "- No changed fields were detected from the submitted payload"
                : string.Join(Environment.NewLine, fields);
        }

        private static string BuildBiomarkerResultsSummary(
            ApplicantData applicantData,
            string? chronoPhenoDifference,
            string? chronoBortzDifference,
            int? labPageCount)
        {
            var lines = new List<string>();

            if (!string.IsNullOrWhiteSpace(chronoPhenoDifference))
                lines.Add($"- Pheno age difference: {chronoPhenoDifference.Trim()}");
            if (!string.IsNullOrWhiteSpace(chronoBortzDifference))
                lines.Add($"- Bortz age difference: {chronoBortzDifference.Trim()}");

            var biomarkers = applicantData.Biomarkers;
            if (biomarkers?.Any() is true)
            {
                lines.Add($"- Biomarker records submitted: {biomarkers.Count}");
                foreach (var (biomarker, index) in biomarkers.Select((value, index) => (value, index)))
                {
                    var metrics = GetSubmittedBiomarkerMetrics(biomarker);
                    var date = string.IsNullOrWhiteSpace(biomarker.Date) ? "date not provided" : biomarker.Date.Trim();
                    lines.Add($"- Record {index + 1} ({date}): {metrics}");
                }
            }
            else
            {
                lines.Add(labPageCount is null ? "- No biomarkers submitted" : "- Results pending");
            }

            var proofCount = labPageCount ?? applicantData.ProofPics?.Count ?? 0;
            lines.Add($"- Proof files submitted: {proofCount}");

            return string.Join(Environment.NewLine, lines);
        }

        [GeneratedRegex(@"\A(?:< *|less +than +)(?<limit>[0-9]*[.,]?[0-9]+) (?<unit>mg/(?:dL|L))\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex ReportedCrpLimit();

        private static List<string> GetReportedCrpNotes(ApplicantData applicant)
        {
            var notes = new List<string>();
            if (applicant.CrpReports is null || applicant.Biomarkers is null) return notes;
            foreach (var panel in applicant.Biomarkers)
            {
                if (panel.Date is null || panel.CrpMgL is not double score || score <= 0 ||
                    !applicant.CrpReports.TryGetValue(panel.Date, out var reported) ||
                    reported is null || reported.Length > 96) continue;

                var isNegative = reported.Equals("negative", StringComparison.OrdinalIgnoreCase);
                double limit = 1;
                if (!isNegative)
                {
                    var match = ReportedCrpLimit().Match(reported);
                    if (!match.Success || !double.TryParse(match.Groups["limit"].Value.Replace(',', '.'),
                        NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out limit)) continue;
                    if (match.Groups["unit"].Value.Equals("mg/dL", StringComparison.OrdinalIgnoreCase)) limit *= 10;
                }
                if (!double.IsFinite(limit) || limit <= 0 || Math.Abs(limit - score) > score * 1e-14) continue;
                var basis = isNegative ? "its default of " : "";
                notes.Add(FormattableString.Invariant(
                    $"CRP ({panel.Date}): lab reported {reported}. LWC used {basis}{score} mg/L for scoring."));
            }
            return notes;
        }

        private static readonly PropertyInfo[] BiomarkerProperties = typeof(BiomarkerData).GetProperties();

        private static IEnumerable<(string Name, double Value)> SubmittedBiomarkerValues(BiomarkerData biomarker)
        {
            foreach (var property in BiomarkerProperties)
                if (property.GetValue(biomarker) is double value)
                    yield return (property.Name, value);
        }

        private static string GetSubmittedBiomarkerMetrics(BiomarkerData biomarker)
        {
            var metrics = SubmittedBiomarkerValues(biomarker)
                .Select(item => $"{item.Name}={item.Value.ToString(CultureInfo.InvariantCulture)}")
                .ToList();

            return metrics.Count == 0
                ? "no metric values provided"
                : string.Join(", ", metrics);
        }

        internal sealed record ExistingApplicationAthlete(string FolderKey, string Slug, IReadOnlyDictionary<string, string?> Fields, JsonObject? Snapshot);

        internal static ExistingApplicationAthlete? ReadExistingAthlete(
            IWebHostEnvironment environment,
            string folderKey,
            string? athleteName,
            IAthleteSnapshotProvider? snapshots)
        {
            var athletesRoot = Path.Combine(environment.WebRootPath, "athletes");
            if (!Directory.Exists(athletesRoot))
                return null;

            var folders = AthleteFiles.MatchingFolders(athletesRoot, folderKey).Take(2).ToArray();
            if (folders.Length > 1) return null;
            if (folders.Length == 1)
            {
                // A damaged direct match cannot authorize using somebody else's
                // contact, proof history or Pro benefits under the same name.
                var path = Path.Combine(athletesRoot, folders[0], "athlete.json");
                var fields = TryReadAthleteJsonFields(path);
                return fields is null ? null : FromFile(path, fields);
            }

            if (string.IsNullOrWhiteSpace(athleteName))
                return null;

            var name = athleteName.Trim();
            ExistingApplicationAthlete? match = null;
            foreach (var path in Directory.EnumerateFiles(athletesRoot, "athlete.json", SearchOption.AllDirectories))
            {
                var fields = TryReadAthleteJsonFields(path, name);
                if (fields is null)
                    continue;

                // A batch may contain nested profiles. The reviewer applies the
                // ZIP to a single folder under /athletes, so a nested match
                // could give a different profile this athlete's contact details.
                if (match is not null || Path.GetDirectoryName(Path.GetDirectoryName(path)) != athletesRoot)
                    return null;
                match = FromFile(path, fields);
            }

            if (match is not null && AthleteFiles.MatchingFolders(athletesRoot, match.FolderKey).Skip(1).Any())
                return null;
            return match;

            ExistingApplicationAthlete FromFile(string path, Dictionary<string, string?> fields)
            {
                var folder = Path.GetFileName(Path.GetDirectoryName(path))!;
                var slug = BuildExpectedAthleteSlug(folder);
                return new(folder, slug, fields, snapshots?.GetAthleteSnapshot(slug));
            }
        }

        private sealed record ProfileName(string? Name, string? DisplayName);

        private static Dictionary<string, string?>? TryReadAthleteJsonFields(string path, string? name = null)
        {
            try
            {
                var bytes = AthleteFiles.JsonUtf8(System.IO.File.ReadAllBytes(path));
                if (name is not null)
                {
                    // Only materialize contact, reports and payment details for a
                    // matching profile, from the same bytes that matched the name.
                    var identity = JsonSerializer.Deserialize<ProfileName>(bytes, JsonSerializerOptions.Web);
                    if (!string.Equals(identity?.Name, name, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(identity?.DisplayName, name, StringComparison.OrdinalIgnoreCase))
                        return null;
                }

                using var document = JsonDocument.Parse(bytes);
                if (document.RootElement.ValueKind != JsonValueKind.Object) return null;

                var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    fields[property.Name] = property.Value.ValueKind switch
                    {
                        JsonValueKind.String => property.Value.GetString(),
                        JsonValueKind.Null => null,
                        JsonValueKind.Undefined => null,
                        _ => property.Value.ToString()
                    };
                }
                return fields.Count == 0 ? null : fields;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        private static void AddChangedField(List<string> fields, string label, string? previousValue, string? submittedValue)
        {
            var normalizedPrevious = NormalizeAuditValue(previousValue);
            var normalizedSubmitted = NormalizeAuditValue(submittedValue);
            if (string.Equals(normalizedPrevious, normalizedSubmitted, StringComparison.Ordinal))
                return;

            fields.Add($"- {label}: {FormatAuditValue(previousValue)} -> {FormatAuditValue(submittedValue)}");
        }

        private static void AddSubmittedField(List<string> fields, string label, string? submittedValue)
        {
            if (!string.IsNullOrWhiteSpace(submittedValue))
                fields.Add($"- {label}: {FormatAuditValue(submittedValue)}");
        }

        private static string NormalizeAuditValue(string? value)
        {
            return (value ?? string.Empty).Trim();
        }

        private static string FormatAuditValue(string? value)
        {
            var normalized = NormalizeAuditValue(value);
            if (string.IsNullOrWhiteSpace(normalized))
                return "not provided";

            const int maxLength = 240;
            return normalized.Length <= maxLength
                ? normalized
                : normalized[..maxLength] + "...";
        }

        private static string BuildExpectedAthleteSlug(string folderKey)
        {
            return string.IsNullOrWhiteSpace(folderKey) ? "unknown" : AthleteFiles.Slug(folderKey);
        }

        internal virtual Task<Config> LoadSubmissionConfigAsync() => Config.LoadAsync();

        internal virtual async Task SendEmailThroughSmtpAsync(Config config, MimeMessage message, CancellationToken ct = default)
        {
            var smtpServer = RequireConfiguredValue(config.SmtpServer, nameof(config.SmtpServer));
            var smtpUser = RequireConfiguredValue(config.SmtpUser, nameof(config.SmtpUser));
            var smtpPort = RequireConfiguredPort(config.SmtpPort, nameof(config.SmtpPort));
            var smtpPassword = config.GetSmtpPassword();

            using var client = new SmtpClient();
            client.Timeout = checked((int)PublicRequestTimeoutPolicies.ApplicationExternalDependencyTimeout.TotalMilliseconds);
            await client.ConnectAsync(smtpServer, smtpPort, SecureSocketOptions.StartTls, ct);

            await client.AuthenticateAsync(smtpUser, smtpPassword, ct);

            await SmtpMessageDelivery.SendAsync(client, message, _logger, ct);
        }

        private static MailboxAddress CreateConfiguredFromAddress(Config config, string? displayName)
        {
            return new MailboxAddress(displayName ?? string.Empty, RequireConfiguredValue(config.EmailFrom, nameof(config.EmailFrom)));
        }

        private static MailboxAddress CreateConfiguredToAddress(Config config)
        {
            return new MailboxAddress(string.Empty, RequireConfiguredValue(config.EmailTo, nameof(config.EmailTo)));
        }

        private static string RequireConfiguredValue(string? value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"{name} is not configured.");

            return value.Trim();
        }

        private static int RequireConfiguredPort(int value, string name)
        {
            if (value <= 0)
                throw new InvalidOperationException($"{name} must be configured with a positive port.");

            return value;
        }

        private static string NormalizeSubmissionId(string? value)
        {
            var trimmed = value?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
                return Guid.NewGuid().ToString("N");

            return TrimForLog(trimmed, 80);
        }

        private static string CreateApplicationSubmissionFingerprint(ApplicantData applicantData)
        {
            // Retried submissions must hash the same JSON as existing receipts, including
            // indentation and escaping. Stream it to avoid a second copy of every proof.
            using var hash = SHA256.Create();
            using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
            JsonSerializer.Serialize(stream, applicantData, CachedJsonSerializerOptions);
            stream.FlushFinalBlock();
            return Convert.ToHexString(hash.Hash!);
        }

        private void LogAuthoritativePaymentDecision(
            string? submissionId,
            ApplicationPaymentDecision paymentDecision,
            PaymentOfferData? submittedPaymentOffer)
        {
            var authoritativeOffer = paymentDecision.PaymentOffer;
            if (authoritativeOffer is null)
            {
                if (submittedPaymentOffer is not null)
                {
                    _logger.LogInformation(
                        "Ignored a client payment offer for a free application flow. SubmissionId={SubmissionId} PricingKind={PricingKind} SubmittedAmountUsd={SubmittedAmountUsd}",
                        submissionId,
                        paymentDecision.PricingKind,
                        submittedPaymentOffer.AmountUsd);
                }

                return;
            }

            var submittedOfferMatches = submittedPaymentOffer is not null
                && string.Equals(submittedPaymentOffer.Source?.Trim(), authoritativeOffer.Source, StringComparison.Ordinal)
                && string.Equals(submittedPaymentOffer.OfferType?.Trim(), authoritativeOffer.OfferType, StringComparison.OrdinalIgnoreCase)
                && string.Equals(submittedPaymentOffer.Currency?.Trim(), authoritativeOffer.Currency, StringComparison.OrdinalIgnoreCase)
                && submittedPaymentOffer.AmountUsd == authoritativeOffer.AmountUsd;
            if (submittedOfferMatches)
                return;

            _logger.LogWarning(
                "Replaced a missing or mismatched client payment offer with authoritative pricing. SubmissionId={SubmissionId} PricingKind={PricingKind} SubmittedAmountUsd={SubmittedAmountUsd} AuthoritativeSource={AuthoritativeSource} AuthoritativeAmountUsd={AuthoritativeAmountUsd}",
                submissionId,
                paymentDecision.PricingKind,
                submittedPaymentOffer?.AmountUsd,
                authoritativeOffer.Source,
                authoritativeOffer.AmountUsd);
        }

        private static IReadOnlyList<int> GetDataUrlLengths(IReadOnlyList<string>? values)
        {
            if (values is null || values.Count == 0)
                return Array.Empty<int>();

            return values.Select(value => value?.Length ?? 0).ToArray();
        }

        private static int? GetDataUrlLength(string? value)
        {
            return string.IsNullOrEmpty(value) ? null : value.Length;
        }

        private static string TrimForLog(string? value, int maxLength)
        {
            var singleLine = (value ?? "")
                .Replace("\r", "\\r", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal)
                .Trim();
            return singleLine.Length <= maxLength ? singleLine : singleLine[..maxLength];
        }

        private static string? NormalizeFreePassValue(string? value)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        private static string? NormalizeDiscountValue(string? value)
        {
            return DiscountCodes.Normalize(value);
        }

        private static bool IsValidDateOfBirth(DateOfBirthData dateOfBirth)
        {
            return dateOfBirth.Year is >= 1 and <= 9999
                && dateOfBirth.Month is >= 1 and <= 12
                && dateOfBirth.Day >= 1
                && dateOfBirth.Day <= DateTime.DaysInMonth(dateOfBirth.Year, dateOfBirth.Month)
                && new DateTime(dateOfBirth.Year, dateOfBirth.Month, dateOfBirth.Day, 0, 0, 0, DateTimeKind.Utc) <= DateTime.UtcNow.Date;
        }

        private static bool IsFutureDateOfBirth(DateOfBirthData dateOfBirth)
        {
            if (dateOfBirth.Year is < 1 or > 9999
                || dateOfBirth.Month is < 1 or > 12
                || dateOfBirth.Day < 1
                || dateOfBirth.Day > DateTime.DaysInMonth(dateOfBirth.Year, dateOfBirth.Month))
            {
                return false;
            }

            return new DateTime(dateOfBirth.Year, dateOfBirth.Month, dateOfBirth.Day, 0, 0, 0, DateTimeKind.Utc) > DateTime.UtcNow.Date;
        }

        private static bool HasRequiredBiomarkerDates(IEnumerable<BiomarkerData> biomarkers)
        {
            return biomarkers.All(biomarker => biomarker is not null && !string.IsNullOrWhiteSpace(biomarker.Date));
        }

        private static bool HasValidBiomarkerDates(IEnumerable<BiomarkerData> biomarkers)
        {
            return biomarkers.All(biomarker => BloodDrawRules.HasDate(biomarker?.Date));
        }

        private static bool HasCompleteSubmittedBiomarkerResults(
            IEnumerable<BiomarkerData> biomarkers,
            string? chronoPhenoDifference,
            string? chronoBortzDifference,
            out string errorMessage)
        {
            errorMessage = "";

            if (!string.IsNullOrWhiteSpace(chronoBortzDifference))
            {
                if (!biomarkers.All(BiomarkerPanelRequirements.HasCompleteBortzPanel))
                {
                    errorMessage = "Submitted bortz age results require all Bortz biomarkers.";
                    return false;
                }

                return true;
            }

            if (!string.IsNullOrWhiteSpace(chronoPhenoDifference)
                && !biomarkers.All(BiomarkerPanelRequirements.HasCompletePhenoPanel))
            {
                errorMessage = "Submitted pheno age results require all pheno biomarkers.";
                return false;
            }

            return true;
        }
    }

    public sealed class PaymentStatusRequest
    {
        public string? InvoiceId { get; set; }
        public string? SubmissionId { get; set; }
        public string? ApplicantName { get; set; }
        public string? AccountEmail { get; set; }
        public string? SubmissionType { get; set; }
    }

    public sealed class ApplicationSubmissionStatusRequest
    {
        public string? SubmissionId { get; set; }
    }
}
