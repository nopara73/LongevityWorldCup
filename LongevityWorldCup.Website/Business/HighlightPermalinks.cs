using System.Globalization;
using System.Text;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

/// <summary>Allocate once on first website publication. Renames and withdrawals never recycle a URL.</summary>
internal static class HighlightPermalinks
{
    public static Dictionary<string, string> GetOrAssign(SqliteConnection db, IReadOnlyList<EventItem> visible)
    {
        var slugs = new Dictionary<string, string>(StringComparer.Ordinal);
        using var command = db.CreateCommand();
        command.CommandText = "SELECT EventId, Slug FROM HighlightPermalinks;";
        using (var reader = command.ExecuteReader())
            while (reader.Read()) slugs.Add(reader.GetString(0), reader.GetString(1));

        var missing = visible.Where(e => e.Type == EventType.CustomEvent && !slugs.ContainsKey(e.Id))
            .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id, StringComparer.Ordinal).ToArray();
        if (missing.Length == 0) return slugs;

        using var tx = db.BeginTransaction();
        command.Transaction = tx;
        command.CommandText = "INSERT INTO HighlightPermalinks (EventId, Slug) VALUES (@id, @slug);";
        var id = command.Parameters.Add("@id", SqliteType.Text);
        var slug = command.Parameters.Add("@slug", SqliteType.Text);
        var taken = slugs.Values.ToHashSet(StringComparer.Ordinal);
        foreach (var item in missing)
        {
            var stem = Stem(item.Text);
            var candidate = stem;
            for (var suffix = 2; !taken.Add(candidate); suffix++)
                candidate = stem + "-" + suffix.ToString(CultureInfo.InvariantCulture);

            id.Value = item.Id;
            slug.Value = candidate;
            command.ExecuteNonQuery();
            slugs.Add(item.Id, candidate);
        }
        tx.Commit();
        return slugs;
    }

    private static string Stem(string raw)
    {
        var (title, _) = CustomEventMarkup.SplitTitleAndContent(raw);
        var text = CustomEventMarkup.ToPlainText(title).Normalize(NormalizationForm.FormD);
        var stem = new StringBuilder();
        foreach (var c in text)
        {
            if (char.IsAsciiLetterOrDigit(c)) stem.Append(char.ToLowerInvariant(c));
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && stem.Length > 0 && stem[^1] != '-')
                stem.Append('-');
            if (stem.Length >= 90) break;
        }
        return stem.Length == 0 ? "announcement" : stem.ToString().TrimEnd('-');
    }
}
