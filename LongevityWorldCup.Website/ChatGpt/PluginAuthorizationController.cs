using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace LongevityWorldCup.Website.ChatGpt;

internal interface ILoginDelivery
{
    Task DeliverAsync(string email, string code, CancellationToken ct);
}

internal sealed class LoginDelivery(Config config, ILogger<SmtpLongevitymaxxingEmailSender> log) : ILoginDelivery
{
    public Task DeliverAsync(string email, string code, CancellationToken ct)
    {
        const string subject = "Connect Longevity World Cup to ChatGPT";
        const string safety = "Enter this code on longevityworldcup.com only. It expires in 10 minutes. If you didn't request it, ignore this email.";
        var content = new LongevitymaxxingEmailContent(subject, $"{code}\n\n{safety}",
            new TransactionalEmail(subject).Paragraph(code).Paragraph(safety).Render());
        return new SmtpLongevitymaxxingEmailSender(config, log).SendAsync(email, "", content, ct);
    }
}

internal sealed class PluginLogins(IMemoryCache cache, ILoginDelivery sender, IConfiguration settings)
{
    internal const string DemoEmail = "reviewer@world-cup.invalid";
    private readonly object sync = new();
    private sealed record Login(string Email, string Binding, string Code) { public int Attempts; }
    public async Task<string?> Start(string email, string binding, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N");
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");
        lock (sync)
        {
            if (email != DemoEmail && cache.TryGetValue("lwc-send:" + email, out _)) return null;
            cache.Set("lwc-send:" + email, true, TimeSpan.FromMinutes(1));
            cache.Set("lwc-code:" + id, new Login(email, binding, code), TimeSpan.FromMinutes(10));
        }
        if (email != DemoEmail)
        {
            try { await sender.DeliverAsync(email, code, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { cache.Remove("lwc-code:" + id); return null; }
        }
        return id;
    }

    public string? Redeem(string id, string binding, string supplied)
    {
        lock (sync)
        {
            var key = "lwc-code:" + id;
            if (!cache.TryGetValue<Login>(key, out var login) || login == null || binding != login.Binding) return null;
            if (++login.Attempts >= 5) cache.Remove(key);
            string? expected = login.Email == DemoEmail ? settings["WorldCupPlugin:ReviewerPassword"] : login.Code;
            if (string.IsNullOrEmpty(expected) || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(supplied))) return null;
            cache.Remove(key);
            return login.Email;
        }
    }
}

[ApiExplorerSettings(IgnoreApi = true)]
public sealed class PluginAuthorizationController : Controller
{
    private const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    [HttpGet("/plugin/support")]
    public IActionResult Support() => View("~/Views/Plugin/Information.cshtml", model: "Plugin support");

    [HttpGet("/plugin/terms")]
    public IActionResult Terms() => View("~/Views/Plugin/Information.cshtml", model: "Plugin terms");

    [HttpGet("/oauth/authorize"), HttpPost("/oauth/authorize")]
    [AutoValidateAntiforgeryToken]
    public async Task<IActionResult> AuthorizePlugin(CancellationToken ct)
    {
        var request = HttpContext.GetOpenIddictServerRequest()!;
        if (!request.GetResources().SequenceEqual([PluginHost.Audience]) || request.CodeChallengeMethod != "S256" ||
            !request.GetScopes().Intersect(PluginTool.Scopes).Any())
            return BadRequest("Request the World Cup MCP resource and a supported permission with S256.");
        var fields = new Dictionary<string, string?>
        {
            ["client_id"] = request.ClientId, ["redirect_uri"] = request.RedirectUri, ["state"] = request.State,
            ["nonce"] = request.Nonce,
            ["response_type"] = request.ResponseType, ["scope"] = request.Scope, ["code_challenge"] = request.CodeChallenge,
            ["code_challenge_method"] = request.CodeChallengeMethod, ["resource"] = PluginHost.Audience
        };
        IActionResult Page(string? id = null, string? error = null, bool demo = false)
        {
            ViewData["Id"] = id;
            ViewData["Error"] = error;
            ViewData["Demo"] = demo;
            return View("~/Views/Plugin/Authorize.cshtml", fields);
        }
        if (!HttpMethods.IsPost(Request.Method)) return Page();
        var form = await Request.ReadFormAsync(ct);
        var services = HttpContext.RequestServices;
        var flow = services.GetRequiredService<PluginLogins>();
        var binding = System.Text.Json.JsonSerializer.Serialize(fields);
        string? email;
        switch (form["decision"].ToString())
        {
            case "cancel": return Forbid(Scheme);
            case "send":
                var address = form["address"].ToString().Trim().ToLowerInvariant();
                if (address.Length > 254 || !MailAddress.TryCreate(address, out var parsed) || parsed.Address != address)
                    return Page(error: "Enter a valid email address.");
                var id = await flow.Start(address, binding, ct);
                return id == null ? Page(error: "Could not send a code. Try again in a minute.") :
                    Page(id, demo: address == PluginLogins.DemoEmail);
            case "session":
                email = services.GetRequiredService<LongevitymaxxingChallengeService>()
                    .VerifiedSessionEmail(form["session"].ToString());
                if (email == null || email.Equals(PluginLogins.DemoEmail, StringComparison.OrdinalIgnoreCase))
                    return Page(error: "Your Challenge session expired. Connect by email.");
                break;
            case "link":
                email = flow.Redeem(form["challenge"].ToString(), binding, form["passcode"].ToString());
                if (email == null) return Page(form["challenge"].ToString(), "Invalid or expired code. Retry or start again.",
                    form["demo"] == "1");
                break;
            default: return BadRequest();
        }

        var db = services.GetRequiredService<PluginDb>();
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Email == email, ct);
        if (account == null)
        {
            account = new LinkedAccount { Email = email, Reviewer = email == PluginLogins.DemoEmail };
            db.Accounts.Add(account);
            await db.SaveChangesAsync(ct);
        }
        if (account.Reviewer)
        {
            var demo = services.GetRequiredService<ReviewChallenge>().Service;
            if (demo.LinkedParticipant(email) == null)
                await demo.JoinVerifiedAsync(email, "Demo Athlete", "UTC", ct, DateTimeOffset.UtcNow.AddDays(-3));
        }
        var identity = new ClaimsIdentity(Scheme);
        identity.SetClaim(Claims.Subject, account.Id);
        identity.SetScopes(request.GetScopes());
        identity.SetResources(PluginHost.Audience);
        return SignIn(new ClaimsPrincipal(identity), Scheme);
    }

    [HttpPost("/oauth/token"), IgnoreAntiforgeryToken]
    public async Task<IActionResult> Exchange()
    {
        var request = HttpContext.GetOpenIddictServerRequest()!;
        var user = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
        if (user == null || !user.HasResource(PluginHost.Audience) ||
            request.GetResources().Any(r => r != PluginHost.Audience)) return Forbid(Scheme);
        return SignIn(user, Scheme);
    }
}
