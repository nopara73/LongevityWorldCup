using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LongevityWorldCup.Website.Business;

// One operator, no public account creation. The initial enrollment also needs
// a short-lived invitation placed in the private data directory by the owner.
public sealed class OperatorPasskeys
{
    private readonly DatabaseManager _db;
    private readonly IMemoryCache _cache;
    private readonly Lock _gate = new();
    internal const string UserId = "lwc-operator";
    internal const string VersionClaim = "lwc-operator-version";
    private const string FlowCookie = "__Host-LwcPasskey";
    internal sealed record Registration(string Version, UserPasskeyInfo Passkey, string[] Codes, string Stamp = "");

    public OperatorPasskeys(DatabaseManager db, IMemoryCache cache)
    {
        _db = db;
        _cache = cache;
        db.Run(connection =>
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS OperatorPasskey (
                    Id INTEGER PRIMARY KEY CHECK(Id=1), Version TEXT NOT NULL, Data TEXT NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        });
    }

    internal Registration? Read() => _db.Run(connection =>
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Data FROM OperatorPasskey WHERE Id=1";
        return cmd.ExecuteScalar() is string value
            ? JsonSerializer.Deserialize<Registration>(value) ?? throw new InvalidDataException("Missing operator credential")
            : null;
    });

    // Compare the previous write stamp. Concurrent assertions must never
    // restore a spent recovery code or roll back a signature counter.
    internal bool Save(Registration? prior, Registration next) => _db.RunDurable(connection =>
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = prior is null
            ? "INSERT OR IGNORE INTO OperatorPasskey VALUES(1,@version,@data)"
            : "UPDATE OperatorPasskey SET Version=@version,Data=@data WHERE Id=1 AND Version=@prior";
        var stamp = Guid.NewGuid().ToString("N");
        cmd.Parameters.AddWithValue("@prior", prior?.Stamp ?? "");
        cmd.Parameters.AddWithValue("@version", stamp);
        cmd.Parameters.AddWithValue("@data", JsonSerializer.Serialize(next with { Stamp = stamp }));
        return cmd.ExecuteNonQuery() == 1;
    });

    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim())));

    internal bool CanEnroll(Registration? prior, string key)
    {
        if (prior is not null) return prior.Codes.Contains(Hash(key), StringComparer.Ordinal);
        var path = _db.DbPath + ".enroll";
        return File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromDays(7)
            && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(File.ReadAllText(path).Trim()),
                Encoding.ASCII.GetBytes(Hash(key)));
    }

    internal void Remember<T>(HttpContext http, T state) where T : class
    {
        var id = Guid.NewGuid().ToString("N");
        var expires = TimeSpan.FromMinutes(5);
        _cache.Set((typeof(T), id), state, expires);
        http.Response.Cookies.Append(FlowCookie, id, new CookieOptions
        {
            Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = expires
        });
    }

    internal T? Take<T>(HttpContext http) where T : class
    {
        if (http.Request.Cookies[FlowCookie] is not { Length: 32 } id) return null;
        lock (_gate)
        {
            var key = (typeof(T), id);
            var value = _cache.Get<T>(key);
            _cache.Remove(key);
            return value;
        }
    }
}

// Identity's WebAuthn verifier only needs a read-only view of one identity.
// Changes are committed above after the entire ceremony succeeds.
internal sealed class OperatorKeyStore(OperatorPasskeys keys) : IUserStore<IdentityUser>, IUserPasskeyStore<IdentityUser>
{
    internal static IdentityUser Account => new("operator") { Id = OperatorPasskeys.UserId };
    internal UserPasskeyInfo? Candidate { get; set; }
    private UserPasskeyInfo? Current => Candidate ?? keys.Read()?.Passkey;
    public Task<string> GetUserIdAsync(IdentityUser user, CancellationToken ct) => Task.FromResult(user.Id);
    public Task<string?> GetUserNameAsync(IdentityUser user, CancellationToken ct) => Task.FromResult(user.UserName);
    public Task<string?> GetNormalizedUserNameAsync(IdentityUser user, CancellationToken ct) => Task.FromResult(user.NormalizedUserName);
    public Task<IdentityUser?> FindByIdAsync(string id, CancellationToken ct) =>
        Task.FromResult(id == OperatorPasskeys.UserId ? Account : null);
    public Task<IdentityUser?> FindByNameAsync(string name, CancellationToken ct) =>
        Task.FromResult(name == "OPERATOR" ? Account : null);
    public Task<IList<UserPasskeyInfo>> GetPasskeysAsync(IdentityUser user, CancellationToken ct) =>
        Task.FromResult<IList<UserPasskeyInfo>>(Current is { } passkey ? [passkey] : []);
    public Task<IdentityUser?> FindByPasskeyIdAsync(byte[] id, CancellationToken ct) =>
        Task.FromResult(Current is { } key && key.CredentialId.SequenceEqual(id) ? Account : null);
    public Task<UserPasskeyInfo?> FindPasskeyAsync(IdentityUser user, byte[] id, CancellationToken ct) =>
        Task.FromResult(user.Id == OperatorPasskeys.UserId && Current is { } key && key.CredentialId.SequenceEqual(id) ? key : null);
    public Task AddOrUpdatePasskeyAsync(IdentityUser user, UserPasskeyInfo key, CancellationToken ct) => throw new NotSupportedException();
    public Task RemovePasskeyAsync(IdentityUser user, byte[] id, CancellationToken ct) => throw new NotSupportedException();
    public Task SetUserNameAsync(IdentityUser user, string? name, CancellationToken ct) => throw new NotSupportedException();
    public Task SetNormalizedUserNameAsync(IdentityUser user, string? name, CancellationToken ct) => throw new NotSupportedException();
    public Task<IdentityResult> CreateAsync(IdentityUser user, CancellationToken ct) => throw new NotSupportedException();
    public Task<IdentityResult> UpdateAsync(IdentityUser user, CancellationToken ct) => throw new NotSupportedException();
    public Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken ct) => throw new NotSupportedException();
    public void Dispose() { }
}
