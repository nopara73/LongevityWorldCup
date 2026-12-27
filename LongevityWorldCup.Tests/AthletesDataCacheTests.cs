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
