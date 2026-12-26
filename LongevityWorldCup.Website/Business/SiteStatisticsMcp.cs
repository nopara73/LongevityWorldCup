using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class SiteStatisticsService
{
    // Separate from browser sessions. No arguments, results, request identifiers or raw client labels.
    private readonly record struct McpKey(DateOnly Day, string Tool, string Client);
    private readonly Lock _mcpLock = new();
    private Dictionary<McpKey, long> _mcpCalls = [];

    private bool HasMcpCalls { get { lock (_mcpLock) return _mcpCalls.Count > 0; } }

    // Called only with the canonical tool name after the handler has produced a successful result.
    internal void CountMcpCall(string tool, string? userAgent)
    {
        var key = new McpKey(DateOnly.FromDateTime(DateTime.UtcNow), tool, McpClient(userAgent));
        lock (_mcpLock) _mcpCalls[key] = _mcpCalls.GetValueOrDefault(key) + 1;
    }

    private static readonly string[] ScannerLabels =
    [
        "crawler", "scanner", "spider", "directory", "proofbench", "glama", "mcp.tc", "mcpbundles",
        "plugmcp", "hostedmcp", "mcppedia", "mcpharbor", "allmcps", "bursia-verificador", "mcp-inspector"
    ];

    private static string McpClient(string? agent)
    {
        if (string.IsNullOrEmpty(agent)) return "other";
        if (agent.StartsWith("LWC-", StringComparison.OrdinalIgnoreCase)
            || agent.StartsWith("LongevityWorldCup/", StringComparison.OrdinalIgnoreCase)) return "check";
        if (agent.Contains("codex", StringComparison.OrdinalIgnoreCase)) return "codex";
        if (ScannerLabels.Any(label => agent.Contains(label, StringComparison.OrdinalIgnoreCase))) return "scanner";
        return "other";
    }

    // The statistics flush gate serializes writers. Calls arriving during I/O go into a new batch.
    private async Task FlushMcpCallsAsync(CancellationToken ct)
    {
        Dictionary<McpKey, long> batch;
        lock (_mcpLock)
        {
            if (_mcpCalls.Count == 0) return;
            batch = _mcpCalls;
            _mcpCalls = [];
        }
        try
        {
            await _database.RunAsync(sqlite =>
            {
                using var tx = sqlite.BeginTransaction();
                using var cmd = sqlite.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO McpToolUsage (DayUtc, Tool, Client, Calls) VALUES (@day, @tool, @client, @calls)
                    ON CONFLICT(DayUtc, Tool, Client) DO UPDATE SET Calls = Calls + excluded.Calls;
                    """;
                foreach (var (key, calls) in batch)
                {
                    cmd.Parameters.Clear();
                    Add(cmd, "@day", key.Day.ToString("O", CultureInfo.InvariantCulture));
                    Add(cmd, "@tool", key.Tool);
                    Add(cmd, "@client", key.Client);
                    Add(cmd, "@calls", calls);
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
                return Task.CompletedTask;
            }, ct).ConfigureAwait(false);
        }
        catch
        {
            lock (_mcpLock)
                foreach (var (key, calls) in batch) _mcpCalls[key] = _mcpCalls.GetValueOrDefault(key) + calls;
            throw;
        }
    }

    private static McpUsageReport ReadMcpUsage(SqliteConnection sqlite, DateTimeOffset from, DateTimeOffset to)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = "SELECT EnabledAtUtc FROM SiteStatisticFeatures WHERE Name = 'mcp-tools-v1';";
        var since = Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture)!;
        // Only UTC dates are stored. Include the entire first date touched by the rolling window.
        var firstDay = from.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        cmd.CommandText = """
            SELECT DayUtc, Tool, Client, Calls FROM McpToolUsage
            WHERE DayUtc BETWEEN @first AND @last;
            """;
        Add(cmd, "@first", firstDay);
        Add(cmd, "@last", to.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        using var reader = cmd.ExecuteReader();
        var rows = new List<(string Day, string Tool, string Client, long Calls)>();
        while (reader.Read()) rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3)));

        static McpCounts Counts(string label, IEnumerable<(string Day, string Tool, string Client, long Calls)> group)
        {
            var counts = group.ToLookup(r => r.Client, r => r.Calls);
            return new(label, counts["other"].Sum(), counts["codex"].Sum(), counts["scanner"].Sum(), counts["check"].Sum());
        }
        return new(since, Counts("Total", rows),
            rows.GroupBy(r => r.Tool).Select(g => Counts(g.Key, g)).OrderByDescending(r => r.Other + r.Codex).ThenBy(r => r.Label).ToArray(),
            rows.GroupBy(r => r.Day).Select(g => Counts(g.Key, g)).OrderByDescending(r => r.Label).ToArray());
    }
}

public sealed record McpCounts(string Label, long Other, long Codex, long Scanners, long Checks);
public sealed record McpUsageReport(string TrackingSinceUtc, McpCounts Totals,
    IReadOnlyList<McpCounts> ByTool, IReadOnlyList<McpCounts> ByDay);
