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
        queue();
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
        window.addEventListener("scroll", () => { if (marked.length) queue(); }, { passive: true });
        window.addEventListener("resize", () => { if (marked.length) queue(); }, { passive: true });
    }
    void resolve();
})();
