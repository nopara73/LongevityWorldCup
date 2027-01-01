using System.Globalization;

namespace LongevityWorldCup.Website.Tools;

internal static class DonationReceivedPost
{
    internal static bool TryGetAmountSatoshis(string rawText, out long amountSatoshis)
    {
        amountSatoshis = 0;
        return !string.IsNullOrWhiteSpace(rawText) &&
               EventHelpers.TryExtractTx(rawText, out var txId) &&
               !string.IsNullOrWhiteSpace(txId) &&
               EventHelpers.TryExtractSats(rawText, out amountSatoshis) &&
               amountSatoshis > 0;
    }

    internal static string? BuildText(string rawText, string? eventId = null, bool forX = false)
    {
        if (!TryGetAmountSatoshis(rawText, out var amountSatoshis))
            return null;

        var amountBtc = (amountSatoshis / 100_000_000m).ToString("0.########", CultureInfo.InvariantCulture);
        var contributeUrl = DonationReminderPost.Url;
        if (!string.IsNullOrWhiteSpace(eventId))
        {
            // Keep the contribute destination while making separate same-amount donations
            // distinct to social APIs that reject identical posts.
            var uri = new UriBuilder(contributeUrl)
            {
                Query = $"utm_content=donation-{Uri.EscapeDataString(eventId)}"
            };
            contributeUrl = uri.Uri.AbsoluteUri;
        }
        if (forX) return $"{amountBtc} BTC donated to the Longevity World Cup.\n\n{contributeUrl}";
        return $"Someone has donated {amountBtc} BTC 🎉\n\nThank you for helping fund the prize pool!\n\n{contributeUrl}";
    }
}
