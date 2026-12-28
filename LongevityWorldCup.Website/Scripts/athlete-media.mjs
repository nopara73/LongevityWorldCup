// Run from the website with Node 24. The checked-in catalog is also the
// editorial source. Never overwrite a title or infer an athlete from a name.
import { readFileSync, readdirSync, renameSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';

const { values } = parseArgs({ options: {
    refresh: { type: 'boolean' }, links: { type: 'boolean' },
    candidates: { type: 'boolean' }, add: { type: 'string' }, 'week-ending': { type: 'string' }
}});
const web = fileURLToPath(new URL('../wwwroot/', import.meta.url));
const path = join(web, 'assets/athlete-media.json');
const index = join(web, '../../LongevityWorldCup.Documentation/AgentKnowledgeBase/youtube/nopara73_adam_ficsor_youtube_videos.md');
const json = file => JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
const published = json(path);
const ids = new Set();
const needsIds = published.some(entry => !entry.id);
const validDate = date => /^\d{4}-\d{2}-\d{2}$/.test(date) && Number.isFinite(Date.parse(date))
    && new Date(date).toISOString().slice(0, 10) === date;
const end = values['week-ending'];
if (end !== undefined && (!validDate(end) || !values.add)) throw Error('Use --week-ending YYYY-MM-DD with --add.');
const begin = end && new Date(Date.parse(end) - 6 * 86400000).toISOString().slice(0, 10);
const roster = new Map();
for (const folder of readdirSync(join(web,'athletes'), { withFileTypes:true })) {
    if (folder.isDirectory()) roster.set(folder.name, json(join(folder.parentPath, folder.name, 'athlete.json')));
}

// Group short, shared and watch URLs without merging two separate podcast
// episodes in one feed or two different comments in the same discussion.
function identity(address) {
    const url = new URL(address);
    if (url.protocol !== 'https:' || url.username || url.password || /\s/.test(address)) throw Error('Invalid source ' + address);
    const host = url.hostname.replace(/^(www|m)\./,'');
    if (host === 'longevityworldcup.com' && /^\/stories\/*$/i.test(url.pathname))
        throw Error('Use the direct publication URL instead of the Athlete media page: ' + address);
    const id = host === 'youtu.be' ? url.pathname.slice(1)
        : host === 'youtube.com' && (url.searchParams.get('v') || url.pathname.match(/^\/(?:shorts|live|embed)\/([^/]+)/)?.[1]);
    if (host === 'youtu.be' || host === 'youtube.com') {
        if (!id || !/^[\w-]{11}$/.test(id)) throw Error('Invalid video ID ' + address);
        return 'video:' + id;
    }
    if (host === 'podcasts.apple.com' && url.searchParams.has('i')) return 'audio:' + url.searchParams.get('i');
    for (const key of [...url.searchParams.keys()]) if (/^utm_|^fbclid$/.test(key)) url.searchParams.delete(key);
    url.searchParams.sort();
    return url.href.replace(/\/$/, '');
}

// Interview excerpts often use ordinary watch URLs. Exclude reviewed cuts
// from suggestions and imports even if the link or label changes.
const excerpts = new Set([
    '6xiTjcZRBls', 'gvVLKL_qhbw', 'XhjWu09ZW7Y', '4B5JmJKdB6M', '8dpvnvmMfow', 'vsWo2rrGRuU',
    'OLIkXQw-8L8', 'EaA_P5DxpTg', '6fn2MwtBOCQ', 'Hf7FsSrKbi0', 'ywJiUjbYt5s', 'wjAoTnDDmLE',
    'RL6VMXHyKiU', 'iLzZ9ga9yKM', 'q1G_DhbTuqY', 'EMWeD0n5Bdc', '9sPBJcUr298', 'cjX03rw1Nls',
    'JB7LRekMR9I', 'yJQbRngwmlU', 'RIqKyufxGlY', '1FUQ3xQMbcU', '455z9vraSGA', 'cK2UxpYLqTc',
    '-YiUOZtaEvE', 'YC1Fegkx7R4', '-0Fnphth7wQ'
].map(id => 'video:' + id));

const videos = new Map();
for (const [,title,url] of readFileSync(index,'utf8').matchAll(/^- (.+) - (https:\/\/\S+)\s*$/gm)) {
    videos.set(identity(url), { title,url });
}
if (!videos.size) throw Error('No videos found. Check the format of the YouTube index.');
const known = new Map();
const source = [...published];
function register(entry, importing = false) {
    const text = s => typeof s === 'string' && s.trim();
    if (![entry.title,entry.source,entry.format].every(text) || !['watch','read','listen'].includes(entry.kind)
        || !Object.keys(entry.credits ?? {}).length) throw Error('Incomplete story ' + entry.url);
    if (entry.kind === 'watch' && /\b(?:clips?|excerpts?|teasers?|highlights?)\b|^(?:youtube )?shorts?$/i.test(entry.format.trim())) {
        throw Error('Use the full recording instead of a short excerpt ' + entry.url);
    }
    for (const key of ['language', 'date', 'duration', 'summary', 'imprint', 'full', 'cover']) {
        if (key in entry && !text(entry[key])) throw Error('Invalid ' + key + ' on ' + entry.url);
    }
    if ('rank' in entry && (!Number.isInteger(entry.rank) || entry.rank < 1)) throw Error('Invalid placement on ' + entry.url);
    if ('featured' in entry && typeof entry.featured !== 'boolean') throw Error('Invalid featured flag on ' + entry.url);
    if (entry.date && !validDate(entry.date)) throw Error('Invalid date ' + entry.date);
    if (entry.language) new Intl.DisplayNames(['en'], {type:'language'}).of(entry.language);
    if (entry.guests && !entry.guests.every(text)) throw Error('Invalid guest on ' + entry.url);
    if (entry.cover && !['run','mic','cup'].includes(entry.cover)) throw Error('Unknown artwork ' + entry.cover);
    for (const [slug,role] of Object.entries(entry.credits)) {
        if (!roster.has(slug) || !['by','with','about'].includes(role)) throw Error('Unknown credit ' + slug + ' on ' + entry.url);
    }
    if (importing) {
        const existing = known.get(identity(entry.url));
        if (existing) {
            for (const [slug,role] of Object.entries(entry.credits)) {
                if (existing.credits[slug] !== role) throw Error('Conflicting credit on ' + entry.url);
            }
            return false;
        }
    }
    if (importing && end && (!entry.date || entry.date < begin || entry.date > end)) {
        throw Error(`Outside ${begin} through ${end} or undated: ${entry.url}`);
    }
    // Public story links must survive a title edit, a source redirect or a reordered catalog.
    entry.id ??= entry.title.normalize('NFKD').replace(/\p{Mark}/gu, '').toLowerCase()
        .replace(/['’]/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
    if ('formerIds' in entry && !Array.isArray(entry.formerIds)) throw Error('Invalid former IDs on ' + entry.url);
    for (const id of [entry.id, ...(entry.formerIds ?? [])]) {
        if (typeof id !== 'string' || !/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(id) || ids.has(id)) {
            throw Error('Choose a distinct story ID for ' + entry.url);
        }
        ids.add(id);
    }
    for (const url of [entry.url, ...(entry.alternates || [])]) {
        const key = identity(url);
        if (excerpts.has(key)) throw Error('This excerpt is already covered by the full recording ' + url);
        if (known.has(key)) throw Error('Duplicate publication ' + url);
        known.set(key,entry);
    }
    return true;
}
for (const entry of source) register(entry);
if (values.add) {
    for (const entry of json(values.add)) {
        if (register(entry, true)) source.push(entry);
    }
}

const upgrades = new Set();
for (const entry of source) {
    if (!('proUpgradeFor' in entry)) continue;
    if (!Array.isArray(entry.proUpgradeFor) || entry.source !== 'Immortal Combat' || entry.format !== 'interview'
        || entry.proUpgradeFor.some(slug => entry.credits[slug] !== 'with')) throw Error('Invalid Pro credit ' + entry.url);
    if (end && !published.includes(entry)) throw Error('Weekly additions cannot grant a Pro upgrade.');
    for (const slug of entry.proUpgradeFor) upgrades.add(slug);
}
for (const entry of source) {
    if (entry.full) {
        const parent = known.get(identity(entry.full));
        if (!parent || parent === entry) throw Error('Check full recording ' + entry.full);
    }
}

if (values.candidates) {
    const names = [...roster].map(([slug, person]) => [slug,person.DisplayName || person.Name]);
    for (const [key,{ title,url }] of videos) {
        if (known.has(key) || excerpts.has(key)) continue;
        const matches = names.filter(([,name]) => name.length > 4 && title.toLowerCase().includes(name.toLowerCase()));
        if (matches.length) console.log('Check attribution', matches.map(([slug]) => slug).join(', '), title, url);
    }
}
if (values.links) {
    const queue = [...new Set(source.flatMap(item => [item.url,...(item.alternates ?? [])]))];
    let failed = 0;
    async function check() {
        while (queue.length) {
            const url = queue.shift();
            try {
                const result = await fetch(url, { method:'HEAD', signal:AbortSignal.timeout(10000) });
                if (result.ok && result.url.startsWith('https://')) continue;
                console.warn(result.status, url, result.redirected ? result.url : '');
            } catch (e) { console.warn(e.message, url); }
            failed++;
        }
    }
    await Promise.all(Array.from({length:4}, check));
    if (failed) throw Error(`${failed} unverified responses. Catalog untouched.`);
}
const count = kind => source.filter(s => s.kind === kind).length;
const athletes = new Set(source.flatMap(s => Object.keys(s.credits)));
console.log(`${source.length} stories for ${athletes.size} athletes. ${count('watch')} video, ${count('listen')} audio, ${count('read')} written. ${upgrades.size} Pro upgrade credits. ${videos.size} videos scanned.`);
if (source.length !== published.length || needsIds) {
    if (!values.refresh) throw Error('Dry run. Pass --refresh to save reviewed additions.');
    const tmp = path + '.' + process.pid + '.tmp';
    writeFileSync(tmp,'[\n' + source.map(s => '  ' + JSON.stringify(s)).join(',\n') + '\n]\n', {flag:'wx'});
    renameSync(tmp,path);
}
