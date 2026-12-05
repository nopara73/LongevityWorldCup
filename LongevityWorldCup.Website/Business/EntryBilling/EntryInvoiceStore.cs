using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business.EntryBilling;

internal sealed record InvoiceWork(string Reference, string OrderId, string State, decimal Gross, string Currency,
    InvoiceBuyer? Buyer, string? RefundId, decimal? RefundAmount, EntryInvoice? Plan, bool ManualCorrections, EntrySettlement? Settlement);
internal sealed record IssuedEntry(EntryInvoice Plan, string Number);
internal sealed record RefundSource(string OrderId, string Currency, EntrySettlement Payment);

public sealed class EntryInvoiceStore
{
    private readonly DatabaseManager _db;

    public EntryInvoiceStore(DatabaseManager db)
    {
        _db = db;
        _db.Run(connection => Execute(connection, """
            CREATE TABLE IF NOT EXISTS EntryInvoiceOrders (
                OrderId TEXT PRIMARY KEY, Token TEXT NOT NULL UNIQUE, Gross TEXT NOT NULL, Currency TEXT NOT NULL,
                CheckoutUrl TEXT, Buyer TEXT, NextRefundCheck INTEGER NOT NULL DEFAULT 0, RefundReview TEXT,
                ManualCorrections INTEGER NOT NULL DEFAULT 0, Settlement TEXT
            );
            CREATE TABLE IF NOT EXISTS EntryInvoiceDocuments (
                Reference TEXT PRIMARY KEY, OrderId TEXT NOT NULL, RefundId TEXT UNIQUE, RefundAmount TEXT, RefundUtc INTEGER,
                State TEXT NOT NULL DEFAULT 'Pending', NextAttempt INTEGER NOT NULL DEFAULT 0,
                Plan TEXT, Number TEXT UNIQUE, Reason TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_EntryInvoiceDocuments_Due ON EntryInvoiceDocuments(State, NextAttempt);
            CREATE INDEX IF NOT EXISTS IX_EntryInvoiceDocuments_Order ON EntryInvoiceDocuments(OrderId);
            """));
    }

    internal string Enroll(BtcpayInvoiceCreateRequest order)
    {
        var token = Guid.NewGuid().ToString("N");
        _db.RunDurably(db =>
        {
            using var tx = db.BeginTransaction();
            using var command = Command(db, """
                INSERT INTO EntryInvoiceOrders(OrderId, Token, Gross, Currency) VALUES ($order, $token, $gross, $currency);
                INSERT INTO EntryInvoiceDocuments(Reference, OrderId) VALUES ($order, $order);
                """, ("$order", order.OrderId), ("$token", token), ("$gross", Money(order.Amount)), ("$currency", order.Currency));
            command.Transaction = tx;
            command.ExecuteNonQuery();
            tx.Commit();
            return true;
        });
        return token;
    }

    internal void AttachCheckout(string key, string checkoutUrl) => _db.RunDurably(db => Execute(db,
        "UPDATE EntryInvoiceOrders SET CheckoutUrl=$url WHERE Token=$token AND CheckoutUrl IS NULL;",
        ("$url", checkoutUrl), ("$token", key)));

    internal (string Url, bool Collected)? Checkout(string token) => _db.Run<(string, bool)?>(db =>
    {
        using var command = Command(db, "SELECT CheckoutUrl, Buyer IS NOT NULL FROM EntryInvoiceOrders WHERE Token=$token AND CheckoutUrl IS NOT NULL;", ("$token", token));
        using var row = command.ExecuteReader();
        return row.Read() ? (row.GetString(0), row.GetBoolean(1)) : null;
    });

    internal void SaveBuyer(string token, InvoiceBuyer buyer) => _db.RunDurably(db => Execute(db,
        "UPDATE EntryInvoiceOrders SET Buyer=$buyer WHERE Token=$token AND Buyer IS NULL AND CheckoutUrl IS NOT NULL;",
        ("$buyer", JsonSerializer.Serialize(buyer)), ("$token", token)));

    internal List<InvoiceWork> Due(DateTimeOffset now) => _db.Run(db =>
    {
        // PaidInvoice can represent an early/partial payment. The issuing worker independently
        // verifies the final amount, transaction and date even if the internal email is already Sent.
        using var command = Command(db, """
            SELECT d.Reference, d.OrderId, d.State, o.Gross, o.Currency, o.Buyer, d.RefundId, d.RefundAmount, d.Plan, o.ManualCorrections, o.Settlement
            FROM EntryInvoiceDocuments d JOIN EntryInvoiceOrders o ON o.OrderId=d.OrderId
            JOIN ApplicationPayments p ON p.OrderId=o.OrderId
            WHERE d.State IN ('Pending','Sending') AND d.NextAttempt <= $now
            AND p.InvoiceId IS NOT NULL AND (o.Buyer IS NOT NULL OR json_type(p.Data, '$.PaidInvoice')='object')
            AND (d.RefundId IS NULL OR NOT EXISTS (
                SELECT 1 FROM EntryInvoiceDocuments prior WHERE prior.OrderId=d.OrderId AND prior.rowid<d.rowid AND prior.State NOT IN ('Issued','Manual')))
            ORDER BY d.NextAttempt, d.rowid LIMIT 25;
            """, ("$now", now.ToUnixTimeSeconds()));
        using var row = command.ExecuteReader();
        var result = new List<InvoiceWork>();
        while (row.Read())
            result.Add(new(row.GetString(0), row.GetString(1), row.GetString(2), row.GetDecimal(3), row.GetString(4),
                FromJson<InvoiceBuyer>(row, 5), row.IsDBNull(6) ? null : row.GetString(6),
                row.IsDBNull(7) ? null : row.GetDecimal(7), FromJson<EntryInvoice>(row, 8), row.GetBoolean(9), FromJson<EntrySettlement>(row, 10)));
        return result;
    });

