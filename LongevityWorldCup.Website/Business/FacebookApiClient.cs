using System.Net;
using System.Text.Json;

namespace LongevityWorldCup.Website.Business;

public class FacebookApiClient
{
    private const string GraphApiBaseUrl = "https://graph.facebook.com/v23.0";
    private const string TokenUrl = "https://graph.facebook.com/v23.0/oauth/access_token";
    internal const int MaxTextLength = 63206;

    private readonly HttpClient _http;
    private readonly Config _config;
    private readonly ILogger<FacebookApiClient> _log;
    private readonly object _tokenLock = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private string? _pageId;
    private string? _pageAccessToken;
    private string? _userAccessToken;

    public FacebookApiClient(HttpClient http, Config config, ILogger<FacebookApiClient> log)
    {
        _http = http;
        _config = config;
        _log = log;
        _pageId = config.FacebookPageId;
        _pageAccessToken = config.FacebookPageAccessToken;
        _userAccessToken = config.FacebookUserAccessToken;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(GetPageId()) &&
        !string.IsNullOrWhiteSpace(GetPageAccessToken());

    public async Task SendAsync(string text)
    {
        _ = await SendPostAsync(text);
    }

    public async Task<bool> TrySendAsync(string text)
    {
        return !string.IsNullOrWhiteSpace(await SendPostAsync(text));
    }

    public async Task<string?> SendPostAsync(string text)
    {
        text ??= "";
        if (string.IsNullOrWhiteSpace(text))
        {
            _log.LogWarning("Facebook send skipped because text was empty.");
            return null;
        }

        if (text.Length > MaxTextLength)
        {
            _log.LogWarning("Facebook send skipped because text length {Length} exceeds limit {Limit}.", text.Length, MaxTextLength);
            return null;
        }

        var pageId = GetPageId();
        var accessToken = GetPageAccessToken();

        if (string.IsNullOrWhiteSpace(pageId) || string.IsNullOrWhiteSpace(accessToken))
        {
            _log.LogInformation("Facebook credentials not configured. Would have posted: {Content}", text);
            return null;
        }

        return await PublishAsync(pageId, accessToken, text, imageUrl: null);
    }

    public async Task<string?> SendPhotoPostAsync(string text, string imageUrl)
    {
        text ??= "";
        imageUrl = imageUrl?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            _log.LogWarning("Facebook image send skipped because image URL was empty.");
            return null;
        }

        var pageId = GetPageId();
        var accessToken = GetPageAccessToken();
        if (string.IsNullOrWhiteSpace(pageId) || string.IsNullOrWhiteSpace(accessToken))
        {
            _log.LogInformation("Facebook credentials not configured. Would have posted image {ImageUrl} with content: {Content}", imageUrl, text);
            return null;
        }

        return await PublishAsync(pageId, accessToken, text, imageUrl);
    }

    private async Task<string?> PublishAsync(string pageId, string accessToken, string text, string? imageUrl)
    {
        var resource = imageUrl is null ? "feed" : "photos";
        const int maxAttempts = 2;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var fields = new Dictionary<string, string> { ["message"] = text, ["access_token"] = accessToken };
            if (imageUrl is not null)
                fields["url"] = imageUrl;

            var endpoint = $"{GraphApiBaseUrl}/{Uri.EscapeDataString(pageId)}/{resource}";
            using var form = new FormUrlEncodedContent(fields);
            using var response = await _http.PostAsync(endpoint, form);
            var json = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                _log.LogError("Facebook {Resource} publish failed: {StatusCode}", resource, response.StatusCode);
                if (attempt == maxAttempts || !ShouldRefreshToken(response.StatusCode, json)
                    || !await TryRefreshPageAccessTokenAsync()) return null;

                var refreshedPage = GetPageId();
                var refreshedToken = GetPageAccessToken();
                if (string.IsNullOrWhiteSpace(refreshedPage) || string.IsNullOrWhiteSpace(refreshedToken)) return null;
                pageId = refreshedPage;
                accessToken = refreshedToken;
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (imageUrl is not null && doc.RootElement.TryGetProperty("post_id", out var postId))
                    return postId.GetString();
                if (doc.RootElement.TryGetProperty("id", out var id)) return id.GetString();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                _log.LogError("Facebook {Resource} publish response parse failed ({ErrorType}).", resource, ex.GetType().Name);
                return null;
            }

