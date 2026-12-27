/* Push-only worker: no fetch handler or page cache. Each message displays a visible notification. */
// The frontend build adds the sync script's content hash to this URL.
importScripts('/js/web-push-sync.js');
self.addEventListener('install', event => event.waitUntil(self.skipWaiting()));
self.addEventListener('activate', event => event.waitUntil(self.clients.claim()));

function localUrl(value) {
    if (typeof value !== 'string' || !value) return;
    try {
        const url = new URL(value, self.location.origin);
        if (url.origin === self.location.origin && !url.username && !url.password && !url.hash
            && (url.protocol === 'https:' || url.protocol === 'http:')) return url;
    } catch {}
}

// Check stored notifications too. Same-origin pages can include private tools
// and account actions. Only open public destinations used by announcements.
function notificationDestination(value) {
    const fallback = new URL('/events', self.location.origin).href;
    const url = localUrl(value);
    if (!url) return fallback;
    if (url.pathname === '/events') {
        const entries = [...url.searchParams];
        if (entries.length !== 1) return fallback;
        const [[key, id]] = entries;
        return /^(event|badges)$/i.test(key) && id.trim() ? url.href : fallback;
    }
    if (/^\/leaderboard\/?$/.test(url.pathname) && url.search === '?group=flags') return url.href;
    if (!url.search && (/^\/(rejuvenation-olympics|contribute)\/?$/.test(url.pathname)
        || /^\/athlete\/[a-z0-9_-]+$/i.test(url.pathname))) return url.href;
    return fallback;
}

self.addEventListener('push', event => {
    event.waitUntil((async () => {
        let payload;
        try { payload = event.data?.json(); } catch { payload = null; }
        if (!payload || typeof payload.id !== 'string' || typeof payload.title !== 'string') return;
        if ((await LwcWebPush.state()).enabled === false) return;
        const url = notificationDestination(payload.url);
        const icon = localUrl(payload.icon);
        const image = localUrl(payload.image);
        await self.registration.showNotification(payload.title, {
            body: typeof payload.body === 'string' ? payload.body : '',
            icon: icon?.pathname === '/assets/favicon-192x192.png' ? icon.href : undefined,
            image: image?.pathname.startsWith('/assets/social/') ? image.href : undefined,
            tag: 'lwc-' + payload.id,
            renotify: false,
            data: { url }
        });
    })());
});

self.addEventListener('notificationclick', event => {
    event.notification.close();
    event.waitUntil((async () => {
        const url = notificationDestination(event.notification.data?.url);
        const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
        for (const client of windows) {
            const current = new URL(client.url);
            // Reuse Highlights only; other pages may contain an unsaved application or admin draft.
            if (client.frameType !== 'top-level' || current.origin !== self.location.origin || current.pathname !== '/events') continue;
            // A tab can disappear after matchAll. Navigation also replaces its client.
            const destination = await client.navigate(url).catch(() => null);
            if (!destination) continue;
            await destination.focus();
            return;
        }
        await self.clients.openWindow(url);
    })());
});

self.addEventListener('pushsubscriptionchange', event => {
    event.waitUntil(LwcWebPush.sync(self.registration, {
        oldSubscription: event.oldSubscription, newSubscription: event.newSubscription
    }));
});

self.addEventListener('sync', event => {
    // Reject failed attempts so the browser applies its own bounded sync retry policy.
    if (event.tag === LwcWebPush.syncTag) event.waitUntil(LwcWebPush.sync(self.registration, { background: true }));
});
