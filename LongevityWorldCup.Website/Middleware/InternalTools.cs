using LongevityWorldCup.Website.Controllers;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace LongevityWorldCup.Website.Middleware;

internal static class InternalTools
{
    internal static void AddInternalTools(this IServiceCollection services)
    {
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
            var internalPage = path.StartsWithSegments("/internal");
            var operatorOnly = (internalPage && !path.Equals("/internal/site-statistics.html", StringComparison.OrdinalIgnoreCase)) ||
                path.StartsWithSegments("/api/internal-tools") || path.StartsWithSegments("/api/custom-event-preview") ||
                path.StartsWithSegments("/api/custom-events") || path.StartsWithSegments("/api/site-statistics/dashboard/events");
            if (operatorOnly || internalPage || path.StartsWithSegments("/api/site-statistics/dashboard"))
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.CacheControl = "private, no-store";
                    context.Response.Headers.Append("Vary", "Cookie");
                    return Task.CompletedTask;
                });
                // Direct publishing accepts a secret independently of the session cookie.
                if (operatorOnly && ClientIdentifier.IsTorRequest(context))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                if (internalPage &&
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
