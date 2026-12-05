using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace LongevityWorldCup.Website.Business.EntryBilling;

internal sealed class SzamlaAgent(IHttpClientFactory clients, EntryInvoicingOptions settings)
{
    private static readonly XNamespace Invoice = "http://www.szamlazz.hu/xmlszamla";
    private static readonly XNamespace Response = "http://www.szamlazz.hu/xmlszamlavalasz";
    private static readonly XNamespace Query = "http://www.szamlazz.hu/xmlszamlaxml";
    private static readonly XNamespace Document = "http://www.szamlazz.hu/szamla";

    internal static XElement Build(EntryInvoice invoice, string key)
    {
        XElement Field(string name, object? value) => new(Invoice + name, value);
        var day = invoice.SupplyDate.ToString("O", CultureInfo.InvariantCulture);
        var buyer = invoice.Buyer;
        var correction = invoice.OriginalNumber is not null;
        return Field("xmlszamla", new[]
        {
            Field("beallitasok", new[] { Field("szamlaagentkulcs", key), Field("eszamla", true),
                Field("szamlaLetoltes", false), Field("valaszVerzio", 2), Field("szamlaKulsoAzon", invoice.Reference) }),
            new XElement(Invoice + "fejlec",
                // The issuer supplies the actual issue date. Service date and original FX survive retries/refunds.
                Field("teljesitesDatum", day), Field("fizetesiHataridoDatum", day), Field("fizmod", invoice.PaymentLabel),
                Field("penznem", invoice.Currency), Field("szamlaNyelve", "en"),
                Field("megjegyzes", invoice.BookkeepingNote),
                invoice.Currency == "HUF" ? null : Field("arfolyamBank", "MNB"),
                invoice.Currency == "HUF" ? null : Field("arfolyam", invoice.HufRate), Field("rendelesSzam", invoice.Reference),
                correction ? Field("helyesbitoszamla", true) : null,
                correction ? Field("helyesbitettSzamlaszam", invoice.OriginalNumber) : null,
                Field("szamlaszamElotag", invoice.Prefix), Field("fizetve", true)),
            new XElement(Invoice + "elado"),
            Field("vevo", new[] { Field("nev", buyer.Name), Field("orszag", buyer.Country), Field("irsz", buyer.PostalCode),
                Field("telepules", buyer.City), Field("cim", string.IsNullOrWhiteSpace(buyer.Region) ? buyer.Address : $"{buyer.Address}, {buyer.Region}"), Field("email", buyer.Email),
                Field("sendEmail", true), Field("adoalany", -1) }),
            Field("tetelek", Field("tetel", new[] { Field("megnevezes", correction ? "Refund of Longevity World Cup athlete entry fee" : "Longevity World Cup athlete entry"),
                Field("mennyiseg", correction ? -1 : 1), Field("mennyisegiEgyseg", correction ? "refund" : "entry"),
                Field("nettoEgysegar", Math.Abs(invoice.Net)), Field("afakulcs", invoice.VatCode),
                Field("nettoErtek", invoice.Net), Field("afaErtek", invoice.Gross - invoice.Net), Field("bruttoErtek", invoice.Gross) }))
        });
    }

    public async Task<string> IssueAsync(EntryInvoice plan, CancellationToken ct)
    {
        var result = await SendAsync("action-xmlagentxmlfile", Build(plan, settings.AgentKey!), ct);
        if (result.Name != Response + "xmlszamlavalasz" || (bool?)result.Element(Response + "sikeres") != true
            || (decimal?)result.Element(Response + "szamlabrutto") != plan.Gross
            || (decimal?)result.Element(Response + "szamlanetto") != plan.Net)
            throw new InvalidDataException("Check the issuer response against the dispatch record.");
        return DocumentNumber(result.Element(Response + "szamlaszam"), plan);
    }

    public async Task<string?> FindAsync(EntryInvoice plan, CancellationToken ct)
    {
        var query = new XElement(Query + "xmlszamlaxml", new XElement(Query + "szamlaagentkulcs", settings.AgentKey),
            new XElement(Query + "szamlaKulsoAzon", plan.Reference));
        XElement document;
        try { document = await SendAsync("action-szamla_agent_xml", query, ct); }
        catch (IssuerError ex) when (ex.Code == 7) { return null; }
        var header = document.Element(Document + "alap");
        var total = document.Element(Document + "osszegek")?.Element(Document + "totalossz");
        if (document.Name != Document + "szamla" || (string?)header?.Element(Document + "tipus") != (plan.OriginalNumber is null ? "SZ" : "HS")
            || (string?)header?.Element(Document + "eszamla") != "3"
            || (string?)header?.Element(Document + "megjegyzes") != plan.BookkeepingNote
            || (string?)header?.Element(Document + "telj") != plan.SupplyDate.ToString("O", CultureInfo.InvariantCulture)
            || (string?)header?.Element(Document + "devizanem") != plan.Currency
            || (decimal?)total?.Element(Document + "brutto") != plan.Gross || (decimal?)total?.Element(Document + "netto") != plan.Net)
            throw new BillingReview("Issuer lookup returned a document with different fiscal details.");
        return DocumentNumber(header?.Element(Document + "szamlaszam"), plan);
    }

    private static string DocumentNumber(XElement? field, EntryInvoice plan)
    {
        var number = field?.Value;
        if (string.IsNullOrWhiteSpace(number) || !number.StartsWith("E-" + plan.Prefix + "-", StringComparison.Ordinal))
            throw new InvalidDataException("The issuer document number or prefix is unexpected.");
        return number;
    }

    private async Task<XElement> SendAsync(string action, XElement data, CancellationToken ct)
    {
        using var client = clients.CreateClient(nameof(SzamlaAgent));
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(data.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/xml"), action, "request.xml");
        using var reply = await client.PostAsync("https://www.szamlazz.hu/szamla/", form, ct);
        if (reply.Headers.TryGetValues("szlahu_error_code", out var codes) && int.TryParse(codes.FirstOrDefault(), out var code) && code != 0)
            throw new IssuerError(code);
        reply.EnsureSuccessStatusCode();
        var xml = XElement.Parse(await reply.Content.ReadAsStringAsync(ct));
        if (int.TryParse((string?)xml.Element(Response + "hibakod"), out var error) && error != 0) throw new IssuerError(error);
        return xml;
    }
}

internal sealed class IssuerError(int code) : Exception($"Számla Agent error {code}.")
{
    public int Code { get; } = code;
}
