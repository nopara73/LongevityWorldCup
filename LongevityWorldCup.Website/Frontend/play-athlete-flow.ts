const DEFAULT_HEADSHOT_WEBP_FALLBACK = "/assets/content-images/play-athlete-placeholder.webp";
const DEFAULT_HEADSHOT_JPEG_FALLBACK = "/assets/content-images/play-athlete-placeholder.jpg";
const ATHLETE_PICTURE_TRANSITION_MS = 180;
const MIN_USABLE_ATHLETE_PICTURE_SIDE = 16;
const PENDING_PAYMENT_OFFER_KEY = "pendingPaymentOffer";

const pictureTransitionTokens = new WeakMap<HTMLElement, number>();
const pictureReadyPromises = new WeakMap<HTMLElement, Promise<unknown>>();

function isPlayObject(value: unknown): value is object {
    return typeof value === "object" && value !== null && !Array.isArray(value);
}

function getDefaultHeadshotWebp(): string {
    return document.body?.dataset.defaultHeadshotWebp || DEFAULT_HEADSHOT_WEBP_FALLBACK;
}

function getDefaultHeadshotJpeg(): string {
    return document.body?.dataset.defaultHeadshotJpeg || DEFAULT_HEADSHOT_JPEG_FALLBACK;
}

function getBrowserStorageItem(storageName: PlayBrowserStorageName, key: string): string | null {
    try {
        return window[storageName].getItem(key);
    } catch (_) {
        return null;
    }
}

function setBrowserStorageItem(storageName: PlayBrowserStorageName, key: string, value: string): boolean {
    try {
        window[storageName].setItem(key, value);
        return true;
    } catch (_) {
        return false;
    }
}

function removeBrowserStorageItem(storageName: PlayBrowserStorageName, key: string): void {
    try {
        window[storageName].removeItem(key);
    } catch (_) {
    }
}

function getLocalItem(key: string): string | null { return getBrowserStorageItem("localStorage", key); }
function setLocalItem(key: string, value: string): boolean { return setBrowserStorageItem("localStorage", key, value); }
function removeLocalItem(key: string): void { removeBrowserStorageItem("localStorage", key); }
function getSessionItem(key: string): string | null { return getBrowserStorageItem("sessionStorage", key); }
function setSessionItem(key: string, value: string): boolean { return setBrowserStorageItem("sessionStorage", key, value); }
function removeSessionItem(key: string): void { removeBrowserStorageItem("sessionStorage", key); }

function hasSubmittedApplication(): boolean {
    return getLocalItem("hasApplication") === "true";
}

function focusWithoutScrolling(element: HTMLElement | null | undefined): void {
    try {
        element?.focus({ preventScroll: true });
    } catch (_) {
        element?.focus();
    }
}

function getAthleteDisplayName(athlete: PlayAthlete | null | undefined): string {
    if (athlete && typeof athlete.DisplayName === "string" && athlete.DisplayName.trim()) {
        return athlete.DisplayName.trim();
    }

    return athlete && typeof athlete.Name === "string" ? athlete.Name : "";
}

function getAthleteCanonicalName(athlete: PlayAthlete | null | undefined): string {
    return athlete && typeof athlete.Name === "string" ? athlete.Name.trim() : "";
}

function isAthleteInputValue(
    athlete: PlayAthlete | null | undefined,
    value: string | null | undefined
): boolean {
    const query = (value || "").trim().toLowerCase();
    const canonicalName = getAthleteCanonicalName(athlete);
    if (!query || !canonicalName) return false;

    return canonicalName.toLowerCase() === query
        || getAthleteDisplayName(athlete).toLowerCase() === query;
}

function normalizeAthleteSearch(value: string): string {
    return value.normalize("NFKD").replace(/[\u0300-\u036f]/g, "").toLowerCase();
}

function getAthleteSearchText(athlete: PlayAthlete): string {
    return normalizeAthleteSearch(`${getAthleteCanonicalName(athlete)} ${getAthleteDisplayName(athlete)}`);
}

function getAthletePictureImageSrc(athlete: PlayAthlete | null | undefined): string {
    const pictureSource = athlete
        ? athlete.ProfilePic || athlete.ProfilePicLeaderboardThumb || athlete.ProfilePicThumb
        : null;
    return pictureSource || getDefaultHeadshotJpeg();
}

function getStoredSelectedAthlete(): PlayAthlete | null {
    const json = getSessionItem("selectedAthlete");
    if (!json) return null;

    try {
        const athlete = JSON.parse(json);
        if (isValidSelectedAthlete(athlete)) {
            return athlete;
        }
    } catch (_) {
    }

    removeSessionItem("selectedAthlete");
    removeSessionItem("tempAthlete");
    removeSessionItem("tempAthleteEdits");
    return null;
}

function getSavedSelectedAthleteName(): string {
    const selectedAthleteName = getLocalItem("selectedAthleteName");
    return typeof selectedAthleteName === "string" ? selectedAthleteName.trim() : "";
}

function isDirectoryAthlete(value: unknown): value is PlayAthlete {
    if (!isPlayObject(value)) return false;
    const name = Reflect.get(value, "Name");
    return typeof name === "string" && name.trim().length > 0;
}

function isValidSelectedAthlete(value: unknown): value is PlayAthlete {
    return isDirectoryAthlete(value) && !value.Disqualification;
}

function readRequiredSelectedAthlete(): PlayAthlete | null {
    let athlete: unknown = null;

    try {
        const selectedAthleteJson = getSessionItem("selectedAthlete");
        athlete = selectedAthleteJson ? JSON.parse(selectedAthleteJson) : null;
    } catch {
        athlete = null;
    }

    if (!isValidSelectedAthlete(athlete)) {
        removeSessionItem("selectedAthlete");
        removeSessionItem("tempAthlete");
        removeSessionItem("tempAthleteEdits");
        window.location.replace("/select-athlete");
        return null;
    }

    return athlete;
}

function createAthleteOptionThumb(athlete: PlayAthlete): HTMLImageElement {
    const thumb = document.createElement("img");
    thumb.className = "athlete-option-thumb";
    thumb.dataset["athleteName"] = athlete.DisplayName || athlete.Name || "";
    thumb.alt = "";
    thumb.width = 40;
    thumb.height = 40;
    thumb.loading = "lazy";
    thumb.decoding = "async";
    const inspectLoadedImage = watchAthleteImageLoad(thumb, () => {});
    const source = athlete.ProfilePicLeaderboardThumb || athlete.ProfilePicThumb || athlete.ProfilePic || getDefaultHeadshotJpeg();
    thumb.dataset["lwcImageRole"] = source === getDefaultHeadshotJpeg() || source === getDefaultHeadshotWebp()
        ? "illustration" : "athlete";
    thumb.src = source;
    if (thumb.complete) inspectLoadedImage();
    return thumb;
}

function createDefaultAthletePicture(): HTMLPictureElement {
    const picture = document.createElement("picture");
    const webpSource = document.createElement("source");
    webpSource.srcset = getDefaultHeadshotWebp();
    webpSource.type = "image/webp";

    const jpegSource = document.createElement("source");
    jpegSource.srcset = getDefaultHeadshotJpeg();
    jpegSource.type = "image/jpeg";

    const image = document.createElement("img");
    image.src = getDefaultHeadshotJpeg();
    image.alt = "Headshot";
    image.className = "illustration athlete-picture-placeholder";
    image.loading = "lazy";
    image.decoding = "async";
    picture.replaceChildren(webpSource, jpegSource, image);
    return picture;
}

function createDefaultAthleteImage(): HTMLImageElement {
    const image = document.createElement("img");
    image.src = getDefaultHeadshotJpeg();
    image.alt = "Headshot";
    image.className = "illustration athlete-picture-placeholder athlete-picture-next";
    image.loading = "eager";
    image.decoding = "async";
    return image;
}

function createAthletePictureImage(
    altText: string,
    loading: "eager" | "lazy" = "eager"
): HTMLImageElement {
    const image = document.createElement("img");
    image.alt = altText;
    image.className = "illustration athlete-picture-next";
    image.loading = loading;
    image.decoding = "async";
    return image;
}

function isDefaultHeadshotSrc(src: string): boolean {
    if (!src) return false;

    try {
        return new URL(src, window.location.href).pathname.endsWith(DEFAULT_HEADSHOT_JPEG_FALLBACK);
    } catch (_) {
        return src.endsWith(DEFAULT_HEADSHOT_JPEG_FALLBACK);
    }
}

function shouldUseDefaultForLoadedAthleteImage(image: HTMLImageElement | null | undefined): boolean {
    return Boolean(image
        && image.naturalWidth > 0
        && image.naturalHeight > 0
        && !isDefaultHeadshotSrc(image.currentSrc || image.src)
        && (image.naturalWidth < MIN_USABLE_ATHLETE_PICTURE_SIDE || image.naturalHeight < MIN_USABLE_ATHLETE_PICTURE_SIDE));
}

function setDefaultAthleteImageSource(image: HTMLImageElement | null | undefined): boolean {
    if (!image) return false;
    image.dataset["lwcImageRole"] = "illustration";
    if (isDefaultHeadshotSrc(image.currentSrc || image.src)) return false;

    image.classList.add("athlete-picture-placeholder");
    image.src = getDefaultHeadshotJpeg();
    return true;
}

