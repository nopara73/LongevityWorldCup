using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace LongevityWorldCup.Website.Tools;

internal sealed class FileContentHashCache(StringComparer pathComparer)
{
    private readonly ConcurrentDictionary<string, Entry> _files = new(pathComparer);

    public string? GetHash(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            _files.TryRemove(path, out _);
            return null;
        }
        // An atomic replacement can preserve both size and timestamp. Renaming
        // a new file into the directory also updates the directory entry.
        var directoryWriteUtc = Directory.GetLastWriteTimeUtc(file.DirectoryName!);
        if (_files.TryGetValue(path, out var entry) && entry.LastWriteUtc == file.LastWriteTimeUtc
            && entry.Length == file.Length && entry.DirectoryWriteUtc == directoryWriteUtc)
            return entry.Hash;

        Entry replacement;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            replacement = new(File.GetLastWriteTimeUtc(stream.SafeFileHandle), stream.Length,
                directoryWriteUtc, Convert.ToHexStringLower(SHA256.HashData(stream)));
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            _files.TryRemove(path, out _);
            return null;
        }
        if (entry is null)
            _files.TryAdd(path, replacement);
        else
            _files.TryUpdate(path, replacement, entry);
        return replacement.Hash;
    }

    private sealed record Entry(DateTime LastWriteUtc, long Length, DateTime DirectoryWriteUtc, string Hash);
}
