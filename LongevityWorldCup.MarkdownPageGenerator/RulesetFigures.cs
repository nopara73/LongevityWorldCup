using System.Text.RegularExpressions;

// The Ruleset's diagrams are bitmaps in the Markdown, so that they also show on GitHub.
// On the site the same diagrams are drawn by the page itself: the words reflow on phones
// and follow the theme. A picture keeps its alt text as the figure's name, and a picture
// this file does not know stays a picture. The name already tells what the drawing shows,
// so the drawing itself is not read out again.
internal static partial class RulesetFigures
{
    public static string Draw(string html) => DiagramImage().Replace(html, image =>
        Figures.TryGetValue(image.Groups["id"].Value, out var figure)
            ? $"<figure class=\"ruleset-figure ruleset-figure--{figure.Kind}\" role=\"img\" aria-label=\"{image.Groups["alt"].Value}\">\n<div class=\"rf-drawing\" aria-hidden=\"true\">\n{figure.Html}\n</div>\n</figure>"
            : image.Value);

    private sealed record Figure(string Kind, string Html);

    private const string BitcoinGlyph = "M20.5 18h5.5a3 3 0 0 1 0 6h-5.5zm0 6h6.3a3 3 0 0 1 0 6h-6.3zM22.5 15.5V18M25.5 15.5V18M22.5 30v2.5M25.5 30v2.5";
    private const string WalletBody = "M15.5 21H10a3 3 0 0 0-3 3v16a3 3 0 0 0 3 3h28a3 3 0 0 0 3-3V24a3 3 0 0 0-3-3h-5.5M41 28h-7a4 4 0 0 0 0 8h7M34 32h.01";

