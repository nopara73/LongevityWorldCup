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

    [Fact]
    public async Task DiscussionSheets_KeepEnlargedTimestampsClearOfTheAuthorsActions()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 740 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var state = DiscussionWorkspaceState();
        var note = JsonSerializer.SerializeToNode(Note("p1", "Browser Tester", 12, "2026-06-27", "Quiet day."))!;
        note["updatedAtUtc"] = "2026-06-27T10:00:00Z";
        state["notes"] = new JsonArray(note);
        state["public"]!["notes"] = state["notes"]!.DeepClone();
        var page = await OpenDiscussionPolishAsync(context, state);
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        var header = DiscussionThread(page, "p1", 12).Locator(".lmx-discussion-post-header");
        await Assertions.Expect(header.Locator("time")).ToHaveTextAsync("4 days ago");
        Assert.True(await header.EvaluateAsync<bool>("""
            header => {
                const range = document.createRange();
                range.selectNodeContents(header.querySelector('time'));
                const time = range.getBoundingClientRect();
                return [...header.querySelectorAll('button')].every(button => {
                    const box = button.getBoundingClientRect();
                    return box.width >= 44 && box.height >= 44 &&
                        (box.top >= time.bottom || box.bottom <= time.top || box.left >= time.right || box.right <= time.left);
                });
            }
            """), "The full timestamp must remain readable beside the author's touch targets.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscussionSheets_ShowLoadedPostsAndRepliesTogetherWhenScrolling(bool reducedMotion)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 720 },
            ReducedMotion = reducedMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        var state = DiscussionWorkspaceState();
        state["notes"] = new JsonArray(Enumerable.Range(1, 21).Select(day =>
            JsonSerializer.SerializeToNode(Note("p2", "Ari", day, "2026-06-19", $"Day {day}.",
                replies: [Reply($"r{day}", "p3", "Bea", "Nice.", "2026-06-19T09:00:00Z")]))).ToArray());
        state["public"]!["notes"] = state["notes"]!.DeepClone();
        var page = await OpenDiscussionPolishAsync(context, state);
        var thread = page.Locator("#lmxNotes > article").Nth(4);
        var opacities = await thread.EvaluateAsync<double[]>("""
            async post => {
                // Each step samples after the page's intersection observers, before waiting for any animation to finish.
                const frame = () => new Promise(done => new IntersectionObserver((_, observer) => {
                    observer.disconnect();
                    done();
                }).observe(document.body));
                const parts = [post, post.querySelector('.lmx-discussion-reply-item')];
                const readings = [];
                for (const top of [innerHeight + 100, 80, -post.offsetHeight, 80]) {
                    scrollBy({ top: post.getBoundingClientRect().top - top, behavior: 'instant' });
                    await frame();
                    readings.push(...parts.map(el => Number(getComputedStyle(el).opacity)));
                }
                return readings;
            }
            """);
        Assert.All(opacities, value => Assert.Equal(1d, value));

        // Older posts from the snapshot must also be readable on the frame that appends them.
        await page.EvaluateAsync("""
            () => {
                window.historyFades = [];
                const animate = Element.prototype.animate;
                Element.prototype.animate = function(frames, options) {
                    if (this.matches('#lmxNotes > article, #lmxNotes .lmx-discussion-reply-item') &&
                        frames.some(frame => Number(frame.opacity) < 1))
                        window.historyFades.push(this.closest('.lmx-note').dataset.feedKey);
                    return animate.call(this, frames, options);
                };
            }
            """);
        var posts = page.Locator("#lmxNotes > article");
        var initialCount = await posts.CountAsync();
        var older = page.Locator("#lmxFeedOlder");
        await Assertions.Expect(older).ToBeEnabledAsync();
        await older.EvaluateAsync("button => button.click()");
        await Assertions.Expect(posts.Nth(initialCount)).ToBeAttachedAsync();
        Assert.Empty(await page.EvaluateAsync<string[]>("() => window.historyFades"));
    }
}
