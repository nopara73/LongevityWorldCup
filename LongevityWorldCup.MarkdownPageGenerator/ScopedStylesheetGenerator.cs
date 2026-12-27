using System.Text.RegularExpressions;

internal static partial class ScopedStylesheetGenerator
{
    // The same dialog styles also appear on complete leaderboard pages. Build
    // scoped variants from those sources so embedded dialogs cannot restyle their
    // host page, and changes never need to be maintained in two copies.
    public static void Generate(string websiteRoot)
    {
        var cssRoot = Path.Combine(websiteRoot, "wwwroot", "css");
        var outputRoot = Path.Combine(cssRoot, "athlete-dialog");
        Directory.CreateDirectory(outputRoot);
        foreach (var name in new[] { "leaderboard-content", "guess-my-age", "age-visualization" })
        {
            var source = File.ReadAllText(Path.Combine(cssRoot, name + ".css"));
            // The board's shared portrait and athlete-name rules live in the podium sheet.
            if (name == "leaderboard-content")
                source = File.ReadAllText(Path.Combine(cssRoot, "leaderboard-podium.css")) + "\n" + source;

            var scoped = "@scope (#athleteDialogRuntime) {\n" + RootSelector().Replace(source, ":scope") + "}\n";
            File.WriteAllText(Path.Combine(outputRoot, name + ".css"), scoped);
        }

        // A profile's story uses the Highlights board inside its dialog. Scope the
        // board's sheet to that story so it cannot restyle the leaderboard around it.
        var story = File.ReadAllText(Path.Combine(cssRoot, "event-board.css")) + "\n"
            + File.ReadAllText(Path.Combine(cssRoot, "athlete-highlights.css"));
        File.WriteAllText(Path.Combine(outputRoot, "athlete-highlights.css"),
            "@scope (#athleteHighlights) {\n" + RootSelector().Replace(story, ":scope") + "}\n");
    }

    [GeneratedRegex(@":root\b", RegexOptions.IgnoreCase)]
    private static partial Regex RootSelector();
}
