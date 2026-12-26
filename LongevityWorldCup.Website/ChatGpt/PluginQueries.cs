using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed partial class PluginQueries(AthleteDataService athletes, SeasonFinalizerService seasons, EventDataService events,
    HighlightCatalog articles, LongevitymaxxingChallengeService challenge, TimeProvider clock)
{
    internal const string Board = Site + "/leaderboard" + Campaign;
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
            "get_rank_target" => Target(args),
            "list_flags" => Directory().ListFlags(args, offset),
            "list_divisions" => Directory().ListDivisions(),
            "list_leagues" => Directory().ListLeagues(),
            "get_flag_team" or "compare_flags" => FlagTeams(args),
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
            "get_proof_redaction_guide" => new CensorResult("censor", Site + "/plugin/censor",
                "Keep reports out of chat. Mark private details on your device. PDF suggestions can miss identifiers, so review every page before saving. Nothing is submitted.", ProofPrivacy.Shared),
            "open_calculator" => new CalculatorResult("calculator", PluginEntry.Amateur, PluginEntry.Pro,
                "Enter only de-identified values from a single draw in the local card. No files or personal details. " + PluginEntry.Next),
            "preview_rank" => PreviewRank(Snapshot(), args.Text("clock"), args.GetProperty("difference").GetDouble()),
            "get_challenge" => ChallengeBoard(offset),
            _ => throw new PluginInputException("Unknown lookup.")
        };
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
            "markers" => ("/ruleset", PluginEntry.MarkerGuide()),
            "rules" => ("/ruleset", Read("Ruleset.md")),
            "history" => ("/history", Read("LongevitySportHistory.md")),
            "rejuvenation-olympics" => ("/rejuvenation-olympics", string.Join("\n\n",
                Regex.Matches(Read("rejuvenation-olympics.html"), @"<(?:h[123]|p)\b[^>]*>(.*?)</(?:h[123]|p)>", RegexOptions.Singleline)
                    .Select(m => GuideText(m.Groups[1].Value)))),
            _ => ("/longevitymaxxing", "The first check-in is practice. Sleep, exercise, nutrition and vices each earn 0, 1 or 2 points. The latest 14 closed days count. Days close at noon UTC two calendar dates later. Equal scores share a rank. Participation continues after day 14.")
        };
        var sections = Regex.Split(text, @"\r?\n\s*\r?\n").Where(s => !s.StartsWith("![")).ToArray();
        return new(Site + url, sections.Length, sections.Skip(offset).Take(Size).Select(PluginPrivacy.ForDisplay));
    }

    private static string GuideText(string html)
    {
        var text = Regex.Replace(html, @"<br\b[^>]*>", " ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        text = System.Net.WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]*>", ""));
        return Regex.Replace(text.Replace("\u00ad", ""), @"\s+", " ").Trim();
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
