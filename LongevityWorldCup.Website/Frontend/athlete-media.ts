type Kind = 'watch' | 'listen' | 'read';
type Role = 'by' | 'with' | 'about';
type Filter = Kind | 'all' | 'recent' | 'by' | 'combat';

interface RecordEntry {
    id: string;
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
    DisplayName?: string;
    ProfilePicThumb?: string;
    ProfilePicLeaderboardThumb?: string;
    ProfilePic?: string;
}

interface Contributor {
    name: string;
    slug: string;
    role: Role;
    picture: string;
    thumb: string;
    large: string;
}

type Story = RecordEntry & { people: Contributor[] };
type MediaWindow = Window & {
    getSharedAthletes(): Promise<Athlete[]>;
    fetchPublicJson(url: string): Promise<RecordEntry[]>;
};
const api = window as unknown as MediaWindow;
const formats: Filter[] = ['all', 'watch', 'listen', 'read'];
const labels: Record<Filter, string> = {
    all: 'All', watch: 'Watch', listen: 'Listen', read: 'Read',
    recent: 'Recent', by: 'By athletes', combat: 'Immortal Combat'
};
const dateLabel = new Intl.DateTimeFormat('en', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
const languages = new Intl.DisplayNames(['en'], { type: 'language' });
const storiesLabel = (n: number) => n === 1 ? '1 story' : `${n} stories`;
const escape = (s: string) => s.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
const external = (url: string) => `href="${escape(url)}" target="_blank" rel="noopener noreferrer"`;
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
        document.head.append(link);
    });
}

