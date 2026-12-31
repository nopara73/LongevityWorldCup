function getStorageItem(storageName, key) {
    try {
        return window[storageName].getItem(key);
    } catch (_) {
        return null;
    }
}

function setStorageItem(storageName, key, value) {
    try {
        window[storageName].setItem(key, value);
    } catch (_) {
    }
}

function removeStorageItem(storageName, key) {
    try {
        window[storageName].removeItem(key);
    } catch (_) {
    }
}

function getSessionItem(key) { return getStorageItem('sessionStorage', key); }
function getLocalItem(key) { return getStorageItem('localStorage', key); }
function setLocalItem(key, value) { setStorageItem('localStorage', key, value); }
function removeSessionItem(key) { removeStorageItem('sessionStorage', key); }
function removeLocalItem(key) { removeStorageItem('localStorage', key); }

function normalizeContactEmail(value) {
    if (typeof value !== 'string') return null;
    let contactEmail = (value || '').trim();
    if (!contactEmail) return null;
    const bracketedEmail = /<([^<>]+)>/.exec(contactEmail);
    if (bracketedEmail) {
        contactEmail = bracketedEmail[1].trim();
    }
    if (/^mailto:/i.test(contactEmail)) {
        contactEmail = contactEmail.replace(/^mailto:/i, '').split('?')[0].trim();
    }

    const emailInput = document.createElement('input');
    emailInput.type = 'email';
    emailInput.value = contactEmail;
    return emailInput.validity.valid ? contactEmail : null;
}

function parsePendingPaymentInvoice(value, clearMalformedInvoice) {
    if (!value) return null;

    try {
        const parsed = JSON.parse(value);
        if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
            const invoiceId = typeof parsed.invoiceId === 'string' ? parsed.invoiceId.trim() : '';
            if (invoiceId) {
                return { ...parsed, invoiceId };
            }
        }
    } catch (_) {
    }

    clearMalformedInvoice();
    return null;
}

function readReviewInvoice(storage, key) {
    const invoice = parsePendingPaymentInvoice(getStorageItem(storage, key), () => removeStorageItem(storage, key));
    if (!invoice) return null;
    // A different submission (including one in another tab) may still have a checkout.
    if (requestedReviewSource === 'proof-upload' && invoice.submissionType === 'application') return null;
    const submissionId = normalizeOptionalString(invoice.submissionId);
    if (waitingApplication) {
        return receiptId && invoice.waitId === receiptId && invoice.submissionType === 'application' ? invoice : null;
    }
    if (receiptId && submissionId !== receiptId) return null;
    if (receiptId && invoice.submissionType && reviewReceipt.kind && invoice.submissionType !== reviewReceipt.kind) return null;
    return invoice;
}

function readPendingPaymentInvoice() {
    const invoice = readReviewInvoice('sessionStorage', PENDING_PAYMENT_INVOICE_KEY);
    if (invoice || (savedReview && !waitingApplication)) return invoice;

    // A checkout can return in a fresh tab. Adopt the shared handoff once.
    // Reload and Back must stay with this tab even after payment clears it.
    const sharedInvoice = readReviewInvoice('localStorage', PENDING_PAYMENT_INVOICE_STORAGE_KEY);
    if (sharedInvoice && !waitingApplication) setStorageItem('sessionStorage', PENDING_PAYMENT_INVOICE_KEY, JSON.stringify(sharedInvoice));
    return sharedInvoice;
}

