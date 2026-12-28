using LongevityWorldCup.Website.Tools;
using System.Security.Cryptography;
using SixLabors.ImageSharp.Formats.Jpeg;

namespace LongevityWorldCup.Website.Business;

public sealed class InstagramImageService(IWebHostEnvironment environment, InstagramAnnouncementImageService cards)
{
    public async Task<string> RenderAsync(string rawText, Func<string, string>? resolveName, string? memePath, CancellationToken ct = default)
        => await RenderAsync(InstagramVisual.ForCustom(rawText, resolveName), memePath, ct);

    internal async Task<string> RenderAsync(InstagramVisual visual, string? memePath, CancellationToken ct = default)
    {
        // The renderer owns the 1080 x 1350 canvas, including prepared artwork.
        using var jpeg = await cards.RenderAsync(visual, ct, memePath, new JpegEncoder { Quality = 90 });
        if (jpeg.Length > 8_000_000) throw new InvalidOperationException("Instagram announcement image exceeds the supported size.");
        var bytes = jpeg.GetBuffer().AsMemory(0, (int)jpeg.Length);
        var filename = Convert.ToHexStringLower(SHA256.HashData(bytes.Span)) + ".jpg";
        var directory = Path.Combine(environment.WebRootPath, "generated", "instagram");
        Directory.CreateDirectory(directory);
        await GeneratedImage.CopyAsync(Path.Combine(directory, filename), bytes, ct);
        return "https://longevityworldcup.com/generated/instagram/" + filename;
    }
}
