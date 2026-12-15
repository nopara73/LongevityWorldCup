(function () {
    interface MarkupHandlers {
        text(value: string): string;
        bold(inner: string): string;
        strong(inner: string): string;
        mention(slug: string): string;
        link(label: string, href: string): string;
    }

    let mentionResolver: MentionResolver | null = null;

    function escapeHtml(value: unknown): string {
        return String(value ?? "").replace(/[&<>"']/g, function (ch) {
            const replacements: Readonly<Record<string, string>> = {
                "&": "&amp;",
                "<": "&lt;",
                ">": "&gt;",
                "\"": "&quot;",
                "'": "&#39;"
            };
            return replacements[ch] ?? ch;
        });
    }

    function normalizeNewlines(value: unknown): string {
        return String(value || "").replace(/\r\n/g, "\n").replace(/\r/g, "\n");
    }

    function splitText(text: unknown): { title: string; content: string } {
        var normalized = normalizeNewlines(text);
        var idx = normalized.indexOf("\n\n");
        if (idx >= 0) {
            return { title: normalized.slice(0, idx).trimEnd(), content: normalized.slice(idx + 2) };
        }

        return { title: normalized.trimEnd(), content: "" };
    }

    function isSafeHttpUrl(value: unknown): boolean {
        return /^https?:\/\/.+/i.test(String(value || "").trim());
    }

    function containsHyperlink(text: unknown): boolean {
        return containsHyperlinkCore(String(text || ""));
    }

    function getSingleHyperlink(text: unknown): string {
        var links: string[] = [];
        collectHyperlinks(String(text || ""), links);
        return links.length === 1 ? links[0] ?? "" : "";
    }

    function containsHyperlinkCore(text: string): boolean {
        var s = String(text || "");
        var i = 0;
        while (i < s.length) {
            var open = s.indexOf("[", i);
            if (open < 0) {
                return false;
            }

            var close = s.indexOf("](", open + 1);
            if (close < 0) {
                return false;
            }

            var label = s.slice(open + 1, close);
            var parenStart = close + 2;
            var depth = 1;
            var j = parenStart;
            while (j < s.length && depth > 0) {
                var ch = s.charAt(j);
                if (ch === "(") depth++;
                else if (ch === ")") depth--;
                j++;
            }

            if (depth !== 0) {
                return false;
            }

            var inner = s.slice(parenStart, j - 1);
            var key = label.trim().toLowerCase();
            if (key === "bold" || key === "strong") {
                if (containsHyperlinkCore(inner)) {
                    return true;
                }
            } else if (isSafeHttpUrl(inner)) {
                return true;
            }

            i = j;
        }

        return false;
    }

    function collectHyperlinks(text: string, links: string[]): void {
        var s = String(text || "");
        var i = 0;
        while (i < s.length) {
            var open = s.indexOf("[", i);
            if (open < 0) {
                return;
            }

            var close = s.indexOf("](", open + 1);
            if (close < 0) {
                return;
            }

            var label = s.slice(open + 1, close);
            var parenStart = close + 2;
            var depth = 1;
            var j = parenStart;
            while (j < s.length && depth > 0) {
                var ch = s.charAt(j);
                if (ch === "(") depth++;
                else if (ch === ")") depth--;
                j++;
            }

            if (depth !== 0) {
                return;
            }

            var inner = s.slice(parenStart, j - 1);
            var key = label.trim().toLowerCase();
            if (key === "bold" || key === "strong") {
                collectHyperlinks(inner, links);
            } else if (isSafeHttpUrl(inner)) {
                links.push(inner.trim());
                if (links.length > 1) {
                    return;
                }
            }

            i = j;
        }
    }

    function humanizeSlug(value: unknown): string {
        return String(value || "")
            .replace(/[_-]+/g, " ")
            .trim()
            .split(/\s+/)
            .filter(Boolean)
            .map(function (part: string) { return part.charAt(0).toUpperCase() + part.slice(1); })
            .join(" ");
    }

    function resolveMentionText(slug: unknown, overrideResolver?: MentionResolver): string {
        var normalized = String(slug || "").trim();
        if (!normalized) {
            return "";
        }

        var resolver = typeof overrideResolver === "function" ? overrideResolver : mentionResolver;
        var resolved = resolver ? resolver(normalized) : "";
        return resolved ? String(resolved) : (humanizeSlug(normalized) || normalized);
    }

    function walk(text: unknown, handlers: MarkupHandlers): string {
        var s = String(text || "");
        var out = "";
        var i = 0;
        while (i < s.length) {
            var open = s.indexOf("[", i);
            if (open < 0) {
                out += handlers.text(s.slice(i));
                break;
            }

            out += handlers.text(s.slice(i, open));
            var close = s.indexOf("](", open + 1);
            if (close < 0) {
                out += handlers.text(s.slice(open));
                break;
            }

            var label = s.slice(open + 1, close);
            var parenStart = close + 2;
            var depth = 1;
            var j = parenStart;
            while (j < s.length && depth > 0) {
                var ch = s.charAt(j);
                if (ch === "(") depth++;
                else if (ch === ")") depth--;
                j++;
            }

            if (depth !== 0) {
                out += handlers.text(s.slice(open));
                break;
            }

            var inner = s.slice(parenStart, j - 1);
            var key = label.trim().toLowerCase();
            if (key === "bold") {
                out += handlers.bold(inner);
            } else if (key === "strong") {
                out += handlers.strong(inner);
            } else if (key === "mention") {
                out += handlers.mention(inner);
            } else if (isSafeHttpUrl(inner)) {
                out += handlers.link(label, inner);
            } else {
                out += handlers.text(s.slice(open, j));
            }

            i = j;
        }

        return out;
    }

    function renderMarkup(
        text: unknown,
        options?: CustomEventMarkupOptions | null
    ): string {
        var opts = options || {};
        return walk(text, {
            text: function (value) { return escapeHtml(value); },
            bold: function (inner) {
                return '<span style="font-weight:800">' + renderMarkup(inner, opts) + "</span>";
            },
            strong: function (inner) {
                return '<span style="font-weight:800;color:var(--secondary-color,#ff4f87)">' + renderMarkup(inner, opts) + "</span>";
            },
            mention: function (slug) {
                var resolvedText = resolveMentionText(slug, opts.mentionResolver);
                if (typeof opts.mentionRenderer === "function") {
                    return String(opts.mentionRenderer(String(slug || "").trim(), resolvedText) || "");
                }
                return escapeHtml(resolvedText);
            },
            link: function (label, href) {
                var target = opts.linkTarget || "_top";
                var rel = opts.linkRel || "noopener";
                // Events store absolute URLs for syndication. Keep links to site documents
                // in the local preview when the document itself hasn't been published yet.
                var url = href.trim();
                if (window.location?.hostname === "localhost" || window.location?.hostname === "127.0.0.1") {
                    url = url.replace(/^https:\/\/longevityworldcup\.com\/(?=(history|ruleset)#)/, "/");
                }
                return '<a href="' + escapeHtml(url) + '" target="' + escapeHtml(target) + '" rel="' + escapeHtml(rel) + '">' + escapeHtml(label) + "</a>";
            }
        });
    }

    function renderMarkupWithBreaks(
        text: unknown,
        options?: CustomEventMarkupOptions | null
    ): string {
        return normalizeNewlines(text || "").split("\n").map(function (line) {
            return renderMarkup(line, options);
        }).join("<br>");
    }

    function renderWebpageMarkup(
        text: unknown,
        options?: CustomEventMarkupOptions | null
    ): string {
        var opts = options || {};
        return renderMarkup(text, {
            mentionResolver: opts.mentionResolver,
            linkTarget: "_blank",
            linkRel: "noopener noreferrer",
            mentionRenderer: function (slug, displayText) {
                var href = typeof opts.mentionHrefResolver === "function"
                    ? opts.mentionHrefResolver(String(slug || "").trim())
                    : "";

                if (!href) {
                    return escapeHtml(displayText);
                }

                return '<a href="' + escapeHtml(String(href)) + '" target="_blank" rel="noopener noreferrer">' + escapeHtml(displayText) + '</a>';
            }
        });
    }

    function renderWebpageMarkupWithBreaks(
        text: unknown,
        options?: CustomEventMarkupOptions | null
    ): string {
        return normalizeNewlines(text || "").split("\n").map(function (line) {
            return renderWebpageMarkup(line, options);
        }).join("<br>");
    }

    function renderImageMarkup(
        text: unknown,
        options?: CustomEventMarkupOptions | null
    ): string {
        var opts = options || {};
        return walk(text, {
            text: function (value) { return escapeHtml(value); },
            bold: function (inner) {
                return '<span style="font-weight:800">' + renderImageMarkup(inner, opts) + "</span>";
            },
            strong: function (inner) {
                return '<span style="font-weight:800;color:var(--secondary-color,#ff4f87)">' + renderImageMarkup(inner, opts) + "</span>";
            },
            mention: function (slug) {
                return escapeHtml(resolveMentionText(slug, opts.mentionResolver));
            },
            link: function (label) {
                return escapeHtml(label);
            }
        });
    }

    function renderImageMarkupWithBreaks(
        text: unknown,
        options?: CustomEventMarkupOptions | null
    ): string {
        return normalizeNewlines(text || "").split("\n").map(function (line) {
            return renderImageMarkup(line, options);
        }).join("<br>");
    }

    function toPlainText(
        text: unknown,
        options?: CustomEventMarkupOptions | null
    ): string {
        var opts = options || {};
        var keepHyperlinkLabels = opts.keepHyperlinkLabels !== false;
        return walk(text, {
            text: function (value) { return value; },
            bold: function (inner) { return toPlainText(inner, opts); },
            strong: function (inner) { return toPlainText(inner, opts); },
            mention: function (slug) { return resolveMentionText(slug, opts.mentionResolver); },
            link: function (label) { return keepHyperlinkLabels ? label : ""; }
        });
    }

    function setMentionResolver(resolver: MentionResolver | null | undefined): void {
        mentionResolver = typeof resolver === "function" ? resolver : null;
    }

    window.CustomEventMarkup = {
        normalizeNewlines: normalizeNewlines,
        splitText: splitText,
        containsHyperlink: containsHyperlink,
        getSingleHyperlink: getSingleHyperlink,
        renderMarkup: renderMarkup,
        renderMarkupWithBreaks: renderMarkupWithBreaks,
        renderWebpageMarkup: renderWebpageMarkup,
        renderWebpageMarkupWithBreaks: renderWebpageMarkupWithBreaks,
        renderImageMarkup: renderImageMarkup,
        renderImageMarkupWithBreaks: renderImageMarkupWithBreaks,
        toPlainText: toPlainText,
        setMentionResolver: setMentionResolver
    };
})();
