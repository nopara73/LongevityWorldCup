using Microsoft.Playwright;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    [Theory]
    [InlineData(320, ColorScheme.Light)]
    [InlineData(390, ColorScheme.Light)]
    [InlineData(1440, ColorScheme.Dark)]
    public async Task DiscussionSheets_KeepActionsOnTheNameLineAndEndInYourBubble(int width, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ColorScheme = theme,
            IsMobile = width < 600, HasTouch = width < 600, ReducedMotion = ReducedMotion.Reduce
        });
        var state = DiscussionWorkspaceState();
        state["notes"] = new JsonArray(
            JsonSerializer.SerializeToNode(Note("p1", "Browser Tester", 12, "2026-06-19", "Quiet day."))!,
            JsonSerializer.SerializeToNode(Note("p2", "Ari", 12, "2026-06-19", new string('x', 60) + " and a remark too long to be a short one.", replies: [
                Reply("r1", "p2", "Ari", "🔥🔥💪🏽", "2026-06-19T09:00:00Z"),
                Reply("r2", "p1", "Browser Tester", "Great 🔥", "2026-06-19T10:00:00Z")]))!);
        state["public"]!["notes"] = state["notes"]!.DeepClone();
        var page = await OpenDiscussionPolishAsync(context, state);
        var own = DiscussionThread(page, "p1", 12);
        var thread = DiscussionThread(page, "p2", 12);
        await Assertions.Expect(thread.Locator("[data-lmx-thread]").First).ToBeVisibleAsync();
        foreach (var post in new[] { own, thread })
            Assert.True(await post.EvaluateAsync<bool>("""
                post => {
                    const name = post.querySelector('.lmx-discussion-post-author strong').getBoundingClientRect();
                    const meta = post.querySelector('.lmx-discussion-post-author small').getBoundingClientRect();
                    const sheet = post.getBoundingClientRect();
                    const words = [...post.querySelectorAll('.lmx-discussion-post-author :is(strong, time, .lmx-day-chip, .lmx-discussion-count)')]
                        .filter(e => e.getClientRects().length).map(e => {
                            const range = document.createRange(); range.selectNodeContents(e); return range.getBoundingClientRect();
                        });
                    return post.scrollWidth <= post.clientWidth && meta.top >= name.bottom - 1 &&
                        [...post.querySelectorAll('.lmx-discussion-post-actions > button')].every(button => {
                            const box = button.getBoundingClientRect(), middle = box.top + box.height / 2;
                            return middle >= name.top - 4 && middle <= meta.bottom + 1 && box.right <= sheet.right && !words.some(word =>
                                word.left < box.right - 1 && word.right > box.left + 1 && word.top < box.bottom - 1 && word.bottom > box.top + 1);
                        });
                }
                """), $"{width}px: post actions must stay on the name line, clear of its words.");
        await Assertions.Expect(own.Locator(".lmx-discussion-post-actions > button")).ToHaveCountAsync(3);
        await Assertions.Expect(own.Locator(".lmx-discussion-count")).ToBeHiddenAsync();
        await Assertions.Expect(thread.Locator(".lmx-discussion-count")).ToHaveTextAsync("2 replies");
        await Assertions.Expect(thread.Locator(".lmx-discussion-count")).ToBeVisibleAsync();

        await Assertions.Expect(own.Locator(":scope > p.lmx-short-remark")).ToHaveCountAsync(1);
        await Assertions.Expect(thread.Locator(":scope > p.lmx-short-remark")).ToHaveCountAsync(0);
        await Assertions.Expect(thread.Locator("p.lmx-emoji-remark")).ToHaveTextAsync("🔥🔥💪🏽");
        await Assertions.Expect(thread.Locator(".lmx-discussion-reply-item.is-own")).ToHaveAttributeAsync("data-discussion-reply-id", "r2");

        // The line runs on to the empty bubble only where there is a conversation to join.
        await Assertions.Expect(own.Locator("[data-discussion-quick-reply]")).Not.ToHaveAttributeAsync("data-lmx-line", new System.Text.RegularExpressions.Regex("."));
        await Assertions.Expect(thread.Locator("[data-discussion-quick-reply]")).ToHaveAttributeAsync("data-lmx-line", width < 600 ? "above" : "beside");
        var line = await thread.EvaluateAsync<double[]>("""
            post => {
                const quick = post.querySelector('[data-discussion-quick-reply]'), box = quick.getBoundingClientRect(), line = getComputedStyle(quick, '::before');
                const replies = post.querySelector('.lmx-discussion-replies'), rail = getComputedStyle(replies, '::before');
                const top = box.top + quick.clientTop + parseFloat(line.top);
                return [box.left + quick.clientLeft + parseFloat(line.left), replies.getBoundingClientRect().left + replies.clientLeft + parseFloat(rail.left),
                    top, replies.getBoundingClientRect().top + replies.clientTop + parseFloat(rail.top) + parseFloat(rail.height),
                    top + parseFloat(line.height), quick.dataset.lmxLine === 'above' ? box.top : box.top + box.height / 2];
            }
            """);
        for (var i = 0; i < line.Length; i += 2) Assert.InRange(line[i] - line[i + 1], -2.5, 2.5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscussionSheets_RiseOnceFromBelowAndNeverStayHidden(bool reducedMotion)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 720 },
            ReducedMotion = reducedMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        var state = DiscussionWorkspaceState();
        state["notes"] = new JsonArray(Enumerable.Range(1, 9).Select(day =>
            JsonSerializer.SerializeToNode(Note("p2", "Ari", day, "2026-06-19", string.Join("\n", Enumerable.Repeat($"Day {day}.", 8)),
                replies: [Reply($"r{day}", "p3", "Bea", "Nice.", "2026-06-19T09:00:00Z")]))).ToArray());
        state["public"]!["notes"] = state["notes"]!.DeepClone();
        await context.AddInitScriptAsync("""
            window.sheetRises = [];
            (animate => Element.prototype.animate = function (...args) {
                if (this.matches('#lmxNotes > article')) window.sheetRises.push(this.dataset.discussionPostChallengeDay);
                return animate.apply(this, args);
            })(Element.prototype.animate);
            """);
        var page = await OpenDiscussionPolishAsync(context, state);
        const string hidden = "() => [...document.querySelectorAll('#lmxNotes > article')].filter(e => e.getBoundingClientRect().top < innerHeight && getComputedStyle(e).opacity !== '1').length";
        for (var pass = 0; pass < 2; pass++)
        {
            // An observer made now reports after the page's own, so each step ends once they have seen it.
            for (var step = 0; step < 14; step++)
                await page.EvaluateAsync("""
                    () => {
                        scrollBy({ top: 300, behavior: 'instant' });
                        return new Promise(resolve => new IntersectionObserver((_, observer) => { observer.disconnect(); resolve(); }).observe(document.body));
                    }
                    """);
            await WaitForFiniteAnimationsAsync(page);
            Assert.Equal(0, await page.EvaluateAsync<int>(hidden));
            await page.EvaluateAsync("() => scrollTo({ top: 0, behavior: 'instant' })");
        }
        var rises = await page.EvaluateAsync<string[]>("() => window.sheetRises");
        if (reducedMotion) Assert.Empty(rises);
        else Assert.NotEmpty(rises);
        Assert.Equal(rises.Distinct(), rises);
        Assert.Equal(0, await page.Locator("#lmxNotes [data-lmx-entrance]").CountAsync());
    }
}
