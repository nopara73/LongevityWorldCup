using System.Globalization;
using System.Text;

namespace LongevityWorldCup.Website.Business;

public static class FlagCanonicalizer
{
    private static readonly Dictionary<string, (string Name, string Key)> Aliases =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["america"] = "United States",
            ["brasil"] = "Brazil",
            ["magyarorszag"] = "Hungary",
            ["nld"] = "Netherlands",
            ["nz"] = "New Zealand",
            ["nzd"] = "New Zealand",
            ["slovak republic"] = "Slovakia",
            ["svk"] = "Slovakia",
            ["turkiye"] = "Turkey",
            ["u s"] = "United States",
            ["u s a"] = "United States",
            ["united states of america"] = "United States",
            ["us"] = "United States",
            ["usa"] = "United States"
        }.ToDictionary(pair => pair.Key, pair => (pair.Value, NormalizeKey(pair.Value)), StringComparer.Ordinal);

    public static string GetCanonicalName(string? flag) => Resolve(flag).Name;

    internal static (string Name, string Key) Resolve(string? flag)
    {
        var name = NormalizeWhitespace(flag);
        if (name.Length == 0) return (string.Empty, string.Empty);

        var key = NormalizeKey(name);
        return Aliases.TryGetValue(key, out var alias) ? alias : (name, key);
    }

    internal static string NormalizeKey(string? value)
    {
        var normalized = (value ?? string.Empty).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        var pendingSeparator = false;

        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(c))
            {
                if (pendingSeparator && builder.Length > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(char.ToLowerInvariant(c));
                pendingSeparator = false;
            }
            else
            {
                pendingSeparator = true;
            }
        }

        return builder.ToString();
    }

    private static string NormalizeWhitespace(string? value)
        => string.Join(' ', (value ?? string.Empty).Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
