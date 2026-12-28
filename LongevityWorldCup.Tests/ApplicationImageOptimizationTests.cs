using LongevityWorldCup.Website.Controllers;
using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Reflection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace LongevityWorldCup.Tests;

public class ApplicationImageOptimizationTests
{
    private readonly ApplicationImages _images = new(NullLogger.Instance);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TiffDisguisedAsJpegIsRejectedIncludingOriginalBytePassthrough(bool profile)
    {
        var dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(TiffTestFiles.Classic);
        var bytes = Assert.IsType<byte[]>(ApplicationImages.Decode(dataUrl));
        var result = profile
            ? _images.OptimizeProfile(bytes, "test-submission")
            : _images.OptimizeProof(bytes, "test-submission", 1);

        Assert.Null(result);
    }

    [Fact]
    public void ProofFormatComesFromTheImageEvenWhenTheDataUrlClaimsPng()
    {
        using var image = new Image<Rgba32>(32, 24, new Rgba32(255, 255, 255));
        using var stream = new MemoryStream();
        image.SaveAsGif(stream);
        var dataUrl = "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());

        var bytes = Assert.IsType<byte[]>(ApplicationImages.Decode(dataUrl));
        var proof = _images.OptimizeProof(bytes, "test-submission", 1);

        Assert.NotNull(proof);
        Assert.Equal("webp", proof.Extension);
        Assert.Same(WebpFormat.Instance, Image.DetectFormat(proof.Bytes));
    }

    [Fact]
    public void BoundedProofPngPassesThroughWithoutReencoding()
    {
        using var image = new Image<Rgba32>(320, 8, new Rgba32(255, 255, 255));
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        var bytes = stream.ToArray();
        var result = _images.OptimizeProof(bytes, "test-submission", 1);

        Assert.NotNull(result);
        Assert.Equal("png", result.Extension);
        Assert.Same(bytes, result.Bytes);

        var cleaned = _images.OptimizeProof([.. bytes, .. "extra"u8], "test-submission", 1);
        Assert.NotNull(cleaned);
        Assert.Same(WebpFormat.Instance, Image.DetectFormat(cleaned.Bytes));
        Assert.False(cleaned.Bytes.AsSpan().EndsWith("extra"u8));
    }

    [Fact]
    public void PlaceholderPngIsTooSmallForBothAnAthletePortraitAndProof()
    {
        using var image = new Image<Rgba32>(2, 2);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        var bytes = stream.ToArray();
        Assert.Null(_images.OptimizeProfile(bytes, "test-submission"));
        Assert.Null(_images.OptimizeProof(bytes, "test-submission", 1));
    }

    [Fact]
    public void ProofWithExifMetadataIsReencodedWithoutMetadata()
    {
        using var image = new Image<Rgba32>(32, 24, new Rgba32(255, 255, 255));
        image.Metadata.ExifProfile = new ExifProfile();
        image.Metadata.ExifProfile.SetValue(ExifTag.ImageDescription, "private proof metadata");
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        var bytes = stream.ToArray();
        var result = _images.OptimizeProof(bytes, "test-submission", 1);

        Assert.NotNull(result);
        Assert.Equal("webp", result.Extension);
        Assert.False(bytes.SequenceEqual(result.Bytes));
        using var optimizedImage = Image.Load(result.Bytes);
        Assert.Null(optimizedImage.Metadata.ExifProfile);
    }

    [Fact]
    public void ExifOrientedProofIsAutoOrientedBeforeMetadataIsRemoved()
    {
        using var image = new Image<Rgba32>(40, 20, new Rgba32(255, 255, 255));
        image.Metadata.ExifProfile = new ExifProfile();
        image.Metadata.ExifProfile.SetValue(ExifTag.Orientation, (ushort)6);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        var result = _images.OptimizeProof(stream.ToArray(), "test-submission", 1);

        Assert.NotNull(result);
        using var optimizedImage = Image.Load(result.Bytes);
        Assert.Equal(20, optimizedImage.Width);
        Assert.Equal(40, optimizedImage.Height);
        Assert.Null(optimizedImage.Metadata.ExifProfile);
    }

    [Fact]
    public void CorruptImageIsRejectedEvenWhenItsPngHeaderCanBeRead()
    {
        const string corruptTinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9pQ9JxwAAAAASUVORK5CYII=";
        var bytes = Convert.FromBase64String(corruptTinyPng);

        Assert.Null(_images.OptimizeProfile(bytes, "test-submission"));
        Assert.Null(_images.OptimizeProof(bytes, "test-submission", 1));
    }

    [Fact]
    public void OversizedProfileOptimizationFailureDoesNotFallBackToOriginalBytes()
    {
        var bytes = new byte[(4 * 1024 * 1024) + 1];
        Assert.Null(_images.OptimizeProfile(bytes, "test-submission"));
    }

    [Fact]
    public void OversizedProofOptimizationFailureDoesNotFallBackToOriginalBytes()
    {
        var bytes = new byte[(2 * 1024 * 1024) + 1];
        Assert.Null(_images.OptimizeProof(bytes, "test-submission", 1));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(" summer-pass ", "summer-pass")]
    public void NormalizeFreePassValueRequiresNonBlankToken(string? input, string? expected)
    {
        var method = typeof(ApplicationController).GetMethod("NormalizeFreePassValue", BindingFlags.Static | BindingFlags.NonPublic);

        Assert.NotNull(method);

        var result = method!.Invoke(null, [input]);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("mightyklaus", "mightyklaus")]
    [InlineData(" MightyKlaus ", "mightyklaus")]
    [InlineData("foo", null)]
    public void NormalizeDiscountValueAllowsOnlyReusableMightyKlausCode(string? input, string? expected)
    {
        var method = typeof(ApplicationController).GetMethod("NormalizeDiscountValue", BindingFlags.Static | BindingFlags.NonPublic);

        Assert.NotNull(method);

        var result = method!.Invoke(null, [input]);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ApplicationBtcpayFailureMessageDoesNotExposeProviderResponseBody()
    {
        var method = typeof(BtcpayInvoiceClient).GetMethod("BuildBtcpayFailureMessage", BindingFlags.Static | BindingFlags.NonPublic);

        Assert.NotNull(method);

        var result = (string)method!.Invoke(null, [HttpStatusCode.BadRequest])!;

        Assert.Equal("BTCPay API returned HTTP 400.", result);
        Assert.DoesNotContain("secret", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@", result, StringComparison.Ordinal);
    }
}
