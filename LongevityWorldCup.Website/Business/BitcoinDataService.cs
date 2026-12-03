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
        private readonly IMemoryCache _cache;
        private readonly EventDataService _events;
        private readonly ILogger<BitcoinDataService> _log;

        public BitcoinDataService(IHttpClientFactory httpClientFactory, IMemoryCache cache, EventDataService events, ILogger<BitcoinDataService> log)
        {
            _httpClientFactory = httpClientFactory;
            _cache = cache;
            _events = events;
            _log = log;
        }

        public async Task<decimal> GetBtcUsdAsync(CancellationToken ct = default)
        {
            const string cacheKey = "btcToUsdRate";
            if (_cache.TryGetValue(cacheKey, out decimal cachedUsdRate))
                return cachedUsdRate;

            var client = _httpClientFactory.CreateClient();
            async Task<decimal?> TryGetPriceAsync(string url, string currency, string field)
            {
                try
                {
                    var json = await client.GetStringAsync(url, ct);
                    using var doc = JsonDocument.Parse(json);
                    return doc.RootElement.GetProperty(currency).GetProperty(field).GetDecimal();
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    _log.LogDebug(ex, "Bitcoin price request failed for {Url}", url);
                    return null;
                }
            }

            var usd = await TryGetPriceAsync("https://api.coingecko.com/api/v3/simple/price?ids=bitcoin&vs_currencies=usd", "bitcoin", "usd")
                ?? await TryGetPriceAsync("https://blockchain.info/ticker", "USD", "last")
                ?? throw new InvalidOperationException("Both primary and fallback APIs failed for BTC to USD rate.");
            return _cache.Set(cacheKey, usd, TimeSpan.FromMinutes(1));
        }

        public string GetDonationAddress() => DonationAddress;

        public async Task<long> GetTotalReceivedSatoshisAsync(CancellationToken ct = default)
        {
            var cacheExpiration = TimeSpan.FromMinutes(3);
            var cacheKey = $"balance_{MinConfirmations}conf_{DonationAddress}";
            if (_cache.TryGetValue(cacheKey, out long cachedTotal))
                return cachedTotal;

            var client = _httpClientFactory.CreateClient();

            // Primary: blockchain.info one-shot confirmed balance with confirmations filter
            async Task<long?> TryPrimaryAsync()
            {
                try
                {
                    var url = $"https://blockchain.info/q/addressbalance/{DonationAddress}?confirmations={MinConfirmations}";
                    using var resp = await client.GetAsync(url, ct);
                    if (!resp.IsSuccessStatusCode) return null;

                    var s = (await resp.Content.ReadAsStringAsync(ct)).Trim();
                    return long.TryParse(s, out var sats) ? sats : null;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    _log.LogDebug(ex, "addressbalance primary failed");
                    return null;
                }
            }

            // Fallback: BlockCypher one-shot confirmed balance with confirmations filter
            async Task<long?> TryFallbackAsync()
            {
                try
                {
                    // If you have a BlockCypher token, append &token=YOURTOKEN
                    var url = $"https://api.blockcypher.com/v1/btc/main/addrs/{DonationAddress}/balance?confirmations={MinConfirmations}";
                    using var resp = await client.GetAsync(url, ct);
                    if (!resp.IsSuccessStatusCode) return null;

                    var json = await resp.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(json);

                    if (doc.RootElement.TryGetProperty("balance", out var balEl) &&
                        balEl.ValueKind == JsonValueKind.Number)
                    {
                        return balEl.GetInt64();
                    }

                    return null;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    _log.LogDebug(ex, "BlockCypher balance fallback failed");
                    return null;
                }
            }

            var primary = await TryPrimaryAsync();
            if (primary is long p)
            {
                _cache.Set(cacheKey, p, cacheExpiration);
                return p;
            }

            var fb = await TryFallbackAsync();
            if (fb is long f)
            {
                _cache.Set(cacheKey, f, cacheExpiration);
                return f;
            }

            throw new InvalidOperationException("Both primary and fallback APIs failed for confirmed UTXO balance.");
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
