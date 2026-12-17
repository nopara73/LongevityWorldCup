using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Controllers;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;

namespace LongevityWorldCup.Website.ChatGpt;

// The card sees a sealed one-time preview. Neither the model nor the card receives a site access token.
internal sealed class PluginActions(PluginDb db, IServiceProvider services, IDataProtectionProvider protection,
    AthleteDataService athletes, IWebHostEnvironment environment, ILogger<PluginActions> log, IHttpContextAccessor accessor)
{
    private readonly ITimeLimitedDataProtector protector = protection.CreateProtector("lwc-plugin-action-v1").ToTimeLimitedDataProtector();
    private sealed record Preview(string Subject, string Action, Guid Id, JsonElement Values,
        LongevitymaxxingCheckInDraft? Existing, string? Slug, string? ImageId);

    public async Task<CallToolResult> RunAsync(string subject, PluginTool tool, JsonElement input, CancellationToken ct)
    {
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == subject, ct);
        if (account == null) throw new UnauthorizedAccessException();
        var challenge = account.Reviewer ? services.GetRequiredService<ReviewChallenge>().Service :
            services.GetRequiredService<LongevitymaxxingChallengeService>();
        string? token = challenge.LinkedParticipant(account.Email);
        if (tool.Name == "get_my_progress")
            return Result(Progress(challenge, token, account.Reviewer));
        if (!tool.Write) return Show(account, challenge, token, tool.Name["preview_".Length..], input);

        var preview = JsonSerializer.Deserialize<Preview>(protector.Unprotect(input.Text("ticket")), Json)!;
        if (subject != preview.Subject || tool.Name != "confirm_" + preview.Action) throw new UnauthorizedAccessException();
        if (preview.Action == "guess" && (!athletes.TryGetProfileImageId(preview.Slug!, out var currentImage) || currentImage != preview.ImageId))
            throw new PluginInputException("Portrait changed. Start a new round.");
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { preview.Id, subscribe = input.Flag("subscribe"), guess = input.Number("guess") })));
        var receipt = new ActionReceipt { Id = preview.Id.ToString("N"), ExpiresUtc = DateTime.UtcNow.AddHours(1), Fingerprint = fingerprint };
        await db.Receipts.Where(r => r.ExpiresUtc < DateTime.UtcNow).ExecuteDeleteAsync(ct);
        // A unique insert wins even when a double tap arrives on a second connection.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT OR IGNORE INTO Receipts (Id,Fingerprint,ExpiresUtc)
            VALUES ({receipt.Id},{fingerprint},{receipt.ExpiresUtc})
            """, ct);
        if (inserted == 0)
        {
            var saved = await db.Receipts.SingleAsync(r => r.Id == receipt.Id, ct);
            if (saved.Fingerprint != fingerprint) return Error("That card already confirmed a different choice.");
            return saved.Outcome == null ? Error("This request has already started. Check the latest state before retrying.")
                : Result(JsonSerializer.Deserialize<JsonElement>(saved.Outcome));
        }

        object result;
        try
        {
            result = await ApplyAsync(account, challenge, token, preview, input);
        }
        catch (InvalidOperationException)
        {
            return Error("The item changed or is no longer eligible. Check the latest dates, answers and text before making another preview.");
        }
        // Keep only the acknowledgement, not a copy of the participant's private state.
        var outcome = JsonSerializer.Serialize(result, Json);
        await db.Receipts.Where(r => r.Id == receipt.Id).ExecuteUpdateAsync(x => x.SetProperty(r => r.Outcome, outcome), CancellationToken.None);
        return Result(result);
    }

    private static object Progress(LongevitymaxxingChallengeService challenge, string? token, bool reviewer)
    {
        if (token == null) return new { joined = false, source = Site + "/longevitymaxxing" };
        var state = challenge.GetParticipantState(token);
        var row = state.Public.Leaderboard.FirstOrDefault(r => r.ParticipantId == state.Participant.Id);
        return new
        {
            kind = "progress", joined = true, participant = state.Participant.Id, state.Participant.DisplayName, state.Participant.TimeZoneId,
            reviewer, demoThreads = reviewer ? state.SystemDiscussionPosts.Select(p => PluginQueries.Thread(new(null, p))) : null,
            remarks = state.Notes.Where(n => n.ParticipantId == state.Participant.Id)
                .Select(n => new { day = n.ChallengeDay, note = PluginPrivacy.ForDisplay(n.Note) }),
            reminders = !state.Participant.ChallengeEmailsStopped, state.Garden, state.Public.ScoringWindow,
            standing = row == null ? null : PluginQueries.ChallengeRow(row),
            days = state.EligibleDays.Select(d => new { day = d.ChallengeDay, d.Date, d.CountsForScore,
                existing = d.Existing is { } e ? new { e.Sleep, e.Exercise, e.Nutrition, e.Vices, note = PluginPrivacy.ForDisplay(e.Note) } : null }),
            source = Site + "/longevitymaxxing"
        };
    }

    private CallToolResult Show(LinkedAccount account, LongevitymaxxingChallengeService challenge,
        string? token, string action, JsonElement input)
    {
        string? slug = null, imageId = null, portrait = null, date = null;
        string? recipient = null;
        LongevitymaxxingCheckInDraft? existing = null;
        if (action is not ("join" or "newsletter" or "profile_update" or "guess") && token == null)
            throw new PluginInputException("Join the Longevitymaxxing Challenge first.");
        if (action == "join" && token != null) throw new PluginInputException("Already participating. Open your progress.");
        if (action == "remarks")
        {
            var post = challenge.LinkedRemarks(token!, input.Number("day"));
            date = post.Date;
            if ((post.Note ?? "") != (input.Optional("original") ?? ""))
                throw new PluginInputException("Check the existing remarks in your progress first.");
        }
        if (action == "check_in")
        {
            var day = challenge.GetParticipantState(token!).EligibleDays.FirstOrDefault(d => d.ChallengeDay == input.Number("day"))
                ?? throw new PluginInputException("Choose an eligible day from your progress.");
            date = day.Date;
            existing = day.Existing is { } old ? old with { Images = [] } : null;
            if (new[] { "sleep", "exercise", "nutrition", "vices" }.Any(x => input.Number(x) is < 0 or > 2))
                throw new PluginInputException("Use No, Somewhat or Yes for all four habits.");
        }
        if (action == "guess")
        {
            var candidates = athletes.GetAthletesSnapshot().OfType<JsonObject>().Where(a => a["ProfilePic"] != null).ToArray();
            if (candidates.Length == 0) throw new PluginInputException("No available portrait.");
            slug = input.Optional("athlete") is string key ? AthleteSlug.Normalize(key) :
                candidates[RandomNumberGenerator.GetInt32(candidates.Length)]["AthleteSlug"]!.GetValue<string>();
            if (athletes.GetAthleteSnapshot(slug)?["ProfilePic"]?.GetValue<string>() is not string url ||
                !athletes.TryGetProfileImageId(slug, out imageId) || !Uri.TryCreate(new Uri(Site), url, out var picture) ||
                picture.GetLeftPart(UriPartial.Authority) != Site) throw new PluginInputException("Choose a current athlete with a portrait.");
            portrait = picture.AbsoluteUri;
        }
        if (action == "profile_update") _ = Profile(account, input);
        if (action == "reply")
        {
            var thread = challenge.GetDiscussionThread(input.Text("participant"), input.Number("day"), input.Optional("systemPost"));
            date = thread.Note?.Date ?? thread.SystemPost?.Date;
            recipient = thread.Note?.DisplayName ?? thread.SystemPost?.DisplayName;
            if (input.Optional("replyTo") is string parent)
            {
                var replies = thread.Note?.Replies ?? thread.SystemPost?.Replies ?? [];
                recipient = replies.FirstOrDefault(r => r.Id == parent && !r.IsDeleted && !r.IsArchived)?.DisplayName
                    ?? throw new PluginInputException("Reopen the thread and choose a current reply.");
            }
        }
        var preview = new Preview(account.Id, action, Guid.NewGuid(), input, existing, slug, imageId);
        var ticket = protector.Protect(JsonSerializer.Serialize(preview, Json), TimeSpan.FromMinutes(10));
        return Result(new
        {
            kind = "confirmation", action, date, recipient = PluginPrivacy.ForDisplay(recipient),
            values = action == "guess" ? null : (JsonElement?)input,
            reviewer = account.Reviewer, previous = existing == null ? null : existing with { Note = PluginPrivacy.ForDisplay(existing.Note) },
            status = "Awaiting confirmation in the card. Nothing submitted."
        }, new JsonObject { ["ticket"] = ticket, ["portrait"] = portrait });
    }

    private async Task<object> ApplyAsync(LinkedAccount account, LongevitymaxxingChallengeService challenge,
        string? token, Preview preview, JsonElement confirmation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var v = preview.Values;
        var id = preview.Id.ToString("D");
        var day = v.Number("day");
        if (preview.Action is not ("newsletter" or "join" or "guess" or "profile_update") && token == null)
            throw new UnauthorizedAccessException();

        string message;
        switch (preview.Action)
        {
            case "join":
                await challenge.JoinVerifiedAsync(account.Email, v.Text("displayName"), v.Text("timeZone"), ct);
                message = "Joined the Challenge.";
                if (confirmation.Flag("subscribe"))
                    message += await Newsletter(account, true, ct) ? " Newsletter enabled." : " Newsletter signup failed.";
                break;
            case "time_zone":
                challenge.EditParticipant(new(token!, v.Text("timeZone")));
                message = "Time zone saved.";
                break;
            case "reminders":
                challenge.SetReminders(token!, v.Flag("enabled"));
                message = v.Flag("enabled") ? "Reminders enabled." : "Reminders stopped.";
                break;
            case "newsletter":
                if (!await Newsletter(account, v.Flag("enabled"), ct)) throw new PluginInputException("Could not update newsletter settings.");
                message = v.Flag("enabled") ? "Subscribed." : "Unsubscribed.";
                break;
            case "check_in":
                var state = challenge.SaveLinkedCheckIn(new(token!, day, v.Number("sleep"), v.Number("exercise"),
                    v.Number("nutrition"), v.Number("vices"), v.Optional("note") ?? preview.Existing?.Note, id), preview.Existing);
                var row = state.Public.Leaderboard.FirstOrDefault(r => r.ParticipantId == state.Participant.Id);
                return new { kind = "saved", message = "Check-in saved.", day, state.Garden, row?.CurrentStreak, row?.TotalPoints, account.Reviewer };
            case "remarks":
                challenge.EditDiscussionPost(new(token!, day, v.Optional("original"), v.Optional("note")));
                message = "Remarks saved.";
                break;
            case "reply":
                challenge.SubmitDiscussionReply(new(token!, v.Text("participant"), day, v.Text("body"), id,
                    v.Optional("systemPost"), v.Optional("replyTo")));
                message = "Reply posted.";
                break;
            case "edit_reply":
                challenge.EditDiscussionReply(new(token!, v.Text("replyId"), v.Text("body"), OriginalBody: v.Text("original")));
                message = "Reply edited.";
                break;
            case "delete_reply":
                challenge.DeleteDiscussionReply(new(token!, v.Text("replyId")) { ExpectedBody = v.Text("original") });
                message = "Reply deleted.";
                break;
            case "profile_update":
                var profile = Profile(account, v);
                profile.SubmissionId = preview.Id.ToString();
                if (!account.Reviewer)
                {
                    var response = await SiteController<ApplicationController>().Application(profile, ct);
                    if (response is not OkObjectResult { Value: ApplicationSubmissionResponse { Success: true, PaymentRequired: false } })
                        throw new PluginInputException("Profile request could not be confirmed. Check your email before retrying.");
                }
                message = account.Reviewer ? "Demo request recorded locally." : "Request sent for review. Your published profile has not changed.";
                break;
            case "guess":
                var guess = confirmation.Number("guess");
                if (guess is < 10 or > 110) throw new PluginInputException("Enter a guess between 10 and 110.");
                if (account.Reviewer) return new { kind = "saved", message = "Demo only. No vote recorded.", actualAge = athletes.GetActualAge(preview.Slug!) };
                var vote = SiteController<GuessController>().RecordGuess(preview.Slug!, guess, preview.ImageId, preview.Id, "mcp:" + account.Id);
                if (vote is not OkObjectResult ok) throw new PluginInputException("Portrait changed. Start a new round.");
                var data = JsonSerializer.SerializeToElement(ok.Value, Json);
                return new { kind = "saved", message = data.Flag("guessAccepted") ? "Vote counted." : "Vote not counted.",
                    actualAge = data.GetProperty("actualAge"), crowdAge = data.GetProperty("crowdAge"), count = data.GetProperty("crowdCount") };
            default: throw new UnauthorizedAccessException();
        }
        return new { kind = "saved", message, account.Reviewer };
    }

    private T SiteController<T>() where T : ControllerBase
    {
        var controller = ActivatorUtilities.CreateInstance<T>(services);
        controller.ControllerContext = new ControllerContext { HttpContext = accessor.HttpContext! };
        return controller;
    }

    private async Task<bool> Newsletter(LinkedAccount account, bool enabled, CancellationToken ct)
    {
        if (account.Reviewer)
        {
            account.DemoNewsletter = enabled;
            await db.SaveChangesAsync(ct);
            return true;
        }
        var error = enabled ? await NewsletterService.SubscribeAsync(account.Email, log, environment, ct)
            : await NewsletterService.UnsubscribeAsync(account.Email, log, environment, ct);
        return error is null or "This email is already subscribed.";
    }

    private ApplicantData Profile(LinkedAccount account, JsonElement v)
    {
        var slug = AthleteSlug.Normalize(v.Text("athlete"));
        var current = athletes.GetAthleteSnapshot(slug) ?? throw new PluginInputException("Choose an active athlete.");
        if (!account.Reviewer && !(current["MediaContact"]?.GetValue<string>() ?? "").Trim().Equals(account.Email, StringComparison.OrdinalIgnoreCase))
            throw new PluginInputException("Unable to verify profile ownership. Use the LWC athlete dashboard.");
        if (v.EnumerateObject().Count() < 2 || v.EnumerateObject().Any(p => string.IsNullOrWhiteSpace(p.Value.GetString())) ||
            (v.Optional("personalLink") is { } url && (!Uri.TryCreate(url, UriKind.Absolute, out var link) || link.Scheme != "https" || link.UserInfo != "")) ||
            (v.Optional("flag") is { } flag && !Flags.Flag.Contains(flag)))
            throw new PluginInputException("Supply non-empty profile changes with a valid flag and HTTPS link.");
        return new ApplicantData
        {
            Name = current["Name"]!.GetValue<string>(), AccountEmail = account.Email,
            DisplayName = v.Optional("displayName"), Why = v.Optional("why"), PersonalLink = v.Optional("personalLink"),
            Flag = v.Optional("flag"), Division = v.Optional("division")
        };
    }
}

// Reviewer authentication is disabled without a configured password. All demo mutations stay isolated.
internal sealed class ReviewChallenge(DatabaseManager live, Config config, IHttpClientFactory clients, IWebHostEnvironment environment,
    ILongevitymaxxingEmailSender sender, ILogger<LongevitymaxxingChallengeService> logger) : IDisposable
{
    private readonly Lazy<DatabaseManager> storage = new(() =>
        new DatabaseManager(dbPath: Path.Combine(Path.GetDirectoryName(live.DbPath)!, "plugin-review.db")));
    private readonly object sync = new();
    private LongevitymaxxingChallengeService? service;
    internal LongevitymaxxingChallengeService Service
    {
        get { lock (sync) return service ??= new(storage.Value, config, clients, environment, sender, logger); }
    }
    public void Dispose() { if (storage.IsValueCreated) storage.Value.Dispose(); }
}
