// Use the same identity as PLAY and the board's current row index. Phone
// searches can lend an athlete's cells to a different tbody.
(() => {
    const board = document.getElementById("athleteLeaderboard");
    const table = board?.querySelector<HTMLTableElement>(":scope > table");
    if (!table || !board) return;
    const full = !!board.closest('main[data-leaderboard-page="full"]');
    const head = table.tHead;
    const reduce = matchMedia("(prefers-reduced-motion: reduce)");
    const gecko = CSS.supports("(-moz-appearance: none)");
    let athletes: PlayAthlete[] = [];
    let rows: ReadonlyMap<string, HTMLTableRowElement> | undefined;
    let name: string | undefined;
    let own: HTMLTableRowElement | null = null;
    let rank: HTMLElement | null = null;
    let neighbour: Element | null = null;
    let lift = 0;
    let preceding = false;
    let top = 0;
    let height = 0;
    let frame = 0;
    let measure = false;

    function identify(): void {
        name = window.resolveRememberedAthlete?.(athletes)?.Name;
    }

    function visibleRow(row: Element): boolean {
        return !row.matches("[hidden], [aria-hidden=true], [data-filtered-out]")
            && (row as HTMLElement).style.display !== "none";
    }

    // Find a reference for the natural slot only when the standings change.
    // A narrow search can leave hundreds of hidden siblings between matches.
    function adjacent(row: Element, step: "previousElementSibling" | "nextElementSibling"): Element | null {
        let other = row[step];
        while (other && !visibleRow(other)) other = other[step];
        return other;
    }

    function mark(): void {
        const match = name && rows?.get(name);
        const row = match && visibleRow(match) && !match.parentElement?.hasAttribute("data-search-paused") ? match : null;
        if (row !== own) {
            if (own) {
                resize?.unobserve(own);
                hold(own, "");
                own.classList.remove("lb-own");
                own.style.removeProperty("--lb-own-top");
                own.style.removeProperty("--lb-own-lift");
            }
            own = row;
            rank = own?.querySelector<HTMLElement>(".rank") ?? null;
            lift = 0;
            height = 0;
            if (own) {
                // A phone search borrows cells and can clone a held row's attributes.
                delete own.dataset["ownHold"];
                own.style.removeProperty("--lb-own-lift");
                own.classList.add("lb-own");
                if (full) resize?.observe(own);
            }
        }
        if (!own || !full) return;
        if (own.dataset["ownHold"]) labelRank(own);
        neighbour = adjacent(own, "previousElementSibling");
        preceding = !!neighbour;
        neighbour ??= adjacent(own, "nextElementSibling");
        layout();
    }

    function headEdge(): number {
        if (!head) return 0;
        for (const element of [head, head.querySelector("th")]) {
            if (!element) continue;
            const style = getComputedStyle(element);
            if (style.position === "sticky") return (parseFloat(style.top) || 0) + head.getBoundingClientRect().height;
        }
        return 0;
    }

    function slotTop(): number | null {
        const box = neighbour?.getBoundingClientRect();
        return box ? (preceding ? box.bottom : box.top - height) : null;
    }

    function labelRank(row: HTMLTableRowElement): void {
        const label = "Go to rank " + row.dataset["rank"];
        if (rank && rank.ariaLabel !== label) rank.ariaLabel = label;
    }

    function hold(row: HTMLTableRowElement, edge: string): void {
        if ((row.dataset["ownHold"] ?? "") === edge) return;
        if (edge) {
            row.dataset["ownHold"] = edge;
            if (rank) {
                rank.tabIndex = 0;
                rank.setAttribute("role", "button");
                labelRank(row);
            }
        } else {
            delete row.dataset["ownHold"];
            if (rank && document.activeElement === rank) row.querySelector<HTMLElement>("a.athlete-name")?.focus({ preventScroll: true });
            rank?.removeAttribute("role");
            rank?.removeAttribute("tabindex");
            rank?.removeAttribute("aria-label");
        }
    }

    function update(): void {
        frame = 0;
        if (!own) return;
        const box = !gecko || measure ? own.getBoundingClientRect() : null;
        if (measure && box) {
            top = Math.round(headEdge());
            height = box.height;
            measure = false;
        }
        const slot = slotTop();
        // Gecko paints sticky table rows over other athletes but hit-tests
        // the rows underneath. Translate within the body instead, keeping
        // the real links, focus and previews together on both edges.
        let nextLift = 0;
        let delta = 0;
        if (slot !== null && gecko) {
            const body = own.parentElement!.getBoundingClientRect();
            const edge = Math.max(top, Math.min(slot, innerHeight - height));
            nextLift = Math.max(body.top, Math.min(edge, body.bottom - height)) - slot;
            delta = nextLift;
        } else if (slot !== null && box) {
            delta = box.top - slot;
        }
        if (own.style.getPropertyValue("--lb-own-top") !== top + "px") own.style.setProperty("--lb-own-top", top + "px");
        if (lift !== nextLift) {
            lift = nextLift;
            own.style.setProperty("--lb-own-lift", lift + "px");
        }
        hold(own, delta < -2 ? "bottom" : delta > 2 ? "top" : "");
    }

    function queue(): void {
        if (own && !frame) frame = requestAnimationFrame(update);
    }

    function layout(): void {
        measure = true;
        queue();
    }

    function jump(event: Event): void {
        const slot = slotTop();
        if (slot === null) return;
        event.preventDefault();
        event.stopPropagation();
        const middle = top + Math.max(0, (innerHeight - top - height) / 2);
        window.scrollTo({ top: scrollY + slot - middle, behavior: reduce.matches ? "instant" : "smooth" });
    }

    function clearance(target: Element, edge: "top" | "bottom" = "top"): number {
        if (!own || !full) return 0;
        const row = target.closest("tr");
        if (!row || row === own || row.parentElement !== own.parentElement) return 0;
        const after = !!(own.compareDocumentPosition(row) & Node.DOCUMENT_POSITION_FOLLOWING);
        return after === (edge === "top") ? Math.ceil(height || own.getBoundingClientRect().height) : 0;
    }

    window.LwcOwnRow = {
        setAthletes(field) {
            athletes = field;
            identify();
        },
        setRows(index) {
            rows = index;
            mark();
        },
        slot(target) {
            return full && own === target ? slotTop() : null;
        },
        clearance
    };

    function restore(): void {
        identify();
        mark();
    }
    window.addEventListener("storage", event => {
        if (!event.key || event.key === "selectedAthleteName") restore();
    });
    window.addEventListener("pageshow", event => { if (event.persisted) restore(); });

    const resize = full && typeof ResizeObserver === "function" ? new ResizeObserver(layout) : null;
    if (!full) return;
    if (head) {
        resize?.observe(head);
        new MutationObserver(layout).observe(head, { attributes: true, attributeFilter: ["style", "class"] });
    }
    window.addEventListener("scroll", queue, { passive: true });
    window.addEventListener("resize", layout, { passive: true });

    // The name's ::after stretches across the row. Only a plain press
    // outside the actual name takes the shortcut. Let keyboard activation,
    // modified clicks, badges, contact links and selected text pass through.
    board.addEventListener("click", event => {
        const target = event.target;
        if (!own?.dataset["ownHold"] || !(target instanceof Element) || !own.contains(target)
            || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey
            || target.closest("button, .badge-class, .media-contact-handle, a:not(.athlete-name, .athlete-profile-link)")) return;
        const selection = getSelection();
        if (selection && !selection.isCollapsed && own.contains(selection.anchorNode)) return;
        const link = target.closest("a.athlete-name");
        // Firefox reports an Enter click with detail 1 at the origin.
        if (link && (!event.detail || (!event.clientX && !event.clientY) || Array.from(link.getClientRects()).some(rect =>
            event.clientX >= rect.left && event.clientX <= rect.right && event.clientY >= rect.top && event.clientY <= rect.bottom))) return;
        jump(event);
    }, true);
    board.addEventListener("keydown", event => {
        if (own?.dataset["ownHold"] && event.target === rank
            && (event.key === "Enter" || event.key === " ")) jump(event);
    });

    // Native Tab scrolling may leave the new focus under the held row.
    // Check only the destination after the browser has moved focus.
    document.addEventListener("keydown", event => {
        if (!own || event.key !== "Tab" || event.defaultPrevented) return;
        requestAnimationFrame(() => {
            const target = document.activeElement;
            const row = target?.closest("tr");
            if (!own || !target || !row || row === own || row.parentElement !== own.parentElement) return;
            const start = top + clearance(row) + 4;
            const end = innerHeight - clearance(row, "bottom") - 4;
            const box = row.getBoundingClientRect();
            const focus = box.height <= end - start ? box : target.getBoundingClientRect();
            const distance = focus.top < start ? focus.top - start : Math.max(0, focus.bottom - end);
            if (distance) window.scrollBy({ top: distance, behavior: "instant" });
        });
    });
})();
