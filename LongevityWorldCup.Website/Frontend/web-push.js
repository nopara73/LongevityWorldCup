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
    let failure = '';
    let retryTimer;
    // A background check keeps the switch as it stands; only a slow one shows its spinner.
    let quiet = false;
    let quietTimer;
    let said = '';
    let hideTimer;
    let show = false;
    const reduceMotion = () => !!window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

    function render(message) {
        const blocked = Notification.permission === 'denied';
        const enabled = !blocked && Notification.permission === 'granted' && preference.enabled
            && preference.current && preference.synced === push.identity(preference.current) && !failure;
        const recovery = !!failure || preference.pending.length > 0 || (preference.enabled && !enabled);
        button.setAttribute('aria-pressed', enabled ? 'true' : 'false');
        const label = busy ? 'Updating announcement notifications'
            : blocked ? 'Notifications blocked — allow them in browser settings'
            : preference.enabled ? (recovery ? 'Turn off announcement notifications — sync pending' : 'Turn off announcement notifications')
            : recovery ? 'Retry notification preferences' : 'Get announcement notifications';
        button.setAttribute('aria-label', label);
        button.title = label;
        button.disabled = busy || blocked;
        button.setAttribute('aria-busy', busy ? 'true' : 'false');
        if (!busy || !quiet) {
            button.querySelector('i').className = busy ? 'fas fa-spinner fa-spin'
                : blocked ? 'fas fa-bell-slash' : recovery ? 'fas fa-exclamation-circle' : 'fas fa-bell';
            // The thumb rests where the preference stands, and waits halfway while it changes.
            button.dataset.state = busy ? 'busy' : blocked ? 'blocked' : recovery ? 'attention' : enabled ? 'on' : 'off';
            button.dataset.intent = preference.enabled ? 'on' : 'off';
        }
        if (status) say(failure && preference.enabled
            ? 'Notifications need syncing. Retrying automatically.'
            : failure || message || (recovery ? 'Notification preferences need syncing.' : ''),
            failure || recovery ? 'warning' : enabled ? 'success' : 'info');
    }

    // The status reads as a toast from the switch: it rises when its words change
    // and steps aside after a few seconds, leaving the words for assistive technology.
    function say(text, tone) {
        status.textContent = text;
        if (!text) {
            said = '';
            clearTimeout(hideTimer);
            delete status.dataset.shown;
            return;
        }
        status.dataset.tone = tone;
        if (text === said) return;
        said = text;
        status.dataset.shown = '';
        clearTimeout(hideTimer);
        hideTimer = setTimeout(() => { delete status.dataset.shown; }, tone === 'warning' ? 9000 : 4500);
    }

    // One short motion on the switch (a ring of the bell, or a call for attention),
    // cleared when it ends so it can play again later.
    const cues = {};
    function cue(name) {
        if (reduceMotion()) return;
        clearTimeout(cues[name]);
        button.classList.remove(name);
        void button.offsetWidth;
        button.classList.add(name);
        cues[name] = setTimeout(() => button.classList.remove(name), 2400);
    }

    function arrive() {
        if (!reduceMotion()) button.dataset.arrived = '';
        // The footer's bell brings visitors here to find this switch.
        if (location.hash === '#eventBoardTitle') cue('is-calling');
    }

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
        quiet = false;
        clearTimeout(quietTimer);
        render(message);
        if ('pending' in button.dataset) {
            // The first state lands in place; only later changes slide.
            button.hidden = !show;
            void button.offsetWidth;
            delete button.dataset.pending;
            if (show) arrive();
        } else if (show && button.hidden) {
            button.hidden = false;
            arrive();
        }
        clearTimeout(retryTimer);
        // Also recover on reload, reconnect and returning to the page. This bounded
        // foreground retry works in browsers without Background Sync.
        if (failure) retryTimer = setTimeout(() => refresh(), 60000);
    }

    async function refresh() {
        if (busy || document.visibilityState === 'hidden') return;
        busy = true;
        quiet = true;
        clearTimeout(quietTimer);
        quietTimer = setTimeout(() => { quiet = false; if (busy) render(); }, 400);
        render();
        try {
            preference = await push.state();
            const existing = await push.deadline(navigator.serviceWorker.getRegistration('/'), 10000, 'Notifications could not start. Try again.');
            if (existing?.active && new URL(existing.active.scriptURL).pathname === '/js/web-push-worker.js') {
                await registration();
                preference = await push.sync(worker);
            }
            publicKey = (await push.request('configuration')).publicKey;
            if (workerUrl && (publicKey || preference.enabled || preference.pending.length)) show = true;
            await finish(null);
        } catch (error) {
            if (workerUrl) show = true;
            await finish(error);
        }
    }

    button.addEventListener('click', async () => {
        if (busy) return;
        const restoreFocus = document.activeElement === button;
        const wasOn = button.dataset.state === 'on';
        busy = true;
        quiet = false;
        clearTimeout(quietTimer);
        let message;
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
            } else {
                message = 'Announcement notifications were not enabled.';
            }
            await finish(null, message);
        } catch (error) { await finish(error); }
        finally {
            if (restoreFocus && !button.disabled && document.activeElement === document.body) button.focus({ preventScroll: true });
        }
        if (!wasOn && button.dataset.state === 'on') cue('is-ringing');
    });

    window.addEventListener('hashchange', () => {
        if (location.hash === '#eventBoardTitle' && !button.hidden) cue('is-calling');
    });
    window.addEventListener('online', refresh);
    push.onChange(refresh);
    window.addEventListener('pageshow', refresh);
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') refresh(); });
    try {
        navigator.permissions?.query({ name: 'notifications' }).then(permission => {
            permission.addEventListener('change', refresh);
        }).catch(() => {});
    } catch { /* Some push-capable browsers do not support this permission descriptor. */ }
    refresh();
})();
