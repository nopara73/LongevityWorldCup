using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.Primitives;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed class PluginQueries(AthleteDataService athletes, SeasonFinalizerService seasons, EventDataService events,
    HighlightCatalog articles, LongevitymaxxingChallengeService challenge, TimeProvider clock)
{
    private const string Board = Site + "/leaderboard";
    private const string Challenge = Site + "/longevitymaxxing";
    private const int Size = 10;
    private DateTime Today => clock.GetUtcNow().UtcDateTime.Date;
    private PublicLeaderboardSnapshot Snapshot() => new(athletes.GetAthletesSnapshot(), Today, athletes.GetArchivedProfiles());

    internal object Run(string name, JsonElement args)
    {
        int offset = args.Number("offset");
        if (offset is < 0 or > 100000) throw new PluginInputException("Invalid offset.");
        return name switch
        {
            "check_entry" => PluginEntry.Check(args, clock.GetUtcNow().UtcDateTime),
            "get_standings" => Standings(args, offset),
            "find_athletes" => Find(args.Text("name"), offset),
            "compare_athletes" => Compare(args.Text("athlete"), args.Optional("opponent")),
            "get_season" => Season(args.Number("year"), args.Optional("athlete"), offset),
            "get_highlights" => Highlights(args.Number("days", 7), offset),
            "get_guide" => Guide(args.Text("topic"), offset),
            "open_calculator" => new CalculatorResult("calculator", PluginEntry.Amateur, PluginEntry.Pro,
                "Enter only de-identified values from a single draw in the local card. No files or personal details."),
            "preview_rank" => PreviewRank(Snapshot(), args.Text("clock"), args.GetProperty("difference").GetDouble()),
            "get_challenge" => ChallengeBoard(offset),
            _ => throw new PluginInputException("Unknown lookup.")
        };
    }

    // A flag represents the team chosen by the athlete, never inferred residence or citizenship.
    private static readonly HashSet<string> Europe = new(
        ("Europe|European Union|Aland Islands|Albania|Andorra|Andalusia|Austria|Basque Country|Belarus|Belgium|Bosnia and Herzegovina|" +
        "Bulgaria|Catalonia|Croatia|Czech Republic|Czechia|Denmark|England|Estonia|Faroe Islands|Finland|France|Germany|Gibraltar|" +
        "Greece|Guernsey|Hungary|Iceland|Ireland|Isle of Man|Italy|Jersey|Kosovo|Latvia|Liechtenstein|Lithuania|Luxembourg|" +
        "Malta|Moldova|Monaco|Montenegro|Netherlands|North Macedonia|Northern Ireland|Norway|Poland|Portugal|Romania|Russia|" +
        "San Marino|Scotland|Serbia|Slovakia|Slovenia|Spain|Sweden|Switzerland|Ukraine|United Kingdom|Vatican City|Wales").Split('|'),
        StringComparer.OrdinalIgnoreCase);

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
        var flags = FlagRouteCatalog.BuildRoutes(snapshot.DistinctFlagNames()).Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var filters = (args.Optional("filters") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        for (int i = 0; i < filters.Count; i++)
            if (!PublicLeaderboardSnapshot.LeagueFilters.Values.Contains(filters[i], StringComparer.OrdinalIgnoreCase) &&
                FlagRouteCatalog.TryCreate(filters[i], out var route) && flags.Contains(route.Name))
                filters[i] = route.Name;
        if (PublicLeaderboardSnapshot.LeagueFilters.TryGetValue(view.Slug, out var filter)) filters.Add(filter);
        if (args.Optional("region") == "Europe")
        {
            if (filters.Any(flags.Contains)) throw new PluginInputException("Choose Europe or individual flags.");
            var included = flags.Where(Europe.Contains).ToList();
            if (included.Count == 0) throw new PluginInputException("No European flags in this field.");
            filters.AddRange(included);
        }
        bool teams = args.Flag("byFlag");
        if (filters.Any(f => !flags.Contains(f) && !PublicLeaderboardSnapshot.LeagueFilters.Values.Contains(f, StringComparer.OrdinalIgnoreCase))
            || (teams && filters.Any(flags.Contains)))
            throw new PluginInputException("Check the filter names. Flag teams compare the whole selected cohort.");
        var selection = snapshot.Select(view.HtmlPath, new QueryCollection(new Dictionary<string, StringValues>
        {
            ["filters"] = string.Join(',', filters.Select(Uri.EscapeDataString)), ["group"] = teams ? "flags" : ""
        }));
        var rows = selection.Snapshot.Rows;
        var around = args.Optional("around");
        if (around != null)
        {
            if (teams || args.TryGetProperty("offset", out _))
                throw new PluginInputException("Look up an athlete without byFlag or offset.");
            var slug = AthleteSlug.Normalize(around);
            var index = rows.TakeWhile(row => row.Slug != slug).Count();
            if (index == rows.Count)
                throw new PluginInputException("No current placement in this selection. Check the athlete, eligibility and filters.");
            offset = Math.Clamp(index - Size / 2, 0, Math.Max(0, rows.Count - Size));
            around = rows[index].RouteSlug;
        }
        var query = new List<KeyValuePair<string, string?>>();
        if (filters.Count > 0) query.Add(new("filters", string.Join(',', filters.Select(Uri.EscapeDataString))));
        if (teams) query.Add(new("group", "flags"));
        return new("standings", selection.RailTitle, Site + view.HtmlPath + QueryString.Create(query),
            around, Today.ToString("yyyy-MM-dd"), year, args.Optional("region"),
            year.HasValue ? "Calendar-year comparison, latest versus worst eligible result" : "Current standings",
            teams ? FlagLeaderboard.Explanation(selection.View) : view.Rules,
            offset, teams ? selection.FlagTeams.Count : rows.Count,
            teams ? selection.FlagTeams.Skip(offset).Take(Size).Select(t => (object)new
            {
                t.Rank, t.Flag.Name, t.TotalAthletes, t.View, score = t.Score, url = Site + t.Flag.Path,
                members = t.Athletes.Select(Row)
            }) : rows.Skip(offset).Take(Size).Select(Row));
    }

    private static Placement Row(LeaderboardSnapshotRow row) =>
        new(row.Rank, PluginPrivacy.ForDisplay(row.DisplayName), row.RouteSlug, row.Flag, row.Track,
            row.EffectiveAgeReductionYears, row.MetricDecimals, Site + row.AthletePath);

    private SearchResult Find(string search, int offset)
    {
        var snapshot = Snapshot();
        bool Match(string s) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(s.Replace('_',' ').Replace('-',' '),
            search.Trim().Replace('_',' ').Replace('-',' '), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        var results = snapshot.Athletes.Where(a => Match(a.Row.DisplayName) || Match(a.Row.Slug) || Match(a.Stats.Name))
            .Select(a => Row(a.Row))
            .Concat(snapshot.Archives.Where(a => Match(a.DisplayName) || Match(a.Slug) || Match(a.SearchAliases)).Select(Archive)).ToList();
        return new(Board, results.Count, results.Skip(offset).Take(Size));
    }

    private static object Archive(ArchivedProfile a) => new
    {
        name = PluginPrivacy.ForDisplay(a.DisplayName), slug = a.Slug.Replace('_','-'), archived = true, a.Ruling,
        url = Site + "/athlete/" + a.Slug.Replace('_','-')
    };

    private ComparisonResult Compare(string first, string? second)
    {
        var snapshot = Snapshot();
        object Detail(string slug)
        {
            slug = AthleteSlug.Normalize(slug);
            if (snapshot.Archives.FirstOrDefault(a => a.Slug == slug) is { } archive) return Archive(archive);
            var athlete = snapshot.Athletes.FirstOrDefault(a => a.Row.Slug == slug)
                ?? throw new PluginInputException("Unknown athlete. Use find_athletes and select a matching slug.");
            var tests = (athlete.Source["Biomarkers"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(panel => (Panel: panel, Date: LeaderboardFactsService.ResultDate(panel)))
                .Where(t => t.Date != null).OrderBy(t => t.Date).ToList();
            var announcements = events.GetPublicResultAnnouncements(slug, tests.Select(t => t.Date!), clock.GetUtcNow().UtcDateTime);
            static double? DisplayAge(double? value) => value is double n ? Math.Round(n, 1) : null;
            var history = tests.Select(t =>
            {
                var stats = PhenoStatsCalculator.Compute(new JsonObject
                {
                    ["DateOfBirth"] = athlete.Source["DateOfBirth"]?.DeepClone(),
                    ["Biomarkers"] = new JsonArray(t.Panel.DeepClone())
                }, Today);
                return new { t.Date, announced = announcements.TryGetValue(t.Date!, out var when) ? (DateTime?)when : null,
                    pheno = DisplayAge(stats.PhenoRankResult?.BiologicalAge), bortz = DisplayAge(stats.BortzRankResult?.BiologicalAge) };
            });
            return new
            {
                current = Row(athlete.Row), athlete.Row.Division, athlete.Row.Generation, history,
                bestDifference = new { pheno = athlete.Stats.PhenoRankResult?.AgeReduction, bortz = athlete.Stats.BortzRankResult?.AgeReduction },
                athlete.Stats.CrowdAge, athlete.Stats.CrowdCount,
                ranks = LeaderboardViewCatalog.Views.Select(v =>
                {
                    var result = snapshot.Select(v.HtmlPath, QueryCollection.Empty).Snapshot.Rows;
                    return new { league = v.Slug, title = v.Name, rank = result.FirstOrDefault(r => r.Slug == slug)?.Rank, total = result.Count };
                }).Where(v => v.rank.HasValue),
                badges = athlete.Source["Badges"]?.AsArray().OfType<JsonObject>().Select(b => new
                    { label = b["Label"], category = b["LeagueCategory"], league = b["LeagueValue"], place = b["Place"] })
            };
        }
        return new("comparison", Board, second == null ? [Detail(first)] : [Detail(first), Detail(second)]);
    }

    internal static RankPreview PreviewRank(PublicLeaderboardSnapshot field, string clock, double difference)
    {
        if (Math.Abs(difference) > 300) throw new PluginInputException("Check the age difference in years.");
        var pro = clock == "bortz";
        var candidates = field.Athletes.Select(a => new CompetitionRankCandidate(a.Row.Slug, a.Stats.Name,
            a.IsPro, a.Metric("ultimate") ?? 0, a.Stats.DobUtc!.Value)).ToArray();
        // Bracket every possible birthday using the website's own ordering.
        int Position(DateTime bound) => CompetitionRanking.CalculateHypotheticalDifference(candidates, difference, bound, pro).Rank;
        var first = Position(DateTime.MinValue);
        var last = Position(DateTime.MaxValue);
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
            "Current places before insertion");
    }

    private HighlightsResult Highlights(int days, int offset)
    {
        if (days is < 1 or > 365) throw new PluginInputException("Choose a window of 1 to 365 days.");
        var now = clock.GetUtcNow().UtcDateTime;
        var names = athletes.GetEventFeedAthleteNames();
        var items = events.GetFeedCandidates()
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
                @"\| (\d+) \| \[([^\]]+)\]\(https://(?:www\.)?longevityworldcup.com(/athlete/[^)]+)\) \| ([-.\d]+) years \|"))
                rows.Add(new(int.Parse(match.Groups[1].Value), PluginPrivacy.ForDisplay(match.Groups[2].Value),
                    Site + match.Groups[3].Value, double.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture), "PhenoAge"));
        }
        else if (year > 2025 && events.HasAnySeasonFinalResults(year))
        {
            foreach (var result in seasons.ReadFinalResults(year))
            {
                var slug = result.AthleteSlug;
                var profile = athletes.GetAthleteSnapshot(slug) ?? athletes.GetArchivedProfile(slug);
                var display = (profile?["DisplayName"] ?? profile?["Name"])?.ToString() ?? slug;
                rows.Add(new(result.Place, PluginPrivacy.ForDisplay(display), Site + "/athlete/" + slug.Replace('_','-'), result.AgeDiff, result.ClockId));
            }
        }
        var published = rows.Count > 0;
        if (athlete != null)
        {
            var slug = AthleteSlug.Normalize(athlete);
            rows.RemoveAll(row => AthleteSlug.Normalize(row.Url.Split('/').Last()) != slug);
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

    private static object ChallengeRow(LongevitymaxxingLeaderboardRow r) =>
        new { r.Rank, name = PluginPrivacy.ForDisplay(r.DisplayName), score = r.TotalPoints, r.CurrentStreak, r.CheckedInDays, r.Badges, resting = r.ChallengeInactive };

    private ChallengeResult ChallengeBoard(int offset)
    {
        var state = challenge.GetPublicState();
        return new("challenge", state.ChallengeName, Challenge, state.ScoringWindow,
            offset, state.Leaderboard.Count, state.Leaderboard.Skip(offset).Take(Size).Select(ChallengeRow));
    }
}
