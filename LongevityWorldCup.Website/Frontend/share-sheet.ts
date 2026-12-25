// One share sheet for every place an athlete, a result or the site can be shared.
//
// Any element marked [data-lwc-share] opens it. The element may name what to share
// with data-share-url, data-share-title, data-share-text and data-share-image; anything
// left out comes from the page (current leaderboard selection or canonical metadata). Phones with a
// native share sheet use that instead. Everywhere else a popover opens from the
// trigger (a bottom sheet on narrow screens) with the 1200x630 card developing in,
// one copy action whose link glyph morphs into a check, and the usual destinations.
//
// A card is fetched and decoded as soon as someone reaches for Share, so it is usually
// ready when the sheet opens. Until it is, the preview draws the card's own layout and
// the card settles into it whole.
//
// The athlete dialog uses the same card loader and intent handling in its own menu.
// Motion follows motion.css and switches off under prefers-reduced-motion.

interface LwcSharePayload {
    url: string;
    title: string;
    text: string;
    image: string | null;
    card: string;
    // What Copy puts on the clipboard: the link, or with data-share-copy="text"
    // the shared text above it, so a pasted list arrives readable.
    copy: string;
}

interface LwcShareApi {
    readonly open: (trigger: HTMLElement) => void;
    readonly close: (restoreFocus?: boolean) => void;
    readonly mount: (host: Element, position?: InsertPosition) => HTMLButtonElement;
    readonly prepare: (trigger: HTMLElement) => void;
    readonly discard: (trigger: HTMLElement) => void;
    readonly onIntent: (trigger: HTMLElement, prepare: (pressed: boolean) => void) => void;
    readonly warm: (image: string) => Promise<HTMLImageElement>;
    readonly show: (figure: HTMLElement, image: string | Promise<string>, isCurrent: () => boolean, kind: string, face?: string) => Promise<boolean>;
}

interface Window {
    LwcShare: LwcShareApi;
}