function watchAthleteImageLoad(image: HTMLImageElement, onLoaded: () => void): () => void {
    let hasCompleted = false;
    let fallbackRequested = false;

    function cleanupImageLoadListeners() {
        image.removeEventListener("load", handleImageLoad);
        image.removeEventListener("error", handleImageError);
    }

    function completeImageLoad() {
        if (hasCompleted) return;
        hasCompleted = true;
        cleanupImageLoadListeners();
        onLoaded();
    }

    function scheduleCompletedImageInspection() {
        const inspectCompletedImage = () => {
            if (!hasCompleted && image.complete) {
                handleImageLoad();
            }
        };

        Promise.resolve().then(inspectCompletedImage);
        if (typeof image.decode === "function") {
            image.decode().catch(() => {}).then(inspectCompletedImage);
        }
    }

    function handleImageLoad() {
        if (!fallbackRequested
            && shouldUseDefaultForLoadedAthleteImage(image)
            && setDefaultAthleteImageSource(image)) {
            fallbackRequested = true;
            scheduleCompletedImageInspection();
            return;
        }

        completeImageLoad();
    }

    function handleImageError() {
        if (!fallbackRequested && setDefaultAthleteImageSource(image)) {
            fallbackRequested = true;
            scheduleCompletedImageInspection();
            return;
        }

        completeImageLoad();
    }

    image.addEventListener("load", handleImageLoad);
    image.addEventListener("error", handleImageError);
    return handleImageLoad;
}

function waitForImageElementReady(image: HTMLImageElement): Promise<HTMLImageElement | void> {
    const loaded = image.complete
        ? Promise.resolve()
        : new Promise<void>(resolve => {
            function done(): void {
                image.removeEventListener("load", done);
                image.removeEventListener("error", done);
                resolve();
            }

            image.addEventListener("load", done);
            image.addEventListener("error", done);
        });

    // Decoding is the readiness gate. These frames often belong to a hidden
    // destination panel; waiting for paints here adds idle frames before it
    // can be shown and can stall it entirely in a backgrounded document.
    return loaded.then(() => {
        if (typeof image.decode === "function" && image.complete && image.naturalWidth > 0) {
            return image.decode().catch(() => {});
        }
        return undefined;
    });
}

function waitForAthletePictureFrameReady(frame: HTMLElement | null): Promise<unknown> {
    if (!frame) return Promise.resolve();

    const readyPromise = pictureReadyPromises.get(frame);
    if (readyPromise) return readyPromise;

    const image = frame.querySelector<HTMLImageElement>("img");
    return image ? waitForImageElementReady(image) : Promise.resolve();
}

function nextPictureTransitionToken(frame: HTMLElement): number {
    const token = (pictureTransitionTokens.get(frame) || 0) + 1;
    pictureTransitionTokens.set(frame, token);
    return token;
}

function transitionAthletePicture(frame: HTMLElement, image: HTMLImageElement, src: string): Promise<HTMLImageElement | void> {
    const transitionToken = nextPictureTransitionToken(frame);
    let resolveReady: (value?: HTMLImageElement | void) => void = () => {};
    const readyPromise = new Promise<HTMLImageElement | void>(resolve => { resolveReady = resolve; });
    pictureReadyPromises.set(frame, readyPromise);
    let hasFinished = false;

    function finishReady(): void {
        resolveReady(image);
    }

    function finishImageSwap(): void {
        if (hasFinished) return;
        if (transitionToken !== pictureTransitionTokens.get(frame)) {
            resolveReady();
            return;
        }
        hasFinished = true;

        waitForImageElementReady(image).then(() => {
            if (transitionToken !== pictureTransitionTokens.get(frame)) {
                resolveReady();
                return;
            }

            const currentMedia = Array.from(frame.children).find(child => child !== image);
            if (!currentMedia) {
                image.classList.remove("athlete-picture-next", "is-visible");
                frame.replaceChildren(image);
                finishReady();
                return;
            }

            frame.appendChild(image);
            requestAnimationFrame(() => {
                if (transitionToken !== pictureTransitionTokens.get(frame)) {
                    resolveReady();
                    return;
                }

                image.classList.add("is-visible");
                currentMedia.classList.add("is-exiting");
                window.setTimeout(() => {
                    if (transitionToken !== pictureTransitionTokens.get(frame)) {
                        resolveReady();
                        return;
                    }

                    image.classList.remove("athlete-picture-next", "is-visible");
                    frame.replaceChildren(image);
                    finishReady();
                }, ATHLETE_PICTURE_TRANSITION_MS);
            });
        });
    }

    const inspectLoadedImage = watchAthleteImageLoad(image, finishImageSwap);
    image.src = src || getDefaultHeadshotJpeg();

    if (image.complete) {
        inspectLoadedImage();
    }

    return readyPromise;
}

function replaceAthletePictureImmediately(frame: HTMLElement, image: HTMLImageElement, src: string): Promise<HTMLImageElement | void> {
    const transitionToken = nextPictureTransitionToken(frame);
    let resolveReady: (value?: HTMLImageElement | void) => void = () => {};
    const readyPromise = new Promise<HTMLImageElement | void>(resolve => { resolveReady = resolve; });
    pictureReadyPromises.set(frame, readyPromise);
    const previous = frame.querySelector<HTMLImageElement>("img");
    if (previous?.parentElement === frame && frame.childElementCount === 1
        && previous.getAttribute("src") === src && previous.complete && previous.naturalWidth > 0) {
        previous.alt = image.alt;
        resolveReady(previous);
        return readyPromise;
    }
    if (previous && !previous.classList.contains("athlete-picture-placeholder")) {
        frame.replaceChildren(createDefaultAthletePicture());
    }
    let hasFinished = false;
    image.classList.remove("athlete-picture-next", "is-visible");
    function finishImageSwap(): void {
        if (hasFinished) return;
        if (transitionToken !== pictureTransitionTokens.get(frame)) {
            resolveReady();
            return;
        }
        hasFinished = true;

        waitForImageElementReady(image).then(() => {
            if (transitionToken !== pictureTransitionTokens.get(frame)) {
                resolveReady();
                return;
            }

            frame.replaceChildren(image);
            resolveReady(image);
        });
    }

    const inspectLoadedImage = watchAthleteImageLoad(image, finishImageSwap);
    image.src = src || getDefaultHeadshotJpeg();
    if (image.complete) {
        inspectLoadedImage();
    }

    return readyPromise;
}

function renderAthletePicture(
    frame: HTMLElement,
    athlete: PlayAthlete,
    altText: string
): Promise<HTMLImageElement | void> {
    const image = createAthletePictureImage(altText, "eager");
    return replaceAthletePictureImmediately(frame, image, getAthletePictureImageSrc(athlete));
}

function resetAthletePreview({ titleElement, frameElement, defaultTitle }: AthletePictureTargets & { defaultTitle: string }): void {
    titleElement.textContent = defaultTitle;
    transitionAthletePicture(frameElement, createDefaultAthleteImage(), getDefaultHeadshotJpeg());
}

function appendHighlightedText(container: HTMLElement, text: string, terms: readonly string[]): void {
    let offset = 0;
    for (const { start, end } of window.findHighlightRanges?.(text, terms) ?? []) {
        if (start > offset) container.append(text.slice(offset, start));
        const strong = document.createElement("strong");
        strong.textContent = text.slice(start, end);
        container.append(strong);
        offset = end;
    }
    if (offset < text.length) container.append(text.slice(offset));
}

const divisionIcons = new Map([
    ["men's", "fa-mars"], ["women's", "fa-venus"], ["open", "fa-robot"]
]);

const SEARCH_ENTER_MS = 180;
const SEARCH_EXIT_MS = 100;
const SEARCH_EASE_ENTER = "cubic-bezier(0, 0, 0, 1)";
const SEARCH_EASE_EXIT = "cubic-bezier(0.3, 0, 1, 1)";

function searchMotionAllowed(): boolean {
    return typeof Element.prototype.animate === "function"
        && document.documentElement.dataset["lwcMotion"] !== "off"
        && !(window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches);
}

function animateAthleteSearch(element: Element, keyframes: Keyframe[], options: KeyframeAnimationOptions): Animation | null {
    if (!searchMotionAllowed()) return null;
    try {
        return element.animate(keyframes, options);
    } catch (_) {
        return null;
    }
}

