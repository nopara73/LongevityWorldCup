using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Mvc;
using MimeKit;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;
using System.Diagnostics;
using System.Globalization;
using System.ComponentModel.DataAnnotations;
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
        IAthleteSnapshotProvider? athleteSnapshots = null) : ControllerBase
    {
        private readonly IWebHostEnvironment _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        private readonly ILogger<ApplicationController> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        private readonly ApplicationSubmissionRetryStore _applicationSubmissionRetries = applicationSubmissionRetries ?? throw new ArgumentNullException(nameof(applicationSubmissionRetries));
        private readonly DiscountSignupReportService? _discountSignupReports = discountSignupReports;
        private readonly IBtcpayInvoiceClient _btcpayInvoices = btcpayInvoices;
        private readonly ApplicationPaymentStore _applicationPayments = applicationPayments;
        private readonly SiteStatisticsService? _statistics = statistics;
        private readonly IAthleteSnapshotProvider? _athleteSnapshots = athleteSnapshots;
        private const string DefaultCommunitySlackInviteUrl = "https://join.slack.com/t/tumblebit/shared_invite/zt-2wzmjg6tg-PRup8nbL7GxViJzofNoBFQ";
        private const string CommunitySlackInvitationText = "Want to hang out with other longevity athletes? Join the #longevity-world-cup room on the TumbleBit Slack!";
        private const string ProMerchCouponCode = "TR784DS7";
        private const string ProMerchStoreUrl = "https://merch.longevityworldcup.com/";
        private const string ProMerchCouponHeading = "Your Pro athlete perk: 10% off all merch";
        private const string ProMerchCouponText = ProMerchCouponHeading + "\n\n" +
            "Use " + ProMerchCouponCode + " at checkout in the Longevity World Cup merch store (" + ProMerchStoreUrl + "). The code doesn’t expire.\n\n" +
            "Thanks to Klaus Townsend for making this possible!";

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

        private const int MaxBase64Length = 10 * 1024 * 1024; // 10 MB
        private const int MaxProofImages = 37;
        private const int ProfileImageMaxDimension = 2048;
        private const int ProofImageMaxDimension = 2560;
        private const int ExistingWebpProfilePassthroughBytes = 4 * 1024 * 1024;
        private const int ExistingWebpProofPassthroughBytes = 2 * 1024 * 1024;
        private const string MightyKlausDiscountCode = DiscountCodes.MightyKlaus;
        private const decimal MightyKlausDiscountPercent = DiscountCodes.MightyKlausPercent;

        // Helper method to parse Base64 image strings and extract bytes, content type, and extension
        private static (byte[]? bytes, string? contentType, string? extension) ParseBase64Image(string base64String)
        {
            if (string.IsNullOrWhiteSpace(base64String) || base64String.Length > MaxBase64Length)
            {
                return (null, null, null);
            }

            try
            {
                var match = DataUriRegex().Match(base64String);
                if (match.Success)
                {
                    string contentType = match.Groups["type"].Value;
                    string base64Data = match.Groups["data"].Value;
                    byte[] bytes = Convert.FromBase64String(base64Data);

                    var detected = DetectImageFormat(bytes);
                    if (detected.HasValue)
                    {
                        return (bytes, detected.Value.ContentType, detected.Value.Extension);
                    }

                    // Extract the extension from the content type
                    string extension = contentType.Contains('/') ? contentType.Split('/')[1] : "bin";

                    return (bytes, contentType, extension);
                }
            }
            catch
            {
                // Ignore exceptions
            }
            return (null, null, null);
        }

        private static (string ContentType, string Extension)? DetectImageFormat(byte[] bytes)
        {
            if (bytes.Length >= 12
                && bytes[0] == 0x52
                && bytes[1] == 0x49
                && bytes[2] == 0x46
                && bytes[3] == 0x46
                && bytes[8] == 0x57
                && bytes[9] == 0x45
                && bytes[10] == 0x42
                && bytes[11] == 0x50)
            {
                return ("image/webp", "webp");
            }

            if (bytes.Length >= 8
                && bytes[0] == 0x89
                && bytes[1] == 0x50
                && bytes[2] == 0x4E
                && bytes[3] == 0x47
                && bytes[4] == 0x0D
                && bytes[5] == 0x0A
                && bytes[6] == 0x1A
                && bytes[7] == 0x0A)
            {
                return ("image/png", "png");
            }

            if (bytes.Length >= 3
                && bytes[0] == 0xFF
                && bytes[1] == 0xD8
                && bytes[2] == 0xFF)
            {
                return ("image/jpeg", "jpg");
            }

            return null;
        }

        [HttpPost("application")]
        [RequestSizeLimit(Middleware.ApplicationUploadLimitMiddleware.MaxBodyBytes)]
        [RequestTimeout(PublicRequestTimeoutPolicies.ApplicationSubmission)]
        public async Task<IActionResult> Application([FromBody] ApplicantData applicantData, CancellationToken ct)
        {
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

            var submissionId = NormalizeSubmissionId(applicantData.SubmissionId);
            applicantData.SubmissionId = submissionId;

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
                    submissionId,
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

            // Handle result submissions: only biomarkers and proofs provided
            var isResultSubmissionOnly =
                   hasOnlyResultSubmissionProfileFields
                && hasSubmittedBiomarkers
                && hasSubmittedProofs;

            // Handle edit submissions: when biomarkers and proofs are NOT provided
            var isEditSubmissionOnly =
                   !string.IsNullOrWhiteSpace(applicantData.Name)
                && applicantData.Biomarkers is null
                && applicantData.ProofPics is null
                && applicantData.DateOfBirth is null;
            submissionKind = GetSubmissionKind(isResultSubmissionOnly, isEditSubmissionOnly);

            var submittedAccountEmail = applicantData.AccountEmail?.Trim();
            string? accountEmail = NormalizeOptionalAccountEmail(submittedAccountEmail);
            string? chronoPhenoDifference = applicantData.ChronoPhenoDifference?.Trim();
            string? chronoBortzDifference = applicantData.ChronoBortzDifference?.Trim();
            if (!isEditSubmissionOnly && !string.IsNullOrWhiteSpace(submittedAccountEmail) && accountEmail is null)
            {
                return await BadRequestWithStatsAsync("invalid_account_email", "Account email is invalid.").ConfigureAwait(false);
            }

            if (!isResultSubmissionOnly && hasOnlyResultSubmissionProfileFields && (hasSubmittedBiomarkers || hasSubmittedProofs))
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

            if (!isResultSubmissionOnly && !isEditSubmissionOnly)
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

                if (!hasSubmittedBiomarkers)
                {
                    return await BadRequestWithStatsAsync("missing_biomarkers", "Biomarker data is required.").ConfigureAwait(false);
                }

                if (!hasSubmittedProofs)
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

            if (applicantData.Biomarkers?.Any() is true && !HasRequiredBiomarkerValues(applicantData.Biomarkers))
            {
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
                    submissionId);
                return Conflict("This application submission ID was already used for different data. Please reload and try again.");
            }

            if (submissionLease.CachedResponse is not null)
            {
                _logger.LogInformation(
                    "Application submission retry returned the cached successful response. SubmissionId={SubmissionId}",
                    submissionId);
                return Ok(submissionLease.CachedResponse);
            }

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
                var folderKey = SanitizeFileName(applicantData.Name ?? "noname");
                var existingAthlete = isResultSubmissionOnly || isEditSubmissionOnly
                    ? ReadExistingAthlete(_environment, folderKey, applicantData.Name, _athleteSnapshots)
                    : null;
                var existingAthleteFields = existingAthlete?.Fields ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                // Reconstruct the draw from this athlete's approved file. Keep
                // applicantData.Biomarkers scoped to the new proof images.
                var scoringPanels = BiomarkerDraws.ForSubmission(applicantData.Biomarkers ?? [],
                    isResultSubmissionOnly ? ApplicationPaymentPolicy.ApprovedBiomarkers(existingAthleteFields) : null);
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
                if ((isResultSubmissionOnly || isEditSubmissionOnly) && string.IsNullOrWhiteSpace(accountEmail))
                {
                    accountEmail = ResolveExistingAthleteContactEmail(existingAthleteFields);
                }

                applicantData.FreePass = NormalizeFreePassValue(applicantData.FreePass);
                applicantData.Discount = NormalizeDiscountValue(applicantData.Discount)
                    ?? NormalizeDiscountValue(applicantData.PaymentOffer?.DiscountCode);

                var submittedPaymentOffer = applicantData.PaymentOffer;
                var paymentDecision = ApplicationPaymentPolicy.Evaluate(
                    applicantData,
                    isResultSubmissionOnly,
                    isEditSubmissionOnly,
                    existingAthleteFields,
                    existingAthlete?.Snapshot);
                if (!paymentDecision.Success)
                {
                    return await BadRequestWithStatsAsync(
                        paymentDecision.ErrorCode!,
                        paymentDecision.ErrorMessage!).ConfigureAwait(false);
                }

                LogAuthoritativePaymentDecision(
                    submissionId,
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
                    _logger.LogError(ex, "Application submission failed before processing because configuration could not be loaded.");
                    return await StatusCodeWithStatsAsync(500, "config_load_failed", $"Failed to load configuration: {ex.Message}").ConfigureAwait(false);
                }

                var proofLengths = GetDataUrlLengths(applicantData.ProofPics);
                var profilePicLength = GetDataUrlLength(applicantData.ProfilePic);

                _logger.LogInformation(
                    "Application submission started. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ProofDataUrlLengths={ProofDataUrlLengths} ProfilePicDataUrlLength={ProfilePicDataUrlLength}",
                    submissionId,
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

                void CompleteSubmission(ApplicationSubmissionResponse response)
                {
                    // Persist the existing receipt with completion, before any cache hit can
                    // bypass it. SMTP runs independently of request retries and cancellation.
                    using var confirmation = BuildSubmissionConfirmationMessage(config, accountEmail,
                        displayNameOrName, isResultSubmissionOnly, isEditSubmissionOnly, paymentDecision.IsPro,
                        response.CheckoutLink, response.PaymentUnavailable == true);
                    submissionLease.Complete(response, confirmation);
                    acceptedResponse = response;
                }

                // 1) Build a temp folder with profile + proofs + athlete.json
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
                        "Could not recompute submitted pheno age difference. SubmissionId={SubmissionId} Athlete={Athlete}",
                        submissionId,
                        applicantData.Name);
                }

                if (includeBortzDifference && canonicalDifferences.BortzDifference is double bortzDifference)
                {
                    chronoBortzDifference = FormatSubmittedAgeDifference(bortzDifference);
                }
                else if (includeBortzDifference)
                {
                    _logger.LogWarning(
                        "Could not recompute submitted bortz age difference. SubmissionId={SubmissionId} Athlete={Athlete}",
                        submissionId,
                        applicantData.Name);
                }
                AddReplyToIfValid(message, accountEmail, displayNameOrName);

                var tempRoot = submissionWorkspace.RootPath;
                var athleteFolder = Path.Combine(tempRoot, folderKey);
                Directory.CreateDirectory(athleteFolder);

                // 1a) Write athlete.json

                object? athleteJsonObject;
                if (isResultSubmissionOnly)
                {
                    athleteJsonObject = new { applicantData.Name, DisplayName = trimmedDisplayName, applicantData.Biomarkers };
                }
                else if (isEditSubmissionOnly)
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
                    athleteJsonObject = (new
                    {
                        applicantData.Name,
                        DisplayName = trimmedDisplayName,
                        applicantData.MediaContact,
                        applicantData.DateOfBirth,
                        applicantData.Biomarkers,
                        applicantData.Division,
                        applicantData.Flag,
                        applicantData.Why,
                        PersonalLink = correctedPersonalLink
                    });
                }

                var athleteJson = JsonSerializer.Serialize(athleteJsonObject, CachedJsonSerializerOptions);
                await System.IO.File.WriteAllTextAsync(Path.Combine(athleteFolder, "athlete.json"), athleteJson, ct);

                // 1b) Save profile picture
                string? applicationProfileImageId = null;
                var hasSubmittedProfileImage = IsSubmittedImageData(applicantData.ProfilePic);
                if (!string.IsNullOrWhiteSpace(applicantData.ProfilePic) && !hasSubmittedProfileImage
                    && (!isEditSubmissionOnly || applicantData.ProfilePic.StartsWith("data:", StringComparison.OrdinalIgnoreCase)))
                {
                    _logger.LogError(
                        "Application submission rejected because profile image was present but was not image data. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProfilePicDataUrlLength={ProfilePicDataUrlLength}",
                        submissionId,
                        submissionKind,
                        profilePicLength);
                    return await ProfileBadRequestWithStatsAsync("invalid_profile_image", "Please choose your profile picture again.").ConfigureAwait(false);
                }

                if (hasSubmittedProfileImage)
                {
                    var parsedProfile = ParseBase64Image(applicantData.ProfilePic!);
                    if (parsedProfile.bytes is null)
                    {
                        _logger.LogError(
                            "Application submission rejected because profile image could not be parsed. SubmissionId={SubmissionId} ProfilePicDataUrlLength={ProfilePicDataUrlLength}",
                            submissionId,
                            profilePicLength);
                        return await ProfileBadRequestWithStatsAsync("profile_image_parse_failed", "Please choose your profile picture again.").ConfigureAwait(false);
                    }

                    var profileImage = OptimizeProfileImage(parsedProfile, submissionId);
                    if (!profileImage.Success)
                        return await ProfileBadRequestWithStatsAsync("profile_image_processing_failed", profileImage.ErrorMessage ?? "Please choose your profile picture again.").ConfigureAwait(false);

                    // Match the published portrait after optimization, including on a recovered receipt.
                    if (!isEditSubmissionOnly && !isResultSubmissionOnly)
                        applicationProfileImageId = Convert.ToHexStringLower(SHA256.HashData(profileImage.Bytes!));
                    await System.IO.File.WriteAllBytesAsync(Path.Combine(athleteFolder, $"{folderKey}.{profileImage.Extension}"), profileImage.Bytes!, ct);
                }

                // 1c) Save each proof
                if (applicantData.ProofPics != null)
                {
                    int idx = 1;
                    foreach (var b64 in applicantData.ProofPics)
                    {
                        var parsedProof = ParseBase64Image(b64);
                        if (parsedProof.bytes is null)
                        {
                            _logger.LogError(
                                "Application submission rejected because proof image could not be parsed. SubmissionId={SubmissionId} ProofIndex={ProofIndex} ProofDataUrlLength={ProofDataUrlLength}",
                                submissionId,
                                idx,
                                b64?.Length ?? 0);
                            return await ProofBadRequestWithStatsAsync("proof_parse_failed", $"Proof image {idx} could not be read. Please upload a smaller image or PDF page and try again.", idx).ConfigureAwait(false);
                        }

                        var proofImage = OptimizeProofImage(parsedProof, submissionId, idx);
                        if (!proofImage.Success)
                            return await ProofBadRequestWithStatsAsync("proof_processing_failed", proofImage.ErrorMessage ?? "Proof image could not be processed.", idx).ConfigureAwait(false);

                        if (proofImage.Bytes != null)
                        {
                            var proofName = $"proof_{idx}.{proofImage.Extension}";
                            await System.IO.File.WriteAllBytesAsync(Path.Combine(athleteFolder, proofName), proofImage.Bytes!, ct);
                            idx++;
                        }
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

                // 2) Zip the folder
                var zipPath = Path.Combine(tempRoot, $"{folderKey}.zip");
                if (System.IO.File.Exists(zipPath))
                    System.IO.File.Delete(zipPath);
                System.IO.Compression.ZipFile.CreateFromDirectory(
                    sourceDirectoryName: athleteFolder,
                    destinationArchiveFileName: zipPath,
                    compressionLevel: System.IO.Compression.CompressionLevel.Optimal,
                    includeBaseDirectory: false
                );
                var crpNotes = GetReportedCrpNotes(applicantData);
                if (crpNotes.Count > 0)
                {
                    // Recovery sometimes has only the ZIP. Archive comments stay outside the
                    // athlete directory when the reviewer extracts it for publication.
                    using var archive = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Update);
                    archive.Comment = string.Join(Environment.NewLine, crpNotes);
                }
                recoverableZipPath = zipPath;
                recoverableFolderKey = folderKey;
                var zipSizeBytes = new FileInfo(zipPath).Length;

                // 3) Attach the ZIP
                var attachmentFilename = $"{folderKey}.zip";
                builder.Attachments.Add(attachmentFilename,
                                        await System.IO.File.ReadAllBytesAsync(zipPath, ct),
                                        new ContentType("application", "zip"));

                // 3a) Prepare email body based on submission type
                var paymentAmountUsd = hasFreePass ? 0m : applicantData.PaymentOffer?.AmountUsd ?? 0m;
                var paymentCurrency = string.IsNullOrWhiteSpace(applicantData.PaymentOffer?.Currency)
                    ? "USD"
                    : applicantData.PaymentOffer!.Currency!.Trim().ToUpperInvariant();
                var paymentDueText = hasFreePass
                    ? $"free pass ({paymentCurrency})"
                    : paymentAmountUsd <= 0m
                        ? $"free ({paymentCurrency})"
                        : $"{paymentCurrency} {paymentAmountUsd:0.##}";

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
                    isResultSubmissionOnly,
                    isEditSubmissionOnly,
                    Request,
                    existingAthlete);
                builder.TextBody = emailBody;

                message.Body = builder.ToMessageBody();

                // Subscribe to newsletter using accountEmail
                try
                {
                    if (!string.IsNullOrWhiteSpace(accountEmail))
                    {
                        string email = accountEmail.Trim();

                        // Call the static subscription method
                        var error = await NewsletterService.SubscribeAsync(email, _logger, _environment, ct);

                        if (error != null)
                        {
                            if (error.Contains("already subscribed", StringComparison.OrdinalIgnoreCase))
                            {
                                // Explicitly ignore "already subscribed" errors
                                _logger.LogInformation("The applicant email is already subscribed to the newsletter.");
                            }
                            else
                            {
                                // Log and ignore any other errors silently
                                _logger.LogWarning("Failed to subscribe applicant email to the newsletter. Error: {Error}", error);
                            }
                        }
                        else
                        {
                            // Subscription successful
                            _logger.LogInformation("Successfully subscribed applicant email to the newsletter.");
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Log and ignore any other errors silently
                    _logger.LogWarning(ex, "Failed to subscribe applicant email to the newsletter.");
                }

                var requestedAmountUsd = paymentDecision.PaymentOffer?.AmountUsd ?? 0m;
                var paymentRequired = paymentDecision.PaymentRequired;
                paymentRequiredForStats = paymentRequired;
                string? archivedSubmissionPath = null;
                var auditEmailDelivered = false;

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
                            archiveEx,
                            "Application submission email failed and archive could not be saved. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind}",
                            submissionId,
                            submissionKind);
                        return await StatusCodeWithStatsAsync(500, "application_archive_failed", "Internal server error: application could not be saved.").ConfigureAwait(false);
                    }

                    _logger.LogError(
                        ex,
                        "Application submission email failed after archive was saved. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ArchivePath={ArchivePath}",
                        submissionId,
                        submissionKind,
                        archivedSubmissionPath);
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
                        CompleteSubmission(freeSubmissionResponse);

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
                            "Application submission succeeded. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ZipSizeBytes={ZipSizeBytes} PaymentRequired={PaymentRequired} AuditEmailDelivered={AuditEmailDelivered} ArchivePath={ArchivePath}",
                            submissionId,
                            submissionKind,
                            applicantData.ProofPics?.Count ?? 0,
                            zipSizeBytes,
                            false,
                            auditEmailDelivered,
                            archivedSubmissionPath);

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
                        isResultSubmissionOnly,
                        isEditSubmissionOnly,
                        ct);

                    if (!invoiceResult.Success)
                    {
                        _logger.LogError(
                            "Application submission was saved but BTCPay invoice creation failed. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ZipSizeBytes={ZipSizeBytes} AuditEmailDelivered={AuditEmailDelivered} ArchivePath={ArchivePath} Error={Error}",
                            submissionId,
                            submissionKind,
                            zipSizeBytes,
                            auditEmailDelivered,
                            archivedSubmissionPath,
                            invoiceResult.Error);
                        var paymentUnavailableResponse = new ApplicationSubmissionResponse(
                            Success: true,
                            PaymentRequired: true,
                            CheckoutLink: null,
                            InvoiceId: null,
                            PaymentUnavailable: true,
                            ProfileImageId: applicationProfileImageId);
                        CompleteSubmission(paymentUnavailableResponse);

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
                        PaymentRequired: true,
                        CheckoutLink: invoiceResult.CheckoutLink,
                        InvoiceId: invoiceResult.InvoiceId,
                        ProfileImageId: applicationProfileImageId);
                    CompleteSubmission(paidSubmissionResponse);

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
                        "Application submission succeeded. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ZipSizeBytes={ZipSizeBytes} PaymentRequired={PaymentRequired} AuditEmailDelivered={AuditEmailDelivered} ArchivePath={ArchivePath}",
                        submissionId,
                        submissionKind,
                        applicantData.ProofPics?.Count ?? 0,
                        zipSizeBytes,
                        true,
                        auditEmailDelivered,
                        archivedSubmissionPath);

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
                        ex,
                        "Application submission failed. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ProofDataUrlLengths={ProofDataUrlLengths} ProfilePicDataUrlLength={ProfilePicDataUrlLength} ZipSizeBytes={ZipSizeBytes}",
                        submissionId,
                        submissionKind,
                        applicantData.ProofPics?.Count ?? 0,
                        string.Join(",", proofLengths),
                        profilePicLength,
                        zipSizeBytes);
                    return await StatusCodeWithStatsAsync(500, "application_processing_failed", $"Internal server error: {ex.Message}").ConfigureAwait(false);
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
                            archiveEx,
                            "Timed-out application package could not be preserved. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind}",
                            submissionId,
                            submissionKind);
                    }
                }

                _logger.LogError(
                    ex,
                    "Application submission exceeded its processing budget. SubmissionId={SubmissionId} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ArchivePath={ArchivePath}",
                    submissionId,
                    submissionKind,
                    applicantData.ProofPics?.Count ?? 0,
                    recoveredArchivePath);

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
                        statsEx,
                        "Failed to record timed-out application submission statistics. SubmissionId={SubmissionId}",
                        submissionId);
                }

                return StatusCode(
                    StatusCodes.Status504GatewayTimeout,
                    "The application submission took too long and was canceled.");
            }
        }

        [HttpPost("submission-status")]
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
                _logger.LogWarning(ex, "Failed to record discount signup attribution. SubmissionId={SubmissionId} DiscountCode={DiscountCode}", submissionId, applicantData.Discount);
            }
        }

        [HttpPost("submission-report")]
        public IActionResult SubmissionReport([FromBody] SubmissionReportData report)
        {
            if (report is null)
            {
                _logger.LogWarning("Empty application submission report received.");
                return BadRequest("Report is required.");
            }

            var submissionId = NormalizeSubmissionId(report.SubmissionId);
            var phase = TrimForLog(report.Phase, 40);
            var pagePath = TrimForLog(report.PagePath, 160);
            var submissionKind = TrimForLog(report.SubmissionKind, 80);
            var errorType = TrimForLog(report.ErrorType, 120);
            var errorMessage = TrimForLog(report.ErrorMessage, 500);
            var proofLengths = report.ProofDataUrlLengths is null
                ? ""
                : string.Join(",", report.ProofDataUrlLengths);

            if (string.Equals(phase, "failed", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "Application submission client report failed. SubmissionId={SubmissionId} PagePath={PagePath} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ProofDataUrlLengths={ProofDataUrlLengths} ProfilePicDataUrlLength={ProfilePicDataUrlLength} JsonBodyLength={JsonBodyLength} ErrorType={ErrorType} ErrorMessage={ErrorMessage}",
                    submissionId,
                    pagePath,
                    submissionKind,
                    report.ProofCount,
                    proofLengths,
                    report.ProfilePicDataUrlLength,
                    report.JsonBodyLength,
                    errorType,
                    errorMessage);
            }
            else
            {
                _logger.LogInformation(
                    "Application submission client report received. SubmissionId={SubmissionId} Phase={Phase} PagePath={PagePath} SubmissionKind={SubmissionKind} ProofCount={ProofCount} ProofDataUrlLengths={ProofDataUrlLengths} ProfilePicDataUrlLength={ProfilePicDataUrlLength} JsonBodyLength={JsonBodyLength}",
                    submissionId,
                    phase,
                    pagePath,
                    submissionKind,
                    report.ProofCount,
                    proofLengths,
                    report.ProfilePicDataUrlLength,
                    report.JsonBodyLength);
            }

            return Ok(new { success = true });
        }

        internal MimeMessage? BuildSubmissionConfirmationMessage(
            Config config,
            string? accountEmail,
            string? applicantName,
            bool isResultSubmissionOnly,
            bool isEditSubmissionOnly,
            bool isPro,
            string? checkoutLink = null,
            bool paymentUnavailable = false)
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
                message.Subject = BuildSubmissionConfirmationSubject(isResultSubmissionOnly, isEditSubmissionOnly);
                var textBody = BuildSubmissionConfirmationBody(
                    applicantName,
                    isResultSubmissionOnly,
                    isEditSubmissionOnly,
                    checkoutLink,
                    paymentUnavailable,
                    DefaultCommunitySlackInviteUrl,
                    isPro);
                message.Body = new BodyBuilder
                {
                    TextBody = textBody,
                    HtmlBody = BuildSubmissionConfirmationHtmlBody(
                        applicantName,
                        isResultSubmissionOnly,
                        isEditSubmissionOnly,
                        checkoutLink,
                        paymentUnavailable,
                        DefaultCommunitySlackInviteUrl,
                        isPro)
                }.ToMessageBody();

                return message;
            }
            catch (Exception ex)
            {
                _logger.LogError("Failed to prepare submission confirmation. ExceptionType={ExceptionType}", ex.GetType().Name);
                return null;
            }
        }

        private static MailboxAddress CreateSubmissionConfirmationRecipient(string email)
        {
            return new MailboxAddress(string.Empty, email);
        }

        private static string BuildSubmissionConfirmationSubject(bool isResultSubmissionOnly, bool isEditSubmissionOnly)
        {
            if (isResultSubmissionOnly)
                return "Your Longevity World Cup result upload was received";
            if (isEditSubmissionOnly)
                return "Your Longevity World Cup change request was received";
            return "Your Longevity World Cup application was received";
        }

        private static string BuildSubmissionConfirmationBody(
            string? applicantName,
            bool isResultSubmissionOnly,
            bool isEditSubmissionOnly,
            string? checkoutLink,
            bool paymentUnavailable,
            string? slackInviteUrl,
            bool isPro)
        {
            if (isResultSubmissionOnly)
                return BuildResultUploadConfirmationBody(applicantName, checkoutLink, paymentUnavailable, slackInviteUrl, isPro);
            if (isEditSubmissionOnly)
                return BuildChangeRequestConfirmationBody(applicantName, slackInviteUrl, isPro);
            return BuildApplicationConfirmationBody(applicantName, checkoutLink, paymentUnavailable, slackInviteUrl, isPro);
        }

        private static string BuildApplicationConfirmationBody(string? applicantName, string? checkoutLink, bool paymentUnavailable, string? slackInviteUrl, bool isPro)
        {
            var greetingName = string.IsNullOrWhiteSpace(applicantName) ? "there" : applicantName.Trim();
            var lead = GetSubmissionConfirmationLeadLines(false, false);
            var body = new StringBuilder()
                .AppendLine($"Hey {greetingName},")
                .AppendLine()
                .AppendLine(lead.First)
                .AppendLine(lead.Second);

            AppendSubmissionPaymentInstructions(body, checkoutLink, paymentUnavailable);
            return AppendSubmissionConfirmationClosing(body, slackInviteUrl, isPro).ToString();
        }

        private static string BuildResultUploadConfirmationBody(string? applicantName, string? checkoutLink, bool paymentUnavailable, string? slackInviteUrl, bool isPro)
        {
            var greetingName = string.IsNullOrWhiteSpace(applicantName) ? "there" : applicantName.Trim();
            var lead = GetSubmissionConfirmationLeadLines(true, false);
            var body = new StringBuilder()
                .AppendLine($"Hey {greetingName},")
                .AppendLine()
                .AppendLine(lead.First)
                .AppendLine(lead.Second);

            AppendSubmissionPaymentInstructions(body, checkoutLink, paymentUnavailable);
            return AppendSubmissionConfirmationClosing(body, slackInviteUrl, isPro).ToString();
        }

        private static void AppendSubmissionPaymentInstructions(StringBuilder body, string? checkoutLink, bool paymentUnavailable)
        {
            if (paymentUnavailable)
            {
                body
                    .AppendLine()
                    .AppendLine("Your payment link is unavailable. We'll email you the next step.");
            }
            else if (!string.IsNullOrWhiteSpace(checkoutLink))
            {
                body
                    .AppendLine()
                    .AppendLine("If you haven't paid yet, complete your payment here:")
                    .AppendLine(checkoutLink.Trim());
            }
        }

        private static string BuildChangeRequestConfirmationBody(string? applicantName, string? slackInviteUrl, bool isPro)
        {
            var greetingName = string.IsNullOrWhiteSpace(applicantName) ? "there" : applicantName.Trim();
            var lead = GetSubmissionConfirmationLeadLines(false, true);
            var body = new StringBuilder()
                .AppendLine($"Hey {greetingName},")
                .AppendLine()
                .AppendLine(lead.First)
                .AppendLine(lead.Second);

            return AppendSubmissionConfirmationClosing(body, slackInviteUrl, isPro).ToString();
        }

        private static StringBuilder AppendSubmissionConfirmationClosing(StringBuilder body, string? slackInviteUrl, bool isPro)
        {
            if (isPro)
                body.AppendLine().AppendLine(ProMerchCouponText);

            return body
                .AppendLine()
                .AppendLine("Questions, concerns, or signs of aging? Reply to this email.")
                .AppendLine()
                .AppendLine(CommunitySlackInvitationText)
                .AppendLine(ResolveCommunitySlackInviteUrl(slackInviteUrl))
                .AppendLine()
                .AppendLine("Longevity World Cup");
        }

        private static (string First, string Second) GetSubmissionConfirmationLeadLines(bool isResultSubmissionOnly, bool isEditSubmissionOnly)
        {
            if (isResultSubmissionOnly)
                return ("We received your Longevity World Cup result upload and proof.",
                    "We'll review it and update your athlete profile if the result is accepted.");
            if (isEditSubmissionOnly)
                return ("We received your Longevity World Cup profile change request.",
                    "We'll review it and update your athlete profile if the changes are accepted.");
            return ("We'll review your Longevity World Cup application, which usually takes a day or two.",
                "We'll email you after the review.");
        }

        private static string BuildSubmissionConfirmationHtmlBody(
            string? applicantName,
            bool isResultSubmissionOnly,
            bool isEditSubmissionOnly,
            string? checkoutLink,
            bool paymentUnavailable,
            string? slackInviteUrl,
            bool isPro)
        {
            var greetingName = string.IsNullOrWhiteSpace(applicantName) ? "there" : applicantName.Trim();
            var (first, second) = GetSubmissionConfirmationLeadLines(isResultSubmissionOnly, isEditSubmissionOnly);
            var email = new TransactionalEmail(BuildSubmissionConfirmationSubject(isResultSubmissionOnly, isEditSubmissionOnly))
                .Greeting($"Hey {greetingName},")
                .Headline(first)
                .Paragraph(second);

            if (!isEditSubmissionOnly)
            {
                if (paymentUnavailable)
                    email.Notice("Your payment link is unavailable. We'll email you the next step.");
                else if (!string.IsNullOrWhiteSpace(checkoutLink))
                    email.Action("complete your payment here", checkoutLink.Trim(), before: "If you haven't paid yet,");
            }

            if (isPro)
            {
                email.Panel(ProMerchCouponHeading,
                    TransactionalEmail.PanelParagraph(
                        $"Use {TransactionalEmail.Code(ProMerchCouponCode)} at checkout in the " +
                        $"{TransactionalEmail.Link(ProMerchStoreUrl, "Longevity World Cup merch store")}. The code doesn’t expire.") +
                    TransactionalEmail.PanelParagraph("Thanks to Klaus Townsend for making this possible!", muted: true));
            }

            var linkedSlackInvitation =
                $"Want to hang out with other longevity athletes? Join the {TransactionalEmail.Whole("#longevity-world-cup")} room on the " +
                $"{TransactionalEmail.Link(ResolveCommunitySlackInviteUrl(slackInviteUrl), "TumbleBit Slack")}!";

            return email
                .Closing("Questions, concerns, or signs of aging? Reply to this email.", linkedSlackInvitation)
                .Render();
        }

        private static string ResolveCommunitySlackInviteUrl(string? slackInviteUrl)
        {
            return string.IsNullOrWhiteSpace(slackInviteUrl)
                ? DefaultCommunitySlackInviteUrl
                : slackInviteUrl.Trim();
        }

        [HttpPost("interview-request")]
        public async Task<IActionResult> InterviewRequest([FromBody] InterviewRequestData requestData, CancellationToken ct)
        {
            if (!ModelState.IsValid)
            {
                return ValidationProblem(ModelState);
            }

            var email = requestData.Email?.Trim();
            if (string.IsNullOrWhiteSpace(email))
            {
                return BadRequest("Email is required.");
            }

            Config config;
            try
            {
                config = await Config.LoadAsync() ?? throw new InvalidOperationException("Loaded configuration is null.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Interview request failed because configuration could not be loaded.");
                return StatusCode(500, $"Failed to load configuration: {ex.Message}");
            }

            using var message = BuildInterviewRequestEmail(config, email);

            try
            {
                await SendEmailThroughSmtpAsync(config, message, ct);
                return Ok(new { success = true });
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to send interview request email.");
                return StatusCode(500, "Failed to send interview request.");
            }
        }

        private static MimeMessage BuildInterviewRequestEmail(Config config, string email)
        {
            var trimmedEmail = email.Trim();
            var message = new MimeMessage();
            message.From.Add(CreateConfiguredFromAddress(config, "Longevity World Cup"));
            message.To.Add(CreateConfiguredToAddress(config));
            // codeql[cs/exposure-of-sensitive-information] The requester email is intentionally limited to Reply-To so admins can respond to interview requests.
            AddReplyToIfValid(message, trimmedEmail, trimmedEmail);
            message.Subject = "LWC Interview Request";
            message.Body = new BodyBuilder
            {
                TextBody = "Interview request received."
            }.ToMessageBody();

            return message;
        }

        [HttpPost("payment-status")]
        public async Task<IActionResult> PaymentStatus([FromBody] PaymentStatusRequest request, CancellationToken ct)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.InvoiceId))
            {
                return BadRequest("invoiceId is required.");
            }

            Config config;
            try
            {
                config = await Config.LoadAsync() ?? throw new InvalidOperationException("Loaded configuration is null.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Payment status check failed because configuration could not be loaded. InvoiceId={InvoiceId}", request.InvoiceId);
                return StatusCode(500, $"Failed to load configuration: {ex.Message}");
            }

            using var dependencyTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            dependencyTimeout.CancelAfter(PublicRequestTimeoutPolicies.ApplicationExternalDependencyTimeout);
            var invoiceResult = await _btcpayInvoices.GetInvoiceAsync(config, request.InvoiceId.Trim(), dependencyTimeout.Token);
            if (!invoiceResult.Success)
            {
                return Ok(new
                {
                    checkedInvoice = false,
                    isPaid = false,
                    notificationSent = false,
                    alreadyNotified = false,
                    error = invoiceResult.Error
                });
            }

            await TryUpdateDiscountSignupPaymentStatusAsync(request.InvoiceId.Trim(), invoiceResult, ct);

            // Browser callbacks only report status. The durable worker owns all notifications,
            // including when the applicant never comes back. Client-supplied names/emails cannot
            // enqueue historical invoices or alter the notification identity.
            var alreadyNotified = _applicationPayments.HasSentNotification(request.InvoiceId.Trim())
                || await ApplicationPaymentStore.WasLegacyNotificationSentAsync(_environment.ContentRootPath, request.InvoiceId.Trim(), ct);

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
                _logger.LogWarning(ex, "Failed to update discount signup payment attribution for invoice {InvoiceId}", invoiceId);
            }
        }

        private async Task<(bool Success, string? CheckoutLink, string? InvoiceId, string? Error)> CreateBtcpayInvoiceAsync(
            Config config,
            ApplicantData applicantData,
            decimal requestedAmountUsd,
            string? accountEmail,
            bool isResultSubmissionOnly,
            bool isEditSubmissionOnly,
            CancellationToken ct)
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
                    ["submissionType"] = isEditSubmissionOnly ? "edit" : isResultSubmissionOnly ? "result" : "application",
                    ["submissionId"] = applicantData.SubmissionId,
                    ["athleteName"] = applicantData.Name?.Trim(),
                    ["buyerEmail"] = accountEmail
                },
                RedirectUrl: BuildReviewRedirectUrlForCurrentRequest(isResultSubmissionOnly, isEditSubmissionOnly),
                RedirectAutomatically: true,
                ExpirationMinutes: BtcpayInvoiceClient.MaximumInvoiceExpirationMinutes);

            _applicationPayments.Register(config, invoiceRequest, DateTimeOffset.UtcNow);

            using var dependencyTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            dependencyTimeout.CancelAfter(PublicRequestTimeoutPolicies.ApplicationExternalDependencyTimeout);

            try
            {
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

        private string BuildReviewRedirectUrlForCurrentRequest(bool isResultSubmissionOnly, bool isEditSubmissionOnly)
        {
            var publicHost = Request.Host.Host.Equals("longevityworldcup.com", StringComparison.OrdinalIgnoreCase)
                || Request.Host.Host.Equals("www.longevityworldcup.com", StringComparison.OrdinalIgnoreCase);
            var origin = publicHost ? "https://longevityworldcup.com" : $"{Request.Scheme}://{Request.Host.Value}".TrimEnd('/');
            if (isResultSubmissionOnly)
                return $"{origin}/review?from=proof-upload";
            if (isEditSubmissionOnly)
                return $"{origin}/review?from=edit-profile";
            return $"{origin}/review";
        }

        private static string? NormalizeOptionalAccountEmail(string? accountEmail)
        {
            var trimmed = accountEmail?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                var start = trimmed.IndexOf('<', StringComparison.Ordinal);
                var end = start >= 0
                    ? trimmed.IndexOf('>', start + 1)
                    : -1;

                if (end > start)
                {
                    trimmed = trimmed[(start + 1)..end].Trim();
                }
            }

            if (trimmed?.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) is true)
            {
                trimmed = trimmed["mailto:".Length..].Split('?', 2)[0].Trim();
            }

            return !string.IsNullOrWhiteSpace(trimmed) && new EmailAddressAttribute().IsValid(trimmed)
                ? trimmed
                : null;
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

        private static string? ResolveExistingAthleteContactEmail(IReadOnlyDictionary<string, string?> existingFields)
            => existingFields.TryGetValue("MediaContact", out var mediaContact)
                ? NormalizeOptionalAccountEmail(mediaContact)
                : null;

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
            var normalizedEmail = NormalizeOptionalAccountEmail(accountEmail);
            if (normalizedEmail is null)
                return;

            message.ReplyTo.Clear();
            message.ReplyTo.Add(new MailboxAddress(displayName?.Trim() ?? string.Empty, normalizedEmail));
        }

        private static string BuildApplicationSubject(string? applicantName)
        {
            return SmtpApplicationPaymentEmailSender.BuildSubject(applicantName);
        }

        private static string BuildApplicationAuditEmailBody(
            ApplicantData applicantData,
            string? accountEmail,
            string? correctedPersonalLink,
            string folderKey,
            string attachmentFilename,
            List<string> crpNotes,
            string paymentDueText,
            string? chronoPhenoDifference,
            string? chronoBortzDifference,
            bool isResultSubmissionOnly,
            bool isEditSubmissionOnly,
            HttpRequest request,
            ExistingApplicationAthlete? existingAthlete)
        {
            var profileSlug = existingAthlete?.Slug.Replace('_', '-') ?? BuildProfileSlug(applicantData.Name);
            var profileUrl = BuildProfileUrl(request, profileSlug);
            var submittedAtUtc = DateTimeOffset.UtcNow;
            var updateType = isResultSubmissionOnly
                ? "Results submission"
                : isEditSubmissionOnly
                    ? "Profile metadata update"
                    : "Full athlete application";
            var submissionKind = isResultSubmissionOnly || isEditSubmissionOnly
                ? "Update"
                : "New submission";

            var changedFields = BuildChangedFieldSummary(
                applicantData,
                correctedPersonalLink,
                isResultSubmissionOnly,
                isEditSubmissionOnly,
                existingAthlete?.Fields);

            var sb = new StringBuilder();
            AppendLegacyApplicationEmailIntro(
                sb,
                accountEmail,
                paymentDueText,
                chronoPhenoDifference,
                chronoBortzDifference,
                isResultSubmissionOnly,
                isEditSubmissionOnly);

            sb.AppendLine("Audit summary")
                .AppendLine()
                .AppendLine($"Athlete name: {FormatAuditValue(applicantData.Name)}")
                .AppendLine($"Account email: {FormatAuditValue(accountEmail)}")
                .AppendLine($"Profile URL: {profileUrl}")
                .AppendLine($"Profile slug: {profileSlug}")
                .AppendLine($"Archive folder key: {folderKey}")
                .AppendLine($"Update type: {updateType}")
                .AppendLine($"Submission kind: {submissionKind}")
                .AppendLine($"Submitted at: {submittedAtUtc:yyyy-MM-dd HH:mm:ss 'UTC'}")
                .AppendLine($"Attachment filename: {attachmentFilename}")
                .AppendLine($"Payment due: {paymentDueText}")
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
                    chronoBortzDifference));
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
            bool isResultSubmissionOnly,
            bool isEditSubmissionOnly)
        {
            if (isResultSubmissionOnly)
            {
                sb.AppendLine("New biological age result received.")
                    .AppendLine($"Payment due: {paymentDueText}");
            }
            else if (isEditSubmissionOnly)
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
            bool isResultSubmissionOnly,
            bool isEditSubmissionOnly,
            IReadOnlyDictionary<string, string?>? existing)
        {
            var fields = new List<string>();

            if (isResultSubmissionOnly)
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
            else if (isEditSubmissionOnly)
            {
                if (IsSubmittedImageData(applicantData.ProfilePic))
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
                if (IsSubmittedImageData(applicantData.ProfilePic))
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
            string? chronoBortzDifference)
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
                lines.Add("- No biomarkers submitted");
            }

            var proofCount = applicantData.ProofPics?.Count ?? 0;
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

        private static string GetSubmittedBiomarkerMetrics(BiomarkerData biomarker)
        {
            var metrics = typeof(BiomarkerData)
                .GetProperties()
                .Where(property => !string.Equals(property.Name, nameof(BiomarkerData.Date), StringComparison.Ordinal))
                .Select(property => new
                {
                    property.Name,
                    Value = property.GetValue(biomarker)
                })
                .Where(item => item.Value is not null)
                .Select(item => $"{item.Name}={Convert.ToString(item.Value, CultureInfo.InvariantCulture)}")
                .ToList();

            return metrics.Count == 0
                ? "no metric values provided"
                : string.Join(", ", metrics);
        }

        internal sealed record ExistingApplicationAthlete(string Slug, IReadOnlyDictionary<string, string?> Fields, JsonObject? Snapshot);

        internal static ExistingApplicationAthlete? ReadExistingAthlete(
            IWebHostEnvironment environment,
            string folderKey,
            string? athleteName,
            IAthleteSnapshotProvider? snapshots)
        {
            var athletesRoot = Path.Combine(environment.WebRootPath, "athletes");
            if (!Directory.Exists(athletesRoot))
                return null;

            var candidatePaths = new List<string>
            {
                Path.Combine(athletesRoot, folderKey, "athlete.json"),
                Path.Combine(athletesRoot, folderKey.Replace('_', '-'), "athlete.json"),
                Path.Combine(athletesRoot, folderKey.Replace('-', '_'), "athlete.json")
            };

            foreach (var path in candidatePaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var fields = TryReadAthleteJsonFields(path);
                if (fields.Count > 0)
                    return FromFile(path, fields);
            }

            if (string.IsNullOrWhiteSpace(athleteName))
                return null;

            foreach (var path in Directory.EnumerateFiles(athletesRoot, "athlete.json", SearchOption.AllDirectories))
            {
                var fields = TryReadAthleteJsonFields(path);
                if (fields.Count == 0)
                    continue;

                if (string.Equals(fields.GetValueOrDefault("Name"), athleteName.Trim(), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fields.GetValueOrDefault("DisplayName"), athleteName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return FromFile(path, fields);
                }
            }

            return null;

            ExistingApplicationAthlete FromFile(string path, Dictionary<string, string?> fields)
            {
                var slug = BuildExpectedAthleteSlug(Path.GetFileName(Path.GetDirectoryName(path))!);
                return new(slug, fields, snapshots?.GetAthleteSnapshot(slug));
            }
        }

        private static Dictionary<string, string?> TryReadAthleteJsonFields(string path)
        {
            var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (!System.IO.File.Exists(path))
                return fields;

            try
            {
                using var document = JsonDocument.Parse(System.IO.File.ReadAllText(path));
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    return fields;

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
            }
            catch
            {
                return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            }

            return fields;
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

        private static bool IsSubmittedImageData(string? value)
        {
            return !string.IsNullOrWhiteSpace(value)
                && value.TrimStart().StartsWith("data:image/", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildProfileUrl(HttpRequest request, string profileSlug)
        {
            if (request.Host.HasValue)
                return $"{request.Scheme}://{request.Host}/athlete/{profileSlug}";

            return $"https://www.longevityworldcup.com/athlete/{profileSlug}";
        }

        private static string BuildProfileSlug(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "unknown";

            var normalized = name
                .Trim()
                .ToLowerInvariant()
                .Normalize(NormalizationForm.FormKD);
            var sb = new StringBuilder();
            var previousWasHyphen = false;

            foreach (var c in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                    continue;

                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9')
                {
                    sb.Append(c);
                    previousWasHyphen = false;
                }
                else if (char.IsWhiteSpace(c) || c == '-')
                {
                    if (!previousWasHyphen && sb.Length > 0)
                    {
                        sb.Append('-');
                        previousWasHyphen = true;
                    }
                }
            }

            var slug = sb.ToString().Trim('-');
            return string.IsNullOrWhiteSpace(slug) ? "unknown" : slug;
        }

        private static string BuildExpectedAthleteSlug(string folderKey)
        {
            var trimmed = folderKey.Trim();
            return string.IsNullOrWhiteSpace(trimmed)
                ? "unknown"
                : trimmed.Replace('-', '_');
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
            string submissionId,
            ApplicationPaymentDecision paymentDecision,
            PaymentOfferData? submittedPaymentOffer)
        {
            var authoritativeOffer = paymentDecision.PaymentOffer;
            if (authoritativeOffer is null)
            {
                if (submittedPaymentOffer is not null)
                {
                    _logger.LogInformation(
                        "Ignored a client payment offer for a free application flow. SubmissionId={SubmissionId} PricingKind={PricingKind} SubmittedSource={SubmittedSource} SubmittedAmountUsd={SubmittedAmountUsd}",
                        submissionId,
                        paymentDecision.PricingKind,
                        submittedPaymentOffer.Source,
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
                "Replaced a missing or mismatched client payment offer with authoritative pricing. SubmissionId={SubmissionId} PricingKind={PricingKind} SubmittedSource={SubmittedSource} SubmittedAmountUsd={SubmittedAmountUsd} AuthoritativeSource={AuthoritativeSource} AuthoritativeAmountUsd={AuthoritativeAmountUsd}",
                submissionId,
                paymentDecision.PricingKind,
                submittedPaymentOffer?.Source,
                submittedPaymentOffer?.AmountUsd,
                authoritativeOffer.Source,
                authoritativeOffer.AmountUsd);
        }

        private static string GetSubmissionKind(bool isResultSubmissionOnly, bool isEditSubmissionOnly)
        {
            if (isResultSubmissionOnly) return "result-upload";
            if (isEditSubmissionOnly) return "edit-request";
            return "full-application";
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

        private ImageOptimizationResult OptimizeProfileImage((byte[]? bytes, string? contentType, string? extension) imageData, string submissionId)
        {
            return OptimizeImage(
                imageData,
                submissionId,
                proofIndex: null,
                maxDimension: ProfileImageMaxDimension,
                webpQuality: null,
                existingWebpPassthroughBytes: ExistingWebpProfilePassthroughBytes,
                allowBoundedOriginalPassthrough: false,
                userErrorMessage: "The profile image could not be processed. Please upload a smaller image and try again.");
        }

        private ImageOptimizationResult OptimizeProofImage((byte[]? bytes, string? contentType, string? extension) imageData, string submissionId, int proofIndex)
        {
            return OptimizeImage(
                imageData,
                submissionId,
                proofIndex,
                maxDimension: ProofImageMaxDimension,
                webpQuality: 88,
                existingWebpPassthroughBytes: ExistingWebpProofPassthroughBytes,
                allowBoundedOriginalPassthrough: true,
                userErrorMessage: $"Proof image {proofIndex} could not be processed. Please upload a smaller image or PDF page and try again.");
        }

        private ImageOptimizationResult OptimizeImage(
            (byte[]? bytes, string? contentType, string? extension) imageData,
            string submissionId,
            int? proofIndex,
            int maxDimension,
            int? webpQuality,
            int existingWebpPassthroughBytes,
            bool allowBoundedOriginalPassthrough,
            string userErrorMessage)
        {
            if (imageData.bytes == null || imageData.contentType == null || imageData.extension == null)
            {
                return ImageOptimizationResult.Failure(userErrorMessage);
            }

            try
            {
                if (allowBoundedOriginalPassthrough
                    && CanPassThroughBoundedOriginalImage(imageData, maxDimension, existingWebpPassthroughBytes))
                {
                    return ImageOptimizationResult.Ok(imageData.bytes, imageData.contentType, imageData.extension);
                }

                // Load the image from bytes
                using var inputStream = new MemoryStream(imageData.bytes);
                using var image = ImageInput.Load(inputStream);

                var webpEncoder = webpQuality.HasValue
                    ? new WebpEncoder
                    {
                        FileFormat = WebpFileFormatType.Lossy,
                        Quality = webpQuality.Value,
                        SkipMetadata = true
                    }
                    : new WebpEncoder
                    {
                        FileFormat = WebpFileFormatType.Lossy,
                        SkipMetadata = true
                    };

                using var outputStream = new MemoryStream();

                image.Mutate(x => x.AutoOrient());
                if (Math.Max(image.Width, image.Height) > maxDimension)
                {
                    image.Mutate(x => x.Resize(new ResizeOptions
                    {
                        Mode = ResizeMode.Max,
                        Size = new SixLabors.ImageSharp.Size(maxDimension, maxDimension)
                    }));
                }

                image.Save(outputStream, webpEncoder);

                return ImageOptimizationResult.Ok(outputStream.ToArray(), "image/webp", "webp");
            }
            catch (Exception ex)
            {
                if (allowBoundedOriginalPassthrough
                    && CanPassThroughBoundedOriginalImage(imageData, maxDimension, existingWebpPassthroughBytes))
                {
                    _logger.LogWarning(
                        "Image optimization failed with {ExceptionType}: {ExceptionMessage}. Saving original submitted image. SubmissionId={SubmissionId} ProofIndex={ProofIndex} ContentType={ContentType} Extension={Extension} Bytes={Bytes}",
                        ex.GetType().Name,
                        TrimForLog(ex.Message, 160),
                        submissionId,
                        proofIndex,
                        imageData.contentType,
                        imageData.extension,
                        imageData.bytes.Length);

                    return ImageOptimizationResult.Ok(imageData.bytes, imageData.contentType, imageData.extension);
                }

                _logger.LogError(
                    ex,
                    "Image optimization failed. SubmissionId={SubmissionId} ProofIndex={ProofIndex} ContentType={ContentType} Extension={Extension} Bytes={Bytes}",
                    submissionId,
                    proofIndex,
                    imageData.contentType,
                    imageData.extension,
                    imageData.bytes.Length);
                return ImageOptimizationResult.Failure(userErrorMessage);
            }
        }

        private static bool CanPassThroughBoundedOriginalImage(
            (byte[]? bytes, string? contentType, string? extension) imageData,
            int maxDimension,
            int maxBytes)
        {
            if (imageData.bytes is null
                || imageData.extension is null
                || imageData.bytes.Length > maxBytes
                || !(imageData.extension.Equals("png", StringComparison.OrdinalIgnoreCase)
                    || imageData.extension.Equals("jpg", StringComparison.OrdinalIgnoreCase)
                    || imageData.extension.Equals("jpeg", StringComparison.OrdinalIgnoreCase)
                    || imageData.extension.Equals("webp", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            try
            {
                using var inputStream = new MemoryStream(imageData.bytes);
                var imageInfo = ImageInput.Identify(inputStream);
                if (imageInfo is null
                    || imageInfo.Width > maxDimension
                    || imageInfo.Height > maxDimension
                    || imageInfo.Metadata.ExifProfile is not null
                    || imageInfo.Metadata.IptcProfile is not null
                    || imageInfo.Metadata.XmpProfile is not null)
                {
                    return false;
                }

                return !imageData.extension.Equals("png", StringComparison.OrdinalIgnoreCase)
                    || imageInfo.Metadata.GetPngMetadata().TextData.Count == 0;
            }
            catch
            {
                return false;
            }
        }

        [GeneratedRegex(@"data:(?<type>.+?);base64,(?<data>.+)")]
        protected static partial Regex DataUriRegex();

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
            return biomarkers.All(biomarker =>
                biomarker is not null &&
                DateOnly.TryParseExact(
                    biomarker.Date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out _));
        }

        private static bool HasRequiredBiomarkerValues(IEnumerable<BiomarkerData> biomarkers)
        {
            return biomarkers.All(biomarker => biomarker is not null && typeof(BiomarkerData)
                .GetProperties()
                .Where(property => !string.Equals(property.Name, nameof(BiomarkerData.Date), StringComparison.Ordinal))
                .Select(property => property.GetValue(biomarker))
                .OfType<double>()
                .Any(double.IsFinite));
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

        private sealed record ImageOptimizationResult(bool Success, byte[]? Bytes, string? ContentType, string? Extension, string ErrorMessage)
        {
            public static ImageOptimizationResult Ok(byte[] bytes, string contentType, string extension)
                => new(true, bytes, contentType, extension, "");

            public static ImageOptimizationResult Failure(string errorMessage)
                => new(false, null, null, null, errorMessage);
        }
    }

    public sealed class PaymentStatusRequest
    {
        public string? InvoiceId { get; set; }
        public string? ApplicantName { get; set; }
        public string? AccountEmail { get; set; }
        public string? SubmissionType { get; set; }
    }

    public sealed class ApplicationSubmissionStatusRequest
    {
        public string? SubmissionId { get; set; }
    }

    public sealed class InterviewRequestData
    {
        [Required]
        [EmailAddress]
        public string? Email { get; set; }
    }
}
