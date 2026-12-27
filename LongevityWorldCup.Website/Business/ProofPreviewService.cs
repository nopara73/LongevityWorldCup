using System.Buffers;
using System.Security.Cryptography;
using LongevityWorldCup.Website.Tools;
using SixLabors.ImageSharp;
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
    private readonly Dictionary<string, TaskCompletionSource> _rendering = [];
    private DateTime _nextPruneUtc;

    public static bool IsProofFile(string filename) => AthleteFiles.IsProofFile(filename);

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
            if (!await EnsurePreviewAsync(path, bytes, length, ct).ConfigureAwait(false)) return null;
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
            _generation.Release();
        }
    }

    private async Task<bool> EnsurePreviewAsync(string path, byte[] bytes, int length, CancellationToken ct)
    {
        // Concurrent readers can share an encode only after hashing their own
        // snapshot. A filename and mtime alone do not identify a proof.
        while (true)
        {
            Task pending;
            lock (_cacheMaintenance)
            {
                if (TryUseCachedPreview(path)) return true;
                if (!_rendering.TryGetValue(path, out var active))
                {
                    _rendering[path] = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    break;
                }
                pending = active.Task;
            }

            // A cancelled renderer must not cancel a visitor still waiting for this proof.
            await pending.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {
            using var input = new MemoryStream(bytes, 0, length, writable: false);
            var info = ImageInput.Identify(input);
            if ((long)info.Width * info.Height > 40_000_000) return false;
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
            await GeneratedImage.SaveWebpAsync(path, image, 82, ct).ConfigureAwait(false);
            return true;
        }
        finally
        {
            lock (_cacheMaintenance)
            {
                _rendering.Remove(path, out var finished);
                finished!.SetResult();
            }
        }
    }

    // The caller holds _cacheMaintenance while touching and pruning cache entries.
    private bool TryUseCachedPreview(string path)
    {
        var now = DateTime.UtcNow;
        var cached = GeneratedImage.HasCompleteWebp(path);
        if (cached && File.GetLastWriteTimeUtc(path) < now.AddDays(-1))
            File.SetLastWriteTimeUtc(path, now);
        if (now >= _nextPruneUtc)
        {
            _nextPruneUtc = now.AddDays(1);
            PruneUnusedPreviews(now.AddDays(-30));
        }
        return cached;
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