function createAthleteSelectionController(
    options: AthleteSelectionControllerOptions
): AthleteSelectionController {
    const input = options.input;
    const errorElement = options.errorElement;
    const confirmButton = options.confirmButton;
    const titleElement = options.titleElement;
    const frameElement = options.frameElement;
    const defaultTitle = options.defaultTitle || "Athlete selection";
    const athleteApiPath = options.athleteApiPath || "/api/data/athletes";
    const maxItems = options.maxItems || 5;
    const autocompleteRootSelector = options.autocompleteRootSelector || null;

    let currentAthlete = options.initialAthlete || null;
    let pendingPreview: PlayAthlete | null = null;
    let directory: PlayAthlete[] = [];
    let athletes: PlayAthlete[] = [];
    let searchDirectory: ReturnType<typeof searchEntry>[] = [];
    // A review is a navigation option, never a selectable profile. Its key
    // stays distinct even if a public athlete has exactly the same name.
    let waitingAthlete: PlayAthlete | undefined;
    const optionAthletes = new WeakMap<HTMLDivElement, PlayAthlete>();

    function searchEntry(athlete: PlayAthlete) {
        const name = getAthleteCanonicalName(athlete);
        const displayName = getAthleteDisplayName(athlete);
        const canonical = normalizeAthleteSearch(name);
        const display = normalizeAthleteSearch(displayName);
        const text = canonical + " " + display;
        return { athlete, name, displayName, canonical, display, matches: (term: string) => text.includes(term) };
    }
    let activeOption: HTMLDivElement | null = null;
    const sharedDisplayNames = new Set<string>();
    let athleteAutocompleteReady = false;
    let athleteLoadPromise: Promise<PlayAthlete[]> | null = null;
    let athleteLoadController: AbortController | null = null;
    let resumeAthleteLoad = false;
    let isBound = false;
    let hasUserEditedInput = false;
    let composing = false;
    let restoreSavedSelection = false;
    // The keyboard may close while Back is still pressed. Fit the list, but
    // don't scroll the search field back over the action under the finger.
    const fitMatches = () => positionAthleteMatches(!window.LwcTouch?.isKeyboardTapActive());
    const geometryObserver = new ResizeObserver(fitMatches);

    const autocompleteListId = `${input.id}-autocomplete-list`;
    input.setAttribute("role", "combobox");
    input.setAttribute("aria-autocomplete", "list");
    input.setAttribute("aria-controls", autocompleteListId);
    input.setAttribute("aria-expanded", "false");

    function closeAllLists(): void {
        geometryObserver.disconnect();
        const list = document.getElementById(autocompleteListId);
        if (list) dismissAthleteMatches(list);
        input.closest(".play-athlete-panel")?.classList.remove("athlete-search-open");
        activeOption = null;
        input.setAttribute("aria-expanded", "false");
        input.removeAttribute("aria-activedescendant");
    }

    function dismissAthleteMatches(list: HTMLElement): void {
        // The closed list leaves the accessibility tree and stops taking input
        // at once; only its picture fades out.
        list.removeAttribute("id");
        list.removeAttribute("role");
        list.setAttribute("aria-hidden", "true");
        list.inert = true;
        list.classList.add("autocomplete-items--leaving");
        list.querySelectorAll("[id], [role]").forEach(item => {
            item.removeAttribute("id");
            item.removeAttribute("role");
        });
        const exit = animateAthleteSearch(list, [
                { opacity: 1, transform: "none" },
                { opacity: 0, transform: "translateY(-4px)" }
            ], { duration: SEARCH_EXIT_MS, easing: SEARCH_EASE_EXIT, fill: "forwards" });
        if (!exit) {
            list.remove();
            return;
        }
        exit.finished.catch(() => {}).finally(() => list.remove());
    }

    function getMatchOptions(list: HTMLElement | null): HTMLDivElement[] {
        return list ? Array.from(list.querySelectorAll<HTMLDivElement>(":scope > [role=option]")) : [];
    }

    function positionAthleteMatches(makeRoom = false): void {
        const list = document.getElementById(autocompleteListId);
        const parent = input.parentElement;
        if (!list || !parent) return;

        const active = activeOption && window.lwcVisibleOption?.(list);
        const viewport = window.visualViewport;
        const gap = 8;
        const visibleTop = (viewport?.offsetTop ?? 0) + gap;
        let visibleBottom = (viewport?.offsetTop ?? 0) + (viewport?.height ?? innerHeight) - gap;
        const dock = document.querySelector(".flow-action-stack--docked")?.getBoundingClientRect();
        if (dock && dock.height > 0 && dock.bottom > visibleTop && dock.top < visibleBottom) {
            visibleBottom = dock.top - gap;
        }

        let inputBox = input.getBoundingClientRect();
        if (makeRoom && document.activeElement === input && (inputBox.bottom > visibleBottom || inputBox.top < visibleTop)) {
            const top = inputBox.top < visibleTop ? inputBox.top - visibleTop : inputBox.bottom - visibleBottom + gap;
            window.scrollBy({ top, behavior: "instant" });
            inputBox = input.getBoundingClientRect();
        }
        // Expanding the list to measure it can reset scrollTop before it shrinks again.
        const preferredHeight = Math.min(parseFloat(getComputedStyle(list).maxHeight) || Infinity,
            list.scrollHeight + list.offsetHeight - list.clientHeight);
        const desiredHeight = Math.min(preferredHeight,
            Math.max(0, visibleBottom - visibleTop - inputBox.height - gap));
        const headerBottom = document.querySelector("header")?.getBoundingClientRect().bottom ?? 0;
        const currentAbove = Math.max(0, inputBox.top - Math.max(visibleTop, headerBottom + gap) - gap);
        const currentBelow = Math.max(0, visibleBottom - inputBox.bottom - gap);
        if (makeRoom && document.activeElement === input && Math.max(currentAbove, currentBelow) + 1 < desiredHeight) {
            // Keep the preferred result space when the viewport can provide it,
            // rather than settling for a sliver above or below the field.
            const clearance = Math.min(desiredHeight - currentBelow, inputBox.top - visibleTop);
            if (clearance > 1) {
                window.scrollBy({ top: Math.ceil(clearance), behavior: "instant" });
                inputBox = input.getBoundingClientRect();
            }
        }
        const settledHeaderBottom = document.querySelector("header")?.getBoundingClientRect().bottom ?? 0;
        const listTop = Math.max(visibleTop, settledHeaderBottom + gap);
        const parentBox = parent.getBoundingClientRect();
        const above = Math.max(0, inputBox.top - listTop - gap);
        const below = Math.max(0, visibleBottom - inputBox.bottom - gap);
        const openAbove = below < preferredHeight && above > below;
        const room = openAbove ? above : below;
        const inputTop = inputBox.top - parentBox.top - parent.clientTop + parent.scrollTop;
        const bottom = openAbove ? parent.clientHeight - inputTop + gap + "px" : "auto";
        list.style.height = room < preferredHeight ? room + "px" : "";
        list.style.top = openAbove ? "auto" : inputTop + inputBox.height + gap + "px";
        list.style.bottom = bottom;
        if (active) window.lwcKeepPanelFocusVisible?.(list, active);
    }

    function activateOption(item: HTMLDivElement, scrollIntoView: boolean): void {
        if (activeOption === item) return;
        if (activeOption) {
            activeOption.classList.remove("autocomplete-active");
            activeOption.setAttribute("aria-selected", "false");
        }
        activeOption = item;
        item.classList.add("autocomplete-active");
        item.setAttribute("aria-selected", "true");
        input.setAttribute("aria-activedescendant", item.id);
        if (scrollIntoView && item.parentElement) {
            // The reader may have scrolled away from the field. A new key
            // selection can request space for a wrapped option again.
            const list = item.parentElement;
            if (item.offsetHeight > list.clientHeight) fitMatches();
            window.lwcKeepPanelFocusVisible?.(list, item);
        }
    }

    function clearCurrentAthleteSelectionIfInputChanged(value: string): void {
        if (!currentAthlete || isAthleteInputValue(currentAthlete, value)) return;

        currentAthlete = null;
        confirmButton.disabled = true;
        resetAthletePreview({ titleElement, frameElement, defaultTitle });
    }

    function exactAthleteMatches(value: string): PlayAthlete[] {
        const query = normalizeAthleteSearch(value.trim());
        if (!query) return [];
        return athletes.filter(athlete =>
            normalizeAthleteSearch(getAthleteCanonicalName(athlete)) === query
            || normalizeAthleteSearch(getAthleteDisplayName(athlete)) === query);
    }

    function renderSelectedAthletePreview(
        athlete: PlayAthlete,
        selectionOptions: AthleteSelectionRenderOptions = {}
    ): Promise<HTMLImageElement | void> {
        clearSearchFeedback();
        const displayName = getAthleteDisplayName(athlete);
        input.value = displayName;
        titleElement.textContent = displayName;
        const image = createAthletePictureImage(`${displayName} headshot`);
        const pictureReady = selectionOptions.transition === false
            ? replaceAthletePictureImmediately(frameElement, image, getAthletePictureImageSrc(athlete))
            : transitionAthletePicture(frameElement, image, getAthletePictureImageSrc(athlete));

        confirmButton.disabled = false;
        currentAthlete = athlete;
        return pictureReady;
    }

    function selectAthlete(
        athlete: PlayAthlete,
        selectionOptions: AthleteSelectionRenderOptions = {}
    ): void {
        closeAllLists();
        renderSelectedAthletePreview(athlete, selectionOptions.transition === undefined ? { transition: true } : selectionOptions);
        if (typeof options.onAthleteSelected === "function") {
            options.onAthleteSelected(athlete, api);
        }
    }

    function getSavedAthlete(): PlayAthlete | null {
        // Count names across the whole directory, including disqualifications.
        return athleteAutocompleteReady ? window.resolveRememberedAthlete(directory) : null;
    }

    function clearStoredPreview(): void {
        currentAthlete = null;
        input.value = "";
        titleElement.textContent = defaultTitle;
        confirmButton.disabled = true;
        nextPictureTransitionToken(frameElement);
        pictureReadyPromises.delete(frameElement);
        frameElement.replaceChildren(createDefaultAthletePicture());
    }

    function hydrateStoredAthleteSelection(fromTitle = false): boolean {
        const stored = getStoredSelectedAthlete();
        let athlete = currentAthlete || stored;
        if (fromTitle) {
            // Don't carry an unconfirmed preview or another tab's old selection
            // from the title into the picker.
            const saved = getSavedSelectedAthleteName();
            athlete = athleteAutocompleteReady ? getSavedAthlete()
                : stored && stored.Name === saved ? stored : null;
            pendingPreview = athleteAutocompleteReady ? null : athlete;
            if (!athlete && currentAthlete) clearStoredPreview();
        }
        if (!athlete) return false;
        renderSelectedAthletePreview(athlete, { transition: false });
        return true;
    }

    // A directory response can land while the system's candidate list is
    // open. Reconcile the cached profile only after the edit is settled.
    function reconcilePreview(): void {
        if (composing || !athleteAutocompleteReady || !pendingPreview) return;
        const preview = pendingPreview;
        pendingPreview = null;
        if (currentAthlete !== preview) return;
        const match = getSavedAthlete();
        if (match?.Name !== preview.Name) clearStoredPreview();
        else if (getAthleteDisplayName(match) !== getAthleteDisplayName(preview)
            || getAthletePictureImageSrc(match) !== getAthletePictureImageSrc(preview)) {
            renderSelectedAthletePreview(match, { transition: false });
        } else currentAthlete = match;
    }

    function clearSearchFeedback(): void {
        if (!errorElement.classList.contains("athlete-search-empty")) return;
        errorElement.replaceChildren();
        errorElement.classList.remove("athlete-search-empty");
    }

    function updateMatchDetails(item: HTMLDivElement, athlete: PlayAthlete): void {
        const waiting = athlete === waitingAthlete;
        const canonical = item.querySelector(".athlete-option-canonical")?.textContent;
        const flag = window.LwcFlags?.getCanonicalFlagName(athlete.Flag) || "";
        const division = typeof athlete.Division === "string" ? athlete.Division.trim() : "";
        item.setAttribute("aria-label", [getAthleteDisplayName(athlete), canonical, flag, division, waiting && "Application review"].filter(Boolean).join(", "));

        const meta = document.createElement("span");
        meta.className = "athlete-option-meta";
        meta.setAttribute("aria-hidden", "true");
        if (flag && window.LwcFlags) meta.innerHTML = window.LwcFlags.renderFlagTile(flag);
        const glyphClass = divisionIcons.get(division.toLowerCase());
        if (glyphClass) {
            const glyph = document.createElement("i");
            glyph.className = `fas ${glyphClass} athlete-option-division`;
            meta.append(glyph);
        }
        if (waiting) {
            item.classList.add("athlete-option--waiting");
            const wait = document.createElement("i");
            wait.className = "fas fa-hourglass-half athlete-option-wait";
            meta.append(wait);
        }
        item.querySelector(".athlete-option-meta")?.remove();
        if (meta.childElementCount) item.append(meta);
    }

    function refreshAthleteFlags(): void {
        const list = document.getElementById(autocompleteListId);
        if (!list || !window.LwcFlags) return;
        // The roster can win the race with the flag module. Keep each option
        // and its keyboard selection while completing its label and icons.
        for (const item of getMatchOptions(list)) {
            const athlete = optionAthletes.get(item);
            if (athlete?.Flag) updateMatchDetails(item, athlete);
        }
        fitMatches();
    }

    function createAthleteMatch(athlete: PlayAthlete): HTMLDivElement {
        const item = document.createElement("div");
        item.className = "athlete-option";
        item.setAttribute("role", "option");
        item.setAttribute("aria-selected", "false");
        const name = document.createElement("span");
        name.className = "athlete-option-name";
        item.append(createAthleteOptionThumb(athlete), name);
        optionAthletes.set(item, athlete);
        const waiting = athlete === waitingAthlete;
        if (!waiting) item.dataset.value = athlete.Name;
        if (!waiting && typeof athlete.ProfilePic === "string") item.dataset.profilePic = athlete.ProfilePic;

        const displayName = getAthleteDisplayName(athlete);
        const canonicalName = getAthleteCanonicalName(athlete);
        const showCanonical = sharedDisplayNames.has(normalizeAthleteSearch(displayName)) && canonicalName !== displayName;
        if (showCanonical) {
            const alias = document.createElement("small");
            alias.className = "athlete-option-canonical";
            alias.textContent = canonicalName;
            const names = document.createElement("span");
            names.className = "athlete-option-names";
            name.replaceWith(names);
            names.append(name, alias);
        }
        updateMatchDetails(item, athlete);

        item.addEventListener("pointermove", event => {
            if (event.pointerType !== "touch" && item.hasAttribute("role")) activateOption(item, false);
        });
        item.addEventListener("mousedown", event => event.preventDefault());
        item.addEventListener("click", () => {
            if (!item.hasAttribute("role")) return;
            // Not on the list yet: their own name opens their review.
            if (waiting) {
                if (athlete === waitingAthlete && window.LwcApplicationWait?.read()) window.location.assign(window.LwcApplicationWait.href);
                return;
            }
            selectAthlete(athlete);
            if (options.focusConfirmAfterSelection !== false) focusWithoutScrolling(confirmButton);
        });
        return item;
    }

    function renderAthleteMatches(): boolean {
        if (composing) return false;
        const query = normalizeAthleteSearch(input.value.trim());
        const terms = query.split(/\s+/).filter(term => term);
        clearCurrentAthleteSelectionIfInputChanged(input.value);

        const existingList = document.getElementById(autocompleteListId);
        const closeMatches = (): false => {
            clearSearchFeedback();
            closeAllLists();
            return false;
        };
        if (!athleteAutocompleteReady) return closeMatches();
        if (currentAthlete && isAthleteInputValue(currentAthlete, input.value)) return closeMatches();
        if (!terms.length) return closeMatches();

        // A full name must still be offered if five partial matches came first.
        const ordinary = searchDirectory.filter(person => terms.every(person.matches));
        const exact = (person: typeof ordinary[number]) => person.canonical === query || person.display === query;
        const matches = ordinary.filter(exact).concat(ordinary.filter(person => !exact(person)))
            .slice(0, maxItems).map(person => person.athlete);
        const wait = window.LwcApplicationWait?.matches(input.value);
        if (wait) {
            waitingAthlete ??= { Name: wait.name, Flag: wait.flag, ...(wait.portrait ? { ProfilePic: wait.portrait } : {}) };
            matches.unshift(waitingAthlete);
            if (matches.length > maxItems) matches.pop();
        }
        const similarWords = new Map<PlayAthlete, readonly string[]>();
        if (!matches.length) {
            const similar = window.findSimilarNames?.(query, searchDirectory) ?? [];
            for (const { index, words } of similar.slice(0, maxItems)) {
                const person = searchDirectory[index];
                if (!person) continue;
                matches.push(person.athlete);
                similarWords.set(person.athlete, words);
            }
        }

        if (matches.length === 0) {
            closeAllLists();
            if (!errorElement.classList.contains("athlete-search-empty")) {
                errorElement.classList.add("athlete-search-empty");
                errorElement.setAttribute("role", "status");
                errorElement.textContent = "No matching athlete.";
            }
            return false;
        }

        clearSearchFeedback();

        // Reuse matching options in their final positions. Moving an active
        // option through another row can change which athlete a tap selects.
        const animate = searchMotionAllowed();
        activeOption = null;
        input.removeAttribute("aria-activedescendant");
        const list = existingList || document.createElement("div");
        list.style.height = "";
        const isNewList = !existingList;
        if (isNewList) {
            list.setAttribute("id", autocompleteListId);
            list.className = "autocomplete-items athlete-suggestions";
            list.setAttribute("role", "listbox");
            list.setAttribute("aria-label", "Athlete suggestions");
            input.parentNode?.appendChild(list);
        }

        const previous = new Map<PlayAthlete, HTMLDivElement>();
        const previousBoxes = new Map<HTMLDivElement, { top: number; left: number; width: number; height: number }>();
        const previousItems = getMatchOptions(list);
        previousItems.forEach(item => item.getAnimations?.().forEach(animation => animation.cancel()));
        previousItems.forEach(item => {
            const athlete = optionAthletes.get(item);
            if (athlete) previous.set(athlete, item);
            if (animate) {
                previousBoxes.set(item, { top: item.offsetTop, left: item.offsetLeft, width: item.offsetWidth, height: item.offsetHeight });
            }
        });
        list.querySelectorAll(".autocomplete-item--leaving").forEach(item => item.remove());

        const ordered = matches.map((athlete, index) => {
            const item = previous.get(athlete) || createAthleteMatch(athlete);
            previous.delete(athlete);
            item.id = `${autocompleteListId}-option-${index}`;
            item.classList.remove("autocomplete-active");
            item.setAttribute("aria-selected", "false");
            const name = item.querySelector<HTMLElement>(".athlete-option-name");
            const highlights = similarWords.get(athlete) ?? terms;
            const key = highlights.join(" ");
            if (name && name.dataset.highlights !== key) {
                name.replaceChildren();
                appendHighlightedText(name, getAthleteDisplayName(athlete), highlights);
                name.dataset.highlights = key;
            }
            return item;
        });

        const leaving = Array.from(previous.values());
        // Only current options determine the popup's size and sibling spacing.
        // Departing rows may animate inside that content, never extend its scroll area.
        leaving.forEach(item => item.remove());
        ordered.forEach((item, index) => {
            const atIndex = list.children[index];
            if (item !== atIndex) list.insertBefore(item, atIndex ?? null);
        });
        input.setAttribute("aria-expanded", "true");
        input.closest(".play-athlete-panel")?.classList.add("athlete-search-open");
        fitMatches();
        const contentTop = ordered[0]?.offsetTop ?? 0;
        const last = ordered.at(-1);
        const contentBottom = last ? last.offsetTop + last.offsetHeight : contentTop;
        const listWidth = list.clientWidth;
        leaving.forEach(item => {
            item.removeAttribute("role");
            item.removeAttribute("id");
            item.removeAttribute("aria-selected");
            item.setAttribute("aria-hidden", "true");
            item.inert = true;
            const box = previousBoxes.get(item);
            if (!animate || !box || box.top < contentTop || box.top + box.height > contentBottom
                || box.left + box.width > listWidth) return;
            item.classList.add("autocomplete-item--leaving");
            item.style.top = `${box.top}px`;
            item.style.left = `${box.left}px`;
            item.style.width = `${box.width}px`;
            list.appendChild(item);
            const exit = animateAthleteSearch(item, [
                { opacity: 1, transform: "none" },
                { opacity: 0, transform: "translateX(-10px) scale(0.98)" }
            ], { duration: SEARCH_EXIT_MS, easing: SEARCH_EASE_EXIT, fill: "forwards" });
            if (exit) exit.finished.catch(() => {}).finally(() => item.remove());
            else item.remove();
        });

        if (animate && !isNewList) {
            ordered.forEach(item => {
                if (!previousBoxes.has(item)) animateAthleteSearch(item, [
                    { opacity: 0 }, { opacity: 1 }
                ], { duration: SEARCH_ENTER_MS, easing: SEARCH_EASE_ENTER });
            });
        }

        geometryObserver.observe(input);
        geometryObserver.observe(input.parentElement || input);
        const panel = input.closest(".play-athlete-panel");
        if (panel) geometryObserver.observe(panel);
        const visual = panel?.querySelector(".play-athlete-visual");
        if (visual) geometryObserver.observe(visual);
        document.querySelectorAll(".flow-action-stack, .flow-action-dock-placeholder").forEach(element => {
            geometryObserver.observe(element);
        });
        return true;
    }

    function renderAthleteLoadError(): void {
        closeAllLists();
        clearSearchFeedback();
        errorElement.replaceChildren();
        errorElement.setAttribute("role", "alert");

        const message = document.createElement("span");
        message.textContent = "Athlete list could not load. Check your connection and try again.";

        const retryButton = document.createElement("button");
        retryButton.type = "button";
        retryButton.className = "athlete-load-retry";
        retryButton.textContent = "Retry";
        retryButton.addEventListener("click", () => {
            retryAthleteLoad();
            input.focus({ preventScroll: true });
        });

        errorElement.append(message, retryButton);
    }

    function loadAthletes(loadOptions: AthleteSelectionLoadOptions = {}): Promise<PlayAthlete[]> {
        if (!loadOptions.preload) restoreSavedSelection = true;
        if (athleteAutocompleteReady) return Promise.resolve(athletes);
        if (athleteLoadPromise) return athleteLoadPromise;
        errorElement.replaceChildren();
        errorElement.setAttribute("role", "status");
        const controller = new AbortController();
        athleteLoadController = controller;
        // Keep the deadline through the snapshot body, including a partial JSON response.
        let timedOut = false;
        const deadline = window.setTimeout(() => {
            timedOut = true;
            controller.abort();
        }, 30_000);
        const request = fetch(athleteApiPath, { signal: controller.signal })
            .then(response => response.ok ? response.json() : Promise.reject(new Error("Athlete list request failed")))
            .finally(() => {
                // The network deadline ends with the body, even if a finger is
                // still down where the suggestions or retry button will appear.
                window.clearTimeout(deadline);
                return window.LwcTouch?.waitForPress?.();
            })
            .then((data: unknown) => {
                if (controller.signal.aborted) return athletes;
                if (!Array.isArray(data) || !data.every(isDirectoryAthlete)) {
                    throw new Error("Athlete list response was invalid");
                }

                directory = data;
                window.LwcResultWait?.reconcile(directory);
                athletes = directory.filter(athlete => !athlete.Disqualification);
                searchDirectory = athletes.map(searchEntry);
                window.LwcApplicationWait?.reconcile(directory);
                const seen = new Set<string>();
                for (const athlete of athletes) {
                    const name = normalizeAthleteSearch(getAthleteDisplayName(athlete));
                    if (seen.has(name)) sharedDisplayNames.add(name);
                    seen.add(name);
                }
                athleteAutocompleteReady = true;
                if (restoreSavedSelection && !currentAthlete && !hasUserEditedInput) {
                    const match = getSavedAthlete();
                    if (match) selectAthlete(match, { transition: loadOptions.savedSelectionTransition !== false });
                }
                reconcilePreview();

                if (!currentAthlete && document.activeElement === input) {
                    renderAthleteMatches();
                }

                options.onDirectoryLoaded?.(athletes);
                return athletes;
            })
            .catch((error: unknown) => {
                // Only our own page-lifecycle cancellation is quiet. Transport
                // and data errors on the active page still expose Retry.
                if (controller.signal.aborted && !timedOut) return athletes;
                console.error("Error fetching athletes:", error);
                renderAthleteLoadError();
                throw error;
            })
            .finally(() => {
                if (athleteLoadPromise === request) athleteLoadPromise = null;
                if (athleteLoadController === controller) athleteLoadController = null;
            });
        athleteLoadPromise = request;
        return athleteLoadPromise;
    }

    function retryAthleteLoad(): void {
        if (!athleteAutocompleteReady) {
            loadAthletes().catch(() => {});
        }
    }

    function bind(): AthleteSelectionController {
        if (isBound) return api;
        isBound = true;
        window.addEventListener('pagehide', () => {
            finishComposition();
            resumeAthleteLoad = athleteLoadController !== null;
            athleteLoadController?.abort();
            closeAllLists();
        });
        window.addEventListener('pageshow', event => {
            if (!event.persisted || !resumeAthleteLoad) return;
            resumeAthleteLoad = false;
            if (athleteLoadPromise) void athleteLoadPromise.then(retryAthleteLoad, retryAthleteLoad);
            else retryAthleteLoad();
        });

        input.addEventListener("focus", () => {
            retryAthleteLoad();
            if (athleteAutocompleteReady) renderAthleteMatches();
        });
        function startComposition(): void {
            if (composing) return;
            composing = true;
            hasUserEditedInput = true;
            confirmButton.disabled = true;
            clearSearchFeedback();
            closeAllLists();
        }
        function finishComposition(): void {
            if (!composing) return;
            composing = false;
            clearCurrentAthleteSelectionIfInputChanged(input.value);
            reconcilePreview();
            confirmButton.disabled = !currentAthlete;
        }
        input.addEventListener("compositionstart", startComposition);
        input.addEventListener("blur", () => {
            finishComposition();
            closeAllLists();
        });
        function updateSearch(event: Event): void {
            if (event.type === "compositionend") finishComposition();
            if (event instanceof InputEvent && event.isComposing) startComposition();
            if (composing) return;
            hasUserEditedInput = true;
            retryAthleteLoad();
            if (document.activeElement === input || event.type === "input") renderAthleteMatches();
        }
        input.addEventListener("input", updateSearch);
        input.addEventListener("compositionend", updateSearch);

        input.addEventListener("keydown", event => {
            if (composing || event.isComposing || event.keyCode === 229) return;
            if ((event.key === "ArrowDown" || event.key === "ArrowUp")
                && !document.getElementById(autocompleteListId) && athleteAutocompleteReady) {
                renderAthleteMatches();
            }
            const listElement = document.getElementById(autocompleteListId);
            const list = listElement ? getMatchOptions(listElement) : null;
            if (event.key === "ArrowDown" || event.key === "ArrowUp") {
                event.preventDefault();
                if (!list?.length) return;
                const index = activeOption ? list.indexOf(activeOption) : -1;
                const next = event.key === "ArrowDown" ? (index + 1) % list.length
                    : (index <= 0 ? list.length : index) - 1;
                const item = list[next];
                if (item) activateOption(item, true);
            } else if (event.key === "Enter") {
                event.preventDefault();
                if (activeOption) {
                    activeOption.click();
                    return;
                }

                const exact = exactAthleteMatches(input.value);
                if (window.LwcApplicationWait?.matches(input.value, true)) {
                    // With a namesake, require an explicit tap or arrow choice.
                    if (!exact.length) listElement?.querySelector<HTMLElement>(".athlete-option--waiting[role=option]")?.click();
                    return;
                }
                const uniqueMatch = exact[0];
                if (exact.length === 1 && uniqueMatch) {
                    selectAthlete(uniqueMatch);
                    if (options.focusConfirmAfterSelection !== false) {
                        focusWithoutScrolling(confirmButton);
                    }
                }
            } else if (event.key === "Escape") {
                if (listElement) event.preventDefault();
                closeAllLists();
            } else if (event.key === "Tab") {
                closeAllLists();
            }
        });

        document.addEventListener("click", event => {
            // Retry removes its button before the click bubbles here. Use the
            // original path so a fast response doesn't close its own matches.
            if (autocompleteRootSelector && event.composedPath().some(
                node => node instanceof Element && node.matches(autocompleteRootSelector))) return;
            closeAllLists();
        });
        window.addEventListener("lwc-application-wait-change", () => {
            waitingAthlete = undefined;
            if (document.getElementById(autocompleteListId) || document.activeElement === input) renderAthleteMatches();
        });
        // Make room when results or the keyboard change. During a scroll,
        // only fit the list to the space the reader has left available.
        window.addEventListener("resize", fitMatches);
        window.addEventListener("scroll", event => {
            if (event.target !== document.getElementById(autocompleteListId)) positionAthleteMatches();
        }, true);
        window.visualViewport?.addEventListener("resize", fitMatches);
        window.visualViewport?.addEventListener("scroll", () => positionAthleteMatches());

        return api;
    }

    function start(startOptions: AthleteSelectionStartOptions = {}): AthleteSelectionController {
        bind();
        if (startOptions.hydrate !== false) {
            hydrateStoredAthleteSelection();
        }
        if (startOptions.load !== false) {
            loadAthletes().catch(() => {});
        }
        return api;
    }

    function setCurrentAthlete(athlete: PlayAthlete | null): void {
        currentAthlete = athlete;
    }

    const api: AthleteSelectionController = {
        bind,
        start,
        loadAthletes,
        retryAthleteLoad,
        refreshAthleteFlags,
        hydrateStoredAthleteSelection,
        hasPendingSavedSelection: () => Boolean(getSavedSelectedAthleteName()) && !currentAthlete,
        getSavedAthlete,
        getCurrentAthlete: () => currentAthlete,
        getPreviewReady: () => waitForAthletePictureFrameReady(frameElement),
        setCurrentAthlete,
        selectAthlete,
        closeAllLists
    };

    return api;
}

