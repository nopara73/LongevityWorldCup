using System.Numerics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using LongevityWorldCup.Website.Tools;
using SixLabors.Fonts;
using SixLabors.Fonts.Unicode;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using DrawingPath = SixLabors.ImageSharp.Drawing.Path;
using IOPath = System.IO.Path;

namespace LongevityWorldCup.Website.Business;

// Instagram gets a portrait composition, not a small landscape text fallback.
public sealed class InstagramAnnouncementImageService(
    IWebHostEnvironment environment, AthleteDataService athletes, IHttpClientFactory http,
    ILogger<InstagramAnnouncementImageService> log, TimeProvider? clock = null)
{
    private const int Width = 1080;
    private const int Height = 1350;
    private static readonly Color Ink = Color.ParseHex("11151b");
    private static readonly Color Teal = Color.ParseHex("2dd4bf");
    private static readonly Color Muted = Color.ParseHex("c9d1da");
    private readonly SocialCardFonts _fonts = new(environment.WebRootPath);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsConfigured => _fonts.Exist && File.Exists(Asset("HdLogo.png"));

    internal async Task<MemoryStream> RenderAsync(InstagramVisual visual, CancellationToken ct = default,
        string? artworkPath = null, IImageEncoder? encoder = null)
    {
        encoder ??= new PngEncoder();
        await _gate.WaitAsync(ct);
        try
        {
            if (visual.Artwork?.InstagramAssetPath is { } portraitAsset)
            {
                using var portrait = await ImageInput.LoadAsync<Rgba32>(IOPath.Combine(environment.WebRootPath, portraitAsset), ct);
                if (portrait.Width != Width || portrait.Height != Height)
                    throw new InvalidOperationException("Prepared Instagram artwork must be 1080 by 1350 pixels.");
                return await EncodeAsync(portrait, encoder, ct);
            }
            if (visual.Snapshot is not null || visual.DonationSats.HasValue)
            {
                using var poster = new Image<Rgba32>(Width, Height);
                await CardRenderer().DrawCommunityAsync(poster, visual, Asset("HdLogo.png"), ct);
                return await EncodeAsync(poster, encoder, ct);
            }
            if (visual.IndividualResult is { } result)
                return await RenderCardAsync(result, encoder, ct);
            if (visual.Placement is { } placement)
            {
                var card = AthleteCard(visual.AthleteSlugs[0], placement, visual.Headline)
                    ?? throw new InvalidOperationException("An Instagram placement needs a featured athlete.");
                return await RenderCardAsync(card, encoder, ct);
            }
            artworkPath ??= visual.Artwork?.FullPath(environment.WebRootPath);
            using var image = new Image<Rgba32>(Width, Height, Ink);
            image.Mutate(x =>
            {
                x.Fill(Color.ParseHex("19232c"), new RectangularPolygon(0, 0, Width, 140));
                x.Fill(Teal, new RectangularPolygon(80, 164, 104, 6));
            });
            using var logo = await ImageLogo.LoadMarkAsync(Asset("HdLogo.png"), ct);
            logo.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(72, 72), Mode = ResizeMode.Max }));
            image.Mutate(x =>
            {
                x.DrawImage(logo, new Point(80, 34), 1f);
                x.DrawText("LONGEVITY\nWORLD CUP", _fonts.Bold.CreateFont(25, FontStyle.Bold), Color.White, new PointF(172, 31));
            });

            var y = 240f;
            var hasHero = false;
            if (visual.Headline.Length <= 240)
            {
                if (artworkPath is not null)
                {
                    using var artwork = await ImageInput.LoadAsync<Rgba32>(artworkPath, ct);
                    artwork.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(760, 390), Mode = ResizeMode.Max }));
                    image.Mutate(x => x.DrawImage(artwork, new Point((Width - artwork.Width) / 2, 230), 1f));
                    hasHero = true;
                }
                else if (visual.Platform is not null)
                    hasHero = DrawPlatform(image, visual.Platform);
                else if (visual.VideoId is not null)
                    hasHero = await DrawVideoAsync(image, visual.VideoId, ct);
                else
                    hasHero = await DrawAthletesAsync(image, visual.AthleteSlugs, ct);
            }
            if (hasHero) y = 650f;

            // The headline has priority. Supporting detail can continue in the caption.
            var headline = Fit(visual.Headline, _fonts.Bold, 82f, 46f, Height - y - 220f, truncate: false);
            if (!hasHero)
            {
                var detailHeight = string.IsNullOrWhiteSpace(visual.Details) ? 0
                    : Fit(visual.Details, _fonts.Regular, 40, 36, 360, truncate: true).Height + 44;
                y = Math.Max(y, (Height - headline.Height - detailHeight) / 2f);
            }
            image.Mutate(x => x.DrawText(Options(headline.Font, y), headline.Text, Color.White));
            y += headline.Height + 44f;
            if (!string.IsNullOrWhiteSpace(visual.Details) && y < Height - 250)
            {
                var details = Fit(visual.Details, _fonts.Regular, 40f, 36f, Height - y - 180f, truncate: true);
                image.Mutate(x => x.DrawText(Options(details.Font, y), details.Text, Muted));
            }
            if (!string.IsNullOrWhiteSpace(visual.Address))
            {
                var font = _fonts.Regular.CreateFont(28);
                var address = ImageTextLayout.EllipsizeToWidth(visual.Address, font, 920, _fonts.Fallbacks);
                image.Mutate(x => x.DrawText(_fonts.Text(font, new PointF(80, Height - 140)), address, Teal));
            }
            image.Mutate(x => x.DrawText("longevityworldcup.com", _fonts.Regular.CreateFont(26), Muted, new PointF(80, Height - 70)));
            if (visual.Artwork?.QrAssetPath is { } qrAsset)
            {
                using var qr = await ImageInput.LoadAsync<Rgba32>(IOPath.Combine(environment.WebRootPath, qrAsset), ct);
                qr.Mutate(x => x.Resize(164, 164, KnownResamplers.NearestNeighbor));
                image.Mutate(x => x.DrawImage(qr, new Point(Width - 244, Height - 206), 1f));
            }
            return await EncodeAsync(image, encoder, ct);
        }
        finally { _gate.Release(); }
    }

    private static async Task<MemoryStream> EncodeAsync(Image<Rgba32> image, IImageEncoder encoder, CancellationToken ct)
    {
        var stream = new MemoryStream();
        await image.SaveAsync(stream, encoder, ct);
        stream.Position = 0;
        return stream;
    }

    internal async Task<MemoryStream?> PreviewAthleteAsync(string? resultSlug, int? podiumRank, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var placement = podiumRank is int rank ? new InstagramPlacement(rank, InstagramPlacement.Overall) : null;
            var card = AthleteCard(resultSlug, placement);
            return card is null ? null : await RenderCardAsync(card, new PngEncoder(), ct);
        }
        finally { _gate.Release(); }
    }

    private PublicLeaderboardSnapshot CurrentField() =>
        athletes.GetPublicLeaderboard((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);

    private InstagramAthleteCard? AthleteCard(string? slug, InstagramPlacement? placement, string? name = null) =>
        InstagramAthleteCard.Create(CurrentField(), slug, placement, name);

    private InstagramAthleteCardRenderer CardRenderer() =>
        new(ShareCardCanvas.GetFonts(environment.WebRootPath), LoadPlacementPhotoAsync);

    private async Task<MemoryStream> RenderCardAsync(InstagramAthleteCard card, IImageEncoder encoder, CancellationToken ct)
    {
        var renderer = CardRenderer();
        using var image = new Image<Rgba32>(Width, Height);
        var logo = Asset("HdLogo_thumb_sm.png");
        await renderer.DrawAsync(image, card, File.Exists(logo) ? logo : Asset("HdLogo.png"), ct);
        return await EncodeAsync(image, encoder, ct);
    }

    private async Task<Image<Rgba32>?> LoadPlacementPhotoAsync(string? url, CancellationToken ct)
    {
        if (GeneratedImage.PublishedPortrait(environment.WebRootPath, url) is not { } path) return null;
        try { return await ImageInput.LoadAsync<Rgba32>(path, ct); }
        catch (Exception ex) when (ex is IOException or UnknownImageFormatException or InvalidImageContentException)
        {
            log.LogWarning("Instagram placement portrait is unavailable ({ErrorType}).", ex.GetType().Name);
            return null;
        }
    }

    private (Font Font, string Text, float Height) Fit(string text, FontFamily family, float start, float min, float maxHeight, bool truncate)
    {
        var style = truncate ? FontStyle.Regular : FontStyle.Bold;
        text = WithoutMissingDecorations(text, family.CreateFont(start, style));
        var fallback = family.CreateFont(min, style);
        var options = Options(fallback, 0);
        const int excerptLimit = 400;

        // Very long captions are expensive to shape. A prefix that already
        // overflows at the smallest size rules out the entire paragraph.
        var checkPrefix = truncate && text.Length > 2 * excerptLimit;
        var tooTall = checkPrefix && TextMeasurer.MeasureSize(InstagramPost.Truncate(text, excerptLimit)[..^1], options).Height > maxHeight;
        if (!tooTall)
        {
            for (var size = start; size >= min; size -= 2)
            {
                var font = family.CreateFont(size, style);
                var height = TextMeasurer.MeasureSize(text, Options(font, 0)).Height;
                if (height <= maxHeight) return (font, text, height);
            }
        }

        if (!truncate)
            throw new InvalidOperationException("The Instagram headline needs a shorter visual summary.");

        // Search the same ten-character steps, keeping complete text elements.
        var limit = Math.Min(text.Length, excerptLimit);
        if (!tooTall && text.Length > limit)
        {
            var excerpt = InstagramPost.Truncate(text, limit);
            var height = TextMeasurer.MeasureSize(excerpt, options).Height;
            if (height <= maxHeight) return (fallback, excerpt, height);
        }

        var low = 1;
        var high = (limit - 1) / 10;
        var best = (fallback, "", 0f);
        while (low <= high)
        {
            var step = low + (high - low) / 2;
            var excerpt = InstagramPost.Truncate(text, limit - step * 10);
            var height = TextMeasurer.MeasureSize(excerpt, options).Height;
            if (height <= maxHeight)
            {
                best = (fallback, excerpt, height);
                high = step - 1;
            }
            else low = step + 1;
        }
        return best;
    }

    private string WithoutMissingDecorations(string text, Font font)
    {
        static bool HasGlyph(Font face, Rune rune) =>
            face.TryGetGlyphs(new CodePoint(rune.Value), out var glyphs)
            && glyphs.Any(glyph => glyph.GlyphMetrics.GlyphId != 0);

        var fallbacks = _fonts.Fallbacks.Select(family => family.CreateFont(font.Size)).ToArray();
        var supported = new Dictionary<Rune, bool>();
        bool MissingDecoration(ReadOnlySpan<char> element)
        {
            foreach (var rune in element.EnumerateRunes())
            {
                if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.OtherSymbol or UnicodeCategory.ModifierSymbol))
                    continue;
                if (!supported.TryGetValue(rune, out var visible))
                    supported[rune] = visible = HasGlyph(font, rune) || fallbacks.Any(face => HasGlyph(face, rune));
                if (!visible) return true;
            }
            return false;
        }

        // Keep names intact. When a decoration is missing, also omit any
        // attached variation selector or joiner so it cannot affect adjacent text.
        var result = new StringBuilder(text.Length);
        for (var start = 0; start < text.Length;)
        {
            var length = StringInfo.GetNextTextElementLength(text, start);
            var element = text.AsSpan(start, length);
            start += length;
            if (MissingDecoration(element)) continue;
            if (element is " " && result.Length > 0 && result[^1] == ' ') continue;
            result.Append(element);
        }
        return result.ToString().Trim();
    }

    private RichTextOptions Options(Font font, float y) => new(font)
    {
        Origin = new PointF(80, y),
        WrappingLength = 920,
        LineSpacing = 1.15f,
        FallbackFontFamilies = _fonts.Fallbacks,
        WordBreaking = WordBreaking.BreakWord,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top
    };

    private bool DrawPlatform(Image<Rgba32> image, string platform)
    {
        // These are local, trusted, path-only brand assets. No runtime SVG fetching.
        var file = Asset("social", "platforms", platform + ".svg");
        if (!File.Exists(file)) throw new InvalidOperationException("The Instagram platform logo is missing.");
        var document = XDocument.Load(file);
        var root = document.Root!;
        var box = root.Attribute("viewBox")!.Value.Split(' ').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var scale = 300 / Math.Max(box[2], box[3]);
        var transform = Matrix3x2.CreateTranslation(-box[0], -box[1]) * Matrix3x2.CreateScale(scale)
            * Matrix3x2.CreateTranslation((Width - box[2] * scale) / 2, 255);
        foreach (var element in root.Descendants().Where(x => x.Name.LocalName == "path"))
        {
            // The ImageSharp parser expects separators even where SVG allows compact commands.
            var pathData = string.Join(" ", Regex.Matches(element.Attribute("d")!.Value,
                @"[MmLlHhVvCcSsQqTtAaZz]|[-+]?(?:\d*\.\d+|\d+\.?)(?:[eE][-+]?\d+)?").Select(x => x.Value));
            if (!DrawingPath.TryParseSvgPath(pathData, out var path))
                throw new InvalidOperationException("The Instagram platform logo is invalid.");
            image.Mutate(x => x.Fill(Color.White, path.Transform(transform)));
        }
        return true;
    }

    private async Task<bool> DrawAthletesAsync(Image<Rgba32> image, IReadOnlyList<string> slugs, CancellationToken ct)
    {
        var field = CurrentField();
        var portraits = slugs.Distinct(StringComparer.OrdinalIgnoreCase).Take(2)
            .Select(field.FindProfile)
            .Select(x => new { Path = GeneratedImage.PublishedPortrait(environment.WebRootPath, x?["ProfilePic"]?.GetValue<string>()),
                Name = new[] { x?["DisplayName"]?.GetValue<string>(), x?["Name"]?.GetValue<string>() }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "" })
            .Where(x => x.Path is not null).ToArray();
        for (var index = 0; index < portraits.Length; index++)
        {
            using var photo = await ImageInput.LoadAsync<Rgba32>(portraits[index].Path!, ct);
            photo.Mutate(x => x.AutoOrient().Resize(new ResizeOptions { Size = new Size(360, 360), Mode = ResizeMode.Crop }));
            var x = portraits.Length == 1 ? 360 : 160 + index * 400;
            image.Mutate(ctx => ctx.DrawImage(photo, new Point(x, 230), 1f));
            var labelFont = _fonts.Regular.CreateFont(24);
            var label = ImageTextLayout.EllipsizeToWidth(portraits[index].Name, labelFont, 360, _fonts.Fallbacks);
            image.Mutate(ctx => ctx.DrawText(_fonts.Text(labelFont, new PointF(x, 605)), label, Muted));
        }
        return portraits.Length > 0;
    }

    private async Task<bool> DrawVideoAsync(Image<Rgba32> image, string videoId, CancellationToken ct)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await http.CreateClient().GetAsync($"https://i.ytimg.com/vi/{Uri.EscapeDataString(videoId)}/hqdefault.jpg", HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode) return false;
            using var thumbnail = await ImageInput.LoadRemoteThumbnailAsync(response.Content, deadline.Token);
            thumbnail.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(760, 390), Mode = ResizeMode.Max }));
            image.Mutate(x => x.DrawImage(thumbnail, new Point((Width - thumbnail.Width) / 2, 230), 1f));
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Instagram video artwork is unavailable ({ErrorType}); retaining the announcement headline.", ex.GetType().Name);
            return false;
        }
    }

    private string Asset(params string[] parts) => IOPath.Combine(new[] { environment.WebRootPath, "assets" }.Concat(parts).ToArray());
}
