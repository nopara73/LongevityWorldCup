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

    private async Task<string?> LoadPortraitAsync(
        JsonObject athlete, string folder, MemoryStream portraitBuffer, HashSet<string> activeGeneratedProfileAssets,
        List<FailedThumbnail> failedThumbnails, CancellationToken cancellationToken)
    {
        var folderName = Path.GetFileName(folder);
        var pic = AthleteFiles.ProfileImage(folder);
        var publishedProfile = pic is null
            ? null
            : await PublishProfileImageSnapshotAsync(pic, folderName, portraitBuffer, cancellationToken).ConfigureAwait(false);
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
        MemoryStream portraitBuffer,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(
                    sourcePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read | FileShare.Delete,
                    bufferSize: 64 * 1024,
                    options: FileOptions.Asynchronous | FileOptions.SequentialScan);
                portraitBuffer.SetLength(0);
                await stream.CopyToAsync(portraitBuffer, cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (IOException) when (attempt < 5)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }

        var sourceBytes = portraitBuffer.GetBuffer().AsMemory(0, checked((int)portraitBuffer.Length));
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
        private Image? _original;

        internal async Task<string?> GetThumbnailAsync(ProfileThumbnail thumbnail, string path, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!GeneratedImage.HasCompleteWebp(path))
                {
                    if (_original is null)
                    {
                        _original = ImageInput.Load(source.Path);
                        _original.Mutate(ctx => ctx.AutoOrient());
                        _original.Metadata.ExifProfile = null;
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
                return $"/generated/thumbs/athletes/{Path.GetFileName(path)}?v={source.ImageId}";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch
            {
                // Keep the published original usable while a thumbnail is unavailable.
                return null;
            }
        }

        public void Dispose() => _original?.Dispose();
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
