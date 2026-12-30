using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace LongevityWorldCup.Website.Business;

public class XEventService
{
    private readonly XApiClient _x;
    private readonly ILogger<XEventService> _log;
    private readonly IServiceProvider _services;
    private readonly CustomEventImageService _customEventImages;
    internal XPostHistory? History { get; }
    private volatile SocialAthleteDirectory _directory = SocialAthleteDirectory.Empty;

    public XEventService(XApiClient x, ILogger<XEventService> log, IServiceProvider services, CustomEventImageService customEventImages, XPostHistory? history = null)
    {
        _x = x;
        History = history;
        _log = log;
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _customEventImages = customEventImages ?? throw new ArgumentNullException(nameof(customEventImages));
    }

    public bool IsConfigured => _x.IsConfigured;

    public void SetAthletesForX(IReadOnlyList<AthleteForX> items)
        => SetDirectory(new(items));

    internal void SetDirectory(SocialAthleteDirectory directory)
        => _directory = directory;

    public async Task SendAsync(string text)
    {
        _ = await TrySendAsync(text, null);
    }

    public async Task SendAsync(string text, IReadOnlyList<string>? mediaIds)
    {
        _ = await TrySendAsync(text, mediaIds);
    }

    public Task<bool> TrySendAsync(string text)
    {
        return TrySendAsync(text, null);
    }

    public Task<bool> TrySendAsync(string text, IReadOnlyList<string>? mediaIds)
        => TrySendPostAsync(text, mediaIds, "Direct");

    internal async Task<bool> TrySendPostAsync(string text, IReadOnlyList<string>? mediaIds,
        string kind, string? eventId = null, string? variant = null)
    {
        string? code = null;
        if (kind != "Direct")
            (text, code) = XPostHistory.TagLink(text, kind, variant);

        string? id = null;
        var sent = await SocialPostRetry.TrySendAsync(
            async () => id = await _x.SendTweetAsync(text, mediaIds, null, true),
            _log, "X send", text, retryMissingPostId: true);
        // Recording a receipt must never cause a second tweet.
        if (sent && id is not null && !_x.IsPreview)
        {
            try { History?.Record(id, kind, variant, eventId, code); }
            catch (Exception ex) { _log.LogError(ex, "Could not save X post {Id} ({Kind})", id, kind); }
        }
        return sent;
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
            return !string.IsNullOrWhiteSpace(donationMessage) && await TrySendPostAsync(donationMessage, null, type.ToString(), eventId);
        }

