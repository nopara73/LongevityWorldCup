// The Ruleset names the boards and tools it governs. On the site, the one mention per rule
// that a reader wants to see at work leads there, wearing the emblem the board itself wears
// (league-icon-codes.json): the tracks, the generation leagues, the Ultimate League, the
// calculators and the registration steps. The words stay exactly as written; only links and
// emblems are added around them, and a mention this file no longer finds stays plain text.
internal static class RulesetDestinations
{
    private static string Emblem(string icon) =>
        $"<span class=\"rs-emblem\" aria-hidden=\"true\"><i class=\"fas {icon}\"></i></span>";

    // A track's clause hangs its board's emblem in the rail, where the clause's stop stood.
    private static string Track(string href, string icon, string term) =>
        $"<li class=\"rs-track\"><a class=\"rs-stop\" href=\"{href}\" tabindex=\"-1\" aria-hidden=\"true\">{Emblem(icon)}</a><strong><a href=\"{href}\">{term}</a></strong>:";

    // In running text a link keeps the page's own link style and at most a text-height icon.
    private static string Inline(string href, string icon, string words) =>
        $"<a href=\"{href}\"><i class=\"fas {icon} rs-inline-icon\" aria-hidden=\"true\"></i>{words}</a>";

    private static readonly (string Path, string Name, string Icon)[] Generations =
    [
        ("/league/silent-generation", "Silent Generation League", "fa-radio"),
        ("/league/baby-boomers", "Baby Boomers League", "fa-tv"),
        ("/league/gen-x", "Gen X League", "fa-desktop"),
        ("/league/millennials", "Millennials League", "fa-laptop"),
        ("/league/gen-z", "Gen Z League", "fa-mobile-screen-button"),
        ("/league/gen-alpha", "Gen Alpha League", "fa-rocket")
    ];

    private static readonly string GenerationBoards =
        "<span class=\"rs-boards\">" + string.Concat(Generations.Select(league =>
            $"<a class=\"rs-board rs-board--emblem\" href=\"{league.Path}\" aria-label=\"{league.Name}\">{Emblem(league.Icon)}</a>")) + "</span>";

    private static readonly (string Find, string Replace)[] Mentions =
    [
        // Tracks: each track opens its own board.
        ("<li><strong>Amateur</strong>: designed for accessibility.",
            $"{Track("/league/amateur", "fa-user-graduate", "Amateur")} designed for accessibility."),
        ("<li><strong>Pro</strong>: the flagship",
            $"{Track("/leaderboard?filters=professional", "fa-trophy", "Pro")} the flagship"),
        // Point system: the reader's generation league is one of these boards.
        ("still compete within your generation league.</li>",
            $"still compete within your generation league.{GenerationBoards}</li>"),
        // Prizes: the Ultimate League wears its current top three at text height (ruleset-figures.ts).
        ("athletes in the Ultimate League.</li>",
            "athletes in the <a class=\"rs-ultimate\" href=\"/leaderboard\"><span class=\"rs-podium\" aria-hidden=\"true\"></span>Ultimate League</a>.</li>"),
        ("<p>In the Ultimate League, Pro athletes",
            "<p>In the <a href=\"/leaderboard\">Ultimate League</a>, Pro athletes"),
        // Registration: the drawn steps start the game they describe.
        ("<a href=\"https://www.longevityworldcup.com/\">Longevity World Cup website</a>",
            "<a href=\"/play\">Longevity World Cup website</a>"),
        ("<figure class=\"ruleset-figure ruleset-figure--steps\" role=\"img\" aria-label=\"Start registration by selecting Play the game, then I'm new here\">",
            "<a class=\"rs-figure-link\" href=\"/play\"><figure class=\"ruleset-figure ruleset-figure--steps\" role=\"img\" aria-label=\"Start registration by selecting Play the game, then I'm new here\">"),
        // Clocks: the calculator and the Pro form are the site's own calculators.
        ("count, the calculator uses your white blood cell count",
            $"count, {Inline("/pheno-age", "fa-calculator", "the calculator")} uses your white blood cell count"),
        ("The Pro form also needs your white blood cell count",
            $"{Inline("/bortz-age", "fa-calculator", "The Pro form")} also needs your white blood cell count"),
        // The site's own pages stay on the site the reader is using.
        ("<a href=\"https://longevityworldcup.com/rejuvenation-olympics\">", "<a href=\"/rejuvenation-olympics\">"),
        ("<a href=\"https://www.longevityworldcup.com/select-athlete\">", "<a href=\"/select-athlete\">")
    ];

    public static string Link(string html)
    {
        foreach (var (find, replace) in Mentions)
        {
            var at = html.IndexOf(find, StringComparison.Ordinal);
            if (at < 0) continue;
            html = string.Concat(html.AsSpan(0, at), replace, html.AsSpan(at + find.Length));
        }

        // The registration figure closes inside its link.
        const string steps = "<a class=\"rs-figure-link\" href=\"/play\"><figure class=\"ruleset-figure ruleset-figure--steps\"";
        var start = html.IndexOf(steps, StringComparison.Ordinal);
        if (start >= 0)
        {
            var end = html.IndexOf("</figure>", start, StringComparison.Ordinal);
            if (end >= 0) html = html.Insert(end + "</figure>".Length, "</a>");
        }

        return html;
    }
}
