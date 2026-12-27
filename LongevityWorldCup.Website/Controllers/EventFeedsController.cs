using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class EventFeedsController(EventDataService events, AthleteDataService athletes, AssetVersionProvider versions) : ControllerBase
{
    [HttpGet(EventSyndication.RssPath)]
    [HttpHead(EventSyndication.RssPath)]
    public IActionResult Rss() => Render(atom: false);

    [HttpGet(EventSyndication.AtomPath)]
    [HttpHead(EventSyndication.AtomPath)]
    public IActionResult Atom() => Render(atom: true);

    private IActionResult Render(bool atom)
    {
        var xml = EventSyndication.Build(events.GetFeedCandidates(), athletes.GetEventFeedAthleteNames(), atom, versions);
        var eTag = PublicGetCacheHeaders.BuildWeakContentETag(xml);
        PublicGetCacheHeaders.Apply(Response, PublicGetCacheHeaders.AthleteSnapshotCacheControl,
            PublicGetCacheHeaders.AthleteSnapshotMaxAgeSeconds, eTag);
        if (PublicGetCacheHeaders.RequestHasMatchingETag(Request.Headers, eTag))
            return StatusCode(StatusCodes.Status304NotModified);
        var mediaType = atom ? "application/atom+xml; charset=utf-8" : "application/rss+xml; charset=utf-8";
        if (HttpMethods.IsHead(Request.Method))
        {
            Response.ContentType = mediaType;
            Response.ContentLength = xml.Length;
            return new EmptyResult();
        }
        return File(xml, mediaType);
    }
}