function serializePendingPaymentOffer(offer: unknown): string | null {
    if (!isUsablePaymentOffer(offer)) return null;

    try {
        const serializedOffer = JSON.stringify(offer);
        return typeof serializedOffer === "string" && serializedOffer
            ? serializedOffer
            : null;
    } catch (_) {
        return null;
    }
}

function isUsablePaymentOffer(paymentOffer: unknown): paymentOffer is PendingPaymentOffer {
    if (!paymentOffer || typeof paymentOffer !== "object" || Array.isArray(paymentOffer)) return false;
    if (!("source" in paymentOffer)
        || !("offerType" in paymentOffer)
        || !("currency" in paymentOffer)
        || !("amountUsd" in paymentOffer)) {
        return false;
    }

    return typeof paymentOffer.source === "string"
        && paymentOffer.source.trim().length > 0
        && typeof paymentOffer.offerType === "string"
        && paymentOffer.offerType.trim().length > 0
        && typeof paymentOffer.currency === "string"
        && paymentOffer.currency.trim().length > 0
        && typeof paymentOffer.amountUsd === "number"
        && Number.isFinite(paymentOffer.amountUsd)
        && paymentOffer.amountUsd >= 0;
}

function preserveAppliedDiscountMetadata(offer: PendingPaymentOffer, result: DiscountBreakdown | null): PendingPaymentOffer | null {
    const adjustedOffer: PendingPaymentOffer = {
        ...offer,
        perfectGuessDiscount: Boolean(
            result
            && Array.isArray(result.components)
            && result.components.some(component => component && component.kind === "perfectGuess")
        )
    };
    const hasDiscountCode = result
        && Array.isArray(result.components)
        && result.components.some(component => component && component.kind === "discountCode");
    if (!hasDiscountCode || !window.addActiveDiscountMetadataToPaymentOffer) return adjustedOffer;

    try {
        const offerWithDiscount = window.addActiveDiscountMetadataToPaymentOffer(adjustedOffer);
        return isUsablePaymentOffer(offerWithDiscount) ? offerWithDiscount : null;
    } catch (_) {
        return null;
    }
}

