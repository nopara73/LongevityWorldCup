let bitcoinDonationAddress = '';
let bitcoinCopyAttempt = 0;
let bitcoinCopyTimer = null;
let cancelBitcoinCopyExit = null;
let newsletterSubmitting = false;
let newsletterRetryEmail = '';
let newsletterPlaneTimer = null;
let cancelPrizePoolFill = null;
const newsletterForm = document.getElementById('newsletter-form');
const newsletterEmailInput = document.getElementById('emailInput');
const newsletterSubmitButton = newsletterForm.querySelector('button[type="submit"]');
const newsletterStatus = document.getElementById('newsletterStatus');
const bitcoinAddressLink = document.getElementById('btcAddressLink');
const bitcoinCopyButton = document.getElementById('bitcoinCopyButton');
const bitcoinAddressFallback = document.getElementById('bitcoinAddressFallback');
const bitcoinCopyHelp = document.getElementById('bitcoinCopyHelp');

bitcoinAddressFallback.addEventListener('keydown', event => {
    if (event.key !== 'Escape') return;
    event.preventDefault();
    bitcoinCopyAttempt++;
    bitcoinAddressFallback.hidden = true;
    bitcoinCopyHelp.hidden = true;
    bitcoinAddressLink.style.display = '';
    adjustBitcoinAddressDisplay();
    bitcoinCopyButton.focus({ preventScroll: true });
});
bitcoinAddressFallback.addEventListener('focus', () => bitcoinAddressFallback.select());

function setBitcoinAddressUnavailable() {
    bitcoinDonationAddress = '';
    bitcoinAddressLink.removeAttribute('href');
    bitcoinAddressLink.removeAttribute('title');
    bitcoinAddressLink.textContent = 'Donation address unavailable right now.';
    bitcoinAddressLink.setAttribute('aria-label', 'Bitcoin donation address unavailable right now');
    bitcoinAddressLink.style.pointerEvents = 'none';
    bitcoinCopyButton.disabled = true;
    bitcoinCopyButton.setAttribute('aria-disabled', 'true');
}

fetch('/api/bitcoin/donation-address')
    .then(r => r.ok ? r.json() : Promise.reject())
    .then(({ address }) => {
        bitcoinDonationAddress = address || '';
        if (bitcoinDonationAddress) {
            bitcoinAddressLink.href = `https://mempool.space/address/${bitcoinDonationAddress}`;
            bitcoinAddressLink.setAttribute('aria-label', 'View the Bitcoin donation address on mempool.space');
            bitcoinAddressLink.style.pointerEvents = '';
            bitcoinCopyButton.disabled = false;
            bitcoinCopyButton.setAttribute('aria-disabled', 'false');
            adjustBitcoinAddressDisplay();
        } else {
            setBitcoinAddressUnavailable();
        }
    })
    .catch(() => {
        setBitcoinAddressUnavailable();
    });

if (!window.callScoped) {
    window.callScoped = function (root, fn) {
        var r = typeof root === 'string' ? document.getElementById(root) : root; if (!r) return;
        var g1 = document.getElementById, g2 = document.querySelector, g3 = document.querySelectorAll;
        document.getElementById = function (id) { return r.querySelector('#' + (window.CSS && CSS.escape ? CSS.escape(id) : id)) }
        document.querySelector = function (sel) { return r.querySelector(sel) }
        document.querySelectorAll = function (sel) { return r.querySelectorAll(sel) }
        try { fn() } finally { document.getElementById = g1; document.querySelector = g2; document.querySelectorAll = g3 }
    }
}

const homepageHighlightsBaseRows = 5;
const homepageHighlightsMaxRows = 12;
let homepageHighlightsRows = homepageHighlightsBaseRows;
let homepageHighlightsMeasureTimer = null;
let homepageHighlightsResizeTimer = null;
let homepageHighlightsFitPromise = null;
let homepageHighlightsRequested = false;

function stabilizeHomepageFragmentTarget(initialContentReady) {
    const requestedHash = window.location.hash;
    if (!requestedHash || requestedHash === '#') return;
    // Back already has a reading position. Replaying the original fragment
    // would pull the reader away from the link they just followed.
    if (window.lwcReadingState?.restored?.lwcHomepageFaq?.focus) return;

    let targetId;
    try {
        targetId = decodeURIComponent(requestedHash.slice(1));
    } catch (_) {
        return;
    }

    const target = document.getElementById(targetId);
    const main = document.querySelector('main');
    const section = target ? target.closest('.section-container') : null;
    if (!target || !main || !section || !main.contains(section)) return;

    let stopped = false;
    let firstFrame = 0;
    let secondFrame = 0;
    let stopTimer = 0;
    const interactionEvents = ['wheel', 'touchstart', 'pointerdown', 'keydown'];

    const alignTarget = function () {
        firstFrame = 0;
        secondFrame = 0;
        if (stopped || window.location.hash !== requestedHash) return;
        target.scrollIntoView({ block: 'start', inline: 'nearest', behavior: 'auto' });
    };

    const queueAlignment = function () {
        if (stopped) return;
        window.cancelAnimationFrame(firstFrame);
        window.cancelAnimationFrame(secondFrame);
        firstFrame = window.requestAnimationFrame(function () {
            firstFrame = 0;
            secondFrame = window.requestAnimationFrame(alignTarget);
        });
    };

    const resizeObserver = typeof ResizeObserver === 'function'
        ? new ResizeObserver(queueAlignment)
        : null;

    const stopTracking = function () {
        if (stopped) return;
        stopped = true;
        resizeObserver?.disconnect();
        window.clearTimeout(stopTimer);
        window.cancelAnimationFrame(firstFrame);
        window.cancelAnimationFrame(secondFrame);
        window.removeEventListener('load', queueAlignment);
        window.removeEventListener('hashchange', stopTracking);
        interactionEvents.forEach(eventName => window.removeEventListener(eventName, stopTracking));
    };

    resizeObserver?.observe(main);
    window.addEventListener('load', queueAlignment, { once: true });
    window.addEventListener('hashchange', stopTracking, { once: true });
    interactionEvents.forEach(eventName =>
        window.addEventListener(eventName, stopTracking, { once: true, passive: true }));

    queueAlignment();
    const loaded = document.readyState === 'complete' ? Promise.resolve()
        : new Promise(resolve => window.addEventListener('load', resolve, { once: true }));
    // Slow initial data/fonts must not use up the settling window before they
    // can change the layout. Interaction still cancels tracking immediately.
    Promise.allSettled([initialContentReady, document.fonts.ready, loaded]).then(function () {
        if (stopped) return;
        queueAlignment();
        stopTimer = window.setTimeout(function () {
            alignTarget();
            stopTracking();
        }, 5000);
    });
}

function loadHomepageHighlights(rowCount) {
    const board = document.querySelector('#events-root-index .events-board');
    // Layout changes must not restart pending data or consume manual recovery.
    if (homepageHighlightsRequested && board
        && (board.getAttribute('aria-busy') === 'true' || board.querySelector('.events-recovery'))) return;
    homepageHighlightsRequested = true;
    homepageHighlightsRows = rowCount;
    // Keep the first desktop fit in one render. The feed scopes document
    // lookups to its own panel, so capture the neighbouring card here.
    const card = board && !board.querySelector('tr.main-row') && window.innerWidth > 991
        ? document.getElementById('lwc-countdown-box') : null;
    let pending;
    callScoped('events-root-index', function () {
        pending = loadEventsTable(rowCount, true, null, true, {
            preserveExistingRows: true,
            useSharedEvents: true,
            layoutOnly: true,
            initialFit: card && {
                limit: homepageHighlightsMaxRows,
                measure(table, rows, focusedId) {
                    homepageHighlightsRows = desiredHomepageHighlightsRows(table, rows, card, focusedId);
                    return homepageHighlightsRows;
                }
            }
        });
    });
    return pending;
}

