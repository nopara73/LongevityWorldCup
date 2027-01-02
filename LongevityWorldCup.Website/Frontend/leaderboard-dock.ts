// Keep the full leaderboard's existing controls in reach. The card and board
// edges drive docking. All geometry is measured on layout, before styles change.
(() => {
    const main = document.querySelector<HTMLElement>('main[data-leaderboard-page="full"]');
    const controls = main?.querySelector<HTMLElement>(".leaderboard-controls");
    const toolbar = controls?.querySelector<HTMLElement>(".leaderboard-toolbar");
    const search = toolbar?.querySelector<HTMLElement>(".search-container");
    const board = document.getElementById("athleteLeaderboard");
    if (!main || !controls || !toolbar || !search || !board || typeof window.matchMedia !== "function") return;

    const root = document.documentElement;
    const paper = window.matchMedia("print");
    const compact = window.matchMedia("(max-width: 768px), (max-width: 932px) and (max-height: 480px) and (orientation: landscape)");
    const order = toolbar.querySelector<HTMLElement>("#leaderboardOrderPanel");
    const sidebar = board.querySelector<HTMLElement>(":scope > .sidebar");
    const panel = sidebar?.querySelector<HTMLElement>(".sidebar-panel");
    const head = board.querySelector<HTMLElement>(":scope > table > thead");
    const flags = board.querySelector<HTMLElement>(":scope > .flag-leaderboard");
    const status = controls.querySelector<HTMLElement>(".leaderboard-controls-status");
    // A sticky element cannot report its original position after it sticks.
    const origin = document.createElement("div");
    origin.className = "lb-dock-origin";
    origin.setAttribute("aria-hidden", "true");
    controls.before(origin);
    const spacer = document.createElement("div");
    spacer.className = "lb-dock-spacer";
    spacer.setAttribute("aria-hidden", "true");
    spacer.hidden = true;
    toolbar.before(spacer);

    type State = "rest" | "docked" | "away";
    let state: State = "rest";
    let dockAt = Infinity;
    let deckAt = Infinity;
    let leaveAt = Infinity;
    let sticky = 52;
    let lead = 0;
    let pad = 0;
    let restHeight = 0;
    let dockHeight = 0;
    let deckHeight = 0;
    let desktopSlot = 0;
    let measuredWidth = 0;
    let measuredHeight = 0;
    let measuredFont = 0;
    let measuredCompact = compact.matches;
    let layoutFrame = 0;
    const px = (value: string) => parseFloat(value) || 0;
    const inlineHeader = () => px(root.style.getPropertyValue("--site-visible-sticky-height")) || px(root.style.getPropertyValue("--site-sticky-height"));
    const locked = () => document.body.classList.contains("no-scroll");
    function put(element: HTMLElement | null, name: string, value: string): void {
        if (element && element.style.getPropertyValue(name) !== value) element.style.setProperty(name, value);
    }

    // Reserve the moving deck's height on the result that will scroll into
    // focus. Inheriting it from the board restyles every athlete on open/close.
    let focusedResult: HTMLElement | null = null;
    function syncFocusedResult(): void {
        put(focusedResult, "--lb-deck-height", deckHeight ? deckHeight + "px" : "");
    }
    board.addEventListener("focusin", event => {
        if (event.target instanceof HTMLElement && event.target.closest("tbody")) {
            focusedResult = event.target;
            syncFocusedResult();
        }
    });
    board.addEventListener("focusout", () => {
        put(focusedResult, "--lb-deck-height", "");
        focusedResult = null;
    });

    // A tap restores focus without a keyboard ring. Follow the returned
    // athlete through rotation, but never pull a reader back after a swipe.
    let returnedResult: HTMLElement | null = null;
    document.getElementById("detailsModal")?.addEventListener("athlete-dialog-closed", () => {
        if (!focusedResult) return;
        returnedResult = focusedResult;
        const controller = new AbortController();
        const stop = () => {
            returnedResult = null;
            controller.abort();
        };
        focusedResult.addEventListener("blur", stop, { signal: controller.signal });
        for (const type of ["pointerdown", "touchstart", "wheel", "keydown", "popstate", "pagehide"]) {
            window.addEventListener(type, stop, { capture: true, passive: true, signal: controller.signal });
        }
    });

    function offsets(): void {
        // Before the toolbar reaches the header the results are still below
        // this inset. Keeping it ready avoids restyling the heads and focus
        // clearance every time a reader crosses the edge of the card.
        const held = Number.isFinite(dockAt) && state !== "away";
        const top = held ? (sticky + dockHeight) + "px" : "";
        put(sidebar, "--board-sticky-top", top);
        for (const element of [head, flags]) {
            put(element, "--board-sticky-top", top);
            put(element, "--lb-deck-height", deckHeight ? deckHeight + "px" : "");
        }
        // On desktop the toolbar can cover a focused filter as well as a result.
        const clearance = !compact.matches && Number.isFinite(dockAt) ? dockHeight + "px" : "";
        put(board, "--lb-result-clearance", clearance);
        put(status, "--lb-result-clearance", clearance);
        syncFocusedResult();
        put(root, "scroll-padding-top", compact.matches && held ? "calc(var(--site-sticky-height, 3.25rem) + " + dockHeight + "px)" : "");
    }

    function setState(next: State): void {
        if (state === next) return;
        const awayChanged = state === "away" || next === "away";
        state = next;
        const fixed = next !== "rest";
        spacer.hidden = !fixed || !compact.matches;
        if (!compact.matches && next === "docked" && !desktopSlot) desktopSlot = dockHeight;
        if (next === "rest") {
            desktopSlot = 0;
            put(controls!, "--lb-slot-adjustment", "");
        }
        toolbar!.classList.toggle("is-tools-only", fixed && lead > 0);
        toolbar!.classList.toggle("is-docked", fixed);
        toolbar!.classList.toggle("is-away", next === "away");
        if (awayChanged) offsets();
    }

    // WebKit resets the viewport before the print media event. Keep the
    // last board position from the existing layout and scroll-end updates.
    let screenY = 0;
    paper.addEventListener?.("change", event => {
        if (!event.matches && !locked() && window.scrollY !== screenY)
            window.scrollTo({ top: screenY, behavior: "instant" });
    });

    function updateAt(y: number): void {
        if (locked() || paper.matches) return;
        screenY = y;
        if ((compact.matches || y < deckAt) && sidebar?.classList.contains("docked-deck")) {
            sidebar.classList.remove("docked-deck");
        }
        if (y <= dockAt) setState("rest");
        else if (y > leaveAt && !toolbar!.contains(document.activeElement)) setState("away");
        else setState("docked");
    }
    const update = () => updateAt(window.scrollY);

    // Each observer fires when the bottom of its element passes the measured
    // line. Scrolling between those two edges needs no dock script at all.
    function crossing(element: HTMLElement): (line: number) => void {
        let observer: IntersectionObserver | undefined;
        let previous = NaN;
        return line => {
            if (typeof IntersectionObserver !== "function") return;
            const edge = Math.round(line);
            if (previous === edge) return;
            previous = edge;
            observer?.disconnect();
            observer = new IntersectionObserver(update, { rootMargin: -edge + "px 0px " + edge + "px 0px" });
            observer.observe(element);
        };
    }
    const watchCard = crossing(origin);
    const watchBoard = crossing(board);
    if (typeof IntersectionObserver !== "function") window.addEventListener("scroll", update, { passive: true });
    else window.addEventListener("scrollend", update, { passive: true });
    toolbar.addEventListener("focusout", () => { if (window.scrollY > leaveAt) requestAnimationFrame(update); });

    // On a landscape phone the keyboard can cover an undocked search field
    // without changing the layout viewport. Only correct a resize, never a
    // manual scroll through the matches.
    const revealSearch = () => {
        const field = document.activeElement;
        if (!search.contains(field) || !(field instanceof HTMLInputElement) || locked() || state !== "rest") return;
        const bottom = (window.lwcPopupBottom?.(field) ?? window.innerHeight) - 12;
        const delta = field.getBoundingClientRect().bottom - bottom;
        if (delta > 0) window.scrollBy({ top: Math.ceil(delta), behavior: "instant" });
    };
    window.visualViewport?.addEventListener("resize", revealSearch);
    window.addEventListener("resize", revealSearch);

    function measure(): void {
        layoutFrame = 0;
        // A hidden toolbar would replace the space reserved for it on screen.
        if (paper.matches) return;
        // A profile locks the board in a fixed, scrolled body. Refit its
        // toolbar on rotation before measuring the return row for the fade.
        const behindProfile = document.body.classList.contains("athlete-scroll-locked");
        if (locked() && !behindProfile) return;
        const font = px(getComputedStyle(root).fontSize) || 16;
        const width = window.innerWidth;
        const sizeChanged = width !== measuredWidth || font !== measuredFont || compact.matches !== measuredCompact;
        if (behindProfile && !sizeChanged) return;
        if (state !== "rest" && sizeChanged && (compact.matches || measuredCompact)) {
            // At a new size measure the wrapped rankings in their natural place.
            dockAt = Infinity;
            setState("rest");
            offsets();
            scheduleLayout();
            return;
        }
        const resized = sizeChanged || measuredHeight !== window.innerHeight;
        measuredWidth = width;
        measuredHeight = window.innerHeight;
        measuredFont = font;
        measuredCompact = compact.matches;
        const resting = state === "rest";
        const y = behindProfile ? document.body.scrollTop : window.scrollY;
        const marker = origin.getBoundingClientRect();
        const left = compact.matches ? controls!.getBoundingClientRect().left + controls!.clientLeft : 0;
        const innerWidth = compact.matches ? controls!.clientWidth : 0;
        const box = toolbar!.getBoundingClientRect();
        const anchorTop = compact.matches ? (resting ? box.top : spacer.getBoundingClientRect().top)
            : marker.top + controls!.clientTop;
        const results = board!.getBoundingClientRect();
        const headHeight = head?.getBoundingClientRect().height || 52;
        // The normal height is already in CSS. Allow a pixel for the border.
        const normalHead = px(getComputedStyle(board!).getPropertyValue("--leaderboard-head-height"));
        const strip = order && !order.hidden ? order.getBoundingClientRect() : null;
        const tools = (strip && strip.height > 0 ? strip.top : box.bottom) - box.top;
        deckHeight = !compact.matches && sidebar?.classList.contains("expanded") ? panel?.offsetHeight || 0 : 0;
        sticky = inlineHeader() || px(getComputedStyle(root).getPropertyValue("--site-sticky-height")) || 52;

        if (!compact.matches) {
            lead = 0;
            pad = 0;
            dockHeight = box.height;
            if (desktopSlot && sizeChanged) desktopSlot = dockHeight;
            put(controls!, "--lb-status-height", (status?.offsetHeight || 0) + "px");
            // Opening Sort can make the sticky toolbar taller. Keep its original
            // place in the document until the visitor applies a change.
            if (desktopSlot) put(controls!, "--lb-slot-adjustment", (desktopSlot - dockHeight) + "px");
        } else if (resting) {
            lead = Math.max(0, search!.getBoundingClientRect().top - box.top);
            pad = lead > 0 ? font / 2 : 0;
            const style = getComputedStyle(toolbar!);
            const start = Math.max(0, box.left + px(style.borderLeftWidth) + px(style.paddingLeft) - left);
            const finish = Math.max(0, left + innerWidth - box.right + px(style.borderRightWidth) + px(style.paddingRight));
            const margins = [style.marginTop, style.marginBottom] as const;
            // The compact phone row replaces the card's bottom padding. An
            // open order strip also extends through that padding on each band.
            const stripMargin = order && strip?.height ? -pad - px(getComputedStyle(order).marginBottom) : 0;
            restHeight = box.height;
            put(spacer, "height", restHeight + "px");
            dockHeight = lead > 0 ? box.height - lead - px(style.paddingBottom) + 2 * pad + stripMargin : box.height;
            put(spacer, "margin-top", margins[0]);
            put(spacer, "margin-bottom", margins[1]);
            put(toolbar!, "--lb-dock-pad-start", start + "px");
            put(toolbar!, "--lb-dock-pad-end", finish + "px");
            put(toolbar!, "--lb-dock-pad-block", pad + "px");
        } else {
            // Remember the new natural height without displacing the row being read.
            restHeight += box.height - dockHeight;
            dockHeight = box.height;
        }
        if (compact.matches) {
            put(toolbar!, "--lb-dock-left", left + "px");
            put(toolbar!, "--lb-dock-width", innerWidth + "px");
        }
        const toolHeight = resting ? tools - lead + 2 * pad : tools;
        const roomy = toolHeight <= window.innerHeight / 4 + (resting ? 0 : 2);
        controls!.classList.toggle("dock-too-tall", !roomy);
        const start = anchorTop + lead - sticky - pad;
        dockAt = roomy ? start + y : Infinity;
        deckAt = results.top + y - sticky - (roomy ? dockHeight : 0);
        leaveAt = results.bottom + y - sticky - dockHeight - headHeight - 60;
        // On the way back up, put an open overlay above the first result
        // as soon as the table reaches its natural position below the tools.
        const enteringDeck = sidebar?.classList.contains("docked-deck");
        watchCard(marker.bottom - (enteringDeck ? deckAt - y : start));
        watchBoard(sticky + dockHeight + headHeight + 60);
        // Reserve extra space for wrapped headings after measuring. Changing
        // an inherited offset restyles every row, even on first load.
        put(board, "--lb-focus-head-height", headHeight > normalHead + 1 ? Math.ceil(headHeight) + "px" : "");
        offsets();
        updateAt(y);
        // Native sticky surfaces share these measurements. Until they exist,
        // the full board retains its ordinary in-flow controls and filters.
        if (!main!.classList.contains("has-dock-layout")) main!.classList.add("has-dock-layout");
        // The first pass can temporarily undock the toolbar. Only the
        // completed layout has the right clearance for the focused row.
        if (resized && returnedResult && returnedResult === focusedResult && !window.LwcPointer?.refitResult(returnedResult)) {
            returnedResult.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "instant" });
        }
        if (window.lwcInitialJump && !window.lwcInitialJump.aborted && location.hash.startsWith("#rank-")) {
            document.dispatchEvent(new Event("lwc:standings-layout"));
        }
    }

    function scheduleLayout(): void {
        if (!layoutFrame) layoutFrame = requestAnimationFrame(measure);
    }
    window.addEventListener("resize", scheduleLayout, { passive: true });
    if (typeof ResizeObserver === "function") {
        const observer = new ResizeObserver(scheduleLayout);
        for (const element of [main, controls, toolbar, board, head, panel, status]) if (element) observer.observe(element);
    }
    if (typeof MutationObserver === "function") {
        let wasLocked = locked();
        new MutationObserver(() => {
            const now = locked();
            if (wasLocked && !now) scheduleLayout();
            wasLocked = now;
        }).observe(document.body, { attributes: true, attributeFilter: ["class"] });
        new MutationObserver(() => {
            const height = inlineHeader();
            if (!height || Math.abs(height - sticky) <= 0.5) return;
            sticky = height;
            offsets();
            scheduleLayout();
        }).observe(root, { attributes: true, attributeFilter: ["style"] });
    }

    let selection = "";
    let drawer: { selection: string; y: number } | null = null;
    let landing = 0;
    function firstResult(): void {
        if (landing) return;
        landing = requestAnimationFrame(() => {
            landing = 0;
            // Keyboard removal hands focus to a surviving chip after filtering.
            // Jumping to the results would bury it under the dock.
            if (document.activeElement?.matches(".leaderboard-selection-chip:focus-visible")) return;
            const y = window.scrollY;
            // Opening Sort can change the toolbar before its resize callback runs.
            // The compact toolbar still in flow needs its predicted docked height.
            const toolbarHeight = compact.matches && state === "rest" ? dockHeight : toolbar!.getBoundingClientRect().height;
            const nextRestHeight = restHeight + (toolbarHeight - dockHeight);
            const extra = spacer.hidden ? 0 : nextRestHeight - px(spacer.style.height);
            // The card ends at the results in both views and is outside the By Flag entrance animation.
            const resultsTop = y + (compact.matches ? controls!.getBoundingClientRect().bottom + extra
                : origin.getBoundingClientRect().top + controls!.offsetHeight);
            const hasToolbar = Number.isFinite(dockAt);
            const target = Math.max(hasToolbar ? Math.ceil(dockAt) + 1 : 0,
                Math.floor(resultsTop - sticky - (hasToolbar ? toolbarHeight : 0) - measuredFont / 2));
            if (extra) put(spacer, "height", nextRestHeight + "px");
            if (desktopSlot) {
                desktopSlot = toolbarHeight;
                put(controls!, "--lb-slot-adjustment", "");
            }
            if (Math.abs(y - target) > 1) window.scrollTo({ top: target, behavior: "instant" });
        });
    }

    // Looking something up from deep in the board is a detour. Coming back to a
    // selection brings back the athlete who was being read there, at the same
    // height. From the top there is nothing to come back to, and a reader who
    // settles more than a screen away from where a detour landed, or goes back up
    // to the controls at the top of the page, has a new place.
    type Place = { name: string; top: number; slot: number; width: number; height: number };
    const places = new Map<string, Place>();
    let reading: { selection: string; place: Place } | null = null;
    let landed = NaN;
    let noteTimer = 0;
    let letGo: (() => void) | null = null;
    const rows = () => [...board.querySelectorAll<HTMLElement>(":scope > table > tbody > tr[data-athlete-name]")];
    // Rows can be mid-reorder. Their layout place, not their animated one.
    const layoutTop = (row: HTMLElement) => {
        const parent = row.offsetParent;
        return parent ? parent.getBoundingClientRect().top + row.offsetTop : row.getBoundingClientRect().top;
    };
    const covered = () => locked() || /\b(athlete-scroll-locked|site-menu-open|sidebar-drawer-open)\b/.test(document.body.className);
    function note(): void {
        noteTimer = 0;
        if (covered() || paper.matches) return;
        const y = window.scrollY;
        // A few results make the page too short to stay where the detour landed.
        const wentUp = landed > dockAt && y <= dockAt && landed - y > 24
            && root.scrollHeight - window.innerHeight >= landed;
        if (Number.isFinite(landed) && (wentUp || Math.abs(y - landed) > window.innerHeight)) {
            places.clear();
            landed = NaN;
        }
        reading = null;
        if (!Number.isFinite(dockAt) || y <= dockAt || y > leaveAt) return;
        // The middle of what the docked toolbar leaves in view.
        const line = (toolbar!.getBoundingClientRect().bottom + window.innerHeight) / 2;
        const row = rows().find(candidate => {
            const box = candidate.getBoundingClientRect();
            return box.height > 0 && box.bottom > line;
        });
        if (row) reading = { selection, place: { name: row.dataset["athleteName"] ?? "", top: layoutTop(row), slot: desktopSlot,
            width: window.innerWidth, height: window.innerHeight } };
    }
    // A turned phone shows other rows without scrolling.
    const noteSoon = () => {
        clearTimeout(noteTimer);
        noteTimer = window.setTimeout(note, 150);
    };
    window.addEventListener("scroll", noteSoon, { passive: true });
    window.addEventListener("resize", noteSoon, { passive: true });

    // Leaving a selection keeps the place read in it. Returns whether the board
    // came back to a selection with a kept place and so to that place.
    function detour(previous: string): boolean {
        letGo?.();
        if (reading?.selection === previous) {
            places.delete(previous);
            places.set(previous, reading.place);
            if (places.size > 8) places.delete(places.keys().next().value!);
        }
        reading = null;
        const place = places.get(selection);
        places.delete(selection);
        landed = NaN;
        // Where this selection landed, after any jump to its first result.
        requestAnimationFrame(() => requestAnimationFrame(() => { landed = window.scrollY; }));
        return !!place && returnTo(place);
    }

    // The same row at the same height, held while late portraits and the
    // restored rows settle above it, until the reader moves. It lands after the
    // rows' first layout and after the empty result's own Clear search has
    // brought the board's top into view.
    function returnTo(place: Place): boolean {
        const row = rows().find(candidate => candidate.dataset["athleteName"] === place.name && candidate.getClientRects().length > 0);
        if (!row) return false;
        // The toolbar's place in the document is the one it had there, so an
        // order strip left open closes without moving the row.
        if (desktopSlot && place.slot && !compact.matches) {
            desktopSlot = place.slot;
            put(controls!, "--lb-slot-adjustment", (desktopSlot - dockHeight) + "px");
        }
        // A turned phone keeps the row at the same share of the screen, below
        // the docked toolbar and above the bottom edge.
        const top = window.innerWidth === place.width ? place.top
            : Math.min(Math.max(sticky + dockHeight, place.top * window.innerHeight / place.height),
                window.innerHeight - row.offsetHeight);
        let y = NaN;
        let spot = NaN;
        const align = () => {
            const shift = layoutTop(row) - top;
            const now = layoutTop(row) + window.scrollY;
            // The page moved and the row did not: the scrollbar or find in page,
            // which send no input the hold could hear.
            if (Math.abs(now - spot) < 1 && Math.abs(window.scrollY - y) > 1) {
                letGo?.();
                return;
            }
            if (Math.abs(shift) > 0.5) window.scrollTo({ top: window.scrollY + shift, behavior: "instant" });
            spot = now;
            y = window.scrollY;
        };
        const observer = typeof ResizeObserver === "function" ? new ResizeObserver(align) : null;
        const inputs = ["wheel", "touchstart", "pointerdown", "keydown"];
        const stop = () => letGo?.();
        const timer = window.setTimeout(stop, 3000);
        let frame = 0;
        const hold = () => {
            frame = requestAnimationFrame(hold);
            align();
        };
        letGo = () => {
            observer?.disconnect();
            cancelAnimationFrame(frame);
            clearTimeout(timer);
            inputs.forEach(type => window.removeEventListener(type, stop, true));
            letGo = null;
        };
        inputs.forEach(type => window.addEventListener(type, stop, { capture: true, passive: true }));
        frame = requestAnimationFrame(() => {
            observer?.observe(board!);
            hold();
        });
        return true;
    }

    if (panel && typeof MutationObserver === "function") {
        new MutationObserver(() => {
            if (panel.hasAttribute("aria-modal")) {
                if (state === "docked") drawer ??= { selection, y: window.scrollY };
            } else if (drawer) {
                if (drawer.selection !== selection && !detour(drawer.selection)) firstResult();
                else if (window.scrollY !== drawer.y) window.scrollTo({ top: drawer.y, behavior: "instant" });
                drawer = null;
            }
        }).observe(panel, { attributes: true, attributeFilter: ["aria-modal"] });
    }
    document.addEventListener("lwc:standings-ready", event => {
        const detail = (event as CustomEvent<{ selection: string; selectionChanged: boolean; fromControls: boolean; fromDockedFilters: boolean }>).detail;
        // The initial rank link lands immediately after hydration. A cached
        // response can finish before the browser runs our first layout frame.
        if (!detail?.fromControls && location.hash.startsWith("#rank-")) {
            if (layoutFrame) cancelAnimationFrame(layoutFrame);
            measure();
        } else {
            offsets();
        }
        if (typeof ResizeObserver !== "function") scheduleLayout();
        if (!detail) return;
        const previous = selection;
        selection = detail.selection;
        if (detail.selectionChanged && detail.fromControls && !drawer && detour(previous)) return;
        if (detail.selectionChanged && detail.fromControls && (state === "docked" || detail.fromDockedFilters) && !drawer) firstResult();
    });
    scheduleLayout();
})();
