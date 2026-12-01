// The application's one track (partials/main-progress-bar.html): where the athlete
// is, which steps are behind them, and the runner that moves between the two. The
// place is kept for this tab, so the next page carries on from the last one.
window.LwcJourney = (function () {
    var MEMORY_KEY = 'lwcJourneyPlace:v1';
    var JOURNEY_PATHS = /^\/(?:pheno-age|bortz-age|apply)(?:\/|$)/i;
    var root = document.documentElement;
    var track = document.getElementById('mainProgressBar');
    var lane = track.querySelector('.stages');
    var stages = Array.from(lane.querySelectorAll(':scope > .stage'));
    var legs = stages.map(function (stage) {
        return Array.from(stage.querySelectorAll('.journey-step'));
    });
    var pageStage = Number(document.body.dataset.journeyStage);
    var place = { stage: pageStage, step: 1, progress: 0.5 };
    var entryProgress = 0;
    var isShown = true;
    // True once the page's first view is up; until then nothing moves.
    var isReady = false;
    // The place the runner was last seen at, held until then.
    var waitsAt = null;
    var reducedMotion = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : { matches: false };
    var moveFrame = 0;

    function isSamePlace(a, b) {
        return a.stage === b.stage && a.step === b.step && Math.abs(a.progress - b.progress) < 0.001;
    }

    function isPlace(value) {
        var leg = value && legs[value.stage - 1];
        return !!leg && value.step >= 1 && value.step <= leg.length && value.progress >= 0 && value.progress <= 1;
    }

    function readPlace() {
        try {
            var saved = JSON.parse(sessionStorage.getItem(MEMORY_KEY));
            return isPlace(saved) ? saved : null;
        } catch {
            return null;
        }
    }

    function savePlace() {
        if (!isReady || !isShown) return;
        try {
            sessionStorage.setItem(MEMORY_KEY, JSON.stringify(place));
        } catch { /* Storage may be unavailable. */ }
    }

    // Only a move between the journey's own pages carries the runner over.
    function arrivesFromJourney() {
        try {
            var navigation = performance.getEntriesByType('navigation')[0];
            if (navigation && navigation.type === 'back_forward') return true;
            var from = new URL(document.referrer);
            return from.origin === location.origin && JOURNEY_PATHS.test(from.pathname);
        } catch {
            return false;
        }
    }

    function measure() {
        if (!lane.offsetWidth) return false;
        var origin = lane.getBoundingClientRect();
        var segments = legs.flat();
        var boxes = segments.map(function (segment) { return segment.getBoundingClientRect(); });
        segments.forEach(function (segment, index) {
            segment.journeyX = boxes[index].left - origin.left;
            segment.journeyWidth = Math.max(1, boxes[index].width);
            segment.style.setProperty('--journey-step-x', segment.journeyX.toFixed(2));
            segment.style.setProperty('--journey-step-width', segment.journeyWidth.toFixed(2));
        });
        return true;
    }

    function putRunner(target, animate) {
        var segment = legs[target.stage - 1][target.step - 1];
        if (!isShown || !segment.journeyWidth) return;
        lane.classList.toggle('is-moving', animate);
        lane.style.setProperty('--journey-x', (segment.journeyX + segment.journeyWidth * target.progress).toFixed(2));
    }

    function moveRunner(animate) {
        cancelAnimationFrame(moveFrame);
        if (!animate || reducedMotion.matches) {
            putRunner(waitsAt || place, false);
            return;
        }
        // It leaves once the step it runs to has been painted, so that work cannot swallow the run.
        moveFrame = requestAnimationFrame(function () {
            moveFrame = requestAnimationFrame(function () { putRunner(place, true); });
        });
    }

    function setCurrent(element, isCurrent) {
        if (isCurrent) element.setAttribute('aria-current', 'step');
        else element.removeAttribute('aria-current');
    }

    function render(animate) {
        stages.forEach(function (stage, index) {
            var isPassed = index < place.stage - 1;
            var isCurrent = index === place.stage - 1;
            stage.classList.toggle('completed', isPassed);
            stage.classList.toggle('active', isCurrent);
            setCurrent(stage, isCurrent);

            // Only the current leg's steps are announced.
            stage.querySelector('.stage-leg').setAttribute('aria-hidden', isCurrent ? 'false' : 'true');
            legs[index].forEach(function (segment, stepIndex) {
                var isStep = isCurrent && stepIndex === place.step - 1;
                segment.classList.toggle('completed', isPassed || (isCurrent && stepIndex < place.step - 1));
                segment.classList.toggle('active', isStep);
                setCurrent(segment, isStep);
            });
        });
        moveRunner(animate);
        savePlace();
    }

    function go(next) {
        if (isSamePlace(next, place)) return;
        place = next;
        render(isReady);
    }

    function leaveFrom(previous) {
        waitsAt = null;
        if (!previous || isSamePlace(previous, place)) {
            moveRunner(false);
            return;
        }
        putRunner(previous, false);
        moveRunner(true);
        stages[place.stage - 2].classList.toggle('is-passed', place.stage > previous.stage);
    }

    function becomeReady() {
        isReady = true;
        leaveFrom(waitsAt);
        savePlace();
    }

    function watchInitialView() {
        if (!root.hasAttribute('data-initial-view')) {
            becomeReady();
            return;
        }
        var observer = new MutationObserver(function () {
            if (root.hasAttribute('data-initial-view')) return;
            observer.disconnect();
            becomeReady();
        });
        observer.observe(root, { attributes: true, attributeFilter: ['data-initial-view'] });
    }

    function hide() {
        isShown = false;
        track.hidden = true;
        root.classList.remove('journey-track-shown');
    }

    // The calculator's two steps are also its step buttons.
    if (pageStage === 2) {
        legs[1].forEach(function (segment, index) {
            segment.setAttribute('role', 'button');
            segment.setAttribute('aria-label', 'Go to Step ' + (index + 1));
            segment.tabIndex = 0;
        });
    }

    // Updating a result is not part of the journey.
    if (window.LwcBioageFlow && window.LwcBioageFlow.isUpdateMode(location.search)) {
        hide();
    } else {
        root.classList.add('journey-track-shown');
        if (arrivesFromJourney()) waitsAt = readPlace();
        measure();
    }
    render(false);
    watchInitialView();

    if (typeof ResizeObserver === 'function') {
        // Fonts and viewport changes move the segments; the runner stays on its spot.
        var resizeObserver = new ResizeObserver(function () {
            if (measure()) moveRunner(false);
        });
        stages.forEach(function (stage) { resizeObserver.observe(stage); });
    }

    window.addEventListener('pageshow', function (event) {
        if (!event.persisted || !isShown || !isReady) return;
        leaveFrom(readPlace());
        savePlace();
    });

    return {
        hide: hide,
        setStage: function (stage) {
            if (stage !== place.stage) go({ stage: stage, step: 1, progress: 0.5 });
        },
        setApplicationStep: function (step) {
            go({ stage: 3, step: step, progress: 0.5 });
        },
        setCalculatorStep: function (step) {
            legs[1].forEach(function (segment, index) {
                var isOn = index === step - 1;
                segment.classList.toggle('lwc-dot--on', isOn);
                segment.setAttribute('aria-disabled', isOn ? 'true' : 'false');
                segment.tabIndex = isOn ? -1 : 0;
            });
            go({ stage: 2, step: step, progress: step === 1 ? 0.5 : entryProgress });
        },
        setEntryProgress: function (progress) {
            entryProgress = progress;
            if (place.stage === 2 && place.step === 2) go({ stage: 2, step: 2, progress: progress });
        }
    };
})();

function hideMainProgress() {
    window.LwcJourney.hide();
}

function updateMainProgress(currentStage) {
    window.LwcJourney.setStage(currentStage);
}

function updateSubProgress(currentSubStage) {
    window.LwcJourney.setApplicationStep(currentSubStage);
}