function homepageHighlightsTargetHeight(card) {
    // The paired card stretches to the taller column. Measure its content,
    // so fitting never uses a height that Highlights itself has inflated.
    const body = card?.querySelector('.lwc-merch-body');
    if (!card || !body) return 0;
    const children = [...body.children].filter(child => child.getClientRects().length)
        .map(child => child.getBoundingClientRect());
    const contentHeight = children.length
        ? Math.max(...children.map(rect => rect.bottom)) - Math.min(...children.map(rect => rect.top))
        : 0;
    const bodyStyle = getComputedStyle(body);
    // Centered content moves down when Highlights stretches the paired card.
    // Exclude that free space so growing and shrinking converge on the same fit.
    return body.getBoundingClientRect().top - card.getBoundingClientRect().top
        + (parseFloat(bodyStyle.paddingTop) || 0) + contentHeight
        + (parseFloat(bodyStyle.paddingBottom) || 0)
        + (parseFloat(getComputedStyle(card).borderBottomWidth) || 0);
}

function desiredHomepageHighlightsRows(table, rows, card, focusedId) {
    const readingRows = rows.reduce((count, row, index) =>
        (focusedId && row.dataset.eventId === focusedId) || row.matches('.is-open, :focus-within')
            || row.nextElementSibling?.matches('.details-row:focus-within') ? index + 1 : count, 0);
    if (window.innerWidth <= 991) return Math.max(homepageHighlightsBaseRows, readingRows);

    const target = homepageHighlightsTargetHeight(card) - 28;
    let height = table.getBoundingClientRect().height;
    let count = rows.length;
    if (height < target && count >= homepageHighlightsRows) return Math.min(count + 1, homepageHighlightsMaxRows);
    while (count > Math.max(1, readingRows)) {
        const last = rows[count - 1];
        const details = last.nextElementSibling?.matches('.details-row') ? last.nextElementSibling : null;
        const remaining = height - last.getBoundingClientRect().height - (details?.getBoundingClientRect().height || 0);
        if (remaining < target) break;
        height = remaining;
        count--;
    }
    return count;
}

async function fitHomepageHighlightsNow() {
    const highlightsRoot = document.getElementById('events-root-index');
    const highlightsBoard = highlightsRoot ? highlightsRoot.querySelector('.events-board') : null;
    const highlightsTable = highlightsRoot ? highlightsRoot.querySelector('#eventsTable') : null;
    const highlightsBody = highlightsRoot ? highlightsRoot.querySelector('#eventsTable tbody') : null;
    if (!highlightsBoard || !highlightsTable || !highlightsBody) return;
    if (homepageHighlightsRequested) {
        if (highlightsBoard.querySelector('.events-recovery')) return;
        if (highlightsBoard.getAttribute('aria-busy') === 'true') {
            homepageHighlightsMeasureTimer = window.setTimeout(fitHomepageHighlights, 180);
            return;
        }
    }
    if (!homepageHighlightsRequested) await loadHomepageHighlights(homepageHighlightsBaseRows);

    // Shared snapshots are already resolved after the first load. Finish the
    // bounded fit in this microtask turn, before painting any intermediate list.
    const visited = new Set();
    for (let attempt = 0; attempt < homepageHighlightsMaxRows; attempt++) {
        if (highlightsBoard.querySelector('.events-recovery')) return;
        const rows = [...highlightsBody.querySelectorAll('tr.main-row')];
        if (!rows.length) return;
        const desired = desiredHomepageHighlightsRows(highlightsTable, rows, document.getElementById('lwc-countdown-box'));
        if (desired === rows.length || (desired === homepageHighlightsRows && rows.length < desired) || visited.has(desired)) return;
        visited.add(rows.length);
        await loadHomepageHighlights(desired);
    }
}

function fitHomepageHighlights() {
    window.clearTimeout(homepageHighlightsMeasureTimer);
    if (!homepageHighlightsFitPromise) {
        homepageHighlightsFitPromise = fitHomepageHighlightsNow()
            .finally(() => { homepageHighlightsFitPromise = null; });
    }
    return homepageHighlightsFitPromise;
}

function watchHomepageHighlightsLayout() {
    const highlights = document.getElementById('events-root-index');
    const swag = document.getElementById('lwc-countdown-box');
    const body = swag?.querySelector('.lwc-merch-body');
    if (!highlights || !body) return;

    // Observe the inputs to fitting, rather than the stretched card heights.
    // Appending a highlight changes both card heights; using those heights as
    // inputs would continually reset the rows we just fitted.
    const signature = function () {
        // Stacked cards always use the base row count. Their geometry only
        // participates in fitting when the cards sit beside one another.
        if (window.innerWidth <= 991) return 'stacked';
        const row = highlights.querySelector('.event-message');
        const rowStyle = row ? getComputedStyle(row) : null;
        const bodyStyle = getComputedStyle(body);
        const content = [swag.querySelector('.lwc-countdown-header-row'), ...body.children];
        return JSON.stringify([
            highlights.getBoundingClientRect().width,
            rowStyle?.fontSize, rowStyle?.lineHeight, rowStyle?.fontFamily,
            bodyStyle.paddingBlockStart, bodyStyle.paddingBlockEnd, bodyStyle.rowGap,
            ...content.map(element => element ? [
                element.getBoundingClientRect().width, element.getBoundingClientRect().height
            ] : [])
        ]);
    };
    let fittedLayout = signature();
    const queueFit = function (force = false) {
        const layout = signature();
        if (!force && layout === fittedLayout) return;
        fittedLayout = layout;
        window.clearTimeout(homepageHighlightsResizeTimer);
        homepageHighlightsResizeTimer = window.setTimeout(fitHomepageHighlights, 180);
    };
    const resizeObserver = new ResizeObserver(() => queueFit());
    resizeObserver.observe(highlights);
    resizeObserver.observe(body);
    resizeObserver.observe(swag.querySelector('.lwc-countdown-header-row'));
    const observeContent = function () {
        [...body.children].forEach(element => resizeObserver.observe(element));
        queueFit();
    };
    observeContent();
    new MutationObserver(observeContent).observe(body, { childList: true, subtree: true, characterData: true });
    window.addEventListener('resize', () => queueFit());
    document.fonts.ready.then(() => queueFit(true));
    document.fonts.addEventListener('loadingdone', () => queueFit(true));
}

window.pageReady.then(function () {
    const highlightsReady = fitHomepageHighlights();
    const leaderboardReady = LoadLeaderboard(true, 10);
    stabilizeHomepageFragmentTarget(Promise.allSettled([highlightsReady, leaderboardReady]));

    watchHomepageHighlightsLayout();
    if (document.documentElement.classList.contains('homepage-restoring')) {
        const loaded = document.readyState === 'complete' ? Promise.resolve()
            : new Promise(resolve => window.addEventListener('load', resolve, { once: true }));
        Promise.all([highlightsReady, leaderboardReady, document.fonts.ready, loaded])
            .then(() => fitHomepageHighlights())
            .finally(() => window.requestAnimationFrame(() => {
                document.documentElement.classList.remove('homepage-restoring');
            }));
    }
});

