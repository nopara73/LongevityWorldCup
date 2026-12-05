using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace LongevityWorldCup.Website.Business.EntryBilling;

internal sealed class StripeEntryRefunds(IHttpClientFactory clients, EntryInvoicingOptions settings, EntryInvoiceStore store)
{
    private sealed record CheckoutSession(string? Payment_Intent);
    private sealed record StripeRefund(string Id, string Status, string Currency, long Amount, long Created,
        string? Charge, string? Payment_Intent);
    private sealed record RefundPage(StripeRefund[] Data, bool Has_More);

    public async Task CheckAsync(RefundSource sale, CancellationToken ct)
    {
        if (sale.Payment.Method != "STRIPE" || string.IsNullOrWhiteSpace(settings.StripeReadKey))
            throw new BillingReview("Reconcile completed refunds with the provider and register them by reference.");
        using var client = clients.CreateClient(nameof(StripeEntryRefunds));
        client.BaseAddress = new Uri("https://api.stripe.com/v1/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.StripeReadKey);
        var id = sale.Payment.TransactionId;
        if (id.StartsWith("cs_", StringComparison.Ordinal))
        {
            var session = await client.GetFromJsonAsync<CheckoutSession>("checkout/sessions/" + Uri.EscapeDataString(id), ct);
            id = session?.Payment_Intent ?? "";
        }
        var filter = id.StartsWith("pi_", StringComparison.Ordinal) ? "payment_intent"
            : id.StartsWith("ch_", StringComparison.Ordinal) ? "charge" : null;
        if (filter is null) throw new BillingReview("Map the BTCPay payment to the processor and reconcile refunds by reference.");
        var url = $"refunds?{filter}={Uri.EscapeDataString(id)}&limit=100";
        string? cursor = null;
        var completed = new List<StripeRefund>();
        do
        {
            var page = await client.GetFromJsonAsync<RefundPage>(cursor is null ? url : url + "&starting_after=" + Uri.EscapeDataString(cursor), ct);
            if (page?.Data is null) throw new InvalidDataException("Missing Stripe refund page.");
            foreach (var refund in page.Data)
            {
                if (refund.Status != "succeeded")
                {
                    if (store.HasRefund(sale.OrderId, refund.Id))
                        throw new BillingReview("A previously credited refund changed status. Verify the payment and amend the document chain.");
                    continue;
                }
                if ((filter == "charge" ? refund.Charge : refund.Payment_Intent) != id ||
                    !refund.Id.StartsWith("re_", StringComparison.Ordinal) || refund.Created <= 0 ||
                    !string.Equals(refund.Currency, sale.Currency, StringComparison.OrdinalIgnoreCase))
                    throw new BillingReview("Review the refund's original payment, currency and reference.");
                completed.Add(refund);
            }
            var next = page.Has_More ? page.Data.LastOrDefault()?.Id : null;
            if (page.Has_More && (next is null || cursor == next)) throw new InvalidDataException("Invalid Stripe refund cursor.");
            cursor = next;
        } while (cursor is not null);
        // Stripe charge/refund API uses hundredths for USD, EUR and HUF (HUF payouts have a separate rule).
        foreach (var refund in completed.OrderBy(r => r.Created).ThenBy(r => r.Id, StringComparer.Ordinal))
            store.RecordRefund(sale.OrderId, refund.Id, refund.Amount / 100m, sale.Currency, DateTimeOffset.FromUnixTimeSeconds(refund.Created));
    }
}
