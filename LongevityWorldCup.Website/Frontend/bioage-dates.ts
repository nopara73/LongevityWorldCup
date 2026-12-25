// Calculator date step (pheno and Bortz): the feel layer.
//
// bioage-dates.css owns how the step looks; this classic script decides when:
// - A single accent bar glides under the Year | Month | Day strip to the
//   field in hand.
// - A field that changes answers with a short pulse.
// - The blood draw card shows the chosen date as a small calendar page that
//   flips when the date changes (an echo of the value, aria-hidden).
// - Continue arms (one arrow nudge) when the calculator accepts both dates.
// The shared date sheet supplies the completion pips and privacy feedback.
//
// Nothing here changes wording, validation or navigation.

interface LwcBioageDatesApi {
    readonly refresh: () => void;
}

interface Window {
    LwcBioageDates?: LwcBioageDatesApi;
}

(() => {
    if (window.LwcBioageDates) return;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");

    function start(): void {
        // Returning athletes enter biomarkers directly; their date field moves
        // into that step and keeps its existing compact presentation.
        const form = document.querySelector<HTMLFormElement>("#phenoAgeForm, #bortzAgeForm");
        const page = form?.querySelector<HTMLElement>(".bioage-cal");
        if (window.LwcBioageFlow.isUpdateMode()) {
            form?.removeAttribute("data-bioage-dates");
            page?.remove();
            return;
        }
        const step = form?.querySelector<HTMLElement>("#lwc-step-1");
        const dob = step?.querySelector<HTMLFieldSetElement>("#dobFieldset");
        const year = document.getElementById("dob-year") as HTMLSelectElement | null;
        const month = document.getElementById("dob-month") as HTMLSelectElement | null;
        const day = document.getElementById("dob-day") as HTMLSelectElement | null;
        const draw = document.getElementById("blood-draw-date") as HTMLInputElement | null;
        const drawSet = draw?.closest("fieldset") as HTMLFieldSetElement | null;
        const next = document.getElementById("lwcToStep2Btn");
        if (!form || !step || !dob || !year || !month || !day || !draw || !drawSet || !page) return;

        // ------------------------------------------------ glide under the strip
        const glide = document.createElement("span");
        glide.className = "bioage-date-glide";
        glide.setAttribute("aria-hidden", "true");
        dob.appendChild(glide);
        const selects = [year, month, day];
        let current: HTMLElement | null = null;
        function place(target: HTMLElement | null, instant = false): void {
            current = target;
            if (!target) { dob!.classList.remove("has-glide"); return; }
            const fr = dob!.getBoundingClientRect();
            const tr = target.getBoundingClientRect();
            if (instant || reduced.matches) glide.style.transition = "none";
            glide.style.setProperty("--glide-x", `${tr.left - fr.left}px`);
            glide.style.setProperty("--glide-y", `${tr.bottom - fr.top - 3}px`);
            glide.style.setProperty("--glide-w", `${tr.width}px`);
            if (!dob!.classList.contains("has-glide")) {
                glide.style.transition = "none";
                dob!.classList.add("has-glide");
            }
            void glide.offsetWidth;
            glide.style.transition = "";
        }
        selects.forEach(select => {
            select.addEventListener("focus", () => place(select));
            select.addEventListener("pointerenter", () => { if (!dob!.contains(document.activeElement)) place(select); });
        });
        dob.addEventListener("pointerleave", () => { if (!dob.contains(document.activeElement)) place(null); });
        dob.addEventListener("focusout", () => requestAnimationFrame(() => { if (!dob.contains(document.activeElement)) place(null); }));
        new ResizeObserver(() => { if (current) place(current, true); }).observe(dob);

        // ------------------------------------------------ change pulse
        function pulse(el: HTMLElement): void {
            el.classList.remove("is-ticked");
            void el.offsetWidth;
            el.classList.add("is-ticked");
            window.setTimeout(() => el.classList.remove("is-ticked"), 520);
        }

        // ------------------------------------------------ calendar page
        page.innerHTML = '<span class="bioage-cal-ring"></span><span class="bioage-cal-month"></span><span class="bioage-cal-day"></span>';
        const monthFmt = new Intl.DateTimeFormat(document.documentElement.lang || undefined, { month: "short", timeZone: "UTC" });
        let shown: string | null = null;
        let flip: Animation | null = null;
        const paintCalendar = (animate: boolean): void => {
            const value = draw!.value;
            // A date input represents a calendar day, independent of local DST.
            const date = draw!.valueAsDate;
            const valid = !!date;
            page.classList.toggle("is-empty", !valid);
            const key = valid ? value : "";
            if (key === shown && animate) return;
            if (flip) { flip.onfinish = null; flip.cancel(); flip = null; }
            shown = key;
            const m = page.querySelector<HTMLElement>(".bioage-cal-month")!;
            const d = page.querySelector<HTMLElement>(".bioage-cal-day")!;
            const apply = (): void => {
                m.textContent = valid ? monthFmt.format(date!) : "";
                d.textContent = valid ? String(date!.getUTCDate()) : "";
            };
            if (!animate || reduced.matches || !valid) { apply(); return; }
            const out = flip = page.animate([{ transform: "perspective(400px) rotateX(0)" }, { transform: "perspective(400px) rotateX(-88deg)" }], { duration: 130, easing: "cubic-bezier(.3,0,1,1)", fill: "forwards" });
            out.onfinish = () => {
                apply();
                flip = page.animate([{ transform: "perspective(400px) rotateX(88deg)" }, { transform: "perspective(400px) rotateX(0)" }], { duration: 260, easing: "cubic-bezier(.34,1.4,.64,1)" });
                // Hold the folded page until its replacement animation exists,
                // then release the retained effect so later clears stay flat.
                out.cancel();
                flip.onfinish = () => { flip = null; };
            };
        };

        // ------------------------------------------------ completion pips + arming
        let armed = false;
        function sync(animate: boolean): void {
            const dobDone = !!year!.value && year!.validity.valid;
            const drawDone = !!draw!.value && draw!.validity.valid;
            dob!.classList.toggle("is-complete", dobDone);
            drawSet!.classList.toggle("is-complete", drawDone);
            const ready = window.LwcBioageFlow.hasValidDates(form!);
            if (next) {
                next.classList.toggle("is-armed", ready);
                if (!ready || reduced.matches) next.classList.remove("is-arming");
                if (ready && !armed && animate && !reduced.matches) {
                    next.classList.remove("is-arming");
                    void next.offsetWidth;
                    next.classList.add("is-arming");
                    window.setTimeout(() => next.classList.remove("is-arming"), 700);
                }
            }
            armed = ready;
            paintCalendar(animate);
        }

        // Bubble after the calculators have clamped days and applied minor privacy.
        form.addEventListener("change", event => {
            const control = event.target;
            if (!(control instanceof HTMLElement) || ![...selects, draw].includes(control as HTMLInputElement)) return;
            pulse(control);
            sync(true);
            if (current) place(current, true);
        });
        draw.addEventListener("input", () => sync(true));

        window.LwcBioageDates = { refresh: () => sync(false) };
        window.addEventListener("pageshow", () => sync(false));
        reduced.addEventListener("change", () => sync(false));
        sync(false);
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start, { once: true });
    else start();
})();

