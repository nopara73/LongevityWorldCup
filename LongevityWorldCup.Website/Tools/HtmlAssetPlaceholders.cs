using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.Tools;

/// <summary>
/// Resolves only the asset placeholders present in the assembled page.
/// Versions are reused within a render and checked again on the next request.
/// </summary>
public sealed partial class HtmlAssetPlaceholders(Func<string, string> appendVersion)
{
    private readonly Dictionary<string, string> _versions = new(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> Paths = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["{{ASSET_EMPTY_STATE_CSS}}"] = "/css/empty-state.css",
        ["{{ASSET_EMPTY_STATE_JS}}"] = "/js/empty-state.js",
        ["{{ASSET_MOTION_JS}}"] = "/js/motion.js",
        ["{{ASSET_AGE_VISUALIZATION_JS}}"] = "/js/age-visualization.js",
        ["{{ASSET_APPLE_TOUCH_ICON_DARK}}"] = "/assets/apple-touch-icon-dark.png",
        ["{{ASSET_APPLE_TOUCH_ICON}}"] = "/assets/apple-touch-icon.png",
        ["{{ASSET_APPLY_FLOW_FEEL_CSS}}"] = "/css/apply-flow-feel.css",
        ["{{ASSET_APPLY_FLOW_FEEL_JS}}"] = "/js/apply-flow-feel.js",
        ["{{ASSET_BADGES_CSS}}"] = "/css/badges.css",
        ["{{ASSET_BADGES_JS}}"] = "/js/badges.js",
        ["{{ASSET_APPLY_REVEAL_JPEG}}"] = "/assets/content-images/apply-reveal.jpg",
        ["{{ASSET_APPLY_REVEAL_WEBP}}"] = "/assets/content-images/apply-reveal.webp",
        ["{{ASSET_BEAN_WAITING_PNG}}"] = "/assets/content-images/bean-waiting.png",
        ["{{ASSET_BEAN_WAITING_WEBP}}"] = "/assets/content-images/bean-waiting.webp",
        ["{{ASSET_BEAN_WAITING_STRIP_JPG}}"] = "/assets/content-images/bean-waiting-strip.jpg",
        ["{{ASSET_BEAN_WAITING_STRIP_WEBP}}"] = "/assets/content-images/bean-waiting-strip.webp",
        ["{{ASSET_BIOAGEFORM_CSS}}"] = "/css/bioageform.css",
        ["{{ASSET_BORTZ_AGE_JS}}"] = "/js/bortz-age.js",
        ["{{ASSET_RO_GUIDE_CSS}}"] = "/css/ro-guide.css",
        ["{{ASSET_SWAGGER_UI_MOBILE_CSS}}"] = "/css/swagger-ui-mobile.css",
        ["{{ASSET_RO_TIMELINE_JS}}"] = "/js/ro-timeline.js",
        ["{{ASSET_LANDING_PAGE_CSS}}"] = "/css/landing-page.css",
        ["{{ASSET_ENTRY_JOURNEY_CSS}}"] = "/css/entry-journey.css",
        ["{{ASSET_PRIZE_POOL_CSS}}"] = "/css/prize-pool.css",
        ["{{ASSET_CUSTOM_EVENT_IMAGE}}"] = "/assets/custom_event.png",
        ["{{ASSET_CUSTOM_EVENT_MARKUP_JS}}"] = "/js/custom-event-markup.js",
        ["{{ASSET_CUSTOM_EVENT_PREVIEWS_JS}}"] = "/js/custom-event-previews.js",
        ["{{ASSET_DONATION_QR}}"] = "/assets/Donation25QR.png",
        ["{{ASSET_DOCUMENTATION_JS}}"] = "/js/documentation.js",
        ["{{ASSET_DOCUMENTATION_READING_CSS}}"] = "/css/documentation-reading.css",
        ["{{ASSET_FLAG_FIELD_CSS}}"] = "/css/flag-field.css",
        ["{{ASSET_FAVICON_128}}"] = "/assets/favicon-128x128.png",
        ["{{ASSET_FAVICON_192}}"] = "/assets/favicon-192x192.png",
        ["{{ASSET_FAVICON_512}}"] = "/assets/favicon-512x512.png",
        ["{{ASSET_FAVICON_DARK_192}}"] = "/assets/favicon-dark-192x192.png",
        ["{{ASSET_FAVICON_DARK_512}}"] = "/assets/favicon-dark-512x512.png",
        ["{{ASSET_FAVICON_DARK_ICO}}"] = "/assets/favicon-dark.ico",
        ["{{ASSET_FAVICON_ICO}}"] = "/assets/favicon.ico",
        ["{{ASSET_FLAG_ICONS_CSS}}"] = "/versioned/vendor/flag-icons/css/flag-icons.min.css",
        ["{{ASSET_FLOW_CONTROLS_CSS}}"] = "/css/flow-controls.css",
        ["{{ASSET_FIELD_VALIDATION_JS}}"] = "/js/field-validation.js",
        ["{{ASSET_SUBMISSION_RETRY_JS}}"] = "/js/submission-retry.js",
        ["{{ASSET_INITIAL_VIEW_JS}}"] = "/js/initial-view.js",
        ["{{ASSET_INITIAL_VIEW_CSS}}"] = "/css/initial-view.css",
        ["{{ASSET_FONT_AWESOME_CSS}}"] = "/vendor/font-awesome/6.7.2/css/all.min.css",
        ["{{ASSET_ICONS_CSS}}"] = "/versioned/css/icons.css",
        ["{{ASSET_ICONS_JS}}"] = "/js/icons.js",
        ["{{ASSET_HD_LOGO_THUMB_SM}}"] = "/assets/HdLogo_thumb_sm.png",
        ["{{ASSET_HEADSHOT_JPEG}}"] = "/assets/content-images/headshot.jpg",
        ["{{ASSET_HEADSHOT_WEBP}}"] = "/assets/content-images/headshot.webp",
        ["{{ASSET_JUST_TRACK_IT_IMAGE}}"] = "/assets/content-images/JustTrackIt.jpg",
        ["{{ASSET_LEAGUE_ICONS_JS}}"] = "/js/leagueIcons.js",
        ["{{ASSET_LMX_DISCUSSION_CSS}}"] = "/css/lmx-discussion.css",
        ["{{ASSET_LMX_DISCUSSION_JS}}"] = "/js/lmx-discussion.js",
        ["{{ASSET_LONGEVITYMAXXING_CSS}}"] = "/css/longevitymaxxing.css",
        ["{{ASSET_LEADERBOARD_LANE_CSS}}"] = "/css/leaderboard-lane.css",
        ["{{ASSET_LEADERBOARD_LANE_JS}}"] = "/js/leaderboard-lane.js",
        ["{{ASSET_LEADERBOARD_OWN_ROW_CSS}}"] = "/css/leaderboard-own-row.css",
        ["{{ASSET_LEADERBOARD_OWN_ROW_JS}}"] = "/js/leaderboard-own-row.js",
        ["{{ASSET_APPLY_CARD_CSS}}"] = "/css/apply-card.css",
        ["{{ASSET_LONGEVITYMAXXING_JS}}"] = "/js/longevitymaxxing.js",
        ["{{ASSET_MERCH_SHELF_CSS}}"] = "/css/merch-shelf.css",
        ["{{ASSET_MEDIA_KIT_FEEL_CSS}}"] = "/css/media-kit-feel.css",
        ["{{ASSET_MEDIA_KIT_FEEL_JS}}"] = "/js/media-kit-feel.js",
        ["{{ASSET_HISTORY_TIMELINE_CSS}}"] = "/css/history-timeline.css",
        ["{{ASSET_HISTORY_TIMELINE_JS}}"] = "/js/history-timeline.js",
        ["{{ASSET_RULESET_FIGURES_CSS}}"] = "/css/ruleset-figures.css",
        ["{{ASSET_RULESET_FIGURES_JS}}"] = "/js/ruleset-figures.js",
        ["{{ASSET_BIOAGE_DATES_CSS}}"] = "/css/bioage-dates.css",
        ["{{ASSET_BIOAGE_DATES_JS}}"] = "/js/bioage-dates.js",
        ["{{ASSET_MARTIN_HELSTAB_PROFILE_IMAGE}}"] = "/athletes/martin_helstab/martin_helstab.webp",
        ["{{ASSET_MERCH_CAP}}"] = "/assets/content-images/merch/cap.webp",
        ["{{ASSET_MERCH_HOODIE}}"] = "/assets/content-images/merch/hoodie.webp",
        ["{{ASSET_MERCH_MUG}}"] = "/assets/content-images/merch/mug.webp",
        ["{{ASSET_MISC_JS}}"] = "/js/misc.js",
        ["{{ASSET_MEDIA_KIT_ZIP}}"] = "/assets/media-kit/MediaKit.zip",
        ["{{ASSET_MOBILE_ROUGHNESS_CSS}}"] = "/css/mobile-roughness.css",
        ["{{ASSET_ORBITRON_BOLD}}"] = "/assets/fonts/Orbitron-Bold.woff2",
        ["{{ASSET_PHENO_AGE_JS}}"] = "/js/pheno-age.js",
        ["{{ASSET_PLAY_ARENA_CSS}}"] = "/css/play-arena.css",
        ["{{ASSET_PLAY_ARENA_JS}}"] = "/js/play-arena.js",
        ["{{ASSET_PLAY_ATHLETE_FLOW_CSS}}"] = "/css/play-athlete-flow.css",
        ["{{ASSET_PLAY_ATHLETE_PLACEHOLDER_JPEG}}"] = "/assets/content-images/play-athlete-placeholder.jpg",
        ["{{ASSET_PLAY_ATHLETE_PLACEHOLDER_WEBP}}"] = "/assets/content-images/play-athlete-placeholder.webp",
        ["{{ASSET_PLAY_FLOW_MOTION_CSS}}"] = "/css/play-flow-motion.css",
        ["{{ASSET_PLAY_MENU_CSS}}"] = "/css/play-menu.css",
        ["{{ASSET_POPPINS_BOLD}}"] = "/assets/fonts/Poppins-Bold.ttf",
        ["{{ASSET_POPPINS_REGULAR}}"] = "/assets/fonts/Poppins-Regular.ttf",
        ["{{ASSET_PRO_DISCOUNTS_JS}}"] = "/js/pro-discounts.js",
        ["{{ASSET_PORTRAIT_CROP_CSS}}"] = "/css/portrait-crop.css",
        ["{{ASSET_UPLOAD_PHOTO_JS}}"] = "/js/upload-photo.js",
        ["{{ASSET_HEIC_DECODER_JS}}"] = "/js/heic-to.js",
        ["{{ASSET_JSZIP_JS}}"] = "/js/jszip.min.js",
        ["{{ASSET_CHART_LIBRARY_JS}}"] = "/js/chart.umd.js",
        ["{{ASSET_CROPPER_LIBRARY_JS}}"] = "/js/cropper.min.js",
        ["{{ASSET_EDIT_PROFILE_HEAD_JS}}"] = "/js/edit-profile-head.js",
        ["{{ASSET_EDIT_PROFILE_TARGET_JS}}"] = "/js/edit-profile-target.js",
        ["{{ASSET_PORTRAIT_CROPPER_JS}}"] = "/js/portrait-cropper.js",
        ["{{ASSET_PROOF_DESK_CSS}}"] = "/css/proof-desk.css",
        ["{{ASSET_PROOF_DESK_JS}}"] = "/js/proof-desk.js",
        ["{{ASSET_PROOF_HELPERS_JS}}"] = "/js/proof-helpers.js",
        ["{{ASSET_ROBOTO_BOLD}}"] = "/assets/fonts/Roboto-Bold.woff2",
        ["{{ASSET_ROBOTO_LIGHT}}"] = "/assets/fonts/Roboto-Light.woff2",
        ["{{ASSET_ROBOTO_REGULAR}}"] = "/assets/fonts/Roboto-Regular.woff2",
        ["{{ASSET_SITE_DARK_WEBMANIFEST}}"] = "/versioned/assets/site-dark.webmanifest",
        ["{{ASSET_STANDALONE_FEEL_CSS}}"] = "/css/standalone-feel.css",
        ["{{ASSET_SITE_STATISTICS_CSS}}"] = "/css/site-statistics.css",
        ["{{ASSET_CHARTS_CSS}}"] = "/css/charts.css",
        ["{{ASSET_CHARTS_JS}}"] = "/js/charts.js",
        ["{{ASSET_SITE_STATISTICS_JS}}"] = "/js/site-statistics.js",
        ["{{ASSET_SITE_STATISTICS_TRACKING_JS}}"] = "/js/site-statistics-tracking.js",
        ["{{ASSET_SITE_WEBMANIFEST}}"] = "/versioned/assets/site.webmanifest",
        ["{{ASSET_TROLLFACE}}"] = "/assets/content-images/trollface.png",
        ["{{ASSET_GMA_REACTIONS}}"] = "/assets/content-images/gma-reactions.svg",
        ["{{ASSET_AESTHETIC_SYSTEM_CSS}}"] = "/css/aesthetic-system.css",
        ["{{ASSET_TYPE_SYSTEM_CSS}}"] = "/css/type-system.css",
        ["{{ASSET_LAYOUT_SYSTEM_CSS}}"] = "/css/layout-system.css",
        ["{{ASSET_DEPTH_SYSTEM_CSS}}"] = "/css/depth-system.css",
        ["{{ASSET_DARK_SYSTEM_CSS}}"] = "/css/dark-system.css",
        ["{{ASSET_HOMEPAGE_FIRST_SCREEN_CSS}}"] = "/css/homepage-first-screen.css",
        ["{{ASSET_HOMEPAGE_CSS}}"] = "/css/homepage.css",
        ["{{ASSET_HOMEPAGE_JS}}"] = "/js/homepage.js",
        ["{{ASSET_CELEBRATION_CSS}}"] = "/css/celebration.css",
        ["{{ASSET_CELEBRATION_JS}}"] = "/js/celebration.js",
        ["{{ASSET_SITE_HEADER_CSS}}"] = "/css/site-header.css",
        ["{{ASSET_SITE_HEADER_JS}}"] = "/js/site-header.js",
        ["{{ASSET_SITE_FOOTER_CSS}}"] = "/css/site-footer.css",
        ["{{ASSET_SITE_FOOTER_JS}}"] = "/js/site-footer.js",
        ["{{ASSET_INTEGRATION_ICONS}}"] = "/assets/integration-icons.svg",
        ["{{ASSET_LEADERBOARD_CONTENT_CSS}}"] = "/css/leaderboard-content.css",
        ["{{ASSET_LEADERBOARD_PAGE_JS}}"] = "/js/leaderboard-page.js",
        ["{{ASSET_ATHLETE_BROWSE_MOTION_JS}}"] = "/js/athlete-browse-motion.js",
        ["{{ASSET_LEADERBOARD_FEEL_JS}}"] = "/js/leaderboard-feel.js",
        ["{{ASSET_LEADERBOARD_ROW_PREVIEW_JS}}"] = "/js/leaderboard-row-preview.js",
        ["{{ASSET_LEADERBOARD_FILTERS_CSS}}"] = "/css/leaderboard-filters.css",
        ["{{ASSET_LEADERBOARD_FEEL_CSS}}"] = "/css/leaderboard-feel.css",
        ["{{ASSET_LEADERBOARD_DOCK_CSS}}"] = "/css/leaderboard-dock.css",
        ["{{ASSET_LEADERBOARD_DOCK_JS}}"] = "/js/leaderboard-dock.js",
        ["{{ASSET_LEADERBOARD_PODIUM_JS}}"] = "/js/leaderboard-podium.js",
        ["{{ASSET_LEADERBOARD_PODIUM_CSS}}"] = "/css/leaderboard-podium.css",
        ["{{ASSET_ATHLETE_MEDIA_JS}}"] = "/js/athlete-media.js",
        ["{{ASSET_ATHLETE_MEDIA_CSS}}"] = "/css/athlete-media.css",
        ["{{ASSET_ATHLETE_MEDIA_JSON}}"] = "/assets/athlete-media.json",
        ["{{ASSET_ATHLETE_STORY_JS}}"] = "/js/athlete-story.js",
        ["{{ASSET_LEADERBOARD_ORDERING_JS}}"] = "/js/leaderboard-ordering.js",
        ["{{ASSET_LEADERBOARD_ORDERING_CSS}}"] = "/css/leaderboard-ordering.css",
        ["{{ASSET_ATHLETE_HIGHLIGHTS_JS}}"] = "/js/athlete-highlights.js",
        ["{{ASSET_GUESS_MY_AGE_CSS}}"] = "/css/guess-my-age.css",
        ["{{ASSET_GUESS_MY_AGE_JS}}"] = "/js/guess-my-age.js",
        ["{{ASSET_AGE_VISUALIZATION_CSS}}"] = "/css/age-visualization.css",
        ["{{ASSET_EVENT_BOARD_CSS}}"] = "/css/event-board.css",
        ["{{ASSET_HIGHLIGHTS_PAGE_CSS}}"] = "/css/highlights-page.css",
        ["{{ASSET_HIGHLIGHT_ARTICLE_CSS}}"] = "/css/highlight-article.css",
        ["{{ASSET_HIGHLIGHTS_CALENDAR_JS}}"] = "/js/highlights-calendar.js",
        ["{{ASSET_HIGHLIGHTS_FIGURES_JS}}"] = "/js/highlights-figures.js",
        ["{{ASSET_EVENTS_PAGE_JS}}"] = "/js/events-page.js",
        ["{{ASSET_WEB_PUSH_JS}}"] = "/js/web-push.js",
        ["{{ASSET_WEB_PUSH_SYNC_JS}}"] = "/js/web-push-sync.js",
        ["{{ASSET_WEB_PUSH_WORKER_JS}}"] = "/js/web-push-worker.js",
        ["{{ASSET_MAIN_PROGRESS_BAR_CSS}}"] = "/css/main-progress-bar.css",
        ["{{ASSET_MAIN_PROGRESS_BAR_JS}}"] = "/js/main-progress-bar.js",
        ["{{ASSET_SUB_PROGRESS_BAR_CSS}}"] = "/css/sub-progress-bar.css",
        ["{{ASSET_SUB_PROGRESS_BAR_JS}}"] = "/js/sub-progress-bar.js",
        ["{{ASSET_ATHLETE_DIALOG_LEADERBOARD_CONTENT_CSS}}"] = "/css/athlete-dialog/leaderboard-content.css",
        ["{{ASSET_ATHLETE_DIALOG_GUESS_MY_AGE_CSS}}"] = "/css/athlete-dialog/guess-my-age.css",
        ["{{ASSET_ATHLETE_DIALOG_AGE_VISUALIZATION_CSS}}"] = "/css/athlete-dialog/age-visualization.css",
        ["{{ASSET_ATHLETE_DIALOG_HIGHLIGHTS_CSS}}"] = "/css/athlete-dialog/athlete-highlights.css",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static string Replace(string html, Func<string, string> appendVersion) =>
        new HtmlAssetPlaceholders(appendVersion).Replace(html);

    public string Replace(string template) => AssetReference().Replace(template, Resolve);

    private string Resolve(Match match)
    {
        var path = match.Value;
        if (path[0] != '/' && !Paths.TryGetValue(match.Value, out path))
            return match.Value;

        if (!_versions.TryGetValue(path, out var versionedPath))
        {
            versionedPath = appendVersion(path);
            _versions.Add(path, versionedPath);
        }

        return versionedPath;
    }

    // Markdown pages emit local image paths directly so the source still renders on GitHub.
    [GeneratedRegex(@"\{\{ASSET_[A-Z0-9_]+\}\}|(?<=<img src="")/assets/content-images/[\w/-]+\.(?:png|jpe?g|webp|avif|svg)(?="")", RegexOptions.CultureInvariant)]
    private static partial Regex AssetReference();
}
