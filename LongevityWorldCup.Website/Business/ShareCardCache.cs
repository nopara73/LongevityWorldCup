namespace LongevityWorldCup.Website.Business;

// Each family of cards has its own render gate. Cached requests need only
// the file itself, even when the directory holds every athlete and league.
internal sealed class ShareCardCache(string directory, ILogger log, string? boundedPrefix = null,
    int maxRenders = 256, Func<ReadOnlySpan<char>, bool>? isVersion = null)
{
    private readonly SemaphoreSlim _renderLock = new(1, 1);

    // Named cards replace earlier versions of the same subject. Results,
    // events and badges keep a bounded set of independent content versions.
    public async Task<string?> GetAsync<T>(string? key, string signature, T payload,
        Func<T, string, CancellationToken, Task> render, CancellationToken ct)
    {
        var name = key is null ? signature : $"{key}-{signature}";
        var path = Path.Combine(directory, name + ".png");
        if (GeneratedImage.HasCompletePng(path)) return path;

        await _renderLock.WaitAsync(ct);
        try
        {
            if (GeneratedImage.HasCompletePng(path)) return path;

            Directory.CreateDirectory(directory);
            var temporary = ImageRenderFiles.CreateTempPath(path);
            try
            {
                await render(payload, temporary, ct);
                ct.ThrowIfCancellationRequested();
                // Atomically replace a truncated file left by an interrupted write.
                if (File.Exists(path)) File.Move(temporary, path, overwrite: true);
                else ImageRenderFiles.Publish(temporary, path);
            }
            finally
            {
                ImageRenderFiles.DeleteTemp(temporary);
            }

            try
            {
                if (key is not null) RemovePreviousVersions(key, path);
                if (key is null) Trim(path, prefix: null);
                else if (boundedPrefix is not null && key.StartsWith(boundedPrefix, StringComparison.Ordinal))
                    Trim(path, boundedPrefix);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogDebug(ex, "Could not prune share cards for {Name}.", name);
            }
            return path;
        }
        finally { _renderLock.Release(); }
    }

    private void RemovePreviousVersions(string key, string keep)
    {
        var prefix = key + "-";
        foreach (var file in Directory.EnumerateFiles(directory, prefix + "*.png"))
        {
            if (file == keep) continue;
            // Keys themselves can contain dashes. A new Bortz card must not
            // remove the independent Bortz Improvement card.
            var stem = Path.GetFileNameWithoutExtension(file.AsSpan());
            if (!stem.StartsWith(prefix, StringComparison.Ordinal) || !IsHex(stem[prefix.Length..], 12)) continue;
            Delete(file);
        }
    }

    private void Trim(string keep, string? prefix)
    {
        var keepName = Path.GetFileName(keep);
        var files = new DirectoryInfo(directory).EnumerateFiles(prefix + "*.png")
            .Where(file => file.Name != keepName && IsRender(file.Name, prefix))
            .OrderByDescending(file => file.LastWriteTimeUtc);
        foreach (var file in files.Skip(maxRenders - 1)) Delete(file.FullName);
    }

    private bool IsRender(string name, string? prefix)
    {
        var stem = Path.GetFileNameWithoutExtension(name.AsSpan());
        if (prefix is null) return isVersion?.Invoke(stem) ?? IsHex(stem, 24);

        // A filtered board has a query hash and a separate content signature.
        if (!stem.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var suffix = stem[prefix.Length..];
        return suffix.Length == 29 && suffix[16] == '-' && IsHex(suffix[..16], 16) && IsHex(suffix[17..], 12);
    }

    private static bool IsHex(ReadOnlySpan<char> text, int length) =>
        text.Length == length && !text.ContainsAnyExcept("0123456789abcdef");

    private void Delete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogDebug(ex, "Could not remove obsolete share card {Path}.", file);
        }
    }
}