(function initializeMerchCarousel() {
    const merchCarousel = document.getElementById('lwc-merch-mobile-carousel');
    if (!merchCarousel) {
        return;
    }

    const slides = Array.from(merchCarousel.querySelectorAll('.lwc-merch-mobile-slide'));
    const dots = Array.from(merchCarousel.querySelectorAll('.lwc-merch-mobile-dot'));
    if (slides.length <= 1) {
        return;
    }

    const track = merchCarousel.querySelector('.lwc-merch-mobile-track');
    if (!track) return;
    const grid = merchCarousel.parentElement.querySelector('.lwc-merch-grid');
    const gridLinks = Array.from(grid.querySelectorAll('.lwc-merch-item'));
    const phone = window.matchMedia('(max-width: 576px)');
    const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
    let activeIndex = 0;
    let pendingIndex = null;
    let hiddenLayoutFocus = null;

    // CSS can hide the old layout and blur its control before matchMedia's
    // change event runs. Retain only that involuntary blur for the handoff.
    function rememberHiddenLayoutFocus(event) {
        hiddenLayoutFocus = !event.relatedTarget && !event.target.getClientRects().length
            ? event.target : null;
    }
    grid.addEventListener('focusout', rememberHiddenLayoutFocus);
    merchCarousel.addEventListener('focusout', rememberHiddenLayoutFocus);

    function setActiveSlide(index) {
        const focusedSlide = slides.findIndex(slide => slide.contains(document.activeElement));
        activeIndex = (index + slides.length) % slides.length;

        // Expose and focus the new product before hiding the previous one.
        // This also covers a native swipe while a product has keyboard focus.
        slides[activeIndex].setAttribute('aria-hidden', 'false');
        slides[activeIndex].tabIndex = 0;
        if (focusedSlide >= 0 && focusedSlide !== activeIndex && phone.matches) {
            slides[activeIndex].focus({ preventScroll: true });
        }

        slides.forEach((slide, slideIndex) => {
            const isActive = slideIndex === activeIndex;
            slide.classList.toggle('is-active', isActive);
            slide.setAttribute('aria-hidden', String(!isActive));
            slide.tabIndex = isActive ? 0 : -1;
        });

        dots.forEach((dot, dotIndex) => {
            dot.classList.toggle('is-active', dotIndex === activeIndex);
            dot.setAttribute('aria-pressed', String(dotIndex === activeIndex));
        });
    }

    function slideScrollLeft(index) {
        // Slides are positioned relative to the track. The final snap point
        // is clamped to the end so the last product remains fully reachable.
        return Math.min(slides[index].offsetLeft, track.scrollWidth - track.clientWidth);
    }

    function scrollToSlide(index, behavior) {
        const left = slideScrollLeft(index);
        pendingIndex = index;
        track.scrollTo({ left, behavior });
        if (Math.abs(track.scrollLeft - left) <= 1) pendingIndex = null;
    }

    function slideNearestScroll() {
        let nearest = 0;
        let nearestDistance = Infinity;
        slides.forEach((slide, slideIndex) => {
            const distance = Math.abs(slideScrollLeft(slideIndex) - track.scrollLeft);
            if (distance < nearestDistance) {
                nearest = slideIndex;
                nearestDistance = distance;
            }
        });
        return nearest;
    }

    function revealProductFocus() {
        const focused = document.activeElement;
        if (!grid.contains(focused) && !merchCarousel.contains(focused)) return;
        if (!focused.matches(':focus-visible')) return;
        // Move the page without interrupting the strip's horizontal snap.
        const target = track.contains(focused) ? track : focused;
        // If the whole card can't fit below the header, keep its name and price visible.
        const header = parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0;
        const block = target.offsetHeight > window.innerHeight - header ? 'end' : 'nearest';
        target.scrollIntoView({ block, inline: 'nearest', behavior: 'instant' });
    }

    function selectProduct(index, focusProduct) {
        setActiveSlide(index);
        scrollToSlide(index, reduceMotion.matches ? 'instant' : 'smooth');
        if (focusProduct) {
            slides[index].focus({ preventScroll: true });
            revealProductFocus();
        }
    }

    dots.forEach((dot, dotIndex) => {
        dot.addEventListener('click', event => selectProduct(dotIndex, event.detail === 0));
    });

    let touchScrolling = false;

    function syncScrolledSlide() {
        if (!phone.matches) return;
        if (pendingIndex !== null && Math.abs(track.scrollLeft - slideScrollLeft(pendingIndex)) > 1) return;
        pendingIndex = null;
        const nearest = slideNearestScroll();
        if (nearest !== activeIndex) setActiveSlide(nearest);
    }

    let scrollFrame = 0;
    track.addEventListener('scroll', function () {
        if (scrollFrame) return;
        scrollFrame = requestAnimationFrame(function () {
            scrollFrame = 0;
            syncScrolledSlide();
        });
    }, { passive: true });
    function finishScroll() {
        if (!touchScrolling) syncScrolledSlide();
    }

    // Intermediate smooth-scroll frames must not undo a dot selection.
    track.addEventListener('scrollend', finishScroll);
    track.addEventListener('touchstart', function () {
        touchScrolling = true;
        // A focused snap target can anchor native panning. Keep focus on its
        // visible selector while touch input moves that product out of view.
        const focusedSlide = slides.indexOf(document.activeElement);
        if (focusedSlide >= 0) dots[focusedSlide].focus({ preventScroll: true });
    }, { passive: true });
    window.addEventListener('touchend', function () { touchScrolling = false; }, { passive: true });
    window.addEventListener('touchcancel', function () { touchScrolling = false; }, { passive: true });
    // A released or interrupted gesture can stop between native snap points
    // without a scrollend event. Finish only after horizontal movement is idle.
    let settleTimer = 0;
    const queueScrollEnd = function () {
        window.clearTimeout(settleTimer);
        settleTimer = window.setTimeout(function () {
            if (!phone.matches || touchScrolling) return;
            syncScrolledSlide();
            if (pendingIndex === null && Math.abs(track.scrollLeft - slideScrollLeft(activeIndex)) > 1) {
                scrollToSlide(activeIndex, reduceMotion.matches ? 'instant' : 'smooth');
            }
        }, 150);
    };
    track.addEventListener('scroll', queueScrollEnd, { passive: true });
    window.addEventListener('touchend', queueScrollEnd, { passive: true });
    window.addEventListener('touchcancel', queueScrollEnd, { passive: true });

    function interruptScroll() {
        if (pendingIndex === null) return;
        pendingIndex = null;
        track.scrollTo({ left: track.scrollLeft, behavior: 'instant' });
        syncScrolledSlide();
    }
    track.addEventListener('pointerdown', interruptScroll, { passive: true });
    track.addEventListener('wheel', interruptScroll, { passive: true });
    track.addEventListener('keydown', function (event) {
        if (!phone.matches || event.defaultPrevented || event.isComposing ||
            event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
        if (event.key === 'Home' || event.key === 'End') {
            event.preventDefault();
            selectProduct(event.key === 'Home' ? 0 : slides.length - 1, true);
        } else if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
            interruptScroll();
        }
    });
    slides.forEach((slide, index) => {
        // A visible peek remains a usable product link. Expose it before mouse
        // focus, and also cover native touch focus and direct focus restoration.
        slide.addEventListener('pointerdown', function (event) {
            if (event.pointerType !== 'touch' && index !== activeIndex) setActiveSlide(index);
        });
        slide.addEventListener('focus', function () {
            if (index !== activeIndex) setActiveSlide(index);
        });
        slide.addEventListener('click', () => selectProduct(index, false));
    });

    function syncLayout() {
        if (phone.matches) {
            // Reserve photo space above wrapped captions without changing the
            // normal-size card geometry. Measure first, then update all slides.
            const captions = slides.map(slide => {
                const style = getComputedStyle(slide);
                const inset = ['paddingTop', 'paddingBottom', 'borderTopWidth', 'borderBottomWidth', 'rowGap']
                    .reduce((sum, property) => sum + (parseFloat(style[property]) || 0), 0);
                return { slide, space: slide.querySelector('.lwc-merch-item-copy').getBoundingClientRect().height + inset };
            });
            captions.forEach(({ slide, space }) => slide.style.setProperty('--lwc-merch-caption-space', `${space}px`));
        }
        if (phone.matches && touchScrolling) return;
        const focused = document.activeElement === document.body && hiddenLayoutFocus
            ? hiddenLayoutFocus : document.activeElement;
        hiddenLayoutFocus = null;
        const focusedGridIndex = gridLinks.indexOf(focused);
        const focusedSlideIndex = slides.indexOf(focused);
        const focusedDotIndex = dots.indexOf(focused);
        pendingIndex = null;
        if (phone.matches) {
            merchCarousel.inert = false;
            setActiveSlide(focusedGridIndex >= 0 ? focusedGridIndex : activeIndex);
            scrollToSlide(activeIndex, 'instant');
            if (focusedGridIndex >= 0) slides[activeIndex].focus({ preventScroll: true });
            grid.inert = true;
        } else {
            grid.inert = false;
            if (focusedSlideIndex >= 0 || focusedDotIndex >= 0) {
                gridLinks[focusedSlideIndex >= 0 ? focusedSlideIndex : focusedDotIndex].focus({ preventScroll: true });
            }
            merchCarousel.inert = true;
        }
    }

    // Keep a product the visitor already focused or scrolled to in the native strip.
    const focusedProduct = slides.indexOf(document.activeElement);
    setActiveSlide(focusedProduct >= 0 ? focusedProduct : phone.matches ? slideNearestScroll() : 0);
    merchCarousel.querySelector('.lwc-merch-mobile-dots').inert = false;
    syncLayout();
    phone.addEventListener('change', syncLayout);
    // Height-only resizes don't resize the strip. Wait for any grid/strip
    // focus transfer before revealing the current keyboard target.
    window.addEventListener('resize', () => requestAnimationFrame(revealProductFocus));
    let layoutFrame = 0;
    const layoutObserver = new ResizeObserver(function () {
        if (layoutFrame) return;
        layoutFrame = requestAnimationFrame(function () {
            layoutFrame = 0;
            syncLayout();
        });
    });
    layoutObserver.observe(track);
    slides.forEach(slide => layoutObserver.observe(slide.querySelector('.lwc-merch-item-copy')));
    document.fonts.ready.then(syncLayout);
})();


