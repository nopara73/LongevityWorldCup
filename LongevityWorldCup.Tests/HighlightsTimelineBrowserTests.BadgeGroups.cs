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
        var lookups = 0;
        var unversioned = 0;
        await context.RouteAsync("**/og/badges/group-first/preview", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new { imageUrl = $"/og/badges/group-first.png?v={++lookups}" })
        }));
        await context.RouteAsync("**/og/badges/group-first.png*", route =>
        {
            if (new Uri(route.Request.Url).Query.Length == 0) unversioned++;
            return route.FulfillAsync(new() { ContentType = "image/svg+xml", Body = "<svg xmlns='http://www.w3.org/2000/svg' width='1200' height='630'/>" });
        });
        var page = await context.NewPageAsync();
        var row = page.Locator("tr.main-row[data-event-id='group-first']");

        await page.GotoAsync("/events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var share = row.Locator(".event-permalink");
        await Assertions.Expect(share).ToHaveAttributeAsync("href", "/events?badges=group-first");
        Assert.Equal(0, lookups);
        if (width < 600) await share.TapAsync();
        else await share.PressAsync("Enter");
        var image = page.Locator(".lwc-share__preview.is-loaded img");
        await Assertions.Expect(image).ToHaveAttributeAsync("src", "/og/badges/group-first.png?v=1");
        Assert.Equal(0, unversioned);
        await Assertions.Expect(page.Locator(".lwc-share")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".lwc-share__destination[data-network=email]")).ToHaveAttributeAsync("href",
            new Regex(@"subject=Ada%20Timeline%20bagged%206%20new%20badges&.*events%3Fbadges%3Dgroup-first"));

        await page.Keyboard.PressAsync("Escape");
        if (width < 600) await share.TapAsync();
        else await share.PressAsync("Enter");
        await Assertions.Expect(image).ToHaveAttributeAsync("src", "/og/badges/group-first.png?v=2");
        Assert.Equal(2, lookups);
        Assert.Equal(0, unversioned);

        await page.GotoAsync("/events?badges=group-first", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(row).ToBeInViewportAsync();
        await Assertions.Expect(row).ToHaveClassAsync(new Regex(@"\bis-linked\b"));
        await Assertions.Expect(row.Locator(".event-message-cell .badge-class")).ToHaveCountAsync(badges.Length);
        await Assertions.Expect(row).ToBeFocusedAsync();
        await Assertions.Expect(row.Locator(".linked-badges .badge-class").First.Locator("i")).ToHaveClassAsync("fa fa-feather");
        Assert.True(await share.EvaluateAsync<bool>("""
            async trigger => {
                const top = window.scrollY;
                const first = trigger.closest('table').querySelector('tr.main-row');
                await window.loadEventsTable(Infinity, false, null, true, {live:true});
                return trigger.isConnected && first.isConnected && Math.abs(window.scrollY - top) < 2;
            }
            """));
    }

    [Fact]
    public async Task BadgeGroup_DistinguishesGroupLinksFromSingleAndAmbiguousIds()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce, HasTouch = true
        });
        const string events = """
            [
              {"Id":"first","Type":5,"Text":"slug[timeline-a] badge[PhenoAge – Lowest] place[1]","OccurredAt":"2026-10-15T12:00:00Z"},
              {"Id":"second","Type":5,"Text":"slug[timeline-a] badge[Bortz Age – lowest] place[2]","OccurredAt":"2026-10-15T12:00:00Z"},
              {"Id":"third","Type":5,"Text":"slug[timeline-a] badge[Best domain – liver] place[2]","OccurredAt":"2026-10-15T12:00:00Z"},
              {"Id":"one","Type":5,"Text":"slug[timeline-b] badge[Best domain – kidney] place[1]","OccurredAt":"2026-10-15T12:00:00Z"}
            ]
            """;
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new() { ContentType = "application/json", Body = events }));
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new() { ContentType = "application/json", Body = Athletes }));
        var page = await context.NewPageAsync();
        var first = page.Locator("tr[data-event-id=first]");
        foreach (var query in new[] { "badges=first&badges=second", "badges=one", "badges=second" })
        {
            await page.GotoAsync("/events?" + query);
            await Assertions.Expect(first).ToContainTextAsync("bagged 3 new badges");
            await Assertions.Expect(page.Locator("tr.main-row.is-linked")).ToHaveCountAsync(0);
            Assert.Null(await page.EvaluateAsync<string?>("document.querySelector('tr.main-row:focus')?.dataset.eventId"));
        }

        await page.GotoAsync("/events?event=first&badges=first");
        await Assertions.Expect(first.Locator(".badge-class")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("tr[data-event-id=second] [data-lwc-share]")).ToHaveCountAsync(0);
        await page.GotoAsync("/events?BADGES=first");
        await Assertions.Expect(page.Locator("tr.main-row.is-linked")).ToHaveAttributeAsync("data-event-id", "first");
        await Assertions.Expect(page.Locator("tr[data-event-id=one] .event-permalink")).ToHaveAttributeAsync("href", "/events?event=one");
        // The linked row takes focus on the next frame, which can otherwise steal Enter from Share.
        await Assertions.Expect(first).ToBeFocusedAsync();

        // A correction can leave the first award in place after its group is gone.
        await first.Locator("[data-lwc-share]").PressAsync("Enter");
        await Assertions.Expect(page.Locator(".lwc-share")).ToBeVisibleAsync();
        await page.EvaluateAsync("""
            async events => {
                window.getSharedEvents = async () => JSON.parse(events).slice(0, 1);
                await window.loadEventsTable(Infinity, false, null, true, {live:true});
            }
            """, events);
        await Assertions.Expect(first.Locator(".event-permalink")).ToHaveAttributeAsync("href", "/events?event=first");
        await Assertions.Expect(page.Locator("#linked-highlight")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".lwc-share")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task GroupBadge_ShortLandscapeFitsTheExplanationBesideItsBadge()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 712, Height = 340 }, ReducedMotion = ReducedMotion.Reduce
        });
        const string events = """
            [
              {"Id":"first","Type":5,"Text":"slug[timeline-a] badge[Chronological age – oldest] place[1]","OccurredAt":"2026-10-15T12:00:00Z"},
              {"Id":"second","Type":5,"Text":"slug[timeline-a] badge[Best domain – kidney] place[1]","OccurredAt":"2026-10-15T12:00:00Z"}
            ]
            """;
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new() { ContentType = "application/json", Body = events }));
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new() { ContentType = "application/json", Body = Athletes }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/events?badges=first");
        // The record badge beside it leads to its board; this one explains itself.
        var badge = page.Locator("tr.main-row.is-linked .badge-explained").First;
        await Assertions.Expect(badge).ToBeVisibleAsync();
        await badge.EvaluateAsync("el => el.scrollIntoView({ block: 'center', behavior: 'instant' })");
        await badge.PressAsync("Enter");
        var tip = page.Locator(".badge-tip.is-card");
        await Assertions.Expect(tip).ToContainTextAsync("Kidney Overlord");
        Assert.True(await tip.EvaluateAsync<bool>("""
            el => {
                const text = el.querySelector('.badge-tip-content'), box = el.getBoundingClientRect();
                return box.top >= 0 && box.bottom <= innerHeight && box.left >= 0 && box.right <= innerWidth
                    && text.scrollHeight <= text.clientHeight && text.scrollWidth <= text.clientWidth;
            }
            """));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(badge).ToBeFocusedAsync();
    }
}
