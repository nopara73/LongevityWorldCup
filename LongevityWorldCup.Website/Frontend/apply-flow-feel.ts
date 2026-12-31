// How the inside of the athlete application moves. apply-flow-feel.css owns the
// look of every state; this classic script only animates the changes CSS cannot
// describe on its own:
// - a shorter stage releases the card's extra space and the supporting copy arrives in a
//   short stagger from the side the athlete is travelling toward;
// - field errors open and close their space instead of shoving the form;
// - files can be dropped on the photo and proof stages;
// - a freshly cropped portrait is revealed in the banner;
// - on arrival, the meter's camera and lab stops still ahead ring out once.
//
// Nothing here delays input or the DOM change itself, and reduced motion keeps
// every animation off (drag and drop still works).

interface LwcApplyFeelApi {
    readonly decodeBanner: (image: HTMLImageElement, reveal: () => void) => void;
    readonly pulseUpload: (section: HTMLElement) => void;
    readonly callKitStops: () => void;
    readonly bindProofHistory: (current: () => number, move: (stage: number) => void, stages?: number[]) => void;
    readonly beginStage: (previousStage: number, stage: number) => () => void;
}

interface Window {
    LwcApplyFeel: LwcApplyFeelApi;
}

declare const applicationProfilePending: boolean;

