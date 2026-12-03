using System.Buffers;
using System.Security.Cryptography;
using System.Text;

namespace LongevityWorldCup.Website.Tools;

internal static class ContentHash
{
    internal static string Sha256Hex(string content)
    {
        var byteCount = Encoding.UTF8.GetByteCount(content);
        byte[]? rented = null;
        Span<byte> bytes = byteCount <= 512 ? stackalloc byte[byteCount] : (rented = ArrayPool<byte>.Shared.Rent(byteCount));
        try
        {
            var written = Encoding.UTF8.GetBytes(content, bytes);
            return Sha256Hex(bytes[..written]);
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    internal static string Sha256Hex(ReadOnlySpan<byte> content)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(content, digest);
        return Convert.ToHexStringLower(digest);
    }
}
