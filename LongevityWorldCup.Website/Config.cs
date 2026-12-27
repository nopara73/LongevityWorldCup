using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website
{
    public class Config
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
        private static readonly SemaphoreSlim SaveGate = new(1, 1);
        private const string DefaultConfigFilePath = "config.json";
        private const string RuntimeConfigFileName = "runtime-config.json";
        private string? _configFilePath;
        private string? _runtimeConfigFilePath;
        private readonly SemaphoreSlim _xTokenRefreshLock = new(1, 1);

        internal SemaphoreSlim XTokenRefreshLock => _xTokenRefreshLock;

        public string? EmailFrom { get; set; }
        public string? EmailTo { get; set; }
        public string? SmtpServer { get; set; }
        public int SmtpPort { get; set; }
        public string? SmtpUser { get; set; }
        public string? SmtpPassword { get; set; }

        private string ConfigFilePath => _configFilePath ?? DefaultConfigFilePath;
        private string RuntimeConfigFilePath => _runtimeConfigFilePath ?? GetDefaultRuntimeConfigFilePath();

        public string? SlackWebhookUrl { get; set; }
        public string? SlackErrorWebhookUrl { get; set; }
        public string? BTCPayBaseUrl { get; set; }
        public string? BTCPayStoreId { get; set; }
        public string? BTCPayGreenfieldApiKey { get; set; }
        public string? DiscountSignupReportEmailTo { get; set; }

        public string? XApiKey { get; set; }
        public string? XApiSecret { get; set; }
        public string? XAccessToken { get; set; }
        public string? XRefreshToken { get; set; }
        public string? XConsumerKey { get; set; }
        public string? XConsumerSecret { get; set; }
        public string? XUserAccessToken { get; set; }
        public string? XUserAccessTokenSecret { get; set; }

        public string? ThreadsAppId { get; set; }
        public string? ThreadsAppSecret { get; set; }
        public string? ThreadsAccessToken { get; set; }
        public string? ThreadsAccessTokenExpiresAtUtc { get; set; }
        public string? ThreadsAccessTokenLastRefreshAttemptAtUtc { get; set; }
        public string? FacebookAppId { get; set; }
        public string? FacebookAppSecret { get; set; }
        public string? FacebookPageId { get; set; }
        public string? FacebookUserAccessToken { get; set; }
        public string? FacebookPageAccessToken { get; set; }
        public string? InstagramAccountId { get; set; }
        public string? InstagramAccessToken { get; set; }
        public string? InstagramAccessTokenExpiresAtUtc { get; set; }
        public string? InstagramAccessTokenLastRefreshAttemptAtUtc { get; set; }
        public string BlueskyServiceUrl { get; set; } = "https://bsky.social";
        public string? BlueskyIdentifier { get; set; }
        public string? BlueskyAppPassword { get; set; }
        public string? WebPushVapidSubject { get; set; }
        public string? WebPushVapidPublicKey { get; set; }
        public string? WebPushVapidPrivateKey { get; set; }
        public string MastodonServerUrl { get; set; } = "https://mastodon.social";
        public string? MastodonAccountId { get; set; }
        public string? MastodonAccessToken { get; set; }
        public string? NostrPrivateKeyHex { get; set; }
        public string? NostrPublicKeyHex { get; set; }
        public string[] NostrRelayUrls { get; set; } = ["wss://relay.damus.io", "wss://relay.primal.net", "wss://nostr.mom"];
        public bool RedditEnabled { get; set; }
        // Confirmed Reddit bans can be added as bare domains or exact HTTP(S) URLs.
        public string[] RedditBlockedLinks { get; set; } = [];
        public bool RedditUseIfttt { get; set; }
        public string? RedditIftttWebhookKey { get; set; }
        public string? RedditIftttReceiptSecretHash { get; set; }
        internal bool RedditDispatchEnabled => RedditEnabled && RedditUseIfttt && RedditIftttPost.IsConfigured(this);
        internal TelegramCredentials? Telegram { get; set; }
        public string? CustomEventDesignerSecretHash { get; set; }
        public LongevitymaxxingChallengeConfig? LongevitymaxxingChallenge { get; set; }

        internal string GetSmtpPassword()
        {
            var password = Environment.GetEnvironmentVariable("LWC_SMTP_PASSWORD");
            if (string.IsNullOrWhiteSpace(password))
                password = SmtpPassword;

            return !string.IsNullOrWhiteSpace(password)
                ? password.Trim()
                : throw new InvalidOperationException("SmtpPassword or LWC_SMTP_PASSWORD must be configured.");
        }

        // Load configuration from the file
        public static async Task<Config> LoadAsync()
        {
            var config = await LoadAsync(DefaultConfigFilePath, GetDefaultRuntimeConfigFilePath());
            config.Telegram = await TelegramCredentials.LoadAsync();
            return config;
        }

        internal static async Task<Config> LoadAsync(string configFilePath, string runtimeConfigFilePath)
        {
            var settings = await ReadSettingsAsync(configFilePath, runtimeConfigFilePath);
            var config = settings.Deserialize<Config>() ?? throw new InvalidDataException("Configuration file content is invalid.");
            config._configFilePath = configFilePath;
            config._runtimeConfigFilePath = runtimeConfigFilePath;
            return config;
        }

        public Task SaveAsync() => SaveAsync(null);

        internal Task SaveXTokensAsync() => SaveAsync(new { XAccessToken, XRefreshToken });

        internal Task SaveFacebookTokensAsync() => SaveAsync(new { FacebookUserAccessToken, FacebookPageAccessToken });

        internal Task SaveThreadsTokensAsync() => SaveAsync(new
        {
            ThreadsAccessToken,
            ThreadsAccessTokenExpiresAtUtc,
            ThreadsAccessTokenLastRefreshAttemptAtUtc
        });

        internal Task SaveInstagramTokensAsync() => SaveAsync(new
        {
            InstagramAccessToken,
            InstagramAccessTokenExpiresAtUtc,
            InstagramAccessTokenLastRefreshAttemptAtUtc
        });

        private async Task SaveAsync(object? updates)
        {
            // Refresh jobs can run together and may hold different snapshots. Merge only the
            // issuing provider's fields into the latest file, including settings unknown to us.
            await SaveGate.WaitAsync();
            try
            {
                var settings = updates is not null && File.Exists(ConfigFilePath)
                    ? await ReadSettingsAsync(ConfigFilePath, RuntimeConfigFilePath)
                    : JsonSerializer.SerializeToNode(this)!.AsObject();
                if (updates is not null)
                    Apply(settings, updates, ignoreNull: false);

                try
                {
                    await WriteSettingsAsync(ConfigFilePath, settings);
                }
                catch (UnauthorizedAccessException)
                {
                    // The writable sidecar may contain only the explicitly listed token fields.
                    var runtime = settings.Deserialize<RuntimeConfig>()!;
                    var path = RuntimeConfigFilePath;
                    PrivateFiles.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                    await WriteSettingsAsync(path, runtime);
                }
            }
            finally
            {
                SaveGate.Release();
            }
        }

        internal Config UseFilePathsForTesting(string configFilePath, string runtimeConfigFilePath)
        {
            _configFilePath = configFilePath;
            _runtimeConfigFilePath = runtimeConfigFilePath;
            return this;
        }

        private static async Task<JsonObject> ReadSettingsAsync(string primaryPath, string runtimePath)
        {
            if (!File.Exists(primaryPath))
                throw new FileNotFoundException("Configuration file not found.");

            var settings = JsonSerializer.Deserialize<JsonObject>(await ReadFileAsync(primaryPath))
                ?? throw new InvalidDataException("Configuration file content is invalid.");
            if (!File.Exists(runtimePath) || File.GetLastWriteTimeUtc(runtimePath) < File.GetLastWriteTimeUtc(primaryPath))
                return settings;

            try
            {
                var runtime = JsonSerializer.Deserialize<RuntimeConfig>(await ReadFileAsync(runtimePath));
                if (runtime is not null)
                    Apply(settings, runtime, ignoreNull: true);
            }
            catch (JsonException)
            {
                // A malformed sidecar must not prevent loading a valid primary configuration.
            }
            return settings;
        }

        private static void Apply(JsonObject settings, object updates, bool ignoreNull)
        {
            foreach (var field in JsonSerializer.SerializeToElement(updates).EnumerateObject())
            {
                if (!ignoreNull || field.Value.ValueKind != JsonValueKind.Null)
                    settings[field.Name] = JsonValue.Create(field.Value);
            }
        }

        private static async Task<string> ReadFileAsync(string path)
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan));
            return await reader.ReadToEndAsync();
        }

        private static Task WriteSettingsAsync<T>(string path, T settings)
        {
            if (File.Exists(path))
            {
                // A rename only checks directory permissions on Unix. Respect the existing
                // file's permissions and never replace a symlink to a managed config file.
                if ((File.GetAttributes(path) & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0)
                    throw new UnauthorizedAccessException();
                using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            }

            return PrivateFiles.WriteAtomicAsync(path, overwrite: true,
                (output, ct) => JsonSerializer.SerializeAsync(output, settings, JsonOptions, ct), CancellationToken.None);
        }

        private static string GetDefaultRuntimeConfigFilePath()
        {
            return Path.Combine(EnvironmentHelpers.GetDataDir(), RuntimeConfigFileName);
        }

        private sealed class RuntimeConfig
        {
            public string? XAccessToken { get; set; }
            public string? XRefreshToken { get; set; }
            public string? ThreadsAccessToken { get; set; }
            public string? ThreadsAccessTokenExpiresAtUtc { get; set; }
            public string? ThreadsAccessTokenLastRefreshAttemptAtUtc { get; set; }
            public string? FacebookUserAccessToken { get; set; }
            public string? FacebookPageAccessToken { get; set; }
            public string? InstagramAccessToken { get; set; }
            public string? InstagramAccessTokenExpiresAtUtc { get; set; }
            public string? InstagramAccessTokenLastRefreshAttemptAtUtc { get; set; }
        }
    }

    public sealed class LongevitymaxxingChallengeConfig
    {
        public string PublicBaseUrl { get; set; } = "https://longevityworldcup.com";
        public string StartDate { get; set; } = "2026-06-08";
        public int DurationDays { get; set; } = 14;
        public string SignupClosesAtUtc { get; set; } = "2026-06-09T22:00:00Z";
        public int DailyReminderHourLocal { get; set; } = 7;
        public string SlackInviteUrl { get; set; } = "https://join.slack.com/t/tumblebit/shared_invite/zt-2wzmjg6tg-PRup8nbL7GxViJzofNoBFQ";
        public string? SlackRoomUrl { get; set; }
    }
}
