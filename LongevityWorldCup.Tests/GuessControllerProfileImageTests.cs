using System.Net;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class GuessControllerProfileImageTests(TestWebApplicationFactory sharedFactory)
    : IClassFixture<TestWebApplicationFactory>
{
    private const string AthleteSlug = "ron_lugbill";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-sha256-hash")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    public async Task AthleteAgeGuess_WithMissingOrMalformedProfileImageId_ReturnsBadRequestWithoutActualAge(
        string? profileImageId)
    {
        var factory = sharedFactory;
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var actualAge = athletes.GetActualAge(AthleteSlug);
        var before = athletes.GetCrowdStats(AthleteSlug);
        using var client = CreateClient(factory);

        var profileImageQuery = profileImageId is null ? string.Empty : $"&profileImageId={profileImageId}";
        using var response = await client.PostAsync(
            $"/api/Guess/athlete-age?athleteName={AthleteSlug}&ageGuess={actualAge}{profileImageQuery}",
            new StringContent(""));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, athletes.GetCrowdStats(AthleteSlug));
        Assert.DoesNotContain("actualAge", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AthleteAgeGuess_WithUnknownAthlete_ReturnsNotFoundWithoutActualAge()
    {
        var factory = sharedFactory;
        using var client = CreateClient(factory);

        using var response = await client.PostAsync(
            "/api/Guess/athlete-age?athleteName=not_an_athlete&ageGuess=40&profileImageId=" + new string('a', 64),
            new StringContent(""));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("actualAge", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AthleteAgeGuess_WithStaleProfileImageId_ReturnsConflictWithoutRecordingGuess()
    {
        var factory = sharedFactory;
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var currentImageId));
        Assert.Equal(64, currentImageId.Length);

        var staleImageId = (currentImageId[0] == '0' ? '1' : '0') + currentImageId[1..];
        var actualAge = athletes.GetActualAge(AthleteSlug);
        var before = athletes.GetCrowdStats(AthleteSlug);
        using var client = CreateClient(factory);

        using var response = await client.PostAsync(
            $"/api/Guess/athlete-age?athleteName={AthleteSlug}&ageGuess={actualAge}&profileImageId={staleImageId}",
            new StringContent(""));
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("profile_image_changed", json.RootElement.GetProperty("code").GetString());
        Assert.Equal(before, athletes.GetCrowdStats(AthleteSlug));
        Assert.DoesNotContain("actualAge", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OnionRoundsRevealTheAgeWithoutCreatingABallotOrATransferableTicket()
    {
        var athletes = sharedFactory.Services.GetRequiredService<AthleteDataService>();
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var image));
        var before = athletes.GetCrowdStats(AthleteSlug);
        var actual = athletes.GetActualAge(AthleteSlug);
        using var client = CreateClient(sharedFactory);
        client.DefaultRequestHeaders.Remove("X-Forwarded-For");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.34, 127.0.0.1");
        client.DefaultRequestHeaders.Add("CF-Connecting-IP", "192.0.2.34");
        var query = $"athleteName={AthleteSlug}&profileImageId={image}";
        using var issue = await client.PostAsync($"/api/Guess/ticket?{query}", null);
        using var ticket = JsonDocument.Parse(await issue.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Add("X-Guess-Ticket", ticket.RootElement.GetProperty("ticket").GetString());
        foreach (var address in new[] { "127.0.0.1", "203.0.113.117" })
        {
            client.DefaultRequestHeaders.Remove("X-Forwarded-For");
            client.DefaultRequestHeaders.Add("X-Forwarded-For", address);
            using var result = await client.PostAsync($"/api/Guess/athlete-age?{query}&ageGuess={actual}", null);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            using var json = JsonDocument.Parse(await result.Content.ReadAsStringAsync());
            Assert.False(json.RootElement.GetProperty("guessAccepted").GetBoolean());
            Assert.Equal(actual, json.RootElement.GetProperty("actualAge").GetInt32());
            Assert.Equal(before, athletes.GetCrowdStats(AthleteSlug));
        }
    }

    [Fact]
    public async Task AthleteAgeGuess_WithUppercaseCurrentProfileImageId_IsAcceptedAndNormalized()
    {
        var factory = sharedFactory;
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var currentImageId));

        var actualAge = athletes.GetActualAge(AthleteSlug);
        var before = athletes.GetCrowdStats(AthleteSlug);
        using var client = CreateClient(factory);

        var query = $"athleteName={AthleteSlug}&profileImageId={currentImageId.ToUpperInvariant()}";
        var url = $"/api/Guess/athlete-age?{query}&ageGuess={actualAge}";
        using var direct = await client.PostAsync(url, null);
        Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
        Assert.Equal(before, athletes.GetCrowdStats(AthleteSlug));
        using var issue = await client.PostAsync($"/api/Guess/ticket?{query}", null);
        Assert.True(issue.Headers.CacheControl?.NoStore);
        using var ticket = JsonDocument.Parse(await issue.Content.ReadAsStringAsync());
        var token = ticket.RootElement.GetProperty("ticket").GetString();
        using var other = CreateClient(factory);
        other.DefaultRequestHeaders.Add("X-Guess-Ticket", token);
        using var copied = await other.PostAsync(url, null);
        Assert.Equal(before, athletes.GetCrowdStats(AthleteSlug));
        using var invalid = new HttpRequestMessage(HttpMethod.Post, url);
        invalid.Headers.Add("X-Guess-Ticket", "not-a-ticket");
        using var tampered = await client.SendAsync(invalid);
        Assert.Equal(HttpStatusCode.OK, tampered.StatusCode);
        Assert.Equal(before, athletes.GetCrowdStats(AthleteSlug));
        client.DefaultRequestHeaders.Add("X-Guess-Ticket", token);
        using var exit = new HttpRequestMessage(HttpMethod.Post, url);
        exit.Headers.Add("CF-IPCountry", "T1");
        using var preview = await client.SendAsync(exit);
        using var reveal = JsonDocument.Parse(await preview.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(actualAge, reveal.RootElement.GetProperty("actualAge").GetInt32());
        Assert.False(reveal.RootElement.GetProperty("guessAccepted").GetBoolean());
        Assert.Equal(before, athletes.GetCrowdStats(AthleteSlug));
        using var response = await client.PostAsync(url, null);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(json.RootElement.GetProperty("guessAccepted").GetBoolean());
        Assert.Equal(before.Count == 0 ? (double?)null : before.Median,
            json.RootElement.GetProperty("previousCrowdAge").Deserialize<double?>());
        Assert.Equal(actualAge, json.RootElement.GetProperty("actualAge").GetInt32());
        Assert.Equal(currentImageId, json.RootElement.GetProperty("profileImageId").GetString());
        using var duplicate = await client.PostAsync(url, null);
        using var replay = JsonDocument.Parse(await duplicate.Content.ReadAsStringAsync());
        Assert.False(replay.RootElement.GetProperty("guessAccepted").GetBoolean());
        Assert.Null(duplicate.Headers.RetryAfter);
        Assert.Equal(before.Item2 + 1, athletes.GetCrowdStats(AthleteSlug).Item2);
    }

    private static HttpClient CreateClient(TestWebApplicationFactory factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.42");
        return client;
    }
}
