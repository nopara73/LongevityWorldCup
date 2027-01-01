import { PROOF_CHECKLIST_ORDER, hasFiniteBiomarkerValue, isProofObject } from './athlete-status.js';

interface ResultProofReturn {
    labels: string[];
    checked: string[];
    portrait?: string | undefined;
    stage: number;
    save: () => Promise<boolean>;
    changed: (labels: Map<string, string>) => Promise<boolean>;
    hasUnsubmittedProofs: () => boolean;
    canReload: () => boolean;
    finish: () => void;
}

interface ProofUploadSetupOptions {
    resultReturn?: ResultProofReturn;
    redactionScope?: string;
    cameraButton?: HTMLButtonElement | null;
    cameraInput?: HTMLInputElement | null;
    isActive?: () => boolean;
    shouldWarnBeforeLeaving?: () => boolean;
}

interface ProofFileRejectedTrackOptions {
    component: string;
    outcome: string;
    errorCode: string;
    metadata: Required<Pick<
        LwcSiteStatisticsMetadata,
        "fileCountBucket" | "fileTypeBucket" | "fileSizeBucket"
    >>;
}

interface PdfViewport {
    width: number;
    height: number;
    convertToViewportPoint?: (x: number, y: number) => [number, number];
}

interface PdfPage {
    getViewport: (options: { scale: number }) => PdfViewport;
    render: (options: { canvasContext: CanvasRenderingContext2D; viewport: PdfViewport }) => { promise: Promise<void>; cancel?: () => void };
    getTextContent?: () => Promise<{ items: { str?: string; transform?: number[]; width?: number; height?: number }[] }>;
    getOperatorList?: () => Promise<{ fnArray: number[]; argsArray: (unknown[] | null)[] }>;
}

export interface PdfDocument {
    numPages: number;
    fingerprints?: (string | null)[];
    getPage: (pageNumber: number) => Promise<PdfPage>;
    destroy?: () => Promise<void>;
}

export interface PdfJsLibrary {
    OPS?: Record<string, number>;
    getDocument: (options: { data: ArrayBuffer }) => {
        promise: Promise<PdfDocument>;
        onPassword: ((reply: (password: string | Error) => void, reason: number) => void) | null;
        destroy: () => Promise<void>;
    };
    PasswordResponses: { INCORRECT_PASSWORD: number };
    GlobalWorkerOptions?: { workerSrc: string };
}

interface ProofHelpersWindowApi {
    pastedUploadFiles: (event: ClipboardEvent) => FileList | null;
    clearProofRedactionDraft: (scope: string) => Promise<void>;
    getMainProofInstructionsInnerHTML: () => string;
    getSubProofInstructionsInnerHTML: () => string;
    isAthletePro: (athlete: unknown) => boolean;
    getResultPanelStatus: (draws: unknown, approved: unknown) => ResultPanelStatus;
    getProofChecklistLabelsFromSession: () => string[];
    keepProofPages: (scope: string, pages: readonly string[], labels?: readonly string[], portrait?: string,
        masks?: readonly (ProofMaskRecord | undefined)[]) => Promise<boolean>;
    prepareResultProofs: (name: string, images: string[], tracker: HTMLElement, submit: HTMLButtonElement) => Promise<ResultProofReturn>;
    prepareApplicationProofs: (images: string[], tracker: HTMLElement, submit: HTMLButtonElement,
        application: { portrait: () => string | null; stage: () => number }) => Promise<ResultProofReturn>;
    returnFromProofs?: () => Promise<void>;
    takeKeptProofPages: (scope: string, labels?: string[]) => Promise<string[]>;
    setupProofUploadHTML: (
        nextButton: HTMLButtonElement,
        uploadProofButton: HTMLButtonElement,
        proofPicInput: HTMLInputElement,
        proofImageContainer: HTMLElement,
        proofPics: string[],
        biomarkerChecklistContainer: HTMLElement | null,
        biomarkers: readonly string[],
        options?: ProofUploadSetupOptions
    ) => void;
    updateProofUploadButtons: (
        nextButton: HTMLButtonElement,
        uploadProofButton: HTMLButtonElement,
        cameraButton?: HTMLButtonElement | null
    ) => void;
}

declare global {
    interface Window extends ProofHelpersWindowApi {
        pdfjsLib?: PdfJsLibrary;
        customAlert: (message: string) => Promise<unknown>;
        showLoading: () => void;
        hideLoading: () => void;
    }
}

window.getMainProofInstructionsInnerHTML = function (): string {
    return "Upload <strong>proofs</strong> showing each submitted biomarker, the collection date, and the lab or report source (e.g., screenshots of PDF results or photos of physical documents)";
}

window.getSubProofInstructionsInnerHTML = function (): string {
    return "If your upload shows your name, it stays visible on the <strong>public</strong> proof. We hide personal addresses. We may use the payer’s name and address privately for a required invoice if they are visible on your upload. You can cover personal details before uploading.";
}

type ProofBiomarkerKey = typeof PROOF_CHECKLIST_ORDER[number];

// Labels match bortz-age.html card headers.
var PROOF_CHECKLIST_PROPERTY_TO_LABEL: Readonly<Record<ProofBiomarkerKey, string>> = {
    Wbc1000cellsuL: 'White blood cell count (WBC)',
    LymPc: 'Lymphocytes',
    NeutrophilPc: 'Neutrophils',
    MonocytePc: 'Monocytes',
    Rbc10e12L: 'Red blood cell count (RBC)',
    McvFL: 'Mean corpuscular volume (MCV)',
    MchPg: 'Mean corpuscular hemoglobin (MCH)',
    RdwPc: 'Red cell distribution width (RDW)',
    AlbGL: 'Albumin',
    AltUL: 'Alanine aminotransferase (ALT)',
    AlpUL: 'Alkaline phosphatase (ALP)',
    GgtUL: 'GGT',
    UreaMmolL: 'Urea',
    CreatUmolL: 'Creatinine',
    CystatinCMgL: 'Cystatin C',
    GluMmolL: 'Glucose',
    Hba1cMmolMol: 'Hemoglobin A1c (HbA1c)',
    CholesterolMmolL: 'Total cholesterol',
    ApoA1GL: 'Apolipoprotein A1 (ApoA1)',
    CrpMgL: 'C-reactive protein (CRP)',
    ShbgNmolL: 'Sex hormone-binding globulin (SHBG)',
    VitaminDNmolL: 'Vitamin D (25-OH)'
};

var PROOF_CONTEXT_CHECKLIST_LABELS = ['Collection date', 'Lab/report source'];

interface ResultPanelStatus {
    valid: boolean;
    pheno: boolean;
    bortz: boolean;
}

const phenoKeys: readonly ProofBiomarkerKey[] = [
    'AlbGL', 'CreatUmolL', 'GluMmolL', 'CrpMgL', 'Wbc1000cellsuL', 'LymPc', 'McvFL', 'RdwPc', 'AlpUL'
];

// Proofs must cover new measurements. For scores we can also count
// measurements approved for this athlete on the same lab day.
window.getResultPanelStatus = function (draws, approved) {
    const invalid = { valid: false, pheno: false, bortz: false };
    if (!Array.isArray(draws) || draws.length === 0) return invalid;
    let pheno = true;
    let bortz = true;
    for (const entry of draws) {
        if (!isProofObject(entry)) return invalid;
        const date: unknown = Reflect.get(entry, 'Date');
        if (typeof date !== 'string' || window.biomarkerTestDay(date) !== date) return invalid;
        const submitted = (key: ProofBiomarkerKey) => hasFiniteBiomarkerValue(Reflect.get(entry, key));
        if (!PROOF_CHECKLIST_ORDER.some(submitted)) return invalid;
        const saved = Array.isArray(approved) ? approved.filter((previous: unknown) =>
            isProofObject(previous) && window.biomarkerTestDay(Reflect.get(previous, 'Date')) === date) : [];
        const available = (key: ProofBiomarkerKey) => submitted(key)
            || saved.some((previous: object) => hasFiniteBiomarkerValue(Reflect.get(previous, key)));
        pheno &&= phenoKeys.every(available);
        bortz &&= pheno && PROOF_CHECKLIST_ORDER.every(available);
    }
    return { valid: true, pheno, bortz };
};

function getProofSessionItem(key: string): string | null {
    try {
        return window.sessionStorage.getItem(key);
    } catch (_) {
        return null;
    }
}

/**
 * Build Proof Tracker checklist labels from sessionStorage.biomarkerData.
 * Only includes biomarkers present in the latest entry (valid number).
 * Order follows bortz-age.html UI (card order in DOM).
 * @returns {string[]} Array of display labels in canonical order.
 */
window.getProofChecklistLabelsFromSession = function (): string[] {
    try {
        var raw = getProofSessionItem('biomarkerData');
        if (!raw) return [];
        var data: unknown = JSON.parse(raw);
        var biomarkers = isProofObject(data) ? Reflect.get(data, 'Biomarkers') : null;
        var latest: unknown = Array.isArray(biomarkers) ? biomarkers[0] || {} : {};
        var labels: string[] = [];
        for (var i = 0; i < PROOF_CHECKLIST_ORDER.length; i++) {
            var prop = PROOF_CHECKLIST_ORDER[i];
            if (prop === undefined) continue;
            var val = isProofObject(latest) ? Reflect.get(latest, prop) : undefined;
            if (hasFiniteBiomarkerValue(val)) {
                var label = PROOF_CHECKLIST_PROPERTY_TO_LABEL[prop];
                if (label) labels.push(label);
            }
        }
        return labels.length > 0 ? PROOF_CONTEXT_CHECKLIST_LABELS.concat(labels) : labels;
    } catch (e) {
        return [];
    }
};

// Only measured fields in this submission get annotations.
function readProofChecklistValues(): Map<string, string> {
    const values = new Map<string, string>();
    try {
        const data: unknown = JSON.parse(getProofSessionItem('biomarkerData') || 'null');
        const biomarkers = isProofObject(data) ? Reflect.get(data, 'Biomarkers') : null;
        const latest: unknown = Array.isArray(biomarkers) ? biomarkers[0] : null;
        if (!isProofObject(latest)) return values;
        const date = Reflect.get(latest, 'Date');
        if (typeof date === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(date)) {
            values.set(PROOF_CONTEXT_CHECKLIST_LABELS[0]!, new Date(date + 'T00:00:00Z').toLocaleDateString(undefined,
                { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }));
        }
        const sheet: unknown = JSON.parse(getProofSessionItem('biomarkerSheet') || 'null');
        if (!isProofObject(sheet) || Reflect.get(sheet, 'date') !== date) return values;
        const fields = Reflect.get(sheet, 'fields');
        if (!isProofObject(fields)) return values;
        for (const key of PROOF_CHECKLIST_ORDER) {
            if (!hasFiniteBiomarkerValue(Reflect.get(latest, key))) continue;
            const value = Reflect.get(fields, key);
            if (typeof value === 'string' && value.trim()) values.set(PROOF_CHECKLIST_PROPERTY_TO_LABEL[key], value);
        }
    } catch (_) { /* Values only annotate the tracker. */ }
    return values;
}

function getProofFileExtension(file: File | null | undefined): string {
    const name = file && typeof file.name === 'string' ? file.name.toLowerCase() : '';
    const dotIndex = name.lastIndexOf('.');
    return dotIndex >= 0 ? name.slice(dotIndex + 1) : '';
}

function isProofPdfFile(file: File | null | undefined): boolean {
    const type = file && typeof file.type === 'string' ? file.type.toLowerCase() : '';
    return type === 'application/pdf' || getProofFileExtension(file) === 'pdf';
}

function isSupportedProofFile(file: File | null | undefined): file is File {
    if (!file) return false;

    const type = typeof file.type === 'string' ? file.type.toLowerCase() : '';
    const extension = getProofFileExtension(file);
    return type === 'application/pdf'
        || type.startsWith('image/')
        || extension === 'pdf'
        || extension === 'jpg'
        || extension === 'jpeg'
        || extension === 'png'
        || extension === 'webp'
        || extension === 'heic'
        || extension === 'heif';
}

function trackProofFileRejected(
    errorCode: string,
    files: Iterable<File> | ArrayLike<File> | null | undefined
): void {
    const stats = window.LwcSiteStats;
    if (!stats || typeof stats.track !== 'function') return;

    const rejectedFiles = Array.from(files || []);
    const first = rejectedFiles[0] || null;
    stats.track('proof_file_rejected', {
        component: 'proof_upload',
        outcome: 'rejected',
        errorCode: errorCode || 'client_rejected',
        metadata: {
            fileCountBucket: typeof stats.countBucket === 'function' ? stats.countBucket(rejectedFiles.length) : String(rejectedFiles.length),
            fileTypeBucket: typeof stats.fileTypeBucket === 'function' ? stats.fileTypeBucket(first) : 'unknown',
            fileSizeBucket: typeof stats.fileSizeBucket === 'function' ? stats.fileSizeBucket(first) : 'unknown'
        }
    } satisfies ProofFileRejectedTrackOptions);
}

const proofReviews = new WeakMap<HTMLElement, ProofReview>();
// The review that shows each page list, so the page keeps its layout while seats remain.
const proofReviewsByPages = new WeakMap<readonly string[], ProofReview>();
const proofProcessingButtons = new WeakMap<HTMLButtonElement, 'upload' | 'redaction'>();
const proofStepIsActive = new WeakMap<HTMLButtonElement, () => boolean>();
const maxProofImages = 37;

const proofOptimizationOptions = {
    maxSize: 2560,
    quality: 0.88,
    targetMaxBytes: 1.5 * 1024 * 1024
};
let preferredProofCanvasContentType: Promise<'image/webp' | 'image/jpeg'> | null = null;

// Helper to read a File or encoded canvas Blob as a data URL.
const readDataURL: (file: Blob) => Promise<string> = file => new Promise((res, rej) => {
    const r = new FileReader();
    r.onload = () => {
        if (typeof r.result === 'string') {
            res(r.result);
        } else {
            rej(new Error('Proof file could not be read as a data URL.'));
        }
    };
    r.onerror = () => rej(r.error ?? new Error('Proof file could not be read.'));
    r.onabort = () => rej(new Error('Proof file read was aborted.'));
    r.readAsDataURL(file);
});

const encodeCanvasBlob = (
    canvas: HTMLCanvasElement,
    contentType: string,
    quality: number
): Promise<Blob | null> => new Promise(resolve => canvas.toBlob(resolve, contentType, quality));

const resizeProofCanvas = (source: HTMLCanvasElement, scale: number): HTMLCanvasElement => {
    const width = Math.max(1, Math.round(source.width * scale));
    const height = Math.max(1, Math.round(source.height * scale));
    if (width === source.width && height === source.height) return source;

    const resized = document.createElement('canvas');
    resized.width = width;
    resized.height = height;
    const context = resized.getContext('2d');
    if (!context) throw new Error('Canvas context unavailable.');
    context.drawImage(source, 0, 0, width, height);
    return resized;
};

const getPreferredProofCanvasContentType = (): Promise<'image/webp' | 'image/jpeg'> => {
    if (preferredProofCanvasContentType) return preferredProofCanvasContentType;

    preferredProofCanvasContentType = (async () => {
        const probe = document.createElement('canvas');
        probe.width = 1;
        probe.height = 1;
        const webpBlob = await encodeCanvasBlob(
            probe,
            'image/webp',
            proofOptimizationOptions.quality);
        return webpBlob?.type.toLowerCase() === 'image/webp'
            ? 'image/webp'
            : 'image/jpeg';
    })();
    return preferredProofCanvasContentType;
};

async function encodeProofCanvas(canvas: HTMLCanvasElement): Promise<{ source: string; width: number; height: number }> {
    const maxDimension = Math.max(canvas.width, canvas.height);
    let workingCanvas = maxDimension > proofOptimizationOptions.maxSize
        ? resizeProofCanvas(canvas, proofOptimizationOptions.maxSize / maxDimension)
        : canvas;
    const contentType = await getPreferredProofCanvasContentType();
    let lastBlob: Blob | null = null;

    // Try progressively lower quality at each size, then downscale according to
    // the measured excess. This preserves the same bounds as normal image uploads
    // without round-tripping a PDF canvas through createImageBitmap.
    for (let attempt = 0; attempt < 12; attempt++) {
        const qualityStep = attempt % 4;
        const quality = Math.max(0.43, proofOptimizationOptions.quality - qualityStep * 0.15);
        const blob = await encodeCanvasBlob(workingCanvas, contentType, quality);
        if (!blob || blob.type.toLowerCase() !== contentType) {
            throw new Error('Proof canvas could not be encoded in a bounded image format.');
        }

        lastBlob = blob;
        if (blob.size <= proofOptimizationOptions.targetMaxBytes) {
            return { source: await readDataURL(blob), width: workingCanvas.width, height: workingCanvas.height };
        }

        if (qualityStep === 3) {
            const measuredScale = Math.sqrt(proofOptimizationOptions.targetMaxBytes / blob.size) * 0.92;
            const nextScale = Math.min(0.8, Math.max(0.45, measuredScale));
            workingCanvas = resizeProofCanvas(workingCanvas, nextScale);
        }
    }

    throw new Error(
        `Proof canvas remained too large after bounded encoding (${lastBlob?.size ?? 0} bytes).`);
}

const fingerprintProofSource = async (bytes: ArrayBuffer): Promise<string> => {
    if (window.crypto?.subtle) {
        const digest = await window.crypto.subtle.digest('SHA-256', bytes);
        return Array.from(new Uint8Array(digest))
            .map(value => value.toString(16).padStart(2, '0'))
            .join('');
    }

    // Content-based fallback for older embedded browsers. This is a duplicate
    // hint, not a security boundary.
    let hash = 2166136261;
    for (const value of new Uint8Array(bytes)) {
        hash = Math.imul(hash ^ value, 16777619);
    }
    return `${bytes.byteLength}:${(hash >>> 0).toString(16)}`;
};


interface ProofArea { x: number; y: number; width: number; height: number; }

interface PdfMaskPrint {
    content: ProofArea;
    layout: string;
    rendition: string;
    text: string;
}
interface ProofMaskPage { keys: string[]; width: number; height: number; print?: PdfMaskPrint; printDecision?: true; }
interface ProofMaskRecord extends ProofMaskPage { areas: ProofArea[]; }
interface PdfDraftPageIdentity { pixels: string; rendition: string; width: number; height: number; }

function isSavedProofArea(area: ProofArea | undefined, page: { width: number; height: number }): boolean {
    return !!area && Number.isFinite(area.x) && Number.isFinite(area.y) && Number.isFinite(area.width) && Number.isFinite(area.height)
        && area.x >= 0 && area.y >= 0 && area.width > 0 && area.height > 0
        && area.x + area.width <= page.width + .001 && area.y + area.height <= page.height + .001;
}

function bindPrintChoice(page: ProofMaskPage): void {
    page.printDecision = true;
    // A different report can contain precisely the same printed sheet. Remember
    // the decision for the chosen file (also if renamed), never for its visual aliases.
    page.keys = page.keys.filter(key => !key.startsWith('pdf:'));
}

// The tab holds only opaque content keys and rectangle coordinates. A page has
// a file-and-ordinal key and, for complete PDFs, a key for the ordered rendered
// document. The latter also recognizes an unlocked copy without trusting its name.
async function proofMaskStorageKey(scope: string): Promise<string> {
    return 'proofRedactions:v1:' + (scope === 'application' ? scope
        : await fingerprintProofSource(new TextEncoder().encode(scope).buffer));
}

window.clearProofRedactionDraft = async scope => {
    try { sessionStorage.removeItem(await proofMaskStorageKey(scope)); } catch { /* Storage may be disabled. */ }
};

// Each image is sealed separately. Keep one encrypted record per draft, so
// changing a mask does not re-encode the other pages. Only pass its key to
// the next document as the owning document leaves, never to an opener's copy.
interface ProofTicket {
    id: string;
    secret: number[];
    removals?: [previousCount: number, index: number][];
    keep?: string[];
}
interface ProofSnapshot { pages: string[]; labels: string[]; portrait?: string | undefined; }
// Private WebKit sessions can reject Blob writes in IndexedDB. Keep
// reading existing drafts, but store new pages and portraits as bytes.
type SealedProofPage = ArrayBuffer | Blob;
interface SealedProofs { pages: SealedProofPage[]; pageIds: string[]; portrait?: SealedProofPage; }
interface ProofBackup {
    ticket: ProofTicket;
    snapshot: ProofSnapshot;
    pageIds: string[];
    sealed?: SealedProofs;
    ready: Promise<boolean>;
}
const backups = new Map<string, ProofBackup>();

// Keep the connection ready for a last-moment delete of an unsafe snapshot.
let proofConnection: IDBDatabase | undefined;
function openProofKeep(): Promise<IDBDatabase> {
    return new Promise((resolve, reject) => {
        const request = indexedDB.open('lwc-proof-keep', 1);
        const timer = window.setTimeout(() => {
            request.onsuccess = () => request.result.close();
            reject(new Error('Proof storage unavailable'));
        }, 1800);
        request.onupgradeneeded = () => request.result.createObjectStore('pages');
        request.onsuccess = () => {
            window.clearTimeout(timer);
            resolve(request.result);
        };
        request.onerror = () => {
            window.clearTimeout(timer);
            reject(request.error);
        };
    });
}

async function proofStore(action: (store: IDBObjectStore) => IDBRequest | void, restoring = false): Promise<unknown> {
    const db = proofConnection || await openProofKeep();
    try {
        const transaction = db.transaction('pages', 'readwrite');
        const store = transaction.objectStore('pages');
        // Sweep abandoned ciphertext without loading other tabs' reports.
        window.proofRecovery.sweep(store);
        const request = action(store);
        return await new Promise<unknown>((resolve, reject) => {
            const timer = window.setTimeout(() => {
                try { transaction.abort(); } catch { /* Already finished. */ }
            }, 2500);
            transaction.oncomplete = () => {
                window.clearTimeout(timer);
                resolve(request?.result);
            };
            transaction.onabort = () => {
                window.clearTimeout(timer);
                reject(transaction.error);
            };
        });
    } finally {
        // A restore registers its backup only after the read and decryption.
        if ((!backups.size && !restoring) || (proofConnection && proofConnection !== db)) {
            if (proofConnection === db) proofConnection = undefined;
            db.close();
        } else if (!proofConnection) {
            proofConnection = db;
            db.onversionchange = db.onclose = () => {
                if (proofConnection === db) proofConnection = undefined;
                db.close();
            };
        }
    }
}

