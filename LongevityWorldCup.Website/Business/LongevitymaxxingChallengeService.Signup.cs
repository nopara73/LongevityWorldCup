using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Globalization;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private static readonly EmailAddressAttribute EmailValidator = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _sendingLinks = new();

    private async Task<LongevitymaxxingSignupResult> SendLinkOnceAsync(
        FormSubmission? submission, Func<CancellationToken, Task<LongevitymaxxingSignupResult>> send, CancellationToken ct)
    {
        if (submission is null) return await send(ct).ConfigureAwait(false);

        // A retry can arrive while SMTP is still running. Wait only for this attempt,
        // without holding the database lock or tying delivery to the browser connection.
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        while (true)
        {
            var active = _sendingLinks.GetOrAdd(submission.Key, done);
            if (active == done) break;
            await active.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        try
        {
            if (_db.Run(sqlite => submission.Read(sqlite)) is string message)
                return new LongevitymaxxingSignupResult(message);
            ct.ThrowIfCancellationRequested();
            using var timeout = new CancellationTokenSource(PublicRequestTimeoutPolicies.PublicWorkTimeout);
            var result = await send(timeout.Token).ConfigureAwait(false);
            _db.Run(sqlite => submission.Complete(sqlite, null, result.Message));
            return result;
        }
        finally
        {
            _sendingLinks.TryRemove(submission.Key, out _);
            done.SetResult();
        }
    }

    public Task<LongevitymaxxingSignupResult> SignupAsync(
        LongevitymaxxingSignupRequest request,
        DateTimeOffset? nowUtc = null,
        HttpContext? context = null,
        CancellationToken ct = default,
        Guid? submissionId = null)
        => SendLinkOnceAsync(FormSubmission.Create("challenge-signup", submissionId, request),
            token => SignupCoreAsync(request, nowUtc, context, token), ct);

    private async Task<LongevitymaxxingSignupResult> SignupCoreAsync(
        LongevitymaxxingSignupRequest request, DateTimeOffset? nowUtc, HttpContext? context, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var now = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow);

            var email = NormalizeEmail(request.Email);
            var timeZoneId = NormalizeTimeZone(request.TimeZoneId);
            var athleteSlug = TryNormalizeAthleteSlug(request.AthleteLink);
            var athleteProfile = ResolveAthleteProfile(athleteSlug);
            var displayName = ResolveSignupDisplayName(request.DisplayName, athleteSlug, athleteProfile);
            var participant = _db.Run(sqlite => SaveSignup(sqlite, email, displayName, timeZoneId, athleteSlug, now));
            await SendParticipantLinkAsync(participant, ct).ConfigureAwait(false);

            await TrackChallengeEventAsync(
                "challenge_signup_succeeded",
                actorId: participant.Id,
                component: "signup",
                step: "submit",
                outcome: "succeeded",
                errorCode: null,
                durationMs: ElapsedMilliseconds(startedAt),
                metadata: new Dictionary<string, object?>
                {
                    ["signupState"] = participant.ConfirmedAtUtc is not null ? "existing" : "new",
                    ["athleteLinked"] = participant.AthleteSlug is not null
                },
                context: context,
                ct: ct).ConfigureAwait(false);

            return new LongevitymaxxingSignupResult("Check your email.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TrackChallengeEventAsync(
                "challenge_signup_failed",
                actorId: null,
                component: "signup",
                step: "submit",
                outcome: "failed",
                errorCode: StatsErrorCode(ex),
                durationMs: ElapsedMilliseconds(startedAt),
                metadata: new Dictionary<string, object?>
                {
                    ["athleteLinked"] = !string.IsNullOrWhiteSpace(request?.AthleteLink)
                },
                context: context,
                ct: ct).ConfigureAwait(false);
            throw;
        }
    }

    private ParticipantRecord SaveSignup(SqliteConnection sqlite, string email, string displayName,
        string timeZoneId, string? athleteSlug, DateTimeOffset now)
    {
        var existing = FindParticipantByEmail(sqlite, email);
        // Only pending signups can be corrected here. For confirmed participants
        // the form is a link request, even if it contains a different profile.
        if (existing?.ConfirmedAtUtc is not null) return existing;

        EnsureParticipantIdentityAvailable(sqlite, displayName, athleteSlug, existing?.Id);
        using var save = sqlite.CreateCommand();
        if (existing is null)
        {
            save.CommandText =
                $"""
                INSERT INTO LongevitymaxxingParticipants
                (Id, Email, DisplayName, TimeZoneId, AthleteSlug, AccessToken, ConfirmationToken, StopToken, CreatedAtUtc, UpdatedAtUtc)
                VALUES (@id, @email, @name, @tz, @athlete, @access, @confirm, @stop, @now, @now)
                RETURNING {ParticipantColumns};
                """;
            Add(save, "@email", email);
            Add(save, "@access", CreateToken());
            Add(save, "@confirm", CreateToken());
            Add(save, "@stop", CreateToken());
        }
        else
        {
            save.CommandText =
                $"""
                UPDATE LongevitymaxxingParticipants
                SET DisplayName = @name, TimeZoneId = @tz, AthleteSlug = @athlete, UpdatedAtUtc = @now
                WHERE Id = @id AND ConfirmedAtUtc IS NULL
                RETURNING {ParticipantColumns};
                """;
        }
        Add(save, "@id", existing?.Id ?? Guid.NewGuid().ToString("N"));
        Add(save, "@name", displayName);
        Add(save, "@tz", timeZoneId);
        Add(save, "@athlete", athleteSlug);
        Add(save, "@now", now.ToString("o"));
        return ReadParticipant(save) ?? FindParticipantByEmail(sqlite, email)
            ?? throw new InvalidOperationException("No challenge signup was found for that email.");
    }

    private Task SendParticipantLinkAsync(ParticipantRecord participant, CancellationToken ct)
        => participant.ConfirmedAtUtc is null
            ? _email.SendConfirmationAsync(participant.Email, participant.DisplayName,
                BuildChallengeUrl(("confirm", participant.ConfirmationToken)), ct)
            : _email.SendAccessLinkAsync(participant.Email, participant.DisplayName,
                BuildAccessUrl(participant.AccessToken), ct);

    public async Task<LongevitymaxxingAccessResult> ConfirmAsync(string confirmationToken, DateTimeOffset? nowUtc = null, CancellationToken ct = default)
    {
        var now = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow);
        var token = NormalizeToken(confirmationToken);
        var (participant, joined) = _db.Run(sqlite =>
        {
            using var transaction = sqlite.BeginTransaction(deferred: false);
            var current = FindParticipantByConfirmationToken(sqlite, token, transaction)
                ?? throw new UnauthorizedAccessException("Invalid confirmation link.");

            var firstConfirmation = current.ConfirmedAtUtc is null;
            if (firstConfirmation)
            {
                using var update = sqlite.CreateCommand();
                update.Transaction = transaction;
                update.CommandText =
                    """
                    UPDATE LongevitymaxxingParticipants
                    SET ConfirmedAtUtc = @confirmed,
                        UpdatedAtUtc = @updated
                    WHERE Id = @id;
                    """;
                Add(update, "@confirmed", now.ToString("o"));
                Add(update, "@updated", now.ToString("o"));
                Add(update, "@id", current.Id);
                update.ExecuteNonQuery();
                current = current with { ConfirmedAtUtc = now };
                InsertParticipantJoinedDiscussionPost(sqlite, transaction, current, now);
            }

            transaction.Commit();
            return (current, firstConfirmation);
        });

        // A saved confirmation link still opens the participant console after
        // an unsubscribe. Only the first confirmation requests a subscription.
        if (joined)
            await SubscribeNewParticipantAsync(participant.Email, ct).ConfigureAwait(false);

        return new LongevitymaxxingAccessResult(participant.AccessToken, GetParticipantState(participant.AccessToken, now));
    }

    private async Task SubscribeNewParticipantAsync(string email, CancellationToken ct)
    {
        try
        {
            var newsletterError = await NewsletterService.SubscribeAsync(email, _logger, _environment, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(newsletterError) &&
                !newsletterError.Contains("already subscribed", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Longevitymaxxing newsletter subscription returned: {Error}", newsletterError);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Longevitymaxxing newsletter subscription failed.");
        }
    }

    private static void InsertParticipantJoinedDiscussionPost(
        SqliteConnection sqlite,
        SqliteTransaction transaction,
        ParticipantRecord participant,
        DateTimeOffset occurredAtUtc)
    {
        var localDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(occurredAtUtc, ResolveTimeZone(participant.TimeZoneId)).DateTime);
        using var insert = sqlite.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            """
            INSERT OR IGNORE INTO LongevitymaxxingDiscussionSystemPosts
            (Id, Kind, ParticipantId, OccurredDate, OccurredAtUtc)
            VALUES (@id, @kind, @participantId, @date, @occurred);
            """;
        Add(insert, "@id", Guid.NewGuid().ToString("N"));
        Add(insert, "@kind", ParticipantJoinedDiscussionPostKind);
        Add(insert, "@participantId", participant.Id);
        Add(insert, "@date", localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(insert, "@occurred", occurredAtUtc.ToString("o"));
        insert.ExecuteNonQuery();
    }

    public Task<LongevitymaxxingSignupResult> ResendAccessLinkAsync(string email, DateTimeOffset? nowUtc = null,
        CancellationToken ct = default, Guid? submissionId = null)
    {
        var normalizedEmail = NormalizeEmail(email);
        return SendLinkOnceAsync(FormSubmission.Create("challenge-resend", submissionId, normalizedEmail),
            token => ResendAccessLinkCoreAsync(normalizedEmail, token), ct);
    }

    private async Task<LongevitymaxxingSignupResult> ResendAccessLinkCoreAsync(string normalizedEmail, CancellationToken ct)
    {
        var participant = _db.Run(sqlite => FindParticipantByEmail(sqlite, normalizedEmail))
            ?? throw new InvalidOperationException("No challenge signup was found for that email.");

        await SendParticipantLinkAsync(participant, ct).ConfigureAwait(false);
        return new LongevitymaxxingSignupResult("Link sent.");
    }

    internal static string NormalizeEmail(string email)
    {
        var normalized = (email ?? "").Trim();
        var bracketStart = normalized.IndexOf("<", StringComparison.Ordinal);
        var bracketEnd = bracketStart >= 0
            ? normalized.IndexOf(">", bracketStart + 1, StringComparison.Ordinal)
            : -1;
        if (bracketEnd > bracketStart)
        {
            normalized = normalized[(bracketStart + 1)..bracketEnd].Trim();
        }

        if (normalized.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["mailto:".Length..].Split('?', 2)[0].Trim();
        }

        if (!EmailValidator.IsValid(normalized))
            throw new InvalidOperationException("Valid email is required.");
        return normalized;
    }
}
