using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Jobs;

internal sealed record DailyStandings(PublicLeaderboardSnapshot Field, Func<string, string?> DomainWinner,
    Func<string, bool> SingleHolder, Func<EventType, string, SocialEventSkipReason?> Superseded)
{
    internal static DailyStandings Read(AthleteDataService athletes) => new(athletes.GetPublicLeaderboard(),
        athletes.GetBestDomainWinnerSlug, athletes.HasSingleGlobalPlaceOneBadgeHolder, athletes.SupersededAnnouncementReason);

    internal IReadOnlyList<string> TopThree(string league) =>
        AthleteDataService.LeagueField(Field, league).Take(3).Select(a => a.Row.Slug).ToArray();

    internal int? Size(string league) => AthleteDataService.LeagueField(Field, league).Count();
    internal int? Pros(string league) => AthleteDataService.LeagueField(Field, league, requireBortz: true).Count();
}

// Keep exactly what the caption covered with a prepared delivery. A retry can finish after
// the standings have changed and must never log a different leader, score or finding.
internal sealed record DailyLogEntry(FillerType? Type, string Token, string? Subject);
internal sealed record DailyCoverage(string[] EventIds, DailyLogEntry[] Entries)
{
    internal void Record(FillerPostLogStore history, DateTime now)
    {
        foreach (var entry in Entries)
            if (entry.Type is { } type) history.LogPost(now, type, entry.Token, entry.Subject);
            else history.LogSubjectPost(now, entry.Token, entry.Subject);
    }
}

internal sealed record DailyPost(string Message, DailyCoverage Coverage, RankedSocialEvent? Event = null,
    bool Leader = false, DailyFiller? Filler = null, XInsight? Insight = null)
{
    internal string Kind => Event?.Type.ToString() ?? Coverage.Entries[0].Type!.Value.ToString();
    internal string? Variant => Insight?.Topic ?? (Filler?.Type == FillerType.Top3Leaderboard ? "race" : null);
    internal string? Subject => Event?.Headline.Subject ?? Filler?.Subject;
}

// The daily feeds use the same editorial decisions. Names, publication
// receipts, rotations and cooldowns belong to the destination account.
internal sealed class DailyPostSelector(DailyStandings standings, FillerPostLogStore history, ILogger logger, DateTime now)
{
    private readonly XRacePosts _race = new(standings.Field, history);
    private readonly SocialAthleteDirectory _directory = standings.Field.Standings.SocialDirectory;
    private readonly Func<string, string> _name = history.Names(standings.Field.Standings.SocialDirectory);

    internal List<(string Id, SocialEventSkipReason Reason)> Skipped { get; } = [];

    private void Skip(string id, SocialEventSkipReason reason) => Skipped.Add((id, history.Platform == SocialPlatform.X
        ? reason : reason switch
        {
            SocialEventSkipReason.AlreadyCoveredOnX => SocialEventSkipReason.AlreadyCovered,
            SocialEventSkipReason.SupersededXResult => SocialEventSkipReason.SupersededResult,
            SocialEventSkipReason.RoutineXUpdate => SocialEventSkipReason.RoutineUpdate,
            _ => reason
        }));

