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

// Profile close is available before the directory or stories module arrives.
// Claim only this trip from a story, including a guest inside another profile.
if (location.pathname.startsWith('/athlete/')) {
    const key = 'lwc.athlete-media.profile-return';
    try {
        const raw = sessionStorage.getItem(key);
        if (raw) {
            sessionStorage.removeItem(key);
            const visit = JSON.parse(raw);
            const activation = window.navigation?.activation;
            // Referrers omit fragments. Prefer the exact history entry when available.
            const from = activation ? activation.navigationType === 'push' && activation.from?.key : document.referrer;
            if (from && from === visit?.from && location.href === visit.to && history.length > 1 && !history.state?.modal)
                history.replaceState({ ...history.state, athleteDialogDepth: 1 }, '');
        }
    } catch { /* A direct profile still closes onto its row. */ }
}

// A WebKit tap can leave focus on the dialog. Save the pressed season
// link for the feed or profile without moving focus or opening its tooltip.
let pressedSeasonLink;
window.addEventListener('click', event => {
    pressedSeasonLink = !event.defaultPrevented && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey
        ? event.target.closest?.('a[href^="/history#season-"]:not([target="_blank"])') : null;
});

// Save the outgoing entry before WebKit exposes the next one at pagehide.
// replaceState during a view transition emits a second navigation while
// Back or Forward is still in flight. Entry state leaves the route alone.
window.lwcReadingState = {
    // Read once, before later edits to the URL reset navigation state.
    restored: performance.getEntriesByType('navigation')[0]?.type === 'back_forward'
        ? window.navigation?.currentEntry?.getState() ?? history.state : null,
    capture(key, read) {
        window.addEventListener('onpageswap' in window ? 'pageswap' : 'pagehide', () => {
            const value = read(pressedSeasonLink ?? document.activeElement);
            // A second trip from the same entry can leave an older link behind.
            if (!value && !window.lwcReadingState.restored?.[key]) return;
            const entry = window.navigation?.currentEntry;
            if (entry) window.navigation.updateCurrentEntry({ state: { ...entry.getState(), [key]: value } });
            else history.replaceState({ ...history.state, [key]: value }, '');
        });
    }
};

// Linked ranks and Highlights may be ready long after the page becomes
// interactive. A native fragment scroll is fine, but never pull the reader
// back to the original destination after they take control.
const seasonReturn = window.lwcReadingState.restored?.lwcSeasonLink;
if (seasonReturn || /^#(?:(?:season-\d{4}-)?rank-[1-9]\d*$|flag-team-)/.test(location.hash)
    || [...new URLSearchParams(location.search).keys()].some(key => /^(event|badges)$/i.test(key))) {
    const initialJump = new AbortController();
    window.lwcInitialJump = initialJump.signal;
    for (const type of ['wheel', 'touchstart', 'pointerdown', 'keydown', 'beforeinput', 'input', 'popstate', 'pagehide']) {
        window.addEventListener(type, () => initialJump.abort(),
            { capture: true, passive: true, signal: initialJump.signal });
    }
}

// The feed restores its own links. A profile's season medal and linked
// year have the same destination, so remember which one was pressed.
const seasonSources = ['#athleteHighlights', '#modalBadgeStrip', '.badge-section', '.pro-discount-badge-slot'];
window.lwcReadingState.capture('lwcSeasonLink', link => {
    if (!link?.matches('a[href^="/history#season-"]')) return;
    const source = seasonSources.find(selector => link.closest(selector));
    if (!source) return;
    const href = link.getAttribute('href');
    return source === '#athleteHighlights'
        ? { source, href, slug: history.state?.athlete, top: link.getBoundingClientRect().top }
        : { source, href };
});

// The lazy profile story handles its return when the requested event loads.
if (seasonReturn && seasonSources.includes(seasonReturn.source) && seasonReturn.source !== '#athleteHighlights') {
    const { source, href } = seasonReturn;
    const signal = window.lwcInitialJump;
    const restore = () => requestAnimationFrame(() => {
        if (signal.aborted || document.activeElement?.matches('input, textarea, select, [contenteditable]')) return;
        const link = document.querySelector(`${source} a[href="${CSS.escape(href)}"]`);
        if (!link?.getClientRects().length || link.closest('[inert], [hidden], [aria-hidden="true"]')) return;
        link.focus({ preventScroll: true });
        link.scrollIntoView({ block: 'center', inline: 'nearest', behavior: 'instant' });
    });
    if (source === '.pro-discount-badge-slot') {
        const root = document.documentElement;
        const ready = new MutationObserver(() => {
            if (root.dataset.initialView === 'pending') return;
            ready.disconnect();
            restore();
        });
        ready.observe(root, { attributes: true, attributeFilter: ['data-initial-view'] });
        signal.addEventListener('abort', () => ready.disconnect(), { once: true });
    } else {
        document.addEventListener(source === '#modalBadgeStrip' ? 'athlete-dialog-ready' : 'lwc:standings-ready',
            restore, { capture: true, once: true, signal });
    }
}

const mainSiteHeader = document.querySelector('header[role="banner"]');
const stickySiteHeader = document.getElementById('site-sticky-header');
const scrolledJoinButton = stickySiteHeader?.querySelector('.scrolled-button');
const joinGameBtn = mainSiteHeader?.querySelector('.join-game');
const nativeHeaderHandoffSupported = CSS.supports('animation-timeline', 'scroll(root block)')
    && CSS.supports('animation-range', '0px 1px');