    internal EntrySettlement SaveSettlement(string order, EntrySettlement payment) => _db.RunDurably(db =>
    {
        using var command = Command(db, """
            UPDATE EntryInvoiceOrders SET Settlement=COALESCE(Settlement,$data) WHERE OrderId=$order RETURNING Settlement;
            """, ("$order", order), ("$data", JsonSerializer.Serialize(payment)));
        return JsonSerializer.Deserialize<EntrySettlement>((string)command.ExecuteScalar()!)!;
    });

    internal bool BeginIssue(EntryInvoice plan, DateTimeOffset now) => _db.RunDurably(db => Execute(db, """
        UPDATE EntryInvoiceDocuments SET State='Sending', Plan=$plan, NextAttempt=$next, Reason=NULL
        WHERE Reference=$ref AND State='Pending' AND (RefundId IS NULL OR
            (SELECT ManualCorrections FROM EntryInvoiceOrders WHERE OrderId=EntryInvoiceDocuments.OrderId)=0);
        """, ("$ref", plan.Reference), ("$plan", JsonSerializer.Serialize(plan)), ("$next", now.AddMinutes(2).ToUnixTimeSeconds())) == 1);

    internal void Complete(string reference, string number) => _db.RunDurably(db => Execute(db, """
        UPDATE EntryInvoiceDocuments SET State='Issued', Number=$number, Reason=NULL WHERE Reference=$ref AND State='Sending';
        """, ("$ref", reference), ("$number", number)));

    internal void Defer(InvoiceWork work, string state, string? reason, DateTimeOffset next) => _db.RunDurably(db => Execute(db, """
        UPDATE EntryInvoiceDocuments SET State=$state, Reason=$reason, NextAttempt=$next WHERE Reference=$ref AND State=$previous;
        """, ("$ref", work.Reference), ("$previous", work.State), ("$state", state), ("$reason", reason), ("$next", next.ToUnixTimeSeconds())));

    internal List<IssuedEntry> Issued(string order) => _db.Run(db =>
    {
        using var command = Command(db, "SELECT Plan, Number FROM EntryInvoiceDocuments WHERE OrderId=$order AND State='Issued' ORDER BY rowid;", ("$order", order));
        using var row = command.ExecuteReader();
        var result = new List<IssuedEntry>();
        while (row.Read()) result.Add(new(FromJson<EntryInvoice>(row, 0)!, row.GetString(1)));
        return result;
    });

    internal void RecordRefund(string order, string refundId, decimal amount, string currency, DateTimeOffset at)
    {
        if (amount <= 0 || string.IsNullOrWhiteSpace(refundId) || refundId.Length > 160)
            throw new BillingReview("A completed refund needs a positive amount and its provider reference.");
        _db.RunDurably(db =>
        {
            using var tx = db.BeginTransaction();
            using var query = Command(db, """
                SELECT o.Gross, o.Currency, d.RefundId, d.RefundAmount
                FROM EntryInvoiceOrders o LEFT JOIN EntryInvoiceDocuments d ON d.OrderId=o.OrderId AND d.RefundId IS NOT NULL
                WHERE o.OrderId=$order;
                """, ("$order", order));
            query.Transaction = tx;
            decimal credited = 0;
            using (var row = query.ExecuteReader())
            {
                if (!row.Read()) throw new BillingReview("This order is outside entry invoicing.");
                var gross = row.GetDecimal(0);
                if (row.GetString(1) != currency || decimal.Round(amount, EntryInvoice.Precision(currency)) != amount)
                    throw new BillingReview("Review the refund currency or precision.");
                do
                {
                    if (row.IsDBNull(2)) continue;
                    var previous = row.GetDecimal(3);
                    if (row.GetString(2) == refundId)
                    {
                        if (previous != amount) throw new BillingReview("The refund reference already has a different amount.");
                        return false;
                    }
                    credited += previous;
                } while (row.Read());
                if (credited + amount > gross) throw new BillingReview("Refunds exceed the invoiced gross amount.");
            }
            using var insert = Command(db, """
                INSERT INTO EntryInvoiceDocuments(Reference,OrderId,RefundId,RefundAmount,RefundUtc)
                VALUES ($ref,$order,$id,$amount,$utc);
                """, ("$ref", "refund-" + refundId), ("$order", order), ("$id", refundId),
                ("$amount", Money(amount)), ("$utc", at.ToUnixTimeSeconds()));
            insert.Transaction = tx;
            insert.ExecuteNonQuery();
            tx.Commit();
            return true;
        });
    }

