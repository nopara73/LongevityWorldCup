// Shared charts and numbers: one look and one feel for every chart, bar,
// sparkline and figure on the site.
//
// - Chart.js charts get one theme (type, grid, tooltip shape), a crosshair
//   that follows the tooltip as it glides between points, a halo on the
//   point being read, a draw-in when the chart scrolls into view, and quiet
//   single-point and empty states. This works through a global Chart.js
//   plugin, so existing charts adopt it without being edited. On a scatter
//   whose subject is one athlete, only that athlete's dated trail draws in.
// - `readout()` docks a chart's tooltip text over a host element (a legend
//   line), so reading a point by hover or touch never covers the data.
// - SVG charts call `crosshair()` for the same guide and tooltip.
// - `count()` rolls a figure to its value with a drawn overlay. The element
//   keeps its real text throughout, so reading, copying, tests and assistive
//   technology always get the result.
// - `reveal()` draws lines, bars and meters in when they enter view.
// - `format()` writes numbers one way: true minus signs, grouped thousands.
//
// Motion never delays content or input and prefers-reduced-motion turns all
// of it off. Charts already on screen while the page loads stay still: only
// charts the visitor scrolls to or opens draw in.

interface LwcChartsFormatOptions {
    readonly decimals?: number;
    readonly sign?: boolean;
    readonly unit?: string;
}

interface LwcCrosshairPoint {
    readonly x: number;
    readonly y: number;
    readonly title: string;
    readonly lines?: readonly string[];
    readonly key?: string;
}

interface LwcCrosshairOptions {
    readonly points: () => readonly LwcCrosshairPoint[];
    readonly onPick?: (key: string) => void;
    readonly stickyHeader?: () => HTMLElement | null;
}

interface LwcChartsApi {
    readonly format: (value: number, options?: LwcChartsFormatOptions) => string;
    readonly count: (element: HTMLElement, from?: number) => void;
    readonly reveal: (element: Element) => void;
    readonly crosshair: (svg: SVGSVGElement, options: LwcCrosshairOptions) => () => void;
    readonly token: (name: string, scope?: Element | null) => string;
    readonly motion: () => boolean;
    readonly install: (chart: unknown) => void;
    readonly readout: (chart: unknown, host: HTMLElement, controls: HTMLElement, otherReading?: (point: unknown) => string, link?: LwcReadoutLink | null) => void;
}

// A reading that names someone else can lead to them: its name becomes a link.
interface LwcReadoutLink {
    readonly href: (raw: unknown) => string | null;
    readonly follow: (raw: unknown, event: MouseEvent) => void;
}

interface Window {
    LwcCharts: LwcChartsApi;
}

