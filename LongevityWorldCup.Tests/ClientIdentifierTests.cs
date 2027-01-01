using System.Net;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class ClientIdentifierTests
{
    [Theory]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("::1", "127.0.0.1")]
    [InlineData("10.1.2.3", "10.1.2.3")]
    [InlineData("::ffff:198.51.100.5", "198.51.100.5")]
    [InlineData("2001:db8::17", "2001:db8::17")]
    [InlineData(null, ClientIdentifier.Unknown)]
    public void OnlyTheResolvedClientAddressDeterminesIdentity(string? remote, string expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = remote is null ? null : IPAddress.Parse(remote);
        context.Request.Headers["CF-Connecting-IP"] = "203.0.113.10";
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.11";
        Assert.Equal(expected, ClientIdentifier.From(context));
    }

    [Fact]
    public async Task OperatorBudgetFollowsTheNginxHopEvenWhenThatHopReportsLoopback()
    {
        using var factory = new TestWebApplicationFactory();
        async Task<int> EmptyRequest(int index, string address, string path = "/api/internal-tools/session")
        {
            var result = await factory.Server.SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Loopback;
                context.Request.Host = new HostString("localhost");
                context.Request.Scheme = "https";
                context.Request.Headers["X-Forwarded-For"] = $"192.0.2.{index}, {address}";
                context.Request.Headers["CF-Connecting-IP"] = $"192.0.2.{index}";
                context.Request.Method = "POST";
                context.Request.Path = path;
                context.Request.ContentType = "application/json";
            });
            if (result.Response.StatusCode == 429) Assert.NotEmpty(result.Response.Headers.RetryAfter.ToString());
            return result.Response.StatusCode;
        }

        for (int i = 1; i <= 10; i++)
            Assert.Equal(400, await EmptyRequest(i, i % 2 == 0 ? "127.0.0.1" : "::1"));
        Assert.Equal(429, await EmptyRequest(11, "127.0.0.1"));
        Assert.Equal(429, await EmptyRequest(12, "127.0.0.1", "/api/custom-events"));
        Assert.Equal(400, await EmptyRequest(13, "198.51.100.7"));
    }
}
