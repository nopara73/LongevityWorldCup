(() => {
    "use strict";
    const main = document.querySelector("main");
    const pending = new Map();
    let sequence = 0, hostOrigin, args = {};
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
    function button(label, fn, secondary = false) {
        const node = el("button", label, secondary ? "secondary" : "");
        node.type = "button";
        node.onclick = async () => {
            if (node.disabled) return;
            node.disabled = true;
            main.querySelector('[role="alert"]')?.remove();
            try { await fn(); }
            catch (e) {
                const error = el("p", e.message);
                error.setAttribute("role", "alert");
                main.append(error);
            } finally { node.disabled = false; }
        };
        return node;
    }
    function link(text, url) {
        if (!url || new URL(url, "https://longevityworldcup.com").origin !== "https://longevityworldcup.com")
            return el("span", text);
        const a = el("a", text);
        a.href = url;
        a.target = "_blank";
        a.rel = "noreferrer noopener";
        a.onclick = e => { e.preventDefault(); request("ui/open-link", { url: a.href }).catch(() => {}); };
        return a;
    }
    function header(title, detail) {
        const top = el("header");
        const logo = document.getElementById("site-logo").content.cloneNode(true);
        top.append(logo, div(el("h1", title), el("small", detail)));
        main.replaceChildren(top);
    }
    const signed = (n, precision = 1) => Number.isFinite(n) ? (n > 0 ? "+" : "") + n.toFixed(precision).replace("-", "−") : "—";
    function standings(data) {
        const { rows, total, offset = 0, kind, source } = data;
        const title = kind === "rank" ? "#" + data.first + (data.last !== data.first ? "–" + data.last : "") + " of " + total : data.title;
        const sub = kind === "rank" ? "Hypothetical · " + data.clock + " · " + signed(data.difference) + " years" :
            [data.region && "European flags", data.year, data.asOf || (kind === "challenge" ? "Current 14-day window" : ""),
                total ? (offset + 1) + "–" + (offset + rows.length) + " of " + total : ""].filter(Boolean).join("  /  ");
        header(title, sub);
        if (kind === "rank") main.append(el("small", "Nearby athletes · current places"));
        if (kind === "standings" && !args.year && ["ultimate", "bortz", "pheno", "crowd"].includes(args.view ?? "ultimate")) {
            const views = el("nav");
            for (const [view, label] of [["ultimate", "Ultimate"], ["pheno", "Pheno"], ["bortz", "Bortz"], ["crowd", "Crowd"]]) {
                const tab = button(label, () => load("get_standings", { ...args, view, offset: 0 }), true);
                tab.setAttribute("aria-pressed", String((args.view || "ultimate") === view));
                views.append(tab);
            }
            main.append(views);
        }
        for (const r of rows) {
            const item = el("article");
            const meta = [r.flag, r.track, r.view, r.members && r.rank == null ? "Incomplete team" : null,
                r.currentStreak != null ? r.currentStreak + " day streak" : null,
                r.date?.slice(0, 10), r.description].filter(Boolean).join(" · ");
            if (r.rank != null) item.append(el("b", r.rank, "rank" + (r.rank < 4 ? " top" : "")));
            const label = div(link(r.name, r.url), el("small", meta));
            if (r.members?.length) {
                const team = el("details");
                team.append(el("summary", r.totalAthletes + " athletes"));
                for (const member of r.members) team.append(link(member.name, member.url), el("br"));
                label.append(team);
            }
            item.append(label);
            if (r.score !== undefined) item.append(el("strong", kind === "challenge" ? r.score + " pts" : signed(r.score, r.decimals)));
            main.append(item);
        }
        if (!rows.length) main.append(el("p", "No results in this selection."));
        const footer = el("footer");
        const tool = { standings: "get_standings", highlights: "get_highlights", challenge: "get_challenge", season: "get_season" }[kind];
        if (tool && offset > 0) footer.append(button("Previous", () => load(tool, { ...args, offset: Math.max(0, offset - 10) }), true));
        if (tool && offset + rows.length < total) footer.append(button("Next", () => load(tool, { ...args, offset: offset + 10 })));
        footer.append(link("Open LWC ↗", source));
        main.append(footer);
    }
    function discussions(data) {
        const single = data.kind === "thread";
        header("Challenge discussions", single ? data.date : "");
        for (const post of single ? [data] : data.rows) {
            const section = el("section", null, "thread");
            const welcome = post.text === "participant-joined";
            section.append(el("b", post.name), el("p", welcome ? "Joined the Challenge" : post.text));
            if (single) {
                for (const reply of post.replies) {
                    const line = el("article");
                    line.append(div(el("small", reply.displayName), el("p", reply.body)));
                    section.append(line);
                }
                const text = el("textarea");
                text.maxLength = 500;
                text.placeholder = "Write a public reply";
                text.setAttribute("aria-label", text.placeholder);
                section.append(text, button("Review reply", () => {
                    if (!text.value.trim()) throw new Error("Write a reply first.");
                    return load("preview_reply", {participant: post.participant, day: post.day,
                        systemPost: post.systemPost || undefined, body: text.value.trim()});
                }));
            } else {
                section.append(button(post.replies.length ? "Read replies · " + post.replies.length : "Open thread",
                    () => load("get_thread", {participant: post.participant, day: post.day, systemPost: post.systemPost || undefined}), true));
            }
            main.append(section);
        }
        const footer = el("footer");
        if (single) footer.append(button("All discussions", () => load("get_discussions", {}), true));
        else {
            if (!data.total) main.append(el("small", "No recent discussions."));
            if (data.offset > 0) footer.append(button("Previous", () => load("get_discussions", {offset: data.offset - 10}), true));
            if (data.offset + data.rows.length < data.total)
                footer.append(button("Next", () => load("get_discussions", {offset: data.offset + 10})));
        }
        footer.append(link("Open LWC ↗", data.source));
        main.append(footer);
    }
    function compare(data, clock = "pheno") {
        header("Head to head", "Clock age by test date · years");
        const nav = el("nav");
        for (const key of ["pheno", "bortz"]) {
            const tab = button(key === "pheno" ? "Pheno age" : "Bortz age", () => compare(data, key), true);
            tab.setAttribute("aria-pressed", String(clock === key));
            nav.append(tab);
        }
        main.append(nav);
        const grid = el("section", null, "pair");
        const all = data.athletes.flatMap(a => a.history || []).map(t => t[clock]).filter(Number.isFinite);
        const low = Math.min(...all) - 1, high = Math.max(...all) + 1;
        for (const a of data.athletes) {
            const box = el("section", null, "player");
            const row = a.current || a;
            box.append(link(row.name, row.url));
            if (a.archived) {
                box.append(el("small", "Archived · unranked"));
            } else {
                const tests = a.history.filter(t => Number.isFinite(t[clock]));
                box.append(el("small", "#" + row.rank + " Ultimate · " + row.track), el("h2", signed(row.score) + " y"));
                const last = tests.at(-1);
                if (last) {
                    const chart = document.createElementNS("http://www.w3.org/2000/svg", "svg");
                    chart.setAttribute("viewBox", "0 0 160 68");
                    chart.setAttribute("role", "img");
                    chart.setAttribute("aria-label", tests.map(t => t.date + " " + t[clock].toFixed(1)).join(", "));
                    const start = Date.parse(tests[0].date), end = Date.parse(last.date);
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
                        for (const event of ["pointerenter", "focus", "click"]) dot.addEventListener(event, show);
                        chart.append(dot);
                    });
                    box.append(chart, reading);
                } else box.append(el("small", "No eligible result"));
                if (a.ranks?.length) {
                    const ranks = el("details");
                    ranks.append(el("summary", "League ranks"));
                    for (const entry of a.ranks)
                        ranks.append(el("small", "#" + entry.rank + " · " + (entry.title || entry.league.replaceAll("-", " "))));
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
    function garden(data) {
        const plant = el("section", null, "garden");
        for (const [key, label] of [["sleep", "Sleep"], ["exercise", "Exercise"], ["nutrition", "Nutrition"], ["vices", "Vices"]]) {
            const vitality = Math.max(0, Math.min(1, data[key].vitality));
            const sprout = el("div", "", "sprout");
            sprout.setAttribute("role", "meter");
            sprout.setAttribute("aria-label", label + " vitality");
            sprout.setAttribute("aria-valuenow", String(Math.round(vitality * 100)));
            sprout.style.setProperty("--growth", String(vitality ? .44 + .56 * vitality : 0));
            sprout.append(el("i"));
            const labelNode = el("small", label);
            plant.append(div(sprout, labelNode));
        }
        main.append(plant);
    }
    function progress(data) {
        header(data.displayName, [(data.standing?.score ?? 0) + " pts", (data.standing?.currentStreak ?? 0) + " day streak", data.timeZoneId].join(" · "));
        garden(data.garden);
        for (const d of data.days) {
            const editor = el("details");
            editor.append(el("summary", d.date + (d.countsForScore ? "" : " · Practice") + (d.existing ? " · Edit" : "")));
            const fields = {};
            for (const name of ["sleep", "exercise", "nutrition", "vices"]) {
                const mark = el("label", name[0].toUpperCase() + name.slice(1));
                const input = el("select");
                ["Choose", "No", "Somewhat", "Yes"].forEach((label, i) => input.add(new Option(label, i - 1)));
                input.value = d.existing?.[name] ?? -1;
                fields[name] = input;
                mark.append(input);
                editor.append(mark);
            }
            if (d.existing?.note) editor.append(el("small", d.existing.note));
            editor.append(button("Review check-in", () => {
                const values = { day: d.day };
                for (const [key, input] of Object.entries(fields)) {
                    if (+input.value < 0) throw new Error("Choose all four answers.");
                    values[key] = +input.value;
                }
                return load("preview_check_in", values);
            }));
            main.append(editor);
        }
        if (!data.days.length) main.append(el("p", "Your first check-in opens after your first day."));
    }
    function confirmCard(data, meta) {
        const titles = { join:"Join the Challenge", check_in:"Save check-in", time_zone:"Change time zone",
            remarks:"Update public remarks", reply:"Post public reply", edit_reply:"Edit public reply",
            delete_reply:"Delete reply and attachments", newsletter:"Newsletter", reminders:"Challenge reminders",
            profile_update:"Send for profile review", guess:"Guess My Age" };
        const action = data.action;
        const sub = { join:"Public welcome post and daily reminders", check_in:"Public answers · " + data.date, remarks:data.date,
            reply:[data.recipient, data.date].filter(Boolean).join(" · "),
            profile_update:"LWC will review the request before publication", guess:"Enter your own guess" }[action];
        header(titles[action], [data.reviewer ? "Review sandbox" : "", sub].filter(Boolean).join(" · "));
        const choices = el("footer");
        let busy = false;
        async function save(extra = {}) {
            if (busy) return;
            if (!meta?.ticket) throw new Error("Reopen this preview to confirm.");
            busy = true;
            choices.inert = true;
            try { await load("confirm_" + action, { ticket: meta.ticket, ...extra }); }
            finally { busy = false; choices.inert = false; }
        }
        if (action === "guess") {
            if (!meta?.portrait) throw new Error("Portrait unavailable.");
            const photo = el("img", null, "portrait");
            photo.alt = "Athlete portrait"; photo.src = meta.portrait;
            const age = el("input");
            Object.assign(age, { type: "number", min: "10", max: "110", placeholder: "Years", required: true });
            age.setAttribute("aria-label", "Your age guess");
            main.append(photo, age);
            choices.append(button("Submit my guess", () => {
                if (age.reportValidity()) return save({ guess: +age.value });
            }));
        } else {
            for (const [field, val] of Object.entries(data.values)) {
                if (field === "day" && data.date) continue;
                if (field === "replyId" || (data.recipient && ["participant", "systemPost", "replyTo"].includes(field))) continue;
                const key = field.replace(/([A-Z])/g," $1");
                const value = ["sleep","exercise","nutrition","vices"].includes(field)
                    ? ["No","Somewhat","Yes"][val] : typeof val === "boolean" ? (val ? "Enable" : "Stop") : val;
                const line = el("article");
                line.append(el("small", key), el("b", value || "Remove"));
                main.append(line);
            }
            if (action === "remarks" && data.values.note == null) main.append(el("p", "Remove these remarks."));
            if (action === "check_in" && data.previous?.note && data.values.note == null)
                main.append(el("small", "Keep existing remarks"));
            if (action === "join") choices.append(button("Join + subscribe", () => save({subscribe:true})), button("Join only", () => save({subscribe:false}), true));
            else choices.append(button(action === "delete_reply" ? "Delete" : "Confirm", () => save()));
        }
        choices.append(button("Cancel", () => header("Canceled", "No change was submitted."), true));
        main.append(choices);
    }
    function calculator() {
        header("Biological age", "Local calculation · one draw · no names or dates");
        const units = JSON.parse(document.getElementById("units").textContent);
        const fields = {}, nav = el("nav"), form = el("section"), results = el("section", null, "pair");
        const entries = Object.entries(units);
        let clock = "pheno";
        for (const key of ["pheno", "bortz"]) {
            const tab = button(key === "pheno" ? "Pheno age" : "Bortz age", () => {
                clock = key;
                for (const item of nav.children) item.setAttribute("aria-pressed", String(item === tab));
                for (let i = 10; i < form.children.length; i++) form.children[i].hidden = key === "pheno";
                results.replaceChildren();
            }, true);
            tab.setAttribute("aria-pressed", String(key === clock)); nav.append(tab);
        }
        entries.forEach(([key, [name,,, divisors]], index) => {
            const row = el("div", null, "marker"), input = el("input"), select = el("select");
            Object.assign(input,{type:"number", step:"any", autocomplete:"off", inputMode:"decimal"});
            input.setAttribute("aria-label",name);
            select.setAttribute("aria-label",name + " unit");
            for (const unit of Object.keys(divisors)) select.add(new Option(unit,unit));
            fields[key] = {input, select};
            row.hidden = index >= 10;
            row.append(el("span", name), input, select);
            form.append(row);
        });
        form.oninput = () => results.replaceChildren();
        function compute() {
            const v = {};
            for (const [key,[name, min, max, divisors]] of entries.slice(0, clock === "pheno" ? 10 : entries.length)) {
                const {input, select} = fields[key];
                const unit = select.value;
                let n = input.valueAsNumber / divisors[unit];
                if (key === "hba1c" && unit !== "mmol/mol") {
                    if (unit.startsWith("eAG")) n = (n * (unit === "eAG mmol/L" ? 18.018 : 1) + 46.7) / 28.7;
                    n = 10.929 * (n - 2.15);
                }
                if (["lymphocyte","monocyte_percentage","neutrophil_percentage"].includes(key) && unit !== "%")
                    n = 100 * n / v.wbc;
                if (!Number.isFinite(n) || n < min || n > max) { input.focus(); throw new Error("Check " + name + " and its unit."); }
                v[key] = n;
            }
            const age = window.PhenoAge.calculatePhenoAge([v.age,v.albumin,v.creatinine,v.glucose,Math.log(v.crp / 10),v.wbc,v.lymphocyte,v.mcv,v.rdw,v.alp]);
            function score(label, n, type) {
                if (!Number.isFinite(n)) throw new Error("Check your units.");
                const panel = div(el("small", label), el("h2", n.toFixed(1)), el("b", signed(n-v.age) + " years"));
                panel.append(button("Preview rank", () => load("preview_rank", {clock:type,difference:n-v.age})));
                return panel;
            }
            results.replaceChildren(score("Pheno age", age, "pheno"));
            if (clock === "bortz") {
                const values = window.BortzAge.features.map(({id}) => {
                    if (id === "lymphocyte_percentage") return v.lymphocyte;
                    if (["monocyte_percentage","neutrophil_percentage"].includes(id)) return v.wbc * v[id] / 100;
                    return v[id];
                });
                results.append(score("Bortz age",window.BortzAge.calculateBortzAge(values),"bortz"));
            }
            results.scrollIntoView({block:"nearest"});
        }
        main.append(nav,form,button("Calculate",compute),results,el("small","Rank preview shares only the clock and age difference with LWC."));
    }
    async function load(name, input) {
        const result = await call(name, input);
        args = input;
        render(result);
    }
    function render(result) {
        const data = result.structuredContent;
        try {
            if (!data) return header("Longevity World Cup", result.content?.[0]?.text || "Reopen the card.");
            if (data.kind === "calculator") return calculator();
            if (data.kind === "comparison") return compare(data);
            if (data.kind === "discussions" || data.kind === "thread") return discussions(data);
            if (data.kind === "progress") return progress(data);
            if (data.kind === "confirmation") return confirmCard(data, result._meta);
            if (data.kind === "saved") {
                header(data.message, data.reviewer ? "Review sandbox" : "");
                if (data.garden) {
                    main.append(el("h2", data.currentStreak + " day streak · " + data.totalPoints + " pts"));
                    garden(data.garden);
                }
                if (data.actualAge) main.append(el("h2", "Age " + data.actualAge), el("small", data.crowdAge ? "Crowd age " + data.crowdAge : ""),
                    button("Next portrait", () => load("preview_guess", {})));
                return;
            }
            if (data.joined === false) return header("Longevitymaxxing Challenge","Join to see your progress.");
            standings(data);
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
            context(init.hostContext);
            notify("ui/notifications/initialized", {});
            new ResizeObserver(() => notify("ui/notifications/size-changed", {height:document.body.offsetHeight})).observe(main);
        }).catch(() => header("Longevity World Cup", "Reopen in a supported client."));
})();
