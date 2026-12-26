using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.ChatGpt;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using System.Text;
using LongevityWorldCup.Website.Middleware;

namespace LongevityWorldCup.Website.Controllers;

[Controller]
[Route("ai")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class AiController(LeaderboardFactsService facts) : Controller
{
    [HttpGet("leaderboard.md")]
    [HttpHead("leaderboard.md")]
    public IActionResult GetLeaderboardFacts() => RenderMarkdown(facts.GetLeaderboardMarkdown());

    [HttpGet("athlete-names.md")]
    [HttpHead("athlete-names.md")]
    public IActionResult GetAthleteNames() => RenderMarkdown(facts.GetAthleteNamesMarkdown());

    [HttpGet("league/{slug}.md")]
    [HttpHead("league/{slug}.md")]
    public IActionResult GetLeague(string slug)
    {
        var view = LeaderboardViewCatalog.Find(slug);
        if (view is null) return NotFound();
        if (RouteCanonicalization.RedirectToCanonical(HttpContext, view.MarkdownPath)) return new EmptyResult();
        return RenderMarkdown(facts.GetLeagueMarkdown(view.Slug)!);
    }

    [HttpGet("athlete/{slug}.md")]
    [HttpHead("athlete/{slug}.md")]
    public IActionResult GetAthlete(string slug)
    {
        var document = facts.GetAthleteMarkdown(slug);
        if (document is null) return NotFound();
        var path = "/ai/athlete/" + AthleteSlug.Normalize(slug).Replace('_', '-') + ".md";
        if (RouteCanonicalization.RedirectToCanonical(HttpContext, path)) return new EmptyResult();
        return RenderMarkdown(document);
    }

    [HttpGet("/llms.txt")]
    [HttpHead("/llms.txt")]
    [HttpGet("/llms-full.txt")]
    [HttpHead("/llms-full.txt")]
    [HttpGet("index.md")]
    [HttpHead("index.md")]
    [HttpGet("/.well-known/agent-card.json")]
    [HttpHead("/.well-known/agent-card.json")]
    [HttpGet(McpDiscovery.CatalogPath)]
    [HttpHead(McpDiscovery.CatalogPath)]
    [HttpGet(McpDiscovery.CardPath)]
    [HttpHead(McpDiscovery.CardPath)]
    [HttpGet(McpDiscovery.ManifestPath)]
    [HttpHead(McpDiscovery.ManifestPath)]
    [HttpGet(McpDiscovery.WellKnownPath)]
    [HttpHead(McpDiscovery.WellKnownPath)]
    public IActionResult GetDiscoveryDocument()
    {
        var path = Request.Path.Value!;
        var mediaType = path switch
        {
            "/llms.txt" or "/llms-full.txt" => "text/plain",
            "/ai/index.md" => "text/markdown",
            McpDiscovery.CatalogPath => McpDiscovery.CatalogType,
            McpDiscovery.CardPath => McpDiscovery.CardType,
            _ => "application/json"
        };
        return facts.GetDocumentForPath(path) is { } document ? RenderMarkdown(document, mediaType) : NotFound();
    }

    [HttpGet("athletes.md")]
    [HttpHead("athletes.md")]
    public IActionResult RedirectAthletes()
    {
        return RedirectPermanent(Request.PathBase.Add("/ai/leaderboard.md").ToUriComponent() + Request.QueryString.ToUriComponent());
    }

    private IActionResult RenderMarkdown(LeaderboardFactsDocument document, string mediaType = "text/markdown")
    {
        var eTag = PublicGetCacheHeaders.BuildWeakContentETag(document.Markdown);

        PublicGetCacheHeaders.Apply(Response, PublicGetCacheHeaders.AiFactsCacheControl, PublicGetCacheHeaders.AiFactsMaxAgeSeconds, eTag, document.LastModifiedUtc);
        Response.Headers["X-Robots-Tag"] = "index, follow";
        // Keep both discovery formats available while identifying one URL for identical content.
        var canonicalPath = Request.Path.Value switch
        {
            "/ai/index.md" => "/llms.txt",
            McpDiscovery.WellKnownPath => McpDiscovery.ManifestPath,
            _ => Request.Path.ToUriComponent()
        };
        Response.Headers.Append("Link", $"<{SitemapService.SiteBaseUrl}{canonicalPath}>; rel=\"canonical\"");
        if (PublicGetCacheHeaders.RequestHasMatchingETag(Request.Headers, eTag))
            return StatusCode(StatusCodes.Status304NotModified);

        if (HttpMethods.IsHead(Request.Method))
        {
            Response.ContentType = mediaType + "; charset=utf-8";
            Response.ContentLength = Encoding.UTF8.GetByteCount(document.Markdown);
            return new EmptyResult();
        }

        return Content(document.Markdown, mediaType + "; charset=utf-8");
    }
}
