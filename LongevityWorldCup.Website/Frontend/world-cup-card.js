(() => {
    "use strict";
    const main = document.querySelector("main");
    const pending = new Map();
    let sequence = 0, hostOrigin, args = {}, canMessage = false;
    const send = message => parent.postMessage({ jsonrpc: "2.0", ...message }, hostOrigin || "*");
    const notify = (method, params) => send({ method, params });
    function request(method, params) {
        return new Promise((resolve, reject) => {
            const id = ++sequence;
            const timer = setTimeout(() => {
                pending.delete(id);
                reject(new Error("No response. Check the latest status before trying again."));
            }, 30000);
            pending.set(id, result => {
                clearTimeout(timer);
                if (result.error) reject(new Error("Unable to finish. Reopen the card."));
                else resolve(result.result);
            });
            send({ method, params, id });
        });
    }
    async function call(name, input) {
        const result = await request("tools/call", { name, arguments: input });
        if (result.isError) throw new Error(result.content?.[0]?.text || "Please try again.");
        if (!result.structuredContent) throw new Error("No result received.");
        return result;
    }
    const el = (tag, text, cls) => {
        const node = document.createElement(tag);
        if (text != null) node.textContent = text;
        if (cls) node.className = cls;
        return node;
    };
    const div = (...children) => {
        const node = el("div");
        node.append(...children);
        return node;
    };
    // At pinch zoom only part of the frame may be visible.
    const reveal = target => target.scrollIntoView({ block: "nearest", inline: "center", behavior: "instant" });
    main.addEventListener("focusin", ({ target }) => {
        if (target.matches(":focus-visible") && target.matches("nav button, .paging > button, .row-name, .result-step"))
            reveal(target);
    });
    // A shorter final page can shrink the host frame after the focus move.
    window.addEventListener("resize", () => {
        const target = main.querySelector(".row-name:focus, .result-step:focus, h1:focus");
        if (target && document.hasFocus()) reveal(target);
    });
    // Holding Enter must not repeat a request or open a just-revealed profile.
    main.addEventListener("keydown", event => {
        if (event.repeat && event.key === "Enter" && event.target.matches("nav button, .paging > button, article a, .result-step"))
            event.preventDefault();
    });
    function button(label, fn, secondary = false) {
        const node = el("button", label, secondary ? "secondary" : "");
        node.type = "button";
        node.onclick = async () => {
            if (node.disabled || node.hasAttribute("aria-disabled")) return;
            // A disabled view button drops keyboard focus while its rows load.
            if (node.matches("nav button:focus-visible, .paging > button:focus, .result-step:focus")) node.setAttribute("aria-disabled", "true");
            else node.disabled = true;
            main.querySelector('[role="alert"]')?.remove();
            try { await fn(); }
            catch (e) {
                const error = el("p", e.message);
                error.setAttribute("role", "alert");
                main.append(error);
            } finally {
                node.removeAttribute("aria-disabled");
                node.disabled = false;
            }
        };
        return node;
    }
    function resultButton(label, action, secondary) {
        const step = button(label, action, secondary);
        step.classList.add("result-step");
        return step;
    }
    function link(text, url) {
        if (!url || new URL(url, "https://longevityworldcup.com").origin !== "https://longevityworldcup.com")
            return el("span", text);
        const a = el("a", text);
        a.href = url;
        a.target = "_blank";
        a.rel = "noreferrer noopener";
        a.onclick = async e => {
            e.preventDefault();
            try {
                if ((await request("ui/open-link", {url:a.href}))?.isError) throw new Error();
            } catch {
                a.replaceWith(el("small", a.href));
            }
        };
        return a;
    }
    function header(title, detail) {
        const top = el("header");
        const logo = document.getElementById("site-logo").content.cloneNode(true);
        top.append(logo, div(el("h1", title), el("small", detail)));
        main.replaceChildren(top);
    }
    const signed = (n, precision = 1) => Number.isFinite(n) ? (n > 0 ? "+" : "") + n.toFixed(precision).replace("-", "−") : "—";

    function reviewLink(text, url) {
        const review = link(text + " ↗", url);
        review.className = "review";
        return review;
    }
    function filePrompt(track) {
        const prompt = "Can you prepare a private " + track + " results file for me to review on LWC? Use only the measurements I agreed to share from this draw.";
        const ask = button("Ask ChatGPT for my file", async () => {
            if (window.openai?.sendFollowUpMessage) await window.openai.sendFollowUpMessage({prompt});
            else {
                const response = await request("ui/message", {role:"user",content:[{type:"text",text:prompt}]});
                if (response?.isError) throw new Error("Ask for a results file in chat.");
            }
            ask.replaceWith(el("small", "Requested in chat"));
        });
        return ask;
    }
    function entry(data) {
        const { amateur, pro } = data;
        const ready = [pro, amateur].find(t => t.status === "panelReady");
        const start = pro.matched === 0;
        const title = start ? "How to enter" :
            pro.status === "checkDrawYear" ? "Both panels complete" :
            ready ? ready.track + " panel complete" :
            amateur.missing.length === 1 ? "One marker to go" : "Your panel";
        header(title, "One blood draw per clock");
        for (const track of [amateur, pro]) {
            const block = el("section", null, "track");
            const info = div(el("b", track.track), el("small", track.clock === "pheno" ? "Pheno age · All-time" : "Bortz age · " + data.season));
            const summary = el("div", null, "meter");
            const meter = el("progress");
            meter.setAttribute("aria-label", track.track + " markers");
            meter.max = track.required;
            meter.value = track.matched;
            summary.append(info, el("strong", start ? track.required + " markers" : track.matched + " / " + track.required));
            if (!start) summary.append(meter);
            block.append(summary);
            const reason = {
                outsideSeason: "A " + data.season + " draw is required.",
                checkDrawYear: "Check that the draw was in " + data.season + ".",
                seasonClosed: "This season is closed."
            }[track.status];
            if (reason) block.append(el("small", reason, "reason"));
            const missing = track.missing;
            if (missing.length > 0) {
                const list = el("div", null, "missing");
                for (const marker of missing) list.append(el("span", marker));
                if (missing.length > 4) {
                    const details = el("details");
                    details.append(el("summary", (track.matched ? missing.length + " missing" : "Required markers")), list);
                    block.append(details);
                } else {
                    list.prepend(el("small", "Missing"));
                    block.append(list);
                }
            }
            if (start) block.append(reviewLink("Open " + track.clock + " calculator", track.calculator));
            else if (track.status === "panelReady" || track.status === "checkDrawYear") {
                const actions = el("div", null, "actions");
                if (track.status === "panelReady" && (canMessage || window.openai?.sendFollowUpMessage))
                    actions.append(filePrompt(track.track));
                actions.append(reviewLink("Review " + track.clock + " results", track.import));
                block.append(actions);
            }
            main.append(block);
        }
        const foot = el("footer");
        foot.append(el("small", ready ? "To apply, review your measurements on LWC and add your profile and proof." :
            start ? "Tell ChatGPT which markers you have from one draw." : "LWC reviews each application and its proof."), link("Entry rules ↗", data.source));
        main.append(foot);
    }
    const place = (first, last) => "#" + first + (last !== first ? "–" + last : "");
    function scorerCount(count) {
        const label = el("span", count + " / 3", "scorer-count");
        label.setAttribute("role", "img");
        label.setAttribute("aria-label", count + " of 3 scorers");
        const slots = el("span");
        for (let i = 0; i < 3; i++) slots.append(el("i", null, i < count ? "filled" : ""));
        label.append(slots);
        return label;
    }
    function resultBlock(text) {
        const block = el("textarea");
        block.readOnly = true;
        block.value = text;
        block.setAttribute("aria-label", "Results for the LWC calculator");
        block.onclick = () => block.select();
        return block;
    }
    function rankActions(data, resultText) {
        const box = el("section", null, "rank-actions");
        const actions = el("div", null, "actions");
        const note = el("small", resultText ? "Copy your measurements, then paste them on LWC." :
            "Review one draw, then choose Join the leaderboard.");
        note.setAttribute("role", "status");
        const review = reviewLink("Review on LWC", resultText ? data.calculator + "#paste-results" : (data.import || data.calculator + "#import-results"));
        if (resultText) {
            const copy = button("Copy results", async () => {
                const text = resultText();
                const focus = document.activeElement;
                try {
                    await navigator.clipboard.writeText(text);
                    note.textContent = "Results copied. Paste them on LWC to review your draw.";
                    copy.textContent = "Copy again";
                } catch {
                    // Embedded hosts can restrict the clipboard. Keep a selectable local fallback.
                    if (!copy.isConnected || document.activeElement !== focus) return;
                    const block = resultBlock(text);
                    note.textContent = "Copy the selected block, then paste it on LWC.";
                    copy.remove();
                    box.append(block);
                    block.focus();
                    block.select();
                }
            }, true);
            actions.append(copy);
        }
        actions.append(review);
        box.append(actions, note);
        return box;
    }

    function focusRow(index) {
        const name = main.querySelectorAll(".row-name")[index];
        if (!name) return;
        // Some standings have a name without a profile link.
        if (!name.matches("a")) name.tabIndex = -1;
        name.focus({ preventScroll: true });
        if (!name.matches(":focus-visible")) reveal(name);
    }
    // Read focus just before replacing a view. A delayed reply may arrive
    // after another button was reached, or after focus left the card.
    function keepViewFocus(update) {
        const focused = document.hasFocus() && main.querySelector("nav button:focus-visible, .paging > button[aria-disabled]:focus");
        update();
        if (!focused) return;
        if (focused.matches(".paging > button")) focusRow(0);
        else [...main.querySelectorAll("nav button")].find(button => button.textContent === focused.textContent)?.focus();
    }
    function standings(data, expanded = false, backToResults, resultText) {
        const { rows, total, offset = 0, kind, source } = data;
        const projection = kind === "rank" && data.projection;
        const short = !expanded && kind !== "rank" && !data.around && rows.length > 5;
        const visible = projection ? projection.nearby.map(p => {
            // Preserve the API's projected positions and join the profile links
            // from the current (pre-insertion) standings.
            const profile = p.isHypothetical ? null : rows.find(r => r.rank === (p.rank < projection.rank ? p.rank : p.rank - 1));
            return { ...profile, name:p.name, rank:p.rank, projected:p.isHypothetical, track:p.category, score:p.ageDifference };
        }) : short ? rows.slice(0, 5) : rows;
        const title = kind === "rank" ? place(data.first, data.last) + " of " + total + " · Ultimate" :
            data.region === "Europe" ? data.title.replace(/\b\d+ Flags\b/, "European") : data.title;
        const basis = {
            season: "Recorded finishes", challenge: "Current 14-day window", holders: "Current badge holders",
            events: "Event dates · UTC", movement: "Compared with last " + data.period,
            roster: data.status === "archived" ? "Unranked" : "Ultimate rank · " + data.label + (data.direction === "asc" ? " ↑" : " ↓")
        }[kind] || (data.year ? data.year + " · Latest vs. worst" : data.asOf);
        const teamStatus = { ranked: "Ranked", incomplete: "Incomplete", oneShort: "1 scorer short", twoShort: "2 scorers short" }[data.teamStatus];
        const sub = kind === "rank" ? "Hypothetical · " + data.clock + " · " + signed(data.difference) + " years" :
            [teamStatus, data.region && "Represented flags", basis, total > 1 && visible.length ?
                (offset + 1) + "–" + (offset + visible.length) + " of " + total : ""].filter(Boolean).join("  /  ");
        header(title, sub);
        if (kind === "rank") {
            const track = el("section", null, "track");
            const league = data.clockLeague;
            track.append(el("b", place(data.trackFirst, data.trackLast) + " of " + data.trackTotal + " · " + data.track));
            if (league) track.append(el("br"), link(place(league.first, league.last) + " of " + league.total + " · " + league.title, league.source));
            track.append(el("small", data.first !== data.last || (league && league.first !== league.last) ?
                "A tie depends on the age tiebreaker." : "Pro ranks ahead of Amateur in Ultimate."));
            main.append(track, el("small", projection ? "Projected order" : "Nearby athletes · current places"));
        }
        const { around, ...pageArgs } = args;
        if (kind === "standings" && !around && !args.year && ["ultimate", "bortz", "pheno", "crowd"].includes(args.view ?? "ultimate")) {
            const views = el("nav");
            for (const [view, label] of [["ultimate", "Ultimate"], ["pheno", "Pheno"], ["bortz", "Bortz"], ["crowd", "Crowd"]]) {
                const tab = button(label, () => load("get_standings", { ...args, view, offset: 0 }), true);
                tab.setAttribute("aria-pressed", String((args.view || "ultimate") === view));
                views.append(tab);
            }
            main.append(views);
        }
        for (const r of visible) {
            const item = el("article");
            const awardPlace = r.awards?.length === 1 ? r.awards[0].place : null;
            const rank = r.rank ?? awardPlace;
            if (r.projected || (data.around && r.slug === data.around)) item.className = "focus-row";
            const meta = [r.flag, r.track, r.division, r.generation, r.view, r.members && r.rank == null ? "Incomplete team" : null,
                kind === "movement" && (r.previousRank ? "Previously #" + r.previousRank : "No previous placement"),
                r.currentStreak != null ? r.currentStreak + " day streak" : null,
                r.date?.slice(0, 10), r.description].filter(Boolean).join(" · ");
            if (rank != null) item.append(el("b", rank, "rank" + (rank < 4 ? " top" : "")));
            const name = link(r.name, r.url);
            name.className = "row-name";
            const label = div(name, el("small", meta));
            for (const award of r.awards || [])
                label.append(el("small", [award.league || award.category, !awardPlace && award.place && "#" + award.place].filter(Boolean).join(" · ")));
            if (kind === "roster" && r.text && ["lastTest", "firstTest"].includes(data.sort))
                label.append(el("small", r.text));
            if (r.members?.length) {
                const team = el("details");
                const n = r.members.length;
                team.append(el("summary", r.eligible > n ? "Top " + n + " of " + r.eligible : n + (n === 1 ? " scorer" : " scorers")));
                for (const member of r.members) team.append(link(member.name, member.url), el("br"));
                label.append(team);
            }
            item.append(label);
            if (kind === "movement" && r.placesGained != null) {
                const gain = r.placesGained;
                const move = el("strong", (gain > 0 ? "↑ " : gain < 0 ? "↓ " : "") + Math.abs(gain));
                move.setAttribute("aria-label", gain ? Math.abs(gain) + (gain > 0 ? " places up" : " places down") : "No change");
                item.append(move);
            }
            if (kind === "roster" && r.number != null)
                item.append(el("strong", r.number.toFixed(data.decimals) + (data.unit ? " " + data.unit : "")));
            if (r.members && r.rank == null) item.append(scorerCount(r.members.length));
            else if (r.score !== undefined) item.append(el("strong", kind === "challenge" ? r.score + " pts" : signed(r.score, r.decimals)));
            main.append(item);
        }
        if (!rows.length) main.append(el("p", kind === "movement" && data.withoutPreviousRank && !total && !args.direction
            ? "No saved placements for this period." : "No results in this selection."));
        const footer = el("footer", null, "paging");
        const tool = { standings: "get_standings", highlights: "get_highlights", challenge: "get_challenge", season: "get_season",
            roster: "list_athletes", holders: "get_badge_holders", events: "list_events", movement: "get_rank_changes" }[kind];
        if (tool && offset > 0) footer.append(button("Previous", () => load(tool, { ...pageArgs, offset: Math.max(0, offset - 10) }), true));
        if (short) footer.append(button("Show " + (rows.length - visible.length) + " more", () => {
            standings(data, true);
            focusRow(visible.length);
        }, true));
        else if (tool && offset + rows.length < total) footer.append(button("Next", () => load(tool, { ...pageArgs, offset: offset + 10 })));
        if (kind === "rank") {
            main.append(rankActions(data, resultText));
            const apply = el("details");
            apply.append(el("summary", "How to apply"),
                el("small", "Check the markers from one draw, then add your profile and proof on LWC."),
                resultButton("Check entry requirements", () => load("check_entry", {}, {backToResults}), true));
            footer.append(apply);
        }
        footer.append(link("Open LWC ↗", source));
        main.append(footer);
    }
    function flagTeam(data) {
        header(data.flag, data.athletes + (data.athletes === 1 ? " athlete" : " athletes") + " · Flag standings" + (data.year ? " · " + data.year : ""));
        for (const view of data.competitions) {
            const row = el("article", null, "team-score");
            const members = el("details", null, "scorers");
            const title = el("summary", view.name);
            const clock = view.view === "ultimate" && view.clock ? view.clock + " age" : "";
            title.append(el("small", [clock, view.eligible + " eligible"].filter(Boolean).join(" · ")));
            members.append(title);
            for (const athlete of view.members) {
                const item = div(link(athlete.name, athlete.url), el("b", signed(athlete.score)));
                members.append(item);
            }
            members.append(link("Flag standings ↗", view.url));
            row.append(el("b", view.rank ?? "—", "rank" + (view.rank && view.rank < 4 ? " top" : "")), members,
                view.rank ? el("strong", signed(view.score)) : scorerCount(view.members.length));
            main.append(row);
        }
        main.append(link("Open " + data.flag + " ↗", data.source));
    }
    function flagComparison(data, focusedFlag) {
        header("Flag comparison", "Team totals in years · " + (data.year || data.asOf));
        const table = el("table", null, "flag-comparison");
        const head = table.createTHead().insertRow();
        head.append(el("th", "League"));
        const original = args;
        let restoreFocus;
        for (const team of data.competitions[0].teams) {
            const cell = el("th");
            cell.scope = "col";
            const open = button(team.flag, () => {
                const input = { flag:team.flag };
                for (const key of ["view", "filters", "year"]) if (original[key] != null) input[key] = original[key];
                return load("get_flag_team", input, {
                    backToResults() {
                        args = original;
                        flagComparison(data, team.flag);
                    }
                });
            }, true);
            open.setAttribute("aria-label", "Show scorers for " + team.flag);
            if (focusedFlag === team.flag) restoreFocus = open;
            cell.append(open);
            head.append(cell);
        }
        const body = table.createTBody();
        for (const match of data.competitions) {
            const row = body.insertRow();
            const label = el("th");
            label.scope = "row";
            label.append(link(match.name, match.url));
            if (match.status === "score") label.append(el("small", "Gap " + (match.yearsToTie < 0.01 ? "<0.01" : match.yearsToTie.toFixed(2))));
            if (match.status === "tied") label.append(el("small", "Tied"));
            row.append(label);
            for (const team of match.teams) {
                const cell = row.insertCell();
                if (team.rank == null) {
                    cell.append(scorerCount(3 - team.scorersNeeded));
                    continue;
                }
                if (match.ahead === team.flag) cell.className = "ahead";
                cell.append(el("b", "#" + team.rank), el("small", signed(team.score, 2)));
                if (match.status === "clockPriority") cell.append(el("small", team.clock));
            }
        }
        main.append(table);
        restoreFocus?.focus();
    }
    function compare(data, clock = "pheno") {
        header(data.athletes.length > 1 ? "Head to head" : "Athlete results", "Best age difference · Clock age by test date");
        const nav = el("nav");
        for (const key of ["pheno", "bortz"]) {
            const tab = button(key === "pheno" ? "Pheno age" : "Bortz age", () => keepViewFocus(() => compare(data, key)), true);
            tab.setAttribute("aria-pressed", String(clock === key));
            nav.append(tab);
        }
        main.append(nav);
        const grid = el("section", null, "pair");
        const history = data.athletes.flatMap(a => a.history || []).filter(t => Number.isFinite(t[clock]));
        const all = history.map(t => t[clock]);
        const dates = history.map(t => Date.parse(t.date));
        const start = Math.min(...dates), end = Math.max(...dates);
        const low = Math.min(...all) - 1, high = Math.max(...all) + 1;
        for (const a of data.athletes) {
            const box = el("section", null, "player");
            const row = a.current || a;
            box.append(link(row.name, row.url));
            if (a.archived) {
                box.append(el("small", "Archived · unranked"));
            } else {
                const tests = a.history.filter(t => Number.isFinite(t[clock]));
                box.append(el("small", "#" + row.rank + " Ultimate · " + row.track), el("h2", Number.isFinite(a.bestDifference?.[clock]) ? signed(a.bestDifference[clock]) + " y" : "—"));
                const last = tests.at(-1);
                if (last) {
                    const chart = document.createElementNS("http://www.w3.org/2000/svg", "svg");
                    chart.setAttribute("viewBox", "0 0 160 68");
                    chart.setAttribute("role", "img");
                    chart.setAttribute("aria-label", tests.map(t => t.date + " " + t[clock].toFixed(1)).join(", "));
                    const points = tests.map(t => [start === end ? 80 : 6 + 148 * (Date.parse(t.date) - start) / (end - start), 62 - 56 * (t[clock] - low) / (high - low)]);
                    const line = document.createElementNS(chart.namespaceURI, "polyline");
                    line.setAttribute("points", points.map(p => p.join(",")).join(" "));
                    chart.append(line);
                    const reading = el("small", last.date + " · " + last[clock].toFixed(1));
                    points.forEach(([x,y], i) => {
                        const dot = document.createElementNS(chart.namespaceURI, "circle");
                        dot.setAttribute("cx", x); dot.setAttribute("cy", y); dot.setAttribute("r", 3.5);
                        const show = () => { reading.textContent = tests[i].date + " · " + tests[i][clock].toFixed(1); };
                        dot.setAttribute("tabindex", "0");
                        dot.setAttribute("aria-label", tests[i].date + " · " + tests[i][clock].toFixed(1));
                        for (const event of ["pointerenter", "focus", "click"]) dot.addEventListener(event, show);
                        chart.append(dot);
                    });
                    box.append(chart, reading);
                } else box.append(el("small", "No eligible result"));
                if (a.ranks?.length) {
                    const ranks = el("details");
                    ranks.append(el("summary", "League ranks"));
                    for (const entry of a.ranks)
                        ranks.append(button("#" + entry.rank + " · " + entry.title, () =>
                            load("get_standings", {view:entry.league, around:row.slug}), true));
                    box.append(ranks);
                }
                if (a.badges?.length) {
                    const list = el("details");
                    list.append(el("summary", a.badges.length + " badges"));
                    for (const b of a.badges) list.append(el("small", [b.place && "#" + b.place, b.label, b.league].filter(Boolean).join(" · ")));
                    box.append(list);
                }
            }
            grid.append(box);
        }
        main.append(grid);
    }

    // The fallback never sends the pasted text or measurements to the host.
    // Rank previews share only the clock and the signed, unrounded difference.
    function censor(data) {
        header("Censor proof", "On your device · No upload");
        main.append(el("p", data.instructions), reviewLink("Open proof editor", data.source));
        for (const [key, title] of [["hide","What to hide"],["identity","Name and birth date"],["keep","What to keep"],["review","Final checks"]]) {
            const section = el("details");
            section.open = key === "hide";
            section.append(el("summary", title), ...data.rules[key].map(line => el("p", line)));
            main.append(section);
        }
    }
    function calculator(data) {
        header("Score one draw", "Calculated here · No names, dates or reports");
        const units = JSON.parse(document.getElementById("units").textContent);
        const compact = s => s.toLowerCase().replace(/[μµ]/g,"u").replace(/[⁹³⁶¹²]/g, c => "93612"["⁹³⁶¹²".indexOf(c)]).replace(/[\s_^.-]/g,"");
        const ids = new Map([["age","age"],["hscrp","crp"],["lymphocytes","lymphocyte"],["rdwcv","rdw"],["bun","urea"]]);
        for (const [id,[label]] of Object.entries(units)) {
            ids.set(compact(id),id);
            ids.set(compact(label),id);
        }
        const input = el("textarea");
        Object.assign(input, { rows: 4, placeholder: "Age 45 years\nAlbumin 4.4 g/dL\nGlucose 89 mg/dL\n…", maxLength: 2048, spellcheck: false, autocomplete: "off" });
        input.setAttribute("aria-label", "Age at draw and measurements with units, one per line");
        const results = el("section");
        const editor = el("details", null, "editor");
        editor.open = true;
        const examples = el("details");
        examples.append(el("summary", "Marker names and units"));
        for (const [label,,, allowed] of Object.values(units))
            examples.append(el("small", label + " · " + Object.keys(allowed).join(" / ")));
        const keys = type => [...new Set([...(type === "pheno" ? window.PhenoAge.biomarkers : window.BortzAge.features)
            .map(f => ({rcdw:"rdw", ap:"alp", lymphocyte_percentage:"lymphocyte"})[f.id] || f.id), "wbc"])];
        function parse() {
            const panel = new Map();
            for (const [i,line] of input.value.trim().split(/\r?\n/).entries()) {
                if (!line.trim()) continue;
                const match = /^(.+?)\s*[:=]?\s+(\d+(?:\.\d+)?|\.\d+)\s*(.+?)\s*$/.exec(line);
                const label = match && compact(match[1]);
                const id = ids.get(label);
                if (!id || panel.has(id)) throw new Error("Check line " + (i+1) + ". Use each marker once, with its unit.");
                const allowed = units[id][3];
                const unit = Object.keys(allowed).find(u => compact(u) === (label === "bun" ? "bun" : "") + compact(match[3]));
                if (!unit) throw new Error("Check the unit for " + units[id][0] + ".");
                panel.set(id, [+match[2],unit]);
            }
            const v = {};
            for (const [key,[name, min, max, divisors]] of Object.entries(units)) {
                if (!panel.has(key)) continue;
                const [amount, unit] = panel.get(key);
                let n = amount / divisors[unit];
                if (key === "hba1c" && unit !== "mmol/mol") {
                    if (unit.startsWith("eAG")) n = (n * (unit === "eAG mmol/L" ? 18.018 : 1) + 46.7) / 28.7;
                    n = 10.929 * (n - 2.15);
                }
                if (["lymphocyte","monocyte_percentage","neutrophil_percentage"].includes(key) && unit !== "%") {
                    if (!v.wbc) throw new Error("Include WBC to convert blood cell counts.");
                    n = 100 * n / v.wbc;
                }
                if (!Number.isFinite(n) || n < min || n > max) throw new Error("Check " + name + " and its unit.");
                v[key] = n;
            }
            return v;
        }
        function resultText(v, type) {
            const values = Object.keys(units).filter(id => id !== "age" && keys(type).includes(id));
            return ["LWC/1 " + type, ...values.map(id =>
                id + " " + Number(v[id].toPrecision(15)) + " " + Object.keys(units[id][3])[0])].join("\n");
        }
        function transfer(v, type, box) {
            const block = resultBlock(resultText(v, type));
            box.append(el("small", "Copy this block, then paste it on LWC."), block,
                reviewLink("Review on LWC", (type === "pheno" ? data.source : data.pro) + "#paste-results"));
            block.focus();
            block.select();
        }
        function preview(type, difference, row, values) {
            const current = Array.from(main.children);
            const previewButton = row.querySelector(".result-step");
            const backToResults = () => {
                main.replaceChildren(...current);
                previewButton.focus({ preventScroll: true });
                reveal(previewButton);
            };
            return load("preview_rank", {clock:type,difference}, {
                from: row, backToResults, resultText: () => resultText(values, type)
            });
        }
        function compute() {
            const v = parse();
            if (!Object.keys(v).length) throw new Error("Paste the age and measurements from one draw.");
            results.replaceChildren();
            for (const type of ["pheno", "bortz"]) {
                const row = el("section", null, "track");
                row.append(el("b", type === "pheno" ? "Amateur · Pheno age" : "Pro · Bortz age"));
                const missing = keys(type).filter(id => !(id in v)).map(id => units[id][0]);
                if (missing.length) {
                    row.append(el("small", "Missing " + missing.join(", ")));
                } else {
                    const markers = type === "pheno"
                        ? [v.age,v.albumin,v.creatinine,v.glucose,Math.log(v.crp / 10),v.wbc,v.lymphocyte,v.mcv,v.rdw,v.alp]
                        : window.BortzAge.features.map(({id}) => {
                            if (id === "lymphocyte_percentage") return v.lymphocyte;
                            if (["monocyte_percentage","neutrophil_percentage"].includes(id)) return v.wbc * v[id] / 100;
                            return v[id];
                        });
                    const n = type === "pheno" ? window.PhenoAge.calculatePhenoAge(markers) : window.BortzAge.calculateBortzAge(markers);
                    if (!Number.isFinite(n)) throw new Error("Check your values and units.");
                    row.append(el("h2", n.toFixed(1) + " · " + signed(n - v.age) + " years"));
                    const details = el("details", null, "breakdown");
                    const add = (label, value) => details.append(div(el("span", label), el("b", value)));
                    details.append(el("summary", "Score details"));
                    add("Clock age ÷ age at draw", (n / v.age).toFixed(3) + "×");
                    if (type === "pheno") {
                        details.append(el("small", "Model contributions · years"));
                        for (const domain of ["Liver", "Kidney", "Metabolic", "Inflammation", "Immune"])
                            add(domain, signed(window.PhenoAge["calculate" + domain + "PhenoAgeContributor"](markers), 2));
                    } else {
                        add("Acceleration", signed(window.BortzAge.calculateBAA(markers), 2) + " years");
                        details.append(el("small", "Derived counts · 10⁹/L"));
                        for (const id of ["monocyte_percentage","neutrophil_percentage"])
                            add(units[id][0], markers[window.BortzAge.features.findIndex(f => f.id === id)].toFixed(3));
                    }
                    row.append(details);
                    const footer = el("footer");
                    const copy = button("Prepare results", () => { copy.remove(); transfer(v, type, row); }, true);
                    footer.append(resultButton("Preview rank", () => preview(type,n-v.age,row,v)), copy);
                    row.append(footer);
                }
                results.append(row);
            }
            results.append(el("small", "Preview shares only the clock and age difference. Prepared results contain measurements for you to copy."));
            editor.open = false;
            editor.querySelector("summary").hidden = false;
        }
        const toggle = el("summary", "Edit numbers");
        toggle.hidden = true;
        input.oninput = () => results.replaceChildren();
        const clear = button("Clear", () => {
            input.value = "";
            results.replaceChildren();
            toggle.hidden = true;
            input.focus();
        }, true);
        editor.append(toggle, input, div(button("Calculate", compute), clear), examples);
        main.append(editor, results);
    }
    let navigation = 0;
    async function load(name, input, {from = main.firstElementChild, backToResults, resultText} = {}) {
        // A newer request supersedes this one. Editing or clearing a draw
        // also removes its result row without replacing the card header.
        const turn = ++navigation;
        const current = () => turn === navigation && from.isConnected;
        let result;
        try { result = await call(name, input); }
        catch (error) {
            if (current()) throw error;
            return;
        }
        if (!current()) return;
        args = input;
        const showResult = document.hasFocus() && main.querySelector(".result-step[aria-disabled]:focus");
        keepViewFocus(() => render(result, backToResults, resultText));
        if (backToResults) main.append(resultButton("Back to results", backToResults, true));
        if (showResult) {
            const title = main.querySelector("h1");
            title.tabIndex = -1;
            title.focus({ preventScroll: true });
            reveal(title);
        }
    }
    function render(result, backToResults, resultText) {
        const data = result.structuredContent;
        try {
            if (!data) return header("Longevity World Cup", result.content?.[0]?.text || "Reopen the card.");
            if (data.kind === "entry") return entry(data);
            if (data.kind === "calculator") return calculator(data);
            if (data.kind === "censor") return censor(data);
            if (data.kind === "team") return flagTeam(data);
            if (data.kind === "flagComparison") return flagComparison(data);
            if (data.kind === "comparison") return compare(data);
            standings(data, false, backToResults, resultText);
        } catch { header("Unable to display this result", "Reopen the card."); }
    }
    function context(info) {
        if (info?.theme === "light" || info?.theme === "dark") {
            document.documentElement.style.colorScheme = info.theme;
            document.documentElement.dataset.theme = info.theme;
        }
    }
    window.addEventListener("message", e => {
        if (e.source !== parent || (hostOrigin && e.origin !== hostOrigin)) return;
        const m = e.data;
        if (m?.jsonrpc !== "2.0") return;
        if (pending.has(m.id)) {
            if (m.id === 1 && e.origin !== "null") hostOrigin = e.origin;
            pending.get(m.id)(m); pending.delete(m.id);
        } else if (m.method === "ui/notifications/tool-result") render(m.params);
        else if (m.method === "ui/notifications/tool-input") args = m.params.arguments || {};
        else if (m.method === "ui/notifications/host-context-changed") context(m.params);
        else if (m.method === "ui/resource-teardown") { main.replaceChildren(); send({id:m.id,result:{}}); }
    });
    request("ui/initialize", {appInfo:{name:"longevity-world-cup",version:"1.0.0"},appCapabilities:{},protocolVersion:"2026-01-26"})
        .then(init => {
            canMessage = Boolean(init.hostCapabilities?.message?.text);
            context(init.hostContext);
            notify("ui/notifications/initialized", {});
            new ResizeObserver(() => notify("ui/notifications/size-changed", {height:document.body.offsetHeight})).observe(main);
        }).catch(() => header("Longevity World Cup", "Reopen in a supported client."));
})();
