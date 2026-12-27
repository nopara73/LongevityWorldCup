using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LongevityWorldCup.Tests;

internal static class BioageBrowserActions
{
    internal static async Task EditBiomarkerAsync(IPage page, ILocator input, string value)
    {
        // Showing a result or tabbing past a validation message can leave the
        // field off screen. Bring it back before focus starts a second scroll.
        await input.ScrollIntoViewIfNeededAsync();
        await Expect(input).ToBeEditableAsync();
        await input.SelectTextAsync();
        await Expect(input).ToBeFocusedAsync();
        if (value.Length == 0)
            await page.Keyboard.PressAsync("Backspace");
        else
            await page.Keyboard.InsertTextAsync(value);
        await Expect(input).ToHaveValueAsync(value);
    }

    internal static async Task ContinueToProofsAsync(IPage page)
    {
        // Next must already be reachable. Use the destination's load marker as
        // the single navigation wait, including when the click commits immediately.
        var next = page.Locator("#continueButton");
        await Expect(next).ToBeEnabledAsync();
        await next.HoverAsync(new() { Scroll = ScrollMode.None });
        await page.Mouse.DownAsync();
        await page.Mouse.UpAsync();
        await page.WaitForDocumentLoadedAsync("/proofs");
    }
}
