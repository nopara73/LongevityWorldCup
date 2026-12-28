using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace LongevityWorldCup.Website.Business;

public class ThreadsEventService
{
    private readonly ThreadsApiClient _threads;
    private readonly ILogger<ThreadsEventService> _log;
    private readonly IServiceProvider _services;
    private readonly CustomEventImageService _customEventImages;
    private volatile SocialAthleteDirectory _directory = SocialAthleteDirectory.Empty;

    public ThreadsEventService(ThreadsApiClient threads, ILogger<ThreadsEventService> log, IServiceProvider services, CustomEventImageService customEventImages)
    {
        _threads = threads;
        _log = log;
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _customEventImages = customEventImages ?? throw new ArgumentNullException(nameof(customEventImages));
    }

    public bool IsConfigured => _threads.IsConfigured;

    public Task EnsureAccessTokenFreshAsync(CancellationToken ct = default)
    {
        return _threads.EnsureAccessTokenFreshAsync(ct);
    }

    public void SetAthletesForThreads(IReadOnlyList<AthleteForX> items)
        => SetDirectory(new(items));

    internal void SetDirectory(SocialAthleteDirectory directory)
        => _directory = directory;

    public async Task SendAsync(string text)
    {
        _ = await TrySendAsync(text);
    }

    public Task<bool> TrySendAsync(string text)
    {
        // The client owns container/publish retries; a missing id must not restart the post.
        return SocialPostRetry.TrySendAsync(
            () => _threads.SendPostAsync(text),
            _log,
            "Threads send",
            text,
            retryMissingPostId: false);
    }

    public Task<bool> TrySendImageAsync(string text, string imageUrl)
    {
        text ??= "";
        imageUrl = imageUrl?.Trim() ?? "";

        return SocialPostRetry.TrySendAsync(
            () => _threads.SendImagePostAsync(text, imageUrl),
            _log,
            "Threads image send",
            text,
            retryMissingPostId: false);
    }

    public async Task SendEventAsync(EventType type, string rawText)
    {
        _ = await TrySendEventAsync(type, rawText);
    }

    public async Task<bool> TrySendEventAsync(EventType type, string rawText)
    {
        return await TrySendEventAsync(type, rawText, eventId: null);
    }

    public async Task<bool> TrySendEventAsync(EventType type, string rawText, string? eventId, bool visibleOnWebsite = true)
    {
        if (type == EventType.CustomEvent)
            return await TrySendCustomEventAsync(rawText, eventId, visibleOnWebsite);

        if (type == EventType.DonationReceived)
        {
            var donationMessage = DonationReceivedPost.BuildText(rawText, visibleOnWebsite ? eventId : null);
            return !string.IsNullOrWhiteSpace(donationMessage) && await TrySendAsync(donationMessage);
        }

        var msg = BuildMessage(type, rawText, _directory, useSampleSize: false);
        if (string.IsNullOrWhiteSpace(msg)) return false;
        return await TrySendAsync(msg);
    }

    public string? TryBuildMessage(EventType type, string rawText, string? eventId = null, bool visibleOnWebsite = true,
        Func<string, string>? resolveAthlete = null)
        => TryBuildMessage(type, rawText, eventId, visibleOnWebsite, _directory, resolveAthlete);

    internal string? TryBuildMessage(EventType type, string rawText, string? eventId, bool visibleOnWebsite,
        SocialAthleteDirectory directory, Func<string, string>? resolveAthlete)
    {
        if (type == EventType.DonationReceived)
            return DonationReceivedPost.BuildText(rawText, visibleOnWebsite ? eventId : null);

        if (type == EventType.CustomEvent)
        {
            if (string.IsNullOrWhiteSpace(eventId))
                return null;

            return CustomEventSocialComposer.BuildThreadsPlan(eventId, rawText, resolveAthlete ?? directory.NameForThreads, includeEventUrl: visibleOnWebsite).PostText;
        }

        var message = BuildMessage(type, rawText, directory, useSampleSize: true, resolveAthlete);
        if (string.IsNullOrWhiteSpace(message))
            return null;

        return message;
    }

