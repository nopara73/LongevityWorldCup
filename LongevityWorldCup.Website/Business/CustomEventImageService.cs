using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.Caching.Memory;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using IOPath = System.IO.Path;

namespace LongevityWorldCup.Website.Business;

public sealed class CustomEventImageService
{
    private const string SiteBaseUrl = "https://longevityworldcup.com";
    private const int CanvasWidth = 1200;
    private const int CanvasHeight = 675;
    private const int MaxTitleTextElements = 240;
    private const int CardMinWidth = 900;
    private const int CardMinHeight = 330;
    private const int CardMaxWidth = 1120;
    private const int CardMaxHeight = 551;
    private const int HorizontalPadding = 20;
    private const int VerticalPadding = 40;
    private const int HorizontalTextSafetyInset = 18;
    private const float CardCornerRadius = 40f;
    private const float CardGlowBlur = 21.5f;
    private const float GlassBlur = 18f;
    private const float LineHeightMultiplier = 1.35f;
    private const float FontMin = 18f;
    private const float FontMax = 32f;
    private const int CardWidthStep = 8;
    private const float PreferredCardAspectRatio = 1.9f;
    private const float PreferredVerticalFill = 0.64f;
    private const float PreferredHorizontalFill = 0.9f;

    // Effective opacities after the original mask and tint were combined.
    private static readonly Rgba32 CardFillColor = new(255, 255, 255, 10);
    private static readonly Rgba32 CardStrokeColor = new(255, 255, 255, 19);
    private static readonly Rgba32 CardGlowColor = new(255, 255, 255, 68);
    private static readonly Rgba32 CardSheenColor = new(255, 255, 255, 18);
    private static readonly Rgba32 RegularTextColor = new(255, 255, 255, 255);
    private static readonly Rgba32 StrongTextColor = new(255, 64, 129, 255);

    private readonly IWebHostEnvironment _env;
    private readonly ILogger<CustomEventImageService> _log;
    private readonly SocialCardFonts _fonts;
    private readonly SemaphoreSlim _renderLock = new(1, 1);
    private readonly string _templatePath;
    private readonly string _outputDir;
    private readonly IMemoryCache? _cache;
    private readonly object _backgroundKey = new();

    public CustomEventImageService(IWebHostEnvironment env, ILogger<CustomEventImageService> log,
        IMemoryCache? cache = null)
    {
        _cache = cache;
        _env = env;
        _log = log;
        _templatePath = IOPath.Combine(_env.WebRootPath, "assets", "custom_event.png");
        _fonts = new SocialCardFonts(env.WebRootPath);
        _outputDir = IOPath.Combine(_env.WebRootPath, "generated", "custom-events");
    }

    public bool IsConfigured => File.Exists(_templatePath) && _fonts.Exist;

