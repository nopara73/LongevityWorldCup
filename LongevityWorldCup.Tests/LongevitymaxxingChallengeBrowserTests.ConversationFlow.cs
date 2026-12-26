using Microsoft.Playwright;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    [Theory]
    [InlineData(390, ColorScheme.Dark)]
    [InlineData(1280, ColorScheme.Light)]
    public async Task ConversationFlow_CompactBrowsingPreservesUnreadRepliesAndEditors(int width, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new() {
            ViewportSize = new() { Width = width, Height = 844 }, ColorScheme = theme,
            IsMobile = width < 600, HasTouch = width < 600, ReducedMotion = ReducedMotion.Reduce
        });
        await RouteChallengeResourcesAsync(context);
        var state = ConversationWorkspaceState();
        state["readContext"] = ReadPostContext(10, "p7", 5, "r4");
        var reads = 0;
        await context.RouteAsync("**/api/longevitymaxxing/discussion/read", route => {
            reads++;
            return FulfillJsonAsync(route, AcknowledgeBrowserUnread(state, route.Request.PostData!).ToJsonString());
        });
        var page = await OpenDiscussionPolishAsync(context, state);
        var jump = page.Locator("#lmxDiscussionJump");
        await Assertions.Expect(page.Locator("#lmxDiscussionUnread")).ToBeVisibleAsync();
        await jump.ClickAsync();
        await Assertions.Expect(page.Locator("#lmxNotesTitle")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lmxNotesTitle")).ToBeInViewportAsync();
        var thread = DiscussionThread(page, "p7", 5);
        var unread = thread.Locator("[data-discussion-reply-id='r4']");
        var compact = page.Locator("#lmxFeedCompact");
        var fold = thread.Locator("[data-discussion-fold]");
        await Assertions.Expect(unread).ToBeVisibleAsync();
        await compact.ClickAsync();
        await Assertions.Expect(compact).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(fold).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(unread).ToBeHiddenAsync();
        var photo = DiscussionThread(page, "p2", 22).Locator(".lmx-note-photo");
        await photo.ClickAsync();
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(photo).ToBeFocusedAsync();
        await fold.PressAsync("Enter");
        await Assertions.Expect(unread).ToBeVisibleAsync();
        await fold.PressAsync("Space");
        await Assertions.Expect(unread).ToBeHiddenAsync();
        await Assertions.Expect(fold).ToBeFocusedAsync();
        Assert.Equal(0, reads);

        await thread.EvaluateAsync("e => scrollBy({ top: e.getBoundingClientRect().top - 80, behavior: 'instant' })");
        await thread.Locator(".lmx-discussion-count").ClickAsync();
        await Assertions.Expect(unread).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lmxDiscussionUnread")).ToBeHiddenAsync();
        Assert.Equal(1, reads);
        await Assertions.Expect(DiscussionThread(page, "p2", 22).Locator("[data-discussion-replies]")).ToBeHiddenAsync();
        await page.GoBackAsync();
        await page.WaitForFunctionAsync("() => location.hash === '#discussion' && Math.abs(document.querySelector('#lmxNotes > article').getBoundingClientRect().top - 80) < 2");
        await thread.Locator("[data-discussion-reply-edit]").ClickAsync();
        var draft = thread.Locator("textarea");
        await draft.FillAsync("This edit is still in progress.");
        await Assertions.Expect(fold).ToBeDisabledAsync();
        await compact.ClickAsync();
        await compact.ClickAsync();
        await Assertions.Expect(draft).ToBeVisibleAsync();
        await Assertions.Expect(draft).ToHaveValueAsync("This edit is still in progress.");
        await draft.PressAsync("Escape");
        await fold.ClickAsync();
        await page.EvaluateAsync("location.hash = '#discussion/post/p7/5/reply/r3'");
        var linked = thread.Locator("[data-discussion-reply-id='r3']");
        await Assertions.Expect(linked).ToBeFocusedAsync();
        await Assertions.Expect(linked).ToBeVisibleAsync();
        await Assertions.Expect(fold).ToHaveAttributeAsync("aria-expanded", "true");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConversationFlow_QuickEntryResumesDraftAndEscapeDismissesOneLayer(bool dialog)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 } });
        var page = await OpenDiscussionWorkspaceAsync(context, ConversationWorkspaceState(), dialog);
        var thread = DiscussionThread(page, "p7", 5, "#lmxNotes");
        var quick = thread.Locator("[data-discussion-quick-reply]");
        await quick.ClickAsync();
        var textarea = thread.Locator("[data-discussion-reply-composer] textarea");
        await Assertions.Expect(textarea).ToBeFocusedAsync();
        await Assertions.Expect(quick).ToBeHiddenAsync();
        await textarea.FillAsync("Try this with @Ar");
        await Assertions.Expect(thread.Locator(".lmx-mention-options")).ToBeVisibleAsync();
        await textarea.PressAsync("Escape");
        await Assertions.Expect(thread.Locator(".lmx-mention-options")).ToBeHiddenAsync();
        await Assertions.Expect(textarea).ToBeFocusedAsync();
        await textarea.PressAsync("Escape");
        await Assertions.Expect(textarea).ToHaveCountAsync(0);
        await Assertions.Expect(quick).ToBeFocusedAsync();
        await Assertions.Expect(quick).ToContainTextAsync("Resume your reply…");
        await Assertions.Expect(page.Locator("#lmxCheckinList [data-discussion-post-participant-id]")).ToHaveCountAsync(0);
        await quick.ClickAsync();
        await Assertions.Expect(textarea).ToHaveValueAsync("Try this with @Ar");
        await thread.Locator("[data-reply-action='submit']").PressAsync("Escape");
        await Assertions.Expect(quick).ToBeFocusedAsync();
        await quick.ClickAsync();
        await thread.Locator("[data-reply-action='discard']").ClickAsync();
        await Assertions.Expect(quick).ToBeFocusedAsync();
        await Assertions.Expect(quick).ToContainTextAsync("Write a reply…");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConversationFlow_HistoryFoldsWithoutLosingDraftsCachedRepliesOrSharedLinks(bool dialog)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var requests = 0;
        await context.RouteAsync("**/api/longevitymaxxing/discussion/replies/page", route => {
            Interlocked.Increment(ref requests);
            return FulfillJsonAsync(route, EarlierPolishReplies());
        });
        var page = await OpenDiscussionWorkspaceAsync(context, ConversationWorkspaceState(), dialog);
        var root = "#lmxNotes";
        var thread = DiscussionThread(page, "p7", 5, root);
        var earlier = thread.Locator("[data-discussion-replies-page]");
        await earlier.ScrollIntoViewIfNeededAsync();
        var anchor = thread.Locator("[data-discussion-reply-id='r3']");
        // The check-in tab's smooth scroll may finish during ClickAsync's actionability wait.
        // Measure at activation so this assertion isolates the history update's scroll preservation.
        await earlier.EvaluateAsync("""
            button => button.addEventListener('click', () => {
                window.flowHistoryAnchorTop = button.closest('article')
                    .querySelector('[data-discussion-reply-id="r3"]').getBoundingClientRect().top;
            }, { capture: true, once: true })
            """);
        await earlier.ClickAsync();
        await Assertions.Expect(thread.Locator("[data-discussion-reply-id]:not([hidden])")).ToHaveCountAsync(5);
        var anchorTop = await page.EvaluateAsync<double>("window.flowHistoryAnchorTop");
        Assert.InRange((await anchor.BoundingBoxAsync())!.Y, anchorTop - 3, anchorTop + 3);
        await thread.Locator("[data-discussion-quick-reply]").ClickAsync();
        var textarea = thread.Locator("textarea");
        await textarea.FillAsync("Keep my place and draft.");
        await textarea.EvaluateAsync("e => { e.setSelectionRange(5, 13); window.flowDraft = e; }");
        await thread.Locator("[data-discussion-replies-collapse]").ClickAsync();
        await Assertions.Expect(thread.Locator("[data-discussion-reply-id]:not([hidden])")).ToHaveCountAsync(3);
        await Assertions.Expect(thread.Locator("[data-discussion-replies-expand]")).ToBeFocusedAsync();
        await Assertions.Expect(textarea).ToHaveValueAsync("Keep my place and draft.");
        Assert.True(await textarea.EvaluateAsync<bool>("e => e === window.flowDraft && e.selectionStart === 5 && e.selectionEnd === 13"));
        await thread.Locator("[data-discussion-replies-expand]").ClickAsync();
        await Assertions.Expect(thread.Locator("[data-discussion-reply-id]:not([hidden])")).ToHaveCountAsync(5);
        Assert.Equal(1, requests);
        await thread.Locator("[data-discussion-replies-collapse]").ClickAsync();
        await textarea.PressAsync("Escape");
        // Browsing the feed must keep the collapsed choice and cached history.
        if (!dialog)
        {
            await DiscussionThread(page, "p6", 19).ScrollIntoViewIfNeededAsync();
            await thread.ScrollIntoViewIfNeededAsync();
            await Assertions.Expect(thread.Locator("[data-discussion-reply-id]:not([hidden])")).ToHaveCountAsync(3);
        }
        await page.EvaluateAsync("location.hash = '#discussion/post/p7/5/reply/r1'");
        var linked = DiscussionThread(page, "p7", 5).Locator("[data-discussion-reply-id='r1']");
        await Assertions.Expect(linked).ToBeFocusedAsync();
        await Assertions.Expect(linked).ToBeVisibleAsync();
        Assert.Equal(1, requests);
        await DiscussionThread(page, "p7", 5).Locator("[data-discussion-quick-reply]").ClickAsync();
        await Assertions.Expect(DiscussionThread(page, "p7", 5).Locator("textarea")).ToHaveValueAsync("Keep my place and draft.");
    }

    [Fact]
    public async Task ConversationFlow_HistoryCannotHideAnActiveEarlierEdit()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var earlier = JsonNode.Parse(EarlierPolishReplies())!;
        earlier["replies"]![0]!["participantId"] = "p1";
        earlier["replies"]![0]!["displayName"] = "Browser Tester";
        await context.RouteAsync("**/api/longevitymaxxing/discussion/replies/page", route => FulfillJsonAsync(route, earlier.ToJsonString()));
        var page = await OpenDiscussionWorkspaceAsync(context, ConversationWorkspaceState());
        var thread = DiscussionThread(page, "p7", 5);
        await thread.Locator("[data-discussion-replies-page]").ClickAsync();
        var reply = thread.Locator("[data-discussion-reply-id='r1']");
        await reply.Locator("[data-discussion-reply-edit]").ClickAsync();
        await reply.Locator("textarea").FillAsync("An unfinished earlier edit.");
        await Assertions.Expect(thread.Locator("[data-discussion-replies-collapse]")).ToBeDisabledAsync();
        await reply.Locator("textarea").PressAsync("Escape");
        await thread.Locator("[data-discussion-replies-collapse]").ClickAsync();
        await Assertions.Expect(reply).ToBeHiddenAsync();
        await thread.Locator("[data-discussion-replies-expand]").ClickAsync();
        await reply.Locator("[data-discussion-reply-edit]").ClickAsync();
        await Assertions.Expect(reply.Locator("textarea")).ToHaveValueAsync("An unfinished earlier edit.");
        await reply.Locator("textarea").PressAsync("Escape");
        await reply.Locator("[data-discussion-reply-to]").ClickAsync();
        await thread.Locator("[data-discussion-replies-collapse]").ClickAsync();
        await thread.Locator("textarea").PressAsync("Escape");
        await Assertions.Expect(thread.Locator("[data-discussion-quick-reply]")).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task ConversationFlow_PostLinksAlignTheOpeningOfTallExpandedThreads(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 740 } });
        var state = ConversationWorkspaceState();
        foreach (var notes in new[] { state["notes"]!, state["public"]!["notes"]! })
        {
            var post = notes.AsArray()[0]!;
            post["replies"] = JsonSerializer.SerializeToNode(Enumerable.Range(1, 12).Select(index =>
                Reply($"tall-{index}", "p3", "Bea Builder", "Sharing a little more context about the workout and recovery.", $"2026-07-01T08:{index:D2}:00Z")));
            post["replyCount"] = 12;
        }
        var page = await OpenDiscussionPolishAsync(context, state, "#discussion/post/p7/5/reply/tall-12", signedIn: false);
        var thread = DiscussionThread(page, "p7", 5);
        await Assertions.Expect(thread.Locator("[data-discussion-reply-id='tall-12']")).ToBeFocusedAsync();
        await thread.Locator(".lmx-discussion-post-header [data-discussion-link]").First.ClickAsync();
        await Assertions.Expect(thread).ToBeFocusedAsync();
        var bounds = await thread.BoundingBoxAsync();
        Assert.True(bounds!.Height > 740);
        var inset = await thread.EvaluateAsync<double>("e => parseFloat(getComputedStyle(e).scrollMarginTop) + parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop)");
        Assert.InRange(bounds.Y, inset - 1, inset + 1);
        Assert.InRange(bounds.Y, 0, 200);
        await Assertions.Expect(thread.Locator("[data-discussion-quick-reply]")).ToHaveCountAsync(0);
    }
}
