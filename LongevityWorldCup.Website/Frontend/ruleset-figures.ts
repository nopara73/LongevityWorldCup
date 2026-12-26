// The Ruleset's drawn diagrams (ruleset-figures.css owns the look): a biomarker in the list
// and its row in the diagram light each other up.

(() => {
    // The list and the diagram name the same biomarkers in a different order.
    for (const figure of Array.from(document.querySelectorAll<HTMLElement>(".ruleset-figure"))) {
        const leaves = Array.from(figure.querySelectorAll<HTMLElement>(".rf-leaf[data-term]"));
        const terms = Array.from(figure.parentElement?.querySelectorAll<HTMLElement>(".ruleset-term-list li") ?? []);
        for (const leaf of leaves) {
            const term = terms[Number(leaf.dataset.term)];
            if (!term) continue;
            for (const part of [leaf, term]) {
                part.addEventListener("pointerenter", event => {
                    if (event.pointerType === "touch") return;
                    leaf.classList.add("is-lit");
                    term.classList.add("is-lit");
                });
                part.addEventListener("pointerleave", () => {
                    leaf.classList.remove("is-lit");
                    term.classList.remove("is-lit");
                });
            }
        }
    }
})();

// Return to the board that opened this ruleset visit, even after a section jump or a detour.
(() => {
    type Entry = { readonly url: string | null; readonly key: string; readonly index: number };
    const navigation = (window as unknown as {
        navigation?: { entries(): Entry[]; currentEntry: Entry | null; traverseTo(key: string): unknown };
    }).navigation;
    const timing = performance.getEntriesByType("navigation")[0] as PerformanceNavigationTiming | undefined;
    const saved = timing?.type === "reload" || timing?.type === "back_forward" ? history.state?.rulesetBoard : null;
    const address = saved?.url ?? document.referrer;
    const catalog = (document.currentScript as HTMLScriptElement | null)?.dataset.boards;
    if (!catalog || typeof address !== "string" || !address) return;
    let url: URL;
    let path: string;
    try {
        url = new URL(address);
        if (url.origin !== location.origin) return;
        path = decodeURI(url.pathname);
    } catch {
        return;
    }
    const boards: Record<string, [string, string]> = JSON.parse(catalog);
    const board = boards[path];
    if (!board) return;

    // Referrers omit fragments. Only the actual referring history entry may
    // supply the missing rank, never an older visit to a similarly named board.
    let key: string | undefined = saved?.key;
    if (!saved) {
        const previous = navigation?.currentEntry && navigation.entries()[navigation.currentEntry.index - 1];
        if (previous?.url && previous.url.split("#")[0] === url.href) {
            url.hash = new URL(previous.url).hash;
            key = previous.key;
        }
        history.replaceState({ ...history.state, rulesetBoard: { url: url.href, key } }, "");
    }
    const href = url.pathname + url.search + url.hash;
    function goBack(event: MouseEvent): void {
        if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        if (!key || !navigation?.entries().some(entry => entry.key === key && entry.url === url.href)) return;
        event.preventDefault();
        navigation.traverseTo(key);
    }

    const link = document.createElement("a");
    link.className = "rs-return";
    link.href = href;
    // Combined selections keep their clock and filters in the query.
    const view = url.searchParams.get("view")?.toLowerCase();
    const clock = view && boards["/league/" + (view === "pheno-improvement" ? "improvement" : view)];
    const filter = url.searchParams.get("filters")?.toLowerCase();
    const cohort = path === "/leaderboard" && filter
        ? boards["/league/" + filter.replace(/%20| /g, "-").replace(/'/g, "")] : undefined;
    const name = filter === "professional" ? "Pro League" : cohort?.[0] ?? board[0];
    link.setAttribute("aria-label", clock ? (cohort || filter === "professional" ? name + " · " + clock[0] : clock[0]) : name);
    const icon = document.createElement("i");
    icon.className = `fas ${cohort?.[1] ?? board[1]}`;
    icon.setAttribute("aria-hidden", "true");
    const badge = document.createElement("span");
    badge.className = "rs-return-badge";
    badge.setAttribute("aria-hidden", "true");
    const arrow = document.createElement("i");
    arrow.className = "fas fa-arrow-left";
    badge.append(arrow);
    link.append(icon, badge);
    link.addEventListener("click", goBack);
    document.querySelector(".documentation-nav")?.prepend(link);

    const next = document.querySelector<HTMLAnchorElement>("#where-to-go-next + ul a[href='/leaderboard']");
    if (next) {
        next.href = href;
        next.addEventListener("click", goBack);
    }
})();
