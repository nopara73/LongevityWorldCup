using LongevityWorldCup.Website.Business;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public sealed class LongevitymaxxingReminderJob(
    LongevitymaxxingChallengeService challenge,
    EventDataService events,
    ILongevitymaxxingEmailSender email,
    ILogger<LongevitymaxxingReminderJob> logger) : IJob
{
    private readonly LongevitymaxxingChallengeService _challenge = challenge;
    private readonly EventDataService _events = events;
    private readonly ILongevitymaxxingEmailSender _email = email;
    private readonly ILogger<LongevitymaxxingReminderJob> _logger = logger;

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        => await ExecuteAtAsync(DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);

    internal async Task ExecuteAtAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Earlier SMTP requests can outlast a stop request or a check-in.
        // Refresh eligibility and links without holding the database across a send.
        foreach (var queued in _challenge.GetChallengeStartCandidates(now))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var start = _challenge.GetChallengeStartCandidates(now, queued.ParticipantId).SingleOrDefault();
                if (start is null)
                    continue;

                await _email.SendChallengeStartAsync(
                    start,
                    _challenge.BuildAccessUrl(start.AccessToken),
                    _challenge.BuildStopUrl(start.StopToken),
                    cancellationToken).ConfigureAwait(false);
                _challenge.MarkChallengeStartSent(start.ParticipantId, now);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Longevitymaxxing challenge start email failed for participant {ParticipantId}. ExceptionType={ExceptionType}",
                    queued.ParticipantId, ex.GetType().Name);
            }
        }

        _challenge.ApplyDailyReminderStopRules(now);

        foreach (var queued in _challenge.GetDailyReminderCandidates(now))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var reminder = _challenge.GetDailyReminderCandidates(now, queued.ParticipantId).SingleOrDefault();
                if (reminder is null)
                    continue;

                await _email.SendDailyReminderAsync(
                    reminder,
                    _challenge.BuildAccessUrl(reminder.AccessToken),
                    _challenge.BuildStopUrl(reminder.StopToken),
                    cancellationToken).ConfigureAwait(false);
                _challenge.MarkDailyReminderSent(reminder, now);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Longevitymaxxing daily reminder failed for participant {ParticipantId} day {ChallengeDay}. ExceptionType={ExceptionType}",
                    queued.ParticipantId, queued.ChallengeDay, ex.GetType().Name);
            }
        }

        try
        {
            _events.UpsertLongevitymaxxingChallengeResults(_challenge.GetFinalResultEventRows(now));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Longevitymaxxing challenge result highlights failed.");
        }
    }
}