    // One stroke, one grid. The donation share is drawn to scale: a tenth of the circle is cut out.
    private static readonly Dictionary<string, string> Icons = new(StringComparer.Ordinal)
    {
        ["season"] = "<path d=\"M11 11H9a3 3 0 0 0-3 3v25a3 3 0 0 0 3 3h30a3 3 0 0 0 3-3V14a3 3 0 0 0-3-3h-2M20 11h8M15.5 5v9.5M32.5 5v9.5\"/><circle cx=\"24\" cy=\"27.5\" r=\"5\"/><path d=\"M24 17.5v2M24 35.5v2M14 27.5h2M32 27.5h2M17 20.5l1.4 1.4M29.6 33.1l1.4 1.4M31 20.5l-1.4 1.4M18.4 33.1 17 34.5\"/>",
        ["globe"] = "<path d=\"M14.5 35a16 16 0 1 1 19 0M13 35h22l4 8H9zM13 39h22\"/><circle cx=\"24\" cy=\"18\" r=\"3.5\"/><circle cx=\"24\" cy=\"27.5\" r=\"6\"/><path class=\"rf-snow\" d=\"M15 19h.01M18 11.5h.01M30.5 12h.01M33 19.5h.01M16 27h.01M32.5 27h.01M24 8.5h.01\"/>",
        ["meter"] = "<path d=\"M15 5h18a4 4 0 0 1 4 4v15c0 7-3 12-8 14H19c-5-2-8-7-8-14V9a4 4 0 0 1 4-4z\"/><rect x=\"17\" y=\"11\" width=\"14\" height=\"13\" rx=\"2\"/><path d=\"M24 13.5c2 2.5 2.8 3.7 2.8 5a2.8 2.8 0 0 1-5.6 0c0-1.3.8-2.5 2.8-5zM17.5 29.5h3M27.5 29.5h3M21 38v6h6v-6M24 33.5v.01\"/>",
        ["checklist"] = "<path d=\"M7 8h20v26l-7 7H7zM27 34h-7v7M12 17l2.5 2.5 4-4.5M21 18h2.5M12 26l2.5 2.5 4-4.5M21 27h2.5\"/><path d=\"M33 7h6v25l-3 8-3-8zM33 14h6M39 11h3.5v10M36 40v3\"/>",
        ["donation"] = $"<circle cx=\"24\" cy=\"13\" r=\"9\"/><path transform=\"translate(5.3 -5.2) scale(.76)\" d=\"{BitcoinGlyph}\"/><path d=\"{WalletBody}\"/>",
        ["share"] = "<path d=\"M22.5 25.5V8.5a17 17 0 1 0 9.99 3.25z\"/><path d=\"M24.97 17.9V4.9a13 13 0 0 1 7.64 2.48z\"/>",
        ["costs"] = "<path d=\"M4 31h5v12H4zM9 33c4-2.5 8-2 11 1h6a2.5 2.5 0 0 1 0 5h-7M9 41h16l14-6.5a2.8 2.8 0 0 0-3-4.5l-8 4\"/><path d=\"M17 28V14h9v14M26 28V6l12-2v24M21.5 18.5v.01M21.5 23.5v.01M32 10.5v.01M32 16v.01M32 21.5v.01\"/>",
        ["bitcoin"] = $"<circle cx=\"24\" cy=\"24\" r=\"18\"/><path transform=\"translate(-9 -9.6) scale(1.4)\" d=\"{BitcoinGlyph}\"/>",
        ["payout"] = $"<circle cx=\"21\" cy=\"18\" r=\"12.5\"/><g transform=\"translate(-3 -6)\"><path d=\"{BitcoinGlyph}\"/></g><path d=\"M5 35l8 6 8-6 7 7h13M36 37l5 5-5 5\"/>",
        ["wallet"] = $"<circle cx=\"24\" cy=\"13\" r=\"9\"/><path d=\"M24 8.5v9M19.5 13h9\"/><path d=\"{WalletBody}\"/>",
        ["website"] = "<path d=\"M22 41H9a3 3 0 0 1-3-3V10a3 3 0 0 1 3-3h30a3 3 0 0 1 3 3v12M6 15h36M11 11h.01M15.5 11h.01M20 11h.01\"/><path d=\"M34 25l9 4.5v9.5l-9 4.5-9-4.5v-9.5zM25 29.5l9 4.5 9-4.5M34 34v9.5\"/>",
        ["clipboard"] = "<path d=\"M17 9h-4a3 3 0 0 0-3 3v27a3 3 0 0 0 3 3h22a3 3 0 0 0 3-3V12a3 3 0 0 0-3-3h-4M19 5h10a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H19a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zM16 22l3 3 5-5.5M28 23h5M16 33l3 3 5-5.5M28 34h5\"/>",
        ["face"] = "<path d=\"M18 43v-7h-4a3 3 0 0 1-3-3v-5H7.5l3.5-8C11 11 17.5 5 25.5 5S40 11.5 40 19c0 6-3 9-5 12v12\"/><path class=\"rf-snow\" d=\"M21 16h.01M27 13h.01M24 22h.01M31 19h.01M29 27h.01M20 28h.01M34 25h.01\"/>",
        ["inspect"] = "<path d=\"M22 43c-8 0-14-5.5-14-13C8 23 14 15 22 5c5 6.3 9 11.7 11.2 16.5\"/><path d=\"M15 33c1 2.5 3 4 6 4.5\"/><circle cx=\"33\" cy=\"31\" r=\"7\"/><path d=\"M38 36l6 6\"/>",
        ["report"] = "<path d=\"M11 4h18l9 9v31H11zM29 4v9h9M24.5 17v9M20 21.5h9M17 32h15M17 37.5h15\"/>",
        ["percent"] = "<circle cx=\"24\" cy=\"24\" r=\"18\"/><circle cx=\"18\" cy=\"18.5\" r=\"2.5\"/><circle cx=\"30\" cy=\"29.5\" r=\"2.5\"/><path d=\"M31 16 17 32\"/>",
        ["gauge"] = "<path d=\"M6 36a18 18 0 1 1 36 0zM24 36l7-11M12 34h1.5M15 25l1.2.9M24 20.5V22M34.5 34H36\"/>",
        ["flask"] = "<path d=\"M18 5h12M20 5v13L9 37a4 4 0 0 0 3.5 6h23a4 4 0 0 0 3.5-6L28 18V5M14 30h20M20 36h.01M28 35h.01\"/>",
        ["albumin"] = "<path d=\"M24 4c8 10 14 17 14 25a14 14 0 0 1-28 0c0-8 6-15 14-25z\"/><circle cx=\"19.5\" cy=\"25\" r=\"2\"/><circle cx=\"28.5\" cy=\"34\" r=\"2\"/><path d=\"M29 24 19 35\"/>",
        ["muscle"] = "<path d=\"M9 41V29c0-8 3-14 6-22l7 2-1 6-4 1c0 4 1 6 2 8 3-3 8-4 12-2 6 2 9 8 8 14-1 4-5 6-11 6-7 0-14-1-19-1zM19 24c-2 1-3.5 2.5-4 5M33 28c-2-2-5-2-7-1\"/>",
        ["drop"] = "<path d=\"M24 4c8 10 14 17 14 25a14 14 0 0 1-28 0c0-8 6-15 14-25zM16 31c.8 4 3 6 7 7\"/>",
        ["trophy"] = "<path d=\"M14 6h20v13a10 10 0 0 1-20 0zM14 10H7v4a7 7 0 0 0 7 7M34 10h7v4a7 7 0 0 1-7 7M24 29v7M16 42c0-4 3-6 8-6s8 2 8 6z\"/>",
        ["portrait"] = "<path d=\"M24 8c5 0 8 3.5 8 9s-3 11-8 11-8-5.5-8-11 3-9 8-9zM20 27v3.5c-6 1.5-11 4-12 10.5h32c-1-6.5-6-9-12-10.5V27\"/>"
    };

