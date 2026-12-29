using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;

namespace LongevityWorldCup.Website.Tools;

/// <summary>The API body and its validator always describe the same publication.</summary>
internal sealed class PublicJsonSnapshot
{
    // Match the MVC formatter. This encoding is only for application/json responses.
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal PublicJsonSnapshot(JsonArray items) : this(JsonSerializer.SerializeToUtf8Bytes(items, Options)) { }

    internal static PublicJsonSnapshot FromList<T>(IReadOnlyList<T> items) =>
        new(JsonSerializer.SerializeToUtf8Bytes(items, Options));

    private PublicJsonSnapshot(byte[] content)
    {
        Content = content;
        ETag = PublicGetCacheHeaders.BuildWeakContentETag(content);
    }

    internal byte[] Content { get; }
    internal string ETag { get; }

    internal IActionResult ToResult(HttpContext context, string cacheControl, int maxAgeSeconds)
    {
        PublicGetCacheHeaders.Apply(context.Response, cacheControl, maxAgeSeconds, ETag);
        if (PublicGetCacheHeaders.RequestHasMatchingETag(context.Request.Headers, ETag))
            return new StatusCodeResult(StatusCodes.Status304NotModified);

        return new FileContentResult(Content, "application/json; charset=utf-8");
    }
}
