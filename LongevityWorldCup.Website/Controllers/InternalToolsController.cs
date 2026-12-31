using LongevityWorldCup.Website.Middleware;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/internal-tools/session")]
public sealed class InternalToolsController(Config config) : ControllerBase
{
    internal const string Role = "InternalTools";
    public sealed record SignInRequest(string? Secret);

    [HttpPost]
    [Consumes("application/json")]
    [EnableRateLimiting(PublicWorkLimits.Operator)]
    [RequestSizeLimit(8 * 1024)]
    public async Task<IActionResult> Open([FromBody] SignInRequest request)
    {
        if (!Request.IsHttps || request.Secret is not { Length: > 0 and <= 1024 } ||
            SecretHashVerifier.Verify(request.Secret, config.CustomEventDesignerSecretHash) != SecretVerificationResult.Verified)
            return Unauthorized();

        const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, Role)], scheme);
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
