using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

// Both invoice creation intent and the notification outbox live in the existing, backed-up database.
// Nothing is imported from old submissions or the provider's invoice history.
public sealed class ApplicationPaymentStore
{
    internal static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);
    // Older and damaged intents must not prevent opening the outbox. Use the
    // same expression in the index and lookup so recovery never scans all buyers.
    private const string StoredSubmissionId = "CASE WHEN json_valid(Data) THEN json_extract(Data, '$.SubmissionId') END";
    private readonly DatabaseManager _database;

    public ApplicationPaymentStore(DatabaseManager database)
    {
        _database = database;
        _database.RunDurable(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = $"""
                CREATE TABLE IF NOT EXISTS ApplicationPayments (
                    OrderId TEXT PRIMARY KEY,
                    InvoiceId TEXT UNIQUE,
                    State TEXT NOT NULL,
                    NextAttemptUtc INTEGER NOT NULL,
                    LeaseToken TEXT,
                    LeaseUntilUtc INTEGER,
                    Data TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_ApplicationPayments_Due
                    ON ApplicationPayments (State, NextAttemptUtc);
                CREATE INDEX IF NOT EXISTS IX_ApplicationPayments_SubmissionId
                    ON ApplicationPayments ({StoredSubmissionId});
                """;
            command.ExecuteNonQuery();
        });
    }

    public bool Register(Config config, BtcpayInvoiceCreateRequest request, DateTimeOffset now, string? labId = null)
    {
        var payment = new ApplicationPayment(
            request.OrderId, null, config.BTCPayBaseUrl!.TrimEnd('/'), config.BTCPayStoreId!,
            request.BuyerName, request.BuyerEmail, request.Metadata["submissionType"]?.ToString(),
            now, now.AddMinutes(1), SubmissionId: request.Metadata.GetValueOrDefault("submissionId")?.ToString(), LabId: labId);
        // A lab has exactly one application. Reserve its order in the same
        // write that checks for a previous attempt, including after a restart.
        return _database.RunDurable(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = $"""
                INSERT INTO ApplicationPayments (OrderId, State, NextAttemptUtc, Data)
                SELECT $order, $state, $next, $data
                WHERE $submission IS NULL OR NOT EXISTS (
                    SELECT 1 FROM ApplicationPayments WHERE {StoredSubmissionId} = $submission
                );
                """;
            command.Parameters.AddWithValue("$submission", labId is null ? DBNull.Value :
                payment.SubmissionId ?? throw new InvalidOperationException("Missing lab submission ID."));
            BindPayment(command, payment);
            return command.ExecuteNonQuery() == 1;
        });
    }

    public void AttachInvoice(string orderId, string invoiceId)
    {
        // May race recovery by orderId after a slow provider response. Never replace a different invoice.
        _database.RunDurable(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = """
                UPDATE ApplicationPayments
                SET InvoiceId = $invoice, Data = json_set(Data, '$.InvoiceId', $invoice)
                WHERE OrderId = $order AND (InvoiceId IS NULL OR InvoiceId = $invoice);
                """;
            command.Parameters.AddWithValue("$order", orderId);
            command.Parameters.AddWithValue("$invoice", invoiceId);
            if (command.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("The payment intent is missing or has a different invoice.");
        });
    }

    public ApplicationPayment? GetByInvoice(string invoiceId) => Read("InvoiceId", invoiceId);
    internal ApplicationPayment? GetByOrder(string orderId) => Read("OrderId", orderId);

    // Check the local order before contacting BTCPay. Existing purchases without
    // a submission ID can still be checked with their original invoice reference.
    internal bool MatchesCheckout(string invoiceId, string? submissionId) => _database.Run(db =>
    {
        using var command = db.CreateCommand();
        command.CommandText = $"""
            SELECT 1 FROM ApplicationPayments
            WHERE InvoiceId = $invoice AND State <> 'Cancelled'
              AND (({StoredSubmissionId}) IS NULL OR ({StoredSubmissionId}) = $submission);
            """;
        command.Parameters.AddWithValue("$invoice", invoiceId);
        command.Parameters.AddWithValue("$submission", (object?)submissionId ?? DBNull.Value);
        return command.ExecuteScalar() is not null;
    });

    // A lost checkout response can leave the signup without its invoice ID.
    // Never choose between multiple payment attempts with the same submission.
    internal ApplicationPayment? GetUniqueBySubmission(string submissionId) => _database.Run(db =>
    {
        using var command = db.CreateCommand();
        command.CommandText = $"""
            SELECT OrderId, InvoiceId, State, Data FROM ApplicationPayments
            WHERE OrderId = (
                SELECT MIN(OrderId) FROM ApplicationPayments
                WHERE {StoredSubmissionId} = $id
                HAVING COUNT(*) = 1
            );
            """;
        command.Parameters.AddWithValue("$id", submissionId);
        return ReadPayment(command);
    });

    // A browser checking payment status only needs the delivery flag. The
    // provider can confirm a payment independently of the saved email data.
    internal bool HasSentNotification(string invoiceId) => _database.Run(db =>
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM ApplicationPayments WHERE InvoiceId = $invoice AND State = 'Sent';";
        command.Parameters.AddWithValue("$invoice", invoiceId);
        return command.ExecuteScalar() is not null;
    });

    internal static async Task<bool> WasLegacyNotificationSentAsync(string contentRoot, string invoiceId, CancellationToken ct)
    {
        var path = Path.Combine(contentRoot, "AppData", "paid-invoice-email-sent.txt");
        try
        {
            await foreach (var id in File.ReadLinesAsync(path, ct))
                if (string.Equals(id.Trim(), invoiceId, StringComparison.Ordinal)) return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Installations that never sent legacy notifications have no ledger.
        }
        return false;
    }

    private ApplicationPayment? Read(string column, string value) => _database.Run(db =>
    {
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT OrderId, InvoiceId, State, Data FROM ApplicationPayments WHERE {column} = $value;";
        command.Parameters.AddWithValue("$value", value);
        return ReadPayment(command);
    });

    internal IReadOnlyList<string> GetDueOrders(DateTimeOffset now) => _database.Run(db =>
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT OrderId FROM ApplicationPayments
            WHERE State IN ('Pending', 'Sending') AND NextAttemptUtc <= $now
                AND (LeaseUntilUtc IS NULL OR LeaseUntilUtc <= $now)
            ORDER BY NextAttemptUtc, OrderId LIMIT 25;
            """;
        command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        using var reader = command.ExecuteReader();
        var orders = new List<string>();
        while (reader.Read()) orders.Add(reader.GetString(0));
        return (IReadOnlyList<string>)orders;
    });

    internal ApplicationPaymentLease? TryClaim(string orderId, DateTimeOffset now) => _database.RunDurable(db =>
    {
        using var command = db.CreateCommand();
        var token = Guid.NewGuid().ToString("N");
        command.CommandText = """
            UPDATE ApplicationPayments SET LeaseToken = $token, LeaseUntilUtc = $until
            WHERE OrderId = $order AND State IN ('Pending', 'Sending') AND NextAttemptUtc <= $now
                AND (LeaseUntilUtc IS NULL OR LeaseUntilUtc <= $now)
            RETURNING OrderId, InvoiceId, State, Data;
            """;
        command.Parameters.AddWithValue("$token", token);
        command.Parameters.AddWithValue("$until", now.Add(LeaseDuration).ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$order", orderId);
        command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        var payment = ReadPayment(command);
        return payment is null ? null : new ApplicationPaymentLease(token, payment);
    });

    internal void Save(ApplicationPaymentLease lease, ApplicationPayment payment, DateTimeOffset now, bool release = true)
        => _database.RunDurable(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = """
                UPDATE ApplicationPayments SET InvoiceId = COALESCE(InvoiceId, $invoice), State = $state,
                    NextAttemptUtc = $next, Data = json_set($data, '$.InvoiceId', COALESCE(InvoiceId, $invoice)),
                    LeaseToken = CASE WHEN $release THEN NULL ELSE LeaseToken END,
                    LeaseUntilUtc = CASE WHEN $release THEN NULL ELSE LeaseUntilUtc END
                WHERE OrderId = $order AND LeaseToken = $token AND LeaseUntilUtc > $now
                    AND (InvoiceId IS NULL OR $invoice IS NULL OR InvoiceId = $invoice);
                """;
            BindPayment(command, payment);
            command.Parameters.AddWithValue("$invoice", (object?)payment.InvoiceId ?? DBNull.Value);
            command.Parameters.AddWithValue("$release", release);
            command.Parameters.AddWithValue("$token", lease.Token);
            command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            if (command.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Application payment lease expired or changed; refusing to dispatch or overwrite it.");
        });

    private static void BindPayment(SqliteCommand command, ApplicationPayment payment)
    {
        command.Parameters.AddWithValue("$order", payment.OrderId);
        command.Parameters.AddWithValue("$state", payment.State);
        command.Parameters.AddWithValue("$next", payment.NextAttemptUtc.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(payment));
    }

    private static ApplicationPayment? ReadPayment(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;

        var payment = ApplicationRecordJson.Read<ApplicationPayment>(reader["Data"]);
        if (!payment.OrderId.Equals(reader["OrderId"])
            || !payment.State.Equals(reader["State"])
            || !Equals(reader["InvoiceId"], (object?)payment.InvoiceId ?? DBNull.Value)
            || (payment.PaidInvoice is { } invoice && (!invoice.Success || !invoice.IsPaid || payment.InvoiceId is null)))
            throw new InvalidDataException("Inconsistent application payment record.");
        return payment;
    }
}

public sealed record ApplicationPayment(
    string OrderId,
    string? InvoiceId,
    string ProviderBaseUrl,
    string StoreId,
    string? ApplicantName,
    string? AccountEmail,
    string? SubmissionType,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset NextAttemptUtc,
    string State = "Pending",
    BtcpayInvoiceLookupResult? PaidInvoice = null,
    int Failures = 0,
    string? LastError = null,
    DateTimeOffset? SentAtUtc = null,
    string? SubmissionId = null,
    DateTimeOffset? PaymentObservedAtUtc = null,
    string? LabId = null)
{
    internal bool BelongsToStore(Config config) =>
        StoreId == config.BTCPayStoreId &&
        string.Equals(ProviderBaseUrl, config.BTCPayBaseUrl?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    public string MessageId => $"lwc-payment-{OrderId}@longevityworldcup.com";
}

internal sealed record ApplicationPaymentLease(string Token, ApplicationPayment Payment);