// Season close comes in mid-January, after the calendar has turned. In that
// window, and for a season draw sent after close, the Bortz draw date and its
// hypothetical rank wear the season's own badge: whole when the draw counts
// for the season, struck through when it no longer can. The normal season
// shows nothing new.
(() => {
    type SeasonState = "counts" | "misses" | null;

    function start(): void {
        const draw = document.querySelector<HTMLInputElement>("#bortzAgeForm #blood-draw-date");
        const control = draw?.closest<HTMLElement>(".blood-draw-date-control");
        const meta = document.querySelector<HTMLMetaElement>('meta[name="lwc-season"]');
        const season = Number(meta?.content);
        const closesAt = Date.parse(meta?.dataset.closesAt ?? "");
        if (!draw || !control || !Number.isInteger(season) || !Number.isFinite(closesAt)) return;
        const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
        const tag = `LWC${String(season).slice(-2)}`;

        // The site's season finish badge and tag; the words are the ones its
        // badges and the season wording already use.
        const label: Record<"counts" | "misses", string> = {
            counts: `${season} Longevity World Cup`,
            misses: `Check that the draw was in ${season}.`
        };
        function stateFor(value: string): SeasonState {
            const match = /^(\d{4})-\d{2}-\d{2}$/.exec(value);
            if (!match) return null;
            const year = Number(match[1]);
            if (Date.now() >= closesAt) return year === season ? "misses" : null;
            if (new Date().getFullYear() <= season) return null;
            return year === season ? "counts" : "misses";
        }
        function make(place: string): HTMLElement {
            const stamp = document.createElement("span");
            stamp.className = `season-stamp season-stamp--${place}`;
            stamp.setAttribute("role", "img");
            stamp.hidden = true;
            stamp.innerHTML = '<span class="badge-class badge-family-rank season-stamp-badge"><i class="fa fa-ranking-star" aria-hidden="true"></i></span>'
                + `<span class="season-stamp-tag" aria-hidden="true">${tag}</span>`;
            return stamp;
        }
        function paint(stamp: HTMLElement, state: SeasonState, animate: boolean): void {
            const was = stamp.hidden ? null : stamp.dataset.state ?? null;
            stamp.hidden = !state;
            if (!state) { delete stamp.dataset.state; stamp.removeAttribute("aria-label"); return; }
            stamp.dataset.state = state;
            stamp.setAttribute("aria-label", label[state]);
            if (was === state) return;
            stamp.classList.remove("is-stamping");
            if (!animate || reduced.matches) return;
            void stamp.offsetWidth;
            stamp.classList.add("is-stamping");
            window.setTimeout(() => stamp.classList.remove("is-stamping"), 520);
        }

        const field = make("field");
        control.append(field);
        // Beside the value when both fit; under the field otherwise (narrow
        // phones, large text). The sample is the date as the field shows it.
        const sample = new Intl.DateTimeFormat(undefined, { year: "numeric", month: "2-digit", day: "2-digit" }).format(new Date(season, 11, 30));
        const measure = document.createElement("canvas").getContext("2d");
        function fit(): void {
            if (field.hidden || !measure) return;
            const style = getComputedStyle(draw!);
            const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
            measure.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
            const room = draw!.clientWidth - parseFloat(style.paddingLeft) - measure.measureText(sample).width - 3.1 * rem;
            field.classList.toggle("is-below", field.offsetWidth > room);
        }
        new ResizeObserver(fit).observe(control);
        const rankTarget = document.getElementById("bortzAgeRankPreview");
        const rank = make("rank");
        function sync(animate: boolean): void {
            const state = stateFor(draw!.value);
            paint(field, state, animate);
            fit();
            const summary = rankTarget?.querySelector<HTMLElement>(".bioage-rank-summary");
            if (!summary) return;
            const copy = summary.querySelector<HTMLElement>(".bioage-rank-copy") ?? summary;
            if (rank.parentElement !== copy) { copy.append(rank); rank.hidden = true; }
            paint(rank, state, animate);
            summary.classList.toggle("season-stamp-off", state === "misses");
        }

        draw.addEventListener("input", () => sync(true));
        draw.addEventListener("change", () => sync(true));
        // The calculators relabel the field ("Today") whenever they set or
        // restore its value, including values set without an input event.
        const relative = control.querySelector(".blood-draw-relative-label");
        if (relative) new MutationObserver(() => sync(false)).observe(relative, { childList: true, characterData: true, subtree: true });
        if (rankTarget) new MutationObserver(() => sync(true)).observe(rankTarget, { childList: true });
        window.addEventListener("pageshow", () => sync(false));
        document.addEventListener("visibilitychange", () => { if (!document.hidden) sync(false); });
        // A page left open across New Year or the close turns with them.
        const turns = [new Date(season + 1, 0, 1).getTime(), closesAt].map(at => at - Date.now()).filter(wait => wait > 0 && wait < 2 ** 31 - 1);
        turns.forEach(wait => window.setTimeout(() => sync(true), wait + 1000));
        sync(false);
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start, { once: true });
    else start();
})();
