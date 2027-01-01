/* badges.js
   Server-driven badge rendering only.
   IMPORTANT:
   - Competitive + editorial badges are rendered ONLY if the server includes them in athlete.Badges.
   - No client-side fallbacks for
   First applicants
   Season badges (S25, S26, ...)
   Pregnancy
   Host
   Perfect application
   - Perfect Guess remains local-only (user-specific, based on localStorage).
*/

/* =========================
   Legacy visuals (backgrounds)
   ========================= */
const LEGACY_BG = {
    default: "background: linear-gradient(135deg, #2a2a2a, #1e1e1e); border: 2px solid #333333;",
    medal: [
        "background: linear-gradient(135deg, #ffd700, #8b8000); border: 2px solid #8a6f00;", // Gold
        "background: linear-gradient(135deg, #c0c0c0, #696969); border: 2px solid #6e6e6e;", // Silver
        "background: linear-gradient(135deg, #cd7f32, #5c4033); border: 2px solid #6b3519;"  // Bronze
    ],
    pheno:        "background: linear-gradient(135deg, #3b82f6, #1d4ed8); border: 2px solid #1e40af;",
    bortz:        "background: linear-gradient(135deg, #22c55e, #15803d); border: 2px solid #166534;",
    liver:        "background: linear-gradient(135deg, #aa336a, #6e0f3c); border: 2px solid #4a0b27;",
    kidney:       "background: linear-gradient(135deg, #128fa1, #0e4d64); border: 2px solid #082c3a;",
    metabolic:    "background: linear-gradient(135deg, #ff9800, #9c5700); border: 2px solid #5c3200;",
    inflammation: "background: linear-gradient(135deg, #b71c1c, #7f0000); border: 2px solid #4a0000;",
    immune:       "background: linear-gradient(135deg, #43a047, #1b5e20); border: 2px solid #0d3a12;",
    vitaminD:     "background: linear-gradient(135deg, #f9a825, #f57f17); border: 2px solid #8d5b00;",
    phenoPace:    "background: linear-gradient(135deg, #3b82f6, #1d4ed8); border: 2px solid #1e40af;",
    bortzPace:    "background: linear-gradient(135deg, #22c55e, #15803d); border: 2px solid #166534;",
    personal:     "background: linear-gradient(135deg, #00bcd4, #006e7a); border: 2px solid #004f56;",
    black:        "background: linear-gradient(135deg, #2a2a2a, #1e1e1e); border: 2px solid #333333;"
};

// FontAwesome icon mapping (by server labels)
const BASE_ICONS: Readonly<Record<string, string>> = {
    'Age reduction': 'fa-bolt',
    'Chronological age – oldest': 'fa-infinity',
    'Chronological age – youngest': 'fa-baby',
    'Pheno Age – lowest': 'fa-feather',
    'Bortz Age – lowest': 'fa-feather-pointed',
    'Pheno pace of aging': 'fa-gauge-simple-high',
    'Bortz pace of aging': 'fa-gauge-high',
    'Most submissions': 'fa-skull-crossbones',
    '≥2 submissions': 'fa-calendar-check',
    'Crowd – most guessed': 'fa-users',
    'Crowd – age gap (chrono−crowd)': 'fa-user-ninja',
    'Crowd Age – lowest': 'fa-baby',
    'Pheno Age best improvement': 'fa-clock',
    'Bortz Age best improvement': 'fa-clock',
    'Best domain – liver': 'fa-droplet',
    'Best domain – kidney': 'fa-toilet',
    'Best domain – metabolic': 'fa-fire',
    'Best domain – inflammation': 'fa-temperature-three-quarters',
    'Best domain – immune': 'fa-virus',
    'Best domain – vitamin D': 'fa-sun',
    'Podcast': 'fa-microphone',
    'First applicants': 'fa-dove',
    'Pregnancy': 'fa-baby-carriage',
    'Host': 'fa-house',
    'Perfect application': 'fa-ruler'
};

interface BadgeTooltipOptions {
    readonly suppressValues?: boolean;
}

interface RenderedBadgeItem {
    readonly order: number;
    readonly searchText: string;
    readonly ariaLabel?: string;
    readonly html: string;
}

function canonicalizeBadgeLabel(label: unknown): string {
    const normalized = String(label || '')
        .replace(/â€“/g, '-')
        .replace(/[–—]/g, '-')
        .trim();

    const aliases: Readonly<Record<string, string>> = {
        'Age Reduction': 'Age reduction',
        'Chronological Age - Oldest': 'Chronological age – oldest',
        'Chronological Age - Youngest': 'Chronological age – youngest',
        'PhenoAge - Lowest': 'Pheno Age – lowest',
        'PhenoAge - lowest': 'Pheno Age – lowest',
        'PhenoAge Best Improvement': 'Pheno Age best improvement',
        'Bortz Age - Lowest': 'Bortz Age – lowest',
        'Bortz Age Best Improvement': 'Bortz Age best improvement',
        'Pheno Pace of Aging': 'Pheno pace of aging',
        'Bortz Pace of Aging': 'Bortz pace of aging',
        'Most Submissions': 'Most submissions',
        '>=2 Submissions': '≥2 submissions',
        '≥2 Submissions': '≥2 submissions',
        'Crowd - Most Guessed': 'Crowd – most guessed',
        'Crowd - Age Gap (Chrono−Crowd)': 'Crowd – age gap (chrono−crowd)',
        'Crowd Age - lowest': 'Crowd Age – lowest',
        'Crowd Age - Lowest': 'Crowd Age – lowest',
        'Crowd - Lowest Crowd Age': 'Crowd Age – lowest',
        'Crowd - lowest crowd age': 'Crowd Age – lowest',
        'First Applicants': 'First applicants',
        'Perfect Application': 'Perfect application'
    };

    const alias = aliases[normalized];
    if (alias) return alias;
    if (normalized.startsWith('Best Domain - ')) {
        const domain = normalized.slice('Best Domain - '.length).trim();
        return 'Best domain – ' + (domain === 'Vitamin D' ? 'vitamin D' : domain.toLowerCase());
    }
    return normalized.replace(/ - /g, ' – ');
}

// Normalized getters (support server PascalCase and possible legacy camelCase)
function getLabel(b: ServerBadge): string { return canonicalizeBadgeLabel(b.BadgeLabel || b.Label || ''); }
function getCat(b: ServerBadge): string { return String(b.LeagueCategory || b.Category || 'Global'); }
function getVal(b: ServerBadge): unknown { return b.LeagueValue ?? b.Value ?? null; }
function getPlace(b: ServerBadge): number | null { return (typeof b.Place === 'number') ? b.Place : null; }

function isCrowdMedalLabel(label: string): boolean {
    return label === 'Crowd – most guessed' || label === 'Crowd – age gap (chrono−crowd)' || label === 'Crowd Age – lowest';
}

function isSeasonBadgeLabel(label: unknown): boolean {
    return /^S\d{2}$/i.test(String(label || '').trim());
}

function getSeasonBadgeYear(label: unknown): number | null {
    const match = /^S(\d{2})$/i.exec(String(label || '').trim());
    if (!match) return null;
    return 2000 + Number(match[1]);
}

function capitalizeBadgeTooltipPrefix(tooltip: unknown): string {
    const text = String(tooltip || '');
    const colonIndex = text.indexOf(':');
    if (colonIndex < 0) return text;

    const prefix = text.slice(0, colonIndex).replace(/(^|[\s·–—-])([a-z])/g, (_, boundary, letter) => {
        return boundary + letter.toUpperCase();
    });
    return prefix + text.slice(colonIndex);
}

function getSeasonBadgeTag(label: unknown): string {
    const year = getSeasonBadgeYear(label);
    return year ? `LWC${String(year).slice(-2)}` : String(label || '').trim().toUpperCase();
}

