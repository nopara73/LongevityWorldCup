namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    // These entry points accept only identities verified by the first-party authorization page.
    internal string? VerifiedSessionEmail(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var participant = _db.Run(db => FindParticipantByAccessToken(db, token));
        return participant?.ConfirmedAtUtc == null ? null : participant.Email;
    }

    internal string? LinkedParticipant(string verifiedEmail)
    {
        var participant = _db.Run(db => FindParticipantByEmail(db, NormalizeEmail(verifiedEmail)));
        return participant?.ConfirmedAtUtc == null ? null : participant.AccessToken;
    }

    internal Task JoinVerifiedAsync(string email, string displayName, string zone, CancellationToken ct, DateTimeOffset? now = null)
        => SignupCoreAsync(new(email, displayName, zone, null), now, null, ct, verifiedJoin: true);

    // Remarks remain editable after the scoring window for a make-up day closes.
    internal (string Date, string? Note) LinkedRemarks(string token, int day)
    {
        var id = RequireParticipantByAccessToken(token).Id;
        var record = GetCheckInsFor(new HashSet<string> { id }).GetValueOrDefault(id)?.GetValueOrDefault(day)
            ?? throw new InvalidOperationException("No check-in on this date.");
        return (BuildSettings().StartDate.AddDays(day - 1).ToString("yyyy-MM-dd"), record.Note);
    }

    internal void SetReminders(string token, bool enabled)
    {
        if (!enabled) { StopChallengeEmails(token); return; }
        var participant = RequireParticipantByAccessToken(token);
        _db.Run(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = """
                UPDATE LongevitymaxxingParticipants
                SET StoppedEmailsAtUtc = NULL, UpdatedAtUtc = @now
                WHERE Id = @id
                """;
            Add(command, "@id", participant.Id);
            Add(command, "@now", DateTimeOffset.UtcNow.ToString("o"));
            command.ExecuteNonQuery();
        });
    }

    // Compare and write under the same serialization boundary as website check-ins.
    internal LongevitymaxxingParticipantState SaveLinkedCheckIn(LongevitymaxxingCheckInRequest request,
        LongevitymaxxingCheckInDraft? expected) => _db.Run(_ =>
    {
        var current = GetParticipantState(request.AccessToken).EligibleDays
            .SingleOrDefault(d => d.ChallengeDay == request.ChallengeDay);
        if (current == null || (current.Existing == null) != (expected == null) ||
            (expected != null && (current.Existing! with { Images = expected.Images }) != expected))
            throw new InvalidOperationException("The check-in has changed.");
        return SubmitCheckIn(request);
    });
}
