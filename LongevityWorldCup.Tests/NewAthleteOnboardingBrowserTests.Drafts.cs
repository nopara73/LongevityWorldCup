using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed partial class NewAthleteOnboardingBrowserTests
{
    private const string ApplicationDraftKey = "applicationDetailsDraft:v1";
    private const string DraftMotivation = "More healthy years exploring the world with my family.";
    private const string DraftImage = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9Z1ZsAAAAASUVORK5CYII=";

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task ApplicationDraft_StepNavigationMovesFocusAndKeepsKeyboardTyping(int width)
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.SetViewportSizeAsync(width, 844);
            await page.GotoAsync("/apply?fake=1");
            await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
            await page.Locator("#name").PressAsync("Enter");
            await Assertions.Expect(page.Locator("#why")).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Control+a");
            await page.Keyboard.TypeAsync(DraftMotivation);
            await Assertions.Expect(page.Locator("#why")).ToHaveValueAsync(DraftMotivation);
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("h1")).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(page.Locator("#backButton")).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(page.Locator("#nextButton")).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(page.Locator("#uploadButton")).ToBeFocusedAsync();
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeFocusedAsync();
            await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(2));
            var reports = await page.EvaluateAsync<string[]>("() => proofPics");
            await page.GoBackAsync();
            await Assertions.Expect(page.Locator("#uploadButton")).ToBeFocusedAsync();
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeFocusedAsync();
            Assert.Equal(reports, await page.EvaluateAsync<string[]>("() => proofPics"));
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("#personalLink")).ToBeFocusedAsync();
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("#accountEmail")).ToBeFocusedAsync();
            await page.Locator("#backButton").ClickAsync();
            await Assertions.Expect(page.Locator("#personalLink")).ToBeFocusedAsync();
            Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task ApplicationDraft_ReloadAndCalculatorReturnKeepEnteredDetails(int width)
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.SetViewportSizeAsync(width, 844);
            await page.EmulateMediaAsync(new() { ColorScheme = width == 390 ? ColorScheme.Dark : ColorScheme.Light });
            await CompleteAmateurHandoffToApplicationAsync(page, DateTime.UtcNow.AddDays(-9).ToString("yyyy-MM-dd"));
            await FillApplicationIdentityDraftAsync(page);
            await page.Locator("#name").PressAsync("Enter");
            await page.Locator("#why").FillAsync(DraftMotivation);
            await page.ReloadAsync();
            await AssertApplicationIdentityDraftAsync(page);
            await Assertions.Expect(page.Locator("#applicationDraftStatus")).ToBeHiddenAsync();
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("#why")).ToHaveValueAsync(DraftMotivation);
            await Assertions.Expect(page.Locator("#whyCharCounter")).ToHaveTextAsync($"{DraftMotivation.Length}/250");
            await page.Locator("#backButton").ClickAsync();
            await page.Locator("#backButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/pheno-age");
            await FlowActionDockBrowserTests.RevealBioageResultAsync(page);
            await page.Locator("#continueButton.show").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/apply");
            await AssertApplicationIdentityDraftAsync(page);
            await Assertions.Expect(page.Locator("#why")).ToHaveValueAsync(DraftMotivation);
            Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task ApplicationDraft_BackIgnoresAnotherTabsReceipt()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply");
            await FillApplicationIdentityDraftAsync(page);
            await page.GotoAsync("/play");
            var other = await page.Context.NewPageAsync();
            await other.GotoAsync("/play");
            await other.WaitForFunctionAsync("() => typeof window.beginApplicationEntry === 'function'");
            await other.EvaluateAsync("""
                () => {
                    window.beginApplicationEntry();
                    window.rememberPendingApplicationSubmission({
                        submissionId: 'other-tab', submissionKind: 'full-application',
                        payloadFingerprint: 'other', applicantName: 'Alex West'
                    });
                }
                """);
            var requests = 0;
            await page.RouteAsync("**/api/application/submission-status", route =>
            {
                Interlocked.Increment(ref requests);
                return route.FulfillAsync(new() { Json = new { success = true, paymentRequired = false } });
            });
            await page.GoBackAsync();
            await page.WaitForFunctionAsync("() => sessionStorage.reviewSubmission || document.querySelector('#name[data-stage1-validity-listener]')");
            Assert.Equal(0, requests);
            await AssertApplicationIdentityDraftAsync(page);
            Assert.True(await page.EvaluateAsync<bool>("key => !!sessionStorage[key] && !sessionStorage.reviewSubmission", ApplicationDraftKey));
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplicationDraft_HistoryBackDoesNotReplayOldFormValues(bool cleared)
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply");
            await FillApplicationIdentityDraftAsync(page);
            if (cleared)
            {
                await page.GotoAsync("/play");
                await page.EvaluateAsync("key => sessionStorage.removeItem(key)", ApplicationDraftKey);
            }
            else
            {
                await page.GotoAsync("/apply?visit=second");
                await page.Locator("#name[data-stage1-validity-listener='true']").FillAsync("Alex West");
                await page.Locator("#flag").FillAsync("Canada");
                await page.Locator("#flag").PressAsync("Escape");
            }

            await page.GoBackAsync();
            await Assertions.Expect(page.Locator("#name[data-stage1-validity-listener='true']")).ToHaveValueAsync(cleared ? "" : "Alex West");
            await Assertions.Expect(page.Locator("#flag")).ToHaveValueAsync(cleared ? "" : "Canada");
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync(cleared ? "" : "Alex West");
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplicationDraft_CachedBackCannotReplaceNewerOrClearedDetails(bool cleared)
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply");
            await FillApplicationIdentityDraftAsync(page);
            await page.EvaluateAsync("""
                ({ key, cleared }) => {
                    dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
                    if (cleared) sessionStorage.removeItem(key);
                    else sessionStorage.setItem(key, JSON.stringify({
                        fields: { name: 'Alex West', flag: 'Canada', division: 'Open', why: 'Newer motivation' }
                    }));
                    dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
                }
                """, new { key = ApplicationDraftKey, cleared });
            await Assertions.Expect(page.Locator("#flag")).ToHaveValueAsync(cleared ? "" : "Canada");
            await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync(cleared ? "" : "Alex West");
            await Assertions.Expect(page.Locator("#why")).ToHaveValueAsync(cleared ? "" : "Newer motivation");
            await page.Locator("#name").FillAsync("Alex Taylor");
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync("Alex Taylor");
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplicationDraft_OnlyRestoresExplicitAccountEmail(bool explicitEmail)
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.SetViewportSizeAsync(explicitEmail ? 1280 : 390, 850);
            await page.GotoAsync("/apply");
            await FillApplicationIdentityDraftAsync(page);
            await page.EvaluateAsync("() => { currentStage = 6; goToStage(6); }");
            await page.Locator("#personalLink").FillAsync("example.com/alex");
            await page.Locator("#mediaContact").FillAsync("media@example.com");
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("#accountEmail")).ToHaveValueAsync("");
            if (explicitEmail) await page.Locator("#accountEmail").FillAsync("private@example.com");
            await page.ReloadAsync();
            await AssertApplicationIdentityDraftAsync(page);
            await Assertions.Expect(page.Locator("#personalLink")).ToHaveValueAsync("https://example.com/alex");
            await page.EvaluateAsync("() => { currentStage = 6; goToStage(6); }");
            await page.Locator("#mediaContact").FillAsync("new-media@example.com");
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("#accountEmail")).ToHaveValueAsync(explicitEmail ? "private@example.com" : "");
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplicationDivisionPicker_KeepsKeyboardFocusWhenDirectoryArrives(bool reorder)
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var payload = reorder
                ? """["Women's","Another division","Men's","Open"]"""
                : """["Men's","Women's","Open"]""";
            await page.RouteAsync("**/api/data/divisions", async route =>
            {
                await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await route.FulfillAsync(new() { ContentType = "application/json", Body = payload });
            });
            try
            {
                await page.GotoAsync("/apply", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var division = page.Locator("#division");
                await division.SelectOptionAsync("Women's");
                await division.ClickAsync();
                var selectedOption = division.Locator("option:checked");
                await Assertions.Expect(selectedOption).ToBeFocusedAsync();
                var directory = page.WaitForResponseAsync(response =>
                    response.Url.EndsWith("/api/data/divisions", StringComparison.Ordinal));
                release.TrySetResult();
                var response = await directory;
                await response.FinishedAsync();
                await page.EvaluateAsync("new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");

                if (reorder)
                {
                    await Assertions.Expect(division.Locator("option")).ToHaveTextAsync(
                        ["-- Select division --", "Women's", "Another division", "Men's", "Open"]);
                }
                await Assertions.Expect(selectedOption).ToBeFocusedAsync();
                await page.Keyboard.PressAsync("End");
                await Assertions.Expect(division.Locator("option[value='Open']")).ToBeFocusedAsync();
                await page.Keyboard.PressAsync("Enter");
                await Assertions.Expect(division).ToHaveValueAsync("Open");
                Assert.Empty(errors);
            }
            finally
            {
                release.TrySetResult();
            }
        });
    }

    [Fact]
    public async Task ApplicationDraft_DelayedDivisionOptionsKeepRestoredSelectionAndLaterTyping()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply");
            await FillApplicationIdentityDraftAsync(page);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/api/data/divisions", async route =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await route.FulfillAsync(new() { ContentType = "application/json", Body = "[\"Men's\",\"Women's\",\"Open\"]" });
            });
            try
            {
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await page.Locator("#name").FillAsync("Avery River");
                release.TrySetResult();
                await Assertions.Expect(page.Locator("#division")).ToHaveValueAsync("Open");
                await Assertions.Expect(page.Locator("#name")).ToBeFocusedAsync();
                await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync("Avery River");
                await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
                await page.ReloadAsync();
                await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync("Avery River");
                await Assertions.Expect(page.Locator("#division")).ToHaveValueAsync("Open");
                Assert.Empty(errors);
            }
            finally { release.TrySetResult(); }
        });
    }

    [Fact]
    public async Task ApplicationDraft_StorageFailureProtectsTypingAndClearsFeedbackAfterRecovery()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply");
            await page.EvaluateAsync("""
                () => { const original = Storage.prototype.setItem;
                    Storage.prototype.setItem = function(key, value) {
                        if (key === 'applicationDetailsDraft:v1') throw new DOMException('Full', 'QuotaExceededError');
                        return original.call(this, key, value);
                    };
                    window.restoreDraftStorage = () => { Storage.prototype.setItem = original; };
                }
                """);
            await page.Locator("#name").FillAsync("Alex River");
            await Assertions.Expect(page.Locator("#applicationDraftStatus")).ToHaveTextAsync("Your details could not be saved. Keep this page open.");
            await Assertions.Expect(page.Locator("#name")).ToBeFocusedAsync();
            Assert.True(await ApplicationExitIsProtectedAsync(page));
            await page.EvaluateAsync("window.restoreDraftStorage()");
            await page.Locator("#name").PressAsync("End");
            await page.Locator("#name").PressAsync("s");
            await Assertions.Expect(page.Locator("#applicationDraftStatus")).ToBeHiddenAsync();
            Assert.False(await ApplicationExitIsProtectedAsync(page));
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync("Alex Rivers");
            await page.EvaluateAsync("""
                () => { const original = Storage.prototype.removeItem;
                    Storage.prototype.removeItem = function(key) {
                        if (key === 'applicationDetailsDraft:v1') throw new DOMException('Blocked', 'SecurityError');
                        return original.call(this, key);
                    };
                }
                """);
            await page.Locator("#name").FillAsync("");
            await Assertions.Expect(page.Locator("#applicationDraftStatus")).ToBeVisibleAsync();
            Assert.True(await ApplicationExitIsProtectedAsync(page));
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task ApplicationDraft_AcceptedSubmissionClearsDetailsWithoutRecreatingThemOnExit()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await CompleteAmateurHandoffToApplicationAsync(page, DateTime.UtcNow.AddDays(-9).ToString("yyyy-MM-dd"));
            await FillApplicationIdentityDraftAsync(page);
            await page.Locator("#nextButton").ClickAsync();
            await page.Locator("#why").FillAsync(DraftMotivation);
            // Only media is fixture data. The fields, validation and submission use the real form.
            await page.EvaluateAsync("image => { profilePic = image; proofPics.push(image); currentStage = 6; goToStage(6); }", DraftImage);
            await page.Locator("#mediaContact").FillAsync("media@example.com");
            await page.Locator("#nextButton").ClickAsync();
            await page.Locator("#accountEmail").FillAsync("private@example.com");
            Assert.True(await ApplicationExitIsProtectedAsync(page));
            var requests = 0;
            await page.RouteAsync("**/api/application/application", async route =>
            {
                requests++;
                await route.FulfillAsync(new() { ContentType = "application/json", Body = "{\"success\":true,\"paymentRequired\":false}" });
            });
            await page.Locator("#nextButton").ClickAsync();
            await page.GetByText("Your application was received", new() { Exact = true }).WaitForAsync();
            Assert.Null(await page.EvaluateAsync<string?>("key => sessionStorage.getItem(key)", ApplicationDraftKey));
            Assert.False(await ApplicationExitIsProtectedAsync(page));
            await page.EvaluateAsync("window.dispatchEvent(new PageTransitionEvent('pagehide'))");
            Assert.Null(await page.EvaluateAsync<string?>("key => sessionStorage.getItem(key)", ApplicationDraftKey));
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync("");
            await Assertions.Expect(page.Locator("#accountEmail")).ToHaveValueAsync("");
            Assert.Equal(1, requests);
            Assert.Empty(errors);
        });
    }

    private static async Task<string[]> AttachApplicationDraftProofsAsync(IPage page)
    {
        await CompleteAmateurHandoffToApplicationAsync(page, DateTime.UtcNow.AddDays(-9).ToString("yyyy-MM-dd"));
        await FillApplicationIdentityDraftAsync(page);
        await page.Locator("#nextButton").ClickAsync();
        await page.Locator("#why").FillAsync(DraftMotivation);
        await page.Locator("#nextButton").ClickAsync();
        await page.Locator("#nextButton").ClickAsync();
        await page.EvaluateAsync("image => { profilePic = image; goToStage(4); }", DraftImage);
        await page.Locator("#nextButton").ClickAsync();
        await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(2));
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        return await page.EvaluateAsync<string[]>("() => proofPics");
    }

    [Fact]
    public async Task ApplicationDraft_ChecksSurviveRepeatedRefreshesOnTheContactStep()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            var pages = await AttachApplicationDraftProofsAsync(page);
            await page.Locator("#nextButton").ClickAsync();
            await page.Locator("#mediaContact").FillAsync("reach@example.test");
            await page.Locator("#nextButton").ClickAsync();
            await page.Locator("#accountEmail").FillAsync("private@example.test");
            await page.Locator("#accountEmail").BlurAsync();

            for (var visit = 0; visit < 2; visit++)
            {
                await page.ReloadAsync();
                await Assertions.Expect(page.Locator("#accountEmail")).ToBeVisibleAsync();
                await Assertions.Expect(page.Locator("#accountEmail")).ToHaveValueAsync("private@example.test");
                await AssertApplicationStopsAsync(page, photo: true, proof: true);
            }
            await page.Locator("#backButton").ClickAsync();
            await page.Locator("#backButton").ClickAsync();
            await Assertions.Expect(page.Locator(".biomarker-checkbox").First).ToBeCheckedAsync();
            await page.Locator(".biomarker-checkbox").Nth(1).CheckAsync();
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator(".biomarker-checkbox:checked")).ToHaveCountAsync(2);
            Assert.Equal(DraftImage, await page.EvaluateAsync<string>("() => profilePic"));
            Assert.Equal(pages, await page.EvaluateAsync<string[]>("() => proofPics"));
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task ApplicationDraft_RefreshKeepsTheCurrentPortraitAndProofsUntilRemoved()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            var pages = await AttachApplicationDraftProofsAsync(page);
            var dialogs = new List<string>();
            page.Dialog += async (_, dialog) => { dialogs.Add(dialog.Type); await dialog.AcceptAsync(); };
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
            await Assertions.Expect(page.Locator(".biomarker-checkbox").First).ToBeCheckedAsync();
            Assert.Equal(pages, await page.EvaluateAsync<string[]>("() => proofPics"));
            await page.GotoAsync("/play");
            await page.GoBackAsync();
            await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
            await Assertions.Expect(page.Locator(".biomarker-checkbox").First).ToBeCheckedAsync();
            Assert.Equal(DraftImage, await page.EvaluateAsync<string>("() => profilePic"));
            Assert.Equal(pages, await page.EvaluateAsync<string[]>("() => proofPics"));
            await page.GoBackAsync();
            await Assertions.Expect(page.Locator("#uploadButton")).ToBeVisibleAsync();
            Assert.Equal(DraftImage, await page.EvaluateAsync<string>("() => profilePic"));

            // Revisit an earlier answer with proofs already attached.
            await page.Locator("#backButton").ClickAsync();
            await page.Locator("#backButton").ClickAsync();
            await page.Locator("#why").FillAsync("More");
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator("#why")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#why")).ToHaveValueAsync("More");
            await AssertApplicationStopsAsync(page, photo: true, proof: true);
            await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
            await page.Locator("#why").FillAsync(DraftMotivation);
            await page.Locator("#nextButton").ClickAsync();
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator("#uploadButton")).ToBeVisibleAsync();
            await page.Locator("#nextButton").ClickAsync();
            await Assertions.Expect(page.Locator(".biomarker-checkbox").First).ToBeCheckedAsync();
            Assert.Equal(pages, await page.EvaluateAsync<string[]>("() => proofPics"));
            await page.Locator(".proof-page-remove").First.ClickAsync();
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(1);
            Assert.Equal(pages[1], Assert.Single(await page.EvaluateAsync<string[]>("() => proofPics")));
            Assert.Empty(dialogs);
            await page.Locator(".proof-page-remove").ClickAsync();
            // Removing the last page also removes the backup of the portrait.
            await AssertApplicationStopsAsync(page, photo: true, proof: false);
            await page.ReloadAsync();
            Assert.Equal("beforeunload", Assert.Single(dialogs));
            await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync("Alex River");
            Assert.Empty(await page.EvaluateAsync<string[]>("() => proofPics"));
            await AssertApplicationStopsAsync(page, photo: false, proof: false);
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task ApplicationDraft_ProfileSelectionWarnsBeforeExitAndCancelClearsTheWarning()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply");
            await FillApplicationIdentityDraftAsync(page);
            await page.EvaluateAsync("""
                () => {
                    currentStage = 4; goToStage(4);
                }
                """);
            Assert.False(await ApplicationExitIsProtectedAsync(page));
            using var client = App.CreateClient();
            var photo = new FilePayload { Name = "portrait.png", MimeType = "image/png", Buffer = await client.GetByteArrayAsync("/assets/logo.png") };
            await page.Locator("#profilePicInput").SetInputFilesAsync(photo);
            await Assertions.Expect(page.Locator("#croppingPart")).ToBeVisibleAsync();
            Assert.True(await ApplicationExitIsProtectedAsync(page));
            await page.Locator("#cancelProfileCropButton").ClickAsync();
            await AssertApplicationStopsAsync(page, photo: false, proof: false);
            Assert.False(await ApplicationExitIsProtectedAsync(page));
            await page.Locator("#profilePicInput").SetInputFilesAsync(photo);
            await Assertions.Expect(page.Locator("#croppingPart")).ToBeVisibleAsync();
            await page.Locator("#cropButton").ClickAsync();
            await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
            await AssertApplicationStopsAsync(page, photo: true, proof: false);
            Assert.True(await ApplicationExitIsProtectedAsync(page));
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task ApplicationDraft_FakePreviewDoesNotReplaceARealDraft()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply");
            await FillApplicationIdentityDraftAsync(page);
            await page.GotoAsync("/apply?fake=1");
            await Assertions.Expect(page.Locator("#name")).Not.ToHaveValueAsync("Alex River");
            await page.GotoAsync("/apply");
            await AssertApplicationIdentityDraftAsync(page);
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task ApplicationMeter_FirstProofCanFinishAfterBackWithoutChangingTheCurrentAction()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply");
            await FillApplicationIdentityDraftAsync(page);
            await page.EvaluateAsync("image => { profilePic = image; currentStage = 4; goToStage(4); }", DraftImage);
            await page.Locator("#nextButton").ClickAsync();
            await page.EvaluateAsync("""
                () => {
                    const optimize = window.optimizeImageClient;
                    window.optimizeImageClient = async (...args) => {
                        await new Promise(resolve => window.finishProof = resolve);
                        return optimize(...args);
                    };
                }
                """);
            var input = page.Locator("#proofPicInput");
            await input.SetInputFilesAsync(ProofReviewWorkspaceBrowserTests.CreatePages(1));
            await page.WaitForFunctionAsync("() => !!window.finishProof");
            await page.Locator("#backButton").ClickAsync();
            await Assertions.Expect(page.Locator("#uploadButton")).ToBeVisibleAsync();
            await AssertApplicationStopsAsync(page, photo: true, proof: false);
            await page.EvaluateAsync("window.finishProof()");
            await Assertions.Expect(input).ToBeEnabledAsync();
            await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
            await AssertApplicationStopsAsync(page, photo: true, proof: true);
            await page.EvaluateAsync("recoverApplicationProfilePicture()");
            await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
            await AssertApplicationStopsAsync(page, photo: false, proof: true);
            Assert.Empty(errors);
        });
    }

    private static async Task AssertApplicationStopsAsync(IPage page, bool photo, bool proof)
    {
        var ticks = await page.EvaluateAsync<bool[]>("""
            () => ['photo', 'proof'].flatMap(kind => [
                document.querySelector(`[data-kit="${kind}"] .sub-progress-kit`),
                document.querySelector(`.sticky-kit-stop[data-kit="${kind}"]`)
            ].map(stop => getComputedStyle(stop, '::after').content.includes('✓')))
            """);
        Assert.Equal(new[] { photo, photo, proof, proof }, ticks);
    }

    private static async Task FillApplicationIdentityDraftAsync(IPage page)
    {
        await page.Locator("#name[data-stage1-validity-listener='true']").WaitForAsync();
        await page.Locator("#name").FillAsync("Alex River");
        await page.Locator("#division").SelectOptionAsync("Open");
        await page.Locator("#flag").FillAsync("United Kingdom");
        await page.Locator("#flag").PressAsync("Escape");
    }

    private static async Task AssertApplicationIdentityDraftAsync(IPage page)
    {
        await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync("Alex River");
        await Assertions.Expect(page.Locator("#division")).ToHaveValueAsync("Open");
        await Assertions.Expect(page.Locator("#flag")).ToHaveValueAsync("United Kingdom");
        await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
    }

    private static Task<bool> ApplicationExitIsProtectedAsync(IPage page) => page.EvaluateAsync<bool>("""
        () => { const event = new Event('beforeunload', {cancelable:true}); window.dispatchEvent(event); return event.defaultPrevented; }
        """);
}
