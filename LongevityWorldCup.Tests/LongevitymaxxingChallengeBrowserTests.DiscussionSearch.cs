using Microsoft.Playwright;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task DiscussionSearch_OpensAnEarlierReplyAndReturnsToResultsWithoutLosingADraft(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.RouteAsync("**/api/longevitymaxxing/discussion/replies/page", r => FulfillJsonAsync(r, EarlierPolishReplies()));
        await context.RouteAsync("**/api/longevitymaxxing/discussion/search", route =>
        {
            var request = JsonNode.Parse(route.Request.PostData!)!;
            return FulfillJsonAsync(route, request["filter"]!.ToString() == "mine" &&
                request["query"]!.ToString() == "tomorrow" && request["accessToken"]!.ToString() == "browser-token"
                ? JsonSerializer.Serialize(new
                {
                    total = 1,
                    results = new[] { new
                    {
                        thread = new { participantId = "p7", challengeDay = 5, systemPostId = (string?)null },
                        displayName = "Fox", replyCount = 5, replyAuthor = "Cam", replyId = "r2",
                        excerpt = "Trying the same approach tomorrow.", lastActivityAtUtc = "2026-06-29T12:00:00Z",
                        isUnread = false, needsAdvice = false, inRemarks = false, isAnnouncement = false
                    } }
                }) : """{"results":[],"total":0}""");
        });
        var page = await OpenDiscussionPolishAsync(context, hash: "#discussion");
        var original = DiscussionThread(page, "p2", 22);
        await original.Locator("[data-discussion-quick-reply]").ClickAsync();
        await original.Locator("textarea").FillAsync("Saving this for later");
        var input = page.Locator("#lmxFind");
        await input.FillAsync("tomorrow");
        await page.Locator("[data-find=mine]").ClickAsync();
        var result = page.Locator("#lmxFindMatches a");
        await Assertions.Expect(result.Locator("mark")).ToHaveTextAsync("tomorrow");
        await result.ClickAsync();
        var thread = DiscussionThread(page, "p7", 5);
        var reply = thread.Locator("[data-discussion-reply-id=r2]");
        await Assertions.Expect(reply).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lmxNotes > article:visible")).ToHaveCountAsync(1);
        await reply.Locator("[data-discussion-reply-to]").ClickAsync();
        await Assertions.Expect(thread.Locator("[data-discussion-reply-id=r2] + .lmx-discussion-reply-slot textarea")).ToBeFocusedAsync();
        await page.Locator("#lmxSearchBack").ClickAsync();
        await Assertions.Expect(result).ToBeFocusedAsync();
        await Assertions.Expect(input).ToHaveValueAsync("tomorrow");
        await page.Locator("#lmxFindReset").ClickAsync();
        await Assertions.Expect(original).ToBeVisibleAsync();
        await original.Locator("[data-discussion-quick-reply].has-draft").ClickAsync();
        await Assertions.Expect(original.Locator("textarea")).ToHaveValueAsync("Saving this for later");
    }

    [Fact]
    public async Task DiscussionSearch_GuestCanRetryAndClearAnEmptyFilter()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 760 }
        });
        var attempts = 0;
        await context.RouteAsync("**/api/longevitymaxxing/discussion/search", route => ++attempts == 1
            ? route.FulfillAsync(new() { Status = 503 })
            : FulfillJsonAsync(route, """{"results":[],"total":0}"""));
        var page = await OpenDiscussionPolishAsync(context, hash: "#discussion", signedIn: false);
        await Assertions.Expect(page.Locator("[data-find=mine]")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("[data-find=unread]")).ToBeHiddenAsync();
        await page.Locator("[data-find=advice]").ClickAsync();
        var retry = page.Locator("#lmxFindMore");
        await Assertions.Expect(retry).ToHaveTextAsync("Retry");
        await retry.ClickAsync();
        await Assertions.Expect(page.Locator("#lmxFindStatus")).ToHaveTextAsync("No matching discussions");
        await page.Locator("[data-find=all]").ClickAsync();
        await Assertions.Expect(page.Locator("#lmxNotes")).ToBeVisibleAsync();
    }
}