function setNewsletterStatus(message, isError = false) {
    if (newsletterStatus.textContent !== message) newsletterStatus.textContent = message;
    newsletterStatus.classList.toggle('is-error', isError);
}

function renderNewsletterAction() {
    const retry = !!newsletterRetryEmail && newsletterRetryEmail === newsletterEmailInput.value.trim();
    const busy = String(newsletterSubmitting);
    for (const [element, attribute] of [[newsletterSubmitButton, 'aria-disabled'], [newsletterSubmitButton, 'aria-busy'], [newsletterForm, 'aria-busy']]) {
        if (element.getAttribute(attribute) !== busy) element.setAttribute(attribute, busy);
    }
    // While subscribing the button keeps its label; the shared wait fill shows progress.
    if (newsletterSubmitting) return;
    if (newsletterSubmitButton.querySelector(retry ? '.fa-redo' : '.fa-paper-plane')) return;
    newsletterSubmitButton.innerHTML = retry
            ? '<i class="fas fa-redo" aria-hidden="true"></i> Retry'
            : '<i class="fas fa-paper-plane" aria-hidden="true"></i> Subscribe';
}

function showNewsletterFailure(email, message) {
    newsletterRetryEmail = email;
    setNewsletterStatus(newsletterEmailInput.value.trim() === email ? message : `${email}: ${message}`, true);
}

async function readNewsletterSubscription(email) {
    const controller = typeof AbortController === 'function' ? new AbortController() : null;
    let deadline;
    try {
        return await Promise.race([
            (async () => {
                const response = await fetchWithTimeout('/api/home/subscribe', {
                    method: 'POST',
                    redirect: 'error',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ email }),
                    signal: controller?.signal
                }, 10000);
                return { response, message: (await response.text()).trim() };
            })(),
            new Promise((_, reject) => {
                deadline = setTimeout(() => {
                    controller?.abort();
                    reject(new Error('Request timed out'));
                }, 10000);
            })
        ]);
    } finally {
        clearTimeout(deadline);
    }
}

newsletterEmailInput.addEventListener('input', () => {
    newsletterRetryEmail = '';
    newsletterEmailInput.removeAttribute('aria-invalid');
    setNewsletterStatus('');
    renderNewsletterAction();
});

function resetNewsletterPlane() {
    clearTimeout(newsletterPlaneTimer);
    newsletterForm.classList.remove('is-sent');
}
const newsletterMotionPreference = typeof window.matchMedia === 'function'
    ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
newsletterMotionPreference?.addEventListener?.('change', resetNewsletterPlane);
window.addEventListener('pagehide', resetNewsletterPlane);

newsletterForm.addEventListener('submit', async function (e) {
    e.preventDefault();
    if (newsletterSubmitting) return;

    const email = newsletterEmailInput.value.trim();
    newsletterEmailInput.value = email;
    if (!newsletterEmailInput.checkValidity()) {
        setNewsletterStatus(email ? 'Enter a valid email address.' : 'Enter your email address.', true);
        newsletterEmailInput.setAttribute('aria-invalid', 'true');
        newsletterEmailInput.focus();
        return;
    }

    newsletterEmailInput.removeAttribute('aria-invalid');
    newsletterRetryEmail = '';
    setNewsletterStatus('');
    newsletterSubmitting = true;
    const finishWait = window.LwcWait?.start(newsletterSubmitButton, { message: 'Subscribing…' });
    let waitOutcome = 'error';
    renderNewsletterAction();
    try {
        const { response, message } = await readNewsletterSubscription(email);
        // A gateway can return an HTML error page with status 200.
        const subscribed = response.status === 200 && message === 'Subscription successful.';
        const alreadySubscribed = response.status === 400 && message === 'This email is already subscribed.';
        if (!subscribed && !alreadySubscribed) {
            const explanation = response.status === 400 && response.headers.get('content-type')?.includes('text/plain') && message
                ? message
                : 'Couldn’t confirm the subscription. Try again.';
            showNewsletterFailure(email, explanation);
            return;
        }

        waitOutcome = 'success';
        // The paper plane leaves with the address and comes back for the next one.
        resetNewsletterPlane();
        if (!newsletterMotionPreference?.matches) {
            void newsletterForm.offsetWidth;
            newsletterForm.classList.add('is-sent');
            newsletterPlaneTimer = setTimeout(resetNewsletterPlane, 1000);
        }

        // A response confirms its submitted address, not a later edit in the field.
        if (newsletterEmailInput.value.trim() === email) newsletterEmailInput.value = '';
        setNewsletterStatus(alreadySubscribed ? `${email} is already subscribed.` : `Subscribed with ${email}.`);
    } catch {
        showNewsletterFailure(email, 'Couldn’t confirm the subscription. Try again.');
    } finally {
        if (finishWait) void finishWait(waitOutcome);
        newsletterSubmitting = false;
        renderNewsletterAction();
    }
});
newsletterSubmitButton.disabled = false;

function adjustBitcoinAddressDisplay() {
    const btcAddressLink = document.getElementById("btcAddressLink");
    if (!btcAddressLink) return;
    const fullAddress = bitcoinDonationAddress;
    if (!fullAddress) return;
    // Reset to full address initially
    btcAddressLink.textContent = fullAddress;

    // Measure overflow
    if (btcAddressLink.scrollWidth > btcAddressLink.clientWidth) {
        // Truncate and add ellipsis if the address overflows
        btcAddressLink.replaceChildren(fullAddress.slice(0, 6) + '...', document.createElement('wbr'), fullAddress.slice(-6));
    }

    // Always ensure the tooltip shows the full address
    btcAddressLink.title = fullAddress;
}