    public string? TryBuildFillerMessage(FillerType fillerType, string payloadText)
    {
        var athletes = GetAthletes();
        var directory = _directory;
        var message = ThreadsMessageBuilder.ForFiller(
            fillerType,
            payloadText ?? "",
            directory.NameForThreads,
            sampleForBasis: directory.SampleSize,
            getFieldSizeForLeague: GetFieldSizeForLeague,
            getBortzFieldSizeForLeague: GetBortzFieldSizeForLeague,
            getTop3SlugsForLeague: athletes.GetTop3SlugsForLeague,
            getRecentNewcomersForX: athletes.GetRecentNewcomersForX,
            getBestDomainWinnerSlug: athletes.GetBestDomainWinnerSlug);
        if (string.IsNullOrWhiteSpace(message))
            return null;

        return message;
    }

    private string BuildMessage(EventType type, string rawText, SocialAthleteDirectory directory,
        bool useSampleSize, Func<string, string>? resolveAthlete = null)
    {
        return ThreadsMessageBuilder.ForEventText(
            type,
            rawText,
            resolveAthlete ?? directory.NameForThreads,
            sampleForBasis: useSampleSize ? directory.SampleSize : null,
            getFieldSizeForLeague: GetFieldSizeForLeague,
            getEpisodeUrlForSlug: directory.Podcast,
            getLowestPhenoAgeForSlug: directory.LowestPhenoAge,
            getLowestBortzAgeForSlug: directory.LowestBortzAge,
            getChronoAgeForSlug: directory.ChronoAge,
            getPhenoDiffForSlug: directory.PhenoDiff,
            getBortzDiffForSlug: directory.BortzDiff);
    }

    private async Task<bool> TrySendCustomEventAsync(string rawText, string? eventId, bool visibleOnWebsite)
    {
        if (string.IsNullOrWhiteSpace(eventId))
        {
            _log.LogWarning("Threads custom event send skipped because event id was missing.");
            return false;
        }

        var directory = _directory;
        var plan = CustomEventSocialComposer.BuildThreadsPlan(eventId, rawText, directory.NameForThreads, includeEventUrl: visibleOnWebsite);
        _log.LogInformation(
            "Threads custom event plan for event {EventId}: mode {Mode}, visibleOnWebsite {VisibleOnWebsite}, captionLength {CaptionLength}, titleLength {TitleLength}, bodyLength {BodyLength}",
            eventId,
            plan.Mode,
            visibleOnWebsite,
            plan.PostText.Length,
            plan.TitleText.Length,
            plan.BodyText.Length);

        if (plan.Mode == CustomEventPostMode.Text)
            return await TrySendAsync(plan.PostText);

        if (!_customEventImages.IsConfigured)
        {
            _log.LogWarning("Threads custom event image send skipped because custom event images are not configured for event {EventId}.", eventId);
            return false;
        }

        var imageAsset = await _customEventImages.RenderAsync(eventId, rawText, directory.NameForThreads, useLinkedArtwork: plan.Mode == CustomEventPostMode.Artwork);
        if (imageAsset is null)
        {
            _log.LogWarning("Threads custom event image render returned no asset for event {EventId}.", eventId);
            return false;
        }

        _log.LogInformation(
            "Threads custom event {EventId} sending image post with imageUrl {ImageUrl} and captionLength {CaptionLength}",
            eventId,
            imageAsset.Value.PublicUrl,
            plan.PostText.Length);

        return await TrySendImageAsync(plan.PostText, imageAsset.Value.PublicUrl);
    }

    private AthleteDataService GetAthletes()
    {
        return _services.GetRequiredService<AthleteDataService>();
    }

    private int? GetFieldSizeForLeague(string leagueSlug)
    {
        if (string.IsNullOrWhiteSpace(leagueSlug))
            return null;

        return GetAthletes().GetLeagueFieldSize(leagueSlug);
    }

    private int? GetBortzFieldSizeForLeague(string leagueSlug)
    {
        if (string.IsNullOrWhiteSpace(leagueSlug))
            return null;

        return GetAthletes().GetLeagueBortzFieldSize(leagueSlug);
    }
}
