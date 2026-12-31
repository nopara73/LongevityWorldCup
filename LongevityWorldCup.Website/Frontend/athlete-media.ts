type Kind = 'watch' | 'listen' | 'read';
type CardPosition = 'lead' | 'side' | 'grid';
type Role = 'by' | 'with' | 'about';
type Filter = Kind | 'all' | 'recent' | 'by' | 'combat';

interface RecordEntry {
    id: string;
    formerIds?: string[];
    alternates?: string[];
    title: string;
    source: string;
    url: string;
    credits: Record<string, Role>;
    guests?: string[];
    format: string;
    kind: Kind;
    language?: string;
    date?: string;
    duration?: string;
    summary?: string;
    full?: string;
    featured?: boolean;
    imprint?: string;
    rank?: number;
    cover?: 'mic' | 'run' | 'cup';
}

interface Athlete {
    AthleteSlug: string;
    Name: string;
    CurrentPlacement?: number | null;
    OlderStoryIds?: string[];
    DisplayName?: string;
    ProfilePicThumb?: string;
    ProfilePicLeaderboardThumb?: string;
    ProfilePic?: string;
}

interface Contributor {
    name: string;
    slug: string;
    role: Role;
    placement: number;
    olderStoryIds?: string[] | undefined;
    picture: string;
    thumb: string;
    large: string;
}