async function copyBitcoinAddress() {
    if (!bitcoinDonationAddress) {
        customAlert('Bitcoin donation address is unavailable right now.');
        return;
    }

    const attempt = ++bitcoinCopyAttempt;
    const focus = document.activeElement;
    let copied = false;
    try {
        if (typeof navigator.clipboard?.writeText === 'function') {
            await navigator.clipboard.writeText(bitcoinDonationAddress);
            copied = true;
        }
    } catch (_) { /* Try the selection-based fallback below. */ }
    // A late permission response must not replace a newer confirmation or selection.
    if (attempt !== bitcoinCopyAttempt || document.activeElement !== focus) return;

    const addressStub = bitcoinCopyButton.closest('.btc-address');
    const copyIcon = bitcoinCopyButton.querySelector('i');
    addressStub?.classList.remove('is-copied');
    if (copyIcon) copyIcon.className = 'fas fa-copy';
    const copiedTextElement = document.getElementById('copiedText');
    clearTimeout(bitcoinCopyTimer);
    cancelBitcoinCopyExit?.();
    cancelBitcoinCopyExit = null;
    copiedTextElement.hidden = true;
    copiedTextElement.textContent = '';
    bitcoinCopyHelp.hidden = true;

    if (!copied) {
        // Keep this entry point independent of the shared dialog's load order.
        const previousFocus = document.activeElement;
        const textarea = document.createElement('textarea');
        textarea.value = bitcoinDonationAddress;
        textarea.readOnly = true;
        textarea.style.position = 'fixed';
        textarea.style.left = '-9999px';
        textarea.style.top = '0';
        document.body.appendChild(textarea);
        try {
            textarea.focus({ preventScroll: true });
            textarea.select();
            copied = document.execCommand('copy');
        } catch (_) { /* Manual selection remains available. */ }
        finally {
            textarea.remove();
            if (previousFocus instanceof HTMLElement) previousFocus.focus({ preventScroll: true });
        }
    }

    bitcoinAddressLink.style.display = 'none';
    bitcoinAddressFallback.hidden = copied;
    if (copied) {
        copiedTextElement.textContent = 'Copied';
        copiedTextElement.hidden = false;
        // The stub stamps itself: success tint and a check until the address returns.
        addressStub?.classList.remove('is-copied');
        void addressStub?.offsetWidth;
        addressStub?.classList.add('is-copied');
        if (copyIcon) copyIcon.className = 'fas fa-check';
        if (document.activeElement === bitcoinAddressFallback) bitcoinCopyButton.focus({ preventScroll: true });
        bitcoinCopyTimer = setTimeout(function () {
            copiedTextElement.hidden = true;
            // The address returns to the toast's place once the toast has left it.
            addressStub?.classList.remove('is-copied');
            if (copyIcon) copyIcon.className = 'fas fa-copy';
            const restoreAddress = function () {
                if (!copiedTextElement.hidden) return;
                copiedTextElement.textContent = '';
                bitcoinAddressLink.style.display = '';
                adjustBitcoinAddressDisplay();
            };
            if (window.LwcMotion) cancelBitcoinCopyExit = window.LwcMotion.afterExit(copiedTextElement, restoreAddress);
            else restoreAddress();
        }, 2000);
    } else {
        bitcoinAddressFallback.value = bitcoinDonationAddress;
        bitcoinCopyHelp.hidden = false;
        bitcoinAddressFallback.focus({ preventScroll: true });
        bitcoinAddressFallback.select();
    }
}

// Fetch actual BTC data and update the progress
window.getSharedPrizeFund()
    .then(data => {
        const totalReceivedSatoshis = data.totalReceivedSatoshis;
        if (!Number.isFinite(totalReceivedSatoshis) || totalReceivedSatoshis < 0) throw new Error('Invalid prize fund');
        const totalReceivedBTC = totalReceivedSatoshis / 1e8;
        const prizeFundBTC = totalReceivedBTC * 0.9; // 90% of total received

        // Determine the goal dynamically
        let goalBTC;
        if (prizeFundBTC < 0.01) {
            goalBTC = 0.01;
        } else if (prizeFundBTC < 0.1) {
            goalBTC = 0.1;
        } else if (prizeFundBTC < 1) {
            goalBTC = 1;
        } else if (prizeFundBTC < 10) {
            goalBTC = 10;
        } else if (prizeFundBTC < 100) {
            goalBTC = 100;
        } else {
            goalBTC = Math.pow(10, Math.ceil(Math.log10(prizeFundBTC)));
        }

        // Calculate the percentage
        const progressPercentage = (prizeFundBTC / goalBTC) * 100;

        const decimals = prizeFundBTC >= 10 ? 0 : prizeFundBTC >= 1 ? 1 : prizeFundBTC >= 0.1 ? 2
            : prizeFundBTC >= 0.01 ? 3 : prizeFundBTC >= 0.001 ? 4 : prizeFundBTC >= 0.0001 ? 5 : 6;

        const displayPrizeFundBTC = prizeFundBTC.toFixed(decimals);
        goalBTC = goalBTC.toFixed(decimals);

        document.getElementById('goal-btc').textContent = goalBTC;
        playPrizePoolFill(prizeFundBTC, decimals, progressPercentage, displayPrizeFundBTC, totalReceivedSatoshis);
        const btcStatusTrack = document.querySelector('.btc-status-track');
        btcStatusTrack.setAttribute('aria-busy', 'false');
        btcStatusTrack.setAttribute('aria-valuenow', Math.round(progressPercentage));
        btcStatusTrack.setAttribute('aria-valuetext', `${displayPrizeFundBTC} of ${goalBTC} BTC`);
    })
    .catch(error => {
        cancelPrizePoolFill?.();
        document.getElementById('current-btc').textContent = '—';
        document.getElementById('goal-btc').textContent = '—';
        const track = document.querySelector('.btc-status-track');
        track.removeAttribute('aria-valuenow');
        track.setAttribute('aria-busy', 'false');
        track.setAttribute('aria-valuetext', 'Prize pool unavailable');
        document.querySelector('.btc-status-fill').style.width = '0%';
        document.querySelector('#contribute .btc-status')?.style.removeProperty('--pool-fill');
        console.error('Error fetching BTC data:', error);
    });


const PRIZE_POOL_SEEN_KEY = 'lwc-prize-pool-seen';

function readSeenPrizePool() {
    try {
        const stored = window.localStorage?.getItem(PRIZE_POOL_SEEN_KEY);
        if (stored == null) return null;
        const satoshis = Number(stored);
        return Number.isSafeInteger(satoshis) && satoshis >= 0 ? satoshis : null;
    } catch (_) { return null; }
}

function rememberSeenPrizePool(satoshis) {
    try { window.localStorage?.setItem(PRIZE_POOL_SEEN_KEY, String(satoshis)); }
    catch (_) { /* Without storage the meter simply counts again next visit. */ }
}

