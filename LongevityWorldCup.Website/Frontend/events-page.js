const eventsPageAssets = document.currentScript.dataset;
(function(){
    window.initializeSharedPageData();
    const EVENT_TYPE = { General: 0, Joined: 1, NewRank: 2, DonationReceived: 3, AthleteCountMilestone: 4, BadgeAward: 5, CustomEvent: 6, SeasonFinalResult: 7, LongevitymaxxingChallengeResult: 8, BecamePro: 9, BiologicalAgeImproved: 10, CrowdAgeTop10Change: 11, AgeImprovementTop10Change: 12, TestResultAccepted: 13, PhenoAgeTop10Change: 14 };
    const EVENT_TYPE_NAME_BY_ID = {};
    Object.keys(EVENT_TYPE).forEach(name => {
        EVENT_TYPE_NAME_BY_ID[String(EVENT_TYPE[name])] = name;
    });

    function eventTypeName(type){
        return EVENT_TYPE_NAME_BY_ID[String(Number(type))] || "Unknown";
    }

    function buildEventSkeletonRows(count=5){
        return Array.from({ length: count }, () => `
            <tr class="events-skeleton-row" aria-hidden="true">
                <td class="col-avatar"><div class="athlete-td"><span class="events-skeleton-avatar skeleton-shimmer"></span></div></td>
                <td class="event-message"><div class="event-message-cell"><span class="events-skeleton-line is-wide skeleton-shimmer"></span></div></td>
                <td class="col-date"></td>
            </tr>
        `).join("");
    }

    function setEventsLoadingState(root, preserveExistingRows=false){
        if (root) root.setAttribute('aria-busy', 'true');
        const status = root.querySelector('#eventsStatus');
        if (status) {
            status.setAttribute('role', 'status');
            status.textContent = 'Loading events...';
        }

        const tbody = root.querySelector('table tbody');
        if (!tbody) return;
        if (preserveExistingRows && tbody.querySelector('tr.main-row')) return;
        if (tbody.closest('.event-board-page')) window.highlightsCalendar?.showLoading();
        if (!root.closest('#events-embed-root')) rowObserver?.disconnect();
        resetFeedMore(tbody.closest('table'));
        [...tbody.closest('table').tBodies].slice(1).forEach(body=>body.remove());
        delete tbody.dataset.month;
        tbody.style.removeProperty('--event-month-height');
        if (tbody.closest('.event-board-page')) monthHeadingObserver?.disconnect();
        // Keep the initial rows and their shimmer in place until the first events arrive.
        if (tbody.rows.length !== 5 || tbody.querySelector('tr:not(.events-skeleton-row)')) {
            tbody.innerHTML = buildEventSkeletonRows();
        }
    }

    function clearEventsLoadingState(root, message='Events loaded.'){
        if (root) {
            root.setAttribute('aria-busy', 'false');
            root.removeAttribute('data-history-loading');
        }
        const status = root.querySelector('#eventsStatus');
        if (status) status.textContent = message;
    }

    function renderEventsLoadError(root, retry){
        const tbody = root.querySelector('table tbody');
        if (!tbody) return;
        if (!root.closest('#events-embed-root')) rowObserver?.disconnect();
        resetFeedMore(tbody.closest('table'));
        [...tbody.closest('table').tBodies].slice(1).forEach(body=>body.remove());
        delete tbody.dataset.month;
        tbody.style.removeProperty('--event-month-height');
        if (tbody.closest('.event-board-page')) monthHeadingObserver?.disconnect();
        const row = document.createElement('tr');
        const cell = document.createElement('td');
        const recovery = document.createElement('div');
        const message = document.createElement('p');
        const retryButton = document.createElement('button');

        row.className = 'events-recovery-row';
        cell.colSpan = 3;
        recovery.className = 'events-recovery';
        recovery.setAttribute('role', 'alert');
        message.textContent = 'Events could not load.';
        retryButton.type = 'button';
        retryButton.className = 'events-retry-button';
        retryButton.textContent = 'Retry';
        retryButton.addEventListener('click', retry);

        recovery.append(message, retryButton);
        cell.appendChild(recovery);
        row.appendChild(cell);
        tbody.replaceChildren(row);
        if (tbody.closest('.event-board-page')) window.highlightsCalendar?.update([]);
    }

    const MILESTONE_COPY = {
        42:    'Answer unlocked - the competition reached <strong class="milestone-count">42</strong> athletes',
        69:    'Nice - the competition reached <strong class="milestone-count">69</strong> athletes',
        100:   'The competition reached <strong class="milestone-count">100</strong> athletes',
        123:   'Counting up, the competition reached <strong class="milestone-count">123</strong> athletes',
        200:   'The competition reached <strong class="milestone-count">200</strong> athletes',
        222:   'Perfectly doubled - the competition reached <strong class="milestone-count">222</strong> athletes',
        250:   'The competition reached <strong class="milestone-count">250</strong> athletes',
        256:   'Power of two - the competition reached <strong class="milestone-count">256</strong> athletes',
        300:   'This is Sparta! The competition reached <strong class="milestone-count">300</strong> athletes',
        404:   'Athlete not found - the competition reached <strong class="milestone-count">404</strong> athletes',
        500:   'The competition reached <strong class="milestone-count">500</strong> athletes',
        666:   'Beast mode - the competition reached <strong class="milestone-count">666</strong> athletes',
        777:   'Lucky roll - the competition reached <strong class="milestone-count">777</strong> athletes',
        888:   'Triple eights - the competition reached <strong class="milestone-count">888</strong> athletes',
        999:   'One short of the comma club - the competition reached <strong class="milestone-count">999</strong> athletes',
        1000:  'The competition reached <strong class="milestone-count">1,000</strong> athletes',
        1024:  'Power-of-two territory - the competition reached <strong class="milestone-count">1,024</strong> athletes',
        1234:  'Counting up nicely - the competition reached <strong class="milestone-count">1,234</strong> athletes',
        1337:  'Leet status - the competition reached <strong class="milestone-count">1,337</strong> athletes',
        1500:  'The competition reached <strong class="milestone-count">1,500</strong> athletes',
        1618:  'Golden ratio vibes - the competition reached <strong class="milestone-count">1,618</strong> athletes',
        2000:  'The competition reached <strong class="milestone-count">2,000</strong> athletes',
        2048:  'Power-of-two territory - the competition reached <strong class="milestone-count">2,048</strong> athletes',
        2222:  'Twos all the way down - the competition reached <strong class="milestone-count">2,222</strong> athletes',
        2500:  'The competition reached <strong class="milestone-count">2,500</strong> athletes',
        3000:  'The competition reached <strong class="milestone-count">3,000</strong> athletes',
        3141:  'Pi energy - the competition reached <strong class="milestone-count">3,141</strong> athletes',
        3333:  'Repeating digits - the competition reached <strong class="milestone-count">3,333</strong> athletes',
        4000:  'The competition reached <strong class="milestone-count">4,000</strong> athletes',
        4444:  'Four-four-four-four and still found - the competition reached <strong class="milestone-count">4,444</strong> athletes',
        5000:  'The competition reached <strong class="milestone-count">5,000</strong> athletes',
        5555:  'Repeating fives - the competition reached <strong class="milestone-count">5,555</strong> athletes',
        6969:  'Double nice - the competition reached <strong class="milestone-count">6,969</strong> athletes',
        7500:  'The competition reached <strong class="milestone-count">7,500</strong> athletes',
        8008:  'Calculator humor survived - the competition reached <strong class="milestone-count">8,008</strong> athletes',
        8888:  'Jackpot-adjacent - the competition reached <strong class="milestone-count">8,888</strong> athletes',
        9000:  'Over nine thousand - the competition reached <strong class="milestone-count">9,000</strong> athletes',
        9001:  'Over nine thousand - the competition reached <strong class="milestone-count">9,001</strong> athletes',
        9999:  'One short of five digits - the competition reached <strong class="milestone-count">9,999</strong> athletes',
        10000: 'The competition reached <strong class="milestone-count">10,000</strong> athletes',
        11111: 'The one key is doing overtime - the competition reached <strong class="milestone-count">11,111</strong> athletes',
        12345: 'Counting is officially a feature - the competition reached <strong class="milestone-count">12,345</strong> athletes',
        22222: 'Twos all the way down again - the competition reached <strong class="milestone-count">22,222</strong> athletes',
        54321: 'Countdown complete, somehow upward - the competition reached <strong class="milestone-count">54,321</strong> athletes',
    };

    function milestoneMessage(n){
        const preset = MILESTONE_COPY[n];
        if (preset) return preset;
        const num = new Intl.NumberFormat().format(n);
        return `The competition reached <strong class="milestone-count">${num}</strong> athletes`;
    }

    function lowerKeyMap(o){const m={};Object.keys(o||{}).forEach(k=>m[k.toLowerCase()]=k);return m;}
    function slugifyLocal(s){return(s||"").toString().normalize("NFD").replace(/[\u0300-\u036f]/g,"").toLowerCase().replace(/[^a-z0-9]+/g,"-").replace(/^-+|-+$/g,"").replace(/-+/g,"-");}
    function normalizeLinkId(id){return String(id).replace(/_/g,"-");}
    function esc(s){
        return String(s).replace(/[&<>"']/g, c => ({
            "&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"
        })[c]);
    }
    function initialsFromName(n){const parts=String(n).trim().split(/[\s_-]+/).slice(0,2);return parts.map(p=>p.charAt(0)).join("").toUpperCase()||"?";}

    function normalizeNewlines(s){return window.CustomEventMarkup.normalizeNewlines(s);}
    function splitCustomEventText(text){return window.CustomEventMarkup.splitText(text);}
    function isSafeHttpUrl(value){
        return /^https?:\/\/.+/i.test(String(value||"").trim());
    }
    function artworkUrl(value){
        // Keep first-party assets and rule links on the preview origin before release.
        return String(value).replace(/^https:\/\/longevityworldcup\.com\/(?=assets\/content-images\/|ruleset#)/, "/");
    }
    // A syndication link always addresses an individual event, even when
    // someone appends another parameter. Match the server's single-key rule.
    // Opening a dialog pushes /athlete/... without navigating the underlying
    // board. A late response or refresh still belongs to the original URL.
    const boardSearch = location.search;
    function requestedHighlight() {
        const params = [...new URLSearchParams(boardSearch)];
        const events = params.filter(([key]) => key.toLowerCase() === 'event');
        const ids = events.length ? events : params.filter(([key]) => key.toLowerCase() === 'badges');
        return { id: ids.length === 1 ? ids[0][1].trim() : '', group: !events.length && ids.length === 1 };
    }
    function permalink(path) {
        return `<a class="event-permalink" href="${esc(path)}" target="_top" aria-label="Copy link to this highlight" title="Copy link"><i class="fa-solid fa-link" aria-hidden="true"></i></a>`;
    }
    // A late denial must not navigate away from a newer choice on another row.
    let permalinkAttempt = 0;
    async function copyPermalink(event) {
        if (event.button || event.ctrlKey || event.shiftKey || event.altKey || event.metaKey || !navigator.clipboard?.writeText) return;
        const link = event.currentTarget;
        event.preventDefault();
        const attempt = ++permalinkAttempt;
        const focus = document.activeElement;
        try {
            await navigator.clipboard.writeText(link.href);
        } catch {
            // A browser that denies clipboard access can still open the link.
            if (attempt === permalinkAttempt && link.isConnected && document.activeElement === focus) window.open(link.href, '_top');
            return;
        }
        if (attempt !== permalinkAttempt || !link.isConnected) return;
        const icon = link.querySelector('i');
        link.title = 'Copied';
        link.setAttribute('aria-label', 'Link copied');
        link.classList.add('is-copied');
        icon.classList.replace('fa-link', 'fa-check');
        clearTimeout(link._feedbackTimer);
        link._feedbackTimer = setTimeout(() => {
            link.title = 'Copy link';
            link.setAttribute('aria-label', 'Copy link to this highlight');
            link.classList.remove('is-copied');
            icon.classList.replace('fa-check', 'fa-link');
        }, 1800);
    }
    // A group of badges shares as the group: its own link, card and sentence.
    function shareGroup(id, title, usePageCard, path) {
        // The matching server card already supplied og:image. Other rows and
        // corrected groups resolve their own version only on share intent.
        const preview = usePageCard ? '' : ' data-share-preview="' + esc('/og/badges/' + encodeURIComponent(id)) + '"';
        return `<a class="event-permalink" href="${esc(path)}" target="_top" data-lwc-share data-share-url="${esc(path)}" data-share-title="${esc(title)}"${preview} aria-label="Share" aria-haspopup="dialog" aria-expanded="false"><i class="fa-solid fa-share-nodes lwc-share-trigger__share" aria-hidden="true"></i><i class="fa-solid fa-check lwc-share-trigger__done" aria-hidden="true"></i></a>`;
    }
    function startOfLocalDay(d){return new Date(d.getFullYear(),d.getMonth(),d.getDate());}
    // The rocket travels with the last word, so it never wraps onto a line of its own.
    function withRocket(label){
        const lastSpace=label.lastIndexOf(' ');
        const head=lastSpace<0?'':label.slice(0,lastSpace+1);
        const tail=label.slice(lastSpace+1);
        return `${head}<span class="event-rocket-tail">${tail}&nbsp;<i class="fa fa-rocket" aria-hidden="true"></i></span>`;
    }
    function relativeDayLabel(iso){
        const dt=new Date(iso); if(isNaN(dt)) return "";
        const today=startOfLocalDay(new Date());
        const thatDay=startOfLocalDay(dt);
        if(thatDay>today) return withRocket('Today');
        const years=today.getFullYear()-thatDay.getFullYear()-((today.getMonth()<thatDay.getMonth()||(today.getMonth()===thatDay.getMonth()&&today.getDate()<thatDay.getDate()))?1:0);
        if(years>=1) return years===1?withRocket('1 year ago'):withRocket(`${years} years ago`);
        const months=(today.getFullYear()*12+today.getMonth())-(thatDay.getFullYear()*12+thatDay.getMonth())-(today.getDate()<thatDay.getDate()?1:0);
        if(months>=1) return months===1?withRocket('1 month ago'):withRocket(`${months} months ago`);
        const diffDays=Math.round((today-thatDay)/86400000);
        if(diffDays<=0) return withRocket('Today');
        if(diffDays===1) return withRocket('Yesterday');
        return withRocket(`${diffDays} days ago`);
    }
    function relativeDayLabelNoIcon(iso,{emptyIfToday=true}={}){
        const dt=new Date(iso); if(isNaN(dt)) return "";
        const today=startOfLocalDay(new Date());
        const thatDay=startOfLocalDay(dt);
        if(thatDay>=today) return emptyIfToday?"" :"Today";
        const years=today.getFullYear()-thatDay.getFullYear()-((today.getMonth()<thatDay.getMonth()||(today.getMonth()===thatDay.getMonth()&&today.getDate()<thatDay.getDate()))?1:0);
        if(years>=1) return years===1?'1 year ago':`${years} years ago`;
        const months=(today.getFullYear()*12+today.getMonth())-(thatDay.getFullYear()*12+thatDay.getMonth())-(today.getDate()<thatDay.getDate()?1:0);
        if(months>=1) return months===1?'1 month ago':`${months} months ago`;
        const diffDays=Math.round((today-thatDay)/86400000);
        if(diffDays===1) return 'Yesterday';
        return `${diffDays} days ago`;
    }
    // Keep compact and full dates on the same Gregorian day, using the
    // reader's language, digits and year placement in both.
    function listDateFormatter(formats, historical) {
        const key = historical ? 'historical' : 'current';
        return formats[key] ??= new Intl.DateTimeFormat(undefined, {
            calendar: 'gregory', month: 'short', day: 'numeric', ...(historical ? {year: 'numeric'} : {})
        });
    }
    function formatListDate(date, formats) {
        if (isNaN(date)) return '';
        const historical = date.getFullYear() !== formats.currentYear;
        const label = listDateFormatter(formats, historical).format(date);
        return historical ? label : label.replace(/,/g, '');
    }
    function formatListDateHtml(iso, compact, formats) {
        const date = new Date(iso);
        if (!iso || isNaN(date)) return '';
        let html;
        if (compact) {
            html = esc(formatListDate(date, formats));
        } else {
            const historical = date.getFullYear() !== formats.currentYear;
            html = listDateFormatter(formats, historical).formatToParts(date).map(part => {
                const value = historical ? part.value : part.value.replace(/,/g, '');
                return `<span class="${part.type === 'day' ? 'event-date-day' : 'event-date-rest'}">${esc(value)}</span>`;
            }).join('');
        }
        formats.full ??= new Intl.DateTimeFormat(undefined, {calendar: 'gregory', year: 'numeric', month: 'long', day: 'numeric'});
        return `<time datetime="${esc(iso)}" aria-label="${esc(formats.full.format(date))}">${html}</time>`;
    }
    // A profile's history stamps each day once: its number over the month.
    let stampFormats=null;
    function formatDayStampHtml(iso){
        const date=new Date(iso); if(!iso||isNaN(date)) return '';
        stampFormats??=[{month:'short',day:'numeric'},{month:'short'},{year:'numeric',month:'long',day:'numeric'}]
            .map(options=>new Intl.DateTimeFormat(undefined,{calendar:'gregory',...options}));
        const [parts,month,full]=stampFormats;
        const day=parts.formatToParts(date).find(part=>part.type==='day')?.value || String(date.getDate());
        return `<time datetime="${esc(iso)}" aria-label="${esc(full.format(date))}"><span class="event-date-day">${esc(day)}</span> <span class="event-date-rest">${esc(month.format(date))}</span></time>`;
    }
    function yearsWithUnit(value) {
        return `<span class="event-amount"><strong class="age-years-accent">${esc(value)}</strong> years</span>`;
    }
    function ordinal(n){const s=["th","st","nd","rd"],v=n%100;return `${n}${s[(v-20)%10]||s[v]||s[0]}`;}
    function podiumIcon(n){
        if(n===1) return '<i class="fa-solid fa-crown rank-icon" style="color: gold;" title="1st place" aria-label="1st place"></i>';
        if(n===2) return '<i class="fa-solid fa-medal rank-icon" style="color: silver;" title="2nd place" aria-label="2nd place"></i>';
        if(n===3) return '<i class="fa-solid fa-award rank-icon" style="color: #cd7f32;" title="3rd place" aria-label="3rd place"></i>';
        return '';
    }
    const MOMENT_TYPES = new Set([EVENT_TYPE.NewRank, EVENT_TYPE.AthleteCountMilestone, EVENT_TYPE.CustomEvent, EVENT_TYPE.LongevitymaxxingChallengeResult, EVENT_TYPE.BecamePro, EVENT_TYPE.BiologicalAgeImproved, EVENT_TYPE.CrowdAgeTop10Change, EVENT_TYPE.AgeImprovementTop10Change, EVENT_TYPE.PhenoAgeTop10Change]);
    function yearsGained(r){
        return r.type === EVENT_TYPE.BiologicalAgeImproved && Number.isFinite(r.bioAgeFrom) && Number.isFinite(r.bioAgeTo)
            ? r.bioAgeFrom - r.bioAgeTo : NaN;
    }
    // The Highlights page draws what happened beside the sentence.
    function highlightFigure(r, longestGain){
        const figures = window.highlightsFigures;
        if (!figures) return '';
        if (r.type === EVENT_TYPE.BiologicalAgeImproved) return figures.gain(yearsGained(r), longestGain);
        if (r.type === EVENT_TYPE.NewRank) return figures.ladder(r.rank, r.previousPlace);
        if (r.type === EVENT_TYPE.LongevitymaxxingChallengeResult) return figures.ladder(r.place, null);
        if (r.type === EVENT_TYPE.CrowdAgeTop10Change || r.type === EVENT_TYPE.AgeImprovementTop10Change || r.type === EVENT_TYPE.PhenoAgeTop10Change)
            return figures.ladder(r.place, r.previousPlace);
        return '';
    }
    // A flag-only refresh updates mounted figures. Older rows use the current
    // directory when their figures are built.
    function updateHighlightFlags(rows, athletes){
        for (const row of rows) {
            const athlete = athletes.get(row.dataset.primarySlug);
            const flag = athlete?.Flag ?? athlete?.flag ?? '';
            if (row._highlightFlag === flag) continue;
            const figure = row.querySelector('.event-figure');
            figure.innerHTML = window.highlightsFigures?.flag(flag) || '';
            if (row.isConnected) window.highlightsFigures?.watch([row]);
            row._highlightFlag = flag;
        }
    }
    // A small mark on the portrait says what kind of moment the row is.
    function eventPortrait(portrait, kind=''){
        return `<span class="event-avatar-frame">${portrait}${kind}</span>`;
    }
    function unlinkedEventPortrait(portrait){
        return `<span class="avatar-disabled">${eventPortrait(portrait)}</span>`;
    }
    function eventKindMark(r){
        const lost = r.newRankDirection === "lost" || r.badgeDirection === "lost"
            || r.crowdAgeDirection === "lost" || r.improvementDirection === "lost";
        const kinds = {
            [EVENT_TYPE.Joined]: ["joined", "fa-user-plus"],
            [EVENT_TYPE.NewRank]: ["rank", lost ? "fa-arrow-trend-down" : "fa-arrow-trend-up"],
            [EVENT_TYPE.BadgeAward]: ["badge", "fa-award"],
            [EVENT_TYPE.SeasonFinalResult]: ["season", "fa-flag-checkered"],
            [EVENT_TYPE.LongevitymaxxingChallengeResult]: ["challenge", "fa-list-check"],
            [EVENT_TYPE.BecamePro]: ["pro", "fa-star"],
            [EVENT_TYPE.BiologicalAgeImproved]: ["younger", "fa-heart-pulse"],
            [EVENT_TYPE.CrowdAgeTop10Change]: ["crowd", lost ? "fa-arrow-trend-down" : "fa-users"],
            [EVENT_TYPE.PhenoAgeTop10Change]: ["rank", lost ? "fa-arrow-trend-down" : "fa-arrow-trend-up"],
            [EVENT_TYPE.AgeImprovementTop10Change]: ["improvement", lost ? "fa-arrow-trend-down" : "fa-chart-line"],
            [EVENT_TYPE.TestResultAccepted]: ["test", "fa-vial"]
        };
        const kind = kinds[r.type];
        if (!kind) return "";
        const place = r.type === EVENT_TYPE.NewRank ? r.rank : r.type === EVENT_TYPE.SeasonFinalResult ? r.place : null;
        return `<span class="event-kind" data-kind="${kind[0]}"${lost ? ` data-lost="true"` : place >= 1 && place <= 3 ? ` data-place="${place}"` : ""} aria-hidden="true"><i class="fa-solid ${kind[1]}"></i></span>`;
    }
    function setViewAllVisible(root, show){const link=root.querySelector("#eventsViewAll"); if(link) link.style.display=show?"":"none";}
    function parseTimeVar(varName, fallbackMs){
        const v=getComputedStyle(document.documentElement).getPropertyValue(varName).trim();
        if(!v) return fallbackMs;
        if(v.endsWith('ms')) return parseFloat(v);
        if(v.endsWith('s')) return parseFloat(v)*1000;
        const n=parseFloat(v); return Number.isFinite(n)?n:fallbackMs;
    }

    function buildAthleteIndex(athletes){
        const index=new Map();
        (athletes||[]).forEach(a=>{
            const map=lowerKeyMap(a||{});
            const slugKey=map["athleteslug"]||map["slug"]||map["key"]||map["id"];
            const rawSlug=slugKey?String(a[slugKey]).trim():"";
            if(!rawSlug) return;
            const canon=slugifyLocal(normalizeLinkId(rawSlug));
            index.set(canon, a);
        });
        return index;
    }
    function makeAthleteUrlFromSlug(slug){
        if(!slug) return "";
        return `/athlete/${encodeURIComponent(normalizeLinkId(slugifyLocal(slug)))}`;
    }
    function leaderboardUrl(rank){
        const base="/leaderboard";
        return Number.isFinite(rank)&&rank>0?`${base}#rank-${Math.floor(rank)}`:base;
    }
    function normalizeAthleteNameValue(value){
        if(value===undefined || value===null) return "";
        const resolved=String(value).trim();
        if(!resolved) return "";
        const lowered=resolved.toLowerCase();
        return (lowered==="null" || lowered==="undefined") ? "" : resolved;
    }
    function athleteName(a){
        if(!a) return "";
        const map=lowerKeyMap(a);
        const preferredKeys=[map["displayname"],map["name"],map["athletename"],map["fullname"]].filter(Boolean);
        for(const key of preferredKeys){
            const resolved=normalizeAthleteNameValue(a[key]);
            if(resolved) return resolved;
        }
        return "";
    }
    function resolveMentionName(slug, athletesIndex){
        const key=slugifyLocal(normalizeLinkId(slug));
        const athlete=athletesIndex.get(key);
        if (athlete) return athleteName(athlete)||slug;
        return String(slug||"").replace(/[_-]+/g," ").trim() || slug;
    }
    function athletePic(a){
        if(!a) return "";
        const map=lowerKeyMap(a);
        const keys=["profilepicthumb","profilepicturethumb","thumbnail","thumb","profilepic","profilepicture","profilepictureurl","image","avatar","photo","picture","profileimage","img","imageurl","pictureurl","avatarurl","imgurl","profile_img","profile_pic_url"];
        for(const k of keys){ if(map[k]){ const v=String(a[map[k]] ?? "").trim(); if(v) return v; } }
        return "";
    }
    function getCurrentPlacement(a){
        if(!a) return null;
        const map=lowerKeyMap(a);
        const k=map["currentplacement"];
        if(!k) return null;
        const v=Number(a[k]);
        return Number.isFinite(v) && v >= 1 ? Math.floor(v) : null;
    }

    function athletePodcastUrl(athlete){
        const url = athlete?.ProUpgradeStoryUrl;
        return isSafeHttpUrl(url) ? url : '';
    }

    function extractSlugs(text){
        const rx=/slug\[(.+?)\]/g;
        const out=[]; let m;
        while((m=rx.exec(String(text)))!==null){ out.push(m[1]); }
        return out;
    }
    function extractPrevSlug(text){
        const m=/prev\[(.+?)\]/.exec(String(text));
        return m?m[1]:null;
    }
    function extractRank(text){
        const m=/rank\[(\d+)\]/.exec(String(text));
        if(!m) return null;
        const n=parseInt(m[1],10);
        return Number.isFinite(n)&&n>0?n:null;
    }
    function extractBadge(text){
        const m=/badge\[(.+?)\]/.exec(String(text));
        return m?m[1]:null;
    }
    function extractLeagueCategory(text){
        const m=/cat\[(.+?)\]/.exec(String(text));
        return m?m[1]:null;
    }
    function extractLeagueValue(text){
        const m=/val\[(.*?)\]/.exec(String(text));
        return m?m[1]:null;
    }
    function extractPlace(text){
        const m=/place\[(\d*)\]/.exec(String(text));
        if(!m) return null;
        const n=parseInt(m[1],10);
        return Number.isFinite(n)?n:null;
    }
    function extractSeason(text){
        const m=/season\[(\d+)\]/.exec(String(text));
        if(!m) return null;
        const n=parseInt(m[1],10);
        return Number.isFinite(n)?n:null;
    }

    function extractClock(text){
        const m=/clock\[(.+?)\]/.exec(String(text));
        return m?m[1]:null;
    }

    function extractAgeDiff(text){
        const m=/ageDiff\[(.*?)\]/.exec(String(text));
        if(!m) return null;
        const n=parseFloat(m[1]);
        return Number.isFinite(n)?n:null;
    }

    const tokenPatterns = new Map();
    function extractToken(text, key){
        let rx = tokenPatterns.get(key);
        if (!rx) {
            const escapedKey = String(key||"").replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
            rx = new RegExp(`${escapedKey}\\[(.*?)\\]`);
            tokenPatterns.set(key, rx);
        }
        const m = rx.exec(String(text));
        return m ? m[1] : null;
    }

    function extractIntToken(text, key){
        const raw = extractToken(text, key);
        if(raw===null) return null;
        const n = parseInt(raw, 10);
        return Number.isFinite(n) ? n : null;
    }
    function extractFloatToken(text, key){
        const raw = extractToken(text, key);
        if(raw===null) return null;
        const n = parseFloat(raw);
        return Number.isFinite(n) ? n : null;
    }

    // A rival's face travels with the first word of their name.
    function withRivalPortrait(name, pic){
        if(!pic) return esc(name);
        const [lead,...rest]=String(name).split(' ');
        return `<span class="event-rival"><img src="${esc(pic)}" alt="" loading="lazy" decoding="async" referrerpolicy="no-referrer">${esc(lead)}</span>${esc(rest.map(word=>` ${word}`).join(''))}`;
    }

    function findServerBadgeOnAthlete(athlete, label){
        if(!athlete || !label) return null;
        const map=lowerKeyMap(athlete);
        const listKey=map["badges"]||map["athletebadges"]||map["awards"]||map["badge"];
        const list=listKey?athlete[listKey]:null;
        if(!Array.isArray(list)) return null;
        const norm=s=>String(s).trim().toLowerCase();
        const want=norm(label);
        for(const b of list){
            const bm=lowerKeyMap(b);
            const labKey=bm["badgelabel"]||bm["label"]||bm["name"];
            if(labKey && norm(b[labKey])===want) return b;
        }
        return null;
    }

    function findServerBadgeOnAthleteStrict(athlete,label,cat,val,place){
        if(!athlete || !label) return null;
        const map=lowerKeyMap(athlete);
        const listKey=map["badges"]||map["athletebadges"]||map["awards"]||map["badge"];
        const list=listKey?athlete[listKey]:null;
        if(!Array.isArray(list)) return null;

        const norm=s=>String(s||"").trim().toLowerCase();
        const wantL=norm(label);
        const wantC=norm(cat);
        const wantV=norm(val);
        const wantP=place==null?null:Number(place);

        for(const b of list){
            const bm=lowerKeyMap(b);
            const labKey=bm["badgelabel"]||bm["label"]||bm["name"];
            const catKey=bm["leaguecategory"]||bm["category"]||bm["categoryname"]||bm["cat"];
            const valKey=bm["leaguevalue"]||bm["league"]||bm["value"]||bm["val"];
            const plcKey=bm["place"]||bm["rank"]||bm["position"];

            if(!labKey || norm(b[labKey])!==wantL) continue;

            if(cat!=null && String(cat).trim()!==""){
                if(!catKey || norm(b[catKey])!==wantC) continue;
            }

            if(val!=null && String(val).trim()!==""){
                if(!valKey || norm(b[valKey])!==wantV) continue;
            }

            if(wantP!=null){
                if(!plcKey || Number(b[plcKey])!==wantP) continue;
            }

            return b;
        }

        return null;
    }

    function findServerBadgeOnAthleteEx(athlete,label,cat,val,place){
        if(!athlete) return null;
        const map=lowerKeyMap(athlete);
        const listKey=map["badges"]||map["athletebadges"]||map["awards"]||map["badge"];
        const list=listKey?athlete[listKey]:null;
        if(!Array.isArray(list)) return null;
        const norm=s=>String(s||"").trim().toLowerCase();
        const wantL=norm(label),wantC=norm(cat),wantV=norm(val),wantP=place==null?null:Number(place);
        let fallback=null;
        for(const b of list){
            const bm=lowerKeyMap(b);
            const labKey=bm["badgelabel"]||bm["label"]||bm["name"];
            const catKey=bm["leaguecategory"]||bm["category"]||bm["categoryname"]||bm["cat"];
            const valKey=bm["leaguevalue"]||bm["league"]||bm["value"]||bm["val"];
            const plcKey=bm["place"]||bm["rank"]||bm["position"];
            const labOk=labKey?norm(b[labKey])===wantL:false;
            const catOk=wantC?catKey&&norm(b[catKey])===wantC:true;
            const valOk=wantV?valKey&&norm(b[valKey])===wantV:true;
            const plcOk=wantP!=null?plcKey&&Number(b[plcKey])===wantP:true;
            if(labOk&&catOk&&valOk&&plcOk) return b;
            if(labOk&&!fallback) fallback=b;
        }
        return fallback;
    }

    function renderBadgeBubbleForLabel(label, athlete, leagueCategory=null, leagueValue=null, place=null, links=false){
        try{
            const ownedBadge = findServerBadgeOnAthleteStrict(athlete,label,leagueCategory,leagueValue,place);
            const ownedNow = !!ownedBadge;

            const b = ownedBadge ?? { BadgeLabel:String(label), LeagueCategory:leagueCategory, LeagueValue:leagueValue, Place:place };
            const icon=typeof window.pickIconForServerBadge==='function'?window.pickIconForServerBadge(b):'fa-award';
            const rawStyle=typeof window.pickBackgroundForServerBadge==='function'?window.pickBackgroundForServerBadge(b):'';
            const style=typeof window.styleWithBadgeVars==='function'?window.styleWithBadgeVars(rawStyle):rawStyle;
            const tip=typeof window.makeTooltipFromServerBadge==='function'
                ? window.makeTooltipFromServerBadge(b, athlete||null, { suppressValues: !ownedNow })
                : String(label);
            const url=(links && typeof window.pickClickUrl==='function')?window.pickClickUrl(b, athlete||null):'';
            const familyClass=typeof window.getBadgeFamilyClass==='function'?window.getBadgeFamilyClass(b):'badge-family-utility';
            const rarity = window.getBadgeRarity?.(b) || '';
            const rarityAttr = rarity ? ` data-badge-rarity="${rarity}"` : '';
            if(url){
                const isPodcast=String(label||'').trim().toLowerCase()==='podcast';
                const targetAttrs=isPodcast?' target="_blank" rel="noopener"':'';
                const isSeason=/^S\d{2}$/i.test(String(label||'').trim());
                const accessibleLabel=isPodcast?`${tip}. Open podcast`:isSeason?`${tip}. Open final standings`:`${tip}. Open league`;
                return `<a class="badge-class ${familyClass} badge-clickable" href="${esc(url)}"${targetAttrs} aria-label="${esc(accessibleLabel)}" title="${esc(tip)}" style="${style}"${rarityAttr}><i class="fa ${icon}" aria-hidden="true"></i></a>`;
            }
            return `<span class="badge-class ${familyClass} badge-explained" role="button" aria-haspopup="dialog" tabindex="0" aria-label="${esc(tip)}" title="${esc(tip)}" style="${style}"${rarityAttr}><i class="fa ${icon}" aria-hidden="true"></i></span>`;
        }catch(e){
            return `<span class="badge-chip"><strong>${esc(String(label))}</strong></span>`;
        }
    }

    function badgeFamilyForItem(item){
        if(typeof window.getBadgeFamilyClass!=="function") return "badge-family-utility";
        return window.getBadgeFamilyClass({
            BadgeLabel:item && item.label,
            LeagueCategory:item && item.leagueCategory,
            LeagueValue:item && item.leagueValue,
            Place:item && item.place
        });
    }

    function pickRepresentativeBadgeItems(items, maxCount=4){
        const source=Array.isArray(items)?items.slice():[];
        if(source.length<=maxCount) return source;

        const picked=[];
        const used=new Set();
        ["badge-family-rank","badge-family-domain","badge-family-pace","badge-family-utility"].forEach(family=>{
            if(picked.length>=maxCount) return;
            const idx=source.findIndex((item,i)=>!used.has(i)&&badgeFamilyForItem(item)===family);
            if(idx>=0){
                picked.push(source[idx]);
                used.add(idx);
            }
        });

        for(let i=0;i<source.length&&picked.length<maxCount;i++){
            if(!used.has(i)){
                picked.push(source[i]);
                used.add(i);
            }
        }

        return picked;
    }

    // A single decision belongs on the shared board. In a beneficiary's history show
    // what that athlete got back, using the award snapshot from the day of the ruling.
    function restoredProfileRows(rows, target){
        const results = [];
        for (const event of rows) {
            if (event.type !== EVENT_TYPE.CustomEvent || !Array.isArray(event.restorations)) continue;
            const result = event.restorations.find(item => slugifyLocal(item.AthleteSlug) === target);
            if (!result) continue;
            const base = { primarySlug:target, slugs:[target], occurredAt:event.occurredAt, rulingId:event.id };
            if (result.Rank) results.push({ ...base, id:event.id + "-rank", type:EVENT_TYPE.NewRank, rank:result.Rank });
            if (result.PhenoRank) results.push({ ...base, id:event.id + "-pheno", type:EVENT_TYPE.PhenoAgeTop10Change, place:result.PhenoRank });
            if (result.Badges?.length) results.push({ ...base, id:event.id + "-badges", type:EVENT_TYPE.BadgeAward,
                restoredBadges:result.Badges, badgeBurstKey:event.id + "|restored", hasRank:!!(result.Rank || result.PhenoRank) });
        }
        return results;
    }

    // A new public response has a new identity. Parse each snapshot once,
    // then copy only selected rows before assigning directions and tie breaks.
    const parsedEvents = new WeakMap();
    function sharedRows(events) {
        if (!parsedEvents.has(events)) parsedEvents.set(events, toRows(events));
        return parsedEvents.get(events);
    }

    function toRows(rawEvents){
        return (rawEvents||[]).map(e=>{
            const map=lowerKeyMap(e||{});
            const id=String(e[map["id"]]??e["Id"]??"");
            const type=Number(e[map["type"]]??0);
            const text=String(e[map["text"]]??"");
            const occurredAt=e[map["occurredat"]]??e[map["occurredAt"]]??e["OccurredAt"]??null;
            const relevance=Number(e[map["relevance"]]??e["Relevance"]??0);
            const artwork=e[map["artwork"]]??null;
            const media=e[map["mediaurl"]];
            const path=e[map["articlepath"]];
            const headlineUrl=type !== EVENT_TYPE.CustomEvent ? null
                : isSafeHttpUrl(media) ? media : /^\/highlights\/[a-z0-9-]+$/.test(path) ? path : null;
            const restorations=e[map["restorations"]]??null;

            const slugTokens=extractSlugs(text).map(s=>slugifyLocal(normalizeLinkId(s)));
            const primarySlug=slugTokens[0]||null;

            const prevRaw=extractPrevSlug(text);
            const prevSlug=prevRaw?slugifyLocal(normalizeLinkId(prevRaw)):null;
            if(prevSlug) slugTokens.push(prevSlug);

            const prevRaws=extractPrevSlugs(text);
            const prevSlugs=prevRaws.map(s=>slugifyLocal(normalizeLinkId(s)));
            for(const ps of prevSlugs) slugTokens.push(ps);

            const isSolo = /solo\[\s*(?:1|true)?\s*\]/i.test(text);
            let badgeBurstKey = null;
            if(type===EVENT_TYPE.BadgeAward && isSolo && primarySlug){
                const badgeLabel0 = extractBadge(text) || "";
                const leagueCategory0 = extractLeagueCategory(text) || "";
                const leagueValue0 = extractLeagueValue(text) || "";
                const place0 = extractPlace(text);
                badgeBurstKey = `${primarySlug}|solo|${badgeLabel0}|${leagueCategory0}|${leagueValue0}|${place0 ?? ""}`;
            }

            const rank = extractRank(text);
            const sats = (() => { const m = /sats\[(\d+)\]/.exec(text); return m ? parseInt(m[1], 10) : 0; })();
            const milestoneCount = (() => { const m = /athletes\[(\d+)\]/.exec(text); return m ? parseInt(m[1], 10) : null; })();
            const badgeLabel = extractBadge(text);
            const leagueCategory = extractLeagueCategory(text);
            const leagueValue = extractLeagueValue(text);
            const place = extractPlace(text);

            const resultDate = extractToken(text, "date");
            const seasonId = extractSeason(text);
            const clockId = extractClock(text);
            const ageDiff = extractAgeDiff(text);
            const challengeKey = extractToken(text, "challenge");
            const challengeDisplayName = extractToken(text, "name");
            const checkedInDays = extractIntToken(text, "checkedIn");
            const totalPoints = extractIntToken(text, "points");
            const challengeDays = extractIntToken(text, "days");
            const challengeCompleted = /completed\[1\]/.test(text);
            const bioAgeFrom = extractFloatToken(text, "from");
            const bioAgeTo = extractFloatToken(text, "to");
            const previousPlace = extractIntToken(text, "prevPlace");
            const eventCrowdAge = extractFloatToken(text, "crowdAge");
            const eventCrowdCount = extractIntToken(text, "crowdCount");
            const eventImprovement = extractFloatToken(text, "improvement");
            const eventAgeReduction = extractFloatToken(text, "ageReduction");

            return { id, type, text, occurredAt, relevance, artwork, headlineUrl, restorations, slugs: slugTokens, primarySlug, prevSlug, prevSlugs, isSolo, badgeBurstKey, rank, sats, milestoneCount, badgeLabel, leagueCategory, leagueValue, place, resultDate, seasonId, clockId, ageDiff, challengeKey, challengeDisplayName, checkedInDays, totalPoints, challengeDays, challengeCompleted, bioAgeFrom, bioAgeTo, previousPlace, eventCrowdAge, eventCrowdCount, eventImprovement, eventAgeReduction };
        });
    }

    function isTop10Rank(row, athletesIndex){
        if(row.type !== EVENT_TYPE.NewRank) return true;
        if (Number.isFinite(row.rank)) return row.rank <= 10;
        const a = row.primarySlug ? athletesIndex.get(row.primarySlug) : null;
        const placement = getCurrentPlacement(a);
        return Number.isFinite(placement) && placement <= 10;
    }

    function applyVisibleNow(el){
        const prefersReduced=window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        const rect=el.getBoundingClientRect();
        const vw=window.innerWidth||document.documentElement.clientWidth;
        const vh=window.innerHeight||document.documentElement.clientHeight;
        const inView = rect.bottom>=0 && rect.right>=0 && rect.top<=vh && rect.left<=vw;
        if(inView){
            if(!prefersReduced){
                const idx=Number(el.dataset.rowIndex||0);
                const groupSize=parseInt(getComputedStyle(document.documentElement).getPropertyValue('--row-stagger-group-size'))||8;
                const stepMs=parseTimeVar('--row-stagger-step',40);
                el.style.setProperty('--row-delay',`${(idx%groupSize)*stepMs}`);
            }
            el.classList.add('is-visible');
            if(rowObserver) rowObserver.unobserve(el);
        }
    }

    let rowObserver=null;
    function ensureRowObserver(){
        if(rowObserver) return rowObserver;
        // One observer owns the feed's animation lifecycle. Look up the current
        // table on resize so rerenders neither retain old rows nor add handlers.
        window.addEventListener("resize", () => {
            const table = document.getElementById("eventsTable");
            if (table) revealVisibleRowsImmediately(table);
        }, { passive: true });
        const prefersReduced=window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        rowObserver=new IntersectionObserver((entries,io)=>{
            entries.forEach(entry=>{
                const el=entry.target;
                if(entry.isIntersecting){
                    if(!prefersReduced){
                        const idx=Number(el.dataset.rowIndex||0);
                        const groupSize=parseInt(getComputedStyle(document.documentElement).getPropertyValue('--row-stagger-group-size'))||8;
                        const stepMs=parseTimeVar('--row-stagger-step',40);
                        el.style.setProperty('--row-delay',`${(idx%groupSize)*stepMs}`);
                    }
                    el.classList.add('is-visible');
                    io.unobserve(el);
                }
            });
        },{
            root:null,
            rootMargin:'0px',
            threshold:0
        });
        return rowObserver;
    }

    function revealVisibleRowsImmediately(container){
        container.querySelectorAll('.row-appear:not(.is-visible)').forEach(applyVisibleNow);
    }

    function revealNewRows(rows){
        if (!rows.length) return;
        if (prefersReducedMotion() || typeof IntersectionObserver !== 'function') {
            rows.forEach(row => row.classList.add('is-visible'));
            return;
        }
        const observer = ensureRowObserver();
        rows.forEach(row => observer.observe(row));
        requestAnimationFrame(() => rows.forEach(row => {
            if (row.isConnected && !row.classList.contains('is-visible')) applyVisibleNow(row);
        }));
    }

    // The line and its words are already drawn. Only the medal moves as it
    // first enters the visible part of the profile.
    let profileObserver=null;
    function watchProfileArrivals(table){
        profileObserver?.disconnect();
        const rows=[...table.querySelectorAll('tr.main-row:not(.is-visible)')];
        rows.forEach(row => row.classList.add('is-visible'));
        if (prefersReducedMotion() || typeof IntersectionObserver !== 'function' || typeof table.animate !== 'function') return;
        profileObserver=new IntersectionObserver((entries, observer) => {
            for (const {target, isIntersecting} of entries) {
                if (!isIntersecting) continue;
                observer.unobserve(target);
                target.animate([{transform:'scale(.65)'}, {transform:'scale(1)'}],
                    {duration:240, easing:'cubic-bezier(0.34, 1.4, 0.64, 1)'});
            }
        });
        for (const row of rows) {
            const medal = row.querySelector('.event-avatar-frame');
            if (medal) profileObserver.observe(medal);
        }
    }

    function applyArrivalOrderEpsilon(rows, stepMs=1){
        const seen=new Map();
        for(const r of rows){
            if(!r.occurredAt) continue;
            const t=+new Date(r.occurredAt);
            if(!Number.isFinite(t)) continue;
            const c=seen.get(t)||0;
            if(c>0) {
                // Arrival ordering must not move a displayed date past midnight.
                r.displayOccurredAt = r.occurredAt;
                r.occurredAt = new Date(t+c*stepMs).toISOString();
            }
            seen.set(t,c+1);
        }
        return rows;
    }

    function groupBadgeBursts(rows, windowMs=60000, timeline=null){
        // Preserve arrival order within each award stream. Looking for the
        // next badge by walking the rest of the entire feed was quadratic.
        const lastByKey = new Map();
        const nextAward = new Map();
        const batch = row => row.displayOccurredAt || row.occurredAt;
        const ids = new Set(), duplicates = new Set();
        rows.forEach((row, index) => {
            if (timeline && row?.id) {
                if (ids.has(row.id)) duplicates.add(row.id);
                ids.add(row.id);
            }
            if (row?.type !== EVENT_TYPE.BadgeAward || !row.primarySlug || !row.occurredAt
                || String(row.badgeLabel || "").trim().toLowerCase() === "podcast") return;
            // In the newest-first public feed the batch has one publication
            // timestamp. The arrival tie-breaker must never join adjacent awards.
            if (timeline && (row.isSolo || !row.badgeLabel?.trim())) return;
            // A single ruling can give an athlete one badge and take away another.
            const stream = row.badgeBurstKey || row.primarySlug;
            const key = timeline ? stream + '|' + batch(row) : stream;
            if (lastByKey.has(key)) nextAward.set(lastByKey.get(key), index);
            lastByKey.set(key, index);
        });

        const out=[];
        const removed=new Set();
        for(let i=0;i<rows.length;i++){
            if(removed.has(i)) continue;
            const r=rows[i];
            if(!nextAward.has(i)){
                out.push(r);
                continue;
            }

            const t0=+new Date(r.occurredAt);
            if(!Number.isFinite(t0)){ out.push(r); continue; }
            const end=t0+windowMs;

            const idxs=[i];
            const items=[];
            if(r.badgeLabel || r.prevSlug){
                items.push({ label:r.badgeLabel||"badge", prevSlug:r.prevSlug||null, leagueCategory:r.leagueCategory||null, leagueValue:r.leagueValue||null, place:r.place??null });
            }

            for (let j = nextAward.get(i); j !== undefined; j = nextAward.get(j)) {
                if(removed.has(j)) continue;
                const x=rows[j];
                const tj=+new Date(x.occurredAt);
                if(!Number.isFinite(tj)) continue;
                if(tj>=t0 && tj<end){
                    idxs.push(j);
                    items.push({ label:x.badgeLabel||"badge", prevSlug:x.prevSlug||null, leagueCategory:x.leagueCategory||null, leagueValue:x.leagueValue||null, place:x.place??null });
                }
                if(tj>=end) break;
            }

            if(idxs.length>1){
                const uniqueLabels=[...new Set(items.map(it=>it.label).filter(Boolean))];
                const groupRow={...rows[i], isGroup:true, badgeCount:idxs.length, badges:uniqueLabels, items, occurredAt: rows[i].occurredAt};
                if (timeline) {
                    // Extracting a linked award leaves a subset, with no group URL of its own.
                    const member = timeline.linkedBadge;
                    const partial = member && member.primarySlug === r.primarySlug && member.badgeDirection === r.badgeDirection && batch(member) === batch(r)
                        && !member.isSolo && normalizeBadgeKey(member.badgeLabel) !== 'podcast';
                    groupRow.shareable = !partial && idxs.every(index => {
                        const id = rows[index].id;
                        return id && id.trim() === id && !duplicates.has(id);
                    });
                    groupRow.linkedGroup = groupRow.shareable && timeline.groupId === r.id;
                }
                out.push(groupRow);
                for(let k=1;k<idxs.length;k++) removed.add(idxs[k]);
            }else{
                out.push(r);
            }
        }
        return out;
    }

    function extractPrevSlugs(text){
        const m=/prevs\[(.*?)\]/.exec(String(text));
        if(!m) return [];
        const raw=m[1];
        if(!raw) return [];
        return raw.split(',').map(s=>String(s).trim()).filter(Boolean);
    }

    function groupAthleteBursts(rows, windowMs=60000, respectLocalDays=false){
        const eligibleTypes=new Set([EVENT_TYPE.Joined, EVENT_TYPE.NewRank, EVENT_TYPE.DonationReceived, EVENT_TYPE.BadgeAward, EVENT_TYPE.LongevitymaxxingChallengeResult, EVENT_TYPE.BecamePro, EVENT_TYPE.BiologicalAgeImproved, EVENT_TYPE.CrowdAgeTop10Change, EVENT_TYPE.AgeImprovementTop10Change, EVENT_TYPE.PhenoAgeTop10Change]);

        const timeOf=r=>{
            const t=+new Date(r && r.occurredAt ? r.occurredAt : 0);
            return Number.isFinite(t) ? t : NaN;
        };

        const out=rows.slice();

        for(let i=0;i<out.length;i++){
            const anchor=out[i];
            if(!(anchor && anchor.primarySlug && eligibleTypes.has(anchor.type) && anchor.occurredAt)) continue;

            const slug=String(anchor.primarySlug);
            const tAnchor=timeOf(anchor);
            if(!Number.isFinite(tAnchor)) continue;
            const anchorDay = respectLocalDays ? +startOfLocalDay(new Date(anchor.displayOccurredAt || anchor.occurredAt)) : null;

            const moved=[];

            for(let j=i-1;j>=0;j--){
                const r=out[j];
                // A dated timeline cannot pull tomorrow's event into yesterday's group.
                if (respectLocalDays && +startOfLocalDay(new Date(r.displayOccurredAt || r.occurredAt)) !== anchorDay) break;
                if(!(r && r.primarySlug && String(r.primarySlug)===slug && eligibleTypes.has(r.type) && r.occurredAt)) continue;

                const tj=timeOf(r);
                if(!Number.isFinite(tj)) continue;

                const diff=tj - tAnchor;
                if(diff>windowMs) break;

                moved.push(r);
                out.splice(j,1);
                i--;
            }

            if(moved.length){
                moved.reverse();
                out.splice(i,0,...moved);
                i += moved.length;
            }
        }

        return out;
    }

    function compareEventTime(a,b){
        const ta=+new Date(a.displayOccurredAt||a.occurredAt||0);
        const tb=+new Date(b.displayOccurredAt||b.occurredAt||0);
        if(!Number.isFinite(ta) && !Number.isFinite(tb)) return 0;
        if(!Number.isFinite(ta)) return -1;
        if(!Number.isFinite(tb)) return 1;
        return tb - ta || +new Date(b.occurredAt||0) - +new Date(a.occurredAt||0);
    }

    // When many athletes do the same thing on one day, the feed tells it once:
    // their portraits stand together, and the row opens to all of them.
    const CROWD_TYPES = new Set([EVENT_TYPE.Joined, EVENT_TYPE.BecamePro]);
    const CROWD_MIN = 4;
    const CROWD_FACES = 6;
    const CROWD_FACES_NARROW = 4;
    function groupDayCrowds(rows, athletes){
        const days = new Map();
        for (const r of rows) {
            if (!(r && CROWD_TYPES.has(r.type) && r.primarySlug && r.occurredAt && !r.rulingId)) continue;
            const at = new Date(r.displayOccurredAt || r.occurredAt);
            if (isNaN(at)) continue;
            const key = `${r.type}|${+startOfLocalDay(at)}`;
            if (!days.has(key)) days.set(key, []);
            days.get(key).push(r);
        }
        const crowdOf = new Map();
        for (const list of days.values()) {
            if (list.length < CROWD_MIN) continue;
            const bySlug = new Map();
            list.sort(compareEventTime);
            for (const r of list) if (!bySlug.has(String(r.primarySlug))) bySlug.set(String(r.primarySlug), r);
            if (bySlug.size < CROWD_MIN) continue;
            const members = [...bySlug.values()];
            const crowd = {
                ...list[0],
                // The earliest member names the row, so later arrivals keep its identity.
                id: members.at(-1).id,
                primarySlug: null,
                slugs: [...bySlug.keys()],
                // A newcomer's flag is part of what the roster says about them.
                crowd: members.map(m => {
                    const athlete = athletes.get(String(m.primarySlug));
                    const flag = m.type === EVENT_TYPE.Joined ? (athlete?.Flag ?? athlete?.flag ?? '') : undefined;
                    return { id: m.id, slug: String(m.primarySlug), flag };
                })
            };
            // A second record for the same person is still its own highlight.
            members.forEach(r => crowdOf.set(r, crowd));
        }
        if (!crowdOf.size) return rows;
        const out = [], placed = new Set();
        for (const r of rows) {
            const crowd = crowdOf.get(r);
            if (!crowd) out.push(r);
            else if (!placed.has(crowd)) {
                placed.add(crowd);
                out.push(crowd);
            }
        }
        return out;
    }

    function crowdFace(member, loading, shortcut){
        const pic = member.athlete && athletePic(member.athlete);
        const portrait = pic
            ? `<img class="event-crowd-face" data-lwc-image-role="athlete" src="${esc(pic)}" alt="" ${loading} decoding="async" referrerpolicy="no-referrer">`
            : `<span class="event-crowd-face avatar-fallback" data-lwc-image-role="athlete">${esc(initialsFromName(member.name))}</span>`;
        const attrs = `data-athlete-name="${esc(member.name)}" aria-hidden="true"`;
        return shortcut && member.athlete
            ? `<a href="${makeAthleteUrlFromSlug(member.slug)}" class="event-athlete-link" ${attrs} tabindex="-1" data-athlete-slug="${esc(member.slug)}" title="${esc(member.name)}">${portrait}</a>`
            : `<span ${attrs}>${portrait}</span>`;
    }

    function setFeedRowIndex(row, index){
        row.dataset.rowIndex = String(index);
        row.classList.toggle('zebra-even', index % 2 === 0);
        row.classList.toggle('zebra-odd', index % 2 !== 0);
    }

    // The feed groups by month: a month's events sit together, and a repeated
    // day's date stays quiet under the first event of that day.
    // On the Highlights page every month opens with its own heading row.
    let monthHeadingObserver=null;
    let completedMonthObserver;
    function rememberMonthSize(group) {
        if (typeof ResizeObserver !== 'function' || !CSS.supports('content-visibility', 'auto')) return;
        // Preserve the measured scroll distance while the browser skips an
        // offscreen chapter, including during a native dialog's inert update.
        completedMonthObserver ??= new ResizeObserver(entries => {
            for (const {target, contentRect} of entries) {
                completedMonthObserver.unobserve(target);
                if (!target.isConnected || !contentRect.height) continue;
                target.style.containIntrinsicBlockSize = 'auto ' + contentRect.height + 'px';
                target.style.contentVisibility = 'auto';
            }
        });
        completedMonthObserver.observe(group);
    }

    function measureMonthHeading(heading, height = heading.getBoundingClientRect().height) {
        const group = heading.parentElement;
        if (!group || group.style.getPropertyValue('--event-month-height') === `${height}px`) return;
        group.style.setProperty('--event-month-height', `${height}px`);

        // Native Tab can use the previous height as an offscreen month
        // becomes visible. Apply the new scroll margin to that target only.
        const active = document.activeElement;
        if (!group.contains(active) || heading.contains(active) || !active.matches(':focus-visible')) return;
        requestAnimationFrame(() => {
            if (active === document.activeElement && group.contains(active)) {
                active.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
            }
        });
    }
    function appendMonthHeading(table, group, month){
        const [y,m]=month.split('-').map(Number);
        const date=new Date(0);
        date.setFullYear(y,m-1,1);
        const heading=document.createElement('tr');
        heading.className='events-month-row';
        heading.dataset.month=month;
        // On the Highlights page a pinned band also opens the day calendar from wherever the reader is.
        const calendarName=table.closest('.event-board-page')?document.querySelector('.event-pulse')?.getAttribute('aria-label'):null;
        const calendarButton=calendarName?`<button type="button" class="events-month-calendar" aria-expanded="false" aria-controls="eventPulseDrop" aria-label="${esc(calendarName)}"></button>`:'';
        heading.innerHTML=`<th colspan="3" scope="rowgroup"><span class="events-month-label">${esc(date.toLocaleDateString(undefined,{calendar:'gregory',month:'long',year:'numeric'}))}</span><span class="events-day-chip" aria-hidden="true"></span>${calendarButton}</th>`;
        group._readingRows = [];
        group.appendChild(heading);
        monthHeadingObserver?.observe(heading);
        observeMonthReveal(table, heading);
    }

    // One athlete's moments of a day stand under one portrait; the sentences
    // after the first open on their verb. Their subject stays for assistive technology.
    function markAthleteRun(row, previous){
        const slug = row.dataset.primarySlug;
        const repeat = !!slug && slug === previous?.dataset.primarySlug && !!row.dataset.day && row.dataset.day === previous.dataset.day;
        row.classList.toggle('athlete-repeat', repeat);
        row.classList.remove('athlete-lead');
        previous?.classList.toggle('athlete-lead', repeat && !previous.classList.contains('athlete-repeat'));
        row.querySelectorAll('.event-sentence > .name-and-rank:first-child a, .event-sentence > .event-inline-text:first-child > .name-and-rank:first-child a')
            .forEach(link => repeat ? link.setAttribute('tabindex', '-1') : link.removeAttribute('tabindex'));
    }

    function markFeedGroups(tbody){
        const chapters=!!tbody.closest('.event-board-page');
        const profile=!!tbody.closest('#events-embed-root');
        if (chapters) monthRevealObserver?.disconnect();
        if(chapters&&typeof ResizeObserver==='function'){
        monthHeadingObserver ??= new ResizeObserver(entries => {
            for (const entry of entries) measureMonthHeading(entry.target, entry.borderBoxSize?.[0]?.blockSize);
        });
            monthHeadingObserver.disconnect();
        }
        tbody.querySelectorAll('tr.events-month-row').forEach(r=>r.remove());
        const rows=[...tbody.querySelectorAll('tr.main-row')];
        const table=tbody.closest('table');
        let group=tbody;
        let previousDay=null, previousMonth=null, previousYear=null;
        rows.forEach((r,i)=>{
            const day=r.dataset.day||'';
            const month=day.split('-').slice(0,2).join('-');
            const nextRow = rows[i+1] || (chapters ? table._feedPending?.[0]?.[0] : null);
            const nextMonth=(nextRow?.dataset.day||'').split('-').slice(0,2).join('-');
            const dayStarts=!day||day!==previousDay;
            const monthStarts=!month||month!==previousMonth;
            r.classList.toggle('day-start',dayStarts);
            r.classList.toggle('day-repeat',!dayStarts);
            r.classList.toggle('month-start',monthStarts);
            const year=Number(day.split('-')[0])||null;
            if(profile&&year&&year!==new Date().getFullYear()&&year!==previousYear)
                r.dataset.year=new Intl.DateTimeFormat(undefined,{calendar:'gregory',year:'numeric'}).formatToParts(new Date(year,0)).find(part=>part.type==='year')?.value||year;
            else delete r.dataset.year;
            r.classList.toggle('month-end',!month||nextMonth!==month);
            if(chapters&&monthStarts){
                if(i>0){
                    group=document.createElement('tbody');
                    table.appendChild(group);
                }
                if(month) group.dataset.month=month;
                else delete group.dataset.month;
            }
            if(chapters&&monthStarts&&month){
                appendMonthHeading(table, group, month);
            }
            if(chapters){
                markAthleteRun(r, rows[i-1]);
                const details=r.nextElementSibling?.classList.contains('details-row')?r.nextElementSibling:null;
                if (day) group._readingRows.push(r);
                group.appendChild(r);
                if(details) group.appendChild(details);
                if (r.classList.contains('month-end')) rememberMonthSize(group);
            }
            previousDay=day;
            previousMonth=month;
            previousYear=year;
        });
        if (chapters) queueMonthHandoff();
    }

    // ---- Living feed -------------------------------------------------------
    // The feed behaves like a feed: re-renders keep surviving rows in place and
    // glide them to their new positions, new moments drop in at the top, gone
    // ones fade out, /events grows in chunks behind settling skeletons, months
    // reveal as they arrive and hand the sticky band to the next month, names
    // preview their athlete and the portrait carries over into the profile.
    const FEED_CHUNK = 40;
    const HISTORY_BATCH_SIZE = 3;
    const FEED_EASE = 'cubic-bezier(0.2, 0, 0, 1)';
    const FEED_SEEN_KEY = 'lwcEventsSeenAt:v1:';
    const prefersReducedMotion = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    let feedAthletesIndex = new Map();
    const feedLoads = new Map();
    const feedRequests = new WeakMap();

    function readSeenAt(mode){
        try { return Number(window.localStorage.getItem(FEED_SEEN_KEY + mode)) || 0; } catch(_) { return 0; }
    }
    function writeSeenAt(mode, ms){
        try { if (ms > readSeenAt(mode)) window.localStorage.setItem(FEED_SEEN_KEY + mode, String(ms)); } catch(_) {}
    }

    function captureFeedRows(table, nextIds, animate = true){
        const rows = [...table.querySelectorAll('tr.main-row[data-event-id]')];
        if (!rows.length) return null;
        const vh = window.innerHeight || document.documentElement.clientHeight;
        const positions = new Map();
        const ghosts = [];
        let anchor = null;
        rows.forEach(row => {
            const rect = row.getBoundingClientRect();
            const onscreen = rect.bottom > 0 && rect.top < vh && rect.height > 0;
            positions.set(row.dataset.eventId, { top: rect.top, onscreen });
            if (onscreen && !anchor && rect.top >= 0) anchor = { id: row.dataset.eventId, top: rect.top };
            if (animate && onscreen && nextIds && !nextIds.has(row.dataset.eventId)) ghosts.push(makeExitGhost(table, row, rect));
        });
        return { positions, ghosts, anchor, rendered: rows.length };
    }

    // A departing row leaves as a copy laid over its old place, so the rows
    // that stay can already slide into the gap beneath it.
    function makeExitGhost(table, row, rect){
        const ghost = document.createElement('div');
        ghost._feedHost = table.closest('#events-root-index') || document.body;
        ghost.className = 'events-exit-ghost';
        if (table.closest('.event-board-page')) ghost.classList.add('event-board-page');
        ghost.setAttribute('aria-hidden', 'true');
        ghost.inert = true;
        const board = document.createElement('div');
        board.className = 'events-board';
        const ghostTable = document.createElement('table');
        const colgroup = table.querySelector('colgroup');
        if (colgroup) ghostTable.appendChild(colgroup.cloneNode(true));
        const body = document.createElement('tbody');
        const clone = row.cloneNode(true);
        clone.removeAttribute('data-event-id');
        clone.querySelectorAll('[id]').forEach(el => el.removeAttribute('id'));
        body.appendChild(clone);
        ghostTable.appendChild(body);
        board.appendChild(ghostTable);
        ghost.appendChild(board);
        Object.assign(ghost.style, {
            left: `${rect.left + window.scrollX}px`,
            top: `${rect.top + window.scrollY}px`,
            width: `${rect.width}px`,
            height: `${rect.height}px`
        });
        return ghost;
    }

    function settleFeedRerender(table, previous, newIds, animate = true){
        const reduced = !animate || prefersReducedMotion() || document.hidden;
        // Keep the reader's place: the row they were looking at stays put even
        // when something new lands above it.
        if (previous.anchor && window.scrollY > 120) {
            const row = table.querySelector(`tr.main-row[data-event-id="${CSS.escape(previous.anchor.id)}"]`);
            if (row) {
                const delta = row.getBoundingClientRect().top - previous.anchor.top;
                if (Math.abs(delta) > 1) window.scrollBy({ top: delta, behavior: 'instant' });
            }
        }
        const vh = window.innerHeight || document.documentElement.clientHeight;
        let arrivals = 0;
        const measured = Array.from(table.querySelectorAll('tr.main-row[data-event-id]'), row => ({
            row, before: previous.positions.get(row.dataset.eventId), rect: row.getBoundingClientRect()
        }));
        // Retained rows must not replay their reveal. Apply that state together;
        // flushing each row separately stalls refreshes of a long feed.
        const unrevealed = measured.filter(({ row, before }) => before && !row.classList.contains('is-visible'));
        if (unrevealed.length) {
            unrevealed.forEach(({ row }) => {
                row.style.transition = 'none';
                row.classList.add('is-visible');
            });
            void table.offsetWidth;
            unrevealed.forEach(({ row }) => row.style.removeProperty('transition'));
        }
        measured.forEach(({ row, before, rect }) => {
            const onscreen = rect.bottom > 0 && rect.top < vh;
            if (before) {
                const dy = before.top - rect.top;
                if (!reduced && onscreen && Math.abs(dy) > 1 && typeof row.animate === 'function') {
                    row.animate([{ transform: `translateY(${dy}px)` }, { transform: 'none' }], { duration: 300, easing: FEED_EASE });
                }
            } else if (newIds.has(row.dataset.eventId) && onscreen) {
                markArrival(row, arrivals++ * 70, reduced);
            }
        });
        previous.ghosts.forEach(ghost => {
            if (reduced) return;
            ghost._feedHost.appendChild(ghost);
            const parent = ghost.offsetParent;
            if (parent && parent !== document.body) {
                const origin = parent.getBoundingClientRect();
                ghost.style.left = `${parseFloat(ghost.style.left) - origin.left - window.scrollX - parent.clientLeft + parent.scrollLeft}px`;
                ghost.style.top = `${parseFloat(ghost.style.top) - origin.top - window.scrollY - parent.clientTop + parent.scrollTop}px`;
            }
            const anim = ghost.animate([
                { opacity: 1, transform: 'none' },
                { opacity: 0, transform: 'translateY(6px) scale(.985)' }
            ], { duration: 220, easing: 'cubic-bezier(0.3, 0, 1, 1)', fill: 'forwards' });
            anim.finished.catch(() => {}).finally(() => ghost.remove());
        });
    }

    function markArrival(row, delayMs, reduced){
        row.classList.add('is-visible');
        window.LwcBadges?.celebrate(row);
        if (reduced) return;
        row.style.setProperty('--arrival-delay', `${delayMs}ms`);
        row.classList.add('is-arriving');
        const done = () => {
            row.classList.remove('is-arriving');
            row.style.removeProperty('--arrival-delay');
        };
        window.setTimeout(done, 1900 + delayMs);
    }

    // Months arrive as the reader reaches them.
    let monthRevealObserver = null;
    function observeMonthReveal(table, heading){
        // Reading position is useful with or without reveal animations.
        watchMonthHandoff(table);
        const revealed = table._revealedMonths || (table._revealedMonths = new Set());
        if (revealed.has(heading.dataset.month) || prefersReducedMotion() || typeof IntersectionObserver !== 'function') {
            // A rebuilt band of a month already shown stays still.
            heading.classList.add('is-revealed', 'is-settled');
            return;
        }
        monthRevealObserver ??= new IntersectionObserver(entries => entries.forEach(entry => {
            if (!entry.isIntersecting) return;
            const row = entry.target;
            row.classList.add('is-revealed');
            row.closest('table')?._revealedMonths?.add(row.dataset.month);
            monthRevealObserver.unobserve(row);
        }), { rootMargin: '0px 0px -8% 0px' });
        monthRevealObserver.observe(heading);
    }

    // The pinned month band hands over to the next one: it is marked as pinned,
    // and fades back as the next month pushes it out.
    let monthHandoffWatching = false;
    let queueMonthHandoff = () => {};
    // The end of each chapter (and each story inside it) increases down the page.
    function firstEndingAfter(items, line) {
        let low = 0, high = items.length, match;
        while (low < high) {
            const mid = Math.floor((low + high) / 2);
            const item = items[mid];
            const part = item._feedDetails && item.classList.contains('is-open') ? item._feedDetails : item;
            const box = part.getBoundingClientRect();
            if (box.bottom > line) {
                match = { item, part, box };
                high = mid;
            } else low = mid + 1;
        }
        return match;
    }

    function readingPlace(story, heading, bandBottom, lineHeight, stickyTop) {
        if (!story) return null;
        // Reuse the measured end unless the reader is still on the title.
        // The title and the text below it wrap by different amounts.
        let { part, box } = story;
        if (part !== story.item && box.top > bandBottom + lineHeight) {
            part = story.item;
            box = part.getBoundingClientRect();
        }
        if (!box.height) return null;
        return {
            part, heading, scrollY, innerWidth, lineHeight, stickyTop,
            active: document.activeElement, fraction: (bandBottom - box.top) / box.height
        };
    }

    function restoreReadingPlace(place, stickyTop, lineHeight) {
        const { part, heading, fraction } = place;
        if (!scrollY || !part.isConnected || part.parentElement !== heading.parentElement) return false;
        const active = document.activeElement;
        // A pinned story and the calendar can have different days. The calendar
        // follows the viewport, so restoring the story won't hide its focused day.
        if (active?.closest('dialog, [role=dialog]')) return false;
        if (!active?.closest('.event-pulse') && (active !== place.active ||
            (active?.matches(':focus-visible') && !part.contains(active)))) return false;

        // A deliberate scroll takes precedence. The browser can also
        // clamp a shorter page or keep a focused link in view.
        if (place.scrollY !== scrollY && place.innerWidth === innerWidth) {
            const clamped = scrollY < place.scrollY && scrollY + innerHeight >= document.documentElement.scrollHeight - 1;
            if (!clamped && !part.contains(active)) return false;
        }
        const box = part.getBoundingClientRect();
        if (!box.height) return false;
        // Keep the reading line inside the same story even if it got shorter.
        const offset = Math.max(1 - lineHeight, Math.min(box.height * fraction, box.height - lineHeight - 1));
        const delta = box.top + offset - stickyTop - heading.getBoundingClientRect().height;
        if (Math.abs(delta) <= 1) return false;
        const before = scrollY;
        window.scrollBy({ top: delta, behavior: 'instant' });
        return scrollY !== before;
    }

    function watchMonthHandoff(table){
        if (monthHandoffWatching) return;
        monthHandoffWatching = true;
        let frame = 0;
        let lastRow = null;
        let lastHeading = null;
        let readingLink = false;
        let place = null;
        let resized = false;
        const update = () => {
            frame = 0;
            const first = table.tBodies[0]?.firstElementChild;
            const monthStyle = first?.classList.contains('events-month-row') ? getComputedStyle(first) : null;
            const stickyTop = parseFloat(monthStyle?.top) || 0;
            const lineHeight = parseFloat(monthStyle?.lineHeight) || 1;
            // A queued update can see the new text size before the resize
            // observer runs. The site header can finish fitting a frame later.
            if (place && !readingLink && (resized || place.innerWidth !== innerWidth ||
                place.lineHeight !== lineHeight || place.stickyTop !== stickyTop) &&
                restoreReadingPlace(place, stickyTop, lineHeight)) {
                place.scrollY = scrollY;
                queue();
                return;
            }
            resized = false;
            const month = firstEndingAfter(table.tBodies, stickyTop);
            const group = month?.item;
            const bounds = month?.box;
            const heading = bounds?.top <= stickyTop && group.firstElementChild?.classList.contains('events-month-row')
                ? group.firstElementChild : null;
            const band = heading?.getBoundingClientRect();
            // Once less than a line remains below the band, follow the next
            // readable story. An open story includes its expanded details.
            const story = band && firstEndingAfter(group._readingRows, band.bottom + lineHeight);
            const current = band ? story?.item ?? group._readingRows.at(-1) : null;
            place = readingPlace(story, heading, band?.bottom, lineHeight, stickyTop);
            // The card and its focused target can be months away from the first
            // readable row, especially when the jump leaves neighbours in view.
            const atTop = !heading && group === table.tBodies[0];
            const linked = table._sharedDay && document.activeElement?.id === 'linked-highlight'
                ? document.activeElement.getBoundingClientRect() : null;
            // Moving focus into the calendar must not switch away from a linked
            // day when more rows arrive. Resume following as soon as the reader moves on.
            if (linked) readingLink = linked.bottom > (band?.bottom ?? stickyTop) && linked.top < innerHeight;
            else if (readingLink && (current !== lastRow ||
                !heading?.querySelector('.events-month-calendar:is(:focus, [aria-expanded="true"])'))) readingLink = false;
            const sharedDay = atTop || readingLink ? table._sharedDay : null;
            const readingDay = sharedDay || current?.dataset.day || (atTop ? group?._readingRows?.[0]?.dataset.day : null);
            window.highlightsCalendar?.setReadingDay(readingDay, !!current);
            if (lastHeading !== heading && lastHeading) {
                lastHeading.classList.remove('is-pinned');
                lastHeading.style.removeProperty('--handoff');
                const chip = lastHeading.querySelector('.events-day-chip');
                chip.replaceChildren();
                delete chip.dataset.day;
            }
            lastHeading = heading;
            if (heading) {
                heading.classList.add('is-pinned');
                const h = band.height || 40;
                const handoff = Math.min(1, Math.max(0, 1 - (bounds.bottom - stickyTop - h) / (h * 1.5))).toFixed(2);
                if (heading.style.getPropertyValue('--handoff') !== handoff) heading.style.setProperty('--handoff', handoff);
                const chip = heading.querySelector('.events-day-chip');
                if (!current && chip.hasChildNodes()) {
                    chip.replaceChildren();
                    delete chip.dataset.day;
                } else if (current && chip.dataset.day !== current.dataset.day) {
                    const previous = chip.dataset.day;
                    const direction = lastRow && (lastRow.compareDocumentPosition(current) & Node.DOCUMENT_POSITION_PRECEDING) ? -1 : 1;
                    chip.dataset.day = current.dataset.day;
                    const number = document.createElement('span');
                    number.textContent = current.querySelector('.event-date-day')?.textContent || '';
                    chip.replaceChildren(number);
                    if (previous && !prefersReducedMotion()) {
                        number.animate([
                            { transform: `translateY(${direction * 100}%)`, opacity: 0 },
                            { transform: 'none', opacity: 1 }
                        ], { duration: 220, easing: FEED_EASE });
                    }
                }
            }
            window.highlightsCalendar?.followBand?.(heading, band);
            if (lastRow !== current) {
                lastRow?.classList.remove('is-current-day');
                lastRow = current;
            }
            current?.classList.toggle('is-current-day', true);
        };
        const queue = () => { if (!frame && !document.hidden) frame = requestAnimationFrame(update); };
        const stop = () => {
            cancelAnimationFrame(frame);
            frame = 0;
            place = null;
            document.querySelectorAll('.events-day-chip').forEach(chip => chip.getAnimations({ subtree: true }).forEach(animation => animation.cancel()));
        };
        queueMonthHandoff = queue;
        window.addEventListener('scroll', queue, { passive: true });
        window.addEventListener('resize', () => {
            // The browser may adjust scrollY when the viewport narrows.
            // Use that position as the baseline for any later navigation.
            if (place && place.innerWidth !== innerWidth) {
                place.innerWidth = innerWidth;
                place.scrollY = scrollY;
                resized = true;
            }
            queue();
        }, { passive: true });
        window.addEventListener('pagehide', stop);
        window.addEventListener('pageshow', queue);
        document.addEventListener('visibilitychange', () => document.hidden ? stop() : queue());
        if (typeof ResizeObserver === 'function') {
            const observer = new ResizeObserver(() => {
                resized = true;
                queue();
            });
            document.querySelectorAll('.event-board-page .events-board').forEach(board => observer.observe(board));
        }
        queue();
    }

    function updateHighlightFreshness(row, now){
        const stamp = Date.parse(row.querySelector('time[datetime]')?.getAttribute('datetime') || '');
        const age = now - stamp;
        row.classList.toggle('is-fresh', age >= 0 && age < 86400000);
    }

    // Keep one loading band behind the rows that are ready to read.
    function resetFeedMore(table){
        if (!table) return;
        completedMonthObserver?.disconnect();
        const firstMonth = table.tBodies[0];
        if (firstMonth) {
            firstMonth.style.removeProperty('content-visibility');
            firstMonth.style.removeProperty('contain-intrinsic-block-size');
        }
        table._feedPending = [];
        window.clearTimeout(table._feedMoreTimer);
        window.clearTimeout(table._feedIdleTimer);
        table._feedLoadingMore = false;
        table._feedMoreObserver?.disconnect();
        monthRevealObserver?.disconnect();
        table.querySelector('tbody.events-more')?.remove();
    }

    function appendFeedUnits(table, units){
        const more = table.querySelector('tbody.events-more');
        const now = Date.now();
        let group = more ? more.previousElementSibling : table.tBodies[table.tBodies.length - 1];
        let previous = group?.querySelector('tr.main-row:last-child') || group?.lastElementChild?.previousElementSibling?.closest('tr.main-row');
        // Extend the final month without detaching existing rows. Regrouping
        // the whole table loses focus and moves the reader during idle batches.
        units.forEach((unit, i) => {
            unit.render?.();
            const row = unit[0], day = row.dataset.day || '';
            const month = day.split('-').slice(0,2).join('-');
            const previousDay = previous?.dataset.day || '';
            const previousMonth = previousDay.split('-').slice(0,2).join('-');
            const dayStarts = !day || day !== previousDay;
            const monthStarts = !month || month !== previousMonth;
            row.classList.toggle('day-start', dayStarts);
            row.classList.toggle('day-repeat', !dayStarts);
            row.classList.toggle('month-start', monthStarts);
            const next = units[i + 1]?.[0] || table._feedPending[0]?.[0];
            row.classList.toggle('month-end', !month || month !== next?.dataset.day?.split('-').slice(0, 2).join('-'));
            row.classList.add('is-visible');
            if (monthStarts) {
                group = document.createElement('tbody');
                if (month) group.dataset.month = month;
                // Inserting a month before the band invalidates sibling selectors
                // across the table. Append at the end, then put the same band back.
                more?.remove();
                table.appendChild(group);
                if (month) appendMonthHeading(table, group, month);
            }
            markAthleteRun(row, previous);
            if (day) group._readingRows.push(row);
            updateHighlightFreshness(row, now);
            group.append(...unit);
            if (row.classList.contains('month-end')) rememberMonthSize(group);
            previous = row;
        });
        if (more && !more.isConnected) table.appendChild(more);
        window.highlightsFigures?.watch(units.map(([row]) => row));
    }

    function mountFeedMore(table, delay=1000){
        window.clearTimeout(table._feedIdleTimer);
        let more = table.querySelector('tbody.events-more');
        if (!table._feedPending?.length) {
            table._feedMoreObserver?.disconnect();
            more?.remove();
            return;
        }
        if (!more) {
            more = document.createElement('tbody');
            more.className = 'events-more';
            more.setAttribute('aria-hidden', 'true');
            more.innerHTML = buildEventSkeletonRows(3);
            table.appendChild(more);
        }
        if (document.hidden) return;
        if (typeof IntersectionObserver !== 'function') { loadFeedMore(table); return; }
        table._feedMoreObserver ??= new IntersectionObserver(entries => {
            if (entries.some(entry => entry.isIntersecting)) loadFeedMore(table);
        }, { rootMargin: '0px 0px 320px 0px' });
        table._feedMoreObserver.disconnect();
        table._feedMoreObserver.observe(more);
        // Finish mounting in quiet batches so browser Find and keyboard users
        // can reach the complete timeline without having to scroll first.
        table._feedIdleTimer = window.setTimeout(() => loadFeedMore(table), delay);
    }

    function loadFeedMore(table){
        if (table._feedLoadingMore || !table._feedPending?.length) return;
        const dialog = document.querySelector('dialog:modal');
        if (dialog) {
            table._resumeAfterDialog ??= () => {
                if (table.isConnected && !document.hidden) mountFeedMore(table);
            };
            dialog.addEventListener('close', table._resumeAfterDialog, { once: true });
            return;
        }
        table._feedLoadingMore = true;
        table._feedMoreTimer = window.setTimeout(() => {
            table._feedLoadingMore = false;
            const units = table._feedPending.splice(0, HISTORY_BATCH_SIZE);
            if (!units.length) return;
            appendFeedUnits(table, units);
            mountFeedMore(table, 65);
            queueMonthHandoff();
        }, 0);
    }

    document.addEventListener('keydown', event => {
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'f') {
            document.querySelectorAll('.event-board-page #eventsTable').forEach(table => {
                if (!table._feedPending?.length) return;
                window.clearTimeout(table._feedMoreTimer);
                table._feedLoadingMore = false;
                appendFeedUnits(table, table._feedPending.splice(0));
                mountFeedMore(table);
                table.querySelectorAll('.row-appear').forEach(row => row.classList.add('is-visible'));
            });
        }
    });
    document.addEventListener('focusin', event => {
        const table = event.target.closest?.('.event-board-page #eventsTable');
        if (!table?._feedPending?.length) return;
        const rows = [...table.querySelectorAll('tr.main-row')];
        if (rows.slice(-3).includes(event.target.closest('tr'))) loadFeedMore(table);
    });

    // Relative labels ("joined 3 days ago") follow the clock, rolling to the
    // new value instead of waiting for a reload.
    function tickRelativeLabels(root = document){
        const now = Date.now();
        root.querySelectorAll(':is(.event-board-page, #events-root-index, #events-embed-root) tr.main-row').forEach(row => updateHighlightFreshness(row, now));
        const reduced = prefersReducedMotion();
        root.querySelectorAll('.event-rel[data-rel-at]').forEach(el => {
            const next = relativeDayLabel(el.dataset.relAt);
            const current = el.dataset.relHtml ?? el.innerHTML;
            el.dataset.relHtml = next;
            if (next === current) return;
            if (reduced) { el.innerHTML = next; return; }
            el.innerHTML = `<span class="event-rel-out" aria-hidden="true">${current}</span><span class="event-rel-in">${next}</span>`;
            window.setTimeout(() => { if (el.dataset.relHtml === next) el.innerHTML = next; }, 520);
        });
    }
    let relativeTimer = 0, liveTimer = 0;
    function stopFeedClocks(){
        window.clearInterval(relativeTimer);
        window.clearInterval(liveTimer);
        relativeTimer = liveTimer = 0;
        document.querySelectorAll('#eventsTable').forEach(table => {
            window.clearTimeout(table._feedMoreTimer);
            window.clearTimeout(table._feedIdleTimer);
            table._feedLoadingMore = false;
            table._feedMoreObserver?.disconnect();
        });
        document.querySelectorAll('.event-portrait-flight, .events-exit-ghost').forEach(el => {
            el.getAnimations().forEach(animation => animation.cancel());
            el.remove();
        });
        document.querySelectorAll('.is-lifted').forEach(el => el.classList.remove('is-lifted'));
    }
    function startFeedClocks(){
        if (document.hidden || relativeTimer) return;
        relativeTimer = window.setInterval(tickRelativeLabels, 60000);
        liveTimer = window.setInterval(refreshLiveFeeds, 90000);
        document.querySelectorAll('.event-board-page #eventsTable').forEach(table => mountFeedMore(table));
        tickRelativeLabels();
    }
    document.addEventListener('visibilitychange', () => {
        if (document.hidden) stopFeedClocks();
        else { startFeedClocks(); refreshLiveFeeds(); }
    });
    window.addEventListener('pagehide', stopFeedClocks);

    // A delayed return or a long reveal must yield to a new choice.
    function watchFeedJump() {
        const jump = new AbortController();
        for (const type of ['wheel', 'touchstart', 'pointerdown', 'keydown', 'popstate', 'pagehide'])
            window.addEventListener(type, () => jump.abort(), { passive: true, capture: true, signal: jump.signal });
        return jump;
    }

    // A cold Back needs the same open stories and mounted extent as the
    // page it left so native scroll restoration has room to work.
    const historyFeedKey = table => table.closest('#events-root-index') ? 'home'
        : table.closest('.event-board-page') ? 'events' : null;

    // The pinned month and the site header take part of the viewport.
    function storyPosition(link) {
        const band = link?.closest('.event-board-page tbody')?.firstElementChild;
        if (!band?.classList.contains('events-month-row')) return;
        const top = parseFloat(getComputedStyle(band).top) + band.getBoundingClientRect().height;
        const box = link.getBoundingClientRect();
        const room = innerHeight - top - box.height;
        if (room > 0 && box.height) return { offset: box.top - top, room };
    }

    // Capture the outgoing link before the browser blurs it.
    window.lwcReadingState?.capture('lwcEventFeeds', active => {
        const box = storyPosition(active);
        const position = box && box.offset >= 0 && box.offset <= box.room
            ? { width: innerWidth, fraction: box.offset / box.room } : null;
        const feeds = {};
        document.querySelectorAll('#events-root-index #eventsTable, .event-board-page #eventsTable').forEach(table => {
            const rows = [...table.querySelectorAll('tr.main-row')];
            const focusedRow = active?.closest('tr');
            const mainRow = focusedRow?.classList.contains('details-row') ? focusedRow.previousElementSibling : focusedRow;
            feeds[historyFeedKey(table)] = {
                rendered: rows.length,
                height: table.closest('.events-board').getBoundingClientRect().height,
                expanded: rows.filter(row => row.classList.contains('is-open')).map(row => row.dataset.eventId),
                focus: rows.includes(mainRow) ? {
                    eventId: mainRow.dataset.eventId, details: focusedRow !== mainRow,
                    href: active.getAttribute('href'), label: active.getAttribute('aria-label') || active.textContent,
                    position,
                    index: [...focusedRow.querySelectorAll('a, button')].indexOf(active)
                } : null
            };
        });
        return Object.keys(feeds).length ? feeds : null;
    });
    const savedFeeds = window.lwcReadingState?.restored?.lwcEventFeeds;
    if (savedFeeds) {
        document.querySelectorAll('#events-root-index #eventsTable, .event-board-page #eventsTable').forEach(table => {
            const saved = savedFeeds[historyFeedKey(table)];
            if (saved?.height > 0) {
                if (saved.focus) table._returnJump = watchFeedJump();
                const board = table.closest('.events-board');
                board.style.minHeight = `${saved.height}px`;
                board.setAttribute('data-history-loading', '');
            }
        });
    }
    window.addEventListener('pageshow', startFeedClocks);
    window.matchMedia('(prefers-reduced-motion: reduce)').addEventListener('change', event => {
        if (!event.matches) return;
        rowObserver?.disconnect();
        profileObserver?.disconnect();
        monthRevealObserver?.disconnect();
        document.querySelectorAll('.events-board .row-appear').forEach(row => row.classList.add('is-visible'));
        document.querySelectorAll('.events-month-row').forEach(row => row.classList.add('is-revealed', 'is-settled'));
        document.querySelectorAll('.events-board .main-row, #events-embed-root .event-avatar-frame, .events-day-chip > span, .event-athlete-preview, .event-portrait-flight, .events-exit-ghost').forEach(el => {
            el.getAnimations().forEach(animation => animation.cancel());
            el.classList.remove('is-arriving', 'is-launching');
            if (el.matches('.event-portrait-flight, .events-exit-ghost')) el.remove();
        });
        document.querySelectorAll('.is-lifted').forEach(el => el.classList.remove('is-lifted'));
        tickRelativeLabels();
    });

    // New moments find their way in while the page is open.
    let lastLiveRefresh = Date.now();
    function refreshLiveFeeds(force=false){
        if (document.hidden || (!force && Date.now() - lastLiveRefresh < 60000)) return;
        if (athletePreview.isOpen() || athletePreview.isPressing()) return;
        lastLiveRefresh = Date.now();
        feedLoads.forEach((args, key) => {
            const root = document.getElementById(key);
            const board = key === 'events-root' ? root : root?.querySelector('.events-board');
            if (!board || board.getAttribute('aria-busy') === 'true' || board.querySelector('.events-recovery')) return;
            const run = () => window.loadEventsTable(args[0], args[1], args[2], args[3], { ...(args[4] || {}), live: true });
            if (key !== 'events-root' && typeof window.callScoped === 'function') window.callScoped(key, run);
            else run();
        });
    }
    startFeedClocks();
    window.refreshEventsFeed = () => refreshLiveFeeds(true);

    function slugFromAthleteLink(link){
        if (link.dataset.athleteSlug) return link.dataset.athleteSlug;
        const match = /\/athlete\/([^/?#]+)/i.exec(link.getAttribute('href') || '');
        if (!match) return '';
        try { return slugifyLocal(normalizeLinkId(decodeURIComponent(match[1]))); } catch(_) { return ''; }
    }

    // Hovering (or pressing and holding) a name previews the athlete.
    const athletePreview = (function(){
        // The profile dialog opens a named athlete in place instead of previewing them.
        const SELECTOR = '.events-board:not(#athleteHighlights .events-board) a[href*="/athlete/"]:not(.badge-clickable):not(.placement-link)';
        let card = null, anchor = null, showTimer = 0, hideTimer = 0, pressTimer = 0, leaveTimer = 0;
        let pendingPreview = null;
        let pressing = false, pressStart = null, suppressClickFor = null;
        // Each preview records its own scroll position when it is requested.
        // Reading it during parsing would force layout of the unfinished page.
        let scrollX, scrollY;

        function rememberScroll(){
            scrollX = window.scrollX;
            scrollY = window.scrollY;
        }

        function build(){
            if (card) return card;
            card = document.createElement('div');
            card.id = 'eventAthletePreview';
            card.className = 'event-athlete-preview';
            card.setAttribute('role', 'group');
            card.hidden = true;
            card.addEventListener('pointerenter', () => window.clearTimeout(hideTimer));
            card.addEventListener('pointerleave', event => { if (event.pointerType === 'mouse') scheduleHide(); });
            card.addEventListener('click', event => {
                if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
                if (event.target.closest('.badge-class')) return;
                event.preventDefault();
                const link = anchor;
                if (link?.isConnected) link.click();
            });
            document.body.appendChild(card);
            return card;
        }

        function fill(athlete, slug, link){
            const name = athleteName(athlete) || link.textContent.trim() || slug;
            const map = lowerKeyMap(athlete || {});
            const pic = athlete ? String(athlete[map['profilepicleaderboardthumb']] || athlete[map['profilepic']] || athletePic(athlete) || '') : '';
            const placement = getCurrentPlacement(athlete);
            const meta = [athlete?.[map['flag']], athlete?.[map['division']]].map(v => String(v || '').trim()).filter(Boolean);
            const badgeList = Array.isArray(athlete?.[map['badges']]) ? athlete[map['badges']] : [];
            const badges = badgeList.slice(0, 6).map(b => {
                const bm = lowerKeyMap(b);
                return renderBadgeBubbleForLabel(b[bm['badgelabel']] || b[bm['label']] || '', athlete, b[bm['leaguecategory']] ?? null, b[bm['leaguevalue']] ?? null, b[bm['place']] ?? null, false);
            }).join('');
            const portrait = pic
                ? `<img src="${esc(pic)}" data-lwc-image-role="athlete" data-athlete-name="${esc(name)}" alt="" decoding="async" referrerpolicy="no-referrer">`
                : `<span class="avatar-fallback">${esc(initialsFromName(name))}</span>`;
            card.dataset.slug = slug;
            card.setAttribute('aria-label', name);
            card.innerHTML = `
                <span class="event-athlete-preview-band" aria-hidden="true"></span>
                <span class="event-athlete-preview-portrait">${portrait}</span>
                <a class="event-athlete-preview-name" href="${esc(makeAthleteUrlFromSlug(slug))}">${esc(name)}${placement ? ` <span class="event-athlete-preview-rank">${podiumIcon(placement)}#${placement}</span>` : ''}</a>
                ${meta.length ? `<span class="event-athlete-preview-meta">${meta.map(esc).join(' · ')}</span>` : ''}
                ${badges ? `<span class="event-athlete-preview-badges">${badges}</span>` : ''}`;
            card.querySelector('img')?.addEventListener('error', event => {
                event.target.replaceWith(Object.assign(document.createElement('span'), { className: 'avatar-fallback', textContent: initialsFromName(name) }));
            }, { once: true });
        }

        function place(link, scrollTop = 0){
            const r = link.getBoundingClientRect();
            const vw = document.documentElement.clientWidth;
            const view = window.lwcVisibleFrame?.() || { top: 0, bottom: window.innerHeight };
            const topEdge = Math.max(view.top, window.lwcPageHeaderInset?.(link) ?? 0);
            const bottomEdge = Math.min(view.bottom, window.lwcPopupBottom?.(link) ?? view.bottom);
            card.style.maxHeight = '';
            card.classList.remove('is-compact');
            const belowRoom = bottomEdge - r.bottom - 18, aboveRoom = r.top - topEdge - 18;
            const shortOnSpace = card.offsetHeight > Math.max(belowRoom, aboveRoom);
            const beside = topEdge > view.top && shortOnSpace
                ? window.lwcPopupLeftBeside?.(r, card.offsetWidth, 10, 8) ?? null : null;
            if (shortOnSpace && beside === null && (topEdge > view.top || window.frameElement?.closest('#detailsModal'))) {
                // Keep the facts beside the portrait when neither vertical space fits the full band.
                card.classList.add('is-compact');
            }
            const height = card.offsetHeight;
            const below = height <= belowRoom || belowRoom >= aboveRoom;
            const slot = below ? belowRoom : aboveRoom;
            const room = bottomEdge - topEdge - 16;
            // On a short phone neither slot may fit even the compact card. Use the clear area for reading.
            const useFullHeight = beside !== null || (bottomEdge < view.bottom && height > slot && card.classList.contains('is-compact'));
            card.style.maxHeight = `${Math.max(0, useFullHeight ? room : Math.min(room, Math.max(48, slot)))}px`;
            const cw = card.offsetWidth, ch = card.offsetHeight;
            // Measuring the unconstrained card temporarily clears its scroll range.
            card.scrollTop = scrollTop;
            const left = beside ?? Math.min(Math.max(8, r.left + Math.min(r.width, 160) / 2 - cw / 2), vw - cw - 8);
            const preferredTop = beside !== null ? r.top + (r.height - ch) / 2 : below ? r.bottom + 10 : r.top - 10 - ch;
            const top = Math.max(topEdge + 8, Math.min(preferredTop, bottomEdge - ch - 8));
            card.dataset.side = beside !== null ? 'beside' : below ? 'below' : 'above';
            card.style.left = `${Math.round(left)}px`;
            card.style.top = `${Math.round(top)}px`;
            card.style.setProperty('--preview-origin-x', `${Math.round(Math.min(Math.max(r.left + Math.min(r.width, 160) / 2 - left, 24), cw - 24))}px`);
        }

        function show(link){
            window.clearTimeout(showTimer);
            pendingPreview = null;
            if (!link.isConnected || document.hidden) return;
            rememberScroll();
            const slug = slugFromAthleteLink(link);
            const athlete = slug ? feedAthletesIndex.get(slug) : null;
            if (!athlete) return;
            build();
            window.clearTimeout(hideTimer);
            window.clearTimeout(leaveTimer);
            if (anchor && anchor !== link) anchor.removeAttribute('aria-controls');
            anchor = link;
            if (card.dataset.slug !== slug || card.hidden) fill(athlete, slug, link);
            const wasHidden = card.hidden;
            card.hidden = false;
            card.classList.remove('is-leaving');
            place(link);
            link.setAttribute('aria-controls', card.id);
            if (wasHidden && !prefersReducedMotion()) {
                card.classList.remove('is-entering');
                void card.offsetWidth;
                card.classList.add('is-entering');
            }
        }

        function hide(immediate=false){
            window.clearTimeout(showTimer);
            pendingPreview = null;
            window.clearTimeout(hideTimer);
            window.clearTimeout(leaveTimer);
            cancelPress();
            if (!card || card.hidden) { anchor = null; return; }
            if (card.contains(document.activeElement)) anchor?.focus({ preventScroll: true });
            window.clearTimeout(showTimer);
            pendingPreview = null;
            anchor?.removeAttribute('aria-controls');
            anchor = null;
            if (immediate || prefersReducedMotion()) { card.hidden = true; card.classList.remove('is-entering', 'is-leaving'); return; }
            card.classList.remove('is-entering');
            card.classList.add('is-leaving');
            leaveTimer = window.setTimeout(() => { if (card.classList.contains('is-leaving')) { card.hidden = true; card.classList.remove('is-leaving'); } }, 130);
        }

        function scheduleShow(link, delay, keyboard=false){
            rememberScroll();
            window.clearTimeout(showTimer);
            window.clearTimeout(hideTimer);
            pendingPreview = null;
            if (anchor === link && card && !card.hidden) return;
            pendingPreview = { link, keyboard };
            showTimer = window.setTimeout(() => show(link), card && !card.hidden ? 60 : delay);
        }
        function scheduleHide(){
            // Scrolling a newly focused link into view can also move the pointer
            // away from it. Keyboard intent survives that incidental pointerout.
            if (pendingPreview?.keyboard && pendingPreview.link === document.activeElement) return;
            window.clearTimeout(showTimer);
            pendingPreview = null;
            window.clearTimeout(hideTimer);
            hideTimer = window.setTimeout(() => {
                // The profile can own this badge's open dialog in its parent
                // document. Keep the preview and its return-focus target alive.
                if (card?.querySelector('.badge-class[aria-expanded="true"]')) return;
                if (!card?.contains(document.activeElement) && !card?.matches(':hover') && !document.querySelector('.badge-tip:not([hidden]):hover')) hide();
            }, 160);
        }

        document.addEventListener('pointerover', event => {
            if (event.pointerType !== 'mouse') return;
            const link = event.target.closest?.(SELECTOR);
            if (link) scheduleShow(link, 280);
        });
        document.addEventListener('pointerout', event => {
            if (event.pointerType !== 'mouse') return;
            const link = event.target.closest?.(SELECTOR);
            if (link && !link.contains(event.relatedTarget) && !card?.contains(event.relatedTarget)) scheduleHide();
        });
        document.addEventListener('focusin', event => {
            if (card?.contains(event.target)) { window.clearTimeout(hideTimer); return; }
            const link = event.target.closest?.(SELECTOR);
            if (link && link.matches(':focus-visible')) scheduleShow(link, 450, true);
        });
        document.addEventListener('focusout', event => {
            if (event.target.closest?.(SELECTOR) || card?.contains(event.target)) scheduleHide();
        });
        document.addEventListener('pointerdown', event => {
            if (card && !card.hidden && !card.contains(event.target) && !event.target.closest?.(SELECTOR)) hide();
            if (event.pointerType === 'mouse') return;
            suppressClickFor = null;
            const link = event.target.closest?.(SELECTOR);
            if (!link) return;
            rememberScroll();
            pressing = true;
            pressStart = { x: event.clientX, y: event.clientY };
            window.clearTimeout(pressTimer);
            pressTimer = window.setTimeout(() => {
                pressing = false;
                show(link);
                if (anchor === link) suppressClickFor = link;
            }, 420);
        }, { passive: true });
        const cancelPress = () => { pressing = false; window.clearTimeout(pressTimer); };
        document.addEventListener('pointerup', cancelPress, { passive: true });
        document.addEventListener('pointercancel', () => { cancelPress(); suppressClickFor = null; }, { passive: true });
        document.addEventListener('pointermove', event => {
            if (pressing && pressStart && Math.hypot(event.clientX - pressStart.x, event.clientY - pressStart.y) > 10) cancelPress();
        }, { passive: true });
        // A long press shows the preview instead of following the link; the
        // card itself then opens the profile.
        window.addEventListener('click', event => {
            if (!suppressClickFor) return;
            const link = event.target.closest?.(SELECTOR);
            if (link === suppressClickFor) { event.preventDefault(); event.stopImmediatePropagation(); }
            suppressClickFor = null;
        }, true);
        document.addEventListener('contextmenu', event => {
            if (suppressClickFor && event.target.closest?.(SELECTOR) === suppressClickFor) event.preventDefault();
        });
        document.addEventListener('keydown', event => {
            if (!card || card.hidden) return;
            if (event.key === 'Escape' && !document.querySelector('.badge-tip:not([hidden])')) { event.preventDefault(); hide(true); }
            if (event.key !== 'Tab') return;
            const controls = [...card.querySelectorAll('a, [tabindex="0"]')];
            if (!event.shiftKey && event.target === anchor) { event.preventDefault(); controls[0]?.focus(); }
            else if (event.shiftKey && event.target === controls[0]) { event.preventDefault(); anchor?.focus(); }
            else if (!event.shiftKey && event.target === controls.at(-1)) hide(true);
        });
        function resetAfterViewportChange(){
            rememberScroll();
            const pending = pendingPreview;
            hide(true);
            // A scroll or the profile's final Highlights frame resize can arrive
            // after focus or hover. Keep only a still-targeted pending preview.
            const link = pending?.link;
            const targeted = pending?.keyboard
                ? link === document.activeElement && link.matches(':focus-visible')
                : link?.matches(':hover');
            if (link?.isConnected && targeted) {
                const bounds = link.getBoundingClientRect();
                if (bounds.bottom > 0 && bounds.top < window.innerHeight) scheduleShow(link, pending.keyboard ? 450 : 280, pending.keyboard);
            }
        }
        window.addEventListener('scroll', () => {
            // Ignore delayed notifications for a scroll already accounted for.
            if ((anchor || pendingPreview || pressing) && (scrollX !== window.scrollX || scrollY !== window.scrollY))
                resetAfterViewportChange();
        }, { passive: true });
        window.addEventListener('resize', resetAfterViewportChange, { passive: true });
        const refitOpenPreview = () => { if (anchor && !card.hidden) place(anchor, card.scrollTop); };
        window.addEventListener('lwc:sticky-header-change', refitOpenPreview);
        window.visualViewport?.addEventListener('resize', refitOpenPreview);
        document.addEventListener('visibilitychange', () => { if (document.hidden) { hide(true); suppressClickFor = null; } });
        window.addEventListener('pagehide', () => { hide(true); suppressClickFor = null; });

        return {
            isOpen: () => !!(card && !card.hidden),
            isPressing: () => pressing,
            portraitFor: slug => (card && !card.hidden && card.dataset.slug === slug) ? card.querySelector('.event-athlete-preview-portrait img') : null,
            hide
        };
    })();

    // Opening a profile from the feed: the portrait lifts out of the row and
    // carries over to where the profile's portrait appears.
    document.addEventListener('lwc:athlete-dialog-before-open', event => {
        const link = event.target;
        if (!(link instanceof Element) || !link.closest('.events-board, .shared-highlight') || link.closest('#athleteHighlights')) return;
        const slug = slugifyLocal(normalizeLinkId(event.detail?.athleteSlug || slugFromAthleteLink(link)));
        const row = link.closest('tr, .shared-highlight');
        const source = athletePreview.portraitFor(slug)
            || row?.querySelector(`.avatar-link[data-athlete-slug="${CSS.escape(slug)}"] img.avatar`)
            || (row?.dataset.primarySlug === slug ? row.querySelector('img.avatar') : null);
        const from = source?.getBoundingClientRect();
        athletePreview.hide(true);
        if (row && !prefersReducedMotion()) {
            row.classList.remove('is-launching');
            void row.offsetWidth;
            row.classList.add('is-launching');
            window.setTimeout(() => row.classList.remove('is-launching'), 700);
        }
        if (source && !prefersReducedMotion()) flyPortrait(source, from);
    });

    function flyPortrait(img, from=img.getBoundingClientRect()){
        if (!from.width || !(img.currentSrc || img.src)) return;
        const ghost = document.createElement('img');
        ghost.src = img.currentSrc || img.src;
        ghost.alt = '';
        ghost.className = 'event-portrait-flight';
        ghost.setAttribute('aria-hidden', 'true');
        Object.assign(ghost.style, { left: `${from.left}px`, top: `${from.top}px`, width: `${from.width}px`, height: `${from.height}px` });
        document.body.appendChild(ghost);
        img.classList.add('is-lifted');
        requestAnimationFrame(() => requestAnimationFrame(() => {
            if (!ghost.isConnected || document.hidden || prefersReducedMotion()) { ghost.remove(); img.classList.remove('is-lifted'); return; }
            const target = document.getElementById('modalProfilePic');
            let to = target && target.getClientRects().length ? target.getBoundingClientRect() : null;
            if (!to || to.width < 8 || to.bottom < 0 || to.top > window.innerHeight) {
                const size = Math.min(window.innerWidth, window.innerHeight) * .26;
                to = { left: window.innerWidth / 2 - size / 2, top: window.innerHeight * .2, width: size, height: size };
            }
            const dx = to.left + to.width / 2 - (from.left + from.width / 2);
            const dy = to.top + to.height / 2 - (from.top + from.height / 2);
            const scale = Math.max(1, to.width / from.width);
            const end = `translate(${dx}px, ${dy}px) scale(${scale})`;
            const anim = ghost.animate([
                { transform: 'none', opacity: 1, offset: 0 },
                { transform: `translate(${dx * .5}px, ${dy * .5 - 24}px) scale(${1 + (scale - 1) * .55})`, opacity: 1, offset: .5 },
                { transform: end, opacity: 1, offset: .82 },
                { transform: end, opacity: 0, offset: 1 }
            ], { duration: 460, easing: FEED_EASE, fill: 'forwards' });
            anim.finished.catch(() => {}).finally(() => { ghost.remove(); img.classList.remove('is-lifted'); });
        }));
    }

    // Compute display dependencies once per athlete in this directory response.
    // Historical badge tooltips also depend on which badges the athlete still holds.
    function feedAthleteSnapshot(athletes){
        const cache = new Map();
        return slug => {
            if (!cache.has(slug)) {
                const athlete = athletes.get(slug);
                if (!athlete) return null;
                const keys = lowerKeyMap(athlete);
                const badges = athlete[keys.badges || keys.athletebadges || keys.awards || keys.badge];
                cache.set(slug, [athleteName(athlete), athletePic(athlete), getCurrentPlacement(athlete),
                    athletePodcastUrl(athlete), Array.isArray(badges) ? badges.filter(badge => badge && typeof badge === 'object').map(badge =>
                        [badge, window.makeTooltipFromServerBadge?.(badge, athlete)]) : []]);
            }
            return cache.get(slug);
        };
    }

    function feedRowSlugs(row){
        if (row.type !== EVENT_TYPE.CustomEvent) return row.slugs || [];
        const slugs = new Set(row.slugs);
        window.CustomEventMarkup.toPlainText(row.text, { mentionResolver: slug => {
            slugs.add(slugifyLocal(normalizeLinkId(slug)));
            return slug;
        } });
        return [...slugs];
    }

    function chapterSnapshot(rows, snapshotFor, linkNames) {
        const referenced = new Set();
        const fresh = [];
        const now = new Date();
        for (const row of rows) {
            for (const slug of feedRowSlugs(row)) referenced.add(slug);
            const age = now - Date.parse(row.displayOccurredAt || row.occurredAt);
            if (age >= 0 && age < 86400000) fresh.push(row.id);
        }
        const locale = new Intl.DateTimeFormat().resolvedOptions();
        return JSON.stringify([rows, [...referenced].map(snapshotFor), linkNames,
            now.toDateString(), locale.locale, locale.timeZone, fresh]);
    }

    // A crowd header shares the first member's ID. Only the member is the destination.
    function markSharedRow(row, id, expand) {
        if (expand && row._crowdIds && !row.classList.contains('is-open')) row._setCustomEventExpanded(true);
        const target = row._crowdIds
            ? row._feedDetails.querySelector(`.event-crowd-member[data-event-id="${CSS.escape(id)}"]`)
            : row;
        // A live update can turn a single arrival into the header of a crowd.
        if (row !== target && row.id === 'linked-highlight') {
            row.removeAttribute('id');
            row.removeAttribute('tabindex');
            row.classList.remove('is-linked');
        }
        if (target && target.id !== 'linked-highlight') {
            target.id = 'linked-highlight';
            target.tabIndex = -1;
        }
        target?.classList.add('is-linked');
        return target;
    }

    function linkSharedDate(date, row, id, reveal) {
        if (!row) {
            date.removeAttribute('href');
            date.onclick = null;
            return;
        }
        const time = date.querySelector('time');
        // The static preview is dated in UTC. The timeline groups by the reader's day.
        const local = new Date(time.dateTime).toLocaleDateString('en-GB', {day:'numeric', month:'long', year:'numeric'});
        if (time.textContent !== local) time.textContent = local;
        date.href = '#linked-highlight';
        date.onclick = async function navigate(event) {
            if (event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            if (!row.isConnected) {
                const ready = await reveal(row, () => date.onclick === navigate);
                if (!ready) return;
            }
            const target = markSharedRow(row, id, true);
            if (!target) return;
            if (location.hash !== date.hash) location.hash = date.hash;
            else {
                target.focus({ preventScroll: true });
                target.scrollIntoView({ block: 'start' });
            }
        };
    }

    window.addEventListener('hashchange', event => {
        if (new URL(event.oldURL).hash === '#linked-highlight' && !location.hash)
            document.querySelector('.shared-highlight-date[href]')?.focus({ preventScroll: true });
        if (location.hash === '#linked-highlight') {
            // Forward restores the scroll position, but can leave focus on the date
            // and the linked athlete inside a roster the reader closed before Back.
            const target = document.getElementById('linked-highlight');
            const panel = target?.closest('.custom-event-content[inert]');
            if (panel) {
                panel.closest('tr').previousElementSibling._setCustomEventExpanded(true);
                target.scrollIntoView({ block: 'start', behavior: 'instant' });
            }
            target?.focus({ preventScroll: true });
        }
        queueMonthHandoff();
    });

    function renderRows(rows, athletesIndex, linkNames, options){
        const tbody = options.root.querySelector("table tbody");
        const table=tbody.closest('table');
        // Reobserve only the surviving, unrevealed rows after reconciliation.
        if (!tbody.closest('#events-embed-root')) rowObserver?.disconnect();
        const chapters=!!tbody.closest('.event-board-page');
        let sharedDate = chapters && document.querySelector('.shared-highlight-date');
        const requested = options.requested;
        const requestedEventId = requested?.id;
        const homepage=!!tbody.closest('#events-root-index');
        const profile=!!tbody.closest('#events-embed-root');
        const inDialog=profile && !!(window.frameElement?.closest('#detailsModal') || tbody.closest('#detailsModal'));
        // Deferred rows must keep their own link policy even if another
        // athlete's story renders before the next chapter mounts.
        const { athletePageTargetSlug, openLinksInNewTab, allowBadgeClicks, eventBoardMarkupOptions } = options;
        const story = !!tbody.closest('#athleteHighlights');
        const prefix = (story || chapters) && athletePageTargetSlug
            ? '/events?athlete=' + encodeURIComponent(athletePageTargetSlug) + '&' : '/events?';
        const eventHref = row => prefix + (row.isGroup || row.totalBadgeCount > 1 ? 'badges=' : 'event=') + encodeURIComponent(row.id);
        if (chapters) table._joinedRows = [];
        const timelineRows = [...table.querySelectorAll('tr.main-row')];
        const restoredFeed = !profile && !timelineRows.length ? savedFeeds?.[historyFeedKey(table)] : null;
        const existingRows = new Map(timelineRows.map(row => [row.dataset.eventId, row]));
        const expandedEvents = new Set(timelineRows.filter(row => row.classList.contains('is-open')).map(row => row.dataset.eventId));
        restoredFeed?.expanded?.forEach(id => expandedEvents.add(id));
        const active = document.activeElement;
        const focusedRow = active?.closest('tr');
        const focusedMainRow = focusedRow?.classList.contains('details-row') ? focusedRow.previousElementSibling : focusedRow;
        const timelineFocus = timelineRows.includes(focusedMainRow) ? {
            eventId: focusedMainRow.dataset.eventId,
            details: focusedRow !== focusedMainRow,
            href: active.getAttribute('href'),
            label: active.getAttribute('aria-label') || active.textContent,
            index: [...focusedRow.querySelectorAll('a, button')].indexOf(active)
        } : (!active || active === document.body) && !table._returnJump?.signal.aborted ? restoredFeed?.focus : null;
        if (restoredFeed) table._returnJump?.abort();
        const nextIds = new Set((Array.isArray(rows) ? rows : []).map(r => r && r.id ? String(r.id) : '').filter(Boolean));
        const previousFeed = captureFeedRows(table, nextIds, !options?.layoutOnly);
        if (chapters) {
            for (const [id, row] of existingRows) {
                if (row._groupShare && !nextIds.has(id)) window.LwcShare?.discard(row._groupShare);
            }
        }
        // Never offer an old server-rendered snapshot after a correction.
        // The updated row remains the destination and owns the fresh share.
        if (chapters) table._sharedDay = null;
        if (sharedDate) {
            const item = requested?.group ? rows.find(row => row.linkedGroup) : requested?.item;
            const card = sharedDate.closest('.shared-highlight');
            const signature = item && JSON.stringify([item.type, item.text, item.items,
                item.slugs.map(slug => options.snapshotFor(slug)?.slice(0, 2))]);
            if (!item || (requested.group && item.badgeDirection === 'lost')
                || Date.parse(item.displayOccurredAt || item.occurredAt) !== Date.parse(sharedDate.querySelector('time').dateTime)
                || (requested.group && card.querySelectorAll('.shared-highlight-awards li').length !== item.items.length)
                || (card._eventSignature && card._eventSignature !== signature)) {
                window.LwcShare?.discard(card.querySelector('[data-lwc-share]'));
                card.remove();
                document.title = 'Highlights | Longevity World Cup';
                sharedDate = null;
            } else card._eventSignature = signature;
        }
        resetFeedMore(table);
        // Reconcile by event identity. Retained rows carry their controls and
        // open details into the new order, including across month boundaries.
        [...table.tBodies].slice(1).forEach(body=>{
            body.remove();
        });
        tbody.querySelectorAll('tr.events-month-row').forEach(row=>row.remove());
        delete tbody.dataset.month;
        tbody.style.removeProperty('--event-month-height');
        if (chapters) tbody.replaceChildren();

        if (!Array.isArray(rows) || rows.length === 0){
            tbody.innerHTML = `<tr class="events-empty-row"><td colspan="3">No events yet</td></tr>`;
            if (sharedDate) linkSharedDate(sharedDate, null);
            if (chapters) window.highlightsCalendar?.update([]);
            table.closest('.events-board').style.removeProperty('min-height');
            return;
        }

        const longestGain = chapters ? rows.reduce((max, r) => Math.max(max, yearsGained(r) || 0), 0) : 0;

        // Everyone a row names besides its own athlete carries a face.
        let rivalSubject=null;
        function renderTextWithSlugLinks(text, linkNames, athletesIndex, afterSlug){
            const s=String(text);
            const rx=/slug\[(.+?)\]/g;
            let out="", last=0, m;
            while((m=rx.exec(s))!==null){
                out += esc(s.slice(last, m.index));
                const raw=m[1];
                const key=slugifyLocal(normalizeLinkId(raw));
                const a=athletesIndex.get(key);
                const name=a?(athleteName(a)||raw):raw;
                const href=a?makeAthleteUrlFromSlug(raw):"";

                const isSelf = athletePageTargetSlug && key===athletePageTargetSlug;
                const shouldLink = !!href && !isSelf && (linkNames || openLinksInNewTab);
                const modalAttrs = (!openLinksInNewTab && key)
                    ? ` class="event-athlete-link" data-athlete-slug="${esc(key)}"`
                    : "";

                const targetAttrs = openLinksInNewTab ? ` target="_blank" rel="noopener"` : ``;
                const label=a && rivalSubject && key!==rivalSubject ? withRivalPortrait(name, athletePic(a)) : esc(name);
                const piece=shouldLink
                    ? `<a href="${href}"${modalAttrs}${targetAttrs}>${label}</a>`
                    : `<span class="athlete-name-text">${label}</span>`;

                const extra=typeof afterSlug==="function"?afterSlug(key,a):"";
                const extraSeparator=extra ? "&nbsp;" : "";
                out += `<span class="name-and-rank${isSelf ? ' is-self' : ''}">${piece}${extraSeparator}${extra}</span>`;
                last=rx.lastIndex;
            }
            out += esc(s.slice(last));
            return out;
        }

        function renderLeagueLink(label, slug){
            const targetAttrs = openLinksInNewTab ? ` target="_blank" rel="noopener"` : ``;
            return `<a href="/league/${esc(slug)}" class="event-league-link"${targetAttrs}>${esc(label)}</a>`;
        }

        function renderBadgeWithFrom(label, prevSlug, athletesIndex, linkNames, afterSlugFn, athlete, forceOpen=false, leagueCategory=null, leagueValue=null, place=null){
            const iconHtml = renderBadgeBubbleForLabel(String(label||"badge"), athlete, leagueCategory, leagueValue, place, allowBadgeClicks);
            const cls = forceOpen ? "badge-with-from show-from" : "badge-with-from";
            if(!prevSlug) return `<span class="${cls}">${iconHtml}</span>`;
            const donorHtml = renderTextWithSlugLinks(`slug[${prevSlug}]`, linkNames, athletesIndex, afterSlugFn);
            return `<span class="${cls}">${iconHtml}<span class="badge-from"> from ${donorHtml}</span></span>`;
        }

        const afterNameWithCurrentRankFor = () => (slug, aObj) => {
            if (!aObj) return "";
            const placement = getCurrentPlacement(aObj);
            if (!placement) return "";
            const label = `(#${placement})`;

            if (linkNames){
                return `<a href="${leaderboardUrl(placement)}" class="placement-link" target="_top">${esc(label)}</a>`;
            }

            if (openLinksInNewTab){
                return `<a href="${leaderboardUrl(placement)}" class="placement-link" target="_blank" rel="noopener">${esc(label)}</a>`;
            }

            return `<span class="placement-link">${esc(label)}</span>`;
        };

        // A refresh can pick up a new local year, language, or time zone.
        const dateFormats = { currentYear: new Date().getFullYear() };
        const formatRowDate = profile ? formatDayStampHtml
            : chapters || homepage ? iso => formatListDateHtml(iso, homepage, dateFormats)
            : iso => esc(formatListDate(new Date(iso), dateFormats));
        function renderRow(r, idx, tr) {
            const occurredAt = r.displayOccurredAt || r.occurredAt;
            const stamp = occurredAt ? formatRowDate(occurredAt) : "";
            const dateLabel = stamp && story && r.id ? `<a class="event-stamp-link" href="${esc(eventHref(r))}">${stamp}</a>` : stamp;
            const rel = (r.type === EVENT_TYPE.Joined && occurredAt)
                ? `<span class="event-rel" data-rel-at="${esc(occurredAt)}">${relativeDayLabel(occurredAt)}</span>`
                : "";

            const a = r.primarySlug ? athletesIndex.get(r.primarySlug) : null;
            // Selection bookkeeping can change during fitting without changing
            // the event's content or its already decoded portrait.
            const { homepageHighlightSelection, ...content } = r;
            const gainScale = chapters && r.type === EVENT_TYPE.BiologicalAgeImproved ? longestGain : null;
            // A new local year can change the homepage date without changing
            // the story. Keep its focused links, disclosure and decoded portrait.
            const signature = JSON.stringify([content, homepage ? null : dateLabel, feedRowSlugs(r).map(options.snapshotFor), linkNames, openLinksInNewTab, allowBadgeClicks, gainScale]);
            const retained = existingRows.get(String(r.id));
            const flagged = chapters && r.type === EVENT_TYPE.Joined && !r.crowd;
            if (retained?._feedSignature === signature) {
                if (homepage) {
                    const cell = retained.querySelector('.col-date');
                    if (cell.innerHTML !== dateLabel) cell.innerHTML = dateLabel;
                }
                setFeedRowIndex(retained, idx);
                if (homepageHighlightSelection) retained.dataset.highlightSelection = homepageHighlightSelection;
                else delete retained.dataset.highlightSelection;
                return;
            }
            if (retained?._groupShare) window.LwcShare?.discard(retained._groupShare);
            if (!sharedDate && !r.linkedGroup && tr.id === 'linked-highlight') {
                tr.removeAttribute('id');
                tr.removeAttribute('tabindex');
            }
            const detailsId = (story ? "story-" : "") + `custom-event-details-${encodeURIComponent(String(r.id || idx))}`;

            const isCustomEvent = r.type === EVENT_TYPE.CustomEvent;
            const isLongevitymaxxingResult = r.type === EVENT_TYPE.LongevitymaxxingChallengeResult;
            const name = isCustomEvent
                ? "Longevity World Cup"
                : (a ? (athleteName(a) || r.primarySlug) : (isLongevitymaxxingResult ? (r.challengeDisplayName || "Longevitymaxxing Challenge") : (r.primarySlug || "")));
            const url = r.primarySlug ? makeAthleteUrlFromSlug(r.primarySlug) : "";
            const img = a ? athletePic(a) : "";

            const primaryKey = r.primarySlug ? slugifyLocal(normalizeLinkId(r.primarySlug)) : "";
            rivalSubject = chapters ? primaryKey : athletePageTargetSlug;
            const isSelfRow = athletePageTargetSlug && primaryKey===athletePageTargetSlug;

            let avatarHtml = "";
            const canLinkAvatar = (r.type === EVENT_TYPE.Joined || r.type === EVENT_TYPE.NewRank || r.type === EVENT_TYPE.BadgeAward || r.type === EVENT_TYPE.SeasonFinalResult || r.type === EVENT_TYPE.LongevitymaxxingChallengeResult || r.type === EVENT_TYPE.BecamePro || r.type === EVENT_TYPE.BiologicalAgeImproved || r.type === EVENT_TYPE.CrowdAgeTop10Change || r.type === EVENT_TYPE.AgeImprovementTop10Change || r.type === EVENT_TYPE.PhenoAgeTop10Change || r.type === EVENT_TYPE.TestResultAccepted)
                && r.primarySlug
                && url
                && !isSelfRow
                && (linkNames || openLinksInNewTab);
            const avatarLoadingAttrs = idx < options.eagerRows
                ? `loading="eager" fetchpriority="high"`
                : `loading="lazy" fetchpriority="low"`;

            const avatarTargetAttrs = openLinksInNewTab ? ` target="_blank" rel="noopener"` : ``;
            const avatarModalAttrs = (!openLinksInNewTab && primaryKey)
                ? ` data-athlete-slug="${esc(primaryKey)}"`
                : ``;

            if (r.crowd) {
                // The rail carries what they did; their faces carry who.
                avatarHtml = unlinkedEventPortrait(eventKindMark(r));
            } else if (r.type === EVENT_TYPE.Joined || r.type === EVENT_TYPE.NewRank || r.type === EVENT_TYPE.BadgeAward || r.type === EVENT_TYPE.SeasonFinalResult || r.type === EVENT_TYPE.BecamePro || r.type === EVENT_TYPE.BiologicalAgeImproved || r.type === EVENT_TYPE.CrowdAgeTop10Change || r.type === EVENT_TYPE.AgeImprovementTop10Change || r.type === EVENT_TYPE.PhenoAgeTop10Change || r.type === EVENT_TYPE.TestResultAccepted || (r.type === EVENT_TYPE.LongevitymaxxingChallengeResult && r.primarySlug)) {
                const portrait = img
                    ? `<img class="avatar" data-lwc-image-role="athlete" src="${esc(img)}" alt="${esc(name)}" ${avatarLoadingAttrs} decoding="async" referrerpolicy="no-referrer">`
                    : `<div class="avatar-fallback" data-lwc-image-role="athlete">${initialsFromName(name)}</div>`;
                // Every row of a profile is about the same face, so there the mark stands alone.
                const mark = eventKindMark(r);
                const framed = eventPortrait(profile && isSelfRow && mark ? '' : portrait, mark);
                avatarHtml = canLinkAvatar
                    ? `<a href="${url}" class="avatar-link event-athlete-link" title="${esc(name)}" aria-label="${esc(name)}"${avatarModalAttrs}${avatarTargetAttrs}>${framed}</a>`
                    : `<span class="avatar-disabled" aria-label="${esc(name)}">${framed}</span>`;
            } else if (r.type === EVENT_TYPE.DonationReceived) {
                avatarHtml = unlinkedEventPortrait(`<div class="avatar-fallback donation-gift-avatar" title="Donation" aria-label="Donation"><i class="fa-solid fa-gift" aria-hidden="true"></i></div>`);
            } else if (r.type === EVENT_TYPE.AthleteCountMilestone) {
                avatarHtml = unlinkedEventPortrait(`<div class="avatar-fallback milestone-people-avatar" title="Milestone" aria-label="Milestone"><i class="fa-solid fa-people-group" aria-hidden="true"></i></div>`);
            } else if (r.type === EVENT_TYPE.CustomEvent) {
                const logo = eventsPageAssets.defaultProfilePic;
                avatarHtml = `<span class="avatar-disabled" title="Longevity World Cup" aria-label="Longevity World Cup">${eventPortrait(`<img class="avatar custom-event-avatar" data-lwc-image-role="brand" src="${esc(logo)}" alt="Longevity World Cup" title="Longevity World Cup" ${avatarLoadingAttrs} decoding="async" referrerpolicy="no-referrer">`)}</span>`;
            } else if (r.type === EVENT_TYPE.LongevitymaxxingChallengeResult) {
                avatarHtml = unlinkedEventPortrait(`<div class="avatar-fallback milestone-people-avatar" title="Longevitymaxxing Challenge" aria-label="Longevitymaxxing Challenge"><i class="fa-solid fa-list-check" aria-hidden="true"></i></div>`);
            } else {
                avatarHtml = unlinkedEventPortrait(`<div class="avatar-fallback" title="Event">★</div>`);
            }

            let msgHtml = "";
            let measureHtml = "";
            let overflowBadgeHtml = '';
            let groupShare = '';
            let roster = null;

            if (r.crowd) {
                const people = r.crowd.map(m => {
                    const athlete = athletesIndex.get(m.slug);
                    return { ...m, athlete, name: athlete ? (athleteName(athlete) || m.slug) : m.slug };
                });
                // On touch screens the pile opens the roster through the row's
                // disclosure. Only fine pointers get overlapping profile shortcuts.
                const shortcuts = linkNames && !window.matchMedia('(any-pointer: coarse)').matches;
                const faces = people.slice(0, CROWD_FACES).map(m => crowdFace(m, avatarLoadingAttrs, shortcuts)).join('');
                const wide = people.length - CROWD_FACES;
                const narrow = people.length - CROWD_FACES_NARROW;
                const more = narrow > 0
                    ? `<span class="event-crowd-more" aria-hidden="true">${wide > 0 ? `<span class="event-crowd-more-wide">+${wide}</span>` : ''}<span class="event-crowd-more-narrow">+${narrow}</span></span>`
                    : '';
                const subject = `<span class="event-crowd">${faces}${more}<span class="visually-hidden">${esc(people.map(m => m.name).join(', '))}</span></span>`;
                msgHtml = `${subject} <span class="event-crowd-what">${r.type === EVENT_TYPE.Joined ? `joined ${rel}` : 'went Pro'}</span>`;
                // Keep the roster out of both the DOM and the image loader until first opened.
                const rank = afterNameWithCurrentRankFor();
                roster = () => `<ul class="event-crowd-roster">${people.map(m => {
                    const flag = chapters && m.flag ? (window.highlightsFigures?.flag(m.flag) || '') : '';
                    const label = `${crowdFace(m, 'loading="lazy"', false)}<span>${esc(m.name)}</span>`;
                    const profile = linkNames && m.athlete
                        ? `<a class="event-athlete-link" href="${makeAthleteUrlFromSlug(m.slug)}" data-athlete-slug="${esc(m.slug)}">${label}</a>`
                        : `<span class="athlete-name-text">${label}</span>`;
                    return `<li class="event-crowd-member" data-event-id="${esc(m.id)}"><span class="name-and-rank">${profile}${rank(m.slug, m.athlete)}</span>${flag}</li>`;
                }).join('')}</ul>`;
            } else if (r.rulingId) {
                const subject = renderTextWithSlugLinks(`slug[${r.primarySlug}]`, linkNames, athletesIndex, afterNameWithCurrentRankFor());
                const ruling = `<a href="/events?event=${encodeURIComponent(r.rulingId)}" target="_top">the ruling</a>`;
                if (r.restoredBadges) {
                    const count = r.restoredBadges.length;
                    const badges = r.restoredBadges.map(b => renderBadgeBubbleForLabel(b.BadgeLabel, a, b.LeagueCategory, b.LeagueValue, b.Place, allowBadgeClicks)).join(" ");
                    const label = count > 1 ? `<strong class="count-accent">${count}</strong> badges` : "a badge";
                    msgHtml = `${subject} regained ${label}${r.hasRank ? "" : " after " + ruling}: ${badges}`;
                } else {
                    const place = r.rank || r.place;
                    const league = r.rank ? "" : " in " + renderLeagueLink("Pheno Age", "pheno");
                    const rank = `<span class="rank-badge"><strong class="event-rank-accent">${esc(ordinal(place))}</strong>${podiumIcon(place)}</span>`;
                    msgHtml = `${subject} returned to ${rank} place${league} after ${ruling}`;
                }
            } else if (r.type === EVENT_TYPE.BadgeAward && r.primarySlug) {
                const nameWithRank = renderTextWithSlugLinks(
                    `slug[${r.primarySlug}]`,
                    linkNames,
                    athletesIndex,
                    afterNameWithCurrentRankFor()
                );

                const isLost = r.badgeDirection === "lost";
                const isSolo = !isLost && (r.badgeDirection === "solo" || !!r.isSolo);

                const badgeKey = String(r.badgeLabel||"").trim().toLowerCase();
                if(!isLost && !isSolo && badgeKey === "podcast"){
                    const podcastUrl = athletePodcastUrl(a);

                    const episodeHtml = podcastUrl
                        ? `<a href="${esc(podcastUrl)}" target="_blank" rel="noopener">episode</a>`
                        : `episode`;

                    msgHtml = `<span class="event-inline-text">${nameWithRank} was featured in a new ${episodeHtml} of our podcast</span>`;
                } else if (
                    (r.isGroup && Number.isFinite(r.badgeCount) && r.badgeCount > 1) ||
                    (Number.isFinite(r.totalBadgeCount) && r.totalBadgeCount > 1)
                ) {
                    const items = Array.isArray(r.allItems)
                        ? r.allItems
                        : ((r.isGroup && Array.isArray(r.items))
                            ? r.items
                            : [{ label:r.badgeLabel||"badge", leagueCategory:r.leagueCategory||null, leagueValue:r.leagueValue||null, place:r.place??null }]);

                    const orderFn = typeof window.computeOrder === 'function' ? window.computeOrder : null;
                    const orderedItems = orderFn
                        ? items.slice().sort((a,b)=>{
                            const oa = orderFn({ BadgeLabel:a.label, LeagueCategory:a.leagueCategory, LeagueValue:a.leagueValue, Place:a.place });
                            const ob = orderFn({ BadgeLabel:b.label, LeagueCategory:b.leagueCategory, LeagueValue:b.leagueValue, Place:b.place });
                            return oa - ob;
                        })
                        : items;

                    const totalCount = Number.isFinite(r.totalBadgeCount) ? r.totalBadgeCount : orderedItems.length;
                    // The group someone shared arrives whole.
                    const visibleItems = r.linkedGroup ? orderedItems : pickRepresentativeBadgeItems(orderedItems, 4);
                    const icons = visibleItems.map(it => renderBadgeBubbleForLabel(String(it.label || "badge"), a, it.leagueCategory||null, it.leagueValue||null, it.place??null, allowBadgeClicks)).join(" ");
                    const moreCount = totalCount - visibleItems.length;
                    if (moreCount > 0) overflowBadgeHtml = orderedItems.filter(item => !visibleItems.includes(item))
                        .map(it => renderBadgeBubbleForLabel(String(it.label || 'badge'), a, it.leagueCategory || null, it.leagueValue || null, it.place ?? null, false)).join('');

                    const moreLink = (moreCount > 0 && url)
                        ? ` <a href="${url}" class="badge-class badge-family-utility badge-overflow-count badge-clickable"${openLinksInNewTab ? ` target="_blank" rel="noopener"` : ` target="_top"`} title="${esc(`${moreCount} more badges`)}" aria-label="${esc(`Open ${name} profile to view ${moreCount} more badges`)}">+${moreCount}</a>`
                        : ``;

                    if(isLost){
                        msgHtml = `${nameWithRank} lost <strong class="count-accent">${totalCount}</strong> badges: ${icons}${moreLink}`;
                    }else{
                        const awards = r.linkedGroup ? `<span class="linked-badges">${icons}</span>` : icons + moreLink;
                        msgHtml = `${nameWithRank} bagged <strong class="count-accent">${totalCount}</strong> new badges: ${awards}`;
                        if (r.shareable && a) groupShare = shareGroup(r.id, `${name} bagged ${totalCount} new badges`, r.linkedGroup && !!sharedDate, eventHref(r));
                    }
                } else {
                    if(isSolo){
                        const bubble = renderBadgeWithFrom(r.badgeLabel, null, athletesIndex, linkNames, afterNameWithCurrentRankFor(), a, true, r.leagueCategory||null, r.leagueValue||null, r.place??null);
                        msgHtml = `${nameWithRank} now holds ${bubble} alone`;
                    } else if(isLost){
                        const bubble = renderBadgeWithFrom(r.badgeLabel, null, athletesIndex, linkNames, afterNameWithCurrentRankFor(), a, true, r.leagueCategory||null, r.leagueValue||null, r.place??null);
                        if(r.otherSlug){
                            const toHtml = renderTextWithSlugLinks(
                                `slug[${r.otherSlug}]`,
                                linkNames,
                                athletesIndex,
                                afterNameWithCurrentRankFor()
                            );
                            msgHtml = `${nameWithRank} lost ${bubble} to ${toHtml}`;
                        }else{
                            msgHtml = `${nameWithRank} lost ${bubble}`;
                        }
                    } else {
                        if (r.prevSlug) {
                            const bubbleWithFrom = renderBadgeWithFrom(r.badgeLabel, r.prevSlug, athletesIndex, linkNames, afterNameWithCurrentRankFor(), a, true, r.leagueCategory||null, r.leagueValue||null, r.place??null);
                            msgHtml = `${nameWithRank} claims ${bubbleWithFrom}`;
                        } else {
                            const bubble = renderBadgeWithFrom(r.badgeLabel, null, athletesIndex, linkNames, afterNameWithCurrentRankFor(), a, true, r.leagueCategory||null, r.leagueValue||null, r.place??null);
                            msgHtml = `${nameWithRank} adds ${bubble} to the collection`;
                        }
                    }
                }
            } else if (r.type === EVENT_TYPE.BecamePro && r.primarySlug) {
                const nameWithRank = renderTextWithSlugLinks(
                    `slug[${r.primarySlug}]`,
                    linkNames,
                    athletesIndex,
                    afterNameWithCurrentRankFor()
                );
                msgHtml = `${nameWithRank} went Pro`;
            } else if (r.type === EVENT_TYPE.TestResultAccepted && r.primarySlug) {
                const nameWithRank = renderTextWithSlugLinks(
                    `slug[${r.primarySlug}]`,
                    linkNames,
                    athletesIndex,
                    afterNameWithCurrentRankFor()
                );
                const testDate = r.resultDate ? ` (${esc(formatListDate(new Date(`${r.resultDate}T00:00:00`), dateFormats))})` : "";
                msgHtml = `${nameWithRank} submitted a new test${testDate}`;
            } else if (r.type === EVENT_TYPE.BiologicalAgeImproved && r.primarySlug) {
                const nameWithRank = renderTextWithSlugLinks(
                    `slug[${r.primarySlug}]`,
                    linkNames,
                    athletesIndex,
                    afterNameWithCurrentRankFor()
                );
                const clockNorm = String(r.clockId || "").toLowerCase().replace(/\s+/g,"");
                const clockText = clockNorm === "bortz" || clockNorm === "bortzage" ? "Bortz Age" : "pheno age";
                const fromText = Number.isFinite(r.bioAgeFrom)
                    ? new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 }).format(r.bioAgeFrom)
                    : "?";
                const toText = Number.isFinite(r.bioAgeTo)
                    ? new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 }).format(r.bioAgeTo)
                    : "?";
                msgHtml = `${nameWithRank} improved their ${esc(clockText)} from <strong class="age-years-accent">${esc(fromText)}</strong> to ${yearsWithUnit(toText)}`;
            } else if (r.type === EVENT_TYPE.CrowdAgeTop10Change && r.primarySlug) {
                const nameWithRank = renderTextWithSlugLinks(
                    `slug[${r.primarySlug}]`,
                    linkNames,
                    athletesIndex,
                    afterNameWithCurrentRankFor()
                );
                const placeN = Number.isFinite(r.place) ? r.place : null;
                const previousPlaceN = Number.isFinite(r.previousPlace) ? r.previousPlace : null;
                const placeText = placeN ? ordinal(placeN) : "?";
                const movementText = previousPlaceN
                    ? (previousPlaceN > placeN ? `climbed from ${ordinal(previousPlaceN)} to ${placeText}` : `moved from ${ordinal(previousPlaceN)} to ${placeText}`)
                    : (placeN === 1 ? `took ${placeText} place` : `entered the top 10 at ${placeText}`);
                const prevHtml = r.prevSlug
                    ? renderTextWithSlugLinks(`slug[${r.prevSlug}]`, linkNames, athletesIndex, afterNameWithCurrentRankFor())
                    : "";
                const crowdAgeText = Number.isFinite(r.eventCrowdAge)
                    ? new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 }).format(r.eventCrowdAge)
                    : "?";
                const crowdCountText = Number.isFinite(r.eventCrowdCount)
                    ? new Intl.NumberFormat().format(r.eventCrowdCount)
                    : "?";
                const leagueHtml = renderLeagueLink("Crowd Age", "crowd");
                if (r.crowdAgeDirection === "lost") {
                    const toHtml = r.otherSlug
                        ? renderTextWithSlugLinks(`slug[${r.otherSlug}]`, linkNames, athletesIndex, afterNameWithCurrentRankFor())
                        : "";
                    msgHtml = toHtml
                        ? `${nameWithRank} lost the ${esc(placeText)} ${leagueHtml} position to ${toHtml}`
                        : `${nameWithRank} lost the ${esc(placeText)} ${leagueHtml} position`;
                } else {
                    const prevText = prevHtml ? `, ahead&nbsp;of ${prevHtml}` : "";
                    msgHtml = `${nameWithRank} ${esc(movementText)} in ${leagueHtml}${prevText}`;
                    measureHtml = `${yearsWithUnit(crowdAgeText)}, <span class="event-amount">${esc(crowdCountText)} guesses</span>`;
                }
            } else if ((r.type === EVENT_TYPE.AgeImprovementTop10Change || r.type === EVENT_TYPE.PhenoAgeTop10Change) && r.primarySlug) {
                const nameWithRank = renderTextWithSlugLinks(
                    `slug[${r.primarySlug}]`,
                    linkNames,
                    athletesIndex,
                    afterNameWithCurrentRankFor()
                );
                const placeN = Number.isFinite(r.place) ? r.place : null;
                const previousPlaceN = Number.isFinite(r.previousPlace) ? r.previousPlace : null;
                const placeText = placeN ? ordinal(placeN) : "?";
                const movementText = previousPlaceN
                    ? (previousPlaceN > placeN ? `climbed from ${ordinal(previousPlaceN)} to ${placeText}` : `moved from ${ordinal(previousPlaceN)} to ${placeText}`)
                    : (placeN === 1 ? `took ${placeText} place` : `entered the top 10 at ${placeText}`);
                const clockNorm = String(r.clockId || "").toLowerCase().replace(/\s+/g,"");
                const isBortz = clockNorm === "bortz" || clockNorm === "bortzage";
                const isPhenoRank = r.type === EVENT_TYPE.PhenoAgeTop10Change;
                const leagueHtml = isPhenoRank ? renderLeagueLink("Pheno Age", "pheno") : isBortz
                    ? renderLeagueLink("Bortz Improvement", "bortz-improvement")
                    : renderLeagueLink("Pheno Improvement", "improvement");
                const metric = isPhenoRank ? r.eventAgeReduction : r.eventImprovement;
                const improvementText = Number.isFinite(metric)
                    ? new Intl.NumberFormat(undefined, { maximumFractionDigits: 1, signDisplay: "exceptZero" }).format(metric)
                    : "?";
                if (r.improvementDirection === "lost") {
                    const toHtml = r.otherSlug
                        ? renderTextWithSlugLinks(`slug[${r.otherSlug}]`, linkNames, athletesIndex, afterNameWithCurrentRankFor())
                        : "";
                    msgHtml = toHtml
                        ? `${nameWithRank} lost the ${esc(placeText)} ${leagueHtml} position to ${toHtml}`
                        : `${nameWithRank} lost the ${esc(placeText)} ${leagueHtml} position`;
                } else {
                    const prevHtml = r.prevSlug
                        ? renderTextWithSlugLinks(`slug[${r.prevSlug}]`, linkNames, athletesIndex, afterNameWithCurrentRankFor())
                        : "";
                    const prevText = prevHtml ? `, ahead&nbsp;of ${prevHtml}` : "";
                    msgHtml = `${nameWithRank} ${esc(movementText)} in ${leagueHtml}${prevText}`;
                    measureHtml = `${isPhenoRank ? "age reduction: " : ""}${yearsWithUnit(improvementText)}`;
                }
            } else if (r.type === EVENT_TYPE.NewRank && r.primarySlug) {
                const taken = Number.isFinite(r.rank) ? r.rank : getCurrentPlacement(a);
                const nameWithCurrentRank = renderTextWithSlugLinks(
                    `slug[${r.primarySlug}]`,
                    linkNames,
                    athletesIndex,
                    afterNameWithCurrentRankFor()
                );

                const takenText = Number.isFinite(taken) ? ordinal(taken) : "?";
                const iconHtml  = Number.isFinite(taken) ? podiumIcon(taken) : "";
                const takenHtml = Number.isFinite(taken)
                    ? `<span class="rank-badge"><strong class="event-rank-accent">${esc(takenText)}</strong>${iconHtml}</span>`
                    : esc(takenText);

                if(r.newRankDirection === "lost"){
                    if(r.otherSlug){
                        const toHtml = renderTextWithSlugLinks(
                            `slug[${r.otherSlug}]`,
                            linkNames,
                            athletesIndex,
                            afterNameWithCurrentRankFor()
                        );
                        msgHtml = `${nameWithCurrentRank} lost the ${takenHtml} place to ${toHtml}`;
                    }else{
                        msgHtml = `${nameWithCurrentRank} lost the ${takenHtml} place`;
                    }
                }else{
                    let prevHtml = "";
                    if (r.prevSlug) {
                        prevHtml = renderTextWithSlugLinks(
                            `slug[${r.prevSlug}]`,
                            linkNames,
                            athletesIndex,
                            afterNameWithCurrentRankFor()
                        );
                    }

                    msgHtml = prevHtml
                        ? `${nameWithCurrentRank} took the ${takenHtml} place from ${prevHtml}`
                        : `${nameWithCurrentRank} took the ${takenHtml} place`;
                }
            } else if (r.type === EVENT_TYPE.SeasonFinalResult && r.primarySlug) {
                const nameWithRank = renderTextWithSlugLinks(
                    `slug[${r.primarySlug}]`,
                    linkNames,
                    athletesIndex,
                    afterNameWithCurrentRankFor()
                );

                const placeN = Number.isFinite(r.place) ? r.place : null;
                const placeText = placeN ? ordinal(placeN) : "?";
                const placeIconHtml = placeN ? podiumIcon(placeN) : "";
                const placeHtml = placeN
                    ? `<span class="rank-badge"><strong class="event-rank-accent">${esc(placeText)}</strong>${placeIconHtml}</span>`
                    : esc(placeText);

                const seasonN = Number.isFinite(r.seasonId) ? r.seasonId : null;
                const seasonText = seasonN ? String(seasonN) : "";
                // The season leads to its final table when that table lists this place.
                const standingsUrl = seasonN && typeof window.finalStandingsUrl === "function" ? window.finalStandingsUrl(seasonN, placeN) : null;
                const seasonHtml = standingsUrl
                    ? `<a href="${esc(standingsUrl)}" class="event-league-link"${openLinksInNewTab ? ` target="_blank" rel="noopener"` : linkNames ? ` target="_top"` : ``}>${esc(seasonText)}</a>`
                    : esc(seasonText);

                const clockRaw = r.clockId ? String(r.clockId).trim() : "";
                const clockNorm = clockRaw.toLowerCase().replace(/\s+/g,"");
                const clockText = clockNorm === "bortzage" ? "Bortz Age"
                    : clockNorm === "phenoage" ? "Pheno Age" : (clockRaw || "Pheno Age");

                const ageDiffN = Number.isFinite(r.ageDiff) ? r.ageDiff : null;
                const dir = (ageDiffN !== null && ageDiffN < 0) ? "younger" : "older";
                const years = ageDiffN !== null
                    ? new Intl.NumberFormat(undefined, { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(Math.abs(ageDiffN))
                    : "?";
                const yearsHtml = `<strong class="event-amount age-years-accent">${esc(years)} years</strong>`;

                msgHtml = seasonText
                    ? `${nameWithRank} finished ${placeHtml} in ${seasonHtml} with a biological age ${yearsHtml} ${esc(dir)} (${esc(clockText)})`
                    : `${nameWithRank} finished ${placeHtml} with a biological age ${yearsHtml} ${esc(dir)} (${esc(clockText)})`;
            } else if (r.type === EVENT_TYPE.LongevitymaxxingChallengeResult) {
                const participantHtml = r.primarySlug
                    ? renderTextWithSlugLinks(`slug[${r.primarySlug}]`, linkNames, athletesIndex, null)
                    : `<span class="athlete-name-text">${esc(r.challengeDisplayName || "A participant")}</span>`;

                const placeN = Number.isFinite(r.place) ? r.place : null;
                const placeText = placeN ? ordinal(placeN) : "";
                const placeIconHtml = placeN ? podiumIcon(placeN) : "";
                const placeHtml = placeN
                    ? `<span class="rank-badge"><strong class="event-rank-accent">${esc(placeText)}</strong>${placeIconHtml}</span>`
                    : "";

                const checkedIn = Number.isFinite(r.checkedInDays) ? r.checkedInDays : null;
                const challengeDays = Number.isFinite(r.challengeDays) ? r.challengeDays : null;
                const points = Number.isFinite(r.totalPoints) ? r.totalPoints : null;
                // Only the numbers carry the accent; the words between them stay text.
                const checkedInText = checkedIn !== null && challengeDays !== null
                    ? `<strong class="count-accent">${esc(`${checkedIn}/${challengeDays}`)}</strong> checked-in days`
                    : (checkedIn !== null ? `<strong class="count-accent">${esc(String(checkedIn))}</strong> checked-in days` : "");
                const pointsText = points !== null ? `<strong class="count-accent">${esc(String(points))}</strong> points` : "";
                const summary = [checkedInText, pointsText].filter(Boolean).join(" and ");
                const summaryText = summary ? ` with ${summary}` : "";

                if (placeN !== null && placeN <= 3) {
                    msgHtml = `<span class="event-inline-text">${participantHtml} finished ${placeHtml} in the Longevitymaxxing Challenge${summaryText}</span>`;
                } else if (r.challengeCompleted) {
                    msgHtml = `<span class="event-inline-text">${participantHtml} completed the Longevitymaxxing Challenge${summaryText}${placeHtml ? `, finishing ${placeHtml}` : ""}</span>`;
                } else {
                    msgHtml = `<span class="event-inline-text">${participantHtml} finished ${placeHtml} in the Longevitymaxxing Challenge${summaryText}</span>`;
                }
            } else if (r.type === EVENT_TYPE.DonationReceived) {
                const amount = Number.isFinite(r.sats) ? r.sats : 0;
                const btc = amount / 100000000;
                const amountFormatted = new Intl.NumberFormat(undefined, { maximumFractionDigits: 8 }).format(btc);
                msgHtml = `Someone has donated <strong class="donation-amount">${esc(amountFormatted)} BTC</strong>`;
            } else if (r.type === EVENT_TYPE.AthleteCountMilestone) {
                const n = Number.isFinite(r.milestoneCount) ? r.milestoneCount : null;
                msgHtml = n ? milestoneMessage(n) : esc(r.text);
            } else if (r.type === EVENT_TYPE.CustomEvent) {
                const parts = splitCustomEventText(r.text);
                const titleSingle = normalizeNewlines(parts.title).replace(/\n+/g, " ").trim();
                const hasDetails = String(parts.content || "").trim().length > 0 || isSafeHttpUrl(r.artwork?.ImageUrl);

                const headline = r.headlineUrl
                    ? `<a class="custom-event-headline" href="${esc(r.headlineUrl)}" ${isSafeHttpUrl(r.headlineUrl) ? 'target="_blank" rel="noopener"' : 'target="_top"'}>${esc(window.CustomEventMarkup.toPlainText(titleSingle, eventBoardMarkupOptions) || 'Longevity World Cup announcement')}</a>`
                    : window.CustomEventMarkup.renderWebpageMarkup(titleSingle, eventBoardMarkupOptions);
                msgHtml = `<span class="custom-event-title">${headline}${
                    hasDetails
                        ? `<button class="custom-event-expander" type="button" aria-expanded="false" aria-controls="${esc(detailsId)}" aria-label="Show details" title="Show details"></button>`
                        : ``
                }${chapters && r.headlineUrl ? permalink(r.headlineUrl) : ''}</span>`;
            } else {
                const tokenHtml = renderTextWithSlugLinks(
                    r.text,
                    linkNames,
                    athletesIndex,
                    r.type === EVENT_TYPE.Joined ? afterNameWithCurrentRankFor() : null
                );
                msgHtml = r.type === EVENT_TYPE.Joined ? `${tokenHtml} joined ${rel}` : `${tokenHtml}`;
            }

            // Under its figure a measurement needs no brackets to set it apart.
            if (measureHtml) measureHtml = `<span class="event-inline-text event-measurement">${chapters ? measureHtml : `(${measureHtml})`}</span>`;
            if (chapters && !isCustomEvent) {
                const figureHtml = highlightFigure(r, longestGain);
                const figure = flagged || figureHtml || measureHtml ? `<div class="event-figure">${figureHtml}${measureHtml && ` ${measureHtml}`}</div>` : '';
                msgHtml = `${flagged ? figure : ''}<div class="event-sentence">${msgHtml}</div>${flagged ? '' : figure}`;
                if (flagged) delete tr._highlightFlag;
            } else if (measureHtml) {
                msgHtml += ` ${measureHtml}`;
            }

            if (tr._feedToggle) tr.removeEventListener('click', tr._feedToggle);
            tr._feedToggle = null;
            tr._setCustomEventExpanded = null;
            tr._feedDetails = null;
            tr._feedSignature = signature;
            delete tr.dataset.primarySlug;
            delete tr.dataset.highlightSelection;
            delete tr.dataset.news;
            tr.className = "row-appear main-row";
            if (chapters && MOMENT_TYPES.has(r.type)) tr.classList.add('is-moment');
            // A figure plays only for what this reader has not met yet.
            if (chapters && !retained && +new Date(r.occurredAt || 0) > options.seenBefore) tr.dataset.news = '';
            setFeedRowIndex(tr, idx);
            tr.dataset.groupId = `g_${idx}`;
            tr.dataset.eventTypeName = eventTypeName(r.type);
            tr.dataset.badgeEarned = String(r.type === EVENT_TYPE.BadgeAward && r.badgeDirection !== 'lost' && r.badgeDirection !== 'solo' && !r.isSolo);
            if (r.primarySlug) tr.dataset.primarySlug = String(r.primarySlug);
            if (r.homepageHighlightSelection) tr.dataset.highlightSelection = String(r.homepageHighlightSelection);
            if (r.crowd) msgHtml += `<button class="custom-event-expander" type="button" aria-expanded="false" aria-controls="${esc(detailsId)}" aria-label="Show details" title="Show details"></button>`;
            if (chapters && r.id && !isCustomEvent) {
                // A partial batch has no public group link. A loss belongs
                // to the athlete's timeline, not the winner's award card.
                const batch = r.isGroup || r.totalBadgeCount > 1;
                if (!batch || (r.shareable && r.badgeDirection === "lost")) msgHtml += permalink(eventHref(r));
                else msgHtml += groupShare;
            }
            tr.innerHTML =
                `<td class="col-avatar"><div class="athlete-td">${avatarHtml}</div></td>
         <td class="event-message"><div class="event-message-cell">${msgHtml}</div></td>
         <td class="col-date">${dateLabel}</td>`;
            tr.querySelector('.event-permalink:not([data-lwc-share])')?.addEventListener('click', copyPermalink);
            tr._groupShare = groupShare && tr.querySelector('.event-permalink[data-lwc-share]');
            if (tr._groupShare) window.LwcShare?.prepare(tr._groupShare);
            if (profile) {
                const cell = tr.querySelector('.event-message-cell');
                // The dialog already names its athlete, so there the sentence starts at
                // its verb. The name stays for assistive technology, without its link.
                const subject = isCustomEvent || !inDialog ? null : cell.querySelector('.name-and-rank.is-self');
                const text = cell.textContent.trim();
                if (subject && text.startsWith(subject.textContent) && text !== subject.textContent) {
                    subject.classList.add('event-subject');
                    subject.querySelectorAll('a').forEach(link => link.replaceWith(...link.childNodes));
                }
                // A row about someone else already shows their portrait.
                if (r.primarySlug && !isSelfRow) cell.querySelector('.event-rival img')?.remove();
            }
            tr.querySelectorAll('.event-rival img').forEach(img => img.addEventListener('error', () => img.remove(), { once: true }));
            const overflowBadge = tr.querySelector('.badge-overflow-count');
            if (overflowBadge && overflowBadgeHtml) window.LwcBadges?.stashOverflow(overflowBadge, overflowBadgeHtml);

            const imgEl = tr.querySelector("img.avatar");
            if (imgEl) {
                const initials = initialsFromName(name);
                imgEl.addEventListener("error", () => {
                    const fallback = document.createElement("div");
                    fallback.className = imgEl.classList.contains("custom-event-avatar") ? "avatar-fallback custom-event-avatar" : "avatar-fallback";
                    const imageRole = imgEl.dataset.lwcImageRole;
                    if (imageRole) fallback.dataset.lwcImageRole = imageRole;
                    fallback.textContent = initials;
                    imgEl.replaceWith(fallback);
                }, { once: true });
            }

            let detailsHtml = null;
            if (isCustomEvent) {
                tr.classList.add("custom-event-row");

                const parts = splitCustomEventText(r.text);
                const contentTrim = String(parts.content || "").trim();
                const hasDetails = contentTrim.length > 0 || isSafeHttpUrl(r.artwork?.ImageUrl);

                if (!hasDetails) {
                    tr.classList.add("custom-event-no-details");
                    return;
                }

                const contentHtml = window.CustomEventMarkup.renderWebpageMarkupWithBreaks(contentTrim, eventBoardMarkupOptions);
                const artworkHtml = isSafeHttpUrl(r.artwork?.ImageUrl) && isSafeHttpUrl(r.artwork?.LinkUrl)
                    ? `<template><a class="custom-event-artwork" href="${esc(artworkUrl(r.artwork.LinkUrl))}" target="_top" rel="noopener"><img src="${esc(artworkUrl(r.artwork.ImageUrl))}" alt="${esc(r.artwork.AltText || '')}" decoding="async"></a></template>` : "";
                detailsHtml = r.restorations ? contentHtml + artworkHtml : artworkHtml + contentHtml;
            } else if (r.crowd) {
                tr.classList.add("event-crowd-row");
                detailsHtml = '';
            }
            if (detailsHtml !== null) {
                const detailsTr = document.createElement("tr");
                detailsTr.className = "details-row custom-event-details";
                if (r.id) detailsTr.dataset.eventId = String(r.id);
                detailsTr.innerHTML =
                    `<td colspan="3" class="details-cell"><div id="${esc(detailsId)}" class="custom-event-content" inert aria-hidden="true"><div class="custom-event-body">${detailsHtml}</div></div></td>`;
                tr._feedDetails = detailsTr;

                const btn = tr.querySelector(".custom-event-expander");

                const setExpanded = open => {
                    const panel = detailsTr.querySelector('.custom-event-content');
                    // Collapsed panels can be close enough to the viewport to fetch lazy images.
                    if (open && roster) {
                        panel.querySelector('.custom-event-body').innerHTML = roster();
                        roster = null;
                    } else if (open && isCustomEvent) {
                        const artwork = panel.querySelector('.custom-event-body > template');
                        if (artwork) artwork.replaceWith(artwork.content);
                    }
                    if (!open && panel.contains(document.activeElement)) btn?.focus({ preventScroll: true });
                    panel.inert = !open;
                    panel.setAttribute('aria-hidden', String(!open));
                    tr.classList.toggle("is-open", open);
                    if (btn) {
                        btn.setAttribute("aria-expanded", open ? "true" : "false");
                        btn.setAttribute("title", open ? "Hide details" : "Show details");
                        btn.setAttribute("aria-label", open ? "Hide details" : "Show details");
                    }
                };
                tr._setCustomEventExpanded = setExpanded;
                const toggleOpen = () => setExpanded(!tr.classList.contains('is-open'));

                if (btn) {
                    btn.addEventListener("click", (ev) => {
                        ev.preventDefault();
                        ev.stopPropagation();
                        toggleOpen();
                    });
                }

                tr._feedToggle = (ev) => {
                    const target = ev.target;
                    if (target && target.closest && target.closest("a, button, input, select, textarea")) return;
                    toggleOpen();
                };
                if (!story) tr.addEventListener('click', tr._feedToggle);
            }
        }

        // The calendar needs every date immediately. The controls, portraits and
        // detail panels of an older story can wait until its row is mounted.
        const units = rows.map((r, idx) => {
            const row = existingRows.get(String(r.id)) || document.createElement('tr');
            if (r.id) row.dataset.eventId = String(r.id);
            // A crowd answers for each of its members' links.
            row._crowdIds = r.crowd ? new Set(r.crowd.map(m => m.id)) : null;
            const occurredAt = r.displayOccurredAt || r.occurredAt;
            const day = occurredAt && new Date(occurredAt);
            if (day && !isNaN(day)) row.dataset.day = `${day.getFullYear()}-${day.getMonth() + 1}-${day.getDate()}`;
            else delete row.dataset.day;
            const unit = [row];
            unit.render = () => {
                renderRow(r, idx, row);
                // Return to a settled story. Only new rows should slide in.
                if (idx < restoredFeed?.rendered) row.classList.add('is-visible');
                if ((sharedDate || r.linkedGroup || athletePageTargetSlug) && idx === requestedIndex)
                    markSharedRow(row, requestedEventId, !restoredFeed?.rendered && !existingRows.has(r.id));
                if (chapters) row.classList.toggle('day-continues', !!row.dataset.day && row.dataset.day === units[idx + 1]?.[0].dataset.day);
                if (row._feedDetails) unit.push(row._feedDetails);
                if (chapters && r.type === EVENT_TYPE.Joined && !r.crowd) {
                    table._joinedRows.push(row);
                    updateHighlightFlags([row], feedAthletesIndex);
                }
                delete unit.render;
            };
            return unit;
        });

        const requestedIndex = requested?.group ? rows.findIndex(row => row.linkedGroup)
            : requestedEventId ? units.findIndex(([row]) =>
                row.dataset.eventId === requestedEventId || row._crowdIds?.has(requestedEventId)) : -1;
        if (chapters) {
            // A card opens at the top. Leave distant rows for the same incremental reveal as the calendar.
            const initialTarget = requested?.group || sharedDate ? 0 : requestedIndex + 10;
            const retainedEnd = units.findLastIndex(unit => previousFeed?.positions.has(unit[0].dataset.eventId));
            const keep = Math.max(FEED_CHUNK, retainedEnd + 1, initialTarget, restoredFeed?.rendered || 0);
            units.slice(0, keep).forEach(unit => {
                unit.render();
                tbody.append(...unit);
            });
            table._feedPending = units.slice(keep);
            const reveal = async (row, isCurrent) => {
                if (!row.isConnected) {
                    const pending = table._feedPending;
                    window.clearTimeout(table._feedIdleTimer);
                    window.clearTimeout(table._feedMoreTimer);
                    table._feedLoadingMore = false;
                    // Both a calendar day and a shared date can be many batches
                    // away. Let a new gesture take over between batches.
                    const jump = watchFeedJump();
                    try {
                        while (pending.length && !row.isConnected && !jump.signal.aborted && isCurrent()) {
                            appendFeedUnits(table, pending.splice(0, FEED_CHUNK));
                            if (!row.isConnected && pending.length)
                                await (window.scheduler?.yield?.() ?? new Promise(resolve => setTimeout(resolve, 0)));
                        }
                        if (pending !== table._feedPending) return false;
                        mountFeedMore(table);
                        queueMonthHandoff();
                        if (jump.signal.aborted) return false;
                    } finally {
                        jump.abort();
                    }
                }
                if (!row.isConnected || !isCurrent()) return false;
                // A just-mounted chapter has not received its first resize entry yet.
                measureMonthHeading(row.parentElement.firstElementChild);
                return true;
            };
            window.highlightsCalendar?.update(units, reveal);
            const linked = units[requestedIndex]?.[0];
            if (sharedDate) {
                table._sharedDay = linked?.dataset.day;
                linkSharedDate(sharedDate, linked, requestedEventId, reveal);
            }
            // On reload or in a new tab the browser can look for the date link's
            // fragment before its row or crowd member has rendered.
            const followLink = sharedDate ? location.hash === '#linked-highlight' : requested?.group;
            if (followLink && linked && !restoredFeed?.rendered && !timelineRows.length) {
                // Use the calendar's cancellable batches. Never take back the scroll
                // position on refresh, Back, or after the reader starts interacting.
                const pending = table._feedPending;
                const current = () => !window.lwcInitialJump?.aborted && table._feedPending === pending && table.isConnected;
                requestAnimationFrame(async () => {
                    if (!current()) return;
                    const ready = await reveal(linked, current);
                    if (!ready) return;
                    const target = markSharedRow(linked, requestedEventId, true);
                    if (!target) return;
                    target.focus({ preventScroll: true });
                    target.scrollIntoView({ block: sharedDate ? 'start' : 'center', behavior: 'instant' });
                    // On reload the browser can restore an old scroll offset after pageshow,
                    // leaving the focused highlight off screen if the layout changed.
                    if (document.readyState !== 'complete' && performance.getEntriesByType('navigation')[0]?.type === 'reload') {
                        window.addEventListener('pageshow', () => requestAnimationFrame(() => {
                            if (current() && document.activeElement === target)
                                target.scrollIntoView({ block: 'nearest', behavior: 'instant' });
                        }), { once: true });
                    }
                });
            }
        } else {
            // Keep unchanged rows and their images attached. Reattaching the
            // whole table restarts image decoding and produces visible flashes.
            let cursor = tbody.firstChild;
            units.forEach(unit => unit.render());
            for (const node of units.flat()) {
                if (node === cursor) cursor = cursor.nextSibling;
                else tbody.insertBefore(node, cursor);
            }
            while (cursor) {
                const next = cursor.nextSibling;
                cursor.remove();
                cursor = next;
            }
        }

        // Restore replacement details before any geometry is read. Measuring a
        // briefly collapsed announcement moves the reading anchor and then
        // plays an unsolicited expansion when its open state is restored.
        const renderedTimelineRows = new Map(timelineRows.length || restoredFeed
            ? [...table.querySelectorAll('tr.main-row[data-event-id]')].map(row => [row.dataset.eventId, row])
            : []);
        expandedEvents.forEach(id => renderedTimelineRows.get(id)?._setCustomEventExpanded?.(true));

        markFeedGroups(tbody);
        if (options.fitRows) {
            // Measure all candidates together, then discard the surplus before
            // revealing the feed or recording which events the visitor has seen.
            const keep = options.fitRows(table, units.map(([row]) => row), timelineFocus?.eventId);
            if (keep < units.length) {
                for (const unit of units.slice(keep)) for (const node of unit) node.remove();
                rows.length = keep;
                markFeedGroups(tbody);
            }
        }
        if (chapters) window.highlightsFigures?.watch(table.querySelectorAll('tr.main-row'));
        if (chapters) mountFeedMore(table);
        table.closest('.events-board').style.removeProperty('min-height');

        const seenMode = options?.seenMode;
        if (previousFeed) {
            settleFeedRerender(table, previousFeed, nextIds, !options?.layoutOnly);
        } else if (seenMode) {
            // Moments that happened since the last visit drop in at the top.
            const seenAt = readSeenAt(seenMode);
            const vh = window.innerHeight || document.documentElement.clientHeight;
            const reduced = prefersReducedMotion();
            let newest = 0, arrivals = 0;
            rows.forEach(r => {
                const t = +new Date(r.occurredAt || 0);
                if (Number.isFinite(t)) newest = Math.max(newest, t);
            });
            if (seenAt) {
                table.querySelectorAll('tr.main-row[data-event-id]').forEach(row => {
                    const r = rows.find(item => String(item.id) === row.dataset.eventId);
                    const t = r ? +new Date(r.occurredAt || 0) : 0;
                    if (arrivals >= 4 || !(t > seenAt)) return;
                    const rect = row.getBoundingClientRect();
                    if (rect.top > vh) return;
                    markArrival(row, 380 + arrivals++ * 110, reduced);
                });
            }
            if (newest) writeSeenAt(seenMode, newest);
        }

        if (timelineFocus) {
            const mainRow = renderedTimelineRows.get(timelineFocus.eventId);
            const row = timelineFocus.details ? mainRow?.nextElementSibling : mainRow;
            const controls = [...(row?.querySelectorAll('a, button') || [])];
            const sameLink = element => element && element.getAttribute('href') === timelineFocus.href
                && (element.getAttribute('aria-label') || element.textContent) === timelineFocus.label;
            const control = timelineFocus.href !== null
                ? (sameLink(controls[timelineFocus.index]) ? controls[timelineFocus.index]
                    : controls.find(sameLink) || controls.find(element => element.getAttribute('href') === timelineFocus.href))
                : controls[timelineFocus.index];
            // If the reader turned the screen, the old scroll offset may
            // miss by several stories. Restore the link's relative height.
            const position = timelineFocus.position;
            if (control && position && position.width !== innerWidth) {
                const box = storyPosition(control);
                if (box) window.scrollBy({ top: box.offset - position.fraction * box.room, behavior: 'instant' });
            }
            (timelineRows.includes(focusedMainRow) && active?.isConnected ? active : control)?.focus({ preventScroll: true });
        }

        if (profile) watchProfileArrivals(table);
        else revealNewRows(table.querySelectorAll('.row-appear:not(.is-visible)'));
        tickRelativeLabels(table);

        // Legacy links without a card still open directly in the feed.
        const targetRow = units[requestedIndex]?.[0];
        if (!requested?.group && !sharedDate && targetRow && !restoredFeed?.rendered && !existingRows.has(targetRow.dataset.eventId)) {
            if (targetRow.matches(".custom-event-row, .event-crowd-row") && !targetRow.classList.contains("is-open"))
                targetRow._setCustomEventExpanded?.(true);
            const target = targetRow._feedDetails?.querySelector(`.event-crowd-member[data-event-id="${CSS.escape(requestedEventId)}"]`) || targetRow;
            if (target !== targetRow) target.classList.add('is-linked');
            requestAnimationFrame(() => {
                if (window.lwcInitialJump?.aborted || !target.isConnected || requestedHighlight().id !== requestedEventId) return;
                const behavior = window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth';
                if (target === targetRow) {
                    if (athletePageTargetSlug) target.focus({ preventScroll: true });
                    target.scrollIntoView({ behavior, block: "center" });
                    return;
                }
                // The roster may still be opening: move the page, not its clipped panel.
                const box = target.getBoundingClientRect();
                window.scrollTo({ top: window.scrollY + box.top - (window.innerHeight - box.height) / 2, behavior });
            });
        }
    }

    function normalizeBadgeKey(s){
        return String(s||"")
            .replace(/[–—]/g,"-")
            .replace(/\s+/g," ")
            .trim()
            .toLowerCase();
    }

    function isTop3Place(place){
        return place===1 || place===2 || place===3;
    }

    const HIGHLIGHT_BADGE_KEYS = new Set([
        "chronological age - oldest",
        "chronological age - youngest",
        "phenoage - lowest",
        "bortz age - lowest",
        "phenoage best improvement",
        "bortz age best improvement"
    ]);

    const VIEW_ALL_EXTRA_BADGE_KEYS = new Set([
        "pheno pace of aging",
        "bortz pace of aging"
    ]);

    function isAllowedBadgeHighlights(label, leagueCategory, place){
        const key = normalizeBadgeKey(label);
        if(key==="podcast") return true;
        if(key==="pregnancy") return true;

        if(key==="age reduction"){
            if(!isTop3Place(place)) return false;
            const cat = normalizeBadgeKey(leagueCategory);
            return cat==="global" || cat==="generation" || cat==="division" || cat==="exclusive" || cat==="amateur";
        }

        if(HIGHLIGHT_BADGE_KEYS.has(key)){
            return isTop3Place(place);
        }

        return false;
    }

    function isAllowedBadgeViewAll(label, leagueCategory, place){
        if(isAllowedBadgeHighlights(label, leagueCategory, place)) return true;

        const key = normalizeBadgeKey(label);
        if(VIEW_ALL_EXTRA_BADGE_KEYS.has(key)) return isTop3Place(place);
        if(key.startsWith("best domain -")) return isTop3Place(place);

        return false;
    }

    function isAllowedLongevitymaxxingChallengeResult(row, mode){
        if(mode === "viewAll") return true;
        return isTop3Place(row && row.place);
    }

    function filterBadgeRowsForMainFeed(rows, mode){
        const allowFn = mode==="viewAll" ? isAllowedBadgeViewAll : isAllowedBadgeHighlights;

        const out=[];
        for(const r of rows){
            if(!(r && r.type===EVENT_TYPE.BadgeAward)){
                out.push(r);
                continue;
            }

            if(r.isGroup && Array.isArray(r.items)){
                const total = Number.isFinite(r.badgeCount) ? r.badgeCount : r.items.length;

                const kept = r.linkedGroup ? r.items : r.items.filter(it => allowFn(it.label, it.leagueCategory, it.place));
                if(kept.length===0) continue;

                if(kept.length===1){
                    const it = kept[0];
                    out.push({
                        ...r,
                        isGroup:false,
                        badgeCount:null,
                        badges:null,
                        items:null,
                        badgeLabel: it.label || r.badgeLabel || "badge",
                        prevSlug: it.prevSlug || null,
                        otherSlug: it.otherSlug || null,
                        leagueCategory: it.leagueCategory || null,
                        leagueValue: it.leagueValue || null,
                        place: (it.place ?? null),
                        totalBadgeCount: total,
                        allItems: r.items
                    });
                    continue;
                }

                const uniqueLabels=[...new Set(kept.map(it=>it.label).filter(Boolean))];
                out.push({
                    ...r,
                    isGroup:true,
                    badgeCount: kept.length,
                    badges: uniqueLabels,
                    items: kept,
                    allItems: r.items,
                    totalBadgeCount: total
                });
                continue;
            }

            if(allowFn(r.badgeLabel, r.leagueCategory, r.place)){
                out.push(r);
            }
        }

        return out;
    }

    const HOMEPAGE_ATHLETE_HIGHLIGHT_TYPES = new Set([
        EVENT_TYPE.Joined,
        EVENT_TYPE.NewRank,
        EVENT_TYPE.BadgeAward,
        EVENT_TYPE.LongevitymaxxingChallengeResult,
        EVENT_TYPE.BecamePro,
        EVENT_TYPE.BiologicalAgeImproved,
        EVENT_TYPE.CrowdAgeTop10Change,
        EVENT_TYPE.AgeImprovementTop10Change,
        EVENT_TYPE.PhenoAgeTop10Change
    ]);

    function rowTimeMs(row){
        const t=+new Date(row && row.occurredAt ? row.occurredAt : 0);
        return Number.isFinite(t) ? t : 0;
    }

    const HOMEPAGE_ATHLETE_FRESHNESS_WINDOW_MS = 14 * 24 * 60 * 60 * 1000;

    function topPlaceBonus(place, maxPlace=10){
        if(!Number.isFinite(place) || place<1 || place>maxPlace) return 0;
        return maxPlace + 1 - place;
    }

    function homepageAthleteHighlightKey(row){
        if(!(row && row.primarySlug && HOMEPAGE_ATHLETE_HIGHLIGHT_TYPES.has(row.type))) return null;
        return String(row.primarySlug);
    }

    function badgeHighlightScore(row){
        const key=normalizeBadgeKey(row && row.badgeLabel);
        const placeBonus=topPlaceBonus(row && row.place, 3);
        let score=placeBonus*35;

        if(row && row.isGroup){
            const count=Number.isFinite(row.badgeCount) ? row.badgeCount : (Array.isArray(row.items) ? row.items.length : 1);
            score += Math.min(count, 6)*12;
        }

        if(key==="age reduction") score += 120;
        else if(key==="pheno age - lowest" || key==="bortz age - lowest" || key==="crowd age - lowest") score += 110;
        else if(key==="pheno age best improvement" || key==="bortz age best improvement") score += 100;
        else if(key.startsWith("best domain -")) score += 85;
        else score += 55;

        const cat=normalizeBadgeKey(row && row.leagueCategory);
        if(!cat || cat==="global") score += 12;
        return score;
    }

    function homepageHighlightImportance(row){
        if(!row) return 0;

        const relevance=Number.isFinite(row.relevance) ? row.relevance*20 : 0;
        switch(row.type){
            case EVENT_TYPE.NewRank:
                return 10000 + relevance + topPlaceBonus(row.rank, 10)*120;
            case EVENT_TYPE.BecamePro:
                return 9400 + relevance;
            case EVENT_TYPE.BiologicalAgeImproved: {
                const delta = Number.isFinite(row.bioAgeFrom) && Number.isFinite(row.bioAgeTo)
                    ? Math.max(0, row.bioAgeFrom - row.bioAgeTo)
                    : 0;
                return 9300 + relevance + Math.min(delta, 20)*20;
            }
            case EVENT_TYPE.BadgeAward:
                return 9000 + relevance + badgeHighlightScore(row);
            case EVENT_TYPE.LongevitymaxxingChallengeResult:
                return 8800 + relevance + topPlaceBonus(row.place, 10)*50 + (row.challengeCompleted ? 25 : 0);
            case EVENT_TYPE.CrowdAgeTop10Change: {
                const movement = Number.isFinite(row.previousPlace) && Number.isFinite(row.place)
                    ? Math.max(0, row.previousPlace - row.place)
                    : 0;
                return 8700 + relevance + topPlaceBonus(row.place, 10)*45 + movement*10;
            }
            case EVENT_TYPE.PhenoAgeTop10Change:
            case EVENT_TYPE.AgeImprovementTop10Change: {
                const magnitude = Number.isFinite(row.eventImprovement) ? Math.min(Math.abs(row.eventImprovement), 25) : 0;
                const movement = Number.isFinite(row.previousPlace) && Number.isFinite(row.place)
                    ? Math.max(0, row.previousPlace - row.place)
                    : 0;
                return 9500 + relevance + topPlaceBonus(row.place, 10)*60 + movement*10 + magnitude*5;
            }
            case EVENT_TYPE.Joined:
                return 5000 + relevance;
            default:
                return relevance;
        }
    }

    function compareHomepageHighlightPreference(a,b){
        const ta=rowTimeMs(a);
        const tb=rowTimeMs(b);
        if(ta && tb && Math.abs(ta-tb)>HOMEPAGE_ATHLETE_FRESHNESS_WINDOW_MS) return ta-tb;

        const sa=homepageHighlightImportance(a);
        const sb=homepageHighlightImportance(b);
        if(sa!==sb) return sa-sb;

        if(ta!==tb) return ta-tb;

        const ia=String(a && a.id || "");
        const ib=String(b && b.id || "");
        return ia.localeCompare(ib);
    }

    function selectHomepageHighlightRows(rows, maxRows){
        if(!Number.isFinite(maxRows) || maxRows<=0) return rows;

        const nonAthlete=[];
        const bestByAthlete=new Map();
        const repeats=[];

        for(const row of rows){
            const key=homepageAthleteHighlightKey(row);
            if(!key){
                row.homepageHighlightSelection = "global";
                nonAthlete.push(row);
                continue;
            }

            const existing=bestByAthlete.get(key);
            if(!existing){
                row.homepageHighlightSelection = "primary";
                bestByAthlete.set(key,row);
                continue;
            }

            if(compareHomepageHighlightPreference(row,existing)>0){
                existing.homepageHighlightSelection = "repeat";
                repeats.push(existing);
                row.homepageHighlightSelection = "primary";
                bestByAthlete.set(key,row);
            }else{
                row.homepageHighlightSelection = "repeat";
                repeats.push(row);
            }
        }

        const uniqueRows=nonAthlete.concat([...bestByAthlete.values()]);
        if(uniqueRows.length>=maxRows) return uniqueRows;

        repeats.sort((a,b)=>compareHomepageHighlightPreference(b,a));
        const backfill = repeats.slice(0,maxRows-uniqueRows.length);
        backfill.forEach(row => {
            row.homepageHighlightSelection = "backfill-repeat";
        });
        return uniqueRows.concat(backfill);
    }

    function normalizeIncomingAthleteId(id){
        if(id==null) return '';
        let s=String(id).trim();
        if(!s) return '';
        s=s.split('#')[0].split('?')[0];
        if(s.includes('/')) s=s.split('/').filter(Boolean).pop();
        return normalizeLinkId(slugifyLocal(s));
    }

    // An athlete's Highlights carry their name and face, the way flag and
    // league boards carry theirs, with the whole timeline one tap away.
    const boardTitle={ text: null, document: null };
    function nameAthleteBoard(slug, athlete){
        const heading=document.querySelector('.event-board-heading');
        const title=heading?.querySelector('#eventBoardTitle');
        if(!title) return;
        boardTitle.text??=title.textContent.trim();
        boardTitle.document??=document.title;
        heading.classList.toggle('is-athlete-board', !!slug);
        if(!slug){
            if(title.querySelector('.event-board-athlete')){
                delete title.dataset.athlete;
                title.textContent=boardTitle.text;
                document.title=boardTitle.document;
            }
            return;
        }
        if(title.dataset.athlete===slug) return;
        title.dataset.athlete=slug;
        const name=athleteName(athlete)||slug;
        const pic=athletePic(athlete);
        const portrait=pic
            ? `<img src="${esc(pic)}" alt="" data-lwc-image-role="athlete" data-athlete-name="${esc(name)}" decoding="async">`
            : `<span class="avatar-fallback">${esc(initialsFromName(name))}</span>`;
        title.innerHTML=`<a class="event-board-kicker" href="/events">${esc(boardTitle.text)}</a>`
            +`<span class="event-board-athlete"><a class="event-board-athlete-name" href="${esc(makeAthleteUrlFromSlug(slug))}">`
            +`<span class="event-board-athlete-portrait">${portrait}</span><span class="event-board-athlete-text">${esc(name)}</span></a>`
            +`<a class="event-board-athlete-clear" href="/events" aria-label="${esc(boardTitle.text)}" title="${esc(boardTitle.text)}"><i class="fa-solid fa-xmark" aria-hidden="true"></i></a></span>`;
        title.querySelector('img')?.addEventListener('error', event => {
            event.target.replaceWith(Object.assign(document.createElement('span'), { className: 'avatar-fallback', textContent: initialsFromName(name) }));
        }, { once: true });
        document.title=`${name} · ${boardTitle.document}`;
    }

    window.loadEventsTable=function(maxRows=null,showViewAll=true,athleteId=null,linkNames=true,options=null){
        const loadRoot = options?.story?.root ?? document.getElementById('events-root');
        if (!loadRoot) return Promise.resolve();
        const feed = loadRoot.closest('main.event-board-page');
        if (feed && !feed.hasAttribute('data-lwc-refresh-ready')) {
            feed.setAttribute('data-lwc-refresh-ready', '');
            feed.addEventListener('lwc:pull-refresh', event => {
                const reload = () => window.loadEventsTable(maxRows, showViewAll, athleteId, linkNames,
                    { ...options, live: true, preserveExistingRows: true });
                event.detail.waitUntil(typeof window.callScoped === 'function'
                    ? window.callScoped(loadRoot.parentElement, reload) : reload());
            });
            window.LwcTouch?.refresh();
        }
        const requestedPreserveExistingRows = !!(options && options.preserveExistingRows);
        const live = !!(options && options.live);
        const useSharedEvents = !!(options && options.useSharedEvents) && !live;
        const request = {};
        feedRequests.set(loadRoot, request);
        const current = () => loadRoot.isConnected && feedRequests.get(loadRoot) === request;
        const scoped = callback => typeof window.callScoped === 'function' ? window.callScoped(loadRoot.parentElement, callback) : callback();
        const loadKey = loadRoot.parentElement?.id === 'events-root-index' ? 'events-root-index' : 'events-root';
        if (!live) setEventsLoadingState(loadRoot, requestedPreserveExistingRows || !!loadRoot.querySelector('tr.main-row'));
        setViewAllVisible(loadRoot, !!showViewAll);

        const n=(function(val){ if(val===undefined||val===null||val==="")return null; const nn=typeof val==="string"?parseInt(val,10):Number(val); return Number.isFinite(nn)&&nn>0?Math.floor(nn):null; })(maxRows);

        const eventsReq=window.getSharedEvents(!useSharedEvents);
        const athletesReq=window.getSharedAthletes(live);

        let ready = Promise.all([eventsReq, athletesReq]);
        if (loadKey === 'events-root-index' && !live && !loadRoot.querySelector('tr.main-row')) {
            // Prefetched data can resolve inside DOMContentLoaded. Give input a
            // turn before building the feed, keeping later refits in one paint.
            ready = ready.then(async snapshot => {
                if (window.scheduler?.yield) await window.scheduler.yield();
                else await new Promise(resolve => setTimeout(resolve, 0));
                return snapshot;
            });
        }
        return ready.finally(() => window.LwcTouch?.waitForPress?.()).then(([events,athletes])=>scoped(()=>{
            if (!current()) return;
            const root = loadRoot;
            const archive = JSON.parse(root?.dataset.archivedIdentities || '[]');
            const athletesIndex=buildAthleteIndex(archive.concat(athletes));
            if (!options?.story) feedAthletesIndex = athletesIndex;
            const eventBoardMarkupOptions = {
                mentionResolver: slug => resolveMentionName(slug, athletesIndex),
                mentionHrefResolver: slug => {
                    const key = slugifyLocal(normalizeLinkId(slug));
                    return athletesIndex.has(key) ? makeAthleteUrlFromSlug(slug) : "";
                }
            };
            if (!options?.story) window.CustomEventMarkup.setMentionResolver(eventBoardMarkupOptions.mentionResolver);
            let rows = sharedRows(Array.isArray(events) ? events : []);

            const targetArg=normalizeIncomingAthleteId(athleteId);
            const rootContainerId = root && root.parentElement ? root.parentElement.id : "";
            const canInferAthleteFromLocation = !feed && rootContainerId !== "events-root-index";

            const targetPath=(function(){
                if(targetArg || !canInferAthleteFromLocation) return "";
                const p=String(window.location.pathname||"");
                if(!/\/athlete\//i.test(p)) return "";
                return normalizeIncomingAthleteId(p);
            })();

            const targetParentPath=(function(){
                if(targetArg || targetPath || !canInferAthleteFromLocation) return "";
                try{
                    if(window===window.parent) return "";
                    const pp=String(window.parent.location && window.parent.location.pathname || "");
                    if(!/\/athlete\//i.test(pp)) return "";
                    return normalizeIncomingAthleteId(pp);
                }catch(_){
                    return "";
                }
            })();

            // /events?athlete=… keeps the whole timeline, narrowed to one athlete's story.
            const boardPage=!!root?.closest('.event-board-page');
            const pageAthlete=(function(){
                if(targetArg || !boardPage) return "";
                const slug=normalizeIncomingAthleteId(new URLSearchParams(boardSearch).get('athlete'));
                return slug && athletesIndex.has(slug) ? slug : "";
            })();
            const target=targetArg || pageAthlete || targetPath || targetParentPath;

            const allowBadgeClicks = !target || !!pageAthlete;

            if(root) root.classList.toggle('athlete-scroll', !!target && !pageAthlete);

            const openLinksInNewTab = !!target && !pageAthlete && !options?.sameTab;

            const mode = target ? "athlete" : (n!==null ? "highlights" : "viewAll");
            const fullTimeline = (mode === "viewAll" || !!pageAthlete) && boardPage;
            if (boardPage) nameAthleteBoard(pageAthlete, athletesIndex.get(pageAthlete));

            if(target){
                const restored = restoredProfileRows(rows, target);
                rows=rows.filter(r=>{
                    if(r.type===EVENT_TYPE.AthleteCountMilestone) return false;
                    return feedRowSlugs(r).includes(target);
                });

                rows = rows.map(row => ({ ...row }));
                rows.forEach(r=>{
                    if(r.type===EVENT_TYPE.BadgeAward){
                        if(r.primarySlug===target){
                            if(r.isSolo){
                                r.badgeDirection = "solo";
                                r.badgeBurstKey = `${target}|solo|${r.badgeLabel||""}|${r.leagueCategory||""}|${r.leagueValue||""}|${r.place ?? ""}`;
                            }else{
                                r.badgeDirection = "gained";
                                r.badgeBurstKey = `${target}|gained`;
                            }
                            r.otherSlug = null;
                            return;
                        }

                        if(r.prevSlug===target || (Array.isArray(r.prevSlugs) && r.prevSlugs.includes(target))){
                            const winner = r.primarySlug;
                            r.badgeDirection = "lost";
                            r.badgeBurstKey = `${target}|lost`;
                            r.otherSlug = winner || null;

                            r.primarySlug = target;
                            r.prevSlug = null;
                            return;
                        }
                    }

                    if(r.type===EVENT_TYPE.NewRank){
                        if(r.prevSlug===target){
                            const winner = r.primarySlug;

                            r.newRankDirection = "lost";
                            r.otherSlug = winner || null;

                            r.primarySlug = target;
                            r.prevSlug = null;
                            return;
                        }
                    }

                    if(r.type===EVENT_TYPE.CrowdAgeTop10Change){
                        if(r.prevSlug===target){
                            const winner = r.primarySlug;

                            r.crowdAgeDirection = "lost";
                            r.otherSlug = winner || null;

                            r.primarySlug = target;
                            r.prevSlug = null;
                            return;
                        }
                    }

                    if(r.type===EVENT_TYPE.AgeImprovementTop10Change || r.type===EVENT_TYPE.PhenoAgeTop10Change){
                        if(r.prevSlug===target){
                            const winner = r.primarySlug;

                            r.improvementDirection = "lost";
                            r.otherSlug = winner || null;

                            r.primarySlug = target;
                            r.prevSlug = null;
                            return;
                        }
                    }
                });
                rows.push(...restored);
            }else{
                rows=rows.filter(r=>
                    r.type!==EVENT_TYPE.SeasonFinalResult &&
                    r.type!==EVENT_TYPE.TestResultAccepted &&
                    (r.type!==EVENT_TYPE.LongevitymaxxingChallengeResult || isAllowedLongevitymaxxingChallengeResult(r, mode)) &&
                    (r.type!==EVENT_TYPE.NewRank || isTop10Rank(r, athletesIndex))).map(row => ({ ...row }));
            }

            rows = applyArrivalOrderEpsilon(rows, 1);
            // Syndication links point to individual awards, including badges the timeline groups or omits.
            const requested = fullTimeline ? requestedHighlight() : null;
            // Retain the announced event itself before a same-day crowd folds it into a different row.
            if (requested?.id && !requested.group) requested.item = rows.find(row => row.id === requested.id);
            const linkedBadge = requested?.item?.type === EVENT_TYPE.BadgeAward ? requested.item : null;
            if (linkedBadge) rows = rows.filter(row => row !== linkedBadge);
            const datedHistory = fullTimeline || !!options?.story;
            rows = groupBadgeBursts(rows, 60000, datedHistory ? { linkedBadge, groupId: requested?.group ? requested.id : null } : null);

            if(!target){
                rows = filterBadgeRowsForMainFeed(rows, mode);
            }
            if (linkedBadge) rows.push(linkedBadge);
            if (!target) rows = groupDayCrowds(rows, athletesIndex);

            if(mode==="highlights"){
                rows = selectHomepageHighlightRows(rows, n);
            }

            rows.sort(compareEventTime);

            rows = groupAthleteBursts(rows, 60000, datedHistory);

            // A profile tells its story by its latest moments and its first one;
            // the rest wait on /events.
            if (options?.story && target) {
                const { head, tail } = options.story;
                const hidden = Math.max(0, rows.length - head - tail);
                if (hidden) rows = rows.slice(0, head).concat(rows.slice(-tail));
                if (root) root.dataset.storyHidden = String(hidden);
            }

            // Only a full set of distinct highlights is prefix-stable. On a
            // sparse feed the requested count changes which repeats are chosen.
            const initialFit = !live && mode === 'highlights' && options?.initialFit
                && rows.length >= options.initialFit.limit && !root.querySelector('tr.main-row')
                ? options.initialFit : null;
            if(n!==null) rows=rows.slice(0,initialFit?.limit ?? n);
            const snapshotFor = feedAthleteSnapshot(athletesIndex);
            const snapshot = fullTimeline ? chapterSnapshot(rows, snapshotFor, !!linkNames) : null;
            if (!live || snapshot === null || snapshot !== loadRoot._chapterSnapshot) {
                renderRows(rows,athletesIndex,!!linkNames,{
                    root, snapshotFor, requested, athletePageTargetSlug: target, openLinksInNewTab, allowBadgeClicks, eventBoardMarkupOptions,
                    seenBefore: fullTimeline ? readSeenAt(pageAthlete ? "viewAll" : mode) : 0,
                    seenMode: (!live && mode !== "athlete") ? mode : null,
                    layoutOnly: !!options?.layoutOnly && !live,
                    fitRows: initialFit?.measure,
                    eagerRows: initialFit ? n : 10
                });
                loadRoot._chapterSnapshot = snapshot;
            } else if (fullTimeline) {
                updateHighlightFlags(loadRoot.querySelector('table')._joinedRows, athletesIndex);
            }
            if (mode !== "athlete" || pageAthlete) {
                feedLoads.set(loadKey, [initialFit ? rows.length : maxRows, showViewAll, athleteId, linkNames, options && { ...options, live: false }]);
                if (live && !pageAthlete) writeSeenAt(mode, rows.reduce((max, r) => Math.max(max, +new Date(r.occurredAt || 0) || 0), 0));
            }
            if(mode === "highlights"){
                window.__homepageLastRenderIds = rows.map(r => r && r.id ? String(r.id) : '').filter(Boolean);
            }
            clearEventsLoadingState(loadRoot, rows.length ? 'Events loaded.' : 'No events yet.');
        })).catch(()=>scoped(()=>{
            if (!current()) return;
            // A missed background refresh leaves the feed as it is.
            if (live) return;
            delete loadRoot._chapterSnapshot;
            loadRoot.style.removeProperty('min-height');
            clearEventsLoadingState(loadRoot, 'Events could not load.');
            const status = loadRoot.querySelector('#eventsStatus');
            if (status) status.setAttribute('role', 'alert');
            renderEventsLoadError(loadRoot, options?.story?.retry ?? options?.retry ?? (() => scoped(() =>
                window.loadEventsTable(maxRows, showViewAll, athleteId, linkNames, options))));
        }));
    };

})();
