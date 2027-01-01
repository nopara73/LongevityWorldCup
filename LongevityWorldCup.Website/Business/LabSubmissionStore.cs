using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

// Stage numbers match the existing application. Proof and contact are complete at intake.
public sealed record LabDraft(int Stage = 1, string? Name = null, string? Division = null,
    string? Flag = null, string? Why = null, string? PersonalLink = null, string? MediaContact = null);

internal sealed record LabOffer(string? Source, string? Discount, string? FreePass, bool PerfectGuessDiscount);

internal sealed record LabApplication(string FolderKey, string PaymentDue, ApplicantData Data, string Fingerprint,
    DateTimeOffset? SubmittedAtUtc = null);

internal sealed record LabSubmission(
    string Id, string ApplicationId, string Clock, DateOfBirthData Birth, string DrawDate, string Email,
    int PageCount, DateTimeOffset ReceivedAt, LabDraft Draft, LabOffer Offer, int Version = 0,
    LabApplication? Application = null, BiomarkerData? Panel = null, bool ResultInWelcome = false)
{
    [JsonIgnore] public bool IsBortz => Clock == "bortz";
    internal bool IsProEntry(DateTimeOffset now) => IsBortz && (Application?.Data.PaymentOffer is { } offer
        ? offer.OfferType == "pro"
        : SeasonFinalizerService.CanEnterPro(DrawDate, now));
    [JsonIgnore] public DateTime BirthDate => new(Birth.Year, Birth.Month, Birth.Day, 0, 0, 0, DateTimeKind.Utc);
    [JsonIgnore] public double AgeAtDraw => AthleteBirthDate.AgeAt(BirthDate, DateTime.ParseExact(DrawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture));

    internal static bool TryDrawDate(DateOfBirthData birth, string? value, DateTimeOffset receivedAt, out DateOnly draw) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out draw)
        && birth.Year is >= 1908 and <= 9999 && birth.Month is >= 1 and <= 12
        && birth.Day >= 1 && birth.Day <= DateTime.DaysInMonth(birth.Year, birth.Month)
        && draw >= new DateOnly(birth.Year, birth.Month, birth.Day)
        && draw <= DateOnly.FromDateTime(receivedAt.UtcDateTime.AddHours(14));
}

// Evidence is private even after checkout. Only staff can retrieve it. Replace the intake
// images with the pages staff have cleared before assembling a publishable application.
public sealed class LabSubmissionStore
{
    private readonly DatabaseManager _database;
    private readonly TimeProvider _clock;
    private readonly SubmissionConfirmationStore _confirmations;
    private readonly LabSubmissionMail _mail;