            _log.LogWarning("Facebook {Resource} publish returned no id.", resource);
            return null;
        }
        return null;
    }

    private string? GetPageId()
    {
        lock (_tokenLock)
        {
            if (!string.IsNullOrWhiteSpace(_pageId))
                return _pageId;
            _pageId = _config.FacebookPageId;
            return _pageId;
        }
    }

    private string? GetPageAccessToken()
    {
        lock (_tokenLock)
        {
            if (!string.IsNullOrWhiteSpace(_pageAccessToken))
                return _pageAccessToken;
            _pageAccessToken = _config.FacebookPageAccessToken;
            return _pageAccessToken;
        }
    }

    private string? GetUserAccessToken()
    {
        lock (_tokenLock)
        {
            if (!string.IsNullOrWhiteSpace(_userAccessToken))
                return _userAccessToken;
            _userAccessToken = _config.FacebookUserAccessToken;
            return _userAccessToken;
        }
    }

    private async Task<bool> TryRefreshPageAccessTokenAsync()
    {
        await _refreshLock.WaitAsync();
        try
        {
            var appId = _config.FacebookAppId;
            var appSecret = _config.FacebookAppSecret;
            var pageId = GetPageId();
            var userToken = GetUserAccessToken();

            if (string.IsNullOrWhiteSpace(appId) ||
                string.IsNullOrWhiteSpace(appSecret) ||
                string.IsNullOrWhiteSpace(pageId) ||
                string.IsNullOrWhiteSpace(userToken))
            {
                _log.LogWarning("Facebook token refresh skipped because app credentials, page id, or user token are missing.");
                return false;
            }

            var refreshUrl = TokenUrl + "?" + string.Join("&", new Dictionary<string, string>
            {
                ["grant_type"] = "fb_exchange_token",
                ["client_id"] = appId,
                ["client_secret"] = appSecret,
                ["fb_exchange_token"] = userToken
            }.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

            using var tokenRes = await _http.GetAsync(refreshUrl);
            var tokenJson = await tokenRes.Content.ReadAsStringAsync();
            if (!tokenRes.IsSuccessStatusCode)
            {
                _log.LogError("Facebook long-lived token refresh failed: {StatusCode}", tokenRes.StatusCode);
                return false;
            }

            string? refreshedUserToken = null;
            try
            {
                using var doc = JsonDocument.Parse(tokenJson);
                refreshedUserToken = doc.RootElement.TryGetProperty("access_token", out var accessEl)
                    ? accessEl.GetString()
                    : null;
            }
            catch (Exception ex)
            {
                _log.LogError("Facebook long-lived token refresh parse failed ({ErrorType}).", ex.GetType().Name);
                return false;
            }

            if (string.IsNullOrWhiteSpace(refreshedUserToken))
            {
                _log.LogError("Facebook long-lived token refresh returned no access token.");
                return false;
            }

            var pagesUrl = $"{GraphApiBaseUrl}/me/accounts?fields=id,name,access_token&access_token={Uri.EscapeDataString(refreshedUserToken)}";
            using var pagesRes = await _http.GetAsync(pagesUrl);
            var pagesJson = await pagesRes.Content.ReadAsStringAsync();
            if (!pagesRes.IsSuccessStatusCode)
            {
                _log.LogError("Facebook page token refresh failed: {StatusCode}", pagesRes.StatusCode);
                return false;
            }

            string? refreshedPageToken = null;
            try
            {
                using var doc = JsonDocument.Parse(pagesJson);
                if (doc.RootElement.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in dataEl.EnumerateArray())
                    {
                        var itemPageId = item.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        if (!string.Equals(itemPageId, pageId, StringComparison.OrdinalIgnoreCase))
                            continue;
                        refreshedPageToken = item.TryGetProperty("access_token", out var tokenEl) ? tokenEl.GetString() : null;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                _log.LogError("Facebook page token refresh parse failed ({ErrorType}).", ex.GetType().Name);
                return false;
            }

            if (string.IsNullOrWhiteSpace(refreshedPageToken))
            {
                _log.LogError("Facebook page token refresh did not return an access token for page {PageId}.", pageId);
                return false;
            }

            lock (_tokenLock)
            {
                _userAccessToken = refreshedUserToken;
                _pageAccessToken = refreshedPageToken;
                _config.FacebookUserAccessToken = refreshedUserToken;
                _config.FacebookPageAccessToken = refreshedPageToken;
            }

            try
            {
                await _config.SaveFacebookTokensAsync();
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Failed to save refreshed Facebook tokens to config.");
            }

            _log.LogInformation("Facebook tokens refreshed successfully.");
            return true;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static bool ShouldRefreshToken(HttpStatusCode statusCode, string? responseBody)
    {
        if (statusCode == HttpStatusCode.Unauthorized)
            return true;

        if (string.IsNullOrWhiteSpace(responseBody))
            return false;

        return responseBody.Contains("Invalid OAuth access token", StringComparison.OrdinalIgnoreCase) ||
               responseBody.Contains("Error validating access token", StringComparison.OrdinalIgnoreCase) ||
               responseBody.Contains("Session has expired", StringComparison.OrdinalIgnoreCase) ||
               responseBody.Contains("OAuthException", StringComparison.OrdinalIgnoreCase);
    }
}
