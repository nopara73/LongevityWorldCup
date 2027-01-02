using Microsoft.Playwright;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    [Theory]
    [InlineData(390, false, "sleep")]
    [InlineData(390, true, "mindset")]
    [InlineData(1280, true, "sleep")]
    public async Task LastDueImperfectCheckIn_ShowsQuoteAfterAutomaticHomeSwitch(int width, bool retry, string bucket)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = width, Height = 844 },
            IsMobile = width == 390,
            HasTouch = width == 390
        });
        var state = JsonSerializer.SerializeToNode(BuildParticipantState())!.AsObject();
        var page = await OpenCheckInWorkspaceAsync(context, state, direct: true);
        var requests = new List<JsonObject>();
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route =>
        {
            requests.Add(JsonNode.Parse(route.Request.PostData!)!.AsObject());
            if (retry && requests.Count == 1)
            {
                await route.FulfillAsync(new() { Status = 429, ContentType = "application/json", Body = "{\"message\":\"Try again.\"}" });
                return;
            }

            var saved = SavedCheckIn("", 2);
            saved["sleep"] = 1;
            if (bucket == "mindset") saved["exercise"] = 1;
            state["eligibleDays"]![0]!["existing"] = saved;
            await FulfillJsonAsync(route, state.ToJsonString());
        });

        var form = page.Locator(".lmx-checkin-card");
        await FillHabitAnswersAsync(form);
        await AnswerHabitAsync(form, "sleep", "somewhat");
        if (bucket == "mindset") await AnswerHabitAsync(form, "exercise", "somewhat");
        await form.Locator("button[type='submit']").ClickAsync();
        if (retry)
        {
            await Assertions.Expect(form.Locator("[data-checkin-status]")).ToContainTextAsync("Not saved. Try again.");
            await Assertions.Expect(page.Locator("#lmxQuoteDialog")).ToBeHiddenAsync();
            await Assertions.Expect(form.Locator("[data-key='sleep'] input[value='1']")).ToBeCheckedAsync();
            await form.GetByRole(AriaRole.Button, new() { Name = "Retry", Exact = true }).ClickAsync();
        }

        var quote = page.Locator("#lmxQuoteDialog");
        await Assertions.Expect(quote).ToBeVisibleAsync();
        await Assertions.Expect(quote).ToHaveAttributeAsync("data-quote-bucket", bucket);
        await Assertions.Expect(quote.Locator("#lmxQuoteDialogMain > blockquote:first-child")).ToBeVisibleAsync();
        await Assertions.Expect(quote.Locator("#lmxQuoteDialogRank")).ToHaveTextAsync(
            new System.Text.RegularExpressions.Regex(@"^#([1-9]|10) (in|for) .+$"));
        Assert.False(string.IsNullOrWhiteSpace(await quote.Locator("#lmxQuoteDialogText").InnerTextAsync()));
        await Assertions.Expect(quote.Locator(".lmx-quote-athlete a")).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex("^/athlete/"));
        var source = quote.Locator("#lmxQuoteDialogLink");
        await Assertions.Expect(source).ToBeInViewportAsync();
        await Assertions.Expect(source).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex("^https://"));
        Assert.Equal(await source.GetAttributeAsync("href"), await quote.Locator("blockquote").GetAttributeAsync("cite"));
        await Assertions.Expect(quote.Locator("#lmxQuoteDialogOk")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lmxHomeTab")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(page.Locator("#lmxParticipantPanel.lmx-checkin-dialog-panel")).ToHaveCountAsync(0);
        Assert.False(await page.Locator("main").EvaluateAsync<bool>("main => main.inert"));
        Assert.Equal(retry ? 2 : 1, requests.Count);
        Assert.True(Guid.TryParse(requests[0]["submissionId"]!.GetValue<string>(), out _));
        if (retry) Assert.True(JsonNode.DeepEquals(requests[0], requests[1]));

        await quote.Locator("#lmxQuoteDialogOk").ClickAsync();
        await Assertions.Expect(quote).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#lmxHomePanel")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lmxHomeTab")).ToBeFocusedAsync();
    }

    internal static async Task AssertQuoteContainerBoundaryAsync(
        IBrowser browser, BrowserTestApp app, ResponsiveContainerCondition condition)
    {
        await using var context = await NewContextAsync(browser, app, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        var page = await OpenNutritionQuoteAsync(context);
        var dialog = page.Locator("#lmxQuoteDialog");
        foreach (var fontSize in new[] { 16, 22 })
        {
            await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + 'px'", fontSize);
            var threshold = condition.Value * fontSize;
            foreach (var delta in condition.BoundaryOffsets)
            {
                var width = threshold + delta;
                var layout = await dialog.EvaluateAsync<ContainerQueryDiagnostics>("""
                    async (dialog, width) => {
                        dialog.style.inlineSize = width + 'px';
                        await document.fonts.ready;
                        const source = dialog.querySelector('.lmx-quote-source');
                        const actions = dialog.querySelector('.lmx-quote-dialog-actions');
                        return {
                            ContainerWidth: parseFloat(getComputedStyle(dialog).width),
                            IsCompact: getComputedStyle(source).flexDirection === 'column',
                            HorizontalOverflow: Math.max(...[dialog, source, actions].map(el => el.scrollWidth - el.clientWidth))
                        };
                    }
                    """, width);
                Assert.Equal(width, layout.ContainerWidth, 1);
                Assert.Equal(width <= threshold, layout.IsCompact);
                Assert.True(layout.HorizontalOverflow <= 1,
                    $"Quote dialog overflowed by {layout.HorizontalOverflow}px at {width}px with {fontSize}px text.");
            }
        }
    }

    [Fact]
    public async Task Quote_EndFollowsTheReadingWhenTheDialogShrinks()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 844, Height = 390 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenNutritionQuoteAsync(context);
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        var link = page.Locator("#lmxQuoteDialogAthlete");
        await link.FocusAsync();
        await PhonePopupBottomBrowserTests.AssertEndSurvivesRefitAsync(page.Locator("#lmxQuoteDialogMain"),
            () => page.SetViewportSizeAsync(844, 326));
        await Assertions.Expect(link).ToBeFocusedAsync();
    }

    private static async Task<IPage> OpenNutritionQuoteAsync(IBrowserContext context)
    {
        var page = await SubmitNutritionCheckInAsync(context);
        await Assertions.Expect(page.Locator("#lmxQuoteDialogLink")).ToBeVisibleAsync();
        return page;
    }

    private static async Task<IPage> SubmitNutritionCheckInAsync(IBrowserContext context)
    {
        var state = JsonSerializer.SerializeToNode(BuildParticipantState())!.AsObject();
        var page = await OpenCheckInWorkspaceAsync(context, state, direct: true);
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route =>
        {
            var saved = SavedCheckIn("", 2);
            saved["nutrition"] = 1;
            state["eligibleDays"]![0]!["existing"] = saved;
            await FulfillJsonAsync(route, state.ToJsonString());
        });
        var form = page.Locator(".lmx-checkin-card");
        await FillHabitAnswersAsync(form);
        await AnswerHabitAsync(form, "nutrition", "somewhat");
        await form.Locator("button[type='submit']").ClickAsync();
        await Assertions.Expect(page.Locator("#lmxHomeTab")).ToHaveAttributeAsync("aria-selected", "true");
        return page;
    }

    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task Quote_UsesBestLeagueTopTenEvenOutsideOverallTopTen(int bestRank)
    {
        await using var context = await NewReducedMotionContextAsync();
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var yan = athletes.Single(a => a!["AthleteSlug"]!.GetValue<string>() == "yan_lin")!;
            athletes.Clear();
            // Identical scores sort by name. One other division puts Yan a place lower overall.
            for (var i = 0; i <= bestRank; i++)
            {
                var row = yan.DeepClone();
                row["Name"] = $"Athlete {i:00}";
                row["AthleteSlug"] = i == bestRank ? "yan_lin" : $"other_{i}";
                if (i == 0) row["Division"] = "Men's";
                athletes.Add(row);
            }
        });
        var page = await SubmitNutritionCheckInAsync(context);
        if (bestRank == 11)
        {
            await Assertions.Expect(page.Locator("#lmxQuoteDialog")).ToHaveCountAsync(0);
            Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('lmxQuotes.nutrition')"));
            return;
        }

        await Assertions.Expect(page.Locator("#lmxQuoteDialogRank")).ToHaveTextAsync("#10 in Women's League");
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog, new() { Name = "Yan Lin" })).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#lmxQuoteDialogAthlete")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(page.Locator("#lmxQuoteDialogOk")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#lmxQuoteDialog")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#lmxHomeTab")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Quote_MissingRanksDoNotInterruptCheckInOrConsumeAQuote()
    {
        await using var context = await NewReducedMotionContextAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await route.ContinueAsync();
        });
        try
        {
            var page = await SubmitNutritionCheckInAsync(context);
            await Assertions.Expect(page.Locator("#lmxQuoteDialog")).ToHaveCountAsync(0);
            release.SetResult();
            await Assertions.Expect(page.Locator("#lmxSignupAthlete")).ToHaveAttributeAsync("aria-busy", "false");
            await Assertions.Expect(page.Locator("#lmxQuoteDialog")).ToHaveCountAsync(0);
            Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('lmxLastQuoteAthlete')"));
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task CatchUpCheckIns_RotateQuotesAcrossReloadAndReturnToNextDay()
    {
        await using var context = await NewReducedMotionContextAsync();
        var state = CheckInWorkspaceState();
        var page = await OpenCheckInWorkspaceAsync(context, state, direct: true);
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route =>
        {
            var submitted = JsonNode.Parse(route.Request.PostData!)!["challengeDay"]!.GetValue<int>();
            var day = state["eligibleDays"]!.AsArray().Single(d => d!["challengeDay"]!.GetValue<int>() == submitted)!;
            day["existing"] = SavedCheckIn("", 2);
            day["existing"]!["exercise"] = 1;
            await FulfillJsonAsync(route, state.ToJsonString());
        });
        var quotes = new HashSet<string>();
        var panel = page.Locator("#lmxParticipantPanel.lmx-checkin-dialog-panel");
        var dialog = page.Locator("#lmxQuoteDialog");
        for (var i = 0; i < 3; i++)
        {
            if (i == 1) await page.ReloadAsync();
            var form = panel.Locator(".lmx-checkin-card");
            await FillHabitAnswersAsync(form);
            await AnswerHabitAsync(form, "exercise", "somewhat");
            // The same random draw must still pick an unseen quote.
            await page.EvaluateAsync("() => { Math.random = () => 0; }");
            await form.Locator("button[type='submit']").ClickAsync();
            await Assertions.Expect(dialog).ToBeVisibleAsync();
            await Assertions.Expect(dialog).ToHaveAttributeAsync("data-quote-bucket", "exercise");
            await Assertions.Expect(panel).ToHaveCountAsync(0);
            Assert.True(quotes.Add(await dialog.Locator("blockquote").InnerTextAsync()));
            if (i == 0)
            {
                await dialog.Locator("#lmxQuoteDialogAthlete").ClickAsync();
                var closeProfile = page.Locator("#closeAthleteDetailsModal");
                await Assertions.Expect(closeProfile).ToBeFocusedAsync();
                await Assertions.Expect(panel).ToHaveCountAsync(0);
                await closeProfile.ClickAsync();
            }
            else await dialog.Locator("#lmxQuoteDialogOk").ClickAsync();
            if (i < 2) await Assertions.Expect(panel.Locator("#lmxCheckinDialogClose")).ToBeFocusedAsync();
        }
        await Assertions.Expect(page.Locator("#lmxHomePanel")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task SlowImperfectCheckIn_DoesNotInterruptAnotherTab()
    {
        var state = CheckInWorkspaceState();
        foreach (var day in state["eligibleDays"]!.AsArray()) day!["existing"] = SavedCheckIn("", 2);
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenCheckInWorkspaceAsync(context, state);
        await page.Locator("#lmxCheckinTab").ClickAsync();
        await page.Locator(".lmx-checkin-switcher button[data-day='17']").ClickAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            state["eligibleDays"]![0]!["existing"]!["sleep"] = 1;
            await FulfillJsonAsync(route, state.ToJsonString());
        });
        var form = page.Locator(".lmx-checkin-card");
        await AnswerHabitAsync(form, "sleep", "somewhat");
        try
        {
            await form.Locator("button[type='submit']").ClickAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await page.Locator("#lmxHomeTab").ClickAsync();
            await Assertions.Expect(page.Locator("#lmxHomePanel")).ToBeVisibleAsync();
        }
        finally { release.TrySetResult(); }

        await Assertions.Expect(form).ToHaveAttributeAsync("data-original-sleep", "1");
        await Assertions.Expect(page.Locator("#lmxHomeTab")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(page.Locator("#lmxHomePanel")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lmxQuoteDialog")).ToBeHiddenAsync();
    }
}
