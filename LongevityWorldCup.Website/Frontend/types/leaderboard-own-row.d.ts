// The remembered athlete's held row (Frontend/leaderboard-own-row.ts).
interface LwcOwnRowApi {
    // Natural position of the sticky row in the standings, in viewport coordinates.
    slotTop(row: HTMLTableRowElement): number | null;
    // Room a row brought to the column heads (or the lower edge) needs
    // beside the held row.
    clearance(target: Element, edge?: "top" | "bottom"): number;
    // The held row's height while it is held under the column heads.
    heldTop(): number;
}

interface Window {
    LwcOwnRow?: LwcOwnRowApi;
}
