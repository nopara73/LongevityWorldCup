using System.Net;
using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.Tools;

internal static partial class HomepagePodiumAssets
{
    public const string SectionStyles = """
        <link rel="stylesheet" href="{{ASSET_HOMEPAGE_CSS}}">
        <link rel="stylesheet" href="{{ASSET_PRIZE_POOL_CSS}}">
        <link rel="stylesheet" href="{{ASSET_MERCH_SHELF_CSS}}">
        """;

    private const string EnhancementMedia = "not all and (scripting:enabled)";
    // The podium, header, typography and layout keep their normal blocking styles.
    private static readonly HashSet<string> EnhancementStyles = new(StringComparer.Ordinal)
    {
        "/vendor/font-awesome/6.7.2/css/all.min.css", "/versioned/css/icons.css", "/css/portrait-system.css",
        "/css/badges.css", "/css/mobile-roughness.css", "/css/flow-controls.css",
        "/versioned/vendor/flag-icons/css/flag-icons.min.css", "/css/entry-journey.css",
        "/css/prize-pool.css", "/css/merch-shelf.css", "/css/touch.css", "/css/pointer.css",
        "/css/motion.css", "/css/empty-state.css", "/css/form-controls.css", "/css/share-sheet.css",
        "/css/charts.css", "/css/scroll-choreography.css", "/css/image-viewer.css",
        "/css/disclosure.css", "/css/celebration.css", "/css/leaderboard-ordering.css",
        "/css/leaderboard-filters.css", "/css/dark-system.css"
    };

    public static string PrepareHead(string head, string? portrait, string preview, HtmlAssetPlaceholders assets)
    {
        // The populated homepage can paint its title with the metric-adjusted fallback
        // while Roboto loads on demand. Prioritize the full styles while the inline layout paints.
        var preloads = portrait is null
            ? """
              <link rel="preload" href="{{ASSET_ROBOTO_REGULAR}}" as="font" type="font/woff2" crossorigin>
              <link rel="preload" href="{{ASSET_ROBOTO_BOLD}}" as="font" type="font/woff2" crossorigin>
              <link rel="preload" href="{{ASSET_FONT_AWESOME_CSS}}" as="style">
              """
            : $$$"""
              <link rel="preload" as="style" fetchpriority="high" href="{{ASSET_SITE_HEADER_CSS}}">
              <link rel="preload" as="image" fetchpriority="high" href="{{{WebUtility.HtmlEncode(portrait)}}}">
              <link rel="preload" as="style" href="{{ASSET_AESTHETIC_SYSTEM_CSS}}">
              <link rel="preload" as="style" href="{{ASSET_TYPE_SYSTEM_CSS}}">
              <link rel="preload" as="style" href="{{ASSET_LAYOUT_SYSTEM_CSS}}">
              <link rel="preload" as="style" href="{{ASSET_DEPTH_SYSTEM_CSS}}">
              <link rel="preload" as="style" href="{{ASSET_LEADERBOARD_PODIUM_CSS}}">
              <link rel="preload" as="style" href="{{ASSET_HOMEPAGE_FIRST_SCREEN_CSS}}">
              <link rel="preload" as="style" href="{{ASSET_DARK_SYSTEM_CSS}}">
              {{{preview}}}
              <script>
              (() => {
                  const preview = document.getElementById('home-preview');
                  function ready({ target, type }) {
                      if (!(target instanceof HTMLLinkElement) || target.media !== '{{{EnhancementMedia}}}') return;
                      if (type === 'load') target.media = 'all';
                      if (!target.hasAttribute('data-first-screen')) return;
                      target.removeAttribute('data-first-screen');
                      // The podium sheet is the last first-screen link in document order.
                      if (document.querySelector('link[rel=stylesheet][href^="/css/leaderboard-podium.css?"]')
                          && !document.querySelector('link[data-first-screen]')) preview.remove();
                  }
                  document.addEventListener('load', ready, true);
                  document.addEventListener('error', ready, true);
              })();
              </script>
              """;
        return head.Replace("<!--FIRST-SCREEN-PRELOADS-->", assets.Replace(preloads), StringComparison.Ordinal)
            .Replace("{{ICON_SCRIPT_LOADING}}", portrait is null ? "" : " defer", StringComparison.Ordinal);
    }

    public static string PrioritizeStyles(string html) => VersionedStyle().Replace(html, match =>
    {
        var path = match.Groups[1].Value;
        // Later sections wait for their styles in the body, behind the title and winners.
        if (path is "/css/leaderboard-content.css" or "/css/homepage.css")
            return match.Value[..^1] + " fetchpriority=\"low\">";

        // Keep the cascade order. The inline layout covers the interval before
        // these sheets arrive, including the header and podium links in the body.
        if (path is "/css/site-header.css" or "/css/aesthetic-system.css" or "/css/type-system.css"
            or "/css/layout-system.css" or "/css/depth-system.css"
            or "/css/homepage-first-screen.css" or "/css/leaderboard-podium.css")
            return match.Value[..^1] + $" media=\"{EnhancementMedia}\" data-first-screen>";

        // With scripting disabled the media query matches immediately. Otherwise each
        // enhancement joins the cascade in its original position once downloaded.
        return EnhancementStyles.Contains(path)
            ? match.Value[..^1] + $" media=\"{EnhancementMedia}\">"
            : match.Value;
    });

    [GeneratedRegex("""<link rel="stylesheet" href="(/[^"?]+)\?v=[^"]+">""", RegexOptions.CultureInvariant)]
    private static partial Regex VersionedStyle();
}
