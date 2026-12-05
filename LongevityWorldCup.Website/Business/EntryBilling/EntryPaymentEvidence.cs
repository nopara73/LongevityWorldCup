using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace LongevityWorldCup.Website.Business.EntryBilling;

internal sealed class EntryPaymentEvidence(IHttpClientFactory clients, Config config)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { NumberHandling = JsonNumberHandling.AllowReadingFromString };
    private sealed record Invoice(string Id, string StoreId, string Status, string AdditionalStatus, decimal Amount,
        decimal PaidAmount, string Currency, Metadata Metadata);
    private sealed record Metadata(string OrderId);
    private sealed record Method(string PaymentMethodId, string Currency, Payment[] Payments);
    private sealed record Payment(string Id, string Status, decimal Value, long ReceivedDate);

    public async Task<EntrySettlement?> ReadAsync(ApplicationPayment payment, InvoiceWork work, CancellationToken ct)
    {
        if (payment.StoreId != config.BTCPayStoreId || !string.Equals(payment.ProviderBaseUrl, config.BTCPayBaseUrl?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            throw new BillingReview("The payment store configuration has changed.");
        var url = $"{payment.ProviderBaseUrl}/api/v1/stores/{Uri.EscapeDataString(payment.StoreId)}/invoices/{Uri.EscapeDataString(payment.InvoiceId!)}";
        using var client = clients.CreateClient(nameof(EntryPaymentEvidence));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("token", config.BTCPayGreenfieldApiKey);
        var invoice = await client.GetFromJsonAsync<Invoice>(url, Json, ct);
        if (invoice is null || invoice.Id != payment.InvoiceId || invoice.StoreId != payment.StoreId || invoice.Metadata?.OrderId != work.OrderId
            || invoice.Amount != work.Gross || invoice.Currency != work.Currency)
            throw new BillingReview("BTCPay invoice identity, currency or amount differs from the order.");
        if (invoice.Status != "Settled") return null;
        if (invoice.AdditionalStatus is not ("None" or "PaidLate") || invoice.PaidAmount != work.Gross)
            throw new BillingReview("Review manual, partial or excess settlement against the provider transaction.");
        var methods = await client.GetFromJsonAsync<Method[]>(url + "/payment-methods?onlyAccountedPayments=true", Json, ct);
        var payments = (methods ?? []).SelectMany(m => (m.Payments ?? []).Select(p => (Method: m, Payment: p))).ToArray();
        if (payments.Length != 1 || payments[0].Payment is not { Status: "Settled", Value: > 0, ReceivedDate: > 0 } paid
            || string.IsNullOrWhiteSpace(paid.Id) || string.IsNullOrWhiteSpace(payments[0].Method.Currency)
            || (payments[0].Method.Currency == work.Currency && paid.Value != work.Gross))
            throw new BillingReview("Review the underlying transaction(s), paid value and payment date.");
        return new(invoice.Id, paid.Id, payments[0].Method.PaymentMethodId, payments[0].Method.Currency,
            paid.Value, DateTimeOffset.FromUnixTimeSeconds(paid.ReceivedDate));
    }
}

internal sealed class MnbExchangeRates(IHttpClientFactory clients)
{
    public async Task<decimal> ForPaymentAsync(string currency, DateTimeOffset paidAt, CancellationToken ct)
    {
        if (currency == "HUF") return 1;
        var local = TimeZoneInfo.ConvertTime(paidAt, EntryInvoice.Budapest);
        var date = DateOnly.FromDateTime(local.DateTime);
        // Before the bank's 11:00 Budapest fixing, a quote dated today cannot have been published.
        if (local.Hour < 11) date = date.AddDays(-1);
        var start = date.AddDays(-14);
        var url = FormattableString.Invariant($"https://www.mnb.hu/arfolyam-tablazat?deviza=rbCurrencySelect&devizaSelected={currency}&datefrom={start:yyyy.MM.dd.}&datetill={date:yyyy.MM.dd.}&order=1");
        using var client = clients.CreateClient(nameof(MnbExchangeRates));
        var page = await client.GetStringAsync(url, ct);
        // The bank's dated HTTPS table identifies the currency and quoted units in its header.
        var first = page.IndexOf("<table class=\"pricetable\"", StringComparison.Ordinal);
        var last = first < 0 ? -1 : page.IndexOf("</table>", first, StringComparison.Ordinal);
        if (last < 0) throw new InvalidDataException("MNB rate table missing.");
        var table = XElement.Parse(page[first..(last + "</table>".Length)]);
        var headers = table.Element("thead")!.Elements("tr").Select(r => r.Elements("th").Last().Value.Trim()).ToArray();
        if (headers.Length != 3 || headers[0] != currency || !int.TryParse(headers[2], out var units) || units <= 0)
            throw new InvalidDataException("MNB currency or quoted units differ.");
        var hungarian = CultureInfo.GetCultureInfo("hu-HU");
        var rates = table.Element("tbody")!.Elements("tr").Select(r =>
        {
            var cells = r.Elements("td").ToArray();
            var day = DateOnly.ParseExact(cells[0].Value.Trim(), "yyyy. MMMM d., dddd", hungarian);
            var value = decimal.Parse(cells[1].Value.Trim(), NumberStyles.AllowDecimalPoint, hungarian);
            return (day, value);
        });
        var latest = rates.Where(r => r.day >= start && r.day <= date).MaxBy(r => r.day);
        if (latest.value <= 0) throw new InvalidDataException("MNB rate missing.");
        return latest.value / units;
    }
}