function readStoredContactEmail() {
    const pendingContactEmail = normalizeContactEmail(pendingPaymentInvoice && pendingPaymentInvoice.accountEmail);
    if (waitingApplication) {
        return pendingContactEmail || normalizeContactEmail(reviewReceipt?.contact);
    }
    if (pendingPaymentInvoice && 'accountEmail' in pendingPaymentInvoice && !pendingContactEmail) {
        // A result can have no contact. Keep that true after the invoice clears.
        removeSessionItem('contactEmail');
        return null;
    }
    if (pendingContactEmail) {
        // The paid invoice is cleared. Keep its destination in this tab for reload.
        setStorageItem('sessionStorage', 'contactEmail', pendingContactEmail);
        if (normalizeContactEmail(getLocalItem('contactEmail')) === pendingContactEmail) removeLocalItem('contactEmail');
        return pendingContactEmail;
    }

    const sessionContactEmail = normalizeContactEmail(getSessionItem('contactEmail'));
    // A profile edit or result must never borrow another tab's review address.
    if (sessionContactEmail || savedReview || isEditRequest || isNewResultsUploaded) return sessionContactEmail;

    const localContactEmail = normalizeContactEmail(getLocalItem('contactEmail'));
    if (localContactEmail) {
        setStorageItem('sessionStorage', 'contactEmail', localContactEmail);
        return localContactEmail;
    }

    removeSessionItem('contactEmail');
    removeLocalItem('contactEmail');
    return null;
}

const PENDING_PAYMENT_INVOICE_KEY = "pendingPaymentInvoice";
const PENDING_PAYMENT_INVOICE_STORAGE_KEY = "pendingPaymentInvoicePersistent";

function normalizeReviewSource(value) {
    return value === "proof-upload" || value === "edit-profile" ? value : null;
}

function normalizeOptionalString(value) {
    return typeof value === "string" && value.trim() ? value.trim() : null;
}

function normalizeSubmissionTypeReviewSource(value) {
    if (value === "result") return "proof-upload";
    if (value === "edit") return "edit-profile";
    return null;
}

function readReviewHandoffSource() {
    if (waitingApplication) return null;
    if (savedReview) return normalizeReviewSource(savedReview.source);
    // Leaving an earlier confirmation alert can strand its came-from marker.
    // The latest receipt identifies the submission, including a full application.
    if (receiptId && ["application", "result", "edit"].includes(reviewReceipt.kind)) {
        return normalizeSubmissionTypeReviewSource(reviewReceipt.kind);
    }
    return normalizeReviewSource(getSessionItem("came-from"));
}

const receiptRecord = getSessionItem('reviewSubmission');
const reviewParams = new URLSearchParams(window.location.search);
const waitingApplication = reviewParams.get('from') === 'waiting-application';
// The initial view is synchronous. Opening an applicant's row must leave
// this tab's latest result or edit receipt and its contact untouched.
const waitingRecord = waitingApplication ? getLocalItem('applicationInReview') : null;
let reviewReceipt = null;
if (waitingApplication) {
    try {
        const wait = JSON.parse(waitingRecord);
        const age = Date.now() - wait?.sentAt;
        if (typeof wait?.sentAt === 'number' && age >= 0 && age < 45 * 24 * 60 * 60 * 1000
            && normalizeOptionalString(wait.name) && wait.name.length <= 100 && normalizeOptionalString(wait.waitId)) {
            reviewReceipt = { kind: 'application', id: wait.waitId, contact: wait.contact, paymentUnavailable: wait.paymentUnavailable };
        }
    } catch (_) {}
    if (!reviewReceipt) window.location.replace('/play');
} else {
    try { reviewReceipt = JSON.parse(receiptRecord); } catch (_) {}
}
const receiptId = normalizeOptionalString(reviewReceipt?.id);
// A fresh navigation to the same URL can retain the previous history state.
const savedReview = performance.getEntriesByType('navigation')[0]?.type === 'navigate'
    ? null : history.state?.lwcReview;
const superseded = savedReview && savedReview.receiptId !== receiptId;
const requestedReviewSource = normalizeReviewSource(reviewParams.get("from")) || readReviewHandoffSource();
const checkoutUnavailable = requestedReviewSource !== 'edit-profile' && (reviewParams.get('checkout') === 'unavailable'
    || (!superseded && reviewReceipt?.paymentUnavailable === true));
const storedInvoice = superseded || checkoutUnavailable || requestedReviewSource === "edit-profile" ? null : readPendingPaymentInvoice();
const reviewSource = requestedReviewSource
    || normalizeReviewSource(storedInvoice?.reviewSource)
    || normalizeSubmissionTypeReviewSource(storedInvoice?.submissionType);
