using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using IOPath = System.IO.Path;

namespace LongevityWorldCup.Website.Business;

/// <summary>
/// The link preview of a shared calculator result: the result card itself, large. Its
/// label, its number in the result's colour, the years under it and the age lane.
/// </summary>
public sealed class BioageResultOgImageService
{
    public const string RateLimitPolicy = "bioage-result-cards";
    private const int MaxRenders = 400;
    private const float LaneWidth = 760f;

    // The calculator's dark-theme tones (--lwc-success, --lwc-accent, --lwc-warning).
    private static readonly IReadOnlyDictionary<string, Color> Tones = new Dictionary<string, Color>
    {
        ["excellent"] = Color.ParseHex("#68c47d"),
        ["good"] = Color.ParseHex("#5bd5dd"),
        ["average"] = Color.ParseHex("#e9bd61")
    };

    // The page cards' accents for the two calculators.
    private static readonly Color PhenoAccent = Color.ParseHex("#78DA3B");
    private static readonly Color BortzAccent = Color.ParseHex("#FFB020");
    private static readonly Color ChipFill = Color.ParseHex("#17212b");
    private static readonly Color ChipInk = Color.ParseHex("#e6edf3");
    private static readonly Color ContextInk = Color.ParseHex("#aebdca");
    private static readonly Color Ground = Color.ParseHex("#0e1418");

    private readonly ILogger<BioageResultOgImageService> _log;
    private readonly string _logoPath;
    private readonly ShareCardCanvas.Fonts _fonts;
    private readonly string _outputDir;
    private readonly SemaphoreSlim _renderLock = new(1, 1);

    public BioageResultOgImageService(IWebHostEnvironment env, ILogger<BioageResultOgImageService> log)
    {
        _log = log;
        _logoPath = IOPath.Combine(env.WebRootPath, "assets", "HdLogo.png");
        _fonts = ShareCardCanvas.GetFonts(env.WebRootPath);
        _outputDir = IOPath.Combine(env.WebRootPath, "generated", "og", "result");
    }

    public bool IsConfigured => File.Exists(_logoPath) && _fonts.Exist;

    // The URL already contains every displayed value. Expose the artwork revision to
    // the calculator so it can share that exact URL without sending a lookup first.
    public string ArtworkVersion()
    {
        var logoTicks = File.Exists(_logoPath) ? File.GetLastWriteTimeUtc(_logoPath).Ticks : 0L;
        return Hash(string.Join("|", "bioage-result-v2", logoTicks.ToString(CultureInfo.InvariantCulture), _fonts.Ticks));
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..12];

    public string ImageUrl(string siteBaseUrl, BioageResultCard card) =>
        $"{siteBaseUrl}/og/result/{card.Slug}.png?{card.Query}&v={ArtworkVersion()}";

    public async Task<string?> EnsureRenderedImageAsync(BioageResultCard card, CancellationToken ct = default)
    {
        if (!IsConfigured)
            return null;

        Directory.CreateDirectory(_outputDir);
        var outputPath = IOPath.Combine(_outputDir, $"{card.Slug}-{Hash(ImageUrl("", card))}.png");
        if (File.Exists(outputPath))
            return outputPath;

        await _renderLock.WaitAsync(ct);
        try
        {
            if (File.Exists(outputPath))
                return outputPath;

            var tempPath = ImageRenderFiles.CreateTempPath(outputPath);
            try
            {
                await RenderAsync(card, tempPath, ct);
                ImageRenderFiles.Publish(tempPath, outputPath);
            }
            finally
            {
                ImageRenderFiles.DeleteTemp(tempPath);
            }

            Prune(outputPath);
            return outputPath;
        }
        finally
        {
            _renderLock.Release();
        }
    }

