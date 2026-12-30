using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal sealed record XInsight(string Topic, string Title, string Label, int Count, int Total, string Caption, string Url)
{
    internal string Token => $"{Topic} {Count}/{Total}";
    internal string Message => XRacePosts.WithLink(Caption, Url)!;

    internal static XInsight? Select(PublicLeaderboardSnapshot field, XFillerPostLogService history, DateTime now)
    {
        const FillerType type = FillerType.StatisticalInsight;
        if (history.IsOnCooldownForType(type, TimeSpan.FromDays(7), now)) return null;
        foreach (var fact in Facts(field))
        {
            if (history.IsOnCooldownForOption(type, fact.Topic, TimeSpan.FromDays(21), now)) continue;
            if (history.IsUnchangedFromLastForOption(type, fact.Topic, fact.Token)) continue;
            return fact;
        }

        return null;
    }

    internal static IEnumerable<XInsight> Facts(PublicLeaderboardSnapshot field)
    {
        // One pair per athlete. Different test dates would mix a change over
        // time into the difference between clocks. Same date needn't mean same vial.
        var gaps = field.Athletes.Select(a => a.Stats)
            .Where(s => s is { PhenoRankResult: { } p, BortzRankResult: { } b } && p.DateUtc == b.DateUtc)
            .Select(s => Math.Abs(s.PhenoRankResult!.BiologicalAge - s.BortzRankResult!.BiologicalAge))
            .Where(double.IsFinite).ToArray();
        if (gaps.Length >= XPostPhaseDecider.EarlyUpperBoundExclusive)
        {
            var n = gaps.Count(g => g > 5);
            yield return new("clocks", "Pheno age vs. Bortz age", "More than 5 years apart", n, gaps.Length,
                $"For {n} of {gaps.Length} athletes, Pheno and Bortz age differed by more than 5 years.\n\nWe only counted ranking results from the same test date.",
                "https://longevityworldcup.com/league/pheno");
        }

        var crowd = field.Order("crowd");
        if (crowd.Count >= XPostPhaseDecider.EarlyUpperBoundExclusive)
        {
            var n = crowd.Count(a => a.Metric("crowd") <= -10);
            yield return new("crowd", "Crowd age vs. actual age", "Guessed at least 10 years younger", n, crowd.Count,
                $"The median guess was at least 10 years too low for {n} of {crowd.Count} athletes in Crowd Age.\n\nEach photo had at least 100 guesses.",
                "https://longevityworldcup.com/league/crowd");
        }

        var bortz = field.Order("bortz");
        var pheno = field.Order("pheno");
        if (bortz.Count >= XPostPhaseDecider.EarlyUpperBoundExclusive && pheno.Take(10).All(a => a.Stats.PhenoRankResult != null))
        {
            var overlap = bortz.Take(10).IntersectBy(pheno.Take(10).Select(a => a.Row.Slug), a => a.Row.Slug).Count();
            yield return new("overlap", "Two top tens", "In both the Bortz and Pheno top 10", overlap, 10,
                $"{overlap} of the top 10 in the Bortz Age League also made the Pheno top 10.\n\n{bortz.Count} athletes in Bortz, {pheno.Count} in Pheno.",
                "https://longevityworldcup.com/league/bortz");
        }
    }
}
