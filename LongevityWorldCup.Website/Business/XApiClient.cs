using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace LongevityWorldCup.Website.Business;

public class XApiClient
{
    private const string TweetsEndpoint = "https://api.twitter.com/2/tweets";
    private const string MediaUploadEndpoint = "https://upload.twitter.com/1.1/media/upload.json";
    private const string TokenEndpoint = "https://api.twitter.com/2/oauth2/token";
    private readonly HttpClient _http;
    private readonly Config _config;
    private readonly ILogger<XApiClient> _log;
    private readonly IWebHostEnvironment _env;
    private readonly XDevPreviewService _preview;

    public sealed record XApiFailure(
        bool Retryable,
        HttpStatusCode? StatusCode,
        string? Summary,
        string? RateLimitRemaining,
        string? RateLimitReset);

    public sealed record XMediaUploadResult(
        string? MediaId,
        XApiFailure? Failure);

    public XApiClient(HttpClient http, Config config, IWebHostEnvironment env, ILogger<XApiClient> log, XDevPreviewService preview)
    {
        _http = http;
        _config = config;
        _env = env;
        _log = log;
        _preview = preview;
    }

    public bool IsConfigured => _env.IsDevelopment() || GetOAuth1Credentials() is not null || !string.IsNullOrWhiteSpace(GetAccessToken());

    public async Task SendAsync(string text, IReadOnlyList<string>? mediaIds = null)
    {
        await SendTweetAsync(text, mediaIds, null, true);
    }

    public async Task<string?> UploadMediaAsync(Stream content, string contentType)
    {
        var result = await UploadMediaDetailedAsync(content, contentType);
        return result.MediaId;
    }

    public async Task<XMediaUploadResult> UploadMediaDetailedAsync(Stream content, string contentType)
    {
        if (_env.IsDevelopment())
        {
            var mediaId = await _preview.UploadMediaPreviewAsync(content, contentType);
            return new XMediaUploadResult(mediaId, null);
        }

        var oauth1 = GetOAuth1Credentials();
        if (oauth1 is null)
        {
            _log.LogError(
                "X media upload cannot start because OAuth 1.0a media credentials are missing. HasConsumerKey={HasConsumerKey} HasConsumerSecret={HasConsumerSecret} HasUserAccessToken={HasUserAccessToken} HasUserAccessTokenSecret={HasUserAccessTokenSecret}",
                !string.IsNullOrWhiteSpace(_config.XConsumerKey),
                !string.IsNullOrWhiteSpace(_config.XConsumerSecret),
                !string.IsNullOrWhiteSpace(_config.XUserAccessToken),
                !string.IsNullOrWhiteSpace(_config.XUserAccessTokenSecret));
            return new XMediaUploadResult(null, new XApiFailure(false, null, "Missing OAuth 1.0a media credentials", null, null));
        }

        using var form = new MultipartFormDataContent();
        var streamContent = new StreamContent(content);
        streamContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        form.Add(streamContent, "media", "media");

        _log.LogInformation(
            "X media upload started with contentType {ContentType}. AuthMode=OAuth1 user context. HasRefreshToken={HasRefreshToken}",
            contentType,
            !string.IsNullOrWhiteSpace(_config.XRefreshToken));

        using var req = new HttpRequestMessage(HttpMethod.Post, MediaUploadEndpoint);
        req.Headers.TryAddWithoutValidation("Authorization", BuildOAuth1AuthorizationHeader(
            HttpMethod.Post,
            MediaUploadEndpoint,
            oauth1.Value.ConsumerKey,
            oauth1.Value.ConsumerSecret,
            oauth1.Value.AccessToken,
            oauth1.Value.AccessTokenSecret));
        req.Content = form;

        using var res = await _http.SendAsync(req);
        var json = await res.Content.ReadAsStringAsync();

        if (!res.IsSuccessStatusCode)
        {
            var failure = BuildFailure(res, json);
            _log.LogError(
                "X media upload failed. StatusCode={StatusCode} Retryable={Retryable} Summary={Summary} RateLimitRemaining={RateLimitRemaining} RateLimitReset={RateLimitReset}",
                failure.StatusCode,
                failure.Retryable,
                failure.Summary,
                failure.RateLimitRemaining,
                failure.RateLimitReset);
            return new XMediaUploadResult(null, failure);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("media_id_string", out var idEl))
            {
                var mediaId = idEl.GetString();
                _log.LogInformation("X media upload succeeded with mediaId {MediaId}", mediaId);
                return new XMediaUploadResult(mediaId, null);
            }
            if (root.TryGetProperty("media_id", out var idElNum))
            {
                var mediaId = idElNum.GetRawText();
                _log.LogInformation("X media upload succeeded with mediaId {MediaId}", mediaId);
                return new XMediaUploadResult(mediaId, null);
            }
        }
        catch (Exception ex)
        {
            _log.LogError("X media upload response parse failed ({ErrorType}).", ex.GetType().Name);
        }

