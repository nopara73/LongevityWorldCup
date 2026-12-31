using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal static class FillerPostOptions
{
    private static readonly string[] Top3LeagueSlugs = ["ultimate", "amateur", "mens", "womens", "open", "16th-century", "silent-generation", "baby-boomers", "gen-x", "millennials", "gen-z", "gen-alpha", "prosperan"];
    private static readonly string[] DomainKeys = ["liver", "kidney", "metabolic", "inflammation", "immune", "vitamin_d"];

    internal sealed record Reminder(FillerType Type, string InfoToken, int MinDays, int MaxDays);

    // X and Threads try these in order. Facebook uses its own posting history.
    internal static IReadOnlyList<Reminder> Reminders { get; } =
    [
        new(FillerType.HistoryDocument, HistoryDocumentReminderPost.InfoToken,
            HistoryDocumentReminderPost.MinCooldownDays, HistoryDocumentReminderPost.MaxCooldownDays),
        new(FillerType.Ruleset, RulesetReminderPost.InfoToken,
            RulesetReminderPost.MinCooldownDays, RulesetReminderPost.MaxCooldownDays),
        new(FillerType.GitHubRepository, GitHubRepositoryReminderPost.InfoToken,
            GitHubRepositoryReminderPost.MinCooldownDays, GitHubRepositoryReminderPost.MaxCooldownDays),
        new(FillerType.Donation, DonationReminderPost.InfoToken,
            DonationReminderPost.MinCooldownDays, DonationReminderPost.MaxCooldownDays)
    ];

    internal static Reminder? ReminderFor(FillerType type) => Reminders.FirstOrDefault(r => r.Type == type);

    public static List<(FillerType Type, string Text)> Create()
    {
        var options = new List<(FillerType Type, string Text)>();
        foreach (var slug in Top3LeagueSlugs)
            options.Add((FillerType.Top3Leaderboard, $"league[{slug}]"));
        foreach (var dk in DomainKeys)
            options.Add((FillerType.DomainTop, $"domain[{dk}]"));
        foreach (var reminder in Reminders)
            options.Add((reminder.Type, ""));
        return options;
    }

    // Resolve the option once per query. Older X posts use a case-insensitive
    // prefix. Meta posts can carry the league or domain anywhere in the token.
    internal static Predicate<string> TokenMatcher(SocialPlatform platform, FillerType type, string payload)
    {
        if (platform != SocialPlatform.X && type is FillerType.Top3Leaderboard or FillerType.DomainTop)
        {
            var field = type switch
            {
                FillerType.Top3Leaderboard when EventHelpers.TryExtractLeague(payload, out var league) &&
                    !string.IsNullOrWhiteSpace(league) => $"league[{league.Trim().ToLowerInvariant()}]",
                FillerType.DomainTop when EventHelpers.TryExtractDomain(payload, out var domain) &&
                    !string.IsNullOrWhiteSpace(domain) => $"domain[{domain.Trim().ToLowerInvariant()}]",
                _ => null
            };
            return token => field is not null && token.Contains(field, StringComparison.Ordinal);
        }

        var prefix = type switch
        {
            FillerType.Top3Leaderboard or FillerType.DomainTop => payload + " ",
            FillerType.StatisticalInsight => payload + " ",
            FillerType.CrowdGuesses => "podium[",
            FillerType.Newcomers => "slugs[",
            FillerType.HistoryDocument => "history-document[",
            FillerType.Ruleset => "ruleset[",
            FillerType.GitHubRepository => "github-repository[",
            FillerType.Donation => "donation-reminder[",
            _ => null
        };
        var comparison = platform == SocialPlatform.X ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (platform == SocialPlatform.X && type == FillerType.DomainTop)
            return token => token.StartsWith(prefix!, comparison) || token.Contains("|" + prefix, comparison);
        return token => prefix is not null && token.StartsWith(prefix, comparison);
    }
}
