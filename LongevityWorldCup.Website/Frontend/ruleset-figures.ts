// The Ruleset's drawn diagrams (ruleset-figures.css owns the look).
//
// - A biomarker in the list and its leaf in the diagram light each other up.
// - Each diagram plays one short moment when it is first reached: the contenders close in,
//   the money rolls along its line, the camera focuses. Nothing is ever hidden for it, it
//   plays once per browser, and not at all with reduced motion.

(() => {
    const figures = Array.from(document.querySelectorAll<HTMLElement>(".ruleset-figure"));
    if (!figures.length) return;

    // The list and the diagram name the same biomarkers in a different order.
    for (const figure of figures) {
        const leaves = Array.from(figure.querySelectorAll<HTMLElement>(".rf-leaf[data-term]"));
        const terms = Array.from(figure.parentElement?.querySelectorAll<HTMLElement>(".ruleset-term-list li") ?? []);
        for (const leaf of leaves) {
            const term = terms[Number(leaf.dataset.term)];
            if (!term) continue;
            for (const part of [leaf, term]) {
                part.addEventListener("pointerenter", event => {
                    if (event.pointerType === "touch") return;
                    leaf.classList.add("is-lit");
                    term.classList.add("is-lit");
                });
                part.addEventListener("pointerleave", () => {
                    leaf.classList.remove("is-lit");
                    term.classList.remove("is-lit");
                });
            }
        }
    }

    const SEEN_KEY = "lwc-ruleset-figures-seen";
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    if (reduced.matches || !("IntersectionObserver" in window) || typeof Element.prototype.animate !== "function") return;

    let seen: string[] = [];
    try {
        const stored: unknown = JSON.parse(localStorage.getItem(SEEN_KEY) ?? "[]");
        if (Array.isArray(stored)) seen = stored.filter((item): item is string => typeof item === "string");
    } catch { /* Without storage the moments play once per visit. */ }

    const EASE = "cubic-bezier(0.2, 0, 0, 1)";
    const POP = "cubic-bezier(0.3, 1.4, 0.5, 1)";
    const running = new Set<Animation>();
    const play = (target: Element | null, frames: Keyframe[], options: KeyframeAnimationOptions): void => {
        if (!target) return;
        const animation = target.animate(frames, { fill: "backwards", ...options });
        running.add(animation);
        void animation.finished.catch(() => undefined).finally(() => running.delete(animation));
    };
    reduced.addEventListener("change", () => {
        if (!reduced.matches) return;
        observer.disconnect();
        running.forEach(animation => animation.cancel());
    });

    const moments: Record<string, (figure: HTMLElement) => void> = {
        duel(figure) {
            play(figure.querySelector(".rf-side--start .rf-medal"), [{ transform: "translateX(-2.5rem)" }, { transform: "none" }], { duration: 320, easing: EASE });
            play(figure.querySelector(".rf-side--end .rf-medal"), [{ transform: "translateX(2.5rem)" }, { transform: "none" }], { duration: 320, easing: EASE });
            play(figure.querySelector(".rf-versus"), [{ transform: "scale(0.6) rotate(-14deg)" }, { transform: "none" }], { duration: 300, delay: 200, easing: POP });
        },
        money: rollAlong,
        steps: rollAlong,
        map(figure) {
            figure.querySelectorAll(".rf-chip").forEach((chip, index) =>
                play(chip, [{ transform: "scale(0.86)" }, { transform: "none" }], { duration: 260, delay: index * 45, easing: POP }));
        },
        flow(figure) {
            figure.querySelectorAll(".rf-node").forEach((node, index) =>
                play(node, [{ transform: "none" }, { transform: "scale(1.08)" }, { transform: "none" }], { duration: 300, delay: index * 130, easing: EASE }));
        },
        portrait(figure) {
            play(figure.querySelector(".rf-force--start"), [{ transform: "translateX(-1rem)" }, { transform: "none" }], { duration: 320, easing: EASE });
            play(figure.querySelector(".rf-force--end"), [{ transform: "translateX(1rem)" }, { transform: "none" }], { duration: 320, easing: EASE });
            play(figure.querySelector(".rf-frame"), [{ transform: "scale(1.18)" }, { transform: "scale(0.97)", offset: 0.7 }, { transform: "none" }], { duration: 420, delay: 160, easing: EASE });
        }
    };

    /** A token rolls down the line and every coin hops as it passes. */
    function rollAlong(figure: HTMLElement): void {
        const axis = figure.querySelector<HTMLElement>(".rf-axis");
        const coins = Array.from(figure.querySelectorAll<HTMLElement>(".rf-coin"));
        if (!axis || !coins.length) return;
        const box = axis.getBoundingClientRect();
        const upright = box.height > box.width;
        const length = upright ? box.height : box.width;
        if (!length) return;
        const duration = 420 + coins.length * 190;
        // Measure every stop before inserting the token or starting any coin animation.
        const stops = coins.map(coin => {
            const place = coin.getBoundingClientRect();
            const distance = upright ? place.top + place.height / 2 - box.top : place.left + place.width / 2 - box.left;
            return { coin, delay: Math.max(0, distance / length * duration - 90) };
        });
        const token = document.createElement("span");
        token.className = "rf-token";
        axis.append(token);
        const travel = token.animate(
            [{ transform: "none" }, { transform: upright ? `translateY(${length}px)` : `translateX(${length}px)` }],
            { duration, easing: "linear" });
        running.add(travel);
        void travel.finished.catch(() => undefined).finally(() => { running.delete(travel); token.remove(); });
        for (const { coin, delay } of stops) {
            play(coin, [{ transform: "none" }, { transform: upright ? "translateX(5px) scale(1.06)" : "translateY(-7px) scale(1.06)" }, { transform: "none" }],
                { duration: 300, delay, easing: EASE });
        }
    }

    const nameOf = (figure: HTMLElement): string => `${/ruleset-figure--(\w+)/.exec(figure.className)?.[1] ?? ""}-${figures.indexOf(figure)}`;
    const observer = new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            observer.unobserve(entry.target);
            const figure = entry.target.closest<HTMLElement>(".ruleset-figure");
            if (!figure) continue;
            const name = nameOf(figure);
            if (seen.includes(name)) continue;
            seen.push(name);
            try { localStorage.setItem(SEEN_KEY, JSON.stringify(seen)); } catch { /* See above. */ }
            moments[name.split("-")[0] ?? ""]?.(figure);
        }
    }, { threshold: 0.5 });
    for (const figure of figures) {
        if (seen.includes(nameOf(figure))) continue;
        // The entire diagram can be taller than two viewports at large text sizes.
        const firstMark = figure.querySelector(".rf-medal, .rf-coin, .rf-hub, .rf-node, .rf-frame");
        observer.observe(firstMark ?? figure);
    }
})();