function deleteProofRecord(id: string): void {
    // A last-page removal or successful submission can be followed immediately
    // by navigation. Let the next document finish the delete if necessary.
    try { sessionStorage.setItem('abandonedProofId', id); } catch { /* Best effort. */ }
    void proofStore(store => store.delete(id)).then(() => {
        if (getProofSessionItem('abandonedProofId') === id) sessionStorage.removeItem('abandonedProofId');
    }).catch(() => { /* The next page will retry. */ });
}

function discardProofPages(scope: string): void {
    const backup = backups.get(scope);
    backups.delete(scope);
    if (backup) deleteProofRecord(backup.ticket.id);
}

async function proofCipher(scope: string, ticket: ProofTicket) {
    const key = await crypto.subtle.importKey('raw', new Uint8Array(ticket.secret), 'AES-GCM', false, ['encrypt', 'decrypt']);
    const additionalData = new TextEncoder().encode(scope);
    return {
        async seal(page: string, label: string, mask?: ProofMaskRecord): Promise<ArrayBuffer> {
            const iv = crypto.getRandomValues(new Uint8Array(12));
            const bytes = new TextEncoder().encode(JSON.stringify([page, label, mask]));
            const encrypted = await crypto.subtle.encrypt({ name: 'AES-GCM', iv, additionalData }, key, bytes);
            const data = new Uint8Array(iv.length + encrypted.byteLength);
            data.set(iv);
            data.set(new Uint8Array(encrypted), iv.length);
            return data.buffer;
        },
        async open(page: SealedProofPage): Promise<[string, string, ProofMaskRecord | undefined]> {
            const data = page instanceof Blob ? await page.arrayBuffer() : page;
            const bytes = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: data.slice(0, 12), additionalData }, key, data.slice(12));
            const [source, label, mask] = JSON.parse(new TextDecoder().decode(bytes));
            if (typeof source !== 'string' || !source.startsWith('data:image/') || typeof label !== 'string') throw new Error('Invalid proof');
            return [source, label, mask ?? undefined];
        }
    };
}

function proofPageIndex(snapshot: ProofSnapshot, position: number, source: string, label: string | undefined): number {
    if (snapshot.pages[position] === source && snapshot.labels[position] === label) return position;
    return snapshot.pages.findIndex((page, i) => page === source && snapshot.labels[i] === label);
}

window.keepProofPages = async (scope, pages, labels = [], portrait, masks) => {
    if (!pages.length) {
        discardProofPages(scope);
        return false;
    }
    const previous = backups.get(scope);
    if (previous && previous.snapshot.portrait === portrait && previous.snapshot.pages.length === pages.length
        && pages.every((page, i) => previous.snapshot.pages[i] === page && previous.snapshot.labels[i] === labels[i])) return previous.ready;
    try {
        const ticket: ProofTicket = previous
            ? { id: previous.ticket.id, secret: previous.ticket.secret }
            : { id: Date.now() + ':' + crypto.randomUUID(), secret: Array.from(crypto.getRandomValues(new Uint8Array(32))) };
        const snapshot = { pages: [...pages], labels: [...labels], portrait };
        // A reload can race a replacement with exactly the same page count.
        // Reuse an opaque ID only for the same pixels and label, never by position.
        const cachedIndices = pages.map((page, i) => previous ? proofPageIndex(previous.snapshot, i, page, labels[i]) : -1);
        const pageIds = cachedIndices.map(index => previous?.pageIds[index] ?? crypto.randomUUID());
        const backup: ProofBackup = { ticket, snapshot, pageIds, ready: Promise.resolve(false) };
        // Removing a page leaves the other pages safely stored. A refresh can
        // race the smaller record's commit, so carry the index for either version.
        if (previous?.sealed && previous.snapshot.portrait === portrait && previous.snapshot.pages.length === pages.length + 1) {
            const old = previous.snapshot;
            const removed = old.pages.findIndex((page, i) => page !== pages[i]);
            if (pages.every((page, i) => {
                const index = i < removed ? i : i + 1;
                return old.pages[index] === page && old.labels[index] === labels[i];
            })) {
                ticket.removals = [...(previous.ticket.removals || []), [old.pages.length, removed]];
                backup.sealed = { ...previous.sealed, pageIds, pages: previous.sealed.pages.filter((_, i) => i !== removed) };
            }
        }
        backups.set(scope, backup);
        backup.ready = (async () => {
            const sealed: SealedProofs = backup.sealed || { pages: [], pageIds };
            if (!backup.sealed) {
                const cipher = await proofCipher(scope, ticket);
                // Work one page at a time even for a large PDF.
                for (const [i, source] of snapshot.pages.entries()) {
                    if (backups.get(scope) !== backup) return false;
                    const cached = previous?.sealed?.pages[cachedIndices[i]!];
                    sealed.pages.push(cached || await cipher.seal(source, labels[i] || '', masks?.[i]));
                }
                if (portrait) sealed.portrait = (previous?.snapshot.portrait === portrait && previous.sealed?.portrait)
                    || await cipher.seal(portrait, '');
            }
            if (backups.get(scope) !== backup) return false;
            await proofStore(store => backups.get(scope) === backup ? store.put(sealed, ticket.id) : undefined);
            if (backups.get(scope) !== backup) return false;
            if (!previous) window.proofRecovery.noteExpiry(ticket.id);
            backup.sealed = sealed;
            delete ticket.removals;
            return true;
        })().catch(() => {
            if (backups.get(scope) === backup) discardProofPages(scope);
            return false;
        });
        return backup.ready;
    } catch {
        discardProofPages(scope);
        return false;
    }
};

async function readProofPages(scope: string, ticket: ProofTicket, restoreTo?: string[]): Promise<ProofSnapshot | null> {
    if (typeof ticket.id !== 'string' || !Array.isArray(ticket.secret) || ticket.secret.length !== 32) return null;
    const consume = !restoreTo;
    const record = await proofStore(store => {
        const request = store.get(ticket.id);
        request.onsuccess = () => {
            // Finish interrupted removals in the same transaction as the read.
            // If that transaction fails, the normal Retry still owns the ticket.
            const saved = request.result as SealedProofs | undefined;
            if (!Array.isArray(saved?.pages)) return;
            // Retire the old cross-tab key when its owner next reads the draft.
            const legacy = 'unlock' in saved;
            if (legacy) delete saved.unlock;
            // Older drafts have stable slots until the first write assigns IDs.
            saved.pageIds ??= saved.pages.map((_, i) => String(i));
            const count = saved.pages.length;
            for (const [previousCount, index] of ticket.removals || []) {
                if (previousCount !== saved.pages.length) continue;
                saved.pages.splice(index, 1);
                saved.pageIds.splice(index, 1);
            }
            if (ticket.keep) {
                // Select before opening any page. Either the new, flattened copy
                // was committed or its ID won't exist in the older record.
                const ids = ticket.keep.filter(id => saved.pageIds.includes(id));
                saved.pages = ids.map(id => saved.pages[saved.pageIds.indexOf(id)]!);
                saved.pageIds = ids;
            }
            if (!consume && (legacy || ticket.keep || count !== saved.pages.length)) store.put(saved, ticket.id);
        };
        if (consume) store.delete(ticket.id);
        return request;
    }, !consume);
    if (!record || (ticket.keep && record instanceof ArrayBuffer)) return null;
    if ('resumeKey' in ticket) delete ticket.resumeKey;
    delete ticket.removals;
    delete ticket.keep;
    try {
        // Accept an in-progress Back handoff created before refresh support.
        if (record instanceof ArrayBuffer) {
            const key = await crypto.subtle.importKey('raw', new Uint8Array(ticket.secret), 'AES-GCM', false, ['decrypt']);
            const bytes = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: new TextEncoder().encode(ticket.id),
                additionalData: new TextEncoder().encode(scope) }, key, record);
            const old: ProofSnapshot = JSON.parse(new TextDecoder().decode(bytes));
            if (!Array.isArray(old.pages) || old.pages.length > maxProofImages
                || !old.pages.every(page => typeof page === 'string' && page.startsWith('data:image/'))) return null;
            return old;
        }
        const sealed = record as SealedProofs;
        if (!Array.isArray(sealed.pages) || !sealed.pages.length || sealed.pages.length > maxProofImages) return null;
        const cipher = await proofCipher(scope, ticket);
        const snapshot: ProofSnapshot = { pages: [], labels: [] };
        const edits = new Map<string, ProofEditPage>();
        for (const page of sealed.pages) {
            const [source, label, mask] = await cipher.open(page);
            snapshot.pages.push(source);
            snapshot.labels.push(label);
            if (restoreTo && mask) {
                // The stored pixels already include these boxes. Keep their
                // coordinates for a reattachment, never an editable original.
                const { areas, ...draftPage } = mask;
                edits.set(source, { ...newProofEditPage(source), draftPage, flattenedAreas: areas });
            }
        }
        if (sealed.portrait) snapshot.portrait = (await cipher.open(sealed.portrait))[0];
        if (restoreTo) {
            proofEdits.set(restoreTo, edits);
            backups.set(scope, { ticket, sealed, snapshot, pageIds: sealed.pageIds, ready: Promise.resolve(true) });
        }
        return snapshot;
    } catch {
        // A changed identity or draft must never adopt someone else's pages.
        return null;
    } finally {
        if (!consume && !backups.has(scope)) deleteProofRecord(ticket.id);
    }
}

window.takeKeptProofPages = async (scope, labels) => {
    const backup = backups.get(scope);
    if (!backup || !await backup.ready || backups.get(scope) !== backup) return [];
    backups.delete(scope);
    const snapshot = await readProofPages(scope, backup.ticket);
    if (!snapshot) return [];
    labels?.push(...snapshot.labels);
    return snapshot.pages;
};

function proofResultPath(athleteName: string): string | null {
    const path = getProofSessionItem('bioageResultPath');
    const clock = getProofSessionItem('bioageClock');
    if (!path || (clock !== 'pheno' && clock !== 'bortz') || !path.startsWith('/' + clock + '-age?')
        || !getProofSessionItem('biomarkerData')
        || getProofSessionItem('biomarkerDraftKey') !== 'bioageDraft:' + clock + ':update:' + encodeURIComponent(athleteName) + ':v1') return null;
    return path;
}

function rememberTicks(tracker: HTMLElement, id?: string): boolean {
    const ids = Array.from(tracker.querySelectorAll<HTMLInputElement>('.biomarker-checkbox:checked'), box => box.id);
    try {
        if (ids.length) sessionStorage.setItem('proofTrackerTicks', JSON.stringify({ id, ids, sheet: getProofSessionItem('biomarkerSheet') }));
        else sessionStorage.removeItem('proofTrackerTicks');
        return true;
    } catch { return false; }
}

async function prepareProofDraft(scope: string, images: string[], tracker: HTMLElement, submit: HTMLButtonElement,
    application?: { portrait: () => string | null; stage: () => number }): Promise<ResultProofReturn> {
    const raw = window.proofRecovery.read() || (!application && getProofSessionItem('proofPagesReturn'));
    let restored: ProofSnapshot | null = null;
    let checked: string[] = [];
    let stage = 0;
    if (raw) {
        let ticket: (ProofTicket & { stage?: number }) | null = null;
        try { ticket = JSON.parse(raw); } catch { /* Ignore invalid session data. */ }
        if (ticket) {
            // Keep the handoff available for InitialView's Retry on a storage error.
            const interrupted = !!ticket.keep;
            restored = await readProofPages(scope, ticket, images);
            if (restored) {
                stage = ticket.stage || 0;
                images.push(...restored.pages);
                try {
                    const ticks = JSON.parse(getProofSessionItem('proofTrackerTicks') || 'null');
                    if (!interrupted && ticks?.sheet === getProofSessionItem('biomarkerSheet') && (!ticks.id || ticks.id === ticket.id)
                        && Array.isArray(ticks.ids)) checked = ticks.ids;
                } catch { /* Unrecognized checks stay empty. */ }
            }
        }
    }
    try {
        sessionStorage.removeItem('proofPagesReturn');
        sessionStorage.removeItem('proofReturn');
        // A fresh visit to this URL must not erase another history entry's checks.
        if (raw && !checked.length) sessionStorage.removeItem('proofTrackerTicks');
    } catch { /* The form can still be used without saved pages. */ }
    let ticksSaved = true;
    tracker.addEventListener('change', () => { ticksSaved = rememberTicks(tracker, backups.get(scope)?.ticket.id); });

    let completed = false;
    let pageLabels = new Map<string, string>();
    function savedPages(): string[] {
        const edits = proofEdits.get(images);
        return images.filter(source => {
            const page = edits?.get(source);
            return !page || page.revision === page.savedRevision;
        });
    }
    const save = () => {
        if (completed) return Promise.resolve(false);
        if (images.length) window.proofRecovery.discard();
        // A removal or a step change can request a snapshot mid-encode.
        const pages = savedPages();
        const masks = pages.map(source => {
            const page = proofEdits.get(images)?.get(source);
            return page?.draftPage && { ...page.draftPage, areas: proofMaskAreas(page) };
        });
        const saved = window.keepProofPages(scope, pages, pages.map(page => pageLabels.get(page) || ''), application?.portrait() || undefined, masks);
        return pages.length === images.length ? saved : saved.then(() => false);
    };
    // A replacement removes the history entry needed for recovery.
    let replacing = false;
    window.navigation?.addEventListener('navigate', event => {
        replacing = event.navigationType === 'replace' && !event.destination.sameDocument && !event.defaultPrevented;
    });
    window.navigation?.addEventListener('navigateerror', () => { replacing = false; });

    function reloadTicket(backup: ProofBackup): string | null {
        if (backup.snapshot.portrait !== (application?.portrait() || undefined)) return null;
        const processing = proofProcessingButtons.get(submit);
        if (processing === 'redaction') {
            // Leave the encoder alone during drawing. On exit, hand off only
            // the versions that are still attached and have no pending edits.
            const keep = savedPages().map((page, i) =>
                backup.pageIds[proofPageIndex(backup.snapshot, i, page, pageLabels.get(page) || '')]).filter(Boolean);
            return keep.length ? JSON.stringify({ ...backup.ticket, keep, stage: application?.stage() }) : null;
        }
        if (processing || !backup.sealed || images.length !== backup.snapshot.pages.length
            || !images.every((x, i) => backup.snapshot.pages[i] === x)) return null;
        return JSON.stringify({ ...backup.ticket, stage: application?.stage() });
    }
    let hidden = false;
    window.proofRecovery.track(() => {
        const backup = backups.get(scope);
        return backup ? reloadTicket(backup) : null;
    });
    function canReload(): boolean {
        if (hidden) return true; // Revalidating a cached document on pageshow.
        // Partial recovery still warrants the unsaved-file warning.
        if (replacing || proofProcessingButtons.has(submit) || !ticksSaved) return false;
        const backup = backups.get(scope);
        const ticket = backup && reloadTicket(backup);
        return !!ticket && window.proofRecovery.save(ticket, true);
    }

    window.addEventListener('pageshow', event => {
        if (event.persisted && hidden) location.reload();
    });
    window.addEventListener('pagehide', () => {
        const backup = backups.get(scope);
        backups.delete(scope);
        hidden = true;
        try {
            if (!backup || completed || getProofSessionItem('proofReturn')) return;
            const ticket = !replacing && reloadTicket(backup);
            if (ticket && window.proofRecovery.save(ticket)) return;
            sessionStorage.setItem('abandonedProofId', backup.ticket.id);
            const transaction = proofConnection?.transaction('pages', 'readwrite');
            transaction?.objectStore('pages').delete(backup.ticket.id);
            transaction?.commit();
        } catch { /* The existing unsaved-file warning remains in effect. */ }
        finally {
            proofConnection?.close();
            proofConnection = undefined;
        }
    });
    return {
        labels: restored?.labels || [], checked, portrait: restored?.portrait, stage,
        changed: labels => { pageLabels = labels; return save(); },
        save, canReload,
        hasUnsubmittedProofs: () => images.length > 0 && !completed,
        finish: () => {
            completed = true;
            discardProofPages(scope);
        }
    };
}

window.prepareApplicationProofs = (images, tracker, submit, application) =>
    prepareProofDraft('application:' + (getProofSessionItem('applicationEntryId') || 'direct'), images, tracker, submit, application);

window.prepareResultProofs = async (name, images, tracker, submit) => {
    const path = proofResultPath(name);
    const scope = path ? getProofSessionItem('biomarkerDraftKey')! : 'result:' + name + ':' + getProofSessionItem('biomarkerData');
    const draft = await prepareProofDraft(scope, images, tracker, submit);
    let leaving = false;
    let saving = false;
    // Reload preserves a same-document Back step. Reuse it rather than
    // inserting another entry or mistaking the proof screen for the result.
    let attached = history.state?.proofPages === true;
    const fromResult = !!path && (attached || window.LwcInitialView.cameFrom(path));
    function changed(labels: Map<string, string>): Promise<boolean> {
        if (!images.length) {
            const problem = document.getElementById('proofUploadError');
            if (problem && document.querySelector('.back-button[aria-invalid="true"]')) window.clearUploadProblem(problem);
        } else if (!attached && fromResult) {
            history.pushState({ ...history.state, proofPages: true }, '');
            attached = true;
        }
        return draft.changed(labels);
    }
    async function back(): Promise<void> {
        if (saving || leaving) return;
        if (proofProcessingButtons.has(submit)) {
            window.navigateToFlowDestination(path || '/dashboard');
            return;
        }
        if (!path || path !== proofResultPath(name)) {
            window.navigateToFlowDestination('/dashboard');
            return;
        }
        const snapshot = images.slice();
        if (snapshot.length) {
            saving = true;
            const ok = await draft.save();
            saving = false;
            if (!draft.hasUnsubmittedProofs() || proofProcessingButtons.has(submit) || images.length !== snapshot.length
                || !snapshot.every((page, i) => images[i] === page)) return;
            const backup = backups.get(scope);
            try {
                if (!ok || !backup?.sealed) throw new Error('Storage unavailable');
                sessionStorage.setItem('proofReturn', JSON.stringify(backup.ticket));
            } catch {
                if (!attached && fromResult) {
                    history.pushState({ ...history.state, proofPages: true }, '');
                    attached = true;
                }
                const problem = document.getElementById('proofUploadError');
                const button = document.querySelector<HTMLElement>('.proof-upload-final-actions .back-button');
                if (button && problem) window.showUploadProblem(button, problem,
                    'Your browser couldn’t keep the pages. Try Back again or remove the pages first.');
                return;
            }
        }
        leaving = true;
        if (fromResult) history.go(attached ? -2 : -1);
        else {
            try { sessionStorage.setItem('bioageResumeResult', '1'); } catch { leaving = false; }
            window.navigateToFlowDestination(path);
        }
    }
    window.returnFromProofs = back;
    window.addEventListener('popstate', event => {
        if (!attached || event.state?.proofPages || leaving) return;
        attached = false;
        void back();
    });
    return { ...draft, changed, hasUnsubmittedProofs: () => !leaving && draft.hasUnsubmittedProofs() };
};

class ProofMaskDraft {
    private storageKey: string | null = null;
    readonly ready: Promise<void>;

    constructor(scope: string | undefined) {
        this.ready = scope && window.crypto?.subtle ? proofMaskStorageKey(scope).then(key => {
            sessionStorage.getItem(key);
            this.storageKey = key;
        }).catch(() => {}) : Promise.resolve();
    }

    get available(): boolean { return this.storageKey !== null; }

    private read(): ProofMaskRecord[] {
        if (!this.storageKey) return [];
        const raw = sessionStorage.getItem(this.storageKey);
        if (raw === null) return [];
        const records: unknown = JSON.parse(raw);
        if (!Array.isArray(records) || !records.every(record => record && Array.isArray(record.keys)
            && record.keys.every((k: unknown) => typeof k === 'string') && Number.isInteger(record.width) && record.width > 0
            && Number.isInteger(record.height) && record.height > 0 && Array.isArray(record.areas)
            && (record.areas.length || record.printDecision === true) && record.areas.every((area: ProofArea) => isSavedProofArea(area, record)))) {
            throw new Error('Invalid saved proof rectangles.');
        }
        return records;
    }

    prints(): ProofMaskRecord[] {
        return this.read().filter(r => !r.printDecision && r.areas.length && r.print && /^[\da-f]{16}$/.test(r.print.layout)
            && /^[\da-f]{64}$/.test(r.print.rendition) && /^(?:[\da-f]{64})?$/.test(r.print.text) && isSavedProofArea(r.print.content, r));
    }

    restore(page: ProofMaskPage): ProofArea[] | undefined {
        const record = this.read().find(r => r.keys.some(k => page.keys.includes(k)));
        if (!record) return undefined;
        if (record.printDecision) bindPrintChoice(page);
        page.keys = [...new Set([...record.keys, ...page.keys])];
        const sx = page.width / record.width, sy = page.height / record.height;
        return record.areas.map(a => ({ x: a.x * sx, y: a.y * sy, width: a.width * sx, height: a.height * sy }));
    }

    save(page: ProofMaskPage, areas: readonly ProofArea[]): void {
        if (!this.storageKey) throw new Error('Tab storage is unavailable.');
        const records = this.read();
        const otherPages: ProofMaskRecord[] = [];
        const aliases = new Set(page.keys);
        for (const record of records) {
            if (record.keys.some(k => page.keys.includes(k))) record.keys.forEach(key => aliases.add(key));
            else otherPages.push(record);
        }
        if (areas.length || page.printDecision) {
            page.keys = [...aliases];
            const { keys, width, height, print, printDecision } = page;
            otherPages.push({ keys, width, height, ...(printDecision ? { printDecision } : print && { print }),
                areas: areas.map(a => ({ ...a })) });
        }
        if (otherPages.some(record => record.areas.length)) sessionStorage.setItem(this.storageKey, JSON.stringify(otherPages));
        else sessionStorage.removeItem(this.storageKey);
    }
}

function containsProofArea(outer: ProofArea, inner: ProofArea): boolean {
    return outer.x <= inner.x && outer.y <= inner.y
        && outer.x + outer.width >= inner.x + inner.width && outer.y + outer.height >= inner.y + inner.height;
}

interface PdfProofAppearance {
    width: number;
    height: number;
    content: ProofArea;
    samples: Uint8ClampedArray;
    textFingerprint: string;
    textOnly: boolean;
}

interface SavedPdfRedaction {
    revision: number;
    areas: readonly ProofArea[];
    original: string;
    label: string;
    preview: string;
    sourceKeys: readonly string[];
}

