using System.Buffers;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Globalization;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.ChatGpt;
using LongevityWorldCup.Website.Tools;
using System.Text;
using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.Middleware
{
    public partial class HtmlInjectionMiddleware(RequestDelegate next, AthleteOgImageService athleteOgImages, LeagueOgImageService leagueOgImages, PageOgImageService pageOgImages, AssetVersionProvider assetVersionProvider, SitemapService sitemap, ILogger<HtmlInjectionMiddleware> logger, IWebHostEnvironment environment, IAthleteSnapshotProvider athleteSnapshots, HighlightOgImageService highlightImages, BadgeBurstOgImageService badgeImages, IConfiguration configuration, WebPushTransport webPush)
    {
        private readonly RequestDelegate _next = next;
        private sealed record Template(byte[] Bytes, string Html);
        private readonly ConcurrentDictionary<string, Template> _templates = new(StringComparer.Ordinal);
        private readonly record struct BoardParts(string Leaderboard, string AgeVisualization, string GuessMyAge);
        private readonly ConcurrentDictionary<(bool DialogOnly, bool Play), (BoardParts Parts, string Html)> _boardTemplates = new();
        private static readonly HashSet<string> PageTemplates = RouteCanonicalization.Pages
            .Select(page => page.TemplatePath.TrimStart('/')).ToHashSet(StringComparer.Ordinal);
        private readonly AthleteOgImageService _athleteOgImages = athleteOgImages;
        private readonly LeagueOgImageService _leagueOgImages = leagueOgImages;
        private readonly PageOgImageService _pageOgImages = pageOgImages;
        private readonly AssetVersionProvider _assetVersionProvider = assetVersionProvider;
        private readonly SitemapService _sitemap = sitemap;
        private readonly ILogger<HtmlInjectionMiddleware> _logger = logger;
        private readonly string _webRootPath = ResolveWebRootPath(environment);
        private readonly string _pluginLink = PluginDirectoryLink(configuration["WorldCupPlugin:ListingUrl"]);
        // The server loads its signing configuration once. Validate it once too, not on every page view.
        private readonly Lazy<string> _pushLink = new(() => webPush.IsConfigured ? """
            <a href="/events#webPushToggle" class="footer-link footer-icon-link footer-push-link" title="Browser notifications" aria-label="Get browser notifications on Highlights" hidden>
                <i class="fas fa-bell" aria-hidden="true"></i>
            </a>
            """ : string.Empty);
        private const string SiteBaseUrl = "https://longevityworldcup.com";
        private const string DefaultOgImagePath = "/assets/og-image.png";
        // Assemble each template once. Inserted data isn't a second template.
        [GeneratedRegex(@"<!--[A-Z][A-Z-]*-->|\{\{(?!ASSET_)[A-Z][A-Z0-9_]*\}\}", RegexOptions.CultureInvariant)]
        private static partial Regex TemplateSlot();

        private const string RenderedRowsSlot = "<!--RENDERED-ROWS-->";
        private const string LeaderboardSkeletonTbodyOpenTag = "<tbody class=\"loading-skeleton\" aria-busy=\"true\">";
        private const string AthleteDialogStartMarker = "<!--ATHLETE-DIALOG-START-->";
        private const string AthleteDialogEndMarker = "<!--ATHLETE-DIALOG-END-->";
        private const string LeaderboardRuntimeScriptsStartMarker = "<!--LEADERBOARD-RUNTIME-SCRIPTS-START-->";
        private const string LeaderboardStylesStartMarker = "<!--LEADERBOARD-STYLES-START-->";
        private const string LeaderboardStylesEndMarker = "<!--LEADERBOARD-STYLES-END-->";
        private const string HeaderRuntime = """
            <script src="{{ASSET_CELEBRATION_JS}}"></script>
            <script src="{{ASSET_SITE_HEADER_JS}}"></script>
            """;
        private const string AthleteDialogRuntimeId = "athleteDialogRuntime";
        private static readonly UTF8Encoding SharedSearchUtf8 = new(false, true);
        private static readonly IReadOnlyList<string> AthleteDialogModulePaths =
        [
            "/js/misc.js",
            "/js/flags.js",
            "/js/leagueIcons.js",
            "/js/pheno-age.js",
            "/js/bortz-age.js",
            "/js/badges.js",
            "/js/age-visualization.js"
        ];
        private static readonly IReadOnlyDictionary<string, LeaderboardViewSeo> LeaderboardViewSeoBySlug =
            new Dictionary<string, LeaderboardViewSeo>(StringComparer.OrdinalIgnoreCase)
            {
                ["bortz"] = new(
                    "Bortz Age Leaderboard | Longevity World Cup",
                    "Eligible Bortz Age results."),
                ["pheno"] = new(
                    "Pheno Age Leaderboard | Longevity World Cup",
                    "Verified Pheno Age submissions."),
                ["improvement"] = new(
                    "Pheno Improvement Leaderboard | Longevity World Cup",
                    "Pheno Improvement rankings."),
                ["bortz-improvement"] = new(
                    "Bortz Improvement Leaderboard | Longevity World Cup",
                    "Bortz Improvement rankings."),
                ["crowd"] = new(
                    "Crowd Age Leaderboard | Longevity World Cup",
                    "Crowd Age rankings from accepted guesses.")
            };
        private static readonly IReadOnlyDictionary<string, (string Name, string Description)> CalculatorPages =
            new Dictionary<string, (string Name, string Description)>(StringComparer.OrdinalIgnoreCase)
            {
                ["/pheno-age"] = (
                    "Pheno Age Calculator",
                    "Calculate Pheno Age from nine blood biomarkers and your age using the Longevity World Cup calculator."),
                ["/bortz-age"] = (
                    "Bortz Age Calculator",
                    "Calculate Bortz Age from blood biomarkers and your age using the Longevity World Cup calculator.")
            };
        private static readonly IReadOnlyDictionary<string, string> NonIndexablePageTitles =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["/error/404.html"] = "404 Not Found - Longevity World Cup",
                ["/play"] = "Game Menu | Longevity World Cup",
                ["/join"] = "Join Longevity World Cup",
                ["/apply"] = "Athlete Application | Longevity World Cup",
                ["/lab-result"] = "Private Result | Longevity World Cup",
                ["/review"] = "Application Review | Longevity World Cup",
                ["/proofs"] = "Proof Upload | Longevity World Cup",
                ["/select-athlete"] = "Athlete Selection | Longevity World Cup",
                ["/dashboard"] = "Athlete Dashboard | Longevity World Cup",
                ["/edit-profile"] = "Edit Profile | Longevity World Cup",
                ["/unsubscribe"] = "Unsubscribe | Longevity World Cup"
            };

        // Configure only after publication and permission to use the OpenAI mark.
        internal static string PluginDirectoryLink(string? url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var listing) ||
                listing.Scheme != Uri.UriSchemeHttps || listing.Host != "chatgpt.com" ||
                !listing.IsDefaultPort || listing.UserInfo.Length != 0 || listing.AbsolutePath == "/")
                return string.Empty;

            return $$$"""
                <a href="{{{System.Net.WebUtility.HtmlEncode(listing.AbsoluteUri)}}}" class="footer-link footer-plugin" target="_blank" rel="noopener" title="ChatGPT plugin" aria-label="Open the Longevity World Cup plugin in ChatGPT">
                    <img src="{{ASSET_FAVICON_DARK_192}}" width="24" height="24" alt="">
                    <span>ChatGPT</span>
                </a>
                """;
        }

        public async Task Invoke(HttpContext context)
        {
            var path = context.Request.Path.Value;
            string? nearMisses = null;
            if (string.Equals(path, "/error/404.html", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                context.Response.Headers.CacheControl = "no-store";
                nearMisses = NearMissCatalog.Script(context);
            }
            var article = context.Items[typeof(HighlightArticle)] as HighlightArticle;
            var templatePath = ResolveHtmlTemplatePath(path);
            if (article is not null || templatePath is not null)
            {
                var filePath = templatePath is null ? null : Path.Combine(_webRootPath, templatePath);

                if (article is not null || File.Exists(filePath))
                {
                    var bodyContent = article is null
                        ? await ReadPageAsync(templatePath!, filePath!, context.RequestAborted)
                        : PreparePageTitle(HighlightArticleHtml.Template);
                    var usesSharedHead = bodyContent.Contains("<!--HEAD-->", StringComparison.Ordinal);
                    var optsIntoSharedAestheticSystem = bodyContent.Contains("<!--AESTHETIC-SYSTEM-->", StringComparison.Ordinal);
                    var containsLeaderboardContent = bodyContent.Contains("<!--LEADERBOARD-CONTENT-->", StringComparison.Ordinal);

                    // Version only templates. Profile text, search terms and structured
                    // data can themselves contain words like {{ASSET_MOTION_JS}}.
                    var assets = new HtmlAssetPlaceholders(_assetVersionProvider.AppendVersion);
                    bodyContent = assets.Replace(bodyContent);
                    async ValueTask<string> ReadPartialAsync(string name, bool needed, bool deferAssets = false)
                    {
                        if (!needed) return string.Empty;
                        var partial = await ReadPartialFileAsync(name, context.RequestAborted);
                        return deferAssets ? partial : assets.Replace(partial);
                    }

                    // Read only the fragments this page uses, including nested dialog content.
                    var head = await ReadPartialAsync("head.html", usesSharedHead);
                    if (head.Contains("{{PAGE_READY_SCRIPT}}", StringComparison.Ordinal))
                    {
                        // The inline Back action must work before dynamic imports finish.
                        var ready = await ReadPartialFileAsync("page-ready.js", context.RequestAborted, "js");
                        head = head.Replace("{{PAGE_READY_SCRIPT}}", ready, StringComparison.Ordinal);
                    }
                    // A checkout can return before the shared modules load. Keep the receipt
                    // in the document so it can confirm payment without another script request.
                    var reviewScript = templatePath == "onboarding/application-review.html"
                        ? await ReadPartialFileAsync("application-review.js", context.RequestAborted, "js")
                        : string.Empty;
                    var header = await ReadPartialAsync("header.html", bodyContent.Contains("<!--HEADER-->", StringComparison.Ordinal));
                    var footer = await ReadPartialAsync("footer.html", bodyContent.Contains("<!--FOOTER-->", StringComparison.Ordinal));
                    if (footer.Length > 0)
                        footer = TemplateSlot().Replace(footer, slot => slot.Value switch
                        {
                            "<!--CHATGPT-PLUGIN-->" => assets.Replace(_pluginLink),
                            "<!--WEB-PUSH-->" => _pushLink.Value,
                            "{{MCP_URL}}" => PluginHost.McpUrl,
                            _ => slot.Value
                        });
                    var progressBar = await ReadPartialAsync("main-progress-bar.html", bodyContent.Contains("<!--MAIN-PROGRESS-BAR-->", StringComparison.Ordinal));
                    var subProgressBar = await ReadPartialAsync("sub-progress-bar.html", bodyContent.Contains("<!--SUB-PROGRESS-BAR-->", StringComparison.Ordinal));
                    var needsAthleteDialogRuntime = !containsLeaderboardContent && ShouldInjectAthleteDialogRuntime(path);
                    var boardSource = await ReadPartialAsync("leaderboard-content.html", containsLeaderboardContent || needsAthleteDialogRuntime, deferAssets: true);
                    var guessMyAge = await ReadPartialAsync("guess-my-age.html",
                        bodyContent.Contains("<!--GUESS-MY-AGE-->", StringComparison.Ordinal) || boardSource.Contains("<!--GUESS-MY-AGE-->", StringComparison.Ordinal), deferAssets: true);
                    var homepageMerch = await ReadPartialAsync("homepage-merch.html", bodyContent.Contains("<!--HOMEPAGE-MERCH-->", StringComparison.Ordinal));
                    var eventBoardContent = await ReadPartialAsync("event-board-content.html", homepageMerch.Length > 0 || bodyContent.Contains("<!--EVENT-BOARD-CONTENT-->", StringComparison.Ordinal));
                    // Archived identities do not need live polling. Keep the feed's two refresh
                    // requests and expose only the fields used to render historical mentions.
                    // A profile's story in the dialog names them the same way.
                    string? archivedIdentities = null;
                    string ArchivedIdentities() => archivedIdentities ??= System.Net.WebUtility.HtmlEncode(JsonSerializer.Serialize(
                        athleteSnapshots.GetArchivedProfiles().Select(profile => new
                        {
                            AthleteSlug = profile!["AthleteSlug"], Name = profile["Name"], DisplayName = profile["DisplayName"],
                            ProfilePicThumb = profile["ProfilePicThumb"], Flag = profile["Flag"], Division = profile["Division"]
                        })));
                    if (eventBoardContent.Length > 0)
                    {
                        // A standalone feed shows all five placeholders before any script runs.
                        // On the homepage the same row is cloned in the Highlights template.
                        if (homepageMerch.Length == 0 && HtmlTemplateFields.MarkedRegion(eventBoardContent, "<tbody>", "</tbody>") is { } initialRows)
                        {
                            var placeholders = string.Concat(Enumerable.Repeat(eventBoardContent[initialRows], 5));
                            eventBoardContent = string.Concat(eventBoardContent.AsSpan(..initialRows.Start), placeholders, eventBoardContent.AsSpan(initialRows.End..));
                        }
                        eventBoardContent = eventBoardContent.Replace("{{ARCHIVED_IDENTITIES}}", ArchivedIdentities(), StringComparison.Ordinal);
                    }
                    // Where the page's own board already carries them, the story borrows that copy.
                    string AddArchivedIdentities(string html) => html.Contains("{{ARCHIVED_IDENTITIES}}", StringComparison.Ordinal)
                        ? html.Replace("{{ARCHIVED_IDENTITIES}}", eventBoardContent.Length > 0 ? "[]" : ArchivedIdentities(), StringComparison.Ordinal)
                        : html;
                    if (homepageMerch.Length > 0)
                    {
                        // Parse both sections before running their classic scripts, in their original order.
                        var events = eventBoardContent.Split("<!--EVENT-BOARD-RUNTIME-->", 2, StringSplitOptions.None);
                        var carousel = await ReadPartialAsync("homepage-merch-carousel.html", true);
                        bodyContent = bodyContent.Replace("<!--HOMEPAGE-MERCH-->", homepageMerch.Replace("<!--HOMEPAGE-MERCH-CAROUSEL-->", carousel), StringComparison.Ordinal)
                            .Replace("<!--HOMEPAGE-STATIC-MERCH-->", homepageMerch.Replace("<!--HOMEPAGE-MERCH-CAROUSEL-->", string.Empty), StringComparison.Ordinal)
                            .Replace("<!--HOMEPAGE-EVENT-RUNTIME-->", events[1], StringComparison.Ordinal);
                        eventBoardContent = events[0];
                    }
                    var ageVisualization = await ReadPartialAsync("age-visualization.html",
                        bodyContent.Contains("<!--AGE-VISUALIZATION-->", StringComparison.Ordinal) || boardSource.Contains("<!--AGE-VISUALIZATION-->", StringComparison.Ordinal), deferAssets: true);
                    var seo = GetSeoMeta(context);
                    if (seo.CanonicalPath == "/ruleset")
                    {
                        var routes = context.RequestServices.GetRequiredService<AthleteDataService>().GetPublicProfileDirectory().Flags;
                        bodyContent = bodyContent.Replace("{{RULESET_BOARDS}}", RulesetBoards(routes.Values), StringComparison.Ordinal);
                    }
                    var resultVersion = CalculatorPages.ContainsKey(seo.CanonicalPath)
                        ? context.RequestServices.GetRequiredService<BioageResultOgImageService>().ArtworkVersion()
                        : null;
                    if (seo.SharedResult is { } result)
                    {
                        var alt = result.PhenoLine is { } pheno ? $"{result.Title} · {pheno}" : result.Title;
                        var card = $"""
                            <figure class="bioage-shared-result">
                                <figcaption><i class="fa-solid fa-share-nodes" aria-hidden="true"></i> Shared result</figcaption>
                                <img width="1200" height="630" src="{EncodeMeta(seo.OgImageUrl[SiteBaseUrl.Length..])}" alt="{EncodeMeta(alt)}" referrerpolicy="no-referrer">
                            </figure>
                            """;
                        bodyContent = bodyContent.Replace("<!--SHARED-BIOAGE-RESULT-->", card, StringComparison.Ordinal);
                    }
                    var leaderboardPath = GetRequestCanonicalPath(context);
                    const string fullBoard = "<main data-leaderboard-page=\"full\">";
                    var isFullBoard = bodyContent.Contains(fullBoard, StringComparison.Ordinal);
                    PublicLeaderboardSelection? pageSelection = null;
                    if (leaderboardPath == "/leaderboard" || IsLeagueRoute(leaderboardPath) || IsFlagRoute(leaderboardPath)
                        || (leaderboardPath == "/" && !context.Request.Query.ContainsKey("athlete")
                            && new[] { "filters", "view", "group", "search", "sort", "redact", "redacted" }.Any(context.Request.Query.ContainsKey)))
                    {
                        var snapshot = GetPublicLeaderboardSnapshot(context);
                        var selection = snapshot.Select(leaderboardPath, context.Request.Query);
                        pageSelection = selection;
                        if (selection.EmblemClasses.Count > 0 && isFullBoard)
                        {
                            bodyContent = bodyContent.Replace(fullBoard, "<main data-leaderboard-page=\"full\" data-league>", StringComparison.Ordinal)
                                .Replace(LeagueEmblem.Placeholder, LeagueEmblem.Render(selection), StringComparison.Ordinal);
                        }
                        seo = GetLeaderboardSeoMeta(context, selection) ?? seo;
                        if (leaderboardPath != "/" && (selection.ByFlag || selection.DocumentTitle.Length > 0))
                            seo = seo with { PageTitle = $"{(selection.ByFlag ? selection.RailTitle : selection.DocumentTitle)} | Longevity World Cup" };
                        var title = selection.ByFlag ? selection.RailTitle : selection.DocumentTitle.Length > 0 ? selection.DocumentTitle : selection.RailTitle;
                        // Keep search canonical policy separate from a social object's exact selected view.
                        if (_leagueOgImages.IsConfigured && _leagueOgImages.TryGetLeaderboardPayload(snapshot, leaderboardPath, context.Request.Query, out var payload))
                            seo = seo with { OgTitle = payload.PreviewTitle, OgImageUrl = _leagueOgImages.BuildVersionedImageUrl(SiteBaseUrl, payload), OgUrl = SiteBaseUrl + payload.SharePath };
                        else
                            seo = seo with { OgTitle = title, OgImageUrl = BuildDefaultOgImageUrl(),
                                OgUrl = SiteBaseUrl + LeaderboardShareView.SharePathWithBoardParameters(leaderboardPath, context.Request.Query) };
                    }

                    if (usesSharedHead)
                    {
                        if (article is not null)
                            head = head.Replace("<meta property=\"og:type\" content=\"website\" />",
                                $"<meta property=\"og:type\" content=\"article\" />\n<meta property=\"article:published_time\" content=\"{article.OccurredAtUtc:O}\" />",
                                StringComparison.Ordinal);
                        var usesPaymentOffers = context.Request.Path.StartsWithSegments("/play")
                            || context.Request.Path.StartsWithSegments("/onboarding");
                        var paymentOffers = await ReadPartialAsync("payment-offers.html", usesPaymentOffers);
                        head = ApplyHeadAssets(head, path ?? string.Empty, !string.IsNullOrEmpty(nearMisses),
                            seo, paymentOffers, BuildStructuredDataJson(seo, context, pageSelection));
                    }

                    var play = path is not null && IsPlayMenu(path);
                    var boardTemplate = containsLeaderboardContent || needsAthleteDialogRuntime
                        ? GetBoardTemplate(new(boardSource, ageVisualization, guessMyAge), needsAthleteDialogRuntime, play)
                        : string.Empty;
                    var leaderboardContent = string.Empty;
                    string? championPortrait = null;
                    string? rows = null;
                    if (containsLeaderboardContent)
                    {
                        var board = ApplyPublicContent(AddArchivedIdentities(assets.Replace(boardTemplate)), context, pageSelection, assets);
                        leaderboardContent = board.Html;
                        championPortrait = board.ChampionPortrait;
                        rows = board.Rows;
                        if (!isFullBoard)
                            bodyContent = ApplyHomeStandingsLinks(bodyContent, context.Request.Query, board.Home);
                        // The full board owns the heading. Only the preview needs it inside the shared controls.
                        const string titleSlot = "<!--LEADERBOARD-LEAGUE-TITLE-->";
                        var heading = LeaderboardHtmlRenderer.RenderLeagueTitle(board.LeagueTitle);
                        if (isFullBoard) bodyContent = bodyContent.Replace(titleSlot, heading, StringComparison.Ordinal);
                        leaderboardContent = leaderboardContent.Replace(titleSlot, isFullBoard ? "" : heading, StringComparison.Ordinal);
                    }

                    // Finish the outer template before expanding the large partials.
                    if (usesSharedHead || optsIntoSharedAestheticSystem)
                        bodyContent = InjectSharedHeadAssets(bodyContent, championPortrait is not null, play);

                    var dialogRuntime = string.Empty;
                    if (needsAthleteDialogRuntime)
                    {
                        if (boardTemplate.Length > 0)
                        {
                            // The dialog picks its own stylesheets before versioning.
                            var runtime = AddArchivedIdentities(assets.Replace(boardTemplate));
                            var calculator = CalculatorPages.ContainsKey(seo.CanonicalPath);
                            if (path is not null && (play || calculator))
                            {
                                // Keep the profile assets inert until a link is used.
                                var bootstrap = BuildAthleteDialogModules(GetHeadAssetConfig(path), startDuringParsing: true);
                                var loader = await ReadPartialFileAsync("athlete-dialog-loader.js", context.RequestAborted, "js");
                                var panels = "";
                                if (!calculator)
                                {
                                    // The picker needs flags and the join comparison needs sharing.
                                    var flagStyle = assets.Replace("<link rel=\"stylesheet\" href=\"{{ASSET_FLAG_ICONS_CSS}}\">");
                                    head = head.Replace(flagStyle, "", StringComparison.Ordinal);
                                    var flags = _assetVersionProvider.AppendVersion("/js/flags.js");
                                    panels = $"<template id=\"playFlags\">{flagStyle}<script type=\"module\" data-src=\"{flags}\"></script></template>"
                                        + $"<template id=\"playSharing\">{ShareAssets()}</template>"
                                        + $"<template id=\"playViewer\">{ImageViewerAssets()}</template>"
                                        + $"<template id=\"playCharts\">{ChartAssets()}</template>";
                                }
                                // Firefox speculatively loads src and href even inside a template.
                                static string Defer(string html) => html.Replace("<script src=", "<script data-src=", StringComparison.Ordinal)
                                    .Replace("<link rel=\"stylesheet\" href=", "<link rel=\"stylesheet\" data-href=", StringComparison.Ordinal);
                                var trigger = calculator ? " data-calculator" : "";
                                runtime = $"{Defer(panels)}<template id=\"athleteDialogTemplate\"{trigger}>{bootstrap}{Defer(runtime)}</template><script>{loader}</script>";
                            }
                            dialogRuntime = runtime;
                            bodyContent = PlaceAthleteDialog(bodyContent);
                        }
                        else
                        {
                            _logger.LogWarning(
                                "Athlete dialog runtime markers were incomplete; no runtime was injected into {Path}.",
                                path);
                        }
                    }

                    if (IsHomepageRequest(context))
                    {
                        header = RemoveHeaderTagline(header);
                    }

                    header = header.Replace("<!--HEADER-RUNTIME-->", championPortrait is null ? assets.Replace(HeaderRuntime) : string.Empty);
                    leaderboardContent = leaderboardContent.Replace("<!--PODIUM-HEADER-RUNTIME-->", championPortrait is null
                        ? string.Empty : assets.Replace(HeaderRuntime + "\n" + HomepagePodiumAssets.SectionStyles));
                    if (homepageMerch.Length > 0)
                    {
                        var runtime = leaderboardContent.IndexOf(LeaderboardRuntimeScriptsStartMarker, StringComparison.Ordinal);
                        if (runtime >= 0)
                        {
                            var scripts = leaderboardContent[(runtime + LeaderboardRuntimeScriptsStartMarker.Length)..];
                            bodyContent = bodyContent.Replace("<!--HOMEPAGE-LEADERBOARD-RUNTIME-->", scripts, StringComparison.Ordinal);
                            leaderboardContent = leaderboardContent[..runtime];
                        }
                    }
                    // These template boundaries are only used while assembling the response.
                    leaderboardContent = Regex.Replace(leaderboardContent, @"<!--(?:LEADERBOARD|ATHLETE-DIALOG|ORDER)-[A-Z-]+-->", string.Empty);

                    var preview = await ReadPartialAsync("home-preview.html", championPortrait is not null);
                    if (championPortrait is not null)
                        head = CompactStaticMarkup(head);

                    var season = SeasonFinalizerService.SeasonYear;
                    var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
                    var seasonClosed = now >= SeasonFinalizerService.ClosesAtUtc;
                    var acceptingResults = now.Year > season && !seasonClosed;
                    bodyContent = TemplateSlot().Replace(bodyContent, slot => slot.Value switch
                    {
                        "<!--PRO-SEASON-NOTICE-->" => acceptingResults ? $"""
                            <aside class="pro-season-notice">
                                <i class="fas fa-lock" aria-hidden="true"></i>
                                <div><strong>{season} Pro testing has ended</strong> <span>Submit {season} results until mid-January.</span></div>
                            </aside>
                            """ : string.Empty,
                        "{{PRO_PHASE}}" => seasonClosed ? "closed" : acceptingResults ? "results" : "testing",
                        "{{PRO_NAME}}" => seasonClosed ? "All-time" : "Professional",
                        "{{PRO_PRICE}}" => seasonClosed ? "$10" : "$100",
                        "{{PRO_ENTRY}}" => seasonClosed ? "All-time entry" : acceptingResults ? $"{season} Pro entry" : "Entry",
                        "{{PRO_TESTING}}" => acceptingResults ? $"{season} testing" : seasonClosed ? $"{season} Pro" : "Testing window",
                        "<!--PRO-WINDOW-->" => acceptingResults ? $"""
                            <span class="join-testing-closed"><i class="fas fa-lock" aria-hidden="true"></i> Closed</span>
                            <span class="join-results-open">Submit {season} results until <span>mid-January</span></span>
                            """ : seasonClosed ? "Closed" : season.ToString(CultureInfo.InvariantCulture),
                        "{{PRO_ACTION}}" => acceptingResults ? $"Submit {season} results" : seasonClosed ? "Calculate both ages" : "Go pro",
                        "{{SEO_PAGE_TITLE}}" => EncodeMeta(seo.PageTitle),
                        "{{BIOAGE_RESULT_VERSION}}" => resultVersion ?? slot.Value,
                        "{{APPLICATION_REVIEW_SCRIPT}}" => reviewScript,
                        "<!--SHARED-HIGHLIGHT-->" => context.Items[typeof(SharedHighlight)] is SharedHighlight shared
                            ? SharedHighlightHtml.Render(shared) : string.Empty,
                        "<!--ATHLETE-DIALOG-RUNTIME-->" => dialogRuntime,
                        "{{SEO_DESCRIPTION}}" => EncodeMeta(seo.Description),
                        "{{SEO_ROBOTS}}" => EncodeMeta(seo.Robots),
                        "{{SEO_CANONICAL_URL}}" => EncodeMeta(seo.CanonicalUrl),
                        "<!--HEAD-->" => HomepagePodiumAssets.PrepareHead(head, championPortrait, preview, assets),
                        "<!--HOMEPAGE-SECTION-STYLES-->" => championPortrait is null ? assets.Replace(HomepagePodiumAssets.SectionStyles) : string.Empty,
                        "<!--HEADER-->" => header,
                        "<!--FOOTER-->" => footer,
                        "{{MCP_URL}}" => PluginHost.McpUrl,
                        "<!--MAIN-PROGRESS-BAR-->" => progressBar,
                        "<!--SUB-PROGRESS-BAR-->" => subProgressBar,
                        "<!--LEADERBOARD-CONTENT-->" => leaderboardContent,
                        "<!--GUESS-MY-AGE-->" => assets.Replace(guessMyAge),
                        "<!--EVENT-BOARD-CONTENT-->" => eventBoardContent,
                        "<!--AGE-VISUALIZATION-->" => assets.Replace(ageVisualization),
                        "{{REQUEST_COUNTRY_CODE}}" => GetRequestCountryCode(context),
                        "{{BODY_CLASS_ATTRIBUTE}}" => IsHomepageRequest(context) ? " class=\"home-page\"" : string.Empty,
                        "<!--AESTHETIC-SYSTEM-->" => string.Empty,
                        _ => slot.Value
                    });

                    if (championPortrait is not null)
                        bodyContent = HomepagePodiumAssets.PrioritizeStyles(bodyContent);

                    if (ShouldRemoveJoinGameButtons(path))
                    {
                        bodyContent = RemoveJoinGameButtons(bodyContent);
                    }

                    if (article is not null)
                        bodyContent = bodyContent.Replace("<!--HIGHLIGHT-ARTICLE-->", HighlightArticleHtml.Render(article), StringComparison.Ordinal);

                    if (nearMisses is not null)
                        bodyContent = bodyContent.Replace("<!--NEAR-MISSES-->", nearMisses, StringComparison.Ordinal);

                    context.Response.ContentType = "text/html";
                    context.Response.Headers["X-Robots-Tag"] = seo.Robots;
                    await WritePageAsync(context, bodyContent, rows);
                    return;
                }
            }

            // For all other requests, continue down the pipeline
            await _next(context);
        }

        private static async Task WritePageAsync(HttpContext context, string html, string? rows)
        {
            var response = context.Response;
            var slot = rows is null ? -1 : html.IndexOf(RenderedRowsSlot, StringComparison.Ordinal);
            if (slot < 0 || rows is null)
            {
                response.ContentLength = Encoding.UTF8.GetByteCount(html);
                if (!HttpMethods.IsHead(context.Request.Method))
                    await response.WriteAsync(html, context.RequestAborted);
                return;
            }

            // Encode the standings straight into the response. Joining the page
            // first would copy every row, even for a HEAD request.
            var start = html.AsMemory(0, slot);
            var end = html.AsMemory(slot + RenderedRowsSlot.Length);
            response.ContentLength = (long)Encoding.UTF8.GetByteCount(start.Span)
                + Encoding.UTF8.GetByteCount(rows) + Encoding.UTF8.GetByteCount(end.Span);
            if (HttpMethods.IsHead(context.Request.Method)) return;

            await response.StartAsync(context.RequestAborted);
            var writer = response.BodyWriter;
            Encoding.UTF8.GetBytes(start.Span, writer);
            Encoding.UTF8.GetBytes(rows, writer);
            Encoding.UTF8.GetBytes(end.Span, writer);
            await writer.FlushAsync(context.RequestAborted);
        }

        private static string? ResolveHtmlTemplatePath(string? path)
        {
            if (string.Equals(path, "/", StringComparison.Ordinal) || IsAthleteRoute(path))
            {
                return "index.html";
            }

            if (IsLeagueRoute(path) || IsFlagRoute(path))
            {
                return "leaderboard/leaderboard.html";
            }

            return path?.EndsWith(".html", StringComparison.OrdinalIgnoreCase) is true
                ? path.TrimStart('/')
                : null;
        }

        private string ApplyHeadAssets(string html, string path, bool hasNearMisses,
            SeoMeta seo, string paymentOffers, string structuredData)
        {
            var config = hasNearMisses
                ? new HeadAssetConfig(IncludeValidator: false,
                    ModulePaths: ["/js/misc.js", "/js/flags.js", "/js/leagueIcons.js", "/js/not-found.js"])
                : GetHeadAssetConfig(path);
            var optionalHeadScripts = BuildOptionalHeadScripts(config);
            var pageDataPrefetch = BuildPageDataPrefetch(path);
            var usesSharedPageData = pageDataPrefetch.Length > 0;
            var modulesBootstrap = BuildModulesBootstrap(config.ModulePaths, "modulesReady", usesSharedPageData);
            if (ShouldInjectAthleteDialogRuntime(path) && !IsPlayMenu(path) && !CalculatorPages.ContainsKey(seo.CanonicalPath))
            {
                var athleteDialogModulesBootstrap = BuildAthleteDialogModules(config, usesSharedPageData);
                modulesBootstrap = string.Join(
                    Environment.NewLine,
                    new[] { modulesBootstrap, athleteDialogModulesBootstrap }
                        .Where(value => !string.IsNullOrEmpty(value)));
            }

            // A cold profile may paint before the header script has arrived.
            // Let that first frame expose the live controls, even without a portrait.
            var earlyAthleteArrival = IsAthleteRoute(path)
                ? "addEventListener('pagereveal',e=>e.viewTransition?.types?.add('lwc-athlete-arrival'),{once:true});"
                : string.Empty;
            html += FormattableString.Invariant($"<meta name=\"lwc-season\" content=\"{SeasonFinalizerService.SeasonYear}\" data-closes-at=\"{SeasonFinalizerService.ClosesAtUtc:yyyy-MM-ddTHH:mm:ss.fffK}\" />");
            var title = EncodeMeta(BuildPreviewTitle(seo.OgTitle));
            var description = EncodeMeta(seo.OgDescription);
            var image = EncodeMeta(seo.OgImageUrl);
            return TemplateSlot().Replace(html, slot => slot.Value switch
            {
                "<!--PAYMENT-OFFERS-->" => paymentOffers,
                "{{MCP_URL}}" => PluginHost.McpUrl,
                "{{SEO_DESCRIPTION}}" => EncodeMeta(seo.Description),
                "{{SEO_ROBOTS}}" => EncodeMeta(seo.Robots),
                "{{SEO_CANONICAL_URL}}" => EncodeMeta(seo.CanonicalUrl),
                "{{SEO_OG_TITLE}}" => title,
                "{{SEO_OG_DESCRIPTION}}" => description,
                "{{SEO_OG_URL}}" => EncodeMeta(seo.OgUrl ?? seo.CanonicalUrl),
                "{{SEO_OG_IMAGE}}" => image,
                "{{SEO_OG_IMAGE_WIDTH}}" => seo.OgImageWidth.ToString(CultureInfo.InvariantCulture),
                "{{SEO_OG_IMAGE_HEIGHT}}" => seo.OgImageHeight.ToString(CultureInfo.InvariantCulture),
                "{{SEO_STRUCTURED_DATA}}" => structuredData,
                "{{EARLY_ATHLETE_ARRIVAL}}" => earlyAthleteArrival,
                "{{KEYBOARD_VIEWPORT}}" => config.ResizeForKeyboard ? ", interactive-widget=resizes-content" : string.Empty,
                "{{OPTIONAL_HEAD_SCRIPTS}}" => optionalHeadScripts,
                "{{SHARED_PAGE_DATA_ENABLED}}" => usesSharedPageData ? "true" : "false",
                "{{PAGE_DATA_PREFETCH}}" => pageDataPrefetch,
                "{{MODULES_BOOTSTRAP}}" => modulesBootstrap,
                _ => slot.Value
            });
        }

        private static string BuildPageDataPrefetch(string path)
        {
            var isHomepageTemplate = IsAthleteRoute(path)
                || path.Equals("/", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/index.html", StringComparison.OrdinalIgnoreCase);
            if (isHomepageTemplate)
            {
                return "window.getSharedAthletes().catch(() => {}); window.getSharedEvents().catch(() => {});";
            }

            return IsLeagueRoute(path) || IsFlagRoute(path)
                || path.ToLowerInvariant() is "/leaderboard/leaderboard.html"
                    or "/event-board/event-board.html" or "/event-board-embed.html" or "/misc-pages/stories.html"
                ? "window.getSharedAthletes().catch(() => {});"
                : string.Empty;
        }

        private static bool IsPlayMenu(string path) => path.Equals("/play/menu.html", StringComparison.OrdinalIgnoreCase);

        private string BuildAthleteDialogModules(HeadAssetConfig config, bool startDuringParsing) =>
            BuildModulesBootstrap(
                AthleteDialogModulePaths.Except(config.ModulePaths, StringComparer.OrdinalIgnoreCase).ToArray(),
                "athleteDialogModulesReady",
                startDuringParsing);

        private static bool ShouldInjectAthleteDialogRuntime(string? path)
        {
            return path?.ToLowerInvariant() switch
            {
                "/events" or
                "/event-board/event-board.html" or
                "/longevitymaxxing" or
                "/longevitymaxxing/longevitymaxxing.html" or
                "/about" or
                "/misc-pages/about.html" or
                "/history" or
                "/misc-pages/history.html" or
                "/pheno-age" or
                "/onboarding/pheno-age.html" or
                "/bortz-age" or
                "/onboarding/bortz-age.html" or
                "/play/menu.html" => true,
                _ => false
            };
        }

        private async ValueTask<string> ReadPageAsync(string name, string path, CancellationToken cancellationToken)
        {
            // Only retain known templates. A request path must never add an arbitrary cache key.
            if (PageTemplates.Contains(name))
                return await ReadTemplateAsync(path, cancellationToken, isPage: true);

            return PreparePageTitle(await File.ReadAllTextAsync(path, cancellationToken));
        }

        private ValueTask<string> ReadPartialFileAsync(string name, CancellationToken cancellationToken, string directory = "partials") =>
            ReadTemplateAsync(Path.Combine(_webRootPath, directory, name), cancellationToken);

        private async ValueTask<string> ReadTemplateAsync(string path, CancellationToken cancellationToken, bool isPage = false)
        {
            // Compare bytes even when an editor preserved timestamps. Only share
            // static markup, never versioned assets or request-specific content.
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, useAsync: true);
            var length = checked((int)stream.Length);
            using var buffer = MemoryPool<byte>.Shared.Rent(length);
            var content = buffer.Memory[..length];
            await stream.ReadExactlyAsync(content, cancellationToken);
            if (_templates.TryGetValue(path, out var template) && content.Span.SequenceEqual(template.Bytes))
                return template.Html;

            // The cache must own its bytes after the pooled buffer is returned.
            var bytes = content.ToArray();

            using var reader = new StreamReader(new MemoryStream(bytes, writable: false));
            var html = reader.ReadToEnd();
            if (isPage)
                html = PreparePageTitle(html);

            // Strip indentation once, before inserting versioned assets, search terms
            // or athlete data. Only these templates have no significant indentation.
            if (isPage ? path == Path.Combine(_webRootPath, "index.html")
                : Path.GetFileName(path) is "leaderboard-content.html" or "footer.html" or "home-preview.html"
                    or "event-board-content.html" or "homepage-merch.html" or "homepage-merch-carousel.html" or "guess-my-age.html" or "age-visualization.html")
                html = CompactStaticMarkup(html);
            _templates[path] = new(bytes, html);
            return html;
        }

        // Keep line breaks between words, attributes and script statements.
        private static string CompactStaticMarkup(string html) => Regex.Replace(html, @"(?m)^[ \t]+", string.Empty);

        private string GetBoardTemplate(BoardParts parts, bool dialogOnly, bool play)
        {
            // One entry per layout, keyed only by static partials. Version assets
            // and insert athlete data after choosing the template.
            var key = (dialogOnly, play);
            if (_boardTemplates.TryGetValue(key, out var cached) && cached.Parts == parts)
                return cached.Html;

            // PLAY opens the selected profile with guessing suppressed. Keep the
            // game available for an ordinary profile visit without starting it here.
            var guess = play ? $"<template id=\"playGuess\">{parts.GuessMyAge}</template>" : parts.GuessMyAge;
            var html = parts.Leaderboard.Replace("<!--AGE-VISUALIZATION-->", parts.AgeVisualization, StringComparison.Ordinal)
                .Replace("<!--GUESS-MY-AGE-->", guess, StringComparison.Ordinal);
            if (dialogOnly)
                html = BuildAthleteDialogRuntime(html);

            _boardTemplates[key] = (parts, html);
            return html;
        }

        private static string BuildAthleteDialogRuntime(string leaderboardContent)
        {
            if (!TryExtractMarkedRegion(leaderboardContent, LeaderboardStylesStartMarker, LeaderboardStylesEndMarker, out var styles) ||
                !TryExtractMarkedRegion(
                    leaderboardContent,
                    AthleteDialogStartMarker,
                    AthleteDialogEndMarker,
                    out var dialog) ||
                !TryExtractTail(
                    leaderboardContent,
                    LeaderboardRuntimeScriptsStartMarker,
                    out var runtimeScripts))
            {
                return string.Empty;
            }

            var runtimeContents = UseAthleteDialogStylesheets(styles + Environment.NewLine + dialog);

            return $@"<div id=""{AthleteDialogRuntimeId}""
     class=""athlete-dialog-runtime""
     data-athlete-dialog-only=""true""
     style=""--athlete-dialog-layer:10020"">
{runtimeContents}
</div>
{runtimeScripts}";
        }

        private static bool TryExtractMarkedRegion(string html, string startMarker, string endMarker, out string region)
        {
            var range = HtmlTemplateFields.MarkedRegion(html, startMarker, endMarker);
            region = range.HasValue ? html[range.Value].Trim() : string.Empty;
            return range.HasValue;
        }

        private static bool TryExtractTail(string html, string startMarker, out string tail)
        {
            tail = string.Empty;
            var start = html.IndexOf(startMarker, StringComparison.Ordinal);
            if (start < 0)
            {
                return false;
            }

            tail = html[(start + startMarker.Length)..].Trim();
            return !string.IsNullOrWhiteSpace(tail);
        }

        private static string UseAthleteDialogStylesheets(string html)
        {
            // Scoped variants are generated from the shared CSS at build time.
            // Keep them separate so host-page controls retain their own styles.
            foreach (var name in new[] { "LEADERBOARD_CONTENT", "GUESS_MY_AGE", "AGE_VISUALIZATION" })
                html = html.Replace("{{ASSET_" + name + "_CSS}}", "{{ASSET_ATHLETE_DIALOG_" + name + "_CSS}}", StringComparison.Ordinal);
            return html;
        }

        private static string PlaceAthleteDialog(string html)
        {
            if (html.Contains($"id=\"{AthleteDialogRuntimeId}\"", StringComparison.OrdinalIgnoreCase) ||
                html.Contains($"id='{AthleteDialogRuntimeId}'", StringComparison.OrdinalIgnoreCase))
            {
                return html;
            }

            var closingBodyIndex = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return closingBodyIndex < 0
                ? html
                : html.Insert(
                    closingBodyIndex,
                    $"{Environment.NewLine}<!--ATHLETE-DIALOG-RUNTIME-->{Environment.NewLine}");
        }

        private static QueryString StandingsQuery(IQueryCollection query, bool filters, bool ordering) =>
            QueryString.Create(query.Where(pair =>
                pair.Key is "source" or "redact" or "redacted" ||
                filters && pair.Key is ("view" or "filters" or "search" or "group") ||
                ordering && pair.Key is ("sort" or "dir" or "then" or "thenDir")));

        // Keep the header shortcut and both preview links usable before the directory loads.
        private static string ApplyHomeStandingsLinks(string html, IQueryCollection query, HomeStandings home)
        {
            var fields = new HtmlTemplateFields(html);
            if (home.Caption is not null)
                fields.Set("homeStandingsCount", home.Caption);

            // Match the destination before scripts run. A badge search needs the
            // client index, so its link gets a count only once results are known.
            var label = home.Filtered ? "View this leaderboard" : "View all athletes";
            var action = home.ActionCount is { } total ? $"{label} ({total})" : label;
            var description = home.Filtered ? action : $"{action} on the leaderboard";
            fields.Set("viewAllAthletesBtn", action.ToUpperInvariant());
            fields.Replace("aria-label=\"View all athletes on the leaderboard\"", $"aria-label=\"{description}\"");
            var selection = query.Count == 0 ? QueryString.Empty
                : StandingsQuery(query, filters: !home.Empty, ordering: !home.Empty);
            if (selection.HasValue)
            {
                var href = System.Net.WebUtility.HtmlEncode("/leaderboard" + selection);
                foreach (var link in new[] { "id=\"homeStandings\"", "id=\"viewAllAthletesBtn\"", "class=\"home-standings-link\"" })
                    fields.Replace($"{link} href=\"/leaderboard\"", $"{link} href=\"{href}\"");
            }
            return fields.Apply();
        }

        private readonly record struct HomeStandings(string? Caption, int? ActionCount, bool Filtered, bool Empty = false);

        private readonly record struct RenderedLeaderboard(
            string Html, string? Rows, string? ChampionPortrait, string LeagueTitle, HomeStandings Home);

        private RenderedLeaderboard ApplyPublicContent(string html, HttpContext context, PublicLeaderboardSelection? pageSelection, HtmlAssetPlaceholders assets)
        {
            var board = new RenderedLeaderboard(html, null, null, pageSelection?.LeagueTitle ?? "", default);
            try
            {
                var path = GetRequestCanonicalPath(context);
                var snapshot = GetPublicLeaderboardSnapshot(context);
                var asOf = snapshot.AsOf;
                var selection = pageSelection ?? (IsLeaderboardDocument(path)
                    ? snapshot.Select(IsAthleteRoute(path) ? "/" : path, context.Request.Query)
                    : null);
                if (selection is not null)
                {
                    // The controls and table precede the profile and scripts. Keep that
                    // larger tail out of each change to a column, label or filter.
                    var boundary = html.IndexOf(AthleteDialogStartMarker, StringComparison.Ordinal);
                    if (boundary < 0) boundary = html.Length;
                    var standings = RenderStandings(html[..boundary], context, path, snapshot, selection, assets);
                    html = string.Concat(standings.Html, html.AsSpan(boundary));
                    html = LeaderboardOrderingHtmlRenderer.ApplyCatalog(html, asOf);
                    board = standings with { Html = html };
                }

                if (TryResolveAthleteSlug(context, path, out var slug))
                {
                    // All profile fields live in the dialog. Leave the surrounding
                    // standings and other dialogs alone while populating those fields.
                    var dialog = HtmlTemplateFields.MarkedRegion(html, AthleteDialogStartMarker, AthleteDialogEndMarker) ?? Range.All;
                    var content = html[dialog];
                    var routeSlug = slug.Replace('_', '-');
                    var athlete = snapshot.Athletes.FirstOrDefault(a => a.Row.RouteSlug.Equals(routeSlug, StringComparison.OrdinalIgnoreCase));
                    if (athlete is not null)
                        content = context.Request.Query["guessmyage"].FirstOrDefault() == "1"
                            ? PublicProfileHtmlRenderer.RenderLoading(content, athlete.Row.RouteSlug)
                            : PublicProfileHtmlRenderer.Render(content, snapshot, athlete, asOf);
                    else if (snapshot.GetArchivedProfile(AthleteSlug.Normalize(slug)) is { } profile)
                        content = PublicProfileHtmlRenderer.RenderArchive(content, snapshot, profile, asOf);
                    board = board with { Html = string.Concat(html.AsSpan(..dialog.Start), content, html.AsSpan(dialog.End..)) };
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falling back to client rendering after public page rendering failed.");
            }
            return board;
        }

        private RenderedLeaderboard RenderStandings(string html, HttpContext context, string path,
            PublicLeaderboardSnapshot snapshot, PublicLeaderboardSelection selection, HtmlAssetPlaceholders assets)
        {
            string? championPortrait = null;
            string? rows = null;
            // Search rows still need the client badge index. Otherwise fill the
            // original controls and reserve one slot for the visible standings.
            var renderRows = ShouldRenderLeaderboardRows(context);
            var home = new HomeStandings(null, null, Filtered: !renderRows);
            var fields = new HtmlTemplateFields(html);
            if (renderRows && fields.SetSection("LEADERBOARD-TBODY-ROWS", selection.ByFlag ? "" : RenderedRowsSlot))
                fields.Replace(LeaderboardSkeletonTbodyOpenTag, $"<tbody {LeaderboardHtmlRenderer.ServerRenderedTbodyAttributes}>");
            LeaderboardOrderingHtmlRenderer.ApplyControls(fields, selection);
            if (selection.ByFlag)
            {
                // The browser builds the individual standings if the reader switches back.
                fields.Replace("<!--FLAG-LEADERBOARD-->", RenderedRowsSlot);
                fields.Replace("id=\"group-flags\"", "id=\"group-flags\" checked");
                fields.Replace("class=\"leaderboard\"", "class=\"leaderboard leaderboard--flags\"");
                fields.Replace("id=\"flag-filter-section\"", "id=\"flag-filter-section\" hidden");
                fields.Replace("placeholder=\"Search\"", "placeholder=\"Search flags or athletes\"");
                fields.Replace("aria-label=\"Search athletes\"", "aria-label=\"Search flags or athletes\"");
                fields.Replace(">Search athletes</label>", ">Search flags or athletes</label>");
                rows = "<!--FLAG-LEADERBOARD--><p class=\"flag-empty\" aria-busy=\"true\">Loading flags...</p>";
            }
            var explanation = selection.ByFlag ? FlagLeaderboard.Explanation(selection.View)
                : Regex.Match(html, $"<template id=\"ranking-copy-{Regex.Escape(selection.View)}\">(.*?)</template>", RegexOptions.Singleline).Groups[1].Value;
            if (explanation.Length > 0)
            {
                fields.Set("rankingExplanation", explanation);
                fields.Replace("class=\"ranking-explanation\"", "class=\"ranking-explanation is-visible\"");
            }
            var title = System.Net.WebUtility.HtmlEncode(selection.RailTitle);
            foreach (Match match in Regex.Matches(html, "(<span class=\"collapsed-title\"[^>]*>).*?(</span>)", RegexOptions.Singleline))
                fields.Replace(match, match.Groups[1].Value.TrimEnd('>') +
                    $" title=\"{title}\" aria-label=\"{title}\">" +
                    System.Net.WebUtility.HtmlEncode(selection.RailTitle.ToUpperInvariant()) + match.Groups[2].Value);
            var search = DecodeSharedSearchQuery(context.Request.Query["search"].ToString());
            if (selection.View != "ultimate")
            {
                fields.Replace("value=\"ultimate\" checked", "value=\"ultimate\"");
                fields.Replace($"value=\"{selection.View}\" aria-label=", $"value=\"{selection.View}\" checked aria-label=");
                fields.Replace($"name=\"agingClockView\" value=\"{selection.View}\"", $"name=\"agingClockView\" value=\"{selection.View}\" checked");
            }
            fields.Replace("id=\"athleteSearch\"", $"id=\"athleteSearch\" value=\"{System.Net.WebUtility.HtmlEncode(search)}\"");
            LeaderboardHtmlRenderer.ApplySelectionChips(fields, selection, search);
            if (selection.Flag is not null && (path == "/leaderboard" || IsFlagRoute(path) || IsLeagueRoute(path)))
                fields.Replace("<!--FLAG-STANDING-->", FlagLeaderboardHtmlRenderer.RenderStanding(selection, context.Request.Query,
                    assets.Replace(FlagLeaderboardHtmlRenderer.DefaultPortrait)));
            fields.Replace("<!--LEADERBOARD-ARCHIVES-->", LeaderboardHtmlRenderer.RenderArchives(snapshot.Archives, selection));

            if (renderRows)
            {
                var table = selection.Snapshot;
                var isPreview = path is "/" or "/contribute" || IsAthleteRoute(path);
                var total = selection.ByFlag ? selection.FlagTeams.Count : table.Rows.Count;
                var unit = selection.ByFlag ? "flag" : "athlete";
                var count = selection.Archives.Count > 0
                    ? (total > 0 ? $"{total} ranked · " : "") + $"{selection.Archives.Count} disqualified"
                    : $"{total} {unit}{(total == 1 ? "" : "s")}";
                fields.Set("leaderboardResultCount", count);
                fields.Show("leaderboardSelectionSummary");
                // Clear all stays on this board and keeps its column order.
                var resetHref = total == 0
                    ? (isPreview ? "/" : "/leaderboard") + StandingsQuery(context.Request.Query, filters: false, ordering: true)
                    : "/leaderboard";
                if (isPreview)
                {
                    var matches = total + selection.Archives.Count;
                    home = new HomeStandings(
                        total > 0 && selection.Archives.Count == 0 ? count : null,
                        matches > 0 ? matches : snapshot.Athletes.Count,
                        Filtered: matches > 0 && !selection.IsDefault, Empty: matches == 0);
                    var visible = table.Rows.Take(10).ToList();
                    var podium = selection.IsDefault ? table : snapshot.Select("/", QueryCollection.Empty).Snapshot;
                    if (path == "/" && IsHomepageRequest(context) && selection.IsDefault &&
                        podium.Rows.FirstOrDefault()?.LeaderboardThumbnailUrl is { Length: > 0 } portrait)
                        championPortrait = portrait;
                    fields.SetSection("LEADERBOARD-PODIUM", LeaderboardHtmlRenderer.RenderPodium(podium, visible.Select(r => r.Slug).ToHashSet(), snapshot.Athletes));
                    var podiumDisplay = selection.IsDefault ? "flex" : "none";
                    fields.Replace("class=\"podium\" aria-busy=\"true\" style=\"display:none;\"", $"class=\"podium\" data-server-rendered=\"true\" aria-busy=\"false\" style=\"display:{podiumDisplay};\"");
                    table = new LeaderboardSnapshot(selection.IsDefault ? visible.Skip(3).ToList() : visible);
                }
                var archivesOnly = table.Rows.Count == 0 && selection.Archives.Count > 0;
                if (archivesOnly)
                    fields.Replace("id=\"leaderboardColumns\"", "id=\"leaderboardColumns\" hidden");
                if (selection.ByFlag)
                {
                    var logo = assets.Replace(FlagLeaderboardHtmlRenderer.DefaultPortrait);
                    rows = FlagLeaderboardHtmlRenderer.Render(selection.FlagTeams, selection.View == "ultimate", isPreview ? 10 : null, logo, resetHref);
                }
                else
                    rows = archivesOnly ? "" : RenderLeaderboardRows(table, selection, isPreview, resetHref);
                // Keep the existing "loaded" signal reserved for the fully
                // initialized controls, even though the rows are readable now.
                fields.Set("leaderboardStatus", "Leaderboard available.");
            }

            return new(fields.Apply(), rows, championPortrait, selection.LeagueTitle, home);
        }

        private PublicLeaderboardSnapshot GetPublicLeaderboardSnapshot(HttpContext context)
        {
            const string key = "Lwc.PublicLeaderboardSnapshot";
            if (context.Items[key] is PublicLeaderboardSnapshot snapshot) return snapshot;
            snapshot = athleteSnapshots.GetPublicLeaderboard();
            context.Items[key] = snapshot;
            return snapshot;
        }

        private static string DecodeSharedSearchQuery(string query)
        {
            // Match the client's extra decodeURIComponent layer, including its
            // whole-query fallback for malformed escapes or invalid UTF-8.
            if (Regex.IsMatch(query, @"%(?![0-9a-fA-F]{2})")) return query;
            try
            {
                foreach (Match sequence in Regex.Matches(query, @"(?:%[0-9a-fA-F]{2})+"))
                    SharedSearchUtf8.GetCharCount(Convert.FromHexString(sequence.Value.Replace("%", "", StringComparison.Ordinal)));
                return Uri.UnescapeDataString(query);
            }
            catch (DecoderFallbackException)
            {
                return query;
            }
        }

        private sealed record DefaultRows(IReadOnlyList<LeaderboardSnapshotRow> Field, string Html);
        private DefaultRows? _defaultRows;

        private string RenderLeaderboardRows(LeaderboardSnapshot table, PublicLeaderboardSelection selection, bool isPreview, string resetHref)
        {
            if (isPreview || !selection.IsDefault)
                return LeaderboardHtmlRenderer.RenderRows(table, selection.MetricLabel, selection.View == "ultimate",
                    selection.DisplayOrdering, scoreField: selection.Snapshot, resetHref: resetHref);

            // Only the complete Ultimate field shares a row list across requests.
            // Its identity changes on every publication and at the UTC day boundary.
            var current = Volatile.Read(ref _defaultRows);
            if (ReferenceEquals(current?.Field, table.Rows)) return current.Html;
            var html = LeaderboardHtmlRenderer.RenderRows(table, selection.MetricLabel, scoreField: table);
            Volatile.Write(ref _defaultRows, new DefaultRows(table.Rows, html));
            return html;
        }

        private static bool IsLeaderboardDocument(string path)
            => path is "/" or "/contribute" || IsAthleteRoute(path)
               || path.Equals("/leaderboard", StringComparison.OrdinalIgnoreCase)
               || IsLeagueRoute(path) || IsFlagRoute(path);

        private static bool ShouldRenderLeaderboardRows(HttpContext context)
        {
            var canonicalPath = GetRequestCanonicalPath(context);
            // Search includes dynamically computed badge text. Preserve its
            // existing loading state until that complete search index is ready.
            // Tracking parameters have no bearing on the displayed content.
            return IsLeaderboardDocument(canonicalPath) &&
                   string.IsNullOrWhiteSpace(context.Request.Query["search"]);
        }

        private static string GetRequestCountryCode(HttpContext context)
        {
            var countryCode = context.Request.Headers["CF-IPCountry"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(countryCode))
            {
                return string.Empty;
            }

            countryCode = countryCode.Trim().ToUpperInvariant();
            return countryCode.Length == 2 && countryCode.All(static c => c is >= 'A' and <= 'Z')
                ? countryCode
                : string.Empty;
        }

        private static bool IsHomepageRequest(HttpContext context)
            => GetRequestCanonicalPath(context) is "/" or "/contribute"
               && !context.Request.Query.ContainsKey("athlete")
               && !context.Request.Query.ContainsKey("filters")
               && !context.Request.Query.ContainsKey("search")
               && !context.Request.Query.ContainsKey("view")
               && !context.Request.Query.ContainsKey("group")
               && !context.Request.Query.ContainsKey("sort");

        private static string RemoveHeaderTagline(string html)
            => Regex.Replace(
                html,
                @"\s*<span class=""tagline"">\s*longevity leaderboards\s*</span>",
                string.Empty,
                RegexOptions.IgnoreCase);

        private static string ResolveWebRootPath(IWebHostEnvironment environment)
        {
            if (!string.IsNullOrWhiteSpace(environment.WebRootPath) && Directory.Exists(environment.WebRootPath))
                return environment.WebRootPath;

            return Path.Combine(environment.ContentRootPath, "wwwroot");
        }

        private string InjectSharedHeadAssets(string html, bool hasHomepagePodium, bool play)
        {
            var headEnd = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            if (headEnd < 0) return html;

            // On the populated homepage, Chrome must discover the title's styles before
            // the startup script lets the parser open the body and compete for bandwidth.
            var startup = hasHomepagePodium
                ? html.IndexOf("<script id=\"homepage-startup\">", 0, headEnd, StringComparison.Ordinal)
                : -1;
            var assets = PortraitAssets() + TouchAssets() + PointerAssets() + AestheticAssets(play)
                + DepthAssets() + (play ? "" : ImageViewerAssets() + DisclosureAssets());
            return html.Insert(startup >= 0 ? startup : headEnd, assets);
        }

        private string AestheticAssets(bool play)
        {
            // Shared interaction and type styles precede the palette, dark
            // lighting and the final depth scale. Component states retain priority.
            // The layout system closes the group so every page shares its column.
            return $"<script src=\"{_assetVersionProvider.AppendVersion("/js/motion.js")}\" defer></script>{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/motion.css")}\">{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/empty-state.css")}\">{Environment.NewLine}"
                + $"<script src=\"{_assetVersionProvider.AppendVersion("/js/empty-state.js")}\" defer></script>{Environment.NewLine}"
                + $"<script src=\"{_assetVersionProvider.AppendVersion("/js/form-controls.js")}\" defer></script>{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/form-controls.css")}\">{Environment.NewLine}"
                + (play ? "" : ShareAssets() + ChartAssets())
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/type-system.css")}\">{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/aesthetic-system.css")}\">{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/dark-system.css")}\">{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/layout-system.css")}\">{Environment.NewLine}"
                + $"<script src=\"{_assetVersionProvider.AppendVersion("/js/layout-system.js")}\" defer></script>{Environment.NewLine}";
        }

        private string ShareAssets() =>
            $"<script src=\"{_assetVersionProvider.AppendVersion("/js/share-sheet.js")}\" defer></script>{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/share-sheet.css")}\">{Environment.NewLine}";

        private string ChartAssets() =>
            $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/charts.css")}\">{Environment.NewLine}"
                + $"<script src=\"{_assetVersionProvider.AppendVersion("/js/charts.js")}\" defer></script>{Environment.NewLine}";

        // The touch layer goes in ahead of motion and the aesthetic system, which keep the final say.
        private string TouchAssets()
        {
            return $"<script src=\"{_assetVersionProvider.AppendVersion("/js/touch.js")}\" defer></script>{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/touch.css")}\">{Environment.NewLine}";
        }

        // Pointer behavior follows touch; the surface systems retain their
        // page-specific focus and control treatments later in the cascade.
        private string PointerAssets()
        {
            return $"<script src=\"{_assetVersionProvider.AppendVersion("/js/pointer.js")}\" defer></script>{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/pointer.css")}\">{Environment.NewLine}";
        }

        // Surface and depth tokens follow the palette; components retain their
        // semantic colours, focus indicators and transition ownership.
        private string DepthAssets()
        {
            return $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/depth-system.css")}\">{Environment.NewLine}"
                + $"<script src=\"{_assetVersionProvider.AppendVersion("/js/depth-system.js")}\" defer></script>{Environment.NewLine}";
        }

        // Pictures open into one shared viewer: flight from the page, zoom, pan, swipe and dismiss.
        private string ImageViewerAssets()
        {
            return $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/image-viewer.css")}\">{Environment.NewLine}"
                + $"<script src=\"{_assetVersionProvider.AppendVersion("/js/image-viewer.js")}\" defer></script>{Environment.NewLine}";
        }

        // Everything that opens and closes (details, reveal-more toggles, flag
        // rosters) shares one motion and marker; it loads after the surface systems.
        private string DisclosureAssets()
        {
            return $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/disclosure.css")}\">{Environment.NewLine}"
                + $"<script src=\"{_assetVersionProvider.AppendVersion("/js/disclosure.js")}\" defer></script>{Environment.NewLine}";
        }

        // Athlete portraits share one frame, loading, fallback and motion treatment on every page.
        private string PortraitAssets()
        {
            return $"<script src=\"{_assetVersionProvider.AppendVersion("/js/portrait-system.js")}\" defer></script>{Environment.NewLine}"
                + $"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/portrait-system.css")}\">{Environment.NewLine}";
        }

        private string BuildOptionalHeadScripts(HeadAssetConfig config)
        {
            var sb = new StringBuilder();

            if (config.IncludeValidator)
            {
                sb.AppendLine($"<script src=\"{_assetVersionProvider.AppendVersion("/js/validator.min.js")}\" defer></script>");
            }

            if (config.IncludeSiteStatisticsTracking)
            {
                sb.AppendLine($"<script src=\"{_assetVersionProvider.AppendVersion("/js/site-statistics-tracking.js")}\" defer></script>");
            }

            foreach (var path in config.BlockingScriptPaths ?? Array.Empty<string>())
            {
                sb.AppendLine($"<script src=\"{_assetVersionProvider.AppendVersion(path)}\"></script>");
            }

            if (config.ModulePaths.Contains("/js/play-athlete-flow.js"))
            {
                sb.AppendLine($"<link rel=\"stylesheet\" href=\"{_assetVersionProvider.AppendVersion("/css/play-athlete-flow.css")}\">");
            }
            return sb.ToString().TrimEnd();
        }

        private string BuildModulesBootstrap(
            IReadOnlyList<string> modulePaths,
            string readinessProperty,
            bool startDuringParsing)
        {
            if (modulePaths.Count == 0)
            {
                return string.Empty;
            }

            // Keep the generated bootstrap compact: shared imports appear in
            // every document, including the embedded athlete-dialog runtime.
            var imports = string.Join(
                ",",
                modulePaths.Select(path => $"import(`{_assetVersionProvider.AppendVersion(path)}`)"));
            var scriptAttributes = startDuringParsing ? string.Empty : " type=\"module\"";
            return $"<script{scriptAttributes}>window.{readinessProperty} = Promise.all([{imports}]);"
                + $"window.{readinessProperty}.catch(() => {{}});</script>";
        }

        private static HeadAssetConfig GetHeadAssetConfig(string path)
        {
            if (IsLeagueRoute(path) || IsFlagRoute(path) || IsAthleteRoute(path))
            {
                return new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/leagueIcons.js",
                        "/js/pheno-age.js",
                        "/js/bortz-age.js",
                        "/js/badges.js",
                        "/js/age-visualization.js"
                    ],
                    IncludeSiteStatisticsTracking: true);
            }

            return path.ToLowerInvariant() switch
            {
                "/" or "/index.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/leagueIcons.js",
                        "/js/pheno-age.js",
                        "/js/bortz-age.js",
                        "/js/badges.js",
                        "/js/age-visualization.js"
                    ],
                    IncludeSiteStatisticsTracking: true),
                "/leaderboard/leaderboard.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/leagueIcons.js",
                        "/js/pheno-age.js",
                        "/js/bortz-age.js",
                        "/js/badges.js",
                        "/js/age-visualization.js"
                    ],
                    IncludeSiteStatisticsTracking: true),
                "/event-board/event-board.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/leagueIcons.js",
                        "/js/badges.js"
                    ],
                    IncludeSiteStatisticsTracking: true),
                "/event-board-embed.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/leagueIcons.js",
                        "/js/badges.js"
                    ]),
                "/play/menu.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/play-athlete-flow.js",
                        "/js/misc.js",
                        "/js/badges.js",
                        "/js/athlete-status.js",
                        "/js/pro-discounts.js",
                        "/js/play-menu.js"
                    ],
                    BlockingScriptPaths: ["/js/flow-action-dock.js"]),
                "/play/edit-profile.html" => new HeadAssetConfig(
                    IncludeValidator: true,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/leagueIcons.js"
                    ],
                    BlockingScriptPaths: ["/js/flow-action-dock.js"]),
                "/play/proof-upload.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/proof-helpers.js"
                    ],
                    BlockingScriptPaths: ["/js/flow-action-dock.js"]),
                "/onboarding/pheno-age.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/pheno-age.js",
                        "/js/bortz-age.js",
                        "/js/bioage-rank-preview.js"
                    ],
                    BlockingScriptPaths: ["/js/flow-action-dock.js", "/js/bioage-flow.js"]),
                "/onboarding/bortz-age.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/athlete-status.js",
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/pheno-age.js",
                        "/js/bortz-age.js",
                        "/js/bioage-rank-preview.js",
                        "/js/pro-discounts.js"
                    ],
                    BlockingScriptPaths: ["/js/flow-action-dock.js", "/js/bioage-flow.js"]),
                "/onboarding/convergence.html" => new HeadAssetConfig(
                    IncludeValidator: true,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/flags.js",
                        "/js/leagueIcons.js",
                        "/js/pheno-age.js",
                        "/js/bortz-age.js",
                        "/js/bioage-rank-preview.js",
                        "/js/proof-helpers.js"
                    ],
                    BlockingScriptPaths: ["/js/flow-action-dock.js"]),
                "/onboarding/application-review.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths: ["/js/misc.js"],
                    BlockingScriptPaths: ["/js/flow-action-dock.js"]),
                "/onboarding/join-game.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/pro-discounts.js"
                    ],
                    BlockingScriptPaths: ["/js/flow-action-dock.js"]),
                "/longevitymaxxing" or "/longevitymaxxing/longevitymaxxing.html" => new HeadAssetConfig(
                    IncludeValidator: false,
                    ModulePaths:
                    [
                        "/js/misc.js",
                        "/js/pheno-age.js",
                        "/js/bortz-age.js"
                    ],
                    ResizeForKeyboard: true),
                _ => HeadAssetConfig.Empty
            };
        }

        private SeoMeta GetSeoMeta(HttpContext context)
        {
            if (context.Items[typeof(HighlightArticle)] is HighlightArticle article)
                return new SeoMeta(article.Path, article.Description, "index, follow", SiteBaseUrl + article.Path,
                    BuildPreviewTitle(article.Title), article.Title, article.Description,
                    highlightImages.BuildVersionedImageUrl(SiteBaseUrl, article)
                        ?? BuildPageOgImageUrl("events", BuildDefaultOgImageUrl()));

            var requestPath = GetRequestCanonicalPath(context);
            // Receipt links published before /contribute existed already carry this tag.
            // Keep their contribution preview without changing ordinary homepage shares.
            if (IsHomepageRequest(context) &&
                context.Request.Query["utm_content"].ToString().StartsWith("donation-", StringComparison.Ordinal))
                requestPath = "/contribute";
            var baseSeo = GetBaseSeoMeta(requestPath);

            if (context.Items[typeof(SharedHighlight)] is SharedHighlight shared)
                return baseSeo with
                {
                    PageTitle = BuildPreviewTitle(shared.Headline),
                    Description = shared.Headline + " · " + shared.Description,
                    OgTitle = shared.Headline,
                    OgDescription = shared.Description,
                    OgUrl = SiteBaseUrl + shared.Path,
                    OgImageUrl = (shared.Group is null
                        ? highlightImages.BuildVersionedImageUrl(SiteBaseUrl, shared)
                        : badgeImages.BuildVersionedImageUrl(SiteBaseUrl, shared)) ?? baseSeo.OgImageUrl
                };

            // Only the empty calculator is a search destination. Query strings can contain
            // dates of birth, laboratory results, or instructions for an existing athlete's flow.
            if (CalculatorPages.ContainsKey(baseSeo.CanonicalPath) && context.Request.QueryString.HasValue)
            {
                // A shared result carries only its outcome, so its preview can show it.
                var resultCards = context.RequestServices.GetService<BioageResultOgImageService>();
                var query = context.Request.Query;
                if (!query.ContainsKey("update") && !query.ContainsKey("fake")
                    && resultCards is { IsConfigured: true } && BioageResultCard.TryRead(baseSeo.CanonicalPath, query, out var result))
                    return baseSeo with
                    {
                        Robots = "noindex, nofollow",
                        OgTitle = result.Title,
                        OgImageUrl = resultCards.ImageUrl(SiteBaseUrl, result),
                        OgUrl = SiteBaseUrl + result.Path,
                        SharedResult = result
                    };
                return baseSeo with { Robots = "noindex, nofollow" };
            }

            if (TryGetAthleteSeoMeta(context, baseSeo, out var athleteSeo))
            {
                return athleteSeo;
            }

            return baseSeo;
        }

        private SeoMeta GetBaseSeoMeta(string requestPath)
        {
            var canonicalPath = RouteCanonicalization.GetCanonicalPath(requestPath);
            var canonicalUrl = $"{SiteBaseUrl}{canonicalPath}";
            var defaultOgImage = BuildDefaultOgImageUrl();
            const string noCardDescription = "";

            if (CalculatorPages.TryGetValue(canonicalPath, out var calculator))
            {
                var title = $"{calculator.Name} | Longevity World Cup";
                return new SeoMeta(canonicalPath, calculator.Description, "index, follow",
                    canonicalUrl, title, title, noCardDescription,
                    BuildPageOgImageUrl(canonicalPath.TrimStart('/'), defaultOgImage));
            }

            return canonicalPath switch
            {
                "/contribute" => new SeoMeta(
                    canonicalPath,
                    "90% of Bitcoin donations fund the prize pool for Longevity World Cup champions.",
                    "index, follow",
                    canonicalUrl,
                    "Contribute | Longevity World Cup",
                    "Contribute",
                    noCardDescription,
                    BuildOgImageUrl("/assets/contribute-preview.png"),
                    985,
                    538
                ),
                "/" => new SeoMeta(
                    canonicalPath,
                    "Reverse your biological age and climb the Longevity World Cup leaderboard. Compare pheno age and bortz age results in a global anti-aging competition.",
                    "index, follow",
                    canonicalUrl,
                    "Longevity World Cup | Reverse Your Biological Age",
                    "Longevity World Cup",
                    noCardDescription,
                    BuildPageOgImageUrl("home", defaultOgImage)
                ),
                "/leaderboard" => new SeoMeta(
                    canonicalPath,
                    "View the Longevity World Cup leaderboard for verified biological age reduction rankings across athletes, leagues, and categories.",
                    "index, follow",
                    canonicalUrl,
                    "Leaderboard | Longevity World Cup",
                    "Leaderboard",
                    noCardDescription,
                    defaultOgImage
                ),
                "/longevitymaxxing" => new SeoMeta(
                    canonicalPath,
                    "Join the Longevitymaxxing Challenge, an ongoing Lifestyle challenge for daily momentum across sleep, exercise, nutrition, and vices.",
                    "index, follow",
                    canonicalUrl,
                    "Longevitymaxxing Challenge | Longevity World Cup",
                    "Longevitymaxxing Challenge",
                    noCardDescription,
                    BuildPageOgImageUrl("longevitymaxxing", defaultOgImage)
                ),
                "/events" => new SeoMeta(
                    canonicalPath,
                    "Track Longevity World Cup highlights, announcements, and major milestones from the current season.",
                    "index, follow",
                    canonicalUrl,
                    "Highlights | Longevity World Cup",
                    "Highlights",
                    noCardDescription,
                    BuildPageOgImageUrl("events", defaultOgImage)
                ),
                "/stories" => new SeoMeta(
                    canonicalPath,
                    "Watch, listen to and read stories by, with and about Longevity World Cup athletes.",
                    "index, follow",
                    canonicalUrl,
                    "Athlete media | Longevity World Cup",
                    "Athlete media",
                    noCardDescription,
                    defaultOgImage
                ),
                "/media" => new SeoMeta(
                    canonicalPath,
                    "Download official Longevity World Cup media assets, logos, and press materials.",
                    "index, follow",
                    canonicalUrl,
                    "Media Kit | Longevity World Cup",
                    "Media Kit",
                    noCardDescription,
                    BuildPageOgImageUrl("media", defaultOgImage)
                ),
                "/about" => new SeoMeta(
                    canonicalPath,
                    "Learn why Longevity World Cup is an open competition where longevity athletes rank by biomarker-based biological age reduction.",
                    "index, follow",
                    canonicalUrl,
                    "About Longevity World Cup",
                    "About",
                    noCardDescription,
                    BuildPageOgImageUrl("about", defaultOgImage)
                ),
                "/history" => new SeoMeta(
                    canonicalPath,
                    "Read the history of longevity as a sport, from early biological age leaderboards to the Longevity World Cup.",
                    "index, follow",
                    canonicalUrl,
                    "History of Longevity as a Sport | Longevity World Cup",
                    "History",
                    noCardDescription,
                    BuildPageOgImageUrl("history", defaultOgImage)
                ),
                "/ruleset" => new SeoMeta(
                    canonicalPath,
                    "Review the Longevity World Cup ruleset for seasons, tracks, rankings, valid submissions, prizes, and payouts.",
                    "index, follow",
                    canonicalUrl,
                    "Ruleset | Longevity World Cup",
                    "Ruleset",
                    noCardDescription,
                    BuildPageOgImageUrl("ruleset", defaultOgImage)
                ),
                "/rejuvenation-olympics" => new SeoMeta(
                    canonicalPath,
                    "Rejuvenation Olympics is closing. Keep competing at Longevity World Cup with blood-test rankings, progress tracking and Bitcoin prizes for Pro athletes.",
                    "index, follow",
                    canonicalUrl,
                    "Coming from the Rejuvenation Olympics? | Longevity World Cup",
                    "Coming from the Rejuvenation Olympics? | Longevity World Cup",
                    "Keep competing at Longevity World Cup. Submit your bloodwork, compare your biological age and track your progress.",
                    BuildPageOgImageUrl("rejuvenation-olympics", defaultOgImage)
                ),
                "/privacy" => new SeoMeta(
                    canonicalPath,
                    "Privacy policy for Longevity World Cup website operations and social publishing integrations.",
                    "index, follow",
                    canonicalUrl,
                    "Privacy Policy | Longevity World Cup",
                    "Privacy Policy",
                    noCardDescription,
                    defaultOgImage
                ),
                "/plugin/support" => new SeoMeta(
                    canonicalPath,
                    "Send questions, corrections and data requests about Longevity World Cup for ChatGPT.",
                    "index, follow",
                    canonicalUrl,
                    "Plugin support | Longevity World Cup",
                    "Plugin support",
                    noCardDescription,
                    defaultOgImage
                ),
                "/plugin/terms" => new SeoMeta(
                    canonicalPath,
                    "Terms for using Longevity World Cup for ChatGPT.",
                    "index, follow",
                    canonicalUrl,
                    "Plugin terms | Longevity World Cup",
                    "Plugin terms",
                    noCardDescription,
                    defaultOgImage
                ),
                "/swagger/index.html" => new SeoMeta(
                    canonicalPath,
                    "Public no-auth JSON endpoints for Longevity World Cup athlete, Event, field, biological aging clock calculation, and rank-preview data.",
                    "index, follow",
                    canonicalUrl,
                    "Longevity World Cup Public API",
                    "Longevity World Cup Public API",
                    noCardDescription,
                    defaultOgImage
                ),
                _ => new SeoMeta(
                    canonicalPath,
                    "Longevity World Cup member page.",
                    "noindex, nofollow",
                    canonicalUrl,
                    GetNonIndexablePageTitle(canonicalPath),
                    GetNonIndexablePageTitle(canonicalPath),
                    noCardDescription,
                    defaultOgImage
                )
            };
        }

        private static string GetNonIndexablePageTitle(string canonicalPath)
        {
            return NonIndexablePageTitles.TryGetValue(canonicalPath, out var title)
                ? title
                : "Longevity World Cup";
        }

        private static string GetRequestCanonicalPath(HttpContext context)
        {
            return context.Items.TryGetValue(RouteCanonicalization.CanonicalPathItemKey, out var value) &&
                   value is string canonicalPath &&
                   !string.IsNullOrWhiteSpace(canonicalPath)
                ? canonicalPath
                : RouteCanonicalization.GetCanonicalPath(context.Request.Path.Value);
        }

        private string BuildDefaultOgImageUrl()
        {
            return BuildOgImageUrl(DefaultOgImagePath);
        }

        private string BuildPageOgImageUrl(string pageSlug, string fallbackUrl)
        {
            return _pageOgImages.IsConfigured && _pageOgImages.TryGetCurrentPayload(pageSlug, out var payload)
                ? _pageOgImages.BuildVersionedImageUrl(SiteBaseUrl, payload)
                : fallbackUrl;
        }

        private string BuildOgImageUrl(string assetPath)
        {
            return $"{SiteBaseUrl}{_assetVersionProvider.AppendVersion(assetPath)}";
        }

        private static string PreparePageTitle(string html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return html;
            }

            const string titleOpen = "<title>";
            const string titleClose = "</title>";
            // Insert the encoded title with the other values, so a name like
            // {{MCP_URL}} is never interpreted as a second template.
            const string replacement = "<title>{{SEO_PAGE_TITLE}}</title>";

            var start = html.IndexOf(titleOpen, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                var headClose = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                if (headClose >= 0)
                {
                    return html.Insert(headClose, $"    {replacement}{Environment.NewLine}");
                }

                return html;
            }

            var end = html.IndexOf(titleClose, start, StringComparison.OrdinalIgnoreCase);
            if (end < 0)
            {
                return html;
            }

            end += titleClose.Length;
            return string.Concat(html.AsSpan(0, start), replacement, html.AsSpan(end));
        }

        private static string RemoveJoinGameButtons(string html)
        {
            return Regex.Replace(
                html,
                @"\s*<button\b(?=[^>]*\bclass\s*=\s*[""'][^""']*\bjoin-game\b)[\s\S]*?</button>",
                "",
                RegexOptions.IgnoreCase);
        }

        private static bool ShouldRemoveJoinGameButtons(string? path)
        {
            var normalizedPath = RouteCanonicalization.NormalizePath(path);

            return normalizedPath.Equals("/play", StringComparison.OrdinalIgnoreCase)
                || normalizedPath.StartsWith("/play/", StringComparison.OrdinalIgnoreCase)
                || normalizedPath.Contains("/join-game", StringComparison.OrdinalIgnoreCase);
        }

        // Share the public route and emblem catalogs. No referrer, search or ranking data
        // goes into the document, and the browser never needs to probe a return URL.
        private static string RulesetBoards(IEnumerable<FlagRouteInfo> flags)
        {
            var boards = LeaderboardViewCatalog.Views.ToDictionary(view => view.HtmlPath, view =>
                new[] { view.Name, LeagueEmblem.Glyph(PublicLeaderboardSnapshot.LeagueFilters.GetValueOrDefault(view.Slug, "")) });
            foreach (var flag in flags)
                boards[flag.Path] = [flag.Name + " League", "fa-flag"];
            return EncodeMeta(JsonSerializer.Serialize(boards));
        }

        private static string EncodeMeta(string value)
        {
            return System.Net.WebUtility.HtmlEncode(value ?? string.Empty);
        }

        private static string BuildPreviewTitle(string value)
        {
            var title = (value ?? string.Empty).Trim();
            if (title.Contains("Longevity World Cup", StringComparison.OrdinalIgnoreCase))
            {
                return title;
            }

            return string.IsNullOrWhiteSpace(title)
                ? "Longevity World Cup"
                : $"{title} | Longevity World Cup";
        }

        private bool TryGetAthleteSeoMeta(HttpContext context, SeoMeta baseSeo, out SeoMeta seo)
        {
            seo = baseSeo;
            if (!TryResolveAthleteSlug(context, baseSeo.CanonicalPath, out var rawSlug))
            {
                return false;
            }

            var rawContext = context.Request.Query.TryGetValue("ctx", out var ctxQuery)
                ? ctxQuery.ToString()
                : null;
            if (!_athleteOgImages.IsConfigured)
                return false;

            // An athlete can lose eligibility for a shared ranking while the profile stays public.
            // Use the current profile card without changing the fallback page's indexing policy.
            var field = GetPublicLeaderboardSnapshot(context);
            var hasRequestedCard = _athleteOgImages.TryGetCurrentPayload(field, rawSlug, rawContext, out var payload);
            if (!hasRequestedCard && (string.IsNullOrWhiteSpace(rawContext) || !_athleteOgImages.TryGetCurrentPayload(field, rawSlug, null, out payload)))
                return false;

            var canonicalPath = $"/athlete/{payload.RouteSlug}";
            var canonicalUrl = $"{SiteBaseUrl}{canonicalPath}";
            var title = payload.Disqualified
                ? $"{payload.Name} | Disqualified"
                : $"{payload.Name} | #{payload.Rank} {payload.LeagueName}";
            var ogImageUrl = _athleteOgImages.BuildVersionedImageUrl(SiteBaseUrl, payload);

            seo = new SeoMeta(
                canonicalPath,
                payload.Description,
                hasRequestedCard ? "index, follow" : baseSeo.Robots,
                canonicalUrl,
                title,
                payload.Disqualified ? title : payload.Name,
                payload.Disqualified ? payload.Description : "",
                ogImageUrl
            ) { BreadcrumbLabel = payload.Name };

            return true;
        }

        private SeoMeta? GetLeaderboardSeoMeta(HttpContext context, PublicLeaderboardSelection selection)
        {
            var path = GetRequestCanonicalPath(context);
            // Named routes keep their document identity even when a query changes the displayed list.
            if (IsFlagRoute(path))
            {
                return GetPublicLeaderboardSnapshot(context).TryResolveFlag(path["/flag/".Length..], out var flag)
                    ? GetFlagSeoMeta(flag) : null;
            }

            var slug = selection.View;
            if (IsLeagueRoute(path))
                slug = path["/league/".Length..];
            else if (selection.View == "ultimate")
            {
                // A combination has no dedicated page. Choosing its first filter made the
                // canonical depend on filter order, even when the rendered rankings were identical.
                if (selection.ActiveFilters is [var filter])
                {
                    if (selection.Flag is { } selectedFlag)
                        return GetFlagSeoMeta(selectedFlag);
                    if (LeagueOgImageService.TryNormalizeLeagueSlug(filter.Value, out var leagueSlug))
                        slug = leagueSlug;
                }
                else if (path == "/" && selection.ActiveFilters.Count == 0 && !RequestsUltimateLeague(context.Request.Query))
                    return null;
            }

            if (LeaderboardViewCatalog.Find(slug) is not { } league)
                return null;

            var canonicalUrl = SiteBaseUrl + league.HtmlPath;
            if (LeaderboardViewSeoBySlug.TryGetValue(slug, out var viewSeo))
                return new SeoMeta(league.HtmlPath, viewSeo.Description, "index, follow", canonicalUrl,
                    viewSeo.Title, viewSeo.Title.Replace(" | Longevity World Cup", "", StringComparison.Ordinal),
                    "", BuildPageOgImageUrl($"view-{slug}", BuildDefaultOgImageUrl())) { BreadcrumbLabel = league.Name };

            var description = slug == "ultimate"
                ? "Compare longevity athletes in the Ultimate League: Pro and Amateur rankings, biological age reduction, biomarker results, and athlete profiles."
                : $"Explore {league.Name} longevity rankings, compare biological age reduction, and view athlete profiles and submitted biomarker results.";
            return new SeoMeta(league.HtmlPath, description, "index, follow", canonicalUrl,
                $"{league.Name} | Longevity World Cup", league.Name, "", BuildDefaultOgImageUrl()) { BreadcrumbLabel = league.Name };
        }

        private static bool RequestsUltimateLeague(IQueryCollection query) =>
            string.Equals(query["view"].FirstOrDefault(), "ultimate", StringComparison.OrdinalIgnoreCase) ||
            (LeagueOgImageService.TryNormalizeLeagueSlug(query["filters"].FirstOrDefault(), out var slug) && slug == "ultimate");

        private SeoMeta GetFlagSeoMeta(FlagRouteInfo flagRoute)
        {
            var canonicalUrl = $"{SiteBaseUrl}{flagRoute.Path}";
            var label = $"Leaderboard: {flagRoute.Name}";
            var description = $"Current Longevity World Cup athletes representing {flagRoute.Name}.";

            return new SeoMeta(
                flagRoute.Path,
                description,
                "index, follow",
                canonicalUrl,
                $"{label} | Longevity World Cup",
                label,
                "",
                BuildDefaultOgImageUrl()
            ) { BreadcrumbLabel = label };
        }

        private static bool IsLeagueRoute(string? path)
        {
            return !string.IsNullOrWhiteSpace(path)
                   && path.StartsWith("/league/", StringComparison.OrdinalIgnoreCase)
                   && path.Length > "/league/".Length;
        }

        private static bool IsFlagRoute(string? path)
        {
            return !string.IsNullOrWhiteSpace(path)
                   && path.StartsWith("/flag/", StringComparison.OrdinalIgnoreCase)
                   && path.Length > "/flag/".Length;
        }

        private static bool IsAthleteRoute(string? path)
        {
            return !string.IsNullOrWhiteSpace(path)
                   && path.StartsWith("/athlete/", StringComparison.OrdinalIgnoreCase)
                   && path.Length > "/athlete/".Length;
        }

        private static bool TryResolveAthleteSlug(HttpContext context, string canonicalPath, out string rawSlug)
        {
            rawSlug = "";

            if (IsAthleteRoute(canonicalPath))
            {
                rawSlug = canonicalPath["/athlete/".Length..].Trim('/');
                return !string.IsNullOrWhiteSpace(rawSlug);
            }

            if (!string.Equals(canonicalPath, "/", StringComparison.Ordinal) ||
                !context.Request.Query.TryGetValue("athlete", out var athleteQuery))
            {
                return false;
            }

            // Match URLSearchParams.get("athlete") in the profile opener.
            rawSlug = athleteQuery.FirstOrDefault() ?? "";
            return !string.IsNullOrWhiteSpace(rawSlug);
        }

        private string BuildStructuredDataJson(SeoMeta seo, HttpContext context, PublicLeaderboardSelection? pageSelection)
        {
            var breadcrumbItems = new List<object>
            {
                new Dictionary<string, object>
                {
                    ["@type"] = "ListItem",
                    ["position"] = 1,
                    ["name"] = "Home",
                    ["item"] = SiteBaseUrl + "/"
                }
            };

            if (!string.Equals(seo.CanonicalPath, "/", StringComparison.Ordinal))
            {
                breadcrumbItems.Add(new Dictionary<string, object>
                {
                    ["@type"] = "ListItem",
                    ["position"] = 2,
                    ["name"] = seo.BreadcrumbLabel ?? GetBreadcrumbLabel(seo.CanonicalPath),
                    ["item"] = seo.CanonicalUrl
                });
            }

            var organization = new Dictionary<string, object>
            {
                ["@type"] = "Organization",
                ["@id"] = $"{SiteBaseUrl}/#organization",
                ["name"] = "Longevity World Cup",
                ["url"] = SiteBaseUrl,
                ["logo"] = BuildDefaultOgImageUrl(),
                ["description"] = "An open longevity sport competition where longevity athletes rank by improving biological age measures.",
                ["email"] = "hi@longevityworldcup.com",
                ["founder"] = new Dictionary<string, object>
                {
                    ["@type"] = "Person",
                    ["name"] = "Adam Ficsor",
                    ["alternateName"] = "nopara73"
                },
                ["contactPoint"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["@type"] = "ContactPoint",
                        ["contactType"] = "public inquiries",
                        ["email"] = "hi@longevityworldcup.com",
                        ["availableLanguage"] = new[] { "en" }
                    }
                },
                ["areaServed"] = "Worldwide",
                ["sameAs"] = new[]
                {
                    "https://github.com/nopara73/LongevityWorldCup/",
                    "https://x.com/LongevityWorldC",
                    "https://www.reddit.com/r/LongevityWorldCup/",
                    "https://www.youtube.com/@longevityworldcup",
                    "https://www.instagram.com/LongevityWorldCup/",
                    "https://www.threads.com/@longevityworldcup",
                    "https://t.me/longevityworldcup",
                    "https://primal.net/p/npub1dgxhzvhhca4hrpzmakc2n8hpvmawtvlacdy80r4wsaghf4h5486sg8tqtl"
                },
                ["knowsAbout"] = new[]
                {
                    "Longevity sport",
                    "Biological age research",
                    "Biological aging clocks",
                    "Pheno Age",
                    "Bortz Age",
                    "Biomarkers",
                    "Age Reduction",
                    "Longevity athletes",
                    "Leaderboards"
                }
            };

            var website = new Dictionary<string, object>
            {
                ["@type"] = "WebSite",
                ["@id"] = $"{SiteBaseUrl}/#website",
                ["url"] = SiteBaseUrl,
                ["name"] = "Longevity World Cup",
                ["description"] = "Competitive longevity platform with public leaderboards, biological aging clock tools, events, and media updates.",
                ["inLanguage"] = "en",
                ["publisher"] = new Dictionary<string, object>
                {
                    ["@id"] = $"{SiteBaseUrl}/#organization"
                }
            };

            var webApplication = new Dictionary<string, object>
            {
                ["@type"] = "WebApplication",
                ["@id"] = $"{SiteBaseUrl}/#webapp",
                ["name"] = "Longevity World Cup",
                ["url"] = SiteBaseUrl,
                ["description"] = "A web competition where longevity athletes submit biological age results, compare Age Reduction, and compete on public leaderboards.",
                ["applicationCategory"] = "HealthApplication",
                ["operatingSystem"] = "Web",
                ["isAccessibleForFree"] = true,
                ["inLanguage"] = "en",
                ["publisher"] = new Dictionary<string, object>
                {
                    ["@id"] = $"{SiteBaseUrl}/#organization"
                },
                ["provider"] = new Dictionary<string, object>
                {
                    ["@id"] = $"{SiteBaseUrl}/#organization"
                },
                ["audience"] = new Dictionary<string, object>
                {
                    ["@type"] = "Audience",
                    ["audienceType"] = "Longevity athletes and people interested in biological age competition"
                },
                ["featureList"] = new[]
                {
                    "Ultimate League leaderboard",
                    "Pro and Amateur tracks",
                    "Pheno Age biological aging clock tools",
                    "Bortz Age biological aging clock tools",
                    "Biomarker-based result submissions",
                    "Age Reduction comparison",
                    "Crowd Age leaderboard",
                    "Public athlete profiles",
                    "Machine-readable public API"
                },
                ["offers"] = new Dictionary<string, object>
                {
                    ["@type"] = "Offer",
                    ["price"] = "0",
                    ["priceCurrency"] = "USD",
                    ["description"] = "Public leaderboard, biological aging clock tools, and no-auth public API access are free."
                }
            };

            var competitionService = new Dictionary<string, object>
            {
                ["@type"] = "Service",
                ["@id"] = $"{SiteBaseUrl}/#competition-service",
                ["name"] = "Longevity World Cup biological age competition",
                ["url"] = SiteBaseUrl,
                ["serviceType"] = "Longevity sport competition",
                ["description"] = "An open competition where longevity athletes submit biological age results and rank by Age Reduction across public leaderboards.",
                ["provider"] = new Dictionary<string, object>
                {
                    ["@id"] = $"{SiteBaseUrl}/#organization"
                },
                ["areaServed"] = "Worldwide",
                ["audience"] = new Dictionary<string, object>
                {
                    ["@type"] = "Audience",
                    ["audienceType"] = "Longevity athletes, biological age researchers, and people comparing biological aging clock results"
                },
                ["hasOfferCatalog"] = new Dictionary<string, object>
                {
                    ["@type"] = "OfferCatalog",
                    ["name"] = "Longevity World Cup public services",
                    ["itemListElement"] = new object[]
                    {
                        new Dictionary<string, object>
                        {
                            ["@type"] = "Offer",
                            ["itemOffered"] = new Dictionary<string, object>
                            {
                                ["@type"] = "Service",
                                ["name"] = "Public biological age leaderboard",
                                ["url"] = $"{SiteBaseUrl}/leaderboard"
                            }
                        },
                        new Dictionary<string, object>
                        {
                            ["@type"] = "Offer",
                            ["itemOffered"] = new Dictionary<string, object>
                            {
                                ["@type"] = "Service",
                                ["name"] = "Pheno Age and Bortz Age calculation API",
                                ["url"] = $"{SiteBaseUrl}/swagger/index.html"
                            }
                        },
                        new Dictionary<string, object>
                        {
                            ["@type"] = "Offer",
                            ["itemOffered"] = new Dictionary<string, object>
                            {
                                ["@type"] = "Service",
                                ["name"] = "Public athlete profiles and machine-readable leaderboard facts",
                                ["url"] = $"{SiteBaseUrl}/ai/leaderboard.md"
                            }
                        }
                    }
                }
            };

            var dateModified = _sitemap.GetLastModifiedUtcForPath(seo.CanonicalPath);

            var webpage = new Dictionary<string, object>
            {
                ["@type"] = "WebPage",
                ["@id"] = $"{seo.CanonicalUrl}#webpage",
                ["url"] = seo.CanonicalUrl,
                ["name"] = seo.PageTitle,
                ["description"] = seo.Description,
                ["inLanguage"] = "en",
                ["isPartOf"] = new Dictionary<string, object>
                {
                    ["@id"] = $"{SiteBaseUrl}/#website"
                },
                ["about"] = new Dictionary<string, object>
                {
                    ["@id"] = $"{SiteBaseUrl}/#organization"
                },
                ["primaryImageOfPage"] = seo.OgImageUrl
            };

            if (dateModified.HasValue)
                webpage["dateModified"] = dateModified.Value.ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture);

            var graph = new List<object> { organization, website, webpage };
            if (breadcrumbItems.Count > 1)
            {
                graph.Add(new Dictionary<string, object>
                {
                    ["@type"] = "BreadcrumbList",
                    ["itemListElement"] = breadcrumbItems
                });
            }

            if (context.Items[typeof(HighlightArticle)] is HighlightArticle article)
            {
                breadcrumbItems[1] = new Dictionary<string, object>
                {
                    ["@type"] = "ListItem", ["position"] = 2, ["name"] = "Highlights", ["item"] = SiteBaseUrl + "/events"
                };
                breadcrumbItems.Add(new Dictionary<string, object>
                {
                    ["@type"] = "ListItem", ["position"] = 3, ["name"] = article.Title, ["item"] = seo.CanonicalUrl
                });
                var articleId = $"{seo.CanonicalUrl}#article";
                webpage["mainEntity"] = new Dictionary<string, object> { ["@id"] = articleId };
                graph.Add(new Dictionary<string, object>
                {
                    ["@type"] = "Article",
                    ["@id"] = articleId,
                    ["url"] = seo.CanonicalUrl,
                    ["headline"] = article.Title,
                    ["description"] = article.Description,
                    ["datePublished"] = article.OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture),
                    ["image"] = seo.OgImageUrl,
                    ["author"] = new Dictionary<string, object> { ["@id"] = organization["@id"] },
                    ["publisher"] = new Dictionary<string, object> { ["@id"] = organization["@id"] },
                    ["mainEntityOfPage"] = new Dictionary<string, object> { ["@id"] = webpage["@id"] }
                });
            }

            if (CalculatorPages.TryGetValue(seo.CanonicalPath, out var calculator))
            {
                var calculatorId = $"{seo.CanonicalUrl}#calculator";
                webpage["mainEntity"] = new Dictionary<string, object> { ["@id"] = calculatorId };
                graph.Add(new Dictionary<string, object>
                {
                    ["@type"] = "WebApplication",
                    ["@id"] = calculatorId,
                    ["url"] = seo.CanonicalUrl,
                    ["name"] = calculator.Name,
                    ["description"] = calculator.Description,
                    ["applicationCategory"] = "HealthApplication",
                    ["operatingSystem"] = "Any",
                    ["browserRequirements"] = "Requires JavaScript",
                    ["isAccessibleForFree"] = true,
                    ["publisher"] = new Dictionary<string, object> { ["@id"] = $"{SiteBaseUrl}/#organization" }
                });
            }
            // The card, dialog and structured data must describe the same roster
            // even if a profile changes while this page is being rendered.
            var athlete = IsAthleteRoute(seo.CanonicalPath)
                ? GetPublicLeaderboardSnapshot(context).FindProfileOrArchive(seo.CanonicalPath["/athlete/".Length..])
                : null;
            PageStructuredData.AddSubject(graph, webpage, seo.CanonicalPath, seo.CanonicalUrl,
                GetRequestCanonicalPath(context), context.Request.Query, pageSelection, athlete);

            if (string.Equals(seo.CanonicalPath, "/", StringComparison.Ordinal))
            {
                graph.Add(webApplication);
                graph.Add(competitionService);
                graph.Add(BuildHomeFaqPage());
            }

            if (string.Equals(seo.CanonicalPath, "/ruleset", StringComparison.OrdinalIgnoreCase))
            {
                graph.Add(BuildRulesetFaqPage());
            }

            var payload = new Dictionary<string, object>
            {
                ["@context"] = "https://schema.org",
                ["@graph"] = graph
            };

            return JsonSerializer.Serialize(payload);
        }

        private static Dictionary<string, object> BuildHomeFaqPage()
        {
            static Dictionary<string, object> Question(string name, string answer)
            {
                return new Dictionary<string, object>
                {
                    ["@type"] = "Question",
                    ["name"] = name,
                    ["acceptedAnswer"] = new Dictionary<string, object>
                    {
                        ["@type"] = "Answer",
                        ["text"] = answer
                    }
                };
            }

            return new Dictionary<string, object>
            {
                ["@type"] = "FAQPage",
                ["@id"] = $"{SiteBaseUrl}/#faq",
                ["mainEntity"] = new object[]
                {
                    Question(
                        "What is Longevity World Cup?",
                        "Longevity World Cup is an open longevity sport competition where longevity athletes submit biological age results and rank on public leaderboards by Age Reduction."),
                    Question(
                        "How do rankings work?",
                        "The Ultimate League ranks Pro athletes before Amateur athletes, then orders each track by Effective Age Reduction and tie breakers."),
                    Question(
                        "Which biological aging clocks are used?",
                        "The current public competition uses Pheno Age for the Amateur path and Bortz Age for the Pro seasonal path."),
                    Question(
                        "How do I join?",
                        "Submit an application with eligible biomarker results and proof. The ruleset explains requirements before you apply.")
                }
            };
        }

        private static Dictionary<string, object> BuildRulesetFaqPage()
        {
            static Dictionary<string, object> Question(string name, string answer)
            {
                return new Dictionary<string, object>
                {
                    ["@type"] = "Question",
                    ["name"] = name,
                    ["acceptedAnswer"] = new Dictionary<string, object>
                    {
                        ["@type"] = "Answer",
                        ["text"] = answer
                    }
                };
            }

            return new Dictionary<string, object>
            {
                ["@type"] = "FAQPage",
                ["@id"] = $"{SiteBaseUrl}/ruleset#faq",
                ["mainEntity"] = new object[]
                {
                    Question(
                        "Who can participate in the Longevity World Cup?",
                        "Anyone interested in longevity and capable of submitting valid test results can participate."),
                    Question(
                        "How do I register for the competition?",
                        "Apply through the Longevity World Cup website."),
                    Question(
                        "Can I withdraw from the competition?",
                        "Yes. Email hi@longevityworldcup.com."),
                    Question(
                        "What is pheno age?",
                        "Pheno age is based on clinical biomarkers like glucose and CRP. It reflects physiological aging, not just years lived, and helps assess health and disease risk."),
                    Question(
                        "What is bortz age?",
                        "Bortz age is based on blood biomarkers such as Cystatin C, HbA1c, and ApoA1. It reflects physiological aging, not just years lived, and helps assess health and disease risk."),
                    Question(
                        "From which biomarkers can I calculate my pheno age?",
                        "Pheno age uses albumin, creatinine, glucose, C-reactive protein, lymphocyte percentage, mean corpuscular volume, red cell distribution width, alkaline phosphatase, and white blood cell count."),
                    Question(
                        "From which biomarkers can I calculate my bortz age?",
                        "Bortz age uses albumin, alkaline phosphatase, urea, total cholesterol, creatinine, Cystatin C, HbA1c, C-reactive protein, GGT, red blood cell count, MCV, RDW, monocytes, neutrophils, lymphocyte percentage, ALT, SHBG, vitamin D, glucose, MCH, and ApoA1."),
                    Question(
                        "Can I use any laboratory for my tests?",
                        "Yes, as long as the lab provides the biomarkers required for that clock."),
                    Question(
                        "Why does my pheno age result differ from other calculators?",
                        "The Longevity World Cup pheno age calculator is built for biological realism. It uses the corrected formula constant and applies biologically justified cutoffs so extreme biomarker values cannot make the calculated age look better while real-world risk gets worse."),
                    Question(
                        "Why does my bortz age result differ from other calculators?",
                        "The Longevity World Cup bortz age calculator is built for biological realism. It applies biologically justified cutoffs so extreme biomarker values cannot make the calculated age look better while real-world risk gets worse."),
                    Question(
                        "What happens if my results arrive late?",
                        "Each season closes in mid-January, giving your lab enough time to process a test from December 31."),
                    Question(
                        "What if there's a tie?",
                        "Ties break by older chronological age, then username alphabetically."),
                    Question(
                        "How is my score calculated if I submit multiple results?",
                        "If you submit multiple test results, the best result is used for your season standing for the relevant clock."),
                    Question(
                        "How are lab detection limits handled in the competition?",
                        "When a lab reports a biomarker value below the detection limit, that limit is used in the calculation. This most often affects CRP; when the limit is unknown, Longevity World Cup defaults to 1 mg/L."),
                    Question(
                        "How can I cheat?",
                        "You can't."),
                    Question(
                        "How does the Longevity World Cup compare to the Rejuvenation Olympics?",
                        "Longevity World Cup emphasizes absolute age reversal, annual seasons, multiple clocks or tracks over time, prize money funded by Bitcoin donations, leagues for category-based rankings, and traditional blood-test-based biological age calculations."),
                    Question(
                        "How much can I edit my profile picture?",
                        "Your profile picture must show you facing the camera, but you can edit it freely, including as a drawing or AI-generated version."),
                    Question(
                        "I'm already an athlete. How can I make changes?",
                        "Use the Athlete Dashboard or email hi@longevityworldcup.com."),
                    Question(
                        "What will sponsorships include?",
                        "Sponsorships are planned for future seasons. Future packages will let companies sponsor athletes for website visibility."),
                    Question(
                        "What if Bitcoin's value changes significantly?",
                        "Prize payouts are denominated in Bitcoin.")
                }
            };
        }

        private static string GetBreadcrumbLabel(string canonicalPath)
        {
            if (CalculatorPages.TryGetValue(canonicalPath, out var calculator))
            {
                return calculator.Name;
            }

            return canonicalPath switch
            {
                "/contribute" => "Contribute",
                "/privacy" => "Privacy Policy",
                "/plugin/support" => "Plugin support",
                "/plugin/terms" => "Plugin terms",
                "/swagger/index.html" => "Longevity World Cup Public API",
                "/longevitymaxxing" => "Longevitymaxxing Challenge",
                "/events" => "Highlights",
                "/stories" => "Athlete media",
                "/media" => "Media",
                "/about" => "About",
                "/history" => "History",
                "/ruleset" => "Ruleset",
                "/rejuvenation-olympics" => "Coming from the Rejuvenation Olympics?",
                _ => "Page"
            };
        }

        private sealed record SeoMeta(
            string CanonicalPath,
            string Description,
            string Robots,
            string CanonicalUrl,
            string PageTitle,
            string OgTitle,
            string OgDescription,
            string OgImageUrl,
            int OgImageWidth = 1200,
            int OgImageHeight = 630
        )
        {
            // The selected view can change the page and preview titles without renaming the canonical route.
            public string? BreadcrumbLabel { get; init; }
            public string? OgUrl { get; init; }
            public BioageResultCard? SharedResult { get; init; }
        }

        private sealed record LeaderboardViewSeo(string Title, string Description);

        private sealed record HeadAssetConfig(
            bool IncludeValidator,
            IReadOnlyList<string> ModulePaths,
            IReadOnlyList<string>? BlockingScriptPaths = null,
            bool IncludeSiteStatisticsTracking = false,
            bool ResizeForKeyboard = false)
        {
            public static readonly HeadAssetConfig Empty = new(false, Array.Empty<string>());
        }
    }
}