// Keep the confirmed total in the document. Only the visual overlay counts,
// and every interruption restores the final state and releases owned motion.
// The meter counts what is new since this browser last watched it: a first
// view counts from zero, a grown pool from the amount seen before, and an
// unchanged pool stands at its total. Like the scoreboard, linked visits stay
// still. Until the meter is in view it waits at the count's start, so arriving
// never shows the total snapping back.
function playPrizePoolFill(prizeFundBTC, decimals, percentage, finalText, satoshis) {
    cancelPrizePoolFill?.();
    const status = document.querySelector('#contribute .btc-status');
    const fill = document.querySelector('#contribute .btc-status-fill');
    const figure = document.getElementById('current-btc');
    if (!status || !fill || !figure) return;
    const width = Math.max(0, Math.min(100, percentage));
    figure.textContent = finalText;
    fill.style.width = width + '%';
    status.style.setProperty('--pool-fill', String(width / 100));
    const from = readSeenPrizePool() ?? 0;
    const growing = satoshis > from;
    const reduced = typeof window.matchMedia === 'function' ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
    if (document.hidden || typeof IntersectionObserver !== 'function' || status.dataset.poolPlayed === 'true'
        || satoshis === from || (growing && (reduced?.matches || location.hash))) return;

    const share = growing ? from / satoshis : 1;
    const fromWidth = width * share;
    const fromBTC = prizeFundBTC * share;
    const duration = Math.round(600 + 500 * (1 - share));
    let frame = 0, timer = 0, finished = false;
    const skipEvents = ['pointerdown', 'keydown', 'wheel', 'touchstart', 'focusin'];
    const finish = (landed = false) => {
        if (finished) return;
        finished = true;
        cancelAnimationFrame(frame);
        clearTimeout(timer);
        observer.disconnect();
        skipEvents.forEach(type => window.removeEventListener(type, skip, true));
        window.removeEventListener('pagehide', skip);
        window.removeEventListener('beforeprint', skip);
        window.removeEventListener('hashchange', skip);
        document.removeEventListener('visibilitychange', hidden);
        if (reduced?.removeEventListener) reduced.removeEventListener('change', skip);
        else reduced?.removeListener?.(skip);
        fill.style.width = width + '%';
        delete figure.dataset.poolCount;
        delete status.dataset.poolWaiting;
        status.classList.remove('is-counting');
        status.classList.toggle('is-landed', landed);
        cancelPrizePoolFill = null;
    };
    const skip = () => finish();
    const hidden = () => { if (document.hidden) finish(); };
    const run = () => {
        if (finished) return;
        observer.disconnect();
        if (document.hidden || (growing && (reduced?.matches || location.hash))) { finish(); return; }
        rememberSeenPrizePool(satoshis);
        // A correction stands still, and only becomes the next starting point once seen.
        if (!growing) { finish(); return; }
        let start;
        delete status.dataset.poolWaiting;
        status.classList.add('is-counting');
        skipEvents.forEach(type => window.addEventListener(type, skip, { capture: true, passive: true }));
        const step = now => {
            if (finished) return;
            if (!status.isConnected || reduced?.matches || document.hidden) { finish(); return; }
            start ??= now;
            const t = Math.min(1, (now - start) / duration);
            const eased = 1 - Math.pow(1 - t, 3);
            fill.style.width = (fromWidth + (width - fromWidth) * eased) + '%';
            figure.dataset.poolCount = (fromBTC + (prizeFundBTC - fromBTC) * eased).toFixed(decimals);
            if (t < 1) frame = requestAnimationFrame(step);
            else finish(true);
        };
        frame = requestAnimationFrame(step);
        timer = setTimeout(skip, duration + 1500);
    };
    // A tall meter (enlarged text, short screens) starts once it fills enough of the view.
    const observer = window.lwcObserveVisiblePortion([status], { ratio: 0.6, viewportRatio: 0.4 }, run);
    if (growing) {
        status.dataset.poolPlayed = 'true';
        fill.style.width = fromWidth + '%';
        figure.dataset.poolCount = fromBTC.toFixed(decimals);
        status.dataset.poolWaiting = '';
        window.addEventListener('hashchange', skip);
    }
    cancelPrizePoolFill = skip;
    window.addEventListener('pagehide', skip);
    window.addEventListener('beforeprint', skip);
    document.addEventListener('visibilitychange', hidden);
    if (reduced?.addEventListener) reduced.addEventListener('change', skip);
    else reduced?.addListener?.(skip);
}

window.addEventListener('DOMContentLoaded', adjustBitcoinAddressDisplay);
// The stub also changes width when the deferred prize pool stylesheet arrives
// or text is enlarged, so the address refits whenever the stub does.
const bitcoinAddressStub = bitcoinAddressLink.closest('.btc-address');
if (typeof ResizeObserver === 'function' && bitcoinAddressStub) {
    let bitcoinAddressStubWidth = -1;
    new ResizeObserver(entries => {
        const width = entries[entries.length - 1].contentRect.width;
        if (Math.abs(width - bitcoinAddressStubWidth) < 0.5) return;
        bitcoinAddressStubWidth = width;
        adjustBitcoinAddressDisplay();
    }).observe(bitcoinAddressStub);
} else {
    window.addEventListener('resize', adjustBitcoinAddressDisplay);
}

