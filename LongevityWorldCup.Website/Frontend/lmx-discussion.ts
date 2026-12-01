// Longevitymaxxing discussion as conversation threads.
//
// lmx-discussion.css owns how a thread looks; this classic script only
// measures and choreographs:
// - Thread lines: each post's line starts under the author's avatar and ends in
//   a curve into its last reply's avatar; every reply hooks in with its own
//   curve. Geometry is measured, so wrapped names, videos and photos never
//   leave a line floating.
// - Arrivals: earlier replies, new replies, new posts and open composers
//   settle in instead of popping. Only things the visitor has not seen yet
//   move, so re-renders and live refreshes stay still.
// - Entrances: a conversation just below the screen rises once as it is
//   scrolled to, its bubbles following.
//
// longevitymaxxing.ts keeps every behaviour; nothing here changes wording.

interface LwcLmxDiscussionApi {
    readonly measure: () => void;
}

interface Window {
    LwcLmxDiscussion: LwcLmxDiscussionApi;
}

(() => {
    if (window.LwcLmxDiscussion) return;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    const EASE = "cubic-bezier(0.2, 0, 0, 1)";

    const visible = (el: Element | null): el is HTMLElement => !!el && el instanceof HTMLElement && el.getClientRects().length > 0;

    // ------------------------------------------------------------ geometry
    function measureNote(note: HTMLElement, writes: (() => void)[]): void {
        const style = (element: HTMLElement, name: string, value: string): void => {
            if (element.style.getPropertyValue(name) !== value) writes.push(() => element.style.setProperty(name, value));
        };
        const avatar = note.querySelector<HTMLElement>(":scope > .lmx-discussion-post-header .lmx-discussion-author-avatar");
        const replies = note.querySelector<HTMLElement>(":scope > .lmx-discussion-replies");
        const quick = note.querySelector<HTMLElement>(":scope > .lmx-discussion-quick-reply");
        // Advice has its own nested branches and archived conversations.
        // Only the flat reply list has the geometry described by this rail.
        if (!visible(avatar) || !visible(replies) || replies.classList.contains("lmx-advice-replies")) {
            if (quick?.hasAttribute("data-lmx-line")) writes.push(() => quick.removeAttribute("data-lmx-line"));
            return;
        }
        const ar = avatar.getBoundingClientRect();
        const rr = replies.getBoundingClientRect();
        // On phones the post text runs under the author row, so the line starts
        // at the replies instead of cutting through the text and media.
        const body = note.querySelector<HTMLElement>(":scope > :is(.lmx-post-editor, p, .lmx-note-photo-grid, .lmx-announcement-content)");
        // Announcements indent their content with padding rather than margin.
        const bodyStart = visible(body)
            ? body.getBoundingClientRect().left + body.clientLeft + parseFloat(getComputedStyle(body).paddingLeft)
            : Infinity;
        const stacked = bodyStart < ar.right - 2;
        const railCenter = stacked ? rr.left + 1 : ar.left + ar.width / 2;
        const items = Array.from(replies.querySelectorAll<HTMLElement>(":scope > .lmx-discussion-reply-list > .lmx-discussion-reply-item")).filter(visible);
        // The line starts just under the post avatar and ends at the last reply's curve
        // (or on the "earlier replies" node when nothing is expanded yet).
        style(replies, "--lmx-rail-reach", stacked ? "0px" : `${Math.max(0, rr.top - ar.bottom - 6)}px`);
        style(replies, "--lmx-rail-x", `${railCenter - rr.left - replies.clientLeft - 1}px`);
        replies.querySelectorAll<HTMLElement>(":scope > .lmx-discussion-replies-toggle").forEach(toggle => {
            if (visible(toggle)) style(toggle, "--lmx-node-x", `${railCenter - toggle.getBoundingClientRect().left}px`);
        });
        let endY = rr.top;
        items.forEach(item => {
            const face = item.querySelector<HTMLElement>(":scope > .lmx-discussion-reply-meta .lmx-discussion-author-avatar");
            if (!visible(face)) return;
            const ir = item.getBoundingClientRect();
            const fr = face.getBoundingClientRect();
            const cy = fr.top + fr.height / 2;
            style(item, "--lmx-elbow-y", `${cy - ir.top}px`);
            style(item, "--lmx-elbow-x", `${railCenter - 1 - ir.left}px`);
            style(item, "--lmx-elbow-w", `${Math.max(6, fr.left - railCenter - 3)}px`);
            const elbowHeight = window.matchMedia("(max-width: 600px)").matches ? 10 : 14;
            endY = Math.max(endY, cy - elbowHeight);
        });
        if (!items.length) {
            const node = Array.from(replies.querySelectorAll<HTMLElement>(":scope > .lmx-discussion-replies-toggle")).find(visible);
            if (node) { const nr = node.getBoundingClientRect(); endY = nr.top + nr.height / 2; }
        }
        style(replies, "--lmx-rail-tail", `${Math.max(0, rr.bottom - endY)}px`);
        if (visible(quick)) {
            // The line runs on to your own, still empty, bubble.
            const qr = quick.getBoundingClientRect();
            style(quick, "--lmx-quick-x", `${railCenter - 1 - qr.left - quick.clientLeft}px`);
            style(quick, "--lmx-quick-y", `${endY - qr.top - quick.clientTop}px`);
            style(quick, "--lmx-quick-w", stacked ? "2px" : `${Math.max(6, qr.left - railCenter + 2)}px`);
            style(quick, "--lmx-quick-h", `${Math.max(0, (stacked ? qr.top : qr.top + qr.height / 2) - endY)}px`);
            const reach = stacked ? "above" : "beside";
            if (quick.dataset.lmxLine !== reach) writes.push(() => { quick.dataset.lmxLine = reach; });
        }
        if (!replies.hasAttribute("data-lmx-thread")) writes.push(() => { replies.dataset.lmxThread = ""; });
    }

    const pendingNotes = new Set<HTMLElement>();
    let noteResizeObserver: ResizeObserver | null = null;
    let queued = false;
    function measure(): void {
        document.querySelectorAll<HTMLElement>("#lmxNotes > article.lmx-note").forEach(note => pendingNotes.add(note));
        queueMeasure();
    }

    function queueNote(note: HTMLElement): void {
        pendingNotes.add(note);
        queueMeasure();
    }

    function queueMeasure(): void {
        if (queued) return;
        queued = true;
        requestAnimationFrame(() => {
            queued = false;
            const notes = document.getElementById("lmxNotes");
            const posts = [...pendingNotes].filter(note => note.parentElement === notes);
            pendingNotes.clear();
            if (!notes) return;
            if (!posts.length) return;
            // Read layout boxes, not the temporary translate/scale of arrivals.
            // Restore the animation before this frame is painted.
            const moving = arrivals.size > 0;
            if (moving) notes.classList.add("lmx-discussion-measuring");
            try {
                // Finish every geometry read before writing styles, including across posts.
                const writes: (() => void)[] = [];
                posts.forEach(note => measureNote(note, writes));
                writes.forEach(write => write());
            }
            finally { if (moving) notes.classList.remove("lmx-discussion-measuring"); }
        });
    }

    // ------------------------------------------------------------ arrivals
    const seen = new Set<string>();
    const composers = new WeakSet<HTMLElement>();
    const arrivals = new Set<Animation>();
    type ArrivalKind = "reply" | "post" | "composer";
    let settled = false;
    const keyOf = (el: HTMLElement): string | null =>
        el.querySelector<HTMLAnchorElement>(":scope > .lmx-discussion-post-header .lmx-discussion-permalink, :scope > .lmx-discussion-reply-meta .lmx-discussion-permalink")?.getAttribute("href")
        || el.dataset.discussionReplyId || el.id || null;

    function remember(scope: ParentNode): void {
        scope.querySelectorAll<HTMLElement>(".lmx-note, .lmx-discussion-reply-item").forEach(el => {
            const key = keyOf(el);
            if (key) seen.add(key);
        });
        scope.querySelectorAll<HTMLElement>("[data-discussion-draft]").forEach(el => composers.add(el));
    }

    function arrive(el: HTMLElement, index: number, kind: ArrivalKind): void {
        el.classList.add("lmx-arriving");
        const frames = kind === "reply"
            ? [{ opacity: 0, transform: "translateX(-10px)" }, { opacity: 1, transform: "none" }]
            : kind === "post"
                ? [{ opacity: 0, transform: "translateY(-14px) scale(.985)" }, { opacity: 1, transform: "none" }]
                : [{ opacity: 0, transform: "translateY(-6px)", clipPath: "inset(0 0 100% 0)" }, { opacity: 1, transform: "none", clipPath: "inset(0 0 0 0)" }];
        const anim = el.animate(frames, { duration: kind === "post" ? 340 : 260, delay: Math.min(index, 8) * 45, easing: EASE, fill: "backwards" });
        arrivals.add(anim);
        // Lines are measured against settled boxes, so re-measure once it lands.
        anim.onfinish = anim.oncancel = () => { arrivals.delete(anim); el.classList.remove("lmx-arriving"); measure(); };
    }

    // ----------------------------------------------------------- entrances
    const entered = new Set<string>();
    // A sheet waits unseen while it is just below the screen, and rises when its
    // edge comes up. Jumps, restored positions and anything scrolled up to are
    // simply there.
    const rising = "IntersectionObserver" in window ? new IntersectionObserver(entries => {
        const notes = entries.filter(entry => entry.isIntersecting).map(entry => entry.target as HTMLElement);
        // Read every bubble before the first sheet changes.
        const bubbles = notes.map(note => Array.from(note.querySelectorAll<HTMLElement>(
            ":scope > .lmx-discussion-replies:not(.lmx-advice-replies) > .lmx-discussion-reply-list > .lmx-discussion-reply-item:not([hidden])")).slice(0, 4));
        notes.forEach((note, index) => {
            release(note);
            if (reduced.matches) return;
            rise(note, "translateY(22px)", 360, 0);
            // Bubbles fade where they stand, so their curves never leave the line.
            bubbles[index]!.forEach((bubble, step) => rise(bubble, "none", 280, 120 + step * 60));
        });
    }) : null;
    const entrances = rising ? new IntersectionObserver(entries => {
        for (const entry of entries) {
            const note = entry.target as HTMLElement;
            if (!entry.isIntersecting) continue;
            entrances!.unobserve(note);
            const key = keyOf(note);
            if (!key || entered.has(key)) continue;
            entered.add(key);
            if (reduced.matches || !note.animate || note.classList.contains("lmx-arriving") ||
                entry.boundingClientRect.top <= window.innerHeight) continue;
            note.dataset.lmxEntrance = "waiting";
            rising.observe(note);
        }
    }, { rootMargin: "0px 0px 320px 0px" }) : null;

    function rise(el: HTMLElement, from: string, duration: number, delay: number): void {
        const animation = el.animate([{ opacity: 0, transform: from }, { opacity: 1, transform: "none" }], { duration, delay, easing: EASE, fill: "backwards" });
        arrivals.add(animation);
        el.dataset.lmxEntrance = "rising";
        animation.onfinish = animation.oncancel = () => { arrivals.delete(animation); delete el.dataset.lmxEntrance; };
    }

    function release(note: Element): void {
        rising?.unobserve(note);
        if (note.getAttribute("data-lmx-entrance") === "waiting") note.removeAttribute("data-lmx-entrance");
    }

    function onMutations(records: MutationRecord[]): void {
        for (const record of records) {
            const target = record.target instanceof Element ? record.target : record.target.parentElement;
            const note = target?.closest<HTMLElement>("#lmxNotes > article.lmx-note");
            // Counters and status text do not move thread rails. A composer that grows
            // is covered by its post's ResizeObserver without scanning the whole feed.
            if (note && !target?.closest("[data-discussion-draft]")) queueNote(note);
            for (const node of record.removedNodes) {
                if (node instanceof HTMLElement && node.matches("article.lmx-note")) {
                    noteResizeObserver?.unobserve(node);
                    entrances?.unobserve(node);
                    release(node);
                }
            }
            for (const node of record.addedNodes) {
                if (node instanceof HTMLElement && node.matches("#lmxNotes > article.lmx-note")) {
                    noteResizeObserver?.observe(node);
                    entrances?.observe(node);
                    queueNote(node);
                }
            }
        }
        const notes = document.getElementById("lmxNotes");
        if (!settled || reduced.matches) {
            // Network timing cannot turn the first populated render into arrivals.
            if (notes) { remember(notes); settled = !!notes.querySelector("article.lmx-note"); }
            return;
        }
        // Read visibility for the whole batch before any animation invalidates layout.
        const pendingArrivals: { element: HTMLElement; index: number; kind: ArrivalKind }[] = [];
        let replyIndex = 0;
        let postIndex = 0;
        for (const record of records) {
            record.addedNodes.forEach(node => {
                if (!(node instanceof HTMLElement) || !node.isConnected) return;
                const candidates = node.matches(".lmx-note, .lmx-discussion-reply-item")
                    ? [node]
                    : Array.from(node.querySelectorAll<HTMLElement>(".lmx-discussion-reply-item"));
                for (const el of candidates) {
                    const key = keyOf(el);
                    if (!key || seen.has(key)) continue;
                    seen.add(key);
                    if (!visible(el)) continue;
                    if (el.matches(".lmx-note")) pendingArrivals.push({ element: el, index: postIndex++, kind: "post" });
                    else pendingArrivals.push({ element: el, index: replyIndex++, kind: "reply" });
                }
                const slot = node.parentElement;
                if (slot?.matches(".lmx-discussion-reply-slot, .lmx-discussion-reply-editor-slot") && node.matches("[data-discussion-draft]") && !composers.has(node)) {
                    composers.add(node);
                    pendingArrivals.push({ element: node, index: 0, kind: "composer" });
                }
                remember(node);
            });
        }
        for (const { element, index, kind } of pendingArrivals) arrive(element, index, kind);
    }

    function start(): void {
        const notes = document.getElementById("lmxNotes");
        if (!notes) return;
        remember(notes);
        settled = !!notes.querySelector("article.lmx-note");
        new MutationObserver(onMutations).observe(notes, { childList: true, subtree: true, attributes: true, attributeFilter: ["hidden"] });
        noteResizeObserver = new ResizeObserver(entries => {
            for (const entry of entries) if (entry.target instanceof HTMLElement) queueNote(entry.target);
        });
        notes.querySelectorAll<HTMLElement>(":scope > article.lmx-note").forEach(note => {
            noteResizeObserver!.observe(note);
            entrances?.observe(note);
        });
        window.addEventListener("resize", measure, { passive: true });
        document.fonts?.ready.then(measure).catch(() => {});
        notes.addEventListener("load", measure, true);
        measure();
    }

    reduced.addEventListener("change", () => {
        if (!reduced.matches) return;
        arrivals.forEach(animation => animation.cancel());
        document.querySelectorAll('[data-lmx-entrance="waiting"]').forEach(release);
    });

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start, { once: true });
    else start();

    window.LwcLmxDiscussion = { measure };
})();
