const guessMyAgeAssets = document.currentScript.dataset;
/* === Guess-My-Age bindings for the new widget === */
const gmaRange = document.getElementById('gmaRange');
const gmaBubble = document.getElementById('gmaBubble');
const gmaNumber = gmaBubble.querySelector('output');
const gmaEntry = document.getElementById('gmaEntry');
const gmaEntryError = document.getElementById('gmaEntryError');
let gmaDial;
let gmaDialHand;
const gmaCard = document.querySelector('.gma-card');
const gmaSliderWrap = gmaCard.querySelector('.gma-slider-wrap');

const heading = gmaCard.querySelector('.gma-heading');
const chronoHeading = gmaCard.querySelector('.chrono-age-heading');
function setGmaChronoHeadingVisible(visible) {
    chronoHeading.style.display = visible ? 'inline-block' : 'none';
    const saved = chronoHeading.querySelector('template[data-gma-result-heading]');
    if (visible) {
        if (saved) saved.replaceWith(saved.content);
    } else if (!saved) {
        const template = document.createElement('template');
        template.setAttribute('data-gma-result-heading', '');
        template.content.append(...chronoHeading.childNodes);
        chronoHeading.append(template);
    }
}
const gmaStatus = document.getElementById('gmaStatus');

const modalContent = document.querySelector('#detailsModal .modal-content');
const gmaProfileLabel = modalContent.closest('#detailsModal').getAttribute('aria-labelledby');
const gmaActions = gmaCard.querySelector('.gma-actions');
const gmaSubmitBtn = gmaActions.querySelector('.gma-btn--primary');
const gmaPayoffRegion = document.getElementById('gmaPayoffRegion');
const GMA_RESULT_PRELUDE_MS = 1980;
const GMA_MAX_TRAVEL_MS = 7000;
const GMA_EXACT_JACKPOT_MS = 15000;
const GMA_EXACT_OUTRO_MS = 900;
const GMA_EXACT_WAVE_COUNT = 30;
const GMA_EXACT_CONFETTI_CAP = 2200;
const GMA_EXACT_TIME_ICON_CAP = 420;
const GMA_EXACT_CANVAS_PIXEL_CAP = 3000000;
const GMA_EXACT_WAVE_DELAYS_MS = Object.freeze([
    0, 1300, 2400, 3350, 4200,
    4950, 5620, 6230, 6790, 7300, 7770, 8210, 8620,
    9000, 9360, 9700, 10020, 10320, 10600, 10870, 11120, 11360, 11590, 11810,
    12020, 12220, 12410, 12590, 12760, 13000
]);
const GMA_TROLL_REDIRECT_MS = 2000;
const GMA_TROLL_RECOVERY_MS = 2000;
let gmaWasGuessMode = modalContent.classList.contains('guess-mode');
let gmaWasAvailable = !modalContent.classList.contains('is-loading');
let gmaObservedAthleteSlug = modalContent.dataset.athleteSlug || '';
let gmaObservedProfileImageId = modalContent.dataset.profileImageId || '';
let gmaPresentationGeneration = 0;
let cancelCurrentGmaReveal = null;
let gmaExitTimer = 0;
let gmaExactJackpotController = null;
let gmaTrollController = null;
let gmaPortraitGlide = null;
const gmaMotionEphemera = new Map();
let gmaSparkController = null;
let gmaBannerController = null;
let gmaMiss = null;
let gmaTicket = null;

// Prefetch while the player looks at the portrait. Keep the ticket in this
// page only, independent of the retry ID for a possibly completed submission.
function getGmaTicket(athleteName, profileImageId) {
    const query = new URLSearchParams({ athleteName, profileImageId }).toString();
    if (gmaTicket?.query === query && Date.now() < gmaTicket.refreshAt) return gmaTicket.pending;
    const request = { query, refreshAt: Date.now() + 270000 };
    request.pending = (async () => {
        const controller = typeof AbortController === 'undefined' ? null : new AbortController();
        const timer = setTimeout(() => controller?.abort(), 5000);
        try {
            const reply = await fetch(`/api/Guess/ticket?${query}`, {
                method: 'POST', redirect: 'error', signal: controller?.signal
            });
            if (reply.ok) return (await reply.json()).ticket;
        } catch {
            // A transient failure while opening the game can be retried on submit.
        } finally {
            clearTimeout(timer);
        }
        if (gmaTicket === request) gmaTicket = null;
        return null;
    })();
    gmaTicket = request;
    return request.pending;
}

function cancelGmaPortraitGlide() {
    gmaPortraitGlide?.cancel();
    gmaPortraitGlide = null;
}

function cancelGmaPresentation() {
    gmaPresentationGeneration += 1;
    gmaMiss?.cancel();
    gmaMiss = null;
    cancelGmaExactJackpot();
    cancelGmaTrollTakeover();

    const cancelReveal = cancelCurrentGmaReveal;
    cancelCurrentGmaReveal = null;
    if (cancelReveal) cancelReveal();

    if (gmaExitTimer) {
        window.clearTimeout(gmaExitTimer);
        gmaExitTimer = 0;
    }
}

function beginGmaPresentation(athleteSlug, profileImageId) {
    cancelGmaPresentation();
    if (prefersReducedGmaMotion()) modalContent.classList.add('gma-motion-stopped');
    return {
        athleteSlug,
        profileImageId,
        generation: gmaPresentationGeneration
    };
}

function isCurrentGmaPresentation(presentation) {
    const modal = modalContent.closest('#detailsModal');
    return presentation.generation === gmaPresentationGeneration
        && modalContent.classList.contains('guess-mode')
        && !modalContent.classList.contains('is-loading')
        && modal?.style.display !== 'none'
        && !modal?.classList.contains('fade-out')
        && modalContent.dataset.athleteSlug === presentation.athleteSlug
        && modalContent.dataset.profileImageId === presentation.profileImageId;
}

// whenever the modal’s class list changes, if we just opened “guess-mode”,
// remove any lingering hide classes so buttons reappear
const resetObserver = new MutationObserver(mutations => {
    const isGuessMode = modalContent.classList.contains('guess-mode');
    const athleteSlug = modalContent.dataset.athleteSlug || '';
    const profileImageId = modalContent.dataset.profileImageId || '';
    const modal = modalContent.closest('#detailsModal');
    const isClosing = modal?.classList.contains('fade-out') || modal?.style.display === 'none';
    const isUnavailable = modalContent.classList.contains('is-loading') || isClosing;
    if (isUnavailable) {
        cancelGmaPresentation();
        clearGmaEphemera();
        document.getElementById('gmaGap')?.remove();
        document.getElementById('gmaRealBubble')?.remove();
        delete gmaCard.dataset.gmaReaction;
        gmaCard.classList.remove('is-submitting', 'is-revealing', 'celebrate-exact', 'celebrate-better', 'gma-done');
        gmaCard.style.removeProperty('--gma-exit-height');
        chronoHeading.classList.remove('is-revealing');
        // The modal's close callback uses result-ready to finish leaving guess mode.
        // Keep that marker through its fade; a directly hidden result can finish now.
        if (!modal?.classList.contains('fade-out') && modalContent.classList.contains('gma-result-ready')) {
            if (modal?.style.display === 'none') modalContent.classList.remove('guess-mode', 'gma-fast');
            modalContent.classList.remove('gma-result-ready');
        }
        if (modalContent.classList.contains('gma-motion-stopped')) modalContent.classList.remove('gma-motion-stopped');
    }
    if (isGuessMode || isUnavailable
        || athleteSlug !== gmaObservedAthleteSlug || profileImageId !== gmaObservedProfileImageId) {
        cancelGmaPortraitGlide();
        cancelGmaProfileHandoff();
    }
    const guessModeWasAbsentDuringBatch = mutations.some(mutation =>
        mutation.target === modalContent && mutation.attributeName === 'class'
        && !String(mutation.oldValue || '').split(/\s+/).includes('guess-mode'));
    const openedOrChangedAthlete = isGuessMode && !isUnavailable
        && (!gmaWasGuessMode
            || !gmaWasAvailable
            || athleteSlug !== gmaObservedAthleteSlug
            || profileImageId !== gmaObservedProfileImageId
            || guessModeWasAbsentDuringBatch);

    if (gmaWasGuessMode && (openedOrChangedAthlete || !isGuessMode || isUnavailable)) {
        // Reattach the editor to release its native undo history. Clearing the
        // value alone lets Redo bring a previous round's guess back.
        gmaComposition = null;
        resetGmaEntryHistory();
        document.removeEventListener('beforeinput', keepGmaHistoryInGame);
        window.visualViewport?.removeEventListener('resize', fitGmaViewport);
        sizeGmaDialog(null);
    }

    if (openedOrChangedAthlete) {
        if (athleteSlug && profileImageId) void getGmaTicket(athleteSlug, profileImageId);
        document.addEventListener('beforeinput', keepGmaHistoryInGame);
        window.visualViewport?.addEventListener('resize', fitGmaViewport);
        sizeGmaDialog(window.visualViewport);
        // A hidden heading still names a dialog when referenced by aria-labelledby.
        modal.setAttribute('aria-labelledby', heading.id);
        cancelGmaPresentation();
        setGuessMyAgeParam(true);
        // hide the chrono prompt again
        setGmaChronoHeadingVisible(false);
        // restore the original prompt
        heading.style.display = '';
        chronoHeading.classList.remove('is-revealing');
        gmaStatus.hidden = true;
        gmaStatus.classList.remove('gma-status--semantic');
        gmaStatus.textContent = '';
        gmaCard.removeAttribute('aria-busy');
        gmaActions.classList.remove('gma-actions-hide');
        gmaActions.inert = false;
        modalContent.classList.remove('gma-result-ready');
        modalContent.classList.remove('gma-motion-stopped');
        gmaCard.classList.remove('gma-done');
        gmaCard.style.removeProperty('--gma-exit-height');
        gmaCard.classList.remove('is-submitting', 'is-revealing', 'gma-controls-ready');
        gmaCard.addEventListener('keydown', showGmaControls, { once: true });
        gmaCard.addEventListener('pointerdown', showGmaControls, { once: true });

        const oldRealBubble = document.getElementById('gmaRealBubble');
        if (oldRealBubble) oldRealBubble.remove();
        document.getElementById('gmaGap')?.remove();
        delete gmaCard.dataset.gmaReaction;
        modalContent.classList.remove('gma-handoff');

        gmaThumbTap = null;
        gmaRange.value = gmaRange.defaultValue;
        gmaRange.disabled = false;
        gmaRange.style.pointerEvents = '';
        setGmaRangeResultState(false);
        syncRange();
        focusGmaControl(gmaRange);

        gmaCard.classList.remove('celebrate-exact', 'celebrate-better');
        clearGmaEphemera();
    } else if (!isGuessMode && gmaWasGuessMode) {
        modal.setAttribute('aria-labelledby', gmaProfileLabel);
        cancelGmaPresentation();
        clearGmaEphemera();
        modalContent.classList.remove('gma-motion-stopped');
        setGuessMyAgeParam(false);
    }

    gmaWasGuessMode = isGuessMode;
    gmaWasAvailable = !isUnavailable;
    gmaObservedAthleteSlug = athleteSlug;
    gmaObservedProfileImageId = profileImageId;
});

resetObserver.observe(modalContent, { attributes: true, attributeOldValue: true });
resetObserver.observe(modalContent.closest('#detailsModal'), {
    attributes: true, attributeFilter: ['class', 'style']
});

// Cached hydration can enter and leave loading in one task, including when the
// same athlete reopens. The observer only sees the final identity/classes, so
// retire the previous game before any new profile content is installed.
modalContent.closest('#detailsModal').addEventListener('athlete-dialog-loading', () => {
    cancelGmaPresentation();
    cancelGmaPortraitGlide();
    cancelGmaProfileHandoff();
    clearGmaEphemera();
    gmaWasAvailable = false;
});

function gmaRangeFraction(age) {
    const min = +gmaRange.min;
    const max = +gmaRange.max;
    return max === min ? 0 : (clampGmaAge(age) - min) / (max - min);
}

function mountGmaDial() {
    if (gmaDial || !modalContent.classList.contains('guess-mode')) return;
    gmaDial = document.createElement('span');
    gmaDial.className = 'gma-dial';
    gmaDial.setAttribute('aria-hidden', 'true');
    gmaDialHand = document.createElement('span');
    gmaDialHand.className = 'gma-dial-hand';
    gmaDialHand.addEventListener('animationend', () => gmaDialHand.classList.remove('is-clicking'));
    gmaDial.append(gmaDialHand);
    document.getElementById('modalProfilePic').after(gmaDial);
}

function gmaEntryAge() {
    return /^\d{0,3}$/.test(gmaEntry.value) ? Number(gmaEntry.value) : NaN;
}

let gmaEntryHasHistory = false;
let gmaCorrection = null;
function resetGmaEntryHistory() {
    gmaEntryHasHistory = false;
    gmaCorrection = null;
    gmaBubble.append(gmaEntry);
}

function syncRange(source) {
    if (!source) mountGmaDial();
    // Zero parks the thumb before the first year. Never let a range input
    // silently clamp a typed, out-of-range number to a submittable age.
    const typing = source === gmaEntry;
    if (typing) {
        gmaEntryHasHistory = true;
        const age = gmaEntryAge();
        gmaRange.value = age >= 1 && age <= +gmaRange.max ? String(age) : '0';
    }
    const value = gmaRange.valueAsNumber;
    const previous = Number(gmaBubble.dataset.age);
    if (!typing) {
        const text = value ? String(value) : '';
        // A slider change supersedes the editor's Undo steps. Otherwise Redo
        // can append stale digits to the new age. Reset only once per drag.
        if (gmaEntryHasHistory && text !== gmaEntry.value) resetGmaEntryHistory();
        gmaEntry.value = text;
    }
    const invalid = !value && !!gmaEntry.value;
    gmaEntryError.hidden = !invalid;
    if (invalid) fitGmaStatus();
    gmaEntry.setAttribute('aria-invalid', String(invalid));
    gmaRange.setAttribute('aria-valuetext', value ? value + (value === 1 ? ' year' : ' years') : 'No age selected');
    gmaSubmitBtn.disabled = !value;
    gmaSliderWrap.classList.toggle('gma-empty', !value);
    gmaSliderWrap.style.setProperty('--gma-frac', gmaRangeFraction(value));
    gmaDial?.style.setProperty('--gma-years', value);
    if (gmaDialHand) gmaDialHand.hidden = !value;
    gmaRange.dataset.visualAge = String(value);
    gmaBubble.dataset.age = String(value);
    gmaNumber.value = /^\d{1,3}$/.test(gmaEntry.value) ? gmaEntry.value : '?';

    if (!source || !value) {
        // The reveal can leave explicit positions behind. A fresh round follows the native thumb again.
        gmaRange.style.removeProperty('--gma-frac');
        gmaCard.style.removeProperty('--gma-stack-room');
        gmaBubble.classList.remove('gma-bubble-inactive', 'gma-bubble-settled', 'gma-bubble-beside');
        gmaBubble.style.removeProperty('left');
        gmaBubble.style.removeProperty('top');
        delete gmaBubble.dataset.tone;
        gmaBubble.classList.remove('gma-roll-up', 'gma-roll-down');
        gmaDialHand?.classList.remove('is-clicking');
        return;
    }
    if (!typing) rollGmaBubble(previous, value);
}

