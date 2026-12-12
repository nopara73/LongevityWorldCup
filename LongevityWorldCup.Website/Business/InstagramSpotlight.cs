using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

// A result card is selected from competition events. It never creates another
// event or changes which stories the other social channels can publish.
internal sealed record InstagramSpotlight(string Slug, InstagramAthleteCard Card, double? Improvement)
{
    internal static bool IsCandidate(EventType type, string text) =>
        type == EventType.TestResultAccepted ||
        (type == EventType.NewRank && EventHelpers.TryExtractTop10Rank(text, out var rank) && rank >= 4);

    internal static Dictionary<string, InstagramSpotlight> Select(
        IEnumerable<EventItem> candidates, IReadOnlyList<EventItem> history,
        PublicLeaderboardSnapshot board, DateTimeOffset now)
    {
        var results = new Dictionary<string, InstagramSpotlight>(StringComparer.Ordinal);
        var bySlug = board.Athletes.ToDictionary(a => AthleteSlug.Normalize(a.Row.Slug));
        var cutoff = now.UtcDateTime.AddDays(-7);
        foreach (var item in candidates)
        {
            if (!item.VisibleOnWebsite || item.OccurredAtUtc < cutoff || item.OccurredAtUtc > now.UtcDateTime ||
                !IsCandidate(item.Type, item.Text) || !EventHelpers.TryExtractSlug(item.Text, out var raw)) continue;
            var slug = AthleteSlug.Normalize(raw);
            if (!bySlug.TryGetValue(slug, out var athlete) ||
                InstagramAthleteCard.Individual(athlete, now.UtcDateTime.Year) is not { } card) continue;

            if (item.Type == EventType.NewRank)
            {
                if (EventHelpers.TryExtractRank(item.Text, out var place) && place == athlete.Row.Rank &&
                    !PreviouslyInTopTen(slug, item, history))
                    results[item.Id] = new(slug, card, null);
                continue;
            }

            // A podium change for this result already gets the standings card.
            if (history.Any(e => e.Type == EventType.NewRank && e.OccurredAtUtc >= cutoff &&
                    IsFor(e, slug) && EventHelpers.TryExtractRank(e.Text, out var rank) && rank is >= 1 and <= 3)) continue;
            var improvement = PersonalBest(athlete, card.Featured.Result!, item, history);
            if (improvement >= 3) results[item.Id] = new(slug, card, improvement);
        }
        return results;
    }

    private static bool IsFor(EventItem item, string slug) =>
        EventHelpers.TryExtractSlug(item.Text, out var raw) && AthleteSlug.Normalize(raw) == slug;

    private static bool PreviouslyInTopTen(string slug, EventItem item, IReadOnlyList<EventItem> history)
    {
        if (EventHelpers.TryExtractPreviousPlace(item.Text, out var prior) && prior is >= 1 and <= 10) return true;
        foreach (var e in history)
        {
            if (e.Id == item.Id || e.OccurredAtUtc > item.OccurredAtUtc) continue;
            if (e.Type == EventType.SeasonFinalResult && IsFor(e, slug) &&
                EventHelpers.TryExtractPlace(e.Text, out var finish) && finish is >= 1 and <= 10) return true;
            if (e.Type != EventType.NewRank || !EventHelpers.TryExtractTop10Rank(e.Text, out _)) continue;
            if (IsFor(e, slug) || (EventHelpers.TryExtractPrev(e.Text, out var previous) &&
                AthleteSlug.Normalize(previous) == slug)) return true;
        }
        return false;
    }

    private static double? PersonalBest(PublicAthlete athlete, PhenoStatsCalculator.RankedResult result,
        EventItem item, IReadOnlyList<EventItem> history)
    {
        // The accepted panel must be the ranked one shown on B. Backfilled tests,
        // a first result and a change of clock cannot establish an improvement.
        if (!EventHelpers.TryExtractResultDate(item.Text, out var date) || date != result.DateUtc.Date ||
            date > item.OccurredAtUtc.Date || date < item.OccurredAtUtc.Date.AddDays(-30) ||
            athlete.Source["Biomarkers"] is not JsonArray panels) return null;

        var slug = AthleteSlug.Normalize(athlete.Row.Slug);
        var batch = new HashSet<DateTime> { date };
        foreach (var e in history)
            if (e.Type == EventType.TestResultAccepted && e.OccurredAtUtc >= item.OccurredAtUtc &&
                IsFor(e, slug) && EventHelpers.TryExtractResultDate(e.Text, out var accepted))
                batch.Add(accepted);

        // Compare with the best complete panel that was already on file before
        // this upload. Multiple tests accepted together share a timestamp.
        var earlier = new JsonArray();
        foreach (var panel in panels.OfType<JsonObject>())
        {
            if (PhenoStatsCalculator.ReadTestDateUtc(panel) is not { } testDate) continue;
            if (testDate > date) return null;
            if (!batch.Contains(testDate)) earlier.Add(panel.DeepClone());
        }
        if (earlier.Count == 0) return null;
        var previous = PhenoStatsCalculator.Compute(new JsonObject
        {
            ["DateOfBirth"] = athlete.Source["DateOfBirth"]?.DeepClone(),
            ["Biomarkers"] = earlier
        }, date);
        var best = athlete.IsPro ? previous.BortzRankResult : previous.PhenoRankResult;
        return best?.AgeReduction - result.AgeReduction;
    }

    internal string Caption(string name)
    {
        var athlete = Card.Featured;
        var headline = Improvement is double gain
            ? FormattableString.Invariant($"{name} beat their personal best by {gain:0.##} years on the {athlete.Clock} clock.")
            : FormattableString.Invariant($"{name} broke into the Longevity World Cup top 10 for the first time, at #{athlete.Rank} overall.");
        return $"{headline}\n\n{SocialPostLinks.AthleteUrl(Slug)}";
    }

    internal string AltText()
    {
        var athlete = Card.Featured;
        var result = athlete.Result!;
        return FormattableString.Invariant($"{athlete.Name}, #{athlete.Rank} overall. Age at test {result.ChronologicalAge:0.00}, {athlete.Clock} age {result.BiologicalAge:0.00} on {result.DateUtc:d MMM yyyy}.");
    }
}