    private async Task RenderAsync(BioageResultCard card, string outputPath, CancellationToken ct)
    {
        var accent = card.Clock == "pheno" ? PhenoAccent : BortzAccent;
        var tone = Tones[card.Tone];
        using var image = new Image<Rgba32>(ShareCardCanvas.Width, ShareCardCanvas.Height);
        ShareCardCanvas.DrawBackground(image, accent);
        await ShareCardCanvas.DrawMastheadAsync(image, _logoPath, _fonts, caption: null, accent, _log, ct, watermark: false);

        const float centerX = ShareCardCanvas.Width / 2f;
        var phenoLine = card.PhenoLine;
        // The block sits a little higher when it carries the Pheno Age line too.
        var labelY = phenoLine is null ? 150f : 136f;
        var numberCenterY = labelY + 132f;
        var chipCenterY = numberCenterY + 134f;
        var laneY = phenoLine is null ? chipCenterY + 104f : chipCenterY + 128f;

        DrawLabel(image, card.Name.ToUpperInvariant() + ":", centerX, labelY);
        DrawNumber(image, BioageResultCard.Format(card.Age), tone, centerX, numberCenterY);
        DrawChip(image, card.Years, tone, centerX, chipCenterY);
        if (phenoLine is not null)
            DrawContext(image, phenoLine, centerX, chipCenterY + 66f);
        DrawLane(image, card, tone, centerX, laneY);
        ShareCardCanvas.DrawAccentBar(image, accent);

        await image.SaveAsPngAsync(outputPath, ct);
    }

    private void DrawLabel(Image<Rgba32> image, string text, float centerX, float top)
    {
        var font = _fonts.Bold.CreateFont(28f, FontStyle.Bold);
        const float tracking = 4f;
        var width = ShareCardCanvas.MeasureTracked(_fonts, text, font, tracking);
        image.Mutate(ctx => ShareCardCanvas.DrawTrackedText(ctx, _fonts, text, font, ContextInk, new PointF(centerX - (width / 2f), top), tracking));
    }

    private void DrawNumber(Image<Rgba32> image, string text, Color tone, float centerX, float centerY)
    {
        var font = _fonts.Display.CreateFont(188f, FontStyle.Bold);
        var options = _fonts.Text(font);
        var bounds = TextMeasurer.MeasureBounds(text, options);
        var origin = new PointF(centerX - bounds.Left - (bounds.Width / 2f), centerY - bounds.Top - (bounds.Height / 2f));

        // Only the soft halo needs a blur. Draw it at quarter resolution and
        // keep the sharp outline and the actual number at full resolution.
        const int scale = 4;
        using (var glow = new Image<Rgba32>(image.Width / scale, image.Height / scale))
        {
            glow.Mutate(ctx =>
            {
                var glowOptions = _fonts.Text(_fonts.Display.CreateFont(188f / scale, FontStyle.Bold));
                glowOptions.Origin = new PointF(origin.X / scale, origin.Y / scale);
                ctx.DrawText(glowOptions, text, ShareCardCanvas.WithAlpha(tone, 150));
                ctx.GaussianBlur(26f / scale);
                ctx.Resize(image.Width, image.Height);
            });
            image.Mutate(ctx => ctx.DrawImage(glow, new Point(0, 0), 1f));
        }

        image.Mutate(ctx =>
        {
            var shadow = _fonts.Text(font);
            shadow.Origin = new PointF(origin.X, origin.Y + 5f);
            ctx.DrawText(shadow, text, new Rgba32(0, 0, 0, 120));
            options.Origin = origin;
            ctx.DrawText(options, text, tone);
        });
    }

