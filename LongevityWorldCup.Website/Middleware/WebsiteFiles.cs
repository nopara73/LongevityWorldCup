using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace LongevityWorldCup.Website.Middleware;

internal static class WebsiteFiles
{
    public static void UseWebsiteCompression(this WebApplication app)
    {
        // With a wildcard the dynamic provider can pick an explicitly excluded
        // coding. Only use the file negotiation below for these asset requests.
        app.UseWhen(context => !IsFrontendAsset(context.Request.Path)
                || !context.Request.Headers.AcceptEncoding.Any(value => value?.Contains('*') == true),
            branch => branch.UseResponseCompression());
    }

    public static void UseWebsiteFiles(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.Use(next =>
            {
                var br = Variant(app, next, "br", ".br");
                var gzip = Variant(app, next, "gzip", ".gz");
                return context =>
                {
                    var request = context.Request;
                    if (!IsFrontendAsset(request.Path) || request.Headers.ContainsKey(HeaderNames.Range) ||
                        (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)))
                        return next(context);

                    return PreferredEncoding(request) switch
                    {
                        "br" => br.Invoke(context),
                        "gzip" => gzip.Invoke(context),
                        _ => next(context)
                    };
                };
            });
        }

        app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = file => PrepareResponse(file) });
    }

    // Explicit choices (including q=0) override the wildcard. Prefer the
    // published Brotli file on a tie without changing dynamic compression.
    private static string? PreferredEncoding(HttpRequest request)
    {
        double? br = null, gzip = null;
        double wildcard = 0, identity = 0;
        foreach (var coding in request.GetTypedHeaders().AcceptEncoding)
        {
            var quality = coding.Quality ?? 1;
            if (coding.Value.Equals("br", StringComparison.OrdinalIgnoreCase)) br = quality;
            else if (coding.Value.Equals("gzip", StringComparison.OrdinalIgnoreCase)) gzip = quality;
            else if (coding.Value.Equals("identity", StringComparison.OrdinalIgnoreCase)) identity = quality;
            else if (coding.Value.Equals("*", StringComparison.Ordinal)) wildcard = quality;
        }
        br ??= wildcard;
        gzip ??= wildcard;
        if (br > 0 && br >= gzip && br >= identity)
            return "br";
        return gzip > 0 && gzip >= identity ? "gzip" : null;
    }

    // Preserve StaticFileMiddleware's content types, conditional responses
    // and HEAD behavior. A missing variant falls through to the original.
    private static StaticFileMiddleware Variant(WebApplication app, RequestDelegate next, string coding, string suffix) =>
        new(next, app.Environment, Options.Create(new StaticFileOptions
        {
            FileProvider = new EncodedFiles(app.Environment.WebRootFileProvider, suffix),
            OnPrepareResponse = file => PrepareResponse(file, coding)
        }), app.Services.GetRequiredService<ILoggerFactory>());

    private static bool IsFrontendAsset(PathString path) =>
        (path.StartsWithSegments("/js") && path.Value!.EndsWith(".js", StringComparison.OrdinalIgnoreCase) &&
            !path.Equals("/js/web-push-worker.js", StringComparison.OrdinalIgnoreCase)) ||
        (path.StartsWithSegments("/css") && path.Value!.EndsWith(".css", StringComparison.OrdinalIgnoreCase));

    private static void PrepareResponse(StaticFileResponseContext ctx, string? coding = null)
    {
        // A failed precondition or range request has no asset body.
        var request = ctx.Context.Request;
        var response = ctx.Context.Response;
        if (response.StatusCode >= 400)
        {
            response.Headers.CacheControl = "no-store";
            return;
        }
        if (coding is not null)
            response.Headers.ContentEncoding = coding;
        if (IsFrontendAsset(request.Path))
            response.Headers.AppendCommaSeparatedValues(HeaderNames.Vary, HeaderNames.AcceptEncoding);

        var hasVersion = request.Query.ContainsKey("v");
        var path = request.Path.Value ?? "";
        if (path == "/assets/media-kit/MediaKit.zip")
            response.ContentType = "application/zip";
        if (path == "/js/web-push-worker.js")
        {
            response.Headers["Service-Worker-Allowed"] = "/";
            response.Headers.CacheControl = "no-cache";
            return;
        }
        var isGeneratedOrAthleteImage = path.StartsWith("/athletes/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/generated/", StringComparison.OrdinalIgnoreCase);

        if (hasVersion)
        {
            response.Headers.CacheControl = "public,max-age=31536000,immutable";
            response.Headers.Expires = DateTime.UtcNow.AddYears(1).ToString("R");
        }
        else if (isGeneratedOrAthleteImage)
        {
            response.Headers.CacheControl = "public,max-age=300,must-revalidate";
            response.Headers.Expires = DateTime.UtcNow.AddMinutes(5).ToString("R");
        }
        else
        {
            response.Headers.CacheControl = "public,max-age=86400";
            response.Headers.Expires = DateTime.UtcNow.AddDays(1).ToString("R");
        }
    }

    private sealed class EncodedFiles(IFileProvider files, string suffix) : IFileProvider
    {
        public IFileInfo GetFileInfo(string subpath)
        {
            var source = files.GetFileInfo(subpath);
            var compressed = files.GetFileInfo(subpath + suffix);
            if (!source.Exists || source.IsDirectory || !compressed.Exists || compressed.IsDirectory ||
                compressed.LastModified < source.LastModified || compressed.Length == 0 || compressed.Length >= source.Length)
                return new NotFoundFileInfo(subpath);
            return compressed;
        }

        public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;
        public IChangeToken Watch(string filter) => files.Watch(filter);
    }
}