// ===== Living scoreboard =====
// A fresh visit plays the standings like a scoreboard lighting up: podium
// years count up to their totals, then the preview rows settle in canonical
// rank order as the board scrolls into view. A press or key finishes everything at
// once, so motion never stands between the visitor and a click. Restored,
// linked, and reduced-motion visits stay still.
(function () {
    const main = document.querySelector('main.homepage-main');
    if (!main) return;
    const root = document.documentElement;
    const reduce = matchMedia('(prefers-reduced-motion: reduce)');
    const motionChanges = window.matchMedia(reduce.media);
    const navigation = performance.getEntriesByType('navigation')[0];
    const query = new URLSearchParams(location.search);
    let cancelled = reduce.matches
        || !!location.hash
        || (navigation && navigation.type === 'back_forward')
        || ['athlete', 'filters', 'search', 'view', 'group', 'sort'].some(key => query.has(key))
        || document.visibilityState === 'hidden'
        || !Element.prototype.animate;
    const allowBoardTransition = !cancelled;

    const easeOut = t => 1 - Math.pow(1 - t, 3);
    const running = new Set();
    // These scores have already been on screen. Hydration must never rewind
    // a published result to zero to play a count-up.
    const counted = new WeakSet(main.querySelectorAll(
        '.podium[data-server-rendered] .podium-score .age-reduction, tbody[data-server-rendered] .age-reduction-td .age-reduction'));
    const settleAnimations = [];
    const cleanup = [];
    const board = main.querySelector('#athleteLeaderboard');
    const canRun = () => !cancelled && !reduce.matches && !document.hidden && !location.hash;

    function parseYears(text) {
        const match = /\d+(?:\.\d+)?/.exec(text);
        if (!match) return null;
        const value = parseFloat(match[0]);
        if (!(value > 0)) return null;
        return {
            value,
            decimals: (match[0].split('.')[1] || '').length,
            before: text.slice(0, match.index),
            after: text.slice(match.index + match[0].length)
        };
    }

    // Counts one figure up. The clock starts on the first frame that actually
    // paints, so a busy main thread cannot swallow the count; a card replaced
    // during hydration continues from the value its predecessor showed.
    const shown = new Map();
    function countUp(element, delay, duration, key) {
        if (!canRun() || counted.has(element) || !CSS.supports('content', 'attr(data-home-count) / ""')) return;
        counted.add(element);
        const finalText = element.textContent;
        const parsed = parseYears(finalText);
        if (!parsed) return;
        const from = key && shown.has(key) ? Math.min(shown.get(key), parsed.value) : 0;
        if (key && shown.has(key)) delay = 0;
        let start = null;
        let frameId = 0;
        let timer = 0;
        let textObserver;
        const track = {};
        const write = value => {
            if (key) shown.set(key, value);
            element.dataset.homeCount = parsed.before + value.toFixed(parsed.decimals) + parsed.after;
        };
        const stop = () => {
            running.delete(track);
            cancelAnimationFrame(frameId);
            clearTimeout(timer);
            textObserver?.disconnect();
            delete element.dataset.homeCount;
            element.style.removeProperty('--home-count-color');
            element.classList.remove('is-counting');
        };
        track.finish = () => {
            stop();
            if (key) shown.set(key, parsed.value);
            const host = element.closest('.podium-item, tr');
            if (canRun() && host && element.isConnected && element.textContent === finalText) host.classList.add('is-landed');
        };
        running.add(track);
        textObserver = new MutationObserver(() => {
            if (element.textContent !== finalText) stop();
        });
        textObserver.observe(element, { childList: true, characterData: true, subtree: true });
        element.style.setProperty('--home-count-color', element.style.getPropertyValue('--home-count-color') || getComputedStyle(element).color);
        element.classList.add('is-counting');
        const frame = now => {
            if (!running.has(track)) return;
            // Someone else (a ranking refresh) rewrote the figure: theirs wins.
            if (!canRun() || !element.isConnected || element.textContent !== finalText) { stop(); return; }
            if (start === null) start = now;
            const progress = Math.min(1, Math.max(0, (now - start - delay) / duration));
            write(from + (parsed.value - from) * easeOut(progress));
            if (progress >= 1) track.finish(); else frameId = requestAnimationFrame(frame);
        };
        write(from);
        frameId = requestAnimationFrame(frame);
        // Frames pause in background tabs; the figure must still end correct.
        timer = setTimeout(() => { if (running.has(track)) track.finish(); }, delay + duration + 2500);
    }

    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') finishAll(); });

    function finishAll() {
        cancelled = true;
        main.classList.remove('home-scoreboard-live');
        cleanup.splice(0).forEach(stop => stop());
        [...running].forEach(track => track.finish());
        settleAnimations.splice(0).forEach(animation => animation.cancel());
        board?.classList.remove('home-board-settling');
        main.querySelectorAll('.is-landed').forEach(element => element.classList.remove('is-landed'));
    }

    const realRows = () => [...main.querySelectorAll('#athleteLeaderboard tbody tr')]
        .filter(row => !row.matches('.tier-separator, .no-results, .leaderboard-skeleton-row') && row.getClientRects().length);

    // Fade rows in canonical order without moving their hitboxes. Cancelling
    // on pointer-down must not move a link away before pointer-up can click it.
    function settleBoard() {
        if (!canRun()) return false;
        const rows = realRows().slice(0, 12);
        if (rows.length < 3) return false;
        const easing = getComputedStyle(root).getPropertyValue('--lwc-ease-standard').trim() || 'cubic-bezier(0.2, 0, 0, 1)';
        const board = main.querySelector('#athleteLeaderboard');
        board.classList.add('home-board-settling');
        try { rows.forEach((row, index) => {
            const delay = index * 45;
            const animation = row.animate([
                { opacity: 0.65 },
                { opacity: 1 }
            ], { duration: 560, delay, easing, fill: 'backwards' });
            animation.id = 'home-board-settle';
            settleAnimations.push(animation);
            const figure = row.querySelector('.age-reduction-td .age-reduction');
            if (figure) countUp(figure, delay + 140, 640);
        }); } catch (_) { finishAll(); return true; }
        Promise.all(settleAnimations.map(animation => animation.finished.catch(() => {})))
            .then(() => board.classList.remove('home-board-settling'));
        return true;
    }

    if (!cancelled) {
        main.classList.add('home-scoreboard-live');
        const podiumDelay = { first: 120, second: 240, third: 360 };
        const countPodium = () => main.querySelectorAll('.podium-item:not(.podium-skeleton-item)').forEach(item => {
            const figure = item.querySelector('.podium-score .age-reduction');
            const place = ['first', 'second', 'third'].find(name => item.classList.contains(name)) || 'third';
            const identity = item.querySelector('a.athlete-name')?.getAttribute('href');
            if (figure) countUp(figure, podiumDelay[place], 1100, identity ? `${identity}:${figure.textContent}` : null);
        });
        countPodium();
        // Wait for the actual leaderboard-ready signal, not a hydration timer.
        let boardCheck = () => {};
        const podium = main.querySelector('.podium');
        if (podium) {
            const podiumObserver = new MutationObserver(() => { if (canRun()) countPodium(); });
            podiumObserver.observe(podium, { childList: true });
            cleanup.push(() => podiumObserver.disconnect());
        }

        const board = main.querySelector('#athleteLeaderboard');
        if (board && 'IntersectionObserver' in window) {
            let boardDone = false;
            const stopWatching = () => { boardDone = true; boardObserver.disconnect(); rowObserver.disconnect(); };
            const boardObserver = new IntersectionObserver(entries => {
                if (!canRun() || boardDone || document.getElementById('leaderboardStatus')?.textContent !== 'Leaderboard loaded.'
                    || !entries.some(entry => entry.isIntersecting)) return;
                if (settleBoard()) stopWatching();
            }, { threshold: 0.2 });
            boardCheck = () => { if (!canRun() || boardDone) return; boardObserver.unobserve(board); boardObserver.observe(board); };
            // Rows may arrive while the board is already on screen.
            const rowObserver = new MutationObserver(() => boardCheck());
            boardObserver.observe(board);
            rowObserver.observe(board, { childList: true, subtree: true });
            const status = document.getElementById('leaderboardStatus');
            if (status) rowObserver.observe(status, { childList: true, subtree: true });
            cleanup.push(stopWatching);
        }

        ['pointerdown', 'keydown', 'focusin', 'hashchange', 'popstate', 'pagehide'].forEach(name => {
            window.addEventListener(name, finishAll, { capture: true, passive: true });
            cleanup.push(() => window.removeEventListener(name, finishAll, true));
        });
        motionChanges.addEventListener('change', finishAll);
        cleanup.push(() => motionChanges.removeEventListener('change', finishAll));
    }

    // The board carries over to the full leaderboard: it stays on screen and
    // grows into its place on the next page instead of cutting away.
    window.addEventListener('pageswap', event => {
        finishAll();
        const url = event.activation && event.activation.entry && event.activation.entry.url;
        if (!allowBoardTransition || reduce.matches || location.hash || event.activation?.navigationType === 'traverse'
            || !event.viewTransition || !url) return;
        const destination = new URL(url);
        if (destination.origin !== location.origin || destination.search || destination.hash || !/^\/leaderboard\/?$/i.test(destination.pathname)) return;
        const named = [];
        [['#athleteLeaderboard', 'lwc-board']].forEach(([selector, name]) => {
            const element = main.querySelector(selector);
            const box = element && element.getBoundingClientRect();
            if (!box || box.bottom < 0 || box.top > innerHeight) return;
            element.style.viewTransitionName = name;
            named.push(element);
        });
        const clearNames = () => named.forEach(element => { element.style.viewTransitionName = ''; });
        event.viewTransition.finished.then(clearNames, clearNames);
    });
})();