const headerMotion = matchMedia('(prefers-reduced-motion: reduce)');
let stickyVisibilityThreshold = Infinity;
let fittedStickyHeight = 0;
// A popup inside a modal belongs to its own viewport, above the page header.
window.lwcPageHeaderInset = owner => {
    if (owner.closest('dialog[open], [aria-modal="true"], #detailsModal')) return 0;
    const header = stickySiteHeader?.classList.contains('visible') && !stickySiteHeader.inert ? fittedStickyHeight : 0;
    const progress = document.getElementById('site-sticky-progress');
    return progress?.classList.contains('visible') ? Math.max(header, progress.getBoundingClientRect().bottom) : header;
};
// The action dock already includes the device inset. A modal sits above the page dock.
window.lwcPopupBottom = owner => {
    const root = document.documentElement;
    const safe = parseFloat(getComputedStyle(root).getPropertyValue('--lwc-safe-bottom')) || 0;
    const dock = owner.closest('dialog[open], [aria-modal="true"], #detailsModal') ? 0
        : parseFloat(root.style.getPropertyValue('--flow-action-dock-height')) || 0;
    const view = window.visualViewport;
    return Math.min(window.innerHeight - Math.max(safe, dock), view ? view.offsetTop + view.height : window.innerHeight);
};
// A fitting popover may not count as a scroller for overscroll-behavior.
// At either edge keep the wheel off the underlying page. Inside the
// panel the browser still owns scrolling, momentum and pinch zoom.
window.lwcKeepPanelWheel = event => {
    if (!event.deltaY || event.ctrlKey || event.metaKey || !event.cancelable) return;
    const panel = event.currentTarget;
    const limit = panel.scrollHeight - panel.clientHeight;
    if (event.deltaY < 0 ? panel.scrollTop <= 0 : panel.scrollTop >= limit - .5) event.preventDefault();
};
// IntersectionObserver reports crossings of element area ratios. For tall
// content, also register the exact ratio that fills the required viewport
// height. A fixed list of percentages can miss that crossing on scroll.
window.lwcObserveVisiblePortion = (targets, { ratio, viewportRatio, header }, onVisible) => {
    const heights = new Map();
    let observer;
    const observe = () => {
        const required = innerHeight * viewportRatio;
        const thresholds = new Set([ratio]);
        for (const target of targets) {
            const height = heights.get(target);
            if (height * ratio > required) thresholds.add(required / height);
        }
        observer?.disconnect();
        observer = new IntersectionObserver((entries, source) => {
            for (const entry of entries) {
                if (source !== observer) return;
                if (entry.isIntersecting && (entry.intersectionRatio >= ratio ||
                    entry.intersectionRect.height >= innerHeight * viewportRatio)) onVisible(entry.target);
            }
        }, { threshold: [...thresholds], rootMargin: `-${heights.get(header) || 0}px 0px 0px` });
        for (const target of targets) observer.observe(target);
    };
    const sizes = new ResizeObserver(entries => {
        for (const entry of entries) heights.set(entry.target, entry.borderBoxSize[0].blockSize);
        observe();
    });
    if (header) sizes.observe(header, { box: 'border-box' });
    for (const target of targets) sizes.observe(target, { box: 'border-box' });
    window.addEventListener('resize', observe);
    return {
        disconnect() {
            window.removeEventListener('resize', observe);
            sizes.disconnect();
            observer?.disconnect();
            observer = null;
        }
    };
};

// Viewport units can shrink a list before its resize handler runs. Retain
// the last revealed option while the reader hasn't scrolled away from it.
const revealedOptions = new WeakMap();
window.lwcVisibleOption = (list, option = list.querySelector('[role="option"][aria-selected="true"]')) => {
    if (!option) return null;
    const last = revealedOptions.get(list);
    if (last?.option === option && last.top === list.scrollTop) return option;
    const box = option.getBoundingClientRect();
    const top = list.getBoundingClientRect().top + list.clientTop;
    return box.top >= top - 1 && box.bottom <= top + list.clientHeight + 1 ? option : null;
};
// Comboboxes keep DOM focus in the input. Scroll only the panel, even
// when its keyboard selection is an active descendant.
window.lwcKeepPanelFocusVisible = (panel, active = document.activeElement) => {
    if (!active || !panel.contains(active) || active === panel) return;
    if (panel.scrollHeight > panel.clientHeight) revealPanelItem(panel, active);
    if (active.getAttribute('role') === 'option') {
        revealedOptions.set(panel, { option: active, top: panel.scrollTop });
    }
};
function revealPanelItem(panel, active) {
    const bounds = panel.getBoundingClientRect();
    const item = active.getBoundingClientRect();
    const top = bounds.top + panel.clientTop + 6;
    const bottom = top + panel.clientHeight - 12;
    // At high zoom a tile can be taller than the entire panel. Repeated
    // layout passes must not alternate between its two edges.
    // Start an oversized suggestion at its name, not halfway through its details.
    const showStart = item.height > panel.clientHeight && active.getAttribute('role') === 'option';
    const delta = showStart ? item.top - top
        : item.height > bottom - top ? (item.top + item.bottom - top - bottom) / 2
        : item.top < top ? item.top - top : Math.max(0, item.bottom - bottom);
    if (Math.abs(delta) > 1) panel.scrollBy({ top: delta, behavior: 'instant' });
}
// Fixed sheets use layout coordinates. The keyboard can shorten or pan only the visual viewport.
window.lwcFitSheetViewport = sheet => {
    const view = window.visualViewport;
    const bottom = view ? Math.max(0, window.innerHeight - (view.offsetTop + view.height)) : 0;
    sheet.style.setProperty('--lwc-sheet-bottom', bottom > 0.5 ? `${bottom}px` : '');
    sheet.style.setProperty('--lwc-sheet-height', view && view.height < window.innerHeight - 0.5 ? `${view.height}px` : '');
};
// Keep the opener exposed when a short viewport still has room alongside it.
window.lwcPopupLeftBeside = (anchor, width, gap, margin) => {
    if (anchor.right + gap + width <= document.documentElement.clientWidth - margin) return anchor.right + gap;
    if (anchor.left - gap - width >= margin) return anchor.left - gap - width;
    return null;
};
let fittedRootFontSize = '';
let headerFontFrame = 0;
let condenseFit = null;
let condenseProgress = 0;
let condenseTarget = 0;
let condenseFrame = 0;
let lastCondenseTime = 0;
let headerPress = null;

