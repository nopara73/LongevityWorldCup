namespace LongevityWorldCup.Website.Business;

public sealed class CrowdAgeGuessRateLimiter
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(15);

    private readonly TimeSpan _window;
    private readonly Lock _lock = new();
    private readonly RateLimitKeys _keys = new();
    private readonly Dictionary<string, DateTimeOffset> _acceptedUntilByKey = new(StringComparer.Ordinal);
    private readonly PriorityQueue<string, DateTimeOffset> _expirations = new();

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

        var key = _keys.For(string.Join('|',
            clientIdentifier.Trim().ToUpperInvariant(),
            athleteSlug.Trim().Replace('-', '_').ToUpperInvariant(),
            profileImageId.Trim().ToUpperInvariant()));

        lock (_lock)
        {
            while (_expirations.TryPeek(out var oldKey, out var deadline) && deadline <= nowUtc)
            {
                _expirations.Dequeue();
                RemoveIfCurrent(oldKey, deadline);
            }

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
        private bool _finished;

        public void Commit() => Finish(true);

        public void Dispose() => Finish(false);

        private void Finish(bool committed)
        {
            lock (owner._lock)
            {
                if (_finished) return;
                _finished = true;
                if (committed)
                    owner._expirations.Enqueue(key, until);
                else
                    owner.RemoveIfCurrent(key, until);
            }
        }
    }

    public bool TryAccept(
        string clientIdentifier,
        string athleteSlug,
        string profileImageId,
        out TimeSpan retryAfter)
        => TryAccept(clientIdentifier, athleteSlug, profileImageId, DateTimeOffset.UtcNow, out retryAfter);

    private void RemoveIfCurrent(string key, DateTimeOffset until)
    {
        // A later vote may have replaced an expired reservation.
        if (_acceptedUntilByKey.TryGetValue(key, out var current) && current == until)
            _acceptedUntilByKey.Remove(key);
    }
}
