using System.Globalization;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

internal sealed class XScorePosts(PublicLeaderboardSnapshot field, XFillerPostLogService history)
{
    private readonly SocialAthleteDirectory _names = field.Standings.SocialDirectory;

    private static string Age(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static (string Clock, bool Baseline)? Badge(RankedSocialEvent item)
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

    private (double Latest, double First, double Highest)? Scores(string slug, string clock)
    {
        if (field.Standing(slug, "ultimate")?.Athlete.Stats is not { } stats) return null;
        var (latest, change, improvement) = clock == "bortz"
            ? (stats.LatestBortzAge, stats.BortzAgeDiffFromBaseline, stats.BortzAgeImprovementFromWorst)
            : (stats.LatestPhenoAge, stats.PhenoAgeDiffFromBaseline, stats.PhenoAgeImprovementFromWorst);
        if (latest is null || change is null || improvement is null) return null;
        return (latest.Value, latest.Value - change.Value, latest.Value - improvement.Value);
    }

    // The two improvement boards use different starting points. Only count a
    // baseline post as covering both when the same pair of scores leads both.
    private string? SharedLead(string slug, string clock)
    {
        if (field.ImprovementEntry(slug, clock) is not { Rank: 1 } ||
            Scores(slug, clock) is not { } s || s.First != s.Highest || s.First <= s.Latest) return null;
        return $"lead[{clock} {Age(s.First)} {Age(s.Latest)}]";
    }

    internal string? RecordToken(RankedSocialEvent item)
    {
        if (Badge(item) is not { Baseline: true } badge || item.Headline.Subject is not { } slug) return null;
        var token = $"baseline[{badge.Clock}]";
        return SharedLead(slug, badge.Clock) is { } share ? $"{token}|{share}" : token;
    }

    internal bool AlreadyReported(RankedSocialEvent item) =>
        item.Headline is { Place: 1, Subject: { } slug } &&
        EventHelpers.TryExtractAgeImprovementTop10Change(item.Text, out var clock, out _, out _, out _, out _) &&
        SharedLead(slug, clock) is { } key && history.HasReported(slug, key);

    internal string? Record(RankedSocialEvent item)
    {
        if (Badge(item) is not { } badge || item.Headline.Subject is not { } slug) return null;
        var (clock, baseline) = badge;
        var name = _names.NameForX(slug);
        var label = clock == "bortz" ? "Bortz" : "Pheno";
        var former = EventHelpers.TryExtractPrev(item.Text, out var prev) && prev != slug &&
            field.Standing(prev, "ultimate") is not null ? _names.NameForX(prev) : null;

        if (!baseline)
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

        if (Scores(slug, clock) is not { } s || s.First <= s.Latest) return null;
        var back = history.HasReported(slug, $"baseline[{clock}]");
        var result = $"{name}’s {label} age went from {Age(s.First)} on the first test to {Age(s.Latest)} on the latest.";
        var lead = $"That’s the biggest drop in the field at {Age(s.First - s.Latest)} years.";
        if (former is not null)
        {
            var verb = back ? "takes the lead back from" : "passes";
            lead = $"{name} {verb} {former} with the biggest drop in {label} age.";
            result = $"First test  {Age(s.First)}\nLatest  {Age(s.Latest)}";
        }
        var caption = former is null ? $"{result}\n\n{lead}" : $"{lead}\n\n{result}";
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
        var body = $"Two moves for {_names.NameForX(slug)} in the improvement rankings.\n\n{Line(first)}\n{Line(second)}\n\nBoth drops are from the highest age to the latest.";
        return XRacePosts.WithLink(body, SocialPostLinks.AthleteUrl(slug));
    }

    internal XRacePosts.Move? Improvement(RankedSocialEvent item)
    {
        var slug = item.Headline.Subject!;
        if (!EventHelpers.TryExtractAgeImprovementTop10Change(item.Text, out var clock, out _, out var from, out _, out _) ||
            field.ImprovementEntry(slug, clock) is not { } entry || entry.Rank != item.Headline.Place ||
            entry.Improvement >= 0 || Scores(slug, clock) is not { } s) return null;
        var label = clock == "bortz" ? "Bortz" : "Pheno";
        var name = _names.NameForX(slug);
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