// Use current public names and portraits. A withdrawn profile cannot leave a
// broken profile link in a panel, even with an older cached catalog.
export async function loadStories(assets: DOMStringMap, roster: Athlete[]): Promise<Story[]> {
    if (assets.mediaStyle) stylesheet ??= loadStyle(assets.mediaStyle);
    catalog ??= api.fetchPublicJson(assets.catalog!).catch(error => {
        catalog = undefined;
        throw error;
    });
    const [records] = await Promise.all([catalog, stylesheet]);
    const bySlug = new Map(roster.map(a => [a.AthleteSlug, a]));
    const safe = (address: string) => URL.canParse(address) && new URL(address).protocol === 'https:';
    return records.filter(entry => safe(entry.url) && (!entry.full || safe(entry.full))).map(entry => {
        const people: Contributor[] = [];
        for (const [slug, role] of Object.entries(entry.credits)) {
            const athlete = bySlug.get(slug);
            if (!athlete) continue;
            const picture = athlete.ProfilePicLeaderboardThumb || athlete.ProfilePic || '';
            people.push({ slug, role, name: athlete.DisplayName?.trim() || athlete.Name,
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
    grid: '<rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="7" rx="1"/><rect x="3" y="14" width="7" height="7" rx="1"/><rect x="14" y="14" width="7" height="7" rx="1"/>',
    link: '<path d="m10 14 4-4m-5-2 3-3a5 5 0 1 1 7 7l-3 3M8 9l-3 3a5 5 0 0 0 7 7l3-3"/>',
    refine: '<path d="M3 7h5m4 0h9M3 17h9m4 0h5"/><circle cx="10" cy="7" r="2.5"/><circle cx="14" cy="17" r="2.5"/>',
    down: '<path d="m6 9 6 6 6-6"/>',
    cup: '<path d="M6 3h12v5c0 4-2.6 7-6 7s-6-3-6-7zM6 5H2a6 6 0 0 0 5 6m11-6h4a6 6 0 0 1-5 6m-5 4v6m-5 0h10"/>'
};
function icon(key: keyof typeof paths, size = 18) {
    return `<svg aria-hidden="true" viewBox="0 0 24 24" width="${size}" height="${size}" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linejoin="round" stroke-linecap="round">${paths[key]}</svg>`;
}

function portrait(who: Contributor, size: 'thumb' | 'picture' | 'large' = 'thumb') {
    const src = who[size];
    return `<span class="am-portrait" aria-hidden="true"><span>${escape(who.name[0] || '')}</span>${src ? `<img src="${escape(src)}" alt="" loading="lazy" decoding="async">` : ''}</span>`;
}

// Keep the initials visible if an old thumbnail disappears.
function onImageError(e: Event) {
    if (e.target instanceof HTMLImageElement && e.target.closest('.am-portrait, .am-thumbnail')) e.target.remove();
}

// Use the public thumbnail in a small video tile. The portrait or editorial
// cover underneath it also works when the publisher's CDN is unavailable.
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
    if (!large && story.kind === 'watch' && !story.cover) contents += videoThumbnail(story);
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
            `<a href="/athlete/${encodeURIComponent(person.slug.replaceAll('_', '-'))}">${portrait(person)}${escape(person.name)}</a>`);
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
        return n ? `<button type="button" data-filter="${filter}" aria-pressed="${filter === selected}">${labels[filter]}${page ? '' : ` <span>${n}</span>`}</button>` : '';
    }).join('');
}

const buttons = (length: number) => length > 1 ? `
    <button class="am-circle" data-move="-1" aria-label="Previous story">${icon('left',22)}</button>
    <button class="am-circle" data-move="1" aria-label="Next story">${icon('right',22)}</button>` : '';

function detail(story: Story, index: number, length: number, shelf: boolean, person?: Contributor) {
    return `<article class="am-detail">
        <div class="am-top">
            <button data-back>${icon(shelf ? 'grid' : 'left')}${shelf ? 'Collection' : person ? 'Profile' : 'All stories'}</button>
            <span aria-live="polite">${index + 1} / ${length}</span>
            ${story.id ? `<button data-copy class="am-circle" aria-label="Copy story link" title="Copy story link">${icon('link',19)}</button>` : ''}
            <button class="am-circle" data-close aria-label="Close">${icon('close',22)}</button>
        </div>
        <div class="am-feedback" role="status"></div>
        <div class="am-visual">${artwork(story,true)}</div>
        <div class="am-copy">
            <span class="am-type">${icon(story.kind,16)}${escape(story.format)}</span>
            <h2>${escape(story.title)}</h2>
            <p class="am-meta">${meta(story,true)}</p>
            ${story.summary ? `<p class="am-summary">${escape(story.summary)}</p>` : ''}
            <div class="am-people">${credits(story)}</div>
            <div class="am-actions">
                <a class="am-action" ${external(story.url)}>${icon(story.kind)}${action(story)}${icon('out',16)}</a>
                ${buttons(length)}
            </div>
            ${story.full ? `<a class="am-full" ${external(story.full)}>Watch the full conversation ${icon('out',15)}</a>` : ''}
        </div>
    </article>`;
}

// A new visitor gets two picks. From then on only additions are marked new.
// Dismiss the older back catalog per athlete. Only an actual open counts
// across profiles when several athletes appear in the same piece.
const opened = new Set<string>();
const storageKey = 'lwc.athlete-media.v1';
function readHistory() {
    try {
        const seen: unknown = JSON.parse(localStorage.getItem(storageKey) || '[]');
        if (Array.isArray(seen)) for (const url of seen) if (typeof url === 'string') opened.add(url);
    } catch { /* Browsing still works without local storage. */ }
}
function remember(story: Story, catalog: Story[]) {
    readHistory();
    opened.add(story.url);
    try {
        localStorage.setItem(storageKey, JSON.stringify([...opened]));
        // A shared interview can change several podium rings at once.
        for (const { slug } of story.people) {
            const items = catalog.filter(s => slug in s.credits);
            const archive = initialArchive(slug,items);
            const resolved = items.filter(s => opened.has(s.url) || archive.has(s.url)).length;
            localStorage.setItem(storageKey + '.resolved.' + slug, String(resolved));
        }
        window.dispatchEvent(new Event('athlete-story-progress'));
    } catch { /* Session only. */ }
}

function initialArchive(slug: string, items: Story[]): Set<string> {
    const key = storageKey + '.' + slug;
    const older = items.slice(2).map(s => s.url);
    try {
        const saved: unknown = JSON.parse(localStorage.getItem(key) || 'null');
        if (Array.isArray(saved)) return new Set(saved);
        localStorage.setItem(key, JSON.stringify(older));
    } catch { /* The ring still works for this visit. */ }
    return new Set(older);
}

function seen(story: Story) {
    return opened.has(story.url) ? ' data-viewed' : '';
}

function viewedMark() {
    return `<span class="am-viewed" role="img" aria-label="Viewed">${icon('check',15)}</span>`;
}

function collection(stories: Story[], person: Contributor, filter: Filter, isNew: (s: Story) => boolean) {
    const list = filterStories(stories, filter);
    const count = stories.filter(isNew).length;
    const items = list.map((story, i) => `
        <button data-index="${i}"${seen(story)}>
            <span class="am-tile">${artwork(story)}<i>${icon(story.kind,14)}</i></span>
            <span class="am-caption"><strong>${escape(story.title)}</strong>
                <small>${isNew(story) ? '<b>New</b>' : ''}${meta(story)}</small>
            </span>${opened.has(story.url) ? viewedMark() : icon('right')}
        </button>`).join('');
    return `<section class="am-shelf">
        <div class="am-top">${portrait(person)}<div>
            <h2>${escape(person.name)}</h2>
            <p>${storiesLabel(stories.length)} · ${count ? `<b>${count} new</b>` : 'Caught up'}</p>
        </div><button class="am-circle" data-close aria-label="Close collection">${icon('close',22)}</button></div>
        <nav aria-label="Filter stories">${tabs(stories,filter)}</nav>
        <div class="am-items">${items}</div>
        <a class="am-all" href="/stories">All athlete media ${icon('right',16)}</a>
    </section>`;
}

type View = { owner: string; filter: Filter; url?: string; scroll: number; featured?: boolean; direct?: boolean };

// One history entry per layer. Moving between stories stays on that layer,
// so a trip to a panel guest's profile and Back restores the very same story.
function viewer(parent: HTMLElement, stories: Story[], profile?: {
    person: Contributor;
    catalog: Story[];
    isNew: (s: Story) => boolean;
    refresh: () => void;
}) {
    const person = profile?.person;
    const dialog = document.createElement('dialog');
    dialog.className = 'am-dialog';
    dialog.setAttribute('data-athlete-dialog','off');
    dialog.setAttribute('aria-labelledby','am-dialog-title');
    parent.append(dialog);
    const owner = person?.slug ?? 'media-page';
    let state: View | undefined;
    let pool = stories;
    let list: Story[] = [];
    let index = -1;
    let lastStory = '';
    function render() {
        const next: View | undefined = history.state?.mediaView;
        if (!next || next.owner !== owner) {
            if (dialog.open) dialog.close();
            dialog.replaceChildren();
            state = undefined;
            return;
        }
        state = next;
        list = filterStories(pool, next.filter);
        index = list.findIndex(s => s.url === next.url);
        const item = list[index];
        const wasOpen = dialog.open;
        if (item) {
            lastStory = item.url;
            remember(item,profile?.catalog ?? stories);
            if (!profile) parent.dispatchEvent(new Event('story-viewed'));
            profile?.refresh();
            const collectionOpen = person ? stories.length > 1 : history.state?.mediaPage?.section?.startsWith('#athlete/');
            dialog.innerHTML = detail(item, index, list.length, collectionOpen, person);
            if (list.length > 1) {
                const reader = select(dialog, '.am-detail');
                window.LwcTouch?.views(reader, {
                    items: () => [select(reader, '[data-move="-1"]'), reader, select(reader, '[data-move="1"]')],
                    current: () => 1,
                    activate: button => button.click()
                });
            }
        } else if (profile) {
            dialog.innerHTML = collection(stories, profile.person, next.filter, profile.isNew);
        } else return;
        select(dialog, 'h2').id = 'am-dialog-title';
        if (!wasOpen) dialog.showModal();
        let focus = select(dialog, '[data-close]');
        if (!item) {
            const rows = select(dialog,'.am-items');
            rows.scrollTop = next.scroll;
            const previous = list.findIndex(s => s.url === lastStory);
            const row = rows.querySelector<HTMLElement>(`[data-index="${previous}"]`);
            if (row) {
                focus = row;
                row.scrollIntoView({ block: 'nearest' });
            } else if (wasOpen) focus = select(dialog,'[aria-pressed=true]');
        }
        focus.focus({preventScroll:true});
    }
    const link = (story: Story) => '/stories#story/' + encodeURIComponent(story.id);
    async function copyLink(button: HTMLElement, story: Story) {
        const url = new URL(link(story), location.origin).href;
        const feedback = select(dialog, '.am-feedback');
        try {
            await navigator.clipboard.writeText(url);
            button.innerHTML = icon('check', 19);
            feedback.textContent = 'Link copied';
            window.setTimeout(() => {
                button.innerHTML = icon('link', 19);
                feedback.textContent = '';
            }, 1800);
        } catch {
            if (!button.isConnected) return;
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
        const snapshot = { ...history.state, mediaView: view };
        const story = !person && view.url && pool.find(s => s.url === view.url);
        const href = story && story.id ? link(story) : location.href;
        if (replace) history.replaceState(snapshot, '', href);
        else history.pushState(snapshot, '', href);
        render();
    }
    function open(item?: Story, filtered = stories, featured = false, direct = false) {
        pool = filtered;
        lastStory = '';
        navigate({ owner, filter: 'all', scroll: 0, featured, direct, ...(item && { url: item.url }) }, direct);
    }
    function move(by: number) {
        if (!state || index < 0 || list.length < 2) return;
        const item = list[(index + by + list.length) % list.length]!;
        navigate({ ...state, url: item.url }, true);
        select(dialog, `[data-move="${by}"]`).focus({ preventScroll: true });
    }
    function exit(closeAll = true) {
        if (state?.direct) {
            history.replaceState({ ...history.state, mediaView: undefined }, '', '/stories');
            render();
            return;
        }
        history.go(closeAll && person && state?.url && stories.length > 1 ? -2 : -1);
    }
    dialog.addEventListener('click', event => {
        event.stopPropagation();
        if (!state || !(event.target instanceof Element)) return;
        const button = event.target.closest('button');
        if (event.target === dialog || button?.hasAttribute('data-close')) return exit();
        if (!button) return;
        const { index: row, filter, move: step } = button.dataset;
        const currentStory = list[index];
        if (button.hasAttribute('data-copy') && currentStory) void copyLink(button, currentStory);
        else if (button.hasAttribute('data-back')) exit(false);
        else if (step) move(Number(step));
        else if (filter) {
            lastStory = '';
            navigate({owner, filter: filter as Filter, scroll: 0}, true);
        } else if (row !== undefined) {
            const current = { ...state, scroll: select(dialog,'.am-items').scrollTop };
            history.replaceState({ ...history.state, mediaView: current }, '');
            navigate({ ...current, url: list[Number(row)]!.url });
        }
    });
    dialog.addEventListener('cancel', e => { e.preventDefault(); exit(false); });
    dialog.addEventListener('keydown', e => {
        e.stopPropagation();
        if (e.altKey || e.ctrlKey || e.metaKey || index < 0) return;
        if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
            e.preventDefault();
            move(e.key === 'ArrowLeft' ? -1 : 1);
        }
    });
    dialog.addEventListener('error', onImageError, true);
    if (profile) {
        window.addEventListener('popstate',render);
        render();
    }
    return { open, restore(items: Story[]) {
        pool = items;
        render();
    }, sync() {
        if (!state || !dialog.open || state.url) return;
        const current = dialog.querySelector<HTMLElement>('.am-items')?.scrollTop ?? 0;
        navigate({ ...state, scroll: current }, true);
    }, dispose() {
        window.removeEventListener('popstate',render);
        dialog.close();
        dialog.remove();
    }};
}

export function mountProfile(modal: HTMLElement, stories: Story[], slug: string) {
    const items = stories.filter(s => s.people.some(p => p.slug === slug));
    const person = items[0]?.people.find(p => p.slug === slug);
    if (!person) return;
    readHistory();
    const archive = initialArchive(slug,items);
    const isNew = (s: Story) => !opened.has(s.url) && !archive.has(s.url);
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'am-ring';
    button.setAttribute('aria-haspopup','dialog');
    select(modal,'#athlete-profile .portrait-wrapper').append(button);
    function refresh() {
        const n = items.filter(isNew).length;
        button.classList.toggle('am-caught', !n);
        button.setAttribute('aria-label', `Open ${storiesLabel(items.length)}, ${n ? n + ' new' : 'caught up'}`);
        const segments = Math.min(items.length, Math.max(2, n), 12);
        const arc = 360 / segments;
        const orbit = Array.from({length: Math.min(n, segments)}, (_, i) =>
            `<circle class="am-unread" cx="50" cy="50" r="49" pathLength="360" stroke-dasharray="${arc-6} ${360-arc+6}" transform="rotate(${-87+i*arc} 50 50)"/>`).join('');
        button.innerHTML = `<svg class="am-orbit" viewBox="0 0 100 100" aria-hidden="true">
            <circle class="am-target" cx="50" cy="50" r="49"/>
            <circle class="am-track" cx="50" cy="50" r="49"/>${orbit}
        </svg><span class="am-badge">${icon(n ? 'watch' : 'check',14)}<span>${items.length}<span class="am-noun"> ${items.length === 1 ? 'story' : 'stories'}</span></span></span>`;
    }
    refresh();
    // Surface newly imported stories without reordering the collection while reading it.
    items.sort((a, b) => Number(isNew(b)) - Number(isNew(a)));
    const view = viewer(modal,items,{person, catalog: stories, isNew, refresh});
    button.onclick = () => view.open(items.length === 1 ? items[0] : undefined);
    function sync(event: Event) {
        if (event instanceof StorageEvent && event.key !== storageKey) return;
        readHistory();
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

function browse(root: HTMLElement, stories: Story[]) {
    const field = select<HTMLInputElement>(root,'.am-search input');
    const filters = select(root, '#am-filters');
    const refine = select(root, '#am-refine');
    const results = select(root, '#am-results');
    const status = select(root, '#am-status');
    const feature = select(root, '#am-feature');
    const more = select(root, '.am-more');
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
    const gallery = [...stories.filter(s => !s.featured), ...picks];
    const view = viewer(document.body, stories);
    let section: string;
    let selected: { person: Contributor; items: Story[] } | undefined;
    let filter: Filter;
    let collection: Filter;
    let language: string;
    let limit: number;
    let featured: number;
    let matches: Story[] = [];

    field.disabled = false;
    directory.hidden = false;
    root.addEventListener('error', onImageError, true);
    const save = () => history.replaceState({ ...history.state, mediaPage: {
        section, filter, collection, language, limit, featured, search: field.value, expanded: !refine.hidden
    } }, '');
    function spotlight() {
        const item = picks[featured];
        if (!item) return;
        feature.innerHTML = `<button class="am-lead" data-feature>
                ${artwork(item,true)}
                <span class="am-intro">
                    <span class="am-type">${icon(item.kind,15)}${escape(item.source)}</span>
                    <strong>${escape(item.title)}</strong>
                    <span class="am-byline">${item.people.map(p => escape(p.name)).join(' · ')}</span>
                    <span class="am-action">${icon(item.kind,16)}${item.kind === 'listen' ? 'Listen now' : labels[item.kind] + ' ' + escape(item.format)}</span>
                </span>
            </button>
            <div class="am-turn"><span>${featured + 1} / ${picks.length}</span>${buttons(picks.length)}</div>`;
    }
    function byline(s: Story) {
        const slug = selected?.person.slug;
        if (!slug) return s.people.map(p => escape(p.name)).join(' · ');
        const others = s.people.filter(p => p.slug !== slug).map(p => p.name);
        const details = [s.language && languages.of(s.language), s.date && dateLabel.format(new Date(s.date))];
        return (others.length ? others : details).filter(Boolean).map(t => escape(String(t))).join(' · ');
    }
    const card = (s: Story, i: number) => `<button class="am-card" data-index="${i}">
        <span class="am-tile">${artwork(s)}<i>${icon(s.kind,17)}${s.duration ? escape(s.duration) : ''}</i></span>
        <small>${escape(s.source)} · ${escape(s.format)}</small>
        <strong>${escape(s.title)}</strong>
        <span>${byline(s)}</span>
    </button>`;
    function syncViewed() {
        readHistory();
        for (const button of results.querySelectorAll<HTMLElement>('.am-card')) {
            const story = matches[Number(button.dataset.index)];
            if (story && opened.has(story.url) && !button.hasAttribute('data-viewed')) {
                button.setAttribute('data-viewed','');
                select(button,'.am-tile').insertAdjacentHTML('beforeend', viewedMark());
            }
        }
        const pick = picks[featured];
        feature.toggleAttribute('data-viewed', !!pick && opened.has(pick.url));
    }
    function changeSection() {
        const listing = section === '#athletes';
        selected = section.startsWith('#athlete/') ? athletes.get(section.slice('#athlete/'.length).replaceAll('-','_')) : undefined;
        const person = selected?.person;
        directory.href = listing ? '/stories' : '#athletes';
        directory.innerHTML = listing ? icon('left') + 'All stories'
            : `<span class="am-avatars">${portraits}</span>Athletes ${icon('right',16)}`;
        field.placeholder = listing ? 'Find an athlete' : person ? 'Search this collection' : 'Find an athlete or story';
        field.setAttribute('aria-label', field.placeholder);
        selection.hidden = !person;
        selection.innerHTML = person ? `${portrait(person,'picture')}<div><h2>${escape(person.name)}</h2>
            <a href="/athlete/${encodeURIComponent(person.slug.replaceAll('_','-'))}">View profile ${icon('right',15)}</a></div>
            <a href="/stories" class="am-circle" aria-label="All stories">${icon('close')}</a>` : '';
        results.classList.toggle('am-people-list',listing);
        filters.hidden = listing;
        if (listing) return;
        const pool = selected?.items ?? stories;
        const options = [...new Set(pool.map(s => s.language).filter((s): s is string => !!s))]
            .map(code => ({ code, name: languages.of(code)! })).sort((a,b) => a.name.localeCompare(b.name));
        const extra: Filter[] = ['recent','combat','by'];
        const choices = extra.filter(key => filterStories(pool,key).length);
        filters.innerHTML = tabs(pool,filter,true) + (choices.length || options.length ? `<button data-refine aria-label="More filters" aria-controls="am-refine">${icon('refine',18)}</button>` : '');
        refine.innerHTML = choices.map(key => `<button data-filter="${key}">${labels[key]}</button>`).join('') +
            (options.length ? `<select aria-label="Story language"><option value="">All languages</option>
                ${options.map(({code,name}) => `<option value="${escape(code)}">${escape(name)}</option>`).join('')}</select>` : '');
        const picker = refine.querySelector('select');
        if (picker) picker.value = language;
        spotlight();
    }
    function update(advance = false) {
        const terms = normalize(field.value.trim()).split(/\s+/);
        const listing = section === '#athletes';
        const active = collection !== 'all' || !!language;
        const home = !section && !field.value.trim() && filter === 'all' && !active;
        feature.hidden = !home || !picks.length;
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
            for (const button of root.querySelectorAll<HTMLElement>('[data-filter]')) {
                button.setAttribute('aria-pressed', String(button.dataset.filter === (refine.contains(button) ? collection : filter)));
            }
            const toggle = filters.querySelector('[data-refine]');
            toggle?.setAttribute('aria-expanded', String(!refine.hidden));
            toggle?.classList.toggle('am-active',active);
            status.textContent = matches.length ? storiesLabel(matches.length) : 'No stories found. Try another athlete or format.';
            const start = advance ? limit - 12 : 0;
            if (!advance) results.replaceChildren();
            results.insertAdjacentHTML('beforeend',matches.slice(start,limit).map((s,i) => card(s,start+i)).join(''));
            more.hidden = matches.length <= limit;
            if (advance) select(results, `[data-index="${start}"]`).focus();
            syncViewed();
        }
        save();
    }
    function restore() {
        const page = history.state?.mediaPage;
        const direct = location.hash.startsWith('#story/');
        const target = direct ? page?.section || '' : location.hash;
        // Keep the original card in the DOM so closing the viewer restores focus.
        if (section !== target) {
            section = target;
            const saved = page?.section === target ? page : undefined;
            field.value = saved?.search ?? '';
            filter = saved?.filter ?? 'all';
            collection = saved?.collection ?? 'all';
            language = saved?.language ?? '';
            limit = saved?.limit ?? 12;
            featured = picks[saved?.featured] ? saved.featured : 0;
            refine.hidden = !saved?.expanded;
            changeSection();
            update();
        }
        const viewState: View | undefined = history.state?.mediaView;
        if (direct && !viewState) {
            const item = stories.find(s => s.id === location.hash.slice('#story/'.length));
            if (item) return view.open(item,stories,false,true);
            status.textContent = 'Story unavailable. Browse the collection below.';
        }
        view.restore(viewState?.direct ? stories : viewState?.featured ? picks : matches);
    }
    window.addEventListener('popstate',restore);
    window.addEventListener('pageshow',syncViewed);
    window.addEventListener('storage',syncViewed);
    document.body.addEventListener('story-viewed',syncViewed);
    restore();
    root.addEventListener('click', e => {
        if (!(e.target instanceof Element)) return;
        const link = e.target.closest<HTMLAnchorElement>('#am-directory, #am-selection a[href="/stories"], .am-people-list a');
        if (link && !e.ctrlKey && !e.metaKey && !e.shiftKey && !e.altKey) {
            e.preventDefault();
            history.pushState({},'',link.href);
            restore();
            window.scrollTo(0,0);
            (selection.querySelector('a') ?? directory).focus({preventScroll:true});
            return;
        }
        const button = e.target.closest('button');
        if (!button) return;
        const data = button.dataset;
        if (data.filter) {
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
    const start = async () => {
        const status = select(page, '#am-status');
        status.textContent = 'Loading stories…';
        try {
            browse(page, await loadStories(page.dataset, await api.getSharedAthletes()));
        } catch (error) {
            console.warn('Athlete media unavailable',error);
            status.innerHTML = 'Stories unavailable. <button type="button">Retry</button>';
            select(status,'button').onclick = start;
        }
    };
    void start();
}
