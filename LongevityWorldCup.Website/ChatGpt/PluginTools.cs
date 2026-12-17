using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace LongevityWorldCup.Website.ChatGpt;

// The same definitions validate calls, advertise schemas and control which operations need a grant.
internal sealed record PluginTool(string Name, string Description, PluginTool.Field[] Fields,
    string? Scope = null, bool Card = false, bool Write = false, bool Destructive = false)
{
    internal sealed record Field(string Name, string Type, string Description, bool Required,
        int Limit = 200, string[]? Options = null)
    {
        public JsonObject Schema()
        {
            var schema = new JsonObject { ["type"] = Type, ["description"] = Description };
            if (Type == "string") schema["maxLength"] = Limit;
            if (Options != null) schema["enum"] = JsonSerializer.SerializeToNode(Options);
            return schema;
        }

        public bool Accepts(JsonElement v) => Type switch
        {
            "string" => v.ValueKind == JsonValueKind.String && v.GetString() is { } s &&
                (!Required || !string.IsNullOrWhiteSpace(s)) && s.Length <= Limit &&
                (Name == "ticket" || !PluginPrivacy.IsSensitive(s)) &&
                (Options is null || Options.Contains(s)),
            "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out _),
            "number" => v.ValueKind == JsonValueKind.Number && double.IsFinite(v.GetDouble()),
            "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => false
        };
    }

    public const string View = "participation";
    public const string Play = "play";
    public const string Manage = "preferences";
    public const string Profile = "profile_request";
    public static readonly string[] Scopes = [View, Play, Manage, Profile];
    public const string Resource = "ui://longevity-world-cup/card-v1.html";
    public const string Mime = "text/html;profile=mcp-app";

    private static Field Text(string name, string help, bool required = true, int size = 120, params string[] choices)
        => new(name, "string", help, required, size, choices.Length > 0 ? choices : null);
    private static Field Int(string name, string help, bool required = true) => new(name, "integer", help, required);
    private static Field Toggle(string name, string help, bool required = true) => new(name, "boolean", help, required);
    private static readonly Field Page = Int("offset", "Zero-based offset, 10 results per page.", false);
    private static readonly Field Day = Int("day", "Exact Challenge day shown by get_my_progress.");
    private static readonly Field Zone = Text("timeZone", "IANA time zone, for example Europe/Budapest.");
    private static readonly Field Parent = Text("participant", "Parent's public participant ID, or system post author ID.");
    private static readonly Field SystemPost = Text("systemPost", "System post ID for a welcome or announcement.", false);
    private static readonly Field Reply = Text("replyId", "Your reply ID.");
    private static readonly Field Body = Text("body", "Public reply text, without private or medical information.", true, 500);
    private static readonly Field Original = Text("original", "Exact prior text from the thread.", false, 2000);
    private static readonly Field Note = Text("note", "Public remarks. Empty text clears existing remarks. Omit to preserve.", false, 500);
    private static readonly Field Enabled = Toggle("enabled", "True to enable, false to stop.");
    private static readonly Field Ticket = Text("ticket", "Sealed, account-bound preview supplied to this card.", true, 24000);

    public static readonly IReadOnlyDictionary<string, PluginTool> All = Define().ToDictionary(t => t.Name);

    private static IEnumerable<PluginTool> Define()
    {
        yield return new("get_standings", "Current LWC ranks by league, division, generation, flag or flag team. Excludes archives.", [
            Text("view", "League slug. Defaults to ultimate.", false, 40, Business.LeaderboardViewCatalog.Views.Select(v => v.Slug).ToArray()),
            Text("filters", "Comma-separated flag names, Women's, Men's, Open, Amateur, Professional, generation names or Prosperan.", false, 500),
            Text("region", "Optional geographic group of represented flags.", false, 10, "Europe"),
            Int("year", "For improvement views, compare only tests in this calendar year.", false),
            Toggle("byFlag", "Compare top-three flag teams.", false), Page], Card: true);
        yield return new("find_athletes", "Search public athlete names and aliases, including unranked archives.",
            [Text("name", "Athlete name or part of it."), Page]);
        yield return new("compare_athletes", "Public ranks, achievements and dated clock histories for one or two athletes.",
            [Text("athlete", "Canonical athlete slug."), Text("opponent", "Second athlete slug.", false)], Card: true);
        yield return new("get_season", "Read recorded final placements only. Live leaders are available in get_standings.",
            [Int("year", "Competition season year."), Page], Card: true);
        yield return new("get_highlights", "Website-visible competition news and records, newest first. Excludes profile-only results.",
            [Int("days", "Look back 1 to 365 days. Default 7.", false), Page], Card: true);
        yield return new("get_guide", "Read World Cup rules, history, Rejuvenation Olympics transition or Challenge scoring.",
            [Text("topic", "Guide", true, 30, "rules", "history", "rejuvenation-olympics", "challenge"), Page]);
        yield return new("open_calculator", "Open a local pheno and bortz calculator. Enter de-identified numbers in the card only. Never pass labs or dates to a tool.", [], Card: true);
        yield return new("preview_rank", "Preview Ultimate rank for a hypothetical result. Only send clock and signed difference, never a lab panel or birth date.",
            [Text("clock", "Competition clock.", true, 6, "pheno", "bortz"),
             new("difference", "number", "Biological minus chronological age in years, unrounded. Negative is younger.", true)], Card: true);
        yield return new("get_challenge", "Public Longevitymaxxing leaderboard and scoring window.", [Page], Card: true);
        yield return new("get_discussions", "Recent public Challenge posts, public replies and thread IDs.", [Page], Card: true);
        yield return new("get_thread", "Open a public Challenge thread and replies.", [Parent, Day, SystemPost], Card: true);
        yield return new("get_my_progress", "Your eligible check-in dates, answers, streak, habit garden and reminder status.", [], View, true);

        foreach (var action in Actions())
        {
            yield return action;
            var verb = action.Name["preview_".Length..];
            var fields = new List<Field> { Ticket };
            if (verb == "join") fields.Add(Toggle("subscribe", "Also enroll in the World Cup newsletter."));
            if (verb == "guess") fields.Add(Int("guess", "Age entered by the human looking at the portrait."));
            yield return new("confirm_" + verb, "Apply the exact change shown on the signed card after its user confirms. " +
                action.Description, fields.ToArray(), action.Scope, Write: true, Destructive: verb is not "guess");
        }
    }

    private static IEnumerable<PluginTool> Actions()
    {
        PluginTool Preview(string action, string description, Field[] fields, string scope = Play) =>
            new("preview_" + action, "Show a confirmation card only. " + description, fields, scope, true);
        yield return Preview("join", "Join the Challenge publicly with daily reminders. The card offers optional newsletter enrollment.",
            [Text("displayName", "Public display name."), Zone]);
        yield return Preview("check_in", "Save or correct a day's four public habit answers and optional public remarks.",
            [Day, .. new[] { "sleep", "exercise", "nutrition", "vices" }.Select(n => Int(n, "0 No, 1 Somewhat, 2 Yes.")), Note]);
        yield return Preview("remarks", "Edit or clear your public remarks without changing scores or photos. Omit note to remove remarks.", [Day, Original, Note]);
        yield return Preview("reply", "Post a public reply to a Challenge thread.",
            [Parent, Day, SystemPost, Body, Text("replyTo", "Optional reply ID.", false)]);
        yield return Preview("edit_reply", "Replace the text of your public reply.", [Reply, Original with { Required = true }, Body]);
        yield return Preview("delete_reply", "Delete your reply including any attachments.", [Reply, Original with { Required = true }]);
        yield return Preview("time_zone", "Change your Challenge time zone.", [Zone], Manage);
        yield return Preview("reminders", "Enable or stop Challenge reminder emails.", [Enabled], Manage);
        yield return Preview("newsletter", "Subscribe or unsubscribe your connected email from the newsletter.", [Enabled], Manage);
        yield return Preview("profile_update", "Send your text-only athlete profile changes to LWC for human review. No immediate publication.",
            [Text("athlete", "Your canonical slug."), Text("displayName", "New public name.", false, 65),
             Text("why", "Public motivation.", false, 500), Text("personalLink", "Public HTTPS link.", false, 350),
             Text("flag", "Public flag.", false), Text("division", "Division.", false, 20, "Men's", "Women's", "Open")], Profile);
        yield return Preview("guess", "Play Guess My Age. Only the person viewing the portrait may supply a guess. Reveal after submission.",
            [Text("athlete", "Optional slug, otherwise choose a random athlete.", false)]);
    }

    public bool Valid(JsonElement args) =>
        args.EnumerateObject().All(p => Fields.Any(f => f.Name == p.Name && f.Accepts(p.Value))) &&
        Fields.All(f => !f.Required || args.TryGetProperty(f.Name, out _));

    public Tool Describe()
    {
        var ui = new JsonObject();
        if (Card) ui["resourceUri"] = Resource;
        if (Write) ui["visibility"] = new JsonArray("app");
        var schemes = Scope == null ? new JsonArray(new JsonObject { ["type"] = "noauth" })
            : new JsonArray(new JsonObject { ["type"] = "oauth2", ["scopes"] = new JsonArray(Scope) });
        return new Tool
        {
            Name = Name, Description = Description,
            InputSchema = JsonSerializer.SerializeToElement(new
            {
                type = "object", properties = Fields.ToDictionary(f => f.Name, f => f.Schema()),
                required = Fields.Where(f => f.Required).Select(f => f.Name), additionalProperties = false
            }),
            Annotations = new() { ReadOnlyHint = !Write, DestructiveHint = Destructive,
                OpenWorldHint = Name is "confirm_join" or "confirm_reply" or "confirm_profile_update" or "confirm_remarks" or "confirm_check_in" or "confirm_edit_reply" or "confirm_delete_reply",
                IdempotentHint = true },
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