(() => {
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    const moving = (): boolean => !reduced.matches;
    const enter = "cubic-bezier(0, 0, 0, 1)";
    const standard = "cubic-bezier(0.2, 0, 0, 1)";
    const running = new WeakMap<Element, Animation>();
    const animations = new Set<Animation>();
    const stageAnimations = new Set<Animation>();
    window.matchMedia(reduced.media).addEventListener('change', event => {
        if (event.matches) for (const animation of animations) animation.cancel();
    });

    function play(element: Element, keyframes: Keyframe[], options: KeyframeAnimationOptions): Animation | null {
        if (!moving() || typeof element.animate !== "function") return null;
        running.get(element)?.cancel();
        const animation = element.animate(keyframes, options);
        running.set(element, animation);
        animations.add(animation);
        const forget = (): void => {
            animations.delete(animation);
            stageAnimations.delete(animation);
            if (running.get(element) === animation) running.delete(element);
        };
        animation.addEventListener("finish", forget);
        animation.addEventListener("cancel", forget);
        return animation;
    }

    // 1) Stage changes ------------------------------------------------------------

    function visibleFieldParts(form: Element): HTMLElement[] {
        const parts: HTMLElement[] = [];
        for (const fieldset of Array.from(form.querySelectorAll<HTMLElement>(":scope > fieldset"))) {
            if (fieldset.style.display === "none" || fieldset.offsetParent === null) continue;
            const rows = fieldset.querySelectorAll<HTMLElement>(
                ":scope > label, :scope > input, :scope > select, :scope > textarea, :scope > p, :scope > ol,"
                + " :scope > .autocomplete-container, :scope > .convergence-application-copy, :scope > .char-counter,"
                + " :scope > div:not([style*='none']) > *, :scope > #proofImageContainer, :scope > #biomarker-checklist");
            for (const row of Array.from(rows)) {
                // Fields and upload controls must stay visible and stationary from
                // the first frame, including when keyboard focus travels to them.
                if (row.offsetParent !== null && row.getClientRects().length
                    && !row.matches('input, select, textarea, button, label')
                    && !row.querySelector('input, select, textarea, button')) parts.push(row);
            }
        }
        return parts.slice(0, 12);
    }

    function beginStage(previousStage: number, stage: number): () => void {
        const card = document.querySelector<HTMLElement>(".convergence-stage-layout");
        const before = card?.getBoundingClientRect().height || 0;
        for (const animation of stageAnimations) animation.cancel();
        if (!card || !previousStage || previousStage === stage || !moving()) return () => {};
        const forward = stage > previousStage;
        card.dataset.applyTravel = forward ? "forward" : "back";

        return () => {
            const after = card.getBoundingClientRect().height;
            // Release surplus space on shorter steps. New or reflowing content needs
            // its full scroll range immediately, including on rotation during the transition.
            if (before - after > 2) {
                const animation = play(card, [
                    { minHeight: `${before}px` },
                    { minHeight: `${after}px` }
                ], { duration: 280, easing: standard });
                if (animation) stageAnimations.add(animation);
            }

            const inputForm = document.getElementById("inputForm");
            if (!inputForm) return;
            const shift = forward ? 18 : -18;
            visibleFieldParts(inputForm).forEach((part, index) => {
                const animation = play(part, [
                    { opacity: 0, translate: `${shift}px 0` },
                    { opacity: 1, translate: "0 0" }
                ], { duration: 240, delay: 50 + index * 28, easing: enter, fill: "backwards" });
                if (animation) stageAnimations.add(animation);
            });
        };
    }

    function decodeBanner(image: HTMLImageElement, reveal: () => void): void {
        // Start cached banners straight away. Firefox can decode the old picture
        // while the new one is pending, so also check completion and stage ownership.
        const decoded = async (): Promise<void> => {
            try { await image.decode(); } catch { return; }
            if (image.onload === decoded && image.complete && image.naturalWidth) reveal();
        };
        image.onload = decoded;
        void decoded();
    }

    // Keep proof and portrait files in the same document when the browser's
    // Back button is used. Never replay a stage from an earlier application.
    function bindProofHistory(current: () => number, move: (stage: number) => void, stages = [4, 5, 6, 7]): void {
        // A restored application still owns the adjacent photo and proof entries.
        const id = stages.includes(current()) && history.state?.stage === current() && history.state?.application
            ? history.state.application : performance.timeOrigin;
        const next = document.getElementById('nextButton') as HTMLButtonElement;
        next.addEventListener('click', () => {
            const stage = current();
            const index = stages.indexOf(stage);
            if (index < 0 || index >= stages.length - 1 || next.disabled) return;
            history.replaceState({ ...history.state, application: id, stage }, '');
            history.pushState({ ...history.state, stage: stages[index + 1] }, '');
        }, true);
        document.getElementById('backButton')?.addEventListener('click', event => {
            if (stages.indexOf(current()) <= 0 || history.state?.application !== id || history.state.stage !== current()) return;
            event.stopImmediatePropagation();
            history.back();
        }, true);
        window.addEventListener('popstate', event => {
            if (event.state?.application !== id || !stages.includes(current())) return;
            const stage = event.state.stage;
            if (stage > current() && (stage !== stages[stages.indexOf(current()) + 1] || next.disabled)) return;
            if (stages.includes(stage) && stage !== current()) move(stage);
        });
    }

    window.LwcApplyFeel = { beginStage, bindProofHistory, callKitStops, decodeBanner, pulseUpload };

    // 2) Field errors open their space -----------------------------------------------

    const errorHeights = new WeakMap<HTMLElement, number>();
    const errorSpacers = new WeakMap<HTMLElement, HTMLElement>();

    function watchErrors(root: ParentNode): void {
        const errors = Array.from(root.querySelectorAll<HTMLElement>(".error-message"));
        if (!errors.length) return;
        const observer = new MutationObserver(records => {
            const seen = new Set<HTMLElement>();
            for (const record of records) {
                const target = (record.target instanceof HTMLElement ? record.target : record.target.parentElement)?.closest<HTMLElement>(".error-message");
                if (target && !seen.has(target)) seen.add(target);
            }
            seen.forEach(changed);
        });
        for (const error of errors) {
            observer.observe(error, { childList: true, characterData: true, subtree: true });
            if (error.textContent?.trim()) errorHeights.set(error, error.offsetHeight);
        }
    }

    function changed(error: HTMLElement): void {
        running.get(error)?.cancel();
        errorSpacers.get(error)?.remove();
        errorSpacers.delete(error);
        const hasText = Boolean(error.textContent?.trim());
        const previous = errorHeights.get(error) || 0;
        if (hasText) {
            const height = error.offsetHeight;
            errorHeights.set(error, height);
            if (!previous && height) {
                play(error, [
                    { translate: "0 -2px" },
                    { translate: "0 0" }
                ], { duration: 200, easing: enter });
                const field = error.previousElementSibling instanceof HTMLElement
                    && error.previousElementSibling.matches("input, select, textarea")
                    ? error.previousElementSibling
                    : error.parentElement?.querySelector<HTMLElement>("input, select, textarea");
                if (field) {
                    play(field, [
                        { translate: "0 0" }, { translate: "-3px 0" }, { translate: "3px 0" },
                        { translate: "-2px 0" }, { translate: "0 0" }
                    ], { duration: 260, easing: "ease-out" });
                }
            }
            return;
        }
        errorHeights.delete(error);
        if (!previous || !moving() || !error.parentElement) return;
        // The message is already gone; a spacer of its height closes gently instead.
        const spacer = document.createElement("span");
        spacer.className = "apply-error-spacer";
        spacer.setAttribute("aria-hidden", "true");
        error.after(spacer);
        errorSpacers.set(error, spacer);
        const animation = play(spacer, [{ height: `${previous}px` }, { height: "0px" }], { duration: 180, easing: "cubic-bezier(0.3, 0, 1, 1)" });
        if (!animation) { spacer.remove(); return; }
        const remove = (): void => spacer.remove();
        animation.addEventListener("finish", remove);
        animation.addEventListener("cancel", remove);
    }

    // 3) Drop files on the photo and proof stages -------------------------------------

    function hasFiles(event: DragEvent): boolean {
        return Array.from(event.dataTransfer?.types || []).includes("Files");
    }

    function dropTarget(): { section: HTMLElement; input: HTMLInputElement; single: boolean } | null {
        const stage = document.body.dataset.convergenceStage;
        if (stage === "4") {
            if (typeof applicationProfilePending !== 'undefined' && applicationProfilePending) return null;
            const section = document.getElementById("profileUploadSection");
            const input = document.getElementById("profilePicInput") as HTMLInputElement | null;
            const button = document.getElementById("uploadButton") as HTMLButtonElement | null;
            if (!section || !input || input.disabled || button?.disabled) return null;
            return { section, input, single: true };
        }
        if (stage === "5") {
            const section = document.getElementById("proofUploadSection");
            const input = document.getElementById("proofPicInput") as HTMLInputElement | null;
            const button = document.getElementById("uploadProofButton") as HTMLButtonElement | null;
            if (!section || !input || input.disabled || button?.disabled) return null;
            return { section, input, single: false };
        }
        return null;
    }

    function setupDrop(): void {
        const card = document.querySelector<HTMLElement>(".convergence-stage-layout");
        if (!card) return;
        let depth = 0;
        let armed: HTMLElement | null = null;
        const disarm = (): void => {
            depth = 0;
            armed?.classList.remove("apply-drop-armed", "apply-drop-over");
            armed = null;
        };

        window.addEventListener("dragenter", event => {
            if (!hasFiles(event)) return;
            depth++;
            const target = dropTarget();
            if (!target) return;
            if (armed !== target.section) {
                armed?.classList.remove("apply-drop-armed", "apply-drop-over");
                armed = target.section;
                armed.classList.add("apply-drop-armed");
            }
        });
        window.addEventListener("dragleave", event => {
            if (!hasFiles(event)) return;
            depth = Math.max(0, depth - 1);
            if (!depth || !event.relatedTarget) disarm();
        });
        window.addEventListener("dragover", event => {
            if (!hasFiles(event)) return;
            // A misplaced or busy-state drop must not navigate away with a draft.
            event.preventDefault();
            if (!dropTarget()) disarm();
            if (!armed) { if (event.dataTransfer) event.dataTransfer.dropEffect = 'none'; return; }
            const over = event.target instanceof Node && card.contains(event.target);
            armed.classList.toggle("apply-drop-over", over);
            if (over) {
                event.preventDefault();
                if (event.dataTransfer) event.dataTransfer.dropEffect = "copy";
            }
        });
        window.addEventListener("drop", event => {
            if (!hasFiles(event)) return;
            event.preventDefault();
            const target = armed ? dropTarget() : null;
            const inside = event.target instanceof Node && card.contains(event.target);
            disarm();
            if (!target || !inside || !event.dataTransfer?.files.length) return;
            event.preventDefault();
            deliver(target, Array.from(event.dataTransfer.files));
        });
        window.addEventListener("dragend", disarm);
        // Proof pages have their own queue. A portrait goes straight to the cropper.
        window.addEventListener("paste", event => {
            if (document.body.dataset.convergenceStage !== "4") return;
            const file = window.pastedUploadFiles?.(event)?.[0];
            if (!file) return;
            const target = dropTarget();
            if (!target?.single) return;
            event.preventDefault();
            deliver(target, [file]);
        });
    }

    function deliver(target: { section: HTMLElement; input: HTMLInputElement; single: boolean }, files: File[]): void {
        const transfer = new DataTransfer();
        for (const file of target.single ? files.slice(0, 1) : files) transfer.items.add(file);
        target.input.files = transfer.files;
        target.input.dispatchEvent(new Event("change", { bubbles: true }));
        pulseUpload(target.section);
    }

    function pulseUpload(section: HTMLElement): void {
        play(section, [{ scale: "1" }, { scale: "0.985" }, { scale: "1" }], { duration: 260, easing: standard });
    }

    // 4) Portrait reveal ----------------------------------------------------------------

    function watchPortrait(): void {
        let stage = document.body.dataset.convergenceStage;
        let hasPortrait = document.body.classList.contains("convergence-has-portrait");
        new MutationObserver(() => {
            const nextStage = document.body.dataset.convergenceStage;
            const nextPortrait = document.body.classList.contains("convergence-has-portrait");
            const arrived = nextStage === stage && nextPortrait && !hasPortrait;
            stage = nextStage;
            hasPortrait = nextPortrait;
            if (!arrived || !moving()) return;
            const visual = document.querySelector<HTMLElement>(".convergence-visual");
            if (!visual) return;
            visual.classList.remove("apply-portrait-arriving");
            void visual.offsetWidth;
            visual.classList.add("apply-portrait-arriving");
            window.setTimeout(() => visual.classList.remove("apply-portrait-arriving"), 900);
        }).observe(document.body, { attributes: true, attributeFilter: ["class", "data-convergence-stage"] });
    }

    // 5) The stops ahead call once --------------------------------------------------

    function callKitStops(): void {
        const meter = document.getElementById("subProgressContainerItem");
        if (!meter?.querySelector("[data-kit]") || !moving()) return;
        meter.classList.add("is-kit-call");
        window.setTimeout(() => meter.classList.remove("is-kit-call"), 2400);
    }

    function start(): void {
        const form = document.getElementById("inputForm");
        if (form) watchErrors(form);
        if (document.querySelector(".convergence-stage-layout")) {
            setupDrop();
            watchPortrait();
        }
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start, { once: true });
    else start();
})();
