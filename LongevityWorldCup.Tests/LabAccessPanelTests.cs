using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class LabAccessPanelTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/pheno-age")]
    [InlineData("/bortz-age")]
    public async Task RenderedBioagePagesUseCloudflareCountryHeaderForLabAccess(string path)
    {
        using var client = App.CreateClient();
        client.DefaultRequestHeaders.Add("CF-IPCountry", "NZ");

        var html = await client.GetStringAsync(path);

        Assert.Contains("const REQUEST_COUNTRY_CODE = 'NZ';", html);
        Assert.DoesNotContain("{{REQUEST_COUNTRY_CODE}}", html);
    }

    [Theory]
    [InlineData("/pheno-age")]
    [InlineData("/bortz-age")]
    public async Task RenderedBioagePagesUseAustralianCloudflareCountryHeaderForLabAccess(string path)
    {
        using var client = App.CreateClient();
        client.DefaultRequestHeaders.Add("CF-IPCountry", "AU");

        var html = await client.GetStringAsync(path);

        Assert.Contains("const REQUEST_COUNTRY_CODE = 'AU';", html);
        Assert.DoesNotContain("{{REQUEST_COUNTRY_CODE}}", html);
    }

    [Theory]
    [InlineData(
        "/pheno-age?labGeo=AU",
        "https://merch.longevityworldcup.com/product/phenoage-league-test-package-australia/",
        "This Australian panel covers the biomarkers for pheno age.")]
    [InlineData(
        "/bortz-age?labGeo=AU",
        "https://merch.longevityworldcup.com/product/ultimate-league-test-package-australia/",
        "This Australian panel covers the biomarkers for bortz age.")]
    public async Task AustralianLabPreviewShowsTheMatchingPanel(
        string path,
        string expectedHref,
        string expectedDescription)
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-HU"
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);
        try
        {
            await page.GotoAsync(path, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

            var panel = page.Locator(".lab-access-panel");
            await panel.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            Assert.Contains(expectedDescription, await panel.InnerTextAsync());
            Assert.Equal(expectedHref, await panel.Locator(".lab-access-link").GetAttributeAsync("href"));
            Assert.True(errors.Count == 0, $"{path}: {string.Join(Environment.NewLine, errors)}");
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    [Fact]
    public async Task BortzLab_UsesUsFallbackUntilALookupIdentifiesABlockedState()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            TimezoneId = "UTC",
            ExtraHTTPHeaders = new Dictionary<string, string> { ["CF-IPCountry"] = "US" }
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/bortz-age");
        var panel = page.Locator("#bortzLabAccessPanel");
        // The test location service returns a different country. Reusing its
        // saved response must leave the same fallback available on the next visit.
        await Assertions.Expect(panel).ToContainTextAsync("Available in most US states");
        await page.ReloadAsync();
        await Assertions.Expect(panel).ToContainTextAsync("Available in most US states");

        await page.EvaluateAsync("""
            async () => {
                const access = window.lwcBortzLabAccess;
                access.clearCache();
                const fetch = window.fetch;
                let release;
                const delayed = new Promise(resolve => { release = resolve; });
                let count = 0;
                try {
                    window.fetch = (url, ...args) => url === 'https://ipapi.co/json/'
                        ? Promise.resolve({ ok: true, json: ++count === 1 ? () => delayed
                            : async () => ({ country_code: 'US', region_code: 'NY' }) })
                        : fetch(url, ...args);
                    const older = access.refresh();
                    await access.refresh();
                    release({ country_code: 'US', region_code: 'CA' });
                    await older;
                } finally { window.fetch = fetch; }
            }
            """);
        await Assertions.Expect(panel).ToBeHiddenAsync();
        await page.ReloadAsync();
        await Assertions.Expect(panel).ToBeHiddenAsync();
    }

    [Fact]
    public async Task RenderedBioagePagesIgnoreInvalidCloudflareCountryHeader()
    {
        using var client = App.CreateClient();
        client.DefaultRequestHeaders.Add("CF-IPCountry", "NZ<script>");

        var html = await client.GetStringAsync("/pheno-age");

        Assert.Contains("const REQUEST_COUNTRY_CODE = '';", html);
        Assert.DoesNotContain("NZ<script>", html);
        Assert.DoesNotContain("{{REQUEST_COUNTRY_CODE}}", html);
    }


}
