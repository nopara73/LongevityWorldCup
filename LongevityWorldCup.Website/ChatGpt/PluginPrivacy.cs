using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.ChatGpt;

// Reject private queries and suppress sensitive text in public names, highlights and guides.
// Structured fields are allowlisted separately.
internal static class PluginPrivacy
{
    private static readonly Regex Sensitive = new(
        @"[\w.+-]+@[\w.-]+\.\w+|(?:[?&#]|%3f|%26)(?:token|stop|confirm|access_token|code|key)(?:=|%3d)" +
        @"|\bbearer\s+\S+|\b(?:password|passcode|date of birth|dob)\s*[:=]" +
        @"|\d\s*(?:mg/dL|mmol/(?:L|mol)|[µμu]mol/L|ng/mL|g/dL|cells/[µμu]L)\b" +
        @"|\b(?:albumin|glucose|creatinine|lymphocytes?|hba1c|crp|mcv|rdw|wbc|cystatin c|shbg|apoa1|" +
        @"urea|cholesterol|ggt|rbc|monocytes?|neutrophils?|alt|vitamin d|mch|alp)\s*[:=]?\s*\d",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static bool IsSensitive(string text) => Sensitive.IsMatch(text);
    internal static string? ForDisplay(string? text) => text == null || !IsSensitive(text) ? text : "[private details omitted]";
}