// A click needs the same control on press and release. Hold either header
// even if scrolling starts after the press. Dragging off still cancels.
function holdHeader(event) {
    if (!condenseFit || !event.isPrimary || event.button > 1 || !event.target.closest('a[href], button')) return;
    cancelAnimationFrame(condenseFrame);
    condenseFrame = 0;
    headerPress = event.pointerId;
}
function resumeHeader(event) {
    if (headerPress === null || (event.pointerId != null && event.pointerId !== headerPress)) return;
    headerPress = null;
    requestAnimationFrame(() => followHeaderScroll(window.scrollY));
}
mainSiteHeader?.addEventListener('pointerdown', holdHeader);
stickySiteHeader?.addEventListener('pointerdown', holdHeader);
window.addEventListener('pointerup', resumeHeader, true);
window.addEventListener('pointercancel', resumeHeader, true);
window.addEventListener('blur', resumeHeader);
window.addEventListener('pagehide', resumeHeader);

function arrivedFromHistory() {
    return window.navigation?.activation?.navigationType === 'traverse'
        || performance.getEntriesByType('navigation')[0]?.type === 'back_forward';
}
let restoringHeaderScroll = arrivedFromHistory();

// Only a layout change refits the controls. Ordinary scrolling beyond the
// handoff leaves the header at rest.
window.addEventListener('scroll', () => {
    if (restoringHeaderScroll) restoreHeaderScroll();
    else followHeaderScroll(window.scrollY);
    // Text enlargement can precede both the header and the board's resize
    // notifications. Only a changed font needs another geometry measurement.
    if (!headerFontFrame) headerFontFrame = requestAnimationFrame(() => {
        headerFontFrame = 0;
        if (getComputedStyle(document.documentElement).fontSize !== fittedRootFontSize) handleScroll(window.scrollY);
    });
}, { passive: true });
let headerFitFrame = 0;
function queueHeaderFit() {
    if (headerFitFrame) return;
    headerFitFrame = requestAnimationFrame(() => {
        headerFitFrame = 0;
        handleScroll(window.scrollY);
    });
}
// Profile and check-in dialogs temporarily isolate both headers. Reconcile the
// active controls when their owner releases the banner, including after a resize.
if (mainSiteHeader) new MutationObserver(() => {
    if (!mainSiteHeader.inert) restoreHeaderScroll();
}).observe(mainSiteHeader, { attributes: true, attributeFilter: ['inert'] });
const headerResizeObserver = new ResizeObserver(queueHeaderFit);
for (const element of [mainSiteHeader, stickySiteHeader, mainSiteHeader?.querySelector('.header-link'),
    stickySiteHeader?.querySelector('.site-sticky-header-link'), joinGameBtn, scrolledJoinButton]) {
    if (element) headerResizeObserver.observe(element);
}
window.addEventListener('resize', queueHeaderFit);
// A resize doesn't repeat the browser's focus scroll. Let responsive rows
// and pinned headings settle, then use their native scroll margins.
window.addEventListener('resize', () => {
    const active = document.activeElement;
    if (!active?.closest('table, [role="table"], .am-card, .am-lead, .lmx-discussion-video') ||
        active.closest('dialog, [role="dialog"]') || !active.matches(':focus-visible')) return;
    requestAnimationFrame(() => requestAnimationFrame(() => {
        // Closing a phone keyboard can interrupt the scroll to a result.
        // Finish revealing its score and rank along with the focused name.
        if (document.activeElement === active && !window.LwcPointer?.refitResult?.(active)) {
            active.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
        }
    }));
});

