using LongevityWorldCup.Website;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text.Json;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class LongevitymaxxingChallengePageTests(TestWebApplicationFactory sharedFactory)
{
    [Fact]
    public async Task RetiredCallEmailOptOutEndpoint_IsAbsent()
    {
        using var client = sharedFactory.CreateClient();
        using var body = new StringContent("{\"token\":\"retired-link\"}", System.Text.Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/api/longevitymaxxing/stop-community-call-emails", body);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AdviceWithdrawalEndpoint_IsAbsent()
    {
        using var client = sharedFactory.CreateClient();
        using var body = new StringContent("{\"accessToken\":\"old-client\",\"adviceId\":\"request\",\"version\":1}", System.Text.Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/api/longevitymaxxing/advice/withdraw", body);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpcomingChallenge_AllowsSignupWithoutPromotingItOnTheHomepage()
    {
        var config = new Config
        {
            LongevitymaxxingChallenge = new LongevitymaxxingChallengeConfig
            {
                StartDate = "2099-06-08",
                SignupClosesAtUtc = "2000-06-08T00:00:00Z"
            }
        };
        using var factory = new TestWebApplicationFactory(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<Config>();
                services.AddSingleton(config);
            }));
        using var client = factory.CreateClient();

        using var response = JsonDocument.Parse(await client.GetStringAsync("/api/longevitymaxxing/state"));
        var state = response.RootElement;
        Assert.Equal("2099-06-08", state.GetProperty("startDate").GetString());
        Assert.Equal("signup", state.GetProperty("phase").GetString());
        Assert.True(state.GetProperty("signupOpen").GetBoolean());
        Assert.False(state.TryGetProperty("videoCallUrl", out _));
        Assert.False(state.TryGetProperty("calls", out _));
        Assert.False(state.TryGetProperty("callSelectionClosesAtUtc", out _));

        var html = await client.GetStringAsync("/");
        Assert.DoesNotContain("id=\"longevitymaxxingPromo\"", html);
        Assert.DoesNotContain("href=\"/longevitymaxxing\"", html);
        Assert.DoesNotContain("/api/longevitymaxxing/state", html);
    }
}