type PdfCopyDecision = 'keep' | 'different' | 'skip';

function findPdfContent(pixels: ImageData): ProofArea | undefined {
    const { width, height, data } = pixels;
    let left = width, top = height, right = -1, bottom = -1;
    for (let y = 0; y < height; y++) {
        for (let x = 0, i = y * width * 4; x < width; x++, i += 4) {
            if (data[i]! + data[i + 1]! + data[i + 2]! >= 3 * 220) continue;
            left = Math.min(left, x);
            right = Math.max(right, x);
            top = Math.min(top, y);
            bottom = Math.max(bottom, y);
        }
    }
    return right > left && bottom > top ? { x: left, y: top, width: right + 1 - left, height: bottom + 1 - top } : undefined;
}

async function fingerprintPdfText(page: PdfPage): Promise<string> {
    if (!page.getTextContent) return '';
    const text = await waitForPdfWorker(page.getTextContent().catch(() => undefined));
    const characters = text?.items.map(item => item.str || '').join('').normalize('NFKC').replace(/\s/g, '');
    return characters ? fingerprintProofSource(new TextEncoder().encode(characters).buffer) : '';
}

async function hasPrintedTextOnly(page: PdfPage): Promise<boolean> {
    // A shared letterhead can be the only text layer on otherwise different scans.
    const ops = window.pdfjsLib?.OPS;
    if (!ops || !page.getOperatorList) return false;
    const painting = await waitForPdfWorker(page.getOperatorList().catch(() => undefined));
    if (!painting) return false;
    const opaqueOps = new Set(Object.entries(ops).filter(([name]) => name.startsWith('paint') || name === 'shadingFill').map(([, id]) => id));
    if (!opaqueOps.size) return false;
    return painting.fnArray.every((id, index) => {
        if (opaqueOps.has(id)) return false;
        const args = painting.argsArray[index];
        if (id === ops.setTextRenderingMode && (Number(args?.[0]) & 3) === 3) return false;
        if (id !== ops.constructPath) return true;
        // Tables use rectangles and straight rules. Numerals drawn as paths
        // are absent from the text layer, so their identity needs confirmation.
        const commands = args?.[0] as ArrayLike<number> | undefined;
        const points = args?.[1] as ArrayLike<number> | undefined;
        return !!commands && !!points && ((commands.length === 1 && commands[0] === ops.rectangle)
            || (commands.length === 2 && commands[0] === ops.moveTo && commands[1] === ops.lineTo
                && (points[0] === points[2] || points[1] === points[3])));
    });
}

function samplePdfContent(pixels: ImageData, left: number, top: number, width: number, height: number): Uint8ClampedArray {
    const side = 32;
    const samples = new Uint8ClampedArray(side * side * 3);
    let index = 0;
    // Area averages keep thin table rules and glyphs comparable across PDF
    // renderers, even when canvas downsampling on a phone drops those lines.
    for (let row = 0; row < side; row++) {
        const y0 = top + Math.floor(row * height / side);
        const y1 = top + Math.ceil((row + 1) * height / side);
        for (let column = 0; column < side; column++) {
            const x0 = left + Math.floor(column * width / side);
            const x1 = left + Math.ceil((column + 1) * width / side);
            let red = 0, green = 0, blue = 0;
            for (let y = y0; y < y1; y++) {
                for (let x = x0; x < x1; x++) {
                    const pixel = 4 * (y * pixels.width + x);
                    red += pixels.data[pixel]!;
                    green += pixels.data[pixel + 1]!;
                    blue += pixels.data[pixel + 2]!;
                }
            }
            const area = (x1 - x0) * (y1 - y0);
            samples[index++] = red / area;
            samples[index++] = green / area;
            samples[index++] = blue / area;
        }
    }
    return samples;
}

async function describePdfProof(canvas: HTMLCanvasElement, width: number, height: number,
    page: PdfPage): Promise<PdfProofAppearance | undefined> {
    // PDF print drivers can scale the content and add white margins. Compare the
    // printed content independently of the paper size or the encoder's output.
    const probe = document.createElement('canvas');
    const scale = Math.min(1, 512 / Math.max(canvas.width, canvas.height));
    probe.width = Math.max(1, Math.round(canvas.width * scale));
    probe.height = Math.max(1, Math.round(canvas.height * scale));
    const context = probe.getContext('2d', { willReadFrequently: true });
    if (!context) throw new Error('Proof page comparison canvas unavailable.');
    context.imageSmoothingQuality = 'high';
    context.fillStyle = '#fff';
    context.fillRect(0, 0, probe.width, probe.height);
    context.drawImage(canvas, 0, 0, probe.width, probe.height);
    const pixels = context.getImageData(0, 0, probe.width, probe.height);
    const bounds = findPdfContent(pixels);
    if (!bounds) return undefined;
    const sx = width / probe.width, sy = height / probe.height;
    const textFingerprint = await fingerprintPdfText(page);
    return {
        width, height,
        content: { x: bounds.x * sx, y: bounds.y * sy, width: bounds.width * sx, height: bounds.height * sy },
        samples: samplePdfContent(pixels, bounds.x, bounds.y, bounds.width, bounds.height),
        textFingerprint, textOnly: !!textFingerprint && await hasPrintedTextOnly(page)
    };
}

function pdfProofDifference(reference: PdfProofAppearance, copy: PdfProofAppearance): number {
    if (reference.textOnly && copy.textOnly && reference.textFingerprint !== copy.textFingerprint) return Infinity;
    const a = reference.content, b = copy.content;
    const aspectRatio = (a.width * b.height) / (a.height * b.width);
    if (Math.abs(aspectRatio - 1) > .025) return Infinity;
    let difference = 0, colorDifference = 0, ink = 0;
    const first = reference.samples, second = copy.samples;
    for (let i = 0; i < first.length; i += 3) {
        const red = first[i]! - second[i]!;
        const green = first[i + 1]! - second[i + 1]!;
        const blue = first[i + 2]! - second[i + 2]!;
        difference += Math.abs(red) + Math.abs(green) + Math.abs(blue);
        colorDifference += Math.abs(red - green) + Math.abs(blue - green);
        ink += 6 * 255 - first[i]! - first[i + 1]! - first[i + 2]!
            - second[i]! - second[i + 1]! - second[i + 2]!;
    }
    // Measure disagreement relative to the ink on both pages. White space
    // alone cannot make two pages look similar.
    if (!ink || 2 * colorDifference / ink > .05) return Infinity;
    return 2 * difference / ink;
}

// SimHash of the ink distribution over the entire page. These 64 aggregate bits
// shortlist scans for confirmation; the tab never keeps the samples or a thumbnail.
function pdfLayoutFingerprint(samples: Uint8ClampedArray): string {
    const votes = new Int32Array(64);
    for (let i = 0; i < samples.length; i += 3) {
        const ink = 765 - samples[i]! - samples[i + 1]! - samples[i + 2]!;
        if (!ink) continue;
        let signs = Math.imul(i + 1, 0x9e3779b1);
        for (let bit = 0; bit < votes.length; bit++) {
            signs ^= signs << 13; signs ^= signs >>> 17; signs ^= signs << 5;
            votes[bit] = votes[bit]! + (signs < 0 ? ink : -ink);
        }
    }
    let hash = '';
    for (let bit = 0; bit < votes.length; bit += 4) {
        let nibble = 0;
        for (let offset = 0; offset < 4; offset++) if (votes[bit + offset]! > 0) nibble |= 1 << offset;
        hash += nibble.toString(16);
    }
    return hash;
}

function pdfLayoutDistance(a: string, b: string): number {
    let count = 0;
    for (let i = 0; i < a.length; i++) {
        let bits = parseInt(a[i]!, 16) ^ parseInt(b[i]!, 16);
        while (bits) { bits &= bits - 1; count++; }
    }
    return count;
}

// Compare the unmasked pages at the scale of printed characters. The 32-by-32
// layout samples above only shortlist candidates: visits on one form share them.
const pdfDetailSize = 1280;
const pdfDetailMargin = 6;
const pdfDetailStride = pdfDetailSize + 2 * pdfDetailMargin;

interface PdfPrintDetail {
    pixels: Uint8Array;
    colorFingerprint: string;
}

async function readPdfPrintDetail(original: string): Promise<PdfPrintDetail> {
    const image = new Image();
    image.src = original;
    const canvas = document.createElement('canvas');
    try {
        await image.decode();
        canvas.width = image.naturalWidth;
        canvas.height = image.naturalHeight;
        const context = canvas.getContext('2d', { willReadFrequently: true });
        if (!context) throw new Error('Proof comparison canvas unavailable.');
        context.drawImage(image, 0, 0);
        const bounds = findPdfContent(context.getImageData(0, 0, canvas.width, canvas.height));
        if (!bounds) throw new Error('Proof comparison content unavailable.');
        canvas.width = canvas.height = pdfDetailStride;
        context.fillStyle = '#fff';
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.imageSmoothingQuality = 'high';
        context.drawImage(image, bounds.x, bounds.y, bounds.width, bounds.height,
            pdfDetailMargin, pdfDetailMargin, pdfDetailSize, pdfDetailSize);
        const { data } = context.getImageData(0, 0, canvas.width, canvas.height);
        const luminance = new Uint8Array(data.length / 4);
        for (let i = 0; i < luminance.length; i++) {
            luminance[i] = (77 * data[4 * i]! + 150 * data[4 * i + 1]! + 29 * data[4 * i + 2]!) >> 8;
        }
        // Smooth subpixel antialiasing before comparing the shapes of strokes.
        const filtered = luminance.slice();
        const vertical = 2 * pdfDetailStride;
        for (let i = vertical + 2; i < luminance.length - vertical - 2; i++) {
            const up = i - vertical, down = i + vertical;
            filtered[i] = (luminance[up - 2]! + 2 * luminance[up]! + luminance[up + 2]!
                + 2 * luminance[i - 2]! + 4 * luminance[i]! + 2 * luminance[i + 2]!
                + luminance[down - 2]! + 2 * luminance[down]! + luminance[down + 2]! + 8) >> 4;
        }
        return { pixels: filtered, colorFingerprint: await fingerprintProofSource(data.buffer) };
    } finally {
        canvas.width = canvas.height = 0;
        image.removeAttribute('src');
    }
}

const pdfDetailPatchSize = 7;
function samePrintPatch(reference: Uint8Array, copy: Uint8Array, start: number, offset: number): boolean {
    let sumReference = 0, sumCopy = 0, squaredReference = 0, squaredCopy = 0, products = 0;
    for (let row = 0; row < pdfDetailPatchSize; row++) {
        // Sample every other pixel so the alignment search has half-sample precision.
        const end = start + 2 * pdfDetailPatchSize;
        for (let i = start; i < end; i += 2) {
            const originalInk = reference[i]!, newInk = copy[i + offset]!;
            sumReference += originalInk;
            sumCopy += newInk;
            squaredReference += originalInk * originalInk;
            squaredCopy += newInk * newInk;
            products += originalInk * newInk;
        }
        start += 2 * pdfDetailStride;
    }
    const samples = pdfDetailPatchSize ** 2;
    const referenceContrast = Math.sqrt(Math.max(0, squaredReference / samples - (sumReference / samples) ** 2));
    const copyContrast = Math.sqrt(Math.max(0, squaredCopy / samples - (sumCopy / samples) ** 2));
    const covariance = products / samples - (sumReference / samples) * (sumCopy / samples);
    // A patch must agree in tone, contrast and spatial pattern. The noise
    // allowance prevents a nearly blank patch from amplifying JPEG artifacts.
    const noiseVariance = 350;
    return Math.abs(sumReference - sumCopy) <= 52 * samples && Math.abs(referenceContrast - copyContrast) <= 45
        && covariance + noiseVariance >= .73 * (referenceContrast * copyContrast + noiseVariance);
}

function samePdfPrintDetail(reference: Uint8Array, copy: Uint8Array): boolean {
    // A print can move a whole character slightly. Its strokes must still line
    // up together; a changed value cannot be averaged into the rest of a page.
    const last = pdfDetailSize - (2 * pdfDetailPatchSize - 1);
    for (let y = 0; y < last + 4; y += 4) {
        for (let x = 0; x < last + 4; x += 4) {
            const start = (pdfDetailMargin + Math.min(y, last)) * pdfDetailStride + pdfDetailMargin + Math.min(x, last);
            if (samePrintPatch(reference, copy, start, 0)) continue;
            let matched = false;
            for (let dy = -4; dy <= 4 && !matched; dy++) {
                for (let dx = -4; dx <= 4 && !matched; dx++) {
                    matched = samePrintPatch(reference, copy, start, dy * pdfDetailStride + dx);
                }
            }
            if (!matched) return false;
        }
    }
    return true;
}

function hasIsolatedInkChange(reference: Uint8Array, copy: Uint8Array): boolean {
    let peakDifference = 0, changed = 0, ink = 0;
    for (let i = 0; i < reference.length; i++) {
        const previous = reference[i]!, next = copy[i]!;
        if (Math.min(previous, next) < 235) ink++;
        const delta = Math.abs(previous - next);
        if (delta > 5) changed++;
        peakDifference = Math.max(peakDifference, delta);
    }
    // A localized change in an otherwise identical print can be a single
    // value. The text layer alone cannot confirm that these are the same page.
    return peakDifference > 24 && changed < ink * .012;
}

function projectPdfRedaction(area: ProofArea, previous: { content: ProofArea }, copy: { width: number; height: number; content: ProofArea }): ProofArea {
    const xScale = copy.content.width / previous.content.width;
    const yScale = copy.content.height / previous.content.height;
    // Allow for the small edge shifts caused by rasterizing and resampling a print.
    const padding = Math.max(copy.width, copy.height) / 170;
    const x = Math.max(0, copy.content.x + (area.x - previous.content.x) * xScale - padding);
    const y = Math.max(0, copy.content.y + (area.y - previous.content.y) * yScale - padding);
    const right = Math.min(copy.width, copy.content.x + (area.x + area.width - previous.content.x) * xScale + padding);
    const bottom = Math.min(copy.height, copy.content.y + (area.y + area.height - previous.content.y) * yScale + padding);
    return { x, y, width: right - x, height: bottom - y };
}

export interface ProofEditPage {
    draftPage?: ProofMaskPage;
    flattenedAreas?: ProofArea[];
    original: string;
    current: string;
    areas: ProofArea[];
    committedAreas: ProofArea[];
    undo: ProofArea[][];
    revision: number;
    savedRevision: number;
    failed: boolean;
    selected: number;
    scale: number;
    x: number;
    y: number;
    pdfAppearance?: PdfProofAppearance;
    pdfRedactionRevision?: number;
}

// Editable originals live only in this tab's working state. Upload/submission
// arrays and duplicate caches contain the flattened current images.
const proofEdits = new WeakMap<string[], Map<string, ProofEditPage>>();

function proofMaskAreas(page: ProofEditPage): ProofArea[] {
    return page.flattenedAreas?.length ? [...page.flattenedAreas, ...page.committedAreas] : page.committedAreas;
}

export function newProofEditPage(source: string): ProofEditPage {
    return { original: source, current: source, areas: [], committedAreas: [], undo: [], revision: 0, savedRevision: 0,
        failed: false, selected: -1, scale: 1, x: 0, y: 0 };
}

export class ProofRedaction {
    readonly element = document.createElement('div');
    readonly controls = document.createElement('div');
    private image = document.createElement('img');
    private sheet = document.createElement('div');
    private overlay = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    private page: ProofEditPage | null = null;
    private index = -1;
    private tool: 'hide' | 'move' = 'hide';
    private spacePan = false;
    private releasePan = (): void => {
        if (!this.spacePan) return;
        this.spacePan = false;
        this.render();
    };
    private keyup = (event: KeyboardEvent): void => {
        if (event.code === 'Space') this.releasePan();
    };
    private pointers = new Map<number, { x: number; y: number }>();
    private gesture: { kind: string; x: number; y: number; before: ProofArea[]; area: ProofArea | null; corner: string } | null = null;
    private pinch: { distance: number; scale: number; x: number; y: number } | null = null;
    private lastFit = 0;
    private observer: ResizeObserver;
    readonly status = document.createElement('span');
    private retryButton: HTMLButtonElement;
    private undoButton: HTMLButtonElement;
    private deleteButton: HTMLButtonElement;
    private moveButton: HTMLButtonElement;
    private fitButton: HTMLButtonElement;
    private changed: (page: ProofEditPage) => void;

    constructor(changed: (page: ProofEditPage) => void, retry: () => void) {
        this.changed = changed;
        this.element.className = 'proof-edit-stage';
        this.element.setAttribute('data-lwc-no-gesture', '');
        this.element.tabIndex = 0;
        this.element.setAttribute('role', 'region');
        this.element.setAttribute('aria-label', 'Hide details on proof page');
        this.element.setAttribute('aria-description', 'Drag to hide an area. Scroll to zoom at the pointer. Hold Space or the middle mouse button and drag to pan. Enter adds an area. Page Up and Page Down select areas. Arrow keys move the selection; Shift and arrows resize it; Alt makes fine adjustments. Delete removes it. Escape deselects. Control Z undoes. Plus and minus zoom. With no selection, arrows pan.');
        this.sheet.className = 'proof-edit-sheet';
        this.sheet.append(this.image, this.overlay);
        this.element.append(this.sheet);
        this.controls.className = 'proof-edit-controls';
        const tools = document.createElement('div');
        tools.className = 'proof-edit-tools';
        this.undoButton = this.iconButton('Undo', 'proof-edit-undo', 'M9 5 4 10l5 5M4 10h10a6 6 0 0 1 0 12', () => this.undo());
        this.moveButton = this.iconButton('Move page', 'proof-edit-move', 'M8 13V6a2 2 0 0 1 4 0v6-8a2 2 0 0 1 4 0v8-6a2 2 0 0 1 4 0v9c0 5-3 7-7 7-3 0-5-2-6-4l-3-5a2 2 0 0 1 3-2l1 2', () => {
            this.finishGesture(true);
            this.tool = this.tool === 'hide' ? 'move' : 'hide';
            if (this.tool === 'move' && this.page) this.page.selected = -1;
            this.render();
        });
        this.moveButton.hidden = true;
        this.deleteButton = this.iconButton('Remove selected area', 'proof-edit-delete', 'M4 7h16M9 7V4h6v3M6 7l1 14h10l1-14M10 11v6m4-6v6', () => {
            this.deleteSelection();
            this.element.focus({ preventScroll: true });
        });
        this.deleteButton.hidden = true;
        this.element.append(this.deleteButton);
        tools.append(this.undoButton, this.moveButton);
        const actions = document.createElement('div');
        actions.className = 'proof-edit-actions';
        const zoom = document.createElement('div');
        zoom.className = 'proof-edit-zoom';
        const out = this.button('−', 'proof-edit-zoom-out', () => this.zoom(1 / 1.4));
        out.setAttribute('aria-label', 'Zoom out');
        this.fitButton = this.button('Fit page', 'proof-edit-fit', () => this.fit());
        this.fitButton.setAttribute('aria-label', 'Fit proof page');
        const into = this.button('+', 'proof-edit-zoom-in', () => this.zoom(1.4));
        into.setAttribute('aria-label', 'Zoom in');
        zoom.append(out, this.fitButton, into);
        this.retryButton = this.button('Retry', 'proof-edit-retry', retry);
        this.retryButton.hidden = true;
        actions.append(tools, zoom, this.retryButton);
        this.status.className = 'proof-edit-status';
        this.status.setAttribute('role', 'status');
        this.controls.append(actions, this.status);
        this.element.addEventListener('pointerdown', event => this.pointerDown(event));
        this.element.addEventListener('pointermove', event => this.pointerMove(event));
        this.element.addEventListener('pointerup', event => this.pointerEnd(event, false));
        this.element.addEventListener('pointercancel', event => this.pointerEnd(event, true));
        this.element.addEventListener('lostpointercapture', event => this.pointerEnd(event, true));
        // This surface owns touch drawing/panning. Suppress the compatibility
        // mouse gesture so the next tap can activate a toolbar control directly.
        for (const type of ['touchstart', 'touchmove']) this.element.addEventListener(type, event => {
            if (this.page && !this.deleteButton.contains(event.target as Node)) event.preventDefault();
        }, { passive: false });
        this.element.addEventListener('keydown', event => this.keydown(event));
        // A drag can start immediately after using a zoom button. Track Space
        // there too, without taking away ordinary keyboard button activation.
        this.controls.addEventListener('keydown', event => {
            if (event.code === 'Space' && !event.ctrlKey && !event.metaKey && !event.altKey) {
                this.spacePan = true;
                this.render();
            }
        });
        window.addEventListener('keyup', this.keyup);
        this.element.addEventListener('blur', this.releasePan);
        window.addEventListener('blur', this.releasePan);
        this.element.addEventListener('auxclick', event => {
            if (event.button === 1) event.preventDefault();
        });
        this.element.addEventListener('wheel', event => {
            // Browser zoom remains native, including Ctrl+wheel at 200%.
            if (!this.page || event.ctrlKey) return;
            event.preventDefault();
            if (this.pointers.size || !event.deltaY) return;
            const unit = event.deltaMode === WheelEvent.DOM_DELTA_LINE ? 16
                : event.deltaMode === WheelEvent.DOM_DELTA_PAGE ? this.element.clientHeight : 1;
            const delta = Math.max(-240, Math.min(240, event.deltaY * unit));
            const point = this.point(event);
            this.zoomAt(this.page.scale * Math.exp(-delta * .003), point.x, point.y);
            this.render();
        }, { passive: false });
        this.observer = new ResizeObserver(() => {
            if (!this.page) return;
            if (Math.abs(this.page.scale - this.lastFit) < .001) this.fit();
            else this.render();
        });
        this.observer.observe(this.element);
    }

    private button(label: string, name: string, action: () => void): HTMLButtonElement {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = name;
        button.textContent = label;
        button.addEventListener('click', action);
        return button;
    }

    private iconButton(label: string, name: string, path: string, action: () => void): HTMLButtonElement {
        const button = this.button(label, name, action);
        button.setAttribute('aria-label', label);
        button.title = label;
        const icon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        icon.setAttribute('viewBox', '0 0 24 24');
        icon.setAttribute('aria-hidden', 'true');
        const drawing = document.createElementNS('http://www.w3.org/2000/svg', 'path');
        drawing.setAttribute('d', path);
        icon.append(drawing);
        button.replaceChildren(icon);
        return button;
    }

