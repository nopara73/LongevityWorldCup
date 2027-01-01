using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace LongevityWorldCup.Website.Business
{
    public sealed class BitcoinDataService
    {
        private const string DonationAddress = "bc1qphwpd3mc9rts7vt4lrxxlxzs5jm3wh33w7hxz7";
        private const int MinConfirmations = 3;

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly CachedLookup<decimal> _usdRate;
        private readonly CachedLookup<long> _balance;
        private readonly EventDataService _events;
        private readonly ILogger<BitcoinDataService> _log;

        public BitcoinDataService(IHttpClientFactory httpClientFactory, IMemoryCache cache, EventDataService events, ILogger<BitcoinDataService> log)
        {
            _httpClientFactory = httpClientFactory;
            _events = events;
            _log = log;
            _usdRate = new(cache, "btcToUsdRate", TimeSpan.FromMinutes(1), FetchUsdRateAsync);
            _balance = new(cache, $"balance_{MinConfirmations}conf_{DonationAddress}", TimeSpan.FromMinutes(3), FetchBalanceAsync);
        }

        public string GetDonationAddress() => DonationAddress;

        public Task<decimal?> GetBtcUsdAsync(CancellationToken ct = default) => _usdRate.GetAsync(ct);

        public Task<long?> GetTotalReceivedSatoshisAsync(CancellationToken ct = default) => _balance.GetAsync(ct);

        private async Task<decimal?> FetchUsdRateAsync()
        {
            using var client = _httpClientFactory.CreateClient();
            // CoinGecko rejects anonymous requests without a descriptive User-Agent.
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LongevityWorldCup/1.0 (+https://longevityworldcup.com)");
            var rate = await TryReadAsync(client, "https://api.coingecko.com/api/v3/simple/price?ids=bitcoin&vs_currencies=usd",
                       json => ReadRate(json, "bitcoin", "usd"))
                ?? await TryReadAsync(client, "https://blockchain.info/ticker", json => ReadRate(json, "USD", "last"));
            if (rate is null) _log.LogWarning("Both BTC to USD rate providers are unavailable.");
            return rate;
        }

        private static decimal? ReadRate(string json, string currency, string field)
        {
            using var doc = JsonDocument.Parse(json);
            var rate = doc.RootElement.GetProperty(currency).GetProperty(field).GetDecimal();
            return rate > 0 ? rate : null;
        }

        private async Task<long?> FetchBalanceAsync()
        {
            using var client = _httpClientFactory.CreateClient();
            var primary = $"https://blockchain.info/q/addressbalance/{DonationAddress}?confirmations={MinConfirmations}";
            var fallback = $"https://api.blockcypher.com/v1/btc/main/addrs/{DonationAddress}/balance?confirmations={MinConfirmations}";
            var balance = await TryReadAsync<long>(client, primary, text =>
                       long.TryParse(text, CultureInfo.InvariantCulture, out var sats) && sats >= 0 ? sats : null)
                ?? await TryReadAsync<long>(client, fallback, json =>
                {
                    using var doc = JsonDocument.Parse(json);
                    var sats = doc.RootElement.GetProperty("balance").GetInt64();
                    return sats >= 0 ? sats : null;
                });
            if (balance is null) _log.LogWarning("Both confirmed Bitcoin balance providers are unavailable.");
            return balance;
        }

        private async Task<T?> TryReadAsync<T>(HttpClient client, string url, Func<string, T?> parse) where T : struct
        {
            // Leave room for both providers within the browser's ten-second public data deadline.
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try
            {
                return parse(await client.GetStringAsync(url, deadline.Token));
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
                or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                _log.LogDebug(ex, "Prize data request failed for {Url}", url);
                return null;
            }
        }

        private sealed class CachedLookup<T>(IMemoryCache cache, string key, TimeSpan lifetime, Func<Task<T?>> fetch)
            where T : struct
        {
            private readonly Lock _gate = new();
            private Task<T?>? _refresh;

            public Task<T?> GetAsync(CancellationToken ct)
            {
                if (ct.IsCancellationRequested) return Task.FromCanceled<T?>(ct);
                lock (_gate)
                {
                    // A completed refresh has already published its value, or failed and can be retried.
                    if (_refresh is null || _refresh.IsCompleted)
                    {
                        if (cache.TryGetValue(key, out T value)) return Task.FromResult<T?>(value);
                        _refresh = RefreshAsync();
                    }

                    // A visitor can leave without canceling the bounded refresh for everyone else.
                    return _refresh.WaitAsync(ct);
                }
            }

            private async Task<T?> RefreshAsync()
            {
                var value = await fetch();
                if (value.HasValue) cache.Set(key, value.Value, lifetime);
                return value;
            }
        }

        public async Task<int> CheckDonationAddressAndCreateEventsAsync(CancellationToken ct = default)
        {
            var transactions = await FetchAddressDonationTransactionsAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (transactions.Count == 0) return 0;

            // Keep the earliest receipt instant if the provider repeats an entry.
            var items = transactions.OrderBy(t => t.OccurredAtUtc)
                .Select(t => (t.TxId, t.OccurredAtUtc, t.AmountSatoshis));
            return _events.CreateDonationReceivedEvents(items);
        }

        private async Task<IReadOnlyList<DonationTx>> FetchAddressDonationTransactionsAsync(CancellationToken ct)
        {
            using var client = _httpClientFactory.CreateClient();

            // --- Primary: blockchain.info ---
            try
            {
                var height = await client.GetStringAsync("https://blockchain.info/q/getblockcount", ct);
                if (long.TryParse(height, CultureInfo.InvariantCulture, out var currentHeight) && currentHeight > 0)
                {
                    var json = await client.GetStringAsync($"https://blockchain.info/rawaddr/{DonationAddress}?limit=50", ct);
                    return ReadDonations(json, currentHeight);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogDebug(ex, "Blockchain.info primary failed");
            }

            // --- Fallback: BlockCypher ---
            try
            {
                var json = await client.GetStringAsync($"https://api.blockcypher.com/v1/btc/main/addrs/{DonationAddress}/full?limit=50&txlimit=50", ct);
                return ReadDonations(json, chainHeight: null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogDebug(ex, "BlockCypher fallback failed");
            }

            return Array.Empty<DonationTx>();
        }

        private static IReadOnlyList<DonationTx> ReadDonations(string json, long? chainHeight)
        {
            using var doc = JsonDocument.Parse(json);
            var donations = new List<DonationTx>();
            foreach (var tx in doc.RootElement.GetProperty("txs").EnumerateArray())
            {
                if (tx.ValueKind != JsonValueKind.Object || !tx.TryGetProperty("hash", out var hash)
                    || hash.ValueKind != JsonValueKind.String || hash.GetString() is not { Length: > 0 } id
                    || !id.All(char.IsAsciiHexDigit)) continue;

                DateTime? received;
                if (chainHeight is long height)
                {
                    var block = ReadInteger(tx, "block_height");
                    if (block is not > 0 || height - block.Value < MinConfirmations - 1) continue;
                    var time = ReadInteger(tx, "time");
                    if (time is not > 0 || time > DateTimeOffset.MaxValue.ToUnixTimeSeconds()) continue;
                    received = DateTimeOffset.FromUnixTimeSeconds(time.Value).UtcDateTime;
                }
                else
                {
                    if (ReadInteger(tx, "confirmations") is null or < MinConfirmations) continue;
                    received = ReadUtcTimestamp(tx, "received") ?? ReadUtcTimestamp(tx, "confirmed");
                    if (received is null) continue;
                }

                var amount = ReceivedSatoshis(tx, chainHeight.HasValue);
                if (amount > 0) donations.Add(new(id, amount, received.Value));
            }
            return donations;
        }

        private static long ReceivedSatoshis(JsonElement tx, bool blockchainInfo)
        {
            if (!tx.TryGetProperty(blockchainInfo ? "out" : "outputs", out var outputs)
                || outputs.ValueKind != JsonValueKind.Array) return 0;

            // Providers can paginate outputs within a transaction. Recording a
            // partial total would suppress the complete receipt on the next poll.
            if (tx.TryGetProperty("vout_sz", out _) && ReadInteger(tx, "vout_sz") != outputs.GetArrayLength()) return 0;
            if (tx.TryGetProperty("next_outputs", out var next) && next.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(next.GetString())) return 0;

            long total = 0;
            foreach (var output in outputs.EnumerateArray())
            {
                if (output.ValueKind != JsonValueKind.Object) return 0;
                var matches = blockchainInfo
                    ? output.TryGetProperty("addr", out var address) && IsDonationAddress(address)
                    : output.TryGetProperty("addresses", out var addresses) && addresses.ValueKind == JsonValueKind.Array
                        && addresses.EnumerateArray().Any(IsDonationAddress);
                if (!matches) continue;

                // A bad value makes this transaction's total unreliable. Other
                // confirmed receipts in the same response are still usable.
                var value = ReadInteger(output, "value");
                if (value is null or < 0 || value > long.MaxValue - total) return 0;
                total += value.Value;
            }
            return total;
        }

        private static bool IsDonationAddress(JsonElement address) =>
            address.ValueKind == JsonValueKind.String &&
            string.Equals(address.GetString(), DonationAddress, StringComparison.OrdinalIgnoreCase);

        private static long? ReadInteger(JsonElement item, string key) =>
            item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt64(out var number) ? number : null;

        private static DateTime? ReadUtcTimestamp(JsonElement tx, string property)
        {
            // A time without a date must never inherit the date of the poll.
            if (!tx.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String
                || !value.TryGetDateTime(out var timestamp)) return null;
            return timestamp.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
                : timestamp.ToUniversalTime();
        }

        private readonly record struct DonationTx(string TxId, long AmountSatoshis, DateTime OccurredAtUtc);
    }
}
