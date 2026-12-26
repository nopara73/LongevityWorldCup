using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using LongevityWorldCup.Website.Business;
using ModelContextProtocol.Protocol;

namespace LongevityWorldCup.Website.ChatGpt;

// One definition drives both the advertised schema and server-side validation.
internal sealed record PluginTool(string Name, Type Output, string Summary, PluginTool.Field[] Fields, bool Card = false)
{
    public string Description => Card
        ? "Shows a card. Use only for a requested result, never for background research. " + Summary
        : Summary;

    internal sealed record Field(string Name, string Type, string Description, bool Required,
        int Limit = 200, string[]? Options = null, int? Min = null, int? Max = null)
    {
        public JsonObject Schema()
        {
            var schema = new JsonObject { ["type"] = Type, ["description"] = Description };
            if (Type == "string")
            {
                schema["maxLength"] = Limit;
                if (Required) schema["minLength"] = 1;
            }
            if (Min.HasValue) schema["minimum"] = Min.Value;
            if (Max.HasValue) schema["maximum"] = Max.Value;
            if (Type == "array")
            {
                schema["items"] = new JsonObject { ["type"] = "string", ["enum"] = JsonSerializer.SerializeToNode(Options) };
                schema["uniqueItems"] = true;
                schema["maxItems"] = Options!.Length;
            }
            else if (Options != null) schema["enum"] = JsonSerializer.SerializeToNode(Options);
            return schema;
        }

        public bool Accepts(JsonElement v) => Type switch
        {
            "string" => v.ValueKind == JsonValueKind.String && v.GetString() is { } s &&
                (!Required || !string.IsNullOrWhiteSpace(s)) && s.Length <= Limit &&
                !PluginPrivacy.IsSensitive(s) &&
                (Options is null || Options.Contains(s)),
            "array" => v.ValueKind == JsonValueKind.Array && v.GetArrayLength() <= Options!.Length &&
                v.EnumerateArray().All(i => i.ValueKind == JsonValueKind.String && Options.Contains(i.GetString())) &&
                v.EnumerateArray().Select(i => i.GetString()).Distinct().Count() == v.GetArrayLength(),
            "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) && InRange(i),
            "number" => v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) && InRange(d),
            "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => false
        };

        private bool InRange(double value) => (!Min.HasValue || value >= Min) && (!Max.HasValue || value <= Max);

