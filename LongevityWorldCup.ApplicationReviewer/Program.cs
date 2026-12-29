using LongevityWorldCup.Website.Business;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;

namespace LongevityWorldCup.ApplicationReviewer;

internal class Program
{
    private static readonly TimeSpan AthleteReloadTimeout = TimeSpan.FromSeconds(15);

    private static async Task Main(string[] args)
    {
        if (args.Length != 0 && !args.SequenceEqual(new[] { "--preview-only" }))
            throw new ArgumentException("Usage: ApplicationReviewer [--preview-only]");
        // get back up to your solution folder
        var solutionRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        // now point at the Website's wwwroot/athletes folder

        // -- ensure the Website is up --
        var serverUrl = new Uri("https://localhost:7080");
        var configuration = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
        await WebsitePreview.EnsureReadyAsync(solutionRoot, serverUrl, configuration);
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
            using var client = new HttpClient { BaseAddress = serverUrl };
            foreach (var zip in zipFiles)
            {
                Console.WriteLine(zip);

                // determine destination folder
                var folderName = Path.GetFileNameWithoutExtension(zip);
                var athleteFolder = Path.Combine(athletesFolder, folderName);

                // build URL (underscores → dashes) and open in default browser
                var key = folderName.Replace('_', '-');
                var url = new Uri(serverUrl, $"/athlete/{Uri.EscapeDataString(key)}");

                if (!TryApplyApplication(solutionRoot, zip, athleteFolder, out var reason))
                {
                    var pending = MoveToPending(solutionRoot, zip);
                    Console.Error.WriteLine($"Application remains pending. {reason} Original ZIP: {pending}");
                    Environment.ExitCode = 1;
                    continue;
                }

                await WebsitePreview.WaitForAthleteAsync(client, athleteFolder, AthleteReloadTimeout);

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
        var keepForRecovery = false;
        try
        {
            var update = new StagedAthleteUpdate(tempDir, athleteFolder);
            var incomingPath = Path.Combine(update.Incoming, "athlete.json");
            JObject incoming;
            try
            {
                ZipFile.ExtractToDirectory(zip, update.Incoming);
                if (!File.Exists(incomingPath))
                {
                    reason = "Missing athlete.json.";
                    return false;
                }
                incoming = ParseAthlete(File.ReadAllText(incomingPath));
            }
            catch (InvalidDataException)
            {
                reason = "Unreadable application ZIP.";
                return false;
            }
            catch (JsonException)
            {
                reason = "Unreadable athlete.json.";
                return false;
            }

            var destination = new DirectoryInfo(athleteFolder);
            var conflict = AthleteFiles.MatchingFolders(destination.Parent!.FullName, destination.Name)
                .FirstOrDefault(name => name != destination.Name);
            if (conflict is not null)
            {
                reason = $"Another folder ({conflict}) already uses this athlete's public URL.";
                return false;
            }

            var approvedPath = Path.Combine(athleteFolder, "athlete.json");
            var existingFolder = Directory.Exists(athleteFolder);
            var approved = File.Exists(approvedPath) ? ParseAthlete(File.ReadAllText(approvedPath)) : null;
            var previous = incoming["Biomarkers"] is JArray { Count: > 0 }
                ? approved?["Biomarkers"]?.ToObject<Differential[]>() : null;
            reason = CheckDraws(incoming, previous);
            if (reason is not null) return false;

            if (approved is not null)
            {
                MergeAthlete(approved, incoming);
                File.WriteAllText(incomingPath, approved.ToString() + Environment.NewLine);
            }
            try
            {
                update.Publish(zip, existingFolder);
            }
            catch (AggregateException)
            {
                // Stop if recovery itself failed. Leave the originals outside
                // wwwroot for manual recovery instead of deleting the staging area.
                keepForRecovery = true;
                throw;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or OverflowException)
            {
                reason = $"The athlete update could not be applied. {error.Message}";
                return false;
            }

            if (previous is { Length: > 0 })
                FlagPendingUpdates(PendingRoot(solutionRoot), Path.GetFileName(athleteFolder) + ".zip",
                    previous, approved!["Biomarkers"]!.ToObject<Differential[]>()!, notices ?? Console.Out);
            return true;
        }
        finally
        {
            if (!keepForRecovery && Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    // Do not convert report timestamps to the reviewer's time zone on
    // import or rewrite them when another field is approved.
    private static JObject ParseAthlete(string json) =>
        JsonConvert.DeserializeObject<JObject>(json, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None })
        ?? throw new JsonException("Missing athlete data.");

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
                var pending = ParseAthlete(reader.ReadToEnd());
                if (CheckDraws(pending, previous) is not null && CheckDraws(pending, current) is null)
                    notices.WriteLine($"WBC check passed. Pending update ready for manual review — {path}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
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
        catch (JsonException) { return "Invalid biomarker records."; }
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

    private static string CreateTempDirectory(string solutionRoot)
    {
        // Stage outside wwwroot on the checkout volume so new athlete directories
        // can be renamed into place even when the system temp folder is on another drive.
        var path = Path.Combine(solutionRoot, ".artifacts", "athlete-review", Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