(() => {
    if (window.LwcCharts) return;
    const root = document.documentElement;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    // Keep the observed state: reading matches during an animation frame can
    // consume Chromium's pending change before the cleanup listener receives it.
    let prefersReducedMotion = reduced.matches;
    const loadedAt = performance.now();
    const minus = "−";

    function token(name: string, scope?: Element | null): string {
        return getComputedStyle(scope || root).getPropertyValue(name).trim();
    }

    function ms(name: string, fallback: number, scope?: Element | null): number {
        const value = token(name, scope);
        const parsed = parseFloat(value) * (value.endsWith("ms") ? 1 : 1000);
        return Number.isFinite(parsed) && parsed >= 0 ? parsed : fallback;
    }

    function motion(): boolean {
        return !prefersReducedMotion;
    }

    // A chart that is already visible during the first moments of a page load
    // is part of the page, not something arriving: it stays still.
    function arriving(element: Element): boolean {
        if (!motion()) return false;
        if (root.dataset["lwcMotion"] === "on" || performance.now() - loadedAt > 900) return true;
        const box = element.getBoundingClientRect();
        return box.bottom < 0 || box.top > window.innerHeight;
    }

    // --- Numbers ------------------------------------------------------------------

    const grouping = new Map<number, Intl.NumberFormat>();
    function format(value: number, options: LwcChartsFormatOptions = {}): string {
        if (!Number.isFinite(value)) return "—";
        const decimals = options.decimals ?? 0;
        let formatter = grouping.get(decimals);
        if (!formatter) {
            formatter = new Intl.NumberFormat("en-US", { minimumFractionDigits: decimals, maximumFractionDigits: decimals });
            grouping.set(decimals, formatter);
        }
        const rounded = Number(value.toFixed(decimals));
        const magnitude = formatter.format(Math.abs(rounded));
        const sign = rounded < 0 ? minus : options.sign && rounded > 0 ? "+" : options.sign && rounded === 0 ? "±" : "";
        return sign + magnitude + (options.unit ? " " + options.unit : "");
    }

    interface Figure { prefix: string; sign: string; value: number; decimals: number; grouped: boolean; suffix: string }

    function parseFigure(text: string): Figure | null {
        const match = /([+\-−–]?)(\d{1,3}(?:,\d{3})+|\d+)(\.\d+)?/.exec(text);
        if (!match?.[2]) return null;
        const sign = match[1] || "";
        const magnitude = parseFloat(match[2].replace(/,/g, "") + (match[3] || ""));
        return {
            prefix: text.slice(0, match.index),
            sign,
            value: sign && sign !== "+" ? -magnitude : magnitude,
            decimals: match[3] ? match[3].length - 1 : 0,
            grouped: match[2].includes(","),
            suffix: text.slice(match.index + match[0].length)
        };
    }

    const counting = new Map<HTMLElement, number>();
    function stopCount(element: HTMLElement): void {
        const frame = counting.get(element);
        if (frame !== undefined) cancelAnimationFrame(frame);
        counting.delete(element);
        delete element.dataset["lwcCount"];
        element.style.removeProperty("--lwc-count-color");
    }

    function count(element: HTMLElement, from?: number): void {
        const text = element.textContent || "";
        const target = parseFigure(text);
        stopCount(element);
        // Keep the real number without per-frame fallback layout work in older engines.
        if (!target || !motion() || !element.isConnected || !element.checkVisibility?.()) return;
        const start = from !== undefined && Number.isFinite(from) ? from : 0;
        if (Math.abs(start - target.value) < Math.pow(10, -target.decimals) / 2) return;
        const duration = Math.min(1100, 520 + Math.log10(1 + Math.abs(target.value - start)) * 160);
        const began = performance.now();
        const render = (value: number): string => {
            const magnitude = Math.abs(value);
            const digits = target.grouped
                ? new Intl.NumberFormat("en-US", { minimumFractionDigits: target.decimals, maximumFractionDigits: target.decimals }).format(magnitude)
                : magnitude.toFixed(target.decimals);
            const negative = value < 0 && Number(magnitude.toFixed(target.decimals)) !== 0;
            const sign = negative ? (target.sign && target.sign !== "+" ? target.sign : minus) : target.sign === "+" ? "+" : "";
            return target.prefix + sign + digits + target.suffix;
        };
        const tick = (now: number): void => {
            const progress = Math.min(1, (now - began) / duration);
            if (progress >= 1 || !motion() || !element.isConnected || !element.checkVisibility?.() || (element.textContent || "") !== text) {
                stopCount(element);
                return;
            }
            // Ease out quickly, then settle: the last digit lands gently.
            const eased = 1 - Math.pow(1 - progress, 4);
            element.dataset["lwcCount"] = render(start + (target.value - start) * eased);
            counting.set(element, requestAnimationFrame(tick));
        };
        element.style.setProperty("--lwc-count-color", getComputedStyle(element).color);
        element.dataset["lwcCount"] = render(start);
        counting.set(element, requestAnimationFrame(tick));
    }

    // Opt-in figures: `data-lwc-number` counts from zero (or from the value in
    // the attribute) the first time it is seen, and on from its previous
    // value whenever its text changes later.
    const shownNumber = new WeakMap<HTMLElement, number>();
    const pendingNumbers = new Set<Element>();
    const numberWatch = "IntersectionObserver" in window ? new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            numberWatch?.unobserve(entry.target);
            pendingNumbers.delete(entry.target);
            countFigure(entry.target as HTMLElement, true);
        }
    }, { threshold: 0.6 }) : null;

    function countFigure(element: HTMLElement, fresh: boolean): void {
        const figure = parseFigure(element.textContent || "");
        if (!figure) return;
        const previous = shownNumber.get(element);
        shownNumber.set(element, figure.value);
        const declared = parseFloat(element.dataset["lwcNumber"] || "");
        const from = fresh || previous === undefined ? (Number.isFinite(declared) ? declared : 0) : previous;
        count(element, from);
    }

    function armFigure(element: HTMLElement): void {
        if (shownNumber.has(element)) return;
        const figure = parseFigure(element.textContent || "");
        if (!figure) return;
        if (!arriving(element) || !numberWatch) {
            shownNumber.set(element, figure.value);
            return;
        }
        shownNumber.set(element, NaN);
        pendingNumbers.add(element);
        numberWatch.observe(element);
    }

    // --- Draw-in ------------------------------------------------------------------

    // A clipped chart counts as invisible to IntersectionObserver, so watch
    // its container and draw every chart waiting inside it.
    const drawTargets = new Map<Element, Set<HTMLElement | SVGElement>>();
    const drawWatch = "IntersectionObserver" in window ? new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            drawWatch?.unobserve(entry.target);
            const targets = drawTargets.get(entry.target);
            drawTargets.delete(entry.target);
            targets?.forEach(drawIn);
        }
    }, { threshold: 0.2 }) : null;

    function drawIn(element: HTMLElement | SVGElement): void {
        if (element.dataset["lwcDraw"] !== "wait") return;
        requestAnimationFrame(() => requestAnimationFrame(() => {
            if (element.dataset["lwcDraw"] !== "wait") return;
            element.dataset["lwcDraw"] = "in";
            element.dispatchEvent(new CustomEvent("lwc-chart-drawn", { bubbles: false }));
            window.setTimeout(() => {
                if (element.dataset["lwcDraw"] === "in") delete element.dataset["lwcDraw"];
            }, ms("--lwc-chart-draw", 760) + 700);
        }));
    }

    const revealed = new WeakSet<Element>();
    function reveal(element: Element): void {
        if (!(element instanceof HTMLElement || element instanceof SVGElement)) return;
        if (revealed.has(element)) return;
        revealed.add(element);
        if (element.dataset["lwcDraw"] || !arriving(element) || !drawWatch) return;
        element.dataset["lwcDraw"] = "wait";
        const watched = element.parentElement || element;
        const targets = drawTargets.get(watched) || new Set<HTMLElement | SVGElement>();
        targets.add(element);
        drawTargets.set(watched, targets);
        drawWatch.observe(watched);
    }

    reduced.addEventListener("change", event => {
        prefersReducedMotion = event.matches;
        if (!prefersReducedMotion) return;
        document.querySelectorAll<HTMLElement>("[data-lwc-draw]").forEach(element => delete element.dataset["lwcDraw"]);
        counting.forEach((_, element) => stopCount(element));
        drawWatch?.disconnect();
        drawTargets.clear();
        charts.forEach(chart => {
            cancelAnimationFrame(chart._lwcRipple || 0);
            delete chart._lwcRippleStart;
            const tooltip = chart.options["plugins"]?.["tooltip"];
            if (tooltip) tooltip.animation = { duration: 0 };
            chart.draw();
        });
    });

    // Shared chart surfaces adopt the draw-in and figures without page code.
    const drawSelector = [
        "[data-lwc-chart]",
        ".traffic-chart svg",
        ".traffic-meter"
    ].join(",");
    const figureSelector = [
        "[data-lwc-number]",
        ".traffic-metric strong",
        ".traffic-outcome strong"
    ].join(",");

    function scan(node: ParentNode): void {
        if (node instanceof Element) {
            if (node.matches(drawSelector)) reveal(node);
            if (node instanceof HTMLElement && node.matches(figureSelector)) armFigure(node);
        }
        node.querySelectorAll(drawSelector).forEach(reveal);
        node.querySelectorAll<HTMLElement>(figureSelector).forEach(armFigure);
    }

    const changed = new Set<HTMLElement>();
    let scanFrame = 0;
    new MutationObserver(records => {
        if (records.some(record => record.removedNodes.length)) {
            pendingNumbers.forEach(element => {
                if (!element.isConnected) { numberWatch?.unobserve(element); pendingNumbers.delete(element); }
            });
            drawTargets.forEach((targets, host) => {
                targets.forEach(element => { if (!element.isConnected) targets.delete(element); });
                if (!targets.size) { drawWatch?.unobserve(host); drawTargets.delete(host); }
            });
        }
        for (const record of records) {
            if (record.type === "childList") {
                record.addedNodes.forEach(node => { if (node instanceof Element) scan(node); });
            }
            const target = record.target instanceof Element ? record.target : record.target.parentElement;
            const figure = target?.closest<HTMLElement>(figureSelector);
            if (figure && shownNumber.has(figure) && !Number.isNaN(shownNumber.get(figure))) changed.add(figure);
        }
        if (!changed.size || scanFrame) return;
        scanFrame = requestAnimationFrame(() => {
            scanFrame = 0;
            changed.forEach(figure => {
                const value = parseFigure(figure.textContent || "")?.value;
                if (value !== undefined && value !== shownNumber.get(figure)) countFigure(figure, false);
            });
            changed.clear();
        });
    }).observe(root, { childList: true, subtree: true, characterData: true });
    if (document.body) scan(document.body);
    else document.addEventListener("DOMContentLoaded", () => scan(document.body), { once: true });

    // --- SVG crosshair ------------------------------------------------------------

    const bindings = new WeakMap<SVGSVGElement, () => void>();
    let tipId = 0;
    function crosshair(svg: SVGSVGElement, options: LwcCrosshairOptions): () => void {
        bindings.get(svg)?.();
        const host = svg.parentElement;
        if (!host) return () => {};
        host.classList.add("lwc-chart-host");
        const guide = document.createElement("span");
        guide.className = "lwc-chart-guide";
        guide.setAttribute("aria-hidden", "true");
        const dot = document.createElement("span");
        dot.className = "lwc-chart-dot";
        dot.setAttribute("aria-hidden", "true");
        const tip = document.createElement("span");
        tip.className = "lwc-chart-tip";
        tip.id = `lwc-chart-tip-${++tipId}`;
        tip.setAttribute("role", "tooltip");
        tip.hidden = true;
        host.append(guide, dot, tip);
        const oldTab = svg.getAttribute("tabindex");
        const oldDescription = svg.getAttribute("aria-describedby");
        svg.setAttribute("tabindex", "0");
        svg.setAttribute("aria-describedby", [oldDescription, tip.id].filter(Boolean).join(" "));
        let selected = -1;
        let lastText = "";
        let disposed = false;
        let observedHeader: HTMLElement | null = null;

        function show(index: number): void {
            const point = options.points()[index];
            const matrix = svg.getScreenCTM();
            if (disposed || !point || !matrix) { hide(); return; }
            selected = index;
            const screen = new DOMPoint(point.x, point.y).matrixTransform(matrix);
            const box = svg.getBoundingClientRect();
            const hostBox = host!.getBoundingClientRect();
            const header = options.stickyHeader?.() ?? null;
            if (header !== observedHeader) {
                if (observedHeader) resize.unobserve(observedHeader);
                if (header) resize.observe(header);
                observedHeader = header;
            }
            const view = window.visualViewport;
            const visibleTop = Math.max(view?.offsetTop ?? 0, header?.getBoundingClientRect().bottom ?? 0);
            const safe = parseFloat(getComputedStyle(tip).getPropertyValue("--lwc-chart-safe-bottom")) || 0;
            const visibleBottom = Math.min(window.innerHeight - safe, view ? view.offsetTop + view.height : window.innerHeight);
            const content = JSON.stringify([point.title, point.lines]);
            // Keep the last line in view when the viewport or sticky header changes the available height.
            const atEnd = document.activeElement === tip && lastText === content && tip.scrollTop > 0
                && tip.scrollTop + tip.clientHeight >= tip.scrollHeight - 1;
            const { scrollLeft, scrollTop } = host!;
            host!.style.setProperty("--lwc-guide-x", screen.x - hostBox.left + scrollLeft + "px");
            host!.style.setProperty("--lwc-guide-y", screen.y - hostBox.top + scrollTop + "px");
            host!.style.setProperty("--lwc-guide-top", box.top - hostBox.top + scrollTop + "px");
            host!.style.setProperty("--lwc-guide-height", box.height + "px");
            if (lastText !== content) {
                lastText = content;
                const title = document.createElement("strong");
                title.textContent = point.title;
                tip.replaceChildren(title, ...(point.lines || []).map(line => {
                    const row = document.createElement("span");
                    row.textContent = line;
                    return row;
                }));
            }
            // A fixed tooltip must not outlive its visible chart. Keep the
            // selected reading so scrolling the focused chart back restores it.
            if (!box.width || !box.height || box.bottom <= visibleTop || box.top >= visibleBottom
                || box.right <= 0 || box.left >= document.documentElement.clientWidth) {
                delete host!.dataset["lwcReading"];
                tip.hidden = true;
                return;
            }
            tip.hidden = false;
            const margin = 8;
            tip.style.maxWidth = Math.max(1, document.documentElement.clientWidth - margin * 2) + "px";
            tip.style.maxHeight = Math.max(1, visibleBottom - visibleTop - margin * 2) + "px";
            const width = tip.offsetWidth;
            const height = tip.offsetHeight;
            const overflow = tip.scrollHeight - tip.clientHeight;
            const x = screen.x + width + 14 <= window.innerWidth - margin ? screen.x + 14 : screen.x - width - 14;
            if (atEnd && tip.scrollTop < overflow) tip.scrollTop = overflow;
            tip.style.left = Math.max(margin, Math.min(x, window.innerWidth - width - margin)) + "px";
            tip.style.top = Math.max(visibleTop + margin, Math.min(screen.y - height / 2, visibleBottom - height - margin)) + "px";
            tip.tabIndex = overflow > 0 ? 0 : -1;
            host!.dataset["lwcReading"] = "";
        }

        function hide(): void {
            delete host!.dataset["lwcReading"];
            tip.hidden = true;
            selected = -1;
        }
        function nearest(clientX: number, clientY: number): number {
            const matrix = svg.getScreenCTM();
            if (!matrix) return -1;
            const local = new DOMPoint(clientX, clientY).matrixTransform(matrix.inverse());
            const points = options.points();
            return points.reduce((best, point, index) => best < 0 || Math.abs(point.x - local.x) < Math.abs(points[best]!.x - local.x) ? index : best, -1);
        }
        const move = (event: PointerEvent): void => { if (event.pointerType === "mouse") show(nearest(event.clientX, event.clientY)); };
        const pick = (event: MouseEvent): void => {
            show(nearest(event.clientX, event.clientY));
            const point = options.points()[selected];
            if (point?.key) options.onPick?.(point.key);
        };
        const leave = (event: PointerEvent): void => {
            if (event.pointerType === "mouse" && !(event.relatedTarget instanceof Node && host!.contains(event.relatedTarget))) hide();
        };
        const focus = (): void => show(Math.max(0, selected));
        const blur = (event: FocusEvent): void => { if (!(event.relatedTarget instanceof Node && host!.contains(event.relatedTarget))) hide(); };
        const key = (event: KeyboardEvent): void => {
            if (event.defaultPrevented || event.isComposing || event.altKey || event.metaKey || event.shiftKey) return;
            // Native keyboard scrolling animates towards a stale offset if the popup refits mid-jump.
            if (event.target === tip && (event.key === "Home" || event.key === "End") && tip.scrollHeight > tip.clientHeight) {
                event.preventDefault();
                tip.scrollTop = event.key === "End" ? tip.scrollHeight : 0;
                return;
            }
            if (event.ctrlKey) return;
            if (event.key === "Escape") { hide(); event.preventDefault(); return; }
            if (tip.contains(event.target as Node)) return;
            const count = options.points().length;
            if (!count) return;
            if (["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) {
                event.preventDefault();
                show(event.key === "Home" ? 0 : event.key === "End" ? count - 1 : Math.max(0, Math.min(count - 1, selected + (event.key === "ArrowLeft" ? -1 : 1))));
            } else if (event.key === "Enter" || event.key === " ") {
                event.preventDefault();
                const point = options.points()[selected];
                if (point?.key) options.onPick?.(point.key);
            }
        };
        const refit = (): void => { if (selected >= 0) show(selected); };
        const onScroll = (event: Event): void => {
            // Only scrolling the document or a chart ancestor can move the SVG.
            if (!(event.target instanceof Element) || event.target.contains(svg)) refit();
        };
        const resize = new ResizeObserver(refit);
        resize.observe(svg);
        svg.addEventListener("pointermove", move);
        svg.addEventListener("click", pick);
        host.addEventListener("pointerleave", leave);
        svg.addEventListener("focus", focus);
        host.addEventListener("focusout", blur);
        host.addEventListener("keydown", key);
        window.addEventListener("resize", refit);
        window.visualViewport?.addEventListener("resize", refit);
        window.addEventListener("scroll", onScroll, true);
        const dispose = (): void => {
            if (disposed) return;
            disposed = true;
            resize.disconnect();
            svg.removeEventListener("pointermove", move);
            svg.removeEventListener("click", pick);
            host.removeEventListener("pointerleave", leave);
            svg.removeEventListener("focus", focus);
            host.removeEventListener("focusout", blur);
            host.removeEventListener("keydown", key);
            window.removeEventListener("resize", refit);
            window.visualViewport?.removeEventListener("resize", refit);
            window.removeEventListener("scroll", onScroll, true);
            oldTab === null ? svg.removeAttribute("tabindex") : svg.setAttribute("tabindex", oldTab);
            oldDescription === null ? svg.removeAttribute("aria-describedby") : svg.setAttribute("aria-describedby", oldDescription);
            guide.remove(); dot.remove(); tip.remove(); hide();
            host.classList.remove("lwc-chart-host");
            bindings.delete(svg);
        };
        bindings.set(svg, dispose);
        return dispose;
    }

    // --- Chart.js -----------------------------------------------------------------

    type Point = { x: number; y: number; skip?: boolean; options?: { radius?: number; borderWidth?: number } };
    type Meta = { type?: string; hidden?: boolean; data: Point[] };
    type Area = { left: number; right: number; top: number; bottom: number };
    type TooltipItem = { datasetIndex: number; index: number; raw?: { isAthlete?: boolean } };
    type TooltipModel = {
        opacity: number;
        caretX: number;
        caretY: number;
        options?: { borderColor?: unknown };
        title?: string[];
        beforeBody?: string[];
        body?: { lines: string[] }[];
        dataPoints?: TooltipItem[];
        getActiveElements?(): { datasetIndex: number; index: number }[];
        setActiveElements?(active: { datasetIndex: number; index: number }[], position: { x: number; y: number }): void;
    };
    type ChartInstance = {
        canvas: HTMLCanvasElement;
        attached: boolean;
        _resizeBeforeDraw?: { width?: number; height?: number } | null;
        ctx: CanvasRenderingContext2D;
        chartArea?: Area;
        config: { type?: string };
        options: Record<string, any>;
        data: { datasets: { data: { isAthlete?: boolean; date?: string }[]; borderColor?: unknown }[] };
        scales: Record<string, unknown>;
        tooltip?: TooltipModel;
        getDatasetMeta(index: number): Meta;
        draw(): void;
        setActiveElements?(active: { datasetIndex: number; index: number }[]): void;
        _lwcRipple?: number;
        _lwcRippleStart?: number;
        _lwcDrawn?: () => void;
        _lwcTrail?: { index: number; points: Point[] } | null;
        _lwcAhead?: Point[];
        _lwcReadout?: () => void;
        _lwcTouchRead?: boolean;
    };
    type InteractionItem = { element: Point; datasetIndex: number; index: number };
    type InteractionMode = (chart: ChartInstance, event: { x?: number | null; y?: number | null }, options: unknown, useFinalPosition?: boolean) => InteractionItem[];
    type ChartStatic = {
        register(...items: unknown[]): void;
        defaults: Record<string, any>;
        instances?: Record<string, ChartInstance>;
        helpers?: { getRelativePosition(event: Event, chart: ChartInstance): { x: number; y: number } };
        Interaction?: { modes?: Record<string, InteractionMode | undefined> };
    };

    function chartScope(chart: ChartInstance): Element {
        return chart.canvas.closest("#detailsModal") || chart.canvas.parentElement || root;
    }

    function cartesian(chart: ChartInstance): boolean {
        return Boolean(chart.scales["x"] && chart.scales["y"]);
    }

    function points(chart: ChartInstance): number {
        return chart.data.datasets.reduce((total, dataset) => total + (Array.isArray(dataset.data) ? dataset.data.length : 0), 0);
    }

    function colorOf(value: unknown, chart: ChartInstance, fallback: string): string {
        return typeof value === "string" && value ? value : token("--lwc-chart-accent", chartScope(chart)) || fallback;
    }

    // Only the subject's dated series has a beginning and a landing.
    const trailMs = 620;
    const landMs = 720;
    const easeOut = (progress: number): number => 1 - Math.pow(1 - Math.max(0, Math.min(1, progress)), 3);

    // Milliseconds into the draw-in; Infinity once it is over (or never ran),
    // and 0 while the chart waits to scroll into view.
    function drawClock(chart: ChartInstance): number {
        if (chart.canvas.dataset["lwcDraw"] === "wait") return 0;
        const started = chart._lwcRippleStart;
        return started === undefined || !motion() ? Infinity : performance.now() - started;
    }

    const charts = new Set<ChartInstance>();
    function ripple(chart: ChartInstance): void {
        const trail = ownTrail(chart);
        if (!motion() || !trail) return;
        const duration = (trail.points.length > 1 ? trailMs : 0) + landMs;
        const started = performance.now();
        const step = (): void => {
            if (!motion() || !chart.canvas.isConnected || chart.canvas.checkVisibility?.() === false) return;
            chart.draw();
            if (performance.now() - started < duration) chart._lwcRipple = requestAnimationFrame(step);
            else chart._lwcRipple = 0;
        };
        cancelAnimationFrame(chart._lwcRipple || 0);
        chart._lwcRipple = requestAnimationFrame(step);
        chart._lwcRippleStart = started;
    }

    // The subject's readings in date order, and how far its trail has drawn.
    function ownTrail(chart: ChartInstance): { index: number; points: Point[] } | null {
        if (chart._lwcTrail !== undefined) return chart._lwcTrail;
        const index = ownDataset(chart);
        const own = index >= 0 ? chart.getDatasetMeta(index) : null;
        if (!own || own.hidden) return chart._lwcTrail = null;
        const sorted = own.data.map((point, position) => ({ point, date: chart.data.datasets[index]!.data[position]?.date || "" }))
            .filter(item => !item.point.skip && Number.isFinite(item.point.x) && Number.isFinite(item.point.y))
            .sort((a, b) => a.date.localeCompare(b.date)).map(item => item.point);
        return chart._lwcTrail = sorted.length ? { index, points: sorted } : null;
    }

    function trailProgress(trail: Point[], clock: number): number {
        return (trail.length - 1) * easeOut(clock / trailMs);
    }

    // Dock the tooltip's own text over `host` (a legend line) while a point is
    // read, so neither the pointer nor a finger lands under the reading.
    function readout(target: unknown, host: HTMLElement, controls: HTMLElement, otherReading?: (point: unknown) => string, link?: LwcReadoutLink | null): void {
        const chart = target as ChartInstance;
        const tooltip = chart?.options?.["plugins"]?.["tooltip"];
        if (!tooltip || !host || chart._lwcReadout) return;
        const panel = document.createElement("div");
        panel.className = "lwc-chart-readout";
        panel.setAttribute("role", "status");
        panel.setAttribute("aria-live", "off");
        const announce = (): void => panel.setAttribute("aria-live", "polite");
        const quiet = (): void => panel.setAttribute("aria-live", "off");
        controls.addEventListener("focusin", announce);
        controls.addEventListener("focusout", quiet);
        host.classList.add("lwc-readout-host");
        host.append(panel);
        let frame = 0;
        let reading: unknown = null;
        // The name is a link while the reading is of someone the chart can lead to.
        const follow = (event: MouseEvent): void => {
            if (!link || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            link.follow(reading, event);
        };
        // The whole docked reading leads there, so a finger need not land on the name.
        panel.addEventListener("click", event => {
            if (panel.querySelector("a") && !(event.target as Element).closest?.("a")) follow(event);
        });
        const name = (line: Element, text: string): void => {
            const href = link?.href(reading) ?? null;
            let anchor = line.querySelector("a");
            if (!href) {
                if (anchor || line.textContent !== text) line.replaceChildren(text);
                return;
            }
            if (!anchor) {
                anchor = document.createElement("a");
                anchor.addEventListener("click", follow);
                line.replaceChildren(anchor);
            }
            if (anchor.getAttribute("href") !== href) anchor.setAttribute("href", href);
            if (anchor.textContent !== text) anchor.textContent = text;
        };
        const render = (): void => {
            frame = 0;
            const tip = chart.tooltip;
            // dataPoints keeps the last reading after the pointer leaves; the
            // active elements say whether anything is being read now.
            if (!tip?.getActiveElements?.().length || !tip.dataPoints?.length) {
                host.removeAttribute("data-lwc-reading");
                return;
            }
            const lines = [(tip.title || []).join(" "), (tip.beforeBody || []).join(" "), ...(tip.body || []).flatMap(part => part.lines)];
            reading = tip.dataPoints[0]?.raw ?? null;
            lines.forEach((text, index) => {
                let line = panel.children[index];
                if (!line) {
                    line = document.createElement(index === 0 ? "strong" : "span");
                    if (index === 1) line.className = "lwc-readout-meta";
                    if (index === 2 && otherReading) line.append(document.createElement("span"));
                    if (index) (line.firstElementChild ?? line).append(document.createTextNode(text));
                    panel.append(line);
                } else if (index) {
                    const content = (line.firstElementChild ?? line).firstChild!;
                    if (content.nodeValue !== text) content.nodeValue = text;
                }
                // The name may be a link, so it is written on its own.
                if (!index) name(line, text);
                // A result may also have a reading in another unit. Reserve
                // its space without exposing it as a second spoken value.
                if (index === 2 && otherReading) line.setAttribute("data-unit-room", otherReading(tip.dataPoints?.[0]?.raw));
            });
            while (panel.childElementCount > lines.length) panel.lastElementChild!.remove();
            panel.toggleAttribute("data-own", tip.dataPoints[0]?.raw?.isAthlete === true);
            host.toggleAttribute("data-lwc-reading", true);
        };
        tooltip.enabled = false;
        // Finish Chart.js's text measurements before changing the document.
        tooltip.external = () => { if (!frame) frame = requestAnimationFrame(render); };
        // A touch reading stays until the visitor touches elsewhere.
        const release = (event: PointerEvent): void => {
            if (!chart.tooltip?.getActiveElements?.().length || chart.canvas.contains(event.target as Node)
                || controls.contains(event.target as Node) || panel.contains(event.target as Node)) return;
            chart.setActiveElements?.([]);
            chart.tooltip?.setActiveElements?.([], { x: 0, y: 0 });
            chart.draw();
        };
        // Nor does the mouseout a browser sends after a tap, or when the page
        // changes under a mouse resting elsewhere; a mouse leaving still ends it.
        const pointer = (event: PointerEvent): void => {
            if (event.pointerType !== "touch") chart._lwcTouchRead = false;
        };
        chart.canvas.addEventListener("pointerdown", pointer);
        chart.canvas.addEventListener("pointermove", pointer);
        document.addEventListener("pointerdown", release, true);
        chart._lwcReadout = () => {
            cancelAnimationFrame(frame);
            controls.removeEventListener("focusin", announce);
            controls.removeEventListener("focusout", quiet);
            chart.canvas.removeEventListener("pointerdown", pointer);
            chart.canvas.removeEventListener("pointermove", pointer);
            document.removeEventListener("pointerdown", release, true);
            panel.remove();
            host.classList.remove("lwc-readout-host");
            delete host.dataset["lwcReading"];
        };
    }

    const plugin = {
        id: "lwcCharts",
        beforeUpdate(chart: ChartInstance): void {
            delete chart._lwcTrail;
        },
        beforeEvent(chart: ChartInstance, args: { event: { type: string; native?: { type: string } } }): boolean | void {
            if (!chart._lwcReadout) return;
            const nativeType = args.event.native?.type;
            if (nativeType === "touchstart" || nativeType === "touchmove") chart._lwcTouchRead = true;
            // A wrapped reading can move the canvas after touchstart. The
            // compatibility mouse events from that tap must not pick again.
            if (chart._lwcTouchRead && (args.event.type === "mouseout" || nativeType === "mousemove" || nativeType === "click")) return false;
        },
        afterInit(chart: ChartInstance): void {
            charts.add(chart);
            const options = chart.options;
            const tooltip = options["plugins"]?.["tooltip"];
            if (tooltip) {
                // One tooltip shape everywhere; charts keep their own colours.
                tooltip.cornerRadius = 8;
                tooltip.caretSize = 6;
                tooltip.caretPadding = 8;
                tooltip.boxPadding = 4;
                tooltip.animation = { duration: motion() ? 180 : 0, easing: "easeOutCubic" };
            }
            // A chart that opts out of drawing animation still lets its tooltip glide.
            if (options["animation"] === false) options["animation"] = { duration: 0 };
            if (cartesian(chart)) {
                for (const axis of ["x", "y"]) {
                    const scale = options["scales"]?.[axis];
                    if (!scale) continue;
                    if (scale.ticks) scale.ticks.padding = scale.ticks.padding ?? 8;
                }
            }
            chart.canvas.dataset["lwcChart"] = chart.config.type || "";
            if (!chart.canvas.dataset["lwcDraw"]) reveal(chart.canvas);
            chart._lwcDrawn = () => ripple(chart);
            chart.canvas.addEventListener("lwc-chart-drawn", chart._lwcDrawn, { once: true });
        },
        afterRender(chart: ChartInstance): void {
            // Chart.js queues a resize during animation. If it arrives after the last
            // draw, the animator can finish without another frame to apply it.
            if (chart.attached && chart._resizeBeforeDraw) chart.draw();
        },
        beforeDatasetsDraw(chart: ChartInstance): void {
            const area = chart.chartArea;
            const tip = chart.tooltip;
            const ctx = chart.ctx;
            if (!area) return;
            if (!points(chart) && cartesian(chart)) {
                // Empty: a quiet dashed baseline keeps the frame from looking broken.
                ctx.save();
                ctx.strokeStyle = token("--lwc-chart-grid", chartScope(chart)) || "rgba(127,127,127,.35)";
                ctx.setLineDash([3, 5]);
                ctx.beginPath();
                const y = (area.top + area.bottom) / 2;
                ctx.moveTo(area.left, y);
                ctx.lineTo(area.right, y);
                ctx.stroke();
                ctx.restore();
                return;
            }
            // The athlete's own readings join into one trail, in time order,
            // drawn from the first reading as the chart draws in.
            const trail = ownTrail(chart);
            if (trail && trail.points.length > 1) {
                const sorted = trail.points;
                const progress = trailProgress(sorted, drawClock(chart));
                const reached = Math.floor(progress);
                ctx.save();
                ctx.strokeStyle = colorOf(chart.data.datasets[trail.index]?.borderColor, chart, "#5bd5dd");
                ctx.globalAlpha = 0.85;
                ctx.lineWidth = 2;
                ctx.lineJoin = "round";
                ctx.lineCap = "round";
                ctx.beginPath();
                ctx.moveTo(sorted[0]!.x, sorted[0]!.y);
                for (let index = 1; index <= reached; index++) ctx.lineTo(sorted[index]!.x, sorted[index]!.y);
                const from = sorted[reached]!, next = sorted[reached + 1];
                if (next) {
                    const fraction = progress - reached;
                    ctx.lineTo(from.x + (next.x - from.x) * fraction, from.y + (next.y - from.y) * fraction);
                }
                ctx.stroke();
                ctx.restore();
            }
            if (!tip || !tip.opacity || !cartesian(chart) || !tip.getActiveElements?.().length) return;
            const x = Math.max(area.left, Math.min(area.right, tip.caretX));
            const y = Math.max(area.top, Math.min(area.bottom, tip.caretY));
            ctx.save();
            ctx.globalAlpha = Math.min(1, tip.opacity) * 0.7;
            ctx.strokeStyle = colorOf(tip.options?.borderColor, chart, "rgba(127,127,127,.6)");
            ctx.lineWidth = 1;
            ctx.setLineDash([3, 4]);
            ctx.beginPath();
            ctx.moveTo(x, area.bottom);
            ctx.lineTo(x, y);
            ctx.lineTo(area.left, y);
            ctx.stroke();
            ctx.restore();
        },
        // Field points and reference lines are present on the first frame.
        beforeDatasetDraw(chart: ChartInstance, args: { index: number }): void {
            const trail = ownTrail(chart);
            if (!trail || args.index !== trail.index) return;
            const clock = drawClock(chart);
            if (clock >= trailMs || trail.points.length < 2) return;
            chart._lwcAhead = trail.points.slice(Math.floor(trailProgress(trail.points, clock)) + 1);
            chart._lwcAhead.forEach(point => { point.skip = true; });
        },
        afterDatasetDraw(chart: ChartInstance): void {
            chart._lwcAhead?.forEach(point => { point.skip = false; });
            delete chart._lwcAhead;
        },
        afterDatasetsDraw(chart: ChartInstance): void {
            const ctx = chart.ctx;
            const accent = (index: number): string => colorOf(chart.data.datasets[index]?.borderColor, chart, "#5bd5dd");
            // The athlete's latest reading is the subject: one steady halo, and
            // one ripple as the trail reaches it.
            const trail = chart.config.type === "line" ? null : ownTrail(chart);
            const latest = trail?.points.at(-1);
            const clock = drawClock(chart);
            const landingTime = trail && trail.points.length > 1 ? trailMs : 0;
            if (trail && latest && clock >= landingTime) {
                ctx.save();
                ctx.strokeStyle = accent(trail.index);
                ctx.globalAlpha = 0.32;
                ctx.lineWidth = 1.5;
                ctx.beginPath();
                ctx.arc(latest.x, latest.y, 11, 0, Math.PI * 2);
                ctx.stroke();
                const landing = (clock - landingTime) / landMs;
                if (landing < 1) {
                    ctx.globalAlpha = 0.6 * (1 - landing);
                    ctx.lineWidth = 2;
                    ctx.beginPath();
                    ctx.arc(latest.x, latest.y, 7 + easeOut(landing) * 22, 0, Math.PI * 2);
                    ctx.stroke();
                }
                ctx.restore();
            }
            const tip = chart.tooltip;
            const active = tip?.opacity ? tip.getActiveElements?.() || [] : [];
            if (!active.length) return;
            ctx.save();
            for (const item of active) {
                const point = chart.getDatasetMeta(item.datasetIndex).data[item.index];
                if (!point) continue;
                ctx.globalAlpha = Math.min(1, tip!.opacity) * 0.22;
                ctx.fillStyle = colorOf(tip!.options?.borderColor, chart, accent(item.datasetIndex));
                ctx.beginPath();
                ctx.arc(point.x, point.y, 13, 0, Math.PI * 2);
                ctx.fill();
            }
            ctx.restore();
        },
        beforeDestroy(chart: ChartInstance): void {
            charts.delete(chart);
            cancelAnimationFrame(chart._lwcRipple || 0);
            chart._lwcReadout?.();
            delete chart._lwcReadout;
            if (chart._lwcDrawn) chart.canvas.removeEventListener("lwc-chart-drawn", chart._lwcDrawn);
            drawTargets.forEach((targets, host) => {
                targets.delete(chart.canvas);
                if (!targets.size) { drawWatch?.unobserve(host); drawTargets.delete(host); }
            });
            delete chart.canvas.dataset["lwcDraw"];
        }
    };

    function ownDataset(chart: ChartInstance): number {
        if (chart.config.type !== "scatter") return -1;
        return chart.data.datasets.findIndex(dataset => dataset.data.length > 0 && dataset.data.every(point => point?.isAthlete === true));
    }

    const installed = new WeakSet<object>();
    function install(Chart: unknown): void {
        if (typeof Chart !== "function" || installed.has(Chart)) return;
        const api = Chart as unknown as ChartStatic;
        if (typeof api.register !== "function") return;
        api.register(plugin);
        installed.add(Chart);
        const defaults = api.defaults;
        if (!defaults) return;
        const family = token("--lwc-chart-font") || "Roboto, system-ui, sans-serif";
        defaults["font"] = { ...defaults["font"], family, size: 12 };
        defaults["color"] = token("--lwc-chart-muted") || defaults["color"];
        defaults["borderColor"] = token("--lwc-chart-grid") || defaults["borderColor"];
        const tooltip = defaults["plugins"]?.["tooltip"];
        if (tooltip) {
            tooltip.backgroundColor = token("--lwc-chart-tip-bg") || tooltip.backgroundColor;
            tooltip.titleColor = token("--lwc-chart-tip-ink") || tooltip.titleColor;
            tooltip.bodyColor = token("--lwc-chart-tip-ink") || tooltip.bodyColor;
            tooltip.padding = 10;
            tooltip.displayColors = false;
            tooltip.titleFont = { family, size: 12, weight: "600" };
            tooltip.bodyFont = { family, size: 12 };
        }
        // "lwcSubject" reads the nearest point, except that a pointer or finger
        // inside one of the subject's drawn points reads that point, even where
        // a field reading hidden beneath it sits a fraction of a pixel nearer.
        const modes = api.Interaction?.modes;
        const nearest = modes?.["nearest"];
        if (modes && typeof nearest === "function" && !modes["lwcSubject"]) {
            modes["lwcSubject"] = (chart, event, options, useFinalPosition) => {
                const items = nearest(chart, event, options, useFinalPosition);
                const index = ownDataset(chart);
                const own = index >= 0 ? chart.getDatasetMeta(index) : null;
                // Chart.js supplies chart coordinates for a readout, but a click can be a raw DOM event.
                const { x, y } = event instanceof Event && api.helpers ? api.helpers.getRelativePosition(event, chart) : event;
                // A shared coordinate still names exactly one person. The
                // same-age reference is a guide and has no reading to select.
                const nearestReading = items.find(item => typeof chart.data.datasets[item.datasetIndex]?.data[item.index]?.isAthlete === "boolean");
                const fallback = nearestReading ? [nearestReading] : [];
                if (!own || own.hidden || typeof x !== "number" || typeof y !== "number") return fallback;
                let hit: InteractionItem | null = null;
                let closest = Infinity;
                own.data.forEach((point, position) => {
                    const distance = Math.hypot(point.x - x, point.y - y);
                    const reach = (point.options?.radius ?? 3) + (point.options?.borderWidth ?? 0) / 2 + 1;
                    if (!point.skip && distance <= reach && distance < closest) {
                        closest = distance;
                        hit = { element: point, datasetIndex: index, index: position };
                    }
                });
                return hit === null ? fallback : [hit as InteractionItem];
            };
        }
        if (defaults["elements"]?.point) defaults["elements"].point.hoverRadius = 7;
        if (defaults["elements"]?.line) defaults["elements"].line.borderJoinStyle = "round";
        // An early module may finish loading Chart.js before this deferred
        // script. Adopt already-created charts as well as future lazy instances.
        Object.values(api.instances || {}).forEach(chart => {
            if (charts.has(chart)) return;
            plugin.afterInit(chart);
            chart.draw();
        });
    }

    // Lazy loaders call install after success. Do not redefine a third-party
    // global: replacement constructors, stubs and accessors retain their contract.
    install(window.Chart);
    window.LwcCharts = { format, count, reveal, crosshair, token, motion, install, readout };
})();
