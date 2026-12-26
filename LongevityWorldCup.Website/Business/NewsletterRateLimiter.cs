using System.Security.Cryptography;
using System.Text;

namespace LongevityWorldCup.Website.Business;

public sealed class NewsletterRateLimiter(TimeProvider clock)
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly byte[] _hashKey = RandomNumberGenerator.GetBytes(32);
    private readonly Lock _gate = new();
    private readonly Queue<(long Timestamp, string Key)> _attempts = new();
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    public bool TryAccept(string clientIdentifier, string email)
    {
        // Match the subscription file's case-insensitive lookup without retaining addresses or IPs.
        var identity = Encoding.UTF8.GetBytes($"{clientIdentifier}\n{email.ToUpperInvariant()}");
        var key = Convert.ToHexString(HMACSHA256.HashData(_hashKey, identity));

        lock (_gate)
        {
            // One chronological queue expires even clients who never make another request.
            var now = clock.GetTimestamp();
            while (_attempts.TryPeek(out var oldest) && clock.GetElapsedTime(oldest.Timestamp, now) >= Window)
            {
                _attempts.Dequeue();
                if (--_counts[oldest.Key] == 0)
                    _counts.Remove(oldest.Key);
            }

            var count = _counts.GetValueOrDefault(key);
            if (count >= MaxAttempts)
                return false;

            _counts[key] = count + 1;
            _attempts.Enqueue((now, key));
            return true;
        }
    }
}
