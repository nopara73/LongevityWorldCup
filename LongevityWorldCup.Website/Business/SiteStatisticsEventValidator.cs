using System.Text.Json;
using LongevityWorldCup.Website.Middleware;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

// Match track() in site-statistics-tracking.ts before any session or first touch is stored.
// Server receipts use their own fields and never go through the browser endpoint.
internal static class SiteStatisticsEventValidator
{
    public static bool MatchesBrowser(SiteStatisticsEventRequest request)
    {
        if (request is not
            {
                EventName: not null, SessionId: { Length: > 0 and <= 64 }, Source: { Length: > 0 },
                DurationMs: >= 0, Route: not null, LandingRoute: not null, FirstSource: not null,
                DeviceClass: "desktop" or "mobile" or "tablet", BrowserFamily: "Chrome" or "Firefox" or "Edge" or "Safari" or "other"
            } || !request.SessionId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ||
            !SiteStatisticsService.IsBrowserSource(request.Source) || !SiteStatisticsService.IsBrowserSource(request.FirstSource))
            return false;

        if (request.EventName.StartsWith("calculator_", StringComparison.Ordinal))
            return MatchesCalculator(request);

        if (request.Metadata is { Count: > 0 } fields)
        {
            foreach (var (key, value) in fields)
                if (value.ValueKind != JsonValueKind.String || !AllowsMetadata(request.EventName, key))
                    return false;
        }

        return request.EventName switch
        {
            "site_page_viewed" => request is { Flow: "site", Component: "site", Outcome: "viewed", Step: null, ErrorCode: null }
                && !request.Route.Contains('?'),
            "application_started" => request is { Flow: "application", Component: "application", Outcome: "started", Step: null, ErrorCode: null }
                && RouteCanonicalization.GetCanonicalPath(request.Route) == "/apply",
            _ => true // SiteStatisticsService checks the event name and flow.
        };
    }

    // Only the metadata emitted for this event. The server derives entryMode from the route.
    private static bool AllowsMetadata(string name, string key) => name switch
    {
        "athlete_profile_viewed" => key == "athleteSlug",
        "league_viewed" => key == "league",
        "homepage_highlight_clicked" or "event_link_clicked" => key is "targetKind" or "eventType" or "highlightSelection" or "primarySlug",
        "rank_preview_requested" or "rank_preview_rendered" or "rank_preview_failed" => key == "clock",
        "proof_file_rejected" => key is "fileCountBucket" or "fileTypeBucket" or "fileSizeBucket",
        "proof_files_selected" or "profile_picture_started" => key is "fileCountBucket" or "fileTypeBucket" or "fileSizeBucket" or "sourceControl",
        "application_stage_reached" => key == "stageNumber",
        "onboarding_clock_selected" or "onboarding_challenge_selected" or "onboarding_biomarker_requirements_opened" => key == "track",
        "challenge_identity_selected" => key == "identityMode",
        "challenge_practice_checkin_started" or "challenge_scored_checkin_started" => key == "checkinKind",
        _ => false
    };

    private static bool MatchesCalculator(SiteStatisticsEventRequest request)
    {
        if (request.Component != "calculator" || (request.Flow, RouteCanonicalization.GetCanonicalPath(request.Route!)) is not
            (("pheno", "/pheno-age") or ("bortz", "/bortz-age")))
            return false;

        var count = request.Metadata?.Count ?? 0;
        string? Value(string key) => request.Metadata?.TryGetValue(key, out var value) == true && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        bool HasCompletionSource() => Value("completionSource") is "input" or "change" or "initial" or "submit" or "autofill" or "pageshow" or "result";

        return (request.EventName, request.Outcome, request.Step, request.ErrorCode, count) switch
        {
            ("calculator_form_visible", "visible", null, null, 0) or
            ("calculator_used", "started", null, null, 0) or
            ("calculator_started", "submitted", null, null, 0) or
            ("calculator_continue_clicked", "clicked", null, null, 0) => true,
            ("calculator_field_touched", "touched", { } step, null, 0) => IsField(request.Flow, step),
            ("calculator_field_completed", "completed", { } step, null, 1) => IsField(request.Flow, step) && HasCompletionSource(),
            ("calculator_required_progress_changed", "progress", "required_fields", null, 2) =>
                HasCompletionSource() && Value("progressBucket") is "0" or "25" or "50" or "75" or "100",
            ("calculator_all_required_fields_completed", "completed", null, null, 1) => HasCompletionSource(),
            ("calculator_validation_failed", "failed", { Length: > 0 and <= 64 }, "browser_validation", 0) => true,
            ("calculator_result_generated", "succeeded", null, null, 1) =>
                Value("ageReductionBucket") is "below_0" or "0_to_5" or "5_to_10" or "10_to_20" or "20_plus" or "unknown",
            _ => false
        };
    }

    // The Bortz form collects two percentages that the model converts to counts.
    private static bool IsField(string? flow, string step)
    {
        if (step is "dob-year" or "blood-draw-date") return true;
        if (step is "age" or "monocyte_count" or "neutrophil_count") return false;
        if (flow == "pheno") return PhenoAgeHelper.Biomarkers.Any(marker => marker.Id == step);
        return step is "wbc" or "monocyte_percentage" or "neutrophil_percentage" ||
            BortzAgeHelper.Features.Any(marker => marker.Id == step);
    }
}
