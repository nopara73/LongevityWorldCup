using System.Buffers.Binary;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;

namespace LongevityWorldCup.Website.Business;

// Generated files are disposable. A partial copy must not permanently hide
// the original, or make a later startup collide with an occupied cache path.
internal static class GeneratedImage
{
    // Only use the portrait selected by the published roster. A source
    // directory can also contain lab proofs or a replacement under review.
    internal static string? PublishedPortrait(string webRoot, string? url)
    {
        const string prefix = "/generated/profiles/athletes/";
        if (url is null || !url.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var name = url.AsSpan(prefix.Length);
        var query = name.IndexOf('?');
        if (query >= 0) name = name[..query];
        if (name.IsEmpty || name.ContainsAny('/', '\\') || name.SequenceEqual(".") || name.SequenceEqual(".."))
            return null;
        var path = Path.Combine(webRoot, "generated", "profiles", "athletes", name.ToString());
        return File.Exists(path) ? path : null;
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 1);

    private static bool Matches(string path, ReadOnlySpan<byte> source)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var file = Open(path);
            if (file.Length != source.Length) return false;
            Span<byte> buffer = stackalloc byte[8192];
            while (!source.IsEmpty)
            {
                var block = buffer[..Math.Min(buffer.Length, source.Length)];
                file.ReadExactly(block);
                if (!block.SequenceEqual(source[..block.Length])) return false;
                source = source[block.Length..];
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static bool HasCompletePng(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            // A PNG has a fixed signature and ends with an empty IEND chunk
            // and its CRC. Check both ends without decoding the whole card.
            using var file = Open(path);
            if (file.Length < 45) return false;
            Span<byte> bytes = stackalloc byte[12];
            file.ReadExactly(bytes[..8]);
            if (bytes[0] != 0x89 || !bytes[1..8].SequenceEqual("PNG\r\n\u001a\n"u8)) return false;
            file.Seek(-bytes.Length, SeekOrigin.End);
            file.ReadExactly(bytes);
            return bytes[..8].SequenceEqual("\0\0\0\0IEND"u8)
                && BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]) == 0xAE426082;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static bool HasCompleteWebp(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            // RIFF carries the exact file length minus its first eight bytes.
            // Check the container without decoding every cached thumbnail.
            using var file = Open(path);
            Span<byte> header = stackalloc byte[16];
            file.ReadExactly(header);
            return header[..4].SequenceEqual("RIFF"u8)
                && BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) == file.Length - 8
                && header[8..15].SequenceEqual("WEBPVP8"u8)
                && header[15] is (byte)' ' or (byte)'L' or (byte)'X';
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static Task CopyAsync(string path, ReadOnlyMemory<byte> source, CancellationToken ct)
    {
        if (Matches(path, source.Span)) return Task.CompletedTask;
        return PublishAsync(path, pending => File.WriteAllBytesAsync(pending, source, ct),
            () => Matches(path, source.Span), ct);
    }

    internal static Task SaveWebpAsync(string path, Image image, int quality, CancellationToken ct) =>
        PublishAsync(path, pending => EncodeWebpAsync(pending, image, quality, ct), () => HasCompleteWebp(path), ct);

    // A complete cached thumbnail can win a race, but a previous upload
    // at the same path must never count as a successful replacement.
    internal static Task SaveUploadedWebpAsync(string path, Image image, int quality, CancellationToken ct) =>
        PublishAsync(path, pending => EncodeWebpAsync(pending, image, quality, ct), static () => false, ct);

    private static Task EncodeWebpAsync(string path, Image image, int quality, CancellationToken ct)
    {
        // Callers have already applied the camera orientation. Preserve color
        // profiles, but drop personal metadata before publishing the image.
        image.Metadata.ExifProfile = null;
        image.Metadata.IptcProfile = null;
        image.Metadata.XmpProfile = null;
        foreach (var frame in image.Frames)
        {
            frame.Metadata.ExifProfile = null;
            frame.Metadata.IptcProfile = null;
            frame.Metadata.XmpProfile = null;
        }
        return image.SaveAsync(path, new WebpEncoder { FileFormat = WebpFileFormatType.Lossy, Quality = quality }, ct);
    }

    private static async Task PublishAsync(string path, Func<string, Task> write, Func<bool> published, CancellationToken ct)
    {
        var pending = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await write(pending).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            try
            {
                File.Move(pending, path, overwrite: true);
            }
            catch (Exception error) when ((error is IOException or UnauthorizedAccessException) && published())
            {
                // Another publisher won and a reader may already hold its file open.
            }
        }
        finally
        {
            try { File.Delete(pending); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
