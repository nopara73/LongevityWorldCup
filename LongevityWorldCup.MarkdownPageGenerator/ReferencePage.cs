using System.Text;
using System.Text.RegularExpressions;

// A reference page (the Ruleset) reads as a numbered rulebook followed by an FAQ:
// the sections before the FAQ are numbered rules, each FAQ group is a card of
// questions that open in place, and the closing links become tiles. Headings, ids,
// wording and links stay exactly as the Markdown renders them; the page only gains
// wrappers and classes. Without scripts every answer stays open.
internal static partial class ReferencePage
{
    public static string BuildDocument(string documentHtml)
    {
        documentHtml = LedeParagraph().Replace(documentHtml, "${heading}\n<p class=\"ruleset-lede\">", 1);

        var sections = SectionHeading().Matches(documentHtml);
        if (sections.Count == 0)
        {
            return documentHtml;
        }

        var output = new StringBuilder();
        output.Append(documentHtml, 0, sections[0].Index);
        var faqSeen = false;
        for (var i = 0; i < sections.Count; i++)
        {
            var start = sections[i].Index;
            var end = i + 1 < sections.Count ? sections[i + 1].Index : documentHtml.Length;
            var section = documentHtml[start..end];
            var trailing = TrailingWhitespace().Match(section).Value;
            section = section[..^trailing.Length];

            string kind;
            if (section.Contains("<h3", StringComparison.Ordinal))
            {
                kind = "ruleset-faq";
                faqSeen = true;
                section = BuildFaq(section);
            }
            else
            {
                kind = faqSeen ? "ruleset-next" : "ruleset-rule";
                if (!faqSeen)
                {
                    var heading = SectionHeading().Match(section);
                    var id = HeadingId().Match(heading.Value).Groups["id"].Value;
                    var headingEnd = heading.Index + heading.Length;
                    // The title and its number are one native link. Only the separate chevron folds the body;
                    // the share button beside it offers the rule's address, as it does for an open answer.
                    section = heading.Groups["start"].Value
                        + $"<a class=\"ruleset-rule-title\" href=\"#{id}\">{heading.Groups["title"].Value}</a></h2>"
                        + $"\n<div class=\"ruleset-rule-body\" id=\"{id}-body\">\n{section[headingEnd..].Trim()}\n</div>";
                }
            }

            output.Append($"<section class=\"ruleset-section {kind}\">\n{section}\n</section>{trailing}");
        }

        return output.ToString();
    }

    // Rule headings in the contents get the same numbers as the headings themselves.
    public static string BuildContents(string contentsHtml, string documentHtml)
    {
        foreach (Match rule in RuleHeading().Matches(documentHtml))
        {
            contentsHtml = contentsHtml.Replace(
                $"<a class=\"documentation-nav-level-2\" href=\"#{rule.Groups["id"].Value}\">",
                $"<a class=\"documentation-nav-level-2 documentation-nav-rule\" href=\"#{rule.Groups["id"].Value}\">",
                StringComparison.Ordinal);
        }

        return contentsHtml;
    }

    private static string BuildFaq(string section)
    {
        var groups = GroupHeading().Matches(section);
        var output = new StringBuilder();
        output.Append(section, 0, groups[0].Index);
        for (var i = 0; i < groups.Count; i++)
        {
            var start = groups[i].Index;
            var end = i + 1 < groups.Count ? groups[i + 1].Index : section.Length;
            var group = section[start..end].TrimEnd();
            output.Append($"<div class=\"ruleset-faq-group\">\n{BuildQuestions(group)}\n</div>\n");
        }

        return output.ToString().TrimEnd();
    }

    private static string BuildQuestions(string group)
    {
        var questions = QuestionHeading().Matches(group);
        if (questions.Count == 0)
        {
            return group;
        }

        var output = new StringBuilder();
        output.Append(group, 0, questions[0].Index);
        for (var i = 0; i < questions.Count; i++)
        {
            var question = questions[i];
            var end = i + 1 < questions.Count ? questions[i + 1].Index : group.Length;
            var answer = TermList().Replace(group[(question.Index + question.Length)..end].Trim(), "<ul class=\"ruleset-term-list\">${items}</ul>");
            var id = question.Groups["id"].Value;
            output.Append($"<div class=\"ruleset-faq-item\">\n{question.Value}\n<div class=\"ruleset-faq-answer\" id=\"{id}-answer\">\n{answer}\n</div>\n</div>\n");
        }

        return output.ToString().TrimEnd();
    }

