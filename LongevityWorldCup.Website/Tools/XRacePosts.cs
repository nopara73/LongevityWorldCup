using System.Globalization;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

// Use one published field for the people, places, scores and artwork of a post.
// No inference from a historical "prev" token about who is second now.
internal sealed class XRacePosts(PublicLeaderboardSnapshot field, XFillerPostLogService history)
{
    private readonly SocialAthleteDirectory _names = field.Standings.SocialDirectory;
    internal sealed record Move(RankedSocialEvent Event, string Clock, bool Solo, string Line);

    internal static string? WithLink(string body, string url) =>
        XCustomEventPost.CountText(body) + 2 + 23 <= 280 ? $"{body}\n\n{url}" : null;

    private static string Years(double value)
    {
        var rounded = Math.Round(Math.Abs(value), 2);
        return rounded switch
        {
            0 => "less than 0.01 years",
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
                var move = Improvement(item);
                if (move is null) return (null, obsolete);
                if (move.Solo) return (move.Line, empty);
                moves.Add(move);
                return (null, SocialEventSkipReason.None); // Still pending until a roundup succeeds.
            case EventType.BadgeAward when LeagueTitle(item) is not null:
                return (Titles(item, titles), empty);
            case EventType.AthleteCountMilestone when EventHelpers.TryExtractAthleteCount(item.Text, out var count) && count > 0:
                return (WithLink(FormattableString.Invariant($"{count:N0} athletes on the leaderboard."), SocialPostLinks.LeaderboardUrl), empty);
            default:
                return (events.TryBuildMessage(item.Type, item.Text, item.Id, item.VisibleOnWebsite), empty);
        }
    }

    private string? Placement(RankedSocialEvent item, List<RankedSocialEvent> titles)
    {
        var slug = item.Headline.Subject!;
        var rank = item.Headline.Place;
        var ultimate = item.Type == EventType.NewRank;
        var view = ultimate ? "ultimate" : "pheno";
        if (field.Standing(slug, view) is not { } current || current.Rank != rank) return null;
        var name = _names.NameForX(slug);
        var league = ultimate ? "Ultimate League" : "Pheno Age League";
        var rows = field.Order(view);
        var body = EventHelpers.TryExtractPreviousPlace(item.Text, out var from) && from > rank
            ? $"{name} went from #{from} to #{rank} in the {league}."
            : $"{name} is now #{rank} in the {league}.";
        if (rank == 1 && rows.Count > 1 && Gap(current.Athlete, rows[1], view) is { } lead)
        {
            var runnerUp = _names.NameForX(rows[1].Row.Slug);
            body = $"{name} leads {runnerUp} by {Years(lead)} in the {league}.";
            if (lead is >= 0.003 and < 0.1)
            {
                var days = (int)Math.Round(lead * 365.25);
                body += days == 1 ? " About a day." : $" About {days} days.";
            }
        }
        else if (rank is 2 or 3 && Gap(rows[rank - 2], current.Athlete, view) is { } gap)
        {
            body = $"{body[..^1]}, {Years(gap)} behind {_names.NameForX(rows[rank - 2].Row.Slug)}.";
        }

        if (ultimate && rank <= 3)
        {
            var year = SeasonFinalizerService.SeasonYear - 1;
            if (history.Finish(slug, year) is int previous && previous > rank)
            {
                var finish = $"{_names.DisplayName(slug)} finished #{previous} in {year}.";
                if (WithLink($"{body}\n{finish}", SocialPostLinks.LeaderboardUrl) is not null)
                    body += $"\n{finish}";
            }
        }

        var url = SocialPostLinks.AthleteUrl(slug, view);
        return AddTitles(body, url, titles);
    }

    internal static string? LeagueTitle(RankedSocialEvent item)
    {
        if (item.Headline.Tier != SocialHeadlineTier.LeagueTitle ||
            !EventHelpers.TryExtractCategory(item.Text, out var category) ||
            !EventHelpers.TryExtractValue(item.Text, out var value)) return null;
        return category switch
        {
            "Generation" => value,
            "Division" => value + " Division",
            _ => SocialPostLinks.LeagueDisplay(category, value)
        };
    }

    private string? Titles(RankedSocialEvent item, List<RankedSocialEvent> titles)
    {
        var slug = item.Headline.Subject!;
        EventHelpers.TryExtractCategory(item.Text, out var category);
        EventHelpers.TryExtractValue(item.Text, out var value);
        var url = SocialPostLinks.AthleteUrl(slug, SocialPostLinks.LeagueContextSlug(category, value));
        var body = $"{_names.NameForX(slug)} is now #1 in {LeagueTitle(item)}.";
        return AddTitles(body, url, titles);
    }

