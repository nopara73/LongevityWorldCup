using System.Globalization;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

// Use one published field for the people, places, scores and artwork of a post.
// No inference from a historical "prev" token about who is second now.
internal sealed class XRacePosts(PublicLeaderboardSnapshot field, XFillerPostLogService history)
{
    private readonly SocialAthleteDirectory _names = field.Standings.SocialDirectory;
    private readonly XScorePosts _scores = new(field, history);
    internal sealed record Move(RankedSocialEvent Event, string Clock, bool Solo, string Line);

    internal static string? WithLink(string body, string url) =>
        XCustomEventPost.CountText(body) + 2 + 23 <= 280 ? $"{body}\n\n{url}" : null;

    private static string Margin(double value)
    {
        if (value <= .25)
        {
            var days = (int)Math.Round(value * 365.25);
            return days switch { 0 => "less than a day", 1 => "about a day", _ => $"about {days} days" };
        }
        var rounded = Math.Round(Math.Abs(value), 2);
        return rounded switch
        {
            1 => "1 year",
            _ => rounded.ToString("0.##", CultureInfo.InvariantCulture) + " years"
        };
    }

    private static double? Gap(PublicAthlete left, PublicAthlete right, string view)
    {
        if (view != "pheno" && left.IsPro != right.IsPro) return null;
        if (left.Metric(view) is not { } a || right.Metric(view) is not { } b) return null;
        var gap = b - a;
        return gap > 0 && double.IsFinite(gap) ? gap : null;
    }

