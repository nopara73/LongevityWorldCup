namespace LongevityWorldCup.Website.Business;

public sealed class CrowdAgeGuessRateLimiter
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(15);

    private readonly TimeSpan _window;
    private readonly object _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _acceptedUntilByKey = new(StringComparer.Ordinal);
    private int _operationCount;

    public CrowdAgeGuessRateLimiter()
        : this(DefaultWindow)
    {
    }

    public CrowdAgeGuessRateLimiter(TimeSpan window)
    {
        if (window <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(window));

        _window = window;
    }

    public bool TryAccept(
        string clientIdentifier,
        string athleteSlug,
        string profileImageId,
        DateTimeOffset nowUtc,
        out TimeSpan retryAfter)
    {
        using var reservation = TryReserve(clientIdentifier, athleteSlug, profileImageId, nowUtc, out retryAfter);
        reservation?.Commit();
        return reservation is not null;
    }

    internal Reservation? TryReserve(
        string clientIdentifier,
        string athleteSlug,
        string profileImageId,
        DateTimeOffset nowUtc,
        out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;

        if (string.IsNullOrWhiteSpace(clientIdentifier))
            clientIdentifier = "unknown";
        if (string.IsNullOrWhiteSpace(athleteSlug) || string.IsNullOrWhiteSpace(profileImageId))
            return null;

        var key = BuildKey(clientIdentifier, athleteSlug, profileImageId);

        lock (_lock)
        {
            _operationCount++;
            if (_operationCount % 256 == 0)
                RemoveExpiredEntries(nowUtc);

            if (_acceptedUntilByKey.TryGetValue(key, out var acceptedUntil) && acceptedUntil > nowUtc)
            {
                retryAfter = acceptedUntil - nowUtc;
                return null;
            }

            var until = nowUtc.Add(_window);
            _acceptedUntilByKey[key] = until;
            return new Reservation(this, key, until);
        }
    }

    internal sealed class Reservation(CrowdAgeGuessRateLimiter owner, string key, DateTimeOffset until) : IDisposable
    {
        private bool _committed;

        public void Commit() => _committed = true;

        public void Dispose()
        {
            if (_committed) return;
            // An expired reservation may already have been replaced by a different vote.
            lock (owner._lock)
                if (owner._acceptedUntilByKey.TryGetValue(key, out var current) && current == until)
                    owner._acceptedUntilByKey.Remove(key);
        }
    }

    public bool TryAccept(
        string clientIdentifier,
        string athleteSlug,
        string profileImageId,
        out TimeSpan retryAfter)
        => TryAccept(clientIdentifier, athleteSlug, profileImageId, DateTimeOffset.UtcNow, out retryAfter);

    private static string BuildKey(string clientIdentifier, string athleteSlug, string profileImageId)
        => string.Join(
            '|',
            clientIdentifier.Trim().ToUpperInvariant(),
            athleteSlug.Trim().Replace('-', '_').ToUpperInvariant(),
            profileImageId.Trim().ToUpperInvariant());

    private void RemoveExpiredEntries(DateTimeOffset nowUtc)
    {
        var expiredKeys = _acceptedUntilByKey
            .Where(kv => kv.Value <= nowUtc)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var key in expiredKeys)
            _acceptedUntilByKey.Remove(key);
    }
}
