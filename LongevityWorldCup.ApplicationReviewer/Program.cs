using LongevityWorldCup.Website.Business;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LongevityWorldCup.ApplicationReviewer;

internal class Program
{
    private static readonly TimeSpan AthleteReloadTimeout = TimeSpan.FromSeconds(15);
    private static readonly HashSet<string> ProfileImageExtensions =
        new([".webp", ".png", ".jpg", ".jpeg"], StringComparer.OrdinalIgnoreCase);

    private static async Task Main(string[] args)
    {
        if (args.Length != 0 && !args.SequenceEqual(new[] { "--preview-only" }))
            throw new ArgumentException("Usage: ApplicationReviewer [--preview-only]");
        // get back up to your solution folder
        var solutionRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        // now point at the Website's wwwroot/athletes folder

        // -- ensure the Website is up --
        var serverUrl = "https://localhost:7080";
        var configuration = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
        await WebsitePreview.EnsureReadyAsync(solutionRoot, new Uri(serverUrl), configuration);
        if (args.Length != 0) return;

        // -- now proceed to unzip & open URLs as before --
        var athletesFolder = Path.Combine(solutionRoot,
                                 "LongevityWorldCup.Website",
                                 "wwwroot",
                                 "athletes");

        // grab only .zip files
        var zipFiles = Directory.GetFiles(athletesFolder, "*.zip");

        // if none, report and bail out
        if (zipFiles.Length == 0)
        {
            Console.WriteLine($"No zip files found in {athletesFolder}");
        }
        else
        {
            foreach (var zip in zipFiles)
            {
                Console.WriteLine(zip);

                // determine destination folder
                var folderName = Path.GetFileNameWithoutExtension(zip);
                var athleteFolder = Path.Combine(athletesFolder, folderName);

                // build URL (underscores → dashes) and open in default browser
                var key = folderName.Replace('_', '-');
                var url = $"https://localhost:7080/athlete/{key}";

                if (!TryApplyApplication(solutionRoot, zip, athleteFolder, out var reason))
                {
                    var pending = MoveToPending(solutionRoot, zip);
                    Console.Error.WriteLine($"Application remains pending. {reason} Original ZIP: {pending}");
                    Environment.ExitCode = 1;
                    continue;
                }

                var expectedProfileImageId = GetActiveProfileImageId(athleteFolder);
                WaitForAthleteVisible(
                    serverUrl,
                    folderName,
                    expectedProfileImageId,
                    AthleteReloadTimeout);

                // open in Chrome incognito to ensure no browser caching bs messes things up
                Process.Start(new ProcessStartInfo
                {
                    FileName = "chrome",
                    Arguments = $"--incognito {url}",
                    UseShellExecute = true
                });

                // open the extracted folder in Explorer/Finder
                Process.Start(new ProcessStartInfo { FileName = athleteFolder, UseShellExecute = true });
            }
        }
    }

    private static string PendingRoot(string solutionRoot) =>
        Path.Combine(solutionRoot, ".artifacts", "pending-athlete-updates");

    internal static string MoveToPending(string solutionRoot, string zip)
    {
        // Keep unapproved proofs outside wwwroot. A correction may have the same ZIP name.
        var directory = Path.Combine(PendingRoot(solutionRoot), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Path.GetFileName(zip));
        File.Move(zip, path);
        return path;
    }

    private sealed record Correction(IReadOnlySet<string> Dates, int PanelCount);

    internal static bool TryApplyApplication(string solutionRoot, string zip, string athleteFolder, out string? reason)
    {
        if (!TryApplyOne(zip, athleteFolder, out reason, out var correction)) return false;
        if (correction is { Dates.Count: > 0 })
            RecheckPending(PendingRoot(solutionRoot), athleteFolder, correction);
        return true;
    }

    private static string HistoryIndexPath(string zip) => Path.Combine(Path.GetDirectoryName(zip)!, "before-correction.txt");

    // Keep the first correction after the held report, even across separate review
    // runs. Other releases can shift its index. Match the record without saving labs.
    private static int FindCorrection(string zip, JArray history, Correction correction)
    {
        static string Fingerprint(JToken panel) => Convert.ToHexString(SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(panel.ToString(Newtonsoft.Json.Formatting.None))));

        var path = HistoryIndexPath(zip);
        if (!File.Exists(path))
        {
            var index = history.Count - correction.PanelCount;
            if (index < 0) throw new InvalidDataException("Missing correction.");
            File.WriteAllLines(path, [index.ToString(), Fingerprint(history[index])]);
            return index;
        }

