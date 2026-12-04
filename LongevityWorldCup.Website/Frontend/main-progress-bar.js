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

// The journey remembers which station this tab last showed. Arriving one station on,
// the route first shows the station just left, then advances once the page has arrived.
var MAIN_PROGRESS_JOURNEY_KEY = 'lwc-journey-stage';
var mainProgressRenderedStage = 0;
var mainProgressStationFraction = null;
var mainProgressPendingAdvance = 0;
var mainProgressRevealTransition = null;
var mainProgressAdvanceCleanup = 0;

// The arriving page's own route transition; the advance waits for it to finish.
window.addEventListener('pagereveal', function (event) {
    mainProgressRevealTransition = event.viewTransition || null;
});

window.addEventListener('pageshow', function (event) {
    if (event.persisted && mainProgressRenderedStage) writeMainProgressJourneyStage(mainProgressRenderedStage);
});

function readMainProgressJourneyStage() {
    try {
        var stored = parseInt(window.sessionStorage.getItem(MAIN_PROGRESS_JOURNEY_KEY), 10);
        return stored >= 1 && stored <= 3 ? stored : 0;
    } catch (error) {
        return 0;
    }
}

function writeMainProgressJourneyStage(stage) {
    try {
        window.sessionStorage.setItem(MAIN_PROGRESS_JOURNEY_KEY, String(stage));
    } catch (error) {
        // Storage is optional: without it the route simply shows where you are.
    }
}

function prefersReducedMainProgressMotion() {
    return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
}

function isMainProgressReload() {
    try {
        if (window.navigation && window.navigation.activation) return window.navigation.activation.navigationType === 'reload';
        var entry = performance.getEntriesByType && performance.getEntriesByType('navigation')[0];
        return !!entry && entry.type === 'reload';
    } catch (error) {
        return false;
    }
}

function cameFromMainProgressTestStation() {
    try {
        var from = window.navigation && window.navigation.activation && window.navigation.activation.from
            ? window.navigation.activation.from.url
            : document.referrer;
        if (!from) return false;
        var url = new URL(from);
        return url.origin === window.location.origin && /^\/(?:join|play)(?:\/menu(?:\.html)?)?\/?$/i.test(url.pathname);
    } catch (error) {
        return false;
    }
}

// The station to show first on arrival, or 0 to show the current one at once.
function mainProgressArrivalStage(currentStage) {
    if (currentStage < 2 || isMainProgressReload() || prefersReducedMainProgressMotion()) return 0;
    var stored = readMainProgressJourneyStage();
    if (stored === currentStage) return 0;
    if (stored && stored < currentStage) return currentStage - 1;
    return currentStage === 2 && cameFromMainProgressTestStation() ? 1 : 0;
}

function renderMainProgressStages(stages, shownStage, currentStage) {
    var container = document.getElementById('mainProgressBar');
    if (container) container.classList.add('is-drawn');
    stages.forEach(function (s, index) {
        var stage = index + 1;
        s.classList.toggle('completed', stage < shownStage);
        s.classList.toggle('active', stage === shownStage);
        // Assistive technology hears where you are, not the arrival's first frame.
        if (stage === currentStage) s.setAttribute('aria-current', 'step');
        else s.removeAttribute('aria-current');

        if (stage < shownStage) s.style.setProperty('--journey-progress', '1');
        else if (stage > shownStage) s.style.removeProperty('--journey-progress');
    });
}

function applyMainProgressStationProgress() {
    var value = String(mainProgressStationFraction === null ? 0 : mainProgressStationFraction);
    var stickyRow = document.getElementById('site-sticky-progress');
    if (stickyRow) stickyRow.style.setProperty('--journey-progress', value);
    if (mainProgressPendingAdvance) return;
    var active = document.querySelector('#mainProgressBar .stage.active');
    if (active) active.style.setProperty('--journey-progress', value);
}

// How far the current station's own steps have come, from 0 to 1. The station's halo and
// the sticky row's pill fill to match.
function setMainProgressStationProgress(fraction) {
    var value = Number(fraction);
    if (!isFinite(value)) return;
    mainProgressStationFraction = Math.max(0, Math.min(1, value));
    applyMainProgressStationProgress();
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

// Lets later changes move, without replaying the page's first state on every visit.
function settleMainProgressContainer(container) {
    if (!container || container.classList.contains('is-live')) return;
    afterMainProgressFirstFrame(function () {
        container.classList.add('is-live');
    });
}

// Runs once the arriving page has finished its route transition, if it had one.
function whenMainProgressPageArrived(callback) {
    var called = false;
    function run() {
        if (called) return;
        called = true;
        callback();
    }

    function waitFor(promises) {
        Promise.all(promises).then(run, run);
        window.setTimeout(run, 1500);
    }

    function check() {
        var transition = mainProgressRevealTransition || document.activeViewTransition;
        if (transition && transition.finished) {
            waitFor([transition.finished]);
            return;
        }
        var running = typeof document.getAnimations === 'function'
            ? document.getAnimations().filter(function (animation) {
                return animation.effect && /^::view-transition/.test(animation.effect.pseudoElement || '');
            })
            : [];
        if (running.length === 0) {
            run();
            return;
        }
        waitFor(running.map(function (animation) {
            return animation.finished.catch(function () { });
        }));
    }

    // The first frame is drawn after the reveal, so its transition is known by then.
    afterMainProgressFirstFrame(check);
}

function advanceMainProgress() {
    var currentStage = mainProgressPendingAdvance;
    var container = document.getElementById('mainProgressBar');
    var stages = container ? container.querySelectorAll('.stage') : [];
    if (!currentStage || stages.length < currentStage) {
        mainProgressPendingAdvance = 0;
        return;
    }

    container.classList.add('is-live', 'is-advancing');
    stages[currentStage - 2].classList.add('just-done');
    stages[currentStage - 1].classList.add('just-active');
    renderMainProgressStages(stages, currentStage, currentStage);
    mainProgressPendingAdvance = 0;
    applyMainProgressStationProgress();

    window.clearTimeout(mainProgressAdvanceCleanup);
    mainProgressAdvanceCleanup = window.setTimeout(function () {
        container.classList.remove('is-advancing');
        stages.forEach(function (s) {
            s.classList.remove('just-done', 'just-active');
        });
    }, 1400);
}

// Function to update main progress bar and sticky row based on the current stage
function updateMainProgress(currentStage) {
    var progressFill = document.getElementById('progressFill');
    var container = document.getElementById('mainProgressBar');
    var stages = document.querySelectorAll('.progress-container .stage');

    if (stages.length === 0) return;

    if (currentStage !== mainProgressRenderedStage) {
        var arrivalStage = mainProgressRenderedStage ? 0 : mainProgressArrivalStage(currentStage);
        mainProgressRenderedStage = currentStage;
        writeMainProgressJourneyStage(currentStage);

        if (arrivalStage) {
            // The station just left, ringed full, as the page arrives.
            mainProgressPendingAdvance = currentStage;
            renderMainProgressStages(stages, arrivalStage, currentStage);
            stages[arrivalStage - 1].style.setProperty('--journey-progress', '1');
            whenMainProgressPageArrived(advanceMainProgress);
        } else {
            mainProgressPendingAdvance = 0;
            if (container) container.classList.remove('is-advancing');
            renderMainProgressStages(stages, currentStage, currentStage);
            settleMainProgressContainer(container);
        }
    }
    applyMainProgressStationProgress();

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