// A turned phone, a snapped window or a split screen gives the page a new
// width. Keep the same words on the line under the header from the first new
// frame, on the page or in what is open over it. A phone anchors its own turn
// once the pinned header lets its probe through; elsewhere the fluid type and
// spacing change with the width, and the browser drops its own scroll
// anchoring for any layout whose spacing changed.
(() => {
    const place = { width: window.innerWidth, scroller: null, target: null, words: null, share: .5, line: 0, top: 0, height: 0, settled: null };
    let hold = null;
    let placeFrame = 0;
    let settleTimer = 0;
    let touching = false;
    let gestureAt = -Infinity;
    const moving = () => touching || performance.now() - gestureAt < 250;
    const locked = () => /\b(no-scroll|site-menu-open|athlete-scroll-locked)\b/.test(document.body.className);
    const pinned = (element, scroller) => {
        for (let node = element; node && node !== document.body && node !== scroller; node = node.parentElement) {
            const position = getComputedStyle(node).position;
            if (position === 'sticky' || position === 'fixed') return node;
        }
        return null;
    };
    // Keyboard focus that scrolls with its page or layer is revealed by the page.
    const travels = element => {
        for (let node = element; node && node !== document.body; node = node.parentElement) {
            const style = getComputedStyle(node);
            if (style.position === 'sticky' || style.position === 'fixed') return false;
            if (node !== element && /(auto|scroll|overlay)/.test(style.overflowY) && node.scrollHeight > node.clientHeight + 1) return true;
        }
        return true;
    };
    // A field in use and keyboard focus are kept in view by their own page, a
    // linked destination is still landing, and a page that turns the browser's
    // anchoring off keeps its own place: none becomes a scroll of the keeper's.
    const deferred = () => {
        const active = document.activeElement;
        return !!window.lwcInitialJump && !window.lwcInitialJump.aborted
            || !!active && (active.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(active.tagName)
                || active !== document.body && active.matches(':focus-visible') && travels(active))
            || !place.scroller && getComputedStyle(document.documentElement).overflowAnchor === 'none';
    };
    // A profile, a proof or a drawer open over the page scrolls on its own.
    function openScroller() {
        for (let node = document.elementFromPoint(window.innerWidth / 2, window.innerHeight / 2);
            node && node !== document.body && node !== document.documentElement; node = node.parentElement) {
            if (!/(auto|scroll|overlay)/.test(getComputedStyle(node).overflowY) || node.scrollHeight <= node.clientHeight + 1) continue;
            // A sticky sidebar that scrolls is part of the page, not over it.
            let layer = node.closest('dialog[open], [aria-modal="true"]');
            for (let up = node; !layer && up && up !== document.body; up = up.parentElement) {
                if (getComputedStyle(up).position === 'fixed') layer = up;
            }
            return layer ? node : null;
        }
        return null;
    }
    const scrolled = scroller => scroller ? scroller.scrollTop : window.scrollY;

    // The reading line sits under the header and any bar pinned below it,
    // including one that leaves a narrow gap under the header.
    function readingLine(x, scroller) {
        let y = (parseFloat(getComputedStyle(scroller ?? document.documentElement).scrollPaddingTop) || 0) + 2;
        if (scroller) y += Math.max(scroller.getBoundingClientRect().top + scroller.clientTop, 0);
        const cover = hit => hit && scroller && !scroller.contains(hit) ? hit : pinned(hit, scroller);
        for (let step = 0; step < 6 && y < window.innerHeight; step++) {
            const pin = cover(document.elementFromPoint(x, y)) ?? cover(document.elementFromPoint(x, y + 12));
            if (!pin) break;
            y = Math.max(y + 2, pin.getBoundingClientRect().bottom + 2);
        }
        return y;
    }

    // One character on the reading line holds the place to the letter.
    function wordsAt(x, y, target) {
        let node = null, index = 0;
        if (document.caretPositionFromPoint) {
            const caret = document.caretPositionFromPoint(x, y);
            node = caret?.offsetNode ?? null;
            index = caret?.offset ?? 0;
        } else if (document.caretRangeFromPoint) {
            const caret = document.caretRangeFromPoint(x, y);
            node = caret?.startContainer ?? null;
            index = caret?.startOffset ?? 0;
        }
        if (node?.nodeType !== Node.TEXT_NODE || !node.length || !target.contains(node)) return null;
        const words = document.createRange();
        index = Math.min(index, node.length - 1);
        words.setStart(node, index);
        words.setEnd(node, index + 1);
        const box = words.getBoundingClientRect();
        return box.height && box.top <= y + 1 && box.bottom >= y - 1 ? words : null;
    }

    const placeTop = () => {
        const words = place.words?.getBoundingClientRect();
        return words?.height ? words.top : place.target.getBoundingClientRect().top;
    };
    // Where the place sits in the document rather than on the screen.
    const placeDepth = () => placeTop() + scrolled(place.scroller);

    function notePlace() {
        placeFrame = 0;
        // A new width is held rather than noted, and a moving page settles first.
        if (hold || window.innerWidth !== place.width) return;
        if (moving()) {
            clearTimeout(settleTimer);
            settleTimer = setTimeout(queuePlace, 160);
            return;
        }
        const scroller = openScroller();
        // Until the reader moves it, a turn back returns to where they began.
        // The browser's own anchoring of late content leaves it where it was.
        if (place.settled !== null && place.scroller === scroller && place.target?.isConnected
            && Math.abs(placeTop() - place.settled) < 1) return;
        place.target = place.words = place.settled = null;
        place.scroller = scroller;
        // The top of a page stays the top.
        if (scrolled(scroller) <= 0 || !scroller && locked()) return;
        const bottom = scroller ? Math.min(scroller.getBoundingClientRect().bottom, window.innerHeight) : window.innerHeight;
        const tall = scroller ? scroller.clientHeight : window.innerHeight;
        // Between two paragraphs, the next line down is the place.
        for (let drop = 0; drop <= 96; drop += 16) {
            for (const share of [0.5, 0.3, 0.7]) {
                const x = window.innerWidth * share;
                const line = readingLine(x, scroller);
                const y = line + drop;
                if (y >= bottom) return;
                let target = document.elementFromPoint(x, y);
                // A stretched link covers its row: hold the box that holds the line.
                while (target && target !== document.body && target !== scroller) {
                    const box = target.getBoundingClientRect();
                    if (box.top <= y && box.bottom >= y) break;
                    target = target.parentElement;
                }
                if (!target || target === document.body || target === scroller
                    || scroller && !scroller.contains(target) || pinned(target, scroller)) continue;
                const box = target.getBoundingClientRect();
                // Hold what the reader can see, not a sliver left under a pinned heading.
                if (box.height > tall || box.bottom < y + 8) continue;
                const words = wordsAt(x, y, target);
                Object.assign(place, { target, words, share, line, top: words ? words.getBoundingClientRect().top : box.top, height: words ? 0 : box.height });
                return;
            }
        }
    }
    function queuePlace() {
        if (!placeFrame) placeFrame = requestAnimationFrame(notePlace);
    }

    // Set the place back on the reading line: in the first frame at the new
    // width, after that frame's layout, and in each frame while the page
    // settles, through the browser's own corrections. A gesture or a lock ends it.
    function applyHold() {
        if (!hold) return;
        const { scroller, target, words } = place;
        if (!target?.isConnected || (scroller ? !scroller.contains(target) : locked()) || pinned(target, scroller)) {
            endHold();
            return;
        }
        // Someone else scrolled while the page stood still: a script, a reveal
        // or a restored position now owns the place.
        if (hold.y !== null && Math.abs(scrolled(scroller) - hold.y) >= 1 && Math.abs(placeDepth() - hold.depth) < 1) {
            endHold();
            return;
        }
        const box = target.getBoundingClientRect();
        const line = readingLine(window.innerWidth * place.share, scroller);
        const wordsBox = words?.getBoundingClientRect();
        const now = wordsBox?.height ? wordsBox.top : box.top;
        // A block across the line keeps the same share of itself above it.
        const above = place.line - place.top;
        const want = place.height && above > 0 ? line - above / place.height * box.height : line - above;
        const miss = now - want;
        if (Math.abs(miss) >= 1) {
            // A correction that changed nothing cannot be made: stop trying.
            if (Math.abs(miss - hold.miss) < 1) {
                endHold();
                return;
            }
            (scroller ?? window).scrollBy({ top: miss, behavior: 'instant' });
            hold.miss = miss;
            hold.calm = 0;
        } else {
            hold.miss = NaN;
            hold.calm++;
        }
        hold.y = scrolled(scroller);
        hold.depth = placeDepth();
        // Let go once the layout has been quiet for a few frames.
        if (hold.calm >= 8 || performance.now() >= hold.until) {
            endHold();
            return;
        }
        // Queue again from here, so the next frame's check follows the refits
        // the page queued in this one.
        cancelAnimationFrame(hold.frame);
        hold.frame = requestAnimationFrame(() => {
            if (!hold) return;
            hold.frame = 0;
            applyHold();
        });
    }
    function endHold() {
        if (hold?.frame) cancelAnimationFrame(hold.frame);
        hold?.watch.disconnect();
        hold = null;
        place.width = window.innerWidth;
        place.settled = place.target?.isConnected ? placeTop() : null;
        queuePlace();
    }

    // Leave a finger, a fling, a wheel or the keyboard to finish first.
    const gesture = () => {
        gestureAt = performance.now();
        if (hold) endHold();
    };
    window.addEventListener('touchstart', () => { touching = true; gesture(); }, { passive: true, capture: true });
    const lift = () => { touching = false; gesture(); };
    window.addEventListener('touchend', lift, { passive: true, capture: true });
    window.addEventListener('touchcancel', lift, { passive: true, capture: true });
    window.addEventListener('wheel', gesture, { passive: true, capture: true });
    window.addEventListener('keydown', event => {
        if (/^(Page(Up|Down)|Home|End|Arrow(Up|Down)| )$/.test(event.key)) gesture();
    }, true);
    // The page and what is open over it scroll; a sideways strip does not count.
    const tops = new WeakMap();
    document.addEventListener('scroll', event => {
        const scroller = event.target === document ? null : event.target;
        if (scroller) {
            if (tops.get(scroller) === scroller.scrollTop) return;
            tops.set(scroller, scroller.scrollTop);
        }
        if (performance.now() - gestureAt < 1000) gesture();
        clearTimeout(settleTimer);
        settleTimer = setTimeout(queuePlace, 160);
    }, { passive: true, capture: true });
    document.addEventListener('scrollend', queuePlace, { capture: true });
    // The address bar and the keyboard change only the height: nothing moves.
    window.addEventListener('resize', () => {
        const width = window.innerWidth;
        if (width === (hold ? hold.width : place.width)) return;
        // Decide before this frame's own scroll events arrive.
        if (!hold && (moving() || !place.target?.isConnected || deferred()
            || (place.scroller ? !place.scroller.contains(place.target) : locked()))) {
            place.width = width;
            queuePlace();
            return;
        }
        if (!hold) {
            // Observers run in the order they were made. A new one reports
            // after the board's and the header's own refits in this frame.
            hold = { width, until: 0, frame: 0, calm: 0, miss: NaN, y: null, depth: 0, watch: new ResizeObserver(applyHold) };
            hold.watch.observe(document.documentElement);
            if (place.scroller) for (const part of [place.scroller, ...[...place.scroller.children].slice(0, 40)]) hold.watch.observe(part);
        }
        Object.assign(hold, { width, until: performance.now() + 2000, calm: 0, miss: NaN });
        if (!hold.frame) hold.frame = requestAnimationFrame(() => {
            if (!hold) return;
            hold.frame = 0;
            applyHold();
        });
    });
    // Late content, a restored visit, an opened dialog or a new field settles a new place.
    new ResizeObserver(() => { if (!hold) queuePlace(); }).observe(document.documentElement);
    document.addEventListener('focusin', queuePlace);
    document.addEventListener('focusout', queuePlace);
    // Back, Forward and a new fragment bring their own place.
    const arrive = () => {
        if (hold) endHold();
        place.width = window.innerWidth;
        place.target = place.words = place.settled = null;
        queuePlace();
    };
    window.addEventListener('pageshow', arrive);
    window.addEventListener('popstate', arrive);
    window.addEventListener('hashchange', arrive);
    queuePlace();
})();
window.addEventListener('pageshow', event => {
    // Forward can revive a profile frozen while Close was traversing back to a story.
    if (event.persisted && history.state?.athleteDialogDepth) {
        const profile = document.getElementById('detailsModal');
        if (profile) profile._historyClosePending = false;
    }
    if (event.persisted || restoringHeaderScroll || arrivedFromHistory()) {
        restoringHeaderScroll = true;
        if (window.scrollY) restoreHeaderScroll();
        else requestAnimationFrame(() => {
            // WebKit can apply the saved position after pageshow, before paint.
            if (restoringHeaderScroll) restoreHeaderScroll();
        });
    }
    queueHeaderFit();
});
headerMotion.addEventListener('change', queueHeaderFit);
document.fonts?.ready.then(queueHeaderFit);
handleScroll(window.scrollY);

