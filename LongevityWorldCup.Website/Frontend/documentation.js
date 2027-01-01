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
    // Initial FAQ setup closes every answer. Only an animated fold needs geometry.
    const slide = animate && documentationMotionAllowed() && typeof region.animate === "function";
    const running = documentationFolds.get(region)?.animation;
    const fromHeight = slide ? region.getBoundingClientRect().height : 0;
    const fromOpacity = slide && running ? getComputedStyle(region).opacity : (open ? "0" : "1");
    running?.cancel();
    documentationFolds.delete(region);

    if (open) {
        region.removeAttribute("hidden");
    }
    region.inert = false;
    if (!slide) {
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
            ? [{ ...(running ? from : zero), overflow: "hidden", boxSizing: "border-box" }, { ...full, overflow: "hidden", boxSizing: "border-box" }]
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

// Use the same trigger and keyboard handling as the other page shares.
window.LwcDocumentationShare = heading => {
    const button = window.LwcShare?.mount(heading, "afterend");
    if (!button) return;
    button.classList.add("documentation-share");
    button.dataset.shareUrl = `${documentationCanonicalPath || window.location.pathname}#${encodeURIComponent(heading.id)}`;
    button.dataset.shareTitle = heading.textContent.replace(/\s+/g, " ").trim();
    button.setAttribute("aria-describedby", heading.id);
};

document.addEventListener("DOMContentLoaded", () => {
    document.querySelectorAll(".documentation-timeline-entry > .documentation-timeline-heading[id]")
        .forEach(window.LwcDocumentationShare);
}, { once: true });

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

    // The folded contents bar names the section being read.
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
            const top = Math.min(
                target.getBoundingClientRect().top + window.scrollY - getOffset(),
                document.documentElement.scrollHeight - window.innerHeight);
            if (hash !== window.location.hash) {
                // Back from Contents can jump to a question or rank even after the
                // reader has moved on. Save their place on the outgoing entry only.
                const state = history.state;
                const seasonReading = window.LwcHistoryTimeline?.reading();
                if (document.getElementById(location.hash.slice(1))?.closest(".ruleset-faq-item.is-open")) {
                    history.replaceState({ ...state, rulesetAnswerY: scrollY }, "");
                } else if (seasonReading) {
                    history.replaceState({ ...state, seasonReading }, "");
                }
                history.pushState(state, "", hash);
                window.LwcHistoryTimeline?.refresh();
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

    const visit = performance.getEntriesByType("navigation")[0]?.type;
    const historyVisit = visit === "back_forward";
    let initialFragment = !historyVisit && visit !== "reload" && window.location.hash;
    let restoredTop = historyVisit && window.location.hash ? window.scrollY : 0;
    let comparisonTop;

    // A shared fragment names one answer. On return, reopen the other answers
    // after the Ruleset has bound its toggles on document, before restoring scroll.
    window.addEventListener("DOMContentLoaded", () => {
        const faq = document.querySelector(".ruleset-faq.is-enhanced");
        if (!faq) return;
        const saved = history.state?.rulesetAnswers;
        if (Array.isArray(saved)) {
            for (const id of saved) window.LwcDocumentationRevealTarget(document.getElementById(id));
            const key = window.navigation?.currentEntry?.key;
            try {
                const place = JSON.parse(sessionStorage.getItem("rulesetComparison") || "null");
                if (key && place?.key === key && place.width === innerWidth) comparisonTop = place.top;
            } catch { /* Leave scroll restoration to the browser. */ }
        }

        // Reload can snapshot history before pagehide. Track both manual toggles
        // and answers revealed by Find without adding entries or changing the URL.
        new MutationObserver(() => {
            const answers = Array.from(faq.querySelectorAll(".ruleset-faq-item.is-open > h4"), heading => heading.id);
            if (answers.length > 1 || history.state?.rulesetAnswers) {
                history.replaceState({ ...history.state, rulesetAnswers: answers.length > 1 ? answers : null }, "");
            }
        }).observe(faq, { subtree: true, attributes: true, attributeFilter: ["aria-expanded"] });

        window.addEventListener("pagehide", () => {
            const key = window.navigation?.currentEntry?.key;
            if (!key || !history.state?.rulesetAnswers) return;
            try { sessionStorage.setItem("rulesetComparison", JSON.stringify({ key, top: scrollY, width: innerWidth })); }
            catch { /* Open answers are still in history. */ }
        });
    }, { once: true });

    // Reader input or native history/fragment navigation supersedes a jump.
    // Otherwise its next frame can overwrite the browser's restored position.
    for (const type of ["wheel", "touchstart", "keydown", "pointerdown", "popstate", "hashchange", "pagehide"]) {
        window.addEventListener(type, () => {
            initialFragment = null;
            restoredTop = 0;
            comparisonTop = undefined;
            if (jump) {
                jump.cleanup();
                jump = null;
                navigationDestination = null;
                updateActiveFromScroll();
            }
        }, { passive: true });
    }

    window.LwcDocumentationLandAnswer = (item, initial) => {
        if (!initial && Number.isFinite(history.state?.rulesetAnswerY)) {
            const { rulesetAnswerY, ...state } = history.state;
            history.replaceState(state, "");
            window.scrollTo({ top: rulesetAnswerY, behavior: "instant" });
            return;
        }

        const land = () => {
            if (initial && initialFragment !== location.hash) return;
            const offset = getOffset();
            const card = item.getBoundingClientRect();
            const group = item.closest(".ruleset-faq-group").querySelector("h3").getBoundingClientRect();
            // Include the group label only when it leaves the whole answer visible.
            const withLabel = card.top - group.top < innerHeight * 0.3 && card.bottom - group.top <= innerHeight - offset;
            window.scrollTo({ top: scrollY + (withLabel ? group.top : card.top) - offset, behavior: "instant" });
            window.LwcDocumentationArrive(item);
        };
        // Chrome pins the native fragment through load. Wait it out once and
        // leave browser restoration and any intervening reader input alone.
        if (!initial) land();
        else if (initialFragment) window.addEventListener("load", () => {
            document.fonts.ready.then(() => requestAnimationFrame(land));
        }, { once: true });
    };

    documentationMotionChanges.addEventListener("change", event => {
        if (!event.matches) return;
        if (jump) {
            window.scrollTo({ top: jump.top, behavior: "instant" });
            jump.land();
        }
        document.querySelectorAll(".is-arriving").forEach(target => target.classList.remove("is-arriving"));
        updateActiveFromScroll();
    });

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
        updateGeometry();
        // Some history restorations apply their scroll position after pageshow.
        window.requestAnimationFrame(() => {
            // WebKit can restore the reading position before load, then jump
            // back to the original fragment. Only undo a jump to that exact
            // heading when the two views no longer overlap.
            if (!event.persisted && Number.isFinite(comparisonTop)) {
                window.scrollTo({ top: comparisonTop, behavior: "instant" });
            } else if (!event.persisted && restoredTop && Math.abs(window.scrollY - restoredTop) >= window.innerHeight) {
                const target = document.querySelector(":target");
                if (target && Math.abs(target.getBoundingClientRect().top - getOffset()) <= 1) {
                    window.scrollTo({ top: restoredTop, behavior: "instant" });
                }
            }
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
    if (initialFragment) {
        document.fonts.ready.then(() => window.requestAnimationFrame(() => {
            if (initialFragment !== location.hash) return;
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
