type Kind = 'watch' | 'listen' | 'read';
type Role = 'by' | 'with' | 'about';
type Filter = Kind | 'all' | 'recent' | 'by' | 'combat';

interface RecordEntry {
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
    if (e.target instanceof HTMLImageElement && e.target.closest('.am-portrait')) e.target.remove();
}

function artwork(story: Story, large = false) {
    let contents = '';
    if (story.cover === 'cup') contents = `${icon('cup', 30)}${story.rank ? ' #' + story.rank : ''}`;
    else if (story.kind === 'listen') contents = '<span class="am-wave"></span>';
    else if (story.imprint) {
        const color = story.imprint.charCodeAt(0) % 5;
        contents = `<span class="am-imprint am-color-${color}">${escape(story.imprint)}</span>`;
    } else if (!story.cover) {
        contents = story.people.slice(0, 3).map(person => portrait(person, large ? 'large' : 'picture')).join('');
    }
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
    const options: Filter[] = page ? [...formats, 'recent', 'combat', 'by'] : formats;
    return options.map(filter => {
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
            <span>${index + 1} / ${length}</span>
            <button class="am-circle" data-close aria-label="Close">${icon('close',22)}</button>
        </div>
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
function remember(story: Story) {
    readHistory();
    opened.add(story.url);
    try { localStorage.setItem(storageKey, JSON.stringify([...opened])); } catch { /* Session only. */ }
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

function collection(stories: Story[], person: Contributor, filter: Filter, isNew: (s: Story) => boolean) {
    const list = filterStories(stories, filter);
    const count = stories.filter(isNew).length;
    const items = list.map((story, i) => `
        <button data-index="${i}">
            <span class="am-tile">${artwork(story)}<i>${icon(story.kind,14)}</i></span>
            <span class="am-caption"><strong>${escape(story.title)}</strong>
                <small>${isNew(story) ? '<b>New</b>' : ''}${meta(story)}</small>
            </span>${icon('right')}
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

type View = { owner: string; filter: Filter; url?: string; scroll: number; featured?: boolean };

// One history entry per layer. Moving between stories stays on that layer,
// so a trip to a panel guest's profile and Back restores the very same story.
function viewer(parent: HTMLElement, stories: Story[], profile?: {
    person: Contributor;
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
            remember(item);
            profile?.refresh();
            dialog.innerHTML = detail(item, index, list.length, !!person && stories.length > 1, person);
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
    function navigate(view: View, replace = false) {
        const snapshot = { ...history.state, mediaView: view };
        if (replace) history.replaceState(snapshot, '');
        else history.pushState(snapshot, '');
        render();
    }
    function open(item?: Story, filtered = stories, featured = false) {
        pool = filtered;
        lastStory = '';
        navigate({ owner, filter: 'all', scroll: 0, featured, ...(item && { url: item.url }) });
    }
    function move(by: number) {
        if (!state || index < 0 || list.length < 2) return;
        const item = list[(index + by + list.length) % list.length]!;
        navigate({ ...state, url: item.url }, true);
        select(dialog, `[data-move="${by}"]`).focus({ preventScroll: true });
    }
    function exit() {
        history.go(person && state?.url && stories.length > 1 ? -2 : -1);
    }
    dialog.addEventListener('click', event => {
        event.stopPropagation();
        if (!state || !(event.target instanceof Element)) return;
        const button = event.target.closest('button');
        if (event.target === dialog || button?.hasAttribute('data-close')) return exit();
        if (!button) return;
        const { index: row, filter, move: step } = button.dataset;
        if (button.hasAttribute('data-back')) history.back();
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
    dialog.addEventListener('cancel', e => { e.preventDefault(); history.back(); });
    dialog.addEventListener('keydown', e => {
        e.stopPropagation();
        if (e.altKey || e.ctrlKey || e.metaKey || index < 0) return;
        if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
            e.preventDefault();
            move(e.key === 'ArrowLeft' ? -1 : 1);
        }
    });
    dialog.addEventListener('error', onImageError, true);
    window.addEventListener('popstate',render);
    render();
    return { open, dispose() {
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
        button.innerHTML = `<svg class="am-orbit" viewBox="0 0 100 100" aria-hidden="true"><circle cx="50" cy="50" r="49" pathLength="360"/></svg><span class="am-badge">${icon(n ? 'watch' : 'check',14)}<span>${items.length}<span class="am-noun"> ${items.length === 1 ? 'story' : 'stories'}</span></span></span>`;
    }
    refresh();
    // Surface newly imported stories without reordering the collection while reading it.
    items.sort((a, b) => Number(isNew(b)) - Number(isNew(a)));
    const view = viewer(modal,items,{person, isNew, refresh});
    button.onclick = () => view.open(items.length === 1 ? items[0] : undefined);
    return () => { view.dispose(); button.remove(); };
}

function browse(root: HTMLElement, stories: Story[]) {
    const field = select<HTMLInputElement>(root,'input');
    const filters = select(root, '#am-filters');
    const results = select(root, '#am-results');
    const status = select(root, '#am-status');
    const feature = select(root, '#am-feature');
    const more = select(root, '.am-more');
    const picks = stories.filter(s => s.featured);
    const normalize = (text: string) => text.normalize('NFD').replace(/\p{Mark}/gu, '').toLowerCase();
    const text = new Map(stories.map(s => [s,normalize([s.title,s.source,s.format,s.summary,
        ...s.people.map(p => p.name), ...(s.guests || [])].join(' '))]));
    let filter: Filter = history.state?.mediaFilter || 'all';
    let limit: number = history.state?.mediaLimit || 12;
    let featured: number = history.state?.mediaFeature || 0;
    let matches: Story[] = [];
    // Keep featured artwork out of the first row of the gallery.
    const gallery = [...stories.filter(s => !s.featured), ...picks];
    field.value = history.state?.mediaSearch || '';
    field.disabled = false;
    root.addEventListener('error', onImageError, true);
    const save = () => history.replaceState({ ...history.state, mediaFilter: filter, mediaSearch: field.value,
        mediaLimit: limit, mediaFeature: featured }, '');
    function spotlight() {
        const item = picks[featured] ?? picks[0];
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
    const card = (s: Story, i: number) => `<button class="am-card" data-index="${i}">
        <span class="am-tile">${artwork(s)}<i>${icon(s.kind,17)}${s.duration ? escape(s.duration) : ''}</i></span>
        <small>${escape(s.source)} · ${escape(s.format)}</small>
        <strong>${escape(s.title)}</strong>
        <span>${s.people.map(p => escape(p.name)).join(' · ')}</span>
    </button>`;
    function update(advance = false) {
        const terms = normalize(field.value.trim()).split(/\s+/);
        matches = filterStories(filter === 'all' && !field.value.trim() ? gallery : stories,filter).filter(story => terms.every(t => text.get(story)!.includes(t)));
        feature.hidden = !!field.value.trim() || filter !== 'all' || !picks.length;
        filters.innerHTML = tabs(stories,filter,true);
        status.textContent = matches.length ? storiesLabel(matches.length) : 'No stories found. Try another athlete or format.';
        const start = advance ? limit - 12 : 0;
        if (!advance) results.replaceChildren();
        results.insertAdjacentHTML('beforeend',matches.slice(start,limit).map((s,i) => card(s,start+i)).join(''));
        more.hidden = matches.length <= limit;
        if (advance) select(results, `[data-index="${start}"]`).focus();
        save();
    }
    spotlight();
    update();
    const view = viewer(document.body, history.state?.mediaView?.featured ? picks : matches);
    root.addEventListener('click', e => {
        if (!(e.target instanceof Element)) return;
        const button = e.target.closest('button');
        if (!button) return;
        const data = button.dataset;
        if (data.filter) {
            filter = data.filter as Filter;
            limit = 12;
            update();
            select(filters,'[aria-pressed=true]').focus({preventScroll:true});
        } else if (button === more) {
            limit += 12;
            update(true);
        } else if (data.move) {
            featured = (featured + Number(data.move) + picks.length) % picks.length;
            spotlight();
            save();
            select(feature, `[data-move="${data.move}"]`).focus({preventScroll:true});
        } else if (data.index !== undefined) view.open(matches[Number(data.index)],matches);
        else if (button.hasAttribute('data-feature')) view.open(picks[featured],picks,true);
    });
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
