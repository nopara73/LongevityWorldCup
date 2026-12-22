using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using static LongevityWorldCup.Website.Business.ShareCardCanvas;

namespace LongevityWorldCup.Website.Business;

/// <summary>
/// The link card for a group of badges: the timeline's sentence, the athlete's portrait and
/// every badge of the group, drawn as the site draws them, so a shared group arrives whole.
/// </summary>
public sealed partial class BadgeBurstOgImageService(
    IWebHostEnvironment env, EventDataService events, IAthleteSnapshotProvider athletes, DatabaseManager db,
    ILogger<BadgeBurstOgImageService> log)
{
    private const int PortraitWidth = 420;
    private const float MedalSize = 76f;
    private const float MedalGap = 14f;
    private const int MedalRows = 2;

    // Rendered from public data only, behind the route's own lookup.
    private readonly string _cache = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(db.DbPath)!, "badge-previews");
    private readonly Fonts _fonts = GetFonts(env.WebRootPath);
    private readonly string _logo = System.IO.Path.Combine(env.WebRootPath, "assets", "HdLogo.png");
    private readonly string _iconFont = System.IO.Path.Combine(env.WebRootPath, "vendor", "font-awesome", "6.7.2", "webfonts", "fa-solid-900.ttf");
    private readonly string _iconCss = System.IO.Path.Combine(env.WebRootPath, "vendor", "font-awesome", "6.7.2", "css", "all.min.css");
    private readonly SemaphoreSlim _renderLock = new(1, 1);
    private readonly FileContentHashCache _hashes = new(StringComparer.Ordinal);
    private Lazy<(FontFamily Family, Dictionary<string, string> Glyphs)?>? _loadedIcons;

    internal sealed record Card(BadgeBurst Burst, string Name, string Headline, string Date, string? Portrait, string Version);

    [GeneratedRegex(@"((?:\.fa-[a-z0-9-]+,?)+)\{--fa:""\\([0-9a-f]+)")]
    private static partial Regex GlyphRule();

    internal BadgeBurst? Find(string? id) => BadgeBurst.Find(events.PublicFeed.Items, id);

    internal Card? Plan(BadgeBurst burst)
    {
        var profile = athletes.GetAthleteSnapshot(burst.AthleteSlug) ?? athletes.GetArchivedProfile(burst.AthleteSlug);
        if (profile is null) return null;
        var name = Text(profile, "DisplayName") ?? Text(profile, "Name") ?? burst.AthleteSlug.Replace('_', ' ');
        var date = burst.OccurredAtUtc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var portrait = Portrait(profile);
        var headline = burst.Headline(name);
        var medals = string.Join('|', burst.Awards.Select(BadgeMedal.For).Select(m => $"{m.Shape}:{m.Icon}:{m.From.ToHex()}"));
        var inputs = string.Join('\n', "badges-v3", headline, date, medals, portrait is null ? "" : System.IO.Path.GetFileName(portrait),
            string.Join('|', _fonts.AllPaths.Append(_logo).Append(_iconFont).Select(_hashes.GetHash)));
        var version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(inputs)))[..24];
        return new Card(burst, name, headline, date, portrait, version);
    }

    internal string ImageUrl(string siteBaseUrl, Card card) => $"{siteBaseUrl}/og/badges/{card.Burst.Id}.png?v={card.Version}";

    internal async Task<string?> EnsureRenderedImageAsync(Card card, CancellationToken ct = default)
    {
        if (!_fonts.Exist || !File.Exists(_logo) || Icons() is null) return null;
        var output = System.IO.Path.Combine(_cache, card.Version + ".png");
        if (File.Exists(output)) return output;

        await _renderLock.WaitAsync(ct);
        try
        {
            if (File.Exists(output)) return output;
            Directory.CreateDirectory(_cache);
            var temp = ImageRenderFiles.CreateTempPath(output);
            try
            {
                await RenderAsync(card, temp, ct);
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

    private static string? Text(JsonObject profile, string key) =>
        profile[key] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    private string? Portrait(JsonObject profile)
    {
        // Only the snapshot's locally published, hash-bound portrait.
        const string prefix = "/generated/profiles/athletes/";
        if (Text(profile, "ProfilePic") is not { } url || !url.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var name = url[prefix.Length..].Split('?', 2)[0];
        if (name.Length == 0 || name.Contains('\\') || System.IO.Path.GetFileName(name) != name) return null;
        var path = System.IO.Path.Combine(env.WebRootPath, "generated", "profiles", "athletes", name);
        return File.Exists(path) ? path : null;
    }

    private (FontFamily Family, Dictionary<string, string> Glyphs)? Icons()
    {
        _loadedIcons ??= new(() =>
        {
            if (!File.Exists(_iconFont) || !File.Exists(_iconCss)) return null;
            var glyphs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match rule in GlyphRule().Matches(File.ReadAllText(_iconCss)))
            {
                var glyph = char.ConvertFromUtf32(int.Parse(rule.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                foreach (var selector in rule.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    glyphs.TryAdd(selector[4..], glyph);
            }
            var fonts = new FontCollection();
            return (fonts.Add(_iconFont), glyphs);
        }, LazyThreadSafetyMode.ExecutionAndPublication);
        return _loadedIcons.Value;
    }

    private async Task RenderAsync(Card card, string path, CancellationToken ct)
    {
        var accent = Color.ParseHex("51e2d1");
        using var image = new Image<Rgba32>(Width, Height);
        DrawBackground(image, accent);
        await DrawMastheadAsync(image, _logo, _fonts, card.Date, accent, log, ct, watermark: card.Portrait is null);
        var right = Width;
        if (card.Portrait is { } portrait)
        {
            right = Width - PortraitWidth;
            await DrawPortraitAsync(image, portrait, right, PortraitWidth, ct);
        }

        var available = right - Margin - (card.Portrait is null ? Margin : 24f);
        var (lines, font) = Balanced(card.Headline, available) ?? FitHeadline(_fonts, card.Headline, 70, 56, available, 3, 40);
        var spacing = font.Size * 1.1f;
        var columns = Math.Max(1, (int)((available + MedalGap) / (MedalSize + MedalGap)));
        // In the row's own order, so the card matches what was shared.
        var awards = card.Burst.Awards.ToArray();
        var slots = columns * MedalRows;
        var shown = awards.Length <= slots ? awards : awards[..(slots - 1)];
        var rows = (int)Math.Ceiling((shown.Length + (shown.Length < awards.Length ? 1 : 0)) / (double)columns);
        const float gap = 38f;
        var height = lines.Count * spacing + gap + rows * MedalSize + (rows - 1) * MedalGap;
        var top = (BodyTop + BodyBottom - height) / 2f;
        var icons = Icons()!.Value;

        image.Mutate(ctx =>
        {
            DrawHeadline(ctx, lines, font, Margin, top, spacing, card.Burst.Awards.Count.ToString(CultureInfo.InvariantCulture), accent);
            var y = top + lines.Count * spacing + gap;
            for (var i = 0; i < shown.Length; i++)
                DrawMedal(ctx, BadgeMedal.For(shown[i]), icons, Margin + (i % columns) * (MedalSize + MedalGap), y + (i / columns) * (MedalSize + MedalGap));
            if (shown.Length < awards.Length)
            {
                var i = shown.Length;
                DrawMore(ctx, $"+{awards.Length - shown.Length}", Margin + (i % columns) * (MedalSize + MedalGap), y + (i / columns) * (MedalSize + MedalGap));
            }
        });
        DrawAccentBar(image, accent);
        await image.SaveAsPngAsync(path, ct);
    }

    // Two even lines read better than a greedy wrap that leaves "badges" alone.
    private (IReadOnlyList<string> Lines, Font Font)? Balanced(string text, float maxWidth)
    {
        var spaces = Enumerable.Range(0, text.Length).Where(i => text[i] == ' ').ToArray();
        for (var size = 70f; size >= 52f; size -= 2f)
        {
            var font = _fonts.Bold.CreateFont(size, FontStyle.Bold);
            float Width(string line) => TextMeasurer.MeasureSize(line, _fonts.Text(font)).Width;
            if (Width(text) <= maxWidth) return ([text], font);
            var best = spaces.Select(i => (Lines: new[] { text[..i], text[(i + 1)..] }, Widest: Math.Max(Width(text[..i]), Width(text[(i + 1)..]))))
                .Where(split => split.Widest <= maxWidth)
                .OrderBy(split => split.Widest).FirstOrDefault();
            if (best.Lines is not null) return (best.Lines, font);
        }
        return null;
    }

    // The timeline sets the count in the accent; the card does too.
    private void DrawHeadline(IImageProcessingContext ctx, IReadOnlyList<string> lines, Font font, float x, float y, float spacing, string count, Color accent)
    {
        float Advance(string text) => text.Length == 0 ? 0f
            : TextMeasurer.MeasureAdvance(text + "|", _fonts.Text(font)).Width - TextMeasurer.MeasureAdvance("|", _fonts.Text(font)).Width;
        void Draw(string text, Color color, float left, float top)
        {
            if (text.Length == 0) return;
            var options = _fonts.Text(font);
            options.Origin = new PointF(left, top + 3f);
            ctx.DrawText(options, text, new Rgba32(0, 0, 0, 150));
            options.Origin = new PointF(left, top);
            ctx.DrawText(options, text, color);
        }

        var marked = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var top = y + i * spacing;
            var at = marked ? -1 : Regex.Match(line, $@"(?<=^|\s){Regex.Escape(count)}(?=\s|$)") is { Success: true } m ? m.Index : -1;
            if (at < 0)
            {
                Draw(line, Ink, x, top);
                continue;
            }
            marked = true;
            var before = line[..at];
            Draw(before, Ink, x, top);
            var left = x + Advance(before);
            Draw(count, accent, left, top);
            Draw(line[(at + count.Length)..], Ink, left + Advance(count), top);
        }
    }

    private static IPath Shape(MedalShape shape, float x, float y, float size) => shape switch
    {
        MedalShape.Disc => new EllipsePolygon(x + size / 2f, y + size / 2f, size / 2f),
        MedalShape.Hexagon => new Polygon(new LinearLineSegment(
            new PointF(x + size * .24f, y + size * .05f), new PointF(x + size * .76f, y + size * .05f),
            new PointF(x + size, y + size * .5f), new PointF(x + size * .76f, y + size * .95f),
            new PointF(x + size * .24f, y + size * .95f), new PointF(x, y + size * .5f))),
        MedalShape.PaceTile => RoundedRect(x, y, size, size, size * 12f / 32f),
        _ => RoundedRect(x, y, size, size, size * 9f / 32f)
    };

    private static void DrawMedal(IImageProcessingContext ctx, BadgeMedal medal, (FontFamily Family, Dictionary<string, string> Glyphs) icons, float x, float y)
    {
        // badges.css: a rim, a lift, a 135° gradient and a sheen over the upper half.
        var scale = MedalSize / 32f;
        ctx.Fill(new Rgba32(0, 0, 0, 110), Shape(medal.Shape, x, y + 3f * scale, MedalSize));
        if (medal.Rarity != MedalRarity.None && medal.Shape != MedalShape.Hexagon)
        {
            var bronze = medal.From.ToHex().StartsWith("CD7F32", StringComparison.OrdinalIgnoreCase);
            var foil = medal.Rarity == MedalRarity.Legendary ? new Rgba32(255, 215, 0, 179)
                : bronze ? new Rgba32(205, 127, 50, 191) : new Rgba32(192, 192, 192, 217);
            if (medal.Rarity == MedalRarity.Legendary)
                for (var step = 3; step >= 1; step--)
                    ctx.Fill(new Rgba32(255, 215, 0, (byte)(12 + (3 - step) * 9)), Shape(medal.Shape, x - step * 3f, y - step * 3f, MedalSize + step * 6f));
            var rim = 1.5f * scale;
            ctx.Draw(foil, rim, Shape(medal.Shape, x - rim / 2f, y - rim / 2f, MedalSize + rim));
        }
        var shape = Shape(medal.Shape, x, y, MedalSize);
        ctx.Fill(new LinearGradientBrush(new PointF(x, y), new PointF(x + MedalSize, y + MedalSize), GradientRepetitionMode.None,
            new ColorStop(0f, medal.From), new ColorStop(1f, medal.To)), shape);
        ctx.Fill(new LinearGradientBrush(new PointF(x, y), new PointF(x, y + MedalSize * .52f), GradientRepetitionMode.None,
            new ColorStop(0f, new Rgba32(255, 255, 255, 61)), new ColorStop(.7f, new Rgba32(255, 255, 255, 11)),
            new ColorStop(1f, new Rgba32(255, 255, 255, 0))), shape);
        ctx.Draw(new Rgba32(255, 255, 255, 66), scale, shape);

        if (!icons.Glyphs.TryGetValue(medal.Icon, out var glyph) && !icons.Glyphs.TryGetValue("award", out glyph)) return;
        var font = icons.Family.CreateFont(MedalSize * .41f);
        var options = new RichTextOptions(font);
        var bounds = TextMeasurer.MeasureBounds(glyph, options);
        options.Origin = new PointF(x + MedalSize / 2f - bounds.Left - bounds.Width / 2f, y + MedalSize / 2f - bounds.Top - bounds.Height / 2f);
        ctx.DrawText(options, glyph, Color.White);
    }

    private void DrawMore(IImageProcessingContext ctx, string text, float x, float y)
    {
        var shape = Shape(MedalShape.Tile, x, y, MedalSize);
        ctx.Fill(new Rgba32(255, 255, 255, 20), shape);
        ctx.Draw(new Rgba32(255, 255, 255, 66), MedalSize / 32f, shape);
        var font = _fonts.Bold.CreateFont(MedalSize * .34f, FontStyle.Bold);
        var options = _fonts.Text(font);
        var bounds = TextMeasurer.MeasureBounds(text, options);
        options.Origin = new PointF(x + MedalSize / 2f - bounds.Left - bounds.Width / 2f, y + MedalSize / 2f - bounds.Top - bounds.Height / 2f);
        ctx.DrawText(options, text, MutedInk);
    }

    private static async Task DrawPortraitAsync(Image<Rgba32> image, string path, int x, int width, CancellationToken ct)
    {
        const int height = (int)(BodyBottom - BodyTop);
        using var portrait = await ImageInput.LoadAsync<Rgba32>(path, ct);
        portrait.Mutate(ctx => ctx.AutoOrient().Resize(new ResizeOptions
        {
            Size = new Size(width, height), Mode = ResizeMode.Crop, Position = AnchorPositionMode.Center
        }));
        // Feather the leading edge into the headline and fade into the footer, as highlight cards do.
        portrait.ProcessPixelRows(pixels =>
        {
            for (var y = 0; y < height; y++)
            {
                var row = pixels.GetRowSpan(y);
                var fade = Math.Min(1f, (height - y) / 126f);
                for (var i = 0; i < width; i++)
                    row[i].A = (byte)(row[i].A * fade * Math.Min(1f, i / 70f));
            }
        });
        image.Mutate(ctx => ctx.DrawImage(portrait, new Point(x, (int)BodyTop), 1));
    }
}
