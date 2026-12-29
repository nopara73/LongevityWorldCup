// Working the full leaderboard table by hand.
//
// - Column heads condense once they stick under the site header, and a hairline
//   under them tracks how far through the board you are.
// - The ordered column's underline glides from the previous column, and its
//   arrow grows in or turns over instead of swapping.
// - The ranking tabs share one ink bar that slides to the chosen tab.
// - Row changes retain readable names while the controller settles their new order.
// - On phones a rank rail on the edge shows where you are in the long list and
//   scrubs or jumps to rank anchors and the Pro/Amateur boundary.
// - Switching By Flag updates immediately with a short settling cue.
//
// Classic script for the full /leaderboard page only. It never replaces the
// page's own handlers: rows keep their identity and nothing waits on an animation. Motion follows
// the shared gate (first trusted press) and prefers-reduced-motion keeps all of
// it off; the rail still works without motion.

// The full leaderboard's head reserves space while the server rows are parsed.
declare const rankRailViewport: MediaQueryList;
declare function reserveRankRail(count: number, fontSize?: string): boolean;

function initializeLeaderboardFeel(): void {
    const main = document.querySelector<HTMLElement>('main[data-leaderboard-page="full"]');
    const board = document.getElementById("athleteLeaderboard");
    const table = board?.querySelector<HTMLTableElement>(":scope > table");
    if (!main || !board || !table || !table.tHead || !table.tBodies[0]) return;
    const head = table.tHead;
    const body = table.tBodies[0];
    const byFlag = document.getElementById("group-flags") as HTMLInputElement | null;

    const root = document.documentElement;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    const motionChanges = window.matchMedia(reduced.media);
    const rowSelector = "tr[data-athlete-name]";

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

    function shownRows(): HTMLTableRowElement[] {
        return Array.from(body.querySelectorAll<HTMLTableRowElement>(rowSelector))
            .filter(row => !row.hidden && row.style.display !== "none" && row.getAttribute("aria-hidden") !== "true");
    }

    // 1) Column heads: condense once stuck, with a progress hairline under them.
    const progress = document.createElement("div");
    progress.className = "lb-head-progress";
    progress.setAttribute("aria-hidden", "true");
    board.append(progress);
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
        if (!stuck) return;
        const travelled = top + headHeight - box.top;
        const span = Math.max(1, box.height - window.innerHeight + top + headHeight);
        const fraction = Math.min(1, Math.max(0, travelled / span));
        progress.style.left = `${box.left}px`;
        progress.style.width = `${box.width}px`;
        progress.style.top = `${top + headHeight - 2}px`;
        progress.style.setProperty("--lb-progress", fraction.toFixed(4));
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
    queueHead();

    // 2) Ordered column: the underline glides from the previous column and the
    //    arrow grows in or turns over.
    let primary = head.querySelector<HTMLElement>("th[data-order-level='1']");
    let primaryBox = primary?.getBoundingClientRect() ?? null;
    let primaryDirection = primary?.dataset["orderDirection"] ?? "";

    function glideHead(): void {
        const next = head.querySelector<HTMLElement>("th[data-order-level='1']");
        const nextDirection = next?.dataset["orderDirection"] ?? "";
        const before = primary?.getBoundingClientRect() ?? null;
        const was = primary;
        const wasDirection = primaryDirection;
        primary = next;
        primaryDirection = nextDirection;
        primaryBox = next?.getBoundingClientRect() ?? null;
        if (!moving() || !next || !primaryBox || typeof next.animate !== "function") return;

        const arrow = next.querySelector<SVGElement>(".order-indicator svg");
        if (was !== next) {
            if (before && was && was.isConnected) {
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

    // 3) Ranking tabs: one ink bar slides between them.
    const chips = main.querySelector<HTMLElement>(".leaderboard-view-switcher .view-switcher-chips");
    const ink = document.createElement("span");
    ink.className = "lb-tab-ink";
    ink.setAttribute("aria-hidden", "true");
    let inkPlaced = false;

    function placeInk(): void {
        if (!chips) return;
        const checked = chips.querySelector<HTMLInputElement>("input[name='leaderboardView']:checked");
        const label = checked ? chips.querySelector<HTMLElement>(`label[for='${checked.id}']`) : null;
        if (!label || !label.getClientRects().length) {
            ink.style.opacity = "0";
            return;
        }
        const animate = inkPlaced && moving();
        ink.classList.toggle("is-gliding", animate);
        ink.style.opacity = "1";
        ink.style.width = `${label.offsetWidth}px`;
        ink.style.transform = `translate(${label.offsetLeft}px, ${label.offsetTop + label.offsetHeight - 3}px)`;
        inkPlaced = true;
    }

    if (chips) {
        chips.append(ink);
        chips.classList.add("has-ink");
        chips.addEventListener("change", () => requestAnimationFrame(placeInk));
        // Restored and URL-driven selections change checked without an event.
        new MutationObserver(records => {
            if (records.some(record => record.target !== ink)) requestAnimationFrame(placeInk);
        }).observe(chips, { subtree: true, attributes: true, attributeFilter: ["checked", "class"] });
        if (typeof ResizeObserver === "function") new ResizeObserver(() => { inkPlaced = false; placeInk(); }).observe(chips);
        document.addEventListener("click", () => requestAnimationFrame(placeInk), true);
        window.addEventListener("pageshow", () => requestAnimationFrame(placeInk));
        window.addEventListener("popstate", () => requestAnimationFrame(placeInk));
        placeInk();
    }

    // Row motion is owned by the leaderboard controller on both board surfaces.

    // 6) Phone rank rail: where you are in the long list, and a way to jump.
    const rail = document.createElement("div");
    rail.className = "lb-rail";
    rail.setAttribute("aria-label", "Rank navigation");
    rail.setAttribute("role", "navigation");
    rail.inert = true;
    const track = document.createElement("div");
    track.className = "lb-rail-track";
    const thumb = document.createElement("span");
    thumb.className = "lb-rail-thumb";
    thumb.setAttribute("aria-hidden", "true");
    // While scrubbing, a balloon beside the pointer shows the selected athlete.
    const balloon = document.createElement("div");
    balloon.className = "lb-rail-balloon";
    balloon.setAttribute("aria-hidden", "true");
    const balloonPicture = document.createElement("img");
    balloonPicture.alt = "";
    balloonPicture.decoding = "async";
    balloonPicture.addEventListener("load", () => {
        if (balloonPicture.currentSrc === balloonPicture.src) balloonPicture.style.visibility = "";
    });
    balloonPicture.addEventListener("error", () => { balloonPicture.hidden = true; });
    const balloonRank = document.createElement("strong");
    const balloonName = document.createElement("span");
    balloon.append(balloonPicture, balloonRank, balloonName);
    rail.append(track, thumb, balloon);
    document.body.append(rail);
    let balloonRow: HTMLTableRowElement | null = null;
    let railRows: HTMLTableRowElement[] = [];
    let railFrame = 0;
    let railHide = 0;
    let scrubbing = false;
    let scrubIndex: number | null = null;
    let railDirty = true;
    let railField = false;
    let railFont = "";
    let tickKey = "";
    let placedTrackHeight = -1;
    let activePointer: number | null = null;
    let captureTarget: HTMLElement | null = null;
    let pointerStartY = 0;
    let suppressClick = false;
    let balloonAnimation: Animation | null = null;

    function finishBalloonMotion(): void {
        balloonAnimation?.cancel();
        balloonAnimation = null;
    }

    function endScrub(event?: PointerEvent): void {
        if (event && event.pointerId !== activePointer) return;
        const pointer = activePointer;
        activePointer = null;
        if (scrubbing || event?.type === "pointercancel") suppressClick = true;
        scrubbing = false;
        scrubIndex = null;
        rail.classList.remove("is-scrubbing");
        finishBalloonMotion();
        if (pointer !== null && captureTarget?.hasPointerCapture(pointer)) captureTarget.releasePointerCapture(pointer);
        captureTarget = null;
        queueRail();
    }

    function hideRail(): void {
        window.clearTimeout(railHide);
        if (activePointer !== null) endScrub();
        finishBalloonMotion();
        if (!rail.inert) {
            rail.classList.remove("is-visible", "is-scrubbing");
            rail.inert = true;
        }
        scrubbing = false;
    }

    function rankOf(row: HTMLTableRowElement): string {
        return row.querySelector(".rank")?.textContent?.trim() || row.dataset["rank"] || "";
    }

    function buildRail(): void {
        railDirty = false;
        balloonRow = null;
        railFont = getComputedStyle(root).fontSize;
        railRows = rankRailViewport.matches && !byFlag?.checked ? shownRows() : [];
        const count = railRows.length;
        if (!reserveRankRail(count, railFont)) {
            railRows = [];
            tickKey = "";
            if (track.childElementCount) track.replaceChildren();
            hideRail();
            return;
        }
        // Place the fixed scrubber inside the board, including with classic scrollbars.
        const inset = document.documentElement.clientWidth - board!.getBoundingClientRect().right;
        rail.style.right = `${inset + 2}px`;
        const stops = [0, 0.25, 0.5, 0.75, 1].map(fraction => Math.min(count - 1, Math.round(fraction * (count - 1))));
        const marks = [...new Set(stops)].map(index => ({ index, section: false }));
        const separator = body.querySelector<HTMLTableRowElement>("tr.tier-separator");
        if (separator && separator.getAttribute("aria-hidden") !== "true" && separator.style.display !== "none" && separator.getClientRects().length) {
            const after = railRows.findIndex(row => row.compareDocumentPosition(separator) & Node.DOCUMENT_POSITION_PRECEDING);
            if (after > 0) {
                marks.push({ index: after, section: true });
            }
        }
        marks.sort((a, b) => a.index - b.index);
        const key = JSON.stringify(marks.map(mark => [mark.index, mark.section, rankOf(railRows[mark.index]!)]));
        // Resizing the viewport or sticky header must not detach a focused tick.
        if (key === tickKey) return;
        tickKey = key;
        placedTrackHeight = -1;
        track.replaceChildren(...marks.map(({ index, section }) => {
            const tick = document.createElement("button");
            tick.type = "button";
            tick.className = `lb-rail-tick${section ? " is-section" : ""}`;
            const rank = rankOf(railRows[index]!);
            tick.textContent = section ? "" : rank;
            tick.setAttribute("aria-label", section ? `Jump to Amateur, rank ${rank}` : `Jump to rank ${rank}`);
            tick.dataset["index"] = String(index);
            return tick;
        }));
    }

    function placeTicks(): boolean {
        // Keep boundary and rank targets distinct even when their ranks are
        // close. Scrubbing still uses the continuous row index scale.
        const height = track.clientHeight;
        if (height === placedTrackHeight) return true;
        const ticks = Array.from(track.querySelectorAll<HTMLButtonElement>("button"));
        if (height < (ticks.length - 1) * 44) return false;
        placedTrackHeight = height;
        const positions = ticks.map(tick => Number(tick.dataset["index"]) / (railRows.length - 1) * height);
        for (let i = 1; i < positions.length; i++) positions[i] = Math.max(positions[i]!, positions[i - 1]! + 44);
        if (positions.length) positions[positions.length - 1] = Math.min(positions[positions.length - 1]!, height);
        for (let i = positions.length - 2; i >= 0; i--) positions[i] = Math.min(positions[i]!, positions[i + 1]! - 44);
        ticks.forEach((tick, i) => { tick.style.top = `${positions[i]}px`; });
        return true;
    }

    function railActive(sticky: number, headHeight: number): boolean {
        if (!board!.classList.contains("has-rank-rail") || byFlag?.checked) return false;
        const box = table!.getBoundingClientRect();
        const headTop = head.getBoundingClientRect().top;
        // The last jump can reach the document's scroll limit before its row
        // reaches the header. Keep engaged navigation available to return up.
        const engaged = activePointer !== null || rail.contains(document.activeElement);
        const bottomLimit = engaged ? sticky + headHeight + 1 : window.innerHeight * 0.6;
        // Docking the tools raises the column-head inset. Keep the rank rail's
        // original entry point so it doesn't wake up while crossing the toolbar.
        const siteHeader = parseFloat(root.style.getPropertyValue("--site-sticky-height")) || 52;
        return headTop <= sticky + 2 && box.top <= (engaged ? sticky : siteHeader) + 2 && box.bottom > bottomLimit
            && !document.querySelector("dialog[open], .modal[style*='display: block'], .sidebar-overlay.active");
    }

    function showBalloon(current: HTMLTableRowElement, rank: string, position: number): void {
        if (current !== balloonRow) {
            balloonRow = current;
            const portrait = current.querySelector<HTMLImageElement>("img.portrait");
            const src = portrait?.currentSrc || portrait?.src || "";
            balloonPicture.hidden = !src;
            if (src && balloonPicture.src !== src) {
                // Never pair the previous portrait with the next name while it loads.
                balloonPicture.style.visibility = "hidden";
                balloonPicture.src = src;
            }
            balloonRank.textContent = rank;
            balloonName.textContent = current.dataset["athleteName"] || "";
            finishBalloonMotion();
            if (moving() && typeof balloonRank.animate === "function") {
                try {
                    balloonAnimation = balloonRank.animate([{ transform: "translateY(40%)", opacity: 0.2 }, { transform: "none", opacity: 1 }],
                        { duration: 140, easing: "cubic-bezier(0.2, 0, 0, 1)" });
                } catch { /* Optional motion must not interrupt rank navigation. */ }
            }
        }
        const halfBalloon = balloon.offsetHeight / 2;
        const thumbTop = track.offsetTop + position * placedTrackHeight;
        balloon.style.top = `${Math.max(halfBalloon, Math.min(rail.clientHeight - halfBalloon, thumbTop))}px`;
    }

    function currentIndex(line: number): number {
        // A scrub can select the last row even if it can't reach the header.
        let low = 0;
        let high = railRows.length - 1;
        if (scrubIndex !== null) return Math.min(scrubIndex, high);
        while (low < high) {
            const mid = (low + high) >> 1;
            // The rank sits in the middle of the row. Once it passes under
            // the head, a sliver of the portrait shouldn't keep it selected.
            const row = railRows[mid]!.getBoundingClientRect();
            if (row.top + row.height / 2 < line) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    function syncRail(): void {
        railFrame = 0;
        // A short phone search temporarily uses a second body. Keep the
        // original rail and column widths ready for the unchanged ranking.
        if (body.hasAttribute("data-search-paused")) {
            hideRail();
            if (track.isConnected) track.remove();
            return;
        }
        if (!track.isConnected) rail.prepend(track);
        if (railDirty) buildRail();
        if (!railRows.length) return;
        const sticky = stickyTop();
        const headHeight = head.getBoundingClientRect().height;
        const line = sticky + headHeight + 8;
        // Keep the rank in the reserved end of the column head. Only the
        // marker travels along the track, leaving every jump label readable.
        rail.style.top = `${Math.round(line + 4)}px`;
        thumb.style.top = `${-12 - headHeight / 2}px`;
        if (!railActive(sticky, headHeight) || !placeTicks()) {
            hideRail();
            return;
        }
        // The first rank below a held own row is the one in view.
        const selected = currentIndex(line + (window.LwcOwnRow?.heldTop() ?? 0));
        const current = railRows[selected]!;
        const rank = rankOf(current);
        const position = selected / (railRows.length - 1);
        if (thumb.textContent !== rank) thumb.textContent = rank;
        track.style.setProperty("--rank-position", `${position * 100}%`);
        if (scrubbing) showBalloon(current, rank, position);
        if (rail.inert) {
            rail.classList.add("is-visible");
            rail.inert = false;
        }
        window.clearTimeout(railHide);
        if (activePointer === null && !rail.contains(document.activeElement)) railHide = window.setTimeout(hideRail, 1600);
    }

    function queueRail(): void {
        if (!railFrame) railFrame = requestAnimationFrame(syncRail);
    }

    // A newly visible name above the destination can wrap after the jump.
    // Correct only that landing, and never pull a user back after they scroll.
    let landing: { row: HTMLTableRowElement; y: number; offset: number } | null = null;
    function rowTop(row: HTMLTableRowElement): number {
        return window.LwcOwnRow?.slotTop(row) ?? row.getBoundingClientRect().top;
    }

    function alignLanding(): void {
        const target = landing;
        landing = null;
        if (!target || Math.abs(window.scrollY - target.y) > 1 || !target.row.isConnected) return;
        const delta = rowTop(target.row) - target.offset;
        if (Math.abs(delta) > 1) window.scrollBy({ top: delta, behavior: "instant" });
    }

    function jumpTo(index: number, smooth: boolean): void {
        if (body.hasAttribute("data-search-paused")) return;
        if (railDirty) buildRail();
        const row = railRows[Math.max(0, Math.min(railRows.length - 1, index))];
        if (!row || !row.getClientRects().length) return;
        if (scrubbing) scrubIndex = Math.max(0, Math.min(railRows.length - 1, index));
        const offset = stickyTop() + head.getBoundingClientRect().height + (index === 0 ? 0 : 4)
            + (window.LwcOwnRow?.clearance(row) ?? 0);
        const y = rowTop(row) + window.scrollY - offset;
        const animate = smooth && moving();
        landing = board!.classList.contains("leaderboard--ordered") ? { row, y, offset } : null;
        if (landing && animate) window.addEventListener("scrollend", alignLanding, { once: true });
        window.scrollTo({ top: y, behavior: animate ? "smooth" : "instant" });
        queueRail();
    }

    function indexAt(clientY: number): number {
        const box = track.getBoundingClientRect();
        const fraction = Math.min(1, Math.max(0, (clientY - box.top) / Math.max(1, box.height)));
        return Math.round(fraction * (railRows.length - 1));
    }

    rail.addEventListener("pointerdown", event => {
        if (!(event.target instanceof Element) || event.button !== 0 || !event.isPrimary || activePointer !== null || rail.inert) return;
        const tick = event.target.closest<HTMLElement>(".lb-rail-tick");
        activePointer = event.pointerId;
        pointerStartY = event.clientY;
        suppressClick = false;
        captureTarget = tick || rail;
        captureTarget.setPointerCapture(event.pointerId);
        window.clearTimeout(railHide);
        if (tick) return; // Keep native tap, click and keyboard activation.
        scrubbing = true;
        rail.classList.add("is-scrubbing");
        jumpTo(indexAt(event.clientY), false);
        event.preventDefault();
    });
    rail.addEventListener("click", event => {
        if (suppressClick && event.detail !== 0) { event.preventDefault(); return; }
        const tick = event.target instanceof Element ? event.target.closest<HTMLButtonElement>("button.lb-rail-tick") : null;
        if (tick) jumpTo(Number(tick.dataset["index"]), true);
    });
    rail.addEventListener("focusin", () => window.clearTimeout(railHide));
    rail.addEventListener("focusout", queueRail);
    rail.addEventListener("pointermove", event => {
        if (event.pointerId !== activePointer) return;
        if (!scrubbing && Math.abs(event.clientY - pointerStartY) >= 4) {
            scrubbing = true;
            rail.classList.add("is-scrubbing");
        }
        if (scrubbing) jumpTo(indexAt(event.clientY), false);
    });
    rail.addEventListener("pointerup", endScrub);
    rail.addEventListener("pointercancel", endScrub);
    rail.addEventListener("lostpointercapture", endScrub);

    window.addEventListener("scroll", queueRail, { passive: true });
    const refreshRail = () => { railDirty = true; queueRail(); queueHead(); requestAnimationFrame(placeInk); };
    const invalidateRows = () => { landing = null; refreshRail(); };
    // The controller signals in-place rank, filter and metric changes. Also
    // catch row replacements during loading or recovery, without remeasuring
    // the rail for portrait frames or badge updates inside individual rows.
    document.addEventListener("lwc:standings-ready", event => {
        if (body.hasAttribute("data-search-paused") || (railField && (event as CustomEvent).detail?.restoredField)) {
            landing = null;
            queueHead();
            queueRail();
        } else {
            railField = Boolean((event as CustomEvent).detail?.fullField);
            invalidateRows();
        }
    });
    new MutationObserver(invalidateRows).observe(body, { childList: true });
    window.addEventListener("resize", () => { endScrub(); invalidateRows(); }, { passive: true });
    window.visualViewport?.addEventListener("resize", () => { endScrub(); queueRail(); }, { passive: true });
    motionChanges.addEventListener("change", finishBalloonMotion);
    window.addEventListener("pagehide", hideRail);
    if (typeof ResizeObserver === "function") {
        new ResizeObserver(() => {
            if (landing && Math.abs(window.scrollY - landing.y) <= 1) alignLanding();
            if (rankRailViewport.matches && railFont !== getComputedStyle(root).fontSize) railDirty = true;
            queueHead();
            queueRail();
        }).observe(table);
        const geometry = new ResizeObserver(queueRail);
        geometry.observe(head);
        geometry.observe(track);
    }
    queueRail();

    // By Flag applies its native change immediately. Keep feedback on the
    // resulting surface so a document snapshot cannot swallow the next click.
    let flagAnimation: Animation | null = null;
    const finishFlagMotion = () => { flagAnimation?.cancel(); flagAnimation = null; };
    motionChanges.addEventListener("change", finishFlagMotion);
    window.addEventListener("pagehide", finishFlagMotion);
    byFlag?.addEventListener("change", () => {
        invalidateRows();
        finishFlagMotion();
        if (moving() && typeof board.animate === "function") {
            flagAnimation = board.animate(
                [{ opacity: .85, translate: "0 4px" }, { opacity: 1, translate: "0 0" }],
                { duration: token("--lwc-motion-base", 200), easing: ease("--lwc-ease-enter") });
        }
    });
    invalidateRows();
}

if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", initializeLeaderboardFeel, { once: true });
} else {
    initializeLeaderboardFeel();
}
