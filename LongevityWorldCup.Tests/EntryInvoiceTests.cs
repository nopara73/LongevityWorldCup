using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Business.EntryBilling;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class EntryInvoiceTests
{
    [Fact]
    public async Task SettledEntryAndRepeatedPartialRefunds_KeepPayerCurrencyVatAndOriginalDocument()
    {
        using var f = new Fixture();
        f.Register("older", enroll: false);
        f.Register();
        f.Api.Status = "Processing";
        await f.Run();
        Assert.Empty(f.Api.Documents);
        f.Api.Status = "Settled";
        f.Clock.Advance(TimeSpan.FromMinutes(5));
        await Task.WhenAll(f.Run(), f.Run());
        var sale = Assert.Single(f.Store.Issued("entry"));
        Assert.Equal("E-TEST-1", sale.Number);
        Assert.Equal(78.74m, sale.Plan.Net);
        Assert.Equal(321.97m, sale.Plan.HufRate);
        Assert.Equal(new DateOnly(2026, 2, 6), sale.Plan.SupplyDate);
        Assert.Equal(("USD", 100m, "pi_fixture", "inv_fixture"), (sale.Plan.Currency, sale.Plan.Gross, sale.Plan.Payment.TransactionId, sale.Plan.Payment.InvoiceId));
        var xml = f.Api.Documents["entry"];
        Assert.Equal("payer@example.test", Value(xml, "email"));
        Assert.Equal("Payer & Example", Value(xml, "nev"));
        Assert.Equal("true", Value(xml, "sendEmail"));
        Assert.Equal("-1", Value(xml, "adoalany"));
        Assert.Equal("true", Value(xml, "eszamla"));
        Assert.Equal("27", Value(xml, "afakulcs"));
        Assert.Null(xml.Descendants().SingleOrDefault(e => e.Name.LocalName == "keltDatum"));
        Assert.Empty(f.Store.Issued("older"));

        f.Api.Refunds = [new("re_one", 3333), new("re_two", 6667), new("re_pending", 500, "pending"), new("re_failed", 500, "failed")];
        f.Clock.Advance(TimeSpan.FromHours(2));
        for (var i = 0; i < 4; i++) await f.Run();
        var documents = f.Store.Issued("entry");
        Assert.Equal(3, documents.Count);
        Assert.Equal(0m, documents.Sum(d => d.Plan.Net));
        Assert.Equal(0m, documents.Sum(d => d.Plan.Gross));
        foreach (var credit in documents.Skip(1))
        {
            var issued = f.Api.Documents[credit.Plan.Reference];
            Assert.Equal(sale.Number, Value(issued, "helyesbitettSzamlaszam"));
            Assert.Contains(issued.Descendants(), e => e.Name.LocalName == "mennyiseg" && e.Value == "-1");
            Assert.Equal(321.97m, credit.Plan.HufRate);
            Assert.Equal("payer@example.test", Value(issued, "email"));
        }
        f.Store.RecordRefund("entry", "re_one", 33.33m, "USD", f.Clock.GetUtcNow());
        Assert.Throws<BillingReview>(() => f.Store.RecordRefund("entry", "re_one", 34, "USD", f.Clock.GetUtcNow()));
        Assert.Throws<BillingReview>(() => f.Store.RecordRefund("entry", "re_other", 1, "USD", f.Clock.GetUtcNow()));
        Assert.Throws<BillingReview>(() => f.Store.RecordRefund("older", "re_backfill", 1, "USD", f.Clock.GetUtcNow()));
        Assert.Equal(3, f.Api.PostCount);
        f.Api.Refunds = [new("re_one", 3333, "failed")];
        f.Clock.Advance(TimeSpan.FromHours(2));
        await f.Run();
        Assert.Contains("changed status", f.RefundReview());
        Assert.Equal(3, f.Api.PostCount);
    }

    [Theory]
    [InlineData("USD", 0.01)]
    [InlineData("HUF", 1)]
    public void GrossPricesAndCredits_SatisfyIssuerArithmeticAtEachRate(string currency, decimal unit)
    {
        var payment = new EntrySettlement("inv_test", "pi_test", "STRIPE", currency, 100, DateTimeOffset.UnixEpoch);
        var precision = currency == "HUF" ? 0 : 2;
        foreach (var rate in new[] { 0, 5, 18, 27 })
        {
            var code = rate == 0 ? "AAM" : rate.ToString(CultureInfo.InvariantCulture);
            for (var cents = 1; cents <= 350; cents++)
            {
                var gross = cents * unit;
                var remaining = (cents / 3) * unit;
                decimal Net(decimal g) => g - Math.Round(g * rate / (100 + rate), precision, MidpointRounding.AwayFromZero);
                var sale = new EntryInvoice("entry", "entry", payment, Buyer(), currency, gross, Net(gross), code,
                    new(2026, 2, 5), 1m, "card", "TEST");
                var credit = sale with { OriginalNumber = "E-TEST-1", Gross = remaining - gross, Net = Net(remaining) - sale.Net, PreviousGross = gross };
                foreach (var plan in new[] { sale, credit })
                {
                    var lines = plan.Lines();
                    Assert.Equal(plan.Gross, lines.Sum(l => l.Gross));
                    Assert.Equal(plan.Net, lines.Sum(l => l.Net));
                    Assert.All(lines, line => Assert.Equal(Math.Round(line.Net * rate / 100, precision, MidpointRounding.AwayFromZero), line.Vat));
                }
            }
        }
    }

    [Fact]
    public async Task ConfirmedHungarianExemption_InForints_DoesNotConvertCurrency()
    {
        using var f = new Fixture();
        f.Api.Currency = "HUF";
        f.Settings.ExchangeRateBank = null;
        f.Settings.PrivateBuyerHungarianVat["HU"] = new() { Code = "AAM", From = new(2026, 1, 1) };
        var buyer = Buyer();
        buyer.Country = "HU";
        f.Register(buyer: buyer);
        await f.Run();
        var plan = Assert.Single(f.Store.Issued("entry")).Plan;
        Assert.Equal(plan.Net, plan.Gross);
        Assert.Equal("AAM", Value(f.Api.Documents["entry"], "afakulcs"));
        Assert.DoesNotContain(f.Api.Documents["entry"].Descendants(), e => e.Name.LocalName == "arfolyam");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LostResponseAfterDispatch_OnlyQueriesAcrossRestart(bool refund)
    {
        using var f = new Fixture();
        f.Register();
        if (refund)
        {
            await f.Run();
            f.Store.RecordRefund("entry", "re_partial", 12.34m, "USD", f.Clock.GetUtcNow());
        }
        f.Api.LoseNextResponse = true;
        await f.Run();
        var reference = refund ? "refund-re_partial" : "entry";
        Assert.Equal("Sending", f.State(reference));
        f.Restart();
        f.Clock.Advance(TimeSpan.FromMinutes(3));
        await f.Run();
        Assert.Equal("Issued", f.State(reference));
        Assert.Equal(refund ? 2 : 1, f.Api.PostCount);
        Assert.Equal(2, f.Api.Queries.Count(q => q == reference));
    }

    [Theory]
    [InlineData("unapproved country")]
    [InlineData("rule starts tomorrow")]
    [InlineData("business")]
    [InlineData("paper delivery")]
    [InlineData("unverified supply date")]
    [InlineData("marked paid")]
    [InlineData("different amount")]
    [InlineData("different order")]
    public async Task UnresolvedEvidence_HoldsForBookkeeping_AndLinksManualCorrections(string reason)
    {
        using var f = new Fixture();
        var buyer = Buyer();
        switch (reason)
        {
            case "unapproved country": buyer.Country = "US"; break;
            case "rule starts tomorrow": f.Settings.PrivateBuyerHungarianVat["DE"].From = new(2026, 2, 7); break;
            case "business": buyer.BuyerType = "business"; break;
            case "paper delivery": buyer.EmailConsent = false; break;
            case "unverified supply date": f.Settings.SupplyOnPaymentVerified = false; break;
            case "marked paid": f.Api.AdditionalStatus = "Marked"; break;
            case "different amount": f.Api.Gross = 50; break;
            case "different order": f.Api.OrderId = "other"; break;
        }
        f.Register(buyer: buyer);
        await f.Run();
        Assert.Equal("Review", f.State("entry"));
        Assert.Empty(f.Api.Documents);
        f.Store.LinkManualDocument("entry", "entry", "TEST-MANUAL-1");
        f.Store.RecordRefund("entry", "re_manual", 10, "USD", f.Clock.GetUtcNow());
        await f.Run();
        Assert.Equal("Review", f.State("refund-re_manual"));
        f.Store.LinkManualDocument("entry", "refund-re_manual", "TEST-MANUAL-2");
        f.Store.LinkManualDocument("entry", "refund-re_manual", "TEST-MANUAL-2");
        f.Store.LinkManualDocument("entry", "address-fix", "TEST-MANUAL-3");
        Assert.Equal("Manual", f.State("address-fix"));
        Assert.Empty(f.Api.Documents);
    }

    [Fact]
    public async Task MissingDocumentAfterAmbiguousDispatch_RequiresExplicitReviewBeforeRetry()
    {
        using var f = new Fixture();
        f.Register();
        f.Api.LoseNextResponse = true;
        await f.Run();
        f.Api.Documents.Clear();
        f.Clock.Advance(TimeSpan.FromDays(1));
        await f.Run();
        await f.Run();
        Assert.Equal("Review", f.State("entry"));
        Assert.Equal(1, f.Api.PostCount);
        f.Store.RetryAfterReview("entry");
        await f.Run();
        Assert.Equal("Issued", f.State("entry"));
        Assert.Equal(2, f.Api.PostCount);
        Assert.Throws<BillingReview>(() => f.Store.RetryAfterReview("entry"));
    }

    private static string Value(XElement xml, string field) => xml.Descendants().Single(e => e.Name.LocalName == field).Value;
    private static string Total(XElement xml, string field) => xml.Descendants().Where(e => e.Name.LocalName == field)
        .Sum(e => (decimal)e).ToString(CultureInfo.InvariantCulture);
    internal static InvoiceBuyer Buyer() => new() { Name = "Payer & Example", Email = "payer@example.test", City = "Fixture City",
        Address = "1 Example Street", Country = "DE", PostalCode = "12345", BuyerType = "private", EmailConsent = true };
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.Parse("2026-02-06T10:00:00Z", CultureInfo.InvariantCulture);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now += duration;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "LwcEntryInvoices", Guid.NewGuid().ToString("N"));
        private readonly Config _config = new() { BTCPayBaseUrl = "https://pay.example.test", BTCPayStoreId = "store_fixture", BTCPayGreenfieldApiKey = "test-only" };
        private DatabaseManager Db { get; set; } = null!;
        private ApplicationPaymentStore Payments { get; set; } = null!;
        public EntryInvoiceStore Store { get; private set; } = null!;
        public Clock Clock { get; } = new();
        public Providers Api { get; } = new();
        public EntryInvoicingOptions Settings { get; } = new() { AgentKey = "test-only", StripeReadKey = "test-only",
            InvoicePrefix = "TEST", ExchangeRateBank = "MNB", SupplyOnPaymentVerified = true,
            PrivateBuyerHungarianVat = { ["DE"] = new() { Code = "27", From = new(2026, 1, 1) } },
            PaymentMethodLabels = { ["STRIPE"] = "bankkártya" } };

        public Fixture() => Restart();
        public void Restart()
        {
            Db?.Dispose();
            Db = new(dbPath: Path.Combine(_root, "test.db"));
            Payments = new(Db);
            Store = new(Db);
        }
        public void Register(string order = "entry", bool enroll = true, InvoiceBuyer? buyer = null)
        {
            BtcpayInvoiceCreateRequest request = new(100, Api.Currency, order, "athlete@example.test", "Athlete Fixture", new Dictionary<string, object?> { ["submissionType"] = "application" });
            Payments.Register(_config, request, Clock.GetUtcNow().AddDays(-2));
            Payments.AttachInvoice(order, enroll ? "inv_fixture" : "older_invoice");
            if (!enroll) return;
            var key = Store.Enroll(request);
            Store.AttachCheckout(key, "https://pay.example.test/i/inv_fixture/STRIPE");
            Store.SaveBuyer(key, buyer ?? Buyer());
        }
        public Task Run() => new EntryInvoiceWorker(Store, Payments, new(Api, _config), new(Api), new(Api, Settings), new(Api, Settings, Store),
            Settings, Clock, NullLogger<EntryInvoiceWorker>.Instance).RunOnceAsync(default);
        public string? State(string reference) => Db.Run(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = "SELECT State FROM EntryInvoiceDocuments WHERE Reference=$ref";
            command.Parameters.AddWithValue("$ref", reference);
            return command.ExecuteScalar() as string;
        });
        public string? RefundReview() => Db.Run(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = "SELECT RefundReview FROM EntryInvoiceOrders WHERE OrderId='entry'";
            return command.ExecuteScalar() as string;
        });
        public void Dispose() { Db.Dispose(); Api.Dispose(); Directory.Delete(_root, true); }
    }

    private sealed record Refund(string Id, int Amount, string Status = "succeeded");
    private sealed class Providers : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<string, XElement> Documents { get; } = [];
        public List<string> Queries { get; } = [];
        public Refund[] Refunds { get; set; } = [];
        public string Status { get; set; } = "Settled";
        public string AdditionalStatus { get; set; } = "None";
        public decimal Gross { get; set; } = 100;
        public string OrderId { get; set; } = "entry";
        public string Currency { get; set; } = "USD";
        public bool LoseNextResponse { get; set; }
        public int PostCount { get; private set; }
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "pay.example.test")
            {
                Assert.Equal("token", request.Headers.Authorization?.Scheme);
                if (uri.AbsolutePath.EndsWith("/payment-methods"))
                    return Json(new[] { new { paymentMethodId = "STRIPE", currency = Currency, payments = new[] {
                        new { id = "pi_fixture", status = "Settled", value = "100.00", receivedDate = 1770334200L } } } });
                return Json(new { id = "inv_fixture", storeId = "store_fixture", status = Status, additionalStatus = AdditionalStatus,
                    amount = "100.00", paidAmount = Gross, currency = Currency, metadata = new { orderId = OrderId } });
            }
            if (uri.Host == "www.mnb.hu")
                return Text("""
                    <table class="pricetable"><thead><tr><th></th><th>USD</th></tr><tr><th></th><th>USA dollár</th></tr>
                    <tr><th></th><th>1</th></tr></thead><tbody><tr><td>2026. február 5., csütörtök</td><td>321,97</td></tr>
                    </tbody></table>
                    """);
            if (uri.Host == "api.stripe.com")
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Contains("payment_intent=pi_fixture", uri.Query);
                return Json(new { data = Refunds.Select(r => new { id = r.Id, amount = r.Amount, status = r.Status,
                    currency = "usd", created = 1770450000L, payment_intent = "pi_fixture" }), has_more = false });
            }
            Assert.Equal("www.szamlazz.hu", uri.Host);
            var part = Assert.Single(Assert.IsType<MultipartFormDataContent>(request.Content));
            var xml = XElement.Parse(await part.ReadAsStringAsync(ct));
            var reference = Value(xml, "szamlaKulsoAzon");
            var action = part.Headers.ContentDisposition!.Name!.Trim('"');
            if (action == "action-szamla_agent_xml")
            {
                Queries.Add(reference);
                if (!Documents.TryGetValue(reference, out var found))
                {
                    var missing = Text("Missing");
                    missing.Headers.Add("szlahu_error_code", "7");
                    return missing;
                }
                return Text($"""
                    <szamla xmlns="http://www.szamlazz.hu/szamla"><alap><szamlaszam>E-TEST-{Documents.Count}</szamlaszam>
                    <tipus>{(reference == "entry" ? "SZ" : "HS")}</tipus><eszamla>3</eszamla><devizanem>USD</devizanem>
                    <megjegyzes>{Value(found, "megjegyzes")}</megjegyzes><telj>{Value(found, "teljesitesDatum")}</telj></alap>
                    <osszegek><totalossz><brutto>{Total(found, "bruttoErtek")}</brutto><netto>{Total(found, "nettoErtek")}</netto></totalossz></osszegek></szamla>
                    """);
            }
            Assert.Equal("action-xmlagentxmlfile", action);
            foreach (var item in xml.Descendants().Where(e => e.Name.LocalName == "tetel"))
            {
                decimal Amount(string tag) => decimal.Parse(Value(item, tag), CultureInfo.InvariantCulture);
                var rate = Value(item, "afakulcs") == "AAM" ? 0m : Amount("afakulcs");
                Assert.Equal(Amount("nettoEgysegar") * Amount("mennyiseg"), Amount("nettoErtek"));
                Assert.Equal(Math.Round(Amount("nettoErtek") * rate / 100, Currency == "HUF" ? 0 : 2, MidpointRounding.AwayFromZero), Amount("afaErtek"));
                Assert.Equal(Amount("nettoErtek") + Amount("afaErtek"), Amount("bruttoErtek"));
            }
            PostCount++;
            Documents.Add(reference, xml);
            if (LoseNextResponse) { LoseNextResponse = false; throw new HttpRequestException("Synthetic lost response."); }
            return Text($"""
                <xmlszamlavalasz xmlns="http://www.szamlazz.hu/xmlszamlavalasz"><sikeres>true</sikeres>
                <szamlaszam>E-TEST-{Documents.Count}</szamlaszam><szamlabrutto>{Total(xml, "bruttoErtek")}</szamlabrutto>
                <szamlanetto>{Total(xml, "nettoErtek")}</szamlanetto></xmlszamlavalasz>
                """);
        }
        private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
        private static HttpResponseMessage Text(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value) };
    }
}
