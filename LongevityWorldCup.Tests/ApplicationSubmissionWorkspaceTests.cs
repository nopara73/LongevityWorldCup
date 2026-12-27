using LongevityWorldCup.Website.Business;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class ApplicationSubmissionWorkspaceTests
{
    [Fact]
    public void WorkspacesAreUniqueAndRemovedOnDispose()
    {
        string firstPath;
        string secondPath;

        using (var first = ApplicationSubmissionWorkspace.Create())
        using (var second = ApplicationSubmissionWorkspace.Create())
        {
            firstPath = first.RootPath;
            secondPath = second.RootPath;

            Assert.NotEqual(firstPath, secondPath);
            Assert.True(Directory.Exists(firstPath));
            Assert.True(Directory.Exists(secondPath));
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(firstPath));

            File.WriteAllText(Path.Combine(firstPath, "proof_1.png"), "first");
            File.WriteAllText(Path.Combine(secondPath, "proof_1.png"), "second");
        }

        Assert.False(Directory.Exists(firstPath));
        Assert.False(Directory.Exists(secondPath));
    }

    [Fact]
    public async Task CanceledCopyLeavesNoArchiveAndCanBeRetriedWithoutReplacingTheResult()
    {
        using var workspace = ApplicationSubmissionWorkspace.Create();
        var archive = Path.Combine(workspace.RootPath, "submission.zip");
        using var stop = new CancellationTokenSource();
        using var interrupted = new InterruptedCopy(archive, stop);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PrivateFiles.CopyNewAsync(interrupted, archive, stop.Token));
        Assert.Empty(Directory.EnumerateFiles(workspace.RootPath));

        byte[] payload = [1, 2, 3];
        using var retry = new MemoryStream(payload);
        await PrivateFiles.CopyNewAsync(retry, archive, default);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(archive));

        using var collision = new MemoryStream([4, 5]);
        await Assert.ThrowsAsync<IOException>(() => PrivateFiles.CopyNewAsync(collision, archive, default));
        Assert.Equal(archive, Assert.Single(Directory.EnumerateFiles(workspace.RootPath)));
        Assert.Equal(payload, await File.ReadAllBytesAsync(archive));
    }

    private sealed class InterruptedCopy(string archive, CancellationTokenSource stop) : MemoryStream
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken ct)
        {
            await destination.WriteAsync(new byte[] { 1, 2 }, ct);
            Assert.False(File.Exists(archive));
            stop.Cancel();
            ct.ThrowIfCancellationRequested();
        }
    }
}