        var msg = BuildMessage(type, rawText, _directory, useSampleSize: false);
        if (string.IsNullOrWhiteSpace(msg)) return false;
        return await TrySendPostAsync(msg, null, type.ToString(), eventId);
    }

    public string? TryBuildMessage(EventType type, string rawText, string? eventId = null, bool visibleOnWebsite = true)
    {
        if (type == EventType.DonationReceived)
            return DonationReceivedPost.BuildText(rawText, visibleOnWebsite ? eventId : null);

        var directory = _directory;
        if (type == EventType.CustomEvent)
        {
            if (string.IsNullOrWhiteSpace(eventId))
                return null;

            return CustomPlan(eventId, rawText, directory, visibleOnWebsite).Plan.PostText;
        }

        var message = BuildMessage(type, rawText, directory, useSampleSize: true);
        if (string.IsNullOrWhiteSpace(message))
            return null;

        return message;
    }

    public string? TryBuildFillerMessage(FillerType fillerType, string payloadText)
    {
        var athletes = GetAthletes();
        var directory = _directory;
        var message = XMessageBuilder.ForFiller(
            fillerType,
            payloadText ?? "",
            directory.NameForX,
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
        bool useSampleSize)
    {
        return XMessageBuilder.ForEventText(
            type,
            rawText,
            directory.NameForX,
            sampleForBasis: useSampleSize ? directory.SampleSize : null,
            getFieldSizeForLeague: GetFieldSizeForLeague,
            getEpisodeUrlForSlug: directory.Podcast,
            getLowestPhenoAgeForSlug: directory.LowestPhenoAge,
            getLowestBortzAgeForSlug: directory.LowestBortzAge,
            getChronoAgeForSlug: directory.ChronoAge,
            getPhenoDiffForSlug: directory.PhenoDiff,
            getBortzDiffForSlug: directory.BortzDiff);
    }

    private (CustomEventSocialPlan Plan, string Kind) CustomPlan(string eventId, string rawText,
        SocialAthleteDirectory directory, bool visibleOnWebsite)
    {
        var plan = XCustomEventPost.BuildPlan(eventId, rawText, directory.NameForX, includeEventUrl: visibleOnWebsite);
        // Only rewrite our own automatically generated guest announcements.
        // An episode question must come from the actual title.
        const string suffix = " · Immortal Combat";
        if (plan.Mode == CustomEventPostMode.Text && plan.BodyText.EndsWith(suffix, StringComparison.Ordinal) &&
            History?.IsMediaStory(eventId) == true)
        {
            var title = plan.BodyText[..^suffix.Length];
            var credits = plan.TitleText
                .Replace(EventFeedText.PodcastFeature(""), " on Immortal Combat", StringComparison.Ordinal)
                .Replace(EventFeedText.PodcastFeature("", plural: true), " on Immortal Combat", StringComparison.Ordinal);
            var post = XRacePosts.WithLink($"{title}\n\n{credits}", plan.EventUrl);
            return (post is null ? plan : plan with { PostText = post }, "ImmortalCombat");
        }
        return (plan, nameof(EventType.CustomEvent));
    }

    private async Task<bool> TrySendCustomEventAsync(string rawText, string? eventId, bool visibleOnWebsite)
    {
        if (string.IsNullOrWhiteSpace(eventId))
        {
            _log.LogWarning("X custom event send skipped because event id was missing.");
            return false;
        }

        var directory = _directory;
        var (plan, kind) = CustomPlan(eventId, rawText, directory, visibleOnWebsite);
        _log.LogInformation(
            "X custom event plan for event {EventId}: mode {Mode}, visibleOnWebsite {VisibleOnWebsite}, postLength {PostLength}, titleLength {TitleLength}, bodyLength {BodyLength}",
            eventId,
            plan.Mode,
            visibleOnWebsite,
            plan.PostText.Length,
            plan.TitleText.Length,
            plan.BodyText.Length);

        if (plan.Mode == CustomEventPostMode.Text)
            return await TrySendPostAsync(plan.PostText, null, kind, eventId);

        if (!_customEventImages.IsConfigured)
        {
            _log.LogWarning("X custom event image send skipped because custom event images are not configured for event {EventId}.", eventId);
            return false;
        }

        using var imageStream = await _customEventImages.RenderToStreamAsync(rawText, directory.NameForX, useLinkedArtwork: plan.Mode == CustomEventPostMode.Artwork);
        if (imageStream is null)
        {
            _log.LogWarning("X custom event image render returned no stream for event {EventId}.", eventId);
            return false;
        }

        var upload = await _x.UploadMediaDetailedAsync(imageStream, "image/png");
        if (string.IsNullOrWhiteSpace(upload.MediaId))
        {
            if (upload.Failure is { Retryable: false })
            {
                throw new NonRetryableCustomEventDispatchException(
                    $"X custom event media upload failed permanently for event {eventId}. " +
                    $"StatusCode={upload.Failure.StatusCode} Summary={upload.Failure.Summary}");
            }

            _log.LogWarning("X custom event media upload returned no media id for event {EventId}.", eventId);
            return false;
        }

        _log.LogInformation(
            "X custom event {EventId} sending image post with mediaId {MediaId} and postLength {PostLength}",
            eventId,
            upload.MediaId,
            plan.PostText.Length);

        return await TrySendPostAsync(plan.PostText, [upload.MediaId], kind, eventId);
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
