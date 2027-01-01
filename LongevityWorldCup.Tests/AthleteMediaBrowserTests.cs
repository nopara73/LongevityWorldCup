using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class AthleteMediaBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    private async Task<IBrowserContext> ContextAsync(int width)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            HasTouch = width < 600,
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true')");
        return context;
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task ViewingNewStoriesKeepsTheWholeCollectionAccessible(int width)
    {
        await using var context = await ContextAsync(width);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/martin-helstab");
        var badge = page.Locator("#athlete-profile .am-badge");
        await Assertions.Expect(badge).ToBeVisibleAsync();
        var total = await badge.InnerTextAsync();
        if (width < 600) await badge.TapAsync();
        else await badge.ClickAsync();
        var list = page.Locator(".am-items button");
        await Assertions.Expect(page.Locator(".am-shelf h2")).ToHaveTextAsync("Martin Helstáb");
        Assert.True(await page.Locator(".am-dialog[open]").EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight"));
        var count = await list.CountAsync();
        Assert.True(count > 2);
        Assert.Equal($"{count} stories", total);
        await Assertions.Expect(page.Locator(".am-ring .am-unread")).ToHaveCountAsync(2);
        await list.First.ClickAsync();
        await Assertions.Expect(page.Locator(".am-ring .am-unread")).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(list.First.Locator(".am-art")).ToHaveCSSAsync("filter", "grayscale(1) brightness(0.73)");
        await Assertions.Expect(list.First.Locator(".am-viewed")).ToBeVisibleAsync();
        await Assertions.Expect(list.Nth(1).Locator(".am-viewed")).ToHaveCountAsync(0);
        await list.First.ClickAsync();
        await Assertions.Expect(page.Locator(".am-detail .am-action")).ToHaveAttributeAsync("target", "_blank");
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(page.Locator(".am-detail .am-position")).ToHaveTextAsync($"2 / {count}");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".am-shelf .am-top p")).ToHaveTextAsync($"2 of {count} viewed");
        await Assertions.Expect(page.Locator(".am-items [data-viewed]")).ToHaveCountAsync(2);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".am-caught .am-badge")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".am-unread")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".am-track")).ToHaveCSSAsync("stroke", "rgb(134, 147, 156)");
        await page.ReloadAsync();
        await page.Locator(".am-caught .am-badge").ClickAsync();
        await Assertions.Expect(list).ToHaveCountAsync(count);
        await page.Locator(".am-shelf [data-filter=listen]").ClickAsync();
        await list.First.ClickAsync();
        await Assertions.Expect(page.Locator(".am-detail .am-type")).ToHaveTextAsync("audio");
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".am-shelf [data-filter=listen]")).ToHaveAttributeAsync("aria-pressed", "true");

        var all = page.Locator(".am-shelf [data-filter=all]");
        await all.ClickAsync();
        // Forward reopens just the audio story after site data is cleared, even on a larger shelf.
        await page.EvaluateAsync("localStorage.clear()");
        await page.GoForwardAsync();
        await Assertions.Expect(page.Locator(".am-detail .am-type")).ToHaveTextAsync("audio");
        await page.GoBackAsync();
        await Assertions.Expect(all).ToBeVisibleAsync();
        await Assertions.Expect(all).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.Locator(".am-items [data-viewed]")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task ANewPublicationRelightsTheRingWithoutMarkingTheExistingStoryNew()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        var titles = new[] { "First" };
        await page.RouteAsync("**/assets/athlete-media.json*", route => route.FulfillAsync(new()
        {
            Json = titles.Select(title => new
            {
                id = title.ToLowerInvariant(),
                title,
                source = "Test",
                format = "article",
                kind = "read",
                credits = new { martin_helstab = "by" },
                // Changing the original link must not make the story new again.
                url = $"https://example.org/edition-{titles.Length}/{title}"
            }).ToArray()
        }));

        await page.GotoAsync("/athlete/martin-helstab");
        await page.Locator(".am-badge").TapAsync();
        await Assertions.Expect(page.Locator(".am-detail h2")).ToHaveTextAsync("First");
        await Assertions.Expect(page.Locator(".am-detail [data-move]")).ToHaveCountAsync(0);
        await page.Locator(".am-detail [data-close]").TapAsync();
        await Assertions.Expect(page.Locator(".am-dialog")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".am-caught .am-badge")).ToBeVisibleAsync();

        titles = ["First", "Second"];
        await page.ReloadAsync();
        await page.Locator(".am-badge").TapAsync();
        await Assertions.Expect(page.Locator(".am-shelf .am-top p")).ToHaveTextAsync("1 of 2 viewed · 1 new");
        await Assertions.Expect(page.Locator(".am-items button").First).ToContainTextAsync("Second");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedPanelReturnsFromGuestToTheOriginalCollection(bool closeProfile)
    {
        await using var context = await ContextAsync(1100);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/dave-pascoe");
        await page.Locator(".am-badge").ClickAsync();
        await page.Locator(".am-items button").Filter(new() { HasText = "Four sleep trackers" }).ClickAsync();
        var storyUrl = page.Url;
        var guest = page.Locator(".am-credits a[href='/athlete/siim-land']");
        await guest.ClickAsync();
        await Assertions.Expect(page.Locator("#athleteName")).ToContainTextAsync("Siim Land");
        await Assertions.Expect(page.Locator("#detailsModal .am-badge")).ToBeVisibleAsync();
        // A cached history traversal restores the dialog without another load event.
        if (closeProfile) await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        else await page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit });
        await Assertions.Expect(page).ToHaveURLAsync(storyUrl);
        await Assertions.Expect(page.Locator(".am-detail h2")).ToContainTextAsync("Four sleep trackers");
        await Assertions.Expect(guest).ToBeFocusedAsync();
        await Assertions.Expect(guest).ToBeInViewportAsync();
        await page.Locator(".am-detail [data-close]").ClickAsync();
        await Assertions.Expect(page.Locator(".am-items button").Filter(new() { HasText = "Inside Dave Pascoe" })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".am-items button").Filter(new() { HasText = "basement herb garden" })).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".am-items button").Filter(new() { HasText = "Four sleep trackers" })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".am-ring")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task CollectionProfileClosesBackToItsLinkEvenWhenTheDirectoryFails()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/stories#athlete/martin-helstab");
        var link = page.Locator("#am-selection a[href='/athlete/martin-helstab']");
        await Assertions.Expect(link).ToBeVisibleAsync();
        await page.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new() { Status = 503 }));
        await link.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#retryAthleteLoad")).ToBeVisibleAsync();
        await page.UnrouteAsync("**/api/data/athletes");
        await page.Locator("#closeAthleteDetailsModal").TapAsync();
        await Assertions.Expect(link).ToBeFocusedAsync();
        await Assertions.Expect(link).ToBeInViewportAsync();
        Assert.True(await link.EvaluateAsync<bool>("""
            a => {
                const box = a.getBoundingClientRect();
                const heading = a.previousElementSibling.getBoundingClientRect();
                return box.height >= 38 && box.top - heading.bottom >= 5;
            }
            """));
    }

    [Fact]
    public async Task ShortStoryKeepsTheCreditInViewAtDoublePhoneZoom()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(195, 422);
        await page.GotoAsync("/stories");
        await page.Locator(".am-search input").FillAsync("How Martin trains");
        await page.Locator(".am-card").Filter(new() { HasText = "How Martin trains" }).First.PressAsync("Enter");
        var credit = page.Locator(".am-credits a");
        await Assertions.Expect(credit).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.True(await page.Locator(".am-reader").EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight && e.scrollWidth <= e.clientWidth"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoryCopy_AnOlderTimerOrCompletionCannotRemoveTheSelectedLink(bool firstCopyFinished)
    {
        await using var context = await ContextAsync(390);
        await context.AddInitScriptAsync("""
            let copies = 0;
            Object.defineProperty(navigator, 'clipboard', {value: {writeText: async () => {
                if (++copies > 1) throw new Error('Clipboard denied');
                if (window.delayCopy) await new Promise(resolve => window.finishCopy = resolve);
            }}});
            """);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/stories");
        await page.Locator(".am-search input").FillAsync("Inside Max");
        await page.Locator(".am-card").Filter(new() { HasText = "Inside Max’s protocol" }).ClickAsync();
        var copy = page.Locator(".am-detail [data-copy]");
        await copy.WaitForAsync();
        await page.EvaluateAsync("delay => window.delayCopy = delay", !firstCopyFinished);
        await copy.ClickAsync();
        if (firstCopyFinished)
            await Assertions.Expect(page.Locator(".am-feedback")).ToHaveTextAsync("Link copied");
        await copy.ClickAsync();
        var manual = page.Locator(".am-feedback input");
        await Assertions.Expect(manual).ToBeFocusedAsync();
        if (firstCopyFinished) await page.Clock.RunForAsync(1900);
        else await page.EvaluateAsync("() => window.finishCopy()");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(manual).ToBeFocusedAsync();
        Assert.True(await manual.EvaluateAsync<bool>("e => e.selectionStart === 0 && e.selectionEnd === e.value.length"));
        Assert.Equal("https://www.youtube.com/watch?v=P0H3XvBUte0", await manual.InputValueAsync());
        await manual.PressAsync("ArrowRight");
        await Assertions.Expect(manual).ToBeFocusedAsync();
        Assert.True(await manual.EvaluateAsync<bool>("e => e.selectionStart === e.value.length"));
    }

    [Fact]
    public async Task SharedExcerptLinksGoStraightToTheOriginalPublication()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        await page.RouteAsync("https://www.youtube.com/watch*", route => route.FulfillAsync(new() { Body = "Video" }));
        await page.GotoAsync("/stories#story/what-max-noticed-about-his-sleep");
        await Assertions.Expect(page).ToHaveURLAsync("https://www.youtube.com/watch?v=P0H3XvBUte0");
        await page.GotoAsync("/stories#story/where-zdenek-shares-his-protocol");
        await Assertions.Expect(page).ToHaveURLAsync("https://www.youtube.com/watch?v=LuHSmLFjWHU");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task DirectoryLinksToCollectionsAndIndividualStories(int width)
    {
        await using var context = await ContextAsync(width);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/stories");
        await page.Locator("#am-directory").ClickAsync();
        var search = page.Locator(".am-search input");
        await search.FillAsync("helstab");
        await page.Locator("#am-results a[href='#athlete/martin-helstab']").ClickAsync();
        await Assertions.Expect(page.Locator("#am-selection")).ToContainTextAsync("Martin Helstáb");
        var card = page.Locator(".am-card").First;
        var title = await card.Locator("strong").InnerTextAsync();
        await card.ClickAsync();
        await Assertions.Expect(page.Locator(".am-detail h2")).ToHaveTextAsync(title);
        Assert.Contains("/stories#story/", page.Url);
        var shared = await context.NewPageAsync();
        var source = await page.Locator(".am-detail .am-action").GetAttributeAsync("href");
        await shared.RouteAsync(source!, route => route.FulfillAsync(new() { Body = "Publication" }));
        await shared.GotoAsync(page.Url);
        await Assertions.Expect(shared).ToHaveURLAsync(source!);
        await page.Locator(".am-detail [data-close]").ClickAsync();
        await Assertions.Expect(card.Locator(".am-viewed")).ToBeVisibleAsync();
        await page.Locator("#am-selection .am-circle").ClickAsync();
        await Assertions.Expect(search).ToHaveValueAsync("helstab");
        await Assertions.Expect(page.Locator("#am-results a")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task ReloadKeepsTheLinkedStoryEvenWhenItsNewTitleNoLongerMatchesTheSearch()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        var title = "Original";
        await page.RouteAsync("**/assets/athlete-media.json*", route => route.FulfillAsync(new()
        {
            Json = new[]
            {
                new
                {
                    id = "report", title, source = "Test", format = "article", kind = "read",
                    credits = new { martin_helstab = "by" }, url = "https://example.org/report"
                }
            }
        }));

        await page.GotoAsync("/stories");
        var search = page.Locator(".am-search input");
        var heading = page.Locator(".am-detail h2");
        await search.FillAsync("Original");
        await page.Locator(".am-card").TapAsync();
        await Assertions.Expect(heading).ToHaveTextAsync("Original");

        title = "Revised";
        await page.ReloadAsync();
        await Assertions.Expect(heading).ToHaveTextAsync("Revised");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(heading).ToHaveCountAsync(0);
        await Assertions.Expect(search).ToHaveValueAsync("Original");
        await page.GoForwardAsync();
        await Assertions.Expect(heading).ToHaveTextAsync("Revised");
    }

    [Fact]
    public async Task ShortVideo_LeavesTheGuestAndBothWatchLinksInView()
    {
        await using var context = await ContextAsync(320);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/stories");
        await page.Locator(".am-search input").FillAsync("The teacher who walks everywhere");
        await page.Locator(".am-card").First.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".am-full")).ToBeVisibleAsync();
        await page.Locator(".am-detail [data-close]").PressAsync("Tab");
        await Assertions.Expect(page.Locator(".am-credits a")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".am-detail .am-action")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".am-full")).ToBeFocusedAsync();
        foreach (var (width, height) in new[] { (320, 568), (844, 345), (844, 320) })
        {
            await page.SetViewportSizeAsync(width, height);
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            var reader = page.Locator(width == 320 ? ".am-reader" : ".am-copy");
            Assert.True(await reader.EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight && e.scrollWidth <= e.clientWidth"));
            await Assertions.Expect(page.Locator(".am-credits a")).ToBeInViewportAsync(new() { Ratio = 0.99f });
            await Assertions.Expect(page.Locator(".am-detail .am-action")).ToBeInViewportAsync(new() { Ratio = 0.99f });
            await Assertions.Expect(page.Locator(".am-full")).ToBeInViewportAsync(new() { Ratio = 0.99f });
        }
    }

    [Fact]
    public async Task Watch_RotationKeepsTheReaderScrollableAndReturnsToTheOriginalCard()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        // Keep the long description one step beyond the opener as real standings change.
        await page.RouteAsync("**/assets/athlete-media.json*", route => route.FulfillAsync(new()
        {
            Json = Enumerable.Range(1, 12).Select(i => new
            {
                id = $"video-{i}", title = $"Video {i}", source = "Test", format = "video", kind = "watch",
                credits = new { martin_helstab = "with" }, url = $"https://example.org/video/{i}",
                summary = i == 11 ? string.Concat(Enumerable.Repeat("Martin describes his training week. ", 10)) : ""
            }).ToArray()
        }));
        await page.GotoAsync("/stories");
        await page.Locator("#am-filters [data-filter=watch]").ClickAsync();
        var card = page.Locator("#am-results .am-card").Nth(9);
        await card.PressAsync("Enter");
        var detail = page.Locator(".am-detail");
        await Assertions.Expect(detail.Locator("[data-close]")).ToBeFocusedAsync();
        // Switch to a longer description. Escape still belongs to the original card.
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(detail.Locator("h2")).ToHaveTextAsync("Video 11");
        await page.SetViewportSizeAsync(844, 280);
        var watch = detail.Locator(".am-action");
        await watch.FocusAsync();
        await page.Keyboard.PressAsync("PageDown");
        await Assertions.Expect(detail.Locator(".am-copy")).Not.ToHaveJSPropertyAsync("scrollTop", 0);
        await Assertions.Expect(watch).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(844, 390);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(card).ToBeFocusedAsync();
        await Assertions.Expect(card).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    [Fact]
    public async Task ForwardReopensTheStoryAfterChangingTheSearchOnThePreviousPage()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/stories");
        var search = page.Locator(".am-search input");
        await search.FillAsync("Helstab");
        var first = page.Locator(".am-card").First;
        var title = await first.Locator("strong").InnerTextAsync();
        await first.ClickAsync();
        var heading = page.Locator(".am-detail h2");
        await Assertions.Expect(heading).ToHaveTextAsync(title);
        await page.GoBackAsync();
        await Assertions.Expect(heading).ToHaveCountAsync(0);
        await search.FillAsync("Dave Pascoe");
        var other = await first.Locator("strong").InnerTextAsync();
        Assert.NotEqual(title, other);

        await page.GoForwardAsync();
        await Assertions.Expect(heading).ToHaveTextAsync(title);
        await Assertions.Expect(search).ToHaveValueAsync("Helstab");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(heading).ToHaveCountAsync(0);
        await Assertions.Expect(search).ToHaveValueAsync("Dave Pascoe");
        await Assertions.Expect(first.Locator("strong")).ToHaveTextAsync(other);
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task PodiumOpensProfilesWithoutASeparateStoryControl(int width)
    {
        await using var context = await ContextAsync(width);
        var page = await context.NewPageAsync();
        var html = await page.GotoAsync("/");
        Assert.DoesNotContain("podium-stories", await html!.TextAsync());
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator(".podium .podium-stories, .podium a[href^='/stories']")).ToHaveCountAsync(0);
        await page.Locator(".podium-item.first .athlete-name").First.ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal #athleteName")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task ClosingAnOlderStoryReturnsToItsFilteredRowAndPreservesNewPicks(int width)
    {
        await using var context = await ContextAsync(width);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/zhivko-gichev");
        await page.Locator(".am-badge").ClickAsync();
        var rows = page.Locator(".am-items button");
        var read = page.Locator(".am-shelf [data-filter=read]");
        await Assertions.Expect(rows.First).ToBeVisibleAsync();
        var total = await rows.CountAsync();
        await read.ClickAsync();
        var article = rows.Filter(new() { HasText = "Competing for Bulgaria" });
        await article.ClickAsync();
        var detail = page.Locator(".am-detail");
        await Assertions.Expect(detail.Locator("h2")).ToHaveTextAsync("Competing for Bulgaria");
        await detail.Locator("[data-close]").ClickAsync();

        await Assertions.Expect(article).ToBeFocusedAsync();
        await Assertions.Expect(article.Locator(".am-viewed")).ToBeVisibleAsync();
        await Assertions.Expect(read).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.Locator(".am-shelf .am-top p")).ToHaveTextAsync($"1 of {total} viewed · 2 new");
        await Assertions.Expect(page.Locator(".am-ring .am-unread")).ToHaveCountAsync(2);
        // A reload rebuilds both the filtered collection and the button it returns to.
        await page.ReloadAsync();
        await Assertions.Expect(read).ToHaveAttributeAsync("aria-pressed", "true");
        await page.Locator(".am-shelf [data-close]").ClickAsync();
        await Assertions.Expect(page.Locator(".am-ring")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".am-ring")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator(".am-dialog")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task CatalogIsTheOnlySourceForStoryCountsAndGuestUpgradeCredits()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/play");
        var errors = await page.EvaluateAsync<string[]>("""
            async () => {
                const stories = await (await fetch('/assets/athlete-media.json')).json();
                const roster = await (await fetch('/api/data/athletes')).json();
                const failed = [];
                for (const athlete of roster) {
                    const slug = athlete.AthleteSlug;
                    const entries = stories.filter(s => s.credits[slug]);
                    const credit = entries.find(s => s.proUpgradeFor?.includes(slug));
                    const price = window.proDiscounts.buildDiscountBreakdown(athlete);
                    const guest = price.components.find(c => c.kind === 'proUpgradeStory');
                    if ('PodcastLink' in athlete || athlete.Badges?.some(b => (b.Label ?? b.BadgeLabel) === 'Podcast')
                        || (athlete.StoryCount ?? 0) !== entries.length || (athlete.ProUpgradeStoryId ?? null) !== (credit?.id ?? null)
                        || (athlete.ProUpgradeStoryUrl ?? null) !== (credit?.url ?? null)
                        || (credit ? guest?.percent !== 100 || price.finalPriceUsd !== 0 : !!guest)) failed.push(slug);
                }
                return failed;
            }
            """);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task AnnouncementPriorityMatchesTheStoriesPageAcrossTheCatalog()
    {
        var (stories, placements) = App.Services.GetRequiredService<AthleteDataService>().GetMediaForAnnouncements();
        var day = stories.Max(s => s.Date)!.Value;
        var ranked = AthleteMediaStory.InStoryOrder(stories, placements, day).Select(s => s.Title).ToArray();

        await using var context = await ContextAsync(1280);
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        await page.GotoAsync("/stories");
        var titles = page.Locator(".am-card strong");
        await Assertions.Expect(titles.First).ToBeVisibleAsync();
        var more = page.Locator(".am-more");
        while (await more.IsVisibleAsync()) await more.ClickAsync();
        await Assertions.Expect(titles).ToHaveTextAsync(ranked);
    }

    [Fact]
    public async Task BrowseBalancesPublicationDateAndCurrentRankWhileRecentStaysChronological()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync("2026-12-29T12:00:00Z");
        await page.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            Json = new[]
            {
                new { AthleteSlug = "first", Name = "First", CurrentPlacement = 1 },
                new { AthleteSlug = "other", Name = "Other", CurrentPlacement = 100 }
            }
        }));
        static object Story(string title, string? date, object credits, bool featured = false) => new
        {
            id = title, title, date, credits, featured, source = "Test", format = "article", kind = "read",
            url = $"https://example.org/{title}"
        };
        await page.RouteAsync("**/assets/athlete-media.json*", route => route.FulfillAsync(new()
        {
            Json = new[]
            {
                Story("Undated", null, new { first = "by" }),
                Story("Repeat", "2026-12-25", new { first = "by" }),
                Story("Today", "2026-12-29", new { other = "with" }),
                Story("Shared", "2026-12-26", new { other = "by", first = "with" }),
                Story("Featured", "2026-12-28", new { first = "by" }, featured: true)
            }
        }));

        await page.GotoAsync("/stories");
        var titles = page.Locator(".am-card strong");
        await Assertions.Expect(page.Locator(".am-lead strong")).ToHaveTextAsync("Featured");
        await Assertions.Expect(page.Locator(".am-cover strong")).ToHaveTextAsync("Shared");
        await Assertions.Expect(page.Locator(".am-cover time")).ToHaveAttributeAsync("datetime", "2026-12-26");
        await Assertions.Expect(titles).ToHaveTextAsync(["Shared", "Today", "Repeat", "Undated", "Featured"]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Recent" }).ClickAsync();
        await Assertions.Expect(titles).ToHaveTextAsync(["Today", "Featured", "Shared", "Repeat"]);
        await page.GetByRole(AriaRole.Button, new() { Name = "More filters" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "By athletes" }).ClickAsync();
        await Assertions.Expect(titles).ToHaveTextAsync(["Featured", "Shared", "Repeat"]);
    }

    [Fact]
    public async Task BrowseFindsAuthoredWorkAndRecoversFromAnUnavailableCatalog()
    {
        await using var context = await ContextAsync(320);
        var page = await context.NewPageAsync();
        const string catalog = "**/assets/athlete-media.json*";
        var directoryRequests = 0;
        page.Request += (_, request) =>
        {
            if (new Uri(request.Url).AbsolutePath == "/api/data/athletes") Interlocked.Increment(ref directoryRequests);
        };
        await page.RouteAsync(catalog, r => r.FulfillAsync(new() { Status = 503 }));
        await page.GotoAsync("/stories");
        var retry = page.Locator("#am-status button");
        await Assertions.Expect(retry).ToBeVisibleAsync();
        await page.UnrouteAsync(catalog);
        // A successful response can still be missing the title needed to render a card.
        await page.RouteAsync(catalog, r => r.FulfillAsync(new()
        {
            Json = new[] { new { id = "incomplete", source = "Test", format = "article", kind = "read",
                credits = new { martin_helstab = "by" }, url = "https://example.org/report" } }
        }), new() { Times = 1 });
        await retry.PressAsync("Enter");
        await Assertions.Expect(retry).ToBeFocusedAsync();
        await retry.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".am-card").First).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#am-directory")).ToBeFocusedAsync();
        Assert.Equal(1, directoryRequests);
        await Assertions.Expect(page.Locator(".am-dialog")).ToHaveCountAsync(1);
        await page.Locator("#am-filters [data-refine]").ClickAsync();
        await page.Locator("#am-refine [data-filter=by]").ClickAsync();
        await page.Locator("#athlete-media input").FillAsync("Klaus Townsend");
        await page.Locator(".am-card").First.ClickAsync();
        await Assertions.Expect(page.Locator(".am-credits a[href='/athlete/klaus-townsend']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".am-credits").First).ToContainTextAsync("by");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".am-dialog")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#athlete-media input")).ToHaveValueAsync("Klaus Townsend");
        await page.Locator("#athlete-media [data-clear]").ClickAsync();
        await Assertions.Expect(page.Locator("#athlete-media input")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator(".am-lead")).ToBeVisibleAsync();
    }
}
