using System.Text.Json.Nodes;

namespace LongevityWorldCup.Website.Tools;

internal static class AthleteBirthDate
{
    // Keep the full score precision. A single day can decide a place in the Crowd Age League.
    internal static double AgeAt(DateTime birthDateUtc, DateTime asOfUtc) =>
        (asOfUtc.Date - birthDateUtc.Date).TotalDays / 365.2425;

    internal static DateTime? ReadUtc(JsonObject? athlete)
    {
        if (athlete?["DateOfBirth"] is not JsonObject date)
            return null;

        var year = ReadPart("Year");
        var month = ReadPart("Month");
        var day = ReadPart("Day");
        if (year is < 1 or > 9999 || month is < 1 or > 12 ||
            day < 1 || day > DateTime.DaysInMonth(year, month))
            return null;

        return new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);

        int ReadPart(string key) =>
            date[key] is JsonValue value && value.TryGetValue<int>(out var part) ? part : 0;
    }
}
