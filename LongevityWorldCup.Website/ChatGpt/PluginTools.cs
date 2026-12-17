using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using LongevityWorldCup.Website.Business;
using ModelContextProtocol.Protocol;

namespace LongevityWorldCup.Website.ChatGpt;

// One definition drives both the advertised schema and server-side validation.
internal sealed record PluginTool(string Name, Type Output, string Description, PluginTool.Field[] Fields, bool Card = false)
{
    internal sealed record Field(string Name, string Type, string Description, bool Required,
        int Limit = 200, string[]? Options = null)
    {
        public JsonObject Schema()
        {
            var schema = new JsonObject { ["type"] = Type, ["description"] = Description };
            if (Type == "string") schema["maxLength"] = Limit;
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
            "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out _),
            "number" => v.ValueKind == JsonValueKind.Number && double.IsFinite(v.GetDouble()),
            "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => false
        };
    }

    public const string Resource = "ui://longevity-world-cup/card-v2.html";
    public const string Mime = "text/html;profile=mcp-app";

    private static Field Text(string name, string help, bool required = true, int size = 120, params string[] choices)
        => new(name, "string", help, required, size, choices.Length > 0 ? choices : null);
    private static Field Int(string name, string help, bool required = true) => new(name, "integer", help, required);
    private static Field Toggle(string name, string help, bool required = true) => new(name, "boolean", help, required);
    private static readonly Field Page = Int("offset", "Zero-based offset, 10 results per page.", false);

    public static readonly IReadOnlyDictionary<string, PluginTool> All = Define().ToDictionary(t => t.Name);

    private static IEnumerable<PluginTool> Define()
    {
        yield return new("check_entry", typeof(EntryResult), "Which Longevity World Cup tracks can I enter? Check one draw against Amateur and Pro. " +
            "Use marker IDs only, never values or dates. Omit markers to explain how to apply. No submission.", [
            new("markers", "array", "Distinct marker IDs from ONE draw. RDW means RDW-CV. CRP includes hs-CRP. " +
                "Use the same differential IDs for percentages or counts with WBC. Do not infer results from a panel name.",
                false, Options: BiomarkerPanelRequirements.Bortz.Select(m => m.Id).ToArray()),
            Int("drawYear", "Optional four-digit year of that draw only. Omit if unknown.", false)], Card: true);
        yield return new("get_standings", typeof(StandingsResult), "Current LWC ranks by league, division, generation, flag or flag team. Excludes archives.", [
            Text("view", "League slug. Defaults to ultimate.", false, 40, Business.LeaderboardViewCatalog.Views.Select(v => v.Slug).ToArray()),
            Text("filters", "Comma-separated flag names, Women's, Men's, Open, Amateur, Professional, generation names or Prosperan.", false, 500),
            Text("region", "Optional geographic group of represented flags.", false, 10, "Europe"),
            Int("year", "For improvement views, compare only tests in this calendar year.", false),
            Text("around", "Center this leaderboard on a public athlete slug. Omit offset and byFlag.", false),
            Toggle("byFlag", "Compare top-three flag teams.", false), Page], Card: true);
        yield return new("find_athletes", typeof(SearchResult), "Search public athlete names and aliases, including unranked archives.",
            [Text("name", "Athlete name or part of it."), Page]);
        yield return new("compare_athletes", typeof(ComparisonResult), "Compare ranks, achievements, competition scores and dated clock history for one or two public athletes.",
            [Text("athlete", "Canonical athlete slug."), Text("opponent", "Second athlete slug.", false)], Card: true);
        yield return new("get_season", typeof(SeasonResult), "Read recorded final placements only. Live leaders are available in get_standings.",
            [Int("year", "Competition season year."), Text("athlete", "Optional canonical athlete slug to look up a finish.", false), Page], Card: true);
        yield return new("get_highlights", typeof(HighlightsResult), "Website-visible competition news and records, newest first. Excludes profile-only results.",
            [Int("days", "Look back 1 to 365 days. Default 7.", false), Page], Card: true);
        yield return new("get_guide", typeof(GuideResult), "Read World Cup rules, history, Rejuvenation Olympics transition or Challenge scoring.",
            [Text("topic", "Guide", true, 30, "rules", "history", "rejuvenation-olympics", "challenge"), Page]);
        yield return new("open_calculator", typeof(CalculatorResult), "Fallback only when local script execution is unavailable or requested. Score one de-identified draw privately in the card. No arguments.", [], Card: true);
        yield return new("preview_rank", typeof(RankPreview), "Preview Ultimate rank for a hypothetical result. Only send clock and signed difference, never a lab panel or birth date.",
            [Text("clock", "Competition clock.", true, 6, "pheno", "bortz"),
             new("difference", "number", "Biological minus chronological age in years, unrounded. Negative is younger.", true)], Card: true);
        yield return new("get_challenge", typeof(ChallengeResult), "Public Longevitymaxxing leaderboard and scoring window.", [Page], Card: true);
    }

    public bool Valid(JsonElement args) =>
        args.EnumerateObject().All(p => Fields.Any(f => f.Name == p.Name && f.Accepts(p.Value))) &&
        Fields.All(f => !f.Required || args.TryGetProperty(f.Name, out _));

    public Tool Describe()
    {
        var ui = new JsonObject();
        if (Card) ui["resourceUri"] = Resource;
        var schemes = new JsonArray(new JsonObject { ["type"] = "noauth" });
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
            Meta = new JsonObject { ["securitySchemes"] = schemes, ["ui"] = ui }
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
