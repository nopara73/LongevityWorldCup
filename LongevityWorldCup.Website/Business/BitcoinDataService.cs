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

        public Task<decimal> GetBtcUsdAsync(CancellationToken ct = default) => _usdRate.GetAsync(ct);

        public Task<long> GetTotalReceivedSatoshisAsync(CancellationToken ct = default) => _balance.GetAsync(ct);

        private async Task<decimal> FetchUsdRateAsync()
        {
            using var client = _httpClientFactory.CreateClient();
            return await TryReadAsync(client, "https://api.coingecko.com/api/v3/simple/price?ids=bitcoin&vs_currencies=usd",
                       json => ReadRate(json, "bitcoin", "usd"))
                ?? await TryReadAsync(client, "https://blockchain.info/ticker", json => ReadRate(json, "USD", "last"))
                ?? throw new InvalidOperationException("Both primary and fallback APIs failed for BTC to USD rate.");
        }

        private static decimal? ReadRate(string json, string currency, string field)
        {
            using var doc = JsonDocument.Parse(json);
            var rate = doc.RootElement.GetProperty(currency).GetProperty(field).GetDecimal();
            return rate > 0 ? rate : null;
        }

        private async Task<long> FetchBalanceAsync()
        {
            using var client = _httpClientFactory.CreateClient();
            var primary = $"https://blockchain.info/q/addressbalance/{DonationAddress}?confirmations={MinConfirmations}";
            var fallback = $"https://api.blockcypher.com/v1/btc/main/addrs/{DonationAddress}/balance?confirmations={MinConfirmations}";
            return await TryReadAsync<long>(client, primary, text =>
                       long.TryParse(text, CultureInfo.InvariantCulture, out var sats) && sats >= 0 ? sats : null)
                ?? await TryReadAsync<long>(client, fallback, json =>
                {
                    using var doc = JsonDocument.Parse(json);
                    var sats = doc.RootElement.GetProperty("balance").GetInt64();
                    return sats >= 0 ? sats : null;
                })
                ?? throw new InvalidOperationException("Both primary and fallback APIs failed for confirmed UTXO balance.");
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

        private sealed class CachedLookup<T>(IMemoryCache cache, string key, TimeSpan lifetime, Func<Task<T>> fetch)
            where T : struct
        {
            private readonly Lock _gate = new();
            private Task<T>? _refresh;

            public Task<T> GetAsync(CancellationToken ct)
            {
                if (ct.IsCancellationRequested) return Task.FromCanceled<T>(ct);
                lock (_gate)
                {
                    // A completed refresh has already published its value, or failed and can be retried.
                    if (_refresh is null || _refresh.IsCompleted)
                    {
                        if (cache.TryGetValue(key, out T value)) return Task.FromResult(value);
                        _refresh = RefreshAsync();
                    }

                    // A visitor can leave without canceling the bounded refresh for everyone else.
                    return _refresh.WaitAsync(ct);
                }
            }

            private async Task<T> RefreshAsync() => cache.Set(key, await fetch(), lifetime);
        }

        public async Task<int> CheckDonationAddressAndCreateEventsAsync(CancellationToken ct = default)
        {
            var txs = await FetchAddressDonationTransactionsAsync(ct);
            if (txs.Count == 0) return 0;

            var items = txs
                .Where(t => t.AmountSatoshis > 0 && t.Confirmations >= MinConfirmations)
                .GroupBy(t => t.TxId) // <-- de-dupe by TxId
                .Select(g => g.OrderBy(t => t.OccurredAtUtc).First()) // pick a stable canonical timestamp
                .Select(t => (t.TxId, t.OccurredAtUtc, t.AmountSatoshis))
                .OrderBy(t => t.OccurredAtUtc)
                .ToList();

            _events.CreateDonationReceivedEvents(items, skipIfExists: true);
            return items.Count;
        }

        private async Task<IReadOnlyList<DonationTx>> FetchAddressDonationTransactionsAsync(CancellationToken ct)
        {
            var client = _httpClientFactory.CreateClient();

            // --- Primary: blockchain.info ---
            try
            {
                var height = await client.GetStringAsync("https://blockchain.info/q/getblockcount", ct);
                if (long.TryParse(height, CultureInfo.InvariantCulture, out var currentHeight) && currentHeight > 0)
                {
                    var json = await client.GetStringAsync($"https://blockchain.info/rawaddr/{DonationAddress}?limit=50", ct);
                    return ParseBlockchainInfoRawAddr(json, DonationAddress, currentHeight);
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
                return ParseBlockCypherFull(json, DonationAddress);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogDebug(ex, "BlockCypher fallback failed");
            }

            return Array.Empty<DonationTx>();
        }

        private static IReadOnlyList<DonationTx> ParseBlockchainInfoRawAddr(string json, string address, long currentHeight)
        {
            var list = new List<DonationTx>();
            using var doc = JsonDocument.Parse(json);
            foreach (var tx in doc.RootElement.GetProperty("txs").EnumerateArray())
            {
                var hash = tx.GetProperty("hash").GetString() ?? "";
                var time = tx.TryGetProperty("time", out var t) ? t.GetInt64() : 0;
                var dt = DateTimeOffset.FromUnixTimeSeconds(time).UtcDateTime;

                long amountToAddress = 0;
                if (tx.TryGetProperty("out", out var outputs))
                {
                    foreach (var o in outputs.EnumerateArray())
                    {
                        var addr = o.TryGetProperty("addr", out var a) ? a.GetString() : null;
                        if (string.Equals(addr, address, StringComparison.OrdinalIgnoreCase))
                        {
                            amountToAddress += o.GetProperty("value").GetInt64();
                        }
                    }
                }

                int confirmations = 0;
                long blockHeight = tx.TryGetProperty("block_height", out var bh) && bh.ValueKind is JsonValueKind.Number
                    ? bh.GetInt64()
                    : 0;
                if (blockHeight > 0)
                {
                    // confirmations = currentHeight - block_height + 1
                    var diff = currentHeight - blockHeight + 1;
                    if (diff > 0 && diff < int.MaxValue) confirmations = (int)diff;
                }

                if (amountToAddress > 0)
                    list.Add(new DonationTx(hash, amountToAddress, dt, confirmations));
            }

            return list;
        }

        private static IReadOnlyList<DonationTx> ParseBlockCypherFull(string json, string address)
        {
            var list = new List<DonationTx>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("txs", out var txs)) return list;

            foreach (var tx in txs.EnumerateArray())
            {
                var hash = tx.GetProperty("hash").GetString() ?? "";

                // Prefer first-seen time for OccurredAtUtc to be consistent with blockchain.info's "time"
                var occurredUtc = ReadUtcTimestamp(tx, "received") ?? ReadUtcTimestamp(tx, "confirmed") ?? DateTime.UtcNow;

                int confirmations = tx.TryGetProperty("confirmations", out var c) && c.ValueKind is JsonValueKind.Number
                    ? c.GetInt32()
                    : 0;

                long amountToAddress = 0;
                if (tx.TryGetProperty("outputs", out var outputs))
                {
                    foreach (var o in outputs.EnumerateArray())
                    {
                        if (o.TryGetProperty("addresses", out var addrs))
                        {
                            var matches = addrs.EnumerateArray().Any(a => string.Equals(a.GetString(), address, StringComparison.OrdinalIgnoreCase));
                            if (matches)
                                amountToAddress += o.GetProperty("value").GetInt64();
                        }
                    }
                }

                if (amountToAddress > 0)
                    list.Add(new DonationTx(hash, amountToAddress, occurredUtc, confirmations));
            }

            return list;
        }

        private static DateTime? ReadUtcTimestamp(JsonElement tx, string property) =>
            tx.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(value.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc) ? utc : null;

        private readonly record struct DonationTx(string TxId, long AmountSatoshis, DateTime OccurredAtUtc, int Confirmations);
    }
}
