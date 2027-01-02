// A missed athlete, flag, league or highlight address offers the real one it
// almost named: the closest reading by the site's own forgiving name search,
// with its face, flag, badge or picture, one tap away. The address itself is
// only ever a search query here; nothing from it is written into the page.
// No plausible reading, or too many to choose from, and the 404 stays as it was.

interface NearMissItem {
    readonly n: string;
    readonly p: string;
    readonly d?: string;
    readonly i?: string;
    readonly k?: string;
}

const NEAR_MISS_KINDS = new Set(["athlete", "flag", "league", "highlights"]);
const MOST_NEAR_MISSES = 4;

function readNearMisses(): { kind: string; items: NearMissItem[] } | null {
    const source = document.getElementById("notFoundNearMisses");
    if (!source?.textContent) return null;
    try {
        const parsed: unknown = JSON.parse(source.textContent);
        if (typeof parsed !== "object" || parsed === null) return null;
        const { kind, items } = parsed as { kind?: unknown; items?: unknown };
        if (typeof kind !== "string" || !NEAR_MISS_KINDS.has(kind) || !Array.isArray(items)) return null;
        const valid = items.filter((item): item is NearMissItem => typeof item === "object" && item !== null
            && typeof item.n === "string" && typeof item.p === "string" && item.p.startsWith("/"));
        return { kind, items: valid };
    } catch {
        return null;
    }
}

// The name the address tried: its own segment, decoded, without the punctuation a
// chat message carries along, separators read as spaces.
function readAddressName(): string {
    const segment = location.pathname.split("/").filter(Boolean)[1] ?? "";
    let text = segment;
    try {
        text = decodeURIComponent(segment);
    } catch {
        // A broken escape is still worth reading as typed.
    }
    return text
        .replace(/^[\s"'([{<«“‘]+|[\s"'.,;:!?)\]}>»”’…]+$/gu, "")
        .replace(/[\s_+.\-–—]+/gu, " ")
        .trim();
}

function leagueIcon(slug: string): string {
    const words = slug.replace(/-/g, " ");
    const division = ({ mens: "men's", womens: "women's", open: "open" } as Readonly<Record<string, string>>)[slug];
    return (division && window.TryGetDivisionFaIcon?.(division))
        || (slug === "amateur" ? window.TryGetLeagueTrackFaIcon?.("amateur") : "")
        || window.TryGetGenerationFaIcon?.(words)
        || window.TryGetExclusiveLeagueFaIcon?.(words)
        || window.TryGetLeagueTrackFaIcon?.("professional")
        || "fa-trophy";
}

function createNearMissMark(kind: string, item: NearMissItem): HTMLElement {
    const mark = document.createElement("span");
    mark.className = `not-found-near__mark not-found-near__mark--${kind}`;
    mark.setAttribute("aria-hidden", "true");
    if (kind === "flag") {
        mark.innerHTML = window.LwcFlags?.renderFlagTile(item.n) ?? "";
    } else if (kind === "league") {
        const icon = document.createElement("i");
        icon.className = `fas ${leagueIcon(item.k ?? "")}`;
        mark.append(icon);
    } else if (item.i) {
        const picture = new Image();
        picture.alt = "";
        picture.decoding = "async";
        picture.src = item.i;
        picture.addEventListener("error", () => picture.remove(), { once: true });
        mark.append(picture);
    }
    return mark;
}

async function offerNearMisses(): Promise<void> {
    const catalog = readNearMisses();
    const actions = document.querySelector(".not-found-actions");
    const query = readAddressName();
    const normalize = window.normalizeString;
    if (!catalog || !actions || !query || !window.findSimilarNames || !normalize) return;
    // A flag is also missed by its country's other names: /flag/deutschland.
    const flags = catalog.kind === "flag" ? window.LwcFlags : undefined;
    if (flags) await flags.prepareFlagNames();
    const otherNames = (item: NearMissItem) => flags?.getFlagOtherNames(item.n).map(other => other.name).join(" ") ?? "";

    // A very short fragment can start a name, but "zz" inside "Buzzeo"
    // isn't enough to suggest a person. Keep short words in longer queries.
    const fragment = normalize(query).length < 3;
    const people = catalog.items.map(item => {
        const others = otherNames(item);
        const text = normalize(`${item.n} ${item.d ?? ""} ${others}`);
        const displayName = item.d || others;
        return {
            name: item.n,
            ...(displayName ? { displayName } : {}),
            matches: (term: string) => fragment
                ? text.split(/[^\p{L}\p{N}]+/u).some(word => word.startsWith(term))
                : text.includes(term)
        };
    });
    // A whole name of exactly one flag's country is the answer by itself.
    const exact = flags ? catalog.items.flatMap((item, index) => flags.matchFlagName(item.n, query)?.exact ? [{ index }] : []) : [];
    const found = exact.length === 1 ? exact : window.findSimilarNames(query, people);
    // Many equally good readings are not an answer; a guess is never offered.
    if (!found.length || found.length > MOST_NEAR_MISSES) return;

    const list = document.createElement("ul");
    list.className = "not-found-near";
    list.dataset["kind"] = catalog.kind;
    found.forEach(({ index }, position) => {
        const item = catalog.items[index];
        if (!item) return;
        const entry = document.createElement("li");
        entry.style.setProperty("--near-i", String(position));
        const link = document.createElement("a");
        link.className = "not-found-near__link";
        link.href = item.p;
        const name = document.createElement("span");
        name.className = "not-found-near__name";
        name.textContent = catalog.kind === "athlete" && item.d ? item.d : item.n;
        const arrow = document.createElement("i");
        arrow.className = "fas fa-arrow-right not-found-near__go";
        arrow.setAttribute("aria-hidden", "true");
        link.append(createNearMissMark(catalog.kind, item), name, arrow);
        entry.append(link);
        list.append(entry);
    });
    if (list.childElementCount) actions.before(list);
}

void window.modulesReady?.then(offerNearMisses).catch(() => {});

export {};