function escapeAttr(value: unknown): string {
    return String(value ?? '')
        .replace(/&/g, '&amp;')
        .replace(/"/g, '&quot;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;');
}

function styleWithBadgeVars(style: string): string {
    const raw = String(style || '');
    const match = /background\s*:\s*([^;]+);?/i.exec(raw);
    return match ? `${raw}--badge-bg:${match[1]};` : raw;
}

function getAthleteProfileSlug(athlete: BadgeAthlete | null | undefined): string {
    if (window.LwcGuessState) {
        return window.LwcGuessState.getAthleteSlug(athlete);
    }

    const explicitSlug = athlete && (athlete.AthleteSlug || athlete.athleteSlug || athlete.Slug || athlete.slug);
    const raw = explicitSlug || (athlete && (athlete.name || athlete.Name || athlete.displayName || athlete.DisplayName));
    if (!raw) return '';

    if (typeof window.slugifyName === 'function') {
        return window.slugifyName(String(raw).replace(/_/g, '-'), false);
    }

    let s = String(raw).toLowerCase();
    try { s = s.normalize('NFKD'); } catch (_) {}
    return s.replace(/[^\w]+/g, '-').replace(/^-+|-+$/g, '');
}

function getAthleteProfileUrl(athlete: BadgeAthlete | null | undefined): string {
    const slug = getAthleteProfileSlug(athlete);
    return slug ? `/athlete/${encodeURIComponent(slug)}` : '';
}

function getBadgeFamilyClass(b: ServerBadge): string {
    const label = getLabel(b);
    const place = getPlace(b);

    if (typeof label === 'string' && label.startsWith('Best domain')) {
        return 'badge-family-domain';
    }

    if (
        label === 'Pheno pace of aging' ||
        label === 'Bortz pace of aging' ||
        label === 'Pheno Age best improvement' ||
        label === 'Bortz Age best improvement'
    ) {
        return 'badge-family-pace';
    }

    if (
        label === 'Age reduction' ||
        isCrowdMedalLabel(label) ||
        label === 'Chronological age – oldest' ||
        label === 'Chronological age – youngest' ||
        label === 'Pheno Age – lowest' ||
        label === 'Bortz Age – lowest' ||
        (isSeasonBadgeLabel(label) && place)
    ) {
        return 'badge-family-rank';
    }

    return 'badge-family-utility';
}

// Choose proper icon; override special cases
function pickIconForServerBadge(b: ServerBadge): string {
    const label = getLabel(b);
    const cat = (getCat(b) || '').toLowerCase();
    const place = getPlace(b);
    const val = getVal(b);

    if (label === 'Age reduction' && (cat === 'global' || cat === 'amateur') && place) {
        if (place === 1) return 'fa-crown';
        if (place === 2) return 'fa-medal';
        if (place === 3) return 'fa-award';
    }

    if (label === 'Age reduction' && (cat === 'division' || cat === 'generation') && val) {
        if (cat === 'division' && typeof window.TryGetDivisionFaIcon === 'function') {
            return window.TryGetDivisionFaIcon(String(val)) || (BASE_ICONS[label] || 'fa-award');
        }
        if (cat === 'generation' && typeof window.TryGetGenerationFaIcon === 'function') {
            return window.TryGetGenerationFaIcon(String(val)) || (BASE_ICONS[label] || 'fa-award');
        }
    }

    if (label === 'Age reduction' && cat === 'exclusive') return 'fa-umbrella-beach';

    if (label === 'Chronological age – oldest' && place) {
        if (place === 1) return 'fa-infinity';
        if (place === 2) return 'fa-scroll';
        if (place === 3) return 'fa-leaf';
    }
    if (label === 'Chronological age – youngest' && place) {
        if (place === 1) return 'fa-baby';
        if (place === 2) return 'fa-child';
        if (place === 3) return 'fa-running';
    }
    if (label === 'Pheno Age – lowest' && place) {
        if (place === 1) return 'fa-feather';
        if (place === 2) return 'fa-portrait';
        if (place === 3) return 'fa-hourglass-start';
    }
    if (label === 'Bortz Age – lowest' && place) {
        if (place === 1) return 'fa-feather-pointed';
        if (place === 2) return 'fa-portrait';
        if (place === 3) return 'fa-hourglass-start';
    }

    if (label === 'Pheno pace of aging' && place) {
        if (place === 1) return 'fa-gauge-simple-high';
        if (place === 2) return 'fa-stopwatch';
        if (place === 3) return 'fa-wave-square';
    }
    if (label === 'Bortz pace of aging' && place) {
        if (place === 1) return 'fa-gauge-simple-high';
        if (place === 2) return 'fa-stopwatch';
        if (place === 3) return 'fa-wave-square';
    }

    if (label === 'First applicants') {
        if (place === 1) return 'fa-circle-notch';
        if (place === 2) return 'fa-star';
        if (place === 3) return 'fa-bolt';
        if (place && place >= 4 && place <= 10) return 'fa-dove';
        return 'fa-dove';
    }

    if (isSeasonBadgeLabel(label)) {
        if (place === 1) return 'fa-trophy';
        if (place === 2) return 'fa-medal';
        if (place === 3) return 'fa-award';
        return 'fa-ranking-star';
    }

    return BASE_ICONS[label] || 'fa-award';
}

// Backgrounds to mimic the old palette
function pickBackgroundForServerBadge(b: ServerBadge): string {
    const label = getLabel(b);
    const place = getPlace(b);

    if (
        label === 'Chronological age – oldest' ||
        label === 'Chronological age – youngest'
    ) {
        return LEGACY_BG.default;
    }

    if (label === 'Pheno Age – lowest') return LEGACY_BG.pheno;
    if (label === 'Bortz Age – lowest') return LEGACY_BG.bortz;

    const medalLike =
        label === 'Age reduction' ||
        isCrowdMedalLabel(label);

    if (medalLike && place && [1, 2, 3].includes(place)) {
        return LEGACY_BG.medal[place - 1] ?? LEGACY_BG.default;
    }

    if (label === 'Most submissions' || label === '≥2 submissions') return LEGACY_BG.black;
    if (label === 'Podcast') return LEGACY_BG.black;

    if (label === 'Best domain – liver')        return LEGACY_BG.liver;
    if (label === 'Best domain – kidney')       return LEGACY_BG.kidney;
    if (label === 'Best domain – metabolic')    return LEGACY_BG.metabolic;
    if (label === 'Best domain – inflammation') return LEGACY_BG.inflammation;
    if (label === 'Best domain – immune')       return LEGACY_BG.immune;
    if (label === 'Best domain – vitamin D')    return LEGACY_BG.vitaminD;

    if (label === 'Pheno pace of aging')         return LEGACY_BG.phenoPace;
    if (label === 'Bortz pace of aging')         return LEGACY_BG.bortzPace;
    if (label === 'Pheno Age best improvement')   return LEGACY_BG.pheno;
    if (label === 'Bortz Age best improvement')  return LEGACY_BG.bortz;

    return LEGACY_BG.default;
}

// The final tables published on /history, by season: how many places each lists.
// A season leads to its table only once that table is there; until then its badge
// and highlight keep explaining themselves.
const FINAL_STANDINGS: Readonly<Record<number, number>> = { 2025: 20 };

function finalStandingsUrl(season: unknown, place: unknown): string | null {
    const year = Number(season);
    const rank = Number(place);
    const listed = FINAL_STANDINGS[year];
    if (!listed || !Number.isInteger(rank) || rank < 1 || rank > listed) return null;
    return `/history#season-${year}-rank-${rank}`;
}

// Optional link target (when clicking a medal/badge)
function pickClickUrl(b: ServerBadge, athlete?: BadgeAthlete | null): string | null {
    const label = getLabel(b);
    const cat = (getCat(b) || '').toLowerCase();
    const val = getVal(b);

    const season = getSeasonBadgeYear(label);
    if (season !== null) return finalStandingsUrl(season, getPlace(b));

    if (label === 'Age reduction') {
        if (cat === 'global') return '/';
        if (cat === 'amateur') return '/?filters=amateur';
        if ((cat === 'division' || cat === 'generation' || cat === 'exclusive') && val) {
            const slug = (typeof window.slugifyName === 'function') ? window.slugifyName(String(val), true) : null;
            return slug ? `/league/${slug}` : null;
        }
    }
    const record = recordBoardUrl(label, athlete);
    if (record) return record;
    // Historical podcast Events still link to the archived conversation.
    if (label === 'Podcast' && athlete?.ProUpgradeStoryUrl?.startsWith('https://')) {
        return athlete.ProUpgradeStoryUrl;
    }
    return null;
}

/* =========================
   Record badges lead to their board
   =========================
   Each record was won on a board the leaderboard can already show: one of its
   orders, or one of its views. The badge opens that board at its holder's row.
   Every pairing here puts the holders in their badge places on the live data. */
const RECORD_BOARDS: Readonly<Record<string, string>> = {
    'Chronological age – oldest': '/leaderboard?sort=age&dir=desc',
    'Chronological age – youngest': '/leaderboard?sort=age',
    'Pheno Age – lowest': '/leaderboard?sort=pheno',
    'Bortz Age – lowest': '/leaderboard?sort=bortz',
    'Pheno pace of aging': '/leaderboard?sort=phenoPace',
    'Bortz pace of aging': '/leaderboard?sort=pace',
    'Pheno Age best improvement': '/league/improvement',
    'Bortz Age best improvement': '/league/bortz-improvement',
    'Crowd – most guessed': '/leaderboard?sort=crowdCount',
    'Crowd – age gap (chrono−crowd)': '/leaderboard?sort=crowdReduction',
    'Crowd Age – lowest': '/leaderboard?sort=crowd',
};

function recordBoardUrl(label: string, athlete?: BadgeAthlete | null): string | null {
    const board = RECORD_BOARDS[label];
    if (!board) return null;
    // The row is found by athlete, so a tie or a view's own numbering cannot miss it.
    const slug = getAthleteProfileSlug(athlete);
    return slug ? `${board}#athlete-${encodeURIComponent(slug)}` : board;
}

// Back from the board lands on the badge or highlight that was pressed. A page
// restored whole keeps that focus. One rebuilt on Back is told which link it
// was by its own history entry, and focuses it once it has been drawn again.
const RECORD_RETURN = 'lwcRecordReturn';
const isRecordBoardHref = (href: string | null): href is string =>
    !!href && Object.values(RECORD_BOARDS).includes(href.replace(/#athlete-[^#]+$/, ''));

function recordReturnHistory(): History | null {
    try { return window.top?.history ?? null; } catch { return null; }
}

if (!window.__lwcRecordReturnBound) {
    window.__lwcRecordReturnBound = true;
    document.addEventListener('click', event => {
        const link = event.target instanceof Element ? event.target.closest('a.badge-clickable[href]') : null;
        const history = link ? recordReturnHistory() : null;
        if (!link || !history) return;
        const href = link.getAttribute('href');
        const state = history.state as Record<string, unknown> | null;
        if (isRecordBoardHref(href) ? state?.[RECORD_RETURN] === href : !state?.[RECORD_RETURN]) return;
        history.replaceState({ ...state, [RECORD_RETURN]: isRecordBoardHref(href) ? href : null }, '');
    }, true);

    const returning = (() => {
        try {
            const top = window.top!;
            const entry = top.performance.getEntriesByType('navigation')[0] as PerformanceNavigationTiming | undefined;
            const href = (top.history.state as Record<string, unknown> | null)?.[RECORD_RETURN];
            return entry?.type === 'back_forward' && typeof href === 'string' && isRecordBoardHref(href) ? href : null;
        } catch { return null; }
    })();
    if (returning) {
        const shown = (el: HTMLElement) => el.getClientRects().length > 0 && !el.closest('[hidden], [inert], [aria-hidden="true"]');
        const find = () => Array.from(document.querySelectorAll<HTMLAnchorElement>('a.badge-clickable[href]'))
            .find(a => a.getAttribute('href') === returning && shown(a));
        const stop = () => { watcher.disconnect(); window.clearTimeout(giveUp); };
        const land = (link: HTMLAnchorElement) => {
            stop();
            // Let the reopened profile or list take its own first focus, then return to the badge.
            requestAnimationFrame(() => requestAnimationFrame(() => {
                if (!link.isConnected || !shown(link)) return;
                link.focus({ preventScroll: true });
                link.scrollIntoView({ block: 'center', inline: 'nearest', behavior: 'instant' });
                const history = recordReturnHistory();
                if (history) history.replaceState({ ...(history.state as object | null), [RECORD_RETURN]: null }, '');
            }));
        };
        const watcher = new MutationObserver(() => { const link = find(); if (link) land(link); });
        const giveUp = window.setTimeout(() => watcher.disconnect(), 10000);
        const ready = () => {
            const link = find();
            if (link) land(link);
            else watcher.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['hidden', 'inert', 'style', 'class'] });
        };
        if (document.body) ready(); else document.addEventListener('DOMContentLoaded', ready, { once: true });
        // Interacting first means the reader has moved on.
        for (const type of ['pointerdown', 'keydown', 'wheel', 'touchstart']) {
            window.addEventListener(type, stop, { once: true, passive: true });
        }
    }
}

// Legacy tooltip builders (exact old copy)
function makeUnformattedTooltipFromServerBadge(
    b: ServerBadge,
    athlete?: BadgeAthlete | null,
    opts?: BadgeTooltipOptions
): string {
    const label = getLabel(b);
    const place = getPlace(b);
    const cat = (getCat(b) || '').toLowerCase();
    const val = getVal(b);
    const suppressValues = !!(opts && opts.suppressValues);

    if (label === 'Age reduction') {
        if (cat === 'global') {
            if (place === 1) return 'Ultimate Lifeform: #1 in the Ultimate League';
            if (place === 2) return 'Near Immortal: #2 in the Ultimate League';
            if (place === 3) return 'Third and threatening: #3 in the Ultimate League';
            return 'Age reduction';
        }
        if (cat === 'amateur') {
            if (place === 1) return 'Upstart: #1 in Amateur League';
            if (place === 2) return 'Challenger: #2 in Amateur League';
            if (place === 3) return 'Harbinger of Change: #3 in Amateur League';
            return '# in Amateur League';
        }
        if (cat === 'division') {
            if (place === 1) {
                const v = String(val || '').toLowerCase();
                if (v === "men's") return "The Alpha Male: #1 in Men's League";
                if (v === "women's") return "The Empress: #1 in Women's League";
                if (v === "open") return 'The Machine: #1 in Open League';
            }
            return `#${place} in ${val} League`;
        }
        if (cat === 'generation') {
            if (place === 1) {
                const g = String(val || '').toLowerCase();
                if (g === 'silent generation') return 'The Grandmaster: #1 in Silent Generation League';
                if (g === 'baby boomers') return 'The Iron Throne: #1 in Baby Boomers League';
                if (g === 'gen x') return 'The Last Ronin: #1 in Gen X League';
                if (g === 'millennials') return 'The Chosen One: #1 in Millennials League';
                if (g === 'gen z') return 'The Meme Lord: #1 in Gen Z League';
                if (g === 'gen alpha') return 'The Singularity: #1 in Gen Alpha League';
            }
            return `#${place} in ${val} League`;
        }
        if (cat === 'exclusive') {
            return `#${place} in ${val} League`;
        }
    }

    if (label === 'Chronological age – oldest' && place) {
        if (suppressValues) {
            if (place === 1) return 'Yoda: chronologically oldest';
            if (place === 2) return 'Master Roshi: chronologically 2nd oldest';
            if (place === 3) return 'Mr. Miyagi: chronologically 3rd oldest';
        }

        const age = (athlete?.chronologicalAge ?? athlete?.ChronoAge ?? athlete?.chronological_age);
        const hasAge = Number.isFinite(Number(age));
        const ageText = hasAge ? Number(age).toFixed(1) : '';
        if (!hasAge) {
            if (place === 1) return 'Yoda: chronologically oldest';
            if (place === 2) return 'Master Roshi: chronologically 2nd oldest';
            if (place === 3) return 'Mr. Miyagi: chronologically 3rd oldest';
        }
        if (place === 1) return `Yoda: chronologically oldest (age: ${ageText} years)`;
        if (place === 2) return `Master Roshi: chronologically 2nd oldest (age: ${ageText})`;
        if (place === 3) return `Mr. Miyagi: chronologically 3rd oldest (age: ${ageText})`;
    }

    if (label === 'Chronological age – youngest' && place) {
        if (suppressValues) {
            if (place === 1) return 'Son Goten: chronologically youngest';
            if (place === 2) return 'Son Gohan: chronologically 2nd youngest';
            if (place === 3) return 'Son Goku: chronologically 3rd youngest';
        }

        const age = (athlete?.chronologicalAge ?? athlete?.ChronoAge ?? athlete?.chronological_age);
        const hasAge = Number.isFinite(Number(age));
        const ageText = hasAge ? Number(age).toFixed(1) : '';
        if (!hasAge) {
            if (place === 1) return 'Son Goten: chronologically youngest';
            if (place === 2) return 'Son Gohan: chronologically 2nd youngest';
            if (place === 3) return 'Son Goku: chronologically 3rd youngest';
        }
        if (place === 1) return `Son Goten: chronologically youngest (age: ${ageText} years)`;
        if (place === 2) return `Son Gohan: chronologically 2nd youngest (age: ${ageText})`;
        if (place === 3) return `Son Goku: chronologically 3rd youngest (age: ${ageText})`;
    }

    if (label === 'Pheno Age – lowest' && place) {
        if (suppressValues) {
            if (place === 1) return 'Peter Pan: biologically youngest according to pheno age';
            if (place === 2) return 'Dorian Gray: biologically 2nd youngest according to pheno age';
            if (place === 3) return 'Benjamin Button: biologically 3rd youngest according to pheno age';
        }

        const ph = (athlete?.lowestPhenoAge ?? athlete?.LowestPhenoAge);
        const hasPh = Number.isFinite(Number(ph));
        const phText = hasPh ? Number(ph).toFixed(1) : '';
        if (!hasPh) {
            if (place === 1) return 'Peter Pan: biologically youngest according to pheno age';
            if (place === 2) return 'Dorian Gray: biologically 2nd youngest according to pheno age';
            if (place === 3) return 'Benjamin Button: biologically 3rd youngest according to pheno age';
        }
        if (place === 1) return `Peter Pan: biologically youngest according to pheno age: ${phText} years old`;
        if (place === 2) return `Dorian Gray: biologically 2nd youngest according to pheno age: ${phText} years old`;
        if (place === 3) return `Benjamin Button: biologically 3rd youngest according to pheno age: ${phText} years old`;
    }

    if (label === 'Bortz Age – lowest' && place) {
        if (suppressValues) {
            if (place === 1) return 'Peter Pan: biologically youngest according to bortz age';
            if (place === 2) return 'Dorian Gray: biologically 2nd youngest according to bortz age';
            if (place === 3) return 'Benjamin Button: biologically 3rd youngest according to bortz age';
        }

        const ba = (athlete?.lowestBortzAge ?? athlete?.LowestBortzAge);
        const hasBa = Number.isFinite(Number(ba));
        const baText = hasBa ? Number(ba).toFixed(1) : '';
        if (!hasBa) {
            if (place === 1) return 'Peter Pan: biologically youngest according to bortz age';
            if (place === 2) return 'Dorian Gray: biologically 2nd youngest according to bortz age';
            if (place === 3) return 'Benjamin Button: biologically 3rd youngest according to bortz age';
        }
        if (place === 1) return `Peter Pan: biologically youngest according to bortz age: ${baText} years old`;
        if (place === 2) return `Dorian Gray: biologically 2nd youngest according to bortz age: ${baText} years old`;
        if (place === 3) return `Benjamin Button: biologically 3rd youngest according to bortz age: ${baText} years old`;
    }

    if (label === 'Pheno pace of aging' && place) {
        if (place === 1) return 'Time Bender: best pheno pace of aging';
        if (place === 2) return 'Slow Clock: 2nd best pheno pace of aging';
        if (place === 3) return 'Time Hacker: 3rd best pheno pace of aging';
    }

    if (label === 'Bortz pace of aging' && place) {
        if (place === 1) return 'Time Bender: best bortz pace of aging';
        if (place === 2) return 'Slow Clock: 2nd best bortz pace of aging';
        if (place === 3) return 'Time Hacker: 3rd best bortz pace of aging';
    }

    if (label === 'Most submissions') {
        if (suppressValues) return 'The Submittinator: most tests submitted';
        const c = (athlete?.submissionCount ?? athlete?.SubmissionCount ?? 0);
        return `The Submittinator: most tests submitted: ${c}`;
    }

    if (label === '≥2 submissions') {
        return 'The Regular: two or more tests submitted';
    }

    if (isCrowdMedalLabel(label)) {
        if (label.endsWith('most guessed') && place) {
            if (suppressValues) {
                if (place === 1) return 'Popular AF: most age guesses received';
                if (place === 2) return 'Pretty damn popular: 2nd most age guesses received';
                if (place === 3) return 'Shockingly popular: 3rd most age guesses received';
            }
            const count = (athlete?.crowdCount ?? athlete?.CrowdCount ?? 0);
            if (place === 1) return `Popular AF: most age guesses received (${count})`;
            if (place === 2) return `Pretty damn popular: 2nd most age guesses received (${count})`;
            if (place === 3) return `Shockingly popular: 3rd most age guesses received (${count})`;
        }

        if (label.includes('age gap') && place) {
            if (suppressValues) {
                if (place === 1) return 'Skin Trafficker: perceived younger';
                if (place === 2) return 'Wrinkle Launderer: perceived younger';
                if (place === 3) return 'Collagen Smuggler: perceived younger';
            }
            const ch = Number(athlete?.chronologicalAge ?? athlete?.ChronoAge ?? 0);
            const cr = Number(athlete?.crowdAge ?? athlete?.CrowdAge ?? 0);
            const gap = Math.max(0, ch - cr);
            const gapText = Number.isFinite(gap) ? gap.toFixed(1) : '';
            const yearWord = gapText === '1.0' ? 'year' : 'years';
            if (place === 1) return `Skin Trafficker: perceived ${gapText} ${yearWord} younger`;
            if (place === 2) return `Wrinkle Launderer: perceived ${gapText} ${yearWord} younger`;
            if (place === 3) return `Collagen Smuggler: perceived ${gapText} ${yearWord} younger`;
        }

        if (label === 'Crowd Age – lowest' && place) {
            if (suppressValues) {
                if (place === 1) return 'Baby Boss: youngest looking';
                if (place === 2) return 'Lullaby Lord: 2nd youngest looking';
                if (place === 3) return 'Diaper Don: 3rd youngest looking';
            }
            const cr = Number(athlete?.crowdAge ?? athlete?.CrowdAge ?? 0);
            const ageText = Number.isFinite(cr) ? cr.toFixed(1) : '';
            const yearWord = ageText === '1.0' ? 'year' : 'years';
            if (place === 1) return `Baby Boss: youngest looking (crowd age: ${ageText} ${yearWord})`;
            if (place === 2) return `Lullaby Lord: 2nd youngest looking (crowd age: ${ageText} ${yearWord})`;
            if (place === 3) return `Diaper Don: 3rd youngest looking (crowd age: ${ageText} ${yearWord})`;
        }
    }

    if (label === 'Pheno Age best improvement') {
        if (suppressValues) return 'Redemption Arc: greatest age reversal from worst submission to latest result according to pheno age';
        let delta = null;
        if (athlete && typeof athlete.phenoAgeImprovement === 'number') delta = athlete.phenoAgeImprovement;
        else if (athlete && typeof athlete.PhenoAgeImprovementFromWorst === 'number') delta = athlete.PhenoAgeImprovementFromWorst;
        if (Number.isFinite(delta)) {
            const years = Number(delta).toFixed(1);
            return `Redemption Arc: greatest age reversal from worst submission to latest result according to pheno age: ${years} years`;
        }
        return 'Redemption Arc: greatest age reversal from worst submission to latest result according to pheno age';
    }

    if (label === 'Bortz Age best improvement') {
        if (suppressValues) return 'Redemption Arc: greatest age reversal from worst submission to latest result according to bortz age';
        let delta = null;
        if (athlete && typeof athlete.bortzAgeImprovement === 'number') delta = athlete.bortzAgeImprovement;
        else if (athlete && typeof athlete.BortzAgeImprovementFromWorst === 'number') delta = athlete.BortzAgeImprovementFromWorst;
        if (Number.isFinite(delta)) {
            const years = Number(delta).toFixed(1);
            return `Redemption Arc: greatest age reversal from worst submission to latest result according to bortz age: ${years} years`;
        }
        return 'Redemption Arc: greatest age reversal from worst submission to latest result according to bortz age';
    }

    if (typeof label === 'string' && label.startsWith('Best domain')) {
        if (suppressValues) {
            if (label === 'Best domain – liver') return 'Liver King: top liver profile';
            if (label === 'Best domain – kidney') return 'Kidney Overlord: top kidney profile';
            if (label === 'Best domain – metabolic') return 'Metabolic Machine: top metabolic profile';
            if (label === 'Best domain – inflammation') return 'Inflammation Whisperer: top inflammation profile';
            if (label === 'Best domain – immune') return 'Pathogen Punisher: top immune profile';
            if (label === 'Best domain – vitamin D') return 'Sun God: top vitamin D profile';
        }

        // Best domain awards use domain contribution; biomarkers from athlete profile (age-visualization), not onboarding.
        const bortz = athlete?.bestBortzValues || athlete?.BestBortzValues;
        if (typeof window.getBestDomainBiomarkerTooltip === 'function' && Array.isArray(bortz) && bortz.length >= 22) {
            const biomarkerPart = window.getBestDomainBiomarkerTooltip(label, bortz);
            if (biomarkerPart) {
                if (label === 'Best domain – liver') return 'Liver King: top liver profile ' + biomarkerPart;
                if (label === 'Best domain – kidney') return 'Kidney Overlord: top kidney profile ' + biomarkerPart;
                if (label === 'Best domain – metabolic') return 'Metabolic Machine: top metabolic profile ' + biomarkerPart;
                if (label === 'Best domain – immune') return 'Pathogen Punisher: top immune profile ' + biomarkerPart;
                if (label === 'Best domain – inflammation') return 'Inflammation Whisperer: top inflammation profile ' + biomarkerPart;
                if (label === 'Best domain – vitamin D') return 'Sun God: top vitamin D profile ' + biomarkerPart;
            }
        }

        // Fallback when bestBortzValues not available (e.g. Pheno-only data).
        const best = athlete?.bestBiomarkerValues || athlete?.BestMarkerValues;
        if (Array.isArray(best) && best.length >= 10) {
            const crp = (Math.exp(Number(best[4])) * 10).toFixed(2);
            if (label === 'Best domain – inflammation') return `Inflammation Whisperer: top inflammation profile (CRP ${crp} mg/L)`;

            const alb = Number(best[1]).toFixed(1);
            const creat = Number(best[2]).toFixed(1);
            const glu = Number(best[3]).toFixed(1);
            const wbc = Number(best[5]).toFixed(1);
            const lym = Number(best[6]).toFixed(1);
            const mcv = Number(best[7]).toFixed(1);
            const rdw = Number(best[8]).toFixed(1);
            const alp = Number(best[9]).toFixed(1);
            if (label === 'Best domain – liver') return `Liver King: top liver profile (albumin ${alb} g/L, ALP ${alp} U/L)`;
            if (label === 'Best domain – kidney') return `Kidney Overlord: top kidney profile (creatinine ${creat} µmol/L)`;
            if (label === 'Best domain – metabolic') return `Metabolic Machine: top metabolic profile (glucose ${glu} mmol/L)`;
            if (label === 'Best domain – immune') return `Pathogen Punisher: top immune profile (WBC ${wbc} 10³ cells/µL, lymphocyte ${lym}%, MCV ${mcv} fL, RDW ${rdw}%)`;
        }
        if (label === 'Best domain – vitamin D') return 'Sun God: top vitamin D profile';
    }

    if (label === 'First applicants') {
        if (place === 1) return 'Athlete Zero: 1st athlete to join the Longevity World Cup';
        if (place === 2) return 'Athlete Beta: 2nd athlete to join the Longevity World Cup';
        if (place === 3) return 'Athlete Gamma: 3rd athlete to join the Longevity World Cup';
        if (place && place >= 4 && place <= 10) return 'Early Bird: among the first 10 athletes to join the Longevity World Cup';
        return 'First applicants';
    }

    if (isSeasonBadgeLabel(label)) {
        const tag = getSeasonBadgeTag(label);
        const year = getSeasonBadgeYear(label);
        const seasonText = year ? `${year} Longevity World Cup` : 'Longevity World Cup season';
        if (place === 1) return `${tag} · winner: finished 1st in the ${seasonText}`;
        if (place === 2) return `${tag} · 2nd place: finished 2nd in the ${seasonText}`;
        if (place === 3) return `${tag} · 3rd place: finished 3rd in the ${seasonText}`;
        if (place && place >= 4 && place <= 10) return `${tag} · top 10: finished among the top 10 in the ${seasonText}`;
        if (year === 2025 && place && place >= 11 && place <= 20) return `${tag} · top 20: finished among the top 20 in the ${seasonText}`;
        return `${tag} · seasonal finish`;
    }


    if (label === 'Podcast') return "Podcast: hear this athlete's story in depth";
    if (label === 'Pregnancy') return 'Baby on board';
    if (label === 'Host') return 'Host: organizer of the Longevity World Cup';
    if (label === 'Perfect application') return 'Perfect application: most flawless entry form ever submitted';

    return place ? `${label}: #${place}` : `${label}`;
}

function makeTooltipFromServerBadge(
    b: ServerBadge,
    athlete?: BadgeAthlete | null,
    opts?: BadgeTooltipOptions
): string {
    return capitalizeBadgeTooltipPrefix(makeUnformattedTooltipFromServerBadge(b, athlete, opts));
}

/* -------------------------------------------------
   ORDERING — link → neutrals → medals
   ------------------------------------------------- */
function computeOrder(b: ServerBadge): number {
    const label = getLabel(b);
    const cat = (getCat(b) || '').toLowerCase();
    const place = getPlace(b);

    const isMedalFamily =
        label === 'Age reduction' ||
        isCrowdMedalLabel(label);

    if (isMedalFamily && place && [1, 2, 3].includes(place)) {
        const base = place === 1 ? 5.10 : (place === 2 ? 5.20 : 5.30);
        let micro = 0;

        if (label === 'Age reduction') {
            if (cat === 'global')          micro = 0.01;
            else if (cat === 'division')   micro = 0.02;
            else if (cat === 'generation') micro = 0.03;
            else if (cat === 'exclusive')  micro = 0.04;
        } else if (label === 'Crowd – most guessed')         micro = 0.20;
        else if (label === 'Crowd – age gap (chrono−crowd)') micro = 0.21;
        else if (label === 'Crowd Age – lowest')       micro = 0.22;

        return base + micro;
    }

    if (label === 'Chronological age – oldest') return 1.11;
    if (label === 'Chronological age – youngest') return 1.12;
    if (label === 'First applicants') return 1.13;
    if (label === 'Pregnancy') return 1.14;
    if (label === 'Host') return 1.15;
    if (label === 'Perfect application') return 1.16;
    if (label === 'Most submissions') return 1.17;
    if (label === '≥2 submissions') return 1.18;
    if (isSeasonBadgeLabel(label) && place) return 1.19;

    if (label === 'Pheno Age – lowest') return 2.10;
    if (label === 'Pheno Age best improvement') return 2.11;
    if (label === 'Pheno pace of aging') return 2.12;

    if (label === 'Bortz Age – lowest') return 3.10;
    if (label === 'Bortz Age best improvement') return 3.11;
    if (label === 'Bortz pace of aging') return 3.12;

    if (label === 'Best domain – liver') return 4.10;
    if (label === 'Best domain – kidney') return 4.11;
    if (label === 'Best domain – metabolic') return 4.12;
    if (label === 'Best domain – inflammation') return 4.13;
    if (label === 'Best domain – immune') return 4.14;
    if (label === 'Best domain – vitamin D') return 4.15;

    return 4.90;
}

/* -------------------------------------------------
   RARITY: podium places are the badges worth collecting
   ------------------------------------------------- */
type BadgeRarity = 'legendary' | 'rare' | '';

function getBadgeRarity(b: ServerBadge): BadgeRarity {
    const label = getLabel(b);
    const place = getPlace(b);
    if (!Number.isInteger(place) || place === null || place < 1 || place > 3) return '';
    const ranked =
        label === 'Age reduction' ||
        isCrowdMedalLabel(label) ||
        isSeasonBadgeLabel(label) ||
        label === 'First applicants' ||
        label === 'Chronological age – oldest' ||
        label === 'Chronological age – youngest' ||
        label === 'Pheno Age – lowest' ||
        label === 'Bortz Age – lowest' ||
        label === 'Pheno pace of aging' ||
        label === 'Bortz pace of aging';
    if (!ranked) return '';
    return place === 1 ? 'legendary' : 'rare';
}

function rarityAttr(b: ServerBadge): string {
    const rarity = getBadgeRarity(b);
    return rarity ? ` data-badge-rarity="${rarity}"` : '';
}

// Build one server badge bubble HTML
function describeServerBadge(b: ServerBadge, athlete: BadgeAthlete): RenderedBadgeItem | null {
    const label = getLabel(b);
    if (label === 'Podcast') return null; // Cached pre-migration roster.
    const year = getSeasonBadgeYear(label);
    if (year !== null) {
        const place = getPlace(b);
        if (place === null || !Number.isInteger(place) || place < 1 || place > (year === 2025 ? 20 : 10)) return null;
    }
    const tooltip = makeTooltipFromServerBadge(b, athlete);
    const url = pickClickUrl(b, athlete);
    const ariaLabel = url ? tooltip + (year !== null ? '. Open final standings' : '. Open league') : tooltip;
    return {
        order: computeOrder(b),
        searchText: tooltip,
        ariaLabel,
        get html() {
            const className = `badge-class ${getBadgeFamilyClass(b)}`;
            const title = escapeAttr(tooltip);
            const attrs = `title="${title}" style="${styleWithBadgeVars(pickBackgroundForServerBadge(b))}"${rarityAttr(b)}`;
            const icon = `<i class="fa ${pickIconForServerBadge(b)}" aria-hidden="true"></i>`;
            return url
                ? `<a class="${className} badge-clickable" href="${escapeAttr(url)}" aria-label="${escapeAttr(ariaLabel)}" ${attrs}>${icon}</a>`
                : `<span class="${className} badge-explained" role="button" aria-haspopup="dialog" tabindex="0" aria-label="${title}" ${attrs}>${icon}</span>`;
        }
    };
}

const overflowStash = new WeakMap<HTMLElement, readonly StashedBadge[]>();

/* =========================
   Public API
   ========================= */
function describeAthleteBadges(athlete: BadgeAthlete, separateNameLinks: boolean, guess: unknown, exact?: boolean) {
    const items: RenderedBadgeItem[] = [];
    const nameLinks: RenderedBadgeItem[] = [];

    const href = window.normalizeWebUrl(String(athlete.personalLink || athlete.PersonalLink || ''));
    if (href) {
        (separateNameLinks ? nameLinks : items).push({
            order: 0,
            searchText: 'Personal page',
            ariaLabel: 'Open personal page',
            html: `<a class="badge-class badge-family-utility badge-personal badge-clickable" href="${escapeAttr(href)}" target="_blank" rel="noopener" aria-label="Open personal page"
               title="Personal page" style="${LEGACY_BG.personal}">
               <i class="fa fa-link"></i>
             </a>`
        });
    }

    const serverBadges =
        Array.isArray(athlete.Badges) ? athlete.Badges :
            Array.isArray(athlete.badges) ? athlete.badges : [];

    serverBadges.forEach(b => {
        const item = describeServerBadge(b, athlete);
        if (!item) return;
        items.push(item);
    });

    // A birthday must not change the result for this portrait. Only older
    // guesses without a recorded result need the age comparison.
    const chrono = athlete.chronologicalAge ?? athlete.ChronoAge;
    const perfectGuess = guess != null && !!getAthleteProfileSlug(athlete)
        && (exact === true || (exact == null && Number.isFinite(chrono)
            && parseInt(String(guess), 10) === parseInt(String(chrono), 10)));
    if (perfectGuess) {
        items.push({
            order: 1.194,
            searchText: 'Bullseye: you guessed their age perfectly!',
            html: `<span class="badge-class badge-family-utility badge-explained" role="button" aria-haspopup="dialog" tabindex="0" aria-label="Bullseye: you guessed their age perfectly!" title="Bullseye: you guessed their age perfectly!" style="${LEGACY_BG.black}">
                <i class="fa fa-bullseye" aria-hidden="true"></i>
            </span>`
        });
    }
    items.sort((a, b) => a.order - b.order);
    nameLinks.sort((a, b) => a.order - b.order);
    return { items, nameLinks, perfectGuess };
}

function overflowLabel(athlete: BadgeAthlete, count: number): string {
    const name = athlete.displayName || athlete.DisplayName || athlete.name || athlete.Name || 'athlete';
    return `Open ${name} profile to view ${count} more badges`;
}

function badgeSearchParts(athlete: BadgeAthlete, guess: unknown, exact?: boolean): string[] {
    const { items, nameLinks } = describeAthleteBadges(athlete, true, guess, exact);
    const overflow = items.length > 4 ? items.slice(3) : [];
    const visible = overflow.length ? items.slice(0, 3) : items;
    const text = [...nameLinks, ...visible].flatMap(item => [item.searchText, item.ariaLabel || '']);
    if (overflow.length) {
        text.push(...overflow.map(item => item.searchText), '+' + overflow.length);
        if (getAthleteProfileUrl(athlete)) text.push(overflowLabel(athlete, overflow.length));
    }
    return text;
}

window.setBadges = function (athlete, athleteCell, guess) {
    const badgeContainer = athleteCell?.matches?.('.badge-section, .modal-badge-strip') ? athleteCell
        : athleteCell?.querySelector<HTMLElement>('.badge-section') || athleteCell?.querySelector<HTMLElement>('.badges');
    if (!badgeContainer) return;
    const nameLinksContainer = athleteCell?.classList?.contains('athlete-td')
        ? athleteCell.querySelector<HTMLElement>('.athlete-name-links') : null;
    const saved = guess === undefined ? window.LwcGuessState?.get(athlete) : guess;
    const { items, nameLinks, perfectGuess } = describeAthleteBadges(athlete, !!nameLinksContainer, saved?.value, saved?.exact);
    if (nameLinksContainer) nameLinksContainer.innerHTML = nameLinks.map(item => item.html).join('');
    if (perfectGuess) window.proDiscounts?.setPerfectGuessMarker?.();
    const isModalStrip =
        (badgeContainer.id && badgeContainer.id === 'modalBadgeStrip') ||
        (typeof badgeContainer.closest === 'function' && !!badgeContainer.closest('#detailsModal'));

    let renderedItems = items;
    if (!isModalStrip && items.length > 4) {
        const visibleItems = items.slice(0, 3);
        const hiddenItems = items.slice(3);
        const hiddenTitle = hiddenItems
            .map(x => x.searchText)
            .filter(Boolean)
            .join('\n');
        const athleteSlug = getAthleteProfileSlug(athlete);
        const athleteProfileUrl = getAthleteProfileUrl(athlete);
        const overflowTitle = hiddenTitle || `${hiddenItems.length} more badges`;
        const overflowHtml = athleteProfileUrl
            ? `<a class="badge-class badge-family-utility badge-overflow-count badge-clickable" href="${escapeAttr(athleteProfileUrl)}" data-athlete-slug="${escapeAttr(athleteSlug)}" title="${escapeAttr(overflowTitle)}" aria-label="${escapeAttr(overflowLabel(athlete, hiddenItems.length))}">+${hiddenItems.length}</a>`
            : `<span class="badge-class badge-family-utility badge-overflow-count badge-explained" role="button" aria-haspopup="dialog" tabindex="0" aria-label="${escapeAttr(overflowTitle)}" title="${escapeAttr(overflowTitle)}">+${hiddenItems.length}</span>`;

        renderedItems = [
            ...visibleItems,
            {
                order: 99,
                searchText: hiddenTitle,
                html: overflowHtml
            }
        ];
    }

    badgeContainer.innerHTML = renderedItems.map(x => x.html).join('');

    // The +N tile keeps the badges it hides, so its explanation can lay them
    // out as a small tray of the actual badges instead of a bare list of names.
    const overflowTile = badgeContainer.querySelector<HTMLElement>('.badge-overflow-count');
    if (overflowTile && renderedItems !== items) {
        overflowStash.set(overflowTile, items.slice(3).map(x => ({ text: x.searchText, html: x.html })));
    }

    try {
        if (!isModalStrip) {
            Array.from(badgeContainer.children).forEach((badge: Element) => {
                if (badge instanceof HTMLElement) badge.style.animation = '';
            });
        }
    } catch {}
};

/* =========================
   Badge explanation popover
   =========================
   One popover explains every badge on every surface. Native titles appear late
   and in the OS style, and a CSS ::after tooltip is clipped by the badge's own
   shape, so the title is lifted into this popover while it is shown and put
   back afterwards. The profile shelf explains its badges in place instead. */
const BADGE_TIP_TARGET = '.badge-class[title], .badge-class[data-badge-tip]';
let badgeTip: HTMLDialogElement | null = null;
let badgeTipOwner: HTMLElement | null = null;
let badgeTipDismissTimer: number | undefined;
let badgeTipObserver: MutationObserver | null = null;
let badgeTipOriginalTitle: string | null = null;
let badgeTipOriginalData: string | null = null;
let badgeTipOriginalDescription: string | null = null;
let badgeTipTouchTarget: HTMLElement | null = null;
let badgeTipPointerDown = false;
let badgeTipHadOwnerFocus = false;
let badgeTipOwnerBounds: DOMRect | null = null;
let badgeTipChanging = false;
let badgeTipDismissedOwner: HTMLElement | null = null;
let badgeTipScrollLock: { element: HTMLElement; overflow: string; overscroll: string }[] = [];
let profileSheetListeners: AbortController | null = null;

function cancelBadgeTipDismiss(): void {
    window.clearTimeout(badgeTipDismissTimer);
    badgeTipDismissTimer = undefined;
}

function getBadgeTipText(badge: HTMLElement): string {
    return badge.getAttribute('data-badge-tip') || badge.getAttribute('title') || '';
}

function ensureBadgeTip(): HTMLElement {
    if (badgeTip && badgeTip.isConnected) return badgeTip;
    badgeTip = document.createElement('dialog');
    badgeTip.className = 'badge-tip';
    badgeTip.setAttribute('role', 'tooltip');
    badgeTip.id = 'badge-tip';
    badgeTip.hidden = true;
    badgeTip.addEventListener('cancel', event => { event.preventDefault(); hideBadgeTip(true); });
    badgeTip.addEventListener('click', event => {
        if (badgeTip && event.target === badgeTip && isBadgeSheet()) {
            const r = badgeTip.getBoundingClientRect();
            if (event.clientX < r.left || event.clientX > r.right || event.clientY < r.top || event.clientY > r.bottom) hideBadgeTip(true);
        }
    });
    document.body.appendChild(badgeTip);
    return badgeTip;
}

type BadgeTipMode = 'peek' | 'card';
let badgeTipMode: BadgeTipMode = 'peek';
const badgeSheetQuery = window.matchMedia('(max-width: 640px)');
const badgeReducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
// The card's medallion hangs over its top edge by this much.
const BADGE_CARD_OVERHANG = 40;

function badgeRarityOf(el: Element): string {
    return el.getAttribute('data-badge-rarity') || '';
}

function makeBadgeMedal(source: Element, extraClass: string): HTMLElement {
    const medal = document.createElement('span');
    const keep = Array.from(source.classList).filter(c => c === 'badge-class' || c.startsWith('badge-family-'));
    medal.className = [...keep, extraClass].join(' ');
    const style = source.getAttribute('style');
    if (style) medal.setAttribute('style', style);
    const rarity = badgeRarityOf(source);
    if (rarity) medal.dataset['badgeRarity'] = rarity;
    medal.setAttribute('aria-hidden', 'true');
    const icon = source.querySelector('i');
    if (icon) medal.appendChild(icon.cloneNode(true));
    return medal;
}

function makeOverflowMedal(entry: StashedBadge, extraClass: string): HTMLElement | null {
    const template = document.createElement('template');
    template.innerHTML = entry.html.trim();
    const source = template.content.firstElementChild;
    return source ? makeBadgeMedal(source, extraClass) : null;
}

function makeBadgeTipRow(line: string): HTMLElement {
    const row = document.createElement('span');
    row.className = 'badge-tip-row';
    const colon = line.indexOf(':');
    const title = document.createElement('strong');
    title.className = 'badge-tip-title';
    title.textContent = colon > 0 ? line.slice(0, colon) : line;
    row.appendChild(title);
    if (colon > 0) {
        const detail = document.createElement('span');
        detail.className = 'badge-tip-detail';
        detail.textContent = line.slice(colon + 1).trim();
        row.appendChild(detail);
    }
    return row;
}

function fillBadgeTip(tip: HTMLElement, text: string, owner: HTMLElement, mode: BadgeTipMode): void {
    const stash = overflowStash.get(owner);
    const rarity = badgeRarityOf(owner);
    tip.classList.toggle('is-card', mode === 'card' && !stash);
    tip.classList.toggle('has-tray', !!stash);
    if (rarity) tip.dataset['rarity'] = rarity;
    else delete tip.dataset['rarity'];

    const parts: HTMLElement[] = [];
    if (mode === 'card' && !stash) {
        // The unlock stage: the badge itself, larger, minted again in front of light rays.
        const stage = document.createElement('div');
        stage.className = 'badge-tip-stage';
        stage.setAttribute('aria-hidden', 'true');
        const rays = document.createElement('span');
        rays.className = 'badge-tip-rays';
        stage.append(rays, makeBadgeMedal(owner, 'badge-tip-medal'));
        parts.push(stage);
    }

    const content = document.createElement('div');
    content.className = 'badge-tip-content';
    if (stash) {
        // An overflow tile expands into the badges it stands for.
        stash.forEach(entry => {
            const row = makeBadgeTipRow(entry.text);
            row.classList.add('has-medal');
            const medal = makeOverflowMedal(entry, 'badge-tip-mini');
            if (medal) row.prepend(medal);
            content.appendChild(row);
        });
    } else {
        text.split('\n').filter(Boolean).forEach(line => content.appendChild(makeBadgeTipRow(line)));
    }
    parts.push(content);
    if (mode === 'card') {
        const close = document.createElement('button');
        close.type = 'button';
        close.className = 'badge-tip-close';
        close.setAttribute('aria-label', 'Close badge details');
        close.textContent = '×';
        close.addEventListener('click', () => hideBadgeTip(true));
        parts.push(close);
        content.tabIndex = 0;
        content.setAttribute('role', 'region');
        content.setAttribute('aria-label', owner.classList.contains('badge-overflow-count') ? text : text.split(':')[0] || text);
    }
    tip.replaceChildren(...parts);
}

function visualBounds(view: Window): { top: number; bottom: number } {
    const visual = view.visualViewport;
    return visual ? { top: visual.offsetTop, bottom: visual.offsetTop + visual.height } : { top: 0, bottom: view.innerHeight };
}

function visibleProfileBounds(frame: Element | null | undefined): { top: number; bottom: number } | null {
    const dialog = frame?.closest('.modal-content');
    const viewport = dialog?.ownerDocument.defaultView;
    if (!dialog || !viewport) return null;
    const bounds = dialog.getBoundingClientRect();
    const header = dialog.querySelector('.modal-sticky-header.visible')?.getBoundingClientRect();
    const view = visualBounds(viewport);
    return { top: Math.max(view.top, bounds.top, header?.bottom ?? 0), bottom: Math.min(bounds.bottom, view.bottom) };
}

// A preview in the history frame uses only the slice visible in the profile.
window.lwcVisibleFrame = () => {
    const view = visualBounds(window);
    const frame = window.frameElement;
    const shown = visibleProfileBounds(frame);
    if (!frame || !shown) return view;
    const offset = frame.getBoundingClientRect().top;
    const top = Math.max(view.top, shown.top - offset);
    const bottom = Math.min(view.bottom, shown.bottom - offset);
    return bottom > top ? { top, bottom } : view;
};

function ownerFrame(badge: HTMLElement): Element | null {
    return badge.ownerDocument === document ? null : badge.ownerDocument.defaultView?.frameElement ?? null;
}

function ownerBounds(badge: HTMLElement, frameBounds = ownerFrame(badge)?.getBoundingClientRect()): DOMRect {
    const rect = badge.getBoundingClientRect();
    return frameBounds ? new DOMRect(frameBounds.left + rect.left, frameBounds.top + rect.top, rect.width, rect.height) : rect;
}

function isBadgeSheet(): boolean {
    if (badgeTipMode !== 'card') return false;
    return window.frameElement?.closest('#detailsModal')
        ? window.parent.matchMedia(badgeSheetQuery.media).matches
        : badgeSheetQuery.matches && window.parent === window;
}

function setBadgeScrollLock(locked: boolean, owner?: HTMLElement): void {
    if (locked && !badgeTipScrollLock.length) {
        badgeTipScrollLock = [document.documentElement, document.body].map(element => ({
            element, overflow: element.style.overflow, overscroll: element.style.overscrollBehavior
        }));
        badgeTipScrollLock.forEach(({ element }) => {
            element.style.overflow = 'hidden';
            // Wheel and touch input on the backdrop can otherwise scroll the embedding profile.
            element.style.overscrollBehavior = 'contain';
        });
        const scroller = window.frameElement?.closest<HTMLElement>('#detailsModal .modal-content');
        const profile = scroller?.closest('#detailsModal');
        if (profile && scroller) {
            // Events inside the frame belong to its native modal. Treat a tap
            // on the surrounding profile as a backdrop tap and keep it still.
            profileSheetListeners = new AbortController();
            const options = { capture: true, passive: false, signal: profileSheetListeners.signal };
            // WebKit may reveal the dialog by scrolling its parent on a later frame.
            const scrollTop = scroller.scrollTop;
            scroller.addEventListener('scroll', () => {
                if (Math.abs(scroller.scrollTop - scrollTop) > 1) scroller.scrollTo({ top: scrollTop, behavior: 'instant' });
            }, { passive: true, signal: profileSheetListeners.signal });
            const prevent = (event: Event) => event.preventDefault();
            profile.addEventListener('wheel', prevent, options);
            profile.addEventListener('touchmove', prevent, options);
            profile.addEventListener('pointerdown', prevent, options);
            profile.addEventListener('click', event => {
                event.preventDefault();
                event.stopImmediatePropagation();
                hideBadgeTip(true);
            }, options);
            const refitProfileSheet = () => {
                if (badgeTip && badgeTipOwner && isBadgeSheet()) placeBadgeTip(badgeTip, badgeTipOwner);
                else hideBadgeTip(true);
            };
            const parentView = profile.ownerDocument.defaultView;
            parentView?.addEventListener('resize', refitProfileSheet, options);
            parentView?.visualViewport?.addEventListener('resize', refitProfileSheet, options);
            parentView?.visualViewport?.addEventListener('scroll', refitProfileSheet, options);
        } else {
            // The profile's own story sits under the sheet; keep the profile where its badge was read.
            const story = owner?.closest('#athleteHighlights')?.closest<HTMLElement>('#detailsModal .modal-content');
            if (story) {
                profileSheetListeners = new AbortController();
                const storyTop = story.scrollTop;
                story.addEventListener('scroll', () => {
                    if (Math.abs(story.scrollTop - storyTop) > 1) story.scrollTo({ top: storyTop, behavior: 'instant' });
                }, { passive: true, signal: profileSheetListeners.signal });
            }
        }
    } else if (!locked) {
        profileSheetListeners?.abort();
        profileSheetListeners = null;
        badgeTipScrollLock.forEach(({ element, overflow, overscroll }) => {
            element.style.overflow = overflow;
            element.style.overscrollBehavior = overscroll;
        });
        badgeTipScrollLock = [];
    }
}

// Page explanations share the viewport with its persistent navigation.
// An explanation inside a dialog uses that dialog's own space.
function pageHeaderForBadge(badge: HTMLElement, frame: Element | null): HTMLElement | null {
    return frame || badge.closest('#detailsModal, dialog[open], [aria-modal="true"]')
        ? null : document.getElementById('site-sticky-header');
}

function placeBadgeTip(tip: HTMLElement, badge: HTMLElement): void {
    const frame = ownerFrame(badge);
    const bounds = frame?.getBoundingClientRect();
    if (isBadgeSheet()) {
        // A history sheet shares the visible profile's width, even when the
        // embedded history itself is many screens tall or only one row high.
        tip.style.setProperty('--badge-sheet-left', bounds ? `${Math.max(0, bounds.left)}px` : '');
        tip.style.setProperty('--badge-sheet-right', bounds ? `${Math.max(0, document.documentElement.clientWidth - bounds.right)}px` : '');
        const slice = window.lwcVisibleFrame();
        const clipped = window.frameElement?.closest('#detailsModal') || slice.top > 0.5 || slice.bottom < window.innerHeight - 0.5;
        tip.style.setProperty('--badge-sheet-bottom', clipped ? `${Math.max(0, window.innerHeight - slice.bottom)}px` : '');
        tip.dataset['side'] = 'sheet';
        tip.style.left = '';
        tip.style.top = '';
        tip.style.maxHeight = clipped ? `${Math.max(32, slice.bottom - slice.top - BADGE_CARD_OVERHANG)}px` : '';
        tip.style.maxWidth = '';
        return;
    }
    const overhang = tip.classList.contains('is-card') ? BADGE_CARD_OVERHANG : 0;
    const gap = 10;
    const edge = 8;
    const header = pageHeaderForBadge(badge, frame);
    const headerBottom = header?.classList.contains('visible') ? header.getBoundingClientRect().bottom : 0;
    const view = visibleProfileBounds(frame) ?? window.lwcVisibleFrame();
    const bottomEdge = Math.min(view.bottom, window.lwcPopupBottom?.(frame ?? badge) ?? view.bottom);
    const topEdge = Math.max(view.top, headerBottom) + edge;
    const leftEdge = Math.max(edge, bounds?.left ?? edge);
    const rightEdge = Math.min(document.documentElement.clientWidth - edge, bounds?.right ?? Infinity);
    const preferredWidth = tip.classList.contains('has-tray') ? '22rem' : tip.classList.contains('is-card') ? '17.5rem' : '20rem';
    tip.style.maxWidth = `min(${preferredWidth}, ${Math.max(0, rightEdge - leftEdge)}px)`;
    const rect = ownerBounds(badge, bounds);
    tip.style.maxHeight = '';
    // Entrance transforms change painted bounds, never the layout box we fit.
    let tipRect = { width: tip.offsetWidth, height: tip.offsetHeight };
    const belowTop = Math.max(topEdge + overhang, rect.bottom + gap + overhang);
    const aboveRoom = rect.top - gap - topEdge - overhang;
    const belowRoom = bottomEdge - belowTop - edge;
    const below = tipRect.height > aboveRoom && belowRoom > aboveRoom;
    const room = below ? belowRoom : aboveRoom;
    // A short viewport can leave more room beside the badge, including at page zoom.
    const deviceLimitsBottom = bottomEdge < view.bottom
        || (window.visualViewport?.height ?? window.innerHeight) < window.innerHeight - 0.5;
    if (badgeTipMode === 'card' && tipRect.height > room) {
        const rightSpace = rightEdge - rect.right - gap;
        const leftSpace = rect.left - gap - leftEdge;
        const onRight = rightSpace >= tipRect.width || (leftSpace < tipRect.width && rightSpace >= leftSpace);
        const sideWidth = onRight ? rightSpace : leftSpace;
        const sideHeight = bottomEdge - edge - topEdge - overhang;
        let fitsBeside = sideWidth >= tipRect.width;
        if (!fitsBeside && deviceLimitsBottom && sideWidth > 0) {
            // Narrow a short card only if its entire explanation fits at that width.
            const originalWidth = tip.style.maxWidth;
            tip.style.maxWidth = `${sideWidth}px`;
            const content = tip.querySelector<HTMLElement>('.badge-tip-content')!;
            fitsBeside = tip.offsetWidth <= sideWidth + 1 && tip.offsetHeight <= sideHeight
                && content.scrollWidth <= content.clientWidth + 1 && content.scrollHeight <= content.clientHeight + 1;
            if (!fitsBeside) tip.style.maxWidth = originalWidth;
        }
        if (fitsBeside) {
            tip.style.maxHeight = `${Math.max(32, sideHeight)}px`;
            const center = rect.top + rect.height / 2;
            const height = tip.offsetHeight;
            const top = Math.max(topEdge + overhang, Math.min(center - height / 2, bottomEdge - edge - height));
            tip.dataset['side'] = onRight ? 'right' : 'left';
            tip.style.left = `${Math.round(onRight ? rect.right + gap : rect.left - gap - tip.offsetWidth)}px`;
            tip.style.top = `${Math.round(top)}px`;
            tip.style.setProperty('--badge-tip-arrow-y', `${Math.max(12, Math.min(height - 12, center - top))}px`);
            tip.style.setProperty('--badge-tip-origin', onRight ? '0 50%' : '100% 50%');
            return;
        }
    }
    // A long overflow list scrolls beside its owner instead of covering the
    // badge during touch activation or growing the document under the pointer.
    tip.style.maxHeight = `${Math.max(32, room)}px`;
    tipRect = { width: tip.offsetWidth, height: tip.offsetHeight };
    const center = rect.left + rect.width / 2;
    const left = Math.min(Math.max(center - tipRect.width / 2, leftEdge), rightEdge - tipRect.width);
    const top = Math.max(topEdge + overhang, Math.min(below ? belowTop : rect.top - tipRect.height - gap,
        bottomEdge - tipRect.height - edge));
    tip.dataset['side'] = below ? 'below' : 'above';
    tip.style.left = `${Math.round(left)}px`;
    tip.style.top = `${Math.round(top)}px`;
    tip.style.setProperty('--badge-tip-arrow', `${Math.round(Math.max(12, Math.min(center - left, tipRect.width - 12)))}px`);
    // The card grows out of the badge that was chosen.
    tip.style.setProperty('--badge-tip-origin', `${Math.round(center - left)}px ${below ? '0' : '100%'}`);
}

function openBadgeCard(tip: HTMLElement, badge: HTMLElement, text: string): void {
    badgeTipChanging = true;
    // A pointer can activate the badge while focus still belongs to the profile around it.
    // Give the native dialog the badge as its return target before it takes focus.
    const inProfileHistory = !!window.frameElement?.closest('#detailsModal') || !!badge.closest('#athleteHighlights');
    if (inProfileHistory && document.activeElement !== badge) badge.focus({ preventScroll: true });
    badgeTipMode = 'card';
    const sheet = isBadgeSheet();
    fillBadgeTip(tip, text, badge, 'card');
    tip.setAttribute('role', 'dialog');
    tip.setAttribute('aria-hidden', 'false');
    tip.setAttribute('aria-label', overflowStash.has(badge) ? text.split('\n')[0] || text : text.split(':')[0] || text);
    tip.setAttribute('aria-modal', String(sheet));
    badge.setAttribute('aria-expanded', 'true');
    if (badge.ownerDocument === document) badge.setAttribute('aria-controls', tip.id);
    badge.removeAttribute('aria-describedby');
    const dialog = tip as HTMLDialogElement;
    // Place before native dialog focus can scroll an unpositioned control.
    placeBadgeTip(tip, badge);
    setBadgeScrollLock(sheet, badge);
    if (sheet) dialog.showModal();
    else dialog.show();
    placeBadgeTip(tip, badge);
    badge.classList.add('is-badge-tip-owner');
    tip.querySelector<HTMLElement>('.badge-tip-content')?.focus({ preventScroll: true });
    badgeTipChanging = false;
}

function leaveBadgeTip(tip: HTMLElement): void {
    // A short exit for the card: a detached copy fades out while the live
    // popover is already free for the next badge.
    if (badgeReducedMotion.matches || tip.hidden || !tip.classList.contains('is-card')) return;
    const ghost = tip.cloneNode(true) as HTMLElement;
    ghost.classList.replace('badge-tip', 'badge-tip-exit');
    ghost.removeAttribute('id');
    ghost.querySelectorAll('[id]').forEach(el => el.removeAttribute('id'));
    ghost.removeAttribute('aria-modal');
    ghost.removeAttribute('aria-label');
    ghost.setAttribute('role', 'presentation');
    ghost.inert = true;
    ghost.setAttribute('aria-hidden', 'true');
    ghost.classList.add('is-leaving');
    tip.after(ghost);
    const drop = () => ghost.remove();
    ghost.addEventListener('animationend', event => { if (event.target === ghost) drop(); });
    ghost.addEventListener('animationcancel', drop);
    window.setTimeout(drop, 400);
}

function showBadgeTip(badge: HTMLElement, mode: BadgeTipMode = 'peek'): void {
    // Keep the interaction local when the frame spans the reading area. Only
    // a clipped frame needs the parent to host its card outside that boundary.
    const history = mode === 'card' ? window.frameElement : null;
    const viewport = visibleProfileBounds(history);
    if (history && viewport && window.parent.LwcBadges) {
        const rect = history.getBoundingClientRect();
        if (rect.top > viewport.top + 1 || rect.bottom < viewport.bottom - 1) {
            hideBadgeTip();
            window.parent.LwcBadges.openProfileBadgeCard(badge, overflowStash.get(badge));
            badgeTipDismissedOwner = badge;
            return;
        }
    }
    if (mode === 'peek' && badge === badgeTipDismissedOwner) return;
    if (mode === 'card') badgeTipDismissedOwner = null;
    if (badgeTipChanging || (mode === 'peek' && badgeTipMode === 'card')) return;
    cancelBadgeTipDismiss();
    if (badgeTipOwner === badge) {
        badgeTipHadOwnerFocus ||= badge.contains(document.activeElement);
        // A hover peek becomes the full card when the badge is chosen.
        if (mode === 'card' && badgeTipMode !== 'card' && badgeTip) {
            openBadgeCard(badgeTip, badge, getBadgeTipText(badge));
        }
        return;
    }
    const text = getBadgeTipText(badge);
    if (!text || !badge.isConnected) return;
    hideBadgeTip();
    badgeTipOriginalTitle = badge.getAttribute('title');
    badgeTipOriginalData = badge.getAttribute('data-badge-tip');
    badgeTipOriginalDescription = badge.getAttribute('aria-describedby');
    const title = badge.getAttribute('title');
    if (title) {
        badge.setAttribute('data-badge-tip', title);
        badge.removeAttribute('title');
    }
    const tip = ensureBadgeTip();
    badgeTipOwner = badge;
    badgeTipHadOwnerFocus = badge.contains(document.activeElement);
    // Tooltips in an embedded athlete dialog must share its non-inert portal.
    const frame = ownerFrame(badge);
    const host = frame?.closest('#detailsModal') || badge.closest('#detailsModal, #athleteDialogRuntime') || document.body;
    if (tip.parentElement !== host) host.appendChild(tip);
    badgeTipMode = 'peek';
    tip.setAttribute('role', 'tooltip');
    tip.removeAttribute('aria-modal');
    tip.removeAttribute('aria-label');
    tip.hidden = false;
    if (mode === 'card') openBadgeCard(tip, badge, text);
    else {
        fillBadgeTip(tip, text, badge, 'peek');
        placeBadgeTip(tip, badge);
    }
    // Most badge names already include the explanation. Repeating it as an
    // accessible description makes screen readers announce the same text twice.
    const alreadyNamed = (badge.getAttribute('aria-label') || '').toLowerCase().includes(text.toLowerCase());
    if (mode === 'peek') {
        tip.setAttribute('aria-hidden', alreadyNamed ? 'true' : 'false');
        if (!alreadyNamed) badge.setAttribute('aria-describedby', [badgeTipOriginalDescription, tip.id].filter(Boolean).join(' '));
    }
    badgeTipOwner = badge;
    badgeTipHadOwnerFocus = badge.contains(document.activeElement);
    const shownBounds = badgeTipOwnerBounds = ownerBounds(badge);
    const pageHeader = pageHeaderForBadge(badge, frame);
    let headerVisible = pageHeader?.classList.contains('visible');
    badgeTipObserver = new MutationObserver(() => {
        const bounds = badgeTipMode === 'peek' ? ownerBounds(badge) : null;
        const visible = pageHeader?.classList.contains('visible');
        if (!badge.isConnected || !badge.getClientRects().length || badge.closest('[hidden], [inert]')
            || badge.getAttribute('title') !== null || getBadgeTipText(badge) !== text
            || (bounds && (Math.abs(bounds.left - shownBounds.left) > 0.5 || Math.abs(bounds.top - shownBounds.top) > 0.5
            || Math.abs(bounds.width - shownBounds.width) > 0.5 || Math.abs(bounds.height - shownBounds.height) > 0.5))) {
            hideBadgeTip();
        } else if (visible !== headerVisible) {
            // Native focus can scroll a badge into view before the sticky header becomes visible.
            headerVisible = visible;
            placeBadgeTip(tip, badge);
        }
    });
    badgeTipObserver.observe(badge.ownerDocument.body, { childList: true, subtree: true, attributes: true,
        attributeFilter: ['title', 'data-badge-tip', 'hidden', 'inert', 'class', 'style'] });
    if (frame) badge.ownerDocument.defaultView?.addEventListener('pagehide', dismissProfileCard);
}

function dismissProfileCard(): void { hideBadgeTip(); }

function hideBadgeTip(restoreFocus = false): void {
    if (badgeTipChanging) return;
    badgeTipChanging = true;
    cancelBadgeTipDismiss();
    badgeTipObserver?.disconnect();
    badgeTipObserver = null;
    const owner = badgeTipOwner;
    if (owner && owner.ownerDocument !== document) owner.ownerDocument.defaultView?.removeEventListener('pagehide', dismissProfileCard);
    if (restoreFocus) badgeTipDismissedOwner = owner?.matches(':hover') ? owner : null;
    const active = document.activeElement;
    const wasCard = badgeTipMode === 'card';
    if (badgeTip) {
        leaveBadgeTip(badgeTip);
        if (badgeTip.open) badgeTip.close();
        badgeTip.hidden = true;
    }
    setBadgeScrollLock(false);
    if (owner?.isConnected && owner.getClientRects().length && !owner.closest('[hidden], [inert]')
        && (badgeTip?.contains(active) || (restoreFocus && wasCard) || (restoreFocus && badgeTipHadOwnerFocus
            && (active === document.body || active === document.documentElement)))) {
        // Keep the owner set during focus restoration: focusin then sees the
        // same explanation instead of reopening a card that is being closed.
        owner.focus({ preventScroll: true });
    }
    badgeTipOwner = null;
    badgeTipOwnerBounds = null;
    badgeTipPointerDown = false;
    badgeTipHadOwnerFocus = false;
    badgeTipMode = 'peek';
    badgeTipChanging = false;
    if (!owner) return;
    owner.classList.remove('is-badge-tip-owner');
    owner.removeAttribute('aria-expanded');
    owner.removeAttribute('aria-controls');
    // Do not overwrite a title deliberately changed by a renderer while open.
    if (!owner.hasAttribute('title') && badgeTipOriginalTitle !== null) owner.setAttribute('title', badgeTipOriginalTitle);
    if (badgeTipOriginalData === null) owner.removeAttribute('data-badge-tip');
    else owner.setAttribute('data-badge-tip', badgeTipOriginalData);
    if (badgeTipOriginalDescription === null) owner.removeAttribute('aria-describedby');
    else owner.setAttribute('aria-describedby', badgeTipOriginalDescription);
}

function scheduleBadgeTipDismiss(): void {
    cancelBadgeTipDismiss();
    if (badgeTipMode === 'card') return;
    if (badgeTipPointerDown || badgeTipOwner?.contains(document.activeElement) || badgeTip?.contains(document.activeElement)) return;
    // Permit travel across the small arrow/gap to a hoverable explanation.
    badgeTipDismissTimer = window.setTimeout(hideBadgeTip, 140);
}

function isBadgeTipHovered(): boolean {
    return !!(badgeTipOwner?.matches(':hover') || badgeTip?.matches(':hover'));
}

function badgeTipTarget(target: EventTarget | null): HTMLElement | null {
    if (!(target instanceof Element)) return null;
    const badge = target.closest<HTMLElement>(BADGE_TIP_TARGET);
    if (!badge || badge.closest('#modalBadgeStrip')) return null;
    return badge;
}

if (!window.__lwcBadgeTipBound) {
    window.__lwcBadgeTipBound = true;
    document.addEventListener('pointerover', event => {
        if (event.pointerType === 'touch') return;
        if (event.target instanceof Node && badgeTip?.contains(event.target)) {
            cancelBadgeTipDismiss();
            return;
        }
        const badge = badgeTipTarget(event.target);
        if (badge && badge !== badgeTipOwner) showBadgeTip(badge);
        else if (badge) cancelBadgeTipDismiss();
        else if (badgeTipOwner) scheduleBadgeTipDismiss();
    });
    document.addEventListener('pointerout', event => {
        if (badgeTipDismissedOwner?.contains(event.target as Node)
            && !(event.relatedTarget instanceof Node && badgeTipDismissedOwner.contains(event.relatedTarget))) badgeTipDismissedOwner = null;
        if (!badgeTipOwner || event.pointerType === 'touch') return;
        const next = event.relatedTarget instanceof Node ? event.relatedTarget : null;
        if (next && (badgeTipOwner.contains(next) || badgeTip?.contains(next))) return;
        if (badgeTipTarget(event.target) === badgeTipOwner || (event.target instanceof Node && badgeTip?.contains(event.target))) scheduleBadgeTipDismiss();
    });
    document.addEventListener('focusin', event => {
        if (badgeTipChanging) return;
        if (event.target instanceof Node && badgeTip?.contains(event.target)) {
            cancelBadgeTipDismiss();
            badgeTip.setAttribute('aria-hidden', 'false');
            return;
        }
        const badge = badgeTipTarget(event.target);
        if (badge && badge !== badgeTipTouchTarget) showBadgeTip(badge);
        else if (badgeTipOwner && !badgeTipPointerDown && !isBadgeTipHovered()) hideBadgeTip();
    });
    document.addEventListener('focusout', event => {
        if (event.target === badgeTipDismissedOwner) badgeTipDismissedOwner = null;
        if (badgeTipChanging || badgeTipMode === 'card') return;
        if (!badgeTipOwner || !(event.target === badgeTipOwner || (event.target instanceof Node && badgeTip?.contains(event.target)))) return;
        const next = event.relatedTarget instanceof Node ? event.relatedTarget : null;
        if (next && (badgeTipOwner.contains(next) || badgeTip?.contains(next))) return;
        if (!badgeTipPointerDown && !isBadgeTipHovered()) hideBadgeTip();
    });
    document.addEventListener('keydown', event => {
        if (event.key === 'Tab' && badgeTipMode === 'card' && badgeTip?.contains(event.target as Node)) {
            const controls = Array.from(badgeTip.querySelectorAll<HTMLElement>('[tabindex="0"], button'));
            const index = controls.indexOf(document.activeElement as HTMLElement);
            if (isBadgeSheet()) {
                event.preventDefault();
                controls[(index + (event.shiftKey ? -1 : 1) + controls.length) % controls.length]?.focus();
            }
            // The enclosing athlete dialog must not steal focus from its child.
            event.stopPropagation();
        }
        if (event.key === 'Escape' && badgeTipOwner) {
            event.preventDefault();
            event.stopPropagation();
            hideBadgeTip(true);
        }
    }, true);
    // Enter or Space on a focused badge opens the full card, as a tap does.
    document.addEventListener('keydown', event => {
        if (event.key !== 'Enter' && event.key !== ' ') return;
        const badge = badgeTipTarget(event.target);
        if (!badge || badge.matches('a')) return;
        event.preventDefault();
        event.stopPropagation();
        showBadgeTip(badge, 'card');
    }, true);
    document.addEventListener('pointerdown', event => {
        badgeTipPointerDown = event.target instanceof Node && !!badgeTip?.contains(event.target);
        badgeTipTouchTarget = event.pointerType === 'touch' ? badgeTipTarget(event.target) : null;
    });
    document.addEventListener('pointerup', event => {
        // Touch activation can focus during the compatibility click after up.
        if (event.pointerType === 'touch') return;
        badgeTipPointerDown = false;
        if (badgeTipOwner && !isBadgeTipHovered()) scheduleBadgeTipDismiss();
    });
    document.addEventListener('pointercancel', () => { badgeTipTouchTarget = null; badgeTipPointerDown = false; });
    // Show touch explanations after activation so a focus tooltip cannot
    // intercept the pointerup/click that is still on its way to the badge.
    document.addEventListener('click', event => {
        const badge = badgeTipTarget(event.target);
        if (badge && !badge.matches('a')) showBadgeTip(badge, 'card');
        else if (!badge && !(event.target instanceof Node && badgeTip?.contains(event.target))) hideBadgeTip(true);
        badgeTipTouchTarget = null;
        badgeTipPointerDown = false;
    });
    window.addEventListener('scroll', event => {
        if (!badgeTipOwner || isBadgeSheet() || (event.target instanceof Node && badgeTip?.contains(event.target))) return;
        // A scroll queued before pointerover can arrive after the card opens.
        // Dismiss only when its anchor has actually moved from the shown position.
        const bounds = ownerBounds(badgeTipOwner);
        if (!badgeTipOwnerBounds || Math.abs(bounds.left - badgeTipOwnerBounds.left) > 0.5
            || Math.abs(bounds.top - badgeTipOwnerBounds.top) > 0.5) hideBadgeTip();
    }, { capture: true, passive: true });
    window.addEventListener('resize', () => {
        if (!badgeTipOwner || !badgeTip) return;
        if (isBadgeSheet() && badgeTip.dataset['side'] === 'sheet') placeBadgeTip(badgeTip, badgeTipOwner);
        else hideBadgeTip(true);
    }, { passive: true });
    const refitBadgeViewport = () => {
        if (badgeTipOwner && badgeTip) placeBadgeTip(badgeTip, badgeTipOwner);
    };
    window.visualViewport?.addEventListener('resize', refitBadgeViewport);
    window.visualViewport?.addEventListener('scroll', refitBadgeViewport);
    window.addEventListener('pagehide', () => hideBadgeTip());
}

/* =========================
   Collectible light
   =========================
   A pointer over a badge moves a soft highlight across its face and nudges
   the glyph the other way, so the badge reads as a struck coin, not a sticker.
   Only custom properties change; the badge box never moves. */
let badgeLightTarget: HTMLElement | null = null;
let badgeLightEvent: PointerEvent | null = null;
let badgeLightFrame = 0;

function clearBadgeLight(): void {
    const target = badgeLightTarget;
    if (!target) return;
    ['--badge-mx', '--badge-my', '--badge-px', '--badge-py'].forEach(name => target.style.removeProperty(name));
    badgeLightTarget = null;
}

function applyBadgeLight(): void {
    badgeLightFrame = 0;
    const event = badgeLightEvent;
    if (!event || badgeReducedMotion.matches) return;
    const badge = event.target instanceof Element ? event.target.closest<HTMLElement>('.badge-class') : null;
    if (badge !== badgeLightTarget) clearBadgeLight();
    if (!badge || badge.classList.contains('badge-overflow-count') || badge.closest('.athlete-name-links')) return;
    const rect = badge.getBoundingClientRect();
    if (!rect.width || !rect.height) return;
    const x = Math.min(1, Math.max(0, (event.clientX - rect.left) / rect.width));
    const y = Math.min(1, Math.max(0, (event.clientY - rect.top) / rect.height));
    badge.style.setProperty('--badge-mx', `${(x * 100).toFixed(1)}%`);
    badge.style.setProperty('--badge-my', `${(y * 100).toFixed(1)}%`);
    badge.style.setProperty('--badge-px', `${((0.5 - x) * 3).toFixed(2)}px`);
    badge.style.setProperty('--badge-py', `${((0.5 - y) * 3).toFixed(2)}px`);
    badgeLightTarget = badge;
}

if (!window.__lwcBadgeLightBound) {
    window.__lwcBadgeLightBound = true;
    document.addEventListener('pointermove', event => {
        if (event.pointerType === 'touch' || badgeReducedMotion.matches) return;
        badgeLightEvent = event;
        if (!badgeLightFrame) badgeLightFrame = window.requestAnimationFrame(applyBadgeLight);
    }, { passive: true });
    document.addEventListener('pointerleave', () => { window.cancelAnimationFrame(badgeLightFrame); badgeLightFrame = 0; badgeLightEvent = null; clearBadgeLight(); });
}

/* =========================
   Newly earned
   =========================
   An unseen award arriving in the feed receives a short mint:
   it pops in, a ring rolls off it and a glint crosses its face. Each event
   celebrates once per visit. */
const BADGE_CELEBRATED_KEY = 'lwcBadgeCelebrated:v1';
const celebrated = new Set<string>();
try {
    const saved: unknown = JSON.parse(sessionStorage.getItem(BADGE_CELEBRATED_KEY) || '[]');
    if (Array.isArray(saved)) saved.filter((key): key is string => typeof key === 'string').forEach(key => celebrated.add(key));
} catch { /* The in-memory set still deduplicates feed refreshes. */ }
const badgeCelebrations = new Map<HTMLElement, number>();

function stopBadgeCelebration(badge: HTMLElement): void {
    window.clearTimeout(badgeCelebrations.get(badge));
    badgeCelebrations.delete(badge);
    badge.classList.remove('badge-earned');
    badge.style.removeProperty('--badge-i');
}

function celebrateBadges(scope: Element | null | undefined): void {
    // Only the feed's actual unseen/arrival path may call this. The renderer
    // identifies gained awards from event data, never from dates or prose.
    const row = scope?.closest<HTMLElement>('tr[data-badge-earned="true"]');
    const key = row?.dataset['eventId'];
    if (!key || celebrated.has(key)) return;
    celebrated.add(key);
    try { sessionStorage.setItem(BADGE_CELEBRATED_KEY, JSON.stringify([...celebrated])); } catch {}
    if (badgeReducedMotion.matches) return;
    const badges = Array.from(row.querySelectorAll<HTMLElement>('.event-message-cell .badge-class:not(.badge-overflow-count)'));
    badges.forEach((badge, index) => {
        stopBadgeCelebration(badge);
        badge.style.setProperty('--badge-i', String(index));
        badge.classList.add('badge-earned');
        badgeCelebrations.set(badge, window.setTimeout(() => stopBadgeCelebration(badge), 1500 + index * 90));
    });
}

function clearBadgeMotion(): void {
    window.cancelAnimationFrame(badgeLightFrame);
    badgeLightFrame = 0;
    badgeLightEvent = null;
    clearBadgeLight();
    badgeCelebrations.forEach((_, badge) => stopBadgeCelebration(badge));
    document.querySelectorAll('.badge-tip-exit').forEach(el => el.remove());
}

if (!window.LwcBadges) {
    window.LwcBadges = {
        searchParts: badgeSearchParts,
        celebrate: celebrateBadges,
        rarity: getBadgeRarity,
        openProfileBadgeCard(owner, badges) {
            if (badges) overflowStash.set(owner, badges);
            showBadgeTip(owner, 'card');
        },
        makeMedal: makeBadgeMedal,
        makeOverflowMedal,
        overflowItems: owner => overflowStash.get(owner),
        stashOverflow(owner, html) {
            const template = document.createElement('template');
            template.innerHTML = html;
            overflowStash.set(owner, Array.from(template.content.children).map(el => ({
                text: el.getAttribute('title') || '', html: el.outerHTML
            })));
        }
    };
    window.matchMedia(badgeReducedMotion.media).addEventListener('change', event => { if (event.matches) clearBadgeMotion(); });
    window.addEventListener('pagehide', clearBadgeMotion);
}

window.computeBadges = window.computeBadges || function () {};
window.pickIconForServerBadge = pickIconForServerBadge;
window.pickBackgroundForServerBadge = pickBackgroundForServerBadge;
window.makeTooltipFromServerBadge = makeTooltipFromServerBadge;
window.pickClickUrl = pickClickUrl;
window.finalStandingsUrl = finalStandingsUrl;
window.getBadgeFamilyClass = getBadgeFamilyClass;
window.getBadgeRarity = getBadgeRarity;
window.styleWithBadgeVars = styleWithBadgeVars;

export {};
