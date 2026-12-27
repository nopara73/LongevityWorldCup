using System.Text;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class NewsletterServiceTests
{
    [Fact]
    public async Task SubscribeAsync_CreatesSubscriptionFileAndRejectsDuplicateCaseInsensitive()
    {
        using var root = TempContentRoot.Create();
        var environment = new TestWebHostEnvironment(root.Path);

        var firstResult = await NewsletterService.SubscribeAsync(
            "Reader@example.com",
            NullLogger.Instance,
            environment,
            CancellationToken.None);
        var duplicateResult = await NewsletterService.SubscribeAsync(
            "reader@example.com",
            NullLogger.Instance,
            environment,
            CancellationToken.None);

        Assert.Null(firstResult);
        Assert.Equal("This email is already subscribed.", duplicateResult);
        Assert.Equal(["Reader@example.com"], File.ReadAllLines(root.SubscriptionsPath));
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(true, "\n")]
    [InlineData(false, "\r")]
    public async Task SubscribeAsync_AppendsASeparateAddressInTheExistingEncoding(bool utf16, string ending)
    {
        using var root = TempContentRoot.Create();
        Directory.CreateDirectory(root.AppDataPath);
        var encoding = utf16 ? Encoding.Unicode : new UTF8Encoding(false);
        File.WriteAllText(root.SubscriptionsPath, "renée@example.com" + ending, encoding);

        var result = await NewsletterService.SubscribeAsync("next@example.com", NullLogger.Instance, new TestWebHostEnvironment(root.Path));

        Assert.Null(result);
        Assert.Equal(["renée@example.com", "next@example.com"], File.ReadAllLines(root.SubscriptionsPath, encoding));
    }

    [Fact]
    public async Task UnsubscribeAsync_RemovesMatchingEmailCaseInsensitiveAndTrimsRemainingLines()
    {
        using var root = TempContentRoot.Create();
        Directory.CreateDirectory(root.AppDataPath);
        File.WriteAllLines(root.SubscriptionsPath, [" Remove@example.com ", " Keep@example.com ", "", "remove@example.com"]);
        var environment = new TestWebHostEnvironment(root.Path);

        var result = await NewsletterService.UnsubscribeAsync(
            "remove@example.com",
            NullLogger.Instance,
            environment,
            CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(["Keep@example.com"], File.ReadAllLines(root.SubscriptionsPath));
    }

    [Fact]
    public async Task ConcurrentUpdatesKeepDistinctSignupsAndRemoveOnlyTheRequestedAddresses()
    {
        using var root = TempContentRoot.Create();
        Directory.CreateDirectory(root.AppDataPath);
        var environment = new TestWebHostEnvironment(root.Path);
        var existing = Enumerable.Range(1, 8).Select(i => $"old{i}@example.com").ToArray();
        var additions = Enumerable.Range(1, 8).Select(i => $"new{i}@example.com").ToArray();
        File.WriteAllLines(root.SubscriptionsPath, [.. existing, "keep@example.com"]);

        var results = await Task.WhenAll(
            additions.Select(email => NewsletterService.SubscribeAsync(email, NullLogger.Instance, environment))
                .Concat(existing.Select(email => NewsletterService.UnsubscribeAsync(email, NullLogger.Instance, environment)))
                .Append(NewsletterService.SubscribeAsync("NEW1@example.com", NullLogger.Instance, environment)));

        Assert.Equal("This email is already subscribed.", Assert.Single(results, result => result is not null));
        Assert.Equal(additions.Append("keep@example.com").Order(StringComparer.OrdinalIgnoreCase),
            File.ReadAllLines(root.SubscriptionsPath).Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnsubscribeAsync_LeavesAnUnchangedListByteForByteIntact()
    {
        using var root = TempContentRoot.Create();
        Directory.CreateDirectory(root.AppDataPath);
        File.WriteAllText(root.SubscriptionsPath, " Keep@example.com \r\n\r\nrenée@example.com", Encoding.Unicode);
        var original = File.ReadAllBytes(root.SubscriptionsPath);

        var result = await NewsletterService.UnsubscribeAsync(
            "absent@example.com", NullLogger.Instance, new TestWebHostEnvironment(root.Path));

        Assert.Null(result);
        Assert.Equal(original, File.ReadAllBytes(root.SubscriptionsPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdatesPreserveAnOpenBackupAndPublishTheCompleteListInItsOriginalEncoding(bool subscribe)
    {
        using var root = TempContentRoot.Create();
        Directory.CreateDirectory(root.AppDataPath);
        var environment = new TestWebHostEnvironment(root.Path);
        var encoding = Encoding.Unicode;
        File.WriteAllText(root.SubscriptionsPath, "renée@example.com\r\nOld@example.com", encoding);
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(root.SubscriptionsPath, mode);
        var original = File.ReadAllBytes(root.SubscriptionsPath);
        // RecoveryBackupService may already be copying the list when a request arrives.
        using var backup = new FileStream(root.SubscriptionsPath, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete);

        var result = subscribe
            ? await NewsletterService.SubscribeAsync("new@example.com", NullLogger.Instance, environment)
            : await NewsletterService.UnsubscribeAsync("old@example.com", NullLogger.Instance, environment);

        Assert.Null(result);
        using var snapshot = new MemoryStream();
        backup.CopyTo(snapshot);
        Assert.Equal(original, snapshot.ToArray());
        if (!OperatingSystem.IsWindows())
            Assert.Equal(mode, File.GetUnixFileMode(root.SubscriptionsPath));
        Assert.True(File.ReadAllBytes(root.SubscriptionsPath).AsSpan().StartsWith(encoding.Preamble));
        string[] expected = subscribe
            ? ["renée@example.com", "Old@example.com", "new@example.com"]
            : ["renée@example.com"];
        Assert.Equal(expected, File.ReadAllLines(root.SubscriptionsPath));
        Assert.Equal(root.SubscriptionsPath, Assert.Single(Directory.EnumerateFiles(root.AppDataPath)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanceledUpdatesLeaveTheExistingListAlone(bool subscribe)
    {
        using var root = TempContentRoot.Create();
        Directory.CreateDirectory(root.AppDataPath);
        var environment = new TestWebHostEnvironment(root.Path);
        File.WriteAllText(root.SubscriptionsPath, "old@example.com");
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => subscribe
            ? NewsletterService.SubscribeAsync("new@example.com", NullLogger.Instance, environment, stop.Token)
            : NewsletterService.UnsubscribeAsync("old@example.com", NullLogger.Instance, environment, stop.Token));
        Assert.Equal("old@example.com", File.ReadAllText(root.SubscriptionsPath));
    }

    [Fact]
    public async Task UnsubscribeAsync_SucceedsWhenSubscriptionFileDoesNotExist()
    {
        using var root = TempContentRoot.Create();
        var environment = new TestWebHostEnvironment(root.Path);

        var result = await NewsletterService.UnsubscribeAsync(
            "missing@example.com",
            NullLogger.Instance,
            environment,
            CancellationToken.None);

        Assert.Null(result);
        Assert.False(File.Exists(root.SubscriptionsPath));
    }

    private sealed class TempContentRoot : IDisposable
    {
        private TempContentRoot(string path)
        {
            Path = path;
            AppDataPath = System.IO.Path.Combine(path, "AppData");
            SubscriptionsPath = System.IO.Path.Combine(AppDataPath, "subscriptions.txt");
        }

        public string Path { get; }
        public string AppDataPath { get; }
        public string SubscriptionsPath { get; }

        public static TempContentRoot Create()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lwc-newsletter-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return new TempContentRoot(path);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    private sealed class TestWebHostEnvironment(string rootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "LongevityWorldCup.Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = rootPath;
        public string EnvironmentName { get; set; } = "Test";
        public string WebRootPath { get; set; } = rootPath;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
