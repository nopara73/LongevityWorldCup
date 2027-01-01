using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class ApplicationPaymentPolicyTests
{
    private static readonly DateTimeOffset BeforeClose = SeasonFinalizerService.ClosesAtUtc.AddDays(-8);

    [Fact]
    public void AmateurToProUpgrade_MissingClientOfferDerivesAuthoritativePrice()
    {
        var applicant = new ApplicantData
        {
            Name = "Ron Example",
            ChronoBortzDifference = "-8.2",
            Biomarkers = [CompleteBortzBiomarkers()]
        };
        var existingFields = ExistingAthleteFields(
            personalLink: "https://example.test/ron",
            biomarkers: [CompletePhenoBiomarkers()]);

        var decision = ApplicationPaymentPolicy.Evaluate(
            applicant,
            SubmissionKind.ResultUpload,
            existingFields,
            existingAthlete: ExistingAthlete(), BeforeClose);

        Assert.True(decision.Success);
        Assert.Equal("pro-upgrade", decision.PricingKind);
        Assert.True(decision.IsPro);
        Assert.True(decision.PaymentRequired);
        Assert.NotNull(decision.PaymentOffer);
        Assert.Equal("go-pro-upgrade", decision.PaymentOffer.Source);
        Assert.Equal("pro", decision.PaymentOffer.OfferType);
        Assert.Equal("USD", decision.PaymentOffer.Currency);
        Assert.Equal(80m, decision.PaymentOffer.AmountUsd);
    }

    [Fact]
    public void AmateurToProUpgrade_TamperedAmountIsReplacedByEligibleDiscounts()
    {
        var applicant = new ApplicantData
        {
            Name = "Discount Athlete",
            ChronoBortzDifference = "-4.2",
            Biomarkers = [CompleteBortzBiomarkers()],
            PaymentOffer = new PaymentOfferData
            {
                Source = "go-pro-upgrade",
                OfferType = "pro",
                Currency = "USD",
                AmountUsd = 1m,
                PerfectGuessDiscount = true
            }
        };
        var existingFields = ExistingAthleteFields(
            personalLink: "https://example.test/discount-athlete",
            biomarkers: [CompletePhenoBiomarkers()]);
        var badges = new JsonArray
        {
            new JsonObject
            {
                ["BadgeLabel"] = "Perfect application",
                ["LeagueCategory"] = "Global",
                ["Place"] = null
            }
        };

        var decision = ApplicationPaymentPolicy.Evaluate(
            applicant,
            SubmissionKind.ResultUpload,
            existingFields,
            existingAthlete: ExistingAthlete(badges), BeforeClose);

        Assert.True(decision.Success);
        Assert.Equal(60m, decision.PaymentOffer!.AmountUsd);
        Assert.True(decision.PaymentOffer.PerfectGuessDiscount);
    }

    [Theory]
    [InlineData(true, true, 0)]
    [InlineData(false, true, 90)]
    [InlineData(true, false, 100)]
    public void OnlyCreditedStoriesGrantAFreeUpgrade(bool credited, bool upgrade, int expectedUsd)
    {
        var athlete = ExistingAthlete([new JsonObject { ["BadgeLabel"] = "Podcast" }]);
        if (credited) athlete["ProUpgradeStoryId"] = "guest-interview";
        var fields = ExistingAthleteFields(personalLink: null, biomarkers: [CompletePhenoBiomarkers()]);
        var decision = ApplicationPaymentPolicy.Evaluate(
            new ApplicantData { Name = "Guest", ChronoBortzDifference = "-3", Biomarkers = [CompleteBortzBiomarkers()] },
            upgrade ? SubmissionKind.ResultUpload : SubmissionKind.Application, fields, athlete, BeforeClose);

        Assert.True(decision.Success);
        Assert.Equal((decimal)expectedUsd, decision.PaymentOffer!.AmountUsd);
        Assert.Equal(expectedUsd != 0, decision.PaymentRequired);
    }

    [Fact]
    public void NewProEntry_ServerCalculatesReusableAndPerfectGuessDiscounts()
    {
        var applicant = new ApplicantData
        {
            Name = "New Pro",
            ChronoBortzDifference = "-2.5",
            Discount = DiscountCodes.MightyKlaus,
            Biomarkers = [CompleteBortzBiomarkers()],
            PaymentOffer = new PaymentOfferData
            {
                Source = "join-game",
                OfferType = "pro",
                Currency = "USD",
                AmountUsd = 0.01m,
                PerfectGuessDiscount = true
            }
        };

        var decision = ApplicationPaymentPolicy.Evaluate(
            applicant,
            SubmissionKind.Application,
            new Dictionary<string, string?>(),
            existingAthlete: null, BeforeClose);

        Assert.Equal("pro-entry", decision.PricingKind);
        Assert.True(decision.IsPro);
        Assert.Equal(20m, decision.PaymentOffer!.AmountUsd);
        Assert.Equal(DiscountCodes.MightyKlaus, decision.PaymentOffer.DiscountCode);
        Assert.Equal(DiscountCodes.MightyKlausPercent, decision.PaymentOffer.DiscountPercent);
    }

    [Fact]
    public void NewAmateurEntry_TamperedAmountIsReplacedWithTenDollars()
    {
        var applicant = new ApplicantData
        {
            Name = "New Amateur",
            ChronoPhenoDifference = "-1.5",
            Biomarkers = [CompletePhenoBiomarkers()],
            PaymentOffer = new PaymentOfferData
            {
                Source = "join-game",
                OfferType = "amateur",
                Currency = "USD",
                AmountUsd = 0m
            }
        };

        var decision = ApplicationPaymentPolicy.Evaluate(
            applicant,
            SubmissionKind.Application,
            new Dictionary<string, string?>(),
            existingAthlete: null, BeforeClose);

        Assert.Equal("amateur-entry", decision.PricingKind);
        Assert.False(decision.IsPro);
        Assert.True(decision.PaymentRequired);
        Assert.Equal(10m, decision.PaymentOffer!.AmountUsd);
    }

    [Fact]
    public void ExistingProResult_IgnoresStaleUpgradeOfferAndRemainsFree()
    {
        var applicant = new ApplicantData
        {
            Name = "Existing Pro",
            ChronoBortzDifference = "-3.2",
            Biomarkers = [CompleteBortzBiomarkers()],
            PaymentOffer = new PaymentOfferData
            {
                Source = "go-pro-upgrade",
                OfferType = "pro",
                Currency = "USD",
                AmountUsd = 80m
            }
        };
        var existingFields = ExistingAthleteFields(
            personalLink: null,
            biomarkers: [CompleteBortzBiomarkers()]);

        var decision = ApplicationPaymentPolicy.Evaluate(
            applicant,
            SubmissionKind.ResultUpload,
            existingFields,
            existingAthlete: ExistingAthlete(lowestBortzAge: 35.4), BeforeClose);

        Assert.True(decision.Success);
        Assert.Equal("pro-result-update", decision.PricingKind);
        Assert.True(decision.IsPro);
        Assert.False(decision.PaymentRequired);
        Assert.Null(decision.PaymentOffer);
    }

    [Fact]
    public void ResultForUnknownAthlete_IsRejectedInsteadOfBecomingAFreeApplication()
    {
        var decision = ApplicationPaymentPolicy.Evaluate(
            new ApplicantData
            {
                Name = "Unknown Athlete",
                ChronoPhenoDifference = "-1.0",
                Biomarkers = [CompletePhenoBiomarkers()]
            },
            SubmissionKind.ResultUpload,
            new Dictionary<string, string?>(),
            existingAthlete: null, BeforeClose);

        Assert.False(decision.Success);
        Assert.Equal("existing_athlete_not_found", decision.ErrorCode);
        Assert.Null(decision.PaymentOffer);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public void ExistingAthleteUpdates_DeriveProTrackFromStoredResults(
        bool isResultSubmissionOnly, bool hasStoredBortzPanel, bool hasSnapshotBortzResult)
    {
        var applicant = new ApplicantData
        {
            Name = "Existing Athlete",
            ChronoPhenoDifference = isResultSubmissionOnly ? "-1.0" : null,
            Biomarkers = isResultSubmissionOnly ? [CompletePhenoBiomarkers()] : null,
            PaymentOffer = new PaymentOfferData { OfferType = "pro", AmountUsd = 100m }
        };
        var fields = ExistingAthleteFields(null,
            [hasStoredBortzPanel ? CompleteBortzBiomarkers() : CompletePhenoBiomarkers()]);

        var decision = ApplicationPaymentPolicy.Evaluate(applicant,
            isResultSubmissionOnly ? SubmissionKind.ResultUpload : SubmissionKind.EditRequest,
            fields, ExistingAthlete(lowestBortzAge: hasSnapshotBortzResult ? 35.4 : null), BeforeClose);

        Assert.True(decision.Success);
        Assert.Equal(hasStoredBortzPanel || hasSnapshotBortzResult, decision.IsPro);
        Assert.False(decision.PaymentRequired);
        Assert.Null(decision.PaymentOffer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProEntryWithFreePass_RemainsProWithoutPayment(bool isUpgrade)
    {
        var applicant = new ApplicantData
        {
            Name = "Invited Pro",
            FreePass = "invitation-token",
            ChronoBortzDifference = "-1.0",
            Biomarkers = [CompleteBortzBiomarkers()]
        };
        var fields = isUpgrade ? ExistingAthleteFields(null, [CompletePhenoBiomarkers()]) : new Dictionary<string, string?>();

        var decision = ApplicationPaymentPolicy.Evaluate(applicant,
            isUpgrade ? SubmissionKind.ResultUpload : SubmissionKind.Application, fields, null, BeforeClose);

        Assert.True(decision.Success);
        Assert.True(decision.IsPro);
        Assert.False(decision.PaymentRequired);
        Assert.Equal(isUpgrade ? "pro-upgrade" : "pro-entry", decision.PricingKind);
    }

    [Fact]
    public void ExplicitFreePass_RemainsTheOnlyEntryBypassOutsideEarnedDiscounts()
    {
        var decision = ApplicationPaymentPolicy.Evaluate(
            new ApplicantData
            {
                Name = "Invited Amateur",
                FreePass = "invitation-token",
                ChronoPhenoDifference = "-1.0",
                Biomarkers = [CompletePhenoBiomarkers()]
            },
            SubmissionKind.Application,
            new Dictionary<string, string?>(),
            existingAthlete: null, BeforeClose);

        Assert.True(decision.Success);
        Assert.False(decision.PaymentRequired);
        Assert.Equal(0m, decision.PaymentOffer!.AmountUsd);
    }

    [Fact]
    public void SameDraw_ApprovedPartialReportsEstablishProStatusOnlyWhenCompleteAndConsistent()
    {
        var first = CompleteBortzBiomarkers();
        first.NeutrophilPc = null;
        var second = new BiomarkerData { Date = first.Date, NeutrophilPc = 57 };
        var application = new ApplicantData { Name = "Returning athlete", ChronoBortzDifference = "-2", Biomarkers = [CompleteBortzBiomarkers()] };
        ApplicationPaymentDecision Decision() => ApplicationPaymentPolicy.Evaluate(application, SubmissionKind.ResultUpload,
            ExistingAthleteFields(null, [first, second]), null, BeforeClose);
        Assert.False(Decision().PaymentRequired);
        second.NeutrophilPc = 57.01;
        Assert.True(Decision().PaymentRequired);
        second.NeutrophilPc = 57;
        second.Date = "2026-08-02";
        Assert.True(Decision().PaymentRequired);
    }

    [Fact]
    public void PartialBortzPanel_PreservesAmateurStatusAndOnlyACompletePanelRequiresAnUpgrade()
    {
        var panel = CompleteBortzBiomarkers();
        panel.VitaminDNmolL = null;
        var applicant = new ApplicantData
        {
            Name = "Existing Amateur",
            ChronoPhenoDifference = "-1.0",
            Biomarkers = [panel],
            PaymentOffer = new PaymentOfferData { Source = "go-pro-upgrade", OfferType = "pro", Currency = "USD", AmountUsd = 80m }
        };
        var fields = ExistingAthleteFields(null, [CompletePhenoBiomarkers(), panel]);
        Assert.False(ApplicationPaymentPolicy.HasCompleteBortzPanelWithoutResult(applicant));
        var decision = ApplicationPaymentPolicy.Evaluate(applicant, SubmissionKind.ResultUpload, fields, null, BeforeClose);
        Assert.True(decision.Success);
        Assert.False(decision.IsPro);
        Assert.Null(decision.PaymentOffer);

        panel.VitaminDNmolL = 100;
        Assert.True(ApplicationPaymentPolicy.HasCompleteBortzPanelWithoutResult(applicant));
        applicant.ChronoBortzDifference = "-2.0";
        Assert.True(ApplicationPaymentPolicy.Evaluate(applicant, SubmissionKind.ResultUpload, fields, null, BeforeClose).PaymentRequired);
    }

    [Theory]
    [InlineData("Age reduction", "Global", 3, 40)]
    [InlineData("Age reduction", "Amateur", 2, 100)]
    [InlineData("Chronological age – youngest", "Global", 3, 10)]
    [InlineData("Crowd – most guessed", "Global", 2, 90)]
    [InlineData("First applicants", "Global", 8, 70)]
    [InlineData("S25", "Global", 11, 60)]
    [InlineData("S25", "Global", 20, 60)]
    [InlineData("S25", "Global", 21, 0)]
    [InlineData("S26", "Global", 10, 70)]
    [InlineData("S26", "Global", 11, 0)]
    [InlineData("S26", "Global", 15, 0)]
    [InlineData("S27", "Global", 20, 0)]
    [InlineData("Perfect application", "Global", null, 10)]
    public void ServerBadgeWeights_MatchPublishedFrontendPricing(
        string label,
        string category,
        int? place,
        int expectedPercent)
    {
        var badge = new JsonObject
        {
            ["BadgeLabel"] = label,
            ["LeagueCategory"] = category,
            ["Place"] = place
        };

        Assert.Equal(expectedPercent, ApplicationPaymentPolicy.WeightForBadge(badge));
    }

    [Theory]
    [InlineData(1.0, 100)]
    [InlineData(1.5, 0)]
    [InlineData(4.5, 0)]
    [InlineData(double.MaxValue, 0)]
    public void BadgeDiscountRequiresAWholePlace(double place, int expectedPercent)
    {
        var badge = new JsonObject { ["BadgeLabel"] = "S26", ["Place"] = place };

        Assert.Equal(expectedPercent, ApplicationPaymentPolicy.WeightForBadge(badge));
    }

    [Fact]
    public void OffSeasonPanelIsFreeToUpdateAndDoesNotWaiveTheSeasonalUpgrade()
    {
        var outside = CompleteBortzBiomarkers();
        outside.Date = "2027-01-01";
        var fields = ExistingAthleteFields(null, [outside]);
        var data = new ApplicantData { ChronoBortzDifference = "-2", Biomarkers = [outside] };
        Assert.Null(ApplicationPaymentPolicy.Evaluate(data, SubmissionKind.ResultUpload, fields, null, BeforeClose).PaymentOffer);
        data.Biomarkers.Add(CompleteBortzBiomarkers());
        Assert.Equal(90m, ApplicationPaymentPolicy.Evaluate(data, SubmissionKind.ResultUpload, fields, null, BeforeClose).PaymentOffer!.AmountUsd);
        var close = SeasonFinalizerService.ClosesAtUtc;
        Assert.Null(ApplicationPaymentPolicy.Evaluate(data, SubmissionKind.ResultUpload, fields, null, close).PaymentOffer);
        Assert.Equal(10m, ApplicationPaymentPolicy.Evaluate(data, SubmissionKind.Application, fields, null, close).PaymentOffer!.AmountUsd);
    }

    private static Dictionary<string, string?> ExistingAthleteFields(
        string? personalLink,
        IReadOnlyList<BiomarkerData> biomarkers)
    {
        return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = "Existing Athlete",
            ["PersonalLink"] = personalLink,
            ["Biomarkers"] = JsonSerializer.Serialize(biomarkers)
        };
    }

    private static JsonObject ExistingAthlete(JsonArray? badges = null, double? lowestBortzAge = null) => new()
    {
        ["Badges"] = badges ?? [],
        ["LowestBortzAge"] = lowestBortzAge
    };

    private static BiomarkerData CompletePhenoBiomarkers()
    {
        return new BiomarkerData
        {
            Date = "2026-08-01",
            AlbGL = 45,
            CreatUmolL = 80,
            GluMmolL = 5,
            CrpMgL = 0.5,
            Wbc1000cellsuL = 5,
            LymPc = 35,
            McvFL = 90,
            RdwPc = 12,
            AlpUL = 70
        };
    }

    internal static BiomarkerData CompleteBortzBiomarkers()
    {
        var row = CompletePhenoBiomarkers();
        row.UreaMmolL = 5;
        row.CholesterolMmolL = 4;
        row.CystatinCMgL = 0.8;
        row.Hba1cMmolMol = 35;
        row.GgtUL = 20;
        row.Rbc10e12L = 4.8;
        row.MonocytePc = 8;
        row.NeutrophilPc = 55;
        row.AltUL = 20;
        row.ShbgNmolL = 40;
        row.VitaminDNmolL = 100;
        row.MchPg = 30;
        row.ApoA1GL = 1.5;
        return row;
    }
}
