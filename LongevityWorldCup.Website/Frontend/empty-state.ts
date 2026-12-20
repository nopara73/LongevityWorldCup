// Decorative empty-state illustrations. Pages own content, focus and row motion.
// Observe only changed subtrees; decoration never changes the meaning of a host.

type LwcEmptyKind =
    | "search" | "filter" | "flag" | "proofs" | "calendar"
    | "podium" | "check" | "discussion" | "chart" | "glyph";

interface LwcEmptyStateApi {
    readonly decorate: (host: Element, kind: LwcEmptyKind, revisedSearch?: boolean) => void;
    readonly kinds: readonly LwcEmptyKind[];
}

interface Window {
    LwcEmptyState: LwcEmptyStateApi;
}

(() => {
    // Idempotent even if an embedding consumer evaluates the script twice.
    if (window.LwcEmptyState) return;
    const root = document.documentElement;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    // One clock for every scene: matches --lwc-empty-loop in empty-state.css.
    const loopMs = 3600;
    const marker = "data-lwc-empty";

    interface Entry {
        readonly selector: string;
        readonly kind: LwcEmptyKind | ((host: Element) => LwcEmptyKind);
        readonly accepts?: (host: Element) => boolean;
        // The control that leads back out of this empty state, if any.
        readonly wayBack?: (host: Element) => Element | null;
    }

    function leaderboardKind(): LwcEmptyKind {
        const search = document.querySelector<HTMLInputElement>("#athleteSearch, input[type='search']");
        return search && search.value.trim() ? "search" : "filter";
    }

    // Every empty state the site renders today. Keep selectors exact: the host
    // is the element that already owns the message and its spacing.
    const registry: readonly Entry[] = [
        {
            selector: ".no-results-empty-state",
            kind: leaderboardKind,
            wayBack: host => host.querySelector(".show-all-athletes-btn"),
        },
        {
            selector: ".flag-empty",
            kind: "flag",
            accepts: host => host.getAttribute("aria-busy") !== "true",
            wayBack: host => {
                const board = host.closest("#athleteDialogRuntime");
                return board?.querySelector(".clear-icon.visible") ?? board?.querySelector("#clearLeaderboardSelection:not([hidden])") ?? null;
            },
        },
        { selector: ".proofs-empty", kind: "proofs" },
        { selector: "tr.events-empty-row > td", kind: "calendar" },
        { selector: ".lmx-empty-row > .lmx-name", kind: "podium" },
        { selector: ".lmx-empty-state", kind: "check" },
        { selector: "#lmxNotes > .lmx-note-empty", kind: "discussion" },
        { selector: ".stats-page .empty-state", kind: "chart" },
        { selector: ".lmx-mention-empty, .lmx-athlete-empty, .lmx-timezone-empty", kind: "glyph" },
        {
            // The athlete picker shows its miss where the names would be.
            selector: ".error-message.athlete-search-empty",
            kind: host => host.closest(".play-athlete-panel") ? "search" : "glyph",
            accepts: host => (host.textContent || "").trim().length > 0,
        },
    ];
    const selectorList = registry.map(entry => entry.selector).join(",");

    // Shared scene pieces: halo, ground shadow, a floating body, a face.
    const eyes = (x1: number, x2: number, y: number) =>
        `<g class="lwc-empty__eyes"><circle cx="${x1}" cy="${y}" r="2.4"/><circle cx="${x2}" cy="${y}" r="2.4"/></g>`;
    const spark = (x: number, y: number, s: number, delay: number) =>
        `<path class="lwc-empty__spark" style="--d:${delay}ms" d="M${x} ${y - s}q${s * 0.18} ${s * 0.82} ${s} ${s}q-${s * 0.82} ${s * 0.18}-${s} ${s}q-${s * 0.18}-${s * 0.82}-${s}-${s}q${s * 0.82}-${s * 0.18} ${s}-${s}z"/>`;

    const bodies: Record<Exclude<LwcEmptyKind, "glyph">, string> = {
        search: `
            <path class="lwc-empty__stroke lwc-empty__handle" d="M67 57l13 13"/>
            <circle class="lwc-empty__body" cx="54" cy="44" r="19"/>
            <path class="lwc-empty__shine" d="M42 38a13 13 0 0 1 8-8"/>
            <g class="lwc-empty__look">${eyes(48, 60, 43)}<circle class="lwc-empty__mouth-o" cx="54" cy="51" r="2"/></g>`,
        filter: `
            <path class="lwc-empty__body" d="M33 24h54l-20 24v15l-14 8V48z"/>
            <path class="lwc-empty__stroke lwc-empty__rim" d="M37 31h46"/>
            ${eyes(54, 66, 39)}
            <path class="lwc-empty__drop" d="M60 74c-3 4-3 7 0 8c3-1 3-4 0-8z"/>`,
        flag: `
            <path class="lwc-empty__stroke lwc-empty__pole" d="M42 18v62"/>
            <circle class="lwc-empty__knob" cx="42" cy="17" r="3"/>
            <g class="lwc-empty__wave"><path class="lwc-empty__body" d="M44 22c11-6 19 6 32 0v24c-13 6-21-6-32 0z"/>${eyes(55, 66, 33)}</g>`,
        proofs: `
            <rect class="lwc-empty__body" x="36" y="20" width="48" height="56" rx="7"/>
            <path class="lwc-empty__stroke" d="M43 66l11-13 8 8 6-6 9 11"/>
            <circle class="lwc-empty__sun" cx="72" cy="33" r="4.5"/>
            ${eyes(51, 61, 36)}`,
        calendar: `
            <rect class="lwc-empty__body" x="32" y="26" width="56" height="48" rx="9"/>
            <path class="lwc-empty__band" d="M32 35a9 9 0 0 1 9-9h38a9 9 0 0 1 9 9v5H32z"/>
            <path class="lwc-empty__stroke lwc-empty__ring" d="M46 20v11M74 20v11"/>
            ${eyes(52, 68, 53)}
            <path class="lwc-empty__stroke lwc-empty__mouth" d="M56 62h8"/>
            <path class="lwc-empty__ear" d="M88 64l-10 10h4a6 6 0 0 0 6-6z"/>`,
        podium: `
            <rect class="lwc-empty__body" x="30" y="52" width="20" height="24" rx="3"/>
            <rect class="lwc-empty__body" x="70" y="58" width="20" height="18" rx="3"/>
            <rect class="lwc-empty__body lwc-empty__top" x="50" y="42" width="20" height="34" rx="3"/>
            ${eyes(56, 64, 52)}
            <path class="lwc-empty__star" d="M60 18l3.5 7.2 7.9 1.1-5.7 5.6 1.3 7.9-7-3.7-7 3.7 1.3-7.9-5.7-5.6 7.9-1.1z"/>`,
        check: `
            <circle class="lwc-empty__body lwc-empty__calm" cx="60" cy="44" r="21"/>
            <path class="lwc-empty__tick" d="M50 45l7 7 14-15"/>`,
        discussion: `
            <path class="lwc-empty__body" d="M42 22h36a12 12 0 0 1 12 12v12a12 12 0 0 1-12 12H58l-11 9v-9h-5a12 12 0 0 1-12-12V34a12 12 0 0 1 12-12z"/>
            <g class="lwc-empty__typing"><circle cx="49" cy="40" r="3"/><circle cx="60" cy="40" r="3"/><circle cx="71" cy="40" r="3"/></g>`,
        chart: `
            <path class="lwc-empty__stroke lwc-empty__axis" d="M32 22v50h56"/>
            <rect class="lwc-empty__bar" style="--d:0ms" x="40" y="62" width="9" height="10" rx="2"/>
            <rect class="lwc-empty__bar" style="--d:160ms" x="55" y="58" width="9" height="14" rx="2"/>
            <rect class="lwc-empty__bar" style="--d:320ms" x="70" y="64" width="9" height="8" rx="2"/>
            <path class="lwc-empty__stroke lwc-empty__flat" d="M38 44h46"/>`,
    };

    function sceneMarkup(kind: Exclude<LwcEmptyKind, "glyph">): string {
        return `<svg class="lwc-empty__art" viewBox="14 6 92 86" aria-hidden="true" focusable="false">
            <circle class="lwc-empty__halo" cx="60" cy="46" r="34"/>
            <g class="lwc-empty__ground"><ellipse class="lwc-empty__shadow" cx="60" cy="86" rx="24" ry="3.5"/></g>
            ${spark(92, 22, 5, 0)}${spark(26, 34, 3.5, 900)}${spark(96, 62, 3, 1700)}
            <g class="lwc-empty__float">${bodies[kind]}</g>
        </svg>`;
    }

    // Pickers and inline hints get a single bobbing lens beside the words.
    const glyphMarkup = `<svg class="lwc-empty__glyph" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
        <g class="lwc-empty__float"><circle class="lwc-empty__body" cx="10" cy="10" r="6.5"/><path class="lwc-empty__stroke" d="M15 15l5 5"/>
        <circle class="lwc-empty__pupil" cx="8.4" cy="9.6" r="1.1"/><circle class="lwc-empty__pupil" cx="11.8" cy="9.6" r="1.1"/></g>
    </svg>`;

    function motionOn(): boolean {
        return root.dataset["lwcMotion"] === "on" && !reduced.matches;
    }

    function syncPhase(host: HTMLElement): void {
        // A negative delay puts a fresh scene on the shared clock.
        host.style.setProperty("--lwc-empty-phase", `${-(performance.now() % loopMs)}ms`);
    }

    const manualKinds = new WeakMap<Element, LwcEmptyKind>();
    const entrances = new Map<HTMLElement, { timer: number; until: number }>();
    // Covers the longest entrance in empty-state.css: a board scene landing
    // and its words settling under it.
    const entranceMs = 760;
    function finishEntrance(host: HTMLElement): void {
        window.clearTimeout(entrances.get(host)?.timer);
        entrances.delete(host);
        host.classList.remove("lwc-empty--enter");
    }

    const artOf = (host: Element) =>
        host.querySelector<SVGElement>(":scope > .lwc-empty__art, :scope > .lwc-empty__glyph");

    // One-off gestures run through the Web Animations API, never classes, so
    // they cannot feed the observer. Every one is cancelled with the loops.
    const gestures = new Set<Animation>();
    function play(target: Element | null | undefined, keyframes: Keyframe[], options: KeyframeAnimationOptions): Animation | null {
        if (!target || typeof (target as HTMLElement).animate !== "function" || !target.getClientRects().length) return null;
        try {
            const animation = target.animate(keyframes, options);
            gestures.add(animation);
            const forget = () => gestures.delete(animation);
            animation.addEventListener("finish", forget);
            animation.addEventListener("cancel", forget);
            return animation;
        } catch {
            return null;
        }
    }

    // A fresh empty state points once at its way back, after it has landed.
    function pingWayBack(host: Element): void {
        const entry = registry.find(item => host.matches(item.selector));
        const target = entry?.wayBack?.(host);
        if (!(target instanceof HTMLElement)) return;
        const ring = getComputedStyle(target).getPropertyValue("--lwc-empty-line").trim() || "currentColor";
        play(target, [
            { boxShadow: `0 0 0 0 color-mix(in srgb, ${ring} 50%, transparent)` },
            { boxShadow: `0 0 0 10px color-mix(in srgb, ${ring} 0%, transparent)` },
        ], { duration: 760, delay: 520, iterations: 2, easing: "cubic-bezier(0.22, 1, 0.36, 1)" });
    }

    function decorate(host: Element, kind: LwcEmptyKind, enter = motionOn()): void {
        if (!(host instanceof HTMLElement)) return;
        const art = artOf(host);
        const previous = host.getAttribute(marker);
        if (previous === kind && art) return;
        finishEntrance(host);
        art?.remove();
        host.setAttribute(marker, kind);
        host.classList.add("lwc-empty");
        host.classList.toggle("lwc-empty--glyph", kind === "glyph");
        host.classList.toggle("lwc-empty--scene", kind !== "glyph");
        host.insertAdjacentHTML("afterbegin", kind === "glyph" ? glyphMarkup : sceneMarkup(kind));
        syncPhase(host);
        // Updating a hint or changing search/filter scenes keeps the existing host still.
        if (previous || !enter || root.hasAttribute("data-lwc-empty-restoring")
            || !host.getClientRects().length || host.closest('[aria-busy="true"]')) return;
        host.classList.add("lwc-empty--enter");
        entrances.set(host, { timer: window.setTimeout(() => finishEntrance(host), entranceMs), until: performance.now() + entranceMs });
        pingWayBack(host);
    }

    // Another miss on a board that is already empty: once the typing settles,
    // the scene shakes its head instead of sitting still.
    let nudgeTimer = 0;
    let nudgeRevision = 0;
    function cancelNudge(): void {
        window.clearTimeout(nudgeTimer);
        ++nudgeRevision;
    }
    function nudge(host: HTMLElement): void {
        cancelNudge();
        if (!motionOn() || root.hasAttribute("data-lwc-empty-restoring")) return;
        const revision = nudgeRevision;
        nudgeTimer = window.setTimeout(async () => {
            const art = artOf(host);
            const body = art?.querySelector(".lwc-empty__float");
            if (!art || !body || !body.isConnected) return;
            // The landing and any preceding shake get to finish. A newer edit
            // supersedes this one, even if its debounce expires during a gesture.
            const inFlight = body.getAnimations().filter(a => gestures.has(a));
            await Promise.allSettled(inFlight.map(a => a.finished));
            if (revision !== nudgeRevision || !body.isConnected || !motionOn() || root.hasAttribute("data-lwc-empty-restoring")) return;
            const origin = { transformBox: "fill-box", transformOrigin: "50% 100%" };
            play(body, [
                { ...origin, transform: "none" },
                { ...origin, transform: "translateX(-5px) rotate(-8deg)", offset: 0.2 },
                { ...origin, transform: "translateX(4px) rotate(6deg)", offset: 0.45 },
                { ...origin, transform: "translateX(-2px) rotate(-2deg)", offset: 0.7 },
                { ...origin, transform: "none" },
            ], { duration: 480, easing: "ease-in-out", composite: "add" });
        }, Math.max(260, (entrances.get(host)?.until ?? 0) - performance.now()));
    }

    function reconcile(host: Element, enter: boolean): void {
        if (!(host instanceof HTMLElement) || !host.isConnected) return;
        const entry = registry.find(entry => host.matches(entry.selector) && (!entry.accepts || entry.accepts(host)));
        if (entry) {
            decorate(host, typeof entry.kind === "function" ? entry.kind(host) : entry.kind, enter);
        } else if (manualKinds.has(host)) {
            decorate(host, manualKinds.get(host)!, enter);
        } else if (host.hasAttribute(marker)) {
            finishEntrance(host);
            host.removeAttribute(marker);
            host.classList.remove("lwc-empty", "lwc-empty--glyph", "lwc-empty--scene");
            host.querySelector(":scope > .lwc-empty__art, :scope > .lwc-empty__glyph")?.remove();
            host.style.removeProperty("--lwc-empty-phase");
        }
    }

    const candidates = `${selectorList}, [${marker}]`;
    function hostsIn(node: Node): Element[] {
        if (!(node instanceof Element) || node instanceof SVGElement) return [];
        return [...(node.matches(candidates) ? [node] : []), ...node.querySelectorAll(candidates)];
    }

    // Mutations caused by our own synchronous decoration must not feed back into
    // the observer. No global input-time layout reads or detached-host snapshots.
    const observer = new MutationObserver(records => {
        const touched = new Set<Element>();
        for (const record of records) {
            const target = record.target instanceof Element ? record.target : record.target.parentElement;
            const host = target?.closest(candidates);
            if (host) touched.add(host);
            record.addedNodes.forEach(node => hostsIn(node).forEach(item => touched.add(item)));
            // A removed class can invalidate a previously decorated host.
            if (target?.hasAttribute(marker)) touched.add(target);
        }
        observer.disconnect();
        for (const host of entrances.keys()) if (!host.isConnected) finishEntrance(host);
        touched.forEach(host => reconcile(host, motionOn()));
        observe();
    });
    function observe(): void {
        observer.observe(document.body, {
            childList: true, subtree: true, characterData: true,
            attributes: true, attributeFilter: ["class"],
        });
    }

    function stopEntrances(): void {
        cancelNudge();
        for (const host of entrances.keys()) finishEntrance(host);
        for (const animation of [...gestures]) animation.cancel();
    }
    const preferenceChanged = () => { if (reduced.matches) stopEntrances(); };
    if (typeof reduced.addEventListener === "function") reduced.addEventListener("change", preferenceChanged);
    else reduced.addListener?.(preferenceChanged);
    window.addEventListener("pagehide", () => {
        root.setAttribute("data-lwc-empty-restoring", "");
        stopEntrances();
    });
    window.addEventListener("pageshow", event => {
        if (event.persisted) root.setAttribute("data-lwc-empty-restoring", "");
        stopEntrances();
    });
    const resume = (event: Event) => {
        if (!event.isTrusted) return;
        root.removeAttribute("data-lwc-empty-restoring");
    };
    window.addEventListener("pointerdown", resume, true);
    window.addEventListener("keydown", resume, true);
    // Paste and dictation change a search without a key press.
    window.addEventListener("input", resume, true);

    function start(): void {
        hostsIn(document.body).forEach(host => reconcile(host, false));
        observe();
    }
    window.LwcEmptyState = {
        decorate: (host, kind, revisedSearch = false) => {
            if (!registry.some(entry => host.matches(entry.selector))) manualKinds.set(host, kind);
            const again = revisedSearch && host.getAttribute(marker) === kind && !!artOf(host);
            decorate(host, kind);
            if (again && host instanceof HTMLElement) nudge(host);
        },
        kinds: ["search", "filter", "flag", "proofs", "calendar", "podium", "check", "discussion", "chart", "glyph"],
    };
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start, { once: true });
    else start();
})();
