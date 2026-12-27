using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Middleware;

public sealed class SitemapMiddleware(RequestDelegate next, SitemapService sitemap)
{
    public async Task Invoke(HttpContext context)
    {
        if (!string.Equals(context.Request.Path.Value, "/sitemap.xml", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var isHead = HttpMethods.IsHead(context.Request.Method);
        if (!isHead && !HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = "GET, HEAD";
            return;
        }

        var document = sitemap.GetDocument();
        context.Response.Headers.CacheControl = "public, max-age=300, must-revalidate";
        context.Response.Headers.ETag = document.ETag;
        if (PublicGetCacheHeaders.RequestHasMatchingETag(context.Request.Headers, document.ETag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        context.Response.ContentType = "application/xml; charset=utf-8";
        context.Response.ContentLength = document.Content.Length;
        if (!isHead)
            await context.Response.Body.WriteAsync(document.Content, context.RequestAborted);
    }
}