        public string Hint => Options is { Length: <= 8 } ? $"Choose from {string.Join(", ", Options)}."
            : Min.HasValue && Max.HasValue ? $"Use {(Type == "integer" ? "an integer" : "a number")} from {Min} to {Max} inclusive."
            : Description;
    }

    public const string Resource = "ui://longevity-world-cup/card-v7.html";
    public const string PreviousResource = "ui://longevity-world-cup/card-v6.html";
    public const string Mime = "text/html;profile=mcp-app";

    private static Field Text(string name, string help, bool required = true, int size = 120, params string[] choices)
        => new(name, "string", help, required, size, choices.Length > 0 ? choices : null);
    private static Field Int(string name, string help, bool required = true, int? min = null, int? max = null)
        => new(name, "integer", help, required, Min: min, Max: max);
    private static Field Toggle(string name, string help, bool required = true) => new(name, "boolean", help, required);
    private static readonly Field Page = Int("offset", $"Zero-based offset, {PluginQueries.Size} results per page.", false, 0, 100000);
    private static readonly Field Filters = Text("filters", "Comma-separated represented flags, divisions, generations, Pro, Amateur or Prosperan. Choices within a category combine. Different categories narrow the field.", false, 500);
    private static readonly Field Region = Text("region", "Geographic group of represented flags.", false, 10, "Europe");
    private static readonly Field View = Text("view", "League slug. Defaults to ultimate. Filters must respect the chosen league.", false, 40,
        LeaderboardViewCatalog.Views.Select(v => v.Slug).ToArray());
    private static readonly Field Year = Int("year", "Only for improvement views. Restrict tests to one calendar year from 1900 through the current year.", false, 1900);
    private static readonly Field[] LeagueSelection = [View, Filters, Region, Year];
    private static readonly Field Flag = Text("flag", "Represented flag name or alias, for example USA.");
    private static readonly Field[] TeamSelection = [
        View with { Description = "One league slug. Omit to include all six flag competitions." },
        Filters with { Description = "Restrict the field by division, generation, track or Prosperan. Omit individual flags." }, Year];
    private const string AthleteName = "Public athlete slug or unique full name. Use find_athletes for partial or ambiguous names.";
    private static readonly Field Athlete = Text("athlete", AthleteName, false);

    public static readonly IReadOnlyDictionary<string, PluginTool> All = Define().ToDictionary(t => t.Name);

    private static IEnumerable<PluginTool> Define()
    {
        yield return new("check_entry", typeof(EntryResult), "Check a user's single draw against Amateur and Pro when they ask which tracks they can enter. " +
            "Use marker IDs only, never values or dates. Omit markers only for a requested entry checklist. For rules or examples use get_guide with topic markers. No submission.", [
            new("markers", "array", "Distinct marker IDs from ONE draw. RDW means RDW-CV. CRP includes hs-CRP. " +
                "Use the same differential IDs for percentages or counts with WBC. Do not infer results from a panel name.",
                false, Options: BiomarkerPanelRequirements.Bortz.Select(m => m.Id).ToArray()),
            Int("drawYear", "Year of that draw from 1900 through the current year. Omit if unknown.", false, 1900)], Card: true);
        yield return new("get_standings", typeof(StandingsResult), "Get live league standings for athletes or flag teams. Filter by division, generation, track, flag or region, or center on one athlete. Excludes archives and finalized season results.", [
            .. LeagueSelection,
            Text("around", "Center on a public athlete slug or unique full name. Omit offset and byFlag.", false),
            Toggle("byFlag", "Compare top-three flag teams. Omit region and individual flags.", false),
            Text("teamStatus", "Only with byFlag. Filter by qualification or by how many more scorers are needed. Qualification counts cover the full field.",
                false, 10, "ranked", "incomplete", "oneShort", "twoShort"), Page], Card: true);
        yield return new("get_rank_target", typeof(RankTarget), "Get the score at a specific place in a current league and the gap for an optional athlete. An unfilled place has no cutoff. Equal scores still use league tiebreakers.", [
            Int("place", "Last place in the target group. Use 1 for the lead, 3 for the podium or 10 for the top ten.", min: 1),
            Athlete, .. LeagueSelection]);
        yield return new("find_athletes", typeof(SearchResult), "Search public LWC profiles by full or partial name or alias. Returns matching names, slugs and current ranks. Archived profiles have no current rank.",
            [Text("name", "Full or partial name, in any word order. Accents are optional."), Page]);
        yield return new("list_flags", typeof(FlagList), "Which flags can I represent? Browse LWC's selectable flags and check field sizes. A selectable flag may have no athletes.",
            [Text("search", "All or part of a flag name or alias.", false, 70),
             Toggle("representedOnly", "Only flags with active competitors, including legacy teams.", false), Page]);
        yield return new("list_divisions", typeof(DivisionList), "List the entry divisions, their field sizes and league links.", []);
        yield return new("list_leagues", typeof(LeagueList), "List public LWC leagues with their slugs, scoring rules, current leaders and field sizes. Use the slug to request standings for a league.", []);
        yield return new("get_flag_team", typeof(TeamResult), "Get one flag team's league results, eligible athlete counts and the athletes contributing to each total. Incomplete teams have no rank.",
            [Flag, .. TeamSelection], Card: true);
        yield return new("compare_flags", typeof(FlagComparison), "Compare two flag teams across competitions. Returns ranks, qualification, who's ahead and gaps in places and years when comparable. Use get_flag_team for individual scorers.",
            [Flag, Text("opponent", "Another represented flag name or alias."), .. TeamSelection], Card: true);
        yield return new("list_athletes", typeof(Roster), "Browse the public athlete roster by status or filter. Sort by activity, badges, clock results or pace. Each active athlete keeps their current Ultimate rank.",
            [Text("status", "Defaults to active. Archived profiles have no rank and use name order only.", false, 10, "active", "new", "archived"),
             Filters, Region, Text("sort", "Website sort key. Default name. Use pace for bortz pace.", false, 30,
                 PluginDirectory.Sorts), Text("direction", "Override the website's default for this column.", false, 4, "asc", "desc"), Page], Card: true);
        yield return new("get_field_summary", typeof(FieldSummary), "How many competitors are in a cohort? Counts by track, division, generation and flag for the active field.", [Filters, Region]);
        yield return new("get_rank_changes", typeof(MovementResult), "Who moved up or down in Ultimate? Compare a saved placement with today's rank. Positive places gained means a climb. For clock improvement use get_standings.",
            [Text("period", "Saved Ultimate placement to compare. Defaults to month.", false, 5, "day", "week", "month", "year"),
             Text("direction", "All known changes or only climbs or falls. Omit for a specific athlete.", false, 5, "all", "up", "down"),
             Athlete, Page], Card: true);
        yield return new("list_badges", typeof(BadgeList), "Discover awarded badge labels and the number of current athletes holding each.",
            [Text("search", "Optional part of a badge label.", false, 80), Page]);
        yield return new("get_badge_holders", typeof(HolderList), "Which active athletes hold this badge? Filter by the badge's league or place.",
            [Text("label", "Exact badge label from list_badges."), Text("league", "League category or value.", false),
             Int("place", "Positive placement on this badge.", false, 1), Page], Card: true);
        yield return new("compare_athletes", typeof(ComparisonResult), "Get one or two public athletes' league ranks, badges and dated clock scores by name or slug. For two athletes, compare shared leagues. A track advantage has no gap in years.",
            [Text("athlete", AthleteName), Text("opponent", "Second athlete's slug or unique full name.", false)], Card: true);
        yield return new("get_season", typeof(SeasonResult), "Look up published final placements for one competition year, optionally for a single athlete. Returns an unpublished status if that season has no final results.",
            [Int("year", "Competition season year."), Text("athlete", "Athlete slug or full name as recorded in the season.", false), Page], Card: true);
        yield return new("get_highlights", typeof(HighlightsResult), "Website-visible competition news and records, newest first. Excludes profile-only results.",
            [Int("days", "Look back 1 to 365 days. Default 7.", false, 1, 365), Page], Card: true);
        yield return new("list_events", typeof(EventList), "List public competition events by year, event type or athlete. Only individual athlete timelines include accepted test announcements. For recent shared news use get_highlights.",
            [Int("year", "UTC Event year through the current year, which may differ from the test year.", false, 1900),
             Text("type", "Optional LWC Event type.", false, 48, Enum.GetNames<EventType>()), Athlete, Page], Card: true);
        yield return new("get_guide", typeof(GuideResult), "Read World Cup facts without a card. Use markers for Amateur and Pro marker names, IDs and counts, including when fact-checking examples or writing. No individual assessment. Also covers rules, history, Rejuvenation Olympics and Challenge scoring.",
            [Text("topic", "Guide", true, 30, "markers", "rules", "history", "rejuvenation-olympics", "challenge"), Page]);
        yield return new("open_calculator", typeof(CalculatorResult), "Show a calculator card for entering a single draw locally when requested or when the packaged script is unavailable. Takes no arguments. The server receives no measurements.", [], Card: true);
        yield return new("get_proof_redaction_guide", typeof(CensorResult), "Get LWC proof redaction rules and a link to the on-device editor. Takes no arguments. The user marks and checks each page in the editor. This tool cannot receive, edit or submit files.", [], Card: true);
        yield return new("preview_rank", typeof(RankPreview), "Estimate a hypothetical place in Ultimate, track and clock league standings. Takes only a clock and an unrounded signed age difference. Exact ties return a range. No entry is submitted.",
            [Text("clock", "Competition clock.", true, 6, "pheno", "bortz"),
             new("difference", "number", "Biological minus chronological age in years, unrounded. Negative is younger.", true, Min: -300, Max: 300)], Card: true);
        yield return new("get_challenge", typeof(ChallengeResult), "Public Longevitymaxxing leaderboard and scoring window.", [Page], Card: true);
    }

    public string? ValidationError(JsonElement args)
    {
        // Echo only trusted schema fields. Even an unknown argument name can contain private data.
        if (args.EnumerateObject().Any(p => !Fields.Any(f => f.Name == p.Name)))
            return Fields.Length == 0 ? $"{Name} takes no arguments."
                : $"Use only {string.Join(", ", Fields.Select(f => f.Name))}. Leave out contact details, private links and lab values.";
        foreach (var field in Fields)
        {
            if (!args.TryGetProperty(field.Name, out var value))
            {
                if (field.Required) return $"Missing {field.Name}. {field.Description}";
                continue;
            }
            if (field.Accepts(value)) continue;
            return $"Invalid {field.Name}. {field.Hint}";
        }
        return null;
    }

    public Tool Describe()
    {
        var meta = new JsonObject { ["securitySchemes"] = new JsonArray(new JsonObject { ["type"] = "noauth" }) };
        if (Card) meta["ui"] = new JsonObject { ["resourceUri"] = Resource };
        return new Tool
        {
            Name = Name, Description = Description,
            InputSchema = JsonSerializer.SerializeToElement(new
            {
                type = "object", properties = Fields.ToDictionary(f => f.Name, f => f.Schema()),
                required = Fields.Where(f => f.Required).Select(f => f.Name), additionalProperties = false
            }),
            OutputSchema = JsonSerializer.SerializeToElement(JsonSerializerOptions.Web.GetJsonSchemaAsNode(Output,
                new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true })),
            Annotations = new() { ReadOnlyHint = true, DestructiveHint = false, OpenWorldHint = false, IdempotentHint = true },
            Meta = meta
        };
    }
}

internal static class PluginArguments
{
    public static string? Optional(this JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() : null;
    public static string Text(this JsonElement e, string name) => e.GetProperty(name).GetString()!;
    public static int Number(this JsonElement e, string name, int fallback = 0) => e.TryGetProperty(name, out var v) ? v.GetInt32() : fallback;
    public static bool Flag(this JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.GetBoolean();
}

internal class PluginInputException(string message) : Exception(message);
