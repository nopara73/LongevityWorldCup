using System.Security.Cryptography.X509Certificates;
using LongevityWorldCup.Website.Business;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed class PluginDb(DbContextOptions<PluginDb> options) : DbContext(options)
{
    public DbSet<LinkedAccount> Accounts => Set<LinkedAccount>();
    public DbSet<ActionReceipt> Receipts => Set<ActionReceipt>();
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<LinkedAccount>().HasIndex(a => a.Email).IsUnique();
    }
}

internal sealed class LinkedAccount
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Email { get; init; }
    public bool Reviewer { get; init; }
    public bool DemoNewsletter { get; set; }
}

internal sealed class ActionReceipt
{
    public required string Id { get; init; }
    public required string Fingerprint { get; init; }
    public required DateTime ExpiresUtc { get; init; }
    public string? Outcome { get; set; }
}

internal static class PluginIdentity
{
    internal const string Client = "lwc-chatgpt";
    internal static void AddPluginIdentity(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddAuthentication();
        services.AddSingleton<PluginStore>();
        services.AddSingleton<ILoginDelivery, LoginDelivery>();
        services.AddSingleton<PluginLogins>();
        services.AddDbContext<PluginDb>((sp, options) =>
        {
            var dir = Path.GetDirectoryName(sp.GetRequiredService<DatabaseManager>().DbPath)!;
            options.UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(dir, "world-cup-plugin.db"), Pooling = false
            }.ToString());
            options.UseOpenIddict();
        });
        var certificate = builder.Configuration["WorldCupPlugin:CertificatePath"];
        services.AddOpenIddict().AddCore(x => x.UseEntityFrameworkCore().UseDbContext<PluginDb>())
            .AddServer(o =>
            {
                o.SetIssuer(new Uri(PluginHost.Site));
                o.SetAuthorizationEndpointUris("/oauth/authorize");
                o.SetTokenEndpointUris("/oauth/token");
                o.SetRevocationEndpointUris("/oauth/revoke");
                o.RegisterScopes(PluginTool.Scopes);
                o.RegisterResources(PluginHost.Audience);
                o.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow().RequireProofKeyForCodeExchange();
                o.SetAccessTokenLifetime(TimeSpan.FromMinutes(15));
                o.SetRefreshTokenLifetime(TimeSpan.FromDays(30));
                o.AddEventHandler<OpenIddictServerEvents.HandleRevocationRequestContext>(handler => handler
                    .UseScopedHandler<RevokeLinkedGrant>()
                    .SetOrder(OpenIddictServerHandlers.Revocation.RevokeToken.Descriptor.Order + 100));
                if (!string.IsNullOrEmpty(certificate))
                {
                    var cert = X509CertificateLoader.LoadPkcs12FromFile(certificate,
                        builder.Configuration["WorldCupPlugin:CertificatePassword"], X509KeyStorageFlags.EphemeralKeySet);
                    o.AddEncryptionCertificate(cert).AddSigningCertificate(cert);
                }
                else o.AddEphemeralEncryptionKey().AddEphemeralSigningKey();
                o.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough();
            })
            .AddValidation(o =>
            {
                o.UseLocalServer();
                o.AddAudiences(PluginHost.Audience);
                o.EnableTokenEntryValidation();
                o.EnableAuthorizationEntryValidation();
                o.UseAspNetCore();
            });
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
    }

    internal static void UsePluginIdentity(this WebApplication app)
    {
        app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/oauth") ||
            ctx.Request.Path.StartsWithSegments("/.well-known/oauth-authorization-server") ||
            ctx.Request.Path.StartsWithSegments("/.well-known/openid-configuration") ||
            ctx.Request.Path.StartsWithSegments("/.well-known/jwks") ||
            (ctx.Request.Path.StartsWithSegments("/mcp") && ctx.Request.Headers.ContainsKey("Authorization")), branch =>
        {
            branch.Use(async (ctx, next) =>
            {
                ctx.Response.Headers.CacheControl = "no-store";
                ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
                if (ctx.Request.Path.StartsWithSegments("/oauth/authorize"))
                    ctx.Response.Headers.ContentSecurityPolicy =
                        "default-src 'self'; base-uri 'none'; object-src 'none'; frame-ancestors 'none'; form-action 'self' https://chatgpt.com";
                if (!app.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(app.Configuration["WorldCupPlugin:CertificatePath"]))
                {
                    ctx.Response.StatusCode = 503;
                    return;
                }
                await ctx.RequestServices.GetRequiredService<PluginStore>().InitializeAsync(ctx.RequestServices);
                await next();
            });
        });
        app.UseAuthentication();
    }
}

// Disconnect the whole grant, including the other half of the access/refresh pair.
internal sealed class RevokeLinkedGrant(IOpenIddictAuthorizationManager grants, IOpenIddictTokenManager tokens)
    : IOpenIddictServerHandler<OpenIddictServerEvents.HandleRevocationRequestContext>
{
    public async ValueTask HandleAsync(OpenIddictServerEvents.HandleRevocationRequestContext context)
    {
        if (context.GenericTokenPrincipal?.GetAuthorizationId() is not string id) return;
        if (await grants.FindByIdAsync(id, context.CancellationToken) is { } grant)
            await grants.TryRevokeAsync(grant, context.CancellationToken);
        await tokens.RevokeByAuthorizationIdAsync(id, context.CancellationToken);
    }
}

// Defer plugin-specific database creation until the first account connection.
internal sealed class PluginStore(IConfiguration configuration)
{
    private readonly SemaphoreSlim gate = new(1);
    private volatile bool ready;
    public async Task InitializeAsync(IServiceProvider services)
    {
        if (ready) return;
        await gate.WaitAsync();
        try
        {
            if (ready) return;
            var db = services.GetRequiredService<PluginDb>();
            await db.Database.EnsureCreatedAsync();
            var manager = services.GetRequiredService<IOpenIddictApplicationManager>();
            var settings = configuration.GetSection("WorldCupPlugin");
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = PluginIdentity.Client,
                DisplayName = "Longevity World Cup for ChatGPT",
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Explicit,
                RedirectUris = { new Uri(settings["Callback"] ?? "https://chatgpt.com/connector_platform_oauth_redirect") },
                Permissions =
                {
                    Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.Revocation,
                    Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken, Permissions.ResponseTypes.Code
                },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            };
            foreach (var scope in PluginTool.Scopes) descriptor.Permissions.Add(Permissions.Prefixes.Scope + scope);
            descriptor.Permissions.Add(Permissions.Prefixes.Resource + PluginHost.Audience);
            var existing = await manager.FindByClientIdAsync(PluginIdentity.Client);
            if (existing == null) await manager.CreateAsync(descriptor);
            else await manager.UpdateAsync(existing, descriptor);
            ready = true;
        }
        finally { gate.Release(); }
    }
}