    async show(index: number, page: ProofEditPage): Promise<void> {
        if (index === this.index) return;
        this.finishGesture(true);
        this.pointers.clear();
        this.pinch = null;
        this.spacePan = false;
        this.index = index;
        this.page = null;
        this.deleteButton.hidden = true;
        this.sheet.hidden = true;
        // Firefox can reject decode() when an image changes source. A new image
        // also distinguishes two visits to the same page while it loads.
        const image = new Image();
        image.alt = '';
        image.draggable = false;
        this.image.replaceWith(image);
        this.image = image;
        image.src = page.original;
        this.status.textContent = 'Loading page…';
        try {
            await image.decode();
            if (this.image !== image || !this.element.isConnected) return;
            this.page = page;
            page.selected = -1;
            this.sheet.style.width = `${image.naturalWidth}px`;
            this.sheet.style.height = `${image.naturalHeight}px`;
            this.overlay.setAttribute('viewBox', `0 0 ${image.naturalWidth} ${image.naturalHeight}`);
            this.sheet.hidden = false;
            this.fit();
        } catch (_) {
            if (this.image === image && this.element.isConnected) {
                this.status.textContent = 'This page could not be opened. Close and try again.';
            }
        }
    }

    get ready(): boolean { return !!this.page && !this.gesture && !this.pinch; }

    addAreas(areas: readonly ProofArea[]): void {
        if (!this.ready || !this.page || !areas.length) return;
        this.page.undo.push(this.copyAreas());
        this.page.areas.push(...areas.map(area => ({ ...area })));
        this.page.selected = -1;
        this.changed(this.page);
        this.render();
    }

    private fitScale(width = this.element.clientWidth, height = this.element.clientHeight): number {
        return Math.min((width - 32) / this.image.naturalWidth, (height - 32) / this.image.naturalHeight, 1);
    }

    private fit(): void {
        if (!this.page) return;
        this.finishGesture(true);
        this.tool = 'hide';
        this.page.scale = Math.max(.01, this.fitScale());
        this.lastFit = this.page.scale;
        this.page.x = (this.element.clientWidth - this.image.naturalWidth * this.page.scale) / 2;
        this.page.y = (this.element.clientHeight - this.image.naturalHeight * this.page.scale) / 2;
        this.render();
    }

    private zoom(factor: number): void {
        if (!this.page) return;
        this.finishGesture(true);
        const area = this.page.areas[this.page.selected];
        const x = area ? this.page.x + (area.x + area.width / 2) * this.page.scale : this.element.clientWidth / 2;
        const y = area ? this.page.y + (area.y + area.height / 2) * this.page.scale : this.element.clientHeight / 2;
        this.zoomAt(this.page.scale * factor, Math.max(0, Math.min(this.element.clientWidth, x)), Math.max(0, Math.min(this.element.clientHeight, y)));
        this.render();
    }

    private zoomAt(scale: number, x: number, y: number): void {
        if (!this.page) return;
        const next = Math.max(this.fitScale(), Math.min(8, scale));
        this.page.x = x - (x - this.page.x) * next / this.page.scale;
        this.page.y = y - (y - this.page.y) * next / this.page.scale;
        this.page.scale = next;
    }

    private point(event: MouseEvent): { x: number; y: number } {
        const bounds = this.element.getBoundingClientRect();
        return { x: event.clientX - bounds.left, y: event.clientY - bounds.top };
    }

    private imagePoint(point: { x: number; y: number }): { x: number; y: number } {
        const page = this.page!;
        return { x: Math.max(0, Math.min(this.image.naturalWidth, (point.x - page.x) / page.scale)),
            y: Math.max(0, Math.min(this.image.naturalHeight, (point.y - page.y) / page.scale)) };
    }

    private pointerDown(event: PointerEvent): void {
        if (!this.page || event.button > 1 || this.deleteButton.contains(event.target as Node)) return;
        if (event.pointerType !== 'touch') event.preventDefault();
        this.element.focus({ preventScroll: true });
        this.element.setPointerCapture(event.pointerId);
        const point = this.point(event);
        this.pointers.set(event.pointerId, point);
        if (this.pointers.size === 2) {
            // A second finger turns a tentative mark into a pinch, never a redaction.
            this.finishGesture(true);
            const [a, b] = [...this.pointers.values()] as [{ x: number; y: number }, { x: number; y: number }];
            const center = this.imagePoint({ x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 });
            this.pinch = { distance: Math.max(1, Math.hypot(a.x - b.x, a.y - b.y)), scale: this.page.scale, ...center };
            return;
        }
        if (this.pointers.size !== 1) return;
        const p = this.imagePoint(point);
        const target = event.target instanceof Element ? event.target.closest('[data-area]') : null;
        const index = target ? Number(target.getAttribute('data-area')) : -1;
        const area = this.page.areas[index];
        const corner = target?.getAttribute('data-corner') || '';
        const before = this.copyAreas();
        if (this.tool === 'move' || this.spacePan || event.button === 1) {
            this.gesture = { kind: 'pan', ...point, before, area: null, corner };
        } else if (area) {
            this.page.selected = index;
            this.gesture = { kind: corner ? 'resize' : 'move', ...p, before, area: { ...area }, corner };
        } else {
            const inside = point.x >= this.page.x && point.x <= this.page.x + this.image.naturalWidth * this.page.scale
                && point.y >= this.page.y && point.y <= this.page.y + this.image.naturalHeight * this.page.scale;
            if (!inside) { this.page.selected = -1; this.render(); return; }
            this.page.selected = this.page.areas.length;
            this.page.areas.push({ ...p, width: 0, height: 0 });
            this.gesture = { kind: 'draw', ...p, before, area: null, corner };
        }
        this.render();
    }

    private pointerMove(event: PointerEvent): void {
        const page = this.page;
        if (!page || !this.pointers.has(event.pointerId)) return;
        const point = this.point(event);
        this.pointers.set(event.pointerId, point);
        if (this.pinch && this.pointers.size >= 2) {
            const [a, b] = [...this.pointers.values()] as [{ x: number; y: number }, { x: number; y: number }];
            this.zoomAt(this.pinch.scale * Math.hypot(a.x - b.x, a.y - b.y) / this.pinch.distance, 0, 0);
            page.x = (a.x + b.x) / 2 - this.pinch.x * page.scale;
            page.y = (a.y + b.y) / 2 - this.pinch.y * page.scale;
        } else if (this.gesture) {
            const g = this.gesture;
            const p = this.imagePoint(point);
            const area = page.areas[page.selected];
            if (g.kind === 'pan') {
                page.x += point.x - g.x; page.y += point.y - g.y;
                g.x = point.x; g.y = point.y;
            } else if (area) {
                if (g.kind === 'draw') {
                    Object.assign(area, { x: Math.min(g.x, p.x), y: Math.min(g.y, p.y), width: Math.abs(p.x - g.x), height: Math.abs(p.y - g.y) });
                } else if (g.area && g.kind === 'move') {
                    area.x = Math.max(0, Math.min(this.image.naturalWidth - area.width, g.area.x + p.x - g.x));
                    area.y = Math.max(0, Math.min(this.image.naturalHeight - area.height, g.area.y + p.y - g.y));
                } else if (g.area) {
                    const anchorX = g.corner.includes('w') ? g.area.x + g.area.width : g.area.x;
                    const anchorY = g.corner.includes('n') ? g.area.y + g.area.height : g.area.y;
                    Object.assign(area, { x: Math.min(anchorX, p.x), y: Math.min(anchorY, p.y), width: Math.abs(anchorX - p.x), height: Math.abs(anchorY - p.y) });
                }
            }
        }
        this.render();
    }

    private pointerEnd(event: PointerEvent, canceled: boolean): void {
        if (!this.pointers.has(event.pointerId)) return;
        this.pointers.delete(event.pointerId);
        if (this.element.hasPointerCapture(event.pointerId)) this.element.releasePointerCapture(event.pointerId);
        this.finishGesture(canceled);
        // Keep a pinch inert until both fingers lift; the remaining finger must
        // not accidentally paint or move an area.
        if (!this.pointers.size) this.pinch = null;
        this.render();
    }

    private copyAreas(): ProofArea[] { return this.page!.areas.map(area => ({ ...area })); }

    private finishGesture(cancel: boolean): void {
        if (!this.gesture || !this.page) return;
        const g = this.gesture;
        this.gesture = null;
        const area = this.page.areas[this.page.selected];
        if (g.kind === 'pan') return;
        if (cancel || !area || area.width * this.page.scale < 3 || area.height * this.page.scale < 3) {
            this.page.areas = g.before;
            this.page.selected = -1;
        } else if (JSON.stringify(g.before) !== JSON.stringify(this.page.areas)) {
            this.page.undo.push(g.before);
            this.changed(this.page);
        }
    }

    private undo(): void {
        if (!this.page) return;
        this.finishGesture(true);
        const areas = this.page.undo.pop();
        if (areas) { this.page.areas = areas; this.page.selected = -1; this.changed(this.page); }
        this.render();
    }

    private deleteSelection(): void {
        if (!this.page || this.page.selected < 0) return;
        this.page.undo.push(this.copyAreas());
        this.page.areas.splice(this.page.selected, 1);
        this.page.selected = -1;
        this.changed(this.page);
        this.render();
    }

    private keydown(event: KeyboardEvent): void {
        if (!this.page || event.target !== this.element) return;
        // Only claim Undo. Treating Redo as another Undo can uncover private details.
        if (event.ctrlKey || event.metaKey) {
            if (event.shiftKey || event.altKey || event.key.toLowerCase() !== 'z') return;
            event.preventDefault();
            event.stopPropagation();
            this.undo();
            return;
        }
        if (event.code === 'Space' && !event.altKey) {
            event.preventDefault();
            event.stopPropagation();
            if (!event.repeat) {
                this.finishGesture(true);
                this.spacePan = true;
                this.render();
            }
            return;
        }
        const page = this.page;
        const area = page.areas[page.selected];
        const arrows = ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'];
        if (!['Enter', 'Delete', 'Backspace', 'Escape', 'PageUp', 'PageDown', '+', '=', '-', ...arrows].includes(event.key)) return;
        if (event.key === 'Escape' && page.selected < 0 && !this.gesture) return;
        event.preventDefault();
        event.stopPropagation();
        if (event.key === '+' || event.key === '=') { this.zoom(1.4); return; }
        if (event.key === '-') { this.zoom(1 / 1.4); return; }
        if (event.key === 'PageUp' || event.key === 'PageDown') {
            this.finishGesture(true);
            if (page.areas.length) {
                page.selected = page.selected < 0 ? (event.key === 'PageDown' ? 0 : page.areas.length - 1)
                    : (page.selected + (event.key === 'PageDown' ? 1 : -1) + page.areas.length) % page.areas.length;
                this.tool = 'hide';
                const selected = page.areas[page.selected]!;
                const x = page.x + selected.x * page.scale, y = page.y + selected.y * page.scale;
                if (x < 16 || y < 16 || x + selected.width * page.scale > this.element.clientWidth - 16
                    || y + selected.height * page.scale > this.element.clientHeight - 16) {
                    page.x = this.element.clientWidth / 2 - (selected.x + selected.width / 2) * page.scale;
                    page.y = this.element.clientHeight / 2 - (selected.y + selected.height / 2) * page.scale;
                }
            }
        } else if (event.key === 'Escape') { this.finishGesture(true); page.selected = -1; }
        else if (event.key === 'Delete' || event.key === 'Backspace') { this.deleteSelection(); return; }
        else if (event.key === 'Enter') {
            page.undo.push(this.copyAreas());
            const center = this.imagePoint({ x: this.element.clientWidth / 2, y: this.element.clientHeight / 2 });
            const width = Math.min(this.image.naturalWidth, this.element.clientWidth / page.scale) * .35;
            const height = Math.min(this.image.naturalHeight, 44 / page.scale);
            page.selected = page.areas.length;
            page.areas.push({ x: Math.max(0, Math.min(this.image.naturalWidth - width, center.x - width / 2)),
                y: Math.max(0, Math.min(this.image.naturalHeight - height, center.y - height / 2)), width, height });
            this.tool = 'hide';
            this.changed(page);
        } else if (area && this.tool === 'hide') {
            if (!event.repeat) page.undo.push(this.copyAreas());
            const step = event.altKey ? 1 : Math.max(1, Math.round(5 / page.scale));
            const dx = event.key === 'ArrowLeft' ? -step : event.key === 'ArrowRight' ? step : 0;
            const dy = event.key === 'ArrowUp' ? -step : event.key === 'ArrowDown' ? step : 0;
            if (event.shiftKey) {
                area.width = Math.max(1, Math.min(this.image.naturalWidth - area.x, area.width + dx));
                area.height = Math.max(1, Math.min(this.image.naturalHeight - area.y, area.height + dy));
            } else {
                area.x = Math.max(0, Math.min(this.image.naturalWidth - area.width, area.x + dx));
                area.y = Math.max(0, Math.min(this.image.naturalHeight - area.height, area.y + dy));
            }
            this.changed(page);
        } else {
            page.x += event.key === 'ArrowLeft' ? 80 : event.key === 'ArrowRight' ? -80 : 0;
            page.y += event.key === 'ArrowUp' ? 80 : event.key === 'ArrowDown' ? -80 : 0;
        }
        this.render();
    }

    render(): void {
        const page = this.page;
        if (!page) return;
        // Read the stage once, before changing the overlay or toolbar.
        const width = this.element.clientWidth, height = this.element.clientHeight;
        const w = this.image.naturalWidth * page.scale, h = this.image.naturalHeight * page.scale;
        const canPan = page.scale > this.fitScale(width, height) + .001;
        if (!canPan) this.tool = 'hide';
        page.x = w <= width - 32 ? (width - w) / 2 : Math.max(width - w - 16, Math.min(16, page.x));
        page.y = h <= height - 32 ? (height - h) / 2 : Math.max(height - h - 16, Math.min(16, page.y));
        this.sheet.style.transform = `translate(${page.x}px, ${page.y}px) scale(${page.scale})`;
        const moving = this.tool === 'move' || this.spacePan || this.gesture?.kind === 'pan';
        this.element.dataset.tool = moving ? 'move' : 'hide';
        let shapeIndex = 0;
        const shape = (tag: string, attributes: Record<string, string | number>): SVGElement => {
            const previous = this.overlay.children.item(shapeIndex++);
            const element = previous?.tagName === tag ? previous : document.createElementNS('http://www.w3.org/2000/svg', tag);
            for (const attribute of Array.from(element.attributes)) {
                if (!(attribute.name in attributes)) element.removeAttribute(attribute.name);
            }
            for (const [key, value] of Object.entries(attributes)) {
                if (element.getAttribute(key) !== String(value)) element.setAttribute(key, String(value));
            }
            if (element !== previous) {
                if (previous) previous.replaceWith(element);
                else this.overlay.append(element);
            }
            return element as SVGElement;
        };
        page.areas.forEach((area, index) => {
            shape('rect', { ...area, fill: '#000', 'data-area': index });
            if (index !== page.selected || moving) return;
            shape('rect', { ...area, fill: 'none', stroke: '#fff', 'stroke-width': 3 / page.scale, 'pointer-events': 'none' });
            shape('rect', { ...area, fill: 'none', stroke: '#087f8c', 'stroke-width': 1.5 / page.scale, 'pointer-events': 'none' });
            for (const [corner, x, y] of [['nw', area.x, area.y], ['ne', area.x + area.width, area.y], ['sw', area.x, area.y + area.height], ['se', area.x + area.width, area.y + area.height]] as const) {
                shape('circle', { cx: x, cy: y, r: 5 / page.scale, fill: '#fff', stroke: '#087f8c', 'stroke-width': 2 / page.scale, 'pointer-events': 'none' });
                shape('circle', { cx: x, cy: y, r: 22 / page.scale, fill: 'transparent', 'data-area': index, 'data-corner': corner, class: 'proof-edit-handle' });
            }
        });
        while (this.overlay.children.length > shapeIndex) this.overlay.lastElementChild?.remove();
        this.moveButton.toggleAttribute('hidden', !canPan);
        const pressed = String(this.tool === 'move');
        if (this.moveButton.getAttribute('aria-pressed') !== pressed) this.moveButton.setAttribute('aria-pressed', pressed);
        this.undoButton.toggleAttribute('disabled', !page.undo.length);
        const selected = page.areas[page.selected];
        this.deleteButton.hidden = !selected || !!this.gesture || !!this.pinch || moving;
        if (!this.deleteButton.hidden && selected) {
            const x = page.x + selected.x * page.scale, y = page.y + selected.y * page.scale;
            const right = x + selected.width * page.scale, bottom = y + selected.height * page.scale;
            // Keep removal beside the selection, clear of its 44px corner targets.
            // Try each side before using a corner of the viewport for a very large area.
            const cx = Math.max(8, Math.min(width - 52, (x + right) / 2 - 22));
            const cy = Math.max(8, Math.min(height - 52, (y + bottom) / 2 - 22));
            const candidates: [number, number][] = [[right + 28, cy], [x - 72, cy], [cx, y - 72], [cx, bottom + 28]];
            const position = candidates.find(([left, top]) => left >= 8 && top >= 8 && left + 44 <= width - 8 && top + 44 <= height - 8)
                || [width - 52, 8];
            this.deleteButton.style.left = `${position[0]}px`;
            this.deleteButton.style.top = `${position[1]}px`;
            this.deleteButton.hidden = right < 0 || bottom < 0 || x > width || y > height;
        }
        this.retryButton.toggleAttribute('hidden', !page.failed);
        this.element.dataset.saveState = page.failed ? 'failed' : page.revision !== page.savedRevision ? 'saving' : 'saved';
        this.element.setAttribute('aria-label', `Hide details on proof page${page.selected >= 0 ? `, area ${page.selected + 1} of ${page.areas.length} selected` : ''}`);
        const keyboard = this.element.matches(':focus-visible');
        // Do not reflow the page underneath an active finger or pointer.
        if (this.gesture || this.pinch) return;
        const hint = page.failed ? 'Could not save. Retry to continue.'
            : page.revision !== page.savedRevision ? 'Saving…' : page.selected >= 0
            ? keyboard ? 'Arrows: move · Shift: resize · Delete: remove' : 'Drag to adjust'
            : keyboard ? page.areas.length ? 'Enter: add · Page ↑ / ↓: select · Arrows: pan' : 'Enter: add area · Arrows: pan · + / −: zoom'
                : moving ? 'Drag to move page' : 'Drag to hide';
        if (this.status.textContent !== hint) this.status.textContent = hint;
    }

    dispose(): void {
        this.finishGesture(true);
        window.removeEventListener('keyup', this.keyup);
        window.removeEventListener('blur', this.releasePan);
        this.observer.disconnect();
        this.index = -1;
        this.page = null;
        this.image.removeAttribute('src');
        this.element.remove();
        this.controls.remove();
    }
}

export function paintProofAreas(context: CanvasRenderingContext2D, areas: readonly ProofArea[]): void {
    context.fillStyle = '#000';
    for (const area of areas) {
        const x = Math.floor(area.x), y = Math.floor(area.y);
        context.fillRect(x, y, Math.ceil(area.x + area.width) - x, Math.ceil(area.y + area.height) - y);
    }
}

async function flattenProofAreas(original: string, areas: readonly ProofArea[]): Promise<string> {
    // Restoring the original requires the athlete to explicitly remove/undo all
    // areas. Reopening, navigation and duplicate uploads never clear geometry.
    if (!areas.length) return original;
    const image = new Image();
    image.src = original;
    await image.decode();
    const canvas = document.createElement('canvas');
    canvas.width = image.naturalWidth;
    canvas.height = image.naturalHeight;
    try {
        const context = canvas.getContext('2d');
        if (!context) throw new Error('Canvas unavailable.');
        context.drawImage(image, 0, 0);
        paintProofAreas(context, areas);
        return (await encodeProofCanvas(canvas)).source;
    } finally { canvas.width = canvas.height = 0; image.src = ''; }
}

interface ProofTile {
    source: string;
    card: HTMLElement;
    preview: HTMLButtonElement;
    image: HTMLImageElement;
    title: HTMLElement;
    remove: HTMLButtonElement;
    move: HTMLButtonElement;
    // When the page last came back from its seat.
    returned?: number;
}

// A removed page leaves an empty seat in its place in the grid until pages are
// added or the step is entered again. The page itself lives only here, in this
// tab's memory: it has already left the submission, the draft and a reload.
interface ProofSeat {
    tile: ProofTile;
    page: ProofEditPage | undefined;
    element: HTMLElement;
    button: HTMLButtonElement;
    at: number;
}

// Focus moves to Restore after removal. Guard the next keyboard activation
// and the preview under a double click on Restore.
const proofSeatSettle = 500;
const proofUndoIcon = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M9 5 4 10l5 5M4 10h10a6 6 0 0 1 0 12"/></svg>';

interface ProofPageDrag {
    card: HTMLElement;
    handle: HTMLElement;
    pointerId: number;
    x: number;
    y: number;
    grabX: number;
    grabY: number;
    live: boolean;
    startIndex: number;
    frame: number;
}

// Removing a page moves focus to Restore.
// Only a new Enter press should activate the control that receives focus.
function preventRepeatedProofAction(event: KeyboardEvent): void {
    if (event.key === 'Enter' && event.repeat) event.preventDefault();
}

class ProofReview {
    private head = document.createElement('div');
    private heading = document.createElement('h3');
    private position = document.createElement('span');
    private grid = document.createElement('div');
    private tiles: ProofTile[] = [];
    private seats: ProofSeat[] = [];
    private readonly isActive: () => boolean;
    private trackerItems: HTMLFieldSetElement | null;
    readonly labels = new Map<string, string>();
    private notice = '';
    private progress: { label: string; completed: number; total: number } | null = null;
    private dialog: HTMLDialogElement | null = null;
    private viewerIndex = 0;
    private opener: Element | null = null;
    private editor: ProofRedaction | null = null;
    private editPages: Map<string, ProofEditPage>;
    private maskDraft: ProofMaskDraft;
    private pdfRedactions = new Map<PdfProofAppearance, SavedPdfRedaction>();
    private lastPdfDetail: { original: string; detail: PdfPrintDetail } | undefined;
    private pdfCopyDecisions = new WeakMap<PdfProofAppearance, WeakMap<PdfProofAppearance, boolean>>();
    private pdfRedactionRevision = 0;
    private saveTask: Promise<void> | null = null;
    private editingPending: (pending: boolean) => void;
    private replaceSources: (replacements: Map<string, string>) => Promise<void>;
    // Pages already on screen; anything new is revealed as it arrives.
    private shown = new Set<string>();
    private shownProgress = 0;
    private container: HTMLElement;
    private uploadButton: HTMLButtonElement;
    private images: string[];
    private drag: ProofPageDrag | null = null;
    private changed: () => Promise<boolean> | undefined;
    private shouldWarnBeforeLeaving: () => boolean;
    private warnBeforeLeaving = (event: BeforeUnloadEvent): void => {
        if (!this.progress && !this.shouldWarnBeforeLeaving()) return;
        event.preventDefault();
        event.returnValue = '';
    };

