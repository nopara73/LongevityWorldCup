using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;

var repoRoot = args.Length > 0
    ? Path.GetFullPath(args[0])
    : Directory.GetCurrentDirectory();
var websiteRoot = args.Length > 1
    ? Path.GetFullPath(args[1])
    : Path.Combine(repoRoot, "LongevityWorldCup.Website");

VersionedAssetReferences.Generate(websiteRoot);
ScopedStylesheetGenerator.Generate(websiteRoot);
ReadingFeel.Generate(websiteRoot);

var pages = new[]
{
    new DocumentationPage(
        Source: Path.Combine(repoRoot, "LongevityWorldCup.Documentation", "About.md"),
        Output: Path.Combine(websiteRoot, "wwwroot", "misc-pages", "about.html"),
        CanonicalPath: "/about",
        SourceUrl: "https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/About.md"),
    new DocumentationPage(
        Source: Path.Combine(repoRoot, "LongevityWorldCup.Documentation", "LongevitySportHistory.md"),
        Output: Path.Combine(websiteRoot, "wwwroot", "misc-pages", "history.html"),
        CanonicalPath: "/history",
        SourceUrl: "https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/LongevitySportHistory.md"),
    new DocumentationPage(
        Source: Path.Combine(repoRoot, "LongevityWorldCup.Documentation", "Ruleset.md"),
        Output: Path.Combine(websiteRoot, "wwwroot", "misc-pages", "ruleset.html"),
        CanonicalPath: "/ruleset",
        SourceUrl: "https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/Ruleset.md",
        Reference: true),
    new DocumentationPage(
        Source: Path.Combine(repoRoot, "LongevityWorldCup.Documentation", "PrivacyPolicy.md"),
        Output: Path.Combine(websiteRoot, "wwwroot", "privacy-policy.html"),
        CanonicalPath: "/privacy",
        SourceUrl: "https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/PrivacyPolicy.md")
};

var pipeline = new MarkdownPipelineBuilder()
    .UsePipeTables()
    .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
    .DisableHtml()
    .Build();

foreach (var page in pages)
{
    var markdown = await File.ReadAllTextAsync(page.Source);
    var title = ExtractTitle(markdown);
    var documentHtml = AddTableCellLabels(DocumentationLinks.OpenExternalLinksInNewTabs(RewriteWebsiteAssetImageSources(Markdown.ToHtml(markdown, pipeline))));
    if (page.CanonicalPath is "/about" or "/history")
    {
        // A discretionary break preserves the full title at enlarged text sizes.
        // Keep metadata, source Markdown, anchors and the accessible name verbatim.
        documentHtml = Regex.Replace(documentHtml, "<h1(?<attributes>[^>]*)>(?<title>.*?)</h1>", match =>
            $"<h1{match.Groups["attributes"].Value} aria-label=\"{WebUtility.HtmlEncode(title)}\">" +
            Regex.Replace(match.Groups["title"].Value, "[Ll]ongevity", word =>
                $"<span class=\"page-title-word\">{word.Value[..3]}&shy;gev&shy;ity</span>")
                .Replace("History", "His&shy;tory", StringComparison.Ordinal) + "</h1>");
    }
    var contentsHtml = BuildContentsNav(documentHtml, page.SourceUrl);
    documentHtml = BuildTimeline(documentHtml);
    if (page.Reference)
    {
        documentHtml = RulesetDestinations.Link(ReferencePage.BuildDocument(RulesetFigures.Draw(documentHtml)));
        contentsHtml = ReferencePage.BuildContents(contentsHtml, documentHtml);
    }
    else if (page.CanonicalPath is "/about" or "/privacy")
    {
        (documentHtml, contentsHtml) = BuildChapters(documentHtml, contentsHtml);
    }

    documentHtml = BuildCover(BuildNextSteps(documentHtml));
    if (page.CanonicalPath == "/about")
    {
        documentHtml = BuildAboutPictures(documentHtml);
    }

    var pageHtml = NormalizeGeneratedHtml(RenderPage(title, documentHtml, contentsHtml, page));

    Directory.CreateDirectory(Path.GetDirectoryName(page.Output)!);
    await File.WriteAllTextAsync(page.Output, pageHtml);
    Console.WriteLine($"Generated {Path.GetRelativePath(repoRoot, page.Output)} from {Path.GetRelativePath(repoRoot, page.Source)}");
}

static string ExtractTitle(string markdown)
{
    using var reader = new StringReader(markdown);
    while (reader.ReadLine() is { } line)
    {
        if (line.StartsWith("# ", StringComparison.Ordinal))
        {
            return line[2..].Trim();
        }
    }

    return "Documentation";
}

