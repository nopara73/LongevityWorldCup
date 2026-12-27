using LongevityWorldCup.Website.Business;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace LongevityWorldCup.ApplicationReviewer;

internal static class WebsitePreview
{
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(45);

    internal static ProcessStartInfo CreateBuildStartInfo(string solutionRoot, string configuration)
    {
        var websiteProject = Path.Combine(solutionRoot, "LongevityWorldCup.Website");
        return new ProcessStartInfo("dotnet")
        {
            ArgumentList = { "build", websiteProject, "--configuration", configuration },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = websiteProject
        };
    }

    internal static ProcessStartInfo CreateServerStartInfo(string solutionRoot, string configuration)
    {
        var websiteProject = Path.Combine(solutionRoot, "LongevityWorldCup.Website");
        return new ProcessStartInfo("dotnet")
        {
            // Only used after the explicit build succeeds, in the same configuration.
            ArgumentList = { "run", "--project", websiteProject, "--configuration", configuration,
                "--launch-profile", "https", "--no-build", "--no-restore" },
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = websiteProject
        };
    }

    internal static async Task EnsureReadyAsync(string solutionRoot, Uri serverUrl, string configuration)
    {
        var revision = await RepositoryFreshness.EnsureCurrentAsync(solutionRoot);
        // Rebuild even when a server exists: local source edits must not be silently ignored.
        // A locked stale build fails before extraction and can be restarted explicitly.
        await BuildAsync(solutionRoot, configuration);
        var afterBuild = await RepositoryFreshness.GitAsync(solutionRoot, "rev-parse", "HEAD");
        if (afterBuild.ExitCode != 0 || afterBuild.Output.Trim() != revision)
            throw InvalidPreview(serverUrl, "the checkout changed while building; rerun the reviewer");
        var assemblyPath = Path.Combine(solutionRoot, "LongevityWorldCup.Website", "bin", configuration,
            "net10.0", "LongevityWorldCup.Website.dll");
        using var assembly = File.OpenRead(assemblyPath);
        using var pe = new PEReader(assembly);
        var metadata = pe.GetMetadataReader();
        var moduleId = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        if (await IsListeningAsync(client, serverUrl))
        {
            // Never restart a server owned by somebody else, or accept a 200 from stale middleware.
            await ValidateIdentityAsync(client, serverUrl, solutionRoot, moduleId);
            await ValidateAsync(client, serverUrl, Path.Combine(solutionRoot, "LongevityWorldCup.Website", "wwwroot"));
            return;
        }

        Console.WriteLine($"Starting the verified {configuration} website preview...");
        using var server = Process.Start(CreateServerStartInfo(solutionRoot, configuration))
            ?? throw new InvalidOperationException("Could not start the website preview.");
        try
        {
            var elapsed = Stopwatch.StartNew();
            while (elapsed.Elapsed < StartupTimeout)
            {
                if (server.HasExited)
                    throw new InvalidOperationException($"Website preview exited during startup (exit code {server.ExitCode}). Run the website directly to inspect its startup logs.");

                if (await IsListeningAsync(client, serverUrl))
                {
                    await ValidateIdentityAsync(client, serverUrl, solutionRoot, moduleId);
                    await ValidateAsync(client, serverUrl, Path.Combine(solutionRoot, "LongevityWorldCup.Website", "wwwroot"));
                    return;
                }

                await Task.Delay(500);
            }

            throw new TimeoutException($"Website did not start at {serverUrl} within {StartupTimeout.TotalSeconds:0} seconds.");
        }
        catch
        {
            if (!server.HasExited)
                server.Kill(entireProcessTree: true);
            throw;
        }
    }

    internal sealed record PreviewIdentity(Guid ModuleVersionId, string ContentRoot, string? AthleteRevision = null);