function setHeaderProperty(style, name, value) {
    if (style.getPropertyValue(name) === value) return false;
    style.setProperty(name, value);
    return true;
}

// History and closing a dialog restore the reader's position without a
// gesture. Match the restored position before painting the controls.
function restoreHeaderScroll() {
    restoringHeaderScroll = false;
    cancelAnimationFrame(condenseFrame);
    condenseFrame = 0;
    followHeaderScroll(window.scrollY, true);
}

function handleScroll(scrollPos) {
    if (!mainSiteHeader || !stickySiteHeader) return;
    const root = document.documentElement;
    const hasPlay = joinGameBtn && getComputedStyle(joinGameBtn).display !== 'none';
    const compactLandscape = matchMedia('(max-width: 932px) and (max-height: 480px) and (orientation: landscape)').matches;
    if (scrolledJoinButton) scrolledJoinButton.style.display = hasPlay || compactLandscape ? 'inline-flex' : 'none';

    // Read the two normal flex layouts together. All animation frames use
    // transforms, so neither the fits nor their ResizeObservers depend on scroll.
    if (root.hasAttribute('data-header-condense')) root.removeAttribute('data-header-condense');
    const banner = mainSiteHeader.getBoundingClientRect();
    const bar = stickySiteHeader.getBoundingClientRect();
    const play = hasPlay ? joinGameBtn.getBoundingClientRect() : null;
    fittedRootFontSize = getComputedStyle(root).fontSize;
    const range = banner.height - bar.height;
    condenseFit = nativeHeaderHandoffSupported && !headerMotion.matches && range >= 8
        ? measureHeaderMotion(banner, bar, play) : null;
    fittedStickyHeight = bar.height;
    const limit = range > 0 ? range : banner.height;
    const fallback = play ? Math.min(limit, Math.max(0, play.top + window.scrollY - 4)) : limit;
    stickyVisibilityThreshold = condenseFit?.travel ?? fallback;
    setHeaderProperty(root.style, '--site-sticky-height', bar.height + 'px');
    const nativeHandoff = stickyVisibilityThreshold > 0 && nativeHeaderHandoffSupported;
    if (nativeHandoff) setHeaderProperty(stickySiteHeader.style, '--site-sticky-threshold', stickyVisibilityThreshold + 'px');
    stickySiteHeader.toggleAttribute('data-scroll-handoff', nativeHandoff && !condenseFit);
    if (condenseFit) {
        setHeaderProperty(root.style, '--condense-range', condenseFit.travel + 'px');
        root.setAttribute('data-header-condense', condenseFit.lift ? 'stacked' : '');
    }
    followHeaderScroll(scrollPos, true);
}