static string BuildContentsNav(string documentHtml, string sourceUrl)
{
    var matches = Regex.Matches(
        documentHtml,
        "<h(?<level>[23]) id=\"(?<id>[^\"]+)\">(?<text>.*?)</h[23]>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline);

    var links = matches
        .Select(match =>
        {
            var id = WebUtility.HtmlEncode(match.Groups["id"].Value);
            var level = WebUtility.HtmlEncode(match.Groups["level"].Value);
            var plainText = StripTags(WebUtility.HtmlDecode(match.Groups["text"].Value));
            if (level == "3" && TrySplitTimelineHeading(plainText, out var date, out var separator, out var title))
            {
                return $"            <a class=\"documentation-nav-level-3 documentation-nav-timeline\" href=\"#{id}\">{TimelineLabelHtml("documentation-nav-entry", date, separator, title)}</a>";
            }

            return $"            <a class=\"documentation-nav-level-{level}\" href=\"#{id}\">{WebUtility.HtmlEncode(plainText)}</a>";
        })
        .ToList();

    var source = WebUtility.HtmlEncode(sourceUrl);
    if (links.Count == 0)
    {
        return $"""
        <nav class="documentation-nav" aria-label="Document navigation">
            <button type="button" class="documentation-nav-toggle" onclick="this.setAttribute('aria-expanded', this.closest('nav').classList.toggle('is-open')); this.lastElementChild.textContent = this.getAttribute('aria-expanded') === 'true' ? '−' : '+';" aria-expanded="false" aria-controls="documentation-nav-links">
                <span class="documentation-nav-current">On this page</span><span class="documentation-nav-toggle-icon" aria-hidden="true">+</span>
            </button>
            <div class="documentation-nav-links" id="documentation-nav-links">
                <a class="documentation-source-link" href="{source}" target="_blank" rel="noopener">Source Markdown</a>
            </div>
        </nav>
""";
    }

    return $$"""
        <nav class="documentation-nav" aria-label="Document navigation">
            <button type="button" class="documentation-nav-toggle" onclick="this.setAttribute('aria-expanded', this.closest('nav').classList.toggle('is-open')); this.lastElementChild.textContent = this.getAttribute('aria-expanded') === 'true' ? '−' : '+';" aria-expanded="false" aria-controls="documentation-nav-links">
                <span class="documentation-nav-current">On this page</span><span class="documentation-nav-toggle-icon" aria-hidden="true">+</span>
            </button>
            <div class="documentation-nav-links" id="documentation-nav-links">
                <div class="documentation-nav-title">Contents</div>
{{string.Join(Environment.NewLine, links)}}
                <a class="documentation-source-link" href="{{source}}" target="_blank" rel="noopener">Source Markdown</a>
            </div>
        </nav>
""";
}

// A level-3 heading that starts with a year ("2026 January 15 - Season ended") is a
// timeline entry. Its date and title are set apart; the separator stays in the text so
// the heading reads, copies and links exactly as written.
static bool TrySplitTimelineHeading(string text, out string date, out string separator, out string title)
{
    var match = Regex.Match(text, "^(?<date>\\d{4}\\b[^-–]*?)(?<separator>\\s+[-–]\\s+)(?<title>\\S.*)$", RegexOptions.Singleline);
    date = match.Groups["date"].Value.Trim();
    separator = match.Groups["separator"].Value;
    title = match.Groups["title"].Value.Trim();
    return match.Success;
}

static string TimelineLabelHtml(string block, string date, string separator, string title)
{
    return $"<span class=\"{block}-date\">{WebUtility.HtmlEncode(date)}</span>"
        + $"<span class=\"documentation-timeline-separator\">{WebUtility.HtmlEncode(separator)}</span>"
        + $"<span class=\"{block}-title\">{WebUtility.HtmlEncode(title)}</span>";
}

// Each dated entry, with everything up to the next heading, becomes one section, and a
// run of them becomes one timeline. Pages without dated headings are left untouched.
static string BuildTimeline(string documentHtml)
{
    var headings = Regex.Matches(documentHtml, "<h(?<level>[23]) id=\"(?<id>[^\"]+)\">(?<text>.*?)</h[23]>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    if (headings.Count == 0)
    {
        return documentHtml;
    }

    var output = new StringBuilder();
    var position = 0;
    var inTimeline = false;
    for (var i = 0; i < headings.Count; i++)
    {
        var heading = headings[i];
        var end = i + 1 < headings.Count ? headings[i + 1].Index : documentHtml.Length;
        output.Append(documentHtml, position, heading.Index - position);

        var text = StripTags(WebUtility.HtmlDecode(heading.Groups["text"].Value));
        if (heading.Groups["level"].Value == "3" && !heading.Groups["text"].Value.Contains('<') && TrySplitTimelineHeading(text, out var date, out var separator, out var title))
        {
            if (!inTimeline)
            {
                output.Append("<div class=\"documentation-timeline\">\n");
                inTimeline = true;
            }

            var announced = date.Contains("announced", StringComparison.OrdinalIgnoreCase) ? " is-announced" : string.Empty;
            output.Append($"<section class=\"documentation-timeline-entry{announced}\">\n");
            output.Append($"<h3 id=\"{heading.Groups["id"].Value}\" class=\"documentation-timeline-heading\">{TimelineLabelHtml("documentation-timeline", date, separator, title)}</h3>");
            output.Append(documentHtml, heading.Index + heading.Length, end - heading.Index - heading.Length);
            output.Append("</section>\n");
        }
        else
        {
            if (inTimeline)
            {
                output.Append("</div>\n");
                inTimeline = false;
            }

            output.Append(documentHtml, heading.Index, end - heading.Index);
        }

        position = end;
    }

    if (inTimeline)
    {
        output.Append("</div>\n");
    }

    output.Append(documentHtml, position, documentHtml.Length - position);
    return output.ToString();
}

// The title and the paragraphs that introduce it open every page as one cover band.
static string BuildCover(string documentHtml)
{
    return Regex.Replace(
        documentHtml,
        "(?<title><h1\\b[^>]*>.*?</h1>)(?<lede>(?:\\s*<p><img\\b[^>]*></p>)?(?:\\s*<p(?:\\s[^>]*)?>(?:(?!<img\\b|</p>).)*</p>)*)",
        match => $"<div class=\"documentation-cover\">\n{match.Groups["title"].Value}{match.Groups["lede"].Value}\n</div>",
        RegexOptions.Singleline,
        TimeSpan.FromSeconds(1));
}

// About opens on its poster, so that picture loads first. The stadium scenes wait for
// the reader and take the width the screen needs.
static string BuildAboutPictures(string documentHtml)
{
    documentHtml = documentHtml.Replace(
        "<img src=\"/assets/content-images/play-athlete-placeholder.webp\"",
        "<img src=\"/assets/content-images/play-athlete-placeholder.webp\" width=\"1024\" height=\"1024\" fetchpriority=\"high\"",
        StringComparison.Ordinal);
    return Regex.Replace(
        documentHtml,
        "<img src=\"(?<scene>/assets/content-images/apply-[a-z]+)-1280\\.webp\"",
        match => $"<img src=\"{match.Groups["scene"].Value}-1280.webp\" srcset=\"{match.Groups["scene"].Value}-640.webp 640w, {match.Groups["scene"].Value}-1280.webp 1280w\" sizes=\"(max-width: 900px) 100vw, 880px\" width=\"1280\" height=\"427\" loading=\"lazy\"",
        RegexOptions.None,
        TimeSpan.FromSeconds(1));
}

// The closing section (next-step links, or the contact note) sits in its own band at
// the foot of the document.
static string BuildNextSteps(string documentHtml)
{
    if (documentHtml.Contains("<section class=\"ruleset-section ruleset-next\">", StringComparison.Ordinal))
    {
        return documentHtml.Replace(
            "<section class=\"ruleset-section ruleset-next\">",
            "<section class=\"ruleset-section ruleset-next documentation-next\">",
            StringComparison.Ordinal);
    }

    var heading = ClosingSectionIds
        .Select(id => $"<h2 id=\"{id}\">")
        .FirstOrDefault(candidate => documentHtml.Contains(candidate, StringComparison.Ordinal));
    var start = heading is null ? -1 : documentHtml.IndexOf(heading, StringComparison.Ordinal);
    if (heading is null || documentHtml.IndexOf("<h2", start + heading.Length, StringComparison.Ordinal) >= 0)
    {
        return documentHtml;
    }

    var rest = documentHtml[start..];
    var trailing = rest.Length - rest.TrimEnd().Length;
    return documentHtml[..start] + "<section class=\"documentation-next\">\n" + rest.TrimEnd() + "\n</section>" + rest[^trailing..];
}

// Narrative sections are numbered chapters, in the document and in the contents alike.
static (string Document, string Contents) BuildChapters(string documentHtml, string contentsHtml)
{
    var document = Regex.Replace(documentHtml, "<h2 id=\"(?<id>[^\"]+)\">(?<title>.*?)</h2>", match =>
    {
        var id = match.Groups["id"].Value;
        if (ClosingSectionIds.Contains(id))
        {
            return match.Value;
        }

        contentsHtml = contentsHtml.Replace(
            $"<a class=\"documentation-nav-level-2\" href=\"#{id}\">",
            $"<a class=\"documentation-nav-level-2 documentation-nav-chapter\" href=\"#{id}\">",
            StringComparison.Ordinal);
        return $"<h2 id=\"{id}\" class=\"documentation-chapter\"><span class=\"documentation-chapter-title\">{match.Groups["title"].Value}</span></h2>";
    }, RegexOptions.Singleline);

    return (document, contentsHtml);
}

static string StripTags(string value)
{
    return Regex.Replace(value, "<.*?>", string.Empty).Trim();
}

static string AddTableCellLabels(string html)
{
    return Regex.Replace(
        html,
        "<table>\\s*<thead>\\s*<tr>(?<header>.*?)</tr>\\s*</thead>\\s*<tbody>(?<body>.*?)</tbody>\\s*</table>",
        match =>
        {
            var headers = Regex.Matches(
                    match.Groups["header"].Value,
                    "<th>(?<text>.*?)</th>",
                    RegexOptions.IgnoreCase | RegexOptions.Singleline)
                .Select(header => StripTags(WebUtility.HtmlDecode(header.Groups["text"].Value)))
                .ToArray();

            if (headers.Length == 0)
            {
                return match.Value;
            }

            var body = Regex.Replace(
                match.Groups["body"].Value,
                "<tr>(?<row>.*?)</tr>",
                rowMatch =>
                {
                    var index = 0;
                    var rowHtml = Regex.Replace(
                        rowMatch.Groups["row"].Value,
                        "<td(?<attrs>[^>]*)>",
                        cellMatch =>
                        {
                            var attrs = cellMatch.Groups["attrs"].Value;
                            if (Regex.IsMatch(attrs, "\\sdata-label=", RegexOptions.IgnoreCase) || index >= headers.Length)
                            {
                                index++;
                                return cellMatch.Value;
                            }

                            var label = WebUtility.HtmlEncode(headers[index++]);
                            return $"<td{attrs} data-label=\"{label}\">";
                        },
                        RegexOptions.IgnoreCase | RegexOptions.Singleline);

                    return $"<tr>{rowHtml}</tr>";
                },
                RegexOptions.IgnoreCase | RegexOptions.Singleline);

            // Columns whose every value is a number (ranks, years) align to the right.
            var rows = Regex.Matches(body, "<tr>(?<row>.*?)</tr>", RegexOptions.Singleline)
                .Select(row => Regex.Matches(row.Groups["row"].Value, "<td[^>]*>(?<text>.*?)</td>", RegexOptions.Singleline)
                    .Select(cell => StripTags(WebUtility.HtmlDecode(cell.Groups["text"].Value)))
                    .ToArray())
                .ToArray();
            var numeric = Enumerable.Range(0, headers.Length)
                .Select(column => rows.Length > 0 && rows.All(row => column < row.Length && Regex.IsMatch(row[column], "^[-+−]?\\d[\\d.,]*(\\s+\\p{L}+)?$")))
                .ToArray();
            string MarkNumeric(string html, string tag) => Regex.Replace(html, $"<{tag}(?<attrs>[^>]*)>(?<rest>.*?)</{tag}>", cell =>
                {
                    var column = Regex.Matches(html[..cell.Index], $"<{tag}[\\s>]").Count;
                    return numeric.ElementAtOrDefault(column)
                        ? $"<{tag} class=\"is-numeric\"{cell.Groups["attrs"].Value}>{cell.Groups["rest"].Value}</{tag}>"
                        : cell.Value;
                }, RegexOptions.Singleline);
            var header = MarkNumeric(match.Groups["header"].Value, "th");
            body = Regex.Replace(body, "<tr>(?<row>.*?)</tr>", row => $"<tr>{MarkNumeric(row.Groups["row"].Value, "td")}</tr>", RegexOptions.Singleline);

            return $"<div class=\"documentation-table\">{Environment.NewLine}<table>{Environment.NewLine}<thead>{Environment.NewLine}<tr>{header}</tr>{Environment.NewLine}</thead>{Environment.NewLine}<tbody>{body}</tbody>{Environment.NewLine}</table>{Environment.NewLine}</div>";
        },
        RegexOptions.IgnoreCase | RegexOptions.Singleline);
}

static string RewriteWebsiteAssetImageSources(string html)
{
    return html.Replace(
        "src=\"../LongevityWorldCup.Website/wwwroot/",
        "src=\"/",
        StringComparison.Ordinal);
}

static string NormalizeGeneratedHtml(string html)
{
    var normalized = html.ReplaceLineEndings("\n");
    return normalized.EndsWith('\n') ? normalized : normalized + "\n";
}

static string RenderPage(string title, string documentHtml, string contentsHtml, DocumentationPage page)
{
    var encodedTitle = WebUtility.HtmlEncode(title);
    var canonicalPath = WebUtility.HtmlEncode(page.CanonicalPath);
    var sourceUrl = WebUtility.HtmlEncode(page.SourceUrl);
    var pageClass = WebUtility.HtmlEncode("documentation-page-" + page.CanonicalPath.Trim('/'));
    // Pages with a dated timeline load the living-timeline layer.
    var hasTimeline = documentHtml.Contains("class=\"documentation-timeline\"", StringComparison.Ordinal);
    var timelineStyle = hasTimeline ? "\n    <link rel=\"stylesheet\" href=\"{{ASSET_HISTORY_TIMELINE_CSS}}\">" : string.Empty;
    // Drawn diagrams bring their own look and motion.
    var hasFigures = documentHtml.Contains("class=\"ruleset-figure ", StringComparison.Ordinal);
    var figureStyle = hasFigures ? "\n    <link rel=\"stylesheet\" href=\"{{ASSET_RULESET_FIGURES_CSS}}\">" : string.Empty;
    var figureScript = hasFigures ? "\n    <script src=\"{{ASSET_RULESET_FIGURES_JS}}\" data-boards=\"{{RULESET_BOARDS}}\" defer></script>" : string.Empty;
    var timelineScript = hasTimeline ? "\n    <script src=\"{{ASSET_HISTORY_TIMELINE_JS}}\" defer></script>" : string.Empty;

    return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
    <title>{{encodedTitle}} | Longevity World Cup</title>
    <!--HEAD-->
    <script>document.documentElement.classList.add("documentation-js");</script>
    <link rel="alternate" type="text/markdown" title="Source Markdown" href="{{sourceUrl}}" />
    <style>
        /* About, History and the Ruleset share one long-form reading system: a
           contents rail beside one document card that opens on a cover band, runs
           through numbered chapters, and closes on a band of next-step tiles. */
        .documentation-page {
            box-sizing: border-box;
            display: grid;
            grid-template-columns: var(--lwc-aside) minmax(0, 1fr);
            gap: var(--lwc-grid-gap-lg);
            align-items: start;
            justify-content: stretch;
            max-width: calc(var(--lwc-container-page) + var(--lwc-gutter-start) + var(--lwc-gutter-end));
            margin: var(--lwc-page-top) auto var(--lwc-page-bottom-safe);
            padding: 0 var(--lwc-gutter-end) 0 var(--lwc-gutter-start);
        }

        /* Contents: one rail. Every section link sits on it, and it fills with
           the accent up to the section being read. */
        .documentation-nav {
            --documentation-nav-offset: 4.25rem;
            position: sticky;
            top: var(--documentation-nav-offset);
            display: grid;
            gap: 0;
            padding: 1rem 0.75rem 0.85rem;
            border: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            border-radius: var(--lwc-radius-lg, 8px);
            background: var(--lwc-surface, #ffffff);
            box-shadow: var(--lwc-shadow-sm, none);
            counter-reset: documentation-nav-chapter ruleset-nav-rule;
        }

        @media (min-width: 901px) {
            .documentation-nav {
                box-sizing: border-box;
                max-height: calc(100dvh - var(--documentation-nav-offset) - 1rem);
                overflow-y: auto;
                overscroll-behavior: contain;
                scroll-padding-block: var(--lwc-space-2);
                scrollbar-width: thin;
                scrollbar-color: var(--lwc-border-strong) transparent;
            }
        }

        .documentation-nav-title {
            margin: 0 0 0.6rem;
            padding: 0 0.6rem;
            color: var(--lwc-muted, #526373);
            font-size: var(--lwc-type-xs, 0.75rem);
            font-weight: 700;
            letter-spacing: 0.08em;
            line-height: 1.5;
            text-transform: uppercase;
        }

        .documentation-nav-toggle {
            display: none;
        }

        .documentation-nav-links {
            display: grid;
            gap: 0;
            min-width: 0;
        }

        .documentation-nav a {
            box-sizing: border-box;
            display: flex;
            align-items: center;
            gap: 0.6rem;
            min-height: 2.5rem;
            padding: 0.4rem 0.6rem;
            border-radius: var(--lwc-radius-sm);
            color: var(--lwc-ink, #334155);
            font-size: var(--lwc-type-sm);
            line-height: 1.4;
            text-decoration: none;
            transition: border-color var(--lwc-duration-fast, 0.15s) var(--lwc-ease, ease),
                background-color var(--lwc-duration-fast, 0.15s) var(--lwc-ease, ease);
        }

        .documentation-nav a[href^="#"] {
            border-left: 3px solid var(--lwc-border, #d7e0e6);
            border-radius: 0 var(--lwc-radius-sm) var(--lwc-radius-sm) 0;
        }

        /* Top-level entries keep one number column, so their titles line up
           whether or not the section is numbered. */
        .documentation-nav a.documentation-nav-level-2::before {
            content: "";
            flex: 0 0 auto;
            min-width: 1.45rem;
            color: var(--lwc-muted, #526373);
            font-family: Roboto, sans-serif;
            font-size: var(--lwc-type-xs, 0.75rem);
            font-weight: 700;
            font-variant-numeric: tabular-nums;
            letter-spacing: 0.02em;
        }

        .documentation-nav a.documentation-nav-chapter {
            counter-increment: documentation-nav-chapter;
        }

        .documentation-nav a.documentation-nav-chapter::before {
            content: counter(documentation-nav-chapter, decimal-leading-zero);
        }

        .documentation-nav .documentation-nav-level-3 {
            margin-left: 1.1rem;
            padding-left: 0.85rem;
            border-left-width: 2px;
            color: var(--lwc-muted, #506176);
        }

        .documentation-nav a[href^="#"]:has(~ a.is-active),
        .documentation-nav a[href^="#"].is-active {
            border-left-color: var(--lwc-accent, var(--primary-color));
        }

        .documentation-nav a.documentation-nav-level-2:has(~ a.is-active)::before,
        .documentation-nav a.documentation-nav-level-2.is-active::before {
            color: var(--lwc-accent-hover, #047888);
        }

        .documentation-nav a:hover,
        .documentation-nav a:focus-visible,
        .documentation-nav a.is-active {
            background: var(--lwc-accent-soft, rgba(0, 188, 212, 0.12));
            color: var(--lwc-accent-hover, #047888);
        }

        .documentation-nav a.is-active {
            font-weight: 700;
        }

        .documentation-nav a:focus-visible {
            outline: 2px solid var(--lwc-accent);
            outline-offset: -2px;
        }

        .documentation-nav .documentation-source-link {
            margin-top: 0.75rem;
            padding-top: 0.75rem;
            border-top: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            border-radius: 0;
            color: var(--lwc-accent, var(--primary-color));
            font-weight: 700;
        }

        .documentation-nav .documentation-source-link:hover,
        .documentation-nav .documentation-source-link:focus-visible {
            background: transparent;
            color: var(--lwc-accent-hover, #047888);
        }

        .documentation-nav a.documentation-nav-timeline {
            display: flex;
            flex-direction: column;
            align-items: flex-start;
            justify-content: center;
            gap: 0.05rem;
        }

        .documentation-nav-entry-date {
            color: var(--lwc-accent, var(--primary-color));
            font-size: var(--lwc-type-xs, 0.75rem);
            font-weight: 700;
            font-variant-numeric: tabular-nums;
            line-height: 1.3;
        }

        .documentation-nav a.is-active .documentation-nav-entry-date {
            color: inherit;
        }

        /* The document: one card with a shared measure and rhythm. */
        .documentation-document {
            --doc-pad: clamp(1.35rem, 3.4vw, 2.6rem);
            box-sizing: border-box;
            padding: var(--doc-pad);
            border: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.08));
            border-radius: var(--lwc-radius-lg, 8px);
            background: var(--lwc-surface, #ffffff);
            box-shadow: var(--lwc-shadow-sm, none);
            color: var(--lwc-ink, #233142);
            font-size: 1.0625rem;
            line-height: 1.72;
            overflow-wrap: break-word;
            counter-reset: documentation-chapter ruleset-rule;
        }

        .documentation-document h1,
        .documentation-document h2,
        .documentation-document h3,
        .documentation-document h4 {
            color: var(--lwc-ink, #1f2b3a);
            line-height: 1.18;
            letter-spacing: 0;
            text-align: left;
            text-shadow: none;
            overflow-wrap: break-word;
        }

        /* Cover band: the title with its accent stroke, then the lede. */
        .documentation-cover {
            margin: calc(-1 * var(--doc-pad)) calc(-1 * var(--doc-pad)) 0;
            padding: calc(var(--doc-pad) * 1.15) var(--doc-pad) var(--doc-pad);
            border-bottom: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            border-radius: calc(var(--lwc-radius-lg, 8px) - 1px) calc(var(--lwc-radius-lg, 8px) - 1px) 0 0;
            background: var(--lwc-surface-muted, #eef2f5);
            text-align: left;
        }

        .documentation-document h1 {
            margin: 0 0 1.35rem;
            padding: 0;
            border: 0;
            font-size: clamp(2.3rem, 5vw, 3.35rem);
            line-height: 1.06;
            overflow-wrap: anywhere;
        }

        .documentation-document h1::after {
            content: "";
            display: block;
            width: 3.5rem;
            height: 4px;
            margin-top: 1.1rem;
            border-radius: 2px;
            background: var(--lwc-accent, var(--primary-color));
        }

        .documentation-cover p {
            max-width: 38em;
            text-align: left;
            margin: 0 0 1rem;
            color: var(--lwc-ink, #233142);
            font-size: clamp(1.12rem, 1.6vw, 1.24rem);
            line-height: 1.6;
        }

        .documentation-cover > :last-child {
            margin-bottom: 0;
        }

        /* Sections: a hairline, then the heading. */
        .documentation-document h2 {
            margin: 3.25rem 0 1rem;
            padding-top: 1.6rem;
            border-top: 1px solid var(--lwc-border, rgba(0, 0, 0, 0.08));
            font-size: clamp(1.5rem, 2.6vw, 1.9rem);
        }

        .documentation-document .documentation-cover + h2,
        .documentation-cover + .ruleset-section > h2:first-child {
            margin-top: 2.4rem;
            padding-top: 0;
            border-top: 0;
        }

        .documentation-cover + .ruleset-section > h2:first-child {
            margin-top: 0;
        }

        .documentation-document h3 {
            margin: 2rem 0 0.6rem;
            font-size: clamp(1.2rem, 2vw, 1.38rem);
        }

        .documentation-document h4 {
            margin: 1.4rem 0 0.4rem;
            font-size: 1.08rem;
        }

        /* Numbered chapters and rules share one accent number tile. */
        .documentation-document :is(h2.documentation-chapter, .ruleset-rule > h2) {
            display: flex;
            flex-wrap: wrap;
            align-items: center;
            gap: 0.5rem 0.85rem;
        }

        .documentation-document h2.documentation-chapter {
            counter-increment: documentation-chapter;
        }

        /* The accent rule follows the final line of a wrapped title. */
        .documentation-chapter-title {
            flex: 1 1 min-content;
            min-width: 0;
            max-width: 100%;
            overflow: clip visible;
        }

        .documentation-chapter-title::after {
            content: "";
            display: inline-block;
            width: 100%;
            height: 2px;
            margin: 0 calc(1.15rem - 100%) 0 .85rem;
            vertical-align: middle;
            background: linear-gradient(90deg, var(--lwc-accent), transparent 26rem);
            opacity: .55;
        }

        .documentation-document :is(h2.documentation-chapter, .ruleset-rule > h2)::before {
            content: counter(documentation-chapter, decimal-leading-zero);
            display: inline-grid;
            flex: 0 0 auto;
            place-items: center;
            width: 2.6rem;
            height: 2.6rem;
            border-radius: var(--lwc-radius-md);
            background: var(--lwc-accent);
            color: var(--lwc-on-accent);
            font-family: Roboto, sans-serif;
            font-size: 0.95rem;
            font-weight: 700;
            letter-spacing: 0.02em;
            line-height: 1;
        }

        .documentation-document p,
        .documentation-document ul,
        .documentation-document ol {
            margin: 0 0 1.1rem;
        }

        .documentation-document strong {
            color: var(--lwc-ink, #1f2b3a);
        }

        .documentation-document a {
            color: var(--lwc-accent, var(--primary-color));
            font-weight: 600;
            text-decoration-color: color-mix(in srgb, currentColor 45%, transparent);
            text-decoration-thickness: 0.08em;
            text-underline-offset: 0.16em;
        }

        .documentation-document a:hover,
        .documentation-document a:focus-visible {
            color: var(--lwc-accent-hover, #008fa1);
            text-decoration-color: currentColor;
        }

        /* Lists read as clauses: square accent markers, sub-clauses on a rail. */
        .documentation-document ul:not(.ruleset-term-list, #where-to-go-next + ul) {
            padding-left: 0;
            list-style: none;
        }

        .documentation-document ul:not(.ruleset-term-list, #where-to-go-next + ul) > li {
            position: relative;
            margin: 0.7rem 0;
            padding-left: 1.55rem;
        }

        .documentation-document ul:not(.ruleset-term-list, #where-to-go-next + ul) > li::before {
            content: "";
            position: absolute;
            top: 0.66em;
            left: 0.2rem;
            width: 0.5rem;
            height: 0.5rem;
            border-radius: 2px;
            background: var(--lwc-accent);
        }

        .documentation-document li ul:not(.ruleset-term-list) {
            margin: 0.55rem 0 0.2rem;
            padding: 0.1rem 0 0.1rem 0.95rem;
            border-left: 2px solid var(--lwc-border);
        }

        .documentation-document li li:not(.ruleset-term-list > li) {
            margin: 0.5rem 0;
            padding-left: 1.2rem;
        }

        .documentation-document li li:not(.ruleset-term-list > li)::before {
            top: 0.7em;
            left: 0.1rem;
            width: 0.42rem;
            height: 0.42rem;
            border: 2px solid var(--lwc-accent);
            background: transparent;
            box-sizing: border-box;
        }

        .documentation-document ol {
            padding-left: 1.6rem;
        }

        .documentation-document ol > li {
            margin: 0.6rem 0;
            padding-left: 0.2rem;
        }

        .documentation-document ol > li::marker {
            color: var(--lwc-accent);
            font-weight: 700;
        }

        .documentation-document code {
            padding: 0.08em 0.4em;
            border: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            border-radius: var(--lwc-radius-sm);
            background: var(--lwc-surface-muted, #eef2f5);
            font-family: ui-monospace, "Cascadia Mono", Consolas, monospace;
            font-size: 0.88em;
            overflow-wrap: anywhere;
        }

        .documentation-document pre {
            margin: 1.25rem 0 1.5rem;
            padding: 1rem 1.15rem;
            border: 1px solid var(--lwc-border);
            border-radius: var(--lwc-radius-lg);
            background: var(--lwc-surface-muted);
            overflow-x: auto;
        }

        .documentation-document pre code {
            padding: 0;
            border: 0;
            background: transparent;
        }

        .documentation-document blockquote {
            margin: 1.5rem 0;
            padding: 0.9rem 1.15rem;
            border-left: 3px solid var(--lwc-accent);
            border-radius: 0 var(--lwc-radius-md) var(--lwc-radius-md) 0;
            background: var(--lwc-surface-muted);
            color: var(--lwc-ink);
        }

        .documentation-document blockquote > :last-child {
            margin-bottom: 0;
        }

        /* Pictures sit on a plate, so screenshots and diagrams read as one set
           in both themes. */
        .documentation-document p:has(> img) {
            display: grid;
            justify-items: center;
            gap: 0.75rem;
            margin: 1.75rem 0 2rem;
            padding: clamp(0.5rem, 1.4vw, 0.85rem);
            border: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.12));
            border-radius: var(--lwc-radius-lg, 8px);
            background: var(--lwc-surface-muted, rgba(248, 250, 252, 0.82));
        }

        .documentation-document img {
            box-sizing: border-box;
            display: block;
            max-width: 100%;
            max-height: 560px;
            max-height: min(560px, calc(100vh - 7rem));
            max-height: min(560px, calc(100svh - 7rem));
            width: auto;
            height: auto;
            object-fit: contain;
            margin: 0;
            border: 0;
            border-radius: var(--lwc-radius-md, 6px);
            box-shadow: none;
        }

        /* Tables: one framed sheet with a header band; number columns align right. */
        .documentation-table {
            margin: 1.5rem 0 1.85rem;
            border: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            border-radius: var(--lwc-radius-lg, 8px);
            background: var(--lwc-surface, #ffffff);
            overflow-x: auto;
            container: documentation-table / inline-size;
        }

        .documentation-document table {
            width: 100%;
            margin: 0;
            border-collapse: collapse;
            font-variant-numeric: tabular-nums;
            line-height: 1.45;
        }

        .documentation-document th,
        .documentation-document td {
            padding: 0.62rem 1rem;
            border-bottom: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            text-align: left;
            vertical-align: baseline;
            overflow-wrap: normal;
            word-break: normal;
        }

        .documentation-document th {
            background: var(--lwc-surface-muted);
            color: var(--lwc-muted, #526373);
            font-size: var(--lwc-type-xs, 0.75rem);
            font-weight: 700;
            letter-spacing: 0.08em;
            text-transform: uppercase;
            white-space: nowrap;
        }

        .documentation-document tbody tr:last-child td {
            border-bottom: 0;
        }

        .documentation-document tbody tr:hover {
            background: color-mix(in srgb, var(--lwc-accent-soft) 45%, transparent);
        }

        .documentation-document :is(th, td).is-numeric {
            width: 1%;
            text-align: right;
            white-space: nowrap;
        }

        .documentation-document td.is-numeric:first-child {
            color: var(--lwc-muted, #526373);
            font-weight: 700;
        }

        .documentation-document td:not(.is-numeric) {
            overflow-wrap: anywhere;
        }

        /* Closing band: the next-step tiles at the foot of every document. */
        .documentation-document .documentation-next {
            margin: 3.5rem calc(-1 * var(--doc-pad)) calc(-1 * var(--doc-pad));
            padding: 2rem var(--doc-pad) var(--doc-pad);
            border-top: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            border-radius: 0 0 calc(var(--lwc-radius-lg, 8px) - 1px) calc(var(--lwc-radius-lg, 8px) - 1px);
            background: var(--lwc-surface-muted, #eef2f5);
        }

        .documentation-document .documentation-next > h2 {
            margin: 0;
            padding: 0;
            border: 0;
        }

        .documentation-document .documentation-next > h2 + p {
            margin-top: 0.85rem;
        }

        .documentation-document .documentation-next > :last-child {
            margin-bottom: 0;
        }

        /* A short last row stretches to the full width instead of leaving an empty slot. */
        .documentation-page #where-to-go-next + ul {
            display: flex;
            flex-wrap: wrap;
            gap: 0.75rem;
            margin: 1.25rem 0 0;
            padding: 0;
            list-style: none;
        }

        .documentation-page #where-to-go-next + ul > li {
            position: relative;
            flex: 1 1 15rem;
            min-width: 0;
            margin: 0;
            padding: 1.1rem 3.75rem 1.15rem 1.15rem;
            border: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            border-radius: var(--lwc-radius-lg, 8px);
            background: var(--lwc-surface, #ffffff);
            color: var(--lwc-muted, #506176);
            font-size: 0.97rem;
            line-height: 1.5;
            transition: border-color var(--lwc-duration-fast, 0.15s) var(--lwc-ease, ease),
                box-shadow var(--lwc-duration-fast, 0.15s) var(--lwc-ease, ease);
        }

        .documentation-page #where-to-go-next + ul > li::before {
            content: "\2192" / "";
            position: absolute;
            top: 50%;
            right: 1rem;
            translate: 0 -50%;
            display: grid;
            place-items: center;
            width: 2rem;
            height: 2rem;
            border-radius: 50%;
            box-shadow: inset 0 0 0 1.5px color-mix(in srgb, var(--lwc-accent) 45%, var(--lwc-border));
            color: var(--lwc-accent, var(--primary-color));
            pointer-events: none;
        }

        .documentation-page #where-to-go-next + ul > li > a {
            border-radius: inherit;
            color: var(--lwc-ink);
            font-size: 1.12rem;
            font-weight: 700;
            text-decoration: none;
        }

        .documentation-page #where-to-go-next + ul > li > a::after {
            content: "";
            position: absolute;
            inset: -1px;
            border-radius: inherit;
        }

        .documentation-page #where-to-go-next + ul > li:hover,
        .documentation-page #where-to-go-next + ul > li:focus-within {
            border-color: var(--lwc-accent, var(--primary-color));
            box-shadow: var(--lwc-shadow-sm, none);
        }

        .documentation-page #where-to-go-next + ul > li > a:focus-visible {
            outline: none;
        }

        .documentation-page #where-to-go-next + ul > li > a:focus-visible::after {
            outline: 3px solid var(--lwc-accent-bright, #19c3d1);
            outline-offset: 2px;
        }

        /* About: pictures run edge to edge. Inside a chapter they are stadium scenes. */
        .documentation-page-about .documentation-document p:has(> img) {
            display: block;
            margin: 1.6rem calc(-1 * var(--doc-pad)) 1.75rem;
            padding: 0;
            border: 0;
            border-radius: 0;
            background: none;
        }

        .documentation-page-about .documentation-document p > img {
            width: 100%;
            max-width: none;
            max-height: none;
            height: auto;
            aspect-ratio: 3;
            border-radius: 0;
            object-fit: cover;
        }

        /* It opens on the champion's poster: the silhouette in its own light, with the
           title and the credit at its feet. The figure keeps its room above the title,
           so larger text makes the poster taller and never covers the face. */
        .documentation-page-about .documentation-cover {
            display: grid;
            grid-template-rows: 15.5rem auto auto;
            padding-top: 0;
        }

        .documentation-page-about .documentation-cover > p {
            grid-column: 1;
        }

        .documentation-page-about .documentation-cover > p:has(> img) {
            grid-area: 1 / 1 / 4;
            display: grid;
            max-width: none;
            margin-block: 0;
            border-radius: inherit;
            overflow: hidden;
            background: #15181b radial-gradient(ellipse 60% 75% at 50% 40%, #59524b, #34312e 55%, #15181b);
        }

        .documentation-page-about .documentation-cover > p > img {
            height: 28.5rem;
            margin-top: -2.25rem;
            aspect-ratio: auto;
            object-fit: contain;
            /* Its light melts into the poster's ground, and dims where the title stands. */
            -webkit-mask: radial-gradient(circle closest-side, #000 68%, transparent), linear-gradient(#000 46%, rgba(0, 0, 0, 0.25) 61%);
            -webkit-mask-composite: source-in;
            mask: radial-gradient(circle closest-side, #000 68%, transparent) intersect, linear-gradient(#000 46%, rgba(0, 0, 0, 0.25) 61%);
        }

        .documentation-page-about .documentation-cover > h1 {
            grid-area: 2 / 1;
            z-index: 1;
            margin-bottom: 1rem;
            color: #fff;
        }

        .documentation-page-about .documentation-cover > h1::after {
            background: var(--lwc-accent-bright, #19c3d1);
        }

        .documentation-page-about .documentation-cover > p:has(> img) + p {
            grid-row: 3;
            z-index: 1;
            max-width: none;
            margin-bottom: 1.5rem;
            color: rgba(255, 255, 255, 0.84);
            font-size: var(--lwc-type-sm, 0.875rem);
            line-height: 1.5;
        }

        .documentation-page-about .documentation-cover > p:has(> img) + p a {
            color: #fff;
        }

        .documentation-page-about .documentation-cover > p:has(> img) + p + p {
            margin-top: var(--doc-pad);
        }

        /* A phone on its side sees the title without scrolling. */
        @media (min-width: 601px) and (max-height: 500px) {
            .documentation-page-about .documentation-cover {
                grid-template-rows: 8.5rem auto auto;
            }

            .documentation-page-about .documentation-cover > p > img {
                height: 17rem;
                margin-top: -1.5rem;
            }
        }

        /* Paper and forced colours drop the poster's dark ground. */
        @media print, (forced-colors: active) {
            .documentation-page-about .documentation-cover > p:has(> img) {
                grid-row-end: 2;
            }

            .documentation-page-about .documentation-cover > :is(h1, p:has(> img) + p),
            .documentation-page-about .documentation-cover > p:has(> img) + p a {
                color: CanvasText;
            }
        }

        /* History: dated entries on a rail, one marker per entry, the date in a
           pill above a short title. Announced entries are hollow. */
        .documentation-timeline {
            --timeline-gutter: 1.9rem;
            --timeline-date-height: 1.45rem;
            position: relative;
            margin: 1.75rem 0 0;
            padding-left: var(--timeline-gutter);
        }

        .documentation-timeline::before {
            content: "";
            position: absolute;
            top: 0.55rem;
            bottom: 0.35rem;
            left: 0.4rem;
            width: 2px;
            border-radius: 1px;
            background: var(--lwc-border, #d7e0e6);
        }

        .documentation-timeline-entry {
            position: relative;
        }

        .documentation-timeline-entry + .documentation-timeline-entry {
            margin-top: 2.6rem;
        }

        .documentation-timeline-entry::before {
            content: "";
            position: absolute;
            top: calc(var(--timeline-date-height) / 2 - 0.4rem);
            left: calc(-1 * var(--timeline-gutter) + 1px);
            box-sizing: border-box;
            width: 0.8rem;
            height: 0.8rem;
            border: 2px solid var(--lwc-accent, var(--primary-color));
            border-radius: 50%;
            background: var(--lwc-accent, var(--primary-color));
            box-shadow: 0 0 0 4px var(--lwc-surface, #ffffff);
        }

        .documentation-timeline-entry.is-announced::before {
            background: var(--lwc-surface, #ffffff);
        }

        .documentation-document .documentation-timeline-heading {
            display: flex;
            flex-direction: column;
            align-items: flex-start;
            gap: 0.5rem;
            margin: 0 0 0.75rem;
        }

        .documentation-timeline-date {
            box-sizing: border-box;
            max-width: 100%;
            min-height: var(--timeline-date-height);
            padding: 0.2rem 0.65rem;
            border: 1px solid transparent;
            border-radius: var(--lwc-radius-pill, 999px);
            background: var(--lwc-accent-soft, rgba(0, 188, 212, 0.12));
            color: var(--lwc-accent-hover, #047888);
            font-size: 0.75rem;
            font-weight: 700;
            font-variant-numeric: tabular-nums;
            letter-spacing: 0.02em;
            line-height: 1.4;
        }

        .documentation-timeline-title {
            max-inline-size: 100%;
        }

        .documentation-timeline-entry.is-announced .documentation-timeline-date {
            border: 1px dashed var(--lwc-accent, var(--primary-color));
            background: transparent;
        }

        .documentation-timeline-separator {
            position: absolute;
            width: 1px;
            height: 1px;
            overflow: hidden;
            clip-path: inset(50%);
            white-space: nowrap;
        }

        .documentation-timeline-entry > p:has(> img) {
            margin: 1.25rem 0 1.5rem;
        }

        /* A sheet too narrow for its columns reads as compact two-line rows: the
           first value beside the rest, with the column headings left to assistive
           technology instead of repeated on every row. */
        @container documentation-table (max-width: 24rem) {
            .documentation-document .documentation-table thead {
                position: absolute;
                width: 1px;
                height: 1px;
                overflow: hidden;
                clip-path: inset(50%);
                white-space: nowrap;
            }

            .documentation-document .documentation-table thead :is(tr, th) {
                display: block;
                width: 1px;
                padding: 0;
            }

            .documentation-document .documentation-table table,
            .documentation-document .documentation-table tbody {
                display: block;
            }

            .documentation-document .documentation-table tbody tr {
                display: grid;
                grid-template-columns: auto minmax(0, 1fr);
                align-items: baseline;
                column-gap: 0.75rem;
                padding: 0.6rem 0.85rem;
                border-bottom: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
            }

            .documentation-document .documentation-table tbody tr:last-child {
                border-bottom: 0;
            }

            .documentation-document .documentation-table tbody td {
                display: block;
                grid-column: 2;
                width: auto;
                padding: 0;
                border: 0;
                text-align: left;
                white-space: normal;
                overflow-wrap: anywhere;
            }

            .documentation-document .documentation-table tbody td:first-child {
                grid-row: 1 / span 9;
                grid-column: 1;
                min-width: 1.5em;
                text-align: right;
            }

            .documentation-document .documentation-table tbody td:not(:first-child, :nth-child(2)) {
                color: var(--lwc-muted, #526373);
                font-size: var(--lwc-type-sm, 0.875rem);
            }
        }

        @media (max-width: 900px) {
            .documentation-page {
                display: block;
            }

            /* Phones and tablets: the contents fold into a bar above the document
               that stays under the site header while the document scrolls. Its
               header row names the section being read, and its bottom edge fills
               with the accent as the reader moves through the document. */
            .documentation-nav {
                position: static;
                display: block;
                margin: 0 0 1rem;
                padding: 0.35rem;
                box-shadow: none;
            }

            .documentation-nav:is(.is-enhanced, .documentation-js *) {
                position: relative;
                top: auto;
                z-index: 20;
                padding: 0;
                transition: box-shadow var(--lwc-duration-fast, 0.15s) var(--lwc-ease, ease);
            }

            .documentation-nav:is(.is-enhanced, .documentation-js *).is-stuck {
                box-shadow: var(--lwc-shadow-md, 0 10px 28px rgba(15, 23, 42, 0.1));
            }

            .documentation-nav:is(.is-enhanced, .documentation-js *) .documentation-nav-toggle {
                position: relative;
                overflow: hidden;
                border-radius: calc(var(--lwc-radius-lg, 8px) - 1px);
            }

            .documentation-nav:is(.is-enhanced, .documentation-js *).is-open .documentation-nav-toggle {
                border-radius: calc(var(--lwc-radius-lg, 8px) - 1px) calc(var(--lwc-radius-lg, 8px) - 1px) 0 0;
            }

            .documentation-nav:is(.is-enhanced, .documentation-js *) .documentation-nav-toggle::after {
                content: "";
                position: absolute;
                right: 0;
                bottom: 0;
                left: 0;
                height: 3px;
                background: var(--lwc-accent, var(--primary-color));
                transform: scaleX(var(--documentation-progress, 0));
                transform-origin: left center;
                pointer-events: none;
            }

            .documentation-nav-current {
                display: flex;
                align-items: center;
                gap: 0.65rem;
                min-width: 0;
            }

            .documentation-nav-current[data-number]::before {
                content: attr(data-number);
                box-sizing: border-box;
                display: inline-grid;
                flex: 0 0 auto;
                place-items: center;
                min-width: 1.85rem;
                height: 1.85rem;
                padding: 0 0.3rem;
                border-radius: var(--lwc-radius-sm, 4px);
                background: var(--lwc-accent, var(--primary-color));
                color: var(--lwc-on-accent, #ffffff);
                font-family: Roboto, sans-serif;
                font-size: var(--lwc-type-xs, 0.75rem);
                font-variant-numeric: tabular-nums;
                letter-spacing: 0.02em;
            }

            .documentation-nav-current-text {
                min-width: 0;
                overflow: hidden;
                text-overflow: ellipsis;
                white-space: nowrap;
            }

            .documentation-nav:is(.is-enhanced, .documentation-js *) .documentation-nav-toggle {
                box-sizing: border-box;
                display: flex;
                align-items: center;
                justify-content: space-between;
                gap: 0.75rem;
                width: 100%;
                min-height: 52px;
                padding: 0.65rem 0.75rem 0.65rem 1rem;
                border: 0;
                border-radius: 0;
                background: transparent;
                color: var(--lwc-ink, #334155);
                font: inherit;
                font-weight: 700;
                line-height: 1.25;
                text-align: left;
                cursor: pointer;
            }

            .documentation-nav-toggle:hover {
                background: var(--lwc-accent-soft, rgba(0, 188, 212, 0.12));
            }

            .documentation-nav-toggle:focus-visible {
                outline: 3px solid var(--lwc-accent-bright, #19c3d1);
                outline-offset: -3px;
            }

            .documentation-nav-toggle-icon {
                box-sizing: border-box;
                display: inline-grid;
                place-items: center;
                flex: 0 0 2rem;
                width: 2rem;
                height: 2rem;
                border: 1px solid var(--lwc-accent, var(--primary-color));
                border-radius: var(--lwc-radius-pill, 999px);
                color: var(--lwc-accent, var(--primary-color));
                font-size: 1.15rem;
                line-height: 1;
            }

            .documentation-nav.is-open .documentation-nav-toggle-icon {
                background: var(--lwc-accent, var(--primary-color));
                color: var(--lwc-on-accent, #ffffff);
            }

            .documentation-nav-links {
                max-height: var(--documentation-list-height, 65svh);
                overflow-y: auto;
                overscroll-behavior: contain;
            }

            /* The open list hangs below the bar instead of pushing the document down. */
            .documentation-nav:is(.is-enhanced, .documentation-js *) .documentation-nav-links {
                position: absolute;
                top: 100%;
                right: -1px;
                left: -1px;
                padding: 0.5rem 0.75rem 0.6rem;
                border: 1px solid var(--lwc-border, rgba(15, 23, 42, 0.1));
                border-radius: 0 0 var(--lwc-radius-lg, 8px) var(--lwc-radius-lg, 8px);
                background: var(--lwc-surface, #ffffff);
                box-shadow: var(--lwc-shadow-md, 0 10px 28px rgba(15, 23, 42, 0.1));
            }

            .documentation-nav:is(.is-enhanced, .documentation-js *).is-open {
                border-bottom-left-radius: 0;
                border-bottom-right-radius: 0;
            }

            .documentation-nav:is(.is-enhanced, .documentation-js *):not(.is-open) .documentation-nav-links {
                display: none;
            }

            .documentation-nav-title {
                display: none;
            }

            .documentation-nav a {
                width: 100%;
                max-width: 100%;
                min-height: 44px;
                white-space: normal;
                overflow-wrap: anywhere;
            }

            .documentation-nav .documentation-nav-level-3 {
                width: calc(100% - 1.1rem);
            }

            .documentation-nav .documentation-source-link {
                margin-top: 0.5rem;
                padding-top: 0.5rem;
            }
        }

        /* Only screens with room to spare keep the folded contents on screen;
           short landscape phones scroll it away with the cover. */
        @media (max-width: 900px) and (min-height: 500px) {
            .documentation-nav:is(.is-enhanced, .documentation-js *) {
                position: sticky;
                top: calc(var(--site-sticky-height, 0px) + 0.5rem);
            }

        }

        /* Reserve the bar for fragments and focused document controls, while
           the sticky toggle can use the space immediately below the header. */
        :root:has(.documentation-nav:is(.is-enhanced, .documentation-js *)) .documentation-document :is([id], a, button, input, select, textarea, summary, li) {
            scroll-margin-top: max(0px, calc(var(--documentation-anchor-offset, 0px) - max(3.25rem, var(--site-sticky-height, 0px))));
        }

        @media (max-width: 600px) {
            .documentation-page {
                padding-inline: max(min(var(--lwc-gutter), 5vw), env(safe-area-inset-left, 0px)) max(min(var(--lwc-gutter), 5vw), env(safe-area-inset-right, 0px));
            }

            .documentation-document {
                --doc-pad: min(1.1rem, 5.5vw);
                font-size: var(--lwc-type-body);
                line-height: 1.65;
            }

            .documentation-document :is(p, li) {
                line-height: 1.65;
            }

            .documentation-cover {
                padding-top: 1.5rem;
            }

            .documentation-document h2 {
                margin-top: 2.75rem;
                padding-top: 1.35rem;
                font-size: 1.45rem;
            }

            .documentation-document :is(h2.documentation-chapter, .ruleset-rule > h2) {
                gap: 0.5rem 0.7rem;
            }

            .documentation-document :is(h2.documentation-chapter, .ruleset-rule > h2)::before {
                width: 2.25rem;
                height: 2.25rem;
                font-size: 0.85rem;
            }

            .documentation-document p:has(> img) {
                margin: 1.35rem 0 1.6rem;
                padding: 0.4rem;
            }

            .documentation-page-about .documentation-document p:has(> img) {
                margin-inline: calc(-1 * var(--doc-pad));
            }

            .documentation-page-about .documentation-document p > img {
                aspect-ratio: 5 / 2;
            }

            .documentation-page-about .documentation-cover {
                grid-template-rows: 55vw auto auto;
            }

            .documentation-page-about .documentation-cover > p > img {
                height: 100vw;
                margin-top: -5vw;
            }

            .documentation-document .documentation-next {
                margin-top: 2.75rem;
                padding-top: 1.6rem;
            }

            .documentation-page #where-to-go-next + ul > li {
                padding: .8rem min(3rem, 44px) .85rem min(.85rem, 14px);
            }

            .documentation-page #where-to-go-next + ul > li::before {
                right: min(.7rem, 10px);
                width: 28px;
                height: 28px;
                font-size: 16px;
            }

            .documentation-page #where-to-go-next + ul > li > a {
                font-size: inherit;
            }

            /* The rail keeps a fixed narrow gutter, so enlarged text keeps its width. */
            .documentation-timeline {
                --timeline-gutter: 22px;
            }

            .documentation-timeline::before {
                left: 5px;
            }

            .documentation-timeline-entry::before {
                top: calc(var(--timeline-date-height) / 2 - 6px);
                left: -22px;
                width: 12px;
                height: 12px;
                box-shadow: 0 0 0 3px var(--lwc-surface, #ffffff);
            }

            .documentation-timeline-entry + .documentation-timeline-entry {
                margin-top: 2rem;
            }
        }

        @media (prefers-reduced-motion: reduce) {
            .documentation-nav,
            .documentation-nav a,
            .documentation-page #where-to-go-next + ul > li {
                transition: none;
            }
        }
    </style>{{(page.Reference ? ReferencePage.Style : string.Empty)}}
    <link rel="stylesheet" href="{{"{{ASSET_DOCUMENTATION_READING_CSS}}"}}">{{timelineStyle}}{{figureStyle}}
</head>
<body>
    <!--HEADER-->
    <main class="documentation-page {{pageClass}}">
{{contentsHtml}}
        <article class="documentation-document{{(page.Reference ? " ruleset-document" : string.Empty)}}">
{{documentHtml}}
        </article>
    </main>
    <!--FOOTER-->
    <script src="{{"{{ASSET_DOCUMENTATION_JS}}"}}" data-canonical-path="{{canonicalPath}}"></script>{{(page.Reference ? ReferencePage.Script : string.Empty)}}{{timelineScript}}{{figureScript}}
</body>
</html>
""";
}

internal static partial class Program
{
    private static readonly string[] ClosingSectionIds = ["where-to-go-next", "contact"];
}

internal sealed record DocumentationPage(string Source, string Output, string CanonicalPath, string SourceUrl, bool Reference = false);
