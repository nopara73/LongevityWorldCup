using Microsoft.AspNetCore.Mvc;

namespace LongevityWorldCup.Website.ChatGpt;

[ApiExplorerSettings(IgnoreApi = true)]
public sealed class PluginInformationController : Controller
{
    [HttpGet("/plugin/support")]
    public IActionResult Support() => View("~/Views/Plugin/Information.cshtml", model: "Plugin support");

    [HttpGet("/plugin/terms")]
    public IActionResult Terms() => View("~/Views/Plugin/Information.cshtml", model: "Plugin terms");
}
