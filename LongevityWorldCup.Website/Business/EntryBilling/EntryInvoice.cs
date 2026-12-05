using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Serialization;

namespace LongevityWorldCup.Website.Business.EntryBilling;

public sealed class EntryInvoicingOptions
{
    public bool Enabled { get; set; }
    public string? AgentKey { get; set; }
    public string? InvoicePrefix { get; set; }
    public string? ExchangeRateBank { get; set; }
    public bool SupplyOnPaymentVerified { get; set; }
    // Each entry is an affirmative decision for this service, buyer country and payment-as-supply date.
    // Unknown, business, advance, foreign-VAT and OSS cases require individual assessment.
    public Dictionary<string, EntryVatRule> PrivateBuyerHungarianVat { get; set; } = new();
    public Dictionary<string, string> PaymentMethodLabels { get; set; } = new();
    public string? StripeReadKey { get; set; }
}

public sealed class EntryVatRule
{
    public string? Code { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? Through { get; set; }
}

public sealed class InvoiceBuyer
{
    [Required, StringLength(160)] public string Name { get; set; } = "";
    [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = "";
    [Required, StringLength(2, MinimumLength = 2)] public string Country { get; set; } = "";
    [StringLength(24)] public string? PostalCode { get; set; }
    [Required, StringLength(100)] public string City { get; set; } = "";
    [Required, StringLength(240)] public string Address { get; set; } = "";
    [StringLength(100)] public string? Region { get; set; }
    [Required, RegularExpression("private|business")] public string BuyerType { get; set; } = "";
    [StringLength(64)] public string? BusinessTaxId { get; set; }
    public bool EmailConsent { get; set; }

    public static readonly IReadOnlyDictionary<string, string> Countries = CultureInfo
        .GetCultures(CultureTypes.SpecificCultures).Select(c => new RegionInfo(c.Name))
        .Where(r => r.TwoLetterISORegionName.Length == 2).DistinctBy(r => r.TwoLetterISORegionName)
        .OrderBy(r => r.EnglishName).ToDictionary(r => r.TwoLetterISORegionName, r => r.EnglishName);
}

internal sealed class BillingReview(string reason) : Exception(reason);

internal sealed record EntrySettlement(string InvoiceId, string TransactionId, string Method,
    string PaidCurrency, decimal PaidValue, DateTimeOffset PaidAt);

internal sealed record EntryInvoiceLine(string Name, decimal Net, decimal Vat)
{
    public decimal Gross => Net + Vat;
}

internal sealed record EntryInvoice(string Reference, string OrderId, EntrySettlement Payment, InvoiceBuyer Buyer,
    string Currency, decimal Gross, decimal Net, string VatCode, DateOnly SupplyDate, decimal HufRate,
    string PaymentLabel, string Prefix, string? OriginalNumber = null, decimal? PreviousGross = null)
{
    [JsonIgnore]
    public string BookkeepingNote => $"Order {OrderId} / BTCPay {Payment.InvoiceId} / Reference {Reference}";

    public static int Precision(string currency) => currency switch
    {
        "USD" or "EUR" => 2,
        "HUF" => 0,
        _ => throw new BillingReview("Review the invoice currency and its rounding.")
    };

    private static int Percent(string? code) => code switch
    {
        "AAM" => 0, "5" => 5, "18" => 18, "27" => 27,
        _ => throw new BillingReview("Review the buyer country, place of supply and VAT treatment.")
    };

    public static decimal NetOfVat(decimal gross, string? code, string currency)
    {
        var rate = Percent(code);
        var vat = Math.Round(gross * rate / (100 + rate), Precision(currency), MidpointRounding.AwayFromZero);
        return gross - vat;
    }

    public List<EntryInvoiceLine> Lines()
    {
        var lines = new List<EntryInvoiceLine>();
        var precision = Precision(Currency);
        decimal LineVat(decimal net) => Math.Round(net * Percent(VatCode) / 100m, precision, MidpointRounding.AwayFromZero);
        var title = OriginalNumber is null ? "Longevity World Cup athlete entry" : "Refund of Longevity World Cup athlete entry fee";
        if (LineVat(Net) == Gross - Net) return [new(title, Net, Gross - Net)];

        // A partial credit may span two independently rounded balances. Reverse the previous
        // entry fee and show the reduced fee so their difference reverses the exact VAT charged.
        if (PreviousGross is { } before)
        {
            AddPrice("Longevity World Cup entry fee before refund", -before);
            AddPrice("Longevity World Cup entry fee after refund", before + Gross);
        }
        else AddPrice(title, Gross);

        if (lines.Sum(line => line.Net) != Net || lines.Sum(line => line.Gross) != Gross)
            throw new BillingReview("Review the tax amounts against the previously invoiced balance.");
        return lines;

        void AddPrice(string name, decimal gross)
        {
            if (gross == 0) return;
            var net = NetOfVat(gross, VatCode, Currency);
            var vat = gross - net;
            var unit = precision == 0 ? 1m : 0.01m;
            // Some gross prices fall between consecutive net-priced totals. An explicit price
            // adjustment at the same rate preserves both the gross-derived VAT and each line's arithmetic.
            var adjustedNet = net + Math.Sign(vat - LineVat(net)) * unit;
            if (LineVat(adjustedNet) != vat) throw new BillingReview("Review invoice line rounding.");
            lines.Add(new(name, adjustedNet, vat));
            if (adjustedNet != net) lines.Add(new("Entry fee price rounding", net - adjustedNet, 0));
        }
    }

    public static readonly TimeZoneInfo Budapest = TimeZoneInfo.FindSystemTimeZoneById("Europe/Budapest");
}
