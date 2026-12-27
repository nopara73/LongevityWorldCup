(() => {
    const currentPath = window.location.pathname.replace(/\/$/, '') || '/';
    document.querySelectorAll('.footer-link[href^="/"]').forEach(link => {
        if (link.hash) return;
        const linkPath = new URL(link.href, window.location.origin).pathname.replace(/\/$/, '') || '/';
        if (linkPath === currentPath) {
            link.setAttribute('aria-current', 'page');
        }
    });

    const homeLink = document.querySelector('header[role="banner"] .header-link');
    if (homeLink && currentPath === '/') {
        homeLink.setAttribute('aria-current', 'page');
    }

    // The server supplies the link only when configured. Highlights has the live
    // switch, other pages can use its last confirmed state without starting push.
    if (document.querySelector('.footer-push-link') && window.isSecureContext && 'serviceWorker' in navigator
        && 'PushManager' in window && 'Notification' in window && window.top === window.self) {
        const toggle = document.getElementById('webPushToggle');
        function markPushLinks() {
            const permission = Notification.permission;
            let on = toggle?.getAttribute('aria-pressed') === 'true';
            if (!toggle) {
                try { on = localStorage.getItem('lwcPush') === 'on'; } catch { /* Storage can be unavailable. */ }
            }
            // The site menu clones the footer on first open.
            document.querySelectorAll('.footer-push-link').forEach(link => {
                link.hidden = !!toggle?.hidden;
                link.classList.toggle('is-on', permission === 'granted' && on);
                const icon = link.querySelector('i');
                icon.classList.toggle('fa-bell', permission !== 'denied');
                icon.classList.toggle('fa-bell-slash', permission === 'denied');
            });
        }
        markPushLinks();
        if (toggle) window.lwcMarkPushLinks = markPushLinks;
        else {
            window.addEventListener('storage', event => {
                if (event.key === 'lwcPush' || event.key === null) markPushLinks();
            });
            window.addEventListener('pageshow', event => { if (event.persisted) markPushLinks(); });
            document.addEventListener('visibilitychange', () => { if (!document.hidden) markPushLinks(); });
        }
    }

    const footer = document.querySelector('.footer');
    // The dialog clones the footer on first open. Handle both before the menu
    // closes on navigation, and leave the support link usable without clipboard access.
    let copyTimer;
    let copyAttempt = 0;
    document.addEventListener('click', async event => {
        const link = event.target instanceof Element && event.target.closest('.footer-integrations a[data-mcp-url]');
        if (!link || event.defaultPrevented || event.button || event.ctrlKey || event.metaKey ||
            event.shiftKey || event.altKey || !navigator.clipboard?.writeText) return;

        event.preventDefault();
        const attempt = ++copyAttempt;
        const focus = document.activeElement;
        try {
            await navigator.clipboard.writeText(link.dataset.mcpUrl);
        } catch {
            if (attempt === copyAttempt && link.isConnected && document.activeElement === focus) location.assign(link.href);
            return;
        }
        if (attempt !== copyAttempt || !link.isConnected) return;
        link.classList.add('is-copied');
        link.parentElement.querySelector('[role="status"]').textContent = 'MCP URL copied';
        clearTimeout(copyTimer);
        copyTimer = setTimeout(() => {
            document.querySelectorAll('.footer-integrations .is-copied').forEach(item => {
                item.classList.remove('is-copied');
                item.parentElement.querySelector('[role="status"]').textContent = '';
            });
        }, 1800);
    }, true);

    document.addEventListener('keydown', event => {
        if (event.key !== 'Escape') return;
        footer?.querySelectorAll('.footer-column--follow .footer-link:is(:hover, :focus-visible)').forEach(link => {
            link.setAttribute('data-label-dismissed', '');
        });
    });
    let labelFrame = 0;
    for (const eventName of ['focusin', 'pointerover']) {
        footer?.addEventListener(eventName, event => {
            if (!(event.target instanceof Element)) return;
            const link = event.target.closest('.footer-column--follow .footer-link');
            if (!link || link.contains(event.relatedTarget)) return;
            link.removeAttribute('data-label-dismissed');
            const label = link.querySelector('.footer-link-label');
            if (!label) return;

            // A visible link can still have its name behind the sticky header.
            // Check only the entered link after the browser's focus scroll.
            cancelAnimationFrame(labelFrame);
            label.classList.remove('is-below');
            labelFrame = requestAnimationFrame(() => {
                const box = label.getBoundingClientRect();
                if (box.width > 1 && box.top < (window.lwcPageHeaderInset?.(link) ?? 0) + 4)
                    label.classList.add('is-below');
            });
        });
    }
})();

