// The frontend build versions this import after hashing its PDF.js dependencies.
import { disposePdf, ensurePdfJsReady, newProofEditPage, paintProofAreas, ProofRedaction, renderPdfPage, waitForPdfWorker, wrapProofDialogTab } from './proof-helpers.js';
import type { PdfDocument, ProofEditPage } from './proof-helpers.js';

// This page has no draft, analytics, upload or application lifecycle. Only the
// current page is decoded. The page map holds rectangles, never report text.
type Area = ProofEditPage['areas'][number];
type Marks = { crop?: Area; masks: Area[] };
const marks = new Map<number, Marks>();
const button = (id: string) => document.getElementById(id) as HTMLButtonElement;
const choose = button('choose'), clear = button('clear'), crop = button('crop'), review = button('review');
const back = button('back'), next = button('next'), suggest = button('suggest');
const input = document.querySelector<HTMLInputElement>('#file')!;
const picker = document.getElementById('picker')!, work = document.getElementById('work')!;
const surface = document.getElementById('surface')!, status = document.getElementById('status')!;
// The editor's tools join the page toolbar and its hint shares one caption row
// with the page status, so nothing below the page moves while you work.
const tools = document.getElementById('tools')!, caption = document.getElementById('caption')!;
const pickerFoot = document.getElementById('picker-foot')!;
const dialog = document.querySelector('dialog')!, preview = dialog.querySelector('img')!;
dialog.addEventListener('keydown', wrapProofDialogTab);
window.addEventListener('resize', () => {
    const active = document.activeElement;
    if (active?.matches(':is(#choose, aside summary, .proof-edit-stage):focus-visible')) {
        active.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
    }
});
const viewport = preview.parentElement!;
const download = document.querySelector<HTMLAnchorElement>('#download')!;
let image: ImageBitmap | undefined, pdf: PdfDocument | undefined;
let editor: ProofRedaction | undefined, page: ProofEditPage | undefined;
let index = 1, cropping = false;
let pending: AbortController | undefined;
let suggestions: Area[] = [];

function releasePreview(): void {
    if (download.hasAttribute('href')) URL.revokeObjectURL(download.href);
    download.removeAttribute('href');
    preview.removeAttribute('src');
}

function mount(target: ProofRedaction): void {
    surface.replaceChildren(target.element);
    tools.replaceChildren(target.controls);
    caption.replaceChildren(status, target.status);
}

function reset(): void {
    // A page restored from the back/forward cache must stay empty even if a
    // decode or export that started before pagehide finishes afterwards.
    pending?.abort();
    pending = undefined;
    work.inert = clear.disabled = choose.disabled = false;
    dialog.close();
    releasePreview();
    editor?.dispose();
    surface.replaceChildren();
    tools.replaceChildren();
    caption.replaceChildren();
    pickerFoot.append(status);
    editor = page = undefined;
    image?.close();
    image = undefined;
    if (pdf) void disposePdf(pdf);
    pdf = undefined;
    marks.clear();
    suggestions = [];
    work.hidden = clear.hidden = true;
    picker.hidden = false;
    status.textContent = '';
}

function updateActions(): void {
    const count = page?.areas.length ?? 0;
    crop.toggleAttribute('disabled', !cropping && count > 0);
    review.toggleAttribute('disabled', cropping && count !== 1);
    suggest.toggleAttribute('hidden', cropping || count > 0 || !suggestions.length);
}

function updatePage(): void {
    const count = pdf?.numPages ?? 1;
    document.getElementById('counter')!.textContent = index + ' / ' + count;
    back.disabled = index === 1 || cropping;
    next.disabled = index === count || cropping;
    crop.textContent = cropping ? 'Cancel' : marks.get(index)?.crop ? 'Uncrop' : 'Crop';
    review.textContent = cropping ? 'Apply crop' : 'Review';
    suggest.textContent = suggestions.length === 1 ? 'Mask 1 possible ID' : 'Mask ' + suggestions.length + ' possible IDs';
    status.textContent = cropping ? 'Draw one box around the complete report page.' : '';
    updateActions();
}

