internal static class AboutPage
{
    public static string BuildPictures(string documentHtml)
    {
        const string poster = "<img src=\"/assets/content-images/play-athlete-placeholder.webp\"";
        documentHtml = documentHtml.Replace(poster,
            poster + " width=\"1024\" height=\"1024\" fetchpriority=\"high\"", StringComparison.Ordinal);

        foreach (var (scene, height) in new[] { ("arena", 428), ("bloodwork", 427) })
        {
            var path = $"/assets/content-images/apply-{scene}";
            var image = $"<img src=\"{path}-1280.webp\"";
            documentHtml = documentHtml.Replace(image,
                $"{image} srcset=\"{path}-640.webp 640w, {path}-1280.webp 1280w\" " +
                $"sizes=\"(max-width: 900px) 100vw, 880px\" width=\"1280\" height=\"{height}\" loading=\"lazy\"",
                StringComparison.Ordinal);
        }
        return documentHtml;
    }

    public const string Style = """

    <style>
        /* Pictures run edge to edge. Inside a chapter they are stadium scenes. */
        .documentation-page-about .documentation-document p:has(> img) {
            display: block;
            margin: 1.6rem calc(-1 * var(--doc-pad)) 1.75rem;
            padding: 0;
            border: 0;
            border-radius: 0;
            background: none;
        }

        .documentation-page-about .documentation-document p > img {
            width: 100%;
            max-width: none;
            max-height: none;
            height: auto;
            aspect-ratio: 3;
            border-radius: 0;
            object-fit: cover;
        }

        /* The whole picture opens the viewer. Keep its icon in the empty corner
           even when larger text increases the size of a rem. */
        .documentation-page-about .documentation-document p:has(> img[data-lwc-viewable])::before,
        .documentation-page-about .documentation-document p:has(> img[data-lwc-viewable])::after {
            top: min(0.65rem, 2vw);
            right: min(0.65rem, 2vw);
            width: min(2.125rem, 9vw);
            height: min(2.125rem, 9vw);
            mask-size: min(1rem, 4.5vw);
        }

        /* It opens on the champion's poster: the silhouette in its own light, with the
           title and the credit at its feet. The figure keeps its room above the title,
           so larger text makes the poster taller and never covers the face. */
        .documentation-page-about .documentation-cover {
            display: grid;
            grid-template-rows: 15.5rem auto auto;
            padding-top: 0;
        }

        .documentation-page-about .documentation-cover > p {
            grid-column: 1;
        }

        .documentation-page-about .documentation-cover > p:has(> img) {
            grid-area: 1 / 1 / 4;
            display: grid;
            max-width: none;
            margin-block: 0;
            border-radius: inherit;
            overflow: hidden;
            background: #15181b radial-gradient(ellipse 60% 75% at 50% 40%, #59524b, #34312e 55%, #15181b);
        }

        .documentation-page-about .documentation-cover > p > img {
            height: 28.5rem;
            margin-top: -2.25rem;
            aspect-ratio: auto;
            object-fit: contain;
            /* Its light melts into the poster's ground, and dims where the title stands. */
            -webkit-mask: radial-gradient(circle closest-side, #000 68%, transparent), linear-gradient(#000 46%, rgba(0, 0, 0, 0.25) 61%);
            -webkit-mask-composite: source-in;
            mask: radial-gradient(circle closest-side, #000 68%, transparent) intersect, linear-gradient(#000 46%, rgba(0, 0, 0, 0.25) 61%);
        }

        /* The masked image extends above its frame. Outline the visible poster. */
        .documentation-page-about .documentation-cover > p:has(> img:focus-visible) {
            outline: 3px solid var(--lwc-accent-bright, #19c3d1);
            outline-offset: -3px;
        }

        html:has(.documentation-page-about .documentation-cover img:focus-visible) .lwc-focus-ring {
            opacity: 0;
        }

        .documentation-page-about .documentation-cover > h1 {
            grid-area: 2 / 1;
            z-index: 1;
            margin-bottom: 1rem;
            color: #fff;
        }

        .documentation-page-about .documentation-cover > h1::after {
            background: var(--lwc-accent-bright, #19c3d1);
        }

        .documentation-page-about .documentation-cover > p:has(> img) + p {
            grid-row: 3;
            z-index: 1;
            max-width: none;
            margin-bottom: 1.5rem;
            color: rgba(255, 255, 255, 0.84);
            font-size: var(--lwc-type-sm, 0.875rem);
            line-height: 1.5;
        }

        .documentation-page-about .documentation-cover > p:has(> img) + p a {
            color: #fff;
        }

        .documentation-page-about .documentation-cover > p:has(> img) + p + p {
            margin-top: var(--doc-pad);
        }

        /* Paper and forced colours drop the poster's dark ground. */
        @media print, (forced-colors: active) {
            .documentation-page-about .documentation-cover > p:has(> img) {
                grid-row-end: 2;
            }

            .documentation-page-about .documentation-cover > :is(h1, p:has(> img) + p),
            .documentation-page-about .documentation-cover > p:has(> img) + p a {
                color: CanvasText;
            }
        }

        @media (max-width: 600px) {
            .documentation-page-about .documentation-document p > img {
                aspect-ratio: 5 / 2;
            }

            .documentation-page-about .documentation-cover {
                grid-template-rows: 55vw auto auto;
            }

            .documentation-page-about .documentation-cover > p > img {
                height: 100vw;
                margin-top: -5vw;
            }
        }

        /* A phone on its side sees the title without scrolling. */
        @media (orientation: landscape) and (max-height: 500px) {
            .documentation-page-about .documentation-cover {
                grid-template-rows: min(8.5rem, 38vh) auto auto;
            }

            .documentation-page-about .documentation-cover > p > img {
                height: min(17rem, 76vh);
                margin-top: max(-1.5rem, -6.5vh);
            }
        }
    </style>
""";
}