// A wheel notch or a fling can cross the entire fitted range in one paint.
// Pin the actual controls and limit how far they can travel in a single frame.
// Small steps meet the finger directly. Reversals continue from the last paint.
function followHeaderScroll(scrollPos, fitted = false) {
    if (!Number.isFinite(stickyVisibilityThreshold)) return;
    if (headerPress !== null && condenseFit) return;
    condenseTarget = condenseFit ? Math.min(1, Math.max(0, scrollPos / condenseFit.travel)) : 0;
    // A viewport resize (including mobile browser chrome) can refit mid-flight.
    // Keep the painted position while motion is still available.
    if (fitted && (!condenseFit || !condenseFrame)) {
        cancelAnimationFrame(condenseFrame);
        condenseFrame = 0;
        paintHeaderProgress(condenseTarget);
    } else if (!condenseFrame && condenseTarget !== condenseProgress) {
        const now = performance.now();
        lastCondenseTime = Math.max(lastCondenseTime, now - 16);
        advanceHeader(now);
        return;
    }
    syncStickyHeaderVisibility(scrollPos, fitted);
}

function paintHeaderProgress(progress) {
    condenseProgress = progress;
    setHeaderProperty(mainSiteHeader.style, '--condense-progress', String(progress));
}

function advanceHeader(time) {
    const distance = condenseTarget - condenseProgress;
    const travelTime = condenseFit.lift ? 220 : 140;
    const step = Math.min(24, Math.max(0, time - lastCondenseTime)) / travelTime;
    lastCondenseTime = time;
    paintHeaderProgress(Math.abs(distance) <= step ? condenseTarget : condenseProgress + Math.sign(distance) * step);
    condenseFrame = condenseProgress === condenseTarget ? 0 : requestAnimationFrame(advanceHeader);
    syncStickyHeaderVisibility(window.scrollY);
}

