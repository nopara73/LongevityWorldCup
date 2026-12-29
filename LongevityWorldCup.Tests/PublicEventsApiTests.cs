using System.Globalization;
using System.Net;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class PublicEventsApiTests
{
    [Fact]
    public async Task FeedRevalidatesWithoutABodyUntilPublishedEventsChange()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        factory.Services.GetRequiredService<AthleteDataService>().Dispose();
        var events = factory.Services.GetRequiredService<EventDataService>();
        using var first = await client.GetAsync("/api/events");
        first.EnsureSuccessStatusCode();
        var tag = Assert.IsType<System.Net.Http.Headers.EntityTagHeaderValue>(first.Headers.ETag);
        Assert.True(first.Headers.CacheControl?.NoCache);

        using var unchanged = await Revalidate();
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(tag, unchanged.Headers.ETag);
        Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync());

        events.CreateCustomEvent("Social only", "No public change", visibleOnWebsite: false);
        using var hidden = await Revalidate();
        Assert.Equal(HttpStatusCode.NotModified, hidden.StatusCode);
        Assert.Equal(tag, hidden.Headers.ETag);
        Assert.Empty(await hidden.Content.ReadAsByteArrayAsync());

        var id = events.CreateCustomEvent("New result", "Visible feed change");
        using var changed = await Revalidate();
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(tag, changed.Headers.ETag);
        using var document = JsonDocument.Parse(await changed.Content.ReadAsStringAsync());
        Assert.Contains(document.RootElement.EnumerateArray(), item => item.GetProperty("Id").GetString() == id);

        async Task<HttpResponseMessage> Revalidate()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/events");
            request.Headers.IfNoneMatch.Add(tag);
            return await client.SendAsync(request);
        }
    }

    [Fact]
    public void FeedRefreshIgnoresDeliveryWritesAndSeesCommittedContentChangesFromAnotherConnection()
    {
        using var factory = new TestWebApplicationFactory();
        factory.Services.GetRequiredService<AthleteDataService>().Dispose();
        var events = factory.Services.GetRequiredService<EventDataService>();
        var database = factory.Services.GetRequiredService<DatabaseManager>();
        using var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database.DbPath, Pooling = false }.ToString());
        writer.Open();
        using var command = writer.CreateCommand();
        command.CommandText = """
            INSERT INTO Events (Id, Type, Text, OccurredAt) VALUES ('cache-check', 0, 'First', '2026-01-01T00:00:00.0000000Z');
            """;
        command.ExecuteNonQuery();
        events.RefreshPublicEvents();
        var published = events.Events;
        Assert.Contains(published, item => item!["Text"]!.GetValue<string>() == "First");

        command.CommandText = """
            UPDATE Events SET XProcessed = 1 WHERE Id = 'cache-check';
            BEGIN;
            UPDATE Events SET Text = 'Rolled back' WHERE Id = 'cache-check';
            ROLLBACK;
            """;
        command.ExecuteNonQuery();
        events.RefreshPublicEvents();
        Assert.Same(published, events.Events);

        command.CommandText = "UPDATE Events SET Text = 'Corrected' WHERE Id = 'cache-check';";
        command.ExecuteNonQuery();
        events.RefreshPublicEvents();
        Assert.Contains(events.Events, item => item!["Text"]!.GetValue<string>() == "Corrected");
        command.CommandText = "DELETE FROM Events WHERE Id = 'cache-check';";
        command.ExecuteNonQuery();
        events.RefreshPublicEvents();
        Assert.DoesNotContain(events.Events, item => item!["Id"]!.GetValue<string>() == "cache-check");
    }

    [Theory]
    [InlineData("https://longevityworldcup.com/rejuvenation-olympics", "rejuvenation-olympics.png")]
    [InlineData("https://nopara73.medium.com/crossfit-vs-hyrox-4d151061c611", "crossfit-vs-hyrox.png")]
    public async Task Feed_ArtworkIncludesAccessibleImageAndOriginalDestinationOnlyWhenConfigured(string url, string image)
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var events = factory.Services.GetRequiredService<EventDataService>();
        var attachedId = events.CreateCustomEvent("Artwork contract", $"[Read the story]({url})");
        var ordinaryId = events.CreateCustomEvent("Ordinary announcement", "No attached artwork.");
        using var document = JsonDocument.Parse(await client.GetStringAsync("/api/events"));
        var records = document.RootElement.EnumerateArray().ToArray();
        var attached = records.Single(e => e.GetProperty("Id").GetString() == attachedId);
        var artwork = attached.GetProperty("Artwork");
        Assert.Equal(["AltText", "ImageUrl", "LinkUrl"], artwork.EnumerateObject().Select(p => p.Name).Order());
        var bytes = await client.GetByteArrayAsync($"/assets/social/{image}");
        var version = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))[..16];
        var imageUrl = $"https://longevityworldcup.com/assets/social/{image}?v={version}";
        Assert.Equal(imageUrl, artwork.GetProperty("ImageUrl").GetString());
        foreach (var feed in new[] { "/feeds/events.rss", "/feeds/events.atom" })
            Assert.Contains(imageUrl, await client.GetStringAsync(feed));
        Assert.Equal(url, artwork.GetProperty("LinkUrl").GetString());
        Assert.False(string.IsNullOrWhiteSpace(artwork.GetProperty("AltText").GetString()));
        Assert.False(records.Single(e => e.GetProperty("Id").GetString() == ordinaryId).TryGetProperty("Artwork", out _));
    }

    [Fact]
    public async Task Feed_ReturnsCompleteVisibleHistoryWithDocumentedWireContract()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        // This endpoint contract owns its event history. Drain the athlete
        // watcher before seeding it so a queued startup rescan cannot publish
        // unrelated milestones while the feed is being asserted.
        factory.Services.GetRequiredService<AthleteDataService>().Dispose();
        var database = factory.Services.GetRequiredService<DatabaseManager>();
        var events = factory.Services.GetRequiredService<EventDataService>();
        database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            // Keep startup history while isolating this test's public feed.
            command.CommandText = "UPDATE Events SET VisibleOnWebsite = 0;";
            command.ExecuteNonQuery();
        });
        events.ReloadIntoCache();
        Assert.Equal("[]", await client.GetStringAsync("/api/events"));

        var types = Enum.GetValues<EventType>();
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        // More than common default page sizes, with every Event type, a fractional weight,
        // non-UUID IDs, and hidden counterparts. Each test host owns an isolated database.
        var count = types.Length * 10;
        database.Run(sqlite =>
        {
            using var transaction = sqlite.BeginTransaction();
            using var command = sqlite.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance, VisibleOnWebsite,
                    SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed, XSkipReason)
                VALUES (@id, @type, @text, @occurred, @relevance, @visible, 1, 1, 1, 1, 'private-dispatch-detail');
                """;
            for (var i = 0; i < count; i++)
            {
                command.Parameters.Clear();
                command.Parameters.AddWithValue("@id", $"public-event:{i}");
                command.Parameters.AddWithValue("@type", (int)types[i % types.Length]);
                command.Parameters.AddWithValue("@text", $"Payload {i}\nwith [bold](markup), \"quotes\" and é.");
                command.Parameters.AddWithValue("@occurred", start.AddMinutes(i).ToString("o", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@relevance", 1.25);
                command.Parameters.AddWithValue("@visible", 1);
                command.ExecuteNonQuery();
                command.Parameters["@id"].Value = $"hidden-event:{i}";
                command.Parameters["@visible"].Value = 0;
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        });
        events.ReloadIntoCache();

        using var response = await client.GetAsync("/api/events");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var records = document.RootElement.EnumerateArray().ToArray();
        Assert.Equal(count, records.Length);
        Assert.Equal(types.Select(t => (int)t).Order(), records.Select(e => e.GetProperty("Type").GetInt32()).Distinct().Order());

        string[] fields = ["Id", "Type", "Text", "OccurredAt", "Relevance", "VisibleOnWebsite"];
        for (var index = 0; index < count; index++)
        {
            var expected = count - 1 - index;
            var record = records[index];
            var expectedFields = types[expected % types.Length] == EventType.CustomEvent ? fields.Append("ArticlePath") : fields;
            Assert.Equal(expectedFields.Order(), record.EnumerateObject().Select(p => p.Name).Order());
            Assert.Equal($"public-event:{expected}", record.GetProperty("Id").GetString());
            Assert.Equal((int)types[expected % types.Length], record.GetProperty("Type").GetInt32());
            Assert.Equal($"Payload {expected}\nwith [bold](markup), \"quotes\" and é.", record.GetProperty("Text").GetString());
            Assert.Equal(start.AddMinutes(expected), record.GetProperty("OccurredAt").GetDateTime());
            Assert.Equal(DateTimeKind.Utc, record.GetProperty("OccurredAt").GetDateTime().Kind);
            Assert.Equal(1.25, record.GetProperty("Relevance").GetDouble());
            Assert.True(record.GetProperty("VisibleOnWebsite").GetBoolean());
        }

        using var swagger = JsonDocument.Parse(await client.GetStringAsync("/swagger/v1/swagger.json"));
        var documentedFields = swagger.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("PublicEventApiDocument").GetProperty("properties").EnumerateObject().Select(p => p.Name);
        Assert.Equal(fields.Append("Artwork").Append("Restorations").Append("ArticlePath").Append("MediaUrl").Order(), documentedFields.Order());
    }
}