function notifyPaymentPreparationFailure(retryButton?: HTMLButtonElement | null): void {
    const message = "Payment details could not be prepared. Refresh the page and try again.";
    const alertPromise = typeof window.customAlert === "function"
        ? window.customAlert(message)
        : Promise.resolve(window.alert(message));
    alertPromise?.then?.(() => retryButton?.focus());
}

function notifyPaymentStorageFailure(retryButton?: HTMLButtonElement | null): void {
    const message = "Payment details could not be saved. Enable browser storage and try again.";
    const alertPromise = typeof window.customAlert === "function"
        ? window.customAlert(message)
        : Promise.resolve(window.alert(message));
    alertPromise?.then?.(() => retryButton?.focus());
}

function setPendingPaymentOffer(offer: unknown, retryButton?: HTMLButtonElement | null): boolean {
    if (!isUsablePaymentOffer(offer)) {
        notifyPaymentPreparationFailure(retryButton);
        return false;
    }

    let effectiveOffer: unknown = offer;
    try {
        effectiveOffer = window.applyPaymentAdjustmentsToPaymentOffer
            ? window.applyPaymentAdjustmentsToPaymentOffer(offer)
            : window.applyFreePassToPaymentOffer
                ? window.applyFreePassToPaymentOffer(offer)
                : offer;
    } catch (_) {
        notifyPaymentPreparationFailure(retryButton);
        return false;
    }

    const serializedOffer = serializePendingPaymentOffer(effectiveOffer);
    if (!serializedOffer) {
        notifyPaymentPreparationFailure(retryButton);
        return false;
    }

    if (setSessionItem(PENDING_PAYMENT_OFFER_KEY, serializedOffer)) return true;

    notifyPaymentStorageFailure(retryButton);
    return false;
}