    internal bool AlreadyCovered(RankedSocialEvent item, IEnumerable<string> published)
    {
        if (item.Type != EventType.NewRank || item.Headline.Subject is not { } slug) return false;
        var name = _names.DisplayName(slug);
        var handle = _names.NameForX(slug);
        var place = item.Headline.Place;
        var rank = place switch
        {
            1 => @"#1\b|\bfirst place\b|\btakes? the lead\b|\btook the lead\b|\bnew leader\b",
            2 => @"#2\b|\bsecond place\b",
            3 => @"#3\b|\bthird place\b",
            _ => $@"#{place}\b"
        };
        foreach (var post in published)
        {
            foreach (var sentence in Regex.Split(post, @"[\r\n]+|(?<=[.!?])\s+"))
            {
                if (!Regex.IsMatch(sentence, rank, RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(sentence, @"\b(crowd|improvement|pheno|division|generation|last season)\b", RegexOptions.IgnoreCase))
                    continue;
                if (sentence.Contains($"[mention]({slug})", StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(sentence, $@"(?<!\w)(?:{Regex.Escape(name)}|{Regex.Escape(handle)})(?!\w)", RegexOptions.IgnoreCase))
                    return true;
            }
        }
        return false;
    }

    internal (string? Message, SocialEventSkipReason IfEmpty) Caption(RankedSocialEvent item,
        List<RankedSocialEvent> titles, List<Move> moves, XEventService events)
    {
        const SocialEventSkipReason obsolete = SocialEventSkipReason.SupersededXResult;
        const SocialEventSkipReason empty = SocialEventSkipReason.EmptyMessage;
        switch (item.Type)
        {
            case EventType.NewRank:
            case EventType.PhenoAgeTop10Change:
                if (item.Headline.Place > 3 && events.TryBuildMessage(item.Type, item.Text) is null)
                    return (null, empty);
                return (Placement(item, titles), obsolete);
            case EventType.CrowdAgeTop10Change:
                var crowd = Crowd(item, out var routine);
                return (crowd, routine ? SocialEventSkipReason.RoutineXUpdate : obsolete);
            case EventType.AgeImprovementTop10Change:
                if (_scores.AlreadyReported(item)) return (null, SocialEventSkipReason.AlreadyCoveredOnX);
                var move = _scores.Improvement(item);
                if (move is null) return (null, obsolete);
                if (move.Solo) return (move.Line, empty);
                moves.Add(move);
                return (null, SocialEventSkipReason.None); // Still pending until a roundup succeeds.
            case EventType.BadgeAward when LeagueTitle(item) is not null:
                return (Titles(item, titles), empty);
            case EventType.BadgeAward when XScorePosts.IsRecord(item):
                if (_scores.AlreadyReported(item)) return (null, SocialEventSkipReason.AlreadyCoveredOnX);
                if (events.TryBuildMessage(item.Type, item.Text, item.Id, item.VisibleOnWebsite) is null) return (null, empty);
                return (_scores.Record(item), obsolete);
            case EventType.AthleteCountMilestone when EventHelpers.TryExtractAthleteCount(item.Text, out var count) && count > 0:
                return (WithLink(FormattableString.Invariant($"{count:N0} athletes on the leaderboard."), SocialPostLinks.LeaderboardUrl), empty);
            default:
                return (events.TryBuildMessage(item.Type, item.Text, item.Id, item.VisibleOnWebsite), empty);
        }
    }

    internal string? BothClocks(RankedSocialEvent item, RankedSocialEvent other) =>
        _scores.BothClocks(item, other);

    // Only include results that fit in the sent caption.
    internal string EventToken(RankedSocialEvent item, List<RankedSocialEvent> combined)
    {
        var tokens = new List<string> { $"event[{item.Id}] type[{item.Type}]" };
        var leagues = new HashSet<string>();
        if (item.Type == EventType.NewRank && item.Headline.Place <= 3)
        {
            // A #2 vs #3 margin overall can also be the entire story in a division.
            var index = Math.Max(0, item.Headline.Place - 2);
            var pair = field.Order("ultimate").Skip(index).Take(2).ToArray();
            if (index == 0) leagues.Add("ultimate");
            if (pair.Length == 2 && Gap(pair[0], pair[1], "ultimate") is not null)
            {
                foreach (var (type, payload) in FillerPostOptions.Create())
                    if (type == FillerType.Top3Leaderboard && EventHelpers.TryExtractLeague(payload, out var league) &&
                        field.Order(league).Take(2).Select(a => a.Row.Slug).SequenceEqual(pair.Select(a => a.Row.Slug)))
                        leagues.Add(league);
            }
        }
        foreach (var title in combined.Prepend(item))
        {
            if (_scores.RecordToken(title) is { } record) tokens.Add(record);
            if (LeagueTitle(title) is not null && EventHelpers.TryExtractCategory(title.Text, out var category) &&
                EventHelpers.TryExtractValue(title.Text, out var value) &&
                SocialPostLinks.LeagueContextSlug(category, value) is { } league)
                leagues.Add(league);
        }
        foreach (var league in leagues)
        {
            var front = field.Order(league).Take(2).Select(a => a.Row.Slug).ToArray();
            if (front.Contains(item.Headline.Subject, StringComparer.OrdinalIgnoreCase))
                tokens.Add($"league[{league}] slugs[{string.Join(", ", front)}]");
        }
        return string.Join('|', tokens);
    }

    private string? Placement(RankedSocialEvent item, List<RankedSocialEvent> titles)
    {
        var slug = item.Headline.Subject!;
        var rank = item.Headline.Place;
        var ultimate = item.Type == EventType.NewRank;
        var view = ultimate ? "ultimate" : "pheno";
        if (field.Standing(slug, view) is not { } current || current.Rank != rank) return null;
        var name = _names.NameForX(slug);
        if (name.StartsWith('@') && !name[1..].Equals(_names.DisplayName(slug), StringComparison.OrdinalIgnoreCase))
            name = $"{_names.DisplayName(slug)} ({name})";
        var league = ultimate ? "Ultimate League" : "Pheno Age League";
        var rows = field.Order(view);
        var previous = ultimate && rank <= 3 ? history.Finish(slug, SeasonFinalizerService.SeasonYear - 1) : null;
        var url = SocialPostLinks.AthleteUrl(slug, view);
        if (rank == 1 && titles.Count > 0)
        {
            var subject = previous > 1 ? $"{name} finished #{previous} last season and now" : name;
            var second = rows.Count > 1 && Gap(current.Athlete, rows[1], view) is { } distance
                ? $"\n\n{_names.NameForX(rows[1].Row.Slug)} is {Margin(distance)} behind overall." : "";
            return WithTitles(titles, url, other => $"{subject} leads {Join(other.Prepend($"the {league}"))}.{second}");
        }
        var body = EventHelpers.TryExtractPreviousPlace(item.Text, out var from) && from > rank
            ? $"{name} went from #{from} to #{rank} in the {league}."
            : $"{name} is now #{rank} in the {league}.";
        if (previous > rank)
            body = $"{name} finished #{previous} last season and is now #{rank} in the {league}.";
        if (rank == 1 && rows.Count > 1 && Gap(current.Athlete, rows[1], view) is { } lead)
        {
            var runnerUp = _names.NameForX(rows[1].Row.Slug);
            body = previous > rank
                ? $"{body}\n\n{runnerUp} is {Margin(lead)} behind."
                : $"{name} leads {runnerUp} by {Margin(lead)} in the {league}.";
        }
        else if (rank is 2 or 3 && Gap(rows[rank - 2], current.Athlete, view) is { } gap)
        {
            body = $"{body[..^1]}, {Margin(gap)} behind {_names.NameForX(rows[rank - 2].Row.Slug)}.";
        }

        return WithTitles(titles, url, other => other.Length == 0 ? body
            : $"{body}\n\n{_names.DisplayName(slug)} also leads {Join(other)}.");
    }

    internal static string? LeagueTitle(RankedSocialEvent item)
    {
        if (item.Headline.Tier != SocialHeadlineTier.LeagueTitle ||
            !EventHelpers.TryExtractCategory(item.Text, out var category) ||
            !EventHelpers.TryExtractValue(item.Text, out var value)) return null;
        return category switch
        {
            "Generation" when value.StartsWith("Gen ", StringComparison.OrdinalIgnoreCase) => value,
            "Generation" => $"the {value}",
            "Division" => $"the {value} Division",
            _ => $"the {SocialPostLinks.LeagueDisplay(category, value)}"
        };
    }

    private string? Titles(RankedSocialEvent item, List<RankedSocialEvent> titles)
    {
        var slug = item.Headline.Subject!;
        EventHelpers.TryExtractCategory(item.Text, out var category);
        EventHelpers.TryExtractValue(item.Text, out var value);
        var url = SocialPostLinks.AthleteUrl(slug, SocialPostLinks.LeagueContextSlug(category, value));
        return WithTitles(titles, url, other => $"{_names.NameForX(slug)} now leads {Join(other.Prepend(LeagueTitle(item)!))}.");
    }

    private static string Join(IEnumerable<string> titles)
    {
        var list = titles.Distinct().ToArray();
        return list.Length == 1 ? list[0] : string.Join(", ", list.SkipLast(1)) + " and " + list[^1];
    }

    private static string? WithTitles(List<RankedSocialEvent> titles, string url, Func<string[], string> caption)
    {
        while (true)
        {
            var body = caption(titles.Select(t => LeagueTitle(t)!).ToArray());
            if (WithLink(body, url) is { } message) return message;
            if (titles.Count == 0) return null;
            titles.RemoveAt(titles.Count - 1);
        }
    }

    private string? Crowd(RankedSocialEvent item, out bool routine)
    {
        routine = false;
        var slug = item.Headline.Subject!;
        if (field.CrowdEntry(slug) is not { } entry || entry.Rank != item.Headline.Place) return null;
        routine = entry.Rank > 3 && entry.CrowdAgeDifference > -10;
        if (routine) return null;

        var age = entry.CrowdAge - entry.CrowdAgeDifference;
        var body = FormattableString.Invariant($"{_names.NameForX(slug)} is {Math.Floor(age):0}. The median of {entry.CrowdCount:N0} guesses was {entry.CrowdAge:0.#}.\n\n#{entry.Rank} in Crowd Age.");
        return WithLink(body, SocialPostLinks.AthleteUrl(slug, "crowd"));
    }

    internal static (string Message, List<Move> Moves)? Roundup(List<Move> candidates)
    {
        foreach (var group in candidates.GroupBy(m => m.Clock).OrderByDescending(g => g.Count()))
        {
            var bortz = group.Key == "bortz";
            var label = bortz ? "Bortz" : "Pheno";
            var url = "https://longevityworldcup.com/league/" + (bortz ? "bortz-improvement" : "improvement");
            var body = $"{label} Improvement this week\nHighest age → latest age\n";
            var selected = new List<Move>();
            foreach (var move in group.DistinctBy(m => m.Event.Headline.Subject))
            {
                var next = body + "\n" + move.Line;
                if (WithLink(next, url) is null) continue;
                selected.Add(move);
                body = next;
            }
            if (selected.Count >= 2) return (WithLink(body, url)!, selected);
        }
        return null;
    }

    internal string? League(string payload, HashSet<string> covered)
    {
        if (!EventHelpers.TryExtractLeague(payload, out var slug) || !SocialPostLinks.TryGetLeague(slug, out var league))
            return null;
        var rows = field.Order(slug);
        if (rows.Count < 3 || covered.Contains(rows[0].Row.Slug)) return null;
        var leaders = rows.Take(2).Select(r => _names.NameForX(r.Row.Slug)).ToArray();
        var last = history.LastToken(FillerType.Top3Leaderboard, payload);
        var prior = last?.Split("slugs[") is [_, var slugs] ? slugs.TrimEnd(']').Split(',', StringSplitOptions.TrimEntries) : [];
        var lead = Gap(rows[0], rows[1], "ultimate");
        var change = prior.Length > 0 && !string.Equals(prior[0], rows[0].Row.Slug, StringComparison.OrdinalIgnoreCase);
        var newRival = prior.Length < 2 || !string.Equals(prior[1], rows[1].Row.Slug, StringComparison.OrdinalIgnoreCase);
        var close = lead is > 0 and <= 0.25;
        // A withdrawal can restore an old leader without a new result.
        var overtake = change && field.Standing(prior[0], slug) is not null;
        if (!overtake && !(close && (change || newRival))) return null;
        if (history.IsSubjectOnCooldown(rows[0].Row.Slug, TimeSpan.FromDays(2))) return null;

        var body = lead is { } margin
            ? $"{leaders[0]} leads {leaders[1]} by {Margin(margin)} in the {league.DisplayName}."
            : $"{leaders[0]} took the lead in the {league.DisplayName}.";
        if (overtake && lead is { } distance && prior[0].Equals(rows[1].Row.Slug, StringComparison.OrdinalIgnoreCase))
            body = $"{leaders[0]} overtook {leaders[1]} in the {league.DisplayName} and now leads by {Margin(distance)}.";
        return WithLink(body, league.Url);
    }
}
