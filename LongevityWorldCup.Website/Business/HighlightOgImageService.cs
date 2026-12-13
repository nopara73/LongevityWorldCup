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

    private sealed record Preview(string Title, string Date, string[] Portraits, bool Ruling, string Version);

    public string? BuildVersionedImageUrl(string siteBaseUrl, HighlightArticle article) =>
        Plan(article) is { } preview
            ? $"{siteBaseUrl}/og/highlight/{article.Slug}.png?v={preview.Version}"
            : null;

    private Preview? Plan(HighlightArticle article)
    {
        if (!_fonts.Exist || !File.Exists(_logo)) return null;
        var portraits = new List<string>(2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CustomEventMarkup.ToPlainText(article.Text, mentionResolver: mention =>
        {
            var slug = AthleteSlug.Normalize(mention);
            if (portraits.Count == 2 || !seen.Add(slug)) return mention;
            var athlete = athletes.GetAthleteSnapshot(slug) ?? athletes.GetArchivedProfile(slug);
            // Only use the snapshot's locally published, hash-bound portrait.
            const string prefix = "/generated/profiles/athletes/";
            if (athlete?["ProfilePic"]?.GetValue<string>() is { } url && url.StartsWith(prefix, StringComparison.Ordinal))
            {
                var name = url[prefix.Length..].Split('?', 2)[0];
                if (name.Length > 0 && !name.Contains('\\') && Path.GetFileName(name) == name)
                {
                    var path = Path.Combine(env.WebRootPath, "generated", "profiles", "athletes", name);
                    if (File.Exists(path)) portraits.Add(path);
                }
            }
            return mention;
        });

        var date = article.OccurredAtUtc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var ruling = article.Id == CompetitionRuling.MacLeod.Id.ToString("N");
        var inputs = string.Join('\n', "highlight-v2", article.Title, date, ruling.ToString(),
            string.Join('|', portraits.Select(Path.GetFileName)),
            string.Join('|', _fonts.AllPaths.Append(_logo).Select(_hashes.GetHash)));
        var version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(inputs)))[..24];
        return new(article.Title, date, portraits.ToArray(), ruling, version);
    }

    public async Task<string?> EnsureRenderedImageAsync(HighlightArticle article, CancellationToken ct = default)
    {
        var preview = Plan(article);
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
        var accent = Color.ParseHex(preview.Ruling ? "ff766c" : "51e2d1");
        using var image = new Image<Rgba32>(Width, Height);
        DrawBackground(image, accent);
        await DrawMastheadAsync(image, _logo, _fonts, preview.Date, accent, log, ct, watermark: preview.Portraits.Length == 0);
        var columns = preview.Portraits.Length;
        var columnWidth = columns == 2 ? 294 : 490;
        var left = Width - columnWidth * columns;
        for (var i = 0; i < columns; i++)
            await DrawPortraitAsync(image, preview.Portraits[i], left + i * columnWidth, columnWidth, i == 0, ct);

        if (preview.Ruling && columns > 0) DrawStamp(image, left);
        var available = left - Margin - (columns > 0 ? 8 : Margin);
        var maxLines = preview.Title.Length switch { <= 48 => 3, <= 75 => 4, <= 140 => 6, _ => 7 };
        var (lines, font) = FitHeadline(_fonts, preview.Title, 84, 70, available, maxLines, 38);
        var spacing = Math.Min(font.Size * 1.09f, (BodyBottom - BodyTop - 54) / lines.Count);
        var top = (BodyTop + BodyBottom - spacing * lines.Count) / 2;
        image.Mutate(ctx => DrawLines(ctx, _fonts, lines, font, Ink, Margin, top, spacing));
        DrawAccentBar(image, accent);
        await image.SaveAsPngAsync(path, ct);
    }

    private static async Task DrawPortraitAsync(Image<Rgba32> image, string path, int x, int width, bool first, CancellationToken ct)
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

    private void DrawStamp(Image<Rgba32> image, int left)
    {
        const string label = "DISQUALIFIED";
        var red = Color.ParseHex("ff7269");
        var font = _fonts.Bold.CreateFont(48, FontStyle.Bold);
        using var stamp = new Image<Rgba32>(440, 94);
        stamp.Mutate(ctx =>
        {
            var border = RoundedRect(3, 3, stamp.Width - 6, stamp.Height - 6, 8);
            ctx.Fill(new Rgba32(15, 20, 25, 230), border);
            ctx.Draw(red, 5, border);
            ctx.Draw(red, 2, RoundedRect(11, 11, stamp.Width - 22, stamp.Height - 22, 3));
            DrawTrackedText(ctx, _fonts, label, font, red,
                new PointF((stamp.Width - MeasureTracked(_fonts, label, font, 2)) / 2, CenterTextY(label, font, stamp.Height / 2)), 2);
            ctx.Rotate(-5);
        });
        image.Mutate(ctx => ctx.DrawImage(stamp, new Point((Width + left - stamp.Width) / 2, 470), 1));
    }
}
