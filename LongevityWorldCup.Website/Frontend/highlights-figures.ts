// What a row of the Highlights page draws beside its sentence (highlights-page.css owns the look):
// - a place in a top ten is a flight of ten steps, lit along the climb to where the athlete stands;
// - a lower biological age is a bar as long as the years gained, on one scale for the whole feed;
// - a newcomer arrives under their flag.
//
// Every figure is drawn in full from the start. One that is news to this reader plays its moment
// as it comes into view, and a mouse on its row plays it again.

(() => {
    const STEPS = 10;
    const EASE = "cubic-bezier(0.2, 0, 0, 1)";
    const POP = "cubic-bezier(0.3, 1.4, 0.5, 1)";
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");

    // `start` is the place the climb began at, anything past the last step for one that began
    // outside the top ten, and null where the feed does not know it.
    function ladder(place: number, start: number | null): string {
        if (!Number.isInteger(place) || place < 1 || place > STEPS) return "";
        let steps = "";
        for (let step = STEPS; step >= 1; step--) {
            const state = step === place ? "now" : step < place ? "above" : start !== null && step <= start ? "climbed" : "below";
            steps += `<i data-step="${state}"></i>`;
        }
        return `<span class="event-ladder"${place <= 3 ? ` data-place="${place}"` : ""} aria-hidden="true">${steps}</span>`;
    }

    function gain(years: number, longest: number): string {
        if (!(years > 0) || !(longest >= years)) return "";
        return `<span class="event-gain" style="--gain:${(years / longest).toFixed(4)}" aria-hidden="true"><i></i><b></b></span>`;
    }

    function flag(value: unknown): string {
        const icon = window.LwcFlags?.renderFlagIcon(value) ?? "";
        return icon ? `<span class="event-flag" aria-hidden="true">${icon}</span>` : "";
    }

    const running = new Map<Element, Animation[]>();

    function play(figure: Element): void {
        if (reduced.matches || document.hidden || running.has(figure) || typeof figure.animate !== "function") return;
        const animations: Animation[] = [];
        const move = (target: Element | null, frames: Keyframe[], options: KeyframeAnimationOptions): void => {
            if (target) animations.push(target.animate(frames, { fill: "backwards", easing: EASE, ...options }));
        };
        const climb = [...figure.querySelectorAll('.event-ladder [data-step="climbed"]')];
        climb.forEach((step, index) => {
            move(step, [{ transform: "scaleY(.35)", opacity: .25 }, { transform: "none", opacity: 1 }], { duration: 200, delay: index * 36 });
        });
        move(figure.querySelector('.event-ladder [data-step="now"]'), [{ transform: "scaleY(.2)" }, { transform: "none" }],
            { duration: 300, delay: climb.length * 36, easing: POP });
        const bar = figure.querySelector<HTMLElement>(".event-gain > i");
        if (bar) {
            move(bar, [{ transform: "scaleX(0)" }, { transform: "none" }], { duration: 420 });
            move(bar.nextElementSibling, [{ transform: `translateX(${bar.offsetWidth}px)` }, { transform: "none" }], { duration: 420 });
        }
        move(figure.querySelector(".event-flag > *"), [{ transform: "translateY(60%)", opacity: 0 }, { transform: "none", opacity: 1 }], { duration: 260, easing: POP });
        if (!animations.length) return;
        running.set(figure, animations);
        void Promise.allSettled(animations.map(animation => animation.finished)).then(() => running.delete(figure));
    }

    reduced.addEventListener("change", () => {
        if (reduced.matches) running.forEach(animations => animations.forEach(animation => animation.cancel()));
    });

    function meet(figure: Element): void {
        figure.setAttribute("data-seen", "");
        if (figure.closest("[data-news]")) play(figure);
    }

    const observer = typeof IntersectionObserver === "function" ? new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            observer?.unobserve(entry.target);
            meet(entry.target);
        }
    }) : null;

    function watch(rows: Iterable<Element>): void {
        for (const row of rows) {
            const figure = row.querySelector(".event-figure:not([data-seen])");
            if (!figure) continue;
            if (observer) observer.observe(figure);
            else figure.setAttribute("data-seen", "");
        }
    }

    document.addEventListener("pointerover", event => {
        if (event.pointerType !== "mouse" || !(event.target instanceof Element)) return;
        const row = event.target.closest(".event-board-page tr.main-row");
        if (!row || (event.relatedTarget instanceof Node && row.contains(event.relatedTarget))) return;
        const figure = row.querySelector(".event-figure");
        if (figure) play(figure);
    });

    window.highlightsFigures = { ladder, gain, flag, watch };
})();