    private string? BuildMessage(RankedSocialEvent item)
    {
        if (item.Type == EventType.DonationReceived)
            return DonationReceivedPost.BuildText(item.Text, item.VisibleOnWebsite ? item.Id : null, forX: true);
        var text = XMessageBuilder.ForEventText(item.Type, item.Text, _name, _directory.SampleSize, standings.Size,
            _directory.Podcast, _directory.LowestPhenoAge, _directory.LowestBortzAge, _directory.ChronoAge,
            _directory.PhenoDiff, _directory.BortzDiff);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    internal DailyPost? Select(IEnumerable<RankedSocialEvent> pending, Func<DateTime, IEnumerable<string>> publishedCustom,
        Func<DateTime, HashSet<string>> coveredLeaders, Func<string, bool>? claimCustom = null)
    {
        var eligible = new List<RankedSocialEvent>();
        var moves = new List<XRacePosts.Move>();
        var cutoff = now.AddDays(-7);
        foreach (var item in pending)
        {
            if (SocialEventSkipPolicy.TryGetBroadcastSkipReason(item.Type, item.Text, item.OccurredAtUtc, item.Headline,
                    cutoff, standings.SingleHolder, out var reason, standings.Superseded))
                Skip(item.Id, reason);
            else eligible.Add(item);
        }

        foreach (var item in eligible)
        {
            if (Skipped.Any(e => e.Id == item.Id)) continue;
            var subject = item.Headline.Subject;
            var leader = item.Type == EventType.NewRank && item.Headline.Place == 1 &&
                standings.Field.Standing(subject!, "ultimate") is { Rank: 1 };
            var combined = new List<RankedSocialEvent>();
            if (item.Type == EventType.NewRank || item.Headline.Tier == SocialHeadlineTier.LeagueTitle)
            {
                combined = eligible.Where(t => t.Id != item.Id && t.Headline.Subject == subject &&
                    XRacePosts.LeagueTitle(t) is not null && !Skipped.Any(e => e.Id == t.Id)).ToList();
                if (item.Type == EventType.NewRank && _race.AlreadyCovered(item, publishedCustom(item.OccurredAtUtc)))
                {
                    Skip(item.Id, SocialEventSkipReason.AlreadyCoveredOnX);
                    foreach (var title in combined) Skip(title.Id, SocialEventSkipReason.AlreadyCoveredOnX);
                    continue;
                }
            }
            if ((!leader || history.Platform == SocialPlatform.Facebook) && subject is not null &&
                history.IsSubjectOnCooldown(subject, DailyFiller.SubjectCooldown, now))
                continue;

            // Custom copy and media stay under each network's existing composer and dispatch claim.
            if (item.Type == EventType.CustomEvent)
            {
                if (claimCustom is not null && !claimCustom(item.Id)) continue;
                return new(item.Text, new([item.Id], []), item);
            }

            var (message, emptyReason) = _race.Caption(item, combined, moves, BuildMessage);
            if (string.IsNullOrWhiteSpace(message))
            {
                if (emptyReason != SocialEventSkipReason.None) Skip(item.Id, emptyReason);
                continue;
            }
            if (item.Type == EventType.AgeImprovementTop10Change)
            {
                foreach (var other in eligible.Where(e => e.Type == item.Type && e.Id != item.Id && e.Headline.Subject == subject))
                {
                    if (Skipped.Any(e => e.Id == other.Id) || _race.BothClocks(item, other) is not { } pair) continue;
                    message = pair;
                    combined.Add(other);
                    break;
                }
            }

            var ids = combined.Select(t => t.Id).Prepend(item.Id).ToArray();
            var entry = new DailyLogEntry(null, _race.EventToken(item, combined), subject);
            return new(message, new(ids, [entry]), item, leader);
        }

        if (!history.IsOnCooldownForType(FillerType.ImprovementRoundup, TimeSpan.FromDays(7), now) &&
            XRacePosts.Roundup(moves) is { } roundup)
        {
            var entries = roundup.Moves.Select(m => new DailyLogEntry(null, $"event[{m.Event.Id}] roundup", m.Event.Headline.Subject));
            return new(roundup.Message, new(roundup.Moves.Select(m => m.Event.Id).ToArray(),
                [new(FillerType.ImprovementRoundup, roundup.Moves[0].Clock, null), .. entries]));
        }

        // Include results covered by a custom announcement on this very pass.
        var covered = coveredLeaders(cutoff);
        foreach (var e in eligible.Where(e => e.Type == EventType.NewRank && e.Headline.Place == 1))
            if (Skipped.Any(s => s.Id == e.Id && s.Reason is SocialEventSkipReason.AlreadyCovered or SocialEventSkipReason.AlreadyCoveredOnX))
                covered.Add(e.Headline.Subject!);
        return Fallback(covered);
    }

    private DailyPost? Fallback(HashSet<string> covered)
    {
        var posts = new XFallbackPosts(standings.Field, history);
        string? detailToken = null;
        string EligibleMessage(FillerType type, string payload) =>
            XMessageBuilder.ForFiller(type, payload, _name, _directory.SampleSize,
                standings.Size, standings.Pros, standings.TopThree, getBestDomainWinnerSlug: standings.DomainWinner);

        string? BuildFiller(FillerType type, string payload)
        {
            if (FillerPostOptions.ReminderFor(type) is { } reminder)
            {
                var detail = posts.Reminder(reminder, now);
                detailToken = detail?.Token;
                return detail?.Message;
            }
            var message = EligibleMessage(type, payload);
            if (string.IsNullOrWhiteSpace(message)) return null;
            if (type == FillerType.Top3Leaderboard) return _race.League(payload, covered, now);
            if (type == FillerType.DomainTop && EventHelpers.TryExtractDomain(payload, out var domain) &&
                standings.DomainWinner(domain) is { } winner && !covered.Contains(winner))
                return message;
            return null;
        }

        var filler = DailyFiller.Select(history, BuildFiller, logger, now, standings);
        if ((filler is null || FillerPostOptions.ReminderFor(filler.Type) is null) &&
            XInsight.Select(standings.Field, history, now) is { } fact)
            return new(fact.Message, new([], [new(FillerType.StatisticalInsight, fact.Token, null)]), Insight: fact);

        if (filler is null) return null;
        if (filler.Type == FillerType.DomainTop && filler.Subject is { } winner)
        {
            var result = posts.Domain(filler.Payload, winner, standings.DomainWinner, other => !string.IsNullOrWhiteSpace(EligibleMessage(FillerType.DomainTop, other)));
            if (result is null) return null;
            filler = filler with { Message = result.Value.Message, InfoToken = result.Value.Token };
        }
        else if (detailToken is not null)
            filler = filler with { InfoToken = detailToken };

        return new(filler.Message, new([], [new(filler.Type, filler.InfoToken, filler.Subject)]), Filler: filler);
    }
}
