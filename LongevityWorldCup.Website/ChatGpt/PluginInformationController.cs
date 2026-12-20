using Microsoft.AspNetCore.Mvc;

namespace LongevityWorldCup.Website.ChatGpt;

[ApiExplorerSettings(IgnoreApi = true)]
public sealed class PluginInformationController : Controller
{
    [HttpGet("/plugin/censor")]
    public IActionResult Censor()
    {
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; worker-src 'self'; " +
            "style-src 'self'; img-src 'self' data: blob:; font-src 'self' blob: data:; connect-src 'none'; " +
            "form-action 'none'; base-uri 'none'; frame-ancestors 'none'";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return View("~/Views/Plugin/Censor.cshtml", ProofPrivacy.Shared);
    }

    [HttpGet("/plugin/support")]
    [HttpHead("/plugin/support")]
    public IActionResult Support()
    {
        if (!HttpMethods.IsHead(Request.Method))
            return View("~/Views/Plugin/Information.cshtml", model: "Plugin support");

        Response.ContentType = "text/html; charset=utf-8";
        return new EmptyResult();
    }

    [HttpGet("/plugin/terms")]
    public IActionResult Terms() => View("~/Views/Plugin/Information.cshtml", model: "Plugin terms");
}
