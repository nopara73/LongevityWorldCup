// Shared by the four upload screens. The decoder URL is versioned by the page renderer.
const LwcUploadPhoto = (() => {
    const decoderUrl = (document.currentScript as HTMLScriptElement).dataset.decoder!;
    const recovery = 'This photo could not be opened. Export it as a JPEG or PNG and choose it again.';
    function isHeic(file: File): boolean {
        return /\.(heic|heif)$/i.test(file.name) || /^image\/hei[cf](-sequence)?$/i.test(file.type);
    }

    type HeicDecoder = (options: { blob: Blob; type: 'bitmap' }) => Promise<ImageBitmap>;
    let decoderFailures = 0;

    async function loadHeicDecoder(): Promise<HeicDecoder> {
        // A pending import holds the entire photo queue. A retry needs a
        // different URL because the browser can cache a failed module too.
        const url = new URL(decoderUrl, document.baseURI);
        if (decoderFailures) url.searchParams.set('retry', String(decoderFailures));
        let timer: number | undefined;
        try {
            const deadline = new Promise<never>((_, reject) => {
                timer = window.setTimeout(() => reject(new Error(recovery)), 15_000);
            });
            const module = await Promise.race([import(url.href), deadline]);
            if (typeof module.heicTo !== 'function') throw new Error(recovery);
            return module.heicTo;
        } catch (error) {
            decoderFailures++;
            throw error;
        } finally {
            window.clearTimeout(timer);
        }
    }

    async function decode(file: File): Promise<HTMLImageElement | ImageBitmap> {
        // Even the HEIF file type box alone needs 16 bytes.
        if (file.size < 16) throw new Error(recovery);
        const url = URL.createObjectURL(file);
        try {
            const image = new Image();
            image.src = url;
            await image.decode();
            return image;
        } catch {
            // Native HEIF support varies by browser and image codec.
        } finally {
            URL.revokeObjectURL(url);
        }

        const heicTo = await loadHeicDecoder();
        return heicTo({ blob: file, type: 'bitmap' });
    }

    // A phone photo can contain tens of millions of pixels. Release its decoded
    // image and the caller's canvas before starting the next HEIC conversion.
    let pendingHeic = Promise.resolve();
    function withHeicImage<T>(file: File, consume: (image: HTMLImageElement | ImageBitmap) => Promise<T>): Promise<T> {
        const next = pendingHeic.then(async () => {
            const image = await decode(file);
            try {
                return await consume(image);
            } finally {
                if ('close' in image) image.close();
                else image.removeAttribute('src');
            }
        });
        pendingHeic = next.then(() => {}, () => {});
        return next;
    }

    function prepareBlob(file: File, maxDimension: number): Promise<Blob> {
        if (!isHeic(file)) return Promise.resolve(file);
        return withHeicImage(file, async image => {
            const canvas = document.createElement('canvas');
            try {
                const scale = Math.min(1, maxDimension / Math.max(image.width, image.height));
                canvas.width = Math.max(1, Math.round(image.width * scale));
                canvas.height = Math.max(1, Math.round(image.height * scale));
                canvas.getContext('2d')!.drawImage(image, 0, 0, canvas.width, canvas.height);
                return await new Promise<Blob>((resolve, reject) => canvas.toBlob(
                    result => result ? resolve(result) : reject(new Error(recovery)), 'image/png'));
            } finally {
                canvas.width = canvas.height = 0;
            }
        });
    }

    // Both portrait croppers export at most 1024px. Keep room for a 4x crop.
    function prepareCrop(file: File): Promise<Blob> { return prepareBlob(file, 4096); }

    function setCropImage(image: HTMLImageElement, blob: Blob | null): void {
        const previous = image.getAttribute('src');
        if (blob) image.src = URL.createObjectURL(blob);
        else image.removeAttribute('src');
        if (previous?.startsWith('blob:')) URL.revokeObjectURL(previous);
    }

    async function read(file: File, maxDimension: number): Promise<string> {
        const blob = await prepareBlob(file, maxDimension);
        return new Promise((resolve, reject) => {
            const reader = new FileReader();
            reader.onload = event => {
                const result = event.target?.result;
                if (typeof result === 'string') resolve(result);
                else reject(new Error(recovery));
            };
            reader.onerror = reader.onabort = () => reject(reader.error);
            reader.readAsDataURL(blob);
        });
    }

    // A screenshot on the clipboard arrives like a picked or dropped file. Text
    // stays with the field it is pasted into, even when the clipboard also holds
    // a picture of it (spreadsheets and PDF readers copy both). A paste into an
    // open dialog, or before the page has shown itself, is left alone too.
    const typingField = 'textarea, [contenteditable]:not([contenteditable="false"]), input:not([type="checkbox"], [type="radio"], ' +
        '[type="button"], [type="submit"], [type="reset"], [type="file"], [type="range"], [type="color"], [type="image"])';
    function dialogOpen(): boolean {
        try { return !!document.querySelector(':modal'); } catch { return !!document.querySelector('dialog[open]'); }
    }
    function pastedFiles(event: ClipboardEvent): File[] {
        const data = event.clipboardData;
        const files = Array.from(data?.files || []);
        if (!files.length || event.defaultPrevented || dialogOpen()) return [];
        if (document.documentElement.hasAttribute('data-initial-view')) return [];
        const field = event.target instanceof Element && event.target.closest(typingField);
        if (field && Array.from(data!.types).some(type => type.startsWith('text/'))) return [];
        return files;
    }

    // The page may be scrolled away from the picker when the keys are pressed.
    // Bring the picker and its problem message into view, then the slot of each
    // new page as it is prepared and lands, until the reader takes over.
    function showPasted(control: HTMLElement, feedback: HTMLElement | null, pages: Element | null): void {
        const behavior: ScrollBehavior = window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth';
        const reveal = (element: Element, note?: HTMLElement | null): void => {
            const ensureClear = window.LwcFlowActionDock?.ensureClear;
            if (ensureClear) ensureClear(element, { context: element, margin: 16, behavior, ...(note ? { feedback: note } : {}) });
            else element.scrollIntoView({ block: 'nearest', behavior });
        };
        reveal(control, feedback);
        if (!pages) return;
        const slots = '.proof-page-card, .proof-page-pending';
        const known = new Set(pages.querySelectorAll(slots));
        const listening = new AbortController();
        const stop = (): void => { observer.disconnect(); window.clearTimeout(timer); listening.abort(); };
        const observer = new MutationObserver(() => {
            const arrived = Array.from(pages.querySelectorAll(slots)).filter(card => !known.has(card));
            arrived.forEach(card => known.add(card));
            const last = arrived[arrived.length - 1];
            if (last) reveal(last);
        });
        observer.observe(pages, { childList: true, subtree: true });
        const timer = window.setTimeout(stop, 30_000);
        for (const type of ['wheel', 'touchmove', 'pointerdown', 'keydown'] as const) {
            window.addEventListener(type, stop, { passive: true, signal: listening.signal });
        }
    }

    return { isHeic, withHeicImage, prepareCrop, setCropImage, read, recovery, pastedFiles, showPasted };
})();
