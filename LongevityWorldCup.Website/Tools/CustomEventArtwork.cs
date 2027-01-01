namespace LongevityWorldCup.Website.Tools;

// The artwork is attached separately; the landing page remains the destination.
public sealed record CustomEventArtwork(string AssetPath, string AltText, string? QrAssetPath = null,
    string? PreviewTitle = null, string? PreviewDescription = null, string? InstagramAssetPath = null,
    CustomEventCredit? Credit = null)
{
    public string PublicUrl(AssetVersionProvider? versions)
    {
        var path = "/" + AssetPath;
        return "https://longevityworldcup.com" + (versions?.AppendVersion(path) ?? path);
    }

    public string FullPath(string webRoot) => Path.Combine(webRoot, AssetPath.Replace('/', Path.DirectorySeparatorChar));

    public static CustomEventArtwork? ForLinkedPage(string rawText)
        => ForUrl(CustomEventMarkup.GetSingleHyperlink(rawText));

    internal static string ApplyCreditMention(string rawText, SocialPlatform platform)
    {
        if (ForLinkedPage(rawText)?.Credit is not { } credit)
            return rawText;

        var handle = platform switch
        {
            SocialPlatform.X => credit.XHandle,
            SocialPlatform.Threads => credit.ThreadsHandle,
            SocialPlatform.Instagram => credit.InstagramHandle,
            _ => null
        };
        return handle is null ? rawText : rawText.Replace(credit.Name, handle, StringComparison.Ordinal);
    }

    public static CustomEventArtwork? ForUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var link)
            || link.Scheme != Uri.UriSchemeHttps || !link.IsDefaultPort || link.UserInfo.Length != 0)
            return null;

        return (link.Host, link.AbsolutePath.TrimEnd('/')) switch
        {
            ("longevityworldcup.com" or "www.longevityworldcup.com", "/leaderboard") when link.Query == "?group=flags" => new("assets/social/by-flag-20261017.png",
                "Ultimate Flag League standings on 17 October 2026: Australia, Singapore and the United States in Bortz Age, followed by Germany in Pheno Age. Each flag shows its top three athletes and total age reduction.",
                PreviewTitle: "Ultimate Flag League", PreviewDescription: "Flags compete on their top three athletes' total age reduction.",
                InstagramAssetPath: "assets/social/by-flag-20261017-instagram.png"),
            ("longevityworldcup.com" or "www.longevityworldcup.com", "/rejuvenation-olympics") => new("assets/social/rejuvenation-olympics.png",
                "RO × LWC: a phoenix over racing lanes. Keep competing at Longevity World Cup.",
                "assets/social/rejuvenation-olympics-qr.png", "Coming from the Rejuvenation Olympics?",
                "Keep competing at Longevity World Cup."),
            ("nopara73.medium.com", "/crossfit-vs-hyrox-4d151061c611") => new("assets/social/crossfit-vs-hyrox.png",
                "CrossFit's red line falls as HYROX's yellow line rises behind a flexing Longevity World Cup athlete.",
                PreviewTitle: "CrossFit vs HYROX",
                PreviewDescription: "What can Longevity World Cup learn from their growth?"),
            ("open.spotify.com", "/episode/0CaM0p28Lvyutei1FWiP9I") => new("assets/social/buky-anna-kulturfitnesz-20261103.png",
                "Büky Anna in a turquoise top beside the title Kultúrfitnesz · Petőfi Rádió.",
                InstagramAssetPath: "assets/social/buky-anna-kulturfitnesz-20261103-instagram.png"),
            ("www.fvmglobal.com" or "fvmglobal.com", "/science-of-longevity") => new("assets/social/siim-land-fvm-20261109.png",
                "Siim Land beside the title Longevity Summit India, with copper track lines on a dark background.",
                InstagramAssetPath: "assets/social/siim-land-fvm-20261109-instagram.png"),
            ("kyleyep.podbean.com", "/e/what-the-top-longevity-athletes-actually-do-ft-adam-ficsor") => new("assets/social/adam-ficsor-longevity-unlocked-20261112.png",
                "Kyle Hulbert and Adam Ficsor at microphones on a Longevity Unlocked podcast cover with the Longevity World Cup phoenix.",
                InstagramAssetPath: "assets/social/adam-ficsor-longevity-unlocked-20261112-instagram.png"),
            ("www.buzzsprout.com", "/2529295/episodes/20132993-protocoles-et-complements-anti-age-jusqu-ou-aller-valerie-orsoni") => new("assets/social/valerie-orsoni-heiven-20261116.png",
                "Valérie Orsoni and Vladimir Smekhov beside a microphone on a blue Experts Longévité podcast cover with the Longevity World Cup phoenix.",
                InstagramAssetPath: "assets/social/valerie-orsoni-heiven-20261116-instagram.png"),
            ("longevityclinic.guide", "/athletes/zhivko-gichev") => new("assets/social/clinic-guide-zhivko-qa-20261207.png",
                "Zhivko Gichev in a navy shirt beside the headline Q&A with Thomas Prommer.",
                PreviewTitle: "Zhivko Gichev Interview: Training, Diet and Blood Tests",
                InstagramAssetPath: "assets/social/clinic-guide-zhivko-qa-20261207-instagram.png",
                Credit: new("Thomas Prommer", "@thomas_prommer", "@tomprommer")),
            ("longevityclinic.guide", "/how-to-lower-biological-age") => new("assets/social/clinic-guide-athlete-comparison-20261208.png",
                "Benjamin Garden and Zhivko Gichev beside the headline Two Athletes, Six Questions.",
                PreviewTitle: "How to Lower Your Biological Age: 10 Habits the Top Longevity Athletes Share",
                InstagramAssetPath: "assets/social/clinic-guide-athlete-comparison-20261208-instagram.png"),
            ("lepetitjournal.com", "/san-francisco/communaute/valerie-orsoni-la-francaise-de-san-francisco-devenue-une-reference-mondiale-de-la-longevite-462110") => new("assets/social/valerie-orsoni-lepetitjournal-20261216.png",
                "Valérie Orsoni against the Golden Gate Bridge in the fog at sunset. The cover reads “Longevity World Cup”, “Valérie Orsoni” and “Le Petit Journal”.",
                InstagramAssetPath: "assets/social/valerie-orsoni-lepetitjournal-20261216-instagram.png",
                Credit: new("Le Petit Journal", XHandle: "@lepetitjournal", InstagramHandle: "@lepetitjournalcom", ThreadsHandle: "@lepetitjournalcom")),
            ("www.youtube.com", "/watch") when link.Query == "?v=MOn4UzMVJkk" => new("assets/social/valerie-orsoni-raadfest-20261217-v2.png",
                "Valérie Orsoni with frost on her eyelashes and white earmuffs beside the headline “How I became #1 on The Longevity World Cup”. The #1 is in gold.",
                PreviewTitle: "How I became #1 on The Longevity World Cup",
                InstagramAssetPath: "assets/social/valerie-orsoni-raadfest-20261217-v2-instagram.png",
                Credit: new("RAADfest", XHandle: "@raadfest (@rlecoalition)", InstagramHandle: "RAADfest (@rlecoalition)", ThreadsHandle: "RAADfest (@rlecoalition)")),
            ("www.youtube.com", "/watch") when link.Query == "?v=m173Vo8mbc8" => new("assets/social/anna-buky-bab-20261221.png",
                "Anna Büky and Ádám Ficsór in a dark studio. See you in 2045. BAB Podcast #15 × Longevity World Cup.",
                InstagramAssetPath: "assets/social/anna-buky-bab-20261221-instagram.png",
                Credit: new("Ádám Ficsór", XHandle: "@nopara73", InstagramHandle: "@nopara73",
                    NostrPublicKey: "001892e9b48b430d7e37c27051ff7bf414cbc52a7f48f451d857409ce7839dde")),
            ("www.youtube.com", "/watch") when link.Query == "?v=e0trGyqeMVc" => new("assets/social/ben-garden-film.jpg",
                "Ben Garden smiling beside a gold #1 under the words Longevity World Cup.",
                PreviewTitle: "How a Rock Musician Beat the World's Top Biohackers"),
            ("www.youtube.com", "/watch") when link.Query == "?v=ZqV9_VST3mo" => new("assets/social/lwc-season-2.jpg",
                "A blue-gloved hand holds a blood sample under stadium lights beside the words “THIS IS A SPORT?”",
                PreviewTitle: "Inside the World Cup for People Who Want to Live Forever"),
            ("www.linkedin.com", "/posts/drujhelyinelli_longevity-biologicalage-healthspan-activity-7539384132813053952-BQ4L") => new("assets/social/nelli-ujhelyi-linkedin-20261217.png",
                "Nelli Ujhelyi in a white blazer. The Longevity World Cup cover reads “−14 years” and “Age 33 / Pheno Age 18.9”.",
                InstagramAssetPath: "assets/social/nelli-ujhelyi-linkedin-20261217-instagram.png"),
            _ => null
        };
    }
}

public sealed record CustomEventCredit(string Name, string? XHandle = null, string? InstagramHandle = null,
    string? ThreadsHandle = null, string? NostrPublicKey = null)
{
    internal string ApplyNostrMention(string text, List<string[]> tags)
    {
        if (NostrPublicKey is null || !text.Contains(Name, StringComparison.Ordinal))
            return text;

        var mention = "nostr:" + NostrProtocol.EncodeIdentifier(NostrPublicKey, "npub");
        tags.Add(["p", NostrPublicKey]);
        return text.Replace(Name, mention, StringComparison.Ordinal);
    }
}