    private static readonly Dictionary<string, Figure> Figures = new(StringComparer.Ordinal)
    {
        ["337ab8a6-935b-4986-8e63-28aa6f494582"] = Duel(null,
            ("blue", "season", "Season Duration", "Defines competition cycle"),
            ("green", "globe", "Test Validity", "Specifies test acceptance")),
        ["968fc0b2-3389-40a3-93e9-4a415f565b11"] = Duel("How to optimize test submissions for LWC2025 ranking?",
            ("red", "meter", "Multiple Submissions", "Potentially higher ranking but increased cost and effort"),
            ("blue", "checklist", "Single Strategic Submission", "Cost-effective and manageable but may miss optimal results")),
        ["9a41f400-92a1-496d-8553-b727186580b2"] = Line("money", "LWC2025 Prize Money Distribution",
            ("blue", "donation", "Bitcoin Donations Received"),
            ("green", "share", "Donation Allocation"),
            ("red", "costs", "Organizational Costs Covered"),
            ("lime", "bitcoin", "Prize Money Pool Funded"),
            ("sky", "payout", "Payouts in January"),
            ("orange", "wallet", "Wallet Setup Assistance")),
        ["38c545e9-13e5-4ba2-b2e0-d52bbf149207"] = Line("steps", "Registration Process for Longevity World Cup",
            ("blue", "website", "Visit Website"),
            ("green", "clipboard", "Follow Instructions")),
        ["4770485d-440c-4ce6-be6a-b547798696c3"] = Map("Biomarkers for PhenoAge Calculation", "face",
            ("green", "meter", "Glucose", 2, ["Blood Sugar"]),
            ("lime", "inspect", "MCV", 5, ["Average Red Blood Cell Size"]),
            ("violet", "report", "CRP", 3, ["CRP", "hs-CRP"]),
            ("red", "percent", "Lymphocyte Percentage", 4, ["Lymphocyte %", "Absolute Lymphocyte Count"]),
            ("yellow", "gauge", "WBC Count", 8, ["WBC Count", "Leukocyte Count"]),
            ("sky", "flask", "ALP", 7, ["Alkaline Phosphatase", "Alk Phos"]),
            ("indigo", "albumin", "Albumin", 0, ["Serum Albumin"]),
            ("violet", "muscle", "Creatinine", 1, ["Serum Creatinine"]),
            ("pink", "drop", "RDW", 6, ["RDW-CV"])),
        ["a13ec2f2-346e-4024-aba5-dd32e807a34e"] = new("flow", $"""
            <div class="rf-flow">
            <span class="rf-flow-exit rf-flow-exit--first"></span><span class="rf-flow-exit rf-flow-exit--second"></span>
            <span class="rf-node"><span>Consider PhenoAge</span></span>
            <span class="rf-node rf-node--tie"><span>Is there a tie?</span></span>
            <span class="rf-node"><span>Consider Age</span></span>
            <span class="rf-node rf-node--tie"><span>Is there still a tie?</span></span>
            <span class="rf-node"><span>Alphabetical Order</span></span>
            <span class="rf-node rf-node--winner">{Icon("trophy")}<span>Declare Winner</span></span>
            </div>
            """),
        ["613afebb-4ec7-4b0d-a961-8a09e26391ab"] = new("portrait", $"""
            {Title("Profile Picture Compliance")}
            <div class="rf-portrait">
            <span class="rf-force rf-force--start"><span>Editing Freedom</span></span>
            <span class="rf-frame">{Icon("portrait")}</span>
            <span class="rf-force rf-force--end"><span>Personal Image</span></span>
            </div>
            """)
    };

