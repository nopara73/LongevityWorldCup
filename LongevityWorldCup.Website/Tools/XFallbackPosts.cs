using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

internal sealed class XFallbackPosts(PublicLeaderboardSnapshot field, FillerPostLogStore history)
{
    private const string Code = GitHubRepositoryReminderPost.Url + "/blob/master/LongevityWorldCup.Website/Tools/";

    // Publish each detail once. The existing per-topic cooldown still applies.
    private static readonly (FillerType Type, string Key, string Text, string Url)[] Details =
    [
        (FillerType.HistoryDocument, "zolman", "In 2018, Oliver Zolman’s longevity leaderboards were open to both people and animals.", HistoryDocumentReminderPost.Url),
        (FillerType.HistoryDocument, "twenty", "The original Rejuvenation Olympics had room for 20 athletes. They dropped the cap in 2024.", HistoryDocumentReminderPost.Url),
        (FillerType.HistoryDocument, "pheno", "When the Longevity World Cup started in January 2025, everyone competed on Pheno. You could enter with a routine blood test.", HistoryDocumentReminderPost.Url),
        (FillerType.Ruleset, "gap", "On the same clock, a 50-year-old who scores 35 beats a 40-year-old who scores 30.\n\n15 years below their age vs. 10.", RulesetReminderPost.Url),
        (FillerType.Ruleset, "repeat", "You can submit as many blood tests as you like. Updating your score is free unless you’re moving from Amateur to Pro.", RulesetReminderPost.Url),
        (FillerType.Ruleset, "tie", "Two athletes in the same track finish with the same age reduction. Who wins?\n\nThe older one.", RulesetReminderPost.Url),
        (FillerType.GitHubRepository, "pheno", "Here’s the calculation that turns your blood test results into a Pheno age.", Code + "PhenoAgeHelper.cs"),
        (FillerType.GitHubRepository, "bortz", "How much does each blood marker count toward your Bortz age? The weights are here.", Code + "BortzAgeHelper.cs"),
        (FillerType.GitHubRepository, "rank", "If you’ve submitted several blood tests, here’s how we pick the one that counts for your rank.", Code + "PhenoStatsCalculator.cs"),
        (FillerType.Donation, "split", "Of every 10,000 sats donated, 9,000 go to the prize pool and 1,000 cover costs.", DonationReminderPost.Url),
        (FillerType.Donation, "payout", "The top three in the Ultimate League get paid in bitcoin. Donations fund the prize pool.", DonationReminderPost.Url)
    ];

    internal (string Message, string Token)? Reminder(FillerPostOptions.Reminder reminder, DateTime now)
    {
        var spacing = TimeSpan.FromDays(history.Platform == SocialPlatform.Facebook ? 28 : 7);
        if (FillerPostOptions.Reminders.Any(r => history.IsOnCooldownForType(r.Type, spacing, now)))
            return null;
        foreach (var detail in Details.Where(d => d.Type == reminder.Type))
        {
            var token = $"{reminder.InfoToken} detail[{detail.Key}]";
            if (history.HasReported(null, token)) continue;
            if (XRacePosts.WithLink(detail.Text, detail.Url) is { } message) return (message, token);
        }
        return null;
    }

    internal (string Message, string Token)? Domain(string payload, string winner,
        Func<string, string?> winnerFor, Func<string, bool> eligible)
    {
        if (!EventHelpers.TryExtractDomain(payload, out var key)) return null;
        var name = history.Names(field.Standings.SocialDirectory)(winner);
        var token = $"{payload} winner[{winner}]";
        var wasLeader = history.HasReported(winner, token);
        var url = SocialPostLinks.AthleteUrl(winner, $"domain-{key.Replace('_', '-')}");
        var rank = field.Standing(winner, "bortz")?.Rank;
        var tokens = new List<string> { token };
        var domains = new List<string> { key };
        if (key != "inflammation")
        {
            foreach (var (type, other) in FillerPostOptions.Create())
            {
                if (type != FillerType.DomainTop || other == payload ||
                    !EventHelpers.TryExtractDomain(other, out var domain) || domain == "inflammation" ||
                    winnerFor(domain) != winner || !eligible(other)) continue;
                var extra = $"{other} winner[{winner}]";
                if (history.IsUnchangedFromLastForOption(type, other, extra)) continue;
                domains.Add(domain);
                tokens.Add(extra);
            }
        }

        var labels = domains.Select(k => k == "vitamin_d" ? "vitamin D" : k).ToList();
        var list = labels.Count == 1 ? labels[0] : string.Join(", ", labels.SkipLast(1)) + " and " + labels[^1];
        var body = domains.Count switch
        {
            > 1 => $"{name} has the best {list} scores on Bortz.",
            _ when key == "inflammation" => $"{name} has the lowest CRP in the field.",
            _ when wasLeader => $"{name} is back on top for the Bortz {list} score.",
            _ when rank > 1 => $"{name} ranks #{rank} on Bortz and #1 for the {list} score.",
            _ when rank == 1 => $"{name} leads both the Bortz leaderboard and its {list} ranking.",
            _ => $"{name} has the best {list} score on Bortz."
        };
        return XRacePosts.WithLink(body, url) is { } message ? (message, string.Join('|', tokens)) : null;
    }
}