    public async Task<(string FullPath, string PublicUrl)?> RenderAsync(string eventId, string rawText, Func<string, string>? mentionResolver = null, CancellationToken ct = default, bool useLinkedArtwork = false)
    {
        if (string.IsNullOrWhiteSpace(eventId) || !IsConfigured)
            return null;

        await _renderLock.WaitAsync(ct);
        try
        {
            using var image = await BuildImageAsync(rawText, mentionResolver, ct, useLinkedArtwork);
            return await PublishPngAsync(eventId, path => image.SaveAsPngAsync(path, ct), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Failed to render custom event image for event {EventId}", eventId);
            return null;
        }
        finally
        {
            _renderLock.Release();
        }
    }

    internal async Task<(string FullPath, string PublicUrl)> PublishPngAsync(
        string eventId, Func<string, Task> write, CancellationToken ct)
    {
        Directory.CreateDirectory(_outputDir);

        // Different channels may resolve mentions differently for the same event.
        // Publish the finished PNG atomically so a delayed fetch always gets its own rendition.
        var pending = IOPath.Combine(_outputDir, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await write(pending);

            var hash = await ImageHashAsync(pending, ct);
            var fileName = $"{SanitizeFileName(eventId)}-{hash}.png";
            var outputPath = IOPath.Combine(_outputDir, fileName);
            // A partial restore can leave an occupied path with the wrong bytes.
            if (!File.Exists(outputPath) || await ImageHashAsync(outputPath, ct) != hash)
                File.Move(pending, outputPath, overwrite: true);

            return (outputPath, $"{SiteBaseUrl}/generated/custom-events/{Uri.EscapeDataString(fileName)}");
        }
        finally
        {
            File.Delete(pending);
        }
    }

    private static async Task<string> ImageHashAsync(string path, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
    }

    public async Task<MemoryStream?> RenderToStreamAsync(string rawText, Func<string, string>? mentionResolver = null, CancellationToken ct = default, bool useLinkedArtwork = false)
    {
        if (!IsConfigured)
            return null;

        await _renderLock.WaitAsync(ct);
        try
        {
            using var image = await BuildImageAsync(rawText, mentionResolver, ct, useLinkedArtwork);
            var stream = new MemoryStream();
            await image.SaveAsPngAsync(stream, ct);
            stream.Position = 0;
            return stream;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Failed to render custom event image stream.");
            return null;
        }
        finally
        {
            _renderLock.Release();
        }
    }

    private async Task<Image<Rgba32>> BuildImageAsync(string rawText, Func<string, string>? mentionResolver, CancellationToken ct, bool useLinkedArtwork)
    {
        ct.ThrowIfCancellationRequested();
        if (useLinkedArtwork && CustomEventArtwork.ForLinkedPage(rawText) is { } artwork)
        {
            var original = await ImageInput.LoadAsync<Rgba32>(artwork.FullPath(_env.WebRootPath), ct);
            // Keep the whole wide banner inside the standard social canvas.
            original.Mutate(x => x.Resize(new ResizeOptions
            {
                Size = new Size(CanvasWidth, CanvasHeight), Mode = ResizeMode.Pad, PadColor = Color.ParseHex("#101c22")
            }));
            return original;
        }

        var (titleRaw, contentRaw) = CustomEventMarkup.SplitTitleAndContent(rawText);
        var segments = LimitTitle(CustomEventMarkup.ParseSegments(titleRaw, keepHyperlinkLabels: true, mentionResolver)
            .Select(x => x with { Style = x.Style == CustomEventTextStyle.Strong ? x.Style : CustomEventTextStyle.Bold }));
        if (!string.IsNullOrWhiteSpace(contentRaw))
        {
            segments.Add(new CustomEventSegment("\n\n", CustomEventTextStyle.Regular));
            segments.AddRange(CustomEventMarkup.ParseSegments(contentRaw, keepHyperlinkLabels: true, mentionResolver));
        }
        var layout = FindBestLayout(segments, ct);

        var image = await ImageInput.LoadAsync<Rgba32>(_templatePath, ct);
        if (image.Width != CanvasWidth || image.Height != CanvasHeight)
            image.Mutate(ctx => ctx.Resize(CanvasWidth, CanvasHeight));

        DrawCard(image, layout);
        return image;
    }

    // Captions retain the complete title. Bound only the image headline before
    // font measurement so oversized platform-boundary inputs stay inexpensive.
    private static List<CustomEventSegment> LimitTitle(IEnumerable<CustomEventSegment> segments)
    {
        var result = new List<CustomEventSegment>();
        var remaining = MaxTitleTextElements;
        foreach (var segment in segments)
        {
            var starts = StringInfo.ParseCombiningCharacters(segment.Text);
            if (starts.Length <= remaining)
            {
                result.Add(segment);
                remaining -= starts.Length;
                continue;
            }
            result.Add(segment with { Text = segment.Text[..starts[remaining]] + "…" });
            break;
        }
        return result;
    }

    private LayoutResult FindBestLayout(IReadOnlyList<CustomEventSegment> segments, CancellationToken ct)
    {
        var tokens = Tokenize(segments);
        var breaks = tokens.Count(token => token.Text == "\n");
        for (var fontSize = FontMax; ; fontSize -= 1f)
        {
            // Even the widest card must keep every explicit line break.
            // The smallest font still needs its layout for the ellipsis.
            if (fontSize > FontMin && breaks > MaxLines(LineHeightFor(fontSize))) continue;
            var layouts = BuildLayouts(tokens, fontSize, ct);
            var bestFit = layouts.Where(x => x.Fits).MaxBy(ScoreLayout);
            if (bestFit is not null)
                return bestFit;

            // The whole announcement cannot fit. Keep the headline on the
            // widest card at the smallest font, without changing the caption.
            if (fontSize <= FontMin)
                return LimitToCard(layouts[^1]);
        }
    }

    private static int MaxLines(float lineHeight) => (int)((CardMaxHeight - VerticalPadding * 2 + 0.5f) / lineHeight);

    private LayoutResult LimitToCard(LayoutResult layout)
    {
        var lineHeight = LineHeightFor(layout.FontSize);
        var lines = layout.Lines.Take(MaxLines(lineHeight)).ToArray();
        var last = lines[^1].Runs.ToList();
        var maxWidth = layout.CardWidth - (HorizontalPadding + HorizontalTextSafetyInset) * 2;
        var marker = new WrappedRun("…", CustomEventTextStyle.Regular,
            TextMeasurer.MeasureSize("…", _fonts.Text(layout.RegularFont)).Width);
        var width = last.Sum(run => run.Width);
        while (last.Count > 0 && (last[^1].IsWhitespace || width + marker.Width > maxWidth))
        {
            width -= last[^1].Width;
            last.RemoveAt(last.Count - 1);
        }
        last.Add(marker);
        lines[^1] = new WrappedLine(last, width + marker.Width);
        return layout with
        {
            Lines = lines,
            TextBlockHeight = lines.Length * lineHeight,
            TextBlockWidth = lines.Max(line => line.Width),
            Fits = true
        };
    }

    private IReadOnlyList<LayoutResult> BuildLayouts(IReadOnlyList<CustomEventSegment> tokens, float fontSize, CancellationToken ct)
    {
        var regularFont = _fonts.Regular.CreateFont(fontSize, FontStyle.Regular);
        var boldFont = _fonts.Bold.CreateFont(fontSize, FontStyle.Bold);
        var measurements = new RunMeasurements(_fonts, regularFont, boldFont, ct);
        var layouts = new List<LayoutResult>();

        for (var cardWidth = CardMinWidth; cardWidth <= CardMaxWidth; cardWidth += CardWidthStep)
        {
            ct.ThrowIfCancellationRequested();
            var availableTextWidth = cardWidth - ((HorizontalPadding + HorizontalTextSafetyInset) * 2);
            var wrapped = WrapSegments(tokens, measurements, availableTextWidth);
            var targetCardHeight = Math.Clamp((int)Math.Ceiling(wrapped.TotalHeight) + (VerticalPadding * 2), CardMinHeight, CardMaxHeight);
            var availableTextHeight = targetCardHeight - (VerticalPadding * 2);
            var fits = wrapped.TotalHeight <= availableTextHeight + 0.5f;

            layouts.Add(new LayoutResult(
                FontSize: fontSize,
                RegularFont: regularFont,
                BoldFont: boldFont,
                CardWidth: cardWidth,
                CardHeight: targetCardHeight,
                TextBlockWidth: wrapped.MaxLineWidth,
                TextBlockHeight: wrapped.TotalHeight,
                Lines: wrapped.Lines,
                Fits: fits));
        }

        return layouts;
    }

    private static double ScoreLayout(LayoutResult layout)
    {
        var availableTextWidth = layout.CardWidth - (HorizontalPadding * 2);
        availableTextWidth -= HorizontalTextSafetyInset * 2;
        var availableTextHeight = layout.CardHeight - (VerticalPadding * 2);
        var horizontalFill = availableTextWidth > 0 ? layout.TextBlockWidth / availableTextWidth : 1f;
        var verticalFill = availableTextHeight > 0 ? layout.TextBlockHeight / availableTextHeight : 1f;
        var aspectRatio = layout.CardWidth / (float)layout.CardHeight;
        var widthUsage = (layout.CardWidth - CardMinWidth) / (float)(CardMaxWidth - CardMinWidth);

        var score = 0d;
        score -= Math.Abs(aspectRatio - PreferredCardAspectRatio) * 240d;
        score -= Math.Abs(verticalFill - PreferredVerticalFill) * 180d;
        score -= Math.Abs(horizontalFill - PreferredHorizontalFill) * 140d;
        score -= Math.Max(0f, widthUsage - 0.2f) * 110d;

        return score;
    }

    private static float LineHeightFor(float fontSize)
    {
        return fontSize * LineHeightMultiplier;
    }

    private static void TrimTrailingWhitespace(List<WrappedRun> runs)
    {
        while (runs.Count > 0 && runs[^1].IsWhitespace)
            runs.RemoveAt(runs.Count - 1);
    }

    // A whitespace run must stop at a hard break, including after trailing spaces.
    private static List<CustomEventSegment> Tokenize(IReadOnlyList<CustomEventSegment> segments)
    {
        var tokens = new List<CustomEventSegment>();
        foreach (var segment in segments)
        {
            foreach (var match in Regex.EnumerateMatches(segment.Text, @"\n|[^\S\n]+|\S+"))
                tokens.Add(new CustomEventSegment(segment.Text.Substring(match.Index, match.Length), segment.Style));
        }
        return tokens;
    }

    // Measurements and word breaks are valid for every candidate width at
    // this font size. Discard them when the layout moves to a smaller font.
    private sealed class RunMeasurements(SocialCardFonts fonts, Font regular, Font bold, CancellationToken ct)
    {
        private readonly RichTextOptions _regular = fonts.Text(regular);
        private readonly RichTextOptions _bold = fonts.Text(bold);
        private readonly Dictionary<(string, CustomEventTextStyle), WrappedRun> _runs = new();
        private readonly Dictionary<string, int[]> _breaks = new(StringComparer.Ordinal);
        public float LineHeight { get; } = LineHeightFor(regular.Size);

        public WrappedRun Measure(string text, CustomEventTextStyle style)
        {
            if (_runs.TryGetValue((text, style), out var run)) return run;

            ct.ThrowIfCancellationRequested();
            var options = style == CustomEventTextStyle.Regular ? _regular : _bold;
            var width = text == "\n" ? 0f : TextMeasurer.MeasureSize(text, options).Width;
            run = new WrappedRun(text, style, width);
            _runs.Add((text, style), run);
            return run;
        }

        public IEnumerable<WrappedRun> SplitLongWord(WrappedRun word, int maxWidth)
        {
            if (!_breaks.TryGetValue(word.Text, out var starts))
            {
                starts = StringInfo.ParseCombiningCharacters(word.Text);
                _breaks.Add(word.Text, starts);
            }

            for (var start = 0; start < starts.Length;)
            {
                ct.ThrowIfCancellationRequested();
                WrappedRun Fragment(int end)
                {
                    var limit = end == starts.Length ? word.Text.Length : starts[end];
                    return Measure(word.Text[starts[start]..limit], word.Style);
                }

                // Find a line-sized upper bound before the binary search. Never
                // split a grapheme and always make progress by one text element.
                var low = start + 1;
                var high = Math.Min(starts.Length, start + 32);
                while (high < starts.Length && Fragment(high).Width <= maxWidth)
                {
                    low = high;
                    high = Math.Min(starts.Length, high + (high - start));
                }

                while (low < high)
                {
                    var mid = low + (high - low + 1) / 2;
                    if (Fragment(mid).Width <= maxWidth) low = mid;
                    else high = mid - 1;
                }

                yield return Fragment(low);
                start = low;
            }
        }
    }

    private static WrappedLayout WrapSegments(IReadOnlyList<CustomEventSegment> tokens, RunMeasurements measurements, int maxWidth)
    {
        var lines = new List<WrappedLine>();
        var currentSegments = new List<WrappedRun>();
        var maxLines = MaxLines(measurements.LineHeight);
        var currentWidth = 0f;
        var maxLineWidth = 0f;

        void FlushLine(bool preserveEmptyLine)
        {
            TrimTrailingWhitespace(currentSegments);
            if (!preserveEmptyLine && currentSegments.Count == 0)
                return;

            var width = currentSegments.Sum(x => x.Width);
            maxLineWidth = Math.Max(maxLineWidth, width);
            lines.Add(new WrappedLine(currentSegments.ToArray(), width));
            currentSegments = new List<WrappedRun>();
            currentWidth = 0f;
        }

        foreach (var (text, style) in tokens)
        {
            if (lines.Count > maxLines) break;
            var token = measurements.Measure(text, style);
            if (token.Text == "\n")
            {
                FlushLine(true);
                continue;
            }

            if (token.IsWhitespace)
            {
                if (currentSegments.Count == 0)
                    continue;

                currentSegments.Add(token);
                currentWidth += token.Width;
                continue;
            }

            if (currentWidth > 0f && currentWidth + token.Width > maxWidth)
                FlushLine(false);

            if (token.Width <= maxWidth)
            {
                currentSegments.Add(token);
                currentWidth += token.Width;
                continue;
            }

            foreach (var fragment in measurements.SplitLongWord(token, maxWidth))
            {
                if (lines.Count > maxLines) break;
                if (currentWidth > 0f && currentWidth + fragment.Width > maxWidth)
                    FlushLine(false);

                currentSegments.Add(fragment);
                currentWidth += fragment.Width;
            }
        }

        FlushLine(false);
        if (lines.Count == 0)
            lines.Add(new WrappedLine(Array.Empty<WrappedRun>(), 0f));

        return new WrappedLayout(lines.ToArray(), maxLineWidth, lines.Count * measurements.LineHeight);
    }

    private void DrawCard(Image<Rgba32> image, LayoutResult layout)
    {
        var cardX = (CanvasWidth - layout.CardWidth) / 2f;
        var cardY = (CanvasHeight - layout.CardHeight) / 2f;
        PrepareBackground(image, layout, cardX, cardY);

        var lineHeight = LineHeightFor(layout.FontSize);
        var textY = cardY + ((layout.CardHeight - layout.TextBlockHeight) / 2f);

        foreach (var line in layout.Lines)
        {
            var cursorX = cardX + ((layout.CardWidth - line.Width) / 2f);
            foreach (var run in line.Runs)
            {
                if (string.IsNullOrEmpty(run.Text))
                    continue;

                if (run.IsWhitespace)
                {
                    cursorX += run.Width;
                    continue;
                }

                var font = run.Style == CustomEventTextStyle.Regular ? layout.RegularFont : layout.BoldFont;
                var color = run.Style == CustomEventTextStyle.Strong ? StrongTextColor : RegularTextColor;
                var options = _fonts.Text(font, new PointF(cursorX, textY));
                image.Mutate(ctx => ctx.DrawText(options, run.Text, color));
                cursorX += run.Width;
            }

            textY += lineHeight;
        }
    }

    // Both render paths hold _renderLock. Only the text-free surface is reusable.
    private sealed record Background(int Width, int Height, byte[] TemplateHash, Rgba32[] Pixels);

    private void PrepareBackground(Image<Rgba32> image, LayoutResult layout, float cardX, float cardY)
    {
        if (_cache is null || image.Frames.Count != 1)
        {
            DrawBackground(image, layout, cardX, cardY);
            return;
        }

        // Hash the pixels we actually decoded, even if the file is replaced mid-render.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
                hash.AppendData(MemoryMarshal.AsBytes(rows.GetRowSpan(y)));
        });
        var templateHash = hash.GetHashAndReset();
        var cached = _cache.Get<Background>(_backgroundKey);
        if (cached is not null && cached.Width == layout.CardWidth && cached.Height == layout.CardHeight &&
            templateHash.AsSpan().SequenceEqual(cached.TemplateHash))
        {
            image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                    cached.Pixels.AsSpan(y * CanvasWidth, CanvasWidth).CopyTo(rows.GetRowSpan(y));
            });
            return;
        }

        DrawBackground(image, layout, cardX, cardY);
        var pixels = cached?.Pixels ?? new Rgba32[CanvasWidth * CanvasHeight];
        image.CopyPixelDataTo(pixels);
        _cache.Set(_backgroundKey, new Background(layout.CardWidth, layout.CardHeight, templateHash, pixels),
            new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(5), Size = pixels.Length * 4 });
    }

    private static void DrawBackground(Image<Rgba32> image, LayoutResult layout, float cardX, float cardY)
    {
        var card = new RoundedRect(cardX, cardY, layout.CardWidth, layout.CardHeight, CardCornerRadius);
        var inner = new RoundedRect(cardX + 1, cardY + 1, layout.CardWidth - 2, layout.CardHeight - 2, CardCornerRadius - 1);
        using (var glass = CreateGlassCardSurface(image, cardX, cardY, layout.CardWidth, layout.CardHeight))
            image.Mutate(ctx => ctx.DrawImage(glass, new Point((int)Math.Round(cardX), (int)Math.Round(cardY)), 1f));

        // Composite each effect before reusing the same canvas for the next one.
        using var layer = new Image<Rgba32>(CanvasWidth, CanvasHeight);
        void DrawLayer() => image.Mutate(ctx => ctx.DrawImage(layer, Point.Empty, 1f));

        FillLayer(layer, card, _ => new Rgba32(255, 255, 255));
        layer.Mutate(ctx => ctx.GaussianBlur(CardGlowBlur));
        layer.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                row[card.Row(y)].Clear(); // Only the glow outside the card is visible.
                for (var x = 0; x < row.Length; x++)
                    row[x] = Tint(CardGlowColor, row[x].A);
            }
        });
        DrawLayer();

        FillLayer(layer, card, _ => CardFillColor);
        DrawLayer();
        FillLayer(layer, card, y =>
        {
            var opacity = 1f - (1f - 0.52f) * (y / (float)(CanvasHeight - 1));
            return Tint(CardSheenColor, (byte)Math.Round(255 * opacity));
        });
        DrawLayer();
        FillLayer(layer, card, _ => CardStrokeColor, inner);
        DrawLayer();
    }

    private static Rgba32 Tint(Rgba32 color, byte alpha) =>
        new(color.R, color.G, color.B, (byte)(alpha * (color.A / 255f)));

    private static void FillLayer(Image<Rgba32> layer, RoundedRect card, Func<int, Rgba32> color, RoundedRect? cutout = null)
    {
        layer.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                row.Clear();
                row[card.Row(y)].Fill(color(y));
                if (cutout is { } inner) row[inner.Row(y)].Clear();
            }
        });
    }

    // Each horizontal scanline through a rounded rectangle has a single run
    // of pixels. Sample their centers, including the boundary of the curve.
    private readonly record struct RoundedRect(float X, float Y, int Width, int Height, float Radius)
    {
        public Range Row(int y)
        {
            var edge = Math.Min(y + 0.5f - Y, Y + Height - (y + 0.5f));
            if (edge < 0) return 0..0;
            var dy = Math.Max(0, Radius - edge);
            var inset = Radius - MathF.Sqrt(Radius * Radius - dy * dy);
            var start = (int)MathF.Ceiling(X + inset - 0.5f);
            var end = (int)MathF.Floor(X + Width - inset + 0.5f);
            return start..end;
        }
    }

    private static Image<Rgba32> CreateGlassCardSurface(Image<Rgba32> source, float cardX, float cardY, int cardWidth, int cardHeight)
    {
        var inflateX = Math.Max(10, (int)Math.Round(cardWidth * 0.015f));
        var inflateY = Math.Max(8, (int)Math.Round(cardHeight * 0.02f));
        var srcX = Math.Max(0, (int)Math.Floor(cardX) - inflateX);
        var srcY = Math.Max(0, (int)Math.Floor(cardY) - inflateY);
        var srcRight = Math.Min(source.Width, (int)Math.Ceiling(cardX + cardWidth) + inflateX);
        var srcBottom = Math.Min(source.Height, (int)Math.Ceiling(cardY + cardHeight) + inflateY);
        var srcWidth = Math.Max(1, srcRight - srcX);
        var srcHeight = Math.Max(1, srcBottom - srcY);
        var sourceRect = new Rectangle(srcX, srcY, srcWidth, srcHeight);

        var glass = source.Clone(ctx => ctx.Crop(sourceRect).Resize(cardWidth, cardHeight));
        glass.Mutate(ctx =>
        {
            ctx.GaussianBlur(GlassBlur);
            ctx.Brightness(1.18f);
            ctx.Contrast(1.12f);
        });

        var bounds = new RoundedRect(0, 0, cardWidth, cardHeight, CardCornerRadius);
        glass.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                var range = bounds.Row(y);
                row[..range.Start].Clear();
                row[range.End..].Clear();
            }
        });
        return glass;
    }

    private static string SanitizeFileName(string value)
    {
        foreach (var invalid in IOPath.GetInvalidFileNameChars())
            value = value.Replace(invalid, '_');
        return value;
    }

    private sealed record WrappedRun(string Text, CustomEventTextStyle Style, float Width)
    {
        internal bool IsWhitespace { get; } = string.IsNullOrWhiteSpace(Text);
    }

    private sealed record WrappedLine(IReadOnlyList<WrappedRun> Runs, float Width);
    private sealed record WrappedLayout(IReadOnlyList<WrappedLine> Lines, float MaxLineWidth, float TotalHeight);
    private sealed record LayoutResult(
        float FontSize,
        Font RegularFont,
        Font BoldFont,
        int CardWidth,
        int CardHeight,
        float TextBlockWidth,
        float TextBlockHeight,
        IReadOnlyList<WrappedLine> Lines,
        bool Fits);
}
