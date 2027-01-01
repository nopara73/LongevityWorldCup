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
        return new { ranks, count = board.Athletes.Count, peers = board.Radar.For(athlete), media = Media(board, row.Slug, stories) };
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

    // The chart compares each dated reading with up to 100 athletes of similar age.
    // Project only anonymous inputs once per clock and published field.
    internal sealed class RadarField(IReadOnlyList<PublicAthlete> field)
    {
        private const int MaxPeers = 100;
        private readonly record struct Sample(double Age, object Inputs);
        private readonly Lazy<Sample[]> _pheno = new(() => Project(field, bortz: false));
        private readonly Lazy<Sample[]> _bortz = new(() => Project(field, bortz: true));

        public IEnumerable<object> For(PublicAthlete athlete)
        {
            if (athlete.Stats.DobUtc is not { } birth || athlete.Source["Biomarkers"] is not JsonArray draws) yield break;
            var ages = draws.OfType<JsonObject>().Select(PhenoStatsCalculator.ReadTestDateUtc)
                .OfType<DateTime>().Where(date => date >= birth).Distinct().Select(date => AthleteBirthDate.AgeAt(birth, date)).ToArray();
            if (ages.Length == 0) yield break;

            foreach (var peer in Nearest(_pheno.Value, ages)) yield return peer;
            if (athlete.IsPro)
                foreach (var peer in Nearest(_bortz.Value, ages)) yield return peer;
        }

        private static IEnumerable<object> Nearest(Sample[] samples, double[] ages)
        {
            if (samples.Length <= MaxPeers)
            {
                foreach (var sample in samples) yield return sample.Inputs;
                yield break;
            }

            // Each draw adds to the same set of peers. Emit them once, in Ultimate order.
            var selected = new bool[samples.Length];
            var nearest = new PriorityQueue<int, (double Distance, int Index)>(MaxPeers);
            foreach (var age in ages)
            {
                nearest.Clear();
                for (var i = 0; i < samples.Length; i++)
                {
                    // The smallest priority leaves first. Drop the farthest age,
                    // then the later Ultimate position when two distances tie.
                    var priority = (-Math.Abs(samples[i].Age - age), -i);
                    if (nearest.Count < MaxPeers) nearest.Enqueue(i, priority);
                    else nearest.EnqueueDequeue(i, priority);
                }
                foreach (var pair in nearest.UnorderedItems) selected[pair.Element] = true;
            }
            for (var i = 0; i < samples.Length; i++)
                if (selected[i]) yield return samples[i].Inputs;
        }

        private static Sample[] Project(IReadOnlyList<PublicAthlete> field, bool bortz)
        {
            var samples = new List<Sample>();
            foreach (var athlete in field)
            {
                var stats = athlete.Stats;
                var date = bortz ? stats.LowestBortzAgeDateUtc : stats.LowestPhenoAgeDateUtc;
                var values = bortz ? stats.BestBortzValues : stats.BestMarkerValues;
                if (stats.DobUtc is not { } birth || !date.HasValue || values is null) continue;
                var age = AthleteBirthDate.AgeAt(birth, date.Value);

                // Send raw inputs for the two conversions whose last bit can differ
                // across runtimes. Never modify the published scoring vectors.
                var raw = values.ToArray();
                if (bortz)
                {
                    var cells = stats.LowestBortzCells;
                    raw[13] = cells.MonocytePc;
                    raw[14] = cells.NeutrophilPc;
                    samples.Add(new(age, new { age, bortz = (ReadOnlyMemory<double>)raw, wbc = cells.Wbc }));
                }
                else
                {
                    raw[4] = stats.BestCrpMgL!.Value;
                    samples.Add(new(age, new { age, pheno = (ReadOnlyMemory<double>)raw }));
                }
            }
            return samples.ToArray();
        }
    }
}
