// Shared desktop pointer and keyboard layer: the desktop counterpart of
// touch.ts. pointer.css owns how every state looks; this classic script only
// decides when something should show.
//
// - Input modality: html[data-lwc-input] is "pointer", "keyboard" or "touch",
//   so hover styling never sticks after a finger tap on hybrid screens.
// - Tooltips: one shared tip replaces native title tooltips on icons, flags,
//   counts and truncated text. It waits before the first tip, then follows
//   quickly while the visitor skims, and flips or slides to stay on screen.
//   Badges keep their own richer popover from badges.ts.
// - Focus: the control keeps its outline while an outer halo glides between
//   keyboard stops. Modal dialogs, popovers and fields keep their own treatment.
// - Lists: arrow keys move through rows, tabs, chips and menus that do not
//   already handle them; Home and End jump to the ends. Reaching an end
//   nudges the ring, and Escape pulses it where focus returns.
//
// Nothing here changes wording, colours or what a control does: it only
// moves focus between controls that already exist. Reduced motion keeps
// every behaviour and drops the travel.

interface LwcPointerApi {
    readonly modality: () => "pointer" | "keyboard" | "touch";
    readonly isStationary: (event: PointerEvent) => boolean;
    readonly refreshRing: () => void;
    readonly focusFirstResult: (input: HTMLInputElement) => void;
    readonly refitResult: (active: HTMLElement) => boolean;
    readonly hideTip: () => void;
    readonly hasTextSelection: (scope: Node) => boolean;
    readonly followEnd: (panel: HTMLElement, deferredContent?: Element | null) => void;
}

interface Window {
    LwcPointer: LwcPointerApi;
}