async function run(action: (signal: AbortSignal) => Promise<void>): Promise<void> {
    if (pending) return;
    pending = new AbortController();
    const { signal } = pending;
    const revealPage = !picker.hidden || !!work.querySelector('.censor-pager :focus-visible');
    const pickerFocused = document.activeElement === choose;
    work.inert = clear.disabled = choose.disabled = true;
    status.textContent = 'Preparing page…';
    try {
        await action(signal);
    } catch {
        if (signal.aborted) return;
        releasePreview();
        if (!editor?.ready) reset();
        status.textContent = 'Unable to prepare this page. Try a smaller image or an unlocked PDF.';
        if (pickerFocused && !picker.hidden && document.activeElement === document.body) choose.focus();
    } finally {
        if (!signal.aborted) {
            pending = undefined;
            work.inert = clear.disabled = choose.disabled = false;
            // Show the new page for keyboard navigation, but keep the view steady during edits.
            if (!dialog.open && editor) editor.element.focus({ preventScroll: !revealPage });
        }
    }
}

function canvasFor(width: number, height: number): CanvasRenderingContext2D {
    if (!(width > 0 && height > 0 && width <= 12000 && height <= 12000 && width * height <= 16000000))
        throw new Error('Unsupported size');
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext('2d', { alpha: false })!;
    context.fillStyle = '#fff';
    context.fillRect(0, 0, width, height);
    return context;
}

