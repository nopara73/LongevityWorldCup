// A reading in a profile's result chart is a person you can go to.
//
// - Mouse and pen: the reading follows the pointer as before. On someone
//   else's dot the cursor offers them, and a press goes to them.
// - Touch: a tap only reads, since fingers miss small dots. The docked
//   reading's name is the link (`LwcCharts.readout`), and it stays put.
// - Keyboard: the reading buttons pick a point; the reading's name is the link.
// - The athlete's own dots, and the line that is not a reading, go nowhere.
//
// The chart, its data and its reading stay as they are; this only decides
// whether a press on a dot leaves, and where to (`go`, from leaderboard-page.js).

interface LwcResultVisit {
    readonly reachable: (raw: unknown) => boolean;
    readonly go: (raw: unknown) => void;
}

interface LwcResultVisitsApi {
    readonly attach: (chart: unknown, visit: LwcResultVisit) => void;
}

interface Window {
    LwcResultVisits?: LwcResultVisitsApi;
}

(() => {
    type Point = { readonly x: number; readonly y: number; readonly options?: { readonly hitRadius?: number; readonly hoverRadius?: number } };
    type Hit = { readonly datasetIndex: number; readonly index: number; readonly element: Point };
    type Chart = {
        readonly canvas: HTMLCanvasElement;
        readonly options: { readonly interaction?: { readonly mode?: string } };
        readonly data: { readonly datasets: readonly { readonly data: readonly unknown[] }[] };
        readonly getElementsAtEventForMode: (event: Event, mode: string, options: object, useFinalPosition: boolean) => Hit[];
    };

    function attach(target: unknown, visit: LwcResultVisit): void {
        const chart = target as Chart;
        const canvas = chart?.canvas;
        if (!canvas || !visit || typeof chart.getElementsAtEventForMode !== "function") return;
        let touch = false;
        // The reading the pointer is on, when it is on that reading's dot
        // rather than merely nearest to it.
        const under = (event: MouseEvent): unknown => {
            const interaction = chart.options.interaction ?? {};
            const [hit] = chart.getElementsAtEventForMode(event, interaction.mode ?? "nearest", interaction, false);
            const raw = hit && chart.data.datasets[hit.datasetIndex]?.data[hit.index];
            if (!hit || !visit.reachable(raw)) return null;
            const box = canvas.getBoundingClientRect();
            const reach = Math.max(hit.element.options?.hitRadius ?? 0, hit.element.options?.hoverRadius ?? 0, 6) + 2;
            return Math.hypot(event.clientX - box.left - hit.element.x, event.clientY - box.top - hit.element.y) <= reach ? raw : null;
        };
        canvas.addEventListener("pointerdown", event => { touch = event.pointerType === "touch"; });
        canvas.addEventListener("pointermove", event => {
            if (event.pointerType === "touch") return;
            canvas.style.cursor = under(event) ? "pointer" : "";
        });
        canvas.addEventListener("pointerleave", () => { canvas.style.cursor = ""; });
        canvas.addEventListener("click", event => {
            if (touch) return;
            const raw = under(event);
            if (raw) visit.go(raw);
        });
    }

    window.LwcResultVisits = { attach };
})();