// Move the board only when a filter actually changes podium visibility.
(function () {
    const main = document.querySelector('main.homepage-main');
    const podium = main?.querySelector('.podium');
    const controls = main?.querySelector('.leaderboard-controls');
    if (!podium || !controls) return;
    const reduced = matchMedia('(prefers-reduced-motion: reduce)');
    let boardMotion = [];
    let stageMotion = [];

    function settleStage() {
        stageMotion.forEach(animation => animation.cancel());
        stageMotion = [];
        podium.classList.remove('podium--leaving');
        podium.style.removeProperty('width');
        podium.inert = false;
    }

    function settle() {
        boardMotion.forEach(animation => animation.cancel());
        boardMotion = [];
        settleStage();
    }
    reduced.addEventListener('change', () => { if (reduced.matches) settle(); });
    window.addEventListener('pagehide', settle);

    function step(show, items, poses, style) {
        const ease = style.getPropertyValue(show ? '--lwc-ease-enter' : '--lwc-ease-exit').trim() || 'ease';
        const down = { transform: 'translateY(28px)', opacity: 0 };
        const up = { transform: 'none', opacity: 1 };
        const animations = items.map((item, index) => {
            const place = item.classList.contains('first') ? 2 : item.classList.contains('second') ? 1 : 0;
            return item.animate([poses?.[index] || (show ? down : up), show ? up : down], {
                duration: show ? 360 : 220, delay: show ? 80 + place * 70 : (2 - place) * 40, easing: ease, fill: 'both'
            });
        });
        animations.push(podium.animate([
            { opacity: poses?.at(-1).opacity ?? (show ? 0 : 1) }, { opacity: show ? 1 : 0 }
        ], { duration: show ? 240 : 300, easing: ease, fill: 'both' }));
        stageMotion = animations;
        Promise.all(animations.map(a => a.finished)).then(() => {
            if (stageMotion === animations) settleStage();
        }, () => {});
    }

    // Only siblings crossing the viewport need a compositor animation.
    function glide(offset, style) {
        const layers = [];
        for (let node = podium; node !== main; node = node.parentElement) {
            for (let next = node.nextElementSibling; next; next = next.nextElementSibling) {
                if (next.matches('script, link, style, template, noscript')) continue;
                const box = next.getBoundingClientRect();
                if (box.height && Math.min(box.top, box.top + offset) < innerHeight
                    && Math.max(box.bottom, box.bottom + offset) > 0 && getComputedStyle(next).position !== 'fixed') layers.push(next);
            }
        }
        const timing = { duration: 340, easing: style.getPropertyValue('--lwc-ease-standard').trim() || 'ease' };
        const animations = layers.map(element => element.animate([
            { translate: `0 ${offset}px` }, { translate: '0 0' }
        ], timing));
        boardMotion = animations;
        Promise.all(animations.map(a => a.finished)).then(() => {
            if (boardMotion === animations) boardMotion = [];
        }, () => {});
    }

    window.setHomepagePodiumVisible = (show, fromControls) => {
        const display = show ? 'flex' : 'none';
        if (!fromControls || !podium.animate) {
            if (boardMotion.length || stageMotion.length) settle();
            podium.style.display = display;
            return false;
        }
        if ((podium.style.display !== 'none') === show) return boardMotion.length > 0;

        // Read the painted position before canceling an interrupted glide.
        const before = controls.getBoundingClientRect().top;
        const scrolled = scrollY > 0;
        const stage = show ? null : podium.getBoundingClientRect();
        const items = Array.from(podium.querySelectorAll('.podium-item'));
        const poses = stageMotion.length ? [...items, podium].map(element => {
            const style = getComputedStyle(element);
            return { transform: style.transform, opacity: style.opacity };
        }) : null;
        settle();
        podium.style.display = display;
        const after = controls.getBoundingClientRect().top;
        let offset = before - after;
        if (scrolled && Math.abs(offset) >= 1) {
            const start = scrollY;
            window.scrollBy({ top: -offset, behavior: 'instant' });
            offset += scrollY - start;
        }
        if (Math.abs(offset) < 1 || reduced.matches) return false;

        if (!show && stage.bottom > 0) {
            // Keep the outgoing stage at its static position. Its inline display
            // still records the selection, even while the last athlete steps down.
            podium.style.width = `${stage.width}px`;
            podium.inert = true;
            podium.classList.add('podium--leaving');
        }
        const style = getComputedStyle(document.documentElement);
        glide(offset, style);
        if (show || podium.classList.contains('podium--leaving')) step(show, items, poses, style);
        return boardMotion.length > 0;
    };
})();

// A container query swaps the Hall of fame table and cards, including
// when text is enlarged. Only follow a link blurred by that swap.
document.getElementById('hall-of-fame')?.addEventListener('focusout', event => {
    const link = event.target;
    if (event.relatedTarget || !(link instanceof HTMLAnchorElement) || link.getClientRects().length) return;
    const archive = event.currentTarget;
    requestAnimationFrame(() => {
        if (document.activeElement !== document.body) return;
        const match = [...archive.querySelectorAll('a')].find(a => a.href === link.href && a.getClientRects().length);
        match?.focus();
    });
});

// The Hall of fame keeps its names and scores in the page. The faces join from
// the athletes the board already loads; without them the metal rings stand.
(function () {
    const faces = document.querySelectorAll('.archive-face[data-champion]');
    if (!faces.length || typeof window.getSharedAthletes !== 'function') return;
    window.getSharedAthletes().then(athletes => {
        const bySlug = new Map(athletes.map(athlete => [String(athlete.AthleteSlug || '').replace(/_/g, '-'), athlete]));
        faces.forEach(face => {
            const athlete = bySlug.get(face.dataset.champion);
            const portrait = athlete?.ProfilePicThumb || athlete?.ProfilePicLeaderboardThumb;
            if (!portrait || face.firstChild) return;
            const image = new Image(56, 56);
            image.alt = '';
            image.loading = 'lazy';
            image.decoding = 'async';
            image.dataset.lwcImageRole = 'athlete';
            image.addEventListener('error', () => image.remove(), { once: true });
            image.src = portrait;
            face.append(image);
        });
    }).catch(() => { /* The board reports a failed load itself. */ });
})();

// Phone disclosures share the same answers as the wide ledger. Keep the
// reader's choices on this history entry, including when Back reloads it.
(function () {
    const grid = document.querySelector('.homepage-faq-grid');
    if (!grid || typeof window.matchMedia !== 'function') return;
    const phone = window.matchMedia('(max-width: 600px)');
    const saved = window.lwcReadingState?.restored?.lwcHomepageFaq;
    const expanded = new Set(saved?.open ?? [0]);

    grid.querySelectorAll('.homepage-faq-item').forEach((item, index) => {
        const question = item.querySelector('h3');
        const answer = item.querySelector('.homepage-faq-answer');
        const toggle = document.createElement('button');
        question.id = `homepage-faq-question-${index + 1}`;
        question.tabIndex = -1;
        answer.id = `homepage-faq-answer-${index + 1}`;
        toggle.type = 'button';
        toggle.className = 'homepage-faq-toggle';
        toggle.setAttribute('aria-controls', answer.id);
        toggle.setAttribute('aria-labelledby', question.id);
        question.after(toggle);

        const render = (animate = false) => {
            const open = !phone.matches || expanded.has(index);
            item.classList.toggle('has-toggled', animate);
            item.classList.toggle('is-open', open);
            toggle.hidden = !phone.matches;
            toggle.setAttribute('aria-expanded', String(open));
            if (open) answer.removeAttribute('hidden');
            else answer.setAttribute('hidden', 'until-found');
        };
        toggle.addEventListener('click', () => {
            if (expanded.has(index)) {
                if (answer.contains(document.activeElement)) toggle.focus({ preventScroll: true });
                expanded.delete(index);
            } else expanded.add(index);
            render(true);
        });
        answer.addEventListener('beforematch', () => {
            expanded.add(index);
            render();
        });
        phone.addEventListener('change', () => {
            if (!phone.matches && document.activeElement === toggle) question.focus({ preventScroll: true });
            if (phone.matches && answer.contains(document.activeElement)) expanded.add(index);
            render();
            if (phone.matches && document.activeElement === question) toggle.focus({ preventScroll: true });
        });
        if (!saved && location.hash === '#' + answer.id) expanded.add(index);
        if (saved?.focus && [...answer.querySelectorAll('a')].some(a => a.getAttribute('href') === saved.focus)) {
            expanded.add(index);
        }
        render();
    });

    const links = [...document.querySelectorAll('#hall-of-fame a, #faq a')];
    window.lwcReadingState?.capture('lwcHomepageFaq', () => {
        const focus = links.includes(document.activeElement) ? document.activeElement.getAttribute('href') : null;
        return { open: [...expanded], focus };
    });
    if (!saved?.focus || document.activeElement !== document.body) return;
    const link = links.find(a => a.getAttribute('href') === saved.focus && a.getClientRects().length);
    if (!link) return;
    link.focus({ preventScroll: true });

    // Firefox and WebKit can blur the link when they scroll back to #faq.
    // Restore it only if the reader hasn't already taken control.
    if (!location.hash || document.readyState === 'complete') return;
    const pending = new AbortController();
    const cancel = () => pending.abort();
    for (const type of ['wheel', 'touchstart', 'pointerdown', 'keydown', 'focusin', 'hashchange', 'pagehide']) {
        window.addEventListener(type, cancel, { capture: true, passive: true, signal: pending.signal });
    }
    window.addEventListener('pageshow', () => {
        cancel();
        if (document.activeElement === document.body) link.focus({ preventScroll: true });
    }, { once: true, signal: pending.signal });
})();