function measureHeaderMotion(banner, bar, play) {
    const brand = mainSiteHeader.querySelector('.header-link');
    const compactBrand = stickySiteHeader.querySelector('.site-sticky-header-link');
    const logo = brand?.querySelector('img');
    const compactLogo = compactBrand?.querySelector('img');
    const word = brand?.querySelector('.bannertext');
    const compactWord = compactBrand?.querySelector('.site-sticky-header-title');
    if (!logo || !compactLogo || !word || !compactWord) return null;
    const fromBrand = brand.getBoundingClientRect();
    const toBrand = compactBrand.getBoundingClientRect();
    if (!fromBrand.width || !toBrand.width) return null;
    const targetPlay = play && scrolledJoinButton?.getBoundingClientRect();
    if (play && (!targetPlay?.width || !play.width)) return null;
    const stacked = play && play.top >= fromBrand.bottom - 1;
    if (stacked && !document.body.classList.contains('home-page')) return null;
    // A stacked invitation scrolls at its full width until its row reaches
    // the compact bar. Only then does the button give the wordmark its space.
    const centerY = rect => rect.top + rect.height / 2;
    const lift = stacked ? (centerY(play) - banner.top) - (centerY(targetPlay) - bar.top) : 0;
    if (stacked && (lift < 1 || lift > banner.height - bar.height)) return null;
    const pinned = { left: bar.left, top: bar.top - lift };
    const textBounds = element => {
        const range = document.createRange();
        range.selectNodeContents(element);
        const lines = range.getClientRects();
        return lines.length === 1 ? lines[0] : null;
    };
    const fromText = textBounds(word);
    const toText = textBounds(compactWord);
    // Preserve the natural line breaks whenever either wordmark wraps.
    const fromLogo = logo.getBoundingClientRect();
    const toLogo = compactLogo.getBoundingClientRect();
    if (!fromText?.width || !toText?.width || !fromLogo.width || !toLogo.width) return null;

    // A child of a moving link travels in that link's coordinates. Match its
    // visible ink while moving the enclosing hit target and focus ring with it.
    const moves = [];
    function fit(element, from, to, parent = banner, targetParent = pinned, sx = 1, sy = 1, ink = from, prefix = '--condense-') {
        const scaleX = to.width / ink.width / sx;
        const scaleY = to.height / ink.height / sy;
        const x = (to.left - targetParent.left) / sx - (from.left - parent.left) - (ink.left - from.left) * scaleX;
        const y = (centerY(to) - targetParent.top) / sy - (centerY(from) - parent.top) - (centerY(ink) - centerY(from)) * scaleY;
        moves.push({ element, prefix, x, y, scaleX, scaleY });
    }
    // The compact brand can flex across the remaining bar. Stretching the
    // logo through that empty space would distort it between the two layouts.
    const brandScale = toBrand.height / fromBrand.height;
    const compactLockup = new DOMRect(toBrand.left, toBrand.top, fromBrand.width * brandScale, toBrand.height);
    fit(brand, fromBrand, compactLockup);
    fit(logo, fromLogo, toLogo, fromBrand, compactLockup, brandScale, brandScale);
    fit(word, word.getBoundingClientRect(), toText, fromBrand, compactLockup, brandScale, brandScale, fromText);
    const divider = new DOMRect(fromLogo.right + parseFloat(getComputedStyle(brand).columnGap), fromBrand.top, 1, fromBrand.height);
    const compactTitle = compactWord.getBoundingClientRect();
    fit(brand, divider, new DOMRect(compactTitle.left, compactTitle.top, 1, compactTitle.height),
        fromBrand, compactLockup, brandScale, brandScale, divider, '--divider-');

    const menu = mainSiteHeader.querySelector('.site-menu-toggle');
    const compactMenu = stickySiteHeader.querySelector('.site-menu-toggle');
    if (menu && !menu.hidden && compactMenu) fit(menu, menu.getBoundingClientRect(), compactMenu.getBoundingClientRect());
    if (play) {
        fit(joinGameBtn, play, targetPlay);
        const label = joinGameBtn.querySelector('strong');
        fit(label, label.getBoundingClientRect(), scrolledJoinButton.querySelector('strong').getBoundingClientRect(),
            play, targetPlay, targetPlay.width / play.width, targetPlay.height / play.height);
    }
    for (const { element, prefix, x, y, scaleX, scaleY } of moves) {
        setHeaderProperty(element.style, prefix + 'x', x.toFixed(3) + 'px');
        setHeaderProperty(element.style, prefix + 'y', y.toFixed(3) + 'px');
        // Rounding a shrink ratio such as 44 / 46 can put PLAY below 44px
        // in the last frames before the compact bar takes over.
        setHeaderProperty(element.style, prefix + 'sx', String(scaleX));
        setHeaderProperty(element.style, prefix + 'sy', String(scaleY));
    }
    if (lift) {
        setHeaderProperty(mainSiteHeader.style, '--condense-lift', -lift + 'px');
        setHeaderProperty(mainSiteHeader.style, '--condense-trim', (banner.height - bar.height - lift) + 'px');
    }
    // Scroll positions can snap to whole pixels. A fractional endpoint can
    // leave the banner just short of handing focus to the compact controls.
    return { travel: Math.round(lift ? 2 * lift : banner.height - bar.height), lift };
}

