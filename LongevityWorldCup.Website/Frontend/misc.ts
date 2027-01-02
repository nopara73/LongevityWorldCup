// Only the tab's original history entry can reclaim a proof draft. A URL alone
// isn't an identity. Browsers without navigation.currentEntry get an opaque
// entry marker in history.state. Neither the key nor report data goes there.
type ProofVisit = { path: string; raw: string; id: string };
let proofSender: string | undefined;
let parkedProof: ProofVisit | null = null;
const proofLifetime = 60 * 60 * 1000;

function proofLocation(mark = false): string {
    let entry = window.navigation?.currentEntry?.key || history.state?.proofVisit;
    if (!entry && mark) {
        entry = crypto.randomUUID();
        history.replaceState({ ...history.state, proofVisit: entry }, '');
    }
    return location.pathname + location.search + '#' + (entry || '');
}

function proofExpires(id: string): number {
    return Number(id.split(':')[0]) + proofLifetime;
}

// A closed tab can't run a timer. Keep just the next cleanup deadline in
// shared storage so any later visit can remove expired ciphertext.
const cleanupKey = 'proofCleanupAfter';
function noteProofExpiry(id: string): void {
    try {
        const next = Number(localStorage.getItem(cleanupKey));
        const deadline = proofExpires(id);
        if (!next || deadline < next) localStorage.setItem(cleanupKey, String(deadline));
    } catch { /* Every access to the proof store also sweeps expired records. */ }
}

function sweepProofs(store: IDBObjectStore): void {
    store.delete(IDBKeyRange.upperBound(String(Date.now() - proofLifetime) + ':~'));
}

let expiryTimer: number | undefined;

function releaseProofVisit(): void {
    parkedProof = null;
    window.clearTimeout(expiryTimer);
}

function discardParkedProof(): void {
    if (!parkedProof) return;
    const { id } = parkedProof;
    releaseProofVisit();
    try {
        sessionStorage.removeItem('proofTrackerTicks');
        sessionStorage.setItem('abandonedProofId', id);
        finishAbandonedProofDeletion();
    } catch { /* The store sweeps expired records on the next access. */ }
}

function clearProofVisit(): void {
    sessionStorage.removeItem('proofReload');
    sessionStorage.removeItem('proofReloadPath');
}

function writeProofVisit(path: string, raw: string, probe = false): boolean {
    try {
        if (probe && sessionStorage.getItem('proofReload') === raw && sessionStorage.getItem('proofReloadPath') === path) return true;
        // A clone of a still-loading page inherits sessionStorage and history
        // keys, but did not navigate here from the sending entry.
        const from = probe ? window.navigation?.currentEntry?.key : proofSender;
        sessionStorage.setItem('proofReloadPath', from ? JSON.stringify({ path, from }) : path);
        sessionStorage.setItem('proofReload', probe ? '0'.repeat(raw.length) : raw);
        if (probe) clearProofVisit();
        return true;
    } catch {
        try { clearProofVisit(); } catch { /* Storage is blocked. */ }
        return false;
    }
}

function receiveProofVisit(): void {
    try {
        const activation = window.navigation?.activation;
        const newPopup = !activation && window.opener && history.length === 1 && !history.state?.proofVisit;
        if (newPopup || (activation && !activation.from)) {
            // Back and Next are always same-origin transfers, never direct visits.
            sessionStorage.removeItem('proofReturn');
            sessionStorage.removeItem('proofPagesReturn');
        }
        let path = sessionStorage.getItem('proofReloadPath');
        const raw = sessionStorage.getItem('proofReload');
        if (!path && !raw) return;
        // Don't let a popup or duplicate inherit the key, even on intervening
        // pages or while the proof screen is waiting for storage to recover.
        clearProofVisit();
        if (newPopup || !path || !raw) return;
        if (path.startsWith('{')) {
            const route: { path?: unknown; from?: unknown } = JSON.parse(path);
            if (!activation?.from || typeof route.path !== 'string') return;
            // A cached page can reload itself before receiving storage. Fast
            // Back can also skip an intervening page's scripts altogether.
            if (route.from !== activation.from.key
                && !window.navigation.entries().some(entry => entry.key === route.from)) return;
            path = route.path;
        }
        const id: unknown = JSON.parse(raw)?.id;
        if (typeof id !== 'string') return;
        // A reload from the previous release has only a path.
        const legacy = path === location.pathname + location.search
            && (performance.getEntriesByType('navigation')[0] as PerformanceNavigationTiming | undefined)?.type === 'reload';
        parkedProof = { id, path: legacy ? proofLocation(true) : path, raw };
        const remaining = proofExpires(id) - Date.now();
        if (!(remaining > 0 && remaining <= proofLifetime)) return discardParkedProof();
        expiryTimer = window.setTimeout(discardParkedProof, remaining);
        watchProofExit();
        window.addEventListener('pagehide', () => {
            if (!parkedProof) return;
            if (passParkedProof()) releaseProofVisit();
            else discardParkedProof();
        }, { once: true });
    } catch { /* Browsing without tab storage is still supported. */ }
}

function passParkedProof(): boolean {
    return !!parkedProof && proofExpires(parkedProof.id) > Date.now()
        && writeProofVisit(parkedProof.path, parkedProof.raw);
}

let outgoingProof: (() => string | null) | undefined;
let watchingProofExit = false;

function watchProofExit(): void {
    if (watchingProofExit) return;
    watchingProofExit = true;
    if (window.navigation && 'onpageswap' in window) {
        // A close has no swap, and a cross-origin swap has no activation.
        // In both cases the original entry can still be reopened.
        window.addEventListener('pageswap', event => { proofSender = event.activation?.from?.key; });
        window.addEventListener('pageshow', () => { proofSender = undefined; });
        return;
    }
    // Other browsers can snapshot tab storage before pagehide on a cross-site
    // swap. Undo that early handoff on cancellation or renewed interaction.
    let pending: AbortController | undefined;
    function cancel(): void {
        if (!pending) return;
        pending.abort();
        pending = undefined;
        try { clearProofVisit(); } catch { /* Storage is blocked. */ }
    }
    function stage(url: string, navigation?: AbortSignal): void {
        cancel();
        if (!url || new URL(url, location.href).origin === location.origin) return;
        const raw = outgoingProof?.();
        if (!(raw ? window.proofRecovery.save(raw) : passParkedProof())) return;
        pending = new AbortController();
        const { signal } = pending;
        navigation?.addEventListener('abort', cancel, { signal });
        window.addEventListener('pointerdown', cancel, { signal, capture: true });
        window.addEventListener('keydown', cancel, { signal, capture: true });
        window.addEventListener('pagehide', () => {
            pending?.abort();
            pending = undefined;
        }, { signal });
    }
    if (window.navigation) {
        window.navigation.addEventListener('navigateerror', () => { proofSender = undefined; });
        window.navigation.addEventListener('navigate', event => {
            if (event.destination.sameDocument) return;
            if (!event.defaultPrevented && !event.downloadRequest && event.navigationType !== 'replace') {
                proofSender = event.destination.url && new URL(event.destination.url).origin === location.origin
                    ? window.navigation.currentEntry?.key : undefined;
                stage(event.destination.url, event.signal);
            }
        });
    } else {
        window.addEventListener('click', event => {
            const link = event.target instanceof Element && event.target.closest('a[href]');
            if (!(link instanceof HTMLAnchorElement) || event.defaultPrevented || event.button || event.ctrlKey
                || event.metaKey || event.shiftKey || event.altKey || link.hasAttribute('download')
                || (link.target && link.target !== '_self') || !/^https?:$/.test(link.protocol)) return;
            stage(link.href);
        });
    }
}

window.proofRecovery = {
    noteExpiry: noteProofExpiry,
    sweep: sweepProofs,
    read(): string | null {
        return parkedProof?.path === proofLocation() && proofExpires(parkedProof.id) > Date.now() ? parkedProof.raw : null;
    },
    track(current: () => string | null): void {
        if (parkedProof?.path === proofLocation()) releaseProofVisit();
        outgoingProof = current;
        watchProofExit();
    },
    discard: discardParkedProof,
    save(raw: string, probe = false): boolean {
        try {
            const id: unknown = JSON.parse(raw)?.id;
            if (typeof id !== 'string' || !(proofExpires(id) > Date.now())) return false;
            if (!probe) discardParkedProof();
            return writeProofVisit(proofLocation(true), raw, probe);
        } catch { return false; }
    }
};

// Older tabs could publish an encrypted copy of their form and page key.
// Drop those offers, including late writes from an old tab, without touching
// the original tab's history ticket or the encrypted pages it still needs.
function discardLegacyProofOffer(key: string | null): void {
    if (!key?.startsWith('proofResume:') && !key?.startsWith('proofClosing:')) return;
    try { localStorage.removeItem(key); } catch { /* Storage is optional. */ }
}

// Retry interrupted deletes and sweep expired drafts without reading images.
// Visits with no pending work don't open a database.
function finishAbandonedProofDeletion(): void {
    let id: string | null = null;
    let deadline = 0;
    try { id = sessionStorage.getItem('abandonedProofId'); } catch { /* Tab storage is blocked. */ }
    try { deadline = Number(localStorage.getItem(cleanupKey)); } catch { /* Storage is blocked. */ }
    const due = deadline > 0 && deadline <= Date.now();
    if (!id && !due) return;
    try {
        const done = (next?: IDBCursor | null) => {
            try {
                if (id && sessionStorage.getItem('abandonedProofId') === id) sessionStorage.removeItem('abandonedProofId');
                if (due && Number(localStorage.getItem(cleanupKey)) === deadline) {
                    localStorage.removeItem(cleanupKey);
                    if (typeof next?.key === 'string') noteProofExpiry(next.key);
                }
            } catch { /* Retrying a delete is harmless. */ }
        };
        const request = indexedDB.open('lwc-proof-keep');
        request.onupgradeneeded = () => {
            // Clearing site data may already have removed the entire database.
            request.transaction?.abort();
            done();
        };
        request.onsuccess = () => {
            const db = request.result;
            try {
                const transaction = db.transaction('pages', 'readwrite');
                const store = transaction.objectStore('pages');
                if (id) store.delete(id);
                if (due) sweepProofs(store);
                const next = due ? store.openKeyCursor() : null;
                transaction.oncomplete = () => done(next?.result);
            } catch { /* Leave the ID for a later visit. */ }
            finally { db.close(); }
        };
    } catch { /* Storage may still be unavailable. */ }
}

