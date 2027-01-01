// The full leaderboard's sticky headings, sort cues and By Flag transition.
function initializeLeaderboardFeel(): void {
    const main = document.querySelector<HTMLElement>('main[data-leaderboard-page="full"]');
    const board = document.getElementById("athleteLeaderboard");
    const table = board?.querySelector<HTMLTableElement>(":scope > table");
    if (!main || !board || !table?.tHead) return;
    const head = table.tHead;
    const byFlag = document.getElementById("group-flags") as HTMLInputElement | null;

    const root = document.documentElement;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    const motionChanges = window.matchMedia(reduced.media);

    function moving(): boolean {
        return !reduced.matches && root.dataset["lwcMotion"] === "on";
    }

    function token(name: string, fallback: number): number {
        const raw = getComputedStyle(root).getPropertyValue(name).trim();
        const value = parseFloat(raw) * (raw.endsWith("ms") ? 1 : 1000);
        return Number.isFinite(value) && value >= 0 ? value : fallback;
    }

    function ease(name: string): string {
        return getComputedStyle(root).getPropertyValue(name).trim() || "ease";
    }

    function stickyTop(): number {
        const th = head.rows[0]?.cells[0];
        const fromHead = th ? parseFloat(getComputedStyle(th).top) : NaN;
        const fromHeadGroup = parseFloat(getComputedStyle(head).top);
        if (Number.isFinite(fromHead)) return fromHead;
        if (Number.isFinite(fromHeadGroup)) return fromHeadGroup;
        return parseFloat(getComputedStyle(root).getPropertyValue("--site-sticky-height")) || 52;
    }

    // In official order, the pinned rank heading can take the reader
    // back to the first match without resetting any controls.
    const rankButton = head.querySelector<HTMLButtonElement>('th[data-order-key="rank"] button');
    const rankLabel = rankButton?.getAttribute("aria-label");
    rankButton?.addEventListener("click", event => {
        if (event.defaultPrevented || board.dataset["headStuck"] !== "true" || board.classList.contains("leaderboard--ordered")) return;
        event.preventDefault();
        window.scrollBy({ top: Math.floor(table.getBoundingClientRect().top - stickyTop()), behavior: "instant" });
    });

    // Condense the column headings only while they are pinned.
    let headFrame = 0;

    function syncHead(): void {
        headFrame = 0;
        const top = stickyTop();
        const box = table!.getBoundingClientRect();
        const headHeight = head.getBoundingClientRect().height;
        const stuck = box.top < top - 1 && box.bottom > top + headHeight * 2;
        if ((board!.dataset["headStuck"] === "true") !== stuck) {
            // Only the table layout folds a sponsor note. On phones the head
            // is a block and must grow when the score wraps onto a second line.
            head.style.height = stuck && getComputedStyle(head).display === "table-header-group" ? `${headHeight}px` : "";
            board!.dataset["headStuck"] = String(stuck);
        }
        if (rankButton && rankLabel) {
            const jump = stuck && !board!.classList.contains("leaderboard--ordered");
            if (jump && !rankButton.dataset.lwcTip) rankButton.dataset.lwcTip = "Back to first result";
            if (!jump && rankButton.dataset.lwcTip) delete rankButton.dataset.lwcTip;
            const label = jump ? "Rank, back to first result" : rankLabel;
            if (rankButton.getAttribute("aria-label") !== label) rankButton.setAttribute("aria-label", label);
        }
    }

    function queueHead(): void {
        if (!headFrame) headFrame = requestAnimationFrame(syncHead);
    }

    window.addEventListener("scroll", queueHead, { passive: true });
    window.addEventListener("resize", () => {
        // Re-measure the expanded head at the new viewport/zoom in one frame.
        head.style.height = "";
        board.dataset["headStuck"] = "false";
        queueHead();
    }, { passive: true });
    document.addEventListener("lwc:standings-ready", queueHead);
    if (typeof ResizeObserver === "function") new ResizeObserver(queueHead).observe(table);
    queueHead();

    // Move the underline between sort columns and animate direction changes.
    let primary = head.querySelector<HTMLElement>("th[data-order-level='1']");
    let primaryDirection = primary?.dataset["orderDirection"] ?? "";

    function glideHead(): void {
        const next = head.querySelector<HTMLElement>("th[data-order-level='1']");
        const nextDirection = next?.dataset["orderDirection"] ?? "";
        const was = primary;
        const wasDirection = primaryDirection;
        primary = next;
        primaryDirection = nextDirection;
        if (!moving() || !next || typeof next.animate !== "function") return;

        const arrow = next.querySelector<SVGElement>(".order-indicator svg");
        if (was !== next) {
            // Only a jump between two visible columns needs their geometry.
            // Reading it on direction changes would lay out the whole board.
            if (was?.isConnected) {
                const before = was.getBoundingClientRect();
                const primaryBox = next.getBoundingClientRect();
                const dx = before.left - primaryBox.left;
                const sx = before.width / Math.max(1, primaryBox.width);
                try {
                    next.animate(
                        [{ transform: `translateX(${dx}px) scaleX(${sx})` }, { transform: "none" }],
                        { duration: token("--lwc-motion-move", 260), easing: ease("--lwc-ease-standard"), pseudoElement: "::after" });
                } catch {
                    // Older engines without pseudo-element animation simply show the underline.
                }
            }
            arrow?.animate(
                [{ opacity: 0, scale: "0.2", translate: "0 -4px" }, { opacity: 1, scale: "1.15", offset: 0.6 }, { opacity: 1, scale: "1", translate: "0 0" }],
                { duration: token("--lwc-motion-slow", 280), easing: ease("--lwc-ease-standard") });
        } else if (wasDirection && wasDirection !== nextDirection && arrow) {
            arrow.animate(
                [{ scale: "1" }, { scale: "1.25", offset: 0.45 }, { scale: "1" }],
                { duration: token("--lwc-motion-slow", 280), easing: ease("--lwc-ease-standard"), composite: "add" });
        }
    }

    new MutationObserver(glideHead).observe(head, { subtree: true, attributes: true, attributeFilter: ["data-order-level", "data-order-direction"] });

    // By Flag applies its native change immediately. Keep feedback on the
    // resulting surface so a document snapshot cannot swallow the next click.
    let flagAnimation: Animation | null = null;
    const finishFlagMotion = () => { flagAnimation?.cancel(); flagAnimation = null; };
    motionChanges.addEventListener("change", finishFlagMotion);
    window.addEventListener("pagehide", finishFlagMotion);
    byFlag?.addEventListener("change", () => {
        finishFlagMotion();
        if (moving() && typeof board.animate === "function") {
            flagAnimation = board.animate(
                [{ opacity: .85, translate: "0 4px" }, { opacity: 1, translate: "0 0" }],
                { duration: token("--lwc-motion-base", 200), easing: ease("--lwc-ease-enter") });
        }
    });
}

if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", initializeLeaderboardFeel, { once: true });
} else {
    initializeLeaderboardFeel();
}
