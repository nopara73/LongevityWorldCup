// Move the one live progress indicator before the first paint. The compact
// header keeps its label and all existing progress/animation semantics.
if (document.body.classList.contains('lab-entry') && new URLSearchParams(location.search).get('update') === '1') {
    document.body.classList.remove('entry-journey', 'lab-entry');
}
if (document.body.classList.contains('entry-journey')) {
    document.getElementById('lwc-site-header')?.append(document.getElementById('mainProgressBar'));
}

var MAIN_PROGRESS_STAGE_LABELS = ['Test', 'Calculate', 'Submit'];

function setMainProgressAccessibility(container, hidden) {
    if (!container) return;

    container.setAttribute('aria-hidden', hidden ? 'true' : 'false');
    container.toggleAttribute('inert', hidden);
}

(function () {
    var isStickyProgressInitialized = false;

    function initializeStickyProgress() {
        if (isStickyProgressInitialized) return;

        var stickyProgressContentGap = 12;

        setTimeout(function () {
            if (document.body && document.body.classList.contains('play-flow-route')) return;

            // Scroll to the content under the progress bar so it sits just below the sticky header + progress bar (no overscroll)
            var stickyHeader = document.getElementById('site-sticky-header');
            var stickyProgress = document.getElementById('site-sticky-progress');
            var mainProgressBar = document.getElementById('mainProgressBar');
            var mainProgressStyle = mainProgressBar && window.getComputedStyle(mainProgressBar);
            var isMainProgressVisible = mainProgressBar
                && mainProgressStyle.display !== 'none'
                && mainProgressStyle.visibility !== 'hidden'
                && mainProgressBar.offsetHeight > 0;
            if (!isMainProgressVisible) return;

            var contentStart = stickyProgress && stickyProgress.nextElementSibling;
            if (contentStart && contentStart.tagName === 'SCRIPT') contentStart = contentStart.nextElementSibling;
            if (contentStart) {
                var headerHeight = (stickyHeader && stickyHeader.offsetHeight) || 52;
                var progressHeight = 44; /* #site-sticky-progress when visible */
                var topOffset = headerHeight + progressHeight + stickyProgressContentGap;
                var contentTop = contentStart.getBoundingClientRect().top + (window.scrollY || window.pageYOffset);
                var targetScroll = contentTop - topOffset;
                window.scrollTo({ top: Math.max(0, targetScroll), behavior: 'smooth' });
            }
        }, 500);

        // Sticky progress: show only when it would completely cover the in-page progress bar (not the main site header)
        if (!document.getElementById('site-sticky-progress')) return;
        isStickyProgressInitialized = true;

        var progressBarStickyHeight = 44; /* #site-sticky-progress when visible */
        var stickyVisibilityFrame = 0;

        function updateStickyVisibility() {
            var mainProgressBar = document.getElementById('mainProgressBar');
            var stickyHeader = document.getElementById('site-sticky-header');
            var stickyProgress = document.getElementById('site-sticky-progress');
            if (!stickyProgress) return;

            if (!mainProgressBar || mainProgressBar.offsetHeight === 0) {
                stickyProgress.classList.remove('visible');
                stickyProgress.setAttribute('aria-hidden', 'true');
                stickyProgress.style.top = '';
                setMainProgressAccessibility(mainProgressBar, true);
                document.documentElement.classList.remove('sticky-progress-visible');
                document.documentElement.style.scrollPaddingTop = '';
                return;
            }

            var scrollY = window.scrollY || window.pageYOffset;
            var lwcHeight = (stickyHeader && stickyHeader.offsetHeight) || 52;
            var combinedStickyBottom = lwcHeight + progressBarStickyHeight;
            var progressBarBottomDoc = mainProgressBar && mainProgressBar.offsetHeight
                ? mainProgressBar.getBoundingClientRect().bottom + scrollY
                : 1e9;
            var threshold = mainProgressBar && mainProgressBar.offsetHeight
                ? Math.max(0, progressBarBottomDoc - combinedStickyBottom)
                : 1e9;
            if (document.body.classList.contains('entry-journey')) {
                threshold = document.getElementById('lwc-site-header')?.offsetHeight || Infinity;
            }
            if (scrollY >= threshold) {
                stickyProgress.classList.add('visible');
                stickyProgress.setAttribute('aria-hidden', 'false');
                setMainProgressAccessibility(mainProgressBar, true);
                document.documentElement.classList.add('sticky-progress-visible');
                // Flush under LWC bar: no gap
                if (stickyHeader) {
                    stickyProgress.style.top = stickyHeader.offsetHeight + 'px';
                    document.documentElement.style.scrollPaddingTop = (stickyHeader.offsetHeight + stickyProgress.offsetHeight + stickyProgressContentGap) + 'px';
                }
            } else {
                stickyProgress.classList.remove('visible');
                stickyProgress.setAttribute('aria-hidden', 'true');
                setMainProgressAccessibility(mainProgressBar, false);
                document.documentElement.classList.remove('sticky-progress-visible');
                document.documentElement.style.scrollPaddingTop = '';
                stickyProgress.style.top = '';
            }
        }

        function scheduleStickyVisibilityUpdate() {
            if (stickyVisibilityFrame) return;

            stickyVisibilityFrame = window.requestAnimationFrame(function () {
                stickyVisibilityFrame = 0;
                updateStickyVisibility();
            });
        }

        window.LwcStickyProgress = {
            refresh: updateStickyVisibility
        };

        window.addEventListener('scroll', scheduleStickyVisibilityUpdate, { passive: true });
        window.addEventListener('resize', scheduleStickyVisibilityUpdate);
        updateStickyVisibility();
    }

    initializeStickyProgress();
    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initializeStickyProgress, { once: true });
    }
})();