function clearPendingPaymentOffer(): void {
    removeSessionItem(PENDING_PAYMENT_OFFER_KEY);
}

function createPriceHtmlFallback(result: DiscountBreakdown): string {
    const oldText = `$${result.basePriceUsd}`;
    if (result.finalPriceUsd < result.basePriceUsd) {
        return `<span class="pro-old-price">${oldText}</span> <span class="pro-new-price">${result.finalPriceText}</span>`;
    }
    return `<span class="pro-new-price">${oldText}</span>`;
}

function createDashboardButton(
    label: string,
    className: string,
    href: string,
    beforeNavigate?: (button: HTMLButtonElement) => boolean | void
): HTMLButtonElement {
    const button = document.createElement("button");
    button.type = "button";
    button.className = className;
    button.dataset.dashboardDestination = new URL(href, window.location.href).pathname;
    button.innerHTML = label;
    button.addEventListener("click", () => {
        if (typeof beforeNavigate === "function" && beforeNavigate(button) === false) return;
        window.location.href = href;
    });
    return button;
}

function createGoProDiscountSummary(result: DiscountBreakdown): HTMLDivElement | null {
    if (!window.proDiscounts || typeof window.proDiscounts.buildDiscountBreakdown !== "function") {
        return null;
    }
    const wrapper = document.createElement("div");
    wrapper.className = "pro-discount-box";

    const breakdownLine = document.createElement("p");
    breakdownLine.className = "pro-discount-breakdown";
    if (Array.isArray(result.components) && result.components.some(component => component && component.isBadge)) {
        breakdownLine.classList.add("pro-discount-breakdown--with-badges");
    }
    if (typeof window.proDiscounts.createBreakdownHtml === "function") {
        breakdownLine.innerHTML = window.proDiscounts.createBreakdownHtml(result);
    } else {
        breakdownLine.textContent = window.proDiscounts.createBreakdownText(result);
    }

    wrapper.appendChild(breakdownLine);
    return wrapper;
}

function renderAthleteDashboardHeader(
    athlete: PlayAthlete,
    { titleElement, frameElement, deferPortrait }: AthletePictureTargets & { deferPortrait?: boolean }
): Promise<HTMLImageElement | void> {
    const athleteDisplayName = getAthleteDisplayName(athlete);
    const card = frameElement.closest<HTMLElement>('.play-dashboard-card');
    if (card) {
        card.dataset.athlete = getAthleteCanonicalName(athlete);
        window.LwcResultWait?.menu();
    }
    if (titleElement.textContent !== athleteDisplayName) titleElement.textContent = athleteDisplayName;
    // The confirmed name is ready. A stalled image must not hold the commands
    // behind a loading screen. The frame ignores superseded portrait loads.
    const portrait = renderAthletePicture(frameElement, athlete, `${athleteDisplayName} headshot`);
    return deferPortrait ? Promise.resolve() : portrait;
}

function refreshFlowActionDock(): void {
    const dock = window.LwcFlowActionDock;
    if (typeof dock?.refreshNow === "function") {
        dock.refreshNow();
        return;
    }

    dock?.refresh?.();
}

const dashboardCommandKeys = new WeakMap<HTMLElement, string>();

// Back for a retest, an athlete takes the same list to the lab as a newcomer
// on /join, for the track they compete in. The Pro list covers both clocks.
function renderDashboardLab(isPro: boolean): void {
    const slot = document.getElementById("athleteDashboardLab");
    const card = isPro ? ".play-join-card--pro" : ".play-join-card:not(.play-join-card--pro)";
    const source = document.querySelector<HTMLElement>(`#joinTrackPanel ${card} .play-join-biomarkers`);
    if (!slot || !source) return;
    const track = isPro ? "pro" : "amateur";
    if (slot.dataset.track === track && slot.childElementCount) return;
    const block = source.cloneNode(true) as HTMLElement;
    block.querySelector("details")?.removeAttribute("open");
    block.querySelectorAll(".is-twin-lit").forEach(item => item.classList.remove("is-twin-lit"));
    const share = block.querySelector<HTMLElement>(".play-join-biomarkers-share");
    if (share) {
        const count = block.querySelector("summary")?.textContent?.trim() ?? "";
        const names = Array.from(block.querySelectorAll("li"), item => item.textContent?.trim() ?? "");
        share.dataset.shareTitle = count;
        share.dataset.shareText = [count, "", ...names].join("\n");
        share.setAttribute("aria-expanded", "false");
    }
    slot.dataset.track = track;
    slot.classList.toggle("play-dashboard-lab--pro", isPro);
    slot.replaceChildren(block);
    slot.hidden = false;
}

