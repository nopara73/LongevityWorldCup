// Group history screenshots and keep linked standings in view as the page loads.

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
        window.LwcHistoryTimeline = { refresh: () => markStanding(false) };
        const visit = performance.getEntriesByType("navigation")[0] as PerformanceNavigationTiming | undefined;
        markStanding(visit?.type !== "back_forward" && !window.lwcInitialJump?.aborted);
        window.addEventListener("load", alignStanding, { once: true });
        window.addEventListener("hashchange", () => markStanding(true));
    }

    let markedStanding: HTMLElement | null = null;
    let landing: AbortController | null = null;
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
        if (!reduced.matches) row.classList.add("is-landing");
        const controller = new AbortController();
        landing = controller;
        for (const type of ["wheel", "touchstart", "pointerdown", "keydown", "beforeinput", "input", "pagehide"]) {
            window.addEventListener(type, () => controller.abort(), { capture: true, passive: true, signal: controller.signal });
        }
        alignStanding();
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
