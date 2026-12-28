const documentationCanonicalPath = document.currentScript?.dataset.canonicalPath;
if (documentationCanonicalPath) {
    history.replaceState(history.state, "", documentationCanonicalPath + window.location.search + window.location.hash);
}
const documentationReducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
const documentationMotionChanges = window.matchMedia(documentationReducedMotion.media);
const documentationMotionAllowed = () => !documentationReducedMotion.matches;
const documentationFolds = new Map();

// Folds (ruleset rules and FAQ answers) slide between their heights. A fold that
// is interrupted turns around from wherever it is. Closed folds stay findable.
window.LwcDocumentationFold = (region, open, animate = true) => {
    const running = typeof region.getAnimations === "function"
        ? region.getAnimations().filter(animation => animation.id === "documentation-fold")
        : [];
    const fromHeight = region.getBoundingClientRect().height;
    const fromOpacity = running.length ? getComputedStyle(region).opacity : (open ? "0" : "1");
    running.forEach(animation => animation.cancel());
    documentationFolds.delete(region);

    if (open) {
        region.removeAttribute("hidden");
    }
    region.inert = false;
    if (!animate || !documentationMotionAllowed() || typeof region.animate !== "function") {
        if (!open) {
            region.setAttribute("hidden", "until-found");
        }
        return;
    }

    const style = getComputedStyle(region);
    const full = {
        height: `${open ? region.getBoundingClientRect().height : fromHeight}px`,
        paddingTop: style.paddingTop,
        paddingBottom: style.paddingBottom,
        opacity: "1"
    };
    const from = { height: `${fromHeight}px`, opacity: fromOpacity };
    const zero = { height: "0px", paddingTop: "0px", paddingBottom: "0px", opacity: "0" };
    const travel = Math.abs(parseFloat(full.height) - fromHeight);
    const duration = Math.round(Math.min(380, 190 + travel * 0.12) * (open ? 1 : 0.8));
    const animation = region.animate(
        open
            ? [{ ...(running.length ? from : zero), overflow: "hidden", boxSizing: "border-box" }, { ...full, overflow: "hidden", boxSizing: "border-box" }]
            : [{ ...from, paddingTop: style.paddingTop, paddingBottom: style.paddingBottom, overflow: "hidden", boxSizing: "border-box" }, { ...zero, overflow: "hidden", boxSizing: "border-box" }],
        { id: "documentation-fold", duration, easing: open ? "cubic-bezier(0.2, 0, 0, 1)" : "cubic-bezier(0.4, 0, 0.9, 0.6)" });
    // While closing, its fading links are already dismissed. Once hidden,
    // remove inert so native find-in-page can still reveal the region.
    region.inert = !open;
    documentationFolds.set(region, { animation, open });
    animation.onfinish = () => {
        if (!open) region.setAttribute("hidden", "until-found");
        region.inert = false;
        documentationFolds.delete(region);
    };
};

const finishDocumentationFolds = () => {
    for (const [region, { animation, open }] of documentationFolds) {
        animation.cancel();
        if (!open) region.setAttribute("hidden", "until-found");
        region.inert = false;
    }
    documentationFolds.clear();
};
documentationMotionChanges.addEventListener("change", event => {
    if (event.matches) finishDocumentationFolds();
});
window.addEventListener("beforeprint", finishDocumentationFolds);

// The section a jump lands on is briefly emphasised.
window.LwcDocumentationArrive = target => {
    if (!target || !documentationMotionAllowed()) {
        return;
    }
    target.classList.remove("is-arriving");
    void target.offsetWidth;
    target.classList.add("is-arriving");
    clearTimeout(target.lwcArriveTimer);
    target.lwcArriveTimer = setTimeout(() => target.classList.remove("is-arriving"), 1700);
};

// A reader can send someone one entry: the site's share button, beside the entry's
// heading, carries that heading's own address. The ruleset places one beside each
// chevron; a timeline entry gets one at the end of its date line.
window.LwcDocumentationShare = heading => {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "lwc-share-trigger documentation-share";
    button.setAttribute("data-lwc-share", "");
    button.dataset.shareUrl = `${documentationCanonicalPath || window.location.pathname}#${encodeURIComponent(heading.id)}`;
    button.dataset.shareTitle = heading.textContent.replace(/\s+/g, " ").trim();
    button.setAttribute("aria-label", "Share");
    button.setAttribute("aria-describedby", heading.id);
    button.setAttribute("aria-haspopup", "dialog");
    button.setAttribute("aria-expanded", "false");
    for (const name of ["fa fa-share-nodes lwc-share-trigger__share", "fa fa-check lwc-share-trigger__done"]) {
        const icon = document.createElement("i");
        icon.className = name;
        icon.setAttribute("aria-hidden", "true");
        button.append(icon);
    }
    window.LwcShare?.prepare(button);
    return button;
};

