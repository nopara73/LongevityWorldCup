// An athlete's email contact, reachable without a mail app.
//
// Pressing an email contact still hands the address to the mail app, exactly as
// before. The same press also opens a small card beside the icon with the address
// itself, selectable, and a copy control, so a visitor whose browser has no mail
// app is never left with a press that does nothing. Nothing here tries to detect
// whether a mail app answered. The card is the same on the board, the podium and
// the profile, and it never stores, logs or sends the address anywhere.

interface Window {
    // leaderboard-page.js: the page's copy helper, with its execCommand fallback.
    LwcCopyText?: (text: string) => Promise<void>;
}

(() => {
    const CONTACTS = "a.media-contact, a.podium-media-link, #detailsModal .athlete-links > a#mediaContact";
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    const supportsPopover = typeof HTMLElement.prototype.showPopover === "function";

    const style = document.currentScript?.dataset["style"];
    if (style && !document.querySelector(`link[href="${CSS.escape(style)}"]`)) {
        const link = document.createElement("link");
        link.rel = "stylesheet";
        link.href = style;
        document.head.append(link);
    }

    let card: HTMLElement | null = null;
    let address: HTMLElement;
    let copy: HTMLButtonElement;
    let status: HTMLElement;
    let owner: HTMLAnchorElement | null = null;
    let shown = "";
    let watcher: MutationObserver | null = null;
    let sight: IntersectionObserver | null = null;
    let placeFrame = 0;
    let hideTimer = 0;
    let copiedTimer = 0;
    let copyAttempt = 0;

    function addressOf(link: HTMLAnchorElement): string | null {
        if (!/^mailto:/i.test(link.getAttribute("href") || "")) return null;
        try {
            const value = decodeURIComponent(new URL(link.href).pathname).trim();
            return value.includes("@") ? value : null;
        } catch {
            return null;
        }
    }

    function build(): HTMLElement {
        if (card) return card;
        card = document.createElement("div");
        card.className = "lwc-contact-card";
        card.id = "lwc-contact-card";
        card.setAttribute("role", "dialog");
        card.tabIndex = -1;
        card.hidden = true;
        if (supportsPopover) card.setAttribute("popover", "manual");
        // The address is data: one press selects all of it.
        address = document.createElement("span");
        address.className = "lwc-contact-card__address";
        address.translate = false;
        copy = document.createElement("button");
        copy.type = "button";
        copy.className = "lwc-contact-card__copy";
        copy.setAttribute("aria-label", "Copy email address");
        copy.innerHTML = '<i class="fas fa-copy" aria-hidden="true"></i>';
        status = document.createElement("span");
        status.className = "visually-hidden";
        status.setAttribute("role", "status");
        status.setAttribute("aria-live", "polite");
        card.append(address, copy, status);
        copy.addEventListener("click", () => void copyAddress());
        card.addEventListener("keydown", event => {
            if (event.key !== "Tab") return;
            // The card holds one control. Leaving it in either direction returns to the icon.
            event.preventDefault();
            close(true);
        });
        return card;
    }

    // A long address wraps before its dots, dashes and @, never after a dash,
    // so a line end can't be read as a hyphenated word. The text is unchanged.
    function setAddress(value: string): void {
        shown = value;
        address.replaceChildren(...value.split(/(?=[.@\-_+])/).map(part => {
            const piece = document.createElement("span");
            piece.textContent = part;
            return piece;
        }));
    }

    function nameOf(link: HTMLAnchorElement): string {
        return link.getAttribute("title") ?? link.getAttribute("data-lwc-tip-title") ?? link.getAttribute("aria-label") ?? "";
    }

    function open(link: HTMLAnchorElement, value: string, fromKeyboard: boolean): void {
        const element = build();
        window.clearTimeout(hideTimer);
        if (owner && owner !== link) release();
        const host = link.closest<HTMLElement>("#detailsModal, dialog[open]") || document.body;
        if (element.parentElement !== host) {
            if (supportsPopover && element.matches(":popover-open")) element.hidePopover();
            host.append(element);
        }
        const fresh = owner !== link || shown !== value;
        owner = link;
        if (fresh) {
            resetCopied();
            setAddress(value);
        }
        element.setAttribute("aria-label", nameOf(link));
        // Hover keeps its tip until the press; then the card speaks for the icon.
        link.setAttribute("data-lwc-no-tip", "");
        link.setAttribute("aria-expanded", "true");
        link.setAttribute("aria-controls", element.id);
        element.hidden = false;
        if (supportsPopover && !element.matches(":popover-open")) {
            try { element.showPopover(); } catch { /* not connected */ }
        }
        if (!place()) return;
        watch(link);
        if (fresh) {
            element.classList.remove("is-open");
            void element.offsetWidth;
        }
        element.classList.add("is-open");
        if (fromKeyboard) copy.focus({ preventScroll: true });
    }

    function release(): void {
        if (!owner) return;
        owner.removeAttribute("data-lwc-no-tip");
        owner.setAttribute("aria-expanded", "false");
        watcher?.disconnect();
        sight?.disconnect();
        watcher = null;
        sight = null;
        owner = null;
    }

    function close(returnFocus = false): void {
        if (!card || !owner) return;
        const link = owner;
        const hadFocus = card.contains(document.activeElement);
        cancelAnimationFrame(placeFrame);
        placeFrame = 0;
        release();
        card.classList.remove("is-open");
        const element = card;
        const finish = (): void => {
            if (owner || element.classList.contains("is-open")) return;
            element.hidden = true;
            if (supportsPopover && element.matches(":popover-open")) element.hidePopover();
            resetCopied();
        };
        window.clearTimeout(hideTimer);
        if (reduced.matches) finish();
        else hideTimer = window.setTimeout(finish, 120);
        if ((returnFocus || hadFocus) && link.isConnected) link.focus({ preventScroll: true });
    }

    function watch(link: HTMLAnchorElement): void {
        watcher?.disconnect();
        // A profile reuses its contact link for the next athlete.
        watcher = new MutationObserver(() => {
            if (owner === link && addressOf(link) !== shown) close();
        });
        watcher.observe(link, { attributes: true, attributeFilter: ["href", "style", "hidden"] });
        sight?.disconnect();
        sight = new IntersectionObserver(entries => {
            if (owner === link && entries.some(entry => !entry.isIntersecting)) close();
        });
        sight.observe(link);
    }

    // Below the icon, so the name and score that led here stay in view; above
    // only when the bottom of the view or a docked control leaves no room.
    function place(): boolean {
        if (!card || !owner) return false;
        const link = owner;
        const rect = link.getBoundingClientRect();
        const margin = 8;
        const gap = 10;
        const viewportWidth = document.documentElement.clientWidth;
        const profile = link.closest("#detailsModal .modal-content");
        const profileBox = profile?.getBoundingClientRect();
        const profileHeader = profile?.querySelector(".modal-sticky-header.visible")?.getBoundingClientRect();
        const topEdge = Math.max(0, profileBox?.top ?? 0, profileHeader?.bottom ?? window.lwcPageHeaderInset?.(link) ?? 0) + margin;
        const bottomEdge = Math.min(window.lwcPopupBottom?.(link) ?? window.innerHeight, profileBox?.bottom ?? Infinity) - margin;
        // The row has scrolled away, under a header or behind a dock.
        if (!link.isConnected || !rect.width || rect.bottom <= topEdge || rect.top >= bottomEdge) {
            close();
            return false;
        }
        // On the board the card may pass over a neighbour's score, never over a name.
        const row = link.closest("tr");
        const fence = row ? Math.max(...[row.previousElementSibling, row, row.nextElementSibling]
            .map(near => near?.querySelector(".athlete-name")?.getBoundingClientRect().right ?? -Infinity)) + 12 : -Infinity;
        const start = viewportWidth - fence - margin >= 200 ? Math.max(margin, fence) : margin;
        card.style.maxWidth = `min(22rem, ${viewportWidth - start - margin}px)`;
        const width = card.offsetWidth;
        const height = card.offsetHeight;
        const centre = rect.left + rect.width / 2;
        const left = Math.min(Math.max(start, centre - width / 2), viewportWidth - width - margin);
        const below = rect.bottom + gap;
        const above = rect.top - gap - height;
        const placeBelow = below + height <= bottomEdge || above < topEdge;
        card.dataset["side"] = placeBelow ? "bottom" : "top";
        card.style.left = `${Math.round(left)}px`;
        card.style.top = `${Math.round(placeBelow ? below : above)}px`;
        card.style.setProperty("--lwc-contact-beak", `${Math.round(Math.min(Math.max(16, centre - left), width - 16))}px`);
        return true;
    }

    function schedulePlace(): void {
        if (!owner || placeFrame) return;
        placeFrame = requestAnimationFrame(() => {
            placeFrame = 0;
            place();
        });
    }

    function resetCopied(): void {
        window.clearTimeout(copiedTimer);
        copyAttempt++;
        if (!card) return;
        card.classList.remove("is-copied");
        const icon = copy.querySelector("i");
        if (icon?.classList.contains("fa-check")) icon.classList.replace("fa-check", "fa-copy");
        status.textContent = "";
    }

    async function copyAddress(): Promise<void> {
        if (!card || !owner) return;
        const value = shown;
        const attempt = ++copyAttempt;
        window.clearTimeout(copiedTimer);
        try {
            await (window.LwcCopyText ? window.LwcCopyText(value) : navigator.clipboard.writeText(value));
        } catch {
            // Denied: the address is already on screen. Select it for the
            // visitor's own copy, and leave the control as it was.
            if (attempt !== copyAttempt || !owner) return;
            const selection = window.getSelection();
            selection?.selectAllChildren(address);
            return;
        }
        if (attempt !== copyAttempt || !owner) return;
        card.classList.remove("is-copied");
        void card.offsetWidth;
        card.classList.add("is-copied");
        copy.querySelector("i")?.classList.replace("fa-copy", "fa-check");
        status.textContent = "Copied";
        copiedTimer = window.setTimeout(resetCopied, 1800);
    }

    // The press stays an ordinary link: the mail app opens as before, and middle
    // or modified presses keep the browser's own behaviour.
    document.addEventListener("click", event => {
        if (event.button || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        const link = event.target instanceof Element ? event.target.closest<HTMLAnchorElement>(CONTACTS) : null;
        if (!link) return;
        const value = addressOf(link);
        if (!value) return;
        open(link, value, event.detail === 0);
    });

    document.addEventListener("pointerdown", event => {
        if (!owner || !(event.target instanceof Node)) return;
        if (card?.contains(event.target) || owner.contains(event.target)) return;
        close();
    }, true);

    // Escape closes the card before anything it sits in (the profile).
    window.addEventListener("keydown", event => {
        if (event.key !== "Escape" || !owner || event.isComposing) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        close(card?.contains(document.activeElement) || document.activeElement === owner);
    }, true);

    window.addEventListener("scroll", event => {
        if (owner && !(event.target instanceof Node && card?.contains(event.target))) schedulePlace();
    }, { passive: true, capture: true });
    window.addEventListener("resize", schedulePlace, { passive: true });
    window.visualViewport?.addEventListener("resize", schedulePlace);
    window.addEventListener("lwc:sticky-header-change", schedulePlace);
    window.addEventListener("lwc:flow-dock-change", schedulePlace);
    window.addEventListener("popstate", () => close());
    window.addEventListener("pagehide", () => close());
})();
