using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    // The API body and its validator always come from the same publication.
    // Keep this encoding confined to application/json, matching the MVC formatter.
    internal sealed class AthleteJson
    {
        private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        internal AthleteJson(JsonArray athletes)
        {
            Content = JsonSerializer.SerializeToUtf8Bytes(athletes, Options);
            ETag = PublicGetCacheHeaders.BuildWeakContentETag(Content);
        }

        internal byte[] Content { get; }
        internal string ETag { get; }
    }

    private AthleteJson? _activeJson;
    private AthleteJson? _archivedJson;

    (string ETag, JsonArray? Rows) IAthleteSnapshotProvider.GetAthletesIfChanged(string? knownETag)
    {
        // Read the validator and its source together. A concurrent update must
        // never publish fresh standings under the previous validator.
        lock (_athletesJsonLock)
        {
            var tag = GetAthletesJson().ETag;
            return (tag, tag == knownETag ? null : GetAthletesSnapshot());
        }
    }

    internal AthleteJson GetAthletesJson(bool archived = false)
    {
        lock (_athletesJsonLock)
        {
            if (archived) return _archivedJson ??= new(_archivedProfiles);
            return _activeJson ??= new(_athletes);
        }
    }

    // All mutations, including thumbnail repairs and placement updates that do
    // not raise AthletesChanged, must retire cached bodies before releasing the lock.
    private void ChangeRoster(Action change)
    {
        lock (_athletesJsonLock)
        {
            try
            {
                change();
            }
            finally
            {
                _activeJson = null;
                _archivedJson = null;
            }
        }
    }

    private void ReplaceRoster((JsonArray Active, JsonArray Archived) roster) =>
        ChangeRoster(() => (_athletes, _archivedProfiles) = roster);
}
