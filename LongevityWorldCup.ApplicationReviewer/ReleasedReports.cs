using LongevityWorldCup.Website.Business;
using Newtonsoft.Json.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace LongevityWorldCup.ApplicationReviewer;

internal sealed class PendingReport(string zip, SubmissionStamp stamp, JObject athlete) : IComparable<PendingReport>
{
    public string Zip => zip;
    public SubmissionStamp Stamp => stamp;
    public JObject Athlete { get; } = athlete;
    public IReadOnlySet<string> Dates { get; } = DrawDates(athlete);
    public string CorrectionPath => Path.Combine(Path.GetDirectoryName(zip)!, "before-correction.txt");

    public static IReadOnlySet<string> DrawDates(JObject athlete) =>
        (athlete["Biomarkers"] as JArray)?.OfType<JObject>()
            .Select(panel => panel.Value<string>("Date")).OfType<string>().ToHashSet(StringComparer.Ordinal) ?? [];

    // Read proof bytes only to resolve a tie or when the ZIP is about to be deleted.
    private string? _digest;
    public string Digest
    {
        get
        {
            if (_digest is not null) return _digest;
            using var file = File.OpenRead(zip);
            return _digest = Convert.ToHexString(SHA256.HashData(file));
        }
    }

    public int CompareTo(PendingReport? other) =>
        other is null ? 1 : CompareTo(other.Stamp, () => other.Digest);

    public int CompareTo(SubmissionStamp other, Func<string> digest)
    {
        var time = stamp.SubmittedAtUtc.CompareTo(other.SubmittedAtUtc);
        if (time != 0) return time;
        var id = string.CompareOrdinal(stamp.SubmissionId, other.SubmissionId);
        return id != 0 ? id : string.CompareOrdinal(Digest, digest());
    }
}

// Only the reviewer needs this order. Keep it beside the private queue, without
// adding receipt IDs to the public history or duplicating measurements and proofs.
internal sealed class ReleasedReports(string path, IReadOnlyList<PendingReport> waiting)
{
    private sealed record Release(int Index, int Count, string Fingerprint, SubmissionStamp Stamp, string Digest);
    private List<Release>? _reports;
    private List<Release> Reports => _reports ??= File.Exists(path)
        ? JsonSerializer.Deserialize<List<Release>>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Missing release order.")
        : [];

    private static string Fingerprint(JToken data) => Convert.ToHexString(SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(data.ToString(Newtonsoft.Json.Formatting.None))));

    // Keep the original correction after the held report across review sessions.
    // Its index may shift as other reports are inserted before it.
    private int FindCorrection(string file, JArray history, int correctionCount)
    {
        if (!File.Exists(file))
        {
            var index = history.Count - correctionCount;
            if (index < 0) throw new InvalidDataException("Missing correction.");
            File.WriteAllLines(file, [index.ToString(), Fingerprint(history[index])]);
            return index;
        }

        var saved = File.ReadAllLines(file);
        if (saved.Length == 2 && int.TryParse(saved[0], out var start) && start >= 0)
        {
            for (var i = start; i < history.Count; i++)
                if (Fingerprint(history[i]) == saved[1] && !Reports.Any(r => i >= r.Index && i < r.Index + r.Count))
                    return i;
        }
        throw new InvalidDataException("Cannot locate the original correction.");
    }

    public int InsertionIndex(PendingReport report, JArray history, int correctionCount)
    {
        // A delayed ZIP can predate a correction already seen by a newer report
        // that is still waiting. Both must go before that correction.
        var correction = FindCorrection(report.CorrectionPath, history, correctionCount);
        for (var i = waiting.Count - 1; i >= 0 && waiting[i] != report; i--)
        {
            var newer = waiting[i];
            if (report.Dates.Overlaps(newer.Dates) && File.Exists(newer.CorrectionPath))
                correction = Math.Min(correction, FindCorrection(newer.CorrectionPath, history, correctionCount));
        }

        // A newer report may already have been approved in this or a previous session.
        foreach (var item in Reports)
        {
            if (item.Index >= correction) break;
            if (report.CompareTo(item.Stamp, () => item.Digest) >= 0) continue;
            var panels = new JArray(history.Skip(item.Index).Take(item.Count));
            if (item.Index < 0 || item.Count <= 0 || Fingerprint(panels) != item.Fingerprint)
                throw new InvalidDataException("Cannot locate the newer submission.");
            if (panels.Any(p => p.Value<string>("Date") is { } date && report.Dates.Contains(date)))
                return item.Index;
        }
        return correction;
    }

    public void Stage(PendingReport report, JArray history, int index, int count)
    {
        var fingerprint = Fingerprint(new JArray(history.Skip(index).Take(count)));
        var next = Reports.Select(item => item.Index < index ? item : item with { Index = item.Index + count })
            .Append(new Release(index, count, fingerprint, report.Stamp, report.Digest))
            .OrderBy(item => item.Index).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(next));
        _reports = next;
    }

    public void Commit() => File.Move(path + ".tmp", path, overwrite: true);
}
