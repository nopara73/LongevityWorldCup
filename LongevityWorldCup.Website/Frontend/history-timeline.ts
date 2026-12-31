// Group history screenshots and keep linked standings in view as the page loads.

interface SeasonReading {
    readonly id: string;
    readonly top: number;
    readonly row: string | undefined;
}

interface LwcHistoryTimelineApi {
    readonly reading: () => SeasonReading | null;
    readonly refresh: () => void;
}

interface Window {
    LwcHistoryTimeline: LwcHistoryTimelineApi;
}

(() => {
    if (window.LwcHistoryTimeline) return;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");

    // Group adjacent screenshots without changing their order.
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
                    card.classList.add("history-evidence-card");
                    card.style.setProperty("--evidence-tilt", `${index++ % 2 ? 1.1 : -1.3}deg`);
                    strip.appendChild(card);
                    card = next;
                }
                strip.dataset["count"] = String(strip.childElementCount);
            }
        }
        for (const strip of document.querySelectorAll<HTMLElement>(".history-evidence")) {
            strip.addEventListener("focusin", event => {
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
    }

    function start(): void {
        const timeline = document.querySelector<HTMLElement>(".documentation-timeline");
        if (!timeline) return;
        const entries = Array.from(timeline.querySelectorAll<HTMLElement>(":scope > .documentation-timeline-entry"));
        if (!entries.length) return;
        gatherEvidence(entries);

        window.addEventListener("resize", () => {
            alignStanding();
            // The same focused print can move into a snap strip without a focusin event.
            const print = document.activeElement;
            if (!print?.matches(".history-evidence-card > img:focus-visible")) return;
            requestAnimationFrame(() => {
                if (document.activeElement === print) {
                    print.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "instant" });
                }
            });
        });
        // Late font and image layout may move a linked result.
        new ResizeObserver(alignStanding).observe(timeline, { box: "border-box" });
        window.LwcHistoryTimeline = { reading, refresh: () => markStanding(false) };
        const visit = performance.getEntriesByType("navigation")[0] as PerformanceNavigationTiming | undefined;
        markStanding(visit?.type !== "back_forward" && !window.lwcInitialJump?.aborted);
        window.addEventListener("load", alignStanding, { once: true });
        window.addEventListener("hashchange", () => {
            markStanding(true);
            if (markedStanding && restored !== null) requestAnimationFrame(focusRestoredStanding);
        });
        // The reader can move again between Back, Forward and reload. Capture
        // their latest position before the browser switches entries.
        window.navigation?.addEventListener("navigate", event => {
            if (event.destination.sameDocument && event.navigationType !== "replace") rememberReading();
        });
        window.addEventListener("pagehide", rememberReading);
    }

    function reading(): SeasonReading | null {
        return markedStanding && { id: markedStanding.id, top: scrollY, row: visibleStanding()?.id };
    }

    function rememberReading(): void {
        const key = window.navigation?.currentEntry?.key;
        if (!key || !markedStanding) return;
        try { sessionStorage.setItem("seasonReading", JSON.stringify({ key, ...reading() })); }
        catch { /* The Contents link also saves the position in history. */ }
    }

    function readingPosition(id: string): SeasonReading | null {
        const key = window.navigation?.currentEntry?.key;
        if (key) {
            try {
                const visit = JSON.parse(sessionStorage.getItem("seasonReading") || "null");
                if (visit?.key === key && Number.isFinite(visit.top)) {
                    sessionStorage.removeItem("seasonReading");
                    return visit;
                }
            } catch { /* Storage is optional. */ }
        }
        const saved = history.state?.seasonReading;
        return saved?.id === id && Number.isFinite(saved.top) ? saved : null;
    }

    let markedStanding: HTMLElement | null = null;
    let landing: AbortController | null = null;
    let restored: SeasonReading | null = null;
    function markStanding(arriving: boolean): void {
        let id = "";
        try { id = decodeURIComponent(location.hash.slice(1)); } catch { /* invalid fragment */ }
        const row = /^season-\d{4}-rank-[1-9]\d*$/.test(id) ? document.getElementById(id) : null;
        if (row === markedStanding) return;
        landing?.abort();
        markedStanding?.removeAttribute("aria-current");
        markedStanding?.classList.remove("is-landing");
        markedStanding = row;
        if (!row) return;
        row.setAttribute("aria-current", "location");
        if (!arriving) return;
        restored = readingPosition(id);
        if (restored === null && !reduced.matches) row.classList.add("is-landing");
        const controller = new AbortController();
        landing = controller;
        for (const type of ["wheel", "touchstart", "pointerdown", "keydown", "beforeinput", "input", "pagehide"]) {
            window.addEventListener(type, () => controller.abort(), { capture: true, passive: true, signal: controller.signal });
        }
        alignStanding();
    }

    function visibleStanding(): HTMLElement | undefined {
        const row = markedStanding;
        if (!row?.parentElement) return;
        const inset = parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--documentation-anchor-offset")) || 0;
        const visible = (item: HTMLElement) => {
            const box = item.getBoundingClientRect();
            // Native scroll alignment can leave a fractional pixel at either edge.
            return Math.round(box.top) >= Math.round(inset) && Math.round(box.bottom) <= innerHeight;
        };
        return visible(row) ? row : Array.from(row.parentElement.querySelectorAll("tr")).find(visible);
    }

    function restoredStanding(): HTMLElement | null {
        const row = restored?.row && document.getElementById(restored.row);
        return row && row.parentElement === markedStanding?.parentElement ? row : null;
    }

    // Without a focus target, Page Up can stay in Contents and Tab jumps
    // back to the original rank even when it is several screens away.
    function focusRestoredStanding(): void {
        if (landing?.signal.aborted || !document.activeElement?.matches("body, .documentation-timeline-heading")) return;
        const target = restoredStanding() ?? visibleStanding();
        if (!target) return;
        target.tabIndex = -1;
        target.focus({ preventScroll: true });
    }

    // Keep the winning margin in view. Show the heading if it fits, otherwise
    // keep the preceding athlete and as much of the rest of the table as fits.
    let pending = false;
    function alignStanding(): void {
        if (pending || !landing || landing.signal.aborted) return;
        pending = true;
        requestAnimationFrame(() => {
            pending = false;
            const row = markedStanding;
            if (!row || landing?.signal.aborted || !row.matches(":target")) return;
            if (restored !== null) {
                window.scrollTo({ top: restored.top, behavior: "instant" });
                // After rotation the same scroll position can be in another chapter.
                restoredStanding()?.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "instant" });
                return;
            }
            const box = row.getBoundingClientRect();
            if (!box.height) return;
            const inset = parseFloat(getComputedStyle(row).scrollMarginTop) || 0;
            const padding = parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0;
            const room = Math.max(0, document.documentElement.clientHeight - padding - inset - box.height);
            const heading = row.closest(".documentation-timeline-entry")?.querySelector("h3");
            const above = row.previousElementSibling;
            const toHeading = heading ? box.top - heading.getBoundingClientRect().top : Infinity;
            const sheet = row.closest(".documentation-table")?.getBoundingClientRect();
            const toAbove = above ? box.top - above.getBoundingClientRect().top : 0;
            const toFill = sheet ? room + box.height - (sheet.bottom - box.top) - 16 : 0;
            const context = toHeading <= room * 0.8 ? toHeading : Math.min(Math.max(toAbove, toFill), room);
            const delta = box.top - padding - inset - context;
            if (Math.abs(delta) > 1) window.scrollBy({ top: delta, behavior: "instant" });
        });
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start, { once: true });
    else start();
})();
