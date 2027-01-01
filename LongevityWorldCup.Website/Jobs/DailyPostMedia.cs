using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Jobs;

internal sealed record DailyImage(byte[] Bytes, string ContentType, string Alt, string? PublicUrl = null);

public sealed class DailyPostMedia(XImageService images, LeagueOgImageService leagues,
    AthleteCountMilestoneMemeService memes, CustomEventImageService files)
{
    internal async Task<DailyImage?> RenderAsync(DailyPost post, PublicLeaderboardSnapshot field, CancellationToken ct,
        SocialLinkCard? athleteCards = null)
    {
        if (post.Filler is { Type: FillerType.Top3Leaderboard } league)
        {
            if (!EventHelpers.TryExtractLeague(league.Payload, out var slug) ||
                !leagues.TryGetLeaderboardPayload(field, slug == "ultimate" ? "/leaderboard" : "/league/" + slug,
                    QueryCollection.Empty, out var payload) ||
                await leagues.EnsureRenderedImageAsync(payload, ct) is not { } path)
                throw new InvalidOperationException("League image unavailable.");
            return new(await File.ReadAllBytesAsync(path, ct), "image/png", "Top three in order. " + string.Join(", ", payload.Top3Names));
        }

        var alt = post.Message.Split('\n')[0];
        Stream? stream;
        if (post.Insight is { } insight)
        {
            stream = await images.BuildInsightImageAsync(insight);
            alt = insight.Caption;
        }
        else if (post.Leader)
            stream = await images.BuildLeaderImageAsync(field);
        else if (post.Event is { Type: EventType.AthleteCountMilestone } item &&
            EventHelpers.TryExtractAthleteCount(item.Text, out var count))
        {
            if (memes.TryGetMeme(count, out var meme))
                return new(await File.ReadAllBytesAsync(meme.FullPath, ct), meme.ContentType, alt, meme.PublicUrl);
            stream = await images.BuildAthleteCountMilestoneImageAsync(count);
        }
        else if (athleteCards is not null && post.Subject is not null)
        {
            // Facebook treats the caption as text. Upload the athlete card with the post.
            var link = post.Message.Split('\n')[^1];
            if (!link.StartsWith("https://longevityworldcup.com/athlete/", StringComparison.Ordinal)) return null;
            var athlete = post.Event?.Type == EventType.AgeImprovementTop10Change && post.Coverage.EventIds.Length == 2
                ? await athleteCards.ImprovementRanksAsync(post.Subject, field, ct)
                : await athleteCards.RenderAsync(link, field, ct);
            if (athlete?.File is not { } file) throw new InvalidOperationException("Athlete image unavailable.");
            return new(await File.ReadAllBytesAsync(file, ct), "image/png", athlete.Title + ". " + athlete.Description);
        }
        else return null;

        await using var card = stream ?? throw new InvalidOperationException("Daily image unavailable.");
        using var buffer = new MemoryStream();
        await card.CopyToAsync(buffer, ct);
        return new(buffer.ToArray(), "image/png", alt);
    }

    // Meta fetches the image later and a signed Nostr note can outlive the standings.
    internal async Task<string> PublishAsync(DailyImage image, CancellationToken ct) =>
        image.PublicUrl ?? (await files.PublishPngAsync("daily", path => File.WriteAllBytesAsync(path, image.Bytes, ct), ct)).PublicUrl;
}
