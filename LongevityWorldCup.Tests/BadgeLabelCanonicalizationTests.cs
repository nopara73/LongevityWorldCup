using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Xunit;
using static LongevityWorldCup.Website.Business.BadgeDataService;

namespace LongevityWorldCup.Tests;

public sealed class BadgeLabelCanonicalizationTests
{
    [Theory]
    [InlineData("Most Submissions", "Most submissions")]
    [InlineData("PhenoAge – Lowest", "Pheno Age – lowest")]
    [InlineData("Bortz Age - Lowest", "Bortz Age – lowest")]
    [InlineData("Best Domain – Vitamin D", "Best domain – vitamin D")]
    [InlineData("Crowd - Most Guessed", "Crowd – most guessed")]
    [InlineData("Perfect Application", "Perfect application")]
    public void StoredBadgeLabelsCanonicalizeToCurrentDisplayLabels(string storedLabel, string expected)
    {
        Assert.Equal(expected, Award(storedLabel, "alice", 1).BadgeLabel);
    }

    [Theory]
    [InlineData("Chronological Age - Oldest", "Chronological age – oldest")]
    [InlineData("Pheno Age - lowest", "Pheno Age – lowest")]
    [InlineData("Bortz Age – Lowest", "Bortz Age – lowest")]
    [InlineData("Crowd Age - lowest", "Crowd Age – lowest")]
    [InlineData("Best Domain – Vitamin D", "Best domain – vitamin D")]
    public void EventBadgeLabelsNormalizeToDisplayLabels(string storedLabel, string expected)
    {
        Assert.Equal(expected, EventHelpers.NormalizeBadgeLabel(storedLabel));
    }

    [Theory]
    [InlineData("Best Domain – Vitamin D", "vitamin D")]
    [InlineData("Best domain - immune", "immune")]
    public void BadgeDomainExtractionUsesDisplayCanonicalization(string label, string expected)
    {
        Assert.Equal(expected, EventHelpers.ExtractDomainFromLabel(label));
    }

    [Theory]
    [InlineData("vitamin_d", "Best domain – vitamin D")]
    [InlineData("vitamin D", "Best domain – vitamin D")]
    [InlineData("Vitamin-D", "Best domain – vitamin D")]
    [InlineData("immune", "Best domain – immune")]
    public void BestDomainWinnerLookupRecognizesCanonicalDomainKeys(string domainKey, string expected)
    {
        Assert.Equal(expected, AthleteDataService.BestDomainBadgeLabelForDomainKey(domainKey));
    }

    [Fact]
    public void ComputedAwardRowsAreCanonicalizedBeforePersistence()
    {
        var rows = new[] { Award("Age Reduction", "alice", 1), Award("≥2 Submissions", "bob", null) };

        Assert.Equal(["Age reduction", "≥2 submissions"], rows.Select(row => row.BadgeLabel));
    }

    [Fact]
    public void BadgeAwardEventDiffIgnoresLegacyStoredLabelCasing()
    {
        var before = new AwardSnapshot([Award("Age Reduction", "alice", 1), Award("≥2 Submissions", "bob", null)]);
        var after = new AwardSnapshot([Award("Age reduction", "alice", 1), Award("≥2 submissions", "bob", null)]);

        var changes = AwardSnapshot.Compare(before, after, DateTime.UtcNow, new HashSet<string>());

        Assert.Empty(changes.Events);
        Assert.Empty(changes.ChangedRules);
    }

    [Fact]
    public void EmptyPreviousAwardSnapshotDoesNotCreateBaselineBadgeEvents()
    {
        var after = new AwardSnapshot([Award("Age reduction", "alice", 1)]);

        Assert.Empty(AwardSnapshot.Compare(new([]), after, DateTime.UtcNow, new HashSet<string>()).Events);
    }

    private static AwardRow Award(string label, string slug, int? place) => new()
    {
        BadgeLabel = label,
        LeagueCategory = "Global",
        AthleteSlug = slug,
        Place = place
    };
}
