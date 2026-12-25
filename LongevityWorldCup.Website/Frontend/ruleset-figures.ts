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

// Rules at work (RulesetDestinations.cs owns the links). The Ultimate League mention wears the
// league's current top three at text height, and a reader who came from a board finds that
// board's emblem in the Contents: one tap returns to the same board, at the same place when the
// browser still has it.
(() => {
    const ultimate = document.querySelector<HTMLElement>(".rs-ultimate .rs-podium");
    if (ultimate) {
        void fetch("/api/data/standings", { headers: { Accept: "application/json" } })
            .then(response => response.ok ? response.json() as Promise<unknown> : [])
            .then(standings => {
                const top = (Array.isArray(standings) ? standings : [])
                    .filter((entry): entry is { thumb: string } => typeof entry?.thumb === "string" && entry.thumb.startsWith("/"))
                    .slice(0, 3);
                if (top.length < 3) return;
                // Faces are the link's paint, not pictures of the document.
                ultimate.replaceChildren(...top.map(entry => {
                    const face = document.createElement("span");
                    face.className = "rs-face";
                    face.style.backgroundImage = `url(${JSON.stringify(entry.thumb)})`;
                    return face;
                }));
            })
            .catch(() => {});
    }

    const generations: Readonly<Record<string, string>> = {
        "silent-generation": "fa-radio", "baby-boomers": "fa-tv", "gen-x": "fa-desktop", millennials: "fa-laptop",
        "gen-z": "fa-mobile-screen-button", "gen-alpha": "fa-rocket", "16th-century": "fa-scroll"
    };
    const leagueIcons: Readonly<Record<string, string>> = {
        ...generations, amateur: "fa-user-graduate", mens: "fa-mars", womens: "fa-venus", open: "fa-robot", prosperan: "fa-umbrella-beach"
    };

    // Only a board of this site is a place to return to.
    function boardOf(address: string): { href: string; icon: string; name: string } | null {
        let url: URL;
        try {
            url = new URL(address);
        } catch {
            return null;
        }
        if (url.origin !== location.origin) return null;
        const [kind, slug = ""] = url.pathname.split("/").filter(Boolean);
        const words = slug.split("-").map(word => word.charAt(0).toUpperCase() + word.slice(1)).join(" ");
        const href = url.pathname + url.search + url.hash;
        if (kind === "leaderboard" && !slug) {
            const pro = url.searchParams.get("filters") === "professional";
            return { href, icon: "fa-trophy", name: pro ? "Pro League" : "Ultimate League" };
        }
        if (kind === "league" && slug) return { href, icon: leagueIcons[slug] ?? "fa-trophy", name: `${words} League` };
        if (kind === "flag" && slug) return { href, icon: "fa-flag", name: `${words} League` };
        return null;
    }

    // A reload or Back restores this entry. A fresh visit in the same tab
    // must never inherit a board from another visit to the ruleset.
    const restored = performance.getEntriesByType("navigation")[0] as PerformanceNavigationTiming | undefined;
    const saved = restored?.type === "reload" || restored?.type === "back_forward"
        ? history.state?.rulesetBoard : null;
    const board = boardOf(typeof saved === "string" ? saved : document.referrer);
    if (board && !saved) {
        history.replaceState({ ...history.state, rulesetBoard: document.referrer }, "");
    }
    if (!board) return;
    const target = board;

    // Going back keeps the board's scroll place; a fresh visit opens the board itself.
    type HistoryEntry = { readonly url: string | null; readonly key: string; readonly index: number };
    const navigation = (window as unknown as {
        navigation?: { entries(): HistoryEntry[]; currentEntry: HistoryEntry | null; traverseTo(key: string): unknown };
    }).navigation;
    function goBack(event: MouseEvent): void {
        if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || !navigation?.currentEntry) return;
        const wanted = new URL(target.href, location.origin).href;
        const entry = navigation.entries().slice(0, navigation.currentEntry.index).reverse().find(item => item.url === wanted);
        if (!entry) return;
        event.preventDefault();
        navigation.traverseTo(entry.key);
    }

    const link = document.createElement("a");
    link.className = "rs-return";
    link.href = target.href;
    link.setAttribute("aria-label", target.name);
    const icon = document.createElement("i");
    icon.className = `fas ${target.icon}`;
    icon.setAttribute("aria-hidden", "true");
    const badge = document.createElement("span");
    badge.className = "rs-return-badge";
    badge.setAttribute("aria-hidden", "true");
    const arrow = document.createElement("i");
    arrow.className = "fas fa-arrow-left";
    badge.append(arrow);
    link.append(icon, badge);
    link.addEventListener("click", goBack);
    // The Contents card on a wide screen, the pinned section bar on a phone: never over the text.
    document.querySelector(".documentation-nav")?.prepend(link);

    // "Where to go next" leads back to the same board.
    for (const next of Array.from(document.querySelectorAll<HTMLAnchorElement>("#where-to-go-next + ul a[href='/leaderboard']"))) {
        next.href = target.href;
        next.addEventListener("click", goBack);
    }
})();