// Hides the entire progress‐bar container
function hideMainProgress() {
    var container = document.getElementById('mainProgressBar');
    var stickyProgress = document.getElementById('site-sticky-progress');
    if (container) {
        container.style.display = 'none';
        setMainProgressAccessibility(container, true);
    }
    if (stickyProgress) {
        stickyProgress.classList.remove('visible');
        stickyProgress.setAttribute('aria-hidden', 'true');
        stickyProgress.style.top = '';
    }
    document.documentElement.classList.remove('sticky-progress-visible');
    document.documentElement.style.scrollPaddingTop = '';
}

var mainProgressRenderedStage = 0;

// Only a new navigation from the preceding journey page draws an incoming leg.
function arrivedFromPreviousMainProgressStage(currentStage) {
    if (!document.referrer || window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) return false;
    var navigation = window.performance?.getEntriesByType?.('navigation')[0];
    var activation = window.navigation?.activation;
    if ((navigation && navigation.type !== 'navigate')
        || activation?.navigationType === 'traverse' || activation?.navigationType === 'reload') return false;

    var from = new URL(document.referrer);
    if (from.origin !== location.origin) return false;
    if (currentStage === 2) return /^\/(?:join|play)\/?$/i.test(from.pathname);
    return currentStage === 3 && /^\/(?:pheno-age|bortz-age)\/?$/i.test(from.pathname);
}

// The current station and its sticky counterpart use the same progress value.
function setMainProgressStationProgress(fraction) {
    var value = Number(fraction);
    if (!Number.isFinite(value)) return;
    var progress = String(Math.max(0, Math.min(1, value)));
    var active = document.querySelector('#mainProgressBar .stage.active');
    var sticky = document.getElementById('site-sticky-progress');
    if (active) active.style.setProperty('--journey-progress', progress);
    if (sticky) sticky.style.setProperty('--journey-progress', progress);
}

