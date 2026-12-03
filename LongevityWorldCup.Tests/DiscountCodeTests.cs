using LongevityWorldCup.Website.Business;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class DiscountCodeTests(TestWebApplicationFactory factory)
{
    [Fact]
    public void MightyKlausDiscountIsSeventyPercent()
    {
        Assert.Equal(70m, DiscountCodes.MightyKlausPercent);
    }

    [Theory]
    [InlineData("/play")]
    [InlineData("/bortz-age")]
    public async Task PaymentFlowDefinesMatchingMightyKlausDiscount(string path)
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync(path);

        Assert.Contains("code: 'mightyklaus'", html);
        Assert.Contains($"percent: {DiscountCodes.MightyKlausPercent}", html);
    }
}
