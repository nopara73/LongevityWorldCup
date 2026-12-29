using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    private static readonly ProfileThumbnail[] ProfileThumbnails =
    [
        new("ProfilePicThumb", "_thumb_sm", Size: 96, Quality: 70),
        new("ProfilePicLeaderboardThumb", "_thumb_md", Size: 320, Quality: 84)
    ];
    private static readonly TimeSpan GeneratedProfileAssetRetention = TimeSpan.FromDays(7);

    private sealed record PublishedProfileImage(string ImageId, string Path, string Url);

    private sealed record ProfileThumbnail(string Property, string Suffix, int Size, int Quality);

    private sealed record FailedThumbnail(
        JsonObject Athlete, PublishedProfileImage Source, ProfileThumbnail Thumbnail, string Path);

    // Remember a size, never the photo bytes. A large or removed portrait
    // should not keep a large buffer alive between roster changes.
    private int _largestPortraitBytes;

    private sealed class PortraitBuffer(int previousLargest)
    {
        private const int MaxInitialCapacity = 4 * 1024 * 1024;
        private byte[] _bytes = GC.AllocateUninitializedArray<byte>(Math.Min(previousLargest, MaxInitialCapacity));

        public int LargestRead { get; private set; }

        public Memory<byte> GetMemory(int length)
        {
            LargestRead = Math.Max(LargestRead, length);
            if (_bytes.Length < length)
                _bytes = GC.AllocateUninitializedArray<byte>(length);
            return _bytes.AsMemory(0, length);
        }
    }

    private async Task<string?> LoadPortraitAsync(
        JsonObject athlete, string folderName, string? portrait, PortraitBuffer portraitBuffer,
        HashSet<string> activeGeneratedProfileAssets, List<FailedThumbnail> failedThumbnails, CancellationToken cancellationToken)
    {
        var publishedProfile = portrait is null
            ? null
            : await PublishProfileImageSnapshotAsync(portrait, folderName, portraitBuffer, cancellationToken).ConfigureAwait(false);
        athlete[ProfileImageIdProperty] = publishedProfile?.ImageId;
        athlete["ProfilePic"] = publishedProfile?.Url;
        if (publishedProfile is null)
        {
            foreach (var thumbnail in ProfileThumbnails)
                athlete[thumbnail.Property] = null;
            return null;
        }

        activeGeneratedProfileAssets.Add(Path.GetFullPath(publishedProfile.Path));
        using var renderer = new PortraitRenderer(publishedProfile);
        foreach (var thumbnail in ProfileThumbnails)
        {
            var path = Path.Combine(_profileThumbDir, $"{folderName}{thumbnail.Suffix}_{publishedProfile.ImageId}.webp");
            activeGeneratedProfileAssets.Add(Path.GetFullPath(path));
            var url = await renderer.GetThumbnailAsync(thumbnail, path, cancellationToken).ConfigureAwait(false);
            athlete[thumbnail.Property] = url ?? publishedProfile.Url;
            if (url is null)
                failedThumbnails.Add(new(athlete, publishedProfile, thumbnail, path));
        }
        return publishedProfile.ImageId;
    }

    private async Task<PublishedProfileImage> PublishProfileImageSnapshotAsync(
        string sourcePath,
        string folderName,
        PortraitBuffer portraitBuffer,
        CancellationToken cancellationToken)
    {
        Memory<byte> sourceBytes;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(
                    sourcePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read | FileShare.Delete,
                    bufferSize: 1,
                    options: FileOptions.Asynchronous | FileOptions.SequentialScan);
                sourceBytes = portraitBuffer.GetMemory(checked((int)stream.Length));
                await stream.ReadExactlyAsync(sourceBytes, cancellationToken).ConfigureAwait(false);
                if (stream.Length != sourceBytes.Length)
                    throw new IOException("Portrait changed during read.");
                break;
            }
            catch (IOException) when (attempt < 5)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }

        var imageId = Convert.ToHexStringLower(SHA256.HashData(sourceBytes.Span));
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        var publishedFileName = $"{folderName}_{imageId}{extension}";
        var publishedPath = Path.Combine(_publishedProfileDir, publishedFileName);
        await GeneratedImage.CopyAsync(publishedPath, sourceBytes, cancellationToken).ConfigureAwait(false);

        return new PublishedProfileImage(
            imageId,
            publishedPath,
            $"/generated/profiles/athletes/{publishedFileName}?v={imageId}");
    }

    // Decode and orient at most once for both sizes. A warm scan only checks
    // the generated files and does not allocate a pixel buffer.
    private sealed class PortraitRenderer(PublishedProfileImage source) : IDisposable
    {
        // Several hosts can share a cold cache. Hold one of a fixed number of
        // gates across both sizes, and only contend when a render is missing.
        private static readonly SemaphoreSlim[] Gates =
            Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

        private SemaphoreSlim? _gate;
        private Image? _original;

        internal async Task<string?> GetThumbnailAsync(ProfileThumbnail thumbnail, string path, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!GeneratedImage.HasCompleteWebp(path))
                    await RenderMissingAsync(thumbnail, path, ct).ConfigureAwait(false);
                return $"/generated/thumbs/athletes/{Path.GetFileName(path)}?v={source.ImageId}";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch
            {
                // Keep the published original usable while a thumbnail is unavailable.
                return null;
            }
        }

        private async Task RenderMissingAsync(ProfileThumbnail thumbnail, string path, CancellationToken ct)
        {
            if (_gate is null)
            {
                var gate = Gates[(uint)StringComparer.Ordinal.GetHashCode(source.Path) % (uint)Gates.Length];
                await gate.WaitAsync(ct).ConfigureAwait(false);
                _gate = gate;
                if (GeneratedImage.HasCompleteWebp(path))
                    return;
            }

            if (_original is null)
            {
                _original = ImageInput.Load(source.Path);
                _original.Mutate(ctx => ctx.AutoOrient());
            }
            ct.ThrowIfCancellationRequested();
            using var resized = _original.Clone(ctx => ctx.Resize(new ResizeOptions
            {
                Size = new Size(thumbnail.Size, thumbnail.Size),
                Mode = ResizeMode.Crop,
                Position = AnchorPositionMode.Center
            }));
            await GeneratedImage.SaveWebpAsync(path, resized, thumbnail.Quality, ct).ConfigureAwait(false);
        }

        public void Dispose()
        {
            _gate?.Release();
            _gate = null;
            _original?.Dispose();
        }
    }

    private async Task RetryFailedThumbnailsAsync(List<FailedThumbnail> failures, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var recovered = 0;
        foreach (var failure in failures)
        {
            using var renderer = new PortraitRenderer(failure.Source);
            var url = await renderer.GetThumbnailAsync(failure.Thumbnail, failure.Path, cancellationToken).ConfigureAwait(false);
            if (url is null)
                continue;

            ChangeRoster(() =>
            {
                if (ReferenceEquals(failure.Athlete.Parent, _athletes) || ReferenceEquals(failure.Athlete.Parent, _archivedProfiles))
                {
                    failure.Athlete[failure.Thumbnail.Property] = url;
                    recovered++;
                }
            });
        }
        _logger?.LogInformation("Recovered {RecoveredCount} of {FailedCount} portrait thumbnails in {ElapsedMs} ms.",
            recovered, failures.Count, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private void PruneStaleGeneratedProfileAssets(
        IReadOnlySet<string> activePaths,
        CancellationToken cancellationToken)
    {
        var cutoffUtc = DateTime.UtcNow - GeneratedProfileAssetRetention;
        PruneDirectory(_publishedProfileDir, activePaths, cutoffUtc, cancellationToken);
        PruneDirectory(_profileThumbDir, activePaths, cutoffUtc, cancellationToken);
    }

    private static void PruneDirectory(
        string directory,
        IReadOnlySet<string> activePaths,
        DateTime cutoffUtc,
        CancellationToken cancellationToken)
    {
        foreach (var path in Directory
                     .EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                     .Where(path => !path.EndsWith(".inactive", StringComparison.OrdinalIgnoreCase)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var inactiveMarkerPath = path + ".inactive";
            try
            {
                if (activePaths.Contains(Path.GetFullPath(path)))
                {
                    if (File.Exists(inactiveMarkerPath))
                        File.Delete(inactiveMarkerPath);
                    continue;
                }

                if (!File.Exists(inactiveMarkerPath))
                {
                    try
                    {
                        using var marker = new FileStream(
                            inactiveMarkerPath,
                            FileMode.CreateNew,
                            FileAccess.Write,
                            FileShare.Read);
                    }
                    catch (IOException) when (File.Exists(inactiveMarkerPath))
                    {
                        // Another instance recorded the same deactivation boundary.
                    }

                    continue;
                }

                if (File.GetLastWriteTimeUtc(inactiveMarkerPath) > cutoffUtc)
                    continue;

                File.Delete(path);
                File.Delete(inactiveMarkerPath);
            }
            catch (IOException)
            {
                // A concurrent render or static response can retain the file until
                // the next full athlete reload.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort retention cleanup must never block athlete hydration.
            }
        }

        foreach (var markerPath in Directory.EnumerateFiles(
                     directory,
                     "*.inactive",
                     SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var assetPath = markerPath[..^".inactive".Length];
                if (!File.Exists(assetPath))
                    File.Delete(markerPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
