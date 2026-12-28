interface Window {
    // Public pages can still offer their own fallback if an import fails.
    pageReady?: Promise<boolean>;
}

(() => {
    window.modulesReady = Promise.resolve([]);
    // Back works even before the asynchronous page modules arrive.
    window.navigateToFlowDestination = destination => {
        const target = typeof destination === 'string' && destination.trim() ? destination : '/';
        window.location.replace(target);
    };

    window.pageReady = new Promise(resolve => {
        // WebKit can cancel outstanding imports before pagehide.
        let leaving: BeforeUnloadEvent | undefined;
        const departing = (event: BeforeUnloadEvent) => { leaving = event; };
        window.addEventListener('beforeunload', departing);

        // Deferred module scripts set modulesReady before DOMContentLoaded.
        document.addEventListener('DOMContentLoaded', async () => {
            try {
                await window.modulesReady;
                resolve(true);
            } catch (error) {
                const failed = () => {
                    console.error('Unable to load page modules:', error);
                    resolve(false);
                };
                if (leaving && !leaving.defaultPrevented) {
                    // Only offer recovery if this document is restored.
                    window.addEventListener('pageshow', failed, { once: true });
                } else {
                    failed();
                }
            } finally {
                window.removeEventListener('beforeunload', departing);
            }
        }, { once: true });
    });
})();
