interface EventsTableOptions {
    useSharedEvents?: boolean;
    sameTab?: boolean;
    story?: { head: number; tail: number };
}

interface AthleteHighlightsApi {
    show(slug: string): void;
    reset(): void;
}

interface Window {
    loadEventsTable?: (maxRows: number | null, showViewAll: boolean, athleteId: string | null, linkNames: boolean, options?: EventsTableOptions) => Promise<void>;
    callScoped?: (root: string | Element, callback: () => void) => void;
    LwcAthleteHighlights?: AthleteHighlightsApi;
}