const isNewResultsUploaded = reviewSource === "proof-upload";
const isEditRequest = reviewSource === "edit-profile";
if (isNewResultsUploaded || isEditRequest) {
    // An existing athlete did not come through Test → Calculate → Submit.
    document.body.classList.remove('entry-journey');
    window.hideMainProgress?.();
}
// Profile edits are free. A browser can still have a checkout for a separate submission.
const pendingPaymentInvoice = isEditRequest ? null : storedInvoice;
// Keep the source after the one-time handoff or invoice clears. Back must not
// borrow a later submission's address or checkout. Never put an email in history.
if (!savedReview) {
    history.replaceState({ ...history.state, lwcReview: { source: reviewSource, receiptId } }, '');
    if (!waitingApplication) removeSessionItem("came-from");
}

const REVIEW_FINISH_ICONS = {
    application: 'fa-trophy',
    result: 'fa-ranking-star',
    edit: 'fa-id-card'
};

function setTrailStep(step, state) {
    const item = document.querySelector(`.application-review-trail [data-step="${step}"]`);
    if (!item) return;
    const crossed = state === 'is-done' && (item.classList.contains('is-waiting') || item.classList.contains('is-current'));
    item.hidden = false;
    item.classList.remove('is-done', 'is-current', 'is-waiting', 'is-failed');
    if (state) item.classList.add(state);
    // A step that was waiting and just finished crosses its line once. The
    // attributes stay: removing them would replay the page's entrance motion.
    if (crossed) {
        item.dataset.applyCrossed = 'true';
        document.querySelector('.application-review-panel')?.setAttribute('data-apply-crossing', 'true');
    }
    return item;
}

const paymentStatus = document.getElementById('review-payment-status');
const pendingPaymentMessage = 'Payment confirmation pending.';

function showPaymentStatus(message) {
    if (paymentStatus.textContent !== message) paymentStatus.textContent = message;
}

const reviewSeal = document.querySelector('.application-review-seal');
const checkoutButton = document.getElementById('reviewCheckout');
const PAYMENT_SEALS = {
    'is-waiting': ['waiting', 'fa-receipt'],
    'is-current': ['current', 'fa-receipt'],
    'is-failed': ['failed', 'fa-xmark']
};

const tabInvoice = getSessionItem(PENDING_PAYMENT_INVOICE_KEY);
const sharedInvoice = getLocalItem(PENDING_PAYMENT_INVOICE_STORAGE_KEY);
const submissionId = normalizeOptionalString(pendingPaymentInvoice?.submissionId);

function sameInvoice(record) {
    const invoice = parsePendingPaymentInvoice(record, () => {});
    return invoice?.invoiceId === pendingPaymentInvoice.invoiceId
        && normalizeOptionalString(invoice.submissionId) === submissionId
        && invoice.submissionType === pendingPaymentInvoice.submissionType;
}

function clearPaidSubmission() {
    if (!submissionId) return;
    if (window.clearPendingApplicationSubmission) {
        window.clearPendingApplicationSubmission(submissionId);
        return;
    }

    // The receipt can appear before the shared module arrives. Clear both
    // recovery paths now, even if the visitor leaves as soon as they see it.
    const pendingKey = 'pendingApplicationSubmission';
    try {
        if (JSON.parse(getLocalItem(pendingKey))?.submissionId === submissionId) removeLocalItem(pendingKey);
    } catch (_) {}

    const retriesKey = 'pendingApplicationIds';
    try {
        const attempts = JSON.parse(getLocalItem(retriesKey));
        if (!Array.isArray(attempts)) return;
        const remaining = attempts.filter(item => item?.submissionId !== submissionId);
        if (remaining.length === attempts.length) return;
        if (remaining.length) setLocalItem(retriesKey, JSON.stringify(remaining));
        else removeLocalItem(retriesKey);
    } catch (_) {}
}

function ownsReview() {
    if (waitingApplication) return getLocalItem('applicationInReview') === waitingRecord;
    return getSessionItem('reviewSubmission') === receiptRecord
        && getSessionItem(PENDING_PAYMENT_INVOICE_KEY) === tabInvoice;
}

