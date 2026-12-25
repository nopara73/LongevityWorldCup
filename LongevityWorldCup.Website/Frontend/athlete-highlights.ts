// A profile tells its athlete's story in the Highlights' own words.
//
// Below the biomarkers, the profile's history line carries the latest
// moments and the first one, with the rest folded into a single mark. Each
// moment opens on /events among the athlete's own, and so does the head.
// The story renders from the page's shared events, fetched once when a
// visitor first reads that far, so opening the next profile downloads
// nothing new. An athlete without highlights shows no section at all.

(() => {
    const assets = (document.currentScript as HTMLScriptElement | null)?.dataset ?? {};
    const latest = 3;
    const first = 1;
    let ready: Promise<void> | null = null;
    let generation = 0;
    let waiting: IntersectionObserver | null = null;

    function section(): HTMLElement | null {
        return document.getElementById("athleteHighlights");
    }

    function slugPath(slug: string): string {
        return slug.toLowerCase().replace(/_/g, "-");
    }

    function athleteBoardUrl(slug: string): string {
        return `/events?athlete=${encodeURIComponent(slugPath(slug))}`;
    }

    function add(element: HTMLLinkElement | HTMLScriptElement): Promise<void> {
        return new Promise((resolve, reject) => {
            element.addEventListener("load", () => resolve(), { once: true });
            element.addEventListener("error", () => reject(new Error("Highlights could not load.")), { once: true });
            document.head.appendChild(element);
        });
    }

    function script(src: string, data: Record<string, string> = {}): Promise<void> {
        const element = document.createElement("script");
        element.async = false;
        Object.entries(data).forEach(([key, value]) => { element.dataset[key] = value; });
        element.src = src;
        return add(element);
    }

    // The Highlights script and its stylesheet arrive with the first story.
    function prepare(): Promise<void> {
        if (ready) return ready;
        const style = document.createElement("link");
        style.rel = "stylesheet";
        style.href = assets["highlightsCss"] ?? "";
        const pending: Promise<void>[] = [add(style)];
        if (typeof window.loadEventsTable !== "function") {
            pending.push((async () => {
                if (!window.CustomEventMarkup) await script(assets["markupJs"] ?? "");
                await script(assets["eventsJs"] ?? "", { defaultProfilePic: assets["defaultProfilePic"] ?? "" });
            })());
        }
        ready = Promise.all(pending).then(() => undefined);
        ready.catch(() => { ready = null; });
        return ready;
    }

    // The Highlights script reads its board by id, as the homepage scopes it.
    function scoped(root: HTMLElement, callback: () => void): void {
        if (typeof window.callScoped === "function") {
            window.callScoped(root, callback);
            return;
        }
        const byId = document.getElementById, one = document.querySelector, all = document.querySelectorAll;
        document.getElementById = (id: string) => root.querySelector<HTMLElement>(`#${CSS.escape(id)}`);
        document.querySelector = ((selector: string) => root.querySelector(selector)) as typeof document.querySelector;
        document.querySelectorAll = ((selector: string) => root.querySelectorAll(selector)) as typeof document.querySelectorAll;
        try { callback(); } finally {
            document.getElementById = byId;
            document.querySelector = one;
            document.querySelectorAll = all;
        }
    }

    function reset(): void {
        generation += 1;
        waiting?.disconnect();
        waiting = null;
        const host = section();
        if (!host) return;
        host.hidden = true;
        host.querySelector(".athlete-highlights-more")?.remove();
        host.querySelector("#eventsTable tbody")?.replaceChildren();
        const board = host.querySelector<HTMLElement>("#events-root");
        if (board) delete board.dataset["storyHidden"];
    }

    // Wait until the reader nears the biomarkers' end before fetching.
    function show(slug: string): void {
        reset();
        const host = section();
        if (!host || !slug) return;
        const token = generation;
        const scroller = host.closest<HTMLElement>(".modal-content");
        const marks = ["athlete-biomarkers", "athlete-proofs"].map(id => document.getElementById(id))
            .filter((mark): mark is HTMLElement => !!mark && mark.getClientRects().length > 0);
        if (!marks.length || typeof IntersectionObserver !== "function") {
            void tell(slug, token);
            return;
        }
        waiting = new IntersectionObserver(entries => {
            if (!entries.some(entry => entry.isIntersecting)) return;
            waiting?.disconnect();
            waiting = null;
            void tell(slug, token);
        }, { root: scroller, rootMargin: "0px 0px 100% 0px" });
        marks.forEach(mark => waiting?.observe(mark));
    }

    async function tell(slug: string, token: number): Promise<void> {
        const host = section();
        if (!host) return;
        try { await prepare(); } catch { return; }
        const load = window.loadEventsTable;
        if (token !== generation || typeof load !== "function") return;
        const board = host.querySelector<HTMLElement>("#events-root");
        const pageBoard = document.querySelector<HTMLElement>("[data-archived-identities]:not(#athleteHighlights *)");
        if (board && pageBoard && board.dataset["archivedIdentities"] === "[]")
            board.dataset["archivedIdentities"] = pageBoard.dataset["archivedIdentities"] ?? "[]";
        let pending: Promise<void> | undefined;
        scoped(host, () => {
            pending = load(null, false, slug, true, { useSharedEvents: true, sameTab: true, story: { head: latest, tail: first } });
        });
        await pending;
        if (token !== generation) return;
        finish(host, slug);
    }

    function finish(host: HTMLElement, slug: string): void {
        const tbody = host.querySelector<HTMLTableSectionElement>("#eventsTable tbody");
        const rows = [...host.querySelectorAll<HTMLTableRowElement>("#eventsTable tbody tr.main-row")];
        const failed = !!tbody?.querySelector(".events-recovery");
        if (!tbody || (!rows.length && !failed)) return;
        const href = athleteBoardUrl(slug);
        host.querySelectorAll<HTMLAnchorElement>(".athlete-highlights-head").forEach(head => { head.href = href; });
        const hidden = Number(host.querySelector<HTMLElement>("#events-root")?.dataset["storyHidden"]) || 0;
        const oldest = rows.at(-1);
        if (hidden > 0 && oldest) {
            // The folded middle of the story: one mark on the line, its count inside.
            const more = document.createElement("tr");
            more.className = "athlete-highlights-more";
            more.innerHTML = `<td class="col-date"></td><td class="col-avatar"><div class="athlete-td"><a class="athlete-highlights-more-link" href="${href}"><span class="athlete-highlights-count" aria-hidden="true">+${hidden}</span></a></div></td><td class="event-message"></td>`;
            more.querySelector("a")?.setAttribute("aria-label", `${hidden} more highlights`);
            oldest.before(more);
        }
        // A story that arrives above where the reader is looking leaves them there.
        const scroller = host.closest<HTMLElement>(".modal-content");
        const below = host.nextElementSibling;
        const before = below?.getBoundingClientRect().top ?? 0;
        const reading = !!scroller && !!below && before < scroller.getBoundingClientRect().bottom;
        host.hidden = false;
        if (scroller && below && reading) {
            const moved = below.getBoundingClientRect().top - before;
            if (Math.abs(moved) > 0.5) scroller.scrollTop += moved;
        }
    }

    // A tap anywhere on a moment opens it; names and badges keep their own links.
    function openMoment(event: MouseEvent): void {
        if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.defaultPrevented) return;
        const target = event.target instanceof Element ? event.target : null;
        const row = target?.closest<HTMLTableRowElement>("#athleteHighlights tr.main-row");
        if (!row || target?.closest("a, button, .badge-class, .custom-event-details")) return;
        if (window.getSelection()?.toString()) return;
        row.querySelector<HTMLAnchorElement>(".event-stamp-link")?.click();
    }

    // Another athlete named in the story opens in this same dialog.
    function openAthlete(event: MouseEvent): void {
        if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.defaultPrevented) return;
        const link = event.target instanceof Element ? event.target.closest<HTMLAnchorElement>("#athleteHighlights a[href^='/athlete/']") : null;
        const slug = link?.dataset["athleteSlug"];
        if (!link || !slug || typeof window.openAthleteModalBySlug !== "function") return;
        const options = { suppressGuessMyAge: true, fallbackUrl: link.href, returnFocusTo: link };
        if (window.openAthleteModalBySlug(slug, options)) event.preventDefault();
    }

    document.addEventListener("click", openAthlete);
    document.addEventListener("click", openMoment);
    window.LwcAthleteHighlights = { show, reset };
})();
