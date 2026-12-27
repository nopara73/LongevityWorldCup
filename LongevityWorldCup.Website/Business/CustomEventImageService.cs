using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;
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

    private static readonly Color CardDarkTintColor = new Rgba32(0, 0, 0, 8);
    private static readonly Color CardFillColor = new Rgba32(255, 255, 255, 52);
    private static readonly Rgba32 CardStrokeColor = new(255, 255, 255, 70);
    private static readonly Rgba32 CardGlowColor = new(255, 255, 255, 68);
    private static readonly Rgba32 CardSheenColor = new(255, 255, 255, 18);
    private static readonly Rgba32 RegularTextColor = new(255, 255, 255, 255);
    private static readonly Rgba32 StrongTextColor = new(255, 64, 129, 255);

    private readonly IWebHostEnvironment _env;
    private readonly ILogger<CustomEventImageService> _log;
    private readonly FontCollection _fonts = new();
    private readonly SemaphoreSlim _renderLock = new(1, 1);
    private readonly string _templatePath;
    private readonly string _regularFontPath;
    private readonly string _boldFontPath;
    private readonly string _outputDir;
    private FontFamily? _regularFamily;
    private FontFamily? _boldFamily;

    public CustomEventImageService(IWebHostEnvironment env, ILogger<CustomEventImageService> log)
    {
        _env = env;
        _log = log;
        _templatePath = IOPath.Combine(_env.WebRootPath, "assets", "custom_event.png");
        _regularFontPath = IOPath.Combine(_env.WebRootPath, "assets", "fonts", "Poppins-Regular.ttf");
        _boldFontPath = IOPath.Combine(_env.WebRootPath, "assets", "fonts", "Poppins-Bold.ttf");
        _outputDir = IOPath.Combine(_env.WebRootPath, "generated", "custom-events");
    }

    public bool IsConfigured =>
        File.Exists(_templatePath) &&
        File.Exists(_regularFontPath) &&
        File.Exists(_boldFontPath);

    public async Task<(string FullPath, string PublicUrl)?> RenderAsync(string eventId, string rawText, Func<string, string>? mentionResolver = null, CancellationToken ct = default, bool useLinkedArtwork = false)
    {
        if (string.IsNullOrWhiteSpace(eventId) || !IsConfigured)
            return null;

        await _renderLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(_outputDir);
            EnsureFontsLoaded();

            // Different channels may resolve mentions differently for the same event.
            // Publish the finished PNG atomically so a delayed fetch always gets its own rendition.
            var pending = IOPath.Combine(_outputDir, $".{Guid.NewGuid():N}.tmp");
            try
            {
                using (var image = await BuildImageAsync(rawText, mentionResolver, ct, useLinkedArtwork))
                    await image.SaveAsPngAsync(pending, ct);

                string hash;
                await using (var file = File.OpenRead(pending))
                    hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
                var fileName = $"{SanitizeFileName(eventId)}-{hash}.png";
                var outputPath = IOPath.Combine(_outputDir, fileName);
                if (!File.Exists(outputPath))
                    File.Move(pending, outputPath);

                return (outputPath, $"{SiteBaseUrl}/generated/custom-events/{Uri.EscapeDataString(fileName)}");
            }
            finally
            {
                File.Delete(pending);
            }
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

    public async Task<MemoryStream?> RenderToStreamAsync(string rawText, Func<string, string>? mentionResolver = null, CancellationToken ct = default, bool useLinkedArtwork = false)
    {
        if (!IsConfigured)
            return null;

        await _renderLock.WaitAsync(ct);
        try
        {
            EnsureFontsLoaded();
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
        for (var fontSize = FontMax; ; fontSize -= 1f)
        {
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

    private static LayoutResult LimitToCard(LayoutResult layout)
    {
        var lineHeight = LineHeightFor(layout.FontSize);
        var lines = layout.Lines.Take(MaxLines(lineHeight)).ToArray();
        var last = lines[^1].Runs.ToList();
        var maxWidth = layout.CardWidth - (HorizontalPadding + HorizontalTextSafetyInset) * 2;
        var marker = new WrappedRun("…", CustomEventTextStyle.Regular,
            TextMeasurer.MeasureSize("…", new RichTextOptions(layout.RegularFont)).Width);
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
        var regularFamily = _regularFamily ?? throw new InvalidOperationException("Regular font was not loaded.");
        var boldFamily = _boldFamily ?? throw new InvalidOperationException("Bold font was not loaded.");
        var regularFont = regularFamily.CreateFont(fontSize, FontStyle.Regular);
        var boldFont = boldFamily.CreateFont(fontSize, FontStyle.Bold);
        var measurements = new RunMeasurements(regularFont, boldFont, ct);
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
    private sealed class RunMeasurements(Font regular, Font bold, CancellationToken ct)
    {
        private readonly Dictionary<(string, CustomEventTextStyle), WrappedRun> _runs = new();
        private readonly Dictionary<string, int[]> _breaks = new(StringComparer.Ordinal);
        public float LineHeight { get; } = LineHeightFor(regular.Size);

        public WrappedRun Measure(string text, CustomEventTextStyle style)
        {
            if (_runs.TryGetValue((text, style), out var run)) return run;

            ct.ThrowIfCancellationRequested();
            var font = style == CustomEventTextStyle.Regular ? regular : bold;
            var width = text == "\n" ? 0f : TextMeasurer.MeasureSize(text, new RichTextOptions(font)).Width;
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
        using var glassCard = CreateGlassCardSurface(image, cardX, cardY, layout.CardWidth, layout.CardHeight);
        using var darkTintMask = new Image<Rgba32>(CanvasWidth, CanvasHeight, Color.Transparent);
        FillRoundedRectMask(darkTintMask, cardX, cardY, layout.CardWidth, layout.CardHeight, CardCornerRadius, CardDarkTintColor.ToPixel<Rgba32>().A);
        TintMask(darkTintMask, CardDarkTintColor.ToPixel<Rgba32>());
        using var fillMask = new Image<Rgba32>(CanvasWidth, CanvasHeight, Color.Transparent);
        FillRoundedRectMask(fillMask, cardX, cardY, layout.CardWidth, layout.CardHeight, CardCornerRadius, CardFillColor.ToPixel<Rgba32>().A);
        TintMask(fillMask, CardFillColor.ToPixel<Rgba32>());

        using var sheenMask = new Image<Rgba32>(CanvasWidth, CanvasHeight, Color.Transparent);
        FillRoundedRectMask(sheenMask, cardX, cardY, layout.CardWidth, layout.CardHeight, CardCornerRadius, 255);
        ApplyVerticalFade(sheenMask, 0.52f);
        TintMask(sheenMask, CardSheenColor);

        using var strokeMask = new Image<Rgba32>(CanvasWidth, CanvasHeight, Color.Transparent);
        FillRoundedRectBorderMask(strokeMask, cardX, cardY, layout.CardWidth, layout.CardHeight, CardCornerRadius, 1.0f, CardStrokeColor.A);
        TintMask(strokeMask, CardStrokeColor);

        using var glowCoreMask = new Image<Rgba32>(CanvasWidth, CanvasHeight, Color.Transparent);
        FillRoundedRectMask(glowCoreMask, cardX, cardY, layout.CardWidth, layout.CardHeight, CardCornerRadius, 255);

        using var glowMask = new Image<Rgba32>(CanvasWidth, CanvasHeight, Color.Transparent);
        FillRoundedRectMask(glowMask, cardX, cardY, layout.CardWidth, layout.CardHeight, CardCornerRadius, 255);
        glowMask.Mutate(ctx => ctx.GaussianBlur(CardGlowBlur));
        SubtractMask(glowMask, glowCoreMask);
        TintMask(glowMask, CardGlowColor);

        image.Mutate(ctx =>
        {
            ctx.DrawImage(glassCard, new Point((int)Math.Round(cardX), (int)Math.Round(cardY)), 1f);
            ctx.DrawImage(glowMask, new Point(0, 0), 1f);
            ctx.DrawImage(darkTintMask, new Point(0, 0), 1f);
            ctx.DrawImage(fillMask, new Point(0, 0), 1f);
            ctx.DrawImage(sheenMask, new Point(0, 0), 1f);
            ctx.DrawImage(strokeMask, new Point(0, 0), 1f);
        });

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
                image.Mutate(ctx => ctx.DrawText(run.Text, font, color, new PointF(cursorX, textY)));
                cursorX += run.Width;
            }

            textY += lineHeight;
        }
    }

    private static void TintMask(Image<Rgba32> mask, Rgba32 color)
    {
        mask.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var alpha = row[x].A;
                    if (alpha == 0)
                        continue;

                    row[x] = new Rgba32(color.R, color.G, color.B, (byte)(alpha * (color.A / 255f)));
                }
            }
        });
    }

    private static void ApplyVerticalFade(Image<Rgba32> mask, float endOpacityAt)
    {
        var clampedEndOpacity = Math.Clamp(endOpacityAt, 0f, 1f);
        mask.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                var t = accessor.Height <= 1 ? 1f : y / (float)(accessor.Height - 1);
                var opacity = 1f - ((1f - clampedEndOpacity) * t);
                for (var x = 0; x < row.Length; x++)
                {
                    if (row[x].A == 0)
                        continue;

                    row[x].A = (byte)Math.Clamp((int)Math.Round(row[x].A * opacity), 0, 255);
                }
            }
        });
    }

    private static void SubtractMask(Image<Rgba32> target, Image<Rgba32> source)
    {
        target.ProcessPixelRows(source, (targetAccessor, sourceAccessor) =>
        {
            for (var y = 0; y < targetAccessor.Height; y++)
            {
                var targetRow = targetAccessor.GetRowSpan(y);
                var sourceRow = sourceAccessor.GetRowSpan(y);
                for (var x = 0; x < targetRow.Length; x++)
                {
                    if (targetRow[x].A == 0)
                        continue;

                    var alpha = Math.Max(0, targetRow[x].A - sourceRow[x].A);
                    targetRow[x] = new Rgba32(255, 255, 255, (byte)alpha);
                }
            }
        });
    }

    private Image<Rgba32> CreateGlassCardSurface(Image<Rgba32> source, float cardX, float cardY, int cardWidth, int cardHeight)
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

        ClipRoundedRect(glass, 0, 0, cardWidth, cardHeight, CardCornerRadius);
        return glass;
    }

    private static void ClipRoundedRect(Image<Rgba32> image, float x, float y, float width, float height, float radius)
    {
        image.ProcessPixelRows(accessor =>
        {
            for (var py = 0; py < accessor.Height; py++)
            {
                var row = accessor.GetRowSpan(py);
                var sampleY = py + 0.5f;
                for (var px = 0; px < row.Length; px++)
                {
                    var sampleX = px + 0.5f;
                    if (IsInsideRoundedRect(sampleX, sampleY, x, y, width, height, radius))
                        continue;

                    row[px] = new Rgba32(0, 0, 0, 0);
                }
            }
        });
    }

    private static void FillRoundedRectMask(Image<Rgba32> mask, float x, float y, float width, float height, float radius, byte alpha)
    {
        mask.ProcessPixelRows(accessor =>
        {
            for (var py = 0; py < accessor.Height; py++)
            {
                var row = accessor.GetRowSpan(py);
                var sampleY = py + 0.5f;
                for (var px = 0; px < row.Length; px++)
                {
                    var sampleX = px + 0.5f;
                    if (!IsInsideRoundedRect(sampleX, sampleY, x, y, width, height, radius))
                        continue;

                    row[px] = new Rgba32(255, 255, 255, alpha);
                }
            }
        });
    }

    private static void FillRoundedRectBorderMask(Image<Rgba32> mask, float x, float y, float width, float height, float radius, float thickness, byte alpha)
    {
        var innerX = x + thickness;
        var innerY = y + thickness;
        var innerWidth = Math.Max(0f, width - (thickness * 2f));
        var innerHeight = Math.Max(0f, height - (thickness * 2f));
        var innerRadius = Math.Max(0f, radius - thickness);

        mask.ProcessPixelRows(accessor =>
        {
            for (var py = 0; py < accessor.Height; py++)
            {
                var row = accessor.GetRowSpan(py);
                var sampleY = py + 0.5f;
                for (var px = 0; px < row.Length; px++)
                {
                    var sampleX = px + 0.5f;
                    var inOuter = IsInsideRoundedRect(sampleX, sampleY, x, y, width, height, radius);
                    if (!inOuter)
                        continue;

                    var inInner = innerWidth > 0f &&
                                  innerHeight > 0f &&
                                  IsInsideRoundedRect(sampleX, sampleY, innerX, innerY, innerWidth, innerHeight, innerRadius);
                    if (inInner)
                        continue;

                    row[px] = new Rgba32(255, 255, 255, alpha);
                }
            }
        });
    }

    private static bool IsInsideRoundedRect(float sampleX, float sampleY, float x, float y, float width, float height, float radius)
    {
        var left = x;
        var top = y;
        var right = x + width;
        var bottom = y + height;
        if (sampleX < left || sampleX > right || sampleY < top || sampleY > bottom)
            return false;

        var clampedRadius = Math.Min(radius, Math.Min(width, height) / 2f);
        if (sampleX >= left + clampedRadius && sampleX <= right - clampedRadius)
            return true;
        if (sampleY >= top + clampedRadius && sampleY <= bottom - clampedRadius)
            return true;

        var cx = sampleX < left + clampedRadius ? left + clampedRadius : right - clampedRadius;
        var cy = sampleY < top + clampedRadius ? top + clampedRadius : bottom - clampedRadius;
        var dx = sampleX - cx;
        var dy = sampleY - cy;
        return (dx * dx) + (dy * dy) <= clampedRadius * clampedRadius;
    }

    private void EnsureFontsLoaded()
    {
        if (_regularFamily is not null && _boldFamily is not null)
            return;

        _regularFamily = _fonts.Add(_regularFontPath);
        _boldFamily = _fonts.Add(_boldFontPath);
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