function rollGmaBubble(previous, value) {
    if (value === previous || prefersReducedGmaMotion()) return;
    gmaBubble.classList.toggle('gma-roll-up', value > previous);
    gmaBubble.classList.toggle('gma-roll-down', value < previous);
    if (Math.floor(value / 10) !== Math.floor(previous / 10)) gmaDialHand?.classList.add('is-clicking');
}

gmaBubble.addEventListener('animationend', event => {
    if (event.animationName === 'gma-roll-up' || event.animationName === 'gma-roll-down')
        gmaBubble.classList.remove(event.animationName);
});

function setGmaRangeResultState(isResult) {
    gmaTouchEdit = null;
    gmaEntry.disabled = isResult;
    if (isResult) {
        gmaRange.setAttribute('aria-hidden', 'true');
        gmaRange.inert = true;
        return;
    }

    gmaRange.removeAttribute('aria-hidden');
    gmaRange.inert = false;
}

// Keep the normal entrance until the player starts using the controls.
function showGmaControls() {
    gmaCard.classList.add('gma-controls-ready');
}

function isGmaMagnified() {
    return window.visualViewport?.scale > 1;
}

// A phone keyboard can leave the layout viewport at full height. Size the
// existing dialog scroller to the visible area so its focus observer can help.
function sizeGmaDialog(view) {
    const shortened = view && view.scale <= 1 && view.height < innerHeight - 1;
    modalContent.classList.toggle('gma-keyboard', !!shortened);
    modalContent.style.setProperty('--gma-view-height', shortened ? `${Math.floor(view.height)}px` : '');
    modalContent.style.setProperty('--gma-view-top', shortened ? `${view.offsetTop}px` : '');
}

function fitGmaViewport(event) {
    sizeGmaDialog(window.visualViewport);
    fitGmaStatus(event);
}

// A pinch changes the visible width without changing the card's layout viewport.
function fitGmaStatus(event) {
    const invalid = !gmaEntryError.hidden;
    if (!invalid && (gmaStatus.hidden || gmaStatus.classList.contains('gma-status--semantic'))) return;
    const magnified = isGmaMagnified();
    gmaCard.classList.toggle('gma-magnified', magnified);
    if (magnified) gmaCard.style.setProperty('--gma-view-width', `${Math.floor(window.visualViewport.width)}px`);
    else gmaCard.style.removeProperty('--gma-view-width');
    // The message can move without resizing the card. Leave ordinary panning alone.
    const focused = document.activeElement;
    if (event && (focused === gmaStatus || focused === gmaSubmitBtn || (invalid && focused === gmaEntry)))
        requestAnimationFrame(keepGmaFocusInView);
}

function revealGmaControl(control) {
    // Normally only the dialog scrolls. With pinch zoom the browser must also
    // pan its visual viewport, and the slider may be much wider than that view.
    const magnified = isGmaMagnified();
    const options = {
        block: 'nearest',
        inline: 'nearest',
        behavior: 'instant',
        container: magnified ? 'all' : 'nearest'
    };
    if (magnified && control === gmaSubmitBtn && !gmaStatus.hidden) gmaStatus.scrollIntoView(options);
    if (magnified && control === gmaEntry && !gmaEntryError.hidden) gmaEntryError.scrollIntoView(options);
    // A button can span a whole row. Show its label when its edges cannot both fit.
    if (magnified && (control === gmaEntry || gmaActions.contains(control))
        && control.offsetWidth > window.visualViewport.width) options.inline = 'center';
    if (magnified && control === gmaRange) {
        const view = window.visualViewport;
        if (control.offsetTop + control.offsetHeight > view.height) {
            // The whole bubble and thumb won't fit. Anchor the digits to the
            // stationary track so the bubble's roll cannot move them off screen.
            gmaNumber.scrollIntoView({ ...options, inline: 'center' });
            control.style.scrollMargin = `${control.offsetTop - gmaNumber.offsetTop}px ${gmaNumber.offsetWidth / 2}px 0`;
            control.scrollIntoView({ ...options, block: 'start' });
            control.style.removeProperty('scroll-margin');
        } else {
            control.scrollIntoView({ ...options, block: 'center' });
            if (gmaBubble.offsetWidth > view.width) gmaNumber.scrollIntoView({ ...options, inline: 'center' });
            else gmaBubble.scrollIntoView(options);
        }
    } else control.scrollIntoView(options);
}

function focusGmaControl(control) {
    if (control === gmaStatus || control === gmaSubmitBtn) fitGmaStatus();
    control.focus({ preventScroll: true });
    revealGmaControl(control);
}

// A shorter viewport can shrink the dialog and text zoom can grow the card.
// Keep the current control in reach without refocusing or selecting its text.
function keepGmaFocusInView() {
    const control = document.activeElement;
    if (gmaCard.classList.contains('gma-done') || !modalContent.classList.contains('guess-mode')) return;
    if (!modalContent.classList.contains('gma-result-ready')) {
        if (gmaCard.contains(control)) revealGmaControl(control);
        return;
    }

    // Scrolling to Close alone can hide both ages on short or zoomed screens.
    // The ruler stays still during the answer's bounce. Leave room for the pin.
    const answer = gmaSliderWrap.querySelector('#gmaRealBubble.is-settled');
    if (!answer || control?.id !== 'closeAthleteDetailsModal') return;
    const bottom = gmaSliderWrap.getBoundingClientRect().top + answer.offsetHeight + 16;
    const overflow = bottom + modalContent.scrollTop - modalContent.getBoundingClientRect().bottom;
    answer.classList.toggle('gma-needs-scroll', overflow > 0);
    modalContent.scrollTo({ top: Math.max(0, Math.ceil(overflow)), behavior: 'instant' });
}

// Keep native range dragging and keyboard navigation. A stationary thumb
// tap opens the same numeric editor as tapping the bubble.
const GMA_TAP_SLOP_PX = 10;
let gmaThumbTap = null;
let gmaTouchEdit = null;

// Follow keyboard focus and the moving number after native editing, never a drag.
let gmaFocusFrame = 0;
function followGmaZoomedFocus(event) {
    const control = event.target;
    if (gmaTouchEdit || event.isComposing || !isGmaMagnified() || !control.matches(':focus-visible')) return;
    // A key and the resulting input can arrive in the same frame.
    if (gmaFocusFrame) cancelAnimationFrame(gmaFocusFrame);
    gmaFocusFrame = requestAnimationFrame(() => {
        gmaFocusFrame = 0;
        if (!gmaTouchEdit && document.activeElement === control) keepGmaFocusInView();
    });
}
gmaCard.addEventListener('focusin', followGmaZoomedFocus);
gmaCard.addEventListener('input', followGmaZoomedFocus);
// Some keyboards send their last input while composition is still active.
gmaCard.addEventListener('compositionend', followGmaZoomedFocus);

// A quick key press can reveal the number while the dialog is still moving.
// Its entrance transform changes the visible bounds without firing a resize.
modalContent.addEventListener('animationend', event => {
    if (event.animationName !== 'athlete-frame-in' && event.animationName !== 'gma-game-enter') return;
    if (!gmaTouchEdit && isGmaMagnified() && gmaCard.querySelector(':focus-visible')) keepGmaFocusInView();
});

// Native sliders can change on first contact, before the browser recognizes
// a scroll or a second finger. Keep the original entry, even if invalid.
function cancelGmaTouchEdit() {
    gmaThumbTap = null;
    if (!gmaTouchEdit || gmaTouchEdit.cancelled) return;
    gmaTouchEdit.cancelled = true;
    gmaEntry.value = gmaTouchEdit.entry;
    syncRange(gmaEntry);
}

// On wide screens a second contact can land on the dialog backdrop.
modalContent.closest('#detailsModal').addEventListener('touchstart', event => {
    if (event.target === gmaRange && (!gmaTouchEdit || event.touches.length === 1)) {
        gmaTouchEdit = { entry: gmaEntry.value, age: gmaRange.value };
    }
    if (gmaTouchEdit && event.touches.length > 1) cancelGmaTouchEdit();
}, { passive: true });

function endGmaTouchEdit(event) {
    if (event.type === 'touchcancel') cancelGmaTouchEdit();
    if (Array.from(event.touches).some(touch => touch.target === gmaRange)) return;
    const edit = gmaTouchEdit;
    gmaTouchEdit = null;
    // A thumb can fit at the screen edge while a digit falls outside it.
    // Reveal the number only after the player finishes a real change.
    if (edit && !edit.cancelled && edit.age !== gmaRange.value && isGmaMagnified()
        && document.activeElement === gmaRange) {
        const label = gmaBubble.offsetWidth > window.visualViewport.width ? gmaNumber : gmaBubble;
        label.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
    }
}
gmaRange.addEventListener('touchend', endGmaTouchEdit);
gmaRange.addEventListener('touchcancel', endGmaTouchEdit);

gmaRange.addEventListener('pointerdown', event => {
    if (!event.isPrimary || event.button !== 0) return;
    gmaThumbTap = { id: event.pointerId, x: event.clientX, y: event.clientY };
    gmaRange.focus({ preventScroll: true });
});
gmaRange.addEventListener('input', () => {
    gmaThumbTap = null;
    // The remaining finger can still generate native input after cancellation.
    if (gmaTouchEdit?.cancelled) {
        gmaRange.value = gmaTouchEdit.age;
        return;
    }
    syncRange(gmaRange);
});
// Dragging against an endpoint can leave the value unchanged and fire no input.
gmaRange.addEventListener('pointermove', event => {
    const tap = gmaThumbTap;
    if (tap && event.pointerId === tap.id && Math.hypot(event.clientX - tap.x, event.clientY - tap.y) > GMA_TAP_SLOP_PX)
        gmaThumbTap = null;
});
gmaRange.addEventListener('pointercancel', cancelGmaTouchEdit);
gmaRange.addEventListener('pointerup', event => {
    if (event.pointerId === gmaThumbTap?.id) focusGmaControl(gmaEntry);
    gmaThumbTap = null;
});

function normalizeGmaDigits(text) {
    // Accept spacing and direction marks around an age, never between digits.
    const digits = text.match(/^[\s\p{Bidi_Control}]*(\p{Decimal_Number}{1,3})[\s\p{Bidi_Control}]*$/u)?.[1];
    // Decimal digits are encoded in ordered sets of ten. Adjacent sets (such
    // as mathematical digits) share a run. Don't convert other numbers like ½.
    return digits?.replace(/\p{Decimal_Number}/gu, digit => {
        if (/\d/.test(digit)) return digit;
        const code = digit.codePointAt(0);
        let first = code;
        while (/\p{Decimal_Number}/u.test(String.fromCodePoint(first - 1))) first--;
        return String((code - first) % 10);
    });
}

function insertGmaDigits(digits, replace) {
    if (replace) gmaEntry.select();
    // A native text insertion preserves undo and advances the caret even
    // when the first digit matches the selected guess.
    try {
        if (document.activeElement === gmaEntry && document.execCommand('insertText', false, digits)) return;
    } catch { /* Use the input's editing API when the command isn't supported. */ }
    gmaEntry.setRangeText(digits, gmaEntry.selectionStart, gmaEntry.selectionEnd, 'end');
    syncRange(gmaEntry);
}

// Undo can target a field behind the dialog or a disabled entry mid-reveal.
// Listen during the round because beforeinput fires on the history target.
function keepGmaHistoryInGame(event) {
    if (event.inputType !== 'historyUndo' && event.inputType !== 'historyRedo') return;
    if (event.target === gmaEntry && !gmaEntry.disabled) return;
    const focus = document.activeElement;
    // Tab can move to the dialog itself while the controls are disabled.
    if (focus === document.body || modalContent.closest('#detailsModal').contains(focus)) event.preventDefault();
}

// The first or last key of a composition may report only keyCode 229.
// Leave candidate selection and confirmation to the input method.
function isGmaCompositionKey(event) {
    return event.isComposing || event.keyCode === 229;
}

function normalizeGmaCorrection(event) {
    const { value, selectionStart, selectionEnd } = gmaEntry;
    const back = event.inputType === 'deleteContentBackward';
    const forward = event.inputType === 'deleteContentForward';
    if ((!back && !forward && !event.data) || !/\P{ASCII}/u.test(value)) return false;
    // A deletion or replacement can turn an invalid entry into localized
    // digits. Convert them as part of this edit so Undo restores the original.
    let left = value.slice(0, selectionStart);
    let right = value.slice(selectionEnd);
    if (selectionStart === selectionEnd) {
        if (back) left = left.replace(/.$/u, '');
        if (forward) right = right.replace(/^./u, '');
    }
    left += event.data || '';
    const raw = left + right;
    if (raw === value || !/^\p{Decimal_Number}{1,3}$/u.test(raw)) return false;
    const digits = normalizeGmaDigits(raw);
    if (digits === raw) return false;
    event.preventDefault();
    insertGmaCorrection(digits, Array.from(left).length);
    return true;
}

function insertGmaCorrection(digits, caret) {
    insertGmaDigits(digits, true);
    // A whole-field replacement leaves Redo's caret at the end.
    gmaEntry.setSelectionRange(caret, caret);
    gmaCorrection = caret < digits.length ? { digits, caret } : null;
}

