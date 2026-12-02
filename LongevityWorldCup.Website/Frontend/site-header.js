// Media that arrives after its box is painted fades in; anything already
// decoded (cache, bfcache, hydration swaps) appears at once. Without
// scripts nothing is hidden.
(function () {
    var root = document.documentElement;
    if (!window.MutationObserver || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    root.classList.add('lwc-media-fade');
    var selector = 'img.podium-portrait, img.portrait, .events-board img.avatar';
    function settle(img, instant) { img.setAttribute('data-lwc-media', instant ? 'instant' : 'ready'); }
    function track(img) {
        if (img.hasAttribute('data-lwc-media') && img.getAttribute('data-lwc-media') !== 'pending') return;
        if (img.complete) { settle(img, true); return; }
        img.setAttribute('data-lwc-media', 'pending');
    }
    function scan(node) {
        if (node.nodeType !== 1) return;
        if (node.matches(selector)) track(node);
        if (node.firstElementChild) node.querySelectorAll(selector).forEach(track);
    }
    function finish(event) {
        var img = event.target;
        if (img && img.tagName === 'IMG' && img.getAttribute('data-lwc-media') === 'pending') settle(img);
    }
    document.addEventListener('load', finish, true);
    document.addEventListener('error', finish, true);
    new MutationObserver(function (records) {
        for (var i = 0; i < records.length; i++) {
            var record = records[i];
            if (record.type === 'attributes') {
                // A new source on a painted portrait keeps the old one until it decodes.
                if (record.target.matches(selector)) track(record.target);
                continue;
            }
            for (var j = 0; j < record.addedNodes.length; j++) scan(record.addedNodes[j]);
        }
    }).observe(root, { childList: true, subtree: true, attributes: true, attributeFilter: ['src', 'srcset'] });
})();

const scrolledJoinButton = document.querySelector('.scrolled-button');
const joinGameBtn = document.querySelector('.join-game');
let lastKnownScrollPosition = 0;
let ticking = false;
let measuredStickyHeight = 0;
let measuredRootFontSize = '';
let stickyVisibilityThreshold = Infinity;
let fittedStickyHeight = 0;
const nativeHeaderHandoffSupported = CSS.supports('animation-timeline', 'scroll(root block)')
    && CSS.supports('animation-range', '0px 1px');
const headerCondenseSupported = nativeHeaderHandoffSupported
    && CSS.supports('translate', '1px 1px') && CSS.supports('scale', '1');
const headerCondenseMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
let headerCondenseRange = -1;
let headerCondenseWidth = -1;
let headerRestHeight = 0;

window.addEventListener('scroll', function () {
    lastKnownScrollPosition = window.scrollY;
    // The banner may leave the compositor's viewport before another rAF.
    // Hand over PLAY now using the last fit; measurements remain batched.
    syncStickyHeaderVisibility(lastKnownScrollPosition);

    if (!ticking) {
        window.requestAnimationFrame(function () {
            handleScroll(lastKnownScrollPosition);
            ticking = false;
        });

        ticking = true;
    }
}, { passive: true });
handleScroll(window.scrollY);

// Text and loaded fonts can change both headers without a scroll event.
const headerResizeObserver = new ResizeObserver(() => {
    // The condensing banner resizes PLAY as it scrolls; those are its own frames.
    if (document.documentElement.hasAttribute('data-header-condense')
        && window.scrollY > 0 && window.scrollY <= headerCondenseRange + 1) return;
    measuredStickyHeight = 0;
    if (!ticking) {
        ticking = true;
        requestAnimationFrame(() => {
            handleScroll(window.scrollY, true);
            ticking = false;
        });
    }
});
for (const element of [document.querySelector('header[role="banner"]'),
    document.querySelector('header[role="banner"] .header-link'),
    document.getElementById('site-sticky-header'), joinGameBtn, scrolledJoinButton]) {
    if (element) headerResizeObserver.observe(element);
}
window.addEventListener('resize', () => handleScroll(window.scrollY, true));
window.addEventListener('pageshow', () => handleScroll(window.scrollY, true));

function handleScroll(scrollPos, remeasure = false) {
    const compactLandscape = window.matchMedia('(max-width: 932px) and (max-height: 480px) and (orientation: landscape)').matches;
    const mainJoinButtonVisible = joinGameBtn && window.getComputedStyle(joinGameBtn).display !== 'none';
    const mainHeader = document.querySelector('header[role="banner"]');
    const stickyHeader = document.getElementById('site-sticky-header');
    if (!mainHeader || !stickyHeader) return;
    const actionAvailable = Boolean(mainJoinButtonVisible || compactLandscape);
    if (scrolledJoinButton) scrolledJoinButton.style.display = actionAvailable ? 'inline-flex' : 'none';
    // Text enlargement can reach a scroll frame before resize callbacks run.
    const rootFontSize = getComputedStyle(document.documentElement).fontSize;

    // Measure the complete bar before it appears, so the first anchor jump
    // and keyboard scroll reserve the same space as subsequent ones.
    // Cache this geometry between layout changes, keeping scrolling cheap.
    if (remeasure || !measuredStickyHeight || measuredRootFontSize !== rootFontSize) {
        // Measure synchronously without painting the hidden bar.
        // A compositor-driven bar already has a layout box while transparent.
        const measuring = !stickyHeader.classList.contains('visible') && !stickyHeader.hasAttribute('data-scroll-handoff');
        const visibility = stickyHeader.style.visibility;
        if (measuring) {
            stickyHeader.style.visibility = 'hidden';
            stickyHeader.classList.add('visible');
        }
        measuredStickyHeight = fitStickyHeader(stickyHeader);
        measuredRootFontSize = rootFontSize;
        if (measuring) {
            stickyHeader.style.visibility = visibility;
            stickyHeader.classList.remove('visible');
        }
    }
    // Enlarged text can make the compact bar taller than the banner; avoid
    // a negative threshold that would cover the primary links at scroll 0.
    // A condensing banner narrows PLAY as it scrolls; its resting height decides.
    const bannerHeight = bannerRestHeight(mainHeader, remeasure);
    const bannerThreshold = bannerHeight > measuredStickyHeight
        ? bannerHeight - measuredStickyHeight
        : bannerHeight;
    // A condensing banner holds still, PLAY included, until it matches the bar.
    const condensing = syncHeaderCondense(mainHeader, stickyHeader,
        bannerHeight > measuredStickyHeight ? bannerThreshold : 0, remeasure);
    // Hand over before the banner's PLAY is clipped, including enlarged text.
    const originalTop = joinGameBtn?.getBoundingClientRect().top + scrollPos;
    const threshold = mainJoinButtonVisible && !condensing
        ? Math.min(bannerThreshold, Math.max(0, originalTop - 4)) : bannerThreshold;
    // Configure compositor presence at scroll zero; the cached semantic handoff
    // below keeps focus and assistive technology in sync without event-time reads.
    const nativeHandoff = threshold > 0 && nativeHeaderHandoffSupported;
    if (nativeHandoff) {
        const end = `${threshold}px`;
        if (stickyHeader.style.getPropertyValue('--site-sticky-threshold') !== end) {
            stickyHeader.style.setProperty('--site-sticky-threshold', end);
        }
    }
    if (stickyHeader.hasAttribute('data-scroll-handoff') !== nativeHandoff) {
        stickyHeader.toggleAttribute('data-scroll-handoff', nativeHandoff);
    }
    stickyVisibilityThreshold = threshold;
    fittedStickyHeight = measuredStickyHeight;
    syncStickyHeaderVisibility(scrollPos, mainHeader, stickyHeader);
}

// The banner condenses into the sticky bar over the scroll it takes to reach the
// bar's height: it holds still at the top while its mark, wordmark, divider, PLAY
// and menu travel to their places in the bar and the tagline folds away. The bar
// then takes over from an identical picture. Script only measures; the scroll
// compositor draws every frame (site-header.css, "The banner condenses").
function bannerRestHeight(mainHeader, remeasure) {
    const root = document.documentElement;
    if (!root.hasAttribute('data-header-condense')) return (headerRestHeight = mainHeader.offsetHeight);
    if (!remeasure && headerRestHeight) return headerRestHeight;
    root.removeAttribute('data-header-condense');
    headerRestHeight = mainHeader.offsetHeight;
    root.setAttribute('data-header-condense', '');
    return headerRestHeight;
}

function syncHeaderCondense(mainHeader, stickyHeader, range, remeasure) {
    const root = document.documentElement;
    const usable = headerCondenseSupported && !headerCondenseMotion.matches && range >= 8;
    if (!usable) {
        root.removeAttribute('data-header-condense');
        headerCondenseRange = -1;
        return false;
    }
    // Measured for this size already, condensing or deliberately not.
    if (!remeasure && headerCondenseRange === range && headerCondenseWidth === window.innerWidth) {
        return root.hasAttribute('data-header-condense');
    }
    // Measure both bars at rest: the banner without its condensing frames, the bar
    // where it already stands (fixed, laid out while transparent).
    root.removeAttribute('data-header-condense');
    const hiddenBar = !stickyHeader.getClientRects().length;
    const visibility = stickyHeader.style.visibility;
    if (hiddenBar) {
        stickyHeader.style.visibility = 'hidden';
        stickyHeader.classList.add('visible');
    }
    const base = mainHeader.getBoundingClientRect();
    const bar = stickyHeader.getBoundingClientRect();
    const at = (element, origin) => {
        const rect = element.getBoundingClientRect();
        return { x: rect.left - origin.left, y: rect.top - origin.top, w: rect.width, h: rect.height };
    };
    const vars = {};
    const set = (name, value) => { vars[`--condense-${name}`] = `${Math.round(value * 100) / 100}${name.endsWith('-s') || name.endsWith('-sy') ? '' : 'px'}`; };
    const travel = (name, from, to) => {
        set(`${name}-x`, to.x + to.w / 2 - (from.x + from.w / 2));
        set(`${name}-y`, to.y + to.h / 2 - (from.y + from.h / 2));
    };
    const logo = mainHeader.querySelector('.header-link > .main-logo-image');
    const barLogo = stickyHeader.querySelector('.site-sticky-header-logo');
    const title = mainHeader.querySelector('.bannertext');
    const barTitle = stickyHeader.querySelector('.site-sticky-header-title');
    const link = mainHeader.querySelector('.header-link');
    const restoreBar = () => {
        if (!hiddenBar) return;
        stickyHeader.style.visibility = visibility;
        stickyHeader.classList.remove('visible');
    };
    const decline = () => {
        restoreBar();
        root.removeAttribute('data-header-condense-play');
        headerCondenseRange = range;
        headerCondenseWidth = window.innerWidth;
        return false;
    };
    if (!logo || !barLogo || !title || !barTitle || !link) return decline();
    const from = { logo: at(logo, base), title: at(title, base), link: at(link, base) };
    // A banner that stacks PLAY under its wordmark (the homepage on phones) keeps
    // its full-width invitation and the plain hand-over.
    const stacked = joinGameBtn && getComputedStyle(joinGameBtn).display !== 'none'
        && at(joinGameBtn, base).y >= from.link.y + from.link.h - 1;
    if (stacked) return decline();
    const to = { logo: at(barLogo, bar), title: at(barTitle, bar) };
    set('logo-s', to.logo.w / from.logo.w);
    travel('logo', from.logo, to.logo);
    // The wordmark scales by font size and starts where the bar's words start.
    const titleStyle = getComputedStyle(title);
    const barTitleStyle = getComputedStyle(barTitle);
    const titleScale = parseFloat(barTitleStyle.fontSize) / parseFloat(titleStyle.fontSize);
    const barWordsLeft = to.title.x + parseFloat(barTitleStyle.borderLeftWidth) + parseFloat(barTitleStyle.paddingLeft);
    set('title-s', titleScale);
    set('title-x', barWordsLeft - (from.title.x + from.title.w / 2 - titleScale * from.title.w / 2));
    set('title-y', to.title.y + to.title.h / 2 - (from.title.y + from.title.h / 2));
    // The hairline between mark and wordmark becomes the bar title's left edge.
    const gap = parseFloat(getComputedStyle(link).columnGap) || 0;
    const divider = { x: from.logo.x + from.logo.w + gap, y: from.link.y, w: 1, h: from.link.h };
    const barDivider = { x: to.title.x, y: to.title.y, w: 1, h: to.title.h };
    set('divider-sy', barDivider.h / Math.max(1, divider.h));
    travel('divider', divider, barDivider);
    // PLAY stays a whole, pressable button: it narrows to the bar's size while
    // the rest of its invitation folds away. Measure where it then stands, and
    // the menu beside it, before choosing how far each travels.
    const play = joinGameBtn && getComputedStyle(joinGameBtn).display !== 'none' ? joinGameBtn : null;
    const barPlay = scrolledJoinButton && getComputedStyle(scrolledJoinButton).display !== 'none' ? scrolledJoinButton : null;
    const toggle = mainHeader.querySelector('.site-menu-toggle');
    const barToggle = stickyHeader.querySelector('.site-menu-toggle');
    root.toggleAttribute('data-header-condense-play', !!(play && barPlay));
    let toggleEnd = toggle ? at(toggle, base) : null;
    if (play && barPlay) {
        const a = at(play, base);
        const b = at(barPlay, bar);
        const folds = [...play.querySelectorAll('.join-game-middle, .join-game-end')];
        const saved = [play.getAttribute('style'), ...folds.map(fold => fold.getAttribute('style'))];
        // Scaled to the bar's height about its centre, so the banner never changes height.
        const scale = b.h / a.h;
        const width = b.w / scale;
        play.style.setProperty('width', `${width}px`, 'important');
        play.style.setProperty('min-width', '0', 'important');
        play.style.setProperty('flex-grow', '0', 'important');
        play.style.setProperty('box-sizing', 'border-box', 'important');
        play.style.setProperty('white-space', 'nowrap', 'important');
        play.style.setProperty('flex-wrap', 'nowrap', 'important');
        folds.forEach(fold => fold.style.setProperty('display', 'none', 'important'));
        const end = at(play, base);
        if (toggle) toggleEnd = at(toggle, base);
        [play, ...folds].forEach((element, index) => {
            if (saved[index] === null) element.removeAttribute('style');
            else element.setAttribute('style', saved[index]);
        });
        set('play-s', scale);
        set('play-w0', a.w);
        set('play-w', width);
        set('play-gap', parseFloat(getComputedStyle(play).columnGap) || 0);
        set('play-x', b.x + b.w / 2 - (end.x + end.w / 2));
        set('play-y', b.y + b.h / 2 - (end.y + end.h / 2));
    }
    if (toggle && barToggle) {
        const b = at(barToggle, bar);
        set('menu-s', b.h / toggleEnd.h);
        travel('menu', toggleEnd, b);
    }
    restoreBar();
    set('range', range);
    set('clip', base.height - bar.height);
    for (const [name, value] of Object.entries(vars)) {
        if (root.style.getPropertyValue(name) !== value) root.style.setProperty(name, value);
    }
    root.setAttribute('data-header-condense', '');
    headerCondenseRange = range;
    headerCondenseWidth = window.innerWidth;
    return true;
}
headerCondenseMotion.addEventListener?.('change', () => handleScroll(window.scrollY, true));
// The menu buttons join both bars after this script runs, and fonts can land
// later still; measure the condensing again once the bars are complete.
(function () {
    let queued = false;
    const remeasure = () => {
        if (queued) return;
        queued = true;
        requestAnimationFrame(() => {
            queued = false;
            handleScroll(window.scrollY, true);
        });
    };
    const bars = [document.querySelector('header[role="banner"]'), document.getElementById('site-sticky-header')];
    const watcher = new MutationObserver(remeasure);
    bars.forEach(bar => { if (bar) watcher.observe(bar, { childList: true, subtree: true }); });
    document.fonts?.ready.then(remeasure);
    window.addEventListener('load', remeasure);
})();

function syncStickyHeaderVisibility(scrollPos,
    mainHeader = document.querySelector('header[role="banner"]'),
    stickyHeader = document.getElementById('site-sticky-header')) {
    if (!mainHeader || !stickyHeader || !Number.isFinite(stickyVisibilityThreshold)) return;
    const willBeVisible = scrollPos >= stickyVisibilityThreshold;
    // A focused sticky link must not disappear from the keyboard's location
    // when scrolling or resizing brings the original banner back into view.
    if (!willBeVisible && stickyHeader.contains(document.activeElement)) {
        const target = document.activeElement === scrolledJoinButton ? joinGameBtn
            : document.activeElement?.matches('.site-menu-toggle')
                ? mainHeader.querySelector('.site-menu-toggle') : mainHeader.querySelector('.header-link');
        target?.focus({ preventScroll: true });
    }
    stickyHeader.classList.toggle('visible', willBeVisible);
    if (stickyHeader.inert === willBeVisible) stickyHeader.inert = !willBeVisible;
    const hidden = String(!willBeVisible);
    if (stickyHeader.getAttribute('aria-hidden') !== hidden) stickyHeader.setAttribute('aria-hidden', hidden);
    const visibleHeight = `${willBeVisible ? fittedStickyHeight : 0}px`;
    if (document.documentElement.style.getPropertyValue('--site-visible-sticky-height') !== visibleHeight) {
        document.documentElement.style.setProperty('--site-visible-sticky-height', visibleHeight);
    }
}

function fitStickyHeader(stickyHeader) {
    // The brand and controls share normal flex layout, including wrapping.
    // Measure that result for anchor clearance and the reading-progress line.
    const height = stickyHeader.getBoundingClientRect().height;
    const rootStyle = document.documentElement.style;
    if (rootStyle.getPropertyValue('--site-sticky-height') !== `${height}px`) rootStyle.setProperty('--site-sticky-height', `${height}px`);
    return height;
}

const customAlertDialog = document.getElementById('custom-alert');
const customAlertMessage = document.getElementById('custom-alert-message');
const customAlertCloseButton = document.getElementById('custom-alert-close');
const loadingDialog = document.getElementById('loading-dialog');
const customAlertQueue = [];
const customAlertFaces = customAlertDialog.querySelector('.custom-alert-faces');
const customAlertMotion = window.matchMedia?.('(prefers-reduced-motion: no-preference)');
let customAlertDeal = null;
customAlertMotion?.addEventListener?.('change', () => customAlertDeal?.cancel());
let customAlertActive = null;
let customAlertPreviousFocus = null;
let customAlertOwnsScrollLock = false;
let loadingDialogPreviousFocus = null;
let loadingDialogOwnsScrollLock = false;

function closeCustomAlert() {
    window.LwcCelebrate?.skip();
    if (customAlertDialog.hidden) {
        return;
    }

    const dismissed = customAlertActive;
    if (customAlertQueue.length) customAlertQueue[0].handover = true;
    customAlertDeal?.cancel();
    customAlertDeal = null;
    const restoreFocus = customAlertDialog.contains(document.activeElement) || document.activeElement === document.body;
    const previousFocus = customAlertPreviousFocus;
    customAlertActive = null;
    customAlertDialog.hidden = true;
    customAlertPreviousFocus = null;

    if (!customAlertQueue.length) {
        if (customAlertOwnsScrollLock) {
            if (loadingDialog.hidden) document.body.classList.remove('no-scroll');
            else loadingDialogOwnsScrollLock = true;
        }
        customAlertOwnsScrollLock = false;
    }

    if (!loadingDialog.hidden) {
        loadingDialog.querySelector('.loading-dialog-panel')?.focus({ preventScroll: true });
    } else if (restoreFocus && previousFocus?.isConnected && !previousFocus.closest('[hidden], [inert]')
        && !previousFocus.disabled && previousFocus.getClientRects().length) {
        previousFocus.focus({ preventScroll: true });
    }

    // Body or a removed opener cannot receive focus. Do not leave the old
    // control focused while a discrete display transition retains its paint.
    if (customAlertDialog.contains(document.activeElement)) document.activeElement.blur();
    dismissed?.resolve();
    // Existing .then callbacks (including field focus/navigation) run before the next alert opens.
    queueMicrotask(showNextCustomAlert);
}

customAlertDialog.addEventListener('keydown', function (event) {
    if (event.key === 'Escape') {
        event.preventDefault();
        event.stopPropagation();
        closeCustomAlert();
        return;
    }

    trapFocusWithin(customAlertDialog, event);
    if (event.key === 'Tab') event.stopPropagation();
});

document.addEventListener('keydown', function (event) {
    if (!loadingDialog.hidden && customAlertDialog.hidden && event.key === 'Tab') {
        event.preventDefault();
        loadingDialog.querySelector('.loading-dialog-panel')?.focus({ preventScroll: true });
        return;
    }
    if (customAlertDialog.hidden || customAlertDialog.contains(event.target)) return;
    if (event.key === 'Escape') {
        event.preventDefault();
        event.stopPropagation();
        closeCustomAlert();
    } else trapFocusWithin(customAlertDialog, event);
});

loadingDialog.addEventListener('keydown', function (event) {
    if (event.key !== 'Tab') {
        return;
    }

    event.preventDefault();
    loadingDialog.querySelector('.loading-dialog-panel')?.focus();
});

const CUSTOM_ALERT_TONE_ICONS = {
    success: 'fa-check',
    warning: 'fa-exclamation',
    danger: 'fa-xmark',
    info: 'fa-info'
};
const CUSTOM_ALERT_ID_PATTERN = /\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi;

// The tone only picks the medallion and accent; every caller keeps its own wording.
function inferCustomAlertTone(message) {
    const text = String(message);
    if (/\b(fail(?:ed|ure|ing|s)?|error|interrupted|unsuccessful(?:ly)?|rejected|denied|declined|timeout|timed out)\b/i.test(text)) return 'danger';
    // A success word inside a negation, uncertainty or validation request must never celebrate.
    if (/\b(not|never|no|nothing|none|neither|cannot|unable|may|maybe|might|perhaps|possibly|could|should|would|being|if|pending|awaiting|unconfirmed|unverified|uncertain|unclear|unknown|missing|invalid|required|must be|unavailable|skipped|cancelled|canceled|expired|unsent|try again|enter|select|provide|please complete|change at least)\b|\b\w+n['’]t\b/i.test(text)) return 'warning';
    const future = /\b(will|can|when|once)\b/i.exec(text);
    if (future && /\b(received|submitted|sent|saved|copied)\b/i.test(text.slice(future.index + future[0].length))) return 'warning';
    if (text.includes('?')) return 'info';
    if (/\b(received|submitted|sent|saved|copied)\b/i.test(text)) return 'success';
    return 'info';
}

function renderCustomAlertMessage(message) {
    const text = String(message);
    customAlertMessage.tabIndex = -1;
    customAlertMessage.scrollTop = 0;
    const separator = /\r?\n[\t ]*\r?\n/.exec(text);
    const lead = document.createElement('span');
    lead.className = 'custom-alert-lead';
    lead.append(splitCustomAlertIds(separator ? text.slice(0, separator.index) : text));
    customAlertMessage.replaceChildren(lead);
    if (separator) {
        // Preserve the exact separator bytes outside the styled detail block.
        customAlertMessage.append(document.createTextNode(separator[0]));
        const detail = document.createElement('span');
        detail.className = 'custom-alert-detail';
        detail.append(splitCustomAlertIds(text.slice(separator.index + separator[0].length)));
        customAlertMessage.append(detail);
    }
}

function splitCustomAlertIds(text) {
    const nodes = document.createDocumentFragment();
    let last = 0;
    for (const match of text.matchAll(CUSTOM_ALERT_ID_PATTERN)) {
        if (match.index > last) nodes.append(document.createTextNode(text.slice(last, match.index)));
        const id = document.createElement('code');
        id.className = 'custom-alert-id';
        id.textContent = match[0];
        nodes.append(id);
        last = match.index + match[0].length;
    }
    if (last < text.length) nodes.append(document.createTextNode(text.slice(last)));
    return nodes;
}

function customAlert(message, options) {
    return new Promise(resolve => {
        customAlertQueue.push({ message: String(message), options, resolve });
        if (customAlertActive) updateCustomAlertDeck();
        else showNextCustomAlert();
    });
}

function updateCustomAlertDeck() {
    const depth = String(Math.min(2, customAlertQueue.length));
    if (customAlertDialog.dataset.queued !== depth) customAlertDialog.dataset.queued = depth;
}

function renderCustomAlertMark(tone, portrait, handover) {
    const previous = customAlertFaces.firstElementChild;
    const mark = document.createElement('span');
    mark.className = 'custom-alert-mark';
    mark.dataset.tone = tone;
    mark.setAttribute('aria-hidden', 'true');
    if (tone === 'success' && portrait instanceof HTMLImageElement && portrait.hasAttribute('src')) {
        const stamp = portrait.cloneNode(false);
        stamp.className = 'custom-alert-portrait';
        mark.append(stamp);
    }
    const icon = document.createElement('i');
    icon.className = `fas ${CUSTOM_ALERT_TONE_ICONS[tone]}`;
    mark.append(icon);
    customAlertFaces.replaceChildren(mark);

    // Both faces belong to their own entry. An interrupted flip can only remove its outgoing face.
    if (handover && customAlertMotion?.matches && previous.dataset.tone !== tone) {
        mark.classList.add('is-turning-in');
        previous.classList.remove('is-turning-in');
        previous.classList.add('is-turning-out');
        customAlertFaces.append(previous);
        const removeOutgoing = event => {
            if (event.target === previous && event.animationName === 'alertTurnOut') previous.remove();
        };
        previous.addEventListener('animationend', removeOutgoing);
        previous.addEventListener('animationcancel', removeOutgoing);
    }
}

function showNextCustomAlert() {
    if (customAlertActive || !customAlertQueue.length) return;
    window.LwcCelebrate?.skip();
    const entry = customAlertQueue.shift();
    customAlertActive = entry;
    const activeElement = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    customAlertPreviousFocus = !loadingDialog.hidden && loadingDialog.contains(activeElement)
        ? loadingDialogPreviousFocus : activeElement;
    const { message, options } = entry;
    const requestedTone = options && options.tone;
    const tone = Object.prototype.hasOwnProperty.call(CUSTOM_ALERT_TONE_ICONS, requestedTone)
        ? requestedTone
        : inferCustomAlertTone(message);
    customAlertDialog.dataset.tone = tone;
    customAlertDialog.toggleAttribute('data-handover', !!entry.handover);
    updateCustomAlertDeck();
    renderCustomAlertMark(tone, options?.portrait, entry.handover);
    renderCustomAlertMessage(message);

    customAlertDialog.hidden = false;
    customAlertOwnsScrollLock ||= !document.body.classList.contains('no-scroll');
    document.body.classList.add('no-scroll');
    if (entry.handover && customAlertMotion?.matches) {
        customAlertDeal = customAlertDialog.querySelector('.custom-alert-panel').animate?.(
            [{ transform: 'translateY(-10px) scale(.96)' }, { transform: 'none' }],
            { duration: 320, easing: 'cubic-bezier(.2, 0, 0, 1)' });
    }
    if (tone === 'success') celebrateCustomAlert(options && options.celebrate);
    requestAnimationFrame(() => {
        updateCustomAlertMessageFocus();
        if (customAlertActive === entry && !customAlertDialog.hidden
            && (document.activeElement === activeElement || document.activeElement === document.body
                || customAlertDialog.contains(document.activeElement))) {
            customAlertCloseButton.focus({ preventScroll: true });
        }
    });
}

// A received submission is a milestone: the medallion rises by default and a
// caller marking a bigger moment asks for a burst. Short phone sheets hide the
// medallion, so the panel takes the glow instead.
function celebrateCustomAlert(level) {
    const celebrate = window.LwcCelebrate;
    if (!celebrate) return;
    const mark = customAlertDialog.querySelector('.custom-alert-mark');
    const panel = customAlertDialog.querySelector('.custom-alert-panel');
    const visibleMark = mark && mark.getClientRects().length ? mark : null;
    celebrate.play(visibleMark || panel, {
        level: visibleMark ? (level === 'burst' ? 'burst' : level === 'glow' ? 'glow' : 'rise') : 'glow',
        tone: 'success',
        delay: 450
    });
}

function updateCustomAlertMessageFocus() {
    if (!customAlertDialog.hidden) {
        customAlertMessage.tabIndex = customAlertMessage.scrollHeight > customAlertMessage.clientHeight + 1 ? 0 : -1;
    }
}

const customAlertMessageResizeObserver = new ResizeObserver(updateCustomAlertMessageFocus);
customAlertMessageResizeObserver.observe(customAlertMessage);

function showLoading() {
    if (!loadingDialog.hidden) return;
    const activeElement = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    loadingDialogPreviousFocus = !customAlertDialog.hidden && customAlertDialog.contains(activeElement)
        ? customAlertPreviousFocus : activeElement;
    loadingDialogOwnsScrollLock = !document.body.classList.contains('no-scroll');

    loadingDialog.hidden = false;

    document.body.classList.add('no-scroll');
    if (customAlertDialog.hidden) loadingDialog.querySelector('.loading-dialog-panel')?.focus({ preventScroll: true });
}

function hideLoading() {
    if (loadingDialog.hidden) return;
    const restoreFocus = loadingDialog.contains(document.activeElement) || document.activeElement === document.body;
    loadingDialog.hidden = true;

    if (loadingDialogOwnsScrollLock) {
        if (customAlertDialog.hidden) document.body.classList.remove('no-scroll');
        else customAlertOwnsScrollLock = true;
    }
    loadingDialogOwnsScrollLock = false;

    if (customAlertDialog.hidden && restoreFocus && loadingDialogPreviousFocus?.isConnected
        && !loadingDialogPreviousFocus.closest('[hidden], [inert]') && !loadingDialogPreviousFocus.disabled
        && loadingDialogPreviousFocus.getClientRects().length) {
        loadingDialogPreviousFocus.focus({ preventScroll: true });
    }

    if (loadingDialog.contains(document.activeElement)) document.activeElement.blur();
    loadingDialogPreviousFocus = null;
}

function trapFocusWithin(container, event) {
    if (event.key !== 'Tab') {
        return;
    }

    const focusable = Array.from(container.querySelectorAll('a[href], button, input, select, textarea, [tabindex]:not([tabindex="-1"])'))
        .filter(element => !element.disabled && element.offsetParent !== null);

    if (!focusable.length) {
        event.preventDefault();
        container.querySelector('[tabindex="-1"]')?.focus();
        return;
    }

    const first = focusable[0];
    const last = focusable[focusable.length - 1];
    const active = document.activeElement;

    if (!container.contains(active) || !focusable.includes(active)) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
    } else if (event.shiftKey && active === first) {
        event.preventDefault();
        last.focus();
    } else if (!event.shiftKey && active === last) {
        event.preventDefault();
        first.focus();
    }
}

customAlertCloseButton.addEventListener('click', function () {
    closeCustomAlert();
});

function fetchWithTimeout(url, options = {}, timeout = 10000) {
    const timeoutController = typeof AbortController !== 'undefined' && !options.signal
        ? new AbortController()
        : null;
    const fetchOptions = timeoutController
        ? { ...options, signal: timeoutController.signal }
        : options;

    return new Promise((resolve, reject) => {
        const timer = setTimeout(() => {
            if (timeoutController) timeoutController.abort();
            reject(new Error('Request timed out'));
        }, timeout);

        fetch(url, fetchOptions)
            .then(response => {
                clearTimeout(timer);
                resolve(response);
            })
            .catch(err => {
                clearTimeout(timer);
                reject(err && err.name === 'AbortError' ? new Error('Request timed out') : err);
            });
    });
}

// The header runs before either portrait can be drawn. Use the browser's first
// drawable frame, including on a history restore, without waiting for an image.
(function () {
    if (!window.navigation || !('onpageswap' in window) || !('onpagereveal' in window)) return;
    const reduced = window.matchMedia?.('(prefers-reduced-motion: reduce)');
    const storageKey = 'lwc-route-handover';
    const into = 'lwc-athlete-into';
    const back = 'lwc-athlete-return';
    const pageKey = url => url.pathname + url.search + url.hash;
    function athlete(url) {
        const match = /^\/athlete\/([^/]+)\/?$/i.exec(url.pathname);
        if (!match) return null;
        try { return decodeURIComponent(match[1]).toLowerCase(); }
        catch { return null; }
    }
    function read() {
        try {
            const record = JSON.parse(sessionStorage.getItem(storageKey));
            return record && Date.now() - record.at < 30 * 60 * 1000 ? record : null;
        } catch { return null; }
    }
    function save(record) {
        try { sessionStorage.setItem(storageKey, JSON.stringify(record)); }
        catch { /* Storage is optional. */ }
    }
    function ready(img) {
        if (!img?.complete || !img.naturalWidth || img.hasAttribute('data-lwc-portrait-fallback')) return false;
        if (img.closest('[data-lwc-image-role="brand"]')) return false;
        const box = img.getBoundingClientRect();
        return box.width > 0 && box.height > 0 && box.bottom > 0 && box.top < innerHeight
            && box.right > 0 && box.left < innerWidth;
    }
    function profilePortrait() {
        const img = document.querySelector('#detailsModal #modalProfilePic');
        return ready(img) ? img.closest('.portrait-wrapper') || img : null;
    }
    let source;
    let traversal;
    window.navigation.addEventListener('navigate', event => {
        source = event.sourceElement;
        traversal = event.navigationType === 'traverse' && !event.destination.sameDocument ? event : null;
    });
    function listPortrait(slug) {
        const escaped = CSS.escape(slug);
        const selector = 'a[href$="/athlete/' + escaped + '" i] img, [data-athlete-slug="' + escaped + '" i] img[data-lwc-portrait]';
        const pressed = (source || document.activeElement)?.closest('tr, li, article, [data-athlete-slug]');
        for (const scope of [pressed, document]) {
            if (!scope) continue;
            for (const img of scope.querySelectorAll(selector)) {
                if (ready(img)) return img;
            }
        }
        return null;
    }
    function capture(portrait, transition) {
        portrait.style.viewTransitionName = 'lwc-athlete-handover';
        const clear = () => { portrait.style.viewTransitionName = ''; };
        transition.finished.then(clear, clear);
    }
    // Land the old picture on a transparent box. Capturing the destination
    // portrait itself would disable its viewer and the flag link during flight.
    function land(portrait, transition) {
        const box = portrait.getBoundingClientRect();
        const target = document.createElement('span');
        target.setAttribute('aria-hidden', 'true');
        Object.assign(target.style, {
            position: 'fixed', pointerEvents: 'none', left: box.left + 'px', top: box.top + 'px',
            width: box.width + 'px', height: box.height + 'px', viewTransitionName: 'lwc-athlete-handover'
        });
        document.body.append(target);
        const remove = () => target.remove();
        transition.finished.then(remove, remove);
    }
    window.addEventListener('pageswap', event => {
        const transition = event.viewTransition;
        // A cached history entry can have a real transition and no pageswap
        // activation. The preceding native traverse still has its destination.
        const url = event.activation?.entry?.url || (traversal && !traversal.signal.aborted && traversal.destination.url);
        traversal = null;
        if (!transition?.types || !url || reduced?.matches) return;
        const destination = new URL(url);
        if (destination.origin !== location.origin) return;
        const here = new URL(location.href);
        const opening = athlete(destination);
        const current = athlete(here);
        if (opening && !current) {
            const portrait = listPortrait(opening);
            save({ origin: pageKey(here), slug: opening, at: Date.now(), scrollY, vw: innerWidth, leg: into, handover: !!portrait });
            if (portrait) {
                transition.types.add(into);
                capture(portrait, transition);
            }
            return;
        }
        if (!current || document.readyState !== 'complete') return;
        const record = read();
        if (record?.slug !== current || record.origin !== pageKey(destination)) return;
        const portrait = profilePortrait();
        save({ ...record, leg: back, handover: !!portrait });
        transition.types.add(back); // Let the journey handler keep the transition to the recorded origin.
        if (portrait) capture(portrait, transition);
    });
    window.addEventListener('pagereveal', event => {
        const transition = event.viewTransition;
        const activation = window.navigation.activation;
        if (!transition?.types || !activation?.from?.url || reduced?.matches || activation.navigationType === 'reload') return;
        const from = new URL(activation.from.url);
        if (from.origin !== location.origin) return;
        const record = read();
        if (!record) return;
        const here = new URL(location.href);
        const current = athlete(here);
        let portrait;
        let type;
        if (current && current === record.slug && record.origin === pageKey(from)) {
            type = into;
            portrait = record.leg === into && record.handover && profilePortrait();
        } else if (!current && athlete(from) === record.slug && record.origin === pageKey(here)) {
            type = back;
            const traverse = activation.navigationType === 'traverse';
            // A cached page has its layout. A still-parsing page or a resized
            // viewport should use native restoration without a premature jump.
            if (traverse && document.readyState !== 'loading' && record.vw === innerWidth && Number.isFinite(record.scrollY)) {
                window.scrollTo({ top: record.scrollY, left: scrollX, behavior: 'instant' });
            }
            const settled = !traverse || Math.abs(scrollY - record.scrollY) <= 4;
            if (record.leg === back && record.handover && settled) portrait = listPortrait(record.slug);
        } else {
            return;
        }
        transition.types.add('lwc-athlete-arrival');
        if (portrait) {
            transition.types.add(type);
            land(portrait, transition);
        } else {
            transition.types.delete(type);
        }
    });
})();

// The tiny head hook observes the incoming native transition before blocking
// resources: a slow arrival can be skipped before pagereveal, which then has
// no transition. Keep later lifecycle handling here, out of every HTML page.
(function () {
    const observed = new WeakSet();
    function observe(transition) {
        if (!transition || observed.has(transition)) return;
        observed.add(transition);
        transition.ready.catch(error => {
            if (!(error instanceof DOMException)
                || !['AbortError', 'InvalidStateError', 'TimeoutError'].includes(error.name)) throw error;
        });
    }
    for (const name of ['pageswap', 'pagereveal']) {
        window.addEventListener(name, event => observe(event.viewTransition));
    }

    if (!document.querySelector('link[href*="entry-journey"]')) return;
    const journeyPath = /^\/(?:play|join|select-athlete|dashboard|pheno-age|bortz-age|apply|review)?\/?$/i;
    // Decide at capture time, using the final URL after redirects. A stylesheet
    // change during navigate can miss the browser's transition opt-in snapshot.
    window.addEventListener('pageswap', event => {
        const url = event.activation?.entry?.url;
        if (!event.viewTransition || !url) return;
        const destination = new URL(url);
        const homeBoard = location.pathname === '/' && !location.search && !location.hash
            && !destination.search && !destination.hash && /^\/leaderboard\/?$/i.test(destination.pathname)
            && event.activation?.navigationType !== 'traverse'
            && !matchMedia('(prefers-reduced-motion: reduce)').matches;
        const athleteReturn = event.viewTransition.types?.has('lwc-athlete-return');
        if (destination.origin !== location.origin || (!journeyPath.test(destination.pathname) && !homeBoard && !athleteReturn)) {
            event.viewTransition.skipTransition();
        }
    });
})();

// The navigation dialog mirrors the footer. Native modality keeps background
// links out of keyboard and assistive-technology navigation, including late content.
(function initializeSiteNavigation() {
    // Parsing an HTML fragment during the main parse can release Chromium's
    // pending rel=expect links. Build only once the receiving page is complete,
    // so native transitions still capture the server-rendered board.
    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initializeSiteNavigation, { once: true });
        return;
    }
    // Script-only controls stay in the shared asset, keeping page HTML small.
    const primary = document.createElement('button');
    primary.type = 'button';
    primary.className = 'site-menu-toggle';
    primary.hidden = true;
    primary.setAttribute('aria-label', 'Menu');
    primary.setAttribute('aria-expanded', 'false');
    primary.setAttribute('aria-controls', 'site-menu');
    primary.setAttribute('aria-haspopup', 'dialog');
    primary.innerHTML = '<span class="site-menu-toggle-bars" aria-hidden="true"><span></span><span></span><span></span></span>';
    document.querySelector('.site-header-actions')?.append(primary);
    const stickyToggle = primary.cloneNode(true);
    stickyToggle.classList.add('site-sticky-menu-toggle');
    document.querySelector('.site-sticky-actions')?.append(stickyToggle);
    const dialog = document.createElement('dialog');
    dialog.id = 'site-menu';
    dialog.className = 'site-menu';
    dialog.hidden = true;
    dialog.setAttribute('aria-label', 'Site menu');
    dialog.innerHTML = `<div class="site-menu-backdrop" data-site-menu-close></div>
        <nav class="site-menu-panel" aria-label="Site" tabindex="-1">
        <div class="site-menu-toolbar"><span class="site-menu-grip" aria-hidden="true"></span><button type="button" class="site-menu-close" aria-label="Close menu" data-site-menu-close><span aria-hidden="true"></span></button></div>
        <div class="site-menu-body"></div></nav>`;
    document.body.append(dialog);
    const stickyHeader = document.getElementById('site-sticky-header');
    const menu = document.getElementById('site-menu');
    const panel = menu?.querySelector('.site-menu-panel');
    const body = menu?.querySelector('.site-menu-body');
    const toggles = Array.from(document.querySelectorAll('.site-menu-toggle'));
    const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');
    const sheetQuery = matchMedia('(max-width: 640px)');

    if (!menu || !panel || !body || !toggles.length) return;
    let builtFrom = null;
    function build() {
        const footer = document.querySelector('.footer');
        if (!footer || builtFrom === footer) return Boolean(footer);
        builtFrom = footer;
        const nodes = [];
        for (const [selector, className] of [['.footer-column--explore', 'site-menu-pages'], ['.footer-column--follow', 'site-menu-follow']]) {
            const source = footer.querySelector(selector);
            if (!source) continue;
            const copy = source.cloneNode(true);
            copy.className = source.className + ' ' + className;
            copy.querySelectorAll('[id], [data-label-dismissed]').forEach(element => {
                element.removeAttribute('id');
                element.removeAttribute('data-label-dismissed');
            });
            copy.querySelectorAll('.nav-glide').forEach(element => element.remove());
            nodes.push(copy);
        }
        body.replaceChildren(...nodes);
        body.querySelectorAll('.footer-link').forEach((link, index) => link.style.setProperty('--site-menu-i', String(index)));
        window.LwcNavGlide?.(body.querySelector('.site-menu-pages'));
        return true;
    }
    let navigationAvailable = null;
    const initialize = () => {
        const footer = document.querySelector('.footer');
        const available = Boolean(footer && getComputedStyle(footer).display !== 'none');
        if (available === navigationAvailable) return;
        navigationAvailable = available;
        document.body.classList.toggle('has-site-menu', available);
        toggles.forEach(toggle => { toggle.hidden = !available; });
        if (available) {
            document.querySelector('.site-header-actions')?.append(primary);
            stickyHeader?.querySelector('.site-sticky-actions')?.append(stickyToggle);
            document.body.append(menu);
        } else {
            close(false, true);
            toggles.forEach(toggle => toggle.remove());
            menu.remove();
        }
        handleScroll(window.scrollY, true);
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initialize, { once: true });
    else initialize();
    // Only the play-flow route class changes footer availability. Dialog and
    // menu scroll locks must not force a page-wide style read before painting.
    let playFlowRoute = document.body.classList.contains('play-flow-route');
    new MutationObserver(() => {
        const current = document.body.classList.contains('play-flow-route');
        if (current === playFlowRoute) return;
        playFlowRoute = current;
        initialize();
    }).observe(document.body, { attributes: true, attributeFilter: ['class'] });

    let opener = null;
    let closeTimer = 0;
    let drag = null;
    const isOpen = () => menu.open && !menu.classList.contains('is-closing');
    function resetDrag() {
        if (drag && panel.hasPointerCapture(drag.id)) panel.releasePointerCapture(drag.id);
        drag = null;
        panel.classList.remove('is-dragging');
        panel.style.removeProperty('translate');
        menu.style.removeProperty('--site-menu-drag');
    }
    function open(fromToggle, fromKeyboard) {
        if (isOpen() || !customAlertDialog.hidden || !loadingDialog.hidden || !build()) return;
        clearTimeout(closeTimer);
        opener = fromToggle || document.activeElement;
        resetDrag();
        menu.classList.remove('is-closing');
        menu.dataset.layout = sheetQuery.matches ? 'sheet' : 'panel';
        menu.hidden = false;
        menu.toggleAttribute('data-page-scrollbar', innerWidth > document.documentElement.clientWidth);
        document.body.classList.add('site-menu-open');
        menu.showModal();
        positionPanel(opener);
        toggles.forEach(toggle => toggle.setAttribute('aria-expanded', 'true'));
        panel.getBoundingClientRect();
        menu.classList.add('is-open');
        // A keyboard opening lands on the first link; a pointer opening rests
        // on the current page (or the panel) so no link looks pre-selected.
        const current = body.querySelector('.site-menu-pages [aria-current="page"]')
            || (fromKeyboard ? body.querySelector('.footer-link') : null);
        (current || panel).focus({ preventScroll: true });
        if (current) {
            const link = current.getBoundingClientRect(), viewport = body.getBoundingClientRect();
            body.scrollTop += Math.max(0, link.bottom - viewport.bottom) + Math.min(0, link.top - viewport.top);
        }
    }
    function finishClose(restoreFocus) {
        clearTimeout(closeTimer);
        const previous = opener;
        opener = null;
        menu.close();
        menu.hidden = true;
        menu.classList.remove('is-open', 'is-closing');
        document.body.classList.remove('site-menu-open');
        resetDrag();
        const usable = element => {
            if (!element?.isConnected || element.closest('[hidden], [inert]')) return false;
            const rect = element.getBoundingClientRect();
            return rect.width > 0 && rect.height > 0 && rect.bottom > 0 && rect.top < innerHeight;
        };
        if (restoreFocus) {
            const target = usable(previous) ? previous : toggles.find(usable);
            target?.focus({ preventScroll: true });
        }
        if (menu.contains(document.activeElement)) document.activeElement.blur();
    }
    function close(restoreFocus = true, immediately = false) {
        if (!menu.open) return;
        resetDrag();
        menu.classList.remove('is-open');
        menu.classList.add('is-closing');
        toggles.forEach(toggle => toggle.setAttribute('aria-expanded', 'false'));
        clearTimeout(closeTimer);
        if (immediately || reduceMotion.matches) finishClose(restoreFocus);
        else closeTimer = setTimeout(() => finishClose(restoreFocus), 240);
    }
    function positionPanel(toggle) {
        const rect = (toggle || toggles[0]).getBoundingClientRect();
        const right = menu.getBoundingClientRect().right - rect.right;
        // A short landscape or enlarged banner can leave no room beneath its
        // toggle. Keep a usable viewport-contained panel in that case.
        const top = Math.max(12, Math.min(rect.bottom + 10, innerHeight - 240));
        // When the panel cannot hang directly below its opener, keep Close inside it.
        menu.toggleAttribute('data-inline-close', rect.top < 0 || top < rect.bottom + 10);
        menu.style.setProperty('--site-menu-top', Math.round(top) + 'px');
        menu.style.setProperty('--site-menu-right', Math.max(12, Math.round(right)) + 'px');
        menu.style.setProperty('--site-menu-origin', Math.round(rect.width / 2) + 'px');
    }
    let labelFrame = 0;
    function fitLabel() {
        labelFrame = 0;
        if (!isOpen()) return;
        const follow = body.querySelector('.site-menu-follow');
        const link = follow?.querySelector('.footer-link:focus-visible')
            || (matchMedia('(hover: hover)').matches && follow?.querySelector('.footer-link:hover'));
        const label = link && link.querySelector('.footer-link-label');
        if (!label) return;

        const viewport = body.getBoundingClientRect();
        const anchor = link.getBoundingClientRect(), rect = label.getBoundingClientRect();
        const naturalTop = label.classList.contains('is-below')
            ? anchor.top - (rect.top - anchor.bottom) - rect.height : rect.top;
        const previousShift = parseFloat(label.style.getPropertyValue('--footer-label-shift')) || 0;
        const left = viewport.left + body.clientLeft;
        const shift = Math.max(left + 3 - (rect.left - previousShift),
            Math.min(0, left + body.clientWidth - 3 - (rect.right - previousShift)));
        label.classList.toggle('is-below', naturalTop < viewport.top + 3);
        if (Math.abs(shift - previousShift) > 0.1) label.style.setProperty('--footer-label-shift', `${shift}px`);
    }
    function scheduleLabelFit() {
        if (isOpen() && !labelFrame) labelFrame = requestAnimationFrame(fitLabel);
    }
    for (const eventName of ['focusin', 'focusout', 'pointerover', 'pointerout']) {
        body.addEventListener(eventName, event => {
            if (event.target.closest('.site-menu-follow .footer-link')) scheduleLabelFit();
        });
    }
    body.addEventListener('scroll', scheduleLabelFit, { passive: true });
    window.addEventListener('resize', scheduleLabelFit);
    // Keyboard and assistive activations have no click count. Restoring focus
    // after Escape can leave the opener focus-visible even on the next tap.
    toggles.forEach(toggle => toggle.addEventListener('click', event => isOpen() ? close() : open(toggle, event.detail === 0)));
    menu.addEventListener('click', event => {
        if (!(event.target instanceof Element)) return;
        if (event.target.closest('[data-site-menu-close]')) close();
        else if (event.target.closest('a[href]')) close(true, true);
    });
    menu.addEventListener('cancel', event => { event.preventDefault(); close(); });
    menu.addEventListener('keydown', event => {
        if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); close(); }
        else trapFocusWithin(panel, event);
    });
    sheetQuery.addEventListener('change', () => close(true, true));
    window.addEventListener('pagehide', () => close(false, true));
    window.addEventListener('resize', () => { if (isOpen()) { resetDrag(); positionPanel(opener); } });
    reduceMotion.addEventListener('change', () => {
        resetDrag();
        if (menu.classList.contains('is-closing')) finishClose(true);
    });
    // Alert/loading panels can arrive asynchronously while navigation is open.
    const overlayObserver = new MutationObserver(() => {
        if (menu.open && (!customAlertDialog.hidden || !loadingDialog.hidden)) {
            const returnFocus = opener;
            close(false, true);
            if (menu.contains(customAlertPreviousFocus)) customAlertPreviousFocus = returnFocus;
            if (menu.contains(loadingDialogPreviousFocus)) loadingDialogPreviousFocus = returnFocus;
            if (!customAlertDialog.hidden) customAlertCloseButton.focus({ preventScroll: true });
            else loadingDialog.querySelector('.loading-dialog-panel')?.focus({ preventScroll: true });
        }
    });
    for (const overlay of [customAlertDialog, loadingDialog]) overlayObserver.observe(overlay, { attributes: true, attributeFilter: ['hidden'] });

    // Only the grip owns a drag. The link area always keeps native vertical
    // scrolling; touch-action on an ancestor must not suppress that scrolling.
    panel.addEventListener('pointerdown', event => {
        if (menu.dataset.layout !== 'sheet' || event.pointerType === 'mouse' || !isOpen()
            || !event.target.closest('.site-menu-grip') || !event.isPrimary) return;
        drag = { id: event.pointerId, y: event.clientY, t: event.timeStamp, dy: 0 };
        panel.setPointerCapture(event.pointerId);
        panel.classList.add('is-dragging');
    });
    panel.addEventListener('pointermove', event => {
        if (!drag || event.pointerId !== drag.id) return;
        drag.dy = Math.max(0, event.clientY - drag.y);
        event.preventDefault();
        panel.style.translate = '0 ' + drag.dy + 'px';
        menu.style.setProperty('--site-menu-drag', String(Math.min(1, drag.dy / panel.offsetHeight)));
    });
    panel.addEventListener('pointerup', event => {
        if (!drag || event.pointerId !== drag.id) return;
        const { dy, t } = drag;
        const dismiss = dy > panel.offsetHeight * 0.3 || dy > 24 && dy / Math.max(1, event.timeStamp - t) > 0.6;
        resetDrag();
        if (dismiss) close();
    });
    panel.addEventListener('pointercancel', resetDrag);
    panel.addEventListener('lostpointercapture', resetDrag);
})();

// Name only the receiving half of a home-to-board handoff. Other native
// transitions on the full leaderboard must not capture its table.
window.addEventListener('pagereveal', event => {
    const from = window.navigation?.activation?.from?.url;
    if (!event.viewTransition || !from || window.navigation.activation.navigationType === 'traverse'
        || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    const source = new URL(from);
    if (source.origin !== location.origin || source.pathname !== '/' || source.search || source.hash
        || location.search || location.hash || !/^\/leaderboard\/?$/i.test(location.pathname)) return;
    const board = document.querySelector('main[data-leaderboard-page="full"] #athleteLeaderboard');
    if (!board) return;
    board.style.viewTransitionName = 'lwc-board';
    const clear = () => { board.style.viewTransitionName = ''; };
    event.viewTransition.finished.then(clear, clear);
});