    public const string Style = """

    <style>
        .ruleset-section {
            margin-top: clamp(2.2rem, 4vw, 3rem);
        }

        .documentation-document .ruleset-section > h2 {
            margin-top: 0;
        }

        /* Rules use the shared chapter tile, numbered by their own counter. */
        .documentation-document .ruleset-rule > h2 {
            position: relative;
            counter-increment: ruleset-rule;
        }

        .documentation-document .ruleset-rule > h2::before {
            content: counter(ruleset-rule, decimal-leading-zero);
        }

        /* Collect flex lines using the longest word, not the entire title.
           If even that word exceeds a full line, break-word can still reflow it. */
        .documentation-document a.ruleset-rule-title {
            flex: 1 1 min-content;
            min-width: 0;
            max-width: 100%;
            color: inherit;
            font-weight: inherit;
            text-decoration: none;
            text-wrap: balance;
        }

        .ruleset-rule-title::before {
            content: "";
            position: absolute;
            inset: 0 auto 0 0;
            width: 2.6rem;
        }

        .documentation-document a.ruleset-rule-title:is(:hover, :focus-visible) {
            color: var(--lwc-accent-hover);
            text-decoration: underline;
        }

        .ruleset-rule-title:focus-visible {
            outline: 3px solid var(--lwc-accent-bright);
            outline-offset: 4px;
        }

        .documentation-nav a.documentation-nav-rule {
            counter-increment: ruleset-nav-rule;
        }

        .documentation-nav a.documentation-nav-rule::before {
            content: counter(ruleset-nav-rule, decimal-leading-zero);
        }

        /* FAQ: every group is a card of questions; answers open in place. */
        .ruleset-faq-group {
            margin: 1.4rem 0 0;
            border: 1px solid var(--lwc-border);
            border-radius: var(--lwc-radius-lg);
            background: var(--lwc-surface);
            box-shadow: var(--lwc-shadow-sm);
            overflow: hidden;
        }

        .documentation-document .ruleset-faq-group > h3 {
            margin: 0;
            padding: 0.9rem 1.15rem;
            border-bottom: 1px solid var(--lwc-border);
            background: var(--lwc-surface-muted);
            font-size: clamp(1.12rem, 2vw, 1.3rem);
        }

        .ruleset-faq-item {
            display: grid;
            grid-template-columns: minmax(0, 1fr) auto;
            align-items: start;
            column-gap: 0.5rem;
            border-top: 1px solid var(--lwc-border);
        }

        .ruleset-faq-group > h3 + .ruleset-faq-item {
            border-top: 0;
        }

        .documentation-document .ruleset-faq-item > h4 {
            grid-column: 1;
            margin: 0;
            padding: 0.85rem 0 0.85rem 1.15rem;
            font-size: 1.04rem;
            line-height: 1.4;
        }

        .ruleset-faq-answer {
            grid-column: 1 / -1;
            padding: 0 1.15rem 0.35rem;
        }

        .ruleset-faq-answer[hidden] {
            padding-top: 0;
            padding-bottom: 0;
        }

        .ruleset-faq-answer > :last-child {
            margin-bottom: 0.85rem;
        }

        .documentation-document .ruleset-faq-answer img {
            margin: 1rem auto 1.2rem;
        }

        .ruleset-faq-toggle {
            display: none;
        }

        .ruleset-faq.is-enhanced .ruleset-faq-item > h4 {
            cursor: pointer;
        }

        .ruleset-faq.is-enhanced .ruleset-faq-toggle {
            box-sizing: border-box;
            display: inline-grid;
            grid-column: 2;
            grid-row: 1;
            place-items: center;
            width: 2.75rem;
            height: 2.75rem;
            margin: 0.35rem 0.55rem 0.35rem 0;
            padding: 0;
            border: 1px solid transparent;
            border-radius: var(--lwc-radius-pill);
            background: transparent;
            color: var(--lwc-accent);
            font: inherit;
            cursor: pointer;
        }

        .ruleset-faq-toggle::before {
            content: "";
            width: 0.6rem;
            height: 0.6rem;
            margin-top: -0.3rem;
            border-right: 2.5px solid currentColor;
            border-bottom: 2.5px solid currentColor;
            transform: rotate(45deg);
            transition: transform var(--lwc-duration-normal) var(--lwc-ease), margin var(--lwc-duration-normal) var(--lwc-ease);
        }

        .ruleset-faq-item.is-open .ruleset-faq-toggle::before {
            margin-top: 0.3rem;
            transform: rotate(-135deg);
        }

        /* Colour only, so the arrival sweep can still play over a hovered or open answer. */
        .ruleset-faq-item:hover,
        .ruleset-faq-item:focus-within {
            background-color: color-mix(in srgb, var(--lwc-accent-soft) 45%, transparent);
        }

        .ruleset-faq-item.is-open {
            background-color: transparent;
            box-shadow: inset 3px 0 0 var(--lwc-accent);
        }

        .ruleset-faq-item:hover .ruleset-faq-toggle,
        .ruleset-faq-toggle:focus-visible {
            border-color: var(--lwc-accent);
            background: var(--lwc-accent-soft);
        }

        .ruleset-faq-toggle:focus-visible {
            outline: 3px solid var(--lwc-accent-bright);
            outline-offset: 1px;
        }

        .ruleset-faq-item.is-open > h4 {
            color: var(--lwc-accent-hover);
        }

        /* An open answer offers its own address through the site's share button, the
           chevron's size and on its line. The pair sits a little closer than two
           separate buttons would, so it reads as one control and leaves the question
           its width. Its slot is kept while the answer is closed, so opening one never
           rewraps the question. */
        .ruleset-faq.is-enhanced .ruleset-faq-item {
            grid-template-columns: minmax(0, 1fr) auto auto;
        }

        .ruleset-faq.is-enhanced .ruleset-faq-item > .documentation-share {
            grid-column: 2;
            grid-row: 1;
            margin: 0.35rem -0.75rem 0.35rem 0;
        }

        .ruleset-faq.is-enhanced .ruleset-faq-toggle {
            grid-column: 3;
        }

        /* A closing answer's share fades first and leaves the keyboard order once it has. */
        .documentation-document :is(.ruleset-faq-item:not(.is-open), .ruleset-rule.is-folded) > .documentation-share {
            visibility: hidden;
            opacity: 0;
            transition-delay: 0s, var(--lwc-duration-fast, 140ms), 0s, 0s, 0s;
        }

        /* Rules fold under their heading: a chevron sits at the end of the
           heading row, and a folded rule's number tile turns hollow. */
        .ruleset-rule {
            --rule-head-top: 1.6rem;
            position: relative;
        }

        .documentation-cover + .ruleset-rule {
            --rule-head-top: 0rem;
        }

        /* Reserve the toggle's and the share button's space on first paint so adding
           them cannot rewrap a title. The share overlaps the chevron's target as the
           FAQ pair does, which keeps every title beside its number on a 320px phone. */
        .ruleset-document .ruleset-rule > h2 {
            padding-right: 5.9rem;
        }

        .ruleset-rule > .documentation-share {
            position: absolute;
            top: calc(var(--rule-head-top) - 0.075rem);
            right: 2.15rem;
        }

        .ruleset-rule-body {
            display: flow-root;
        }

        .ruleset-rule-body > :last-child {
            margin-bottom: 0;
        }

        .ruleset-rule-body[hidden] {
            margin: 0;
            padding: 0;
        }

        .ruleset-rule-toggle {
            box-sizing: border-box;
            position: absolute;
            top: calc(var(--rule-head-top) - 0.075rem);
            right: -0.35rem;
            display: inline-grid;
            place-items: center;
            width: 2.75rem;
            height: 2.75rem;
            padding: 0;
            border: 1px solid transparent;
            border-radius: var(--lwc-radius-pill);
            background: transparent;
            color: var(--lwc-accent);
            font: inherit;
            cursor: pointer;
            transition: background-color var(--lwc-duration-fast) var(--lwc-ease), border-color var(--lwc-duration-fast) var(--lwc-ease), transform var(--lwc-motion-press, 90ms) var(--lwc-ease);
        }

        .ruleset-rule-toggle::before {
            content: "";
            width: 0.6rem;
            height: 0.6rem;
            margin-top: 0.3rem;
            border-right: 2.5px solid currentColor;
            border-bottom: 2.5px solid currentColor;
            transform: rotate(-135deg);
            transition: transform var(--lwc-motion-move, 260ms) var(--lwc-ease-pop, var(--lwc-ease)), margin var(--lwc-motion-move, 260ms) var(--lwc-ease);
        }

        .ruleset-rule.is-folded .ruleset-rule-toggle::before {
            margin-top: -0.3rem;
            transform: rotate(45deg);
        }

        .ruleset-rule-toggle:hover,
        .ruleset-rule-toggle:focus-visible {
            border-color: var(--lwc-accent);
            background: var(--lwc-accent-soft);
        }

        .ruleset-rule-toggle:active {
            transform: scale(var(--lwc-motion-press-scale, 0.97));
        }

        .ruleset-rule-toggle:focus-visible {
            outline: 3px solid var(--lwc-accent-bright);
            outline-offset: 1px;
        }

        .documentation-document .ruleset-rule > h2::before {
            transition: background-color var(--lwc-duration-normal) var(--lwc-ease), color var(--lwc-duration-normal) var(--lwc-ease), box-shadow var(--lwc-duration-normal) var(--lwc-ease);
        }

        .documentation-document .ruleset-rule.is-folded > h2::before {
            background: transparent;
            box-shadow: inset 0 0 0 2px var(--lwc-accent);
            color: var(--lwc-accent-hover);
        }

        .documentation-document .ruleset-rule.is-folded > h2 {
            margin-bottom: 0;
        }

        /* FAQ chevrons swing with a small overshoot, like the rule chevrons. */
        .ruleset-faq-toggle::before {
            transition: transform var(--lwc-motion-move, 260ms) var(--lwc-ease-pop, var(--lwc-ease)), margin var(--lwc-motion-move, 260ms) var(--lwc-ease);
        }

        .ruleset-faq-item {
            transition: background-color var(--lwc-duration-fast) var(--lwc-ease), box-shadow var(--lwc-duration-normal) var(--lwc-ease);
        }

        .ruleset-faq-item.is-open > h4 {
            transition: color var(--lwc-duration-normal) var(--lwc-ease);
        }

        /* Lists of lab names read as a grid of chips. */
        .documentation-document .ruleset-term-list {
            display: grid;
            grid-template-columns: repeat(auto-fill, minmax(min(100%, 14rem), 1fr));
            gap: 0.45rem;
            padding: 0;
            list-style: none;
        }

        .documentation-document .ruleset-term-list li {
            margin: 0;
            padding: 0.45rem 0.7rem;
            border: 1px solid var(--lwc-border);
            border-left: 3px solid var(--lwc-accent);
            border-radius: var(--lwc-radius-sm);
            background: var(--lwc-surface-muted);
            font-size: var(--lwc-type-sm);
            line-height: 1.4;
        }

        @media (max-width: 600px) {
            .ruleset-faq-group {
                margin-right: -0.35rem;
                margin-left: -0.35rem;
            }

            .documentation-document .ruleset-faq-group > h3 {
                padding: 0.8rem 0.9rem;
            }

            .documentation-document .ruleset-faq-item > h4 {
                padding-left: 0.9rem;
                font-size: 1rem;
            }

            .ruleset-faq-answer {
                padding-right: 0.9rem;
                padding-left: 0.9rem;
            }

            .ruleset-faq.is-enhanced .ruleset-faq-toggle,
            .ruleset-faq.is-enhanced .ruleset-faq-item > .documentation-share {
                margin-right: 0.3rem;
                max-width: 56px;
                max-height: 56px;
            }

            .ruleset-faq.is-enhanced .ruleset-faq-item > .documentation-share {
                margin-right: -0.75rem;
            }
        }

        @media (max-width: 600px) {
            .ruleset-rule {
                --rule-head-top: 1.35rem;
            }

            .ruleset-rule-toggle {
                top: calc(var(--rule-head-top) - 0.25rem);
                right: -0.55rem;
            }

            .ruleset-document .ruleset-rule > h2 {
                padding-right: 4.7rem;
            }

            .ruleset-rule > .documentation-share {
                top: calc(var(--rule-head-top) - 0.25rem);
                right: 1.95rem;
            }
        }

        @media (prefers-reduced-motion: reduce) {
            .ruleset-faq-toggle::before,
            .ruleset-rule-toggle,
            .ruleset-rule-toggle::before,
            .ruleset-faq-item,
            .documentation-document .ruleset-rule > h2::before {
                transition: none;
            }
        }
    </style>
""";

