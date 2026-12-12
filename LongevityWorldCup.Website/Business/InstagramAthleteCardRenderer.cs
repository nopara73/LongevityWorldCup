using System.Globalization;
using LongevityWorldCup.Website.Tools;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace LongevityWorldCup.Website.Business;

internal sealed class InstagramAthleteCardRenderer(
    ShareCardCanvas.Fonts fonts, Func<string?, CancellationToken, Task<Image<Rgba32>?>> loadPhoto)
{
    private static readonly Color Graphite = Color.ParseHex("13222b");
    private static readonly Color Mint = Color.ParseHex("83ebca");
    private static readonly Color Paper = Color.ParseHex("f8f6ed");
    private static readonly Color Ink = Color.ParseHex("10252c");
    private static readonly Color Teal = Color.ParseHex("006b61");
    private static readonly Color Muted = Color.ParseHex("41575d");

    internal async Task DrawAsync(Image<Rgba32> image, InstagramAthleteCard card, string logoPath, CancellationToken ct)
    {
        var standings = card.Podium.Count > 0;
        var logoSize = standings ? 86 : 72;
        using var logo = await ImageInput.LoadAsync<Rgba32>(logoPath, ct);
        logo.Mutate(x => x.Resize(logoSize, logoSize));
        ImageMasks.MakeCircular(logo);
        image.Mutate(ctx =>
        {
            ctx.Fill(standings ? Graphite : Paper);
            ctx.DrawImage(logo, new Point(58, (135 - logoSize) / 2), 1f);
            Text(ctx, "Longevity World Cup", 73 + logoSize, 67, 39, standings ? Color.White : Ink);
            TrackedRight(ctx, card.League.ToUpperInvariant(), 67, 26, standings ? Mint : Teal);
            ctx.Fill(standings ? Color.ParseHex("344951") : Color.ParseHex("cdd6cd"), new RectangularPolygon(0, 133, 1080, 2));
            if (!standings) ctx.Fill(Color.ParseHex("cdd6cd"), new RectangularPolygon(0, 1229, 1080, 2));
            Text(ctx, "longevityworldcup.com", 58, 1290, 30, standings ? Color.ParseHex("d9e5e6") : Muted, regular: true);
            TrackedRight(ctx, FormattableString.Invariant($"{card.Season} SEASON"), 1290, 23, standings ? Color.ParseHex("b2c4cb") : Teal);
        });
        if (standings) await DrawStandingsAsync(image, card, ct);
        else await DrawResultAsync(image, card.Featured, ct);
    }

    private async Task DrawStandingsAsync(Image<Rgba32> image, InstagramAthleteCard card, CancellationToken ct)
    {
        var athlete = card.Featured;
        var gradient = new RadialGradientBrush(new PointF(-108, 222), 1010, GradientRepetitionMode.None,
            new ColorStop(0, Color.ParseHex("154846")), new ColorStop(.57f, Color.ParseHex("152833")),
            new ColorStop(1, Color.ParseHex("101a24")));
        image.Mutate(x => x.Fill(gradient, new RectangularPolygon(0, 135, 1080, 579)));
        using var hero = await loadPhoto(athlete.Portrait, ct);
        if (hero is null)
            image.Mutate(x => ShareCardCanvas.DrawMonogramDisc(x, fonts, athlete.Name, 810, 425, 218, Mint));
        else
        {
            hero.Mutate(x => x.AutoOrient().Resize(new ResizeOptions { Size = new Size(545, 579), Mode = ResizeMode.Crop }));
            hero.ProcessPixelRows(pixels =>
            {
                for (var y = 0; y < pixels.Height; y++)
                {
                    var row = pixels.GetRowSpan(y);
                    for (var x = 0; x < 158; x++)
                        row[x].A = (byte)(row[x].A * x / 158);
                }
            });
            image.Mutate(x => x.DrawImage(hero, new Point(535, 135), 1f));
        }

        var medal = Color.ParseHex(athlete.Rank switch { 1 => "ffda7a", 2 => "d6e9ec", _ => "f0c4a0" });
        image.Mutate(ctx =>
        {
            var rankWidth = Text(ctx, Rank(athlete), 58, 226, 104, medal, display: true);
            Text(ctx, athlete.Flag.ToUpperInvariant(), 85 + rankWidth, 241, 27, Color.ParseHex("def6ec"), 451 - rankWidth);
            var (lines, font) = ShareCardCanvas.FitHeadline(fonts, athlete.Name, 78, 54, 478, 2, 39);
            for (var i = 0; i < lines.Count; i++)
                Text(ctx, lines[i], 57, 349 + i * font.Size * 1.03f, font.Size, Color.White, 478);
            var score = athlete.Score(athlete.Decimals);
            Text(ctx, score.TrimStart('-'), 57, 531, 154, Color.ParseHex("7ff1c7"), 474);
            Text(ctx, score.StartsWith('-') ? "years older" : "years reduced", 58, 642, 47, Color.ParseHex("eff9f7"), regular: true);
        });

        foreach (var row in card.Podium)
        {
            var active = row.Rank == athlete.Rank;
            var top = 714 + (row.Rank - 1) * 172;
            var y = top + 86;
            image.Mutate(ctx =>
            {
                if (active) ctx.Fill(Mint, new RectangularPolygon(0, top, 1080, 172));
                else if (row.Rank != athlete.Rank + 1)
                    ctx.Fill(Color.ParseHex("40545b"), new RectangularPolygon(0, top, 1080, 2));

                var color = active ? Ink : Color.White;
                var secondary = active ? Color.ParseHex("13393a") : Color.ParseHex("acc2c7");
                Text(ctx, Rank(row), 56, y, 42, secondary, 98, display: true);
                Text(ctx, "yr", 1024, y + 9, 34, secondary, align: HorizontalAlignment.Right, regular: true);
                var scoreWidth = Text(ctx, row.Score(row.Decimals), 983, y, 54, color, 218, HorizontalAlignment.Right);
                Text(ctx, row.Name, 313, y, 49, color, 644 - scoreWidth);
            });
            await PortraitAsync(image, row, 231, y, 108, ct);
        }
    }

    private async Task DrawResultAsync(Image<Rgba32> image, InstagramCardAthlete athlete, CancellationToken ct)
    {
        image.Mutate(DrawDial);
        await PortraitAsync(image, athlete, 540, 456, 496, ct);
        image.Mutate(ctx =>
        {
            const HorizontalAlignment center = HorizontalAlignment.Center;
            ctx.Fill(Paper, new EllipsePolygon(751, 654, 93));
            ctx.Fill(Color.ParseHex("16323c"), new EllipsePolygon(751, 654, 84));
            Text(ctx, Rank(athlete), 751, 654, 68, Color.White, 144, center, display: true);
            Text(ctx, athlete.Name, 540, 832, 87, Ink, 956, center);
            var date = athlete.Result?.DateUtc.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            var details = string.Join("  ·  ", new[] { athlete.Flag, date }.Where(s => !string.IsNullOrWhiteSpace(s)));
            Text(ctx, details, 540, 911, 34, Muted, 956, center, regular: true);
            if (athlete.Result is not { } result) return;

            Text(ctx, PublicHtmlFormat.Fixed(result.ChronologicalAge, 2), 174, 1065, 81, Ink, 255, center);
            Text(ctx, "Age at test", 174, 1137, 34, Muted, align: center, regular: true);
            ctx.DrawLine(Teal, 5, new PointF(314, 1065), new PointF(386, 1065));
            ctx.DrawLine(Teal, 5, new PointF(371, 1051), new PointF(386, 1065), new PointF(371, 1079));
            Text(ctx, PublicHtmlFormat.Fixed(result.BiologicalAge, 2), 544, 1065, 81, Ink, 255, center);
            Text(ctx, athlete.Clock + " age", 544, 1137, 34, Muted, align: center, regular: true);
            ctx.Fill(Teal, ShareCardCanvas.RoundedRect(714, 992, 306, 192, 24));
            var score = athlete.Score(2);
            Text(ctx, score.TrimStart('-'), 867, 1065, 81, Color.White, 270, center);
            Text(ctx, score.StartsWith('-') ? "Years older" : "Years reduced", 867, 1137, 34, Paper, 282, center, regular: true);
        });
    }

    private static void DrawDial(IImageProcessingContext ctx)
    {
        PointF Dial(float degrees, float radius)
        {
            var angle = degrees * MathF.PI / 180;
            return new PointF(540 + radius * MathF.Sin(angle), 456 - radius * MathF.Cos(angle));
        }
        var tick = Color.ParseHex("80a29e");
        var hour = Color.ParseHex("0f524f");
        for (var i = 0; i < 120; i++)
        {
            var major = i % 10 == 0;
            ctx.DrawLine(major ? hour : tick, major ? 5 : 2.5f, Dial(3 * i, 292),
                Dial(3 * i, major ? 266 : i % 2 == 0 ? 275 : 282));
        }
        var arc = Color.ParseHex("009682");
        ctx.DrawLine(arc, 12, Enumerable.Range(-23, 147).Select(d => Dial(d, 293)).ToArray());
        ctx.Fill(arc, new Polygon(new LinearLineSegment(new PointF(398, 204), new PointF(425, 159), new PointF(446, 200))));
    }

    private async Task PortraitAsync(Image<Rgba32> image, InstagramCardAthlete athlete, int x, int y, int size, CancellationToken ct)
    {
        using var photo = await loadPhoto(athlete.Portrait, ct);
        if (photo is null)
        {
            image.Mutate(ctx => ShareCardCanvas.DrawMonogramDisc(ctx, fonts, athlete.Name, x, y, size / 2f, Mint));
            return;
        }
        photo.Mutate(ctx => ctx.AutoOrient().Resize(new ResizeOptions { Size = new Size(size, size), Mode = ResizeMode.Crop }));
        ImageMasks.MakeCircular(photo);
        image.Mutate(ctx => ctx.DrawImage(photo, new Point(x - size / 2, y - size / 2), 1f));
    }

    private static string Rank(InstagramCardAthlete athlete) => FormattableString.Invariant($"#{athlete.Rank}");

    private void TrackedRight(IImageProcessingContext ctx, string text, float y, float size, Color color)
    {
        var font = fonts.Bold.CreateFont(size, FontStyle.Bold);
        const float tracking = 3.2f;
        var width = ShareCardCanvas.MeasureTracked(fonts, text, font, tracking);
        var origin = new PointF(1022 - width, ShareCardCanvas.CenterTextY(text, font, y, fonts));
        ShareCardCanvas.DrawTrackedText(ctx, fonts, text, font, color, origin, tracking);
    }

    private float Text(IImageProcessingContext ctx, string text, float x, float y, float size, Color color,
        float maxWidth = 1080, HorizontalAlignment align = HorizontalAlignment.Left, bool display = false, bool regular = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var family = display ? fonts.Display : regular ? fonts.Regular : fonts.Bold;
        var style = regular ? FontStyle.Regular : FontStyle.Bold;
        var font = family.CreateFont(size, style);
        if (TextMeasurer.MeasureSize(text, fonts.Text(font)).Width > maxWidth)
        {
            // Re-measure at the fitted size. A proportional estimate can leave the
            // last digit a fraction of a pixel too wide for the rank medallion.
            if (regular)
                text = ImageTextLayout.EllipsizeToWidth(text, font, maxWidth, fonts.Fallbacks);
            else
            {
                font = ImageTextLayout.FitFontToWidth(family, text, size, 22, maxWidth, fallbackFonts: fonts.Fallbacks);
                if (font.Size == 22 && !display)
                    text = ImageTextLayout.EllipsizeToWidth(text, font, maxWidth, fonts.Fallbacks);
            }
        }
        var options = fonts.Text(font);
        var bounds = TextMeasurer.MeasureBounds(text, options);
        var left = align switch
        {
            HorizontalAlignment.Center => x - bounds.Width / 2,
            HorizontalAlignment.Right => x - bounds.Width,
            _ => x
        };
        options.Origin = new PointF(left - bounds.Left, y - bounds.Top - bounds.Height / 2);
        ctx.DrawText(options, text, color);
        return bounds.Width;
    }
}
