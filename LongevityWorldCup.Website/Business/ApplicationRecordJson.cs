using System.Text.Json;

namespace LongevityWorldCup.Website.Business;

// The private response files and database records use the same serializer.
// Missing payment decisions must not deserialize as a free application.
internal static class ApplicationRecordJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    internal static T Read<T>(object value) where T : class
    {
        try
        {
            if (value is string json && JsonSerializer.Deserialize<T>(json, Options) is { } record)
                return record;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Unreadable application record.", ex);
        }
        throw new InvalidDataException("Missing application record.");
    }
}
