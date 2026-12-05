using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Business.EntryBilling;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class EntryBillingBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(390, 844)]
    [InlineData(1280, 900)]
    public async Task PayerCanFinishPrivateFormAndReachExistingCheckout(int width, int height)
    {
        var store = App.Services.GetRequiredService<EntryInvoiceStore>();
        var key = store.Enroll(new BtcpayInvoiceCreateRequest(100, "USD", Guid.NewGuid().ToString("N"), null, null, new Dictionary<string, object?>()));
        var checkout = new Uri(App.BaseAddress, "/health?checkout=synthetic").AbsoluteUri;
        store.AttachCheckout(key, checkout);
        await using var context = await Browser.NewContextAsync(new() { ViewportSize = new() { Width = width, Height = height } });
        var page = await context.NewPageAsync();
        var url = new Uri(App.BaseAddress, "/billing/entry/" + key).AbsoluteUri;
        var response = await page.GotoAsync(url);
        Assert.Contains("no-store", (await response!.AllHeadersAsync())["cache-control"]);
        Assert.Equal("no-referrer", (await response.AllHeadersAsync())["referrer-policy"]);
        Assert.True(await page.GetByRole(AriaRole.Heading, new() { Name = "Billing details" }).IsVisibleAsync());
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        await page.GetByLabel("Who is paying?").SelectOptionAsync("business");
        await page.GetByLabel("Business tax ID").FillAsync("synthetic-business-id");
        await page.GetByLabel("Who is paying?").SelectOptionAsync("private");
        Assert.False(await page.GetByLabel("Business tax ID").IsVisibleAsync());
        await page.GetByLabel("Billing name").FillAsync("Fixture Payer");
        await page.GetByLabel("Billing email").FillAsync("payer@example.test");
        await page.GetByLabel("Billing country").SelectOptionAsync("DE");
        await page.GetByLabel("Street address").FillAsync("1 Example Street");
        await page.GetByLabel("City or locality").FillAsync("Fixture City");
        await page.GetByLabel("Postal code").FillAsync("12345");
        await page.GetByLabel("Send my invoice").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Continue to payment" }).ClickAsync();
        await page.WaitForURLAsync(checkout);
        Assert.True(store.Checkout(key)!.Value.Collected);
        Assert.Null(App.Services.GetRequiredService<DatabaseManager>().Run(db =>
        {
            using var query = db.CreateCommand();
            query.CommandText = "SELECT json_extract(Buyer,'$.BusinessTaxId') FROM EntryInvoiceOrders WHERE Token=$token";
            query.Parameters.AddWithValue("$token", key);
            return query.ExecuteScalar() as string;
        }));
        await page.GotoAsync(url);
        Assert.Equal(checkout, page.Url);
    }
}