    public const string Script = """

    <script>
        document.addEventListener("DOMContentLoaded", () => {
            const faq = document.querySelector(".ruleset-faq");
            // Browsers without hidden-until-found support keep every answer and
            // rule readable and searchable instead of treating it as ordinary hidden.
            if (!("onbeforematch" in document.body) || document.querySelector(".ruleset-document.has-rule-folds")) {
                return;
            }
            // Folds slide open and shut when the reading system is loaded; without
            // it they still switch in place.
            const fold = window.LwcDocumentationFold || ((region, open) => {
                if (open) {
                    region.removeAttribute("hidden");
                } else {
                    region.setAttribute("hidden", "until-found");
                }
            });

            const makeToggle = (className, region, label) => {
                const toggle = document.createElement("button");
                toggle.type = "button";
                toggle.className = className;
                toggle.setAttribute("aria-controls", region.id);
                toggle.setAttribute("aria-labelledby", label.id);
                label.after(toggle);
                return toggle;
            };

            // Rules start open; the chevron folds a rule under its heading.
            const setRuleOpen = (rule, open, animate = true) => {
                const body = rule.querySelector(".ruleset-rule-body");
                const toggle = rule.querySelector(".ruleset-rule-toggle");
                if (!open && body.contains(document.activeElement)) {
                    toggle?.focus({ preventScroll: true });
                }
                rule.classList.toggle("is-folded", !open);
                toggle?.setAttribute("aria-expanded", String(open));
                fold(body, open, animate);
            };
            const rules = Array.from(document.querySelectorAll(".ruleset-rule"))
                .filter(rule => rule.querySelector(":scope > h2[id]") && rule.querySelector(":scope > .ruleset-rule-body"));
            rules.forEach(rule => {
                const heading = rule.querySelector(":scope > h2");
                const body = rule.querySelector(":scope > .ruleset-rule-body");
                const toggle = makeToggle("ruleset-rule-toggle", body, heading);
                toggle.setAttribute("aria-expanded", "true");
                const share = window.LwcDocumentationShare?.(heading);
                if (share) toggle.before(share);
                toggle.addEventListener("click", () => setRuleOpen(rule, rule.classList.contains("is-folded")));
                // Following a link to the current hash does not fire hashchange.
                heading.querySelector(".ruleset-rule-title")?.addEventListener("click", event => {
                    if (!event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey) setRuleOpen(rule, true, false);
                });
                body.addEventListener("beforematch", () => setRuleOpen(rule, true, false));
            });
            document.querySelector(".ruleset-document")?.classList.add("has-rule-folds");

            if (!faq || faq.classList.contains("is-enhanced")) {
                return;
            }

            const items = Array.from(faq.querySelectorAll(".ruleset-faq-item"));
            const currentId = () => {
                try {
                    return decodeURIComponent(window.location.hash.slice(1));
                } catch {
                    return "";
                }
            };
            // The address follows the answer a reader opens, so a reload, a bookmark or a
            // copied address comes back to it. Replacing the entry leaves Back as it was.
            const showAddress = id => {
                const hash = id ? `#${encodeURIComponent(id)}` : "";
                if (window.location.hash !== hash) {
                    history.replaceState(history.state, "", window.location.pathname + window.location.search + hash);
                }
            };
            const setOpen = (item, open, animate = true) => {
                const answer = item.querySelector(".ruleset-faq-answer");
                if (!open && answer.contains(document.activeElement)) {
                    item.querySelector(".ruleset-faq-toggle")?.focus({ preventScroll: true });
                }
                item.classList.toggle("is-open", open);
                item.querySelector(".ruleset-faq-toggle")?.setAttribute("aria-expanded", String(open));
                fold(answer, open, animate);
            };

            // Closing an answer clears only the address its opening wrote; another open
            // answer takes the address over.
            const choose = item => {
                const open = !item.classList.contains("is-open");
                const id = item.querySelector("h4").id;
                setOpen(item, open);
                if (open) {
                    showAddress(id);
                } else if (currentId() === id) {
                    showAddress(items.findLast(other => other.classList.contains("is-open"))?.querySelector("h4").id);
                }
            };

            items.forEach(item => {
                const question = item.querySelector("h4");
                const answer = item.querySelector(".ruleset-faq-answer");
                const toggle = makeToggle("ruleset-faq-toggle", answer, question);
                const share = window.LwcDocumentationShare?.(question);
                if (share) toggle.before(share);
                toggle.addEventListener("click", () => choose(item));
                question.addEventListener("click", event => {
                    if (!event.target.closest("a") && !window.getSelection()?.toString()) {
                        toggle.focus({ preventScroll: true });
                        choose(item);
                    }
                });
                // Find in page reveals a collapsed answer.
                answer.addEventListener("beforematch", () => setOpen(item, true, false));
                setOpen(item, false, false);
            });
            faq.classList.add("is-enhanced");

            window.LwcDocumentationRevealTarget = target => {
                const rule = target?.closest(".ruleset-rule");
                if (rule) setRuleOpen(rule, true, false);
                const item = target?.closest(".ruleset-faq-item");
                if (item) setOpen(item, true, false);
            };

            // A link to a question opens its answer and lands on it. A reload or a
            // history visit opens it but leaves the reader where the browser put them.
            const restoredVisit = ["reload", "back_forward"].includes(performance.getEntriesByType("navigation")[0]?.type);
            const openFromHash = (initial = false, traversed = false) => {
                const id = currentId();
                const target = id ? document.getElementById(id) : null;
                // Back or Forward to an answer the reader still has open keeps the
                // position the browser restored, as it did before answers had addresses.
                if (traversed && target?.closest(".ruleset-faq-item.is-open")) {
                    return;
                }
                window.LwcDocumentationRevealTarget(target);
                const item = target?.closest(".ruleset-faq-item");
                if (!item) {
                    return;
                }
                setOpen(item, true, false);
                if (initial && restoredVisit) {
                    return;
                }
                // The whole answer lands clear of the header, under its group's title
                // when that fits, and takes the arrival emphasis as one card.
                const land = () => {
                    const stickyHeader = document.getElementById("site-sticky-header");
                    const measuredHeight = parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--site-sticky-height"));
                    const offset = parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--documentation-anchor-offset")) ||
                        ((stickyHeader && stickyHeader.offsetHeight) || measuredHeight || 52) + 18;
                    let top = item.getBoundingClientRect().top + window.scrollY - offset;
                    const group = item.closest(".ruleset-faq-group")?.querySelector(":scope > h3");
                    if (group) {
                        const groupTop = group.getBoundingClientRect().top + window.scrollY - offset;
                        const bottom = item.getBoundingClientRect().bottom + window.scrollY;
                        if (top - groupTop < window.innerHeight * 0.3 && bottom - groupTop <= window.innerHeight - offset) top = groupTop;
                    }
                    window.scrollTo({ top, behavior: "instant" });
                    window.LwcDocumentationArrive?.(item);
                };
                land();
                // Until the page has loaded, the browser keeps its fragment at the top
                // of the view. Land again once it lets go, unless the reader has moved.
                if (initial && document.readyState !== "complete") {
                    let moved = false;
                    const stop = () => { moved = true; };
                    for (const type of ["wheel", "touchstart", "keydown", "pointerdown"]) {
                        window.addEventListener(type, stop, { once: true, passive: true });
                    }
                    window.addEventListener("load", () => document.fonts.ready.then(() => requestAnimationFrame(() => {
                        if (!moved && currentId() === id && item.classList.contains("is-open")) land();
                    })), { once: true });
                }
            };
            // A history traversal reports popstate, with its new address, before its hashchange.
            let traversedHash = null;
            window.addEventListener("popstate", () => {
                traversedHash = window.location.hash;
            });
            window.addEventListener("hashchange", () => {
                const traversed = traversedHash === window.location.hash;
                traversedHash = null;
                openFromHash(false, traversed);
            });
            openFromHash(true);
        });
    </script>
""";

