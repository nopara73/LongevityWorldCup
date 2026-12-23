using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LongevityWorldCup.Website.Tools;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using static LongevityWorldCup.Website.Business.ShareCardCanvas;

namespace LongevityWorldCup.Website.Business;

public sealed class HighlightOgImageService(
    IWebHostEnvironment env, IAthleteSnapshotProvider athletes, DatabaseManager db, ILogger<HighlightOgImageService> log)
{
    // The article route rechecks public visibility. Never expose these through static files.
    private readonly string _cache = Path.Combine(Path.GetDirectoryName(db.DbPath)!, "highlight-previews");
    private readonly Fonts _fonts = GetFonts(env.WebRootPath);
    private readonly string _logo = Path.Combine(env.WebRootPath, "assets", "HdLogo.png");
    private readonly SemaphoreSlim _renderLock = new(1, 1);
    private readonly FileContentHashCache _hashes = new(StringComparer.Ordinal);

    private sealed record Preview(string Title, string Date, string[] Images, bool PosterPair, string Version, SharedHighlight? Event = null);

    public string? BuildVersionedImageUrl(string siteBaseUrl, HighlightArticle article) =>
        Plan(article) is { } preview
            ? $"{siteBaseUrl}/og/highlight/{article.Slug}.png?v={preview.Version}"
            : null;

    internal string? BuildVersionedImageUrl(string siteBaseUrl, SharedHighlight shared) =>
        Plan(shared) is { } preview
            ? $"{siteBaseUrl}/og/event.png?event={Uri.EscapeDataString(shared.Id)}&v={preview.Version}"
            : null;

    private static string Version(string inputs) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(inputs)))[..24];

    // Only the public snapshot's local, content-addressed portrait is eligible.
    internal string? PublishedPortrait(string? url)
    {
        const string prefix = "/generated/profiles/athletes/";
        if (url is null || !url.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var name = url[prefix.Length..].Split('?', 2)[0];
        if (name.Length == 0 || name.Contains('\\') || Path.GetFileName(name) != name) return null;
        var path = Path.Combine(env.WebRootPath, "generated", "profiles", "athletes", name);
        return File.Exists(path) ? path : null;
    }

    private Preview? Plan(SharedHighlight shared)
    {
        if (!_fonts.Exist || !File.Exists(_logo)) return null;
        var portrait = PublishedPortrait(shared.Actor?.Portrait);
        var title = shared.Headline;
        var date = shared.Date + " UTC";
        var inputs = string.Join('\n', "shared-event-v1", shared.Id, title, date, Path.GetFileName(portrait),
            string.Join('|', _fonts.AllPaths.Append(_logo).Select(_hashes.GetHash)));
        return new(title, date, portrait is null ? [] : [portrait], false, Version(inputs), Event: shared);
    }

    private Preview? Plan(HighlightArticle article)
    {
        var date = article.OccurredAtUtc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        if (article.Posters.Count == 2)
        {
            var paths = article.Posters.Select(p => Path.Combine(env.WebRootPath, p.AssetPath.TrimStart('/'))).ToArray();
            var hashes = paths.Select(_hashes.GetHash).ToArray();
            if (hashes.All(hash => hash is not null))
                return new(article.Title, date, paths, true, Version($"poster-pair-v1\n{hashes[0]}\n{hashes[1]}"));
        }

        if (!_fonts.Exist || !File.Exists(_logo)) return null;
        var portraits = new List<string>(2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CustomEventMarkup.ToPlainText(article.Text, mentionResolver: mention =>
        {
            var slug = AthleteSlug.Normalize(mention);
            if (portraits.Count == 2 || !seen.Add(slug)) return mention;
            var athlete = athletes.GetAthleteSnapshot(slug) ?? athletes.GetArchivedProfile(slug);
            if (PublishedPortrait(athlete?["ProfilePic"]?.GetValue<string>()) is { } path) portraits.Add(path);
            return mention;
        });

        var inputs = string.Join('\n', "highlight-v2", article.Title, date, bool.FalseString,
            string.Join('|', portraits.Select(Path.GetFileName)),
            string.Join('|', _fonts.AllPaths.Append(_logo).Select(_hashes.GetHash)));
        return new(article.Title, date, portraits.ToArray(), false, Version(inputs));
    }

    public Task<string?> EnsureRenderedImageAsync(HighlightArticle article, CancellationToken ct = default) =>
        EnsureRenderedImageAsync(Plan(article), ct);

    internal Task<string?> EnsureRenderedImageAsync(SharedHighlight shared, CancellationToken ct) =>
        EnsureRenderedImageAsync(Plan(shared), ct);

    private async Task<string?> EnsureRenderedImageAsync(Preview? preview, CancellationToken ct)
    {
        if (preview is null) return null;
        var output = Path.Combine(_cache, preview.Version + ".png");
        if (File.Exists(output)) return output;

        await _renderLock.WaitAsync(ct);
        try
        {
            if (File.Exists(output)) return output;
            Directory.CreateDirectory(_cache);
            var temp = ImageRenderFiles.CreateTempPath(output);
            try
            {
                await RenderAsync(preview, temp, ct);
                ImageRenderFiles.Publish(temp, output);
            }
            finally
            {
                ImageRenderFiles.DeleteTemp(temp);
            }
            return output;
        }
        finally
        {
            _renderLock.Release();
        }
    }

    private async Task RenderAsync(Preview preview, string path, CancellationToken ct)
    {
        if (preview.PosterPair)
        {
            await RenderPostersAsync(preview.Images, path, ct);
            return;
        }

        if (preview.Event is not null && preview.Images.Length > 0)
        {
            await RenderEventAsync(preview, path, ct);
            return;
        }

        var accent = Color.ParseHex("51e2d1");
        using var image = new Image<Rgba32>(Width, Height);
        DrawBackground(image, accent);
        await DrawMastheadAsync(image, _logo, _fonts, preview.Date, accent, log, ct, watermark: preview.Images.Length == 0);
        var columns = preview.Images.Length;
        var columnWidth = columns == 2 ? 294 : 490;
        var left = Width - columnWidth * columns;
        for (var i = 0; i < columns; i++)
            await DrawPortraitAsync(image, preview.Images[i], left + i * columnWidth, columnWidth, i == 0, ct);

        var available = left - Margin - (columns > 0 ? 8 : Margin);
        var maxLines = preview.Title.Length switch { <= 48 => 3, <= 75 => 4, <= 140 => 6, _ => 7 };
        var (lines, font) = FitHeadline(_fonts, preview.Title, 84, 70, available, maxLines, 38);
        var spacing = Math.Min(font.Size * 1.09f, (BodyBottom - BodyTop - 54) / lines.Count);
        var top = (BodyTop + BodyBottom - spacing * lines.Count) / 2;
        image.Mutate(ctx => DrawLines(ctx, _fonts, lines, font, Ink, Margin, top, spacing));
        DrawAccentBar(image, accent);
        await image.SaveAsPngAsync(path, ct);
    }

    private async Task RenderEventAsync(Preview preview, string path, CancellationToken ct)
    {
        var accent = Color.ParseHex("ff4081");
        var highlight = Color.ParseHex("78da3b");
        using var image = new Image<Rgba32>(Width, Height);
        DrawBackground(image, accent);
        await DrawMastheadAsync(image, _logo, _fonts, preview.Date, accent, log, ct);

        const int radius = 150, centerX = (int)Margin + 17 + radius, centerY = (int)(BodyTop + BodyBottom) / 2;
        using var portrait = await ImageInput.LoadAsync<Rgba32>(preview.Images[0], ct);
        portrait.Mutate(ctx => ctx.AutoOrient().Resize(new ResizeOptions
        {
            Size = new Size(radius * 2, radius * 2), Mode = ResizeMode.Crop, Position = AnchorPositionMode.Center
        }));
        ImageMasks.MakeCircular(portrait);

        image.Mutate(ctx =>
        {
            DrawPortraitRing(ctx, centerX, centerY, radius, accent, 7);
            ctx.DrawImage(portrait, new Point(centerX - radius, centerY - radius), 1);
            const int x = 452;
            const float width = Width - x - Margin;
            if (preview.Event?.PlacementLines is { } placement)
            {
                var blocks = placement.Select((part, i) => i switch
                {
                    0 => FitHeadline(_fonts, part, 70, 54, width, 2, 36),
                    1 => FitHeadline(_fonts, part, 90, 68, width, 1, 54),
                    _ => FitHeadline(_fonts, part, 52, 42, width, 2, 32)
                }).ToArray();
                const float gap = 14;
                var y = centerY - (blocks.Sum(b => b.Lines.Count * b.Font.Size * 1.1f) + 2 * gap) / 2;
                for (var i = 0; i < blocks.Length; i++)
                {
                    var (lines, font) = blocks[i];
                    var spacing = font.Size * 1.1f;
                    DrawLines(ctx, _fonts, lines, font, i == 1 ? highlight : Ink, x, y, spacing);
                    y += lines.Count * spacing + (i < 2 ? gap : 0);
                }
            }
            else
            {
                var (lines, font) = FitHeadline(_fonts, preview.Title, preview.Title.Length > 100 ? 60 : 70, 54, width, 7, 36);
                var spacing = font.Size * 1.1f;
                DrawLines(ctx, _fonts, lines, font, Ink, x, centerY - spacing * lines.Count / 2, spacing);
            }
        });
        DrawAccentBar(image, accent, highlight);
        await image.SaveAsPngAsync(path, ct);
    }

    internal static async Task DrawPortraitAsync(Image<Rgba32> image, string path, int x, int width, bool first, CancellationToken ct)
    {
        const int height = (int)(BodyBottom - BodyTop);
        using var portrait = await ImageInput.LoadAsync<Rgba32>(path, ct);
        portrait.Mutate(ctx => ctx.AutoOrient().Resize(new ResizeOptions
        {
            Size = new Size(width, height), Mode = ResizeMode.Crop, Position = AnchorPositionMode.Center
        }));
        // Feather the leading edge into the headline and fade into the footer.
        portrait.ProcessPixelRows(pixels =>
        {
            for (var y = 0; y < height; y++)
            {
                var row = pixels.GetRowSpan(y);
                var fade = Math.Min(1f, (height - y) / 126f);
                for (var i = 0; i < width; i++)
                    row[i].A = (byte)(row[i].A * fade * (first ? Math.Min(1f, i / 70f) : i < 3 ? 0f : 1f));
            }
        });
        image.Mutate(ctx => ctx.DrawImage(portrait, new Point(x, (int)BodyTop), 1));
    }

    private static async Task RenderPostersAsync(string[] posters, string path, CancellationToken ct)
    {
        // Keep both 4:5 sheets intact, with room at the bottom for link overlays.
        const int sheetWidth = 448, sheetHeight = 560, gap = 12, top = 18;
        using var image = new Image<Rgba32>(Width, Height, Color.ParseHex("20282c"));
        var left = (Width - 2 * sheetWidth - gap) / 2;
        foreach (var source in posters)
        {
            using var sheet = await ImageInput.LoadAsync<Rgba32>(source, ct);
            sheet.Mutate(ctx => ctx.Resize(sheetWidth, sheetHeight, KnownResamplers.Lanczos3));
            image.Mutate(ctx => ctx.DrawImage(sheet, new Point(left, top), 1));
            left += sheetWidth + gap;
        }
        await image.SaveAsPngAsync(path, ct);
    }
}