function mountDocumentationTimelineShares() {
    for (const heading of document.querySelectorAll(".documentation-timeline-entry > .documentation-timeline-heading[id]")) {
        if (!heading.parentElement.querySelector(":scope > .documentation-share")) {
            heading.after(window.LwcDocumentationShare(heading));
        }
    }
}
if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", mountDocumentationTimelineShares, { once: true });
else mountDocumentationTimelineShares();

function syncDocumentationList(list, open) {
    const compact = window.matchMedia("(max-width: 900px)").matches;
    list.inert = compact && !open;
    list.onwheel = compact && open ? window.lwcKeepPanelWheel : null;
}

function setDocumentationNavOpen(documentationNav, open) {
    const documentationNavToggle = documentationNav?.querySelector(".documentation-nav-toggle");
    if (!documentationNav || !documentationNavToggle) {
        return;
    }

    // On phones the open list folds back up instead of vanishing.
    const wasOpen = documentationNav.classList.contains("is-open");
    clearTimeout(documentationNav.lwcClosingTimer);
    documentationNav.classList.remove("is-closing");
    if (wasOpen && !open && documentationMotionAllowed() && documentationNav.classList.contains("is-enhanced") &&
        window.matchMedia("(max-width: 900px)").matches) {
        documentationNav.classList.add("is-closing");
        documentationNav.lwcClosingTimer = setTimeout(() => documentationNav.classList.remove("is-closing"), 170);
    }
    documentationNav.classList.toggle("is-open", open);
    documentationNavToggle.setAttribute("aria-expanded", String(open));
    // The closing decoration must not keep an already dismissed menu in the tab order.
    const list = documentationNav.querySelector(".documentation-nav-links");
    if (list) {
        syncDocumentationList(list, open);
        if (!open) list.classList.remove("is-navigating");
    }
    const icon = documentationNavToggle.querySelector(".documentation-nav-toggle-icon");
    if (icon) {
        icon.textContent = open ? "−" : "+";
    }
}

// This script follows the document, so the contents list is already parsed.
// Compact it now: waiting for DOMContentLoaded (which also waits for page
// modules) paints the full list first and then pulls the document up.
{
    const documentationNav = document.querySelector(".documentation-nav");
    if (documentationNav?.querySelector(".documentation-nav-toggle")) {
        documentationNav.classList.add("is-enhanced");
        setDocumentationNavOpen(documentationNav, documentationNav.classList.contains("is-open"));
    }
}

