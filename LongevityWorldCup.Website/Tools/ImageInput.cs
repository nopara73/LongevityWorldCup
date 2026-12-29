using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Pbm;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Qoi;
using SixLabors.ImageSharp.Formats.Tga;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;

namespace LongevityWorldCup.Website.Tools;

/// <summary>Reads supported images without enabling ImageSharp 3's vulnerable TIFF paths.</summary>
public static class ImageInput
{
    // A tight crop can be very narrow. Only exclude images tiny on both axes.
    internal static bool IsPlaceholder(int width, int height) => width <= 2 && height <= 2;

    // Keep the existing formats except TIFF. Detect the bytes, never trust an upload's extension.
    private static readonly DecoderOptions Options = new()
    {
        Configuration = new Configuration(
            new BmpConfigurationModule(), new GifConfigurationModule(), new JpegConfigurationModule(),
            new PbmConfigurationModule(), new PngConfigurationModule(), new QoiConfigurationModule(),
            new TgaConfigurationModule(), new WebpConfigurationModule())
    };

    // v3 retains ICC profiles as raw bytes. Do not access their lazy Entries parser.
    // Preserve camera orientation and color profiles for existing image processing.
    public static Image Load(Stream input) => Image.Load(Options, input);
    public static Image Load(byte[] input) => Image.Load(Options, input);
    public static Image Load(string path) => Image.Load(Options, path);

    public static async Task<Image> LoadAsync(Stream input, CancellationToken ct = default)
        => await Image.LoadAsync(Options, input, ct).ConfigureAwait(false);

    public static async Task<Image<TPixel>> LoadAsync<TPixel>(Stream input, CancellationToken ct = default)
        where TPixel : unmanaged, IPixel<TPixel>
        => await Image.LoadAsync<TPixel>(Options, input, ct).ConfigureAwait(false);

    public static async Task<Image<TPixel>> LoadAsync<TPixel>(string path, CancellationToken ct = default)
        where TPixel : unmanaged, IPixel<TPixel>
        => await Image.LoadAsync<TPixel>(Options, path, ct).ConfigureAwait(false);

    private static readonly DecoderOptions ThumbnailHeader = new() { Configuration = Options.Configuration, MaxFrames = 1 };

    internal static async Task<Image<Rgba32>> LoadRemoteThumbnailAsync(HttpContent content, CancellationToken ct)
    {
        const int maxBytes = 8 * 1024 * 1024;
        const int maxPixels = 2048 * 2048;
        await content.LoadIntoBufferAsync(maxBytes, ct).ConfigureAwait(false);
        await using var input = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);

        // Read just the canvas size. Identifying every frame can reject a valid animated PNG.
        var info = await Image.IdentifyAsync(ThumbnailHeader, input, ct).ConfigureAwait(false);
        var pixels = (long)info.Width * info.Height;
        if (pixels is <= 0 or > maxPixels)
            throw new InvalidDataException("Remote thumbnail is too large.");

        // Detect an extra frame instead of silently truncating an animation. ImageSharp 3
        // counts the default PNG image separately when limiting animated PNG frames.
        var frames = (uint)Math.Min(256, maxPixels / pixels);
        var limit = frames + (info.Metadata.DecodedImageFormat is PngFormat ? 2u : 1u);
        var options = new DecoderOptions { Configuration = Options.Configuration, MaxFrames = limit };
        input.Position = 0;
        var image = await Image.LoadAsync<Rgba32>(options, input, ct).ConfigureAwait(false);
        if (image.Frames.Count <= frames) return image;

        image.Dispose();
        throw new InvalidDataException("Remote thumbnail has too many frames.");
    }

    // Retain metadata presence here so the original-byte passthrough check can reject it.
    public static ImageInfo Identify(Stream input) => Image.Identify(Options, input);
}
