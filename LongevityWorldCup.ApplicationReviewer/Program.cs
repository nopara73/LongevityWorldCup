using LongevityWorldCup.Website.Business;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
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

    internal static bool TryApplyApplication(string solutionRoot, string zip, string athleteFolder,
        out string? reason, TextWriter? notices = null)
    {
        // Validate in staging before publishing any file, even if proofs come first in the ZIP.
        var tempDir = CreateTempDirectory(solutionRoot);
        try
        {
            var incomingPath = Path.Combine(tempDir, "athlete.json");
            JObject incoming;
            try
            {
                ZipFile.ExtractToDirectory(zip, tempDir);
                if (!File.Exists(incomingPath))
                {
                    reason = "Missing athlete.json.";
                    return false;
                }
                incoming = JObject.Parse(File.ReadAllText(incomingPath));
            }
            catch (InvalidDataException)
            {
                reason = "Unreadable application ZIP.";
                return false;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                reason = "Unreadable athlete.json.";
                return false;
            }

            var approvedPath = Path.Combine(athleteFolder, "athlete.json");
            var existingFolder = Directory.Exists(athleteFolder);
            var approved = File.Exists(approvedPath) ? JObject.Parse(File.ReadAllText(approvedPath)) : null;
            var previous = incoming["Biomarkers"] is JArray { Count: > 0 }
                ? approved?["Biomarkers"]?.ToObject<Differential[]>() : null;
            reason = CheckDraws(incoming, previous);
            if (reason is not null) return false;

            if (approved is not null)
            {
                MergeAthlete(approved, incoming);
                File.WriteAllText(incomingPath, approved.ToString() + Environment.NewLine);
            }
            if (existingFolder)
                PublishStagedUpdate(tempDir, athleteFolder);
            else
                Directory.Move(tempDir, athleteFolder);

            File.Delete(zip);
            if (previous is { Length: > 0 })
                FlagPendingUpdates(PendingRoot(solutionRoot), Path.GetFileName(athleteFolder) + ".zip",
                    previous, approved!["Biomarkers"]!.ToObject<Differential[]>()!, notices ?? Console.Out);
            return true;
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed record Differential(string? Date, double? LymPc, double? NeutrophilPc, double? MonocytePc);

    private static void FlagPendingUpdates(string root, string name, Differential[] previous,
        Differential[] current, TextWriter notices)
    {
        if (!Directory.Exists(root)) return;
        foreach (var directory in new DirectoryInfo(root).EnumerateDirectories())
        {
            if (!Guid.TryParseExact(directory.Name, "N", out _) || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                continue;
            var path = Path.Combine(directory.FullName, name);
            if (!File.Exists(path)) continue;
            try
            {
                // Read only the measurements. A passing total still needs a person to review the proof.
                using var archive = ZipFile.OpenRead(path);
                var entry = archive.GetEntry("athlete.json") ?? throw new InvalidDataException();
                using var reader = new StreamReader(entry.Open());
                var pending = JObject.Parse(reader.ReadToEnd());
                if (CheckDraws(pending, previous) is not null && CheckDraws(pending, current) is null)
                    notices.WriteLine($"WBC check passed. Pending update ready for manual review — {path}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Newtonsoft.Json.JsonException)
            {
                notices.WriteLine($"Could not check pending update — {path}");
            }
        }
    }

    private static string? CheckDraws(JObject incoming, Differential[]? approved)
    {
        if (incoming["Biomarkers"] is null or { Type: JTokenType.Null } or JArray { Count: 0 }) return null;
        if (incoming["Biomarkers"] is not JArray panels) return "Invalid biomarker records.";
        Differential[] submitted;
        try { submitted = panels.ToObject<Differential[]>()!; }
        catch (Newtonsoft.Json.JsonException) { return "Invalid biomarker records."; }
        if (submitted.Any(panel => !BloodDrawRules.HasDate(panel?.Date)))
            return "Missing or invalid blood draw date.";

        // Another partial result may have been approved since this ZIP was submitted.
        var draws = BloodDrawRules.ForSubmission(submitted, approved,
            panel => panel.Date, (prior, next) => new Differential(next.Date, next.LymPc ?? prior.LymPc,
                next.NeutrophilPc ?? prior.NeutrophilPc, next.MonocytePc ?? prior.MonocytePc));
        var conflict = draws.FirstOrDefault(draw =>
            BloodDrawRules.HasExcessDifferentials(draw.LymPc, draw.NeutrophilPc, draw.MonocytePc));
        return conflict is null ? null : $"Combined total exceeds 100% of WBC for {conflict.Date}.";
    }

    private static void MergeAthlete(JObject approved, JObject incoming)
    {
        // Keep each submitted panel with its original measurements for proof review.
        var panels = incoming["Biomarkers"] as JArray;
        incoming.Remove("Biomarkers");
        approved.Merge(incoming, new JsonMergeSettings
        {
            MergeArrayHandling = MergeArrayHandling.Replace,
            MergeNullValueHandling = MergeNullValueHandling.Merge
        });
        if (panels is null) return;
        var history = approved["Biomarkers"] as JArray ?? new JArray();
        foreach (var item in panels)
            history.Add(item);
        approved["Biomarkers"] = history;
    }

    private static int? ProofNumber(string path)
    {
        var match = Regex.Match(Path.GetFileName(path), @"^proof_(\d+)\..+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success && int.TryParse(match.Groups[1].ValueSpan, out var number) ? number : null;
    }

    private static void PublishStagedUpdate(string tempDir, string athleteFolder)
    {
        var currentMaxProof = Directory.EnumerateFiles(athleteFolder).Select(ProofNumber).Max() ?? 0;
        // The archive and the file system can enumerate pages in different orders.
        // Preserve the submitted sequence when appending to existing evidence.
        var athleteJson = Path.Combine(tempDir, "athlete.json");
        var athleteFolderName = Path.GetFileName(athleteFolder);
        var files = Directory.EnumerateFiles(tempDir, "*", SearchOption.AllDirectories)
            .Select(path => (Path: path, Page: ProofNumber(path)))
            .OrderBy(item => item.Path == athleteJson) // Publish the new measurements after their proofs.
            .ThenBy(item => item.Page ?? int.MaxValue)
            .ThenBy(item => item.Path, StringComparer.Ordinal);

        foreach (var (file, page) in files)
        {
            if (page.HasValue)
            {
                currentMaxProof = checked(currentMaxProof + 1);
                var proof = $"proof_{currentMaxProof}{Path.GetExtension(file)}";
                PublishFileAtomically(file, Path.Combine(athleteFolder, proof), overwrite: false);
                continue;
            }

            var destination = Path.Combine(athleteFolder, Path.GetRelativePath(tempDir, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            PublishFileAtomically(file, destination, overwrite: true);

            if (string.Equals(Path.GetFileNameWithoutExtension(file), athleteFolderName, StringComparison.OrdinalIgnoreCase)
                && ProfileImageExtensions.Contains(Path.GetExtension(file)))
                DeleteObsoleteProfileImages(athleteFolder, athleteFolderName, destination);
        }
    }

    private static void PublishFileAtomically(string sourcePath, string destinationPath, bool overwrite)
    {
        var destinationDirectory = Path.GetDirectoryName(destinationPath)!;
        var pendingPath = Path.Combine(
            destinationDirectory,
            $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(sourcePath, pendingPath, overwrite: false);
            File.SetLastWriteTimeUtc(pendingPath, DateTime.UtcNow);
            RetryFileMutation(() => File.Move(pendingPath, destinationPath, overwrite));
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

    private static string CreateTempDirectory(string solutionRoot)
    {
        // Stage outside wwwroot on the checkout volume so new athlete directories
        // can be renamed into place even when the system temp folder is on another drive.
        var path = Path.Combine(solutionRoot, ".artifacts", "athlete-review", Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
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
