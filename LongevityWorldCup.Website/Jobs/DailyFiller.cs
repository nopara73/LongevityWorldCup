using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Jobs;

// Choose at most one post. The job logs it in the platform's history only after a successful send.
internal sealed record DailyFiller(FillerType Type, string Payload, string Message,
    string InfoToken, string? Subject, DateTime SelectedAtUtc)
{
    internal static readonly TimeSpan SubjectCooldown = TimeSpan.FromDays(2);
    private static readonly TimeSpan FillerCooldown = TimeSpan.FromDays(7);

    internal static DailyFiller? Select(FillerPostLogStore history, AthleteDataService athletes,
        Func<FillerType, string, string?> buildMessage, ILogger logger)
    {
        // Facebook posts only reminders, oldest first. X and Threads use the
        // fixed priority before considering any results from the leaderboard.
        var platform = history.Platform;
        var reminders = platform == SocialPlatform.Facebook
            ? history.GetSuggestedFillersOrdered()
                .Select(option => FillerPostOptions.ReminderFor(option.Type))
                .OfType<FillerPostOptions.Reminder>()
            : FillerPostOptions.Reminders;
        foreach (var (type, token, minDays, maxDays) in reminders)
        {
            var now = DateTime.UtcNow;
            if (history.IsOnRandomizedCooldownForType(type, minDays, maxDays, now))
            {
                logger.LogInformation("{Platform} skipped filler in cooldown {FillerType} ({MinDays}-{MaxDays}d randomized)",
                    platform, type, minDays, maxDays);
                continue;
            }

            var message = buildMessage(type, "");
            if (!string.IsNullOrWhiteSpace(message))
                return new(type, "", message, token, null, now);
        }
        if (platform == SocialPlatform.Facebook) return null;

        foreach (var (type, payload) in history.GetSuggestedFillersOrdered())
        {
            if (FillerPostOptions.ReminderFor(type) is not null) continue;

            var now = DateTime.UtcNow;
            if (history.IsOnCooldownForType(type, FillerCooldown, now))
            {
                logger.LogInformation("{Platform} skipped filler in cooldown {FillerType} {PayloadText} ({CooldownDays}d)",
                    platform, type, payload, FillerCooldown.TotalDays);
                continue;
            }

            var message = buildMessage(type, payload);
            if (string.IsNullOrWhiteSpace(message) || Describe(athletes, type, payload) is not { } details)
                continue;

            var (token, subject) = details;
            if (subject is not null && history.IsSubjectOnCooldown(subject, SubjectCooldown, now))
            {
                logger.LogInformation("{Platform} skipped filler {FillerType} {PayloadText} because subject {SubjectSlug} is on cooldown ({CooldownDays}d)",
                    platform, type, payload, subject, SubjectCooldown.TotalDays);
                continue;
            }

            if (history.IsUnchangedFromLastForOption(type, payload, token))
            {
                logger.LogInformation("{Platform} skipped unchanged filler {FillerType} {PayloadText}", platform, type, payload);
                continue;
            }
            return new(type, payload, message, token, subject, now);
        }

        return null;
    }

    private static (string Token, string? Subject)? Describe(AthleteDataService athletes, FillerType type, string payload)
    {
        static string Normalize(string? value) => value?.Trim().ToLowerInvariant() ?? "";

        if (type == FillerType.Top3Leaderboard && EventHelpers.TryExtractLeague(payload, out var league)
            && !string.IsNullOrWhiteSpace(league))
        {
            var top3 = athletes.GetTop3SlugsForLeague(league.Trim()).Take(3).Select(Normalize).Where(s => s.Length > 0).ToList();
            if (top3.Count > 0) return ($"league[{Normalize(league)}] slugs[{string.Join(", ", top3)}]", null);
        }

        if (type == FillerType.Newcomers)
        {
            var slugs = athletes.GetRecentNewcomersForX().Select(Normalize).Where(s => s.Length > 0)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (slugs.Count > 0) return ($"slugs[{string.Join(", ", slugs)}]", null);
        }

        if (type == FillerType.DomainTop && EventHelpers.TryExtractDomain(payload, out var domain)
            && !string.IsNullOrWhiteSpace(domain))
        {
            var winner = athletes.GetBestDomainWinnerSlug(domain.Trim());
            if (!string.IsNullOrWhiteSpace(winner))
                return ($"domain[{Normalize(domain)}] winner[{Normalize(winner)}]", winner.Trim());
        }

        return null;
    }
}
