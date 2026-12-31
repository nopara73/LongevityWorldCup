using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class OperatorPasskeyTests(PlaywrightBrowserFixture fixture)
{
    [Fact]
    public async Task ActivationRequiresProofAndSavedCodesAndClosesPasswordOnlyPaths()
    {
        const string origin = "https://longevityworldcup.com";
        const string session = "/api/internal-tools/session";
        const string secret = "local-test-only";
        await using var factory = new TestWebApplicationFactory();
        HttpClient LocalClient()
        {
            var client = factory.CreateClient(new() { BaseAddress = new Uri(origin), AllowAutoRedirect = false });
            client.DefaultRequestHeaders.Add("Origin", origin);
            return client;
        }
        using var client = LocalClient();
        using var oldSession = LocalClient();
        factory.Services.GetRequiredService<Website.Config>().CustomEventDesignerSecretHash = SecretHashVerifier.CreateHash(secret);
        var keys = factory.Services.GetRequiredService<OperatorPasskeys>();
        var db = factory.Services.GetRequiredService<DatabaseManager>();
        Assert.Equal(HttpStatusCode.NoContent, (await oldSession.PostAsJsonAsync(session, new { secret })).StatusCode);
        const string invite = "test-invitation";
        await File.WriteAllTextAsync(db.DbPath + ".enroll", OperatorPasskeys.Hash(invite));

        // Intercept the entire virtual origin. The browser talks only to the in-process test host.
        await using var context = await fixture.Browser.NewContextAsync(new()
        {
            ServiceWorkers = ServiceWorkerPolicy.Block, ViewportSize = new() { Width = 390, Height = 840 }
        });
        await context.RouteAsync("**/*", async route =>
        {
            var request = route.Request;
            if (!request.Url.StartsWith(origin + "/", StringComparison.Ordinal)) { await route.AbortAsync(); return; }
            using var message = new HttpRequestMessage(new HttpMethod(request.Method), new Uri(request.Url).PathAndQuery);
            if (request.PostDataBuffer is { } data)
            {
                message.Content = new ByteArrayContent(data);
                message.Content.Headers.TryAddWithoutValidation("Content-Type", request.Headers["content-type"]);
            }
            using var response = await client.SendAsync(message);
            await route.FulfillAsync(new()
            {
                Status = (int)response.StatusCode, BodyBytes = await response.Content.ReadAsByteArrayAsync(),
                ContentType = response.Content.Headers.ContentType?.ToString() ?? "text/plain"
            });
        });
        var page = await context.NewPageAsync();
        var cdp = await context.NewCDPSessionAsync(page);
        await cdp.SendAsync("WebAuthn.enable");
        await cdp.SendAsync("WebAuthn.addVirtualAuthenticator", new()
        {
            ["options"] = new { protocol = "ctap2", transport = "internal", hasResidentKey = true,
                hasUserVerification = true, isUserVerified = true, automaticPresenceSimulation = true }
        });
        var url = origin + "/internal/site-statistics.html";
        await page.GotoAsync(url + "#passkey");
        var password = page.Locator("#statsSecret");
        var submit = page.Locator("#statsLoginForm button[type=submit]");
        var code = page.Locator("#statsCode");
        await password.FillAsync(secret);
        await code.FillAsync(invite);
        await submit.ClickAsync();
        await Assertions.Expect(page.Locator("#statsSaveCodes")).ToBeVisibleAsync();
        Assert.True(await page.EvaluateAsync<bool>("statsLogin.scrollWidth <= statsLogin.clientWidth"));
        Assert.Null(keys.Read());
        var codes = (await page.EvaluateAsync<string>("() => fetch(statsCodes.href).then(r => r.text())"))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(8, codes.Length);
        await code.FillAsync(codes[0]);
        await submit.ClickAsync();
        await page.WaitForURLAsync(url, new() { Timeout = 10000 });
        Assert.Equal(7, keys.Read()!.Codes.Length);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("/api/site-statistics/dashboard/events")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.PostAsJsonAsync("/api/custom-events", new { secret })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await oldSession.PostAsJsonAsync(session, new { secret })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("/api/site-statistics/dashboard/events")).StatusCode);
        await client.DeleteAsync(session);
        await page.SetViewportSizeAsync(1440, 900);
        await page.ReloadAsync();
        await page.Locator("#statsAccess").ClickAsync();
        await password.FillAsync(secret);
        await submit.ClickAsync();
        await Assertions.Expect(page.Locator("#statsAccess")).ToHaveAttributeAsync("title", "Sign out of diagnostics");
        var rescue = new { secret, recoveryCode = codes[1] };
        Assert.Equal(HttpStatusCode.NoContent, (await oldSession.PostAsJsonAsync(session, rescue)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.PostAsJsonAsync(session, rescue)).StatusCode);
        Assert.Equal(6, keys.Read()!.Codes.Length);
    }
}
