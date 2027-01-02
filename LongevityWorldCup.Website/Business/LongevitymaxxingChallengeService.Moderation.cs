using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    // Practice and catch-up days follow the participant's local calendar. Use elapsed
    // time from first confirmation so changing time zones cannot shorten the wait.
    private static int ReplyMediaWaitSeconds(ParticipantRecord author, DateTimeOffset now)
        => (int)Math.Max(0, Math.Ceiling((author.ConfirmedAtUtc!.Value.AddHours(24) - now).TotalSeconds));

    private static void CheckReplyMedia(ParticipantRecord author, string postAuthorId, DateTimeOffset now,
        string body, bool addingPhotos)
    {
        if (author.Id == postAuthorId || ReplyMediaWaitSeconds(author, now) == 0) return;
        if (addingPhotos || ReplyLink().IsMatch(body))
            throw new InvalidOperationException("Photos and links unlock here 24 hours after you confirm your email.");
    }

    // Include the renderer's HTTP(S) and www links, protocol-relative URLs and
    // bare hosts, including inside Markdown. Decimals and @mentions are text.
    [GeneratedRegex(@"(?:^|[^\p{L}\p{N}_@])(?:" +
        """(?:(?:https?:|ftp:)?//|www\.|mailto:)[^\s<>"']""" +
        @"|[\p{L}\p{N}][\p{L}\p{N}-]{0,62}\.(?:\p{L}{2,}|xn--[a-z0-9-]+)(?:$|[^\p{L}\p{N}_-])" +
        @"|(?:[0-9]{1,3}\.){3}[0-9]{1,3}\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ReplyLink();

    // The same generated handles recur across unrelated throwaway inboxes.
    // Keep ordinary names, athlete profiles and account recovery unaffected.
    private static bool IsCampaignSignup(LongevitymaxxingSignupRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.AthleteLink) || request.TimeZoneId is not ("UTC" or "Etc/UTC"))
            return false;

        var match = CampaignHandle().Match(request.DisplayName?.Trim() ?? "");
        return match.Success && match.Groups[1].Value.Count(char.IsAsciiDigit) is >= 3 and < 8;
    }

    [GeneratedRegex(@"^leop[\s._-]*([a-z0-9]{8})(?:\s+[ab])?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex CampaignHandle();

    // A snippet of code, a formula or a relative path alone is fine. This is a spam
    // check on new posts only. Continue escaping all text when rendering it.
    private static bool LooksLikeProbe(string text)
    {
        var signals = 0;
        if (text.Contains("<script", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("</script>", StringComparison.OrdinalIgnoreCase)) signals++;
        if (text.Contains("../../", StringComparison.Ordinal)) signals++;
        if (text.Contains("$(id)", StringComparison.OrdinalIgnoreCase)) signals++;
        if (text.Contains("{{", StringComparison.Ordinal) && TemplateCalculation().IsMatch(text)) signals++;
        return signals >= 2;
    }

    [GeneratedRegex(@"\{\{\s*[0-9]+\s*[*+/-]\s*[0-9]+\s*\}\}", RegexOptions.NonBacktracking)]
    private static partial Regex TemplateCalculation();

    private void CheckDiscussionText(string participantId, string? text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text) || !LooksLikeProbe(text)) return;

        // Keep only the latest 32 private excerpts. No images, credentials or
        // request bodies. This must run before the separate publication transaction.
        _db.Run(sqlite =>
        {
            using var transaction = sqlite.BeginTransaction();
            using var hold = sqlite.CreateCommand();
            hold.Transaction = transaction;
            hold.CommandText = """
                INSERT INTO LongevitymaxxingHeldText (ParticipantId, HeldAtUtc, Body)
                VALUES (@author, @now, @text);
                DELETE FROM LongevitymaxxingHeldText WHERE Id IN (
                    SELECT Id FROM LongevitymaxxingHeldText ORDER BY Id DESC LIMIT -1 OFFSET 32
                );
                """;
            Add(hold, "@author", participantId);
            Add(hold, "@now", now.ToString("o"));
            Add(hold, "@text", text[..Math.Min(2048, text.Length)]);
            hold.ExecuteNonQuery();
            transaction.Commit();
        });
        throw new InvalidOperationException("Your text was flagged and hasn’t been published. Please revise it and try again.");
    }
}
