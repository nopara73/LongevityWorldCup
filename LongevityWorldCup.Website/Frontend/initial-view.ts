interface InitialViewApi {
    prepare(): void;
    complete(options?: { animate?: boolean }): void;
    hold(): void;
    fail(): void;
    reload(): void;
    cameFrom(path: string | null): boolean;
    run(initialize: () => void | Promise<void>): Promise<void>;
    keepsPlace(): boolean;
}

interface Window {
    LwcInitialView: InitialViewApi;
}

(function () {
    const documentRoot = document.documentElement;
    let deadline = 0;
    let recoveryObserver: MutationObserver | null = null;
    let revealTimer = 0;
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
    const revealAnimations = new Set<Animation>();

    function stopReveal(): void {
        window.clearTimeout(revealTimer);
        revealAnimations.forEach(animation => animation.cancel());
        revealAnimations.clear();
        delete documentRoot.dataset.lwcRevealed;
    }

    reducedMotion.addEventListener('change', event => {
        if (event.matches) stopReveal();
    });

    // A phone reloads a page it put away, and a return from another page can
    // reload it too. The task is still hidden while its draft comes back, so
    // the browser finds no room to restore the place. Put the visitor back at
    // the field they left, when the restored task shows it again, unless they
    // have already moved on. A different step opens at its top, as before.
    interface Place { readonly id: string; readonly offset: number }
    const placeKey = 'lwc-initial-view-place:' + location.pathname + location.search;
    const arrival = (performance.getEntriesByType?.('navigation')[0] as PerformanceNavigationTiming | undefined)?.type;
    let returnTo: Place | null = arrival === 'reload' || arrival === 'back_forward' ? readPlace() : null;
    let keptPlace = false;
    function readPlace(): Place | null {
        try {
            const place = JSON.parse(sessionStorage.getItem(placeKey) || 'null') as Partial<Place> | null;
            return typeof place?.id === 'string' && Number.isFinite(place.offset) ? place as Place : null;
        } catch { return null; }
    }
    function placeAnchor(): HTMLElement | null {
        const active = document.activeElement;
        const onScreen = (element: Element): boolean => {
            const rect = element.getBoundingClientRect();
            return rect.bottom > 0 && rect.top < window.innerHeight;
        };
        if (active instanceof HTMLElement && active.id && active.closest('.initial-view-main') && onScreen(active)) return active;
        // Otherwise the named element nearest mid-screen, not a whole section.
        let nearest: HTMLElement | null = null;
        let distance = Infinity;
        for (const element of document.querySelectorAll<HTMLElement>('.initial-view-main [id]')) {
            const rect = element.getBoundingClientRect();
            if (!rect.height || rect.height > window.innerHeight || !onScreen(element)) continue;
            const offCentre = Math.abs(rect.top + rect.height / 2 - window.innerHeight / 2);
            if (offCentre < distance) [nearest, distance] = [element, offCentre];
        }
        return nearest;
    }
    function savePlace(): void {
        const anchor = window.scrollY > 0 ? placeAnchor() : null;
        try {
            if (anchor) sessionStorage.setItem(placeKey, JSON.stringify({ id: anchor.id, offset: Math.round(anchor.getBoundingClientRect().top) }));
            else sessionStorage.removeItem(placeKey);
        } catch { /* Storage is optional. */ }
    }
    window.addEventListener('pagehide', savePlace);
    document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'hidden') savePlace();
    });
    let placeFrame = 0;
    function releasePlace(): void {
        returnTo = null;
        window.cancelAnimationFrame(placeFrame);
        placeFrame = 0;
    }
    for (const type of ['wheel', 'touchmove', 'pointerdown', 'keydown']) {
        window.addEventListener(type, releasePlace, { capture: true, once: true, passive: true });
    }
    function restorePlace(): void {
        const place = returnTo;
        returnTo = null;
        const anchor = place ? document.getElementById(place.id) : null;
        if (!place || !anchor?.getClientRects().length) return;
        keptPlace = true;
        // The docked bar's room and late icon glyphs still move the field after
        // the reveal. Hold it at its height until they settle, or until the
        // visitor takes over.
        const start = performance.now();
        let fontsReady = false;
        document.fonts?.ready.then(() => { fontsReady = true; }, () => { fontsReady = true; });
        const keep = (): void => {
            const drift = anchor.getBoundingClientRect().top - place.offset;
            if (Math.abs(drift) >= 1) window.scrollBy({ top: drift, left: 0, behavior: 'instant' });
            const elapsed = performance.now() - start;
            placeFrame = elapsed < 1000 || (!fontsReady && elapsed < 4000) ? window.requestAnimationFrame(keep) : 0;
        };
        keep();
    }

    function hold(): void {
        window.clearTimeout(deadline);
        deadline = 0;
        recoveryObserver?.disconnect();
        recoveryObserver = null;
    }

    function prepare(): void {
        stopReveal();
        documentRoot.dataset.initialView = 'pending';
        document.querySelectorAll<HTMLElement>('.initial-view-main').forEach(view => {
            view.setAttribute('aria-busy', 'true');
        });
        // A cached view already has controls and computed styles. Refresh them
        // before a reload freezes that document while its replacement loads.
        window.LwcFlowActionDock?.refreshNow?.();
        hold();
        // A missing script or stalled module must not leave an indefinite blank
        // task. Keep its defaults hidden and offer a reload without losing data.
        deadline = window.setTimeout(fail, 15000);
    }

    // A resolved task fades in over its placeholder instead of replacing it in
    // one frame. Input is never blocked; reduced motion skips the handover.
    function reveal(): void {
        stopReveal();
        if (reducedMotion.matches) return;
        documentRoot.dataset.lwcRevealed = '';
        const style = getComputedStyle(documentRoot);
        const duration = parseFloat(style.getPropertyValue('--lwc-duration-normal')) || 220;
        const easing = style.getPropertyValue('--lwc-ease').trim() || 'ease';
        // Animations compose over each panel's own CSS motion without restarting it.
        document.querySelectorAll<HTMLElement>('.initial-view-main > :not(.initial-view-recovery, .play-start-panel, [hidden])').forEach(panel => {
            const animation = panel.animate?.([{ opacity: 0 }, { opacity: 1 }], { duration, easing });
            if (!animation) return;
            revealAnimations.add(animation);
            const release = (): void => { revealAnimations.delete(animation); };
            void animation.finished.then(release, release);
        });
        revealTimer = window.setTimeout(() => {
            delete documentRoot.dataset.lwcRevealed;
        }, duration + 80);
    }

    function complete({ animate = true }: { animate?: boolean } = {}): void {
        hold();
        if (animate && documentRoot.dataset.initialView === 'pending') reveal();
        delete documentRoot.dataset.initialView;
        document.querySelectorAll<HTMLElement>('.initial-view-main').forEach(view => {
            view.setAttribute('aria-busy', 'false');
            view.querySelector('.initial-view-recovery')?.remove();
        });
        window.LwcFlowActionDock?.refreshNow?.();
        // After the dock has taken its place, before anything is painted.
        restorePlace();
    }

    function reload(): void {
        prepare();
        // Paint the loading state before navigation freezes a cached document.
        window.requestAnimationFrame(() => {
            window.requestAnimationFrame(() => window.location.reload());
        });
    }

    function fail(): void {
        hold();
        if (documentRoot.dataset.initialView !== 'pending' && documentRoot.dataset.initialView !== 'failed') return;
        documentRoot.dataset.initialView = 'failed';
        const views = document.querySelectorAll<HTMLElement>('.initial-view-main');
        if (!views.length) {
            // The head can time out before parsing reaches the task. Mount
            // recovery when it arrives, even if later scripts still block DCL.
            recoveryObserver = new MutationObserver(() => {
                if (document.querySelector('.initial-view-main')) fail();
            });
            recoveryObserver.observe(documentRoot, { childList: true, subtree: true });
        }
        views.forEach(view => {
            view.setAttribute('aria-busy', 'false');
            if (view.querySelector('.initial-view-recovery')) return;
            const recovery = document.createElement('section');
            recovery.className = 'initial-view-recovery';
            recovery.setAttribute('role', 'alert');
            const message = document.createElement('p');
            message.textContent = 'This page couldn’t load.';
            const retry = document.createElement('button');
            retry.type = 'button';
            retry.textContent = 'Retry';
            retry.addEventListener('click', () => window.location.reload());
            recovery.append(message, retry);
            view.append(recovery);
        });
    }

    async function run(initialize: () => void | Promise<void>): Promise<void> {
        // The shared head waits for the DOM and the page's imports. Internal
        // tools without that head already run from their own DOM listener.
        if (window.pageReady && !await window.pageReady) {
            // Fresh calculators have no stored content to hide at startup.
            if (!documentRoot.hasAttribute('data-initial-view')) prepare();
            fail();
            return;
        }
        document.querySelectorAll<HTMLElement>('.initial-view-main').forEach(view => {
            view.setAttribute('aria-busy', 'true');
        });
        try {
            await initialize();
        } catch (error) {
            console.error('Unable to initialize this view:', error);
            fail();
        }
    }

    // A parser-blocking dependency can outlast the deadline before the task
    // markup exists. Mount recovery once that markup arrives, too.
    window.addEventListener('DOMContentLoaded', () => {
        if (documentRoot.dataset.initialView === 'failed') fail();
    }, { once: true });

    // A loading view can return immediately to its actual source. Use only
    // same-origin history, never a saved address as a new destination.
    function cameFrom(path: string | null): boolean {
        if (!path?.startsWith('/')) return false;
        const navigation = window.navigation;
        const previous = navigation?.entries().find(entry =>
            entry.index === (navigation.currentEntry?.index ?? 0) - 1);
        const url = navigation ? previous?.url : history.length > 1 ? document.referrer : '';
        return url === location.origin + path;
    }

    // Shared flow scripts discard a restored position; not one put back here.
    const keepsPlace = (): boolean => keptPlace || returnTo !== null;

    window.LwcInitialView = { prepare, complete, hold, fail, reload, cameFrom, run, keepsPlace };
})();
