// Keep an attempt until the caller validates the endpoint's success response.
// Only fingerprints and random IDs go into storage. Never include a credential in the fingerprint.
interface Window {
    beginFormSubmission(action: string, input: object | string): Promise<{
        id: string;
        post(url: string, payload: object | null, readBody: (response: Response) => Promise<unknown> | null,
            headers?: Record<string, string>):
            Promise<{ response: Response; body: unknown }>;
        confirmed(): void;
    }>;
}

(() => {
    type Attempt = { fingerprint: string; id: string; expires: number };
    const storageKey = "lwc-pending-submissions";
    let pending: Attempt[] = [];
    let useStorage = !!crypto.subtle;

    function load(): Attempt[] {
        if (useStorage) {
            try {
                const saved: unknown = JSON.parse(localStorage.getItem(storageKey) || "[]");
                if (Array.isArray(saved)) pending = saved;
            } catch { useStorage = false; }
        }
        return pending.filter(item => item?.expires > Date.now() && /^[0-9a-f]{32}$/.test(item.id));
    }

    function save(attempts: Attempt[]): void {
        pending = attempts;
        if (!useStorage) return;
        try {
            if (attempts.length) localStorage.setItem(storageKey, JSON.stringify(attempts));
            else localStorage.removeItem(storageKey);
        } catch { useStorage = false; }
    }

    const hex = (bytes: Uint8Array) => Array.from(bytes, b => b.toString(16).padStart(2, "0")).join("");

    window.beginFormSubmission = async (action, input) => {
        const key = JSON.stringify([action, input]);
        const fingerprint = crypto.subtle
            ? hex(new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(key))))
            : key; // Without Web Crypto hashing, use memory only.
        const attempts = load();
        const existing = attempts.find(item => item.fingerprint === fingerprint);
        const id = existing?.id ?? hex(crypto.getRandomValues(new Uint8Array(16)));
        if (!existing) save([...attempts.slice(-63), { fingerprint, id, expires: Date.now() + 86_400_000 }]);
        return {
            id,
            async post(url, payload, readBody, headers) {
                // Allow the server's 60-second public work limit, plus time for the receipt.
                // A stalled body is just as uncertain as a lost connection before the headers.
                const controller = typeof AbortController !== "undefined" ? new AbortController() : null;
                let timer: number | undefined;
                try {
                    const request = fetch(url, {
                        method: "POST", redirect: "error", signal: controller?.signal ?? null,
                        headers: {
                            ...headers,
                            "Idempotency-Key": id,
                            ...(payload && { "Content-Type": "application/json", "Accept": "application/json" })
                        },
                        body: payload ? JSON.stringify(payload) : null
                    }).then(async response => ({ response, body: await readBody(response) }));
                    const deadline = new Promise<never>((_, reject) => {
                        timer = window.setTimeout(() => {
                            controller?.abort();
                            reject(new Error("Request timed out"));
                        }, 65000);
                    });
                    return await Promise.race([request, deadline]);
                } finally {
                    window.clearTimeout(timer);
                }
            },
            confirmed: () => save(load().filter(item => item.id !== id))
        };
    };
})();
