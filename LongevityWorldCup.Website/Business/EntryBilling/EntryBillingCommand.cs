using System.Globalization;

namespace LongevityWorldCup.Website.Business.EntryBilling;

internal static class EntryBillingCommand
{
    // Operators link documents and completed refunds from a private shell.
    public static bool TryRun(string[] args)
    {
        var count = args.FirstOrDefault() switch
        {
            "record-entry-refund" => 7, "link-entry-document" => 5, "retry-entry-document" => 3, _ => 0
        };
        if (count == 0) return false;
        if (args.Length != count || !File.Exists(args[1]))
        {
            Console.Error.WriteLine("Usage: record-entry-refund <existing-db> <order-id> <completed-provider-refund-id> <positive-amount> <ISO-currency> <UTC-yyyy-MM-ddTHH:mm:ssZ>");
            Console.Error.WriteLine("   or: link-entry-document <existing-db> <order-id> <document-reference> <verified-issuer-number>");
            Console.Error.WriteLine("   or: retry-entry-document <existing-db> <reviewed-document-reference>");
            Environment.ExitCode = 2;
            return true;
        }
        try
        {
            SQLitePCL.Batteries.Init();
            using var db = new DatabaseManager(dbPath: args[1]);
            var store = new EntryInvoiceStore(db);
            switch (args[0])
            {
                case "record-entry-refund":
                    if (!decimal.TryParse(args[4], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
                        || !DateTimeOffset.TryParseExact(args[6], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
                        throw new BillingReview("Supply the confirmed gross refund in its original currency and its UTC timestamp.");
                    store.RecordRefund(args[2], args[3], amount, args[5].ToUpperInvariant(), at);
                    Console.WriteLine("Completed refund recorded for correction.");
                    break;
                case "link-entry-document":
                    store.LinkManualDocument(args[2], args[3], args[4]);
                    Console.WriteLine("Issuer document linked.");
                    break;
                case "retry-entry-document":
                    store.RetryAfterReview(args[2]);
                    Console.WriteLine("Reviewed document queued for issuer lookup.");
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex is BillingReview ? ex.Message : $"Could not record bookkeeping reference ({ex.GetType().Name}).");
            Environment.ExitCode = 1;
        }
        return true;
    }
}
