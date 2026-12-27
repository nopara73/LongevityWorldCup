using System.ComponentModel.DataAnnotations;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace LongevityWorldCup.Website.Controllers;

public class NewsletterSubscriptionModel
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;
}

[ApiController]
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

        var error = subscribe
            ? await NewsletterService.SubscribeAsync(email, logger, environment, ct)
            : await NewsletterService.UnsubscribeAsync(email, logger, environment, ct);
        if (error is not null)
            return BadRequest(error);

        return Ok(subscribe ? "Subscription successful." : "Unsubscription successful.");
    }
}
