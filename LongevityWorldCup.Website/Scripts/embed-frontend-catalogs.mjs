import { readFileSync, writeFileSync } from "node:fs";

function readJson(path) {
    return JSON.parse(readFileSync(new URL(path, import.meta.url), "utf8").replace(/^\uFEFF/, ""));
}

// Embed catalogs in the existing versioned scripts.
function embed(catalogName, scriptName, marker, prepare = data => data) {
    const output = new URL(`../wwwroot/js/${scriptName}.js`, import.meta.url);
    const source = readFileSync(output, "utf8");
    if (source.split(marker).length !== 2) throw new Error(`Expected one ${marker} in ${scriptName}.js.`);
    const data = prepare(readJson(`../Frontend/${catalogName}.json`));
    writeFileSync(output, source.replace(marker, () => JSON.stringify(data)));
}

// Resolve credits once so a check-in can show the quote and its source even
// when the live athlete directory (portraits and rankings) is unavailable.
function prepareQuotes(catalog) {
    const stories = readJson("../wwwroot/assets/athlete-media.json");
    const texts = new Set();
    const quotes = {};
    for (const bucket of ["sleep", "exercise", "nutrition", "vices", "mindset"]) {
        if (!catalog[bucket]?.length) throw new Error(`Missing quotes for ${bucket}.`);
        quotes[bucket] = catalog[bucket].map(({ athlete, story, startSeconds, context, text }) => {
            const media = stories.find(item => item.id === story || item.formerIds?.includes(story));
            if (!media || !Object.hasOwn(media.credits, athlete)) {
                throw new Error(`Invalid quote source for ${athlete} in ${story}.`);
            }
            const source = new URL(media.url);
            if (source.protocol !== "https:") throw new Error(`Invalid quote URL in ${story}.`);
            if (startSeconds !== undefined) {
                if (!["www.youtube.com", "youtube.com", "youtu.be"].includes(source.hostname) ||
                    !Number.isSafeInteger(startSeconds) || startSeconds < 0) {
                    throw new Error(`Invalid YouTube timestamp for ${athlete} in ${story}.`);
                }
                source.searchParams.set("t", `${startSeconds}s`);
            }
            const profile = readJson(`../wwwroot/athletes/${athlete}/athlete.json`);
            const athleteName = profile.DisplayName || profile.Name;
            if (!athleteName || !context?.trim() || !text?.trim() || texts.has(text)) {
                throw new Error(`Incomplete or duplicate quote in ${story}: ${text}`);
            }
            texts.add(text);
            return {
                context, text, athleteName, athleteSlug: athlete,
                sourceUrl: source.href, sourceName: media.source, kind: media.kind, format: media.format
            };
        });
    }
    return quotes;
}

embed("flag-icon-codes", "flags", "EMBEDDED_FLAG_ICON_CODES");
embed("league-icon-codes", "leagueIcons", "EMBEDDED_LEAGUE_ICON_CODES");
embed("contact-icons", "misc", "EMBEDDED_CONTACT_ICONS");
embed("contact-icons", "contact-field", "EMBEDDED_CONTACT_ICONS");
embed("clock-units", "bioage-flow", "EMBEDDED_CLOCK_UNITS");
embed("longevitymaxxing-quotes", "longevitymaxxing", "EMBEDDED_CHALLENGE_QUOTES", prepareQuotes);
