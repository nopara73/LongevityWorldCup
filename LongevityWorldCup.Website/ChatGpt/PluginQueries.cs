using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed partial class PluginQueries(AthleteDataService athletes, SeasonFinalizerService seasons, EventDataService events,
    HighlightCatalog articles, LongevitymaxxingChallengeService challenge, TimeProvider clock)
{
    internal const string Board = Site + "/leaderboard";
    private const string Challenge = Site + "/longevitymaxxing";
    internal const int Size = 10;
    private DateTime Today => clock.GetUtcNow().UtcDateTime.Date;
    private PublicLeaderboardSnapshot Snapshot() => new(athletes.GetAthletesSnapshot(), Today, athletes.GetArchivedProfiles());

    internal object Run(string name, JsonElement args)
    {
        int offset = args.Number("offset");
        PluginDirectory Directory() => new(Snapshot());
        return name switch
        {
            "check_entry" => PluginEntry.Check(args, clock.GetUtcNow().UtcDateTime),
            "get_standings" => Standings(args, offset),
            "list_flags" => Directory().ListFlags(args, offset),
            "list_divisions" => Directory().ListDivisions(),
            "list_leagues" => Directory().ListLeagues(),
            "get_flag_team" => Directory().FlagTeam(args.Text("flag")),
            "list_athletes" => Directory().ListAthletes(args, offset),
            "get_field_summary" => Directory().Summary(args),
            "get_rank_changes" => Directory().Changes(args, offset),
            "list_badges" => Directory().ListBadges(args.Optional("search"), offset),
            "get_badge_holders" => Directory().Holders(args, offset),
            "list_events" => Timeline(args, offset),
            "find_athletes" => Find(args.Text("name"), offset),
            "compare_athletes" => Compare(args.Text("athlete"), args.Optional("opponent")),
            "get_season" => Season(args.Number("year"), args.Optional("athlete"), offset),
            "get_highlights" => Highlights(args.Number("days", 7), offset),
            "get_guide" => Guide(args.Text("topic"), offset),
            "censor_proof" => new CensorResult("censor", Site + "/plugin/censor",
                "Keep reports out of chat. Mark private details on your device. PDF suggestions can miss identifiers, so review every page before saving. Nothing is submitted.", ProofPrivacy.Shared),
            "open_calculator" => new CalculatorResult("calculator", PluginEntry.Amateur, PluginEntry.Pro,
                "Enter only de-identified values from a single draw in the local card. No files or personal details."),
            "preview_rank" => PreviewRank(Snapshot(), args.Text("clock"), args.GetProperty("difference").GetDouble()),
            "get_challenge" => ChallengeBoard(offset),
            _ => throw new PluginInputException("Unknown lookup.")
        };
    }

    private StandingsResult Standings(JsonElement args, int offset)
    {
        var view = LeaderboardViewCatalog.Find(args.Optional("view") ?? "ultimate")!;
        var snapshot = Snapshot();
        int? year = args.TryGetProperty("year", out var y) ? y.GetInt32() : null;
        if (year is not null)
        {
            if (view.Slug is not ("improvement" or "bortz-improvement") || year < 1900 || year > Today.Year)
                throw new PluginInputException("Year is available only for improvement views through the current year.");
            var copy = snapshot.Source.DeepClone().AsArray();
            foreach (var a in copy.OfType<JsonObject>())
                if (a["Biomarkers"] is JsonArray tests)
                    for (var i = tests.Count - 1; i >= 0; i--)
                        if (tests[i] is not JsonObject panel || LeaderboardFactsService.ResultDate(panel)?[..4] != year.ToString())
                            tests.RemoveAt(i);
            snapshot = new(copy, Today);
        }
        var (selection, source) = new PluginDirectory(snapshot).Select(args, view);
        var teams = selection.ByFlag;
        var rows = selection.Snapshot.Rows;
        var around = args.Optional("around");
        if (around != null)
        {
            if (teams || args.TryGetProperty("offset", out _))
                throw new PluginInputException("Look up an athlete without byFlag or offset.");
            var slug = new PluginAthleteQuery(around).Resolve(snapshot);
            var index = rows.TakeWhile(row => row.Slug != slug).Count();
            if (index == rows.Count)
                throw new PluginInputException("No current placement in this selection. Check the athlete, eligibility and filters.");
            offset = Math.Clamp(index - Size / 2, 0, Math.Max(0, rows.Count - Size));
            around = rows[index].RouteSlug;
        }
        return new("standings", selection.RailTitle, source,
            around, Today.ToString("yyyy-MM-dd"), year, args.Optional("region"),
            year.HasValue ? "Calendar-year comparison, latest versus worst eligible result" : "Current standings",
            teams ? FlagLeaderboard.Explanation(selection.View) : view.Rules,
            offset, teams ? selection.FlagTeams.Count : rows.Count,
            teams ? selection.FlagTeams.Skip(offset).Take(Size).Select(t => new FlagPlacement(
                t.Rank, t.Flag.Name, t.TotalAthletes, t.View, t.Score, Site + t.Flag.Path, t.Athletes.Select(Row)))
                : rows.Skip(offset).Take(Size).Select(Row));
    }

    internal static Placement Row(LeaderboardSnapshotRow row) =>
        new(row.Rank, PluginPrivacy.ForDisplay(row.DisplayName), row.RouteSlug, row.Flag, row.Track,
            row.EffectiveAgeReductionYears, row.MetricDecimals, Site + row.AthletePath);

    internal static RankPreview PreviewRank(PublicLeaderboardSnapshot field, string clock, double difference)
    {
        var pro = clock == "bortz";
        var candidates = field.Athletes.Select(a => CompetitionRanking.UltimateCandidate(a.Row.Slug, a.Stats)).ToArray();
        // Bracket every possible birthday using the website's own ordering.
        var preview = CompetitionRanking.CalculateHypotheticalDifference(candidates, difference, DateTime.MinValue, pro);
        var first = preview.Rank;
        var last = CompetitionRanking.CalculateHypotheticalDifference(candidates, difference, DateTime.MaxValue, pro).Rank;
        // Only a unique place has a single projected field. Prefer the website's
        // display names over the underlying names used to break ties.
        var projection = first != last ? null : preview with
        {
            Nearby = preview.Nearby.Select(r => r.IsHypothetical ? r : r with
            {
                Name = PluginPrivacy.ForDisplay(field.Athletes[r.Rank < first ? r.Rank - 1 : r.Rank - 2].Row.DisplayName) ?? ""
            }).ToArray()
        };
        var proCount = candidates.Count(c => c.HasBortz);
        var preceding = pro ? 0 : proCount;
        var ahead = first > preceding + 1 ? field.Athletes[first - 2] : null;
        return new("rank", "Hypothetical Ultimate rank", Board, clock, difference,
            first, last, field.Athletes.Count + 1, pro ? "Pro" : "Amateur",
            first - preceding, last - preceding, (pro ? proCount : candidates.Length - proCount) + 1,
            ahead == null ? null : Row(ahead.Row), ahead == null ? null : difference - ahead.Metric("ultimate"),
            "Pro precedes Amateur. Equal differences are ordered by age, then name.",
            pro ? PluginEntry.Pro : PluginEntry.Amateur,
            field.Athletes.Skip(Math.Clamp(first - 3, 0, Math.Max(0, field.Athletes.Count - 5))).Take(5).Select(a => Row(a.Row)),
            "Current places before insertion", projection);
    }

    private HighlightsResult Highlights(int days, int offset)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var names = athletes.GetEventFeedAthleteNames();
        var items = events.PublicFeed.Items
            .Where(e => e.Type is not (EventType.TestResultAccepted or EventType.SeasonFinalResult))
            .Where(e => e.OccurredAtUtc >= now.AddDays(-days) && e.OccurredAtUtc <= now)
            .OrderByDescending(e => e.OccurredAtUtc).ThenBy(e => e.Id, StringComparer.Ordinal)
            .Select(e => (Event: e, Text: EventFeedText.Describe(e, names)))
            .Where(x => !string.IsNullOrWhiteSpace(x.Text)).ToList();
        var rows = items.Skip(offset).Take(Size).Select(x =>
        {
            var slug = articles.SlugFor(x.Event.Id);
            var article = slug == null ? null : articles.Find(slug);
            return new CompetitionStory(x.Event.OccurredAtUtc, x.Event.Type.ToString(),
                PluginPrivacy.ForDisplay(article?.Title ?? x.Text), PluginPrivacy.ForDisplay(article?.Description),
                Site + (article?.Path ?? "/events"));
        });
        return new("highlights", "Highlights", Site + "/events", offset, items.Count, rows);
    }

    private static string Read(string suffix)
    {
        var assembly = typeof(PluginQueries).Assembly;
        using var reader = new StreamReader(assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith(suffix, StringComparison.Ordinal)))!);
        return reader.ReadToEnd();
    }

    private SeasonResult Season(int year, string? athlete, int offset)
    {
        var rows = new List<Finish>();
        if (year == 2025)
        {
            foreach (Match match in Regex.Matches(Read("LongevitySportHistory.md"),
                @"\| (\d+) \| \[([^\]]+)\]\(https://(?:www\.)?longevityworldcup\.com/athlete/([^)]+)\) \| ([-.\d]+) years \|"))
                rows.Add(new(int.Parse(match.Groups[1].Value), PluginPrivacy.ForDisplay(match.Groups[2].Value),
                    match.Groups[3].Value, double.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture), "PhenoAge"));
        }
        else if (year > 2025 && events.HasAnySeasonFinalResults(year))
        {
            foreach (var result in seasons.ReadFinalResults(year))
            {
                var slug = result.AthleteSlug;
                var profile = athletes.GetAthleteSnapshot(slug) ?? athletes.GetArchivedProfile(slug);
                var display = (profile?["DisplayName"] ?? profile?["Name"])?.ToString() ?? slug;
                rows.Add(new(result.Place, PluginPrivacy.ForDisplay(display), slug.Replace('_','-'), result.AgeDiff, result.ClockId));
            }
        }
        var published = rows.Count > 0;
        if (athlete != null)
        {
            var slug = new PluginAthleteQuery(athlete).Resolve(rows.Select(row =>
                new PluginAthleteQuery.Identity(AthleteSlug.Normalize(row.Slug), row.Name)));
            rows.RemoveAll(row => AthleteSlug.Normalize(row.Slug) != slug);
        }
        return new("season", !published ? "No published final results" : $"{year} final placements",
            Site + "/history", year, published, offset, rows.Count, rows.Skip(offset).Take(Size));
    }

    private static GuideResult Guide(string topic, int offset)
    {
        var (url, text) = topic switch
        {
            "rules" => ("/ruleset", Read("Ruleset.md")),
            "history" => ("/history", Read("LongevitySportHistory.md")),
            "rejuvenation-olympics" => ("/rejuvenation-olympics", string.Join("\n\n",
                Regex.Matches(Read("rejuvenation-olympics.html"), @"<(?:h[123]|p)\b[^>]*>(.*?)</(?:h[123]|p)>", RegexOptions.Singleline)
                    .Select(m => System.Net.WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]*>", ""))))),
            _ => ("/longevitymaxxing", "The first check-in is practice. Sleep, exercise, nutrition and vices each earn 0, 1 or 2 points. The latest 14 closed days count. Days close at noon UTC two calendar dates later. Equal scores share a rank. Participation continues after day 14.")
        };
        var sections = Regex.Split(text, @"\r?\n\s*\r?\n").Where(s => !s.StartsWith("![")).ToArray();
        return new(Site + url, sections.Length, sections.Skip(offset).Take(Size).Select(PluginPrivacy.ForDisplay));
    }

    private static ChallengeEntry ChallengeRow(LongevitymaxxingLeaderboardRow r) =>
        new(r.Rank, PluginPrivacy.ForDisplay(r.DisplayName), r.TotalPoints, r.CurrentStreak, r.CheckedInDays, r.Badges, r.ChallengeInactive);

    private ChallengeResult ChallengeBoard(int offset)
    {
        var state = challenge.GetPublicState();
        return new("challenge", state.ChallengeName, Challenge, state.ScoringWindow,
            offset, state.Leaderboard.Count, state.Leaderboard.Skip(offset).Take(Size).Select(ChallengeRow));
    }
}
