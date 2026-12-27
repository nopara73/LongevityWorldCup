interface EventsTableOptions {
    useSharedEvents?: boolean;
    sameTab?: boolean;
    story?: { root: HTMLElement; head: number; tail: number; retry: () => void };
}

interface AthleteHighlightsApi {
    show(slug: string): void;
    reset(): void;
}

interface Window {
    loadEventsTable?: (maxRows: number | null, showViewAll: boolean, athleteId: string | null, linkNames: boolean, options?: EventsTableOptions) => Promise<void>;
    LwcAthleteHighlights?: AthleteHighlightsApi;
}