const resumable = pendingPaymentInvoice?.canResumeCheckout === true && submissionId
    && pendingPaymentInvoice.submissionType === (isNewResultsUploaded ? 'result' : 'application')
    && (tabInvoice || sharedInvoice) && (!sharedInvoice || sameInvoice(sharedInvoice));

function canResumeCheckout() {
    return resumable && ownsReview() && getLocalItem(PENDING_PAYMENT_INVOICE_STORAGE_KEY) === sharedInvoice;
}

// Browser storage identifies a handoff, never a destination. Only the accepted
// submission receipt can supply the link for this invoice, within its lifetime.
async function fetchCheckoutLink(signal) {
    const response = await fetch('/api/application/submission-status', {
        method: 'POST',
        redirect: 'error',
        cache: 'no-store',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ submissionId }),
        signal
    });
    if (response.status === 404) return null;
    if (response.status !== 200) throw new Error('Checkout unavailable');
    const receipt = await response.json();
    if (receipt?.success !== true || receipt.invoiceId !== pendingPaymentInvoice.invoiceId
        || receipt.paymentRequired !== true
        || (receipt.paymentUnavailable != null && receipt.paymentUnavailable !== false)) return null;

    // Review can run without the shared form module. Validate the fresh link
    // before offering it and again when the visitor continues to checkout.
    const link = normalizeOptionalString(receipt.checkoutLink);
    if (!link) return null;
    try {
        const url = new URL(link, window.location.origin);
        return url.protocol === 'http:' || url.protocol === 'https:' ? url.href : null;
    } catch {
        return null;
    }
}

let paymentStep = null;
let checkoutLink;
let continueRequested = false;

// The payment stop leads: an open checkout is the step to finish, a failed one
// brings the contact route up, and the seal stamps only once payment is done.
function setPaymentStep(state) {
    if (state === paymentStep) return;
    paymentStep = state;
    const item = setTrailStep('payment', state);
    if (state === 'is-failed') item.querySelector('i').className = 'fas fa-circle-xmark';
    const seal = PAYMENT_SEALS[state];
    if (seal) reviewSeal.dataset.state = seal[0];
    else delete reviewSeal.dataset.state;
    reviewSeal.querySelector('i').className = `fas ${seal ? seal[1] : 'fa-check'}`;
    checkoutButton.toggleAttribute('hidden', state !== 'is-current');
    if (state === 'is-failed') {
        const contact = document.querySelector('.application-review-foot .application-review-copy.contact');
        if (contact) paymentStatus.after(contact);
    }
    return item;
}

checkoutButton.addEventListener('click', () => {
    if (paymentStep !== 'is-current' || continueRequested || document.hidden || paymentCheckStopped) return;
    if (!canResumeCheckout()) {
        setPaymentStep('is-waiting');
        return;
    }
    // Join an in-flight check or recheck now, including after the automatic poll limit.
    continueRequested = true;
    checkoutButton.disabled = true;
    checkPendingPayment();
});

function initializeReviewTrail() {
    const kind = isNewResultsUploaded ? 'result' : isEditRequest ? 'edit' : 'application';
    document.querySelector('.application-review-panel').dataset.reviewKind = kind;
    const finishIcon = document.querySelector('.application-review-trail [data-step="finish"] i');
    if (finishIcon) finishIcon.className = `fas ${REVIEW_FINISH_ICONS[kind]}`;
    // A pending invoice adds the payment stop; it waits until the status check confirms it.
    if (checkoutUnavailable || pendingPaymentInvoice) {
        setPaymentStep(checkoutUnavailable ? 'is-failed' : 'is-waiting');
        setTrailStep('review', null);
        showPaymentStatus(checkoutUnavailable
            ? 'This checkout is no longer available. Check your confirmation email.'
            : pendingPaymentMessage);
    }
}

function initializeReviewCopy() {
    if (isNewResultsUploaded) {
        document.getElementById("appReviewText").textContent = "Result review";
        document.getElementById("whatAreWeReviewing").textContent = "your new results";
    }
    else if (isEditRequest) {
        document.getElementById("appReviewText").textContent = "Edit review";
        document.getElementById("whatAreWeReviewing").textContent = "your edit request";
    }

}
initializeReviewCopy();
initializeReviewTrail();
document.addEventListener('DOMContentLoaded', checkPendingPayment);

