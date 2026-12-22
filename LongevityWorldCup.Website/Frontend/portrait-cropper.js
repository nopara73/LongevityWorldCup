(() => {
    // Portrait crop shared by application and profile editing: a fixed round
    // window with the photo moving beneath it. Dragging anywhere pans the photo,
    // wheel, pinch, keys and the zoom slider scale it, and the photo always
    // covers the window. Cropper 2 owns pointer input and rendering; source-image
    // coordinates survive reflow.
    //
    // A saved portrait keeps the photo and framing it came from, so tapping it
    // reopens the crop exactly there instead of asking for the photo again.
    const picked = { input: null, file: null };
    let reopening = null;
    let lastSaved = null;
    document.addEventListener('change', event => {
        const input = event.target;
        if (input instanceof HTMLInputElement && input.type === 'file' && input.files?.length) {
            picked.input = input;
            picked.file = input.files[0];
        }
    }, true);
    const prefersMotion = () => !window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

    window.LwcPortraitCropper ??= class {
        constructor(element, options = {}) {
            this.element = element;
            this.ready = false;
            this.disabled = false;
            this.destroyed = false;
            this.adjusting = false;
            this.width = this.height = 0;
            // The round window in canvas coordinates, once laid out.
            this.box = null;
            this.cropper = new window.Cropper.Cropper(element, {
                template: `<cropper-canvas class="cropper-container" background data-lwc-no-gesture>
                    <cropper-image scalable translatable></cropper-image>
                    <cropper-handle action="move" plain></cropper-handle>
                    <cropper-selection class="cropper-crop-box" aspect-ratio="1" precise>
                        <div class="lwc-crop-ring" aria-hidden="true"></div>
                        <cropper-grid role="presentation" covered></cropper-grid>
                    </cropper-selection>
                </cropper-canvas>`
            });
            this.canvas = this.cropper.getCropperCanvas();
            // Cropper 2 defaults to a 200x100 minimum. The surrounding portrait
            // stage also supports narrower layouts and enlarged browser zoom.
            this.canvas.style.minWidth = '0';
            this.canvas.style.minHeight = '0';
            this.image = this.cropper.getCropperImage();
            this.image.alt = element.alt;
            this.selection = this.cropper.getCropperSelection();
            element.cropper = this;
            this.source = picked.file ? { input: picked.input, file: picked.file } : null;
            this.reopened = reopening && reopening.file === picked.file ? reopening : null;
            reopening = null;
            this.stage = element.parentElement;
            this.stageSetup();
            // Pointer pans and zooms arrive here; whatever would uncover the
            // window or leave the zoom range is held at the nearest allowed place.
            this.image.addEventListener('transform', event => {
                if (!this.ready || this.adjusting || !this.box) return;
                const proposed = this.imageBounds(event.detail.matrix);
                const kept = this.clamp(proposed);
                if (Math.abs(kept.scale - proposed.scale) > 1e-9
                    || Math.abs(kept.left - proposed.left) > .01 || Math.abs(kept.top - proposed.top) > .01) {
                    event.preventDefault();
                    this.place(kept);
                } else this.syncZoom(proposed.scale);
            });
            this.image.$ready().then(image => {
                if (this.destroyed) return;
                this.naturalWidth = image.naturalWidth;
                this.naturalHeight = image.naturalHeight;
                this.resize();
                this.ready = true;
                this.develop();
                options.ready?.();
                this.flyIn();
            }).catch(() => { if (!this.destroyed) options.error?.(); });
        }

        // An ambient copy of the photo, the zoom slider, and the adjusting state.
        stageSetup() {
            const stage = this.stage;
            if (!stage) return;
            stage.setAttribute('data-lwc-crop-stage', '');
            stage.dataset.state = 'developing';
            stage.querySelector(':scope > .lwc-crop-ambient')?.remove();
            stage.querySelector(':scope > .lwc-crop-zoom')?.remove();
            const ambient = document.createElement('img');
            ambient.className = 'lwc-crop-ambient';
            ambient.alt = '';
            ambient.setAttribute('aria-hidden', 'true');
            ambient.decoding = 'async';
            ambient.src = this.element.getAttribute('src') || '';
            stage.prepend(ambient);
            this.ambient = ambient;

            const zoom = document.createElement('div');
            zoom.className = 'lwc-crop-zoom';
            zoom.setAttribute('data-lwc-no-gesture', '');
            zoom.innerHTML = '<button type="button" data-step="-1" aria-label="Zoom out"><i class="fa-solid fa-magnifying-glass-minus" aria-hidden="true"></i></button>'
                + '<input type="range" min="0" max="1000" step="1" value="0">'
                + '<button type="button" data-step="1" aria-label="Zoom in"><i class="fa-solid fa-magnifying-glass-plus" aria-hidden="true"></i></button>';
            stage.append(zoom);
            this.zoomBar = zoom;
            this.zoomInput = zoom.querySelector('input');
            this.zoomInput.setAttribute('aria-label', 'Zoom');
            // Cropper's change events and the slider's input stay inside the crop:
            // they are not edits to the surrounding form, so its draft is not saved per frame.
            for (const target of [this.canvas, zoom]) {
                for (const type of ['input', 'change']) target.addEventListener(type, event => event.stopPropagation());
            }

            let adjustingTimer = 0;
            let held = false;
            const setAdjusting = on => stage.toggleAttribute('data-adjusting', on);
            const brieflyAdjust = () => {
                setAdjusting(true);
                clearTimeout(adjustingTimer);
                adjustingTimer = setTimeout(() => { if (!held) setAdjusting(false); }, 420);
            };
            this.canvas.tabIndex = 0;
            this.canvas.setAttribute('role', 'group');
            this.canvas.setAttribute('aria-label', this.element.alt);
            this.canvas.setAttribute('aria-description', 'Use arrow keys to move the crop, Shift for larger steps, and plus or minus to zoom.');
            this.canvas.addEventListener('keydown', event => {
                if (event.target !== this.canvas || !this.ready || this.disabled
                    || event.altKey || event.ctrlKey || event.metaKey) return;
                const step = event.shiftKey ? 10 : 1;
                switch (event.key) {
                    case 'ArrowLeft': this.pan(-step, 0); break;
                    case 'ArrowRight': this.pan(step, 0); break;
                    case 'ArrowUp': this.pan(0, -step); break;
                    case 'ArrowDown': this.pan(0, step); break;
                    case '+': case '=': this.zoomBy(1.1); break;
                    case '-': this.zoomBy(1 / 1.1); break;
                    default: return;
                }
                event.preventDefault();
                brieflyAdjust();
            });
            // Cropper owns pans and pinches. A native fling can otherwise consume
            // the very next tap on Crop or Cancel, even with touch-action: none.
            this.canvas.addEventListener('touchstart', event => {
                if (event.cancelable) event.preventDefault();
            }, { passive: false });
            // A drag keeps the surround lifted until it ends, whatever a key or slider nudge scheduled.
            this.canvas.addEventListener('actionstart', () => {
                if (this.disabled) return;
                held = true;
                clearTimeout(adjustingTimer);
                setAdjusting(true);
            });
            this.canvas.addEventListener('actionend', () => { held = false; setAdjusting(false); });
            this.canvas.addEventListener('wheel', () => {
                if (this.disabled) return;
                brieflyAdjust();
            }, { passive: true });
            this.zoomInput.addEventListener('input', () => {
                if (!this.ready || this.disabled || !this.box) return;
                const range = this.maxScale / this.minScale;
                this.zoomTo(this.minScale * range ** (this.zoomInput.valueAsNumber / 1000));
                brieflyAdjust();
            });
            zoom.addEventListener('click', event => {
                const step = Number(event.target.closest('[data-step]')?.dataset.step);
                if (!step || !this.ready || this.disabled) return;
                this.zoomBy(step > 0 ? 1.25 : 0.8);
                brieflyAdjust();
            });
            this.clearAdjusting = () => { held = false; clearTimeout(adjustingTimer); setAdjusting(false); };
        }

        develop() {
            requestAnimationFrame(() => requestAnimationFrame(() => {
                if (this.destroyed) return;
                if (this.stage) this.stage.dataset.state = 'ready';
            }));
        }

        // Screen rectangle of the round window, for the landing flight.
        windowRect() {
            const rect = this.selection.getBoundingClientRect();
            return rect.width > 0 ? rect : null;
        }

        imageBounds(matrix = this.image.$getTransform()) {
            const [scale, , , , x, y] = matrix;
            return {
                left: (this.naturalWidth - this.naturalWidth * scale) / 2 + x,
                top: (this.naturalHeight - this.naturalHeight * scale) / 2 + y,
                width: this.naturalWidth * scale,
                height: this.naturalHeight * scale,
                scale
            };
        }

        // The nearest placement that keeps the zoom in range and the window covered.
        clamp({ scale, left, top }) {
            const { box } = this;
            const next = Math.min(this.maxScale, Math.max(this.minScale, scale));
            if (next !== scale) {
                const cx = box.left + box.size / 2;
                const cy = box.top + box.size / 2;
                left = cx - (cx - left) * next / scale;
                top = cy - (cy - top) * next / scale;
            }
            const width = this.naturalWidth * next;
            const height = this.naturalHeight * next;
            return {
                scale: next,
                left: Math.min(box.left, Math.max(box.left + box.size - width, left)),
                top: Math.min(box.top, Math.max(box.top + box.size - height, top))
            };
        }

        place({ scale, left, top }) {
            const adjusting = this.adjusting;
            this.adjusting = true;
            try {
                this.image.$setTransform(scale, 0, 0, scale,
                    left - (this.naturalWidth - this.naturalWidth * scale) / 2,
                    top - (this.naturalHeight - this.naturalHeight * scale) / 2);
            } finally { this.adjusting = adjusting; }
            this.syncZoom(scale);
        }

        // Moves the crop over the photo by screen pixels.
        pan(dx, dy) {
            if (!this.box) return;
            const bounds = this.imageBounds();
            this.place(this.clamp({ scale: bounds.scale, left: bounds.left - dx, top: bounds.top - dy }));
        }

        // Zooms about the window's centre, so what is framed stays framed.
        zoomTo(scale) {
            if (!this.box) return;
            const bounds = this.imageBounds();
            const next = Math.min(this.maxScale, Math.max(this.minScale, scale));
            const cx = this.box.left + this.box.size / 2;
            const cy = this.box.top + this.box.size / 2;
            this.place(this.clamp({
                scale: next,
                left: cx - (cx - bounds.left) * next / bounds.scale,
                top: cy - (cy - bounds.top) * next / bounds.scale
            }));
        }

        zoomBy(factor) { if (this.box) this.zoomTo(this.imageBounds().scale * factor); }

        syncZoom(scale) {
            const input = this.zoomInput;
            if (!input || !(this.maxScale > this.minScale)) return;
            const value = Math.log(scale / this.minScale) / Math.log(this.maxScale / this.minScale);
            const step = Math.round(Math.min(1, Math.max(0, value)) * 1000);
            if (step === this.zoomStep) return;
            this.zoomStep = step;
            input.valueAsNumber = step;
            input.style.setProperty('--lwc-crop-zoom', `${step / 10}%`);
            input.setAttribute('aria-valuetext', `${Math.round(100 * scale / this.minScale)}%`);
        }

        getData() {
            const bounds = this.imageBounds();
            return {
                x: (this.selection.x - bounds.left) / bounds.scale,
                y: (this.selection.y - bounds.top) / bounds.scale,
                width: this.selection.width / bounds.scale,
                height: this.selection.height / bounds.scale
            };
        }

        // Frames the given source square in the window.
        setData({ x, y, width }) {
            if (!this.box || !(width > 0)) return;
            const scale = this.box.size / width;
            this.place(this.clamp({ scale, left: this.box.left - x * scale, top: this.box.top - y * scale }));
        }

        // The whole shorter side, centred across. On tall photos the window's
        // centre sits on the upper third line, where a portrait's head usually is.
        initialData() {
            const side = Math.min(this.naturalWidth, this.naturalHeight);
            const centre = Math.min(this.naturalHeight - side / 2, Math.max(side / 2, this.naturalHeight / 3));
            return { x: (this.naturalWidth - side) / 2, y: centre - side / 2, width: side, height: side };
        }

        getImageData() { return { naturalWidth: this.naturalWidth, naturalHeight: this.naturalHeight }; }
        // The whole stage: the photo area and, when shown, the zoom slider.
        getContainerData() { return { width: this.width, height: this.height + (this.zoomHeight || 0) }; }
        getCropBoxData() {
            return { left: this.selection.x, top: this.selection.y, width: this.selection.width, height: this.selection.height };
        }

        resize() {
            const stage = this.element.parentElement;
            if (!stage || !this.naturalWidth) return;
            const zoomHeight = this.zoomBar?.offsetHeight || 0;
            const width = stage.clientWidth;
            const height = stage.clientHeight - zoomHeight;
            if (!width || !(height > 0)) return;
            if (this.ready && width === this.width && height === this.height && zoomHeight === this.zoomHeight) return;
            // Image readiness can arrive while Back has hidden the stage. Until
            // a first layout exists there are no image coordinates to preserve.
            const selected = this.box ? this.getData() : this.reopened?.data || this.initialData();
            this.adjusting = true;
            try {
                this.width = width;
                this.height = height;
                this.zoomHeight = zoomHeight;
                this.canvas.style.width = '100%';
                this.canvas.style.height = `${height}px`;
                const inset = Math.round(Math.min(24, Math.max(12, Math.min(width, height) * 0.05)));
                const size = Math.max(1, Math.min(width, height) - inset * 2);
                this.box = { left: (width - size) / 2, top: (height - size) / 2, size };
                this.selection.$change(this.box.left, this.box.top, size, size);
                this.minScale = size / Math.min(this.naturalWidth, this.naturalHeight);
                // Zoom reaches a 128px source square, enough for a face in a group
                // photo, and never less than four times the whole-photo zoom.
                this.maxScale = Math.max(this.minScale * 4, size / 128);
                this.setData(selected);
            } finally { this.adjusting = false; }
        }

        disable() {
            this.disabled = true;
            this.canvas.disabled = true;
            if (this.zoomBar) this.zoomBar.inert = true;
            this.clearAdjusting?.();
        }
        enable() {
            this.disabled = false;
            this.canvas.disabled = false;
            if (this.zoomBar) this.zoomBar.inert = false;
        }
        toCanvas(options) {
            lastSaved = this.source && this.box ? { ...this.source, data: this.getData() } : null;
            return this.selection.$toCanvas(options);
        }

        // A reopened crop rises out of the portrait it made, then hands over
        // to the same framing in the window.
        flyIn() {
            const { from, src } = this.reopened || {};
            if (!from || !src || !prefersMotion() || !document.body.animate) return;
            requestAnimationFrame(() => {
                const to = this.windowRect();
                if (this.destroyed || !to) return;
                const ghost = document.createElement('div');
                ghost.className = 'lwc-crop-flight';
                ghost.setAttribute('aria-hidden', 'true');
                ghost.style.backgroundImage = `url("${src}")`;
                Object.assign(ghost.style, {
                    left: `${to.left}px`, top: `${to.top}px`, width: `${to.width}px`, height: `${to.height}px`
                });
                document.body.append(ghost);
                const scale = from.width / to.width;
                const dx = from.left + from.width / 2 - (to.left + to.width / 2);
                const dy = from.top + from.height / 2 - (to.top + to.height / 2);
                try {
                    ghost.animate([
                        { transform: `translate(${dx}px, ${dy}px) scale(${scale})`, opacity: 1 },
                        { transform: 'none', opacity: 1, offset: 0.8 },
                        { transform: 'none', opacity: 0 }
                    ], { duration: 380, easing: 'cubic-bezier(0.2, 0, 0, 1)' }).finished.finally(() => ghost.remove());
                } catch (_) {
                    ghost.remove();
                }
            });
        }
        destroy() {
            this.destroyed = true;
            this.ready = false;
            this.clearAdjusting?.();
            this.ambient?.remove();
            this.zoomBar?.remove();
            if (this.stage) {
                this.stage.removeAttribute('data-lwc-crop-stage');
                delete this.stage.dataset.state;
            }
            this.cropper.destroy();
            if (this.element.cropper === this) delete this.element.cropper;
        }
    };

    // Flies the cropped circle from the crop window into the page portrait,
    // then settles the portrait. Reduced motion or an off-screen target just
    // updates the portrait in place.
    const landings = new WeakMap();
    const adjusters = new WeakMap();

    // The portrait's own crop control: it covers the portrait, shows a small
    // crop mark, and stays only while the portrait still shows that crop.
    function adjustable(target, src, saved) {
        const frame = target.closest('picture') || target;
        let control = adjusters.get(target);
        if (!control) {
            const button = document.createElement('button');
            button.type = 'button';
            button.className = 'lwc-crop-adjust';
            button.setAttribute('aria-label', 'Crop profile picture');
            button.innerHTML = '<span class="lwc-crop-adjust__mark"><i class="fa-solid fa-crop-simple" aria-hidden="true"></i></span>';
            button.hidden = true;
            frame.after(button);
            control = { button, saved: null };
            const place = () => {
                const shown = control.saved && target.isConnected && target.getAttribute('src') === control.saved.src
                    && frame.offsetWidth > 0 && control.saved.input?.isConnected;
                if (!shown) {
                    button.hidden = true;
                    return;
                }
                Object.assign(button.style, {
                    left: `${frame.offsetLeft}px`, top: `${frame.offsetTop}px`,
                    width: `${frame.offsetWidth}px`, height: `${frame.offsetHeight}px`
                });
                button.hidden = false;
            };
            control.place = place;
            new ResizeObserver(place).observe(frame);
            if (frame.parentElement) new ResizeObserver(place).observe(frame.parentElement);
            new MutationObserver(place).observe(target, { attributes: true, attributeFilter: ['src', 'style', 'class'] });
            button.addEventListener('click', event => {
                // The page's own chooser sits under the portrait.
                event.stopPropagation();
                const { input, file, data } = control.saved || {};
                if (!input?.isConnected || !file) return;
                reopening = { file, data, src: control.saved.src, from: frame.getBoundingClientRect() };
                const transfer = new DataTransfer();
                transfer.items.add(file);
                input.files = transfer.files;
                input.dispatchEvent(new Event('change', { bubbles: true }));
            });
            adjusters.set(target, control);
        }
        control.saved = { ...saved, src };
        control.place();
        if (!control.button.hidden) {
            control.button.classList.remove('is-arriving');
            void control.button.offsetWidth;
            control.button.classList.add('is-arriving');
        }
    }

    window.LwcPortraitCropper.land ??= (from, src, target) => {
        if (!target) return;
        landings.get(target)?.(false);
        if (!src) return;
        const saved = lastSaved;
        lastSaved = null;
        if (saved?.file && window.DataTransfer && window.ResizeObserver) {
            try { adjustable(target, src, saved); } catch (_) { /* The portrait stays as saved. */ }
        }
        const reduce = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
        const settle = () => {
            target.classList.remove('lwc-crop-landed');
            void target.offsetWidth;
            target.classList.add('lwc-crop-landed');
            target.addEventListener('animationend', () => target.classList.remove('lwc-crop-landed'), { once: true });
        };
        const to = target.getBoundingClientRect();
        const visible = to.width > 0 && to.height > 0 && to.bottom > 0 && to.top < window.innerHeight
            && to.right > 0 && to.left < window.innerWidth;
        if (reduce) return;
        if (!from || !visible || !document.body.animate) { settle(); return; }
        const ghost = document.createElement('div');
        ghost.className = 'lwc-crop-flight';
        ghost.setAttribute('aria-hidden', 'true');
        ghost.style.backgroundImage = `url("${src}")`;
        Object.assign(ghost.style, {
            left: `${to.left}px`, top: `${to.top}px`, width: `${to.width}px`, height: `${to.height}px`
        });
        document.body.append(ghost);
        const scale = from.width / to.width;
        const dx = from.left + from.width / 2 - (to.left + to.width / 2);
        const dy = from.top + from.height / 2 - (to.top + to.height / 2);
        // A slight arc: the midpoint lifts above the straight path.
        const lift = Math.min(80, Math.hypot(dx, dy) * 0.18);
        const previous = target.style.opacity;
        target.style.opacity = '0';
        let finished = false;
        let flight;
        const finish = (landed = false) => {
            if (finished) return;
            finished = true;
            observer.disconnect();
            flight?.cancel();
            ghost.remove();
            target.style.opacity = previous;
            landings.delete(target);
            if (landed && target.isConnected) settle();
        };
        const observer = new MutationObserver(() => finish(false));
        observer.observe(target, { attributes: true, attributeFilter: ['src', 'srcset'] });
        landings.set(target, finish);
        try {
            flight = ghost.animate([
                { transform: `translate(${dx}px, ${dy}px) scale(${scale})` },
                { transform: `translate(${dx * 0.42}px, ${dy * 0.42 - lift}px) scale(${1 + (scale - 1) * 0.35})`, offset: 0.55 },
                { transform: 'none' }
            ], { duration: 620, easing: 'cubic-bezier(0.45, 0, 0.15, 1)' });
            flight.finished.then(() => finish(true), () => finish(false));
        } catch (_) {
            // Optional motion must never turn a saved portrait into an error.
            finish(false);
        }
    };
})();
