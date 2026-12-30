using System.Globalization;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace LongevityWorldCup.Website.Business;

internal sealed class XInsightChart(IImageProcessingContext ctx, SocialCardFonts fonts)
{
    internal static readonly Color Background = Color.ParseHex("#0D161D");
    private static readonly Color Rule = Color.ParseHex("#2D3C46");
    private static readonly Color Muted = Color.ParseHex("#A8B8C2");
    private static readonly Color Neutral = Color.ParseHex("#657F90");
    private static readonly Color Teal = Color.ParseHex("#50E4CE");
    private static readonly Color Gold = Color.ParseHex("#FFCC6B");

    internal void Draw(XInsight fact, Image<Rgba32> mark)
    {
        ctx.DrawImage(mark, new Point(35, 11), 1f);
        Text("LONGEVITY WORLD CUP", 102, 40, 24, Color.White);
        switch (fact.Graphic)
        {
            case XInsight.TopTens lists:
                Text("TOP 10", 1152, 40, 24, Muted, right: true);
                DrawRanks(lists);
                break;
            case XInsight.Differences gaps:
                Text($"{fact.Total} ATHLETES", 1152, 40, 24, Muted, right: true);
                DrawDifferences(gaps.Years, fact.Topic == "clocks");
                break;
        }
    }

    private void DrawRanks(XInsight.TopTens lists)
    {
        const int left = 48, right = 692;
        static int Row(int i) => 174 + 50 * i;
        void Header(string label, int x, int count)
        {
            Text(label, x, 106, 43, Color.White);
            Text($"{count} athletes", x + 460, 110, 26, Muted, right: true);
            ctx.DrawLine(Rule, 2, new PointF(x, 143), new PointF(x + 460, 143));
        }
        Header("Bortz", left, lists.Bortz.Count);
        Header("Pheno", right, lists.Pheno.Count);

        var leftColors = new Color?[10];
        var rightColors = new Color?[10];
        for (var i = 0; i < lists.Matches.Count; ++i)
        {
            var (b, p) = lists.Matches[i];
            var color = i % 2 == 0 ? Teal : Gold;
            leftColors[b] = rightColors[p] = color;
            var from = Row(b);
            var to = Row(p);
            PointF[] curve = [new(514, from), new(612, from), new(588, to), new(686, to)];
            ctx.DrawBeziers(Background, 15, curve);
            ctx.DrawBeziers(color, 6, curve);
        }

        void Column(IReadOnlyList<PublicAthlete> list, int x, Color?[] colors)
        {
            for (var i = 0; i < 10; ++i)
            {
                var row = list[i].Row;
                var shared = colors[i].HasValue;
                if (colors[i] is { } ink) ctx.Fill(ink, new RectangularPolygon(x - 7, Row(i) - 23, 474, 46));
                Text($"{i + 1}", x + 44, Row(i), 27, shared ? Background : Muted, right: true);
                Text(row.DisplayName, x + 67, Row(i), 31, shared ? Background : Color.White, width: 388);
            }
        }
        Column(lists.Bortz, left, leftColors);
        Column(lists.Pheno, right, rightColors);
    }

    private void DrawDifferences(double[] years, bool clocks)
    {
        Text(clocks ? "Bortz age − Pheno age" : "Crowd age − actual age", 48, 110, 46, Color.White);
        Text("YEARS", 1152, 117, 24, Muted, right: true);

        const float zero = 401, left = 118, width = 1034;
        var range = Math.Max(clocks ? 10 : 15, years.Max(Math.Abs));
        float Offset(double value) => (float)(190 * value / range);
        void Line(int value)
        {
            var y = zero - Offset(value);
            ctx.DrawLine(value == 0 ? Muted : Rule, 2, new PointF(left, y), new PointF(1152, y));
            Text(Signed(value), 100, y, 27, Muted, right: true);
        }
        var cutoff = clocks ? 5 : 10;
        if (Offset(cutoff) >= 33)
        {
            if (clocks) Line(5);
            Line(-cutoff);
        }

        Color Bar(double g) => (clocks ? Math.Abs(g) > 5 : g <= -10) ? (g < 0 ? Teal : Gold) : Neutral;
        var step = width / years.Length;
        for (var i = 0; i < years.Length; ++i)
        {
            var g = years[i];
            var dy = Offset(g);
            if (dy == 0) continue;
            ctx.Fill(Bar(g), new RectangularPolygon(left + (i + .08f) * step, zero - Math.Max(0, dy), .84f * step, Math.Abs(dy)));
        }
        Line(0);

        if (years[0] < 0) Text(Signed(years[0]), left, zero - Offset(years[0]) + 34, 35, Bar(years[0]));
        if (years[^1] > 0) Text(Signed(years[^1]), 1152, zero - Offset(years[^1]) - 34, 35, Bar(years[^1]), right: true);
    }

    private static string Signed(double value) => value.ToString("+0.#;−0.#;0", CultureInfo.InvariantCulture);

    private void Text(string text, float x, float y, float size, Color color, bool right = false, float width = 0)
    {
        var font = width > 0
            ? ImageTextLayout.FitFontToWidth(fonts.Bold, text, size, 23, width, fallbackFonts: fonts.Fallbacks)
            : fonts.Bold.CreateFont(size, FontStyle.Bold);
        if (width > 0) text = ImageTextLayout.EllipsizeToWidth(text, font, width, fonts.Fallbacks);
        var options = fonts.Text(font, new PointF(x, y));
        options.VerticalAlignment = VerticalAlignment.Center;
        if (right) options.HorizontalAlignment = HorizontalAlignment.Right;
        ctx.DrawText(options, text, color);
    }
}
