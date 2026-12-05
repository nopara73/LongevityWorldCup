# Hungarian invoices for athlete entries

When `EntryInvoicing:Enabled` is on, a new paid Amateur or Pro entry, including a paid Pro upgrade, gets a private billing link before the applicant proceeds to the existing BTCPay checkout. The server keeps the contracted gross price, currency and LWC order ID. The payer can provide a different billing name and email from the athlete. Free entries, ordinary result updates, older orders, donations and payouts have no fiscal work item.

The payment worker still handles the application email. The fiscal worker separately verifies the BTCPay store, order, invoice, settled amount and accounted payment. It records the payment method, transaction ID, amount, currency and receipt time. A browser return, positive partial payment, manual mark or Stripe acknowledgement cannot authorize issuance. The fiscal worker runs at startup and every minute. It checks unpaid orders with billing details again after five minutes. [BTCPay invoices and payment evidence](https://docs.btcpayserver.org/Invoices/)

## Configure a test account first

1. Use a dedicated Számlázz.hu account. Enable **Tesztüzem** before creating the first document or connecting NAV. Confirm the account displays test mode, set its notification address to a controlled test inbox, create an Agent key and register the invoice prefix. The test account issues marked samples, redirects invoice notifications to its configured test address, and omits NAV submission. Enable the account setting **Rendelésszám ismétlődés tiltása** for invoices. Corrective documents are exempt from this duplicate check. [Issuer test mode](https://docs.szamlazz.hu/third-party-invoicing/testing) · [Email in test accounts](https://docs.szamlazz.hu/agent/basics/details) · [Order numbers and corrections](https://docs.szamlazz.hu/agent/generating_invoice/important-information)
2. Point an isolated application and database at a BTCPay test store with its existing create/view-invoices permissions and Stripe **test** payments. Use only synthetic billing data. Obtain a restricted Stripe key with read access to refunds and, for `cs_` transaction references, Checkout Sessions. The integration uses only GET requests to Stripe. If the plugin supplies a different transaction reference, use the completed-refund workflow below. [Stripe refunds](https://docs.stripe.com/api/refunds/list) · [Checkout Session](https://docs.stripe.com/api/checkout/sessions/retrieve)
3. Configure ASP.NET settings privately. Double underscores delimit sections in environment variables. The following is a template. Replace placeholders only after verifying the corresponding decisions. Keep credentials out of version control. The VAT map is empty by default.

   ```text
   EntryInvoicing__Enabled=true
   EntryInvoicing__AgentKey=<issuer-account-agent-key>
   EntryInvoicing__InvoicePrefix=<registered-prefix-without-automatic-E-prefix>
   EntryInvoicing__StripeReadKey=<restricted-read-key>
   EntryInvoicing__PaymentMethodLabels__STRIPE=<issuer-card-payment-method>
   EntryInvoicing__SupplyOnPaymentVerified=<true-only-for-confirmed-supply-on-payment>
   EntryInvoicing__ExchangeRateBank=<MNB-if-applicable-election-confirmed>
   EntryInvoicing__PrivateBuyerHungarianVat__<billing-country-ISO2>__Code=<approved-code>
   EntryInvoicing__PrivateBuyerHungarianVat__<billing-country-ISO2>__From=<YYYY-MM-DD>
   EntryInvoicing__PrivateBuyerHungarianVat__<billing-country-ISO2>__Through=<optional-last-valid-date>
   ```

4. Complete one test checkout, close the browser and compare the sample invoice, payer notification and private ledger. Refund part of the test payment, then the rest. Verify both corrective numbers reference the original, each reached the test inbox, and the remaining gross and VAT are zero. Re-run the worker and compare document counts. Also test an unmapped buyer country and confirm it appears in `Review`.

## Activate production after review

The proprietor or authorized representative must confirm the issuer’s legal registration, effective tax status, invoice series, e-invoice/Agent entitlement, and the NAV Online Számla technical-user connection inside the live issuer account. Confirm the credentials belong to that account, enable order-number duplicate checking and verify the issuer’s reporting status and error notifications. Test and live keys use the same Számla Agent URL. No configuration in this repository elects KATA, a VAT exemption or an exchange-rate method. [Agent authentication](https://docs.szamlazz.hu/agent/basics/authentication) · [NAV connection and reporting](https://tudastar.szamlazz.hu/gyik/nav-online-szamla-adatszolgaltatas)

Before enabling automatic issue, confirm what the entry fee purchases, when it is supplied and which location evidence is sufficient. For qualifying online sporting activities a consumer’s residence can determine the place of supply. Set a country rule only when the accountant has established that Hungarian VAT treatment applies to this service and the collected billing evidence suffices. Supported item codes are `AAM` for a confirmed domestic exemption and `5`, `18`, `27` for the corresponding Hungarian rates. Business buyers, unapproved countries, foreign VAT/OSS, advance payments, missing address information and paper delivery go to bookkeeping. A qualified operator issues the applicable document, delivers it, then links its number below. Some advances require a subsequent final invoice. [NAV on virtual participation](https://nav.gov.hu/ado/afa/Online_oktatas_kiallitas_vasar_modosul_a_teljesitesi_hely_szabaly_az_afaban) · [Issuer VAT codes and OSS treatment](https://docs.szamlazz.hu/agent/generating_invoice/vat-rates)

Entry prices currently come from the server in USD. The worker handles USD, EUR and whole-forint HUF invoices. It preserves the contracted gross, actual payment currency and value. For foreign-currency Hungarian VAT, confirm advance notification of the MNB election and the applicable tax point before enabling this path. The worker reads the dated MNB rate, normalizes the quoted units and carries the original rate through each correction. Before the 11:00 Budapest fixing it uses the preceding published day. The issuer receives the rate explicitly for the HUF VAT amount. Other FX elections, mismatched card currencies and unusual settlements need review. A payout or Stripe fee does not alter the invoice gross. [NAV’s 2026 invoicing guide, sections 6 and 9](https://nav.gov.hu/pfile/file?path=%2Fugyfeliranytu%2Fnezzen-utana%2Finf_fuz%2F2026%2F18.-A-szamla-nyugta-kibocsatasanak-alapveto-szabalyai-2026.-03.-02.) · [MNB fixing and publication](https://mnb.hu/en/statistics/statistical-data-and-information/statistical-time-series/exchange-rates/fixing-and-publication-of-the-official-exchange-rates)

## Issuance, delivery and NAV reporting

The issuer assigns the invoice number and actual issue date. With payer consent the integration requests an electronic invoice and issuer email delivery. The invoice identifies the service, buyer and their address, original payment references, gross/net/VAT, currency and supply date. The issuer account supplies the seller details. Under the Hungarian rules, an invoice may be issued in place of a receipt. Payment by the time of supply ordinarily requires issue without delay. Staff must attend paid exceptions and outages promptly. [NAV’s 2026 invoicing guide, sections 1, 6–10 and 18](https://nav.gov.hu/pfile/file?path=%2Fugyfeliranytu%2Fnezzen-utana%2Finf_fuz%2F2026%2F18.-A-szamla-nyugta-kibocsatasanak-alapveto-szabalyai-2026.-03.-02.) · [Issuer invoice and delivery fields](https://docs.szamlazz.hu/agent/generating_invoice/xml)

Számlázz.hu sends reportable originals and corrections to Online Számla. The private buyer’s name and address belong on the buyer’s invoice and must be omitted from the NAV transmission for a non-taxable natural person. The integration explicitly designates that buyer type. Inspect the issuer’s delivery history and NAV processing result, including warnings and errors, and reconcile against the private ledger. A recorded issuer number alone establishes neither inbox delivery nor NAV acceptance. On a delivery failure, resend the existing numbered document from the issuer. Correct reporting errors with the issuer and NAV as appropriate. Archive the original electronic documents, corrections and reporting confirmations with the books. [NAV reporting scope and exclusions](https://nav.gov.hu/ado/afa/A_szamlakibocsatok_sz20201231) · [Checking issuer NAV results](https://tudastar.szamlazz.hu/gyik/honnan-tudom-hogy-a-szamlamat-a-szamlazz.hu-bekuldte-e-a-nav-fele)

## Bookkeeping and corrections

The private SQLite database holds the following reconciliation view. Refund amounts in the source column are positive. The signed document gross is negative on a credit. The provider’s refund creation time and its successful status are separate facts.

```sql
SELECT d.OrderId, p.InvoiceId AS BtcpayInvoice, json_extract(o.Settlement,'$.TransactionId') AS Payment,
       json_extract(o.Settlement,'$.PaidAt') AS PaidAt, json_extract(o.Settlement,'$.PaidValue') AS PaidValue,
       json_extract(o.Settlement,'$.PaidCurrency') AS PaidCurrency, o.Gross AS OrderGross, o.Currency,
       d.Reference, d.Number, CASE WHEN d.Reference!=d.OrderId THEN original.Number END AS OriginalNumber,
       json_extract(d.Plan,'$.Gross') AS DocumentGross, json_extract(d.Plan,'$.Net') AS Net,
       json_extract(d.Plan,'$.VatCode') AS VatCode, json_extract(d.Plan,'$.HufRate') AS HufRate,
       d.RefundId, d.RefundAmount, datetime(d.RefundUtc,'unixepoch') AS RefundUtc,
       d.State, d.Reason, o.RefundReview
FROM EntryInvoiceDocuments d JOIN EntryInvoiceOrders o USING (OrderId)
JOIN ApplicationPayments p USING (OrderId) JOIN EntryInvoiceDocuments original ON original.Reference=d.OrderId ORDER BY d.rowid;
```

Refund money through the established payment channel. For a matched Stripe `ch_`, `pi_` or `cs_` payment, the worker checks refunds hourly and records each successful refund ID once. Pending or failed refunds create no credit. For crypto, offline refunds or unmapped processor IDs, verify an actual completed payout with the provider and record the amount returned against the entry in the original invoice currency. Reconcile provider refund reports against the ledger even when automatic matching is enabled. Discounts already included in the original price, processor fees, prize payments and independent goodwill payments require their own bookkeeping treatment. [Stripe refund states](https://docs.stripe.com/api/refunds/object) · [BTCPay refunds](https://docs.btcpayserver.org/Invoices/#refunding-an-invoice)

```sh
dotnet LongevityWorldCup.Website.dll record-entry-refund "<existing-private-db>" "<order-id>" "<confirmed-provider-refund-id>" "<positive-gross>" "<currency>" "<YYYY-MM-DDTHH:mm:ssZ>"
```

Each partial or full entry-fee refund generates a numbered negative adjustment with the original invoice number, VAT basis and supply date. When one credit line cannot express the exact change in rounded VAT, the correction shows the previous fee reversed and the reduced fee. A one-minor-unit price adjustment at the same VAT rate appears when needed to reconcile the VAT-inclusive price with the issuer’s line arithmetic. [Issuer rounding rules](https://docs.szamlazz.hu/agent/generating_invoice/rounding)

For an incorrect buyer, address, tax treatment, or an exceptional refund, review the documents in the issuer account. Issue the appropriate correction, cancellation and replacement as needed, deliver each to the appropriate payer and verify reporting. Link the numbers locally. Use the order ID as the reference for a manually resolved original, `refund-<provider-refund-id>` for a queued refund and a distinct bookkeeping reference for each additional amendment. After an external amendment, later corrections require review against the amended chain. [NAV on corrections](https://nav.gov.hu/ado/afa/A_teljesites_idopontja_a_modosito_szamlan) · [Issuer correction procedures](https://tudastar.szamlazz.hu/gyik/helyesbito-szamla-kiallitasa)

```sh
dotnet LongevityWorldCup.Website.dll link-entry-document "<existing-private-db>" "<order-id>" "<document-reference>" "<verified-issuer-number>"
```

The worker queries the issuer by its stable external reference before submitting. It commits dispatch intent to SQLite first. After an ambiguous response or restart, it only queries for the existing document. An unresolved dispatch enters `Review`. Check the exact external reference, invoice series, order, buyer, currency, amount and issuer history. Link an existing number. Only after confirming the earlier request is finished and no document exists, correct the cause and authorize one more attempt using `retry-entry-document "<existing-private-db>" "<document-reference>"`. An absent search result during an in-flight request is insufficient. Use one authoritative database, back it up privately and reconcile the issuer’s documents before resuming from a backup. [Issuer lookup by external ID](https://docs.szamlazz.hu/agent/querying_xml/request) · [Issuer duplicate-check limits](https://docs.szamlazz.hu/agent/generating_invoice/important-information)