// One indicator glides across a rail of pages: it rests on the current page
// and follows the pointer and keyboard focus, so moving between links reads
// as one motion instead of separate highlights blinking on and off.
(() => {
    function attach(rail) {
        if (!rail || rail.querySelector(':scope > .nav-glide')) return;
        const glide = document.createElement('span');
        glide.className = 'nav-glide';
        glide.setAttribute('aria-hidden', 'true');
        rail.append(glide);
        rail.classList.add('has-nav-glide');
        let target = null;

        function place(link, instant) {
            target = link;
            if (!link) {
                glide.classList.remove('is-shown');
                return;
            }
            // Layout offsets ignore the transforms of an opening menu.
            const width = link.offsetWidth;
            if (!width) return;
            const x = link.offsetLeft, y = link.offsetTop, height = link.offsetHeight;
            const focused = link.matches(':focus-visible');
            if (instant || !glide.classList.contains('is-shown')) glide.classList.add('is-instant');
            glide.style.setProperty('--glide-x', x + 'px');
            glide.style.setProperty('--glide-y', y + 'px');
            glide.style.setProperty('--glide-w', width + 'px');
            glide.style.setProperty('--glide-h', height + 'px');
            glide.classList.toggle('is-current', link.getAttribute('aria-current') === 'page');
            glide.classList.toggle('is-focus', focused);
            glide.classList.add('is-shown');
            if (glide.classList.contains('is-instant')) {
                glide.getBoundingClientRect();
                requestAnimationFrame(() => glide.classList.remove('is-instant'));
            }
        }
        // The rail can return to its original size before ResizeObserver runs.
        // Measure only the last link reached in this frame.
        let glideFrame = 0;
        function follow(link) {
            target = link;
            if (glideFrame) return;
            glideFrame = requestAnimationFrame(() => {
                glideFrame = 0;
                place(target);
            });
        }
        const current = () => rail.querySelector('.footer-link[aria-current="page"]');
        const rest = () => {
            const focused = rail.querySelector('.footer-link:focus-visible');
            place(focused || current());
        };
        // An opening panel can appear under a stationary pointer. Only a
        // moving pointer should take the indicator away from keyboard focus.
        rail.addEventListener('pointermove', event => {
            const link = event.target instanceof Element && event.target.closest('.footer-link');
            if (event.pointerType !== 'touch' && link && link !== target) follow(link);
        });
        rail.addEventListener('pointerleave', () => rest());
        // Only keyboard focus moves the indicator; a link focused by script
        // (such as an opening menu) leaves it resting on the current page.
        rail.addEventListener('focusin', event => {
            const link = event.target instanceof Element && event.target.closest('.footer-link');
            if (link && link.matches(':focus-visible')) follow(link);
        });
        rail.addEventListener('focusout', () => requestAnimationFrame(rest));
        new ResizeObserver(() => { if (target) place(target, true); }).observe(rail);
        place(current(), true);
    }
    window.LwcNavGlide = attach;
    attach(document.querySelector('.footer .footer-column--explore'));
})();

// Only the light and crest animate on arrival. The links are always ready to use.
(() => {
    const footer = document.querySelector('footer.footer');
    const crest = footer?.querySelector('.footer-crest');
    const motion = window.matchMedia?.('(prefers-reduced-motion: no-preference)');
    if (!crest || !motion) return;

    if (typeof IntersectionObserver === 'function') {
        let wasOffscreen = false;
        const arrival = new IntersectionObserver(entries => {
            for (const entry of entries) {
                if (!entry.isIntersecting) {
                    wasOffscreen = true;
                    continue;
                }
                arrival.disconnect();
                if (wasOffscreen && motion.matches && !footer.matches(':focus-within')) {
                    footer.classList.add('is-arriving');
                }
                break;
            }
        });
        arrival.observe(footer);
    }

    const retirePulse = event => {
        if (event.animationName === 'footer-crest-pulse') footer.classList.remove('is-arriving');
    };
    crest.addEventListener('animationend', retirePulse);
    crest.addEventListener('animationcancel', retirePulse);

    let hop;
    crest.addEventListener('pointerdown', event => {
        if (event.button !== 0 || !motion.matches || !crest.animate) return;
        footer.classList.remove('is-arriving');
        hop?.cancel();
        hop = crest.animate([
            { translate: '0 -14px', offset: 0.3 },
            { translate: '0 3px', offset: 0.6 }
        ], { duration: 620, easing: 'cubic-bezier(.34, 1.4, .64, 1)' });
    });
})();

// The crest returns to the top of the page and hands focus to the band.
document.querySelector('.footer a.footer-crest')?.addEventListener('click', event => {
    event.preventDefault();
    const smooth = !matchMedia('(prefers-reduced-motion: reduce)').matches;
    window.scrollTo({ top: 0, behavior: smooth ? 'smooth' : 'auto' });
    const source = document.activeElement;
    const started = performance.now();
    function focusAtTop() {
        // Do not move keyboard focus off-screen during the smooth scroll, or
        // steal it if the reader has already chosen another control.
        if (document.activeElement !== source) return;
        if (window.scrollY <= 1) {
            document.querySelector('header[role="banner"] .header-link')?.focus({ preventScroll: true });
        } else if (performance.now() - started < 2000) requestAnimationFrame(focusAtTop);
    }
    focusAtTop();
});
