using System.Buffers;
using System.Security.Cryptography;
using LongevityWorldCup.Website.Tools;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace LongevityWorldCup.Website.Business;

public sealed record ProofPreview(string Path, string Revision, DateTimeOffset LastModified);

// Originals remain the public evidence. These disposable, content-addressed
// previews are generated only when a visitor reaches the gallery.
public sealed class ProofPreviewService(IWebHostEnvironment environment, ILogger<ProofPreviewService> logger) : IDisposable
{
    private readonly SemaphoreSlim _generation = new(2, 2);
    private readonly string _athletes = Path.Combine(environment.WebRootPath, "athletes");
    private readonly string _cache = Path.Combine(environment.WebRootPath, "generated", "thumbs", "proofs");
    private readonly Lock _cacheMaintenance = new();
    private DateTime _nextPruneUtc;

    public static bool IsProofFile(string filename) =>
        filename.StartsWith("proof_", StringComparison.OrdinalIgnoreCase)
        && filename.Length <= 100
        && filename.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
        && Path.GetExtension(filename).ToLowerInvariant() is ".webp" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif";

    public async Task<ProofPreview?> GetAsync(string athlete, string filename, CancellationToken ct)
    {
        if (athlete.Length is 0 or > 100
            || !athlete.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            || !IsProofFile(filename)) return null;

        var folder = Path.Combine(_athletes, athlete);
        var source = Path.Combine(folder, filename);
        if (!File.Exists(Path.Combine(folder, "athlete.json")) || !File.Exists(source)) return null;

        await _generation.WaitAsync(ct);
        byte[]? bytes = null;
        string? pending = null;
        try
        {
            int length;
            DateTime lastModified;
            await using (var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                bufferSize: 1, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var fileLength = file.Length;
                if (fileLength is <= 0 or > 32 * 1024 * 1024) return null;
                length = (int)fileLength;
                lastModified = File.GetLastWriteTimeUtc(file.SafeFileHandle);
                bytes = ArrayPool<byte>.Shared.Rent(length);
                await file.ReadExactlyAsync(bytes.AsMemory(0, length), ct);
            }
            var revision = Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, length)));
            // Bump this recipe suffix when preview dimensions/encoding change.
            var path = Path.Combine(_cache, $"{revision}-640-v1.webp");
            Directory.CreateDirectory(_cache);
            if (!TryUseCachedPreview(path))
            {
                using var input = new MemoryStream(bytes, 0, length, writable: false);
                var info = ImageInput.Identify(input);
                if ((long)info.Width * info.Height > 40_000_000) return null;
                input.Position = 0;
                using var image = ImageInput.Load(input);
                image.Mutate(x => x.AutoOrient());
                image.Mutate(x => x.Resize(new ResizeOptions
                {
                    Size = new Size(Math.Min(640, image.Width), Math.Min(640, image.Height)), Mode = ResizeMode.Max
                }));
                image.Metadata.ExifProfile = null;
                image.Metadata.XmpProfile = null;
                image.Metadata.IptcProfile = null;
                pending = Path.Combine(_cache, $".{Guid.NewGuid():N}.tmp");
                await image.SaveAsync(pending, new WebpEncoder
                {
                    FileFormat = WebpFileFormatType.Lossy, Quality = 82
                }, ct);
                // Readers never see a partially encoded image, including when
                // two requests for the same proof arrive together.
                if (File.Exists(path) && new FileInfo(path).Length == 0) File.Delete(path);
                try
                {
                    File.Move(pending, path, overwrite: false);
                    pending = null;
                }
                catch (IOException) when (File.Exists(path) && new FileInfo(path).Length > 0) { }
                catch (UnauthorizedAccessException) when (File.Exists(path) && new FileInfo(path).Length > 0) { }
            }
            return new ProofPreview(path, revision + "-640-v1", lastModified);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageFormatException or NotSupportedException)
        {
            logger.LogWarning(ex, "Could not create proof preview for {Athlete}/{Proof}", athlete, filename);
            return null;
        }
        finally
        {
            if (bytes is not null) ArrayPool<byte>.Shared.Return(bytes);
            if (pending is not null)
            {
                try { File.Delete(pending); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            _generation.Release();
        }
    }

    private bool TryUseCachedPreview(string path)
    {
        lock (_cacheMaintenance)
        {
            var now = DateTime.UtcNow;
            var preview = new FileInfo(path);
            var cached = preview.Exists && preview.Length > 0;
            if (cached && preview.LastWriteTimeUtc < now.AddDays(-1))
                preview.LastWriteTimeUtc = now;
            if (now >= _nextPruneUtc)
            {
                _nextPruneUtc = now.AddDays(1);
                PruneUnusedPreviews(now.AddDays(-30));
            }
            return cached;
        }
    }

    private void PruneUnusedPreviews(DateTime cutoff)
    {
        foreach (var path in Directory.EnumerateFiles(_cache))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(path) < cutoff) File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public void Dispose() => _generation.Dispose();
}
