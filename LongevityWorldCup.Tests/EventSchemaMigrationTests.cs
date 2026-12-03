using LongevityWorldCup.Website.Business;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class EventSchemaMigrationTests
{
    [Fact]
    public void InterruptedUpgradeRetriesHistoricalDeliveryBaselineAndPreservesExistingQueues()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE Events (
                Id TEXT PRIMARY KEY, Type INTEGER NOT NULL, Text TEXT NOT NULL, OccurredAt TEXT NOT NULL,
                Relevance REAL NOT NULL DEFAULT 5, XProcessed INTEGER NOT NULL DEFAULT 0
            );
            INSERT INTO Events (Id, Type, Text, OccurredAt) VALUES ('historic', 0, 'Earlier', '2024-01-01');
            CREATE TRIGGER interrupt_baseline BEFORE UPDATE ON Events BEGIN
                SELECT RAISE(ABORT, 'write interrupted');
            END;
            """;
        command.ExecuteNonQuery();
        Assert.Throws<SqliteException>(() => EventDataService.InitializeEventSchema(connection));
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Events') WHERE name = 'SlackProcessed';";
        Assert.Equal(0L, command.ExecuteScalar());

        command.CommandText = "DROP TRIGGER interrupt_baseline;";
        command.ExecuteNonQuery();
        EventDataService.InitializeEventSchema(connection);
        command.CommandText = "INSERT INTO Events (Id, Type, Text, OccurredAt) VALUES ('new', 0, 'Later', '2026-01-01');";
        command.ExecuteNonQuery();
        EventDataService.InitializeEventSchema(connection);

        command.CommandText = "SELECT Id, SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed, VisibleOnWebsite FROM Events ORDER BY Id;";
        using var reader = command.ExecuteReader();
        var rows = new List<(string, int, int, int, int, int)>();
        while (reader.Read())
            rows.Add((reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5)));
        Assert.Equal([("historic", 1, 0, 1, 1, 1), ("new", 0, 0, 0, 0, 1)], rows);
    }
}