    public LabSubmissionStore(DatabaseManager database, TimeProvider clock, Config config, SubmissionConfirmationStore confirmations)
    {
        _database = database;
        _clock = clock;
        _confirmations = confirmations;
        _mail = new(config, confirmations);
        database.RunDurable(db =>
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS LabSubmissions(
                    Id TEXT PRIMARY KEY, OwnerHash TEXT NOT NULL UNIQUE, ResultHash TEXT UNIQUE,
                    Fingerprint TEXT NOT NULL, Expires INTEGER NOT NULL, Data TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_LabSubmissions_Expires ON LabSubmissions(Expires);
                CREATE TABLE IF NOT EXISTS LabImages(
                    Id TEXT NOT NULL, Page INTEGER NOT NULL, Extension TEXT NOT NULL, Content BLOB NOT NULL,
                    PRIMARY KEY(Id, Page)
                );
                """;
            cmd.ExecuteNonQuery();
        });
    }

    internal static bool ValidToken(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    internal LabSubmission? ForApplicant(string? token) => !ValidToken(token) ? null :
        _database.Run(db => Find(db, "OwnerHash=$value OR ResultHash=$value", SubmissionConfirmationStore.Key(token!)));

    internal SubmissionConfirmation? Receipt(LabSubmission lab) =>
        lab.Application is not null && _confirmations.Get(lab.ApplicationId) is { } stored
            && stored.RequestFingerprint == lab.Application.Fingerprint ? stored : null;

    internal LabSubmission? ForResult(string? token) => !ValidToken(token) ? null :
        _database.Run(db => Find(db, "ResultHash=$value", SubmissionConfirmationStore.Key(token!)));

    internal LabSubmission? ForReview(string id) => _database.Run(db => Find(db, "Id=$value", id));

    internal object Status(LabSubmission lab) => new
    {
        lab.Id, lab.Clock, lab.PageCount, lab.ReceivedAt,
        applied = lab.Application is not null, reviewed = lab.Panel is not null, lab.ResultInWelcome,
        intakeDelivery = NoticeDelivery($"labs:{lab.Id}:received"),
        staffApplicationDelivery = NoticeDelivery($"labs:{lab.Id}:pending"),
        applicantReceiptDelivery = lab.Application is null ? null : _confirmations.DeliveryState(lab.ApplicationId),
        resultDelivery = _confirmations.DeliveryState($"labs:{lab.Id}:result"),
        reviewedArchiveDelivery = _confirmations.DeliveryState($"labs:{lab.Id}:application")
    };

    // Multipart private reports commit together. Do not report successful
    // delivery while a later attachment is still queued or needs attention.
    private string? NoticeDelivery(string key)
    {
        var state = _confirmations.DeliveryState(key);
        for (int part = 2; state == "Sent" && part <= 37; part++)
        {
            var next = _confirmations.DeliveryState($"{key}:{part}");
            if (next is null) break;
            state = next;
        }
        return state;
    }

    private LabSubmission? Find(SqliteConnection db, string predicate, string value, SqliteTransaction? tx = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT Data FROM LabSubmissions WHERE ({predicate}) AND Expires > $now";
        cmd.Parameters.AddWithValue("$value", value);
        cmd.Parameters.AddWithValue("$now", _clock.GetUtcNow().ToUnixTimeSeconds());
        return cmd.ExecuteScalar() is string json ? ApplicationRecordJson.Read<LabSubmission>(json) : null;
    }

    internal IReadOnlyList<LabSubmission> Pending(string? after = null) => _database.Run(db =>
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT Data FROM LabSubmissions WHERE Expires > $now AND json_extract(Data, '$.Panel') IS NULL
              AND rowid > COALESCE((SELECT rowid FROM LabSubmissions WHERE Id=$after), 0)
            ORDER BY rowid LIMIT 100
            """;
        cmd.Parameters.AddWithValue("$now", _clock.GetUtcNow().ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$after", (object?)after ?? DBNull.Value);
        using var rows = cmd.ExecuteReader();
        var pending = new List<LabSubmission>();
        while (rows.Read()) pending.Add(ApplicationRecordJson.Read<LabSubmission>(rows[0]));
        return pending;
    });

    // Earlier releases saved Apply without notifying staff until review. Only
    // fill a missing notice. A delivery record in ANY state prevents replay.
    internal void RecoverMissingApplicationNotices()
    {
        string? after = null;
        while (Pending(after) is { Count: > 0 } batch)
        {
            foreach (var lab in batch)
            {
                if (lab.Application is not { SubmittedAtUtc: null } ||
                    _confirmations.DeliveryState($"labs:{lab.Id}:pending") is not null ||
                    _confirmations.DeliveryState($"labs:{lab.Id}:application") is not null)
                    continue;

                var submitted = Receipt(lab)?.ExpiresAtUtc - ApplicationSubmissionRetryStore.CompletedSubmissionLifetime;
                _database.RunDurable(db =>
                {
                    using var tx = db.BeginTransaction();
                    // Staff may have finished the review since discovery. The
                    // normal outbox key also deduplicates concurrent recoveries.
                    if (Find(db, "Id=$value", lab.Id, tx) is not { Panel: null, Application: { } application } active)
                        return;
                    var notice = active with { Application = application with { SubmittedAtUtc = submitted } };
                    // The earlier intake email only had a link to the retired staff page.
                    var originals = Enumerable.Range(1, active.PageCount).Select(page => ReadImage(db, active.Id, page, tx)
                        ?? throw new InvalidDataException("Missing lab page.")).ToArray();
                    _mail.Staff(tx, notice, _clock.GetUtcNow(), originals);
                    tx.Commit();
                });
            }
            after = batch[^1].Id;
        }
    }

    // Expire reports even if no further applications arrive. Keep the mail
    // delivery tombstones, never an extra copy of an expired link or archive.
    internal void RemoveExpired() => _database.RunDurable(db =>
    {
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Id FROM LabSubmissions WHERE Expires <= $now";
        cmd.Parameters.AddWithValue("$now", _clock.GetUtcNow().ToUnixTimeSeconds());
        var expired = new List<string>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) expired.Add(reader.GetString(0));
        if (expired.Count == 0) return;

        foreach (var id in expired) SubmissionConfirmationStore.ForgetLabMessages(tx, id);
        cmd.CommandText = """
            DELETE FROM LabImages WHERE Id IN (SELECT Id FROM LabSubmissions WHERE Expires <= $now);
            DELETE FROM LabSubmissions WHERE Expires <= $now;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    });

    internal LabSubmission? Receive(string token, string fingerprint, LabSubmission entry, List<ApplicationImage> pages)
        => _database.RunDurable(db =>
    {
        var now = _clock.GetUtcNow();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var hash = SubmissionConfirmationStore.Key(token);
        cmd.CommandText = """
            INSERT INTO LabSubmissions(Id, OwnerHash, Fingerprint, Expires, Data)
            VALUES($id, $hash, $fingerprint, $expires, $data) ON CONFLICT(OwnerHash) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$hash", hash);
        cmd.Parameters.AddWithValue("$fingerprint", fingerprint);
        cmd.Parameters.AddWithValue("$expires", now.AddDays(30).ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$data", JsonSerializer.Serialize(entry));
        if (cmd.ExecuteNonQuery() == 0)
        {
            // A lost response may be retried, but cannot replace files or change the recipient.
            cmd.CommandText = "SELECT Data FROM LabSubmissions WHERE OwnerHash=$hash AND Fingerprint=$fingerprint";
            return cmd.ExecuteScalar() is string json ? ApplicationRecordJson.Read<LabSubmission>(json) : null;
        }
        for (int i = 0; i < pages.Count; i++) PutImage(tx, entry.Id, i + 1, pages[i]);
        _mail.Staff(tx, entry, now, pages);
        tx.Commit();
        return entry;
    });

    internal ApplicationImage? Image(string id, int page) => _database.Run(db => ReadImage(db, id, page));

    private static ApplicationImage? ReadImage(SqliteConnection db, string id, int page, SqliteTransaction? tx = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Content, Extension FROM LabImages WHERE Id=$id AND Page=$page";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$page", page);
        using var row = cmd.ExecuteReader();
        return row.Read() ? new ApplicationImage((byte[])row[0], row.GetString(1)) : null;
    }

    // Page zero is reserved for the portrait, never a lab report.
    private static void PutImage(SqliteTransaction tx, string id, int page, ApplicationImage image)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO LabImages VALUES($id, $page, $ext, $bytes)";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$page", page);
        cmd.Parameters.AddWithValue("$ext", image.Extension);
        cmd.Parameters.AddWithValue("$bytes", image.Bytes);
        cmd.ExecuteNonQuery();
    }

    internal LabSubmission? SaveProgress(string id, int version, LabDraft draft, ApplicationImage? portrait) =>
        Change(id, (entry, tx) =>
        {
            if (entry.Application is not null || entry.Version != version) return null;
            if (portrait is not null) PutImage(tx, id, 0, portrait);
            if (draft.Stage == 6 && portrait is null && ReadImage(tx.Connection!, id, 0, tx) is null) return null;
            return entry with { Draft = draft, Version = version + 1 };
        });

    internal bool Apply(LabSubmission expected, LabApplication application, ApplicationImage portrait) =>
        Change(expected.Id, (entry, tx) =>
        {
            if (entry.Application is not null)
                return entry.Application.Fingerprint == application.Fingerprint ? entry : null;
            // A concurrent review may have corrected the day used for pricing.
            if (entry.DrawDate != expected.DrawDate) return null;
            PutImage(tx, entry.Id, 0, portrait);
            return entry with
            {
                Application = application with { SubmittedAtUtc = _clock.GetUtcNow() },
                Draft = new LabDraft(), Version = entry.Version + 1
            };
        }) is not null;

    internal bool Review(LabSubmission expected, BiomarkerData panel, List<ApplicationImage> pages, bool resultInWelcome)
    {
        var token = resultInWelcome ? null : Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        return Change(expected.Id, (entry, tx) =>
        {
            // Applying during review changes which email was approved.
            if (entry.Panel is not null || entry.Application?.Fingerprint != expected.Application?.Fingerprint ||
                (resultInWelcome && entry.Application is null)) return null;
            using var cmd = tx.Connection!.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM LabImages WHERE Id=$id AND Page>0";
            cmd.Parameters.AddWithValue("$id", entry.Id);
            cmd.ExecuteNonQuery();
            for (int i = 0; i < pages.Count; i++) PutImage(tx, entry.Id, i + 1, pages[i]);
            if (token is not null) _mail.Result(tx, entry, token, _clock.GetUtcNow());
            return entry with { DrawDate = panel.Date!, Panel = panel, PageCount = pages.Count, ResultInWelcome = resultInWelcome };
        }, token) is not null;
    }

    // Apply always notifies staff, independently of checkout. If review comes
    // later it adds the complete archive once, never a ZIP of the original labs.
    private LabSubmission? Change(string id, Func<LabSubmission, SqliteTransaction, LabSubmission?> update,
        string? resultToken = null) => _database.RunDurable(db =>
    {
        using var tx = db.BeginTransaction();
        var current = Find(db, "Id=$value", id, tx);
        if (current is null || update(current, tx) is not { } next) return null;
        if (ReferenceEquals(current, next)) return current;

        var now = _clock.GetUtcNow();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE LabSubmissions SET Data=$data, ResultHash=COALESCE($result, ResultHash),
                Expires=COALESCE($expires, Expires) WHERE Id=$id
            """;
        cmd.Parameters.AddWithValue("$data", JsonSerializer.Serialize(next));
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$result", resultToken is null ? DBNull.Value : SubmissionConfirmationStore.Key(resultToken));
        cmd.Parameters.AddWithValue("$expires", current.Panel is null && next.Panel is not null
            ? now.AddDays(30).ToUnixTimeSeconds() : DBNull.Value);
        cmd.ExecuteNonQuery();
        if (next.Application is not null)
            _mail.Staff(tx, next, now, archive: next.Panel is null ? null : BuildArchive(db, next, tx));
        tx.Commit();
        return next;
    });

    internal byte[] Archive(LabSubmission entry) => _database.Run(db => BuildArchive(db, entry));

    private static byte[] BuildArchive(SqliteConnection db, LabSubmission entry, SqliteTransaction? tx = null) =>
        LabSubmissionMail.Archive(entry, page => ReadImage(db, entry.Id, page, tx)
            ?? throw new InvalidDataException("Missing reviewed image."));
}
