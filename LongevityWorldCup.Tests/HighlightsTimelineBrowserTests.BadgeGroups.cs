using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class HighlightsTimelineBrowserTests
{
    // A group of badges shares as the group, and its link opens on all of it.
    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task BadgeGroup_SharesAndOpensAsTheWholeGroup(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, Locale = "en-US", TimezoneId = "UTC",
            ReducedMotion = ReducedMotion.Reduce, HasTouch = width < 600
        });
        string[] badges =
        [
            "badge[PhenoAge – lowest] place[1]", "badge[Bortz Age – lowest] place[2]",
            "badge[Best Domain – Liver] cat[Global] place[1]", "badge[Best Domain – Kidney] cat[Global] place[1]",
            "badge[Age Reduction] cat[Global] place[1]", "badge[Chronological Age – Oldest] place[3]"
        ];
        var events = Enumerable.Range(0, 60)
            .Select(i => new { Id = "recent-" + i, Type = 0, Text = "Recent timeline milestone " + i, OccurredAt = "2026-10-20T12:00:00Z" })
            .Concat(badges.Select((badge, i) => new
            {
                Id = i == 0 ? "group-first" : "group-" + i, Type = 5, Text = "slug[timeline-a] " + badge, OccurredAt = "2026-10-15T12:00:00Z"
            }));
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(events) }));
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new() { ContentType = "application/json", Body = Athletes }));
        var page = await context.NewPageAsync();
        var row = page.Locator("tr.main-row[data-event-id='group-first']");

        await page.GotoAsync("/events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var share = row.Locator(".event-permalink");
        await Assertions.Expect(share).ToHaveAttributeAsync("href", "/events?badges=group-first");
        await Assertions.Expect(share).ToHaveAttributeAsync("data-share-image", "/og/badges/group-first.png");
        await share.ClickAsync();
        await Assertions.Expect(page.Locator(".lwc-share")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".lwc-share__destination[data-network=email]")).ToHaveAttributeAsync("href",
            new Regex(@"subject=Ada%20Timeline%20bagged%206%20new%20badges&.*events%3Fbadges%3Dgroup-first"));

        await page.GotoAsync("/events?badges=group-first", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(row).ToBeInViewportAsync();
        await Assertions.Expect(row).ToHaveClassAsync(new Regex(@"\bis-linked\b"));
        await Assertions.Expect(row.Locator(".event-message-cell .badge-class")).ToHaveCountAsync(badges.Length);
    }
}