// Offer only isolated administrative fields. Mixed clinical lines, scanned
// images, rotated text and identity exceptions always need manual inspection.
async function findIds(sheet: Awaited<ReturnType<PdfDocument['getPage']>>, bounds: Area): Promise<Area[]> {
    const viewport = sheet.getViewport({ scale: 3 });
    if (!viewport.convertToViewportPoint || !sheet.getTextContent) return [];
    const result: Area[] = [];
    const field = /^(?:(?:patient|client|member|insurance|specimen|order|report|accession|account|provider|facility|staff)\s*(?:id|number|no\.?|#)|mrn|npi|accession)\s*[:#-]?\s*(?=[\w./-]*\d)[\w./-]{3,48}$/i;
    for (const item of (await sheet.getTextContent()).items) {
        if (!item.str || item.str.length > 96 || !field.test(item.str.trim())) continue;
        const [a,b,c,d,x,y] = item.transform ?? [];
        if (!a || a < 0 || b !== 0 || c !== 0 || !d || d < 0 || x == null || y == null || !item.width || !item.height) continue;
        const h = item.height;
        const [x1,y1] = viewport.convertToViewportPoint(x, y - h * .3);
        const [x2,y2] = viewport.convertToViewportPoint(x + item.width, y + h);
        const left = Math.max(0, Math.min(x1,x2) - bounds.x - 3), top = Math.max(0, Math.min(y1,y2) - bounds.y);
        const right = Math.min(bounds.width, Math.max(x1,x2) - bounds.x + 3), bottom = Math.min(bounds.height, Math.max(y1,y2) - bounds.y);
        if (right > left && bottom > top) result.push({ x: left, y: top, width: right-left, height: bottom-top });
        if (result.length === 50) break;
    }
    return result;
}

async function raster(number: number, cropMode: boolean, bounds?: Area): Promise<{ canvas: HTMLCanvasElement; suggestions: Area[] }> {
    let suggestions: Area[] = [];
    if (pdf) {
        const sheet = await waitForPdfWorker(pdf.getPage(number));
        const viewport = sheet.getViewport({ scale: 3 });
        const context = canvasFor(Math.ceil(viewport.width), Math.ceil(viewport.height));
        await renderPdfPage(sheet, context, viewport);
        if (!cropMode) suggestions = await waitForPdfWorker(findIds(sheet, bounds ?? {
            x: 0, y: 0, width: context.canvas.width, height: context.canvas.height
        })).catch(() => []);
        if (!bounds) return { canvas: context.canvas, suggestions };
        const cropped = canvasFor(bounds.width, bounds.height);
        cropped.drawImage(context.canvas, -bounds.x, -bounds.y);
        context.canvas.width = 0;
        return { canvas: cropped.canvas, suggestions };
    }
    const context = canvasFor(bounds?.width ?? image!.width, bounds?.height ?? image!.height);
    context.drawImage(image!, -(bounds?.x ?? 0), -(bounds?.y ?? 0));
    return { canvas: context.canvas, suggestions };
}

async function show(signal: AbortSignal, number: number, cropMode = false, saved: Marks = marks.get(number) ?? { masks: [] }): Promise<void> {
    // Keep the current page and its undo history until the replacement renders and decodes.
    const { canvas, suggestions: nextSuggestions } = await raster(number, cropMode, saved.crop);
    signal.throwIfAborted();
    const source = canvas.toDataURL('image/png');
    canvas.width = 0;
    if (!source.startsWith('data:image/png')) throw new Error('Cannot render page');
    const nextPage = newProofEditPage(source);
    if (!cropMode) nextPage.areas = saved.masks.map(area => ({ ...area }));
    const nextEditor = new ProofRedaction(changed => {
        if (!cropMode) saved.masks = changed.areas.map(area => ({ ...area }));
        updateActions();
    }, () => {});
    mount(nextEditor);
    picker.hidden = true;
    work.hidden = clear.hidden = false;
    try {
        await nextEditor.show(number, nextPage);
        signal.throwIfAborted();
        if (!nextEditor.ready) throw new Error('Cannot open page');
    } catch (error) {
        nextEditor.dispose();
        if (!signal.aborted && editor) mount(editor);
        throw error;
    }
    editor?.dispose();
    editor = nextEditor;
    page = nextPage;
    index = number;
    cropping = cropMode;
    suggestions = nextSuggestions;
    marks.set(index, saved);
    surface.classList.toggle('cropping', cropping);
    updatePage();
}

async function open(file: File, signal: AbortSignal): Promise<void> {
    if (file.size > 64 * 1024 * 1024) throw new Error('Unsupported size');
    if (file.type === 'application/pdf') {
        const library = await ensurePdfJsReady();
        const options = { data: await file.arrayBuffer(), useWorkerFetch: false, useWasm: false,
            isEvalSupported: false, enableXfa: false, stopAtErrors: true };
        signal.throwIfAborted();
        const task = library.getDocument(options);
        try {
            const loaded = await waitForPdfWorker(task.promise);
            signal.throwIfAborted();
            pdf = loaded;
        } catch { void disposePdf(task); throw new Error('Cannot read PDF'); }
    } else {
        if (!['image/jpeg','image/png','image/webp'].includes(file.type)) throw new Error('Unsupported format');
        const bitmap = await createImageBitmap(file);
        if (signal.aborted) { bitmap.close(); return; }
        image = bitmap;
    }
    await show(signal, 1);
}

async function check(signal: AbortSignal): Promise<void> {
    if (!page || !editor?.ready) return;
    if (cropping) {
        const area = page.areas[0];
        if (!area || page.areas.length !== 1) return;
        const x = Math.floor(area.x), y = Math.floor(area.y);
        const crop = { x, y, width: Math.ceil(area.x + area.width) - x, height: Math.ceil(area.y + area.height) - y };
        await show(signal, index, false, { crop, masks: [] });
        return;
    }
    // Render the exact displayed pixels, including for pages with no masks.
    // Never pass through the input file, its metadata, or a PDF text layer.
    const original = surface.querySelector('img')!;
    const context = canvasFor(original.naturalWidth, original.naturalHeight);
    context.drawImage(original, 0, 0);
    paintProofAreas(context, page.areas);
    const blob = await new Promise<Blob | null>(resolve => context.canvas.toBlob(resolve, 'image/png'));
    context.canvas.width = 0;
    signal.throwIfAborted();
    if (!blob) throw new Error('Cannot export');
    download.download = 'proof_' + index + '.png';
    download.href = preview.src = URL.createObjectURL(blob);
    preview.classList.remove('full');
    viewport.setAttribute('aria-pressed', 'false');
    await preview.decode();
    signal.throwIfAborted();
    document.getElementById('notice')!.textContent = (page.areas.length ? '' : 'No details hidden. ') +
        'Check the edges, headers and codes. This copy may still identify you. Tap to zoom.';
    dialog.showModal();
    status.textContent = '';
}

choose.disabled = false;
choose.onclick = () => input.click();
input.onchange = () => {
    const file = input.files?.[0];
    input.value = '';
    if (file) void run(signal => open(file, signal));
};

// A file dragged anywhere onto the page lands on the start card. Never let the
// browser open a dropped report itself, even while a page is being edited.
let dragDepth = 0;
const carriesFiles = (event: DragEvent) => !!event.dataTransfer?.types.includes('Files');
const accepting = () => !picker.hidden && !pending;
const endDrag = () => { dragDepth = 0; document.body.classList.remove('censor-dragging'); };
window.addEventListener('dragenter', event => {
    if (!carriesFiles(event)) return;
    event.preventDefault();
    if (!accepting()) return;
    dragDepth += 1;
    document.body.classList.add('censor-dragging');
});
window.addEventListener('dragover', event => {
    if (!carriesFiles(event)) return;
    event.preventDefault();
    if (event.dataTransfer) event.dataTransfer.dropEffect = accepting() ? 'copy' : 'none';
});
window.addEventListener('dragleave', event => {
    if (!carriesFiles(event)) return;
    dragDepth = Math.max(0, dragDepth - 1);
    if (!dragDepth) endDrag();
});
window.addEventListener('drop', event => {
    if (!carriesFiles(event)) return;
    event.preventDefault();
    endDrag();
    const file = event.dataTransfer?.files[0];
    if (file && accepting()) void run(signal => open(file, signal));
});
// A screenshot pasted on the start card opens like a dropped one. This page has
// no text fields to protect; the clipboard rule matches the upload screens'.
window.addEventListener('paste', event => {
    const file = event.clipboardData?.files[0];
    if (!file || event.defaultPrevented || !accepting() || dialog.open) return;
    if (document.documentElement.hasAttribute('data-initial-view')) return;
    event.preventDefault();
    void run(signal => open(file, signal));
});
window.addEventListener('blur', endDrag);
clear.onclick = () => { reset(); choose.focus(); };
back.onclick = () => run(signal => show(signal, index - 1));
next.onclick = () => run(signal => show(signal, index + 1));
crop.onclick = () => run(async signal => {
    const saved = marks.get(index)!;
    if (saved.crop) await show(signal, index, false, { masks: [] });
    else await show(signal, index, !cropping);
});
review.onclick = () => run(check);
suggest.onclick = () => editor?.addAreas(suggestions);
viewport.onclick = () => viewport.setAttribute('aria-pressed', String(preview.classList.toggle('full')));
viewport.onkeydown = event => {
    if (event.key !== 'Enter' && event.key !== ' ') return;
    event.preventDefault();
    if (!event.repeat) viewport.click();
};
// The action row sits outside the zoomable page. Let the preview itself
// scroll natively and keep keyboard focus on the action when paging from it.
dialog.querySelector('footer')!.addEventListener('keydown', event => {
    if (event.defaultPrevented || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey ||
        event.isComposing || !preview.classList.contains('full')) return;
    const { key } = event;
    if (!['Home', 'End', 'PageUp', 'PageDown', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(key)) return;
    event.preventDefault();
    const direction = key === 'Home' || key.endsWith('Up') || key === 'ArrowLeft' ? -1 : 1;
    const distance = key.startsWith('Page') ? viewport.clientHeight * .875
        : key.startsWith('Arrow') ? 40 : viewport.scrollHeight;
    const horizontal = key === 'ArrowLeft' || key === 'ArrowRight';
    viewport.scrollBy(horizontal ? direction * distance : 0, horizontal ? 0 : direction * distance);
});
button('edit').onclick = () => dialog.close();
dialog.onclose = () => {
    if (dialog.open) return;
    releasePreview();
    editor?.element.focus();
};
window.addEventListener('pagehide', reset);
