using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal sealed record XInsight(string Topic, int Count, int Total, string Caption, string Url, XInsight.Chart Graphic)
{
    internal abstract record Chart;
    internal sealed record Differences(double[] Years) : Chart;
    internal sealed record TopTens(IReadOnlyList<PublicAthlete> Bortz, IReadOnlyList<PublicAthlete> Pheno) : Chart
    {
        internal IReadOnlyList<(int Bortz, int Pheno)> Matches { get; } =
            Bortz.Take(10).Select((a, i) => (a.Row.Slug, i))
                .Join(Pheno.Take(10).Select((a, i) => (a.Row.Slug, i)), b => b.Slug, p => p.Slug,
                    (b, p) => (b.i, p.i)).ToArray();
    }

    internal string Token => $"{Topic} {Count}/{Total}";
    internal string Message => XRacePosts.WithLink(Caption, Url)!;

    internal static XInsight? Select(PublicLeaderboardSnapshot field, XFillerPostLogService history, DateTime now)
    {
        const FillerType type = FillerType.StatisticalInsight;
        if (history.IsOnCooldownForType(type, TimeSpan.FromDays(7), now)) return null;
        foreach (var fact in Facts(field))
        {
            if (history.IsOnCooldownForOption(type, fact.Topic, TimeSpan.FromDays(21), now)) continue;
            if (fact.ComparedWith(history.LastToken(type, fact.Topic)) is { } post) return post;
        }

        return null;
    }

    // Compare with the last successful post on this topic, even after a long gap.
    // Keep the original token format so existing posts still count.
    internal XInsight? ComparedWith(string? last)
    {
        if (last is null) return this;
        if (last.Split([' ', '/']) is not [var topic, var count, var total] ||
            !Topic.Equals(topic, StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(count, out var n) || !int.TryParse(total, out var size) ||
            size <= 0 || n < 0 || n > size) return null;

        if (Topic == "overlap")
        {
            if (size != Total || Math.Abs(Count - n) < 3) return null;
            return this with { Caption = $"The Bortz and Pheno top 10s had {n} {(n == 1 ? "name" : "names")} in common last time. Now they have {Count}." };
        }

        // Ten percentage points, without rounding either sample's share.
        if (Math.Abs((decimal)Count * size - (decimal)n * Total) * 10 < (decimal)size * Total) return null;
        static string Share(int hits, int all) => FormattableString.Invariant($"{hits} of {all} athletes ({100d * hits / all:0}%)");
        var finding = Topic == "clocks"
            ? $"On same-day tests, Pheno and Bortz were more than 5 years apart for {Share(Count, Total)}."
            : $"The median Crowd Age guess was at least 10 years too young for {Share(Count, Total)}.";
        return this with { Caption = $"{finding}\n\nLast time it was {Share(n, size)}." };
    }

    internal static IEnumerable<XInsight> Facts(PublicLeaderboardSnapshot field)
    {
        // One pair per athlete. Same test date needn't mean same vial.
        var gaps = field.Athletes.Select(a => a.Stats)
            .Where(s => s is { PhenoRankResult: { } p, BortzRankResult: { } b } && p.DateUtc == b.DateUtc)
            .Select(s => s.BortzRankResult!.BiologicalAge - s.PhenoRankResult!.BiologicalAge)
            .Where(double.IsFinite).Order().ToArray();
        if (gaps.Length >= XPostPhaseDecider.EarlyUpperBoundExclusive)
        {
            var n = gaps.Count(g => Math.Abs(g) > 5);
            var lead = gaps[0] < -5 && gaps[^1] > 5
                ? FormattableString.Invariant($"Bortz came in {gaps[^1]:0.#} years higher than Pheno for one athlete and {-gaps[0]:0.#} lower for another.")
                : FormattableString.Invariant($"The biggest gap between Pheno and Bortz was {gaps.Max(Math.Abs):0.#} years.");
            yield return new("clocks", n, gaps.Length,
                $"{lead}\n\nWe matched each athlete’s results by test date. The gap was over 5 years for {n} of {gaps.Length}.",
                "https://longevityworldcup.com/league/pheno", new Differences(gaps));
        }

        var crowd = field.Order("crowd").Select(a => a.Metric("crowd")).OfType<double>().Where(double.IsFinite).Order().ToArray();
        if (crowd.Length >= XPostPhaseDecider.EarlyUpperBoundExclusive)
        {
            var n = crowd.Count(g => g <= -10);
            yield return new("crowd", n, crowd.Length,
                $"The crowd took at least 10 years off {n} of {crowd.Length} athletes.\n\nWe used the median guess for each photo. Every photo had at least 100 guesses.",
                "https://longevityworldcup.com/league/crowd", new Differences(crowd));
        }

        var bortz = field.Order("bortz");
        var pheno = field.Order("pheno");
        if (bortz.Count >= XPostPhaseDecider.EarlyUpperBoundExclusive && pheno.Count >= 10 &&
            pheno.Take(10).All(a => a.Stats.PhenoRankResult != null))
        {
            var lists = new TopTens(bortz, pheno);
            var n = lists.Matches.Count;
            const string url = "https://longevityworldcup.com/league/bortz";
            string Name(int i) => bortz[i].Row.DisplayName;
            var summary = $"The Bortz and Pheno top 10s have {n} {(n == 1 ? "name" : "names")} in common.";
            var caption = lists.Matches switch
            {
                [] => "Nobody made both the Bortz and Pheno top 10s.",
                [var a] => $"{Name(a.Bortz)} is the only athlete in both top 10s.",
                [var a, var b] => $"Only {Name(a.Bortz)} and {Name(b.Bortz)} made both top 10s.",
                _ => summary
            };
            if (XRacePosts.WithLink(caption, url) is null) caption = summary;

            var lowest = bortz.Take(10).Select((a, i) => (Index: i, Pheno: field.Standing(a.Row.Slug, "pheno")?.Rank))
                .MaxBy(pair => pair.Pheno);
            if (lowest.Pheno > 10)
            {
                var lead = $"{Name(lowest.Index)} is #{lowest.Index + 1} on Bortz and #{lowest.Pheno} on Pheno.";
                if (XRacePosts.WithLink($"{lead}\n\n{caption}", url) is not null) caption = $"{lead}\n\n{caption}";
            }
            yield return new("overlap", n, 10, caption, url, lists);
        }
    }
}