function syncStickyHeaderVisibility(scrollPos, fitted = false) {
    if (!Number.isFinite(stickyVisibilityThreshold) || mainSiteHeader.inert) return;
    const visible = scrollPos >= stickyVisibilityThreshold && (!condenseFit || condenseProgress === 1);
    const changed = stickySiteHeader.classList.contains('visible') !== visible;
    if (changed || fitted) {
        const incoming = visible ? stickySiteHeader : mainSiteHeader;
        const outgoing = visible ? mainSiteHeader : stickySiteHeader;
        const focused = document.activeElement;
        stickySiteHeader.classList.toggle('visible', visible);
        if (visible) stickySiteHeader.inert = false;
        else mainSiteHeader.removeAttribute('aria-hidden');
        if (outgoing.contains(focused)) {
            const selector = focused.matches('.site-menu-toggle') ? '.site-menu-toggle'
                : focused.matches('.join-game') ? '.join-game' : 'a';
            (incoming.querySelector(selector) || incoming.querySelector('a'))?.focus({ preventScroll: true });
        }
        if (!visible) stickySiteHeader.inert = true;
        stickySiteHeader.setAttribute('aria-hidden', String(!visible));
        // Keep ordinary and modified pointer activation native when the browser
        // scrolls a banner link back into view. Only the visible copy is tabbable.
        if (visible) mainSiteHeader.setAttribute('aria-hidden', 'true');
        for (const control of mainSiteHeader.querySelectorAll('a[href], button')) {
            if (visible) control.tabIndex = -1;
            else control.removeAttribute('tabindex');
        }
    }
    if (setHeaderProperty(document.documentElement.style, '--site-visible-sticky-height', (visible ? fittedStickyHeight : 0) + 'px')) {
        // Focus scrolling and the animated handoff can finish in different frames.
        window.dispatchEvent(new Event('lwc:sticky-header-change'));
    }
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
let loadingDialogPreviousFocus = null;
let feedbackOwnsScrollLock = false;

// Alerts and the loading indicator can overlap or hand over to one another.
// Leave a lock owned by an underlying profile or cropper untouched.
function syncFeedbackScrollLock() {
    const body = document.body;
    if (!customAlertDialog.hidden || !loadingDialog.hidden || customAlertQueue.length) {
        if (body.classList.contains('no-scroll')) return;
        // Reserve the scrollbar on the page only. A root gutter would also
        // narrow the fixed backdrop and leave an uncovered strip beside it.
        const gutter = window.innerWidth - document.documentElement.clientWidth;
        if (gutter > 0) body.style.setProperty('--locked-body-width', `calc(100% - ${gutter}px)`);
        body.classList.add('no-scroll');
        feedbackOwnsScrollLock = true;
    } else if (feedbackOwnsScrollLock) {
        body.classList.remove('no-scroll');
        body.style.removeProperty('--locked-body-width');
        feedbackOwnsScrollLock = false;
    }
}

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

    syncFeedbackScrollLock();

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
    // A hidden message has no scroll box. Reset after showing the new alert
    // so a queued message never inherits the previous one's reading position.
    customAlertMessage.scrollTop = 0;
    syncFeedbackScrollLock();
    if (entry.handover && customAlertMotion?.matches) {
        customAlertDeal = customAlertDialog.querySelector('.custom-alert-panel').animate?.(
            [{ transform: 'translateY(-10px) scale(.96)' }, { transform: 'none' }],
            { duration: 320, easing: 'cubic-bezier(.2, 0, 0, 1)' });
    }
    if (tone === 'success') celebrateCustomAlert(options && options.celebrate);
    requestAnimationFrame(() => {
        updateCustomAlertMessageFocus();
        if (customAlertActive === entry && !customAlertDialog.hidden
            && (document.activeElement === activeElement || document.activeElement === document.body)) {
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
    loadingDialog.hidden = false;
    syncFeedbackScrollLock();
    if (customAlertDialog.hidden) loadingDialog.querySelector('.loading-dialog-panel')?.focus({ preventScroll: true });
}

function hideLoading() {
    if (loadingDialog.hidden) return;
    const restoreFocus = loadingDialog.contains(document.activeElement) || document.activeElement === document.body;
    loadingDialog.hidden = true;

    syncFeedbackScrollLock();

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
        // The isolated proof editor has no shared head hook to handle a skipped arrival.
        if (destination.pathname === '/plugin/censor') {
            transition.skipTransition();
            return;
        }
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
        if (!event.viewTransition) return;
        const url = event.activation?.entry?.url;
        if (!url) {
            // Some WebKit builds expose a transition without its destination.
            // Capturing that handoff can crash when a calculator opens the application.
            event.viewTransition.skipTransition();
            return;
        }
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
    const headerActions = mainSiteHeader?.querySelector('.site-header-actions');
    const stickyActions = stickySiteHeader?.querySelector('.site-sticky-actions');
    if (!headerActions && !stickyActions) return;

    // Build off the page. Only attach controls where the footer is available.
    const primary = document.createElement('button');
    primary.type = 'button';
    primary.className = 'site-menu-toggle';
    primary.setAttribute('aria-label', 'Menu');
    primary.setAttribute('aria-expanded', 'false');
    primary.setAttribute('aria-controls', 'site-menu');
    primary.setAttribute('aria-haspopup', 'dialog');
    primary.innerHTML = '<span class="site-menu-toggle-bars" aria-hidden="true"><span></span><span></span><span></span></span>';
    const stickyToggle = primary.cloneNode(true);
    stickyToggle.classList.add('site-sticky-menu-toggle');
    const toggles = [primary, stickyToggle];

    const menu = document.createElement('dialog');
    menu.id = 'site-menu';
    menu.className = 'site-menu';
    menu.hidden = true;
    menu.setAttribute('aria-label', 'Site menu');
    menu.innerHTML = `<div class="site-menu-backdrop" data-site-menu-close></div>
        <nav class="site-menu-panel" aria-label="Site" tabindex="-1">
        <div class="site-menu-toolbar"><span class="site-menu-grip" aria-hidden="true"></span><button type="button" class="site-menu-close" aria-label="Close menu" data-site-menu-close><span aria-hidden="true"></span></button></div>
        <div class="site-menu-body"></div></nav>`;
    const panel = menu.querySelector('.site-menu-panel');
    const body = menu.querySelector('.site-menu-body');
    const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');
    const sheetQuery = matchMedia('(max-width: 640px)');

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
        window.LwcNavGlide?.(body.querySelector('.site-menu-pages'));
        return true;
    }
    let navigationAvailable = null;
    function syncAvailability() {
        const footer = document.querySelector('.footer');
        const available = Boolean(footer && getComputedStyle(footer).display !== 'none');
        if (available === navigationAvailable) return;
        navigationAvailable = available;
        document.body.classList.toggle('has-site-menu', available);
        if (available) {
            headerActions?.append(primary);
            stickyActions?.append(stickyToggle);
            document.body.append(menu);
        } else {
            close(false, true);
            toggles.forEach(toggle => toggle.remove());
            menu.remove();
        }
        handleScroll(window.scrollY);
    }
    syncAvailability();
    // Only the play-flow route class changes footer availability. Dialog and
    // menu scroll locks must not force a page-wide style read before painting.
    let playFlowRoute = document.body.classList.contains('play-flow-route');
    new MutationObserver(() => {
        const current = document.body.classList.contains('play-flow-route');
        if (current === playFlowRoute) return;
        playFlowRoute = current;
        syncAvailability();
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
        body.scrollTop = 0;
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
        else if (!event.defaultPrevented && event.target.closest('a[href]')) close(true, true);
    });
    menu.addEventListener('cancel', event => { event.preventDefault(); close(); });
    menu.addEventListener('keydown', event => {
        if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); close(); }
        else trapFocusWithin(panel, event);
    });
    sheetQuery.addEventListener('change', () => close(true, true));
    new ResizeObserver(() => {
        if (isOpen()) window.lwcKeepPanelFocusVisible(body);
    }).observe(body);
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