    constructor(container: HTMLElement, uploadButton: HTMLButtonElement, images: string[], changed: () => Promise<boolean> | undefined, shouldWarnBeforeLeaving: () => boolean,
        replaceSources: (replacements: Map<string, string>) => Promise<void>, editingPending: (pending: boolean) => void,
        maskDraft: ProofMaskDraft, trackerItems: HTMLFieldSetElement | null, isActive: () => boolean) {
        this.container = container;
        this.uploadButton = uploadButton;
        this.images = images;
        this.changed = changed;
        this.shouldWarnBeforeLeaving = shouldWarnBeforeLeaving;
        this.replaceSources = replaceSources;
        this.editingPending = editingPending;
        this.maskDraft = maskDraft;
        proofReviewsByPages.set(images, this);
        this.editPages = proofEdits.get(images) || new Map();
        proofEdits.set(images, this.editPages);
        images.forEach(image => this.shown.add(image));
        this.trackerItems = trackerItems;
        this.isActive = isActive;
        this.head.className = 'proof-review-head';
        this.heading.className = 'proof-review-heading';
        this.grid.className = 'proof-page-grid';
        this.position.className = 'visually-hidden';
        this.position.setAttribute('role', 'status');
        this.head.append(this.heading, this.position);
        container.classList.add('proof-review-panel');
        container.replaceChildren(this.head, this.grid);
        document.addEventListener('keydown', this.undoKey);
    }

    // Ctrl+Z brings back the latest removed page while focus is in the proof
    // section. A text field and the page editor keep their own undo.
    private undoKey = (event: KeyboardEvent): void => {
        if (!this.seats.length || event.defaultPrevented || event.isComposing || this.progress || this.drag || this.container.hidden) return;
        if (!(event.ctrlKey || event.metaKey) || event.shiftKey || event.altKey || event.key.toLowerCase() !== 'z') return;
        if (!this.isActive() || !this.container.getClientRects().length) return;
        const active = document.activeElement ?? document.body;
        if (document.querySelector(':modal')) return;
        let section: Element | null = this.container;
        while (section && !section.contains(this.uploadButton)) section = section.parentElement;
        if ((active !== document.body && !section?.contains(active)) || active.closest('textarea, select, [contenteditable]:not([contenteditable="false"]), '
            + 'input:not([type="checkbox"], [type="radio"], [type="button"], [type="file"])')) return;
        event.preventDefault();
        if (!event.repeat) this.restore(this.seats[this.seats.length - 1]!);
    };

    get hasSeats(): boolean {
        return this.seats.length > 0;
    }

    // Re-entering the step, or adding pages, closes every seat in one move.
    closeSeats(animate: boolean): void {
        if (!this.seats.length) return;
        const motion = animate && typeof HTMLElement.prototype.animate === 'function' && !window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        const before = motion ? this.tiles.map(({ card }) => ({ card, x: card.offsetLeft, y: card.offsetTop })) : [];
        for (const { element } of this.seats.splice(0)) element.remove();
        const shifts = before.map(({ card, x, y }) => ({ card, dx: x - card.offsetLeft, dy: y - card.offsetTop }));
        for (const { card, dx, dy } of shifts) {
            if (dx || dy) card.animate([{ translate: `${dx}px ${dy}px` }, { translate: '0 0' }], { duration: 220, easing: 'cubic-bezier(0.2, 0, 0, 1)' });
        }
    }

    revealPastedPage(): void {
        // Keep Upload in the frame when it fits alongside the latest page.
        const slot = this.grid.lastElementChild;
        if (slot) window.LwcFlowActionDock?.ensureClear?.(slot, { context: this.uploadButton, behavior: 'instant' });
    }

    setProgress(progress: { label: string; completed: number; total: number } | null): void {
        // A paste can start while a pointer is still down.
        if (progress) this.finishDrag();
        // New pages join the end, so the seats left by removed pages close first.
        if (progress && !this.progress) this.closeSeats(true);
        this.progress = progress;
        // Pages lay out for preparing files too, so the first page lands without a second layout.
        document.body?.classList.toggle('proof-upload-preparing', Boolean(progress));
        this.renderProgress();
        this.render();
    }

    announce(message: string): void {
        if (this.notice === message) return;
        this.notice = message;
        this.render();
    }

    render(): void {
        if (this.progress || this.images.length) {
            window.addEventListener('beforeunload', this.warnBeforeLeaving);
        } else {
            window.removeEventListener('beforeunload', this.warnBeforeLeaving);
        }
        const pending = this.pendingPages();
        // With every page removed, the seats still offer the way back.
        this.container.hidden = !this.images.length && !this.progress && !this.notice && !pending.length && !this.seats.length;
        const count = `${this.images.length} proof ${this.images.length === 1 ? 'page' : 'pages'}`;
        if (this.heading.textContent !== count) this.heading.textContent = count;
        this.renderPages(pending.length > 0);
        this.renderFeedback(pending);
    }

    private renderProgress(): void {
        this.head.querySelector('.proof-preparation')?.remove();
        if (!this.progress) this.shownProgress = 0;
        if (this.progress) {
            const status = document.createElement('div');
            status.className = 'proof-preparation';
            status.setAttribute('role', 'status');
            const label = document.createElement('span');
            label.textContent = this.progress.label;
            const meter = document.createElement('progress');
            meter.max = this.progress.total;
            meter.value = this.progress.completed;
            meter.setAttribute('aria-label', 'Preparing proof files');
            // The drawn bar starts where the last one stopped and creeps toward the
            // next file while it is prepared, so a single file never sits at zero.
            const ratio = this.progress.total ? Math.min(1, this.progress.completed / this.progress.total) : 0;
            const next = this.progress.total ? Math.min(1, (Math.floor(this.progress.completed) + 0.85) / this.progress.total) : 0;
            const bar = document.createElement('span');
            bar.className = 'proof-preparation-bar';
            bar.setAttribute('aria-hidden', 'true');
            bar.style.setProperty('--proof-from', String(Math.min(this.shownProgress, ratio)));
            bar.style.setProperty('--proof-to', String(ratio));
            bar.style.setProperty('--proof-creep', String(Math.max(ratio, next)));
            bar.appendChild(document.createElement('span'));
            this.shownProgress = ratio;
            status.append(label, meter, bar);
            this.head.appendChild(status);
        }
    }

    private renderPages(savingEdits: boolean): void {
        const preparing = Boolean(this.progress);
        this.grid.setAttribute('aria-busy', String(preparing));
        // Keep the actual decoded image and its focused button in the document while
        // files arrive. Separate tiles can have identical pixels after redaction.
        const previous = this.tiles.slice();
        let arriving = 0;
        this.tiles = this.images.map(source => {
            const index = previous.findIndex(tile => tile.source === source);
            if (index >= 0) return previous.splice(index, 1)[0]!;
            const elapsed = this.shown.has(source) ? 0 : arriving++ * 70;
            return this.createTile(source, elapsed);
        });
        this.layout();
        previous.forEach(tile => tile.card.remove());

        const singlePage = this.images.length < 2;
        const busy = preparing || savingEdits;
        this.tiles.forEach((tile, index) => {
            this.numberTile(tile, index);
            if (tile.move.hidden !== singlePage) tile.move.hidden = singlePage;
            if (tile.move.disabled !== busy) tile.move.disabled = busy;
            if (tile.remove.disabled !== preparing) tile.remove.disabled = preparing;
        });
        this.updateInspectability();

        const pending = this.progress ? Math.max(1, this.progress.total - Math.floor(this.progress.completed)) : 0;
        const slots = this.images.length + this.seats.length + Math.min(pending, Math.max(0, maxProofImages - this.images.length));
        while (this.grid.children.length > slots) this.grid.lastElementChild!.remove();
        while (this.grid.children.length < slots) {
            const placeholder = document.createElement('div');
            placeholder.className = 'proof-page-pending';
            placeholder.setAttribute('aria-hidden', 'true');
            placeholder.innerHTML = '<span class="proof-page-pending-sheet"><i class="fas fa-file-medical"></i></span><span class="proof-page-pending-line"></span><span class="proof-page-pending-line"></span>';
            this.grid.appendChild(placeholder);
        }
    }

    // Pages fill the grid's places in order. A seat keeps its place, so the
    // pages around it never slide under a pointer. The card that holds focus or
    // a drag never leaves the DOM; everything else is placed around it.
    private layout(pinned?: Element | null): void {
        const seats = new Map<Element, ProofSeat>(this.seats.map(seat => [seat.element, seat]));
        const desired: Element[] = [];
        let next = 0;
        for (const child of Array.from(this.grid.children)) {
            const seat = seats.get(child);
            if (seat) {
                const name = `Restore proof page ${next + 1}`;
                if (seat.button.getAttribute('aria-label') !== name) {
                    seat.button.setAttribute('aria-label', name);
                    seat.button.title = name;
                }
                desired.push(child);
            } else if (child.classList.contains('proof-page-card') && next < this.tiles.length) desired.push(this.tiles[next++]!.card);
        }
        while (next < this.tiles.length) desired.push(this.tiles[next++]!.card);
        pinned ??= this.drag?.card ?? (this.grid.contains(document.activeElement) ? document.activeElement!.closest('.proof-page-card') : null);
        const at = pinned ? desired.indexOf(pinned) : -1;
        if (at < 0) {
            desired.forEach((node, i) => { if (this.grid.children[i] !== node) this.grid.insertBefore(node, this.grid.children[i] ?? null); });
        } else {
            for (let i = at - 1; i >= 0; i--) if (desired[i]!.nextElementSibling !== desired[i + 1]) this.grid.insertBefore(desired[i]!, desired[i + 1]!);
            for (let i = at + 1; i < desired.length; i++) {
                const after = desired[i - 1]!.nextElementSibling;
                if (after !== desired[i]) this.grid.insertBefore(desired[i]!, after);
            }
        }
    }

    private seatIndex(seat: ProofSeat): number {
        let index = 0;
        for (const child of Array.from(this.grid.children)) {
            if (child === seat.element) break;
            if (child.classList.contains('proof-page-card')) index++;
        }
        return index;
    }

    private numberTile(tile: ProofTile, index: number): void {
        const number = index + 1;
        const page = `Page ${number}`;
        if (tile.title.textContent !== page) {
            tile.title.textContent = page;
            tile.image.alt = `Proof image ${number}`;
            tile.remove.setAttribute('aria-label', `Remove proof page ${number}`);
            tile.move.setAttribute('aria-label', `Move proof page ${number}`);
        }
        const label = this.labels.get(tile.source);
        const action = this.progress ? 'Inspect' : 'Hide details on';
        const name = `${action} proof page ${number}${label ? ': ' + label : ''}`;
        if (tile.preview.getAttribute('aria-label') !== name) tile.preview.setAttribute('aria-label', name);
    }

    private updateInspectability(): void {
        let ready = false;
        for (const tile of this.tiles) {
            const available = tile.image.complete && tile.image.naturalWidth > 0 && (!this.progress || !!window.LwcImageViewer);
            if (tile.preview.disabled === available) tile.preview.disabled = !available;
            if (available) ready = true;
        }
        if (this.trackerItems && this.trackerItems.disabled === ready) this.trackerItems.disabled = !ready;
    }

    private createTile(source: string, elapsed: number): ProofTile {
        const card = document.createElement('article');
        card.className = 'proof-page-card';
        if (!this.shown.has(source)) {
            this.shown.add(source);
            if (!window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
                card.classList.add('is-arriving');
                card.style.setProperty('--proof-elapsed', `${elapsed}ms`);
                // The page is already here when the media preference or visibility changes later.
                const finish = (event: AnimationEvent) => {
                    if (event.animationName !== 'proof-sheet-scan') return;
                    card.classList.remove('is-arriving');
                    card.removeEventListener('animationend', finish);
                    card.removeEventListener('animationcancel', finish);
                };
                card.addEventListener('animationend', finish);
                card.addEventListener('animationcancel', finish);
            }
        }
        const preview = this.button('', 'proof-page-preview', () => {
            // The page just came back under this press's twin.
            if (performance.now() - (tile.returned ?? -Infinity) < proofSeatSettle) return;
            this.finishDrag();
            if (this.progress) {
                const images = this.tiles.filter(tile => !tile.preview.disabled).map(tile => tile.image);
                void window.LwcImageViewer?.open(image, { images, pushHistory: false });
            } else {
                this.open(this.tiles.findIndex(tile => tile.card === card));
            }
        });
        const image = document.createElement('img');
        image.src = source;
        image.addEventListener('load', () => this.updateInspectability(), { once: true });
        const previewLabel = document.createElement('span');
        previewLabel.textContent = 'Click to censor';
        previewLabel.className = 'proof-page-edit-hint';
        previewLabel.setAttribute('aria-hidden', 'true');
        const hint = document.createElement('span');
        hint.className = 'proof-page-zoom-hint';
        hint.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="m15 5 4 4M4 20l4-1L20 7a2.8 2.8 0 0 0-4-4L4 15z"/><path d="M11 20h9"/></svg>';
        hint.setAttribute('aria-hidden', 'true');
        const affordance = document.createElement('span');
        affordance.className = 'proof-page-edit-affordance';
        affordance.append(hint, previewLabel);
        preview.append(image, affordance);
        const caption = document.createElement('div');
        caption.className = 'proof-page-caption';
        const title = document.createElement('strong');
        const label = document.createElement('span');
        label.className = 'proof-page-source';
        label.textContent = this.labels.get(source) || 'Attached image';
        label.title = label.textContent;
        // The grip picks the page up; with a mouse, so does the whole caption.
        const move = document.createElement('button');
        move.type = 'button';
        move.className = 'proof-page-move';
        move.setAttribute('aria-keyshortcuts', 'ArrowLeft ArrowUp ArrowRight ArrowDown Home End');
        move.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="9" cy="6" r="1.7"/><circle cx="15" cy="6" r="1.7"/><circle cx="9" cy="12" r="1.7"/><circle cx="15" cy="12" r="1.7"/><circle cx="9" cy="18" r="1.7"/><circle cx="15" cy="18" r="1.7"/></svg>';
        move.addEventListener('keydown', event => this.moveByKey(event, card));
        caption.addEventListener('pointerdown', event => {
            if (move.disabled || move.hidden) return;
            if (move.contains(event.target as Node)) this.startDrag(event, card, move);
            else if (event.pointerType === 'mouse') this.startDrag(event, card, caption);
        });
        caption.append(title, label, move);
        const remove = this.button('Remove', 'proof-page-remove', () => {
            if (!card.isConnected || this.progress || !this.tiles.includes(tile)) return;
            this.finishDrag();
            const bounds = image.getBoundingClientRect();
            // Submission state and validation change in this click, before any
            // animation. Only an inert copy of the sheet leaves the seat.
            this.removePage(tile);
            const page = this.editPages.get(source);
            if (page && page.revision !== page.savedRevision) return;
            if (window.matchMedia('(prefers-reduced-motion: reduce)').matches || typeof card.animate !== 'function') return;
            const sheet = document.createElement('img');
            sheet.src = source;
            sheet.alt = '';
            sheet.className = 'proof-page-exit';
            sheet.setAttribute('aria-hidden', 'true');
            sheet.inert = true;
            Object.assign(sheet.style, {
                left: `${bounds.left}px`, top: `${bounds.top}px`,
                width: `${bounds.width}px`, height: `${bounds.height}px`
            });
            document.body.appendChild(sheet);
            const exit = sheet.animate([
                { opacity: 1, scale: '1' },
                { opacity: 0, scale: '0.9' }
            ], { duration: 140, easing: 'cubic-bezier(0.3, 0, 1, 1)' });
            exit.addEventListener('finish', () => sheet.remove(), { once: true });
            exit.addEventListener('cancel', () => sheet.remove(), { once: true });
        });
        remove.addEventListener('keydown', preventRepeatedProofAction);
        card.addEventListener('focusin', () => revealProofPage(document.activeElement));
        // Remove sits over the page, so it is read and tabbed to before the caption's grip.
        card.append(preview, remove, caption);
        const tile: ProofTile = { source, card, preview, image, title, remove, move };
        return tile;
    }

    // Pages are submitted in this order, so a retaken page can go back where
    // it belongs. The moved card itself never leaves the DOM: its neighbours
    // step around it, so pointer capture and keyboard focus stay on it.
    private reorder(from: number, to: number): void {
        const moved = this.tiles[from]!;
        const neighbours = to < from ? this.tiles.slice(to, from) : this.tiles.slice(from + 1, to + 1);
        const animate = typeof moved.card.animate === 'function' && !window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        const before = animate ? neighbours.map(({ card }) => ({ card, x: card.offsetLeft, y: card.offsetTop })) : [];

        for (const { card } of neighbours) card.classList.remove('is-arriving');
        // Move the tile by identity. Two sheets can have identical pixels after masking.
        this.tiles.splice(from, 1);
        this.tiles.splice(to, 0, moved);
        this.images.splice(from, 1);
        this.images.splice(to, 0, moved.source);
        // Its neighbours step around it, and around any seat, which keeps its place.
        this.layout(moved.card);
        for (let i = Math.min(from, to); i <= Math.max(from, to); i++) this.numberTile(this.tiles[i]!, i);

        const shifts = before.map(({ card, x, y }) => ({ card, dx: x - card.offsetLeft, dy: y - card.offsetTop }));
        for (const { card, dx, dy } of shifts) {
            if (dx || dy) card.animate([{ translate: `${dx}px ${dy}px` }, { translate: '0 0' }], { duration: 180, easing: 'cubic-bezier(0.2, 0, 0, 1)' });
        }
    }

    private moveByKey(event: KeyboardEvent, card: HTMLElement): void {
        if (event.altKey || event.ctrlKey || event.metaKey || this.drag) return;
        const from = this.tiles.findIndex(tile => tile.card === card);
        const last = this.tiles.length - 1;
        const step: Record<string, number> = { ArrowLeft: from - 1, ArrowUp: from - 1, ArrowRight: from + 1, ArrowDown: from + 1, Home: 0, End: last };
        if (!(event.key in step) || from < 0) return;
        event.preventDefault();
        const to = Math.max(0, Math.min(last, step[event.key]!));
        if (to === from) return;
        this.reorder(from, to);
        const moved = this.tiles[to]!;
        this.position.textContent = `Moved proof page ${from + 1} to ${to + 1} of ${this.tiles.length}.`;
        moved.move.focus({ preventScroll: true });
        moved.move.scrollIntoView({ block: 'nearest' });
        // The grip never lost focus, so the card's own focus handling has not run.
        revealProofPage(moved.move);
        void this.changed();
    }

    private startDrag(event: PointerEvent, card: HTMLElement, handle: HTMLElement): void {
        if (this.drag || event.button !== 0 || !event.isPrimary) return;
        // No text selection, and on touch the grip holds the page instead of scrolling.
        event.preventDefault();
        const bounds = card.getBoundingClientRect();
        this.drag = {
            card, handle, pointerId: event.pointerId, x: event.clientX, y: event.clientY,
            grabX: event.clientX - bounds.left, grabY: event.clientY - bounds.top,
            live: false, startIndex: this.tiles.findIndex(tile => tile.card === card), frame: 0
        };
        handle.setPointerCapture(event.pointerId);
        handle.addEventListener('pointermove', this.dragMove);
        handle.addEventListener('pointerup', this.dragEnd);
        handle.addEventListener('pointercancel', this.dragEnd);
        handle.addEventListener('lostpointercapture', this.dragEnd);
        if (event.pointerType !== 'mouse') this.lift(this.drag);
    }

    private lift(drag: ProofPageDrag): void {
        drag.live = true;
        drag.card.classList.add('is-dragging');
        this.grid.classList.add('is-sorting');
    }

    private dragMove = (event: PointerEvent): void => {
        const drag = this.drag;
        if (!drag || event.pointerId !== drag.pointerId) return;
        if (!drag.live) {
            if (Math.hypot(event.clientX - drag.x, event.clientY - drag.y) < 4) return;
            this.lift(drag);
        }
        drag.x = event.clientX;
        drag.y = event.clientY;
        if (!drag.frame) drag.frame = requestAnimationFrame(this.dragFrame);
    };

    private dragFrame = (): void => {
        const drag = this.drag;
        if (!drag) return;
        drag.frame = 0;
        this.follow(drag, true);
    };

    // Measure the slots once per frame, ignoring any neighbour's animation.
    // Use the grab point, not the centre of a row stretched by a long filename.
    private follow(drag: ProofPageDrag, scroll: boolean): void {
        const { card } = drag;
        const grid = this.grid.getBoundingClientRect();
        const left = drag.x - grid.left - drag.grabX;
        const top = drag.y - grid.top - drag.grabY;
        let from = -1;
        let target = -1;
        let best = Infinity;
        this.tiles.forEach((tile, index) => {
            if (tile.card === card) from = index;
            const distance = Math.hypot(left - tile.card.offsetLeft, top - tile.card.offsetTop);
            if (distance < best) { best = distance; target = index; }
        });
        if (from < 0) return;
        if (target !== from) this.reorder(from, target);

        // The 4% lift extends 2% on each side. Leave room for the halo too.
        const width = card.offsetWidth;
        const height = card.offsetHeight;
        const x = Math.max(width * .02 + 3, Math.min(left, grid.width - width * 1.02 - 3));
        const y = Math.max(height * .02 + 3, Math.min(top, this.grid.clientHeight - height * 1.02 - 3));
        const translate = `${x - card.offsetLeft}px ${y - card.offsetTop}px`;
        if (scroll) {
            const upper = Math.max(window.visualViewport?.offsetTop ?? 0, window.lwcPageHeaderInset?.(card) ?? 0);
            let lower = window.lwcPopupBottom?.(card) ?? window.innerHeight;
            const footer = this.container.querySelector<HTMLElement>('.proof-review-feedback');
            if (footer && getComputedStyle(footer).position === 'sticky') lower = Math.min(lower, footer.getBoundingClientRect().top);
            const edge = Math.min(96, Math.max(0, lower - upper) / 3);
            // Stop once the first or last row is fully in view.
            const up = Math.min(0, Math.max(-16, grid.top - upper, (drag.y - upper - edge) / 5));
            const down = Math.max(0, Math.min(16, grid.bottom - lower, (drag.y - lower + edge) / 5));
            const speed = Math.round(up + down);
            if (speed < 0 ? window.scrollY > 0 : speed > 0 && window.scrollY + window.innerHeight < document.documentElement.scrollHeight) {
                window.scrollBy({ top: speed, behavior: 'instant' });
                drag.frame = requestAnimationFrame(this.dragFrame);
            }
        }
        card.style.translate = translate;
    }

