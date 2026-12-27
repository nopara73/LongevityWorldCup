using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public class FacebookEventService
{
    private readonly FacebookApiClient _facebook;
    private readonly ILogger<FacebookEventService> _log;
    private readonly CustomEventImageService _customEventImages;
    private readonly ThreadsEventService? _messageComposer;
    private volatile SocialAthleteDirectory _directory = SocialAthleteDirectory.Empty;

    public FacebookEventService(FacebookApiClient facebook, ILogger<FacebookEventService> log, CustomEventImageService customEventImages,
        ThreadsEventService? messageComposer = null)
    {
        _facebook = facebook;
        _log = log;
        _customEventImages = customEventImages ?? throw new ArgumentNullException(nameof(customEventImages));
        _messageComposer = messageComposer;
    }

    public bool IsConfigured => _facebook.IsConfigured;

    public void SetAthletesForFacebook(IReadOnlyList<AthleteForX> items)
        => SetDirectory(new(items));

    internal void SetDirectory(SocialAthleteDirectory directory)
        => _directory = directory;

    public async Task SendAsync(string text)
    {
        _ = await TrySendAsync(text);
    }

    public Task<bool> TrySendAsync(string text)
    {
        return SocialPostRetry.TrySendAsync(
            () => _facebook.SendPostAsync(text),
            _log,
            "Facebook send",
            text,
            retryMissingPostId: true);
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
        if (type != EventType.CustomEvent)
        {
            var message = TryBuildMessage(type, rawText, eventId, visibleOnWebsite);
            return !string.IsNullOrWhiteSpace(message) && await TrySendAsync(message);
        }

        if (type != EventType.CustomEvent || string.IsNullOrWhiteSpace(eventId))
        {
            _log.LogWarning("Facebook event send skipped because the event type is unsupported or the custom event id is missing. Type: {EventType}, EventIdPresent: {HasEventId}", type, !string.IsNullOrWhiteSpace(eventId));
            return false;
        }

        var directory = _directory;
        var plan = CustomEventSocialComposer.BuildPlan(eventId, rawText, FacebookApiClient.MaxTextLength, directory.DisplayName, visibleOnWebsite);
        _log.LogInformation(
            "Facebook custom event plan for event {EventId}: mode {Mode}, visibleOnWebsite {VisibleOnWebsite}, postLength {PostLength}, titleLength {TitleLength}, bodyLength {BodyLength}",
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
            _log.LogWarning("Facebook custom event image send skipped because custom event images are not configured for event {EventId}.", eventId);
            return false;
        }

        var imageAsset = await _customEventImages.RenderAsync(eventId, rawText, directory.DisplayName, useLinkedArtwork: plan.Mode == CustomEventPostMode.Artwork);
        if (imageAsset is null)
        {
            _log.LogWarning("Facebook custom event image render returned no asset for event {EventId}.", eventId);
            return false;
        }

        _log.LogInformation(
            "Facebook custom event {EventId} sending image post with imageUrl {ImageUrl} and postLength {PostLength}",
            eventId,
            imageAsset.Value.PublicUrl,
            plan.PostText.Length);

        return await SocialPostRetry.TrySendAsync(
            () => _facebook.SendPhotoPostAsync(plan.PostText, imageAsset.Value.PublicUrl),
            _log,
            "Facebook image send",
            plan.PostText,
            retryMissingPostId: true);
    }

    public string? TryBuildMessage(EventType type, string rawText, string? eventId = null, bool visibleOnWebsite = true)
    {
        if (type == EventType.DonationReceived)
            return DonationReceivedPost.BuildText(rawText, visibleOnWebsite ? eventId : null);

        var directory = _directory;
        if (type != EventType.CustomEvent || string.IsNullOrWhiteSpace(eventId))
            return type == EventType.CustomEvent ? null
                : _messageComposer?.TryBuildMessage(type, rawText, eventId, visibleOnWebsite, directory, directory.DisplayName);

        return CustomEventSocialComposer.BuildPlan(eventId, rawText, FacebookApiClient.MaxTextLength, directory.DisplayName, visibleOnWebsite).PostText;
    }

    public string? TryBuildFillerMessage(FillerType fillerType, string payloadText)
    {
        _ = payloadText;

        if (fillerType == FillerType.HistoryDocument)
            return HistoryDocumentReminderPost.BuildText();

        if (fillerType == FillerType.Ruleset)
            return RulesetReminderPost.BuildText();

        if (fillerType == FillerType.GitHubRepository)
            return GitHubRepositoryReminderPost.BuildText();

        if (fillerType == FillerType.Donation)
            return DonationReminderPost.BuildText();

        return null;
    }

    public string SlugToName(string slug) => _directory.DisplayName(slug);
}
