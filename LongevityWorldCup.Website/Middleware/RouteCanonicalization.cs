using System.Collections.Frozen;
using System.Text.Json;

namespace LongevityWorldCup.Website.Middleware
{
    internal static class RouteCanonicalization
    {
        internal const string CanonicalPathItemKey = "__LwcCanonicalPath";

        // Consolidate document URLs without redirecting API clients, asset requests,
        // local development, or the onion service to a different origin.
        internal static bool RedirectToCanonical(HttpContext context, string path, QueryString? query = null)
        {
            var canonicalHost = string.Equals(context.Request.Host.Host, "www.longevityworldcup.com", StringComparison.OrdinalIgnoreCase);
            var targetQuery = query ?? context.Request.QueryString;
            if (!canonicalHost && string.Equals(context.Request.Path.Value, path, StringComparison.Ordinal)
                && targetQuery == context.Request.QueryString)
                return false;

            var location = (canonicalHost ? "https://longevityworldcup.com" : string.Empty)
                + context.Request.PathBase.Add(new PathString(path)).ToUriComponent()
                + targetQuery.ToUriComponent();
            context.Response.Redirect(location, permanent: true,
                preserveMethod: !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method));
            return true;
        }

        // Only the published names that changed during proof optimization are aliases.
        private static readonly FrozenDictionary<string, string> ProofExtensions = LoadProofExtensions();

        private static FrozenDictionary<string, string> LoadProofExtensions()
        {
            using var stream = typeof(RouteCanonicalization).Assembly.GetManifestResourceStream("proof-image-aliases.json")
                ?? throw new InvalidOperationException("The embedded proof alias catalog is missing.");
            var extensions = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                ?? throw new InvalidOperationException("The embedded proof alias catalog is empty.");
            return extensions.ToFrozenDictionary(StringComparer.Ordinal);
        }

        internal static string? LegacyProofTarget(PathString path)
        {
            if (!path.StartsWithSegments("/athletes", StringComparison.Ordinal, out var proof)
                && !path.StartsWithSegments("/api/proof-previews", StringComparison.Ordinal, out proof))
                return null;

            return proof.Value is { } key && ProofExtensions.TryGetValue(key, out var extension)
                ? Path.ChangeExtension(path.Value, extension)
                : null;
        }

        // Keep public paths, their templates, and every historical alias together.
        // Physical assets, API endpoints, embeds, and error fallback files are not page aliases.
        internal static readonly IReadOnlyList<PageRoute> Pages =
        [
            new("/", "/index.html", "/index.html"),
            new("/contribute", "/index.html"),
            new("/events", "/event-board/event-board.html", "/event-board", "/event-board/event-board", "/event-board/event-board.html"),
            new("/leaderboard", "/leaderboard/leaderboard.html", "/leaderboard/leaderboard", "/leaderboard/leaderboard.html"),
            new("/longevitymaxxing", "/longevitymaxxing/longevitymaxxing.html", "/longevitymaxxing/longevitymaxxing", "/longevitymaxxing/longevitymaxxing.html"),
            new("/stories", "/misc-pages/stories.html", "/misc-pages/stories", "/misc-pages/stories.html"),
            new("/media", "/misc-pages/media.html", "/misc-pages/media", "/misc-pages/media.html"),
            new("/about", "/misc-pages/about.html", "/misc-pages/about", "/misc-pages/about.html"),
            new("/history", "/misc-pages/history.html", "/misc-pages/history", "/misc-pages/history.html"),
            new("/rejuvenation-olympics", "/misc-pages/rejuvenation-olympics.html", "/misc-pages/rejuvenation-olympics.html"),
            new("/ruleset", "/misc-pages/ruleset.html", "/rules", "/misc-pages/ruleset", "/misc-pages/ruleset.html"),
            new("/privacy", "/privacy-policy.html", "/privacy-policy", "/privacy-policy.html"),
            new("/plugin/support", "/misc-pages/plugin-support.html", "/misc-pages/plugin-support", "/misc-pages/plugin-support.html"),
            new("/plugin/terms", "/misc-pages/plugin-terms.html", "/misc-pages/plugin-terms", "/misc-pages/plugin-terms.html"),
            new("/play", "/play/menu.html", "/play/menu", "/play/menu.html"),
            new("/join", "/play/menu.html", "/start", "/onboarding/join-game", "/onboarding/join-game.html"),
            new("/apply", "/onboarding/convergence.html", "/onboarding/convergence", "/onboarding/convergence.html"),
            new("/lab-result", "/onboarding/lab-result.html", "/onboarding/lab-result", "/onboarding/lab-result.html"),
            new("/review", "/onboarding/application-review.html", "/onboarding/application-review", "/onboarding/application-review.html"),
            new("/proofs", "/play/proof-upload.html", "/play/proof-upload", "/play/proof-upload.html"),
            new("/select-athlete", "/play/menu.html", "/play/character-selection", "/play/character-selection.html"),
            new("/dashboard", "/play/menu.html", "/customize-athlete", "/play/character-customization", "/play/character-customization.html"),
            new("/edit-profile", "/play/edit-profile.html", "/play/edit-profile", "/play/edit-profile.html"),
            new("/unsubscribe", "/unsubscribe.html", "/unsubscribe.html"),
            new("/pheno-age", "/onboarding/pheno-age.html", "/onboarding/pheno-age", "/onboarding/pheno-age.html"),
            new("/bortz-age", "/onboarding/bortz-age.html", "/onboarding/bortz-age", "/onboarding/bortz-age.html")
        ];

        private static readonly IReadOnlyDictionary<string, PageRoute> PageByPath = Pages
            .SelectMany(page => page.Aliases.Prepend(page.CanonicalPath).Select(path => (path, page)))
            .ToDictionary(entry => entry.path, entry => entry.page, StringComparer.OrdinalIgnoreCase);

        internal static bool TryGetPage(PathString path, out PageRoute page)
        {
            // Request.Path is already decoded. A literal ? or # here belongs to
            // the path, not a query or fragment, and must not resolve as an alias.
            var value = path.Value ?? "/";
            return PageByPath.TryGetValue(value.Length > 1 ? value.TrimEnd('/') : value, out page!);
        }

        public static string NormalizePath(string? rawPath)
        {
            var path = string.IsNullOrWhiteSpace(rawPath) ? "/" : rawPath.Trim();
            if (!path.StartsWith('/')) path = "/" + path;
            var suffixIndex = path.AsSpan().IndexOfAny('?', '#');
            if (suffixIndex >= 0) path = path[..suffixIndex];
            return path.Length > 1 ? path.TrimEnd('/') : path;
        }

        public static string GetCanonicalPath(string? rawPath)
        {
            var normalized = NormalizePath(rawPath);
            return PageByPath.TryGetValue(normalized, out var page)
                ? page.CanonicalPath
                : normalized.ToLowerInvariant();
        }

        internal sealed record PageRoute(string CanonicalPath, string TemplatePath, params string[] Aliases);
    }
}
