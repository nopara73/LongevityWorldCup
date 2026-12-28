using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;

namespace LongevityWorldCup.Website.Business;

internal sealed class SocialCardFonts
{
    private readonly string _regularPath;
    private readonly string _boldPath;
    private readonly Lazy<(FontFamily Regular, FontFamily Bold, IReadOnlyList<FontFamily> Fallbacks)> _families;

    internal SocialCardFonts(string webRootPath)
    {
        var directory = Path.Combine(webRootPath, "assets", "fonts");
        _regularPath = Path.Combine(directory, "Poppins-Regular.ttf");
        _boldPath = Path.Combine(directory, "Poppins-Bold.ttf");
        _families = new(() =>
        {
            var collection = new FontCollection();
            var regular = collection.Add(_regularPath);
            var bold = collection.Add(_boldPath);
            // Reuse the share cards' Roboto and Noto fonts when available.
            var shared = ShareCardCanvas.GetFonts(webRootPath);
            IReadOnlyList<FontFamily> fallbacks = shared.Exist
                ? [shared.Regular, .. shared.Fallbacks.Where(family => family.Name != regular.Name)]
                : [];
            return (regular, bold, fallbacks);
        });
    }

    internal bool Exist => File.Exists(_regularPath) && File.Exists(_boldPath);
    internal FontFamily Regular => _families.Value.Regular;
    internal FontFamily Bold => _families.Value.Bold;
    internal IReadOnlyList<FontFamily> Fallbacks => _families.Value.Fallbacks;
    internal RichTextOptions Text(Font font, PointF origin = default) => new(font) { Origin = origin, FallbackFontFamilies = Fallbacks };
}
