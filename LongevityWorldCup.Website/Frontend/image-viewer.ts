// Image viewer: one way to look closely at any picture on the site.
//
// A viewable picture lifts out of the page and flies to fill the screen, then can be
// pinched, wheeled or double-tapped to zoom, dragged to pan, swiped to its neighbours
// and flicked down (or Back, or Escape) to fly home again. Pages opt in with
// `data-lwc-view` on an <img>; neighbours are the viewable pictures sharing the
// nearest `[data-lwc-view-group]` (documents group automatically).
//
// Presentation only: the page's own <img> stays where it is and keeps its alt text.
interface LwcImageViewerOptions {
    images?: HTMLImageElement[];
    kind?: 'image' | 'proof' | 'photo';
    beforeClose?: (image: HTMLImageElement) => void;
    onLoad?: (image: HTMLImageElement) => void;
    pushHistory?: boolean;
    historyState?: (image: HTMLImageElement, index: number) => Record<string, unknown>;
    ownsHistory?: (state: any) => boolean;
}
interface Window {
    LwcImageViewer?: {
        open: (image: HTMLImageElement, options?: LwcImageViewerOptions) => Promise<void>;
        close: (fromHistory?: boolean) => void;
        isOpen: () => boolean;
        adopt: (scope: ParentNode) => void;
    };
}