        var saved = File.ReadAllLines(path);
        if (saved.Length == 2 && int.TryParse(saved[0], out var start) && start >= 0)
        {
            for (var i = start; i < history.Count; i++)
                if (Fingerprint(history[i]) == saved[1]) return i;
        }
        throw new InvalidDataException("Cannot locate the original correction.");
    }

    private static SubmissionStamp ReadStamp(ZipArchiveEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.Comment) &&
            JsonSerializer.Deserialize<SubmissionStamp>(entry.Comment) is { SubmittedAtUtc: var time } stamp &&
            time != default)
            return stamp;

        // Older packages have only a two-second ZIP timestamp. The server wrote
        // UTC wall time, but ZIP readers attach the reviewing machine's offset.
        return new SubmissionStamp(new DateTimeOffset(entry.LastWriteTime.DateTime, TimeSpan.Zero), "");
    }

    private static List<string> PendingInSubmissionOrder(string pendingRoot, string name)
    {
        var submissions = new List<(string Zip, SubmissionStamp Stamp)>();
        foreach (var dir in new DirectoryInfo(pendingRoot).EnumerateDirectories())
        {
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint) || !Guid.TryParseExact(dir.Name, "N", out _)) continue;
            var path = Path.Combine(dir.FullName, name);
            if (!File.Exists(path)) continue;
            try
            {
                using var archive = ZipFile.OpenRead(path);
                var entry = archive.GetEntry("athlete.json") ?? throw new InvalidDataException("Missing athlete.json.");
                submissions.Add((path, ReadStamp(entry)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                Console.Error.WriteLine($"Could not read pending update. Original ZIP: {path}");
            }
        }

        // Only read proof bytes to break ties with missing or reused submission IDs.
        static string Digest(string path)
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(file));
        }

        return submissions.GroupBy(item => item.Stamp, item => item.Zip)
            .OrderBy(group => group.Key.SubmittedAtUtc)
            .ThenBy(group => group.Key.SubmissionId, StringComparer.Ordinal)
            .SelectMany(group => group.Count() == 1 ? group.AsEnumerable() : group.OrderBy(Digest, StringComparer.Ordinal))
            .ToList();
    }

    private static void RecheckPending(string pendingRoot, string athleteFolder, Correction correction)
    {
        if (!Directory.Exists(pendingRoot)) return;
        var name = Path.GetFileName(athleteFolder) + ".zip";
        var candidates = PendingInSubmissionOrder(pendingRoot, name);

        // A successful approval can make an older report fit. Give it priority
        // again before considering any newer reports against the changed history.
        var index = 0;
        while (index < candidates.Count)
        {
            var pending = candidates[index];
            if (!TryApplyOne(pending, athleteFolder, out var reason, out _, correction))
            {
                if (reason is null) candidates.RemoveAt(index); // Unrelated date or unreadable archive.
                else index++;
                continue;
            }
            Console.WriteLine($"Automatically approved {pending}");
            candidates.RemoveAt(index);
            index = 0;
            var directory = Path.GetDirectoryName(pending)!;
            File.Delete(HistoryIndexPath(pending));
            if (!Directory.EnumerateFileSystemEntries(directory).Any())
                Directory.Delete(directory);
        }
        foreach (var pending in candidates)
            Console.Error.WriteLine($"Update remains pending. Original ZIP: {pending}");
    }

    private static bool TryApplyOne(string zip, string athleteFolder, out string? reason,
        out Correction? applied, Correction? correction = null)
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var existingFolder = Directory.Exists(athleteFolder);
            if (!TryStage(zip, athleteFolder, tempDir, correction, out reason, out applied)) return false;
            if (existingFolder)
                PublishStagedUpdate(tempDir, athleteFolder, resultsOnly: correction is not null);
            else
                Directory.Move(tempDir, athleteFolder);

            File.Delete(zip);
            return true;
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static bool TryStage(string zip, string athleteFolder, string tempDir,
        Correction? correction, out string? reason, out Correction? applied)
    {
        reason = null;
        applied = null;
        try
        {
            // Match the date and validate every panel before extracting any proofs.
            using var archive = ZipFile.OpenRead(zip);
            var entry = archive.GetEntry("athlete.json") ?? throw new InvalidDataException("Missing athlete.json.");
            JObject incoming;
            using (var reader = new StreamReader(entry.Open()))
                incoming = JObject.Parse(reader.ReadToEnd());
            var dates = (incoming["Biomarkers"] as JArray)?.OfType<JObject>()
                .Select(panel => panel.Value<string>("Date")).OfType<string>().ToHashSet(StringComparer.Ordinal) ?? [];
            if (correction is not null && !dates.Overlaps(correction.Dates)) return false;

            var approvedPath = Path.Combine(athleteFolder, "athlete.json");
            var approved = File.Exists(approvedPath) ? JObject.Parse(File.ReadAllText(approvedPath)) : null;
            var history = approved?["Biomarkers"] as JArray ?? [];
            var index = correction is null ? history.Count : FindCorrection(zip, history, correction);
            reason = CheckDraws(incoming, approved, index);
            if (reason is not null) return false;
            applied = new Correction(dates, (incoming["Biomarkers"] as JArray)?.Count ?? 0);
            archive.ExtractToDirectory(tempDir);
            if (approved is not null)
            {
                MergeAthlete(approved, incoming, index, resultsOnly: correction is not null);
                File.WriteAllText(Path.Combine(tempDir, "athlete.json"), approved.ToString() + Environment.NewLine);
            }
            return true;
        }
        catch (Exception ex) when (correction is not null &&
            ex is IOException or UnauthorizedAccessException or InvalidDataException or Newtonsoft.Json.JsonException)
        {
            // Keep unreadable archives private without interrupting unrelated approvals.
            Console.Error.WriteLine($"Could not read pending update. Original ZIP: {zip}");
            return false;
        }
    }

    private sealed record Differential(string? Date, double? LymPc, double? NeutrophilPc, double? MonocytePc);

    private static string? CheckDraws(JObject incoming, JObject? approved, int index)
    {
        if (incoming["Biomarkers"] is null or { Type: JTokenType.Null } or JArray { Count: 0 }) return null;
        if (incoming["Biomarkers"] is not JArray panels) return "Invalid biomarker records.";
        var submitted = panels.ToObject<Differential[]>()!;
        if (submitted.Any(panel => !BloodDrawRules.HasDate(panel?.Date)))
            return "Missing or invalid blood draw date.";

        // Validate the same order we will publish. Later corrections take precedence
        // over an older held report, even if both supplied the same marker.
        var history = approved?["Biomarkers"]?.ToObject<Differential[]>() ?? [];
        var draws = BloodDrawRules.ForSubmission([.. submitted, .. history.Skip(index)], history.Take(index),
            panel => panel.Date, (prior, next) => new Differential(next.Date, next.LymPc ?? prior.LymPc,
                next.NeutrophilPc ?? prior.NeutrophilPc, next.MonocytePc ?? prior.MonocytePc));
        var conflict = draws.Take(submitted.Length).FirstOrDefault(draw =>
            BloodDrawRules.HasExcessDifferentials(draw.LymPc, draw.NeutrophilPc, draw.MonocytePc));
        return conflict is null ? null : $"Combined total exceeds 100% of WBC for {conflict.Date}.";
    }

    private static void MergeAthlete(JObject approved, JObject incoming, int index, bool resultsOnly)
    {
        // Keep each submitted panel with its original measurements for proof review.
        var panels = incoming["Biomarkers"] as JArray;
        incoming.Remove("Biomarkers");
        // An older report must not roll back the current profile or display name.
        if (!resultsOnly)
        {
            approved.Merge(incoming, new JsonMergeSettings
            {
                MergeArrayHandling = MergeArrayHandling.Replace,
                MergeNullValueHandling = MergeNullValueHandling.Merge
            });
        }
        if (panels is null) return;
        var history = approved["Biomarkers"] as JArray ?? new JArray();
        foreach (var item in panels)
            history.Insert(index++, item);
        approved["Biomarkers"] = history;
    }

    private static void PublishStagedUpdate(string tempDir, string athleteFolder, bool resultsOnly)
    {
        // determine current highest proof index
        var proofFiles = Directory.GetFiles(athleteFolder, "proof_*.*", SearchOption.TopDirectoryOnly);
        int currentMaxProof = 0;
        foreach (var proof in proofFiles)
        {
            var m = Regex.Match(Path.GetFileName(proof), @"^proof_(\d+)\.");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var idx) && idx > currentMaxProof)
                currentMaxProof = idx;
        }

        // merge extracted files
        foreach (var file in Directory.EnumerateFiles(tempDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(tempDir, file);
            var destPath = Path.Combine(athleteFolder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            var fileName = Path.GetFileName(file);

            if (Regex.IsMatch(fileName, @"^proof_\d+\..+", RegexOptions.IgnoreCase))
            {
                var ext = Path.GetExtension(fileName);
                currentMaxProof++;
                var newProofName = $"proof_{currentMaxProof}{ext}";
                File.Copy(file, Path.Combine(athleteFolder, newProofName));
            }
            else if (!resultsOnly || relative == "athlete.json")
            {
                var athleteFolderName = Path.GetFileName(athleteFolder);
                if (string.Equals(Path.GetFileNameWithoutExtension(fileName), athleteFolderName, StringComparison.OrdinalIgnoreCase) &&
                    ProfileImageExtensions.Contains(Path.GetExtension(fileName)))
                {
                    PublishProfileImageAtomically(file, destPath);
                    DeleteObsoleteProfileImages(athleteFolder, athleteFolderName, destPath);
                }
                else
                {
                    File.Copy(file, destPath, overwrite: true);
                }
            }
        }
    }

    private static void PublishProfileImageAtomically(string sourcePath, string destinationPath)
    {
        var destinationDirectory = Path.GetDirectoryName(destinationPath)!;
        var pendingPath = Path.Combine(
            destinationDirectory,
            $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(sourcePath, pendingPath, overwrite: false);
            File.SetLastWriteTimeUtc(pendingPath, DateTime.UtcNow);
            RetryFileMutation(() => File.Move(pendingPath, destinationPath, overwrite: true));
        }
        finally
        {
            if (File.Exists(pendingPath))
                File.Delete(pendingPath);
        }
    }

    private static void DeleteObsoleteProfileImages(
        string athleteFolder,
        string athleteFolderName,
        string activeProfilePath)
    {
        foreach (var candidate in Directory.EnumerateFiles(
                     athleteFolder,
                     $"{athleteFolderName}.*",
                     SearchOption.TopDirectoryOnly))
        {
            if (string.Equals(candidate, activeProfilePath, StringComparison.OrdinalIgnoreCase) ||
                !ProfileImageExtensions.Contains(Path.GetExtension(candidate)))
            {
                continue;
            }

            RetryFileMutation(() => File.Delete(candidate));
        }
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

    private static string? GetActiveProfileImageId(string athleteFolder)
    {
        var folderName = Path.GetFileName(athleteFolder);
        var profilePath = Directory
            .EnumerateFiles(athleteFolder, $"{folderName}.*", SearchOption.TopDirectoryOnly)
            .Where(path => ProfileImageExtensions.Contains(Path.GetExtension(path)))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ThenBy(path => GetProfileImageExtensionPriority(Path.GetExtension(path)))
            .FirstOrDefault();
        if (profilePath is null)
            return null;

        using var stream = new FileStream(
            profilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static int GetProfileImageExtensionPriority(string extension)
        => extension.ToLowerInvariant() switch
        {
            ".webp" => 0,
            ".png" => 1,
            ".jpg" => 2,
            ".jpeg" => 3,
            _ => int.MaxValue
        };

    private static string CreateTempDirectory()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "LWC.ApplicationReviewer");
        Directory.CreateDirectory(tempRoot);
        var tempDir = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }

    private static void WaitForAthleteVisible(
        string serverUrl,
        string folderName,
        string? expectedProfileImageId,
        TimeSpan timeout)
    {
        var athleteSlug = folderName.Replace('-', '_');
        var deadline = DateTime.UtcNow + timeout;
        Exception? lastError = null;

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (IsAthleteVisible(serverUrl, athleteSlug, expectedProfileImageId))
                    return;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            Thread.Sleep(250);
        }

        var expectedDetail = expectedProfileImageId is null
            ? ""
            : $" with profile image {expectedProfileImageId}";
        var detail = lastError is null ? "" : $" Last error: {lastError.Message}";
        throw new TimeoutException(
            $"{athleteSlug} was not published{expectedDetail} through /api/data/athletes within {timeout.TotalSeconds:0} seconds.{detail}");
    }

    private static bool IsAthleteVisible(
        string serverUrl,
        string athleteSlug,
        string? expectedProfileImageId)
    {
        using var httpClient = new HttpClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{serverUrl.TrimEnd('/')}/api/data/athletes?review={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        request.Headers.Pragma.ParseAdd("no-cache");

        using var response = httpClient.Send(request);
        if (!response.IsSuccessStatusCode)
            return false;

        var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (JsonNode.Parse(body) is not JsonArray athletes)
            return false;

        var athlete = athletes
            .OfType<JsonObject>()
            .FirstOrDefault(candidate =>
                string.Equals(
                    candidate["AthleteSlug"]?.GetValue<string>(),
                    athleteSlug,
                    StringComparison.OrdinalIgnoreCase));
        if (athlete is null)
            return false;

        return expectedProfileImageId is null ||
               string.Equals(
                   athlete["ProfileImageId"]?.GetValue<string>(),
                   expectedProfileImageId,
                   StringComparison.Ordinal);
    }
}
