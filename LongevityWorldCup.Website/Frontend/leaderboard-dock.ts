// The leaderboard's tools travel with the reader.
//
// Once the tools scroll up to the site header they dock under it: on desktop
// the whole toolbar row (rankings, search, By Flag, ordering, filters); on
// phones, once the rankings row has passed, the search row with its tools
// (the rankings are in the filter sheet's aging clocks there too). The column
// heads move down to sit under the dock, and the dock rises away once the
// board has passed. A change made from the dock brings the board's start back
// up under it, so a new result begins at its first row.
//
// Classic script for the full /leaderboard page only. Nothing is moved in the
// document: a spacer keeps the docked part's place, so nothing below it
// shifts. Scrolling reads only the scroll position; the page positions are
// measured on layout.

(() => {
    const main = document.querySelector<HTMLElement>('main[data-leaderboard-page="full"]');
    const controls = main?.querySelector<HTMLElement>(".leaderboard-controls");
    const toolbar = controls?.querySelector<HTMLElement>(".leaderboard-toolbar");
    const search = toolbar?.querySelector<HTMLElement>(".search-container");
    const board = document.getElementById("athleteLeaderboard");
    if (!main || !controls || !toolbar || !search || !board || typeof window.matchMedia !== "function") return;
    const phone = window.matchMedia("(max-width: 768px)");
    const root = document.documentElement;

    const spacer = document.createElement("div");
    spacer.className = "lb-dock-spacer";
    spacer.setAttribute("aria-hidden", "true");
    spacer.hidden = true;

    type State = "rest" | "docked" | "away";
    let state: State = "rest";
    const target: HTMLElement = toolbar;
    // Scroll positions where the tools reach the dock line, and where the
    // board's end has passed it.
    let dockAt = Infinity;
    let leaveAt = Infinity;
    let sticky = 52;
    // On phones the rankings row sits above the tools and docks hidden, and
    // the docked tools get half a line of room above and below.
    let lead = 0;
    let padBlock = 0;
    let restHeight = 0;
    let dockHeight = 0;
    let frame = 0;
    let measuring = 0;
    let realign = false;
    // The width and text size the measures above were taken at.
    let measuredAt = "";
    let scrollPadding = "";

    const px = (value: string): number => parseFloat(value) || 0;
    // The header's height as the dock's CSS uses it: the visible bar's, or its
    // fitted height. The site header writes both on the root's own style, which
    // reads without a style pass.
    const inlineHeader = (): number =>
        px(root.style.getPropertyValue("--site-visible-sticky-height")) || px(root.style.getPropertyValue("--site-sticky-height"));
    const headerHeight = (): number => inlineHeader() || px(getComputedStyle(root).getPropertyValue("--site-sticky-height")) || 52;
    // An open athlete dialog pins the page in place: the dock holds still until it closes.
    const locked = (): boolean => document.body.classList.contains("no-scroll");
    // The tools' own height, without the order strip that opens under them.
    const panel = toolbar.querySelector<HTMLElement>("#leaderboardOrderPanel");
    function toolsHeight(): number {
        const box = target.getBoundingClientRect();
        const strip = panel && !panel.hidden ? panel.getBoundingClientRect() : null;
        return (strip && strip.height > 0 ? strip.top : box.bottom) - box.top;
    }
    // With very large text or zoom the docked tools would cover too much of the view: they scroll away as before.
    const cap = (): number => window.innerHeight * 0.25;

    // What sticks under the dock. Only these few take its offset: written on
    // the root or the board, it would restyle every row.
    function hold(offset: string, height: string, padding: string): void {
        const put = (element: HTMLElement | null, property: string, value: string): void => {
            if (element && element.style.getPropertyValue(property) !== value) element.style.setProperty(property, value);
        };
        for (const element of board!.querySelectorAll<HTMLElement>(":scope > table > thead, .flag-section-heading, :scope > .sidebar .sidebar-heading, :scope > .sidebar .collapsed-title"))
            put(element, "--board-sticky-top", offset);
        put(document.querySelector<HTMLElement>(".lb-rail"), "--lb-dock-height", height);
        // Focus and in-page scrolling stop below the dock, as they do below the header.
        if (scrollPadding !== padding) root.style.scrollPaddingTop = scrollPadding = padding;
    }

    function release(): void {
        target.classList.remove("is-docked", "is-away", "is-tools-only");
        for (const name of ["--lb-dock-left", "--lb-dock-width", "--lb-dock-pad-start", "--lb-dock-pad-end", "--lb-dock-pad-block"]) target.style.removeProperty(name);
        spacer.hidden = true;
        spacer.removeAttribute("style");
        delete root.dataset["lbDocked"];
        hold("", "", "");
        state = "rest";
    }

    // The column heads, the flag sections and the filter panel sit under the dock.
    function holdHeads(): void {
        hold(`${sticky + dockHeight}px`, `${dockHeight}px`, `calc(max(3.25rem, var(--site-sticky-height, 0px)) + ${dockHeight}px)`);
    }

    // The docked part keeps the width and inner layout it has in the card;
    // only the card's inner edges are added around it.
    function edges(): void {
        const card = controls!.getBoundingClientRect();
        const left = card.left + controls!.clientLeft;
        target.style.setProperty("--lb-dock-left", `${left}px`);
        target.style.setProperty("--lb-dock-width", `${controls!.clientWidth}px`);
    }

    // Everything is read before anything is written: a layout between the
    // spacer arriving and the toolbar leaving would hold both, and scroll
    // anchoring would move the page.
    function dock(): void {
        const card = controls!.getBoundingClientRect();
        const box = target.getBoundingClientRect();
        const style = getComputedStyle(target);
        const left = card.left + controls!.clientLeft;
        const width = controls!.clientWidth;
        const placement = ["margin-top", "margin-bottom"].map(property => [property, style.getPropertyValue(property)] as const);
        // Its content keeps the same left and right edges it had in the card.
        const padStart = Math.max(0, box.left + px(style.borderLeftWidth) + px(style.paddingLeft) - left);
        const padEnd = Math.max(0, left + width - box.right + px(style.borderRightWidth) + px(style.paddingRight));

        restHeight = box.height;
        spacer.style.height = `${box.height}px`;
        for (const [property, value] of placement) spacer.style.setProperty(property, value);
        if (spacer.nextElementSibling !== target) target.before(spacer);
        spacer.hidden = false;
        target.style.setProperty("--lb-dock-left", `${left}px`);
        target.style.setProperty("--lb-dock-width", `${width}px`);
        target.style.setProperty("--lb-dock-pad-start", `${padStart}px`);
        target.style.setProperty("--lb-dock-pad-end", `${padEnd}px`);
        target.style.setProperty("--lb-dock-pad-block", `${padBlock}px`);
        target.classList.toggle("is-tools-only", lead > 0);
        target.classList.add("is-docked");
        dockHeight = target.getBoundingClientRect().height;
        root.dataset["lbDocked"] = "";
        state = "docked";
    }

    function apply(next: State): void {
        if (next === state) return;
        if (next === "rest") { release(); return; }
        if (state === "rest") dock();
        // A dock holding focus stays until focus leaves it.
        const away = next === "away" && !target.contains(document.activeElement);
        target.classList.toggle("is-away", away);
        if (away) hold("", "", "");
        else holdHeads();
        state = away ? "away" : "docked";
    }

    const stateAt = (y: number): State => y > dockAt ? (y > leaveAt ? "away" : "docked") : "rest";

    function update(): void {
        frame = 0;
        if (locked()) return;
        apply(stateAt(window.scrollY));
    }

    // Measured right after layout (from the ResizeObserver) this only reads;
    // the dock's writes then wait for the next frame.
    function layout(afterLayout = false): void {
        if (measuring) cancelAnimationFrame(measuring);
        measuring = 0;
        if (locked()) return;
        const tools = phone.matches;
        const textSize = px(getComputedStyle(root).fontSize) || 16;
        // A new width or text size changes the tools' rows and room, which only
        // the resting toolbar shows: it is measured there, and docks again.
        const at = `${window.innerWidth}@${textSize}`;
        if (state !== "rest" && at !== measuredAt) release();
        measuredAt = at;
        // A shorter view may leave the dock too large for it. One holding focus stays.
        if (state !== "rest" && toolsHeight() > cap() + 2 && !target.contains(document.activeElement)) release();
        // Measure the resting page: the toolbar's own place, or its spacer's.
        const anchor = state === "rest" ? target : spacer;
        sticky = headerHeight();
        const scroll = window.scrollY;
        const top = anchor.getBoundingClientRect().top + scroll;
        let roomy = true;
        if (state === "rest") {
            lead = tools ? Math.max(0, search!.getBoundingClientRect().top - (top - scroll)) : 0;
            padBlock = lead > 0 ? 0.5 * textSize : 0;
            roomy = toolsHeight() - lead + 2 * padBlock <= cap();
        }
        const boardBox = board!.getBoundingClientRect();
        const head = board!.querySelector("thead")?.getBoundingClientRect().height ?? 52;
        if (state !== "rest") {
            // The docked part changed size (the order strip opened, or the width changed).
            edges();
            const height = target.getBoundingClientRect().height;
            if (Math.abs(height - dockHeight) > 0.5) {
                restHeight = Math.max(0, restHeight + height - dockHeight);
                spacer.style.height = `${restHeight}px`;
                dockHeight = height;
            }
            // The header or the dock may have changed height: the heads follow both.
            if (state === "docked") holdHeads();
        }
        // The tools dock where they already are: right under the header, below their room.
        dockAt = roomy ? top + lead - sticky - padBlock : Infinity;
        leaveAt = boardBox.bottom + scroll - sticky - (dockHeight || restHeight) - head - 60;
        // Right after layout the scroll position reads for free: a frame is
        // only needed when the dock has to change.
        if (!afterLayout) update();
        else if (stateAt(scroll) !== state) schedule();
    }

    const schedule = (): void => { if (!frame) frame = requestAnimationFrame(update); };
    const remeasure = (): void => { if (!measuring) measuring = requestAnimationFrame(() => layout()); };
    window.addEventListener("scroll", schedule, { passive: true });
    window.addEventListener("resize", remeasure, { passive: true });
    phone.addEventListener?.("change", remeasure);
    if (typeof MutationObserver === "function") {
        let wasLocked = locked();
        new MutationObserver(() => { const now = locked(); if (wasLocked && !now) remeasure(); wasLocked = now; })
            .observe(document.body, { attributes: true, attributeFilter: ["class"] });
        // The site header measures itself onto the root; the dock follows its
        // height. The heads move with it at once, before the frame paints.
        new MutationObserver(() => {
            const height = inlineHeader();
            if (!height || Math.abs(height - sticky) <= 0.5) return;
            if (state === "docked") { sticky = height; holdHeads(); }
            remeasure();
        }).observe(root, { attributes: true, attributeFilter: ["style"] });
    }
    const observing = typeof ResizeObserver === "function";
    if (observing) {
        // Its first delivery takes the first measure, once the page has laid out.
        const resized = new ResizeObserver(() => { if (state === "rest") layout(true); else remeasure(); });
        for (const element of [main, controls, toolbar, board]) resized.observe(element);
    }

    // A change made from the dock starts the new result at its first row.
    const changed = (): void => { if (state !== "rest") realign = true; };
    toolbar.addEventListener("input", changed);
    toolbar.addEventListener("change", changed);
    toolbar.addEventListener("click", event => {
        if ((event.target as Element | null)?.closest?.(".clear-icon, .leaderboard-order-swap, .leaderboard-order-direction, .leaderboard-order-clear, .leaderboard-order-reset")) changed();
    });
    const filters = document.getElementById("leaderboardFilters");
    filters?.addEventListener("change", changed);
    const startAtFirstRow = (): void => {
        requestAnimationFrame(() => requestAnimationFrame(() => {
            if (window.scrollY > dockAt) window.scrollTo({ top: Math.max(0, dockAt), behavior: "instant" });
        }));
    };
    // On phones the filters are a drawer over the page: the board waits for it
    // to close, then starts at its first row if the choice changed the result.
    const drawerOpen = (): boolean => !!filters && filters.classList.contains("expanded") && getComputedStyle(filters).position === "fixed";
    const result = (): string => [
        document.getElementById("leaderboardResultCount")?.textContent,
        document.querySelector<HTMLInputElement>("input[name='leaderboardView']:checked")?.value,
        document.querySelector<HTMLInputElement>("#group-flags")?.checked,
        board.querySelector("tbody tr[data-athlete-name]:not([style*='display: none'])")?.getAttribute("data-athlete-name"),
    ].join("|");
    let drawer: string | null = null;
    if (filters && typeof MutationObserver === "function") {
        new MutationObserver(() => {
            if (drawerOpen()) { drawer ??= result(); return; }
            if (drawer === null) return;
            const changedWhileOpen = drawer !== result();
            drawer = null;
            if (changedWhileOpen && state !== "rest") { realign = false; startAtFirstRow(); }
        }).observe(filters, { attributes: true, attributeFilter: ["class"] });
    }
    // On desktop the filter deck opens inside the card, above the results.
    // Opened from the dock or the rail, the page comes back up to it.
    const deckOpened = (): void => {
        if (state === "rest" || !filters?.classList.contains("expanded") || drawerOpen()) return;
        requestAnimationFrame(() => {
            if (window.scrollY > dockAt) window.scrollTo({ top: Math.max(0, dockAt), behavior: "instant" });
        });
    };
    toolbar.addEventListener("click", event => { if ((event.target as Element | null)?.closest?.(".sidebar-toggle")) deckOpened(); });
    filters?.addEventListener("click", event => { if ((event.target as Element | null)?.closest?.(".sidebar-rail")) deckOpened(); });
    document.addEventListener("lwc:standings-ready", () => {
        // The run may have drawn the flag sections or the rank rail anew.
        if (state === "docked") holdHeads();
        if (!observing || state !== "rest") remeasure();
        if (!realign || drawerOpen()) return;
        realign = false;
        startAtFirstRow();
    });

    if (!observing) remeasure();
})();