function renderDashboardActions(
    athlete: PlayAthlete,
    options: AthleteDashboardActionsOptions
): Promise<void> {
    const dynamicActions = options.dynamicActionsElement;
    const discountElement = options.discountElement;
    const ready = Promise.resolve(window.modulesReady || undefined).catch(() => {});

    return ready.then(() => {
        const isDemoPro = Boolean(options.demoPro);
        const isPro = isDemoPro || (window.isAthletePro ? window.isAthletePro(athlete) : false);
        const canUpdateBoth = isPro || !!document.querySelector('[data-pro-phase="closed"]');
        const goProDiscountResult = !isPro && typeof window.proDiscounts?.buildDiscountBreakdown === "function"
            ? window.proDiscounts.buildDiscountBreakdown(athlete, { isOnLeaderboard: true })
            : null;
        renderDashboardLab(isPro);
        const freePass = !isPro && window.hasFreePass?.();
        // Back and reopen usually keep the same commands. Recheck the offer,
        // excluding the full athlete record repeated in each badge component.
        const key = JSON.stringify([athlete?.Name, canUpdateBoth, freePass, goProDiscountResult?.finalPriceUsd,
            goProDiscountResult?.components?.map(({ athlete: _, ...component }) => component)]);
        if (dynamicActions.childElementCount && dashboardCommandKeys.get(dynamicActions) === key) return;

        const challengeButton = createDashboardButton(
            "<span class=\"dashboard-action-label flow-action__label\">Longevitymaxxing</span><i class=\"fas fa-calendar-check\" aria-hidden=\"true\"></i>",
            "option-button grey flow-action flow-action--secondary",
            "/longevitymaxxing",
            () => clearPendingPaymentOffer()
        );

        if (canUpdateBoth) {
            const phenoButton = createDashboardButton(
                "<span class=\"dashboard-action-label flow-action__label\">Update Pheno&nbsp;Age</span><i class=\"fas fa-rocket\" aria-hidden=\"true\"></i>",
                "option-button grey flow-action flow-action--secondary",
                "/pheno-age?update=1",
                () => clearPendingPaymentOffer()
            );
            const bortzButton = createDashboardButton(
                "<span class=\"dashboard-action-label flow-action__label\">Update Bortz&nbsp;Age</span><i class=\"fas fa-rocket\" aria-hidden=\"true\"></i>",
                "option-button grey flow-action flow-action--secondary",
                "/bortz-age?update=1",
                () => clearPendingPaymentOffer()
            );
            dynamicActions.replaceChildren(challengeButton, phenoButton, bortzButton);
            discountElement?.replaceChildren();
            dashboardCommandKeys.set(dynamicActions, key);
            refreshFlowActionDock();
            return;
        }

        const submitButton = createDashboardButton(
            "<span class=\"dashboard-action-label flow-action__label\">Submit new results</span><i class=\"fas fa-rocket\" aria-hidden=\"true\"></i>",
            "option-button grey flow-action flow-action--secondary",
            "/pheno-age?update=1",
            () => clearPendingPaymentOffer()
        );
        const goProPriceHtml = freePass
            ? "<span class=\"pro-new-price\">free</span>"
            : goProDiscountResult
                ? (typeof window.proDiscounts.createPriceHtml === "function" ? window.proDiscounts.createPriceHtml(goProDiscountResult) : createPriceHtmlFallback(goProDiscountResult))
                : null;
        const goProButton = createDashboardButton(
            goProPriceHtml
                ? `<span class="dashboard-action-label flow-action__label">Go pro for&nbsp;${goProPriceHtml}</span><i class="fas fa-bolt" aria-hidden="true"></i>`
                : "<span class=\"dashboard-action-label flow-action__label\">Go pro</span><i class=\"fas fa-bolt\" aria-hidden=\"true\"></i>",
            "option-button green flow-action",
            "/bortz-age?update=1&upgrade=1",
            button => {
                const amountUsd =
                    goProDiscountResult && Number.isFinite(goProDiscountResult.finalPriceUsd)
                        ? goProDiscountResult.finalPriceUsd
                        : 100;
                const paymentOffer = preserveAppliedDiscountMetadata({
                    source: "go-pro-upgrade",
                    offerType: "pro",
                    currency: "USD",
                    amountUsd
                }, goProDiscountResult);
                return setPendingPaymentOffer(paymentOffer, button);
            }
        );

        dynamicActions.replaceChildren(challengeButton, submitButton, goProButton);
        const goProDiscountSummary = goProDiscountResult ? createGoProDiscountSummary(goProDiscountResult) : null;
        if (goProDiscountSummary) discountElement?.replaceChildren(goProDiscountSummary);
        else discountElement?.replaceChildren();
        dashboardCommandKeys.set(dynamicActions, key);
        refreshFlowActionDock();
    });
}

window.playAthleteFlow = {
    getBrowserStorageItem,
    setBrowserStorageItem,
    removeBrowserStorageItem,
    getLocalItem,
    setLocalItem,
    removeLocalItem,
    getSessionItem,
    setSessionItem,
    removeSessionItem,
    hasSubmittedApplication,
    focusWithoutScrolling,
    getAthleteDisplayName,
    getAthleteCanonicalName,
    isAthleteInputValue,
    getAthleteSearchText,
    getAthletePictureImageSrc,
    getStoredSelectedAthlete,
    getSavedSelectedAthleteName,
    isValidSelectedAthlete,
    readRequiredSelectedAthlete,
    createDefaultAthletePicture,
    createDefaultAthleteImage,
    createAthletePictureImage,
    transitionAthletePicture,
    replaceAthletePictureImmediately,
    waitForAthletePictureFrameReady,
    renderAthletePicture,
    createAthleteSelectionController,
    serializePendingPaymentOffer,
    isUsablePaymentOffer,
    preserveAppliedDiscountMetadata,
    createPriceHtmlFallback,
    setPendingPaymentOffer,
    clearPendingPaymentOffer,
    renderAthleteDashboardHeader,
    renderDashboardActions
};


// ---------------------------------------------------------------- player stage
// The player card is a stage: the portrait sits over a blurred, darkened copy
// of itself, so a portrait never floats between grey bars. While the reader
// searches, the stage eases into a slim banner and spotlights whichever
// athlete is highlighted in the suggestions; the caption rolls over when the
// choice lands. Everything here watches the DOM the flow already renders.

const reducedStageMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
const stageAnimations = new Map<Element, Animation>();

function stageMotionAllowed(): boolean {
    return !reducedStageMotion.matches;
}

function cancelStageAnimations(): void {
    stageAnimations.forEach(animation => animation.cancel());
    stageAnimations.clear();
}

window.matchMedia(reducedStageMotion.media).addEventListener("change", event => {
    if (event.matches) cancelStageAnimations();
});
window.addEventListener("pagehide", cancelStageAnimations);

function animateStage(element: Element, frames: Keyframe[], options: KeyframeAnimationOptions): void {
    stageAnimations.get(element)?.cancel();
    stageAnimations.delete(element);
    if (!stageMotionAllowed() || typeof element.animate !== "function") return;
    try {
        const animation = element.animate(frames, options);
        stageAnimations.set(element, animation);
        const forget = (): void => {
            if (stageAnimations.get(element) === animation) stageAnimations.delete(element);
        };
        animation.finished.then(forget, forget);
    } catch (_) {
        // Decoration must never interrupt the existing selection flow.
    }
}

function cssImageUrl(src: string): string {
    return `url("${src.replace(/["\\\n]/g, encodeURIComponent)}")`;
}

function visibleStageSource(frame: HTMLElement): string {
    const images = Array.from(frame.querySelectorAll<HTMLImageElement>("img.illustration"))
        .filter(image => !image.classList.contains("is-exiting") && !image.closest(".is-exiting"));
    const image = images[images.length - 1];
    return image ? image.currentSrc || image.src : "";
}

function bindStageBackdrop(frame: HTMLElement): void {
    let shown = "";
    const update = (): void => {
        frame.querySelectorAll<HTMLImageElement>("img.illustration").forEach(image => {
            image.toggleAttribute("data-stage-square",
                image.complete && image.naturalWidth > 0 && image.naturalWidth === image.naturalHeight);
        });
        if (frame.dataset["stagePreview"]) return;
        const source = visibleStageSource(frame);
        if (!source || source === shown) return;
        shown = source;
        frame.style.setProperty("--stage-image", cssImageUrl(source));
    };
    new MutationObserver(update).observe(frame, { childList: true, subtree: true, attributes: true, attributeFilter: ["src", "class"] });
    frame.addEventListener("load", update, true);
    frame.addEventListener("stage-restore", () => { shown = ""; update(); });
    update();
}

function bindStageCaption(title: HTMLElement | null): void {
    if (!title) return;
    let text = title.textContent || "";
    new MutationObserver(() => {
        const next = title.textContent || "";
        if (next === text) return;
        text = next;
        if (!stageMotionAllowed() || title.closest("[hidden]")) return;
        animateStage(title, [
            { transform: "translateY(10px)" },
            { transform: "none" }
        ], { duration: 260, easing: "cubic-bezier(0, 0, 0, 1)" });
    }).observe(title, { childList: true, characterData: true, subtree: true });
}

