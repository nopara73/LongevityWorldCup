const leaderboardPageAssets = document.currentScript.dataset;
(function () {
let currentLeaderboardDocumentTitle = /^\/athlete\/[^/]+\/?$/i.test(window.location.pathname)
    ? 'Longevity World Cup'
    : document.title;
const runtimeRoot = document.getElementById('athleteDialogRuntime');
if (!runtimeRoot) {
    console.error('Athlete dialog runtime root was not found.');
    return;
}

// Embedded pages have controls of their own. Look up leaderboard and profile
// controls within this root, leaving page-wide DOM operations on the document.
function getRuntimeElementById(id) {
    return runtimeRoot.querySelector(`#${CSS.escape(id)}`);
}

// Each athlete row is its name's link, stretched over the row. Older WebKit
// placed such a link against the table instead, where it would cover every
// row; there the row keeps its own press and the name its own link. So does
// a browser that cannot read the nested rule that stretches the link.
(function checkRowLinks() {
    if (!runtimeRoot.querySelector('.leaderboard > table')) return;
    if (!window.CSS?.supports?.('selector(&)')) {
        document.documentElement.classList.add('lb-rows-unlinked');
        return;
    }
    const probe = document.createElement('table');
    probe.setAttribute('aria-hidden', 'true');
    probe.style.cssText = 'position:absolute;top:0;left:0;visibility:hidden;border-spacing:0;pointer-events:none';
    probe.innerHTML = '<tbody><tr><td style="padding:0;height:7px"></td></tr><tr style="position:relative"><td style="padding:0;height:5px"><i style="position:absolute;inset:0"></i></td></tr></tbody>';
    document.body.append(probe);
    const row = probe.rows[1].getBoundingClientRect();
    const link = probe.querySelector('i').getBoundingClientRect();
    probe.remove();
    if (Math.abs(link.top - row.top) > 0.5 || Math.abs(link.height - row.height) > 0.5) {
        document.documentElement.classList.add('lb-rows-unlinked');
    }
})();

// Compact rows hide badges and contact links. Stay on that athlete, or
// on a visible column heading if the wider heading lost its action.
runtimeRoot.querySelector('.leaderboard > table')?.addEventListener('focusout', event => {
    const link = event.target;
    if (event.relatedTarget || !(link instanceof HTMLAnchorElement) || link.getClientRects().length) return;
    const row = link.closest('tr');
    requestAnimationFrame(() => {
        if (!row?.isConnected || document.activeElement !== document.body) return;
        const replacement = row.querySelector('a.athlete-name')
            || [...row.querySelectorAll('.leaderboard-column-order, .leaderboard-metric-link')].find(item => item.getClientRects().length);
        replacement?.focus();
    });
});

const sidebar = runtimeRoot.querySelector('.sidebar');
const filterSearch = sidebar?.querySelector('.sidebar-finder input');
let athleteResults = [];
let athletesByName = new Map();
const athletesBySlug = new Map();
// The board filters public identities in its footer. Fetch full archived
// profiles only for the dialog, and never add either to athleteResults.
const archiveRows = [...runtimeRoot.querySelectorAll('tr[data-archive-slug]')];
let archiveEntries = [];
let archivedProfiles = [];
let toArchivedProfile;
let leaderboardOrderingSnapshot = null;
// Search filters the already-ranked field. Reuse its ranks, metric precision,
// and sidebar alternatives until the cohort or its results change.
const leaderboardSearchFields = new Map();
const flagTeamsByField = new WeakMap();
const flagSearchRows = new Map();
let filterCountSections;
const isAthleteDialogOnlyRuntime = runtimeRoot.dataset.athleteDialogOnly === 'true';
const archiveSlugs = new Set(archiveRows.map(row => normalizeAthleteSlugForLookup(row.dataset.archiveSlug)));
const archiveAliases = new Set();
if (isAthleteDialogOnlyRuntime) {
    // Articles have no archive rows. The embedded highlights already carry
    // the names and permanent links, even when the full archive is offline.
    const highlights = document.getElementById('events-root')
        || getRuntimeElementById('athleteModalDeferredSectionsTemplate')?.content.getElementById('athleteHighlights');
    for (const identity of JSON.parse(highlights?.dataset.archivedIdentities || '[]')) {
        archiveSlugs.add(normalizeAthleteSlugForLookup(identity.AthleteSlug));
        archiveAliases.add(normalizeAthleteSlugForLookup(identity.Name));
        archiveAliases.add(normalizeAthleteSlugForLookup(identity.DisplayName));
    }
}
let athleteResultsReady = false;
let athleteResultsLoadPromise = null;
let athleteResultsSource = null;
let renderedLeaderboardSelection = '';
let renderedLeaderboardFilterUrlKey = null;
let pendingLeaderboardEdits = false;
let renderedStandingsComparable = false;
let athleteDialogReturnFocus = null;
const defaultProfilePic = leaderboardPageAssets.defaultProfilePic;

// Capture this before opening a modal mutates the route. The skip itself is
// deferred until the athlete snapshot supplies the portrait content ID.
let initialAthleteSlugToSkipForGuessMyAge = getAthleteSlugToSkipFromURL();

function getCanonicalFlagName(flag) {
    return window.LwcFlags.getCanonicalFlagName(flag);
}

function getFlagFilterKey(flag) {
    return window.LwcFlags.getFlagFilterKey(flag);
}

function getFlagRankKey(flag) {
    const flagKey = getFlagFilterKey(flag);
    return flagKey ? `flag:${flagKey}` : '';
}

function decodeFilterUrlToken(token) {
    let decoded = String(token || '');
    for (let i = 0; i < 2; i++) {
        try {
            const next = decodeURIComponent(decoded);
            if (next === decoded) break;
            decoded = next;
        } catch (_) {
            break;
        }
    }

    return decoded.trim();
}

function parseFiltersParam(filtersParam) {
    return String(filtersParam || '')
        .split(',')
        .map(decodeFilterUrlToken)
        .filter(Boolean);
}

function serializeFiltersParam(filters) {
    return filters.map(filter => encodeURIComponent(filter)).join(',');
}

function getFlagIconCode(flag) {
    return window.LwcFlags.getFlagIconCode(flag);
}

function renderFlagLabel(flag) {
    return window.LwcFlags.renderFlagLabel(flag);
}

function getFlagRouteSlug(flag) {
    return window.LwcFlags.getFlagRouteSlug(flag);
}

function buildFlagHref(flag) {
    return window.LwcFlags.getFlagHref(flag);
}

function hasBortzRankData(athlete) {
    return athlete && athlete.bortzAgeReduction != null && Number.isFinite(athlete.bortzAgeReduction);
}

function athleteTrack(athlete) {
    return athlete.track ?? (hasBortzRankData(athlete) ? 'Professional' : 'Amateur');
}

function buildFiltersHref(filters) {
    const cleanFilters = (Array.isArray(filters) ? filters : [filters])
        .map(filter => String(filter || '').trim())
        .filter(Boolean);
    return cleanFilters.length > 0
        ? `/?filters=${serializeFiltersParam(cleanFilters)}`
        : '/leaderboard';
}

function buildViewHref(view) {
    return `/league/${encodeURIComponent(String(view || '').trim())}`;
}

function addBestRankCandidate(athlete, candidate) {
    if (!athlete || !candidate) return;

    const rank = Number(candidate.rank);
    if (!Number.isFinite(rank) || rank < 1) return;

    const normalized = {
        rank,
        leagueName: String(candidate.leagueName || candidate.leagueLabel || '').trim(),
        leagueLabel: String(candidate.leagueLabel || candidate.leagueName || '').trim(),
        leagueLabelHtml: candidate.leagueLabelHtml || null,
        leagueType: String(candidate.leagueType || 'other').trim(),
        href: candidate.href || null,
        targetBlank: !!candidate.targetBlank,
        tiePriority: Number.isFinite(candidate.tiePriority) ? candidate.tiePriority : 100
    };

    if (!normalized.leagueName && !normalized.leagueLabel) return;

    if (!Array.isArray(athlete.bestRankCandidates)) {
        athlete.bestRankCandidates = [];
    }

    const key = `${normalized.leagueType}|${normalized.leagueName || normalized.leagueLabel}`;
    const existingIndex = athlete.bestRankCandidates.findIndex(item => item.key === key);
    if (existingIndex >= 0) {
        const existing = athlete.bestRankCandidates[existingIndex];
        if (compareBestRankCandidates(normalized, existing) < 0) {
            athlete.bestRankCandidates[existingIndex] = { ...normalized, key };
        }
        return;
    }

    athlete.bestRankCandidates.push({ ...normalized, key });
}

function compareBestRankCandidates(a, b) {
    if (!a) return 1;
    if (!b) return -1;

    if (a.rank !== b.rank) return a.rank - b.rank;
    if (a.tiePriority !== b.tiePriority) return a.tiePriority - b.tiePriority;
    return String(a.leagueLabel || a.leagueName || '').localeCompare(String(b.leagueLabel || b.leagueName || ''));
}

function assignRankedBestCandidates(athletes, league) {
    athletes.forEach((athlete, index) => {
        const rank = athlete.playComparison ? athlete.playComparison.ranks[league.leagueType] : index + 1;
        addBestRankCandidate(athlete, { ...league, rank });
    });
}

function assignCrowdRanks(rows) {
    assignRankedBestCandidates(
        rows.filter(athlete => athlete.crowdCount >= CROWD_AGE_LEADERBOARD_MINIMUM_GUESS_COUNT
            && Number.isFinite(athlete.crowdAgeReduction)).sort(window.compareAthleteRankCrowdAge),
        {
            leagueName: 'Crowd Age',
            leagueLabel: 'Crowd Age leaderboard',
            leagueType: 'crowd',
            href: buildViewHref('crowd'),
            tiePriority: 13
        }
    );
}

function assignBestRankCandidates(athletes) {
    const rows = Array.isArray(athletes) ? athletes : [];
    const flagNames = new Map();
    rows.forEach(athlete => {
        if (athlete.flagFilterKey && !flagNames.has(athlete.flagFilterKey)) {
            flagNames.set(athlete.flagFilterKey, athlete.canonicalFlag);
        }
        athlete.bestRankCandidates = [];
        athlete.ranks = {};
        if (Number.isFinite(athlete.rank)) {
            addBestRankCandidate(athlete, {
                rank: athlete.rank,
                leagueName: 'Ultimate League',
                leagueLabel: 'Ultimate League',
                leagueType: 'ultimate',
                href: '/leaderboard',
                targetBlank: true,
                tiePriority: 0
            });
        }
    });

    // The board is ordered already, but the public helper also accepts an
    // unsorted field. Keep its caller's array intact.
    const ultimate = rows.slice().sort(window.compareAthleteRank);
    assignRankedBestCandidates(
        ultimate.filter(hasBortzRankData),
        {
            leagueName: 'Bortz Age',
            leagueLabel: 'Bortz Age leaderboard',
            leagueType: 'bortz',
            href: buildViewHref('bortz'),
            tiePriority: 10
        }
    );

    assignRankedBestCandidates(
        rows.filter(athlete => Number.isFinite(athlete.ageReduction)).sort(window.compareAthleteRankPhenoOnly),
        {
            leagueName: 'Pheno Age',
            leagueLabel: 'Pheno Age leaderboard',
            leagueType: 'pheno',
            href: buildViewHref('pheno'),
            tiePriority: 11
        }
    );

    assignRankedBestCandidates(
        rows.filter(athlete => !hasBortzRankData(athlete)).sort(window.compareAthleteRankPhenoOnly),
        {
            leagueName: 'Amateur League',
            leagueLabel: 'Amateur League',
            leagueType: 'amateur',
            href: buildFiltersHref('Amateur'),
            targetBlank: true,
            tiePriority: -1
        }
    );

    assignRankedBestCandidates(
        rows.filter(athlete => Number.isFinite(athlete.phenoAgeImprovement)).sort(window.compareAthleteRankPhenoImprovement),
        {
            leagueName: 'Pheno Improvement',
            leagueLabel: 'Pheno Improvement leaderboard',
            leagueType: 'pheno-improvement',
            href: buildViewHref('improvement'),
            tiePriority: 12
        }
    );

    assignRankedBestCandidates(
        rows.filter(athlete => Number.isFinite(athlete.bortzAgeImprovement)).sort(window.compareAthleteRankBortzImprovement),
        {
            leagueName: 'Bortz Improvement',
            leagueLabel: 'Bortz Improvement leaderboard',
            leagueType: 'bortz-improvement',
            href: buildViewHref('bortz-improvement'),
            tiePriority: 12
        }
    );

    assignCrowdRanks(rows);

    assignRankedBestCandidates(
        rows.filter(athlete => Number.isFinite(athlete.phenoPaceOfAging))
            .sort((a, b) => a.phenoPaceOfAging - b.phenoPaceOfAging),
        {
            leagueName: 'Pheno pace of aging',
            leagueLabel: 'Pheno pace of aging ranking',
            leagueType: 'pheno-pace',
            tiePriority: 14
        }
    );

    const bortzPace = athlete => athlete.lowestBortzAge != null && athlete.chronoAtLowestBortzAge > 0
        ? athlete.lowestBortzAge / athlete.chronoAtLowestBortzAge : null;
    assignRankedBestCandidates(
        rows.filter(athlete => Number.isFinite(bortzPace(athlete)))
            .sort((a, b) => bortzPace(a) - bortzPace(b)),
        {
            leagueName: 'Bortz pace of aging',
            leagueLabel: 'Bortz pace of aging ranking',
            leagueType: 'bortz-pace',
            tiePriority: 14
        }
    );

    // Use the same place for the profile details and the best league rank.
    const addLeagues = (keyFor, describe) => {
        const leagues = new Map();
        for (const athlete of ultimate) {
            const key = keyFor(athlete);
            if (!key) continue;
            let league = leagues.get(key);
            if (!league) {
                league = { rank: 0, details: describe(athlete, key) };
                leagues.set(key, league);
            }
            const rank = athlete.playComparison ? athlete.playComparison.ranks[league.details.leagueType] : ++league.rank;
            if (!rank) continue;
            athlete.ranks[key] = rank;
            addBestRankCandidate(athlete, { ...league.details, rank });
        }
    };
    addLeagues(athlete => athlete.division, ({ division }) => ({
        leagueName: division,
        leagueLabel: `${division} League`,
        leagueType: 'division',
        href: `/league/${window.slugifyName(division, true)}`,
        tiePriority: 20
    }));
    addLeagues(athlete => athlete.generation, ({ generation }) => ({
        leagueName: generation,
        leagueLabel: `${generation} League`,
        leagueType: 'generation',
        href: `/league/${window.slugifyName(generation, true)}`,
        tiePriority: 21
    }));
    addLeagues(
        ({ generation, division }) => generation && division && `${generation}_${division}`,
        ({ generation, division }, key) => ({
            leagueName: key,
            leagueLabel: `${generation} ${division} League`,
            leagueType: 'combination',
            href: buildFiltersHref([generation, division]),
            tiePriority: 22
        })
    );
    addLeagues(athlete => athlete.exclusiveLeague, ({ exclusiveLeague }) => ({
        leagueName: exclusiveLeague,
        leagueLabel: `${exclusiveLeague} League`,
        leagueType: 'exclusive',
        href: exclusiveLeague === 'Prosperan' ? '/league/prosperan' : buildFiltersHref(exclusiveLeague),
        tiePriority: 23
    }));
    addLeagues(
        athlete => athlete.flagFilterKey && `flag:${athlete.flagFilterKey}`,
        athlete => {
            const name = flagNames.get(athlete.flagFilterKey);
            return {
                leagueName: name,
                leagueLabel: name,
                leagueLabelHtml: renderFlagLabel(name),
                leagueType: 'flag',
                href: buildFlagHref(name),
                tiePriority: 24
            };
        }
    );
}

function renderBestRankLink(bestRankCandidate) {
    const candidate = bestRankCandidate;
    if (!getModalRankText(candidate?.rank)) return '';

    const label = candidate.leagueLabel || candidate.leagueName || 'Ultimate League';
    const labelHtml = candidate.leagueLabelHtml || escapeHtml(label);
    const preposition = candidate.leagueType === 'flag' ? 'for' : 'in the';
    const targetAttrs = candidate.targetBlank ? ' target="_blank" rel="noopener noreferrer"' : '';
    const league = candidate.href
        ? `<a href="${escapeHtml(candidate.href)}" class="league-link"${targetAttrs}>${labelHtml}</a>`
        : labelHtml;
    return standingMarkup(candidate.rank, `<span>${preposition} ${league}</span>`);
}

window.LwcLeaderboardBestRank = {
    addBestRankCandidate,
    assignBestRankCandidates,
    compareBestRankCandidates,
    computeBestLeagueRank,
    // Embedded views can rank their existing directory without opening a profile or fetching it again.
    bestRanksBySlug(athletes) {
        const profiles = athletes.filter(athlete => athlete.DateOfBirth && !athlete.Disqualification)
            .map(createProfileResultMapper());
        rankProfiles(profiles);
        const ranks = new Map();
        for (const profile of profiles) {
            if (!profile.hasPhenoRankData && !profile.bortzRankResult) continue;
            const best = computeBestLeagueRank(profile).bestCandidate;
            if (best) ranks.set(profile.athleteSlug, best);
        }
        return ranks;
    },
    renderBestRankLink
};

function getAthletePortraitUrls(athlete) {
    if (!athlete) return [];

    return [
        athlete.profilePicThumb,
        athlete.ProfilePicLeaderboardThumb,
        athlete.ProfilePicThumb,
        athlete.profilePic,
        athlete.ProfilePic
    ].filter((candidate, index, candidates) =>
        typeof candidate === 'string'
        && candidate.trim()
        && candidates.indexOf(candidate) === index);
}

function getAthletePortraitUrl(athlete) {
    return getAthletePortraitUrls(athlete)[0] || defaultProfilePic;
}

function wirePortraitFallback(img, athlete) {
    if (!img) return;

    const candidates = getAthletePortraitUrls(athlete);
    const toAbsoluteUrl = candidate => {
        try {
            return new URL(candidate, window.location.href).href;
        } catch (_) {
            return candidate;
        }
    };
    const currentSrc = toAbsoluteUrl(img.getAttribute('src') || img.src || '');
    const isDefaultArtwork = source => toAbsoluteUrl(source).split('?')[0] === toAbsoluteUrl(defaultProfilePic).split('?')[0];
    img.dataset.lwcImageRole = isDefaultArtwork(currentSrc) ? 'brand' : 'athlete';
    const currentIndex = candidates.findIndex(candidate => toAbsoluteUrl(candidate) === currentSrc);
    let nextCandidateIndex = currentIndex >= 0 ? currentIndex + 1 : 0;

    img.onerror = function () {
        const nextCandidate = candidates[nextCandidateIndex++];
        if (nextCandidate) {
            this.dataset.lwcImageRole = isDefaultArtwork(nextCandidate) ? 'brand' : 'athlete';
            this.src = nextCandidate;
            return;
        }

        this.onerror = null;
        this.dataset.lwcImageRole = 'brand';
        this.src = defaultProfilePic;
        this.classList.add('portrait-fallback');
    };
}

function initializeAthletePortraitMotion() {
    const podium = runtimeRoot.querySelector('.podium');
    const leaderboard = runtimeRoot.querySelector('.leaderboard > table');
    const profile = getRuntimeElementById('modalProfilePic');
    const profileModal = getRuntimeElementById('detailsModal');
    const profileContent = profileModal?.querySelector('.modal-content');

    // Each clip belongs to one exact photograph, not to future profile updates.
    const approvedMotions = [
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/benjamin_garden(?:_thumb_(?:sm|md))?_6683dd38d8317bb5a68b3053ca8dae7c53aad86cd1c6df1c1662e16fcbe83345\.webp$/,
            clip: '/assets/athlete-motion/benjamin-garden-wink-f9f888014d01'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/valerie_orsoni(?:_thumb_(?:sm|md))?_e280d5d1d7278450a5d37ba7e16eee54719d0acb125f54c18b0b9a9a43c41976\.webp$/,
            clip: '/assets/athlete-motion/valerie-orsoni-double-blink-ac418cfd20b2'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/anna_buky(?:_thumb_(?:sm|md))?_f36cf66df3a3f67ef88c000c32c0ae4093a7c174aaae81bbb2c0691c178fc1ec\.webp$/,
            clip: '/assets/athlete-motion/anna-buky-brow-a23ae4dbcd12'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/martin_helstab(?:_thumb_(?:sm|md))?_03fd37f6337cd4f2d8ecdfa1b824bb970ed8c83be1eeaf29db078d25e02a7966\.webp$/,
            clip: '/assets/athlete-motion/martin-helstab-breath-14f6a65f37ae'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/wen_z(?:_thumb_(?:sm|md))?_9d0f884164da2166825661b263042d63bbebda217511f97a72eec8887853590d\.webp$/,
            clip: '/assets/athlete-motion/wen-z-hair-bfadd735074b'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/tibor_konkoly(?:_thumb_(?:sm|md))?_d563d8ade182b2286dbbeb6519e54f88e48ad04c40a3111649c4b598b605e501\.webp$/,
            clip: '/assets/athlete-motion/tibor-konkoly-water-long-6c4b157156e0'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/charlotte_wong(?:_thumb_(?:sm|md))?_708c527def914308e9da42eaac2cde572770f4fe5c06fbb162b1c250c34b3391\.webp$/,
            clip: '/assets/athlete-motion/charlotte-wong-flex-eb91ac025e86'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/slamovits_tibor(?:_thumb_(?:sm|md))?_f1ed3c0f28481d62d0df3f463a5077dacad31c9927894f9fe6ef8dbc87d85b78\.webp$/,
            clip: '/assets/athlete-motion/slamovits-tibor-finger-tap-3f339e3278ca'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/qolars(?:_thumb_(?:sm|md))?_da84f1750d8a7b55779f34832c9990de28d12638ad0a2c6fa6102b33061e87f7\.webp$/,
            clip: '/assets/athlete-motion/qolars-lamp-glow-c5a88f188dd6'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/markus_mattiasson(?:_thumb_(?:sm|md))?_405a0d4169a2aab78e2a7a0fd4569cc92633f0b202a0f37a7abb2ef431662593\.webp$/,
            clip: '/assets/athlete-motion/markus-mattiasson-towel-sway-f3cafa2c6744'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/inka_land(?:_thumb_(?:sm|md))?_89251966a304b5b721333bd3a3c02d456f76a230e6549bdbb34c210a60814cca\.webp$/,
            clip: '/assets/athlete-motion/inka-land-earring-swing-bd59700f80ce'
        },
        {
            portrait: /^\/generated\/(?:thumbs|profiles)\/athletes\/tamas_toth(?:_thumb_(?:sm|md))?_613ab3be683feb657f8b3e3a6db17ecac97211f90f3d18b16f91bf50735c8781\.webp$/,
            clip: '/assets/athlete-motion/tamas-toth-racket-settle-4aad19063da3'
        }
    ];
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
    const bindings = new WeakMap();
    const active = new Map();
    const surfaces = new Map();
    const podiumPlayed = new Set();
    let profilePlayed = null;

    function motionFor(img) {
        try {
            const url = new URL(img.src, window.location.href);
            return url.origin === window.location.origin
                ? approvedMotions.find(motion => motion.portrait.test(url.pathname))
                : null;
        } catch (_) {
            return null;
        }
    }

    function hasPortraitIntent(img, directHover = img.matches(':hover')) {
        const link = img.closest('a');
        if (directHover || document.activeElement === img || (link && document.activeElement === link)) return true;
        return !!img.closest('tr[data-athlete-name]:hover')?.querySelector('.athlete-name[aria-details~="leaderboard-peek"]');
    }

    // Keep the still and clip in one bitmap rendering path. Returning to the
    // responsive <img> would change sharpness, even with a matching crop.
    function surfaceFor(img, motion) {
        const previous = surfaces.get(img);
        if (previous?.motion === motion && previous.wrapper === img.parentElement) return previous;
        previous?.dispose();
        const wrapper = img.parentElement;
        // The still photo remains usable without the optional motion visibility API.
        if (!wrapper || !img.naturalWidth || !img.checkVisibility?.()) return null;
        const root = document.createElement('span');
        root.className = 'athlete-portrait-motion';
        root.setAttribute('aria-hidden', 'true');
        const still = document.createElement('canvas');
        still.className = 'athlete-portrait-still';
        const live = document.createElement('canvas');
        live.className = 'athlete-portrait-frame';
        still.width = still.height = live.width = live.height = 320;
        const stillContext = still.getContext('2d', { alpha: false });
        const context = live.getContext('2d', { alpha: false });
        if (!stillContext || !context) return null;
        root.append(still, live);
        let disposed = false, playing = false;
        let frame = 0, until = 0;
        const photo = new Image();
        const sync = () => {
            const style = getComputedStyle(img);
            // Read the photo once before writing to its overlay. Interleaved reads
            // and writes force style resolution repeatedly during each video frame.
            const properties = ['transform', 'scale', 'rotate', 'translate', 'object-fit', 'object-position', 'object-view-box', 'outline'];
            const values = properties.map(property => style.getPropertyValue(property));
            const outlineOffset = `${parseFloat(style.outlineOffset) + img.clientLeft}px`;
            properties.forEach((property, index) => {
                const value = values[index];
                if (root.style.getPropertyValue(property) !== value) root.style.setProperty(property, value);
            });
            if (root.style.outlineOffset !== outlineOffset) root.style.outlineOffset = outlineOffset;
        };
        const size = () => {
            const style = getComputedStyle(img);
            const paddingX = parseFloat(style.paddingLeft) + parseFloat(style.paddingRight);
            const paddingY = parseFloat(style.paddingTop) + parseFloat(style.paddingBottom);
            const width = parseFloat(style.width) - (style.boxSizing === 'border-box'
                ? parseFloat(style.borderLeftWidth) + parseFloat(style.borderRightWidth) + paddingX : 0);
            const height = parseFloat(style.height) - (style.boxSizing === 'border-box'
                ? parseFloat(style.borderTopWidth) + parseFloat(style.borderBottomWidth) + paddingY : 0);
            if (!(width > 0 && height > 0)) return;
            const left = img.offsetLeft + img.clientLeft, top = img.offsetTop + img.clientTop;
            root.style.left = `${left}px`;
            root.style.top = `${top}px`;
            root.style.width = `${width}px`;
            root.style.height = `${height}px`;
            // Inline link baselines and fractional sizes are absent from the
            // integer offset/client measurements. Align the painted centres.
            for (const property of ['transform', 'scale', 'rotate', 'translate']) root.style.setProperty(property, 'none');
            const parentBox = root.getBoundingClientRect();
            const parentScaleX = parentBox.width / width || 1, parentScaleY = parentBox.height / height || 1;
            sync();
            const imageBox = img.getBoundingClientRect(), box = root.getBoundingClientRect();
            root.style.left = `${left + (imageBox.left + imageBox.width / 2 - box.left - box.width / 2) / parentScaleX}px`;
            root.style.top = `${top + (imageBox.top + imageBox.height / 2 - box.top - box.height / 2) / parentScaleY}px`;
        };
        const tick = now => {
            frame = 0;
            if (disposed || playing || !img.checkVisibility?.()) return;
            sync();
            if (now < until) frame = requestAnimationFrame(tick);
        };
        const follow = () => {
            until = performance.now() + 450;
            if (!disposed && !playing && !frame) frame = requestAnimationFrame(tick);
        };
        const resize = new ResizeObserver(size);
        const record = {
            motion, wrapper, live, context, sync, follow,
            setPlaying(value) {
                playing = value;
                if (value) { cancelAnimationFrame(frame); frame = 0; }
                else follow();
            },
            dispose() {
                if (disposed) return;
                active.get(img)?.stop();
                disposed = true;
                cancelAnimationFrame(frame);
                resize.disconnect();
                photo.removeAttribute('src');
                root.remove();
                wrapper.classList.remove('portrait-motion');
                if (surfaces.get(img) === record) surfaces.delete(img);
            }
        };
        surfaces.set(img, record);
        wrapper.classList.add('portrait-motion');
        img.after(root);
        resize.observe(img);
        photo.decoding = 'async';
        photo.fetchPriority = 'low';
        photo.src = img.src.replace('/generated/profiles/athletes/', '/generated/thumbs/athletes/')
            .replace(/(?:_thumb_(?:sm|md))?_([0-9a-f]{64}\.webp)(?=[?#]|$)/, '_thumb_md_$1');
        void photo.decode().then(() => {
            if (disposed || !img.isConnected || motionFor(img) !== motion) { record.dispose(); return; }
            stillContext.drawImage(photo, 0, 0, 320, 320);
            still.style.opacity = '1';
            follow();
        }, () => still.remove()); // The displayed photo remains underneath the clip.
        return record;
    }

    function play(img) {
        const motion = motionFor(img);
        if (reducedMotion.matches || !img.isConnected || !motion) return false;
        const playback = active.get(img);
        if (playback) {
            playback.replay();
            return false;
        }
        const wrapper = img.parentElement;
        if (!wrapper || !img.naturalWidth || !img.checkVisibility?.()) return false;
        const portrait = surfaceFor(img, motion);
        if (!portrait) return false;

        if (podium?.contains(img)) {
            podiumPlayed.add(motion);
            visiblePortraits?.unobserve(img);
        }
        if (img === profile) profilePlayed = motion;

        const video = document.createElement('video');
        video.className = 'athlete-portrait-motion';
        video.setAttribute('aria-hidden', 'true');
        video.tabIndex = -1;
        video.muted = true;
        video.defaultMuted = true;
        video.playsInline = true;
        video.disablePictureInPicture = true;
        video.preload = 'auto';
        video.hidden = true;
        const surface = portrait.live;
        const context = portrait.context;
        let frame = 0;
        let finishFrame = 0;
        let fadeTimer = 0;
        let visibleSince = 0;
        let finishing = false;
        let replayRequested = false;
        const stop = () => {
            if (active.get(img)?.stop !== stop) return;
            active.delete(img);
            cancelAnimationFrame(frame);
            cancelAnimationFrame(finishFrame);
            clearTimeout(fadeTimer);
            video.pause();
            video.remove();
            surface.style.opacity = '0';
            portrait.setPlaying(false);
        };
        // The photo owns hover/press motion. Sample its rendered crop and scale
        // so a clip arriving halfway through a hover joins that exact frame,
        // then follows pointer movement and the return to rest without lag.
        const syncOverlay = (now = performance.now()) => {
            portrait.sync();
            if (!finishing && video.readyState >= 2 && video.videoWidth && video.classList.contains('is-playing')) {
                if (surface.width !== video.videoWidth || surface.height !== video.videoHeight) {
                    surface.width = video.videoWidth;
                    surface.height = video.videoHeight;
                }
                context.drawImage(video, 0, 0, surface.width, surface.height);
                // Blend while the clip is still moving. Its first/last frames
                // return to the photo's pose; ended only clears an invisible
                // surface, rather than starting a frozen-frame dissolve.
                const remaining = Number.isFinite(video.duration) ? (video.duration - video.currentTime) * 1000 : Infinity;
                const blend = Math.max(0, Math.min(1, (now - visibleSince) / 180, remaining / 280));
                surface.style.opacity = `${blend * blend * (3 - 2 * blend)}`;
            }
            frame = requestAnimationFrame(syncOverlay);
        };
        const finish = () => {
            if (finishing || active.get(img)?.stop !== stop) return;
            finishing = true;
            surface.style.opacity = '0';
            video.classList.remove('is-playing');
            const complete = () => {
                if (active.get(img)?.stop !== stop) return;
                stop();
                if (replayRequested) play(img);
            };
            finishFrame = requestAnimationFrame(complete);
            fadeTimer = window.setTimeout(complete, 80);
        };
        active.set(img, { motion, stop, replay: () => { if (finishing) replayRequested = true; } });
        video.addEventListener('playing', () => {
            if (active.get(img)?.stop !== stop) return;
            visibleSince = performance.now() - Math.min(180, video.currentTime * 1000);
            video.classList.add('is-playing');
            portrait.setPlaying(true);
            syncOverlay();
        }, { once: true });
        video.addEventListener('ended', finish, { once: true });
        video.addEventListener('error', stop, { once: true });
        for (const [extension, type] of [['webm', 'video/webm'], ['mp4', 'video/mp4']]) {
            const source = document.createElement('source');
            source.src = `${motion.clip}.${extension}`;
            source.type = type;
            // Source failures do not bubble to the video element. The final
            // fallback failing must also remove the overlay.
            source.addEventListener('error', () => {
                if (source === video.lastElementChild) stop();
            }, { once: true });
            video.appendChild(source);
        }
        img.after(video);
        video.play().catch(stop);
        return true;
    }

    function wire(img, motion) {
        const previous = bindings.get(img);
        if (!motion && !previous) return;
        const link = img.closest('a');
        if (previous && previous.motion === motion && previous.link === link) return;
        previous?.controller.abort();
        bindings.delete(img);
        if (!motion) return;
        const controller = new AbortController();
        const options = { passive: true, signal: controller.signal };
        bindings.set(img, { link, motion, controller });
        let pointerInside = false;
        const follow = () => surfaces.get(img)?.follow();
        const followEvents = ['pointerdown', 'pointerup', 'pointercancel', 'focus', 'blur'];
        if (!img.classList.contains('podium-portrait')) followEvents.push('pointermove', 'pointerenter', 'pointerleave');
        for (const event of followEvents) img.addEventListener(event, follow, options);
        img.addEventListener('pointerenter', event => {
            pointerInside = event.pointerType !== 'touch';
            if (pointerInside) play(img);
        }, options);
        img.addEventListener('pointerleave', () => { pointerInside = false; }, options);
        img.addEventListener('lwc:portrait-preview', () => {
            if (!pointerInside && !active.has(img)) play(img);
        }, options);
        img.addEventListener('focus', () => play(img), options);
        link?.addEventListener('focus', () => play(img), options);
        // Lazy table photos may finish loading after the first pointer entry.
        // Replay then only if that interaction is still active.
        img.addEventListener('load', () => {
            if (hasPortraitIntent(img, pointerInside)) play(img);
        }, options);
    }

    const visiblePortraits = window.IntersectionObserver && new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting || entry.intersectionRatio < .5) continue;
            visiblePortraits.unobserve(entry.target);
            const img = entry.target;
            const start = () => {
                const motion = motionFor(img);
                if (img === profile) {
                    if (!profileReady(motion) || profilePlayed === motion) return;
                } else if (!athleteResultsReady || !podium?.contains(img) || podiumPlayed.has(motion)) return;
                play(img);
            };
            if (img.complete) start();
            else img.addEventListener('load', start, { once: true });
        }
    }, { threshold: .5 });

    function profileReady(motion) {
        return profileModal.style.display === 'block'
            && !profileModal.classList.contains('fade-out')
            && !profileContent.inert
            && !profileContent.classList.contains('is-loading')
            && motion;
    }

    function updateBinding(img, motion) {
        const surface = surfaces.get(img);
        if (surface && (surface.motion !== motion || surface.wrapper !== img.parentElement)) surface.dispose();
        wire(img, motion);
    }

    const boardPortrait = 'img.portrait, img.podium-portrait';
    function updateBoardImage(img) {
        const onPodium = podium?.contains(img);
        const motion = onPodium || leaderboard?.contains(img) ? motionFor(img) : null;
        updateBinding(img, motion);
        // Direct interaction works on the first rendered photo. Only automatic
        // playback waits for the rankings to confirm which winners are visible.
        if (onPodium && athleteResultsReady && motion && !podiumPlayed.has(motion) && !reducedMotion.matches) {
            visiblePortraits?.observe(img);
        } else {
            visiblePortraits?.unobserve(img);
        }
    }

    function updatePodium() {
        podium?.querySelectorAll('img.podium-portrait').forEach(updateBoardImage);
    }

    const updates = new MutationObserver(records => {
        const changed = new Set();
        const collect = node => {
            if (!(node instanceof Element)) return;
            if (node.matches(boardPortrait)) changed.add(node);
            else if (node.childElementCount) node.querySelectorAll(boardPortrait).forEach(img => changed.add(img));
        };
        for (const record of records) {
            if (record.type === 'attributes') {
                if (record.target.matches(boardPortrait)) changed.add(record.target);
            } else {
                record.removedNodes.forEach(collect);
                record.addedNodes.forEach(collect);
            }
        }
        changed.forEach(updateBoardImage);
    });
    for (const root of [podium, leaderboard]) {
        if (!root) continue;
        root.querySelectorAll(boardPortrait).forEach(updateBoardImage);
        updates.observe(root, { childList: true, subtree: true, attributes: true, attributeFilter: ['src'] });
    }
    document.addEventListener('lwc:standings-ready', updatePodium);

    function updateProfile() {
        if (!profile) return;
        const motion = motionFor(profile);
        updateBinding(profile, motion);
        if (!profileReady(motion)) {
            visiblePortraits?.unobserve(profile);
            profilePlayed = null;
            active.get(profile)?.stop();
        } else if (profilePlayed !== motion && !reducedMotion.matches) {
            visiblePortraits?.observe(profile);
        }
    }
    if (profile) {
        const profileUpdates = new MutationObserver(updateProfile);
        profileUpdates.observe(profile, { attributes: true, attributeFilter: ['src'] });
        profileUpdates.observe(profileModal, { attributes: true, attributeFilter: ['class', 'style'] });
        profileUpdates.observe(profileContent, { attributes: true, attributeFilter: ['class', 'inert'] });
        profile.addEventListener('load', updateProfile);
        updateProfile();
    }
    window.matchMedia(reducedMotion.media).addEventListener('change', event => {
        if (event.matches) for (const playback of active.values()) playback.stop();
        for (const portrait of surfaces.values()) portrait.follow();
        updatePodium();
        updateProfile();
    });
}

function markAthleteSkippedForGuessMyAge(athlete) {
    if (!athlete) {
        return;
    }

    window.LwcGuessState?.ensureSkipped(athlete);
}

function markAthletesSkippedForGuessMyAgeIfUnset(athletes) {
    if (!Array.isArray(athletes) || athletes.length === 0) {
        return;
    }

    window.LwcGuessState?.ensureSkippedMany(athletes);
}

function getAthleteSlugToSkipFromURL() {
    const params = new URLSearchParams(window.location.search);
    let athleteSlug = null;

    if (params.has('athlete')) {
        athleteSlug = params.get('athlete');
    } else if (/^\/athlete\//.test(window.location.pathname)) {
        athleteSlug = window.location.pathname.split('/athlete/')[1].split('/')[0];
    }

    return athleteSlug !== null && params.get('guessmyage') != '1'
        ? normalizeAthleteSlugForLookup(athleteSlug)
        : '';
}

const leagueFilterRoutes = Object.freeze({
    amateur: { label: 'Amateur', canonical: true },
    professional: { label: 'Professional', canonical: false },
    womens: { label: "Women's", canonical: true },
    mens: { label: "Men's", canonical: true },
    open: { label: 'Open', canonical: true },
    '16th-century': { label: '16th Century', canonical: true },
    'silent-generation': { label: 'Silent Generation', canonical: true },
    'baby-boomers': { label: 'Baby Boomers', canonical: true },
    'gen-x': { label: 'Gen X', canonical: true },
    millennials: { label: 'Millennials', canonical: true },
    'gen-z': { label: 'Gen Z', canonical: true },
    'gen-alpha': { label: 'Gen Alpha', canonical: true },
    prosperan: { label: 'Prosperan', canonical: true }
});

function getCanonicalLeagueSlugForFilter(filterLabel) {
    const normalizedLabel = String(filterLabel || '').trim().toLowerCase();
    const match = Object.entries(leagueFilterRoutes).find(([, route]) =>
        route.canonical && route.label.toLowerCase() === normalizedLabel);
    return match ? match[0] : null;
}

function getLeagueRouteState(pathname) {
    let normalizedPath = (pathname || '').trim().toLowerCase();
    while (normalizedPath.length > 1 && normalizedPath.endsWith('/')) {
        normalizedPath = normalizedPath.slice(0, -1);
    }

    const leaguePrefix = '/league/';
    if (!normalizedPath.startsWith(leaguePrefix) || normalizedPath.length <= leaguePrefix.length) {
        return { slug: null, filterLabel: null, view: null };
    }

    const slug = normalizedPath.slice(leaguePrefix.length);
    if (slug === 'pheno-improvement') {
        return { slug, filterLabel: null, view: 'improvement' };
    }

    if (slug === 'bortz' || slug === 'pheno' || slug === 'improvement' || slug === 'bortz-improvement' || slug === 'crowd') {
        return { slug, filterLabel: null, view: slug };
    }

    return {
        slug,
        filterLabel: leagueFilterRoutes[slug]?.label || null,
        view: slug === 'ultimate' ? 'ultimate' : null
    };
}

function getFlagRouteState(pathname) {
    let normalizedPath = (pathname || '').trim().toLowerCase();
    while (normalizedPath.length > 1 && normalizedPath.endsWith('/')) {
        normalizedPath = normalizedPath.slice(0, -1);
    }

    const flagPrefix = '/flag/';
    if (!normalizedPath.startsWith(flagPrefix) || normalizedPath.length <= flagPrefix.length) {
        return { slug: null, flagKey: null };
    }

    const slug = decodeFilterUrlToken(normalizedPath.slice(flagPrefix.length));
    return {
        slug,
        flagKey: getFlagFilterKey(slug)
    };
}

function applyLeaderboardUrlControls(url) {
    const { pathname, searchParams } = url;
    const league = getLeagueRouteState(pathname);
    const flag = getFlagRouteState(pathname);
    const searchParam = searchParams.get('search') || '';
    let search = searchParam;
    try {
        // Shared links carry an extra encoding layer. Keep literal or malformed percent text intact.
        search = decodeURIComponent(searchParam);
    } catch (_) {
    }
    // The URL trims spaces. Keep a separator and the caret while someone is typing.
    if (!pendingLeaderboardEdits || searchInput.value.trim() !== search) searchInput.value = search;
    toggleClearIcon();

    const filtersParam = searchParams.get('filters');
    const filterValues = filtersParam ? parseFiltersParam(filtersParam) : [league.filterLabel].filter(Boolean);
    const namedFilters = new Set(filterValues.map(value => value.toLowerCase()));
    const flagFilters = new Set(filtersParam ? filterValues.map(getFlagFilterKey) : [flag.flagKey].filter(Boolean));
    for (const input of runtimeRoot.querySelectorAll('input[name="division"], input[name="generation"], input[name="exclusiveLeague"], input[name="leagueTrack"], input[name="flag"]')) {
        if (input.name === 'flag') {
            input.checked = flagFilters.has(getFlagFilterKey(input.value));
        } else {
            input.checked = namedFilters.has(input.value.toLowerCase());
        }
    }

    const byFlag = searchParams.get('group')?.toLowerCase() === 'flags';
    getRuntimeElementById('group-flags').checked = byFlag;
    syncFlagFilters(byFlag);

    const view = (searchParams.get('view') || league.view || 'ultimate').toLowerCase();
    const viewId = view === 'pheno-improvement' ? 'improvement' : view;
    const viewRadio = runtimeRoot.querySelector(`input[name="leaderboardView"][id="view-${CSS.escape(viewId)}"]`) || getRuntimeElementById('view-ultimate');
    viewRadio.checked = true;
}

function getLeaderboardFilterUrlKey(url) {
    if (url.searchParams.get('athlete') || /^\/athlete\//i.test(url.pathname)) return null;
    return JSON.stringify([url.pathname, ...['search', 'filters', 'view', 'group'].map(key => url.searchParams.get(key))]);
}

function removeDefaultLeaderboardParameters(url) {
    const route = getLeagueRouteState(url.pathname);
    const view = url.searchParams.get('view');
    if (view === '' || view?.toLowerCase() === (route.view || 'ultimate')) {
        url.searchParams.delete('view');
    }
    const search = url.searchParams.get('search');
    if (search !== null && search.trim() === '') url.searchParams.delete('search');
    const group = url.searchParams.get('group');
    if (group !== null && group.toLowerCase() !== 'flags') url.searchParams.delete('group');

    const filtersParam = url.searchParams.get('filters');
    if (filtersParam === null) return;
    const filters = parseFiltersParam(filtersParam);
    if (filters.length === 0) {
        url.searchParams.delete('filters');
    } else if (!route.filterLabel && !getFlagRouteState(url.pathname).flagKey) {
        // Selecting both tracks means all athletes. Keep any other selected filters.
        const tracks = new Set(filters.map(filter => filter.toLowerCase()));
        if (tracks.has('amateur') && tracks.has('professional')) {
            const selectedFilters = filters.filter(filter => !['amateur', 'professional'].includes(filter.toLowerCase()));
            if (selectedFilters.length === 0) url.searchParams.delete('filters');
            else url.searchParams.set('filters', serializeFiltersParam(selectedFilters));
        }
    }
}

function normalizeLeaderboardUrl() {
    const url = new URL(window.location.href);
    const route = getLeagueRouteState(url.pathname);
    if (route.slug === 'pheno-improvement') {
        url.pathname = '/league/improvement';
    } else if (route.slug === 'ultimate') {
        url.pathname = originalLeaguelessURL.pathname;
    } else if (route.filterLabel && !leagueFilterRoutes[route.slug]?.canonical) {
        url.pathname = originalLeaguelessURL.pathname;
        if (!url.searchParams.has('filters')) {
            url.searchParams.set('filters', serializeFiltersParam([route.filterLabel.toLowerCase()]));
        }
    }
    removeDefaultLeaderboardParameters(url);
    if (url.href !== window.location.href) history.replaceState(history.state, '', url.href);
}


function landOnSharedRank() {
    const signal = window.lwcInitialJump;
    syncLeaderboardRankTarget({ scroll: !signal?.aborted });
    if (!signal || !currentRankRow) return;
    // A rotation can rewrap hundreds of names. Follow this rank as the
    // dock and rows settle until the reader scrolls or navigates.
    window.addEventListener('resize', () => {
        document.addEventListener('lwc:standings-layout', () => {
            syncLeaderboardRankTarget({ scroll: true, refit: true });
        }, { signal });
    }, { once: true, signal });
}

let currentRankRow = null;
function syncLeaderboardRankTarget({ scroll = false, refit = false } = {}) {
    const hash = window.location.hash;
    const fragment = /^#rank-[1-9]\d*$/.test(hash);
    // A late pageshow can reconcile the controls just after a quick close.
    // Keep the shared landing until a real selection replaces it.
    const row = fragment ? (searchBoard?.results ?? runtimeRoot).querySelector(hash + ':not([aria-hidden="true"])')
        : boardArrival?.landed ?? null;
    // Native :target can stay on the old element when hydration or filtering
    // assigns its rank to a different athlete without navigating.
    if (row !== currentRankRow) {
        currentRankRow?.removeAttribute('aria-current');
        row?.setAttribute('aria-current', 'location');
        currentRankRow = row;
    }
    if (!scroll || !fragment || !row?.getClientRects().length) return;

    // The fragment identifies the athlete. Leave the preceding visible athlete
    // in view too, including any intervening track separator or wrapped names.
    let previous = row.previousElementSibling;
    while (previous && !previous.matches('tr[id^="rank-"]:not([aria-hidden="true"])')) previous = previous.previousElementSibling;
    const head = row.closest('main[data-leaderboard-page="full"]') && row.closest('table').tHead;
    const headHeight = head ? head.getBoundingClientRect().height : 0;
    // The document's scroll-padding already accounts for the sticky site header.
    const sitePadding = parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0;
    const deckHeight = head ? parseFloat(getComputedStyle(head).getPropertyValue('--lb-deck-height')) || 0 : 0;
    const toolsHeight = (parseFloat(getComputedStyle(row).getPropertyValue('--lb-result-clearance')) || 0) + deckHeight;
    const box = row.getBoundingClientRect();
    // The preceding athlete may itself be the held row. Reserve its space once.
    const slot = window.LwcOwnRow?.slot(row);
    const held = window.LwcOwnRow?.clearance(row) ?? 0;
    const roomAbove = Math.max(0, document.documentElement.clientHeight - sitePadding - toolsHeight - headHeight - box.height - held);
    const contextHeight = previous && !(held && previous.classList.contains('lb-own'))
        ? Math.min((slot ?? box.top) - previous.getBoundingClientRect().top, roomAbove) : 0;
    const margin = toolsHeight + headHeight + contextHeight + held;
    const behavior = refit || window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth';
    if (slot != null) {
        window.scrollTo({ top: window.scrollY + slot - sitePadding - margin, behavior });
        return;
    }
    row.style.scrollMarginTop = `${margin}px`;
    row.scrollIntoView({ block: 'start', behavior });
}

let includePodiumGlobal = true
let maxAthletesGlobal = Infinity;
// Only a direct, ranked profile has no calling page to return to. Keep the
// homepage leaders and at most three neighbours either side of that athlete.
let boardArrival = null;
let boardFoldRow = null;

function getBoardPreview(entries) {
    const top = maxAthletesGlobal;
    const index = boardArrival ? boardArrival.athlete.rank - 1 : -1;
    if (index < top) return { entries: entries.slice(0, top), folded: 0 };
    const from = index - 3;
    const end = index + 4;
    // A short gap stays open: its mark would hide little more than it covers.
    if (boardArrival.expanded || from - top < 5) return { entries: entries.slice(0, end), folded: 0 };
    return { entries: entries.slice(0, top).concat(entries.slice(from, end)), folded: from - top };
}

function getBoardFoldRow(folded) {
    if (!folded) {
        if (boardFoldRow) boardFoldRow.hidden = true;
        return null;
    }
    if (!boardFoldRow) {
        boardFoldRow = document.createElement('tr');
        boardFoldRow.className = 'leaderboard-fold';
        boardFoldRow.innerHTML = '<td class="rank-td"><button type="button" class="leaderboard-fold-button"><span class="leaderboard-fold-count" aria-hidden="true"></span></button></td><td colspan="4"></td>';
        boardFoldRow.addEventListener('click', openBoardFold);
    }
    boardFoldRow.hidden = false;
    boardFoldRow.querySelector('.leaderboard-fold-count').textContent = `+${folded}`;
    boardFoldRow.querySelector('button').setAttribute('aria-label', `${folded} more athletes`);
    return boardFoldRow;
}

// A step beyond the visible group changes only the preview. Do this with
// the profile update so closing never has to filter or lay out a new board.
function followSharedProfile(athlete) {
    const board = boardArrival?.board;
    if (!boardArrival?.pending || !board || board.matchingEntries[athlete.rank - 1]?.athlete !== athlete) return;
    const row = board.rowsByName.get(athlete.name);
    if (athlete.rank <= maxAthletesGlobal || (row && row.style.display !== 'none')) return;
    boardArrival.athlete = athlete;
    renderLeaderboardRows(board, getBoardPreview(board.matchingEntries));
}

function openBoardFold(event) {
    const board = boardArrival?.board;
    if (!board || boardArrival.expanded) return;
    boardArrival.expanded = true;
    renderLeaderboardRows(board, getBoardPreview(board.matchingEntries));
    const first = board.matchingEntries[maxAthletesGlobal].athlete;
    board.rowsByName.get(first.name).querySelector('a.athlete-name').focus({ preventScroll: true, focusVisible: event.detail === 0 });
}

let athleteDialogBoardSequence = [];
let flagDialogMembers = null;
let flagFinderField = null;
const CROWD_AGE_LEADERBOARD_MINIMUM_GUESS_COUNT = 100;

// Higher albumin and lymphocytes lower Pheno Age. The other seven
// measurements contribute in the opposite direction.
const higherPhenoMarkers = ['AlbGL', 'LymPc'];
const lowerPhenoMarkers = ['CreatUmolL', 'GluMmolL', 'CrpMgL', 'Wbc1000cellsuL', 'McvFL', 'RdwPc', 'AlpUL'];
const phenoMarkers = [...higherPhenoMarkers, ...lowerPhenoMarkers];
const extraBortzMarkers = [
    'UreaMmolL', 'CholesterolMmolL', 'CystatinCMgL', 'Hba1cMmolMol',
    'GgtUL', 'Rbc10e12L', 'MonocytePc', 'NeutrophilPc', 'AltUL',
    'ShbgNmolL', 'VitaminDNmolL', 'MchPg', 'ApoA1GL'
];

// Keep partial draws in the history. A clock needs all its inputs from
// the same report, and only finite results can supply an age or a rank.
function scoreBloodDraws(athlete, dob) {
    const draws = [];
    for (const entry of Array.isArray(athlete.Biomarkers) ? athlete.Biomarkers : []) {
        const day = window.biomarkerTestDay(entry?.Date);
        if (!day) continue;
        // calculateAgeAtDate reads local calendar fields for both inputs.
        const date = new Date(day + 'T00:00:00');
        if (date < dob) continue;
        const chrono = window.calculateAgeAtDate(dob, date);
        const complete = entry.CrpMgL > 0 && phenoMarkers.every(key => Number.isFinite(entry[key]));
        const draw = { entry, day, chrono, complete, pheno: null, bortz: null };
        draws.push(draw);
        if (!complete) continue;

        const values = prepareBiomarkerValues(entry, chrono);
        const bio = window.PhenoAge.calculatePhenoAge(values);
        if (Number.isFinite(bio)) draw.pheno = { date: day, bio, chrono, values };

        if (typeof window.BortzAge?.calculateBortzAge === 'function' &&
            extraBortzMarkers.every(key => Number.isFinite(entry[key]))) {
            const bortzValues = prepareBortzValues(entry, chrono);
            const bortzAge = window.BortzAge.calculateBortzAge(chrono, bortzValues);
            if (Number.isFinite(bortzAge)) draw.bortz = { date: day, bio: bortzAge, chrono, values: bortzValues };
        }
    }
    return draws;
}

// The comparison chart combines the most favourable readings from different
// tests. This composite never contributes a competition score.
function bestPhenoMarkers(draws, age) {
    let best = null;
    for (const { entry, pheno } of draws) {
        if (!pheno) continue;
        if (!best) {
            best = { ...entry };
            continue;
        }
        for (const key of higherPhenoMarkers) best[key] = Math.max(best[key], entry[key]);
        for (const key of lowerPhenoMarkers) best[key] = Math.min(best[key], entry[key]);
    }
    return best && prepareBiomarkerValues(best, age);
}

// An athlete's lowest biological age and greatest reduction can come from
// different draws. As in PhenoStatsCalculator, the earlier draw wins a tie.
function summarizeClock(draws, clock) {
    let lowest = null;
    let ranked = null;
    let reduction = null;
    for (const draw of draws) {
        const result = draw[clock];
        if (!result) continue;
        if (!lowest || result.bio < lowest.bio) lowest = result;
        if (clock === 'bortz' && !window.isBortzSeasonDay(result.date)) continue;
        const delta = result.bio - result.chrono;
        if (!ranked || delta < reduction || (delta === reduction && result.chrono < ranked.chrono)) {
            ranked = { date: result.date, bio: result.bio, chrono: result.chrono };
            reduction = delta;
        }
    }
    const percent = ranked?.chrono > 0 ? -100 * reduction / ranked.chrono : null;
    return { lowest, ranked, reduction, percent };
}

function ensureRankChangeWrapper(imgEl) {
    let wrapper = imgEl.closest('.rank-change');
    if (!wrapper) {
        wrapper = document.createElement('span');
        wrapper.className = 'rank-change';
        imgEl.replaceWith(wrapper);
        wrapper.appendChild(imgEl);
    }
    return wrapper;
}

function applyRankUpUI(imgEl, placesUp) {
    const wrapper = ensureRankChangeWrapper(imgEl);

    // If "new" is active, never show the green arrow
    if (imgEl.classList.contains('is-new')) {
        wrapper.classList.remove('rank-up');
        const existing = wrapper.querySelector('.rank-arrow');
        if (existing) existing.remove();
        return;
    }

    // normalize placesUp → at least 1
    const places = Math.max(1, Number(placesUp || 1));
    const msg = places === 1
        ? 'Ranked up 1 place since last month'
        : `Ranked up ${places} places since last month`;

    wrapper.classList.add('rank-up');

    let arrow = wrapper.querySelector('.rank-arrow');
    if (!arrow) {
        arrow = document.createElement('span');
        arrow.className = 'rank-arrow';
        arrow.innerHTML = '<i class="fa fa-arrow-up" aria-hidden="true"></i>';
        wrapper.appendChild(arrow);
    }

    // Tooltip (on bubble *and* on the portrait for reliable hover)
    arrow.title = msg;
    arrow.setAttribute('aria-label', msg);
    imgEl.title = msg; // hovering the portrait shows the same tooltip

    rankMarkerObserver?.observe(arrow);
}

function applyNewUI(imgEl) {
    const msg = 'New athlete';
    imgEl.title = msg;
    const wrapper = ensureRankChangeWrapper(imgEl);

    let bubble = wrapper.querySelector('.new-bubble');
    if (!bubble) {
        bubble = document.createElement('span');
        bubble.className = 'new-bubble';
        bubble.innerHTML = '<i class="fa fa-arrow-right" aria-hidden="true"></i>';
        wrapper.appendChild(bubble);
    }
    bubble.title = msg;
    bubble.setAttribute('aria-label', msg);

    rankMarkerObserver?.observe(bubble);

    // Ensure any green bits are cleared
    wrapper.classList.remove('rank-up');
    const arrow = wrapper.querySelector('.rank-arrow');
    if (arrow) arrow.remove();
}

// Only the small movement marker should enter. Reading every pending row's
// bounds on every scroll also forced layout on long boards.
const rankMarkerObserver = window.IntersectionObserver && new IntersectionObserver(entries => {
    for (const { target, isIntersecting } of entries) {
        if (!isIntersecting) continue;
        rankMarkerObserver.unobserve(target);
        if (window.LwcMotion?.enabled()) target.classList.add('is-revealed');
    }
});

function createProfileResultMapper() {
    // calculateAgeAtDate reads calendar fields. Keep the whole field on one UTC day,
    // including when a new guess updates just one athlete in place.
    const now = new Date();
    const todayUtc = new Date(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate());
    return athlete => {
        // Calculate the chronological age from the athlete's DateOfBirth
        const dob = new Date(
            athlete.DateOfBirth.Year,
            athlete.DateOfBirth.Month - 1, // Months are zero-indexed in JavaScript Date
            athlete.DateOfBirth.Day
        );
        const asOf = window.biomarkerTestDay(athlete.Disqualification?.AsOf);
        const chronologicalAgeNow = window.calculateAgeAtDate(dob, asOf ? new Date(asOf + 'T00:00:00') : todayUtc);

        const crowdAge = athlete.CrowdAge;
        const crowdCount = athlete.CrowdCount;
        const crowdAgeReduction = Number.isFinite(crowdAge) ? crowdAge - chronologicalAgeNow : null;
        const draws = scoreBloodDraws(athlete, dob);
        const pheno = summarizeClock(draws, 'pheno');
        const bortz = summarizeClock(draws, 'bortz');
        const lowestPhenoAge = pheno.lowest?.bio ?? chronologicalAgeNow;
        const chronoAtLowestPhenoAge = pheno.lowest?.chrono ?? chronologicalAgeNow;

        // Get birth year and generation
        const birthYear = athlete.DateOfBirth.Year;
        const generation = window.getGeneration(birthYear);
        const displayName = (athlete.DisplayName && athlete.DisplayName.trim()) ? athlete.DisplayName.trim() : athlete.Name;

        // Placements: [yesterday, last week, last month, last year]
        // Store last month's rank (index 2). If missing or not a number, use null.
        const lastMonthRank =
            Array.isArray(athlete.Placements) && Number.isFinite(athlete.Placements[2])
                ? athlete.Placements[2]
                : null;

        const rawFlag = athlete.Flag || '';
        const canonicalFlag = getCanonicalFlagName(rawFlag);

        const result = {
            name: athlete.Name,
            playComparison: athlete.playComparison,
            displayName: displayName,
            athleteSlug: athlete.AthleteSlug,
            mediaContact: athlete.MediaContact,
            dateOfBirth: dob,
            chronologicalAge: chronologicalAgeNow,
            crowdAge: crowdAge,
            crowdCount: crowdCount,
            crowdAgeReduction: crowdAgeReduction,
            lowestBortzAge: bortz.lowest?.bio ?? null,
            chronoAtLowestBortzAge: bortz.lowest?.chrono ?? null,
            bortzAgeReduction: bortz.reduction,
            bortzAgeReductionPercent: bortz.percent,
            lowestPhenoAge,
            hasPhenoRankData: pheno.ranked !== null,
            chronoAtLowestPhenoAge,
            ageReduction: pheno.reduction ?? 0,
            ageReductionPercent: pheno.percent,
            phenoPaceOfAging: chronoAtLowestPhenoAge > 0 ? lowestPhenoAge / chronoAtLowestPhenoAge : null,
            bestBiomarkerValues: bestPhenoMarkers(draws, chronologicalAgeNow),
            bestBortzValues: bortz.lowest?.values ?? null,
            phenoRankResult: pheno.ranked,
            bortzRankResult: bortz.ranked,
            personalLink: athlete.PersonalLink,
            profilePic: athlete.ProfilePic,
            profilePicThumb: athlete.ProfilePicLeaderboardThumb || athlete.ProfilePicThumb || athlete.ProfilePic,
            profileImageId: athlete.ProfileImageId,
            flag: rawFlag,
            canonicalFlag: canonicalFlag,
            flagFilterKey: getFlagFilterKey(canonicalFlag),
            why: athlete.Why || '',
            division: athlete.Division,
            generation: generation,
            exclusiveLeague: athlete.ExclusiveLeague,
            submissionCount: draws.filter(draw => draw.complete).length,
            phenoAgeImprovement: Number.isFinite(athlete.PhenoAgeImprovementFromWorst)
                ? athlete.PhenoAgeImprovementFromWorst
                : null,
            bortzAgeImprovement: Number.isFinite(athlete.BortzAgeImprovementFromWorst)
                ? athlete.BortzAgeImprovementFromWorst
                : null,
            lastMonthRank: lastMonthRank,
            placements: athlete.Placements || [],
            isNew: !!athlete.IsNew,
            Badges: athlete.Badges || [],
        };
        result.orderValues = window.LwcLeaderboardOrder.values(athlete, result);
        return result;
    };
}

function rankProfiles(profiles) {
    profiles.sort(window.compareAthleteRank);
    profiles.forEach((athlete, index) => {
        athlete.rank = athlete.playComparison ? athlete.playComparison.ranks.ultimate : index + 1;
    });
    assignBestRankCandidates(profiles);
}

function LoadLeaderboard(includePodium = true, maxAthletes = Infinity, refresh = false, retry = null) {
    window.initializeSharedPageData();
    includePodiumGlobal = includePodium;
    maxAthletesGlobal = maxAthletes;
    athleteResultsReady = false;
    const recovery = runtimeRoot.querySelector('#athleteLeaderboard .leaderboard-recovery');
    if (!refresh) {
        setLeaderboardLoadingState(includePodium, maxAthletes, recovery);
        // Published web contacts already have a destination. Show their network
        // while the directory loads, keeping the original link and focus.
        for (const link of runtimeRoot.querySelectorAll('a[data-contact-glyph]:not(:active)')) {
            link.innerHTML = window.getIcon(link.href);
            link.firstElementChild?.setAttribute('aria-hidden', 'true');
        }
    }
    const fullBoard = document.querySelector('main[data-leaderboard-page="full"]');
    if (fullBoard && !fullBoard.hasAttribute('data-lwc-refresh-ready')) {
        fullBoard.setAttribute('data-lwc-refresh-ready', '');
        fullBoard.addEventListener('lwc:pull-refresh', event => {
            // Resolve fresh public data before touching the visible selection.
            event.detail.waitUntil(window.getSharedAthletes(true).then(() =>
                LoadLeaderboard(includePodiumGlobal, maxAthletesGlobal, true)).catch(() => {
                    setLeaderboardStatus('Leaderboard could not load.', true);
                }));
        });
        window.LwcTouch?.refresh();
    }

    // Only direct archive URLs need the full archive before the first click.
    const viewingArchive = getRuntimeElementById('athleteRuling')?.hidden === false;
    const archiveRequest = viewingArchive ? window.getSharedArchivedAthletes() : [];
    athleteResultsSource = window.getPlayProfile?.() ?? window.getSharedAthletes();
    const currentLoadPromise = Promise.all([athleteResultsSource, archiveRequest])
        .then(async ([athletes, archive]) => {
            // A prefetched response can resolve inside DOMContentLoaded. Give the
            // already-visible links an input turn before enhancing the board.
            if (hasServerRenderedLeaderboardRows(runtimeRoot.querySelector('.leaderboard table tbody'))) {
                if (window.scheduler?.yield) await window.scheduler.yield();
                else await new Promise(resolve => setTimeout(resolve, 0));
            }
            await window.LwcTouch?.waitForPress?.();
            // A pull refresh can finish before the initial request. Only the
            // latest load owns the visible board, including failure handling.
            if (athleteResultsLoadPromise !== currentLoadPromise) return;
            window.LwcResultWait?.reconcile(athletes);
            if (!includePodiumGlobal) window.LwcApplicationWait?.reconcile(athletes);
            const refreshingRenderedBoard = refresh && Boolean(renderedLeaderboardSelection);
            const selectedFilters = refreshingRenderedBoard ? new Set(Array.from(runtimeRoot.querySelectorAll('.sidebar input:checked'))
                .map(input => `${input.name}\n${input.value}`)) : null;
            const refreshFocus = refresh ? document.activeElement : null;
            const refreshScroll = refresh ? window.scrollY : null;
            const profileResult = createProfileResultMapper();
            athleteResults = athletes.map(profileResult);
            window.LwcOwnRow?.setAthletes(athletes);
            athletesByName = new Map(athleteResults.map(athlete => [athlete.name, athlete]));
            toArchivedProfile = profile => ({ ...profileResult(profile), archivedProfile: profile });
            archivedProfiles = archive.map(toArchivedProfile);
            indexAthleteSlugs();

            if (!isAthleteDialogOnlyRuntime) {
                archiveEntries = archiveRows.map(row => {
                    const { generation, flag, division, exclusiveLeague, track, aliases } = row.dataset;
                    const canonicalFlag = getCanonicalFlagName(flag);
                    const name = row.querySelector('.archive-name').textContent;
                    const athlete = { name, generation, canonicalFlag, flagFilterKey: getFlagFilterKey(flag), division, exclusiveLeague, track };
                    const text = normalizeSearchText([name,
                        row.querySelector('small').textContent, canonicalFlag, aliases, 'Disqualified'].join(' '));
                    return { row, athlete, text };
                });
                const profiles = athleteResults.concat(archiveEntries.map(entry => entry.athlete));
                generateDivisionFilters(athleteResults);
                generateFlagFilters(profiles);
                generateGenerationFilters(profiles);
                generateExclusiveFilters(athleteResults);
                generateLeagueTrackFilters(athleteResults);
                if (selectedFilters) {
                    runtimeRoot.querySelectorAll('.sidebar-filter-list input').forEach(input => {
                        input.checked = selectedFilters.has(`${input.name}\n${input.value}`);
                    });
                }
            }

            rankProfiles(athleteResults);
            athleteResultsReady = true;

            // Standalone pages reuse the leaderboard's exact dialog and rank
            // derivation, but do not own a leaderboard DOM to render into.
            if (isAthleteDialogOnlyRuntime) {
                return;
            }

            if (includePodium) {
                // Winners are available now; prize services must not delay their cards.
                const topThree = athleteResults.slice(0, 3);
                // Fourth place can require a second decimal on the bronze card.
                const values = athleteResults.slice(0, 4).map(getDisplayAgeReductionValue);
                const rounded = values.map(roundedMetric);

                // Reconcile each placing independently, including on a pull refresh.
                const podium = runtimeRoot.querySelector('.podium');
                const previousCards = [...podium.children];
                previousCards.slice(topThree.length).forEach(card => card.remove());
                podium.removeAttribute('data-server-rendered');
                podium.setAttribute('aria-busy', 'false');

                topThree.forEach((athlete, index) => {
                    const rankClass = ['first', 'second', 'third'][athlete.rank - 1];
                    const previous = previousCards[athlete.rank - 1];
                    const profileHref = getAthleteProfileHref(athlete);
                    const podiumPortraitUrl = getAthletePortraitUrl(athlete);
                    const decimals = tiedMetric(rounded, index) ? 2 : 1;
                    const reduction = Math.abs(values[index]).toFixed(decimals);
                    const score = reduction + ' years';
                    const keepPortrait = previous?.dataset.athleteName === athlete.name
                        && previous.querySelector('.athlete-profile-link')?.getAttribute('href') === profileHref
                        && previous.querySelector('.podium-portrait')?.getAttribute('src') === podiumPortraitUrl;
                    const podiumItem = keepPortrait ? previous : document.createElement('div');
                    if (keepPortrait) {
                        const name = podiumItem.querySelector('.athlete-name');
                        if (name.textContent !== athlete.displayName) {
                            name.textContent = athlete.displayName;
                            name.title = `View stats of ${athlete.displayName}`;
                            podiumItem.querySelector('.athlete-profile-link').setAttribute('aria-label', name.title);
                            podiumItem.querySelector('.podium-portrait').alt = `${athlete.displayName} portrait`;
                        }
                        const metric = podiumItem.querySelector('.age-reduction');
                        if (metric.textContent !== score) metric.textContent = score;
                    } else {
                        podiumItem.classList.add('podium-item', rankClass);
                        const place = ['1st Place', '2nd Place', '3rd Place'][athlete.rank - 1];

                        podiumItem.innerHTML = `
                            <div class="podium-rank" role="img" aria-label="${place}" title="${place}">${athlete.rank === 1 ? '' : athlete.rank}</div>
                            <a class="athlete-profile-link" href="${escapeHtml(profileHref)}" aria-label="View stats of ${escapeHtml(athlete.displayName)}"><img src="${podiumPortraitUrl}" alt="${escapeHtml(athlete.displayName)} portrait" class="podium-portrait" loading="eager" decoding="async"${athlete.rank === 1 ? ' fetchpriority="high"' : ''}></a>
                            <div class="name-row">
                                <a class="athlete-name" href="${escapeHtml(profileHref)}" title="View stats of ${escapeHtml(athlete.displayName)}">${escapeHtml(athlete.displayName)}</a>
                            </div>
                            <div class="podium-score"><span class="age-reduction">${score}</span> reduced</div>
                            <div class="podium-link-row"></div>
                            <a class="podium-item-lower" href="#contribute" aria-label="Donate to the prize pool" aria-busy="true">
                                <div class="btc-amount">&nbsp;</div>
                                <div class="prize-money">&mdash;</div>
                            </a>
                        `;

                        if (previous) previous.replaceWith(podiumItem);
                        else podium.appendChild(podiumItem);
                    }
                    // The ranked draw can differ from the one with the lowest biological age.
                    const result = athlete.bortzRankResult ?? athlete.phenoRankResult;
                    explainPodiumScore(podiumItem, result && {
                        clock: athlete.bortzRankResult ? 'bortz' : 'pheno',
                        age: result.chrono.toFixed(decimals), estimate: result.bio.toFixed(decimals),
                        reduction, precision: decimals, tested: result.date
                    });
                    updatePodiumLinks(podiumItem.querySelector('.podium-link-row'), athlete);
                    wirePortraitFallback(podiumItem.querySelector('img.podium-portrait'), athlete);

                    if (!keepPortrait) podiumItem.dataset.athleteName = athlete.name;
                    const caption = podiumItem.querySelector('.athlete-name');
                    if (caption.getAttribute('aria-label') !== caption.title) caption.setAttribute('aria-label', caption.title);
                });

                podium.addEventListener('click', activateAthleteContainer);
                updatePodiumPrizes(podium, { refresh });
            } else {
                // Hide the podium container if not included
                const podium = runtimeRoot.querySelector('.podium');
                if (podium) {
                    podium.style.display = 'none';
                    podium.innerHTML = '';
                    podium.setAttribute('aria-busy', 'false');
                }
            }

            window.computeBadges(athleteResults);

            restoreRankedRows();
            restoreBroadSearch();
            nearbyObserver?.disconnect();
            nearbyRows.clear();
            const tableBody = runtimeRoot.querySelector('.leaderboard table tbody');
            tableBody.classList.remove('loading-skeleton');
            tableBody.setAttribute('aria-busy', 'false');
            const fromServer = hasServerRenderedLeaderboardRows(tableBody);
            const focusResult = recovery?.contains(document.activeElement) && window.LwcPointer?.modality() === 'keyboard';
            if (recovery) (recovery.closest('.leaderboard-load-error-row') ?? recovery).remove();
            tableBody.removeAttribute('data-server-rendered');
            tableBody.removeAttribute('data-hydrating');
            // The ranked and search result groups move cells between them.
            // Activate their links together once the athlete index is ready.
            tableBody.parentElement.addEventListener('click', activateAthleteContainer);
            rankMarkerObserver?.disconnect();
            // Hydrate the rows painted for this URL. performFilter fills the selected board below.
            const initialRows = [];
            for (const row of [...tableBody.children]) {
                const athlete = athletesByName.get(row.dataset.athleteName);
                if (!fromServer || !athlete) {
                    // Keep the visible empty result. Its reset link may already have focus.
                    if (fromServer && row.classList.contains('no-results') && !tableBody.closest('.leaderboard--flags')) continue;
                    row.remove();
                    continue;
                }
                initialRows.push({ athlete, row });
            }
            prepareLeaderboardRows(initialRows);
            scheduleLeaderboardTableHeightSync();

            // Prepare the empty group during hydration. Adding it during the
            // first search would invalidate the entire table on first clear.
            if (!includePodiumGlobal && canSuspendRows && phoneRows.matches) {
                const table = tableBody.parentElement;
                if (!table.tBodies[1]) table.createTBody().className = 'leaderboard-search-results';
                const guesses = window.LwcGuessState?.getMany(athleteResults);
                athleteResults.forEach((athlete, index) => leaderboardSearchEntry(athlete, guesses?.[index]));
            }

            const athleteParam = getInitialAthleteSlug();
            if (refreshingRenderedBoard) {
                // Current inputs remain authoritative during a refresh.
            } else if (athleteParam) {
                // A profile selected while the index was loading takes priority
                // over the containing page's initial URL (including close/back).
                const normalizedAthlete = normalizeAthleteSlugForLookup(athleteParam);
                const athleteData = findAthleteDataBySlug(normalizedAthlete);
                if (includePodiumGlobal && Number.isFinite(maxAthletesGlobal) && !reloadedProfileReturn
                    && !athleteDialogReturnFocus && !new URLSearchParams(location.search).has('guessmyage')
                    && athleteData?.rank > 0 && athleteResults[athleteData.rank - 1] === athleteData) {
                    boardArrival = { athlete: athleteData, pending: true };
                }
                if (currentAthleteModalRequestId === 0) {
                    if (athleteData) {
                        fetchFullAthleteData(athleteData, { historyMode: 'replace' });
                    } else {
                        // Redirect to the .NET 404 endpoint
                        window.location.href = '/error/404';
                    }
                }
            } else {
                applyLeaderboardUrlControls(new URL(window.location.href));
                const selectedViewRadio = runtimeRoot.querySelector('input[name="leaderboardView"]:checked');
                updateRankingExplanation(selectedViewRadio ? selectedViewRadio.value : 'ultimate');
                updateLeaderboardTitles(getSelectedLeaderboardState());
            }

            if (!isAthleteDialogOnlyRuntime) {
                // Apply the complete incoming selection before locating its athlete.
                // Hydration must not remove the rank fragment or rewrite the shared URL.
                performFilter({ updateUrl: pendingLeaderboardEdits && !athleteParam });
                pendingLeaderboardEdits = false;
                if (!refresh && returningFromReloadedProfile) {
                    restorePageAfterProfileReload();
                } else if (!refresh) {
                    const traversal = performance.getEntriesByType('navigation')[0]?.type === 'back_forward';
                    if (traversal && history.state?.flagReturn?.url === location.href) restoreFlagLink();
                    else if (!window.lwcInitialJump?.aborted) revealFlagTeam();
                    if (!traversal) landOnSharedRank();
                }
            }
            setLeaderboardStatus('Leaderboard loaded.');
            if (focusResult) requestAnimationFrame(() => {
                // Let the empty-state artwork settle before focusing its action.
                if (document.activeElement !== document.body) return;
                window.LwcPointer.focusFirstResult?.(searchInput);
                if (document.activeElement === document.body) {
                    const board = getRuntimeElementById('athleteLeaderboard');
                    (board.querySelector('.show-all-athletes-btn') ?? getRuntimeElementById('group-flags'))?.focus();
                }
            });
            if (refreshFocus && !refreshFocus.isConnected) {
                const replacement = Array.from(runtimeRoot.querySelectorAll('.sidebar input, .leaderboard a')).find(element =>
                    refreshFocus instanceof HTMLInputElement
                        ? element.name === refreshFocus.name && element.value === refreshFocus.value
                        : refreshFocus instanceof HTMLAnchorElement && element.getAttribute('href') === refreshFocus.getAttribute('href'));
                replacement?.focus({ preventScroll: true });
            }
            if (refreshScroll !== null) window.scrollTo({ top: refreshScroll, behavior: 'instant' });
        })
        .catch(async error => {
            await window.LwcTouch?.waitForPress?.();
            if (athleteResultsLoadPromise !== currentLoadPromise) return;
            athleteResultsReady = false;
            athleteResultsLoadPromise = null;
            const tableBody = runtimeRoot.querySelector('.leaderboard table tbody');
            if (tableBody) {
                tableBody.classList.remove('loading-skeleton');
                tableBody.setAttribute('aria-busy', 'false');
                tableBody.removeAttribute('data-hydrating');
            }
            const errorRow = recovery?.isConnected ? recovery : tableBody && renderLeaderboardLoadError(tableBody, retry);
            setLeaderboardStatus('Leaderboard could not load.', true, errorRow);
            updateLeaderboardStructuredData(null);
            const podium = runtimeRoot.querySelector('.podium');
            if (podium && podium.dataset.serverRendered !== 'true') {
                podium.innerHTML = '';
                podium.setAttribute('aria-busy', 'false');
            }
            const serverDialog = getServerRenderedAthleteDialog();
            if (serverDialog && modal.style.display === 'block') {
                handleAthleteModalLoadFailure(serverDialog, serverDialog.dataset.athleteSlug, { historyMode: 'replace' }, error);
            }
            console.error('Error fetching athletes:', error);
        });
    athleteResultsLoadPromise = currentLoadPromise;
    return currentLoadPromise;
};

// Each badge can depend on this portrait's saved guess. Read the history
// once per batch, including rows added by a new ranking or a wider search.
function prepareLeaderboardRows(entries, onCreate) {
    if (!entries.length) return;
    const guesses = window.LwcGuessState?.getMany(entries.map(entry => entry.athlete));
    entries.forEach(({ athlete, row }, index) => {
        const ready = createLeaderboardRow(athlete, row, guesses?.[index]);
        onCreate?.(athlete, ready);
    });
}

// Only client-created rows and missing portraits need this pattern.
let leaderboardRowPrototype;
function getLeaderboardRowTemplate() {
    if (leaderboardRowPrototype) return leaderboardRowPrototype;
    const row = document.createElement('tr');
    row.innerHTML = `
        <td class="rank-td">
            <span class="rank"></span>
        </td>
        <td class="athlete-td">
            <a class="portrait-wrapper athlete-profile-link" aria-label="View athlete profile" tabindex="-1">
                <img alt="" class="portrait" loading="lazy">
            </a>
            <div class="athlete-identity">
                <a class="athlete-name" title="View stats"><span class="athlete-name-content"></span></a>
                <span class="athlete-name-links"></span>
            </div>
            <div class="badge-section"></div>
        </td>
        <td class="sponsor-td"></td>
        <td data-label="Age reduction" class="age-reduction-td">
            <span class="age-reduction"></span>
        </td>
        <td class="media-contact-td"></td>
    `;
    leaderboardRowPrototype = row;
    return row;
}

function createLeaderboardRow(athlete, serverRow, guess) {
    const isPro = Number.isFinite(athlete.bortzAgeReduction);
    const row = serverRow || getLeaderboardRowTemplate().cloneNode(true);
    if (serverRow && !row.querySelector('.portrait-wrapper')) {
        row.querySelector('.athlete-td').prepend(getLeaderboardRowTemplate().querySelector('.portrait-wrapper').cloneNode(true));
    }

    const athleteCell = row.querySelector('.athlete-td');
    const portraitImg = athleteCell.querySelector('img.portrait');
    const portraitUrl = getAthletePortraitUrl(athlete);
    if (portraitImg.getAttribute('src') !== portraitUrl) portraitImg.src = portraitUrl;
    const portraitAlt = `${athlete.displayName} portrait`;
    if (portraitImg.alt !== portraitAlt) portraitImg.alt = portraitAlt;
    wirePortraitFallback(portraitImg, athlete);
    if (athlete.isNew) {
        portraitImg.classList.add('is-new');
        applyNewUI(portraitImg);
    }
    if (Number.isFinite(athlete.lastMonthRank) && athlete.rank < athlete.lastMonthRank) {
        const placesUp = athlete.lastMonthRank - athlete.rank; // e.g. 12 → 7  => 5 places up
        applyRankUpUI(portraitImg, placesUp);
    }

    const athleteNameSpan = athleteCell.querySelector('.athlete-name');
    const href = getAthleteProfileHref(athlete);
    if (athleteNameSpan.getAttribute('href') !== href) athleteNameSpan.href = href;
    const portraitLink = athleteCell.querySelector('.athlete-profile-link');
    if (portraitLink.getAttribute('href') !== href) portraitLink.href = href;
    const title = `View stats of ${athlete.displayName}`;
    if (portraitLink.getAttribute('aria-label') !== title) portraitLink.setAttribute('aria-label', title);
    // Keep the name's flex item and its text node through loading and search.
    updateLeaderboardText(athleteNameSpan.firstElementChild ?? athleteNameSpan, athlete.displayName);
    athleteNameSpan.title = title;
    athleteNameSpan.setAttribute('aria-label', title);

    window.setBadges(athlete, athleteCell, guess);

    // performFilter fills the selected metric. Leave the published score
    // intact until then, including when this is a different clock.
    const mediaContactCell = row.querySelector('.media-contact-td');
    updateAthleteLinks(mediaContactCell, renderMediaContact(athlete.mediaContact, false, athlete.displayName));

    if (!serverRow) row.setAttribute('data-athlete-name', athlete.name);
    row.classList.toggle('tier-pro', isPro);
    row.classList.toggle('tier-amateur', !isPro);
    if (includePodiumGlobal && athlete.rank <= 3) {
        row.style.display = 'none';
        row.classList.add('podium-athlete');
    }
    if (!athlete.archivedProfile) window.LwcResultWait?.row(row);
    return row;
}

function createTierSeparator() {
    const sep = document.createElement('tr');
    sep.className = 'tier-separator';
    sep.setAttribute('aria-label', 'Start of Amateur track (Pheno Age) section');
    sep.innerHTML = '<td colspan="5" class="tier-separator-cell"><span class="tier-separator-label">Amateur track |<a href="https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/pheno-age.pdf" target="_blank" rel="noopener" class="tier-separator-link">Pheno Age</a></span></td>';
    return sep;
}

function buildPodiumSkeletonHtml() {
    return ['second', 'first', 'third'].map(rank => `
        <div class="podium-item podium-skeleton-item ${rank}" aria-hidden="true">
            <div class="podium-skeleton-portrait skeleton-shimmer"></div>
            <div class="name-row">
                <span class="athlete-name skeleton-shimmer">&nbsp;</span>
            </div>
            <div class="podium-score">
                <span class="age-reduction skeleton-shimmer">&nbsp;</span>
                <span class="podium-skeleton-caption skeleton-shimmer">&nbsp;</span>
            </div>
            <div class="podium-link-row">
                <span class="podium-skeleton-link skeleton-shimmer"></span>
                <span class="podium-skeleton-link skeleton-shimmer"></span>
                <span class="podium-skeleton-link skeleton-shimmer"></span>
            </div>
            <div class="podium-item-lower podium-skeleton-prize">
                <div class="btc-amount">&nbsp;</div>
                <div class="prize-money">&nbsp;</div>
            </div>
        </div>
    `).join('');
}

function buildLeaderboardSkeletonRows(count) {
    return Array.from({ length: count }, () => `
        <tr class="leaderboard-skeleton-row" aria-hidden="true">
            <td class="rank-td"><span class="rank skeleton-shimmer"></span></td>
            <td class="athlete-td">
                <span class="portrait-wrapper"><span class="leaderboard-portrait-skeleton skeleton-shimmer"></span></span>
                <span class="leaderboard-name-skeleton skeleton-shimmer"></span>
            </td>
            <td class="sponsor-td"><span class="leaderboard-skeleton-block skeleton-shimmer"></span></td>
            <td data-label="Age reduction" class="age-reduction-td"><span class="age-reduction leaderboard-skeleton-block skeleton-shimmer"></span></td>
            <td class="media-contact-td"><span class="leaderboard-skeleton-block skeleton-shimmer"></span></td>
        </tr>
    `).join('');
}

function hasServerRenderedLeaderboardRows(tableBody) {
    return !!tableBody &&
        tableBody.getAttribute('data-server-rendered') === 'true';
}

function showPendingLeaderboardCount() {
    const count = getRuntimeElementById('leaderboardResultCount');
    if (!count) return;
    const failed = getRuntimeElementById('leaderboardStatus')?.getAttribute('role') === 'alert';
    updateLeaderboardText(count, failed ? 'Update failed' : 'Updating…');
}

function setLeaderboardStatus(message, isError = false, recovery = null) {
    const role = isError ? 'alert' : 'status';
    if (recovery) {
        recovery.setAttribute('role', role);
        recovery.querySelector('p').textContent = message;
        recovery.querySelector('button').setAttribute('aria-disabled', String(!isError));
    }
    const status = getRuntimeElementById('leaderboardStatus');
    if (!status) return;
    status.setAttribute('role', role);
    status.textContent = message;
    if (pendingLeaderboardEdits && !athleteResultsReady) showPendingLeaderboardCount();
    if (!athleteResultsReady && filterSearch?.value) filterSidebarChoices();
}

function renderLeaderboardLoadError(tableBody, retry) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    const recovery = document.createElement('div');
    const message = document.createElement('p');
    const retryButton = document.createElement('button');

    row.className = 'no-results leaderboard-load-error-row';
    cell.colSpan = tableBody.parentElement.tHead.rows[0].cells.length;
    recovery.className = 'leaderboard-recovery';
    retryButton.type = 'button';
    retryButton.className = 'leaderboard-retry-button';
    retryButton.textContent = 'Retry';
    retryButton.addEventListener('click', event => {
        if (retryButton.getAttribute('aria-disabled') === 'true') return;
        if (retry) retry(event);
        else LoadLeaderboard(includePodiumGlobal, maxAthletesGlobal);
    });

    recovery.append(message, retryButton);
    const flags = getRuntimeElementById('flagLeaderboard');
    // A change to By Flag while loading is pending until the directory arrives.
    // Keep Retry with the standings that are still visible.
    if (flags && tableBody.closest('.leaderboard--flags')) {
        flags.querySelector('.flag-empty')?.remove();
        flags.prepend(recovery);
        return recovery;
    }
    cell.appendChild(recovery);
    row.appendChild(cell);
    if (hasServerRenderedLeaderboardRows(tableBody)) {
        tableBody.prepend(row);
    } else {
        tableBody.replaceChildren(row);
    }
    return recovery;
}

function setLeaderboardLoadingState(includePodium, maxAthletes, recovery) {
    setLeaderboardStatus('Loading leaderboard.', false, recovery);
    const podium = runtimeRoot.querySelector('.podium');
    if (podium) {
        if (includePodium) {
            if (podium.dataset.serverRendered === 'true') {
                // The three places are already published. Their prizes can
                // arrive before the rest of the directory, even on Retry.
                for (const score of podium.querySelectorAll('.podium-score[data-clock]')) {
                    explainPodiumScore(score.closest('.podium-item'), score.dataset);
                }
                updatePodiumPrizes(podium, { retry: true });
            } else {
                const params = new URLSearchParams(window.location.search);
                const hasIncomingSelection = !!(params.get('search')?.trim() || params.get('filters')?.trim() || params.get('sort')?.trim())
                    || params.get('group')?.toLowerCase() === 'flags'
                    || ['bortz', 'pheno', 'improvement', 'pheno-improvement', 'bortz-improvement', 'crowd'].includes(params.get('view')?.toLowerCase());
                podium.style.display = hasIncomingSelection ? 'none' : 'flex';
                podium.innerHTML = buildPodiumSkeletonHtml();
                podium.setAttribute('aria-busy', 'true');
            }
        } else {
            podium.style.display = 'none';
            podium.innerHTML = '';
            podium.setAttribute('aria-busy', 'false');
        }
    }

    const tableBody = runtimeRoot.querySelector('.leaderboard table tbody');
    if (!tableBody) return;
    // Keep both the published standings and the focused Retry control in place.
    const published = hasServerRenderedLeaderboardRows(tableBody);
    if (published || recovery) {
        tableBody.classList.remove('loading-skeleton');
        tableBody.setAttribute('aria-busy', 'true');
        if (published) tableBody.setAttribute('data-hydrating', 'true');
        return;
    }

    // Search pages already include the loading rows. Replacing them
    // restarts the animation and moves the content below the table.
    if (tableBody.querySelector('.leaderboard-skeleton-row')) return;
    const skeletonCount = Number.isFinite(maxAthletes)
        ? Math.min(Math.max(maxAthletes, 4), 10)
        : 10;

    tableBody.classList.add('loading-skeleton');
    tableBody.setAttribute('aria-busy', 'true');
    tableBody.innerHTML = buildLeaderboardSkeletonRows(skeletonCount);
}

function explainPodiumScore(card, result) {
    // The homepage can paint the scores before their non-blocking styles arrive.
    if (!window.LwcPointer) return;
    const pending = document.querySelector(
        'link[rel="stylesheet"][media^="not all"]:is([href^="/css/pointer.css?"], [href^="/css/leaderboard-podium.css?"])');
    if (pending) {
        if (document.readyState === 'complete') return;
        pending.addEventListener('load', () => {
            if (card.isConnected) explainPodiumScore(card, result);
        }, { once: true });
        return;
    }

    let score = card.querySelector('.podium-score');
    const tag = result ? 'button' : 'div';
    if (score.localName !== tag) {
        const next = document.createElement(tag);
        if (result) next.type = 'button';
        next.className = 'podium-score';
        next.append(...score.childNodes);
        score.replaceWith(next);
        score = next;
    }
    if (!result) return;

    const { clock, age, estimate, reduction, precision, tested } = result;
    const displayedDifference = Math.abs(Number(age) - Number(estimate)).toFixed(precision);
    const note = displayedDifference === reduction ? '' : '\nThe score uses unrounded ages.';
    const description = `Tested\u00a0${tested}\nAge at blood test\u00a0${age}\nEstimated biological age\u00a0${estimate}\u00a0(${clock})${note}`;
    if (score.dataset.lwcTip === description) return;
    if (score.matches('[aria-describedby~="lwc-tip"]')) window.LwcPointer.hideTip();
    score.dataset.lwcTip = description;
    score.setAttribute('aria-description', description);
}

function getDisplayAgeReductionValue(athlete) {
    return Number.isFinite(athlete.bortzAgeReduction) ? athlete.bortzAgeReduction : athlete.ageReduction;
}

function roundedMetric(value) {
    return Number.isFinite(value) ? value.toFixed(1) : null;
}

function tiedMetric(rounded, index) {
    const score = rounded[index];
    return score != null && (score === rounded[index - 1] || score === rounded[index + 1]);
}

// All three prizes belong to their places. Winners can change between
// the published page and the live standings while a price is in flight.
let podiumPrizes;
function fetchPodiumRate() {
    return window.fetchPublicJson('/api/bitcoin/btcusd')
        .then(data => {
            const rate = data?.btcToUsdRate;
            if (!Number.isFinite(rate) || rate <= 0) throw new Error('BTC to USD rate is unavailable');
            return rate;
        })
        .catch(error => {
            console.error('Error fetching podium exchange rate:', error);
            return null;
        });
}

function updatePodiumPrizes(podium, { refresh = false, retry = false } = {}) {
    const panels = [1, 2, 3].map(rank => ({
        rank,
        panel: podium.querySelector(`.podium-item.${['', 'first', 'second', 'third'][rank]} .podium-item-lower`),
        share: [0, 0.6, 0.25, 0.15][rank]
    }));
    if (!panels.some(({ panel }) => panel)) return;

    // Share both reads through hydration. A deliberate retry may need a
    // failed amount again. Keep a good quote if only the fund was missing.
    if (refresh || !podiumPrizes || (retry && (podiumPrizes.fundFailed || podiumPrizes.rateFailed))) {
        const previous = refresh ? null : podiumPrizes;
        const next = {
            fund: window.getSharedPrizeFund(),
            rate: previous && !previous.rateFailed ? previous.rate : fetchPodiumRate(),
            panels: new WeakSet()
        };
        next.rate.then(rate => { next.rateFailed = rate === null; });
        podiumPrizes = next;
    }
    const request = podiumPrizes;
    const missing = panels.filter(({ panel }) => panel && !request.panels.has(panel));
    if (!missing.length) return;
    missing.forEach(({ panel }) => request.panels.add(panel));
    const current = panel => panel.isConnected && request === podiumPrizes;
    request.fund
        .then(async data => {
            const satoshis = data?.totalReceivedSatoshis;
            if (!Number.isFinite(satoshis) || satoshis < 0) throw new Error('Prize fund is unavailable');
            const prizeFundBTC = satoshis / 1e8 * 0.9;
            missing.forEach(({ panel, rank, share }) => {
                if (!current(panel)) return;
                const bitcoin = panel.querySelector('.btc-amount');
                bitcoin.textContent = `(${(prizeFundBTC * share).toFixed(8)} BTC)`;
                bitcoin.id = `podium-btc-${rank}`;
                panel.dataset.lwcTip = `${Math.round(share * 100)}% of the prize pool · Contribute`;
                panel.setAttribute('aria-describedby', bitcoin.id);
            });
            const rate = await request.rate;
            const usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
            missing.forEach(({ panel, rank, share }) => {
                if (!current(panel)) return;
                const dollars = panel.querySelector('.prize-money');
                dollars.textContent = rate === null ? '—' : usd.format((prizeFundBTC * share * rate).toFixed(2));
                dollars.id = `podium-usd-${rank}`;
                if (rate !== null) panel.setAttribute('aria-describedby', `${dollars.id} podium-btc-${rank}`);
            });
        })
        .catch(error => {
            request.fundFailed = true;
            console.error('Error fetching podium prize amounts:', error);
        })
        .finally(() => missing.forEach(({ panel }) => {
            if (current(panel)) panel.setAttribute('aria-busy', 'false');
        }));
}

// Usage
addClickListenerToImages('#modalProfilePic', function () {
    openEnlargedView(this);
}, img => `Enlarge ${img.alt || 'athlete profile picture'}`);
addClickListenerToImages('.portrait, .podium-portrait', handleAthleteNameClick);

initializeAthletePortraitMotion();

function isPlainLinkActivation(event) {
    return !event.defaultPrevented && event.button === 0 &&
        !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey;
}

function getAthleteProfileHref(athlete) {
    return `/athlete/${encodeURIComponent(normalizeAthleteSlugForLookup(athlete.athleteSlug || athlete.name))}`;
}

function activateAthleteContainer(event) {
    if (!isPlainLinkActivation(event)) return;
    const target = event.target;
    if (!(target instanceof Element) || target.closest('.media-contact-handle')) return;
    const container = target.closest('tr[data-athlete-name], .podium-item[data-athlete-name]');
    if (!container) return;
    // Releasing a text selection can send a click to the common ancestor
    // of the drag endpoints, even when the press began on a contact handle.
    const selection = window.getSelection();
    if (event.detail && selection && !selection.isCollapsed && container.contains(selection.anchorNode)) {
        event.preventDefault();
        return;
    }

    // Enhance profile links, leaving the rest of the row's controls native.
    // An empty part of the athlete row or podium card also opens the profile.
    const control = target.closest('a, button, input, select, textarea, [role="button"]');
    if (control) {
        if (!control.matches('a.athlete-name, a.athlete-profile-link')) return;
        event.preventDefault();
        event.stopPropagation();
    } else if (target.closest('.badge-class, .portrait, .podium-portrait')) return;
    handleAthleteNameClick(event);
}

// The shared top-layer reader owns image gestures, loading and its history entry.
function getEnlargedImageHistoryState(imgElement, viewer) {
    const isProfileImage = imgElement.id === 'modalProfilePic';
    return {
        kind: isProfileImage ? 'profile' : 'proof',
        source: imgElement.dataset.fullSrc || imgElement.getAttribute('src') || '',
        index: Number.isInteger(viewer.currentImageIndex) ? viewer.currentImageIndex : 0
    };
}

function restoreEnlargedViewFromHistory(state) {
    const imageState = state?.enlargedImage;
    const modalContent = modal.querySelector('.modal-content');
    if (!imageState
        || modal.style.display !== 'block'
        || modalContent?.dataset.athleteSlug !== state.athlete
        || modalContent?.classList.contains('is-loading')
        || modalContent?.classList.contains('has-load-error')) {
        return false;
    }

    const candidates = imageState.kind === 'profile'
        ? [getRuntimeElementById('modalProfilePic')].filter(Boolean)
        : Array.from(runtimeRoot.querySelectorAll('#proofsGallery .proof-item img'));
    const image = candidates.find(candidate =>
        (candidate.dataset.fullSrc || candidate.getAttribute('src') || '') === imageState.source)
        || candidates[imageState.index]
        || null;
    if (!image) return false;

    openEnlargedView(image, { pushHistory: false });
    return true;
}

function openEnlargedView(imgElement, settings) {
    const owner = getRuntimeElementById('detailsModal');
    if (!owner || owner.style.display !== 'block') return;
    if (!window.LwcImageViewer && window.installPlayAssets) {
        if (imgElement.hasAttribute('aria-busy')) return;
        const request = currentAthleteModalRequestId;
        imgElement.setAttribute('aria-busy', 'true');
        void window.installPlayAssets('playViewer').then(() => {
            if (request === currentAthleteModalRequestId && imgElement.isConnected && window.LwcImageViewer) {
                openEnlargedView(imgElement, settings);
            }
        }).catch(() => {}).finally(() => imgElement.removeAttribute('aria-busy'));
        return;
    }
    const gallery = imgElement.closest('.proofs-gallery');
    void window.LwcImageViewer?.open(imgElement, {
        images: gallery ? Array.from(gallery.querySelectorAll('.proof-item img')) : [imgElement],
        kind: gallery ? 'proof' : 'image',
        pushHistory: settings?.pushHistory !== false,
        ownsHistory: state => state?.modal === 'enlarged',
        historyState: (image, index) => ({ modal: 'enlarged', enlargedImage: getEnlargedImageHistoryState(image, { currentImageIndex: index }) }),
        onLoad(image) {
            if (image.closest('.proof-preview-unavailable')) image.src = image.dataset.fullSrc || image.src;
        },
        beforeClose(image) {
            const item = image.closest('.proof-item');
            if (item?.hidden) gallery?._setExpanded?.(true);
            if (item) {
                const headerHeight = owner.querySelector('.modal-sticky-header')?.getBoundingClientRect().height || 0;
                item.style.scrollMarginTop = `${headerHeight}px`;
                item.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
            }
        }
    });
}

function requestCloseEnlargedView() {
    window.LwcImageViewer?.close();
}

function closeEnlargedView() {
    window.LwcImageViewer?.close(true);
}

function renderMediaContact(contact, isPodium, athleteName) {
    const parsed = window.parseMediaContact(contact);
    if (!parsed) return '';

    const tooltipText = `${parsed.isEmail ? 'Email' : 'Contact'} ${athleteName}`;
    if (!parsed.href) {
        return `<span class="media-contact-handle" title="${escapeHtml(tooltipText)}">${escapeHtml(contact)}</span>`;
    }
    const className = isPodium ? 'personal-link-icon podium-media-link' : 'media-contact';
    const targetAttributes = parsed.isEmail ? '' : ' target="_blank" rel="noopener"';
    return `<a href="${escapeHtml(parsed.href)}"${targetAttributes} class="${className}" aria-label="${escapeHtml(tooltipText)}" title="${escapeHtml(tooltipText)}">
        ${window.getIcon(contact)}
    </a>`;
}

function updatePodiumLinks(row, athlete) {
    updateAthleteLinks(row, renderPersonalLink(athlete.personalLink, athlete.displayName)
        + renderMediaContact(athlete.mediaContact, true, athlete.displayName));
}

function updateAthleteLinks(row, html) {
    if (!row.firstElementChild) {
        if (html) row.innerHTML = html;
        return;
    }
    const template = document.createElement('template');
    template.innerHTML = html;

    // Keep the original link (and keyboard focus) when the live destination agrees.
    // Only the contact glyph needs the browser's platform-specific icon.
    const desired = [...template.content.children];
    for (const current of [...row.children]) {
        // The shared tooltip temporarily takes ownership of the focused link's title.
        const title = current.getAttribute('title') ?? current.dataset.lwcTipTitle ?? '';
        const index = desired.findIndex(link =>
            link.className === current.className && link.href === current.href && link.title === title &&
            (link.tagName === 'A' || link.textContent === current.textContent));
        if (index < 0) {
            current.remove();
            continue;
        }
        if (current.hasAttribute('data-contact-glyph')) {
            if (current.firstElementChild?.className !== desired[index].firstElementChild?.className) {
                current.replaceChildren(...desired[index].childNodes);
            }
            current.removeAttribute('data-contact-glyph');
        }
        desired[index] = current;
    }
    desired.forEach((link, index) => {
        if (row.children[index] !== link) row.insertBefore(link, row.children[index] || null);
    });
}

function renderPersonalLink(link, athleteName) {
    const href = window.normalizeWebUrl(link);
    if (!href) return '';
    return `<a href="${escapeHtml(href)}" target="_blank" rel="noopener" class="personal-link-icon podium-personal-link" aria-label="Visit athlete's personal page" title="${escapeHtml(`Visit personal page of ${athleteName}`)}"></a>`;
}

const modal = getRuntimeElementById("detailsModal");
const closeBtn = getRuntimeElementById("closeAthleteDetailsModal");
let savedBodyScroll = 0;
let savedBodyScrollRestoration = null;
let savedBodyBackground = '';
let currentAthleteModalRequestId = 0;
let athleteDialogSnapshotRequest = null;
let athleteDialogSnapshot = null;
let athleteShareState = null;
let athleteShareLayoutCleanup = null;
const chartJsSrc = leaderboardPageAssets.chartLibrary;
const athleteModalIsolation = new Map();
const athleteModalFrames = new WeakSet();
const athleteModalIsolationObserver = new MutationObserver(isolateAthleteModalBackground);
let athleteModalFocusRevealFrame = 0;
let athleteModalEntryFocusFrame = 0;
const athleteModalFrameResizeObserver = typeof ResizeObserver === 'function' ? new ResizeObserver(entries => {
    entries.forEach(entry => revealAthleteModalFrameFocus(entry.target));
}) : null;

function revealAthleteModalFrameFocus(frame) {
    if (document.activeElement !== frame) return;
    cancelAnimationFrame(athleteModalFocusRevealFrame);
    athleteModalFocusRevealFrame = requestAnimationFrame(() => {
        athleteModalFocusRevealFrame = requestAnimationFrame(() => {
            athleteModalFocusRevealFrame = 0;
            if (!frame.isConnected || modal.style.display !== 'block' || document.activeElement !== frame) return;
            const focused = frame.contentDocument?.activeElement;
            if (!focused || focused === frame.contentDocument.body) return;
            // The badge sheet already sits at the visible profile's lower
            // edge. Its controls scroll inside the sheet, independently.
            if (focused.closest('.badge-tip[data-side="sheet"]')) return;
            focused.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
            const scroller = frame.closest('.modal-content');
            if (!scroller) return;
            const viewport = scroller.getBoundingClientRect();
            const frameRect = frame.getBoundingClientRect();
            const target = focused.getBoundingClientRect();
            const header = scroller.querySelector('.modal-sticky-header.visible');
            const top = Math.max(0, viewport.top) + (header ? header.getBoundingClientRect().height : 0) + 8;
            const bottom = Math.min(innerHeight, viewport.bottom) - 8;
            const delta = frameRect.top + target.bottom > bottom ? frameRect.top + target.bottom - bottom
                : frameRect.top + target.top < top ? frameRect.top + target.top - top : 0;
            if (delta) scroller.scrollTo({ top: scroller.scrollTop + delta, behavior: 'instant' });
        });
    });
}

function isolateAthleteModalBackground() {
    // The dialog is embedded in page content. Isolate sibling branches,
    // never an ancestor that would also disable the dialog.
    for (let branch = modal; branch?.parentElement; branch = branch.parentElement) {
        if (branch === document.body) break;
        for (const sibling of branch.parentElement.children) {
            if (sibling === branch || !(sibling instanceof HTMLElement)) continue;
            // The shared native reader opens above this profile in the top
            // layer and owns its own modal isolation.
            if (sibling.matches('dialog.lwc-viewer')) continue;
            if (!athleteModalIsolation.has(sibling)) athleteModalIsolation.set(sibling, sibling.inert);
            if (!sibling.inert) sibling.inert = true;
        }
    }
}

function activateAthleteModal() {
    modal.querySelectorAll('iframe').forEach(bindAthleteModalFrame);
    if (!modal.contains(document.activeElement)) {
        cancelAnimationFrame(athleteModalEntryFocusFrame);
        athleteModalEntryFocusFrame = requestAnimationFrame(() => {
            athleteModalEntryFocusFrame = 0;
            if (modal.style.display === 'block' && !modal.classList.contains('fade-out')
                && !modal.contains(document.activeElement)) closeBtn.focus({ preventScroll: true });
        });
    }
}

function rememberAthleteModalOpener(options) {
    const candidate = options?.returnFocusTo instanceof HTMLElement ? options.returnFocusTo : document.activeElement;
    if (candidate instanceof HTMLElement && candidate.isConnected && candidate !== document.body
        && !modal.contains(candidate) && !candidate.closest('[hidden], [inert]')) {
        athleteDialogReturnFocus = captureAthleteModalOpener(candidate);
    }
}

function captureAthleteModalOpener(element) {
    if (!(element instanceof HTMLElement)) return null;
    return {
        element,
        source: element.closest('.leaderboard, .flag-team, .podium') || element.parentElement,
        href: element instanceof HTMLAnchorElement ? element.href : null,
        selector: element.matches('a.athlete-name') ? 'a.athlete-name[href]'
            : element.matches('a.athlete-profile-link') ? 'a.athlete-profile-link[href]' : 'a[href]'
    };
}

function resolveAthleteModalOpener(opener) {
    if (opener?.element.isConnected) return opener.element;
    if (!opener?.href || !opener.source?.isConnected) return null;
    // Directory hydration replaces server-rendered links while their dialog
    // remains open. Resolve the same control in its original board/card.
    return Array.from(opener.source.querySelectorAll(opener.selector))
        .find(link => link.href === opener.href && !modal.contains(link) && link.getClientRects().length) || null;
}

function releaseAthleteModal() {
    cancelAnimationFrame(athleteModalEntryFocusFrame);
    athleteModalEntryFocusFrame = 0;
    athleteModalIsolationObserver.disconnect();
    athleteModalFrameResizeObserver?.disconnect();
    cancelAnimationFrame(athleteModalFocusRevealFrame);
    athleteModalFocusRevealFrame = 0;
    athleteModalIsolation.forEach((wasInert, element) => { element.inert = wasInert; });
    athleteModalIsolation.clear();
}

function getAthleteModalFocusables(root = modal) {
    // Focusing Close can scroll to the top before the next frame unpins
    // the header. Its duplicate buttons would lose focus as soon as it hides.
    const header = root === modal && root.querySelector('.modal-sticky-header');
    const skipHeader = header && (!header.classList.contains('visible') || header.closest('.modal-content')?.scrollTop <= 0);
    return Array.from(root.querySelectorAll('a[href], button, input, select, textarea, iframe, [tabindex]'))
        .filter(element => element.tabIndex >= 0 && !element.disabled && !(skipHeader && header.contains(element))
            && !element.closest('[inert], [hidden], [aria-hidden="true"]')
            && element.getClientRects().length && getComputedStyle(element).visibility === 'visible')
        .flatMap(element => {
            if (element.tagName !== 'IFRAME') return [element];
            try {
                // The frame can expose links while images and fonts still delay load.
                // Bind its current document before handing keyboard focus to it.
                bindAthleteModalFrame(element);
                const controls = element.contentDocument && getAthleteModalFocusables(element.contentDocument);
                // An empty same-origin frame has no keyboard destination.
                return controls ?? [element];
            } catch { return [element]; }
        });
}

function containAthleteModalFocus(event) {
    if (event.key !== 'Tab' || event.defaultPrevented || modal.style.display !== 'block') return;
    if (runtimeRoot.querySelector('.lwc-viewer[open]')) return;
    // The athlete share sheet lives inside this dialog, independently of the
    // site's shared sheet. Keep its keyboard loop above the profile controls.
    const focusRoot = isAthleteFinderOpen() ? athleteFinder.querySelector('.athlete-finder-field')
        : modal.querySelector('#athleteShareMenu:not([hidden])') || modal;
    const controls = getAthleteModalFocusables(focusRoot);
    const active = event.target.ownerDocument.activeElement;
    const first = controls[0];
    const last = controls[controls.length - 1];
    if (!first) {
        event.preventDefault();
        modal.focus({ preventScroll: true });
    } else if (!controls.includes(active) || (event.shiftKey ? active === first : active === last)) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
    }
}

function bindAthleteModalFrame(frame) {
    athleteModalFrameResizeObserver?.observe(frame);
    try {
        const frameDocument = frame.contentDocument;
        if (!frameDocument || athleteModalFrames.has(frameDocument)) return;
        athleteModalFrames.add(frameDocument);
        frameDocument.addEventListener('keydown', containAthleteModalFocus);
        frameDocument.addEventListener('focusin', () => revealAthleteModalFrameFocus(frame));
    } catch { /* External frames retain their native keyboard handling. */ }
}
modal.addEventListener('load', event => {
    if (!(event.target instanceof HTMLIFrameElement)) return;
    bindAthleteModalFrame(event.target);
    // A navigating frame can discard its focused document. Keep entry focus
    // inside the open profile rather than leaving it on the page body.
    if (modal.style.display === 'block' && !modal.classList.contains('fade-out')
        && document.activeElement === document.body) closeBtn.focus({ preventScroll: true });
}, true);
document.addEventListener('keydown', containAthleteModalFocus);

// Direct profile/game links arrive with the requested dialog already open.
// Make closing/back navigation available while the data request is pending.
function getServerRenderedAthleteDialog() {
    return modal.querySelector('[data-server-rendered-profile], [data-server-rendered-loading]');
}

function replaceAthleteDialogHistory(athleteSlug) {
    const state = history.state;
    // A reloaded proof or portrait still owns this athlete's history entry.
    if (state?.modal === 'enlarged' && state.athlete === athleteSlug && state.enlargedImage) return;
    history.replaceState({ ...state, modal: 'details', athlete: athleteSlug }, '');
}

const initialServerDialog = getServerRenderedAthleteDialog();
const reloadedProfileReturn = initialServerDialog && history.state?.athleteBoardOrigin;
const returningFromReloadedProfile = history.state?.restoreAthleteBoard;
if (isAthleteDialogOnlyRuntime && returningFromReloadedProfile) {
    // The calling page and its links don't depend on the athlete directory.
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', restorePageAfterProfileReload, { once: true });
    else restorePageAfterProfileReload();
}
if (initialServerDialog) {
    initialServerDialog.classList.add('is-loading');
    lockAthleteModalBackground();
    activateAthleteModal();
    if (initialServerDialog.hasAttribute('data-server-rendered-profile')) trackAthleteHeader(initialServerDialog);
    replaceAthleteDialogHistory(initialServerDialog.dataset.athleteSlug);
}

function adoptSharedCharts(loaded) {
    const ready = !window.LwcCharts && document.readyState === 'loading'
        ? new Promise(resolve => document.addEventListener('DOMContentLoaded', resolve, { once: true }))
        : Promise.resolve();
    return ready.then(() => {
        if (loaded) window.LwcCharts?.install(window.Chart);
        return loaded;
    });
}

window.ensureChartJs = window.ensureChartJs || function () {
    if (typeof window.Chart === 'function') {
        return adoptSharedCharts(true);
    }

    if (window.__chartJsPromise) {
        return window.__chartJsPromise;
    }

    // The result is readable before the canvas is requested. Load PLAY's
    // chart controls in parallel with Chart.js, after that first paint.
    const controls = window.installPlayAssets?.('playCharts').catch(() => {});
    window.__chartJsPromise = new Promise(resolve => {
        const script = document.createElement('script');
        script.src = chartJsSrc;
        script.async = true;
        script.crossOrigin = 'anonymous';
        script.onload = () => resolve(typeof window.Chart === 'function');
        script.onerror = () => {
            console.error('Failed to load Chart.js');
            resolve(false);
        };
        document.head.appendChild(script);
    }).then(loaded => {
        if (!loaded) {
            window.__chartJsPromise = null;
        }
        return controls ? controls.then(() => adoptSharedCharts(loaded)) : adoptSharedCharts(loaded);
    });

    return window.__chartJsPromise;
};

// An inactive state is not page text. Keep its original nodes in a template
// until needed, retaining IDs and controls for the existing dialog lifecycle.
function restoreInactiveProfileContent(root) {
    if (!root) return;
    let template;
    while ((template = root.querySelector('template[data-profile-inactive]'))) {
        template.replaceWith(template.content);
    }
}

function deferInactiveProfileContent(element) {
    if (!element || element.querySelector(':scope > template[data-profile-inactive]')) return;
    const template = document.createElement('template');
    template.setAttribute('data-profile-inactive', '');
    template.content.append(...element.childNodes);
    element.append(template);
}

function hideAthleteLoadError() {
    const error = getRuntimeElementById('athleteLoadError');
    if (!error) return;
    error.hidden = true;
    deferInactiveProfileContent(error);
}

function deferUnavailableProfileFacts() {
    runtimeRoot.querySelectorAll('.athlete-info-table tr[hidden]').forEach(deferInactiveProfileContent);
}

function setProfileProBadge(badge, isPro) {
    if (!badge) return;
    badge.textContent = isPro ? 'PRO' : '';
    badge.hidden = !isPro;
    if (isPro) {
        badge.setAttribute('aria-label', 'Pro track');
        badge.title = 'Professional longevity athlete';
    } else {
        badge.removeAttribute('aria-label');
        badge.removeAttribute('title');
    }
}

function ensureAthleteModalDeferredSections() {
    // The page supplies the archived identities. Move the host once, keeping
    // the empty results and proof controls out of the initial document.
    const template = getRuntimeElementById('athleteModalDeferredSectionsTemplate');
    const highlights = template?.content.getElementById('athleteHighlights');
    if (!highlights) return;
    runtimeRoot.querySelector('.modal-content').append(highlights);
    template.remove();
    highlights.insertAdjacentHTML('beforebegin', `
        <div class="biomarkers-section" id="athlete-biomarkers">
            <div class="biomarkers-heading">
                <h3>Results over time</h3>
                <p class="biomarker-overview-range"></p>
            </div>
            <div id="biomarkerResultList">
                <table class="biomarker-overview-table" role="table">
                    <caption></caption>
                    <thead>
                        <tr>
                            <th scope="col">Result</th>
                            <th scope="col" class="biomarker-overview-history">History</th>
                            <th scope="col">Latest</th>
                        </tr>
                    </thead>
                    <tbody></tbody>
                </table>
            </div>
        </div>
    `);
    highlights.insertAdjacentHTML('afterend', `
        <div class="proofs-section" id="athlete-proofs">
            <div class="proofs-heading">
                <h3>Proofs</h3>
                <button type="button" class="proofs-toggle" hidden aria-expanded="false" aria-controls="proofsGallery">Show all proofs</button>
            </div>
            <div class="proofs-gallery" id="proofsGallery"></div>
        </div>
    `);
}

// Only an open profile needs the catalog. Back or reload can already name
// the collection, so its assets can arrive alongside the athlete directory.
let restoringStories;
if (initialServerDialog?.hasAttribute('data-server-rendered-profile') &&
    normalizeAthleteSlugForLookup(history.state?.mediaView?.owner) === initialServerDialog.dataset.athleteSlug) {
    restoringStories = import(leaderboardPageAssets.media).then(async media => {
        // An older cached module can still load its catalog with the roster.
        await media.loadProfileCatalog?.(leaderboardPageAssets);
        return media;
    });
    restoringStories.catch(() => {}); // Report the error when the ring is requested.
}

let removeStoryRing;
async function attachStoryRing(athletes, slug, requestId) {
    const profile = athletes[0]?.playComparison;
    if (profile && !profile.media) return;
    try {
        const pending = restoringStories ?? import(leaderboardPageAssets.media);
        restoringStories = null;
        const media = await pending;
        const stories = await media.loadStories(leaderboardPageAssets, athletes, profile?.media);
        if (requestId !== currentAthleteModalRequestId) return;
        removeStoryRing = media.mountProfile(modal, stories, slug);
    } catch (error) {
        console.warn('Athlete media unavailable', error);
    }
}

function clearStoryRing() {
    removeStoryRing?.();
    removeStoryRing = null;
}
modal.addEventListener('athlete-dialog-closing', () => {
    restoringStories = null;
    clearStoryRing();
});

function resetModalForLoading(athleteSlug, allowPaging = false) {
    clearStoryRing();
    const modalContent = runtimeRoot.querySelector('.modal-content');
    if (!modalContent) return null;
    // A direct profile is already readable while its directory loads. Keep
    // the reader's place when enhancing it; start a different profile at the top.
    const hydratingVisibleProfile = modalContent.dataset.serverRenderedProfile === athleteSlug;
    if (!hydratingVisibleProfile && modalContent.scrollTop !== 0) {
        modalContent.scrollTo({ top: 0, behavior: 'instant' });
    }
    // Read the page's scrollbar/background before rebuilding the card. Doing
    // this after showing the loading state forced an intermediate full layout.
    lockAthleteModalBackground();
    modal.dispatchEvent(new CustomEvent('athlete-dialog-loading', { detail: { slug: athleteSlug } }));
    ensureAthleteModalDeferredSections();
    resetAthleteShareState();
    setProfileEditTarget(null);
    if (!allowPaging) modal.querySelectorAll('.athlete-step').forEach(button => { button.disabled = true; });
    const viewer = runtimeRoot.querySelector('.lwc-viewer[open]');
    if (viewer) closeEnlargedView(viewer);
    modal._historyClosePending = false;

    if (modal._closeTimer) {
        clearTimeout(modal._closeTimer);
        modal._closeTimer = 0;
    }
    modal.classList.remove('fade-out');

    modalContent.inert = false;

    if (hydratingVisibleProfile) {
        modalContent.classList.add('is-loading');
        modal.style.display = 'block';
        getRuntimeElementById('shareAthleteProfile').disabled = true;
        hideAthleteLoadError();
        activateAthleteModal();
        return modalContent;
    }
    stopTrackingAthleteHeader(modalContent);
    delete modalContent.dataset.serverRenderedProfile;

    modalContent.classList.remove('has-load-error', 'guess-mode', 'gma-fast', 'gma-result-ready');
    modalContent.classList.add('is-loading');
    modalContent.dataset.athleteSlug = athleteSlug;
    delete modalContent.dataset.profileImageId;

    hideAthleteLoadError();
    runtimeRoot.querySelectorAll('#detailsModal .pro-badge, #stickyProBadge').forEach(badge => setProfileProBadge(badge, false));

    setAthleteHeaderPinned(getRuntimeElementById('modalStickyHeader'), false);

    const profile = getRuntimeElementById('athlete-profile');
    if (profile) delete profile.dataset.athlete;
    window.LwcResultWait?.profile();
    const athleteNameElement = getRuntimeElementById('athleteName');
    if (athleteNameElement) athleteNameElement.textContent = 'Loading...';
    getRuntimeElementById('athleteRuling').hidden = true;
    const athleteRankings = getRuntimeElementById('athleteRankings');
    if (athleteRankings) {
        athleteRankings.replaceChildren();
        athleteRankings.hidden = true;
    }
    const stickyAthleteName = getRuntimeElementById('stickyAthleteName');
    if (stickyAthleteName) stickyAthleteName.textContent = 'Loading...';
    const stickyPortrait = getRuntimeElementById('stickyAthletePortrait');
    if (stickyPortrait) {
        stickyPortrait.removeAttribute('src');
        stickyPortrait.hidden = true;
    }
    renderPortraitFlagMark('');

    const profilePic = getRuntimeElementById('modalProfilePic');
    if (profilePic) {
        profilePic.removeAttribute('src');
        profilePic.removeAttribute('data-full-src');
        profilePic.alt = 'Loading athlete profile picture';
    }

    const modalBadgeStrip = getRuntimeElementById('modalBadgeStrip');
    if (modalBadgeStrip) {
        setModalBadgeExplainer(modalBadgeStrip, null);
        modalBadgeStrip.replaceChildren();
    }
    const athleteBio = getRuntimeElementById('athleteBio');
    if (athleteBio) {
        athleteBio.textContent = '';
        athleteBio.hidden = true;
        athleteBio.removeAttribute('data-leading-quote');
    }
    const personalLinkElement = getRuntimeElementById('personalLink');
    if (personalLinkElement) personalLinkElement.style.display = 'none';
    const mediaContactElement = getRuntimeElementById('mediaContact');
    if (mediaContactElement) mediaContactElement.style.display = 'none';
    const proofsGallery = getRuntimeElementById('proofsGallery');
    if (proofsGallery) proofsGallery.innerHTML = '';

    window.LwcAthleteHighlights?.reset();

    disposeBiomarkerHistory();
    const historySection = getRuntimeElementById('athlete-biomarkers');
    if (historySection) {
        historySection._biomarkerHistory = null;
        historySection.querySelector('.biomarker-overview-table tbody')?.replaceChildren();
        const range = historySection.querySelector('.biomarker-overview-range');
        if (range) range.textContent = '';
    }
    if (typeof window.destroyAgeRadarChart === 'function') {
        window.destroyAgeRadarChart();
    }

    if (modal.style.display !== "block") {
        modal.style.display = "block";
    }
    activateAthleteModal();
    if (allowPaging) updateAthleteDialogSteps();

    return modalContent;
}

// Improved body scroll lock for iOS
function getLockedBodyWidth(previousWidth) {
    // Compensate only for scrollbar space actually released by the lock.
    // Reserving a root gutter also shrinks fixed overlays and action docks.
    const releasedWidth = Math.max(0, window.innerWidth - previousWidth);
    return `calc(100% - ${releasedWidth}px)`;
}

function lockAthleteModalBackground() {
    for (let ancestor = modal.parentElement; ancestor; ancestor = ancestor.parentElement) {
        athleteModalIsolationObserver.observe(ancestor, { childList: true });
        if (ancestor === document.body) break;
    }
    if (document.body.classList.contains('no-scroll')) {
        isolateAthleteModalBackground();
        return;
    }

    const lockedWidth = getLockedBodyWidth(document.body.clientWidth);
    const bodyBackground = getComputedStyle(document.body).backgroundColor || getComputedStyle(document.documentElement).backgroundColor;
    savedBodyScroll = window.scrollY || window.pageYOffset || document.documentElement.scrollTop;
    if ('scrollRestoration' in history) {
        savedBodyScrollRestoration ??= history.scrollRestoration;
        history.scrollRestoration = 'manual';
    }
    // Keep the iOS lock, but scroll the locked viewport to the same point.
    // Shifting the entire body offscreen also takes sticky controls with it.
    document.body.classList.add('no-scroll', 'athlete-scroll-locked');
    document.body.style.position = 'fixed';
    document.body.style.setProperty('--locked-body-width', lockedWidth);
    savedBodyBackground = document.body.style.backgroundColor;
    document.body.style.backgroundColor = bodyBackground;
    // scrollTo forces layout. Make the background inert first so the full
    // standings need only one style pass for both changes.
    isolateAthleteModalBackground();
    document.body.scrollTo({ top: savedBodyScroll, behavior: 'instant' });
}

function restoreAthleteHistoryScroll() {
    if (savedBodyScrollRestoration === null) return;
    history.scrollRestoration = savedBodyScrollRestoration;
    savedBodyScrollRestoration = null;
}

function restoreBodyScroll() {
    if (!document.body.classList.contains('athlete-scroll-locked')) return;

    document.body.classList.remove('no-scroll', 'athlete-scroll-locked');
    document.body.style.position = '';
    document.body.style.removeProperty('--locked-body-width');
    document.body.style.backgroundColor = savedBodyBackground;

    window.scrollTo({ top: savedBodyScroll, behavior: 'instant' });
    savedBodyScroll = 0;
}

function stopTrackingAthleteHeader(content) {
    const listener = content._athleteHeaderListener;
    if (!listener) return;
    content.removeEventListener('scroll', listener);
    listener.dispose();
    content._athleteHeaderListener = null;
}

function setAthleteHeaderPinned(header, pinned) {
    if (!header || header.classList.contains('visible') === pinned) return false;
    // The fading header is still visible to the browser. Retire its Tab
    // stops immediately, before a reverse Tab can enter a disappearing button.
    const active = document.activeElement;
    header.classList.toggle('visible', pinned);
    header.inert = !pinned;

    // Keep one set of controls in the tab order and carry a focused action
    // across the threshold without scrolling back to the previous header.
    const steps = modal.querySelector('.modal-content > .athlete-steps');
    function pair(original, inHeader) {
        if (!original || !inHeader) return;
        if (pinned) original.tabIndex = -1;
        else original.removeAttribute('tabindex');
        if (active === (pinned ? original : inHeader) && modal.style.display === 'block') {
            (pinned ? inHeader : original).focus({ preventScroll: true });
        }
    }
    pair(closeBtn, header.querySelector('.sticky-close-btn'));
    pair(steps?.querySelector('.athlete-find'), header.querySelector('#stickyAthleteName[role="button"]'));
    pair(steps?.querySelector('.athlete-return'), header.querySelector('.athlete-return'));
    steps?.querySelectorAll('.athlete-step').forEach(button =>
        pair(button, header.querySelector(`.athlete-step[data-step="${button.dataset.step}"]`)));
    return true;
}

// Pin the name and actions when the original name clears the header.
function trackAthleteHeader(modalContent) {
    stopTrackingAthleteHeader(modalContent);
    const stickyHeader = getRuntimeElementById('modalStickyHeader');
    const name = getRuntimeElementById('athleteName');
    let frame = 0;
    const render = () => {
        frame = 0;
        // WebKit can clamp the scroller before the print media event.
        // Keep the last screen position and header clearance intact.
        if (paperMedia.matches) return;
        update.screenTop = modalContent.scrollTop;
        const header = stickyHeader?.getBoundingClientRect();
        const visible = update.screenTop > 0 && !!name && !!header && !modalContent.classList.contains('guess-mode')
            && name.getBoundingClientRect().bottom <= header.bottom;

        // Reserve focus clearance even before the pinned name appears.
        // Changing scroll-padding at the threshold can move WebKit's
        // scroll position by the full header height in either direction.
        const inset = header?.height && !modalContent.classList.contains('guess-mode')
            ? Math.ceil(header.height) + 8 + 'px' : '';
        if (modalContent.style.getPropertyValue('--athlete-header-clearance') !== inset) {
            modalContent.style.setProperty('--athlete-header-clearance', inset);
        }
        if (setAthleteHeaderPinned(stickyHeader, visible)) {
            window.dispatchEvent(new Event('lwc:sticky-header-change'));
        }
    };
    const update = () => {
        if (!frame) frame = requestAnimationFrame(render);
    };
    // Update the pinned header before the resized profile is painted.
    const resize = typeof ResizeObserver === 'function' ? new ResizeObserver(() => {
        if (frame) cancelAnimationFrame(frame);
        render();
    }) : null;
    resize?.observe(modalContent);
    if (stickyHeader) resize?.observe(stickyHeader);
    if (name) resize?.observe(name);
    update.dispose = () => {
        resize?.disconnect();
        cancelAnimationFrame(frame);
        modalContent.style.removeProperty('--athlete-header-clearance');
    };
    modalContent._athleteHeaderListener = update;
    modalContent.addEventListener('scroll', update, { passive: true });
    update();
}

// Keyboard navigation for modal
function setupModalKeyboardNavigation() {
    document.addEventListener('keydown', function(event) {
        if (modal.style.display !== "block") return;

        const modalContent = runtimeRoot.querySelector('.modal-content');
        if (!modalContent) return;
        if (event.defaultPrevented || (window.LwcImageViewer?.isOpen() || modal.querySelector('#athleteShareMenu:not([hidden])'))) return;
        if (event.target.closest('input, textarea, select, [contenteditable="true"], dialog[open]')) return;
        if (modalContent.classList.contains('guess-mode')) return;
        if (['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)
            && window.LwcPointer?.hasTextSelection(modalContent)) return;

        if ((event.key === 'Home' || event.key === 'End') && !event.metaKey && !event.altKey && !event.shiftKey
            && !event.isComposing && modalContent.contains(event.target)) {
            // Clock tabs leave modified navigation to the browser.
            if (event.ctrlKey && event.target.closest('[role="tablist"]')) return;
            const end = event.key === 'End';
            event.preventDefault();
            const prefersReducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
            modalContent.scrollTo({
                top: end ? modalContent.scrollHeight : 0,
                behavior: prefersReducedMotion || event.ctrlKey ? 'instant' : 'smooth'
            });
            if (end) window.LwcPointer?.followEnd(modalContent, modalContent.querySelector('#athleteHighlights'));
            return;
        }

        // Left and Right step to the neighbouring athlete, unless a control
        // inside the profile uses them itself.
        if ((event.key === 'ArrowLeft' || event.key === 'ArrowRight')
            && !event.altKey && !event.ctrlKey && !event.metaKey && !event.shiftKey
            && !event.target.closest('[role="tablist"], [role="radiogroup"], [role="slider"], [role="listbox"], [role="menu"], [role="grid"], .age-clock-switch, canvas')) {
            if (stepAthleteDialog(event.key === 'ArrowLeft' ? 'previous' : 'next')) event.preventDefault();
            return;
        }

        // Arrow keys for section navigation (when not in input/textarea)
        if ((event.key === 'ArrowDown' || event.key === 'ArrowUp') &&
            !['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement?.tagName)) {
            // Only handle if focus is within modal
            if (modal.contains(document.activeElement)) {
                // Let default behavior handle focus navigation
                return;
            }
        }
    });
}

// Initialize keyboard navigation
setupModalKeyboardNavigation();

function isGuessMyAgeDismissBlocked(modalContent) {
    return !!modalContent
        && modalContent.classList.contains('guess-mode')
        && !modalContent.classList.contains('gma-result-ready');
}

// Set up sticky header close button
const stickyCloseBtn = getRuntimeElementById('stickyCloseBtn');
if (stickyCloseBtn) {
    stickyCloseBtn.onclick = function() {
        const modalContent = runtimeRoot.querySelector('.modal-content');
        if (modalContent && modalContent.classList.contains('guess-mode')) return;
        requestCloseAthleteModal();
    };
}

closeBtn.onclick = function () {
    // Keep an unresolved round locked; a confirmed result reuses this standard close control.
    const modalContent = runtimeRoot.querySelector('.modal-content');
    if (isGuessMyAgeDismissBlocked(modalContent)) return;
    requestCloseAthleteModal();
};

// Follow the selected board order before its display limit.
function getAthleteDialogBoardSequence() {
    if (isAthleteDialogOnlyRuntime) return [];
    if (getSelectedLeaderboardState().byFlag) {
        // The ordinary table is hidden in the flag view. Only the expanded,
        // filtered team links form the sequence the visitor is browsing.
        return [...document.querySelectorAll('#flagLeaderboard .flag-athlete-link')]
            .filter(link => link.checkVisibility?.() ?? (link.getClientRects().length > 0
                && !link.closest('[hidden], details:not([open])')))
            .map(link => findAthleteDataBySlug(getAthleteSlugFromProfileLink(link)))
            .filter(athlete => athlete && (!flagDialogMembers || flagDialogMembers.has(athlete)));
    }
    // Retain the selected order before the page's display limit, including
    // podium athletes whose duplicate rows are hidden on the homepage.
    return athleteDialogBoardSequence;
}

function getAthleteDialogNeighbours(slug = modal.querySelector('.modal-content')?.dataset.athleteSlug || '') {
    if (!slug) return { previous: null, next: null };
    const matches = athlete => normalizeAthleteSlugForLookup(athlete.athleteSlug || athlete.name) === slug;
    if (archivedProfiles.some(matches)) {
        const visible = archiveRows.filter(row => !row.hidden)
            .map(row => athletesBySlug.get(normalizeAthleteSlugForLookup(row.dataset.archiveSlug))).filter(Boolean);
        const index = visible.findIndex(matches);
        if (index >= 0) return { previous: visible[index - 1] || null, next: visible[index + 1] || null };
    }
    // A deliberate pick outside a filtered board has no neighbour on it.
    // Standalone dialogs and direct links can start without a board.
    const board = getAthleteDialogBoardSequence();
    const sequence = board.length || (!isAthleteDialogOnlyRuntime && hasActiveLeaderboardState()) ? board : athleteResults;
    const index = sequence.findIndex(matches);
    if (index >= 0) return { previous: sequence[index - 1] || null, next: sequence[index + 1] || null };
    return { previous: null, next: null };
}

function focusAvailableAthleteStep(neighbours, group) {
    const focused = document.activeElement;
    if (!focused?.matches('.athlete-step') || !modal.contains(focused)) return;
    const step = focused.dataset.step;
    const direction = neighbours[step] ? step : (step === 'next' ? 'previous' : 'next');
    if (!neighbours[direction]) return;
    const controls = group || focused.closest('.athlete-steps');
    const replacement = controls?.querySelector(`.athlete-step[data-step="${direction}"]`);
    if (!replacement || replacement === focused) return;
    if (replacement.disabled) replacement.disabled = false;
    replacement.focus({ preventScroll: true });
}

function updateAthleteDialogSteps() {
    const current = athleteResults[0];
    const neighbours = current?.playComparison
        ? { previous: current.rank > 1, next: current.rank < current.playComparison.count }
        : getAthleteDialogNeighbours();
    focusAvailableAthleteStep(neighbours);
    const available = !!(neighbours.previous || neighbours.next);
    modal.querySelectorAll('.athlete-steps').forEach(group => {
        group.hidden = !available && !group.querySelector('.athlete-find');
    });
    modal.querySelectorAll('.athlete-step').forEach(button => {
        button.hidden = !available;
        const blocked = !neighbours[button.dataset.step];
        button.disabled = blocked;
    });
}

const athleteNeighbourPortraits = new Map();
function preloadAthleteDialogNeighbours() {
    const sources = new Set(Object.values(getAthleteDialogNeighbours()).filter(Boolean).map(getAthletePortraitUrl));
    for (const source of athleteNeighbourPortraits.keys()) {
        if (!sources.has(source)) athleteNeighbourPortraits.delete(source);
    }
    for (const source of sources) {
        if (athleteNeighbourPortraits.has(source)) continue;
        const image = new Image();
        image.decoding = 'async';
        image.src = source;
        athleteNeighbourPortraits.set(source, image);
        // Optional preparation never gates paging or changes the current image.
        image.decode?.().catch(() => {});
    }
}

function canLeaveAthleteProfile(modalContent) {
    return !(!modalContent || modal.style.display !== 'block' || modal._historyClosePending || isAthleteFinderOpen()
        || modalContent.matches('.guess-mode, .has-load-error, [data-server-rendered-profile], [data-server-rendered-loading]')
        || (modalContent.classList.contains('is-loading') && !modalContent.dataset.athleteStep)
        || modal.classList.contains('fade-out')
        || (window.LwcImageViewer?.isOpen() || modal.querySelector('#athleteShareMenu:not([hidden])')));
}

// The comparison has no other identities or portraits. Fetch the directory
// only when the visitor actually asks to browse beyond the selected athlete.
let browsingAthletes = null;
function browseAthletes(then) {
    if (!athleteResults[0]?.playComparison) return false;
    if (browsingAthletes) return true;
    const request = currentAthleteModalRequestId;
    const selected = window.getPlayProfile;
    delete window.getPlayProfile;
    browsingAthletes = ensureAthleteResultsReady(true).then(() => {
        if (request !== currentAthleteModalRequestId || window.getPlayProfile) return;
        updateAthleteDialogSteps();
        then();
    }, () => {
        window.getPlayProfile ??= selected;
    }).finally(() => { browsingAthletes = null; });
    return true;
}

function stepAthleteDialog(direction) {
    const modalContent = modal.querySelector('.modal-content');
    if (!canLeaveAthleteProfile(modalContent)) return false;
    if (browseAthletes(() => stepAthleteDialog(direction))) return true;
    const target = getAthleteDialogNeighbours()[direction];
    if (!target) return false;
    // Paging returns to the top, where the main buttons take over from the sticky header.
    const neighbours = getAthleteDialogNeighbours(normalizeAthleteSlugForLookup(target.athleteSlug || target.name));
    focusAvailableAthleteStep(neighbours, modalContent.querySelector(':scope > .athlete-steps'));
    goToAthlete(target, { direction, paged: true });
    return true;
}

// --- From one athlete to any other, without leaving the dialog -------------------
// The list the visitor came from opens over the profile at their place in it, and
// typing there reaches everyone. The athlete before the current one stays one tap
// away, so two people can be compared by flipping between them.
const athleteFinder = 'showPopover' in HTMLElement.prototype ? document.createElement('div') : null;
if (athleteFinder) {
    athleteFinder.className = 'athlete-finder';
    athleteFinder.id = 'athleteFinder';
    athleteFinder.popover = 'auto';
    athleteFinder.setAttribute('role', 'dialog');
    athleteFinder.setAttribute('aria-label', 'Search athletes');
    athleteFinder.innerHTML = `
        <div class="athlete-finder-field">
            <button type="button" class="athlete-finder-back" popovertarget="athleteFinder" popovertargetaction="hide" aria-label="Back to the profile"><i class="fa fa-arrow-left" aria-hidden="true"></i></button>
            <input type="text" id="athleteFinderSearch" placeholder="Search" aria-label="Search athletes" role="combobox" aria-expanded="true" aria-autocomplete="list" aria-controls="athleteFinderList" autocomplete="off" autocapitalize="none" spellcheck="false" enterkeyhint="go">
            <button type="button" class="athlete-finder-clear" aria-label="Clear search" hidden><i class="fa fa-times" aria-hidden="true"></i></button>
        </div>
        <div class="athlete-finder-list" id="athleteFinderList" role="listbox" aria-label="Athletes"></div>`;
    modal.append(athleteFinder);
}
const athleteFinderSearch = athleteFinder?.querySelector('input');
const athleteFinderList = athleteFinder?.querySelector('.athlete-finder-list');
const athleteFinderClear = athleteFinder?.querySelector('.athlete-finder-clear');
const athleteFinderRows = new WeakMap();
let shownAthlete = null;
let otherAthlete = null;

const isAthleteFinderOpen = () => !!athleteFinder?.matches(':popover-open');

// The selected league as it stands, whatever name is being searched on the board.
function getAthleteFinderField() {
    if (leaderboardOrderingSnapshot) return window.LwcLeaderboardOrder.sort(leaderboardOrderingSnapshot.field);
    if (flagFinderField) return flagFinderField;
    return athleteResults.map(athlete => ({ athlete, rank: athlete.rank, metric: '' }));
}

let stepFromResult = null;

function goToAthlete(target, { direction, place, paged = false } = {}) {
    const modalContent = modal.querySelector('.modal-content');
    if (!target || !canLeaveAthleteProfile(modalContent)) return;
    // Step in place on the profile entry. Replacing its temporary results
    // entry would leave the previous athlete underneath the next one.
    if (history.state?.resultDomain) {
        if (!stepFromResult) {
            stepFromResult = () => goToAthlete(target, { direction, place, paged });
            history.back();
        }
        return;
    }
    if (direction) modalContent.dataset.athleteStep = direction;
    fetchFullAthleteData(target, { suppressGuessMyAge: true, historyMode: 'step', place, paged });
}

// Arrows walk on from the current athlete. Only opening someone by choice makes
// the previous person the one to compare with.
function rememberOtherAthlete(athlete, options) {
    if (options?.historyMode !== 'step') otherAthlete = null;
    else if (shownAthlete && shownAthlete !== athlete && (!options.paged || otherAthlete === athlete)) otherAthlete = shownAthlete;
    shownAthlete = athlete;
    const shown = !!otherAthlete && otherAthlete !== athlete;
    if (shown && !modal.querySelector('.athlete-return')) addAthleteReturnButtons();
    modal.querySelectorAll('.athlete-return').forEach(button => {
        button.hidden = !shown;
        if (!shown) return;
        const source = getAthletePortraitUrl(otherAthlete);
        if (button.querySelector('img')?.getAttribute('src') !== source) {
            // A late response for the last pair must never label the new one.
            const portrait = new Image();
            portrait.alt = '';
            portrait.src = source;
            wirePortraitFallback(portrait, otherAthlete);
            button.replaceChildren(portrait);
        }
        button.setAttribute('aria-label', otherAthlete.displayName || otherAthlete.name);
        button.title = otherAthlete.displayName || otherAthlete.name;
    });
}

function addAthleteReturnButtons() {
    for (const [group, next] of [['.modal-content > .athlete-steps', '*'], ['.sticky-header-left', '#stickyAthletePortrait']]) {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'athlete-return';
        button.addEventListener('click', () => {
            const order = getAthleteFinderField().map(entry => entry.athlete);
            goToAthlete(otherAthlete, {
                direction: order.indexOf(otherAthlete) < order.indexOf(shownAthlete) ? 'previous' : 'next',
                place: getAthleteReadingPlace(modal.querySelector('.modal-content'))
            });
        });
        const container = modal.querySelector(group);
        container.insertBefore(button, container.querySelector(next));
    }
}

// What is being read right under the header, so the other athlete's same
// section can take its place.
function getAthleteReadingPlace(modalContent) {
    if (modalContent.scrollTop <= 0) return null;
    const line = getRuntimeElementById('modalStickyHeader').getBoundingClientRect().bottom;
    const element = [...modalContent.querySelectorAll('#athlete-profile > *, :scope > [id]:not(#athlete-profile)')]
        .find(section => !section.matches('button') && section.getClientRects().length && section.getBoundingClientRect().bottom > line + 24);
    return element ? { element, offset: getLayoutTop(element) - modalContent.scrollTop } : null;
}

// Sections above can still settle while the new profile slides in, and the
// dialog does not anchor its scrolling. Keep the section in place until they
// have, unless the reader moves first.
function holdAthleteReadingPlace(modalContent, place) {
    const inputs = ['wheel', 'touchstart', 'pointerdown', 'keydown'];
    let timer = 0;
    function align() {
        const top = getLayoutTop(place.element) - place.offset;
        if (Math.abs(top - modalContent.scrollTop) > 1) modalContent.scrollTo({ top, behavior: 'instant' });
    }
    const observer = new ResizeObserver(align);
    function release() {
        observer.disconnect();
        clearTimeout(timer);
        inputs.forEach(type => modalContent.removeEventListener(type, release));
        modal.removeEventListener('athlete-dialog-loading', release);
        modal.removeEventListener('athlete-dialog-closing', release);
    }
    align();
    // Only preceding siblings can move the reading line.
    for (let node = place.element; node && node !== modalContent; node = node.parentElement) {
        for (let prior = node.previousElementSibling; prior; prior = prior.previousElementSibling) observer.observe(prior);
    }
    modal.addEventListener('athlete-dialog-loading', release);
    modal.addEventListener('athlete-dialog-closing', release);
    inputs.forEach(type => modalContent.addEventListener(type, release, { passive: true }));
    timer = setTimeout(release, 1500);
}

// Where an element sits in the page's layout. The step's slide moves the new
// profile with a transform, which a measured box would include.
function getLayoutTop(element) {
    let top = 0;
    for (let node = element; node; node = node.offsetParent) top += node.offsetTop;
    return top;
}

function placeAthleteFinder() {
    const card = modal.querySelector('.modal-content').getBoundingClientRect();
    const view = window.visualViewport;
    const top = Math.max(card.top, view?.offsetTop || 0);
    const bottom = Math.min(card.bottom, (view?.offsetTop || 0) + (view?.height || innerHeight));
    athleteFinder.style.setProperty('--finder-left', `${card.left}px`);
    athleteFinder.style.setProperty('--finder-top', `${top}px`);
    athleteFinder.style.setProperty('--finder-width', `${card.width}px`);
    athleteFinder.style.setProperty('--finder-height', `${bottom - top}px`);
}

function getAthleteFinderRow({ athlete, rank, metric }) {
    let row = athleteFinderRows.get(athlete);
    if (!row) {
        row = document.createElement('a');
        row.className = 'athlete-finder-row';
        row.id = `athleteFinder-${athlete.athleteSlug}`;
        row.href = getAthleteProfileHref(athlete);
        row.tabIndex = -1;
        row.setAttribute('role', 'option');
        const portrait = document.createElement('img');
        portrait.alt = '';
        portrait.loading = 'lazy';
        portrait.decoding = 'async';
        portrait.src = getAthletePortraitUrl(athlete);
        wirePortraitFallback(portrait, athlete);
        const cells = ['rank', 'name', 'metric'].map(part => {
            const cell = document.createElement('span');
            cell.className = `athlete-finder-${part}`;
            return cell;
        });
        cells[1].textContent = athlete.displayName || athlete.name;
        const text = document.createElement('span');
        text.className = 'athlete-finder-text';
        text.append(cells[1], cells[2]);
        row.append(cells[0], portrait, text);
        row._athlete = athlete;
        athleteFinderRows.set(athlete, row);
    }
    const [rankCell, , { lastElementChild: metricCell }] = row.children;
    if (rankCell.textContent !== String(rank || '')) rankCell.textContent = rank || '';
    if (metricCell.textContent !== (metric || '')) metricCell.textContent = metric || '';
    return row;
}

let activeFinderRow = null;
// Lazy rows can replace their estimated heights after a resize has already
// positioned the highlight. Follow just that row until the reader scrolls away.
const finderHighlight = athleteFinderList && window.IntersectionObserver && new IntersectionObserver(entries => {
    for (const { target, intersectionRatio } of entries) {
        if (target === activeFinderRow && intersectionRatio < 1 && isAthleteFinderOpen()
            && window.lwcVisibleOption(athleteFinderList, target)) {
            const before = athleteFinderList.scrollTop;
            window.lwcKeepPanelFocusVisible(athleteFinderList, target);
            // Another lazy row may resize before the highlight has painted
            // fully in view. Recheck after a correction even if the ratio
            // stays below the observer threshold across both frames.
            if (athleteFinderList.scrollTop !== before) {
                finderHighlight.unobserve(target);
                finderHighlight.observe(target);
            }
        }
    }
}, { root: athleteFinderList, threshold: 1 });

function setActiveAthleteFinderRow(row) {
    if (row === activeFinderRow) return;
    finderHighlight?.disconnect();
    activeFinderRow?.classList.remove('is-active');
    activeFinderRow = row;
    row?.classList.add('is-active');
    if (row) {
        athleteFinderSearch.setAttribute('aria-activedescendant', row.id);
        finderHighlight?.observe(row);
    } else athleteFinderSearch.removeAttribute('aria-activedescendant');
}

// The league, its ranks and the searchable directory are fixed for one opening.
let finderField = [];
let finderPeople = [];
function prepareAthleteFinder() {
    finderField = getAthleteFinderField();
    const members = new Set(finderField.map(entry => entry.athlete));
    const others = athleteResults.filter(athlete => !members.has(athlete)).map(athlete => ({ athlete, rank: '', metric: '' }));
    finderPeople = finderField.concat(others).map(entry => {
        const { name, displayName } = entry.athlete;
        const canonical = normalizeSearchText(name);
        const display = normalizeSearchText(displayName);
        const text = canonical + ' ' + display;
        return { entry, name, displayName, canonical, display, matches: term => text.includes(term) };
    });
}

function renderAthleteFinder() {
    const query = normalizeSearchText(athleteFinderSearch.value.trim());
    const terms = [...new Set(query.split(/\s+/).filter(Boolean))];
    let entries = finderField;
    const words = new Map();
    let active = null;
    if (terms.length) {
        const ordinary = finderPeople.filter(person => terms.every(person.matches));
        const fullName = person => person.canonical === query || person.display === query;
        const exact = ordinary.filter(fullName);
        entries = (exact.length ? exact.concat(ordinary.filter(person => !fullName(person))) : ordinary)
            .map(person => person.entry);
        if (!entries.length) {
            entries = window.findSimilarNames(query, finderPeople).map(match => {
                const { entry } = finderPeople[match.index];
                words.set(entry.athlete, match.words);
                return entry;
            });
        }
        // A highlighted single result is an explicit Enter destination.
        // Ambiguous results need a pointer or arrow-key choice.
        active = exact.length === 1 ? exact[0].entry : entries.length === 1 ? entries[0] : null;
    }
    const resetScroll = athleteFinderList.scrollTop !== 0;
    const rows = entries.map(entry => {
        const row = getAthleteFinderRow(entry);
        const name = row.children[2].firstElementChild;
        const lit = (words.get(entry.athlete) || terms).join(' ');
        if ((name._lit || '') !== lit) {
            window.highlightText(name, lit ? lit.split(' ') : []);
            name._lit = lit;
        }
        const current = entry.athlete === shownAthlete;
        if (row.getAttribute('aria-selected') !== String(current)) row.setAttribute('aria-selected', String(current));
        return row;
    });
    // Leave surviving rows (and their touch targets and portraits) connected.
    const keep = new Set(rows);
    if (rows.length) {
        for (const child of [...athleteFinderList.children]) {
            if (!keep.has(child)) child.remove();
        }
        rows.forEach((row, index) => {
            const here = athleteFinderList.children[index];
            if (here !== row) athleteFinderList.insertBefore(row, here || null);
        });
    } else if (!athleteFinderList.querySelector('.athlete-finder-empty')) {
        const empty = document.createElement('p');
        empty.className = 'athlete-finder-empty';
        empty.textContent = 'No matching athlete.';
        athleteFinderList.replaceChildren(empty);
    }
    const empty = !athleteFinderSearch.value;
    if (athleteFinderClear.hidden !== empty) athleteFinderClear.hidden = empty;
    setActiveAthleteFinderRow(active && athleteFinderRows.get(active.athlete));
    const here = !terms.length && athleteFinderList.querySelector('[aria-selected="true"]');
    if (here) athleteFinderList.scrollTop = here.offsetTop - (athleteFinderList.clientHeight - here.offsetHeight) / 2;
    else if (resetScroll) athleteFinderList.scrollTop = 0;
}

function chooseFromAthleteFinder(row, keyboard) {
    const target = row?._athlete;
    if (!target) return;
    const field = finderField.map(entry => entry.athlete);
    const earlier = field.includes(target) && field.indexOf(target) < field.indexOf(shownAthlete);
    athleteFinder.hidePopover();
    if (target === shownAthlete) return;
    goToAthlete(target, { direction: earlier ? 'previous' : 'next' });
    // The profile starts at the top, where the pinned header is gone.
    modal.querySelector('.modal-content > .athlete-steps .athlete-find')?.focus({ preventScroll: true, focusVisible: keyboard });
}

if (athleteFinder) {
    const find = document.createElement('button');
    find.type = 'button';
    find.className = 'athlete-find';
    find.setAttribute('aria-label', 'Search athletes');
    find.innerHTML = '<i class="fa fa-search" aria-hidden="true"></i>';
    modal.querySelector('.modal-content > .athlete-steps').prepend(find);
    // Once the header is pinned, the name in it opens the list, so it keeps all its room.
    // The magnifier at the top of the profile is the keyboard's way in.
    const name = getRuntimeElementById('stickyAthleteName');
    name.setAttribute('role', 'button');
    name.tabIndex = 0;
    const openers = [find, name];
    const openAthleteFinder = opener => {
        if (!canLeaveAthleteProfile(modal.querySelector('.modal-content'))) return;
        if (browseAthletes(() => openAthleteFinder(opener))) return;
        prepareAthleteFinder();
        athleteFinderSearch.value = '';
        placeAthleteFinder();
        opener.focus({ preventScroll: true });
        athleteFinder.showPopover({ source: opener });
        renderAthleteFinder();
        athleteFinderSearch.focus({ preventScroll: true });
    };
    openers.forEach(opener => {
        opener.setAttribute('aria-haspopup', 'dialog');
        opener.setAttribute('aria-expanded', 'false');
        opener.setAttribute('aria-controls', 'athleteFinder');
    });
    find.addEventListener('click', () => openAthleteFinder(find));
    name.parentElement.addEventListener('click', event => {
        // A flip can replace its image before this click finishes bubbling.
        if (!event.composedPath().some(node => node.matches?.('.athlete-return'))) openAthleteFinder(name);
    });
    name.addEventListener('keydown', event => {
        if (event.key !== 'Enter' && event.key !== ' ') return;
        event.preventDefault();
        openAthleteFinder(name);
    });
    athleteFinder.addEventListener('toggle', event => {
        const open = event.newState === 'open';
        openers.forEach(opener => opener.setAttribute('aria-expanded', String(open)));
        if (!open) {
            setActiveAthleteFinderRow(null);
            finderField = [];
            finderPeople = [];
            athleteFinderList.replaceChildren();
            // A scroll or resize can hide the opener. The browser may then
            // leave focus inside the closing popover until the next paint.
            const visibleOpener = name.closest('.modal-sticky-header.visible') ? name : find;
            const active = document.activeElement;
            if (active !== visibleOpener && (active === document.body || athleteFinder.contains(active) || openers.includes(active))
                && canLeaveAthleteProfile(modal.querySelector('.modal-content'))) {
                visibleOpener.focus({ preventScroll: true });
            }
        }
    });
    athleteFinderSearch.addEventListener('input', event => { if (!event.isComposing) renderAthleteFinder(); });
    athleteFinderSearch.addEventListener('compositionend', renderAthleteFinder);
    athleteFinderClear.addEventListener('click', () => {
        athleteFinderSearch.value = '';
        renderAthleteFinder();
        athleteFinderSearch.focus({ preventScroll: true });
    });
    athleteFinder.addEventListener('keydown', event => {
        // Let the existing focus loop use the field as its temporary boundary.
        if (event.key === 'Tab') return;
        event.stopPropagation();
        if (event.isComposing || event.keyCode === 229) return;
        if (event.key === 'Escape') {
            event.preventDefault();
            athleteFinder.hidePopover();
            return;
        }
        if (event.target !== athleteFinderSearch || !['ArrowDown', 'ArrowUp', 'Enter'].includes(event.key)) return;
        const active = activeFinderRow;
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            const rows = [...athleteFinderList.querySelectorAll('.athlete-finder-row')];
            event.preventDefault();
            const from = rows.indexOf(active || athleteFinderList.querySelector('[aria-selected="true"]'));
            const row = rows[Math.max(0, Math.min(rows.length - 1, from + (event.key === 'ArrowDown' ? 1 : -1)))];
            setActiveAthleteFinderRow(row);
            if (row) window.lwcKeepPanelFocusVisible(athleteFinderList, row);
        } else if (event.key === 'Enter') {
            event.preventDefault();
            chooseFromAthleteFinder(active, true);
        }
    });
    // Keep typing possible after a tap on the list.
    athleteFinderList.addEventListener('mousedown', event => event.preventDefault());
    athleteFinderList.addEventListener('click', event => {
        const row = event.target.closest('.athlete-finder-row');
        if (!row || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        event.stopPropagation();
        chooseFromAthleteFinder(row, false);
    });
    const refit = () => {
        if (!isAthleteFinderOpen()) return;
        // The selected row is the current profile. Arrow keys move a separate highlight.
        const active = window.lwcVisibleOption(athleteFinderList, activeFinderRow);
        placeAthleteFinder();
        if (active) window.lwcKeepPanelFocusVisible(athleteFinderList, active);
    };
    window.addEventListener('resize', refit);
    window.visualViewport?.addEventListener('resize', refit);
    window.visualViewport?.addEventListener('scroll', refit);
    modal.addEventListener('athlete-dialog-closing', () => {
        if (isAthleteFinderOpen()) athleteFinder.hidePopover();
        shownAthlete = otherAthlete = null;
    });
}

modal.querySelectorAll('.athlete-step').forEach(button => {
    button.addEventListener('click', () => stepAthleteDialog(button.dataset.step));
});

window.addEventListener('click', function (event) {
    const modalContent = runtimeRoot.querySelector('.modal-content');
    if (event.target === modal && modalContent && !modalContent.classList.contains('guess-mode')) {
        requestCloseAthleteModal();
    }
});

function requestCloseAthleteModal() {
    if (modal.classList.contains('fade-out')) return;
    if (modal.style.display !== 'block' || modal._historyClosePending) return;
    if (isGuessMyAgeDismissBlocked(modal.querySelector('.modal-content'))) return;
    modal.dispatchEvent(new Event('athlete-dialog-close-requested'));
    const state = history.state;
    const depth = state?.athleteDialogDepth;
    const returnDepth = state?.modal === 'enlarged' ? depth + 1 : depth;
    if ((state?.modal === 'details' || state?.modal === 'enlarged')
        && Number.isInteger(depth) && depth > 0 && returnDepth < history.length) {
        // Return past only the profile visits created above the calling page.
        // This includes a proof that is still being restored after a reload.
        modal._historyClosePending = true;
        history.go(-returnDepth);
        return;
    }

    // A direct link has no board entry. Unwind its extra domain entry
    // before replacing the profile, or Back would reopen the closed profile.
    if (state?.resultDomain && depth === 0 && history.length > 1) {
        modal._historyClosePending = true;
        history.go(state.modal === 'enlarged' ? -2 : -1);
        return;
    }
    closeDirectAthleteProfile();
}

function closeDirectAthleteProfile() {
    if (getInitialAthleteSlug()) {
        const pageState = { ...(history.state || {}) };
        for (const key of ['modal', 'athlete', 'athleteDialogDepth', 'enlargedImage', 'resultDomain']) delete pageState[key];
        history.replaceState(pageState, '', originalAthletelessURL);
    }
    closeModal({ fromHistory: true });
}

function finishAfterTransition(element, property, complete) {
    const transition = element.getAnimations?.().find(animation => animation.transitionProperty === property);
    const remaining = transition
        ? Math.max(0, transition.effect.getComputedTiming().endTime - (transition.currentTime || 0))
        : 0;
    return window.setTimeout(complete, Math.ceil(remaining));
}

function closeModal(options) {
    if (!options?.fromHistory) return requestCloseAthleteModal();
    if (modal.classList.contains('fade-out')) return;
    const modalContent = runtimeRoot.querySelector('.modal-content');
    if (!modalContent) return;
    modal._historyClosePending = false;
    const badgeShelf = getRuntimeElementById('modalBadgeStrip');
    if (badgeShelf) setModalBadgeExplainer(badgeShelf, null);

    currentAthleteModalRequestId++;
    const returnFocusTo = resolveAthleteModalOpener(athleteDialogReturnFocus);
    const sharedProfile = Boolean(boardArrival?.pending && !returnFocusTo);
    if (boardArrival) boardArrival.pending = false;
    const closeReturn = { scrollTop: savedBodyScroll, returnFocusTo, sharedProfile };

    // Keep the card and the page behind it still until their shared fade ends.
    modal.classList.toggle('shared-profile', sharedProfile);
    modalContent.inert = true;
    modal.classList.add('fade-out');
    if (modal._closeTimer) {
        clearTimeout(modal._closeTimer);
    }
    modal._closeTimer = finishAfterTransition(modal, 'opacity', finishClose);

    // Back can follow a rank or team fragment inside the fixed body.
    // Restore the reading position before checking the return link.
    if (/^#(?:rank-|flag-team-)/.test(location.hash) && document.body.scrollTop !== savedBodyScroll) {
        document.body.scrollTo({ top: savedBodyScroll, behavior: 'instant' });
    }

    // Read the locked board after the fade has resolved styles. The row and
    // transition then share one layout pass, even on a cold profile visit.
    modal.dispatchEvent(new CustomEvent('athlete-dialog-closing', { detail: closeReturn }));
    savedBodyScroll = closeReturn.scrollTop;
    if (sharedProfile && closeReturn.returnFocusTo) {
        boardArrival.landed = closeReturn.returnFocusTo.closest('tr[data-athlete-name], .podium-item');
        syncLeaderboardRankTarget();
    }
    const returnFocus = captureAthleteModalOpener(closeReturn.returnFocusTo) || athleteDialogReturnFocus;

    function finishClose() {
        modal._closeTimer = 0;
        if (!modal.classList.contains('fade-out')) return;
        athleteDialogReturnFocus = null;
        modal.style.display = "none";
        modal.classList.remove('fade-out');
        modalContent.inert = false;
        releaseAthleteModal();

        if (modalContent.classList.contains('gma-result-ready')) {
            modalContent.classList.remove('guess-mode', 'gma-fast', 'gma-result-ready');
        }
        resetAthleteShareState();
        setAthleteHeaderPinned(getRuntimeElementById('modalStickyHeader'), false);
        stopTrackingAthleteHeader(modalContent);
        disposeBiomarkerHistory();
        if (typeof window.destroyAgeRadarChart === 'function') window.destroyAgeRadarChart();
        // resetModalForLoading resets the scroll on the next open. Touching the
        // hidden card here forces a layout of the newly unlocked page before
        // focus can return, adding a long pause after the fade has finished.

        resetPageTitle();
        // Finish the DOM updates before scroll restoration lays out the page
        // so the focus check below can reuse that layout.
        restoreBodyScroll();
        restoreAthleteHistoryScroll();
        const returnFocusElement = resolveAthleteModalOpener(returnFocus);
        const focusTarget = returnFocusElement?.isConnected && !returnFocusElement.closest('[inert], [hidden]')
            && returnFocusElement.getClientRects().length ? returnFocusElement : document.querySelector('a.header-link');
        // The unlocked board may wrap differently after rotation or zoom.
        // Correct only the remaining clipping, before the first unlocked paint.
        if (focusTarget && focusTarget === returnFocusElement) {
            const rect = focusTarget.getBoundingClientRect();
            if (rect.top < 0 || rect.bottom > innerHeight) {
                focusTarget.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
            }
        }
        focusTarget?.focus({ preventScroll: true });
        modal.dispatchEvent(new Event('athlete-dialog-closed'));
    }
}

function debounceFilterAthletes(trusted) {
    toggleClearIcon();
    if (!athleteResultsReady && !renderedLeaderboardSelection) performFilter({ searchOnly: true });
    else debouncedFilter(trusted);
}

function toggleClearIcon() {
    const searchInput = getRuntimeElementById('athleteSearch');
    const clearIcon = runtimeRoot.querySelector('.clear-icon');

    if (searchInput.value.trim().length > 0) {
        clearIcon.classList.add('visible');
    } else {
        clearIcon.classList.remove('visible');
    }
}

function clearSearch() {
    performFilter({ searchOnly: true, resetSearch: true });
    clearSearchButton.classList.remove('visible');
}

// Coalesce typing within a frame without leaving the previous results on
// screen after the visitor has already entered their next query.
const debouncedFilter = (() => {
    let filterFrame = 0;
    let revisedSearch = false;
    const debounced = function (trusted) {
        revisedSearch = trusted;
        if (filterFrame) return;
        filterFrame = requestAnimationFrame(() => {
            filterFrame = 0;
            performFilter({ searchOnly: true, revisedSearch });
        });
    };
    debounced.cancel = () => {
        cancelAnimationFrame(filterFrame);
        filterFrame = 0;
    };
    return debounced;
})();

function hasActiveLeaderboardState(state = getSelectedLeaderboardState()) {
    const searchInput = getRuntimeElementById('athleteSearch');
    const hasSearch = !!(searchInput && searchInput.value.trim().length > 0);
    return hasActiveLeaderboardFilterState(state) || hasSearch || (!state.byFlag && state.ordering.sort !== 'rank');
}

function hasActiveLeaderboardFilterState(state = getSelectedLeaderboardState()) {
    return state.divisions.length > 0 || state.flags.length > 0 || state.generations.length > 0
        || state.exclusiveLeagues.length > 0 || state.leagueTracks.length === 1 || state.view !== 'ultimate' || state.byFlag;
}

function syncAgingClockFilters(currentLeaderboardView) {
    runtimeRoot.querySelectorAll('input[name="agingClockView"]').forEach(input => {
        const isActive = input.value === currentLeaderboardView;
        input.checked = isActive;
        input.closest('label')?.classList.toggle('active', isActive);
    });
}

function syncFlagFilters(byFlag) {
    const section = getRuntimeElementById('flag-filter-section');
    if (!section) return;
    section.hidden = byFlag;
    section.querySelectorAll('input[name="flag"]').forEach(input => {
        if (byFlag) input.checked = false;
        input.disabled = byFlag;
    });
}

function updateActiveFilterSections() {
    runtimeRoot.querySelectorAll('.filter-section input[type="checkbox"]').forEach(input => {
        input.closest('label')?.classList.toggle('active', input.checked);
    });

    const sectionFilters = {
        'aging-clock-filter-section': runtimeRoot.querySelectorAll('input[name="agingClockView"]:checked').length > 0,
        'league-track-filter-section': runtimeRoot.querySelectorAll('input[name="leagueTrack"]:checked').length === 1,
        'division-filter-section': runtimeRoot.querySelectorAll('input[name="division"]:checked').length > 0,
        'flag-filter-section': runtimeRoot.querySelectorAll('input[name="flag"]:checked').length > 0,
        'generation-filter-section': runtimeRoot.querySelectorAll('input[name="generation"]:checked').length > 0,
        'exclusive-filter-section': runtimeRoot.querySelectorAll('input[name="exclusiveLeague"]:checked').length > 0
    };

    Object.entries(sectionFilters).forEach(([sectionId, hasActiveFilter]) => {
        const section = getRuntimeElementById(sectionId);
        if (!section) return;

        section.classList.toggle('has-active-filter', hasActiveFilter);
    });
}

// Keep the existing text node. Replacing it also wakes observers for
// controls, icons and portraits when only a count or search term changed.
function updateLeaderboardText(element, value) {
    if (element.textContent === value) return;
    const text = element.firstChild;
    if (text?.nodeType === Node.TEXT_NODE && !text.nextSibling) text.data = value;
    else element.textContent = value;
}

function updateFilterCountLabel({ label, countSpan, input }, count, available) {
    const previousCount = parseInt(countSpan?.textContent, 10);
    if (countSpan) updateLeaderboardText(countSpan, String(count));

    // A changed count arrives from the direction it moved. The long flag list just changes.
    if (Number.isFinite(previousCount) && previousCount !== count && input?.name !== 'flag' && sidebar?.classList.contains('expanded')
        && document.documentElement.dataset.lwcMotion === 'on' && !leaderboardReducedMotion.matches) {
        countSpan.animate?.([
            { opacity: 0, transform: `translateY(${count > previousCount ? '' : '-'}7px)` },
            { opacity: 1, transform: 'none' }
        ], { duration: 240, easing: 'cubic-bezier(0.2, 0, 0, 1)' });
    }
    label.classList.toggle('is-zero-count', !available);
    if (input) {
        const disabled = !available && !input.checked;
        if (input.disabled !== disabled) input.disabled = disabled;
    }

    if (label.hasAttribute('data-flag-key')) {
        const listItem = label.closest('li');
        const hidden = !available && !input?.checked;
        if (listItem && listItem.hidden !== hidden) listItem.hidden = hidden;
    }
}

function getViewAllAthletesButton() {
    // This homepage action lives outside the leaderboard.
    return document.getElementById('viewAllAthletesBtn');
}

function updateViewAllAthletesButton(state, count, updateSummary = true, allowMotion = true, boardGliding = false, archiveCount = 0, waitingOnly = false) {
    if (updateSummary) updateLeaderboardSelectionSummary(state, count, allowMotion, boardGliding, archiveCount, waitingOnly);
    const button = getViewAllAthletesButton();
    if (!button) return;

    count += archiveCount;
    const hasResults = Number.isFinite(count) && count > 0;
    const totalCount = Array.isArray(athleteResults) && athleteResults.length > 0 ? athleteResults.length : count;
    const filtered = hasActiveLeaderboardState(state) && hasResults;
    const displayCount = hasResults ? count : totalCount;
    button.dataset.useDefaultLeaderboardUrl = hasResults ? 'false' : 'true';
    setViewAllLabel(button, filtered, displayCount);
}

function setViewAllLabel(button, filtered, displayCount) {
    const label = filtered ? 'View this leaderboard' : 'View all athletes';
    const action = Number.isFinite(displayCount) ? `${label} (${displayCount})` : label;
    const description = filtered ? action : `${action} on the leaderboard`;
    updateLeaderboardText(button, action.toUpperCase());
    if (button.getAttribute('aria-label') !== description) button.setAttribute('aria-label', description);
}

const selectionAnimations = new Set();
let selectionCountAnimation;
let currentSelectionChoices = [];

function animateSelection(element, frames, options, cleanup) {
    const animation = element.animate(frames, options);
    selectionAnimations.add(animation);
    const finish = () => {
        selectionAnimations.delete(animation);
        cleanup?.();
    };
    animation.onfinish = finish;
    animation.oncancel = finish;
}

function selectionGhost(chip, rect, flight) {
    const ghost = document.createElement('span');
    ghost.className = 'leaderboard-selection-chip--ghost';
    ghost.setAttribute('aria-hidden', 'true');
    ghost.append(...Array.from(chip.children, child => child.cloneNode(true)));
    Object.assign(ghost.style, { left: `${rect.left}px`, top: `${rect.top}px`, width: `${rect.width}px`, height: `${rect.height}px` });
    if (flight) ghost.classList.add('is-flying');
    document.body.appendChild(ghost);
    return ghost;
}

// After a clear, one press brings the selection back as it was: the checked
// filters, the aging clock, By Flag and the search. One chip waits where Clear
// all was and names what comes back. The offer ends with the next change of
// selection.
const selectionFilterInputs = ['division', 'flag', 'generation', 'exclusiveLeague', 'leagueTrack']
    .map(name => `input[name="${name}"]`).join(', ');
let selectionReturn = null;
let returningSelection = false;
// A selection that showed nobody is not worth a way back.
let selectionBoardEmpty = false;
// Where the chip stood when it was pressed, and the order the chips it gives
// back stood in before the clear.
let selectionReturnFrom = null;
let selectionReturnOrder = null;
// The clear and its way back trade places under the pointer, so one gesture
// must do one thing: the rest of a double click, or a second tap before the
// first one's result has been seen, belongs to the press before.
let selectionPressAt = -Infinity;
function selectionPressRepeats(event) {
    return !!event?.isTrusted && event.detail > 0 && (event.detail > 1 || event.timeStamp < selectionPressAt + 250);
}
function markSelectionPress(event) {
    if (!event?.isTrusted) return;
    if (event.detail === 0) {
        // A key press is a gesture of its own.
        selectionPressAt = -Infinity;
        return;
    }
    const mark = () => { selectionPressAt = performance.now(); };
    mark();
    requestAnimationFrame(() => setTimeout(mark));
}
// Rows can arrive under the finger that pressed Clear all. A second press on
// the same spot before the cleared board has been seen for a moment belongs
// to the clear, not to an athlete or a column's order.
let selectionClearedAt = null;
function markSelectionCleared(event) {
    if (!event.isTrusted || event.detail === 0) {
        selectionClearedAt = null;
        return;
    }
    const at = selectionClearedAt = { x: event.clientX, y: event.clientY, until: performance.now() + 400 };
    requestAnimationFrame(() => setTimeout(() => { at.until = Math.max(at.until, performance.now() + 400); }));
}
document.addEventListener('click', event => {
    const at = selectionClearedAt;
    if (!at || !event.isTrusted || event.detail === 0 || event.timeStamp > at.until
        || Math.hypot(event.clientX - at.x, event.clientY - at.y) > 24
        || event.target.closest?.('#restoreLeaderboardSelection, #clearLeaderboardSelection')) return;
    event.preventDefault();
    event.stopPropagation();
}, true);

function leaderboardSelectionKey(choices) {
    const search = getRuntimeElementById('athleteSearch')?.value.trim() ?? '';
    return choices.map(choice => choice.key === 'search' ? `search:${search}` : choice.key).join('|');
}

// Read the selection a clear is about to drop, and, for Clear all itself,
// where it was pressed.
function keepLeaderboardSelection(pressed) {
    if (!renderedLeaderboardSelection || !currentSelectionChoices.length || selectionBoardEmpty) return null;
    const clear = getRuntimeElementById('clearLeaderboardSelection');
    const at = pressed && !clear.hidden ? clear.getBoundingClientRect() : null;
    const labels = new Map(currentSelectionChoices.map(choice => [choice.key, choice.label]));
    return {
        checked: Array.from(runtimeRoot.querySelectorAll(selectionFilterInputs)).filter(input => input.checked).map(input => [input.name, input.value]),
        view: runtimeRoot.querySelector('input[name="leaderboardView"]:checked')?.value ?? 'ultimate',
        byFlag: !!getRuntimeElementById('group-flags')?.checked,
        search: getRuntimeElementById('athleteSearch')?.value ?? '',
        address: location.pathname + location.search,
        ordering: JSON.stringify(window.LwcLeaderboardOrder.getState()),
        // In the order the visitor saw them.
        chips: Array.from(getRuntimeElementById('leaderboardSelectionChips').children, chip => [chip.dataset.chipKey, labels.get(chip.dataset.chipKey)]).filter(([, label]) => label),
        labels: [],
        y: at?.height ? (at.top + at.bottom) / 2 : null,
        key: null
    };
}

// As many of the cleared chips' names as fit, then the rest in the board's
// own "+2" form. The accessible name and the tip always carry all of them.
function fitSelectionReturn() {
    const chip = getRuntimeElementById('restoreLeaderboardSelection');
    const labels = selectionReturn?.labels;
    if (!chip || chip.hidden || !labels?.length) return;
    const names = chip.querySelector('.leaderboard-selection-return-names');
    const more = chip.querySelector('.leaderboard-selection-return-more');
    for (let shown = labels.length; shown >= 1; shown--) {
        updateLeaderboardText(names, labels.slice(0, shown).join(' · '));
        more.hidden = shown === labels.length;
        updateLeaderboardText(more, `+${labels.length - shown}`);
        if (shown === 1 || names.scrollWidth <= names.clientWidth + 0.5) break;
    }
}
let selectionReturnFitFrame = 0;
window.addEventListener('resize', () => {
    if (!selectionReturn || selectionReturnFitFrame) return;
    selectionReturnFitFrame = requestAnimationFrame(() => {
        selectionReturnFitFrame = 0;
        fitSelectionReturn();
    });
});

// Show the way back with the cleared board, and end it once the selection
// is anything else: a new filter, search, aging clock or By Flag.
function syncSelectionReturn(choices) {
    const chip = getRuntimeElementById('restoreLeaderboardSelection');
    const kept = selectionReturn;
    if (!chip || !kept) return false;
    const key = leaderboardSelectionKey(choices);
    if (kept.key === null) {
        // Name only what the clear took away: Clear filters leaves the search.
        const staying = new Set(choices.map(choice => choice.key));
        kept.labels = kept.chips.filter(([chipKey]) => !staying.has(chipKey)).map(([, label]) => label);
        kept.key = key;
    }
    if (!kept.labels.length) {
        endSelectionReturn();
        return false;
    }
    if (kept.key !== key) {
        endSelectionReturn();
        return false;
    }
    if (!chip.hidden) return false;
    const name = `Bring back ${kept.labels.join(', ')}`;
    const tip = kept.labels.join(' · ');
    for (const button of [chip, getRuntimeElementById('restoreSidebarSelection')]) {
        if (!button) continue;
        button.setAttribute('aria-label', name);
        button.title = tip;
        button.hidden = false;
    }
    const summary = chip.closest('.leaderboard-selection-summary');
    summary?.classList.add('is-returning');
    fitSelectionReturn();
    return true;
}

// Rows below settle their size in the next frame. Scroll anchoring would
// follow one of them and carry the controls away, so hold the control
// itself in place until they have. The control and the board glide to their
// places, so measure where they come to rest, not where they are drawn.
function keepLeaderboardControlAt(element, y) {
    const root = document.documentElement;
    const keep = () => {
        let middle = element?.offsetHeight / 2 - window.scrollY;
        for (let node = element; node; node = node.offsetParent) middle += node.offsetTop + (node === element ? 0 : node.clientTop);
        const shift = element?.offsetHeight ? middle - y : 0;
        if (Math.abs(shift) > 1) window.scrollBy({ top: shift, behavior: 'instant' });
    };
    root.style.overflowAnchor = 'none';
    keep();
    requestAnimationFrame(() => {
        keep();
        root.style.removeProperty('overflow-anchor');
    });
}

function endSelectionReturn() {
    selectionReturn = null;
    const chip = getRuntimeElementById('restoreLeaderboardSelection');
    if (!chip || chip.hidden) return;
    chip.hidden = true;
    chip.closest('.leaderboard-selection-summary')?.classList.remove('is-returning');
    const panel = getRuntimeElementById('restoreSidebarSelection');
    if (panel) panel.hidden = true;
}

function restoreLeaderboardSelection(event) {
    const kept = selectionReturn;
    if (!kept) return;
    const panel = getRuntimeElementById('restoreSidebarSelection');
    const fromPanel = document.activeElement === panel || event?.currentTarget === panel;
    const chip = getRuntimeElementById('restoreLeaderboardSelection');
    const fromChip = fromPanel || document.activeElement === chip || event?.currentTarget === chip;
    // Only a press on the chip itself has a finger or pointer to stay under.
    const place = !fromPanel && fromChip && chip?.getBoundingClientRect();
    const stayed = Math.abs(scrollY - (kept.scrolled ?? scrollY)) < 1;
    selectionReturnFrom = place?.width ? place : null;
    selectionReturnOrder = kept.chips.map(([key]) => key);
    endSelectionReturn();
    const wanted = new Set(kept.checked.map(([name, value]) => `${name}\n${value}`));
    for (const input of runtimeRoot.querySelectorAll(selectionFilterInputs)) input.checked = wanted.has(`${input.name}\n${input.value}`);
    getRuntimeElementById('group-flags').checked = kept.byFlag;
    const view = getRuntimeElementById(`view-${kept.view}`);
    if (view) view.checked = true;
    const search = getRuntimeElementById('athleteSearch');
    search.value = kept.search;
    runtimeRoot.querySelector('.clear-icon')?.classList.toggle('visible', !!kept.search.trim());
    returningSelection = true;
    try {
        performFilter({ animateLeague: true });
    } finally {
        returningSelection = false;
        selectionReturnFrom = null;
        selectionReturnOrder = null;
    }
    // The board writes its own form of the address. Land on the one the
    // clear left, unless the visitor has ordered the board differently since.
    if (JSON.stringify(window.LwcLeaderboardOrder.getState()) === kept.ordering && location.pathname + location.search !== kept.address) {
        history.replaceState(history.state || {}, '', kept.address + location.hash);
        updateFullLeaderboardLink();
    }
    // Played backwards, the page returns to where the clear found it. After
    // the visitor has scrolled, Clear all comes back where the chip was.
    const y = stayed && kept.y !== null ? kept.y : place?.height ? (place.top + place.bottom) / 2 : null;
    if (y !== null) keepLeaderboardControlAt(getRuntimeElementById('clearLeaderboardSelection'), y);
    // Focus stays in the same place: the clear is back where the chip was.
    if (!fromChip) return;
    const focusVisible = !event || event.detail === 0;
    if (fromPanel) focusSidebarControl(getRuntimeElementById('clearSidebarFiltersBtn'), focusVisible);
    else getRuntimeElementById('clearLeaderboardSelection')?.focus({ preventScroll: true, focusVisible });
}

function updateLeaderboardSelectionSummary(state, count, allowMotion, boardGliding, archiveCount, waitingOnly) {
    const summary = getRuntimeElementById('leaderboardSelectionSummary');
    if (!summary || !Number.isFinite(count)) return;
    const unit = state.byFlag ? 'flag' : 'athlete';
    const resultLabel = waitingOnly ? '' : archiveCount
        ? (count ? `${count} ranked · ` : '') + `${archiveCount} disqualified`
        : `${count} ${unit}${count === 1 ? '' : 's'}`;
    const resultCount = getRuntimeElementById('leaderboardResultCount');
    const showResults = getRuntimeElementById('showLeaderboardResults');
    const chips = getRuntimeElementById('leaderboardSelectionChips');
    selectionBoardEmpty = !waitingOnly && !count && !archiveCount;
    const choices = [];
    const viewLabels = { bortz: 'Bortz age', pheno: 'Pheno age', improvement: 'Pheno improvement', 'bortz-improvement': 'Bortz improvement', crowd: 'Crowd age' };
    if (state.byFlag) choices.push({ key: 'by-flag', source: runtimeRoot.querySelector('label[for="group-flags"]'), label: 'By Flag', remove: () => { getRuntimeElementById('group-flags').checked = false; } });
    if (state.view !== 'ultimate') choices.push({ key: `view:${state.view}`, source: runtimeRoot.querySelector(`label[for="view-${CSS.escape(state.view)}"]`), label: viewLabels[state.view], remove: () => { getRuntimeElementById('view-ultimate').checked = true; } });
    // The selected state already tells us which groups need a removable chip.
    const groups = [
        ['leagueTrack', state.leagueTracks.length === 1],
        ['division', state.divisions.length],
        ['generation', state.generations.length],
        ['exclusiveLeague', state.exclusiveLeagues.length],
        ['flag', !state.byFlag && state.flags.length]
    ];
    for (const [name, active] of groups) {
        if (!active) continue;
        sidebar.querySelectorAll(`input[name="${name}"]:checked`).forEach(input => {
            const label = name === 'leagueTrack' ? getLeagueTrackLabel(input.value) : input.value;
            choices.push({ key: `${name}:${input.value}`, source: input.closest('label'), label, remove: () => { input.checked = false; } });
        });
    }
    const filterCount = choices.length;
    const search = getRuntimeElementById('athleteSearch');
    if (search?.value.trim()) choices.push({ key: 'search', label: `Search: ${search.value.trim()}` });

    const previous = new Map(Array.from(chips.children, chip => [chip.dataset.chipKey, chip]));
    const changed = previous.size !== choices.length || choices.some(choice => !previous.has(choice.key));
    const motion = allowMotion && typeof chips.animate === 'function' && document.documentElement.dataset.lwcMotion === 'on'
        && !window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const sheetOpen = changed && isMobileDrawerViewport() && sidebar?.classList.contains('expanded');
    const moveChips = motion && changed && !sheetOpen && !(phoneRows.matches && previous.has('search') && !choices.length);
    const canMoveChip = key => !boardGliding || !key.startsWith('view:');
    const before = new Map();
    if (changed) {
        for (const animation of selectionAnimations) animation.cancel();
        if (moveChips) {
            for (const [key, chip] of previous) {
                if (canMoveChip(key)) before.set(chip, chip.getBoundingClientRect());
            }
        }
    }

    if (summary.hidden) summary.hidden = false;
    if (resultCount.hidden !== waitingOnly) resultCount.hidden = waitingOnly;
    if (resultCount.textContent !== resultLabel) {
        const oldCount = parseInt(resultCount.textContent, 10);
        updateLeaderboardText(resultCount, resultLabel);
        selectionCountAnimation?.cancel();
        if (motion && !waitingOnly && Number.isFinite(oldCount) && oldCount !== count) {
            selectionCountAnimation = resultCount.animate([{ transform: `translateY(${count > oldCount ? 6 : -6}px)` }, { transform: 'none' }], { duration: 180 });
        }
    }
    if (showResults) updateLeaderboardText(showResults, waitingOnly ? 'Show results' : `Show ${resultLabel}`);
    const homeCount = document.getElementById('homeStandingsCount');
    if (homeCount) updateLeaderboardText(homeCount, count && !archiveCount ? resultLabel : '');
    if (sidebarToggle && sidebarToggle.dataset.filterCount !== String(filterCount)) {
        sidebarToggle.dataset.filterCount = String(filterCount);
        sidebarToggle.setAttribute('aria-description', `${filterCount} active ${filterCount === 1 ? 'filter' : 'filters'}`);
    }

    // The filter menu can have a different order from the shared link. Keep
    // surviving chips in place and insert only new choices into their group.
    currentSelectionChoices = choices;
    const keys = new Set(choices.map(choice => choice.key));
    const missing = Array.from(previous.values()).filter(chip => !keys.has(chip.dataset.chipKey));
    for (const chip of missing) chip.remove();
    for (const [index, choice] of choices.entries()) {
        let button = previous.get(choice.key);
        if (!button) {
            button = document.createElement('button');
            button.type = 'button';
            button.className = 'leaderboard-selection-chip';
            button.dataset.chipKey = choice.key;
            const close = document.createElement('span');
            close.textContent = '×';
            close.setAttribute('aria-hidden', 'true');
            button.append(document.createElement('span'), close);
        }
        if (button.disabled) button.disabled = false;
        if (button.firstElementChild.textContent !== choice.label) {
            updateLeaderboardText(button.firstElementChild, choice.label);
            button.setAttribute('aria-label', `Remove ${choice.label} filter`);
        }
        if (!button.parentNode) chips.insertBefore(button, chips.children[index] ?? null);
        choice.button = button;
    }
    // The chips come back in the order they stood in before the clear.
    if (returningSelection && selectionReturnOrder) {
        const buttons = new Map(choices.map(choice => [choice.key, choice.button]));
        for (const key of selectionReturnOrder) {
            const button = buttons.get(key);
            if (button && !previous.has(key)) chips.append(button);
        }
    }
    const clear = getRuntimeElementById('clearLeaderboardSelection');
    if (clear.disabled) clear.disabled = false;
    if (clear.hidden !== !choices.length) clear.hidden = !choices.length;
    const offered = syncSelectionReturn(choices);
    if (returningSelection && motion && !sheetOpen && choices.length) {
        // The chips come back out of the chip that held them, Clear all last.
        const from = selectionReturnFrom;
        const arriving = [...choices.map(choice => choice.button).filter(chip => !previous.has(chip.dataset.chipKey)), clear];
        const rects = arriving.map(element => element.getBoundingClientRect());
        arriving.forEach((element, index) => {
            const rect = rects[index];
            const start = from && rect.width
                ? `translate(${from.left + from.width / 2 - rect.left - rect.width / 2}px, ${from.top + from.height / 2 - rect.top - rect.height / 2}px) scale(.85)`
                : 'translateY(-6px) scale(.85)';
            animateSelection(element, [{ opacity: 0, transform: start }, { opacity: 1, transform: 'none' }],
                { duration: 220, delay: Math.min(index, 5) * 25, easing: 'cubic-bezier(0.2, 0, 0, 1)', fill: 'backwards' });
        });
    }

    if (motion && sheetOpen && showResults && choices.some(choice => !previous.has(choice.key))) {
        animateSelection(showResults, [{ transform: 'scale(1)' }, { transform: 'scale(1.035)', boxShadow: '0 0 0 3px var(--lwc-accent-soft)' }, { transform: 'scale(1)' }], { duration: 320 });
    }
    if (!moveChips) return;

    // Read final positions together before attaching or animating any copies.
    const moves = choices.flatMap(choice => {
        const chip = choice.button;
        // A new search chip has no source to fly from. Reading its bounds
        // would lay out the entire board just before we filter the rows.
        if (!canMoveChip(choice.key) || (!choice.source && !before.has(chip))) return [];
        return [{ chip, rect: chip.getBoundingClientRect(), old: before.get(chip),
            source: before.has(chip) ? null : choice.source?.getBoundingClientRect() }];
    });
    const visible = rect => rect?.width > 0 && rect.bottom > 0 && rect.top < window.innerHeight;
    for (const { chip, rect, old, source } of moves) {
        if (!visible(rect)) continue;
        if (old) {
            const dx = old.left - rect.left, dy = old.top - rect.top;
            if (Math.abs(dx) > 0.5 || Math.abs(dy) > 0.5)
                animateSelection(chip, [{ transform: `translate(${dx}px, ${dy}px)` }, { transform: 'none' }], { duration: 240, easing: 'ease-out' });
        } else if (!returningSelection && visible(source)) {
            const dx = source.left + source.width / 2 - rect.left - rect.width / 2;
            const dy = source.top + source.height / 2 - rect.top - rect.height / 2;
            const ghost = selectionGhost(chip, rect, true);
            animateSelection(ghost, [{ transform: `translate(${dx}px, ${dy}px) scale(.85)`, opacity: .6 }, { transform: 'none', opacity: 1 }],
                { duration: 340, easing: 'ease-out' }, () => ghost.remove());
            animateSelection(chip, [{ boxShadow: '0 0 0 2px var(--lwc-accent)' }, { boxShadow: 'none' }], { duration: 240, delay: 340 });
        }
    }
    let leaving = 0;
    const gather = offered ? getRuntimeElementById('restoreLeaderboardSelection').getBoundingClientRect() : null;
    for (const chip of missing) {
        const rect = before.get(chip);
        if (!visible(rect)) continue;
        const ghost = selectionGhost(chip, rect, false);
        const end = gather?.width
            ? `translate(${gather.left + gather.width / 2 - rect.left - rect.width / 2}px, ${gather.top + gather.height / 2 - rect.top - rect.height / 2}px) scale(.6)`
            : 'translateY(-6px) scale(.7)';
        animateSelection(ghost, [{ opacity: 1 }, { transform: end, opacity: 0 }],
            { duration: 200, delay: Math.min(leaving++, 4) * 30, easing: 'ease-in', fill: 'forwards' }, () => ghost.remove());
    }
    if (gather?.width) {
        animateSelection(getRuntimeElementById('restoreLeaderboardSelection'), [{ opacity: 0, transform: 'scale(.92)' }, { opacity: 1, transform: 'none' }],
            { duration: 180, delay: 120, easing: 'ease-out', fill: 'backwards' });
    }
}

function updateLeaderboardStateIndicator(state) {
    const hasActiveState = hasActiveLeaderboardFilterState(state);
    if (sidebarToggle) {
        sidebarToggle.classList.toggle('has-active-state', hasActiveState);
    }
    if (sidebar) {
        sidebar.classList.toggle('has-active-state', hasActiveState);
    }
    const clearFiltersButton = getRuntimeElementById('clearSidebarFiltersBtn');
    if (clearFiltersButton) {
        clearFiltersButton.setAttribute('aria-hidden', String(!hasActiveState));
        clearFiltersButton.tabIndex = hasActiveState ? 0 : -1;
    }
}

// Narrow the choices without touching the standings, checked filters or shared URL.
// A tile can also be hidden by the active league, independently of this search.
function filterSidebarChoices(resetScroll = false) {
    const list = sidebar.querySelector('.sidebar-filter-list');
    // The field is usable while flag aliases and the full list are still loading.
    const typed = filterSearch.value.trim().replace(/['’]/g, '');
    const query = window.LwcFlags?.getCanonicalFlagName(typed) ?? typed;
    const matches = name => window.LwcFlags?.matchesFlagOption({ name: name.replace(/['’]/g, '') }, query);
    let count = 0;
    const focused = list.querySelector('input:focus-visible');
    let firstMatch;
    for (const section of list.querySelectorAll('.filter-section')) {
        const all = !query || matches(section.querySelector('h3').textContent);
        let shown = 0;
        for (const input of section.querySelectorAll('input')) {
            const tile = input.closest('li');
            const name = input.name === 'agingClockView' ? tile.textContent.split('(')[0] : input.value;
            const match = all || matches(name);
            tile.toggleAttribute('data-filter-miss', !match && !input.checked);
            if (!tile.hidden && (match || input.checked)) shown++;
            if (match && !tile.hidden && !section.hidden) {
                count++;
                if (!input.disabled) firstMatch ??= input;
            }
        }
        section.toggleAttribute('data-filter-miss', !!query && !shown);
    }
    const status = list.querySelector('.sidebar-finder-status');
    status.classList.toggle('visually-hidden', !query || count > 0);
    let message = '';
    if (query && count) message = `${count} ${count === 1 ? 'filter' : 'filters'} found`;
    else if (query && (athleteResultsReady || renderedLeaderboardSelection)) message = 'No matching filters';
    else if (query) {
        const board = getRuntimeElementById('leaderboardStatus');
        message = board.getAttribute('role') === 'alert' ? board.textContent : 'Loading filters...';
    }
    updateLeaderboardText(status, message);
    if (resetScroll) {
        list.scrollTop = 0;
        const flags = list.querySelector('#flag-filter-section ul');
        flags.scrollTop = 0;
        // Keep earlier selections in the list, but give a new match room above the keyboard.
        if (query && firstMatch) {
            const tile = firstMatch.closest('li');
            window.lwcKeepPanelFocusVisible(flags, tile);
            window.lwcKeepPanelFocusVisible(list, tile);
        }
    }
    // A checked tile can disappear when unchecked during a different search.
    if (focused?.closest('[data-filter-miss]')) (firstMatch ?? filterSearch).focus({ preventScroll: true });
    return firstMatch;
}

function resetFilterSearch() {
    if (!filterSearch?.value) return;
    filterSearch.value = '';
    filterSidebarChoices(true);
}

filterSearch?.addEventListener('input', () => filterSidebarChoices(true));
sidebar?.querySelector('.sidebar-finder button')?.addEventListener('click', () => {
    resetFilterSearch();
    filterSearch.focus({ preventScroll: true });
});
filterSearch?.addEventListener('keydown', event => {
    if (event.isComposing || event.keyCode === 229) {
        if (event.key === 'Escape') event.stopPropagation();
        return;
    }
    if (event.key === 'Escape' && filterSearch.value) {
        event.preventDefault();
        event.stopPropagation();
        resetFilterSearch();
    } else if (event.key === 'Enter' || event.key === 'ArrowDown') {
        event.preventDefault();
        filterSidebarChoices()?.focus({ preventScroll: true });
    }
});

function clearSidebarFilters(kept = keepLeaderboardSelection(false)) {
    endSelectionReturn();
    selectionReturn = kept;
    resetFilterSearch();
    runtimeRoot.querySelectorAll('input[name="division"], input[name="flag"], input[name="generation"], input[name="exclusiveLeague"], input[name="leagueTrack"]').forEach(input => {
        input.checked = false;
    });

    getRuntimeElementById('group-flags').checked = false;
    const ultimateView = getRuntimeElementById('view-ultimate');
    if (ultimateView) {
        ultimateView.checked = true;
    }

    performFilter({ clearFilters: true });
    if (kept) kept.scrolled = scrollY;
}

function showAllAthletes(pressed = false) {
    const kept = keepLeaderboardSelection(pressed);
    const searchInput = getRuntimeElementById('athleteSearch');
    if (searchInput) {
        searchInput.value = '';
    }

    runtimeRoot.querySelector('.clear-icon')?.classList.remove('visible');
    window.removeAllHighlights(runtimeRoot);
    clearSidebarFilters(kept);
    // The heading above changes with the league. Where the page can scroll,
    // keep the chip under the finger that pressed Clear all. At the top of the
    // homepage the podium comes back above the board: stay there and show it.
    const chip = getRuntimeElementById('restoreLeaderboardSelection');
    if (kept?.y != null && selectionReturn === kept && !chip.hidden && (scrollY > 0 || !window.setHomepagePodiumVisible)) {
        keepLeaderboardControlAt(chip, kept.y);
        requestAnimationFrame(() => { kept.scrolled = scrollY; });
    }
}

function getSelectedLeaderboardState() {
    const viewRadio = runtimeRoot.querySelector('input[name="leaderboardView"]:checked');
    const byFlag = getRuntimeElementById('group-flags')?.checked || false;
    const checked = Array.from(sidebar?.querySelectorAll('input:checked') || []);
    const values = name => checked.filter(input => input.name === name).map(input => input.value);
    return {
        byFlag,
        ordering: window.LwcLeaderboardOrder.getState(),
        divisions: values('division'),
        flags: byFlag ? [] : values('flag').map(getCanonicalFlagName),
        generations: values('generation'),
        exclusiveLeagues: values('exclusiveLeague'),
        leagueTracks: values('leagueTrack'),
        view: viewRadio ? viewRadio.value.toLowerCase() : 'ultimate'
    };
}

function getLeagueTrackLabel(track) {
    return track === 'Professional' ? 'Pro' : track;
}

window.getFullLeaderboardUrlWithCurrentState = function () {
    if (!athleteResultsReady && !renderedLeaderboardSelection) {
        // Before the cohort checkboxes exist, the address still has the
        // complete selection. Forward the same fields as StandingsQuery.
        const params = new URLSearchParams(location.search);
        for (const key of [...params.keys()]) {
            if (!['view', 'group', 'filters', 'search', 'sort', 'dir', 'then', 'thenDir', 'source', 'redact', 'redacted'].includes(key)) params.delete(key);
        }
        const hash = /^#(?:rank-[1-9]\d*$|flag-team-)/.test(location.hash) ? location.hash : '';
        return (params.size ? '/leaderboard?' + params : '/leaderboard') + hash;
    }
    const button = getViewAllAthletesButton();
    if (button?.dataset.useDefaultLeaderboardUrl === 'true') {
        return buildLeaderboardNavigationUrl({ divisions: [], flags: [], generations: [], exclusiveLeagues: [], leagueTracks: [], view: 'ultimate' }, '');
    }

    return buildLeaderboardNavigationUrl(getSelectedLeaderboardState());
};

// Addresses carry a search as it was typed. Reading one back removes an extra
// encoding layer for older links, so only text with its own percent escapes needs it.
function getSearchParamValue(query) {
    try {
        return decodeURIComponent(query) === query ? query : encodeURIComponent(query);
    } catch (_) {
        return query;
    }
}

function buildLeaderboardNavigationUrl(state, searchQuery = getRuntimeElementById('athleteSearch')?.value.trim() || '') {
    const url = new URL(window.location.href);
    url.pathname = '/leaderboard';
    for (const key of ['athlete', 'guessmyage', 'search', 'filters', 'view']) url.searchParams.delete(key);
    if (searchQuery) {
        url.searchParams.set('search', getSearchParamValue(searchQuery));
    }

    const selectedDivisions = state.divisions.map(value => value.toLowerCase());
    const selectedFlags = state.flags.map(getFlagFilterKey);
    const selectedGenerations = state.generations.map(value => value.toLowerCase());
    const selectedExclusiveLeagues = state.exclusiveLeagues.map(value => value.toLowerCase());
    const selectedLeagueTracks = state.leagueTracks.map(value => value.toLowerCase());

    const filters = [
        ...selectedDivisions,
        ...selectedFlags,
        ...selectedGenerations,
        ...selectedExclusiveLeagues,
        ...(selectedLeagueTracks.length === 1 ? selectedLeagueTracks : [])
    ];
    if (filters.length > 0) {
        url.searchParams.set('filters', serializeFiltersParam(filters));
    }

    if (state.byFlag) url.searchParams.set('group', 'flags');
    else url.searchParams.delete('group');
    const currentLeaderboardView = state.view;
    const canonicalLeagueSlug = selectedFlags.length === 0 && filters.length === 1
        ? getCanonicalLeagueSlugForFilter(filters[0])
        : null;
    if (!searchQuery && filters.length === 1 && selectedFlags.length === 1 && currentLeaderboardView === 'ultimate') {
        url.pathname = buildFlagHref(state.flags[0]);
        url.searchParams.delete('filters');
    } else if (!searchQuery && canonicalLeagueSlug && currentLeaderboardView === 'ultimate') {
        url.pathname = `/league/${canonicalLeagueSlug}`;
        url.searchParams.delete('filters');
    } else if (!searchQuery && filters.length === 0 && currentLeaderboardView !== 'ultimate') {
        url.pathname = `/league/${currentLeaderboardView}`;
    } else if (currentLeaderboardView !== 'ultimate') {
        url.searchParams.set('view', currentLeaderboardView);
    }

    window.LwcLeaderboardOrder.writeUrl(url, state.ordering || { sort: 'rank' });
    return `${url.pathname}${url.search}${url.hash}`;
}

// The homepage can display a canonical league or flag address while
// showing only ten rows. An ordinary click on that same address would
// replace the history entry, so Back would skip the homepage entirely.
if (getViewAllAthletesButton()) {
    const standingsLinks = '#viewAllAthletesBtn, #homeStandings';
    let pressedLink;
    window.addEventListener('click', event => {
        pressedLink = null;
        if (event.defaultPrevented || event.button || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        pressedLink = event.target.closest?.(standingsLinks);
        if (pressedLink && /^\/(?:league|flag)\//.test(location.pathname)) {
            writeLeaderboardUrl(getSelectedLeaderboardState(), '', { keepHomepage: true });
        }
    });
    window.lwcReadingState?.capture('lwcHomeStandings', active => {
        // Taps may leave focus elsewhere. Forward may keep it on the link.
        const link = pressedLink || active?.closest(standingsLinks);
        pressedLink = null;
        if (!link) return null;
        const box = link.getBoundingClientRect();
        return box.bottom > 0 && box.top < innerHeight ? { id: link.id, top: window.scrollY } : null;
    });
}

function updateFullLeaderboardLink() {
    const viewAll = getViewAllAthletesButton();
    if (!viewAll) return;
    const url = window.getFullLeaderboardUrlWithCurrentState();
    viewAll.href = url;
    document.getElementById('homeStandings')?.setAttribute('href', url);
}

function getLeaderboardSelectionKey(state = getSelectedLeaderboardState()) {
    return JSON.stringify([state, getRuntimeElementById('athleteSearch')?.value || '']);
}

function updateLeaderboardStructuredData(entries, state) {
    // This partial also powers homepage and profile dialogs. Only a full ranking page
    // has the list as its main subject; never replace a profile's Person with its backdrop.
    if (!document.querySelector('main[data-leaderboard-page="full"]')) return;
    const script = document.getElementById('pageStructuredData');
    if (!script) return;
    try {
        const data = JSON.parse(script.textContent);
        const graph = data['@graph'];
        const page = graph.find(node => node['@type'] === 'CollectionPage');
        if (!page) return;
        if (entries === null) {
            data['@graph'] = graph.filter(node => node['@type'] !== 'ItemList');
            delete page.mainEntity;
            delete page.about;
            updateLeaderboardText(script, JSON.stringify(data).replaceAll('<', '\\u003c'));
            return;
        }
        const siteUrl = 'https://longevityworldcup.com';
        const selectedUrl = new URL(buildLeaderboardNavigationUrl(state), siteUrl);
        const filters = [...state.divisions, ...state.flags, ...state.generations, ...state.exclusiveLeagues,
            ...(state.leagueTracks.length === 1 ? state.leagueTracks : [])].map(value => value.toLowerCase()).sort();
        const encode = value => encodeURIComponent(value).replace(/[!'()*]/g, char => '%' + char.charCodeAt(0).toString(16).toUpperCase());
        const search = getRuntimeElementById('athleteSearch')?.value.trim() || '';
        if (!search && filters.length === 0) {
            selectedUrl.pathname = state.view === 'ultimate' ? '/leaderboard' : '/league/' + state.view;
        }
        const query = [];
        if (selectedUrl.pathname === '/leaderboard') {
            if (filters.length) query.push('filters=' + encode(filters.join(',')));
            if (search) query.push('search=' + encode(search));
            if (state.view !== 'ultimate') query.push('view=' + state.view);
        }
        if (state.byFlag) query.push('group=flags');
        const orderedUrl = new URL(siteUrl + selectedUrl.pathname + (query.length ? '?' + query.join('&') : ''));
        window.LwcLeaderboardOrder.writeUrl(orderedUrl, state.ordering);
        const url = orderedUrl.href;
        const id = url + '#ranking';
        const list = {
            '@type': 'ItemList', '@id': id, url,
            name: document.getElementById('leaderboardTitle')?.textContent.trim() || 'Longevity World Cup rankings',
            itemListOrder: 'https://schema.org/ItemListOrderAscending',
            numberOfItems: entries.length,
            itemListElement: entries.map(({ athlete, rank, flag }, index) => {
                if (flag) return {
                    '@type': 'ListItem', position: index + 1,
                    item: { '@type': 'Thing', name: flag, url: url + '#flag-team-' + getFlagRouteSlug(flag) }
                };
                const athleteUrl = siteUrl + '/athlete/' + encodeURIComponent(athlete.athleteSlug.replaceAll('_', '-').toLowerCase());
                return {
                    '@type': 'ListItem', position: state.ordering.sort === 'rank' ? rank : index + 1,
                    item: { '@type': 'Person', '@id': athleteUrl + '#person', url: athleteUrl, name: athlete.displayName }
                };
            })
        };
        data['@graph'] = graph.filter(node => node['@type'] !== 'ItemList');
        page.mainEntity = { '@id': id };
        page.about = { '@id': id };
        data['@graph'].push(list);
        // textContent never interprets HTML. Escape '<' as well so serialized HTML
        // remains safe if an athlete's public display name contains a script end tag.
        updateLeaderboardText(script, JSON.stringify(data).replaceAll('<', '\\u003c'));
    } catch (error) {
        console.warn('Could not update leaderboard structured data.', error);
    }
}

function buildFlagTeams(entries, view) {
    return window.LwcFlags.buildTeams(entries, view, {
        bortz: [a => a.bortzAgeReduction, a => Number.isFinite(a.bortzAgeReduction), window.compareAthleteRank],
        pheno: [a => a.ageReduction, a => a.hasPhenoRankData && Number.isFinite(a.ageReduction), window.compareAthleteRankPhenoOnly],
        crowd: [a => a.crowdAgeReduction, a => a.crowdCount >= 100 && Number.isFinite(a.crowdAgeReduction), window.compareAthleteRankCrowdAge],
        improvement: [a => a.phenoAgeImprovement, a => Number.isFinite(a.phenoAgeImprovement), window.compareAthleteRankPhenoImprovement],
        'bortz-improvement': [a => a.bortzAgeImprovement, a => Number.isFinite(a.bortzAgeImprovement), window.compareAthleteRankBortzImprovement]
    });
}

function flagEntryUrl(flag, clock) {
    return '/' + clock + '-age?team=' + encodeURIComponent(flag);
}

// Only the worldwide competition can be compared with the new entrant's result.
// A division, generation or track filter can make an already qualified team look incomplete.
function canInviteTeam(state) {
    return ['ultimate', 'pheno', 'bortz'].includes(state.view) && !state.divisions.length &&
        !state.generations.length && !state.exclusiveLeagues.length && state.leagueTracks.length !== 1;
}

function flagInvitationTitle(team) {
    const name = escapeHtml(team.flag);
    return team.top.length === 2 ? `See where ${name} would rank` : `Join ${name}’s team`;
}

function teamInvitation(team, showClock) {
    if (!team || team.rank || !window.LwcFlags.canEnter(team.flag)) return '';
    const clock = team.view === 'bortz' ? 'Bortz Age' : 'Pheno Age';
    const title = flagInvitationTitle(team);
    const detail = showClock ? `${clock} · ${team.top.length}/3 to qualify` : '';
    return `<a class="flag-seat" href="${escapeHtml(flagEntryUrl(team.flag, team.view))}">
        <span class="flag-athlete-rank" aria-hidden="true">${team.top.length + 1}</span>
        <span class="flag-seat-portrait" aria-hidden="true"><i class="fa-solid fa-plus"></i></span>
        <span class="flag-seat-copy"><strong>${showClock ? title : 'You?'}</strong><small>${detail || title}</small></span>
        <i class="fa-solid fa-arrow-right" aria-hidden="true"></i></a>`;
}

function flagPageInvitation(teams) {
    const [first, second] = teams;
    if (!second || first.top.length !== second.top.length) return teamInvitation(first, true);
    if (!window.LwcFlags.canEnter(first.flag)) return '';
    const name = escapeHtml(first.flag);
    const options = teams.map(team => {
        const label = team.view === 'bortz' ? 'Bortz Age' : 'Pheno Age';
        return `<a href="${escapeHtml(flagEntryUrl(first.flag, team.view))}">${label} <i class="fa-solid fa-arrow-right" aria-hidden="true"></i></a>`;
    });
    return `<div class="flag-clock-choice" role="group" aria-label="${name} · ${first.top.length}/3 to qualify">
        <strong>${flagInvitationTitle(first)}</strong>
        <div>${options.join('')}</div></div>`;
}

function flagTeamIconMarkup(flag) {
    const icon = getFlagIconCode(flag);
    return icon ? `<span class="fi fi-${icon}"></span>` : '<i class="fas fa-flag"></i>';
}

// An open team leads on to its own board, where the rest of its athletes are.
function flagTeamBoardLink(team, state) {
    const board = { ...state, byFlag: false, flags: [team.flag] };
    const href = buildLeaderboardNavigationUrl(board, '').split('#')[0];
    return `<a class="flag-team-board" href="${escapeHtml(href)}"><span class="flag-team-icon" aria-hidden="true">${flagTeamIconMarkup(team.flag)}</span>
        <span>${escapeHtml(buildLeaderboardPresentation(board).leagueTitle)}</span><i class="fa-solid fa-arrow-right" aria-hidden="true"></i></a>`;
}

function flagTeamsForField(field, view) {
    if (!flagTeamsByField.has(field)) flagTeamsByField.set(field, buildFlagTeams(field, view));
    return flagTeamsByField.get(field);
}

function flagExtent(team) {
    const gains = team.values.reduce((sum, value) => sum + Math.max(0, -value), 0);
    const losses = team.values.reduce((sum, value) => sum + Math.max(0, value), 0);
    return Math.max(gains, losses);
}

// A filtered result, the homepage preview and a country's own board all
// measure the same three contributions against the full field on that clock.
function flagScales(teams) {
    const scales = new Map();
    for (const team of teams) scales.set(team.view, Math.max(scales.get(team.view) || 0, flagExtent(team)));
    return scales;
}

function updateFlagStanding(state, getFieldEntries) {
    if (!fullLeaderboard) return;
    let standing = getRuntimeElementById('flagStanding');
    const key = !state.byFlag && state.flags.length === 1 && getFlagRouteSlug(state.flags[0]);
    const field = key && getFieldEntries({ ...state, flags: [] });
    const teams = field && flagTeamsForField(field, state.view);
    const team = teams && teams.find(candidate => candidate.key === key);
    if (!team) {
        standing?.remove();
        return;
    }
    const nations = buildLeaderboardNavigationUrl({ ...state, flags: [], byFlag: true }, '').split('#')[0];
    const href = `${nations}#flag-team-${team.key}`;
    const score = team.rank ? `${team.score > 0 ? '+' : ''}${team.score.toFixed(2)}` : `${team.top.length}/3`;
    const label = team.rank ? 'years total' : 'to qualify';
    const name = `${team.rank || 'Unranked'}. ${team.flag} · ${score} ${label}`;
    const portraits = team.top.map(getAthletePortraitUrl);
    const unit = `${100 / (flagScales(teams).get(team.view) || 1)}%`;
    if (!standing) {
        standing = document.createElement('a');
        standing.id = 'flagStanding';
        standing.className = 'flag-standing';
        getRuntimeElementById('leaderboardSelectionSummary').after(standing);
    }
    if (standing.getAttribute('href') !== href) standing.setAttribute('href', href);
    if (standing.style.getPropertyValue('--lwc-unit') !== unit) standing.style.setProperty('--lwc-unit', unit);
    // Keep the server's portraits and medal in place when the API confirms
    // them. In particular, sorting the athletes doesn't replay the team.
    const images = standing.querySelectorAll('.flag-standing-faces img');
    if (standing.getAttribute('aria-label') !== name || standing.dataset.clock !== team.view ||
        portraits.some((src, i) => images[i]?.getAttribute('src') !== src)) {
        standing.dataset.clock = team.view;
        standing.setAttribute('aria-label', name);
        standing.innerHTML = `<span class="flag-standing-rank" data-rank="${team.rank || ''}">${team.rank || '—'}</span>
            <span class="flag-standing-icon" aria-hidden="true">${flagTeamIconMarkup(team.flag)}</span>
            <span class="flag-standing-strip" aria-hidden="true">${team.values.map(() => '<i></i>').join('')}</span>
            <span class="flag-standing-faces" aria-hidden="true">${portraits.map(src => `<img src="${escapeHtml(src)}" alt="" loading="lazy">`).join('')}</span>
            <span class="flag-standing-score">${score} <small>${label}</small></span>
            <i class="fa-solid fa-arrow-right" aria-hidden="true"></i>`;
    }
    standing.querySelectorAll('.flag-standing-faces img').forEach((img, i) => wirePortraitFallback(img, team.top[i]));
    let gainEnd = 0;
    let debtStart = flagExtent(team);
    standing.querySelectorAll('.flag-standing-strip > i').forEach((piece, index) => {
        const value = team.values[index];
        if (value > 0) debtStart -= value;
        piece.toggleAttribute('data-debt', value > 0);
        piece.style.setProperty('--lwc-start', String(value > 0 ? Math.max(0, debtStart) : gainEnd));
        piece.style.setProperty('--lwc-span', String(Math.abs(value)));
        if (value < 0) gainEnd -= value;
    });
}

// Leave navigation to the browser. Remember which link to focus even when
// Back has to reload a document whose open country isn't in the URL.
runtimeRoot.addEventListener('click', event => {
    if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    const link = event.target.closest?.('.flag-team-board, #flagStanding');
    if (!link) return;
    const flagReturn = { url: location.href, team: link.closest('.flag-team')?.id, scroll: window.scrollY };
    history.replaceState({ ...history.state, flagReturn }, '');
});

function revealFlagTeam() {
    if (!location.hash.startsWith('#flag-team-')) return;
    let target;
    try {
        target = decodeURIComponent(location.hash.slice(1));
    } catch {
        // An incomplete escape is not a team link.
        return;
    }
    const team = getRuntimeElementById(target);
    if (!team?.matches('.flag-team') || !getRuntimeElementById('group-flags')?.checked) return;
    const summary = team.querySelector('summary');
    if (!team.open) {
        if (window.LwcDisclosure) window.LwcDisclosure.toggle(team, true);
        else team.open = true;
    }
    summary.scrollIntoView({ block: 'center', behavior: 'instant' });
    summary.focus({ preventScroll: true });
}

function restoreFlagLink() {
    // Keep the return point on this history entry for repeated Back/Forward.
    const { flagReturn } = history.state;
    const team = flagReturn.team && getRuntimeElementById(flagReturn.team);
    const link = flagReturn.team ? team?.querySelector('.flag-team-board') : getRuntimeElementById('flagStanding');
    if (!link) return;
    if (team) team.open = true;
    link.focus({ preventScroll: true });
    window.scrollTo({ top: flagReturn.scroll, behavior: 'instant' });
}

function updateFlagPageInvitation(state, query, getFieldEntries) {
    const slot = getRuntimeElementById('flagPageInvitation');
    if (!slot) return;
    let invitation = '';
    if (!query && !state.byFlag && state.flags.length === 1 && canInviteTeam(state)) {
        const entries = getFieldEntries(state);
        // Profiles link to the flag's Ultimate page. Prefer the team nearest
        // qualification, even when its other clock has a complete trio.
        const clocks = state.view === 'ultimate' ? ['pheno', 'bortz'] : [state.view];
        const eligible = clocks.flatMap(clock => buildFlagTeams(entries, clock))
            .filter(team => !team.rank)
            .sort((a, b) => b.top.length - a.top.length);
        invitation = flagPageInvitation(eligible);
    }
    if (slot._invitation !== invitation) {
        slot._invitation = invitation;
        slot.innerHTML = invitation;
        slot.hidden = !invitation;
    }
}

let selectableFlags;
async function offerFirstFlag(container, state, query, cohort) {
    if (!canInviteTeam(state) || query.length < 3) return;
    const key = getFlagFilterKey(query);
    if (cohort.some(team => getFlagFilterKey(team.flag) === key)) return;
    selectableFlags ??= fetch('/api/data/flags').then(async response => {
        if (!response.ok) throw new Error('Flag directory unavailable');
        const flags = await response.json();
        return new Map(flags.map(name => [getFlagFilterKey(name), getCanonicalFlagName(name)]));
    }).catch(() => { selectableFlags = null; });
    const flag = (await selectableFlags)?.get(key);
    if (!flag || !window.LwcFlags.canEnter(flag) || !container.isConnected) return;
    const current = getSelectedLeaderboardState();
    if (!current.byFlag || !canInviteTeam(current) || current.view !== state.view ||
        getRuntimeElementById('athleteSearch').value.trim() !== query || container.querySelector('.flag-first')) return;
    const clock = state.view === 'bortz' ? 'bortz' : 'pheno';
    const name = escapeHtml(flag);
    const first = document.createElement('div');
    first.className = 'flag-first';
    first.setAttribute('role', 'status');
    first.innerHTML = `${window.LwcFlags.renderFlagIcon(flag)}
        <strong>Start ${name}’s ${clock === 'pheno' ? 'Pheno' : 'Bortz'} Age team</strong>
        <a href="${escapeHtml(flagEntryUrl(flag, clock))}">Represent ${name} <i class="fa-solid fa-arrow-right" aria-hidden="true"></i></a>`;
    // An athlete's name or bio can match an unrepresented country. Keep those results too.
    container.querySelector('.flag-empty')?.remove();
    container.prepend(first);
    scheduleLeaderboardTableHeightSync();
}

function renderFlagTeams(teams, state, cohort, searchOnly, revisedSearch) {
    const view = state.view;
    const invitations = canInviteTeam(state);
    const scales = flagScales(cohort);
    const container = getRuntimeElementById('flagLeaderboard');
    const focused = document.activeElement;
    const focusedTeam = focused?.closest?.('.flag-team');
    const focusedHref = focused?.closest?.('.flag-athlete-link, .flag-seat, .flag-team-board')?.getAttribute('href');
    const existingTeams = new Map([...container.querySelectorAll('.flag-team')].map(element => [element.id, element]));
    const existingHeadings = new Map([...container.querySelectorAll('.flag-section-heading')].map(element => [element.textContent, element]));
    const open = new Set([...container.querySelectorAll('details[open]')].map(element => element.id));
    const labels = { bortz: 'Bortz Age', pheno: 'Pheno Age', crowd: 'Crowd Age', improvement: 'Pheno Improvement', 'bortz-improvement': 'Bortz Improvement' };
    const signed = (number, decimals) => `${number > 0 ? '+' : ''}${number.toFixed(decimals)}`;
    let previousSection = '';
    const template = document.createElement('template');
    function reconcileTeam(incoming) {
        const existing = existingTeams.get(incoming.id);
        if (!existing) {
            incoming._flagMarkup = incoming.innerHTML;
            return incoming;
        }
        // Keep the disclosure and summary themselves stable during hydration,
        // retries and filtering. Unchanged cards also retain portrait fallbacks.
        const nextMarkup = incoming.innerHTML;
        if (existing._flagMarkup !== nextMarkup) {
            for (const selector of ['summary', '.flag-team-athletes']) {
                const currentPart = existing.querySelector(selector);
                const nextPart = incoming.querySelector(selector);
                for (const attribute of nextPart.attributes) currentPart.setAttribute(attribute.name, attribute.value);
                currentPart.replaceChildren(...nextPart.childNodes);
            }
            existing.querySelector('.flag-seat')?.remove();
            const seat = incoming.querySelector('.flag-seat');
            if (seat) existing.append(seat);
            existing.querySelector('.flag-team-board')?.remove();
            existing.append(incoming.querySelector('.flag-team-board'));
            existing._flagMarkup = nextMarkup;
        }
        existing.className = incoming.className;
        if (existing.style.getPropertyValue('--lwc-unit') !== incoming.style.getPropertyValue('--lwc-unit'))
            existing.style.setProperty('--lwc-unit', incoming.style.getPropertyValue('--lwc-unit'));
        existing.dataset.clock = incoming.dataset.clock;
        existing.dataset.flag = incoming.dataset.flag;
        return existing;
    }
    const nextChildren = [];
    for (const team of teams) {
        const id = `flag-team-${team.key}`;
        const icon = getFlagIconCode(team.flag);
        const section = team.rank ? view === 'ultimate' ? team.view : '' : 'incomplete';
        const isAmateur = section === 'pheno';
        const heading = isAmateur && previousSection === 'bortz'
            ? '<h3 class="flag-section-heading tier-separator tier-separator-cell" aria-label="Start of Amateur track (Pheno Age) section"><span class="tier-separator-label">Amateur track |<a href="https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/pheno-age.pdf" target="_blank" rel="noopener" class="tier-separator-link">Pheno Age</a></span></h3>'
            : section === 'incomplete' && section !== previousSection ? '<h3 class="flag-section-heading">Incomplete teams</h3>' : '';
        previousSection = section;
        if (heading) {
            template.innerHTML = heading;
            const header = template.content.firstElementChild;
            nextChildren.push(existingHeadings.get(header.textContent) || header);
        }
        if (searchOnly && flagSearchRows.has(id)) {
            nextChildren.push(flagSearchRows.get(id));
            continue;
        }
        template.innerHTML = `<details class="flag-team${isAmateur ? ' tier-amateur' : ''}" id="${escapeHtml(id)}" data-clock="${team.view}" data-flag="${escapeHtml(team.flag)}" style="--lwc-unit:${100 / (scales.get(team.view) || 1)}%" ${open.has(id) ? 'open' : ''}>
            <summary title="${labels[team.view]}"><span class="flag-team-rank" data-rank="${team.rank || ''}" aria-label="${team.rank ? `Rank ${team.rank}` : 'Unranked'}">${team.rank || '—'}</span>
            <span class="flag-team-name"><span class="flag-team-icon" aria-hidden="true">${icon ? `<span class="fi fi-${icon}"></span>` : '<i class="fas fa-flag"></i>'}</span><span>${escapeHtml(team.flag)}</span></span>
            <span class="flag-team-portraits" aria-hidden="true">${team.top.map(a => `<img src="${escapeHtml(getAthletePortraitUrl(a))}" data-athlete-name="${escapeHtml(a.displayName)}" alt="" loading="lazy">`).join('')}</span>
            <span class="flag-team-score">${team.rank ? signed(team.score, 2) : `${team.top.length}/3`} <small>${team.rank ? 'years total' : 'to qualify'}</small></span><span class="flag-team-chevron" aria-hidden="true">⌄</span></summary>
            <ol class="flag-team-athletes" aria-label="Top ${labels[team.view]} athletes for ${escapeHtml(team.flag)}">${team.top.map((a, index) => `<li data-delta="${team.values[index]}"><a class="flag-athlete-link" href="${escapeHtml(getAthleteProfileHref(a))}"><span class="flag-athlete-rank" title="Rank within this team">${index + 1}</span><img src="${escapeHtml(getAthletePortraitUrl(a))}" alt="" loading="lazy"><span class="flag-athlete-name">${escapeHtml(a.displayName)}<small>${hasBortzRankData(a) ? 'Pro' : 'Amateur'}</small></span><span class="flag-athlete-metric">${signed(team.values[index], 1)} <small>years</small></span></a></li>`).join('')}</ol>${invitations ? teamInvitation(team, view === 'ultimate') : ''}${flagTeamBoardLink(team, state)}</details>`;
        const row = reconcileTeam(template.content.firstElementChild);
        row.addEventListener('toggle', scheduleLeaderboardTableHeightSync);
        row.querySelectorAll('.flag-team-portraits img').forEach((img, i) => wirePortraitFallback(img, team.top[i]));
        row.querySelectorAll('.flag-athlete-link img').forEach((img, i) => wirePortraitFallback(img, team.top[i]));
        flagSearchRows.set(id, row);
        nextChildren.push(row);
    }
    if (!teams.length) {
        let empty = container.querySelector('.flag-empty:not([aria-busy="true"])');
        if (empty) window.LwcEmptyState?.decorate(empty, 'flag', revisedSearch);
        else {
            empty = document.createElement('p');
            empty.className = 'flag-empty';
            empty.innerHTML = '<span>No flags match this leaderboard.</span>';
        }
        syncEmptyResultAction(empty, cohort.length);
        nextChildren.push(empty);
    }
    // Drop departing teams first. Moving the survivors ahead of them would
    // restart their animations and discard focus even when the order is stable.
    const retainedChildren = new Set(nextChildren);
    for (const child of [...container.children]) {
        if (!retainedChildren.has(child)) child.remove();
    }
    nextChildren.forEach((element, index) => {
        if (container.children[index] !== element) container.insertBefore(element, container.children[index] || null);
    });
    if (focusedTeam && document.activeElement !== focused) {
        const retained = existingTeams.get(focusedTeam.id);
        const matchingLink = retained?.isConnected && focusedHref
            ? [...retained.querySelectorAll('.flag-athlete-link, .flag-seat, .flag-team-board')].find(link => link.getAttribute('href') === focusedHref)
            : null;
        const focusTarget = focused.isConnected ? focused : matchingLink || (retained?.isConnected ? retained.querySelector('summary') : getRuntimeElementById('athleteSearch'));
        focusTarget?.focus({ preventScroll: true });
    }
    window.LwcDisclosure?.refresh(container);
}

const leaderboardRowAnimations = new Map();
const leaderboardReducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
function finishLeaderboardRowMotion() {
    leaderboardRowAnimations.forEach(animation => animation.cancel());
    leaderboardRowAnimations.clear();
}
window.matchMedia(leaderboardReducedMotion.media).addEventListener('change', finishLeaderboardRowMotion);
window.addEventListener('pagehide', finishLeaderboardRowMotion);

function captureLeaderboardRowMotion() {
    if (!window.LwcMotion?.enabled() || document.hidden) {
        finishLeaderboardRowMotion();
        return null;
    }
    const rows = Array.from(getRuntimeElementById('leaderboardColumns').parentElement.tBodies[0].rows)
        .filter(row => row.style.display !== 'none');
    // Measure the old viewport before changing any labels, ranks or filters.
    // Large ranking changes get a short directional cue in their new slot:
    // crossing whole rows (or leaving copies over new results) obscures names.
    const style = getComputedStyle(document.documentElement);
    const durationText = style.getPropertyValue('--lwc-motion-base').trim();
    const duration = parseFloat(durationText) * (durationText.endsWith('ms') ? 1 : 1000) || 200;
    const easing = style.getPropertyValue('--lwc-ease-standard').trim() || 'ease';
    const before = new Map(rows.map((row, index) => [row, index]));
    const visibleSlots = [];
    const height = innerHeight;
    for (const [index, row] of rows.entries()) {
        const box = row.getBoundingClientRect();
        if (box.top >= height) break;
        if (box.height && box.bottom > 0) visibleSlots.push(index);
    }
    finishLeaderboardRowMotion();
    return { before, duration, easing, first: visibleSlots[0], last: visibleSlots.at(-1) };
}

function moveLeaderboardRows(mutate, motion) {
    const next = mutate().filter(row => row.style.display !== 'none');
    if (!motion || motion.first === undefined) return;
    // Slot order supplies the direction without forcing layout halfway through
    // the update. The browser can lay out rows and counts together.
    const { before, duration, easing, first, last } = motion;
    for (let index = first; index <= Math.min(last, next.length - 1); index++) {
        const row = next[index];
        if (typeof row.animate !== 'function') continue;
        const previous = before.get(row);
        if (previous === index) continue;
        const offset = previous === undefined ? 4 : Math.sign(previous - index) * 4;
        const animation = row.animate([
            { translate: `0 ${offset}px`, opacity: previous === undefined ? .8 : 1 },
            { translate: '0 0', opacity: 1 }
        ], { duration, easing });
        leaderboardRowAnimations.set(row, animation);
        const release = () => {
            if (leaderboardRowAnimations.get(row) === animation) leaderboardRowAnimations.delete(row);
        };
        void animation.finished.then(release, release);
    }
}

const leaderboardSearchCache = new WeakMap();

function leaderboardSearchEntry(athlete, saved) {
    const guess = saved?.value;
    const exact = saved?.exact;
    const badges = athlete.Badges || athlete.badges;
    const cached = leaderboardSearchCache.get(athlete);
    if (cached && cached.guess === guess && cached.exact === exact && cached.badges === badges) return cached;
    const badgeParts = window.LwcBadges.searchParts(athlete, guess, exact);
    const text = window.normalizeString([athlete.name, athlete.displayName, badgeParts.join(' '), athlete.mediaContact,
        athlete.flag, athlete.canonicalFlag, athlete.why].join(' '));
    const entry = { guess, exact, badges, badgeParts, text };
    leaderboardSearchCache.set(athlete, entry);
    return entry;
}

// The phone layout already renders rows as individual grids. Keep a large
// ranked field laid out while a short search uses its own row group. Moving
// the matching cells preserves links, portrait state and badge handlers.
// Inserting rows into the ranked group instead invalidates every following
// striped row. Fixed or estimated row heights break wrapped names and zoom.
const phoneRows = window.matchMedia('(max-width:480px)');
const canSuspendRows = CSS.supports('content-visibility', 'hidden') && !!window.IntersectionObserver;
let searchBoard = null;

// For large matches keep the ranked grid in place. Explanations are local to
// each athlete. Only decorate nearby rows to avoid measuring on every keystroke.
const nearbyRows = new Set();
let broadSearch = null;
const nearbyObserver = window.IntersectionObserver && new IntersectionObserver(changes => {
    for (const { target, isIntersecting } of changes) {
        if (!isIntersecting) {
            nearbyRows.delete(target);
            continue;
        }
        nearbyRows.add(target);
        broadSearch?.decorate(target);
    }
}, { rootMargin: '80px 0px' });

function restoreBroadSearch() {
    if (!broadSearch) return;
    for (const row of broadSearch.excluded) row.removeAttribute('aria-hidden');
    for (const row of broadSearch.decorated) row.removeAttribute('data-search-stripe');
    clearSearchReasons(broadSearch.body);
    broadSearch = null;
}

function filterRankedRows(body, rows, entries, terms, similarNames, view, matchesFlag) {
    const matches = new Map(entries.map((entry, index) => [rows.get(entry.athlete.name), index]));
    const excluded = new Set();
    const separator = body.querySelector('.tier-separator');
    const split = separator && !separator.hidden ? entries.findIndex(e => !Number.isFinite(e.athlete.bortzAgeReduction)) : -1;
    if (separator && !separator.hidden && split <= 0) excluded.add(separator);
    rows.forEach(row => {
        if (row.style.display !== 'none' && !matches.has(row)) excluded.add(row);
    });
    for (const row of broadSearch?.excluded ?? []) {
        if (!excluded.has(row)) row.removeAttribute('aria-hidden');
    }
    for (const row of excluded) {
        if (!broadSearch?.excluded.has(row)) row.setAttribute('aria-hidden', 'true');
    }
    const near = [];
    const decorated = new Set();
    const takeMatch = row => {
        const index = matches.get(row);
        if (index === undefined) return;
        matches.delete(row);
        decorated.add(row);
        // Counting exclusions in :nth-child would invalidate every sibling.
        const position = index + 1 + (split > 0 && index >= split ? 1 : 0);
        const stripe = position % 2 === 0 ? 'even' : 'odd';
        if (row.dataset.searchStripe !== stripe) row.dataset.searchStripe = stripe;
        return entries[index];
    };
    // At enlarged text sizes the controls alone can fill the viewport.
    // Always have the first result ready before the reader scrolls to it.
    near.push(takeMatch(rows.get(entries[0].athlete.name)));
    for (const row of nearbyRows) {
        const entry = takeMatch(row);
        if (entry) near.push(entry);
    }
    for (const row of broadSearch?.decorated ?? []) {
        if (!decorated.has(row)) row.removeAttribute('data-search-stripe');
    }
    highlightAthleteRows(near, rows, similarNames, terms);
    markSearchReasons(terms, near, view, matchesFlag, rows);
    broadSearch = { body, excluded, decorated, decorate(row) {
        const entry = takeMatch(row);
        if (!entry) return;
        const name = row.querySelector('.athlete-name');
        if (name) {
            highlightName(name, similarNames.get(entry.athlete) || terms);
            if (name._nameHighlights) highlightedNames.add(name);
        }
        markSearchReasons(terms, [entry], view, matchesFlag, rows, row);
    } };
}

function showSearchRows(base, original, entries) {
    if (!searchBoard) {
        base.setAttribute('data-search-paused', '');
        base.setAttribute('aria-hidden', 'true');
        searchBoard = { base, original, results: base.parentElement.tBodies[1], rows: new Map() };
    }
    // Keep the result group bounded by the current query, even when someone
    // replaces the name repeatedly without clearing the input in between.
    const { rows } = searchBoard;
    const keep = new Set(entries.map(entry => entry.athlete.name));
    for (const [name, row] of rows) {
        if (keep.has(name)) continue;
        clearSearchReasons(row);
        returnAthleteCells(original.get(name), row, name);
        rows.delete(name);
        row.remove();
    }
    for (const { athlete } of entries) {
        if (rows.has(athlete.name)) continue;
        const source = original.get(athlete.name);
        const row = source.cloneNode(false);
        row.removeAttribute('data-lb-moved');
        if (source.nextElementSibling) row.setAttribute('data-ranked-divider', '');
        source.removeAttribute('id');
        source.removeAttribute('data-athlete-name');
        row.append(...source.cells);
        rows.set(athlete.name, row);
    }
}

function returnAthleteCells(source, row, name) {
    source.append(...row.cells);
    source.id = 'rank-' + source.dataset.rank;
    source.dataset.athleteName = name;
}

function restoreRankedRows() {
    if (!searchBoard) return;
    const { base, results, original, rows } = searchBoard;
    closeSearchReason();
    if (results.querySelector('.search-reason, .is-search-hit, .is-search-value')) clearSearchReasons(results);
    for (const [name, row] of rows) returnAthleteCells(original.get(name), row, name);
    results.replaceChildren();
    base.removeAttribute('data-search-paused');
    base.removeAttribute('aria-hidden');
    searchBoard = null;
}

function metricSearchText(entry, view) {
    return entry.metricSearchText ??= normalizeSearchText(getMetricSearchParts(entry, view).map(part => part.value).join(' '));
}

function performFilter({ updateUrl = true, orderingOnly = false, animateLeague = false, clearFilters = false, searchOnly = false, revisedSearch = false, resetSearch = false } = {}) {
    // Immediate filter changes already consume the current query. A stale timer
    // must not rewrite a profile URL opened from those freshly filtered rows.
    debouncedFilter.cancel();
    if (!searchOnly && !orderingOnly) refreshRankingIndicator?.();
    const searchInput = getRuntimeElementById('athleteSearch');
    if (!athleteResultsReady && !renderedLeaderboardSelection) {
        if (resetSearch) searchInput.value = '';
        if (!searchOnly) window.LwcLeaderboardOrder.syncControls();
        // The visible clock, group, and search controls are already usable. The
        // cohort checkboxes only exist after the directory arrives, so their
        // original route must survive an early edit (and a retry or reload).
        if (updateUrl) {
            const url = new URL(location.href);
            const view = runtimeRoot.querySelector('input[name="leaderboardView"]:checked')?.value || 'ultimate';
            const group = getRuntimeElementById('group-flags').checked;
            const search = searchInput.value.trim();
            const route = getLeagueRouteState(url.pathname);
            if (clearFilters) url.searchParams.delete('filters');
            if ((route.view && route.view !== view) || (clearFilters && route.filterLabel)
                || ((clearFilters || group) && getFlagRouteState(url.pathname).flagKey)) {
                url.pathname = originalLeaguelessURL.pathname;
            }
            if (view === 'ultimate' || url.pathname === `/league/${view}`) url.searchParams.delete('view');
            else url.searchParams.set('view', view);
            if (group) url.searchParams.set('group', 'flags');
            else url.searchParams.delete('group');
            if (search) url.searchParams.set('search', getSearchParamValue(search));
            else url.searchParams.delete('search');
            history.replaceState(history.state || {}, '', url);
            pendingLeaderboardEdits = true;
            showPendingLeaderboardCount();
            const button = getViewAllAthletesButton();
            if (button) {
                // The published counts belong to the selection we just left.
                setViewAllLabel(button, true);
                document.getElementById('homeStandingsCount')?.replaceChildren();
            }
        }
        if (updateUrl || orderingOnly) updateFullLeaderboardLink();
        return;
    }
    // Sorting a phone search returns to the regular row group. Reapply its
    // explanations there, including when the matched athletes are unchanged.
    if (orderingOnly && (searchBoard || broadSearch)) leaderboardOrderingSnapshot = null;
    if (!searchOnly || !leaderboardOrderingSnapshot) {
        restoreBroadSearch();
        restoreRankedRows();
    }
    if (!searchOnly) {
        leaderboardSearchFields.clear();
        filterCountSections = null;
        flagSearchRows.clear();
    }
    const phoneSearch = searchOnly && !includePodiumGlobal && phoneRows.matches;
    const rowMotion = renderedLeaderboardSelection && !phoneSearch ? captureLeaderboardRowMotion() : null;
    const selectedState = getSelectedLeaderboardState();
    // Keep the visitor's spelling in history. Only matching ignores case and accents.
    const search = resetSearch ? '' : searchInput.value.trim();
    const query = window.normalizeString(search);
    // Chromium reads scroll geometry when it updates history. Clearing the
    // field first would lay out the old results with an empty input, then
    // lay out the restored rankings again.
    if (updateUrl) writeLeaderboardUrl(selectedState, search);
    if (resetSearch && searchInput.value) searchInput.value = '';
    const filterKey = JSON.stringify({ ...selectedState, ordering: undefined, search: searchInput.value });
    const podium = includePodiumGlobal && runtimeRoot.querySelector('.podium');
    const showPodium = includePodiumGlobal && !hasActiveLeaderboardState(selectedState);
    if (boardArrival && !showPodium) boardArrival = null;
    let boardGliding = false;
    if (window.setHomepagePodiumVisible) {
        boardGliding = window.setHomepagePodiumVisible(showPodium, Boolean(renderedLeaderboardSelection && (updateUrl || orderingOnly)));
    } else if (podium) {
        podium.style.display = showPodium ? 'flex' : 'none';
    }
    const orderingSnapshot = orderingOnly && !selectedState.byFlag && leaderboardOrderingSnapshot?.athletes === athleteResults
        && leaderboardOrderingSnapshot.key === filterKey ? leaderboardOrderingSnapshot : null;
    if (!orderingSnapshot && !searchOnly) syncFlagFilters(selectedState.byFlag);
    const selectedDivisions = selectedState.divisions.map(value => value.toLowerCase());
    const selectedFlags = selectedState.flags.map(getFlagFilterKey);
    const selectedGenerations = selectedState.generations.map(value => value.toLowerCase());
    const selectedExclusiveLeagues = selectedState.exclusiveLeagues.map(value => value.toLowerCase());
    const selectedLeagueTracks = selectedState.leagueTracks;
    const leagueTrackFilterActive = selectedLeagueTracks.length === 1;

    // Get leaderboard view (ultimate | bortz | pheno | improvement | bortz-improvement | crowd)
    const currentLeaderboardView = selectedState.view;
    runtimeRoot.querySelector('.leaderboard')?.classList.toggle('leaderboard--flags', selectedState.byFlag);
    if (!searchOnly) {
        const searchLabel = selectedState.byFlag ? flagSearchLabel : 'Search athletes';
        searchInput.placeholder = selectedState.byFlag ? flagSearchHint : 'Search';
        searchInput.setAttribute('aria-label', searchLabel);
        runtimeRoot.querySelector('label[for="athleteSearch"]').textContent = searchLabel;
    }
    if (!orderingSnapshot && !searchOnly) {
        syncAgingClockFilters(currentLeaderboardView);
        updateActiveFilterSections();
        updateRankingExplanation(currentLeaderboardView, selectedState.byFlag);
    }

    const hasBortz = (a) => a.bortzAgeReduction != null && Number.isFinite(a.bortzAgeReduction);
    const hasCrowdAge = (a) => a.crowdCount >= CROWD_AGE_LEADERBOARD_MINIMUM_GUESS_COUNT && Number.isFinite(a.crowdAgeReduction);
    const hasPhenoImprovement = (a) => Number.isFinite(a.phenoAgeImprovement);
    const hasBortzImprovement = (a) => Number.isFinite(a.bortzAgeImprovement);

    const getMetricValueForView = (athlete, view) => {
        if (view === 'crowd') {
            return athlete.crowdAgeReduction;
        }

        if (view === 'improvement') {
            return athlete.phenoAgeImprovement;
        }

        if (view === 'bortz-improvement') {
            return athlete.bortzAgeImprovement;
        }

        if (view === 'pheno') {
            return athlete.ageReduction;
        }

        return getDisplayAgeReductionValue(athlete);
    };

    const formatMetric = (value, rounded, index) => {
        const score = rounded[index];
        if (score == null) return '';

        const tied = tiedMetric(rounded, index);
        const prefix = value > 0 ? '+' : '';
        return `${prefix}${tied ? value.toFixed(2) : score} years`;
    };

    const metricHeader = getRuntimeElementById('leaderboardMetricHeader');
    const metricLabel = window.LwcLeaderboardOrder.metricLabelFor(currentLeaderboardView);
    if (metricHeader && metricHeader.textContent !== metricLabel) {
        metricHeader.textContent = metricLabel;
    }
    if (!searchOnly) window.LwcLeaderboardOrder.sync(selectedState.ordering, selectedState.byFlag, metricLabel);

    // Cache each view's order for both the table and proposed sidebar selections.
    const athletesByView = new Map([['ultimate', athleteResults]]);
    const getAthletesForView = (view) => {
        if (!athletesByView.has(view)) {
            const definitions = {
                bortz: [hasBortz, window.compareAthleteRank],
                pheno: [() => true, window.compareAthleteRankPhenoOnly],
                improvement: [hasPhenoImprovement, window.compareAthleteRankPhenoImprovement],
                'bortz-improvement': [hasBortzImprovement, window.compareAthleteRankBortzImprovement],
                crowd: [hasCrowdAge, window.compareAthleteRankCrowdAge]
            };
            const [eligible, compare] = definitions[view];
            athletesByView.set(view, athleteResults.filter(eligible).sort(compare));
        }
        return athletesByView.get(view);
    };

    const searchTerms = query.split(/\s+/).filter(term => term.length > 0);
    const uniqueSearchTerms = [...new Set(searchTerms)];
    // Use the same flag identities as the league filters. Match a whole alias
    // ("United States of America") or one term beside a name ("USA Blondin").
    const queryFlag = getFlagFilterKey(query);
    const termFlags = new Map(uniqueSearchTerms.map(term => [term, getFlagFilterKey(term)]));
    const matchesFlag = (key, term) => !!key && (key === queryFlag || key === termFlags.get(term));

    const showAll = uniqueSearchTerms.length === 0;

    const searchTextByAthlete = new Map();
    const unmatchedTerms = new Map();
    if (uniqueSearchTerms.length && !orderingSnapshot) {
        const guesses = window.LwcGuessState?.getMany(athleteResults);
        athleteResults.forEach((athlete, index) => {
            const entry = leaderboardSearchEntry(athlete, guesses?.[index]);
            searchTextByAthlete.set(athlete, entry.text);
            // Name, flag and badge matches are identical across all the
            // proposed sidebar cohorts. Only rank and metric depend on the field.
            unmatchedTerms.set(athlete, uniqueSearchTerms.filter(term =>
                !entry.text.includes(term) && !matchesFlag(athlete.flagFilterKey, term)));
        });
    }

    const cohortFilter = state => {
        const divisions = state.divisions.map(value => value.toLowerCase());
        const flags = state.flags.map(getFlagFilterKey);
        const generations = state.generations.map(value => value.toLowerCase());
        const exclusiveLeagues = state.exclusiveLeagues.map(value => value.toLowerCase());
        const trackActive = state.leagueTracks.length === 1;
        return athlete =>
            (!trackActive || athleteTrack(athlete) === state.leagueTracks[0]) &&
            (!divisions.length || divisions.includes(athlete.division.toLowerCase())) &&
            (!flags.length || flags.includes(athlete.flagFilterKey)) &&
            (!generations.length || generations.includes(athlete.generation.toLowerCase())) &&
            (!exclusiveLeagues.length || exclusiveLeagues.includes((athlete.exclusiveLeague || '').toLowerCase()));
    };
    const flagsByView = new Map();
    const candidates = state => {
        const athletes = getAthletesForView(state.view);
        if (state.flags.length !== 1) return athletes;
        // The sidebar asks for each flag in order. Preserve the view's order
        // in each group without rescanning the whole field for every flag.
        if (!flagsByView.has(state.view)) {
            const groups = new Map();
            for (const athlete of athletes) {
                const key = athlete.flagFilterKey;
                if (!groups.has(key)) groups.set(key, []);
                groups.get(key).push(athlete);
            }
            flagsByView.set(state.view, groups);
        }
        return flagsByView.get(state.view).get(getFlagFilterKey(state.flags[0])) ?? [];
    };
    const getField = state => {
        const key = JSON.stringify([state.view, state.divisions, state.flags, state.generations, state.exclusiveLeagues, state.leagueTracks]);
        if (leaderboardSearchFields.has(key)) return leaderboardSearchFields.get(key);
        const filtersUsed = hasActiveLeaderboardFilterState(state);
        const matches = cohortFilter(state);
        const cohort = candidates(state).filter(matches);

        // Fix rank and displayed precision before search or the display limit.
        // Keep these on entries so sidebar previews cannot mutate the table's athletes.
        const values = cohort.map(athlete => getMetricValueForView(athlete, state.view));
        const rounded = values.map(roundedMetric);
        const entries = cohort.map((athlete, index) => ({
            athlete,
            rank: filtersUsed ? index + 1 : athlete.rank,
            metricValue: values[index],
            metric: formatMetric(values[index], rounded, index)
        }));
        const archives = archiveEntries.filter(({ athlete }) => matches(athlete)
            && (state.view !== 'bortz' || athlete.track === 'Professional'));
        const field = { entries, archives };
        leaderboardSearchFields.set(key, field);
        return field;
    };
    const getFieldEntries = state => getField(state).entries;
    // Filled only when nobody in the whole competition matches as typed, so a
    // league never offers a lookalike for an athlete who competes elsewhere.
    const similarNames = new Map();
    const searchEntries = (entries, state) => showAll ? entries : entries.filter(entry => {
        const { athlete, rank } = entry;
        if (similarNames.has(athlete)) return true;
        return unmatchedTerms.get(athlete).every(term => String(rank).includes(term)
            || metricSearchText(entry, state.view).includes(term));
    });
    // Only explicit searches and generation/flag selections surface the archive.
    // Never use it as a source for ranks, metric matches, team totals or badges.
    const matchingArchive = (state, field) => {
        if (state.byFlag || (showAll && !state.generations.length && !state.flags.length)
            || !['ultimate', 'pheno', 'bortz'].includes(state.view)) return [];
        return (field ?? getField(state)).archives.filter(({ athlete, text }) => similarNames.has(athlete)
            || uniqueSearchTerms.every(term => text.includes(term) || matchesFlag(athlete.flagFilterKey, term)));
    };
    // Reuse the initial pass for ordinary hits. A word matched in a different
    // league still blocks any guessed substitute in the selected one.
    const selectedEntries = orderingSnapshot?.entries ?? searchEntries(getFieldEntries(selectedState), selectedState);
    if (searchTextByAthlete.size && !selectedEntries.length && /\p{L}/u.test(query)) {
        const people = [...searchTextByAthlete, ...archiveEntries.map(({ athlete, text }) => [athlete, text])]
            .map(([athlete, text]) => ({
                athlete, name: athlete.name, displayName: athlete.displayName,
                matches: term => text.includes(term) || matchesFlag(athlete.flagFilterKey, term)
            }));
        if (!people.some(person => uniqueSearchTerms.every(person.matches))) {
            for (const { index, words } of window.findSimilarNames(query, people)) similarNames.set(people[index].athlete, words);
        }
    }
    const matchesByField = new Map();
    const getMatchingEntries = state => {
        const field = getField(state);
        if (matchesByField.has(field)) return matchesByField.get(field);
        const ranked = searchEntries(field.entries, state);
        const archived = matchingArchive(state, field);
        const entries = archived.length ? ranked.concat(archived) : ranked;
        matchesByField.set(field, entries);
        return entries;
    };

    if (!searchOnly) updateFlagStanding(selectedState, getFieldEntries);
    updateFlagPageInvitation(selectedState, query, getFieldEntries);
    flagFinderField = flagDialogMembers = null;
    if (selectedState.byFlag) {
        runtimeRoot.querySelector('.leaderboard-waiting-row')?.remove();
        for (const row of archiveRows) row.hidden = true;
        leaderboardOrderingSnapshot = null;
        const matchingTeamsByState = new Map();
        const getMatchingFlagTeams = state => {
            const field = getFieldEntries(state);
            if (!matchingTeamsByState.has(field)) {
                const teams = flagTeamsForField(field, state.view);
                const matching = showAll ? teams : teams.flatMap(team => {
                    const flag = normalizeSearchText(team.flag);
                    const flagKey = getFlagFilterKey(team.flag);
                    const athleteTerms = uniqueSearchTerms.filter(term => !flag.includes(term) && !matchesFlag(flagKey, term));
                    if (!athleteTerms.length) return [team];

                    // A flag can cover some terms. The rest must describe one athlete.
                    const matchesMember = ({ athlete }) => similarNames.has(athlete)
                        || athleteTerms.every(term => searchTextByAthlete.get(athlete).includes(term));
                    const member = team.entries.find(matchesMember);
                    return member ? [{ ...team, searchMatch: {
                        athlete: member.athlete, matchesMember, typed: athleteTerms, terms: similarNames.get(member.athlete) || athleteTerms
                    } }] : [];
                });
                matchingTeamsByState.set(field, { cohort: teams, matching });
            }
            return matchingTeamsByState.get(field);
        };
        const getMatchingFlagEntries = state => getMatchingFlagTeams(state).matching.flatMap(team => team.eligibleEntries);
        const { cohort, matching: matchingTeams } = getMatchingFlagTeams(selectedState);
        flagFinderField = getFieldEntries(selectedState);
        // A country search includes its team. A member search must not
        // hand the arrows to unrelated members of that same team.
        if (matchingTeams.some(team => team.searchMatch)) {
            flagDialogMembers = new Set(matchingTeams.flatMap(team => team.entries
                .filter(entry => !team.searchMatch || team.searchMatch.matchesMember(entry))
                .map(entry => entry.athlete)));
        }
        renderFlagTeams(matchingTeams.slice(0, maxAthletesGlobal), selectedState, cohort, searchOnly, revisedSearch);
        offerFirstFlag(getRuntimeElementById('flagLeaderboard'), selectedState, searchInput.value.trim(), cohort);
        markFlagSearchReasons(uniqueSearchTerms, matchingTeams);
        updateViewAllAthletesButton(selectedState, matchingTeams.length, true, updateUrl, boardGliding);
        updateFilterCounts(selectedState, getMatchingFlagEntries, getMatchingFlagEntries(selectedState));
        if (!searchOnly) updateLeaderboardTitles(selectedState, animateLeague);
        updateLeaderboardStructuredData(matchingTeams.slice(0, maxAthletesGlobal), selectedState);
        finishLeaderboardFilter(selectedState, { updateUrl, orderingOnly });
        return;
    }

    const field = orderingSnapshot?.field ?? getFieldEntries(selectedState);
    const cohortEntries = similarNames.size ? searchEntries(field, selectedState) : selectedEntries;
    // Sorting skips the similar-name search. Keep its archive matches alongside the ranked ones.
    const archived = orderingSnapshot?.archived ?? matchingArchive(selectedState);
    // Derive header visibility here. A table-wide :has() selector makes a
    // press on one athlete invalidate styles across the ordered standings.
    const header = getRuntimeElementById('leaderboardColumns');
    const hideHeader = !cohortEntries.length && archived.length > 0;
    if (header.hidden !== hideHeader) header.hidden = hideHeader;
    const columns = archived.length && header.rows[0].cells.length;
    for (const entry of archiveEntries) {
        const { row } = entry;
        const visible = archived.includes(entry);
        if (row.hidden === visible) row.hidden = !visible;
        if (!visible) continue;
        if (row.cells[0].colSpan !== columns) row.cells[0].colSpan = columns;
        if (!orderingSnapshot) window.highlightText(row.querySelector('.archive-name'), similarNames.get(entry.athlete) || uniqueSearchTerms);
    }
    const previous = searchOnly ? leaderboardOrderingSnapshot : null;
    // Only an unchanged full ranking can be restored as a unit.
    const inPlace = phoneSearch && previous?.rowsByName && field.length >= 30 && header.parentElement.tBodies[1]
        && (previous.fullField || searchBoard || broadSearch);
    const sameRows = (!inPlace || searchBoard) && previous?.rowsByName && !includePodiumGlobal && cohortEntries.length
        && previous.entries.length === cohortEntries.length
        && cohortEntries.every((entry, index) => previous.entries[index] === entry);
    const rankedBody = header.parentElement.tBodies[0];
    let tableBody = searchBoard?.results ?? rankedBody;
    // The shortcut is outside all standings, including league and country
    // filters. An exact name can show it alongside a public namesake.
    const empty = !cohortEntries.length && !archived.length;
    const wait = query && !includePodiumGlobal && !hasActiveLeaderboardFilterState(selectedState)
        ? window.LwcApplicationWait?.matches(searchInput.value, !empty) : null;
    const retainedEmpty = empty && previous?.entries.length === 0
        && tableBody.querySelector('.no-results, .leaderboard-waiting-row');
    if (orderingSnapshot) closeSearchReason();
    leaderboardOrderingSnapshot = orderingSnapshot ?? { key: filterKey, athletes: athleteResults, entries: cohortEntries, archived, field };
    leaderboardOrderingSnapshot.hasWaitingRow = !!wait;
    const matchingEntries = window.LwcLeaderboardOrder.sort(cohortEntries, selectedState.ordering);
    const preview = getBoardPreview(matchingEntries);
    const visibleEntries = preview.entries;
    updateViewAllAthletesButton(selectedState, matchingEntries.length, !orderingSnapshot, updateUrl, boardGliding, archived.length, empty && !!wait);
    const updateCounts = () => updateFilterCounts(selectedState, getMatchingEntries,
        archived.length ? matchingEntries.concat(archived) : matchingEntries, phoneSearch);
    const updateSearch = rows => {
        highlightAthleteRows(visibleEntries, rows, similarNames, uniqueSearchTerms);
        markSearchReasons(uniqueSearchTerms, visibleEntries, currentLeaderboardView, matchesFlag, rows);
        updateCounts();
    };

    // Further letters often select the very same ranked entries. Only their
    // highlights, explanations and alternative filter counts can change.
    if (retainedEmpty || sameRows) {
        leaderboardOrderingSnapshot.rowsByName = previous.rowsByName;
        leaderboardOrderingSnapshot.fullField = showAll && previous.fullField;
        if (retainedEmpty) {
            displayNoResults(tableBody, false, query, wait, revisedSearch, retainedEmpty);
            updateCounts();
        } else {
            updateSearch(previous.rowsByName);
            if (wait || previous.hasWaitingRow) displayNoResults(tableBody, true, query, wait);
        }
        updateLeaderboardStructuredData(visibleEntries, selectedState);
        finishLeaderboardFilter(selectedState, { updateUrl, orderingOnly });
        return;
    }
    if (!searchOnly) tableBody.querySelector('.leaderboard-load-error-row')?.remove();
    let retainedRows = previous?.rowsByName;
    if (inPlace) {
        retainedRows = searchBoard?.original ?? retainedRows;
        if (showAll || visibleEntries.length >= 30) {
            restoreRankedRows();
            leaderboardOrderingSnapshot.rowsByName = retainedRows;
            leaderboardOrderingSnapshot.fullField = showAll;
            athleteDialogBoardSequence = matchingEntries.map(entry => entry.athlete);
            if (showAll) {
                restoreBroadSearch();
                highlightAthleteRows([], retainedRows, similarNames, []);
            } else {
                filterRankedRows(rankedBody, retainedRows, visibleEntries, uniqueSearchTerms, similarNames, currentLeaderboardView, matchesFlag);
            }
            updateCounts();
            updateLeaderboardStructuredData(visibleEntries, selectedState);
            finishLeaderboardFilter(selectedState, { updateUrl, orderingOnly, restoredField: showAll });
            return;
        }
        if (broadSearch) {
            const changed = broadSearch.excluded.size > 0;
            restoreBroadSearch();
            // Commit all restored rows together before suspending the field.
            // Otherwise the next clear must lay them out as well as the results.
            if (changed) void rankedBody.offsetHeight;
        }
        showSearchRows(rankedBody, retainedRows, visibleEntries);
        tableBody = searchBoard.results;
        retainedRows = searchBoard.rows;
    }
    leaderboardOrderingSnapshot.fullField = showAll && visibleEntries.length === field.length;
    const rowsByName = retainedRows ?? new Map(Array.from(tableBody.rows)
        .filter(row => row.dataset.athleteName).map(row => [row.dataset.athleteName, row]));
    leaderboardOrderingSnapshot.rowsByName = rowsByName;
    athleteDialogBoardSequence = matchingEntries.map(entry => entry.athlete);
    const hidePodiumRowsInTable = includePodiumGlobal && selectedState.ordering.sort === 'rank' && selectedDivisions.length === 0 && selectedFlags.length === 0 && selectedGenerations.length === 0 && selectedExclusiveLeagues.length === 0 &&
        !leagueTrackFilterActive && currentLeaderboardView === 'ultimate' && uniqueSearchTerms.length === 0;
    // Use the whole selected field before search or sorting. In Ultimate the
    // largest reduction need not be first because the tracks rank separately.
    const leading = field.reduce((best, entry) =>
        Number.isFinite(entry.metricValue) ? Math.min(best, entry.metricValue) : best, 0);
    const board = { tableBody, rowsByName, matchingEntries, selectedState, metricLabel, hidePodiumRowsInTable, searchOnly, orderingOnly, leading };
    if (boardArrival) boardArrival.board = board;
    const { filteredAthletes, podiumItems, tableVisibleAthletes } = renderLeaderboardRows(board, preview, rowMotion);

    // An ordering change cannot alter the search or sidebar membership. Keep
    // their DOM and computed counts intact instead of rebuilding them per click.
    if (!orderingSnapshot) {
        updateSearch(rowsByName);
        for (const item of podiumItems) {
            const name = item.querySelector('.athlete-name');
            if (!name) continue;
            const athlete = athletesByName.get(item.dataset.athleteName);
            highlightName(name, athlete && filteredAthletes.includes(athlete) ? similarNames.get(athlete) || uniqueSearchTerms : []);
        }
    }

    // Add or remove 'blurred' class from podium items based on filtering
    podiumItems.forEach(item => {
        const athleteName = item.getAttribute('data-athlete-name');
        const athleteInFiltered = filteredAthletes.some(athlete => athlete.name === athleteName);
        if (athleteInFiltered) {
            // Remove 'blurred' class
            item.classList.remove('blurred');
        } else {
            // Add 'blurred' class
            item.classList.add('blurred');
        }
    });

    if (!orderingSnapshot && !searchOnly) updateLeaderboardTitles(selectedState, animateLeague);

    // Display "No Results Found" if Necessary
    displayNoResults(tableBody, tableVisibleAthletes.length > 0 || archived.length > 0, query, wait);
    updateLeaderboardStructuredData(visibleEntries, selectedState);

    // Hide podium athletes' rows if no filters/search are applied and includePodiumGlobal is true
    if (hidePodiumRowsInTable) {
        runtimeRoot.querySelectorAll('.leaderboard table tbody tr.podium-athlete').forEach(row => {
            row.style.display = 'none';
        });
    }

    finishLeaderboardFilter(selectedState, { updateUrl, orderingOnly });
}

function renderLeaderboardRows(board, { entries: visibleEntries, folded }, rowMotion) {
    const { tableBody, rowsByName, matchingEntries, selectedState, metricLabel, hidePodiumRowsInTable, searchOnly } = board;
    const currentLeaderboardView = selectedState.view;
    const filteredAthletes = visibleEntries.map(entry => entry.athlete);

    const missing = visibleEntries.filter(entry => !rowsByName.has(entry.athlete.name));
    prepareLeaderboardRows(missing, (athlete, row) => {
        rowsByName.set(athlete.name, row);
        if (row.classList.contains('podium-athlete')) tableBody.appendChild(row);
    });
    window.LwcLeaderboardOrder.renderValues(matchingEntries, selectedState.ordering, rowsByName);
    let tierSeparatorRow = tableBody.querySelector('.tier-separator');

    // Remove 'blurred' class from all podium items
    const podiumItems = includePodiumGlobal ? runtimeRoot.querySelectorAll('.podium-item') : [];
    const podiumByName = new Map(Array.from(podiumItems, item => [item.dataset.athleteName, item]));
    podiumItems.forEach(item => {
        item.classList.remove('blurred');
    });

    // Build the phone search index while the displayed field is being
    // populated, including the view-specific metric and formatted precision.
    const indexMetrics = !searchOnly && !includePodiumGlobal && phoneRows.matches;
    // Show the rows and podium items for the filtered athletes
    visibleEntries.forEach(entry => {
        const athleteName = entry.athlete.name;
        const row = rowsByName.get(athleteName);
        const id = 'rank-' + entry.rank;
        if (row.id !== id) row.id = id;
        // A search only hides or restores rows within this ranked field.
        if (indexMetrics) {
            metricSearchText(entry, currentLeaderboardView);
            nearbyObserver?.observe(row);
        }
        if (!searchBoard && entry.renderedRow !== row) {
            entry.renderedRow = row;
            setDisplayedRank(row, entry.rank);

            const metricCell = row.querySelector('.age-reduction-td');
            if (metricCell.dataset.label !== metricLabel) metricCell.dataset.label = metricLabel;
            const ageReductionCell = metricCell.querySelector('.age-reduction');
            const displayMetric = entry.metric;
            if (ageReductionCell && displayMetric) updateLeaderboardText(ageReductionCell, displayMetric);
            const share = board.leading < 0 && entry.metricValue < 0 ? entry.metricValue / board.leading : 0;
            const reach = String(Math.round(share * 1000) / 1000);
            if (row.style.getPropertyValue('--lb-reach') !== reach) row.style.setProperty('--lb-reach', reach);
        }
        const item = podiumByName.get(athleteName);
        if (item) {
            if (item.style.display) item.style.display = '';
        }
    });

    const tableVisibleAthletes = hidePodiumRowsInTable
        ? filteredAthletes.filter(athlete => athlete.rank > 3)
        : filteredAthletes;
    if (currentLeaderboardView === 'crowd') {
        markAthletesSkippedForGuessMyAgeIfUnset(tableVisibleAthletes);
    }

    // Show tier separator when both pro and amateur rows are visible in the table (first amateur after at least one pro); hide for clock views.
    // Use tableVisibleAthletes order (not DOM order) so homepage podium rows do not keep the separator alive after their table rows are hidden.
    {
        let separatorShouldShow = false;
        if (currentLeaderboardView === 'ultimate' && selectedState.ordering.sort === 'rank') {
            const isPro = (a) => a.bortzAgeReduction != null && Number.isFinite(a.bortzAgeReduction);
            let sawPro = false;
            for (const a of tableVisibleAthletes) {
                if (isPro(a)) sawPro = true;
                else if (sawPro) {
                    separatorShouldShow = true;
                    break;
                }
            }
        }
        if (separatorShouldShow && !tierSeparatorRow) {
            tierSeparatorRow = createTierSeparator();
        }
        if (tierSeparatorRow) {
            if (tierSeparatorRow.hidden === separatorShouldShow) tierSeparatorRow.hidden = !separatorShouldShow;
            tierSeparatorRow.style.display = separatorShouldShow ? '' : 'none';
        }
    }

    // Reorder tbody so visible rows match the athletes actually shown in the table.
    const visibleOrdered = tableVisibleAthletes.map(a => rowsByName.get(a.name)).filter(Boolean);
    if (board.orderingOnly) {
        // Reversing a sort can bring distant portraits to the top. Start
        // those few requests before layout, leaving the rest lazy.
        for (const row of visibleOrdered.slice(0, 6)) {
            const image = row.querySelector('img.portrait[loading="lazy"]');
            if (image && !image.naturalWidth) image.loading = 'eager';
        }
    }
    const visibleRows = new Set(visibleOrdered);
    // Rows keep their identity, so a reorder or filter glides instead of jumping.
    moveLeaderboardRows(() => {
        rowsByName.forEach(row => {
            const visible = visibleRows.has(row);
            // display hides the row. Mark it for alternating stripes separately:
            // changing [hidden] here makes WebKit recheck unrelated dialog
            // selectors once for every athlete a search excludes.
            row.toggleAttribute('data-filtered-out', !visible);
            const display = visible ? '' : 'none';
            if (row.style.display !== display) row.style.display = display;
            if (!visible && row.id) row.removeAttribute('id');
        });
        const orderedRows = [...visibleOrdered];
        const isProForOrder = (a) => a.bortzAgeReduction != null && Number.isFinite(a.bortzAgeReduction);
        const firstAmateurIndex = tableVisibleAthletes.findIndex(a => !isProForOrder(a));
        const separatorVisible = tierSeparatorRow && tierSeparatorRow.style.display !== 'none';
        if (separatorVisible && firstAmateurIndex > 0 && firstAmateurIndex < visibleOrdered.length) {
            orderedRows.splice(firstAmateurIndex, 0, tierSeparatorRow);
        }
        const foldRow = getBoardFoldRow(folded);
        const foldAfter = foldRow ? orderedRows.indexOf(rowsByName.get(visibleEntries[maxAthletesGlobal - 1].athlete.name)) : -1;
        if (foldAfter >= 0) {
            orderedRows.splice(foldAfter + 1, 0, foldRow);
        }
        let nextRow = tableBody.firstElementChild;
        // Hidden athletes keep their DOM positions. Narrowing a search leaves
        // the surviving rows in order without remounting their portraits and icons.
        for (const row of orderedRows) {
            if (row.hidden) continue;
            while (nextRow && (nextRow.hidden || nextRow.style.display === 'none' || nextRow.classList.contains('no-results'))) nextRow = nextRow.nextElementSibling;
            if (row === nextRow) nextRow = nextRow.nextElementSibling;
            else tableBody.insertBefore(row, nextRow);
        }
        return orderedRows;
    }, rowMotion);
    return { filteredAthletes, podiumItems, tableVisibleAthletes };
}

function finishLeaderboardFilter(state, { updateUrl, orderingOnly, restoredField = false }) {
    updateLeaderboardStateIndicator(state);
    scheduleLeaderboardTableHeightSync();
    const selection = getLeaderboardSelectionKey(state);
    const selectionChanged = Boolean(renderedLeaderboardSelection && renderedLeaderboardSelection !== selection);
    renderedLeaderboardSelection = selection;
    window.LwcOwnRow?.setRows(leaderboardOrderingSnapshot?.rowsByName);
    syncLeaderboardRankTarget();
    // All row cues compare the same committed selection. Reading every filter
    // again for each athlete turns a single input into thousands of DOM queries.
    renderedStandingsComparable = !hasActiveLeaderboardState(state);
    const fromControls = updateUrl || orderingOnly;
    const fromDockedFilters = fromControls && selectionChanged && sidebar?.classList.contains('docked-deck');
    if (fromControls && selectionChanged && sidebar?.classList.contains('expanded') && !isMobileDrawerViewport()
        && (fromDockedFilters || sidebarToggle.closest('.leaderboard-toolbar.is-docked:not(.is-away)'))) {
        closeSidebar({ applied: true });
    }
    document.dispatchEvent(new CustomEvent('lwc:standings-ready', { detail: { selection, selectionChanged, fromControls, fromDockedFilters, restoredField, fullField: leaderboardOrderingSnapshot?.fullField } }));

    if (!updateUrl) normalizeLeaderboardUrl();
    const filterUrlKey = getLeaderboardFilterUrlKey(new URL(location.href));
    if (filterUrlKey !== null) renderedLeaderboardFilterUrlKey = filterUrlKey;
    updateFullLeaderboardLink();
}

function writeLeaderboardUrl(selectedState, query, { keepHomepage = false } = {}) {
    const currentLeaderboardView = selectedState.view;
    const selectedDivisions = selectedState.divisions.map(value => value.toLowerCase());
    const selectedGenerations = selectedState.generations.map(value => value.toLowerCase());
    const selectedExclusiveLeagues = selectedState.exclusiveLeagues.map(value => value.toLowerCase());
    const selectedLeagueTracks = selectedState.leagueTracks;
    const leagueTrackFilterActive = selectedLeagueTracks.length === 1;
    const url = new URL(window.location.href);
    window.LwcLeaderboardOrder.writeUrl(url, selectedState.ordering);

    if (query === "") {
        url.searchParams.delete('search');
    } else {
        url.searchParams.set('search', getSearchParamValue(query));
    }

    const selectedFlagKeys = selectedState.flags.map(getFlagFilterKey);
    const filters = [
        ...selectedDivisions,
        ...selectedFlagKeys,
        ...selectedGenerations,
        ...selectedExclusiveLeagues,
        ...(leagueTrackFilterActive ? selectedLeagueTracks.map(value => value.toLowerCase()) : [])
    ];
    const canonicalLeagueSlug = filters.length === 1 && selectedFlagKeys.length === 0
        ? getCanonicalLeagueSlugForFilter(filters[0])
        : null;
    const routeParams = [...url.searchParams.keys()].filter(key => !['group', 'sort', 'dir', 'then', 'thenDir'].includes(key));
    const cleanSearch = !keepHomepage && (routeParams.length === 0
        || (routeParams.length === 1 && (url.searchParams.has('filters') || url.searchParams.has('view'))));
    if (filters.length === 1 && selectedFlagKeys.length === 1 && cleanSearch && currentLeaderboardView === 'ultimate') {
        url.searchParams.delete('filters');
        url.pathname = `/flag/${getFlagRouteSlug(selectedState.flags[0])}`;
    } else if (canonicalLeagueSlug && cleanSearch && currentLeaderboardView === 'ultimate') {
        url.searchParams.delete('filters');
        url.pathname = `/league/${canonicalLeagueSlug}`;
    } else if (filters.length === 0 && cleanSearch && (currentLeaderboardView === 'bortz' || currentLeaderboardView === 'pheno' || currentLeaderboardView === 'improvement' || currentLeaderboardView === 'bortz-improvement' || currentLeaderboardView === 'crowd')) {
        url.pathname = `/league/${currentLeaderboardView}`;
        url.searchParams.delete('view');
    } else {
        url.pathname = originalLeaguelessURL.pathname;
        if (filters.length === 0) {
            url.searchParams.delete('filters');
        } else {
            url.searchParams.set('filters', serializeFiltersParam(filters));
        }
    }

    if (currentLeaderboardView === 'ultimate') {
        url.searchParams.delete('view');
    } else if (url.pathname !== `/league/${currentLeaderboardView}`) {
        url.searchParams.set('view', currentLeaderboardView);
    }

    if (selectedState.byFlag) url.searchParams.set('group', 'flags');
    else url.searchParams.delete('group');
    if (url.href !== location.href) history.replaceState(history.state || {}, "", url.href);
}

function updateRankingExplanation(currentLeaderboardView, byFlag = getSelectedLeaderboardState().byFlag) {
    const explanation = getRuntimeElementById('rankingExplanation');
    if (!explanation) return;

    const html = byFlag
        ? (currentLeaderboardView === 'ultimate'
            ? 'Top-three total age reduction. Complete Bortz teams first, then complete Pheno teams.'
            : 'Top-three total years. Lower wins.')
        : getRuntimeElementById('ranking-copy-' + currentLeaderboardView)?.innerHTML || '';
    if (explanation.innerHTML !== html) explanation.innerHTML = html;
    explanation.classList.toggle('is-visible', html.length > 0);
}

const leaderboardViewPresentations = Object.freeze({
    ultimate: { railText: 'Ultimate League', documentTitle: 'Ultimate League' },
    bortz: { railText: 'Bortz Age League', documentTitle: 'Bortz Age Leaderboard' },
    pheno: { railText: 'Pheno Age League', documentTitle: 'Pheno Age Leaderboard' },
    improvement: { railText: 'Pheno Improvement League', documentTitle: 'Pheno Improvement Leaderboard' },
    'bortz-improvement': { railText: 'Bortz Improvement League', documentTitle: 'Bortz Improvement Leaderboard' },
    crowd: { railText: 'Crowd Age League', documentTitle: 'Crowd Age Leaderboard' }
});

const generationLeagueAliases = Object.freeze({
    'baby boomers|silent generation': 'Heritage',
    'baby boomers|gen x': 'Senior',
    'gen x|millennials': 'Prime',
    'gen z|millennials': 'Rising',
    'gen alpha|gen z': 'Next-gen'
});

function getSelectionKey(values) {
    return values.map(value => value.toLowerCase()).sort().join('|');
}

function getGenerationLeagueLabel(generations) {
    if (generations.length === 0) return '';
    if (generations.length === 1) return generations[0];
    return generationLeagueAliases[getSelectionKey(generations)] || 'Multi-generation';
}

function getDivisionLeagueLabel(divisions) {
    if (divisions.length === 0) return '';
    if (divisions.length === 1) return divisions[0];
    if (divisions.length >= 3) return 'All Divisions';

    const aliases = {
        "men's|women's": 'Mixed',
        "men's|open": "Inclusive Men's",
        "open|women's": "Inclusive Women's"
    };
    return aliases[getSelectionKey(divisions)] || 'Multi-division';
}

function buildLeaderboardPresentation(state) {
    const viewPresentation = leaderboardViewPresentations[state.view] || leaderboardViewPresentations.ultimate;
    if (state.byFlag) {
        let cohortLabel = [getGenerationLeagueLabel(state.generations), getDivisionLeagueLabel(state.divisions)].filter(Boolean).join(' ');
        if (state.exclusiveLeagues.length > 0) cohortLabel = state.exclusiveLeagues.length === 1 ? state.exclusiveLeagues[0] : 'Exclusive Leagues';
        else if (!cohortLabel && state.leagueTracks.length === 1) cohortLabel = getLeagueTrackLabel(state.leagueTracks[0]);
        const clockLabel = state.view === 'ultimate' && cohortLabel ? '' : viewPresentation.railText.replace(/ League$/, '');
        const railText = [cohortLabel, clockLabel, state.view === 'ultimate' ? 'Flag League' : 'by Flag'].filter(Boolean).join(' ');
        return { railText, documentTitle: railText, accessibleLabel: railText };
    }
    const flags = state.flags.filter(Boolean);
    const cohortLabel = [
        flags.length === 1 ? flags[0] : flags.length > 1 ? `${flags.length} Flags` : '',
        state.exclusiveLeagues.length === 1 ? state.exclusiveLeagues[0] : state.exclusiveLeagues.length > 1 ? 'Exclusive Leagues' : '',
        getGenerationLeagueLabel(state.generations),
        getDivisionLeagueLabel(state.divisions),
        state.leagueTracks.length === 1 ? getLeagueTrackLabel(state.leagueTracks[0]) : ''
    ].filter(Boolean).join(' ');
    const leagueTitle = cohortLabel ? (cohortLabel === 'Exclusive Leagues' ? cohortLabel : `${cohortLabel} League`) : '';
    const onlyFlags = !state.exclusiveLeagues.length && !state.generations.length && !state.divisions.length && state.leagueTracks.length !== 1;
    if (state.view === 'ultimate' && onlyFlags && flags.length === 1) {
        const documentTitle = `Leaderboard: ${flags[0]}`;
        return { railText: flags[0], leagueTitle, documentTitle, accessibleLabel: documentTitle };
    }
    if (state.view === 'ultimate' && onlyFlags && flags.length > 1) {
        const documentTitle = `${flags.length} Flags Leaderboard`;
        return { railText: `${flags.length} Flags`, leagueTitle, documentTitle, accessibleLabel: documentTitle };
    }
    if (leagueTitle) {
        const documentTitle = state.view === 'ultimate' ? leagueTitle : `${leagueTitle} · ${viewPresentation.railText.replace(/ League$/, '')}`;
        return { railText: leagueTitle, leagueTitle, documentTitle, accessibleLabel: documentTitle };
    }

    return { ...viewPresentation, accessibleLabel: viewPresentation.documentTitle };
}

function measureCollapsedTitleHeight() {
    const collapsedTitle = runtimeRoot.querySelector('.collapsed-title');
    if (!collapsedTitle || collapsedTitle.getClientRects().length === 0 || collapsedTitle.clientHeight <= 0) return null;

    // Short result sets still need room for the complete league name.
    // Measure the visible rail, independently of the current row count. Its
    // icon follows the table head and can be taller than the drawer heading.
    const heading = runtimeRoot.querySelector('.sidebar-rail-icon') || runtimeRoot.querySelector('.sidebar-heading');
    if (!heading) return null;
    return Math.ceil(heading.getBoundingClientRect().height + collapsedTitle.scrollHeight);
}

const fullLeaderboard = runtimeRoot.closest('main[data-leaderboard-page="full"]');
const leagueEmblem = fullLeaderboard?.querySelector('.league-emblem');
const leagueHeading = (fullLeaderboard || runtimeRoot).querySelector('#leaderboardLeagueTitle');

function leagueEmblemClasses(state) {
    // Follow the filter panel's group order. Sort within a group so server
    // rendering and hydration agree even when flag counts or row order differ.
    const glyph = icon => 'fas ' + (icon || 'fa-trophy') + ' filter-icon';
    const classes = [];
    function add(values, iconClass) {
        if (!values.length || classes.length === 2) return;
        const ordered = values.length === 1 ? values : [...values].sort();
        for (const value of ordered) {
            classes.push(iconClass(value));
            if (classes.length === 2) break;
        }
    }
    if (state.leagueTracks.length === 1) add(state.leagueTracks, value => glyph(window.TryGetLeagueTrackFaIcon(value)));
    add(state.divisions, value => glyph(window.TryGetDivisionFaIcon(value)));
    add(state.generations, value => glyph(window.TryGetGenerationFaIcon(value)));
    add(state.exclusiveLeagues, value => glyph(window.TryGetExclusiveLeagueFaIcon(value)));
    add(state.flags, value => {
        const code = getFlagIconCode(value);
        return code ? 'fi fi-' + code + ' lwc-flag-icon' : glyph('fa-flag');
    });
    return classes;
}

function updateLeagueMasthead(state, heading, titleChanged, animateLeague) {
    if (!leagueEmblem) return;
    const card = state.flags.length === 0 ? 'board' : state.flags.length === 1 ? 'flag' : 'generic';
    if (leagueEmblem.dataset.shareCard !== card) leagueEmblem.dataset.shareCard = card;
    const active = !heading.hidden;
    if (fullLeaderboard.hasAttribute('data-league') !== active) {
        fullLeaderboard.toggleAttribute('data-league', active);
        scheduleLeaderboardTableHeightSync();
    }
    const classes = (active ? leagueEmblemClasses(state) : [])
        .map((value, index) => value + (index ? ' league-emblem-badge' : ' league-emblem-mark'));
    const changed = classes.length !== leagueEmblem.childElementCount ||
        classes.some((value, index) => value !== leagueEmblem.children[index].className);
    if (changed) {
        leagueEmblem.replaceChildren(...classes.map(value => {
            const mark = document.createElement(value.startsWith('fi ') ? 'span' : 'i');
            mark.className = value;
            mark.setAttribute('aria-hidden', 'true');
            return mark;
        }));
    }
    if (leagueEmblem.hidden === active) leagueEmblem.hidden = !active;
    if (!active || !animateLeague || !(changed || titleChanged) || document.documentElement.dataset.lwcMotion !== 'on' ||
        matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    for (const target of [leagueEmblem, heading]) {
        for (const previous of target.getAnimations()) previous.cancel();
    }
    leagueEmblem.animate([
        { transform: 'scale(.55) rotate(-8deg)', opacity: 0 },
        { transform: 'scale(1.08) rotate(2deg)', opacity: 1, offset: .6 },
        { transform: 'none', opacity: 1 },
    ], { duration: 460, easing: 'cubic-bezier(0.34, 1.32, 0.64, 1)' });
    heading.animate([
        { opacity: 0, transform: 'translateY(12px)', clipPath: 'inset(0 0 100% 0)' },
        { opacity: 1, transform: 'none', clipPath: 'inset(0 0 0 0)' },
    ], { duration: 380, delay: 60, easing: getComputedStyle(heading).getPropertyValue('--lwc-ease-enter').trim() || 'ease', fill: 'backwards' });
}

function setRailTitle(title, text) {
    // The narrow rail can hold two lines. Allow just the space nearest the middle to break.
    const middle = Math.floor(text.length / 2);
    const before = text.lastIndexOf(' ', middle);
    const after = text.indexOf(' ', middle);
    const split = after < 0 || (before >= 0 && middle - before <= after - middle) ? before : after;
    const first = document.createElement('span');
    first.textContent = split < 0 ? text : text.slice(0, split);
    title.replaceChildren(first);
    if (split < 0) return;
    const second = document.createElement('span');
    second.textContent = text.slice(split + 1);
    title.append(' ', second);
}

function updateLeaderboardTitles(state, animateLeague = false) {
    const presentation = buildLeaderboardPresentation(state);
    if (leagueHeading) {
        const title = presentation.leagueTitle || '';
        const titleChanged = leagueHeading.textContent !== title;
        if (titleChanged) leagueHeading.textContent = title;
        if (leagueHeading.hidden !== !title) leagueHeading.hidden = !title;
        updateLeagueMasthead(state, leagueHeading, titleChanged, animateLeague);
    }
    const collapsedTitle = runtimeRoot.querySelector('.collapsed-title');
    if (collapsedTitle) {
        const fullRailText = presentation.railText.toUpperCase();
        if (collapsedTitle.dataset.fullRailText !== fullRailText) {
            collapsedTitle.dataset.fullRailText = fullRailText;
            setRailTitle(collapsedTitle, fullRailText);
            scheduleLeaderboardTableHeightSync();
        }
        if (collapsedTitle.title !== presentation.accessibleLabel) {
            collapsedTitle.title = presentation.accessibleLabel;
            collapsedTitle.setAttribute('aria-label', presentation.accessibleLabel);
        }
    }

    if (document.querySelector('[data-leaderboard-page="full"]')) {
        currentLeaderboardDocumentTitle = `${presentation.documentTitle} | Longevity World Cup`;
        const athleteModal = getRuntimeElementById('detailsModal');
        if (!athleteModal || athleteModal.style.display !== 'block') {
            document.title = currentLeaderboardDocumentTitle;
        }
    }
}

// Alternative cohorts and their controls stay the same while typing. Rebuild
// them with the ranked fields after a filter, ordering or directory change.
function buildFilterCountSections(state) {
    const fields = {
        division: ['divisions', athlete => athlete.division],
        flag: ['flags', athlete => athlete.flagFilterKey],
        generation: ['generations', athlete => athlete.generation],
        exclusiveLeague: ['exclusiveLeagues', athlete => athlete.exclusiveLeague || ''],
        leagueTrack: ['leagueTracks', athleteTrack]
    };
    const sections = [];
    if (!sidebar) return sections;
    for (const section of sidebar.querySelectorAll('.filter-section')) {
        const inputs = section.querySelectorAll('label input[type="checkbox"]');
        const name = inputs[0]?.name;
        if (!name || (state.byFlag && name === 'flag')) continue;
        const field = fields[name];
        if (!field && name !== 'agingClockView') continue;
        // Leave this OR group open for the tile scale. A count previews
        // adding one option to that group, or switching to another clock.
        const open = { ...state, ...(field ? { [field[0]]: [] } : { view: 'ultimate' }) };
        const options = Array.from(inputs, input => {
            const label = input.closest('label');
            const countSpan = label.querySelector('.filter-count');
            const value = name === 'flag' ? label.dataset.flagKey : input.value.toLowerCase();
            const alternative = field
                ? { ...state, [field[0]]: [...state[field[0]], input.value] }
                : { ...state, view: input.value };
            return { input, label, countSpan, value, alternative };
        });
        sections.push({ open, options, member: field?.[1] });
    }
    return sections;
}

// A closed phone sheet needs only its current result total. Calculate
// alternative league counts once, from the latest query, if the sheet opens.
let pendingFilterCounts = null;
function updateFilterCounts(state, getMatchingEntries, currentEntries, phoneSearch = false) {
    pendingFilterCounts = null;
    if (phoneSearch && !sidebar.classList.contains('expanded')) {
        pendingFilterCounts = () => updateFilterCounts(state, getMatchingEntries, currentEntries);
        return;
    }
    const currentEntriesByAthlete = new Map(currentEntries.map(entry => [entry.athlete, entry]));
    const countResults = entries => state.byFlag ? new Set(entries.map(entry => entry.athlete.flagFilterKey)).size : entries.length;
    filterCountSections ??= buildFilterCountSections(state);
    for (const { open, options, member } of filterCountSections) {
        const fieldSize = Math.max(1, countResults(getMatchingEntries(open)));
        for (const option of options) {
            const { input, label, countSpan, value, alternative } = option;
            const entries = input.checked ? currentEntries : getMatchingEntries(alternative);
            const members = member ? entries.filter(entry => member(entry.athlete).toLowerCase() === value) : entries;
            const count = countResults(members);
            // An empty option can still change a matching athlete's rank or score.
            const available = count > 0 || entries.some(entry => {
                const current = currentEntriesByAthlete.get(entry.athlete);
                return !current || current.rank !== entry.rank || current.metric !== entry.metric;
            });
            if (option.count !== count || option.available !== available) {
                const countLabel = `${count} ${state.byFlag ? (count === 1 ? 'flag' : 'flags') : (count === 1 ? 'athlete' : 'athletes')}`;
                if (countSpan && countSpan.getAttribute('aria-label') !== countLabel) {
                    countSpan.setAttribute('aria-label', countLabel);
                    countSpan.title = countLabel;
                }
                updateFilterCountLabel(option, count, available);
                option.count = count;
                option.available = available;
            }
            const share = Math.min(1, count / fieldSize);
            if (option.share !== share) {
                label.style.setProperty('--tile-share', String(share));
                option.share = share;
            }
        }
    }
    if (filterSearch?.value) filterSidebarChoices();
}

// Reuse the column layout, but never give this local shortcut a rank,
// public profile link or data-athlete-name.
function createWaitingRow(wait) {
    const href = window.LwcApplicationWait.href;
    const row = getLeaderboardRowTemplate().cloneNode(true);
    row.classList.add('leaderboard-waiting-row');
    row.querySelector('.rank').innerHTML = '<i class="fas fa-hourglass-half" aria-hidden="true"></i>';
    const portrait = row.querySelector('img.portrait');
    portrait.src = wait.portrait || defaultProfilePic;
    portrait.loading = 'eager';
    const portraitLink = row.querySelector('.athlete-profile-link');
    portraitLink.href = href;
    portraitLink.tabIndex = -1;
    portraitLink.setAttribute('aria-label', wait.name + ', Application review');
    const name = row.querySelector('.athlete-name');
    name.href = href;
    name.setAttribute('aria-label', wait.name + ', Application review');
    name.removeAttribute('title');
    updateLeaderboardText(name.firstElementChild ?? name, wait.name);
    row.querySelector('.age-reduction').textContent = '\u2014';
    row.addEventListener('click', event => {
        if (!event.target.closest('a')) window.location.assign(href);
    });
    return row;
}

// Clear only the query when it hides a populated league. Use the size of
// the field before searching, counting teams on By Flag and athletes elsewhere.
function syncEmptyResultAction(host, fieldSize) {
    const current = host.querySelector('.show-all-athletes-btn');
    const action = current?.tagName === 'BUTTON' ? current : document.createElement('button');
    const clearQuery = fieldSize > 0 && !!searchInput?.value.trim();
    action.toggleAttribute('data-clear-search', clearQuery);
    updateLeaderboardText(action, clearQuery ? 'Clear search' : 'Clear all');
    if (action === current) return;

    // The server link works until the board is ready for in-place resets.
    action.type = 'button';
    action.className = 'show-all-athletes-btn';
    if (current) {
        const focused = document.activeElement === current;
        current.replaceWith(action);
        if (focused) action.focus({ preventScroll: true });
    } else host.append(action);
}

function displayNoResults(tableBody, anyVisible, query, wait, revised = false,
    existing = tableBody.querySelector('.no-results, .leaderboard-waiting-row')) {
    if (wait) {
        if (existing?.classList.contains('leaderboard-waiting-row')) return;
        existing?.remove();
        tableBody.appendChild(createWaitingRow(wait));
        return;
    }
    if (anyVisible) {
        existing?.remove();
        return;
    }
    const fieldSize = leaderboardOrderingSnapshot?.field.length;
    const host = existing?.querySelector('.no-results-empty-state');
    if (host) {
        syncEmptyResultAction(host, fieldSize);
        window.LwcEmptyState?.decorate(host, query.trim() ? 'search' : 'filter', revised && !!query);
        return;
    }
    existing?.remove();
    const noResults = document.createElement('tr');
    noResults.classList.add('no-results');
    noResults.innerHTML = `
        <td colspan="${tableBody.parentElement.tHead.rows[0].cells.length}">
            <div class="no-results-empty-state">
                <p>No athletes match this leaderboard.</p>
            </div>
        </td>`;
    syncEmptyResultAction(noResults.querySelector('.no-results-empty-state'), fieldSize);
    tableBody.appendChild(noResults);
}

let isInitialClick = true; // Track if it’s the first click after focusing

const searchInput = getRuntimeElementById('athleteSearch');
const flagSearchLabel = 'Search flags or athletes';
let flagSearchHint = flagSearchLabel;
if (searchInput && typeof ResizeObserver === 'function') {
    new ResizeObserver(() => {
        // Browsers disagree on the content box of a search input. Measure the
        // space inside the icon padding and keep the full accessible name.
        const style = getComputedStyle(searchInput);
        const width = parseFloat(style.width) - parseFloat(style.borderLeftWidth) - parseFloat(style.borderRightWidth)
            - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
        const room = width / parseFloat(style.fontSize);
        const hint = room >= 11 ? flagSearchLabel : room >= 8 ? 'Flags or athletes' : 'Search';
        if (flagSearchHint === hint) return;
        flagSearchHint = hint;
        if (getRuntimeElementById('group-flags')?.checked) searchInput.placeholder = hint;
    }).observe(searchInput);
}

window.addEventListener('lwc-application-wait-change', () => {
    if (!athleteResultsReady || includePodiumGlobal || !searchInput?.value.trim()) return;
    runtimeRoot.querySelector('.leaderboard-waiting-row')?.remove();
    performFilter({ updateUrl: false, searchOnly: true });
});

// Select all text on the first focus
searchInput?.addEventListener('focus', () => {
    isInitialClick = true;
});

// Select all text on the first click, then just place the cursor where clicked on the second click
searchInput?.addEventListener('click', () => {
    if (isInitialClick) {
        searchInput.select(); // Select all text
        isInitialClick = false;
    }
});

document.addEventListener('keydown', function (event) {
    if (event.key !== 'Escape' || event.defaultPrevented) return;
    if (document.activeElement === searchInput && searchInput?.value.trim()) {
        event.preventDefault();
        event.stopImmediatePropagation();
        clearSearch();
    }
});

// Intermediate IME candidates must not replace the shared URL or shrink
// the board underneath a reader. Some keyboards finish on compositionend.
function applySearchInput(event) {
    if (event.isComposing) return;
    const query = this.value.trim();
    if (query === '') {
        clearSearch(); // Run only when input is cleared
    } else {
        debounceFilterAthletes(event.isTrusted);
    }
}
searchInput?.addEventListener('compositionstart', debouncedFilter.cancel);
searchInput?.addEventListener('compositionend', applySearchInput);
searchInput?.addEventListener('input', applySearchInput);

const clearSearchButton = runtimeRoot.querySelector('.clear-icon');
// Keep the keyboard and caret in place. Moving focus to the clear button
// and back would force layout while the ranked field is being restored.
clearSearchButton?.addEventListener('mousedown', event => {
    if (event.button === 0 && document.activeElement === searchInput) event.preventDefault();
});
clearSearchButton?.addEventListener('click', function () {
    clearSearch();
    if (document.activeElement !== searchInput) searchInput?.focus({ preventScroll: true });
});
clearSearchButton?.addEventListener('keydown', function (event) {
    if (event.key === 'Enter' || event.key === ' ' || event.key === 'Spacebar') {
        event.preventDefault();
        clearSearch();
        const searchInput = getRuntimeElementById('athleteSearch');
        try {
            searchInput?.focus({ preventScroll: true, focusVisible: true });
        }
        catch {
            searchInput?.focus({ preventScroll: true });
        }
    }
});

const clearSidebarFiltersButton = getRuntimeElementById('clearSidebarFiltersBtn');
getRuntimeElementById('leaderboardSelectionChips')?.addEventListener('click', event => {
    const button = event.target.closest('button[data-chip-key]');
    if (!button || button.disabled) return;
    const neighbor = button.nextElementSibling || button.previousElementSibling;
    const removingSearch = button.dataset.chipKey === 'search';
    if (removingSearch) {
        clearSearch();
    } else {
        currentSelectionChoices.find(item => item.key === button.dataset.chipKey)?.remove();
        performFilter({ animateLeague: event.isTrusted });
    }
    // With no chips left, let keyboard users type the next query. Tapping
    // the chip should not bring up an on-screen keyboard.
    const fallback = removingSearch && event.detail === 0 ? searchInput : sidebarToggle;
    (neighbor?.isConnected ? neighbor : fallback)?.focus({ preventScroll: event.detail !== 0 });
});
getRuntimeElementById('clearLeaderboardSelection')?.addEventListener('click', event => {
    if (selectionPressRepeats(event)) return;
    showAllAthletes(true);
    markSelectionPress(event);
    markSelectionCleared(event);
    const back = getRuntimeElementById('restoreLeaderboardSelection');
    if (selectionReturn && back && !back.hidden) back.focus({ preventScroll: true, focusVisible: event.detail === 0 });
    else getRuntimeElementById('athleteSearch')?.focus({ preventScroll: event.detail !== 0 });
});
getRuntimeElementById('restoreLeaderboardSelection')?.addEventListener('click', event => {
    if (selectionPressRepeats(event)) return;
    restoreLeaderboardSelection(event);
    markSelectionPress(event);
});
// A held key repeats on whichever of the pair has focus by then.
for (const id of ['clearLeaderboardSelection', 'restoreLeaderboardSelection', 'clearSidebarFiltersBtn', 'restoreSidebarSelection']) {
    getRuntimeElementById(id)?.addEventListener('keydown', event => {
        if (event.repeat && (event.key === 'Enter' || event.key === ' ')) event.preventDefault();
    });
}
// Typing on the chip starts a new search, as it did in the field before.
getRuntimeElementById('restoreLeaderboardSelection')?.addEventListener('keydown', event => {
    if (event.key.length !== 1 || event.key === ' ' || event.ctrlKey || event.metaKey || event.altKey || event.isComposing) return;
    getRuntimeElementById('athleteSearch')?.focus({ preventScroll: true });
});
getRuntimeElementById('restoreSidebarSelection')?.addEventListener('click', event => {
    event.preventDefault();
    event.stopPropagation();
    if (selectionPressRepeats(event)) return;
    restoreLeaderboardSelection(event);
    markSelectionPress(event);
});
window.addEventListener('pagehide', endSelectionReturn);
// Ctrl+Z or Cmd+Z brings the selection back too, except where a text field
// has its own undo, or over an athlete's profile.
document.addEventListener('keydown', event => {
    if (!selectionReturn || event.defaultPrevented || event.isComposing || event.altKey || event.shiftKey
        || !(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'z' || modal.style.display === 'block') return;
    const target = event.target;
    if (target.isContentEditable || target.matches?.('textarea, input:not([type]), input:is([type="text"], [type="search"], [type="email"], [type="url"], [type="tel"], [type="number"], [type="password"])')) return;
    event.preventDefault();
    restoreLeaderboardSelection(null);
});
const sidebarResults = getRuntimeElementById('showLeaderboardResults');
sidebarResults?.addEventListener('click', event => closeSidebar({ restoreFocus: true, focusVisible: event.detail === 0 }));
clearSidebarFiltersButton?.addEventListener('click', function (event) {
    event.preventDefault();
    event.stopPropagation();
    if (selectionPressRepeats(event)) return;
    clearSidebarFilters();
    markSelectionPress(event);
    const back = getRuntimeElementById('restoreSidebarSelection');
    if (!isMobileDrawerViewport()) {
        closeSidebar({ restoreFocus: true, focusVisible: event.detail === 0 });
    } else if (selectionReturn && back && !back.hidden) {
        // The way back takes the place of Clear filters in the sheet.
        focusSidebarControl(back, event.detail === 0);
    } else {
        focusAfterClearingSidebarFilters(event.detail === 0);
    }
});
function focusAfterClearingSidebarFilters(focusVisible) {
    const sidebar = runtimeRoot.querySelector('.sidebar');
    const sidebarClose = runtimeRoot.querySelector('.sidebar-close');
    const sidebarToggle = runtimeRoot.querySelector('.sidebar-toggle');
    const focusTarget = isMobileDrawerViewport() && sidebar?.classList.contains('expanded')
        ? sidebarClose
        : sidebarToggle;
    if (focusTarget) focusSidebarControl(focusTarget, focusVisible);
}
document.addEventListener('click', function (event) {
    const action = event.target.closest('button.show-all-athletes-btn');
    if (!action) return;

    event.preventDefault();
    const board = action.closest('.leaderboard');
    if (action.hasAttribute('data-clear-search')) clearSearch();
    else showAllAthletes();
    // The empty state leaves with its button. Keep the next keyboard
    // query in reach without bringing up the on-screen keyboard on taps.
    if (event.detail === 0 && searchInput) {
        searchInput.focus({ preventScroll: true });
        searchInput.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
    } else if (board && board.getBoundingClientRect().top < 0) {
        // With enlarged controls the toolbar cannot dock. Restoring the rows
        // can anchor the viewport to the footer instead of the first result.
        board.scrollIntoView({ block: 'start', inline: 'nearest', behavior: 'instant' });
    }
});

window.LwcLeaderboardOrder.bind(() => performFilter({ updateUrl: false, orderingOnly: true }));
getRuntimeElementById('group-flags')?.addEventListener('change', () => performFilter());

// Both boards keep the static underline until the selected label can be measured.
function installRankingIndicator() {
    const tabs = runtimeRoot.querySelector('.leaderboard-view-switcher .view-switcher-chips');
    if (isAthleteDialogOnlyRuntime || !tabs || typeof ResizeObserver !== 'function') return;

    const ink = document.createElement('span');
    ink.className = 'lb-tab-ink';
    ink.setAttribute('aria-hidden', 'true');
    ink.hidden = true;
    tabs.append(ink);
    let previous = null;
    let frame = 0;
    function place() {
        frame = 0;
        const label = tabs.querySelector('input:checked + .view-badge');
        // Improvement rankings have no tab. A docked toolbar can also hide the entire strip.
        const width = label?.offsetWidth;
        if (!width) {
            ink.hidden = true;
            previous = null;
            return;
        }
        const left = label.offsetLeft;
        const top = label.offsetTop + label.offsetHeight - 3;
        ink.classList.toggle('is-gliding', !!previous && previous !== label);
        ink.style.width = width + 'px';
        ink.style.transform = `translate(${left}px, ${top}px)`;
        ink.hidden = false;
        previous = label;
    }

    // Measuring tabs inside ResizeObserver can trigger a second layout as
    // distant rows enter the viewport. Share the next frame with tab changes.
    const refresh = () => {
        if (!frame) frame = requestAnimationFrame(place);
    };
    const resize = new ResizeObserver(refresh);
    resize.observe(tabs);
    tabs.querySelectorAll('.view-badge').forEach(label => resize.observe(label));
    window.addEventListener('pageshow', refresh);
    return refresh;
}
const refreshRankingIndicator = installRankingIndicator();

runtimeRoot.querySelectorAll('input[name="leaderboardView"]').forEach(radio => {
    radio.addEventListener('change', function () {
        performFilter();
    });
    radio.addEventListener('keydown', function (event) {
        if ((event.key !== 'Enter' && event.key !== ' ' && event.key !== 'Spacebar') || this.value === 'ultimate' || !this.checked) return;

        event.preventDefault();
        const defaultViewRadio = getRuntimeElementById('view-ultimate');
        if (!defaultViewRadio) return;

        defaultViewRadio.checked = true;
        runtimeRoot.querySelectorAll('input[name="leaderboardView"].is-keyboard-focus').forEach(input => {
            input.classList.remove('is-keyboard-focus');
        });
        defaultViewRadio.classList.add('is-keyboard-focus');
        defaultViewRadio.addEventListener('blur', () => {
            defaultViewRadio.classList.remove('is-keyboard-focus');
        }, { once: true });
        try {
            defaultViewRadio.focus({ preventScroll: true, focusVisible: true });
        }
        catch {
            defaultViewRadio.focus({ preventScroll: true });
        }
        performFilter();
    });
});
runtimeRoot.querySelectorAll('input[name="agingClockView"]').forEach(input => {
    input.addEventListener('change', function (event) {
        event.stopPropagation();
        const targetView = this.checked ? this.value : 'ultimate';
        const viewRadio = getRuntimeElementById(`view-${targetView}`);
        if (viewRadio) {
            viewRadio.checked = true;
        }
        performFilter();
    });
});
// Clicking the active ranking badge again deselects it (none = Ultimate view)
runtimeRoot.querySelectorAll('.leaderboard-view-switcher .view-badge').forEach(label => {
    label.addEventListener('click', function (e) {
        const radio = getRuntimeElementById(label.getAttribute('for'));
        if (radio && radio.checked) {
            e.preventDefault();
            getRuntimeElementById('view-ultimate').checked = true;
            performFilter();
        }
    });
});

function isRequestedNamedFilter(value) {
    const raw = new URLSearchParams(location.search).get('filters');
    const requested = raw ? parseFiltersParam(raw) : [getLeagueRouteState(location.pathname).filterLabel || ''];
    return requested.some(filter => filter.toLowerCase() === value.toLowerCase());
}

function generateDivisionFilters(athletes) {
    const filterSection = runtimeRoot.querySelector('#division-filter-section ul');
    filterSection.innerHTML = ''; // Clear existing filters if any

    // Count occurrences of each division
    const divisionCounts = athletes.reduce((acc, athlete) => {
        acc[athlete.division] = (acc[athlete.division] || 0) + 1;
        return acc;
    }, {});
    ["Women's", "Men's", "Open"].forEach(division => {
        if (isRequestedNamedFilter(division)) divisionCounts[division] ??= 0;
    });

    // Generate the filter items with icons and counts
    Object.keys(divisionCounts).forEach(division => {
        const count = divisionCounts[division];
        const icon = window.TryGetDivisionFaIcon ? window.TryGetDivisionFaIcon(division) : '';

        const li = document.createElement('li');
        li.innerHTML = `
    <label data-division="${division}">
        <input type="checkbox" name="division" value="${division}">
        <span class="filter-label-copy">${renderFilterIcon(icon)} ${division.charAt(0).toUpperCase() + division.slice(1)} <span class="filter-count-group">(<span class="filter-count">${count}</span>)</span></span>
    </label>
`;
        filterSection.appendChild(li);
        const input = li.querySelector('input[type="checkbox"]');
        input.addEventListener('change', function (event) {
            event.stopPropagation(); // Prevent this event from affecting the sidebar toggle
            performFilter({ animateLeague: event.isTrusted });
        });
    });
}

function generateFlagFilters(athletes) {
    const filterSection = runtimeRoot.querySelector('#flag-filter-section ul');
    filterSection.innerHTML = '';

    window.LwcFlags.countFlagUsage(athletes, athlete => athlete.canonicalFlag)
        .forEach(({ name, count }) => {
            const flagKey = getFlagFilterKey(name);
            const li = document.createElement('li');
            li.innerHTML = `
        <label data-flag="${escapeHtml(name)}" data-flag-key="${escapeHtml(flagKey)}">
            <input type="checkbox" name="flag" value="${escapeHtml(name)}">
            <span class="filter-label-copy">${getFlagIconCode(name) ? renderFlagLabel(name) : renderFilterIcon('fa-flag') + escapeHtml(name)} <span class="filter-count-group">(<span class="filter-count">${count}</span>)</span></span>
        </label>
    `;
            filterSection.appendChild(li);

            const input = li.querySelector('input[type="checkbox"]');
            input.addEventListener('change', function (event) {
                event.stopPropagation();
                performFilter({ animateLeague: event.isTrusted });
            });
        });
}

function generateGenerationFilters(athletes) {
    const filterSection = runtimeRoot.querySelector('#generation-filter-section ul');
    filterSection.innerHTML = ''; // Clear existing filters if any

    // Count occurrences of each generation
    const generationCounts = athletes.reduce((acc, athlete) => {
        acc[athlete.generation] = (acc[athlete.generation] || 0) + 1;
        return acc;
    }, {});

    // Order generations from oldest to youngest
    const orderedGenerations = ["16th Century", "Silent Generation", "Baby Boomers", "Gen X", "Millennials", "Gen Z", "Gen Alpha"];

    orderedGenerations.forEach(generation => {
        const count = generationCounts[generation] || 0;
        if (count > 0 || isRequestedNamedFilter(generation)) {
            const icon = window.TryGetGenerationFaIcon ? window.TryGetGenerationFaIcon(generation) : '';

            const li = document.createElement('li');
            li.innerHTML = `
        <label data-generation="${generation}">
            <input type="checkbox" name="generation" value="${generation}">
            <span class="filter-label-copy">${renderFilterIcon(icon)} ${generation} <span class="filter-count-group">(<span class="filter-count">${count}</span>)</span></span>
        </label>
    `;
            filterSection.appendChild(li);
            const input = li.querySelector('input[type="checkbox"]');
            input.addEventListener('change', function (event) {
                event.stopPropagation(); // Prevent this event from affecting the sidebar toggle
                performFilter({ animateLeague: event.isTrusted });
            });
        }
    });
}

function generateExclusiveFilters(athletes) {
    const filterSection = runtimeRoot.querySelector('#exclusive-filter-section ul');
    filterSection.innerHTML = ''; // Clear existing filters if any

    const prosperanCount = athletes.reduce((count, athlete) => {
        return athlete.exclusiveLeague === "Prosperan" ? count + 1 : count;
    }, 0);

    if (prosperanCount > 0 || isRequestedNamedFilter('Prosperan')) {
        const li = document.createElement('li');
        li.innerHTML = `
        <label data-exclusive-league="Prosperan">
            <input type="checkbox" name="exclusiveLeague" value="Prosperan">
            <span class="filter-label-copy">${renderFilterIcon(window.TryGetExclusiveLeagueFaIcon('Prosperan'))} Prosperan <span class="filter-count-group">(<span class="filter-count">${prosperanCount}</span>)</span></span>
        </label>
    `;
        filterSection.appendChild(li);

        const input = li.querySelector('input[type="checkbox"]');
        input.addEventListener('change', function (event) {
            event.stopPropagation(); // Prevent this event from affecting the sidebar toggle
            performFilter({ animateLeague: event.isTrusted });
        });
    }
}

function generateLeagueTrackFilters(athletes) {
    const filterSection = runtimeRoot.querySelector('#league-track-filter-section ul');
    filterSection.innerHTML = ''; // Clear existing filters if any

    const isPro = (a) => a.bortzAgeReduction != null && Number.isFinite(a.bortzAgeReduction);
    const amateurCount = athletes.filter(a => !isPro(a)).length;
    const professionalCount = athletes.filter(a => isPro(a)).length;

    const tracks = [
        { value: 'Professional', count: professionalCount },
        { value: 'Amateur', count: amateurCount }
    ];

    tracks.forEach(({ value, count }) => {
        const label = getLeagueTrackLabel(value);
        const icon = window.TryGetLeagueTrackFaIcon ? window.TryGetLeagueTrackFaIcon(value) : '';
        const li = document.createElement('li');
        li.innerHTML = `
            <label data-league-track="${value}">
                <input type="checkbox" name="leagueTrack" value="${value}">
                <span class="filter-label-copy">${renderFilterIcon(icon)} ${label} <span class="filter-count-group">(<span class="filter-count">${count}</span>)</span></span>
            </label>
        `;
        filterSection.appendChild(li);
        const input = li.querySelector('input[type="checkbox"]');
        input.addEventListener('change', function (event) {
            event.stopPropagation();
            performFilter({ animateLeague: event.isTrusted });
        });
    });
}

function escapeHtml(text) {
    return String(text)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

// Shows a rank and marks the top three places of the current view for their medal styling.
function setDisplayedRank(row, rank) {
    if (row.dataset.rank !== String(rank)) row.dataset.rank = rank;
    const rankElement = row.querySelector('.rank');
    if (rankElement.textContent !== String(rank)) rankElement.textContent = rank;
    const place = Number(rank);
    if (place >= 1 && place <= 3) {
        if (rankElement.dataset.place !== String(place)) rankElement.dataset.place = String(place);
    } else if (rankElement.hasAttribute('data-place')) {
        delete rankElement.dataset.place;
    }
}

function renderFilterIcon(iconClass) {
    return iconClass
        ? `<i class="fas ${escapeHtml(iconClass)} filter-icon" aria-hidden="true"></i>`
        : '';
}

function getModalRankText(rank) {
    const numericRank = Number(rank);
    return Number.isFinite(numericRank) && numericRank > 0 ? `#${numericRank}` : '';
}

function getModalTitleRankMarkup(rank) {
    const rankText = getModalRankText(rank);
    return rankText ? `<span class="modal-rank-text"> (${rankText})</span>` : '';
}

// A crowd update can change the destination of a league link while it has keyboard focus.
function updateProfileRankingMarkup(container, markup) {
    if (container.innerHTML === markup) return;
    const template = document.createElement('template');
    template.innerHTML = markup;
    const focused = container.contains(document.activeElement) ? document.activeElement : null;
    syncRankingChildren(container, template.content);
    if (focused && !focused.isConnected) {
        const nextLink = container.querySelector('a[href]') || getRuntimeElementById('athleteRank').querySelector('a[href]');
        (nextLink || getRuntimeElementById('shareAthleteProfile')).focus({ preventScroll: true });
    }
}

function syncRankingChildren(parent, source) {
    const children = Array.from(source.childNodes);
    for (const [index, next] of children.entries()) {
        const current = parent.childNodes[index];
        if (!current) {
            parent.append(next);
        } else if (!current.isEqualNode(next)) {
            if (current.nodeType !== Node.ELEMENT_NODE || current.nodeName !== next.nodeName) {
                current.replaceWith(next);
                continue;
            }
            for (const name of current.getAttributeNames()) {
                if (!next.hasAttribute(name)) current.removeAttribute(name);
            }
            for (const { name, value } of next.attributes) {
                if (current.getAttribute(name) !== value) current.setAttribute(name, value);
            }
            syncRankingChildren(current, next);
        }
    }
    while (parent.childNodes.length > children.length) parent.lastChild.remove();
}

// Follow the calculator's clock only for the matched profile, not the next athlete browsed.
function bloodworkMatchClock(athleteData) {
    const opener = athleteDialogReturnFocus?.element;
    const clock = opener?.dataset.bloodworkClock;
    if (clock !== 'pheno' && clock !== 'bortz') return undefined;
    return normalizeAthleteSlugForLookup(getAthleteSlugFromProfileLink(opener)) ===
        normalizeAthleteSlugForLookup(athleteData.athleteSlug || athleteData.name) ? clock : undefined;
}

function renderProfileRankings(athleteData, ultimateRank) {
    const rankings = getRuntimeElementById('athleteRankings');
    const ultimateRankText = getModalRankText(ultimateRank);
    const rankingViews = ['bortz', 'pheno', 'bortz-improvement', 'pheno-improvement', 'crowd'];
    const matchClock = bloodworkMatchClock(athleteData);
    const matchView = matchClock && athleteData.bestRankCandidates?.find(candidate =>
        candidate.leagueType === matchClock && candidate.rank !== ultimateRank);
    const bestView = matchView || (athleteData.bestRankCandidates || [])
        .filter(candidate => rankingViews.includes(candidate.leagueType)
            && candidate.href && getModalRankText(candidate.rank)
            && (!ultimateRankText || candidate.rank < Number(ultimateRank)))
        .sort(compareBestRankCandidates)[0];
    const athleteName = getRuntimeElementById('athleteName');
    athleteName.querySelector('.modal-rank-text')?.remove();
    if (ultimateRankText && !bestView) {
        athleteName.insertAdjacentHTML('beforeend', getModalTitleRankMarkup(ultimateRank));
        updateProfileRankingMarkup(rankings, '');
        rankings.hidden = true;
        return;
    }
    const candidates = [
        { leagueType: 'ultimate', leagueName: 'Ultimate League', rank: ultimateRank, href: '/leaderboard' },
        bestView
    ].filter(candidate => candidate?.href && getModalRankText(candidate.rank));
    updateProfileRankingMarkup(rankings, candidates.map(candidate =>
        `<a class="league-link" data-competition="${candidate.leagueType}" href="${escapeHtml(candidate.href)}#rank-${candidate.rank}" aria-label="${escapeHtml(candidate.leagueName)}${candidate.leagueType === 'ultimate' ? '' : ' League'} rank ${candidate.rank}"><span>${escapeHtml(candidate.leagueName)}</span><strong>${getModalRankText(candidate.rank)}</strong></a>`
    ).join(''));
    rankings.hidden = candidates.length === 0;
}

function standingMarkup(rank, label) {
    const rankText = getModalRankText(rank);
    if (!rankText) return label;
    const podium = Number(rank) <= 3 ? ` data-standing-place="${Number(rank)}"` : '';
    return `<span class="standing-rank"${podium}>${rankText}</span> ${label}`;
}

function renderLeagueStanding(league, ranks) {
    if (!league) return '';
    const href = `/league/${window.slugifyName(league, true)}`;
    return standingMarkup(ranks?.[league], `<a href="${escapeHtml(href)}" class="league-link">${escapeHtml(league)}</a>`);
}

function updateBestStanding(candidate) {
    updateProfileRankingMarkup(getRuntimeElementById('athleteRank'), renderBestRankLink(candidate));
}

// The flag rides on the portrait's edge, opposite the PRO badge, and leads to the flag's team.
function renderPortraitFlagMark(flag) {
    const mark = getRuntimeElementById('modalFlagMark');
    if (!mark) return;
    // Loading can open before the flag module arrives; clearing the old mark
    // must not depend on the module that resolves the eventual athlete's flag.
    const canonicalFlag = flag ? getCanonicalFlagName(flag) : '';
    const icon = canonicalFlag ? window.LwcFlags.renderFlagIcon(canonicalFlag, 'portrait-flag-icon') : '';
    mark.innerHTML = icon;
    mark.hidden = !icon;
    if (icon) {
        mark.href = buildFlagHref(canonicalFlag);
        mark.setAttribute('aria-label', canonicalFlag);
        mark.title = canonicalFlag;
    } else {
        mark.removeAttribute('href');
        mark.removeAttribute('aria-label');
        mark.removeAttribute('title');
    }
}

function renderAthleteFlagDetail(flag, athleteData) {
    const canonicalFlag = getCanonicalFlagName(flag);
    if (!canonicalFlag) return '';

    const flagHref = buildFlagHref(canonicalFlag);
    const flagRank = athleteData && athleteData.ranks
        ? athleteData.ranks[getFlagRankKey(canonicalFlag)]
        : null;

    return standingMarkup(flagRank, `<a href="${escapeHtml(flagHref)}" class="league-link">${renderFlagLabel(canonicalFlag)}</a>`);
}

const standingAnimations = [];

function animateProfileStandings() {
    standingAnimations.splice(0).forEach(animation => animation.cancel());
    if (document.documentElement.dataset.lwcMotion !== 'on' || window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) return;
    let shown = 0;
    runtimeRoot.querySelectorAll('#athlete-stats .athlete-info-basics > tr').forEach(row => {
        if (row.hidden || !row.querySelector('td > span')?.hasChildNodes() || typeof row.animate !== 'function') return;
        const delay = shown++ * 70;
        standingAnimations.push(row.animate([
            { opacity: 0, transform: 'translateY(10px) scale(.98)' },
            { opacity: 1, transform: 'none' }
        ], { duration: 420, delay, easing: 'cubic-bezier(0.2, 0, 0, 1)', fill: 'backwards' }));
        const chip = row.querySelector('.standing-rank[data-standing-place]');
        if (chip) {
            const pop = 'cubic-bezier(0.34, 1.4, 0.64, 1)';
            standingAnimations.push(chip.animate([
                { transform: 'none', easing: pop },
                { offset: .4, transform: 'scale(1.25) rotate(-6deg)', easing: pop },
                { transform: 'none' }
            ], { duration: 700, delay: delay + 420 }));
        }
    });
}

document.addEventListener('keydown', function (event) {
    if (event.key === 'Escape' || event.key === 'Esc') {
        closeOpenComponents();
    }
});
function closeOpenComponents(options) {
    const closeAll = !!(options && options.closeAll);
    const enlargedImg = runtimeRoot.querySelector('.lwc-viewer[open]');
    if (enlargedImg) {
        if (options && options.fromHistory) {
            closeEnlargedView(enlargedImg);
        } else {
            requestCloseEnlargedView(enlargedImg);
        }
        if (!closeAll) return;
    }

    if (closeAthleteShareMenu({ restoreFocus: true, revealFocus: !closeAll })) {
        if (!closeAll) return;
    }

    const badgeShelf = getRuntimeElementById('modalBadgeStrip');
    if (badgeShelf?.querySelector('.modal-badge-item.expanded')) {
        setModalBadgeExplainer(badgeShelf, null);
        if (!closeAll) return;
    }

    // Keep the parent details modal locked until the Guess My Age response is confirmed.
    // Its nested image viewer and share menu remain independently dismissible above this guard.
    const modalContent = runtimeRoot.querySelector('.modal-content');
    if (isGuessMyAgeDismissBlocked(modalContent)) return;

    if (modal.style.display === "block") {
        if (options?.fromHistory) closeModal({ fromHistory: true });
        else requestCloseAthleteModal();
    }
}

function handleAthleteNameClick(event) {
    // Determine if it's a table row or podium item
    const athleteRow = getAthleteRow(event.target);
    if (!athleteRow) {
        console.error('Athlete row not found');
        return;
    }

    // Return to the activated control, or the name link for a row/card click.
    const returnFocusTo = event.target.closest('a.athlete-name, a.athlete-profile-link')
        || athleteRow.querySelector('a.athlete-name')
        || athleteRow.querySelector('a.athlete-profile-link');
    const slug = returnFocusTo && getAthleteSlugFromProfileLink(returnFocusTo);
    const athleteData = athletesBySlug.get(slug) || athletesByName.get(athleteRow.dataset.athleteName);
    if (!athleteData) {
        console.error('Athlete data not found');
        return;
    }
    fetchFullAthleteData(athleteData, { returnFocusTo });
}

function getAthleteRow(element) {
    return element.closest('tr') || element.closest('.podium-item');
}

function normalizeAthleteSlugForLookup(value) {
    const routeSlug = String(value || '').replace(/_/g, '-');
    if (typeof window.slugifyName === 'function') {
        return window.slugifyName(routeSlug, true);
    }

    return routeSlug
        .trim()
        .toLowerCase()
        .normalize('NFKD')
        .replace(/[\u0300-\u036f]/g, '')
        .replace(/\s+/g, '-')
        .replace(/[^a-z0-9-]/g, '')
        .replace(/-+/g, '-')
        .replace(/^-|-$/g, '');
}

function indexAthleteSlugs() {
    athletesBySlug.clear();
    for (const athlete of [...athleteResults, ...archivedProfiles]) {
        const slug = normalizeAthleteSlugForLookup(athlete.athleteSlug);
        if (slug) athletesBySlug.set(slug, athlete);
    }
    if (!window.getPlayProfile) window.LwcGuessState?.setAthleteSlugs([...athletesBySlug.keys(), ...archiveSlugs]);
}

function findAthleteDataBySlug(slug) {
    const normalized = normalizeAthleteSlugForLookup(slug);
    if (!normalized) return null;

    // A profile link belongs to its original athlete, even when someone else
    // now uses that name or an archived profile has yet to be fetched.
    const profile = athletesBySlug.get(normalized);
    if (profile || archiveSlugs.has(normalized)) return profile || null;

    const matches = athlete => normalizeAthleteSlugForLookup(athlete.name) === normalized ||
        normalizeAthleteSlugForLookup(athlete.displayName) === normalized;
    return athleteResults.find(matches) || archivedProfiles.find(matches) || null;
}

function findFullAthleteBySlug(athletes, slug) {
    return athletes.find(athlete => normalizeAthleteSlugForLookup(athlete.AthleteSlug) === slug)
        || athletes.find(athlete => !athlete.AthleteSlug && normalizeAthleteSlugForLookup(athlete.Name) === slug);
}

function ensureAthleteResultsReady(refresh = false) {
    return Promise.all([
        Promise.resolve(window.modulesReady),
        Promise.resolve(window.athleteDialogModulesReady)
    ])
        .then(() => {
            if (athleteResultsReady && !refresh) return athleteResults;
            if (!athleteResultsLoadPromise || refresh) {
                LoadLeaderboard(
                    isAthleteDialogOnlyRuntime ? false : includePodiumGlobal,
                    isAthleteDialogOnlyRuntime ? 0 : maxAthletesGlobal,
                    refresh);
            }
            return athleteResultsLoadPromise;
        })
        .then(() => {
            if (!athleteResultsReady) {
                throw new Error('Athlete profile index could not be loaded.');
            }
            return athleteResults;
        });
}

function navigateToAthleteFallback(fallbackUrl) {
    currentAthleteModalRequestId++;
    modal.style.display = 'none';
    modal.classList.remove('fade-out');
    releaseAthleteModal();
    restoreBodyScroll();
    restoreAthleteHistoryScroll();
    window.location.assign(fallbackUrl);
}

window.openAthleteModalBySlug = function (athleteSlug, options) {
    const normalizedSlug = normalizeAthleteSlugForLookup(athleteSlug);
    if (!normalizedSlug) return false;
    rememberAthleteModalOpener(options);

    // PLAY can refresh the shared roster while the dialog is closed. Rebuild
    // its profile index on demand from that same request, without fetching again.
    const refresh = isAthleteDialogOnlyRuntime && athleteResultsSource !== null
        && athleteResultsSource !== (window.getPlayProfile?.() ?? window.__sharedAthletesRequest);
    const athleteData = refresh ? null : findAthleteDataBySlug(normalizedSlug);
    if (athleteData) {
        fetchFullAthleteData(athleteData, options);
        return true;
    }

    // Once the index is loaded, an unknown profile must retain ordinary
    // anchor navigation instead of swallowing a potentially valid URL.
    const archived = archiveSlugs.has(normalizedSlug) || archiveAliases.has(normalizedSlug);
    if (athleteResultsReady && !refresh && !archived) {
        return false;
    }

    const requestId = ++currentAthleteModalRequestId;
    const modalContent = resetModalForLoading(normalizedSlug);

    ensureAthleteResultsReady(refresh)
        .then(async () => {
            if (archived && !archivedProfiles.length && requestId === currentAthleteModalRequestId) {
                const archive = await window.getSharedArchivedAthletes();
                if (requestId !== currentAthleteModalRequestId) return;
                archivedProfiles = archive.map(toArchivedProfile);
                indexAthleteSlugs();
            }
            if (requestId !== currentAthleteModalRequestId) return;
            const loadedAthlete = findAthleteDataBySlug(normalizedSlug);
            if (!loadedAthlete) {
                if (options?.fallbackUrl) {
                    navigateToAthleteFallback(options.fallbackUrl);
                    return;
                }
                throw new Error(`Athlete not found for ${normalizedSlug}.`);
            }
            fetchFullAthleteData(loadedAthlete, options);
        })
        .catch(error => {
            if (requestId !== currentAthleteModalRequestId) return;
            if (options?.fallbackUrl) {
                navigateToAthleteFallback(options.fallbackUrl);
                return;
            }
            handleAthleteModalLoadFailure(modalContent, normalizedSlug, options, error);
        });

    return true;
};

function getAthleteSlugFromProfileLink(link) {
    if (link.hasAttribute('download')) return '';

    let url;
    try {
        url = new URL(link.getAttribute('href'), window.location.href);
    } catch (error) {
        return '';
    }

    if (url.protocol !== 'http:' && url.protocol !== 'https:') return '';
    const normalizedHostname = url.hostname.toLowerCase().replace(/^www\./, '');
    const isCurrentOrigin = url.origin === window.location.origin;
    if (!isCurrentOrigin && normalizedHostname !== 'longevityworldcup.com') return '';

    const match = url.pathname.match(/^\/athlete\/([^/]+)\/?$/i);
    if (!match) return '';

    try {
        return decodeURIComponent(match[1]);
    } catch (error) {
        return '';
    }
}

document.addEventListener('click', event => {
    if (!isPlainLinkActivation(event) ||
        !(event.target instanceof Element)) {
        return;
    }

    const link = event.target.closest('a[href]');
    if (!link ||
        link.closest('#detailsModal') ||
        link.closest('[data-athlete-dialog="off"]')) {
        return;
    }

    const athleteSlug = getAthleteSlugFromProfileLink(link);
    if (!athleteSlug) return;

    const beforeOpen = new CustomEvent('lwc:athlete-dialog-before-open', {
        bubbles: true,
        cancelable: true,
        detail: { athleteSlug }
    });
    if (!link.dispatchEvent(beforeOpen)) return;

    const returnFocusTo = link.getClientRects().length > 0
        ? link
        : document.activeElement instanceof HTMLElement
            ? document.activeElement
            : null;
    const opened = window.openAthleteModalBySlug(athleteSlug, {
        suppressGuessMyAge: true,
        fallbackUrl: link.href,
        returnFocusTo
    });
    if (opened) {
        event.preventDefault();
    }
});

function getAthletelessURL() {
    const url = new URL(window.location.href);
    if (/^\/athlete\/[^/]+\/?$/i.test(url.pathname)) url.pathname = '/';
    url.searchParams.delete('athlete');
    url.searchParams.delete('guessmyage');
    return url;
}

function getLeaguelessURL() {
    const url = getAthletelessURL();
    const isCanonicalLeaderboardRoute = /^\/(?:league|flag)\/[^/]+\/?$/i.test(url.pathname);
    if (isCanonicalLeaderboardRoute) {
        url.pathname = document.querySelector('[data-leaderboard-page="full"]')
            ? '/leaderboard'
            : '/';
    }
    return url;
}

let originalAthletelessURL = getAthletelessURL();
let originalLeaguelessURL = getLeaguelessURL();

function getInitialAthleteSlug() {
    const athleteParam = new URLSearchParams(window.location.search).get('athlete');
    if (athleteParam) {
        return athleteParam;
    }

    const match = window.location.pathname.match(/^\/athlete\/([^/]+)\/?$/i);
    return match ? decodeURIComponent(match[1]) : '';
}

function getAthleteShareOrigin() {
    const hostname = window.location.hostname;
    const isLocalHost = hostname === 'localhost' || hostname === '127.0.0.1' || hostname === '[::1]' || hostname === '::1';
    if (!isLocalHost) {
        return window.location.origin;
    }

    const canonicalLink = document.querySelector('link[rel="canonical"]');
    try {
        return canonicalLink && canonicalLink.href
            ? new URL(canonicalLink.href).origin
            : 'https://longevityworldcup.com';
    } catch (error) {
        return 'https://longevityworldcup.com';
    }
}

function getCanonicalAthleteShareUrl(athleteSlug) {
    return new URL(`/athlete/${encodeURIComponent(athleteSlug)}`, getAthleteShareOrigin()).toString();
}

function setShareButtonState(button, label, disabled) {
    if (!button) return;
    button.disabled = false;
    button.setAttribute('aria-disabled', String(!!disabled));
    button.setAttribute('aria-busy', String(!!disabled));
    const icon = label === 'Copied' ? 'fa-check' : 'fa-share-nodes';
    button.classList.toggle('is-copied', label === 'Copied');
    button.innerHTML = `<i class="fa ${icon}" aria-hidden="true"></i> ${escapeHtml(label)}`;
}

// Share work while the address is in flight. A later press rechecks the version
// even if a speculative hover already finished.
function getAthleteShareCard(state, shareUrl) {
    if (state.card) return state.card;
    const slug = new URL(shareUrl).pathname.match(/^\/athlete\/([^/]+)$/)?.[1];
    if (!slug) return Promise.reject(new Error('Missing profile'));
    const abort = new AbortController();
    state.previewAbort = abort;
    const deadline = window.setTimeout(() => abort.abort(), 10000);
    // Sharing always uses the canonical athlete URL. The containing page's
    // og:image may belong to another athlete, clock, league or data revision.
    const request = state.card = fetch(`/og/athlete/${slug}/preview`, { cache: 'no-store', signal: abort.signal })
        .then(response => {
            if (!response.ok) throw new Error('Preview unavailable');
            return response.json();
        })
        .then(preview => {
            const url = new URL(preview.imageUrl, window.location.origin);
            if (url.origin !== window.location.origin || url.pathname !== `/og/athlete/${slug}.png`)
                throw new Error('Invalid preview');
            return url.toString();
        })
        .finally(() => {
            window.clearTimeout(deadline);
            if (state.previewAbort === abort) state.previewAbort = null;
            if (state.card === request) state.card = null;
        });
    return request;
}

// Reaching for Share fetches the profile's card, so it is usually ready when the menu opens.
function warmAthleteShareCard(state, shareUrl, pressed) {
    if (!isCurrentAthleteShare(state) || shouldUseNativeAthleteShare(getAthleteSharePayload(state.button))) return;
    const request = getAthleteShareCard(state, shareUrl);
    if (pressed) state.pressedCard = request;
    request.then(image => { if (isCurrentAthleteShare(state)) return window.LwcShare.warm(image); })
        .catch(() => { /* The menu shows its waiting card, then hides it. */ });
}

async function loadAthleteSharePreview(state, shareUrl) {
    const image = getRuntimeElementById('athleteSharePreview');
    const figure = image?.closest('.athlete-share-preview');
    const menu = getRuntimeElementById('athleteShareMenu');
    if (!image || !figure || !menu) return;

    if (!window.LwcShare?.show) {
        figure.hidden = true;
        return;
    }
    const menuVersion = state.menuVersion;
    const recovery = getRuntimeElementById('athleteShareRecovery');
    const current = () => isCurrentAthleteShare(state) && state.menuVersion === menuVersion
        && !menu.hidden && (!recovery || recovery.hidden);
    const portrait = getRuntimeElementById('modalProfilePic');
    const face = portrait?.getAttribute('src') && /^https?:/.test(portrait.src) ? portrait.src : '';
    const request = state.pressedCard || getAthleteShareCard(state, shareUrl);
    state.pressedCard = null;
    const shown = await window.LwcShare.show(figure, request, current, 'athlete', face);
    if (!shown && current()) {
        figure.hidden = true;
        keepAthleteShareMenuInView(menu);
    }
}

function isCurrentAthleteShare(state) {
    return !!state && athleteShareState === state
        && state.requestId === currentAthleteModalRequestId && state.button.isConnected;
}

function resetAthleteShareState() {
    if (athleteShareState?.feedbackTimer) window.clearTimeout(athleteShareState.feedbackTimer);
    closeAthleteShareMenu();
    athleteShareState = null;
    setShareButtonState(getRuntimeElementById('shareAthleteProfile'), 'Share', false);
    const status = getRuntimeElementById('athleteShareStatus');
    if (status) status.textContent = '';
}

function copyTextToClipboard(text) {
    if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
        return navigator.clipboard.writeText(text);
    }

    return new Promise((resolve, reject) => {
        const previousFocus = document.activeElement;
        const textarea = document.createElement('textarea');
        textarea.value = text;
        textarea.setAttribute('readonly', '');
        textarea.style.position = 'fixed';
        textarea.style.left = '-9999px';
        textarea.style.top = '0';
        document.body.appendChild(textarea);
        textarea.select();
        try {
            document.execCommand('copy') ? resolve() : reject(new Error('copy failed'));
        } catch (error) {
            reject(error);
        } finally {
            document.body.removeChild(textarea);
            if (previousFocus instanceof HTMLElement && previousFocus.isConnected) previousFocus.focus({ preventScroll: true });
        }
    });
}

function shouldUseNativeAthleteShare(sharePayload) {
    const nav = window.navigator;
    if (!nav || typeof nav.share !== 'function') {
        return false;
    }

    const hasCoarsePointer = window.matchMedia && window.matchMedia('(pointer: coarse)').matches;
    const mobileTouchUserAgent = Number(nav.maxTouchPoints) > 0 && /Android|iPhone|iPad|iPod/i.test(nav.userAgent || '');
    if (!hasCoarsePointer && !mobileTouchUserAgent) {
        return false;
    }

    return typeof nav.canShare !== 'function' || nav.canShare(sharePayload);
}

function setShareMenuCopyState(label, disabled) {
    const copyButton = getRuntimeElementById('copyAthleteProfileLink');
    if (!copyButton) return;
    copyButton.disabled = false;
    copyButton.setAttribute('aria-disabled', String(!!disabled));
    copyButton.setAttribute('aria-busy', String(!!disabled));
    copyButton.innerHTML = `<i class="fa fa-link" aria-hidden="true"></i> ${escapeHtml(label)}`;
}

function closeAthleteShareMenu(options) {
    athleteShareLayoutCleanup?.();
    athleteShareLayoutCleanup = null;
    const menu = getRuntimeElementById('athleteShareMenu');
    if (!menu) return false;
    const wasOpen = !menu.hidden;
    if (athleteShareState) {
        athleteShareState.menuVersion++;
        athleteShareState.previewAbort?.abort();
        athleteShareState.card = null;
        athleteShareState.pressedCard = null;
    }
    const figure = menu.querySelector('.athlete-share-preview');
    if (figure) {
        figure.hidden = true;
        figure.classList.remove('is-loaded', 'is-instant');
    }

    menu.hidden = true;
    menu.classList.remove('is-above');
    menu.style.removeProperty('--athlete-share-available-height');
    menu.style.removeProperty('--athlete-share-offset');
    setShareMenuCopyState('Copy link', false);
    const recovery = getRuntimeElementById('athleteShareRecovery');
    if (recovery) recovery.hidden = true;

    const button = getRuntimeElementById('shareAthleteProfile');
    if (button) {
        button.setAttribute('aria-expanded', 'false');
        if (wasOpen && options && options.restoreFocus && !button.disabled) {
            button.focus({ preventScroll: true });
            if (options.revealFocus) button.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
        }
    }

    return wasOpen;
}

function positionAthleteShareMenu(menu) {
    if (!menu || menu.hidden) return;
    const parent = menu.offsetParent;
    if (!parent) return;

    const scrollTop = menu.scrollTop;
    menu.style.removeProperty('--athlete-share-available-height');
    menu.style.removeProperty('--athlete-share-offset');
    menu.classList.remove('is-above', 'is-compact');
    const modalContent = runtimeRoot.querySelector('#detailsModal .modal-content');
    const modalRect = modalContent ? modalContent.getBoundingClientRect() : null;
    const view = window.visualViewport;
    const viewTop = view?.offsetTop ?? 0;
    const viewportBottom = Math.min(viewTop + (view?.height ?? window.innerHeight), modalRect?.bottom ?? Infinity);
    const chrome = [...(modalContent?.querySelectorAll('#closeAthleteDetailsModal, :scope > .athlete-steps button, .modal-sticky-header.visible') || [])]
        .map(element => element.getBoundingClientRect())
        .filter(rect => rect.width > 0 && rect.height > 0 && rect.top < viewportBottom && rect.bottom > viewTop);
    const viewportTop = Math.max(viewTop, modalRect?.top ?? 0, ...chrome.map(rect => rect.bottom));
    const padding = 12;
    // Entry motion belongs to the menu's paint, not its placement. Measure its
    // layout box through the parent so the scale/translation cannot leave a
    // stale offset when the animation finishes.
    const measure = () => {
        const rect = parent.getBoundingClientRect();
        const scale = parent.offsetWidth > 0 ? rect.width / parent.offsetWidth : 1;
        const top = rect.top + (parent.clientTop + menu.offsetTop - parent.scrollTop) * scale;
        const height = menu.offsetHeight * scale;
        return { top, bottom: top + height, height, scale };
    };
    const belowRect = measure();
    const top = viewportTop + padding;
    const bottom = viewportBottom - padding;
    const available = Math.max(0, Math.floor((bottom - top) / belowRect.scale));
    // A single destination needs to fit in the scroller, including the
    // bottom inset when End brings the last row into view.
    const tile = menu.querySelector('.athlete-share-destinations a');
    if (tile && tile.offsetHeight + padding + 2 > available) menu.classList.add('is-compact');
    const below = Math.max(0, viewportBottom - Math.max(viewportTop, belowRect.top) - padding);
    menu.classList.add('is-above');
    const aboveRect = measure();
    const above = Math.max(0, Math.min(viewportBottom, aboveRect.bottom) - viewportTop - padding);
    const useAbove = belowRect.height > below && above > below;
    menu.classList.toggle('is-above', useAbove);
    // A short menu can fit the viewport even when neither side of its trigger
    // has enough room. Shift it within the usable viewport before introducing
    // a native scroller for genuinely taller content.
    menu.style.setProperty('--athlete-share-available-height', `${available}px`);
    const placed = measure();
    const offset = placed.top < top ? top - placed.top : Math.min(0, bottom - placed.bottom);
    menu.style.setProperty('--athlete-share-offset', `${offset / placed.scale}px`);
    menu.scrollTop = scrollTop;
}

function keepAthleteShareMenuInView(menu) {
    if (!menu || menu.hidden) return;
    positionAthleteShareMenu(menu);
    window.lwcKeepPanelFocusVisible?.(menu);
}

function getAthleteSharePayload(button) {
    return {
        title: button.dataset.shareTitle,
        text: button.dataset.shareText,
        url: button.dataset.shareUrl
    };
}

function configureAthleteShareMenu(button, sharePayload) {
    const menu = getRuntimeElementById('athleteShareMenu');
    if (!menu) return;
    const state = athleteShareState;
    if (!isCurrentAthleteShare(state)) return;

    const text = sharePayload.text || sharePayload.title || '';
    const encodedText = encodeURIComponent(text);
    const encodedTitle = encodeURIComponent(sharePayload.title || 'Longevity World Cup');
    const encodedUrl = encodeURIComponent(sharePayload.url);
    const encodedEmailBody = encodeURIComponent(`${text}\n\n${sharePayload.url}`);

    const xLink = getRuntimeElementById('shareAthleteProfileX');
    const facebookLink = getRuntimeElementById('shareAthleteProfileFacebook');
    const linkedInLink = getRuntimeElementById('shareAthleteProfileLinkedIn');
    const emailLink = getRuntimeElementById('shareAthleteProfileEmail');

    if (xLink) xLink.href = `https://twitter.com/intent/tweet?text=${encodedText}&url=${encodedUrl}`;
    if (facebookLink) facebookLink.href = `https://www.facebook.com/sharer/sharer.php?u=${encodedUrl}`;
    if (linkedInLink) linkedInLink.href = `https://www.linkedin.com/sharing/share-offsite/?url=${encodedUrl}`;
    if (emailLink) emailLink.href = `mailto:?subject=${encodedTitle}&body=${encodedEmailBody}`;

    [xLink, facebookLink, linkedInLink, emailLink].forEach(link => {
        if (link) {
            link.onclick = () => closeAthleteShareMenu();
        }
    });

    const copyButton = getRuntimeElementById('copyAthleteProfileLink');
    if (copyButton) {
        setShareMenuCopyState(state.pending === 'copy' ? 'Copying…' : 'Copy link', state.pending === 'copy');
        copyButton.onclick = async (event) => {
            event.preventDefault();
            event.stopPropagation();
            if (!isCurrentAthleteShare(state) || state.pending) return;
            const menuVersion = state.menuVersion;
            const recovery = getRuntimeElementById('athleteShareRecovery');
            const manualLink = getRuntimeElementById('athleteShareLink');
            if (recovery) recovery.hidden = true;
            state.pending = 'copy';
            setShareMenuCopyState('Copying…', true);

            try {
                await copyTextToClipboard(sharePayload.url);
                if (!isCurrentAthleteShare(state) || state.menuVersion !== menuVersion || menu.hidden) return;
                closeAthleteShareMenu({ restoreFocus: menu.contains(document.activeElement) });
                setShareButtonState(button, 'Copied', false);
                getRuntimeElementById('athleteShareStatus').textContent = 'Link copied.';
                state.feedbackTimer = window.setTimeout(() => {
                    if (!isCurrentAthleteShare(state)) return;
                    state.feedbackTimer = null;
                    setShareButtonState(button, 'Share', false);
                    getRuntimeElementById('athleteShareStatus').textContent = '';
                }, 1600);
            } catch (error) {
                if (!isCurrentAthleteShare(state) || state.menuVersion !== menuVersion || menu.hidden) return;
                if (recovery && manualLink) {
                    manualLink.value = sharePayload.url;
                    recovery.hidden = false;
                    // A failed copy needs the room more than the picture does.
                    const preview = menu.querySelector('.athlete-share-preview');
                    if (preview) preview.hidden = true;
                    if (document.activeElement === copyButton) {
                        manualLink.focus({ preventScroll: true });
                        manualLink.select();
                    }
                }
            } finally {
                if (isCurrentAthleteShare(state)) {
                    state.pending = null;
                    const retry = recovery && !recovery.hidden;
                    setShareMenuCopyState(retry ? 'Retry copy' : 'Copy link', false);
                    // Retry can wrap onto another line above the selected URL.
                    if (retry && state.menuVersion === menuVersion) keepAthleteShareMenuInView(menu);
                }
            }
        };
    }
}

function openAthleteShareMenu(button, sharePayload) {
    const menu = getRuntimeElementById('athleteShareMenu');
    const state = athleteShareState;
    if (!menu || !isCurrentAthleteShare(state)) {
        return;
    }

    if (state.feedbackTimer) window.clearTimeout(state.feedbackTimer);
    state.feedbackTimer = null;
    setShareButtonState(button, 'Share', false);
    getRuntimeElementById('athleteShareStatus').textContent = '';
    state.menuVersion++;
    configureAthleteShareMenu(button, sharePayload);
    menu.onwheel = window.lwcKeepPanelWheel;
    menu.hidden = false;
    menu.scrollTop = 0;
    void loadAthleteSharePreview(state, sharePayload.url);
    button.setAttribute('aria-expanded', 'true');

    const copyButton = getRuntimeElementById('copyAthleteProfileLink');
    if (copyButton) {
        copyButton.focus({ preventScroll: true });
    }
    keepAthleteShareMenuInView(menu);
    athleteShareLayoutCleanup?.();
    let layoutFrame = 0;
    const scheduleLayout = () => {
        if (layoutFrame) return;
        layoutFrame = requestAnimationFrame(() => {
            layoutFrame = 0;
            if (isCurrentAthleteShare(state) && !menu.hidden) keepAthleteShareMenuInView(menu);
        });
    };
    const observer = new ResizeObserver(scheduleLayout);
    // Observe the anchors, not the menu whose height the callback adjusts.
    observer.observe(button.parentElement);
    const modalContent = menu.closest('.modal-content');
    if (modalContent) {
        observer.observe(modalContent);
        const header = modalContent.querySelector('.modal-sticky-header');
        if (header) observer.observe(header);
        modalContent.addEventListener('scroll', scheduleLayout, { passive: true });
    }
    window.visualViewport?.addEventListener('resize', scheduleLayout);
    window.visualViewport?.addEventListener('scroll', scheduleLayout);
    scheduleLayout();
    athleteShareLayoutCleanup = () => {
        observer.disconnect();
        cancelAnimationFrame(layoutFrame);
        modalContent?.removeEventListener('scroll', scheduleLayout);
        window.visualViewport?.removeEventListener('resize', scheduleLayout);
        window.visualViewport?.removeEventListener('scroll', scheduleLayout);
    };
}

function configureAthleteShareButton(displayName, athleteSlug, ultimateRank) {
    const button = getRuntimeElementById('shareAthleteProfile');
    if (!button || !athleteSlug) return;
    resetAthleteShareState();
    const state = { button, requestId: currentAthleteModalRequestId, pending: null, menuVersion: 0, feedbackTimer: null };
    athleteShareState = state;

    const url = getCanonicalAthleteShareUrl(athleteSlug);
    const title = `${displayName} | Longevity World Cup`;
    const text = Number.isFinite(ultimateRank)
        ? `${displayName} is ranked #${ultimateRank} in the Longevity World Cup.`
        : `View ${displayName} in the Longevity World Cup.`;

    button.dataset.shareUrl = url;
    button.dataset.shareTitle = title;
    button.dataset.shareText = text;
    button.setAttribute('aria-label', `Share ${displayName}'s athlete profile`);
    setShareButtonState(button, 'Share', false);

    window.LwcShare?.onIntent?.(button, pressed => warmAthleteShareCard(state, url, pressed));

    button.onclick = async (event) => {
        event.preventDefault();
        event.stopPropagation();
        if (!isCurrentAthleteShare(state) || state.pending === 'native') return;
        if (button.getAttribute('aria-expanded') === 'true') {
            closeAthleteShareMenu({ restoreFocus: true });
            return;
        }

        if (state.feedbackTimer) window.clearTimeout(state.feedbackTimer);
        state.feedbackTimer = null;
        getRuntimeElementById('athleteShareStatus').textContent = '';

        const sharePayload = getAthleteSharePayload(button);

        if (!state.pending && shouldUseNativeAthleteShare(sharePayload)) {
            state.pending = 'native';
            setShareButtonState(button, 'Sharing…', true);
            try {
                await window.navigator.share(sharePayload);
            } catch (error) {
                if (isCurrentAthleteShare(state) && error?.name !== 'AbortError') {
                    openAthleteShareMenu(button, sharePayload);
                }
            } finally {
                if (isCurrentAthleteShare(state)) {
                    state.pending = null;
                    setShareButtonState(button, 'Share', false);
                }
            }
            return;
        }

        openAthleteShareMenu(button, sharePayload);
    };
}

document.addEventListener('click', function(event) {
    const menu = getRuntimeElementById('athleteShareMenu');
    const target = event.target && event.target.closest ? event.target : event.target?.parentElement;
    if (!menu || menu.hidden || !target || !target.closest) return;
    if (target.closest('#athleteShareMenu') || target.closest('#shareAthleteProfile')) return;
    closeAthleteShareMenu();
});

function handleAthleteModalLoadFailure(modalContent, athleteSlug, options, error) {
    window.__sharedAthletesRequest = null;

    // Keep readable server content when enhancement fails. The existing
    // retry control can retry the interactive details without blanking it.
    const preserveServerProfile = modalContent?.dataset.serverRenderedProfile === athleteSlug;

    if (modalContent) {
        modalContent.classList.toggle('has-load-error', !preserveServerProfile);
        modalContent.classList.remove('is-loading');
    }

    const athleteNameElement = getRuntimeElementById('athleteName');
    if (athleteNameElement && !preserveServerProfile) athleteNameElement.textContent = 'Athlete details unavailable';
    if (preserveServerProfile && athleteNameElement) {
        // Sharing the readable server profile needs only its name and canonical
        // slug; a failed enhancement must not leave this action disabled.
        configureAthleteShareButton(athleteNameElement.textContent.trim(), athleteSlug);
    }
    const stickyAthleteName = getRuntimeElementById('stickyAthleteName');
    if (stickyAthleteName && !preserveServerProfile) stickyAthleteName.textContent = 'Athlete details unavailable';
    const profilePic = getRuntimeElementById('modalProfilePic');
    if (profilePic && !preserveServerProfile) profilePic.alt = '';
    const loadError = getRuntimeElementById('athleteLoadError');
    if (loadError) {
        restoreInactiveProfileContent(loadError);
        loadError.hidden = false;
    }
    const retryButton = getRuntimeElementById('retryAthleteLoad');
    if (retryButton) {
        const retryOptions = options
            ? { ...options, restoreEnlargedState: undefined }
            : undefined;
        retryButton.onclick = () => window.openAthleteModalBySlug(athleteSlug, retryOptions);
    }

    if (options?.restoreEnlargedState && history.state?.modal === 'enlarged') {
        history.back();
    }

    console.error('Error fetching full athlete data:', error);
}

function documentLinksWithHref(href) {
    return [...document.links].filter(link => link.getAttribute('href') === href);
}

function captureAthleteDialogOrigin() {
    const opener = athleteDialogReturnFocus?.element;
    const href = opener?.getAttribute('href');
    return {
        scrollY: document.body.classList.contains('athlete-scroll-locked') ? savedBodyScroll : window.scrollY,
        href,
        documentLinkRegion: isAthleteDialogOnlyRuntime ? opener?.closest('[id][aria-busy]')?.id : null,
        documentLinkIndex: isAthleteDialogOnlyRuntime && href ? documentLinksWithHref(href).indexOf(opener) : null,
        portrait: opener?.matches('a.athlete-profile-link'),
        teams: [...runtimeRoot.querySelectorAll('#flagLeaderboard details[open]')].map(team => team.id)
    };
}

function restorePageAfterProfileReload() {
    const { restoreAthleteBoard: saved, ...state } = history.state || {};
    if (!saved) return;
    history.replaceState(state, '');
    // The browser restores the reloaded profile's top position after pageshow.
    // Hold its automatic restoration until our saved board position has won.
    if (saved.scrollMode) {
        const release = () => { history.scrollRestoration = saved.scrollMode; };
        if (document.readyState === 'complete') release();
        else window.addEventListener('pageshow', () => setTimeout(release, 0), { once: true });
    }
    if (isAthleteDialogOnlyRuntime) {
        if (document.activeElement && document.activeElement !== document.body && document.activeElement !== document.documentElement) return;
        const restoreLink = () => returnToProfileLink(saved.scrollY, documentLinksWithHref(saved.href)[saved.documentLinkIndex]);
        const region = document.getElementById(saved.documentLinkRegion);
        if (region?.getAttribute('aria-busy') !== 'true') return restoreLink();
        // A feed such as Highlights creates its links when its rows arrive.
        // A visitor who has already resumed reading controls their own focus.
        const stop = new AbortController();
        const ready = new MutationObserver(() => {
            if (region.getAttribute('aria-busy') === 'true') return;
            stop.abort();
            restoreLink();
        });
        ready.observe(region, { attributes: true, attributeFilter: ['aria-busy'] });
        stop.signal.addEventListener('abort', () => ready.disconnect(), { once: true });
        for (const event of ['pointerdown', 'keydown', 'wheel', 'pagehide']) {
            window.addEventListener(event, () => stop.abort(), { capture: true, signal: stop.signal });
        }
        return;
    }
    for (const id of saved.teams) {
        const team = document.getElementById(id);
        if (team instanceof HTMLDetailsElement) team.open = true;
    }
    const select = saved.teams.length ? '.flag-athlete-link' : 'a.athlete-name, a.athlete-profile-link, a.archive-profile';
    const links = [...runtimeRoot.querySelectorAll(select)].filter(link => link.getClientRects().length);
    const last = !saved.teams.length && links.find(link => link.getAttribute('href') === saved.lastProfile && link.matches('.athlete-name, .archive-profile'));
    const opener = links.find(link => link.getAttribute('href') === saved.href && link.matches('.athlete-profile-link') === Boolean(saved.portrait));
    returnToProfileLink(saved.scrollY, (saved.lastProfile !== saved.href && last) || opener);
}

function returnToProfileLink(scrollY, target) {
    window.scrollTo({ top: scrollY, behavior: 'instant' });
    if (target) {
        target.focus({ preventScroll: true });
        const rect = target.getBoundingClientRect();
        if (rect.top < 0 || rect.bottom > innerHeight) target.scrollIntoView({ block: 'center', behavior: 'instant' });
    }
}

// Record navigation intent before mutating the profile. History snapshots can
// otherwise force a layout of half-hydrated content. Each newer intent replaces
// the pending step immediately; only its request may commit profile content.
function syncAthleteDialogHistory(athleteSlug, options) {
    const pathnameBeforeOpen = window.location.pathname;
    if (!/^\/athlete\/[^/]+\/?$/.test(pathnameBeforeOpen)) {
        originalAthletelessURL = getAthletelessURL();
    }
    const historyMode = options?.historyMode || 'push';
    const previousState = history.state;
    if (historyMode === 'replace' || (historyMode === 'push'
        && previousState?.modal === 'details' && previousState.athlete === athleteSlug)) {
        replaceAthleteDialogHistory(athleteSlug);
    } else if (historyMode === 'step') {
        // Stepping swaps the profile in place: Back and Close still return
        // to the page the dialog was opened from.
        history.replaceState({ ...previousState, modal: 'details', athlete: athleteSlug }, '', `/athlete/${athleteSlug}`);
    } else if (historyMode === 'push') {
        const previousIsProfile = previousState?.modal === 'details' || previousState?.modal === 'enlarged';
        const previousDepth = previousState?.athleteDialogDepth;
        const depth = previousIsProfile
            ? (Number.isInteger(previousDepth) && previousDepth > 0
                ? previousDepth + (previousState.modal === 'enlarged' ? 2 : 1)
                : 0)
            : 1;
        const athleteBoardOrigin = previousIsProfile ? previousState.athleteBoardOrigin : captureAthleteDialogOrigin();
        history.pushState({ modal: 'details', athlete: athleteSlug, athleteDialogDepth: depth, athleteBoardOrigin }, '', `/athlete/${athleteSlug}`);
    }

}

function fetchFullAthleteData(athleteData, options) {
    window.initializeSharedPageData();
    rememberAthleteModalOpener(options);

    const athleteSlug = normalizeAthleteSlugForLookup(athleteData.athleteSlug || athleteData.name);
    const suppressGuessMyAge = !!(options && options.suppressGuessMyAge);
    const game = !suppressGuessMyAge && document.getElementById('playGuess')
        ? window.installPlayAssets('playGuess') : null;
    const requestId = ++currentAthleteModalRequestId;
    syncAthleteDialogHistory(athleteSlug, options);
    const modalContent = resetModalForLoading(athleteSlug, options?.historyMode === 'step');
    if (boardArrival?.pending) followSharedProfile(athleteData);
    if (modalContent && options?.historyMode !== 'step') delete modalContent.dataset.athleteStep;

    const athletesRequest = window.getPlayProfile?.() ?? window.getSharedAthletes();
    const hydrate = athletes => {
            if (requestId !== currentAthleteModalRequestId) return;
            const fullAthleteData = athleteData.archivedProfile || findFullAthleteBySlug(athletes, athleteSlug);
            if (!fullAthleteData) {
                throw new Error(`Full athlete data not found for ${athleteSlug}`);
            }

            const profileImageId = String(fullAthleteData.ProfileImageId || '').trim().toLowerCase();
            const guessStateIdentity = {
                ...athleteData,
                AthleteSlug: fullAthleteData.AthleteSlug,
                Name: fullAthleteData.Name,
                DisplayName: fullAthleteData.DisplayName,
                ProfileImageId: profileImageId
            };
            athleteData.profileImageId = profileImageId;
            if (modalContent) {
                modalContent.dataset.athleteSlug = athleteSlug;
                if (profileImageId) modalContent.dataset.profileImageId = profileImageId;
                else delete modalContent.dataset.profileImageId;
            }

            if (fullAthleteData.Disqualification) {
                initialAthleteSlugToSkipForGuessMyAge = '';
            } else if (initialAthleteSlugToSkipForGuessMyAge &&
                findAthleteDataBySlug(initialAthleteSlugToSkipForGuessMyAge) === athleteData) {
                markAthleteSkippedForGuessMyAge(guessStateIdentity);
                // This intent belongs only to the portrait resolved for the
                // initial direct route, not every later image for this athlete.
                initialAthleteSlugToSkipForGuessMyAge = '';
            } else {
                // Trigger the one-time legacy slug/name migration before badges
                // and modal state read from the content-addressed history.
                window.LwcGuessState?.get(guessStateIdentity);
            }
            const rankSummary = computeBestLeagueRank(fullAthleteData.Disqualification ? null : athleteData);

            // When the reader is already partway through the chart, keep the
            // numbers below it in place as its controls and legend appear.
            const stats = modalContent?.dataset.serverRenderedProfile === athleteSlug
                && modalContent.scrollTop > 0 ? getRuntimeElementById('athlete-stats') : null;
            const statsTop = stats?.getBoundingClientRect().top;
            const readingStats = stats && statsTop < modalContent.getBoundingClientRect().bottom
                && getRuntimeElementById('ageVisualization')?.getBoundingClientRect().top <= modalContent.getBoundingClientRect().top;

            populateModal(fullAthleteData, athleteData, rankSummary);
            if (!athleteData.archivedProfile && !fullAthleteData.Disqualification) {
                setProfileEditTarget({ athlete: fullAthleteData, athletes });
            }
            modalContent.querySelectorAll('[data-profile-pending]').forEach(element => {
                restoreInactiveProfileContent(element);
                element.hidden = false;
                element.removeAttribute('data-profile-pending');
            });

            updatePageTitleForAthlete(athleteData.displayName, rankSummary.ultimateRank, fullAthleteData.Disqualification);

            // Resolve the result with its profile; canvas work can follow the first paint.
            const clock = bloodworkMatchClock(athleteData) ?? (athleteData.bortzRankResult ? 'bortz' : 'pheno');
            const bioAge = clock === 'bortz' ? athleteData.lowestBortzAge : athleteData.lowestPhenoAge;
            const chronoAge = clock === 'bortz' ? athleteData.chronoAtLowestBortzAge : athleteData.chronoAtLowestPhenoAge;

            populateProofsGallery(fullAthleteData);
            const biomarkerHistory = buildBiomarkerHistory(fullAthleteData);
            renderBiomarkerHistory(biomarkerHistory, athletes);

            // Commit result text and controls with this identity. Only the
            // canvas dependency and construction wait until after its first paint.
            generateAgeVisualization(bioAge, chronoAge, athleteData, athleteData.playComparison?.peers.map(radarSample) ?? athleteResults, biomarkerHistory.clockResults,
                () => window.ensureChartJs(), clock);
            if (!modalContent) {
                console.error('Modal content element not found');
                return;
            }
            modalContent.removeAttribute('data-server-rendered-loading');
            modalContent.classList.remove('is-loading');
            // Keep the readable layout in place until loading ends. The compact
            // loading card can clamp native scroll even within a single frame.
            delete modalContent.dataset.serverRenderedProfile;

            modalContent.dataset.athleteSlug = athleteSlug;
            if (profileImageId) modalContent.dataset.profileImageId = profileImageId;
            else delete modalContent.dataset.profileImageId;

            if (readingStats) {
                const shift = stats.getBoundingClientRect().top - statsTop;
                if (Math.abs(shift) > 1) modalContent.scrollBy({ top: shift, behavior: 'instant' });
            }

            trackAthleteHeader(modalContent);
            rememberOtherAthlete(athleteData, options);
            updateAthleteDialogSteps();
            if (options?.place?.element.getClientRects().length) {
                holdAthleteReadingPlace(modalContent, options.place);
            }

            window.LwcAthleteHighlights?.show(athleteSlug);

            const gmaCard = getRuntimeElementById('guessAgeContainer');

            // always reset the Guess-My-Age UI first:
            modalContent.classList.remove('guess-mode', 'gma-fast', 'gma-result-ready');
            gmaCard?.classList.remove('gma-done');
            const athleteGuessState = window.LwcGuessState?.get(guessStateIdentity);
            // check if the user has hit “Skip All”
            const skipAll = window.LwcGuessState?.shouldSkipAll();

            const seen = window.LwcGuessState?.hasSeenPrompt();

            if (fullAthleteData.Disqualification) {
                gmaCard?.classList.add('gma-done');
            } else if (suppressGuessMyAge) {
                markAthleteSkippedForGuessMyAge(guessStateIdentity);
                modalContent.classList.remove('guess-mode');
                gmaCard?.classList.add('gma-done');
            } else if (!profileImageId) {
                // The game cannot safely accept a guess unless it can prove
                // which portrait the visitor saw.
                modalContent.classList.remove('guess-mode');
                gmaCard.classList.add('gma-done');
            } else if (skipAll) {
                // user opted out globally
                modalContent.classList.remove('guess-mode');
                gmaCard.classList.add('gma-done');
            } else if (athleteGuessState) {
                // already guessed or skipped this athlete
                modalContent.classList.remove('guess-mode');
                gmaCard.classList.add('gma-done');
            } else {
                // first time on *this* athlete
                modalContent.classList.add('guess-mode');
                window.LwcGuessState?.markPromptSeen();
            }

            const gmaSkipAllBtn = getRuntimeElementById('gmaSkipAll');
            if (gmaSkipAllBtn) {
                // reveal “Skip All” once they've skipped at least one athlete,
                // but hide it if they already chose skip-all
                const hasSkippedGuess = (window.LwcGuessState?.getAll() || [])
                    .some(entry => entry.state.skipped === true);
                if (!skipAll && hasSkippedGuess) {
                    gmaSkipAllBtn.style.display = 'inline-block';
                } else {
                    gmaSkipAllBtn.style.display = 'none';
                }
            }

            // stash the slug for your submit/skip handler
            modalContent.dataset.athleteSlug = athleteSlug;
            updateYourGuess();

            if (!suppressGuessMyAge) {
                if (seen) {
                    modalContent.classList.add('gma-fast');
                } else {
                    window.LwcGuessState?.markPromptSeen();
                }
            }

            const currentEnlargedState = history.state;
            if (currentEnlargedState?.modal === 'enlarged'
                && currentEnlargedState.athlete === athleteSlug
                && !restoreEnlargedViewFromHistory(currentEnlargedState)) {
                history.replaceState({ ...history.state, modal: 'details', athlete: athleteSlug }, '', window.location.href);
            }

            if (!athleteData.archivedProfile) attachStoryRing(athletes, fullAthleteData.AthleteSlug, requestId);
            modal.dispatchEvent(new Event('athlete-dialog-ready'));
            if (!modalContent.classList.contains('guess-mode')) preloadAthleteDialogNeighbours();

        };
    const failed = error => {
            if (requestId !== currentAthleteModalRequestId) return;
            handleAthleteModalLoadFailure(modalContent, athleteSlug, options, error);
        };
    // Reuse only the exact shared request's resolved snapshot. Refreshes and
    // image-identity updates replace that promise, so they cannot reuse stale
    // data. Cached steps commit in one turn instead of exposing a reset state
    // to mutation observers before an already-resolved promise resumes.
    if (!game && athleteDialogSnapshotRequest === athletesRequest && athleteDialogSnapshot) {
        try { hydrate(athleteDialogSnapshot); }
        catch (error) { failed(error); }
        return Promise.resolve();
    }
    const ready = game ? Promise.all([athletesRequest, game]).then(([athletes]) => athletes) : athletesRequest;
    return ready.then(athletes => {
        if (requestId !== currentAthleteModalRequestId) return;
        athleteDialogSnapshotRequest = athletesRequest;
        athleteDialogSnapshot = athletes;
        hydrate(athletes);
    }).catch(failed);
}

async function refreshAthleteAfterStaleGuess(athleteSlug) {
    const normalizedSlug = normalizeAthleteSlugForLookup(athleteSlug);
    if (!normalizedSlug) return false;
    const requestId = currentAthleteModalRequestId;

    try {
        const refreshUrl = `/api/data/athletes?profileImageRefresh=${Date.now()}`;
        const response = await fetchWithTimeout(refreshUrl, {
            cache: 'no-store',
            headers: { accept: 'application/json' }
        }, 10000);
        if (!response.ok) return false;

        const athletes = await response.json();
        if (!Array.isArray(athletes)) return false;
        if (requestId !== currentAthleteModalRequestId
            || modal.style.display !== 'block' || modal.classList.contains('fade-out')) return false;

        const fullAthleteData = findFullAthleteBySlug(athletes, normalizedSlug);
        const athleteData = findAthleteDataBySlug(normalizedSlug);
        if (!fullAthleteData || !athleteData) return false;

        // Replace the shared snapshot so the ordinary modal loader consumes
        // the same fresh portrait identity we just fetched.
        window.__sharedAthletesRequest = Promise.resolve(athletes);
        athleteData.profilePic = fullAthleteData.ProfilePic;
        athleteData.profilePicThumb = fullAthleteData.ProfilePicLeaderboardThumb
            || fullAthleteData.ProfilePicThumb
            || fullAthleteData.ProfilePic;
        athleteData.profileImageId = fullAthleteData.ProfileImageId;
        athleteData.Badges = Array.isArray(fullAthleteData.Badges)
            ? fullAthleteData.Badges
            : [];
        updateAthleteCrowdAge(normalizedSlug, fullAthleteData.CrowdAge, fullAthleteData.CrowdCount);

        await fetchFullAthleteData(athleteData, {
            historyMode: 'preserve'
        });
        const refreshedModalContent = runtimeRoot.querySelector('#detailsModal .modal-content');
        const refreshedProfileImageId = String(fullAthleteData.ProfileImageId || '')
            .trim()
            .toLowerCase();
        return refreshedProfileImageId.length > 0 &&
            refreshedModalContent?.dataset.profileImageId === refreshedProfileImageId &&
            !refreshedModalContent.classList.contains('has-load-error');
    } catch (error) {
        console.error('Error refreshing athlete after profile image change:', error);
        window.__sharedAthletesRequest = null;
        return false;
    }
}

function computeBestLeagueRank(athleteData) {
    if (!athleteData) {
        return {
            ultimateRank: null,
            bestCandidate: null,
            bestLeagueRank: null,
            bestLeagueName: 'Ultimate League',
            bestLeagueType: 'ultimate'
        };
    }

    if (!Array.isArray(athleteData.bestRankCandidates) || athleteData.bestRankCandidates.length === 0) {
        assignBestRankCandidates(athleteResults);
    }

    const ultimateRank = Number.isFinite(athleteData.rank) ? athleteData.rank : null;
    let candidates = Array.isArray(athleteData.bestRankCandidates)
        ? athleteData.bestRankCandidates
        : [];
    if (candidates.length === 0 && Number.isFinite(ultimateRank)) {
        candidates = [{
            rank: ultimateRank,
            leagueName: 'Ultimate League',
            leagueLabel: 'Ultimate League',
            leagueType: 'ultimate',
            href: '/leaderboard',
            targetBlank: true,
            tiePriority: 0
        }];
    }
    const best = candidates.slice().sort(compareBestRankCandidates)[0] || null;

    return {
        ultimateRank,
        bestCandidate: best,
        bestLeagueRank: best ? best.rank : ultimateRank,
        bestLeagueName: best ? best.leagueName : 'Ultimate League',
        bestLeagueType: best ? best.leagueType : 'ultimate'
    };
}

function getCompletedChronologicalAge(fullAthleteData, athleteData) {
    const dob = fullAthleteData && fullAthleteData.DateOfBirth;
    if (dob && typeof window.calculateCompletedYearsAtDate === 'function') {
        const asOf = window.biomarkerTestDay(fullAthleteData.Disqualification?.AsOf);
        return window.calculateCompletedYearsAtDate(
            new Date(Date.UTC(dob.Year, dob.Month - 1, dob.Day)),
            asOf ? new Date(asOf) : new Date()
        );
    }

    return Math.floor(athleteData.chronologicalAge);
}

function populateProfilePace(id, lowestAge, chronologicalAge, rank) {
    const pace = Number.isFinite(lowestAge) && Number.isFinite(chronologicalAge) && chronologicalAge > 0
        ? lowestAge / chronologicalAge : null;
    const available = Number.isFinite(pace);
    getRuntimeElementById(id + 'Container').hidden = !available;
    getRuntimeElementById(id).textContent = available ? pace.toFixed(2) : '';
    getRuntimeElementById(id + 'Rank').textContent = available && rank > 0 ? '#' + rank : '';
}

let profileEditTarget = null;
function setProfileEditTarget(target) {
    profileEditTarget = target;
    const link = getRuntimeElementById('editOwnProfile');
    if (!link) return;
    const athlete = target?.athlete;
    if (athlete && window.resolveRememberedAthlete(target.athletes) === athlete) {
        link.href = '/edit-profile#athlete=' + encodeURIComponent(athlete.AthleteSlug || athlete.Name);
        link.style.display = 'flex';
    } else {
        link.style.display = 'none';
        link.removeAttribute('href');
    }
}
window.addEventListener('storage', event => {
    if (profileEditTarget && (!event.key || event.key === 'selectedAthleteName')) setProfileEditTarget(profileEditTarget);
});
window.addEventListener('pageshow', event => {
    if (event.persisted && profileEditTarget) setProfileEditTarget(profileEditTarget);
});

function populateModal(fullAthleteData, athleteData, rankSummary) {
    restoreInactiveProfileContent(runtimeRoot.querySelector('.athlete-info-table'));
    const ultimateRank = rankSummary ? rankSummary.ultimateRank : athleteData.rank;
    const modalDisplayName = (fullAthleteData.DisplayName && fullAthleteData.DisplayName.trim()) ? fullAthleteData.DisplayName.trim() : fullAthleteData.Name;
    const ruling = fullAthleteData.Disqualification;
    const isPro = !ruling && athleteData.bortzAgeReduction != null && Number.isFinite(athleteData.bortzAgeReduction);
    runtimeRoot.querySelectorAll('#detailsModal .pro-badge, #stickyProBadge').forEach(badge => setProfileProBadge(badge, isPro));
    const shareSlugSource = String(fullAthleteData.AthleteSlug || athleteData.athleteSlug || athleteData.slug || modalDisplayName).replace(/_/g, '-');
    const shareAthleteSlug = window.slugifyName(shareSlugSource, true);
    const athleteNameElement = getRuntimeElementById('athleteName');
    athleteNameElement.textContent = modalDisplayName;
    renderProfileRankings(athleteData, ultimateRank);
    configureAthleteShareButton(modalDisplayName, shareAthleteSlug, ultimateRank);

    const stickyAthleteName = getRuntimeElementById('stickyAthleteName');
    if (stickyAthleteName) {
        stickyAthleteName.textContent = modalDisplayName;
    }
    const decision = getRuntimeElementById('athleteRuling');
    decision.hidden = !ruling;
    getRuntimeElementById('athleteRankContainer').hidden = !!ruling;
    getRuntimeElementById('chronologicalAgeContainer').querySelector('strong').textContent =
        ruling?.AsOf ? 'Age at last test' : 'Chronological age';
    if (ruling) {
        for (const link of decision.querySelectorAll('[data-ruling-link]')) link.href = ruling.Ruling;
        decision.querySelector('.ruling-evidence').href = ruling.Evidence;
        if (ruling.Deceased) {
            for (const heading of [athleteNameElement, stickyAthleteName]) {
                heading?.insertAdjacentHTML('beforeend', ' <span class="profile-deceased" role="img" aria-label="Deceased">†</span>');
            }
        }
    }

    const profilePic = getRuntimeElementById('modalProfilePic');
    profilePic.src = getAthletePortraitUrl(fullAthleteData);
    profilePic.dataset.fullSrc = fullAthleteData.ProfilePic || profilePic.src;
    profilePic.alt = `${modalDisplayName} Profile Picture`;
    // This control survives paging and also appears in hidden-identity rounds.
    profilePic.setAttribute('aria-label', 'Enlarge athlete profile picture');
    profilePic.loading = 'eager';
    profilePic.classList.remove('portrait-fallback');
    wirePortraitFallback(profilePic, fullAthleteData);
    const stickyPortrait = getRuntimeElementById('stickyAthletePortrait');
    if (stickyPortrait) {
        stickyPortrait.dataset.athleteName = modalDisplayName;
        stickyPortrait.dataset.lwcImageRole = profilePic.dataset.lwcImageRole || 'athlete';
        stickyPortrait.src = profilePic.src;
        stickyPortrait.hidden = !profilePic.src;
        stickyPortrait.onerror = () => { stickyPortrait.hidden = true; };
    }

    const athleteProfileEl = getRuntimeElementById('athlete-profile');
    if (athleteProfileEl) {
        athleteProfileEl.dataset.athlete = athleteData.archivedProfile || ruling ? '' : fullAthleteData.Name;
        if (isPro) athleteProfileEl.classList.add('is-pro');
        else athleteProfileEl.classList.remove('is-pro');
    }
    const modalStickyHeader = getRuntimeElementById('modalStickyHeader');
    if (modalStickyHeader) {
        if (isPro) modalStickyHeader.classList.add('is-pro');
        else modalStickyHeader.classList.remove('is-pro');
    }

    const athleteBio = getRuntimeElementById('athleteBio');
    const why = String(fullAthleteData.Why ?? '');
    athleteBio.textContent = why;
    // Match .NET TrimStart without changing any athlete-authored characters.
    const whyStart = why.replace(/^\p{White_Space}+/u, '');
    athleteBio.hidden = whyStart.length === 0;
    athleteBio.toggleAttribute('data-leading-quote', /^["'“‘„«‹「『]/u.test(whyStart));

    updateBestStanding(rankSummary?.bestCandidate);
    getRuntimeElementById('athleteDivision').innerHTML = ruling ? escapeHtml(athleteData.division) : renderLeagueStanding(athleteData.division, athleteData.ranks);
    getRuntimeElementById('athleteGeneration').innerHTML = renderLeagueStanding(athleteData.generation, athleteData.ranks);
    getRuntimeElementById('athleteGenerationContainer').hidden = !athleteData.generation;
    getRuntimeElementById('athleteFlag').innerHTML = renderAthleteFlagDetail(fullAthleteData.Flag || athleteData.canonicalFlag, athleteData);
    // The server-rendered profile is already on screen: hydrate its tiles in place.
    if (!runtimeRoot.querySelector('#detailsModal .modal-content')?.hasAttribute('data-server-rendered-profile')) animateProfileStandings();
    renderPortraitFlagMark(fullAthleteData.Flag || athleteData.canonicalFlag);
    const completedAge = getCompletedChronologicalAge(fullAthleteData, athleteData);
    getRuntimeElementById('chronologicalAge').textContent = Number.isFinite(completedAge) ? completedAge.toString() : '';
    getRuntimeElementById('chronologicalAgeContainer').hidden = !Number.isFinite(completedAge);
    updateCrowdContainer(athleteData.crowdAge, athleteData.crowdCount);
    updateYourGuess();
    const lowestBortzAgeEl = getRuntimeElementById('lowestBortzAge');
    const lowestBortzAgeContainer = getRuntimeElementById('lowestBortzAgeContainer');
    if (athleteData.lowestBortzAge != null && Number.isFinite(athleteData.lowestBortzAge)) {
        lowestBortzAgeEl.textContent = athleteData.lowestBortzAge.toFixed(1);
        lowestBortzAgeContainer.hidden = false;
    } else {
        lowestBortzAgeEl.textContent = '';
        lowestBortzAgeContainer.hidden = true;
    }
    const hasPhenoAge = Number.isFinite(athleteData.lowestPhenoAge);
    getRuntimeElementById('lowestPhenoAge').textContent = hasPhenoAge ? athleteData.lowestPhenoAge.toFixed(1) : '';
    getRuntimeElementById('lowestPhenoAgeContainer').hidden = !hasPhenoAge;
    const bortzAgeReductionContainer = getRuntimeElementById('bortzAgeReductionContainer');
    const bortzAgeReductionLabel = getRuntimeElementById('bortzAgeReductionAccelerationLabel');
    if (athleteData.bortzAgeReduction != null && Number.isFinite(athleteData.bortzAgeReduction)) {
        bortzAgeReductionLabel.textContent = athleteData.bortzAgeReduction < 0 ? "Bortz Age reduction" : "Bortz Age acceleration";
        getRuntimeElementById('bortzAgeReduction').textContent = (athleteData.bortzAgeReduction >= 0 ? "+" : "") + athleteData.bortzAgeReduction.toFixed(1);
        getRuntimeElementById('bortzAgeReductionPercent').textContent = Number.isFinite(athleteData.bortzAgeReductionPercent) ? athleteData.bortzAgeReductionPercent.toFixed(1) : '';
        getRuntimeElementById('bortzAgeReductionPercent').parentElement.hidden = !Number.isFinite(athleteData.bortzAgeReductionPercent);
        bortzAgeReductionContainer.hidden = false;
    } else {
        bortzAgeReductionContainer.hidden = true;
    }
    getRuntimeElementById('ageReductionAccelerationLabel').textContent = athleteData.ageReduction < 0 ? "Pheno Age reduction" : "Pheno Age acceleration";
    getRuntimeElementById('ageReduction').textContent = Number.isFinite(athleteData.ageReduction)
        ? (athleteData.ageReduction >= 0 ? "+" : "") + athleteData.ageReduction.toFixed(1) : '';
    getRuntimeElementById('ageReductionContainer').hidden = !Number.isFinite(athleteData.ageReduction);
    getRuntimeElementById('ageReductionPercent').textContent = Number.isFinite(athleteData.ageReductionPercent) ? athleteData.ageReductionPercent.toFixed(1) : '';
    getRuntimeElementById('ageReductionPercent').parentElement.hidden = !Number.isFinite(athleteData.ageReductionPercent);
    const paceRank = type => athleteData.bestRankCandidates?.find(candidate => candidate.leagueType === type)?.rank;
    populateProfilePace('bortzPaceOfAging', athleteData.lowestBortzAge, athleteData.chronoAtLowestBortzAge, paceRank('bortz-pace'));
    populateProfilePace('paceOfAging', athleteData.lowestPhenoAge, athleteData.chronoAtLowestPhenoAge, paceRank('pheno-pace'));
    renderAgeLanes({
        now: athleteData.chronologicalAge,
        bortz: ageLane(athleteData.lowestBortzAge, athleteData.bortzRankResult, athleteData.chronoAtLowestBortzAge),
        pheno: ageLane(athleteData.lowestPhenoAge, athleteData.phenoRankResult, athleteData.chronoAtLowestPhenoAge)
    });
    updateAthleteInfoGrouping();

    deferUnavailableProfileFacts();

    // Personal Link
    const personalLinkElement = getRuntimeElementById('personalLink');
    const personalLink = window.normalizeWebUrl(athleteData.personalLink);
    if (personalLink) {
        personalLinkElement.href = personalLink;
        personalLinkElement.style.display = 'flex';
        personalLinkElement.title = `Visit personal page of ${modalDisplayName}`;
    } else {
        personalLinkElement.style.display = 'none';
    }

    // Media Contact
    const mediaContactElement = getRuntimeElementById('mediaContact');
    const mediaContact = window.parseMediaContact(athleteData.mediaContact);
    if (mediaContact) {
        if (mediaContact.href) {
            mediaContactElement.href = mediaContact.href;
            mediaContactElement.innerHTML = `${window.getIcon(athleteData.mediaContact)} Media contact`;
            mediaContactElement.setAttribute('aria-label', 'Contact the athlete');
        } else {
            mediaContactElement.removeAttribute('href');
            mediaContactElement.textContent = athleteData.mediaContact;
            mediaContactElement.removeAttribute('aria-label');
        }
        mediaContactElement.style.display = 'flex';
        mediaContactElement.title = mediaContact.isEmail ? `Email ${modalDisplayName}` : `Contact ${modalDisplayName}`;
    } else {
        mediaContactElement.style.display = 'none';
    }

    // — Add badge strip into the modal —
    const modalBadgeSection = getRuntimeElementById('modalBadgeStrip');
    setModalBadgeExplainer(modalBadgeSection, null);
    modalBadgeSection.replaceChildren();
    // Clone athleteData but disable personalLink for modal badges
    const athleteForBadges = { ...athleteData, personalLink: null };
    if (!ruling) window.setBadges(athleteForBadges, modalBadgeSection);

    // wrap each badge in a column with its name
    const badges = Array.from(modalBadgeSection.children);
    modalBadgeSection.replaceChildren();
    badges.forEach(badge => {
        const fullTitle = badge.getAttribute('title') || '';
        const colonIndex = fullTitle.indexOf(':');
        let titlePart = fullTitle;
        let detailPart = '';
        if (colonIndex !== -1) {
            titlePart = fullTitle.slice(0, colonIndex);       // before the colon
            detailPart = fullTitle.slice(colonIndex + 1).trim(); // after the colon
        }

        const wrapper = document.createElement('div');
        wrapper.classList.add('modal-badge-item');
        const toggle = document.createElement('button');
        toggle.type = 'button';
        toggle.className = 'modal-badge-toggle';
        toggle.setAttribute('aria-expanded', 'false');
        toggle.setAttribute('aria-label', fullTitle ? `Show badge details: ${fullTitle}` : 'Show badge details');
        badge.removeAttribute('title');
        if (!badge.matches('a')) {
            badge.removeAttribute('tabindex');
            badge.removeAttribute('aria-label');
            badge.removeAttribute('role');
            badge.removeAttribute('aria-haspopup');
            badge.setAttribute('aria-hidden', 'true');
            toggle.appendChild(badge);
        } else wrapper.appendChild(badge);

        const label = document.createElement('span');
        label.classList.add('modal-badge-name');
        const title = document.createElement('span');
        title.className = 'modal-badge-title';
        title.textContent = titlePart;
        label.appendChild(title);
        if (detailPart) {
            const detail = document.createElement('span');
            detail.className = 'modal-badge-detail';
            detail.textContent = detailPart;
            label.appendChild(detail);
        }
        toggle.appendChild(label);
        wrapper.appendChild(toggle);

        toggle.addEventListener('click', () => {
            setModalBadgeExplainer(modalBadgeSection, wrapper.classList.contains('expanded') ? null : wrapper);
        });
        wrapper.addEventListener('keydown', (event) => {
            if (event.key === 'Escape' && wrapper.classList.contains('expanded')) {
                event.stopPropagation();
                setModalBadgeExplainer(modalBadgeSection, null);
                return;
            }
        });
        modalBadgeSection.appendChild(wrapper);
    });

}

// The shelf keeps its grid still: a chosen badge's explanation opens as one
// panel under that badge's row, with a caret pointing back at the badge.
let modalBadgeExplainerObserver = null;
let modalBadgeExplainerFrame = 0;

function setModalBadgeExplainer(shelf, item) {
    modalBadgeExplainerObserver?.disconnect();
    modalBadgeExplainerObserver = null;
    cancelAnimationFrame(modalBadgeExplainerFrame);
    modalBadgeExplainerFrame = 0;
    shelf.querySelectorAll('.modal-badge-item.expanded').forEach(open => {
        open.classList.remove('expanded');
        const toggle = open.querySelector('.modal-badge-toggle');
        toggle?.setAttribute('aria-expanded', 'false');
        toggle?.removeAttribute('aria-controls');
    });
    shelf.querySelector('.modal-badge-explainer')?.remove();
    if (!item) return;

    const detail = item.querySelector('.modal-badge-detail');
    const title = item.querySelector('.modal-badge-title');
    if (!detail && !title) return;

    item.classList.add('expanded');
    const toggle = item.querySelector('.modal-badge-toggle');
    toggle.setAttribute('aria-expanded', 'true');

    const panel = document.createElement('div');
    panel.className = 'modal-badge-explainer';
    panel.id = 'modalBadgeExplainer';
    panel.setAttribute('role', 'region');
    const medal = item.querySelector('.badge-class');
    if (medal) {
        panel.appendChild(window.LwcBadges.makeMedal(medal, 'badge-explainer-medal'));
        panel.classList.add('has-badge-replica');
    }
    const heading = document.createElement('strong');
    heading.className = 'modal-badge-explainer-title';
    heading.id = 'modalBadgeExplainerTitle';
    panel.setAttribute('aria-labelledby', heading.id);
    heading.textContent = title ? title.textContent : '';
    panel.appendChild(heading);
    if (detail) {
        const text = document.createElement('span');
        text.className = 'modal-badge-explainer-detail';
        text.textContent = detail.textContent;
        panel.appendChild(text);
    }
    toggle.setAttribute('aria-controls', panel.id);

    const items = Array.from(shelf.querySelectorAll('.modal-badge-item'));
    const selectedIndex = items.indexOf(item);
    const placePanel = () => {
        if (!shelf.isConnected || !item.isConnected || !shelf.getClientRects().length) {
            setModalBadgeExplainer(shelf, null);
            return;
        }
        const style = getComputedStyle(shelf);
        let columns;
        if (style.display === 'flex') {
            // Short shelves wrap equal-width cells, centered on each line.
            const contentWidth = parseFloat(style.width) - parseFloat(style.borderLeftWidth) - parseFloat(style.borderRightWidth)
                - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
            const gap = parseFloat(style.columnGap);
            columns = Math.max(1, Math.floor((contentWidth + gap) / (parseFloat(getComputedStyle(item).width) + gap)));
        } else {
            columns = style.gridTemplateColumns.split(' ').length;
        }
        const nextRow = (Math.floor(selectedIndex / columns) + 1) * columns;
        const rowEnd = items[Math.min(nextRow, items.length) - 1];
        if (rowEnd.nextElementSibling !== panel) rowEnd.after(panel);
        // Layout coordinates keep the caret on target during medal and card animations.
        const caret = Math.round(item.offsetLeft + item.offsetWidth / 2 - panel.offsetLeft) + 'px';
        if (panel.style.getPropertyValue('--explainer-caret') !== caret) panel.style.setProperty('--explainer-caret', caret);
    };
    placePanel();
    // Container and font changes can alter row placement without window resize.
    modalBadgeExplainerObserver = new ResizeObserver(() => {
        cancelAnimationFrame(modalBadgeExplainerFrame);
        modalBadgeExplainerFrame = requestAnimationFrame(placePanel);
    });
    modalBadgeExplainerObserver.observe(shelf);
    modalBadgeExplainerObserver.observe(item);
}

// Keep raw chart units separate from the clock inputs. Bortz derives two
// absolute counts from the panel's WBC and the reported percentages.
const resultBiomarkers = {
    'WBC (10^3 cells/µL)': { field: 'Wbc1000cellsuL', pheno: 'wbc' },
    'Lymphocytes (%)': { field: 'LymPc', bortz: 'lymphocyte_percentage', pheno: 'lymphocyte' },
    'Neutrophils (%)': { field: 'NeutrophilPc', bortz: 'neutrophil_percentage', byCount: true },
    'Monocytes (%)': { field: 'MonocytePc', bortz: 'monocyte_percentage', byCount: true },
    'RBC (10¹²/L)': { field: 'Rbc10e12L', bortz: 'rbc' },
    'MCV (fL)': { field: 'McvFL', bortz: 'mcv', pheno: 'mcv' },
    'MCH (pg)': { field: 'MchPg', bortz: 'mch' },
    'RDW (%)': { field: 'RdwPc', bortz: 'rdw', pheno: 'rcdw' },
    'Albumin (g/L)': { field: 'AlbGL', bortz: 'albumin', pheno: 'albumin' },
    'ALT (U/L)': { field: 'AltUL', bortz: 'alt' },
    'ALP (U/L)': { field: 'AlpUL', bortz: 'alp', pheno: 'ap' },
    'GGT (U/L)': { field: 'GgtUL', bortz: 'ggt' },
    'Urea (mmol/L)': { field: 'UreaMmolL', bortz: 'urea' },
    'Creatinine (µmol/L)': { field: 'CreatUmolL', bortz: 'creatinine', pheno: 'creatinine' },
    'Cystatin C (mg/L)': { field: 'CystatinCMgL', bortz: 'cystatin_c' },
    'Glucose (mmol/L)': { field: 'GluMmolL', bortz: 'glucose', pheno: 'glucose' },
    'HbA1c (mmol/mol)': { field: 'Hba1cMmolMol', bortz: 'hba1c' },
    'Cholesterol (mmol/L)': { field: 'CholesterolMmolL', bortz: 'cholesterol' },
    'ApoA1 (g/L)': { field: 'ApoA1GL', bortz: 'apoa1' },
    'CRP (mg/L)': { field: 'CrpMgL', bortz: 'crp', pheno: 'crp' },
    'SHBG (nmol/L)': { field: 'ShbgNmolL', bortz: 'shbg' },
    'Vitamin D (nmol/L)': { field: 'VitaminDNmolL', bortz: 'vitamin_d' }
};

const resultFields = Object.values(resultBiomarkers).map(marker => marker.field);

function buildBiomarkerHistory(fullAthleteData) {
    const dob = new Date(
        fullAthleteData.DateOfBirth.Year,
        fullAthleteData.DateOfBirth.Month - 1,
        fullAthleteData.DateOfBirth.Day
    );

    const chartData = scoreBloodDraws(fullAthleteData, dob)
        .filter(({ entry }) => resultFields.some(field => isBiomarkerHistoryValue(entry[field])))
        .sort((a, b) => a.day < b.day ? -1 : a.day > b.day ? 1 : 0);

    const labels = chartData.map(draw => draw.day);
    const phenoAges = [];
    const bortzAges = [];
    const chronologicalAges = [];
    const biomarkersRaw = Object.fromEntries(Object.entries(resultBiomarkers).map(([key, { field }]) =>
        [key, chartData.map(({ entry }) => entry[field] ?? null)]));
    const clockResults = { pheno: [], bortz: [] };
    const crpUpperBounds = new Set();

    for (const { entry, day, chrono, pheno, bortz } of chartData) {
        chronologicalAges.push(chrono);
        phenoAges.push(pheno?.bio ?? null);
        bortzAges.push(bortz?.bio ?? null);
        // A date can contain more than one report, and a partial report
        // need not appear on either clock. Carry the actual sheet column.
        const historyIndex = phenoAges.length - 1;
        if (pheno) clockResults.pheno.push({ ...pheno, historyIndex });
        if (bortz) clockResults.bortz.push({ ...bortz, historyIndex });

        const report = fullAthleteData.CrpReports?.[entry.Date];
        if (typeof report === 'string') {
            const limit = /^(?:<\s*|less than )([\d.,]+)\s+mg\/(d?l)$/i.exec(report);
            if (limit) {
                const mgL = Number(limit[1].replace(',', '.')) * (limit[2].length === 2 ? 10 : 1);
                if (mgL > 0 && Math.abs(mgL - entry.CrpMgL) <= mgL * 1e-14) crpUpperBounds.add(day);
            }
        }
    }

    return { labels, phenoAges, bortzAges, chronologicalAges, biomarkersRaw, clockResults, crpUpperBounds,
        athleteKey: normalizeAthleteSlugForLookup(fullAthleteData.AthleteSlug || fullAthleteData.Name),
        athleteName: fullAthleteData.DisplayName || fullAthleteData.Name };

}

// Use the radar's domain order. The stable sort keeps the calculator order
// within each group, the clocks first and any unassigned measurements last.
function orderResultsByDomain(measures) {
    const domains = window.getResultDomains?.() || [];
    for (const measure of measures) {
        const marker = resultBiomarkers[measure.key];
        const index = marker ? domains.findIndex(({ ids }) =>
            ids.includes(`bortz:${marker.bortz}`) || ids.includes(`pheno:${marker.pheno}`)) : -1;
        measure.domain = domains[index]?.label;
        measure.order = measure.clock ? -1 : index < 0 ? domains.length : index;
    }
    measures.sort((a, b) => a.order - b.order);
}

// Keep the rows with their measured columns. Hover and redraw can then
// check a domain without querying or measuring anything on the sheet.
const resultDomainRows = new Map();
let resultDomainVisit = null;
let resultDomainMark = null;

function getAthleteDialogScroller() {
    const modalContent = modal?.querySelector('.modal-content');
    return modal?.style.display === 'block' && modalContent && !modalContent.matches('.is-loading, .has-load-error, .guess-mode') ? modalContent : null;
}

function scrollAthleteDialog(modalContent, top) {
    const instant = window.matchMedia('(prefers-reduced-motion: reduce)').matches
        || Math.abs(top - modalContent.scrollTop) < 1;
    modalContent.scrollTo({ top: Math.max(0, top), behavior: instant ? 'instant' : 'smooth' });
    return instant;
}

function markResultDomain(modalContent, group, clock, index, instant) {
    resultDomainMark?.abort();
    const mark = resultDomainMark = new AbortController();
    const { signal } = mark;
    const rows = group.map(item => item.row);
    const rings = [];
    const settle = () => {
        if (signal.aborted || rows[0].classList.contains('result-domain-lit')) return;
        for (const { row, indices } of group) {
            row.style.setProperty('--result-domain-accent', `var(--athlete-modal-chart-${clock})`);
            row.classList.add('result-domain-lit');
            // The figure stays the latest. Ring the selected test only
            // when there is a later measurement for this particular row.
            if (index === indices.at(-1)) continue;
            const dot = row.querySelectorAll('.biomarker-overview-trend circle')[indices.indexOf(index)];
            if (dot) {
                dot.classList.add('is-radar-reading');
                rings.push(dot);
            }
        }
        const visible = new Set();
        const watch = new IntersectionObserver(entries => {
            for (const entry of entries) {
                if (entry.isIntersecting) visible.add(entry.target);
                else visible.delete(entry.target);
            }
            if (!visible.size && !paperMedia.matches) mark.abort();
        }, { root: modalContent });
        rows.forEach(row => watch.observe(row));
        signal.addEventListener('abort', () => watch.disconnect(), { once: true });
    };
    if (instant) settle();
    else {
        modalContent.addEventListener('scrollend', settle, { once: true, signal });
        const fallback = setTimeout(settle, 1500);
        signal.addEventListener('abort', () => clearTimeout(fallback), { once: true });
    }
    modalContent.addEventListener('pointerdown', event => {
        if (!rows.some(row => row.contains(event.target))) mark.abort();
    }, { capture: true, signal });
    signal.addEventListener('abort', () => {
        rows.forEach(row => row.classList.remove('result-domain-lit'));
        rings.forEach(dot => dot.classList.remove('is-radar-reading'));
        resultDomainMark = null;
    }, { once: true });
}

function showResultDomain(domain, { keyboard = false, visit = null } = {}) {
    const modalContent = getAthleteDialogScroller();
    const radar = getRuntimeElementById('ageRadarChart');
    const labels = getRuntimeElementById('athlete-biomarkers')?._biomarkerHistory?.labels;
    if (!modalContent || !radar || !labels) return false;
    const slug = modalContent.dataset.athleteSlug;
    const clock = visit?.clock ?? radar.dataset.clock;
    // Count reports on the same day so earlier backfills do not shift a saved visit.
    const index = visit?.day ? labels.indexOf(visit.day) + visit.ordinal : Number(radar.dataset.resultIndex);
    const day = labels[index];
    if (!day || (visit?.day && (day !== visit.day || !window.selectAgeRadarReading?.(clock, index)))) return false;
    const group = resultDomainRows.get(domain)?.filter(({ row, indices }) =>
        indices.includes(index) && row.getClientRects().length);
    if (!group?.length) return false;

    // Read the layout once, before changing focus, highlights or scroll position.
    const first = group[0].row;
    const last = group.at(-1).row;
    const detail = last.nextElementSibling;
    const view = modalContent.getBoundingClientRect();
    const cover = getRuntimeElementById('modalStickyHeader')?.getBoundingClientRect().height ?? 0;
    const start = first.getBoundingClientRect().top;
    const end = (detail?.matches('.result-detail-row:not([hidden])') ? detail : last).getBoundingClientRect().bottom;
    const clear = modalContent.clientHeight - cover;
    const top = start - view.top - modalContent.clientTop + modalContent.scrollTop;
    if (!visit) {
        const wrapper = getRuntimeElementById('ageRadarWrapper');
        visit = { athlete: slug, domain, keyboard, clock, day, ordinal: index - labels.indexOf(day),
            radarOffset: wrapper.getBoundingClientRect().top - view.top - modalContent.clientTop };
        const state = history.state;
        const depth = state?.athleteDialogDepth ?? 0;
        if (state?.modal === 'details' && state.athlete === slug && Number.isInteger(depth)) {
            // One Back returns to the radar even after choosing a second domain.
            if (state.resultDomain?.athlete === slug) history.replaceState({ ...state, resultDomain: visit }, '');
            else history.pushState({ ...state, athleteDialogDepth: depth > 0 ? depth + 1 : 0, resultDomain: visit }, '');
        }
    }
    resultDomainVisit = visit;
    const instant = scrollAthleteDialog(modalContent, top - cover - Math.max(12, (clear - (end - start)) / 3));
    markResultDomain(modalContent, group, clock, index, instant);
    first.querySelector('th button')?.focus({ preventScroll: true, focusVisible: keyboard });
    return true;
}

window.athleteResultDomains = {
    has: domain => resultDomainRows.has(domain),
    show: showResultDomain
};

// A reload or a return from another profile needs the same path as Forward,
// but only once the matching profile has finished rendering.
function restoreResultDomain(state) {
    const content = getAthleteDialogScroller();
    if (!content || state?.modal !== 'details' || state.athlete !== content.dataset.athleteSlug) return;
    const visit = state.resultDomain;
    if (visit?.athlete === state.athlete) {
        showResultDomain(visit.domain, { visit, keyboard: visit.keyboard });
        return;
    }
    const back = resultDomainVisit;
    resultDomainVisit = null;
    resultDomainMark?.abort();
    const wrapper = getRuntimeElementById('ageRadarWrapper');
    if (back?.athlete !== state.athlete || back.radarOffset == null || !wrapper?.getClientRects().length) return;
    // Keep the reading where it was, within the space left below the header after a resize.
    const dial = wrapper.getBoundingClientRect();
    const top = content.getBoundingClientRect().top + content.clientTop;
    const cover = getRuntimeElementById('modalStickyHeader')?.getBoundingClientRect().height ?? 0;
    const offset = Math.max(cover + 1, Math.min(back.radarOffset, content.clientHeight - dial.height - 1));
    scrollAthleteDialog(content, content.scrollTop + dial.top - top - offset);
    window.markAgeRadarDomain?.(back.domain, !!back.keyboard);
}

modal.addEventListener('athlete-dialog-ready', () => restoreResultDomain(history.state));

const biomarkerHistoryDateFormat = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });

function biomarkerHistoryTimestamp(value) {
    const day = window.biomarkerTestDay(value);
    return day ? Date.parse(day) : NaN;
}

function formatResultDate(date) {
    return biomarkerHistoryDateFormat.format(new Date(date));
}

function isBiomarkerHistoryValue(value) {
    return (typeof value === 'number' || typeof value === 'string' && value.trim() !== '') && Number.isFinite(Number(value));
}

function resultDecimalPlaces(value) {
    const [significand, exponent = '0'] = String(value).toLowerCase().split('e');
    return Math.max(0, (significand.split('.')[1] || '').length - Number(exponent));
}

const whiteCellDifferentials = new Set(['Lymphocytes (%)', 'Monocytes (%)', 'Neutrophils (%)']);

function getResultSeries(history, key) {
    if (key === 'bortz') return { key, clock: key, values: history.bortzAges };
    if (key === 'pheno') return { key, clock: key, values: history.phenoAges };
    return {
        key, values: history.biomarkersRaw[key],
        whiteCellCounts: whiteCellDifferentials.has(key) ? history.biomarkersRaw['WBC (10^3 cells/µL)'] : null,
        upperBounds: key === 'CRP (mg/L)' ? history.crpUpperBounds : null
    };
}

function resultDisplayDecimals(measure, index) {
    if (measure.clock) return 1;
    const value = measure.values[index];
    const decimals = resultDecimalPlaces(value);
    if (typeof value !== 'number' || decimals < 12) return decimals;
    // Legacy records retain canonical values, not the input unit or precision.
    // Abbreviate only long tails reproduced EXACTLY by a supported calculator
    // conversion of a short lab reading. Other high precision (including tiny
    // measurements and explicitly supplied decimal strings) stays intact.
    // Absolute differentials use the total white-cell count from the same lab panel.
    const wbc = measure.whiteCellCounts?.[index];
    if (isBiomarkerHistoryValue(wbc) && wbc > 0) {
        const count = Number((value * wbc / 100).toFixed(4));
        if (count > 0 && (count / wbc * 100 === value || count * 100 / wbc === value)) {
            const rounded = Number(value.toFixed(2));
            return rounded === 0 ? decimals : resultDecimalPlaces(rounded);
        }
    }
    const factors = {
        'Albumin (g/L)': [0.1], 'Creatinine (µmol/L)': [0.0113], 'Glucose (mmol/L)': [18.016],
        'CRP (mg/L)': [0.1], 'Cystatin C (mg/L)': [0.1], 'Vitamin D (nmol/L)': [0.4],
        'ApoA1 (g/L)': [100], 'Urea (mmol/L)': [6, 2.801], 'Cholesterol (mmol/L)': [38.67], 'SHBG (nmol/L)': [0.0347]
    }[measure.key] || [];
    for (const factor of factors) {
        const inverse = 1 / factor;
        for (let precision = 0; precision <= 4; precision++) {
            const input = Number((value * factor).toFixed(precision));
            if (input !== 0 && (input / factor === value || input * inverse === value))
                return resultDecimalPlaces(Number(value.toFixed(2)));
            // Older canonical -> alternate unit -> canonical round trips can
            // add a binary tail too. Keep the short canonical value's own
            // precision rather than imposing two decimals on these readings.
            const canonical = Number(value.toFixed(precision));
            if (canonical !== 0 && [canonical * factor / factor, canonical / factor * factor,
                canonical * inverse / inverse, canonical / inverse * inverse].includes(value))
                return resultDecimalPlaces(canonical);
        }
    }
    return decimals;
}

function formatResultValue(measure, index, date, system) {
    const value = measure.values[index];
    if (!isBiomarkerHistoryValue(value)) return '—';
    if (measure.clock) return Number(value).toFixed(1);
    const decimals = resultDisplayDecimals(measure, index);
    const stored = decimals < resultDecimalPlaces(value) ? String(Number(Number(value).toFixed(decimals))) : String(value);
    const reading = window.LwcResultUnits?.reading(resultBiomarkers[measure.key]?.field, Number(value), stored, system) ?? stored;
    return measure.upperBounds?.has(date) ? '<' + reading : reading;
}

function resultUnit(text) {
    const span = document.createElement('span');
    span.className = 'biomarker-history-unit';
    span.textContent = text;
    return span;
}

function resultUnitText(measure, system) {
    return window.LwcResultUnits?.unit(resultBiomarkers[measure.key]?.field, measure.unit, system) ?? measure.unit;
}

function otherResultSystem() {
    return window.LwcResultUnits?.system() === 'us' ? 'stored' : 'us';
}

// Overlay an invisible alternate reading in the same grid cell. Either
// spelling can wrap at enlarged text sizes without moving the next row.
function reserveResultText(node, other) {
    const shown = document.createElement('span');
    shown.append(...node.childNodes);
    node.appendChild(shown);
    node.dataset.unitRoom = other;
}

function swapResultText(node) {
    const shown = node.lastElementChild;
    [shown.firstChild.data, node.dataset.unitRoom] = [node.dataset.unitRoom, shown.textContent];
}

// The name and unit are independent targets on the same flex line. Both
// readings take part in layout before the first switch.
function addResultUnitSwitch(history, heading, button, measure, current, change, indices) {
    if (!window.LwcResultUnits?.convertible(resultBiomarkers[measure.key]?.field)) return;
    const group = document.createElement('div');
    group.className = 'result-label';
    const control = document.createElement('button');
    control.type = 'button';
    control.className = 'result-unit-switch';
    control.setAttribute('role', 'switch');
    control.setAttribute('aria-label', measure.name + ' in ' + resultUnitText(measure, 'us'));
    control.title = measure.unit + ' ↔ ' + resultUnitText(measure, 'us');
    control.onclick = event => {
        event.stopPropagation();
        window.LwcResultUnits.toggle();
    };
    control.onkeydown = button.onkeydown;
    const unit = button.querySelector('.biomarker-history-unit');
    const date = button.querySelector('time');
    control.appendChild(unit);
    group.append(button, control);
    if (date) group.appendChild(date);
    heading.appendChild(group);

    const index = indices.at(-1);
    const alternate = otherResultSystem();
    const otherReading = formatResultValue(measure, index, history.labels[index], alternate);
    const otherChange = change && resultChange(measure, indices, alternate);
    reserveResultText(current, otherReading);
    if (otherChange) reserveResultText(change, otherChange.text);

    function label() {
        const shown = resultUnitText(measure);
        const name = measure.name + ' ' + shown + (date ? ' ' + date.textContent : '');
        heading.setAttribute('aria-label', name);
        button.setAttribute('aria-label', name);
        control.setAttribute('aria-checked', String(window.LwcResultUnits.system() === 'us'));
        control.dataset.unitRoom = resultUnitText(measure, otherResultSystem());
        unit.textContent = shown;
    }
    label();
    (history.unitSwitches ||= []).push(() => {
        label();
        swapResultText(current);
        if (change) setResultChange(change, measure, resultChange(measure, indices));
    });
    return { reading: otherReading.length, change: otherChange?.text.length || 0 };
}

function refreshResultUnits() {
    const history = getRuntimeElementById('athlete-biomarkers')?._biomarkerHistory;
    if (!history?.unitSwitches) return;
    if (paperTables.length && !paperMedia.matches) removePaperResults();
    const state = history.expanded;
    if (state && window.LwcResultUnits.convertible(resultBiomarkers[state.measure.key]?.field)) {
        const { measure, detail, chart } = state;
        // Chart.js measures the axes. Do that before changing any table text.
        if (chart) {
            chart.update('none');
            if (chart.tooltip?.getActiveElements().length) chart.tooltip.update(true);
        }
        detail.querySelector('.result-plot canvas')?.setAttribute('aria-label', resultPlotLabel(history, measure));
        const ledger = detail.querySelector('.biomarker-history-table');
        ledger.caption.textContent = resultHistoryCaption(history, measure);
        for (const node of detail.querySelectorAll('.biomarker-history-table [data-unit-room], .result-score-cap [data-unit-room]')) swapResultText(node);
    }
    for (const update of history.unitSwitches) update();
}

document.addEventListener('lwc:result-units', refreshResultUnits);

// Use the actual stored ticks, including the extra digit a step like 0.25
// requires. The scale bounds and the data always stay in the stored unit.
function resultUnitTicks(scale, measure, step) {
    const units = window.LwcResultUnits;
    const field = resultBiomarkers[measure.key]?.field;
    if (!units?.convertible(field)) return;
    const places = resultDecimalPlaces(Number(step.toPrecision(2)));
    const format = new Intl.NumberFormat('en-US', { minimumFractionDigits: places, maximumFractionDigits: places });
    const stored = scale.ticks.map(({ value }) => ({ value, label: format.format(value) }));
    const us = units.ticks(field, scale.min, scale.max, step, 'us');
    const [shown, alternate] = units.system() === 'us' ? [us, stored] : [stored, us];
    scale._lwcOtherTicks = alternate;
    scale._lwcUnitLabels = new Map(shown.map(tick => [tick.value, tick.label]));
    scale.ticks = shown.map(({ value }) => ({ value }));
}

function resultUnitTickLabel(value, index, ticks) {
    return this._lwcUnitLabels?.get(value) ?? window.Chart.Ticks.formatters.numeric.call(this, value, index, ticks);
}

// Fit both sets of labels on the first draw, including a remembered choice.
function reserveResultUnitAxis(scale) {
    if (!scale._lwcOtherTicks) return;
    const context = scale.ctx;
    context.save();
    context.font = window.Chart.helpers.toFont(scale.options.ticks.font).string;
    const widest = ticks => Math.max(0, ...ticks.map(tick => context.measureText(tick.label).width));
    const extra = widest(scale._lwcOtherTicks) - widest(scale.ticks);
    context.restore();
    if (extra > 0) scale.width += extra;
}

function disposeBiomarkerHistory() {
    resultDomainMark?.abort();
    resultDomainVisit = null;
    resultDomainRows.clear();
    removePaperResults();
    paperFocus = null;
    paperTop = null;
    const history = getRuntimeElementById('athlete-biomarkers')?._biomarkerHistory;
    history?.expanded?.chart?.destroy();
    history?.clockHistoryObserver?.disconnect();
    if (history) Object.assign(history, { expanded: null, unitSwitches: null });
}

function renderBiomarkerHistory(history, athletes) {
    const section = getRuntimeElementById('athlete-biomarkers');
    if (!section) return;
    disposeBiomarkerHistory();
    section._biomarkerHistory = history;
    history.sourceAthletes = athletes;
    const table = section.querySelector('.biomarker-overview-table');
    table.caption.textContent = `${history.athleteName}'s clock results and biomarker history. The latest available value is shown for each result. Missing readings are dashes. Expand a result to inspect its dated measurements.`;
    // The server combines partial updates. Independently complete reports can share a date.
    const oneTest = history.labels.length === 1;
    const firstDate = history.labels[0];
    const lastDate = history.labels.at(-1);
    section.querySelector('.biomarker-overview-range').textContent = firstDate
        ? (firstDate === lastDate ? formatResultDate(firstDate) : `${formatResultDate(firstDate)} → ${formatResultDate(lastDate)}`) : '';
    const measures = [
        { ...getResultSeries(history, 'bortz'), name: 'Bortz Age', unit: 'years' },
        { ...getResultSeries(history, 'pheno'), name: 'Pheno Age', unit: 'years' },
        ...Object.keys(history.biomarkersRaw)
            .map(label => {
                const split = label.lastIndexOf(' (');
                return { ...getResultSeries(history, label), name: label.slice(0, split), unit: label.slice(split + 2, -1) };
            })
    ].filter(measure => measure.values.some(isBiomarkerHistoryValue));
    orderResultsByDomain(measures);
    const firstBiomarkerIndex = measures.findIndex(measure => !measure.clock);
    const rows = document.createDocumentFragment();
    let changeChars = 0;
    let readingChars = 0;
    measures.forEach((measure, measureIndex) => {
        const measuredIndices = measure.values.flatMap((value, index) => isBiomarkerHistoryValue(value) ? [index] : []);
        const latestIndex = measuredIndices.at(-1);
        const row = document.createElement('tr');
        row.className = 'result-summary' + (measure.clock ? ' result-clock'
            : measureIndex === firstBiomarkerIndex && firstBiomarkerIndex > 0 ? ' result-first-biomarker' : '');
        row.dataset.measure = measure.key;
        if (measure.domain) {
            row.dataset.resultDomain = measure.domain;
            if (!resultDomainRows.has(measure.domain)) resultDomainRows.set(measure.domain, []);
            resultDomainRows.get(measure.domain).push({ row, indices: measuredIndices });
        }
        // Each domain's group starts with a rule of its own.
        if (firstBiomarkerIndex >= 0 && measureIndex > firstBiomarkerIndex && measure.domain !== measures[measureIndex - 1].domain)
            row.classList.add('result-domain-start');
        const accent = measure.clock === 'bortz' ? 'var(--athlete-modal-chart-bortz)' : 'var(--athlete-modal-chart-pheno)';
        row.style.setProperty('--result-accent', accent);
        const detail = document.createElement('tr');
        detail.id = `biomarkerResultDetail-${measureIndex}`;
        detail.className = 'result-detail-row';
        detail.hidden = true;
        detail.style.setProperty('--result-accent', accent);
        const heading = document.createElement('th');
        heading.scope = 'row';
        const button = document.createElement('button');
        button.type = 'button';
        button.textContent = measure.name;
        button.appendChild(resultUnit(measure.unit));
        button.setAttribute('aria-expanded', 'false');
        button.setAttribute('aria-controls', detail.id);
        button.title = `Compare ${measure.name} across LWC`;
        button.disabled = latestIndex == null;
        if (latestIndex != null && history.labels[latestIndex] !== lastDate) {
            const time = document.createElement('time');
            time.className = 'result-measurement-date';
            time.dateTime = history.labels[latestIndex];
            time.textContent = formatResultDate(history.labels[latestIndex]);
            button.appendChild(time);
        }
        button.onclick = () => toggleResultDetail(history, measure, row, detail, button);
        button.onkeydown = event => {
            if (event.key !== 'Escape' || history.expanded?.button !== button) return;
            event.preventDefault();
            event.stopPropagation();
            toggleResultDetail(history, measure, row, detail, button);
        };
        row.onclick = event => {
            if (button.disabled || button.contains(event.target) || !window.getSelection().isCollapsed) return;
            button.focus({ preventScroll: true });
            button.click();
        };
        heading.appendChild(button);
        row.appendChild(heading);
        let lane;
        if (!oneTest) {
            const sparkline = row.insertCell();
            sparkline.className = 'biomarker-overview-history';
            if (measure.clock) {
                sparkline.appendChild(createClockHistory(history, measure, measuredIndices));
            } else {
                lane = document.createElement('div');
                lane.className = 'biomarker-overview-trend';
                const trend = createBiomarkerSparkline(history.labels, measure.values);
                trend.setAttribute('aria-hidden', 'true');
                lane.appendChild(trend);
                sparkline.appendChild(lane);
            }
        }
        const result = document.createElement('td');
        result.className = 'biomarker-overview-result';
        const current = document.createElement('span');
        current.className = 'biomarker-overview-current';
        if (oneTest && measure.clock) {
            // The headline itself is the one dated reading. No duplicate scroll strip.
            current.setAttribute('role', 'list');
            current.appendChild(createClockReading(history, measure, latestIndex, true));
        } else {
            current.textContent = formatResultValue(measure, latestIndex, history.labels[latestIndex]);
        }
        readingChars = Math.max(readingChars, current.textContent.length);
        const arrow = document.createElement('span');
        arrow.className = 'biomarker-overview-arrow';
        arrow.setAttribute('aria-hidden', 'true');
        result.append(current);
        // A clock's change sits under its headline figure; a biomarker's ends its trend,
        // so every latest value stands alone on one line.
        const boundedChange = measure.upperBounds?.has(history.labels[measuredIndices[0]]) || measure.upperBounds?.has(history.labels[latestIndex]);
        const change = oneTest || boundedChange ? null : createResultChange(measure, measuredIndices);
        if (change) {
            (measure.clock ? result : lane).appendChild(change);
            if (!measure.clock) changeChars = Math.max(changeChars, change.textContent.length);
        }
        const room = addResultUnitSwitch(history, heading, button, measure, current, change, measuredIndices);
        if (room) {
            readingChars = Math.max(readingChars, room.reading);
            changeChars = Math.max(changeChars, room.change);
        }
        result.appendChild(arrow);
        row.appendChild(result);
        rows.append(row, detail);
    });
    table.tBodies[0].replaceChildren(rows);
    // The change tags share one column, as wide as the longest of them.
    table.style.setProperty('--result-change-width', changeChars ? `calc(${changeChars}ch + 1.6rem)` : '0px');
    table.toggleAttribute('data-result-changes', changeChars > 0);
    table.toggleAttribute('data-one-test', oneTest);
    // Give full-precision figures the existing two-line layout on small screens.
    section.style.setProperty('--result-long-readings', !oneTest && Math.max(readingChars, changeChars) > 10 ? 'yes' : 'no');
    const strips = table.querySelectorAll('.clock-history-scroll');
    if (strips.length) {
        history.clockHistoryObserver = new ResizeObserver(entries => entries.forEach(({ target }) =>
            updateClockHistoryOverflow(target.classList.contains('clock-history-scroll') ? target : target.parentElement)));
        strips.forEach(strip => {
            strip.onscroll = () => updateClockHistoryOverflow(strip);
            history.clockHistoryObserver.observe(strip);
            history.clockHistoryObserver.observe(strip.firstElementChild);
        });
    }
}

// Calculate from unrounded canonical readings; format at their displayed precision.
function resultChange(measure, indices, system) {
    const firstIndex = indices[0];
    const latestIndex = indices.at(-1);
    const field = resultBiomarkers[measure.key]?.field;
    const units = window.LwcResultUnits;
    const converted = (system ?? units?.system()) === 'us' && units.convertible(field);
    // A tag describes the difference between the two figures the reader sees.
    const read = index => converted ? formatResultValue(measure, index, undefined, system) : measure.values[index];
    const first = read(firstIndex);
    const latest = read(latestIndex);
    const difference = Number(latest) - Number(first);
    if (!Number.isFinite(difference)) return null;
    const precision = converted ? Math.max(resultDecimalPlaces(first), resultDecimalPlaces(latest))
        : Math.max(resultDisplayDecimals(measure, firstIndex), resultDisplayDecimals(measure, latestIndex));
    const delta = precision <= 100 ? Number(difference.toFixed(precision)) : difference;
    const magnitude = precision <= 12 ? Math.abs(delta).toFixed(precision) : String(Math.abs(delta));
    return {
        direction: delta > 0 ? 'up' : delta < 0 ? 'down' : 'flat',
        text: delta === 0 ? '±0' : (delta > 0 ? '+' : '−') + magnitude
    };
}

function setResultChange(change, measure, { direction, text }) {
    change.dataset.direction = direction;
    if (change.hasAttribute('data-unit-room')) swapResultText(change);
    else change.textContent = text;
    change.setAttribute('aria-label', 'Change since first reading: ' + text + ' ' + resultUnitText(measure));
}

function createResultChange(measure, indices) {
    if (indices.length < 2) return null;
    const value = resultChange(measure, indices);
    if (!value) return null;
    const change = document.createElement('span');
    change.className = 'biomarker-overview-change';
    change.setAttribute('role', 'img');
    setResultChange(change, measure, value);
    return change;
}

function updateClockHistoryOverflow(strip) {
    const overflow = strip.scrollWidth - strip.clientWidth;
    strip.style.setProperty('--clock-history-left-fade', overflow + strip.scrollLeft > 1 ? '8px' : '0px');
    strip.style.setProperty('--clock-history-right-fade', strip.scrollLeft < -1 ? '8px' : '0px');
    strip.tabIndex = overflow > 1 ? 0 : -1;
    // Keep complete figures at the edge of the scroll window. Opacity retains
    // every dated value in the accessible history while avoiding half a number.
    const bounds = strip.getBoundingClientRect();
    strip.querySelectorAll('.clock-history-reading').forEach(reading => {
        const value = reading.getBoundingClientRect();
        reading.classList.toggle('is-clipped', value.left < bounds.left - .5 || value.right > bounds.right + .5);
    });
}

function createClockReading(history, measure, index, latest) {
    const reading = document.createElement('span');
    reading.className = 'clock-history-reading' + (latest ? ' is-latest' : '');
    reading.setAttribute('role', 'listitem');
    reading.dataset.date = history.labels[index];
    reading.title = formatResultDate(history.labels[index]);
    reading.textContent = formatResultValue(measure, index);
    reading.setAttribute('aria-label', `${reading.title}: ${reading.textContent} years`);
    return reading;
}

function createClockHistory(history, measure, indices) {
    const strip = document.createElement('div');
    strip.className = 'clock-history-scroll';
    strip.setAttribute('role', 'group');
    strip.setAttribute('aria-label', `${measure.name} history, oldest to newest`);
    const track = document.createElement('div');
    track.className = 'clock-history-track';
    track.setAttribute('role', 'list');
    const { byIndex } = biomarkerTimeline(history.labels);
    indices.forEach((index, position) => {
        const reading = createClockReading(history, measure, index, position === indices.length - 1);
        // The trends' fold marks the same skipped years between two readings.
        const next = indices[position + 1];
        if (next != null && byIndex[index].segment !== byIndex[next].segment)
            reading.classList.add('is-folded');
        track.appendChild(reading);
    });
    strip.appendChild(track);
    return strip;
}

function resultScoringRules(measure) {
    const marker = resultBiomarkers[measure.key];
    if (!marker) return [];
    const bortz = window.BortzAge?.features?.find(feature => feature.id === marker.bortz);
    const pheno = window.PhenoAge?.biomarkers?.find(feature => feature.id === marker.pheno);
    const rules = [];
    // A negative coefficient lowers the clock age as the reading increases.
    // The clocks cap raw lab values before applying any logarithm.
    if (bortz) rules.push({ clock: 'bortz', higher: bortz.baaCoeff < 0, cap: bortz.cap, byCount: marker.byCount, isLog: bortz.isLog });
    if (pheno) {
        const higher = pheno.coeff < 0;
        if (bortz && rules[0].higher === higher && bortz.cap === pheno.cap && !marker.byCount)
            rules[0].clock = 'both';
        else
            rules.push({ clock: 'pheno', higher, cap: pheno.cap, isLog: marker.pheno === 'crp' });
    }
    return rules;
}

function createResultScoreGuide(measure, rules) {
    const guide = document.createElement('div');
    guide.className = 'result-score-guide';
    for (const { clock, higher, cap, byCount } of rules) {
        const row = document.createElement('div');
        row.className = 'result-score-rule';
        const direction = document.createElement('span');
        direction.className = 'result-score-direction';
        const arrow = historySvgNode(direction, 'svg', { viewBox: '0 0 16 16', 'aria-hidden': true });
        historySvgNode(arrow, 'path', { d: higher ? 'M8 14V2m-5 5 5-5 5 5' : 'M8 2v12m-5-5 5 5 5-5' });
        const value = (higher ? 'Higher' : 'Lower') + (byCount ? ' counts' : '');
        direction.append(`${value} for ${clock === 'both' ? 'better scores on both clocks' : `a better ${clock} score`}`);
        row.appendChild(direction);
        if (Number.isFinite(cap)) {
            const limit = document.createElement('span');
            limit.className = byCount ? 'result-count-cap' : 'result-score-cap';
            limit.textContent = byCount ? `Count cap ${cap} × 10⁹/L` : resultCapText(measure, rules, { clock, cap });
            if (!byCount && window.LwcResultUnits?.convertible(resultBiomarkers[measure.key]?.field)) {
                const value = document.createElement('span');
                value.textContent = limit.textContent;
                reserveResultText(value, resultCapText(measure, rules, { clock, cap }, otherResultSystem()));
                limit.replaceChildren(value);
            }
            row.appendChild(limit);
        }
        guide.appendChild(row);
    }
    return guide;
}

function resultCapText(measure, rules, { clock, cap }, system) {
    const label = rules.length > 1 ? `${clock} cap` : 'Cap';
    const unit = measure.unit.startsWith('10') ? '× ' + measure.unit.replace('^3', '³') : resultUnitText(measure, system);
    const reading = window.LwcResultUnits?.reading(resultBiomarkers[measure.key]?.field, cap, String(cap), system) ?? cap;
    return `${label} ${reading} ${unit}`;
}

function toggleResultDetail(history, measure, row, detail, button) {
    if (history.sourceAthletes[0]?.playComparison) {
        const request = currentAthleteModalRequestId;
        history.pendingComparison = button;
        window.getSharedAthletes().then(field => {
            if (request !== currentAthleteModalRequestId || history.pendingComparison !== button || !button.isConnected) return;
            history.pendingComparison = null;
            history.sourceAthletes = field;
            toggleResultDetail(history, measure, row, detail, button);
        }, () => { history.pendingComparison = null; });
        return;
    }
    const previous = history.expanded;
    // Switching details removes height above the row. Reopening one can also
    // move the row when the browser anchors to content below the chart.
    const closing = previous?.detail === detail;
    const pressedTop = closing ? null : row.getBoundingClientRect().top;
    if (previous) {
        previous.chart?.destroy();
        previous.detail.hidden = true;
        previous.button.setAttribute('aria-expanded', 'false');
        previous.row.classList.remove('is-expanded');
        history.expanded = null;
    }
    if (closing) {
        // Reading the dated values can scroll the focused marker above the pinned name.
        button.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
        return;
    }
    detail.hidden = false;
    button.setAttribute('aria-expanded', 'true');
    row.classList.add('is-expanded');
    const cell = document.createElement('td');
    cell.colSpan = row.cells.length;
    const body = document.createElement('div');
    body.className = 'result-detail';
    const title = document.createElement('h4');
    title.textContent = `${measure.name} across LWC`;
    const titleRow = document.createElement('div');
    titleRow.className = 'result-plot-title';
    const controls = document.createElement('div');
    controls.className = 'result-reading-nav';
    titleRow.append(title, controls);
    body.appendChild(titleRow);
    const points = getResultComparisonPoints(history, measure);
    const legend = document.createElement('p');
    legend.className = 'result-plot-legend';
    const own = document.createElement('span');
    own.className = 'result-legend-athlete';
    own.textContent = history.athleteName;
    const others = document.createElement('span');
    others.className = 'result-legend-others';
    others.textContent = 'Other athletes';
    legend.append(own, others);
    if (measure.clock) {
        const equal = document.createElement('span');
        equal.className = 'result-legend-equal';
        equal.textContent = 'Same age';
        legend.appendChild(equal);
    }
    const count = document.createElement('p');
    count.className = 'result-field-count';
    const athleteCount = new Set(points.map(point => point.athleteKey)).size;
    count.textContent = `${points.length} result${points.length === 1 ? '' : 's'} · ${athleteCount} athlete${athleteCount === 1 ? '' : 's'}`;
    // The legend line doubles as the chart's readout while a point is read.
    const head = document.createElement('div');
    head.className = 'result-plot-head';
    const key = document.createElement('div');
    key.className = 'result-plot-key';
    key.append(legend, count);
    head.appendChild(key);
    body.appendChild(head);
    const rules = resultScoringRules(measure);
    if (rules.length) {
        const guide = createResultScoreGuide(measure, rules);
        guide.id = detail.id + '-scoring';
        body.appendChild(guide);
    }
    // There is no single percentage that represents a count cap across athletes.
    const caps = rules.filter(rule => !rule.byCount && Number.isFinite(rule.cap)).map(rule => rule.cap);
    const plot = document.createElement('div');
    plot.className = 'result-plot';
    body.append(plot, createResultHistoryTable(history, measure, rules));
    cell.appendChild(body);
    detail.replaceChildren(cell);
    const state = { history, measure, row, detail, button, head, controls, plot, points, caps, chart: null };
    history.expanded = state;
    drawResultPlot(state);
    requestAnimationFrame(() => {
        if (history.expanded !== state || !row.isConnected) return;
        const scroller = row.closest('#detailsModal .modal-content');
        const drift = row.getBoundingClientRect().top - pressedTop;
        if (scroller && Math.abs(drift) >= .5)
            scroller.scrollTo({ top: scroller.scrollTop + drift, behavior: 'instant' });
    });
    body.onkeydown = event => {
        if (event.key !== 'Escape') return;
        event.stopPropagation();
        event.preventDefault();
        toggleResultDetail(history, measure, row, detail, button);
        button.focus({ preventScroll: true });
    };
}

// The clocks a change between two readings scores better on, after their
// caps: 'bortz', 'pheno' or 'both'; '' when it helps neither or pulls the
// clocks apart. A clock itself is better younger.
function resultChangeBetter(measure, rules, from, to) {
    if (measure.clock) return to.value < from.value ? measure.clock : '';
    if (measure.upperBounds?.has(from.date) || measure.upperBounds?.has(to.date)) return '';
    let better = '';
    for (const { clock, higher, cap, byCount, isLog } of rules) {
        // The lab sheet displays percentages. The clock caps the absolute
        // count calculated with the WBC from the same panel.
        const scored = ({ value, index }) => {
            if (isLog && value <= 0) return NaN;
            if (byCount) {
                const wbc = measure.whiteCellCounts?.[index];
                if (!isBiomarkerHistoryValue(wbc) || wbc <= 0) return NaN;
                value = value * wbc / 100;
            }
            return !Number.isFinite(cap) ? value : higher ? Math.min(value, cap) : Math.max(value, cap);
        };
        const delta = scored(to) - scored(from);
        if (!Number.isFinite(delta)) return '';
        if (!delta) continue;
        if ((delta > 0) !== higher) return '';
        better = better && better !== clock ? 'both' : clock;
    }
    return better;
}

// A reading's place on the marker's own lane: the athlete's range, padded,
// with a clock cap marked when it falls inside.
function resultHistoryScale(numbers, rules) {
    const min = Math.min(...numbers);
    const max = Math.max(...numbers);
    const pad = (max - min) * .12 || Math.abs(max) * .05 || 1;
    const at = value => (value - min + pad) / (max - min + 2 * pad) * 100;
    const cap = rules.find(rule => !rule.byCount && rule.cap >= min && rule.cap <= max)?.cap;
    return { rules, at, cap: cap == null ? null : at(cap) };
}

function createResultHistoryStep(measure, scale, previous, reading, order) {
    const lane = document.createElement('span');
    lane.className = 'result-history-lane';
    lane.setAttribute('aria-hidden', 'true');
    const to = scale.at(reading.value);
    const from = previous ? scale.at(previous.value) : to;
    lane.style.setProperty('--to', `${to}%`);
    lane.style.setProperty('--shift', `${from - to}cqi`);
    lane.style.setProperty('--order', String(Math.min(order, 12)));
    if (scale.cap != null) {
        const cap = document.createElement('span');
        cap.className = 'result-history-cap';
        cap.style.left = `${scale.cap}%`;
        lane.appendChild(cap);
    }
    if (previous && from !== to) {
        const step = document.createElement('span');
        step.className = 'result-history-step';
        step.style.left = `${Math.min(from, to)}%`;
        step.style.width = `${Math.abs(to - from)}%`;
        step.style.transformOrigin = from < to ? 'left center' : 'right center';
        const better = resultChangeBetter(measure, scale.rules, previous, reading);
        if (better) step.dataset.better = better;
        if (better === 'bortz') step.style.setProperty('--result-better', 'var(--athlete-modal-chart-bortz)');
        lane.appendChild(step);
    }
    const dot = document.createElement('span');
    dot.className = 'result-history-dot' + (previous ? '' : ' is-baseline');
    lane.appendChild(dot);
    return lane;
}

function resultHistoryCaption(history, measure) {
    return `${history.athleteName}'s ${measure.name} history in ${resultUnitText(measure)}. Missing results are shown as a dash.`;
}

function createResultHistoryTable(history, measure, rules) {
    const table = document.createElement('table');
    table.className = 'biomarker-history-table';
    const caption = table.createCaption();
    caption.textContent = resultHistoryCaption(history, measure);
    const heading = table.createTHead().insertRow();
    ['Test date', measure.name].forEach(text => {
        const cell = document.createElement('th');
        cell.scope = 'col';
        cell.textContent = text;
        heading.appendChild(cell);
    });
    heading.lastElementChild.append(' ', resultUnit(`(${resultUnitText(measure)})`));
    const body = table.createTBody();
    const rows = history.labels.map((date, index) => {
        const text = formatResultValue(measure, index, date);
        // Match the clock strip's precision so equal displayed ages share a position.
        const raw = measure.values[index];
        const value = isBiomarkerHistoryValue(raw) ? Number(measure.clock ? text : raw) : null;
        return { date, index, text, value };
    });
    const measured = rows.filter(row => row.value != null);
    // The single-test sheet keeps its accessible table without a hidden animation.
    const scale = rows.length > 1 && measured.length ? resultHistoryScale(measured.map(row => row.value), rules) : null;
    let figureWidth = 4;
    let previous = null;
    let order = 0;
    const convertible = window.LwcResultUnits?.convertible(resultBiomarkers[measure.key]?.field);
    if (convertible) {
        reserveResultText(heading.querySelector('.biomarker-history-unit'), '(' + resultUnitText(measure, otherResultSystem()) + ')');
    }
    // Start at the first measurement, keeping all later gaps in date order.
    for (const current of rows.slice(measured[0]?.index)) {
        const { date, text, value } = current;
        const row = body.insertRow();
        row.classList.toggle('is-latest', current === measured.at(-1));
        const cell = document.createElement('th');
        cell.scope = 'row';
        const time = document.createElement('time');
        time.dateTime = date;
        time.textContent = formatResultDate(date);
        cell.appendChild(time);
        row.appendChild(cell);
        const result = row.insertCell();
        if (value == null) {
            result.textContent = text;
            result.setAttribute('aria-label', 'Not available');
            continue;
        }
        if (!scale && !convertible) {
            result.textContent = text;
            continue;
        }
        const reading = document.createElement('span');
        reading.className = 'result-history-reading';
        if (scale) reading.appendChild(createResultHistoryStep(measure, scale, previous, current, order++));
        const figure = document.createElement('span');
        figure.textContent = text;
        reading.appendChild(figure);
        if (convertible) {
            const other = formatResultValue(measure, current.index, date, otherResultSystem());
            reading.dataset.unitRoom = other;
            figureWidth = Math.max(figureWidth, other.length);
        }
        figureWidth = Math.max(figureWidth, text.length);
        result.appendChild(reading);
        previous = current;
    }
    // Reserve the same space for every value so dots and caps share one scale.
    table.style.setProperty('--history-figure', `${figureWidth}ch`);
    return table;
}

// Paper carries every dated result, which the screen folds away. The table is
// built for a print and removed after it: the same rows in the same order, each
// reading as the screen writes it, a column for each test. Long histories run
// on in further tables so every column fits the sheet.
const paperResultColumns = 7;
const paperTables = [];

function buildPaperResults() {
    const section = getRuntimeElementById('athlete-biomarkers');
    const history = section?._biomarkerHistory;
    const list = section?.querySelector('#biomarkerResultList');
    if (!history?.labels.length || !list || section.closest('.guess-mode, .is-loading, .has-load-error, [inert]')) return;
    const rows = [...list.querySelectorAll('.biomarker-overview-table tr.result-summary[data-measure]')].map(summary => {
        const measure = getResultSeries(history, summary.dataset.measure);
        const latest = measure.values.reduce((last, value, index) => isBiomarkerHistoryValue(value) ? index : last, -1);
        const label = summary.querySelector('th button')?.firstChild?.textContent || measure.key;
        const unit = summary.querySelector('th .biomarker-history-unit')?.textContent;
        return { measure, latest, label, unit };
    });
    if (!rows.length) return;
    for (let start = 0; start < history.labels.length; start += paperResultColumns) {
        const dates = history.labels.slice(start, start + paperResultColumns);
        const table = document.createElement('table');
        table.className = 'result-paper';
        // Only paper shows it, even if a browser never says the print ended.
        table.style.display = 'none';
        const head = table.createTHead().insertRow();
        const result = document.createElement('th');
        result.scope = 'col';
        result.textContent = 'Result';
        head.appendChild(result);
        dates.forEach(date => {
            const cell = document.createElement('th');
            cell.scope = 'col';
            const time = document.createElement('time');
            time.dateTime = date;
            time.textContent = formatResultDate(date);
            cell.appendChild(time);
            head.appendChild(cell);
        });
        const body = table.createTBody();
        rows.forEach(({ measure, latest, label, unit }) => {
            const row = body.insertRow();
            if (measure.clock) row.className = 'result-clock';
            row.dataset.measure = measure.key;
            const name = document.createElement('th');
            name.scope = 'row';
            name.textContent = label;
            if (unit) name.appendChild(resultUnit(unit));
            row.appendChild(name);
            dates.forEach((date, offset) => {
                const index = start + offset;
                const cell = row.insertCell();
                cell.textContent = formatResultValue(measure, index, date);
                cell.classList.toggle('is-latest', index === latest);
                cell.classList.toggle('is-missing', !isBiomarkerHistoryValue(measure.values[index]));
            });
        });
        paperTables.push(table);
    }
    list.append(...paperTables);
}

function removePaperResults() {
    for (const table of paperTables) table.remove();
    paperTables.length = 0;
}

// A preview can end without afterprint. Never reuse another athlete's table
// or an earlier unit selection, even when printing twice from the same row.
const paperMedia = window.matchMedia('print');
let paperFocus = null;
let paperTop = null;

// With only a media change, a hidden control can blur before the change
// listener runs. Remember it without tracking focus during ordinary browsing.
runtimeRoot.addEventListener('focusout', event => {
    if (!event.relatedTarget && paperMedia.matches) paperFocus = event.target;
});

function startPaper() {
    const content = modal?.style.display === 'block' && modal.querySelector('.modal-content');
    paperTop = paperMedia.matches ? content?._athleteHeaderListener?.screenTop : content?.scrollTop;
    removePaperResults();
    const active = document.activeElement;
    if (runtimeRoot.contains(active)) paperFocus = active;
    if (content) buildPaperResults();
}

function endPaper() {
    removePaperResults();
    const focus = paperFocus;
    const top = paperTop;
    paperFocus = null;
    paperTop = null;
    if (!focus && top == null) return;
    // Wait for the screen layout. Both the profile and the locked page
    // behind it can lose their scroll position as the print layout ends.
    requestAnimationFrame(() => {
        if (top != null && modal.style.display === 'block') {
            const content = modal.querySelector('.modal-content');
            const moved = content.scrollTop !== top;
            if (savedBodyScroll && document.body.scrollTop !== savedBodyScroll)
                document.body.scrollTo({ top: savedBodyScroll, behavior: 'instant' });
            if (moved) content.scrollTo({ top, behavior: 'instant' });
        }
        if (focus?.isConnected && document.activeElement === document.body) focus.focus({ preventScroll: true });
    });
}

window.addEventListener('beforeprint', startPaper);
window.addEventListener('afterprint', endPaper);
// Some browsers print from a share sheet without these events; the print media
// query changes for them too.
paperMedia.addEventListener?.('change', event => {
    if (!event.matches) endPaper();
    else if (!paperTables.length) startPaper();
});

function getResultComparisonPoints(history, measure) {
    history.comparisonHistories ||= history.sourceAthletes.map(buildBiomarkerHistory);
    const points = [];
    history.comparisonHistories.forEach(data => {
        const series = getResultSeries(data, measure.key);
        data.labels.forEach((date, index) => {
            const value = series.values[index];
            if (!isBiomarkerHistoryValue(value) || !Number.isFinite(data.chronologicalAges[index])) return;
            points.push({ date, x: data.chronologicalAges[index], y: Number(value),
                name: data.athleteName, athleteKey: data.athleteKey, isAthlete: data.athleteKey === history.athleteKey, index,
                series });
        });
    });
    return points.sort((a, b) => a.x - b.x || a.date.localeCompare(b.date));
}

function historySvgNode(parent, tag, attributes, text) {
    const node = document.createElementNS('http://www.w3.org/2000/svg', tag);
    Object.entries(attributes).forEach(([key, value]) => node.setAttribute(key, String(value)));
    if (text != null) node.textContent = text;
    parent.appendChild(node);
    return node;
}

const biomarkerTimelines = new WeakMap();

// Every trend shares the same columns, including days when that marker was
// missing. Keep all reports, but count a displayed test day only once when
// deciding which gaps to fold and how much room each interval gets.
function biomarkerTimeline(labels) {
    const cached = biomarkerTimelines.get(labels);
    if (cached) return cached;
    const dates = labels.map((date, index) => ({
        index, day: new Date(biomarkerHistoryTimestamp(date)).setUTCHours(0, 0, 0, 0)
    })).filter(date => Number.isFinite(date.day)).sort((a, b) => a.day - b.day);
    const days = [...new Set(dates.map(date => date.day))];
    const gaps = days.slice(1).map((day, index) => day - days[index]);

    // Only gaps in the upper half can exceed four times the median of the
    // other gaps. Removing the largest gives that same median for all of them.
    const others = [...gaps].sort((a, b) => a - b).slice(0, -1);
    const middle = Math.floor(others.length / 2);
    const median = !others.length ? Infinity
        : others.length % 2 ? others[middle] : (others[middle - 1] + others[middle]) / 2;
    const folded = gaps.map((gap, index) => {
        if (index === gaps.length - 1 || gap <= 4 * median) return false;
        const start = new Date(days[index]);
        return days[index + 1] >= start.setUTCFullYear(start.getUTCFullYear() + 2);
    });
    const foldCount = folded.filter(Boolean).length;
    const foldWidth = foldCount ? Math.min(18, 42 / foldCount) : 0;
    const lengths = gaps.map(() => foldWidth);
    const open = gaps.map((_, index) => index).filter(index => !folded[index]);
    // Allocate shortest intervals first. Once a dot's width is reserved for
    // close tests, the remaining time fits proportionally in the remaining room.
    let room = 144 - foldWidth * foldCount;
    let time = open.reduce((sum, index) => sum + gaps[index], 0);
    const least = open.length ? Math.min(5, room / open.length) : 0;
    open.sort((a, b) => gaps[a] - gaps[b]).forEach(index => {
        lengths[index] = Math.max(least, room * gaps[index] / time);
        room -= lengths[index];
        time -= gaps[index];
    });

    // The first and last columns anchor the 160-wide viewBox. Clock readings
    // may skip tests, so remember which side of each break a column is on.
    const columns = new Map();
    const folds = [];
    let x = days.length === 1 ? 80 : 8;
    days.forEach((day, index) => {
        if (index) {
            if (folded[index - 1]) folds.push({ x: x + foldWidth / 2, width: foldWidth });
            x = index === days.length - 1 ? 152 : x + lengths[index - 1];
        }
        columns.set(day, { x, segment: folds.length });
    });
    const byIndex = [];
    for (const date of dates) byIndex[date.index] = columns.get(date.day);
    const timeline = { dates, byIndex, folds };
    biomarkerTimelines.set(labels, timeline);
    return timeline;
}

function createBiomarkerSparkline(labels, values) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 160 40');
    const { dates, byIndex, folds } = biomarkerTimeline(labels);
    const measured = dates.filter(date => isBiomarkerHistoryValue(values[date.index]));
    const numbers = measured.map(date => Number(values[date.index]));
    const min = numbers.length ? Math.min(...numbers) : 0;
    const max = numbers.length ? Math.max(...numbers) : 0;
    const valueScale = Math.max(Math.abs(min), Math.abs(max), 1);
    const latest = measured.at(-1)?.index;
    // The whole test timeline sits under every trend, so a short series reads
    // as recent, not misplaced. A folded stretch leaves the track for a pair
    // of slashes, the usual mark for time left out of a scale.
    let trackStart = 8;
    folds.forEach(fold => {
        if (fold.x - fold.width / 2 > trackStart)
            historySvgNode(svg, 'line', { class: 'sparkline-track', x1: trackStart, y1: 36, x2: fold.x - fold.width / 2, y2: 36 });
        const half = Math.min(4, fold.width * .3);
        historySvgNode(svg, 'path', { class: 'sparkline-fold',
            d: `M${fold.x - half},39.5 L${fold.x - half / 4},32.5 M${fold.x + half / 4},39.5 L${fold.x + half},32.5` });
        trackStart = fold.x + fold.width / 2;
    });
    if (152 > trackStart) historySvgNode(svg, 'line', { class: 'sparkline-track', x1: trackStart, y1: 36, x2: 152, y2: 36 });
    dates.forEach(date => {
        const { x } = byIndex[date.index];
        historySvgNode(svg, 'line', { class: 'sparkline-tick', x1: x, y1: 34, x2: x, y2: 38 });
    });
    const areas = historySvgNode(svg, 'g', { class: 'sparkline-area' });
    const lines = historySvgNode(svg, 'g', {});
    let run = [];
    const closeRun = () => {
        if (run.length > 1) historySvgNode(areas, 'path', {
            d: `M${run[0].x},36 ${run.map(point => `L${point.x},${point.y}`).join(' ')} L${run.at(-1).x},36Z`
        });
        run = [];
    };
    dates.forEach(date => {
        const index = date.index;
        const value = values[index];
        if (!isBiomarkerHistoryValue(value)) { closeRun(); return; }
        const { x, segment } = byIndex[index];
        const y = min === max ? 18 : 30 - (Number(value) / valueScale - min / valueScale) / (max / valueScale - min / valueScale) * 24;
        const previous = run.at(-1);
        // Across a fold the line goes on, dotted and without its area, because
        // its slope there is not to scale.
        if (previous && previous.segment !== segment) {
            historySvgNode(lines, 'line', { class: 'is-folded', x1: previous.x, y1: previous.y, x2: x, y2: y });
            closeRun();
        } else if (previous) {
            historySvgNode(lines, 'line', { x1: previous.x, y1: previous.y, x2: x, y2: y });
        }
        historySvgNode(svg, 'circle', { cx: x, cy: y, r: index === latest ? 4 : 2.5,
            class: index === latest ? 'is-latest' : index === measured[0]?.index ? 'is-baseline' : '' });
        run.push({ x, y, segment });
    });
    closeRun();
    return svg;
}

function resultPlotLabel(history, measure) {
    return measure.clock
        ? `${measure.name} across LWC: chronological age at the test versus biological age, in years. Highlighted points are ${history.athleteName}'s results. The dashed line is equal biological and chronological age. Exact dated results are in the table below.`
        : `${measure.name} across LWC: chronological age at the test in years versus ${measure.name} in ${resultUnitText(measure)}. Highlighted points are ${history.athleteName}'s results. Exact dated results are in the table below.`;
}

function drawResultPlot(state, retryButton) {
    const { history, measure, plot, points, caps } = state;
    // Keep Retry in the tab order so Escape and Tab still work during a slow load.
    if (plot.hasAttribute('aria-busy')) return;
    retryButton?.setAttribute('aria-disabled', 'true');
    plot.setAttribute('aria-busy', 'true');
    window.ensureChartJs().then(loaded => {
        if (history.expanded !== state) return;
        plot.removeAttribute('aria-busy');
        if (!loaded) {
            if (retryButton) {
                retryButton.removeAttribute('aria-disabled');
                return;
            }
            const retry = document.createElement('button');
            retry.type = 'button';
            retry.textContent = 'Retry chart';
            retry.onclick = () => drawResultPlot(state, retry);
            plot.replaceChildren(retry);
            return;
        }
        const focusReading = document.activeElement === retryButton;
        const canvas = document.createElement('canvas');
        canvas.setAttribute('role', 'img');
        if (!measure.clock) canvas.setAttribute('aria-describedby', state.detail.id + '-scoring');
        canvas.setAttribute('aria-label', resultPlotLabel(history, measure));
        canvas.dataset.clock = measure.clock || '';
        plot.replaceChildren(canvas);
        plot.classList.add('is-drawn');
        const style = getComputedStyle(plot);
        const color = token => style.getPropertyValue(token).trim();
        const accent = color(measure.clock === 'bortz' ? '--athlete-modal-chart-bortz' : '--athlete-modal-chart-pheno');
        const tooltip = color('--athlete-modal-chart-tooltip');
        const muted = color('--athlete-modal-muted');
        const ink = color('--athlete-modal-text');
        const own = points.filter(point => point.isAthlete);
        const latestIndex = measure.values.findLastIndex(isBiomarkerHistoryValue);
        // Earlier readings are hollow and the latest is filled, as in the
        // trend and clock history above the chart.
        const ownStyle = {
            borderColor: accent, borderWidth: 2, pointBorderColor: accent, pointBorderWidth: 2,
            pointBackgroundColor: context => context.raw?.index === latestIndex ? accent : tooltip,
            pointRadius: context => context.raw?.index === latestIndex ? 6 : 4,
            pointHoverRadius: 7, pointHoverBorderColor: ink, pointHitRadius: 12, clip: false
        };
        const compact = () => plot.clientWidth < 480;
        const ages = points.map(point => point.x);
        // Age ticks run in even steps from the field's first decade.
        const ageStep = compact() ? 20 : 10;
        const low = Math.max(0, Math.floor(Math.min(...ages) / 10) * 10);
        const high = low + Math.max(1, Math.ceil((Math.max(...ages) - low) / ageStep)) * ageStep;
        const ageTicks = Array.from({ length: Math.round((high - low) / ageStep) + 1 }, (_, index) => low + index * ageStep);
        const yBounds = resultPlotBounds(points, measure, compact() ? 4 : 5, [low, high], caps);
        const fieldStyle = { pointBackgroundColor: color('--athlete-modal-subtle'), pointBorderWidth: 0, pointRadius: 2.5,
            pointHoverRadius: 5, pointHoverBorderWidth: 2, pointHoverBorderColor: ink, pointHitRadius: 8, clip: 6, order: 1 };
        // A far outlier would flatten everyone else onto one line: it stands on
        // the top edge as a raised marker, and its reading keeps its value. The
        // markers are their own dataset, so the field's points share one style.
        const others = points.filter(point => !point.isAthlete);
        const raised = others.filter(point => point.y > yBounds.max).map(point => ({ ...point, y: yBounds.max, value: point.y }));
        const datasets = [
            { label: history.athleteName, data: own, ...ownStyle, order: 0 },
            { label: 'Other athletes', data: raised.length ? others.filter(point => point.y <= yBounds.max) : others, ...fieldStyle }
        ];
        if (raised.length) datasets.push({ label: 'Other athletes', data: raised, ...fieldStyle, pointStyle: 'triangle', pointRadius: 4, pointHoverRadius: 6 });
        if (measure.clock) {
            datasets.push({ label: 'Same age', type: 'line', data: [{ x: low, y: low }, { x: high, y: high }],
                borderColor: muted, borderWidth: 1, borderDash: [4, 5], pointRadius: 0, pointHitRadius: 0, order: 2 });
        }
        const axis = { type: 'linear', border: { display: false },
            grid: { color: color('--athlete-modal-chart-grid'), drawTicks: false },
            ticks: { color: muted, padding: 8, font: { family: 'Roboto', size: 11 }, maxRotation: 0 },
            title: { display: true, color: muted, font: { family: 'Roboto', size: 11 } } };
        const wrapPlotText = (text, available, font = '600 12px Roboto') => {
            // Browser zoom can leave less room than the usual phone layout.
            // Measure the bold title font (also safely bounds body text) rather
            // than guessing a character count or reducing readable type.
            const context = canvas.getContext('2d');
            context.save();
            context.font = font;
            const lines = [];
            let line = '';
            for (const word of String(text).split(/\s+/)) {
                if (line && context.measureText(line + ' ' + word).width > available) {
                    lines.push(line);
                    line = '';
                }
                for (const character of (line ? ' ' : '') + word) {
                    if (line && context.measureText(line + character).width > available) {
                        lines.push(line.trimEnd());
                        line = '';
                    }
                    line += character;
                }
            }
            if (line) lines.push(line);
            context.restore();
            return lines;
        };
        // A reading docked over the legend line wraps as text; only a tooltip
        // painted on the canvas needs measured lines.
        const docked = typeof window.LwcCharts?.readout === 'function';
        const reading = (point, system) => measure.name + ': ' +
            formatResultValue(point.series, point.index, point.date, system) + ' ' + resultUnitText(measure, system);
        const titleLines = text => docked ? [String(text)] : wrapPlotText(text, Math.max(1, plot.clientWidth - 32));
        const plugins = [];
        if (raised.length > 1) plugins.push(resultEdgeMarkers);
        if (caps.length) plugins.push(resultScoreCaps);
        state.chart = new window.Chart(canvas, {
            type: 'scatter', data: { datasets },
            plugins,
            options: {
                // Axis figures read like every other number in the dialog.
                locale: 'en-US',
                responsive: true, maintainAspectRatio: false, animation: false,
                // The athlete's own point under a finger reads as theirs (charts.js).
                interaction: { mode: window.Chart.Interaction?.modes?.lwcSubject ? 'lwcSubject' : 'nearest', axis: 'xy', intersect: false },
                layout: { padding: { top: 10, right: 10 } },
                plugins: {
                    resultScoreCaps: { caps, color: accent },
                    legend: { display: false },
                    tooltip: { enabled: true, position: 'nearest', displayColors: false,
                        backgroundColor: tooltip, titleColor: ink, bodyColor: ink, borderColor: accent, borderWidth: 1,
                        padding: 10, cornerRadius: 6, caretPadding: 7, titleFont: { family: 'Roboto', size: 12, weight: '600' },
                        bodyFont: { family: 'Roboto', size: 12 },
                        filter: item => item.dataset.label !== 'Same age',
                        callbacks: {
                            title: items => items.length ? titleLines(items[0].raw.name) : '',
                            beforeBody: items => items.length ? formatResultDate(items[0].raw.date) : '',
                            label: item => [
                                ...titleLines(reading(item.raw)),
                                ...titleLines(`Chronological age: ${Number(item.raw.x).toFixed(1)} years`)
                            ]
                        }
                    }
                },
                scales: {
                    x: { ...axis, grid: { display: false },
                        min: low, max: high,
                        title: { ...axis.title, text: context => context.chart.width < 180
                            ? ['Chronological', 'age (years)'] : 'Chronological age (years)' },
                        afterBuildTicks: scale => { scale.ticks = ageTicks.map(value => ({ value })); },
                        ticks: { ...axis.ticks, autoSkipPadding: 8 } },
                    y: { ...axis, min: yBounds.min, max: yBounds.max, ticks: { ...axis.ticks, stepSize: yBounds.step, callback: resultUnitTickLabel },
                        afterBuildTicks: scale => resultUnitTicks(scale, measure, yBounds.step),
                        afterFit: reserveResultUnitAxis,
                        title: { ...axis.title, text: () => `${measure.name} (${resultUnitText(measure)})` } }
                }
            }
        });
        if (docked) {
            const otherReading = window.LwcResultUnits?.convertible(resultBiomarkers[measure.key]?.field)
                ? point => reading(point, otherResultSystem()) : undefined;
            window.LwcCharts.readout(state.chart, state.head, state.controls, otherReading);
            addResultReadingControls(state, raised.length ? [0, 2, 1] : [0, 1]);
        }
        if (focusReading) (state.controls.firstElementChild ?? state.button).focus();
    });
}

// Paint behind the field on every resize, without adding selectable readings.
const resultScoreCaps = {
    id: 'resultScoreCaps',
    beforeDatasetsDraw({ ctx, chartArea, scales }, _args, { caps, color }) {
        ctx.save();
        ctx.strokeStyle = color;
        ctx.lineWidth = 1.5;
        ctx.setLineDash([6, 4]);
        ctx.beginPath();
        for (const cap of caps) {
            const y = scales.y.getPixelForValue(cap);
            ctx.moveTo(chartArea.left, y);
            ctx.lineTo(chartArea.right, y);
        }
        ctx.stroke();
        ctx.restore();
    }
};

// Keep neighbouring triangles distinct as the age axis shrinks. Their short
// leaders point to the original ages. The data and both scales stay untouched.
const resultEdgeMarkers = {
    id: 'resultEdgeMarkers',
    afterDatasetUpdate(chart, { index, meta }) {
        if (chart.data.datasets[index].pointStyle !== 'triangle') return;
        const points = meta.data;
        const { left, right } = chart.chartArea;
        const gap = Math.min(24, (right - left) / (points.length - 1));
        let previous = left - gap;
        for (const point of points) {
            point.x = Math.max(point.x, previous + gap);
            previous = point.x;
        }
        let next = right + gap;
        for (let i = points.length - 1; i >= 0; i--) {
            points[i].x = Math.min(points[i].x, next - gap);
            next = points[i].x;
        }
    },
    beforeDatasetDraw(chart, { index, meta }) {
        const dataset = chart.data.datasets[index];
        if (dataset.pointStyle !== 'triangle') return;
        const ctx = chart.ctx;
        ctx.save();
        ctx.strokeStyle = dataset.pointBackgroundColor;
        ctx.lineWidth = 1;
        ctx.beginPath();
        meta.data.forEach((point, i) => {
            const ageX = chart.scales.x.getPixelForValue(dataset.data[i].x);
            if (Math.abs(ageX - point.x) < 1) return;
            ctx.moveTo(ageX, point.y + 5);
            ctx.lineTo(point.x, point.y);
        });
        ctx.stroke();
        ctx.restore();
    }
};

function addResultReadingControls({ chart, controls, measure }, datasetOrder) {
    let readings;
    for (const direction of [-1, 1]) {
        const button = document.createElement('button');
        button.type = 'button';
        button.setAttribute('aria-label', `${direction < 0 ? 'Previous' : 'Next'} ${measure.name} reading`);
        button.onclick = () => {
            // Begin with the latest subject reading, then visit edge markers
            // before the full field. A point already picked is the starting point.
            readings ??= datasetOrder.flatMap(datasetIndex =>
                chart.data.datasets[datasetIndex].data.map((_, index) => ({ datasetIndex, index })));
            if (!readings.length) return;
            const last = chart.tooltip.dataPoints?.[0];
            const at = last ? readings.findIndex(p => p.datasetIndex === last.datasetIndex && p.index === last.dataIndex) : -1;
            const start = Math.max(0, chart.data.datasets[0].data.length - 1);
            const point = readings[at < 0 ? start : (at + direction + readings.length) % readings.length];
            const position = chart.getDatasetMeta(point.datasetIndex).data[point.index];
            chart.setActiveElements([point]);
            chart.tooltip.setActiveElements([point], { x: position.x, y: position.y });
            chart.draw();
        };
        controls.appendChild(button);
    }
}

// Even value ticks over the readings: a clock shares its axis with the same-age
// line; a biomarker never drops below zero and lets a far outlier stand on its
// top edge rather than flatten the field.
function resultPlotBounds(points, measure, ticks, ages, caps) {
    const values = points.map(point => point.y).sort((a, b) => a - b);
    let low = values[0];
    let high = values.at(-1);
    if (measure.clock) {
        low = Math.min(low, ages[0]);
        high = Math.max(high, ages[1]);
    } else if (values.length >= 20) {
        const ownHigh = Math.max(...points.filter(point => point.isAthlete).map(point => point.y));
        const usual = Math.max(ownHigh, values[Math.floor((values.length - 1) * .99)]);
        if (high > usual * 1.5) high = usual;
    }
    // Include limits after outlier selection, even if the whole field scores
    // on one side of a cap. Keep the dashed line clear of the plot edges.
    if (caps.length) {
        low = Math.min(low, ...caps);
        high = Math.max(high, ...caps);
        const clearance = Math.max(high - low, Math.abs(high) * .1) * .06;
        low = Math.max(0, Math.min(low, Math.min(...caps) - clearance));
        high = Math.max(high, Math.max(...caps) + clearance);
    }
    const span = Math.max(high - low, Math.abs(high) * .1, 1e-6);
    const raw = span / ticks;
    const power = Math.pow(10, Math.floor(Math.log10(raw)));
    const step = [1, 2, 2.5, 5, 10].map(multiple => multiple * power).find(candidate => candidate >= raw * .999);
    let min = Math.floor(low / step) * step;
    let max = Math.ceil(high / step) * step;
    if (low >= 0) min = Math.max(0, min);
    if (max - min < step) max = min + step;
    return { min: Number(min.toFixed(10)), max: Number(max.toFixed(10)), step };
}

// Apply exactly the same conversions as a full profile. A one-bit difference
// can put an athlete ahead of their own reading in a percentile comparison.
const logCrp = value => Math.log(value / 10);
const cellCount = (wbc, percent) => wbc * percent / 100;

function radarSample({ age, pheno, bortz, wbc }) {
    if (pheno) {
        const values = pheno.slice();
        values[4] = logCrp(pheno[4]);
        return { chronoAtLowestPhenoAge: age, bestBiomarkerValues: values };
    }
    const values = bortz.slice();
    values[13] = cellCount(wbc, bortz[13]);
    values[14] = cellCount(wbc, bortz[14]);
    return { chronoAtLowestBortzAge: age, bestBortzValues: values };
}

function prepareBiomarkerValues(entry, ageAtEntry) {
    return [
        ageAtEntry,
        entry.AlbGL,
        entry.CreatUmolL,
        entry.GluMmolL,
        logCrp(entry.CrpMgL),
        entry.Wbc1000cellsuL,
        entry.LymPc,
        entry.McvFL,
        entry.RdwPc,
        entry.AlpUL
    ];
}

function prepareBortzValues(entry, ageAtEntry) {
    return [
        ageAtEntry,
        entry.AlbGL,
        entry.AlpUL,
        entry.UreaMmolL,
        entry.CholesterolMmolL,
        entry.CreatUmolL,
        entry.CystatinCMgL,
        entry.Hba1cMmolMol,
        entry.CrpMgL,
        entry.GgtUL,
        entry.Rbc10e12L,
        entry.McvFL,
        entry.RdwPc,
        cellCount(entry.Wbc1000cellsuL, entry.MonocytePc),
        cellCount(entry.Wbc1000cellsuL, entry.NeutrophilPc),
        entry.LymPc,
        entry.AltUL,
        entry.ShbgNmolL,
        entry.VitaminDNmolL,
        entry.GluMmolL,
        entry.MchPg,
        entry.ApoA1GL
    ];
}

function populateProofsGallery(fullAthleteData) {
    const proofsGallery = getRuntimeElementById('proofsGallery');
    if (!proofsGallery) return;
    proofsGallery.innerHTML = '';

    const proofs = Array.isArray(fullAthleteData && fullAthleteData.Proofs)
        ? fullAthleteData.Proofs.filter(Boolean)
        : [];
    const previewCount = 6;
    const requestId = currentAthleteModalRequestId;
    const retryDelays = [2000, 10000];
    const toggle = proofsGallery.closest('.proofs-section')?.querySelector('.proofs-toggle');
    proofsGallery.dataset.proofCount = String(proofs.length);
    const setExpanded = expanded => {
        proofsGallery.querySelectorAll('.proof-item').forEach((item, index) => {
            item.hidden = !expanded && index >= previewCount;
        });
        if (toggle) {
            toggle.hidden = proofs.length <= previewCount;
            toggle.setAttribute('aria-expanded', String(expanded));
            toggle.textContent = expanded ? 'Show fewer' : `Show all ${proofs.length} proofs`;
        }
    };
    proofsGallery._setExpanded = setExpanded;
    if (toggle) toggle.onclick = () => setExpanded(toggle.getAttribute('aria-expanded') !== 'true');
    if (proofs.length === 0) {
        const empty = document.createElement('p');
        empty.className = 'proofs-empty';
        empty.textContent = 'No public proofs available yet.';
        proofsGallery.appendChild(empty);
    }

    proofs.forEach((proofUrl, index) => {
        const proofItem = document.createElement('div');
        proofItem.classList.add('proof-item');
        const img = document.createElement('img');
        // Keep other image sources working for older data and embedded callers.
        const previewUrl = /^\/athletes\/[\w-]+\/proof_[\w.-]+\.(?:webp|png|jpe?g|bmp|gif)(?:\?|$)/i.test(proofUrl)
            ? proofUrl.replace('/athletes/', '/api/proof-previews/')
            : proofUrl;
        if (previewUrl !== proofUrl) img.dataset.fullSrc = proofUrl;
        const label = `Enlarge proof image ${index + 1}`;
        let retries = 0;
        const isCurrent = () => img.isConnected && requestId === currentAthleteModalRequestId;
        img.onerror = () => {
            if (!isCurrent()) return;
            if (img.getAttribute('src') !== proofUrl) {
                img.src = proofUrl;
                return;
            }
            proofItem.classList.add('proof-preview-unavailable');
            img.setAttribute('aria-label', `Open proof ${index + 1} (preview unavailable)`);
            // Both sources may fail during the same interruption. Start each
            // retry with the smaller preview and leave other sheets alone.
            if (retries < retryDelays.length) {
                window.setTimeout(() => {
                    if (isCurrent() && proofItem.classList.contains('proof-preview-unavailable')) img.src = previewUrl;
                }, retryDelays[retries++]);
            }
        };
        img.onload = () => {
            proofItem.classList.remove('proof-preview-unavailable');
            img.setAttribute('aria-label', label);
        };
        img.alt = `Proof image ${index + 1}`;
        img.setAttribute('role', 'button');
        img.setAttribute('tabindex', '0');
        img.setAttribute('aria-label', label);
        img.loading = 'lazy';
        img.src = previewUrl;
        proofItem.appendChild(img);
        const number = document.createElement('span');
        number.className = 'proof-number';
        number.textContent = `Proof ${index + 1}`;
        number.setAttribute('aria-hidden', 'true');
        proofItem.appendChild(number);
        proofsGallery.appendChild(proofItem);

        const openProofImage = function () {
            openEnlargedView(img);
        };
        proofItem.addEventListener('click', openProofImage);
        img.addEventListener('keydown', function (event) {
            if (event.key !== 'Enter' && event.key !== ' ') return;
            event.preventDefault();
            openProofImage.call(this);
        });
    });
    setExpanded(false);
}

// Ordering creates a history entry, while filter edits replace the current
// entry. Browsers can keep newer form values when traversing those entries.
let leaderboardHistoryRestoreTimer = 0;
function reconcileRestoredLeaderboard(event) {
    if (isAthleteDialogOnlyRuntime) return;
    const url = new URL(location.href);
    const filterUrlKey = getLeaderboardFilterUrlKey(url);
    const restoreFilters = filterUrlKey !== null && renderedLeaderboardFilterUrlKey !== null &&
        filterUrlKey !== renderedLeaderboardFilterUrlKey;
    if (restoreFilters) debouncedFilter.cancel();
    window.clearTimeout(leaderboardHistoryRestoreTimer);
    leaderboardHistoryRestoreTimer = window.setTimeout(() => {
        window.LwcLeaderboardOrder.restore();
        if (!athleteResultsReady) {
            // Native form restoration can retain a later search on the
            // earlier sort entry. Restore the fields that are already live.
            if (filterUrlKey !== null && (event.type !== 'pageshow' || event.persisted || url.hash)) {
                applyLeaderboardUrlControls(url);
                refreshRankingIndicator?.();
                updateFullLeaderboardLink();
            }
            window.LwcLeaderboardOrder.syncControls();
            return;
        }
        // Reconcile after native form restoration. A profile or rank-only
        // traversal keeps the existing controls and their focus.
        if (restoreFilters) {
            applyLeaderboardUrlControls(url);
            renderedLeaderboardFilterUrlKey = filterUrlKey;
        }
        if (renderedLeaderboardSelection !== getLeaderboardSelectionKey()) {
            performFilter({ updateUrl: false });
        } else {
            // Back/Forward and rank-anchor changes can update the destination
            // without changing any filters or requiring new rows.
            updateFullLeaderboardLink();
        }
        if (event.type === 'hashchange') revealFlagTeam();
        if (event.persisted && history.state?.flagReturn?.url === location.href) restoreFlagLink();
        syncLeaderboardRankTarget({ scroll: event.type === 'hashchange' });
    }, 0);
}
window.addEventListener('pageshow', reconcileRestoredLeaderboard);
window.addEventListener('popstate', reconcileRestoredLeaderboard);
window.addEventListener('hashchange', reconcileRestoredLeaderboard);

// Ensure modal history cleanup
window.addEventListener('popstate', function (event) {
    const step = stepFromResult;
    stepFromResult = null;
    if (event.state?.modal === 'enlarged') {
        const viewer = runtimeRoot.querySelector('.lwc-viewer');
        if (viewer?.getAttribute('aria-hidden') === 'false') {
            return;
        }

        const parentCanRestore = modal.style.display === 'block'
            && !modal.classList.contains('fade-out');
        if (parentCanRestore && restoreEnlargedViewFromHistory(event.state)) {
            return;
        }

        const restored = event.state.athlete
            && window.openAthleteModalBySlug(event.state.athlete, {
                historyMode: 'preserve',
                restoreEnlargedState: event.state
            });
        if (!restored) {
            history.replaceState({}, '', originalAthletelessURL);
        }
        return;
    }

    if (event.state?.modal === 'details') {
        if (modal._historyClosePending) {
            closeDirectAthleteProfile();
            return;
        }
        const viewer = runtimeRoot.querySelector('.lwc-viewer[open]');
        if (viewer) {
            closeEnlargedView(viewer);
        }

        if (modal.style.display !== 'block' || modal.classList.contains('fade-out')
            || modal.querySelector('.modal-content')?.dataset.athleteSlug !== event.state.athlete) {
            const restored = event.state.athlete
                && window.openAthleteModalBySlug(event.state.athlete, { historyMode: 'preserve' });
            if (!restored) {
                history.replaceState({}, '', originalAthletelessURL);
            }
        } else if (step && !event.state.resultDomain) step();
        else if (!viewer) restoreResultDomain(event.state);
        return;
    }

    const modalContent = runtimeRoot.querySelector('#detailsModal .modal-content');
    if (modal.style.display === 'block' && isGuessMyAgeDismissBlocked(modalContent)) {
        // Guess My Age deliberately cannot be abandoned mid-round. Undo a
        // Back-menu jump, then let the details-state pop close any viewer.
        history.forward();
        return;
    }

    if (reloadedProfileReturn) {
        // Reloading a canonical profile fetched the homepage template. Back
        // can still be a same-document traversal to its original page.
        const lastProfile = '/athlete/' + modal.querySelector('.modal-content')?.dataset.athleteSlug;
        const scrollMode = history.scrollRestoration;
        history.replaceState({ ...event.state, restoreAthleteBoard: { ...reloadedProfileReturn, lastProfile, scrollMode } }, '');
        history.scrollRestoration = 'manual';
        location.reload();
        return;
    }
    closeOpenComponents({ fromHistory: true, closeAll: true });
});

const sidebarPanel = sidebar?.querySelector('.sidebar-panel');
const sidebarRail = sidebar?.querySelector('.sidebar-rail');
const sidebarToggle = runtimeRoot.querySelector('.sidebar-toggle');
const sidebarClose = runtimeRoot.querySelector('.sidebar-close');
const hasLeaderboardSidebar = !!(sidebar && sidebarToggle && sidebarClose);
const mobileDrawerMediaQuery = window.matchMedia('(max-width: 768px), (max-width: 932px) and (max-height: 480px) and (orientation: landscape)');
let leaderboardTableHeightFrame = 0;
let leaderboardTableResizeObserver = null;
let sidebarDrawerCloseTimer = 0;
let sidebarDeckCloseAnimation = null;
let sidebarDealTimer = 0;
let stopResultsGlide = () => {};
let flowDeckOpenY = null;

function isMobileDrawerViewport() {
    return mobileDrawerMediaQuery.matches;
}

function syncSidebarPanelInteractivity() {
    if (!sidebarPanel) return;
    const hidden = !sidebar.classList.contains('expanded') || sidebar.classList.contains('is-closing');
    if (sidebarPanel.inert !== hidden) sidebarPanel.inert = hidden;
    if (sidebarPanel.getAttribute('aria-hidden') !== String(hidden)) sidebarPanel.setAttribute('aria-hidden', String(hidden));
}

function scheduleLeaderboardTableHeightSync() {
    if (leaderboardTableHeightFrame) return;
    leaderboardTableHeightFrame = requestAnimationFrame(syncLeaderboardTableHeight);
}

function syncLeaderboardTableHeight() {
    leaderboardTableHeightFrame = 0;
    syncSidebarPanelInteractivity();

    const leaderboard = runtimeRoot.querySelector('.leaderboard');
    if (!leaderboard) return;

    // Complete geometry reads before writing styles. Sidebar measurements must
    // not invalidate every athlete and badge through inherited board variables.
    if (isMobileDrawerViewport()) {
        leaderboard.style.removeProperty('min-height');
        sidebar?.style.removeProperty('--leaderboard-table-height');
        sidebar?.style.removeProperty('--leaderboard-title-height');
        sidebar?.style.removeProperty('--leaderboard-head-height');
        return;
    }
    const table = runtimeRoot.querySelector('.leaderboard--flags > .flag-leaderboard') || runtimeRoot.querySelector('.leaderboard > table');
    if (!table) return;
    const headHeight = table.tHead?.getBoundingClientRect().height;
    const tableHeight = table.getBoundingClientRect().height;
    // Hover/expansion temporarily hides the rail title. Keep its measured
    // footprint so opening the overlay cannot shorten the board beneath it.
    const titleHeight = fullLeaderboard?.hasAttribute('data-league') ? 0 : measureCollapsedTitleHeight()
        ?? (parseFloat(sidebar.style.getPropertyValue('--leaderboard-title-height')) || 0);
    if (headHeight > 0) sidebar.style.setProperty('--leaderboard-head-height', `${Math.ceil(headHeight)}px`);
    else sidebar.style.removeProperty('--leaderboard-head-height');
    if (tableHeight > 0) {
        sidebar.style.setProperty('--leaderboard-table-height', `${Math.ceil(tableHeight)}px`);
        sidebar.style.setProperty('--leaderboard-title-height', `${titleHeight}px`);
        leaderboard.style.minHeight = `${Math.max(Math.ceil(tableHeight), titleHeight)}px`;
    }
}

function installLeaderboardTableHeightObserver(onPanelResize) {
    const table = runtimeRoot.querySelector('.leaderboard > table');
    if (!table) return;

    if ('ResizeObserver' in window) {
        leaderboardTableResizeObserver = new ResizeObserver(entries => {
            scheduleLeaderboardTableHeightSync();
            // The dock can wrap and shorten the panel after the window resize.
            if (entries.some(entry => entry.target === sidebarPanel)) onPanelResize();
        });
        leaderboardTableResizeObserver.observe(table);
        if (table.tHead) leaderboardTableResizeObserver.observe(table.tHead);
        const flags = getRuntimeElementById('flagLeaderboard');
        if (flags) leaderboardTableResizeObserver.observe(flags);
        if (sidebarPanel) leaderboardTableResizeObserver.observe(sidebarPanel);
        const title = runtimeRoot.querySelector('.collapsed-title');
        if (title) leaderboardTableResizeObserver.observe(title);
        // Updating the measured column-head height also resizes the rail icon.
        // Include that second layout pass before caching the title footprint.
        const icon = runtimeRoot.querySelector('.sidebar-rail-icon');
        if (icon) leaderboardTableResizeObserver.observe(icon);
    }

    // Font swaps can shrink the table before ResizeObserver queues the next frame.
    // Update the sidebar and minimum height before the homepage restores scroll anchoring.
    document.fonts.addEventListener('loadingdone', scheduleLeaderboardTableHeightSync);
    scheduleLeaderboardTableHeightSync();
}

sidebarToggle?.addEventListener('click', (event) => {
    toggleSidebar({ focusDrawerClose: event.detail === 0 });
});

sidebarRail?.addEventListener('click', (event) => {
    // The rail disappears when opened, so transfer focus for pointer input too.
    openSidebar({ focusDrawerClose: true, focusVisible: event.detail === 0 });
});

sidebar?.addEventListener('mouseleave', () => {
    // An explicit close wins over hover until the pointer leaves the rail.
    sidebar.classList.remove('button-collapsed');
    syncSidebarPanelInteractivity();
});

sidebarClose?.addEventListener('click', (event) => {
    closeSidebar({ restoreFocus: true, focusVisible: event.detail === 0 });
});

document.addEventListener('click', (event) => {
    if (!hasLeaderboardSidebar) return;
    const isMobileDrawer = isMobileDrawerViewport();
    if (!sidebar.classList.contains('expanded')) return;
    if (sidebar.contains(event.target) || sidebarToggle.contains(event.target)) return;

    if (isMobileDrawer) {
        closeSidebar();
    }
});

document.addEventListener('keydown', (event) => {
    if (!hasLeaderboardSidebar) return;
    if (event.key !== 'Tab') return;
    if (modal.style.display === "block") return;

    const isMobileDrawer = isMobileDrawerViewport();
    if (!isMobileDrawer || !sidebar.classList.contains('expanded')) return;

    // The header and footer bound the tab order, regardless of how many filters are visible.
    const firstControl = clearSidebarFiltersButton?.tabIndex === 0 ? clearSidebarFiltersButton : sidebarClose;
    const lastControl = sidebarResults;
    const activeElement = document.activeElement;

    if (!sidebar.contains(activeElement)) {
        event.preventDefault();
        focusSidebarControl(firstControl);
    }
    else if (event.shiftKey && activeElement === firstControl) {
        event.preventDefault();
        focusSidebarControl(lastControl);
    }
    else if (!event.shiftKey && activeElement === lastControl) {
        event.preventDefault();
        focusSidebarControl(firstControl);
    }
});

document.addEventListener('keydown', (event) => {
    if (!hasLeaderboardSidebar) return;
    if (event.key !== 'Escape' && event.key !== 'Esc') return;
    if (modal.style.display === "block") return;
    // Let the native disclosure consume Escape before its underlying filter deck.
    if (searchReasonPopover?.matches(':popover-open')) return;

    const searchInput = getRuntimeElementById('athleteSearch');
    if (document.activeElement === searchInput && searchInput.value.trim().length > 0) return;

    if (!sidebar.classList.contains('expanded')) return;

    event.preventDefault();
    closeSidebar({ restoreFocus: true });
});

function syncSidebarDrawerBackdrop() {
    if (!hasLeaderboardSidebar) return;
    const isMobileDrawer = isMobileDrawerViewport();
    const isOpenMobileDrawer = isMobileDrawer && sidebar.classList.contains('expanded');
    clearTimeout(sidebarDrawerCloseTimer);
    sidebarDrawerCloseTimer = 0;
    sidebar.inert = isMobileDrawer && !isOpenMobileDrawer;
    if (isOpenMobileDrawer) {
        window.lwcFitSheetViewport?.(sidebar);
        const wasOpen = document.body.classList.contains('sidebar-drawer-open');
        const bodyWidth = document.body.clientWidth;
        document.body.classList.add('sidebar-drawer-open');
        if (!wasOpen) document.body.style.setProperty('--sidebar-body-width', getLockedBodyWidth(bodyWidth));
        document.body.classList.remove('sidebar-drawer-closing');
    } else if (isMobileDrawer && document.body.classList.contains('sidebar-drawer-open')) {
        document.body.classList.add('sidebar-drawer-closing');
        sidebarDrawerCloseTimer = finishAfterTransition(sidebar, 'transform', () => {
            sidebarDrawerCloseTimer = 0;
            document.body.classList.remove('sidebar-drawer-open', 'sidebar-drawer-closing');
            document.body.style.removeProperty('--sidebar-body-width');
        });
    } else {
        document.body.classList.remove('sidebar-drawer-open', 'sidebar-drawer-closing');
        document.body.style.removeProperty('--sidebar-body-width');
    }
    sidebar.setAttribute('aria-hidden', isMobileDrawer && !isOpenMobileDrawer ? 'true' : 'false');
    sidebarPanel.setAttribute('role', isOpenMobileDrawer ? 'dialog' : 'region');
    if (isOpenMobileDrawer) sidebarPanel.setAttribute('aria-modal', 'true');
    else sidebarPanel.removeAttribute('aria-modal');
    syncSidebarPanelInteractivity();
}

function focusSidebarControl(element, focusVisible = true) {
    element.classList.toggle('is-keyboard-focus', focusVisible);
    if (focusVisible) element.addEventListener('blur', () => {
        element.classList.remove('is-keyboard-focus');
    }, { once: true });
    try {
        element.focus({ preventScroll: true, focusVisible });
    }
    catch {
        element.focus({ preventScroll: true });
    }
}

// Keep search evidence aligned with the fields and legacy numeric forms used
// by filtering. The disclosure also covers evidence hidden by compact layouts.
const SEARCH_REASON_SOURCES = [
    { kind: 'name', icon: 'fa-user', label: 'Name match', read: athlete => athlete.name },
    { kind: 'flag', icon: 'fa-flag', label: 'Flag match', read: athlete => [...new Set([athlete.flag, athlete.canonicalFlag].filter(Boolean))].join(' · ') },
    { kind: 'contact', icon: 'fa-at', label: 'Contact match', read: athlete => athlete.mediaContact || '' },
    { kind: 'why', icon: 'fa-quote-left', label: 'Motivation match', read: athlete => athlete.why || '' }
];

function normalizeSearchText(text) {
    return window.normalizeString(String(text || ''));
}

function getMetricSearchParts(entry, view) {
    const { athlete, metric, metricValue } = entry;
    const percent = view === 'pheno' ? athlete.ageReductionPercent
        : (view === 'improvement' || view === 'bortz-improvement') ? null
        : (Number.isFinite(athlete.bortzAgeReductionPercent) ? athlete.bortzAgeReductionPercent : athlete.ageReductionPercent);
    const parts = [{ value: metric, label: metric }];
    if (Number.isFinite(metricValue)) parts.push({ value: metricValue.toFixed(1), label: `${metricValue.toFixed(1)} years` });
    if (view !== 'crowd' && Number.isFinite(percent)) parts.push({ value: percent.toFixed(1), label: `${percent.toFixed(1)}% age reduction` });
    if (view === 'crowd' && Number.isFinite(athlete.crowdCount)) parts.push({ value: String(athlete.crowdCount), label: `${athlete.crowdCount} guesses` });
    return parts;
}

function getSearchSnippet(text, term) {
    const source = String(text || '').replace(/\s+/g, ' ').trim();
    if (source.length <= 140) return source;
    // Match folded text, but quote the original sentence. Slicing by folded
    // offsets could split a ligature, a long word or the thought itself.
    const sentences = source.split(/(?<=[.!?…]) /);
    const index = sentences.findIndex(sentence => normalizeSearchText(sentence).includes(term));
    if (index < 0) return source;
    return (index ? '…' : '') + sentences[index];
}

let searchReasonPopover;
let searchReasonOwner;
const searchReasonPayloads = new WeakMap();

function closeSearchReason() {
    if (searchReasonPopover?.matches(':popover-open')) searchReasonPopover.hidePopover();
    searchReasonOwner?.setAttribute('aria-expanded', 'false');
    searchReasonOwner?.removeAttribute('aria-describedby');
    searchReasonOwner = null;
}

function placeSearchReason() {
    if (!searchReasonOwner || !searchReasonPopover?.matches(':popover-open')) return;
    const anchor = searchReasonOwner.getBoundingClientRect();
    if (!searchReasonOwner.isConnected || !anchor.width || !anchor.height || anchor.bottom <= 0 || anchor.top >= innerHeight) {
        closeSearchReason();
        return;
    }
    const panel = searchReasonPopover;
    const margin = 8;
    const topEdge = Math.max(window.visualViewport?.offsetTop ?? 0, window.lwcPageHeaderInset?.(searchReasonOwner) ?? 0) + margin;
    const bottomEdge = (window.lwcPopupBottom?.(searchReasonOwner) ?? innerHeight) - margin;
    const right = document.documentElement.clientWidth - margin;
    const below = anchor.bottom + margin;
    const above = anchor.top - margin;
    const roomBelow = bottomEdge - below;
    const roomAbove = above - topEdge;
    panel.style.maxWidth = `min(22.5rem, ${right - margin}px)`;
    const width = panel.offsetWidth;
    // Always leave the opener reachable. Prefer the whole quote beside it
    // before constraining a long one to the larger space above or below.
    const naturalHeight = panel.scrollHeight + panel.offsetHeight - panel.clientHeight;
    const beside = naturalHeight > Math.max(roomAbove, roomBelow)
        ? window.lwcPopupLeftBeside?.(anchor, width, margin, margin) ?? null : null;
    const useBelow = naturalHeight <= roomBelow || roomBelow >= roomAbove;
    const available = beside !== null ? bottomEdge - topEdge : useBelow ? roomBelow : roomAbove;
    panel.style.maxHeight = `${Math.max(0, Math.min(available, bottomEdge - topEdge))}px`;
    const height = panel.offsetHeight;
    const left = beside ?? Math.max(margin, Math.min(anchor.left + (anchor.width - width) / 2, right - width));
    const top = beside !== null ? anchor.top + (anchor.height - height) / 2 : useBelow ? below : above - height;
    panel.tabIndex = panel.scrollHeight > panel.clientHeight ? 0 : -1;
    panel.style.left = `${left}px`;
    panel.style.top = `${Math.max(topEdge, Math.min(top, bottomEdge - height))}px`;
}

// Retain the actual source (flag code, badge, or athlete) so a query refinement
// doesn't clone medals, start image requests or serialize DOM to compare marks.
function getSearchReasonMark(kind, evidence) {
    if (!evidence) return null;
    if (kind === 'flag') {
        const flag = document.createElement('span');
        flag.className = `fi fi-${evidence}`;
        return flag;
    }
    if (kind === 'member') {
        const face = document.createElement('img');
        face.className = 'search-reason-face';
        face.alt = '';
        face.src = getAthletePortraitUrl(evidence);
        wirePortraitFallback(face, evidence);
        return face;
    }
    return evidence instanceof Element
        ? window.LwcBadges.makeMedal(evidence, 'search-reason-medal')
        : window.LwcBadges.makeOverflowMedal(evidence, 'search-reason-medal');
}

function appendSearchReason(host, source, text, terms, evidence = null) {
    const existing = host.querySelector(`:scope > .search-reason--${source.kind}`);
    const chip = existing || document.createElement('button');
    if (!existing) chip.className = `search-reason search-reason--${source.kind}`;
    if (searchReasonPayloads.get(chip)?.evidence !== evidence) {
        const mark = getSearchReasonMark(source.kind, evidence);
        chip.classList.toggle('search-reason--pictured', !!mark);
        chip.classList.toggle('search-reason--overflow', source.kind === 'badge' && !!evidence?.html);
        if (mark) {
            mark.setAttribute('aria-hidden', 'true');
            chip.replaceChildren(mark);
        } else chip.innerHTML = `<i class="fas ${source.icon}" aria-hidden="true"></i>`;
    }
    searchReasonPayloads.set(chip, { text, terms, evidence });
    if (existing) return chip;
    chip.type = 'button';
    chip.setAttribute('aria-label', source.label);
    chip.setAttribute('aria-expanded', 'false');
    chip.setAttribute('aria-controls', 'leaderboardSearchReason');
    // Light dismiss closes the disclosure on press, before this chip's click
    // arrives. Remember it was open so a second tap closes instead of reopening.
    chip.addEventListener('pointerdown', () => {
        chip._openAtPress = searchReasonOwner === chip && !!searchReasonPopover?.matches(':popover-open');
    });
    chip.addEventListener('click', event => {
        const { text, terms } = searchReasonPayloads.get(chip);
        event.preventDefault();
        event.stopPropagation();
        const wasOpen = (event.detail > 0 && chip._openAtPress) || (searchReasonOwner === chip && searchReasonPopover?.matches(':popover-open'));
        chip._openAtPress = false;
        closeSearchReason();
        if (wasOpen) return;
        if (!searchReasonPopover) {
            searchReasonPopover = document.createElement('div');
            searchReasonPopover.id = 'leaderboardSearchReason';
            searchReasonPopover.className = 'search-reason-popover';
            searchReasonPopover.setAttribute('popover', 'auto');
            searchReasonPopover.setAttribute('role', 'region');
            runtimeRoot.appendChild(searchReasonPopover);
            searchReasonPopover.addEventListener('beforetoggle', event => {
                if (event.newState === 'closed') {
                    searchReasonOwner?.setAttribute('aria-expanded', 'false');
                    searchReasonOwner?.removeAttribute('aria-describedby');
                    searchReasonOwner = null;
                }
            });
            // Font reflow, browser zoom and focus scrolling can settle after the
            // click. Follow the button instead of dismissing the new disclosure.
            window.addEventListener('resize', placeSearchReason, { passive: true });
            window.addEventListener('lwc:sticky-header-change', placeSearchReason);
            window.visualViewport?.addEventListener('resize', placeSearchReason);
            document.addEventListener('scroll', event => {
                if (!searchReasonPopover.contains(event.target)) placeSearchReason();
            }, { capture: true, passive: true });
        }
        searchReasonPopover.setAttribute('aria-label', source.label);
        searchReasonPopover.textContent = text;
        window.highlightText(searchReasonPopover, terms);
        searchReasonOwner = chip;
        chip.setAttribute('aria-expanded', 'true');
        chip.setAttribute('aria-describedby', searchReasonPopover.id);
        searchReasonPopover.showPopover({ source: chip });
        searchReasonPopover.scrollTop = 0;
        placeSearchReason();
    });
    host.appendChild(chip);
    return chip;
}

function highlightAthleteRows(entries, rows, similarNames, searchTerms) {
    const names = new Set();
    if (searchTerms.length) {
        for (const { athlete } of entries) {
            const name = rows.get(athlete.name)?.querySelector('.athlete-name');
            if (!name) continue;
            highlightName(name, similarNames.get(athlete) || searchTerms);
            if (name._nameHighlights) names.add(name);
        }
    }
    for (const name of highlightedNames) {
        if (!names.has(name)) highlightName(name, []);
    }
    highlightedNames = names;
}

let highlightedNames = new Set();

function highlightName(element, wanted) {
    const text = wanted.length ? normalizeSearchText(element.textContent) : '';
    const terms = wanted.filter(term => text.includes(term));
    const key = terms.join(' ');
    const current = element.querySelector('.highlight') ? element._nameHighlights : '';
    if (key !== current) window.highlightText(element, terms);
    element._nameHighlights = key;
}

function clearSearchReasons(scope) {
    closeSearchReason();
    scope.querySelectorAll('.search-reason').forEach(element => element.remove());
    for (const cls of ['is-search-hit', 'is-search-value']) {
        for (const element of [...scope.getElementsByClassName(cls)]) element.classList.remove(cls);
    }
}

function markSearchReasons(terms, entries, view, matchesFlag, rowsByName, addedRow) {
    if (!terms.length) { clearSearchReasons(runtimeRoot); return; }
    if (!addedRow) closeSearchReason();
    // A longer query often keeps the same evidence. Retain those buttons and
    // marks so typing does not restart their animations or touch-target setup.
    const scope = addedRow ?? searchBoard?.results ?? runtimeRoot;
    const unusedChips = new Set(scope.getElementsByClassName('search-reason'));
    const unusedMarks = new Set([...scope.getElementsByClassName('is-search-hit'), ...scope.getElementsByClassName('is-search-value')]);
    const preceding = new Map();
    const reportReason = (host, ...args) => {
        const chip = appendSearchReason(host, ...args);
        const previous = preceding.get(host);
        const next = previous ? previous.nextElementSibling : host.querySelector(':scope > .search-reason');
        // Existing reasons are already in source order. Only insert new ones.
        if (!unusedChips.has(chip) && chip !== next) host.insertBefore(chip, next);
        preceding.set(host, chip);
        unusedChips.delete(chip);
    };
    const mark = (node, name) => {
        node?.classList.toggle(name, true);
        unusedMarks.delete(node);
    };
    entries.forEach(entry => {
        const athlete = entry.athlete;
        const row = rowsByName.get(athlete.name);
        if (!row || row.style.display === 'none') return;
        const nameText = normalizeSearchText(row.querySelector('.athlete-name')?.textContent);
        let pending = terms.filter(term => !nameText.includes(term));
        if (!pending.length) return;
        const identity = row.querySelector('.athlete-identity');
        if (!identity) return;

        const badges = Array.from(row.querySelectorAll('.badge-section .badge-class, .athlete-name-links .badge-class'));
        const badgeReasons = new Set();
        const badgeTerms = [];
        let firstBadgeHit = null;
        pending = pending.filter(term => {
            const hits = badges.filter(badge => normalizeSearchText(`${badge.getAttribute('title') || badge.getAttribute('data-badge-tip') || ''} ${badge.getAttribute('aria-label') || ''} ${badge.textContent || ''}`).includes(term));
            hits.forEach(badge => {
                mark(badge, 'is-search-hit');
                // The +N title concatenates unrelated awards. Use just the
                // matching items in the same stash as its badge tray.
                if (badge.classList.contains('badge-overflow-count')) {
                    const items = window.LwcBadges.overflowItems(badge)?.filter(item => normalizeSearchText(item.text).includes(term));
                    if (items?.length) {
                        firstBadgeHit ||= items[0];
                        items.forEach(item => badgeReasons.add(item.text));
                        return;
                    }
                } else firstBadgeHit ||= badge;
                const text = [badge.getAttribute('title') || badge.getAttribute('data-badge-tip'), badge.getAttribute('aria-label'), badge.textContent]
                    .find(value => normalizeSearchText(value).includes(term));
                badgeReasons.add(getSearchSnippet(text, term));
            });
            if (hits.length) badgeTerms.push(term);
            return hits.length === 0;
        });
        const badgeSource = { kind: 'badge', icon: 'fa-medal', label: 'Badge match' };
        if (badgeTerms.length) reportReason(identity, badgeSource, [...badgeReasons].join('\n'), badgeTerms, firstBadgeHit);

        SEARCH_REASON_SOURCES.forEach(source => {
            if (!pending.length) return;
            const text = source.read(athlete);
            const normalized = normalizeSearchText(text);
            const hits = pending.filter(term => normalized.includes(term)
                || (source.kind === 'flag' && matchesFlag(athlete.flagFilterKey, term)));
            if (!hits.length) return;
            pending = pending.filter(term => !hits.includes(term));
            const code = source.kind === 'flag' ? getFlagIconCode(athlete.flag) || getFlagIconCode(athlete.canonicalFlag) : null;
            const highlights = hits.map(term => normalized.includes(term) ? term : normalizeSearchText(athlete.canonicalFlag));
            reportReason(identity, source, [...new Set(hits.map(term => getSearchSnippet(text, term)))].join('\n'), highlights, code);
        });
        if (!pending.length) return;
        const metricParts = getMetricSearchParts(entry, view);
        const metricHits = pending.filter(term => metricParts.some(part => normalizeSearchText(part.value).includes(term)));
        if (metricHits.length) {
            mark(row.querySelector('.age-reduction'), 'is-search-value');
            const hiddenHits = metricHits.filter(term => !normalizeSearchText(entry.metric).includes(term));
            if (hiddenHits.length) reportReason(identity, { kind: 'metric', icon: 'fa-chart-line', label: 'Score match' },
                [...new Set(metricParts.filter(part => hiddenHits.some(term => normalizeSearchText(part.value).includes(term))).map(part => part.label))].join('\n'), hiddenHits);
        }
        if (pending.some(term => !metricHits.includes(term) && String(entry.rank).includes(term))) mark(row.querySelector('.rank'), 'is-search-value');
    });
    unusedChips.forEach(chip => chip.remove());
    unusedMarks.forEach(node => node.classList.remove('is-search-hit', 'is-search-value'));
}

function markFlagSearchReasons(terms, teams) {
    const athleteTable = runtimeRoot.querySelector('.leaderboard table');
    if (athleteTable) clearSearchReasons(athleteTable);
    else closeSearchReason();
    const board = getRuntimeElementById('flagLeaderboard');
    board.querySelectorAll('.flag-team').forEach((row, index) => {
        const team = teams[index];
        const name = row.querySelector('.flag-team-name > span:last-child');
        const normalized = normalizeSearchText(team.flag);
        // An alias is evidence for the displayed country, not for one member.
        const flagTerms = terms.filter(term => !team.searchMatch?.typed.includes(term));
        const matches = flagTerms.every(term => normalized.includes(term)) ? flagTerms : [normalized];
        const key = matches.join(' ');
        if ((name._flagHighlights || '') !== key) {
            let label = name.querySelector(':scope > .flag-name-label');
            if (!label) {
                label = document.createElement('span');
                label.className = 'flag-name-label';
                label.textContent = team.flag;
                name.firstChild.replaceWith(label);
            }
            window.highlightText(label, matches);
            name._flagHighlights = key;
        }
        if (team.searchMatch) {
            const { athlete, terms: athleteTerms } = team.searchMatch;
            const sources = [
                athlete.displayName,
                ...SEARCH_REASON_SOURCES.map(source => source.read(athlete)),
                ...leaderboardSearchCache.get(athlete).badgeParts
            ];
            const evidence = new Set();
            for (const term of athleteTerms) {
                const source = sources.find(text => normalizeSearchText(text).includes(term));
                if (source) evidence.add(getSearchSnippet(source, term));
            }
            if (evidence.size) {
                // All the terms belong to one member. Name them only once,
                // even if the query spans their name, a badge and a quote.
                evidence.delete(athlete.displayName);
                const text = evidence.size ? `${athlete.displayName}: ${[...evidence].join('\n')}` : athlete.displayName;
                appendSearchReason(name, { kind: 'member', icon: 'fa-magnifying-glass', label: 'Athlete match' }, text, athleteTerms, athlete);
                return;
            }
        }
        name.querySelector(':scope > .search-reason')?.remove();
    });
}

// The results travel with the deck's lower edge instead of jumping past it.
// Only what the window can show moves: the whole board is one huge layer.
function glideResults(height, closing) {
    const results = runtimeRoot.querySelector('.leaderboard--flags > .flag-leaderboard') || runtimeRoot.querySelector('.leaderboard > table');
    if (!results?.animate) return;
    const moved = [];
    for (const part of results.tHead ? [results.tHead, ...results.tBodies[0].rows] : results.children) {
        const box = part.getBoundingClientRect();
        if (!box.height) continue;
        if (box.top - height >= innerHeight) break;
        moved.push(part);
    }
    if (!moved.length) return;
    const away = { transform: `translateY(-${height}px)` };
    const rest = { transform: 'none' };
    // The table clips to its corners; on their way its rows stand above it.
    results.style.overflow = 'visible';
    const animations = moved.map(part => part.animate(closing ? [rest, away] : [away, rest], closing
        ? { duration: 180, easing: 'ease-in', fill: 'forwards' }
        : { duration: 320, easing: 'cubic-bezier(0.2, 0, 0, 1)' }));
    stopResultsGlide = function stop() {
        if (stopResultsGlide !== stop) return;
        window.removeEventListener('scroll', stop);
        stopResultsGlide = () => {};
        animations.forEach(animation => animation.cancel());
        results.style.removeProperty('overflow');
    };
    // Let native sticky headings follow the reader from the first scroll frame.
    window.addEventListener('scroll', stopResultsGlide, { passive: true });
    if (!closing) animations[0].onfinish = stopResultsGlide;
}

function toggleSidebar(options = {}) {
    if (!hasLeaderboardSidebar) return;
    if (sidebar.classList.contains('expanded') && !sidebar.classList.contains('is-closing')) {
        closeSidebar();
    }
    else {
        openSidebar(options);
    }
}

function openSidebar(options = {}) {
    if (!hasLeaderboardSidebar) return;
    pendingFilterCounts?.();
    sidebarDeckCloseAnimation?.cancel();
    sidebarDeckCloseAnimation = null;
    stopResultsGlide();
    const opening = !sidebar.classList.contains('expanded');
    sidebar.classList.remove('is-closing');
    const isMobileDrawer = isMobileDrawerViewport();
    const drawerScrollX = window.scrollX;
    const drawerScrollY = window.scrollY;
    const fullDesktopBoard = !isMobileDrawer && sidebar.closest('main[data-leaderboard-page="full"]');
    // Keep an overlay over rows the visitor is already reading. Above the
    // results the panel belongs in the document, ahead of its column labels.
    let dockedDeck = false;
    if (fullDesktopBoard && fullDesktopBoard.classList.contains('has-dock-layout')) {
        const tools = sidebarToggle.closest('.leaderboard-toolbar.is-docked:not(.is-away)');
        const edge = tools?.getBoundingClientRect().bottom ?? (document.getElementById('site-sticky-header')?.getBoundingClientRect().bottom || 0);
        dockedDeck = sidebar.parentElement.getBoundingClientRect().top <= edge;
    }

    scheduleLeaderboardTableHeightSync();
    sidebar.classList.toggle('docked-deck', dockedDeck);
    sidebar.classList.remove('button-collapsed', 'collapsed');

    if (opening) {
        // Only opening deals the tiles; refreshed or returning ones are simply there.
        clearTimeout(sidebarDealTimer);
        sidebar.dataset.dealing = '';
        sidebarDealTimer = setTimeout(() => delete sidebar.dataset.dealing, 1200);
        flowDeckOpenY = fullDesktopBoard && !dockedDeck ? drawerScrollY : null;
        sidebar.classList.add('expanded');
    }
    sidebar.setAttribute('aria-hidden', 'false');
    if (!sidebarToggle.classList.contains('active')) {
        sidebarToggle.classList.add('active')
    }
    syncSidebarDrawerBackdrop();

    sidebarToggle.title = "Hide league filters";
    sidebarToggle.setAttribute('aria-label', 'Hide league filters');
    sidebarToggle.setAttribute('aria-expanded', 'true');
    sidebarRail?.setAttribute('aria-expanded', 'true');

    if (!isMobileDrawer) {
        // A rail can be opened far down the results. Bring the deck back into
        // reach without moving an already visible toolbar.
        if (!dockedDeck) {
            const top = sidebarToggle.getBoundingClientRect().top;
            const stickyHeight = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--site-sticky-height')) || 52;
            if (top < stickyHeight || top >= innerHeight) {
                window.scrollTo({ top: scrollY + sidebar.getBoundingClientRect().top - stickyHeight, behavior: 'instant' });
            }
            // A deck that ends below the screen comes up with its tools, at most until they meet the header.
            const below = sidebarPanel.getBoundingClientRect().bottom + 8 - innerHeight;
            const room = runtimeRoot.querySelector('.leaderboard-toolbar').getBoundingClientRect().top - stickyHeight;
            const rise = Math.floor(Math.min(below, room));
            if (opening && rise > 0) {
                window.scrollBy({ top: rise, behavior: leaderboardReducedMotion.matches ? 'instant' : 'smooth' });
                if (flowDeckOpenY !== null) flowDeckOpenY += rise;
            }
            if (opening && !leaderboardReducedMotion.matches) {
                glideResults(sidebarPanel.offsetHeight, false);
            }
        }
        if (options.focusDrawerClose) focusSidebarControl(sidebarClose, options.focusVisible);
    } else {
        // The drawer is already interactive. Let a subsequent Tab or tap win.
        focusSidebarControl(sidebarClose, options.focusVisible ?? !!options.focusDrawerClose);
        window.scrollTo({ left: drawerScrollX, top: drawerScrollY, behavior: 'instant' });
    }
}

function closeSidebar(options = {}) {
    if (!hasLeaderboardSidebar) return;
    if (sidebar.classList.contains('is-closing')) return;
    stopResultsGlide();
    const restoreFocus = options.restoreFocus ?? sidebar.contains(document.activeElement);
    const focusVisible = options.focusVisible ?? (options.restoreFocus === true);
    const collapse = () => {
        // Preserve the visible result when the in-flow deck disappears. If the
        // reader is still inside the deck, return to its controlling button.
        const openedHere = flowDeckOpenY !== null && Math.abs(scrollY - flowDeckOpenY) <= 1;
        const inFlow = !openedHere && !options.applied && !isMobileDrawerViewport() && !sidebar.classList.contains('docked-deck');
        const stickyHeight = inFlow && (parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--site-sticky-height')) || 52);
        const result = inFlow && [...runtimeRoot.querySelectorAll('.leaderboard > table tbody tr, .leaderboard-archives tr, .flag-leaderboard .flag-team')]
            .find(row => { const r = row.getBoundingClientRect(); return r.height > 0 && r.bottom > stickyHeight && r.top < innerHeight; });
        const anchor = result || sidebarToggle;
        const before = inFlow && anchor.getBoundingClientRect().top;
        sidebar.classList.remove('expanded', 'is-closing', 'docked-deck');
        resetFilterSearch();
        sidebar.classList.add('button-collapsed');
        sidebar.setAttribute('aria-hidden', 'true');
        syncSidebarDrawerBackdrop();
        syncLeaderboardTableHeight();
        if (openedHere && !options.applied && scrollY !== flowDeckOpenY) {
            window.scrollTo({ top: flowDeckOpenY, behavior: 'instant' });
        } else if (inFlow) {
            const desired = result ? before : Math.max(stickyHeight + 12, before);
            window.scrollTo({ top: scrollY + anchor.getBoundingClientRect().top - desired, behavior: 'instant' });
        }
        flowDeckOpenY = null;
    };
    sidebarToggle.classList.remove('active');
    sidebarToggle.title = "Show league filters";
    sidebarToggle.setAttribute('aria-label', 'Show league filters');
    sidebarToggle.setAttribute('aria-expanded', 'false');
    sidebarRail?.setAttribute('aria-expanded', 'false');

    if (!options.applied && !isMobileDrawerViewport() && sidebar.classList.contains('expanded') && !leaderboardReducedMotion.matches && sidebarPanel.animate) {
        sidebar.classList.add('is-closing');
        syncSidebarPanelInteractivity();
        const animation = sidebarPanel.animate([
            { clipPath: 'inset(0)', opacity: 1 },
            { clipPath: 'inset(0 0 100% 0)', opacity: 0 }
        ], { duration: 180, easing: 'ease-in', fill: 'forwards' });
        sidebarDeckCloseAnimation = animation;
        void animation.finished.then(() => {
            if (sidebarDeckCloseAnimation !== animation) return;
            sidebarDeckCloseAnimation = null;
            collapse();
            animation.cancel();
            stopResultsGlide();
        }, () => {});
        // Where closing moves the results up, they follow the deck. Elsewhere the visible row stays put.
        if (flowDeckOpenY !== null && Math.abs(scrollY - flowDeckOpenY) <= 1) {
            glideResults(sidebarPanel.offsetHeight, true);
        }
    } else {
        collapse();
    }

    if (restoreFocus) focusSidebarControl(sidebarToggle, focusVisible);
}

if (hasLeaderboardSidebar) {
    syncSidebarDrawerBackdrop();
    const list = sidebarPanel.querySelector('.sidebar-filter-list');
    let revealedFilter;
    let revealFrame = 0;
    const revealFilter = () => {
        revealFrame = 0;
        const active = document.activeElement;
        if (!sidebarPanel.contains(active) || !active.matches(':focus-visible, .is-keyboard-focus')) return;
        // The outline belongs to the tile. Desktop flags have their own scroller
        // inside the deck, while the phone sheet must leave the page in place.
        const tile = active.closest('label') || active;
        if (isMobileDrawerViewport()) {
            if (!list.contains(active)) return;
            if (revealedFilter?.active === active && revealedFilter.scrolled) return;
            window.lwcKeepPanelFocusVisible(list, tile);
            revealedFilter = { active, top: list.scrollTop, width: window.innerWidth };
        } else {
            revealedFilter = null;
            tile.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
        }
    };
    const scheduleFilterReveal = () => {
        if (!revealFrame && sidebarPanel.contains(document.activeElement)) revealFrame = requestAnimationFrame(revealFilter);
    };
    // A change in the number of columns can move the browser's scroll anchor
    // before resize runs. Only a scroll in the settled layout overrides focus.
    const rememberFilterScroll = () => {
        if (!revealFrame && revealedFilter?.width === window.innerWidth && list.scrollTop !== revealedFilter.top) {
            revealedFilter.scrolled = true;
        }
    };
    list.addEventListener('scroll', rememberFilterScroll);
    const revealChosenFilter = () => {
        revealedFilter = null;
        scheduleFilterReveal();
    };
    list.addEventListener('focusin', revealChosenFilter);
    // Selecting a tile makes its name bold and can add another line.
    // Catch it before the individual filter handlers stop propagation.
    list.addEventListener('change', revealChosenFilter, { capture: true });
    // CSS can hide the old control before the resize listener runs.
    const transferHiddenFocus = control => {
        if (control === sidebarResults && !isMobileDrawerViewport() && sidebar.classList.contains('expanded')) {
            focusSidebarControl(sidebarClose);
            scheduleFilterReveal();
        } else if (control === sidebarRail && isMobileDrawerViewport() && !sidebar.classList.contains('expanded')) {
            focusSidebarControl(sidebarToggle);
            sidebarToggle.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
        }
    };
    for (const control of [sidebarResults, sidebarRail]) {
        control?.addEventListener('blur', event => {
            if (!event.relatedTarget) transferHiddenFocus(control);
        });
    }
    const refitFilterSheet = () => {
        if (sidebar.classList.contains('expanded') && isMobileDrawerViewport()) window.lwcFitSheetViewport?.(sidebar);
    };
    window.visualViewport?.addEventListener('resize', () => {
        // A scroll can precede the keyboard resize but deliver its event after the refit.
        rememberFilterScroll();
        refitFilterSheet();
        scheduleFilterReveal();
    });
    window.visualViewport?.addEventListener('scroll', refitFilterSheet);
    installLeaderboardTableHeightObserver(() => {
        if (!isMobileDrawerViewport() && list.contains(document.activeElement)) scheduleFilterReveal();
    });
    sidebar.addEventListener('mouseenter', () => {
        syncSidebarPanelInteractivity();
        scheduleLeaderboardTableHeightSync();
    });
    phoneRows.addEventListener('change', () => {
        if (!phoneRows.matches) {
            if (searchBoard || broadSearch) performFilter({ updateUrl: false });
            else pendingFilterCounts?.();
        }
    });
    const syncFilterViewport = () => {
        transferHiddenFocus(document.activeElement);
        syncSidebarDrawerBackdrop();
        scheduleFilterReveal();
        scheduleLeaderboardTableHeightSync();
    };
    window.addEventListener('resize', syncFilterViewport);
    // Firefox can dispatch resize before updating the media query. Reconcile
    // on the actual breakpoint change so a visible rail cannot stay inert.
    if (typeof mobileDrawerMediaQuery.addEventListener === 'function') {
        mobileDrawerMediaQuery.addEventListener('change', syncFilterViewport);
    } else if (typeof mobileDrawerMediaQuery.addListener === 'function') {
        mobileDrawerMediaQuery.addListener(syncFilterViewport);
    }
}

// The sheet owns only a downward drag from its heading or grab area. A page
// swipe and scrolling the filter list must never toggle it.
let sidebarDragStart = null;
sidebar?.addEventListener('touchstart', event => {
    sidebarDragStart = null;
    if (!isMobileDrawerViewport() || !sidebar.classList.contains('expanded') || event.touches.length !== 1) return;
    const target = event.target;
    if (target.closest('button, input, a')) return;
    if (!target.closest('.sidebar-grab, .sidebar-heading')) return;
    const touch = event.touches[0];
    sidebarDragStart = { x: touch.clientX, y: touch.clientY };
}, { passive: true });
sidebar?.addEventListener('touchend', event => {
    const start = sidebarDragStart;
    sidebarDragStart = null;
    if (!start || !isMobileDrawerViewport() || !event.changedTouches.length) return;
    const touch = event.changedTouches[0];
    const dy = touch.clientY - start.y;
    if (dy > 50 && dy > Math.abs(touch.clientX - start.x)) closeSidebar({ restoreFocus: true, focusVisible: false });
}, { passive: true });
sidebar?.addEventListener('touchcancel', () => { sidebarDragStart = null; }, { passive: true });

// Updates the document title for the selected athlete.
function updatePageTitleForAthlete(athleteName, athleteRank, ruling) {
    const status = ruling ? 'Disqualified' : '#' + athleteRank;
    document.title = `${athleteName}${ruling?.Deceased ? ' †' : ''} (${status}) - Longevity World Cup`;
}

// Restore the latest leaderboard title rather than the title captured before filters changed.
function resetPageTitle() {
    document.title = currentLeaderboardDocumentTitle;
}
function addClickListenerToImages(selector, callback, accessibleLabel) {
    runtimeRoot.querySelectorAll(selector).forEach(img => {
        if (!img.dataset.listenerAdded) {
            if (img.closest('a[href]')) return;
            if (typeof accessibleLabel === 'function') {
                img.setAttribute('role', 'button');
                img.setAttribute('tabindex', '0');
                img.setAttribute('aria-label', accessibleLabel(img));
                img.addEventListener('keydown', event => {
                    if (event.key !== 'Enter' && event.key !== ' ') return;
                    event.preventDefault();
                    callback.call(img, event);
                });
            }
            img.addEventListener('click', callback);
            img.dataset.listenerAdded = true; // Mark this element as having a listener added
        }
    });
}

function updateAthleteInfoGrouping() {
    const groupedRowIds = [
        'crowdAgeContainer',
        'yourGuessContainer',
        'lowestBortzAgeContainer',
        'lowestPhenoAgeContainer',
        'bortzPaceOfAgingContainer',
        'paceOfAgingContainer',
        'bortzAgeReductionContainer',
        'ageReductionContainer'
    ];
    const groupedRows = groupedRowIds
        .map(id => getRuntimeElementById(id))
        .filter(Boolean);

    // These rows are controlled by their native hidden state. Reading computed
    // styles here flushed the entire profile three times during each hydration.
    const firstVisibleRow = groupedRows.find(row => !row.hidden);
    groupedRows.forEach(row => row.classList.toggle('athlete-info-group-first', row === firstVisibleRow));
}

function updateAthleteCrowdAge(athleteSlug, crowdAge, crowdCount) {
    const normalizedSlug = normalizeAthleteSlugForLookup(athleteSlug);
    const athleteData = findAthleteDataBySlug(normalizedSlug);
    const age = Number(crowdAge);
    const count = Number(crowdCount);
    if (athleteData) {
        athleteData.crowdAge = Number.isFinite(age) ? age : 0;
        athleteData.crowdCount = Number.isFinite(count) ? count : 0;
        athleteData.crowdAgeReduction = Number.isFinite(age)
            ? age - athleteData.chronologicalAge
            : null;
        // Guess submissions update this object in place, including eligibility.
        // Do not reuse the prior Crowd cohort or its displayed ordering values.
        leaderboardOrderingSnapshot = null;
        leaderboardSearchFields.clear();
        filterCountSections = null;
        flagSearchRows.clear();
        if (athleteData.orderValues) {
            const values = athleteData.orderValues;
            const hasCrowd = athleteData.crowdCount > 0 && Number.isFinite(age);
            values.crowd = hasCrowd ? age : null;
            values.crowdCount = athleteData.crowdCount;
            values.crowdReduction = hasCrowd && Number.isFinite(values.age) ? age - values.age : null;
        }
        // A guess can move other athletes in or out of first place, but
        // does not change their blood tests, teams or pace of aging.
        for (const athlete of athleteResults) {
            const candidates = athlete.bestRankCandidates;
            const index = candidates.findIndex(candidate => candidate.leagueType === 'crowd');
            if (index >= 0) candidates.splice(index, 1);
        }
        assignCrowdRanks(athleteResults);
    }

    const modalContent = runtimeRoot.querySelector('#detailsModal .modal-content');
    if (normalizeAthleteSlugForLookup(modalContent?.dataset.athleteSlug) !== normalizedSlug) return;
    updateCrowdContainer(age, count);
    if (athleteData) {
        const rankSummary = computeBestLeagueRank(athleteData);
        renderProfileRankings(athleteData, rankSummary.ultimateRank);
        updateBestStanding(rankSummary.bestCandidate);
    }
}

// The profile's ages on one scale: each clock's lane runs from birth to the
// oldest age shown. The bar is the ranked result's own reduction, measured from
// the age at its blood draw, which can be another one than the lowest age's.
const ageLanes = { now: null, crowd: null, guess: null, bortz: null, pheno: null };

function ageLane(lowest, ranked, chronological) {
    if (!Number.isFinite(lowest)) return null;
    const to = ranked ? ranked.chrono : chronological;
    return { low: lowest, from: ranked ? ranked.bio : lowest, to: Number.isFinite(to) ? to : lowest };
}

function renderAgeLanes(changes) {
    Object.assign(ageLanes, changes);
    const board = runtimeRoot.querySelector('#athlete-stats .athlete-age-board');
    if (!board) return;
    const lanes = [ageLanes.bortz, ageLanes.pheno].filter(Boolean);
    const oldest = Math.max(...[ageLanes.now, ageLanes.crowd, ageLanes.guess,
        ...lanes.flatMap(lane => [lane.low, lane.from, lane.to])].filter(Number.isFinite), 1);
    board.style.setProperty('--age-max', oldest.toFixed(3));
    for (const name of ['now', 'crowd', 'guess']) {
        if (Number.isFinite(ageLanes[name])) board.style.setProperty(`--age-${name}`, ageLanes[name].toFixed(3));
        else board.style.removeProperty(`--age-${name}`);
    }
    for (const clock of ['bortz', 'pheno']) {
        const lane = board.querySelector(`#lowest${clock === 'bortz' ? 'Bortz' : 'Pheno'}AgeContainer > .age-lane`);
        if (!lane || !ageLanes[clock]) continue;
        // The server draws the marks with the profile it renders; every other page starts empty.
        if (!lane.firstElementChild) {
            for (const mark of ['reduction', 'chronological', 'crowd', 'guess', 'biological']) {
                lane.appendChild(document.createElement('span')).className = 'age-lane-' + mark;
            }
        }
        for (const [name, age] of Object.entries(ageLanes[clock])) lane.style.setProperty(`--age-${name}`, age.toFixed(3));
        lane.toggleAttribute('data-older', ageLanes[clock].from > ageLanes[clock].to);
    }
}

function updateCrowdContainer(crowdAge, crowdCount) {
    const crowdContainer = getRuntimeElementById('crowdAgeContainer');
    restoreInactiveProfileContent(crowdContainer);
    const notEmptyCrowdContainer = getRuntimeElementById('notEmptyCrowdAgeContainer');
    const hasCrowdAge = Number.isFinite(crowdAge) && Number.isFinite(crowdCount) && crowdCount > 0;

    if (!hasCrowdAge) {
        crowdContainer.hidden = true;
        notEmptyCrowdContainer.hidden = true;
        getRuntimeElementById('crowdAge').textContent = '';
        getRuntimeElementById('crowdCount').textContent = '0';
    } else {
        crowdContainer.hidden = false;
        notEmptyCrowdContainer.hidden = false;
        getRuntimeElementById('crowdAge').textContent = crowdAge.toFixed(0);
        getRuntimeElementById('crowdCount').textContent = crowdCount.toFixed(0);
    }
    renderAgeLanes({ crowd: hasCrowdAge ? crowdAge : null });
    if (crowdContainer.hidden) deferInactiveProfileContent(crowdContainer);
}

function updateYourGuess() {
    const yourGuessContainer = getRuntimeElementById('yourGuessContainer');
    restoreInactiveProfileContent(yourGuessContainer);
    const yourGuessSpan = getRuntimeElementById('yourGuess');
    const modalContent = runtimeRoot.querySelector('#detailsModal .modal-content');
    const guessData = window.LwcGuessState?.get({
        AthleteSlug: modalContent?.dataset.athleteSlug,
        ProfileImageId: modalContent?.dataset.profileImageId
    });

    const guess = guessData?.value != null ? Number(guessData.value) : NaN;
    if (Number.isFinite(guess)) {
        yourGuessContainer.hidden = false;

        const isExact = guessData.exact ?? (guess === parseInt(getRuntimeElementById('chronologicalAge').textContent, 10));
        const beatCrowd = guessData.beatCrowd === true;

        // collect any matching icons
        const iconClasses = [];
        if (isExact) iconClasses.push('fa-bullseye');
        if (beatCrowd) iconClasses.push('fa-trophy');
        if (guessData.first) iconClasses.push('fa-medal');

        // build and render
        const iconsHTML = iconClasses.map(c => `<i class="fa ${c}" aria-hidden="true"></i>`).join(' ');
        yourGuessSpan.innerHTML = `${iconsHTML} <span class="age-board-figure">${guess}</span> <span class="unit">years</span>${guessData.first ? '<span class="age-board-guess-note"> (first to guess)</span>' : ''}`;

        // apply stamp to the value span only so the row stays a normal table row
        yourGuessSpan.classList.remove('first-guess-stamp', 'primary-stamp', 'golden-stamp');
        if (isExact) {
            yourGuessSpan.classList.add('golden-stamp');
        } else if (beatCrowd) {
            yourGuessSpan.classList.add('primary-stamp');
        } else if (guessData.first) {
            yourGuessSpan.classList.add('first-guess-stamp');
        }

    } else {
        // hide if no guess
        yourGuessContainer.hidden = true;
    }
    renderAgeLanes({ guess });
    if (yourGuessContainer.hidden) deferInactiveProfileContent(yourGuessContainer);
    updateAthleteInfoGrouping();
}

// The server-rendered controls can be used before this script arrives. Handle
// those edits just like input during the directory download. On back/forward,
// native form restoration can bring back values from another history entry.
if (searchInput && clearSearchButton && !isAthleteDialogOnlyRuntime && !getInitialAthleteSlug()) {
    const group = getRuntimeElementById('group-flags');
    const view = runtimeRoot.querySelector('input[name="leaderboardView"]:checked');
    const edited = group && view && (searchInput.value !== searchInput.defaultValue
        || group.checked !== group.defaultChecked || !view.defaultChecked);
    if (edited && performance.getEntriesByType('navigation')[0]?.type !== 'back_forward') {
        toggleClearIcon();
        performFilter();
    }
}

// Keep the small public surface used by page bootstraps, Guess My Age, and
// existing browser tests while the controller itself remains isolated.
window.LoadLeaderboard = LoadLeaderboard;
window.getLeaderboardPeek = name => {
    const athlete = athletesByName.get(name);
    if (!athlete) return null;
    return Object.freeze({
        ultimateRank: athlete.rank,
        flag: athlete.canonicalFlag,
        chronologicalAge: athlete.chronologicalAge,
        bortzRankResult: athlete.bortzRankResult,
        phenoRankResult: athlete.phenoRankResult,
        crowdAge: athlete.crowdAge,
        crowdCount: athlete.crowdCount,
        placements: athlete.placements
    });
};
// The podium stage and rank-change cues read the same standing the row shows.
window.getLeaderboardStanding = name => {
    const athlete = athletesByName.get(name);
    if (!athlete) return null;
    return Object.freeze({
        rank: athlete.rank,
        lastMonthRank: Number.isFinite(athlete.lastMonthRank) ? athlete.lastMonthRank : null,
        isNew: Boolean(athlete.isNew),
        comparable: athleteResultsReady && renderedStandingsComparable,
        flag: athlete.canonicalFlag || ''
    });
};
window.openEnlargedView = openEnlargedView;
window.closeEnlargedView = closeEnlargedView;
window.populateProofsGallery = populateProofsGallery;
window.closeAthleteShareMenu = closeAthleteShareMenu;
window.closeModal = closeModal;
window.updateAthleteCrowdAge = updateAthleteCrowdAge;
window.updateCrowdContainer = updateCrowdContainer;
window.updateYourGuess = updateYourGuess;
window.refreshAthleteAfterStaleGuess = refreshAthleteAfterStaleGuess;
})();