    internal bool HasRefund(string order, string refundId) => _db.Run(db =>
    {
        using var command = Command(db, "SELECT 1 FROM EntryInvoiceDocuments WHERE OrderId=$order AND RefundId=$id;",
            ("$order", order), ("$id", refundId));
        return command.ExecuteScalar() is not null;
    });

    internal List<RefundSource> DueRefundChecks(DateTimeOffset now) => _db.Run(db =>
    {
        using var command = Command(db, """
            SELECT OrderId, Currency, Settlement FROM EntryInvoiceOrders
            WHERE Settlement IS NOT NULL AND NextRefundCheck <= $now AND RefundReview IS NULL
            ORDER BY NextRefundCheck, OrderId LIMIT 25;
            """, ("$now", now.ToUnixTimeSeconds()));
        using var row = command.ExecuteReader();
        var plans = new List<RefundSource>();
        while (row.Read()) plans.Add(new(row.GetString(0), row.GetString(1), FromJson<EntrySettlement>(row, 2)!));
        return plans;
    });

    internal void ScheduleRefundCheck(string order, DateTimeOffset next, string? review) =>
        _db.RunDurably(db => Execute(db, "UPDATE EntryInvoiceOrders SET NextRefundCheck=$next, RefundReview=$review WHERE OrderId=$order;",
            ("$next", next.ToUnixTimeSeconds()), ("$review", review), ("$order", order)));

    internal void RetryAfterReview(string reference)
    {
        if (_db.RunDurably(db => Execute(db, """
            UPDATE EntryInvoiceDocuments SET State='Pending', NextAttempt=0, Reason=NULL
            WHERE Reference=$ref AND State='Review' AND Number IS NULL;
            """, ("$ref", reference))) != 1) throw new BillingReview("Only an unresolved document in Review can be retried.");
    }

    // The operator has verified this specific document in the issuer account, including its delivery.
    // After an external amendment an automatic credit could use superseded buyer or tax details.
    internal void LinkManualDocument(string order, string reference, string number)
    {
        if (new[] { order, reference, number }.Any(v => string.IsNullOrWhiteSpace(v) || v.Length > 200))
            throw new BillingReview("Supply the order, unique correction reference and issuer document number.");
        _db.RunDurably(db =>
        {
            using var tx = db.BeginTransaction();
            using var current = Command(db, "SELECT State, Number FROM EntryInvoiceDocuments WHERE OrderId=$order AND Reference=$ref;",
                ("$order", order), ("$ref", reference));
            current.Transaction = tx;
            bool exists;
            using (var row = current.ExecuteReader())
            {
                exists = row.Read();
                if (exists && !row.IsDBNull(1) && row.GetString(1) == number) return false;
                if (exists && row.GetString(0) != "Review") throw new BillingReview("Only a document awaiting review can be linked.");
            }
            using var write = Command(db, exists
                ? "UPDATE EntryInvoiceDocuments SET State='Manual', Number=$number, Reason=NULL WHERE OrderId=$order AND Reference=$ref;"
                : """
                    INSERT INTO EntryInvoiceDocuments(Reference,OrderId,State,Number)
                    SELECT $ref,$order,'Manual',$number WHERE EXISTS
                       (SELECT 1 FROM EntryInvoiceDocuments WHERE Reference=$order AND State IN ('Issued','Manual'))
                       AND NOT EXISTS (SELECT 1 FROM EntryInvoiceDocuments WHERE OrderId=$order AND State='Sending');
                    """, ("$number", number), ("$order", order), ("$ref", reference));
            write.Transaction = tx;
            if (write.ExecuteNonQuery() != 1) throw new BillingReview("Check the original document and outstanding dispatches.");
            using var mark = Command(db, "UPDATE EntryInvoiceOrders SET ManualCorrections=1 WHERE OrderId=$order;", ("$order", order));
            mark.Transaction = tx;
            mark.ExecuteNonQuery();
            tx.Commit();
            return true;
        });
    }

    private static T? FromJson<T>(SqliteDataReader row, int i) where T : class =>
        row.IsDBNull(i) ? null : JsonSerializer.Deserialize<T>(row.GetString(i));
    private static string Money(decimal amount) => amount.ToString(CultureInfo.InvariantCulture);
    private static int Execute(SqliteConnection db, string sql, params (string, object?)[] args)
    {
        using var command = Command(db, sql, args);
        return command.ExecuteNonQuery();
    }
    private static SqliteCommand Command(SqliteConnection db, string sql, params (string Key, object? Value)[] args)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (key, value) in args) command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        return command;
    }
}
