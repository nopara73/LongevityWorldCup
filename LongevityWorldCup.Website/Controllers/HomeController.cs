using System.ComponentModel.DataAnnotations;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LongevityWorldCup.Website.Controllers;

public class NewsletterSubscriptionModel
{
    [Required]
    [EmailAddress]
    [MaxLength(320)]
    public string Email { get; set; } = string.Empty;
}

[ApiController]
[EnableRateLimiting(PublicWorkLimits.Newsletter)]
[Route("api/[controller]")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public class HomeController(
    IWebHostEnvironment environment,
    ILogger<HomeController> logger,
    NewsletterRateLimiter rateLimiter) : Controller
{
    [HttpPost("subscribe")]
    public Task<IActionResult> SubscribeNewsletter([FromBody] NewsletterSubscriptionModel model, CancellationToken ct)
        => UpdateNewsletterAsync(model, subscribe: true, ct);

    [HttpPost("unsubscribe")]
    public Task<IActionResult> UnsubscribeNewsletter([FromBody] NewsletterSubscriptionModel model, CancellationToken ct)
        => UpdateNewsletterAsync(model, subscribe: false, ct);

    private async Task<IActionResult> UpdateNewsletterAsync(NewsletterSubscriptionModel model, bool subscribe, CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var email = model.Email?.Trim();
        if (string.IsNullOrEmpty(email))
            return BadRequest("Email cannot be empty.");

        if (!rateLimiter.TryAccept(ClientIdentifier.From(HttpContext), email))
            return BadRequest(subscribe
                ? "Too many subscription attempts. Please try again later."
                : "Too many newsletter attempts. Please try again later.");

        if (subscribe && IsExampleMailbox(email))
            return BadRequest("Enter a deliverable email address.");

        var error = subscribe
            ? await NewsletterService.SubscribeAsync(email, logger, environment, ct)
            : await NewsletterService.UnsubscribeAsync(email, logger, environment, ct);
        if (error is not null)
            return BadRequest(error);

        return Ok(subscribe ? "Subscription successful." : "Unsubscription successful.");
    }

    private static bool IsExampleMailbox(string email)
    {
        var domain = email[(email.LastIndexOf('@') + 1)..].TrimEnd('.').ToLowerInvariant();
        return domain is "example.com" or "example.net" or "example.org" or "example" or "invalid"
            || domain.EndsWith(".example.com", StringComparison.Ordinal)
            || domain.EndsWith(".example.net", StringComparison.Ordinal)
            || domain.EndsWith(".example.org", StringComparison.Ordinal)
            || domain.EndsWith(".example", StringComparison.Ordinal)
            || domain.EndsWith(".invalid", StringComparison.Ordinal);
    }
}