(() => {
    if (window.LwcImageViewer) return;

    // Pictures worth a closer look on existing public markup.
    const RECIPE = [
        '.documentation-document p > img',
        'img.qr-code-img',
    ].join(',');
    const GROUPS = '[data-lwc-view-group], .documentation-document';
    const reduce: { matches: boolean } = window.matchMedia?.('(prefers-reduced-motion: reduce)') ?? { matches: false };
    const FLIGHT_MS = 340;
    const STEP_MS = 320;
    // Neighbours sit on one strip, edge to edge with this much air between them.
    const STRIP_GAP = 24;
    const SETTLE_EASE = 'cubic-bezier(0.16, 1, 0.3, 1)';
    const ICONS = {
        close: '<path d="M6 6l12 12M18 6L6 18"/>',
        prev: '<path d="M15 5l-7 7 7 7"/>',
        next: '<path d="M9 5l7 7-7 7"/>',
    };

    type Box = { left: number; top: number; width: number; height: number };
    type Pose = { x: number; y: number; z: number };
    // How a picture looks in place: its painted box on screen, the window of it that
    // shows (insets from the painted edges, top/right/bottom/left), corners and tilt.
    type Shape = { pose: Pose; clip?: number[]; radius?: number; turn?: number; opacity?: number };
    type Paint = { box: Box; clip: number[]; radius: number; turn: number };

    let dialog: HTMLDialogElement | null = null;
    let stage: HTMLElement;
    let scrim: HTMLElement;
    let picture: HTMLImageElement;
    // The spare page peeks during a swipe and becomes the outgoing page on a step.
    // The selected preview keeps its own layer until the original covers it.
    let ghostOut: HTMLElement;
    let ghostIn: HTMLElement;
    const ghostRuns = new WeakMap<Element, Animation[]>();
    // Read once per fit, so steps and zooms never force the page's style to settle twice.
    let stageRoom: DOMRect | null = null;
    let restCorner = 8;
    let dots: HTMLElement;
    let prevButton: HTMLButtonElement;
    let nextButton: HTMLButtonElement;

    let set: HTMLImageElement[] = [];
    let index = 0;
    let source: HTMLImageElement | null = null;
    let fit: Box = { left: 0, top: 0, width: 0, height: 0 };
    let pose: Pose = { x: 0, y: 0, z: 1 };
    let maxZoom = 3;
    let busy = false;
    let destination = 0;
    let pendingSelection: number | null = null;
    let pendingZoom: 'in' | 'out' | 'fit' | null = null;
    let historyEntry = false;
    let closePending = false;
    let historyClosePending = false;
    let reopenAfterClose = false;
    let pendingOpen: { image: HTMLImageElement; settings: LwcImageViewerOptions } | null = null;
    let loadGeneration = 0;
    const pointers = new Map<number, { x: number; y: number }>();
    let loadAfterGesture: (() => void) | null = null;
    let stopLoad = (): void => {};
    let options: LwcImageViewerOptions = {};
    let loadedImage: HTMLImageElement | null = null;
    let sessionId = 0;
    const sessions = new Map<number, { images: HTMLImageElement[]; options: LwcImageViewerOptions }>();
    let status: HTMLElement;
    let retry: HTMLButtonElement;
    let position: HTMLElement;
    let toolbar: HTMLElement;
    let resetGestures = (): void => {};
    let savedOverflow = '';
    let resizedWhileOpen = false;
    let nextSessionId = 0;
    let proofZoom = 1;
    const proofZoomLevels = [1, 1.5, 2, 3];

    // ---- adoption -----------------------------------------------------------------------
    function viewable(image: HTMLImageElement): boolean {
        return !image.closest('.lwc-viewer, a') && !image.hasAttribute('data-lwc-view-off')
            && (image.hasAttribute('data-lwc-view') || !image.closest('button, dialog, [role="dialog"]'));
    }

    function adopt(scope: ParentNode): void {
        const mark = (image: HTMLImageElement): void => {
            if (image.hasAttribute('data-lwc-viewable') || !viewable(image)) return;
            image.setAttribute('data-lwc-viewable', '');
            if (image.closest('button')) return;
            image.tabIndex = 0;
            image.setAttribute('role', 'button');
            image.setAttribute('aria-haspopup', 'dialog');
            if (!image.alt) image.setAttribute('aria-label', 'Enlarge image');
        };
        const selector = RECIPE + ', img[data-lwc-view]';
        if (scope instanceof HTMLImageElement && scope.matches(selector)) mark(scope);
        scope.querySelectorAll<HTMLImageElement>(selector).forEach(mark);
    }

    function hasLayoutBox(element: Element): boolean {
        // Callers retain their explicit hidden/disclosure exclusions.
        return element.checkVisibility?.() ?? element.getClientRects().length > 0;
    }

    function neighbours(image: HTMLImageElement): HTMLImageElement[] {
        const group = image.closest(GROUPS);
        if (!group) return [image];
        const images = Array.from(group.querySelectorAll<HTMLImageElement>('img[data-lwc-viewable]'))
            .filter(candidate => hasLayoutBox(candidate) && !candidate.closest('[hidden], details:not([open])'));
        return images.includes(image) ? images : [image];
    }

    // ---- geometry -----------------------------------------------------------------------
    function natural(image: HTMLImageElement): { width: number; height: number } {
        const width = image.naturalWidth || image.width || 1;
        const height = image.naturalHeight || image.height || 1;
        return { width, height };
    }

    function fitFor(image: HTMLImageElement, room: DOMRect): Box {
        const size = natural(image);
        // Fill the room, but never blow a small picture up past twice its own pixels.
        const scale = Math.max(0.001, Math.min(room.width / size.width, room.height / size.height, 2));
        const width = size.width * scale;
        const height = size.height * scale;
        return { left: room.left + (room.width - width) / 2, top: room.top + (room.height - height) / 2, width, height };
    }

    function place(element: HTMLElement, box: Box, room: DOMRect): void {
        element.style.left = (box.left - room.left) + 'px';
        element.style.top = (box.top - room.top) + 'px';
        element.style.width = box.width + 'px';
        element.style.height = box.height + 'px';
    }

    const showingPreview = (): boolean => picture.hidden && !ghostIn.hidden;

    function measureFit(image: HTMLImageElement): void {
        // Layout offsets, so the controls' entrance offsets never move the stage.
        const close = dialog!.querySelector<HTMLElement>('.lwc-viewer-close')!;
        const top = Math.max(72, close.offsetTop + close.offsetHeight + 12);
        const bottom = Math.max(64, window.innerHeight - toolbar.offsetTop + 10);
        stage.style.top = `${top}px`;
        stage.style.bottom = `${bottom}px`;
        status.style.top = stage.style.top;
        status.style.bottom = stage.style.bottom;
        const room = stage.getBoundingClientRect();
        stageRoom = room;
        const size = natural(image);
        fit = fitFor(image, room);
        // Zoom far enough to read the source's own pixels twice over, within reason.
        maxZoom = Math.min(8, Math.max(2.5, (size.width / fit.width) * 2));
        if (options.kind === 'proof') maxZoom = Math.max(maxZoom, room.width / fit.width * 3);
        place(picture, fit, room);
        if (showingPreview()) place(ghostIn, fit, room);
    }

    // Where a picture paints in the page, including object-fit crops, padding, round
    // corners, hover lifts and the tilt of a card it sits on.
    function paintOf(image: HTMLImageElement): Paint | null {
        const rect = image.getBoundingClientRect();
        const width = image.offsetWidth;
        const height = image.offsetHeight;
        if (!rect.width || !width || !height) return null;
        const style = getComputedStyle(image);
        const px = (value: string): number => parseFloat(value) || 0;
        let turn = 0;
        for (let node: Element | null = image, depth = 0; node && depth < 4; node = node.parentElement, depth++) {
            turn += px(getComputedStyle(node).rotate);
        }
        const angle = turn * Math.PI / 180;
        const cos = Math.cos(angle);
        const sin = Math.sin(angle);
        const scale = rect.width / (width * Math.abs(cos) + height * Math.abs(sin)) || 1;
        const insetLeft = px(style.borderLeftWidth) + px(style.paddingLeft);
        const insetTop = px(style.borderTopWidth) + px(style.paddingTop);
        const contentWidth = Math.max(1, width - insetLeft - px(style.borderRightWidth) - px(style.paddingRight));
        const contentHeight = Math.max(1, height - insetTop - px(style.borderBottomWidth) - px(style.paddingBottom));
        const size = natural(image);
        let scaleX = contentWidth / size.width;
        let scaleY = contentHeight / size.height;
        const mode = style.objectFit;
        if (mode === 'contain' || mode === 'scale-down') scaleX = scaleY = Math.min(scaleX, scaleY, mode === 'scale-down' ? 1 : Infinity);
        else if (mode === 'cover') scaleX = scaleY = Math.max(scaleX, scaleY);
        else if (mode === 'none') scaleX = scaleY = 1;
        const paintedWidth = size.width * scaleX;
        const paintedHeight = size.height * scaleY;
        const [positionX = '50%', positionY = '50%'] = style.objectPosition.split(' ');
        const offset = (value: string, free: number): number => value.endsWith('%') ? free * parseFloat(value) / 100 : px(value);
        const left = insetLeft + offset(positionX, contentWidth - paintedWidth);
        const top = insetTop + offset(positionY, contentHeight - paintedHeight);
        const clip = [
            insetTop - top, left + paintedWidth - insetLeft - contentWidth,
            top + paintedHeight - insetTop - contentHeight, insetLeft - left,
        ].map(edge => Math.max(0, edge) * scale);
        const dx = (left + paintedWidth / 2 - width / 2) * scale;
        const dy = (top + paintedHeight / 2 - height / 2) * scale;
        const centreX = rect.left + rect.width / 2 + dx * cos - dy * sin;
        const centreY = rect.top + rect.height / 2 + dx * sin + dy * cos;
        const corner = style.borderTopLeftRadius.split(' ')[0] ?? '0';
        const radius = (corner.endsWith('%') ? Math.min(width, height) * parseFloat(corner) / 100 : px(corner)) * scale;
        return {
            box: { left: centreX - paintedWidth * scale / 2, top: centreY - paintedHeight * scale / 2, width: paintedWidth * scale, height: paintedHeight * scale },
            clip, radius, turn,
        };
    }

    function poseOf(rect: DOMRect | Box): Pose {
        // The pose that lays the fitted picture exactly over `rect`.
        return {
            x: rect.left + rect.width / 2 - (fit.left + fit.width / 2),
            y: rect.top + rect.height / 2 - (fit.top + fit.height / 2),
            z: rect.width / fit.width,
        };
    }

    // The fitted picture laid over a page picture's paint. When the page shows a crop
    // of another shape (a square thumbnail of a wide photo), it covers that window.
    function shapeOver(paint: Paint): Shape {
        const { box, clip, radius, turn } = paint;
        if (Math.abs(box.width / box.height - fit.width / fit.height) < 0.02) return { pose: poseOf(box), clip, radius, turn };
        const [top = 0, right = 0, bottom = 0, left = 0] = clip;
        const width = box.width - left - right;
        const height = box.height - top - bottom;
        const z = Math.max(width / fit.width, height / fit.height);
        const sideX = (fit.width * z - width) / 2;
        const sideY = (fit.height * z - height) / 2;
        return {
            pose: { x: box.left + left + width / 2 - (fit.left + fit.width / 2), y: box.top + top + height / 2 - (fit.top + fit.height / 2), z },
            clip: [sideY, sideX, sideY, sideX], radius, turn,
        };
    }

    const transformOf = (p: Pose): string => `translate(${p.x}px, ${p.y}px) scale(${p.z})`;

    function clampPose(p: Pose): Pose {
        const z = Math.min(maxZoom, Math.max(1, p.z));
        const spanX = Math.max(0, (fit.width * z - window.innerWidth) / 2 + 24);
        const spanY = Math.max(0, (fit.height * z - window.innerHeight) / 2 + 24);
        const roomX = z > 1 ? Math.max(spanX, (fit.width * (z - 1)) / 2) : 0;
        const roomY = z > 1 ? Math.max(spanY, (fit.height * (z - 1)) / 2) : 0;
        return { x: Math.min(roomX, Math.max(-roomX, p.x)), y: Math.min(roomY, Math.max(-roomY, p.y)), z };
    }

    function setButtonDisabled(button: HTMLButtonElement, disabled: boolean): void {
        if (button.disabled === disabled) return;
        // The stage stays in the Tab loop at a gallery or zoom limit. Focusing
        // the dialog itself lets Shift+Tab escape and leaves no visible focus.
        if (disabled && document.activeElement === button) stage.focus({ preventScroll: true });
        button.disabled = disabled;
    }

    function apply(p: Pose): void {
        pose = p;
        picture.style.transform = transformOf(p);
        if (showingPreview()) ghostIn.style.transform = transformOf(p);
        dialog?.toggleAttribute('data-zoomed', p.z > 1.01);
        if (dialog) {
            setButtonDisabled(dialog.querySelector<HTMLButtonElement>('[data-zoom="out"]')!, !loadedImage || (options.kind === 'proof' ? proofZoom <= 1 : p.z <= 1));
            setButtonDisabled(dialog.querySelector<HTMLButtonElement>('[data-zoom="in"]')!, !loadedImage || (options.kind === 'proof' ? proofZoom >= 3 : p.z >= maxZoom));
            setButtonDisabled(dialog.querySelector<HTMLButtonElement>('[data-zoom="fit"]')!, !loadedImage);
            if (dialog.dataset.proofZoom !== String(proofZoom)) dialog.dataset.proofZoom = String(proofZoom);
            const announcement = dialog.querySelector('.lwc-viewer-zoom-status')!;
            const percent = `${Math.round((options.kind === 'proof' ? proofZoom : p.z) * 100)}%`;
            if (announcement.textContent !== percent) announcement.textContent = percent;
        }
    }

    function proofPose(previousFit?: Box): Pose {
        const room = stageRoom ?? stage.getBoundingClientRect();
        const z = proofZoom === 1 ? 1 : Math.min(maxZoom, Math.max(1, room.width / fit.width * proofZoom));
        if (previousFit && pose.z > 1.01 && z > 1) {
            // Pan offsets are measured from the page center. Scale them with the
            // printed page to keep the same line in view when its size changes.
            const scale = (fit.width * z) / (previousFit.width * pose.z);
            return clampPose({ x: pose.x * scale, y: pose.y * scale, z });
        }
        return clampPose({ x: 0, y: Math.max(0, (fit.height * z - room.height) / 2), z });
    }

    function rememberGestureZoom(target: Pose): Pose {
        if (options.kind === 'proof') proofZoom = target.z <= 1.01 ? 1 : Math.max(1.01, fit.width * target.z / (stageRoom?.width ?? stage.clientWidth));
        return target;
    }

    function changeZoom(direction: 'in' | 'out' | 'fit'): void {
        if (busy) {
            if (dialog?.dataset.state !== 'closing') pendingZoom = direction;
            return;
        }
        if (!loadedImage) return;
        let target: Pose;
        if (options.kind === 'proof') {
            proofZoom = direction === 'fit' ? 1 : direction === 'in'
                ? proofZoomLevels.find(level => level > proofZoom + .01) ?? 3
                : [...proofZoomLevels].reverse().find(level => level < proofZoom - .01) ?? 1;
            target = proofPose(fit);
        } else {
            const z = direction === 'fit' ? 1 : pose.z * (direction === 'in' ? 1.5 : 1 / 1.5);
            target = zoomAt(fit.left + fit.width / 2, fit.top + fit.height / 2, z);
        }
        // Repeated presses carry on from the zoom on screen, without a jump.
        const from = currentPose();
        picture.getAnimations?.().forEach(animation => animation.cancel());
        void animatePicture(from, target, 220);
    }

    const motionAllowed = (): boolean => !reduce.matches && typeof Element.prototype.animate === 'function'
        && typeof Element.prototype.getAnimations === 'function';

    function animatePicture(from: Pose, to: Pose, duration: number, easing = SETTLE_EASE): Promise<void> {
        apply(to);
        if (!motionAllowed() || duration <= 0) return Promise.resolve();
        const frames = [{ transform: transformOf(from) }, { transform: transformOf(to) }];
        if (showingPreview()) run(ghostIn, frames, { duration, easing });
        return picture.animate(frames, { duration, easing })
            .finished.then(() => undefined, () => undefined);
    }

    // A shape as one keyframe: the transform plus the window of the picture that shows.
    function frameOf(shape: Shape): Keyframe {
        const { x, y, z } = shape.pose;
        const [top = 0, right = 0, bottom = 0, left = 0] = (shape.clip ?? []).map(edge => edge / z);
        const radius = (shape.radius ?? 0) / z;
        const frame: Keyframe = {
            transform: `translate(${x}px, ${y}px) rotate(${shape.turn ?? 0}deg) scale(${z})`,
            clipPath: `inset(${top}px ${right}px ${bottom}px ${left}px round ${radius}px)`,
        };
        if (shape.opacity !== undefined) frame.opacity = shape.opacity;
        return frame;
    }

    // The resting corner of the picture, on screen, at a pose: square once zoomed in.
    const cornerAt = (p: Pose): number => p.z > 1.01 ? 0 : restCorner * p.z;

    // Ghosts only ever move by these animations, so they can be stopped without asking
    // the page for its animations (which would settle all pending style first).
    function run(ghost: HTMLElement, frames: Keyframe[], timing: KeyframeAnimationOptions): Animation {
        const animation = ghost.animate(frames, timing);
        ghostRuns.set(ghost, [...(ghostRuns.get(ghost) ?? []), animation]);
        return animation;
    }

    function halt(ghost: HTMLElement): void {
        ghostRuns.get(ghost)?.forEach(animation => animation.cancel());
        ghostRuns.delete(ghost);
    }

    // Carry the picture (and any stand-in arriving with it) from one shape to another.
    function morph(from: Shape, to: Shape, duration: number, riders: HTMLElement[] = [], fill: FillMode = 'none'): Promise<void> {
        apply(to.pose);
        if (!motionAllowed() || duration <= 0) return Promise.resolve();
        const frames = [frameOf(from), frameOf(to)];
        // Clipping is repainted every frame; animate it only when the shape really
        // changes (a crop or a round portrait), so plain flights stay on the compositor.
        const reshapes = [from, to].some(shape => (shape.clip ?? []).some(edge => edge > 0.5))
            || Math.abs((from.radius ?? 0) - (to.radius ?? 0)) > 12;
        if (!reshapes) frames.forEach(frame => { delete frame.clipPath; });
        riders.forEach(ghost => run(ghost, frames, { duration, easing: SETTLE_EASE, fill }));
        return picture.animate(frames, { duration, easing: SETTLE_EASE, fill }).finished.then(() => undefined, () => undefined);
    }

    // Where the picture is right now, even halfway through a glide.
    function currentPose(): Pose {
        const layer = showingPreview() ? ghostIn : picture;
        const matrix = getComputedStyle(layer).transform.match(/^matrix\(([^)]+)\)$/);
        const values = matrix?.[1]!.split(',').map(Number);
        return values && values.length === 6 && values.every(Number.isFinite)
            ? { x: values[4]!, y: values[5]!, z: values[0]! }
            : pose;
    }

    // Past an edge the picture follows the finger with growing resistance.
    function rubber(p: Pose): Pose {
        const held = clampPose(p);
        const give = (over: number, size: number): number => over === 0 ? 0
            : Math.sign(over) * size * (1 - 1 / (Math.abs(over) * 0.55 / size + 1));
        return { x: held.x + give(p.x - held.x, window.innerWidth), y: held.y + give(p.y - held.y, window.innerHeight), z: held.z };
    }

    function faceOf(image: HTMLImageElement): string {
        const ready = image.complete && image.naturalWidth > 0
            && !image.matches('.portrait-fallback, [data-lwc-portrait-fallback]') && !image.closest('.proof-preview-unavailable');
        return ready ? image.currentSrc || image.src : '';
    }

    // Without a room the caller places the ghost itself (measureFit does for placeholders).
    function dress(ghost: HTMLElement, src: string, box: Box, at: Pose, role: string, room: DOMRect | null = stageRoom): void {
        halt(ghost);
        const image = `url(${JSON.stringify(src)})`;
        if (ghost.style.backgroundImage !== image) ghost.style.backgroundImage = image;
        if (room) place(ghost, box, room);
        ghost.style.transform = transformOf(at);
        ghost.style.opacity = '';
        ghost.dataset.role = role;
        ghost.hidden = false;
    }

    function undress(ghost: HTMLElement): void {
        if (ghost.hidden) return;
        halt(ghost);
        ghost.hidden = true;
        delete ghost.dataset.role;
    }

    // A page preview waits, quietly, under the loading note.
    function settlePlaceholder(): void {
        if (ghostIn.dataset.role !== 'placeholder') return;
        if (loadedImage || dialog?.dataset.imageState === 'error') { undress(ghostIn); return; }
        if (motionAllowed()) run(ghostIn, [{ opacity: 1 }, { opacity: 0.22 }], { duration: 220, easing: 'ease-out' });
        ghostIn.style.opacity = '0.22';
    }

    function dim(level: number, duration = 0): void {
        if (duration > 0 && motionAllowed()) {
            // The level last set, so starting a fade never waits on the page's style.
            const from = scrim.style.opacity || '1';
            scrim.animate([{ opacity: from }, { opacity: String(level) }], { duration, easing: 'ease-out' });
        }
        scrim.style.opacity = String(level);
    }

    // Zoom about a screen point, keeping the pixel under it in place.
    function zoomAt(clientX: number, clientY: number, z: number, from: Pose = pose): Pose {
        const target = Math.min(maxZoom, Math.max(1, z));
        const cx = fit.left + fit.width / 2 + from.x;
        const cy = fit.top + fit.height / 2 + from.y;
        const ratio = target / from.z;
        return clampPose({
            x: from.x + (clientX - cx) * (1 - ratio),
            y: from.y + (clientY - cy) * (1 - ratio),
            z: target,
        });
    }

    function onScreen(element: Element): DOMRect | null {
        const rect = element.getBoundingClientRect();
        const visible = rect.width > 0 && rect.bottom > 0 && rect.top < window.innerHeight
            && rect.right > 0 && rect.left < window.innerWidth;
        return visible ? rect : null;
    }

    // ---- viewer shell -------------------------------------------------------------------
    function icon(path: string): string {
        return `<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false">${path}</svg>`;
    }

    function build(): HTMLDialogElement {
        const shell = document.createElement('dialog');
        shell.className = 'lwc-viewer';
        shell.setAttribute('role', 'dialog');
        shell.setAttribute('aria-modal', 'true');
        shell.setAttribute('aria-label', 'Image viewer');
        shell.innerHTML = `
            <div class="lwc-viewer-scrim"></div>
            <div class="lwc-viewer-stage" tabindex="0" aria-label="Enlarged image"><div class="lwc-viewer-ghost" aria-hidden="true" hidden></div><div class="lwc-viewer-ghost" aria-hidden="true" hidden></div><img class="lwc-viewer-picture" alt="" draggable="false"></div>
            <button type="button" class="lwc-viewer-button lwc-viewer-close" aria-label="Close">${icon(ICONS.close)}</button>
            <div class="lwc-viewer-feedback"><div role="status"><strong class="lwc-viewer-load-title"></strong><p class="lwc-viewer-load-message" hidden></p></div><button type="button" class="lwc-viewer-retry" hidden>Retry</button></div>
            <div class="lwc-viewer-toolbar">
            <button type="button" class="lwc-viewer-button lwc-viewer-nav lwc-viewer-prev" data-step="-1" aria-label="Previous image">${icon(ICONS.prev)}</button>
            <div class="lwc-viewer-zoom-controls" role="group" aria-label="Image zoom">
            <button type="button" class="lwc-viewer-button lwc-viewer-zoom-out" data-zoom="out" aria-label="Zoom out">${icon('<path d="M5 12h14"/>')}</button>
            <button type="button" class="lwc-viewer-button lwc-viewer-zoom-fit" data-zoom="fit" aria-label="Fit image to viewer">${icon('<path d="M9 4H4v5m11-5h5v5M4 15v5h5m6 0h5v-5"/>')}</button>
            <button type="button" class="lwc-viewer-button lwc-viewer-zoom-in" data-zoom="in" aria-label="Zoom in">${icon('<path d="M5 12h14m-7-7v14"/>')}</button>
            </div>
            <button type="button" class="lwc-viewer-button lwc-viewer-nav lwc-viewer-next" data-step="1" aria-label="Next image">${icon(ICONS.next)}</button>
            </div><div class="lwc-viewer-dots" aria-hidden="true"></div>
            <span class="lwc-viewer-position" aria-live="polite" aria-atomic="true"></span>
            <span class="lwc-viewer-zoom-status" aria-live="polite" aria-atomic="true"></span>`;
        document.body.append(shell);
        restCorner = parseFloat(getComputedStyle(shell).getPropertyValue('--lwc-radius-md')) || restCorner;
        stage = shell.querySelector<HTMLElement>('.lwc-viewer-stage')!;
        scrim = shell.querySelector<HTMLElement>('.lwc-viewer-scrim')!;
        picture = shell.querySelector<HTMLImageElement>('.lwc-viewer-picture')!;
        [ghostOut, ghostIn] = Array.from(shell.querySelectorAll<HTMLElement>('.lwc-viewer-ghost')) as [HTMLElement, HTMLElement];
        dots = shell.querySelector<HTMLElement>('.lwc-viewer-dots')!;
        status = shell.querySelector<HTMLElement>('.lwc-viewer-feedback')!;
        retry = shell.querySelector<HTMLButtonElement>('.lwc-viewer-retry')!;
        position = shell.querySelector<HTMLElement>('.lwc-viewer-position')!;
        toolbar = shell.querySelector<HTMLElement>('.lwc-viewer-toolbar')!;
        [prevButton, nextButton] = Array.from(shell.querySelectorAll<HTMLButtonElement>('.lwc-viewer-nav')) as [HTMLButtonElement, HTMLButtonElement];

        shell.querySelector('.lwc-viewer-close')!.addEventListener('click', () => requestClose());
        prevButton.addEventListener('click', () => step(-1));
        nextButton.addEventListener('click', () => step(1));
        shell.addEventListener('cancel', event => { event.preventDefault(); requestClose(); });
        shell.addEventListener('click', event => { if (event.target === shell || event.target === scrim) requestClose(); });
        shell.addEventListener('keydown', onKey);
        retry.addEventListener('click', () => { if (set[index]) show(set[index]!); });
        shell.querySelectorAll<HTMLButtonElement>('[data-zoom]').forEach(button => button.addEventListener('click', () => {
            changeZoom(button.dataset.zoom as 'in' | 'out' | 'fit');
        }));
        if (typeof ResizeObserver === 'function') new ResizeObserver(() => {
            if (!shell.open || busy || !loadedImage) return;
            measureFit(loadedImage);
            apply(clampPose(pose));
        }).observe(toolbar);
        wireGestures();
        return shell;
    }

    function syncChrome(): void {
        const many = set.length > 1;
        dialog!.toggleAttribute('data-many', many);
        setButtonDisabled(prevButton, index === 0);
        setButtonDisabled(nextButton, index === set.length - 1);
        const start = Math.max(0, Math.min(index - 4, set.length - 9));
        dots.replaceChildren(...set.slice(start, start + 9).map((_, i) => {
            const dot = document.createElement('span'); dot.toggleAttribute('data-current', start + i === index); return dot;
        }));
        picture.alt = set[index]?.alt ?? '';
        const subject = options.kind === 'proof' ? 'Proof' : options.kind === 'photo' ? 'Photo' : 'Image';
        position.textContent = `${subject} ${index + 1} of ${set.length}`;
        dialog!.setAttribute('aria-label', `${subject} ${index + 1} of ${set.length}`);
        retry.textContent = options.kind === 'proof' ? 'Try again' : 'Retry';
        dialog!.querySelector('[data-zoom="in"]')!.setAttribute('aria-label', options.kind === 'proof' ? 'Zoom proof in' : 'Zoom in');
        dialog!.querySelector('[data-zoom="out"]')!.setAttribute('aria-label', options.kind === 'proof' ? 'Zoom proof out' : 'Zoom out');
        dialog!.querySelector('[data-zoom="fit"]')!.setAttribute('aria-label', options.kind === 'proof' ? 'Fit proof to viewer' : 'Fit image to viewer');
        if (historyEntry && ownsEntry(history.state)) {
            history.replaceState({ ...history.state, ...selectionState() }, '');
        }
    }

    function ownsEntry(state: any): boolean {
        return options.ownsHistory ? options.ownsHistory(state) : state?.lwcViewer?.id === sessionId;
    }

    function selectionState(): Record<string, unknown> {
        return options.historyState?.(set[index]!, index) ?? { lwcViewer: { id: sessionId, index } };
    }

    function show(image: HTMLImageElement): void {
        stopLoad();
        const generation = ++loadGeneration;
        loadedImage = null;
        const previewSrc = image.currentSrc || image.src;
        const fullSrc = image.dataset.lwcViewSrc || image.dataset.fullSrc || image.closest<HTMLButtonElement>('[data-photo-src]')?.dataset.photoSrc || previewSrc;
        const preview = options.kind !== 'proof' && image.complete && image.naturalWidth > 0
            && !image.matches('.portrait-fallback, [data-lwc-portrait-fallback]');
        picture.removeAttribute('srcset');
        picture.hidden = !preview;
        if (preview) {
            // Keep the supplied path when it is also the selected preview, including relative check-in photo URLs.
            const matchesFullSrc = image.getAttribute('src') === fullSrc && image.src === previewSrc;
            picture.src = matchesFullSrc ? fullSrc : previewSrc;
            loadedImage = image;
        } else picture.removeAttribute('src');
        // A proof's page preview stands in, dimmed, until the original is ready.
        const face = preview ? '' : faceOf(image);
        if (face) {
            dress(ghostIn, face, fit, pose, 'placeholder', null);
            if (!busy) ghostIn.style.opacity = '0.22';
        } else if (ghostIn.dataset.role === 'placeholder') undress(ghostIn);
        status.hidden = !!preview;
        status.querySelector('strong')!.textContent = options.kind === 'photo' ? 'Loading photo…' : `Loading ${options.kind === 'proof' ? 'proof' : 'image'}…`;
        status.querySelector('p')!.hidden = true;
        if (document.activeElement === retry) stage.focus({ preventScroll: true });
        retry.hidden = true;
        dialog!.dataset.imageState = preview ? 'ready' : 'loading';
        stage.setAttribute('aria-busy', preview ? 'false' : 'true');
        measureFit(image);
        apply(pose);
        // Decode in the hidden viewer itself when the ghost holds the preview.
        // Copying the URL to a second image can download the original twice.
        const pending = preview ? new Image() : picture;
        let timer = 0;
        let settled = false;
        const finish = (ready: boolean): void => {
            if (settled || generation !== loadGeneration || !dialog?.open) return;
            clearTimeout(timer);
            if (ready && pointers.size) {
                // Keep the page under the fingers until their gesture has settled.
                loadAfterGesture = () => finish(true);
                return;
            }
            settled = true;
            pending.onload = null; pending.onerror = null;
            if (ready) {
                const arriving = picture.hidden;
                // Writing the same URL again interrupts decode, even while the preview is still loading.
                const previewFailed = picture.complete && picture.naturalWidth === 0;
                if (pending !== picture && (picture.src !== pending.src || previewFailed)) picture.src = fullSrc;
                picture.hidden = false;
                loadedImage = pending;
                // Opening uses the thumbnail's aspect ratio. Refit only after the flight.
                if (!busy) {
                    refit();
                    if (arriving && motionAllowed()) {
                        // The original fades in over its preview, which then steps away.
                        const fade = picture.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 220, easing: 'ease-out' });
                        const removePreview = (): void => { if (generation === loadGeneration) settlePlaceholder(); };
                        void fade.finished.then(removePreview, removePreview);
                    } else settlePlaceholder();
                }
                options.onLoad?.(image);
            } else if (ghostIn.dataset.role === 'placeholder') undress(ghostIn);
            if (ready || preview) {
                status.hidden = true;
                dialog.dataset.imageState = 'ready';
            } else {
                dialog.dataset.imageState = 'error';
                status.hidden = false;
                status.querySelector('strong')!.textContent = options.kind === 'photo' ? 'Photo couldn’t load.' : `This ${options.kind === 'proof' ? 'proof' : 'image'} couldn't load`;
                const message = status.querySelector('p')!;
                message.hidden = options.kind === 'photo';
                message.textContent = options.kind === 'proof' && set.length > 1 ? 'Try again, or move to another proof.' : `Try loading this ${options.kind === 'proof' ? 'proof' : 'image'} again.`;
                retry.hidden = false;
            }
            stage.setAttribute('aria-busy', 'false');
            apply(pose);
        };
        stopLoad = () => {
            ++loadGeneration;
            loadAfterGesture = null;
            clearTimeout(timer);
            pending.onload = null;
            pending.onerror = null;
            if (!settled) pending.removeAttribute('src');
        };
        pending.onload = () => { void pending.decode().then(() => finish(true), () => finish(false)); };
        pending.onerror = () => finish(false);
        timer = window.setTimeout(() => { finish(false); pending.removeAttribute('src'); }, 15000);
        pending.src = fullSrc;
    }

    // A pinch changes the visible window independently of the layout viewport.
    // Only an open viewer needs to follow that smaller, movable window.
    function fitViewport(event?: Event): void {
        const view = window.visualViewport;
        if (!dialog || !view) return;
        dialog.toggleAttribute('data-viewport-zoom', view.scale > 1);
        if (view.scale <= 1) return;
        dialog.style.setProperty('--viewer-left', view.offsetLeft + 'px');
        dialog.style.setProperty('--viewer-top', view.offsetTop + 'px');
        if (event?.type === 'scroll') return;
        dialog.style.setProperty('--viewer-width', view.width + 'px');
        dialog.style.setProperty('--viewer-height', view.height + 'px');

        // Zoom can fold two rows into a scrolling toolbar without a focus change.
        const control = document.activeElement;
        if (control && toolbar.contains(control)) requestAnimationFrame(() => {
            if (document.activeElement !== control || toolbar.scrollWidth <= toolbar.clientWidth) return;
            const button = control.getBoundingClientRect();
            const bounds = toolbar.getBoundingClientRect();
            const left = button.left < bounds.left + 6 ? button.left - bounds.left - 6
                : Math.max(0, button.right - bounds.right + 6);
            if (left) toolbar.scrollBy({ left, behavior: 'instant' });
        });
    }

    // ---- open / close -------------------------------------------------------------------
    async function open(image: HTMLImageElement, settings: LwcImageViewerOptions = {}, restoring = false): Promise<void> {
        if (busy || dialog?.open) {
            if (closePending || dialog?.dataset.state === 'closing') pendingOpen = { image, settings };
            return;
        }
        dialog ??= build();
        busy = true;
        closePending = false;
        historyClosePending = false;
        pendingOpen = null;
        resetGestures();
        options = settings;
        proofZoom = settings.kind === 'proof' && window.innerWidth <= 768 ? 2 : 1;
        set = settings.images?.includes(image) ? settings.images : neighbours(image);
        index = Math.max(0, set.indexOf(image));
        destination = index;
        pendingSelection = null;
        pendingZoom = null;
        source = image;
        const origin = image.getBoundingClientRect();
        const paint = paintOf(image);
        resizedWhileOpen = false;
        savedOverflow = document.documentElement.style.overflow;
        document.documentElement.style.overflow = 'hidden';
        fitViewport();
        window.visualViewport?.addEventListener('resize', fitViewport);
        window.visualViewport?.addEventListener('scroll', fitViewport);
        dialog.showModal();
        dialog.setAttribute('aria-hidden', 'false');
        // A wrapped toolbar needs its final height even if the original fails.
        syncChrome();
        show(image);
        dialog.setAttribute('data-state', 'opening');
        image.setAttribute('data-lwc-view-away', '');
        dim(0);
        dim(1, FLIGHT_MS * 0.8);
        if (!restoring && settings.pushHistory !== false) {
            sessionId = ++nextSessionId;
            sessions.set(sessionId, { images: set, options });
            history.pushState({ ...(history.state ?? {}), ...selectionState() }, '');
        }
        historyEntry = ownsEntry(history.state);
        dialog.querySelector<HTMLButtonElement>('.lwc-viewer-close')!.focus({ preventScroll: true });
        // The picture leaves the page exactly as it was shown there (a round portrait,
        // a cropped or tilted card) and opens out into the whole picture on the way.
        const target = options.kind === 'proof' ? proofPose() : { x: 0, y: 0, z: 1 };
        const from: Shape = paint ? shapeOver(paint) : { pose: poseOf(origin) };
        await morph(from, { pose: target, radius: cornerAt(target) }, FLIGHT_MS, ghostIn.hidden ? [] : [ghostIn]);
        completeTransition();
    }

    // The original can be larger than the page's copy of it, or shaped differently.
    // Grow it, opening out the rest around that crop, instead of jumping.
    function refit(): void {
        const before = fit;
        const resting = Math.abs(pose.x) < 1 && Math.abs(pose.y) < 1 && Math.abs(pose.z - 1) < 0.01;
        measureFit(loadedImage!);
        const target = options.kind === 'proof' ? proofPose(before) : clampPose(pose);
        const reshaped = Math.abs(before.width / before.height - fit.width / fit.height) > 0.02;
        const resized = Math.abs(before.width - fit.width) > 1 || Math.abs(before.height - fit.height) > 1;
        if (!resting || !(reshaped || resized) || picture.hidden || !motionAllowed()) { apply(target); return; }
        const z = Math.max(before.width / fit.width, before.height / fit.height);
        const sideX = (fit.width * z - before.width) / 2;
        const sideY = (fit.height * z - before.height) / 2;
        const at = {
            x: before.left + before.width / 2 - (fit.left + fit.width / 2),
            y: before.top + before.height / 2 - (fit.top + fit.height / 2), z,
        };
        void morph({ pose: at, clip: [sideY, sideX, sideY, sideX], radius: cornerAt(target) }, { pose: target, radius: cornerAt(target) }, 300);
    }

    function completeTransition(): void {
        busy = false;
        if (closePending) { void close(pose, true); return; }
        dialog!.dataset.state = 'open';
        if (loadedImage) refit();
        settlePlaceholder();
        const selection = pendingSelection;
        pendingSelection = null;
        if (selection !== null && selection !== index) { void step(selection - index); return; }
        const zoom = pendingZoom;
        pendingZoom = null;
        if (zoom) changeZoom(zoom);
    }

    // Close through history when we own an entry, so Back and the close button agree.
    function requestClose(): void {
        if (!dialog?.open || dialog.dataset.state === 'closing' || historyClosePending) return;
        if (historyEntry && ownsEntry(history.state)) {
            historyClosePending = true;
            history.back();
            return;
        }
        void close();
    }

    async function close(fromPose: Pose = pose, interrupted = false): Promise<void> {
        if (!dialog?.open || (dialog.dataset.state === 'closing' && !interrupted)) return;
        if (busy) {
            // Retrace only the part of the opening flight already seen. At frame zero
            // cancellation settles the pending flight immediately, as it does for a step.
            const opening = dialog.dataset.state === 'opening';
            closePending = true;
            reopenAfterClose = false;
            stopLoad();
            dialog.dataset.state = 'closing';
            scrim.style.opacity = '0';
            for (const element of [picture, ghostIn, scrim]) {
                element.getAnimations?.().forEach(animation => {
                    if (opening && Number(animation.currentTime) > 0) animation.reverse();
                    else animation.cancel();
                });
            }
            return;
        }
        closePending = false;
        busy = true;
        if (!interrupted) { stopLoad(); reopenAfterClose = false; }
        resetGestures();
        historyEntry = false;
        dialog.setAttribute('data-state', 'closing');
        const home = set[index] ?? source;
        const reposition = home !== source || resizedWhileOpen || (window.visualViewport?.scale ?? 1) > 1;
        if (home && (reposition || location.hash)) {
            // Back restores scroll after popstate. A rotation can move even
            // the original thumbnail, while an unchanged portrait stays put.
            await new Promise<void>(resolve => requestAnimationFrame(() => resolve()));
        }
        if (home) options.beforeClose?.(home);
        let landing = home ? onScreen(home) : null;
        if (home?.isConnected && (!landing || reposition)) {
            // A thumbnail can still be clipped by a strip or check-in panel.
            home.scrollIntoView({ block: landing ? 'nearest' : 'center', inline: 'nearest', behavior: 'instant' });
            landing = onScreen(home);
        }
        if (home !== source) {
            source?.removeAttribute('data-lwc-view-away');
            home?.setAttribute('data-lwc-view-away', '');
        }
        undress(ghostOut);
        // A proof still loading flies home as its preview.
        const waiting = showingPreview();
        if (!waiting) undress(ghostIn);
        dim(0, interrupted ? 0 : FLIGHT_MS * 0.85);
        const paint = !interrupted && landing && home ? paintOf(home) : null;
        if (paint) {
            // Fold back into exactly the shape the page shows: round, cropped or tilted.
            const from: Shape = { pose: fromPose, radius: cornerAt(fromPose) };
            const to = shapeOver(paint);
            if (waiting) {
                halt(ghostIn);
                await morph({ ...from, opacity: parseFloat(ghostIn.style.opacity) || 1 }, { ...to, opacity: 1 }, FLIGHT_MS * 0.9, [ghostIn], 'forwards');
            } else await morph(from, to, FLIGHT_MS * 0.9, [], 'forwards');
        } else if (!interrupted && motionAllowed()) {
            const frames = [{ opacity: 1 }, { opacity: 0, transform: transformOf({ ...fromPose, z: fromPose.z * 0.92 }) }];
            const timing: KeyframeAnimationOptions = { duration: 200, easing: 'ease-in', fill: 'forwards' };
            await (waiting ? run(ghostIn, frames, timing) : picture.animate(frames, timing)).finished.catch(() => undefined);
        }
        home?.removeAttribute('data-lwc-view-away');
        source?.removeAttribute('data-lwc-view-away');
        picture.getAnimations?.().forEach(animation => animation.cancel());
        undress(ghostIn);
        window.visualViewport?.removeEventListener('resize', fitViewport);
        window.visualViewport?.removeEventListener('scroll', fitViewport);
        dialog.close();
        dialog.setAttribute('aria-hidden', 'true');
        document.documentElement.style.overflow = savedOverflow;
        dialog.removeAttribute('data-state');
        dialog.removeAttribute('data-zoomed');
        // Back can restore the original scroll position during the return
        // flight. Recheck the selected image once the page is unlocked.
        if (home?.isConnected && landing && !onScreen(home)) {
            home.scrollIntoView({ block: 'center', inline: 'nearest', behavior: 'instant' });
        }
        (home?.closest<HTMLButtonElement>('button') ?? home)?.focus({ preventScroll: true });
        busy = false;
        historyClosePending = false;
        const queued = pendingOpen;
        pendingOpen = null;
        if (queued?.image.isConnected) {
            void open(queued.image, queued.settings);
            return;
        }
        // A quick Forward while the return flight was still playing must not
        // leave a viewer history entry pointing at a closed dialog.
        if (reopenAfterClose && ownsEntry(history.state) && home?.isConnected) {
            const restored = options.ownsHistory ? home : set[history.state.lwcViewer.index] ?? home;
            void open(restored, { ...options, pushHistory: false }, true);
        }
    }

    // ---- neighbours -----------------------------------------------------------------------
    async function step(direction: number, carried = 0): Promise<void> {
        if (!direction) return;
        if (busy) {
            if (dialog?.dataset.state !== 'closing') pendingSelection = Math.max(0, Math.min(set.length - 1, (pendingSelection ?? destination) + direction));
            return;
        }
        const next = index + direction;
        if (next < 0 || next >= set.length) {
            if (carried) await animatePicture(pose, { x: 0, y: 0, z: 1 }, 260);
            return;
        }
        busy = true;
        destination = next;
        resetGestures();
        picture.getAnimations?.().forEach(animation => animation.cancel());
        dialog!.dataset.state = 'stepping';
        // Neighbours travel together along one strip: the picture being left slides
        // away as the next one slides in beside it (already in view after a swipe).
        const leaving = { ...pose };
        const left = fit;
        const moving = motionAllowed();
        const peeked = ghostOut.dataset.role === 'peek';
        if (peeked) undress(ghostOut);
        let leavingOpacity = 1;
        if (moving) {
            const face = showingPreview() ? faceOf(set[index]!) : picture.currentSrc;
            if (face) {
                if (picture.hidden) leavingOpacity = parseFloat(ghostIn.style.opacity) || 1;
                dress(ghostOut, face, left, leaving, 'leaving');
            }
        }
        index = next;
        const image = set[index]!;
        show(image);
        syncChrome();
        const target = options.kind === 'proof' ? proofPose() : { x: 0, y: 0, z: 1 };
        apply(target);
        if (moving) {
            const span = (left.width * leaving.z + fit.width * target.z) / 2 + STRIP_GAP;
            const enter = { x: leaving.x + Math.sign(direction) * span, y: target.y, z: target.z };
            const timing = { duration: STEP_MS, easing: SETTLE_EASE };
            if (!ghostOut.hidden) {
                run(ghostOut, [{ transform: transformOf(leaving), opacity: leavingOpacity },
                    { transform: transformOf({ ...leaving, x: leaving.x + target.x - enter.x }), opacity: 0 }], { ...timing, fill: 'forwards' });
            }
            // A neighbour already peeking in after a swipe stays opaque.
            const frames = [{ transform: transformOf(enter), opacity: peeked ? 1 : 0 }, { transform: transformOf(target), opacity: 1 }];
            if (!ghostIn.hidden) run(ghostIn, frames, timing);
            await picture.animate(frames, timing).finished.catch(() => undefined);
        }
        undress(ghostOut);
        completeTransition();
    }

    // ---- keyboard -----------------------------------------------------------------------
    function onKey(event: KeyboardEvent): void {
        event.stopPropagation();
        if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey || event.metaKey) return;
        if (event.key === 'Escape') { event.preventDefault(); requestClose(); return; }
        if (event.key === 'Tab') {
            const controls = Array.from(dialog!.querySelectorAll<HTMLElement>('button:not(:disabled), [tabindex="0"]'))
                .filter(control => hasLayoutBox(control) && !control.closest('[hidden]'));
            const first = controls[0]; const last = controls.at(-1);
            if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last?.focus(); }
            else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first?.focus(); }
            return;
        }
        if (!busy && loadedImage && pose.z > 1.01 && event.target === stage && event.key.startsWith('Arrow')) {
            event.preventDefault();
            const dx = event.key === 'ArrowLeft' ? 64 : event.key === 'ArrowRight' ? -64 : 0;
            const dy = event.key === 'ArrowUp' ? 64 : event.key === 'ArrowDown' ? -64 : 0;
            // Each press glides on from wherever the last one has got to.
            const from = currentPose();
            picture.getAnimations?.().forEach(animation => animation.cancel());
            void animatePicture(from, clampPose({ ...pose, x: pose.x + dx, y: pose.y + dy }), 160);
            return;
        }
        if (['PageUp', 'PageDown', 'ArrowUp', 'ArrowDown'].includes(event.key)) {
            // Retry sits alongside the scrollable explanation. Keep keyboard
            // reading local to that text, even when the button has focus.
            if (event.target === retry) {
                const message = status.querySelector<HTMLElement>('[role="status"]')!;
                const height = message.clientHeight;
                if (message.scrollHeight <= height) return;
                event.preventDefault();
                const distance = event.key.startsWith('Page') ? height * 0.875 : 40;
                message.scrollBy({ top: event.key.endsWith('Up') ? -distance : distance, behavior: 'instant' });
            } else if (!status.contains(document.activeElement)) event.preventDefault();
            return;
        }
        if (event.key === ' ' && !(event.target instanceof HTMLButtonElement)) { event.preventDefault(); return; }
        switch (event.key) {
            case 'ArrowLeft': event.preventDefault(); void step(-1); break;
            case 'ArrowRight': event.preventDefault(); void step(1); break;
            case 'Home': event.preventDefault(); void step(-(pendingSelection ?? destination)); break;
            case 'End': event.preventDefault(); void step(set.length - 1 - (pendingSelection ?? destination)); break;
            case '+': case '=': event.preventDefault(); changeZoom('in'); break;
            case '-': event.preventDefault(); changeZoom('out'); break;
            case '0': event.preventDefault(); changeZoom('fit'); break;
            default: return;
        }
    }

    // ---- gestures -----------------------------------------------------------------------
    function wireGestures(): void {
        let mode: 'none' | 'pending' | 'pan' | 'dismiss' | 'swipe' | 'pinch' = 'none';
        let start = { x: 0, y: 0 };
        let startPose: Pose = pose;
        let pinchStart = { distance: 1, z: 1, mid: { x: 0, y: 0 } };
        let lastMove = { y: 0, x: 0, t: 0, vy: 0, vx: 0 };
        let lastTap = { t: 0, x: 0, y: 0 };
        let moved = false;
        let startedOnPicture = false;
        let tapTimer = 0;
        let room = stageRoom ?? new DOMRect();
        resetGestures = () => {
            pointers.forEach((_, id) => { if (stage.hasPointerCapture(id)) stage.releasePointerCapture(id); });
            pointers.clear(); mode = 'none'; lastTap.t = 0;
            clearTimeout(tapTimer);
            dialog?.removeAttribute('data-dragging');
        };

        // While swiping, the neighbour rides in beside the picture, a gap apart.
        const spanTo = (neighbour: HTMLImageElement): { box: Box; span: number } => {
            const box = fitFor(neighbour, room);
            return { box, span: (fit.width + box.width) / 2 + STRIP_GAP };
        };
        const peek = (direction: number, x: number): void => {
            const neighbour = set[index + direction];
            const face = neighbour ? faceOf(neighbour) : '';
            if (!neighbour || !face) { if (ghostOut.dataset.role === 'peek') undress(ghostOut); return; }
            const { box, span } = spanTo(neighbour);
            const at = { x: x + direction * span, y: 0, z: 1 };
            if (ghostOut.dataset.role === 'peek' && ghostOut.dataset.direction === String(direction)) ghostOut.style.transform = transformOf(at);
            else { dress(ghostOut, face, box, at, 'peek', room); ghostOut.dataset.direction = String(direction); }
        };
        const unpeek = (duration: number): void => {
            if (ghostOut.dataset.role !== 'peek') return;
            const direction = Number(ghostOut.dataset.direction);
            const neighbour = set[index + direction];
            if (!neighbour || !motionAllowed()) { undress(ghostOut); return; }
            const from = ghostOut.style.transform;
            ghostOut.style.transform = transformOf({ x: direction * spanTo(neighbour).span, y: 0, z: 1 });
            void run(ghostOut, [{ transform: from }, { transform: ghostOut.style.transform }], { duration, easing: SETTLE_EASE })
                .finished.then(() => { if (ghostOut.dataset.role === 'peek' && mode === 'none') undress(ghostOut); }, () => undefined);
        };

        const midpoint = (): { x: number; y: number; distance: number } => {
            const [a, b] = Array.from(pointers.values()) as [{ x: number; y: number }, { x: number; y: number }];
            return { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2, distance: Math.hypot(a.x - b.x, a.y - b.y) || 1 };
        };

        stage.addEventListener('pointerdown', event => {
            if (busy || event.button > 0) return;
            stage.setPointerCapture(event.pointerId);
            pointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
            // Catch a gliding picture where it is rather than where it was heading.
            const caught = currentPose();
            picture.getAnimations?.().forEach(animation => animation.cancel());
            if (pointers.size === 1) {
                room = stageRoom ?? stage.getBoundingClientRect();
                if (showingPreview()) halt(ghostIn);
                if (ghostOut.dataset.role === 'peek') undress(ghostOut);
                apply(caught);
            }
            moved = false;
            if (pointers.size === 2) {
                if (ghostOut.dataset.role === 'peek') undress(ghostOut);
                moved = true;
                const m = midpoint();
                mode = 'pinch';
                pinchStart = { distance: m.distance, z: pose.z, mid: { x: m.x, y: m.y } };
                startPose = pose;
                return;
            }
            mode = pose.z > 1.01 ? 'pan' : 'pending';
            startedOnPicture = event.target === picture || event.target === ghostIn;
            start = { x: event.clientX, y: event.clientY };
            startPose = pose;
            lastMove = { x: event.clientX, y: event.clientY, t: event.timeStamp, vx: 0, vy: 0 };
        });

        stage.addEventListener('pointermove', event => {
            if (!pointers.has(event.pointerId)) return;
            pointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
            const dx = event.clientX - start.x;
            const dy = event.clientY - start.y;
            const dt = Math.max(1, event.timeStamp - lastMove.t);
            lastMove = {
                x: event.clientX, y: event.clientY, t: event.timeStamp,
                vx: (event.clientX - lastMove.x) / dt, vy: (event.clientY - lastMove.y) / dt,
            };
            if (Math.hypot(dx, dy) > 6) moved = true;

            if (mode === 'pinch' && pointers.size >= 2) {
                const m = midpoint();
                const z = pinchStart.z * (m.distance / pinchStart.distance);
                const zoomed = zoomAt(pinchStart.mid.x, pinchStart.mid.y, z, startPose);
                const held = clampPose({ ...zoomed, x: zoomed.x + m.x - pinchStart.mid.x, y: zoomed.y + m.y - pinchStart.mid.y });
                // Past either zoom limit the pinch still gives a little, then springs back.
                const over = z > maxZoom ? 1 + (z / maxZoom - 1) * 0.3 : z < 1 ? Math.max(0.7, 1 - (1 - z) * 0.4) : 1;
                rememberGestureZoom(held);
                apply(over === 1 ? held : { ...held, z: held.z * over });
                return;
            }
            if (mode === 'pending' && Math.hypot(dx, dy) > 8) {
                mode = Math.abs(dy) > Math.abs(dx) || set.length < 2 ? 'dismiss' : 'swipe';
                dialog!.setAttribute('data-dragging', mode);
            }
            if (mode === 'pan') {
                apply(rubber({ x: startPose.x + dx, y: startPose.y + dy, z: pose.z }));
            } else if (mode === 'dismiss') {
                // The picture follows the finger and shrinks a little; the page shows through.
                const pull = Math.min(1, Math.abs(dy) / (window.innerHeight * 0.55));
                apply({ x: dx * 0.6, y: dy, z: 1 - pull * 0.28 });
                scrim.style.opacity = String(1 - pull * 0.9);
            } else if (mode === 'swipe') {
                // Past the first or last picture the swipe resists.
                const edge = (index === 0 && dx > 0) || (index === set.length - 1 && dx < 0);
                const x = edge ? dx * 0.3 : dx;
                apply({ x, y: 0, z: 1 });
                if (motionAllowed()) peek(dx < 0 ? 1 : -1, x);
            }
        });

        const finish = (event: PointerEvent): void => {
            if (!pointers.has(event.pointerId)) return;
            pointers.delete(event.pointerId);
            if (stage.hasPointerCapture(event.pointerId)) stage.releasePointerCapture(event.pointerId);
            if (event.type === 'pointercancel') {
                resetGestures(); dim(1); unpeek(220); void animatePicture(pose, clampPose(pose), 220); return;
            }
            const dx = event.clientX - start.x;
            const dy = event.clientY - start.y;
            dialog!.removeAttribute('data-dragging');

            if (mode === 'pinch') {
                if (pointers.size === 1) {
                    // Carry on as a pan with the remaining finger.
                    const [rest] = Array.from(pointers.values()) as [{ x: number; y: number }];
                    start = rest; startPose = pose; mode = 'pan';
                    lastMove = { ...rest, t: event.timeStamp, vx: 0, vy: 0 };
                    return;
                }
                mode = 'none';
                if (pose.z < 1.05) void animatePicture(pose, { x: 0, y: 0, z: 1 }, 260);
                else if (pose.z > maxZoom) void animatePicture(pose, clampPose(pose), 260);
                return;
            }
            if (pointers.size) return;

            const current = mode;
            mode = 'none';
            // A held finger has stopped. A flick commits only when it is still
            // travelling in the direction the picture was pulled.
            const movingAtRelease = event.timeStamp - lastMove.t <= 100;
            const vx = movingAtRelease ? lastMove.vx : 0;
            const vy = movingAtRelease ? lastMove.vy : 0;
            if (current === 'dismiss') {
                if (Math.abs(dy) > window.innerHeight * 0.16 || Math.sign(dy) * vy > 0.6) {
                    if (historyEntry && ownsEntry(history.state)) {
                        pendingDismissPose = pose;
                        requestClose();
                    } else void close(pose);
                } else {
                    dim(1, 220);
                    void animatePicture(pose, { x: 0, y: 0, z: 1 }, 300);
                }
                return;
            }
            if (current === 'swipe') {
                const direction = dx < 0 ? 1 : -1;
                if (Math.abs(dx) > window.innerWidth * 0.18 || Math.sign(dx) * vx > 0.5) void step(direction, dx);
                else { unpeek(260); void animatePicture(pose, { x: 0, y: 0, z: 1 }, 260); }
                return;
            }
            if (current === 'pan') {
                // A short glide in the direction of the throw, then settle inside the edges.
                const glide = clampPose({ x: pose.x + vx * 120, y: pose.y + vy * 120, z: pose.z });
                void animatePicture(pose, glide, 320);
                if (moved) return;
            }
            if (moved) return;

            // A tap: a double tap zooms about the point, a tap on the dim closes.
            const now = event.timeStamp;
            const doubled = now - lastTap.t < 300 && Math.hypot(event.clientX - lastTap.x, event.clientY - lastTap.y) < 30;
            lastTap = { t: doubled ? 0 : now, x: event.clientX, y: event.clientY };
            if (doubled) {
                const target = pose.z > 1.01 ? { x: 0, y: 0, z: 1 } : zoomAt(event.clientX, event.clientY, Math.min(maxZoom, 2.5));
                void animatePicture(pose, rememberGestureZoom(target), 300);
                return;
            }
            if (!startedOnPicture && pose.z <= 1.01) {
                tapTimer = window.setTimeout(() => { if (lastTap.t === now) requestClose(); }, 310);
            }
        };
        const release = (event: PointerEvent): void => {
            finish(event);
            if (pointers.size || !loadAfterGesture) return;
            const load = loadAfterGesture;
            loadAfterGesture = null;
            const layer = showingPreview() ? ghostIn : picture;
            void Promise.allSettled((layer.getAnimations?.() ?? []).map(animation => animation.finished)).then(load);
        };
        stage.addEventListener('pointerup', release);
        stage.addEventListener('pointercancel', release);

        stage.addEventListener('wheel', event => {
            event.preventDefault();
            if (busy || !loadedImage) return;
            const from = currentPose();
            picture.getAnimations?.().forEach(animation => animation.cancel());
            const factor = Math.exp(-event.deltaY * (event.ctrlKey ? 0.01 : 0.0022));
            apply(rememberGestureZoom(zoomAt(event.clientX, event.clientY, from.z * factor, from)));
        }, { passive: false });

        stage.addEventListener('dblclick', event => event.preventDefault());
    }

    let pendingDismissPose: Pose | null = null;

    window.addEventListener('popstate', event => {
        const state = event.state?.lwcViewer;
        if (dialog?.open && ownsEntry(event.state)) {
            if (dialog.dataset.state === 'closing') reopenAfterClose = true;
            else { closePending = false; historyEntry = true; historyClosePending = false; }
            return;
        }
        if (dialog?.open) {
            historyEntry = false;
            const from = pendingDismissPose ?? pose;
            pendingDismissPose = null;
            void close(from);
        } else if (state) {
            const session = sessions.get(state.id);
            const image = session?.images[state.index];
            if (session && image?.isConnected) {
                sessionId = state.id;
                void open(image, session.options, true);
            }
        }
    });

    window.addEventListener('resize', () => {
        if (!dialog?.open) return;
        resizedWhileOpen = true;
        if (busy) return;
        const image = loadedImage ?? set[index];
        if (!image) return;
        const previousFit = fit;
        measureFit(image);
        apply(loadedImage && options.kind === 'proof' ? proofPose(previousFit) : clampPose(pose));
    });

    // ---- entry points -------------------------------------------------------------------
    document.addEventListener('click', event => {
        const image = event.target instanceof Element ? event.target.closest<HTMLImageElement>('img[data-lwc-viewable]') : null;
        if (!image || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey) return;
        event.preventDefault();
        void open(image);
    });
    document.addEventListener('keydown', event => {
        const image = event.target instanceof HTMLImageElement && event.target.matches('img[data-lwc-viewable]') ? event.target : null;
        if (!image || (event.key !== 'Enter' && event.key !== ' ')) return;
        event.preventDefault();
        void open(image);
    });

    function start(): void {
        adopt(document);
        new MutationObserver(records => records.forEach(record => record.addedNodes.forEach(node => {
            if (node instanceof Element) adopt(node);
        }))).observe(document.body, { childList: true, subtree: true });
    }

    window.LwcImageViewer = {
        open: (image, settings) => open(image, settings),
        close: fromHistory => { if (fromHistory) { historyEntry = false; void close(); } else requestClose(); },
        isOpen: () => !!dialog?.open,
        adopt,
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true });
    else start();
})();