// Retrieve the contact email
const contactEmail = superseded ? null : readStoredContactEmail();
if (contactEmail) {
    // Insert it into the placeholder
    document.getElementById('contactEmailPlaceholder').textContent = contactEmail;
} else {
    // If no email is found, use a default message
    document.getElementById('contactEmailPlaceholder').classList.add('is-fallback');
    document.getElementById('contactEmailPlaceholder').textContent = isNewResultsUploaded || isEditRequest
        ? 'the email address you provided'
        : 'the email address you provided with your application';
}

// Result and edit return routes do not represent a new application.
if (!waitingApplication && !isNewResultsUploaded && !isEditRequest) setLocalItem('hasApplication', 'true');
if (!waitingApplication || reviewReceipt) window.LwcInitialView.complete();

// Arriving here is the milestone: the seal stamps, then the shared burst
// lands on it once per submission.
function celebrateReviewArrival() {
    if (superseded || waitingApplication) return;
    const kind = document.querySelector('.application-review-panel').dataset.reviewKind;
    const id = normalizeOptionalString(pendingPaymentInvoice && (pendingPaymentInvoice.submissionId || pendingPaymentInvoice.invoiceId))
        || (reviewReceipt?.kind === kind ? receiptId : null);
    if (!id) return;
    window.LwcCelebrate?.play(document.querySelector('.application-review-seal'), {
        level: 'burst',
        tone: 'success',
        once: `review:${kind}:${id}`,
        delay: 640
    });
}
// A pending checkout holds the celebration until the payment is confirmed.
if (!checkoutUnavailable && !pendingPaymentInvoice) {
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', celebrateReviewArrival, { once: true });
    else celebrateReviewArrival();
}

let paymentCheckTimer = null;
let paymentCheckAbort = null;
let paymentCheckAttempts = 0;
let paymentCheckStopped = false;
let paymentCheckComplete = false;
const MAX_PAYMENT_CHECKS = 12;

function withdrawCheckout() {
    checkoutLink = undefined;
    continueRequested = false;
    if (checkoutButton.disabled) checkoutButton.disabled = false;
    if (paymentStep === 'is-current') setPaymentStep('is-waiting');
}

function pausePaymentChecks() {
    clearTimeout(paymentCheckTimer);
    paymentCheckTimer = null;
    paymentCheckAbort?.abort();
    paymentCheckAbort = null;
    withdrawCheckout();
}

window.addEventListener('storage', event => {
    if (waitingApplication && !ownsReview()) {
        pausePaymentChecks();
        window.location.replace('/play');
        return;
    }
    if (!resumable || paymentCheckComplete
        || (event.key !== null && event.key !== PENDING_PAYMENT_INVOICE_STORAGE_KEY)) return;
    const current = getLocalItem(PENDING_PAYMENT_INVOICE_STORAGE_KEY);
    if (current === sharedInvoice) return;
    if (current) {
        // A replacement belongs to another handoff. Don't poll it or follow it.
        pausePaymentChecks();
    } else {
        // A second tab may have confirmed payment. Join any check already in flight.
        withdrawCheckout();
        paymentCheckAttempts = 0;
        checkPendingPayment();
    }
});

window.addEventListener('pagehide', () => {
    paymentCheckStopped = true;
    pausePaymentChecks();
});
window.addEventListener('pageshow', event => {
    if (!event.persisted) return;
    if (waitingApplication && !ownsReview()) {
        window.location.replace('/play');
        return;
    }
    paymentCheckStopped = false;
    paymentCheckAttempts = 0;
    checkPendingPayment();
});
document.addEventListener('visibilitychange', () => {
    if (document.hidden) pausePaymentChecks();
    else if (!paymentCheckStopped) {
        paymentCheckAttempts = 0;
        checkPendingPayment();
    }
});
window.addEventListener('online', () => {
    paymentCheckAttempts = 0;
    checkPendingPayment();
});

