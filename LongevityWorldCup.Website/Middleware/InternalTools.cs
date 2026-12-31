using LongevityWorldCup.Website.Controllers;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace LongevityWorldCup.Website.Middleware;

internal static class InternalTools
{
    internal static void AddInternalTools(this IServiceCollection services)
    {
        services.AddSingleton<OperatorPasskeys>();
        services.AddIdentityCore<IdentityUser>().AddUserStore<OperatorKeyStore>();
        services.AddScoped<IPasskeyHandler<IdentityUser>, PasskeyHandler<IdentityUser>>();
        services.Configure<IdentityPasskeyOptions>(options =>
        {
            options.ServerDomain = "longevityworldcup.com";
            options.UserVerificationRequirement = "required";
        });
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = "__Host-LwcOperator";
            options.Cookie.Path = "/";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromHours(4);
            options.SlidingExpiration = false;
            // A server restart (including a designer secret change) invalidates existing sessions.
            options.DataProtectionProvider = new EphemeralDataProtectionProvider();
            options.Events.OnValidatePrincipal = context =>
            {
                var current = context.HttpContext.RequestServices.GetRequiredService<OperatorPasskeys>().Read();
                if (current is not null && context.Principal?.FindFirst(OperatorPasskeys.VersionClaim)?.Value != current.Version)
                    context.RejectPrincipal();
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
    }

    internal static void UseInternalTools(this WebApplication app)
    {
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (path.StartsWithSegments("/api/site-statistics/dashboard") ||
                path.StartsWithSegments("/api/internal-tools") || path.StartsWithSegments("/api/custom-event-preview") ||
                path.StartsWithSegments("/internal"))
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.CacheControl = "private, no-store";
                    context.Response.Headers.Append("Vary", "Cookie");
                    return Task.CompletedTask;
                });
                if (path.StartsWithSegments("/internal") &&
                    path.Value!.Contains("custom-event-designer", StringComparison.OrdinalIgnoreCase) &&
                    !context.User.IsInRole(InternalToolsController.Role))
                {
                    context.Response.Redirect("/internal/site-statistics.html#designer");
                    return;
                }
            }
            await next();
        });
    }
}