    internal static async Task WaitForAthleteAsync(HttpClient client, string athleteFolder, TimeSpan timeout)
    {
        var slug = Path.GetFileName(athleteFolder).Replace('-', '_');
        var url = $"/api/local-preview?athlete={Uri.EscapeDataString(slug)}";
        var json = await File.ReadAllTextAsync(Path.Combine(athleteFolder, "athlete.json"));
        var expected = AthleteFiles.PreviewRevision(json, GetActiveProfileImageId(athleteFolder), AthleteFiles.ProofUrls(athleteFolder));
        using var deadline = new CancellationTokenSource(timeout);
        Exception? lastError = null;
        try
        {
            while (true)
            {
                try
                {
                    var preview = await client.GetFromJsonAsync<PreviewIdentity>(url, deadline.Token);
                    if (preview?.AthleteRevision == expected) return;
                    lastError = null;
                }
                catch (Exception error) when (error is HttpRequestException or System.Text.Json.JsonException)
                {
                    lastError = error;
                }

                await Task.Delay(250, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"The preview did not publish the reviewed files for {slug} within {timeout.TotalSeconds:0} seconds.", lastError);
        }
    }

    private static string? GetActiveProfileImageId(string athleteFolder)
    {
        var profilePath = AthleteFiles.ProfileImage(athleteFolder);
        if (profilePath is null)
            return null;

        using var stream = new FileStream(
            profilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    internal static async Task ValidateIdentityAsync(HttpClient client, Uri serverUrl, string solutionRoot, Guid moduleId)
    {
        PreviewIdentity? identity;
        try { identity = await client.GetFromJsonAsync<PreviewIdentity>(new Uri(serverUrl, "/api/local-preview")); }
        catch (Exception error) when (error is HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            throw InvalidPreview(serverUrl, "the running server cannot identify its build; it may be outdated");
        }
        var expectedRoot = Path.GetFullPath(Path.Combine(solutionRoot, "LongevityWorldCup.Website"));
        if (identity is null || identity.ModuleVersionId != moduleId ||
            !string.Equals(identity.ContentRoot, expectedRoot,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw InvalidPreview(serverUrl, "the running server is from another checkout or an outdated build");
        Console.WriteLine($"Verified running preview build {moduleId} at {expectedRoot}.");
    }

    private static async Task BuildAsync(string solutionRoot, string configuration)
    {
        using var build = Process.Start(CreateBuildStartInfo(solutionRoot, configuration))
            ?? throw new InvalidOperationException("Could not start the website build.");
        var stdout = build.StandardOutput.BaseStream.CopyToAsync(Console.OpenStandardOutput());
        var stderr = build.StandardError.BaseStream.CopyToAsync(Console.OpenStandardError());
        using var timeout = new CancellationTokenSource(BuildTimeout);
        try
        {
            await build.WaitForExitAsync(timeout.Token);
            await Task.WhenAll(stdout, stderr);
            if (build.ExitCode != 0)
                throw new InvalidOperationException($"Website build failed (exit code {build.ExitCode}). No application files have been processed. See the build output above; if a running preview locks the build, stop it and rerun the reviewer.");
        }
        catch
        {
            if (!build.HasExited)
                build.Kill(entireProcessTree: true);
            throw;
        }
    }

    internal static async Task ValidateAsync(HttpClient client, Uri serverUrl, string? webRoot = null)
    {
        using var page = await client.GetAsync(serverUrl);
        if (!page.IsSuccessStatusCode || page.Content.Headers.ContentType?.MediaType != "text/html")
            throw InvalidPreview(serverUrl, "the homepage is not a successful HTML response");

        var html = await page.Content.ReadAsStringAsync();
        if (Regex.IsMatch(html, @"\{\{ASSET_[A-Z0-9_]+\}\}"))
            throw InvalidPreview(serverUrl, "unresolved asset placeholders were returned by an outdated website build");

        var assets = Regex.Matches(html, """<(?:script|link)\b[^>]*?\b(?:src|href)\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)
            .Select(match => new Uri(serverUrl, WebUtility.HtmlDecode(match.Groups[1].Value)))
            .Where(uri => uri.GetLeftPart(UriPartial.Authority) == serverUrl.GetLeftPart(UriPartial.Authority))
            .Where(uri => uri.AbsolutePath.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                          uri.AbsolutePath.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .ToArray();
        if (!assets.Any(uri => uri.AbsolutePath.EndsWith(".css", StringComparison.OrdinalIgnoreCase)) ||
            !assets.Any(uri => uri.AbsolutePath.EndsWith(".js", StringComparison.OrdinalIgnoreCase)))
            throw InvalidPreview(serverUrl, "the homepage is missing its local stylesheets or scripts");

        foreach (var asset in assets)
        {
            using var response = await client.GetAsync(asset, HttpCompletionOption.ResponseHeadersRead);
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            var correctType = asset.AbsolutePath.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
                ? mediaType == "text/css"
                : mediaType is "text/javascript" or "application/javascript";
            if (!response.IsSuccessStatusCode || !correctType)
                throw InvalidPreview(serverUrl, $"{asset.AbsolutePath} is missing or has the wrong content type");
            if (webRoot is not null)
            {
                var root = Path.GetFullPath(webRoot) + Path.DirectorySeparatorChar;
                var file = Path.GetFullPath(Path.Combine(root, Uri.UnescapeDataString(asset.AbsolutePath).TrimStart('/')));
                if (!file.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                    || !File.Exists(file))
                    throw InvalidPreview(serverUrl, $"{asset.AbsolutePath} is not an asset in this checkout");
                var expected = SHA256.HashData(await File.ReadAllBytesAsync(file));
                var served = SHA256.HashData(await response.Content.ReadAsByteArrayAsync());
                var version = Regex.Match(asset.Query, @"(?:[?&])v=([^&]+)").Groups[1].Value;
                if (!expected.SequenceEqual(served) || version != Convert.ToHexString(expected)[..16].ToLowerInvariant())
                    throw InvalidPreview(serverUrl, $"{asset.AbsolutePath} has outdated contents or a stale cache version");
            }
        }
    }

    private static async Task<bool> IsListeningAsync(HttpClient client, Uri serverUrl)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, serverUrl);
            using var response = await client.SendAsync(request);
            return true;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) { return false; }
    }

    private static InvalidOperationException InvalidPreview(Uri serverUrl, string reason)
        => new($"Website preview at {serverUrl} is not ready: {reason}. Stop the existing local website and rerun ApplicationReviewer to rebuild it. No application files have been processed.");
}
