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
    const compact = window.matchMedia("(max-width: 768px), (max-width: 932px) and (max-height: 480px) and (orientation: landscape)");
    const order = toolbar.querySelector<HTMLElement>("#leaderboardOrderPanel");
    const sidebar = board.querySelector<HTMLElement>(":scope > .sidebar");
    const panel = sidebar?.querySelector<HTMLElement>(".sidebar-panel");
    const head = board.querySelector<HTMLElement>(":scope > table > thead");
    const spacer = document.createElement("div");
    spacer.className = "lb-dock-spacer";
    spacer.setAttribute("aria-hidden", "true");
    spacer.hidden = true;
    toolbar.before(spacer);

    type State = "rest" | "docked" | "away";
    let state: State = "rest";
    let dockAt = Infinity;
    let leaveAt = Infinity;
    let sticky = 52;
    let lead = 0;
    let pad = 0;
    let restHeight = 0;
    let dockHeight = 0;
    let measuredWidth = 0;
    let measuredFont = 0;
    let layoutFrame = 0;
    let rail: HTMLElement | null = null;
    let flagHeads: NodeListOf<HTMLElement> | undefined;
    const px = (value: string) => parseFloat(value) || 0;
    const inlineHeader = () => px(root.style.getPropertyValue("--site-visible-sticky-height")) || px(root.style.getPropertyValue("--site-sticky-height"));
    const locked = () => document.body.classList.contains("no-scroll");
    function put(element: HTMLElement | null, name: string, value: string): void {
        if (element && element.style.getPropertyValue(name) !== value) element.style.setProperty(name, value);
    }

    function offsets(): void {
        // Before the toolbar reaches the header the results are still below
        // this inset. Keeping it ready avoids restyling the heads and focus
        // clearance every time a reader crosses the edge of the card.
        const held = Number.isFinite(dockAt) && state !== "away";
        const top = held ? (sticky + dockHeight) + "px" : "";
        for (const element of [head, sidebar]) put(element, "--board-sticky-top", top);
        for (const element of flagHeads ?? []) put(element, "--board-sticky-top", top);
        rail ??= document.querySelector<HTMLElement>(".lb-rail");
        put(rail, "--lb-dock-height", held ? dockHeight + "px" : "");
        put(root, "scroll-padding-top", held ? "calc(max(3.25rem, var(--site-sticky-height, 0px)) + " + dockHeight + "px)" : "");
    }

    function setState(next: State): void {
        if (state === next) return;
        const awayChanged = state === "away" || next === "away";
        state = next;
        const fixed = next !== "rest";
        spacer.hidden = !fixed;
        toolbar!.classList.toggle("is-tools-only", fixed && lead > 0);
        toolbar!.classList.toggle("is-docked", fixed);
        toolbar!.classList.toggle("is-away", next === "away");
        if (next === "rest") sidebar?.classList.remove("docked-deck");
        if (awayChanged) offsets();
    }

    function updateAt(y: number): void {
        if (locked()) return;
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
    const watchCard = crossing(controls);
    const watchBoard = crossing(board);
    if (typeof IntersectionObserver !== "function") window.addEventListener("scroll", update, { passive: true });
    else window.addEventListener("scrollend", update, { passive: true });
    toolbar.addEventListener("focusout", () => { if (window.scrollY > leaveAt) requestAnimationFrame(update); });

    function measure(): void {
        layoutFrame = 0;
        if (locked()) return;
        const font = px(getComputedStyle(root).fontSize) || 16;
        const width = window.innerWidth;
        if (state !== "rest" && (width !== measuredWidth || font !== measuredFont)) {
            // At a new size measure the wrapped rankings in their natural place.
            dockAt = Infinity;
            setState("rest");
            offsets();
            scheduleLayout();
            return;
        }
        measuredWidth = width;
        measuredFont = font;
        const resting = state === "rest";
        const y = window.scrollY;
        const card = controls!.getBoundingClientRect();
        const left = card.left + controls!.clientLeft;
        const innerWidth = controls!.clientWidth;
        const box = toolbar!.getBoundingClientRect();
        const anchorTop = resting ? box.top : spacer.getBoundingClientRect().top;
        const end = board!.getBoundingClientRect().bottom;
        const headHeight = head?.getBoundingClientRect().height || 52;
        const strip = order && !order.hidden ? order.getBoundingClientRect() : null;
        const tools = (strip && strip.height > 0 ? strip.top : box.bottom) - box.top;
        sticky = inlineHeader() || px(getComputedStyle(root).getPropertyValue("--site-sticky-height")) || 52;

        if (resting) {
            lead = compact.matches ? Math.max(0, search!.getBoundingClientRect().top - box.top) : 0;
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
        put(toolbar!, "--lb-dock-left", left + "px");
        put(toolbar!, "--lb-dock-width", innerWidth + "px");
        const toolHeight = resting ? tools - lead + 2 * pad : tools;
        const roomy = toolHeight <= window.innerHeight / 4 + (resting ? 0 : 2);
        const start = anchorTop + lead - sticky - pad;
        dockAt = roomy ? start + y : Infinity;
        leaveAt = end + y - sticky - dockHeight - headHeight - 60;
        watchCard(card.bottom - start);
        watchBoard(sticky + dockHeight + headHeight + 60);
        offsets();
        updateAt(y);
    }

    function scheduleLayout(): void {
        if (!layoutFrame) layoutFrame = requestAnimationFrame(measure);
    }
    window.addEventListener("resize", scheduleLayout, { passive: true });
    if (typeof ResizeObserver === "function") {
        const observer = new ResizeObserver(scheduleLayout);
        for (const element of [main, controls, toolbar, board]) observer.observe(element);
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
            if (!Number.isFinite(dockAt)) return;
            const y = window.scrollY;
            // An order strip may have changed size while the reader was deep in the table.
            // Commit that space when navigating so the first row clears the open controls.
            const extra = spacer.hidden ? 0 : restHeight - px(spacer.style.height);
            // The card ends at the results in both views and is outside the By Flag entrance animation.
            const resultsTop = y + controls!.getBoundingClientRect().bottom + extra;
            const target = Math.max(Math.ceil(dockAt) + 1, Math.floor(resultsTop - sticky - dockHeight - measuredFont / 2));
            if (extra) put(spacer, "height", restHeight + "px");
            if (Math.abs(y - target) > 1) window.scrollTo({ top: target, behavior: "instant" });
        });
    }
    if (panel && typeof MutationObserver === "function") {
        new MutationObserver(() => {
            if (panel.hasAttribute("aria-modal")) {
                if (state === "docked") drawer ??= { selection, y: window.scrollY };
            } else if (drawer) {
                if (drawer.selection !== selection) firstResult();
                else if (window.scrollY !== drawer.y) window.scrollTo({ top: drawer.y, behavior: "instant" });
                drawer = null;
            }
        }).observe(panel, { attributes: true, attributeFilter: ["aria-modal"] });
    }
    document.addEventListener("lwc:standings-ready", event => {
        const detail = (event as CustomEvent<{ selection: string; selectionChanged: boolean; fromControls: boolean }>).detail;
        if (board.classList.contains("leaderboard--flags")) flagHeads = board.querySelectorAll<HTMLElement>(".flag-section-heading");
        else flagHeads = undefined;
        offsets();
        if (typeof ResizeObserver !== "function") scheduleLayout();
        if (!detail) return;
        selection = detail.selection;
        if (detail.selectionChanged && detail.fromControls && state === "docked" && !drawer) firstResult();
    });
    scheduleLayout();
})();