    private dragEnd = (event: PointerEvent): void => {
        const drag = this.drag;
        if (!drag || event.pointerId !== drag.pointerId) return;
        // A quick flick can land between frames. Commit its actual destination.
        if (event.type === 'pointerup' && drag.live) {
            drag.x = event.clientX;
            drag.y = event.clientY;
            this.follow(drag, false);
        }
        this.finishDrag();
    };

    private finishDrag(): void {
        const drag = this.drag;
        if (!drag) return;
        this.drag = null;
        cancelAnimationFrame(drag.frame);
        const { card, handle, pointerId } = drag;
        handle.removeEventListener('pointermove', this.dragMove);
        handle.removeEventListener('pointerup', this.dragEnd);
        handle.removeEventListener('pointercancel', this.dragEnd);
        handle.removeEventListener('lostpointercapture', this.dragEnd);
        if (handle.hasPointerCapture(pointerId)) handle.releasePointerCapture(pointerId);
        if (!drag.live) return;
        const from = card.style.translate || '0 0';
        card.style.translate = '';
        card.classList.remove('is-dragging');
        this.grid.classList.remove('is-sorting');
        if (typeof card.animate === 'function' && !window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
            card.animate([{ translate: from, scale: '1.04' }, { translate: '0 0', scale: '1' }], { duration: 160, easing: 'cubic-bezier(0.2, 0, 0, 1)' });
        }
        if (this.tiles[drag.startIndex]?.card !== card) void this.changed();
    }

    // The page leaves the submission, the draft and a reload at once; only its
    // card stays, emptied, as the seat that can bring it back.
    private removePage(tile: ProofTile): void {
        let index = this.tiles.indexOf(tile);
        if (this.images[index] !== tile.source) index = this.images.indexOf(tile.source);
        if (index < 0) return;
        this.images.splice(index, 1);
        this.tiles.splice(this.tiles.indexOf(tile), 1);
        this.shown.delete(tile.source);
        this.notice = '';
        const { card } = tile;
        // Filenames wrap independently in each row. Keep the exact row height,
        // including fractional pixels, before changing any classes or children.
        const height = getComputedStyle(card).height;
        card.classList.remove('is-arriving');
        const element = document.createElement('div');
        element.className = 'proof-page-seat';
        element.style.minHeight = height;
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'proof-page-restore';
        button.innerHTML = proofUndoIcon;
        const seat: ProofSeat = { tile, page: this.editPages.get(tile.source), element, button, at: performance.now() };
        button.addEventListener('keydown', preventRepeatedProofAction);
        button.addEventListener('click', event => {
            // A pointer must move away from the X to reach the centered arrow.
            if (event.detail > 0 || performance.now() - seat.at >= proofSeatSettle) this.restore(seat);
        });
        // A press on the empty seat keeps focus on its way back.
        element.addEventListener('mousedown', event => {
            if (!button.contains(event.target as Node)) event.preventDefault();
        });
        element.append(button);
        card.replaceWith(element);
        this.seats.push(seat);
        this.render();
        this.changed();
        // Focus stays in the same place, on the way back.
        button.focus({ preventScroll: true });
    }

    // The page returns to its seat, with its label and hidden areas.
    private restore(seat: ProofSeat): void {
        const at = this.seats.indexOf(seat);
        if (at < 0 || this.progress || this.drag || !this.isActive() || this.dialog?.open) return;
        // A save can outlive the card. Keep the seat until we can restore only
        // the flattened image. A failed save leaves Retry and the seat intact.
        const { page, button, element } = seat;
        if (page && page.revision !== page.savedRevision) {
            void this.saveTask?.then(() => {
                if (page.revision === page.savedRevision) this.restore(seat);
            });
            return;
        }
        this.seats.splice(at, 1);
        const focused = button === document.activeElement;
        const source = page?.current ?? seat.tile.source;
        const index = this.seatIndex(seat);
        this.shown.add(source);
        const tile = source === seat.tile.source ? seat.tile : this.createTile(source, 0);
        element.replaceWith(tile.card);
        tile.returned = performance.now();
        this.images.splice(index, 0, source);
        this.tiles.splice(index, 0, tile);
        this.notice = '';
        this.render();
        this.changed();
        if (!window.matchMedia('(prefers-reduced-motion: reduce)').matches && typeof tile.card.animate === 'function') {
            tile.card.animate([{ opacity: 0, scale: '0.94' }, { opacity: 1, scale: '1' }], { duration: 160, easing: 'cubic-bezier(0.2, 0, 0, 1)' });
        }
        if (focused) {
            const focusPreview = () => {
                if (document.activeElement === document.body) tile.preview.focus({ preventScroll: true });
            };
            if (tile.preview.disabled) tile.image.addEventListener('load', focusPreview, { once: true });
            else focusPreview();
        }
    }

    private renderFeedback(pending: ProofEditPage[]): void {
        this.container.querySelector(':scope > .proof-review-feedback')?.remove();
        if (!this.notice && !pending.length) return;
        const failed = pending.some(page => page.failed);
        const status = document.createElement('div');
        status.className = 'proof-review-feedback';
        status.tabIndex = -1;
        const message = document.createElement('span');
        message.className = 'proof-upload-notice';
        message.setAttribute('role', 'status');
        message.textContent = failed ? 'Hidden areas could not be saved.' : pending.length ? 'Saving hidden areas…' : this.notice;
        status.appendChild(message);
        if (failed) status.appendChild(this.button('Retry', 'proof-save-retry', () => { void this.savePending(); }));
        this.container.appendChild(status);
    }

    private button(label: string, className: string, click: () => void): HTMLButtonElement {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = className;
        button.textContent = label;
        button.addEventListener('click', click);
        return button;
    }

    private open(index: number): void {
        this.viewerIndex = index;
        if (!this.dialog) {
            const dialog = document.createElement('dialog');
            dialog.className = 'proof-review-dialog is-editing';
            dialog.setAttribute('aria-label', 'Hide details');
            dialog.innerHTML = `<div class="proof-review-toolbar"><div class="proof-review-title"><span class="proof-review-position" role="status"></span><h2></h2></div><button type="button" class="proof-review-close" aria-label="Close proof editor">Close</button></div><div class="proof-review-filmstrip" role="group" aria-label="Proof pages"></div>`;
            dialog.querySelector('.proof-review-close')!.addEventListener('click', () => dialog.close());
            dialog.addEventListener('keydown', wrapProofDialogTab);
            dialog.addEventListener('keydown', event => {
                if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey || event.metaKey) return;
                const inFilmstrip = document.activeElement?.closest('.proof-review-filmstrip');
                if (!inFilmstrip) return;
                if (['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) {
                    event.preventDefault();
                    const index = event.key === 'Home' ? 0 : event.key === 'End' ? this.images.length - 1
                        : this.viewerIndex + (event.key === 'ArrowLeft' ? -1 : 1);
                    this.viewerIndex = Math.max(0, Math.min(this.images.length - 1, index));
                    this.updateViewer();
                    dialog.querySelector<HTMLButtonElement>('.proof-review-thumb[aria-current="true"]')?.focus({ preventScroll: true });
                }
            });
            dialog.addEventListener('click', event => {
                if (event.target !== dialog) return;
                const box = dialog.getBoundingClientRect();
                if (event.clientX < box.left || event.clientX > box.right || event.clientY < box.top || event.clientY > box.bottom) dialog.close();
            });
            dialog.addEventListener('close', () => {
                if (dialog.open) return;
                window.removeEventListener('resize', this.revealThumbnail);
                this.editor?.dispose();
                this.editor = null;
                document.body.classList.remove('proof-review-open');
                const active = document.activeElement;
                if (!active || active === document.body || active === this.opener || dialog.contains(active)) {
                    this.container.querySelectorAll<HTMLButtonElement>('.proof-page-preview')[this.viewerIndex]?.focus();
                }
            });
            this.dialog = dialog;
            document.body.appendChild(dialog);
            const resize = new ResizeObserver(() => this.fitNavigation());
            resize.observe(dialog);
            resize.observe(dialog.querySelector<HTMLElement>('.proof-review-toolbar')!);
            void document.fonts.ready.then(() => this.fitNavigation());
        }
        this.editor?.dispose();
        this.editor = new ProofRedaction(page => this.queueSave(page), () => { void this.savePending(); });
        this.dialog.querySelector('.proof-review-toolbar')!.after(this.editor.element);
        this.dialog.append(this.editor.controls);
        this.buildFilmstrip();
        document.body.classList.add('proof-review-open');
        this.opener = document.activeElement;
        this.dialog.showModal();
        window.addEventListener('resize', this.revealThumbnail);
        this.updateViewer();
        this.editor.element.focus();
    }

    private buildFilmstrip(): void {
        const strip = this.dialog?.querySelector<HTMLElement>('.proof-review-filmstrip');
        if (!strip) return;
        strip.replaceChildren();
        strip.hidden = this.images.length < 2;
        this.images.forEach((source, index) => {
            const thumb = this.button('', 'proof-review-thumb', () => {
                this.viewerIndex = index;
                this.updateViewer();
            });
            thumb.setAttribute('aria-label', `Proof page ${index + 1}`);
            const sheet = document.createElement('span');
            sheet.className = 'proof-review-thumb-sheet';
            sheet.style.backgroundImage = `url("${source}")`;
            thumb.appendChild(sheet);
            strip.appendChild(thumb);
        });
    }

    private fitNavigation(): void {
        if (!this.dialog?.open) return;
        const dialog = this.dialog;
        dialog.classList.remove('is-compact-title');
        const title = dialog.querySelector<HTMLElement>('h2')!;
        // A long filename can become a tall column between the page count and Close.
        const width = title.clientWidth;
        dialog.classList.toggle('is-compact-title', width < parseFloat(getComputedStyle(title).fontSize) * 3 || title.clientHeight > width);
        this.revealThumbnail();
    }

    // A transiently wider filmstrip can lose its scroll position even if
    // the title and dialog end the frame at exactly their original sizes.
    private revealThumbnail = (): void => {
        this.dialog?.querySelector<HTMLElement>('.proof-review-thumb[aria-current="true"]')
            ?.scrollIntoView({ block: 'center', inline: 'center', behavior: 'instant' });
    };

    private updateViewer(): void {
        const dialog = this.dialog;
        const source = this.images[this.viewerIndex];
        if (!dialog || !source) return;
        const title = dialog.querySelector('h2')!;
        title.textContent = this.labels.get(source) || `Proof page ${this.viewerIndex + 1}`;
        title.title = title.textContent;
        dialog.querySelector('.proof-review-position')!.textContent = `${this.viewerIndex + 1} / ${this.images.length}`;
        dialog.querySelectorAll<HTMLButtonElement>('.proof-review-thumb').forEach((thumb, index) => {
            const current = index === this.viewerIndex;
            thumb.tabIndex = current ? 0 : -1;
            if (current) thumb.setAttribute('aria-current', 'true');
            else thumb.removeAttribute('aria-current');
        });
        this.fitNavigation();
        if (this.editor) void this.editor.show(this.viewerIndex, this.editPage(source));
    }

    private editPage(source: string): ProofEditPage {
        let page = this.editPages.get(source);
        if (!page) {
            page = newProofEditPage(source);
            this.editPages.set(source, page);
        }
        return page;
    }

    rememberPdfAppearance(source: string, appearance: PdfProofAppearance | undefined): void {
        if (appearance) this.editPage(source).pdfAppearance ??= appearance;
    }

    async restoreDraft(source: string, identity: ProofMaskPage, rendition?: string, excerptLabel?: string): Promise<string | null> {
        const page = this.editPage(source);
        if (this.maskDraft.available && rendition && page.pdfAppearance) {
            const appearance = page.pdfAppearance;
            identity.print = { content: appearance.content, layout: pdfLayoutFingerprint(appearance.samples), rendition,
                text: appearance.textOnly ? appearance.textFingerprint : '' };
        }
        const known = page.draftPage;
        if (known && identity.keys.some(k => known.keys.includes(k))) {
            if (known.printDecision) bindPrintChoice(identity);
            const additional = identity.keys.filter(k => !known.keys.includes(k));
            if (additional.length) {
                known.keys.push(...additional);
                if (page.committedAreas.length) this.rememberDraft(page);
            }
            return page.current;
        }
        let areas = this.maskDraft.restore(identity);
        if (areas === undefined && excerptLabel && identity.print && page.pdfAppearance) {
            const recovered = await this.matchStoredPrint(page, identity, identity.print, page.pdfAppearance, excerptLabel);
            if (recovered === null) return null;
            areas = recovered;
        }
        if (areas?.length) {
            const flattened = await flattenProofAreas(page.original, areas);
            // Restore only this incoming attachment. A clean, pixel-identical sheet
            // already attached from a different report keeps its own pixels.
            const restored = this.editPage(flattened);
            restored.original = page.original;
            delete restored.flattenedAreas;
            restored.areas = areas;
            restored.committedAreas = areas.map(a => ({ ...a }));
            restored.draftPage = identity;
            if (page.pdfAppearance) restored.pdfAppearance = page.pdfAppearance;
            if (source !== flattened && !this.images.includes(source)) this.editPages.delete(source);
            this.announce('Your redactions were restored.');
            this.rememberDraft(restored);
            return flattened;
        }
        if (identity.printDecision) {
            const clean = this.editPage(page.original);
            clean.draftPage = identity;
            if (page.pdfAppearance) clean.pdfAppearance = page.pdfAppearance;
            this.rememberDraft(clean);
            return clean.original;
        }
        page.draftPage ??= identity;
        return page.current;
    }

    private async matchStoredPrint(page: ProofEditPage, identity: ProofMaskPage, print: PdfMaskPrint,
        appearance: PdfProofAppearance, label: string): Promise<ProofArea[] | null | undefined> {
        const inMemory = new Set([...this.pdfRedactions.values()].flatMap(saved => saved.sourceKeys));
        const candidates = [];
        for (const saved of this.maskDraft.prints()) {
            const previous = saved.print!;
            if (saved.keys.some(key => inMemory.has(key)) || (previous.text && print.text && previous.text !== print.text)) continue;
            const aspect = previous.content.width * print.content.height / (previous.content.height * print.content.width);
            const distance = pdfLayoutDistance(previous.layout, print.layout);
            if (Math.abs(aspect - 1) > .035 || distance > 12) continue;
            const samePixels = previous.rendition === print.rendition;
            const areas = samePixels ? saved.areas.map(area => ({ ...area })) : saved.areas.map(area => projectPdfRedaction(area, previous, appearance));
            if (areas.some(area => area.width <= 0 || area.height <= 0)) continue;
            candidates.push({ saved, distance, areas, samePixels, sameText: !!print.text && previous.text === print.text });
        }
        if (!candidates.length) return undefined;
        candidates.sort((a, b) => Number(b.samePixels) - Number(a.samePixels) || Number(b.sameText) - Number(a.sameText) || a.distance - b.distance);
        // Even a pixel-identical sheet can occur in two different reports. The
        // first detached print needs a decision before either version is queued.
        for (const { saved, areas } of candidates) {
            const originalPage = saved.keys.map(key => /:page:(\d+)$/.exec(key)?.[1]).find(Boolean);
            const decision = await confirmPdfCopy(label, originalPage ? `Redactions from page ${originalPage}` : 'Remembered redactions',
                page.original, { areas, width: identity.width, height: identity.height });
            if (decision === 'skip') return null;
            if (decision === 'different') continue;
            // Keep the reprint's own coordinate system and remember this exact choice.
            // Its padded boxes must never become templates for subsequent reprints.
            bindPrintChoice(identity);
            return areas;
        }
        bindPrintChoice(identity);
        return [];
    }

    private rememberDraft(page: ProofEditPage): void {
        try {
            if (!page.draftPage) throw new Error('Missing proof source identity.');
            this.maskDraft.save(page.draftPage, proofMaskAreas(page));
        } catch {
            this.announce('Keep this tab open. Your browser could not save these redactions for a refresh.');
        }
    }

    private rememberPdfEdit(page: ProofEditPage, label: string): void {
        if (!page.pdfAppearance) return;
        const revision = ++this.pdfRedactionRevision;
        page.pdfRedactionRevision = revision;
        if (page.committedAreas.length) this.pdfRedactions.set(page.pdfAppearance, {
            revision, areas: page.committedAreas, original: page.original, preview: page.current, label, sourceKeys: page.draftPage?.keys || []
        });
        else this.pdfRedactions.delete(page.pdfAppearance);
    }

    private async matchPdfCopy(reference: PdfProofAppearance, saved: SavedPdfRedaction, copy: PdfProofAppearance,
        label: string, getCopyDetail: () => Promise<PdfPrintDetail>): Promise<PdfCopyDecision> {
        const known = this.pdfCopyDecisions.get(reference)?.get(copy);
        if (known !== undefined) return known ? 'keep' : 'different';
        if (this.lastPdfDetail?.original !== saved.original) {
            this.lastPdfDetail = { original: saved.original, detail: await readPdfPrintDetail(saved.original) };
        }
        const previous = this.lastPdfDetail.detail, next = await getCopyDetail();
        if (window.crypto?.subtle && previous.colorFingerprint === next.colorFingerprint) return 'keep';
        if (!samePdfPrintDetail(previous.pixels, next.pixels)) return 'different';
        if (reference.textOnly && copy.textOnly && !hasIsolatedInkChange(previous.pixels, next.pixels)) return 'keep';

        const decision = await confirmPdfCopy(label, saved.label, saved.preview);
        if (decision !== 'skip') {
            for (const [a, b] of [[reference, copy], [copy, reference]] as const) {
                const decisions = this.pdfCopyDecisions.get(a) ?? new WeakMap<PdfProofAppearance, boolean>();
                decisions.set(b, decision === 'keep');
                this.pdfCopyDecisions.set(a, decisions);
            }
        }
        return decision;
    }

    async redactPdfCopy(source: string, label: string): Promise<string | null> {
        const copy = this.editPages.get(source);
        const appearance = copy?.pdfAppearance;
        if (!copy || !appearance) return source;

        const lastApplied = copy.pdfRedactionRevision ?? 0;
        let revision = lastApplied;
        let areas = copy.committedAreas;
        let copyDetail: Promise<PdfPrintDetail> | undefined;
        const getCopyDetail = () => copyDetail ??= readPdfPrintDetail(copy.original);
        for (const [reference, redaction] of this.pdfRedactions) {
            if (redaction.revision <= lastApplied || pdfProofDifference(reference, appearance) > .15) continue;
            const decision = await this.matchPdfCopy(reference, redaction, appearance, label, getCopyDetail);
            if (decision === 'skip') return null;
            if (decision === 'different') continue;
            revision = Math.max(revision, redaction.revision);
            for (const area of redaction.areas) {
                const projected = projectPdfRedaction(area, reference, appearance);
                if (projected.width <= 0 || projected.height <= 0 || areas.some(existing => containsProofArea(existing, projected))) continue;
                areas = areas.filter(existing => !containsProofArea(projected, existing));
                areas.push(projected);
            }
        }
        let replacement = source;
        if (areas !== copy.committedAreas) {
            // Keep the new report's pixels and apply the old masks before
            // displaying or queuing it, even when the raster changed.
            replacement = await flattenProofAreas(copy.original, areas);
            await this.replaceSources(new Map([[source, replacement]]));
            copy.areas = areas;
            copy.committedAreas = areas.map(area => ({ ...area }));
            copy.undo = [];
            this.replacePageImage(copy, replacement);
            this.rememberDraft(copy);
        }
        copy.pdfRedactionRevision = revision;
        return replacement;
    }

    private replacePageImage(page: ProofEditPage, replacement: string): void {
        const source = page.current;
        for (let i = 0; i < this.images.length; i++) if (this.images[i] === source) this.images[i] = replacement;
        const label = this.labels.get(source);
        this.labels.delete(source);
        if (label && !this.labels.has(replacement)) this.labels.set(replacement, label);
        if (this.shown.delete(source)) this.shown.add(replacement);
        this.editPages.delete(source);
        page.current = replacement;
        if (!this.editPages.has(replacement)) this.editPages.set(replacement, page);
    }

    private pendingPages(): ProofEditPage[] {
        return [...new Set(this.editPages.values())].filter(page => page.revision !== page.savedRevision);
    }

    private queueSave(page: ProofEditPage): void {
        page.revision++;
        // Drawing a first box on a previously declined sheet makes it a new source.
        if (page.areas.length && !page.committedAreas.length && page.draftPage) delete page.draftPage.printDecision;
        page.committedAreas = page.areas.map(area => ({ ...area }));
        page.failed = false;
        // A reload can interrupt the encoder. Save the finished gesture while it is still synchronous.
        this.rememberDraft(page);
        // Disable progression synchronously, before the first encoder await.
        this.editingPending(true);
        if (!this.saveTask) this.render();
        void this.savePending();
    }

