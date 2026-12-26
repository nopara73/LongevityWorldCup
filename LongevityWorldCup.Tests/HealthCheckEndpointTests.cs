using System.Net;
using System.Reflection;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace LongevityWorldCup.Tests;


[Collection(HttpTestCollections.ReadOnly)]
public sealed class HealthCheckEndpointTests(TestWebApplicationFactory sharedFactory)
{
    [Fact]
    public async Task HealthEndpoint_ReturnsHealthyJson()
    {
        using var client = sharedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", document.RootElement.GetProperty("status").GetString());

        var websiteCheck = document.RootElement
            .GetProperty("checks")
            .EnumerateArray()
            .Single(check => check.GetProperty("name").GetString() == "website");
        Assert.Equal("Healthy", websiteCheck.GetProperty("status").GetString());
        var data = websiteCheck.GetProperty("data");
        Assert.Equal("reachable", data.GetProperty("database").GetString());
        Assert.True(data.GetProperty("athleteCount").GetInt32() > 0);
        var version = typeof(WebsiteHealthCheck).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        if (version?.InformationalVersion.Split('+') is [_, { Length: 40 } revision])
            Assert.Equal(revision, data.GetProperty("revision").GetString());
    }

    [Fact]
    public async Task HealthCheck_HonorsCancellation()
    {
        var services = sharedFactory.Services;
        var check = new WebsiteHealthCheck(services.GetRequiredService<DatabaseManager>(),
            services.GetRequiredService<AthleteDataService>());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            check.CheckHealthAsync(new HealthCheckContext(), new CancellationToken(canceled: true)));
    }
}

public sealed class HealthCheckFailureTests
{
    [Fact]
    public async Task HealthEndpoint_RejectsAMissingDatabaseFileAndRecoversWhenRestored()
    {
        // Windows locks the open file against renames. Production runs on Linux.
        if (OperatingSystem.IsWindows()) return;

        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var path = factory.Services.GetRequiredService<DatabaseManager>().DbPath;
        File.Move(path, path + ".moved");
        try
        {
            using var missing = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, missing.StatusCode);
        }
        finally
        {
            File.Move(path + ".moved", path);
        }

        using var restored = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
    }

    [Theory]
    [InlineData("DELETE FROM PublicEventFeedRevision")]
    [InlineData("UPDATE PublicEventFeedRevision SET Revision = 'invalid'")]
    [InlineData("DROP TABLE PublicEventFeedRevision")]
    [InlineData("DROP TRIGGER TR_PublicEvents_Update")]
    [InlineData("DROP TABLE Events")]
    [InlineData("DELETE FROM Athletes")]
    public async Task HealthEndpoint_RejectsMissingDatabaseStateEvenWithACachedRoster(string sql)
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var initial = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);

        factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        });

        using var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("PublicEventFeedRevision", body);
        Assert.DoesNotContain(factory.WorkingDirectory, body);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("Unhealthy", document.RootElement.GetProperty("status").GetString());
        var website = document.RootElement.GetProperty("checks").EnumerateArray()
            .Single(check => check.GetProperty("name").GetString() == "website");
        Assert.Equal("Unhealthy", website.GetProperty("status").GetString());
    }
}