// Mobile WebKit may collapse the selection after a tap. The first digit
// replaces the old guess unless the player explicitly moved the caret.
let gmaReplaceEntry = false;
gmaEntry.addEventListener('pointerdown', () => { gmaReplaceEntry = false; });
gmaSliderWrap.addEventListener('keydown', event => {
    if (isGmaCompositionKey(event)) return;
    const move = event.key.startsWith('Arrow') || event.key === 'Home' || event.key === 'End';
    // Word and line navigation also moves the caret with Ctrl, Option or Command.
    if (move && event.target === gmaEntry) gmaReplaceEntry = false;
    // Moving the caret or pressing against a slider limit fires no input.
    if (move || (event.target === gmaRange && (event.key === 'PageUp' || event.key === 'PageDown')))
        followGmaZoomedFocus(event);
});
gmaEntry.addEventListener('focus', () => {
    gmaReplaceEntry = !!gmaEntry.value;
    gmaEntry.select();
});
gmaEntry.addEventListener('beforeinput', event => {
    const replace = gmaReplaceEntry;
    gmaReplaceEntry = false;
    if (!event.cancelable || event.isComposing) return;
    if (!replace && normalizeGmaCorrection(event)) return;
    if (!event.data) return;
    const digits = normalizeGmaDigits(event.data);
    if (digits && (replace || digits !== event.data)) {
        // Trimming a fragment can join separate numbers. Leave an invalid
        // edit intact so the player can see and correct the separator.
        const { value, selectionStart, selectionEnd } = gmaEntry;
        if (!replace && !normalizeGmaDigits(value.slice(0, selectionStart) + event.data + value.slice(selectionEnd))) return;
        event.preventDefault();
        insertGmaDigits(digits, replace);
    }
});
let gmaComposition = null;
gmaEntry.addEventListener('compositionstart', () => {
    const { value, selectionStart, selectionEnd } = gmaEntry;
    gmaComposition = { value, start: selectionStart, end: selectionEnd };
});

function replayGmaComposition(prior, text, raw, digits, caret) {
    if (!prior || !text || document.activeElement !== gmaEntry) return;
    const { value, start, end } = prior;
    const left = value.slice(0, start);
    const right = value.slice(end);
    if (left + text + right !== raw) return;

    // Undo only the native IME edit observed in this focused entry. Assigning
    // .value alone leaves stale digits that Redo can append to a later guess.
    if (prior.edited === raw && raw !== value) {
        try { document.execCommand('undo'); } catch { /* Restore the entry below. */ }
    }
    if (gmaEntry.value !== value) gmaEntry.value = value;
    const committed = normalizeGmaDigits(text);
    if (committed && left + committed + right === digits) {
        gmaEntry.setSelectionRange(start, end);
        insertGmaDigits(committed, false);
    } else {
        // Correcting an invalid guess may also normalize the other digits.
        insertGmaCorrection(digits, caret);
    }
}

function readGmaEntry(event) {
    gmaReplaceEntry = false;
    // Editing the value during composition cancels some phone keyboards' input.
    if (event.isComposing) {
        if (gmaComposition && event.isTrusted && event.inputType === 'insertCompositionText' && document.activeElement === gmaEntry)
            gmaComposition.edited = gmaEntry.value;
        gmaSubmitBtn.disabled = true;
        return;
    }
    // Validate the entire edit, including completed IME input. Native maxlength
    // can truncate a pasted age or split a digit before this point.
    const prior = gmaComposition;
    gmaComposition = null;
    const raw = gmaEntry.value;
    if (event.inputType === 'historyRedo' && gmaCorrection?.digits === raw)
        gmaEntry.setSelectionRange(gmaCorrection.caret, gmaCorrection.caret);
    if (event.inputType !== 'historyUndo' && event.inputType !== 'historyRedo') gmaCorrection = null;
    const digits = normalizeGmaDigits(raw);
    // Deleting a digit beside a separator, or replaying that deletion, must
    // leave the separator in place. Backspace in "3 5" should leave "3 ".
    const separator = /^[\s\p{Bidi_Control}]+$/u.test(event.data || '')
        || (/^(delete|history)/.test(event.inputType) && /[\s\p{Bidi_Control}]/u.test(raw));
    if (digits && digits !== raw && !separator) {
        // Replacing the value sends the caret to the end. Restore its place
        // by counting digits, since a single digit can occupy two code units.
        const offset = index => raw.slice(0, index).match(/\p{Decimal_Number}/gu)?.length || 0;
        const { selectionStart, selectionEnd, selectionDirection } = gmaEntry;
        replayGmaComposition(prior, event.data, raw, digits, offset(selectionStart));
        if (gmaEntry.value !== digits) gmaEntry.value = digits;
        gmaEntry.setSelectionRange(offset(selectionStart), offset(selectionEnd), selectionDirection);
    }
    syncRange(gmaEntry);
}
gmaEntry.addEventListener('input', readGmaEntry);
gmaEntry.addEventListener('compositionend', readGmaEntry);
let gmaEnterHeld = false;
modalContent.addEventListener('keyup', event => {
    if (event.key === 'Enter') gmaEnterHeld = false;
});
modalContent.addEventListener('keydown', event => {
    if (isGmaCompositionKey(event)) return;
    const playing = modalContent.classList.contains('guess-mode');
    if (event.key === 'Enter' && !event.repeat) gmaEnterHeld = playing;
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    // Focus can move to Submit or Close before release. Skip also leaves guess mode.
    if (event.key === 'Enter' && event.repeat && (playing || (gmaEnterHeld && event.target.id === 'closeAthleteDetailsModal'))) {
        event.preventDefault();
        return;
    }
    if (!playing || !gmaSliderWrap.contains(event.target)) return;
    if (event.key === 'Enter') {
        event.preventDefault();
        gmaSubmitBtn.click();
    } else if (event.target === gmaRange && /^\p{Decimal_Number}$/u.test(event.key)) {
        event.preventDefault();
        focusGmaControl(gmaEntry);
        gmaReplaceEntry = false;
        insertGmaDigits(normalizeGmaDigits(event.key), true);
    } else if (event.target === gmaEntry && !event.shiftKey && (event.key === 'ArrowUp' || event.key === 'ArrowDown')) {
        event.preventDefault();
        // Invalid input parks the slider at zero. Step from the typed number
        // and only correct an out-of-range guess in the requested direction.
        const age = gmaEntryAge();
        if (!Number.isFinite(age)) return;
        const up = event.key === 'ArrowUp';
        if (gmaEntry.value && (up ? age > +gmaRange.max : age < 1)) return;
        // Keep the step in the same native Undo history as typed digits.
        const previous = gmaRange.valueAsNumber;
        gmaRange.value = String(Math.max(1, age + (up ? 1 : -1)));
        if (gmaEntry.value !== gmaRange.value) insertGmaDigits(gmaRange.value, true);
        gmaEntry.select();
        rollGmaBubble(previous, gmaRange.valueAsNumber);
    }
});
syncRange();   // initialise bubble