    private savePending(): Promise<void> {
        if (this.saveTask) return this.saveTask;
        this.pendingPages().forEach(page => page.failed = false);
        this.editor?.render();
        this.saveTask = Promise.resolve().then(async () => {
            while (this.pendingPages().length) {
                const batch = this.pendingPages().map(page => ({ page, source: page.current,
                    revision: page.revision, areas: page.committedAreas.map(area => ({ ...area })) }));
                try {
                    const replacements = new Map<string, string>();
                    for (const item of batch) replacements.set(item.source, await flattenProofAreas(item.page.original, item.areas));
                    // Keep editing responsive during encoding; obsolete work must
                    // never replace a newer selection or briefly enable submission.
                    if (batch.some(item => item.page.revision !== item.revision)) continue;
                    await this.replaceSources(replacements);
                    for (const item of batch) {
                        this.replacePageImage(item.page, replacements.get(item.source)!);
                        item.page.savedRevision = item.revision;
                        item.page.failed = false;
                        this.rememberPdfEdit(item.page, this.labels.get(item.page.current) || 'Previously redacted page');
                    }
                    // Update existing thumbnails without replacing the focused
                    // filmstrip button or disrupting a gesture on the report.
                    this.dialog?.querySelectorAll<HTMLElement>('.proof-review-thumb-sheet').forEach((sheet, index) => {
                        sheet.style.backgroundImage = `url("${this.images[index]}")`;
                    });
                } catch (_) {
                    if (batch.some(item => item.page.revision !== item.revision)) continue;
                    batch.forEach(item => item.page.failed = true);
                    break;
                }
            }
        }).finally(async () => {
            this.saveTask = null;
            if (!this.pendingPages().length) await this.changed();
            this.editingPending(this.pendingPages().length > 0);
            this.editor?.render();
            const active = document.activeElement;
            const feedbackFocused = this.container.contains(active) && active?.closest('.proof-review-feedback');
            const focusKind = this.container.contains(active) ? ['proof-page-preview', 'proof-page-remove']
                .find(name => active?.classList.contains(name)) : undefined;
            const focusIndex = focusKind ? Array.from(this.container.querySelectorAll(`.${focusKind}`)).indexOf(active!) : -1;
            this.render();
            if ((feedbackFocused || focusKind) && document.activeElement === document.body) {
                const target = focusKind ? this.container.querySelectorAll<HTMLButtonElement>(`.${focusKind}`)[focusIndex]
                    : this.container.querySelector<HTMLButtonElement>('.proof-save-retry');
                (target || this.tiles[this.viewerIndex]?.preview || this.seats.at(-1)?.button || this.uploadButton).focus({ preventScroll: this.tiles.length > 0 });
            }
        });
        return this.saveTask;
    }

}

// PDF readers and spreadsheets can supply both a picture and text. Leave the
// text to the field, and never consume a paste intended for an open dialog.
window.pastedUploadFiles = event => {
    const data = event.clipboardData;
    if (!data?.files.length || event.defaultPrevented || document.documentElement.hasAttribute('data-initial-view')
        || document.querySelector(':modal')) return null;
    const target = event.target instanceof Element ? event.target : document.activeElement;
    if (target?.closest('textarea, [contenteditable]:not([contenteditable="false"]), input:not([type="checkbox"], [type="radio"], ' +
        '[type="button"], [type="submit"], [type="reset"], [type="file"], [type="range"], [type="color"], [type="image"])')
        && Array.from(data.types).some(type => type.startsWith('text/'))) return null;
    return data.files;
};

async function optimizeProofImageOrFallback(raw: string) {
    let candidate = raw;
    try {
        const { dataUrl } = await window.optimizeImageClient(raw, proofOptimizationOptions);
        candidate = dataUrl || raw;
    } catch (_) { /* Keep a decodable original when optimization fails. */ }
    // Match the server's encoded-image limit. A corrupt image or an
    // oversized fallback must not become a broken, submittable page.
    if (candidate.length > 10 * 1024 * 1024) {
        throw new Error('Proof image exceeds the encoded-image limit.');
    }
    const image = new Image();
    image.src = candidate;
    await image.decode();
    if (!image.naturalWidth || !image.naturalHeight) throw new Error('Proof image could not be decoded.');
    return { source: candidate, width: image.naturalWidth, height: image.naturalHeight };
}

async function renderProofPage(pdfDoc: PdfDocument, pageNum: number, willReadFrequently: boolean) {
    const page = await waitForPdfWorker(pdfDoc.getPage(pageNum));
    let viewport = page.getViewport({ scale: 1.5 });
    const longestSide = Math.max(viewport.width, viewport.height);
    if (!Number.isFinite(longestSide) || Math.min(viewport.width, viewport.height) <= 0) {
        throw new Error('Proof page has invalid dimensions.');
    }
    if (longestSide > proofOptimizationOptions.maxSize) {
        viewport = page.getViewport({ scale: 1.5 * proofOptimizationOptions.maxSize / longestSide });
    }
    const canvas = document.createElement('canvas');
    canvas.width = viewport.width;
    canvas.height = viewport.height;
    const context = canvas.getContext('2d', { willReadFrequently });
    if (!context) throw new Error('Canvas context unavailable.');
    try {
        await renderPdfPage(page, context, viewport);
        const encoded = await encodeProofCanvas(canvas);
        return { page, canvas, context, encoded };
    } catch (error) {
        canvas.width = canvas.height = 0;
        throw error;
    }
}

// Assisted entry keeps each report intact. Only commit its pages to the list
// after the whole document has been opened, decoded and checked.
export async function prepareLabReport(file: File, remaining: number, progress: (page: number, total: number) => void) {
    const limit = 'Choose up to ' + maxProofImages + ' images or PDF pages in total.';
    if (!isSupportedProofFile(file)) throw new Error('Choose an image or a PDF.');
    if (remaining < 1) throw new Error(limit);
    if (!isProofPdfFile(file)) {
        const raw = await LwcUploadPhoto.read(file, proofOptimizationOptions.maxSize);
        return [(await optimizeProofImageOrFallback(raw)).source];
    }
    const pdf = await openProofPdf(await file.arrayBuffer(), file.name);
    if (!pdf) return [];
    try {
        if (pdf.numPages > remaining) throw new Error(limit);
        const images: string[] = [];
        for (let n = 1; n <= pdf.numPages; n++) {
            progress(n, pdf.numPages);
            const { canvas, encoded } = await renderProofPage(pdf, n, false);
            canvas.width = canvas.height = 0;
            images.push(encoded.source);
        }
        if (!images.length) throw new Error('This PDF is empty.');
        return images;
    } finally {
        void disposePdf(pdf);
    }
}

window.setupProofUploadHTML = function (
    nextButton: HTMLButtonElement,
    uploadProofButton: HTMLButtonElement,
    proofPicInput: HTMLInputElement,
    proofImageContainer: HTMLElement,
    proofPics: string[],
    biomarkerChecklistContainer: HTMLElement | null,
    biomarkers: readonly string[],
    options?: ProofUploadSetupOptions
): void {
    if (options?.isActive) proofStepIsActive.set(nextButton, options.isActive);
    if (proofStepIsActive.get(nextButton)?.() === false) return;
    nextButton.disabled = true;
    const cameraButton = options && options.cameraButton;
    const cameraInput = options && options.cameraInput;
    const fileProblem = document.getElementById('proofUploadError');
    const existingReview = proofReviews.get(proofImageContainer);
    if (existingReview) {
        proofImageContainer.style.display = 'block';
        existingReview.closeSeats(false);
        existingReview.render();
        checkProofImages(nextButton, proofPics, uploadProofButton, cameraButton, biomarkerChecklistContainer);
        return;
    }
    let fileProblems: { messages: string[]; retryButton: HTMLButtonElement | null | undefined } | null = null;
    let isProofUploadProcessing = false;
    let isProofEditPending = false;
    const updateProcessing = (): void => {
        const processing = isProofUploadProcessing || isProofEditPending;
        if (processing) proofProcessingButtons.set(nextButton, isProofEditPending ? 'redaction' : 'upload');
        else proofProcessingButtons.delete(nextButton);
        uploadProofButton.disabled = processing;
        proofPicInput.disabled = processing;
        if (cameraButton) cameraButton.disabled = processing;
        if (cameraInput) cameraInput.disabled = processing;
        checkProofImages(nextButton, proofPics, uploadProofButton, cameraButton, biomarkerChecklistContainer);
    };
    const queuedProofSelections: { files: File[]; retryButton: HTMLButtonElement | null | undefined }[] = [];
    const proofSourceImages = new Map<string, string>();
    const pdfPageIdentities = new Map<string, PdfDraftPageIdentity>();
    const maskDraft = new ProofMaskDraft(options?.redactionScope);
    // Keep only a fingerprint of replaced bytes. Even a differently named input
    // that optimizes to the old image resolves to the latest flattened copy.
    const redactedImages = new Map<string, string>();
    const imageFingerprint = (source: string): Promise<string> => fingerprintProofSource(new TextEncoder().encode(source).buffer);
    const trackerItems = generateBiomarkerChecklist(biomarkerChecklistContainer, biomarkers, nextButton, proofPics, uploadProofButton, cameraButton);
    const review = new ProofReview(proofImageContainer, uploadProofButton, proofPics,
        () => {
            checkProofImages(nextButton, proofPics, uploadProofButton, cameraButton, biomarkerChecklistContainer);
            return options?.resultReturn?.changed(review.labels);
        },
        options?.shouldWarnBeforeLeaving || (() => proofPics.length > 0),
        async replacements => {
            // Complete all fallible work before changing any page or cache.
            const fingerprints = await Promise.all([...replacements].map(async ([source, replacement]) => [await imageFingerprint(source), replacement] as const));
            for (const [key, source] of proofSourceImages) proofSourceImages.set(key, replacements.get(source) || source);
            for (const [key, source] of redactedImages) redactedImages.set(key, replacements.get(source) || source);
            for (const [key, replacement] of fingerprints) redactedImages.set(key, replacement);
            // The athlete should check evidence again after hiding any part of it.
            clearProofConfirmations(biomarkerChecklistContainer);
        }, pending => {
            isProofEditPending = pending;
            updateProcessing();
        }, maskDraft, trackerItems, () => proofStepIsActive.get(nextButton)?.() !== false);
    proofReviews.set(proofImageContainer, review);
    const restored = options?.resultReturn;
    if (restored) {
        proofPics.forEach((page, i) => {
            const label = restored.labels[i];
            if (label) review.labels.set(page, label);
        });
        restored.changed(review.labels);
        if (restored.checked.length && biomarkerChecklistContainer) {
            trackerItems?.querySelectorAll<HTMLInputElement>('.biomarker-checkbox').forEach(box => {
                box.checked = restored.checked.includes(box.id);
            });
            updateProofTrackerProgress(biomarkerChecklistContainer);
        }
    }

    // Attach event listener to the Upload Proof button
    if (uploadProofButton && !uploadProofButton.hasAttribute('data-listener')) {
        uploadProofButton.addEventListener('keydown', preventRepeatedProofAction);
        uploadProofButton.addEventListener('click', function () {
            if (isProofUploadProcessing || isProofEditPending) return;
            proofPicInput.click();
        });
        uploadProofButton.setAttribute('data-listener', 'true');
    }

    if (cameraButton && cameraInput && !cameraButton.hasAttribute('data-listener')) {
        cameraButton.addEventListener('keydown', preventRepeatedProofAction);
        cameraButton.addEventListener('click', function () {
            if (isProofUploadProcessing || isProofEditPending) return;
            cameraInput.click();
        });
        cameraButton.setAttribute('data-listener', 'true');
    }

    const reportFileProblem = (message: string, retryButton: HTMLButtonElement | null | undefined): void => {
        fileProblems ??= { messages: [], retryButton };
        fileProblems.retryButton = retryButton;
        if (!fileProblems.messages.includes(message)) fileProblems.messages.push(message);
    };

    const showFileProblems = async (focus: boolean): Promise<void> => {
        const problems = fileProblems;
        if (!problems) return;
        // A page can be open for inspection when a later file fails. The upload
        // button can receive focus once the native modal has returned it to the page.
        const viewer = document.querySelector<HTMLDialogElement>('dialog.lwc-viewer[open]');
        if (viewer) {
            await new Promise<void>(resolve => viewer.addEventListener('close', () => resolve(), { once: true }));
            // A newer selection reports its own files.
            if (problems !== fileProblems || isProofUploadProcessing) return;
        }
        // A late failure belongs to the proof step, even after Back. Keep
        // both reasons there without moving focus on the current step.
        if (fileProblem) window.showUploadProblem(problems.retryButton || uploadProofButton,
            fileProblem, problems.messages.join('\n'), focus && options?.isActive?.() !== false);
    };

    const showProofUploadNotice: (message: string) => void = message => {
        review.announce(message);
    };

    // Follow the queue's own pending slot, at most once per frame. A gesture
    // gives the reader control of both the scroll position and the next focus.
    let paste: AbortController | undefined;
    let pasteFrame = 0;
    const followPaste = (): void => {
        if (!paste || paste.signal.aborted || pasteFrame) return;
        pasteFrame = requestAnimationFrame(() => {
            pasteFrame = 0;
            if (paste && !paste.signal.aborted && options?.isActive?.() !== false) review.revealPastedPage();
        });
    };

    const handleProofFiles = async function (
        selectedFiles: File[],
        retryButton: HTMLButtonElement | null | undefined
    ): Promise<void> {
        const unsupportedFiles = selectedFiles.filter(file => !isSupportedProofFile(file));
        const supportedFiles = selectedFiles.filter(file => isSupportedProofFile(file));
        if (supportedFiles.length === 0) {
            trackProofFileRejected('unsupported_file_type', unsupportedFiles);
            reportFileProblem('Proof files must be images or PDFs.', retryButton);
            return;
        }

        review.setProgress({ label: 'Preparing proof files…', completed: 0, total: supportedFiles.length });
        followPaste();
        try {
            await maskDraft.ready;
            if (!maskDraft.available && options?.redactionScope) {
                review.announce('This browser cannot remember redactions after a refresh. Check each proof before submitting.');
            }
            const keepPdfRedactions = async (source: string, label: string): Promise<string | null> => {
                if (options?.isActive?.() === false) return null;
                const edited = await review.redactPdfCopy(source, label);
                if (edited && edited !== source && knownProofImages.delete(source)) knownProofImages.add(edited);
                return edited;
            };

            let failedFiles = 0;
            const failedFileSamples: File[] = [];
            let hitImageLimit = false;
            let duplicateProofs = 0;
            const knownProofImages = new Set(proofPics);
            const addProofImage = (dataUrl: string, label: string): boolean => {
                if (proofPics.includes(dataUrl)) {
                    duplicateProofs++;
                    return false;
                }
                if (proofPics.length >= maxProofImages) { hitImageLimit = true; return false; }

                knownProofImages.add(dataUrl);
                proofPics.push(dataUrl);
                review.labels.set(dataUrl, label);
                return true;
            };
            // process one by one to preserve order
            for (const [fileIndex, file] of supportedFiles.entries()) {
                review.setProgress({ label: `Preparing ${file.name}`, completed: fileIndex, total: supportedFiles.length });
                const proofCountBeforeFile = proofPics.length;
                try {
                    const fileBytes = await file.arrayBuffer();
                    const sourceFingerprint = await fingerprintProofSource(fileBytes);
                    if (isProofPdfFile(file)) {
                        const pdfDoc = await openProofPdf(fileBytes, file.name, options?.isActive);
                        if (!pdfDoc) continue;
                        const pageCount = pdfDoc.numPages;
                        const pdfIds = pdfDoc.fingerprints;
                        const prepared: (PdfDraftPageIdentity & { sourceKey: string; source: string; label: string })[] = [];
                        const newPages = new Set<string>();
                        let pageFailure: unknown;
                        try {
                            // Keep pages private until the ordered document can be recognized.
                            // An unrelated visit may contain an identical page from the same lab.
                            for (let pageNum = 1; pageNum <= pageCount; pageNum++) {
                                review.setProgress({ label: `${file.name} · Page ${pageNum} of ${pageCount}`,
                                    completed: fileIndex + (pageNum - 1) / pageCount, total: supportedFiles.length });
                                const sourceKey = `${sourceFingerprint}:page:${pageNum}`;
                                const label = `${file.name} · Page ${pageNum}`;
                                const cached = proofSourceImages.get(sourceKey), identity = pdfPageIdentities.get(sourceKey);
                                if (cached && identity) {
                                    prepared.push({ sourceKey, source: cached, label, ...identity });
                                    if (!knownProofImages.has(cached)) newPages.add(cached);
                                    continue;
                                }
                                if (proofPics.length + newPages.size >= maxProofImages) {
                                    hitImageLimit = true;
                                    break;
                                }
                                const { page, canvas, context, encoded } =
                                    await renderProofPage(pdfDoc, pageNum, maskDraft.available);
                                try {
                                    const rendition = await imageFingerprint(encoded.source);
                                    const optimizedPage = redactedImages.get(rendition) || encoded.source;
                                    if (optimizedPage === encoded.source) {
                                        review.rememberPdfAppearance(optimizedPage,
                                            await describePdfProof(canvas, encoded.width, encoded.height, page));
                                    }
                                    // Include even marks that lossy WebP compression could erase.
                                    const pixels = maskDraft.available ? `${canvas.width}x${canvas.height}:` +
                                        await fingerprintProofSource(context.getImageData(0, 0, canvas.width, canvas.height).data.buffer) : '';
                                    const identity = { pixels, rendition, width: encoded.width, height: encoded.height };
                                    pdfPageIdentities.set(sourceKey, identity);
                                    prepared.push({ sourceKey, source: optimizedPage, label, ...identity });
                                    if (!knownProofImages.has(optimizedPage)) newPages.add(optimizedPage);
                                } finally {
                                    canvas.width = canvas.height = 0;
                                }
                            }
                        } catch (error) {
                            pageFailure = error;
                        } finally {
                            void disposePdf(pdfDoc);
                        }
                        const documentKeys: string[] = [];
                        if (maskDraft.available && prepared.length === pageCount) {
                            documentKeys.push(await imageFingerprint(prepared.map(p => p.pixels).join(',')));
                            // Pixel readback can vary slightly. Also accept the same PDF revision
                            // if every page produces the exact same unredacted upload image.
                            if (pdfIds?.[0]) documentKeys.push(await imageFingerprint(JSON.stringify([pdfIds, prepared.map(p => p.rendition)])));
                        }
                        for (const [index, proof] of prepared.entries()) {
                            if (options?.isActive?.() === false) break;
                            const keys = [proof.sourceKey, ...documentKeys.map(k => `pdf:${k}:${index + 1}`)];
                            const identity: ProofMaskPage = { keys, width: proof.width, height: proof.height };
                            const image = await review.restoreDraft(proof.source, identity,
                                proof.rendition, pageCount === 1 ? proof.label : undefined);
                            if (!image || options?.isActive?.() === false) continue;
                            const edited = identity.printDecision ? image : await keepPdfRedactions(image, proof.label);
                            if (edited) {
                                addProofImage(edited, proof.label);
                                proofSourceImages.set(proof.sourceKey, edited);
                            }
                        }
                        if (pageFailure) throw pageFailure;
                        review.render();
                        checkProofImages(nextButton, proofPics, uploadProofButton, cameraButton, biomarkerChecklistContainer);
                        continue;
                    }

                    const sourceKey = `${sourceFingerprint}:image`;
                    const cached = proofSourceImages.get(sourceKey);
                    if (cached) { addProofImage(cached, file.name); continue; }
                    if (proofPics.length >= maxProofImages) {
                        hitImageLimit = true;
                        break;
                    }
                    const raw = await LwcUploadPhoto.read(file, proofOptimizationOptions.maxSize);
                    const optimized = await optimizeProofImageOrFallback(raw);
                    const image = redactedImages.get(await imageFingerprint(optimized.source)) || optimized.source;
                    const dataUrl = await review.restoreDraft(image, {
                        keys: [sourceKey], width: optimized.width, height: optimized.height
                    });
                    if (dataUrl) {
                        proofSourceImages.set(sourceKey, dataUrl);
                        if (addProofImage(dataUrl, file.name)) {
                            review.render();
                            checkProofImages(nextButton, proofPics, uploadProofButton, cameraButton, biomarkerChecklistContainer);
                        }
                    } else {
                        failedFiles++;
                        failedFileSamples.push(file);
                    }
                } catch (_) {
                    failedFiles++;
                    failedFileSamples.push(file);
                    if (proofPics.length > proofCountBeforeFile) {
                        review.render();
                        checkProofImages(nextButton, proofPics, uploadProofButton, cameraButton, biomarkerChecklistContainer);
                    }
                }
            }
            if (unsupportedFiles.length > 0) {
                trackProofFileRejected('unsupported_file_type', unsupportedFiles);
                reportFileProblem('Some proof files were skipped because proof files must be images or PDFs.', retryButton);
            }
            const uploadNotices: string[] = [];
            if (failedFiles > 0) {
                trackProofFileRejected('client_processing_failed', failedFileSamples);
                const message = failedFileSamples.some(LwcUploadPhoto.isHeic) ? LwcUploadPhoto.recovery
                    : 'Some proof files could not be processed. Please try them again as images or PDFs.';
                reportFileProblem(message, retryButton);
            }
            if (duplicateProofs > 0) {
                uploadNotices.push('Duplicate proof images were skipped.');
            }
            if (hitImageLimit) {
                review.render();
                uploadNotices.push('Only the first ' + maxProofImages + ' proof images were kept. Remove one to add another.');
            }
            if (uploadNotices.length > 0) {
                showProofUploadNotice(uploadNotices.join(' '));
            }
        } catch (error) {
            trackProofFileRejected('proof_upload_failed', selectedFiles);
            reportFileProblem('Proof upload failed. Please try again with an image or PDF file.', retryButton);
        }
    };

    const handleProofSelection = async (
        files: FileList | null,
        input: HTMLInputElement | null,
        retryButton: HTMLButtonElement | null | undefined
    ): Promise<void> => {
        // Snapshot each selection before another change can replace the FileList.
        const selected = Array.from(files || []);
        if (input) input.value = '';
        if (!selected.length) return;
        queuedProofSelections.push({ files: selected, retryButton });
        if (isProofUploadProcessing) return;
        // Processing a drop temporarily disables Remove and the camera too.
        const before = document.activeElement;
        isProofUploadProcessing = true;
        updateProcessing();
        // A later page in this batch must not erase an earlier duplicate notice.
        review.announce('');
        fileProblems = null;
        if (fileProblem) window.clearUploadProblem(fileProblem);
        try {
            do {
                while (queuedProofSelections.length) {
                    const selection = queuedProofSelections.shift()!;
                    await handleProofFiles(selection.files, selection.retryButton);
                }
                // A second picker can return while the first batch is being saved.
                await options?.resultReturn?.changed(review.labels);
            } while (queuedProofSelections.length);
        } finally {
            isProofUploadProcessing = false;
            review.setProgress(null);
            updateProcessing();
            const pasted = !!paste;
            const restore = !paste?.signal.aborted && options?.isActive?.() !== false;
            paste?.abort();
            paste = undefined;
            if (pasteFrame) cancelAnimationFrame(pasteFrame);
            pasteFrame = 0;
            // A picker or password dialog can return focus while the upload button is disabled.
            if (restore && document.activeElement === document.body) {
                const target = before instanceof HTMLButtonElement && before.isConnected && !before.disabled &&
                    (before === cameraButton || proofImageContainer.contains(before)) ? before : uploadProofButton;
                target.focus({ preventScroll: true });
                if (!pasted && before !== document.body && target.matches(':focus-visible') && !proofImageContainer.contains(target)) {
                    window.LwcFlowActionDock?.ensureClear?.(target, { context: target, behavior: 'instant' });
                }
            }
            if (pasted && restore && !fileProblems) review.revealPastedPage();
            void showFileProblems(restore);
        }
    };

    // Handle proof uploads (without cropping)
    if (proofPicInput && !proofPicInput.hasAttribute('data-listener')) {
        proofPicInput.addEventListener('change', async function () {
            await handleProofSelection(proofPicInput.files, proofPicInput, uploadProofButton);
        });
        proofPicInput.setAttribute('data-listener', 'true');
        window.addEventListener('paste', event => {
            if (options?.isActive?.() === false || isProofEditPending) return;
            if (!isProofUploadProcessing && (proofPicInput.disabled || uploadProofButton.disabled)) return;
            const files = window.pastedUploadFiles(event);
            if (!files) return;
            event.preventDefault();
            if (!paste || paste.signal.aborted) {
                paste = new AbortController();
                const stop = () => paste?.abort();
                for (const type of ['wheel', 'touchstart', 'touchmove', 'pointerdown', 'keydown', 'pagehide']) {
                    window.addEventListener(type, stop, { passive: true, capture: true, signal: paste.signal });
                }
            }
            void handleProofSelection(files, null, uploadProofButton);
            followPaste();
            const section = document.getElementById('proofUploadSection');
            if (section) window.LwcApplyFeel?.pulseUpload(section);
        });
    }

    if (cameraInput && !cameraInput.hasAttribute('data-listener')) {
        cameraInput.addEventListener('change', async function () {
            await handleProofSelection(cameraInput.files, cameraInput, cameraButton || uploadProofButton);
        });
        cameraInput.setAttribute('data-listener', 'true');
    }

    proofImageContainer.style.display = 'block';

    // Display any existing proof images
    review.render();

    // Check if proof images already exist
    checkProofImages(nextButton, proofPics, uploadProofButton, cameraButton, biomarkerChecklistContainer);
}

