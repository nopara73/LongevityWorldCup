using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class CustomEventArtworkTests(TestWebApplicationFactory factory)
{
    private const string Url = "https://longevityworldcup.com/rejuvenation-olympics";
    private const string Body = "Rejuvenation Olympics is closing. Longevity World Cup is your chance to keep competing.";
    private const string Raw = "[Coming from the Rejuvenation Olympics?](" + Url + ")\n\n" + Body;
    private const string StoryUrl = "https://nopara73.medium.com/crossfit-vs-hyrox-4d151061c611";
    private const string StoryRaw = "CrossFit vs HYROX\n\nWhat can Longevity World Cup learn from their growth?\n\n[Read the story](" + StoryUrl + ")";
    private const string OrsoniInterview = "https://lepetitjournal.com/san-francisco/communaute/valerie-orsoni-la-francaise-de-san-francisco-devenue-une-reference-mondiale-de-la-longevite-462110";
    private const string OrsoniTalk = "https://www.youtube.com/watch?v=MOn4UzMVJkk";

    [Theory]
    [InlineData("https://longevityclinic.guide/athletes/zhivko-gichev/", "clinic-guide-zhivko-qa-20261207")]
    [InlineData("https://longevityclinic.guide/how-to-lower-biological-age/", "clinic-guide-athlete-comparison-20261208")]
    [InlineData(OrsoniInterview, "valerie-orsoni-lepetitjournal-20261216")]
    [InlineData(OrsoniTalk, "valerie-orsoni-raadfest-20261217-v2")]
    [InlineData("https://www.youtube.com/watch?v=m173Vo8mbc8", "anna-buky-bab-20261221")]
    [InlineData("https://www.linkedin.com/posts/drujhelyinelli_longevity-biologicalage-healthspan-activity-7539384132813053952-BQ4L", "nelli-ujhelyi-linkedin-20261217")]
    public void CoverageAnnouncement_UsesBothApprovedArtworkFormatsAndKeepsItsSource(string source, string file)
    {
        var raw = $"[Original article]({source})";
        var artwork = CustomEventArtwork.ForLinkedPage(raw);
        Assert.NotNull(artwork);
        Assert.Equal($"assets/social/{file}.png", artwork.AssetPath);
        Assert.Equal($"assets/social/{file}-instagram.png", InstagramVisual.ForCustom(raw).Artwork?.InstagramAssetPath);
        var plan = CustomEventSocialComposer.BuildPlan("event", raw, 280);
        Assert.Equal(CustomEventPostMode.Artwork, plan.Mode);
        Assert.Equal(source, plan.EventUrl);
        Assert.Equal($"Original article\n\n{source}", plan.PostText);
    }

    [Fact]
    public void PodcastCredit_TagsOnlyTheNamedGuestOnSupportedDestinations()
    {
        const string url = "https://www.youtube.com/watch?v=m173Vo8mbc8";
        var raw = $"[“Live for today and see you in 2045!”]({url}) [mention](anna_buky) and Ádám Ficsór on the Longevity World Cup. 🇭🇺";
        string Caption(string host, string guest) => $"“Live for today and see you in 2045!” {host} and {guest} on the Longevity World Cup. 🇭🇺\n\n{url}";
        Assert.Equal(Caption("@anna_buky", "@nopara73"), XCustomEventPost.BuildPlan("event", raw, _ => "@anna_buky", includeEventUrl: false).PostText);
        Assert.Equal(Caption("Anna Büky", "@nopara73"), InstagramPost.BuildPlan("event", raw, _ => "Anna Büky", visibleOnWebsite: false).PostText);
        var text = CustomEventSocialComposer.BuildThreadsPlan("event", raw, _ => "Anna Büky", includeEventUrl: false).PostText;
        Assert.Equal(Caption("Anna Büky", "Ádám Ficsór"), text);
        var credit = Assert.IsType<CustomEventCredit>(CustomEventArtwork.ForLinkedPage(raw)?.Credit);
        var tags = new List<string[]>();
        Assert.Equal("No credit", credit.ApplyNostrMention("No credit", tags));
        Assert.Empty(tags);
        Assert.Equal(Caption("Anna Büky", "nostr:npub1qqvf96d53dps6l3hcfc9rlmm7s2vh3f20ay0g5wc2aqfeeurnh0q580c3j"), credit.ApplyNostrMention(text, tags));
        Assert.Equal(new[] { "p", credit.NostrPublicKey }, Assert.Single(tags));
    }

    [Fact]
    public void TalkArtworkAndCredits_AreSpecificToTheLinkedVideo()
    {
        var raw = $"[Talk]({OrsoniTalk}) — [mention](valerie_orsoni) at RAADfest";
        var other = raw.Replace("MOn4UzMVJkk", "MOn4UzMVJkK");
        Assert.Null(CustomEventArtwork.ForLinkedPage(other));
        Assert.DoesNotContain("@raadfest", XCustomEventPost.BuildPlan("event", other).PostText);
        Assert.Equal($"Talk — @valerieorsoni at @raadfest (@rlecoalition)\n\n{OrsoniTalk}",
            XCustomEventPost.BuildPlan("event", raw, _ => "@valerieorsoni").PostText);
        var caption = $"Talk — @valerieorsoni at RAADfest (@rlecoalition)\n\n{OrsoniTalk}";
        Assert.Equal(caption, CustomEventSocialComposer.BuildThreadsPlan("event", raw, _ => "@valerieorsoni", includeEventUrl: true).PostText);
        Assert.Equal(caption, InstagramPost.BuildPlan("event", raw, _ => "@valerieorsoni", visibleOnWebsite: true).PostText);
    }

    [Fact]
    public void HiddenInterview_TagsThePublisherAndAthleteWithoutChangingTheSource()
    {
        var raw = $"[mention](valerie_orsoni) in [Le Petit Journal]({OrsoniInterview})";
        var threads = CustomEventSocialComposer.BuildThreadsPlan("event", raw, _ => "@valerieorsoni", includeEventUrl: false);
        Assert.Equal(CustomEventPostMode.Artwork, threads.Mode);
        Assert.Equal($"@valerieorsoni in @lepetitjournalcom\n\n{OrsoniInterview}", threads.PostText);
        Assert.Equal(threads.PostText, InstagramPost.BuildPlan("event", raw, _ => "@valerieorsoni", visibleOnWebsite: false).PostText);
        Assert.Equal($"@valerieorsoni in @lepetitjournal\n\n{OrsoniInterview}",
            XCustomEventPost.BuildPlan("event", raw, _ => "@valerieorsoni", includeEventUrl: false).PostText);
    }

    [Fact]
    public void ClinicGuideInterview_UsesVerifiedCreditsOnlyOnTheirSocialPlatforms()
    {
        const string source = "https://longevityclinic.guide/athletes/zhivko-gichev/";
        var raw = $"[mention](zhivko-gichev) talks with Thomas Prommer about [his training week]({source}).";

        Assert.Equal($"Zhivko Gichev talks with @thomas_prommer about his training week.\n\n{source}",
            XCustomEventPost.BuildPlan("event", raw, _ => "Zhivko Gichev").PostText);
        Assert.Equal($"@zhivkogichev talks with @tomprommer about his training week.\n\n{source}",
            InstagramPost.BuildPlan("event", raw, _ => "@zhivkogichev", visibleOnWebsite: true).PostText);
        Assert.Equal($"Zhivko Gichev talks with Thomas Prommer about his training week.\n\n{source}",
            CustomEventSocialComposer.BuildThreadsPlan("event", raw, _ => "Zhivko Gichev", includeEventUrl: true).PostText);
        Assert.Equal("A different story with Thomas Prommer",
            XCustomEventPost.BuildPlan("event", "A different story with Thomas Prommer").PostText);
    }

    [Theory]
    [InlineData(280)]
    [InlineData(300)]
    [InlineData(500)]
    public void StoryAnnouncement_AttachesHeaderAndKeepsTheApprovedCopyAndMediumDestination(int limit)
    {
        var plan = CustomEventSocialComposer.BuildPlan("story", StoryRaw, limit);
        Assert.Equal(CustomEventPostMode.Artwork, plan.Mode);
        Assert.Equal(StoryUrl, plan.EventUrl);
        Assert.Contains("CrossFit vs HYROX", plan.PostText);
        Assert.Contains("What can Longevity World Cup learn from their growth?", plan.PostText);
        Assert.Contains(StoryUrl, plan.PostText);
        var visual = InstagramVisual.ForCustom(StoryRaw);
        Assert.Equal("assets/social/crossfit-vs-hyrox.png", visual.Artwork?.AssetPath);
        Assert.Equal("nopara73.medium.com/crossfit-vs-hyrox-4d151061c611", visual.Address);
        Assert.DoesNotContain("rejuvenation", visual.Address!);
    }

    [Theory]
    [InlineData("https://nopara73.medium.com/crossfit-vs-hyrox-4d151061c611?postPublishedType=initial", true)]
    [InlineData("https://nopara73.medium.com/crossfit-vs-hyrox-other", false)]
    [InlineData("https://evil.example/crossfit-vs-hyrox-4d151061c611", false)]
    [InlineData("https://nopara73.medium.com.evil.example/crossfit-vs-hyrox-4d151061c611", false)]
    [InlineData("https://user@nopara73.medium.com/crossfit-vs-hyrox-4d151061c611", false)]
    [InlineData("http://nopara73.medium.com/crossfit-vs-hyrox-4d151061c611", false)]
    [InlineData("https://nopara73.medium.com:444/crossfit-vs-hyrox-4d151061c611", false)]
    public void StoryArtwork_RequiresTheExactHttpsArticle(string url, bool selected)
        => Assert.Equal(selected, CustomEventArtwork.ForUrl(url) is not null);

    [Fact]
    public void XAnnouncement_WithLongSourceUrlPreservesCopyAndArtwork()
    {
        const string sourceUrl = "https://www.buzzsprout.com/2529295/episodes/20132993-protocoles-et-complements-anti-age-jusqu-ou-aller-valerie-orsoni";
        const string caption = "On Heiven’s Experts Longévité podcast, Longevity World Cup athlete Valérie Orsoni explains why she uses Bortz Age and what the clock leaves out, including bone density.";
        var rawText = caption.Replace("Experts Longévité", $"[Experts Longévité]({sourceUrl})");
        var expected = $"{caption}\n\n{sourceUrl}";

        Assert.True(expected.Length > 280);
        var plan = XCustomEventPost.BuildPlan("event", rawText, includeEventUrl: false);
        Assert.Equal(CustomEventPostMode.Artwork, plan.Mode);
        Assert.Equal(expected, plan.PostText);
        Assert.Equal(sourceUrl, plan.EventUrl);
    }

    [Theory]
    [InlineData(247, CustomEventPostMode.Text)]
    [InlineData(248, CustomEventPostMode.Image)]
    public void XAnnouncement_UsesTheSameLinkBudgetInPreviewAndDelivery(int titleLength, CustomEventPostMode mode)
    {
        var title = new string('T', titleLength);
        var raw = $"{title} [one](https://example.com/one) [two](https://example.com/two)";
        foreach (var id in new[] { "preview", "fedcba98765432100123456789abcdef" })
        {
            var plan = XCustomEventPost.BuildPlan(id, raw);
            Assert.Equal(mode, plan.Mode);
            Assert.EndsWith(CustomEventSocialComposer.BuildEventUrl(id), plan.PostText);
            if (mode == CustomEventPostMode.Text) Assert.StartsWith($"{title} one two\n\n", plan.PostText);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoryFeed_ContainsHeaderAndArticleLink(bool atom)
    {
        var item = new EventItem("story", EventType.CustomEvent, StoryRaw, new DateTime(2026, 10, 12, 6, 0, 0, DateTimeKind.Utc), 15, true);
        var xml = System.Xml.Linq.XDocument.Parse(EventSyndicationTests.BuildXml([item], [], atom));
        var html = atom ? xml.Descendants(System.Xml.Linq.XName.Get("content", "http://www.w3.org/2005/Atom")).Single().Value
            : xml.Descendants("item").Single().Element("description")!.Value;
        Assert.Contains("src=\"https://longevityworldcup.com/assets/social/crossfit-vs-hyrox.png\"", html);
        Assert.Contains("href=\"" + StoryUrl + "\"", html);
        var artwork = item.ToJson()["Artwork"]!.AsObject();
        Assert.Equal("https://longevityworldcup.com/assets/social/crossfit-vs-hyrox.png", artwork["ImageUrl"]!.GetValue<string>());
        Assert.Equal(StoryUrl, artwork["LinkUrl"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(280)]
    [InlineData(300)]
    [InlineData(500)]
    [InlineData(63206)]
    public void ShortAnnouncement_AttachesArtworkAndKeepsTheCompleteCopyAndLandingLink(int limit)
    {
        var plan = CustomEventSocialComposer.BuildPlan("event", Raw, limit);
        Assert.Equal(CustomEventPostMode.Artwork, plan.Mode);
        Assert.Equal("Coming from the Rejuvenation Olympics?\n\n" + Body + "\n\n" + Url, plan.PostText);
        Assert.Equal(Url, plan.EventUrl);
        Assert.DoesNotContain("events?", plan.PostText);
        Assert.DoesNotContain("](", plan.PostText);
        Assert.InRange(plan.PostText.Length, 1, limit);
    }

    [Theory]
    [InlineData("https://longevityworldcup.com.evil.example/rejuvenation-olympics")]
    [InlineData("https://evil.example/rejuvenation-olympics")]
    [InlineData("https://longevityworldcup.com@evil.example/rejuvenation-olympics")]
    [InlineData("http://longevityworldcup.com/rejuvenation-olympics")]
    [InlineData("https://longevityworldcup.com:444/rejuvenation-olympics")]
    [InlineData("https://longevityworldcup.com/leaderboard")]
    public void Artwork_IsOnlySelectedForTheConfiguredLocalPage(string url)
        => Assert.Null(CustomEventArtwork.ForLinkedPage("[Title](" + url + ")"));

    [Fact]
    public void OverflowingCopy_KeepsTheExistingTextImageFallback()
        => Assert.Equal(CustomEventPostMode.Image, CustomEventSocialComposer.BuildPlan("event", Raw + new string('x', 600), 280).Mode);

    [Fact]
    public async Task NativeAttachmentAndPreview_UseTheOriginalArtworkPixels()
    {
        var environment = factory.Services.GetRequiredService<IWebHostEnvironment>();
        using var original = await Image.LoadAsync<Rgba32>(CustomEventArtwork.ForLinkedPage(Raw)!.FullPath(environment.WebRootPath));
        var renderer = factory.Services.GetRequiredService<CustomEventImageService>();
        using var stream = await renderer.RenderToStreamAsync(Raw, useLinkedArtwork: true);
        Assert.NotNull(stream);
        using var attachment = await Image.LoadAsync<Rgba32>(stream!);
        Assert.Equal(new Size(1200, 675), attachment.Size);
        foreach (var (x, y) in new[] { (20, 20), (150, 200), (800, 250), (1000, 300) })
            Assert.Contains(original[x, y], new[] { attachment[x, y + 97], attachment[x, y + 98] });

        using var client = factory.CreateOperatorClient();
        using var response = await client.PostAsync("/api/custom-event-preview/image",
            System.Net.Http.Json.JsonContent.Create(new { Title = "[Coming from the Rejuvenation Olympics?](" + Url + ")", Content = Body, Platform = "x" }));
        response.EnsureSuccessStatusCode();
        using var preview = await Image.LoadAsync<Rgba32>(await response.Content.ReadAsStreamAsync());
        Assert.Equal(attachment.Size, preview.Size);
        Assert.Contains(original[800, 250], new[] { preview[800, 347], preview[800, 348] });
        using var og = await Image.LoadAsync<Rgba32>(await client.GetStreamAsync("/og/page/rejuvenation-olympics.png"));
        Assert.Equal(new Size(1200, 630), og.Size);
        Assert.Equal(original[800, 250], og[800, 325]);
    }

    [Fact]
    public async Task InstagramCard_IncludesArtworkAndTheVisibleDestination()
    {
        var visual = InstagramVisual.ForCustom(Raw);
        Assert.NotNull(visual.Artwork);
        Assert.Equal("longevityworldcup.com/rejuvenation-olympics", visual.Address);
        Assert.Equal(Body, visual.Details);
        var caption = InstagramPost.BuildPlan("event", Raw, null, true).PostText;
        Assert.Contains(Url, caption);
        Assert.Contains(Body, caption);
        var renderer = factory.Services.GetRequiredService<InstagramImageService>();
        var url = await renderer.RenderAsync(Raw, null, null);
        var environment = factory.Services.GetRequiredService<IWebHostEnvironment>();
        var path = Path.Combine(environment.WebRootPath, "generated", "instagram", Path.GetFileName(new Uri(url).LocalPath));
        using var image = await Image.LoadAsync<Rgba32>(path);
        Assert.Equal(1080, image.Width);
        Assert.Equal(1350, image.Height);
        var heroPixels = 0;
        for (var y = 250; y < 520; y += 2)
            for (var x = 400; x < 950; x += 2)
                if (image[x, y].R > 200 && image[x, y].G > 200 && image[x, y].B > 200) heroPixels++;
        Assert.True(heroPixels > 1000, "The original phoenix and artwork lettering must be present.");
        if (Environment.GetEnvironmentVariable("LWC_RO_PREVIEW_DIR") is { Length: > 0 } capture)
        {
            Directory.CreateDirectory(capture);
            File.Copy(path, Path.Combine(capture, "instagram.jpg"), true);
        }
    }

    [Fact]
    public async Task TelegramLaunchPreview_RendersThePlatformMark()
    {
        using var client = factory.CreateOperatorClient();
        using var response = await client.PostAsync("/api/custom-event-preview/image",
            System.Net.Http.Json.JsonContent.Create(new
            {
                Title = "LWC is now on [Telegram](https://t.me/longevityworldcup)",
                Content = "", Platform = "instagram"
            }));
        response.EnsureSuccessStatusCode();
        using var image = await Image.LoadAsync<Rgba32>(await response.Content.ReadAsStreamAsync());
        Assert.Equal(new Size(1080, 1350), image.Size);
        var logoPixels = 0;
        for (var y = 255; y < 555; y += 2)
            for (var x = 390; x < 690; x += 2)
                if (image[x, y].R > 240 && image[x, y].G > 240 && image[x, y].B > 240) logoPixels++;
        Assert.True(logoPixels > 2000, "The Telegram logo must be visible above the announcement headline.");
        if (Environment.GetEnvironmentVariable("LWC_TELEGRAM_PREVIEW_DIR") is { Length: > 0 } capture)
        {
            Directory.CreateDirectory(capture);
            await image.SaveAsPngAsync(Path.Combine(capture, "telegram-instagram.png"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FeedAnnouncement_ContainsTheArtworkAndTheLandingLink(bool atom)
    {
        var item = new EventItem("campaign", EventType.CustomEvent, Raw, new DateTime(2026, 10, 23, 15, 0, 0, DateTimeKind.Utc), 15, true);
        var xml = System.Xml.Linq.XDocument.Parse(EventSyndicationTests.BuildXml([item], [], atom));
        var html = atom ? xml.Descendants(System.Xml.Linq.XName.Get("content", "http://www.w3.org/2005/Atom")).Single().Value
            : xml.Descendants("item").Single().Element("description")!.Value;
        Assert.Contains("src=\"https://longevityworldcup.com/assets/social/rejuvenation-olympics.png\"", html);
        Assert.Contains("href=\"" + Url + "\"", html);
        Assert.Contains(Body, html);
    }
}
