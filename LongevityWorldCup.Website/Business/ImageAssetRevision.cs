using System.Security.Cryptography;
using System.Text;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal sealed class ImageAssetRevision
{
    private readonly FileContentHashCache _hashes = new(StringComparer.Ordinal);

    internal static string Signature(string inputs, int length = 12) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(inputs)))[..length];

    // A restored file can have a different timestamp but identical artwork.
    // Keep fallback renders separate until the asset is available again.
    internal string ForFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "missing";
        try { return _hashes.GetHash(path) ?? "missing"; }
        catch (IOException) { return "missing"; }
        catch (UnauthorizedAccessException) { return "missing"; }
    }
}