(() => {
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    const narrow = window.matchMedia("(max-width: 600px)");
    const coarse = window.matchMedia("(pointer: coarse)");
    const svgNs = "http://www.w3.org/2000/svg";
    const feedbackMs = 1100;

    let sheet: HTMLElement | null = null;
    let scrim: HTMLElement | null = null;
    let current: { trigger: HTMLElement; payload: LwcSharePayload; version: number } | null = null;
    let version = 0;
    let closeTimer = 0;
    let feedbackTimer = 0;
    const triggerFeedbackTimers = new WeakMap<HTMLElement, number>();
    let pendingNative: { trigger: HTMLElement; version: number } | null = null;
    let pendingCopy = false;
    const inertSiblings = new Map<HTMLElement, boolean>();
    const layoutObserver = new ResizeObserver(() => {
        if (!sheet || !current) return;
        place(sheet, current.trigger);
        window.lwcKeepPanelFocusVisible?.(sheet);
    });

    // ---- What is being shared -------------------------------------------------

    function canonicalOrigin(): string {
        const host = window.location.hostname;
        const local = host === "localhost" || host === "127.0.0.1" || host === "[::1]" || host === "::1";
        if (!local) return window.location.origin;
        const canonical = document.querySelector<HTMLLinkElement>('link[rel="canonical"]');
        try {
            return canonical?.href ? new URL(canonical.href).origin : "https://longevityworldcup.com";
        } catch {
            return "https://longevityworldcup.com";
        }
    }

    function meta(property: string): string {
        return document.querySelector<HTMLMetaElement>(`meta[property="${property}"], meta[name="${property}"]`)?.content.trim() || "";
    }

    // Preview images always load from this site, whatever host the meta tag names.
    function localImage(raw: string): string | null {
        if (!raw) return null;
        try {
            const url = new URL(raw, window.location.href);
            if (!/^https?:$/.test(url.protocol) || url.username || url.password) return null;
            if (!/^\/(og|assets|generated)\//.test(url.pathname)) return null;
            return url.pathname + url.search;
        } catch {
            return null;
        }
    }

    const boardParameters = new Set(["filters", "view", "search", "group", "sort", "dir", "then", "thenDir", "redact", "redacted", "guessmyage"]);

    const boardPreview = "/og/leaderboard/preview?";

    function previewForUrl(url: URL): string | null {
        const path = url.pathname;
        const athlete = path.match(/^\/athlete\/([^/]+)$/);
        if (athlete) return `/og/athlete/${athlete[1]}.png`;
        if (path === "/leaderboard" || path.startsWith("/league/") || path.startsWith("/flag/")
            || (path === "/" && [...url.searchParams.keys()].some(key => boardParameters.has(key)))) {
            const query = new URLSearchParams({ path });
            for (const [key, value] of url.searchParams) {
                // A search always uses neutral artwork. Keep the text out of preview requests.
                if (key === "search") {
                    if (value.trim()) query.set("preview", "neutral");
                } else if (boardParameters.has(key)) query.set(key, value);
            }
            return boardPreview + query.toString();
        }
        if (path === "/pheno-age" || path === "/bortz-age") return `/og/page${path}.png`;
        if (path === "/") return "/og/page/home.png";
        return null;
    }

    // History changes when filters change. The server metadata belongs to the original navigation.
    const documentPreview = previewForUrl(new URL(performance.getEntriesByType("navigation")[0]?.name || window.location.href));

    function cardKind(url: URL, image: string | null, leaderboard: boolean): string {
        if (image?.startsWith("/og/athlete/")) return "athlete";
        if (image?.startsWith("/og/page/")) return "page";
        if (image?.startsWith("/og/result/")) return "result";
        if (!image?.startsWith(boardPreview) && !image?.startsWith("/og/leaderboard.png") && !image?.startsWith("/og/league/")) return "generic";
        const emblem = leaderboard ? document.querySelector(".league-emblem") : null;
        if (emblem) return emblem.getAttribute("data-share-card") || "board";
        return url.pathname.startsWith("/flag/") ? "flag" : "board";
    }

    function readPayload(trigger: HTMLElement): LwcSharePayload {
        const data = trigger.dataset;
        const canonical = document.querySelector<HTMLLinkElement>('link[rel="canonical"]')?.href;
        const leaderboard = !data["shareUrl"] && !!trigger.closest("#leaderboardTitle");
        const fallback = leaderboard ? window.location.pathname + window.location.search : canonical || window.location.pathname;
        let url: URL;
        try {
            url = new URL(data["shareUrl"] || fallback, canonicalOrigin());
            if (!/^https?:$/.test(url.protocol) || url.username || url.password) throw new Error("Invalid share URL");
        } catch {
            url = new URL(fallback, canonicalOrigin());
        }
        if (url.origin !== canonicalOrigin()) url = new URL(url.pathname + url.search + url.hash, canonicalOrigin());
        if (leaderboard) {
            for (const key of [...url.searchParams.keys()]) if (!boardParameters.has(key)) url.searchParams.delete(key);
        }

        const title = data["shareTitle"] || (leaderboard ? document.title : meta("og:title")) || document.title;
        const routeImage = previewForUrl(url);
        const metadataImage = localImage(meta("og:image"));
        // Keep the server's signed card when it still represents this selection.
        const originalShareUrl = new URL(meta("og:url") || canonical || window.location.pathname, canonicalOrigin());
        const sameSelection = (originalShareUrl.pathname === url.pathname && originalShareUrl.search === url.search)
            || (leaderboard && routeImage === documentPreview);
        const selectedImage = metadataImage && (sameSelection || !routeImage) ? metadataImage : routeImage;
        const image = localImage(data["shareImage"] || "") || selectedImage;
        const text = data["shareText"] || title;
        return {
            url: url.toString(),
            title,
            text,
            image,
            card: cardKind(url, image, leaderboard),
            copy: data["shareCopy"] === "text" ? `${text}\n\n${url}` : url.toString()
        };
    }

    // ---- Building the sheet ---------------------------------------------------

    function icon(classes: string): HTMLElement {
        const element = document.createElement("i");
        element.className = classes;
        element.setAttribute("aria-hidden", "true");
        return element;
    }

    // The link glyph and the check share one SVG: the two chain halves slide
    // together and fade while the check draws itself through the same space.
    function morphGlyph(): SVGSVGElement {
        const svg = document.createElementNS(svgNs, "svg");
        svg.setAttribute("viewBox", "0 0 24 24");
        svg.setAttribute("aria-hidden", "true");
        svg.classList.add("lwc-share-glyph");
        const paths: Array<[string, string]> = [
            ["lwc-share-glyph__link lwc-share-glyph__link--a", "M10 14a4.5 4.5 0 0 0 6.4 0l3-3a4.5 4.5 0 0 0-6.4-6.4l-1.2 1.2"],
            ["lwc-share-glyph__link lwc-share-glyph__link--b", "M14 10a4.5 4.5 0 0 0-6.4 0l-3 3a4.5 4.5 0 0 0 6.4 6.4l1.2-1.2"],
            ["lwc-share-glyph__check", "M5 12.5l4.6 4.6L19 7.5"]
        ];
        for (const [className, d] of paths) {
            const path = document.createElementNS(svgNs, "path");
            path.setAttribute("d", d);
            path.setAttribute("class", className);
            path.setAttribute("pathLength", "1");
            svg.appendChild(path);
        }
        return svg;
    }

    function destination(network: string, iconClasses: string, label: string, ariaLabel?: string): HTMLAnchorElement {
        const link = document.createElement("a");
        link.className = "lwc-share__destination";
        link.dataset["network"] = network;
        link.href = "#";
        if (network !== "email") {
            link.target = "_blank";
            link.rel = "noopener";
        }
        if (ariaLabel) link.setAttribute("aria-label", ariaLabel);
        const glyph = document.createElement("span");
        glyph.className = "lwc-share__destination-icon";
        glyph.appendChild(icon(iconClasses));
        link.append(glyph, document.createTextNode(label));
        link.addEventListener("click", () => close(true));
        return link;
    }

    function build(): HTMLElement {
        const root = document.createElement("div");
        root.className = "lwc-share";
        root.setAttribute("role", "dialog");
        root.setAttribute("aria-label", "Share");
        root.hidden = true;

        const handle = document.createElement("span");
        handle.className = "lwc-share__handle";
        handle.setAttribute("aria-hidden", "true");

        const figure = document.createElement("figure");
        figure.className = "lwc-share__preview";
        figure.setAttribute("aria-hidden", "true");
        const glint = document.createElement("span");
        glint.className = "lwc-share__glint";
        figure.appendChild(glint);

        const copy = document.createElement("button");
        copy.type = "button";
        copy.className = "lwc-share__copy";
        const label = document.createElement("span");
        label.className = "lwc-share__copy-label";
        const rest = document.createElement("span");
        rest.textContent = "Copy link";
        const done = document.createElement("span");
        done.textContent = "Copied";
        done.setAttribute("aria-hidden", "true");
        label.append(rest, done);
        copy.append(morphGlyph(), label);
        copy.addEventListener("click", event => {
            event.preventDefault();
            void copyLink();
        });

        const destinations = document.createElement("div");
        destinations.className = "lwc-share__destinations";
        destinations.append(
            destination("x", "fa-brands fa-x-twitter", "Post", "Share on X"),
            destination("facebook", "fa-brands fa-facebook", "Facebook"),
            destination("linkedin", "fa-brands fa-linkedin", "LinkedIn"),
            destination("email", "fa fa-envelope", "Email"));

        const recovery = document.createElement("input");
        recovery.className = "lwc-share__manual";
        recovery.type = "text";
        recovery.readOnly = true;
        recovery.spellcheck = false;
        recovery.setAttribute("aria-label", "Share link");
        recovery.hidden = true;

        const status = document.createElement("span");
        status.className = "visually-hidden";
        status.setAttribute("role", "status");
        status.setAttribute("aria-live", "polite");

        root.append(handle, figure, copy, recovery, destinations, status);
        root.onwheel = window.lwcKeepPanelWheel ?? null;
        bindDrag(root, handle);
        document.body.appendChild(root);

        const shade = document.createElement("div");
        shade.className = "lwc-share-scrim";
        shade.hidden = true;
        shade.onwheel = window.lwcKeepPanelWheel ?? null;
        shade.addEventListener("click", () => close(true));
        document.body.appendChild(shade);
        scrim = shade;
        return root;
    }

    function ensureSheet(): HTMLElement {
        return sheet ??= build();
    }

    // ---- Cards ----------------------------------------------------------------

    // Decoded cards by address. A card painted before it has decoded arrives in strips.
    interface Card {
        decoded: boolean;
        loaded: Promise<HTMLImageElement>;
    }
    const cards = new Map<string, Card>();

    function getCard(image: string): Card {
        const cached = cards.get(image);
        if (cached) return cached;
        const img = new Image();
        img.alt = "";
        img.width = 1200;
        img.height = 630;
        img.decoding = "async";
        img.src = image;
        const loaded = typeof img.decode === "function"
            ? img.decode()
            : new Promise<void>((resolve, reject) => {
                img.addEventListener("load", () => resolve(), { once: true });
                img.addEventListener("error", () => reject(new Error("Card unavailable")), { once: true });
            });
        const card: Card = {
            decoded: false,
            loaded: loaded.then(() => {
                card.decoded = true;
                return img;
            })
        };
        card.loaded.catch(() => {
            if (cards.get(image) === card) cards.delete(image);
        });
        cards.set(image, card);
        // A visitor shares a handful of things at most; keep the latest few.
        if (cards.size > 8) {
            const oldest = cards.keys().next().value as string;
            cards.delete(oldest);
        }
        return card;
    }

    function warm(image: string): Promise<HTMLImageElement> {
        return getCard(image).loaded;
    }

    // The waiting card: the masthead, foot and the shapes the card will fill.
    function ghost(figure: HTMLElement, kind: string, face?: string): void {
        let shapes = figure.querySelector<HTMLElement>(".lwc-share__ghost");
        if (!shapes) {
            shapes = document.createElement("span");
            shapes.className = "lwc-share__ghost";
            shapes.setAttribute("aria-hidden", "true");
            for (let i = 0; i < 5; i++) shapes.appendChild(document.createElement("span"));
            figure.appendChild(shapes);
        }
        figure.dataset["card"] = kind;
        if (face) figure.style.setProperty("--lwc-share-face", `url("${face.replace(/["\\\n\r]/g, "")}")`);
        else figure.style.removeProperty("--lwc-share-face");
    }

    // Shows the card in a preview figure: at once when it is ready, otherwise over its
    // waiting layout and then whole. Resolves false when the card cannot be shown.
    async function show(figure: HTMLElement, image: string | Promise<string>, isCurrent: () => boolean, kind: string, face?: string): Promise<boolean> {
        figure.classList.remove("is-loaded", "is-instant");
        figure.hidden = false;
        ghost(figure, kind, face);
        let ready: boolean;
        let card: HTMLImageElement;
        try {
            const url = typeof image === "string" ? image : await image;
            if (!isCurrent()) return true;
            const entry = getCard(url);
            ready = entry.decoded;
            card = await entry.loaded;
        } catch {
            return false;
        }
        if (!isCurrent()) return true;
        // The decoded card itself goes into the figure, taking the place (and name) of the
        // figure's image: no second request, and nothing half decoded can paint in strips.
        const img = figure.querySelector<HTMLImageElement>("img");
        if (img !== card) {
            if (img) {
                card.id = img.id;
                img.replaceWith(card);
            } else {
                figure.insertBefore(card, figure.firstChild);
            }
        }
        const instant = ready || reduced.matches;
        figure.classList.toggle("is-instant", instant);
        // One frame on the waiting layout, so the card settles into it rather than replacing it.
        if (instant) figure.classList.add("is-loaded");
        else requestAnimationFrame(() => { if (isCurrent()) figure.classList.add("is-loaded"); });
        return true;
    }

    // ---- Preview --------------------------------------------------------------

    // One lookup per interaction. Leaderboard filters can change on the same button.
    const pendingPreviews = new WeakMap<HTMLElement, { lookup: string; request: Promise<string> }>();

    async function currentImage(lookup: string): Promise<string> {
        if (!lookup.startsWith("/og/")) throw new Error("Invalid preview");
        const response = await fetch(lookup, { cache: "no-store", signal: AbortSignal.timeout(10000) });
        if (!response.ok) throw new Error("Preview unavailable");
        const { imageUrl } = await response.json();
        const url = new URL(imageUrl, location.origin);
        const validPath = lookup.startsWith(boardPreview)
            ? url.pathname === "/og/leaderboard.png" || url.pathname === "/assets/og-image.png" || /^\/og\/league\/[\w-]+\.png$/.test(url.pathname)
            : url.pathname === lookup.replace(/\/preview$/, ".png");
        if (url.origin !== location.origin || !validPath || !url.searchParams.get("v"))
            throw new Error("Invalid preview");
        return url.pathname + url.search;
    }

    function previewImage(trigger: HTMLElement, payload: LwcSharePayload, opening: boolean): string | Promise<string> | null {
        const base = trigger.dataset["sharePreview"];
        const lookup = base ? base + "/preview" : payload.image?.startsWith(boardPreview) ? payload.image : null;
        if (!lookup) {
            pendingPreviews.delete(trigger);
            return payload.image;
        }
        const pending = pendingPreviews.get(trigger);
        const request = pending?.lookup === lookup ? pending.request : currentImage(lookup);
        if (opening) pendingPreviews.delete(trigger);
        else pendingPreviews.set(trigger, { lookup, request });
        return request;
    }

    function loadPreview(root: HTMLElement, image: string | Promise<string> | null, kind: string, openVersion: number): void {
        const figure = root.querySelector<HTMLElement>(".lwc-share__preview");
        if (!figure) return;
        figure.querySelector("img")?.remove();
        if (!image) {
            figure.hidden = true;
            return;
        }
        void show(figure, image, () => current?.version === openVersion, kind).then(shown => {
            if (!shown && current?.version === openVersion) figure.hidden = true;
        });
    }

    // ---- Position -------------------------------------------------------------

    function isSheetMode(): boolean {
        return narrow.matches;
    }

    function place(root: HTMLElement, trigger: HTMLElement): void {
        root.classList.toggle("is-sheet", isSheetMode());
        root.setAttribute("aria-modal", String(isSheetMode()));
        if (scrim) scrim.hidden = !isSheetMode();
        syncInert(isSheetMode());
        if (isSheetMode()) {
            window.lwcFitSheetViewport?.(root);
            root.style.removeProperty("left");
            root.style.removeProperty("top");
            root.style.removeProperty("max-height");
            return;
        }

        const gap = 10;
        const pad = 12;
        const topEdge = (window.lwcPageHeaderInset?.(trigger) ?? 0) + pad;
        const bottomEdge = (window.lwcPopupBottom?.(trigger) ?? window.innerHeight) - pad;
        root.style.maxHeight = `${Math.max(0, bottomEdge - topEdge)}px`;
        const anchor = trigger.getBoundingClientRect();
        const width = root.offsetWidth;
        const height = root.offsetHeight;
        const below = anchor.bottom + gap;
        const above = anchor.top - gap - height;
        const fitsBelow = below + height <= bottomEdge;
        const openAbove = !fitsBelow && above >= topEdge;
        const beside = (topEdge > pad || bottomEdge < window.innerHeight - pad) && !fitsBelow && !openAbove
            ? window.lwcPopupLeftBeside?.(anchor, width, gap, pad) ?? null : null;
        const preferredTop = beside !== null ? anchor.top + (anchor.height - height) / 2 : openAbove ? above : below;
        const top = Math.max(topEdge, Math.min(preferredTop, bottomEdge - height));
        const centre = anchor.left + (anchor.width / 2);
        const left = beside ?? Math.min(Math.max(centre - (width / 2), pad), document.documentElement.clientWidth - width - pad);
        root.classList.toggle("is-above", openAbove);
        root.style.left = `${Math.round(left)}px`;
        root.style.top = `${Math.round(top)}px`;
        // The sheet grows out of the trigger it came from.
        root.style.setProperty("--lwc-share-origin-x", `${Math.round(Math.max(0, Math.min(width, centre - left)))}px`);
    }

    function syncInert(active: boolean): void {
        if (!active) {
            for (const [element, wasInert] of inertSiblings) element.inert = wasInert;
            inertSiblings.clear();
            return;
        }
        for (const element of document.body.children) {
            if (!(element instanceof HTMLElement) || element === sheet || element === scrim || inertSiblings.has(element)) continue;
            inertSiblings.set(element, element.inert);
            element.inert = true;
        }
    }

    // ---- Open / close ---------------------------------------------------------

    function links(root: HTMLElement, payload: LwcSharePayload): void {
        const url = encodeURIComponent(payload.url);
        const text = encodeURIComponent(payload.text);
        const hrefs: Record<string, string> = {
            x: `https://twitter.com/intent/tweet?text=${text}&url=${url}`,
            facebook: `https://www.facebook.com/sharer/sharer.php?u=${url}`,
            linkedin: `https://www.linkedin.com/sharing/share-offsite/?url=${url}`,
            email: `mailto:?subject=${encodeURIComponent(payload.title)}&body=${encodeURIComponent(`${payload.text}\n\n${payload.url}`)}`
        };
        root.querySelectorAll<HTMLAnchorElement>(".lwc-share__destination").forEach(link => {
            link.href = hrefs[link.dataset["network"] || ""] || "#";
        });
    }

    function wantsNative(payload: LwcSharePayload): boolean {
        const nav = window.navigator;
        if (typeof nav.share !== "function") return false;
        const touch = coarse.matches || (Number(nav.maxTouchPoints) > 0 && /Android|iPhone|iPad|iPod/i.test(nav.userAgent));
        if (!touch) return false;
        const data = { title: payload.title, text: payload.text, url: payload.url };
        try { return typeof nav.canShare !== "function" || nav.canShare(data); }
        catch { return false; }
    }

    async function openNative(trigger: HTMLElement, payload: LwcSharePayload): Promise<void> {
        close(false);
        const request = { trigger, version: ++version };
        pendingNative = request;
        trigger.setAttribute("aria-busy", "true");
        try {
            await window.navigator.share({ title: payload.title, text: payload.text, url: payload.url });
        } catch (error: unknown) {
            if (pendingNative === request && trigger.isConnected && !(error instanceof DOMException && error.name === "AbortError")) openSheet(trigger, payload);
        } finally {
            if (pendingNative === request) {
                pendingNative = null;
                trigger.removeAttribute("aria-busy");
            }
        }
    }

    function openSheet(trigger: HTMLElement, payload: LwcSharePayload): void {
        const root = ensureSheet();
        window.clearTimeout(closeTimer);
        window.clearTimeout(feedbackTimer);
        if (pendingNative) pendingNative.trigger.removeAttribute("aria-busy");
        pendingNative = null;
        current?.trigger.setAttribute("aria-expanded", "false");
        current = { trigger, payload, version: ++version };
        const openVersion = version;
        pendingCopy = false;
        root.querySelector(".lwc-share__copy")?.removeAttribute("aria-busy");
        const status = root.querySelector<HTMLElement>('[role="status"]');
        if (status) status.textContent = "";

        root.classList.remove("is-copied", "is-closing", "is-recovering", "is-dragging");
        scrim?.classList.remove("is-closing");
        root.style.removeProperty("--lwc-share-drag");
        const manual = root.querySelector<HTMLInputElement>(".lwc-share__manual");
        if (manual) manual.hidden = true;
        links(root, payload);
        loadPreview(root, previewImage(trigger, payload, true), payload.card, version);

        root.inert = false;
        root.hidden = false;
        root.scrollTop = 0;
        if (scrim) scrim.hidden = !isSheetMode();
        place(root, trigger);
        layoutObserver.observe(root);
        trigger.setAttribute("aria-expanded", "true");
        root.querySelector<HTMLButtonElement>(".lwc-share__copy")?.focus({ preventScroll: true });
        requestAnimationFrame(() => {
            if (current?.version === openVersion) place(root, trigger);
        });
    }

    function close(restoreFocus = false, immediately = false): void {
        if (pendingNative) pendingNative.trigger.removeAttribute("aria-busy");
        pendingNative = null;
        if (!sheet || sheet.hidden || !current) return;
        const { trigger } = current;
        const root = sheet;
        current = null;
        layoutObserver.disconnect();
        syncInert(false);
        window.clearTimeout(feedbackTimer);
        trigger.setAttribute("aria-expanded", "false");
        if (restoreFocus && trigger.isConnected) trigger.focus({ preventScroll: true });
        root.inert = true;

        const finish = () => {
            root.hidden = true;
            root.classList.remove("is-closing");
            scrim?.classList.remove("is-closing");
            root.style.removeProperty("--lwc-share-drag");
            root.querySelector(".lwc-share__preview img")?.remove();
            root.querySelector(".lwc-share__preview")?.classList.remove("is-loaded", "is-instant");
            if (scrim) scrim.hidden = true;
        };
        if (immediately || reduced.matches) {
            finish();
            return;
        }
        root.classList.add("is-closing");
        scrim?.classList.add("is-closing");
        closeTimer = window.setTimeout(() => {
            scrim?.classList.remove("is-closing");
            finish();
        }, 180);
    }

    // ---- Copy -----------------------------------------------------------------

    function copyText(text: string): Promise<void> {
        if (navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
            return navigator.clipboard.writeText(text);
        }
        return new Promise((resolve, reject) => {
            const focused = document.activeElement;
            const area = document.createElement("textarea");
            area.value = text;
            area.setAttribute("readonly", "");
            area.style.position = "fixed";
            area.style.left = "-9999px";
            document.body.appendChild(area);
            area.select();
            try {
                if (document.execCommand("copy")) resolve();
                else reject(new Error("copy failed"));
            } catch (error: unknown) {
                reject(error);
            } finally {
                area.remove();
                if (focused instanceof HTMLElement && focused.isConnected) focused.focus({ preventScroll: true });
            }
        });
    }

    async function copyLink(): Promise<void> {
        const root = sheet;
        const open = current;
        if (!root || !open || pendingCopy) return;
        window.clearTimeout(feedbackTimer);
        pendingCopy = true;
        const copy = root.querySelector<HTMLButtonElement>(".lwc-share__copy");
        copy?.setAttribute("aria-busy", "true");
        const status = root.querySelector<HTMLElement>('[role="status"]');
        try {
            await copyText(open.payload.copy);
            if (current?.version !== open.version) return;
            root.classList.remove("is-copied");
            void root.offsetWidth;
            root.classList.add("is-copied");
            if (status) status.textContent = "Link copied.";
            pulseTrigger(open.trigger);
            // The check holds long enough to be read, then the sheet steps away.
            feedbackTimer = window.setTimeout(() => {
                if (status) status.textContent = "";
                if (current?.version === open.version) close(root.contains(document.activeElement));
            }, feedbackMs);
        } catch {
            if (current?.version !== open.version) return;
            const manual = root.querySelector<HTMLInputElement>(".lwc-share__manual");
            if (!manual) return;
            manual.value = open.payload.url;
            manual.hidden = false;
            root.classList.add("is-recovering");
            place(root, open.trigger);
            manual.focus({ preventScroll: true });
            manual.select();
            window.lwcKeepPanelFocusVisible?.(root);
        } finally {
            if (current?.version === open.version) {
                pendingCopy = false;
                copy?.removeAttribute("aria-busy");
            }
        }
    }

    // The trigger that opened the sheet answers too: its icon turns into a check.
    function pulseTrigger(trigger: HTMLElement): void {
        window.clearTimeout(triggerFeedbackTimers.get(trigger));
        trigger.classList.add("is-copied");
        const done = trigger.querySelector<HTMLElement>(".lwc-share-trigger__done");
        if (done) window.LwcIcons?.replay(done);
        triggerFeedbackTimers.set(trigger, window.setTimeout(() => {
            triggerFeedbackTimers.delete(trigger);
            trigger.classList.remove("is-copied");
        }, feedbackMs + 900));
    }

    // ---- Keyboard and drag ----------------------------------------------------

    function onKeydown(event: KeyboardEvent): void {
        if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey || event.metaKey) return;
        const target = event.target instanceof HTMLElement ? event.target : null;
        const panel = current ? sheet : target?.closest<HTMLElement>(".athlete-share-menu:not([hidden])");
        if (!panel) return;
        if (event.key === "Escape" && current) {
            event.preventDefault();
            event.stopPropagation();
            const trigger = current.trigger;
            close(true);
            trigger.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "instant" });
            return;
        }
        // Keyboard scrolling can chain straight through a fitting sheet to
        // the page or athlete behind it. Preserve native button activation.
        const key = event.key;
        if (key !== "Tab") {
            if (!target || !panel.contains(target)) return;
            // Some browsers scroll past a read-only URL instead of moving
            // its caret. Keep Home/End and Shift selection in the text.
            if (target instanceof HTMLInputElement && target.readOnly && (key === "Home" || key === "End")) {
                const edge = key === "Home" ? 0 : target.value.length;
                const anchor = target.selectionDirection === "backward" ? target.selectionEnd : target.selectionStart;
                const start = event.shiftKey ? anchor ?? edge : edge;
                event.preventDefault();
                target.setSelectionRange(Math.min(start, edge), Math.max(start, edge), edge < start ? "backward" : "forward");
                target.scrollLeft = edge ? target.scrollWidth : 0;
                return;
            }
            if (target.matches("input, textarea, select") || target.isContentEditable) return;
            const space = key === " " && target.matches("a[href]");
            if (event.shiftKey && !space) return;
            if (space || key === "PageDown" || key === "PageUp" || key === "ArrowDown" || key === "ArrowUp") {
                event.preventDefault();
                const up = key === "PageUp" || key === "ArrowUp" || event.shiftKey;
                const step = key.startsWith("Arrow") ? 40 : panel.clientHeight * .9;
                panel.scrollBy({ top: up ? -step : step, behavior: "instant" });
                return;
            }
            if (key !== "Home" && key !== "End") return;
        }
        // WebKit may skip links during native Tab navigation, letting
        // focus escape even when the first and last controls are trapped.
        const focusable = Array.from(panel.querySelectorAll<HTMLElement>("button:enabled, a[href], input:enabled"))
            .filter(element => element.getClientRects().length > 0);
        if (!focusable.length) return;
        event.preventDefault();
        let next = key === "End" ? focusable.length - 1 : 0;
        if (key === "Tab") {
            const index = focusable.findIndex(element => element === document.activeElement);
            next = event.shiftKey ? Math.max(0, index) - 1 : (index + 1) % focusable.length;
        }
        focusable.at(next)?.focus({ preventScroll: true });
        window.lwcKeepPanelFocusVisible?.(panel);
    }

    // On phones the sheet follows a downward drag and lets go past a third of its height.
    function bindDrag(root: HTMLElement, handle: HTMLElement): void {
        let startY = 0;
        let dragging = false;
        let dragVersion = 0;
        root.addEventListener("pointerdown", event => {
            if (!current || !event.isPrimary || event.button !== 0 || !root.classList.contains("is-sheet") || !handle.contains(event.target as Node)) return;
            dragging = true;
            dragVersion = current.version;
            startY = event.clientY;
            root.classList.add("is-dragging");
            root.setPointerCapture(event.pointerId);
        });
        root.addEventListener("pointermove", event => {
            if (!dragging || current?.version !== dragVersion) return;
            root.style.setProperty("--lwc-share-drag", `${Math.max(0, event.clientY - startY)}px`);
        });
        root.addEventListener("touchmove", event => {
            // A handled drag must finish its native touch sequence too, or the
            // browser can consume the next tap as a request to stop panning.
            if (dragging && current?.version === dragVersion && event.touches.length === 1 && event.cancelable) event.preventDefault();
        }, { passive: false });
        const release = (event: PointerEvent) => {
            if (!dragging) return;
            dragging = false;
            root.classList.remove("is-dragging");
            const travelled = Math.max(0, event.clientY - startY);
            if (root.hasPointerCapture(event.pointerId)) root.releasePointerCapture(event.pointerId);
            if (current?.version === dragVersion && event.type === "pointerup" && travelled > root.offsetHeight / 3) close(true);
            else root.style.removeProperty("--lwc-share-drag");
        };
        root.addEventListener("pointerup", release);
        root.addEventListener("pointercancel", release);
    }

    // ---- Entry points ---------------------------------------------------------

    function open(trigger: HTMLElement): void {
        if (trigger.matches(':disabled') || pendingNative?.trigger === trigger) return;
        if (current?.trigger === trigger && sheet && !sheet.hidden) {
            close(true);
            return;
        }
        const payload = readPayload(trigger);
        if (wantsNative(payload)) {
            void openNative(trigger, payload);
            return;
        }
        openSheet(trigger, payload);
    }

    function onIntent(trigger: HTMLElement, prepare: (pressed: boolean) => void): void {
        let hoverTimer = 0;
        const cancelHover = () => window.clearTimeout(hoverTimer);
        const press = () => {
            cancelHover();
            if (trigger.getAttribute("aria-expanded") !== "true") prepare(true);
        };
        trigger.onpointerenter = event => {
            if (event.pointerType !== "mouse" || event.buttons !== 0) return;
            hoverTimer = window.setTimeout(() => {
                if (trigger.matches(":hover") && trigger.getAttribute("aria-expanded") !== "true") prepare(false);
            }, 180);
        };
        trigger.onpointerleave = event => {
            cancelHover();
            // A tap leaves before its click. Only a mouse can abandon a hover.
            if (event.pointerType === "mouse") pendingPreviews.delete(trigger);
        };
        trigger.onpointerdown = event => { if (event.isPrimary && event.button === 0) press(); };
        trigger.onkeydown = event => { if (!event.repeat && (event.key === "Enter" || event.key === " ")) press(); };
    }

    // Live content can change while its public URL stays the same.
    function discard(trigger: HTMLElement): void {
        if (current?.trigger === trigger || pendingNative?.trigger === trigger) close(false, true);
        pendingPreviews.delete(trigger);
        const image = localImage(trigger.dataset["shareImage"] || "");
        if (image) cards.delete(image);
    }

    function preparePageShare(trigger: HTMLElement): void {
        // A calculator preview sends a personal result. Only openSheet may
        // request it, after a click or keyboard activation (never on hover).
        if (trigger.classList.contains("bioage-result-share")) return;
        onIntent(trigger, () => {
            const payload = readPayload(trigger);
            if (wantsNative(payload)) return;
            const image = previewImage(trigger, payload, false);
            if (typeof image === "string") void warm(image).catch(() => {});
            else if (image) void image.then(warm).catch(() => {
                if (pendingPreviews.get(trigger)?.request === image) pendingPreviews.delete(trigger);
            });
        });
    }

    function mount(host: Element, position: InsertPosition = "beforeend"): HTMLButtonElement {
        const button = document.createElement("button");
        button.type = "button";
        button.className = "lwc-share-trigger";
        button.setAttribute("data-lwc-share", "");
        button.setAttribute("aria-label", "Share");
        button.setAttribute("aria-haspopup", "dialog");
        button.setAttribute("aria-expanded", "false");
        button.append(icon("fa fa-share-nodes lwc-share-trigger__share"), icon("fa fa-check lwc-share-trigger__done"));
        preparePageShare(button);
        host.insertAdjacentElement(position, button);
        return button;
    }

    document.addEventListener("click", event => {
        const target = event.target instanceof Element ? event.target : null;
        const trigger = target?.closest<HTMLElement>("[data-lwc-share]");
        if (trigger) {
            event.preventDefault();
            open(trigger);
            return;
        }
        if (sheet && !sheet.hidden && target && !sheet.contains(target)) {
            close(sheet.contains(document.activeElement) || document.activeElement === document.body);
        }
    });
    document.addEventListener("keydown", onKeydown, true);

    window.addEventListener("popstate", () => close(false));
    window.addEventListener("pagehide", () => close(false, true));
    reduced.addEventListener("change", () => {
        if (reduced.matches && sheet?.classList.contains("is-closing")) {
            window.clearTimeout(closeTimer);
            sheet.hidden = true;
            sheet.classList.remove("is-closing");
            if (scrim) { scrim.hidden = true; scrim.classList.remove("is-closing"); }
        }
    });

    window.addEventListener("resize", () => {
        if (sheet && !sheet.hidden && current) {
            if (scrim) scrim.hidden = !isSheetMode();
            place(sheet, current.trigger);
        }
    });
    function refitPageShare(): void {
        if (sheet && !sheet.hidden && current && !isSheetMode()) place(sheet, current.trigger);
    }
    window.addEventListener("scroll", refitPageShare, { passive: true });
    window.addEventListener("lwc:sticky-header-change", refitPageShare);
    window.addEventListener("lwc:flow-dock-change", refitPageShare);
    function refitShareViewport(): void {
        if (!sheet || sheet.hidden || !current) return;
        if (isSheetMode()) window.lwcFitSheetViewport?.(sheet);
        else place(sheet, current.trigger);
    }
    window.visualViewport?.addEventListener("resize", refitShareViewport);
    window.visualViewport?.addEventListener("scroll", refitShareViewport);

    // Result pages share what they show: the leaderboard, a league or a flag.
    function mountPageEntries(): void {
        document.querySelectorAll<HTMLElement>("[data-lwc-share]").forEach(preparePageShare);
        const title = document.getElementById("leaderboardTitle");
        if (title && !title.querySelector("[data-lwc-share]")) {
            mount(title);
        }
    }

    window.LwcShare = { open, close, mount, prepare: preparePageShare, discard, onIntent, warm, show };
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", mountPageEntries, { once: true });
    else mountPageEntries();
})();
