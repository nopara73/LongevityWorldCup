using System.Globalization;
using System.Net;
using System.Text;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

internal static class HighlightArticleHtml
{
    internal const string Template = """
        <!DOCTYPE html>
        <html lang="en">
        <head>
            <title>Highlights</title>
            <!--HEAD-->
            <link rel="stylesheet" href="{{ASSET_LANDING_PAGE_CSS}}">
            <link rel="stylesheet" href="{{ASSET_HIGHLIGHT_ARTICLE_CSS}}">
        </head>
        <body class="highlight-article-page">
        <!--HEADER-->
        <main class="highlight-article">
            <!--HIGHLIGHT-ARTICLE-->
        </main>
        <!--FOOTER-->
        </body>
        </html>
        """;

    internal static string Render(HighlightArticle article)
    {
        var title = article.Heading.Count == 0 ? WebUtility.HtmlEncode(article.Title) : Format(article.Heading);
        var date = article.OccurredAtUtc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var content = article.Body.Count == 0 ? "" : $"<p>{Format(article.Body)}</p>";
        var posters = "";
        if (article.Posters.Count > 0)
        {
            var images = article.Posters.Select(poster =>
                $"""<img data-lwc-view src="{Url(poster.Url)}" width="1080" height="1350" alt="{WebUtility.HtmlEncode(poster.AltText)}">""");
            posters = $"""<div class="highlight-posters" data-lwc-view-group>{string.Concat(images)}</div>""";
        }
        var artwork = "";
        if (article.Artwork?["ImageUrl"]?.GetValue<string>() is { } src &&
            article.Artwork["LinkUrl"]?.GetValue<string>() is { } link)
        {
            var alt = WebUtility.HtmlEncode(article.Artwork["AltText"]?.GetValue<string>());
            // Reserve the artwork's natural proportions before the image arrives.
            var imageUrl = Url(src);
            var (width, height) = imageUrl.Split('?')[0] switch
            {
                "/assets/content-images/macleod-amendment.png" => (1354, 458),
                "/assets/social/rejuvenation-olympics.png" => (1200, 480),
                "/assets/social/crossfit-vs-hyrox.png" => (720, 405),
                _ => (1200, 675)
            };
            artwork = $"""<a class="highlight-artwork" href="{Url(link)}"><img src="{imageUrl}" width="{width}" height="{height}" alt="{alt}"></a>""";
        }

        // A headline-only announcement is all cover; anything more follows in the prose column below it.
        var story = posters.Length + content.Length + artwork.Length == 0 ? "" : $"""<div class="landing-body landing-prose">{posters}{content}{artwork}</div>""";

        return $"""
            <article class="landing-sheet landing-sheet-bleed" aria-labelledby="highlight-title">
                <div class="landing-cover">
                    <div class="highlight-byline">
                        <a href="/events"><i class="fa fa-arrow-left" aria-hidden="true"></i> Highlights</a>
                        <time datetime="{article.OccurredAtUtc:O}">{date}</time>
                        <button type="button" class="lwc-share-trigger" data-lwc-share aria-label="Share" title="Share" aria-haspopup="dialog" aria-expanded="false"><i class="fa fa-share-nodes lwc-share-trigger__share" aria-hidden="true"></i><i class="fa fa-check lwc-share-trigger__done" aria-hidden="true"></i></button>
                    </div>
                    <h1 id="highlight-title">{title}</h1>
                </div>
                {story}
            </article>
            """;
    }

    private static string Format(IEnumerable<CustomEventSegment> segments)
    {
        var output = new StringBuilder();
        foreach (var part in segments)
        {
            var paragraphs = part.Text.Split("\n\n", StringSplitOptions.None);
            for (var i = 0; i < paragraphs.Length; i++)
            {
                if (i > 0) output.Append("</p><p>");
                var text = WebUtility.HtmlEncode(paragraphs[i]).Replace("\n", "<br>", StringComparison.Ordinal);
                if (part.Href is { } href)
                    text = $"""<a href="{Url(href)}">{text}</a>""";
                output.Append(part.Style switch
                {
                    CustomEventTextStyle.Bold => $"<b>{text}</b>",
                    CustomEventTextStyle.Strong => $"<strong>{text}</strong>",
                    _ => text
                });
            }
        }
        return output.ToString();
    }

    private static string Url(string url)
    {
        const string origin = "https://longevityworldcup.com";
        if (url.StartsWith(origin + "/", StringComparison.OrdinalIgnoreCase) &&
            (url.Length == origin.Length + 1 || url[origin.Length + 1] is not ('/' or '\\')))
            url = url[origin.Length..];
        return WebUtility.HtmlEncode(url);
    }
}
