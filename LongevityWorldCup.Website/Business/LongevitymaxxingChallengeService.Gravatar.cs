using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using LongevityWorldCup.Website.Tools;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private const string GravatarMissingCacheVersion = "v4";
    private const string GravatarUserAgent = "LongevityWorldCup/1.0 (+https://longevityworldcup.com)";
    private static readonly TimeSpan GravatarMissingCacheDuration = TimeSpan.FromDays(1);

    private readonly Channel<IReadOnlyList<ParticipantProfile>> _pictureRosters =
        Channel.CreateBounded<IReadOnlyList<ParticipantProfile>>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    private readonly CancellationTokenSource _pictureStop = new();
    private readonly Task _pictureWorker;
    private readonly Lazy<Task> _pictureShutdown;

    private void QueueProfilePictureWarmups(IReadOnlyList<ParticipantProfile> pictures)
    {
        // Each public response has the full roster. Keep only the newest waiting
        // roster while two downloads at a time finish the current pass.
        if (pictures.Count > 0) _pictureRosters.Writer.TryWrite(pictures);
    }

    private async Task WarmProfilePicturesAsync()
    {
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = 2,
            CancellationToken = _pictureStop.Token
        };
        try
        {
            while (await _pictureRosters.Reader.WaitToReadAsync(options.CancellationToken).ConfigureAwait(false))
            {
                if (!_pictureRosters.Reader.TryRead(out var pictures)) continue;
                await Parallel.ForEachAsync(pictures, options, async (participant, ct) =>
                {
                    try
                    {
                        await WarmGravatarAsync(participant, ct);
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        _logger.LogWarning(ex, "Longevitymaxxing Gravatar profile picture warm-up failed for participant {ParticipantId}", participant.Id);
                    }
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_pictureStop.IsCancellationRequested) { }
    }

    public void Dispose() => _pictureShutdown.Value.GetAwaiter().GetResult();

    public ValueTask DisposeAsync() => new(_pictureShutdown.Value);

    private async Task StopProfilePicturesAsync()
    {
        _pictureRosters.Writer.TryComplete();
        await _pictureStop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _pictureWorker.ConfigureAwait(false);
        }
        finally
        {
            _pictureStop.Dispose();
        }
    }

    private bool HasCachedProfilePicture(ParticipantProfile participant)
        => File.Exists(GetProfilePicturePath(participant.Id)) ||
           File.Exists(GetGravatarProfilePicturePath(participant.Id));

    private bool HasFreshGravatarMissingMarker(ParticipantProfile participant)
    {
        var missingPath = GetGravatarMissingMarkerPath(participant.Id);
        return File.Exists(missingPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(missingPath) < GravatarMissingCacheDuration;
    }

    private string GetGravatarProfilePicturePath(string participantId)
        => Path.Combine(_environment.WebRootPath, "generated", "longevitymaxxing", "profile-pictures", $"{participantId}.gravatar.webp");

    private string GetGravatarMissingMarkerPath(string participantId)
        => Path.Combine(_environment.WebRootPath, "generated", "longevitymaxxing", "profile-pictures", $"{participantId}.gravatar.{GravatarMissingCacheVersion}.missing");

    private async Task WarmGravatarAsync(ParticipantProfile participant, CancellationToken ct)
    {
        // An upload may have arrived while this participant waited for a download slot.
        if (HasCachedProfilePicture(participant) || HasFreshGravatarMissingMarker(participant)) return;

        var hash = GetGravatarHash(participant.Id);
        if (hash is null) return;

        var missingPath = GetGravatarMissingMarkerPath(participant.Id);
        Image? avatar;
        try
        {
            using var client = _httpClientFactory.CreateClient(nameof(LongevitymaxxingChallengeService));
            avatar = await FetchGravatarAsync(client, hash, participant.DisplayName, ct);
            if (avatar is null)
            {
                WriteGravatarMissingMarker(missingPath);
                return;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Invalid image bytes are a failed lookup too. Do not fetch the same
            // unreadable image again on every leaderboard request.
            _logger.LogWarning("Gravatar lookup failed for participant {ParticipantId}. ExceptionType={ExceptionType}",
                participant.Id, ex.GetType().Name);
            WriteGravatarMissingMarker(missingPath);
            return;
        }

        using (avatar)
        {
            ct.ThrowIfCancellationRequested();
            if (HasCachedProfilePicture(participant)) return;
            var path = GetGravatarProfilePicturePath(participant.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            avatar.Mutate(ctx => ctx
                .AutoOrient()
                .Resize(new ResizeOptions
                {
                    Size = new Size(ProfilePictureSize, ProfilePictureSize),
                    Mode = ResizeMode.Crop,
                    Position = AnchorPositionMode.Center
                }));
            avatar.Metadata.ExifProfile = null;
            await GeneratedImage.SaveWebpAsync(path, avatar, 86, ct);
            TryDeleteFile(missingPath);
        }
    }

    // Resolve the hash only for a confirmed participant without a cached picture.
    // No email address leaves this lookup or sits in the worker queue.
    private string? GetGravatarHash(string participantId)
        => _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Email FROM LongevitymaxxingParticipants WHERE Id = @id AND ConfirmedAtUtc IS NOT NULL;";
            cmd.Parameters.AddWithValue("@id", participantId);
            return cmd.ExecuteScalar() is string email ? HashGravatarEmail(email) : null;
        });

    private static async Task<Image?> FetchGravatarAsync(HttpClient client, string hash, string displayName, CancellationToken ct)
    {
        var byEmail = await FetchGravatarImageAsync(client,
            $"https://www.gravatar.com/avatar/{hash}?s={ProfilePictureSize}&r=pg&d=404", ct);
        if (byEmail is not null) return byEmail;

        var slug = NormalizeGravatarProfileSlug(displayName);
        if (slug is null) return null;

        var profileUrl = $"https://gravatar.com/{Uri.EscapeDataString(slug)}.json";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        using var response = await GetGravatarAsync(client, profileUrl, "application/json", deadline.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(1024 * 1024, deadline.Token);
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
        using var profile = await JsonDocument.ParseAsync(stream, cancellationToken: deadline.Token);
        var url = GetGravatarProfileAvatarUrl(profile.RootElement);
        if (string.IsNullOrWhiteSpace(url)) return null;

        return await FetchGravatarImageAsync(client, BuildSizedGravatarAvatarUrl(url), ct);
    }

    private static async Task<Image?> FetchGravatarImageAsync(HttpClient client, string url, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        using var response = await GetGravatarAsync(client, url, "image/*", deadline.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
            return null;

        await response.Content.LoadIntoBufferAsync(MaxProfilePictureUploadBytes, deadline.Token);
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
        return await ImageInput.LoadAsync(stream, deadline.Token);
    }

    private static async Task<HttpResponseMessage> GetGravatarAsync(HttpClient client, string url, string accept,
        CancellationToken ct)
    {
        // Both the profile thumbnail and each redirect come from a remote response.
        var address = new Uri(url, UriKind.Absolute);
        for (var redirects = 0; redirects <= 3; redirects++)
        {
            var host = address.IdnHost;
            if (address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || address.UserInfo.Length != 0
                || !(host.Equals("gravatar.com", StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith(".gravatar.com", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Unexpected Gravatar address.");

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd(GravatarUserAgent);
            request.Headers.Accept.ParseAdd(accept);
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                return response;

            using (response)
            {
                if (response.Headers.Location is not { } location)
                    throw new InvalidDataException("Missing Gravatar redirect address.");
                address = new Uri(address, location);
            }
        }

        throw new InvalidDataException("Too many Gravatar redirects.");
    }

    private static string BuildSizedGravatarAvatarUrl(string url)
    {
        if (url.Contains("?", StringComparison.Ordinal))
            return url;

        return $"{url}?s={ProfilePictureSize}&r=pg";
    }

    private static string HashGravatarEmail(string email)
    {
        var normalized = (email ?? "").Trim().ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string? NormalizeGravatarProfileSlug(string displayName)
    {
        var slug = (displayName ?? "").Trim();
        if (slug.Length is < 2 or > 80)
            return null;

        return slug.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.'))
            ? null
            : slug;
    }

    private static string? GetGravatarProfileAvatarUrl(JsonElement root)
    {
        if (!root.TryGetProperty("entry", out var entries) ||
            entries.ValueKind != JsonValueKind.Array ||
            entries.GetArrayLength() == 0)
        {
            return null;
        }

        var entry = entries[0];
        return entry.TryGetProperty("thumbnailUrl", out var thumbnail) && thumbnail.ValueKind == JsonValueKind.String
            ? thumbnail.GetString()
            : null;
    }

    private static void WriteGravatarMissingMarker(string missingPath)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(missingPath)!);
            File.WriteAllText(missingPath, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        }
        catch
        {
        }
    }
}
