// History timeline as a living line (generated docs pages with a timeline).
//
// history-timeline.css owns the look; this classic script only measures:
// - The rail fills in accent up to the reading line as the page scrolls, and
//   stops at "today", the point between the last past entry and the first
//   announced one. Past that point the rail is dashed: the future.
// - Entries the reader has passed light their marker; the one in hand is
//   current and its date pill turns solid.
// - A large year watermark sticks beside the timeline and rolls to the year
//   of the current entry (the year comes from the entry's own date).
//
// Nothing here changes wording or the document. Reduced motion keeps the
// states and drops the travel.

interface LwcHistoryTimelineApi {
    readonly refresh: () => void;
}

interface Window {
    LwcHistoryTimeline: LwcHistoryTimelineApi;
}

(() => {
    if (window.LwcHistoryTimeline) return;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");

    // Evidence strip: the screenshots in an entry (old leaderboards, posters)
    // gather into one row of cards under its story, instead of each running the
    // full column width. The cards keep their images, so they still open in the
    // shared image reader. Each card leans slightly, like a print pinned to the
    // timeline, and straightens under the pointer. The first time a visit
    // reaches an entry, its strip deals the cards in; returning to the page
    // later in the visit shows them settled. The strip owns this arrival, so
    // its cards leave the document's own fade-in (documentation.js).
    const PRINTS_DEALT = "lwc:history-prints-dealt";
    function gatherEvidence(entries: readonly HTMLElement[]): void {
        const isPicture = (node: Element | null): node is HTMLElement =>
            node instanceof HTMLElement && node.tagName === "P"
            && node.children.length === 1 && node.firstElementChild?.tagName === "IMG"
            && !node.textContent?.trim();
        for (const entry of entries) {
            let index = 0;
            for (const child of Array.from(entry.children)) {
                if (!isPicture(child) || child.parentElement?.classList.contains("history-evidence")) continue;
                const strip = document.createElement("div");
                strip.className = "history-evidence";
                child.before(strip);
                let card: Element | null = child;
                while (isPicture(card)) {
                    const next: Element | null = card.nextElementSibling;
                    card.classList.remove("documentation-reveal", "is-instant");
                    card.classList.add("history-evidence-card");
                    card.style.setProperty("--evidence-tilt", `${index++ % 2 ? 1.1 : -1.3}deg`);
                    card.style.setProperty("--evidence-index", String(strip.childElementCount));
                    strip.appendChild(card);
                    card = next;
                }
                strip.dataset["count"] = String(strip.childElementCount);
            }
        }
        const strips = Array.from(document.querySelectorAll<HTMLElement>(".history-evidence"));
        let dealtBefore = false;
        try { dealtBefore = sessionStorage.getItem(PRINTS_DEALT) === "1"; } catch { /* storage unavailable */ }
        const settle = (strip: Element): void => {
            strip.classList.remove("is-dealt");
            strip.classList.add("is-settled");
        };
        for (const strip of strips) {
            strip.addEventListener("focusin", event => {
                settle(strip);
                const image = event.target;
                if (!(image instanceof HTMLElement) || !image.matches("img:focus-visible")) return;
                const view = window.visualViewport;
                if (view && view.scale > 1) requestAnimationFrame(() => {
                    // Let the strip snap first. A print can be inside it but
                    // almost entirely outside the magnified part of the page.
                    if (document.activeElement !== image) return;
                    const r = image.getBoundingClientRect();
                    if (r.left >= view.offsetLeft && r.right <= view.offsetLeft + view.width
                        && r.top >= view.offsetTop && r.bottom <= view.offsetTop + view.height) return;
                    // Balance the sticky header's padding when centering the print.
                    image.style.scrollMarginBottom = getComputedStyle(document.documentElement).scrollPaddingTop;
                    image.scrollIntoView({ block: "center", inline: "center", behavior: "instant" });
                    image.style.removeProperty("scroll-margin-bottom");
                });
                if (strip.scrollWidth <= strip.clientWidth) return;
                // Native focus scrolling can snap back to the previous print
                // when only a sliver of the next one is visible.
                const bounds = strip.getBoundingClientRect();
                const photo = image.getBoundingClientRect();
                if (photo.left < bounds.left + 6 || photo.right > bounds.right - 6) {
                    strip.scrollBy({ left: photo.left - bounds.left - 8, behavior: "instant" });
                }
            });
        }
        if (dealtBefore || reduced.matches || !("IntersectionObserver" in window)) {
            strips.forEach(settle);
            return;
        }
        const observer = new IntersectionObserver(seen => {
            for (const item of seen) {
                if (!item.isIntersecting) continue;
                observer.unobserve(item.target);
                if (item.target.classList.contains("is-settled")) continue;
                if (item.boundingClientRect.top < window.innerHeight - 88) settle(item.target);
                else item.target.classList.add("is-dealt");
                if (!dealtBefore) {
                    dealtBefore = true;
                    try { sessionStorage.setItem(PRINTS_DEALT, "1"); } catch { /* storage unavailable */ }
                }
            }
        }, { rootMargin: "0px 0px 112px 0px" });
        strips.forEach(strip => observer.observe(strip));
        reduced.addEventListener?.("change", () => {
            if (!reduced.matches) return;
            observer.disconnect();
            strips.forEach(settle);
        });
    }

    // The fixed reader fills the layout viewport. After a pinch, anchor its
    // controls to the smaller, movable part of the page in view.
    function fitEvidenceReader(): void {
        const view = window.visualViewport;
        if (!view) return;
        const fit = (event?: Event): void => {
            const reader = document.querySelector<HTMLElement>("dialog.lwc-viewer[open]");
            if (!reader) return;
            reader.toggleAttribute("data-history-zoom", view.scale > 1);
            if (view.scale <= 1) return;
            reader.style.setProperty("--history-left", view.offsetLeft + "px");
            reader.style.setProperty("--history-top", view.offsetTop + "px");
            reader.style.setProperty("--history-width", view.width + "px");
            reader.style.setProperty("--history-height", view.height + "px");

            // Zoom can fold two rows into a scrolling toolbar without moving
            // focus. Reveal its active button on resize, leaving panning alone.
            if (event?.type === "scroll") return;
            const control = document.activeElement;
            const toolbar = control?.closest<HTMLElement>(".lwc-viewer-toolbar");
            if (control && toolbar) requestAnimationFrame(() => {
                if (document.activeElement !== control || toolbar.scrollWidth <= toolbar.clientWidth) return;
                const button = control.getBoundingClientRect();
                const bounds = toolbar.getBoundingClientRect();
                const left = button.left < bounds.left + 6 ? button.left - bounds.left - 6
                    : Math.max(0, button.right - bounds.right + 6);
                toolbar.scrollBy({ left, behavior: "instant" });
            });
        };
        // The reader normally suppresses vertical keys. Let them scroll
        // the failure message while focus is in the recovery panel.
        const readError = (event: KeyboardEvent): void => {
            if (view.scale > 1 && ["PageUp", "PageDown", "ArrowUp", "ArrowDown"].includes(event.key))
                event.stopPropagation();
        };
        view.addEventListener("resize", fit);
        view.addEventListener("scroll", fit);
        document.addEventListener("focusin", event => {
            const control = event.target;
            if (!(control instanceof HTMLElement) || !control.closest("dialog.lwc-viewer[open]")) return;
            // showModal focuses the stage before the viewer measures the print.
            fit();
            control.closest<HTMLElement>(".lwc-viewer-feedback")?.addEventListener("keydown", readError);
        });
    }

    function start(): void {
        const timeline = document.querySelector<HTMLElement>(".documentation-timeline");
        if (!timeline) return;
        const entries = Array.from(timeline.querySelectorAll<HTMLElement>(":scope > .documentation-timeline-entry"));
        if (!entries.length) return;
        timeline.dataset.live = "";
        gatherEvidence(entries);
        fitEvidenceReader();

        // Decorations (all aria-hidden).
        const fill = document.createElement("span");
        fill.className = "documentation-timeline-fill";
        const future = document.createElement("span");
        future.className = "documentation-timeline-future";
        const now = document.createElement("span");
        now.className = "documentation-timeline-now";
        const yearHost = document.createElement("span");
        yearHost.className = "documentation-timeline-year";
        const yearFace = document.createElement("span");
        yearFace.className = "documentation-timeline-year-face";
        yearHost.appendChild(yearFace);
        [fill, future, now, yearHost].forEach(el => el.setAttribute("aria-hidden", "true"));
        timeline.prepend(yearHost);
        timeline.append(fill, future, now);

        const yearOf = (entry: HTMLElement): string =>
            (entry.querySelector(".documentation-timeline-date")?.textContent || "").match(/\d{4}/)?.[0] || "";
        const firstAnnounced = entries.findIndex(entry => entry.classList.contains("is-announced"));

        let shownYear = "";
        let yearAnimation: Animation | null = null;
        function settleYear(): void {
            yearAnimation?.cancel();
            yearAnimation = null;
            yearFace.textContent = shownYear;
        }
        function rollYear(year: string): void {
            if (year === shownYear) return;
            const goingUp = shownYear !== "" && year < shownYear;
            shownYear = year;
            yearAnimation?.cancel();
            if (reduced.matches || !yearFace.textContent || typeof yearFace.animate !== "function") { settleYear(); return; }
            const out = yearFace.animate(
                [{ transform: "none", opacity: 1 }, { transform: `translateY(${goingUp ? 40 : -40}%)`, opacity: 0 }],
                { duration: 160, easing: "cubic-bezier(.3,0,1,1)" }
            );
            yearAnimation = out;
            out.onfinish = () => {
                if (yearAnimation !== out) return;
                yearFace.textContent = year;
                yearAnimation = yearFace.animate(
                    [{ transform: `translateY(${goingUp ? -40 : 40}%)`, opacity: 0 }, { transform: "none", opacity: 1 }],
                    { duration: 320, easing: "cubic-bezier(.2,0,0,1)" }
                );
            };
        }

        let queued = false;
        function measure(): void {
            queued = false;
            const tr = timeline!.getBoundingClientRect();
            const nodeY = (entry: HTMLElement): number => {
                const pill = entry.querySelector<HTMLElement>(".documentation-timeline-date");
                const r = (pill || entry).getBoundingClientRect();
                return r.top + r.height / 2 - tr.top;
            };
            const ys = entries.map(nodeY);
            const railTop = ys[0] ?? 0;
            const railEnd = ys[ys.length - 1] ?? tr.height;
            // "Today" sits between the last past entry and the first announced one.
            const lastPast = firstAnnounced > 0 ? ys[firstAnnounced - 1]! : railEnd;
            const nowY = firstAnnounced > 0 ? (lastPast + ys[firstAnnounced]!) / 2 : railEnd;
            const reading = window.innerHeight * 0.42 - tr.top;
            const progress = Math.max(railTop, Math.min(nowY, reading));
            timeline!.style.setProperty("--timeline-rail-top", `${railTop}px`);
            timeline!.style.setProperty("--timeline-progress", `${progress - railTop}px`);
            timeline!.style.setProperty("--timeline-now", `${nowY}px`);
            timeline!.style.setProperty("--timeline-end", `${railEnd}px`);
            timeline!.classList.toggle("has-future", firstAnnounced > 0);
            timeline!.classList.toggle("is-now-reached", reading >= nowY);

            let current = -1;
            ys.forEach((y, index) => { if (y <= reading) current = index; });
            entries.forEach((entry, index) => {
                entry.classList.toggle("is-passed", index <= current);
                entry.classList.toggle("is-current", index === current);
            });
            rollYear(yearOf(entries[Math.max(0, current)]!));
        }
        const schedule = (): void => { if (!queued) { queued = true; requestAnimationFrame(measure); } };
        window.addEventListener("scroll", schedule, { passive: true });
        window.addEventListener("resize", () => {
            schedule();
            // The same focused print can move into a snap strip without a focusin event.
            const print = document.activeElement;
            if (!print?.matches(".history-evidence-card > img:focus-visible")) return;
            requestAnimationFrame(() => {
                if (document.activeElement === print) {
                    print.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "instant" });
                }
            });
        });
        window.addEventListener("pageshow", schedule);
        window.addEventListener("pagehide", settleYear);
        reduced.addEventListener?.("change", () => { if (reduced.matches) settleYear(); });
        new ResizeObserver(schedule).observe(timeline);
        timeline.addEventListener("load", schedule, true);
        measure();

        window.LwcHistoryTimeline = { refresh: schedule };
    }

    // A season badge or result leads to /history#season-2025-rank-3: that athlete's
    // row in the season's final table. As #rank-N does on the board, the row is
    // marked and arrives with context above it: the season's own heading when the
    // table fits that far, otherwise as much of the table as ends on screen, and at
    // least the athlete just ahead.
    let markedStanding: HTMLElement | null = null;
    function landOnStanding(arriving: boolean, pulse = true): void {
        let id = "";
        try { id = decodeURIComponent(window.location.hash.slice(1)); } catch { /* not a standing */ }
        const row = /^season-\d{4}-rank-[1-9]\d*$/.test(id) ? document.getElementById(id) : null;
        if (row !== markedStanding) {
            markedStanding?.removeAttribute("aria-current");
            markedStanding?.classList.remove("is-landing");
            row?.setAttribute("aria-current", "location");
            markedStanding = row;
        }
        if (!row || !arriving || !row.getClientRects().length) return;
        row.style.scrollMarginTop = "";
        const inset = parseFloat(getComputedStyle(row).scrollMarginTop) || 0;
        const padding = parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0;
        const box = row.getBoundingClientRect();
        const room = document.documentElement.clientHeight - padding - inset - box.height;
        const heading = row.closest(".documentation-timeline-entry")?.querySelector("h3");
        const above = row.previousElementSibling;
        const toHeading = heading ? box.top - heading.getBoundingClientRect().top : Infinity;
        const sheet = row.closest(".documentation-table")?.getBoundingClientRect();
        const toAbove = above ? box.top - above.getBoundingClientRect().top : 0;
        const toFill = sheet ? room + box.height - (sheet.bottom - box.top) - 16 : 0;
        const context = toHeading <= room * 0.8 ? toHeading : Math.min(Math.max(toAbove, toFill), Math.max(0, room));
        row.style.scrollMarginTop = `${inset + context}px`;
        row.scrollIntoView({ block: "start", inline: "nearest", behavior: "instant" });
        if (!pulse) return;
        row.classList.remove("is-landing");
        if (!reduced.matches) {
            void row.offsetWidth;
            row.classList.add("is-landing");
        }
    }
    function startStandings(): void {
        landOnStanding(true);
        // Prints and fonts above can still change the page's height as it loads.
        let moved = false;
        const stay = (): void => { moved = true; };
        for (const type of ["wheel", "touchstart", "keydown", "pointerdown"]) window.addEventListener(type, stay, { once: true, passive: true });
        window.addEventListener("load", () => { if (!moved) landOnStanding(true, false); }, { once: true });
        window.addEventListener("hashchange", () => landOnStanding(true));
        window.addEventListener("pageshow", () => landOnStanding(false));
    }

    const begin = (): void => { start(); startStandings(); };
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", begin, { once: true });
    else begin();
})();
