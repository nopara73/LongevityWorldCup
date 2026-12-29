using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

// When many athletes do the same thing on one day, the timeline tells it once.
public sealed partial class HighlightsTimelineBrowserTests
{
    private static string MakeCrowdAthletes(int count) => JsonSerializer.Serialize(Enumerable.Range(1, count).Select(i => new
    {
        Key = $"crowd-{i}",
        Name = $"Crowd Athlete {i}",
        CurrentPlacement = i + 10,
        ProfilePic = i % 3 == 0 ? null : "/assets/favicon-64x64.png"
    }));

    private static string MakeCrowdEvents(int count, bool repeat = false) => JsonSerializer.Serialize(
        Enumerable.Range(1, count).Select(i => new
        {
            Id = $"pro-{i}", Type = 9, Text = $"slug[crowd-{i}]",
            OccurredAt = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc).AddMinutes(-i), Relevance = 10
        }).Concat(Enumerable.Repeat(new
        {
            Id = "another", Type = 9, Text = "slug[crowd-1]",
            OccurredAt = new DateTime(2026, 11, 20, 11, 55, 30, DateTimeKind.Utc), Relevance = 10
        }, repeat ? 1 : 0)).Concat(Enumerable.Range(1, 3).Select(i => new
        {
            Id = $"joined-{i}", Type = 1, Text = $"slug[crowd-{i}]",
            OccurredAt = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc).AddMinutes(-i), Relevance = 10
        })));

    // Eight athletes went Pro on one day; three joined on another, too few to gather.
    private static readonly string CrowdAthletes = MakeCrowdAthletes(8);
    private static readonly string CrowdEvents = MakeCrowdEvents(8);

    [Theory]
    [InlineData(1440, 900, "light", 6, "+2")]
    [InlineData(390, 844, "dark", 4, "+4")]
    public async Task Crowds_TellASharedDayOnceAndOpenToEveryone(int width, int height, string scheme, int faces, string more)
    {
        await using var context = await OpenAsync(width, height, scheme, CrowdEvents, CrowdAthletes);
        var page = context.Pages[0];
        var crowd = page.Locator("tr.main-row.event-crowd-row");
        await crowd.WaitForAsync();

        var problems = await page.EvaluateAsync<string[]>(
            """
            ([faces, more]) => {
                const issues = [];
                const rows = [...document.querySelectorAll('#eventsTable tr.main-row')];
                const pro = rows.filter(row => row.dataset.eventTypeName === 'BecamePro');
                if (pro.length !== 1) issues.push(`${pro.length} rows tell that eight athletes went Pro`);
                if (rows.filter(row => row.dataset.eventTypeName === 'Joined' && !row.classList.contains('event-crowd-row')).length !== 3)
                    issues.push('three newcomers were gathered into a crowd');
                const row = pro[0];
                if (!row) return issues;
                if (row.querySelector('.event-crowd-what')?.textContent.trim() !== 'went Pro') issues.push('the crowd does not say what they did');
                const shown = [...row.querySelectorAll('.event-crowd > :not(.event-crowd-more, .visually-hidden)')]
                    .filter(face => face.getBoundingClientRect().width > 0);
                if (shown.length !== faces) issues.push(`${shown.length} faces are shown, not ${faces}`);
                if (shown[2]?.textContent.trim() !== 'CA') issues.push('the missing portrait does not show initials');
                for (let i = 1; i < shown.length; i++)
                    if (shown[i].getBoundingClientRect().left >= shown[i - 1].getBoundingClientRect().right) issues.push('the faces do not stand together');
                const chip = [...row.querySelectorAll('.event-crowd-more > span')].filter(span => span.getBoundingClientRect().width > 0);
                if (chip.length !== 1 || chip[0].textContent !== more) issues.push(`the rest are counted as ${chip.map(span => span.textContent)}`);
                const names = row.querySelector('.event-crowd .visually-hidden')?.textContent || '';
                for (let i = 1; i <= 8; i++) if (!names.includes(`Crowd Athlete ${i}`)) issues.push(`Crowd Athlete ${i} is not named for assistive technology`);
                const board = row.closest('.events-board').getBoundingClientRect();
                const disclosure = row.querySelector('.custom-event-expander').getBoundingClientRect();
                const copy = row.querySelector('.event-permalink').getBoundingClientRect();
                const overlaps = (a, b) => a.left < b.right - 1 && b.left < a.right - 1 && a.top < b.bottom - 1 && b.top < a.bottom - 1;
                for (const part of row.querySelectorAll('.event-crowd > *, .event-crowd-what')) {
                    const box = part.getBoundingClientRect();
                    if (!box.width || part.matches('.visually-hidden')) continue;
                    if (box.right > board.right + 1 || overlaps(box, disclosure) || overlaps(box, copy)) issues.push('the sentence runs into its controls');
                }
                if (overlaps(disclosure, copy) || disclosure.width < 44 || disclosure.height < 44) issues.push('the disclosure needs its own touch target');
                const panel = row.nextElementSibling?.querySelector('.custom-event-content');
                if (!panel?.inert) issues.push('the closed roster is reachable');
                return issues;
            }
            """, new object[] { faces, more });
        Assert.Empty(problems);

        var disclosure = crowd.Locator(".custom-event-expander");
        for (var i = 0; i < 3; i++)
        {
            await disclosure.ClickAsync();
            await Assertions.Expect(disclosure).ToHaveAttributeAsync("aria-expanded", "true");
            var members = page.Locator("tr.event-crowd-row + tr .event-crowd-member");
            await Assertions.Expect(members).ToHaveCountAsync(8);
            for (var n = 1; n <= 8; n++)
            {
                var name = members.Nth(n - 1).GetByRole(AriaRole.Link, new() { Name = $"Crowd Athlete {n}", Exact = true });
                await Assertions.Expect(name).ToBeVisibleAsync();
                Assert.EndsWith($"crowd-{n}", await name.GetAttributeAsync("href"));
            }
            await disclosure.ClickAsync();
            await Assertions.Expect(disclosure).ToHaveAttributeAsync("aria-expanded", "false");
            Assert.True(await page.Locator("tr.event-crowd-row + tr .custom-event-content").EvaluateAsync<bool>("panel => panel.inert"));
        }

        // The calendar still counts every highlight the day holds.
        Assert.EndsWith(" 8 highlights", await page.Locator(".event-pulse [data-day='2026-11-20']").GetAttributeAsync("title"));
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task Crowds_LeadALinkToOneAthleteToThemInTheRoster(int width, int height)
    {
        await using var context = await OpenAsync(width, height, "light", CrowdEvents, CrowdAthletes, "/events?event=pro-7");
        var page = context.Pages[0];
        var member = page.Locator("tr.event-crowd-row + tr .event-crowd-member[data-event-id='pro-7']");
        await Assertions.Expect(page.Locator("tr.event-crowd-row .custom-event-expander")).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(member).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(member.GetByRole(AriaRole.Link, new() { Name = "Crowd Athlete 7", Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Crowds_EarliestMemberLinkAndSeparateRepeatSurviveGrouping()
    {
        await using var context = await OpenAsync(390, 360, "light", MakeCrowdEvents(8, repeat: true), CrowdAthletes, "/events?event=pro-8");
        var page = context.Pages[0];
        var last = page.Locator(".event-crowd-member[data-event-id='pro-8']");
        await Assertions.Expect(last).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(page.Locator("tr.main-row[data-event-id='another'] .name-and-rank .event-athlete-link"))
            .ToHaveAttributeAsync("href", "/athlete/crowd-1");
        Assert.EndsWith(" 9 highlights", await page.Locator(".event-pulse [data-day='2026-11-20']").GetAttributeAsync("title"));
    }

    [Theory]
    [InlineData("/", false)]
    [InlineData("/events", false)]
    [InlineData("/events", true)]
    public async Task Crowds_TouchOpensLocallyAndEachMemberHasAClearTarget(string path, bool narrowLine)
    {
        const string longName = "CrowdAthleteWithAnUnusuallyLongUnbrokenName";
        await using var context = await OpenAsync(320, 640, "dark", MakeCrowdEvents(39), MakeCrowdAthletes(39).Replace("Crowd Athlete 8", longName), path);
        var page = context.Pages[0];
        await page.EvaluateAsync("document.documentElement.style.setProperty('font-size', '200%', 'important')");
        var row = page.Locator("tr.event-crowd-row");
        var button = row.Locator("button.custom-event-expander");
        var other = await page.Locator("tr.main-row:not(.event-crowd-row) a").First.ElementHandleAsync();
        Assert.Empty(await row.Locator(".event-crowd a[href]").AllAsync());
        // Leave less room for the pile, as with a wider count or a fallback font.
        if (narrowLine)
            await row.Locator(".event-crowd").EvaluateAsync("pile => pile.style.maxWidth = '108px'");
        var chip = row.Locator(".event-crowd-more > span:visible");
        await Assertions.Expect(chip).ToHaveTextAsync("+35");
        Assert.True(await chip.EvaluateAsync<bool>(
            """
            chip => chip.scrollWidth <= chip.clientWidth && chip.scrollHeight <= chip.clientHeight
                && chip.getBoundingClientRect().right <= chip.closest('tr').querySelector('button').getBoundingClientRect().left
            """));
        var first = row.Locator(".event-crowd-face").First;
        await first.ScrollIntoViewIfNeededAsync();
        // A skipped month can have layout boxes before its children receive taps.
        await page.WaitForFunctionAsync("""
            () => document.querySelector('tr.event-crowd-row .event-crowd-face')
                ?.checkVisibility({ contentVisibilityAuto: true })
            """);
        Assert.True(await first.EvaluateAsync<bool>("""
            face => {
                const r = face.getBoundingClientRect();
                return document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2) === face;
            }
            """), "Another portrait covers the first face.");
        await first.TapAsync();
        await Assertions.Expect(button).ToHaveAttributeAsync("aria-expanded", "true");
        var profile = page.GetByRole(AriaRole.Link, new() { Name = longName, Exact = true });
        await Assertions.Expect(profile).ToBeVisibleAsync();
        Assert.True(await profile.EvaluateAsync<bool>(
            """
            a => {
                const face = a.querySelector('.event-crowd-face').getBoundingClientRect();
                return a.offsetHeight >= 44 && a.offsetWidth >= 44 && a.scrollWidth <= a.clientWidth
                    && face.width >= 28 && face.width === face.height;
            }
            """));
        await chip.TapAsync();
        await Assertions.Expect(button).ToHaveAttributeAsync("aria-expanded", "false");
        Assert.True(await other!.EvaluateAsync<bool>("a => a.isConnected"));
    }
}