type Story = RecordEntry & { people: Contributor[] };
type MediaWindow = Window & {
    getSharedAthletes(refresh?: boolean): Promise<Athlete[]>;
    fetchPublicJson(url: string, options?: { force: boolean }): Promise<RecordEntry[]>;
    trapFocusWithin(container: HTMLElement, event: KeyboardEvent): void;
};
const api = window as unknown as MediaWindow;
const formats: (Kind | 'all')[] = ['all', 'watch', 'listen', 'read'];
const labels: Record<Filter, string> = {
    all: 'All', watch: 'Watch', listen: 'Listen', read: 'Read',
    recent: 'Recent', by: 'By athletes', combat: 'Immortal Combat'
};
const dateLabel = new Intl.DateTimeFormat('en', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
const languages = new Intl.DisplayNames(['en'], { type: 'language' });
const storiesLabel = (n: number) => n === 1 ? '1 story' : `${n} stories`;
const escape = (s: string) => s.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
// WebKit can skip ordinary links when tabbing between the dialog buttons.
const external = (url: string) => `href="${escape(url)}" tabindex="0" target="_blank" rel="noopener noreferrer"`;
const select = <T extends HTMLElement = HTMLElement>(root: ParentNode, selector: string) => root.querySelector<T>(selector)!;

let catalog: Promise<RecordEntry[]> | undefined;
let stylesheet: Promise<void> | undefined;
function loadStyle(url: string) {
    return new Promise<void>((resolve, reject) => {
        const link = document.createElement('link');
        link.rel = 'stylesheet';
        link.href = url;
        link.onload = () => resolve();
        link.onerror = () => {
            link.remove();
            stylesheet = undefined;
            reject(new Error('Media stylesheet unavailable'));
        };
        // A stylesheet discovered while parsing can hold up later profile
        // scripts. Keep the page usable even if the reader's CSS stalls.
        const attach = () => document.head.append(link);
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', attach, { once: true });
        else attach();
    });
}

function followsProfile(event: MouseEvent) {
    return !event.defaultPrevented && !event.button && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey;
}

// The site header consumes this once, before the server-rendered profile is interactive.
function rememberProfile(link: HTMLAnchorElement) {
    try {
        const from = window.navigation?.activation ? window.navigation.currentEntry?.key : location.href.split('#')[0];
        sessionStorage.setItem('lwc.athlete-media.profile-return', JSON.stringify({ from, to: link.href }));
    } catch { /* Keep ordinary profile navigation when tab storage is unavailable. */ }
}

async function readCatalog(url: string, force = false): Promise<RecordEntry[]> {
    const records = await api.fetchPublicJson(url, { force });
    // Reject unusable responses before caching them or mounting a partial reader.
    if (!Array.isArray(records) || records.some(s =>
        !s?.credits || typeof s.credits !== 'object' || Array.isArray(s.credits) ||
        ![s.id, s.title, s.source, s.format, s.url].every(value => typeof value === 'string' && value.length > 0) ||
        (s.date && Number.isNaN(Date.parse(s.date)))))
        throw new Error('Invalid story catalog');
    return records;
}

function loadCatalog(url: string, retry = false) {
    return catalog ??= readCatalog(url, retry).catch(error => {
        catalog = undefined;
        throw error;
    });
}

export async function loadProfileCatalog(assets: DOMStringMap, embedded?: RecordEntry[]) {
    if (assets.mediaStyle) stylesheet ??= loadStyle(assets.mediaStyle);
    const source = embedded ?? loadCatalog(assets.catalog!);
    const [records] = await Promise.all([source, stylesheet]);
    return records;
}

export async function loadStories(assets: DOMStringMap, roster: Athlete[],
    profile?: { stories: RecordEntry[]; contributors: Athlete[] }): Promise<Story[]> {
    const records = await loadProfileCatalog(assets, profile?.stories);
    return creditStories(records, profile ? roster.concat(profile.contributors) : roster);
}

// Use current public names and portraits. A withdrawn profile cannot leave a
// broken profile link in a panel, even with an older cached catalog.
function creditStories(records: RecordEntry[], roster: Athlete[]): Story[] {
    const bySlug = new Map(roster.map(a => [a.AthleteSlug, a]));
    const safe = (address: string) => {
        if (!URL.canParse(address) || /\s/.test(address)) return false;
        const url = new URL(address);
        return url.protocol === 'https:' && !url.username && !url.password &&
            !(/^(www\.)?longevityworldcup\.com$/.test(url.hostname) && /^\/stories\/*$/i.test(url.pathname));
    };
    return records.filter(entry => safe(entry.url) && (!entry.full || safe(entry.full))).map(entry => {
        const people: Contributor[] = [];
        for (const [slug, role] of Object.entries(entry.credits)) {
            const athlete = bySlug.get(slug);
            if (!athlete) continue;
            const picture = athlete.ProfilePicLeaderboardThumb || athlete.ProfilePic || '';
            const place = athlete.CurrentPlacement;
            people.push({ slug, role, name: athlete.DisplayName?.trim() || athlete.Name, olderStoryIds: athlete.OlderStoryIds,
                placement: place && place > 0 ? place : Infinity,
                picture, thumb: athlete.ProfilePicThumb || picture, large: athlete.ProfilePic || picture });
        }
        return { ...entry, people };
    }).filter(s => s.people.length);
}

const paths = {
    watch: '<path fill="currentColor" stroke="none" d="M5 3Q5 1 7 2L22 11Q23.5 12 22 13L7 22Q5 23 5 21Z"/>',
    listen: '<path d="M3 15v-3a9 9 0 0 1 18 0v3"/><rect x="3" y="13" width="5" height="8" rx="2"/><rect x="16" y="13" width="5" height="8" rx="2"/>',
    read: '<path d="M5 3h9l5 5v13H5zM14 3v6h5M9 13h6M9 17h5"/>',
    left: '<path d="m15 6-6 6 6 6"/>',
    right: '<path d="m9 6 6 6-6 6"/>',
    out: '<path d="M5 19 19 5M6 5h13v13"/>',
    check: '<path d="m4 12 5 5 11-11"/>',
    close: '<path d="m6 6 12 12M6 18 18 6"/>',
    link: '<path d="m10 14 4-4m-5-2 3-3a5 5 0 1 1 7 7l-3 3M8 9l-3 3a5 5 0 0 0 7 7l3-3"/>',
    refine: '<path d="M3 7h5m4 0h9M3 17h9m4 0h5"/><circle cx="10" cy="7" r="2.5"/><circle cx="14" cy="17" r="2.5"/>',
    clock: '<circle cx="12" cy="12" r="9"/><path d="M12 6v6l4 2"/>',
    down: '<path d="m6 9 6 6 6-6"/>',
    cup: '<path d="M6 3h12v5c0 4-2.6 7-6 7s-6-3-6-7zM6 5H2a6 6 0 0 0 5 6m11-6h4a6 6 0 0 1-5 6m-5 4v6m-5 0h10"/>'
};
function icon(key: keyof typeof paths, size = 18) {
    return `<svg aria-hidden="true" viewBox="0 0 24 24" width="${size}" height="${size}" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linejoin="round" stroke-linecap="round">${paths[key]}</svg>`;
}

function portrait(who: Contributor, size: 'thumb' | 'picture' | 'large' = 'thumb', priority = false) {
    const src = who[size];
    return `<span class="am-portrait" aria-hidden="true"><span>${escape(who.name[0] || '')}</span>${src ? `<img src="${escape(src)}" alt="" ${priority ? 'fetchpriority="high"' : 'loading="lazy"'} decoding="async">` : ''}</span>`;
}

// Keep the initials visible if an old thumbnail disappears.
function onImageError(e: Event) {
    if (e.target instanceof HTMLImageElement && e.target.closest('.am-portrait, .am-thumbnail')) e.target.remove();
}

// Keep the portrait underneath a video thumbnail in case the publisher's CDN is unavailable.
function videoThumbnail(story: Story) {
    const video = new URL(story.url);
    const host = video.hostname.replace(/^(www|m)\./,'');
    const id = host === 'youtu.be' ? video.pathname.slice(1) : host === 'youtube.com' &&
        (video.searchParams.get('v') || video.pathname.match(/^\/(?:shorts|live|embed)\/([\w-]{11})$/)?.[1]);
    return id && /^[\w-]{11}$/.test(id)
        ? `<img class="am-thumbnail" loading="lazy" decoding="async" alt="" referrerpolicy="no-referrer" src="https://i.ytimg.com/vi/${id}/hqdefault.jpg">`
        : '';
}

function artwork(story: Story, large = false) {
    let contents = '';
    if (story.cover === 'cup') contents = `${icon('cup', 30)}${story.rank ? ' #' + story.rank : ''}`;
    else if (story.kind === 'listen') contents = `<span class="am-wave am-tone-${story.source.charCodeAt(0) % 4}"></span>`;
    else if (story.imprint) {
        const color = story.imprint.charCodeAt(0) % 5;
        contents = `<span class="am-imprint am-color-${color}">${escape(story.imprint)}</span>`;
    } else if (!story.cover) {
        contents = story.people.slice(0, 3).map(person => portrait(person, large ? 'large' : 'picture')).join('');
    }
    if (large && (story.imprint || story.kind === 'listen') && story.people.length === 1) {
        contents = portrait(story.people[0]!, 'large') + contents;
    }
    if (story.kind === 'watch' && !story.cover) contents += videoThumbnail(story);
    return `<span aria-hidden="true" class="am-art am-${story.cover ?? story.kind}">${contents}</span>`;
}

function meta(story: Story, dated = false) {
    return [story.source, story.language && languages.of(story.language), story.duration,
        dated && story.date && dateLabel.format(new Date(story.date))].filter(Boolean).map(s => escape(String(s))).join(' · ');
}

function credits(story: Story) {
    const roles: Role[] = ['by', 'with', 'about'];
    return roles.map(role => {
        const names = story.people.filter(person => person.role === role).map(person =>
            `<a tabindex="0" href="/athlete/${encodeURIComponent(person.slug.replaceAll('_', '-'))}">${portrait(person)}${escape(person.name)}</a>`);
        if (role === 'with' && story.guests) names.push(...story.guests.map(name => `<span>${escape(name)}</span>`));
        return names.length ? `<div class="am-credits"><small>${role}</small>${names.join('')}</div>` : '';
    }).join('');
}

function action(story: Story) {
    const host = new URL(story.url).hostname.replace(/^www\./,'');
    if (host === 'youtube.com' || host === 'youtu.be') return 'Watch on YouTube';
    if (host === 'podcasts.apple.com') return 'Listen on Apple Podcasts';
    if (story.format === 'highlight') return 'View highlight';
    if (story.kind === 'listen') return 'Listen to the episode';
    return story.source.length <= 15 ? `${labels[story.kind]} on ${escape(story.source)}`
        : `${labels[story.kind]} the ${escape(story.format)}`;
}

function filterStories(stories: Story[], filter: Filter) {
    switch (filter) {
        case 'all': return stories;
        case 'by': return stories.filter(s => s.people.some(p => p.role === 'by'));
        case 'combat': return stories.filter(s => s.source === 'Immortal Combat');
        case 'recent': return stories.filter(s => s.date).sort((a,b) => b.date!.localeCompare(a.date!));
        default: return stories.filter(s => s.kind === filter);
    }
}

function tabs(stories: Story[], selected: Filter, page = false) {
    return formats.map(filter => {
        const n = filterStories(stories, filter).length;
        const symbol = page && filter !== 'all' ? icon(filter, 16) : '';
        return n ? `<button type="button" data-filter="${filter}" aria-pressed="${filter === selected}">${symbol}${labels[filter]}${page ? '' : ` <span>${n}</span>`}</button>` : '';
    }).join('');
}

const buttons = (length: number) => length > 1 ? `
    <button class="am-circle" data-move="-1" aria-label="Previous story">${icon('left',22)}</button>
    <button class="am-circle" data-move="1" aria-label="Next story">${icon('right',22)}</button>` : '';

function adjacent(item: Story | undefined, step: -1 | 1) {
    if (!item) return '';
    const label = step === -1 ? 'Previous' : 'Next';
    return `<button data-move="${step}" aria-label="${label} story, ${escape(item.title)}">
        ${icon(step === -1 ? 'left' : 'right',22)}
        <span><small>${label}</small><strong>${escape(item.title)}</strong></span>
    </button>`;
}

function detail(story: Story, index: number, list: Story[]) {
    return `<article class="am-detail">
        <div class="am-top">
            <span class="am-type">${icon(story.kind,17)}${escape(story.format)}</span>
            <span class="am-position" aria-live="polite">${list.length > 1 ? `${index + 1} / ${list.length}` : ''}</span>
            ${story.id ? `<button data-copy class="am-circle" aria-label="Copy story link" title="Copy story link">${icon('link',19)}</button>` : ''}
            <button class="am-circle" data-close aria-label="Close story">${icon('close',22)}</button>
        </div>
        <div class="am-feedback" role="status"></div>
        <div class="am-reader">
            <div class="am-visual">${artwork(story,true)}</div>
            <div class="am-copy">
                <h2>${escape(story.title)}</h2>
                <p class="am-meta">${meta(story,true)}</p>
                ${story.summary ? `<p class="am-summary">${escape(story.summary)}</p>` : ''}
                <div class="am-people">${credits(story)}</div>
            </div>
        </div>
        <div class="am-primary">
            <a class="am-action" ${external(story.url)}>${icon(story.kind)}${action(story)}${icon('out',16)}</a>
            ${story.full ? `<a class="am-full" ${external(story.full)}>Watch the full conversation ${icon('out',15)}</a>` : ''}
        </div>
        ${list.length > 1 ? `<nav class="am-adjacent" aria-label="Browse stories">
            ${adjacent(list[index-1], -1)}${adjacent(list[index+1], 1)}
        </nav>` : ''}
    </article>`;
}

// A new visitor gets two picks. From then on only additions are marked new.
// Dismiss the older back catalog per athlete. Only an actual open counts
// across profiles when several athletes appear in the same piece.
const opened = new Set<string>();
const unsavedOpens = new Set<string>();
const storageKey = 'lwc.athlete-media.v1';
const storyKey = (story: Story) => story.id || story.url;

function saveHistory(key: string, entries: Set<string>) {
    try {
        localStorage.setItem(key, JSON.stringify([...entries]));
        return true;
    } catch { return false; }
}

// Earlier versions saved source URLs. Carry both opened and archived stories
// over to the stable ID while the catalog still recognizes the old link.
function readHistory(items: Story[], entries: Set<string>, key: string) {
    let saved: unknown;
    try {
        const raw = localStorage.getItem(key);
        entries.clear();
        saved = JSON.parse(raw || 'null');
    } catch { return false; }
    if (!Array.isArray(saved)) return false;
    for (const value of saved) if (typeof value === 'string') entries.add(value);

    const before = entries.size;
    for (const item of items) {
        if (!item.id || entries.has(item.id)) continue;
        if (entries.has(item.url) || item.alternates?.some(url => entries.has(url))
            || item.formerIds?.some(id => entries.has(id))) entries.add(item.id);
    }
    if (entries.size > before) saveHistory(key, entries);
    return true;
}

// A tab must not write cleared history back on the next open. Only retain
// unsaved visits across reads when the browser refused a write.
function syncOpened(items: Story[], event?: Event) {
    if (event instanceof StorageEvent) {
        if (event.key !== null && event.key !== storageKey) return false;
        if (event.newValue === null) unsavedOpens.clear();
    }
    readHistory(items, opened, storageKey);
    for (const id of unsavedOpens) opened.add(id);
    return true;
}

function remember(story: Story, catalog: Story[]) {
    syncOpened(catalog);
    const id = storyKey(story);
    if (opened.has(id)) return;
    opened.add(id);
    // A story opened via a shared link counts on each guest's first visit, too.
    for (const { slug, olderStoryIds } of story.people) initialArchive(slug, catalog.filter(s => slug in s.credits), olderStoryIds);
    if (saveHistory(storageKey, opened)) unsavedOpens.clear();
    else unsavedOpens.add(id);
}

function initialArchive(slug: string, items: Story[], olderStoryIds?: string[]): Set<string> {
    const key = storageKey + '.' + slug;
    const archive = new Set<string>();
    if (!readHistory(items, archive, key)) {
        for (const id of olderStoryIds ?? items.slice(2).map(storyKey)) archive.add(id);
        saveHistory(key, archive);
    }
    return archive;
}

type IsNew = (story: Story) => boolean;

function prepareCollection(slug: string, items: Story[]) {
    syncOpened(items);
    const archive = initialArchive(slug,items);
    const isNew = (s: Story) => !opened.has(storyKey(s)) && !archive.has(storyKey(s));
    // Only order on entry. A story stays in its original row while reading.
    items.sort((a,b) => Number(isNew(b)) - Number(isNew(a)));
    return isNew;
}

function progress(items: Story[], isNew: IsNew) {
    const viewed = items.filter(s => opened.has(storyKey(s))).length;
    const count = items.filter(isNew).length;
    const total = viewed ? `${viewed} of ${items.length} viewed` : storiesLabel(items.length);
    return count ? `${total} · <b>${count} new</b>` : total;
}

function markStory(button: HTMLElement, story: Story, isNew?: IsNew) {
    const viewed = opened.has(storyKey(story));
    const fresh = !!isNew?.(story);
    if (button.hasAttribute('data-viewed') === viewed && button.hasAttribute('data-new') === fresh) return;
    button.toggleAttribute('data-viewed', viewed);
    button.toggleAttribute('data-new', fresh);
    const status = select(button, '.am-state');
    status.innerHTML = viewed ? `<span class="am-viewed" role="img" aria-label="Viewed">${icon('check',15)}</span>`
        : fresh ? '<b>New</b>' : '';
}

function collection(stories: Story[], person: Contributor, filter: Filter) {
    const list = filterStories(stories, filter);
    const items = list.map((story, i) => `
        <button data-index="${i}">
            <span class="am-tile">${artwork(story)}<i>${icon(story.kind,14)}</i></span>
            <span class="am-caption"><strong>${escape(story.title)}</strong>
                <small>${meta(story)}</small>
            </span><span class="am-state"></span>
        </button>`).join('');
    const multiple = stories.some(s => s.kind !== stories[0]?.kind);
    return `<section class="am-shelf" data-format="${escape(filter)}">
        <div class="am-top">${portrait(person)}<div>
            <h2>${escape(person.name)}</h2>
            <p aria-live="polite"></p>
        </div><button class="am-circle" data-close aria-label="Close collection">${icon('close',22)}</button></div>
        ${multiple ? `<nav aria-label="Filter stories">${tabs(stories,filter)}</nav>` : ''}
        <div class="am-items">${items}</div>
        <a class="am-all" href="/stories" tabindex="0">All athlete media ${icon('right',16)}</a>
    </section>`;
}

type View = {
    owner: string;
    filter: Filter;
    storyId?: string;
    url?: string;
    scroll: number;
    featured?: boolean;
    direct?: boolean;
    openerId?: string;
    credit?: { path: string; offset: number; focusVisible: boolean };
};

// Reading controls can change faster than WebKit allows URL replacements.
// Copy the latest selection into the reader's entry when actually navigating.
function mediaState() {
    const entry = window.navigation?.currentEntry?.getState() as { mediaPage?: unknown } | undefined;
    return entry?.mediaPage ? { ...history.state, mediaPage: entry.mediaPage } : history.state;
}

// One history entry per layer. Moving between stories stays on that layer,
// so a trip to a panel guest's profile and Back restores the very same story.
function viewer(parent: HTMLElement, stories: Story[], profile?: {
    person: Contributor;
    catalog: Story[];
    isNew: IsNew;
    refresh: () => void;
}) {
    const person = profile?.person;
    const dialog = document.createElement('dialog');
    dialog.className = 'am-dialog';
    if (profile && stories.length <= 4) {
        dialog.classList.add('am-compact');
        dialog.style.setProperty('--am-rows', String(stories.length));
    }
    dialog.setAttribute('data-athlete-dialog','off');
    parent.append(dialog);
    const owner = person?.slug ?? 'media-page';
    let state: View | undefined;
    let pool = stories;
    let list: Story[] = [];
    let index = -1;
    let lastStory = '';
    let closing: FocusOptions | undefined;
    // Portrait scrolls the cover with the story. Landscape scrolls just the copy.
    function storyScroller(reader = select(dialog, '.am-reader')) {
        return reader.clientHeight ? reader : select(reader, '.am-copy');
    }
    function syncCollection() {
        const shelf = dialog.querySelector<HTMLElement>('.am-shelf');
        // Forward may reopen a story from a different filter than the mounted shelf.
        if (!shelf || !profile || shelf.dataset.format !== state?.filter) return;
        select(shelf,'.am-top p').innerHTML = progress(stories,profile.isNew);
        for (const row of shelf.querySelectorAll<HTMLElement>('.am-items button')) {
            markStory(row,list[Number(row.dataset.index)]!,profile.isNew);
        }
    }
    function close() {
        if (dialog.open) dialog.close();
        dialog.replaceChildren();
        state = undefined;
    }
    // A history traversal or reload can rebuild the page without its original focus.
    function restoreOpener(view: View) {
        const opener = list.findIndex(story => story.id === view.openerId);
        const selector = profile ? '.am-ring'
            : view.featured ? '.am-lead'
            : `.am-card[data-index="${opener >= 0 ? opener : index}"]`;
        const trigger = parent.querySelector<HTMLElement>(selector);
        trigger?.focus({ preventScroll: true });
    }
    // Back restores the old scroll offset after popstate. By close, native
    // focus has returned, but a rotation may have moved the card to a new row.
    dialog.addEventListener('close', () => {
        const trigger = document.activeElement;
        if (trigger?.matches('.am-card, .am-lead, .am-ring') && parent.contains(trigger))
            trigger.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
    });
    function render() {
        const returnFocus = closing;
        closing = undefined;
        const next: View | undefined = history.state?.mediaView;
        if (!next || next.owner !== owner) return close();
        state = next;
        list = filterStories(pool, next.filter);
        // Older history entries only have a URL. A stable ID survives link corrections.
        const { storyId, url } = next;
        index = list.findIndex(s => storyId
            ? s.id === storyId || s.formerIds?.includes(storyId)
            : s.url === url || (url && s.alternates?.includes(url)));
        const item = list[index];
        const wasOpen = dialog.open;
        if (item) {
            lastStory = item.url;
            remember(item,profile?.catalog ?? stories);
            if (!profile) parent.dispatchEvent(new Event('story-viewed'));
            profile?.refresh();
            syncCollection();
            // Keep the list mounted so returning does not reload images or lose a row.
            const shelf = dialog.querySelector<HTMLElement>('.am-shelf');
            if (shelf) shelf.hidden = true;
            dialog.querySelector('.am-detail')?.remove();
            dialog.insertAdjacentHTML('beforeend', detail(item,index,list));
            if (list.length > 1) {
                const reader = select(dialog, '.am-detail');
                const previous = reader.querySelector<HTMLElement>('[data-move="-1"]');
                const nextButton = reader.querySelector<HTMLElement>('[data-move="1"]');
                window.LwcTouch?.views(reader, {
                    items: () => [previous,reader,nextButton].filter((e): e is HTMLElement => !!e),
                    current: () => previous ? 1 : 0,
                    activate: button => button.click()
                });
            }
        } else if (profile) {
            dialog.querySelector('.am-detail')?.remove();
            const shelf = dialog.querySelector<HTMLElement>('.am-shelf');
            if (shelf?.dataset.format === next.filter) shelf.hidden = false;
            else dialog.innerHTML = collection(stories, profile.person, next.filter);
            syncCollection();
        } else return;
        const title = select(dialog, item ? '.am-detail h2' : '.am-shelf h2');
        title.id = item ? 'am-story-title' : 'am-dialog-title';
        dialog.setAttribute('aria-labelledby',title.id);
        if (!wasOpen) {
            if (!next.direct && (profile || next.credit)) restoreOpener(next);
            dialog.showModal();
        }
        let focus = select(dialog, item ? '.am-detail [data-close]' : '.am-shelf [data-close]');
        if (item && next.credit) {
            const { path, offset } = next.credit;
            const credit = [...dialog.querySelectorAll<HTMLAnchorElement>('.am-credits a')]
                .find(link => link.pathname === path);
            if (credit) {
                const panel = storyScroller();
                const rect = credit.getBoundingClientRect();
                const target = Math.max(6, Math.min(offset, panel.clientHeight - rect.height - 6));
                panel.scrollTop += rect.top - panel.getBoundingClientRect().top - target;
                credit.focus({ preventScroll: true, focusVisible: next.credit.focusVisible });
                return;
            }
        }
        if (!item) {
            const rows = select(dialog,'.am-items');
            rows.scrollTop = next.scroll;
            const previous = list.findIndex(s => s.url === lastStory);
            const row = rows.querySelector<HTMLElement>(`[data-index="${previous}"]`);
            if (row) {
                focus = row;
                const bounds = row.getBoundingClientRect();
                const viewport = rows.getBoundingClientRect();
                if (bounds.bottom <= viewport.top || bounds.top >= viewport.bottom)
                    row.scrollIntoView({ block: 'nearest' });
            } else if (wasOpen) focus = dialog.querySelector<HTMLElement>('[aria-pressed=true]') ?? focus;
        }
        focus.focus({ preventScroll: true, ...returnFocus });
    }
    const link = (story: Story) => '/stories#story/' + encodeURIComponent(story.id);
    let copyAttempt = 0;
    let copyTimer = 0;
    async function copyLink(button: HTMLElement, story: Story) {
        const attempt = ++copyAttempt;
        const focus = document.activeElement;
        const url = story.url;
        const feedback = select(dialog, '.am-feedback');
        try {
            await navigator.clipboard.writeText(url);
            if (copyAttempt !== attempt || !button.isConnected) return;
            window.clearTimeout(copyTimer);
            button.innerHTML = icon('check', 19);
            feedback.textContent = 'Link copied';
            copyTimer = window.setTimeout(() => {
                button.innerHTML = icon('link', 19);
                feedback.textContent = '';
            }, 1800);
        } catch {
            if (copyAttempt !== attempt || !button.isConnected || document.activeElement !== focus) return;
            window.clearTimeout(copyTimer);
            button.innerHTML = icon('link', 19);
            const input = document.createElement('input');
            input.readOnly = true;
            input.value = url;
            input.setAttribute('aria-label','Copy story link');
            feedback.replaceChildren(input);
            input.select();
            input.addEventListener('blur', () => input.remove(), { once: true });
        }
    }
    function navigate(view: View, replace = false) {
        const story = view.url && pool.find(s => s.url === view.url);
        const snapshot = { ...mediaState(), mediaView: story ? { ...view, storyId: story.id } : view };
        const href = !person && story && story.id ? link(story) : location.href;
        if (replace) history.replaceState(snapshot, '', href);
        else history.pushState(snapshot, '', href);
        render();
    }
    function open(item?: Story, filtered = stories, featured = false, replace = false) {
        pool = filtered;
        lastStory = '';
        const prior: View | undefined = replace ? history.state?.mediaView : undefined;
        const direct = replace && (prior?.direct ?? true);
        const view: View = { owner, filter: 'all', scroll: 0, featured, direct };
        if (item) {
            view.url = item.url;
            view.openerId = prior?.openerId ?? item.id;
            if (prior?.credit && prior.storyId === item.id) view.credit = prior.credit;
        }
        navigate(view, replace);
    }
    function move(by: number) {
        if (closing || !state || index < 0 || list.length < 2) return;
        const item = list[index + by];
        if (!item) return;
        const { credit, ...view } = state;
        navigate({ ...view, url: item.url }, true);
        const control = dialog.querySelector<HTMLElement>(`[data-move="${by}"]`);
        if (control) control.focus({preventScroll:true});
        else {
            // At the end of the list, Enter must not accidentally close the story.
            const title = select(dialog, '.am-detail h2');
            title.tabIndex = -1;
            title.focus({preventScroll:true});
        }
    }
    function exit(focusVisible: boolean) {
        if (closing) return;
        closing = { focusVisible };
        if (state?.direct) {
            history.replaceState({ ...mediaState(), mediaView: undefined }, '', '/stories');
            render();
            return;
        }
        history.back();
    }
    dialog.addEventListener('click', event => {
        event.stopPropagation();
        if (closing || !state || !(event.target instanceof Element)) return;
        const button = event.target.closest('button');
        if (event.target === dialog || button?.hasAttribute('data-close')) return exit(event.detail === 0);
        if (!button) {
            const link = event.target.closest<HTMLAnchorElement>('.am-credits a');
            if (!link || !followsProfile(event)) return;
            const offset = link.getBoundingClientRect().top - storyScroller().getBoundingClientRect().top;
            const credit = { path: link.pathname, offset, focusVisible: link.matches(':focus-visible') };
            history.replaceState({ ...mediaState(), mediaView: { ...state, credit } }, '');
            rememberProfile(link);
            return;
        }
        const { index: row, filter, move: step } = button.dataset;
        const currentStory = list[index];
        if (button.hasAttribute('data-copy') && currentStory) void copyLink(button, currentStory);
        else if (step) move(Number(step));
        else if (filter && filter !== state.filter) {
            lastStory = '';
            navigate({owner, filter: filter as Filter, scroll: 0}, true);
        } else if (row !== undefined) {
            const current = { ...state, scroll: select(dialog,'.am-items').scrollTop };
            history.replaceState({ ...mediaState(), mediaView: current }, '');
            navigate({ ...current, url: list[Number(row)]!.url });
        }
    });
    // Escape can be the first key after a click. Show the row we return to.
    dialog.addEventListener('cancel', e => { e.preventDefault(); exit(true); });
    dialog.addEventListener('focusin', e => {
        if (!(e.target instanceof HTMLElement)) return;
        const panel = e.target.closest<HTMLElement>('.am-items, .am-copy');
        if (!panel || panel === e.target) return;
        const reader = panel.closest<HTMLElement>('.am-reader');
        // Leave a partially visible row under the pointer until the click finishes.
        if (!reader && !e.target.matches(':focus-visible')) return;
        const resize = new ResizeObserver(() => {
            api.lwcKeepPanelFocusVisible?.(reader ? storyScroller(reader) : panel);
        });
        resize.observe(panel);
        resize.observe(e.target);
        if (reader) resize.observe(reader);
        e.target.addEventListener('blur', () => resize.disconnect(), { once: true });
    });
    dialog.addEventListener('keydown', e => {
        // The shared keyboard layer handles the scrollable story list.
        if (index < 0 && (e.key === 'Home' || e.key === 'End')) return;
        e.stopPropagation();
        if (e.key === 'Tab') {
            // Firefox can tab to a scrollable pane between controls. Let Tab continue
            // from there to the links and rows inside it.
            if (e.target instanceof Element && e.target.matches('.am-reader, .am-copy, .am-items')) return;
            return api.trapFocusWithin(dialog, e);
        }
        // Keep the cursor in the manual copy field when clipboard access is unavailable.
        if (e.target instanceof HTMLInputElement || e.altKey || e.ctrlKey || e.metaKey || index < 0) return;
        if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
            e.preventDefault();
            move(e.key === 'ArrowLeft' ? -1 : 1);
        } else if (!e.shiftKey && e.target instanceof HTMLElement && !e.target.closest('.am-reader') &&
            ['PageUp', 'PageDown', 'ArrowUp', 'ArrowDown', 'Home', 'End'].includes(e.key)) {
            // Fixed controls sit outside the scrollable story. Leave keys on
            // links inside the reader to the browser, including text selection.
            e.preventDefault();
            const panel = storyScroller();
            const distance = e.key.startsWith('Page') ? panel.clientHeight * .875
                : e.key.startsWith('Arrow') ? 40 : panel.scrollHeight;
            panel.scrollBy({ top: e.key.endsWith('Up') || e.key === 'Home' ? -distance : distance, behavior: 'instant' });
        }
    });
    dialog.addEventListener('error', onImageError, true);
    if (profile) {
        window.addEventListener('popstate',render);
        render();
    }
    return { open, close, sync: syncCollection, dispose() {
        window.removeEventListener('popstate',render);
        dialog.close();
        dialog.remove();
    }};
}

export function mountProfile(modal: HTMLElement, stories: Story[], slug: string) {
    const items = stories.filter(s => s.people.some(p => p.slug === slug));
    const person = items[0]?.people.find(p => p.slug === slug);
    if (!person) return;
    const isNew = prepareCollection(slug,items);
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'am-ring';
    button.setAttribute('aria-haspopup','dialog');
    select(modal,'#athlete-profile .portrait-wrapper').append(button);
    function refresh() {
        const n = items.filter(isNew).length;
        button.classList.toggle('am-caught', !n);
        const viewed = items.filter(s => opened.has(storyKey(s))).length;
        button.setAttribute('aria-label', `Open ${storiesLabel(items.length)}, ${viewed} viewed, ${n ? n + ' new' : 'no new stories'}`);
        const segments = Math.min(items.length, Math.max(2, n), 12);
        const arc = 360 / segments;
        const orbit = Array.from({length: Math.min(n, segments)}, (_, i) =>
            `<circle class="am-unread" cx="50" cy="50" r="49" pathLength="360" stroke-dasharray="${arc-6} ${360-arc+6}" transform="rotate(${-87+i*arc} 50 50)"/>`).join('');
        button.innerHTML = `<svg class="am-orbit" viewBox="0 0 100 100" aria-hidden="true">
            <circle class="am-target" cx="50" cy="50" r="49"/>
            <circle class="am-track" cx="50" cy="50" r="49"/>${orbit}
        </svg><span class="am-badge">${icon(viewed === items.length ? 'check' : 'watch',14)}<span>${items.length}<span class="am-noun"> ${items.length === 1 ? 'story' : 'stories'}</span></span></span>`;
    }
    refresh();
    const view = viewer(modal,items,{person, catalog: stories, isNew, refresh});
    button.onclick = () => view.open(items.length === 1 ? items[0] : undefined);
    function sync(event: Event) {
        if (!syncOpened(stories, event)) return;
        refresh();
        view.sync();
    }
    window.addEventListener('storage', sync);
    window.addEventListener('pageshow', sync);
    return () => {
        window.removeEventListener('storage', sync);
        window.removeEventListener('pageshow', sync);
        view.dispose();
        button.remove();
    };
}

const dayMs = 86_400_000;

// Freshness halves after four weeks. The Ultimate rank bonus halves at #11.
// Award the bonus once per story, with diminishing returns for repeat appearances
// by the same leading athlete in these results. Keep catalog order for exact ties.
function orderStories(items: Story[], today: number) {
    const appearances = new Map<string, number>();
    return items.map(story => {
        const days = story.date ? today - Date.parse(story.date) / dayMs : Infinity;
        const freshness = days >= 0 ? 28 / (28 + days) : 0;
        return { story, freshness };
    }).sort((a, b) => b.freshness - a.freshness).map(({ story, freshness }) => {
        const leader = story.people.reduce((a, b) => a.placement <= b.placement ? a : b);
        const count = (appearances.get(leader.slug) ?? 0) + 1;
        appearances.set(leader.slug, count);
        const bonus = 10 / (9 + leader.placement) / count;
        return { story, score: 4 * freshness + bonus };
    }).sort((a, b) => b.score - a.score).map(item => item.story);
}

function browse(root: HTMLElement, stories: Story[]) {
    const field = select<HTMLInputElement>(root,'.am-search input');
    const filters = select(root, '#am-filters');
    const refine = select(root, '#am-refine');
    const results = select(root, '#am-results');
    const status = select(root, '#am-status');
    const feature = document.createElement('section');
    feature.id = 'am-feature';
    feature.setAttribute('aria-label', 'Featured stories');
    const more = select(root, '.am-more');
    const clear = select(root, '[data-clear]');
    const directory = select<HTMLAnchorElement>(root, '#am-directory');
    const selection = select(root, '#am-selection');
    const picks = stories.filter(s => s.featured);
    const normalize = (text: string) => text.normalize('NFD').replace(/\p{Mark}/gu, '').toLowerCase();
    const text = new Map(stories.map(s => [s,normalize([s.title,s.source,s.format,s.summary,
        s.language && languages.of(s.language), ...s.people.map(p => p.name), ...(s.guests || [])].join(' '))]));
    const athletes = new Map<string, { person: Contributor; items: Story[] }>();
    for (const story of stories) for (const person of story.people) {
        if (!athletes.has(person.slug)) athletes.set(person.slug, { person, items: [] });
        athletes.get(person.slug)!.items.push(story);
    }
    const people = [...athletes.values()].sort((a,b) => a.person.name.localeCompare(b.person.name,'en'));
    const portraits = people.slice(0,3).map(({person}) => portrait(person)).join('');
    // Freeze the day for pagination and Back, even if the page stays open past midnight.
    const today = Math.floor(Date.now() / dayMs);
    const gallery = stories.filter(s => !s.featured);
    const view = viewer(document.body, stories);
    let section: string;
    let selected: { person: Contributor; items: Story[] } | undefined;
    let isNew: IsNew | undefined;
    let filter: Filter;
    let collection: Filter;
    let recent: boolean;
    let language: string;
    let limit: number;
    let featured: number;
    let matches: Story[] = [];

    field.disabled = false;
    directory.hidden = false;
    root.addEventListener('error', onImageError, true);
    function save() {
        const mediaPage = {
            section, filter, collection, recent, language, limit, featured, search: field.value, expanded: !refine.hidden
        };
        const entry = window.navigation?.currentEntry;
        if (entry) window.navigation.updateCurrentEntry({ state: { ...entry.getState() as object, mediaPage } });
        else history.replaceState({ ...history.state, mediaPage }, '');
    }
    function publicationDate(s: Story) {
        return s.date ? `<time datetime="${escape(s.date)}">${dateLabel.format(new Date(s.date))}</time>` : '';
    }
    function spotlight() {
        const item = picks[featured];
        if (!item) return;
        feature.innerHTML = `<button class="am-lead" data-feature>
                ${artwork(item,true)}
                <span class="am-state"></span>
                <span class="am-intro">
                    <span class="am-type">Featured ${publicationDate(item)}</span>
                    <strong>${escape(item.title)}</strong>
                    <span class="am-byline">${icon(item.kind,16)}${item.people.map(p => escape(p.name)).join(' · ')} · ${escape(item.source)}</span>
                </span>
            </button>
            <div class="am-turn"><span>${featured + 1} / ${picks.length}</span>${buttons(picks.length)}</div>`;
    }
    function card(s: Story, i: number, position: CardPosition = 'grid') {
        const lead = position === 'lead';
        const stacked = lead && (s.people.length > 1 || s.title.length > 32);
        const people = s.people.filter(p => p.slug !== selected?.person.slug).map(p => escape(p.name));
        const date = publicationDate(s);
        const lang = s.language && s.language !== 'en' ? `<span>${languages.of(s.language)}</span>` : '';
        const duration = s.duration ? escape(s.duration) : '';
        const art = cardArt(s, i, position);
        const action = s.kind === 'listen' ? 'Listen now' : `${labels[s.kind]} ${escape(s.format)}`;
        const medium = duration || escape(s.format.charAt(0).toUpperCase() + s.format.slice(1));
        return `<button class="am-card${lead ? ' am-cover' : ''}${stacked ? ' am-stacked' : ''}" data-index="${i}">
            <span class="am-tile">${art}<span class="am-state"></span></span>
            <span class="am-headline">
                <small>${escape(s.source)}${lead ? date + lang : ''}</small>
                <strong>${escape(s.title)}</strong>
                ${people.length ? `<span class="am-byline">${people.join(' · ')}</span>` : ''}
                ${lead && s.summary ? `<span class="am-deck">${escape(s.summary)}</span>` : ''}
                ${lead ? `<span class="am-action">${icon(s.kind,16)}<span>${action}</span>${duration ? `<span>${duration}</span>` : ''}</span>`
                    : `<span class="am-info"><span>${icon(s.kind,15)}<span class="visually-hidden">${labels[s.kind]}</span>${medium}</span>${date}${lang}</span>`}
            </span>
        </button>`;
    }
    function cardArt(s: Story, i: number, position: CardPosition) {
        // A nearby repeat can use the publication or waveform instead of the same photograph.
        if (position === 'grid') {
            const repeat = s.people.length === 1 &&
                matches.slice(Math.max(0, i - 4), i).some(other => other.people[0]?.slug === s.people[0]?.slug);
            if (repeat && s.kind === 'read' && !s.cover && !s.imprint)
                return `<span aria-hidden="true" class="am-art am-paper"><span>${escape(s.source)}</span></span>`;
            if (s.kind !== 'listen' || repeat) return artwork(s);
        }
        // Keep publisher graphics clear of the lead headline.
        const lead = position === 'lead';
        const photos = s.people.slice(0,3).map(p => portrait(p, lead ? 'large' : 'picture', lead));
        return `<span class="am-art">${photos.join('')}</span>`;
    }
    function syncViewed(event?: Event) {
        if (!syncOpened(stories, event)) return;
        for (const button of results.querySelectorAll<HTMLElement>('.am-card')) {
            const story = matches[Number(button.dataset.index)];
            if (story) markStory(button, story, isNew);
        }
        const pick = picks[featured];
        if (pick && feature.isConnected) markStory(select(feature, '.am-lead'), pick);
        if (selected && isNew && matches.length === selected.items.length)
            status.innerHTML = progress(selected.items, isNew);
    }
    function changeSection() {
        const listing = section === '#athletes';
        selected = section.startsWith('#athlete/') ? athletes.get(section.slice('#athlete/'.length).replaceAll('-','_')) : undefined;
        const person = selected?.person;
        isNew = selected ? prepareCollection(selected.person.slug, selected.items) : undefined;
        directory.href = listing ? '/stories' : '#athletes';
        directory.innerHTML = listing ? icon('left') + 'All stories'
            : `<span class="am-avatars">${portraits}</span>Athletes ${icon('right',16)}`;
        field.placeholder = listing ? 'Find an athlete' : person ? 'Search this collection' : 'Find an athlete or story';
        field.setAttribute('aria-label', field.placeholder);
        selection.hidden = !person;
        selection.innerHTML = person ? `${portrait(person,'picture')}<div><h2>${escape(person.name)}</h2>
            <a href="/athlete/${encodeURIComponent(person.slug.replaceAll('_','-'))}">View profile ${icon('right',15)}</a></div>
            <a href="/stories" class="am-circle" aria-label="Close collection">${icon('close')}</a>` : '';
        results.classList.toggle('am-people-list',listing);
        filters.hidden = listing;
        if (listing) return;
        const pool = selected?.items ?? stories;
        const options = [...new Set(pool.map(s => s.language).filter((s): s is string => !!s))]
            .map(code => ({ code, name: languages.of(code)! })).sort((a,b) => a.name.localeCompare(b.name));
        const extra: Filter[] = ['combat','by'];
        const choices = extra.filter(key => filterStories(pool,key).length);
        filters.innerHTML = tabs(pool,filter,true) +
            (pool.some(s => s.date) ? `<button data-recent title="Dated stories, newest first">${icon('clock',17)}${labels.recent}</button>` : '') +
            (choices.length || options.length ? `<button data-refine aria-label="More filters" aria-controls="am-refine">${icon('refine',18)}<span>Filters</span></button>` : '');
        refine.innerHTML = choices.map(key => `<button data-filter="${key}">${labels[key]}</button>`).join('') +
            (options.length ? `<select aria-label="Story language"><option value="">All languages</option>
                ${options.map(({code,name}) => `<option value="${escape(code)}">${escape(name)}</option>`).join('')}</select>` : '');
        const picker = refine.querySelector('select');
        if (picker) picker.value = language;
    }
    function update(advance = false) {
        const terms = normalize(field.value.trim()).split(/\s+/);
        const listing = section === '#athletes';
        const active = collection !== 'all' || !!language;
        const home = !section && !field.value.trim() && filter === 'all' && !active && !recent;
        clear.hidden = !field.value && (listing || (filter === 'all' && !active && !recent));
        if (listing) {
            const names = people.filter(({person}) => terms.every(t => normalize(person.name).includes(t)));
            results.innerHTML = names.map(({person,items}) => `<a href="#athlete/${encodeURIComponent(person.slug.replaceAll('_','-'))}">
                ${portrait(person,'picture')}<span><strong>${escape(person.name)}</strong><small>${storiesLabel(items.length)}</small></span>
                ${icon('right')}</a>`).join('');
            status.textContent = names.length ? `${names.length} ${names.length === 1 ? 'athlete' : 'athletes'}` : 'No athletes found.';
            more.hidden = true;
        } else {
            const pool = selected?.items ?? (home ? gallery : stories);
            matches = filterStories(filterStories(pool,filter),collection).filter(s =>
                (!language || s.language === language) && terms.every(t => text.get(s)!.includes(t)));
            if (recent) matches = filterStories(matches, 'recent');
            else if (!selected) matches = orderStories(matches, today);
            if (home) matches.push(...picks);
            for (const button of root.querySelectorAll<HTMLElement>('[data-filter]')) {
                button.setAttribute('aria-pressed', String(button.dataset.filter === (refine.contains(button) ? collection : filter)));
            }
            filters.querySelector('[data-recent]')?.setAttribute('aria-pressed', String(recent));
            const toggle = filters.querySelector('[data-refine]');
            toggle?.setAttribute('aria-expanded', String(!refine.hidden));
            toggle?.classList.toggle('am-active',active);
            status.textContent = storiesLabel(matches.length);
            const front = home && gallery.length >= 4;
            const start = advance ? limit - 12 : front ? 4 : 0;
            if (!advance) {
                results.innerHTML = front ? `<section class="am-front" aria-label="Top stories">
                    ${matches.slice(0,4).map((s,i) => card(s,i,i === 0 ? 'lead' : 'side')).join('')}
                </section>` : '';
            }
            results.insertAdjacentHTML('beforeend',matches.slice(start,limit).map((s,i) => card(s,start+i)).join(''));
            if (!matches.length) results.innerHTML = '<p class="am-empty">No stories found. Try another athlete or format.</p>';
            if (!advance && home && picks.length) {
                spotlight();
                const eighth = results.querySelector('[data-index="7"]');
                if (eighth) eighth.after(feature);
                else results.append(feature);
            }
            more.hidden = matches.length <= limit;
            if (advance) select(results, `[data-index="${start}"]`).focus();
            syncViewed();
        }
        save();
    }
    function restore() {
        const page = mediaState()?.mediaPage;
        const direct = location.hash.startsWith('#story/');
        const target = direct ? page?.section || '' : location.hash;
        const saved = page?.section === target ? page : undefined;
        // Back can change a search before Forward reopens a story in the same section.
        // Keep the original card for focus only when its collection is still current.
        const changed = saved && (saved.search !== field.value || saved.filter !== filter ||
            saved.collection !== collection || saved.recent !== recent || saved.language !== language || saved.limit !== limit ||
            saved.featured !== featured || saved.expanded !== !refine.hidden);
        if (section !== target || changed) {
            section = target;
            field.value = saved?.search ?? '';
            filter = saved?.filter ?? 'all';
            collection = saved?.collection === 'recent' ? 'all' : saved?.collection ?? 'all';
            recent = saved?.recent ?? (saved?.collection === 'recent');
            language = saved?.language ?? '';
            limit = saved?.limit ?? 12;
            featured = picks[saved?.featured] ? saved.featured : 0;
            refine.hidden = !saved?.expanded;
            changeSection();
            update();
        }
        const viewState: View | undefined = history.state?.mediaView;
        if (direct) {
            const id = location.hash.slice('#story/'.length);
            const item = stories.find(s => s.id === id || s.formerIds?.includes(id));
            if (item) {
                // Already shared links have only the fragment. Forward those to the
                // catalog source while preserving the reader on reload and Back/Forward.
                if (!viewState) {
                    remember(item, stories);
                    location.replace(item.url);
                    return;
                }
                // A title or featured pick can change between visits. Keep the
                // original results when possible, but always open a valid link.
                const pool = viewState?.featured ? picks : matches;
                const keep = viewState && !viewState.direct && pool.includes(item);
                return view.open(item, keep ? pool : stories, keep && viewState.featured, true);
            }
            status.textContent = 'Story unavailable. Browse the collection below.';
        }
        view.close();
    }
    window.addEventListener('popstate',restore);
    window.addEventListener('pageshow',syncViewed);
    window.addEventListener('storage',syncViewed);
    document.body.addEventListener('story-viewed',syncViewed);
    function restoreProfileLink() {
        const via = history.state?.storyVia;
        if (!via || history.state.mediaView) return;
        const link = selection.querySelector<HTMLAnchorElement>('a[href^="/athlete/"]');
        if (!link || link.pathname !== via.path) return;
        history.replaceState({ ...mediaState(), storyVia: undefined }, '');
        link.focus({ preventScroll: true, focusVisible: via.focusVisible });
    }
    restore();
    restoreProfileLink();
    window.addEventListener('pageshow', event => { if (event.persisted) restoreProfileLink(); });
    selection.addEventListener('click', event => {
        if (!(event.target instanceof Element) || !followsProfile(event)) return;
        const profile = event.target.closest<HTMLAnchorElement>('a[href^="/athlete/"]');
        if (!profile) return;
        const storyVia = { path: profile.pathname, focusVisible: profile.matches(':focus-visible') };
        history.replaceState({ ...mediaState(), storyVia }, '');
        rememberProfile(profile);
    });
    root.addEventListener('click', e => {
        if (!(e.target instanceof Element)) return;
        const link = e.target.closest<HTMLAnchorElement>('#am-directory, #am-selection a[href="/stories"], .am-people-list a');
        if (link && !e.ctrlKey && !e.metaKey && !e.shiftKey && !e.altKey) {
            e.preventDefault();
            if (selected && history.state?.fromDirectory) {
                history.back();
                return;
            }
            history.pushState({ fromDirectory: section === '#athletes' },'',link.href);
            restore();
            window.scrollTo(0,0);
            (selection.querySelector('a') ?? directory).focus({preventScroll:true});
            return;
        }
        const button = e.target.closest('button');
        if (!button) return;
        const data = button.dataset;
        if (button === clear) {
            field.value = '';
            filter = collection = 'all';
            recent = false;
            language = '';
            limit = 12;
            refine.hidden = true;
            const picker = refine.querySelector('select');
            if (picker) picker.value = '';
            update();
            field.focus({preventScroll:true});
        } else if (button.hasAttribute('data-recent')) {
            recent = !recent;
            limit = 12;
            update();
        } else if (data.filter) {
            if (refine.contains(button)) collection = data.filter === collection ? 'all' : data.filter as Filter;
            else filter = data.filter as Filter;
            limit = 12;
            update();
        } else if (button.hasAttribute('data-refine')) {
            refine.hidden = !refine.hidden;
            button.setAttribute('aria-expanded', String(!refine.hidden));
            save();
        } else if (button === more) {
            limit += 12;
            update(true);
        } else if (data.move) {
            featured = (featured + Number(data.move) + picks.length) % picks.length;
            spotlight();
            syncViewed();
            save();
            select(feature, `[data-move="${data.move}"]`).focus({preventScroll:true});
        } else if (data.index !== undefined) view.open(matches[Number(data.index)],matches);
        else if (button.hasAttribute('data-feature')) view.open(picks[featured],picks,true);
    });
    refine.onchange = e => {
        if (e.target instanceof HTMLSelectElement) {
            language = e.target.value;
            limit = 12;
            update();
        }
    };
    field.oninput = () => { limit = 12; update(); };
}

const page = document.getElementById('athlete-media');
if (page) {
    const status = select(page, '#am-status');
    let directory: Promise<Athlete[]> | undefined;
    const start = async (retry = false) => {
        if (status.querySelector('button:focus-visible')) {
            status.tabIndex = -1;
            status.addEventListener('blur', () => status.removeAttribute('tabindex'), { once: true });
            status.focus({ preventScroll: true });
        }
        status.textContent = 'Loading stories…';
        try {
            // If one request fails, the other can still be loading or already complete.
            const [records, roster] = await Promise.all([
                loadCatalog(page.dataset.catalog!, retry),
                directory ??= api.getSharedAthletes(retry).catch(error => {
                    directory = undefined;
                    throw error;
                })
            ]);
            // A failure rendering the combined results needs fresh data from both.
            catalog = directory = undefined;
            browse(page, creditStories(records, roster));
            if (document.activeElement === status) select(page, '#am-directory').focus();
        } catch (error) {
            console.warn('Athlete media unavailable',error);
            status.innerHTML = 'Stories unavailable. <button type="button">Retry</button>';
            const button = select(status, 'button');
            button.onclick = () => start(true);
            if (document.activeElement === status) button.focus();
        }
    };
    void start();
}
