(() => {
    const template = document.getElementById('athleteDialogTemplate');
    if (!(template instanceof HTMLTemplateElement)) return;

    async function install(source: HTMLTemplateElement): Promise<void> {
        const fragment = document.importNode(source.content, true);
        // The dialog must stay hidden even when its stylesheet arrives last.
        fragment.getElementById('detailsModal')?.style.setProperty('display', 'none');
        const assets = Array.from(fragment.querySelectorAll('script[data-src], link[data-href]'), asset => {
            // Keep the classic scripts in source order while fetching in parallel.
            return new Promise<void>((resolve, reject) => {
                asset.addEventListener('load', () => resolve(), { once: true });
                asset.addEventListener('error', reject, { once: true });
                if (asset instanceof HTMLScriptElement) {
                    asset.async = false;
                    asset.src = asset.dataset.src!;
                } else if (asset instanceof HTMLLinkElement) {
                    asset.href = asset.dataset.href!;
                }
            });
        });
        source.replaceWith(fragment);
        await Promise.all([...assets, window.athleteDialogModulesReady]);
    }

    const calculator = template.hasAttribute('data-calculator');
    if (!calculator) {
        // Share in-flight loads when two actions use the same panel.
        const panels = new Map<string, Promise<void>>();
        window.installPlayAssets = id => {
            const pending = panels.get(id);
            if (pending) return pending;
            const source = document.getElementById(id);
            if (!(source instanceof HTMLTemplateElement)) return Promise.resolve();
            const loaded = install(source);
            panels.set(id, loaded);
            return loaded;
        };
    }
    const events = new AbortController();
    const { signal } = events;
    let loading: Promise<void> | undefined;
    let pending: { link: HTMLAnchorElement; timer: number } | undefined;

    // Once installed, the dialog owns all further link activations.
    const prepare = () => loading ??= Promise.all([
        install(template),
        ...(calculator ? [] : [window.installPlayAssets('playFlags'), window.installPlayAssets('playSharing')])
    ]).then(() => events.abort());

    function cancel(): void {
        if (!pending) return;
        window.clearTimeout(pending.timer);
        pending.link.removeAttribute('aria-busy');
        pending = undefined;
    }

    function profile(event: Event): HTMLAnchorElement | null {
        if (!(event.target instanceof Element)) return null;
        const link = event.target.closest<HTMLAnchorElement>('a[href^="/athlete/"]:not([download])');
        if (!calculator) return link?.id === 'athleteDashboardProfile' ? link : null;
        return link && !link.closest('#detailsModal, [data-athlete-dialog="off"]') ? link : null;
    }

    // Calculators can warm a link on focus or hover. The dashboard has one
    // persistent profile link and keeps the dialog idle until a plain click.
    if (calculator) {
        const preload = () => { void prepare().catch(() => {}); };
        const warm = (event: Event) => { if (!loading && profile(event)) preload(); };
        document.addEventListener('focusin', warm, { signal });
        document.addEventListener('pointerover', warm, { signal });

        // On Back from a reloaded profile, let the calculator restore its draft
        // before the dialog restores focus. Hidden links cannot accept focus.
        if (history.state?.restoreAthleteBoard) {
            void window.pageReady?.then(ready => { if (ready) preload(); });
        }
    }

    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' || event.key === 'Tab') cancel();
    }, { signal });
    window.addEventListener('popstate', cancel, { signal });
    window.addEventListener('pagehide', cancel, { signal });

    document.addEventListener('click', event => {
        const link = profile(event);
        if (link !== pending?.link) cancel();
        if (!link || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        if (pending) return;
        const href = link.href;
        link.setAttribute('aria-busy', 'true');

        // Never replay against a new result or leave a stalled link inert.
        const finish = (ready: boolean) => {
            if (pending !== request) return;
            cancel();
            if (!calculator && location.pathname !== '/dashboard') return;
            if (!link.getClientRects().length || link.href !== href) return;
            if (ready) link.click();
            else location.assign(href);
        };
        const request = { link, timer: window.setTimeout(() => finish(false), 10000) };
        pending = request;
        // A failed comparison already exhausted its retry. Replaying the click
        // while the assets load would start the same request again.
        void window.getPlayProfile?.().catch(() => finish(false));
        void prepare().then(() => finish(true), () => finish(false));
    }, { signal });
})();
