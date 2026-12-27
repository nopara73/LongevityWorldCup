using System.Globalization;
using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LongevityWorldCup.Website.Business;

// Linked into ApplicationReviewer so a preview checks the same files the website publishes.
internal static class AthleteFiles
{
    internal static string Slug(string folderName) => folderName.Trim().Replace('-', '_');

    internal static byte[] JsonUtf8(byte[] bytes)
    {
        // Ordinary JSON starts with ASCII. Keep the file reader's BOM
        // detection for UTF-8, UTF-16 and UTF-32 profiles.
        if (bytes is not [0 or >= 0x80, ..]) return bytes;
        using var reader = new StreamReader(new MemoryStream(bytes));
        return Encoding.UTF8.GetBytes(reader.ReadToEnd());
    }

    // A slug may mix both separators in the original folder. Never guess
    // the on-disk spelling from an application or its public URL.
    internal static IEnumerable<string> MatchingFolders(string root, string folderName)
    {
        var slug = Slug(folderName);
        // Filter the directory entries before allocating full paths for
        // every athlete. Normalizing a separator never changes its length.
        var names = new FileSystemEnumerable<string>(root,
            static (ref FileSystemEntry entry) => entry.FileName.ToString())
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                entry.IsDirectory && entry.FileName.Trim().Length == slug.Length
        };
        foreach (var name in names)
        {
            if (string.Equals(Slug(name), slug, StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(root, name, "athlete.json")))
                yield return name;
        }
    }

    internal static bool IsProfileImage(string path, string folderName, StringComparison comparison = StringComparison.OrdinalIgnoreCase) =>
        Path.GetFileNameWithoutExtension(path.AsSpan()).Equals(folderName, comparison) &&
        GetProfileImageExtensionPriority(Path.GetExtension(path)) != int.MaxValue;

    // The preview and website must agree on both the selected portrait
    // and ordered proof URLs, including versions from this directory scan.
    internal static (string? Portrait, string[] Proofs) ReadMedia(string folder)
    {
        var name = Path.GetFileName(folder);
        // Publish the same filenames that the platform matches for proof_* and the athlete slug.
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var files = new FileSystemEnumerable<(string Name, long Ticks)>(folder,
            static (ref FileSystemEntry entry) => (entry.FileName.ToString(), entry.LastWriteTimeUtc.UtcTicks))
        {
            ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory
        };

        var proofs = new List<(string Name, long Ticks)>();
        string? portrait = null;
        long newest = 0;
        foreach (var file in files)
        {
            if (IsProofFile(file.Name, comparison)) proofs.Add(file);
            if (!IsProfileImage(file.Name, name, comparison)) continue;
            if (portrait is null || file.Ticks > newest || (file.Ticks == newest &&
                GetProfileImageExtensionPriority(Path.GetExtension(file.Name)) <
                GetProfileImageExtensionPriority(Path.GetExtension(portrait))))
            {
                newest = file.Ticks;
                portrait = Path.Combine(folder, file.Name);
            }
        }

        var urls = proofs.OrderBy(file => ProofNumber(file.Name)).Select(file =>
            string.Create(CultureInfo.InvariantCulture, $"/athletes/{name}/{file.Name}?v={file.Ticks}")).ToArray();
        return (portrait, urls);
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

    internal static bool IsProofFile(string filename, StringComparison comparison = StringComparison.OrdinalIgnoreCase) =>
        filename.StartsWith("proof_", comparison)
        && filename.Length <= 100
        && filename.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
        && Path.GetExtension(filename).ToLowerInvariant() is ".webp" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif";

    private static int ProofNumber(string filename)
    {
        var stem = Path.GetFileNameWithoutExtension(filename.AsSpan());
        return int.TryParse(stem[(stem.LastIndexOf('_') + 1)..], out var number) ? number : int.MaxValue;
    }

    internal static string PreviewRevision(string json, string? profileImageId, IEnumerable<string> proofUrls) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { json, profileImageId, proofUrls })));
}