function prefersReducedGmaMotion() {
    return modalContent.classList.contains('gma-motion-stopped')
        || (typeof window.matchMedia === 'function'
            && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
}

// A preference change ends the current round's decorative motion. Switching it back
// must not restart an old celebration; the next athlete gets a fresh presentation.
window.matchMedia?.('(prefers-reduced-motion: reduce)').addEventListener('change', event => {
    if (!event.matches) return;
    if (modalContent.classList.contains('guess-mode')) modalContent.classList.add('gma-motion-stopped');
    gmaMiss?.finish();
    cancelGmaMotionEphemera();
    cancelGmaExactJackpot();
    cancelGmaProfileHandoff();
});

function cancelGmaMotionEphemera() {
    gmaSparkController?.cancel();
    for (const cancel of gmaMotionEphemera.values()) cancel();
}

function trackGmaMotionEphemera(element, duration) {
    const remove = event => {
        if (event && event.target !== element) return;
        window.clearTimeout(timer);
        element.removeEventListener('animationend', remove);
        element.remove();
        gmaMotionEphemera.delete(element);
    };
    const timer = window.setTimeout(remove, duration);
    element.addEventListener('animationend', remove);
    gmaMotionEphemera.set(element, remove);
}

function clampGmaAge(age) {
    return Math.min(Math.max(age, +gmaRange.min), +gmaRange.max);
}

function positionGmaRevealBubble(realBubble, age) {
    // The slider bounds the marker's position, but an athlete can be older than its maximum.
    const clampedAge = clampGmaAge(age);
    realBubble.textContent = Math.round(age);
    // Use the thumb's CSS travel for both the fill and the answer. The submitted guess
    // keeps its original fraction on the wrapper throughout the animation.
    const fraction = gmaRangeFraction(clampedAge);
    realBubble.dataset.age = String(clampedAge);
    realBubble.style.setProperty('--gma-frac', fraction);
    gmaRange.value = Math.round(clampedAge);
    gmaRange.dataset.visualAge = String(clampedAge);
    gmaRange.style.setProperty('--gma-frac', fraction);
}

// Only a settled miss needs layout. Measure in local coordinates so the card's
// celebration transform is never applied twice. Read everything before moving either label.
function syncGmaGeometry() {
    const answer = document.getElementById('gmaRealBubble');
    if (!answer || !gmaBubble.classList.contains('gma-bubble-settled')) return;

    const width = gmaRange.offsetWidth;
    if (!width) return;
    const thumb = Number.parseFloat(getComputedStyle(gmaRange).getPropertyValue('--gma-thumb-size')) || 64;
    const origin = gmaRange.offsetLeft + thumb / 2;
    const center = age => origin + gmaRangeFraction(age) * Math.max(0, width - thumb);
    const guessX = center(Number(gmaBubble.dataset.age));
    const answerX = center(Number(answer.dataset.age));
    const answerWidth = answer.offsetWidth;
    const answerHeight = answer.offsetHeight;
    const guessHalf = gmaBubble.offsetWidth / 2;
    const guessHeight = gmaBubble.offsetHeight;
    const cardLeft = -gmaSliderWrap.offsetLeft;
    const cardRight = cardLeft + gmaCard.clientWidth;

    // Allow for the answer's small bounce. If the outline cannot fit on its
    // own side, stack it above the answer at the guess's true ruler position.
    const separation = guessHalf + answerWidth / 2 + Math.max(5, answerWidth * 0.08);
    const distance = Math.abs(guessX - answerX);
    const beside = distance < separation;
    const sideX = answerX + Math.sign(guessX - answerX) * separation;
    const stack = beside && (sideX - guessHalf < cardLeft + 4 || sideX + guessHalf > cardRight - 4);
    const extraRoom = stack ? guessHeight + Math.ceil(answerHeight * 0.22) : 0;
    gmaCard.style.setProperty('--gma-stack-room', `${extraRoom}px`);
    gmaBubble.style.top = `${stack ? -extraRoom : answerHeight - guessHeight}px`;
    gmaBubble.style.left = beside && !stack ? `${sideX}px` : '';
    gmaBubble.classList.toggle('gma-bubble-beside', beside);
}

function showGmaGap(guess, actual, tone) {
    document.getElementById('gmaGap')?.remove();
    if (Math.round(guess) === Math.round(actual)) return;
    const gap = document.createElement('span');
    gap.id = 'gmaGap';
    gap.className = 'gma-gap';
    gap.setAttribute('aria-hidden', 'true');
    // Use the thumb's CSS travel so the line follows both true ages even when a
    // scrollbar changes the available width or the label moves away from its tick.
    const start = gmaRangeFraction(guess);
    const end = gmaRangeFraction(actual);
    gap.style.setProperty('--gma-frac', Math.min(start, end));
    gap.style.setProperty('--gma-distance', Math.abs(end - start));
    gap.dataset.tone = tone;
    gap.dataset.from = guess < actual ? 'left' : 'right';
    gmaSliderWrap.insertBefore(gap, gmaBubble);
    gmaBubble.dataset.tone = tone;
    gmaBubble.classList.add('gma-bubble-settled');
    syncGmaGeometry();
}

// Text zoom and container changes can refit the ruler without resizing the window.
if (typeof ResizeObserver === 'function') {
    const geometryObserver = new ResizeObserver(syncGmaGeometry);
    geometryObserver.observe(gmaSliderWrap);
    geometryObserver.observe(gmaRange);

    const focusObserver = new ResizeObserver(keepGmaFocusInView);
    focusObserver.observe(modalContent);
    focusObserver.observe(gmaCard);

    // A magnified limit can wrap as the text size changes. Reserve its
    // rendered height without measuring the ruler during input.
    const limitObserver = new ResizeObserver(([hint]) => {
        const height = hint.contentRect.height;
        if (height) requestAnimationFrame(() => gmaSliderWrap.style.setProperty('--gma-limit-height', `${height}px`));
    });
    limitObserver.observe(gmaEntryError);
} else {
    window.addEventListener('resize', () => window.requestAnimationFrame(syncGmaGeometry), { passive: true });
}

// If Tab moves focus while the dialog expands and shrinks in one frame,
// ResizeObserver sees its original size and skips the focus check.
window.addEventListener('resize', keepGmaFocusInView);

function startGmaResultPrelude(presentation) {
    heading.style.display = 'none';
    setGmaChronoHeadingVisible(true);
    chronoHeading.classList.remove('is-revealing');
    void chronoHeading.offsetWidth;
    chronoHeading.classList.add('is-revealing');

    const isImmediate = prefersReducedGmaMotion()
        || (typeof window.matchMedia === 'function'
            && window.matchMedia('(max-width: 768px)').matches);
    const duration = isImmediate
        ? 0
        : modalContent.classList.contains('gma-fast')
            ? 300
            : GMA_RESULT_PRELUDE_MS;
    if (duration === 0) return Promise.resolve(isCurrentGmaPresentation(presentation));

    return new Promise(resolve => {
        let preludeTimer = 0;
        let isFinished = false;
        const motionQuery = typeof window.matchMedia === 'function'
            ? window.matchMedia('(prefers-reduced-motion: reduce)')
            : null;

        function clearMotionListener() {
            if (!motionQuery) return;
            if (typeof motionQuery.removeEventListener === 'function') {
                motionQuery.removeEventListener('change', handleMotionChange);
            } else if (typeof motionQuery.removeListener === 'function') {
                motionQuery.removeListener(handleMotionChange);
            }
        }

        function finishPrelude(shouldComplete) {
            if (isFinished) return;
            isFinished = true;
            if (preludeTimer) window.clearTimeout(preludeTimer);
            clearMotionListener();
            if (cancelCurrentGmaReveal === cancelPrelude) cancelCurrentGmaReveal = null;
            resolve(shouldComplete && isCurrentGmaPresentation(presentation));
        }

        function cancelPrelude() {
            finishPrelude(false);
        }

        function handleMotionChange(event) {
            if (event.matches) finishPrelude(true);
        }

        cancelCurrentGmaReveal = cancelPrelude;
        if (motionQuery) {
            if (typeof motionQuery.addEventListener === 'function') {
                motionQuery.addEventListener('change', handleMotionChange);
            } else if (typeof motionQuery.addListener === 'function') {
                motionQuery.addListener(handleMotionChange);
            }
        }
        preludeTimer = window.setTimeout(() => finishPrelude(true), duration);
    });
}

// A miss uses the space vacated by the buttons. Draw in one fixed coordinate
// system so resizing, text zoom and a hundred flying pills cost no layout reads.
function makeGmaMiss(guess, actual) {
    const older = guess > actual;
    const years = Math.min(130, Math.abs(guess - actual));
    const wild = years >= 10;
    const face = older ? (wild ? '😱' : '😳') : (wild ? '😂' : '👀');
    const icon = document.createElement('span');
    icon.className = 'gma-miss-icon';
    icon.setAttribute('aria-hidden', 'true');

    const scene = document.createElement('canvas');
    scene.className = 'gma-miss-scene';
    scene.setAttribute('aria-hidden', 'true');
    scene.width = 1080;
    scene.height = 300;
    const image = new Image();
    const sheet = document.createElement('canvas');
    const context = scene.getContext('2d');
    let frame = 0;
    let started = 0;
    let stopped = prefersReducedGmaMotion();

    function draw(now) {
        if (!started) started = now;
        const t = stopped ? 2 : Math.min(2, (now - started) / 1000);
        context.setTransform(3, 0, 0, 3, 0, 0);
        context.clearRect(0, 0, 360, 100);
        drawGmaMiss(context, sheet, older, wild, years, t);
        if (t < 2) frame = requestAnimationFrame(draw);
        else gmaCard.removeEventListener('pointerdown', finish);
    }

    function finish(event) {
        event?.preventDefault();
        // The preference can already match when play starts, before its change event arrives.
        if (stopped) return;
        stopped = true;
        cancelAnimationFrame(frame);
        if (scene.isConnected) draw(0);
    }

    function play() {
        if (!context) return;
        function start() {
            // Rasterize the vector sheet once, not once per pill on every frame.
            sheet.width = image.naturalWidth;
            sheet.height = image.naturalHeight;
            const tiles = sheet.getContext('2d');
            if (!tiles) return;
            tiles.drawImage(image, 0, 0);
            gmaCard.appendChild(scene);
            if (!stopped) gmaCard.addEventListener('pointerdown', finish);
            draw(performance.now());
        }
        if (image.complete && image.naturalWidth) start();
        else image.onload = start;
    }

    function clearScene() {
        image.onload = null;
        cancelAnimationFrame(frame);
        gmaCard.removeEventListener('pointerdown', finish);
        scene.remove();
    }

    image.src = guessMyAgeAssets.reactions;
    // Load the sheet during the count, but leave the thumb alone until it stops.
    return {
        land() {
            icon.style.setProperty('--gma-frac', gmaRangeFraction(clampGmaAge(actual)));
            icon.textContent = face;
            gmaSliderWrap.appendChild(icon);
        },
        play,
        finish,
        cancel() {
            clearScene();
            icon.remove();
        }
    };
}

function drawGmaMiss(ctx, sheet, older, wild, years, time) {
    // Tiles in gma-reactions.svg are 200px square. Motion ends at two seconds.
    const progress = (start, duration) => Math.min(1, Math.max(0, (time - start) / duration));
    const ease = p => 1 - (1 - p) ** 3;
    const arc = p => Math.sin(Math.PI * p);
    function stamp(tile, x, y, size, angle = 0) {
        if (size <= 0) return;
        ctx.save();
        ctx.translate(x, y);
        ctx.rotate(angle * Math.PI / 180);
        ctx.drawImage(sheet, tile * 200, 0, 200, 200, -size / 2, -size / 2, size, size);
        ctx.restore();
    }

    if (older) {
        const tip = ease(progress(0, .4));
        const fall = ease(progress(.88, .56));
        const x = wild ? 100 - 61 * fall : 143 - 10 * fall;
        stamp(0, x, 45 + 15 * fall, 72 - (wild ? 11 : 2) * fall, -88 + 123 * tip + (wild ? 121 : -49) * fall);
        const cap = progress(0, .5);
        stamp(1, x + 63 * cap, 21 + 42 * cap - 30 * arc(cap), 23 * (1 - cap), 812 * cap);
        if (wild) {
            const brake = arc(progress(1.1, .34));
            const van = -60 + 170 * ease(progress(.64, .65));
            stamp(2, van, 55 - brake * 6, 94, brake * 9);
            stamp(3, van + 4, 23 - brake * 6, 38 + 4 * Math.sin(time * 16));
        }
    } else {
        const hit = progress(.47, .58);
        const reach = progress(.26, .21) ** 3;
        const retract = ease(progress(.51, .43));
        const target = wild ? 100 : 116;
        const glove = 301 - (270 - target) * reach * (1 - retract) - (wild ? 28 : 49) * retract;
        ctx.beginPath();
        ctx.moveTo(352, 53);
        for (let i = 1; i <= 12; i++) {
            ctx.lineTo(352 - (330 - glove) * i / 12, i % 2 ? 44 : 62);
        }
        ctx.lineJoin = 'round';
        ctx.lineWidth = 5;
        ctx.strokeStyle = '#8199a6';
        ctx.stroke();
        ctx.lineWidth = 2;
        ctx.strokeStyle = '#d4e8ee';
        ctx.stroke();
        ctx.fillStyle = '#8199a6';
        ctx.fillRect(348, 36, 10, 34);
        ctx.save();
        ctx.translate(glove, 53);
        ctx.scale(-1, 1);
        stamp(7, 0, 0, (wild ? 84 : 65) + 12 * arc(progress(.28, .33)), wild ? -10 : 0);
        ctx.restore();
        const knockedOut = wild && hit > 0;
        const x = target - (wild ? 39 * ease(hit) : 25 * arc(hit));
        const y = 57 - (wild ? 20 : 9) * arc(hit) + (wild ? 5 : 0) * ease(hit);
        stamp(knockedOut ? 9 : 8, x, y, knockedOut ? 68 : 77, wild ? -446 * ease(hit) : -25 * arc(hit));
        const flash = progress(.44, .25);
        if (flash < 1) stamp(10, target, 45, (wild ? 94 : 55) * arc(flash));
        if (knockedOut) {
            const orbit = progress(.68, .33);
            ctx.beginPath();
            ctx.ellipse(x, 20, 27 * orbit, 6 * orbit, -.13, 0, Math.PI * 2);
            ctx.strokeStyle = '#ffde6f';
            ctx.stroke();
            for (let i = 0; i < 3; i++) {
                const angle = time * 7 + i * 2 * Math.PI / 3;
                stamp(11, x + Math.cos(angle) * 27, 20 + Math.sin(angle) * 6, 17 * orbit, time * 200);
            }
        }
    }

    // One pill or star per year. The three orbiting stars count toward a KO.
    // A row two pieces shorter than the last needs r * (columns - r + 1) slots.
    const count = years - (!older && wild ? 3 : 0);
    const rows = Math.ceil(Math.sqrt(count / 2.5));
    const columns = Math.ceil(count / rows) + rows - 1;
    const step = Math.min(older ? 36 : 25, (older ? (wild ? 196 : 142) : 115) / Math.max(1, columns - 1));
    const size = Math.min(older ? 35 : 24, step * (older ? 1.34 : 1.1));
    const bottom = 96 - size * .45;
    const lift = Math.min(size * .82, (bottom - 16) / Math.max(1, rows - 1));
    const center = older ? (wild ? 243 : 219) : (wild ? 171 : 181);
    for (let i = 0, row = 0; row < rows && i < count; row++) {
        const length = Math.min(columns - 2 * row, count - i);
        for (let column = 0; column < length; column++, i++) {
            const delay = (older ? .26 : .47) + Math.min(.18, .68 / count) * i;
            const p = progress(delay, .6 + .14 * gmaJackpotUnit(i, 3));
            if (!p) continue;
            const from = older ? (wild ? 125 : 168) : 112;
            const x = center + (column - (length - 1) / 2) * step + (wild ? 4 * gmaJackpotUnit(i, 5) - 2 : 0);
            const z = Math.min(1, p / .75);
            const y = 49 + (bottom - lift * row - 49 - (wild ? 3 * gmaJackpotUnit(i, 4) : 0)) * z
                - (12 + 20 * gmaJackpotUnit(i, 2)) * arc(z) - 6 * arc(Math.max(0, p * 4 - 3));
            const tile = older ? 4 + i % 3 : (i % 7 === 2 ? 12 : 11);
            stamp(tile, from + (x - from) * p, y, size * Math.min(1, p * 6),
                (older ? (i % 2 ? 27 : -34) : i * 11) - 240 * (1 - p));
        }
    }
}

function animateActualAgeReveal(realBubble, startAge, actualAge, presentation) {
    if (!isCurrentGmaPresentation(presentation)) return Promise.resolve(false);

    const roundedStart = Math.round(clampGmaAge(startAge));
    positionGmaRevealBubble(realBubble, roundedStart);
    realBubble.dataset.revealPhase = 'staged';

    function settleReveal() {
        positionGmaRevealBubble(realBubble, actualAge);
        realBubble.classList.remove('is-travelling', 'is-returning');
        realBubble.classList.add('is-settled');
        realBubble.dataset.revealPhase = 'settled';
    }

    if (prefersReducedGmaMotion()) {
        settleReveal();
        return Promise.resolve(true);
    }

    const roundedActual = Math.round(clampGmaAge(actualAge));
    // Neither the first direction nor its pace should give away the answer.
    // Sweep toward the nearer end, turning inward when there isn't room there.
    const below = roundedStart - Number(gmaRange.min);
    const above = Number(gmaRange.max) - roundedStart;
    const left = below >= 30 && (below <= above || above < 30);
    const sweep = Math.min(50, Math.round((left ? below : above) * 2 / 3));
    const turn = roundedStart + (left ? -sweep : sweep);
    const remaining = Math.abs(roundedActual - turn);
    const openingMs = 3200;
    const finishMs = Math.min(GMA_MAX_TRAVEL_MS - openingMs, remaining * 75);
    const travelBudget = openingMs + finishMs;
    const segments = [
        { start: roundedStart, end: turn, phase: 'detour', duration: openingMs },
        { start: turn, end: roundedActual, phase: 'return', duration: finishMs }
    ];
    realBubble.dataset.travelSteps = String(sweep + remaining);
    realBubble.dataset.travelBudget = String(travelBudget);

    return new Promise(resolve => {
        let revealTimer = 0;
        let revealFallbackTimer = 0;
        let isFinished = false;
        let segmentIndex = 0;
        let currentAge = roundedStart;
        const motionQuery = typeof window.matchMedia === 'function'
            ? window.matchMedia('(prefers-reduced-motion: reduce)')
            : null;

        function clearMotionListener() {
            if (!motionQuery) return;
            if (typeof motionQuery.removeEventListener === 'function') {
                motionQuery.removeEventListener('change', handleMotionChange);
            } else if (typeof motionQuery.removeListener === 'function') {
                motionQuery.removeListener(handleMotionChange);
            }
        }

        function finishReveal(shouldSettle) {
            if (isFinished) return;
            isFinished = true;
            gmaCard.removeEventListener('pointerdown', skipRun);
            gmaCard.removeEventListener('keydown', skipRun);
            if (revealTimer) window.clearTimeout(revealTimer);
            if (revealFallbackTimer) window.clearTimeout(revealFallbackTimer);
            clearMotionListener();
            if (cancelCurrentGmaReveal === cancelReveal) cancelCurrentGmaReveal = null;

            const canSettle = shouldSettle && isCurrentGmaPresentation(presentation);
            if (canSettle) settleReveal();
            resolve(canSettle);
        }

        function cancelReveal() {
            finishReveal(false);
        }

        function skipRun(event) {
            if (event.type === 'keydown' && (event.repeat || event.altKey || event.ctrlKey || event.metaKey
                || (event.key !== 'Enter' && event.key !== ' '))) return;
            if (performance.now() - runStartedAt < 400) return;
            event.preventDefault();
            gmaMiss?.finish();
            finishReveal(true);
        }

        function handleMotionChange(event) {
            if (event.matches) finishReveal(true);
        }

        function scheduleNextTick() {
            if (!isCurrentGmaPresentation(presentation)) {
                finishReveal(false);
                return;
            }
            if (prefersReducedGmaMotion()) {
                finishReveal(true);
                return;
            }

            const segment = segments[segmentIndex];
            if (!segment) {
                finishReveal(true);
                return;
            }
            if (currentAge === segment.end) {
                segmentIndex += 1;
                scheduleNextTick();
                return;
            }

            const step = Math.sign(segment.end - currentAge);
            // Spend each leg's budget independently and slow down toward its end.
            const steps = Math.abs(segment.end - segment.start);
            const index = Math.abs(currentAge - segment.start);
            const delay = segment.duration / steps * (0.5 + (index + 0.5) / steps);
            revealTimer = window.setTimeout(() => {
                revealTimer = 0;
                currentAge += step;
                realBubble.dataset.revealPhase = segment.phase;
                realBubble.classList.toggle('is-returning', segment.phase === 'return');
                positionGmaRevealBubble(realBubble, currentAge);
                scheduleNextTick();
            }, delay);
        }

        cancelCurrentGmaReveal = cancelReveal;
        if (motionQuery) {
            if (typeof motionQuery.addEventListener === 'function') {
                motionQuery.addEventListener('change', handleMotionChange);
            } else if (typeof motionQuery.addListener === 'function') {
                motionQuery.addListener(handleMotionChange);
            }
        }
        const runStartedAt = performance.now();
        gmaCard.addEventListener('pointerdown', skipRun);
        gmaCard.addEventListener('keydown', skipRun);
        realBubble.classList.add('is-travelling');
        realBubble.dataset.revealPhase = segments[0]?.phase || 'direct';
        revealFallbackTimer = window.setTimeout(
            () => finishReveal(true),
            GMA_MAX_TRAVEL_MS + 200);
        scheduleNextTick();
    });
}

function showGmaReaction(reaction) {
    if (prefersReducedGmaMotion()) return;
    const portrait = document.getElementById('modalProfilePic');
    if (!portrait) return;

    const rect = portrait.getBoundingClientRect();
    const reactionElement = document.createElement('div');
    reactionElement.className = `gma-reaction gma-reaction--${reaction}`;
    reactionElement.setAttribute('aria-hidden', 'true');
    reactionElement.textContent = reaction === 'exact' ? '👀' : reaction === 'younger' ? '🙌' : '😭';
    const isNarrowPhone = window.innerWidth <= 420;
    const desiredX = isNarrowPhone
        ? rect.left - Math.min(30, rect.width * 0.12)
        : rect.right + Math.min(72, rect.width * 0.2);
    const desiredY = rect.top + (rect.height * (isNarrowPhone ? 0.28 : 0.44));
    reactionElement.dataset.placement = 'beside-portrait';
    document.body.appendChild(reactionElement);

    let reactionX = Math.min(window.innerWidth - 72, desiredX);
    let reactionY = desiredY;
    if (isNarrowPhone) {
        // Clamp the complete animated glyph, not just its anchor. The reaction reaches
        // 1.16x scale with a small rotation, so 1.25x is a safe visual envelope.
        const horizontalInset = Math.min(
            window.innerWidth / 2,
            (reactionElement.offsetWidth * 1.25 / 2) + 8);
        const verticalInset = Math.min(
            window.innerHeight / 2,
            (reactionElement.offsetHeight * 1.25) + 8);
        reactionX = Math.min(
            window.innerWidth - horizontalInset,
            Math.max(horizontalInset, desiredX));
        reactionY = Math.min(
            window.innerHeight - verticalInset,
            Math.max(verticalInset, desiredY));
    }

    reactionElement.style.setProperty('--gma-reaction-x', `${reactionX}px`);
    reactionElement.style.setProperty('--gma-reaction-y', `${reactionY}px`);
    // The glyph peeks out from behind the portrait rim instead of appearing in mid-air.
    const rimX = isNarrowPhone
        ? rect.left + (rect.width * 0.2)
        : rect.right - (rect.width * 0.2);
    reactionElement.style.setProperty('--gma-reaction-from-x', `${rimX - reactionX}px`);
    trackGmaMotionEphemera(reactionElement, 2200);
}

function cancelGmaTrollTakeover() {
    gmaTrollController?.cancel();
}

function gmaTriggerTrollAnimation() {
    const presentation = beginGmaPresentation(
        modalContent.dataset.athleteSlug,
        modalContent.dataset.profileImageId);
    const previousPosition = modalContent.style.position;
    const athleteProfile = document.getElementById('athlete-profile');
    const profileWasInert = athleteProfile?.inert ?? false;
    const cardWasInert = gmaCard.inert;
    let redirectTimer = 0;
    let recoveryTimer = 0;
    let cancelled = false;

    modalContent.style.position = 'relative';
    modalContent.classList.remove('gma-result-ready');
    if (athleteProfile) athleteProfile.inert = true;
    gmaCard.inert = true;

    const trollDiv = document.createElement('div');
    trollDiv.id = 'gmaTrollfaceContainer';
    trollDiv.className = 'gma-trollface-container';
    trollDiv.setAttribute('role', 'status');
    trollDiv.setAttribute('aria-label', 'Trollface. Redirecting to the Rickroll.');
    trollDiv.tabIndex = -1;

    const trollImg = document.createElement('img');
    trollImg.src = guessMyAgeAssets.trollface;
    trollImg.alt = 'Trollface';
    trollImg.setAttribute('aria-hidden', 'true');
    trollDiv.appendChild(trollImg);
    modalContent.appendChild(trollDiv);
    trollDiv.focus({ preventScroll: true });

    const keepTrollFocus = event => {
        if (event.key !== 'Tab') return;
        event.preventDefault();
        trollDiv.focus({ preventScroll: true });
    };
    trollDiv.addEventListener('keydown', keepTrollFocus);

    const cancel = () => {
        if (cancelled) return;
        cancelled = true;
        if (redirectTimer) window.clearTimeout(redirectTimer);
        if (recoveryTimer) window.clearTimeout(recoveryTimer);
        trollDiv.removeEventListener('keydown', keepTrollFocus);
        trollDiv.remove();
        if (athleteProfile) athleteProfile.inert = profileWasInert;
        gmaCard.inert = cardWasInert;
        modalContent.style.position = previousPosition;
        if (gmaTrollController?.cancel === cancel) gmaTrollController = null;
    };

    gmaTrollController = { cancel };
    redirectTimer = window.setTimeout(() => {
        redirectTimer = 0;
        if (!isCurrentGmaPresentation(presentation)) {
            cancel();
            return;
        }

        window.location.href = 'https://www.youtube.com/watch?v=dQw4w9WgXcQ';
        recoveryTimer = window.setTimeout(() => {
            if (!isCurrentGmaPresentation(presentation)) {
                cancel();
                return;
            }

            cancel();
            focusGmaControl(gmaRange);
        }, GMA_TROLL_RECOVERY_MS);
    }, GMA_TROLL_REDIRECT_MS);
}

function gmaJackpotUnit(index, salt) {
    const value = Math.sin(((index + 1) * 91.713) + (salt * 37.119)) * 43758.5453;
    return value - Math.floor(value);
}

function cancelGmaExactJackpot() {
    gmaExactJackpotController?.cancel();
}

function launchGmaExactJackpot(presentation) {
    if (document.hidden
        || prefersReducedGmaMotion()
        || !isCurrentGmaPresentation(presentation)) return;

    cancelGmaExactJackpot();

    const overlay = document.createElement('div');
    overlay.className = 'gma-exact-jackpot';
    overlay.setAttribute('aria-hidden', 'true');
    overlay.dataset.gmaKind = 'exact-jackpot';
    overlay.dataset.waveCount = String(GMA_EXACT_WAVE_COUNT);
    overlay.dataset.wavesFired = '0';
    overlay.dataset.duration = String(GMA_EXACT_JACKPOT_MS);
    overlay.dataset.phase = 'opening';

    const canvas = document.createElement('canvas');
    canvas.className = 'gma-exact-confetti-canvas';
    canvas.setAttribute('aria-hidden', 'true');
    canvas.dataset.gmaMotif = 'confetti';
    canvas.dataset.particleCap = String(GMA_EXACT_CONFETTI_CAP);
    canvas.dataset.activeParticles = '0';
    canvas.dataset.totalSpawned = '0';
    canvas.dataset.burstsFired = '0';
    const decoration = document.createElement('div');
    decoration.className = 'gma-exact-jackpot-decoration';
    overlay.appendChild(decoration);
    decoration.appendChild(canvas);

    // The scrim darkens behind each copy beat so the words read over the confetti.
    const scrim = document.createElement('div');
    scrim.className = 'gma-exact-jackpot-scrim';
    overlay.appendChild(scrim);

    // Each ribbon carries two equal segments. Fill each segment before duplicating it:
    // a short segment can expose its trailing end on a wide or resized stage.
    const marqueeFitters = [];
    const marquee = (side, copyText) => {
        const element = document.createElement('div');
        element.className = `gma-exact-jackpot-marquee gma-exact-jackpot-marquee--${side}`;
        element.dataset.gmaMotif = 'victory-ribbon';
        const track = document.createElement('span');
        track.className = 'gma-exact-jackpot-marquee-track';
        const segments = [];
        for (let copyIndex = 0; copyIndex < 2; copyIndex++) {
            const segment = document.createElement('span');
            segment.textContent = copyText;
            if (copyIndex > 0) segment.setAttribute('aria-hidden', 'true');
            track.appendChild(segment);
            segments.push(segment);
        }
        element.appendChild(track);
        marqueeFitters.push(() => {
            const width = element.clientWidth;
            if (!width) return;
            segments.forEach(segment => { segment.textContent = copyText; });
            const unitWidth = segments[0].offsetWidth;
            if (!unitWidth) return;
            let repetitions = Math.max(1, Math.ceil(width / unitWidth));
            const fill = () => segments.forEach(segment => { segment.textContent = copyText.repeat(repetitions); });
            fill();
            while (segments[0].offsetWidth < width && repetitions < 64) {
                repetitions += 1;
                fill();
            }
            // Keep the reading speed stable when an extra copy is needed.
            track.style.setProperty('--gma-marquee-travel-ratio', String(segments[0].offsetWidth / unitWidth));
        });
        return element;
    };
    overlay.appendChild(marquee('top', '🎯 PERFECT GUESS • ZERO YEARS OFF • TEMPORAL GENIUS • PERFECT GUESS • ZERO YEARS OFF • TEMPORAL GENIUS • '));
    overlay.appendChild(marquee('bottom', '⏱️ ABSOLUTE TIME LORD • CONFETTI CANNONS ENGAGED • NO NOTES • ABSOLUTE TIME LORD • CONFETTI CANNONS ENGAGED • '));

    const copy = document.createElement('div');
    copy.className = 'gma-exact-jackpot-copy';
    copy.dataset.gmaMotif = 'jackpot-copy';

    const kicker = document.createElement('span');
    kicker.className = 'gma-exact-jackpot-kicker';
    kicker.textContent = '🎯 perfect guess 🎯';
    const title = document.createElement('strong');
    title.className = 'gma-exact-jackpot-title';
    title.textContent = 'BULLSEYE!!!';
    const subtitle = document.createElement('span');
    subtitle.className = 'gma-exact-jackpot-subtitle';
    subtitle.textContent = 'ZERO YEARS OFF · ABSOLUTE TIME LORD';
    copy.append(kicker, title, subtitle);
    overlay.appendChild(copy);

    const clockNames = [
        'clock',
        'stopwatch',
        'history',
        'hourglass-start',
        'hourglass-half',
        'hourglass-end',
        'calendar',
        'calendar-check',
        'calendar-alt'
    ];
    const clockColors = ['#ffd83d', '#fff7b2', '#ff4e91', '#19c3d1', '#ff8a00'];
    const timeIconCount = window.innerWidth <= 540
        ? Math.min(240, GMA_EXACT_TIME_ICON_CAP)
        : GMA_EXACT_TIME_ICON_CAP;
    const iconFragment = document.createDocumentFragment();
    for (let index = 0; index < timeIconCount; index++) {
        const icon = document.createElement('i');
        icon.className = `gma-exact-time-icon fas fa-${clockNames[index % clockNames.length]}`;
        icon.setAttribute('aria-hidden', 'true');
        icon.dataset.gmaMotif = 'clock-rain';
        const iconWave = index % GMA_EXACT_WAVE_COUNT;
        icon.dataset.gmaWave = String(iconWave);
        icon.style.setProperty('--gma-time-x', `${2 + (gmaJackpotUnit(index, 1) * 96)}%`);
        icon.style.setProperty('--gma-time-size', `${1.15 + (gmaJackpotUnit(index, 2) * 2.65)}rem`);
        icon.style.setProperty('--gma-time-drift', `${-12 + (gmaJackpotUnit(index, 3) * 24)}vw`);
        icon.style.setProperty('--gma-time-rotation', `${index % 2 === 0 ? 420 : -520}deg`);
        icon.style.setProperty('--gma-time-color', clockColors[index % clockColors.length]);
        icon.style.setProperty(
            '--gma-time-duration',
            `calc(var(--lwc-duration-normal, 220ms) * ${14 + Math.floor(gmaJackpotUnit(index, 4) * 10)})`);
        icon.style.setProperty(
            '--gma-time-delay',
            `${Math.round(GMA_EXACT_WAVE_DELAYS_MS[iconWave] + (gmaJackpotUnit(index, 5) * 380))}ms`);
        iconFragment.appendChild(icon);
    }
    decoration.appendChild(iconFragment);

    const targetElements = [];
    const targetFragment = document.createDocumentFragment();
    const targetCount = 60;
    for (let index = 0; index < targetCount; index++) {
        const target = document.createElement('span');
        target.className = 'gma-exact-target';
        target.setAttribute('aria-hidden', 'true');
        target.dataset.gmaMotif = 'target-burst';
        const targetWave = index % GMA_EXACT_WAVE_COUNT;
        target.dataset.gmaWave = String(targetWave);
        target.dataset.angle = String(((Math.PI * 2) / targetCount) * index);
        target.dataset.radius = String(0.7 + ((index % 4) * 0.1));
        target.textContent = index % 5 === 0 ? '🏆' : '🎯';
        target.style.setProperty('--gma-target-size', `${2 + ((index % 5) * 0.38)}rem`);
        target.style.setProperty(
            '--gma-target-delay',
            `${GMA_EXACT_WAVE_DELAYS_MS[targetWave] + ((index % 3) * 90)}ms`);
        targetElements.push(target);
        targetFragment.appendChild(target);
    }
    decoration.appendChild(targetFragment);

    modalContent.appendChild(overlay);

    const context = canvas.getContext('2d', { alpha: true });
    if (!context) {
        overlay.remove();
        return;
    }

    const particles = [];
    const waveTimers = [];
    const starPoints = Array.from({ length: 10 }, (_, point) => {
        const angle = -Math.PI / 2 + point * Math.PI / 5;
        return { x: Math.cos(angle), y: Math.sin(angle) };
    });
    let pixelRatio = 1;
    const palette = ['#ffd83d', '#fff7b2', '#ff4e91', '#19c3d1', '#ff8a00', '#b98cff', '#8cff7a'];
    const detailsModal = modalContent.closest('#detailsModal');
    const portrait = document.getElementById('modalProfilePic');
    const portraitWasInert = Boolean(portrait?.inert);
    const motionQuery = window.matchMedia?.('(prefers-reduced-motion: reduce)');
    let frameId = 0;
    let cleanupTimer = 0;
    let lastFrameAt = performance.now();
    let seed = 0x9e3779b9;
    let isCancelled = false;
    let marqueeResizeObserver = null;

    function random() {
        seed = ((seed * 1664525) + 1013904223) >>> 0;
        return seed / 4294967296;
    }

    function layoutTargets() {
        const radiusX = Math.min(window.innerWidth * 0.47, 650);
        const radiusY = Math.min(window.innerHeight * 0.43, 480);
        targetElements.forEach(target => {
            const angle = Number(target.dataset.angle);
            const radius = Number(target.dataset.radius);
            target.style.setProperty('--gma-target-dx', `${Math.cos(angle) * radiusX * radius}px`);
            target.style.setProperty('--gma-target-dy', `${Math.sin(angle) * radiusY * radius}px`);
        });
    }

    // Rays and flashes radiate from the gold answer on the ruler, not from empty space.
    function placeJackpotOrigin() {
        const answer = document.getElementById('gmaRealBubble')?.getBoundingClientRect();
        const stage = overlay.getBoundingClientRect();
        const hasAnswer = answer && answer.width > 0;
        overlay.style.setProperty('--gma-jackpot-x', `${hasAnswer ? answer.left + (answer.width / 2) - stage.left : stage.width / 2}px`);
        overlay.style.setProperty('--gma-jackpot-y', `${hasAnswer ? answer.top + (answer.height / 2) - stage.top : stage.height / 2}px`);
    }

    // Every phase lands as one beat: the copy slams in over a darker scrim, holds long
    // enough to read, then lifts away so the athlete and the gold answer own the stage.
    function playCopyBeat(isFinal) {
        copy.classList.remove('is-beat', 'is-final');
        scrim.classList.remove('is-beat', 'is-final');
        void copy.offsetWidth;
        copy.classList.add('is-beat');
        scrim.classList.add('is-beat');
        if (isFinal) {
            copy.classList.add('is-final');
            scrim.classList.add('is-final');
        }
        overlay.classList.remove('is-impact');
        waveTimers.push(window.setTimeout(() => {
            if (isCancelled) return;
            void overlay.offsetWidth;
            overlay.classList.add('is-impact');
        }, 300));
    }

    function resizeCanvas() {
        placeJackpotOrigin();
        decoration.style.clipPath = gmaStageProtectionClip(decoration);
        marqueeFitters.forEach(fit => fit());
        const cssWidth = Math.max(1, window.innerWidth);
        const cssHeight = Math.max(1, window.innerHeight);
        const pixelRatioCap = Math.sqrt(GMA_EXACT_CANVAS_PIXEL_CAP / (cssWidth * cssHeight));
        pixelRatio = Math.min(window.devicePixelRatio || 1, 2, pixelRatioCap);
        canvas.width = Math.max(1, Math.floor(cssWidth * pixelRatio));
        canvas.height = Math.max(1, Math.floor(cssHeight * pixelRatio));
        canvas.style.width = `${cssWidth}px`;
        canvas.style.height = `${cssHeight}px`;
        canvas.dataset.backingPixels = String(canvas.width * canvas.height);
        context.setTransform(pixelRatio, 0, 0, pixelRatio, 0, 0);
        layoutTargets();
    }

    function removeMotionListener() {
        if (!motionQuery) return;
        if (typeof motionQuery.removeEventListener === 'function') {
            motionQuery.removeEventListener('change', handleMotionChange);
        } else if (typeof motionQuery.removeListener === 'function') {
            motionQuery.removeListener(handleMotionChange);
        }
    }

    function cancel() {
        if (isCancelled) return;
        isCancelled = true;
        waveTimers.forEach(timer => window.clearTimeout(timer));
        if (cleanupTimer) window.clearTimeout(cleanupTimer);
        if (frameId) window.cancelAnimationFrame(frameId);
        window.removeEventListener('resize', resizeCanvas);
        marqueeResizeObserver?.disconnect();
        document.removeEventListener('visibilitychange', handleVisibilityChange);
        removeMotionListener();
        particles.length = 0;
        overlay.remove();
        if (portrait) portrait.inert = portraitWasInert;
        detailsModal?.classList.remove('gma-exact-takeover-active');
        modalContent.classList.remove('gma-exact-takeover');
        if (gmaExactJackpotController === controller) gmaExactJackpotController = null;
    }

    function handleMotionChange(event) {
        if (event.matches) cancel();
    }

    function handleVisibilityChange() {
        if (document.hidden) cancel();
    }

    const controller = { cancel };
    gmaExactJackpotController = controller;
    if (portrait) portrait.inert = true;
    detailsModal?.classList.add('gma-exact-takeover-active');
    modalContent.classList.add('gma-exact-takeover');

    function phaseForWave(waveIndex) {
        if (waveIndex < 5) return 'opening';
        if (waveIndex < 13) return 'escalation';
        if (waveIndex < 24) return 'frenzy';
        return 'finale';
    }

    function publishPhase(waveIndex) {
        const phase = phaseForWave(waveIndex);
        if (overlay.dataset.phase === phase) return;
        overlay.dataset.phase = phase;
        if (phase === 'escalation') {
            kicker.textContent = '🎯 confetti cannons armed 🎯';
            subtitle.textContent = 'THE CLOCK STORM IS JUST GETTING STARTED';
        } else if (phase === 'frenzy') {
            kicker.textContent = '⏱️ temporal overload ⏱️';
            subtitle.textContent = 'MORE CLOCKS · MORE CONFETTI · NO RESTRAINT';
        } else if (phase === 'finale') {
            kicker.textContent = '🏆 maximum bullseye achieved 🏆';
            subtitle.textContent = 'ABSOLUTE TIME LORD · JACKPOT UNLOCKED';
        }
        playCopyBeat(phase === 'finale');
        window.dispatchEvent(new CustomEvent('gma:exact-phase', {
            detail: { phase, wave: waveIndex }
        }));
    }

    function addParticle(originX, originY, waveIndex, particleIndex) {
        if (particles.length >= GMA_EXACT_CONFETTI_CAP) return false;
        const phase = phaseForWave(waveIndex);
        const phaseStrength = phase === 'opening'
            ? 0
            : phase === 'escalation'
                ? 1
                : phase === 'frenzy'
                    ? 2
                    : 3;
        const comesFromBottom = originY > window.innerHeight * 0.62;
        const baseAngle = comesFromBottom ? -Math.PI / 2 : random() * Math.PI * 2;
        const spread = comesFromBottom ? (random() - 0.5) * 1.9 : 0;
        const angle = baseAngle + spread;
        const speed = 6 + (phaseStrength * 0.8) + (random() * (12 + phaseStrength));
        const life = 2100 + (phaseStrength * 260) + (random() * 1100);
        const shapeCount = 4 + Math.min(2, phaseStrength);
        particles.push({
            x: originX,
            y: originY,
            vx: Math.cos(angle) * speed,
            vy: Math.sin(angle) * speed,
            gravity: 0.1 + (random() * 0.12),
            drag: 0.986 + (random() * 0.01),
            rotation: random() * Math.PI * 2,
            rotationSpeed: (random() - 0.5) * 0.32,
            size: 4 + (phaseStrength * 0.45) + (random() * 9),
            age: 0,
            bornAt: performance.now(),
            life,
            color: palette[(waveIndex + particleIndex) % palette.length],
            shape: particleIndex % shapeCount
        });
        return true;
    }

    function discardExpiredParticles(now) {
        let writeIndex = 0;
        for (let index = 0; index < particles.length; index++) {
            const particle = particles[index];
            if (now - particle.bornAt >= particle.life) continue;
            particles[writeIndex++] = particle;
        }
        particles.length = writeIndex;
    }

    function fireWave(waveIndex) {
        if (isCancelled
            || prefersReducedGmaMotion()
            || !isCurrentGmaPresentation(presentation)) {
            cancel();
            return;
        }

        publishPhase(waveIndex);
        const origins = [
            [0.06, 0.9],
            [0.94, 0.9],
            [0.5, 0.82],
            [0.08, 0.32],
            [0.92, 0.32],
            [0.5, 0.12]
        ];
        const phase = phaseForWave(waveIndex);
        const particlesPerWaveByPhase = window.innerWidth <= 540
            ? { opening: 75, escalation: 130, frenzy: 190, finale: 280 }
            : { opening: 110, escalation: 190, frenzy: 290, finale: 460 };
        const particlesPerWave = particlesPerWaveByPhase[phase];
        const originCount = phase === 'finale' ? 3 : phase === 'frenzy' ? 2 : 1;
        const waveOrigins = [];
        for (let originIndex = 0; originIndex < originCount; originIndex++) {
            waveOrigins.push(origins[(waveIndex + originIndex * 2) % origins.length]);
        }
        discardExpiredParticles(performance.now());
        const roomForThisWave = GMA_EXACT_CONFETTI_CAP - particlesPerWave;
        if (particles.length > roomForThisWave) {
            // Retire the oldest pieces so every cannon firing produces a visible new wave,
            // even when a loaded renderer has not painted often enough to age them out.
            particles.splice(0, particles.length - roomForThisWave);
        }
        let spawnedThisWave = 0;
        for (let particleIndex = 0; particleIndex < particlesPerWave; particleIndex++) {
            const origin = waveOrigins[particleIndex % waveOrigins.length];
            if (addParticle(
                origin[0] * window.innerWidth,
                origin[1] * window.innerHeight,
                waveIndex,
                particleIndex)) {
                spawnedThisWave += 1;
            }
        }

        overlay.dataset.lastWave = String(waveIndex);
        overlay.dataset.wavesFired = String(waveIndex + 1);
        canvas.dataset.burstsFired = String(waveIndex + 1);
        canvas.dataset.totalSpawned = String(
            Number(canvas.dataset.totalSpawned || 0) + spawnedThisWave);
        window.dispatchEvent(new CustomEvent('gma:exact-wave', {
            detail: { wave: waveIndex, spawned: spawnedThisWave }
        }));
    }

    function drawFrame(now) {
        if (isCancelled) return;
        if (prefersReducedGmaMotion() || !isCurrentGmaPresentation(presentation)) {
            cancel();
            return;
        }

        // The answer can move during its settle, the stage impact, scrolling, font/image
        // loading, or a container resize without a window resize event.
        placeJackpotOrigin();
        decoration.style.clipPath = gmaStageProtectionClip(decoration);
        const frameScale = Math.min(2.2, Math.max(0.35, (now - lastFrameAt) / (1000 / 60)));
        lastFrameAt = now;
        const width = window.innerWidth;
        const height = window.innerHeight;
        context.clearRect(0, 0, width, height);
        context.save();

        let writeIndex = 0;
        for (let index = 0; index < particles.length; index++) {
            const particle = particles[index];
            particle.age = Math.max(0, now - particle.bornAt);
            if (particle.age >= particle.life) continue;

            const drag = Math.pow(particle.drag, frameScale);
            particle.vx *= drag;
            particle.vy = (particle.vy * drag) + (particle.gravity * frameScale);
            particle.x += particle.vx * frameScale;
            particle.y += particle.vy * frameScale;
            particle.rotation += particle.rotationSpeed * frameScale;
            particles[writeIndex++] = particle;

            // Keep the trajectory even above the viewport. Gravity can bring
            // a piece back into view before the end of the wave.
            const reach = particle.size * 1.25 + 2;
            if (particle.x < -reach || particle.x > width + reach
                || particle.y < -reach || particle.y > height + reach) continue;

            const progress = particle.age / particle.life;
            const alpha = Math.min(1, (1 - progress) * 2.4);
            context.globalAlpha = alpha;
            // Start each visible piece in CSS pixels. Let the canvas translate
            // after scaling so fractional device ratios use the same rounding.
            context.setTransform(pixelRatio, 0, 0, pixelRatio, 0, 0);
            context.translate(particle.x, particle.y);
            context.rotate(particle.rotation);
            if (particle.shape === 2 || particle.shape === 3) {
                context.strokeStyle = particle.color;
                context.lineWidth = Math.max(2, particle.size * 0.28);
            } else {
                context.fillStyle = particle.color;
            }
            if (particle.shape === 0) {
                context.fillRect(-particle.size / 2, -particle.size / 3, particle.size, particle.size * 0.66);
            } else if (particle.shape === 1) {
                context.beginPath();
                context.arc(0, 0, particle.size * 0.45, 0, Math.PI * 2);
                context.fill();
            } else if (particle.shape === 2) {
                context.beginPath();
                context.moveTo(-particle.size, 0);
                context.quadraticCurveTo(0, particle.size, particle.size, 0);
                context.stroke();
            } else if (particle.shape === 3) {
                // A cheap canvas clock face lets the historical time-icon storm reach
                // thousands of visible pieces without allocating thousands of DOM nodes.
                context.beginPath();
                context.arc(0, 0, particle.size * 0.58, 0, Math.PI * 2);
                context.stroke();
                context.beginPath();
                context.moveTo(0, 0);
                context.lineTo(0, -particle.size * 0.38);
                context.moveTo(0, 0);
                context.lineTo(particle.size * 0.31, particle.size * 0.12);
                context.stroke();
            } else if (particle.shape === 4) {
                context.beginPath();
                for (let point = 0; point < starPoints.length; point++) {
                    const radius = point % 2 === 0 ? particle.size : particle.size * 0.42;
                    const x = starPoints[point].x * radius;
                    const y = starPoints[point].y * radius;
                    if (point === 0) context.moveTo(x, y);
                    else context.lineTo(x, y);
                }
                context.closePath();
                context.fill();
            } else {
                context.beginPath();
                context.arc(0, 0, particle.size * 0.62, 0, Math.PI * 2);
                context.arc(0, 0, particle.size * 0.32, 0, Math.PI * 2, true);
                context.fill();
            }
        }
        context.restore();
        particles.length = writeIndex;
        canvas.dataset.activeParticles = String(particles.length);
        frameId = window.requestAnimationFrame(drawFrame);
    }

    resizeCanvas();
    if (typeof ResizeObserver === 'function') {
        marqueeResizeObserver = new ResizeObserver(() => {
            if (!isCancelled) marqueeFitters.forEach(fit => fit());
        });
        overlay.querySelectorAll('.gma-exact-jackpot-marquee, .gma-exact-jackpot-marquee-track > span:first-child')
            .forEach(element => marqueeResizeObserver.observe(element));
    }
    window.addEventListener('resize', resizeCanvas);
    document.addEventListener('visibilitychange', handleVisibilityChange);
    if (motionQuery) {
        if (typeof motionQuery.addEventListener === 'function') {
            motionQuery.addEventListener('change', handleMotionChange);
        } else if (typeof motionQuery.addListener === 'function') {
            motionQuery.addListener(handleMotionChange);
        }
    }
    frameId = window.requestAnimationFrame(drawFrame);
    playCopyBeat(false);
    for (let waveIndex = 0; waveIndex < GMA_EXACT_WAVE_COUNT; waveIndex++) {
        waveTimers.push(window.setTimeout(
            () => fireWave(waveIndex),
            GMA_EXACT_WAVE_DELAYS_MS[waveIndex]));
    }
    // The takeover fades out over its last stretch instead of vanishing mid-storm.
    waveTimers.push(window.setTimeout(() => {
        if (!isCancelled) overlay.dataset.ending = 'true';
    }, GMA_EXACT_JACKPOT_MS - GMA_EXACT_OUTRO_MS));
    cleanupTimer = window.setTimeout(cancel, GMA_EXACT_JACKPOT_MS);
}

function gmaStageProtectionClip(layer) {
    const viewport = layer.getBoundingClientRect();
    const regions = [...document.querySelectorAll(
        '#detailsModal .portrait-wrapper, #detailsModal .pro-badge, #gmaBubble, #gmaRealBubble, #gmaRange, '
        + '#guessAgeContainer .gma-heading, #guessAgeContainer .chrono-age-heading, '
        + '#gmaPayoffRegion, #closeAthleteDetailsModal')]
        .map(element => {
            const rect = element.getBoundingClientRect();
            return { left: rect.left - viewport.left - 8, right: rect.right - viewport.left + 8,
                top: rect.top - viewport.top - 8, bottom: rect.bottom - viewport.top + 8, visible: rect.width > 0 && rect.height > 0 };
        }).filter(rect => rect.visible);
    // Merge overlapping cut-outs before using even-odd fill, which otherwise makes
    // their overlap visible again. A conservative bounding box keeps that union quiet.
    for (let index = 0; index < regions.length; index++) {
        for (let other = index + 1; other < regions.length;) {
            const a = regions[index], b = regions[other];
            if (a.left <= b.right && a.right >= b.left && a.top <= b.bottom && a.bottom >= b.top) {
                a.left = Math.min(a.left, b.left); a.right = Math.max(a.right, b.right);
                a.top = Math.min(a.top, b.top); a.bottom = Math.max(a.bottom, b.bottom);
                regions.splice(other, 1);
                index = -1;
                break;
            }
            other += 1;
        }
    }
    const rectangle = rect => `M${rect.left} ${rect.top}H${rect.right}V${rect.bottom}H${rect.left}Z`;
    const outline = rectangle({ left: 0, top: 0, right: viewport.width, bottom: viewport.height });
    return `path(evenodd, "${outline}${regions.map(rectangle).join('')}")`;
}

function spawnGmaCelebration(kind, presentation) {
    if (kind === 'exact') {
        launchGmaExactJackpot(presentation);
        return;
    }
    if (prefersReducedGmaMotion()) return;

    gmaSparkController?.cancel();
    const isFirst = kind === 'first';
    const origin = document.getElementById('gmaRealBubble') || gmaCard;
    const rect = origin.getBoundingClientRect();
    const modalRect = modalContent.getBoundingClientRect();
    const centerX = rect.left + (rect.width / 2);
    const centerY = rect.top + (rect.height / 2);
    const icons = isFirst
        ? ['medal', 'flag-checkered', 'stopwatch', 'calendar-check']
        : ['clock', 'stopwatch', 'hourglass-half', 'calendar-check'];
    const sparkCount = isFirst ? 28 : 48;
    const radiusX = Math.min(360, modalRect.width * 0.46);
    const radiusY = Math.min(420, modalRect.height * 0.38);
    const layer = document.createElement('div');
    layer.className = 'gma-celebration';
    layer.setAttribute('aria-hidden', 'true');
    document.body.appendChild(layer);
    let maskFrame = 0;
    let cleanupTimer = 0;
    const cancel = () => {
        window.cancelAnimationFrame(maskFrame);
        window.clearTimeout(cleanupTimer);
        for (const spark of [...layer.children]) gmaMotionEphemera.get(spark)?.();
        layer.remove();
        if (gmaSparkController?.cancel === cancel) gmaSparkController = null;
    };
    gmaSparkController = { cancel };

    // The fan may pass a heading or the result pill, especially on a phone. Cut those
    // regions out of its layer so decorations can never paint over faces or controls.
    function protectStage() {
        if (!layer.isConnected || prefersReducedGmaMotion()) {
            cancel();
            return;
        }
        layer.style.clipPath = gmaStageProtectionClip(layer);
        maskFrame = window.requestAnimationFrame(protectStage);
    }
    protectStage();
    cleanupTimer = window.setTimeout(cancel, 3400);

    for (let index = 0; index < sparkCount; index++) {
        // Three rings leave the answer one after another: a tight fast one, then wider,
        // slower ones. Each piece bursts out, then drifts down as it fades.
        // The fan opens sideways and downward from the answer, leaving the face above clear.
        const ring = index % 3;
        const fanStart = -Math.PI / 6;
        const fanSweep = Math.PI * (4 / 3);
        const angle = fanStart + ((fanSweep / Math.max(1, sparkCount - 1)) * index)
            + ((gmaJackpotUnit(index, 7) - 0.5) * 0.12);
        const distanceScale = [0.5, 0.74, 0.96][ring] + (gmaJackpotUnit(index, 8) * 0.1);
        const deltaX = Math.cos(angle) * radiusX * distanceScale;
        const deltaY = Math.sin(angle) * radiusY * distanceScale;
        const spark = document.createElement('i');
        spark.className = `gma-celebration-spark fas fa-${icons[index % icons.length]}`;
        spark.setAttribute('aria-hidden', 'true');
        spark.dataset.kind = isFirst ? 'first' : 'crowd';
        spark.dataset.quadrant = `${deltaX >= 0 ? 'right' : 'left'}-${deltaY >= 0 ? 'bottom' : 'top'}`;
        spark.style.setProperty('--gma-spark-x', `${centerX}px`);
        spark.style.setProperty('--gma-spark-y', `${centerY}px`);
        spark.style.setProperty('--gma-spark-dx', `${deltaX}px`);
        spark.style.setProperty('--gma-spark-dy', `${deltaY}px`);
        spark.style.setProperty('--gma-spark-fall', `${2.5 + (ring * 1.5) + (gmaJackpotUnit(index, 9) * 2)}rem`);
        spark.style.setProperty('--gma-spark-rotation', `${(index % 2 === 0 ? 1 : -1) * (120 + (ring * 60))}deg`);
        spark.style.setProperty('--gma-spark-size', `${[1.5, 1.85, 2.2][ring] + (gmaJackpotUnit(index, 10) * 0.3)}rem`);
        spark.style.animationDelay = `${ring * 90}ms`;
        layer.appendChild(spark);
        trackGmaMotionEphemera(spark, 3400);
    }
}

function clearGmaEphemera() {
    cancelGmaExactJackpot();
    cancelGmaTrollTakeover();
    cancelGmaMotionEphemera();
    gmaBannerController?.cancel();
    document.querySelectorAll('.gma-reaction, .gma-celebration-spark, .gma-pop-banner, .gma-exact-jackpot')
        .forEach(element => element.remove());
}

function persistGmaGuessState(athleteSlug, profileImageId, guessState) {
    try {
        if (!athleteSlug || !profileImageId || !window.LwcGuessState) return false;
        window.LwcGuessState.set({
            AthleteSlug: athleteSlug,
            ProfileImageId: profileImageId
        }, guessState);
        return true;
    } catch (error) {
        console.warn('Could not persist Guess My Age state.', error);
        return false;
    }
}

function focusGmaCloseControl() {
    const close = document.getElementById('closeAthleteDetailsModal');
    if (!close) return;
    const rect = close.getBoundingClientRect();
    const viewport = modalContent.getBoundingClientRect();
    const isVisible = rect.top >= Math.max(0, viewport.top)
        && rect.bottom <= Math.min(window.innerHeight, viewport.bottom)
        && rect.left >= Math.max(0, viewport.left)
        && rect.right <= Math.min(window.innerWidth, viewport.right);
    if (!isVisible) modalContent.scrollTo({ top: 0, left: 0, behavior: 'instant' });
    close.focus({ preventScroll: true });
    // Native focus can leave Close partly clipped after a pinch and pan. Keep room for its focus outline.
    if (isGmaMagnified()) close.scrollIntoView({ block: 'center', inline: 'center', behavior: 'instant' });
}

function scheduleGmaExit(athleteSlug, profileImageId, presentationGeneration, dwell) {
    if (gmaExitTimer) window.clearTimeout(gmaExitTimer);

    const canExit = () => modalContent.classList.contains('guess-mode')
        && modalContent.dataset.athleteSlug === athleteSlug
        && modalContent.dataset.profileImageId === profileImageId
        && (presentationGeneration == null || presentationGeneration === gmaPresentationGeneration);

    const beginExit = () => {
        gmaExitTimer = 0;
        if (!canExit()) return;

        gmaCard.style.setProperty(
            '--gma-exit-height',
            `${Math.ceil(gmaCard.getBoundingClientRect().height)}px`);
        gmaCard.classList.add('gma-done');
        const exitDelay = prefersReducedGmaMotion()
            ? 0
            : modalContent.classList.contains('gma-fast')
                ? 180
                : 260;
        gmaExitTimer = window.setTimeout(() => {
            gmaExitTimer = 0;
            if (!canExit()) return;

            clearGmaEphemera();
            const portrait = document.querySelector('#athlete-profile .portrait-wrapper');
            const stageRect = portrait?.getBoundingClientRect();
            modalContent.classList.remove('guess-mode', 'gma-result-ready');
            gmaCard.style.removeProperty('--gma-exit-height');
            // The dialog's smooth-scroll style must not race the new profile geometry.
            modalContent.scrollTo({ top: 0, left: 0, behavior: 'instant' });
            glideGmaPortraitIntoProfile(portrait, stageRect);
            revealGmaProfileAfterHandoff();
            focusGmaCloseControl();
        }, exitDelay);
    };

    if (dwell > 0) {
        gmaExitTimer = window.setTimeout(beginExit, dwell);
    } else {
        beginExit();
    }
}

let gmaHandoffController = null;

function cancelGmaProfileHandoff() {
    gmaHandoffController?.cancel();
}

// While the portrait glides home, the profile underneath settles in behind it in reading
// order instead of appearing all at once.
function revealGmaProfileAfterHandoff() {
    cancelGmaProfileHandoff();
    if (prefersReducedGmaMotion()) return;
    const parts = [
        ...modalContent.querySelectorAll(':scope > #athlete-profile > *'),
        ...modalContent.querySelectorAll(':scope > :not(#athlete-profile)')
    ].filter(element => element.offsetParent !== null
        && !element.matches('.portrait-wrapper, #modalProfilePic, #guessAgeContainer, #closeAthleteDetailsModal, .athlete-header-anchor'));
    const previousIndices = parts.map(element => [element,
        element.style.getPropertyValue('--gma-handoff-index'),
        element.style.getPropertyPriority('--gma-handoff-index')]);
    const motionQuery = window.matchMedia('(prefers-reduced-motion: reduce)');
    let timer = 0;
    let cancelled = false;
    const restorePart = ([element, value, priority]) => {
        element.removeAttribute('data-gma-handoff-part');
        if (value) element.style.setProperty('--gma-handoff-index', value, priority);
        else element.style.removeProperty('--gma-handoff-index');
    };
    const showFocusedPart = event => {
        const part = event.target?.closest?.('[data-gma-handoff-part]');
        const previous = previousIndices.find(([element]) => element === part);
        // Keyboard users can reach a part before its stagger starts. Finish that part
        // permanently, so leaving it cannot restart an entrance around the next focus.
        if (previous) restorePart(previous);
    };
    const cancel = () => {
        if (cancelled) return;
        cancelled = true;
        window.clearTimeout(timer);
        motionQuery.removeEventListener('change', handleMotionChange);
        modalContent.removeEventListener('focusin', showFocusedPart, true);
        modalContent.classList.remove('gma-handoff');
        previousIndices.forEach(restorePart);
        if (gmaHandoffController?.cancel === cancel) gmaHandoffController = null;
    };
    const handleMotionChange = event => {
        if (event.matches) cancel();
    };
    parts.forEach((element, index) => {
        element.style.setProperty('--gma-handoff-index', String(index));
        element.setAttribute('data-gma-handoff-part', '');
    });
    gmaHandoffController = { cancel };
    motionQuery.addEventListener('change', handleMotionChange);
    modalContent.addEventListener('focusin', showFocusedPart, true);
    void modalContent.offsetWidth;
    modalContent.classList.add('gma-handoff');
    showFocusedPart({ target: document.activeElement });
    timer = window.setTimeout(cancel, 1200);
}

// The stage portrait is larger and lower than the profile portrait. Animate from the stage
// geometry to the profile geometry so the game hands the athlete over instead of snapping.
function glideGmaPortraitIntoProfile(portrait, stageRect) {
    cancelGmaPortraitGlide();
    if (!portrait || !stageRect || stageRect.width <= 0
        || prefersReducedGmaMotion()
        || typeof portrait.animate !== 'function') return;

    const profileRect = portrait.getBoundingClientRect();
    if (profileRect.width <= 0) return;
    const scale = stageRect.width / profileRect.width;
    const deltaX = (stageRect.left + (stageRect.width / 2)) - (profileRect.left + (profileRect.width / 2));
    const deltaY = (stageRect.top + (stageRect.height / 2)) - (profileRect.top + (profileRect.height / 2));
    if (Math.abs(deltaX) < 1 && Math.abs(deltaY) < 1 && Math.abs(scale - 1) < 0.01) return;

    const animation = portrait.animate([
        { transform: `translate(${deltaX}px, ${deltaY}px) scale(${scale})` },
        { transform: 'none' }
    ], {
        duration: modalContent.classList.contains('gma-fast') ? 320 : 460,
        easing: 'cubic-bezier(.2, .8, .2, 1)'
    });
    gmaPortraitGlide = animation;
    const motionQuery = window.matchMedia('(prefers-reduced-motion: reduce)');
    const cancelForReducedMotion = () => {
        if (motionQuery.matches) cancelGmaPortraitGlide();
    };
    if (typeof motionQuery.addEventListener === 'function') {
        motionQuery.addEventListener('change', cancelForReducedMotion);
    } else {
        motionQuery.addListener?.(cancelForReducedMotion);
    }
    const finish = () => {
        if (typeof motionQuery.removeEventListener === 'function') {
            motionQuery.removeEventListener('change', cancelForReducedMotion);
        } else {
            motionQuery.removeListener?.(cancelForReducedMotion);
        }
        if (gmaPortraitGlide === animation) gmaPortraitGlide = null;
    };
    animation.finished.then(finish, finish);
}

function restoreGuessControls(message, focusTarget) {
    gmaCard.removeAttribute('aria-busy');
    gmaCard.classList.remove('is-submitting', 'is-revealing');
    heading.style.display = '';
    setGmaChronoHeadingVisible(false);
    chronoHeading.classList.remove('is-revealing');
    gmaStatus.classList.remove('gma-status--semantic');
    gmaStatus.hidden = !message;
    gmaStatus.textContent = message || '';
    gmaActions.classList.remove('gma-actions-hide');
    gmaActions.inert = false;
    modalContent.classList.remove('gma-result-ready');
    gmaRange.disabled = false;
    gmaRange.style.pointerEvents = '';
    setGmaRangeResultState(false);
    document.getElementById('gmaRealBubble')?.remove();
    document.getElementById('gmaGap')?.remove();
    delete gmaCard.dataset.gmaReaction;
    clearGmaEphemera();
    syncRange();
    focusGmaControl(focusTarget || gmaRange);
}

function leaveCompletedGmaRound(athleteSlug, profileImageId) {
    cancelGmaPresentation();
    updateYourGuess();
    scheduleGmaExit(athleteSlug, profileImageId, null, 0);
}

function syncStoredGmaRound() {
    if (!modalContent.classList.contains('guess-mode') || modalContent.classList.contains('is-loading')
        || modalContent.classList.contains('gma-result-ready') || gmaCard.classList.contains('gma-done')) return false;
    const { athleteSlug, profileImageId } = modalContent.dataset;
    const saved = window.LwcGuessState?.get({ athleteSlug, profileImageId });
    // A skip in another tab can coexist with our pending guess. A saved answer
    // can take over immediately, even while this tab's request is still pending.
    if (gmaRange.disabled && saved?.value == null) return false;
    if (!saved && !window.LwcGuessState?.shouldSkipAll()) return false;
    leaveCompletedGmaRound(athleteSlug, profileImageId);
    return true;
}

window.addEventListener('storage', event => {
    if (event.key === 'gmaAllGuesses' || event.key === 'gmaSkipAll') syncStoredGmaRound();
});

gmaSubmitBtn.addEventListener('click', async function () {
    // Another tab may have finished before its storage event reaches this one.
    if (gmaSubmitBtn.disabled || gmaCard.classList.contains('gma-done') || syncStoredGmaRound()) return;
    const userGuess = +gmaRange.value;
    if (!userGuess) return;
    const submittedAthleteSlug = modalContent.dataset.athleteSlug || '';
    const submittedProfileImageId = modalContent.dataset.profileImageId || '';

    if (userGuess === 1 || userGuess === +gmaRange.max) {
        gmaTriggerTrollAnimation();
        return;
    }

    if (!submittedAthleteSlug || !submittedProfileImageId) {
        restoreGuessControls('We could not verify which profile picture you saw. Please reopen this profile.', gmaSubmitBtn);
        return;
    }

    clearGmaEphemera();
    const presentation = beginGmaPresentation(submittedAthleteSlug, submittedProfileImageId);
    const preludePromise = startGmaResultPrelude(presentation);

    gmaCard.setAttribute('aria-busy', 'true');
    gmaCard.classList.add('is-submitting');
    gmaStatus.classList.remove('gma-status--semantic');
    gmaStatus.hidden = false;
    gmaStatus.textContent = 'Submitting your guess…';
    focusGmaControl(gmaStatus);
    gmaActions.classList.add('gma-actions-hide');
    gmaActions.inert = true;
    gmaRange.disabled = true;
    gmaRange.style.pointerEvents = 'none';
    setGmaRangeResultState(true);
    gmaSubmitBtn.disabled = true;

    try {
        const query = new URLSearchParams({
            athleteName: presentation.athleteSlug,
            profileImageId: presentation.profileImageId,
            ageGuess: String(userGuess)
        });
        const attempt = await window.beginFormSubmission('age-guess', query.toString());
        const ticket = await getGmaTicket(presentation.athleteSlug, presentation.profileImageId);
        const { response, body: result } = await attempt.post(`/api/Guess/athlete-age?${query}`, null,
            reply => reply.status === 200 ? reply.json() : null, ticket ? { 'X-Guess-Ticket': ticket } : {});

        if (response.status === 409) {
            // The server must not disclose actual age for a portrait that is
            // no longer current. Reload the athlete snapshot and let the
            // visitor judge the replacement image before retrying.
            if (!isCurrentGmaPresentation(presentation)) return;
            cancelGmaPresentation();
            const refreshGeneration = gmaPresentationGeneration;
            clearGmaEphemera();
            const refreshed = typeof window.refreshAthleteAfterStaleGuess === 'function'
                && await window.refreshAthleteAfterStaleGuess(presentation.athleteSlug);
            if (!refreshed && refreshGeneration === gmaPresentationGeneration
                && modalContent.dataset.athleteSlug === presentation.athleteSlug
                && modalContent.dataset.profileImageId === presentation.profileImageId) {
                restoreGuessControls('The profile picture changed. Reopen this profile and try again.', gmaSubmitBtn);
            }
            return;
        }

        if (response.status !== 200) {
            throw new Error(`Guess submission failed with status ${response.status}`);
        }

        const realAge = result?.actualAge;
        if (!Number.isInteger(realAge) || realAge <= 0 || typeof result.guessAccepted !== 'boolean' || result.success === false ||
            ('profileImageId' in result && result.profileImageId !== submittedProfileImageId.toLowerCase())) {
            throw new Error('Invalid guess result for this portrait');
        }
        attempt.confirmed();

        // GuessAccepted describes inclusion in the public Crowd Age aggregate, not whether
        // the player completed the game. Always reveal a successful response: asking the
        // player to revise after the server has disclosed the real age creates a dead end
        // and would let a filtered guess be replaced with a knowingly correct one.
        const isFirstGuess = result.guessAccepted === true && result.previousCrowdAge === null;
        const userError = Math.abs(realAge - userGuess);
        const beatCrowd = Number.isFinite(result.previousCrowdAge)
            && userError < Math.abs(realAge - result.previousCrowdAge);
        const guessState = {
            value: userGuess,
            skipped: false,
            first: isFirstGuess,
            exact: userError === 0,
            beatCrowd
        };

        // The accepted result is durable before any presentation work. A reload, tab switch,
        // or newly opened athlete must never lose or misattribute this completed round.
        if (window.LwcGuessState?.get(presentation)?.value != null) {
            if (isCurrentGmaPresentation(presentation)) leaveCompletedGmaRound(presentation.athleteSlug, presentation.profileImageId);
            return;
        }
        persistGmaGuessState(presentation.athleteSlug, presentation.profileImageId, guessState);
        if (userError === 0
            && window.proDiscounts
            && typeof window.proDiscounts.setPerfectGuessMarker === 'function') {
            try {
                window.proDiscounts.setPerfectGuessMarker();
            } catch (error) {
                console.warn('Could not persist the perfect Guess My Age marker.', error);
            }
        }

        if (!isCurrentGmaPresentation(presentation)) return;
        updateAthleteCrowdAge(presentation.athleteSlug, result.crowdAge, result.crowdCount);
        try {
            updateYourGuess();
        } catch (profileRefreshError) {
            // The profile comparison row is optional presentation. Storage may become
            // unavailable after the accepted result was persisted best-effort; that must
            // not turn a successful server response into a retryable submission failure.
            console.warn('Could not refresh the Guess My Age profile row.', profileRefreshError);
        }

        gmaCard.classList.remove('is-submitting');
        gmaCard.classList.add('is-revealing');
        const reactionKind = userGuess === realAge
            ? 'exact'
            : userGuess < realAge
                ? 'younger'
                : 'older';
        const reactionCopy = reactionKind === 'exact'
            ? 'Right on the nose.'
            : reactionKind === 'younger'
                ? 'You guessed younger — high five.'
                : 'You guessed older — oof.';
        const outcomeCopy = userError === 0
            ? ' Bullseye!'
            : isFirstGuess
                ? ' First accepted guess!'
                : beatCrowd
                    ? ' You beat the crowd!'
                    : '';
        gmaStatus.classList.add('gma-status--semantic');
        gmaStatus.textContent = `Your guess: ${userGuess}.`;
        gmaCard.removeAttribute('aria-busy');
        modalContent.classList.add('gma-result-ready');

        const preludeCompleted = await preludePromise;
        if (!preludeCompleted || !isCurrentGmaPresentation(presentation)) return;

        const realBubble = document.createElement('span');
        realBubble.id = 'gmaRealBubble';
        realBubble.className = 'gma-real-bubble';
        realBubble.setAttribute('aria-hidden', 'true');
        gmaSliderWrap.appendChild(realBubble);

        gmaBubble.classList.add('gma-bubble-inactive');
        if (userError) {
            try {
                gmaMiss = makeGmaMiss(userGuess, realAge);
            } catch (error) {
                // Optional art cannot turn a completed guess into a retry.
                console.warn('Could not prepare the Guess My Age reaction.', error);
            }
        }
        const revealCompleted = await animateActualAgeReveal(
            realBubble,
            userGuess,
            realAge,
            presentation);
        if (!revealCompleted || !isCurrentGmaPresentation(presentation)) return;

        cancelGmaMotionEphemera();
        // All players get the answer and its reactions on the same beat.
        gmaCard.dataset.gmaReaction = reactionKind;
        gmaStatus.textContent = `Actual age: ${realAge}. Your guess: ${userGuess}. ${reactionCopy}${outcomeCopy}`;
        focusGmaCloseControl();
        showGmaGap(userGuess, realAge, isFirstGuess ? 'first' : beatCrowd ? 'crowd' : 'plain');
        keepGmaFocusInView();

        const outcomeDwell = userError === 0 && !prefersReducedGmaMotion()
            ? 16000
            : 5000;
        try {
            showGmaReaction(reactionKind);
            gmaMiss?.land();
            if (userError === 0) {
                gmaCard.classList.add('celebrate-exact');
                popBanner(true, false, outcomeDwell);
                spawnGmaCelebration('exact', presentation);
            } else if (isFirstGuess || beatCrowd) {
                // The stamp and the scene share the button row. Give each a turn.
                if (beatCrowd) gmaCard.classList.add('celebrate-better');
                popBanner(false, isFirstGuess, outcomeDwell, gmaMiss?.play);
                spawnGmaCelebration(isFirstGuess ? 'first' : 'crowd');
            } else {
                gmaMiss?.play();
            }
        } catch (presentationError) {
            // The server result and local completion are already durable. A decorative
            // renderer failure must never turn that success back into a retryable error.
            cancelGmaExactJackpot();
            cancelGmaMotionEphemera();
            document.querySelectorAll('.gma-celebration-spark, .gma-exact-jackpot')
                .forEach(element => element.remove());
            modalContent.classList.remove('gma-exact-takeover');
            console.warn('Could not play the Guess My Age celebration.', presentationError);
        }

        scheduleGmaExit(
            presentation.athleteSlug,
            presentation.profileImageId,
            presentation.generation,
            outcomeDwell);
    } catch (error) {
        if (!isCurrentGmaPresentation(presentation)) return;
        cancelGmaPresentation();
        console.error('Error submitting guess:', error);
        restoreGuessControls('We could not submit your guess. Please try again.', gmaSubmitBtn);
    }
});

// bind hideCard to _all_ ghost buttons (Skip & Skip All)
gmaActions.querySelectorAll('.gma-btn--ghost')
    .forEach(btn => btn.addEventListener('click', hideCard));
function hideCard(e) {
    // if they clicked “Skip All”, set global flag
    const isSkipAll = e.currentTarget.id === 'gmaSkipAll';
    if (isSkipAll) {
        window.LwcGuessState?.skipAll();
    }

    const modalContent = document.querySelector('#detailsModal .modal-content');
    const athleteSlug = modalContent.dataset.athleteSlug;
    const profileImageId = modalContent.dataset.profileImageId;
    window.LwcGuessState?.ensureSkipped({ athleteSlug, profileImageId });
    leaveCompletedGmaRound(athleteSlug, profileImageId);
}

function popBanner(isExact, isFirst, outcomeDwell, onHidden) {
    gmaBannerController?.cancel();
    const b = document.createElement('div');
    b.setAttribute('aria-hidden', 'true');
    b.classList.add('gma-pop-banner');
    if (isExact) {
        b.classList.add('gma-pop-banner--golden');
    }

    const bannerCopy = document.createElement('span');
    bannerCopy.textContent = isExact
        ? 'Bullseye!'
        : isFirst
            ? 'First accepted guess!'
            : 'You beat the crowd!';
    b.classList.add(isExact ? 'gma-pop-banner--exact' : isFirst ? 'gma-pop-banner--first' : 'gma-pop-banner--crowd');
    bannerCopy.className = 'gma-pop-banner-copy';
    // The marks land a beat after the stamp, one from each side.
    const mark = (glyph, side) => {
        const element = document.createElement('span');
        element.className = `gma-pop-banner-mark gma-pop-banner-mark--${side}`;
        element.textContent = glyph;
        return element;
    };
    b.append(
        mark(isExact ? '🎯' : isFirst ? '🥇' : '🎉', 'start'),
        bannerCopy,
        mark(isExact ? '🎯' : isFirst ? '🥇' : '🏆', 'end'));

    gmaPayoffRegion.replaceChildren(b);
    let frame = window.requestAnimationFrame(() => {
        frame = 0;
        b.classList.add('show');
    });
    let hideTimer = 0;
    let removeTimer = 0;
    const cancel = () => {
        window.cancelAnimationFrame(frame);
        window.clearTimeout(hideTimer);
        window.clearTimeout(removeTimer);
        b.removeEventListener('animationend', dismiss);
        b.remove();
        if (gmaBannerController?.cancel === cancel) gmaBannerController = null;
    };
    const dismiss = event => {
        if (event && event.target !== b) return;
        cancel();
        onHidden?.();
    };
    gmaBannerController = { cancel };

    const bannerDwell = prefersReducedGmaMotion()
        ? 1200
        : onHidden ? 2000 : Math.max(2000, outcomeDwell - 600);
    hideTimer = window.setTimeout(() => {
        hideTimer = 0;
        b.classList.add('hide');
        b.addEventListener('animationend', dismiss);
        removeTimer = window.setTimeout(dismiss, 600);
    }, bannerDwell);

}

function setGuessMyAgeParam(active) {
    const url = new URL(window.location.href);
    if (active) url.searchParams.set('guessmyage', '1');
    else url.searchParams.delete('guessmyage');
    history.replaceState(history.state || {}, "", url.toString());
}
