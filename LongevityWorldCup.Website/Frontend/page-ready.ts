interface Window {
    // Public pages can still offer their own fallback if an import fails.
    pageReady?: Promise<boolean>;
    initializeSharedPageData(): void;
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

interface PublicJsonOptions {
    force?: boolean;
    expectRows?: boolean;
    validate?: (payload: unknown) => boolean;
}

// Keep page data inline so prefetch can start before the first module downloads.
(() => {
    type Key = '__sharedAthletesRequest' | '__sharedArchivedAthletesRequest' | '__sharedEventsRequest' | '__sharedPrizeFundRequest';
    const data: Partial<Record<Key, Promise<unknown> | null>> & {
        fetchPublicJson?(url: string, options?: PublicJsonOptions): Promise<unknown>;
        getSharedAthletes?(refresh?: boolean): Promise<unknown>;
        getSharedArchivedAthletes?(refresh?: boolean): Promise<unknown>;
        getSharedEvents?(refresh?: boolean): Promise<unknown>;
        getSharedPrizeFund?(): Promise<unknown>;
        publicJsonTag?(payload: unknown): string | undefined;
    } = window;
    let initialized = false;
    window.initializeSharedPageData = function () {
        if (initialized) return;
        initialized = true;

        // Remember which version of the data each answer was, so a page can
        // later ask the server whether it still has the same one.
        const tags = new WeakMap<object, string>();
        data.publicJsonTag = payload => payload && typeof payload === 'object' ? tags.get(payload) : undefined;

        // Give the server ten seconds to send headers or the next body chunk.
        data.fetchPublicJson = async function (url, options = {}) {
            let retry = false;
            while (true) {
                const controller = typeof AbortController !== 'undefined' ? new AbortController() : null;
                let timer: number | undefined;
                let reader: ReadableStreamDefaultReader<Uint8Array> | undefined;
                let expired = false;
                let retryable = true;
                let tag: string | null = null;
                let resetDeadline: () => void;
                const timeout = new Promise<never>((_, reject) => {
                    const expire = () => {
                        expired = true;
                        reject(new Error('Public data request timed out'));
                        controller?.abort();
                        reader?.cancel().catch(() => {});
                    };
                    resetDeadline = () => {
                        window.clearTimeout(timer);
                        timer = window.setTimeout(expire, 10000);
                    };
                    resetDeadline();
                });
                try {
                    const payload: unknown = await Promise.race([
                        fetch(url, {
                            ...(options.force || retry ? { cache: 'no-store' } : {}),
                            headers: { accept: 'application/json' },
                            ...(controller ? { signal: controller.signal } : {})
                        }).then(async response => {
                            if (expired || !response.ok) {
                                response.body?.cancel?.().catch(() => {});
                                if (expired) return;
                                retryable = response.status >= 500;
                                throw new Error(`Public data request failed (${response.status})`);
                            }
                            resetDeadline();
                            tag = response.headers.get('etag');
                            if (!response.body?.getReader || typeof TextDecoder === 'undefined') return response.json();
                            reader = response.body.getReader();
                            const decoder = new TextDecoder();
                            let text = '';
                            try {
                                while (true) {
                                    const { done, value } = await reader.read();
                                    if (expired) return;
                                    if (done) break;
                                    if (value.byteLength) {
                                        resetDeadline();
                                        text += decoder.decode(value, { stream: true });
                                    }
                                }
                                return JSON.parse(text + decoder.decode());
                            } finally {
                                reader.releaseLock();
                            }
                        }),
                        timeout
                    ]);
                    // An error object in a successful response must not replace a readable feed.
                    if (options.expectRows && (!Array.isArray(payload) ||
                        payload.some(row => !row || typeof row !== 'object' || Array.isArray(row)))) {
                        throw new TypeError('Expected a list of public records');
                    }
                    if (options.validate && !options.validate(payload)) throw new TypeError('Unexpected public data');
                    if (tag && payload && typeof payload === 'object') tags.set(payload, tag);
                    return payload;
                } catch (error) {
                    if (retry || !retryable) throw error;
                    retry = true;
                } finally {
                    window.clearTimeout(timer);
                }
            }
        };

        function getSharedJson(url: string, key: Key, refresh = false) {
            const prior = data[key];
            if (!refresh && prior) return prior;
            const request = data.fetchPublicJson!(url, { force: refresh, expectRows: key !== '__sharedPrizeFundRequest' });
            data[key] = request;
            const discard = () => {
                // An older request must not invalidate a later refresh.
                if (data[key] === request) data[key] = null;
            };
            // An inline prefetch can exhaust both attempts before the page modules load.
            // Let the initial readers share its failure before offering a fresh Retry.
            if (!refresh && document.readyState === 'loading') {
                Promise.allSettled([request, window.pageReady]).then(([result]) => {
                    if (result.status === 'rejected') discard();
                });
            } else {
                request.catch(discard);
            }
            return request;
        }

        data.getSharedAthletes ||= (refresh = false) =>
            getSharedJson('/api/data/athletes', '__sharedAthletesRequest', refresh);
        data.getSharedArchivedAthletes = (refresh = false) =>
            getSharedJson('/api/data/archived-athletes', '__sharedArchivedAthletesRequest', refresh);
        data.getSharedEvents ||= (refresh = false) =>
            getSharedJson('/api/events', '__sharedEventsRequest', refresh);
        data.getSharedPrizeFund = () =>
            getSharedJson('/api/bitcoin/total-received', '__sharedPrizeFundRequest');
    };
})();
