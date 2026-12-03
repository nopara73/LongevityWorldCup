using System.Text;

namespace LongevityWorldCup.Website.Business
{
    public static class NewsletterService
    {
        private static readonly object FileLock = new();

        public static async Task<string?> SubscribeAsync(string email, ILogger logger, IWebHostEnvironment environment, CancellationToken ct = default)
        {
            string contentRootPath = environment.ContentRootPath;
            string dataDir = Path.Combine(contentRootPath, "AppData");
            if (!Directory.Exists(dataDir))
            {
                Directory.CreateDirectory(dataDir);
            }

            string filePath = Path.Combine(dataDir, "subscriptions.txt");

            int maxRetries = 3;
            for (int i = 0; i < maxRetries; i++)
            {
                try
                {
                    // Use the FileLock to synchronize file access
                    lock (FileLock)
                    {
                        // Open or create the file with exclusive access
                        using var stream = new FileStream(
                            filePath,
                            FileMode.OpenOrCreate,
                            FileAccess.ReadWrite,
                            FileShare.None
                        );

                        using var reader = new StreamReader(stream, new UTF8Encoding(false), leaveOpen: true);
                        bool hasLines = reader.Peek() >= 0;
                        while (reader.ReadLine() is { } line)
                        {
                            if (string.Equals(line.Trim(), email, StringComparison.OrdinalIgnoreCase))
                                return "This email is already subscribed.";
                        }

                        var encoding = reader.CurrentEncoding;
                        using var writer = new StreamWriter(stream, encoding, leaveOpen: true);
                        if (hasLines)
                        {
                            // ReadLine hides whether the final address had a line ending.
                            stream.Seek(-encoding.GetByteCount("\n"), SeekOrigin.End);
                            reader.DiscardBufferedData();
                            if (reader.Read() is not ('\r' or '\n'))
                                writer.WriteLine();
                        }
                        writer.WriteLine(email);
                    }

                    break; // Success
                }
                catch (IOException ex)
                {
                    if (i == maxRetries - 1)
                    {
                        logger.LogError(ex, "Error accessing subscription file.");
                        return "An error occurred while saving your subscription. Please try again later.";
                    }

                    // Wait before retrying
                    await Task.Delay(100, ct);
                }
            }

            return null; // Success
        }

        public static async Task<string?> UnsubscribeAsync(string email, ILogger logger, IWebHostEnvironment environment, CancellationToken ct = default)
        {
            string contentRootPath = environment.ContentRootPath;
            string dataDir = Path.Combine(contentRootPath, "AppData");
            if (!Directory.Exists(dataDir))
            {
                Directory.CreateDirectory(dataDir);
            }

            string filePath = Path.Combine(dataDir, "subscriptions.txt");

            int maxRetries = 3;
            for (int i = 0; i < maxRetries; i++)
            {
                try
                {
                    lock (FileLock)
                    {
                        if (!File.Exists(filePath))
                        {
                            return null; // Idempotent success
                        }

                        var remainingEmails = new List<string>();
                        foreach (var line in File.ReadAllLines(filePath))
                        {
                            var trimmed = line.Trim();
                            if (string.IsNullOrWhiteSpace(trimmed))
                            {
                                continue;
                            }

                            if (!string.Equals(trimmed, email, StringComparison.OrdinalIgnoreCase))
                            {
                                remainingEmails.Add(trimmed);
                            }
                        }

                        File.WriteAllLines(filePath, remainingEmails);
                    }

                    break; // Success
                }
                catch (IOException ex)
                {
                    if (i == maxRetries - 1)
                    {
                        logger.LogError(ex, "Error accessing subscription file.");
                        return "An error occurred while removing your subscription. Please try again later.";
                    }

                    await Task.Delay(100, ct);
                }
            }

            return null; // Success
        }
    }
}