    [GeneratedRegex("(?<heading><h1 id=\"[^\"]+\">.*?</h1>)\\s*<p>", RegexOptions.Singleline)]
    private static partial Regex LedeParagraph();

    [GeneratedRegex("(?<start><h2 id=\"[^\"]+\">)(?<title>.*?)</h2>", RegexOptions.Singleline)]
    private static partial Regex SectionHeading();

    [GeneratedRegex("^<h2 id=\"(?<id>[^\"]+)\">")]
    private static partial Regex HeadingId();

    [GeneratedRegex("<section class=\"ruleset-section ruleset-rule\">\\s*<h2 id=\"(?<id>[^\"]+)\">")]
    private static partial Regex RuleHeading();

    [GeneratedRegex("<h3 id=\"[^\"]+\">")]
    private static partial Regex GroupHeading();

    [GeneratedRegex("<h4 id=\"(?<id>[^\"]+)\">.*?</h4>", RegexOptions.Singleline)]
    private static partial Regex QuestionHeading();

    // A list whose items are all plain text, such as lab marker names.
    [GeneratedRegex("<ul>(?<items>(?:\\s*<li>[^<>]+</li>)+\\s*)</ul>")]
    private static partial Regex TermList();

    [GeneratedRegex("\\s*$")]
    private static partial Regex TrailingWhitespace();
}
