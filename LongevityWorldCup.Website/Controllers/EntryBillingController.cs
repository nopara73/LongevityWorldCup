using LongevityWorldCup.Website.Business.EntryBilling;
using Microsoft.AspNetCore.Mvc;
using System.Net.Mail;

namespace LongevityWorldCup.Website.Controllers;

[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("billing/entry/{token:guid}")]
public sealed class EntryBillingController(EntryInvoiceStore invoices) : Controller
{
    [HttpGet]
    public IActionResult Details(Guid token)
    {
        PrivatePage();
        var checkout = invoices.Checkout(token.ToString("N"));
        if (checkout is null) return NotFound();
        return checkout.Value.Collected ? Redirect(checkout.Value.Url) : View("Details", new InvoiceBuyer());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Save(Guid token, [FromForm] InvoiceBuyer buyer)
    {
        PrivatePage();
        var key = token.ToString("N");
        var checkout = invoices.Checkout(key);
        if (checkout is null) return NotFound();
        if (checkout.Value.Collected) return Redirect(checkout.Value.Url);
        if (buyer.BuyerType == "private")
        {
            buyer.BusinessTaxId = null;
            ModelState.Remove(nameof(buyer.BusinessTaxId));
        }
        if (!InvoiceBuyer.Countries.ContainsKey(buyer.Country ?? ""))
            ModelState.AddModelError(nameof(buyer.Country), "Choose your billing country.");
        if (!MailAddress.TryCreate(buyer.Email, out var mailbox) || mailbox.Address != buyer.Email
            || buyer.Email.IndexOfAny([',', ';', '\r', '\n']) >= 0)
            ModelState.AddModelError(nameof(buyer.Email), "Enter one billing email address.");
        if (!ModelState.IsValid) return View("Details", buyer);
        invoices.SaveBuyer(key, buyer);
        return Redirect(checkout.Value.Url);
    }

    private void PrivatePage()
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'self'; font-src 'self'; img-src 'self'; form-action 'self' https:; frame-ancestors 'none'; base-uri 'none'";
    }
}