(() => {
    if (window.LwcPointer) return;
    const root = document.documentElement;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    const forcedColors = window.matchMedia("(forced-colors: active)");
    const supportsPopover = typeof HTMLElement.prototype.showPopover === "function";

    // ---------------------------------------------------------------- modality
    type Modality = "pointer" | "keyboard" | "touch";
    // Phones start as touch, so nothing hover-only is ever armed before the first tap.
    let modality: Modality = window.matchMedia("(hover: none)").matches ? "touch" : "pointer";
    let hoverNeedsMovement = false;
    const stationaryMoves = new WeakSet<PointerEvent>();
    let mouseX = 0;
    let mouseY = 0;
    // Switching from typing to touch should not invalidate every table cell.
    // Keep the keyboard tint local to the row that actually owns focus.
    function markKeyboardRow(target: EventTarget | null, active: boolean): void {
        if (target instanceof Element) target.closest("tbody tr")?.toggleAttribute("data-lwc-keyboard-row", active);
    }

    function setModality(next: Modality): void {
        if (modality === next) return;
        modality = next;
        root.dataset.lwcInput = next;
        markKeyboardRow(document.activeElement, next === "keyboard");
        if (next !== "keyboard") hideRing();
    }
    root.dataset.lwcInput = modality;

    const navigationKeys = new Set(["Tab", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Home", "End", "PageUp", "PageDown", "Escape", "Enter", " "]);
    document.addEventListener("keydown", event => {
        if (event.metaKey || event.ctrlKey || event.altKey || event.isComposing) return;
        if (navigationKeys.has(event.key)) {
            setModality("keyboard");
            hoverNeedsMovement = true;
        }
    }, true);
    document.addEventListener("pointerdown", event => {
        setModality(event.pointerType === "touch" ? "touch" : "pointer");
    }, true);
    // A mouse that moves after keyboard use takes hover back, but keeps the ring
    // until the next click so a nudge of the mouse does not lose the visitor's place.
    document.addEventListener("pointermove", event => {
        if (event.pointerType !== "mouse") return;
        const moved = event.clientX !== mouseX || event.clientY !== mouseY || event.movementX !== 0 || event.movementY !== 0;
        // WebKit can send pointermove when the page moves under a stationary mouse.
        if (!moved) stationaryMoves.add(event);
        mouseX = event.clientX;
        mouseY = event.clientY;
        const fromTouch = modality === "touch";
        if (!moved && !fromTouch) return;
        if (fromTouch) setModality("pointer");
        if (hoverNeedsMovement || fromTouch) {
            hoverNeedsMovement = false;
            pointerOver(event);
        }
    }, { passive: true, capture: true });

    // ----------------------------------------------------------------- tooltip
    const tipOwnTitle = "data-lwc-tip-title";
    // Surfaces with their own richer hover card or popover keep it.
    const tipExcluded = ".badge-class, iframe, [data-lwc-no-tip], .lwc-tip";
    // Athlete previews and platform names already appear on hover and focus.
    // RSS and notifications sit outside the platform groups and still need a tip.
    const tipSilenced = "#athleteLeaderboard .athlete-name, .podium-item .athlete-name, .footer-follow-links";
    const truncationProbe = "td, th, a, button, span, p, h1, h2, h3, h4, label, li, div";

    const tip = document.createElement("div");
    tip.className = "lwc-tip";
    tip.id = "lwc-tip";
    tip.setAttribute("role", "tooltip");
    tip.hidden = true;
    if (supportsPopover) tip.setAttribute("popover", "manual");
    const tipText = document.createElement("span");
    tipText.className = "lwc-tip-text";
    tip.append(tipText);

    let tipOwner: HTMLElement | null = null;
    let tipActivationScroll: { x: number; y: number } | null = null;
    let tipShowTimer = 0;
    let tipHideTimer = 0;
    let tipWarmUntil = 0;
    let tipAddedDescribedBy = false;
    let tipAddedLabel: string | null = null;
    let tipFrame = 0;
    let tipSource: "pointer" | "keyboard" = "pointer";
    let tipTouchReading = false;
    let tipPointerHeld = false;
    const coldDelay = 520;
    const warmDelay = 60;
    const warmWindow = 700;
    let inTipGap: ((event: PointerEvent) => boolean) | undefined;

    function mountTip(owner: HTMLElement): void {
        // Moving into the tip stays inside the owning preview or modal.
        const host = owner.closest("[data-lwc-tip-host], dialog:modal, #detailsModal") || document.body;
        if (tip.parentElement !== host) host.append(tip);
        // A previously used tip may have been isolated with the page behind the profile.
        if (tip.inert) tip.inert = false;
    }

    function textFor(element: HTMLElement): string {
        const title = element.getAttribute("title");
        if (title !== null) return title;
        const stored = element.getAttribute(tipOwnTitle);
        if (stored !== null) return stored;
        if (element.dataset.lwcTip) return element.dataset.lwcTip;
        return (element.textContent || "").replace(/\s+/g, " ").trim();
    }

    function isTruncated(element: HTMLElement): boolean {
        if (element.scrollWidth <= element.clientWidth + 1) return false;
        const style = getComputedStyle(element);
        return style.textOverflow === "ellipsis" && style.overflowX !== "visible";
    }

    function tipTargetFrom(start: EventTarget | null): HTMLElement | null {
        if (!(start instanceof Element)) return null;
        if (start.closest(tipExcluded)) return null;
        const titled = start.closest<HTMLElement>(`[title], [${tipOwnTitle}], [data-lwc-tip]`);
        if (titled && !titled.closest(tipExcluded) && !(titled instanceof SVGElement)) return titled;
        // Truncated text: look at the hovered element and a couple of ancestors.
        let probe: Element | null = start;
        for (let depth = 0; probe && depth < 3; depth++, probe = probe.parentElement) {
            if (probe instanceof HTMLElement && probe.matches(truncationProbe) && isTruncated(probe)) return probe;
        }
        return null;
    }

    // Lift the native title off while the shared tip is in charge, so the
    // browser never draws its own box on top. The accessible name survives:
    // icon-only controls get the same words as a label first.
    function adoptTitle(element: HTMLElement): void {
        const title = element.getAttribute("title");
        if (title === null) return;
        const hasName = element.hasAttribute("aria-label") || element.hasAttribute("aria-labelledby")
            || (element.textContent || "").trim().length > 0
            || !!element.querySelector("img[alt]:not([alt=''])");
        if (!hasName && title.trim()) {
            element.setAttribute("aria-label", title);
            tipAddedLabel = title;
        }
        element.setAttribute(tipOwnTitle, title);
        element.removeAttribute("title");
    }

    function releaseTitle(element: HTMLElement): void {
        const stored = element.getAttribute(tipOwnTitle);
        if (stored === null) return;
        element.removeAttribute(tipOwnTitle);
        // Page code may have set a fresh title meanwhile; that one wins.
        if (!element.hasAttribute("title")) element.setAttribute("title", stored);
        if (tipAddedLabel !== null && element.getAttribute("aria-label") === tipAddedLabel) element.removeAttribute("aria-label");
        tipAddedLabel = null;
    }

    function placeTip(owner: HTMLElement): void {
        const rect = owner.getBoundingClientRect();
        const bounds = owner.closest("[data-lwc-tip-host]")?.getBoundingClientRect() ?? rect;
        const margin = 8;
        const gap = 9;
        const viewportWidth = document.documentElement.clientWidth;
        const profile = owner.closest("#detailsModal .modal-content");
        const profileBox = profile?.getBoundingClientRect();
        const profileHeader = profile?.querySelector(".modal-sticky-header.visible")?.getBoundingClientRect();
        const topEdge = Math.max(0, profileBox?.top ?? 0, profileHeader?.bottom ?? window.lwcPageHeaderInset?.(owner) ?? 0) + margin;
        const bottomEdge = Math.min(window.lwcPopupBottom?.(owner) ?? window.innerHeight, profileBox?.bottom ?? Infinity) - margin;
        if (profile && tipSource === "keyboard" && (rect.bottom <= topEdge || rect.top >= bottomEdge)) {
            hideTip(true);
            return;
        }
        tip.style.maxWidth = `min(20rem, ${viewportWidth - margin * 2}px)`;
        tip.style.maxHeight = `${Math.max(0, bottomEdge - topEdge)}px`;
        const width = tip.offsetWidth;
        const height = tip.offsetHeight;
        const centre = rect.left + rect.width / 2;
        const left = Math.min(Math.max(margin, centre - width / 2), viewportWidth - width - margin);
        // Keep a podium score, the athlete’s name and their contact links reachable together.
        const name = owner.matches(".podium-score") ? owner.parentElement?.querySelector(".name-row") : null;
        const above = (name?.getBoundingClientRect().top ?? bounds.top) - gap - height;
        // Keep the year buttons above the calendar free for the next click.
        const railGrid = owner.closest(".event-pulse-rail .event-pulse-grid");
        const fitsAbove = above >= Math.max(topEdge, railGrid?.getBoundingClientRect().top ?? 0);
        const fitsBelow = bounds.bottom + gap + height <= bottomEdge;
        // Prize amounts sit directly below the profile and contact links.
        const placeBelow = fitsBelow && (!fitsAbove || owner.matches(".podium-item-lower"));
        const top = Math.max(topEdge, Math.min(placeBelow ? bounds.bottom + gap : above, bottomEdge - height));
        // Remember the path into the tip without measuring during a pointer sweep.
        const gapTop = placeBelow ? bounds.bottom : top + height;
        const gapBottom = placeBelow ? top : bounds.top;
        const gapLeft = Math.min(rect.left, left);
        const gapRight = Math.max(rect.right, left + width);
        inTipGap = ({ clientX: x, clientY: y }) => x >= gapLeft - 1 && x <= gapRight + 1
            && y >= gapTop - 1 && y <= gapBottom + 1;
        tip.dataset.side = placeBelow ? "bottom" : "top";
        tip.style.left = `${Math.round(left)}px`;
        tip.style.top = `${Math.round(top)}px`;
        const arrow = Math.min(Math.max(12, centre - left), width - 12);
        tip.style.setProperty("--lwc-tip-arrow", `${Math.round(arrow)}px`);
        const scrollable = tip.scrollHeight > tip.clientHeight;
        tip.toggleAttribute("data-scrollable", scrollable);
        if (scrollable) tip.tabIndex = 0;
        else tip.removeAttribute("tabindex");
    }

    function showTip(owner: HTMLElement): void {
        const text = textFor(owner);
        if (tipOwner !== owner) return;
        if (!text || !owner.isConnected || !visible(owner)) { hideTip(true); return; }
        mountTip(owner);
        window.clearTimeout(tipHideTimer);
        if (tipOwner && tipOwner !== owner) detachTipOwner();
        tipOwner = owner;
        tipText.textContent = text;
        tipText.style.whiteSpace = owner.dataset.lwcTip?.includes("\n") ? "pre-line" : "";
        const wasOpen = !tip.hidden;
        tip.hidden = false;
        if (supportsPopover && !tip.matches(":popover-open")) {
            try { tip.showPopover(); } catch { /* not connected yet */ }
        }
        placeTip(owner);
        if (tip.hidden) return;
        const described = owner.getAttribute("aria-describedby") || "";
        if (!described.split(/\s+/).includes(tip.id)) {
            owner.setAttribute("aria-describedby", `${described} ${tip.id}`.trim());
            tipAddedDescribedBy = true;
        }
        // While skimming from one tip to the next, the tip slides instead of fading.
        tip.classList.toggle("is-gliding", wasOpen);
        cancelAnimationFrame(tipFrame);
        tipFrame = requestAnimationFrame(() => {
            tipFrame = 0;
            if (tipOwner === owner) tip.classList.add("is-open");
        });
    }

    function detachTipOwner(): void {
        tipTouchReading = false;
        tipPointerHeld = false;
        if (!tipOwner) return;
        if (tipAddedDescribedBy) {
            const rest = (tipOwner.getAttribute("aria-describedby") || "").split(/\s+/).filter(id => id && id !== tip.id);
            if (rest.length) tipOwner.setAttribute("aria-describedby", rest.join(" "));
            else tipOwner.removeAttribute("aria-describedby");
        }
        tipAddedDescribedBy = false;
        releaseTitle(tipOwner);
        tipOwner = null;
        tipActivationScroll = null;
    }

    function hideTip(immediate = false): void {
        // Removing a top-layer tip can expose its stationary pointer owner.
        // That boundary event must not undo a dismissal or keyboard ownership.
        hoverNeedsMovement = true;
        window.clearTimeout(tipShowTimer);
        window.clearTimeout(tipHideTimer);
        cancelAnimationFrame(tipFrame);
        tipFrame = 0;
        if (!tip.hidden) tipWarmUntil = performance.now() + warmWindow;
        detachTipOwner();
        tip.classList.remove("is-open", "is-gliding");
        const finish = () => {
            if (tip.classList.contains("is-open")) return;
            tip.hidden = true;
            if (supportsPopover && tip.matches(":popover-open")) tip.hidePopover();
        };
        if (immediate || reduced.matches) finish();
        else tipHideTimer = window.setTimeout(finish, 120);
    }

    function scheduleTip(owner: HTMLElement, delay: number, source: "pointer" | "keyboard" = "pointer"): void {
        window.clearTimeout(tipShowTimer);
        window.clearTimeout(tipHideTimer);
        cancelAnimationFrame(tipFrame);
        if (tipOwner !== owner) detachTipOwner();
        // Own the pending delay as well as the visible tip. Every exit can now
        // cancel it and restore the title, including before the first paint.
        tipOwner = owner;
        tipSource = source;
        // Keyboard focus does not arm the browser's mouse tooltip. Preserve
        // its native name until a pointer actually takes ownership.
        if (source === "pointer") adoptTitle(owner);
        if (owner.closest(tipSilenced)) {
            // Keep the native box away without drawing a second card.
            tip.classList.remove("is-open", "is-gliding");
            tip.hidden = true;
            if (supportsPopover && tip.matches(":popover-open")) tip.hidePopover();
            return;
        }
        const wait = performance.now() < tipWarmUntil || !tip.hidden ? warmDelay : delay;
        tipShowTimer = window.setTimeout(() => {
            if (tipOwner !== owner) return;
            // Truncation requires layout. Probe only after hover intent, never
            // synchronously for every pointerover on a large leaderboard.
            const target = tipTargetFrom(owner);
            if (!target) { hideTip(true); return; }
            if (target !== owner) {
                detachTipOwner();
                tipOwner = target;
                if (source === "pointer") adoptTitle(target);
            }
            showTip(target);
        }, wait);
    }

    function tipHasSelection(): boolean {
        if (!tip.classList.contains("is-open")) return false;
        const selection = window.getSelection();
        return Boolean(selection && !selection.isCollapsed
            && (tip.contains(selection.anchorNode) || tip.contains(selection.focusNode)));
    }

    function leaveTip(onLeave = hideTip): void {
        if (tipPointerHeld || (tipTouchReading && modality === "touch")) return;
        if (tipHasSelection()) return;
        window.clearTimeout(tipShowTimer);
        if (tip.hidden) { hideTip(true); return; }
        window.clearTimeout(tipHideTimer);
        // A short bridge lets the pointer enter the tooltip itself, including
        // long content with a native scrollbar.
        tipHideTimer = window.setTimeout(onLeave, 160);
    }

    function pointerOver(event: PointerEvent): void {
        // Hiding a touch-owned tip can expose the stationary mouse's old target.
        // That boundary event is not new mouse intent; actual movement re-arms it.
        if (event.pointerType === "touch" || event.buttons || (event.pointerType === "mouse" && modality === "touch")) return;
        if (hoverNeedsMovement || tipHasSelection()) return;
        if (event.target instanceof Node && tip.contains(event.target)) {
            window.clearTimeout(tipHideTimer);
            return;
        }
        const start = event.target instanceof Element ? event.target : null;
        if (start?.closest(tipExcluded)) { hideTip(true); return; }
        const titled = start?.closest(`[title], [${tipOwnTitle}], [data-lwc-tip]`);
        const target = titled instanceof HTMLElement ? titled : start instanceof HTMLElement ? start : start?.parentElement;
        if (!target) {
            if (tipOwner && !(event.target instanceof Node && tipOwner.contains(event.target))) hideTip();
            return;
        }
        if (target === tipOwner) {
            window.clearTimeout(tipHideTimer);
            tipSource = "pointer";
            adoptTitle(target);
            return;
        }
        // A neighbouring button can sit under the gap. Keep the current
        // description attached until the pointer settles or enters the tip.
        if (tipOwner && !tip.hidden && inTipGap?.(event)) {
            leaveTip(() => target.isConnected ? scheduleTip(target, coldDelay) : hideTip());
        } else scheduleTip(target, coldDelay);
    }
    document.addEventListener("pointerover", pointerOver, { passive: true });

    // An explicit explanation button also works on tap or keyboard activation.
    document.addEventListener("click", event => {
        if (event.defaultPrevented) return;
        const button = event.target instanceof Element ? event.target.closest<HTMLButtonElement>("button[data-lwc-tip]") : null;
        if (button) {
            scheduleTip(button, 0, modality === "keyboard" ? "keyboard" : "pointer");
            tipActivationScroll = { x: window.scrollX, y: window.scrollY };
        }
    });

    document.addEventListener("pointerout", event => {
        // Dismissing a tapped tip can retarget a parked mouse before the next tip opens.
        if (!tipOwner || (event.pointerType === "mouse" && modality === "touch")) return;
        const next = event.relatedTarget;
        if (next instanceof Node && (tipOwner.contains(next) || tip.contains(next))) return;
        if (tipSource === "keyboard" && document.activeElement === tipOwner) return;
        leaveTip();
    }, { passive: true });

    document.addEventListener("pointerdown", event => {
        if (event.target instanceof Node && tip.contains(event.target)) {
            tipPointerHeld = true;
            tipTouchReading = event.pointerType === "touch";
            window.clearTimeout(tipHideTimer);
        } else hideTip(true);
    }, true);
    document.addEventListener("pointerup", event => {
        if (!tipPointerHeld) return;
        tipPointerHeld = false;
        if (!(event.target instanceof Node && tip.contains(event.target))) leaveTip();
    }, true);
    // Native scrolling captures, then cancels, the finger's pointer stream.
    // The explanation owns that gesture; outside interruptions still release it.
    for (const type of ["pointercancel", "gotpointercapture"]) document.addEventListener(type, event => {
        if (type === "pointercancel") tipPointerHeld = false;
        if (!(event.target instanceof Node && tip.contains(event.target))) hideTip(true);
    }, true);
    window.addEventListener("scroll", event => {
        if (!tipOwner || (event.target instanceof Node && tip.contains(event.target))) return;
        // A scroll that brought the button into view can be reported after activation.
        if (event.target === document && tipActivationScroll
            && tipActivationScroll.x === window.scrollX && tipActivationScroll.y === window.scrollY) return;
        // A late profile layout adjustment can scroll the focused result by
        // a few pixels. Keep its pending keyboard tip, or refit the open one.
        if (tipSource === "keyboard" && document.activeElement === tipOwner
            && event.target === tipOwner.closest("#detailsModal .modal-content")) {
            if (!tip.hidden) placeTip(tipOwner);
            return;
        }
        hideTip(true);
    }, { passive: true, capture: true });
    window.addEventListener("blur", () => hideTip(true));
    const refitOpenTip = (): void => { if (tipOwner && !tip.hidden) placeTip(tipOwner); };
    window.addEventListener("lwc:sticky-header-change", refitOpenTip);
    window.addEventListener("lwc:flow-dock-change", refitOpenTip);
    window.visualViewport?.addEventListener("resize", refitOpenTip);
    window.addEventListener("resize", () => hideTip(true), { passive: true });

    // ------------------------------------------------------------- focus ring
    const ring = document.createElement("div");
    ring.className = "lwc-focus-ring";
    ring.setAttribute("aria-hidden", "true");
    ring.hidden = true;
    // Scrolling previews clip the link's own outline. A separate page-level
    // halo would keep following that link over unrelated rows and headers.
    const ringExcludedHosts = "dialog:modal, [role='dialog'], [popover]:popover-open, .lwc-tip, .lb-peek, .event-athlete-preview";
    let ringTarget: HTMLElement | null = null;
    let ringFrame = 0;
    let ringIdleFrames = 0;
    let lastRect = "";

    function ringAllowed(element: HTMLElement): boolean {
        if (forcedColors.matches) return false;
        if (element === document.body || element === document.documentElement) return false;
        if (element.closest(ringExcludedHosts)) return false;
        // Text fields keep their own focus treatment from form-controls.css.
        if (element.matches("input, textarea, select") || element.isContentEditable) return false;
        return element.matches(":focus-visible");
    }

    function hideRing(): void {
        ringTarget = null;
        root.removeAttribute("data-lwc-ring");
        ring.classList.remove("is-on");
        for (const animation of ring.getAnimations?.() ?? []) animation.cancel();
        cancelAnimationFrame(ringFrame);
        ringFrame = 0;
    }

    function measureRing(): boolean {
        if (!ringTarget || !ringTarget.isConnected) { hideRing(); return false; }
        const rect = ringTarget.getBoundingClientRect();
        if (rect.width === 0 && rect.height === 0) { hideRing(); return false; }
        // Adjacent grid tracks can differ by a fraction of a physical pixel.
        // Give their rings the same size so gliding only changes position.
        const scale = window.devicePixelRatio || 1;
        const width = Math.round(rect.width * scale) / scale;
        const height = Math.round(rect.height * scale) / scale;
        const key = `${rect.left}|${rect.top}|${width}|${height}`;
        if (key === lastRect) return false;
        lastRect = key;
        // A row draws its focus edge inside itself; the halo hugs it outside.
        const offset = ringTarget.matches("tr[data-athlete-name], tr.leaderboard-waiting-row") ? 0 : 3;
        ring.style.setProperty("--lwc-ring-x", `${rect.left - offset}px`);
        ring.style.setProperty("--lwc-ring-y", `${rect.top - offset}px`);
        ring.style.setProperty("--lwc-ring-w", `${width + offset * 2}px`);
        ring.style.setProperty("--lwc-ring-h", `${height + offset * 2}px`);
        return true;
    }

    function trackRing(): void {
        cancelAnimationFrame(ringFrame);
        ringIdleFrames = 0;
        const step = () => {
            if (!ringTarget) return;
            ringIdleFrames = measureRing() ? 0 : ringIdleFrames + 1;
            // Keep following through hover lifts and layout settling, then rest.
            if (ringIdleFrames < 24) ringFrame = requestAnimationFrame(step);
            else ringFrame = 0;
        };
        ringFrame = requestAnimationFrame(step);
    }

    function radiusFor(element: HTMLElement): string {
        if (element.matches("tr")) return "6px";
        const style = getComputedStyle(element);
        const radius = parseFloat(style.borderTopLeftRadius) || 0;
        // A circle stays a circle; everything else gets a soft corner plus the gap.
        const rect = element.getBoundingClientRect();
        if (style.borderTopLeftRadius.endsWith("%") || radius >= Math.min(rect.width, rect.height) / 2 - 1) return "999px";
        return `${Math.max(4, radius + 3)}px`;
    }

    function moveRing(element: HTMLElement): void {
        if (!ring.isConnected) document.body.append(ring);
        const glide = ringTarget !== null && ring.classList.contains("is-on") && !reduced.matches;
        ring.classList.toggle("is-gliding", glide);
        // Follow the box the link covers, including a whole Hall of fame placing.
        const row = element.matches("a.athlete-name") && !root.classList.contains("lb-rows-unlinked")
            ? element.closest<HTMLElement>(".leaderboard table tbody tr:is([data-athlete-name], .leaderboard-waiting-row)") : null;
        ringTarget = row ?? element.closest<HTMLElement>(".archive-table td[data-place]") ?? element;
        lastRect = "";
        ring.style.setProperty("--lwc-ring-radius", radiusFor(ringTarget));
        ring.hidden = false;
        if (!glide) {
            // Appear in place: no travel from wherever the ring last rested.
            ring.classList.remove("is-on");
            measureRing();
        } else {
            measureRing();
        }
        ring.classList.add("is-on");
        root.dataset.lwcRing = "on";
        trackRing();
    }

    function refreshRing(): void {
        const active = document.activeElement;
        if (modality === "keyboard" && active instanceof HTMLElement && ringAllowed(active)) moveRing(active);
        else hideRing();
    }

    document.addEventListener("focusin", event => {
        const target = event.target;
        markKeyboardRow(target, modality === "keyboard");
        if (!(target instanceof HTMLElement) || tip.contains(target)) return;
        if (modality !== "keyboard") { hideRing(); return; }
        // Escape returns focus from a scrollable tip without reopening it.
        const returningFromTip = event.relatedTarget === tip && target === tipOwner;
        // :focus-visible is resolved after focusin in some engines; check next frame.
        requestAnimationFrame(() => {
            if (document.activeElement !== target || modality !== "keyboard") return;
            if (ringAllowed(target)) moveRing(target);
            else hideRing();
            if (!returningFromTip && target.matches(":focus-visible") && !target.closest(tipExcluded)) scheduleTip(target, 650, "keyboard");
        });
    });
    document.addEventListener("focusout", event => {
        markKeyboardRow(event.target, false);
        const next = event.relatedTarget;
        if (tipOwner && (event.target === tipOwner || event.target === tip) && !(next instanceof Node && (tip.contains(next) || tipOwner.contains(next)))) hideTip(true);
        if (!(next instanceof HTMLElement)) requestAnimationFrame(() => {
            if (!(document.activeElement instanceof HTMLElement) || document.activeElement === document.body) hideRing();
        });
    });
    const wake = (event: Event) => {
        if (!ringTarget || event.target === ring) return;
        if ((event.type === "transitionrun" || event.type === "animationstart")
            && !(event.target instanceof Element && event.target.contains(ringTarget))) return;
        ring.classList.remove("is-gliding"); lastRect = ""; trackRing();
    };
    window.addEventListener("scroll", wake, { passive: true, capture: true });
    window.addEventListener("resize", wake, { passive: true });
    document.addEventListener("transitionrun", wake, true);
    document.addEventListener("animationstart", wake, true);
    // A dialog opening or closing changes which host draws the focus.
    document.addEventListener("toggle", event => {
        if (event.target !== tip) hideTip(true);
        requestAnimationFrame(refreshRing);
    }, true);
    document.addEventListener("close", () => requestAnimationFrame(refreshRing), true);

    function pulseRing(kind: "return" | "bump", direction = 0): void {
        if (!ringTarget || reduced.matches || typeof ring.animate !== "function") return;
        for (const animation of ring.getAnimations?.() ?? []) animation.cancel();
        if (kind === "return") {
            ring.animate([
                { boxShadow: "0 0 0 0 var(--lwc-ring-halo)", scale: "1.06" },
                { boxShadow: "0 0 0 7px transparent", scale: "1" },
            ], { duration: 320, easing: "cubic-bezier(0, 0, 0, 1)" });
        } else {
            const distance = 4 * direction;
            ring.animate([
                { translate: "0 0" },
                { translate: `0 ${distance}px` },
                { translate: "0 0" },
            ], { duration: 220, easing: "cubic-bezier(0.2, 0, 0, 1)" });
        }
    }

    // ------------------------------------------------------------ arrow lists
    const focusable = "a[href], button:not(:disabled), [role='tab'], [role='menuitem'], [role='option'], summary, [tabindex]:not([tabindex='-1']), input[type='checkbox'], input[type='radio']";
    const editable = "input, textarea, select, [contenteditable], [role='slider'], [role='spinbutton'], [role='combobox'], [role='grid'], [role='listbox'], [role='radiogroup'], canvas, video, audio";
    const rowLists = [
        "#athleteLeaderboard > table > tbody",
        ".leaderboard table tbody",
        ".events-board table tbody",
        ".flag-leaderboard tbody",
        "[data-lwc-arrows='rows']",
    ].join(", ");
    const lineLists = [
        "[role='tablist']",
        "[role='toolbar']",
        "[role='menu']",
        "[role='menubar']",
        ".site-menu nav",
        ".footer-links",
        ".podium",
        ".archive-table tbody",
        ".lmx-tabs",
        "[data-lwc-arrows='line']",
    ].join(", ");

    // Browser caret navigation uses a collapsed selection in ordinary text.
    // Let it keep the arrow/Home/End keys even inside our navigable lists.
    function hasTextSelection(scope: Node): boolean {
        const selection = window.getSelection();
        if (!selection?.rangeCount) return false;
        if (!selection.isCollapsed) {
            return !!selection.toString().trim()
                && (scope.contains(selection.anchorNode) || scope.contains(selection.focusNode));
        }
        const anchor = selection.anchorNode;
        const element = anchor?.parentElement;
        return !!anchor && anchor.nodeType === Node.TEXT_NODE && !!anchor.textContent?.trim()
            && scope.contains(anchor) && !!element && getComputedStyle(element).userSelect !== "none";
    }

    function visible(element: Element): boolean {
        if (!(element instanceof HTMLElement)) return false;
        if (element.hidden || element.closest("[hidden], [inert], [aria-hidden='true']")) return false;
        return element.getClientRects().length > 0 && getComputedStyle(element).visibility === "visible";
    }

    function focusablesIn(container: Element): HTMLElement[] {
        return Array.from(container.querySelectorAll<HTMLElement>(focusable)).filter(element => visible(element) && !element.matches(":disabled") && !element.closest("[aria-disabled='true']"));
    }

    const arrivals = new Map<HTMLElement, number>();
    const resultLink = "#athleteLeaderboard :is(a.athlete-name, a.archive-profile, .flag-team > summary)";

    function settleFocus(next: HTMLElement, direction: number, refit = false): void {
        if (!refit) next.focus({ preventScroll: true });
        if (document.activeElement !== next) return;
        const row = next.closest<HTMLElement>("tr");
        const rect = next.getBoundingClientRect();
        // The phone's scroll padding includes the search toolbar itself.
        const search = next.id === "athleteSearch";
        const header = search
            ? parseFloat(root.style.getPropertyValue("--site-sticky-height")) || 52
            : parseFloat(getComputedStyle(root).scrollPaddingTop) || 64;
        // Result links reserve extra space for the pinned tools and table headings.
        const margin = parseFloat(getComputedStyle(next).scrollMarginTop) || 0;
        // Leave room on the edge where a remembered athlete will be held.
        const top = header + Math.max(4, margin) + (window.LwcOwnRow?.clearance(next) ?? 0);
        const bottom = window.innerHeight - 12 - (window.LwcOwnRow?.clearance(next, "bottom") ?? 0);
        const behavior = refit ? "instant" : reduced.matches ? "auto" : "smooth";
        if (search || next.matches(resultLink)) {
            // A name can be fully visible while its rank or score is cut off.
            // Move only the missing distance, prioritizing focus in a tall row.
            const result = row?.getBoundingClientRect() ?? rect;
            const box = result.height <= bottom - top ? result : rect;
            const distance = box.top < top ? box.top - top : Math.max(0, box.bottom - bottom);
            // Replace an in-flight scroll even when the new target is already
            // visible. Firefox ignores a relative scroll of zero on reversal.
            window.scrollTo({ top: window.scrollY + distance, behavior });
        } else if (rect.top < top || rect.bottom > bottom) {
            next.scrollIntoView({ block: direction < 0 ? "start" : "nearest", inline: "nearest", behavior });
        } else {
            const scroller = next.closest<HTMLElement>("[data-lwc-scroller], .view-switcher-chips, .leaderboard-selection-chips, .table-wrapper, .archive-table-wrapper");
            if (scroller) next.scrollIntoView({ block: "nearest", inline: "nearest", behavior });
        }
        if (!refit && row && !reduced.matches && !row.closest(".archive-table")) {
            window.clearTimeout(arrivals.get(row));
            row.classList.add("lwc-key-arrive");
            arrivals.set(row, window.setTimeout(() => {
                row.classList.remove("lwc-key-arrive");
                arrivals.delete(row);
            }, 420));
        }
    }

    // A search can span the ranked rows and the archive, or return teams.
    // Skip track labels and hidden rows. Only measure the next match.
    function stepSearch(input: HTMLInputElement, current: HTMLElement, up: boolean): void {
        const board = document.getElementById("athleteLeaderboard");
        if (!board) return;
        const teams = board.classList.contains("leaderboard--flags");
        const step = up ? "previousElementSibling" : "nextElementSibling";
        const edge = up ? "lastElementChild" : "firstElementChild";
        const row = current.closest("tr, .flag-team");
        let group: Element | null = row?.parentElement ?? board.querySelector(teams ? "#flagLeaderboard" : ":scope > table > tbody");
        while (group) {
            if (!group.hasAttribute("data-search-paused")) {
                const start = row?.parentElement === group ? row[step] : group[edge];
                for (let target = start; target; target = target[step]) {
                    if (target.matches("[hidden], [aria-hidden=true]")) continue;
                    const next = target.querySelector<HTMLElement>(teams ? ":scope > summary" : "a.athlete-name, a.archive-profile");
                    if (!next || !visible(next)) continue;
                    settleFocus(next, up ? -1 : 1);
                    return;
                }
            }
            group = group[step];
            if (teams || !group?.matches("tbody, tfoot.leaderboard-archives")) break;
        }
        if (up && visible(input)) settleFocus(input, -1);
        else if (current !== input) pulseRing("bump", 1);
    }

    function moveInSearch(current: HTMLElement, event: KeyboardEvent): boolean {
        const { key } = event;
        const up = key === "ArrowUp";
        const input = document.getElementById("athleteSearch");
        if (!(input instanceof HTMLInputElement) || !input.value.trim()) return false;
        if (current === input) {
            const query = input.value;
            // Enter submits the whole query. Leave arrow keys to the editor
            // until the caret is at the end.
            const canLeave = () => key === "Enter" || (input.selectionStart === query.length && input.selectionEnd === query.length);
            if (up || !canLeave()) return false;
            // Filtering runs on the next frame. Do not follow a stale result
            // if the reader has kept typing or left.
            requestAnimationFrame(() => {
                if (document.activeElement !== input || input.value !== query || !canLeave()) return;
                if (document.querySelector("#athleteLeaderboard > table > tbody:is([data-server-rendered], [aria-busy=true])")) return;
                stepSearch(input, input, false);
            });
        } else {
            if (!current.matches(resultLink)) return false;
            // Holding Enter must not open the newly focused profile or expand a team.
            if (key === "Enter") return event.repeat;
            if (!window.getSelection()?.isCollapsed || hasTextSelection(current)) return false;
            stepSearch(input, current, up);
        }
        return true;
    }

    function moveInRows(body: Element, current: HTMLElement, key: string): boolean {
        if (!["ArrowDown", "ArrowUp", "Home", "End"].includes(key)) return false;
        const row = current.closest("tr");
        if (!row || row.parentElement !== body || !visible(row)) return false;
        const actions = focusablesIn(row);
        if (!actions.length) return false;
        const column = Math.max(0, actions.indexOf(current));

        // Walk only as far as the next usable row. Checking every control
        // on the full leaderboard would force layout on each keystroke.
        const step = key === "ArrowUp" || key === "End" ? "previousElementSibling" : "nextElementSibling";
        const start = key === "Home" ? body.firstElementChild : key === "End" ? body.lastElementChild : row[step];
        for (let target = start; target; target = target[step]) {
            if (!(target instanceof HTMLTableRowElement) || !visible(target)) continue;
            const candidates = focusablesIn(target);
            const next = candidates[Math.min(column, candidates.length - 1)];
            if (!next) continue;
            settleFocus(next, key === "ArrowUp" || key === "Home" ? -1 : 1);
            return true;
        }
        pulseRing("bump", key === "ArrowUp" ? -1 : 1);
        return true;
    }

    function moveInLine(list: Element, current: HTMLElement, key: string): boolean {
        const items = focusablesIn(list).filter(item => item.closest(lineLists) === list);
        const index = items.indexOf(current);
        if (index < 0) return false;
        // The Hall of fame keeps its table markup when its placings stack.
        const vertical = list.matches("[role='menu'], .site-menu nav, [aria-orientation='vertical']")
            || (list.matches(".archive-table tbody") && getComputedStyle(list).display === "block");
        const forward = vertical ? "ArrowDown" : "ArrowRight";
        const backward = vertical ? "ArrowUp" : "ArrowLeft";
        let target = index;
        if (key === forward) target = index + 1;
        else if (key === backward) target = index - 1;
        else if (key === "Home") target = 0;
        else if (key === "End") target = items.length - 1;
        else return false;
        if (target < 0 || target >= items.length) { pulseRing("bump", target < 0 ? -1 : 1); return true; }
        const next = items[target];
        if (!next) return false;
        settleFocus(next, target < index ? -1 : 1);
        // Tabs follow focus the same way a click would choose them.
        if (next.getAttribute("role") === "tab" && next.getAttribute("aria-selected") !== "true") next.click();
        return true;
    }

    // Native End can finish animating to the old limit after the keyboard,
    // dock or sticky header has shortened the popup. Follow just this reading
    // until the user moves on, including refits driven entirely by CSS.
    function followEnd(panel: HTMLElement, deferredContent?: Element | null): void {
        let limit = panel.scrollHeight - panel.clientHeight;
        const listeners = new AbortController();
        const stop = () => { observer.disconnect(); listeners.abort(); };
        const follow = (viewportResized: boolean) => {
            if (!panel.contains(document.activeElement)) { stop(); return; }
            // Leave the initial smooth scroll alone until the range changes.
            const next = panel.scrollHeight - panel.clientHeight;
            if (next !== limit || (viewportResized && panel.scrollTop < next - 1)) {
                limit = next;
                panel.scrollTop = next;
            }
        };
        const observer = new ResizeObserver(() => follow(false));
        // A brief expansion can clamp scrollTop without changing the final box.
        // A keyboard can also refit the popup without resizing the window.
        const refit = () => follow(true);
        window.addEventListener("resize", refit, { signal: listeners.signal });
        window.visualViewport?.addEventListener("resize", refit, { signal: listeners.signal });
        observer.observe(panel);
        if (deferredContent) observer.observe(deferredContent);
        // A profile can hand focus from Close to its pinned counterpart mid-scroll.
        panel.addEventListener("focusout", event => {
            if (!(event.relatedTarget instanceof Node && panel.contains(event.relatedTarget))) stop();
        }, { capture: true, signal: listeners.signal });
        for (const type of ["keydown", "wheel", "pointerdown", "touchstart"]) {
            panel.addEventListener(type, stop, { capture: true, passive: true, signal: listeners.signal });
        }
    }

    const actionLists = ".am-items, .sidebar-panel[aria-modal=true] .sidebar-filter-list";
    const actionMenus = ".lwc-share, .site-menu-body";

    // Focus can move while the viewport is briefly taller. Only the active
    // list needs a correction if it returns to its old size before paint.
    window.addEventListener("resize", () => {
        // The leaderboard fits its own filter tiles in both drawer and desktop layouts.
        const panel = document.activeElement?.closest<HTMLElement>(`.am-items, ${actionMenus}`);
        if (panel) window.lwcKeepPanelFocusVisible?.(panel);
    });

    function jumpInPopup(current: HTMLElement, end: boolean, ctrl: boolean): boolean {
        const actions = current.closest<HTMLElement>(actionLists)
            || (ctrl && current.closest<HTMLElement>(`${actionMenus}, .athlete-share-menu`));
        const panel = actions || current.closest<HTMLElement>(".lwc-tip, .badge-tip-content, .search-reason-popover, .event-athlete-preview, .lb-peek, #custom-alert-message, #lmxQuoteDialogMain");
        // Tapping a badge can leave a collapsed caret in its title. Keep
        // unmodified caret navigation, but allow Ctrl+End in the reading.
        if (!panel || (!ctrl && hasTextSelection(panel)) || panel.scrollHeight <= panel.clientHeight) return false;
        if (actions) {
            // Stop at the first usable action from this end. The filter drawer
            // may have hundreds of checkboxes, including hidden leagues.
            const choices = Array.from(actions.querySelectorAll<HTMLElement>(focusable));
            if (end) choices.reverse();
            choices.find(item => !item.matches(":disabled") && !item.closest("[aria-disabled=true]") && visible(item))
                ?.focus({ preventScroll: true });
        }
        panel.scrollTop = end ? panel.scrollHeight : 0;
        if (end) followEnd(panel);
        return true;
    }

    // Bubble phase on window: page handlers that already own these keys run
    // first and mark the event, and this layer then stays out of the way.
    window.addEventListener("keydown", event => {
        if (event.defaultPrevented || event.isComposing || event.keyCode === 229 || event.metaKey || event.altKey || event.shiftKey) return;
        const edge = event.key === "Home" || event.key === "End";
        if (event.ctrlKey && !edge) return;
        const current = event.target;
        if (!(current instanceof HTMLElement)) return;
        const filterJump = edge && current.matches(".sidebar-panel[aria-modal=true] input[type=checkbox]");
        if ((event.key === "ArrowDown" || event.key === "ArrowUp" || event.key === "Enter") && moveInSearch(current, event)) {
            event.preventDefault();
            return;
        }
        if (!filterJump && current.closest(editable)) return;
        if (!window.getSelection()?.isCollapsed) return;
        if (edge && jumpInPopup(current, event.key === "End", event.ctrlKey)) {
            event.preventDefault();
            return;
        }
        if (event.ctrlKey) return;

        if (event.key === "Escape") {
            hideTip(true);
            const before = document.activeElement;
            const disclosure = current.closest<HTMLDetailsElement>("details[open]");
            if (disclosure && !disclosure.closest("dialog, [popover]")) {
                const summary = disclosure.querySelector<HTMLElement>(":scope > summary");
                disclosure.open = false;
                summary?.focus();
                event.preventDefault();
            }
            requestAnimationFrame(() => requestAnimationFrame(() => {
                if (document.activeElement !== before || disclosure) { refreshRing(); pulseRing("return"); }
            }));
            return;
        }

        if (!["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) return;
        const line = current.closest(lineLists);
        const body = current.closest(rowLists);
        // The innermost list wins, so a tab strip inside a row still moves sideways.
        const lineInside = line && (!body || body.contains(line));
        if (hasTextSelection((lineInside ? line : body) || current)) return;
        const handled = lineInside
            ? moveInLine(line, current, event.key)
            : body ? moveInRows(body, current, event.key) : false;
        if (handled) event.preventDefault();
    });

    // Escape that a page handler already consumed still deserves the return pulse.
    document.addEventListener("keydown", event => {
        if (event.key !== "Escape" || event.metaKey || event.ctrlKey || event.altKey || event.isComposing) return;
        const owner = tipOwner;
        const tipFocused = tip.contains(document.activeElement);
        if (tipFocused && owner?.isConnected) { owner.focus({ preventScroll: true }); event.preventDefault(); }
        hideTip(true);
        const before = document.activeElement;
        requestAnimationFrame(() => requestAnimationFrame(() => {
            if (event.defaultPrevented && document.activeElement !== before) { refreshRing(); pulseRing("return"); }
        }));
    }, true);

    // Only an overflowing tip adds a keyboard stop. Return to the owner's
    // normal tab sequence when leaving it; ordinary short tips never steal Tab.
    document.addEventListener("keydown", event => {
        if (event.key !== "Tab" || event.defaultPrevented || event.metaKey || event.ctrlKey || event.altKey || event.isComposing
            || !tipOwner || tip.hidden || !tip.hasAttribute("data-scrollable")) return;
        if (document.activeElement === tipOwner && !event.shiftKey) {
            event.preventDefault(); tip.focus({ preventScroll: true });
        } else if (document.activeElement === tip) {
            const owner = tipOwner;
            const scope = owner.closest("dialog:modal, [role='dialog']") || document.body;
            const items = Array.from(scope.querySelectorAll<HTMLElement>("a[href], button, input, textarea, select, summary, [contenteditable], [tabindex]"))
                .filter(item => item.tabIndex >= 0 && visible(item) && !item.matches(":disabled") && !tip.contains(item))
                .sort((a, b) => (a.tabIndex || Infinity) - (b.tabIndex || Infinity));
            const next = event.shiftKey ? owner : items[items.indexOf(owner) + 1];
            if (next) { event.preventDefault(); hideTip(true); next.focus(); }
        }
    });

    function clearArrivals(): void {
        for (const [row, timer] of arrivals) { window.clearTimeout(timer); row.classList.remove("lwc-key-arrive"); }
        arrivals.clear();
    }

    function clearTransientState(): void { hideTip(true); hideRing(); clearArrivals(); }
    new MutationObserver(() => {
        if (tipOwner && !tipOwner.isConnected) hideTip(true);
        if (ringTarget && !ringTarget.isConnected) hideRing();
    }).observe(root, { childList: true, subtree: true });
    window.addEventListener("pagehide", clearTransientState);
    document.addEventListener("visibilitychange", () => { if (document.hidden) clearTransientState(); });
    window.addEventListener("blur", hideRing);
    window.matchMedia(reduced.media).addEventListener?.("change", () => {
        ring.classList.remove("is-gliding");
        tip.classList.remove("is-gliding");
        for (const animation of [...(ring.getAnimations?.() ?? []), ...(tip.getAnimations?.() ?? [])]) animation.cancel();
        clearArrivals();
        refreshRing();
    });
    forcedColors.addEventListener?.("change", refreshRing);

    window.LwcPointer = {
        modality: () => modality,
        isStationary: event => stationaryMoves.has(event),
        refreshRing,
        focusFirstResult: input => stepSearch(input, input, false),
        refitResult: active => {
            if (!active.matches(resultLink)) return false;
            settleFocus(active, 0, true);
            return true;
        },
        hideTip: () => hideTip(true),
        hasTextSelection,
        followEnd,
    };
})();
