using System.Text;
using System.Text.Json;
using Microsoft.Playwright;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class ProofRedactionBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("Control")]
    [InlineData("Meta")]
    public async Task RedoShortcut_DoesNotUndoAnotherRedaction(string modifier)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding: false);
        var files = await ReportsAsync(page, pdf: false);
        await UploadAsync(page, [files[0]]);
        var original = (await SourcesAsync(page)).Single();
        await page.Locator(".proof-page-preview").ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 50, 170, 600, 170);
        await DrawAsync(page, 700, 900, 160, 80);
        var stage = page.Locator(".proof-edit-stage");
        await stage.PressAsync($"{modifier}+z");
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await stage.PressAsync($"{modifier}+Shift+Z");
        await SavedAsync(page);
        Assert.Single(await Areas(page).AllAsync());
        AssertFlattened(original, (await SourcesAsync(page)).Single());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_RestoresOnlyTheMatchingProofMasksBeforeSubmission(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding);
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        var files = await ReportsAsync(page, pdf: false);
        await UploadAsync(page, [files[0]]);
        var original = (await SourcesAsync(page)).Single();
        await page.Locator(".proof-page-preview").ClickAsync();
        await ReadyAsync(page);
        // The user may refresh the moment they finish drawing, before WebP encoding finishes.
        await page.EvaluateAsync("() => { HTMLCanvasElement.prototype.toBlob = () => {}; }");
        await DrawAsync(page, 50, 170, 600, 170);
        await page.WaitForFunctionAsync("() => document.querySelector('#proofPicInput').disabled");
        var draft = await page.EvaluateAsync<string>("() => sessionStorage.getItem(Object.keys(sessionStorage).find(k => k.startsWith('proofRedactions:v1:')))");
        Assert.DoesNotContain("data:", draft);
        Assert.DoesNotContain(files[0].Name, draft);
        using (var masks = JsonDocument.Parse(draft))
        {
            var saved = Assert.Single(masks.RootElement.EnumerateArray());
            Assert.Single(saved.GetProperty("areas").EnumerateArray());
            Assert.Matches("^[0-9a-f]{64}:image$", saved.GetProperty("keys")[0].GetString()!);
        }

        await RefreshProofStepAsync(page, onboarding);
        await UploadAsync(page, [new FilePayload { Name = files[0].Name, MimeType = files[1].MimeType, Buffer = files[1].Buffer }]);
        var unrelated = (await SourcesAsync(page)).Single();
        await UploadAsync(page, [new FilePayload { Name = "Renamed proof.png", MimeType = files[0].MimeType, Buffer = files[0].Buffer }]);
        var attached = await SourcesAsync(page);
        Assert.Equal(unrelated, attached[0]);
        AssertFlattened(original, attached[1]);
        await page.Locator(".proof-page-preview").Nth(1).ClickAsync();
        await ReadyAsync(page);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await page.Locator(".proof-review-close").ClickAsync();

        // The restored, masked page must move with its label and its submitted pixels.
        var labels = page.Locator(".proof-page-source");
        var names = (await labels.AllTextContentsAsync()).Reverse().ToArray();
        var grips = page.Locator(".proof-page-move");
        await grips.First.PressAsync("End");
        await Assertions.Expect(grips.Last).ToBeFocusedAsync();
        await Assertions.Expect(labels).ToHaveTextAsync(names);
        await Assertions.Expect(page.Locator(".proof-review-head [role=status]")).ToContainTextAsync("2 of 2");
        Array.Reverse(attached);
        Assert.Equal(attached, await SourcesAsync(page));

        if (onboarding)
        {
            await page.Locator("#nextButton").ClickAsync();
            await page.Locator("#nextButton").ClickAsync();
        }
        var request = await page.RunAndWaitForRequestAsync(() => page.Locator(onboarding ? "#nextButton" : "#submitButton").ClickAsync(),
            r => r.Url.EndsWith("/api/application/application") && r.Method == "POST");
        using var payload = JsonDocument.Parse(request.PostData!);
        Assert.Equal(attached, payload.RootElement.GetProperty("proofPics").EnumerateArray().Select(p => p.GetString()).ToArray());
        await page.WaitForFunctionAsync("() => !Object.keys(sessionStorage).some(k => k.startsWith('proofRedactions:v1:'))");
    }

    [Fact]
    public async Task Refresh_MatchesTheWholePdfWhenItsBytesAndCanvasReadbackChange()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding: false);
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        var report = Assert.Single(await ReportsAsync(page, pdf: true));
        // Simulate a browser changing one readback pixel while encoding identical upload images.
        await page.EvaluateAsync("""
            () => {
                const get = CanvasRenderingContext2D.prototype.getImageData;
                CanvasRenderingContext2D.prototype.getImageData = function(...args) {
                    const image = get.apply(this, args);
                    if (image.width === 1000 && image.height === 1300) image.data[0] ^= 1;
                    return image;
                };
            }
            """);
        await UploadAsync(page, [report]);
        var original = await SourcesAsync(page);
        await page.Locator(".proof-page-preview").Nth(1).ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 50, 170, 600, 170);
        await SavedAsync(page);
        var redacted = await SourcesAsync(page);
        AssertFlattened(original[1], redacted[1]);
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.querySelector('#proofPicInput')?.hasAttribute('data-listener')");
        Assert.Equal(redacted, await SourcesAsync(page));
        await RemoveAttachedPagesAsync(page);
        await ReportsAsync(page, pdf: true);
        // Both files reuse the original PDF identifiers and have an identical second page.
        FilePayload Copy(byte variant) => new() { Name = report.Name, MimeType = report.MimeType, Buffer = [.. report.Buffer, variant] };
        await UploadAsync(page, [Copy(4)]);
        var otherVisit = await SourcesAsync(page);
        Assert.NotEqual(original[0], otherVisit[0]);
        Assert.Equal(original[1], otherVisit[1]);
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await UploadAsync(page, [Copy(5)]);
        Assert.Equal(redacted, await SourcesAsync(page));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_SubmitsTheRedactedReprintAndKeepsAnotherSpecimenClean(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding);
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        var original = Assert.Single(await ReportsAsync(page, pdf: true));
        FilePayload Sheet(byte variant) => new() { Name = "Report.pdf", MimeType = original.MimeType, Buffer = [.. original.Buffer, variant] };
        var reprint = Sheet(1);
        var other = Sheet(3); // Same form, different specimen number.
        var sharedSheet = Sheet(6); // A different file with exactly the same printed page as the reprint.
        await UploadAsync(page, [other, sharedSheet]);
        var clean = await SourcesAsync(page);
        Assert.Equal(2, clean.Length);
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await page.Locator(".proof-page-remove").ClickAsync();
        await UploadAsync(page, [original]);
        await page.Locator(".proof-page-preview").Nth(1).ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 50, 170, 600, 170);
        await SavedAsync(page);
        await DrawAsync(page, 60, 510, 500, 65);
        await SavedAsync(page);
        await RefreshProofStepAsync(page, onboarding, expectSavedPages: true);
        await ReportsAsync(page, pdf: true);

        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Keep earlier redactions?" });
        await page.Locator("#proofPicInput").SetInputFilesAsync([reprint]);
        await dialog.WaitForAsync();
        var viewport = page.ViewportSize!;
        await page.SetViewportSizeAsync(844, 320);
        Assert.True(await dialog.EvaluateAsync<bool>("d => d.scrollHeight <= d.clientHeight && d.scrollWidth <= d.clientWidth"));
        await page.SetViewportSizeAsync(viewport.Width, viewport.Height);
        await DialogKeyboardBrowserTests.AssertTabLoopAsync(dialog.Locator(".proof-print-viewport, button").First,
            dialog.Locator(".proof-copy-skip"));
        Assert.Empty(await SourcesAsync(page));
        await Assertions.Expect(page.Locator(onboarding ? "#nextButton" : "#submitButton")).ToBeDisabledAsync();
        await dialog.PressAsync("Escape");
        await SavedAsync(page);
        Assert.Empty(await SourcesAsync(page));
        await page.Locator("#proofPicInput").SetInputFilesAsync([reprint]);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Keep redactions" }).ClickAsync();
        await SavedAsync(page);
        var applied = Assert.Single(await SourcesAsync(page));
        await page.Locator("#proofPicInput").SetInputFilesAsync([other]);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Different report" }).ClickAsync();
        await SavedAsync(page);

        // A confirmed reprint must not give another file with identical pixels the same decision.
        await RefreshProofStepAsync(page, onboarding, expectSavedPages: true);
        await ReportsAsync(page, pdf: true);
        await page.Locator("#proofPicInput").SetInputFilesAsync([sharedSheet]);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Different report" }).ClickAsync();
        await SavedAsync(page);
        await RefreshProofStepAsync(page, onboarding, expectSavedPages: true);
        await ReportsAsync(page, pdf: true);
        await UploadAsync(page, [other, sharedSheet, reprint]);
        var expected = new[] { clean[0], clean[1], applied };
        Assert.Equal(expected, await SourcesAsync(page));
        foreach (var box in await page.Locator(".biomarker-checkbox").AllAsync()) await box.CheckAsync();
        if (onboarding)
        {
            foreach (var heading in new[] { "Final details", "Application" })
            {
                await page.Locator("#nextButton").ClickAsync();
                await page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true }).WaitForAsync();
            }
        }
        var submitted = await page.RunAndWaitForRequestAsync(() => page.Locator(onboarding ? "#nextButton" : "#submitButton").ClickAsync(),
            r => r.Method == "POST" && r.Url.EndsWith("/api/application/application"));
        using var payload = JsonDocument.Parse(submitted.PostData!);
        var images = payload.RootElement.GetProperty("proofPics").EnumerateArray().Select(p => p.GetString()!).ToArray();
        Assert.Equal(expected, images);
        using var masked = Image.Load<Rgba32>(Convert.FromBase64String(images[2].Split(',')[1]));
        AssertReprintMask(masked);
        // The reprint adds 125,88 margins and scales the original content to 95%.
        Assert.Equal(new Rgba32(0, 0, 0, 255), masked[500, 600]);
    }

    private static async Task RemoveAttachedPagesAsync(IPage page)
    {
        var remove = page.Locator(".proof-page-remove");
        while (await remove.CountAsync() > 0) await remove.First.ClickAsync();
        Assert.Empty(await SourcesAsync(page));
    }

    private static async Task RefreshProofStepAsync(IPage page, bool onboarding, bool expectSavedPages = false)
    {
        var before = await SourcesAsync(page);
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (onboarding)
        {
            foreach (var heading in new[] { "Finding your why", "The price of glory", "Almost there", "Don't trust, verify" })
            {
                await page.Locator("#nextButton").ClickAsync();
                await page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true }).WaitForAsync();
            }
            // The sample application adds its own proof, independently of uploaded files.
            await RemoveAttachedPagesAsync(page);
        }
        await page.WaitForFunctionAsync("() => document.querySelector('#proofPicInput')?.hasAttribute('data-listener')");
        if (expectSavedPages && !onboarding)
        {
            // First verify the exact flattened pages, then exercise manual reattachment.
            Assert.Equal(before, await SourcesAsync(page));
            await RemoveAttachedPagesAsync(page);
        }
        // A refresh in the middle of redaction must never restore the earlier pixels.
        Assert.Empty(await SourcesAsync(page));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AutomaticSaving_PreservesEditableAreasAndSubmitsOnlyCurrentPixels(bool onboarding, bool pdf)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding);
        var files = await ReportsAsync(page, pdf);
        await UploadAsync(page, files);
        var original = await SourcesAsync(page);
        Assert.Equal(2, original.Length);
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await Assertions.Expect(page.Locator(".proof-edit-stage")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator(".proof-edit-apply, .proof-review-hide")).ToHaveCountAsync(0);
        await DrawAsync(page, 50, 170, 600, 170);
        await SavedAsync(page);
        var firstEdit = await SourcesAsync(page);
        AssertFlattened(original[0], firstEdit[0]);
        await page.Locator(".proof-review-close").ClickAsync();
        await Assertions.Expect(page.Locator(".proof-page-preview").First).ToBeFocusedAsync();

        // Closing and reopening must preserve individually selectable areas.
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await Areas(page).First.ClickAsync();
        await page.Locator(".proof-edit-delete").ClickAsync();
        await SavedAsync(page);
        Assert.Equal(original[0], (await SourcesAsync(page))[0]);
        await page.Locator(".proof-edit-undo").ClickAsync();
        await SavedAsync(page);
        Assert.Equal(firstEdit[0], (await SourcesAsync(page))[0]);
        await DrawAsync(page, 700, 900, 160, 80);
        await SavedAsync(page);
        await page.Locator(".proof-review-close").ClickAsync();
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(2);
        await Areas(page).Last.ClickAsync();
        await page.Locator(".proof-edit-stage").PressAsync("Delete");
        await SavedAsync(page);
        Assert.Equal(firstEdit[0], (await SourcesAsync(page))[0]);
        await SaveEvidenceAsync(page, $"{(onboarding ? "apply" : "proofs")}-{(pdf ? "pdf" : "image")}-editing");

        await page.Locator(".proof-review-thumb").Last.ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 50, 170, 600, 170);
        await page.Locator(".proof-edit-undo").ClickAsync();
        await SavedAsync(page);
        Assert.Equal(original[1], (await SourcesAsync(page))[1]);
        await DrawAsync(page, 50, 170, 600, 170);
        await SavedAsync(page);
        var applied = await SourcesAsync(page);
        Assert.Equal(firstEdit[0], applied[0]);
        AssertFlattened(original[1], applied[1]);
        await page.Locator(".proof-edit-stage").PressAsync("Escape");
        await SaveEvidenceAsync(page, $"{(onboarding ? "apply" : "proofs")}-{(pdf ? "pdf" : "image")}-saved");
        await page.Locator(".proof-review-close").ClickAsync();

        // Re-selecting either an attached or a removed page must use its flattened copy.
        await UploadAsync(page, files);
        Assert.Equal(applied, await SourcesAsync(page));
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await UploadAsync(page, files.Select(file => new FilePayload { Name = "renamed-" + file.Name, MimeType = file.MimeType, Buffer = file.Buffer }).ToArray());
        Assert.Equal(applied, await SourcesAsync(page));
        if (!pdf)
        {
            await UploadAsync(page, files.Select(file => new FilePayload { Name = "trailing-" + file.Name, MimeType = file.MimeType, Buffer = [.. file.Buffer, 0, 0] }).ToArray());
            Assert.Equal(applied, await SourcesAsync(page));
        }
        Assert.False(await page.EvaluateAsync<bool>("sources => sources.some(source => document.documentElement.outerHTML.includes(source))", original));
        if (onboarding)
        {
            await page.Locator("#nextButton").ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Final details", Exact = true }).WaitForAsync();
            await page.Locator("#backButton").ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Don't trust, verify", Exact = true }).WaitForAsync();
            Assert.Equal(applied, await SourcesAsync(page));
            await page.Locator(".proof-page-preview").First.ClickAsync();
            await ReadyAsync(page);
            await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
            await page.Locator(".proof-review-close").ClickAsync();
            await page.Locator("#nextButton").ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Final details", Exact = true }).WaitForAsync();
            await page.Locator("#nextButton").ClickAsync();
        }
        var requestTask = page.WaitForRequestAsync(request => request.Url.EndsWith("/api/application/application") && request.Method == "POST");
        await page.Locator(onboarding ? "#nextButton" : "#submitButton").ClickAsync();
        var request = await requestTask;
        using var payload = JsonDocument.Parse(request.PostData!);
        var submitted = payload.RootElement.GetProperty("proofPics").EnumerateArray().Select(value => value.GetString()!).ToArray();
        Assert.Equal(applied, submitted);
        Assert.DoesNotContain(original[0], request.PostData!);
        Assert.DoesNotContain(original[1], request.PostData!);
        for (var index = 0; index < submitted.Length; index++) AssertFlattened(original[index], submitted[index]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SinglePageReprint_SubmitsItsRedactionAndLeavesAnotherVisitUntouched(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding);
        var report = Assert.Single(await ReportsAsync(page, true));
        var secondPage = new FilePayload { Name = "Page two.pdf", MimeType = report.MimeType, Buffer = [.. report.Buffer, 1] };
        var otherVisit = new FilePayload { Name = "Another visit.pdf", MimeType = report.MimeType, Buffer = [.. report.Buffer, 2] };
        var lookalike = new FilePayload { Name = "Another specimen.pdf", MimeType = report.MimeType, Buffer = [.. report.Buffer, 3] };

        await UploadAsync(page, [otherVisit, lookalike]);
        var cleanVisits = await SourcesAsync(page);
        Assert.Equal(2, cleanVisits.Length);
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await UploadAsync(page, [report]);
        var firstPage = (await SourcesAsync(page))[0];
        await page.Locator(".proof-page-preview").Nth(1).ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 50, 170, 600, 170);
        await SavedAsync(page);
        await page.Locator(".proof-review-close").ClickAsync();
        await page.Locator(".proof-page-remove").Nth(1).ClickAsync();
        var decision = page.GetByRole(AriaRole.Dialog, new() { Name = "Keep earlier redactions?" });
        await page.Locator("#proofPicInput").SetInputFilesAsync([secondPage]);
        await decision.WaitForAsync();
        Assert.Equal(new[] { firstPage }, await SourcesAsync(page));
        await Assertions.Expect(page.Locator(onboarding ? "#nextButton" : "#submitButton")).ToBeDisabledAsync();
        await decision.PressAsync("Escape");
        await SavedAsync(page);
        Assert.Equal(new[] { firstPage }, await SourcesAsync(page));

        await page.Locator("#proofPicInput").SetInputFilesAsync([secondPage, otherVisit]);
        await decision.GetByRole(AriaRole.Button, new() { Name = "Keep redactions" }).ClickAsync();
        await SavedAsync(page);
        await page.Locator("#proofPicInput").SetInputFilesAsync([lookalike]);
        await decision.GetByRole(AriaRole.Button, new() { Name = "Different report" }).ClickAsync();
        await SavedAsync(page);
        var previews = await SourcesAsync(page);
        Assert.Equal(4, previews.Length);

        foreach (var checkbox in await page.Locator(".biomarker-checkbox").AllAsync()) await checkbox.CheckAsync();
        if (onboarding)
        {
            foreach (var heading in new[] { "Final details", "Application" })
            {
                await page.Locator("#nextButton").ClickAsync();
                await page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true }).WaitForAsync();
            }
        }
        var request = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/application/application"));
        await page.Locator(onboarding ? "#nextButton" : "#submitButton").ClickAsync();
        using var payload = JsonDocument.Parse((await request).PostData!);
        var submitted = payload.RootElement.GetProperty("proofPics").EnumerateArray().Select(value => value.GetString()!).ToArray();
        Assert.Equal(previews, submitted);
        Assert.Equal(firstPage, submitted[0]);
        Assert.Equal(cleanVisits, submitted[2..]);
        using var reprint = Image.Load<Rgba32>(Convert.FromBase64String(submitted[1].Split(',')[1]));
        AssertReprintMask(reprint);
    }

    private static void AssertReprintMask(Image<Rgba32> image)
    {
        Assert.Equal(1200, image.Width);
        for (var y = 256; y < 403; y++)
        for (var x = 183; x < 733; x++)
        {
            var pixel = image[x, y];
            Assert.True(pixel.R < 12 && pixel.G < 12 && pixel.B < 12 && pixel.A == 255,
                $"The reprinted copy revealed pixel {x},{y} in the hidden area.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReattachingAReprintedPdf_KeepsTheRedactionOnTheMatchingPage(bool cachedPrint)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, false);
        var original = Assert.Single(await ReportsAsync(page, true));
        var reprint = new FilePayload
        {
            Name = "Reprinted report.pdf", MimeType = original.MimeType, Buffer = [.. original.Buffer, 0]
        };
        if (cachedPrint)
        {
            await UploadAsync(page, [reprint]);
            await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
            await page.Locator(".proof-page-remove").Last.ClickAsync();
            await page.Locator(".proof-page-remove").Last.ClickAsync();
        }
        await UploadAsync(page, [original]);
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 50, 170, 600, 170);
        await SavedAsync(page);
        await page.Locator(".proof-review-close").ClickAsync();
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await page.Locator("#proofPicInput").SetInputFilesAsync([reprint]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Keep redactions" }).ClickAsync();
        await SavedAsync(page);

        var current = await SourcesAsync(page);
        Assert.Equal(2, current.Length);
        using var edited = Image.Load<Rgba32>(Convert.FromBase64String(current[0].Split(',')[1]));
        using var other = Image.Load<Rgba32>(Convert.FromBase64String(current[1].Split(',')[1]));
        AssertReprintMask(edited);
        Assert.True(other[680, 330].R > 230, "A redaction on the first page must leave the second page clear.");
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await DrawAsync(page, 150, 407, 420, 60);
        await SavedAsync(page);
        await page.Locator(".proof-review-close").ClickAsync();
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        var renamedOriginal = new FilePayload { Name = "Original with a new name.pdf", MimeType = original.MimeType, Buffer = original.Buffer };
        await UploadAsync(page, [renamedOriginal]);
        current = await SourcesAsync(page);
        using var reattached = Image.Load<Rgba32>(Convert.FromBase64String(current[0].Split(',')[1]));
        Assert.Equal(1000, reattached.Width);
        Assert.True(reattached[330, 260].R < 12 && reattached[330, 445].R < 12,
            "The original PDF must keep redactions added to the reprinted copy.");

        var request = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/application/application"));
        await page.Locator("#submitButton").ClickAsync();
        using var payload = JsonDocument.Parse((await request).PostData!);
        var submitted = payload.RootElement.GetProperty("proofPics").EnumerateArray().Select(value => value.GetString()).ToArray();
        Assert.Equal(current, submitted);
    }

    [Fact]
    public async Task FailedAutomaticSave_BlocksSubmissionAndRetryPreservesEditableSelections()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, false);
        await UploadAsync(page, await ReportsAsync(page, false));
        var original = await SourcesAsync(page);
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        Assert.NotNull(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('proofTrackerTicks')"));
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await page.EvaluateAsync("""
            () => {
                window.__originalProofToBlob = HTMLCanvasElement.prototype.toBlob;
                HTMLCanvasElement.prototype.toBlob = function(callback) { callback(null); };
            }
            """);
        await DrawAsync(page, 50, 170, 600, 170);
        await Assertions.Expect(page.Locator(".proof-edit-status")).ToContainTextAsync("Could not save");
        await page.Locator(".proof-review-close").ClickAsync();
        await Assertions.Expect(page.Locator("#submitButton")).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator(".proof-save-retry")).ToBeVisibleAsync();
        Assert.Equal(original, await SourcesAsync(page));
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await page.Locator(".proof-review-thumb").Last.ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 50, 170, 600, 170);
        await Assertions.Expect(page.Locator(".proof-edit-status")).ToContainTextAsync("Could not save");
        Assert.Equal(original, await SourcesAsync(page));
        await page.EvaluateAsync("() => { HTMLCanvasElement.prototype.toBlob = window.__originalProofToBlob; }");
        await page.Locator(".proof-edit-retry").ClickAsync();
        await SavedAsync(page);
        var applied = await SourcesAsync(page);
        for (var index = 0; index < applied.Length; index++) AssertFlattened(original[index], applied[index]);
        Assert.False(await page.Locator(".biomarker-checkbox").First.IsCheckedAsync());
        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('proofTrackerTicks')"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReloadDuringRedaction_KeepsOtherPagesAndReappliesEveryMaskOnReattachment(bool interruptWrite)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding: false);
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        var files = await ReportsAsync(page, pdf: false);
        await UploadAsync(page, files);
        var original = await SourcesAsync(page);
        // Start from a recovered draft with one mask already baked into the image.
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 700, 900, 160, 80);
        await SavedAsync(page);
        await RefreshProofsAsync();
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await page.EvaluateAsync("""
            interruptWrite => {
                if (!interruptWrite) {
                    HTMLCanvasElement.prototype.toBlob = () => { window.paused = true; };
                    return;
                }
                // The replacement is ready but the old record with the same page count is still on disk.
                const put = IDBObjectStore.prototype.put;
                IDBObjectStore.prototype.put = function(value, key) {
                    if (this.transaction.db.name !== 'lwc-proof-keep') return put.call(this, value, key);
                    this.transaction.addEventListener('complete', event => event.stopImmediatePropagation(), { once: true });
                    window.paused = true;
                    return this.get(key);
                };
            }
            """, interruptWrite);
        await DrawAsync(page, 50, 170, 600, 170);
        await page.WaitForFunctionAsync("() => window.paused");
        await Assertions.Expect(page.Locator("#proofPicInput")).ToBeDisabledAsync();

        await RefreshProofsAsync();
        Assert.Equal([original[1]], await SourcesAsync(page));
        await Assertions.Expect(page.Locator(".biomarker-checkbox:checked")).ToHaveCountAsync(0);
        await UploadAsync(page, [files[0]]);
        var attached = await SourcesAsync(page);
        Assert.Equal(original[1], attached[0]);
        AssertFlattened(original[0], attached[1]);
        using var masked = Image.Load<Rgba32>(Convert.FromBase64String(attached[1].Split(',')[1]));
        Assert.Equal(new Rgba32(0, 0, 0, 255), masked[780, 940]);

        async Task RefreshProofsAsync()
        {
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.WaitForFunctionAsync("() => document.querySelector('#proofPicInput')?.hasAttribute('data-listener')");
        }
    }

    [Fact]
    public async Task UndoDuringSave_RestoresOnlyFlattenedPixelsToThePageAndDraft()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding: false);
        await UploadAsync(page, [(await ReportsAsync(page, false))[0]]);
        var original = (await SourcesAsync(page)).Single();
        var preview = page.Locator(".proof-page-preview");
        await preview.ClickAsync();
        await ReadyAsync(page);
        await page.EvaluateAsync("""
            () => {
                const encode = HTMLCanvasElement.prototype.toBlob;
                const gate = new Promise(resolve => window.finishEncoding = resolve);
                HTMLCanvasElement.prototype.toBlob = async function(...args) {
                    await gate;
                    encode.apply(this, args);
                };
                const keep = window.keepProofPages;
                window.snapshots = [];
                window.keepProofPages = (scope, pages, ...args) => {
                    window.snapshots.push(...pages);
                    return keep(scope, pages, ...args);
                };
            }
            """);
        await DrawAsync(page, 50, 170, 600, 170);
        await page.Locator(".proof-review-close").ClickAsync();
        await page.Locator(".proof-page-remove").ClickAsync();
        await page.Keyboard.PressAsync("Control+z");
        Assert.Empty(await SourcesAsync(page));
        Assert.Empty(await page.EvaluateAsync<string[]>("window.snapshots"));
        await Assertions.Expect(page.Locator("#submitButton")).ToBeDisabledAsync();
        await page.EvaluateAsync("window.finishEncoding()");
        await Assertions.Expect(preview).ToBeFocusedAsync();
        var restored = (await SourcesAsync(page)).Single();
        AssertFlattened(original, restored);
        Assert.Equal(restored, await preview.Locator("img").GetAttributeAsync("src"));
        Assert.Equal([restored], await page.EvaluateAsync<string[]>("window.snapshots"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingLastPageDuringSave_KeepsRetryReachableAndReuploadRedacted(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding);
        var file = (await ReportsAsync(page, false))[0];
        await UploadAsync(page, [file]);
        var original = (await SourcesAsync(page)).Single();
        await page.Locator(".proof-page-preview").ClickAsync();
        await ReadyAsync(page);
        await page.EvaluateAsync("""
            () => {
                const encode = HTMLCanvasElement.prototype.toBlob;
                const gate = new Promise(resolve => window.failSave = resolve);
                HTMLCanvasElement.prototype.toBlob = async function(callback) { await gate; callback(null); };
                window.restoreEncoder = () => { HTMLCanvasElement.prototype.toBlob = encode; };
            }
            """);
        await DrawAsync(page, 50, 170, 600, 170);
        await page.Locator(".proof-review-close").ClickAsync();
        await page.Locator(".proof-page-remove").ClickAsync();
        var restore = page.Locator(".proof-page-restore");
        await Assertions.Expect(restore).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator(".proof-upload-notice")).ToHaveTextAsync("Saving hidden areas…");
        await page.EvaluateAsync("window.failSave()");
        var retry = page.Locator(".proof-save-retry");
        await Assertions.Expect(retry).ToBeVisibleAsync();
        await Assertions.Expect(restore).ToBeFocusedAsync();
        await page.EvaluateAsync("window.restoreEncoder()");
        await retry.PressAsync("Enter");
        await SavedAsync(page);
        await Assertions.Expect(restore).ToBeFocusedAsync();
        await UploadAsync(page, [file]);
        AssertFlattened(original, (await SourcesAsync(page)).Single());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditingDuringEncoding_RejectsStalePixelsAndKeepsProgressionBlocked(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding);
        await UploadAsync(page, await ReportsAsync(page, false));
        var original = await SourcesAsync(page);
        await page.EvaluateAsync("""
            () => {
                const encode = HTMLCanvasElement.prototype.toBlob;
                let held = false;
                HTMLCanvasElement.prototype.toBlob = function(callback, ...args) {
                    if (!held) {
                        held = true;
                        window.__releaseProofSave = () => encode.call(this, callback, ...args);
                    } else encode.call(this, callback, ...args);
                };
            }
            """);
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await DrawAsync(page, 50, 170, 600, 170);
        await page.WaitForFunctionAsync("() => typeof window.__releaseProofSave === 'function'");
        await DrawAsync(page, 700, 900, 160, 80);
        await page.Locator(".proof-review-close").ClickAsync();
        var next = page.Locator(onboarding ? "#nextButton" : "#submitButton");
        await Assertions.Expect(next).ToBeDisabledAsync();
        Assert.Equal(original, await SourcesAsync(page));
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(2);
        await Areas(page).First.ClickAsync();
        await page.Locator(".proof-edit-delete").ClickAsync();
        await page.Locator(".proof-review-close").ClickAsync();
        await Assertions.Expect(next).ToBeDisabledAsync();
        await page.EvaluateAsync("window.__releaseProofSave()");
        await SavedAsync(page);
        await Assertions.Expect(next).ToBeEnabledAsync();
        var submitted = (await SourcesAsync(page))[0];
        using var final = Image.Load<Rgba32>(Convert.FromBase64String(submitted.Split(',')[1]));
        using var before = Image.Load<Rgba32>(Convert.FromBase64String(original[0].Split(',')[1]));
        Assert.True(final[800, 940].R < 12 && final[800, 940].A == 255);
        Assert.True(final[100, 180].R > 240, "The explicitly removed first area must be restored.");
        Assert.NotEqual(original[0], submitted);
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await Areas(page).First.ClickAsync();
        await page.Locator(".proof-edit-delete").ClickAsync();
        await SavedAsync(page);
        Assert.Equal(original[0], (await SourcesAsync(page))[0]);
    }

    [Theory]
    [InlineData(390, false, false)]
    [InlineData(390, true, false)]
    [InlineData(320, false, true)]
    [InlineData(1280, true, true)]
    public async Task TouchPinchPanAndKeyboard_KeepSelectionsPreciseAndControlsReachable(int width, bool dark, bool largeText)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, HasTouch = true, IsMobile = width <= 390,
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, false);
        await UploadAsync(page, await ReportsAsync(page, false));
        if (width <= 390)
        {
            Assert.True(await page.EvaluateAsync<bool>("matchMedia('(hover: none), (pointer: coarse)').matches"));
            await Assertions.Expect(page.Locator(".proof-page-preview .proof-page-zoom-hint").First).ToHaveCSSAsync("opacity", "1");
            var mark = await page.Locator(".proof-page-preview").First.EvaluateAsync<double[]>("""
                preview => {
                    const mat = preview.getBoundingClientRect();
                    const hint = preview.querySelector('.proof-page-zoom-hint').getBoundingClientRect();
                    return [hint.width, hint.left - (mat.left + mat.width / 2), hint.top - (mat.top + mat.height / 2)];
                }
                """);
            Assert.True(mark[0] <= 36 && mark[1] > 0 && mark[2] > 0, "On touch, the edit mark should rest on the mat's lower corner, not over the page.");
            await page.Locator(".proof-page-preview").First.ScrollIntoViewIfNeededAsync();
            await SaveEvidenceAsync(page, $"touch-thumbnail-{width}-{(dark ? "dark" : "light")}");
        }
        await page.Locator(".proof-page-preview").First.TapAsync();
        await ReadyAsync(page);
        if (largeText)
        {
            // Reflow while the editor is open, as well as opening at native zoom below.
            await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        }
        var filename = page.Locator(".proof-review-dialog h2");
        await Assertions.Expect(filename).ToBeVisibleAsync();
        await Assertions.Expect(filename).ToContainTextAsync("Synthetic report 1.png");
        await page.Locator(".proof-review-thumb").Nth(1).TapAsync();
        await Assertions.Expect(filename).ToContainTextAsync("Synthetic report 2.png");
        await Assertions.Expect(filename).ToBeVisibleAsync();
        await page.Locator(".proof-review-thumb").First.TapAsync();
        await ReadyAsync(page);
        var stage = page.Locator(".proof-edit-stage");
        await Assertions.Expect(page.Locator(".proof-edit-move")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".proof-edit-delete")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".proof-edit-fit")).ToHaveTextAsync("Fit page");
        var cdp = await context.NewCDPSessionAsync(page);
        var box = (await stage.BoundingBoxAsync())!;
        var x = box.X + box.Width / 2; var y = box.Y + box.Height / 2;
        var before = await page.Locator(".proof-edit-sheet").BoundingBoxAsync();
        await TouchAsync(cdp, "touchStart", (x - 25, y), (x + 25, y));
        await TouchAsync(cdp, "touchMove", (x - 65, y - 15), (x + 65, y + 15));
        await TouchAsync(cdp, "touchEnd");
        Assert.True((await page.Locator(".proof-edit-sheet").BoundingBoxAsync())!.Width > before!.Width * 2);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(0);
        // Finger drawing uses native touch input, not synthetic DOM pointer events.
        await TouchAsync(cdp, "touchStart", (x - 60, y - 30));
        await TouchAsync(cdp, "touchMove", (x + 60, y + 30));
        await TouchAsync(cdp, "touchEnd");
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        // A contextual action must work on the first tap after a touch gesture.
        // It must remove the selection, not start another drawing gesture.
        await page.Locator(".proof-edit-delete").TapAsync();
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".proof-edit-delete")).ToBeHiddenAsync();
        await page.Locator(".proof-edit-undo").TapAsync();
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await stage.FocusAsync();
        await page.Keyboard.PressAsync("PageDown");
        await page.Locator(".proof-edit-delete").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(0);
        await Assertions.Expect(stage).ToBeFocusedAsync();
        await page.Locator(".proof-edit-undo").TapAsync();
        var chosenArea = await page.Locator(".proof-edit-sheet rect[data-area]").EvaluateAsync<string>("e => ['x','y','width','height'].map(key => e.getAttribute(key)).join(',')");
        await page.Locator(".proof-edit-move").TapAsync();
        await Assertions.Expect(page.Locator(".proof-edit-move")).ToHaveAttributeAsync("aria-pressed", "true");
        var transform = await page.Locator(".proof-edit-sheet").GetAttributeAsync("style");
        await TouchAsync(cdp, "touchStart", (x, y));
        await TouchAsync(cdp, "touchMove", (x - 40, y - 50));
        await TouchAsync(cdp, "touchEnd");
        Assert.NotEqual(transform, await page.Locator(".proof-edit-sheet").GetAttributeAsync("style"));
        await page.Locator(".proof-edit-fit").TapAsync();
        await Assertions.Expect(page.Locator(".proof-edit-move")).ToBeHiddenAsync();
        var fitted = (await page.Locator(".proof-edit-sheet").BoundingBoxAsync())!;
        var viewport = (await stage.BoundingBoxAsync())!;
        Assert.True(fitted.X >= viewport.X + 15 && fitted.Y >= viewport.Y + 15);
        Assert.True(fitted.X + fitted.Width <= viewport.X + viewport.Width - 15 && fitted.Y + fitted.Height <= viewport.Y + viewport.Height - 15);
        Assert.Equal(chosenArea, await page.Locator(".proof-edit-sheet rect[data-area]").EvaluateAsync<string>("e => ['x','y','width','height'].map(key => e.getAttribute(key)).join(',')"));
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await stage.FocusAsync();
        // Hiding Move page can unwrap the controls and leave a resize-driven fit pending.
        await page.WaitForFunctionAsync("""
            () => {
                const stage = document.querySelector('.proof-edit-stage').getBoundingClientRect();
                const sheet = document.querySelector('.proof-edit-sheet').getBoundingClientRect();
                const left = sheet.left - stage.left, right = stage.right - sheet.right;
                const top = sheet.top - stage.top, bottom = stage.bottom - sheet.bottom;
                return Math.min(left, right, top, bottom) >= 15
                    && Math.abs(left - right) < 1 && Math.abs(top - bottom) < 1
                    && Math.min(left, top) <= 17;
            }
            """);
        var imageZoom = await page.Locator(".proof-edit-sheet").GetAttributeAsync("style");
        await page.EvaluateAsync("""
            () => document.addEventListener('keydown', event => {
                if (event.ctrlKey && event.key === '=') window.__proofZoomDefaultPrevented = event.defaultPrevented;
            })
            """);
        await page.Keyboard.PressAsync("Control+=");
        Assert.False(await page.EvaluateAsync<bool>("window.__proofZoomDefaultPrevented"));
        Assert.Equal(imageZoom, await page.Locator(".proof-edit-sheet").GetAttributeAsync("style"));
        await page.Keyboard.PressAsync("Enter");
        var area = page.Locator(".proof-edit-sheet rect[data-area]").Last;
        var originalX = await area.GetAttributeAsync("x");
        var originalWidth = await area.GetAttributeAsync("width");
        await page.Keyboard.PressAsync("ArrowRight");
        Assert.NotEqual(originalX, await area.GetAttributeAsync("x"));
        await page.Keyboard.PressAsync("Shift+ArrowRight");
        Assert.NotEqual(originalWidth, await area.GetAttributeAsync("width"));
        await page.Keyboard.PressAsync("Delete");
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(2);
        await page.Keyboard.PressAsync("PageDown");
        await Assertions.Expect(stage).ToHaveAccessibleNameAsync("Hide details on proof page, area 1 of 2 selected");
        await page.Keyboard.PressAsync("PageUp");
        await Assertions.Expect(stage).ToHaveAccessibleNameAsync("Hide details on proof page, area 2 of 2 selected");
        await page.Keyboard.PressAsync("Delete");
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Control+z");
        await SaveEvidenceAsync(page, $"touch-{width}-{(dark ? "dark" : "light")}{(largeText ? "-large-text" : "")}");
        // Actual layout/focus checks, including 200% text and narrow screens.
        foreach (var control in await page.Locator(".proof-edit-controls button:visible, .proof-edit-delete:visible, .proof-review-close").AllAsync())
        {
            await control.ScrollIntoViewIfNeededAsync();
            var rect = (await control.BoundingBoxAsync())!;
            Assert.True(rect.Width >= 44 && rect.Height >= 44);
            Assert.InRange(rect.X, 0, width - rect.Width + 1);
            Assert.True(await control.EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth + 1"));
        }
        await page.Locator(".proof-edit-zoom-in").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".proof-review-close")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".proof-review-dialog")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".proof-page-preview").First).ToBeFocusedAsync();
        await cdp.DetachAsync();
    }

    [Fact]
    public async Task WheelZoomAnchorsAtPointer_AndSpaceDragTemporarilyPans()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, false);
        await UploadAsync(page, await ReportsAsync(page, false));
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ReadyAsync(page);
        var stage = page.Locator(".proof-edit-stage");
        var sheet = page.Locator(".proof-edit-sheet");
        var bounds = (await stage.BoundingBoxAsync())!;
        var centerX = bounds.X + bounds.Width / 2;
        var centerY = bounds.Y + bounds.Height / 2;
        await page.Mouse.MoveAsync(centerX, centerY);
        var fitted = (await sheet.BoundingBoxAsync())!;
        await page.Mouse.WheelAsync(0, -120);
        await page.WaitForFunctionAsync("width => document.querySelector('.proof-edit-sheet').getBoundingClientRect().width > width + 0.1", (double)fitted.Width);
        var enlarged = (await sheet.BoundingBoxAsync())!;
        await page.Mouse.WheelAsync(0, 120);
        await page.WaitForFunctionAsync("width => document.querySelector('.proof-edit-sheet').getBoundingClientRect().width < width - 0.1", (double)enlarged.Width);

        // Make both dimensions larger than the stage so clamping cannot obscure
        // whether the same image point stays beneath the pointer while zooming.
        for (var i = 0; i < 5; i++) await page.Locator(".proof-edit-zoom-in").ClickAsync();
        await page.Locator(".proof-edit-zoom-in").FocusAsync();
        var beforeButtonSpace = (await sheet.BoundingBoxAsync())!;
        await page.Keyboard.PressAsync("Space");
        await page.WaitForFunctionAsync("width => document.querySelector('.proof-edit-sheet').getBoundingClientRect().width > width + 0.1", (double)beforeButtonSpace.Width);
        bounds = (await stage.BoundingBoxAsync())!;
        var anchorX = bounds.X + bounds.Width * .57f;
        var anchorY = bounds.Y + bounds.Height * .55f;
        await page.Mouse.MoveAsync(anchorX, anchorY);
        var before = (await sheet.BoundingBoxAsync())!;
        Assert.True(before.Width > bounds.Width + 100 && before.Height > bounds.Height + 100);
        var imageX = (anchorX - before.X) / before.Width;
        var imageY = (anchorY - before.Y) / before.Height;
        await page.Mouse.WheelAsync(0, -80);
        await page.WaitForFunctionAsync("width => document.querySelector('.proof-edit-sheet').getBoundingClientRect().width > width + 0.1", (double)before.Width);
        var after = (await sheet.BoundingBoxAsync())!;
        Assert.InRange((anchorX - after.X) / after.Width, imageX - .002, imageX + .002);
        Assert.InRange((anchorY - after.Y) / after.Height, imageY - .002, imageY + .002);
        await page.Mouse.WheelAsync(0, 80);
        await page.WaitForFunctionAsync("width => document.querySelector('.proof-edit-sheet').getBoundingClientRect().width < width - 0.1", (double)after.Width);

        await stage.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        var geometry = await Areas(page).First.EvaluateAsync<string>("e => ['x','y','width','height'].map(key => e.getAttribute(key)).join(',')");
        var priorPan = (await sheet.BoundingBoxAsync())!;
        await page.Mouse.MoveAsync(centerX, centerY);
        await page.Keyboard.DownAsync("Space");
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(centerX + 45, centerY + 35, new() { Steps = 5 });
        await page.Mouse.UpAsync();
        await page.Keyboard.UpAsync("Space");
        var panned = (await sheet.BoundingBoxAsync())!;
        Assert.True(Math.Abs(panned.X - priorPan.X) > 10 && Math.Abs(panned.Y - priorPan.Y) > 10);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        Assert.Equal(geometry, await Areas(page).First.EvaluateAsync<string>("e => ['x','y','width','height'].map(key => e.getAttribute(key)).join(',')"));
        await Assertions.Expect(page.Locator(".proof-edit-move")).ToHaveAttributeAsync("aria-pressed", "false");

        await page.Mouse.MoveAsync(centerX, centerY);
        await page.Mouse.DownAsync(new() { Button = MouseButton.Middle });
        await page.Mouse.MoveAsync(centerX - 30, centerY - 25, new() { Steps = 5 });
        await page.Mouse.UpAsync(new() { Button = MouseButton.Middle });
        var middlePanned = (await sheet.BoundingBoxAsync())!;
        Assert.True(Math.Abs(middlePanned.X - panned.X) > 10 && Math.Abs(middlePanned.Y - panned.Y) > 10);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        Assert.Equal(geometry, await Areas(page).First.EvaluateAsync<string>("e => ['x','y','width','height'].map(key => e.getAttribute(key)).join(',')"));

        // Starting from a focused zoom control must also allow Space-drag,
        // without accidentally activating that control when Space is released.
        await page.Locator(".proof-edit-zoom-in").FocusAsync();
        await page.Keyboard.DownAsync("Space");
        await page.Mouse.MoveAsync(centerX, centerY);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(centerX + 30, centerY + 25, new() { Steps = 5 });
        await page.Mouse.UpAsync();
        await page.Keyboard.UpAsync("Space");
        var toolbarPanned = (await sheet.BoundingBoxAsync())!;
        Assert.True(Math.Abs(toolbarPanned.X - middlePanned.X) > 10 && Math.Abs(toolbarPanned.Y - middlePanned.Y) > 10);
        Assert.InRange(toolbarPanned.Width, middlePanned.Width - .1, middlePanned.Width + .1);
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(1);
        Assert.Equal(geometry, await Areas(page).First.EvaluateAsync<string>("e => ['x','y','width','height'].map(key => e.getAttribute(key)).join(',')"));

        // Releasing Space restores drawing instead of leaving the editor in pan mode.
        await page.Mouse.MoveAsync(bounds.X + bounds.Width * .2f, bounds.Y + bounds.Height * .2f);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(bounds.X + bounds.Width * .2f + 45, bounds.Y + bounds.Height * .2f + 35, new() { Steps = 5 });
        await page.Mouse.UpAsync();
        await Assertions.Expect(Areas(page)).ToHaveCountAsync(2);
        await SavedAsync(page);
        await SaveEvidenceAsync(page, "wheel-zoom-space-pan");

        await page.EvaluateAsync("""
            () => {
                window.__proofCtrlWheelDefaultPrevented = null;
                document.addEventListener('wheel', event => {
                    if (event.ctrlKey) window.__proofCtrlWheelDefaultPrevented = event.defaultPrevented;
                });
            }
            """);
        await page.Keyboard.DownAsync("Control");
        await page.Mouse.WheelAsync(0, -120);
        await page.WaitForFunctionAsync("() => window.__proofCtrlWheelDefaultPrevented !== null");
        await page.Keyboard.UpAsync("Control");
        Assert.False(await page.EvaluateAsync<bool>("window.__proofCtrlWheelDefaultPrevented"));
    }

    [Theory]
    [InlineData(1280, 900, false)]
    [InlineData(780, 1688, true)]
    public async Task NativeTwoHundredPercentZoom_LeavesEditingAndReviewUsable(int width, int height, bool dark)
    {
        // Full headless Chrome reads its real zoom preference; viewport resizing,
        // device scale emulation and pinch/pageScaleFactor are not browser zoom.
        var profile = Directory.CreateTempSubdirectory("lwc-proof-zoom-");
        try
        {
            var settings = profile.CreateSubdirectory("Default");
            await File.WriteAllTextAsync(Path.Combine(settings.FullName, "Preferences"),
                JsonSerializer.Serialize(new { partition = new { default_zoom_level = new { x = Math.Log(2) / Math.Log(1.2) } } }));

            using var playwright = await Playwright.CreateAsync();
            await using var context = await playwright.Chromium.LaunchPersistentContextAsync(profile.FullName, new()
            {
                Channel = "chromium", Headless = true, ViewportSize = ViewportSize.NoViewport,
                BaseURL = App.BaseAddress.ToString(),
                Args = [$"--window-size={width},{height}"], ReducedMotion = ReducedMotion.Reduce,
                ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
            });
            context.SetDefaultTimeout(15_000);
            await context.RouteAsync("**/*", route => route.Request.Method == "GET" ? route.ContinueAsync() : route.AbortAsync());
            var page = await PrepareAsync(context, false);
            await page.BringToFrontAsync();
            await UploadAsync(page, await ReportsAsync(page, false));
            var original = await SourcesAsync(page);
            await page.Locator(".proof-page-preview").First.ClickAsync();
            await ReadyAsync(page);
            var cdp = await context.NewCDPSessionAsync(page);
            var metrics = (await cdp.SendAsync("Page.getLayoutMetrics"))!.Value;
            Assert.Equal(2, metrics.GetProperty("cssVisualViewport").GetProperty("zoom").GetDouble(), 4);
            Assert.Equal(1, metrics.GetProperty("cssVisualViewport").GetProperty("scale").GetDouble(), 4);
            Assert.InRange(await page.EvaluateAsync<double>("innerWidth"), width / 2.0 - 30, width / 2.0 + 1);
            await DrawAsync(page, 50, 170, 600, 170);
            await page.Locator(".proof-edit-zoom-in").ClickAsync();
            await page.Locator(".proof-edit-zoom-in").ClickAsync();
            var zoomedArea = (await page.Locator(".proof-edit-sheet rect[data-area]").BoundingBoxAsync())!;
            var editingView = (await page.Locator(".proof-edit-stage").BoundingBoxAsync())!;
            Assert.InRange(zoomedArea.X + zoomedArea.Width / 2, editingView.X, editingView.X + editingView.Width);
            Assert.InRange(zoomedArea.Y + zoomedArea.Height / 2, editingView.Y, editingView.Y + editingView.Height);
            await page.Locator(".proof-edit-stage").FocusAsync();
            await page.Keyboard.PressAsync("Alt+ArrowRight");
            var name = $"native-200-percent-{width}-{(dark ? "dark" : "light")}";
            await SaveEvidenceAsync(page, name, cdp);
            await File.WriteAllTextAsync(Path.Combine(EvidenceDirectory(), name + ".json"), metrics.GetRawText());
            Assert.True(await page.Locator(".proof-review-dialog").EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth + 1"));
            Assert.True(await page.Locator(".proof-review-dialog").EvaluateAsync<bool>("""
                dialog => {
                    const d = dialog.getBoundingClientRect();
                    return ['.proof-review-close', '.proof-edit-fit'].every(selector => {
                        const b = dialog.querySelector(selector).getBoundingClientRect();
                        return b.top >= d.top && b.bottom <= d.bottom;
                    });
                }
                """), "Close and zoom controls must remain visible at native 200% zoom.");
            await SavedAsync(page);
            AssertFlattened(original[0], (await SourcesAsync(page))[0]);
            await SaveEvidenceAsync(page, name + "-saved", cdp);
            await page.Locator(".proof-review-close").ClickAsync();
            await Assertions.Expect(page.Locator(".proof-page-preview").First).ToBeFocusedAsync();
        }
        finally { profile.Delete(recursive: true); }
    }

    private static string EvidenceDirectory()
    {
        var root = Environment.GetEnvironmentVariable("RUNNER_TEMP");
        var path = root is null ? Path.Combine(FindRepositoryRoot(), ".artifacts", "proof-redaction", "renders")
            : Path.Combine(root, "test-results", "proof-redaction");
        Directory.CreateDirectory(path);
        return path;
    }

    internal static async Task SaveEvidenceAsync(IPage page, string name, ICDPSession? cdp = null)
    {
        var path = Path.Combine(EvidenceDirectory(), name + ".png");
        if (cdp is null) await page.ScreenshotAsync(new() { Path = path });
        else
        {
            // Capture the compositor at native zoom without Playwright's CSS-viewport clip.
            var screenshot = (await cdp.SendAsync("Page.captureScreenshot", new Dictionary<string, object>
            { ["format"] = "png", ["fromSurface"] = true, ["captureBeyondViewport"] = false }))!.Value;
            await File.WriteAllBytesAsync(path, Convert.FromBase64String(screenshot.GetProperty("data").GetString()!));
        }
    }

    private static Task TouchAsync(ICDPSession cdp, string type, params (float x, float y)[] points) => cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object>
    { ["type"] = type, ["touchPoints"] = points.Select((p, index) => new { x = p.x, y = p.y, id = index + 1 }).ToArray() });

    private static async Task<IPage> PrepareAsync(IBrowserContext context, bool onboarding)
    {
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding);
        // These are intercepted requests; no application or synthetic report reaches the server.
        await context.RouteAsync("**/api/application/**", route => route.FulfillAsync(new()
        { Status = 200, ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}""" }));
        while (await page.Locator(".proof-page-remove").CountAsync() > 0) await page.Locator(".proof-page-remove").First.ClickAsync();
        await page.EvaluateAsync("""
            () => {
                sessionStorage.setItem('contactEmail','synthetic@example.test');
                sessionStorage.setItem('biomarkerData', JSON.stringify({DateOfBirth:{Year:1980,Month:5,Day:20},Biomarkers:[{
                    Date:'2026-10-01',Wbc1000cellsuL:6.1,LymPc:31,McvFL:89,RdwPc:12.5,AlbGL:43,AlpUL:72,CreatUmolL:82,GluMmolL:5,CrpMgL:1.2
                }]}));
            }
            """);
        return page;
    }

    private static async Task<FilePayload[]> ReportsAsync(IPage page, bool pdf)
    {
        var images = await page.EvaluateAsync<string[]>("""
            pdf => (pdf ? [1,2,2,2] : [1,2]).map((number, index) => {
                const canvas = document.createElement('canvas'); canvas.width=1000; canvas.height=1300;
                const c=canvas.getContext('2d'); c.fillStyle='#fff'; c.fillRect(0,0,1000,1300);
                c.fillStyle='#183b47'; c.font='bold 36px Arial'; c.fillText('EXAMPLE LABORATORY '+number,60,85);
                c.fillStyle='#111'; c.font='28px Arial';
                ['Name: Example Athlete','Address: 123 Example Street','Patient ID: EXAMPLE-012345'].forEach((s,i)=>c.fillText(s,60,210+i*55));
                const albumin = index === 2 ? 'Albumin: 48 g/L' : 'Albumin: 43 g/L';
                ['Collection date: 1 October 2026',albumin,'Glucose: 5.0 mmol/L','Creatinine: 82 µmol/L','Source: Example Laboratory'].forEach((s,i)=>c.fillText(s,60,410+i*65));
                if (pdf) {
                    c.font='12px Arial'; c.fillStyle='#687479';
                    c.fillText(index === 3 ? 'Specimen 008' : 'Specimen 006',60,615);
                }
                return canvas.toDataURL('image/png');
            })
            """, pdf);
        if (!pdf) return images.Select((source, index) => new FilePayload
        { Name = $"Synthetic report {index + 1}.png", MimeType = "image/png", Buffer = Convert.FromBase64String(source.Split(',')[1]) }).ToArray();
        // Deterministic PDF rasterization at the converter boundary. The separate
        // rendered review also exercises the real pinned PDF.js with a two-page PDF.
        await page.EvaluateAsync("""
            images => {
                window.pdfjsLib = {
                    GlobalWorkerOptions: {},
                    getDocument({ data }) {
                        const variant = new Uint8Array(data).at(-1);
                        const singlePage = (variant >= 1 && variant <= 3) || variant === 6;
                        const reprint = variant === 0 || singlePage;
                        const width = reprint ? 1200 : 1000, height = reprint ? 1520 : 1300;
                        return { promise: Promise.resolve({
                            fingerprints: ['shared test document', 'shared revision'],
                            numPages: singlePage ? 1 : 2,
                            getPage: async n => ({
                                getViewport: () => ({ width, height }),
                                render: ({ canvasContext }) => ({ promise: (async () => {
                                    const image = new Image();
                                    const index = singlePage ? (variant === 6 ? 1 : variant) : n - 1;
                                    image.src = images[variant === 4 && n === 1 ? 2 : index];
                                    await image.decode();
                                    canvasContext.fillStyle = '#fff';
                                    canvasContext.fillRect(0, 0, width, height);
                                    if (reprint) canvasContext.drawImage(image, 125, 88, 950, 1235);
                                    else canvasContext.drawImage(image, 0, 0);
                                })() })
                            }),
                            destroy: async () => {}
                        }) };
                    }
                };
            }
            """, images);
        return [new() { Name = "Synthetic report.pdf", MimeType = "application/pdf", Buffer = Encoding.ASCII.GetBytes("%PDF synthetic converter fixture") }];
    }

    private static async Task UploadAsync(IPage page, FilePayload[] files)
    {
        await page.Locator("#proofPicInput").SetInputFilesAsync(files);
        await page.WaitForFunctionAsync("() => !document.querySelector('#proofPicInput').disabled");
    }
    private static Task<string[]> SourcesAsync(IPage page) => page.EvaluateAsync<string[]>("proofPics.slice()");
    private static Task ReadyAsync(IPage page) => page.WaitForFunctionAsync("() => !!document.querySelector('.proof-edit-sheet:not([hidden])')");
    private static ILocator Areas(IPage page) => page.Locator(".proof-edit-sheet rect[data-area]");
    private static Task SavedAsync(IPage page) => page.WaitForFunctionAsync("() => !document.querySelector('#proofPicInput').disabled");
    private static async Task DrawAsync(IPage page, float x, float y, float width, float height)
    {
        var b = (await page.Locator(".proof-edit-sheet").BoundingBoxAsync())!;
        await page.Mouse.MoveAsync(b.X + x * b.Width / 1000, b.Y + y * b.Height / 1300);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(b.X + (x + width) * b.Width / 1000, b.Y + (y + height) * b.Height / 1300, new() { Steps = 8 });
        await page.Mouse.UpAsync();
    }
    private static void AssertFlattened(string original, string applied)
    {
        var bytes = Convert.FromBase64String(applied.Split(',')[1]);
        Assert.InRange(bytes.Length, 1, 1572864);
        using var before = Image.Load<Rgba32>(Convert.FromBase64String(original.Split(',')[1]));
        using var after = Image.Load<Rgba32>(bytes);
        Assert.Equal(before.Size, after.Size);
        Assert.Null(after.Metadata.ExifProfile);
        for (var y = 180; y < 330; y++) for (var x = 60; x < 640; x++)
        {
            var pixel = after[x,y];
            Assert.True(pixel.R < 12 && pixel.G < 12 && pixel.B < 12 && pixel.A == 255, $"Hidden pixel {x},{y} is not opaque black.");
        }
        long difference = 0; var glyphs = 0;
        for (var y = 370; y < 730; y++) for (var x = 40; x < 950; x++)
        {
            var a = before[x,y]; var b = after[x,y];
            difference += Math.Abs(a.R-b.R) + Math.Abs(a.G-b.G) + Math.Abs(a.B-b.B);
            if (b.R < 90 && b.G < 90 && b.B < 90) glyphs++;
        }
        Assert.True(difference / (360.0 * 910 * 3) < 3, "Unmarked evidence changed beyond encoding tolerance.");
        Assert.True(glyphs > 2000, "Dates, source, lab values and units must retain readable glyphs.");
    }
}
