// One desktop comparison lane follows the active ranked row on the full board.
(() => {
    const board = document.getElementById("athleteLeaderboard");
    const table = board?.querySelector<HTMLTableElement>(":scope > table");
    const body = table?.tBodies[0];
    if (!board || !table || !body || typeof window.matchMedia !== "function") return;
    const fine = window.matchMedia("(hover: hover) and (pointer: fine) and (min-width: 769px)");

    const lane = document.createElement("div");
    lane.className = "lb-lane";
    lane.setAttribute("aria-hidden", "true");
    const reach = document.createElement("span");
    reach.className = "lb-lane-reach";
    lane.append(reach);
    table.before(lane);

    type Figure = { figure: number | null; leading: number | null };
    const standings = window as Window & { getLeaderboardFigure?: (name: string) => Figure | null };
    const rowAt = (target: EventTarget | null): HTMLTableRowElement | null => {
        const row = target instanceof Element ? target.closest<HTMLTableRowElement>("tr[data-athlete-name]") : null;
        return row?.parentElement === body && !row.hidden && row.style.display !== "none" ? row : null;
    };
    const shareOf = (row: HTMLTableRowElement): number | null => {
        if (row.classList.contains("server-rendered-leaderboard-row")) {
            return row.dataset.reach === undefined ? null : Number(row.dataset.reach);
        }
        const value = standings.getLeaderboardFigure?.(row.dataset.athleteName!);
        if (!value) return null;
        const { figure, leading } = value;
        return figure != null && figure < 0 && leading != null && leading < 0 ? Math.min(1, figure / leading) : 0;
    };

    let current: HTMLTableRowElement | null = null;
    let keyboard = false;
    const focusedRow = () => document.activeElement?.matches(":focus-visible") ? rowAt(document.activeElement) : null;
    const hoveredRow = () => rowAt(body.querySelector("tr[data-athlete-name]:hover"));

    // Layout offsets stay stable while an entering row is transformed.
    const offsetInBoard = (element: HTMLElement, edge: "offsetTop" | "offsetLeft"): number => {
        let sum = 0;
        for (let node: Element | null = element; node instanceof HTMLElement && node !== board; node = node.offsetParent) sum += node[edge];
        return sum;
    };

    const place = (row: HTMLTableRowElement | null, realign = false) => {
        if (!fine.matches) row = null;
        if (row === current && !realign) return;
        const share = row && shareOf(row);
        if (!row || share === null) {
            current?.classList.remove("is-laned");
            lane.classList.remove("is-on", "is-gliding");
            current = null;
            return;
        }

        // Read the layout once before changing any styles. A subsequent row
        // enables the glide. First entry and realignment need no forced flush.
        const x = offsetInBoard(table, "offsetLeft");
        const y = offsetInBoard(row, "offsetTop");
        const width = table.offsetWidth;
        const height = row.offsetHeight;
        lane.classList.toggle("is-gliding", current !== null && !realign);
        lane.style.setProperty("--lane-x", x + "px");
        lane.style.setProperty("--lane-y", y + "px");
        lane.style.setProperty("--lane-w", width + "px");
        lane.style.setProperty("--lane-h", height + "px");
        reach.style.setProperty("--reach", share.toFixed(3));
        if (current !== row) {
            current?.classList.remove("is-laned");
            row.classList.add("is-laned");
            current = row;
        }
        lane.classList.add("is-on");
    };

    // Pointerover also follows rows scrolled under a stationary mouse. Inner
    // cell crossings return before measuring or touching the current lane.
    board.addEventListener("pointerover", event => {
        if (!fine.matches || event.pointerType !== "mouse") return;
        keyboard = false;
        place(rowAt(event.target) ?? focusedRow());
    });
    board.addEventListener("pointerleave", event => {
        if (event.pointerType === "mouse") place(focusedRow());
    });
    board.addEventListener("pointerdown", event => {
        if (event.pointerType === "touch") { keyboard = false; place(null); }
    });
    board.addEventListener("focusin", event => {
        if (!fine.matches || !(event.target instanceof Element) || !event.target.matches(":focus-visible")) return;
        keyboard = true;
        place(rowAt(event.target));
    });
    board.addEventListener("focusout", event => {
        if (!fine.matches || board.contains(event.relatedTarget as Node | null)) return;
        keyboard = false;
        place(hoveredRow());
    });

    let frame = 0;
    const refresh = () => {
        if (!fine.matches) { place(null); return; }
        if (frame || (!current && !board.matches(":hover, :focus-within"))) return;
        frame = requestAnimationFrame(() => {
            frame = 0;
            if (!fine.matches || document.documentElement.dataset.lwcInput === "touch") { place(null); return; }
            place(keyboard ? focusedRow() : hoveredRow() ?? focusedRow(), true);
        });
    };
    document.addEventListener("lwc:standings-ready", refresh);
    if (typeof ResizeObserver === "function") new ResizeObserver(refresh).observe(table);
    else window.addEventListener("resize", refresh, { passive: true });
    window.matchMedia(fine.media).addEventListener?.("change", refresh);
})();
