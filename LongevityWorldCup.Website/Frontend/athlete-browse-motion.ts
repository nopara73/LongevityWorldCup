// Browsing the competition as one continuous motion.
//
// - Opening and closing move the whole readable card, keeping identity attached.
// - Stepping between athletes (buttons, arrow keys or a horizontal swipe)
//   gives the new profile a small directional arrival without hiding its content.
// - The radar summary counts in once it is on screen.
// - The shared motion controller owns board movement when rankings change.
// - Closing returns scroll and focus to the row of the athlete you ended on.
//
// This classic script observes content and receives explicit dialog lifecycle
// events for deterministic scroll and focus return. It never delays
// or replaces their own behaviour and never blocks input. The real elements
// stay visible and interactive throughout. Motion waits for the visitor's first press, matching
// the shared motion gate, and prefers-reduced-motion keeps all of it off apart
// from the scroll and focus return.

interface Window {
    LwcBoardArrival?: { meet(slug: string): boolean };
}

(() => {
    const modal = document.getElementById("detailsModal");
    if (!modal) return;

    type Source = { readonly row: HTMLElement; readonly slug: string; readonly at: number };
    type CloseReturn = { scrollTop: number; returnFocusTo: HTMLElement | null };
    type Figure = { readonly prefix: string; readonly sign: string; readonly value: number; readonly decimals: number; readonly suffix: string };
    type Swipe = { readonly id: number; readonly x: number; readonly y: number; readonly t: number; dx: number; active: boolean; readonly profile: HTMLElement };

    const root = document.documentElement;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    const rowSelector = "tr[data-athlete-name], .podium-item[data-athlete-name]";
    const figureSelector = "#ageRadarCenterValue, #ageRadarCenterBio";
    const swipeExclusions = "a, button, input, select, textarea, canvas, iframe, [contenteditable]:not([contenteditable='false']), [role='button'], [role='slider'], [role='tablist'], [role='listbox'], [role='menu'], .age-clock-switch, .athlete-share-menu";
    let gateOpen = false;

    function enabled(): boolean {
        return !reduced.matches && (gateOpen || root.dataset["lwcMotion"] === "on");
    }

    function openGate(event: Event): void {
        if (event.isTrusted && !reduced.matches && !gateOpen) {
            readMotionValues();
            gateOpen = true;
        }
    }
    window.addEventListener("pointerdown", openGate, true);
    window.addEventListener("keydown", openGate, true);

    // Snapshot the shared values before hydration changes the card. Reading
    // root computed styles from the ready event forced the newly rebuilt
    // profile to resolve styles synchronously inside every pager click.
    const motionValues = new Map<string, string>();
    function readMotionValues(): void {
        const style = getComputedStyle(root);
        for (const name of ["--lwc-motion-fast", "--lwc-motion-base", "--lwc-motion-slow", "--lwc-ease-standard", "--lwc-ease-enter"]) {
            motionValues.set(name, style.getPropertyValue(name));
        }
    }

    // Durations and easings still follow the current shared motion tokens.
    function token(name: string, fallback: number): number {
        const value = parseFloat(motionValues.get(name) || "");
        return Number.isFinite(value) && value > 0 ? value : fallback;
    }

    function ease(name: string, fallback: string): string {
        return motionValues.get(name)?.trim() || fallback;
    }

    const standardEase = (): string => ease("--lwc-ease-standard", "cubic-bezier(0.2, 0, 0, 1)");
    const enterEase = (): string => ease("--lwc-ease-enter", "cubic-bezier(0, 0, 0, 1)");

    const content = (): HTMLElement | null => modal.querySelector<HTMLElement>(".modal-content");
    const isOpen = (): boolean => modal.style.display === "block";
    const isClosing = (): boolean => modal.classList.contains("fade-out");
    const currentSlug = (): string => content()?.dataset["athleteSlug"] || "";

    function slugOf(row: Element): string {
        const link = row.querySelector<HTMLAnchorElement>("a.athlete-name[href], a.athlete-profile-link[href]");
        if (!link) return "";
        const match = /^\/athlete\/([^/?#]+)/.exec(new URL(link.href, location.href).pathname);
        if (!match?.[1]) return "";
        try {
            return decodeURIComponent(match[1]).toLowerCase();
        } catch {
            return match[1].toLowerCase();
        }
    }

    function shown(element: Element | null): element is HTMLElement {
        return element instanceof HTMLElement && element.getClientRects().length > 0
            && getComputedStyle(element).visibility !== "hidden";
    }

    function inViewport(rect: DOMRect, margin = 0): boolean {
        return rect.height > 0 && rect.bottom > -margin && rect.top < innerHeight + margin;
    }

    function findRow(slug: string): HTMLElement | null {
        if (!slug) return null;
        for (const row of document.querySelectorAll<HTMLElement>(rowSelector)) {
            if (!modal!.contains(row) && slugOf(row) === slug && shown(row)) return row;
        }
        return null;
    }

    // Move the actual card as one unit. A blank surface above it, with separate
    // portrait/name copies, hid useful content and detached the identity during
    // interrupted layout and paint. The card stays readable and interactive.
    let pendingSource: Source | null = null;
    let openerSlug = "";
    let generation = 0;
    let cardEntrance: Animation | null = null;
    let stepEntrance: Animation | null = null;

    function clearMotion(): void {
        generation++;
        cancelSwipe(false);
        cardEntrance?.cancel();
        cardEntrance = null;
        stepEntrance?.cancel();
        stepEntrance = null;
    }

    function playSafely(action: () => void): void {
        try { action(); } catch { clearMotion(); }
    }

    document.addEventListener("click", event => {
        if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        if (!(event.target instanceof Element)) return;
        const row = event.target.closest<HTMLElement>(rowSelector);
        if (!row || modal.contains(row)) return;
        const slug = slugOf(row);
        if (slug) pendingSource = { row, slug, at: performance.now() };
    }, true);

    function enterFromRow(source: Source): void {
        const card = content();
        if (!card || !isOpen() || isClosing() || !source.row.isConnected) return;
        if (card.matches(".guess-mode, .is-loading, .has-load-error") || currentSlug() !== source.slug) return;
        const rowRect = source.row.getBoundingClientRect();
        if (!inViewport(rowRect)) return;
        const cardRect = card.getBoundingClientRect();
        const dy = Math.max(-18, Math.min(18, rowRect.top - cardRect.top));
        cardEntrance?.cancel();
        cardEntrance = card.animate([
            { transform: `translateY(${dy}px) scale(.985)`, opacity: .94 },
            { transform: "none", opacity: 1 }
        ], { duration: token("--lwc-motion-slow", 280), easing: standardEase() });
    }

    function enterStep(): void {
        const card = content();
        const direction = card?.dataset["athleteStep"];
        const profile = card?.querySelector<HTMLElement>("#athlete-profile");
        stepEntrance?.cancel();
        stepEntrance = null;
        if (!profile || !direction || !enabled() || !isOpen() || isClosing()
            || card?.matches(".guess-mode, .is-loading, .has-load-error")) return;
        stepEntrance = profile.animate([
            { transform: `translateX(${direction === "previous" ? -12 : 12}px)`, opacity: .94 },
            { transform: "none", opacity: 1 }
        ], { duration: token("--lwc-motion-base", 200), easing: enterEase() });
    }

    // Line up the locked board before the fade exposes it. A rotation or
    // text resize may have moved even the original link off the screen.
    function bringRowIntoView(row: HTMLElement): number | null {
        const body = document.body;
        if (!body.classList.contains("athlete-scroll-locked")) return null;
        const saved = body.scrollTop;
        const rect = row.getBoundingClientRect();
        // A visible return target should stay where the visitor left it. The
        // old percentage margins re-centered visible rows near the bottom,
        // especially when the phone rank rail made names wrap onto more lines.
        const head = row.closest("table")?.tHead;
        // Only sticky headings can cover a row. A compact table keeps its
        // column labels for screen readers, clipped beside the first link.
        const stickyHead = head && getComputedStyle(head).position === "sticky";
        const bannerBottom = document.querySelector("header[role='banner']")?.getBoundingClientRect().bottom ?? 0;
        const coveredTop = Math.max(0, bannerBottom, ...Array.from(head?.querySelectorAll("th") ?? [])
            .filter(cell => stickyHead || getComputedStyle(cell).position === "sticky")
            .map(cell => cell.getBoundingClientRect().bottom));
        // Native scroll anchoring may already have followed a reflow.
        // Unlock at that position, not the offset from before the resize.
        if (rect.top >= coveredTop && rect.bottom <= innerHeight) return saved;
        const max = Math.max(0, body.scrollHeight - body.clientHeight);
        const top = coveredTop > 0 && coveredTop + rect.height <= innerHeight ? coveredTop : 0;
        const target = Math.round(Math.min(max, Math.max(0, rect.top + saved - (top + innerHeight - rect.height) / 2)));
        if (Math.abs(target - saved) < 1) return saved;
        body.scrollTo({ top: target, behavior: "instant" });
        return body.scrollTop;
    }

    // A profile that opened with the page has nothing to return to. Its
    // visitor meets the athlete's own row instead, below everyone ahead of
    // them, and watches the card fold into it. Guess My Age keeps its own close.
    const startParams = new URLSearchParams(location.search);
    let startsOnProfile = !startParams.has("guessmyage")
        && (/^\/athlete\/[^/]+\/?$/i.test(location.pathname) || startParams.has("athlete"));
    let openedWithPage = false;

    function settleInto(row: HTMLElement): void {
        row.parentElement?.querySelectorAll("[aria-current='location']").forEach(other => other.removeAttribute("aria-current"));
        row.setAttribute("aria-current", "location");
        const card = content();
        if (!card || !enabled()) return;
        const rowRect = row.getBoundingClientRect();
        const cardRect = card.getBoundingClientRect();
        if (!inViewport(rowRect) || !cardRect.height) return;
        const x = Math.min(cardRect.width, Math.max(0, rowRect.left + rowRect.width / 2 - cardRect.left));
        const y = Math.min(cardRect.height, Math.max(0, rowRect.top + rowRect.height / 2 - cardRect.top));
        card.style.setProperty("--athlete-arrival-origin", `${Math.round(x)}px ${Math.round(y)}px`);
        card.dataset["athleteArrival"] = "";
    }

    function onClosing(state: CloseReturn): void {
        clearMotion();
        resetCounts();
        const slug = currentSlug();
        const arrived = openedWithPage && !state.returnFocusTo;
        openedWithPage = false;
        let row = slug !== openerSlug || arrived ? findRow(slug) : null;
        if (arrived && !row && window.LwcBoardArrival?.meet(slug)) row = findRow(slug);
        if (row) {
            const link = row.querySelector<HTMLElement>("a.athlete-name") || row.querySelector<HTMLElement>("a.athlete-profile-link");
            if (shown(link)) state.returnFocusTo = link;
        }
        const target = row ?? state.returnFocusTo;
        if (shown(target)) state.scrollTop = bringRowIntoView(target) ?? state.scrollTop;
        if (arrived && row) settleInto(row);
    }

    function clearArrival(): void {
        const card = content();
        if (!card || !("athleteArrival" in card.dataset)) return;
        delete card.dataset["athleteArrival"];
        card.style.removeProperty("--athlete-arrival-origin");
    }

    // A horizontal swipe drags the profile and steps on release.
    let swipe: Swipe | null = null;

    function horizontallyScrollable(element: Element, boundary: Element): boolean {
        for (let node: Element | null = element; node && node !== boundary; node = node.parentElement) {
            if (node.scrollWidth > node.clientWidth + 1 && /(auto|scroll)/.test(getComputedStyle(node).overflowX)) return true;
        }
        return false;
    }

    function stepButton(direction: "previous" | "next"): HTMLButtonElement | null {
        const button = modal!.querySelector<HTMLButtonElement>(`.modal-content > .athlete-steps:not([hidden]) .athlete-step[data-step="${direction}"]`);
        return button && !button.disabled ? button : null;
    }

    let swipeReturn: Animation | null = null;
    function cancelSwipe(animate = true): void {
        swipeReturn?.cancel();
        swipeReturn = null;
        if (!swipe) return;
        const { profile, active, id } = swipe;
        swipe = null;
        window.LwcTouch?.release(profile);
        if (profile.hasPointerCapture(id)) profile.releasePointerCapture(id);
        if (!active) return;
        const from = profile.style.translate;
        profile.style.translate = "";
        profile.style.opacity = "";
        if (from && animate && enabled()) {
            swipeReturn = profile.animate([{ translate: from }, { translate: "0 0" }], { duration: token("--lwc-motion-fast", 140), easing: standardEase() });
        }
    }

    modal.addEventListener("pointerdown", event => {
        if (event.pointerType === "touch" && !event.isPrimary) { cancelSwipe(); return; }
        if (event.pointerType !== "touch" || !event.isPrimary || !(event.target instanceof Element)) return;
        cancelSwipe(false);
        const card = content();
        const profile = event.target.closest<HTMLElement>("#athlete-profile");
        if (!card || !profile || !isOpen() || isClosing() || card.matches(".guess-mode, .is-loading, .has-load-error")) return;
        if (event.clientX < 20 || event.clientX > innerWidth - 20 || !window.getSelection()?.isCollapsed) return;
        if (event.target.closest(swipeExclusions) || horizontallyScrollable(event.target, profile)) return;
        if (!stepButton("previous") && !stepButton("next")) return;
        swipe = { id: event.pointerId, x: event.clientX, y: event.clientY, t: performance.now(), dx: 0, active: false, profile };
    }, { passive: true });

    modal.addEventListener("pointermove", event => {
        if (!swipe || event.pointerId !== swipe.id) return;
        const dx = event.clientX - swipe.x;
        const dy = event.clientY - swipe.y;
        if (!swipe.active) {
            if (Math.abs(dy) > 12 && Math.abs(dy) > Math.abs(dx)) {
                swipe = null;
                return;
            }
            if (Math.abs(dx) < 12 || Math.abs(dx) < Math.abs(dy) * 1.5) return;
            if (window.LwcTouch && !window.LwcTouch.claim(swipe.profile)) { cancelSwipe(false); return; }
            swipe.active = true;
            // Capture only after horizontal intent; native vertical pan and
            // pinch still cancel the gesture through pointercancel.
            if (event.isTrusted) swipe.profile.setPointerCapture(event.pointerId);
        }
        swipe.dx = dx;
        if (!enabled()) return;
        // Resist where there is no neighbour to reach.
        const shift = stepButton(dx < 0 ? "next" : "previous") ? dx * 0.6 : dx * 0.18;
        swipe.profile.style.translate = `${shift}px 0`;
        swipe.profile.style.opacity = String(1 - Math.min(0.3, Math.abs(shift) / 600));
    }, { passive: true });

    modal.addEventListener("touchmove", event => {
        // Once a horizontal swipe owns the gesture, do not leave the browser
        // panning underneath it and consuming the next tap to stop scrolling.
        // Vertical intent and multiple fingers retain their native behavior.
        if (swipe?.active && event.touches.length === 1 && event.cancelable) event.preventDefault();
    }, { passive: false });

    modal.addEventListener("pointerup", event => {
        if (!swipe || event.pointerId !== swipe.id) return;
        const { dx, t, active, profile } = swipe;
        const velocity = Math.abs(dx) / Math.max(1, performance.now() - t);
        const button = active && (Math.abs(dx) > 64 || (Math.abs(dx) > 24 && velocity > 0.45))
            ? stepButton(dx < 0 ? "next" : "previous") : null;
        if (!button) {
            cancelSwipe();
            return;
        }
        // The dragged athlete leaves from where the finger let go.
        button.click();
        cancelSwipe(false);
    });
    modal.addEventListener("pointercancel", () => cancelSwipe());
    modal.addEventListener("lostpointercapture", event => {
        // Touch starts with implicit capture on the hit child. Moving capture
        // to the profile releases that child without ending this gesture.
        if (swipe && event.pointerId === swipe.id && !swipe.profile.hasPointerCapture(event.pointerId)) cancelSwipe();
    });
    window.addEventListener("blur", () => cancelSwipe(false));
    document.addEventListener("lwc:gesture-cancel", () => cancelSwipe(false));
    document.addEventListener("visibilitychange", () => { if (document.hidden) cancelSwipe(false); });

    // --- Radar figures count in --------------------------------------------------------------

    const counts = new WeakMap<Element, number>();
    let shownText = new WeakMap<Element, string>();
    const waiting = new Map<HTMLElement, string | null>();
    const pendingCounts = new Map<HTMLElement, boolean>();
    let countBatchQueued = false;
    const watcher = "IntersectionObserver" in window ? new IntersectionObserver(entries => {
        const ready: { figure: HTMLElement; previous: string | null; color: string }[] = [];
        for (const entry of entries) {
            const figure = entry.target;
            if (!entry.isIntersecting || !(figure instanceof HTMLElement) || !waiting.has(figure)) continue;
            ready.push({ figure, previous: waiting.get(figure) ?? null, color: getComputedStyle(figure).color });
        }
        for (const { figure, previous, color } of ready) {
            watcher?.unobserve(figure);
            waiting.delete(figure);
            countIn(figure, previous, color);
        }
    }) : null;

    function parseFigure(text: string): Figure | null {
        const match = /([+\-−]?)(\d+(?:\.\d+)?)/.exec(text);
        if (!match?.[2]) return null;
        const sign = match[1] || "";
        const magnitude = parseFloat(match[2]);
        return {
            prefix: text.slice(0, match.index),
            sign,
            value: sign === "-" || sign === "−" ? -magnitude : magnitude,
            decimals: match[2].split(".")[1]?.length ?? 0,
            suffix: text.slice(match.index + match[0].length)
        };
    }

    function startValue(figure: Element, value: number): number {
        if (figure.id !== "ageRadarCenterBio") return 0;
        const chrono = parseFloat(modal!.querySelector("#chronologicalAge")?.textContent || "");
        return Number.isFinite(chrono) ? chrono : value;
    }

    function stopCount(figure: HTMLElement): void {
        const frame = counts.get(figure);
        if (frame === undefined && !figure.hasAttribute("data-lwc-count") && !figure.style.getPropertyValue("--lwc-count-color")) return;
        if (frame !== undefined) cancelAnimationFrame(frame);
        counts.delete(figure);
        delete figure.dataset["lwcCount"];
        figure.style.removeProperty("--lwc-count-color");
    }

    // The figure keeps its real text throughout; only a drawn overlay counts,
    // so reading, copying and assistive technology always get the result.
    function countIn(figure: HTMLElement, previous: string | null, color: string): void {
        const text = figure.textContent || "";
        const target = parseFigure(text);
        stopCount(figure);
        shownText.set(figure, text);
        if (!target || !enabled() || !isOpen() || isClosing()) return;
        const before = previous === null ? null : parseFigure(previous);
        const from = before ? before.value : startValue(figure, target.value);
        if (Math.abs(from - target.value) < Math.pow(10, -target.decimals) / 2) return;
        const duration = Math.max(token("--lwc-motion-slow", 280) * 1.6, 420);
        const start = performance.now();
        const format = (value: number): string => {
            const sign = value < 0 ? (target.sign === "−" ? "−" : "-") : (target.sign === "+" && value > 0 ? "+" : "");
            return `${target.prefix}${sign}${Math.abs(value).toFixed(target.decimals)}${target.suffix}`;
        };
        const tick = (now: number): void => {
            const progress = Math.max(0, Math.min(1, (now - start) / duration));
            if (progress >= 1 || !enabled() || !isOpen() || isClosing() || !figure.isConnected || (figure.textContent || "") !== text) {
                stopCount(figure);
                return;
            }
            figure.dataset["lwcCount"] = format(from + (target.value - from) * (1 - Math.pow(1 - progress, 3)));
            counts.set(figure, requestAnimationFrame(tick));
        };
        figure.style.setProperty("--lwc-count-color", color);
        figure.dataset["lwcCount"] = format(from);
        counts.set(figure, requestAnimationFrame(tick));
    }

    // `fresh` counts from the figure's starting rule; otherwise a changed
    // figure counts on from the value it showed before.
    function scheduleCount(figure: HTMLElement, fresh: boolean): void {
        pendingCounts.set(figure, fresh || pendingCounts.get(figure) === true);
        if (countBatchQueued) return;
        countBatchQueued = true;
        queueMicrotask(flushCounts);
    }

    function flushCounts(): void {
        countBatchQueued = false;
        const batch = [...pendingCounts];
        pendingCounts.clear();
        // Let the browser report visibility after layout. Reading every figure's
        // geometry here forced the rebuilt profile to lay out inside a pager
        // click, even when all the age figures were below the fold.
        // The fallback also separates its reads from counter style changes.
        const ready: { figure: HTMLElement; text: string; previous: string | null; visible: boolean; color: string }[] = [];
        for (const [figure, fresh] of batch) {
            if (!figure.isConnected) continue;
            const text = figure.textContent || "";
            const previous = fresh ? null : shownText.get(figure) ?? null;
            if (!fresh && text === previous) continue;
            if (!enabled() || !isOpen() || isClosing() || content()?.classList.contains("is-loading")) {
                shownText.set(figure, text);
                continue;
            }
            if (watcher) {
                shownText.set(figure, text);
                stopCount(figure);
                waiting.set(figure, previous);
                watcher.unobserve(figure);
                watcher.observe(figure);
                continue;
            }
            const visible = shown(figure) && inViewport(figure.getBoundingClientRect());
            const color = visible ? figure.style.getPropertyValue("--lwc-count-color") || getComputedStyle(figure).color : "";
            ready.push({ figure, text, previous, visible, color });
        }
        for (const { figure, text, previous, visible, color } of ready) {
            if (visible) {
                countIn(figure, previous, color);
            } else {
                shownText.set(figure, text);
                stopCount(figure);
            }
        }
    }

    function resetCounts(): void {
        pendingCounts.clear();
        waiting.forEach((_, figure) => watcher?.unobserve(figure));
        waiting.clear();
        modal!.querySelectorAll<HTMLElement>(figureSelector).forEach(stopCount);
        shownText = new WeakMap();
    }

    function initializeProfileHeader(): void {
        const profile = modal!.querySelector<HTMLElement>("#athlete-profile");
        const portrait = profile?.querySelector(".portrait-wrapper");
        const rail = profile?.querySelector<HTMLElement>(".athlete-links");
        if (!profile || !portrait || !rail) return;

        const halo = document.createElement("span");
        halo.className = "profile-stage-halo";
        halo.setAttribute("aria-hidden", "true");
        portrait.append(halo);

        const lens = document.createElement("span");
        lens.className = "profile-stage-glide";
        lens.setAttribute("aria-hidden", "true");
        rail.prepend(lens);
        const actions = Array.from(rail.querySelectorAll<HTMLElement>(":scope > a, :scope > .athlete-share-wrapper > button"));
        type Ring = { action: HTMLElement; x: number; top: number; width: number };
        let rings: Ring[] = [];
        let active: Ring | undefined;

        const highlight = (ring: Ring | undefined, animate: boolean): void => {
            if (ring?.action === active?.action && ring?.x === active?.x && ring?.top === active?.top) return;
            if (ring) {
                lens.classList.toggle("is-snapping", !animate || !active);
                lens.style.setProperty("--glide-x", `${ring.x}px`);
                lens.style.setProperty("--glide-y", `${ring.top}px`);
            }
            rail.classList.toggle("is-gliding", !!ring);
            active = ring;
        };
        const ringAt = (target: EventTarget | null): Ring | undefined =>
            target instanceof Element ? rings.find(ring => ring.action.contains(target)) : undefined;
        const hovered = (): Ring | undefined => rings.find(ring => ring.action.matches(":hover"));
        rail.addEventListener("focusin", event => highlight(ringAt(event.target) ?? hovered(), true));
        rail.addEventListener("focusout", event => highlight(ringAt(event.relatedTarget) ?? hovered(), true));
        rail.addEventListener("pointerover", event => {
            if (event.pointerType !== "touch") highlight(ringAt(event.target) ?? ringAt(document.activeElement), true);
        });
        rail.addEventListener("pointerleave", () => highlight(ringAt(document.activeElement), true));

        // Read layout offsets together. The card's entrance and the icon's hover
        // transform can move its painted bounds without moving the action rail.
        const measureRail = (): void => {
            if (!isOpen() || isClosing() || content()?.classList.contains("guess-mode")) return;
            const previous = rings;
            rings = [];
            for (const action of actions) {
                const icon = action.querySelector<HTMLElement>(":scope > i");
                const width = icon?.offsetWidth;
                if (!icon || !width) continue;
                let x = width / 2;
                let top = 0;
                for (let node: HTMLElement | null = icon; node && node !== rail; node = node.offsetParent as HTMLElement | null) {
                    x += node.offsetLeft;
                    top += node.offsetTop;
                }
                rings.push({ action, x, top, width });
            }

            const current = ringAt(document.activeElement) ?? hovered();
            const unchanged = rings.length === previous.length && rings.every((ring, index) => {
                const old = previous[index];
                return old?.action === ring.action && old.x === ring.x && old.top === ring.top && old.width === ring.width;
            });
            if (unchanged) {
                highlight(current, false);
                return;
            }

            const first = rings[0];
            const last = rings.at(-1);
            const sameRow = first && last && last.x > first.x && rings.every(ring => Math.abs(ring.top - first.top) < 2);
            rail.classList.toggle("has-rail", !!sameRow);
            if (sameRow) {
                const length = last.x - first.x;
                const cuts = rings.map(ring => {
                    const start = Math.max(0, ring.x - first.x - ring.width / 2 - 4);
                    const end = Math.min(length, ring.x - first.x + ring.width / 2 + 4);
                    return `#000 ${start}px, transparent ${start}px, transparent ${end}px, #000 ${end}px`;
                });
                rail.style.setProperty("--rail-from", `${first.x}px`);
                rail.style.setProperty("--rail-len", `${length}px`);
                rail.style.setProperty("--rail-mask", `linear-gradient(90deg, ${cuts.join(", ")})`);
            }
            highlight(current, false);
        };

        let frame = 0;
        const schedule = (): void => {
            if (!frame && isOpen()) frame = requestAnimationFrame(() => { frame = 0; measureRail(); });
        };
        modal!.addEventListener("athlete-dialog-ready", schedule);
        modal!.addEventListener("athlete-dialog-closed", () => highlight(undefined, false));
        if (typeof ResizeObserver === "function") {
            const observer = new ResizeObserver(schedule);
            observer.observe(rail);
            for (const action of actions) observer.observe(action);
        } else {
            window.addEventListener("resize", schedule);
            document.fonts?.ready.then(schedule);
        }
        schedule();
    }

    initializeProfileHeader();

    // --- Dialog lifecycle --------------------------------------------------------------

    let wasOpen = isOpen();
    // The page may already show the profile it was opened with.
    if (wasOpen) {
        openedWithPage = startsOnProfile;
        startsOnProfile = false;
    }
    let observedContent: HTMLElement | null = null;
    let figuresFor = "";

    const contentObserver = new MutationObserver(records => {
        const card = content();
        if (!card) return;
        const own = (name: string) => records.some(record => record.type === "attributes" && record.target === card && record.attributeName === name);
        if (own("class")) {
            if (card.classList.contains("is-loading")) {
                resetCounts();
                figuresFor = "";
                return;
            }
            if (figuresFor !== currentSlug()) {
                // A profile has just finished loading: its figures count in fresh.
                figuresFor = currentSlug();
                card.querySelectorAll<HTMLElement>(figureSelector).forEach(figure => scheduleCount(figure, true));
                return;
            }
        }
        const changed = new Set<HTMLElement>();
        for (const record of records) {
            if (record.type === "attributes") continue;
            const node = record.target instanceof Element ? record.target : record.target.parentElement;
            const figure = node?.closest<HTMLElement>(figureSelector);
            if (figure && card.contains(figure)) changed.add(figure);
        }
        changed.forEach(figure => scheduleCount(figure, false));
    });

    function observeContent(): void {
        const card = content();
        if (!card || card === observedContent) return;
        contentObserver.disconnect();
        observedContent = card;
        contentObserver.observe(card, { attributes: true, attributeFilter: ["class"] });
        card.querySelectorAll(figureSelector).forEach(figure =>
            contentObserver.observe(figure, { childList: true, characterData: true, subtree: true }));
    }

    new MutationObserver(() => {
        const open = isOpen();
        if (open && !wasOpen) {
            observeContent();
            const source = pendingSource && performance.now() - pendingSource.at < 1500 ? pendingSource : null;
            pendingSource = null;
            openerSlug = source?.slug || currentSlug();
            openedWithPage = startsOnProfile && !source;
            startsOnProfile = false;
            const currentGeneration = generation;
            if (source && enabled()) requestAnimationFrame(() => {
                if (currentGeneration === generation && enabled()) playSafely(() => enterFromRow(source));
            });
        } else if (!open && wasOpen) {
            clearMotion();
            resetCounts();
            figuresFor = "";
        }
        wasOpen = open;
    }).observe(modal, { attributes: true, attributeFilter: ["style", "class"] });
    modal.addEventListener("athlete-dialog-loading", event => {
        if (enabled()) readMotionValues();
        if (!isOpen() || isClosing()) openerSlug = (event as CustomEvent<{ slug: string }>).detail.slug;
        clearMotion();
        resetCounts();
        figuresFor = "";
    });
    modal.addEventListener("athlete-dialog-closing", event => onClosing((event as CustomEvent<CloseReturn>).detail));
    modal.addEventListener("athlete-dialog-closed", () => { clearMotion(); clearArrival(); });
    modal.addEventListener("athlete-dialog-ready", () => playSafely(enterStep));
    observeContent();

    reduced.addEventListener("change", () => {
        if (!reduced.matches) return;
        gateOpen = false;
        clearMotion();
        resetCounts();
    });
})();
