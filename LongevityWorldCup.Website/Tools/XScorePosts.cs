using System.Globalization;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

internal sealed class XScorePosts(PublicLeaderboardSnapshot field, FillerPostLogStore history)
{
    private readonly Func<string, string> _name = history.Names(field.Standings.SocialDirectory);
    private readonly SocialAthleteDirectory _names = field.Standings.SocialDirectory;

    private static string Age(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static (string Clock, bool Improvement)? Badge(RankedSocialEvent item)
    {
        if (item.Type != EventType.BadgeAward || !EventHelpers.TryExtractBadgeLabel(item.Text, out var label))
            return null;
        return EventHelpers.NormalizeBadgeLabel(label).ToLowerInvariant() switch
        {
            "pheno age best improvement" => ("pheno", true),
            "bortz age best improvement" => ("bortz", true),
            "pheno age – lowest" => ("pheno", false),
            "bortz age – lowest" => ("bortz", false),
            _ => null
        };
    }

    internal static bool IsRecord(RankedSocialEvent item) => Badge(item) is not null;

    private (double Latest, double Highest)? Scores(string slug, string clock)
    {
        if (field.Standing(slug, "ultimate")?.Athlete.Stats is not { } stats) return null;
        var latest = clock == "bortz" ? stats.LatestBortzAge : stats.LatestPhenoAge;
        if (latest is null || AgeImprovementRanking.Metric(stats, clock) is not { } improvement) return null;
        return (latest.Value, latest.Value - improvement);
    }

    // Redemption Arc and the #1 leaderboard event describe the same score.
    // Keep the published token format so a recalculation can't replay a result.
    internal string? RecordToken(RankedSocialEvent item)
    {
        if (item.Headline.Subject is not { } slug) return null;
        string clock;
        if (Badge(item) is { Improvement: true } badge) clock = badge.Clock;
        else if (item.Type != EventType.AgeImprovementTop10Change || item.Headline.Place != 1 ||
            !EventHelpers.TryExtractAgeImprovementTop10Change(item.Text, out clock, out _, out _, out _, out _)) return null;

        if (field.ImprovementEntry(slug, clock) is not { Rank: 1, Improvement: < 0 } ||
            Scores(slug, clock) is not { } s) return null;
        return $"lead[{clock} {Age(s.Highest)} {Age(s.Latest)}]";
    }

    internal bool AlreadyReported(RankedSocialEvent item) =>
        RecordToken(item) is { } key && history.HasReported(item.Headline.Subject, key);

    internal string? Record(RankedSocialEvent item)
    {
        if (Badge(item) is not { } badge || item.Headline.Subject is not { } slug) return null;
        var (clock, improvement) = badge;
        var name = _name(slug);
        var label = clock == "bortz" ? "Bortz" : "Pheno";
        var former = EventHelpers.TryExtractPrev(item.Text, out var prev) && prev != slug &&
            field.Standing(prev, "ultimate") is not null ? _name(prev) : null;

        if (!improvement)
        {
            var low = clock == "bortz" ? _names.LowestBortzAge(slug) : _names.LowestPhenoAge(slug);
            if (low is null) return null;
            var body = $"{name} has the lowest {label} age in the field at {Age(low.Value)}.";
            if (former is not null)
            {
                var previous = clock == "bortz" ? _names.LowestBortzAge(prev) : _names.LowestPhenoAge(prev);
                if (previous > low)
                    body = $"{name} now has the lowest {label} age in the field at {Age(low.Value)}.\n\n{former} led with {Age(previous.Value)}.";
            }
            return XRacePosts.WithLink(body, SocialPostLinks.AthleteUrl(slug, clock));
        }

        if (field.ImprovementEntry(slug, clock) is not { Rank: 1, Improvement: < 0 } entry ||
            Scores(slug, clock) is not { } s) return null;
        var caption = $"{name} now leads {label} Improvement with a {Age(-entry.Improvement)}-year drop.\n\nHighest {label} age  {Age(s.Highest)}\nLatest  {Age(s.Latest)}";
        return XRacePosts.WithLink(caption, SocialPostLinks.AthleteUrl(slug, $"{clock}-baseline-improvement"));
    }

    internal string? BothClocks(RankedSocialEvent item, RankedSocialEvent other)
    {
        if (item.Headline.Subject is not { } slug || other.Headline.Subject != slug ||
            item.OccurredAtUtc.Date != other.OccurredAtUtc.Date || AlreadyReported(other) ||
            Improvement(item) is not { Solo: true } first || Improvement(other) is not { Solo: true } second ||
            first.Clock == second.Clock) return null;

        string Line(XRacePosts.Move move)
        {
            var label = move.Clock == "bortz" ? "Bortz" : "Pheno";
            var rank = move.Event.Headline.Place;
            var change = EventHelpers.TryExtractPreviousPlace(move.Event.Text, out var from) && from > rank
                ? $"#{from} → #{rank}" : $"#{rank}";
            var drop = -field.ImprovementEntry(slug, move.Clock)!.Improvement;
            return $"{label}  {change}, down {Age(drop)} years";
        }
        var body = $"Two moves for {_name(slug)} in the improvement rankings.\n\n{Line(first)}\n{Line(second)}\n\nBoth drops are from the highest age to the latest.";
        return XRacePosts.WithLink(body, SocialPostLinks.AthleteUrl(slug));
    }

    internal XRacePosts.Move? Improvement(RankedSocialEvent item)
    {
        var slug = item.Headline.Subject!;
        if (!EventHelpers.TryExtractAgeImprovementTop10Change(item.Text, out var clock, out _, out var from, out _, out _) ||
            field.ImprovementEntry(slug, clock) is not { } entry || entry.Rank != item.Headline.Place ||
            entry.Improvement >= 0 || Scores(slug, clock) is not { } s) return null;
        var label = clock == "bortz" ? "Bortz" : "Pheno";
        var name = _name(slug);
        var position = from > entry.Rank ? $"#{from} to #{entry.Rank}" : $"#{entry.Rank}";
        var solo = entry.Rank <= 3 || from - entry.Rank >= 5 || entry.Improvement <= -10;
        var scores = $"{Age(s.Highest)} → {Age(s.Latest)}";
        if (!solo) return new(item, clock, false, $"{position}  {name}  {scores}");

        var body = from > entry.Rank
            ? $"A drop of {Age(s.Highest - s.Latest)} years puts {name} at #{entry.Rank} in {label} Improvement, up from #{from}.\n\nHighest {label} age  {Age(s.Highest)}\nLatest  {Age(s.Latest)}"
            : $"{name}’s {label} age went from a high of {Age(s.Highest)} to {Age(s.Latest)}.\n\n#{entry.Rank} in {label} Improvement.";
        var url = SocialPostLinks.AthleteUrl(slug, clock == "bortz" ? "bortz-improvement" : "improvement");
        return XRacePosts.WithLink(body, url) is { } text ? new(item, clock, true, text) : null;
    }
}
