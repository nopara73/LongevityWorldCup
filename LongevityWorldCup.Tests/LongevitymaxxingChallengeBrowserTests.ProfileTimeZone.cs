using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    [Fact]
    public async Task ProfileTimeZone_RestoresEditedCheckInWhenItsDateBecomesEligibleAgain()
    {
        await using var context = await NewContextAsync(Browser, App, new() { TimezoneId = "Asia/Bangkok" });
        var state = CheckInWorkspaceState();
        state["participant"]!["timeZoneId"] = "Asia/Bangkok";
        var days = state["eligibleDays"]!.AsArray();
        days.RemoveAt(0);
        foreach (var day in days) day!["existing"] = SavedCheckIn("");
        var page = await OpenCheckInWorkspaceAsync(context, state);
        await page.RouteAsync("**/api/longevitymaxxing/edit", async route =>
        {
            var zone = JsonNode.Parse(route.Request.PostData!)!["timeZoneId"]!.GetValue<string>();
            var result = state.DeepClone();
            result["participant"]!["timeZoneId"] = zone;
            if (zone == "Pacific/Honolulu")
            {
                var earlier = result["eligibleDays"]!.AsArray();
                earlier.RemoveAt(1);
                earlier.Insert(0, new JsonObject
                {
                    ["challengeDay"] = 20, ["date"] = "2026-06-27", ["countsForScore"] = true, ["existing"] = SavedCheckIn("")
                });
            }
            await FulfillJsonAsync(route, result.ToJsonString());
        });

        async Task ChangeZoneAsync(string city, string zone)
        {
            await page.Locator("#lmxProfileTab").ClickAsync();
            await ChooseProfileTimeZoneAsync(page, city, zone);
            await page.Locator("#lmxSaveProfileButton").ClickAsync();
            await WaitForTimeZoneSaveAsync(page);
            await page.Locator("#lmxCheckinTab").ClickAsync();
        }

        await page.Locator("#lmxCheckinTab").ClickAsync();
        var latest = page.Locator(".lmx-checkin-switcher button[data-day='22']");
        await latest.ClickAsync();
        var form = page.Locator(".lmx-checkin-card");
        await AnswerHabitAsync(form, "sleep", "yes");
        await form.Locator("textarea").FillAsync("Morning walk");
        await AddCheckInPhotosAsync(form, "walk.png");
        await ChangeZoneAsync("Honolulu", "Pacific/Honolulu");
        await Assertions.Expect(latest).ToHaveCountAsync(0);
        await page.Locator(".lmx-checkin-switcher button[data-day='21']").ClickAsync();
        await Assertions.Expect(form.Locator("textarea")).ToHaveValueAsync("");
        await Assertions.Expect(form.Locator("[data-photo-previews] img")).ToHaveCountAsync(0);
        await ChangeZoneAsync("Bangkok", "Asia/Bangkok");
        await latest.ClickAsync();
        Assert.Equal("Morning walk", await form.Locator("textarea").InputValueAsync());
        await Assertions.Expect(form.Locator("[data-key='sleep'] input[value='2']")).ToBeCheckedAsync();
        await Assertions.Expect(form.Locator("[data-photo-previews] figcaption")).ToHaveTextAsync("walk.png");
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(1280, true)]
    public async Task ProfileTimeZone_ViewChangesKeepTheEditAndReturningToSavedValueClearsIt(int width, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        });
        var page = await OpenProfileWorkspaceAsync(context);
        var writes = 0;
        await page.RouteAsync("**/api/longevitymaxxing/edit", route =>
        {
            writes++;
            return FulfillJsonAsync(route, ProfileWorkspaceState().ToJsonString());
        });
        var save = page.Locator("#lmxSaveProfileButton");
        await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "true");
        await save.FocusAsync();
        await save.PressAsync("Enter");
        Assert.False(await ProfileExitGuardAsync(page));

        await ChooseProfileTimeZoneAsync(page, "London", "Europe/London");
        await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "false");
        Assert.True(await ProfileExitGuardAsync(page));
        await page.Locator("#lmxHomeTab").ClickAsync();
        await page.Locator("#lmxProfileTab").ClickAsync();
        await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync("Europe/London");
        await Assertions.Expect(page.Locator("#lmxEditTimeZoneButton")).ToContainTextAsync("London");
        await Assertions.Expect(page.Locator("#lmxEditStatus")).ToBeEmptyAsync();
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        var dialogs = 0;
        if (width == 390)
        {
            page.Dialog += async (_, dialog) => { dialogs++; Assert.Equal("beforeunload", dialog.Type); await dialog.DismissAsync(); };
            await Assert.ThrowsAsync<PlaywrightException>(() => page.GotoAsync("/about"));
            Assert.Equal(1, dialogs);
            await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync("Europe/London");
        }

        await ChooseProfileTimeZoneAsync(page, "UTC", "UTC");
        await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "true");
        Assert.False(await ProfileExitGuardAsync(page));
        Assert.Equal(0, writes);
        if (width == 390) { await page.GotoAsync("/about"); Assert.Equal(1, dialogs); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProfileTimeZone_OtherStateUpdatesKeepAnEditButRefreshAnUnchangedField(bool edit)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var state = DiscussionWorkspaceState();
        state["eligibleDays"] = new JsonArray();
        var page = await OpenProfileWorkspaceAsync(context, state);
        if (edit) await ChooseProfileTimeZoneAsync(page, "London", "Europe/London");
        var updated = state.DeepClone().AsObject();
        updated["participant"]!["timeZoneId"] = "Asia/Tokyo";
        await page.RouteAsync("**/api/longevitymaxxing/discussion/replies", route => FulfillReplyMutationAsync(route, updated.ToJsonString()));
        await page.Locator("#lmxHomeTab").ClickAsync();
        var thread = DiscussionThread(page, "p2", 22);
        await thread.Locator("[data-discussion-reply]").ClickAsync();
        await thread.Locator("textarea").FillAsync("A separate discussion reply.");
        await thread.Locator("[data-reply-submit]").ClickAsync();
        await Assertions.Expect(thread.Locator("[data-discussion-draft]")).ToHaveCountAsync(0);
        await page.Locator("#lmxProfileTab").ClickAsync();
        await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync(edit ? "Europe/London" : "Asia/Tokyo");
        await Assertions.Expect(page.Locator("#lmxSaveProfileButton")).ToHaveAttributeAsync("aria-disabled", edit ? "false" : "true");
        if (edit) await ChooseProfileTimeZoneAsync(page, "Tokyo", "Asia/Tokyo");
        Assert.False(await ProfileExitGuardAsync(page));
    }

    [Theory]
    [InlineData(1280, 720, false)]
    [InlineData(1280, 480, false)]
    [InlineData(390, 844, false)]
    [InlineData(1280, 720, true)]
    [InlineData(390, 844, true)]
    public async Task ProfileTimeZone_ClosingPickerKeepsTheNextPointerPressOnSave(int width, int height, bool openSearch)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, HasTouch = width == 390 && openSearch
        });
        var page = await OpenProfileWorkspaceAsync(context);
        var submissions = new List<string>();
        await page.RouteAsync("**/api/longevitymaxxing/edit", route =>
        {
            submissions.Add(JsonNode.Parse(route.Request.PostData!)!["timeZoneId"]!.GetValue<string>());
            return FulfillJsonAsync(route, ProfileWorkspaceState(timeZone: "Europe/London").ToJsonString());
        });
        await ChooseProfileTimeZoneAsync(page, "London", "Europe/London");
        await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync("Europe/London");
        if (openSearch)
        {
            await page.Locator("#lmxEditTimeZoneButton").ClickAsync();
            await page.Locator("#lmxEditTimeZoneSearch").FillAsync("Bangkok");
        }
        var save = page.Locator("#lmxSaveProfileButton");
        // A human press spans frames. Closing the in-flow picker must not move
        // this next action between pointerdown and pointerup.
        if (width == 390 && openSearch) await save.TapAsync();
        else await save.ClickAsync(new() { Delay = 150 });
        await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "true");
        await WaitForTimeZoneSaveAsync(page);
        Assert.Equal(new[] { "Europe/London" }, submissions);
        Assert.False(await ProfileExitGuardAsync(page));
    }

    [Fact]
    public async Task ProfileTimeZone_SaveResponseKeepsAnOpenSearchAndItsFocus()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenProfileWorkspaceAsync(context);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/longevitymaxxing/edit", async route =>
        {
            started.TrySetResult(); await gate.Task;
            await FulfillJsonAsync(route, ProfileWorkspaceState(timeZone: "Europe/London").ToJsonString());
        });
        try
        {
            await ChooseProfileTimeZoneAsync(page, "London", "Europe/London");
            await page.Locator("#lmxSaveProfileButton").ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await page.Locator("#lmxEditTimeZoneButton").ClickAsync();
            var search = page.Locator("#lmxEditTimeZoneSearch");
            await search.FillAsync("Bangkok");
            gate.TrySetResult();
            await WaitForTimeZoneSaveAsync(page);
            await Assertions.Expect(search).ToHaveValueAsync("Bangkok");
            await Assertions.Expect(search).ToBeFocusedAsync();
            await Assertions.Expect(page.Locator("#lmxEditTimeZoneButton")).ToHaveAttributeAsync("aria-expanded", "true");
            await search.PressAsync("ArrowDown");
            await search.PressAsync("Enter");
            await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync("Asia/Bangkok");
            await Assertions.Expect(page.Locator("#lmxSaveProfileButton")).ToHaveAttributeAsync("aria-disabled", "false");
        }
        finally { gate.TrySetResult(); }
    }

    [Theory]
    [InlineData("Bangkok", "Asia/Bangkok")]
    [InlineData("UTC", "UTC")]
    public async Task ProfileTimeZone_LateSaveKeepsTheLaterEditAndAcceptsAuthoritativeState(string query, string laterZone)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 } });
        var page = await OpenProfileWorkspaceAsync(context);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var submissions = new List<string>();
        await page.RouteAsync("**/api/longevitymaxxing/edit", async route =>
        {
            var payload = JsonNode.Parse(route.Request.PostData!)!;
            Assert.Equal("browser-token", payload["accessToken"]!.GetValue<string>());
            var zone = payload["timeZoneId"]!.GetValue<string>();
            submissions.Add(zone);
            if (submissions.Count == 1) { started.TrySetResult(); await gate.Task; }
            var response = ProfileWorkspaceState(timeZone: zone);
            response["participant"]!["displayName"] = "Updated participant";
            response["eligibleDays"] = new JsonArray(new JsonObject
            {
                ["challengeDay"] = 23, ["date"] = "2026-06-30", ["countsForScore"] = true,
                ["existing"] = JsonSerializer.SerializeToNode(SavedCheckIn(""))
            });
            await FulfillJsonAsync(route, response.ToJsonString());
        });
        try
        {
            await ChooseProfileTimeZoneAsync(page, "London", "Europe/London");
            var save = page.Locator("#lmxSaveProfileButton");
            await save.FocusAsync();
            await save.PressAsync("Enter");
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Assertions.Expect(save).ToBeFocusedAsync();
            await save.PressAsync("Enter");
            Assert.Single(submissions);
            await save.Locator(".lwc-wait-fill").WaitForAsync(new() { State = WaitForSelectorState.Attached });
            await save.EvaluateAsync("e => window.pendingZoneFill = e.querySelector('.lwc-wait-fill')");
            await ChooseProfileTimeZoneAsync(page, query, laterZone);
            Assert.True(await save.EvaluateAsync<bool>("e => e.querySelector('.lwc-wait-fill') === window.pendingZoneFill"));
            Assert.True(await ProfileExitGuardAsync(page));
            await page.Locator("#lmxProfilePictureButton").FocusAsync();
            gate.TrySetResult();
            await WaitForTimeZoneSaveAsync(page);
            await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync(laterZone);
            await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "false");
            await Assertions.Expect(page.Locator("#lmxProfilePictureButton")).ToBeFocusedAsync();
            await Assertions.Expect(page.Locator("#lmxProfileIdentity")).ToContainTextAsync("Updated participant");
            await Assertions.Expect(page.Locator("#lmxCheckinList form")).ToHaveAttributeAsync("data-day", "23");
            Assert.True(await ProfileExitGuardAsync(page));
            await page.Locator("#lmxHomeTab").ClickAsync();
            await page.Locator("#lmxProfileTab").ClickAsync();
            await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync(laterZone);

            await save.ClickAsync();
            await WaitForTimeZoneSaveAsync(page);
            await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "true");
            await Assertions.Expect(save).ToBeFocusedAsync();
            Assert.False(await ProfileExitGuardAsync(page));
            Assert.Equal(new[] { "Europe/London", laterZone }, submissions);
        }
        finally { gate.TrySetResult(); }
    }

    [Theory]
    [InlineData("http", false)]
    [InlineData("network", true)]
    [InlineData("gateway", false)]
    [InlineData("unchanged", false)]
    public async Task ProfileTimeZone_FailureRetainsTheSelectionAndRetryUsesTheCurrentEdit(string failure, bool replace)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenProfileWorkspaceAsync(context);
        var submissions = new List<string>();
        await page.RouteAsync("**/api/longevitymaxxing/edit", async route =>
        {
            var zone = JsonNode.Parse(route.Request.PostData!)!["timeZoneId"]!.GetValue<string>();
            submissions.Add(zone);
            if (submissions.Count > 1) await FulfillJsonAsync(route, ProfileWorkspaceState(timeZone: zone).ToJsonString());
            else if (failure == "unchanged") await FulfillJsonAsync(route, ProfileWorkspaceState().ToJsonString());
            else if (failure == "network") await route.AbortAsync();
            else await route.FulfillAsync(new()
            {
                Status = 503, ContentType = failure == "gateway" ? "text/html" : "application/json",
                Body = failure == "gateway" ? "<h1>Unavailable</h1>" : "{\"error\":\"Please try again.\"}"
            });
        });
        await ChooseProfileTimeZoneAsync(page, "London", "Europe/London");
        var save = page.Locator("#lmxSaveProfileButton");
        await save.ClickAsync();
        await Assertions.Expect(save).ToHaveTextAsync("Retry");
        await Assertions.Expect(save).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lmxEditStatus")).Not.ToBeEmptyAsync();
        await page.Locator("#lmxHomeTab").ClickAsync();
        await page.Locator("#lmxProfileTab").ClickAsync();
        await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync("Europe/London");
        await Assertions.Expect(save).ToHaveTextAsync("Retry");
        if (replace)
        {
            await ChooseProfileTimeZoneAsync(page, "Bangkok", "Asia/Bangkok");
            await Assertions.Expect(page.Locator("#lmxEditStatus")).ToBeEmptyAsync();
        }
        await save.ClickAsync();
        await WaitForTimeZoneSaveAsync(page);
        await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "true");
        Assert.False(await ProfileExitGuardAsync(page));
        Assert.Equal(new[] { "Europe/London", replace ? "Asia/Bangkok" : "Europe/London" }, submissions);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("gateway")]
    public async Task ProfileTimeZone_RevertingDuringALostResponseRemainsRetryableUntilConfirmed(string failure)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenProfileWorkspaceAsync(context);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var submissions = new List<string>();
        var savedZone = "UTC";
        await page.RouteAsync("**/api/longevitymaxxing/edit", async route =>
        {
            var zone = JsonNode.Parse(route.Request.PostData!)!["timeZoneId"]!.GetValue<string>();
            submissions.Add(zone);
            if (submissions.Count == 1) { started.TrySetResult(); await gate.Task; }
            // The endpoint commits before it builds its response. Model a lost
            // response after that write, rather than a definitely rejected edit.
            savedZone = zone;
            if (submissions.Count > 1) await FulfillJsonAsync(route, ProfileWorkspaceState(timeZone: savedZone).ToJsonString());
            else if (failure == "network") await route.AbortAsync();
            else await route.FulfillAsync(new() { Status = 503, ContentType = "text/html", Body = "<h1>Unavailable</h1>" });
        });
        try
        {
            await ChooseProfileTimeZoneAsync(page, "London", "Europe/London");
            await page.Locator("#lmxSaveProfileButton").ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await ChooseProfileTimeZoneAsync(page, "UTC", "UTC");
            Assert.True(await ProfileExitGuardAsync(page));
            await page.Locator("#lmxHomeTab").ClickAsync();
            gate.TrySetResult();
            var save = page.Locator("#lmxSaveProfileButton");
            await Assertions.Expect(save).ToHaveTextAsync("Retry");
            Assert.Equal("Europe/London", savedZone);
            await Assertions.Expect(page.Locator("#lmxHomeTab")).ToBeFocusedAsync();
            await page.Locator("#lmxProfileTab").ClickAsync();
            await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync("UTC");
            await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "false");
            Assert.True(await ProfileExitGuardAsync(page));
            await ChooseProfileTimeZoneAsync(page, "Bangkok", "Asia/Bangkok");
            await ChooseProfileTimeZoneAsync(page, "UTC", "UTC");
            await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "false");
            Assert.True(await ProfileExitGuardAsync(page));
            await save.ClickAsync();
            await WaitForTimeZoneSaveAsync(page);
            await Assertions.Expect(save).ToHaveAttributeAsync("aria-disabled", "true");
            Assert.False(await ProfileExitGuardAsync(page));
            Assert.Equal("UTC", savedZone);
            Assert.Equal(new[] { "Europe/London", "UTC" }, submissions);
        }
        finally { gate.TrySetResult(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProfileTimeZone_WrongParticipantResponseCannotReplaceTheCurrentProfile(bool concurrentCheckIn)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var state = concurrentCheckIn ? CheckInWorkspaceState() : ProfileWorkspaceState();
        foreach (var day in state["eligibleDays"]!.AsArray()) day!["existing"] = SavedCheckIn("");
        var page = await OpenProfileWorkspaceAsync(context, state);
        var wrong = state.DeepClone().AsObject();
        wrong["participant"]!["timeZoneId"] = "Asia/Tokyo";
        wrong["participant"]!["id"] = "someone-else";
        wrong["participant"]!["displayName"] = "Different participant";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/longevitymaxxing/edit", async route =>
        {
            started.TrySetResult();
            if (concurrentCheckIn) await release.Task;
            await FulfillJsonAsync(route, wrong.ToJsonString());
        });
        await page.RouteAsync("**/api/longevitymaxxing/check-in", async route =>
        {
            state["eligibleDays"]![0]!["existing"] = SavedCheckIn("", 2);
            await FulfillJsonAsync(route, state.ToJsonString());
        });
        try
        {
            await ChooseProfileTimeZoneAsync(page, "London", "Europe/London");
            await page.Locator("#lmxSaveProfileButton").ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (concurrentCheckIn)
            {
                await page.Locator("#lmxCheckinTab").ClickAsync();
                await page.Locator(".lmx-checkin-switcher button[data-day='17']").ClickAsync();
                var form = page.Locator(".lmx-checkin-card");
                await AnswerAllHabitsAsync(form);
                await form.Locator("button[type='submit']").ClickAsync();
                await Assertions.Expect(page.Locator(".lmx-checkin-switcher button[data-day='17'] em")).ToHaveTextAsync("Saved");
                await page.Locator("#lmxProfileTab").ClickAsync();
            }
            release.TrySetResult();
            await Assertions.Expect(page.Locator("#lmxSaveProfileButton")).ToHaveTextAsync("Retry");
            await Assertions.Expect(page.Locator("#lmxProfileIdentity")).ToContainTextAsync("Browser Tester");
            await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync("Europe/London");
            Assert.True(await ProfileExitGuardAsync(page));
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task ProfileTimeZone_SavedAliasesDoNotCreateAFalseUnsavedEdit()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenProfileWorkspaceAsync(context, ProfileWorkspaceState(timeZone: "Asia/Calcutta"));
        await Assertions.Expect(page.Locator("#lmxEditTimeZone")).ToHaveValueAsync("Asia/Kolkata");
        await Assertions.Expect(page.Locator("#lmxSaveProfileButton")).ToHaveAttributeAsync("aria-disabled", "true");
        Assert.False(await ProfileExitGuardAsync(page));
    }

    private static async Task ChooseProfileTimeZoneAsync(IPage page, string query, string zone)
    {
        await page.Locator("#lmxEditTimeZoneButton").ClickAsync();
        await page.Locator("#lmxEditTimeZoneSearch").FillAsync(query);
        await page.Locator($"#lmxEditForm [data-time-zone='{zone}']").ClickAsync();
    }

    private static async Task WaitForTimeZoneSaveAsync(IPage page)
    {
        await Assertions.Expect(page.Locator("#lmxSaveProfileButton")).Not.ToHaveAttributeAsync("aria-busy", "true");
        await Assertions.Expect(page.Locator("#lmxEditStatus")).ToBeEmptyAsync();
    }

    private static Task<bool> ProfileExitGuardAsync(IPage page) => page.EvaluateAsync<bool>("""
        () => { const event = new Event('beforeunload', { cancelable: true }); window.dispatchEvent(event); return event.defaultPrevented; }
        """);
}
