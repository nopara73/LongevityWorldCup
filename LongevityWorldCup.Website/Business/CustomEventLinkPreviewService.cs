using System.Text.Json;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed record CustomEventLinkPreview(
    string Url,
    string Domain,
    string Title,
    string Description,
    string Image);

public sealed class CustomEventLinkPreviewService(
    IHttpClientFactory httpClientFactory,
    ILogger<CustomEventLinkPreviewService> log,
    YouTubePreviewService youtube,
    AssetVersionProvider? versions = null)
{
    private const int MaxMetadataBytes = 256 * 1024;
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(6);

    public async Task<CustomEventLinkPreview?> FetchAsync(string url, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var trimmed = url?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 2048 ||
            !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0)
            return null;

        var normalizedUrl = uri.ToString();
        var videoId = YouTubePreviewService.TryGetVideoId(normalizedUrl);
        var metadata = videoId is not null && await youtube.FetchAsync(videoId, ct) is { } video
            ? new Metadata("YouTube", video.Title, video.AuthorName, video.ThumbnailUrl)
            : await TryFetchMicrolinkAsync(uri, ct);

        // The selected artwork belongs to the destination, regardless of the metadata provider.
        var artwork = CustomEventArtwork.ForUrl(normalizedUrl);
        if (metadata is null && artwork is null)
            return null;

        var domain = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return new CustomEventLinkPreview(
            normalizedUrl,
            metadata?.Publisher ?? (artwork is not null && domain == "longevityworldcup.com" ? "Longevity World Cup" : domain),
            metadata?.Title ?? artwork?.PreviewTitle ?? domain,
            metadata?.Description ?? artwork?.PreviewDescription ?? "",
            artwork?.PublicUrl(versions) ?? metadata?.Image ?? "");
    }

    private async Task<Metadata?> TryFetchMicrolinkAsync(Uri uri, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(MetadataTimeout);
        try
        {
            var endpoint = $"https://api.microlink.io/?url={Uri.EscapeDataString(uri.ToString())}&audio=false&video=false&screenshot=false&force=true";
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Accept.ParseAdd("application/json");

            using var response = await httpClientFactory.CreateClient()
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode)
            {
                log.LogDebug("Microlink preview fetch failed for {Host}: {StatusCode}", uri.Host, response.StatusCode);
                return null;
            }

            await response.Content.LoadIntoBufferAsync(MaxMetadataBytes, deadline.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: deadline.Token);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return null;

            return new Metadata(
                ReadText(data, "publisher") ?? ReadText(data, "author"),
                ReadText(data, "title"),
                ReadText(data, "description"),
                ReadText(data, "image", "url") ?? ReadText(data, "logo", "url"));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException or JsonException)
        {
            log.LogDebug(ex, "Microlink preview fetch failed for {Host}", uri.Host);
            return null;
        }
    }

    private static string? ReadText(JsonElement element, params string[] path)
    {
        foreach (var part in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(part, out element))
                return null;
        }

        var text = element.ValueKind == JsonValueKind.String ? element.GetString()?.Trim() : null;
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private sealed record Metadata(string? Publisher, string? Title, string? Description, string? Image);
}