// Runs once the page is parsed and its first frame is drawn.
function afterMainProgressFirstFrame(callback) {
    function frames() {
        if (typeof window.requestAnimationFrame !== 'function') {
            window.setTimeout(callback, 0);
            return;
        }
        window.requestAnimationFrame(function () {
            window.requestAnimationFrame(callback);
        });
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', frames, { once: true });
    else frames();
}

// Draw the actual destination immediately. Only its incoming connector travels.
function updateMainProgress(currentStage) {
    var container = document.getElementById('mainProgressBar');
    var stages = container?.querySelectorAll('.stage');
    if (!stages?.length || currentStage === mainProgressRenderedStage) return;
    mainProgressRenderedStage = currentStage;

    stages.forEach(function (station, index) {
        var stage = index + 1;
        station.classList.toggle('completed', stage < currentStage);
        station.classList.toggle('active', stage === currentStage);
        if (stage === currentStage) station.setAttribute('aria-current', 'step');
        else station.removeAttribute('aria-current');
    });
    container.classList.add('is-drawn');
    if (currentStage === 2) setMainProgressStationProgress(0.5);

    if (arrivedFromPreviousMainProgressStage(currentStage)) {
        var previous = stages[currentStage - 2];
        previous.classList.add('journey-arrival');
        window.addEventListener('pagehide', function () {
            previous.classList.remove('journey-arrival');
        }, { once: true });
    }
    afterMainProgressFirstFrame(function () { container.classList.add('is-live'); });

    var progressFill = document.getElementById('progressFill');
    // Progress fill (kept for any code that may rely on it; bar is hidden)
    var mainProgressPercentage = ((currentStage - 1) / (stages.length - 1)) * 100;
    if (progressFill) progressFill.style.width = mainProgressPercentage + '%';

    // Update sticky progress row: label + dot states
    var stickyLabel = document.getElementById('stickyStageLabel');
    var stickyDots = document.querySelectorAll('#site-sticky-progress .sticky-dot');
    var stickyRow = document.getElementById('site-sticky-progress');

    if (stickyLabel && stickyRow && currentStage >= 1 && currentStage <= 3) {
        var label = MAIN_PROGRESS_STAGE_LABELS[currentStage - 1];
        stickyLabel.textContent = label;
        stickyRow.setAttribute('aria-label', 'Current step: ' + label);
    }

    if (stickyDots && stickyDots.length === 3) {
        stickyDots.forEach(function (dot, index) {
            var i = index + 1;
            dot.classList.remove('completed', 'active');
            if (i < currentStage) dot.classList.add('completed');
            else if (i === currentStage) dot.classList.add('active');
        });
    }
}

// A page names its station on <body data-journey-stage>, so the route is drawn right
// from the first frame instead of after the page's own scripts run.
(function () {
    var declaredStage = document.body ? parseInt(document.body.getAttribute('data-journey-stage'), 10) : 0;
    if (declaredStage >= 1 && declaredStage <= 3) updateMainProgress(declaredStage);
})();

// The calculators' station: half done on the personal step, then the biomarker panel fills
// the other half as values are entered, and a shown result completes it.
(function () {
    function initializeCalculatorStation() {
        var form = document.querySelector('form.bioageform');
        var stepTwoDot = document.getElementById('lwcDot2');
        var result = document.querySelector('#phenoAgeResult, #bortzAgeResult');
        if (!form || !stepTwoDot) return;

        var frame = 0;
        function measure() {
            frame = 0;
            if (result && result.classList.contains('show')) {
                setMainProgressStationProgress(1);
                return;
            }
            if (!stepTwoDot.classList.contains('lwc-dot--on')) {
                setMainProgressStationProgress(0.5);
                return;
            }
            var entry = form.classList.contains('bioage-biomarker-entry-ready')
                ? parseFloat(form.style.getPropertyValue('--bioage-entry-progress')) / 100
                : 1;
            setMainProgressStationProgress(0.5 + 0.5 * (isFinite(entry) ? entry : 0));
        }

        function schedule() {
            if (frame) return;
            frame = typeof window.requestAnimationFrame === 'function'
                ? window.requestAnimationFrame(measure)
                : window.setTimeout(measure, 0);
        }

        measure();
        if (typeof window.MutationObserver !== 'function') return;
        var observer = new MutationObserver(schedule);
        observer.observe(form, { attributes: true, attributeFilter: ['style', 'class'] });
        observer.observe(stepTwoDot, { attributes: true, attributeFilter: ['class'] });
        if (result) observer.observe(result, { attributes: true, attributeFilter: ['class'] });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initializeCalculatorStation, { once: true });
    } else {
        initializeCalculatorStation();
    }
})();
