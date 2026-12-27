using System.Net;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class AthletesDataCacheTests(TestWebApplicationFactory sharedFactory)
{
    [Theory]
    [InlineData("/api/data/athletes")]
    [InlineData("/api/data/archived-athletes")]
    public async Task AthletesEndpoint_ReturnsETagAndHonorsConditionalGet(string path)
    {
        using var client = sharedFactory.CreateClient();

        using var firstResponse = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.NotNull(firstResponse.Headers.ETag);
        Assert.True(firstResponse.Headers.ETag!.IsWeak);
        Assert.True(firstResponse.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromSeconds(60), firstResponse.Headers.CacheControl?.MaxAge);
        Assert.True(firstResponse.Headers.CacheControl?.MustRevalidate);

        var firstBody = await firstResponse.Content.ReadAsByteArrayAsync();
        Assert.Equal("application/json", firstResponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal(PublicGetCacheHeaders.BuildWeakContentETag(firstBody), firstResponse.Headers.ETag.ToString());
        Assert.IsType<JsonArray>(JsonNode.Parse(firstBody));

        using var conditionalRequest = new HttpRequestMessage(HttpMethod.Get, path);
        conditionalRequest.Headers.IfNoneMatch.Add(firstResponse.Headers.ETag);

        using var secondResponse = await client.SendAsync(conditionalRequest);

        Assert.Equal(HttpStatusCode.NotModified, secondResponse.StatusCode);
        Assert.NotNull(secondResponse.Headers.ETag);
        Assert.Equal(firstResponse.Headers.ETag.Tag, secondResponse.Headers.ETag!.Tag);
        Assert.Equal(firstResponse.Headers.ETag.IsWeak, secondResponse.Headers.ETag.IsWeak);
        Assert.Equal("", await secondResponse.Content.ReadAsStringAsync());
    }
}

public sealed class AthletePublicationTests
{
    [Fact]
    public async Task ConcurrentReadersShareTheFieldUntilTheUtcDateOrRosterChanges()
    {
        using var factory = new TestWebApplicationFactory();
        var source = factory.Services.GetRequiredService<IAthleteSnapshotProvider>();
        var day = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        var reads = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(hour => Task.Run(() => source.GetPublicLeaderboard(day.AddHours(hour)))));
        Assert.All(reads, field => Assert.Same(reads[0], field));

        var first = reads[0].Athletes.First(a => a.Stats.ChronoAge.HasValue);
        var tomorrow = source.GetPublicLeaderboard(day.AddDays(1));
        var next = tomorrow.Athletes.Single(a => a.Row.Slug == first.Row.Slug);
        Assert.True(next.Stats.ChronoAge > first.Stats.ChronoAge);
        var images = factory.Services.GetRequiredService<AthleteOgImageService>();
        Assert.True(images.TryGetCurrentPayload(tomorrow, next.Row.Slug, null, out var originalCard));

        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        athletes.UpdateAthletesJsonInPlace(row =>
        {
            if (row["AthleteSlug"]?.GetValue<string>() == first.Row.Slug) row["DisplayName"] = "Updated name";
        });
        var revised = source.GetPublicLeaderboard(day.AddDays(1));
        Assert.Equal("Updated name", revised.Athletes.Single(a => a.Row.Slug == first.Row.Slug).Row.DisplayName);
        Assert.NotEqual("Updated name", next.Source["DisplayName"]?.GetValue<string>());
        Assert.True(images.TryGetCurrentPayload(revised, next.Row.Slug, null, out var updatedCard));
        Assert.Equal("Updated name", updatedCard.Name);
        Assert.NotEqual(originalCard.Signature, updatedCard.Signature);
        Assert.True(images.TryGetCurrentPayload(tomorrow, next.Row.Slug, null, out var earlierCard));
        Assert.Equal(originalCard, earlierCard);
    }

    [Fact]
    public async Task MonthlyPlacementsRefreshTheApiAndStandingsWithoutChangingEarlierReads()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var standings = factory.Services.GetRequiredService<PublicStandingsService>();
        var previous = standings.Get();
        Assert.All(previous.Rows, row => Assert.Null(row.LastMonthRank));
        using var initial = await client.GetAsync("/api/data/athletes");
        var original = await initial.Content.ReadAsByteArrayAsync();

        await athletes.RecordPlacementsAsync(PlacementPeriod.Monthly, CancellationToken.None);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/data/athletes");
        request.Headers.IfNoneMatch.Add(initial.Headers.ETag!);
        using var updated = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotEqual(initial.Headers.ETag, updated.Headers.ETag);
        var rows = JsonNode.Parse(await updated.Content.ReadAsByteArrayAsync())!.AsArray();
        Assert.All(rows.OfType<JsonObject>(), row =>
            Assert.Equal(row["CurrentPlacement"]?.GetValue<int>(), row["Placements"]![(int)PlacementPeriod.Monthly]?.GetValue<int>()));

        var current = standings.Get();
        Assert.All(current.Rows, row => Assert.Equal(row.Rank, row.LastMonthRank));
        Assert.All(previous.Rows, row => Assert.Null(row.LastMonthRank));
        Assert.Equal(PublicGetCacheHeaders.BuildWeakContentETag(original), initial.Headers.ETag!.ToString());
    }
}
