using System.Text;

namespace LongevityWorldCup.Website.Business;

public static class NewsletterService
{
    private static readonly SemaphoreSlim FileLock = new(1, 1);
    private static readonly Encoding DefaultEncoding = new UTF8Encoding(false);

    public static Task<string?> SubscribeAsync(string email, ILogger logger, IWebHostEnvironment environment, CancellationToken ct = default)
        => UpdateAsync(email, subscribe: true, logger, environment, ct);

    public static Task<string?> UnsubscribeAsync(string email, ILogger logger, IWebHostEnvironment environment, CancellationToken ct = default)
        => UpdateAsync(email, subscribe: false, logger, environment, ct);

    private static async Task<string?> UpdateAsync(string email, bool subscribe, ILogger logger, IWebHostEnvironment environment, CancellationToken ct)
    {
        var path = Path.Combine(environment.ContentRootPath, "AppData", "subscriptions.txt");
        for (var attempt = 1; ; attempt++)
        {
            await FileLock.WaitAsync(ct);
            try
            {
                return await UpdateFileAsync(path, email, subscribe, ct);
            }
            // FileStream reports the Unix file size limit (EFBIG) as ArgumentOutOfRangeException.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
            {
                if (attempt == 3 || ex is not IOException)
                {
                    logger.LogError(ex, "Error accessing subscription file.");
                    return subscribe
                        ? "An error occurred while saving your subscription. Please try again later."
                        : "An error occurred while removing your subscription. Please try again later.";
                }
            }
            finally
            {
                FileLock.Release();
            }

            await Task.Delay(100, ct);
        }
    }

    private static async Task<string?> UpdateFileAsync(string path, string email, bool subscribe, CancellationToken ct)
    {
        await using var source = OpenList(path);
        using var reader = new StreamReader(source, DefaultEncoding, leaveOpen: true);
        var alreadySubscribed = await ContainsEmailAsync(reader, email, ct);
        if (alreadySubscribed == subscribe)
            return subscribe ? "This email is already subscribed." : null;

        if (source == Stream.Null)
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Publish only a complete sibling file. An open backup keeps reading the previous list.
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var output = RecoveryBundle.CreatePrivateFile(pending);
        try
        {
            await using (output)
            {
                if (subscribe)
                    await AppendAsync(reader, output, email, ct);
                else
                    await CopyWithoutAsync(reader, output, email, ct);

                if (!OperatingSystem.IsWindows() && source is FileStream file)
                    File.SetUnixFileMode(output.SafeFileHandle, File.GetUnixFileMode(file.SafeFileHandle));
                output.Flush(flushToDisk: true);
            }

            ct.ThrowIfCancellationRequested();
            File.Move(pending, path, overwrite: true);
            return null;
        }
        finally
        {
            if (File.Exists(pending))
                File.Delete(pending);
        }
    }

    private static Stream OpenList(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Stream.Null;
        }
    }

    private static async Task<bool> ContainsEmailAsync(StreamReader reader, string email, CancellationToken ct)
    {
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (string.Equals(line.Trim(), email, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static async Task AppendAsync(StreamReader reader, Stream output, string email, CancellationToken ct)
    {
        var source = reader.BaseStream;
        var encoding = reader.CurrentEncoding;
        source.Position = 0;
        await source.CopyToAsync(output, ct);

        await using var writer = new StreamWriter(output, encoding, leaveOpen: true);
        if (source.Length > encoding.Preamble.Length)
        {
            // ReadLine hides whether the final address had a line ending.
            source.Seek(-encoding.GetByteCount("\n"), SeekOrigin.End);
            reader.DiscardBufferedData();
            if (reader.Read() is not ('\r' or '\n'))
                await writer.WriteLineAsync();
        }
        await writer.WriteLineAsync(email.AsMemory(), ct);
    }

    private static async Task CopyWithoutAsync(StreamReader reader, Stream output, string email, CancellationToken ct)
    {
        reader.BaseStream.Position = reader.CurrentEncoding.Preamble.Length;
        reader.DiscardBufferedData();
        await using var writer = new StreamWriter(output, reader.CurrentEncoding, leaveOpen: true);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0 && !string.Equals(trimmed, email, StringComparison.OrdinalIgnoreCase))
                await writer.WriteLineAsync(trimmed.AsMemory(), ct);
        }
    }
}
