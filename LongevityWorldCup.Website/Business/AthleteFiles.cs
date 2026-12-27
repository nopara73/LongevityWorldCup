using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace LongevityWorldCup.Website.Business;

// Linked into ApplicationReviewer so a preview checks the same files the website publishes.
internal static class AthleteFiles
{
    internal static bool IsProfileImage(string path, string folderName) =>
        string.Equals(Path.GetFileNameWithoutExtension(path), folderName, StringComparison.OrdinalIgnoreCase) &&
        GetProfileImageExtensionPriority(Path.GetExtension(path)) != int.MaxValue;

    internal static string? ProfileImage(string folder)
    {
        var name = Path.GetFileName(folder);
        return Directory.EnumerateFiles(folder, $"{name}.*", SearchOption.TopDirectoryOnly)
            .Where(path => IsProfileImage(path, name))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ThenBy(path => GetProfileImageExtensionPriority(Path.GetExtension(path)))
            .FirstOrDefault();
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

    internal static bool IsProofFile(string filename) =>
        filename.StartsWith("proof_", StringComparison.OrdinalIgnoreCase)
        && filename.Length <= 100
        && filename.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
        && Path.GetExtension(filename).ToLowerInvariant() is ".webp" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif";

    internal static IEnumerable<string> ProofUrls(string folder)
    {
        var name = Path.GetFileName(folder);
        var files = Directory.EnumerateFiles(folder, "proof_*.*", SearchOption.TopDirectoryOnly)
            .Where(path => IsProofFile(Path.GetFileName(path)))
            .OrderBy(path => ExtractNumber(Path.GetFileNameWithoutExtension(path)));
        foreach (var path in files)
        {
            var version = File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture);
            yield return $"/athletes/{name}/{Path.GetFileName(path)}?v={version}";
        }
    }

    private static int ExtractNumber(string fileNameWithoutExtension)
    {
        var parts = fileNameWithoutExtension.Split('_');
        if (int.TryParse(parts.Last(), out var number))
            return number;
        return int.MaxValue;
    }

    internal static string PreviewRevision(string json, string? profileImageId, IEnumerable<string> proofUrls) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { json, profileImageId, proofUrls })));
}
