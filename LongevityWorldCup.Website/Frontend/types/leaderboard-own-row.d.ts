// The remembered athlete's held row (Frontend/leaderboard-own-row.ts).
interface LwcOwnRowApi {
    // Room a row brought to the column heads (or the lower edge) needs
    // beside the held row.
    clearance(target: Element, edge?: "top" | "bottom"): number;
}

interface Window {
    LwcOwnRow?: LwcOwnRowApi;
}