    private void DrawChip(Image<Rgba32> image, string text, Color tone, float centerX, float centerY)
    {
        var font = _fonts.Bold.CreateFont(38f, FontStyle.Bold);
        var options = _fonts.Text(font);
        var advance = TextMeasurer.MeasureAdvance(text, options);
        const float height = 72f;
        var width = advance.Width + 64f;
        var x = centerX - (width / 2f);
        var y = centerY - (height / 2f);
        image.Mutate(ctx =>
        {
            ctx.Fill(new Rgba32(0, 0, 0, 90), ShareCardCanvas.RoundedRect(x, y + 6f, width, height, height / 2f));
            ctx.Fill(ChipFill, ShareCardCanvas.RoundedRect(x, y, width, height, height / 2f));
            ctx.Draw(ShareCardCanvas.WithAlpha(tone, 110), 2.5f, ShareCardCanvas.RoundedRect(x, y, width, height, height / 2f));
            options.Origin = new PointF(centerX - (advance.Width / 2f), ShareCardCanvas.CenterTextY(text, font, centerY, _fonts));
            ctx.DrawText(options, text, ChipInk);
        });
    }

    private void DrawContext(Image<Rgba32> image, string text, float centerX, float top)
    {
        var font = _fonts.Regular.CreateFont(30f, FontStyle.Regular);
        var options = _fonts.Text(font);
        var width = TextMeasurer.MeasureAdvance(text, options).Width;
        options.Origin = new PointF(centerX - (width / 2f), top);
        image.Mutate(ctx => ctx.DrawText(options, text, ContextInk));
    }

    /// <summary>
    /// The result card's age lane: decades as faint ticks, the age at the draw as an upright
    /// mark, and a bar in the result's colour from it to the knob at the result.
    /// </summary>
    private static void DrawLane(Image<Rgba32> image, BioageResultCard card, Color tone, float centerX, float centerY)
    {
        var age = (float)card.Age;
        var chronological = (float)card.Chronological;
        var decades = Math.Max(1, (int)MathF.Ceiling((MathF.Max(age, chronological) + 1f) / 10f));
        var left = centerX - (LaneWidth / 2f);
        float X(float value) => left + (Math.Clamp(value, 0f, decades * 10f) / (decades * 10f) * LaneWidth);
        var ageX = X(age);
        var drawX = X(chronological);
        var older = card.Tone == "average";
        var bar = older ? ChipInk : tone;

        image.Mutate(ctx =>
        {
            ctx.Fill(new Rgba32(255, 255, 255, 46), new RectangularPolygon(left, centerY - 1.5f, LaneWidth, 3f));
            for (var decade = 0; decade <= decades; decade++)
            {
                var x = left + (decade * LaneWidth / decades);
                ctx.Fill(new Rgba32(255, 255, 255, 80), new RectangularPolygon(x - 1f, centerY - 6f, 2f, 12f));
            }

            var from = MathF.Min(ageX, drawX);
            var to = MathF.Max(ageX, drawX);
            if (to - from > 0.5f)
            {
                if (!older)
                    ctx.Fill(ShareCardCanvas.WithAlpha(tone, 70), ShareCardCanvas.RoundedRect(from - 4f, centerY - 10f, to - from + 8f, 20f, 10f));
                ctx.Fill(bar, ShareCardCanvas.RoundedRect(from, centerY - 5f, to - from, 10f, 5f));
            }

            ctx.Fill(ChipInk, ShareCardCanvas.RoundedRect(drawX - 2f, centerY - 26f, 4f, 52f, 2f));
            ctx.Fill(ShareCardCanvas.WithAlpha(tone, 70), new EllipsePolygon(ageX, centerY, 26f));
            ctx.Fill(Ground, new EllipsePolygon(ageX, centerY, 19f));
            ctx.Fill(tone, new EllipsePolygon(ageX, centerY, 14f));
        });
    }

    private void Prune(string keepPath)
    {
        try
        {
            var files = new DirectoryInfo(_outputDir).GetFiles("*.png");
            if (files.Length <= MaxRenders)
                return;
            foreach (var file in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxRenders))
            {
                if (string.Equals(file.FullName, keepPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                try { file.Delete(); }
                catch (Exception ex) { _log.LogDebug(ex, "Failed to delete stale result card {File}", file.FullName); }
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Failed to prune result cards");
        }
    }
}
