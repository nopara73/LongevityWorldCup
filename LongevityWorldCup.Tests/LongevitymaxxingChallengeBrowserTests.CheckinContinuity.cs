using Microsoft.Playwright;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    [Fact]
    public async Task PendingCheckIn_KeepsItsProgressWhenReturningToTheTab()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await OpenDiscussionFeedAsync(context, LargeDiscussionFeedState(9));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route =>
        {
            await release.Task;
            await route.FulfillAsync(new() { Status = 503, ContentType = "application/json", Body = "{}" });
        });
        var form = page.Locator("#lmxCheckinList .lmx-checkin-card").First;
        var submit = form.Locator("button[type=submit]");
        await form.Locator("textarea").First.FillAsync("An edited note.");
        try
        {
            await submit.ClickAsync();
            await submit.Locator(".lwc-wait-fill").WaitForAsync(new() { State = WaitForSelectorState.Attached });
            await submit.EvaluateAsync("e => window.checkInIndicator = e.querySelector('.lwc-wait-fill')");
            await page.Locator("#lmxProfileTab").ClickAsync();
            await page.Locator("#lmxCheckinTab").ClickAsync();
            await Assertions.Expect(submit).ToHaveAttributeAsync("aria-busy", "true");
            Assert.True(await submit.EvaluateAsync<bool>("e => e.querySelector('.lwc-wait-fill') === window.checkInIndicator"));
        }
        finally { release.TrySetResult(); }
        await Assertions.Expect(submit.Locator(".lwc-wait-fill")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DueCheckIn_StaysFocusedOnReturnAndReloadUntilSaved(bool emailLink)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ColorScheme = ColorScheme.Dark,
            IsMobile = true,
            HasTouch = true
        });
        var state = JsonSerializer.SerializeToNode(BuildParticipantState())!.AsObject();
        await context.AddInitScriptAsync("localStorage.setItem('lmxAccessToken','browser-token')");
        await context.RouteAsync("**/api/longevitymaxxing/state", r => FulfillJsonAsync(r, state["public"]!.ToJsonString()));
        await context.RouteAsync("**/api/longevitymaxxing/participant", r => FulfillJsonAsync(r, state.ToJsonString()));
        var submissions = 0;
        await context.RouteAsync("**/api/longevitymaxxing/check-in", async route =>
        {
            submissions++;
            state["eligibleDays"]![0]!["existing"] = SavedCheckIn("", 2);
            await FulfillJsonAsync(route, state.ToJsonString());
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(emailLink ? "/longevitymaxxing?token=browser-token" : "/longevitymaxxing");
        var dialog = page.Locator("#lmxParticipantPanel.lmx-checkin-dialog-panel");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        Assert.DoesNotContain("token=", page.Url);

        await page.ReloadAsync();
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        await Assertions.Expect(dialog.Locator("#lmxParticipantTabs")).ToBeHiddenAsync();
        await Assertions.Expect(dialog.Locator(".lmx-checkin-switcher")).ToBeHiddenAsync();
        Assert.True(await page.Locator("main").EvaluateAsync<bool>("main => main.inert"));

        var form = dialog.Locator(".lmx-checkin-card");
        foreach (var key in new[] { "sleep", "exercise", "nutrition", "vices" })
            await form.Locator($"[data-key='{key}'] .lmx-answer-option[data-answer='yes'] svg").TapAsync();
        await Assertions.Expect(form.Locator("button[type='submit']")).ToBeEnabledAsync();
        await form.Locator("button[type='submit']").TapAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        Assert.Equal(1, submissions);
        await Assertions.Expect(page.Locator("#lmxQuoteDialog")).ToBeHiddenAsync();
        Assert.False(await page.Locator("main").EvaluateAsync<bool>("main => main.inert"));
        await Assertions.Expect(page.Locator("#lmxProfileTab")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#lmxHomeTab")).ToBeEnabledAsync();

        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#lmxParticipantTabs")).ToBeVisibleAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task CheckInDrafts_KeepSeparateDaysAndRestoreAReset()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 } });
        var page = await OpenCheckInWorkspaceAsync(context);
        var form = page.Locator(".lmx-checkin-card");
        await AnswerHabitAsync(form, "sleep", "no");
        await AnswerHabitAsync(form, "exercise", "yes");
        const string note = "\n  A walk with @Ari tomorrow.\n\nTake the longer route home.  ";
        await form.Locator("textarea").First.FillAsync(note);
        await AddCheckInPhotosAsync(form, "walk.png");
        await page.Locator(".lmx-checkin-switcher button[data-day='21']").ClickAsync();
        Assert.Empty(await form.Locator(".lmx-answer-input:checked").AllAsync());
        Assert.Equal("", await form.Locator("textarea").First.InputValueAsync());
        await AnswerHabitAsync(form, "nutrition", "somewhat");
        await form.Locator("textarea").First.FillAsync("Another day's note.");
        await page.Locator(".lmx-checkin-switcher button[data-day='17']").ClickAsync();
        Assert.Equal(note, await form.Locator("textarea").First.InputValueAsync());
        Assert.True(await form.Locator("[data-key='sleep'] input[value='0']").IsCheckedAsync());
        Assert.True(await form.Locator("[data-key='exercise'] input[value='2']").IsCheckedAsync());
        Assert.Equal(2, await form.Locator(".lmx-answer-input:checked").CountAsync());
        Assert.Equal("walk.png", await form.Locator("[data-photo-previews] figcaption").InnerTextAsync());
        await Assertions.Expect(page.Locator(".lmx-checkin-switcher button[data-day='21'] em")).ToHaveTextAsync("In progress");
        Assert.True(await page.Locator(".lmx-checkin-switcher button[data-day='17']").EvaluateAsync<bool>("e => e === document.activeElement"));

        await form.GetByRole(AriaRole.Button, new() { Name = "Reset this check-in", Exact = true }).ClickAsync();
        Assert.Equal(0, await form.Locator(".lmx-answer-input:checked").CountAsync());
        Assert.Equal(0, await form.Locator("[data-photo-previews] img").CountAsync());
        Assert.Equal("", await form.Locator("textarea").First.InputValueAsync());
        Assert.All(await form.Locator(".lmx-plant").EvaluateAllAsync<string[]>("plants => plants.map(p => p.dataset.preview)"), value => Assert.Equal("", value));
        await form.GetByRole(AriaRole.Button, new() { Name = "Undo reset", Exact = true }).ClickAsync();
        Assert.Equal(note, await form.Locator("textarea").First.InputValueAsync());
        Assert.Equal(2, await form.Locator(".lmx-answer-input:checked").CountAsync());
        Assert.Equal(1, await form.Locator("[data-photo-previews] img").CountAsync());
        await Assertions.Expect(form.Locator("button[type='submit']")).ToBeDisabledAsync();
        await page.Locator(".lmx-checkin-switcher button[data-day='21']").ClickAsync();
        Assert.Equal("Another day's note.", await form.Locator("textarea").First.InputValueAsync());
        Assert.Equal(0, await form.Locator("[data-photo-previews] img").CountAsync());
    }

    [Theory]
    [InlineData("Morning walk.", false)]
    [InlineData("", false)]
    [InlineData("Morning walk.", true)]
    public async Task UndoCheckInReset_KeepsDiscussionCorrectionsUnlessTheDraftEditedTheRemarks(string corrected, bool editedRemarks)
    {
        const string original = "Evening walk.";
        const string draft = "My unpublished edit.";
        await using var context = await NewReducedMotionContextAsync();
        var state = CheckInWorkspaceState();
        foreach (var day in state["eligibleDays"]!.AsArray()) day!["existing"] = SavedCheckIn(original);
        void SetRemarks(string text)
        {
            var posts = new JsonArray();
            if (text.Length > 0) posts.Add(JsonSerializer.SerializeToNode(Note("p1", "Browser Tester", 21, "2026-06-28", text)));
            state["notes"] = posts;
            state["public"]!["notes"] = posts.DeepClone();
            state["eligibleDays"]![1]!["existing"]!["note"] = text.Length > 0 ? text : null;
            state["updatedDiscussionThread"] = posts.FirstOrDefault()?.DeepClone();
        }
        SetRemarks(original);
        await context.RouteAsync("**/api/longevitymaxxing/discussion/post/edit", route =>
        {
            SetRemarks(JsonNode.Parse(route.Request.PostData!)!["note"]!.GetValue<string>());
            return FulfillJsonAsync(route, state.ToJsonString());
        });
        var page = await OpenCheckInWorkspaceAsync(context, state);
        await page.Locator("#lmxCheckinTab").ClickAsync();
        var day21 = page.Locator(".lmx-checkin-switcher button[data-day='21']");
        await day21.ClickAsync();
        var form = page.Locator(".lmx-checkin-card");
        var remarks = form.Locator("textarea");
        await AnswerHabitAsync(form, "exercise", "yes");
        if (editedRemarks) await remarks.FillAsync(draft);
        await form.GetByRole(AriaRole.Button, new() { Name = "Reset this check-in" }).ClickAsync();

        await page.Locator(".lmx-checkin-switcher button[data-day='22']").ClickAsync();
        await page.Locator("#lmxNotes [data-edit-post]").ClickAsync();
        var editor = page.Locator(".lmx-post-editor");
        await editor.Locator("textarea").FillAsync(corrected);
        await editor.Locator("button[type=submit]").ClickAsync();
        await Assertions.Expect(editor).ToHaveCountAsync(0);
        await day21.ClickAsync();
        await Assertions.Expect(remarks).ToHaveValueAsync(corrected);
        await form.GetByRole(AriaRole.Button, new() { Name = "Undo reset" }).ClickAsync();
        await Assertions.Expect(form.Locator("[data-key=exercise] input[value='2']")).ToBeCheckedAsync();
        Assert.Equal(editedRemarks ? draft : corrected, await remarks.InputValueAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckInDraft_RestoresOnlyEditedFieldsAfterARefresh(bool undoReset)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var state = CheckInWorkspaceState();
        foreach (var day in state["eligibleDays"]!.AsArray()) day!["existing"] = SavedCheckIn("Original.");
        await context.RouteAsync("**/api/longevitymaxxing/check-in", route =>
        {
            // Saving day 22 returns a new snapshot, including day 21 edits from another tab.
            state["eligibleDays"]![2]!["existing"] = SavedCheckIn("Day 22.");
            var refreshed = SavedCheckIn("Corrected in another tab.");
            refreshed["sleep"] = 0;
            state["eligibleDays"]![1]!["existing"] = refreshed;
            return FulfillJsonAsync(route, state.ToJsonString());
        });
        var page = await OpenCheckInWorkspaceAsync(context, state);
        await page.Locator("#lmxCheckinTab").ClickAsync();
        var day21 = page.Locator(".lmx-checkin-switcher button[data-day='21']");
        var form = page.Locator(".lmx-checkin-card");
        await day21.ClickAsync();
        await AnswerHabitAsync(form, "exercise", "yes");
        if (undoReset) await form.Locator("[data-checkin-reset]").ClickAsync();

        await page.Locator(".lmx-checkin-switcher button[data-day='22']").ClickAsync();
        await form.Locator("textarea").FillAsync("Day 22.");
        await form.Locator("button[type=submit]").ClickAsync();
        await Assertions.Expect(form).ToHaveAttributeAsync("data-original-note", "Day 22.");
        await day21.ClickAsync();
        if (undoReset) await form.GetByRole(AriaRole.Button, new() { Name = "Undo reset" }).ClickAsync();
        await Assertions.Expect(form.Locator("[data-key=exercise] input[value='2']")).ToBeCheckedAsync();
        Assert.True(await form.Locator("[data-key=sleep] input[value='0']").IsCheckedAsync());
        Assert.Equal("Corrected in another tab.", await form.Locator("textarea").InputValueAsync());
    }

    [Fact]
    public async Task SavedCheckInEdits_SurviveTabsAndResetToPublishedValues()
    {
        var state = CheckInWorkspaceState();
        foreach (var day in state["eligibleDays"]!.AsArray()) day!["existing"] = SavedCheckIn("Published note.");
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenCheckInWorkspaceAsync(context, state);
        await page.Locator("#lmxCheckinTab").ClickAsync();
        var form = page.Locator(".lmx-checkin-card");
        await AnswerHabitAsync(form, "sleep", "no");
        await form.Locator("textarea").First.FillAsync("Unpublished edit.");
        await page.Locator("#lmxProfileTab").ClickAsync();
        await page.Locator("#lmxHomeTab").ClickAsync();
        await page.Locator("#lmxCheckinTab").ClickAsync();
        Assert.True(await form.Locator("[data-key='sleep'] input[value='0']").IsCheckedAsync());
        Assert.Equal("Unpublished edit.", await form.Locator("textarea").First.InputValueAsync());
        await form.GetByRole(AriaRole.Button, new() { Name = "Reset this check-in", Exact = true }).ClickAsync();
        Assert.True(await form.Locator("[data-key='sleep'] input[value='1']").IsCheckedAsync());
        Assert.Equal("Published note.", await form.Locator("textarea").First.InputValueAsync());
        await Assertions.Expect(form.Locator("button[type='submit']")).ToBeDisabledAsync();
        await Assertions.Expect(form.Locator("[data-checkin-progress]")).ToHaveTextAsync("Saved");
    }

    [Fact]
    public async Task CheckInPhotoPicker_AppendsDeduplicatesAndExplainsRejectedFiles()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenCheckInWorkspaceAsync(context);
        var form = page.Locator(".lmx-checkin-card");
        await AddCheckInPhotosAsync(form, "walk.png");
        await AddCheckInPhotosAsync(form, "lunch.png", "walk.png", "report.txt");
        Assert.Equal(new[] { "walk.png", "lunch.png" }, await form.Locator("figcaption").AllTextContentsAsync());
        await Assertions.Expect(form.Locator("[data-photo-feedback]")).ToContainTextAsync("1 unsupported file skipped");
        await Assertions.Expect(form.Locator("[data-photo-feedback]")).ToContainTextAsync("1 photo already selected");
        await AddCheckInPhotosAsync(form, "three.png", "four.png", "five.png");
        Assert.Equal(4, await form.Locator("[data-photo-previews] img").CountAsync());
        await Assertions.Expect(form.Locator("[data-photo-feedback]")).ToContainTextAsync("4 photos maximum. 1 photo not added");
        await Assertions.Expect(form.Locator("[data-photo-button]")).ToBeDisabledAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Remove lunch.png", Exact = true }).ClickAsync();
        await Assertions.Expect(form.Locator("[data-photo-button]")).ToBeEnabledAsync();
        Assert.True(await form.GetByRole(AriaRole.Button, new() { Name = "Remove three.png", Exact = true }).EvaluateAsync<bool>("e => e === document.activeElement"));
        await AddCheckInPhotosAsync(form, "five.png");
        Assert.Equal(new[] { "walk.png", "three.png", "four.png", "five.png" }, await form.Locator("figcaption").AllTextContentsAsync());
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task CheckInRecoversFromDeploymentAndLostConfirmationWithOneTap(int width)
    {
        var mobile = width == 390;
        await using var context = await NewContextAsync(Browser, App, new() {
            ViewportSize = new() { Width = width, Height = 844 }, IsMobile = mobile, HasTouch = mobile,
            ReducedMotion = ReducedMotion.Reduce
        });
        var state = CheckInWorkspaceState();
        var page = await OpenCheckInWorkspaceAsync(context, state, direct: true);
        await page.Clock.InstallAsync();
        var requests = new List<string>();
        var receiptIds = new List<string>();
        var stateReads = 0;
        await page.RouteAsync("**/api/longevitymaxxing/participant", async route => {
            if (++stateReads == 1 && !mobile)
                await route.AbortAsync("connectionreset");
            else
                await FulfillJsonAsync(route, state.ToJsonString());
        });
        await page.RouteAsync("**/api/longevitymaxxing/check-in/receipt", async route => {
            var body = JsonNode.Parse(route.Request.PostData!)!;
            Assert.Equal("browser-token", body["accessToken"]!.GetValue<string>());
            receiptIds.Add(body["submissionId"]!.GetValue<string>());
            if (receiptIds.Count == 1)
                await route.FulfillAsync(new() { Status = 503, ContentType = "text/html", Body = "<html>Restarting</html>" });
            else
                await FulfillJsonAsync(route, requests.Count == 2 ? "true" : "false");
        });
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route => {
            requests.Add(route.Request.PostData ?? "");
            if (requests.Count == 1)
                await route.FulfillAsync(new() { Status = 502, ContentType = "text/html", Body = "<html>Bad Gateway</html>" });
            else {
                // A previously accepted multipart upload can return the browser's CRLF framing.
                state["eligibleDays"]![0]!["existing"] = SavedCheckIn("Keep this note.\r\nTwo photos.", 2);
                state["eligibleDays"]![0]!["existing"]!["images"] = JsonSerializer.SerializeToNode(new[]
                {
                    CheckInImage("/generated/longevitymaxxing/check-in-photos/walk.webp"),
                    CheckInImage("/generated/longevitymaxxing/check-in-photos/lunch.webp")
                });
                // The server committed both photos before the phone lost the response.
                await route.AbortAsync("connectionreset");
            }
        });
        var form = page.Locator(".lmx-checkin-card");
        await FillHabitAnswersAsync(form);
        await form.Locator("textarea").First.FillAsync("Keep this note.\nTwo photos.");
        await AddCheckInPhotosAsync(form, "walk.png", "lunch.png");
        var save = form.Locator("button[type='submit']");
        if (mobile) await save.TapAsync();
        else await save.ClickAsync();
        await Assertions.Expect(save).ToHaveAttributeAsync("aria-busy", "true");
        await Assertions.Expect(form.Locator("[data-checkin-status]")).ToBeEmptyAsync();
        await Assertions.Expect(form.Locator("[data-photo-previews] img")).ToHaveCountAsync(2);

        // Advance through the recovery window while the real requests and UI updates run between ticks.
        for (var seconds = 0; seconds < 30 && await save.GetAttributeAsync("aria-busy") == "true"; seconds++)
        {
            await page.Clock.FastForwardAsync(1_000);
            await page.EvaluateAsync("() => new Promise(requestAnimationFrame)");
        }
        await Assertions.Expect(form).ToHaveAttributeAsync("data-day", "21");
        Assert.Equal(2, requests.Count);
        Assert.Equal(mobile ? 1 : 2, stateReads);
        var submissionIds = requests.Select(request => Regex.Match(request, "name=\"submissionId\"\\r\\n\\r\\n([^\\r\\n]+)").Groups[1].Value).ToArray();
        Assert.All(submissionIds, id => Assert.True(Guid.TryParse(id, out _)));
        Assert.Equal(submissionIds[0], submissionIds[1]);
        Assert.Equal(3, receiptIds.Count);
        Assert.All(receiptIds, id => Assert.Equal(submissionIds[0], id));
        foreach (var request in requests) {
            Assert.Contains("Keep this note.\r\nTwo photos.", request);
            Assert.Contains("walk.webp", request);
            Assert.Contains("lunch.webp", request);
        }
        await page.Locator("#lmxCheckinDialogClose").ClickAsync();
        await page.Locator(".lmx-checkin-switcher button[data-day='17']").ClickAsync();
        await Assertions.Expect(form.Locator("textarea")).ToHaveValueAsync("Keep this note.\nTwo photos.");
        Assert.Equal(0, await form.Locator("[data-photo-previews] img").CountAsync());
        Assert.Equal(2, await form.Locator(".lmx-note-photo-grid.saved img").CountAsync());
        await Assertions.Expect(form.Locator("button[type='submit']")).ToBeDisabledAsync();
    }

    [Fact]
    public async Task SlowCheckInSave_LocksTheSubmittedDayAndPreservesAnotherDaysWork()
    {
        await using var context = await NewContextAsync(Browser, App, new() {
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 390, Height = 844 }, ColorScheme = ColorScheme.Dark,
            IsMobile = true, HasTouch = true
        });
        var state = CheckInWorkspaceState();
        var page = await OpenCheckInWorkspaceAsync(context, state);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route => {
            requests++;
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var saved = SavedCheckIn("Submitted day.", 2);
            saved["sleep"] = 1;
            state["eligibleDays"]![0]!["existing"] = saved;
            await FulfillJsonAsync(route, state.ToJsonString());
        });
        var form = page.Locator(".lmx-checkin-card");
        var note = form.Locator("textarea").First;
        float noteTop = 0;
        await FillHabitAnswersAsync(form);
        await AnswerHabitAsync(form, "sleep", "somewhat");
        await form.Locator("textarea").First.FillAsync("Submitted day.");
        try {
            await form.Locator("button[type='submit']").ClickAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.All(await form.Locator(".lmx-checkin-entry input, .lmx-checkin-entry textarea, .lmx-checkin-entry button").EvaluateAllAsync<bool[]>("controls => controls.map(c => c.disabled)"), Assert.True);
            await form.EvaluateAsync("f => f.dispatchEvent(new Event('submit', {bubbles:true, cancelable:true}))");
            await page.Locator(".lmx-checkin-switcher button[data-day='21']").ClickAsync();
            await AnswerHabitAsync(form, "sleep", "yes");
            await form.Locator("textarea").First.FillAsync("Still writing this day.");
            await AddCheckInPhotosAsync(form, "another-day.png");
            await Assertions.Expect(form.Locator("[data-checkin-progress]")).ToHaveTextAsync("Saving Day 17…");
            await note.FocusAsync();
            await note.EvaluateAsync("e => { e.setSelectionRange(0, 5, 'backward'); window.checkInBlurCount = 0; e.addEventListener('blur', () => window.checkInBlurCount++); }");
            noteTop = (await note.BoundingBoxAsync())!.Y;
        } finally { release.TrySetResult(); }
        await Assertions.Expect(page.Locator(".lmx-checkin-switcher button[data-day='17'] em")).ToHaveTextAsync("Saved");
        Assert.Equal(1, requests);
        await Assertions.Expect(page.Locator("#lmxQuoteDialog")).ToBeHiddenAsync();
        Assert.Equal("21", await form.GetAttributeAsync("data-day"));
        Assert.Equal("Still writing this day.", await form.Locator("textarea").First.InputValueAsync());
        Assert.True(await form.Locator("[data-key='sleep'] input[value='2']").IsCheckedAsync());
        Assert.Equal("another-day.png", await form.Locator("figcaption").InnerTextAsync());
        await Assertions.Expect(note).ToBeFocusedAsync();
        Assert.Equal("0:5:backward", await note.EvaluateAsync<string>("e => `${e.selectionStart}:${e.selectionEnd}:${e.selectionDirection}`"));
        Assert.Equal(0, await page.EvaluateAsync<int>("window.checkInBlurCount"));
        Assert.InRange((await note.BoundingBoxAsync())!.Y, noteTop - 1, noteTop + 1);
        await page.Keyboard.TypeAsync("Kept");
        await Assertions.Expect(note).ToHaveValueAsync("Kept writing this day.");
    }

    [Fact]
    public async Task SlowCheckInSave_KeepsMentionChoiceAndRefreshesGardenAndDiscussion()
    {
        await using var context = await NewContextAsync(Browser, App, new() {
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 1280, Height = 844 }
        });
        var state = JsonSerializer.SerializeToNode(BuildParticipantState(includeMissedCatchUpDay: true, includeMentionParticipants: true))!.AsObject();
        var page = await OpenCheckInWorkspaceAsync(context, state);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route => {
            requests++;
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            state["eligibleDays"]![0]!["existing"] = SavedCheckIn("", 2);
            state["garden"]!["sleep"]!["yesCount"] = 761;
            state["notes"]![0]!["note"] = "A newly saved public update.";
            state["public"]!["notes"]![0]!["note"] = "A newly saved public update.";
            await FulfillJsonAsync(route, state.ToJsonString());
        });
        var form = page.Locator(".lmx-checkin-card");
        var note = form.Locator("textarea").First;
        var suggestions = form.Locator(".lmx-mention-options:not([hidden])");
        await FillHabitAnswersAsync(form);
        string? selectedOption = null;
        try {
            await form.Locator("button[type='submit']").ClickAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await page.Locator(".lmx-checkin-switcher button[data-day='21']").ClickAsync();
            await FillHabitAnswersAsync(form);
            await note.FillAsync("Great work @Be");
            await Assertions.Expect(suggestions).ToContainTextAsync("Bea Builder");
            selectedOption = await note.GetAttributeAsync("aria-activedescendant");
        } finally { release.TrySetResult(); }
        await Assertions.Expect(page.Locator(".lmx-checkin-switcher button[data-day='17'] em")).ToHaveTextAsync("Saved");
        await Assertions.Expect(note).ToBeFocusedAsync();
        await Assertions.Expect(suggestions).ToBeVisibleAsync();
        Assert.Equal(selectedOption, await note.GetAttributeAsync("aria-activedescendant"));
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(note).ToHaveValueAsync("Great work @Bea Builder ");
        Assert.Equal(1, requests);
        await Assertions.Expect(form.Locator("[data-key='sleep'] .lmx-plant")).ToHaveAttributeAsync("data-yes-count", "761");
        await Assertions.Expect(page.Locator("#lmxNotes")).ToContainTextAsync("A newly saved public update.");
        await Assertions.Expect(form.Locator("[data-discussion-post-participant-id]")).ToHaveCountAsync(0);
        await Assertions.Expect(form.Locator("button[type='submit']")).ToBeEnabledAsync();
    }

    [Theory]
    [InlineData(320, 720, ColorScheme.Light, false)]
    [InlineData(844, 390, ColorScheme.Dark, true)]
    [InlineData(1280, 900, ColorScheme.Light, false)]
    public async Task CheckInSaveBar_StaysVisibleWithoutAnEmbeddedDiscussion(int width, int height, ColorScheme theme, bool dialog)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = height }, ColorScheme = theme });
        var page = await OpenCheckInWorkspaceAsync(context, direct: dialog);
        var form = page.Locator(".lmx-checkin-card");
        await form.Locator(".lmx-question[data-key='nutrition']").EvaluateAsync("e => e.scrollIntoView({block:'center',behavior:'instant'})");
        var save = form.Locator("button[type='submit']");
        var box = await save.BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.InRange(box.Y, 0, height - box.Height + 1);
        Assert.InRange(box.X, 0, width - box.Width + 1);
        Assert.True(box.Width >= 44 && box.Height >= 44);
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        await AnswerAllHabitsAsync(form);
        await Assertions.Expect(save).ToBeEnabledAsync();
        await Assertions.Expect(form.Locator("[data-checkin-progress]")).ToBeEmptyAsync();
        await Assertions.Expect(form.Locator("[data-discussion-post-participant-id]")).ToHaveCountAsync(0);
        await Assertions.Expect(form.Locator(".lmx-recent-remarks")).ToHaveCountAsync(0);
        await form.Locator("[data-photo-button]").EvaluateAsync("e => e.scrollIntoView({block:'center',behavior:'instant'})");
        await Assertions.Expect(form.Locator("[data-photo-button]")).ToBeVisibleAsync();
        await Assertions.Expect(save).ToBeVisibleAsync();
        var capture = Environment.GetEnvironmentVariable("LWC_CHECKIN_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(capture)) {
            Directory.CreateDirectory(capture);
            await page.ScreenshotAsync(new() { Path = Path.Combine(capture, $"checkin-{width}-{height}-{theme}-{dialog}.png") });
        }
    }

    [Fact]
    public async Task UnpublishedCheckIn_PromptsBeforeLeavingAndResetClearsThePrompt()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenCheckInWorkspaceAsync(context);
        var form = page.Locator(".lmx-checkin-card");
        await AnswerHabitAsync(form, "sleep", "yes");
        await form.Locator("textarea").First.FillAsync("Do not lose this.");
        var dialogs = 0;
        page.Dialog += async (_, dialog) => { dialogs++; Assert.Equal("beforeunload", dialog.Type); await dialog.DismissAsync(); };
        await Assert.ThrowsAsync<PlaywrightException>(() => page.GotoAsync("/about"));
        Assert.Equal(1, dialogs);
        Assert.Equal("Do not lose this.", await form.Locator("textarea").First.InputValueAsync());
        await form.GetByRole(AriaRole.Button, new() { Name = "Reset this check-in", Exact = true }).ClickAsync();
        await page.GotoAsync("/about");
        Assert.Equal(1, dialogs);
    }

    [Fact]
    public async Task CheckInPhotoCapacity_IncludesPublishedPhotos()
    {
        var state = CheckInWorkspaceState();
        var existing = SavedCheckIn("Published note.");
        existing["images"] = JsonSerializer.SerializeToNode(new[] { CheckInImage("/generated/longevitymaxxing/check-in-photos/one.webp"), CheckInImage("/generated/longevitymaxxing/check-in-photos/two.webp"), CheckInImage("/generated/longevitymaxxing/check-in-photos/three.webp") });
        state["eligibleDays"]![0]!["existing"] = existing;
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenCheckInWorkspaceAsync(context, state);
        await page.Locator(".lmx-checkin-switcher button[data-day='17']").ClickAsync();
        var form = page.Locator(".lmx-checkin-card");
        await AddCheckInPhotosAsync(form, "four.png", "five.png");
        Assert.Equal(3, await form.Locator(".lmx-note-photo-grid.saved img").CountAsync());
        Assert.Equal(1, await form.Locator("[data-photo-previews] img").CountAsync());
        await Assertions.Expect(form.Locator("[data-photo-feedback]")).ToContainTextAsync("1 photo not added");
        await form.GetByRole(AriaRole.Button, new() { Name = "Reset this check-in", Exact = true }).ClickAsync();
        Assert.Equal(3, await form.Locator(".lmx-note-photo-grid.saved img").CountAsync());
        Assert.Equal(0, await form.Locator("[data-photo-previews] img").CountAsync());
        await Assertions.Expect(form.Locator("[data-photo-count]")).ToHaveTextAsync("1 slot left");
    }

    [Fact]
    public async Task ChangingAFailedCheckIn_StartsANewSubmission()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenCheckInWorkspaceAsync(context);
        var requests = new List<JsonObject>();
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route => {
            requests.Add(JsonNode.Parse(route.Request.PostData!)!.AsObject());
            await route.FulfillAsync(new() { Status = 429, ContentType = "application/json", Body = "{\"message\":\"Try again.\"}" });
        });
        var form = page.Locator(".lmx-checkin-card");
        await FillHabitAnswersAsync(form);
        await form.Locator("textarea").First.FillAsync("First attempt.");
        await form.Locator("button[type='submit']").ClickAsync();
        await Assertions.Expect(form.Locator("button[type='submit']")).ToHaveTextAsync("Retry");
        await form.Locator("textarea").First.FillAsync("Changed before retry.");
        await form.Locator("button[type='submit']").ClickAsync();
        await Assertions.Expect(form.Locator("button[type='submit']")).ToHaveTextAsync("Retry");
        Assert.Equal(2, requests.Count);
        Assert.NotEqual(requests[0]["submissionId"]!.GetValue<string>(), requests[1]["submissionId"]!.GetValue<string>());
        Assert.Equal("Changed before retry.", requests[1]["note"]!.GetValue<string>());
    }

    [Fact]
    public async Task CheckInMentions_ResizeFollowsOnlyTheKeyboardSelection()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var state = JsonSerializer.SerializeToNode(BuildParticipantState(
            includeMentionParticipants: true, includeDiscussionIdentityParticipants: true))!.AsObject();
        var page = await OpenCheckInWorkspaceAsync(context, state, direct: true);
        var panel = page.Locator(".lmx-checkin-dialog-panel");
        var note = panel.Locator("textarea:visible");
        await note.FillAsync("Draft @");
        await note.PressAsync("ArrowUp");
        await PhoneKeyboardTapBrowserTests.AssertSuggestionSurvivesResizeAsync(note, panel.Locator(".lmx-mention-options"));
        await page.SetViewportSizeAsync(844, 358);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await note.PressAsync("ArrowUp");
        await Assertions.Expect(panel.Locator(".lmx-mention-options [aria-selected=true]")).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await Assertions.Expect(note).ToBeInViewportAsync(new() { Ratio = 0.99f });
        Assert.True(await note.EvaluateAsync<bool>("""
            el => el.scrollHeight <= el.clientHeight
                && el.getBoundingClientRect().top >= el.closest('.lmx-checkin-fields').getBoundingClientRect().top + 2
            """), "The one-line note and its focus ring must fit above the selected mention.");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(note).ToBeFocusedAsync();
        await Assertions.Expect(note).ToHaveValueAsync("Draft @");
        Assert.Equal(7, await note.EvaluateAsync<int>("e => e.selectionStart"));
        await Assertions.Expect(panel.Locator("button[type='submit']:visible")).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    private static JsonObject CheckInWorkspaceState() => JsonSerializer.SerializeToNode(BuildParticipantState(includeMissedCatchUpDay: true))!.AsObject();
    private static JsonNode SavedCheckIn(string note, int value = 1) => JsonSerializer.SerializeToNode(new { sleep = value, exercise = value, nutrition = value, vices = value, note, images = Array.Empty<object>() })!;

    [Theory]
    [InlineData(390, 445, 100)]
    [InlineData(1060, 445, 100)]
    [InlineData(844, 390, 200)]
    [InlineData(320, 390, 200)]
    public async Task CheckIn_ReverseTabRevealsTheNoteAndResizeKeepsItsSelection(int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height + 115 }, ReducedMotion = ReducedMotion.Reduce
        });
        var state = JsonSerializer.SerializeToNode(BuildParticipantState())!.AsObject();
        var page = await OpenCheckInWorkspaceAsync(context, state, direct: true);
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + '%'", textPercent);
        var note = page.Locator(".lmx-checkin-dialog-panel textarea:visible");
        await page.Locator("#lmxCheckinDialogClose").PressAsync("Shift+Tab");
        await Assertions.Expect(note).ToBeFocusedAsync();
        await Assertions.Expect(note).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await note.FillAsync("Unsent draft");
        await note.EvaluateAsync("field => field.setSelectionRange(2, 6)");
        await page.SetViewportSizeAsync(width, height);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(note).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await Assertions.Expect(note).ToBeFocusedAsync();
        await Assertions.Expect(note).ToHaveValueAsync("Unsent draft");
        Assert.Equal(new[] { 2, 6 }, await note.EvaluateAsync<int[]>("e => [e.selectionStart, e.selectionEnd]"));
        Assert.True(await note.EvaluateAsync<bool>("""
            e => {
                const fields = e.closest('.lmx-checkin-fields');
                const counter = fields.querySelector('[data-note-character-count]');
                const edge = fields.getBoundingClientRect().left + fields.clientLeft + fields.clientWidth;
                return counter.getBoundingClientRect().right <= edge - 4;
            }
            """), "Leave the last digit clear of the touch scrollbar.");
        await Assertions.Expect(page.Locator(".lmx-checkin-dialog-panel button[type=submit]:visible")).ToBeInViewportAsync(new() { Ratio = 1 });
        await note.FillAsync(string.Concat(Enumerable.Repeat("A note I have not sent. ", 9)));
        await note.PressAsync("Control+Home");
        await Assertions.Expect(note).ToBeInViewportAsync(new() { Ratio = 0.99f });
        Assert.Equal(0, await note.EvaluateAsync<int>("e => e.selectionStart"));
        await note.PressAsync("Control+End");
        await Assertions.Expect(note).ToBeInViewportAsync(new() { Ratio = 0.99f });
        Assert.True(await note.EvaluateAsync<bool>("e => e.selectionStart === e.value.length"));
    }

    [Fact]
    public async Task CheckInDialog_ClosingRespectsTheNextFocusAfterASlowLoad()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var state = JsonSerializer.SerializeToNode(BuildParticipantState())!.AsObject();
        await RouteCheckInWorkspaceAsync(context, state);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/longevitymaxxing/participant", async route =>
        {
            await release.Task;
            await route.FallbackAsync();
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/longevitymaxxing?token=browser-token&checkin=1", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("header[role=banner] .header-link").First.FocusAsync();
        }
        finally { release.TrySetResult(); }
        var close = page.Locator("#lmxCheckinDialogClose");
        await Assertions.Expect(close).ToBeFocusedAsync();
        await close.EvaluateAsync("""
            button => {
                button.click();
                document.querySelector('header .join-game').focus();
            }
            """);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(page.Locator("header .join-game").First).ToBeFocusedAsync();
    }

    [Fact]
    public async Task ResizeDuringFocus_KeepsTheCheckInNoteAboveSave()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await RouteCheckInWorkspaceAsync(context, JsonSerializer.SerializeToNode(BuildParticipantState())!.AsObject());
        var frame = await SameFrameResizeBrowserTests.OpenFrameAsync(context, "/longevitymaxxing?token=browser-token&checkin=1", 390, 445);
        var note = frame.Locator(".lmx-checkin-dialog-panel textarea:visible");
        await frame.Locator("#lmxCheckinDialogClose").FocusAsync();
        await SameFrameResizeBrowserTests.ResizeDuringFocusAsync(note);
        await Assertions.Expect(note).ToBeFocusedAsync();
        await Assertions.Expect(note).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    [Theory]
    [InlineData(350, ".lmx-dashboard-scroll")]
    [InlineData(820, "#lmxBoardSection .lmx-board-scroll")]
    public async Task SameFrameResize_KeepsTheLatestDayWithoutUndoingManualScroll(int width, string selector)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await RouteCheckInWorkspaceAsync(context, JsonSerializer.SerializeToNode(BuildParticipantState(noEligibleDays: true))!.AsObject());
        var frame = await SameFrameResizeBrowserTests.OpenFrameAsync(context, "/longevitymaxxing?token=browser-token", width, 720);
        if (selector == ".lmx-dashboard-scroll")
            await frame.Locator(".lmx-habit-history summary").ClickAsync();
        var scroller = frame.Locator(selector);
        await frame.WaitForFunctionAsync("""
            selector => {
                const e = document.querySelector(selector);
                return e?.scrollLeft > 1 && e.scrollWidth - e.clientWidth - e.scrollLeft <= 1;
            }
            """, selector);
        const string bounce = """
            async e => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                const width = frameElement.width;
                const start = e.scrollLeft;
                frameElement.width = 1380;
                const expanded = e.scrollLeft;
                frameElement.width = width;
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                return [start, expanded, e.scrollLeft];
            }
            """;
        var positions = await scroller.EvaluateAsync<double[]>(bounce);
        Assert.True(positions[1] < positions[0]);
        Assert.InRange(positions[2], positions[0] - 1, positions[0] + 1);
        await scroller.EvaluateAsync("e => e.scrollLeft = 0");
        var manual = await scroller.EvaluateAsync<double[]>(bounce);
        Assert.InRange(manual[2], 0, 1);

        // Returning to the automatic position resumes following the latest day.
        await scroller.EvaluateAsync("(e, left) => e.scrollLeft = left", positions[0]);
        var resumed = await scroller.EvaluateAsync<double[]>(bounce);
        Assert.InRange(resumed[2], positions[0] - 1, positions[0] + 1);
    }

    private static async Task RouteCheckInWorkspaceAsync(IBrowserContext context, JsonObject state)
    {
        await context.AddInitScriptAsync("localStorage.setItem('lmxAccessToken','browser-token')");
        await context.RouteAsync("**/api/longevitymaxxing/state", r => FulfillJsonAsync(r, JsonSerializer.Serialize(BuildPublicState())));
        await context.RouteAsync("**/api/longevitymaxxing/participant", r => FulfillJsonAsync(r, state.ToJsonString()));
    }

    private static async Task<IPage> OpenCheckInWorkspaceAsync(IBrowserContext context, JsonObject? state = null, bool direct = false)
    {
        state ??= CheckInWorkspaceState();
        await RouteCheckInWorkspaceAsync(context, state);
        var page = await context.NewPageAsync();
        await page.GotoAsync(direct ? "/longevitymaxxing?token=browser-token&checkin=1" : "/longevitymaxxing");
        await page.Locator(".lmx-checkin-card").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        if (!direct && state["eligibleDays"]!.AsArray().Any(day => day!["existing"] is null))
            await page.Locator("#lmxCheckinDialogClose").ClickAsync();
        return page;
    }

    private static Task AnswerHabitAsync(ILocator form, string key, string answer) => form.Locator($".lmx-question[data-key='{key}'] .lmx-answer-option[data-answer='{answer}']").ClickAsync();
    private static async Task AnswerAllHabitsAsync(ILocator form)
    {
        foreach (var key in new[] { "sleep", "exercise", "nutrition", "vices" })
            await AnswerHabitAsync(form, key, "yes");
    }

    // For save and recovery setup, dispatch the real input changes in one browser call.
    // Interaction and layout tests still click or tap each answer on screen.
    private static Task FillHabitAnswersAsync(ILocator form, string answer = "yes") => form.EvaluateAsync("""
        (form, answer) => {
            for (const key of ['sleep', 'exercise', 'nutrition', 'vices']) {
                form.querySelector('.lmx-question[data-key="' + key + '"] .lmx-answer-option[data-answer="' + answer + '"] input').click();
            }
        }
        """, answer);

    private static Task AddCheckInPhotosAsync(ILocator form, params string[] names) => form.Locator("[data-note-photos]").EvaluateAsync("""
        (input, names) => {
            const bytes = Uint8Array.from(atob('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aWQAAAABJRU5ErkJggg=='), c => c.charCodeAt(0));
            const transfer = new DataTransfer();
            for (const name of names) transfer.items.add(new File([bytes], name, {type: name.endsWith('.png') ? 'image/png' : 'text/plain', lastModified: 123}));
            input.files = transfer.files;
            input.dispatchEvent(new Event('change', {bubbles:true}));
        }
        """, names);
}
