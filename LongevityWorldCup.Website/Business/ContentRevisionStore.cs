using System.Text.Json;

namespace LongevityWorldCup.Website.Business;

/// <summary>Records observed content changes independently of caches, file dates and deployments.</summary>
public sealed class ContentRevisionStore
{
    private readonly object _gate = new();
    private readonly string? _path;
    private Dictionary<string, ContentRevision> _revisions;

    public ContentRevisionStore(string? path = null)
    {
        _path = path is null ? null : Path.GetFullPath(path);
        _revisions = _path is not null && File.Exists(_path)
            ? JsonSerializer.Deserialize<Dictionary<string, ContentRevision>>(File.ReadAllText(_path))
                ?? throw new InvalidDataException("Content revision ledger is empty.")
            : new(StringComparer.Ordinal);
    }

    public DateTimeOffset? Observe(string key, string contentHash, DateTimeOffset observedAtUtc)
    {
        lock (_gate)
        {
            Dictionary<string, ContentRevision>? updated = null;
            var revision = ObserveRevision(key, contentHash, observedAtUtc, ref updated);
            Commit(updated);
            return revision.ChangedAtUtc;
        }
    }

    public IReadOnlyDictionary<string, DateTimeOffset?> GetChangeDates(string prefix)
    {
        lock (_gate) return _revisions.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal) && pair.Value.Hash != "unpublished")
            .ToDictionary(pair => pair.Key, pair => pair.Value.ChangedAtUtc, StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, DateTimeOffset?> Observe(
        IReadOnlyDictionary<string, string> content, DateTimeOffset observedAtUtc, string? completePrefix = null)
    {
        lock (_gate)
        {
            Dictionary<string, ContentRevision>? updated = null;
            var result = new Dictionary<string, DateTimeOffset?>(content.Count, StringComparer.Ordinal);
            foreach (var (key, hash) in content)
                result[key] = ObserveRevision(key, hash, observedAtUtc, ref updated).ChangedAtUtc;
            if (completePrefix is not null)
            {
                foreach (var (key, previous) in _revisions)
                {
                    if (!key.StartsWith(completePrefix, StringComparison.Ordinal) || content.ContainsKey(key) || previous.Hash == "unpublished") continue;
                    updated ??= new Dictionary<string, ContentRevision>(_revisions, StringComparer.Ordinal);
                    updated[key] = new ContentRevision("unpublished", observedAtUtc.ToUniversalTime());
                }
            }
            Commit(updated);
            return result;
        }
    }

    private ContentRevision ObserveRevision(string key, string hash, DateTimeOffset observedAtUtc,
        ref Dictionary<string, ContentRevision>? updated)
    {
        _revisions.TryGetValue(key, out var previous);
        if (previous is not null && previous.Hash == hash) return previous;

        // The first observation establishes a baseline. Only a later change has a known date.
        var revision = new ContentRevision(hash, previous is null ? null : observedAtUtc.ToUniversalTime());
        updated ??= new Dictionary<string, ContentRevision>(_revisions, StringComparer.Ordinal);
        updated[key] = revision;
        return revision;
    }

    private void Commit(Dictionary<string, ContentRevision>? updated)
    {
        if (updated is null) return;
        Save(updated);
        _revisions = updated;
    }

    private void Save(Dictionary<string, ContentRevision> revisions)
    {
        if (_path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, revisions);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

public sealed record ContentRevision(string Hash, DateTimeOffset? ChangedAtUtc);