    private static string? AddTitles(string body, string url, List<RankedSocialEvent> titles)
    {
        while (titles.Count > 0)
        {
            var leagues = string.Join(" and ", titles.Select(LeagueTitle).Distinct());
            if (WithLink($"{body}\nAlso #1 in {leagues}.", url) is { } message) return message;
            titles.RemoveAt(titles.Count - 1);
        }
        return WithLink(body, url);
    }

    private string? Crowd(RankedSocialEvent item, out bool routine)
    {
        routine = false;
        var slug = item.Headline.Subject!;
        if (field.CrowdEntry(slug) is not { } entry || entry.Rank != item.Headline.Place) return null;
        routine = entry.Rank > 3 && entry.CrowdAgeDifference > -10;
        if (routine) return null;

        var age = entry.CrowdAge - entry.CrowdAgeDifference;
        var body = FormattableString.Invariant($"{entry.CrowdCount:N0} guesses put {_names.NameForX(slug)} at {entry.CrowdAge:0.#}. They’re {Math.Floor(age):0}.\n\n#{entry.Rank} in Crowd Age.");
        return WithLink(body, SocialPostLinks.AthleteUrl(slug, "crowd"));
    }

    private Move? Improvement(RankedSocialEvent item)
    {
        var slug = item.Headline.Subject!;
        if (!EventHelpers.TryExtractAgeImprovementTop10Change(item.Text, out var clock, out _, out var from, out _, out _) ||
            field.ImprovementEntry(slug, clock) is not { } entry || entry.Rank != item.Headline.Place ||
            entry.Improvement >= 0) return null;
        var label = clock == "bortz" ? "Bortz" : "Pheno";
        var position = from > entry.Rank ? $"#{from} to #{entry.Rank}" : $"#{entry.Rank}";
        var verb = from > entry.Rank ? "went from" : "is now";
        var line = $"{_names.NameForX(slug)} {verb} {position} in {label} Improvement.";
        var years = -entry.Improvement;
        var body = $"{line}\n\nTheir latest {label} age is {Years(years)} below their highest.";
        var url = SocialPostLinks.AthleteUrl(slug, clock == "bortz" ? "bortz-improvement" : "improvement");
        var solo = entry.Rank <= 3 || from - entry.Rank >= 5 || years >= 10;
        var text = solo ? WithLink(body, url) : $"{position}  {_names.NameForX(slug)}, down {Years(years)}";
        return text is null ? null : new(item, clock, solo, text);
    }

    internal static (string Message, List<Move> Moves)? Roundup(List<Move> candidates)
    {
        foreach (var group in candidates.GroupBy(m => m.Clock).OrderByDescending(g => g.Count()))
        {
            var bortz = group.Key == "bortz";
            var label = bortz ? "Bortz" : "Pheno";
            var url = "https://longevityworldcup.com/league/" + (bortz ? "bortz-improvement" : "improvement");
            var body = $"This week in {label} Improvement\nLatest age vs. highest on record\n";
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

    internal string? League(string payload, bool list, out string? variant)
    {
        variant = null;
        if (!EventHelpers.TryExtractLeague(payload, out var slug) || !SocialPostLinks.TryGetLeague(slug, out var league))
            return null;
        var rows = field.Order(slug);
        if (rows.Count < 3) return null;
        var leaders = rows.Take(3).Select(r => _names.NameForX(r.Row.Slug)).ToArray();
        var last = history.LastToken(FillerType.Top3Leaderboard, payload);
        var prior = last?.Split("slugs[") is [_, var slugs] ? slugs.TrimEnd(']').Split(',')[0].Trim() : null;
        var lead = Gap(rows[0], rows[1], "ultimate");
        var change = prior is not null && !string.Equals(prior, rows[0].Row.Slug, StringComparison.OrdinalIgnoreCase);
        var close = lead is > 0 and <= 0.25;
        if (!change && !close) return null;
        if (history.IsSubjectOnCooldown(rows[0].Row.Slug, TimeSpan.FromDays(2))) return null;

        // Both arms use the same three athletes, destination, artwork and slot.
        var body = $"{league.DisplayName}\n\n1. {leaders[0]}\n2. {leaders[1]}\n3. {leaders[2]}";
        variant = list ? "list" : "race";
        if (!list)
        {
            body = close
                ? $"{leaders[0]} leads {leaders[1]} by {Years(lead!.Value)} in the {league.DisplayName}.\n{leaders[2]} is third."
                : $"{leaders[0]} took the lead in the {league.DisplayName}.\n{leaders[1]} is second, {leaders[2]} third.";
        }
        return WithLink(body, league.Url);
    }
}
