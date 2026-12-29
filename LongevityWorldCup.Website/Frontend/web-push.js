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
    if (remembered !== 'on' && remembered !== 'off') remembered = null;
    if (remembered === 'on' && Notification.permission === 'default') remembered = null;
    let checked = false;
    let earlyOptOut;
    // A quick check leaves the switch lit, including on reconnect and tab return.
    const canOptOutDuringCheck = () => !!quietTimer && button.dataset.state === 'on';
    const reduceMotion = () => !!window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

    function render(requested) {
        const blocked = Notification.permission === 'denied';
        const enabled = !blocked && Notification.permission === 'granted' && preference.enabled
            && preference.current && preference.synced === push.identity(preference.current) && !failure;
        const recovery = !!failure || preference.pending.length > 0 || (preference.enabled && !enabled);
        const canOptOut = canOptOutDuringCheck();
        if (earlyOptOut || checked || !remembered) button.setAttribute('aria-pressed', enabled && !earlyOptOut ? 'true' : 'false');
        const label = blocked ? 'Notifications blocked — allow them in browser settings'
            : canOptOut ? 'Turn off announcement notifications'
            : busy ? 'Updating announcement notifications'
            : preference.enabled ? (recovery ? 'Turn off announcement notifications — sync pending' : 'Turn off announcement notifications')
            : recovery ? 'Retry notification preferences' : 'Get announcement notifications';
        button.setAttribute('aria-label', label);
        button.title = label;
        // Native disabling drops keyboard focus and hides the reason. The click
        // guard serializes changes and answers a blocked press in words.
        button.setAttribute('aria-disabled', blocked || (busy && !canOptOut) ? 'true' : 'false');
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
            // Permission or another tab can change the preference while a request is in flight.
            const confirmation = requested === 'on' ? (enabled ? 'Announcement notifications on.' : refused)
                : requested === 'off' && !preference.enabled ? 'Announcement notifications off.' : '';
            const text = failure && preference.enabled ? 'Notifications need syncing. Retrying automatically.'
                : failure || confirmation || (recovery ? 'Notification preferences need syncing.' : '');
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
        if (location.hash !== '#' + button.id || document.hidden) return;
        if (!pressed && document.activeElement !== document.body && document.activeElement !== button
            && !document.activeElement?.matches('.footer-push-link')) return;
        button.focus({ preventScroll: true });
        cue('is-calling');
    }

    window.addEventListener('pagehide', () => { called = false; });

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

    async function finish(error, requested) {
        failure = error ? (error instanceof Error ? error.message : 'Notifications could not be updated. Try again.') : '';
        try { preference = await push.state(); } catch { failure ||= 'Notification preferences are unavailable. Try again.'; }
        // An early opt-out owns the final state, even if the background read
        // found that another tab had already turned notifications off.
        if (earlyOptOut) {
            const result = await earlyOptOut;
            earlyOptOut = null;
            return finish(result, 'off');
        }
        busy = false;
        checked = true;
        clearTimeout(quietTimer);
        quietTimer = undefined;
        render(requested);
        const show = !!(publicKey || preference.enabled || preference.pending.length || failure);
        try {
            if (show) localStorage.setItem('lwcPush', button.dataset.state === 'on' ? 'on' : 'off');
            else localStorage.removeItem('lwcPush');
        } catch { /* Storage can be unavailable. */ }
        button.hidden = !show;
        window.lwcMarkPushLinks?.();
        if (button.hasAttribute('data-pending')) {
            // The first state lands in place; only later changes slide.
            if (show) void button.offsetWidth;
            delete button.dataset.pending;
        }
        answerCall();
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

    function turnOff() {
        // disable saves the intent before waiting for the worker or network.
        // Clear the preview too in case the reader leaves before sync finishes.
        try { localStorage.setItem('lwcPush', 'off'); } catch { /* Storage can be unavailable. */ }
        return push.disable(worker || registration()).then(() => null, error => error);
    }

    button.addEventListener('click', async () => {
        if (Notification.permission === 'denied') {
            if (status) { say('', 'info'); say(refused, 'info'); }
            return;
        }
        if (busy) {
            if (canOptOutDuringCheck()) {
                earlyOptOut = turnOff();
                clearTimeout(quietTimer);
                quietTimer = undefined;
                render();
                window.lwcMarkPushLinks?.();
            }
            return;
        }
        busy = true;
        if (status) say('', 'info');
        render();
        if (preference.enabled) return finish(await turnOff(), 'off');
        try {
            // Safari requires the permission request directly in the explicit click.
            const permission = !failure && publicKey && Notification.permission === 'default'
                ? Notification.requestPermission() : Promise.resolve(Notification.permission);
            if (failure || preference.pending.length) {
                publicKey = (await push.request('configuration')).publicKey;
                await push.sync(worker || await registration());
                await finish(null);
                return;
            }
            if (await permission === 'granted') await push.enable(worker || await registration(), publicKey);
            await finish(null, 'on');
            if (button.dataset.state === 'on') cue('is-ringing');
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
        button.dataset.intent = button.dataset.state === 'on' ? 'on' : 'off';
        button.setAttribute('aria-pressed', String(!blocked && remembered === 'on'));
        if (blocked) button.querySelector('i').className = 'fas fa-bell-slash';
        void button.offsetWidth;
        delete button.dataset.pending;
        answerCall();
    }
    refresh();
})();
