using Microsoft.Playwright;
using System.Text.RegularExpressions;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class AthleteReturnNavigationBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string FilteredPath = "/leaderboard?search=michael";
    private const string Michael = "michael-lustgarten";

    [Fact]
    public async Task ReadOnlyDocumentMethods_AllowSearchOpeningAProfileAndReturningToTheResults()
    {
        await using var context = await CreateContextAsync();
        await context.AddInitScriptAsync("""
            for (const name of ['createElement', 'getElementById']) {
                Object.defineProperty(document, name, { value: document[name], writable: false, configurable: false });
            }
            """);
        var page = await context.NewPageAsync();
        await NavigateToDocumentAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");

        var search = page.Locator("#athleteSearch");
        var matches = page.Locator(".leaderboard tbody .athlete-name:visible");
        await search.FillAsync("lustgarten");
        await Assertions.Expect(matches).ToHaveCountAsync(1);
        await OpenMichaelAsync(page);
        await page.GoBackAsync();

        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await Assertions.Expect(search).ToHaveValueAsync("lustgarten");
        await Assertions.Expect(matches).ToHaveCountAsync(1);
        await Assertions.Expect(matches).ToContainTextAsync("Michael Lustgarten");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task Close_ConsumesTheProfileVisitAndKeepsFilteredResults(int width)
    {
        await using var context = await CreateContextAsync(width);
        var page = await OpenLeaderboardAsync(context);
        var links = page.Locator(".leaderboard tbody a.athlete-name:visible");
        const string readPaths = "links => links.map(link => link.getAttribute('href'))";
        var filteredPaths = await links.EvaluateAllAsync<string[]>(readPaths);
        await OpenMichaelAsync(page);
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal(FilteredPath, new Uri(page.Url).PathAndQuery);
        await Assertions.Expect(page.Locator("#athleteSearch")).ToHaveValueAsync("michael");
        Assert.Equal(filteredPaths, await links.EvaluateAllAsync<string[]>(readPaths));

        await page.GoBackAsync();
        Assert.Equal("/about", new Uri(page.Url).AbsolutePath);
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(1280, true)]
    public async Task BackAfterReloadingAProfile_RestoresItsLeaderboardAndFocusedAthlete(int width, bool grouped)
    {
        await using var context = await CreateContextAsync(width);
        var page = await context.NewPageAsync();
        var path = grouped ? "/leaderboard?group=flags&search=sweden" : "/league/millennials?sort=age";
        await NavigateToDocumentAsync(page, path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        if (grouped) await page.Locator("#flagLeaderboard .flag-team summary").First.ClickAsync();
        var links = page.Locator(grouped ? ".flag-athlete-link:visible" : ".leaderboard tbody .athlete-name:visible");
        const string readPaths = "links => links.map(link => link.getAttribute('href'))";
        var results = await links.EvaluateAllAsync<string[]>(readPaths);
        var index = grouped ? 0 : 12;
        await links.Nth(index).ClickAsync();
        await WaitForProfileAsync(page, results[index].Split('/').Last());
        await page.Locator(".modal-content > .athlete-steps [data-step=next]").ClickAsync();
        var next = results[index + 1].Split('/').Last();
        await WaitForProfileAsync(page, next);
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForProfileAsync(page, next);
        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("main[data-leaderboard-page=full]")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        Assert.Equal(results, await links.EvaluateAllAsync<string[]>(readPaths));
        var returned = links.Nth(grouped ? index : index + 1);
        await Assertions.Expect(returned).ToBeFocusedAsync();
        await page.WaitForLoadStateAsync(LoadState.Load);
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        await Assertions.Expect(returned).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData("/about")]
    [InlineData("/events")]
    public async Task BackAfterReloadingAProfile_RestoresTheCallingArticleAndItsLink(string path)
    {
        await using var context = await CreateContextAsync();
        TaskCompletionSource? feed = null;
        if (path == "/events")
        {
            await context.RouteAsync("**/api/events", async route =>
            {
                if (feed is not null) await feed.Task;
                await route.FulfillAsync(new()
                {
                    ContentType = "application/json",
                    Body = """[{"Id":"article-return","Type":1,"Text":"slug[michael_lustgarten]","OccurredAt":"2026-07-25T08:00:00Z","Relevance":10}]"""
                });
            });
        }
        var page = await context.NewPageAsync();
        await NavigateToDocumentAsync(page, path);
        var container = path == "/events" ? "#eventsTable tbody" : "main.documentation-page";
        var link = page.Locator($"{container} a[href='/athlete/{Michael}']").First;
        await link.EvaluateAsync("el => el.scrollIntoView({ block: 'center', behavior: 'instant' })");
        await link.FocusAsync();
        var offset = await page.EvaluateAsync<double>("scrollY");
        if (path == "/about") Assert.True(offset > 0);
        await link.ClickAsync();
        await WaitForProfileAsync(page, Michael);
        Assert.Equal(offset, await page.EvaluateAsync<double>("document.body.scrollTop"), 1);
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForProfileAsync(page, Michael);
        if (path == "/events") feed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await page.GoBackAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            if (feed is not null)
                await Assertions.Expect(page.Locator("main.event-board-page #events-root")).ToHaveAttributeAsync("aria-busy", "true");
        }
        finally { feed?.TrySetResult(); }
        await Assertions.Expect(link).ToBeFocusedAsync();
        Assert.Equal(offset, await page.EvaluateAsync<double>("scrollY"), 1);
        await page.GoForwardAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForProfileAsync(page, Michael);
        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(link).ToBeFocusedAsync();
        Assert.Equal(path, new Uri(page.Url).AbsolutePath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Close_RestoresKeyboardFocusAfterOpeningOrReturningForward(bool returnForward)
    {
        await using var context = await CreateContextAsync();
        var page = await OpenLeaderboardAsync(context);
        var trigger = MichaelLink(page);
        await trigger.FocusAsync();
        await trigger.PressAsync("Enter");
        await WaitForProfileAsync(page, Michael);
        if (returnForward)
        {
            await page.GoBackAsync();
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
            await page.GoForwardAsync();
            await WaitForProfileAsync(page, Michael);
        }
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await Assertions.Expect(trigger).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(390, "name", false)]
    [InlineData(1280, "name", true)]
    [InlineData(390, "portrait", true)]
    [InlineData(1280, "portrait", false)]
    [InlineData(390, "row", false)]
    [InlineData(1280, "row", true)]
    public async Task Close_RestoresThePointerOpener(int width, string source, bool stickyClose)
    {
        await using var context = await CreateContextAsync(width);
        var page = await OpenLeaderboardAsync(context);
        var name = MichaelLink(page);
        var row = name.Locator("xpath=ancestor::tr");
        var opener = source == "portrait" ? row.Locator(".athlete-profile-link") : name;
        // The row's name link covers its rank cell; the press lands on that link.
        if (source == "row")
            await row.Locator("td").First.ClickAsync(new() { Force = true });
        else if (source == "portrait")
            await row.Locator(".portrait").ClickAsync();
        else
            await opener.ClickAsync();
        await WaitForProfileAsync(page, Michael);
        if (stickyClose)
        {
            await page.Locator("#detailsModal .modal-content").EvaluateAsync("element => element.scrollTop = element.scrollHeight");
            await page.Locator("#stickyCloseBtn").ClickAsync();
        }
        else
        {
            await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        }
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await Assertions.Expect(opener).ToBeFocusedAsync();
        Assert.Equal(FilteredPath, new Uri(page.Url).PathAndQuery);
    }

    [Theory]
    [InlineData("/athlete/michael-lustgarten?source=return-test#profile", "/?source=return-test#profile")]
    [InlineData("/athlete/michael-lustgarten", "/")]
    [InlineData("/?athlete=michael-lustgarten&source=return-test#profile", "/?source=return-test#profile")]
    public async Task DirectProfile_ClosePreservesOtherUrlPartsWithoutAddingAVisit(string path, string expectedReturn)
    {
        await using var context = await CreateContextAsync();
        var page = await context.NewPageAsync();
        await NavigateToDocumentAsync(page, "/about");
        var previousLength = await page.EvaluateAsync<int>("history.length");
        await NavigateToDocumentAsync(page, path);
        await WaitForProfileAsync(page, Michael);
        Assert.Equal(previousLength + 1, await page.EvaluateAsync<int>("history.length"));
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        var returned = new Uri(page.Url);
        Assert.Equal(expectedReturn, returned.PathAndQuery + returned.Fragment);
        await page.GoBackAsync();
        Assert.Equal("/about", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task BackTwice_DoesNotHaveItsAnchorOverwrittenByTheCloseAnimation()
    {
        await using var context = await CreateContextAsync();
        var page = await OpenLeaderboardAsync(context);
        await page.EvaluateAsync("location.hash='rank-1'");
        await page.EvaluateAsync("location.hash='rank-2'");
        await OpenMichaelAsync(page);
        await page.EvaluateAsync("""
            () => new Promise(resolve => {
                window.addEventListener('popstate', () => {
                    window.addEventListener('popstate', resolve, {once:true});
                    history.back();
                }, {once:true});
                history.back();
            })
            """);
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal("#rank-1", new Uri(page.Url).Fragment);
    }

    [Fact]
    public async Task ProfileVisits_BackRestoresThePreviousAthleteAndCloseReturnsToTheList()
    {
        await using var context = await CreateContextAsync();
        var page = await OpenLeaderboardAsync(context);
        await OpenMichaelAsync(page);
        await page.EvaluateAsync("window.openAthleteModalBySlug('christopher-yamba',{suppressGuessMyAge:true})");
        await WaitForProfileAsync(page, "christopher-yamba");
        await page.GoBackAsync();
        await WaitForProfileAsync(page, Michael);
        await page.GoForwardAsync();
        await WaitForProfileAsync(page, "christopher-yamba");
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal(FilteredPath, new Uri(page.Url).PathAndQuery);
        await page.GoBackAsync();
        Assert.Equal("/about", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task BackToProof_RestoresItsAthleteAfterVisitingAnotherProfile()
    {
        await using var context = await CreateContextAsync();
        var page = await OpenLeaderboardAsync(context);
        await OpenMichaelAsync(page);
        await page.Locator("#proofsGallery .proof-item img").First.ClickAsync();
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("aria-hidden", "false");
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("data-image-state", "ready");
        var proofSource = await page.Locator(".lwc-viewer .lwc-viewer-stage img").GetAttributeAsync("src");
        Assert.False(string.IsNullOrWhiteSpace(proofSource));

        await page.EvaluateAsync("window.openAthleteModalBySlug('christopher-yamba',{suppressGuessMyAge:true})");
        await WaitForProfileAsync(page, "christopher-yamba");
        await page.GoBackAsync();
        await WaitForProfileAsync(page, Michael);
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("aria-hidden", "false");
        await Assertions.Expect(page.Locator(".lwc-viewer .lwc-viewer-stage img")).ToHaveAttributeAsync("src", proofSource!);
        await page.Locator(".lwc-viewer .lwc-viewer-close").ClickAsync();
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("aria-hidden", "true");
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal(FilteredPath, new Uri(page.Url).PathAndQuery);
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(1280, true)]
    public async Task ReloadingAProof_RestoresTheSelectedImageAndItsBackPath(int width, bool direct)
    {
        await using var context = await CreateContextAsync(width);
        var page = direct ? await context.NewPageAsync() : await OpenLeaderboardAsync(context);
        if (direct)
        {
            await NavigateToDocumentAsync(page, $"/athlete/{Michael}");
            await WaitForProfileAsync(page, Michael);
        }
        else
        {
            await OpenMichaelAsync(page);
        }

        await page.GetByRole(AriaRole.Button, new() { Name = "Enlarge proof image 1", Exact = true }).ClickAsync();
        var viewer = page.Locator(".lwc-viewer[open]");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        await viewer.GetByRole(AriaRole.Button, new() { Name = "Next image" }).ClickAsync();
        await Assertions.Expect(viewer).ToHaveAttributeAsync("aria-label", new Regex("^Proof 2 of "));
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
        var image = viewer.Locator(".lwc-viewer-stage img");
        var selectedImage = await image.GetAttributeAsync("src");
        Assert.False(string.IsNullOrWhiteSpace(selectedImage));

        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForProfileAsync(page, Michael);
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
        await Assertions.Expect(image).ToHaveAttributeAsync("src", selectedImage!);
        await Assertions.Expect(viewer.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })).ToBeFocusedAsync();

        await page.GoBackAsync();
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        await WaitForProfileAsync(page, Michael);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Enlarge proof image 2", Exact = true })).ToBeFocusedAsync();
        await page.GoForwardAsync();
        await Assertions.Expect(image).ToHaveAttributeAsync("src", selectedImage!);
        await page.GoBackAsync();
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        if (!direct)
        {
            await page.GoBackAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(MichaelLink(page)).ToBeFocusedAsync();
            Assert.Equal(FilteredPath, new Uri(page.Url).PathAndQuery);
        }
    }

    [Fact]
    public async Task ProofAndProfileClose_EachReturnToTheirOwningView()
    {
        await using var context = await CreateContextAsync();
        var page = await OpenLeaderboardAsync(context);
        await OpenMichaelAsync(page);
        var proof = page.Locator("#proofsGallery .proof-item img").First;
        await proof.ClickAsync();
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("aria-hidden", "false");
        await page.Locator(".lwc-viewer .lwc-viewer-close").ClickAsync();
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("aria-hidden", "true");
        await WaitForProfileAsync(page, Michael);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal(FilteredPath, new Uri(page.Url).PathAndQuery);
        await page.GoBackAsync();
        Assert.Equal("/about", new Uri(page.Url).AbsolutePath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Navigation_ReadinessDoesNotWaitForTheHeaderImage(bool directProfile)
    {
        await using var context = await CreateContextAsync();
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/assets/favicon-128x128.png*", async route =>
        {
            if (new Uri(route.Request.Frame.Url).AbsolutePath != "/about")
            {
                requested.TrySetResult();
                await release.Task;
            }
            await route.ContinueAsync();
        });

        try
        {
            IPage page;
            if (directProfile)
            {
                page = await context.NewPageAsync();
                await NavigateToDocumentAsync(page, "/about");
                await NavigateToDocumentAsync(page, $"/athlete/{Michael}");
                await WaitForProfileAsync(page, Michael);
            }
            else
            {
                page = await OpenLeaderboardAsync(context);
                await OpenMichaelAsync(page);
            }

            await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(release.Task.IsCompleted);
            Assert.Equal("interactive", await page.EvaluateAsync<string>("document.readyState"));
            await page.Locator("#closeAthleteDetailsModal").ClickAsync();
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
            Assert.Equal(directProfile ? "/" : FilteredPath, new Uri(page.Url).PathAndQuery);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    private async Task<IBrowserContext> CreateContextAsync(int width = 390)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce, Locale = "en-US"
        });
        context.SetDefaultTimeout(10000);
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        return context;
    }

    private static async Task<IPage> OpenLeaderboardAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await NavigateToDocumentAsync(page, "/about");
        await NavigateToDocumentAsync(page, FilteredPath);
        await page.WaitForFunctionAsync("() => document.getElementById('leaderboardStatus')?.textContent === 'Leaderboard loaded.'");
        await Assertions.Expect(MichaelLink(page)).ToBeVisibleAsync();
        return page;
    }

    private static Task<IResponse?> NavigateToDocumentAsync(IPage page, string path)
        => page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });

    private static ILocator MichaelLink(IPage page)
        => page.Locator($".leaderboard tbody a.athlete-name[href='/athlete/{Michael}']");

    private static async Task OpenMichaelAsync(IPage page)
    {
        await MichaelLink(page).ClickAsync();
        await WaitForProfileAsync(page, Michael);
    }

    private static Task WaitForProfileAsync(IPage page, string slug) => page.WaitForFunctionAsync("""
        slug => {
            const modal=document.getElementById('detailsModal'), content=modal?.querySelector('.modal-content');
            return modal?.style.display==='block' && !modal.classList.contains('fade-out')
                && content?.dataset.athleteSlug===slug && !content.classList.contains('is-loading')
                && !content.classList.contains('has-load-error');
        }
        """, slug);
}