    private static string Title(string? text) => text is null ? string.Empty : $"<div class=\"rf-title\">{text}</div>\n";

    private static string Icon(string name) => $"<svg viewBox=\"0 0 48 48\" aria-hidden=\"true\">{Icons[name]}</svg>";

    private static Figure Duel(
        string? title,
        (string Color, string Icon, string Name, string Note) left,
        (string Color, string Icon, string Name, string Note) right)
    {
        static string Side((string Color, string Icon, string Name, string Note) side, string place) => $"""
            <div class="rf-side rf-side--{place} rf-{side.Color}"><span class="rf-medal">{Icon(side.Icon)}</span><span class="rf-name">{side.Name}</span><span class="rf-note">{side.Note}</span></div>
            """;
        return new("duel", $"""
            {Title(title)}<div class="rf-duel">
            {Side(left, "start")}
            <div class="rf-versus"><span>VS</span></div>
            {Side(right, "end")}
            </div>
            """);
    }

    private static Figure Line(string kind, string title, params (string Color, string Icon, string Label)[] stops) => new(kind, $"""
        {Title(title)}<div class="rf-line" style="--rf-stops:{stops.Length}">
        <span class="rf-axis"></span>
        {string.Join("\n", stops.Select(stop => $"<div class=\"rf-stop rf-{stop.Color}\"><span class=\"rf-coin\">{Icon(stop.Icon)}</span><span class=\"rf-label\">{stop.Label}</span></div>"))}
        </div>
        """);

    private static Figure Map(string hub, string icon, params (string Color, string Icon, string Name, int Term, string[] Labels)[] leaves) => new("map", $"""
        <div class="rf-map">
        <div class="rf-hub">{Icon(icon)}<span>{hub}</span></div>
        {string.Join("\n", leaves.Select(leaf => $"<div class=\"rf-leaf rf-{leaf.Color}\" data-term=\"{leaf.Term}\"><span class=\"rf-chip\">{Icon(leaf.Icon)}<span>{leaf.Name}</span></span>{string.Concat(leaf.Labels.Select(label => $"<span class=\"rf-alias\">{label}</span>"))}</div>"))}
        </div>
        """);

    [GeneratedRegex("<p><img src=\"https://github\\.com/user-attachments/assets/(?<id>[0-9a-f-]+)\" alt=\"(?<alt>[^\"]*)\" /></p>")]
    private static partial Regex DiagramImage();
}