async function checkPendingPayment() {
    const pending = pendingPaymentInvoice;
    if (checkoutUnavailable
        || !pending || !pending.invoiceId || paymentCheckStopped || paymentCheckComplete
        || document.hidden || paymentCheckAbort || (!continueRequested && paymentCheckAttempts >= MAX_PAYMENT_CHECKS)) return;

    if (!ownsReview()) {
        pausePaymentChecks();
        return;
    }

    clearTimeout(paymentCheckTimer);
    paymentCheckTimer = null;
    const controller = new AbortController();
    paymentCheckAbort = controller;
    paymentCheckAttempts++;
    const timeout = setTimeout(() => controller.abort(), 12000);

    try {
        const response = await fetch('/api/application/payment-status', {
            method: 'POST',
            redirect: 'error',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ invoiceId: pending.invoiceId, submissionId }),
            signal: controller.signal
        });
        if (response.status !== 200) throw new Error('Payment status unavailable');
        const result = await response.json();
        if (paymentCheckAbort !== controller) return;
        if (controller.signal.aborted || !ownsReview()) throw new Error('Payment check expired');
        if (!result || result.success === false || result.checkedInvoice !== true || typeof result.isPaid !== 'boolean') {
            throw new Error('Payment status unconfirmed');
        }

        const status = typeof result.status === 'string' ? result.status.trim().toLowerCase() : '';
        // The server also recognizes recorded payments on expired invoices.
        if (result.isPaid === true) {
            paymentCheckComplete = true;
            const paidStep = setPaymentStep('is-done');
            window.LwcCelebrate?.play(paidStep && paidStep.querySelector('.application-review-step'), {
                level: 'rise',
                tone: 'success',
                once: `payment:${pending.invoiceId}`,
                delay: 260
            });
            celebrateReviewArrival();
            setTrailStep('review', 'is-current');
            showPaymentStatus('Payment confirmed. Awaiting review.');
            // Clear only the invoice this page verified; another tab may have stored a newer one.
            for (const [storage, key] of [['sessionStorage', PENDING_PAYMENT_INVOICE_KEY], ['localStorage', PENDING_PAYMENT_INVOICE_STORAGE_KEY]]) {
                if (sameInvoice(getStorageItem(storage, key))) removeStorageItem(storage, key);
            }
            clearPaidSubmission();
        } else if (['expired', 'invalid', 'failed', 'cancelled', 'canceled'].includes(status)) {
            paymentCheckComplete = true;
            setPaymentStep('is-failed');
            showPaymentStatus('Payment was not confirmed: ' + status + '.');
        } else {
            const open = status === 'new' && canResumeCheckout();
            if (open && (checkoutLink === undefined || continueRequested)) {
                const link = await fetchCheckoutLink(controller.signal);
                if (paymentCheckAbort !== controller) return;
                if (controller.signal.aborted) throw new Error('Checkout check expired');
                if (!canResumeCheckout()) {
                    withdrawCheckout();
                    return;
                }
                checkoutLink = checkoutLink && checkoutLink !== link ? null : link;
            }
            if (!open) checkoutLink = undefined;
            setPaymentStep(open && checkoutLink ? 'is-current' : 'is-waiting');
            showPaymentStatus(pendingPaymentMessage);
            if (continueRequested && open && checkoutLink) window.location.assign(checkoutLink);
        }
    } catch (_) {
        if (!paymentCheckStopped && paymentCheckAbort === controller) {
            checkoutLink = undefined;
            setPaymentStep('is-waiting');
            showPaymentStatus('Payment confirmation unavailable. Awaiting confirmation.');
        }
    } finally {
        clearTimeout(timeout);
        if (paymentCheckAbort === controller) {
            if (paymentCheckComplete || paymentCheckAttempts >= MAX_PAYMENT_CHECKS) checkoutLink = undefined;
            continueRequested = false;
            if (checkoutButton.disabled) checkoutButton.disabled = false;
            paymentCheckAbort = null;
            if (!paymentCheckStopped && !paymentCheckComplete && !document.hidden && paymentCheckAttempts < MAX_PAYMENT_CHECKS) {
                paymentCheckTimer = setTimeout(checkPendingPayment, paymentCheckAttempts < 6 ? 5000 : 30000);
            }
        }
    }
}
