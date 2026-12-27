namespace LongevityWorldCup.Website.Business;

internal static class PrivateFiles
{
    internal static void CreateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    internal static FileStream CreateNew(string path)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    // Backups and reviewers discover submissions by extension. Keep an
    // interrupted copy out of that set and never replace a completed file.
    internal static Task CopyNewAsync(Stream source, string path, CancellationToken ct)
        => WriteAtomicAsync(path, overwrite: false, source.CopyToAsync, ct);

    internal static async Task WriteAtomicAsync(
        string path, bool overwrite, Func<FileStream, CancellationToken, Task> write, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var output = CreateNew(pending);
        try
        {
            await using (output)
            {
                await write(output, ct);
                ct.ThrowIfCancellationRequested();
                output.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(pending, path, overwrite);
        }
        catch
        {
            File.Delete(pending);
            throw;
        }
    }
}