(() => {
    if (window.__lwcPlayFlowScrollInitialized) return;
    window.__lwcPlayFlowScrollInitialized = true;
    window.addEventListener('storage', event => {
        if (event.newValue !== null) discardLegacyProofOffer(event.key);
    });
    try {
        for (const key of Object.keys(localStorage)) discardLegacyProofOffer(key);
    } catch { /* Storage is optional. */ }
    finishAbandonedProofDeletion();
    receiveProofVisit();
    window.addEventListener('pageshow', event => {
        if (event.persisted) receiveProofVisit();
    });

    function isPlayFlowRoute() {
        return !!document.body?.classList.contains('play-flow-route');
    }

    function setManualFlowScrollRestoration() {
        if (!isPlayFlowRoute()) return;

        try {
            if (window.history) {
                window.history.scrollRestoration = 'manual';
            }
        } catch (_) {
        }
    }

    function initializePlayFlowScroll(restored = false) {
        if (!isPlayFlowRoute() || window.location.hash) return;

        setManualFlowScrollRestoration();

        // On a new visit the form can be usable before shared scripts arrive.
        // Only a restored document has an old scroll position to discard.
        const navigation = performance.getEntriesByType('navigation')[0] as PerformanceNavigationTiming | undefined;
        const reset = restored || navigation?.type === 'reload' || navigation?.type === 'back_forward';
        // A resumed result may already have taken focus between these two
        // passes. Its own reveal owns the scroll position from then on.
        const resetScroll = () => {
            if (reset && !window.location.hash && !document.activeElement?.matches('#phenoAgeResult, #bortzAgeResult')) {
                window.scrollTo({ top: 0, left: 0, behavior: 'instant' });
            }
        };
        resetScroll();
        window.requestAnimationFrame(() => {
            resetScroll();
            window.LwcFlowActionDock?.refresh?.();
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', () => initializePlayFlowScroll(), { once: true });
    } else {
        initializePlayFlowScroll();
    }

    window.addEventListener('pageshow', event => {
        if (event.persisted) {
            finishAbandonedProofDeletion();
            initializePlayFlowScroll(true);
        } else {
            setManualFlowScrollRestoration();
        }
    });
})();

window.parseMediaContact = function (link) {
    let value = String(link || '').trim();
    if (!value) return null;

    // A bare handle does not identify which social platform owns it.
    if (value.startsWith('@')) return { href: null, isEmail: false, hostname: '' };

    // A handle inside a web URL is not an email address.
    if (/^[^\s@/:?#]+@[^\s@/:?#]+\.[^\s@/:?#]+$/.test(value)) {
        value = `mailto:${value}`;
    }

    const hasScheme = /^[a-z][a-z\d+.-]*:/i.test(value)
        && !/^[^/?#]+:\d+(?:[/?#]|$)/.test(value);
    try {
        const url = new URL(hasScheme ? value : `https://${value.replace(/^\/\//, '')}`);
        if (!['http:', 'https:', 'mailto:'].includes(url.protocol)) return null;
        return {
            href: url.href,
            isEmail: url.protocol === 'mailto:',
            hostname: url.hostname.toLowerCase().replace(/\.$/, '')
        };
    } catch (_) {
        return null;
    }
};

window.normalizeWebUrl = function (link) {
    const parsed = window.parseMediaContact(link);
    return parsed && !parsed.isEmail ? parsed.href : null;
};

window.getIcon = function (link) {
    const contact = window.parseMediaContact(link);
    if (contact?.isEmail) return '<i class="fas fa-envelope"></i>';
    if (contact && !contact.href) return '<i class="fas fa-at"></i>';

    // Mapping of link identifiers to Font Awesome icon classes
    const iconMap = {
        'facebook.com': '<i class="fab fa-facebook"></i>',
        'twitter.com': '<i class="fab fa-twitter"></i>',
        'x.com': '<i class="fab fa-twitter"></i>',
        'linkedin.com': '<i class="fab fa-linkedin"></i>',
        'instagram.com': '<i class="fab fa-instagram"></i>',
        'youtube.com': '<i class="fab fa-youtube"></i>',
        'github.com': '<i class="fab fa-github"></i>',
        'gitlab.com': '<i class="fab fa-gitlab"></i>',
        'bitbucket.org': '<i class="fab fa-bitbucket"></i>',
        'paypal.com': '<i class="fab fa-paypal"></i>',
        'stackoverflow.com': '<i class="fab fa-stack-overflow"></i>',
        'medium.com': '<i class="fab fa-medium"></i>',
        'reddit.com': '<i class="fab fa-reddit"></i>',
        'tumblr.com': '<i class="fab fa-tumblr"></i>',
        'pinterest.com': '<i class="fab fa-pinterest"></i>',
        'snapchat.com': '<i class="fab fa-snapchat"></i>',
        'whatsapp.com': '<i class="fab fa-whatsapp"></i>',
        'telegram.org': '<i class="fab fa-telegram"></i>',
        'discord.com': '<i class="fab fa-discord"></i>',
        'slack.com': '<i class="fab fa-slack"></i>',
        'dribbble.com': '<i class="fab fa-dribbble"></i>',
        'behance.net': '<i class="fab fa-behance"></i>',
        'flickr.com': '<i class="fab fa-flickr"></i>',
        'spotify.com': '<i class="fab fa-spotify"></i>',
        'vimeo.com': '<i class="fab fa-vimeo"></i>',
        'tiktok.com': '<i class="fab fa-tiktok"></i>',
        'skype.com': '<i class="fab fa-skype"></i>',
        'wordpress.org': '<i class="fab fa-wordpress"></i>',
        'amazon.com': '<i class="fab fa-amazon"></i>',
        'google.com': '<i class="fab fa-google"></i>',
        'apple.com': '<i class="fab fa-apple"></i>',
        'microsoft.com': '<i class="fab fa-microsoft"></i>',
        'npmjs.com': '<i class="fab fa-npm"></i>',
        'bitly.com': '<i class="fas fa-link"></i>', // Bitly doesn't have a specific icon
        // Add more mappings as needed
    };

    // Match the actual host, including subdomains, rather than URL paths or queries.
    for (const [key, icon] of Object.entries(iconMap)) {
        if (contact?.hostname === key || contact?.hostname.endsWith(`.${key}`)) {
            return icon;
        }
    }

    // Return a generic link icon if no match is found
    return '<i class="fas fa-link"></i>';
}

window.slugifyName = function (name, encode) {
    // Normalize the string: trim, lowercase, remove accents,
    // replace spaces with hyphens, remove any disallowed characters,
    // collapse multiple hyphens and trim hyphens from start/end.
    let normalized = name
        .trim()
        .toLowerCase()
        .normalize('NFKD')
        .replace(/[\u0300-\u036f]/g, '')
        .replace(/\s+/g, '-')
        .replace(/[^a-z0-9\-]/g, '')
        .replace(/-+/g, '-')
        .replace(/^-|-$/g, '');

    // If encoding is desired, run encodeURIComponent.
    // If decoding, first decode then re-normalize (or simply return the normalized value)
    if (encode) {
        return encodeURIComponent(normalized);
    } else {
        // In our case the normalized string should be safe already;
        // calling decodeURIComponent won’t change it unless there are percent sequences.
        return decodeURIComponent(normalized);
    }
}

// Where a standing leads: the athlete's own row on that board. A board numbers
// its rows by its own standing, so its #rank-N is that row. An order (?sort=)
// keeps every row's Ultimate number, so it names the athlete instead.
window.lwcBoardPlaceHref = function (board, rank, athletePath) {
    const place = Number(rank);
    if (!board || !Number.isSafeInteger(place) || place < 1) return board;
    const url = new URL(board, location.origin);
    if (!url.searchParams.has('sort')) return `${board}#rank-${place}`;
    const slug = String(athletePath || '').match(/^\/athlete\/([^/?#]+)$/)?.[1];
    return slug ? `${board}#athlete-${slug}` : board;
};

const GUESS_MY_AGE_STORAGE_KEY = 'gmaAllGuesses';
let guessStateMemoryStore: Record<string, unknown> = {};
let guessStateStorageUnavailable = false;
let guessSkipAll = false;
let guessPromptSeen = false;
let athleteSlugs = new Set<string>();

interface GuessStateIdentity {
    readonly canonicalSlug: string;
    readonly aliasSlugs: readonly string[];
    readonly profileImageId: string;
}

interface GuessStateMigration {
    readonly canonicalSlug: string;
    readonly profileImageId: string;
    readonly state: unknown;
    readonly changed: boolean;
}

interface StoredGuessHistory {
    byImage: Record<string, unknown>;
}

function firstGuessStateString(values: readonly unknown[]): string {
    for (const value of values) {
        if (typeof value === 'string' && value.trim()) {
            return value;
        }
    }
    return '';
}

function normalizeGuessStateSlug(value: unknown): string {
    const routeSlug = String(value || '').replace(/_/g, '-');
    return routeSlug ? window.slugifyName(routeSlug, true) : '';
}

function normalizeGuessStateProfileImageId(value: unknown): string {
    return typeof value === 'string' ? value.trim().toLowerCase() : '';
}

function getGuessStateIdentity(athleteOrSlug: unknown): GuessStateIdentity {
    if (!isRecord(athleteOrSlug)) {
        return {
            canonicalSlug: normalizeGuessStateSlug(athleteOrSlug),
            aliasSlugs: [],
            profileImageId: ''
        };
    }

    const explicitSlug = firstGuessStateString([
        athleteOrSlug.AthleteSlug,
        athleteOrSlug.athleteSlug,
        athleteOrSlug.Slug,
        athleteOrSlug.slug
    ]);
    const name = firstGuessStateString([athleteOrSlug.Name, athleteOrSlug.name]);
    const displayName = firstGuessStateString([
        athleteOrSlug.DisplayName,
        athleteOrSlug.displayName
    ]);
    const canonicalSlug = normalizeGuessStateSlug(explicitSlug || name || displayName);
    const aliasSlugs = [...new Set([name, displayName]
        .map(normalizeGuessStateSlug)
        .filter(slug => slug && slug !== canonicalSlug))];
    const profileImageId = normalizeGuessStateProfileImageId(
        athleteOrSlug.ProfileImageId ?? athleteOrSlug.profileImageId);

    return { canonicalSlug, aliasSlugs, profileImageId };
}

function readGuessStateStore(): Record<string, unknown> {
    if (guessStateStorageUnavailable) return guessStateMemoryStore;

    let raw: string | null;
    try {
        raw = localStorage.getItem(GUESS_MY_AGE_STORAGE_KEY);
    } catch (_) {
        guessStateStorageUnavailable = true;
        return guessStateMemoryStore;
    }

    try {
        const parsed: unknown = JSON.parse(raw || '{}');
        guessStateMemoryStore = isRecord(parsed) ? parsed : {};
    } catch (_) {
        guessStateMemoryStore = {};
    }
    return guessStateMemoryStore;
}

function writeGuessStateStore(store: Record<string, unknown>): void {
    // Keep this page's progress when storage is blocked or full. A failed write
    // must not be replaced by stale persisted data on the next read.
    guessStateMemoryStore = store;
    if (guessStateStorageUnavailable) return;
    try {
        localStorage.setItem(GUESS_MY_AGE_STORAGE_KEY, JSON.stringify(store));
    } catch (_) {
        guessStateStorageUnavailable = true;
    }
}

function guessStatePriority(state: unknown): number {
    if (!isRecord(state)) return 0;
    if (state.value != null) return 3;
    if (state.skipped === true) return 2;
    return 1;
}

function isStoredGuessHistory(value: unknown): value is StoredGuessHistory {
    return isRecord(value) && isRecord(value.byImage);
}

function isStoredGuessState(value: unknown): value is Record<string, unknown> {
    return isRecord(value) && (
        Object.prototype.hasOwnProperty.call(value, 'value') ||
        typeof value.skipped === 'boolean' ||
        typeof value.first === 'boolean' ||
        typeof value.exact === 'boolean');
}

function createGuessHistory(entry: unknown, profileImageId: string): StoredGuessHistory {
    if (isStoredGuessHistory(entry)) {
        return entry;
    }

    const history: StoredGuessHistory = { byImage: {} };
    if (profileImageId && isStoredGuessState(entry)) {
        history.byImage[profileImageId] = entry;
    }
    return history;
}

function mergeGuessHistory(
    target: StoredGuessHistory,
    source: StoredGuessHistory
): boolean {
    let changed = false;
    for (const [profileImageId, sourceState] of Object.entries(source.byImage)) {
        const targetState = target.byImage[profileImageId];
        if (!isStoredGuessState(targetState) ||
            guessStatePriority(sourceState) > guessStatePriority(targetState)) {
            target.byImage[profileImageId] = sourceState;
            changed = true;
        }
    }
    return changed;
}

function normalizeGuessHistoryImageIds(history: StoredGuessHistory): boolean {
    let changed = false;
    for (const rawProfileImageId of Object.keys(history.byImage)) {
        const profileImageId = normalizeGuessStateProfileImageId(rawProfileImageId);
        if (!profileImageId || profileImageId === rawProfileImageId) continue;

        const state = history.byImage[rawProfileImageId];
        const existingState = history.byImage[profileImageId];
        if (!isStoredGuessState(existingState) ||
            guessStatePriority(state) > guessStatePriority(existingState)) {
            history.byImage[profileImageId] = state;
        }
        delete history.byImage[rawProfileImageId];
        changed = true;
    }
    return changed;
}

function migrateGuessState(
    store: Record<string, unknown>,
    athleteOrSlug: unknown
): GuessStateMigration {
    const identity = getGuessStateIdentity(athleteOrSlug);
    if (!identity.canonicalSlug || !identity.profileImageId) {
        return {
            canonicalSlug: identity.canonicalSlug,
            profileImageId: identity.profileImageId,
            state: null,
            changed: false
        };
    }

    const hasOwn = (key: string) =>
        Object.prototype.hasOwnProperty.call(store, key);
    const hadCanonicalEntry = hasOwn(identity.canonicalSlug);
    const canonicalEntry = hadCanonicalEntry ? store[identity.canonicalSlug] : null;
    const history = createGuessHistory(canonicalEntry, identity.profileImageId);
    let changed = hadCanonicalEntry
        ? !isStoredGuessHistory(canonicalEntry)
        : false;
    changed = normalizeGuessHistoryImageIds(history) || changed;

    for (const aliasSlug of identity.aliasSlugs) {
        // Legacy name keys can now belong to a different athlete. Never
        // move their portrait history into the profile being opened.
        if (athleteSlugs.has(aliasSlug) || !hasOwn(aliasSlug)) continue;

        const aliasHistory = createGuessHistory(store[aliasSlug], identity.profileImageId);
        changed = normalizeGuessHistoryImageIds(aliasHistory) || changed;
        changed = mergeGuessHistory(history, aliasHistory) || changed;
        delete store[aliasSlug];
        changed = true;
    }

    if (hadCanonicalEntry || Object.keys(history.byImage).length > 0) {
        store[identity.canonicalSlug] = history;
    }

    return {
        canonicalSlug: identity.canonicalSlug,
        profileImageId: identity.profileImageId,
        state: history.byImage[identity.profileImageId] ?? null,
        changed
    };
}

// Resolve a whole leaderboard against one snapshot. Legacy slug and portrait
// migrations still apply in order, with at most one write for the batch.
function readGuessStates(athletes: readonly unknown[]): (GuessMyAgeState | null)[] {
    const store = readGuessStateStore();
    if (athletes.length > 1 && !Object.keys(store).length) return athletes.map(() => null);
    let changed = false;
    const states = athletes.map(athlete => {
        const migration = migrateGuessState(store, athlete);
        if (migration.changed) changed = true;
        return isRecord(migration.state) ? migration.state as unknown as GuessMyAgeState : null;
    });
    if (changed) writeGuessStateStore(store);
    return states;
}

window.LwcGuessState = {
    setAthleteSlugs(slugs) {
        athleteSlugs = new Set(slugs);
    },
    shouldSkipAll() {
        try {
            guessSkipAll = guessSkipAll || localStorage.getItem('gmaSkipAll') === 'true';
        } catch (_) { /* Optional persistence; keep the current page's choice. */ }
        return guessSkipAll;
    },
    skipAll() {
        guessSkipAll = true;
        try {
            localStorage.setItem('gmaSkipAll', 'true');
        } catch (_) { /* The preference still applies to this page. */ }
    },
    hasSeenPrompt() {
        try {
            guessPromptSeen = guessPromptSeen || !!sessionStorage.getItem('gmaSeen');
        } catch (_) { /* The prompt does not require session storage. */ }
        return guessPromptSeen;
    },
    markPromptSeen() {
        guessPromptSeen = true;
        try {
            sessionStorage.setItem('gmaSeen', 'true');
        } catch (_) { /* Retain the shorter replay for the current page. */ }
    },
    getAthleteSlug(athleteOrSlug) {
        return getGuessStateIdentity(athleteOrSlug).canonicalSlug;
    },
    getProfileImageId(athleteOrSlug) {
        return getGuessStateIdentity(athleteOrSlug).profileImageId;
    },
    get(athleteOrSlug) {
        return readGuessStates([athleteOrSlug])[0] ?? null;
    },
    getMany: readGuessStates,
    set(athleteOrSlug, state) {
        const store = readGuessStateStore();
        const migration = migrateGuessState(store, athleteOrSlug);
        if (!migration.canonicalSlug || !migration.profileImageId) return;

        const history = createGuessHistory(store[migration.canonicalSlug], migration.profileImageId);
        history.byImage[migration.profileImageId] = state;
        store[migration.canonicalSlug] = history;
        writeGuessStateStore(store);
    },
    ensureSkipped(athleteOrSlug) {
        const store = readGuessStateStore();
        const migration = migrateGuessState(store, athleteOrSlug);
        if (!migration.canonicalSlug || !migration.profileImageId) return null;

        if (isRecord(migration.state)) {
            if (migration.changed) {
                writeGuessStateStore(store);
            }
            return migration.state as unknown as GuessMyAgeState;
        }

        const skippedState: GuessMyAgeState = {
            value: null,
            skipped: true,
            first: false,
            exact: false
        };
        const history = createGuessHistory(store[migration.canonicalSlug], migration.profileImageId);
        history.byImage[migration.profileImageId] = skippedState;
        store[migration.canonicalSlug] = history;
        writeGuessStateStore(store);
        return skippedState;
    },
    ensureSkippedMany(athletes) {
        if (!Array.isArray(athletes) || athletes.length === 0) return;

        const store = readGuessStateStore();
        let changed = false;
        for (const athlete of athletes) {
            const migration = migrateGuessState(store, athlete);
            changed = changed || migration.changed;
            if (!migration.canonicalSlug ||
                !migration.profileImageId ||
                isRecord(migration.state)) continue;

            const history = createGuessHistory(
                store[migration.canonicalSlug],
                migration.profileImageId);
            history.byImage[migration.profileImageId] = {
                value: null,
                skipped: true,
                first: false,
                exact: false
            };
            store[migration.canonicalSlug] = history;
            changed = true;
        }

        if (changed) {
            writeGuessStateStore(store);
        }
    },
    getAll() {
        const store = readGuessStateStore();
        const entries: GuessMyAgeStoredEntry[] = [];

        for (const [rawSlug, entry] of Object.entries(store)) {
            const athleteSlug = normalizeGuessStateSlug(rawSlug);
            if (!athleteSlug) continue;

            if (isStoredGuessHistory(entry)) {
                for (const [rawProfileImageId, state] of Object.entries(entry.byImage)) {
                    const profileImageId = normalizeGuessStateProfileImageId(rawProfileImageId);
                    if (!profileImageId || !isStoredGuessState(state)) continue;
                    entries.push({
                        athleteSlug,
                        profileImageId,
                        state: state as unknown as GuessMyAgeState
                    });
                }
            } else if (isStoredGuessState(entry)) {
                // Keep pre-image-versioning achievements discoverable until this
                // athlete is next loaded and the state can be bound to an image.
                entries.push({
                    athleteSlug,
                    profileImageId: null,
                    state: entry as unknown as GuessMyAgeState
                });
            }
        }

        return entries;
    }
};

function normalizeString(str: string): string {
    return str.normalize('NFKD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
}
window.normalizeString = normalizeString;

// A forgiving second reading of a name search, for when nothing matches as typed.
// Every word may miss a name by a letter: missing, extra, wrong or swapped with
// its neighbour. Long words may miss by two. Numbers are never guessed at.
const UNMARKED_LETTERS: Readonly<Record<string, string>> = {
    "ł": "l", "ø": "o", "đ": "d", "ð": "d", "ı": "i", "ß": "ss", "æ": "ae", "œ": "oe", "þ": "th"
};
interface NameWord { readonly spelling: string; readonly shown: readonly string[] }
const nameWords = new Map<string, readonly NameWord[]>();

function spellPlainly(text: string): string {
    return text.replace(/[łøđðıßæœþ]/g, letter => UNMARKED_LETTERS[letter] ?? letter).replace(/[^\p{L}\p{N}]+/gu, "");
}

function getNameWords(name: string): readonly NameWord[] {
    let words = nameWords.get(name);
    if (!words) {
        const parts = normalizeString(name).split(/[^\p{L}\p{N}]+/u).filter(Boolean);
        // "siimland" and "nofone" skip a space or a hyphen.
        const joined = parts.slice(1).map((part, index) => [parts[index] ?? "", part]);
        words = [...parts.map(part => [part]), ...joined].map(shown => ({ spelling: spellPlainly(shown.join("")), shown }));
        nameWords.set(name, words);
    }
    return words;
}

/** Edits between a typed word and a name, plus a quarter when it only starts a longer name still being typed. */
function countEdits(typed: string, name: string, limit: number): number {
    if (name.startsWith(typed)) return typed === name ? 0 : 0.25;
    // A literal prefix is useful while typing. For a correction, don't
    // forgive an arbitrarily long missing suffix as well as the typo.
    if (Math.abs(typed.length - name.length) > limit) return Infinity;
    const width = name.length;
    let earlier: number[] = [];
    let row: number[] = [];
    let next: number[] = [];
    for (let j = 0; j <= Math.min(width, limit + 1); j++) row[j] = j;
    let minimum = 0;
    for (let i = 1; i <= typed.length; i++) {
        // A length difference larger than the edit limit cannot match.
        // Mark both boundaries so reused rows never contribute stale costs.
        const start = Math.max(1, i - limit);
        const end = Math.min(width, i + limit);
        minimum = i;
        next[start - 1] = start === 1 ? i : limit + 1;
        next[end + 1] = limit + 1;
        for (let j = start; j <= end; j++) {
            let cost = Math.min(row[j]! + 1, next[j - 1]! + 1, row[j - 1]! + (typed[i - 1] === name[j - 1] ? 0 : 1));
            if (i > 1 && j > 1 && typed[i - 1] === name[j - 2] && typed[i - 2] === name[j - 1]) cost = Math.min(cost, earlier[j - 2]! + 1);
            next[j] = cost;
            minimum = Math.min(minimum, cost);
        }
        if (minimum > limit) return Infinity;
        // The transposition check only needs the previous two rows.
        const spare = earlier;
        earlier = row;
        row = next;
        next = spare;
    }
    return Math.min(row[width]!, minimum + 0.25);
}

window.findSimilarNames = function (query, people) {
    const terms = [...new Set(normalizeString(query).split(/\s+/).filter(Boolean))];
    if (!terms.some(term => /\p{L}/u.test(term))) return [];
    const spellings = terms.map(term => ({ term, typed: spellPlainly(term) }));
    const found: Array<{ index: number; words: string[]; cost: number }> = [];
    people.forEach((person, index) => {
        const words: string[] = [];
        let cost = 0;
        for (const { term, typed } of spellings) {
            if (person.matches(term)) {
                words.push(term);
                continue;
            }
            // A short or numeric term can qualify literally alongside a name.
            if (typed.length < 3 || /\p{N}/u.test(typed) || (typed.length === 3 && terms.length === 1)) return;
            let best = Infinity;
            let shown: readonly string[] = [];
            // Keep the two identities separate. Joining the last and first
            // words across aliases manufactures matches such as "landsiim".
            const candidates = getNameWords(person.name);
            const display = person.displayName;
            const variants = display && display !== person.name ? candidates.concat(getNameWords(display)) : candidates;
            for (const word of variants) {
                const sameStart = typed[0] === word.spelling[0];
                // Short words resemble too much unless their first letters agree.
                if (typed.length < 5 && !sameStart && typed[0] !== word.spelling[1]) continue;
                const limit = typed.length >= 7 && sameStart ? 2 : 1;
                const edits = countEdits(typed, word.spelling, limit);
                if (Math.floor(edits) <= limit && edits < best) {
                    best = edits;
                    shown = word.shown;
                }
            }
            if (best === Infinity) return;
            cost += best;
            words.push(...shown);
        }
        found.push({ index, words, cost });
    });
    // Offer only the closest reading, with near ties.
    const closest = Math.min(...found.map(match => match.cost));
    return found.filter(match => match.cost <= (closest === 0 ? 0 : closest + 0.5)).sort((a, b) => a.cost - b.cost);
};

function escapeHTML(string: string | null): string {
    const div = document.createElement('div');
    div.textContent = string;
    return div.innerHTML;
}
window.escapeHTML = escapeHTML;

// PLAY stores the canonical name. Display names and folded search matches
// are useful in the picker, but cannot identify someone without a choice.
window.resolveRememberedAthlete = function (athletes) {
    let saved;
    try { saved = localStorage.getItem('selectedAthleteName')?.trim(); }
    catch { return null; }
    if (!saved) return null;
    let match: PlayAthlete | null = null;
    for (const athlete of athletes) {
        if (athlete?.Name !== saved) continue;
        if (match || athlete.Disqualification) return null;
        match = athlete;
    }
    return match;
};

// A calculator offers one public draft in this tab. Bind the offer to the
// explicit choice, even when the athlete already has an update in progress.
// Only the receiving calculator knows which fields and units it can accept.
function chooseCalculatorDraft(name: string, source?: 'apply' | 'play'): void {
    try {
        const offered = sessionStorage.getItem('bioageForPlay');
        sessionStorage.removeItem('bioageForPlay');
        sessionStorage.removeItem('bioageForUpdate');
        if (!source) return;

        const clock = source === 'apply' ? sessionStorage.getItem('bioageClock') : offered;
        if (clock !== 'pheno' && clock !== 'bortz') return;
        // A submitted panel must still have its calculator's matching offer.
        // Older partial drafts only had a clock and the raw input fields.
        if (offered !== clock && (offered || sessionStorage.getItem('biomarkerData'))) return;
        const key = sessionStorage.getItem('biomarkerDraftKey');
        if (key && key !== `bioageDraft:${clock}:v1`) return;
        sessionStorage.setItem('bioageForUpdate', JSON.stringify([clock, name]));
    } catch { /* Leave the original draft in place when storage is full. */ }
}

// A profile link can enter an existing tab with a different athlete's work.
// Use the same handoff as Select, including its draft and proof boundaries.
window.persistSelectedAthlete = function (athlete, source) {
    if (!athlete?.Name || athlete.Disqualification) return false;
    let previous: string | undefined;
    try { previous = JSON.parse(sessionStorage.getItem('selectedAthlete') || 'null')?.Name; }
    catch { /* Ignore an invalid selection. */ }
    try { previous ||= localStorage.getItem('selectedAthleteName') || undefined; }
    catch { /* Session-only selection still works. */ }
    try {
        // A quota failure must leave the current athlete and draft together.
        sessionStorage.setItem('selectedAthlete', JSON.stringify(athlete));
    } catch { return false; }

    chooseCalculatorDraft(athlete.Name, source);
    const changed = previous !== athlete.Name;
    if (changed) window.proofRecovery.discard();
    // Retire the public result on selection, including when the same athlete
    // was remembered. Back can revisit the form but cannot claim it again.
    if (changed || (source === 'apply' && !sessionStorage.getItem('biomarkerDraftKey')?.includes(':update:'))
        || sessionStorage.getItem('bioageForUpdate')) {
        for (const key of ['bioageClock', 'biomarkerDraftKey', 'biomarkerData', 'biomarkerSheet',
            'chronoPhenoDifference', 'chronoBortzDifference']) sessionStorage.removeItem(key);
    }
    if (changed) {
        for (const key of ['bioageResultPath', 'proofPagesReturn',
            'proofReturn', 'proofTrackerTicks', 'bioageResumeResult', 'contactEmail']) {
            sessionStorage.removeItem(key);
        }
        try { localStorage.removeItem('contactEmail'); } catch { /* Storage is blocked. */ }
    }
    let draftName;
    try { draftName = JSON.parse(sessionStorage.getItem('tempAthlete') || 'null')?.Name; }
    catch { /* Discard malformed drafts. */ }
    if (draftName !== athlete.Name) {
        sessionStorage.removeItem('tempAthlete');
        sessionStorage.removeItem('tempAthleteEdits');
    }
    try { localStorage.setItem('selectedAthleteName', athlete.Name); }
    catch { /* Session-only selection still works. */ }
    refreshResultWaits();
    return true;
};

/**
 * Comparator function to rank athletes based on competition rules.
 * The ranking is determined by:
 * 1. bortz age presence (athletes with bortz age rank ahead of those with only pheno age)
 * 2. Age reduction (more negative value indicates greater reversal; uses Bortz when present, else Pheno)
 * 3. Chronological age (older athletes rank higher)
 * 4. Alphabetical Order (as a last resort)
 */
window.compareAthleteRank = function (a, b) {
    const hasBortz = function (x: RankedAthlete): boolean {
        return typeof x.bortzAgeReduction === 'number' && Number.isFinite(x.bortzAgeReduction);
    };
    const getAgeReduction = function (x: RankedAthlete): number {
        const value = hasBortz(x) ? x.bortzAgeReduction : x.ageReduction;
        return Number(value);
    };

    // First criterion: athletes with bortz age rank ahead of those with only pheno age
    const aHasBortz = hasBortz(a);
    const bHasBortz = hasBortz(b);
    if (aHasBortz && !bHasBortz) return -1; // 'a' ranks higher
    if (!aHasBortz && bHasBortz) return 1;  // 'b' ranks higher

    // Second criterion: age reduction (more negative is better)
    const aRed = getAgeReduction(a);
    const bRed = getAgeReduction(b);
    if (aRed < bRed) return -1; // Athlete 'a' ranks higher
    if (aRed > bRed) return 1;  // Athlete 'b' ranks higher

    // Third Criterion: Date of Birth
    // Older athletes rank higher when age reversal is equal.
    // Credit goes to Dave Pascoe for the idea of using date of birth as a tiebreaker.
    if (a.dateOfBirth < b.dateOfBirth) {
        return -1; // Athlete 'a' is older; ranks higher
    }
    if (a.dateOfBirth > b.dateOfBirth) {
        return 1; // Athlete 'b' is older; ranks higher
    }

    // Fourth Criterion: Alphabetical Order of Names
    // As a last resort, sort alphabetically by athlete's name.
    if (a.name < b.name) {
        return -1; // Athlete 'a' comes first alphabetically
    }
    if (a.name > b.name) {
        return 1; // Athlete 'b' comes first alphabetically
    }

    // If all criteria are equal, preserve original order (stable sort behavior).
    return 0;
};

/**
 * Pheno-only comparator: rank by pheno age reduction only (no Bortz-first rule).
 * Used for the Pheno Age view. Order: ageReduction (more negative better), then DoB (older first), then name.
 */
window.compareAthleteRankPhenoOnly = function (a, b) {
    const aRed = a.ageReduction != null && Number.isFinite(a.ageReduction) ? a.ageReduction : 0;
    const bRed = b.ageReduction != null && Number.isFinite(b.ageReduction) ? b.ageReduction : 0;
    if (aRed < bRed) return -1;
    if (aRed > bRed) return 1;
    if (a.dateOfBirth < b.dateOfBirth) return -1;
    if (a.dateOfBirth > b.dateOfBirth) return 1;
    if (a.name < b.name) return -1;
    if (a.name > b.name) return 1;
    return 0;
};

/**
 * Pheno improvement comparator: rank by latest eligible pheno age minus worst eligible pheno age.
 * More negative values are better. Ties follow the Pheno Age view ordering.
 */
function finiteNumberOr(value: number | null | undefined, fallback: number): number {
    return typeof value === 'number' && Number.isFinite(value) ? value : fallback;
}

window.compareAthleteRankPhenoImprovement = function (a, b) {
    const aImprovement = finiteNumberOr(a.phenoAgeImprovement, Infinity);
    const bImprovement = finiteNumberOr(b.phenoAgeImprovement, Infinity);
    if (aImprovement < bImprovement) return -1;
    if (aImprovement > bImprovement) return 1;
    return window.compareAthleteRankPhenoOnly(a, b);
};

/**
 * Bortz improvement comparator: rank by latest eligible bortz age minus worst eligible bortz age.
 * More negative values are better. Ties follow the Bortz Age view ordering.
 */
window.compareAthleteRankBortzImprovement = function (a, b) {
    const aImprovement = finiteNumberOr(a.bortzAgeImprovement, Infinity);
    const bImprovement = finiteNumberOr(b.bortzAgeImprovement, Infinity);
    if (aImprovement < bImprovement) return -1;
    if (aImprovement > bImprovement) return 1;
    return window.compareAthleteRank(a, b);
};

/**
 * crowd age comparator: lower median crowd age minus chronological age is better, with more guesses winning ties.
 * Used only for the Crowd Age view; Ultimate League ordering still follows compareAthleteRank.
 */
window.compareAthleteRankCrowdAge = function (a, b) {
    const aReduction = finiteNumberOr(a.crowdAgeReduction, -Infinity);
    const bReduction = finiteNumberOr(b.crowdAgeReduction, -Infinity);
    if (aReduction < bReduction) return -1;
    if (aReduction > bReduction) return 1;

    const aCount = finiteNumberOr(a.crowdCount, 0);
    const bCount = finiteNumberOr(b.crowdCount, 0);
    if (aCount > bCount) return -1;
    if (aCount < bCount) return 1;

    if (a.dateOfBirth < b.dateOfBirth) return -1;
    if (a.dateOfBirth > b.dateOfBirth) return 1;
    if (a.name < b.name) return -1;
    if (a.name > b.name) return 1;
    return 0;
};

window.getGeneration = function (birthYear) {
    if (birthYear >= 1501 && birthYear <= 1600) return "16th Century";
    if (birthYear >= 1928 && birthYear <= 1945) {
        return "Silent Generation";
    } else if (birthYear >= 1946 && birthYear <= 1964) {
        return "Baby Boomers";
    } else if (birthYear >= 1965 && birthYear <= 1980) {
        return "Gen X";
    } else if (birthYear >= 1981 && birthYear <= 1996) {
        return "Millennials";
    } else if (birthYear >= 1997 && birthYear <= 2012) {
        return "Gen Z";
    } else if (birthYear >= 2013) {
        return "Gen Alpha";
    } else {
        return "";
    }
}

window.showWithDelay = function (element) {
    element.style.display = ''; // Remove display: none to make it visible
    element.classList.add('fade-in'); // Start fade-in transition

    setTimeout(() => {
        element.classList.remove('fade-in'); // Clean up fade-in class after transition
    }, 300); // Match the fade-out delay for smoothness
}

function validReportTime(time: string): boolean {
    // Date.parse rolls 24:00 into tomorrow. Check the local time and
    // offset separately so the result also agrees with DateTimeOffset.
    const clock = /^T(?:[01]\d|2[0-3]):[0-5]\d(?::[0-5]\d(?:[.,]\d+)?)?(.*)$/.exec(time);
    if (!clock) return false;
    const zone = clock[1];
    if (!zone || zone.toUpperCase() === 'Z') return true;

    const offset = /^[+-](\d{1,2})(?::(\d{1,2})|(\d{2}))?$/.exec(zone);
    if (!offset) return false;
    const hours = Number(offset[1]);
    const minutes = Number(offset[2] ?? offset[3] ?? 0);
    return minutes < 60 && hours * 60 + minutes <= 14 * 60;
}

// Preserve the lab's calendar day even on timestamps with an offset.
// Some older reports omit a leading zero. Date alone rolls February 30
// into March, so check that the parsed day matches the one on the report.
window.biomarkerTestDay = function (value) {
    if (typeof value !== 'string') return null;
    const match = /^(\d{4})-(\d{1,2})-(\d{1,2})(T.*)?$/.exec(value.trim());
    if (!match) return null;
    const [, year, month, date, time] = match;
    const day = year + '-' + month!.padStart(2, '0') + '-' + date!.padStart(2, '0');
    const parsed = new Date(day);
    if (!(parsed.getUTCFullYear() > 0) || !parsed.toISOString().startsWith(day)) return null;
    if (time && (match[0] !== day + time || !validReportTime(time))) return null;
    return day;
};

// Ranking uses the report's calendar year. The submission deadline only affects new entries.
const bortzSeasonYear = document.querySelector<HTMLMetaElement>('meta[name="lwc-season"]')?.content;
window.isBortzSeasonDay = day => !bortzSeasonYear || !!day?.startsWith(bortzSeasonYear + '-');

// Helper function to calculate age from date of birth at a specific date
window.calculateAgeAtDate = function (birthDate, atDate) {
    if (!(birthDate instanceof Date)) throw new Error("Invalid input: birthDate must be a Date object");
    if (!(atDate instanceof Date)) throw new Error("Invalid input: atDate must be a Date object");
    if (Number.isNaN(birthDate.getTime())) throw new Error("Invalid date of birth.");
    if (Number.isNaN(atDate.getTime())) throw new Error("Invalid blood draw date.");

    if (birthDate > atDate) throw new Error("Date of birth cannot be in the future.");

    // Calculate total days lived
    const msPerDay = 1000 * 60 * 60 * 24;
    const utc1 = Date.UTC(birthDate.getFullYear(), birthDate.getMonth(), birthDate.getDate());
    const utc2 = Date.UTC(atDate.getFullYear(), atDate.getMonth(), atDate.getDate());
    const totalDays = (utc2 - utc1) / msPerDay;

    // Keep calculation precision here. Callers round only when presenting the age.
    return totalDays / 365.2425;
}

window.calculateCompletedYearsAtDate = function (birthDate, atDate) {
    if (!(birthDate instanceof Date)) throw new Error("Invalid input: birthDate must be a Date object");
    if (!(atDate instanceof Date)) throw new Error("Invalid input: atDate must be a Date object");
    if (Number.isNaN(birthDate.getTime())) throw new Error("Invalid date of birth.");
    if (Number.isNaN(atDate.getTime())) throw new Error("Invalid date.");

    if (birthDate > atDate) throw new Error("Date of birth cannot be in the future.");

    // Match the UTC calendar and leap-day anniversary used by the initial profile.
    const year = atDate.getUTCFullYear();
    const month = birthDate.getUTCMonth();
    const lastDay = new Date(Date.UTC(year, month + 1, 0)).getUTCDate();
    const birthdayThisYear = Date.UTC(year, month, Math.min(birthDate.getUTCDate(), lastDay));
    return year - birthDate.getUTCFullYear() - (atDate.getTime() < birthdayThisYear ? 1 : 0);
}

function setAthleteNameHighlights(element: Element, text: string, matches: { start: number; end: number }[]) {
    // Keep the name in a single inline formatting context inside the flex link.
    // Alternate plain text and highlights, including empty ends. Extending a
    // match can then move its boundary without replacing any elements.
    const parts: string[] = [];
    let offset = 0;
    for (const { start, end } of matches) {
        parts.push(text.slice(offset, start), text.slice(start, end));
        offset = end;
    }
    parts.push(text.slice(offset));

    const current = element.firstElementChild;
    if (element.childNodes.length === 1 && current?.classList.contains('athlete-name-content')
        && current.childNodes.length === parts.length) {
        const nodes = Array.from(current.childNodes, (part, i) => {
            if (i % 2 === 0) return part;
            return part instanceof Element && part.matches('span.highlight') && part.childNodes.length === 1
                ? part.firstChild : null;
        });
        if (nodes.every((node): node is Text => node instanceof Text)) {
            nodes.forEach((node, i) => {
                const value = parts[i] ?? '';
                if (node.data !== value) node.data = value;
            });
            return;
        }
    }

    const content = document.createElement('span');
    content.className = 'athlete-name-content';
    parts.forEach((value, i) => {
        if (i % 2 === 0) content.append(document.createTextNode(value));
        else {
            const mark = document.createElement('span');
            mark.className = 'highlight';
            mark.textContent = value;
            content.append(mark);
        }
    });
    element.replaceChildren(content);
}

window.removeAllHighlights = function (root = document) {
    root.querySelectorAll('.athlete-name').forEach(element => {
        if (!element.querySelector('.highlight')) return;
        setAthleteNameHighlights(element, element.textContent ?? '', []);
    });
}

function findHighlightRanges(text: string, terms: readonly string[]) {
    if (!terms.length || !text) return [];
    const folded = normalizeString(text);
    const spans: { start: number; end: number }[] = [];
    // Folding can expand a ligature, remove an accent or turn a supplementary
    // character into a single letter. Preserve the whole character in the name.
    if (/[^\x00-\x7f]/.test(text)) {
        let offset = 0;
        for (const character of text) {
            const span = { start: offset, end: offset + character.length };
            const length = normalizeString(character).length;
            if (length) {
                for (let i = 0; i < length; i++) spans.push(span);
            } else {
                const previous = spans.at(-1);
                if (previous) previous.end = span.end;
            }
            offset = span.end;
        }
    }

    const matches: { start: number; end: number }[] = [];
    for (const term of terms) {
        if (!term) continue;
        for (let i = folded.indexOf(term); i >= 0; i = folded.indexOf(term, i + term.length)) {
            matches.push({ start: spans[i]?.start ?? i, end: spans[i + term.length - 1]?.end ?? i + term.length });
        }
    }

    const merged: { start: number; end: number }[] = [];
    for (const match of matches.sort((a, b) => a.start - b.start)) {
        const last = merged.at(-1);
        if (last && match.start <= last.end) last.end = Math.max(last.end, match.end);
        else merged.push(match);
    }
    return merged;
}
window.findHighlightRanges = findHighlightRanges;

window.highlightText = function (element, searchTerms) {
    const text = element.textContent ?? '';
    setAthleteNameHighlights(element, text, findHighlightRanges(text, searchTerms));
}

window.goBackOrHome = function () {
    // Prefer history.back() for legacy generic back buttons.
    // Referrer can be empty or stripped, so do not rely on it; going back is safe for same-tab navigation.
    if (window.history.length > 1) {
        window.history.back();
    } else {
        window.location.href = '/';
    }
}

window.optimizeImageClient = async function (dataUri, options) {
    const settings = options || {};
    const MaxBase64Length = 50 * 1024 * 1024; // 50 MB
    if (!dataUri || dataUri.length > MaxBase64Length) {
        return { dataUrl: null, contentType: null, extension: null };
    }

    // Parse the data URI
    const match = dataUri.match(/^data:(?<type>.+?);base64,(?<data>.+)$/);
    if (!match) {
        return { dataUrl: null, contentType: null, extension: null };
    }
    const contentType = match.groups?.type;
    const base64Data = match.groups?.data;
    if (!contentType || !base64Data) {
        return { dataUrl: null, contentType: null, extension: null };
    }

    // Decode Base64 to a Blob
    const binaryString = atob(base64Data);
    const len = binaryString.length;
    const bytes = new Uint8Array(len);
    for (let i = 0; i < len; i++) {
        bytes[i] = binaryString.charCodeAt(i);
    }
    const blob = new Blob([bytes], { type: contentType });

    let img: ImageBitmap | HTMLImageElement;
    try {
        img = await createImageBitmap(blob);
    } catch (_) {
        // Some browsers can display a photo even when ImageBitmap cannot decode it.
        // Still compress that photo instead of silently submitting the full original.
        const image = new Image();
        const url = URL.createObjectURL(blob);
        try {
            image.src = url;
            await image.decode();
            img = image;
        } catch (_) {
            return { dataUrl: dataUri, contentType, extension: contentType.split('/')[1] ?? null };
        } finally {
            URL.revokeObjectURL(url);
        }
    }

    let targetContentType = settings.contentType || 'image/webp';
    const initialQuality = typeof settings.quality === 'number' && Number.isFinite(settings.quality)
        ? settings.quality
        : 0.8;
    const initialMaxSize = typeof settings.maxSize === 'number' && Number.isFinite(settings.maxSize)
        ? settings.maxSize
        : 2048;
    const targetMaxBytes = typeof settings.targetMaxBytes === 'number'
        && Number.isFinite(settings.targetMaxBytes)
        && settings.targetMaxBytes > 0
        ? settings.targetMaxBytes
        : null;
    const minQuality = typeof settings.minQuality === 'number' && Number.isFinite(settings.minQuality)
        ? settings.minQuality
        : 0.76;
    const minResizeQuality = typeof settings.minResizeQuality === 'number' && Number.isFinite(settings.minResizeQuality)
        ? settings.minResizeQuality
        : 0.72;
    const minMaxSize = typeof settings.minMaxSize === 'number' && Number.isFinite(settings.minMaxSize)
        ? settings.minMaxSize
        : 2048;

    const encode = async (maxSize: number, quality: number): Promise<Blob | null> => {
        let width = img instanceof HTMLImageElement ? img.naturalWidth : img.width;
        let height = img instanceof HTMLImageElement ? img.naturalHeight : img.height;
        if (width > maxSize || height > maxSize) {
            const ratio = Math.min(maxSize / width, maxSize / height);
            width = Math.max(1, Math.round(width * ratio));
            height = Math.max(1, Math.round(height * ratio));
        }

        const canvas = document.createElement('canvas');
        canvas.width = width;
        canvas.height = height;
        const ctx = canvas.getContext('2d');
        if (!ctx) return null;
        if (targetContentType === 'image/jpeg') {
            ctx.fillStyle = '#fff';
            ctx.fillRect(0, 0, width, height);
        }
        ctx.drawImage(img, 0, 0, width, height);
        const encodeCanvas = () => new Promise<Blob | null>(resolve =>
            canvas.toBlob(resolve, targetContentType, quality));
        let result = await encodeCanvas();
        if (targetContentType === 'image/webp' && result?.type !== targetContentType) {
            // Unsupported canvas encodings can silently produce a much larger PNG.
            // JPEG is the fallback for photos and report screenshots; flatten alpha
            // onto white so transparent report backgrounds remain readable.
            targetContentType = 'image/jpeg';
            ctx.globalCompositeOperation = 'destination-over';
            ctx.fillStyle = '#fff';
            ctx.fillRect(0, 0, width, height);
            result = await encodeCanvas();
        }
        return result?.type === targetContentType ? result : null;
    };

    let optimizedBlob: Blob | null = null;
    let maxSize = initialMaxSize;
    let quality = initialQuality;
    try {
        for (let attempt = 0; attempt < 8; attempt++) {
            optimizedBlob = await encode(maxSize, quality);
            if (!optimizedBlob || !targetMaxBytes || optimizedBlob.size <= targetMaxBytes) {
                break;
            }

            if (quality > minQuality) {
                quality = Math.max(minQuality, quality - 0.06);
            } else if (maxSize > minMaxSize) {
                maxSize = Math.max(minMaxSize, Math.round(maxSize * 0.86));
                quality = Math.max(minResizeQuality, quality - 0.04);
            } else {
                break;
            }
        }
    } finally {
        if ('close' in img) img.close();
    }

    if (!optimizedBlob) {
        // fallback to original if conversion failed
        return { dataUrl: dataUri, contentType, extension: contentType.split('/')[1] ?? null };
    }

    const optimizedContentType = optimizedBlob.type || targetContentType;

    // Convert Blob back to Base64 data URI
    const arrayBuffer = await optimizedBlob.arrayBuffer();
    const u8 = new Uint8Array(arrayBuffer);
    let binary = '';
    const chunk = 0x8000;
    for (let i = 0; i < u8.length; i += chunk) {
        binary += String.fromCharCode(...u8.subarray(i, i + chunk));
    }
    const optimizedBase64 = btoa(binary);
    const optimizedDataUrl = 'data:' + optimizedContentType + ';base64,' + optimizedBase64;

    return {
        dataUrl: optimizedDataUrl,
        contentType: optimizedContentType,
        extension: optimizedContentType.split('/')[1] ?? null
    };
};

window.PROFILE_IMAGE_OPTIMIZATION_OPTIONS = {
    maxSize: 1024,
    minMaxSize: 640,
    quality: 0.82,
    minQuality: 0.68,
    minResizeQuality: 0.68,
    targetMaxBytes: 900 * 1024
};

function isRecord(value: unknown): value is Record<string, unknown> {
    return typeof value === 'object' && value !== null && !Array.isArray(value);
}

// Keep free-form response text in the browser. It can contain an applicant's details.
function submissionErrorType(error: unknown): string | null {
    const type = isRecord(error) ? error.type : null;
    if (typeof type !== 'string') return null;
    return /^(?:HTTP [1-5][0-9]{2}|(?:Abort|Network|Syntax|Timeout|Type)?Error)$/.test(type) ? type : 'Error';
}

function compactApplicationDataString(value: string): string {
    let firstHash = 2166136261;
    let secondHash = 0x9e3779b9;
    for (let index = 0; index < value.length; index++) {
        const code = value.charCodeAt(index);
        firstHash = Math.imul(firstHash ^ code, 16777619);
        secondHash = Math.imul(secondHash ^ code, 2246822519);
    }
    return `${value.length}:${(firstHash >>> 0).toString(16)}:${(secondHash >>> 0).toString(16)}`;
}

const PENDING_APPLICATION_SUBMISSION_STORAGE_KEY = 'pendingApplicationSubmission';
const PENDING_APPLICATION_SUBMISSION_LIFETIME_MS = 24 * 24 * 60 * 60 * 1000;
const APPLICATION_ENTRY_STORAGE_KEY = 'applicationEntryId';

// Only the latest submission owns automatic recovery and the checkout handoff.
// Keep enough to recognize a manual retry if another form took over that slot.
type ApplicationAttempt = Omit<PendingApplicationSubmission, 'accountEmail' | 'applicantName'>;
const applicationAttemptsKey = 'pendingApplicationIds';
let applicationAttempts: ApplicationAttempt[] = [];
let canStoreAttempts = true;

function readApplicationAttempts(): ApplicationAttempt[] {
    if (canStoreAttempts) {
        try {
            const stored: unknown = JSON.parse(localStorage.getItem(applicationAttemptsKey) || '[]');
            if (Array.isArray(stored)) applicationAttempts = stored;
        } catch { canStoreAttempts = false; }
    }
    return applicationAttempts.filter(item => typeof item?.submissionId === 'string' && item.submissionId
        && typeof item.createdAt === 'number' && item.createdAt + PENDING_APPLICATION_SUBMISSION_LIFETIME_MS > Date.now());
}

function saveApplicationAttempts(attempts: ApplicationAttempt[]): void {
    applicationAttempts = attempts.slice(-32);
    if (!canStoreAttempts) return;
    try {
        if (applicationAttempts.length) localStorage.setItem(applicationAttemptsKey, JSON.stringify(applicationAttempts));
        else localStorage.removeItem(applicationAttemptsKey);
    } catch { canStoreAttempts = false; }
}

function readApplicationEntryId(): string | null {
    try { return window.sessionStorage.getItem(APPLICATION_ENTRY_STORAGE_KEY); }
    catch (_) { return null; }
}

// The pending receipt is shared across tabs. Only the tab with the submitted
// result can use it to finish the upload and clear its draft automatically.
function readResultEntryId(name: string | null | undefined): string | null {
    try {
        const athlete: unknown = JSON.parse(sessionStorage.getItem('selectedAthlete') || 'null');
        const data = sessionStorage.getItem('biomarkerData');
        if (!name || !isRecord(athlete) || athlete.Name !== name || !data) return null;
        return compactApplicationDataString(JSON.stringify([
            name, sessionStorage.getItem('bioageClock'), sessionStorage.getItem('biomarkerDraftKey'),
            data, sessionStorage.getItem('biomarkerSheet')
        ]));
    } catch { return null; }
}

// Joining from a calculator is a new intent, even when an older accepted
// submission still has an unpaid invoice. Reloads within that intent keep its ID.
window.beginApplicationEntry = function (): boolean {
    const entryId = window.crypto?.randomUUID?.()
        || `entry-${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`;
    try {
        window.sessionStorage.setItem(APPLICATION_ENTRY_STORAGE_KEY, entryId);
        discardParkedProof();
        delete window.__pendingApplicationSubmissionId;
        delete window.__pendingApplicationSubmissionFingerprint;
        return window.sessionStorage.getItem(APPLICATION_ENTRY_STORAGE_KEY) === entryId;
    } catch (_) { return false; }
};

function readPendingApplicationSubmission(): PendingApplicationSubmission | null {
    let raw: string | null = null;
    try {
        raw = window.localStorage.getItem(PENDING_APPLICATION_SUBMISSION_STORAGE_KEY);
    } catch (_) {
        return null;
    }

    if (!raw) return null;

    try {
        const parsed: unknown = JSON.parse(raw);
        if (!isRecord(parsed)
            || typeof parsed.submissionId !== 'string'
            || !parsed.submissionId
            || typeof parsed.payloadFingerprint !== 'string'
            || typeof parsed.submissionKind !== 'string'
            || typeof parsed.createdAt !== 'number'
            || !Number.isFinite(parsed.createdAt)
            || parsed.createdAt + PENDING_APPLICATION_SUBMISSION_LIFETIME_MS <= Date.now()) {
            window.localStorage.removeItem(PENDING_APPLICATION_SUBMISSION_STORAGE_KEY);
            return null;
        }

        return {
            submissionId: parsed.submissionId,
            payloadFingerprint: parsed.payloadFingerprint,
            submissionKind: parsed.submissionKind,
            applicantName: typeof parsed.applicantName === 'string' ? parsed.applicantName : null,
            accountEmail: typeof parsed.accountEmail === 'string' ? parsed.accountEmail : null,
            entryId: typeof parsed.entryId === 'string' ? parsed.entryId : null,
            createdAt: parsed.createdAt
        };
    } catch (_) {
        try {
            window.localStorage.removeItem(PENDING_APPLICATION_SUBMISSION_STORAGE_KEY);
        } catch (_) {
        }
        return null;
    }
}

function storePendingApplicationSubmission(pending: PendingApplicationSubmission): void {
    try {
        window.localStorage.setItem(PENDING_APPLICATION_SUBMISSION_STORAGE_KEY, JSON.stringify(pending));
    } catch (_) {
        // Recovery is best effort when storage is unavailable (for example, private browsing).
    }
}

function answerFormCheck(question: string): Promise<string> {
    return new Promise((resolve, reject) => {
        const dialog = document.createElement('dialog');
        dialog.className = 'lwc-form-check';
        dialog.setAttribute('aria-label', 'Quick check');
        dialog.innerHTML = '<form method="dialog"><label>Quick check <strong></strong>' +
            '<input inputmode="numeric" pattern="[0-9]+" required maxlength="3" autocomplete="off" autofocus></label>' +
            '<button type="submit">Continue</button><button value="cancel" formnovalidate>Cancel</button></form>';
        dialog.querySelector('strong')!.textContent = question + ' =';
        dialog.addEventListener('close', () => {
            clearTimeout(timer);
            dialog.remove();
            if (dialog.returnValue === 'cancel' || !dialog.querySelector('input')!.value)
                reject(new Error('Check canceled.'));
            else resolve(dialog.querySelector('input')!.value);
        }, { once: true });
        const timer = window.setTimeout(() => dialog.close('cancel'), 115000);
        dialog.addEventListener('cancel', () => { dialog.returnValue = 'cancel'; });
        document.body.append(dialog);
        dialog.showModal();
    });
}

let formRetryAt = 0;
window.formTicket = async form => {
    const retry = () => new Error('Please wait a moment before trying again.');
    if (Date.now() < formRetryAt) throw retry();
    const issue = async (answer?: string) => {
        const response = await fetch('/api/submission-ticket', {
            method: 'POST', redirect: 'error', cache: 'no-store', signal: AbortSignal.timeout(10000),
            headers: { 'X-Lwc-Form': form, ...(answer && { 'X-Lwc-Answer': answer }) }
        });
        const seconds = Number(response.headers.get('Retry-After'));
        if (seconds > 0) formRetryAt = Date.now() + Math.min(3600, seconds) * 1000;
        if (response.status === 429) throw retry();
        if (!response.ok) throw new Error('Please try again.');
        return response.json();
    };
    let result = await issue();
    if (typeof result.question === 'string') result = await issue(await answerFormCheck(result.question));
    if (!result.ticket) throw new Error('Please refresh the page and try again.');
    return { 'X-Lwc-Ticket': result.ticket };
};

async function fetchWithApplicationTimeout(
    input: RequestInfo | URL,
    init: RequestInit,
    timeoutMs: number
): Promise<Response> {
    const timeoutController = typeof AbortController !== 'undefined' && !init.signal
        ? new AbortController()
        : null;
    let timeoutId: number | undefined;

    try {
        return await Promise.race([
            (async () => {
                const response = await fetch(input, timeoutController ? { ...init, signal: timeoutController.signal } : init);
                // Application receipts are small. Keep the deadline through the
                // body transfer, then leave it readable by the existing readers.
                const body = await response.arrayBuffer();
                return new Response(response.body === null ? null : body, {
                    status: response.status, statusText: response.statusText, headers: response.headers
                });
            })(),
            new Promise<Response>((_, reject) => {
                timeoutId = window.setTimeout(() => {
                    timeoutController?.abort();
                    reject(new Error('Request timed out'));
                }, timeoutMs);
            })
        ]);
    } catch (error) {
        if (timeoutController?.signal.aborted) {
            throw new Error('Request timed out');
        }
        throw error;
    } finally {
        window.clearTimeout(timeoutId);
    }
}

window.clearPaymentInvoiceForSubmission = function (submissionId: string) {
    // A checkout in another tab can return in a fresh tab and still needs the shared invoice.
    for (const [storage, key] of [['sessionStorage', 'pendingPaymentInvoice'], ['localStorage', 'pendingPaymentInvoicePersistent']] as const) {
        try {
            const raw = window[storage].getItem(key);
            if (!raw) continue;
            const invoice: unknown = JSON.parse(raw);
            const owner = isRecord(invoice) && typeof invoice.submissionId === 'string' ? invoice.submissionId.trim() : '';
            if (!owner || owner === submissionId) window[storage].removeItem(key);
        } catch (_) {
            // Storage may be unavailable. Review also validates invoices before using them.
        }
    }
};

window.getApplicationCheckoutLink = function (result: unknown): string | null {
    if (!isRecord(result) || result.paymentRequired !== true || result.paymentUnavailable === true ||
        typeof result.checkoutLink !== 'string' || !result.checkoutLink.trim()) return null;
    try {
        const url = new URL(result.checkoutLink.trim(), window.location.origin);
        return url.protocol === 'http:' || url.protocol === 'https:' ? url.href : null;
    } catch {
        return null;
    }
};

class InvalidApplicationReceipt extends Error {}

window.applicationSubmissionWarning = function (error: unknown, kind: string, submissionId: string): string {
    const subject = kind === 'edit-request' ? 'change request' : kind === 'result-upload' ? 'results' : 'application';
    const interruption = error instanceof InvalidApplicationReceipt ? '' : 'Your connection was interrupted. ';
    return `${interruption}Your ${subject} may have been received. Submission ID: ${submissionId}. Please contact LWC before trying again.`;
};

// Direct submissions and status recovery return the same ApplicationSubmissionResponse.
// A missing payment decision must never look like a free, completed application.
async function readApplicationReceipt(response: Response): Promise<Record<string, unknown>> {
    const receipt: unknown = await response.json().catch(() => null);
    if (response.status !== 200 || !isRecord(receipt) || receipt.success !== true || typeof receipt.paymentRequired !== 'boolean' ||
        (receipt.paymentUnavailable != null && typeof receipt.paymentUnavailable !== 'boolean') ||
        (receipt.paymentUnavailable && !receipt.paymentRequired)) {
        throw new InvalidApplicationReceipt('The submission response was invalid.');
    }
    if (receipt.paymentRequired && receipt.paymentUnavailable !== true &&
        !(typeof receipt.invoiceId === 'string' && receipt.invoiceId.trim() && window.getApplicationCheckoutLink(receipt))) {
        throw new InvalidApplicationReceipt('The submission response was missing checkout details.');
    }
    window.LwcSiteStats?.trackGoogleKeyEvent?.('application_submit_succeeded');
    return receipt;
}

async function recoverApplicationSubmissionResponse(
    submissionId: string,
    timeoutMs: number
): Promise<Record<string, unknown> | null> {
    const response = await fetchWithApplicationTimeout('/api/application/submission-status', {
        method: 'POST',
        redirect: 'error',
        cache: 'no-store',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ submissionId })
    }, timeoutMs);

    if (response.status === 404) return null;
    if (!response.ok) {
        throw new Error(`Submission recovery failed with HTTP ${response.status}`);
    }

    return readApplicationReceipt(response);
}

window.createApplicationSubmissionPayloadKey = function (applicantData: unknown): string {
    const data = isRecord(applicantData) ? applicantData : {};
    const normalizedPayload = JSON.stringify(data, (key, value: unknown) => {
        if (key === 'proofPics' && Array.isArray(value)) {
            return value.map(proof => typeof proof === 'string'
                ? compactApplicationDataString(proof)
                : proof);
        }
        if (key === 'profilePic' && typeof value === 'string') {
            return compactApplicationDataString(value);
        }
        return value;
    }) ?? '{}';
    return compactApplicationDataString(normalizedPayload);
};

window.createApplicationSubmissionId = function (payloadFingerprint?: string) {
    const normalizedFingerprint = typeof payloadFingerprint === 'string'
        ? payloadFingerprint
        : undefined;
    if (typeof window.__pendingApplicationSubmissionId === 'string'
        && window.__pendingApplicationSubmissionId.length > 0
        && (normalizedFingerprint === undefined
            || window.__pendingApplicationSubmissionFingerprint === normalizedFingerprint)) {
        return window.__pendingApplicationSubmissionId;
    }

    const matches = (item: ApplicationAttempt) => item.payloadFingerprint === normalizedFingerprint
        && (item.submissionKind !== 'full-application' || item.entryId === readApplicationEntryId());
    const latest = readPendingApplicationSubmission();
    const storedSubmission = latest && matches(latest) ? latest : readApplicationAttempts().find(matches);
    if (storedSubmission && normalizedFingerprint !== undefined) {
        window.__pendingApplicationSubmissionId = storedSubmission.submissionId;
        window.__pendingApplicationSubmissionFingerprint = normalizedFingerprint;
        return storedSubmission.submissionId;
    }

    // The receipt also lets this browser recover its checkout after an interrupted request.
    const submissionId = window.crypto.randomUUID?.()
        ?? Array.from(window.crypto.getRandomValues(new Uint8Array(16)), byte => byte.toString(16).padStart(2, '0')).join('');

    window.__pendingApplicationSubmissionId = submissionId;
    if (normalizedFingerprint === undefined) {
        delete window.__pendingApplicationSubmissionFingerprint;
    } else {
        window.__pendingApplicationSubmissionFingerprint = normalizedFingerprint;
    }
    return submissionId;
};

window.rememberPendingApplicationSubmission = function (details) {
    const submissionId = typeof details?.submissionId === 'string' ? details.submissionId.trim() : '';
    const payloadFingerprint = typeof details?.payloadFingerprint === 'string' ? details.payloadFingerprint : '';
    const submissionKind = typeof details?.submissionKind === 'string' ? details.submissionKind.trim() : '';
    if (!submissionId || !payloadFingerprint || !submissionKind) return;

    const pending: PendingApplicationSubmission = {
        submissionId,
        payloadFingerprint,
        submissionKind,
        applicantName: typeof details.applicantName === 'string' ? details.applicantName.trim() || null : null,
        accountEmail: typeof details.accountEmail === 'string' ? details.accountEmail.trim() || null : null,
        entryId: submissionKind === 'full-application' ? readApplicationEntryId()
            : submissionKind === 'result-upload' ? readResultEntryId(details.applicantName) : null,
        createdAt: Date.now()
    };
    window.__pendingApplicationSubmissionId = submissionId;
    window.__pendingApplicationSubmissionFingerprint = payloadFingerprint;
    const attempts = readApplicationAttempts().filter(item => item.submissionId !== submissionId);
    attempts.push({ submissionId, payloadFingerprint, submissionKind, entryId: pending.entryId, createdAt: pending.createdAt });
    saveApplicationAttempts(attempts);
    storePendingApplicationSubmission(pending);
};

window.getPendingApplicationSubmission = function (submissionKind?: string) {
    const pending = readPendingApplicationSubmission();
    if (!pending || (submissionKind && pending.submissionKind !== submissionKind)) return null;
    return pending;
};

window.clearPendingApplicationSubmission = function (submissionId?: string) {
    saveApplicationAttempts(submissionId ? readApplicationAttempts().filter(item => item.submissionId !== submissionId) : []);
    const pending = readPendingApplicationSubmission();
    if (!submissionId || !pending || pending.submissionId === submissionId) {
        try {
            window.localStorage.removeItem(PENDING_APPLICATION_SUBMISSION_STORAGE_KEY);
        } catch (_) {
        }
    }
    if (!submissionId || window.__pendingApplicationSubmissionId === submissionId) {
        delete window.__pendingApplicationSubmissionId;
        delete window.__pendingApplicationSubmissionFingerprint;
    }
};

// A private shortcut to an accepted application. Never put it in the athlete directory.
const APPLICATION_WAIT_KEY = 'applicationInReview';
const APPLICATION_WAIT_LIFETIME_MS = 45 * 24 * 60 * 60 * 1000;
let applicationWait: ApplicationWait | null | undefined;
let applicationExpiry: number | undefined;
let arrivedAthlete: string | undefined;

function normalizeWaitName(value: string): string {
    return value.normalize('NFKD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/\s+/g, ' ').trim();
}

// Cache the small display record, not the contact or the checkout. Typing never
// needs to fetch or decode the stored portrait again.
function refreshApplicationWait(): void {
    const previous = applicationWait;
    applicationWait = null;
    window.clearTimeout(applicationExpiry);
    try {
        const raw = localStorage.getItem(APPLICATION_WAIT_KEY);
        if (raw) {
            let item: unknown;
            try { item = JSON.parse(raw); } catch { /* Discard a damaged record. */ }
            const now = Date.now();
            if (isRecord(item) && typeof item.name === 'string' && item.name.trim() && item.name.length <= 100
                && typeof item.waitId === 'string' && item.waitId && typeof item.sentAt === 'number'
                && item.sentAt <= now && now - item.sentAt < APPLICATION_WAIT_LIFETIME_MS) {
                applicationWait = {
                    waitId: item.waitId, name: item.name.trim(), sentAt: item.sentAt,
                    portrait: typeof item.portrait === 'string' && item.portrait.startsWith('data:image/jpeg;base64,') ? item.portrait : null,
                    flag: typeof item.flag === 'string' ? item.flag : null,
                    profileImageId: typeof item.profileImageId === 'string' && /^[a-f0-9]{64}$/.test(item.profileImageId) ? item.profileImageId : null
                };
                applicationExpiry = window.setTimeout(refreshApplicationWait, Math.min(2147483647, item.sentAt + APPLICATION_WAIT_LIFETIME_MS - now));
            } else localStorage.removeItem(APPLICATION_WAIT_KEY);
        }
    } catch { /* Storage is optional. */ }
    if (previous !== undefined && previous?.waitId !== applicationWait?.waitId) {
        window.dispatchEvent(new Event('lwc-application-wait-change'));
    }
}

function readApplicationWait(): ApplicationWait | null {
    if (applicationWait === undefined) refreshApplicationWait();
    return applicationWait ?? null;
}

window.addEventListener('storage', event => {
    if (applicationWait !== undefined && (!event.key || event.key === APPLICATION_WAIT_KEY)) refreshApplicationWait();
});
window.addEventListener('pageshow', event => {
    if (event.persisted && applicationWait !== undefined) refreshApplicationWait();
});

window.LwcApplicationWait = {
    href: '/review?from=waiting-application',
    read: readApplicationWait,
    remember(name, portrait, flag, receipt) {
        const trimmed = name.trim();
        if (!trimmed || trimmed.length > 100) return null;
        // Pair the shortcut and checkout without persisting another submission ID.
        const waitId = window.crypto.getRandomValues(new Uint32Array(4)).join('-');
        const wait = {
            name: trimmed, sentAt: Date.now(), portrait, flag, waitId,
            profileImageId: receipt?.profileImageId, paymentUnavailable: receipt?.paymentUnavailable, contact: receipt?.contact
        };
        try {
            localStorage.setItem(APPLICATION_WAIT_KEY, JSON.stringify(wait));
        } catch {
            try { localStorage.setItem(APPLICATION_WAIT_KEY, JSON.stringify({ ...wait, portrait: null })); }
            catch { return null; }
        }
        refreshApplicationWait();
        return waitId;
    },
    matches(query, exact) {
        const wait = readApplicationWait();
        if (!wait) return null;
        const name = normalizeWaitName(wait.name);
        const search = normalizeWaitName(query);
        if (!search) return null;
        if (exact) return name === search ? wait : null;
        const words = name.split(' ');
        return search.split(' ').every(term => words.some(word => word.startsWith(term))) ? wait : null;
    },
    reconcile(athletes) {
        const wait = readApplicationWait();
        if (!wait?.profileImageId) return;
        // A display name (even a unique one) cannot establish arrival. Require
        // the approved file to contain this receipt's exact optimized portrait.
        const matches = athletes.filter(athlete => athlete?.ProfileImageId === wait.profileImageId
            && (athlete.Name === wait.name || athlete.DisplayName === wait.name));
        const athlete = matches[0];
        if (matches.length !== 1 || !athlete?.Name || athlete.Disqualification
            || athletes.some(other => other !== athlete && other?.Name === athlete.Name)) return;
        try {
            const current = JSON.parse(localStorage.getItem(APPLICATION_WAIT_KEY) || 'null');
            if (current?.waitId !== wait.waitId) return;
            localStorage.removeItem(APPLICATION_WAIT_KEY);
            applicationWait = null;
            window.clearTimeout(applicationExpiry);
            const key = 'accountEmailFor:' + athlete.Name.trim();
            if (current.contact && !localStorage.getItem(key)) localStorage.setItem(key, current.contact);
            if (!localStorage.getItem('selectedAthleteName') && !sessionStorage.getItem('selectedAthlete')) {
                localStorage.setItem('selectedAthleteName', athlete.Name);
                arrivedAthlete = athlete.Name;
            }
        } catch { /* No automatic selection if storage is unavailable. */ }
    },
    takeArrival(name) {
        if (name !== arrivedAthlete) return false;
        arrivedAthlete = undefined;
        return true;
    }
};

function matchesSubmissionEntry(pending: PendingApplicationSubmission): boolean {
    if (pending.submissionKind === 'full-application') return pending.entryId === readApplicationEntryId();
    if (pending.submissionKind === 'result-upload') {
        return !!pending.entryId && pending.entryId === readResultEntryId(pending.applicantName);
    }
    return true;
}

window.tryRecoverPendingApplicationSubmission = async function (submissionKind: string) {
    const pending = window.getPendingApplicationSubmission(submissionKind);
    if (!pending || !matchesSubmissionEntry(pending)) return null;

    const submitResult = await recoverApplicationSubmissionResponse(
        pending.submissionId,
        window.APPLICATION_SUBMISSION_TIMEOUT_MS || 310000);
    if (!submitResult) return null;

    // Another tab may have finished or replaced this request during the lookup.
    const current = window.getPendingApplicationSubmission(submissionKind);
    if (current?.submissionId !== pending.submissionId
        || current.entryId !== pending.entryId || !matchesSubmissionEntry(pending)) return null;
    return { pending, submitResult };
};

// Keep aligned with ApplicationUploadLimitMiddleware and the public proxy.
const maxApplicationBodyBytes = 50 * 1024 * 1024;
const applicationSizeError = 'These files exceed the 50 MB upload limit. Your selections are still here. Remove duplicate pages or choose smaller files, then try again.';

window.submitApplicationWithRecovery = async function (applicantData: unknown, timeoutMs?: number) {
    const data = isRecord(applicantData) ? applicantData : {};
    const submissionId = typeof data.submissionId === 'string' ? data.submissionId : '';
    const requestTimeout = Number.isFinite(timeoutMs) && Number(timeoutMs) > 0
        ? Number(timeoutMs)
        : window.APPLICATION_SUBMISSION_TIMEOUT_MS || 310000;
    const body = JSON.stringify(data);
    // Measure the actual UTF-8 JSON, including base64 and profile data. Character
    // counts alone undercount non-ASCII text. Do not mutate the selected proofs.
    if (new Blob([body]).size > maxApplicationBodyBytes) {
        return {
            ok: false,
            response: new Response(applicationSizeError, { status: 413 }),
            submitResult: null,
            recovered: false
        };
    }
    const requestInit: RequestInit = {
        method: 'POST',
        redirect: 'error',
        headers: { 'Content-Type': 'application/json' },
        body
    };
    let lastResponse: Response | null = null;
    let lastError: unknown = null;

    for (let attempt = 0; attempt < 2; attempt++) {
        const ticket = await window.formTicket('/api/application/application');
        try {
            const response = await fetchWithApplicationTimeout(
                '/api/application/application',
                { ...requestInit, headers: { ...requestInit.headers, ...ticket } },
                requestTimeout);
            lastResponse = response;

            if (response.ok) {
                const submitResult = await readApplicationReceipt(response);
                return { ok: true, response, submitResult, recovered: false };
            }

            if (response.status !== 408 && response.status < 500) {
                return { ok: false, response, submitResult: null, recovered: false };
            }
        } catch (error) {
            lastError = error;
        }

        if (submissionId) {
            try {
                const recovered = await recoverApplicationSubmissionResponse(submissionId, requestTimeout);
                if (recovered) {
                    return { ok: true, response: null, submitResult: recovered, recovered: true };
                }
            } catch (error) {
                lastError = error;
            }
        }
    }

    if (lastResponse && !lastResponse.ok) {
        return { ok: false, response: lastResponse, submitResult: null, recovered: false };
    }
    throw lastError || new Error('Application submission failed.');
};

window.APPLICATION_SUBMISSION_TIMEOUT_MS = 310000;
window.APPLICATION_SUBMISSION_REPORT_TIMEOUT_MS = 2500;

window.isProfileImageDataUrl = function (value: unknown): value is string {
    return typeof value === 'string' && /^data:image\/[^;,]+;base64,.+$/s.test(value);
};

window.focusProfileImageRecovery = async function (control, feedback) {
    control.focus({ preventScroll: true });
    let interrupted = false;
    const cancel = () => { interrupted = true; };
    const events = ['pointerdown', 'wheel', 'keydown', 'touchstart'];
    events.forEach(event => window.addEventListener(event, cancel, { once: true, passive: true }));
    try {
        // Stage transitions and the feedback animation can change the scroll
        // range. Reveal the replacement control after their final layout.
        await Promise.allSettled(document.getAnimations()
            .filter(animation => animation.effect?.getComputedTiming().endTime !== Infinity)
            .map(animation => animation.finished));
        if (interrupted || document.activeElement !== control || feedback.hidden || !control.isConnected) return;
        feedback.scrollIntoView({ block: 'center', behavior: 'instant' });
        window.LwcFlowActionDock?.ensureClear?.(control.parentElement, {
            includeNextVisibleSibling: true, margin: 16, behavior: 'auto'
        });
    } finally {
        events.forEach(event => window.removeEventListener(event, cancel));
    }
};

// A picture or proof file that cannot be used is marked on the control that
// picked it, with the reason beside it, as an invalid field is.
window.showUploadProblem = function (control, feedback, message, focus = true) {
    window.clearUploadProblem(feedback);
    // Making the same mistake again marks the control again.
    control.setAttribute('aria-invalid', 'true');
    feedback.hidden = false;
    feedback.textContent = message;
    if (!focus) return;
    control.focus({ preventScroll: true });
    void revealUploadProblem(control, feedback);
};

window.clearUploadProblem = function (feedback) {
    if (feedback.hidden && !feedback.textContent) return;
    document.querySelectorAll(`[aria-invalid="true"][aria-describedby~="${feedback.id}"]`)
        .forEach(control => control.setAttribute('aria-invalid', 'false'));
    feedback.textContent = '';
    feedback.hidden = true;
};

async function revealUploadProblem(control: HTMLElement, feedback: HTMLElement): Promise<void> {
    if (control.closest('[role="dialog"]')) {
        // A short crop dialog scrolls by itself; the page behind it stays put.
        feedback.scrollIntoView({ block: 'nearest', behavior: 'instant' });
        control.scrollIntoView({ block: 'nearest', behavior: 'instant' });
        return;
    }
    const startedAt = window.scrollY;
    // The sentence opens its own space, which can also move the action dock.
    await Promise.allSettled([control, feedback].flatMap(element => element.getAnimations())
        .map(animation => animation.finished));
    if (document.activeElement !== control || feedback.hidden || Math.abs(window.scrollY - startedAt) > 1) return;
    window.LwcFlowActionDock?.ensureClear?.(control, {
        feedback,
        behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth'
    });
}

window.readApplicationError = async function (response) {
    // Proxies can return an HTML 413 instead of the application's JSON response.
    if (response?.status === 413) return { message: applicationSizeError, field: null };
    const fallback = response && response.statusText
        ? response.statusText
        : response && Number.isFinite(response.status)
            ? `HTTP ${response.status}`
            : 'Request failed';
    let text = '';
    try {
        text = response ? await response.text() : '';
    } catch (_) {
        return { message: fallback, field: null };
    }
    let field: 'profilePic' | null = null;
    try {
        const problem: unknown = JSON.parse(text);
        if (response?.status === 400 && isRecord(problem) && problem.field === 'profilePic') field = 'profilePic';
    } catch (_) { }
    return { message: window.extractApplicationErrorMessage(text, fallback), field };
};

window.readApplicationErrorMessage = async function (response) {
    return (await window.readApplicationError(response)).message;
};

window.extractApplicationErrorMessage = function (text, fallback) {
    const raw = String(text || '').trim();
    if (!raw) return fallback || 'Request failed';
    if (/^(?:<!doctype\s+html\b|<html[\s>])/i.test(raw)) return fallback || 'Request failed';
    const collectMessages = function (values: readonly unknown[]): string[] {
        return values
            .flatMap<unknown>(value => Array.isArray(value) ? value : [value])
            .filter((value): value is string => typeof value === 'string')
            .map(value => value.trim())
            .filter(Boolean);
    };

    try {
        const data: unknown = JSON.parse(raw);
        if (typeof data === 'string' && data.trim()) {
            return data.trim();
        }

        if (isRecord(data) && typeof data.message === 'string' && data.message.trim()) {
            return data.message.trim();
        }

        if (isRecord(data) && typeof data.detail === 'string' && data.detail.trim()) {
            return data.detail.trim();
        }

        if (isRecord(data) && isRecord(data.errors)) {
            const messages = collectMessages(Object.values(data.errors));
            if (messages.length) return messages.join('\n');
        }

        if (Array.isArray(data)) {
            const messages = collectMessages(data);
            if (messages.length) return messages.join('\n');
        }

        if (isRecord(data) && typeof data.title === 'string' && data.title.trim()) {
            return data.title.trim();
        }

        if (isRecord(data)) {
            const messages = collectMessages(Object.values(data));
            if (messages.length) return messages.join('\n');
        }
    } catch (_) {
        return raw;
    }

    return fallback || raw || 'Request failed';
};

window.buildApplicationSubmissionReport = function (applicantData, submissionId, phase, submissionKind, error) {
    const data = isRecord(applicantData) ? applicantData : {};
    const proofs: readonly unknown[] = Array.isArray(data.proofPics) ? data.proofPics : [];
    const profilePic = typeof data.profilePic === 'string' && data.profilePic.startsWith('data:')
        ? data.profilePic
        : null;
    let jsonBodyLength = null;
    try {
        let omittedDataLength = 0;
        const skeleton = JSON.stringify(data, (key, value: unknown) => {
            if (key === 'proofPics' && Array.isArray(value)) {
                return value.map(proof => {
                    if (typeof proof !== 'string') return proof;
                    omittedDataLength += proof.length;
                    return '';
                });
            }
            if (key === 'profilePic' && typeof value === 'string') {
                omittedDataLength += value.length;
                return '';
            }
            return value;
        });
        jsonBodyLength = skeleton.length + omittedDataLength;
    } catch (_) {
        jsonBodyLength = null;
    }

    return {
        submissionId,
        phase,
        pagePath: window.location.pathname,
        submissionKind,
        proofCount: proofs.length,
        proofDataUrlLengths: proofs.map(value => typeof value === 'string' ? value.length : 0),
        profilePicDataUrlLength: profilePic ? profilePic.length : null,
        jsonBodyLength,
        errorType: submissionErrorType(error)
    };
};

window.sendApplicationSubmissionReport = async function (report) {
    if (!report || !report.submissionId) {
        return;
    }

    let body;
    try {
        body = JSON.stringify(report);
    } catch (_) {
        return;
    }

    const timeoutMs = window.APPLICATION_SUBMISSION_REPORT_TIMEOUT_MS || 2500;
    const controller = typeof AbortController !== 'undefined' ? new AbortController() : null;
    const timer = controller
        ? window.setTimeout(() => controller.abort(), timeoutMs)
        : null;

    try {
        await fetch('/api/application/submission-report', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body,
            keepalive: body.length < 60000,
            ...(controller ? { signal: controller.signal } : {})
        });
    } catch (_) {
        // Best-effort diagnostics must never block an application attempt.
    } finally {
        if (timer) window.clearTimeout(timer);
    }
};

window.trySendApplicationSubmissionReport = function (applicantData, submissionId, phase, submissionKind, error) {
    try {
        if (typeof window.buildApplicationSubmissionReport !== 'function'
            || typeof window.sendApplicationSubmissionReport !== 'function') {
            return;
        }

        const report = window.buildApplicationSubmissionReport(applicantData, submissionId, phase, submissionKind, error);
        void window.sendApplicationSubmissionReport(report);
    } catch (_) {
        // Best-effort diagnostics must never block or reset an application attempt.
    }
};

function isHypotheticalRankNearbyItem(value: unknown): value is HypotheticalRankNearbyItem {
    if (!isRecord(value)) return false;
    return (value.rank === undefined || typeof value.rank === 'number')
        && (value.name === undefined || typeof value.name === 'string')
        && (value.category === undefined || typeof value.category === 'string')
        && (value.ageDifference === undefined || typeof value.ageDifference === 'number')
        && (value.isHypothetical === undefined || typeof value.isHypothetical === 'boolean');
}

function isHypotheticalRankResult(value: unknown): value is HypotheticalRankResult {
    if (!isRecord(value)
        || typeof value.rank !== 'number'
        || typeof value.fieldSize !== 'number') {
        return false;
    }

    return (value.currentFieldSize === undefined || typeof value.currentFieldSize === 'number')
        && (value.category === undefined || typeof value.category === 'string')
        && (value.leagueName === undefined || typeof value.leagueName === 'string')
        && (value.nearby === undefined
            || (Array.isArray(value.nearby) && value.nearby.every(isHypotheticalRankNearbyItem)));
}

window.updateHypotheticalRankResult = async function (options) {
    const container = document.getElementById(options && options.containerId);
    if (!container) return;

    const requestId = (window.__hypotheticalRankRequestSequence || 0) + 1;
    window.__hypotheticalRankRequestSequence = requestId;
    container.__hypotheticalRankRequestId = requestId;
    const isCurrentRequest = () => container.__hypotheticalRankRequestId === requestId;

    const payload = {
        calculator: options.calculator,
        chronologicalAge: options.chronologicalAge,
        biologicalAge: options.biologicalAge,
        birthYear: options.birthYear,
        birthMonth: options.birthMonth,
        birthDay: options.birthDay
    };

    if (!payload.calculator ||
        !Number.isFinite(payload.chronologicalAge) ||
        !Number.isFinite(payload.biologicalAge) ||
        !Number.isInteger(payload.birthYear) ||
        !Number.isInteger(payload.birthMonth) ||
        !Number.isInteger(payload.birthDay)) {
        container.hidden = true;
        container.removeAttribute('aria-busy');
        return;
    }

    container.hidden = false;
    container.setAttribute('aria-busy', 'true');
    container.innerHTML = '<div class="bioage-rank-pending">Checking the current leaderboard...</div>';

    const timeoutMs = 10000;
    const controller = typeof AbortController !== 'undefined' ? new AbortController() : null;
    const timer = controller
        ? window.setTimeout(() => controller.abort(), timeoutMs)
        : null;

    try {
        const response = await fetch('/api/data/hypothetical-rank', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(payload),
            ...(controller ? { signal: controller.signal } : {})
        });

        if (!response.ok) throw new Error('Rank lookup failed.');
        const result: unknown = await response.json();
        if (!isCurrentRequest()) return;

        window.renderHypotheticalRankResult(container, result);
    } catch (_) {
        if (isCurrentRequest()) {
            container.hidden = true;
        }
    } finally {
        if (timer) window.clearTimeout(timer);
        if (isCurrentRequest()) {
            container.removeAttribute('aria-busy');
        }
    }
};

window.renderHypotheticalRankResult = function (container, result) {
    if (!container || !isHypotheticalRankResult(result)
        || !Number.isFinite(result.rank)
        || !Number.isFinite(result.fieldSize)) {
        if (container) container.hidden = true;
        return;
    }

    const rank = Math.round(result.rank);
    const fieldSize = Math.round(result.fieldSize);
    const currentFieldSize = typeof result.currentFieldSize === 'number'
        && Number.isFinite(result.currentFieldSize)
        ? Math.round(result.currentFieldSize)
        : Math.max(0, fieldSize - 1);
    const category = escapeHTML(result.category || '');
    const leagueName = escapeHTML(result.leagueName || 'Ultimate League');
    const nearby = Array.isArray(result.nearby) ? result.nearby : [];

    const nearbyHtml = nearby.map(item => {
        const place = typeof item.rank === 'number' && Number.isFinite(item.rank)
            ? Math.round(item.rank)
            : '';
        const name = escapeHTML(item.isHypothetical ? 'You' : (item.name || ''));
        const itemCategory = item.category ? ` · ${escapeHTML(item.category)}` : '';
        const diff = typeof item.ageDifference === 'number' && Number.isFinite(item.ageDifference)
            ? `${item.ageDifference > 0 ? '+' : ''}${item.ageDifference.toFixed(1)}y`
            : '';
        return `<li class="${item.isHypothetical ? 'is-you' : ''}">
            <span class="rank-place">#${place}</span>
            <span class="rank-name">${name}${itemCategory}</span>
            <span class="rank-diff">${diff}</span>
        </li>`;
    }).join('');

    container.hidden = false;
    container.innerHTML = `
        <div class="bioage-rank-summary">
            <div class="bioage-rank-number">#${rank}</div>
            <div>
                <div class="bioage-rank-label">Hypothetical rank</div>
                <div class="bioage-rank-context">
                    <strong>${leagueName}</strong>${category ? ` · ${category}` : ''} · ${rank} of ${fieldSize}
                </div>
                <div class="bioage-rank-context">Current field: ${currentFieldSize}</div>
            </div>
        </div>
        ${nearbyHtml ? `<ol class="bioage-rank-nearby">${nearbyHtml}</ol>` : ''}
    `;
};

// Local receipt for this browser's selected athlete. Upload success is not a
// review decision. Retire the reminder only when the submitted values appear,
// on an athlete switch, or after 45 days. Never put lab values in local storage.
const RESULT_WAIT_KEY = 'resultsInReview';
const RESULT_WAIT_LIFETIME_MS = 45 * 24 * 60 * 60 * 1000;
const resultWaitDateFormat = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
let resultWaits: ResultWait[] = [];
let resultExpiryTimer = 0;

function validDrawDate(date: unknown): date is string {
    if (typeof date !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(date)) return false;
    const parsed = new Date(date);
    const today = new Date();
    return Number.isFinite(parsed.getTime()) && parsed.toISOString().startsWith(date)
        && parsed.getTime() <= Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
}

function isResultClock(clock: unknown): clock is ResultWaitClock {
    return clock === 'pheno' || clock === 'bortz';
}

function selectedResultAthlete(): string | null {
    try {
        const saved = localStorage.getItem('selectedAthleteName');
        const selected: unknown = JSON.parse(sessionStorage.getItem('selectedAthlete') || 'null');
        if (selected === null) return saved;
        if (!isRecord(selected) || selected.Disqualification || typeof selected.Name !== 'string') return null;
        return saved && saved !== selected.Name ? null : selected.Name;
    } catch { return null; }
}

function saveResultWaits(waits: ResultWait[]): void {
    try {
        if (waits.length) localStorage.setItem(RESULT_WAIT_KEY, JSON.stringify(waits));
        else localStorage.removeItem(RESULT_WAIT_KEY);
    } catch { /* Best effort. Storage must never block the confirmation. */ }
}

function readResultWaits(): ResultWait[] {
    try {
        const raw = localStorage.getItem(RESULT_WAIT_KEY);
        if (!raw) return [];
        const stored: unknown = JSON.parse(raw);
        if (!Array.isArray(stored)) {
            saveResultWaits([]);
            return [];
        }
        const name = selectedResultAthlete();
        const now = Date.now();
        const waits = stored.filter((item): item is ResultWait => isRecord(item)
            && typeof item.name === 'string' && item.name === name && validDrawDate(item.date)
            && typeof item.sentAt === 'number' && item.sentAt <= now && now - item.sentAt < RESULT_WAIT_LIFETIME_MS
            && Array.isArray(item.clocks) && item.clocks.length > 0 && item.clocks.every(isResultClock)
            && typeof item.receipt === 'string' && Array.isArray(item.panels) && item.panels.length > 0
            && item.panels.every(panel => isRecord(panel) && typeof panel.signature === 'string'
                && typeof panel.prior === 'number' && Number.isInteger(panel.prior) && panel.prior >= 0
                && Array.isArray(panel.keys) && panel.keys.length > 0 && panel.keys.every(key => typeof key === 'string')));
        // An older tab may still have a different athlete's session.
        if (name && waits.length !== stored.length) saveResultWaits(waits);
        return waits.sort((a, b) => b.sentAt - a.sentAt || b.date.localeCompare(a.date));
    } catch { return []; }
}

function panelSignature(draw: Record<string, unknown>, keys: string[]): string {
    return compactApplicationDataString(JSON.stringify(keys.map(key => [key, Number(draw[key])])));
}

// Corrections can be partial. Compare only the submitted measurements in
// a single public record. Previously published identical draws don't count.
function matchingPanels(records: unknown, date: string, keys: string[], signature: string): number {
    if (!Array.isArray(records)) return 0;
    return records.filter(record => isRecord(record) && window.biomarkerTestDay(record.Date) === date
        && keys.every(key => typeof record[key] === 'number' && Number.isFinite(record[key]))
        && panelSignature(record, keys) === signature).length;
}

function rememberResult(athlete: { Name: string; Biomarkers?: unknown }, clocks: string[], draws: unknown[],
    submissionId: string, sentAt = Date.now()): void {
    const name = athlete.Name;
    const kept = [...new Set(clocks.filter(isResultClock))];
    if (!name || name !== selectedResultAthlete() || !submissionId || !kept.length || !Array.isArray(draws)) return;
    const waits = readResultWaits();
    const receipt = compactApplicationDataString(submissionId);
    const submitted = new Map<string, ResultWait>();
    for (const draw of draws) {
        if (!isRecord(draw) || !validDrawDate(draw.Date)) continue;
        const date = draw.Date;
        const keys = Object.keys(draw).filter(key => key !== 'Date' && draw[key] != null
            && String(draw[key]).trim() && Number.isFinite(Number(draw[key]))).sort();
        if (!keys.length) continue;
        const signature = panelSignature(draw, keys);
        const prior = matchingPanels(athlete.Biomarkers, date, keys, signature);
        const wait = submitted.get(date) ?? { name, date, clocks: kept, sentAt, receipt, panels: [] };
        wait.panels.push({ keys, signature, prior });
        submitted.set(date, wait);
    }
    if (!submitted.size) return;
    for (const wait of waits) {
        if (wait.sentAt > sentAt || wait.receipt === receipt) submitted.delete(wait.date);
    }
    saveResultWaits([...waits.filter(wait => !submitted.has(wait.date)), ...submitted.values()]);
    refreshResultWaits();
}

function reconcileResults(athletes: unknown): void {
    if (!resultWaits.length || !Array.isArray(athletes)) return;
    const waits = readResultWaits();
    const name = waits[0]?.name;
    if (!name) return;
    const matching = athletes.filter(entry => isRecord(entry) && entry.Name === name);
    const athlete: unknown = matching[0];
    if (matching.length !== 1 || !isRecord(athlete) || athlete.Disqualification) return;
    const remaining = waits.filter(wait => wait.name !== athlete.Name || !wait.panels.every(panel =>
        matchingPanels(athlete.Biomarkers, wait.date, panel.keys, panel.signature) > panel.prior));
    if (remaining.length !== waits.length) {
        saveResultWaits(remaining);
        refreshResultWaits();
    }
}

function resultReceipt(review = false): string | null {
    try {
        const current: unknown = JSON.parse(sessionStorage.getItem('reviewSubmission') || 'null');
        if (!isRecord(current) || current.kind !== 'result' || typeof current.id !== 'string' || !current.id) return null;
        if (review && history.state?.lwcReview?.receiptId !== current.id) return null;
        return compactApplicationDataString(current.id);
    } catch { return null; }
}

function resultFor(name: string | undefined, clock?: ResultWaitClock, date?: string): ResultWait | undefined {
    return resultWaits.find(wait => wait.name === name && (!clock || wait.clocks.includes(clock)) && (!date || wait.date === date));
}

function setResultMark(host: Element | null, place: string, wait?: ResultWait,
    options: { dated?: boolean; link?: boolean; before?: Element | null } = {}): void {
    if (!host) return;
    const existing = host.querySelector<HTMLElement>(':scope > .result-wait-mark');
    if (!wait) {
        existing?.remove();
        return;
    }
    if (existing?.dataset.date === wait.date && (existing instanceof HTMLAnchorElement) === !!options.link) return;
    const mark = document.createElement(options.link ? 'a' : 'span');
    mark.className = 'result-wait-mark' + (options.dated ? ' result-wait-mark--dated' : '');
    mark.dataset.place = place;
    mark.dataset.date = wait.date;
    const date = resultWaitDateFormat.format(new Date(wait.date));
    if (mark instanceof HTMLAnchorElement) {
        mark.href = '/review?from=proof-upload';
        if (place === 'dashboard') mark.dataset.dashboardDestination = '/review';
    }
    else mark.setAttribute('role', 'img');
    mark.setAttribute('aria-label', 'Result review · ' + date);
    mark.innerHTML = '<i class="fas fa-hourglass-half" aria-hidden="true"></i>'
        + (options.dated ? '<time datetime="' + wait.date + '" aria-hidden="true">' + date + '</time>' : '');
    if (existing) existing.replaceWith(mark);
    else host.insertBefore(mark, options.before ?? null);
}

function renderResultForm(): void {
    const head = document.querySelector<HTMLElement>('.bioage-update-head');
    if (!head) return;
    const clock = head.closest('#bortzAgeForm') ? 'bortz' : 'pheno';
    const name = head.dataset.athlete;
    const text = head.querySelector('.bioage-update-head-text');
    const wait = resultFor(name, clock);
    setResultMark(text, 'form', wait, { dated: true, before: text?.querySelector('#mainInstructions') ?? null });
    head.classList.toggle('has-result-wait', !!wait);
    const input = document.querySelector<HTMLInputElement>('#blood-draw-date');
    const control = input?.closest('.blood-draw-date-control') ?? null;
    const sent = input?.value ? resultFor(name, clock, input.value) : undefined;
    setResultMark(control, 'field', sent);
    control?.classList.toggle('is-result-sent', !!sent);
}

function renderResultProfile(): void {
    const profile = document.getElementById('athlete-profile');
    if (!profile) return;
    const name = profile.dataset.athlete;
    const wait = resultFor(name);
    setResultMark(profile.querySelector('.portrait-wrapper'), 'profile', wait);
    profile.classList.toggle('has-result-wait', !!wait);
    const clock = document.getElementById('ageTabPheno')?.getAttribute('aria-selected') === 'true' ? 'pheno' : 'bortz';
    setResultMark(document.getElementById('ageResultPicker'), 'picker', resultFor(name, clock), { dated: true });
}

function renderResultMenu(): void {
    const crest = document.querySelector('.play-menu-crest');
    const portrait = crest?.querySelector<HTMLElement>('.play-crest-portrait');
    const wait = resultFor(portrait?.dataset.athlete);
    setResultMark(crest, 'crest', wait);
    crest?.classList.toggle('has-result-wait', !!wait);
    const card = document.querySelector<HTMLElement>('.play-dashboard-card');
    const dashboard = resultFor(card?.dataset.athlete);
    setResultMark(card, 'dashboard', dashboard, { dated: true, link: !!dashboard && dashboard.receipt === resultReceipt() });
    card?.classList.toggle('has-result-wait', !!dashboard);
}

// Mobile search moves the existing cells between different rows. Keep the
// mark with the portrait so switching athletes also clears a filtered result.
let markedPortrait: Element | null = null;
function renderResultRow(row: HTMLElement): void {
    const wait = resultFor(row.dataset.athleteName);
    if (!wait) return;
    markedPortrait = row.querySelector('.portrait-wrapper');
    setResultMark(markedPortrait, 'row', wait);
}

function refreshResultWaits(): void {
    const previous = resultWaits;
    resultWaits = readResultWaits();
    if (!previous.length && !resultWaits.length) return;
    window.clearTimeout(resultExpiryTimer);
    if (resultWaits.length) {
        const expiry = Math.min(...resultWaits.map(wait => wait.sentAt)) + RESULT_WAIT_LIFETIME_MS;
        resultExpiryTimer = window.setTimeout(refreshResultWaits, Math.min(2147483647, expiry - Date.now()));
    }
    const review = document.querySelector('.application-review-panel[data-review-kind="result"] .application-review-head');
    if (review) {
        const receipt = resultReceipt(true);
        setResultMark(review, 'review', resultWaits.find(wait => wait.receipt === receipt), { dated: true });
    }
    renderResultMenu();
    renderResultForm();
    renderResultProfile();
    const name = resultWaits[0]?.name;
    if (markedPortrait && (!name || markedPortrait.closest<HTMLElement>('tr')?.dataset.athleteName !== name)) {
        setResultMark(markedPortrait, 'row');
        markedPortrait = null;
    }
    if (name) {
        const row = document.querySelector<HTMLElement>('.leaderboard tr[data-athlete-name="' + CSS.escape(name) + '"]');
        if (row) renderResultRow(row);
    }
}

window.LwcResultWait = {
    remember: rememberResult, read: readResultWaits, reconcile: reconcileResults,
    menu() { if (resultWaits.length) renderResultMenu(); },
    form() { if (resultWaits.length) renderResultForm(); },
    profile() { if (resultWaits.length) renderResultProfile(); },
    row(row) { if (resultWaits.length) renderResultRow(row); }
};
window.addEventListener('storage', event => {
    if (!event.key || event.key === RESULT_WAIT_KEY || event.key === 'selectedAthleteName') refreshResultWaits();
});
window.addEventListener('pageshow', event => { if (event.persisted) refreshResultWaits(); });
if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', refreshResultWaits, { once: true });
else refreshResultWaits();

export {};
