using System.Text.Json.Nodes;
using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class DiscountSignupReportServiceTests
{
    private static readonly DateTimeOffset Submitted = new(2026, 5, 12, 9, 0, 0, TimeSpan.Zero);

    private static DiscountSignupApplication Signup(string id, string? invoice = null) =>
        new(id, DiscountCodes.MightyKlaus, Submitted, "Applicant", null, "applicant@example.test", "applicant",
            "full-application", 60m, "USD", true, invoice, null);

    private static BtcpayInvoiceLookupResult PartialPayment => BtcpayInvoiceClient.ParseInvoiceJson(
        """{"status":"Settled","amount":"60","currency":"USD","paidAmount":"42.50"}""");

    [Fact]
    public async Task RetryingAnApplicationNextMonthKeepsItsOriginalReportingPeriod()
    {
        using var fixture = DiscountReportFixture.Create();
        var application = Signup("retry");
        await fixture.Service.RecordApplicationAsync(application);
        await fixture.Service.RecordApplicationAsync(application with
        {
            SubmittedAtUtc = Submitted.AddMonths(1), InvoiceId = "invoice"
        });
        await fixture.Service.UpdatePaymentStatusForInvoiceAsync("invoice", PartialPayment, Submitted.AddMonths(1));

        var report = await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));
        Assert.Equal(1, report.CompletedCount);
        Assert.Equal(1, report.PaidCount);
        Assert.Equal(0, (await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(2))).CompletedCount);
    }

    [Fact]
    public async Task ConfirmedInvoiceCannotBeReassignedToAnotherApplicationOrReplacedOnReplay()
    {
        using var fixture = DiscountReportFixture.Create();
        await fixture.Service.RecordApplicationAsync(Signup("first", "original"));
        await fixture.Service.UpdatePaymentStatusForInvoiceAsync("original", PartialPayment, Submitted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RecordApplicationAsync(Signup("first", "other")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RecordApplicationAsync(Signup("second", "original")));

        var report = await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));
        Assert.Equal(1, report.CompletedCount);
        Assert.Equal(1, report.PaidCount);
        Assert.Contains("original; paid USD 42.5", Assert.Single(fixture.Email.Sent).Body);
    }

    [Fact]
    public async Task CaseOnlySubmissionMismatchCannotSupplyAMissingInvoice()
    {
        using var fixture = DiscountReportFixture.Create();
        await fixture.Service.RecordApplicationAsync(Signup("First"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.RecordApplicationAsync(Signup("first", "someone-elses-invoice")));

        await fixture.Service.RecordApplicationAsync(Signup("First", "original"));
        await fixture.Service.UpdatePaymentStatusForInvoiceAsync("original", PartialPayment, Submitted);
        var report = await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));
        Assert.Equal(1, report.PaidCount);
        Assert.Equal(["original"], fixture.Btcpay.RequestedInvoiceIds);
    }

    [Fact]
    public async Task CaseDistinctInvoiceIdsDoNotSharePayments()
    {
        using var fixture = DiscountReportFixture.Create();
        await fixture.Service.RecordApplicationAsync(Signup("first", "AbC"));
        await fixture.Service.RecordApplicationAsync(Signup("second", "abc"));
        await fixture.Service.UpdatePaymentStatusForInvoiceAsync("AbC", PartialPayment, Submitted);

        var report = await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));
        Assert.Equal(2, report.CompletedCount);
        Assert.Equal(1, report.PaidCount);
        Assert.Equal(42.50m, Assert.Single(report.PaidTotals).Amount);
        Assert.Equal(2, fixture.Btcpay.RequestedInvoiceIds.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task ANewerReceiptSupersedesAPartialPaymentAndSurvivesLateOrEmptyResponses()
    {
        using var fixture = DiscountReportFixture.Create();
        await fixture.Service.RecordApplicationAsync(Signup("first", "invoice"));
        var service = fixture.Service;
        await service.UpdatePaymentStatusForInvoiceAsync("invoice", PartialPayment, Submitted);
        var settled = BtcpayInvoiceClient.ParseInvoiceJson(
            """{"status":"Settled","amount":"60","currency":"USD","paidAmount":"60"}""");
        await service.UpdatePaymentStatusForInvoiceAsync("invoice", settled, Submitted.AddHours(2));
        await service.UpdatePaymentStatusForInvoiceAsync("invoice", PartialPayment, Submitted.AddHours(1));
        fixture.Btcpay.Results["invoice"] = BtcpayInvoiceClient.ParseInvoiceJson(
            """{"status":"Settled","amount":"60","currency":"EUR","paidAmount":"0"}""");

        var report = await service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));
        Assert.Equal(new DiscountSignupPaidTotal("USD", 60m), Assert.Single(report.PaidTotals));
    }

    [Fact]
    public async Task ReportFindsOnlyUnambiguousRecoveredApplicationPaymentsDuringProviderOutage()
    {
        using var fixture = DiscountReportFixture.Create();
        var payments = new ApplicationPaymentStore(fixture.Database);
        void Recover(string submission, string invoice, string type = "application", string store = "store")
        {
            var config = new Config { BTCPayBaseUrl = "https://pay.example.test/", BTCPayStoreId = store };
            var request = new BtcpayInvoiceCreateRequest(60m, "USD", "order-" + invoice, null, null,
                new Dictionary<string, object?> { ["submissionId"] = submission, ["submissionType"] = type });
            payments.Register(config, request, Submitted);
            var now = Submitted.AddMinutes(2);
            var lease = payments.TryClaim(request.OrderId, now)!;
            payments.Save(lease, lease.Payment with
            {
                InvoiceId = invoice, State = "Sent", PaidInvoice = PartialPayment,
                PaymentObservedAtUtc = now, SentAtUtc = now
            }, now);
        }

        // The checkout response was lost. Only the reconciliation worker received these invoices.
        Recover("paid", "late-invoice");
        Recover("ambiguous", "one");
        Recover("ambiguous", "two");
        Recover("different-store", "other-store", store: "elsewhere");
        Recover("different-kind", "result-invoice", type: "result");
        Recover("somebody-else", "wrong-owner");
        fixture.Btcpay.Results["wrong-owner"] = PartialPayment;
        await fixture.Service.RecordApplicationAsync(Signup("linked-to-another-submission", "wrong-owner"));
        foreach (var id in new[] { "paid", "ambiguous", "different-store", "different-kind" })
            await fixture.Service.RecordApplicationAsync(Signup(id));

        var result = await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));

        Assert.Equal(5, result.CompletedCount);
        Assert.Equal(1, result.PaidCount);
        Assert.Equal(42.50m, Assert.Single(result.PaidTotals).Amount);
        Assert.Contains("late-invoice; paid USD 42.5", Assert.Single(fixture.Email.Sent).Body);
        Assert.Equal(["late-invoice"], fixture.Btcpay.RequestedInvoiceIds);
    }

    [Fact]
    public async Task OlderUnpaidRefreshCannotEraseAConfirmedPartialPayment()
    {
        using var fixture = DiscountReportFixture.Create();
        await fixture.Service.RecordApplicationAsync(Signup("paid", "invoice"));
        await fixture.Service.UpdatePaymentStatusForInvoiceAsync("invoice", PartialPayment, Submitted.AddHours(1));
        fixture.Btcpay.Results["invoice"] = BtcpayInvoiceClient.ParseInvoiceJson(
            """{"status":"New","amount":"60","currency":"USD","paidAmount":"0"}""");

        var result = await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));

        Assert.Equal(1, result.PaidCount);
        Assert.Equal(42.50m, Assert.Single(result.PaidTotals).Amount);
        Assert.Contains("invoice; paid USD 42.5", Assert.Single(fixture.Email.Sent).Body);
    }

    [Fact]
    public async Task OverlappingRequestsDeliverOneReportAndARejectedDeliveryCanBeRetried()
    {
        using var fixture = DiscountReportFixture.Create();
        var date = Submitted.AddMonths(1);
        fixture.Email.BeforeDelivery = () => throw new InvalidOperationException("rejected");
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.SendPreviousMonthReportAsync(date));

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Email.BeforeDelivery = () => { entered.TrySetResult(); return release.Task; };
        var first = fixture.Service.SendPreviousMonthReportAsync(date);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = fixture.Service.SendPreviousMonthReportAsync(date);
        release.SetResult();

        var results = await Task.WhenAll(first, second);
        Assert.Single(results, item => item.Sent);
        Assert.Single(results, item => item.Reason == "already sent");
        Assert.Single(fixture.Email.Sent);
    }

    [Fact]
    public async Task AmbiguousDisplayNamesDoNotGrantAcceptanceToAnUnmatchedSignup()
    {
        using var fixture = DiscountReportFixture.Create();
        foreach (var slug in new[] { "alex_one", "alex_two" })
            fixture.Athletes.Snapshot.Add(new JsonObject { ["AthleteSlug"] = slug, ["DisplayName"] = "Alex" });
        await fixture.Service.RecordApplicationAsync(Signup("unknown") with { DisplayName = "Alex" });
        await fixture.Service.RecordApplicationAsync(Signup("known") with { DisplayName = "Alex", ExpectedAthleteSlug = "alex-two" });

        var result = await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));

        Assert.Equal(1, result.AcceptedCount);
        var body = Assert.Single(fixture.Email.Sent).Body;
        Assert.Contains("accepted as alex_two", body);
        Assert.DoesNotContain("accepted as alex_one", body);
    }

    [Fact]
    public async Task DiagnosticsExcludeInvoiceDetailsAndReportRecipients()
    {
        using var fixture = DiscountReportFixture.Create();
        await fixture.Service.RecordApplicationAsync(Signup("private", "private-invoice"));
        fixture.Btcpay.Results["private-invoice"] = BtcpayInvoiceLookupResult.Failure("name@example.test");

        var result = await fixture.Service.SendPreviousMonthReportAsync(Submitted.AddMonths(1));

        Assert.True(result.Sent);
        Assert.NotEmpty(fixture.Log.Messages);
        Assert.All(fixture.Log.Messages, text =>
        {
            Assert.DoesNotContain("private-invoice", text);
            Assert.DoesNotContain("@", text);
        });
    }

    [Fact]
    public async Task SendReportForPeriodCountsCompletedPaidAndAcceptedApplications()
    {
        using var fixture = DiscountReportFixture.Create();
        var periodStart = DateTimeOffset.Parse("2026-05-01T00:00:00Z");
        var periodEnd = DateTimeOffset.Parse("2026-06-01T00:00:00Z");
        var generatedAt = DateTimeOffset.Parse("2026-06-04T08:00:00Z");

        fixture.Athletes.Snapshot.Add(new JsonObject
        {
            ["AthleteSlug"] = "accepted_alice",
            ["Name"] = "Accepted Alice",
            ["DisplayName"] = "Alice Leader"
        });
        fixture.Btcpay.Results["inv-paid"] = BtcpayInvoiceClient.ParseInvoiceJson(
            """
            {
              "status": "Settled",
              "additionalStatus": "PaidLate",
              "amount": "60.00",
              "currency": "USD",
              "paidAmount": "42.50",
              "checkoutLink": "https://btcpay.example.test/i/inv-paid",
              "buyer": { "email": "alice@example.test" },
              "metadata": { "athleteName": "Accepted Alice" }
            }
            """);
        fixture.Btcpay.Results["inv-open"] = BtcpayInvoiceClient.ParseInvoiceJson(
            """
            {
              "status": "New",
              "amount": "60.00",
              "currency": "USD",
              "paidAmount": "0",
              "checkoutLink": "https://btcpay.example.test/i/inv-open"
            }
            """);

        await fixture.Service.RecordApplicationAsync(new DiscountSignupApplication(
            "sub-paid",
            DiscountCodes.MightyKlaus,
            DateTimeOffset.Parse("2026-05-12T10:00:00Z"),
            "Accepted Alice",
            "Alice Leader",
            "alice@example.test",
            "accepted_alice",
            "full-application",
            60m,
            "USD",
            PaymentRequired: true,
            "inv-paid",
            "https://btcpay.example.test/i/inv-paid"));
        await fixture.Service.RecordApplicationAsync(new DiscountSignupApplication(
            "sub-open",
            DiscountCodes.MightyKlaus,
            DateTimeOffset.Parse("2026-05-20T10:00:00Z"),
            "Pending Bob",
            null,
            "bob@example.test",
            "pending_bob",
            "full-application",
            60m,
            "USD",
            PaymentRequired: true,
            "inv-open",
            "https://btcpay.example.test/i/inv-open"));
        await fixture.Service.RecordApplicationAsync(new DiscountSignupApplication(
            "sub-result-upload",
            DiscountCodes.MightyKlaus,
            DateTimeOffset.Parse("2026-05-22T10:00:00Z"),
            "Existing Athlete",
            null,
            "existing@example.test",
            "existing_athlete",
            "result-upload",
            60m,
            "USD",
            PaymentRequired: true,
            "inv-result",
            "https://btcpay.example.test/i/inv-result"));

        var result = await fixture.Service.SendReportForPeriodAsync(
            DiscountCodes.MightyKlaus,
            periodStart,
            periodEnd,
            generatedAt);

        Assert.True(result.Sent);
        Assert.Equal(2, result.CompletedCount);
        Assert.Equal(1, result.PaidCount);
        Assert.Equal(1, result.AcceptedCount);
        var paidTotal = Assert.Single(result.PaidTotals);
        Assert.Equal("USD", paidTotal.Currency);
        Assert.Equal(42.50m, paidTotal.Amount);
        Assert.Equal(["inv-paid", "inv-open"], fixture.Btcpay.RequestedInvoiceIds);

        var sent = Assert.Single(fixture.Email.Sent);
        Assert.Equal(
            [DiscountSignupReportService.DefaultRecipientEmail, DiscountSignupReportService.MightyKlausRecipientEmail],
            sent.RecipientEmails);
        Assert.Contains("[LWC] MightyKlaus discount signup report: 2026-05", sent.Subject);
        Assert.Contains("- Full applications completed: 2", sent.Body);
        Assert.Contains("- Paid applications: 1", sent.Body);
        Assert.Contains("- Total paid: USD 42.5", sent.Body);
        Assert.Contains("- Accepted into leaderboard: 1", sent.Body);
        Assert.Contains("Alice Leader <alice@example.test>; inv-paid; paid USD 42.5; accepted as accepted_alice", sent.Body);
        Assert.Contains("Pending Bob <bob@example.test>; inv-open; not paid (New); not accepted yet", sent.Body);
        Assert.DoesNotContain("Existing Athlete", sent.Body);

        var duplicate = await fixture.Service.SendReportForPeriodAsync(
            DiscountCodes.MightyKlaus,
            periodStart,
            periodEnd,
            generatedAt);

        Assert.False(duplicate.Sent);
        Assert.Equal("already sent", duplicate.Reason);
        Assert.Single(fixture.Email.Sent);
    }

    [Fact]
    public void GetReportRecipientEmailsAddsMightyKlausRecipientWithoutDuplicatingConfiguredRecipients()
    {
        var recipients = DiscountSignupReportService.GetReportRecipientEmails(
            "owner@example.test; klaus@klaustownsend.com, OWNER@example.test");

        Assert.Equal(
            ["owner@example.test", DiscountSignupReportService.MightyKlausRecipientEmail],
            recipients);
    }

    [Theory]
    [InlineData("mightyklaus", "full-application", true)]
    [InlineData("MIGHTYKLAUS", "full-application", true)]
    [InlineData("mightyklaus", "result-upload", false)]
    [InlineData("mightyklaus", "edit-request", false)]
    [InlineData("other", "full-application", false)]
    [InlineData(null, "full-application", false)]
    public void ShouldTrackDiscountSignupTracksOnlyMightyKlausFullApplications(string? discountCode, string submissionKind, bool expected)
    {
        Assert.Equal(expected, DiscountSignupReportService.ShouldTrackDiscountSignup(discountCode, submissionKind));
    }

    [Fact]
    public void BtcpayInvoiceParserTreatsPositivePaidAmountAsPaid()
    {
        var invoice = BtcpayInvoiceClient.ParseInvoiceJson(
            """
            {
              "status": "Processing",
              "amount": "60",
              "currency": "USD",
              "paidAmount": "10.25"
            }
            """);

        Assert.True(invoice.Success);
        Assert.True(invoice.IsPaid);
        Assert.Equal(60m, invoice.Amount);
        Assert.Equal(10.25m, invoice.PaidAmount);
    }

    private sealed class DiscountReportFixture : IDisposable
    {
        private readonly string _root;

        private DiscountReportFixture(
            string root,
            DatabaseManager database,
            FakeAthleteSnapshotProvider athletes,
            FakeBtcpayInvoiceClient btcpay,
            RecordingReportEmailSender email,
            DiscountSignupReportService service,
            EmailTestLogger<DiscountSignupReportService> log)
        {
            _root = root;
            Database = database;
            Athletes = athletes;
            Btcpay = btcpay;
            Email = email;
            Service = service;
            Log = log;
        }

        public DatabaseManager Database { get; }
        public FakeAthleteSnapshotProvider Athletes { get; }
        public FakeBtcpayInvoiceClient Btcpay { get; }
        public RecordingReportEmailSender Email { get; }
        public DiscountSignupReportService Service { get; }
        public EmailTestLogger<DiscountSignupReportService> Log { get; }

        public static DiscountReportFixture Create()
        {
            var root = Path.Combine(Path.GetTempPath(), "lwc-discount-report-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            var database = new DatabaseManager(dbPath: Path.Combine(root, "test.db"));
            var athletes = new FakeAthleteSnapshotProvider();
            var btcpay = new FakeBtcpayInvoiceClient();
            var email = new RecordingReportEmailSender();
            var config = new Config
            {
                BTCPayBaseUrl = "https://pay.example.test",
                BTCPayStoreId = "store",
                EmailFrom = "from@example.test",
                SmtpServer = "smtp.example.test",
                SmtpPort = 587,
                SmtpUser = "smtp-user",
                SmtpPassword = "smtp-password"
            };
            var log = new EmailTestLogger<DiscountSignupReportService>();
            var service = new DiscountSignupReportService(
                database,
                athletes,
                btcpay,
                email,
                config,
                new ApplicationPaymentStore(database),
                log);

            return new DiscountReportFixture(root, database, athletes, btcpay, email, service, log);
        }

        public void Dispose()
        {
            Service.Dispose();
            Database.Dispose();
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch
            {
            }
        }
    }

    private sealed class FakeAthleteSnapshotProvider : IAthleteSnapshotProvider
    {
        public JsonArray Snapshot { get; } = [];

        public JsonArray GetAthletesSnapshot() => (JsonArray)Snapshot.DeepClone();
    }

    private sealed class FakeBtcpayInvoiceClient : IBtcpayInvoiceClient
    {
        public Task<BtcpayInvoiceRecoveryResult> FindInvoiceByOrderIdAsync(Config config, string orderId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Dictionary<string, BtcpayInvoiceLookupResult> Results { get; } = new(StringComparer.Ordinal);
        public List<string> RequestedInvoiceIds { get; } = [];

        public Task<BtcpayInvoiceCreateResult> CreateInvoiceAsync(Config config, BtcpayInvoiceCreateRequest request, CancellationToken ct = default)
            => Task.FromResult(BtcpayInvoiceCreateResult.Failure("not used"));

        public Task<BtcpayInvoiceLookupResult> GetInvoiceAsync(Config config, string invoiceId, CancellationToken ct = default)
        {
            RequestedInvoiceIds.Add(invoiceId);
            return Task.FromResult(
                Results.TryGetValue(invoiceId, out var result)
                    ? result
                    : BtcpayInvoiceLookupResult.Failure("missing fake invoice"));
        }
    }

    private sealed class RecordingReportEmailSender : IDiscountSignupReportEmailSender
    {
        public List<SentEmail> Sent { get; } = [];
        public Func<Task>? BeforeDelivery { get; set; }

        public async Task SendAsync(Config config, IReadOnlyList<string> recipientEmails, string subject, string textBody, CancellationToken ct = default)
        {
            if (BeforeDelivery is not null) await BeforeDelivery();
            lock (Sent) Sent.Add(new SentEmail([.. recipientEmails], subject, textBody));
        }
    }

    private sealed record SentEmail(IReadOnlyList<string> RecipientEmails, string Subject, string Body);
}
