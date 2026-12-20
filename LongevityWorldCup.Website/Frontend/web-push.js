(function () {
    const script = document.currentScript;
    const button = document.getElementById('webPushToggle');
    const status = document.getElementById('webPushStatus');
    if (!button) return;
    // Give back the place the page held for the switch when it cannot work here.
    const release = () => { button.hidden = true; delete button.dataset.pending; };
    if (!window.isSecureContext || !('serviceWorker' in navigator)
        || !('PushManager' in window) || !('Notification' in window) || window.top !== window.self) return release();
    const workerUrl = script?.dataset.workerUrl;
    const push = window.LwcWebPush;
    if (!workerUrl || !push) return release();
    let publicKey = null;
    let worker = null;
    let preference = { enabled: null, current: null, pending: [], synced: '' };
    let busy = false;
    let reconnectPending = false;
    let failure = '';
    let retryTimer;
    // A background check keeps the switch as it stands; only a slow one shows its spinner.
    let quietTimer;
    let hideTimer;
    const refused = 'Announcement notifications were not enabled.';
    // The footer and menu bell leads here. Back and reload return to the
    // reader's place instead of calling again.
    let called = location.hash === '#' + button.id && performance.getEntriesByType('navigation')[0]?.type === 'navigate';
    // A returning reader's switch stands as it was left while the first check confirms it.
    let remembered = null;
    try { remembered = localStorage.getItem('lwcPush'); } catch { /* Storage can be unavailable. */ }
    let checked = false;
    let pressedEarly = false;
    const reduceMotion = () => !!window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

    function render(message) {
        const blocked = Notification.permission === 'denied';
        const enabled = !blocked && Notification.permission === 'granted' && preference.enabled
            && preference.current && preference.synced === push.identity(preference.current) && !failure;
        const recovery = !!failure || preference.pending.length > 0 || (preference.enabled && !enabled);
        if (checked || !remembered) button.setAttribute('aria-pressed', enabled ? 'true' : 'false');
        const label = busy ? 'Updating announcement notifications'
            : blocked ? 'Notifications blocked — allow them in browser settings'
            : preference.enabled ? (recovery ? 'Turn off announcement notifications — sync pending' : 'Turn off announcement notifications')
            : recovery ? 'Retry notification preferences' : 'Get announcement notifications';
        button.setAttribute('aria-label', label);
        button.title = label;
        // Native disabling drops keyboard focus and hides the reason. The click
        // guard serializes changes and answers a blocked press in words.
        button.setAttribute('aria-disabled', busy || blocked ? 'true' : 'false');
        button.setAttribute('aria-busy', busy ? 'true' : 'false');
        if (!quietTimer) {
            // Blocked stays put: no check can change it, so it never spins.
            button.querySelector('i').className = blocked ? 'fas fa-bell-slash'
                : busy ? 'fas fa-spinner fa-spin' : recovery ? 'fas fa-exclamation-circle' : 'fas fa-bell';
            // The thumb rests where the preference stands, and waits halfway while it changes.
            button.dataset.state = blocked ? 'blocked' : busy ? 'busy' : recovery ? 'attention' : enabled ? 'on' : 'off';
            button.dataset.intent = preference.enabled ? 'on' : 'off';
        }
        if (!busy && status) {
            const text = failure && preference.enabled ? 'Notifications need syncing. Retrying automatically.'
                : failure || message || (recovery ? 'Notification preferences need syncing.' : '');
            const tone = failure || recovery ? 'warning' : enabled ? 'success' : 'info';
            // A background check with the same result leaves the current confirmation alone.
            if (text || status.dataset.tone !== tone || (blocked && status.textContent !== refused)) say(text, tone);
        }
    }

    // The status reads as a toast from the switch: it rises when its words change
    // and steps aside after a few seconds, leaving the words for assistive technology.
    function say(text, tone) {
        if (status.textContent === text) return;
        status.textContent = text;
        clearTimeout(hideTimer);
        if (!text) {
            delete status.dataset.shown;
            return;
        }
        status.dataset.tone = tone;
        status.dataset.shown = '';
        hideTimer = setTimeout(() => { delete status.dataset.shown; }, tone === 'warning' ? 9000 : 4500);
    }

    function cue(name) {
        if (!reduceMotion()) button.classList.add(name);
    }

    function clearCue(event) {
        if (event.animationName === 'event-push-call') button.classList.remove('is-calling');
        if (event.animationName === 'event-push-ring') button.classList.remove('is-ringing');
    }
    button.addEventListener('animationend', clearCue);
    button.addEventListener('animationcancel', clearCue);

    function answerCall(pressed) {
        if (!called || button.hidden || button.hasAttribute('data-pending')) return;
        called = false;
        // A slow first check must not take focus back from someone already using the page.
        if (!pressed && document.activeElement !== document.body && document.activeElement !== button) return;
        button.focus({ preventScroll: true });
        cue('is-calling');
    }

    // Pressed on Highlights itself, the bell still leads to the switch, even a second time.
    document.addEventListener('click', event => {
        const link = event.target instanceof Element && event.target.closest('.footer-push-link');
        if (!link || event.defaultPrevented || event.button || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        called = true;
        setTimeout(() => answerCall(true));
    });

    async function registration() {
        const value = await push.deadline(navigator.serviceWorker.register(workerUrl, { scope: '/', updateViaCache: 'none' }),
            10000, 'Notifications could not start. Try again.');
        if (!value.active) await push.deadline(navigator.serviceWorker.ready, 10000, 'Notifications could not start. Try again.');
        worker = value;
        return value;
    }

    async function finish(error, message) {
        failure = error ? (error instanceof Error ? error.message : 'Notifications could not be updated. Try again.') : '';
        try { preference = await push.state(); } catch { failure ||= 'Notification preferences are unavailable. Try again.'; }
        busy = false;
        checked = true;
        clearTimeout(quietTimer);
        quietTimer = undefined;
        render(message);
        const show = !!(publicKey || preference.enabled || preference.pending.length || failure);
        try {
            if (show) localStorage.setItem('lwcPush', button.dataset.state === 'on' ? 'on' : 'off');
            else localStorage.removeItem('lwcPush');
        } catch { /* Storage can be unavailable. */ }
        window.lwcMarkPushLinks?.();
        button.hidden = !show;
        if (button.hasAttribute('data-pending')) {
            // The first state lands in place; only later changes slide.
            if (show) void button.offsetWidth;
            delete button.dataset.pending;
        }
        answerCall();
        if (pressedEarly) { pressedEarly = false; button.click(); }
        clearTimeout(retryTimer);
        // Also recover on reload, reconnect and returning to the page. This bounded
        // foreground retry works in browsers without Background Sync.
        const retryAfterReconnect = reconnectPending;
        reconnectPending = false;
        if (failure) {
            retryTimer = setTimeout(() => refresh(), 60000);
            if (retryAfterReconnect) void refresh();
        }
    }

    async function refresh() {
        if (busy || document.visibilityState === 'hidden') return;
        busy = true;
        quietTimer = setTimeout(() => { quietTimer = undefined; render(); }, checked ? 400 : 2000);
        render();
        try {
            preference = await push.state();
            const existing = await push.deadline(navigator.serviceWorker.getRegistration('/'), 10000, 'Notifications could not start. Try again.');
            if (existing?.active && new URL(existing.active.scriptURL).pathname === '/js/web-push-worker.js') {
                await registration();
                preference = await push.sync(worker);
            }
            publicKey = (await push.request('configuration')).publicKey;
            await finish(null);
        } catch (error) {
            await finish(error);
        }
    }

    button.addEventListener('click', async () => {
        if (busy) {
            // Turning off needs no browser prompt, so it can wait for the first check.
            pressedEarly = !checked && remembered === 'on';
            return;
        }
        if (Notification.permission === 'denied') {
            if (status) { say('', 'info'); say(refused, 'info'); }
            return;
        }
        busy = true;
        if (status) say('', 'info');
        let message;
        let optedIn = false;
        try {
            // Safari requires the permission request directly in the explicit click.
            const permission = !preference.enabled && !failure && publicKey && Notification.permission === 'default'
                ? Notification.requestPermission() : Promise.resolve(Notification.permission);
            render();
            if (preference.enabled) {
                await push.disable(worker || registration());
                message = 'Announcement notifications off.';
            } else if (failure || preference.pending.length) {
                publicKey = (await push.request('configuration')).publicKey;
                await push.sync(worker || await registration());
            } else if (await permission === 'granted') {
                await push.enable(worker || await registration(), publicKey);
                message = 'Announcement notifications on.';
                optedIn = true;
            } else {
                message = refused;
            }
            await finish(null, message);
            if (optedIn && button.dataset.state === 'on') cue('is-ringing');
        } catch (error) { await finish(error); }
    });

    window.addEventListener('online', () => {
        // A reconnect can arrive before a request on the previous connection has failed.
        if (busy) reconnectPending = true;
        else void refresh();
    });
    push.onChange(refresh);
    // The opening pageshow follows the first check below; later ones return to the page.
    let opened = false;
    window.addEventListener('pageshow', event => {
        const returning = opened || event.persisted;
        opened = true;
        if (returning) refresh();
    });
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') refresh(); });
    try {
        navigator.permissions?.query({ name: 'notifications' }).then(permission => {
            permission.addEventListener('change', refresh);
        }).catch(() => {});
    } catch { /* Some push-capable browsers do not support this permission descriptor. */ }
    if (remembered) {
        const blocked = Notification.permission === 'denied';
        button.dataset.state = blocked ? 'blocked' : remembered;
        button.dataset.intent = remembered;
        button.setAttribute('aria-pressed', String(!blocked && remembered === 'on'));
        if (blocked) button.querySelector('i').className = 'fas fa-bell-slash';
        void button.offsetWidth;
        delete button.dataset.pending;
        answerCall();
    }
    refresh();
})();
