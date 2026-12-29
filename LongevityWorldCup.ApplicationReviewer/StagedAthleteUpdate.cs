using LongevityWorldCup.Website.Business;
using System.Text.RegularExpressions;

namespace LongevityWorldCup.ApplicationReviewer;

// Files in the staged directory and the athlete folder are on the same volume.
// Publish each file atomically for open readers, retaining prior versions until
// the entire package has been applied and the ZIP is no longer waiting for review.
internal sealed class StagedAthleteUpdate(string staging, string athleteFolder)
{
    private readonly Stack<Action> _undo = new();
    internal string Incoming { get; } = Path.Combine(staging, "incoming");

    internal void Publish(string zip, bool existingFolder)
    {
        try
        {
            if (existingFolder)
                PublishFiles();

            // Remove the ZIP from the inbox before the single rename that
            // publishes a new athlete. No failed cleanup can queue it again.
            var processed = Path.Combine(staging, "reviewed.zip");
            RetryFileMutation(() => File.Move(zip, processed));
            if (!existingFolder)
            {
                _undo.Push(() => File.Move(processed, zip));
                RetryFileMutation(() => Directory.Move(Incoming, athleteFolder));
            }
        }
        catch (Exception failure)
        {
            List<Exception> errors = [failure];
            while (_undo.TryPop(out var undo))
            {
                try { RetryFileMutation(undo); }
                catch (Exception error) { errors.Add(error); }
            }
            if (errors.Count > 1)
                throw new AggregateException($"Could not fully restore {athleteFolder}. Recovery files remain in {staging}.", errors);
            throw;
        }
    }

    private void PublishFiles()
    {
        var currentMaxProof = Directory.EnumerateFiles(athleteFolder).Select(ProofNumber).Max() ?? 0;
        var athleteJson = Path.Combine(Incoming, "athlete.json");
        var athleteFolderName = Path.GetFileName(athleteFolder);
        // Append evidence in numerical order and publish measurements last.
        var files = Directory.EnumerateFiles(Incoming, "*", SearchOption.AllDirectories)
            .Select(path => (Path: path, Page: ProofNumber(path)))
            .OrderBy(item => item.Path == athleteJson)
            .ThenBy(item => item.Page ?? int.MaxValue)
            .ThenBy(item => item.Path, StringComparer.Ordinal);

        foreach (var (file, page) in files)
        {
            if (page.HasValue)
            {
                currentMaxProof = checked(currentMaxProof + 1);
                var proof = $"proof_{currentMaxProof}{Path.GetExtension(file)}";
                PublishFile(file, Path.Combine(athleteFolder, proof), overwrite: false);
                continue;
            }

            var destination = Path.Combine(athleteFolder, Path.GetRelativePath(Incoming, file));
            EnsureDirectory(Path.GetDirectoryName(destination)!);
            PublishFile(file, destination, overwrite: true);

            if (AthleteFiles.IsProfileImage(file, athleteFolderName))
                RetireOtherPortraits(athleteFolderName, destination);
        }
    }

    private void EnsureDirectory(string directory)
    {
        if (Directory.Exists(directory)) return;
        EnsureDirectory(Path.GetDirectoryName(directory)!);
        Directory.CreateDirectory(directory);
        _undo.Push(() => Directory.Delete(directory));
    }

    private string BackupPath(string path)
    {
        var backup = Path.Combine(staging, $"step-{_undo.Count}", Path.GetRelativePath(athleteFolder, path));
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        return backup;
    }

    private void PublishFile(string source, string destination, bool overwrite)
    {
        var backup = overwrite && File.Exists(destination) ? BackupPath(destination) : null;
        var pending = Path.Combine(staging, $"{Guid.NewGuid():N}.tmp");
        File.Copy(source, pending);
        File.SetLastWriteTimeUtc(pending, DateTime.UtcNow);
        if (backup is null)
            RetryFileMutation(() => File.Move(pending, destination));
        else
            RetryFileMutation(() => File.Replace(pending, destination, backup));

        _undo.Push(() =>
        {
            // Do not overwrite a concurrent edit during recovery.
            if (!File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(destination)))
                throw new IOException($"File changed during review: {destination}");
            if (backup is null) File.Delete(destination);
            else File.Move(backup, destination, overwrite: true);
        });
    }

    private void RetireOtherPortraits(string athleteFolderName, string active)
    {
        foreach (var path in Directory.EnumerateFiles(athleteFolder, $"{athleteFolderName}.*"))
        {
            if (string.Equals(path, active, StringComparison.OrdinalIgnoreCase) ||
                !AthleteFiles.IsProfileImage(path, athleteFolderName))
                continue;

            var backup = BackupPath(path);
            RetryFileMutation(() => File.Move(path, backup));
            _undo.Push(() => File.Move(backup, path));
        }
    }

    private static int? ProofNumber(string path)
    {
        var match = Regex.Match(Path.GetFileName(path), @"^proof_(\d+)\..+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success && int.TryParse(match.Groups[1].ValueSpan, out var number) ? number : null;
    }

    private static void RetryFileMutation(Action mutation)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                mutation();
                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException) when (attempt < 5)
            {
                Thread.Sleep(50);
            }
        }
    }
}
