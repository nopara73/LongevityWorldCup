using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LongevityWorldCup.Website.Business.BadgeDataService;

namespace LongevityWorldCup.Tests;

public sealed class BadgeAwardEventDiffTests
{
    private static readonly DateTime SnapshotTimeUtc = new(2026, 8, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("old-scoring", "corrected-scoring", false)]
    [InlineData(null, "corrected-scoring", false)]
    [InlineData("same-scoring", "same-scoring", true)]
    public void ScoringCorrectionsRebaselineOnlyTheAffectedBadge(string? previousRule, string currentRule, bool announceWinner)
    {
        var oldWinner = Award("attila", 1, "Pheno Age best improvement") with { DefinitionHash = previousRule };
        var restoredWinner = Award("gabor", 1, "Pheno Age best improvement") with { DefinitionHash = currentRule };
        var events = Changes(
            [oldWinner, Award("alice", label: "Podcast")],
            [restoredWinner, Award("alice", label: "Podcast"), Award("bob", label: "Podcast")]);

        Assert.Equal(announceWinner, events.Any(e => e.AthleteSlug == "gabor"));
        Assert.Contains(events, e => e.AthleteSlug == "bob");
    }

    [Fact]
    public void InitialCurrentSnapshotDoesNotAnnounceExistingAwards()
    {
        var events = Changes(
            [],
            [Award("alice"), Award("bob", place: 1)]);

        Assert.Empty(events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void UnchangedOwnershipIgnoresRowOrderDuplicatesAndAthleteSlugCasing(int? place)
    {
        var events = Changes(
            [Award("alice", place), Award("bob", place)],
            [Award("BOB", place), Award("alice", place), Award("alice", place)]);

        Assert.Empty(events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void NewlyAwardedBadgeAnnouncesEachRecipientOnce(int? place)
    {
        var existingAward = Award("carol", label: "Podcast");
        var events = Changes(
            [existingAward],
            [existingAward, Award("bob", place), Award("alice", place), Award("bob", place)]);

        Assert.Collection(events,
            item => AssertAwardEvent(item, "alice", place),
            item => AssertAwardEvent(item, "bob", place));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void LosingAllOwnersDoesNotInventAWinner(int? place)
    {
        var events = Changes(
            [Award("alice", place), Award("bob", place)],
            []);

        Assert.Empty(events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void SharedAwardRemainingSharedDoesNotReannounceExistingOwners(int? place)
    {
        var events = Changes(
            [Award("alice", place), Award("bob", place), Award("carol", place)],
            [Award("alice", place), Award("bob", place)]);

        Assert.Empty(events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void JoiningSharedOwnershipDoesNotClaimToReplaceExistingOwners(int? place)
    {
        var events = Changes(
            [Award("alice", place)],
            [Award("alice", place), Award("carol", place), Award("bob", place)]);

        Assert.Collection(events,
            item => AssertAwardEvent(item, "bob", place),
            item => AssertAwardEvent(item, "carol", place));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void SharedAwardBecomingSoloNamesTheDepartingOwners(int? place)
    {
        var events = Changes(
            [Award("carol", place), Award("alice", place), Award("bob", place)],
            [Award("alice", place)]);

        AssertAwardEvent(Assert.Single(events), "alice", place, solo: true, previousOwners: ["bob", "carol"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void NewOwnerTakingOverAnEntireGroupNamesAllPreviousOwners(int? place)
    {
        var events = Changes(
            [Award("carol", place), Award("bob", place)],
            [Award("alice", place)]);

        AssertAwardEvent(Assert.Single(events), "alice", place, previousOwners: ["bob", "carol"]);
    }

    [Fact]
    public void UnrankedAwardTakeoverNamesTheSinglePreviousOwner()
    {
        var events = Changes(
            [Award("bob")],
            [Award("alice")]);

        AssertAwardEvent(Assert.Single(events), "alice", previousOwner: "bob");
    }

    [Fact]
    public void RankedPromotionsDoNotAnnounceDemotionsOrDescribeAPromotedAthleteAsReplaced()
    {
        var events = Changes(
            [Award("alice", 1), Award("bob", 2), Award("carol", 3)],
            [Award("bob", 1), Award("carol", 2), Award("alice", 3)]);

        Assert.Collection(events.OrderBy(item => item.Place),
            item => AssertAwardEvent(item, "bob", 1, previousOwner: "alice"),
            item => AssertAwardEvent(item, "carol", 2));
    }

    [Theory]
    [InlineData("Pheno Age best improvement", "Global", null)]
    [InlineData("Age reduction", "Generation", "Gen X")]
    [InlineData("Age reduction", "Generation", "Millennials")]
    [InlineData("Age reduction", "Exclusive", "Team A | Team B")]
    public void AwardsInOtherBadgesOrLeaguesDoNotSuppressANewPlacement(
        string label, string category, string? value)
    {
        var existingAward = Award("alice", 1, category: "Generation", value: "Gen Z");
        var events = Changes(
            [existingAward, Award("bob", 1, label, category, value)],
            [existingAward, Award("alice", 1, label, category, value)]);

        AssertAwardEvent(Assert.Single(events), "alice", 1, previousOwner: "bob",
            label: label, category: category, value: value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void AwardResultDateTakesPriorityOverSnapshotRecalculationTime(int? place)
    {
        var resultDate = SnapshotTimeUtc.AddDays(-7);
        var events = Changes(
            [Award("bob", place)],
            [Award("alice", place, occurredAtUtc: resultDate)]);

        AssertAwardEvent(Assert.Single(events), "alice", place, previousOwner: "bob", occurredAtUtc: resultDate);
    }

    [Theory]
    [InlineData(true, "slug[alice] badge[Age reduction] cat[Global] val[] place[1] solo[1] prevs[bob,carol]")]
    [InlineData(false, "slug[alice] badge[Age reduction] cat[Global] val[] place[1] prevs[bob,carol]")]
    public void GroupTransitionsPersistAndReloadWithoutDuplicatingReplay(bool wasSharedOwner, string expectedText)
    {
        using var factory = new TestWebApplicationFactory();
        var service = factory.Services.GetRequiredService<EventDataService>();
        var db = factory.Services.GetRequiredService<DatabaseManager>();
        var before = new List<AwardRow> { Award("carol", 1), Award("bob", 1) };
        if (wasSharedOwner)
            before.Add(Award("alice", 1));

        var changes = Changes(
            before,
            [Award("alice", 1)]);
        var payload = changes.Select(item => (
            item.AthleteSlug, item.OccurredAtUtc, item.BadgeLabel, item.LeagueCategory, item.LeagueValue,
            item.Place, item.BecameSoloOwner, item.ReplacedSlug, item.ReplacedSlugs)).ToArray();

        service.CreateBadgeAwardEvents(payload);
        service.CreateBadgeAwardEvents(payload);

        var savedCount = db.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Events WHERE Type=@type AND Text=@text;";
            command.Parameters.AddWithValue("@type", (int)EventType.BadgeAward);
            command.Parameters.AddWithValue("@text", expectedText);
            return Convert.ToInt32(command.ExecuteScalar());
        });
        Assert.Equal(1, savedCount);
        var published = Assert.Single(service.GetEvents(), item => item.Text == expectedText);
        Assert.Equal(EventType.BadgeAward, published.Type);
        Assert.Equal(SnapshotTimeUtc, published.OccurredAtUtc);
        Assert.True(published.VisibleOnWebsite);
    }

    [Fact]
    public void AmateurAgeReductionReplacementKeepsPreviousHolderForNormalHandoff()
    {
        var events = Changes(
            [Amateur("wen_z", 1), Amateur("philipp_schmeing", 2)],
            [Amateur("philipp_schmeing", 1)]);
        var item = Assert.Single(events);

        Assert.Equal("philipp_schmeing", item.AthleteSlug);
        Assert.Equal("wen_z", item.ReplacedSlug);
    }

    [Fact]
    public void AmateurAgeReductionGraduationDoesNotFrameCurrentProAsReplaced()
    {
        var events = Changes(
            [Amateur("wen_z", 1), Amateur("philipp_schmeing", 2)],
            [Amateur("philipp_schmeing", 1)], "wen_z");
        var item = Assert.Single(events);

        Assert.Equal("philipp_schmeing", item.AthleteSlug);
        Assert.Null(item.ReplacedSlug);
        Assert.Null(item.ReplacedSlugs);
    }

    private static List<BadgeEventItem> Changes(
        IReadOnlyList<AwardRow> before, IReadOnlyList<AwardRow> after, params string[] currentProSlugs) =>
        AwardSnapshot.Compare(new(before), new(after), SnapshotTimeUtc,
            new HashSet<string>(currentProSlugs, StringComparer.OrdinalIgnoreCase)).Events;

    private static AwardRow Amateur(string slug, int place) =>
        Award(slug, place, category: "Amateur", value: "Amateur");

    private static AwardRow Award(
        string slug,
        int? place = null,
        string label = "Age reduction",
        string category = "Global",
        string? value = null,
        DateTime? occurredAtUtc = null) =>
        new()
        {
            AthleteSlug = slug,
            BadgeLabel = label,
            LeagueCategory = category,
            LeagueValue = value,
            Place = place,
            OccurredAtUtc = occurredAtUtc
        };

    private static void AssertAwardEvent(
        BadgeEventItem item,
        string slug,
        int? place = null,
        bool solo = false,
        string? previousOwner = null,
        string[]? previousOwners = null,
        string label = "Age reduction",
        string category = "Global",
        string? value = null,
        DateTime? occurredAtUtc = null)
    {
        Assert.Equal(slug, item.AthleteSlug);
        Assert.Equal(label, item.BadgeLabel);
        Assert.Equal(category, item.LeagueCategory);
        Assert.Equal(value, item.LeagueValue);
        Assert.Equal(place, item.Place);
        Assert.Equal(solo, item.BecameSoloOwner);
        Assert.Equal(previousOwner, item.ReplacedSlug);
        Assert.Equal(previousOwners, item.ReplacedSlugs);
        Assert.Equal(occurredAtUtc ?? SnapshotTimeUtc, item.OccurredAtUtc);
    }
}
