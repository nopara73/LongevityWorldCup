// Classic script for the Social Post Manager. Keep the platform cards mounted
// while editing so pending preview requests cannot remove a focused control.
const socialCards = new Map();
const previewMarkup = new WeakMap();

// Back and Forward can restore the fields without firing input or change.
// Refresh the previews and copy text before the optional athlete list arrives.
window.addEventListener("pageshow", event => {
    if (event.persisted || performance.getEntriesByType("navigation")[0]?.type === "back_forward") update();
});

function setPreviewMarkup(element, html) {
    if (previewMarkup.get(element) === html) return;
    element.innerHTML = html;
    previewMarkup.set(element, html);
}

function previewBody(key) {
    const meta = PLATFORM_PREVIEW_META[key];
    if (key === "slack") {
        return `<div class="slack-shell">
            <div class="slack-message">
                ${renderPlatformAvatar("slack", "slack-avatar")}
                <div class="slack-body">
                    <div class="slack-author-row">
                        <span class="slack-author">${escapeHtml(meta.name)}</span>
                        <span class="slack-app-badge">APP</span>
                        <span class="slack-timestamp">now</span>
                    </div>
                    <div class="slack-text"></div>
                    <div class="preview-attachment"></div>
                </div>
            </div>
        </div>`;
    }

    if (key === "instagram") {
        return `<div class="instagram-post">
            <div class="instagram-head">${renderPlatformAvatar("instagram")}
                <span class="x-name">longevityworldcup</span><span class="instagram-menu" aria-hidden="true">•••</span>
            </div>
            <div class="instagram-media"></div>
            <div class="instagram-actions" aria-hidden="true">
                <svg viewBox="0 0 24 24"><path d="M20.8 4.6a5.5 5.5 0 0 0-7.8 0L12 5.7l-1-1.1a5.5 5.5 0 0 0-7.8 7.8L12 21l8.8-8.6a5.5 5.5 0 0 0 0-7.8Z"/></svg>
                <svg viewBox="0 0 24 24"><path d="M21 11.5A9.5 9.5 0 1 1 5 4.4a9.5 9.5 0 0 1 16 7.1Z"/><path d="m19 18 2 3-6-1"/></svg>
                <svg viewBox="0 0 24 24"><path d="m22 2-8 20-4-8-8-4 20-8ZM10 14 22 2"/></svg>
            </div>
            <div class="instagram-caption"></div>
        </div>`;
    }

    if (key === "push") {
        return `<div class="push-preview">
            <svg class="push-preview-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false"><path d="M12 2a2 2 0 0 0-2 2v.35A6 6 0 0 0 6 10v5l-2 3v1h16v-1l-2-3v-5a6 6 0 0 0-4-5.65V4a2 2 0 0 0-2-2Zm-3 19a3 3 0 0 0 6 0Z"/></svg>
            <div class="push-preview-body-wrap">
                <div class="push-preview-domain">longevityworldcup.com</div>
                <strong class="push-preview-title"></strong>
                <p class="push-preview-body"></p>
            </div>
        </div>`;
    }

    const actions = key === "reddit"
        ? "<span>↑</span><span>↓</span><span>Comment</span><span>Share</span>"
        : "<span>Reply</span><span>Repost</span><span>Like</span><span>View</span>";
    return `<div class="x-post">
        ${renderPlatformAvatar(key)}
        <div class="x-main">
            <div class="x-head">
                <span class="x-name">${escapeHtml(meta.name)}</span>
                <span class="x-handle">${escapeHtml(meta.handle)}</span>
                <span class="x-meta">now</span>
            </div>
            <div class="x-text"></div>
            <div class="preview-attachment"></div>
            <div class="x-actions">${actions}</div>
        </div>
    </div>`;
}

function previewCard(key, index) {
    if (socialCards.has(key)) return socialCards.get(key);

    const element = document.createElement("div");
    element.className = "panel preview-block";
    const push = key === "push";
    if (push) element.id = "webPushPreview";
    element.innerHTML = `<div class="preview-title">
        <h2>${push ? "Website push" : escapeHtml(PLATFORM_PREVIEW_META[key].label)} Preview</h2>
        ${push ? "" : `<button type="button" class="preview-copy-btn" data-copy-key="${key}">Copy Text</button>`}
    </div>${previewBody(key)}`;
    socialPreviewList.insertBefore(element, socialPreviewList.children[index] ?? null);
    const card = {
        key, element,
        text: element.querySelector(".slack-text, .x-text, .instagram-caption"),
        attachment: element.querySelector(".preview-attachment, .instagram-media")
    };
    socialCards.set(key, card);
    return card;
}

function releasePreviewImage(card) {
    if (!card.image) return;
    clearTimeout(card.image.timer);
    card.image.controller.abort();
    if (card.image.url) URL.revokeObjectURL(card.image.url);
    card.image = null;
}

function requestPreviewImage(card, title, content) {
    if (card.image && card.image.title === title && card.image.content === content) return;
    releasePreviewImage(card);

    // Show the text layout immediately. Only ask for artwork when typing pauses.
    const controller = new AbortController();
    const image = { title, content, controller };
    card.image = image;
    updatePreviewImage(card);
    image.timer = setTimeout(async () => {
        try {
            const response = await fetch("/api/custom-event-preview/image", {
                method: "POST",
                headers: { "accept": "image/png", "content-type": "application/json" },
                body: JSON.stringify({ title, content, platform: card.key }),
                signal: controller.signal
            });
            if (!response.ok) throw new Error(`Image preview failed: ${response.status}`);
            const blob = await response.blob();
            if (card.image !== image) return;
            image.url = URL.createObjectURL(blob);
        } catch {
            if (card.image !== image) return;
            image.failed = true;
        }
        updatePreviewImage(card);
    }, 250);
}

