using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Controllers;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using System.Reflection;
using System.Text.Json.Nodes;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class ApplicationControllerValidationTests(TestWebApplicationFactory sharedFactory)
    : IClassFixture<TestWebApplicationFactory>
{
    [Fact]
    public void FailedSubmissionReport_IsLoggedAsClientWarning()
    {
        var factory = sharedFactory;
        var logger = new RecordingLogger<ApplicationController>();
        var controller = CreateController(factory, logger: logger);

        var legacy = System.Text.Json.JsonSerializer.Deserialize<SubmissionReportData>("""
            {
                "SubmissionId": "a0a2aabd-1cb2-4040-a6f2-01d75442c472",
                "Phase": "failed", "PagePath": "/apply", "SubmissionKind": "full-application",
                "ErrorType": "HTTP 413", "ErrorMessage": "private@example.test",
                "ProofDataUrlLengths": [184, 503]
            }
            """);

        var result = controller.SubmissionReport(legacy!);

        Assert.IsType<OkObjectResult>(result);
        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("Application submission client report failed.", warning.Message);
        Assert.Contains("HTTP 413", warning.Message);
        Assert.Contains("184,503", warning.Message);
        Assert.Contains(legacy!.SubmissionId!, warning.Message);
        Assert.DoesNotContain("private@example.test", warning.Message);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Error);
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("private")]
    public void SubmissionReport_DoesNotLogUnrecognizedClientLabels(string phase)
    {
        var logger = new RecordingLogger<ApplicationController>();
        var controller = CreateController(sharedFactory, logger: logger);
        const string text = "private@example.test";

        controller.SubmissionReport(new SubmissionReportData
        {
            SubmissionId = text, Phase = phase, PagePath = "/apply/" + text,
            SubmissionKind = text, ErrorType = "HTTP 413 " + text
        });

        Assert.DoesNotContain("private", Assert.Single(logger.Entries).Message);
    }

    [Fact]
    public async Task ApplicationInvalidModelStateReturnsValidationProblemDetails()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);
        controller.ModelState.AddModelError(nameof(ApplicantData.AccountEmail), "Email is invalid.");

        var result = await controller.Application(new ApplicantData(), CancellationToken.None);

        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        var details = Assert.IsType<ValidationProblemDetails>(objectResult.Value);
        Assert.True(details.Errors.ContainsKey(nameof(ApplicantData.AccountEmail)));
    }

    [Fact]
    public async Task ApplicationNullBodyReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(null!, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Applicant data is null.", badRequest.Value);
    }

    [Fact]
    public async Task SubmissionStatusReturnsTheCompletedCheckoutResponseWithoutCaching()
    {
        var factory = sharedFactory;
        var store = factory.Services.GetRequiredService<ApplicationSubmissionRetryStore>();
        var expected = new ApplicationSubmissionResponse(
            true,
            true,
            "https://pay.example.test/invoice-1",
            "invoice-1");
        await using (var lease = await store.AcquireAsync("submission-1", "fingerprint-1", CancellationToken.None))
        {
            lease.Complete(expected);
        }
        var controller = CreateController(factory);

        var result = await controller.SubmissionStatus(
            new ApplicationSubmissionStatusRequest { SubmissionId = " submission-1 " },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(expected, ok.Value);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task SubmissionStatusReturnsNotFoundForAnUnknownSubmission()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.SubmissionStatus(
            new ApplicationSubmissionStatusRequest { SubmissionId = "unknown-submission" },
            CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task ApplicationMissingNameReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData { AccountEmail = "athlete@example.test" }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Applicant name is required.", badRequest.Value);
    }

    [Fact]
    public async Task FullApplicationMissingAccountEmailReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            DateOfBirth = new DateOfBirthData { Year = 1980, Month = 1, Day = 2 }
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Account email is required.", badRequest.Value);
    }

    [Fact]
    public async Task FullApplicationInvalidAccountEmailReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            AccountEmail = "not-an-email",
            DateOfBirth = new DateOfBirthData { Year = 1980, Month = 1, Day = 2 }
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Account email is invalid.", badRequest.Value);
    }

    [Fact]
    public async Task FullApplicationMissingDateOfBirthReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            AccountEmail = "athlete@example.test",
            Biomarkers = [new BiomarkerData()],
            ProfilePic = "data:image/png;base64,AA==",
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Date of birth is required.", badRequest.Value);
    }

    [Fact]
    public async Task FullApplicationInvalidDateOfBirthReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            AccountEmail = "athlete@example.test",
            DateOfBirth = new DateOfBirthData { Year = 1980, Month = 2, Day = 31 }
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Date of birth is invalid.", badRequest.Value);
    }

    [Fact]
    public async Task FullApplicationFutureDateOfBirthReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);
        var tomorrow = DateTime.UtcNow.Date.AddDays(1);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            AccountEmail = "athlete@example.test",
            DateOfBirth = new DateOfBirthData { Year = tomorrow.Year, Month = tomorrow.Month, Day = tomorrow.Day }
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Date of birth cannot be in the future.", badRequest.Value);
    }

    [Fact]
    public async Task FullApplicationMissingBiomarkersReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            AccountEmail = "athlete@example.test",
            DateOfBirth = new DateOfBirthData { Year = 1980, Month = 1, Day = 2 },
            ProfilePic = "data:image/png;base64,AA==",
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Biomarker data is required.", badRequest.Value);
    }

    [Fact]
    public async Task FullApplicationMissingProofReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            AccountEmail = "athlete@example.test",
            DateOfBirth = new DateOfBirthData { Year = 1980, Month = 1, Day = 2 },
            Biomarkers = [new BiomarkerData()],
            ProfilePic = "data:image/png;base64,AA=="
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Proof attachment is required.", badRequest.Value);
    }

    [Theory]
    [InlineData(null, "missing_profile_picture")]
    [InlineData("data:,", "invalid_profile_image")]
    [InlineData("data:image/png;base64,%%%", "profile_image_parse_failed")]
    [InlineData("data:image/png;base64,AA==", "profile_image_processing_failed")]
    public async Task FullApplicationInvalidProfilePictureIdentifiesTheRecoverableField(string? picture, string code)
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var application = CreateValidFullApplication();
        application.ProfilePic = picture;
        var result = await controller.Application(application, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(badRequest.Value);
        Assert.Equal(400, problem.Status);
        Assert.Equal("profilePic", problem.Extensions["field"]);
        Assert.Equal(code, problem.Extensions["code"]);
        Assert.False(string.IsNullOrWhiteSpace(problem.Detail));
    }

    [Theory]
    [InlineData("data:,", "invalid_profile_image")]
    [InlineData("data:image/png;base64,%%%", "profile_image_parse_failed")]
    [InlineData("data:image/png;base64,AA==", "profile_image_processing_failed")]
    public async Task EditRequestInvalidProfilePictureIdentifiesTheRecoverableField(string picture, string code)
    {
        var application = CreateValidFullApplication();
        application.Name = sharedFactory.Services.GetRequiredService<IAthleteSnapshotProvider>()
            .GetAthletesSnapshot().OfType<System.Text.Json.Nodes.JsonObject>()
            .Select(athlete => athlete["Name"]!.GetValue<string>()).OrderBy(name => name, StringComparer.Ordinal).First();
        application.ProfilePic = picture;
        application.DateOfBirth = null;
        application.Biomarkers = null;
        application.ProofPics = null;
        var result = await CreateController(sharedFactory).Application(application, CancellationToken.None);
        var problem = Assert.IsType<ProblemDetails>(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Equal(400, problem.Status);
        Assert.Equal("profilePic", problem.Extensions["field"]);
        Assert.Equal(code, problem.Extensions["code"]);
    }

    [Fact]
    public async Task ResultSubmissionMissingBiomarkerDateReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            Biomarkers = [new BiomarkerData()],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Biomarker date is required.", badRequest.Value);
    }

    [Fact]
    public async Task ResultSubmissionNullBiomarkerRowReturnsDateRequiredBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            Biomarkers = [null!],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Biomarker date is required.", badRequest.Value);
    }

    [Fact]
    public async Task ResultSubmissionInvalidAccountEmailReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            AccountEmail = "not-an-email",
            Biomarkers = [new BiomarkerData { Date = "2026-02-02", AlbGL = 45 }],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Account email is invalid.", badRequest.Value);
    }

    [Theory]
    [InlineData("02/02/2026")]
    [InlineData("2026-02-31")]
    public async Task ResultSubmissionInvalidBiomarkerDateReturnsBadRequestBeforeProcessing(string biomarkerDate)
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            Biomarkers = [new BiomarkerData { Date = biomarkerDate }],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Biomarker date is invalid.", badRequest.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SubmissionWithFutureBiomarkerDateContinuesToValueValidation(bool fullApplication)
    {
        var controller = CreateController(sharedFactory);
        var application = fullApplication ? CreateValidFullApplication() : new ApplicantData
        {
            Name = "Applicant Ada",
            ProofPics = ["data:image/png;base64,AA=="]
        };
        application.Biomarkers = [new BiomarkerData { Date = "2099-01-01" }];

        var result = await controller.Application(application, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Biomarker result value is required.", badRequest.Value);
    }

    [Fact]
    public async Task ResultSubmissionMissingBiomarkerValuesReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            Biomarkers = [new BiomarkerData { Date = "2026-02-02" }],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Biomarker result value is required.", badRequest.Value);
    }

    [Fact]
    public async Task ResultSubmissionWithBortzDifferenceMissingBortzPanelReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Klaus Townsend",
            ChronoPhenoDifference = "-1.23",
            ChronoBortzDifference = "-2.34",
            Biomarkers =
            [
                new BiomarkerData
                {
                    // The athlete has a complete draw on July 1. It must never fill this one.
                    Date = "2026-07-02",
                    NeutrophilPc = 49,
                    MonocytePc = 8.7
                }
            ],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Submitted bortz age results require all Bortz biomarkers.", badRequest.Value);
    }

    [Fact]
    public async Task ResultSubmissionWithPhenoDifferenceMissingPhenoPanelReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            ChronoPhenoDifference = "-1.23",
            Biomarkers =
            [
                new BiomarkerData
                {
                    Date = "2026-02-02",
                    AlbGL = 45
                }
            ],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Submitted pheno age results require all pheno biomarkers.", badRequest.Value);
    }

    [Fact]
    public async Task SubmissionWithCompleteBortzPanelButNoBortzResultReturnsBadRequest()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            ChronoPhenoDifference = "-2.0",
            Biomarkers =
            [
                new BiomarkerData
                {
                    Date = "2026-02-02",
                    AlbGL = 45,
                    CreatUmolL = 80,
                    GluMmolL = 5,
                    CrpMgL = 0.5,
                    Wbc1000cellsuL = 5,
                    LymPc = 35,
                    McvFL = 90,
                    RdwPc = 12,
                    AlpUL = 70,
                    Hba1cMmolMol = 35,
                    UreaMmolL = 5,
                    CholesterolMmolL = 4,
                    CystatinCMgL = 0.8,
                    GgtUL = 20,
                    Rbc10e12L = 4.8,
                    MonocytePc = 8,
                    NeutrophilPc = 55,
                    AltUL = 20,
                    ShbgNmolL = 40,
                    VitaminDNmolL = 100,
                    MchPg = 30,
                    ApoA1GL = 1.5
                }
            ],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("A complete Bortz panel requires a Bortz age result.", badRequest.Value);
    }

    [Fact]
    public async Task ResultSubmissionMissingProofReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            Biomarkers = [new BiomarkerData { Date = "2026-02-02", AlbGL = 45 }]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Proof attachment is required.", badRequest.Value);
    }

    [Fact]
    public async Task ResultSubmissionBlankProofReturnsProofRequiredBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            Biomarkers = [new BiomarkerData { Date = "2026-02-02", AlbGL = 45 }],
            ProofPics = [" "]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Proof attachment is required.", badRequest.Value);
    }

    [Fact]
    public async Task ResultSubmissionTooManyProofsReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            Biomarkers = [new BiomarkerData { Date = "2026-02-02", AlbGL = 45 }],
            ProofPics = Enumerable.Range(0, 38)
                .Select(index => $"data:image/png;base64,proof-{index}")
                .ToList()
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("You can upload a maximum of 37 proof images.", badRequest.Value);
    }

    [Fact]
    public async Task DuplicateProofsAreCollapsedBeforeCountValidation()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);
        var applicant = new ApplicantData
        {
            Name = "Applicant Ada",
            ProofPics = Enumerable.Repeat("data:image/png;base64,AA==", 38)
                .Append(" ")
                .ToList()
        };

        var result = await controller.Application(applicant, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Biomarker data is required.", badRequest.Value);
        Assert.Equal("data:image/png;base64,AA==", Assert.Single(applicant.ProofPics!));
    }

    [Theory]
    [InlineData("submission-safe", "submission-safe")]
    [InlineData("submission-\r\nforged", "submission-\\r\\nforged")]
    [InlineData("  submission-\nline  ", "submission-\\nline")]
    public void SubmissionIdNormalizationEscapesLogLineBreaks(string submitted, string expected)
    {
        var method = typeof(ApplicationController).GetMethod(
            "NormalizeSubmissionId",
            BindingFlags.Static | BindingFlags.NonPublic);

        var normalized = Assert.IsType<string>(method!.Invoke(null, [submitted]));

        Assert.Equal(expected, normalized);
        Assert.DoesNotContain('\r', normalized);
        Assert.DoesNotContain('\n', normalized);
    }

    [Fact]
    public void BlankEquivalentSubmissionIdsReceiveDistinctRetryKeys()
    {
        var method = typeof(ApplicationController).GetMethod(
            "NormalizeSubmissionId",
            BindingFlags.Static | BindingFlags.NonPublic);

        var first = Assert.IsType<string>(method!.Invoke(null, ["\r\n"]));
        var second = Assert.IsType<string>(method.Invoke(null, [" \r\n\t"]));

        Assert.True(Guid.TryParseExact(first, "N", out _));
        Assert.True(Guid.TryParseExact(second, "N", out _));
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void LogValueNormalizationEscapesLineBreaksBeforeTruncating()
    {
        var method = typeof(ApplicationController).GetMethod(
            "TrimForLog",
            BindingFlags.Static | BindingFlags.NonPublic);

        var normalized = Assert.IsType<string>(method!.Invoke(null, ["abc\r\ndef", 8]));

        Assert.Equal("abc\\r\\nd", normalized);
        Assert.DoesNotContain('\r', normalized);
        Assert.DoesNotContain('\n', normalized);
    }

    [Fact]
    public async Task ResultSubmissionProofValidationRecordsServerStatistics()
    {
        var factory = sharedFactory;
        var statistics = factory.Services.GetRequiredService<SiteStatisticsService>();
        var controller = CreateController(factory, statistics);

        var result = await controller.Application(new ApplicantData
        {
            Name = "nopara73",
            Biomarkers = [new BiomarkerData { Date = "2026-02-02", AlbGL = 45 }],
            ProofPics = ["data:image/png;base64,not-base64"]
        }, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);

        var dashboard = await statistics.GetDashboardAsync(new SiteStatisticsDashboardQuery
        {
            Range = "30d",
            Flow = "application",
            Limit = 20
        });

        var submitFailure = Assert.Single(dashboard.Events, ev => ev.EventName == "application_submit_failed");
        Assert.Equal("failed", submitFailure.Outcome);
        Assert.Equal("proof_parse_failed", submitFailure.ErrorCode);

        var proofFailure = Assert.Single(dashboard.Events, ev => ev.EventName == "proof_processing_failed");
        Assert.Equal("failed", proofFailure.Outcome);
        Assert.Equal("proof_parse_failed", proofFailure.ErrorCode);
        Assert.Equal("1", proofFailure.Metadata["proofCount"]);
        Assert.Equal("1", proofFailure.Metadata["proofIndex"]);
    }

    [Fact]
    public async Task ResultSubmissionMissingBiomarkersReturnsBadRequestBeforeProcessing()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);

        var result = await controller.Application(new ApplicantData
        {
            Name = "Applicant Ada",
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("Biomarker data is required.", badRequest.Value);
    }

    [Theory]
    [InlineData("division", "Division is required.")]
    [InlineData("flag", "Flag is required.")]
    [InlineData("why", "Why is required.")]
    [InlineData("mediaContact", "Media contact is required.")]
    public async Task FullApplicationMissingRequiredProfileFieldReturnsBadRequestBeforeProcessing(string missingField, string expectedError)
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);
        var applicantData = CreateValidFullApplication();

        switch (missingField)
        {
            case "division":
                applicantData.Division = null;
                break;
            case "flag":
                applicantData.Flag = null;
                break;
            case "why":
                applicantData.Why = null;
                break;
            case "mediaContact":
                applicantData.MediaContact = null;
                break;
        }

        var result = await controller.Application(applicantData, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(expectedError, badRequest.Value);
    }

    [Fact]
    public async Task InterviewRequestInvalidModelStateReturnsValidationProblemDetails()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);
        controller.ModelState.AddModelError(nameof(InterviewRequestData.Email), "Email is invalid.");

        var result = await controller.InterviewRequest(new InterviewRequestData(), CancellationToken.None);

        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        var details = Assert.IsType<ValidationProblemDetails>(objectResult.Value);
        Assert.True(details.Errors.ContainsKey(nameof(InterviewRequestData.Email)));
    }

    [Theory]
    [InlineData(" athlete@example.test ", "athlete@example.test")]
    [InlineData("Applicant Ada <athlete@example.test>", "athlete@example.test")]
    [InlineData("Applicant Ada <mailto:athlete@example.test?subject=Longevity>", "athlete@example.test")]
    [InlineData("mailto:athlete@example.test", "athlete@example.test")]
    [InlineData("mailto:athlete@example.test?subject=Longevity", "athlete@example.test")]
    [InlineData("not-an-email", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeOptionalAccountEmail_TrimsValidEmailAndDropsInvalidEmail(string? accountEmail, string? expected)
    {
        var method = typeof(ApplicationController).GetMethod("NormalizeOptionalAccountEmail", BindingFlags.Static | BindingFlags.NonPublic);

        var normalized = (string?)method!.Invoke(null, [accountEmail]);

        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(" athlete@example.test ", "athlete@example.test")]
    [InlineData("Applicant Ada <athlete@example.test>", "athlete@example.test")]
    [InlineData("Applicant Ada <mailto:athlete@example.test?subject=Longevity>", "athlete@example.test")]
    [InlineData("mailto:athlete@example.test", "athlete@example.test")]
    [InlineData("mailto:athlete@example.test?subject=Longevity", "athlete@example.test")]
    [InlineData("https://example.test/athlete", null)]
    [InlineData("not-an-email", null)]
    [InlineData(null, null)]
    public void ResolveExistingAthleteContactEmail_UsesOnlyValidPublicMediaContact(string? mediaContact, string? expected)
    {
        var method = typeof(ApplicationController).GetMethod("ResolveExistingAthleteContactEmail", BindingFlags.Static | BindingFlags.NonPublic);
        var existingFields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["MediaContact"] = mediaContact
        };

        var resolved = (string?)method!.Invoke(null, [existingFields]);

        Assert.Equal(expected, resolved);
    }

    [Fact]
    public async Task SameDraw_UsesOnlyTheSelectedAthletesApprovedReportForValidation()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var environment = new TestWebHostEnvironment { WebRootPath = root.FullName };
            var folder = root.CreateSubdirectory(Path.Combine("athletes", "sample"));
            var first = RedemptionArcTests.Panel("2026-03-01", 0);
            first.Remove("LymPc");
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "athlete.json"),
                RedemptionArcTests.Athlete("sample", first).ToJsonString());
            var last = new BiomarkerData { Date = "2026-03-01", LymPc = 39.01 };
            var request = new ApplicantData
            {
                Name = "sample", Biomarkers = [last], ProofPics = ["data:image/png;base64,AA=="]
            };
            async Task<object?> ErrorAsync()
            {
                var controller = CreateController(sharedFactory, environment: environment);
                var result = await controller.Application(request, CancellationToken.None);
                return Assert.IsType<BadRequestObjectResult>(result).Value;
            }
            Assert.Equal("Combined total exceeds 100% of WBC.", await ErrorAsync());
            last.LymPc = 39;
            Assert.Equal("A complete Bortz panel requires a Bortz age result.", await ErrorAsync());
            Assert.Null(last.NeutrophilPc);
            request.ChronoBortzDifference = "-2";
            request.Name = "another";
            Assert.Equal("Submitted bortz age results require all Bortz biomarkers.", await ErrorAsync());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SameDraw_RejectsExcessDifferentialsAcrossPartialRecordsBeforeProcessingProofs()
    {
        var result = await CreateController(sharedFactory).Application(new ApplicantData
        {
            Name = "Synthetic draw",
            Biomarkers =
            [
                new BiomarkerData { Date = "2026-03-01", MonocytePc = 10, NeutrophilPc = 60 },
                new BiomarkerData { Date = "2026-03-01", LymPc = 30.01 }
            ],
            ProofPics = ["data:image/png;base64,AA=="]
        }, CancellationToken.None);
        Assert.Equal("Combined total exceeds 100% of WBC.", Assert.IsType<BadRequestObjectResult>(result).Value);
    }

    [Theory]
    [InlineData("stage_name", "shared_name", "{")]
    [InlineData("stage_name", "another", """{"Name":"Shared Name"}""")]
    [InlineData("shared-name", "shared_name", """{"Name":"Another Athlete"}""")]
    public void ProfileChangesDoNotBorrowAnotherAthletesContactOrPaymentHistory(
        string firstFolder, string secondFolder, string secondProfile)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            void Save(string key, string json)
            {
                var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "athletes", key));
                File.WriteAllText(Path.Combine(folder.FullName, "athlete.json"), json);
            }

            Save(firstFolder, """{"Name":"Other","DisplayName":"Shared Name","MediaContact":"other@example.test"}""");
            Save(secondFolder, secondProfile);

            var env = new TestWebHostEnvironment { WebRootPath = root.FullName };
            var match = ApplicationController.ReadExistingAthlete(env, "shared_name", "Shared Name", snapshots: null);
            Assert.Null(match);
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("anna-maria-lane", "Submitted Athlete")]
    [InlineData("stage_name", "Stored Athlete")]
    public void ExistingAthleteEditsUseTheProfileFromTheMatchedFolder(string folderKey, string submittedName)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var athleteFolder = Path.Combine(tempRoot, "athletes", "anna_maria-lane");
            Directory.CreateDirectory(athleteFolder);
            File.WriteAllText(
                Path.Combine(athleteFolder, "athlete.json"),
                """
                {
                  "Name": "Stored Athlete",
                  "MediaContact": "athlete@example.test"
                }
                """);

            var other = Directory.CreateDirectory(Path.Combine(tempRoot, "athletes", "other"));
            File.WriteAllText(Path.Combine(other.FullName, "athlete.json"),
                """{"DisplayName":"Submitted Athlete","MediaContact":"other@example.test"}""");

            var environment = new TestWebHostEnvironment { WebRootPath = tempRoot };
            var roster = new MutableAthleteSnapshot(new JsonArray
            {
                new JsonObject { ["AthleteSlug"] = "other", ["DisplayName"] = submittedName, ["LowestBortzAge"] = 34 },
                new JsonObject { ["AthleteSlug"] = "anna_maria_lane", ["Name"] = "Stored Athlete" }
            });
            var athlete = Assert.IsType<ApplicationController.ExistingApplicationAthlete>(
                ApplicationController.ReadExistingAthlete(environment, folderKey, submittedName, roster));

            Assert.Equal("athlete@example.test", athlete.Fields["MediaContact"]);
            Assert.Equal("anna_maria-lane", athlete.FolderKey);
            Assert.Equal("anna_maria_lane", athlete.Slug);
            Assert.Equal(athlete.Slug, athlete.Snapshot!["AthleteSlug"]!.GetValue<string>());
            var decision = ApplicationPaymentPolicy.Evaluate(new ApplicantData { Name = submittedName },
                isResultSubmissionOnly: false, isEditSubmissionOnly: true, athlete.Fields, athlete.Snapshot);
            Assert.True(decision.Success);
            Assert.False(decision.IsPro);

            var batch = Directory.CreateDirectory(Path.Combine(tempRoot, "athletes", "incoming"));
            Directory.Move(athleteFolder, Path.Combine(batch.FullName, "anna_maria-lane"));
            Assert.Null(ApplicationController.ReadExistingAthlete(environment, folderKey, "Stored Athlete", roster));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData(" athlete@example.test ", "Applicant Ada", 1, "athlete@example.test", "Applicant Ada")]
    [InlineData("Applicant Ada <athlete@example.test>", "Applicant Ada", 1, "athlete@example.test", "Applicant Ada")]
    [InlineData("athlete@example.test", " Applicant Ada ", 1, "athlete@example.test", "Applicant Ada")]
    [InlineData("https://example.test/athlete", "Applicant Ada", 0, null, null)]
    [InlineData(null, "Applicant Ada", 0, null, null)]
    public void AddReplyToIfValid_UsesOnlyValidContactEmail(
        string? accountEmail,
        string? displayName,
        int expectedCount,
        string? expectedEmail,
        string? expectedName)
    {
        var method = typeof(ApplicationController).GetMethod("AddReplyToIfValid", BindingFlags.Static | BindingFlags.NonPublic);
        var message = new MimeMessage();

        method!.Invoke(null, [message, accountEmail, displayName]);

        Assert.Equal(expectedCount, message.ReplyTo.Count);
        if (expectedCount == 0)
            return;

        var mailbox = Assert.IsType<MailboxAddress>(message.ReplyTo[0]);
        Assert.Equal(expectedEmail, mailbox.Address);
        Assert.Equal(expectedName, mailbox.Name);
    }

    [Fact]
    public void InterviewRequestEmail_UsesRequesterAsReplyTo()
    {
        var method = typeof(ApplicationController).GetMethod("BuildInterviewRequestEmail", BindingFlags.Static | BindingFlags.NonPublic);
        var config = new Config
        {
            EmailFrom = "lwc@example.test",
            EmailTo = "admin@example.test"
        };

        var message = Assert.IsType<MimeMessage>(method!.Invoke(null, [config, " athlete@example.test "]));

        Assert.Equal("LWC Interview Request", message.Subject);
        Assert.Equal("admin@example.test", Assert.IsType<MailboxAddress>(message.To[0]).Address);
        var replyTo = Assert.IsType<MailboxAddress>(message.ReplyTo[0]);
        Assert.Equal("athlete@example.test", replyTo.Address);
        Assert.Equal("athlete@example.test", replyTo.Name);
        Assert.Equal("Interview request received.", message.TextBody);
        Assert.DoesNotContain("athlete@example.test", message.TextBody);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("www.example.test/athlete", "https://www.example.test/athlete")]
    [InlineData("example.test/athlete", "https://example.test/athlete")]
    [InlineData("instagram.com/athlete", "https://instagram.com/athlete")]
    [InlineData("https://example.test/athlete", "https://example.test/athlete")]
    [InlineData("not a url", "not a url")]
    public void NormalizeSubmittedPersonalLink_AddsHttpsToDomainLinks(string? value, string? expected)
    {
        var method = typeof(ApplicationController).GetMethod("NormalizeSubmittedPersonalLink", BindingFlags.Static | BindingFlags.NonPublic);

        var normalized = (string?)method!.Invoke(null, [value]);

        Assert.Equal(expected, normalized);
    }

    [Fact]
    public void InterviewRequest_DoesNotPersistOrLogRawRequesterEmail()
    {
        string? sourcePath = null;
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "LongevityWorldCup.Website",
                "Controllers",
                "ApplicationController.cs");
            if (File.Exists(candidate))
            {
                sourcePath = candidate;
                break;
            }

            directory = directory.Parent;
        }

        Assert.NotNull(sourcePath);

        var source = File.ReadAllText(sourcePath);
        var actionStart = source.IndexOf("public async Task<IActionResult> InterviewRequest", StringComparison.Ordinal);
        var actionEnd = source.IndexOf("[HttpPost(\"payment-status\")]", actionStart, StringComparison.Ordinal);

        Assert.True(actionStart >= 0);
        Assert.True(actionEnd > actionStart);

        var actionBody = source[actionStart..actionEnd];

        Assert.DoesNotContain("NewsletterService.SubscribeAsync(email", actionBody);
        Assert.DoesNotContain("{Email}", actionBody);
        Assert.Contains("Failed to send interview request email.", actionBody);
    }

    [Fact]
    public void SubmissionConfirmationSubject_UsesResultUploadCopyForResultSubmissions()
    {
        var method = typeof(ApplicationController).GetMethod("BuildSubmissionConfirmationSubject", BindingFlags.Static | BindingFlags.NonPublic);

        var subject = (string?)method!.Invoke(null, [true, false]);

        Assert.Equal("Your Longevity World Cup result upload was received", subject);
    }

    [Fact]
    public void SubmissionConfirmationRecipient_DoesNotPutApplicantNameInEmailHeader()
    {
        var method = typeof(ApplicationController).GetMethod("CreateSubmissionConfirmationRecipient", BindingFlags.Static | BindingFlags.NonPublic);

        var recipient = Assert.IsType<MailboxAddress>(method!.Invoke(null, ["athlete@example.test"]));

        Assert.Equal("athlete@example.test", recipient.Address);
        Assert.Equal(string.Empty, recipient.Name);
    }

    [Fact]
    public void SubmissionConfirmationSubject_UsesChangeRequestCopyForEditSubmissions()
    {
        var method = typeof(ApplicationController).GetMethod("BuildSubmissionConfirmationSubject", BindingFlags.Static | BindingFlags.NonPublic);

        var subject = (string?)method!.Invoke(null, [false, true]);

        Assert.Equal("Your Longevity World Cup change request was received", subject);
    }

    [Fact]
    public void SubmissionConfirmationBody_UsesResultUploadCopyForResultSubmissions()
    {
        var method = typeof(ApplicationController).GetMethod("BuildSubmissionConfirmationBody", BindingFlags.Static | BindingFlags.NonPublic);

        var body = (string?)method!.Invoke(null, ["Athlete Ada", true, false, "https://pay.example.test/invoice", false, "https://slack.example.test/invite", false]);

        Assert.NotNull(body);
        Assert.Contains("Hey Athlete Ada,", body);
        Assert.Contains("result upload and proof", body);
        Assert.Contains("update your athlete profile", body);
        Assert.Contains("https://pay.example.test/invoice", body);
        Assert.Contains("Questions, concerns, or signs of aging? Reply to this email.", body);
        Assert.Contains("Want to hang out with other longevity athletes?", body);
        Assert.Contains("https://slack.example.test/invite", body);
        Assert.Contains("If you haven't paid yet, complete your payment here:", body);
        Assert.DoesNotContain("Your payment link is unavailable.", body);
        Assert.DoesNotContain("application, which usually takes a day or two", body);
    }

    [Fact]
    public void SubmissionConfirmationBody_ExplainsUnavailableResultUploadPaymentPage()
    {
        var method = typeof(ApplicationController).GetMethod("BuildSubmissionConfirmationBody", BindingFlags.Static | BindingFlags.NonPublic);

        var body = (string?)method!.Invoke(null, ["Athlete Ada", true, false, null, true, "https://slack.example.test/invite", false]);

        Assert.NotNull(body);
        Assert.Contains("result upload and proof", body);
        Assert.Contains("Your payment link is unavailable. We'll email you the next step.", body);
        Assert.DoesNotContain("complete your payment here", body);
        Assert.DoesNotContain("https://pay.example.test/invoice", body);
    }

    [Fact]
    public void SubmissionConfirmationBody_UsesChangeRequestCopyForEditSubmissions()
    {
        var method = typeof(ApplicationController).GetMethod("BuildSubmissionConfirmationBody", BindingFlags.Static | BindingFlags.NonPublic);

        var body = (string?)method!.Invoke(null, ["Athlete Ada", false, true, null, true, "https://slack.example.test/invite", false]);

        Assert.NotNull(body);
        Assert.Contains("Hey Athlete Ada,", body);
        Assert.Contains("profile change request", body);
        Assert.Contains("update your athlete profile", body);
        Assert.Contains("Questions, concerns, or signs of aging? Reply to this email.", body);
        Assert.Contains("https://slack.example.test/invite", body);
        Assert.DoesNotContain("result upload and proof", body);
        Assert.DoesNotContain("application, which usually takes a day or two", body);
        Assert.DoesNotContain("Your payment link is unavailable.", body);
    }

    [Fact]
    public void SubmissionConfirmationBody_PreservesApplicationCopyForFullApplications()
    {
        var method = typeof(ApplicationController).GetMethod("BuildSubmissionConfirmationBody", BindingFlags.Static | BindingFlags.NonPublic);

        var body = (string?)method!.Invoke(null, ["Applicant Ada", false, false, null, false, "https://slack.example.test/invite", false]);

        Assert.NotNull(body);
        Assert.Contains("Hey Applicant Ada,", body);
        Assert.Contains("application, which usually takes a day or two", body);
        Assert.Contains("Questions, concerns, or signs of aging? Reply to this email.", body);
        Assert.Contains("https://slack.example.test/invite", body);
        Assert.DoesNotContain("result upload and proof", body);
    }

    [Fact]
    public void SubmissionConfirmationBody_ExplainsUnavailableApplicationPaymentPage()
    {
        var method = typeof(ApplicationController).GetMethod("BuildSubmissionConfirmationBody", BindingFlags.Static | BindingFlags.NonPublic);

        var body = (string?)method!.Invoke(null, ["Applicant Ada", false, false, null, true, "https://slack.example.test/invite", false]);

        Assert.NotNull(body);
        Assert.Contains("application, which usually takes a day or two", body);
        Assert.Contains("Your payment link is unavailable. We'll email you the next step.", body);
        Assert.DoesNotContain("complete your payment here", body);
    }

    [Fact]
    public void SubmissionConfirmationHtmlBody_UsesLinkedSlackTextWithoutVisibleRawUrl()
    {
        const string slackInviteUrl = TransactionalEmailFamilyTests.SlackInviteUrl;

        var htmlBody = TransactionalEmailFamilyTests.SubmissionHtml(isResult: true);

        Assert.NotNull(htmlBody);
        Assert.Contains($"href=\"{slackInviteUrl}\"", htmlBody);
        Assert.Contains(">TumbleBit Slack</a>!", htmlBody);
        Assert.DoesNotContain($">{slackInviteUrl}</a>", htmlBody);
        Assert.DoesNotContain($"<br />\n{slackInviteUrl}", htmlBody);
        Assert.Contains("Hey Athlete Ada,", htmlBody);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SubmissionConfirmationHtmlBody_EncodesApplicantSuppliedText(bool isPro)
    {
        var htmlBody = TransactionalEmailFamilyTests.SubmissionHtml(name: "Athlete <Ada & Co>", isResult: true, isPro: isPro);

        Assert.NotNull(htmlBody);
        Assert.Contains("Hey Athlete &lt;Ada &amp; Co&gt;,", htmlBody);
        Assert.DoesNotContain("Hey Athlete <Ada & Co>,", htmlBody);
    }

    [Theory]
    [InlineData(false, false, true, false, true)]
    [InlineData(false, false, false, false, true)]
    [InlineData(false, false, false, true, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, false, false, false, true)]
    [InlineData(true, false, false, true, true)]
    [InlineData(false, true, false, false, true)]
    [InlineData(false, false, true, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, true, false, false, false)]
    public void SubmissionConfirmation_IncludesMerchCouponOnlyForPro(
        bool isResultSubmissionOnly, bool isEditSubmissionOnly, bool hasCheckoutLink, bool paymentUnavailable, bool isPro)
    {
        const string slackInviteUrl = TransactionalEmailFamilyTests.SlackInviteUrl;
        var checkoutLink = hasCheckoutLink ? "https://pay.example.test/invoice" : null;
        var text = TransactionalEmailFamilyTests.SubmissionText(
            "Athlete Ada", isResultSubmissionOnly, isEditSubmissionOnly, checkoutLink, paymentUnavailable, isPro);
        var html = TransactionalEmailFamilyTests.SubmissionHtml(
            "Athlete Ada", isResultSubmissionOnly, isEditSubmissionOnly, checkoutLink, paymentUnavailable, isPro);

        if (isPro)
        {
            Assert.Contains("Use TR784DS7 at checkout in the Longevity World Cup merch store (https://merch.longevityworldcup.com/). The code doesn’t expire.", text);
            Assert.Equal(1, text.Split("TR784DS7", StringSplitOptions.None).Length - 1);
            Assert.Contains("Thanks to Klaus Townsend for making this possible!", text);
            Assert.True(text.IndexOf("Your Pro athlete perk:", StringComparison.Ordinal) <
                text.IndexOf("Questions, concerns, or signs of aging?", StringComparison.Ordinal));
            if (checkoutLink is not null)
                Assert.True(text.IndexOf(checkoutLink, StringComparison.Ordinal) < text.IndexOf("Your Pro athlete perk:", StringComparison.Ordinal));
            Assert.Contains(">Your Pro athlete perk: 10% off all merch</p>", html);
            Assert.Equal(1, html.Split(">TR784DS7</span>", StringSplitOptions.None).Length - 1);
            Assert.Contains("href=\"https://merch.longevityworldcup.com/\"", html);
            Assert.Contains(">Longevity World Cup merch store</a>. The code doesn’t expire.", html);
            Assert.DoesNotContain("merch store (https://merch.longevityworldcup.com/)", html);
        }
        else
        {
            Assert.DoesNotContain("TR784DS7", text);
            Assert.DoesNotContain("Your Pro athlete perk:", text);
            Assert.DoesNotContain("Klaus Townsend", text);
            Assert.DoesNotContain("TR784DS7", html);
            Assert.DoesNotContain("merch.longevityworldcup.com", html);
        }

        Assert.Contains("Questions, concerns, or signs of aging? Reply to this email.", text);
        Assert.Contains($"href=\"{slackInviteUrl}\"", html);
    }

    [Fact]
    public void ApplicationSubmit_TreatsPostEmailInvoiceFailureAsAcceptedSubmission()
    {
        var source = ReadApplicationControllerSource();
        var failureStart = source.IndexOf("Application submission was saved but BTCPay invoice creation failed.", StringComparison.Ordinal);
        var acceptedReturn = source.IndexOf("return Ok(paymentUnavailableResponse);", failureStart, StringComparison.Ordinal);
        var failureEnd = acceptedReturn + "return Ok(paymentUnavailableResponse);".Length;

        Assert.True(failureStart >= 0);
        Assert.True(acceptedReturn > failureStart);
        Assert.True(failureEnd > failureStart);

        var failureBody = source[failureStart..failureEnd];

        Assert.Contains("paymentRequired: true", failureBody);
        Assert.Contains("invoiceId: null", failureBody);
        Assert.Contains("checkoutLink: null", failureBody);
        Assert.Contains("PaymentUnavailable: true", failureBody);
        Assert.Contains("CompleteSubmission(paymentUnavailableResponse);", failureBody);
        Assert.Contains("response.CheckoutLink, response.PaymentUnavailable == true", source);
        Assert.Contains("return Ok(paymentUnavailableResponse);", failureBody);
        Assert.DoesNotContain("return StatusCode(500, $\"Application sent, but failed to create BTCPay invoice:", failureBody);
    }

    [Fact]
    public void ApplicationSubmit_ArchivesAndContinuesWhenAdminEmailFails()
    {
        var source = ReadApplicationControllerSource();
        var emailStart = source.IndexOf("// Send the admin notification email.", StringComparison.Ordinal);
        var paymentStart = source.IndexOf("if (!paymentRequired)", emailStart, StringComparison.Ordinal);
        var invoiceStart = source.IndexOf("var invoiceResult = await CreateBtcpayInvoiceAsync", paymentStart, StringComparison.Ordinal);

        Assert.True(emailStart >= 0);
        Assert.True(paymentStart > emailStart);
        Assert.True(invoiceStart > paymentStart);

        var emailBody = source[emailStart..paymentStart];
        var freeSubmissionBody = source[paymentStart..invoiceStart];

        Assert.Contains("archivedSubmissionPath = await PersistApplicationSubmissionArchiveAsync(zipPath, folderKey, submissionId, ct);", emailBody);
        Assert.Contains("catch (Exception ex) when (!ct.IsCancellationRequested)", emailBody);
        Assert.Contains("Application submission email failed after archive was saved.", emailBody);
        Assert.Contains("Application submission email failed and archive could not be saved.", emailBody);
        Assert.Contains("return await StatusCodeWithStatsAsync(500, \"application_archive_failed\", \"Internal server error: application could not be saved.\").ConfigureAwait(false);", emailBody);
        Assert.Contains("return Ok(freeSubmissionResponse);", freeSubmissionBody);
        Assert.Contains("PaymentRequired: false", freeSubmissionBody);
        Assert.Contains("CompleteSubmission(freeSubmissionResponse);", freeSubmissionBody);
        Assert.Contains("AuditEmailDelivered={AuditEmailDelivered} ArchiveSaved={ArchiveSaved}", freeSubmissionBody);
    }

    [Fact]
    public void ApplicationPayments_UseBtcpaysMaximumInvoiceLifetime()
    {
        var source = ReadApplicationControllerSource();
        var firstReference = source.IndexOf("CreateBtcpayInvoiceAsync(", StringComparison.Ordinal);
        var methodStart = source.IndexOf("CreateBtcpayInvoiceAsync(", firstReference + 1, StringComparison.Ordinal);
        var methodEnd = source.IndexOf("private string BuildReviewRedirectUrlForCurrentRequest", methodStart, StringComparison.Ordinal);

        Assert.True(methodStart >= 0);
        Assert.True(methodEnd > methodStart);

        var methodBody = source[methodStart..methodEnd];
        Assert.Contains("ExpirationMinutes: BtcpayInvoiceClient.MaximumInvoiceExpirationMinutes", methodBody);
    }

    [Fact]
    public async Task ApplicationPayments_TreatBtcpayDependencyCancellationAsUnavailable()
    {
        var factory = sharedFactory;
        var controller = CreateController(factory, btcpayInvoices: new TimeoutBtcpayInvoiceClient());
        controller.ControllerContext.HttpContext.Request.Scheme = "https";
        controller.ControllerContext.HttpContext.Request.Host = new HostString("submit.example.test");
        var method = typeof(ApplicationController).GetMethod(
            "CreateBtcpayInvoiceAsync",
            BindingFlags.Instance | BindingFlags.NonPublic);

        var task = Assert.IsAssignableFrom<Task<(bool Success, string? CheckoutLink, string? InvoiceId, string? Error)>>(method!.Invoke(
            controller,
            [
                new Config
                {
                    BTCPayBaseUrl = "https://btcpay.example.test",
                    BTCPayStoreId = "store",
                    BTCPayGreenfieldApiKey = "secret-token"
                },
                new ApplicantData { Name = "Applicant Ada" },
                60m,
                "athlete@example.test",
                false,
                false,
                CancellationToken.None
            ]));

        var result = await task;

        Assert.False(result.Success);
        Assert.Null(result.CheckoutLink);
        Assert.Null(result.InvoiceId);
        Assert.Equal("BTCPay invoice creation timed out.", result.Error);
    }

    [Fact]
    public void ApplicationExternalDependencies_UseThirtySecondTimeouts()
    {
        Assert.Equal(
            TimeSpan.FromSeconds(30),
            PublicRequestTimeoutPolicies.ApplicationExternalDependencyTimeout);

        var source = ReadApplicationControllerSource();

        Assert.Contains(
            "dependencyTimeout.CancelAfter(PublicRequestTimeoutPolicies.ApplicationExternalDependencyTimeout);",
            source);
        Assert.Contains(
            "client.Timeout = checked((int)PublicRequestTimeoutPolicies.ApplicationExternalDependencyTimeout.TotalMilliseconds);",
            source);
    }

    [Fact]
    public void ApplicationSubmit_TimeoutPreservesACompletedPackageWithAFreshToken()
    {
        var source = ReadApplicationControllerSource();
        var catchStart = source.IndexOf(
            "catch (OperationCanceledException ex) when (processingTimeout.IsCancellationRequested)",
            StringComparison.Ordinal);
        var catchEnd = source.IndexOf(
            "private Task TrackApplicationSubmitEventAsync",
            catchStart,
            StringComparison.Ordinal);

        Assert.True(catchStart >= 0);
        Assert.True(catchEnd > catchStart);

        var timeoutBody = source[catchStart..catchEnd];
        Assert.Contains("System.IO.File.Exists(recoverableZipPath)", timeoutBody);
        Assert.Contains("new CancellationTokenSource(TimeSpan.FromSeconds(30))", timeoutBody);
        Assert.Contains("PersistApplicationSubmissionArchiveAsync(", timeoutBody);
        Assert.Contains("archiveTimeout.Token", timeoutBody);
        Assert.Contains("\"application_processing_timeout\"", timeoutBody);
        Assert.Contains("StatusCodes.Status504GatewayTimeout", timeoutBody);
    }

    [Fact]
    public void ApplicationSubmit_CommitsRetryResponseBeforeOptionalPostAcceptanceWork()
    {
        var source = ReadApplicationControllerSource();

        var freeComplete = source.IndexOf("CompleteSubmission(freeSubmissionResponse);", StringComparison.Ordinal);
        var freeReport = source.IndexOf("await TryRecordDiscountSignupAsync(", freeComplete, StringComparison.Ordinal);
        var paymentUnavailableComplete = source.IndexOf("CompleteSubmission(paymentUnavailableResponse);", StringComparison.Ordinal);
        var paymentUnavailableReport = source.IndexOf("await TryRecordDiscountSignupAsync(", paymentUnavailableComplete, StringComparison.Ordinal);
        var paidComplete = source.IndexOf("CompleteSubmission(paidSubmissionResponse);", StringComparison.Ordinal);
        var paidReport = source.IndexOf("await TryRecordDiscountSignupAsync(", paidComplete, StringComparison.Ordinal);

        Assert.True(freeComplete >= 0);
        Assert.True(freeReport > freeComplete);
        Assert.Contains("submissionLease.Complete(response, confirmation);", source);
        Assert.True(paymentUnavailableComplete >= 0);
        Assert.True(paymentUnavailableReport > paymentUnavailableComplete);
        Assert.True(paidComplete >= 0);
        Assert.True(paidReport > paidComplete);
    }

    [Fact]
    public void ApplicationArchive_UsesDurableDataDirectory()
    {
        var source = ReadApplicationControllerSource();
        var methodStart = source.IndexOf("internal virtual async Task<string> PersistApplicationSubmissionArchiveAsync", StringComparison.Ordinal);
        var methodEnd = source.IndexOf("private static string SanitizeArchiveFilePart", methodStart, StringComparison.Ordinal);

        Assert.True(methodStart >= 0);
        Assert.True(methodEnd > methodStart);

        var methodBody = source[methodStart..methodEnd];

        Assert.Contains("EnvironmentHelpers.GetDataDir()", methodBody);
        Assert.Contains("\"ApplicationSubmissions\"", methodBody);
        Assert.Contains("PrivateFiles.CopyNewAsync(source, archivePath, ct)", methodBody);
    }

    [Theory]
    [InlineData(false, false, "https://submit.example.test/review")]
    [InlineData(true, false, "https://submit.example.test/review?from=proof-upload")]
    [InlineData(false, true, "https://submit.example.test/review?from=edit-profile")]
    public void ReviewRedirectUrl_PreservesSubmissionReviewSource(bool isResultSubmissionOnly, bool isEditSubmissionOnly, string expected)
    {
        var factory = sharedFactory;
        var controller = CreateController(factory);
        controller.ControllerContext.HttpContext.Request.Scheme = "https";
        controller.ControllerContext.HttpContext.Request.Host = new HostString("submit.example.test");
        var method = typeof(ApplicationController).GetMethod("BuildReviewRedirectUrlForCurrentRequest", BindingFlags.Instance | BindingFlags.NonPublic);

        var redirectUrl = (string?)method!.Invoke(controller, [isResultSubmissionOnly, isEditSubmissionOnly]);

        Assert.Equal(expected, redirectUrl);
    }

    [Theory]
    [InlineData("longevityworldcup.com", "https://longevityworldcup.com/review")]
    [InlineData("www.longevityworldcup.com", "https://longevityworldcup.com/review")]
    [InlineData("localhost:5000", "http://localhost:5000/review")]
    [InlineData("example.onion", "http://example.onion/review")]
    public void ReviewRedirectUrl_UsesHttpsBehindPublicProxyAndPreservesLocalOrigins(string host, string expected)
    {
        var controller = CreateController(sharedFactory);
        controller.Request.Scheme = "http";
        controller.Request.Host = new HostString(host);
        var method = typeof(ApplicationController).GetMethod("BuildReviewRedirectUrlForCurrentRequest", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.Equal(expected, method!.Invoke(controller, [false, false]));
    }

    [Fact]
    public void BtcpayInvoicePayload_PreservesAccountEmailInMetadata()
    {
        var source = ReadApplicationControllerSource();
        var invoiceRequestStart = source.IndexOf("var invoiceRequest = new BtcpayInvoiceCreateRequest(", StringComparison.Ordinal);
        var payloadEnd = source.IndexOf("_applicationPayments.Register(", invoiceRequestStart, StringComparison.Ordinal);

        Assert.True(invoiceRequestStart >= 0);
        Assert.True(payloadEnd > invoiceRequestStart);

        var metadataBody = source[invoiceRequestStart..payloadEnd];

        Assert.Contains("[\"buyerEmail\"] = accountEmail", metadataBody);
    }

    [Theory]
    [InlineData("result", "Payment detected for result upload.")]
    [InlineData(" RESULT ", "Payment detected for result upload.")]
    [InlineData("edit", "Payment detected for profile change request.")]
    [InlineData("application", "Payment detected for submitted application.")]
    [InlineData("unknown", "Payment detected for submitted application.")]
    [InlineData(null, "Payment detected for submitted application.")]
    public void PaymentFollowupIntro_UsesSubmissionSpecificCopy(string? submissionType, string expected)
    {
        var intro = SmtpApplicationPaymentEmailSender.BuildPaymentFollowupIntro(submissionType);

        Assert.Equal(expected, intro);
    }

    [Theory]
    [InlineData("result", "Athlete email")]
    [InlineData("edit", "Athlete email")]
    [InlineData("application", "Applicant email")]
    [InlineData("unknown", "Applicant email")]
    [InlineData(null, "Applicant email")]
    public void PaymentFollowupContactLabel_UsesSubmissionSpecificLabel(string? submissionType, string expected)
    {
        var label = SmtpApplicationPaymentEmailSender.BuildPaymentFollowupContactLabel(submissionType);

        Assert.Equal(expected, label);
    }

    private static string ReadApplicationControllerSource()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "LongevityWorldCup.Website",
                "Controllers",
                "ApplicationController.cs");
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("ApplicationController.cs was not found.");
    }

    private static ApplicationController CreateController(
        TestWebApplicationFactory factory,
        SiteStatisticsService? statistics = null,
        IBtcpayInvoiceClient? btcpayInvoices = null,
        ILogger<ApplicationController>? logger = null,
        IWebHostEnvironment? environment = null)
    {
        return new ApplicationController(
            environment ?? factory.Services.GetRequiredService<IWebHostEnvironment>(),
            logger ?? NullLogger<ApplicationController>.Instance,
            factory.Services.GetRequiredService<ApplicationSubmissionRetryStore>(),
            factory.Services.GetRequiredService<ApplicationPaymentStore>(),
            btcpayInvoices ?? factory.Services.GetRequiredService<IBtcpayInvoiceClient>(),
            statistics: statistics,
            athleteSnapshots: factory.Services.GetRequiredService<IAthleteSnapshotProvider>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    RequestServices = factory.Services,
                    Request =
                    {
                        Path = "/api/application/application"
                    }
                }
            }
        };
    }

    private static ApplicantData CreateValidFullApplication()
    {
        return new ApplicantData
        {
            Name = "Applicant Ada",
            AccountEmail = "athlete@example.test",
            DateOfBirth = new DateOfBirthData { Year = 1980, Month = 1, Day = 2 },
            Biomarkers = [new BiomarkerData { Date = "2026-02-02", AlbGL = 45 }],
            ProfilePic = "data:image/png;base64,AA==",
            ProofPics = ["data:image/png;base64,AA=="],
            Division = "Open",
            Flag = "Cyberspace",
            Why = "I want to compete, learn, and improve my healthspan.",
            MediaContact = "media@example.test"
        };
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(logLevel, formatter(state, exception)));
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message);

    private sealed class TimeoutBtcpayInvoiceClient : IBtcpayInvoiceClient
    {
        public Task<BtcpayInvoiceRecoveryResult> FindInvoiceByOrderIdAsync(Config config, string orderId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<BtcpayInvoiceCreateResult> CreateInvoiceAsync(
            Config config,
            BtcpayInvoiceCreateRequest request,
            CancellationToken ct = default) =>
            Task.FromException<BtcpayInvoiceCreateResult>(new TaskCanceledException("Simulated BTCPay timeout."));

        public Task<BtcpayInvoiceLookupResult> GetInvoiceAsync(
            Config config,
            string invoiceId,
            CancellationToken ct = default) =>
            Task.FromResult(BtcpayInvoiceLookupResult.Failure("Not used."));
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "LongevityWorldCup.Tests";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
