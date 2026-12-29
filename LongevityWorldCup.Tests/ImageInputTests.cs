using LongevityWorldCup.Website.Tools;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class ImageInputTests
{
    [Theory]
    [InlineData("jpeg")]
    [InlineData("png")]
    [InlineData("webp")]
    [InlineData("bmp")]
    public async Task SupportedImagesStillDecode(string format)
    {
        using var original = new Image<Rgba32>(2, 3, Color.Red);
        using var stream = new MemoryStream();
        switch (format)
        {
            case "jpeg": original.SaveAsJpeg(stream); break;
            case "png": original.SaveAsPng(stream); break;
            case "webp": original.SaveAsWebp(stream); break;
            case "bmp": original.SaveAsBmp(stream); break;
        }
        stream.Position = 0;

        using var decoded = await ImageInput.LoadAsync<Rgba32>(stream);

        Assert.Equal(2, decoded.Width);
        Assert.Equal(3, decoded.Height);
    }

    [Fact]
    public async Task RemoteThumbnailsKeepSmallAnimationsAndRejectExcessFramesWithoutTruncating()
    {
        using var source = new Image<Rgba32>(8, 8, Color.Red);
        using var blue = new Image<Rgba32>(8, 8, Color.Blue);
        source.Frames.AddFrame(blue.Frames.RootFrame);

        using var small = new MemoryStream();
        source.SaveAsPng(small);
        using var content = new ByteArrayContent(small.ToArray());
        using var image = await ImageInput.LoadRemoteThumbnailAsync(content, default);
        Assert.Equal(2, image.Frames.Count);

        // A tiny canvas can still carry hundreds of frames in a small response.
        while (source.Frames.Count < 257)
            source.Frames.AddFrame(source.Frames[source.Frames.Count % 2]);
        using var large = new MemoryStream();
        source.SaveAsPng(large);
        using var tooMany = new ByteArrayContent(large.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => ImageInput.LoadRemoteThumbnailAsync(tooMany, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TiffBytesAreRejectedBeforeIdentificationOrDecoding(bool bigTiff)
    {
        var bytes = bigTiff ? TiffTestFiles.BoundedBigTiffHeader : TiffTestFiles.Classic;
        using var stream = new MemoryStream(bytes);

        Assert.Throws<UnknownImageFormatException>(() => ImageInput.Identify(stream));
        stream.Position = 0;
        Assert.Throws<UnknownImageFormatException>(() => ImageInput.Load(stream));
        Assert.Throws<UnknownImageFormatException>(() => ImageInput.Load(bytes));
        stream.Position = 0;
        await Assert.ThrowsAsync<UnknownImageFormatException>(() => ImageInput.LoadAsync(stream));
        stream.Position = 0;
        await Assert.ThrowsAsync<UnknownImageFormatException>(() => ImageInput.LoadAsync<Rgba32>(stream));
    }
}

internal static class TiffTestFiles
{
    // A valid, one-pixel Group 4 TIFF. No vulnerable encoder is needed to create it.
    internal static byte[] Classic => Convert.FromBase64String(
        "SUkqAAgAAAAJAAABAwABAAAAAQAAAAEBAwABAAAAAQAAAAIBAwABAAAAAQAAAAMBAwABAAAABAAAAAYBAwABAAAAAAAAABEBBAABAAAAegAAABUBAwABAAAAAQAAABYBBAABAAAAAQAAABcBBAABAAAABAAAAAAAAACACACA");

    // Keep the directory count bounded so a decoder regression cannot hang the test process.
    internal static byte[] BoundedBigTiffHeader =>
    [
        0x49, 0x49, 0x2b, 0, 8, 0, 0, 0,
        16, 0, 0, 0, 0, 0, 0, 0,
        1, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0
    ];
}
