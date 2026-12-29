// The remembered athlete's own row on the standings. Their portrait wears the
// solid ring PLAY's crest holds them in, on whichever board they are reading.
// On the full board the real row also stays at the board's edge while its place
// is off screen (leaderboard-own-row.css), and one press takes them there.
// Nothing happens for a visitor who never picked an athlete.
(() => {
    const board = document.getElementById("athleteLeaderboard");
    const table = board?.querySelector<HTMLTableElement>(":scope > table");
    if (!board || !table) return;
    const holds = !!board.closest('main[data-leaderboard-page="full"]');
    const reduce = typeof window.matchMedia === "function" ? window.matchMedia("(prefers-reduced-motion: reduce)") : null;
    const site = window as Window & { getSharedAthletes?: (refresh?: boolean) => Promise<unknown> };

    let wanted = "";
    let name: string | null = null;
    let marked: HTMLTableRowElement[] = [];
    let request = 0;
    let frame = 0;
    let topEdge = -1;

    function saved(): string {
        try { return localStorage.getItem("selectedAthleteName")?.trim() || ""; }
        catch { return ""; }
    }

    // The same rules as PLAY and the profile's edit link: no one, a shared
    // name or a disqualified athlete leaves the board as it was.
    async function resolve(): Promise<void> {
        const id = ++request;
        wanted = saved();
        let athlete: PlayAthlete | null = null;
        if (wanted) {
            try {
                await window.modulesReady;
                const athletes = await site.getSharedAthletes?.();
                if (Array.isArray(athletes) && typeof window.resolveRememberedAthlete === "function") {
                    athlete = window.resolveRememberedAthlete(athletes as PlayAthlete[]);
                }
            } catch { athlete = null; }
        }
        if (id !== request) return;
        name = athlete?.Name ?? null;
        mark();
    }

    const shown = (element: Element | null): element is HTMLElement =>
        element instanceof HTMLElement && element.getClientRects().length > 0;

    function mark(): void {
        const rows = name
            ? Array.from(table!.querySelectorAll<HTMLTableRowElement>(":scope > tbody > tr[data-athlete-name]"))
                .filter(row => row.dataset["athleteName"] === name && !row.classList.contains("leaderboard-waiting-row"))
            : [];
        for (const row of marked) {
            if (rows.includes(row)) continue;
            row.classList.remove("lb-own");
            delete row.dataset["ownHold"];
        }
        for (const row of rows) row.classList.add("lb-own");
        marked = rows;
        laneWatch.disconnect();
        if (holds) for (const row of rows) laneWatch.observe(row, { attributes: true, attributeFilter: ["class", "data-own-hold"] });
        syncLane();
        queue();
    }

    // The lane steps aside while it would light the held row. The state sits
    // on the lane itself: a :has() on the board would restyle every row on
    // each press anywhere inside it.
    const laneWatch = new MutationObserver(syncLane);
    function syncLane(): void {
        const lane = board!.querySelector<HTMLElement>(":scope > .lb-lane");
        if (!lane) return;
        const held = marked.some(row => row.classList.contains("is-laned") && row.dataset["ownHold"] !== undefined);
        if (held !== lane.hasAttribute("data-own-hold")) lane.toggleAttribute("data-own-hold", held);
    }

    function queue(): void {
        if (!frame) frame = requestAnimationFrame(update);
    }

    // The column heads stick at a height the dock and an open deck decide.
    function headEdge(): number {
        const head = table!.tHead;
        if (!head) return 0;
        for (const element of [head, head.querySelector("th")]) {
            if (!element) continue;
            const style = getComputedStyle(element);
            if (style.position === "sticky") return (parseFloat(style.top) || 0) + head.getBoundingClientRect().height;
        }
        return 0;
    }

    // Where the row would be if it were not held: against its shown neighbour.
    function slotTop(row: HTMLTableRowElement): number | null {
        let previous = row.previousElementSibling;
        while (previous && !shown(previous)) previous = previous.previousElementSibling;
        if (previous) return previous.getBoundingClientRect().bottom;
        let next = row.nextElementSibling;
        while (next && !shown(next)) next = next.nextElementSibling;
        return next ? next.getBoundingClientRect().top - row.getBoundingClientRect().height : null;
    }

    function update(): void {
        frame = 0;
        const row = holds ? marked.find(shown) : undefined;
        if (row) {
            const edge = Math.round(headEdge());
            if (edge !== topEdge) {
                topEdge = edge;
                board!.style.setProperty("--lb-own-top", `${edge}px`);
            }
        }
        // Focus and landings leave this much room beside the held row. A
        // control's margin also has to cover its row's padding.
        if (!!row !== board!.hasAttribute("data-own-row")) board!.toggleAttribute("data-own-row", !!row);
        let height = "", start = "", end = "";
        if (row) {
            const box = row.getBoundingClientRect();
            let above = 0, below = 0;
            for (const control of row.querySelectorAll<HTMLElement>("a, button, [tabindex]")) {
                if (!shown(control)) continue;
                const rect = control.getBoundingClientRect();
                above = Math.max(above, rect.top - box.top);
                below = Math.max(below, box.bottom - rect.bottom);
            }
            height = `${Math.ceil(box.height)}px`;
            start = `${Math.ceil(box.height + Math.max(0, above - 8))}px`;
            end = `${Math.ceil(box.height + below)}px`;
        }
        for (const [property, value] of [["--lb-own-height", height], ["--lb-own-start", start], ["--lb-own-end", end]] as const) {
            if (board!.style.getPropertyValue(property) === value) continue;
            if (value) board!.style.setProperty(property, value);
            else board!.style.removeProperty(property);
        }
        const rail = document.querySelector<HTMLElement>(".lb-rail");
        const track = rail && shown(rail) ? rail.getBoundingClientRect() : null;
        let railTop = "";
        let railBottom = "";
        for (const candidate of marked) {
            let hold = "";
            if (candidate === row) {
                const slot = slotTop(candidate);
                const box = candidate.getBoundingClientRect();
                if (slot !== null && box.top > slot + 2) hold = "top";
                else if (slot !== null && box.top < slot - 2) hold = "bottom";
                // The phone's rank rail ends short of the held row.
                const clear = (overlap: number) => overlap > 0 ? `${Math.ceil(overlap)}px` : "";
                if (track && hold === "top") railTop = clear(box.bottom + 6 - track.top - 12);
                if (track && hold === "bottom") railBottom = clear(track.bottom - 12 - box.top + 6);
            }
            if ((candidate.dataset["ownHold"] ?? "") === hold) continue;
            if (hold) candidate.dataset["ownHold"] = hold;
            else delete candidate.dataset["ownHold"];
        }
        place("--lb-own-rail-top", railTop);
        place("--lb-own-rail-bottom", railBottom);
    }

    function place(property: string, value: string): void {
        const style = document.documentElement.style;
        if (style.getPropertyValue(property) === value) return;
        if (value) style.setProperty(property, value);
        else style.removeProperty(property);
    }

    // One press on the held row brings its place into the middle of the board.
    // Firefox reports the row it covers as the target, so the press is found
    // by where it lands on the held row.
    window.addEventListener("click", event => {
        const target = event.target instanceof Element ? event.target : null;
        const row = marked.find(candidate => candidate.dataset["ownHold"]);
        if (!row || !target || event.button !== 0
            || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        const box = row.getBoundingClientRect();
        const covered = target.closest("tbody") === row.parentElement
            && event.clientY >= box.top && event.clientY <= box.bottom
            && event.clientX >= box.left && event.clientX <= box.right;
        if (!row.contains(target) && !covered) return;
        const slot = slotTop(row);
        if (slot === null) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        const height = row.getBoundingClientRect().height;
        const top = Math.max(0, topEdge);
        const middle = top + Math.max(0, (window.innerHeight - top - height) / 2);
        window.scrollTo({ top: window.scrollY + slot - middle, behavior: reduce?.matches ? "instant" : "smooth" });
    }, true);

    // A row brought under the column heads finds the own row held there when
    // it comes after the athlete's place; one brought to the lower edge finds
    // it there when it comes before. Judged for the target, since a jump
    // across that place changes the held edge.
    window.LwcOwnRow = {
        slotTop(row) {
            return holds && marked.includes(row) ? slotTop(row) : null;
        },
        clearance(target, edge = "top") {
            const row = holds ? marked.find(shown) : undefined;
            const destination = target.closest("tr");
            if (!row || !destination || destination === row || destination.parentElement !== row.parentElement) return 0;
            const after = !!(row.compareDocumentPosition(destination) & Node.DOCUMENT_POSITION_FOLLOWING);
            return after === (edge === "top") ? Math.ceil(row.getBoundingClientRect().height) : 0;
        },
        heldTop() {
            const row = marked.find(candidate => candidate.dataset["ownHold"] === "top");
            return row ? Math.ceil(row.getBoundingClientRect().height) : 0;
        }
    };

    document.addEventListener("lwc:standings-ready", () => {
        if (saved() !== wanted) void resolve();
        else mark();
    });
    window.addEventListener("storage", event => {
        if (!event.key || event.key === "selectedAthleteName") void resolve();
    });
    window.addEventListener("pageshow", event => {
        if (event.persisted) void resolve();
    });
    if (holds) {
        // The dock can move the sticky headings without scrolling or resizing the window.
        const head = table.tHead;
        if (head) {
            const refresh = () => { if (marked.length) queue(); };
            new MutationObserver(refresh).observe(head, { attributes: true, attributeFilter: ["style", "class"] });
            if (typeof ResizeObserver === "function") new ResizeObserver(refresh).observe(head);
        }
        window.addEventListener("scroll", () => { if (marked.length) queue(); }, { passive: true });
        window.addEventListener("resize", () => { if (marked.length) queue(); }, { passive: true });
    }
    void resolve();
})();
