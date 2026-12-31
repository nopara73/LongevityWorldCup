using LongevityWorldCup.Website.Tools;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;
using System.Buffers.Text;
using System.Buffers.Binary;
using System.IO.Compression;

namespace LongevityWorldCup.Website.Business;

internal sealed record ApplicationImage(byte[] Bytes, string Extension)
{
    internal async Task WriteAsync(ZipArchive archive, string name, CancellationToken ct)
    {
        var entry = archive.CreateEntry($"{name}.{Extension}", CompressionLevel.NoCompression);
        await using var output = await entry.OpenAsync(ct);
        await output.WriteAsync(Bytes, ct);
    }
}

internal sealed class ApplicationImages(ILogger logger)
{
    private const int MaxDataUrlLength = 10 * 1024 * 1024;
    private const int MaxProfileDimension = 2048;
    private const int MaxProofDimension = 2560;
    private const int MaxOriginalProofBytes = 2 * 1024 * 1024;

    internal static bool IsSubmittedImageData(string? value)
        => value.AsSpan().TrimStart().StartsWith("data:image/", StringComparison.OrdinalIgnoreCase);

    internal static byte[]? Decode(string? dataUrl)
    {
        if (dataUrl is null || dataUrl.Length > MaxDataUrlLength) return null;

        // The browser may send a generic MIME type. Only the decoder decides the file format.
        var source = dataUrl.AsSpan().Trim();
        const string marker = ";base64,";
        if (!source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        var separator = source.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (separator <= "data:".Length) return null;

        var encoded = source[(separator + marker.Length)..];
        if (!Base64.IsValid(encoded, out var length) || length == 0) return null;
        var bytes = GC.AllocateUninitializedArray<byte>(length);
        return Convert.TryFromBase64Chars(encoded, bytes, out var written) && written == length ? bytes : null;
    }

    internal List<ApplicationImage>? ReadLabPages(List<string> data, CancellationToken ct)
    {
        if (data.Count is < 1 or > 37) return null;
        var pages = new List<ApplicationImage>();
        foreach (var source in data.Distinct(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (ApplicationImages.Decode(source) is not { } bytes ||
                OptimizeProof(bytes, null, pages.Count + 1) is not { } image) return null;
            pages.Add(image);
        }
        return pages;
    }

    internal ApplicationImage? OptimizeProfile(byte[] bytes, string? submissionId)
        => Optimize(bytes, submissionId, proofIndex: null, MaxProfileDimension);

    internal ApplicationImage? OptimizeProof(byte[] bytes, string? submissionId, int proofIndex)
        => Optimize(bytes, submissionId, proofIndex, MaxProofDimension);

    private ApplicationImage? Optimize(byte[] bytes, string? submissionId, int? proofIndex, int maxDimension)
    {
        try
        {
            if (proofIndex.HasValue && bytes.Length <= MaxOriginalProofBytes
                && OriginalProofExtension(bytes) is { } extension)
                return new(bytes, extension);

            using var image = ImageInput.Load(bytes);
            if (ImageInput.IsPlaceholder(image.Width, image.Height)) return null;
            image.Mutate(x => x.AutoOrient());
            if (Math.Max(image.Width, image.Height) > maxDimension)
            {
                image.Mutate(x => x.Resize(new ResizeOptions
                {
                    Mode = ResizeMode.Max,
                    Size = new Size(maxDimension, maxDimension)
                }));
            }

            var encoder = proofIndex.HasValue
                ? new WebpEncoder { FileFormat = WebpFileFormatType.Lossy, Quality = 88, SkipMetadata = true }
                : new WebpEncoder { FileFormat = WebpFileFormatType.Lossy, SkipMetadata = true };
            using var output = new MemoryStream();
            image.Save(output, encoder);
            return new(output.ToArray(), "webp");
        }
        catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException)
        {
            logger.LogWarning(
                "Rejected unreadable application image. SubmissionId={SubmissionId} ProofIndex={ProofIndex} ExceptionType={ExceptionType} Bytes={Bytes}",
                submissionId, proofIndex, ex.GetType().Name, bytes.Length);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogError(
                "Image optimization failed. SubmissionId={SubmissionId} ProofIndex={ProofIndex} ExceptionType={ExceptionType} Bytes={Bytes}",
                submissionId, proofIndex, ex.GetType().Name, bytes.Length);
            return null;
        }
    }

    private static string? OriginalProofExtension(byte[] bytes)
    {
        // Use the decoder's metadata without expanding every page to a full pixel buffer.
        using var stream = new MemoryStream(bytes, writable: false);
        var image = ImageInput.Identify(stream);
        var metadata = image.Metadata;
        if (ImageInput.IsPlaceholder(image.Width, image.Height)
            || image.Width > MaxProofDimension || image.Height > MaxProofDimension
            || metadata.ExifProfile is not null || metadata.IptcProfile is not null || metadata.XmpProfile is not null)
            return null;

        // An unusual file ending falls back to decoding and re-encoding the pixels.
        return metadata.DecodedImageFormat switch
        {
            JpegFormat when bytes.AsSpan().EndsWith((ReadOnlySpan<byte>)[0xff, 0xd9]) => "jpg",
            PngFormat when metadata.GetPngMetadata().TextData.Count == 0
                && bytes.AsSpan().EndsWith((ReadOnlySpan<byte>)[0x49, 0x45, 0x4e, 0x44, 0xae, 0x42, 0x60, 0x82]) => "png",
            WebpFormat when BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)) == bytes.Length - 8 => "webp",
            _ => null
        };
    }
}
