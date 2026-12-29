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

    // The profile scrolls inside the dialog. On an uncached Back, its story
    // is still hidden when the browser would normally restore the scroll.
    type StoryReturn = { slug: string; href: string; more: boolean; top: number };

    function readReturn(): StoryReturn | null {
        const visit = performance.getEntriesByType("navigation")[0] as PerformanceNavigationTiming | undefined;
        if (visit?.type !== "back_forward") return null;
        const season = window.lwcReadingState?.restored?.lwcSeasonLink;
        if (season) return season.source === "#athleteHighlights" && !window.lwcInitialJump?.aborted
            ? { ...season, href: new URL(season.href, location.href).href, more: false } : null;
        if (history.state?.storyReturn) return history.state.storyReturn;
        // WebKit can restore the entry without history.state. Never borrow a
        // position from another visit, even to the same athlete.
        const key = window.navigation?.currentEntry?.key;
        if (!key) return null;
        try {
            const saved = JSON.parse(sessionStorage.getItem("athleteStoryReturn") || "null");
            return saved?.key === key ? saved.storyReturn : null;
        } catch { return null; }
    }

    let returning = readReturn();
    if (returning) {
        const controller = new AbortController();
        const cancel = () => {
            returning = null;
            controller.abort();
        };
        for (const type of ["pointerdown", "wheel", "keydown", "beforeinput", "input", "touchstart", "popstate", "pagehide"]) {
            window.addEventListener(type, cancel, { capture: true, passive: true, signal: controller.signal });
        }
    }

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

    function reset(): void {
        generation += 1;
        waiting?.disconnect();
        waiting = null;
        const host = section();
        if (!host) return;
        host.hidden = true;
        host.querySelector("table tbody")?.replaceChildren();
        const board = host.querySelector<HTMLElement>(".events-board");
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
        if (returning?.slug === slug || !marks.length || typeof IntersectionObserver !== "function") {
            void tell(slug, token);
            return;
        }
        waiting = new IntersectionObserver(entries => {
            if (!entries.some(entry => entry.isIntersecting)) return;
            if (token !== generation) return;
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
        // Build the table only for readers who reach it. Profile changes
        // replace the rows and link destination, keeping the same header.
        let board = host.querySelector<HTMLElement>(".events-board");
        if (!board) {
            const container = document.createElement("div");
            container.id = "events-embed-root";
            board = document.createElement("div");
            board.className = "events-board";
            const pageBoard = document.getElementById("events-root");
            board.dataset["archivedIdentities"] = pageBoard?.dataset["archivedIdentities"] ?? host.dataset["archivedIdentities"] ?? "[]";
            board.innerHTML = `<table>
                <thead><tr><th colspan="3"><div class="header-bar">
                    <a class="athlete-highlights-head" href="/events">Highlights<i class="fa-solid fa-arrow-right" aria-hidden="true"></i></a>
                </div></th></tr></thead>
                <tbody></tbody>
            </table>`;
            container.append(board);
            host.append(container);
        }
        await load(null, false, slug, true, {
            useSharedEvents: true, sameTab: true,
            story: { root: board, head: latest, tail: first, retry: () => { void tell(slug, token); } }
        });
        if (token !== generation) return;
        finish(host, slug);
    }

    function finish(host: HTMLElement, slug: string): void {
        const tbody = host.querySelector<HTMLTableSectionElement>("table tbody");
        const rows = [...host.querySelectorAll<HTMLTableRowElement>("table tbody tr.main-row")];
        const failed = !!tbody?.querySelector(".events-recovery");
        if (!tbody || (!rows.length && !failed)) return;
        const href = athleteBoardUrl(slug);
        host.querySelector(".athlete-highlights-head")?.setAttribute("href", href);
        const hidden = Number(host.querySelector<HTMLElement>(".events-board")?.dataset["storyHidden"]) || 0;
        const oldest = rows.at(-1);
        if (hidden > 0 && oldest) {
            // The folded middle of the story: one mark on the line, its count inside.
            const more = document.createElement("tr");
            more.className = "athlete-highlights-more";
            more.innerHTML = `<td class="col-date"></td><td class="col-avatar"><div class="athlete-td"><a class="athlete-highlights-more-link" href="${href}"><span class="athlete-highlights-count" aria-hidden="true">+${hidden}</span></a></div></td><td class="event-message"></td>`;
            more.querySelector("a")?.setAttribute("aria-label", `${hidden} more highlights`);
            oldest.before(more);
        }
        // A story that arrives above where the reader is looking leaves them there:
        // the focused control or whatever is under the mouse, or else the line under
        // the pinned header. One arriving below a result they are reading opens beneath it.
        const scroller = host.closest<HTMLElement>(".modal-content");
        const below = host.nextElementSibling;
        const before = below?.getBoundingClientRect().top ?? 0;
        const line = Math.max(scroller?.getBoundingClientRect().top ?? 0,
            scroller?.querySelector("#modalStickyHeader")?.getBoundingClientRect().bottom ?? 0);
        const topOnScreen = (element: Element | null | undefined): number => {
            if (!element || !scroller?.contains(element) || host.contains(element)) return 0;
            const top = element.getBoundingClientRect().top;
            return top >= line && top < scroller.getBoundingClientRect().bottom ? top : 0;
        };
        // A tap leaves :hover behind on a touchscreen; only a real pointer counts.
        const hovered = scroller && window.matchMedia("(hover: hover)").matches
            ? [...scroller.querySelectorAll(":hover")].at(-1) : null;
        const look = Math.max(line + 24, topOnScreen(document.activeElement), topOnScreen(hovered));
        const reading = !!scroller && !!below && before <= look;
        host.hidden = false;
        if (returning?.slug === slug && scroller && !scroller.classList.contains("guess-mode")) {
            const saved = returning;
            returning = null;
            const link = [...host.querySelectorAll<HTMLAnchorElement>("a[href]")].find(a =>
                a.href === saved.href && a.classList.contains("athlete-highlights-more-link") === saved.more)
                ?? host.querySelector<HTMLElement>(".events-recovery button, .athlete-highlights-head");
            if (link) {
                link.focus({ preventScroll: true });
                scroller.scrollBy({ top: link.getBoundingClientRect().top - saved.top, behavior: "instant" });
                link.scrollIntoView({ block: "nearest", behavior: "instant" });
                return;
            }
        }
        if (scroller && below && reading) {
            const moved = below.getBoundingClientRect().top - before;
            if (Math.abs(moved) > 0.5) scroller.scrollTop += moved;
        }
    }

    // A tap anywhere on a moment opens it; names and badges keep their own links.
    function openMoment(event: MouseEvent): void {
        if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.defaultPrevented) return;
        const target = event.target instanceof Element ? event.target : null;
        const link = target?.closest<HTMLAnchorElement>("#athleteHighlights a[href^='/events?']");
        if (link) {
            const storyReturn: StoryReturn = {
                slug: history.state?.athlete, href: link.href, more: link.classList.contains("athlete-highlights-more-link"),
                top: link.getBoundingClientRect().top
            };
            history.replaceState({ ...history.state, storyReturn }, "");
            const key = window.navigation?.currentEntry?.key;
            if (key) {
                try { sessionStorage.setItem("athleteStoryReturn", JSON.stringify({ key, storyReturn })); }
                catch { /* The history entry is sufficient in most browsers. */ }
            }
            return;
        }
        const row = target?.closest<HTMLTableRowElement>("#athleteHighlights tr.main-row");
        if (!row || target?.closest("a, button, .badge-class, .custom-event-details")) return;
        if (window.getSelection()?.toString()) return;
        row.querySelector<HTMLAnchorElement>(".event-stamp-link")?.click();
    }

    // Another athlete named in the story opens in this same dialog.
    function openAthlete(event: MouseEvent): void {
        if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.defaultPrevented) return;
        const link = event.target instanceof Element ? event.target.closest<HTMLAnchorElement>("#athleteHighlights a[href^='/athlete/']") : null;
        const slug = link?.dataset["athleteSlug"] || link?.pathname.split("/")[2];
        if (!link || !slug || link.matches(".badge-overflow-count") || typeof window.openAthleteModalBySlug !== "function") return;
        const options = { suppressGuessMyAge: true, fallbackUrl: link.href, returnFocusTo: link };
        if (window.openAthleteModalBySlug(slug, options)) event.preventDefault();
    }

    document.addEventListener("click", openAthlete);
    document.addEventListener("click", openMoment);
    window.LwcAthleteHighlights = { show, reset };
})();
