using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace LongevityWorldCup.Website.Business;

// Each limiter owns its secret. Only the digest is kept in the lookup table
// and expiration queue. No key or identifier needs to survive a restart.
internal sealed class RateLimitKeys
{
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);

    internal string For(string identity)
    {
        Span<byte> digest = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(_secret, MemoryMarshal.AsBytes(identity.AsSpan()), digest);
        return Convert.ToBase64String(digest);
    }
}
