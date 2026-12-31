using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LongevityWorldCup.Website.Middleware;

// Match a repeated, previously confirmed campaign. Never infer it from an IP,
// Tor, a private relay or a disposable domain alone. Only inspect fields MVC
// already bound, before the action can record a failure, read images or send mail.
internal sealed class QuietSubmission(SubmissionGuard guard, ILogger<QuietSubmission> log) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (http.Items.ContainsKey(typeof(SubmissionGuard)))
        {
            foreach (var argument in context.ActionArguments.Values)
            {
                var email = argument switch
                {
                    NewsletterSubscriptionModel newsletter => newsletter.Email,
                    LongevitymaxxingSignupRequest signup => signup.Email,
                    LongevitymaxxingEmailRequest resend => resend.Email,
                    LabsController.Intake lab => lab.AccountEmail,
                    ApplicantData application => SubmissionEmail.IsBlocked(SubmissionEmail.Normalize(application.AccountEmail))
                        ? application.AccountEmail : application.MediaContact,
                    _ => null
                };
                var normalized = SubmissionEmail.Normalize(email);
                if (normalized is null || !SubmissionEmail.IsBlocked(normalized)) continue;
                http.Items[typeof(QuietSubmission)] = true;
                var parts = normalized.TrimEnd('.').Split('@');
                if (parts.Length != 2 || !parts[1].Equals("maildrop.cc", StringComparison.OrdinalIgnoreCase)
                    || !parts[0].StartsWith("leop", StringComparison.OrdinalIgnoreCase)
                    || parts[0].AsSpan(4).ContainsAnyExcept("0123456789._+-")
                    || !guard.ConfirmRepeat(http, normalized)) continue;
                if (Result(http.Request.Path.Value!.TrimEnd('/').ToLowerInvariant()) is not { } finish) break;
                log.LogWarning("Suppressed repeated campaign submissions from one browser.");
                context.Result = new EmptyResult();
                http.Response.Headers.CacheControl = "no-store";
                http.Response.Cookies.Append("LwcAnalytics", "off", new CookieOptions
                {
                    Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromMinutes(30)
                });
                await finish.ExecuteAsync(http);
                return;
            }
        }
        await next();
    }

    // No recorded order, paid status, checkout link, login token or public post.
    internal static IResult? Result(string path) => path switch
    {
        "/api/home/subscribe" => Results.Text("Subscription successful."),
        "/api/longevitymaxxing/signup" => Results.Ok(new LongevitymaxxingSignupResult("Check your email.")),
        "/api/longevitymaxxing/resend" => Results.Ok(new LongevitymaxxingSignupResult("Link sent.")),
        "/api/labs/submit" => Results.Ok(new { applicationId = Guid.NewGuid().ToString("D") }),
        "/api/application/application" => Results.Ok(new ApplicationSubmissionResponse(true, false, null, null)),
        "/api/site-statistics/event" => Results.NoContent(),
        "/api/application/submission-report" or "/api/longevitymaxxing/check-in" or
        "/api/longevitymaxxing/discussion/replies" or "/api/longevitymaxxing/discussion/replies/edit" or
        "/api/longevitymaxxing/discussion/post/edit" or "/api/longevitymaxxing/profile-picture" or
        "/api/longevitymaxxing/edit" => Results.Ok(new { success = true }),
        _ => null
    };
}
