using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Middleware;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using System.Security.Cryptography;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/internal-tools/session")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalToolsController(Config config, OperatorPasskeys keys,
    IUserStore<IdentityUser> store, IPasskeyHandler<IdentityUser> handler) : ControllerBase
{
    internal const string Role = "InternalTools";
    public sealed record SignInRequest(string? Secret, string? RecoveryCode = null);
    public sealed record CredentialRequest(string CredentialJson, string? Secret = null, string? Code = null);
    private sealed record RegistrationFlow(string? State, OperatorPasskeys.Registration? Prior);
    private sealed record AssertionFlow(string? State, OperatorPasskeys.Registration? Prior,
        OperatorPasskeys.Registration? Pending = null);

    private bool ValidSecret(string? secret) => Request.IsHttps && secret is { Length: > 0 and <= 1024 } &&
        SecretHashVerifier.Verify(secret, config.CustomEventDesignerSecretHash) == SecretVerificationResult.Verified;

    private bool PublicOrigin => Request.IsHttps &&
        Request.Host.Host.Equals("longevityworldcup.com", StringComparison.OrdinalIgnoreCase) &&
        Request.Headers.Origin.ToString().Equals("https://longevityworldcup.com", StringComparison.OrdinalIgnoreCase);

    [HttpPost]
    [Consumes("application/json")]
    [EnableRateLimiting(PublicWorkLimits.Operator)]
    [RequestSizeLimit(8 * 1024)]
    public async Task<IActionResult> Open([FromBody] SignInRequest request)
    {
        if (!Request.IsHttps) return Unauthorized();
        var current = keys.Read();
        if (current is null)
            return ValidSecret(request.Secret) ? await SignInOperator(null) : Unauthorized();
        if (!PublicOrigin) return Unauthorized();
        if (!string.IsNullOrWhiteSpace(request.RecoveryCode))
        {
            var code = OperatorPasskeys.Hash(request.RecoveryCode);
            if (!current.Codes.Contains(code) || !ValidSecret(request.Secret)) return Unauthorized();
            var remaining = current.Codes.Where(c => c != code).ToArray();
            if (!keys.Save(current, current with { Codes = remaining })) return Unauthorized();
            return await SignInOperator(current.Version);
        }

        // Do not check or disclose the password until the assertion succeeds.
        var options = await handler.MakeRequestOptionsAsync(OperatorKeyStore.Account, HttpContext);
        keys.Remember(HttpContext, new AssertionFlow(options.AssertionState, current));
        return Accepted(new { Options = options.RequestOptionsJson });
    }

    [HttpPost("enroll")]
    [Consumes("application/json")]
    [EnableRateLimiting(PublicWorkLimits.Operator)]
    [RequestSizeLimit(8 * 1024)]
    public async Task<IActionResult> Enroll([FromBody] SignInRequest request)
    {
        if (!PublicOrigin || string.IsNullOrWhiteSpace(request.RecoveryCode)) return Unauthorized();
        var prior = keys.Read();
        if (!keys.CanEnroll(prior, request.RecoveryCode) || !ValidSecret(request.Secret)) return Unauthorized();
        var options = await handler.MakeCreationOptionsAsync(new PasskeyUserEntity
        {
            Id = OperatorPasskeys.UserId, Name = "operator", DisplayName = "Longevity World Cup"
        }, HttpContext);
        keys.Remember(HttpContext, new RegistrationFlow(options.AttestationState, prior));
        return Ok(new { Options = options.CreationOptionsJson });
    }

    [HttpPost("register")]
    [Consumes("application/json")]
    [EnableRateLimiting(PublicWorkLimits.Operator)]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Register([FromBody] CredentialRequest request)
    {
        if (!PublicOrigin || keys.Take<RegistrationFlow>(HttpContext) is not { } flow) return Unauthorized();
        var result = await handler.PerformAttestationAsync(new PasskeyAttestationContext
        {
            HttpContext = HttpContext, CredentialJson = request.CredentialJson, AttestationState = flow.State
        });
        if (!result.Succeeded || result.UserEntity?.Id != OperatorPasskeys.UserId) return Unauthorized();

        var codes = Enumerable.Range(0, 8).Select(_ => Convert.ToHexString(RandomNumberGenerator.GetBytes(16))).ToArray();
        var next = new OperatorPasskeys.Registration(Guid.NewGuid().ToString("N"), result.Passkey,
            codes.Select(OperatorPasskeys.Hash).ToArray());
        ((OperatorKeyStore)store).Candidate = result.Passkey;
        var test = await handler.MakeRequestOptionsAsync(OperatorKeyStore.Account, HttpContext);
        keys.Remember(HttpContext, new AssertionFlow(test.AssertionState, flow.Prior, next));
        return Ok(new { Codes = codes, Options = test.RequestOptionsJson });
    }

    [HttpPost("verify")]
    [Consumes("application/json")]
    [EnableRateLimiting(PublicWorkLimits.Operator)]
    [RequestSizeLimit(32 * 1024)]
    public async Task<IActionResult> Verify([FromBody] CredentialRequest request)
    {
        if (!PublicOrigin || keys.Take<AssertionFlow>(HttpContext) is not { } flow) return Unauthorized();
        var active = flow.Pending ?? flow.Prior!;
        ((OperatorKeyStore)store).Candidate = active.Passkey;
        var result = await handler.PerformAssertionAsync(new PasskeyAssertionContext
        {
            HttpContext = HttpContext, CredentialJson = request.CredentialJson, AssertionState = flow.State
        });
        if (!result.Succeeded || result.User.Id != OperatorPasskeys.UserId) return Unauthorized();
        if (flow.Pending is not null)
        {
            if (request.Code is null || active.Codes[0] != OperatorPasskeys.Hash(request.Code)) return Unauthorized();
            active = active with { Codes = active.Codes[1..] };
        }
        else if (!ValidSecret(request.Secret)) return Unauthorized();

        if (!keys.Save(flow.Prior, active with { Passkey = result.Passkey })) return Unauthorized();
        return await SignInOperator(active.Version);
    }

    private async Task<IActionResult> SignInOperator(string? version)
    {
        const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, Role)], scheme);
        if (version is not null) identity.AddClaim(new Claim(OperatorPasskeys.VersionClaim, version));
        await HttpContext.SignInAsync(scheme, new ClaimsPrincipal(identity));
        return NoContent();
    }

    [HttpDelete]
    public async Task<IActionResult> Close()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }
}
