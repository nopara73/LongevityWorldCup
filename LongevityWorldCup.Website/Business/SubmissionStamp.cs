namespace LongevityWorldCup.Website.Business;

// Stored only in the private ZIP entry comment, never in the public athlete record.
internal sealed record SubmissionStamp(DateTimeOffset SubmittedAtUtc, string SubmissionId);
