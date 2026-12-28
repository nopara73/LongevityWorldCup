using System.Text.Json;
using Microsoft.Playwright;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;
using Xunit.Abstractions;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ProfileDraftBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture,
    ITestOutputHelper output) : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Fact]
    public async Task OneTapDashboard_PreviewsOnlyTheConfirmedAthleteAndTheirEdits()
    {
        await using var context = await CreateContextAsync(390);
        var athletes = new[]
        {
            new { Name = "Alex Morgan", Flag = "United Kingdom", Why = "Climb higher.", Division = "Open", ProfilePic = "/assets/favicon-512x512.png", Biomarkers = Array.Empty<object>() },
            new { Name = "Avery West", Flag = "Canada", Why = "Hike farther.", Division = "Open", ProfilePic = "/assets/favicon-512x512.png", Biomarkers = Array.Empty<object>() }
        };
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new() { Json = athletes }));
        await context.RouteAsync("**/api/data/athletes/selected?name=*", route => route.FulfillAsync(new()
        {
            Json = athletes.Where(a => new Uri(route.Request.Url).Query == "?name=" + Uri.EscapeDataString(a.Name)).ToArray()
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/play");
        await Assertions.Expect(page.Locator(".play-crest-portrait")).ToHaveAttributeAsync("data-athlete", "Alex Morgan");
        await page.Locator("#continueGameBtn").PressAsync("Enter");
        var edit = page.Locator("[data-dashboard-destination='/edit-profile']");
        var quote = page.Locator(".edit-profile-quote");
        await Assertions.Expect(edit).ToBeFocusedAsync();
        await edit.PressAsync("Enter");
        await Assertions.Expect(quote).ToHaveTextAsync("Climb higher.");
        await page.Locator("#whyDisplayInput").FillAsync("Climb together.");
        await page.Locator("button.back-button").ClickAsync();
        await edit.ClickAsync();
        await Assertions.Expect(quote).ToHaveTextAsync("Climb together.");
        await page.GoBackAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Change athlete" }).ClickAsync();
        await page.Locator("#playAthleteInput").FillAsync("Avery");
        await page.GetByRole(AriaRole.Option, new() { Name = "Avery West" }).ClickAsync();
        await page.Locator("#playConfirmAthleteBtn").ClickAsync();
        await Assertions.Expect(page.Locator("#athleteDashboardTitle")).ToHaveTextAsync("Avery West");
        await edit.ClickAsync();
        await Assertions.Expect(page.Locator("#character-title")).ToHaveTextAsync("Avery West");
        await Assertions.Expect(page.Locator(".edit-profile-flag .fi-ca")).ToBeVisibleAsync();
        await Assertions.Expect(quote).ToHaveTextAsync("Hike farther.");
        await Assertions.Expect(page.Locator("#submitButton")).ToBeDisabledAsync();
    }

    [Fact]
    public async Task CachedDashboardAndEditor_FollowTheCurrentTabAfterSwitchingAthletes()
    {
        await using var context = await CreateContextAsync(390);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/dashboard");
        var title = page.Locator("#athleteDashboardTitle");
        await Assertions.Expect(title).ToHaveTextAsync("Alex Morgan");
        await page.EvaluateAsync("""
            () => {
                dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
                const alex = JSON.parse(sessionStorage.selectedAthlete);
                window.persistSelectedAthlete({ ...alex, Name: 'Avery West', DisplayName: 'Avery West', Why: 'Hike farther.' });
                dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
            }
            """);
        await Assertions.Expect(title).ToHaveTextAsync("Avery West");
        await page.Locator("[data-dashboard-destination='/edit-profile']").ClickAsync();
        var quote = page.Locator(".edit-profile-quote");
        await Assertions.Expect(quote).ToHaveTextAsync("Hike farther.");
        await page.Locator("#whyDisplayInput").FillAsync("Avery's draft");
        // The outgoing editor can still receive a blur while its replacement loads.
        await page.Locator("#mediaContactInput").FocusAsync();
        await page.EvaluateAsync("""
            () => {
                dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
                const avery = JSON.parse(sessionStorage.selectedAthlete);
                window.persistSelectedAthlete({ ...avery, Name: 'Alex Morgan', DisplayName: 'Alex Morgan' });
                sessionStorage.tempAthlete = JSON.stringify({ Name: 'Alex Morgan', Why: 'Climb together.', Flag: 'Canada' });
                dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
                document.activeElement.blur();
            }
            """);
        await Assertions.Expect(page.Locator("#character-title")).ToHaveTextAsync("Alex Morgan");
        await Assertions.Expect(quote).ToHaveTextAsync("Climb together.");
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync("Climb together.");
        await Assertions.Expect(page.Locator("#flagDisplayInput")).ToHaveValueAsync("Canada");
    }

    [Fact]
    public async Task ProfilePreview_FollowsPicksTypingResetAndUndoWithoutRenderingAnUnchangedFlag()
    {
        await using var context = await CreateContextAsync(390);
        await context.RouteAsync("**/api/data/flags", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """["Canada","United Kingdom"]"""
        }));
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = "[]"
        }));
        var page = await OpenEditorAsync(context);
        var quote = page.Locator(".edit-profile-quote");
        var flag = page.Locator("#flagDisplayInput");
        var motivation = page.Locator("#whyDisplayInput");
        const string original = "Training for a longer, healthier life.";
        await Assertions.Expect(quote).ToHaveTextAsync(original);
        await flag.FillAsync("Can");
        await page.GetByRole(AriaRole.Option, new() { Name = "Canada" }).ClickAsync();
        await Assertions.Expect(page.Locator(".edit-profile-flag .fi-ca")).ToBeVisibleAsync();
        await page.EvaluateAsync("""
            () => {
                const render = window.LwcFlags.renderFlagIcon;
                window.flagRenders = 0;
                window.LwcFlags.renderFlagIcon = (...args) => {
                    window.flagRenders++;
                    return render(...args);
                };
            }
            """);
        await motivation.FillAsync("More hikes");
        await Assertions.Expect(quote).ToHaveTextAsync("More hikes");
        await page.Locator("#personalLinkInput").FillAsync("https://example.com/hike");
        Assert.Equal(0, await page.EvaluateAsync<int>("window.flagRenders"));
        Assert.True(await quote.EvaluateAsync<bool>("q => q.scrollHeight <= q.clientHeight + 1"));

        await page.Locator("#resetProfileDraftButton").ClickAsync();
        await Assertions.Expect(quote).ToHaveTextAsync(original);
        await Assertions.Expect(page.Locator(".edit-profile-flag .fi-gb")).ToBeVisibleAsync();
        await page.Locator("#undoProfileDraftButton").ClickAsync();
        await Assertions.Expect(quote).ToHaveTextAsync("More hikes");
        await Assertions.Expect(page.Locator(".edit-profile-flag .fi-ca")).ToBeVisibleAsync();
        await flag.FillAsync("Cyberspace");
        var tile = page.Locator(".edit-profile-flag .fi-cyberspace");
        await Assertions.Expect(tile).ToHaveCSSAsync("background-image", new System.Text.RegularExpressions.Regex(@"/assets/flags/cyberspace\.svg\?v=[a-f0-9]{16}"));
        await Assertions.Expect(tile).ToHaveCSSAsync("opacity", "1");
        // A white margin separates the dashed line from the portrait, even at preview size.
        using var artwork = Image.Load<Rgba32>(await tile.ScreenshotAsync());
        FlagFieldBrowserTests.AssertFreeFlag(artwork);
        var columns = Enumerable.Range(artwork.Width / 4, artwork.Width / 2);
        Assert.All(columns, x => Assert.Equal(new Rgba32(255, 255, 255), artwork[x, 0]));
        Assert.Contains(Enumerable.Range(1, artwork.Height / 5), y =>
            columns.Any(x => artwork[x, y].R < 220) && columns.Any(x => artwork[x, y].R > 245));
        await motivation.FillAsync("");
        await flag.FillAsync("Neverland");
        await Assertions.Expect(quote).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".edit-profile-flag")).ToBeHiddenAsync();
        await page.Locator("#restoreFlagBtn").ClickAsync();
        await page.Locator("#restoreWhyDisplayBtn").ClickAsync();
        await Assertions.Expect(quote).ToHaveTextAsync(original);
        await Assertions.Expect(page.Locator(".edit-profile-flag .fi-gb")).ToBeVisibleAsync();
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        Assert.True(await page.Locator(".edit-profile-flag").EvaluateAsync<bool>(
            "flag => flag.scrollHeight <= flag.clientHeight + 1 && flag.scrollWidth <= flag.clientWidth + 1"));
    }

    [Fact]
    public async Task TypingWithACroppedPortraitKeepsWritesSmallAndRestoresTheWholeDraft()
    {
        await using var context = await CreateContextAsync(390);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/health");
        // Seed a legacy draft before opening the editor. A pending division response
        // in an already-open editor can overwrite session storage with its current form.
        await page.EvaluateAsync("""
            () => {
                const png = document.createElement('canvas').toDataURL().split(',')[1];
                const draft = JSON.parse(sessionStorage.getItem('selectedAthlete'));
                draft.ProfilePic = 'data:image/png;base64,' + btoa(atob(png) + '\0'.repeat(900 * 1024));
                sessionStorage.setItem('tempAthlete', JSON.stringify(draft));
            }
            """);
        await page.GotoAsync("/edit-profile");
        await Assertions.Expect(page.Locator("#resetProfileDraftButton")).ToBeVisibleAsync();
        var image = page.Locator(".illustration");
        var portrait = await image.GetAttributeAsync("data-profile-pic-value");
        Assert.True(portrait?.Length > 1_200_000);
        await page.EvaluateAsync("""
            () => {
                window.draftWriteSizes = [];
                const set = Storage.prototype.setItem;
                Storage.prototype.setItem = function(key, value) {
                    if (this === sessionStorage) window.draftWriteSizes.push(value.length);
                    return set.call(this, key, value);
                };
            }
            """);
        var why = page.Locator("#whyDisplayInput");
        await why.FillAsync("");
        await why.PressSequentiallyAsync("Twelve edits");
        var sizes = await page.EvaluateAsync<int[]>("window.draftWriteSizes");
        Assert.NotEmpty(sizes);
        output.WriteLine($"{sizes.Length} writes, {sizes.Sum()} characters total, largest {sizes.Max()}.");
        Assert.True(sizes.Max() < 4096, $"Typing rewrote {sizes.Max():N0} characters in one storage operation.");

        await page.EvaluateAsync("""
            () => {
                const selected = JSON.parse(sessionStorage.getItem('selectedAthlete'));
                selected.DisplayName = 'Alex Morgan Sr.';
                sessionStorage.setItem('selectedAthlete', JSON.stringify(selected));
            }
            """);
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#character-title")).ToHaveTextAsync("Alex Morgan Sr.");
        await Assertions.Expect(why).ToHaveValueAsync("Twelve edits");
        Assert.True(portrait == await image.GetAttributeAsync("data-profile-pic-value"));
        await page.Locator("#resetProfileDraftButton").ClickAsync();
        await Assertions.Expect(page.Locator("#submitButton")).ToBeDisabledAsync();
        await page.Locator("#undoProfileDraftButton").ClickAsync();
        await page.ReloadAsync();
        await Assertions.Expect(why).ToHaveValueAsync("Twelve edits");
        Assert.True(portrait == await image.GetAttributeAsync("data-profile-pic-value"));
    }

    [Theory]
    [InlineData(320, true)]
    [InlineData(1280, false)]
    public async Task ReturningToDraft_RestoresEditsWithoutRoutineStatusMessages(int width, bool dark)
    {
        await using var context = await CreateContextAsync(width, dark);
        var page = await OpenEditorAsync(context);
        await page.Locator("#personalLinkInput").FillAsync("example.com/alex");
        await page.Locator("#whyDisplayInput").FillAsync("More healthy years with my family.");
        await page.Locator(".back-button").ClickAsync();
        await page.WaitForURLAsync("**/dashboard");
        await page.GotoAsync("/edit-profile");
        await Assertions.Expect(page.Locator("#personalLinkInput")).ToHaveValueAsync("https://example.com/alex");
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync("More healthy years with my family.");
        await Assertions.Expect(page.Locator("#profileDraftStatus")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#resetProfileDraftButton")).ToBeVisibleAsync();
        await page.Locator("#restorePersonalLinkBtn").ClickAsync();
        await Assertions.Expect(page.Locator("#personalLinkInput")).ToHaveValueAsync("https://example.com");
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync("More healthy years with my family.");
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
    }

    [Fact]
    public async Task ResetAndUndo_RestoreAllDraftValuesAndValidationWithoutSubmitting()
    {
        await using var context = await CreateContextAsync(390);
        var page = await OpenEditorAsync(context);
        // Seed the next document so the current editor's late division response
        // cannot overwrite the fixture with its still-unchanged profile.
        await page.AddInitScriptAsync("""
            { const draft = JSON.parse(sessionStorage.getItem('selectedAthlete'));
                draft.ProfilePic = '/assets/content-images/play-athlete-placeholder.webp';
                sessionStorage.setItem('tempAthlete', JSON.stringify(draft)); }
            """);
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#resetProfileDraftButton")).ToBeVisibleAsync();
        await page.Locator("#divisionDisplaySelect").SelectOptionAsync("Open");
        await page.Locator("#flagDisplayInput").FillAsync("?");
        await page.Locator("#personalLinkInput").FillAsync("");
        await page.Locator("#mediaContactInput").FillAsync("@alex");
        await page.Locator("#whyDisplayInput").FillAsync("A different motivation.");
        await page.Locator("#resetProfileDraftButton").ClickAsync();
        await Assertions.Expect(page.Locator("#undoProfileDraftButton")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#submitButton")).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator("#flagDisplayInput")).ToHaveValueAsync("United Kingdom");
        await Assertions.Expect(page.Locator(".illustration")).ToHaveAttributeAsync("src", "/assets/content-images/play-athlete-placeholder.jpg");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('tempAthlete')"));
        await page.Locator("#undoProfileDraftButton").PressAsync("Enter");
        await Assertions.Expect(page.Locator("#resetProfileDraftButton")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#flagDisplayInput")).ToHaveValueAsync("?");
        await Assertions.Expect(page.Locator("#flagDisplayInput")).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.Locator("#personalLinkInput")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator("#divisionDisplaySelect")).ToHaveValueAsync("Open");
        await Assertions.Expect(page.Locator("#mediaContactInput")).ToHaveValueAsync("@alex");
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync("A different motivation.");
        // The fallback uses its current asset version; the raw draft still
        // round-trips independently of that presentation URL.
        await Assertions.Expect(page.Locator(".illustration")).ToHaveAttributeAsync("data-profile-pic-value", "/assets/content-images/play-athlete-placeholder.webp");
        var placeholderUrl = await page.Locator("meta[name='lwc-athlete-placeholder']").GetAttributeAsync("content");
        await Assertions.Expect(page.Locator(".illustration")).ToHaveAttributeAsync("src", placeholderUrl!);
        await page.Locator("#resetProfileDraftButton").ClickAsync();
        await page.Locator("#whyDisplayInput").FillAsync("Start a new draft.");
        await Assertions.Expect(page.Locator("#undoProfileDraftButton")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#submitButton")).ToBeEnabledAsync();
    }

    [Fact]
    public async Task DirectEntry_IgnoresAnotherAthletesDraft()
    {
        await using var context = await CreateContextAsync(390);
        var page = await OpenEditorAsync(context);
        var recoveries = 0;
        await context.RouteAsync("**/api/application/submission-status", async route =>
        {
            recoveries++;
            await route.FulfillAsync(new() { ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}""" });
        });
        await page.EvaluateAsync("""
            () => { const draft = JSON.parse(sessionStorage.getItem('selectedAthlete'));
                draft.Name = 'Another Athlete'; draft.DisplayName = 'Another Athlete'; draft.PortraitRevision = 'old-photo';
                sessionStorage.setItem('tempAthlete', JSON.stringify(draft));
                sessionStorage.setItem('tempAthleteEdits', JSON.stringify({Name:draft.Name, PortraitRevision:draft.PortraitRevision, Why:'Someone else'}));
                window.rememberPendingApplicationSubmission({submissionId:'another-athlete-request', payloadFingerprint:'other-draft',
                    submissionKind:'edit-request', applicantName:draft.Name}); }
            """);
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#character-title")).ToHaveTextAsync("Alex Morgan");
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync("Training for a longer, healthier life.");
        await Assertions.Expect(page.Locator("#submitButton")).ToBeDisabledAsync();
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('tempAthlete')"));
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('tempAthleteEdits')"));
        Assert.Equal(0, recoveries);
    }

    [Fact]
    public async Task ResetBeforeBlurValidation_UndoRestoresTheInvalidFieldFeedback()
    {
        await using var context = await CreateContextAsync(390);
        var page = await OpenEditorAsync(context);
        await page.Locator("#whyDisplayInput").FillAsync("");
        await page.Locator("#resetProfileDraftButton").ClickAsync();
        await page.Locator("#undoProfileDraftButton").ClickAsync();
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.Locator("#whyDisplayInputError")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CleanupFailure_DoesNotOfferAnAcceptedDraftForResubmission(bool blockReplacement)
    {
        await using var context = await CreateContextAsync(390);
        var page = await OpenEditorAsync(context);
        var submissions = 0;
        var recoveries = 0;
        await context.RouteAsync("**/api/application/application", async route =>
        {
            submissions++;
            await page.EvaluateAsync("""
                blockReplacement => {
                    const remove = Storage.prototype.removeItem, set = Storage.prototype.setItem;
                    Storage.prototype.removeItem = function(key) {
                        if (key === 'tempAthlete') throw new DOMException('Storage blocked', 'SecurityError');
                        return remove.call(this, key);
                    };
                    Storage.prototype.setItem = function(key, value) {
                        if (blockReplacement && key === 'tempAthlete') throw new DOMException('Storage blocked', 'SecurityError');
                        return set.call(this, key, value);
                    };
                }
                """, blockReplacement);
            await route.FulfillAsync(new() { ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}""" });
        });
        await context.RouteAsync("**/api/application/submission-status", async route =>
        {
            recoveries++;
            await route.FulfillAsync(new() { ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}""" });
        });
        await page.Locator("#whyDisplayInput").FillAsync("This change was accepted.");
        await page.Locator("#submitButton").ClickAsync();
        await Assertions.Expect(page.Locator("#custom-alert")).ToContainTextAsync("Change request submitted!");
        if (blockReplacement)
            Assert.True(await page.EvaluateAsync<bool>("Boolean(window.getPendingApplicationSubmission('edit-request'))"));
        else
            Assert.True(await page.EvaluateAsync<bool>("JSON.parse(sessionStorage.getItem('tempAthlete')) === null"));
        await page.ReloadAsync();
        if (blockReplacement)
            await Assertions.Expect(page.Locator("#custom-alert")).ToContainTextAsync("Change request submitted!");
        else
            await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync("Training for a longer, healthier life.");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('tempAthlete')"));
        Assert.False(await page.EvaluateAsync<bool>("Boolean(window.getPendingApplicationSubmission('edit-request'))"));
        Assert.Equal(blockReplacement ? 1 : 0, recoveries);
        Assert.Equal(1, submissions);
    }

    [Fact]
    public async Task FailedPortraitReplacementKeepsTheLastSavedPortraitAndTextTogether()
    {
        await using var context = await CreateContextAsync(1280);
        var page = await OpenEditorAsync(context);
        var image = page.Locator(".illustration");
        var original = await image.GetAttributeAsync("data-profile-pic-value");
        var png = await page.EvaluateAsync<string>("document.createElement('canvas').toDataURL().split(',')[1]");
        await page.Locator("#profilePicInputModal").SetInputFilesAsync(new FilePayload
        {
            Name = "portrait.png", MimeType = "image/png", Buffer = Convert.FromBase64String(png)
        });
        await page.Locator("#changeProfileCropButton").ClickAsync();
        var restore = page.Locator("#restoreProfilePicButton");
        await Assertions.Expect(restore).ToBeVisibleAsync();
        var savedPortrait = await image.GetAttributeAsync("data-profile-pic-value");
        Assert.StartsWith("data:image/", savedPortrait);
        var why = page.Locator("#whyDisplayInput");
        await why.FillAsync("Keep this edit with my portrait.");
        await page.EvaluateAsync("""
            () => {
                const set = Storage.prototype.setItem;
                Storage.prototype.setItem = function(key, value) {
                    if (this === sessionStorage && key === 'tempAthlete') throw new DOMException('Storage full', 'QuotaExceededError');
                    return set.call(this, key, value);
                };
            }
            """);
        await restore.ClickAsync();
        await Assertions.Expect(page.Locator("#profileDraftStatus")).ToContainTextAsync("could not be saved");
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        await page.ReloadAsync();
        await Assertions.Expect(why).ToHaveValueAsync("Keep this edit with my portrait.");
        Assert.True(savedPortrait == await image.GetAttributeAsync("data-profile-pic-value"));

        await restore.ClickAsync();
        await page.ReloadAsync();
        await Assertions.Expect(why).ToHaveValueAsync("Keep this edit with my portrait.");
        Assert.Equal(original, await image.GetAttributeAsync("data-profile-pic-value"));
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('tempAthleteEdits')"));
    }

    [Fact]
    public async Task FailedDraftStorage_ExplainsTheFailureAndProtectsNavigation()
    {
        await using var context = await CreateContextAsync(390);
        var page = await OpenEditorAsync(context);
        await page.EvaluateAsync("""
            () => { const originalSet = Storage.prototype.setItem;
                Storage.prototype.setItem = function(key, value) {
                    if (key === 'tempAthlete') throw new DOMException('Storage full', 'QuotaExceededError');
                    return originalSet.call(this, key, value); }; }
            """);
        await page.Locator("#whyDisplayInput").ClickAsync();
        await page.Locator("#whyDisplayInput").FillAsync("Do not lose this draft.");
        await Assertions.Expect(page.Locator("#profileDraftStatus")).ToContainTextAsync("could not be saved");
        var dialogs = 0;
        page.Dialog += async (_, dialog) => { dialogs++; Assert.Equal("beforeunload", dialog.Type); await dialog.DismissAsync(); };
        await Assert.ThrowsAsync<PlaywrightException>(() => page.GotoAsync("/dashboard"));
        Assert.Equal(1, dialogs);
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync("Do not lose this draft.");
        await page.Locator("#resetProfileDraftButton").ClickAsync();
        await page.GotoAsync("/dashboard");
        Assert.Equal(1, dialogs);
    }

    [Fact]
    public async Task ProfileEdit_DoesNotAdoptAnotherAthletesReviewEmail()
    {
        await using var context = await CreateContextAsync(390);
        await context.RouteAsync("**/api/application/application", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}"""
        }));
        var page = await OpenEditorAsync(context);
        await page.EvaluateAsync("""
            () => {
                const athlete = JSON.parse(sessionStorage.selectedAthlete);
                athlete.MediaContact = 'press@example.test';
                localStorage.setItem('contactEmailFor:' + athlete.Name, athlete.MediaContact);
                sessionStorage.selectedAthlete = JSON.stringify(athlete);
            }
            """);
        await page.ReloadAsync();
        await page.Locator("#whyDisplayInput").FillAsync("More time with my family.");
        await page.EvaluateAsync("localStorage.setItem('contactEmail', 'other@example.test')");
        var request = await page.RunAndWaitForRequestAsync(() => page.Locator("#submitButton").ClickAsync(), "**/api/application/application");
        using var payload = JsonDocument.Parse(request.PostData!);
        Assert.Null(payload.RootElement.GetProperty("accountEmail").GetString());
        await page.Locator("#custom-alert-close").ClickAsync();
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("the email address you provided");
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('accountEmailFor:Alex Morgan')"));
    }

    [Fact]
    public async Task UnconfirmedSubmission_KeepsTheProfileDraftAndAllowsRetry()
    {
        await using var context = await CreateContextAsync(390);
        await context.RouteAsync("**/api/application/application", route =>
            route.FulfillAsync(new() { ContentType = "application/json", Body = "{}" }));
        await context.RouteAsync("**/api/application/submission-status", route =>
            route.FulfillAsync(new() { ContentType = "application/json", Body = """{"success":true}""" }));
        var page = await OpenEditorAsync(context);
        const string edit = "Keep this draft until confirmed.";
        await page.Locator("#whyDisplayInput").FillAsync(edit);
        await page.Locator("#submitButton").ClickAsync();
        await Assertions.Expect(page.Locator("#custom-alert")).ToContainTextAsync("may have been received");
        await Assertions.Expect(page.Locator("#custom-alert")).Not.ToContainTextAsync("connection was interrupted");
        Assert.Contains(edit, await page.EvaluateAsync<string>("sessionStorage.getItem('tempAthlete')"));
        await page.Locator("#custom-alert-close").ClickAsync();
        await Assertions.Expect(page.Locator("#whyDisplayInput")).ToHaveValueAsync(edit);
        await Assertions.Expect(page.Locator("#submitButton")).ToBeEnabledAsync();
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(1440, true)]
    public async Task AcceptedSubmission_KeepsEditsMadeWhileWaiting(int width, bool recoverAfterReload)
    {
        await using var context = await CreateContextAsync(width);
        await context.RouteAsync("**/api/application/submission-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}"""
        }));
        var page = await OpenEditorAsync(context);
        await page.EvaluateAsync("""
            () => {
                window.submitApplicationWithRecovery = data => new Promise(resolve => {
                    window.submittedContact = data.mediaContact;
                    window.acceptProfile = () => resolve({ok:true,submitResult:{success:true,paymentRequired:false}});
                });
            }
            """);
        await page.Locator("#personalLinkInput").FillAsync("example.org/new");
        await page.Locator("#submitButton").ClickAsync();
        await page.WaitForFunctionAsync("() => !!window.acceptProfile");
        var contact = page.Locator("#mediaContactInput");
        await contact.FillAsync("@newcontact");
        Assert.Equal("press@example.com", await page.EvaluateAsync<string>("() => window.submittedContact"));

        if (recoverAfterReload) await page.ReloadAsync();
        else await page.EvaluateAsync("() => window.acceptProfile()");

        await Assertions.Expect(page.Locator("#custom-alert")).ToContainTextAsync("Change request submitted!");
        await page.Locator("#custom-alert-close").ClickAsync();
        await Assertions.Expect(page.Locator("#submitButton")).ToBeEnabledAsync();
        await page.ReloadAsync();
        await Assertions.Expect(contact).ToHaveValueAsync("@newcontact");
        await Assertions.Expect(page.Locator("#personalLinkInput")).ToHaveValueAsync("https://example.org/new");
        Assert.False(await page.EvaluateAsync<bool>("Boolean(window.getPendingApplicationSubmission('edit-request'))"));
    }

    [Fact]
    public async Task AcceptedSubmission_ClearsTheDraftWithoutChangingThePublishedProfile()
    {
        await using var context = await CreateContextAsync(390);
        var divisionsGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/divisions", async route =>
        {
            await divisionsGate.Task;
            await route.FulfillAsync(new() { ContentType = "application/json", Body = "[\"Men's\",\"Women's\",\"Open\",\"Masters\"]" });
        });
        await context.RouteAsync("**/api/application/application", route => route.FulfillAsync(new()
        {
            Status = 200, ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}"""
        }));
        try
        {
            var page = await OpenEditorAsync(context);
            await page.Locator("#whyDisplayInput").FillAsync("Please review my new motivation.");
            await page.Locator("#submitButton").ClickAsync();
            await Assertions.Expect(page.Locator("#custom-alert")).ToContainTextAsync("Change request submitted!");
            Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('tempAthlete')"));
            divisionsGate.TrySetResult();
            await Assertions.Expect(page.Locator("#divisionDisplaySelect option")).ToHaveCountAsync(4);
            Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('tempAthlete')"));
            Assert.Equal("Training for a longer, healthier life.", await page.EvaluateAsync<string>("JSON.parse(sessionStorage.getItem('selectedAthlete')).Why"));
        }
        finally { divisionsGate.TrySetResult(); }
    }

    private async Task<IBrowserContext> CreateContextAsync(int width, bool dark = false)
    {
        var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("""
            if (!sessionStorage.getItem('selectedAthlete')) {
                const athlete = {Name:'Alex Morgan', DisplayName:'Alex Morgan', ProfilePic:'/assets/content-images/play-athlete-placeholder.jpg',
                    Division:"Men's", Flag:'United Kingdom', PersonalLink:'https://example.com',
                    MediaContact:'press@example.com', Why:'Training for a longer, healthier life.', Biomarkers:[]};
                sessionStorage.setItem('selectedAthlete', JSON.stringify(athlete));
                localStorage.setItem('selectedAthleteName', athlete.Name); localStorage.setItem('hasApplication', 'true');
            }
            """);
        await context.RouteAsync("**/api/application/submission-report", route => route.FulfillAsync(new() { Status = 204 }));
        return context;
    }

    private static async Task<IPage> OpenEditorAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync("/edit-profile");
        await page.WaitForFunctionAsync("() => document.querySelector('#divisionDisplaySelect')?.value === \"Men's\" && document.querySelector('#whyDisplayInput')?.value === 'Training for a longer, healthier life.'");
        await page.EvaluateAsync("async()=>{await window.modulesReady;await document.fonts.ready}");
        return page;
    }
}
