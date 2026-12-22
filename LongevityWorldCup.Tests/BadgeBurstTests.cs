using LongevityWorldCup.Website.Business;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class BadgeBurstTests
{
    private static readonly DateTime At = new(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);

    private static EventItem Award(string id, string text, int minutes = 0) =>
        new(id, EventType.BadgeAward, text, At.AddMinutes(minutes), 8, true);

    // The public feed is newest first, so a row's later members follow its first award.
    private static readonly EventItem[] Feed =
    [
        Award("other-athlete", "slug[bela] badge[Host]"),
        Award("first", "slug[ada] badge[PhenoAge – Lowest] place[1]"),
        Award("podcast", "slug[ada] badge[Podcast]"),
        Award("solo", "slug[ada] badge[Host] solo[true]"),
        Award("second", "slug[ada] badge[Best Domain – Liver] cat[Global] place[1]"),
        Award("third", "slug[ada] badge[Age Reduction] cat[Division] val[Men's] place[2]"),
        Award("earlier", "slug[ada] badge[Host]", minutes: -5)
    ];

    [Fact]
    public void GroupLinkOpensTheRowTheTimelineShows()
    {
        var burst = BadgeBurst.Find(Feed, "first");

        Assert.NotNull(burst);
        Assert.Equal("/events?badges=first", burst.Path);
        Assert.Equal("Ada bagged 3 new badges", burst.Headline("Ada"));
        Assert.Equal(["Pheno Age – lowest", "Best domain – liver", "Age reduction"], burst.Names);
        Assert.Equal("mars", BadgeMedal.For(burst.Awards[2]).Icon);
        Assert.Equal(MedalRarity.Rare, BadgeMedal.For(burst.Awards[2]).Rarity);
        Assert.Equal(MedalShape.Hexagon, BadgeMedal.For(burst.Awards[1]).Shape);
    }

    [Theory]
    [InlineData("second")]
    [InlineData("other-athlete")]
    [InlineData("solo")]
    [InlineData("missing")]
    public void OnlyARowsFirstAwardOfSeveralNamesAGroup(string id) => Assert.Null(BadgeBurst.Find(Feed, id));
}
