using System.Reflection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace LongevityWorldCup.Website.Business;

public sealed class WebsiteHealthCheck(DatabaseManager database, AthleteDataService athletes) : IHealthCheck
{
    private static readonly string? Revision = typeof(WebsiteHealthCheck).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        .Split('+') is [_, { Length: 40 } sha] && sha.All(char.IsAsciiHexDigit) ? sha : null;

    private readonly DatabaseManager _database = database;
    private readonly AthleteDataService _athletes = athletes;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            // An open SQLite connection on Linux can keep reading a removed file.
            if (!File.Exists(_database.DbPath))
                return HealthCheckResult.Unhealthy("Website database file is unavailable.");

            // A readable revision can stay frozen if a trigger is missing. Check
            // the refresh dependencies without scanning Events or changing data.
            var feedRevision = await _database.RunAsync(async sqlite =>
            {
                using var command = sqlite.CreateCommand();
                command.CommandText = """
                    SELECT Revision FROM PublicEventFeedRevision
                    WHERE Id = 1 AND EXISTS (SELECT 1 FROM Athletes)
                      AND (SELECT count(*) FROM sqlite_schema
                           WHERE type = 'trigger' AND tbl_name = 'Events' COLLATE NOCASE
                             AND name COLLATE NOCASE IN ('TR_PublicEvents_Insert', 'TR_PublicEvents_Update',
                                                         'TR_PublicEvents_Delete', 'TR_PublicEvents_Restorations')) = 4;
                    """;
                return await command.ExecuteScalarAsync(cancellationToken);
            }, cancellationToken);
            if (feedRevision is not long)
                return HealthCheckResult.Unhealthy("Required website data is missing.");

            var athleteCount = _athletes.AthleteCount;
            if (athleteCount <= 0)
                return HealthCheckResult.Unhealthy("Athlete snapshot is empty.");

            var data = new Dictionary<string, object>
            {
                ["database"] = "reachable",
                ["athleteCount"] = athleteCount
            };

            if (Revision is not null)
                data["revision"] = Revision;

            return HealthCheckResult.Healthy("Core website dependencies are available.", data);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Core website dependency check failed.", ex);
        }
    }
}
