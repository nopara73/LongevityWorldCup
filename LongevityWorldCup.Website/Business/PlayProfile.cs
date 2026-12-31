using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal static class PlayProfile
{
    // PLAY has just one profile. Use the same published field as the full board
    // for its standings and supply only the anonymous samples used by its charts.
    internal static object Comparison(PublicLeaderboardSnapshot board, PublicAthlete athlete,
        IReadOnlyDictionary<string, AthleteDataService.AthleteStories> stories)
    {
        var row = athlete.Row;
        var field = board.Athletes;
        var profile = board.ProfileRanksFor(row.Slug);
        var ranks = new Dictionary<string, int>
        {
            ["ultimate"] = row.Rank,
            ["division"] = profile.Division,
            ["generation"] = profile.Generation,
            ["combination"] = profile.Combination,
            ["exclusive"] = profile.Exclusive
        };
        if (profile.Flag is { } flag) ranks["flag"] = flag.Rank;
        foreach (var view in PublicLeaderboardSnapshot.Views)
            if (board.Standing(row.Slug, view) is { } standing)
                ranks[view == "improvement" ? "pheno-improvement" : view] = standing.Rank;
        if (!athlete.IsPro)
            ranks["amateur"] = 1 + board.Order("pheno").TakeWhile(a => a != athlete).Count(a => !a.IsPro);
        if (profile.PhenoPace is { } pheno) ranks["pheno-pace"] = pheno;
        if (profile.BortzPace is { } bortz) ranks["bortz-pace"] = bortz;
        return new { ranks, count = field.Count, peers = RadarSamples(field, athlete), media = Media(board, row.Slug, stories) };
    }

    // Shared stories need their other credits, never those athletes' results.
    private static object? Media(PublicLeaderboardSnapshot board, string slug,
        IReadOnlyDictionary<string, AthleteDataService.AthleteStories> index)
    {
        if (!index.TryGetValue(slug, out var collection)) return null;
        var contributors = new List<JsonObject>();
        foreach (var other in collection.Items.SelectMany(s => s.GetProperty("credits").EnumerateObject())
                     .Select(c => c.Name).Distinct())
        {
            if (other == slug || board.FindProfile(other) is not { } source) continue;
            var credit = new JsonObject();
            foreach (var key in new[] { "AthleteSlug", "Name", "DisplayName", "ProfilePic", "ProfilePicThumb", "ProfilePicLeaderboardThumb" })
                credit[key] = source[key]?.DeepClone();
            // Opening the shared story also initializes this guest's unread history.
            credit["OlderStoryIds"] = JsonSerializer.SerializeToNode(index[other].Items.Skip(2).Select(s => s.GetProperty("id").GetString()));
            contributors.Add(credit);
        }
        return new { stories = collection.Items, contributors };
    }

    // age-visualization compares each dated reading with its 100 closest ages.
    // Preserve Ultimate order for equal distances, including across multiple draws.
    private static IEnumerable<object> RadarSamples(IReadOnlyList<PublicAthlete> field, PublicAthlete athlete)
    {
        if (athlete.Stats.DobUtc is not { } birth || athlete.Source["Biomarkers"] is not JsonArray draws) yield break;
        var ages = draws.OfType<JsonObject>().Select(PhenoStatsCalculator.ReadTestDateUtc)
            .OfType<DateTime>().Where(date => date >= birth).Distinct().Select(date => AthleteBirthDate.AgeAt(birth, date)).ToArray();
        foreach (var bortz in new[] { false, true })
        {
            if (bortz && !athlete.IsPro) continue;
            var samples = field.Select(a => a.Stats)
                .Select(s => (Stats: s, Date: bortz ? s.LowestBortzAgeDateUtc : s.LowestPhenoAgeDateUtc,
                    Values: bortz ? s.BestBortzValues : s.BestMarkerValues))
                .Where(s => s.Stats.DobUtc.HasValue && s.Date.HasValue && s.Values is not null)
                .Select(s => (Age: AthleteBirthDate.AgeAt(s.Stats.DobUtc!.Value, s.Date!.Value), s.Stats, s.Values)).ToArray();
            var selected = ages.SelectMany(age => samples.OrderBy(s => Math.Abs(s.Age - age)).Take(100)).ToHashSet();
            foreach (var sample in samples.Where(selected.Contains))
            {
                // Send raw inputs for the two conversions whose last bit can differ
                // across runtimes. Never modify the published scoring vectors.
                var values = sample.Values!.ToArray();
                if (bortz)
                {
                    var cells = sample.Stats.LowestBortzCells;
                    values[13] = cells.MonocytePc;
                    values[14] = cells.NeutrophilPc;
                    yield return new { age = sample.Age, bortz = values, wbc = cells.Wbc };
                }
                else
                {
                    values[4] = sample.Stats.BestCrpMgL!.Value;
                    yield return new { age = sample.Age, pheno = values };
                }
            }
        }
    }
}