// The protected PDF, redaction and final preview dialogs use the same
// keyboard loop. Keep the preview itself reachable when it supports zoom.
export function wrapProofDialogTab(this: HTMLDialogElement, event: KeyboardEvent): void {
    if (event.key !== 'Tab' || event.defaultPrevented) return;
    const controls = Array.from(this.querySelectorAll<HTMLElement>('button, input, a[href], [tabindex]'))
        .filter(control => control.tabIndex >= 0 && !control.matches(':disabled') && control.getClientRects().length);
    const first = controls[0], last = controls.at(-1);
    if (document.activeElement !== (event.shiftKey ? first : last)) return;
    event.preventDefault();
    (event.shiftKey ? last : first)?.focus();
}

function confirmPdfCopy(label: string, previousLabel: string, preview: string,
    placement?: { areas: ProofArea[]; width: number; height: number }): Promise<PdfCopyDecision> {
    const dialog = document.createElement('dialog');
    dialog.className = 'proof-file-dialog proof-copy-dialog';
    dialog.addEventListener('keydown', wrapProofDialogTab);
    dialog.setAttribute('aria-label', 'Keep earlier redactions?');
    dialog.innerHTML = `<form method="dialog">
        <div class="proof-password-heading"><i class="fas fa-file-lines" aria-hidden="true"></i><div>
            <h2>Keep earlier redactions?</h2><p class="proof-copy-file" dir="auto"></p>
        </div></div>
        <p>${placement ? 'Is this the same report? The outlined areas will be hidden.' : 'This scan looks like a page you redacted earlier.'}</p>
        <figure><img alt="Earlier page with its redactions"><figcaption dir="auto"></figcaption></figure>
        <div class="proof-password-actions">
            <button value="keep" class="dialog-button" autofocus>Keep redactions</button>
            <button value="different" class="flow-action--secondary">Different report</button>
        </div>
        <button value="skip" class="proof-copy-skip">Skip this page</button>
    </form>`;
    dialog.querySelector('.proof-copy-file')!.textContent = label;
    dialog.querySelector('figcaption')!.textContent = previousLabel;
    const image = dialog.querySelector('img')!;
    if (placement) {
        const viewport = document.createElement('div');
        viewport.className = 'proof-print-viewport';
        viewport.tabIndex = 0;
        viewport.setAttribute('role', 'region');
        viewport.setAttribute('aria-label', 'Inspect the reprinted page and proposed redactions');
        const sheet = document.createElement('div');
        sheet.className = 'proof-print-sheet';
        image.replaceWith(viewport);
        sheet.append(image);
        viewport.append(sheet);
        image.alt = 'The newly selected page, with proposed redactions outlined';
        for (const area of placement.areas) {
            const outline = document.createElement('span');
            outline.ariaHidden = 'true';
            outline.style.left = `${100 * area.x / placement.width}%`;
            outline.style.top = `${100 * area.y / placement.height}%`;
            outline.style.width = `${100 * area.width / placement.width}%`;
            outline.style.height = `${100 * area.height / placement.height}%`;
            sheet.append(outline);
        }
        image.onload = () => {
            const first = sheet.querySelector('span')!;
            viewport.scrollTop = first.offsetTop + first.offsetHeight / 2 - viewport.clientHeight / 2;
            viewport.scrollLeft = first.offsetLeft + first.offsetWidth / 2 - viewport.clientWidth / 2;
        };
    }
    image.src = preview;
    document.body.append(dialog);
    return new Promise(resolve => {
        const skip = () => dialog.close('skip');
        dialog.onclose = () => {
            window.removeEventListener('pagehide', skip);
            window.removeEventListener('popstate', skip);
            dialog.remove();
            resolve(dialog.returnValue === 'keep' || dialog.returnValue === 'different' ? dialog.returnValue : 'skip');
        };
        window.addEventListener('pagehide', skip);
        window.addEventListener('popstate', skip);
        dialog.showModal();
    });
}

function createProofPasswordDialog(fileName: string, unlock: (password: string) => void, skip: () => void) {
    const dialog = document.createElement('dialog');
    dialog.className = 'proof-file-dialog proof-password-dialog';
    dialog.addEventListener('keydown', wrapProofDialogTab);
    dialog.setAttribute('aria-labelledby', 'proof-password-title');
    dialog.setAttribute('aria-describedby', 'proof-password-file');
    dialog.innerHTML = `<form method="dialog" autocomplete="off">
        <div class="proof-password-heading"><i class="fas fa-file-lines" aria-hidden="true"></i><div>
            <h2 id="proof-password-title">Open protected PDF</h2><p id="proof-password-file" dir="auto"></p>
        </div></div>
        <label for="proof-password-input">PDF password</label>
        <input id="proof-password-input" type="password" required autocomplete="off" autocapitalize="none"
            spellcheck="false" autofocus aria-describedby="proof-password-help">
        <p id="proof-password-help" role="status"></p>
        <div class="proof-password-actions">
            <button type="button" class="flow-action--secondary">Skip this file</button>
            <button type="submit" class="dialog-button">Open PDF</button>
        </div>
    </form>`;
    dialog.querySelector('#proof-password-file')!.textContent = fileName;
    const input = dialog.querySelector('input')!;
    const help = dialog.querySelector<HTMLElement>('#proof-password-help')!;
    const open = dialog.querySelector<HTMLButtonElement>('button[type=submit]')!;
    dialog.querySelector('form')!.onsubmit = event => {
        event.preventDefault();
        if (open.disabled) return;
        open.disabled = true;
        input.readOnly = true;
        const password = input.value;
        input.value = '';
        unlock(password);
    };
    dialog.querySelector<HTMLButtonElement>('button[type=button]')!.onclick = skip;
    dialog.oncancel = event => { event.preventDefault(); skip(); };
    document.body.appendChild(dialog);
    return {
        ask(incorrect: boolean) {
            open.disabled = false;
            input.readOnly = false;
            help.textContent = incorrect ? 'Incorrect password. Try again.' : 'Your password stays on this device.';
            input.setAttribute('aria-invalid', String(incorrect));
            if (!dialog.open) dialog.showModal();
            input.focus();
        },
        close() {
            input.value = '';
            dialog.close();
            dialog.remove();
        }
    };
}

// Workers can stop responding after the PDF.js script has loaded. Limit each
// request separately so an entire report need not finish within one minute.
function watchPdfWorker<T>(work: Promise<T>, timeoutMs = 60_000) {
    let deadline: number | undefined;
    let cancel!: (reason: Error) => void;
    const stopped = new Promise<never>((_, reject) => { cancel = reject; });
    const pause = () => window.clearTimeout(deadline);
    const resume = () => {
        pause();
        deadline = window.setTimeout(() => cancel(new Error('PDF worker timed out.')), timeoutMs);
    };
    resume();
    return { promise: Promise.race([work, stopped]).finally(pause), pause, resume, cancel };
}

export function waitForPdfWorker<T>(work: Promise<T>): Promise<T> {
    return watchPdfWorker(work).promise;
}

export async function renderPdfPage(page: PdfPage, canvasContext: CanvasRenderingContext2D, viewport: PdfViewport): Promise<void> {
    const render = page.render({ canvasContext, viewport });
    try {
        await waitForPdfWorker(render.promise);
    } catch (error) {
        render.cancel?.();
        throw error;
    }
}

// Cleanup must never hold up the next file or discard pages already prepared.
export async function disposePdf(resource: { destroy?: () => Promise<void> }): Promise<void> {
    try { await resource.destroy?.(); } catch { /* Worker already gone. */ }
}

async function openProofPdf(data: ArrayBuffer, fileName: string, isActive?: () => boolean): Promise<PdfDocument | null> {
    const library = await ensurePdfJsReady();
    const options = { data, useWorkerFetch: false, useWasm: false, isEvalSupported: false, enableXfa: false };
    const task = library.getDocument(options);
    const opening = watchPdfWorker(task.promise);
    let prompt: ReturnType<typeof createProofPasswordDialog> | undefined;
    let reply: ((password: string | Error) => void) | undefined;
    let skipped = false;
    const skip = () => {
        skipped = true;
        // Release the queue even if the worker never acknowledges the skip.
        const error = new Error('PDF skipped');
        opening.cancel(error);
        reply?.(error);
        prompt?.close();
    };
    task.onPassword = (updatePassword, reason) => {
        if (!task.onPassword || skipped) { updatePassword(new Error('PDF skipped')); return; }
        reply = updatePassword;
        if (isActive?.() === false) { skip(); return; }
        opening.pause(); // Never time out a person entering their password.
        if (!prompt) {
            prompt = createProofPasswordDialog(fileName, password => {
                const answer = reply;
                reply = undefined;
                opening.resume();
                answer?.(password);
            }, skip);
            window.addEventListener('pagehide', skip);
        }
        prompt.ask(reason === library.PasswordResponses.INCORRECT_PASSWORD);
    };
    try {
        const pdf = await opening.promise;
        if (!skipped) return pdf;
        void disposePdf(pdf);
        return null;
    } catch (error) {
        void disposePdf(task);
        if (skipped) return null;
        throw error;
    } finally {
        task.onPassword = null;
        window.removeEventListener('pagehide', skip);
        prompt?.close();
    }
}

let pdfRendererFailures = 0;
let pdfRenderer: Promise<PdfJsLibrary> | undefined;

// Both proof tools use the same pinned renderer and worker. Wait until a PDF is
// selected so preparing images never downloads either module.
export function ensurePdfJsReady(): Promise<PdfJsLibrary> {
    if (pdfRenderer) return pdfRenderer;
    if (!pdfRendererFailures && window.pdfjsLib?.getDocument) return Promise.resolve(window.pdfjsLib);
    pdfRenderer = loadPdfRenderer().catch(error => {
        pdfRendererFailures++;
        pdfRenderer = undefined;
        throw error;
    });
    return pdfRenderer;
}

async function loadPdfRenderer(): Promise<PdfJsLibrary> {
    const path = new URL('./pdf.min.js', import.meta.url);
    // Retrying the same URL could reuse a failed or still-pending module.
    if (pdfRendererFailures) path.searchParams.set('retry', String(pdfRendererFailures));
    const library: PdfJsLibrary = await watchPdfWorker(import(path.href), 15_000).promise;
    if (typeof library.getDocument !== 'function' || !library.GlobalWorkerOptions) throw new Error('PDF renderer failed to load.');
    library.GlobalWorkerOptions.workerSrc = new URL('./pdf.worker.min.js', import.meta.url).href;
    window.pdfjsLib = library;
    return library;
}

function checkProofImages(
    nextButton: HTMLButtonElement,
    proofPics: readonly string[],
    uploadProofButton: HTMLButtonElement,
    cameraButton: HTMLButtonElement | null | undefined,
    biomarkerChecklistContainer: HTMLElement | null
): void {
    // A page can finish after Back. The meter follows the retained pages on
    // every step, but background work only owns Next on the proof step.
    const hasProofs = proofPics.length > 0;
    document.body?.classList.toggle('proof-upload-has-proofs', hasProofs);
    // With the last page removed, its seat keeps the desk laid out around it.
    document.body?.classList.toggle('proof-upload-seated', proofReviewsByPages.get(proofPics)?.hasSeats === true);
    if (proofStepIsActive.get(nextButton)?.() === false) return;
    if (!hasProofs) clearProofConfirmations(biomarkerChecklistContainer);
    nextButton.disabled = !hasProofs || proofProcessingButtons.has(nextButton);
    window.updateProofUploadButtons(nextButton, uploadProofButton, cameraButton);
}

window.updateProofUploadButtons = function (
    nextButton: HTMLButtonElement,
    uploadProofButton: HTMLButtonElement,
    cameraButton?: HTMLButtonElement | null
): void {
    if (!nextButton || !uploadProofButton) return;

    const uploadIsRequired = nextButton.disabled && !proofProcessingButtons.has(nextButton);
    uploadProofButton.classList.toggle('green', uploadIsRequired);
    uploadProofButton.classList.toggle('grey', !uploadIsRequired);
    uploadProofButton.classList.toggle('flow-action--secondary', !uploadIsRequired);

    // Camera capture is an alternative input method, not a competing primary action.
    if (cameraButton) {
        cameraButton.classList.remove('green');
        cameraButton.classList.add('grey', 'flow-action--secondary');
    }
}

// Keep the page number and filename beside keyboard focus when they fit.
function revealProofPage(control: Element | null): void {
    if (!control?.matches(':focus-visible')) return;
    const card = control.closest<HTMLElement>('.proof-page-card');
    if (!card) return;
    const footer = card.closest('.proof-review-panel')?.querySelector<HTMLElement>('.proof-review-feedback');
    const margin = 8;
    if (footer && !footer.style.position) {
        const top = window.lwcPageHeaderInset?.(control) ?? 0;
        const bottom = window.lwcPopupBottom?.(control) ?? window.innerHeight;
        const preview = card.querySelector<HTMLElement>('.proof-page-preview')!;
        // Give the preview priority when a pinned notice would cover it.
        if (preview.offsetHeight + footer.offsetHeight + 2 * margin > bottom - top) {
            footer.style.position = 'static';
            control.addEventListener('blur', () => footer.style.removeProperty('position'), { once: true });
        }
    }
    window.LwcFlowActionDock?.ensureClear?.(control, {
        context: card, stickyFooter: footer ?? null, margin, behavior: 'instant'
    });
}

function revealProofCheckbox(box: Element | null): void {
    if (!(box instanceof HTMLInputElement) || !box.matches('.biomarker-checkbox:focus-visible')) return;
    const row = box.closest('label');
    const panel = box.closest<HTMLElement>('.proof-tracker');
    const head = panel?.querySelector<HTMLElement>('.proof-tracker-head');
    if (!row || !panel || !head) return;

    const header = getComputedStyle(head).position === 'sticky' ? head.offsetHeight : 0;
    const top = Math.max(window.visualViewport?.offsetTop ?? 0, window.lwcPageHeaderInset?.(box) ?? 0) + header;
    const bottom = window.lwcPopupBottom?.(box) ?? window.innerHeight;
    const label = row.getBoundingClientRect();
    // On a short screen keep the box visible even if the whole row cannot fit.
    const offset = (start: number, end: number, shift = 0): number => {
        const target = label.height <= end - start ? label : box.getBoundingClientRect();
        const margin = Math.max(0, Math.min(6, (end - start - target.height) / 2));
        return Math.round(target.bottom - shift > end - margin
            ? target.bottom - shift - end + margin
            : Math.min(0, target.top - shift - start - margin));
    };
    // On desktop the tracker scrolls independently. Account for the movement
    // available inside it before scrolling the page, using the same layout.
    let inside = 0;
    if (getComputedStyle(panel).overflowY === 'auto') {
        const start = panel.getBoundingClientRect().top + panel.clientTop;
        const delta = offset(start + header, start + panel.clientHeight);
        inside = Math.max(-panel.scrollTop, Math.min(delta, panel.scrollHeight - panel.clientHeight - panel.scrollTop));
    }
    const outside = offset(top, bottom, inside);
    if (inside) panel.scrollBy({ top: inside, behavior: 'instant' });
    if (outside) window.scrollBy({ top: outside, behavior: 'instant' });
}

// A breakpoint can transfer scrolling from the tracker to the page without
// another focus event. Allow the action dock to settle before measuring.
window.addEventListener('resize', () => {
    const control = document.activeElement;
    if (!control?.matches(':focus-visible:is(.biomarker-checkbox, .proof-page-preview, .proof-page-remove, .proof-page-move)')) return;
    requestAnimationFrame(() => requestAnimationFrame(() => {
        if (document.activeElement !== control) return;
        if (control instanceof HTMLInputElement) revealProofCheckbox(control);
        else revealProofPage(control);
    }));
});

function generateBiomarkerChecklist(
    biomarkerChecklistContainer: HTMLElement | null,
    biomarkers: readonly string[],
    nextButton: HTMLButtonElement,
    proofPics: readonly string[],
    uploadProofButton: HTMLButtonElement,
    cameraButton: HTMLButtonElement | null | undefined
): HTMLFieldSetElement | null {
    if (!biomarkerChecklistContainer) return null;

    // Clear any existing content
    biomarkerChecklistContainer.innerHTML = '';
    biomarkerChecklistContainer.classList.add('proof-tracker');

    // Header band with a wordless meter that fills as items are confirmed.
    const head = document.createElement('div');
    head.className = 'proof-tracker-head';
    const title = document.createElement('h4');
    title.id = biomarkerChecklistContainer.id + '-title';
    title.textContent = 'Proof tracker';
    const meter = document.createElement('span');
    meter.className = 'proof-tracker-meter';
    meter.setAttribute('aria-hidden', 'true');
    meter.appendChild(document.createElement('span'));
    head.append(title, meter);
    biomarkerChecklistContainer.appendChild(head);

    const instructions = document.createElement('p');
    instructions.textContent = "Check each item only when an uploaded proof shows its marker name and submitted value:";
    instructions.classList.add('smaller-text');
    biomarkerChecklistContainer.appendChild(instructions);

    // The report's date and source come first, apart from the markers themselves.
    const items = document.createElement('fieldset');
    items.className = 'proof-tracker-items';
    items.setAttribute('aria-labelledby', title.id);
    items.disabled = true;
    biomarkerChecklistContainer.appendChild(items);
    items.addEventListener('focusin', () => revealProofCheckbox(document.activeElement));
    const entered = readProofChecklistValues();
    const list = document.createElement('div');
    list.className = 'proof-tracker-list';
    items.appendChild(list);
    const groups = new Map<boolean, HTMLElement>();
    const groupFor = (isContext: boolean): HTMLElement => {
        let group = groups.get(isContext);
        if (!group) {
            group = document.createElement('div');
            group.className = isContext ? 'proof-tracker-group proof-tracker-group--context' : 'proof-tracker-group';
            groups.set(isContext, group);
            list.appendChild(group);
        }
        return group;
    };

    biomarkers.forEach((name: string) => {
        // wrapper div
        const itemDiv = document.createElement('div');

        // label.biomerker-item
        const label = document.createElement('label');
        label.className = 'biomarker-item';

        // input[type=checkbox]
        const input = document.createElement('input');
        input.type = 'checkbox';
        input.className = 'biomarker-checkbox';
        // The checkmark, row and meter already confirm selection without measuring the box.
        input.setAttribute('data-lwc-pop-skip', '');
        // generate an ID like "biomarker-Albumin" or "biomarker-CReactiveProtein"
        input.id = 'biomarker-' + name.replace(/[^a-z0-9]/gi, '');
        input.addEventListener('change', function () {
            updateProofTrackerProgress(biomarkerChecklistContainer);
            checkProofImages(nextButton, proofPics, uploadProofButton, cameraButton, biomarkerChecklistContainer);
        });

        // span with the visible name
        const span = document.createElement('span');
        span.textContent = name;

        // Focus before the label activates its checkbox so the browser doesn't recenter the page.
        label.addEventListener('click', event => {
            if (event.detail && event.target !== input && !event.defaultPrevented) {
                input.focus({ preventScroll: true, focusVisible: false });
            }
        });
        label.appendChild(input);
        label.appendChild(span);
        const value = entered.get(name);
        if (value) {
            const typed = document.createElement('span');
            typed.className = 'proof-tracker-value';
            typed.textContent = value;
            label.appendChild(typed);
        }
        itemDiv.appendChild(label);
        groupFor(PROOF_CONTEXT_CHECKLIST_LABELS.includes(name)).appendChild(itemDiv);
    });
    updateProofTrackerProgress(biomarkerChecklistContainer);
    return items;
};

function clearProofConfirmations(container: HTMLElement | null): void {
    const checked = container?.querySelectorAll<HTMLInputElement>('.biomarker-checkbox:checked');
    if (!container || !checked?.length) return;
    checked.forEach(box => box.checked = false);
    // Notify the tracker once, after all confirmations have been cleared.
    checked[0]?.dispatchEvent(new Event('change', { bubbles: true }));
}

function updateProofTrackerProgress(container: HTMLElement): void {
    const boxes = Array.from(container.querySelectorAll<HTMLInputElement>('.biomarker-checkbox'));
    const checked = boxes.filter(box => box.checked).length;
    const fill = container.querySelector<HTMLElement>('.proof-tracker-meter > span');
    if (fill) fill.style.width = boxes.length ? `${(checked / boxes.length) * 100}%` : '0%';
    container.classList.toggle('is-complete', boxes.length > 0 && checked === boxes.length);
}

export {};