function bindStageSpotlight(input: HTMLInputElement, card: HTMLElement, frame: HTMLElement): void {
    const spotlight = document.createElement("span");
    spotlight.className = "athlete-stage-spotlight";
    spotlight.setAttribute("aria-hidden", "true");
    card.appendChild(spotlight);
    let current = "";
    let hoveredOption: Element | null = null;

    const show = (source: string): void => {
        if (source === current) return;
        current = source;
        if (!source) {
            stageAnimations.get(spotlight)?.cancel();
            stageAnimations.delete(spotlight);
            spotlight.style.removeProperty("--stage-spotlight");
            delete frame.dataset["stagePreview"];
            card.classList.remove("is-spotlit");
            frame.dispatchEvent(new Event("stage-restore"));
            return;
        }
        frame.dataset["stagePreview"] = "true";
        frame.style.setProperty("--stage-image", cssImageUrl(source));
        spotlight.style.setProperty("--stage-spotlight", cssImageUrl(source));
        card.classList.add("is-spotlit");
        if (stageMotionAllowed()) {
            animateStage(spotlight, [
                { transform: "scale(0.82)", opacity: 0.4 },
                { transform: "none", opacity: 1 }
            ], { duration: 240, easing: "cubic-bezier(0.34, 1.4, 0.64, 1)" });
        }
    };

    const sourceOf = (option: Element | null): string => {
        const thumb = option?.querySelector<HTMLImageElement>(".athlete-option-thumb");
        return thumb && thumb.complete && thumb.naturalWidth >= MIN_USABLE_ATHLETE_PICTURE_SIDE
            && thumb.naturalHeight >= MIN_USABLE_ATHLETE_PICTURE_SIDE
            && thumb.dataset["lwcImageRole"] !== "illustration" ? thumb.currentSrc || thumb.src : "";
    };

    const sync = (): void => {
        if (input.getAttribute("aria-expanded") !== "true") {
            hoveredOption = null;
            show("");
            return;
        }
        const activeId = input.getAttribute("aria-activedescendant");
        show(sourceOf(hoveredOption?.isConnected ? hoveredOption : activeId ? document.getElementById(activeId) : null));
    };

    new MutationObserver(() => { hoveredOption = null; sync(); })
        .observe(input, { attributes: true, attributeFilter: ["aria-activedescendant", "aria-expanded"] });
    // A lazy thumbnail can fail or fall back after its row was highlighted.
    const refreshLoadedPreview = (): void => { queueMicrotask(sync); };
    input.parentElement?.addEventListener("load", refreshLoadedPreview, true);
    input.parentElement?.addEventListener("error", refreshLoadedPreview, true);
    document.addEventListener("pointerover", event => {
        if (!(event.target instanceof Element) || event.pointerType === "touch") return;
        const option = event.target.closest(".autocomplete-items:not(.autocomplete-items--leaving) [role=option]");
        if (option?.closest("[role=listbox]")?.id === input.getAttribute("aria-controls")) {
            hoveredOption = option;
            sync();
        }
    });
    document.addEventListener("pointerout", event => {
        if (!(event.target instanceof Element) || !event.target.closest(".autocomplete-items")) return;
        if (event.relatedTarget instanceof Element && event.relatedTarget.closest(".autocomplete-items")) return;
        hoveredOption = null;
        sync();
    });
}

// The Select command lights up with a sweep the moment a choice makes it usable.
function bindStageArming(button: HTMLButtonElement | null): void {
    if (!button) return;
    let wasDisabled = button.disabled;
    new MutationObserver(() => {
        const disabled = button.disabled;
        if (wasDisabled && !disabled && stageMotionAllowed()) {
            button.classList.remove("is-arming");
            void button.offsetWidth;
            button.classList.add("is-arming");
            window.setTimeout(() => button.classList.remove("is-arming"), 900);
        }
        wasDisabled = disabled;
    }).observe(button, { attributes: true, attributeFilter: ["disabled"] });
}

const STAGE_FLOOR_PX = 120;

function documentTop(element: HTMLElement): number {
    // Layout offsets ignore transforms while the card is being dealt.
    let top = 0;
    for (let node: HTMLElement | null = element; node; node = node.offsetParent as HTMLElement | null) {
        top += node.offsetTop;
    }
    return top;
}

function bindPlayerStageFit(): void {
    const panel = document.getElementById("athleteDashboardPanel");
    const frame = document.getElementById("athleteDashboardPicture");
    const deck = document.getElementById("athleteDashboardActions");
    const discounts = document.getElementById("athleteDashboardDiscounts");
    if (!panel || !frame || !deck || !discounts) return;

    let inlineDecision: { screen: string; fits: boolean } | undefined;
    const fit = (): void => {
        if (panel.hidden) return;
        const inPlace = deck.parentElement === panel;
        const commands = inPlace ? deck : panel.querySelector<HTMLElement>(":scope > .flow-action-dock-placeholder:not([hidden])");
        const previousLimit = panel.style.getPropertyValue("--stage-fit");
        const previouslyFitted = panel.classList.contains("is-card-fitted");
        if (previousLimit) panel.style.removeProperty("--stage-fit");

        const natural = frame.offsetHeight;
        const visibleHeight = Math.min(document.documentElement.clientHeight, window.visualViewport?.height ?? window.innerHeight);
        const pageBottom = documentTop(panel) + panel.offsetHeight + parseFloat(getComputedStyle(panel).marginBottom);
        const clearance = Number(deck.dataset.flowDockGap || 12) + 4;
        const commandsBottom = commands ? documentTop(commands) + commands.offsetHeight + clearance : 0;
        const stageFor = (bottom: number): number => Math.floor(natural + Math.min(0, visibleHeight - Math.max(bottom, commandsBottom)));
        const stageFits = (stage: number): boolean => natural > 0 && stage >= Math.min(natural, STAGE_FLOOR_PX);
        // The lab list under the commands gets the portrait's room, measured closed,
        // only while the portrait keeps its floor. Past that it scrolls, and never
        // docks the commands.
        const lab = document.getElementById("athleteDashboardLab");
        const labDetails = lab?.querySelector<HTMLDetailsElement>("details[open]");
        const labOpening = labDetails ? labDetails.offsetHeight - (labDetails.querySelector("summary")?.offsetHeight ?? 0) : 0;
        let height = stageFor(pageBottom - labOpening);
        let fits = stageFits(height);
        if (!fits && lab && !lab.hidden) {
            const labStyle = getComputedStyle(lab);
            height = stageFor(pageBottom - lab.offsetHeight - parseFloat(labStyle.marginTop) - parseFloat(labStyle.marginBottom));
            fits = stageFits(height);
        }

        // The dock placeholder doesn't carry every inline margin. Keep the last
        // inline decision for the same viewport and content to avoid oscillation.
        const deckText = deck.textContent.length;
        const screen = [window.innerWidth, window.innerHeight, visibleHeight, getComputedStyle(document.documentElement).fontSize,
            panel.textContent.length - (inPlace ? deckText : 0), deckText, clearance].join("|");
        if (inPlace) inlineDecision = { screen, fits };
        else if (inlineDecision?.screen === screen) fits = inlineDecision.fits;

        const limit = fits && height < natural ? `${height}px` : "";
        if (limit) panel.style.setProperty("--stage-fit", limit);
        panel.classList.toggle("is-card-fitted", fits);
        panel.classList.toggle("is-stage-fitted", Boolean(limit));
        if (previousLimit !== limit || previouslyFitted !== fits) window.LwcFlowActionDock?.refreshNow?.();
    };

    // The viewport APIs can resize together. Read the card once for that frame.
    let pendingFrame = 0;
    const scheduleFit = (): void => {
        if (panel.hidden || pendingFrame) return;
        pendingFrame = requestAnimationFrame(() => {
            pendingFrame = 0;
            fit();
        });
    };
    if ("ResizeObserver" in window) {
        const observer = new ResizeObserver(scheduleFit);
        observer.observe(discounts);
        observer.observe(deck);
    }
    new MutationObserver(fit).observe(panel, { attributes: true, attributeFilter: ["hidden"] });
    panel.addEventListener("transitionend", event => {
        if (event.propertyName === "--stage-h") scheduleFit();
    });
    window.addEventListener("resize", scheduleFit);
    window.visualViewport?.addEventListener("resize", scheduleFit);
    fit();
}

function initPlayerStage(): void {
    document.querySelectorAll<HTMLElement>(".play-athlete-card .athlete-picture-frame, .play-dashboard-card .athlete-picture-frame")
        .forEach(bindStageBackdrop);
    bindPlayerStageFit();
    bindStageCaption(document.getElementById("athleteSelectionTitle"));
    bindStageCaption(document.getElementById("athleteDashboardTitle"));
    const input = document.getElementById("playAthleteInput");
    const card = document.querySelector<HTMLElement>(".play-athlete-card");
    const frame = document.getElementById("athleteSelectionPicture");
    if (input instanceof HTMLInputElement && card && frame) bindStageSpotlight(input, card, frame);
    bindStageArming(document.getElementById("playConfirmAthleteBtn") as HTMLButtonElement | null);
}

if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", initPlayerStage, { once: true });
else initPlayerStage();

export {};