        return new XMediaUploadResult(null, new XApiFailure(false, res.StatusCode, "X media upload succeeded but no media id was returned", null, null));
    }

    public async Task<string?> SendTweetAsync(string text, IReadOnlyList<string>? mediaIds = null, string? inReplyToTweetId = null, bool openPreviewInBrowser = true)
    {
        if (_env.IsDevelopment())
            return await _preview.WriteTweetPreviewAsync(text, mediaIds, inReplyToTweetId, openPreviewInBrowser);

        // Use the same authorized user context for uploads and posts. It does not
        // depend on the separate, expiring OAuth 2.0 token pair.
        var oauth1 = GetOAuth1Credentials();
        var token = GetAccessToken();
        if (oauth1 is null && string.IsNullOrWhiteSpace(token))
        {
            if (mediaIds is { Count: > 0 })
                _log.LogInformation("X credentials not configured. Would have posted: {Content} with mediaIds: {MediaIds}", text, string.Join(", ", mediaIds));
            else
                _log.LogInformation("X credentials not configured. Would have posted: {Content}", text);
            return null;
        }

        object payloadObj;
        if (mediaIds is { Count: > 0 } && !string.IsNullOrWhiteSpace(inReplyToTweetId))
            payloadObj = new { text, media = new { media_ids = mediaIds }, reply = new { in_reply_to_tweet_id = inReplyToTweetId } };
        else if (mediaIds is { Count: > 0 })
            payloadObj = new { text, media = new { media_ids = mediaIds } };
        else if (!string.IsNullOrWhiteSpace(inReplyToTweetId))
            payloadObj = new { text, reply = new { in_reply_to_tweet_id = inReplyToTweetId } };
        else
            payloadObj = new { text };

        var payload = JsonSerializer.Serialize(payloadObj);
        const int maxAttempts = 3;
        const int delayMs = 1000;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, TweetsEndpoint);
            if (oauth1 is { } credentials)
            {
                req.Headers.TryAddWithoutValidation("Authorization", BuildOAuth1AuthorizationHeader(
                    HttpMethod.Post,
                    TweetsEndpoint,
                    credentials.ConsumerKey,
                    credentials.ConsumerSecret,
                    credentials.AccessToken,
                    credentials.AccessTokenSecret));
            }
            else
            {
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            }
            req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var res = await _http.SendAsync(req);
            var json = await res.Content.ReadAsStringAsync();

            if (res.IsSuccessStatusCode)
            {
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("data", out var data) && data.TryGetProperty("id", out var idEl))
                        return idEl.GetString();
                }
                catch (Exception ex)
                {
                    _log.LogWarning("X send succeeded but response parse failed ({ErrorType}).", ex.GetType().Name);
                }
                return null;
            }

            if (oauth1 is null && res.StatusCode == HttpStatusCode.Unauthorized)
            {
                var refreshed = await TryRefreshTokenAsync(token);
                if (refreshed)
                {
                    token = GetAccessToken();
                    if (!string.IsNullOrWhiteSpace(token))
                        continue;
                }
            }

            var retryable = (int)res.StatusCode >= 500 || res.StatusCode == HttpStatusCode.TooManyRequests;
            if (attempt < maxAttempts && retryable)
            {
                var failure = BuildFailure(res, json);
                _log.LogWarning(
                    "X API error while sending tweet. StatusCode={StatusCode} Retryable={Retryable} Summary={Summary} RateLimitRemaining={RateLimitRemaining} RateLimitReset={RateLimitReset}. Retrying in {Delay}ms (attempt {Attempt}).",
                    failure.StatusCode,
                    failure.Retryable,
                    failure.Summary,
                    failure.RateLimitRemaining,
                    failure.RateLimitReset,
                    delayMs,
                    attempt);
                await Task.Delay(delayMs);
                continue;
            }

            if (!retryable)
            {
                var failure = BuildFailure(res, json);
                _log.LogError(
                    "X tweet send failed with non-retryable response. StatusCode={StatusCode} Summary={Summary} RateLimitRemaining={RateLimitRemaining} RateLimitReset={RateLimitReset}",
                    failure.StatusCode,
                    failure.Summary,
                    failure.RateLimitRemaining,
                    failure.RateLimitReset);
            }

            throw new HttpRequestException($"X post returned HTTP {(int)res.StatusCode}.", null, res.StatusCode);
        }

        return null;
    }

    internal bool IsPreview => _env.IsDevelopment();

    internal async Task<XPostMetrics?> ReadMetricsAsync(string id, CancellationToken cancellationToken)
    {
        if (IsPreview || !ulong.TryParse(id, out _)) return null;
        var url = $"https://api.x.com/2/tweets/{id}?tweet.fields=public_metrics%2Cnon_public_metrics";
        using var doc = await ReadXAsync(url, cancellationToken);
        if (doc is null || !doc.RootElement.TryGetProperty("data", out var data) || data.GetProperty("id").GetString() != id)
            return null;

        long? Count(string group, string key) =>
            data.TryGetProperty(group, out var metrics) && metrics.TryGetProperty(key, out var field) &&
            field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out var n) ? n : null;
        var impressions = Count("public_metrics", "impression_count") ?? Count("non_public_metrics", "impression_count");
        var clicks = Count("non_public_metrics", "url_link_clicks");
        if (impressions is null && clicks is null) return null;

        var reposts = Count("public_metrics", "retweet_count");
        bool? ownerReposted = reposts == 0 ? false : null;
        if (reposts > 0)
        {
            // Check one page at most. Never infer absence from a partial list
            // and never let this optional lookup discard the post metrics.
            try
            {
                using var list = await ReadXAsync($"https://api.x.com/2/tweets/{id}/retweeted_by?max_results=10", cancellationToken);
                if (list is not null && list.RootElement.TryGetProperty("data", out var users))
                {
                    if (users.EnumerateArray().Any(u => string.Equals(u.GetProperty("username").GetString(),
                        "nopara73", StringComparison.OrdinalIgnoreCase))) ownerReposted = true;
                    else if (users.GetArrayLength() == reposts) ownerReposted = false;
                }
            }
            catch (Exception ex) { _log.LogWarning(ex, "X repost lookup unavailable for {Id}", id); }
        }
        return new(impressions, clicks, Count("non_public_metrics", "user_profile_clicks"),
            Count("public_metrics", "like_count"), Count("public_metrics", "reply_count"), reposts, ownerReposted);
    }

    private async Task<JsonDocument?> ReadXAsync(string url, CancellationToken cancellationToken)
    {
        var oauth = GetOAuth1Credentials();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            var token = GetAccessToken();
            if (oauth is { } credentials)
                req.Headers.TryAddWithoutValidation("Authorization", BuildOAuth1AuthorizationHeader(HttpMethod.Get, url,
                    credentials.ConsumerKey, credentials.ConsumerSecret, credentials.AccessToken, credentials.AccessTokenSecret));
            else if (!string.IsNullOrWhiteSpace(token))
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            else return null;

            using var response = await _http.SendAsync(req, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized && oauth is null && attempt == 0 &&
                await TryRefreshTokenAsync(token)) continue;
            response.EnsureSuccessStatusCode();
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        return null;
    }

    private string? GetAccessToken()
    {
        return _config.XAccessToken;
    }

    private async Task<bool> TryRefreshTokenAsync(string? rejectedAccessToken)
    {
        await _config.XTokenRefreshLock.WaitAsync();
        try
        {
            var currentAccessToken = GetAccessToken();
            if (!string.IsNullOrWhiteSpace(currentAccessToken) &&
                !string.Equals(currentAccessToken, rejectedAccessToken, StringComparison.Ordinal))
            {
                _log.LogInformation("X access token was refreshed by another client.");
                return true;
            }

            var refreshToken = _config.XRefreshToken;
            var clientId = _config.XApiKey;
            var clientSecret = _config.XApiSecret;

            if (string.IsNullOrWhiteSpace(refreshToken) || string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            {
                _log.LogWarning("X refresh token or API credentials not configured. Cannot refresh.");
                return false;
            }

            var body = new List<KeyValuePair<string, string>>
            {
                new("grant_type", "refresh_token"),
                new("refresh_token", refreshToken)
            };
            var bodyStr = string.Join("&", body.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(clientSecret)}"));
            using var req = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint);
            req.Headers.Add("Authorization", $"Basic {basic}");
            req.Content = new StringContent(bodyStr, Encoding.UTF8, "application/x-www-form-urlencoded");

            using var res = await _http.SendAsync(req);
            var json = await res.Content.ReadAsStringAsync();

            if (!res.IsSuccessStatusCode)
            {
                _log.LogError("X token refresh failed: {StatusCode}", res.StatusCode);
                return false;
            }

            string? newAccess = null;
            string? newRefresh = null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("access_token", out var at))
                    newAccess = at.GetString();
                if (root.TryGetProperty("refresh_token", out var rt))
                    newRefresh = rt.GetString();
            }
            catch (JsonException)
            {
                _log.LogError("X token refresh response was not valid JSON.");
                return false;
            }

            if (string.IsNullOrWhiteSpace(newAccess))
            {
                _log.LogError("X token refresh did not return access_token.");
                return false;
            }

            _config.XAccessToken = newAccess;
            if (!string.IsNullOrWhiteSpace(newRefresh))
                _config.XRefreshToken = newRefresh;

            try
            {
                await _config.SaveXTokensAsync();
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Failed to save X tokens to config.");
            }

            _log.LogInformation("X access token refreshed successfully.");
            return true;
        }
        finally
        {
            _config.XTokenRefreshLock.Release();
        }
    }

    private (string ConsumerKey, string ConsumerSecret, string AccessToken, string AccessTokenSecret)? GetOAuth1Credentials()
    {
        var consumerKey = _config.XConsumerKey?.Trim();
        var consumerSecret = _config.XConsumerSecret?.Trim();
        var accessToken = _config.XUserAccessToken?.Trim();
        var accessTokenSecret = _config.XUserAccessTokenSecret?.Trim();

        if (string.IsNullOrWhiteSpace(consumerKey) ||
            string.IsNullOrWhiteSpace(consumerSecret) ||
            string.IsNullOrWhiteSpace(accessToken) ||
            string.IsNullOrWhiteSpace(accessTokenSecret))
            return null;

        return (consumerKey, consumerSecret, accessToken, accessTokenSecret);
    }

    private static string BuildOAuth1AuthorizationHeader(
        HttpMethod method,
        string url,
        string consumerKey,
        string consumerSecret,
        string accessToken,
        string accessTokenSecret,
        IReadOnlyDictionary<string, string>? additionalParameters = null)
    {
        var uri = new Uri(url);
        var oauthParameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["oauth_consumer_key"] = consumerKey,
            ["oauth_nonce"] = Guid.NewGuid().ToString("N"),
            ["oauth_signature_method"] = "HMAC-SHA1",
            ["oauth_timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(),
            ["oauth_token"] = accessToken,
            ["oauth_version"] = "1.0"
        };

        if (additionalParameters is not null)
        {
            foreach (var pair in additionalParameters)
                oauthParameters[pair.Key] = pair.Value;
        }

        var signature = CreateOAuth1Signature(
            method.Method,
            uri,
            oauthParameters,
            consumerSecret,
            accessTokenSecret);
        oauthParameters["oauth_signature"] = signature;

        var headerValue = string.Join(", ",
            oauthParameters
                .Where(kv => kv.Key.StartsWith("oauth_", StringComparison.Ordinal))
                .Select(kv => $"{PercentEncode(kv.Key)}=\"{PercentEncode(kv.Value)}\""));

        return $"OAuth {headerValue}";
    }

    private static string CreateOAuth1Signature(
        string httpMethod,
        Uri uri,
        SortedDictionary<string, string> oauthParameters,
        string consumerSecret,
        string accessTokenSecret)
    {
        var allParameters = new List<KeyValuePair<string, string>>();

        if (!string.IsNullOrWhiteSpace(uri.Query))
        {
            var query = uri.Query.TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries);
            foreach (var pair in query)
            {
                var parts = pair.Split('=', 2);
                var key = Uri.UnescapeDataString(parts[0]);
                var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
                allParameters.Add(new KeyValuePair<string, string>(key, value));
            }
        }

        allParameters.AddRange(oauthParameters.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value)));

        var normalizedParameters = string.Join("&",
            allParameters
                .OrderBy(kv => PercentEncode(kv.Key), StringComparer.Ordinal)
                .ThenBy(kv => PercentEncode(kv.Value), StringComparer.Ordinal)
                .Select(kv => $"{PercentEncode(kv.Key)}={PercentEncode(kv.Value)}"));

        var normalizedUrl = $"{uri.Scheme}://{uri.Host}{(uri.IsDefaultPort ? "" : ":" + uri.Port)}{uri.AbsolutePath}";
        var signatureBaseString =
            $"{httpMethod.ToUpperInvariant()}&{PercentEncode(normalizedUrl)}&{PercentEncode(normalizedParameters)}";

        var signingKey = $"{PercentEncode(consumerSecret)}&{PercentEncode(accessTokenSecret)}";
        using var hmac = new HMACSHA1(Encoding.ASCII.GetBytes(signingKey));
        var hash = hmac.ComputeHash(Encoding.ASCII.GetBytes(signatureBaseString));
        return Convert.ToBase64String(hash);
    }

    private static string PercentEncode(string value)
    {
        return Uri.EscapeDataString(value ?? string.Empty)
            .Replace("+", "%20", StringComparison.Ordinal)
            .Replace("*", "%2A", StringComparison.Ordinal)
            .Replace("%7E", "~", StringComparison.Ordinal);
    }

    // The failure travels through logs and dispatch exceptions. Keep diagnostic
    // codes and numeric rate limits, never provider-supplied text or credentials.
    private static XApiFailure BuildFailure(HttpResponseMessage response, string json)
    {
        var status = response.StatusCode;
        return new XApiFailure(
            Retryable: (int)status >= 500 || status == HttpStatusCode.TooManyRequests,
            StatusCode: status,
            Summary: ReadErrorCode(json),
            RateLimitRemaining: ReadLimit("x-rate-limit-remaining"),
            RateLimitReset: ReadLimit("x-rate-limit-reset"));

        string? ReadLimit(string name)
        {
            if (!response.Headers.TryGetValues(name, out var values)) return null;
            var value = values.FirstOrDefault();
            return value is { Length: > 0 and <= 20 } && value.All(char.IsAsciiDigit) ? value : null;
        }
    }

    private static string? ReadErrorCode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("errors", out var errors)
                || errors.ValueKind != JsonValueKind.Array) return null;
            foreach (var error in errors.EnumerateArray())
                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("code", out var code)
                    && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var number))
                    return $"X error {number}";
        }
        catch (JsonException) { }
        return null;
    }
}
