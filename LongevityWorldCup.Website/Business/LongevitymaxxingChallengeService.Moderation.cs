using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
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