function updatePreviewImage(card) {
    const instagram = card.key === "instagram";
    const { title, content, url, failed } = card.image;
    let html;
    if (url) {
        html = `<div class="custom-event-image-frame"><img alt="Generated custom event preview" src="${escapeHtml(url)}"></div>`;
    } else if (instagram) {
        html = `<div class="custom-event-image-frame"><span>${failed ? "Image preview unavailable" : "Rendering image…"}</span></div>`;
    } else {
        const layout = getImagePreviewLayout([title, content].filter(Boolean).join("\n\n"), card.key);
        html = `<div class="image-stage-frame">
            <div class="image-stage">
                <div class="image-card" style="width:${layout.cardWidth}px;height:${layout.cardHeight}px;padding:${layout.padding};">
                    <div class="image-text formatted" style="font-size:${layout.fontSize};line-height:${layout.lineHeight};">${layout.textHtml}</div>
                </div>
            </div>
        </div>`;
    }
    setPreviewMarkup(card.attachment, instagram ? html : `<div class="x-media">${html}</div>`);
}

function updateSocialPreviews(title, content) {
    const combined = content ? `${title}\n\n${content}` : title;
    const plans = getSelectedPlatformPlans(title, content, sendWebpage.checked);
    for (const [key, card] of socialCards) {
        if (key === "push" ? sendWebPush.checked : plans.some(plan => plan.key === key)) continue;
        releasePreviewImage(card);
        card.element.remove();
        socialCards.delete(key);
    }

    plans.forEach((plan, index) => {
        const { key, mode } = plan;
        const card = previewCard(key, index);
        const image = mode === "image";
        let post = plan.postText;
        if (!post) {
            const resolve = slug => resolveMentionSlug(slug, "x");
            const fallbackTitle = collapseWhitespace(plainTextWithLabels(title, resolve));
            const url = getSingleHyperlink(combined) || (sendWebpage.checked && containsHyperlink(combined)
                ? buildPreviewEventUrl(title, content)
                : null);
            post = image
                ? buildImageCaption(fallbackTitle, url ?? "", plan.limit ?? LIMITS.x)
                : buildTextPost(fallbackTitle, plainTextWithLabels(content, resolve), url);
        }
        previewCopyPayloads.set(key, buildPlatformRawText(key, plan, title, content, sendWebpage.checked));

        if (key === "slack") {
            setPreviewMarkup(card.text, renderSlackPreviewMessage(title, content));
        } else if (key === "instagram") {
            setPreviewMarkup(card.text, `<strong>longevityworldcup</strong> ${escapeHtml(post).replace(/\n/g, "<br>")}`);
        } else {
            const visibleText = key === "x" && !image ? getXPreviewVisibleText(post) : post;
            setPreviewMarkup(card.text, formatPlainPostTextToHtml(visibleText, collectClickableMentions(combined, key)));
            if (key === "telegram") card.element.querySelector(".x-actions").hidden = !image;
        }

        card.ogUrl = getOgPreviewUrl(key, plan);
        if (image) {
            requestPreviewImage(card, title, content);
        } else {
            releasePreviewImage(card);
            ensureOgPreview(card.ogUrl);
            setPreviewMarkup(card.attachment, renderOgCard(card.ogUrl, key !== "bluesky"));
        }
    });

    if (sendWebPush.checked) {
        const { element } = previewCard("push", plans.length);
        setPreviewMarkup(element.querySelector(".push-preview-title"), escapeHtml(pushPreviewText(title, 100, 512)));
        setPreviewMarkup(element.querySelector(".push-preview-body"), escapeHtml(pushPreviewText(content, 200, 1400)));
    }
}

const manualCopyDialog = document.getElementById("manualCopyDialog");
const manualCopyText = document.getElementById("manualCopyText");
manualCopyDialog.addEventListener("keydown", event => {
    if (event.key !== "Tab" || event.defaultPrevented) return;
    event.preventDefault();
    (event.target === manualCopyText ? manualCopyDialog.querySelector("button") : manualCopyText).focus();
});
manualCopyDialog.addEventListener("close", () => {
    if (!manualCopyDialog.open) manualCopyText.value = "";
});

// A clipboard prompt can outlive the draft or a newer copy. Only the
// current text may claim success or take focus for manual selection.
let activeCopy = null;

function resetCopy() {
    if (!activeCopy) return;
    clearTimeout(activeCopy.timer);
    activeCopy.clear?.();
    activeCopy = null;
}

function refreshCopyState() {
    if (activeCopy && activeCopy.read() !== activeCopy.value) resetCopy();
}

async function copyOrSelect(read, confirm, clear, duration) {
    resetCopy();
    const value = read();
    if (value == null) return;
    const request = { read, value, focus: document.activeElement };
    activeCopy = request;
    let copied = false;
    try {
        await navigator.clipboard.writeText(value);
        copied = true;
    } catch { /* Offer manual selection below. */ }
    if (activeCopy !== request) return;
    activeCopy = null;
    if (read() !== value) return;
    if (!copied) {
        if (document.activeElement !== request.focus) return;
        manualCopyText.value = value;
        manualCopyDialog.showModal();
        manualCopyText.select();
        manualCopyText.scrollTop = 0;
        return;
    }
    confirm();
    if (clear) activeCopy = { read, value, clear, timer: setTimeout(resetCopy, duration) };
}

function copyPreviewText(button, key) {
    const read = () => button.isConnected && (key !== "webpage" || sendWebpage.checked)
        ? previewCopyPayloads.get(key) : undefined;
    copyOrSelect(read, () => {
        button.textContent = "Copied";
        button.classList.add("is-copied");
    }, () => {
        button.textContent = "Copy Text";
        button.classList.remove("is-copied");
    }, 1400);
}
