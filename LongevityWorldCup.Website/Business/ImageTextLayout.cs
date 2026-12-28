using System.Globalization;
using SixLabors.Fonts;
using SixLabors.ImageSharp.Drawing.Processing;

namespace LongevityWorldCup.Website.Business;

internal static class ImageTextLayout
{
    internal static Font FitFontToWidth(FontFamily family, string text, float startSize, float minSize, float maxWidth, float sizeStep = 2f, IReadOnlyList<FontFamily>? fallbackFonts = null)
    {
        var size = startSize;
        while (size > minSize)
        {
            var font = family.CreateFont(size, FontStyle.Bold);
            if (TextMeasurer.MeasureSize(text, new RichTextOptions(font) { FallbackFontFamilies = fallbackFonts ?? [] }).Width <= maxWidth)
                return font;
            size -= sizeStep;
        }

        return family.CreateFont(minSize, FontStyle.Bold);
    }

    internal static string EllipsizeToWidth(string text, Font font, float maxWidth, IReadOnlyList<FontFamily>? fallbackFonts = null)
    {
        const string ellipsis = "...";
        var options = new RichTextOptions(font) { FallbackFontFamilies = fallbackFonts ?? [] };
        if (TextMeasurer.MeasureSize(text, options).Width <= maxWidth)
            return text;

        return FittingPrefix(text, options, maxWidth, ellipsis) + ellipsis;
    }

    internal static string FittingPrefix(string text, RichTextOptions options, float maxWidth, string suffix = "")
    {
        var trimmed = text.TrimEnd();
        var starts = StringInfo.ParseCombiningCharacters(trimmed);
        var low = 0;
        var high = starts.Length;
        while (low < high)
        {
            var middle = low + ((high - low + 1) / 2);
            var end = middle == starts.Length ? trimmed.Length : starts[middle];
            if (TextMeasurer.MeasureSize(trimmed[..end].TrimEnd() + suffix, options).Width <= maxWidth)
                low = middle;
            else high = middle - 1;
        }
        var length = low == starts.Length ? trimmed.Length : starts[low];
        return trimmed[..length].TrimEnd();
    }
}
