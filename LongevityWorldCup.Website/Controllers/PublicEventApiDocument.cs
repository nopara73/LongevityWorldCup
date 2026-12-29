using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Controllers;

/// <summary>
/// A persisted public competition Event. Property names and types match the live Event feed.
/// </summary>
public sealed class PublicEventApiDocument
{
    /// <summary>Stable opaque Event identifier. Do not assume a UUID format; some IDs are descriptive.</summary>
    [JsonPropertyName("Id")]
    public required string Id { get; init; }

    /// <summary>Numeric Event type. See the EventType schema and operation's payload catalog.</summary>
    [JsonPropertyName("Type")]
    public required EventType Type { get; init; }

    /// <summary>
    /// Stored payload, not rendered HTML. Most types use key[value] tokens; General uses free text and
    /// CustomEvent uses a title, blank line, and body with optional custom markup. Token order is not a contract.
    /// Missing or empty tokens are unavailable, not zero. Escape text before displaying it as HTML.
    /// </summary>
    [JsonPropertyName("Text")]
    public required string Text { get; init; }

    /// <summary>
    /// ISO 8601 UTC Event timestamp, not response generation time. Its meaning depends on Type:
    /// accepted results use first observed publication; biological-age improvements use the result date;
    /// final season results use season close. Older untracked publication dates remain unknown.
    /// </summary>
    [JsonPropertyName("OccurredAt")]
    public required DateTime OccurredAt { get; init; }

    /// <summary>Editorial highlight weight, not a rank or score. The feed is ordered by time, not this weight.</summary>
    [JsonPropertyName("Relevance")]
    public required double Relevance { get; init; }

    /// <summary>
    /// Always true in this public feed. Website-hidden and social-only Events are excluded.
    /// True does not imply inclusion in shared highlights: Type 13 belongs only in athlete profile highlights.
    /// </summary>
    [JsonPropertyName("VisibleOnWebsite")]
    public required bool VisibleOnWebsite { get; init; }

    /// <summary>Direct source for an Athlete media announcement.</summary>
    [JsonPropertyName("MediaUrl")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MediaUrl { get; init; }

    /// <summary>Permanent relative path to the standalone article. Present only for a public CustomEvent.</summary>
    [JsonPropertyName("ArticlePath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ArticlePath { get; init; }

    /// <summary>Optional attached artwork for a CustomEvent, omitted when no artwork is configured.</summary>
    [JsonPropertyName("Artwork")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PublicEventArtworkDocument? Artwork { get; init; }

    /// <summary>Placements and badges restored by this ruling, recorded at decision time for athlete Highlights.</summary>
    [JsonPropertyName("Restorations")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompetitionRuling.Restoration[]? Restorations { get; init; }
}

/// <summary>Attached public artwork and its destination. All three fields are present when Artwork is included.</summary>
public sealed class PublicEventArtworkDocument
{
    /// <summary>Absolute HTTPS URL of the attached image.</summary>
    [Required]
    [JsonPropertyName("ImageUrl")]
    public required string ImageUrl { get; init; }

    /// <summary>Plain-text image description for accessible rendering.</summary>
    [Required]
    [JsonPropertyName("AltText")]
    public required string AltText { get; init; }

    /// <summary>Original HTTPS destination linked by the announcement, which may be outside Longevity World Cup.</summary>
    [Required]
    [JsonPropertyName("LinkUrl")]
    public required string LinkUrl { get; init; }
}