// The document has already been parsed. Bind the controls in the same turn
// that collapses the list, including when a deferred script delays DCL.
(function () {
    const documentationNav = document.querySelector(".documentation-nav");
    const documentationNavToggle = documentationNav?.querySelector(".documentation-nav-toggle");

    // The generated button works before this download finishes or if it fails.
    // Replace its small native-click fallback without toggling twice or closing
    // a contents list the reader has already opened.
    documentationNavToggle?.removeAttribute("onclick");
    documentationNavToggle?.addEventListener("click", () => {
        const open = documentationNavToggle.getAttribute("aria-expanded") !== "true";
        updateGeometry();
        setDocumentationNavOpen(documentationNav, open);
        // Open the list at the section being read.
        const list = documentationNav.querySelector(".documentation-nav-links");
        const current = documentationNav.querySelector("a.is-active");
        if (open && list && current && current.offsetParent === list) {
            list.scrollTop = current.offsetTop - (list.clientHeight - current.offsetHeight) / 2;
        }
        if (open) {
            // WebKit can leave focus on the article after a pointer click.
            // The next navigation key should operate the newly opened list.
            documentationNavToggle.focus({ preventScroll: true });
            scheduleGeometry(true);
            placeInk(false);
        }
    });

    // The open list overlays the document, so it closes like other menus.
    document.addEventListener("click", event => {
        if (documentationNav?.classList.contains("is-open") && !documentationNav.contains(event.target)) {
            setDocumentationNavOpen(documentationNav, false);
        }
    });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && documentationNav?.classList.contains("is-open")) {
            const focusWasInside = documentationNav.contains(document.activeElement);
            setDocumentationNavOpen(documentationNav, false);
            if (focusWasInside && documentationNavToggle) focusContentsItem(documentationNavToggle);
        }
    });

    const navLinks = Array.from(document.querySelectorAll(".documentation-nav a[href^='#']"));
    const headings = navLinks
        .map(link => document.getElementById(decodeURIComponent(link.getAttribute("href").slice(1))))
        .filter(Boolean);

    const getOffset = () => {
        const stickyHeader = document.getElementById("site-sticky-header");
        const measuredHeight = parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--site-sticky-height"));
        const header = (stickyHeader && stickyHeader.offsetHeight) || measuredHeight || 52;
        // Only the folded contents bar covers the document. The desktop
        // contents sit beside it and have their own top margin.
        const toggleHeight = documentationNavToggle?.offsetHeight;
        const bar = toggleHeight && documentationNav.classList.contains("is-enhanced") && getComputedStyle(documentationNav).position === "sticky"
            ? toggleHeight + parseFloat(getComputedStyle(documentationNav).top) - (measuredHeight || header)
            : 0;
        return header + bar + 18;
    };

    let activeLink = null;
    let navigationDestination = null;
    // A smooth jump in flight holds the contents on its destination.
    let jump = null;

    // One solid marker glides along the rail to the section being read.
    const linksContainer = documentationNav?.querySelector(".documentation-nav-links");
    const focusContentsItem = item => {
        item.focus({ preventScroll: true });
        if (linksContainer) window.lwcKeepPanelFocusVisible?.(linksContainer);
        const magnified = window.visualViewport?.scale > 1;
        if (!magnified && item !== documentationNavToggle) return;
        const bounds = item.getBoundingClientRect();
        const inLayout = bounds.top >= 0 && bounds.bottom <= window.innerHeight;
        if (inLayout && !magnified) return;

        // At high zoom the number column can take up most of the visible
        // width. Pan to the start of the title when that happens.
        const label = document.createRange();
        label.selectNodeContents(item);
        const indent = label.getBoundingClientRect().left - bounds.left;
        const alignText = item !== documentationNavToggle && indent > window.visualViewport.width / 2;
        if (alignText) item.style.scrollMarginInlineStart = `${-indent}px`;
        const top = window.scrollY;
        item.scrollIntoView({ block: "nearest", inline: "start", behavior: "instant" });
        if (alignText) item.style.removeProperty("scroll-margin-inline-start");
        // Scroll padding can move the article even when the sticky bar fits.
        if (inLayout && window.scrollY !== top) window.scrollTo({ top, behavior: "instant" });
    };
    linksContainer?.addEventListener("focusin", () => {
        if (documentationNav.classList.contains("is-open")) linksContainer.classList.add("is-navigating");
    });
    // While the compact contents are open, navigation keys belong to the
    // list. Native Home/End on the toggle would scroll the article behind it.
    documentationNav?.addEventListener("keydown", event => {
        if (!linksContainer || !documentationNav.classList.contains("is-open") ||
            !window.matchMedia("(max-width: 900px)").matches || event.defaultPrevented || event.isComposing ||
            event.altKey || event.ctrlKey || event.metaKey) return;
        const space = event.key === " " && linksContainer.contains(event.target);
        const tab = event.key === "Tab" && window.visualViewport?.scale > 1;
        if (!space && !tab && (event.shiftKey || !["Home", "End", "ArrowUp", "ArrowDown", "PageUp", "PageDown"].includes(event.key))) return;
        const links = Array.from(linksContainer.querySelectorAll("a[href]")).filter(link => link.getClientRects().length);
        if (!links.length) return;
        const index = links.indexOf(document.activeElement);
        let next;
        if (tab) {
            // Native Tab can show the right edge of a wide link while hiding its
            // title. Use the same pan as the arrows, leaving both exits native.
            if (index < 0 && document.activeElement !== documentationNavToggle) return;
            next = event.shiftKey && index === 0 ? documentationNavToggle : links[index + (event.shiftKey ? -1 : 1)];
            if (!next) return;
        } else if (event.key === "Home") next = links[0];
        else if (event.key === "End") next = links.at(-1);
        else if (space || event.key === "PageUp" || event.key === "PageDown") {
            // Measure the actual list so paging still lands on a link when
            // headings wrap or the viewport shrinks.
            const up = event.key === "PageUp" || event.shiftKey;
            const origin = links[index]?.offsetTop ?? linksContainer.scrollTop;
            const distance = Math.max(1, linksContainer.clientHeight - (links[index] ?? links[0]).offsetHeight);
            next = up
                ? links.slice().reverse().find(link => link.offsetTop <= origin - distance) ?? links[0]
                : links.find(link => link.offsetTop >= origin + distance) ?? links.at(-1);
        } else if (event.key === "ArrowDown") next = links[Math.min(index + 1, links.length - 1)];
        else next = index === 0 ? documentationNavToggle : (index < 0 ? links.at(-1) : links[index - 1]);
        event.preventDefault();
        focusContentsItem(next);
    });
    const ink = document.createElement("span");
    ink.className = "documentation-nav-ink";
    ink.setAttribute("aria-hidden", "true");
    linksContainer?.prepend(ink);
    linksContainer?.querySelectorAll("a").forEach((link, index) => link.style.setProperty("--i", String(index)));
    let inkTimer = 0;
    const placeInk = (animate = true) => {
        if (!documentationNav || !linksContainer) {
            return;
        }
        if (!activeLink || activeLink.offsetParent !== linksContainer) {
            documentationNav.classList.remove("has-ink");
            return;
        }
        if (!animate) {
            documentationNav.classList.remove("is-ink-ready");
        }
        ink.style.setProperty("--ink-x", `${activeLink.offsetLeft}px`);
        ink.style.setProperty("--ink-y", `${activeLink.offsetTop}px`);
        ink.style.setProperty("--ink-h", `${activeLink.offsetHeight}px`);
        documentationNav.classList.add("has-ink");
        if (!documentationNav.classList.contains("is-ink-ready")) {
            requestAnimationFrame(() => requestAnimationFrame(() => documentationNav.classList.add("is-ink-ready")));
        } else if (documentationMotionAllowed()) {
            documentationNav.classList.add("is-ink-moving");
            clearTimeout(inkTimer);
            inkTimer = setTimeout(() => documentationNav.classList.remove("is-ink-moving"), 280);
        }
    };

    // Reading progress: a hairline under the site header (the phone bar has its own).
    const progressLine = document.createElement("div");
    progressLine.className = "documentation-progress";
    progressLine.setAttribute("aria-hidden", "true");
    if (documentationNav) {
        document.body.append(progressLine);
    }

    // History's rail fills up to the entry being read.
    const timelines = Array.from(document.querySelectorAll(".documentation-timeline"));
    const updateTimelines = () => {
        const line = window.innerHeight * 0.5;
        for (const timeline of timelines) {
            if (timeline.hasAttribute("data-live")) continue;
            const bounds = timeline.getBoundingClientRect();
            const fill = Math.min(1, Math.max(0, (line - bounds.top) / Math.max(1, bounds.height)));
            timeline.style.setProperty("--timeline-fill", fill.toFixed(4));
        }
    };
    const revealActiveLink = () => {
        const link = documentationNav?.querySelector("a:focus") || activeLink;
        if (!documentationNav || !link || !window.matchMedia("(min-width: 901px)").matches) {
            return;
        }

        const pane = documentationNav.getBoundingClientRect();
        const target = link.getBoundingClientRect();
        const padding = parseFloat(getComputedStyle(documentationNav).scrollPaddingTop) || 0;
        if (target.top < pane.top + padding) {
            documentationNav.scrollTop += target.top - pane.top - padding;
        } else if (target.bottom > pane.bottom - padding) {
            documentationNav.scrollTop += target.bottom - pane.bottom + padding;
        }
    };

    // The folded contents bar names the section being read and shows how
    // far through the document the reader is.
    const documentationNavCurrent = documentationNav?.querySelector(".documentation-nav-current");
    const documentationNavLabel = documentationNavCurrent?.textContent || "";
    const numberedLinks = navLinks.filter(link => link.matches(".documentation-nav-chapter, .documentation-nav-rule"));
    const documentationArticle = document.querySelector(".documentation-document");
    const updateCurrentSection = () => {
        if (!documentationNav || !documentationNavCurrent) {
            return;
        }

        const offset = getOffset() + 6;
        const entered = headings.length > 0 && headings[0].getBoundingClientRect().top <= offset;
        const link = entered ? activeLink : null;
        const number = link ? numberedLinks.indexOf(link) : -1;
        const text = link ? link.textContent.replace(/\s+/g, " ").trim() : documentationNavLabel;
        if (documentationNavCurrent.dataset.text !== text) {
            documentationNavCurrent.dataset.text = text;
            const label = document.createElement("span");
            label.className = "documentation-nav-current-text";
            label.textContent = text;
            documentationNavCurrent.replaceChildren(label);
        }
        if (number >= 0) {
            documentationNavCurrent.dataset.number = String(number + 1).padStart(2, "0");
        } else {
            delete documentationNavCurrent.dataset.number;
        }

        if (documentationArticle) {
            const bounds = documentationArticle.getBoundingClientRect();
            const travel = Math.max(1, bounds.height - window.innerHeight + offset);
            const progress = Math.min(1, Math.max(0, (offset - bounds.top) / travel));
            documentationNav.style.setProperty("--documentation-progress", progress.toFixed(4));
            progressLine.style.setProperty("--documentation-progress", progress.toFixed(4));
            progressLine.classList.toggle("is-visible", window.scrollY > 24);
        }
        updateTimelines();

        const navStyle = getComputedStyle(documentationNav);
        const stickyTop = parseFloat(navStyle.top);
        documentationNav.classList.toggle("is-stuck", navStyle.position === "sticky" && window.scrollY > 0 &&
            Number.isFinite(stickyTop) && documentationNav.getBoundingClientRect().top <= stickyTop + 0.5);
    };

    const setActive = id => {
        const previousActiveLink = activeLink;
        activeLink = null;
        navLinks.forEach(link => {
            const active = decodeURIComponent(link.getAttribute("href").slice(1)) === id;
            link.classList.toggle("is-active", active);
            if (active) {
                activeLink = link;
                link.setAttribute("aria-current", "location");
            } else {
                link.removeAttribute("aria-current");
            }
        });
        if (activeLink !== previousActiveLink) {
            revealActiveLink();
            placeInk();
        }
        // A contents click updates aria-current synchronously. Keep its visible
        // label in the same state even before the next scroll animation frame.
        updateCurrentSection();
    };

    const focusHeading = target => {
        target.setAttribute("tabindex", "-1");
        target.focus({ preventScroll: true });
    };

    const revealMagnifiedHeading = target => {
        const view = window.visualViewport;
        if (!view || view.scale <= 1) return;
        // On a short screen the sticky bar leaves with keyboard focus.
        updateGeometry();
        const title = target.querySelector(".documentation-chapter-title, .ruleset-rule-title") || target;
        const bounds = title.getBoundingClientRect();
        const clipped = bounds.bottom > view.offsetTop + view.height;
        // If even the title is taller than the visible area, reveal its first lines.
        const excess = bounds.height - view.height;
        if (excess > 0) title.style.scrollMarginBottom = `${-excess}px`;
        title.scrollIntoView({ block: clipped ? "end" : "nearest", inline: "start", behavior: "instant" });
        if (excess > 0) title.style.removeProperty("scroll-margin-bottom");
    };

    navLinks.forEach(link => {
        link.addEventListener("click", event => {
            if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
                return;
            }
            const hash = link.hash;
            const target = document.getElementById(decodeURIComponent(hash.slice(1)));
            if (!target) {
                return;
            }

            event.preventDefault();
            if (window.matchMedia("(max-width: 900px)").matches) {
                setDocumentationNavOpen(documentationNav, false);
                documentationNavToggle?.focus({ preventScroll: true });
            }
            // A folded rule opens before the jump measures where it lands.
            window.LwcDocumentationRevealTarget?.(target);
            revealUpTo(target);
            const top = Math.min(
                target.getBoundingClientRect().top + window.scrollY - getOffset(),
                document.documentElement.scrollHeight - window.innerHeight);
            if (hash !== window.location.hash) {
                history.pushState(history.state, "", hash);
            }

            const land = () => {
                jump?.cleanup();
                jump = null;
                navigationDestination = { target, scrollY: window.scrollY, hash: window.location.hash };
                focusHeading(target);
                revealMagnifiedHeading(target);
                setActive(target.id);
                window.LwcDocumentationArrive(target);
            };
            const distance = Math.abs(top - window.scrollY);
            if (!documentationMotionAllowed() || distance < 2) {
                window.scrollTo({ top, behavior: "instant" });
                land();
                return;
            }

            // Smooth jump: the contents move to the destination at once, and the
            // heading is emphasised once the page settles there.
            jump?.cleanup();
            const token = { cleanup: () => {}, land, top };
            jump = token;
            setActive(target.id);
            let arrivalFrame = 0;
            const startY = window.scrollY;
            const started = performance.now();
            const duration = Math.min(900, 250 + distance * 0.12);
            const step = now => {
                if (jump !== token) return;
                const progress = Math.min(1, (now - started) / duration);
                const eased = 1 - Math.pow(1 - progress, 3);
                window.scrollTo({ top: startY + (top - startY) * eased, behavior: "instant" });
                if (progress === 1) {
                    land();
                } else {
                    arrivalFrame = requestAnimationFrame(step);
                }
            };
            // Own the animation frame so input can stop it without a queued
            // compositor scroll or a stale scrollend moving the reader afterward.
            arrivalFrame = requestAnimationFrame(step);
            token.cleanup = () => cancelAnimationFrame(arrivalFrame);
        });
    });

    const historyVisit = performance.getEntriesByType("navigation")[0]?.type === "back_forward";
    let restoredTop = historyVisit && window.location.hash ? window.scrollY : 0;

    // Reader input or native history/fragment navigation supersedes a jump.
    // Otherwise its next frame can overwrite the browser's restored position.
    for (const type of ["wheel", "touchstart", "keydown", "pointerdown", "popstate", "hashchange"]) {
        window.addEventListener(type, () => {
            restoredTop = 0;
            if (jump) {
                jump.cleanup();
                jump = null;
                navigationDestination = null;
                updateActiveFromScroll();
            }
        }, { passive: true });
    }

    // Blocks below the fold settle in as they are reached. Nothing is pending
    // with reduced motion, without IntersectionObserver, or in print.
    const pendingBlocks = new Set();
    const revealBlock = (block, delay = 0, instant = false) => {
        if (!pendingBlocks.delete(block)) {
            return;
        }
        revealObserver?.unobserve(block);
        block.style.setProperty("--reveal-delay", `${delay}ms`);
        if (instant) {
            block.classList.add("is-instant");
            requestAnimationFrame(() => requestAnimationFrame(() => block.classList.remove("is-instant")));
        }
        block.classList.add("is-revealed");
        const entry = block.parentElement?.closest(".documentation-timeline-entry.documentation-reveal-marker");
        if (entry && block.matches("h3")) {
            entry.style.setProperty("--reveal-delay", `${delay}ms`);
            if (instant) {
                entry.classList.add("is-instant");
                requestAnimationFrame(() => requestAnimationFrame(() => entry.classList.remove("is-instant")));
            }
            entry.classList.add("is-revealed");
        }
    };
    const revealObserver = documentationMotionAllowed() && "IntersectionObserver" in window && documentationArticle
        ? new IntersectionObserver(entries => {
            entries
                .filter(entry => entry.isIntersecting)
                .sort((a, b) => a.boundingClientRect.top - b.boundingClientRect.top)
                .forEach((entry, index) => revealBlock(entry.target, Math.min(index, 4) * 24,
                    entry.boundingClientRect.top < window.innerHeight - 88));
        }, { rootMargin: "0px 0px 112px 0px" })
        : null;
    // A jump shows its whole path at once instead of fading blocks in as it flies past.
    function revealUpTo(target) {
        const limit = target.getBoundingClientRect().top + window.innerHeight * 1.1;
        for (const block of Array.from(pendingBlocks)) {
            if (block.getBoundingClientRect().top < limit) {
                revealBlock(block, 0, true);
            }
        }
    }
    const revealRestoredView = () => {
        for (const block of Array.from(pendingBlocks)) {
            if (block.getBoundingClientRect().top < window.innerHeight * 1.1) revealBlock(block, 0, true);
        }
    };
    documentationMotionChanges.addEventListener("change", event => {
        if (!event.matches) return;
        Array.from(pendingBlocks).forEach(block => revealBlock(block, 0, true));
        revealObserver?.disconnect();
        if (jump) {
            window.scrollTo({ top: jump.top, behavior: "instant" });
            jump.land();
        }
        document.querySelectorAll(".is-arriving").forEach(target => target.classList.remove("is-arriving"));
        updateActiveFromScroll();
    });
    if (revealObserver) {
        const blocks = [];
        for (const child of documentationArticle.children) {
            if (child.matches(".documentation-cover")) {
                continue;
            }
            if (child.matches(".ruleset-section:not(.documentation-next)")) {
                for (const part of child.children) {
                    if (part.matches(".ruleset-rule-body")) {
                        blocks.push(...part.children);
                    } else {
                        blocks.push(part);
                    }
                }
                continue;
            }
            if (child.matches(".documentation-timeline")) {
                for (const entry of child.querySelectorAll(":scope > .documentation-timeline-entry")) {
                    entry.classList.add("documentation-reveal-marker");
                    blocks.push(...entry.children);
                }
                continue;
            }
            blocks.push(child);
        }

        let hashTarget = null;
        try {
            hashTarget = window.location.hash ? document.getElementById(decodeURIComponent(window.location.hash.slice(1))) : null;
        } catch {
            hashTarget = null;
        }
        const limit = (hashTarget ? hashTarget.getBoundingClientRect().top : 0) + window.innerHeight * 1.05;
        for (const block of blocks) {
            // Keep reading text, figures, list rails and navigation visible from first paint.
            if (block.matches("h2, p, ul, figure, .documentation-next")) continue;
            const top = block.getBoundingClientRect().top;
            const entry = block.parentElement?.closest(".documentation-reveal-marker");
            if (top <= limit) {
                if (entry && block.matches("h3")) {
                    entry.classList.add("is-revealed");
                }
                continue;
            }
            if (block.matches(".documentation-table")) {
                block.querySelectorAll("tbody tr").forEach((row, index) => row.style.setProperty("--row", String(Math.min(index, 14))));
            }
            block.classList.add("documentation-reveal");
            pendingBlocks.add(block);
            revealObserver.observe(block);
        }
        // Keyboard focus never lands on a block that is still fading in.
        document.addEventListener("focusin", event => {
            const block = event.target instanceof Element ? event.target.closest(".documentation-reveal:not(.is-revealed)") : null;
            if (block) {
                revealBlock(block, 0, true);
            }
        });
        window.addEventListener("beforeprint", () => Array.from(pendingBlocks).forEach(block => revealBlock(block, 0, true)));
        window.addEventListener("hashchange", () => {
            let target = null;
            try {
                target = document.getElementById(decodeURIComponent(window.location.hash.slice(1)));
            } catch {
                target = null;
            }
            if (target) {
                revealUpTo(target);
            }
        });
    }

    const updateActiveFromScroll = () => {
        if (jump) {
            updateCurrentSection();
            return;
        }
        const offset = getOffset() + 6;
        // A section near the page end may be visible without reaching the offset.
        // Honor that destination until the reader moves away from its landing position.
        if (navigationDestination && window.scrollY === navigationDestination.scrollY &&
            window.location.hash === navigationDestination.hash) {
            const bounds = navigationDestination.target.getBoundingClientRect();
            if (bounds.bottom > offset && bounds.top < window.innerHeight) {
                setActive(navigationDestination.target.id);
                updateCurrentSection();
                return;
            }
        }
        navigationDestination = null;
        let current = headings[0];

        for (const heading of headings) {
            if (heading.getBoundingClientRect().top <= offset) {
                current = heading;
            } else {
                break;
            }
        }
        if (window.scrollY > 0 && documentationArticle?.getBoundingClientRect().bottom <= window.innerHeight + 1) {
            current = headings[headings.length - 1];
        }
        if (current) {
            setActive(current.id);
        }
        updateCurrentSection();
    };

    const synchronizeNavigationFromHash = () => {
        let id;
        try {
            id = decodeURIComponent(window.location.hash.slice(1));
        } catch {
            id = "";
        }
        const target = headings.find(heading => heading.id === id);
        navigationDestination = null;
        if (target) {
            const bounds = target.getBoundingClientRect();
            const offset = getOffset();
            if (bounds.bottom > offset && bounds.top < window.innerHeight) {
                navigationDestination = { target, scrollY: window.scrollY, hash: window.location.hash };
                // A restored document can have no focus. On another Back the
                // previous heading can still be visible alongside the new one.
                // Move the reading position, but keep a visible control focused.
                const focused = document.activeElement;
                if (focused === document.body || (focused !== target && headings.includes(focused))) {
                    focusHeading(target);
                } else if (focused !== target && documentationArticle?.contains(focused)) {
                    const previous = focused.getBoundingClientRect();
                    if (previous.bottom <= 0 || previous.top >= window.innerHeight) {
                        focusHeading(target);
                    }
                }
                // Back can restore focus itself while leaving the title outside the
                // magnified view. Leave a reader who scrolled past the heading alone.
                if (document.activeElement === target && bounds.top >= offset - 1 && bounds.bottom <= window.innerHeight) {
                    revealMagnifiedHeading(target);
                }
            }
        }
        updateActiveFromScroll();
    };

    let lastOffset = getOffset();
    const updateGeometry = (refit = false) => {
        const offset = getOffset();
        document.documentElement.style.setProperty("--documentation-anchor-offset", `${offset}px`);
        if (documentationNavToggle) {
            if (linksContainer) syncDocumentationList(linksContainer, documentationNav.classList.contains("is-open"));
            // Pinch zoom can leave most of the layout viewport below the visible screen.
            const view = window.visualViewport;
            const bottom = view?.scale > 1 ? view.height + view.offsetTop : innerHeight;
            let available = bottom - documentationNavToggle.getBoundingClientRect().bottom - 8;
            // A later title can wrap to more lines than the first link.
            // Raise the bar to its sticky position only if one would be clipped.
            if (refit && linksContainer && compactContents.matches && documentationNav.classList.contains("is-open") && !(view?.scale > 1)) {
                const heights = Array.from(linksContainer.querySelectorAll("a[href]"), link => link.offsetHeight);
                const needed = Math.max(44, ...heights) + 12;
                if (available < needed) {
                    const top = parseFloat(getComputedStyle(documentationNav).top);
                    const shift = documentationNav.getBoundingClientRect().top - top;
                    if (shift > 1) {
                        window.scrollBy({ top: shift, behavior: "instant" });
                        available = bottom - documentationNavToggle.getBoundingClientRect().bottom - 8;
                    }
                }
            }
            documentationNav.style.setProperty("--documentation-list-height", `${Math.max(44, available)}px`);
        }
        // Text, loaded fonts and the header action can resize without a viewport
        // event. Keep a selected heading clear while the reader remains there.
        if (offset !== lastOffset && navigationDestination && window.scrollY === navigationDestination.scrollY) {
            window.scrollTo({ top: navigationDestination.target.getBoundingClientRect().top + scrollY - offset, behavior: "instant" });
            navigationDestination.scrollY = window.scrollY;
        }
        lastOffset = offset;
        updateActiveFromScroll();
    };

    // The measured space under the toggle sets the list's own max-height.
    // Never resize that list inside its ResizeObserver delivery. Merge
    // scroll and resize work if they arrive during the same frame.
    let geometryFrame = 0;
    let repositionInk = false;
    const scheduleGeometry = (resized = false) => {
        repositionInk ||= resized;
        if (geometryFrame) return;
        geometryFrame = requestAnimationFrame(() => {
            geometryFrame = 0;
            updateGeometry(repositionInk);
            if (repositionInk) {
                if (linksContainer && documentationNav.classList.contains("is-open")) window.lwcKeepPanelFocusVisible?.(linksContainer);
                placeInk(false);
            }
            repositionInk = false;
        });
    };
    window.addEventListener("scroll", () => scheduleGeometry(), { passive: true });
    window.visualViewport?.addEventListener("resize", () => {
        if (documentationNav?.classList.contains("is-open")) scheduleGeometry(true);
    });
    // Zooming or rotating can blur a control hidden by the new layout before
    // the resize event arrives. Handle the transition once, in either order.
    const compactContents = window.matchMedia("(max-width: 900px)");
    let wasCompact = compactContents.matches;
    const adaptContents = focused => {
        if (!documentationNavToggle || !linksContainer || wasCompact === compactContents.matches) return;
        wasCompact = compactContents.matches;
        const keepLink = wasCompact && linksContainer.contains(focused);
        setDocumentationNavOpen(documentationNav, keepLink);
        if (keepLink) {
            linksContainer.classList.add("is-navigating");
            focused.focus({ preventScroll: true });
        } else if (!wasCompact && focused === documentationNavToggle) {
            (activeLink || navLinks[0])?.focus({ preventScroll: true });
        }
    };
    documentationNav?.addEventListener("focusout", event => {
        if (!event.relatedTarget) adaptContents(event.target);
        else if (!documentationNav.contains(event.relatedTarget)) setDocumentationNavOpen(documentationNav, false);
    });
    window.addEventListener("resize", () => {
        adaptContents(document.activeElement);
        updateGeometry(true);
        revealActiveLink();
        // Near the top of the article the sticky pane can extend below the window.
        if (!compactContents.matches) {
            documentationNav?.querySelector("a:focus-visible")?.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "instant" });
        }
        if (linksContainer && documentationNav.classList.contains("is-open")) window.lwcKeepPanelFocusVisible?.(linksContainer);
        placeInk(false);
    });
    window.addEventListener("hashchange", () => window.requestAnimationFrame(synchronizeNavigationFromHash));
    window.addEventListener("pageshow", event => {
        revealRestoredView();
        updateGeometry();
        // Some history restorations apply their scroll position after pageshow.
        window.requestAnimationFrame(() => {
            // WebKit can restore the reading position before load, then jump
            // back to the original fragment. Only undo a jump to that exact
            // heading when the two views no longer overlap.
            if (!event.persisted && restoredTop && Math.abs(window.scrollY - restoredTop) >= window.innerHeight) {
                const target = document.querySelector(":target");
                if (target && Math.abs(target.getBoundingClientRect().top - getOffset()) <= 1) {
                    window.scrollTo({ top: restoredTop, behavior: "instant" });
                }
            }
            revealRestoredView();
            if (!event.persisted && window.location.hash) synchronizeNavigationFromHash();
        });
    });
    window.addEventListener("pagehide", () => {
        jump?.cleanup();
        jump = null;
        finishDocumentationFolds();
    });

    const geometryObserver = new ResizeObserver(() => scheduleGeometry(true));
    for (const element of [document.getElementById("site-sticky-header"), documentationNavToggle, documentationArticle, linksContainer]) {
        if (element) geometryObserver.observe(element);
    }
    // The header publishes its measured height after its own animation frame.
    // While it is hidden, that CSS value can change without resizing its box.
    // Keep native fragment/focus clearance current after that measurement too.
    const root = document.documentElement;
    let observedHeaderHeight = getComputedStyle(root).getPropertyValue("--site-sticky-height");
    const headerHeightObserver = new MutationObserver(() => {
        const height = getComputedStyle(root).getPropertyValue("--site-sticky-height");
        if (height !== observedHeaderHeight) {
            observedHeaderHeight = height;
            updateGeometry();
        }
    });
    headerHeightObserver.observe(root, { attributes: true, attributeFilter: ["style"] });
    updateGeometry();
    // On Back or Forward the reader may have scrolled far beyond the original fragment.
    if (window.location.hash && !historyVisit) {
        document.fonts.ready.then(() => window.requestAnimationFrame(() => {
            // The browser may have placed the initial fragment before fonts or
            // the enhanced contents bar had their final height.
            const target = headings.find(heading => `#${encodeURIComponent(heading.id)}` === window.location.hash || `#${heading.id}` === window.location.hash);
            if (target) {
                window.scrollTo({ top: target.getBoundingClientRect().top + scrollY - getOffset(), behavior: "instant" });
            }
            synchronizeNavigationFromHash();
        }));
    }
})();
