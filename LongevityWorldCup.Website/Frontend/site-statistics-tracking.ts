(function () {
    "use strict";

    const endpoint = "/api/site-statistics/event";
    const sessionKey = "lwcSiteStatsSessionId";
    const firstTouchKey = "lwcSiteStatsFirstTouch";
    const sessionHeader = "X-LWC-Stats-Session";
    const googleKeyEventNames = new Set<string>([
        "calculator_result_generated",
        "application_submit_succeeded",
        "challenge_signup_succeeded"
    ]);
    const originalFetch = window.fetch ? window.fetch.bind(window) : null;
    const pageStartedAt = now();
    const sentOnce = new Set<string>();
    const sentGoogleKeyEvents = new Set<string>();
    const trackedPageViews = new Set<string>();
    const completedFields = new Set<string>();
    const touchedFields = new Set<string>();
    let lastRequiredProgress = -1;
    let lastCheckInKind = "scored";
    // These fallbacks last for this document. Cross-page attribution requires sessionStorage.
    let sessionId: string | null = null;
    let firstTouch: StoredFirstTouch | null = null;

    interface StoredFirstTouch {
        landingRoute: string;
        firstReferrerDomain: string;
        firstSource: string;
        firstCampaign: string;
        firstUtmSource: string;
        firstUtmMedium: string;
        firstUtmCampaign: string;
        firstUtmTerm: string;
        firstUtmContent: string;
    }

    interface EventBoardClickMetadata extends LwcSiteStatisticsMetadata {
        targetKind: string;
    }

    interface ObservedFetch {
        component: string;
        step: string;
        successEvent(response: Response): string | null;
        failureEvent: string;
    }

    type RequiredCalculatorControl = HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement;
    type FetchArguments = [input: RequestInfo | URL, init?: RequestInit];

    function now(): number {
        return typeof performance !== "undefined" && performance.now ? performance.now() : Date.now();
    }

    function safe<TResult>(fn: () => TResult): TResult | null {
        try { return fn(); } catch (_) { return null; }
    }

    function listen<TEvent extends Event = Event>(
        target: EventTarget | null,
        type: string,
        handler: (event: TEvent) => void,
        options?: AddEventListenerOptions | boolean
    ): void {
        if (!target || typeof target.addEventListener !== "function") return;
        safe(() => {
            target.addEventListener(type, event => {
                safe(() => handler(event as TEvent));
            }, options);
        });
    }

    function createSessionId(): string {
        const uuid = safe(() => crypto.randomUUID());
        if (uuid) return uuid;

        const randomBytes = safe(() => crypto.getRandomValues(new Uint8Array(16)));
        if (randomBytes) {
            return Array.from(randomBytes, value => value.toString(16).padStart(2, "0")).join("");
        }

        return `${Date.now().toString(36)}-${Math.round(now() * 1000).toString(36)}`;
    }

    function getSessionId(): string {
        if (sessionId) return sessionId;
        const existing = safe(() => sessionStorage.getItem(sessionKey));
        if (existing && /^[a-z0-9-]{1,64}$/i.test(existing)) return sessionId = existing;
        const id = createSessionId();
        safe(() => sessionStorage.setItem(sessionKey, id));
        return sessionId = id;
    }

    const calculatorPrefillKeys = new Set([
        "year", "month", "day", "date", "albgl", "alpul", "creatumoll", "crpmgl", "glummoll", "lympc", "mcvfl", "rdwpc",
        "wbc1000cellsul", "neutrophilpc", "monocytepc", "rbc10e12l", "mchpg", "altul", "ggtul", "ureammoll",
        "cystatincmgl", "hba1cmmolmol", "cholesterolmmoll", "apoa1gl", "shbgnmoll", "vitamindnmoll"
    ]);

    function analyticsRoute(url: URL): string {
        const path = url.pathname;
        if (/@|%40/i.test(path) || path.length > 160) return "";
        // Keep entry-mode diagnostics, never transmit calculator values or arbitrary query strings.
        if (!url.search || !/\/(?:pheno|bortz)-age(?:\.html)?$/i.test(path)) return path;

        let fake: string | undefined;
        let update: string | undefined;
        let discount = false;
        let prefilled = false;
        for (const [name, value] of url.searchParams) {
            const key = name.toLowerCase();
            if (key === "fake") fake ??= value;
            else if (key === "update") update ??= value;
            else if (key === "discount" || key === "freepass") discount = true;
            else if (calculatorPrefillKeys.has(key)) prefilled = true;
        }
        const enabled = (value?: string) => value !== undefined && !/^(0|false)$/i.test(value);
        if (enabled(fake)) return `${path}?fake=1`;
        if (enabled(update)) return `${path}?update=1`;
        if (discount) return `${path}?discount=present`;
        if (prefilled) return `${path}?Year=present`;
        return path;
    }

    function campaignToken(value: unknown): string {
        if (typeof value !== "string") return "";
        const cleaned = safeToken(value, 96);
        return value.trim() === cleaned ? cleaned : "";
    }

    const campaignKeys = new Set(["campaign", "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content"]);

    function currentPage() {
        const url = new URL(window.location.href);
        const campaign = new Map<string, string>();
        let hasCampaign = false;
        // Keep the first value even when it fails validation. Later copies must not replace it.
        for (const [name, value] of url.searchParams) {
            const key = name.toLowerCase();
            if (!campaignKeys.has(key) || campaign.has(key)) continue;
            const token = campaignToken(value);
            campaign.set(key, token);
            if (token) hasCampaign = true;
        }
        const host = referrerDomain();
        return {
            route: analyticsRoute(url),
            referrerDomain: host,
            source: source(host, hasCampaign),
            campaign
        };
    }

    function flowFromPath(): string {
        const path = window.location.pathname.toLowerCase();
        if (path.includes("bortz-age") || path === "/bortz-age") return "bortz";
        if (path.includes("pheno-age") || path === "/pheno-age") return "pheno";
        if (path.includes("join-game") || path === "/join") return "onboarding";
        if (path.includes("convergence") || path === "/apply") return "application";
        if (path.includes("application-review") || path === "/review") return "application";
        if (path.includes("proof-upload") || path === "/proofs") return "application";
        if (path.includes("longevitymaxxing")) return "challenge";
        return "site";
    }

    function isReviewSource(value: string | null): boolean {
        return value === "proof-upload" || value === "edit-profile";
    }

    function hasApplicationReviewContext(): boolean {
        return !!safe(() => {
            const params = new URLSearchParams(window.location.search);
            return sessionStorage.getItem("pendingPaymentInvoice") ||
                localStorage.getItem("pendingPaymentInvoicePersistent") ||
                isReviewSource(params.get("from")) ||
                isReviewSource(sessionStorage.getItem("came-from")) ||
                sessionStorage.getItem("contactEmail") ||
                localStorage.getItem("contactEmail");
        });
    }

    function deviceClass(): string {
        const ua = navigator.userAgent || "";
        if (/ipad|tablet/i.test(ua)) return "tablet";
        if (/mobi|android|iphone/i.test(ua)) return "mobile";
        return "desktop";
    }

    function browserFamily(): string {
        const ua = navigator.userAgent || "";
        if (/Edg\//.test(ua)) return "Edge";
        if (/Chrome\//.test(ua)) return "Chrome";
        if (/Firefox\//.test(ua)) return "Firefox";
        if (/Safari\//.test(ua)) return "Safari";
        return "other";
    }

    function referrerDomain(): string {
        return safe(() => document.referrer ? new URL(document.referrer).hostname.toLowerCase() : "") || "";
    }

    function isInternalReferrer(host: string): boolean {
        if (!host) return false;
        const normalizedHost = String(host).toLowerCase().replace(/^www\./, "");
        const currentHost = safe(() => window.location.hostname.toLowerCase().replace(/^www\./, "")) || "";
        return normalizedHost === currentHost || normalizedHost === "longevityworldcup.com";
    }

    function isEmailReferrer(host: string): boolean {
        if (!host) return false;
        const normalizedHost = String(host).toLowerCase();
        return normalizedHost === "com.google.android.gm"
            || /^mail\./i.test(normalizedHost)
            || /\.mail\./i.test(normalizedHost)
            || /gmail|outlook|hotmail|protonmail|proton\.me|fastmail|icloud|mail\.yahoo|yahoomail/i.test(normalizedHost);
    }

    function source(host: string, hasCampaign: boolean): string {
        if (!host) return hasCampaign ? "campaign" : "direct";
        if (isInternalReferrer(host)) return "internal";
        if (isEmailReferrer(host)) return "email";
        if (/google|bing|duckduckgo|yahoo|brave|search/i.test(host)) return "search";
        if (/x\.com|twitter|facebook|instagram|threads|youtube|linkedin|reddit|slack/i.test(host)) return "social";
        return "referral";
    }

    function restoreFirstTouch(value: string): StoredFirstTouch | null {
        const parsed: unknown = JSON.parse(value);
        if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) return null;
        const touch = parsed as Partial<Record<keyof StoredFirstTouch, unknown>>;
        if (typeof touch.landingRoute !== "string" || !touch.landingRoute.startsWith("/") || touch.landingRoute.startsWith("//")) return null;

        // This object travels in both the event body and a header on same-origin API
        // calls. Restore only the fields we collect, including from older sessions.
        const domain = touch.firstReferrerDomain;
        return {
            landingRoute: analyticsRoute(new URL(touch.landingRoute, window.location.origin)),
            firstReferrerDomain: typeof domain === "string" && /^[a-z0-9._-]{1,253}$/i.test(domain) ? domain : "",
            firstSource: campaignToken(touch.firstSource),
            firstCampaign: campaignToken(touch.firstCampaign),
            firstUtmSource: campaignToken(touch.firstUtmSource),
            firstUtmMedium: campaignToken(touch.firstUtmMedium),
            firstUtmCampaign: campaignToken(touch.firstUtmCampaign),
            firstUtmTerm: campaignToken(touch.firstUtmTerm),
            firstUtmContent: campaignToken(touch.firstUtmContent)
        };
    }

    function captureFirstTouch(): StoredFirstTouch {
        const page = currentPage();
        const campaign = page.campaign;
        return {
            landingRoute: page.route,
            firstReferrerDomain: page.referrerDomain,
            firstSource: page.source,
            firstCampaign: campaign.get("campaign") || campaign.get("utm_campaign") || "",
            firstUtmSource: campaign.get("utm_source") || "",
            firstUtmMedium: campaign.get("utm_medium") || "",
            firstUtmCampaign: campaign.get("utm_campaign") || "",
            firstUtmTerm: campaign.get("utm_term") || "",
            firstUtmContent: campaign.get("utm_content") || ""
        };
    }

    function getFirstTouch(): StoredFirstTouch {
        if (firstTouch) return firstTouch;
        const existing = safe(() => sessionStorage.getItem(firstTouchKey));
        const saved = existing ? safe(() => restoreFirstTouch(existing)) : null;
        const touch = saved ?? captureFirstTouch();
        safe(() => sessionStorage.setItem(firstTouchKey, JSON.stringify(touch)));
        return firstTouch = touch;
    }

    function trackGoogleKeyEvent(eventName: string | null): void {
        if (!eventName || !googleKeyEventNames.has(eventName) || sentGoogleKeyEvents.has(eventName)) return;

        safe(() => {
            const googleTag = Reflect.get(window, "gtag");
            if (typeof googleTag !== "function") return;

            Reflect.apply(googleTag, window, ["event", eventName]);
            sentGoogleKeyEvents.add(eventName);
        });
    }

    function track(eventName: string | null, options?: LwcSiteStatisticsTrackOptions): void {
        safe(() => {
            if (!eventName) return;
            trackGoogleKeyEvent(eventName);
            if (!originalFetch) return;
            const firstTouch = getFirstTouch();
            const page = currentPage();
            const payload = Object.assign({
                eventName,
                sessionId: getSessionId(),
                flow: flowFromPath(),
                route: page.route,
                durationMs: Math.max(0, Math.round(now() - pageStartedAt)),
                deviceClass: deviceClass(),
                browserFamily: browserFamily(),
                referrerDomain: page.referrerDomain,
                source: page.source,
                landingRoute: firstTouch.landingRoute,
                firstReferrerDomain: firstTouch.firstReferrerDomain,
                firstSource: firstTouch.firstSource,
                firstCampaign: firstTouch.firstCampaign,
                firstUtmSource: firstTouch.firstUtmSource,
                firstUtmMedium: firstTouch.firstUtmMedium,
                firstUtmCampaign: firstTouch.firstUtmCampaign,
                firstUtmTerm: firstTouch.firstUtmTerm,
                firstUtmContent: firstTouch.firstUtmContent
            }, options || {});

            const body = JSON.stringify(payload);
            if (navigator.sendBeacon && body.length < 60000) {
                const blob = new Blob([body], { type: "application/json" });
                if (navigator.sendBeacon(endpoint, blob)) return;
            }

            originalFetch(endpoint, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body,
                keepalive: body.length < 60000
            }).catch(() => {});
        });
    }

    function trackOnce(key: string, eventName: string, options?: LwcSiteStatisticsTrackOptions): void {
        if (sentOnce.has(key)) return;
        sentOnce.add(key);
        track(eventName, options);
    }

    function isIgnoredClientErrorMessage(message: unknown): boolean {
        message = String(message || "").trim();
        return message === "ResizeObserver loop completed with undelivered notifications." ||
            message === "ResizeObserver loop completed with undelivered notifications" ||
            message === "ResizeObserver loop limit exceeded";
    }

    function errorName(error: unknown, fallback: string): string {
        if (typeof error !== "object" || error === null || !("name" in error)) return fallback;
        return typeof error.name === "string" && error.name ? error.name : fallback;
    }

    function isSameOriginFetch(input: RequestInfo | URL): boolean {
        const raw = safe(() => input instanceof Request ? input.url : input) || "";
        const parsed = safe(() => new URL(String(raw), window.location.href));
        return !!parsed && parsed.origin === window.location.origin && parsed.pathname.indexOf("/api/") === 0;
    }

    function withStatsSessionHeader(args: IArguments): IArguments | FetchArguments {
        const input = args[0] as RequestInfo | URL;
        const suppliedInit = args[1] as RequestInit | undefined;
        if (!args.length || typeof Headers === "undefined" || !isSameOriginFetch(input)) {
            return args;
        }

        const init: RequestInit = suppliedInit ? Object.assign({}, suppliedInit) : {};
        const headers = new Headers(init.headers || (typeof Request !== "undefined" && input instanceof Request ? input.headers : undefined));
        if (!headers.has(sessionHeader)) headers.set(sessionHeader, getSessionId());
        if (!headers.has("X-LWC-Stats-First-Touch")) {
            headers.set("X-LWC-Stats-First-Touch", encodeURIComponent(JSON.stringify(getFirstTouch())));
        }
        init.headers = headers;

        if (typeof Request !== "undefined" && input instanceof Request) {
            return [new Request(input, init)];
        }

        return [input, init];
    }

    function fieldKey(el: EventTarget | null): string {
        if (!el) return "unknown";
        const element = el as Element & { id?: string; name?: string };
        return element.id || element.name || element.getAttribute("aria-label") || "unknown";
    }

    function isRequiredCalculatorControl(target: EventTarget | null): target is RequiredCalculatorControl {
        return target instanceof HTMLInputElement ||
            target instanceof HTMLSelectElement ||
            target instanceof HTMLTextAreaElement;
    }

    function safeFieldKey(el: EventTarget | null): string {
        const key = fieldKey(el);
        if (/email|name|token|note|why|media|link/i.test(key)) return "private_field";
        return key;
    }

    function safeToken(value: unknown, maxLength?: number): string {
        const text = String(value || "").trim();
        if (!text) return "";
        if (/@|https?:\/\/|data:|secret|bearer|password|token/i.test(text)) return "";
        return text
            .slice(0, maxLength || 96)
            .replace(/[^\w./:$ -]/g, "")
            .trim();
    }

    function fileTypeBucket(file: File | null | undefined): string {
        const type = String(file && file.type || "").toLowerCase();
        const name = String(file && file.name || "").toLowerCase();
        if (type === "application/pdf" || name.endsWith(".pdf")) return "pdf";
        if (name.endsWith(".heic") || name.endsWith(".heif")) return "heic_heif";
        if (type.startsWith("image/")) return "image";
        return "unsupported";
    }

    function fileSizeBucket(file: File | null | undefined): string {
        const size = Number(file && file.size);
        if (!Number.isFinite(size)) return "unknown";
        if (size < 500 * 1024) return "under_500kb";
        if (size < 2 * 1024 * 1024) return "500kb_to_2mb";
        if (size < 5 * 1024 * 1024) return "2mb_to_5mb";
        if (size < 10 * 1024 * 1024) return "5mb_to_10mb";
        return "over_10mb";
    }

    function countBucket(count: number): string {
        if (count <= 0) return "0";
        if (count <= 2) return "1_2";
        if (count <= 5) return "3_5";
        if (count <= 10) return "6_10";
        if (count <= 30) return "11_30";
        return "over_30";
    }

    function amountBucket(raw: unknown): string {
        const value = Number(raw);
        if (!Number.isFinite(value)) return "unknown";
        if (value <= 0) return "$0";
        if (value < 50) return "$1_49";
        if (value < 100) return "$50_99";
        if (value < 300) return "$100_299";
        if (value < 1000) return "$300_999";
        return "$1000_plus";
    }

    function ageReductionBucketFromText(text: string | null | undefined): string {
        const value = Number(String(text || "").replace(/[^\d+.-]/g, ""));
        if (!Number.isFinite(value)) return "unknown";
        const reduction = String(text || "").includes("-") ? Math.abs(value) : -value;
        if (reduction < 0) return "below_0";
        if (reduction < 5) return "0_to_5";
        if (reduction < 10) return "5_to_10";
        if (reduction < 20) return "10_to_20";
        return "20_plus";
    }

    function pathLower(): string {
        return String(window.location.pathname || "/").toLowerCase();
    }

    function queryValue(name: string): string {
        return safe(() => new URLSearchParams(window.location.search || "").get(name)) || "";
    }

    function pathSegmentAfter(prefix: string): string {
        const path = pathLower();
        if (!path.startsWith(prefix)) return "";
        return safeToken(decodeURIComponent(path.slice(prefix.length).split("/")[0] || ""), 64);
    }

    function currentAthleteSlug(): string {
        return pathSegmentAfter("/athlete/") || safeToken(queryValue("athlete"), 64);
    }

    function currentLeagueSlug(): string {
        const routeSlug = pathSegmentAfter("/league/");
        if (routeSlug) return routeSlug;
        const view = safeToken(queryValue("view"), 64);
        if (view) return view;
        const filters = safeToken(queryValue("filters"), 128);
        if (filters) return safeToken(filters.split(",")[0], 64);
        return pathLower() === "/leaderboard" ? "ultimate" : "";
    }

    function isHomepagePath(): boolean {
        const path = pathLower();
        return path === "/" || path === "/index.html";
    }

    function isEventBoardPath(): boolean {
        const path = pathLower();
        return path === "/events" || path.includes("/event-board/");
    }

    function eventBoardClickMetadata(target: Element): EventBoardClickMetadata {
        const link = target.closest<HTMLAnchorElement>("a[href]");
        const row = target.closest<HTMLTableRowElement>("tr.main-row");
        const href = link ? String(link.getAttribute("href") || "") : "";
        let targetKind = "event";
        if (link && link.classList.contains("view-all")) targetKind = "view_all";
        else if (link && (link.classList.contains("event-athlete-link") || href.startsWith("/athlete/"))) targetKind = "athlete";
        else if (href.startsWith("/league/") || href.includes("view=") || href.includes("filters=")) targetKind = "league";
        else if (link) targetKind = "link";

        const metadata: EventBoardClickMetadata = { targetKind };
        if (row && row.dataset.eventTypeName) metadata.eventType = safeToken(row.dataset.eventTypeName, 64);
        if (row && row.dataset.highlightSelection) metadata.highlightSelection = safeToken(row.dataset.highlightSelection, 64);
        if (row && row.dataset.primarySlug) metadata.primarySlug = safeToken(row.dataset.primarySlug, 64);
        return metadata;
    }

    function trackPublicPageViews(): void {
        if (isHomepagePath() && !currentAthleteSlug()) {
            const highlightsRoot = document.getElementById("events-root-index");
            if (highlightsRoot) {
                track("homepage_highlight_viewed", {
                    component: "homepage",
                    step: "highlights",
                    outcome: "viewed"
                });
            }
        }

        if (isEventBoardPath()) {
            track("event_viewed", {
                component: "event_board",
                outcome: "viewed"
            });
        }

        const athleteSlug = currentAthleteSlug();
        if (athleteSlug) {
            track("athlete_profile_viewed", {
                component: "athlete_profile",
                outcome: "viewed",
                metadata: { athleteSlug }
            });
        }

        const leagueSlug = currentLeagueSlug();
        if (leagueSlug) {
            track("league_viewed", {
                component: "leaderboard",
                outcome: "viewed",
                metadata: { league: leagueSlug }
            });
        }
    }

    function setupPageViews(): void {
        const pageViewKey = `${window.location.pathname.toLowerCase()}${window.location.search || ""}`;
        if (trackedPageViews.has(pageViewKey)) return;
        trackedPageViews.add(pageViewKey);

        const path = window.location.pathname.toLowerCase();
        if (flowFromPath() === "challenge") {
            track("challenge_page_viewed", { component: "challenge", outcome: "viewed" });
            const params = new URLSearchParams(window.location.search);
            if (params.has("confirm")) track("challenge_confirmation_link_opened", { component: "challenge", outcome: "opened" });
            if (params.has("token")) track("challenge_participant_page_opened", { component: "challenge", outcome: "opened" });
            if (params.has("stop")) track("challenge_stop_email_clicked", { component: "challenge", outcome: "clicked" });
            return;
        }

        if (flowFromPath() === "onboarding") {
            track("onboarding_entry_viewed", { component: "join_game", outcome: "viewed" });
            return;
        }

        if (path.includes("application-review") || path === "/review") {
            track("application_review_opened", { component: "application_review", outcome: "opened" });
            const hasContext = hasApplicationReviewContext();
            track(hasContext ? "application_review_context_found" : "application_review_context_missing", {
                component: "application_review",
                outcome: hasContext ? "found" : "missing"
            });
            return;
        }

        if (path.includes("convergence") || path === "/apply") {
            track("proof_flow_opened", { component: "application", outcome: "opened" });
            return;
        }

        if (path.includes("proof-upload") || path === "/proofs") {
            track("proof_flow_opened", { component: "application", outcome: "opened" });
            const hasBiomarkerData = !!safe(() => sessionStorage.getItem("biomarkerData"));
            track(hasBiomarkerData ? "biomarker_handoff_found" : "proof_flow_missing_handoff", {
                component: "handoff",
                outcome: hasBiomarkerData ? "found" : "missing"
            });
            return;
        }

        if (flowFromPath() === "pheno" || flowFromPath() === "bortz") {
            track("onboarding_page_viewed", { component: "calculator", outcome: "viewed" });
            track("calculator_form_visible", { component: "calculator", outcome: "visible" });
            return;
        }

        trackPublicPageViews();
        track("site_page_viewed", { component: "site", outcome: "viewed" });
    }

    function scheduleJoinPanelViewForCurrentRoute(): void {
        const enqueue: (callback: VoidFunction) => void = typeof queueMicrotask === "function"
            ? queueMicrotask
            : callback => { setTimeout(callback, 0); };

        enqueue(() => safe(trackJoinPanelViewForCurrentRoute));
    }

    function trackJoinPanelViewForCurrentRoute(): void {
        if (window.location.pathname.toLowerCase() === "/join") {
            setupPageViews();
        }
    }

    function setupSpaRouteTracking(): void {
        if (!window.history) return;

        (["pushState", "replaceState"] as const).forEach(method => {
            const original = window.history[method];
            if (typeof original !== "function") return;
            window.history[method] = function () {
                const result = original.apply(this, arguments as unknown as Parameters<History["pushState"]>);
                scheduleJoinPanelViewForCurrentRoute();
                return result;
            };
        });

        listen(window, "popstate", scheduleJoinPanelViewForCurrentRoute);
    }

    function setupCalculatorTracking(): void {
        const form = document.getElementById("phenoAgeForm") || document.getElementById("bortzAgeForm");
        if (!form) return;

        const required = Array.from(form.querySelectorAll<RequiredCalculatorControl>("input[required], select[required], textarea[required]"));

        function fieldHasRequiredValue(el: RequiredCalculatorControl): boolean {
            if (el instanceof HTMLInputElement && (el.type === "checkbox" || el.type === "radio")) return el.checked;
            return String(el.value || "").trim().length > 0;
        }

        function requiredProgressThreshold(): number {
            const pct = required.length ? Math.floor((completedFields.size / required.length) * 100) : 0;
            return pct >= 100 ? 100 : pct >= 75 ? 75 : pct >= 50 ? 50 : pct >= 25 ? 25 : 0;
        }

        function recordRequiredProgress(source: string): void {
            const threshold = requiredProgressThreshold();
            if (threshold <= lastRequiredProgress) return;

            lastRequiredProgress = threshold;
            track("calculator_required_progress_changed", {
                component: "calculator",
                step: "required_fields",
                outcome: "progress",
                metadata: {
                    progressBucket: String(threshold),
                    completionSource: source
                }
            });
            if (threshold === 100) {
                track("calculator_all_required_fields_completed", {
                    component: "calculator",
                    outcome: "completed",
                    metadata: { completionSource: source }
                });
            }
        }

        function recordFieldCompletion(el: RequiredCalculatorControl, source: string): boolean {
            const key = safeFieldKey(el);
            if (!fieldHasRequiredValue(el) || completedFields.has(key)) return false;

            completedFields.add(key);
            track("calculator_field_completed", {
                component: "calculator",
                step: key,
                outcome: "completed",
                metadata: { completionSource: source }
            });
            return true;
        }

        function scanRequiredFields(source: string): void {
            let changed = false;
            required.forEach(el => {
                if (recordFieldCompletion(el, source)) changed = true;
            });
            if (changed || completedFields.size > 0) recordRequiredProgress(source);
        }

        function recordUse(event: Event): void {
            if (!event.isTrusted) return;
            trackOnce(`calculator-used-${flowFromPath()}`, "calculator_used", { component: "calculator", outcome: "started" });
        }

        listen(form, "change", recordUse, true);
        listen(form, "submit", (event: Event) => {
            recordUse(event);
            scanRequiredFields("submit");
            track("calculator_started", { component: "calculator", outcome: "submitted" });
        }, true);

        listen(form, "invalid", (event: Event) => {
            track("calculator_validation_failed", {
                component: "calculator",
                step: safeFieldKey(event.target),
                outcome: "failed",
                errorCode: "browser_validation"
            });
        }, true);

        listen(form, "input", (event: Event) => {
            recordUse(event);
            if (isRequiredCalculatorControl(event.target) && required.includes(event.target)) {
                recordFieldCompletion(event.target, "input");
                recordRequiredProgress("input");
            }
        }, true);

        required.forEach(el => {
            listen(el, "focus", () => {
                const key = safeFieldKey(el);
                if (touchedFields.has(key)) return;
                touchedFields.add(key);
                track("calculator_field_touched", { component: "calculator", step: key, outcome: "touched" });
            }, { passive: true });

            listen(el, "change", () => {
                recordFieldCompletion(el, "change");
                recordRequiredProgress("change");
            }, { passive: true });
        });

        scanRequiredFields("initial");
        [250, 1000, 2500].forEach(delay => {
            setTimeout(() => safe(() => scanRequiredFields("autofill")), delay);
        });
        listen(window, "pageshow", () => scanRequiredFields("pageshow"));

        const result = document.getElementById("phenoAgeResult") || document.getElementById("bortzAgeResult");
        const rank = document.getElementById("phenoAgeRankPreview") || document.getElementById("bortzAgeRankPreview");
        const continueButton = document.getElementById("continueButton");
        if (continueButton) {
            listen(continueButton, "click", () => {
                track("calculator_continue_clicked", { component: "calculator", outcome: "clicked" });
                const paymentOffer = !!safe(() => sessionStorage.getItem("pendingPaymentOffer"));
                const biomarkerData = !!safe(() => sessionStorage.getItem("biomarkerData"));
                if (paymentOffer) track("payment_offer_stored", { component: "handoff", outcome: "stored" });
                if (biomarkerData) track("biomarker_handoff_stored", { component: "handoff", outcome: "stored" });
            }, { passive: true });
        }

        if (result) {
            const observer = new MutationObserver(() => {
                safe(() => {
                    if (!result.classList.contains("show")) return;
                    scanRequiredFields("result");
                    const yearsText = document.getElementById("yearsText");
                    trackOnce(`result-${flowFromPath()}`, "calculator_result_generated", {
                        component: "calculator",
                        outcome: "succeeded",
                        metadata: { ageReductionBucket: ageReductionBucketFromText(yearsText && yearsText.textContent) }
                    });
                });
            });
            observer.observe(result, { attributes: true, attributeFilter: ["class"] });
        }

        if (rank) {
            const observer = new MutationObserver(() => {
                safe(() => {
                    if (rank.hidden || !rank.textContent.trim()) return;
                    trackOnce(`rank-${flowFromPath()}`, "rank_preview_rendered", {
                        component: "rank_preview",
                        outcome: "rendered"
                    });
                });
            });
            observer.observe(rank, { childList: true, subtree: true, attributes: true, attributeFilter: ["hidden", "aria-busy"] });
        }
    }

    function setupProofTracking(): void {
        ["proofPicInput", "proofCameraInput", "profilePicInput", "profileCameraInput"].forEach(id => {
            const input = document.getElementById(id);
            if (!input) return;
            const fileInput = input as HTMLInputElement;
            listen(input, "change", () => {
                const files = Array.from(fileInput.files || []);
                const isProof = id.toLowerCase().includes("proof");
                const first = files[0];
                track(isProof ? "proof_files_selected" : "profile_picture_started", {
                    component: isProof ? "proof_upload" : "profile_picture",
                    outcome: files.length ? "selected" : "empty",
                    metadata: {
                        fileCountBucket: countBucket(files.length),
                        fileTypeBucket: fileTypeBucket(first),
                        fileSizeBucket: fileSizeBucket(first),
                        sourceControl: id
                    }
                });
            }, { passive: true });
        });

        listen(document.getElementById("uploadProofButton"), "click", () => {
            track("proof_upload_clicked", { component: "proof_upload", outcome: "clicked" });
        }, { passive: true });
        listen(document.getElementById("takeProofPhotoButton"), "click", () => {
            track("proof_camera_clicked", { component: "proof_upload", outcome: "clicked" });
        }, { passive: true });
        listen(document.getElementById("nextButton"), "click", () => {
            const applyDetailsVisible = document.getElementById("applyDetails")?.style.display !== "none";
            if (applyDetailsVisible) {
                track("application_submit_clicked", { component: "application", outcome: "clicked" });
            }
        }, { passive: true });
    }

    function setupApplicationStageTracking(): void {
        if (window.location.pathname === "/apply" || window.location.pathname.endsWith("/convergence.html")) {
            const form = document.getElementById("inputForm");
            const recordStart = (event: Event): void => {
                if (!event.isTrusted) return;
                trackOnce("application-started", "application_started", { component: "application", outcome: "started" });
            };
            listen(form, "input", recordStart, true);
            listen(form, "change", recordStart, true);
        }
        const path = pathLower();
        if (path !== "/apply" && !path.includes("convergence")) return;

        const stageSteps: Readonly<Record<string, string>> = {
            "1": "identity",
            "2": "motivation",
            "3": "price-and-privacy",
            "4": "profile-picture",
            "5": "proof",
            "6": "final-details",
            "7": "contact-email"
        };
        const recordCurrentStage = (): void => {
            const stageNumber = document.body?.dataset.convergenceStage;
            if (!stageNumber) return;
            const step = stageSteps[stageNumber];
            if (!step) return;

            trackOnce(`application-stage-${step}`, "application_stage_reached", {
                component: "application",
                step,
                outcome: "reached",
                metadata: { stageNumber }
            });
        };

        recordCurrentStage();
        if (!document.body) return;

        const observer = new MutationObserver(recordCurrentStage);
        observer.observe(document.body, {
            attributes: true,
            attributeFilter: ["data-convergence-stage"]
        });
    }

    function setupJoinGameTracking(): void {
        function joinTrackControls(controlIds: readonly string[], fallbackSelector: string): Element[] {
            const controls: Element[] = [];
            controlIds.forEach(controlId => {
                const control = document.getElementById(controlId);
                if (control && !controls.includes(control)) controls.push(control);
            });

            const fallback = document.querySelector(fallbackSelector);
            if (fallback && !controls.includes(fallback)) controls.push(fallback);
            return controls;
        }

        const amateurControls = joinTrackControls(
            ["joinStartAmateurBtn", "joinMobileStartAmateurBtn"],
            "[onclick*='startAmateurApplication']");
        const proControls = joinTrackControls(
            ["joinGoProButton", "joinMobileGoProButton"],
            "[onclick*='startProApplication']");
        const challenge = document.getElementById("joinStartChallengeLink");
        amateurControls.forEach(amateur => {
            listen(amateur, "click", () => {
                track("onboarding_clock_selected", {
                    flow: "pheno",
                    component: "join_game",
                    step: "amateur",
                    outcome: "selected",
                    metadata: { track: "amateur" }
                });
            }, { passive: true });
        });
        proControls.forEach(pro => {
            listen(pro, "click", () => {
                track("onboarding_clock_selected", {
                    flow: "bortz",
                    component: "join_game",
                    step: "pro",
                    outcome: "selected",
                    metadata: { track: "pro" }
                });
            }, { passive: true });
        });
        listen(challenge, "click", () => {
            track("onboarding_challenge_selected", {
                flow: "challenge",
                component: "join_game",
                step: "challenge",
                outcome: "selected",
                metadata: { track: "challenge" }
            });
        }, { passive: true });

        document.querySelectorAll<HTMLDetailsElement>(".biomarker-disclosure, .play-join-biomarkers details").forEach(details => {
            listen(details, "toggle", () => {
                if (!details.open) return;
                const isPro = !!details.closest(".track-card.pro, .play-join-card--pro");
                track("onboarding_biomarker_requirements_opened", {
                    flow: isPro ? "bortz" : "pheno",
                    component: "join_game",
                    step: "biomarkers",
                    outcome: "opened",
                    metadata: { track: isPro ? "pro" : "amateur" }
                });
            });
        });
    }

    function setupChallengeTracking(): void {
        const signupForm = document.getElementById("lmxSignupForm");
        if (!signupForm) return;

        listen(signupForm, "input", (event: Event) => {
            const target = event.target;
            if (!(target instanceof HTMLElement)) return;
            if (target.id === "lmxSignupEmail") {
                trackOnce("challenge-signup-started", "challenge_signup_started", { component: "signup", outcome: "started" });
                return;
            }
            if (target.id === "lmxSignupName") {
                trackOnce("challenge-username-completed", "challenge_username_completed", { component: "signup", outcome: "completed" });
                return;
            }
        }, { passive: true });

        listen(signupForm, "invalid", (event: Event) => {
            const key = safeFieldKey(event.target);
            track(key === "lmxSignupEmail" ? "challenge_email_validation_failed" : "challenge_signup_validation_failed", {
                component: "signup",
                step: key,
                outcome: "failed",
                errorCode: "browser_validation"
            });
        }, true);

        listen(signupForm, "submit", () => {
            track("challenge_signup_submitted", { component: "signup", outcome: "submitted" });
        }, true);

        document.querySelectorAll<HTMLInputElement>("[name='lmxSignupIdentity']").forEach(input => {
            listen(input, "change", () => {
                track("challenge_identity_selected", {
                    component: "signup",
                    step: "identity",
                    outcome: "selected",
                    metadata: { identityMode: input.value === "athlete" ? "athlete" : "participant" }
                });
            }, { passive: true });
        });

        listen(document.getElementById("lmxSignupAthlete"), "input", () => {
            trackOnce("challenge-athlete-search-started", "challenge_athlete_search_started", { component: "signup", step: "athlete_search", outcome: "started" });
        }, { passive: true });
        listen(document, "mousedown", (event: MouseEvent) => {
            const option = event.target instanceof Element
                ? event.target.closest("#lmxSignupAthlete-autocomplete-list .lmx-athlete-option")
                : null;
            if (!option) return;
            track("challenge_athlete_search_result_selected", {
                component: "signup",
                step: "athlete_search",
                outcome: "selected"
            });
        }, true);
        listen(document.getElementById("lmxSignupTimeZoneButton"), "click", () => {
            track("challenge_timezone_picker_opened", { component: "signup", step: "timezone", outcome: "opened" });
        }, { passive: true });
        listen(document.getElementById("lmxSignupTimeZoneSearch"), "input", () => {
            trackOnce("challenge-timezone-searched", "challenge_timezone_searched", { component: "signup", step: "timezone", outcome: "searched" });
        }, { passive: true });
        listen(document.getElementById("lmxSignupTimeZone"), "change", () => {
            track("challenge_timezone_selected", { component: "signup", step: "timezone", outcome: "selected" });
        }, { passive: true });

        listen(document, "submit", (event: SubmitEvent) => {
            const form = event.target;
            if (!(form instanceof HTMLFormElement) || !form.classList.contains("lmx-checkin-card")) return;
            const day = Number(form.dataset.day || form.querySelector<HTMLInputElement>("[name='challengeDay']")?.value);
            const practice = !!form.querySelector(".lmx-practice-note");
            lastCheckInKind = practice ? "practice" : "scored";
            track(practice ? "challenge_practice_checkin_started" : "challenge_scored_checkin_started", {
                component: "checkin",
                step: Number.isFinite(day) ? `day_${day}` : "day_unknown",
                outcome: "started",
                metadata: { checkinKind: practice ? "practice" : "scored" }
            });
        }, true);

    }

    function setupPublicContentTracking(): void {
        listen(document, "click", (event: MouseEvent) => {
            if (event.defaultPrevented) return;
            if (event.button !== undefined && event.button !== 0) return;
            if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;

            const target = event.target;
            if (!(target instanceof Element)) return;

            const homepageRoot = target.closest("#events-root-index");
            if (homepageRoot) {
                const rowOrLink = target.closest("tr.main-row, a[href], button");
                if (!rowOrLink) return;
                track("homepage_highlight_clicked", {
                    component: "homepage",
                    step: "highlights",
                    outcome: "clicked",
                    metadata: eventBoardClickMetadata(target)
                });
                return;
            }

            const eventRoot = target.closest("#events-root, .event-board-page .events-board");
            if (eventRoot) {
                const link = target.closest("a[href]");
                if (!link) return;
                track("event_link_clicked", {
                    component: "event_board",
                    outcome: "clicked",
                    metadata: eventBoardClickMetadata(target)
                });
            }
        }, true);
    }

    function setupFetchTracking(): void {
        if (!originalFetch) return;

        window.fetch = function () {
            const args = safe(() => withStatsSessionHeader(arguments)) || arguments;
            const url = safe(() => String(args[0] instanceof Request ? args[0].url : args[0] || "")) || "";
            const started = now();
            const observed = safe(() => classifyFetch(url));
            let request;
            try {
                request = originalFetch.apply(this, args as unknown as Parameters<typeof originalFetch>);
            } catch (error) {
                safe(() => {
                    if (observed) {
                        track(observed.failureEvent, {
                            component: observed.component,
                            step: observed.step,
                            outcome: "failed",
                            errorCode: errorName(error, "fetch_failed"),
                            durationMs: Math.round(now() - started)
                        });
                    }
                });
                throw error;
            }

            return Promise.resolve(request).then(response => {
                safe(() => {
                    if (!observed) return;
                    track(observed.successEvent(response), {
                        component: observed.component,
                        step: observed.step,
                        outcome: response.ok ? "succeeded" : "failed",
                        errorCode: response.ok ? null : `http_${response.status}`,
                        durationMs: Math.round(now() - started)
                    });
                });
                return response;
            }, error => {
                safe(() => {
                    if (!observed) return;
                    track(observed.failureEvent, {
                        component: observed.component,
                        step: observed.step,
                        outcome: "failed",
                        errorCode: errorName(error, "network_failed"),
                        durationMs: Math.round(now() - started)
                    });
                });
                throw error;
            });
        };
    }

    function classifyFetch(url: string): ObservedFetch | null {
        if (!url || url.includes("/api/site-statistics/event")) return null;
        if (url.includes("/api/data/hypothetical-rank")) {
            track("rank_preview_requested", { component: "rank_preview", outcome: "requested" });
            return {
                component: "rank_preview",
                step: "hypothetical_rank",
                successEvent: (response: Response) => response.ok ? "rank_preview_rendered" : "rank_preview_failed",
                failureEvent: "rank_preview_failed"
            };
        }
        if (url.includes("/api/application/application")) {
            return {
                component: "application",
                step: "submit",
                successEvent: (response: Response) => response.ok ? null : "api_request_failed",
                failureEvent: "api_request_failed"
            };
        }
        if (url.includes("/api/application/payment-status")) {
            return {
                component: "application_review",
                step: "payment_status",
                successEvent: (response: Response) => response.ok ? "payment_status_checked" : "payment_status_failed",
                failureEvent: "payment_status_failed"
            };
        }
        if (url.includes("/api/longevitymaxxing/state")) {
            return {
                component: "challenge",
                step: "public_state",
                successEvent: (response: Response) => response.ok ? "challenge_public_state_loaded" : "api_request_failed",
                failureEvent: "api_request_failed"
            };
        }
        if (url.includes("/api/longevitymaxxing/signup")) {
            return {
                component: "signup",
                step: "submit",
                successEvent: (response: Response) => response.ok ? null : "api_request_failed",
                failureEvent: "api_request_failed"
            };
        }
        if (url.includes("/api/longevitymaxxing/participant")) {
            return {
                component: "challenge",
                step: "participant_state",
                successEvent: (response: Response) => response.ok ? "challenge_participant_state_loaded" : "challenge_participant_state_failed",
                failureEvent: "challenge_participant_state_failed"
            };
        }
        if (url.includes("/api/longevitymaxxing/check-in")) {
            return {
                component: "checkin",
                step: "submit",
                successEvent: (response: Response) => response.ok ? null : "api_request_failed",
                failureEvent: "api_request_failed"
            };
        }
        return null;
    }

    const siteStatisticsApi: LwcSiteStatisticsApi = {
        track,
        // Forms confirm their own receipts. The server already records these conversions locally.
        trackGoogleKeyEvent,
        amountBucket,
        fileSizeBucket,
        fileTypeBucket,
        countBucket
    };
    Reflect.set(window, "LwcSiteStats", siteStatisticsApi);

    // Capture the entry URL before SPA navigation or application requests can change it.
    safe(getFirstTouch);
    setupFetchTracking();
    setupSpaRouteTracking();
    listen(document, "DOMContentLoaded", () => {
        safe(setupPageViews);
        safe(setupJoinGameTracking);
        safe(setupCalculatorTracking);
        safe(setupProofTracking);
        safe(setupApplicationStageTracking);
        safe(setupChallengeTracking);
        safe(setupPublicContentTracking);
    });
    listen(window, "error", (event: ErrorEvent) => {
        const message = event && event.message ? String(event.message) : "";
        if (isIgnoredClientErrorMessage(message)) return;
        track("client_error_observed", {
            component: "client",
            outcome: "failed",
            errorCode: message ? message.slice(0, 80) : "error"
        });
    });
})();
