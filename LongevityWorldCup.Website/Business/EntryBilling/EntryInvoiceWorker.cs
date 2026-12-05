namespace LongevityWorldCup.Website.Business.EntryBilling;

internal sealed class EntryInvoiceWorker(EntryInvoiceStore store, ApplicationPaymentStore payments, EntryPaymentEvidence evidence,
    MnbExchangeRates rates, SzamlaAgent issuer, StripeEntryRefunds refunds, EntryInvoicingOptions settings,
    TimeProvider clock, ILogger<EntryInvoiceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Entry invoice queue unavailable ({ErrorType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task RunOnceAsync(CancellationToken ct)
    {
        foreach (var work in store.Due(clock.GetUtcNow()))
        {
            ct.ThrowIfCancellationRequested();
            var current = work;
            try
            {
                if (string.IsNullOrWhiteSpace(settings.AgentKey))
                    throw new InvalidOperationException("Configure Számla Agent.");
                if (work.State == "Sending")
                {
                    // POST may have succeeded just before shutdown. From this state we only ever query.
                    var recovered = await issuer.FindAsync(work.Plan!, ct);
                    if (recovered is null) throw new BillingReview("No matching issuer document found after dispatch. Check the issuer before authorizing another attempt.");
                    store.Complete(work.Reference, recovered);
                    continue;
                }
                var plan = work.RefundId is null ? await PrepareSaleAsync(work, ct) : PrepareCorrection(work);
                if (plan is null)
                {
                    store.Defer(work, "Pending", null, clock.GetUtcNow().AddMinutes(5));
                    continue;
                }
                // Also covers restoring a backup that predates an accepted POST or an operator's repair.
                var existing = await issuer.FindAsync(plan, ct);
                if (!store.BeginIssue(plan, clock.GetUtcNow())) continue;
                current = work with { State = "Sending", Plan = plan };
                var number = existing ?? await issuer.IssueAsync(plan, ct);
                store.Complete(work.Reference, number);
            }
            catch (BillingReview ex)
            {
                store.Defer(current, "Review", ex.Message, clock.GetUtcNow());
                logger.LogError("Entry invoice {Reference} needs bookkeeping review. {Reason}", work.Reference, ex.Message);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Persist only a code/type. Provider payloads can contain private billing information.
                var reason = ex is IssuerError error ? error.Message : ex.GetType().Name;
                store.Defer(current, current.State, reason, clock.GetUtcNow().AddMinutes(2));
                logger.LogWarning("Entry invoice {Reference} will retry {State} ({Reason}).", work.Reference, current.State, reason);
            }
        }
        foreach (var sale in store.DueRefundChecks(clock.GetUtcNow()))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await refunds.CheckAsync(sale, ct);
                store.ScheduleRefundCheck(sale.OrderId, clock.GetUtcNow().AddHours(1), null);
            }
            catch (BillingReview ex)
            {
                store.ScheduleRefundCheck(sale.OrderId, clock.GetUtcNow(), ex.Message);
                logger.LogWarning("Entry {OrderId} needs provider refund reconciliation. {Reason}", sale.OrderId, ex.Message);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                store.ScheduleRefundCheck(sale.OrderId, clock.GetUtcNow().AddMinutes(5), null);
                logger.LogWarning("Entry {OrderId} refund lookup will retry ({ErrorType}).", sale.OrderId, ex.GetType().Name);
            }
        }
    }

    private async Task<EntryInvoice?> PrepareSaleAsync(InvoiceWork work, CancellationToken ct)
    {
        var order = payments.GetByOrder(work.OrderId)!;
        var payment = work.Settlement ?? await evidence.ReadAsync(order, work, ct);
        if (payment is null) return null;
        if (payment.PaidAt.ToUnixTimeSeconds() < order.CreatedAtUtc.ToUnixTimeSeconds() || payment.PaidAt > clock.GetUtcNow().AddMinutes(1))
            throw new BillingReview("Verify the transaction date against the original order.");
        if (work.Settlement is null) payment = store.SaveSettlement(work.OrderId, payment);
        if (payment.Method == "STRIPE" && payment.PaidCurrency != work.Currency)
            throw new BillingReview("Reconcile the card presentment currency with the contracted entry fee.");
        if (!settings.SupplyOnPaymentVerified)
            throw new BillingReview("Establish the supply date and whether an advance and final invoice are required.");
        var buyer = work.Buyer;
        if (buyer is not { BuyerType: "private", EmailConsent: true } || !string.IsNullOrEmpty(buyer.BusinessTaxId)
            || !InvoiceBuyer.Countries.ContainsKey(buyer.Country) || string.IsNullOrWhiteSpace(buyer.PostalCode))
            throw new BillingReview("Verify the payer, business status, billing address and delivery method.");
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(payment.PaidAt, EntryInvoice.Budapest).DateTime);
        if (!settings.PrivateBuyerHungarianVat.TryGetValue(buyer.Country, out var rule) || rule.From is null
            || date < rule.From || date > rule.Through || string.IsNullOrWhiteSpace(rule.Code))
            throw new BillingReview("No approved private-buyer VAT treatment for this country and supply date.");
        if (!settings.PaymentMethodLabels.TryGetValue(payment.Method, out var label) || string.IsNullOrWhiteSpace(label))
            throw new BillingReview("Approve the payment method as recorded by BTCPay.");
        if (string.IsNullOrWhiteSpace(settings.InvoicePrefix) || (work.Currency != "HUF" && settings.ExchangeRateBank != "MNB"))
            throw new BillingReview("Verify the issuer prefix and applicable exchange-rate election.");
        var net = EntryInvoice.NetOfVat(work.Gross, rule.Code, work.Currency);
        if (Math.Round(work.Gross, EntryInvoice.Precision(work.Currency)) != work.Gross)
            throw new BillingReview("Review the precision of the invoice amount.");
        var rate = await rates.ForPaymentAsync(work.Currency, payment.PaidAt, ct);
        return new(work.Reference, work.OrderId, payment, buyer, work.Currency, work.Gross, net, rule.Code, date, rate, label, settings.InvoicePrefix);
    }

    private EntryInvoice PrepareCorrection(InvoiceWork work)
    {
        if (work.ManualCorrections) throw new BillingReview("Apply this correction to the current document chain in the issuer account.");
        var issued = store.Issued(work.OrderId);
        var original = issued[0];
        var gross = work.RefundAmount!.Value;
        var before = issued.Sum(d => d.Plan.Gross);
        var remaining = before - gross;
        if (remaining < 0) throw new BillingReview("Refund exceeds the remaining entry fee.");
        // Allocate pennies against the remaining balance so several credits exactly reverse the original VAT.
        var netChange = EntryInvoice.NetOfVat(remaining, original.Plan.VatCode, original.Plan.Currency) - issued.Sum(d => d.Plan.Net);
        return original.Plan with { Reference = work.Reference, Gross = -gross, Net = netChange, OriginalNumber = original.Number, PreviousGross = before };
    }
}
