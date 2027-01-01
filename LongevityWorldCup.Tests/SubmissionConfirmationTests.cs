using System.Net;
using System.Text;
using System.Text.Json;
using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Controllers;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using MimeKit;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection("SMTP environment")]
public sealed class SubmissionConfirmationTests
{
    [Theory]
    [InlineData("application", "paid", false)]
    [InlineData("application", "paid", true)]
    [InlineData("application", "unavailable", false)]
    [InlineData("application", "unavailable", true)]
    [InlineData("application", "free", false)]
    [InlineData("application", "free", true)]
    [InlineData("result", "free", false)]
    [InlineData("result", "free", true)]
    [InlineData("edit", "free", false)]
    [InlineData("edit", "free", true)]
    public async Task AcceptedPaths_RetryReceiptAfterRestart_WithoutRepeatingSubmissionOrPayment(string kind, string payment, bool archive)
    {
        using var f = new Fixture();
        f.Provider.Unavailable = payment == "unavailable";
        var controller = f.Controller(archive);
        var submitted = Applicant(kind, payment);
        submitted.AccountEmail = "athlete@example.test";
        var originalJson = JsonSerializer.Serialize(submitted); // Controller normalizes its working DTO.
        var response = Assert.IsType<ApplicationSubmissionResponse>(Assert.IsType<OkObjectResult>(
            await controller.Application(submitted, CancellationToken.None)).Value);
        Assert.True(response.Success);
        Assert.Equal(payment != "free", response.PaymentRequired);
        Assert.Equal(payment == "unavailable" ? true : (bool?)null, response.PaymentUnavailable);
        Assert.Equal(payment == "paid" ? "fixture-invoice" : null, response.InvoiceId);
        Assert.Equal(payment == "paid" ? "https://pay.example.test/i/fixture" : null, response.CheckoutLink);
        Assert.Equal(archive ? 1 : 0, controller.Archives);
        Assert.Equal(response, controller.ResponseAtSuccessReport);
        Assert.NotNull(controller.SuccessMetadata);
        Assert.Equal(!archive, controller.SuccessMetadata["auditEmailDelivered"]);
        Assert.Equal(archive, controller.SuccessMetadata["archivedFallback"]);
        if (payment == "unavailable") Assert.Equal("unavailable", controller.SuccessMetadata["paymentState"]);
        Assert.Equal("applicant_ada.zip", controller.AttachmentName);
        if (archive)
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(f.Environment.ContentRootPath, "saved.zip")), controller.AttachmentBytes);
        if (kind != "application") Assert.Null(response.ProfileImageId);
        else if (archive)
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(f.Environment.ContentRootPath, "saved.zip"));
            var portrait = Assert.Single(zip.Entries, entry => entry.Name.EndsWith(".webp", StringComparison.Ordinal)
                && !entry.Name.StartsWith("proof_", StringComparison.Ordinal));
            await using var bytes = await portrait.OpenAsync();
            var publishedId = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(bytes));
            Assert.Equal(publishedId, response.ProfileImageId);
        }
        Assert.Equal(1, controller.AuditAttempts);
        var receipt = Assert.IsType<SubmissionConfirmation>(f.Store.Get("submission-1"));
        Assert.Equal(response, receipt.Response);
        Assert.Equal("Pending", receipt.State);
        using var original = MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(receipt.Message!)));
        Assert.Equal("sender@example.test", Assert.Single(original.From.Mailboxes).Address);
        Assert.Equal("Longevity World Cup", Assert.Single(original.From.Mailboxes).Name);
        Assert.Equal("athlete@example.test", Assert.Single(original.To.Mailboxes).Address);
        Assert.Equal("", Assert.Single(original.To.Mailboxes).Name);
        Assert.Contains(kind == "result" ? "result upload" : kind == "edit" ? "change request" : "application", original.Subject);
        Assert.Contains("Questions, concerns, or signs of aging? Reply to this email.", original.TextBody);
        if (payment == "paid") Assert.Contains(response.CheckoutLink!, original.TextBody);
        if (payment == "unavailable") Assert.Contains("Your payment link is unavailable. We'll email you the next step.", original.TextBody);

        f.Smtp.ConnectFailure = new IOException("private-address@example.test connection failed");
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal("Pending", f.Store.Get("submission-1")!.State);
        Assert.Equal(0, f.Smtp.SendCalls);
        f.Restart(); // New database connection, retry store, cache and dispatcher.
        var retryController = f.Controller(archive);
        var retried = Assert.IsType<OkObjectResult>(await retryController.Application(
            JsonSerializer.Deserialize<ApplicantData>(originalJson)!, CancellationToken.None));
        Assert.Equal(response, retried.Value);
        Assert.Equal(0, retryController.AuditAttempts);
        Assert.Equal(payment == "free" ? 0 : 1, f.Provider.CreateCalls);
        Assert.Equal(payment == "free" ? 0 : 1, f.Database.Run(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM ApplicationPayments";
            return Convert.ToInt32(command.ExecuteScalar());
        }));
        f.Smtp.ConnectFailure = null;
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal("Sent", f.Store.Get("submission-1")!.State);
        Assert.Equal(original.MessageId, f.Smtp.MessageId);
        Assert.Equal(original.TextBody, f.Smtp.TextBody);
        Assert.Equal(original.HtmlBody, f.Smtp.HtmlBody);
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(1, f.Smtp.SendCalls);
    }

    [Theory]
    [InlineData("application", true)]
    [InlineData("result", false)]
    [InlineData("result", true)]
    [InlineData("edit", false)]
    [InlineData("edit", true)]
    public async Task OnlyNewApplicationsSubscribeReceiptAddresses(string kind, bool submitEmail)
    {
        const string email = "athlete@example.test";
        using var f = new Fixture(email);
        if (kind != "application")
        {
            Assert.Null(await NewsletterService.SubscribeAsync(email, f.Log, f.Environment));
            Assert.Null(await NewsletterService.UnsubscribeAsync(email, f.Log, f.Environment));
        }

        var request = Applicant(kind, "free");
        request.AccountEmail = submitEmail ? email : null;
        Assert.IsType<OkObjectResult>(await f.Controller().Application(request, CancellationToken.None));
        Assert.Equal(submitEmail ? "Pending" : "Skipped", f.Store.Get("submission-1")!.State);
        var path = Path.Combine(f.Environment.ContentRootPath, "AppData", "subscriptions.txt");
        var subscriptions = await File.ReadAllLinesAsync(path);
        if (kind == "application") Assert.Equal(email, Assert.Single(subscriptions));
        else Assert.Empty(subscriptions);
    }

    [Fact]
    public async Task RejectedApplicationDoesNotSubscribeTheApplicant()
    {
        using var f = new Fixture();
        // Both the operator email and the fallback archive are unavailable.
        Directory.CreateDirectory(Path.Combine(f.Environment.ContentRootPath, "saved.zip"));
        var result = await f.Controller(archive: true).Application(Applicant("application", "free"), CancellationToken.None);
        Assert.Equal(500, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Null(f.Store.Get("submission-1"));
        Assert.False(File.Exists(Path.Combine(f.Environment.ContentRootPath, "AppData", "subscriptions.txt")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.test/contact")]
    [InlineData("press@example.test")]
    public async Task NoTrustworthyExistingAddress_SavesResponseWithoutQueuingOrGuessing(string? contact)
    {
        using var f = new Fixture(contact);
        var request = Applicant("edit", "free");
        request.MediaContact = "new-unverified@example.test";
        Assert.IsType<OkObjectResult>(await f.Controller().Application(request, CancellationToken.None));
        var receipt = f.Store.Get("submission-1")!;
        Assert.Equal("Skipped", receipt.State);
        Assert.Null(receipt.Message);
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(0, f.Smtp.ConnectCalls);
    }

    [Fact]
    public async Task LegacyCachedResponse_IsReturnedWithoutCreatingHistoricalReceipt()
    {
        using var f = new Fixture();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var legacy = new ApplicationSubmissionRetryStore(cache, f.Responses, f.Clock);
        var request = Applicant("application", "free");
        request.SubmissionId = "historical";
        request.Why = "Santé & longevity <3";
        // Recreate a receipt from the previous buffered JSON writer.
        var json = JsonSerializer.SerializeToUtf8Bytes(request, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(json));
        await using (var lease = await legacy.AcquireAsync("historical", fingerprint, CancellationToken.None))
            lease.Complete(Response);
        var controller = f.Controller();
        var replay = Assert.IsType<OkObjectResult>(await controller.Application(request, default));
        Assert.Equal(Response, replay.Value);
        Assert.Equal(0, controller.AuditAttempts);
        Assert.Equal(Response, await f.Retries.GetCompletedResponseAsync("historical", CancellationToken.None));
        Assert.Null(f.Store.Get("historical"));
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(0, f.Smtp.ConnectCalls);
    }

    [Fact]
    public async Task FileCleanup_UsesReceiptExpiryEvenIfARestoreChangedTheTimestamp()
    {
        using var f = new Fixture();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var files = new ApplicationSubmissionRetryStore(cache, f.Responses, f.Clock);
        await using (var first = await files.AcquireAsync("first", "fingerprint", default))
            first.Complete(Response);
        var path = Assert.Single(Directory.GetFiles(f.Responses, "*.json"));
        File.SetLastWriteTimeUtc(path, f.Clock.GetUtcNow().UtcDateTime.AddDays(-60));

        // Cross the cleanup interval so the restored timestamp is actually examined.
        f.Clock.Advance(TimeSpan.FromHours(1));
        await using (var other = await files.AcquireAsync("other", "fingerprint", default))
            other.Complete(Response);
        Assert.Equal(Response, await f.Retries.GetCompletedResponseAsync("first", default));
        var otherPath = Assert.Single(Directory.GetFiles(f.Responses, "*.json"), file => file != path);

        f.Clock.Advance(ApplicationSubmissionRetryStore.CompletedSubmissionLifetime - TimeSpan.FromMinutes(30));
        await using (var last = await files.AcquireAsync("last", "fingerprint", default))
            last.Complete(Response);
        Assert.False(File.Exists(path));
        Assert.Null(await f.Retries.GetCompletedResponseAsync("first", default));
        Assert.True(File.Exists(otherPath));

        // Pruning just ran. Reads must still discard a receipt the instant it expires.
        f.Clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Null(await files.GetCompletedResponseAsync("other", default));
        Assert.False(File.Exists(otherPath));
    }

    [Fact]
    public async Task AtomicCompletion_RecoversWithoutResponseFiles_AndCannotChangeRecipientOnRetry()
    {
        using var f = new Fixture();
        f.Queue();
        using var otherMessage = Message("other@example.test");
        f.Store.Complete("submission-1", "different-payload", Response with { InvoiceId = "other" }, otherMessage, f.Clock.GetUtcNow());
        f.Restart();
        await using var lease = await f.Retries.AcquireAsync("submission-1", "fingerprint", CancellationToken.None);
        Assert.Equal(Response, lease.CachedResponse);
        Assert.False(lease.ShouldProcess);
        Assert.Contains("athlete@example.test", f.Store.Get("submission-1")!.Message);
        Assert.DoesNotContain("other@example.test", f.Store.Get("submission-1")!.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnreadableConfirmation_ReusesAValidFileOrPausesUntilStorageRecovers(bool fileAvailable)
    {
        using var f = new Fixture();
        var submitted = Applicant("application", "paid");
        var payload = JsonSerializer.Serialize(submitted);
        var first = f.Controller();
        var accepted = Assert.IsType<ApplicationSubmissionResponse>(Assert.IsType<OkObjectResult>(
            await first.Application(submitted, default)).Value);
        Assert.Equal(1, first.AuditAttempts);
        Assert.Equal(1, f.Provider.CreateCalls);
        f.Restart();
        if (!fileAvailable) File.Delete(Assert.Single(Directory.GetFiles(f.Responses, "*.json")));

        // Hide the real table behind an unreadable one on this connection.
        f.Database.Run(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = "CREATE TEMP TABLE SubmissionConfirmations (UnexpectedColumn TEXT);";
            command.ExecuteNonQuery();
        });
        var controller = f.Controller();
        var request = new ApplicationSubmissionStatusRequest { SubmissionId = "submission-1" };
        var retry = await controller.Application(JsonSerializer.Deserialize<ApplicantData>(payload)!, default);
        var status = await controller.SubmissionStatus(request, default);
        if (fileAvailable)
        {
            Assert.Equal(accepted, Assert.IsType<OkObjectResult>(retry).Value);
            Assert.Equal(accepted, Assert.IsType<OkObjectResult>(status).Value);
        }
        else
        {
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<StatusCodeResult>(retry).StatusCode);
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<StatusCodeResult>(status).StatusCode);
            Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        }
        Assert.Equal(0, controller.AuditAttempts);

        f.Restart();
        var recovered = f.Controller();
        Assert.Equal(accepted, Assert.IsType<OkObjectResult>(await recovered.SubmissionStatus(request, default)).Value);
        Assert.Equal(accepted, Assert.IsType<OkObjectResult>(await recovered.Application(
            JsonSerializer.Deserialize<ApplicantData>(payload)!, default)).Value);
        Assert.Equal(0, recovered.AuditAttempts);
        Assert.Equal(1, f.Provider.CreateCalls);
    }

    [Fact]
    public async Task ParallelWorkersOnDifferentConnections_ClaimOnlyOnce()
    {
        using var f = new Fixture();
        f.Queue();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Smtp.DuringSend = async ct => { entered.SetResult(); await release.Task.WaitAsync(ct); };
        var first = f.Dispatcher().RunOnceAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var otherDatabase = new DatabaseManager(dbPath: f.DbPath);
        var otherStore = new SubmissionConfirmationStore(otherDatabase);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => f.Dispatcher(otherStore).RunOnceAsync()));
        Assert.Equal(1, f.Smtp.SendCalls);
        release.SetResult();
        await first;
        Assert.Equal("Sent", otherStore.Get("submission-1")!.State);
    }

    [Theory]
    [InlineData(false, "Sent")]
    [InlineData(true, "Uncertain")]
    public async Task RestartDuringLease_RecoversBeforeDispatch_ButNeverReplaysAmbiguousDispatch(bool sending, string expected)
    {
        using var f = new Fixture();
        f.Queue();
        var lease = f.Store.TryClaim(f.Store.Get("submission-1")!.SubmissionKey, f.Clock.GetUtcNow())!;
        if (sending) f.Store.Save(lease, lease.Receipt with { State = "Sending", Attempts = 1 }, f.Clock.GetUtcNow(), release: false);
        f.Restart();
        f.Clock.Advance(SubmissionConfirmationStore.LeaseDuration.Add(TimeSpan.FromSeconds(1)));
        Assert.Throws<InvalidOperationException>(() => f.Store.Save(lease, lease.Receipt with { State = "Sending" }, f.Clock.GetUtcNow(), release: false));
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(expected, f.Store.Get("submission-1")!.State);
        Assert.Equal(sending ? 0 : 1, f.Smtp.SendCalls);
    }

    [Theory]
    [InlineData("reject", "Pending")]
    [InlineData("lost-data-ack", "Uncertain")]
    [InlineData("quit", "Sent")]
    public async Task SmtpAcceptanceBoundary_DistinguishesRejectedData_AmbiguousAcceptance_AndFailedQuit(string failure, string expected)
    {
        using var f = new Fixture();
        f.Queue();
        if (failure == "reject") f.Smtp.SendFailure = new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, (SmtpStatusCode)451, "private@example.test rejected");
        if (failure == "lost-data-ack") f.Smtp.SendFailure = new IOException("private@example.test DATA acknowledgement lost");
        if (failure == "quit") f.Smtp.DisconnectFailure = new IOException("private@example.test QUIT failed");
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(expected, f.Store.Get("submission-1")!.State);
        Assert.DoesNotContain(f.Log.Messages, value => value.Contains("private@example.test"));
        f.Smtp.SendFailure = null;
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(failure == "reject" ? 2 : 1, f.Smtp.SendCalls);
    }

    [Theory]
    [InlineData(false, "Pending")]
    [InlineData(true, "Uncertain")]
    public async Task Cancellation_PreservesDurableStateAccordingToDispatchBoundary(bool duringSend, string expected)
    {
        using var f = new Fixture();
        f.Queue();
        using var cancellation = new CancellationTokenSource();
        Task Cancel(CancellationToken ct) { cancellation.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        if (duringSend) f.Smtp.DuringSend = Cancel;
        else f.Smtp.DuringConnect = Cancel;
        await f.Dispatcher().RunOnceAsync(cancellation.Token);
        Assert.Equal(expected, f.Store.Get("submission-1")!.State);
        f.Restart();
        f.Smtp.DuringConnect = null;
        f.Smtp.DuringSend = null;
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(duringSend ? "Uncertain" : "Sent", f.Store.Get("submission-1")!.State);
    }

    [Fact]
    public async Task PersistentFailure_UsesBackoffAndStopsAtBoundedAttemptLimit()
    {
        using var f = new Fixture();
        f.Queue();
        f.Smtp.ConnectFailure = new IOException("offline");
        for (var i = 1; i <= SubmissionConfirmationStore.MaximumAttempts; i++)
        {
            var before = f.Clock.GetUtcNow();
            await f.Dispatcher().RunOnceAsync();
            var receipt = f.Store.Get("submission-1")!;
            Assert.Equal(i, receipt.Attempts);
            Assert.True(receipt.NextAttemptUtc > before);
            await f.Dispatcher().RunOnceAsync();
            Assert.Equal(i, f.Smtp.ConnectCalls);
            f.Clock.Advance(receipt.NextAttemptUtc - before);
        }
        Assert.Equal("Exhausted", f.Store.Get("submission-1")!.State);
        f.Restart();
        f.Smtp.ConnectFailure = null;
        f.Clock.Advance(TimeSpan.FromDays(1));
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(0, f.Smtp.SendCalls);
    }

    [Theory]
    [InlineData("invalid-json")]
    [InlineData("mismatched-key")]
    [InlineData("ambiguous-dispatch")]
    public async Task UnreadableReceipt_NeverSendsOrBlocksTheNextConfirmation(string fault)
    {
        using var f = new Fixture();
        f.Queue();
        f.Database.Run(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = fault switch
            {
                "invalid-json" => "UPDATE SubmissionConfirmations SET Data='{';",
                "mismatched-key" => "UPDATE SubmissionConfirmations SET Data=json_set(Data, '$.SubmissionKey', 'another');",
                _ => "UPDATE SubmissionConfirmations SET State='Sending';"
            };
            command.ExecuteNonQuery();
        });
        f.Clock.Advance(TimeSpan.FromSeconds(1));
        using var message = Message("second@example.test");
        f.Store.Complete("submission-2", "second", Response, message, f.Clock.GetUtcNow());

        await f.Dispatcher().RunOnceAsync();

        Assert.Equal(1, f.Smtp.SendCalls);
        Assert.Equal("Sent", f.Store.Get("submission-2")!.State);
        Assert.DoesNotContain(f.Log.Messages, entry => entry.Contains("@example.test", StringComparison.Ordinal));
        await Assert.ThrowsAsync<SubmissionRecoveryException>(() =>
            f.Retries.GetCompletedResponseAsync("submission-1", default).AsTask());
    }

    [Fact]
    public async Task ConfirmationExpiringDuringAuthenticationCannotTransmit()
    {
        using var f = new Fixture();
        f.Queue();
        f.Clock.Advance(ApplicationSubmissionRetryStore.CompletedSubmissionLifetime - TimeSpan.FromSeconds(1));
        f.Smtp.DuringConnect = _ => { f.Clock.Advance(TimeSpan.FromSeconds(1)); return Task.CompletedTask; };

        await f.Dispatcher().RunOnceAsync();

        Assert.Equal(0, f.Smtp.SendCalls);
        Assert.Equal("Exhausted", f.Store.Get("submission-1")!.State);
    }

    [Fact]
    public async Task AMessageCopiedFromADifferentSubmissionDoesNotReachSmtp()
    {
        using var f = new Fixture();
        f.Queue();
        using var other = Message("other@example.test");
        other.MessageId = "lwc-submission-other@longevityworldcup.com";
        f.Database.Run(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = "UPDATE SubmissionConfirmations SET Data=json_set(Data, '$.Message', $other);";
            command.Parameters.AddWithValue("$other", other.ToString());
            command.ExecuteNonQuery();
        });

        await f.Dispatcher().RunOnceAsync();

        Assert.Equal(0, f.Smtp.ConnectCalls);
        Assert.Equal("Exhausted", f.Store.Get("submission-1")!.State);
        Assert.Equal(Response, await f.Retries.GetCompletedResponseAsync("submission-1", default));
        Assert.DoesNotContain(f.Log.Messages, entry => entry.Contains("other@example.test", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExpiredLeaseCannotTransmitAfterSlowAuthentication()
    {
        using var f = new Fixture();
        f.Queue();
        f.Smtp.DuringConnect = _ => { f.Clock.Advance(TimeSpan.FromMinutes(3)); return Task.CompletedTask; };
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Dispatcher().RunOnceAsync());
        Assert.Equal(0, f.Smtp.SendCalls);
        f.Smtp.DuringConnect = null;
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal("Sent", f.Store.Get("submission-1")!.State);
    }

    [Fact]
    public async Task ParallelApplicationRetries_AndCanceledPostAcceptanceReporting_DoNotRepeatAcceptedWork()
    {
        using var f = new Fixture();
        var controller = f.Controller();
        controller.CancelSuccessReport = true;
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => controller.Application(Applicant("application", "paid"), CancellationToken.None)));
        foreach (var result in results)
            Assert.True(Assert.IsType<ApplicationSubmissionResponse>(Assert.IsType<OkObjectResult>(result).Value).Success);
        Assert.Equal(1, controller.AuditAttempts);
        Assert.Equal(1, f.Provider.CreateCalls);
        Assert.Equal("Pending", f.Store.Get("submission-1")!.State);
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(1, f.Smtp.SendCalls);
    }

    [Fact]
    public async Task ResponseExpiry_DoesNotResetDeliveryTombstoneOrResendHistoricalReceipt()
    {
        using var f = new Fixture();
        f.Queue();
        await f.Dispatcher().RunOnceAsync();
        f.Clock.Advance(ApplicationSubmissionRetryStore.CompletedSubmissionLifetime.Add(TimeSpan.FromDays(1)));
        f.Queue();
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal("Sent", f.Store.Get("submission-1")!.State);
        Assert.Equal(1, f.Smtp.SendCalls);
    }

    [Fact]
    public async Task RegisteredWorker_RecoversPendingReceiptAtHostStartup()
    {
        using var f = new Fixture();
        f.Queue();
        await using var factory = new TestWebApplicationFactory(builder =>
        {
            builder.UseSetting("EnableSubmissionConfirmations", "true");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SubmissionConfirmationStore>();
                services.AddSingleton(f.Store);
                services.RemoveAll<ISubmissionConfirmationSender>();
                services.AddSingleton<ISubmissionConfirmationSender>(f.Sender());
                services.RemoveAll<Config>();
                services.AddSingleton(f.Config);
            });
        });
        _ = factory.Services;
        await f.Smtp.Delivered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, f.Smtp.SendCalls);
    }

    private static ApplicationSubmissionResponse Response => new(true, false, null, null);
    private static MimeMessage Message(string email = "athlete@example.test")
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("Longevity World Cup", "sender@example.test"));
        message.To.Add(new MailboxAddress("", email));
        message.Subject = "Your Longevity World Cup application was received";
        message.Body = new BodyBuilder { TextBody = "receipt text", HtmlBody = "<p>receipt text</p>" }.ToMessageBody();
        return message;
    }

    [Theory]
    [InlineData("application", "<0,1 mg/dL", "lab reported <0,1 mg/dL. LWC used 1 mg/L")]
    [InlineData("result", "negative", "lab reported negative. LWC used its default of 1 mg/L")]
    [InlineData("result", "<4 mg/dL", null)]
    public async Task OperatorGetsOnlyMatchingCrpNotes_InEmailAndRecoveryArchive(string kind, string report, string? expected)
    {
        using var fixture = new Fixture();
        var applicant = Applicant(kind, "free");
        applicant.Biomarkers![0].CrpMgL = 1;
        applicant.CrpReports = new() { ["2026-02-02"] = report };
        var controller = fixture.Controller(archive: true);
        Assert.IsType<OkObjectResult>(await controller.Application(applicant, CancellationToken.None));
        using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(fixture.Environment.ContentRootPath, "saved.zip"));
        if (expected is null)
        {
            Assert.DoesNotContain("lab reported", controller.AuditBody!);
            Assert.Empty(zip.Comment);
        }
        else
        {
            Assert.Contains(expected, controller.AuditBody!);
            Assert.Contains(expected, zip.Comment);
        }
        using var data = JsonDocument.Parse(zip.GetEntry("athlete.json")!.Open());
        Assert.Equal(1, data.RootElement.GetProperty("Biomarkers")[0].GetProperty("CrpMgL").GetDouble());
        Assert.DoesNotContain(report, data.RootElement.GetRawText());
    }

    [Fact]
    public async Task ApplicationReviewLinkUsesTheArchiveNameEvenWithAdjacentSeparators()
    {
        using var fixture = new Fixture();
        var applicant = Applicant("application", "free");
        applicant.Name = "François - Li";

        var controller = fixture.Controller();
        controller.Request.Host = new HostString("review.example", 8080);
        controller.Request.Scheme = "http";
        Assert.IsType<OkObjectResult>(await controller.Application(applicant, CancellationToken.None));
        Assert.Equal("francois_-_li.zip", controller.AttachmentName);
        Assert.Contains("Profile URL: https://longevityworldcup.com/athlete/francois---li", controller.AuditBody!);
        Assert.Contains("Profile slug: francois---li", controller.AuditBody!);
    }

    [Theory]
    [InlineData("applicant-ada")]
    [InlineData("original_folder")]
    public async Task EditArchiveUpdatesTheExistingAthleteEvenIfTheirNameBuildsADifferentPath(string folder)
    {
        using var fixture = new Fixture();
        var root = Path.Combine(fixture.Environment.WebRootPath, "athletes");
        var original = Path.Combine(root, folder);
        Directory.Move(Path.Combine(root, "applicant_ada"), original);
        var applicant = Applicant("edit", "free");
        applicant.ProfilePic = Applicant("application", "free").ProfilePic;

        var controller = fixture.Controller(archive: true);
        Assert.IsType<OkObjectResult>(await controller.Application(applicant, CancellationToken.None));
        Assert.Equal(folder + ".zip", controller.AttachmentName);
        Assert.Contains("/athlete/" + folder.Replace('_', '-'), controller.AuditBody!);
        var archive = Path.Combine(fixture.Environment.ContentRootPath, "saved.zip");
        Assert.True(LongevityWorldCup.ApplicationReviewer.Program.TryApplyApplication(
            fixture.Environment.ContentRootPath, archive, original, out var reason), reason);
        Assert.True(File.Exists(Path.Combine(original, folder + ".webp")));
        using var data = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(original, "athlete.json")));
        Assert.Equal(applicant.Why, data.RootElement.GetProperty("Why").GetString());
    }

    [Fact]
    public async Task SubmissionFailureDiagnosticsKeepTheCauseWithoutConfigurationMailOrArchiveDetails()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller(archive: true);
        controller.ConfigFailure = new InvalidOperationException("private@example.test configuration");
        var request = Applicant("application", "free");
        request.SubmissionId = "private@example.test";

        var failure = Assert.IsType<ObjectResult>(await controller.Application(request, default));
        Assert.Equal(500, failure.StatusCode);
        Assert.DoesNotContain("private", Assert.IsType<string>(failure.Value));
        Assert.Contains(fixture.Log.Messages, line => line.Contains(nameof(InvalidOperationException)));

        controller.ConfigFailure = null;
        Assert.IsType<OkObjectResult>(await controller.Application(request, default));
        Assert.Contains(fixture.Log.Messages, line => line.Contains(nameof(IOException)));
        Assert.Contains(fixture.Log.Messages, line => line.Contains("ArchiveSaved=True"));
        Assert.DoesNotContain(fixture.Log.Messages, line => line.Contains("@example.test")
            || line.Contains(fixture.Environment.ContentRootPath));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task LabEntry_ReviewAndApplyCanFinishInEitherOrder(bool reviewFirst, bool resultInWelcome)
    {
        using var f = new Fixture();
        var store = new LabSubmissionStore(f.Database, f.Clock, f.Config, f.Store);
        var labs = new LabsController(store, f.Clock, new ApplicationPaymentStore(f.Database), f.Provider, f.Config,
            new MutableAthleteSnapshot([]), Microsoft.Extensions.Logging.Abstractions.NullLogger<LabsController>.Instance);
        var applicant = Applicant("application", "paid");
        applicant.Why = "Zürich – Bogotá";
        var token = new string('a', 64);
        if (reviewFirst)
        {
            using var second = new Image<Rgb24>(48, 48);
            using var bytes = new MemoryStream();
            second.SaveAsPng(bytes);
            applicant.ProofPics!.Add("data:image/png;base64," + Convert.ToBase64String(bytes.ToArray()));
        }
        var request = new LabsController.Intake(token, "pheno", applicant.DateOfBirth!, "2026-02-02",
            applicant.AccountEmail!, applicant.ProofPics!);
        Assert.IsType<OkObjectResult>(labs.Submit(request, default));
        Assert.IsType<OkObjectResult>(labs.Submit(request, default));
        Assert.IsType<ConflictObjectResult>(labs.Submit(request with { AccountEmail = "other@example.test" }, default));
        var entry = Assert.Single(store.Pending());
        MimeMessage Mail(string key)
        {
            var queued = f.Store.Get(key)!;
            using var bytes = new MemoryStream(Encoding.UTF8.GetBytes(queued.Message!));
            var message = MimeMessage.Load(bytes);
            Assert.Contains($"Lab ID: {entry.Id}", message.TextBody);
            Assert.Contains($"Lab ID: {entry.Id}", message.HtmlBody);
            Assert.DoesNotContain(entry.ApplicationId, message.TextBody);
            Assert.DoesNotContain(token, message.TextBody);
            Assert.DoesNotContain(token, message.HtmlBody);
            return message;
        }
        using var received = Mail($"labs:{entry.Id}:received");
        Assert.Equal(request.AccountEmail, Assert.Single(received.ReplyTo.Mailboxes).Address);
        Assert.Contains($"Account email: {request.AccountEmail}", received.TextBody);
        Assert.Contains($"Account email: {request.AccountEmail}", received.HtmlBody);
        Assert.Contains(reviewFirst ? "(2 pages)" : "(1 page)", received.TextBody);
        Assert.Contains("1–2 days", received.TextBody);
        Assert.DoesNotContain("/internal/", received.HtmlBody);
        void CheckPrivateZip(MimeMessage email)
        {
            var attachment = Assert.IsType<MimePart>(Assert.Single(email.Attachments));
            Assert.Equal($"private-labs-{entry.Id}.zip", attachment.FileName);
            using var content = new MemoryStream();
            attachment.Content!.DecodeTo(content);
            using var zip = new System.IO.Compression.ZipArchive(content);
            Assert.Equal(entry.PageCount + 1, zip.Entries.Count);
            Assert.Null(zip.GetEntry("athlete.json"));
            using var details = new StreamReader(zip.GetEntry("case.json")!.Open());
            var metadata = details.ReadToEnd();
            Assert.Contains(entry.Id, metadata);
            Assert.DoesNotContain(token, metadata);
            Assert.DoesNotContain(entry.ApplicationId, metadata);
            for (int i = 1; i <= entry.PageCount; i++)
            {
                var image = store.Image(entry.Id, i)!;
                using var page = zip.GetEntry($"proof_{i}.{image.Extension}")!.Open();
                using var bytes = new MemoryStream();
                page.CopyTo(bytes);
                Assert.Equal(image.Bytes, bytes.ToArray());
            }
        }
        CheckPrivateZip(received);
        Assert.Empty(store.Pending(entry.Id));
        Assert.Null(store.ForResult(token));
        Assert.Null(store.ForApplicant(entry.Id));
        Assert.IsType<OkObjectResult>(labs.Progress(new(token, 0, new LabDraft(4, "Ada"), null)));
        Assert.IsType<ConflictObjectResult>(labs.Progress(new(token, 0, new LabDraft(1), null)));

        var panel = new BiomarkerData { Date = request.DrawDate, AlbGL = 45, CreatUmolL = 80, GluMmolL = 5,
            CrpMgL = 1, Wbc1000cellsuL = 6, LymPc = 30, McvFL = 90, RdwPc = 13, AlpUL = 60 };
        using var cleared = new Image<Rgb24>(64, 64);
        using var proof = new MemoryStream();
        cleared.SaveAsPng(proof);
        var review = new LabProcessorCommand.Review(panel, ["data:image/png;base64," + Convert.ToBase64String(proof.ToArray())], true);
        JsonElement Process(string action, string? digest = null) =>
            JsonSerializer.SerializeToElement(LabProcessorCommand.Run(new(action, entry.Id, review, digest), store), JsonSerializerOptions.Web);
        void Review()
        {
            review = review with { ProofChecked = false };
            Assert.True(Process("preview").TryGetProperty("error", out _));
            review = review with { ProofChecked = true };
            var action = resultInWelcome ? "prepare-application" : "send-approved";
            var previewAction = !reviewFirst && !resultInWelcome ? "preview-result" : "preview";
            var initial = Process(previewAction);
            Assert.Equal(resultInWelcome, initial.GetProperty("preview").GetProperty("resultInWelcome").GetBoolean());
            if (resultInWelcome)
            {
                panel.Date = "2026-01-09";
                Assert.True(Process("preview").TryGetProperty("error", out _));
                review = review with { SubmittedDrawDate = request.DrawDate };
                Assert.True(Process(action, initial.GetProperty("approval").GetString()).TryGetProperty("error", out _));
            }
            var digest = Process(previewAction).GetProperty("approval").GetString();
            Assert.True(Process(resultInWelcome ? "send-approved" : "prepare-application", digest).TryGetProperty("error", out _));
            panel.AlbGL = 48;
            Assert.True(Process(action, digest).TryGetProperty("error", out _));
            Assert.Null(f.Store.Get($"labs:{entry.Id}:result"));
            panel.AlbGL = 45;
            Assert.Equal(!resultInWelcome, Process(action, digest).GetProperty("queued").GetBoolean());
            Assert.True(Process(action, digest).TryGetProperty("error", out _));
            Assert.Equal(panel.Date, store.ForReview(entry.Id)!.DrawDate);
            if (resultInWelcome)
            {
                Assert.Null(f.Store.Get($"labs:{entry.Id}:result"));
                return;
            }
            using var message = Mail($"labs:{entry.Id}:result");
            Assert.Empty(message.Attachments);
            Assert.Equal(request.AccountEmail, Assert.Single(message.To.Mailboxes).Address);
            var key = message.TextBody!.Split("/lab-result#")[1][..64];
            Assert.NotEqual(token, key);
            Assert.Equal(entry.Id, store.ForResult(key)?.Id);
            Assert.DoesNotContain(token, message.TextBody);
        }
        if (reviewFirst) Review();

        applicant.LabToken = token;
        applicant.Biomarkers = null;
        applicant.ProofPics = null;
        applicant.DateOfBirth = null;
        var controller = f.Controller(labs: store);
        Assert.IsType<BadRequestObjectResult>(await controller.Application(applicant, default));
        applicant.SubmissionId = entry.ApplicationId;
        var payload = JsonSerializer.Serialize(applicant);
        var result = Assert.IsType<ApplicationSubmissionResponse>(Assert.IsType<OkObjectResult>(
            await controller.Application(applicant, default)).Value);
        Assert.True(result.PaymentRequired);
        Assert.Equal(0, controller.AuditAttempts);
        using var confirmation = Mail(entry.ApplicationId);
        Assert.Empty(confirmation.Attachments);
        Assert.Equal(request.AccountEmail, Assert.Single(confirmation.To.Mailboxes).Address);
        Assert.Contains(result.CheckoutLink!, confirmation.TextBody);
        var payment = new ApplicationPaymentStore(f.Database).GetUniqueBySubmission(entry.ApplicationId)!;
        Assert.Null(payment.PaidInvoice);
        Assert.Equal(entry.Id, payment.LabId);
        // Replay the invoice step alone, as after a crash before the receipt was saved.
        var recoveredInvoice = await controller.CreateBtcpayInvoiceAsync(f.Config, applicant, 10m,
            request.AccountEmail, SubmissionKind.Application, default, entry.Id);
        Assert.True(recoveredInvoice.Success);
        Assert.Equal(result.InvoiceId, recoveredInvoice.InvoiceId);
        Assert.Equal(1, f.Provider.CreateCalls);
        var paid = BtcpayInvoiceClient.ParseInvoiceJson("""{"status":"Settled","paidAmount":"10","currency":"USD"}""");
        using var notification = SmtpApplicationPaymentEmailSender.BuildMessage(f.Config, payment with { PaidInvoice = paid });
        Assert.Contains($"Lab ID: {entry.Id}", notification.TextBody);
        Assert.Contains($"Lab ID: {entry.Id}", notification.HtmlBody);
        var pendingKey = $"labs:{entry.Id}:pending";
        if (!reviewFirst)
        {
            Assert.True(Process("archive").TryGetProperty("error", out _));
            Assert.Null(f.Store.Get($"labs:{entry.Id}:application"));
            using var pending = Mail(pendingKey);
            Assert.Equal("[LWC26] Application: Applicant Ada", pending.Subject);
            Assert.Equal(f.Config.EmailTo, Assert.Single(pending.To.Mailboxes).Address);
            Assert.Equal(request.AccountEmail, Assert.Single(pending.ReplyTo.Mailboxes).Address);
            Assert.DoesNotContain("/internal/", pending.HtmlBody);
            Assert.Contains("Application received", pending.HtmlBody);
            Assert.Contains("Payment due: USD", pending.TextBody);
            Assert.Contains(applicant.Why, pending.TextBody);
            Assert.DoesNotContain("Attachment filename", pending.TextBody);
            Assert.DoesNotContain("No biomarkers submitted", pending.TextBody);
            Assert.Empty(pending.Attachments);
            Assert.Equal(result, Assert.IsType<OkObjectResult>(await controller.Application(
                JsonSerializer.Deserialize<ApplicantData>(payload)!, default)).Value);
            // Reproduce an older accepted application with no staff notification.
            f.Database.RunDurable(db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = """
                    UPDATE LabSubmissions SET Data=json_remove(Data, '$.Application.SubmittedAtUtc');
                    DELETE FROM SubmissionConfirmations WHERE SubmissionKey=$key;
                    """;
                command.Parameters.AddWithValue("$key", SubmissionConfirmationStore.Key(pendingKey));
                command.ExecuteNonQuery();
            });
            f.Clock.Advance(TimeSpan.FromMinutes(5));
            store.RecoverMissingApplicationNotices();
            using var recovered = Mail(pendingKey);
            CheckPrivateZip(recovered);
            Assert.Contains("Application received", recovered.TextBody);
            await f.Dispatcher().RunOnceAsync();
            store.RecoverMissingApplicationNotices();
            var status = Process("status");
            Assert.Equal("Sent", status.GetProperty("staffApplicationDelivery").GetString());
            Assert.Equal("Sent", status.GetProperty("applicantReceiptDelivery").GetString());
            Assert.Equal(3, f.Smtp.SendCalls);
            f.Clock.Advance(TimeSpan.FromHours(2));
            Review();
        }
        else Assert.Null(f.Store.Get(pendingKey));

        using var reviewed = Mail($"labs:{entry.Id}:application");
        Assert.Contains("Application files ready", reviewed.TextBody);
        Assert.Contains("Application files ready", reviewed.HtmlBody);
        Assert.Contains("Pheno age difference:", reviewed.TextBody);
        Assert.Equal("applicant_ada.zip", Assert.IsType<MimePart>(Assert.Single(reviewed.Attachments)).FileName);
        await f.Dispatcher().RunOnceAsync();
        var delivery = Process("status");
        Assert.Equal(resultInWelcome, delivery.GetProperty("resultInWelcome").GetBoolean());
        Assert.Equal(resultInWelcome ? null : "Sent", delivery.GetProperty("resultDelivery").GetString());
        Assert.Equal("Sent", delivery.GetProperty("reviewedArchiveDelivery").GetString());
        var expectedSends = reviewFirst || resultInWelcome ? 4 : 5;
        Assert.Equal(expectedSends, f.Smtp.SendCalls);
        Assert.Empty(store.Pending());
        Assert.Equal(proof.ToArray(), store.Image(entry.Id, 1)!.Bytes);
        Assert.Null(f.Store.Get($"labs:{entry.Id}:received")!.Message);
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(Process("archive").GetProperty("bytes").GetBytesFromBase64()));
        using var json = new StreamReader(archive.GetEntry("athlete.json")!.Open());
        var published = await json.ReadToEndAsync();
        Assert.Contains(panel.Date!, published);
        Assert.Contains("Wbc1000cellsuL", published);
        Assert.DoesNotContain("AccountEmail", published);
        Assert.DoesNotContain(token, published);
        Assert.DoesNotContain(entry.Id, published);

        f.Restart();
        store = new LabSubmissionStore(f.Database, f.Clock, f.Config, f.Store);
        Assert.Equal(result, Assert.IsType<OkObjectResult>(await f.Controller(labs: store)
            .Application(JsonSerializer.Deserialize<ApplicantData>(payload)!, default)).Value);
        Assert.Equal(1, f.Provider.CreateCalls);
        await f.Dispatcher().RunOnceAsync();
        Assert.Equal(expectedSends, f.Smtp.SendCalls);
        f.Clock.Advance(TimeSpan.FromDays(31));
        Assert.Null(store.ForApplicant(token));
        store.RemoveExpired();
        Assert.Null(store.Image(entry.Id, 1));
        Assert.Null(f.Store.Get($"labs:{entry.Id}:result")?.Message);
        Assert.Null(f.Store.Get(pendingKey)?.Message);
        Assert.Null(f.Store.Get($"labs:{entry.Id}:application")!.Message);
    }

    [Theory]
    [InlineData("2026-12-31", false, false, 100)]
    [InlineData("2026-12-31", true, false, 100)]
    [InlineData("2027-01-01", false, false, 10)]
    [InlineData("2027-01-01", true, false, 10)]
    [InlineData("2027-01-01", false, true, 0)]
    public async Task BortzFeesFollowTheDrawOnTheInvoice(string date, bool upload, bool update, int amount)
    {
        using var f = new Fixture();
        f.Clock.Advance(SeasonFinalizerService.ClosesAtUtc.AddDays(-8) - f.Clock.GetUtcNow());
        var applicant = Applicant(update ? "result" : "application", "paid");
        var panel = ApplicationPaymentPolicyTests.CompleteBortzBiomarkers();
        panel.Date = date;
        applicant.PaymentOffer = new() { OfferType = "pro", AmountUsd = 100, Source = "join-game" };
        var store = new LabSubmissionStore(f.Database, f.Clock, f.Config, f.Store);
        var labs = new LabsController(store, f.Clock, new ApplicationPaymentStore(f.Database), f.Provider, f.Config,
            new MutableAthleteSnapshot([]), Microsoft.Extensions.Logging.Abstractions.NullLogger<LabsController>.Instance);
        if (upload)
        {
            applicant.LabToken = new string('b', 64);
            Assert.IsType<OkObjectResult>(labs.Submit(new(applicant.LabToken, "bortz", applicant.DateOfBirth!,
                date, applicant.AccountEmail!, applicant.ProofPics!, applicant.PaymentOffer), default));
            applicant.SubmissionId = Assert.Single(store.Pending()).ApplicationId;
            applicant.Biomarkers = null;
            applicant.ProofPics = null;
            applicant.DateOfBirth = null;
        }
        else
        {
            applicant.Biomarkers = [panel];
            applicant.ChronoBortzDifference = "-2";
        }

        var response = Assert.IsType<ApplicationSubmissionResponse>(Assert.IsType<OkObjectResult>(
            await f.Controller(labs: store).Application(applicant, default)).Value);
        Assert.Equal(amount > 0, response.PaymentRequired);
        Assert.Equal(amount == 0 ? 0 : 1, f.Provider.CreateCalls);
        Assert.Equal((decimal)amount, f.Provider.Amount);
        Assert.Equal(amount == 0 ? null : amount == 10 ? "amateur" : "pro", applicant.PaymentOffer?.OfferType);
        if (upload)
        {
            var entry = Assert.Single(store.Pending());
            var review = new LabProcessorCommand.Review(panel, Applicant("application", "paid").ProofPics!, true);
            var preview = JsonSerializer.SerializeToElement(LabProcessorCommand.Run(new("preview-result", entry.Id, review), store));
            Assert.Equal(JsonValueKind.Number, preview.GetProperty("preview").GetProperty("bortzAge").ValueKind);
            LabProcessorCommand.Run(new("send-approved", entry.Id, review, preview.GetProperty("approval").GetString()), store);
            using var bytes = new MemoryStream(Encoding.UTF8.GetBytes(f.Store.Get($"labs:{entry.Id}:result")!.Message!));
            using var message = MimeMessage.Load(bytes);
            var key = message.TextBody!.Split("/lab-result#")[1][..64];
            var result = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await labs.Result(new(key), default)).Value);
            Assert.Equal(amount == 100 ? "bortz" : "pheno", result.GetProperty("rankClock").GetString());
            Assert.Equal(JsonValueKind.Number, result.GetProperty("bortzAge").ValueKind);
            Assert.Equal(amount, result.GetProperty("amount").GetDecimal());
        }
    }

    private static ApplicantData Applicant(string kind, string payment)
    {
        using var image = new Image<Rgb24>(32, 32);
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        var picture = "data:image/png;base64," + Convert.ToBase64String(output.ToArray());
        var applicant = new ApplicantData { SubmissionId = "submission-1", Name = "Applicant Ada" };
        if (kind == "edit") { applicant.Why = "Updated motivation."; return applicant; }
        applicant.Biomarkers = [new BiomarkerData { Date = "2026-02-02", AlbGL = 45 }];
        applicant.ProofPics = [picture];
        if (kind == "result") return applicant;
        applicant.AccountEmail = "athlete@example.test";
        applicant.DateOfBirth = new DateOfBirthData { Year = 1980, Month = 1, Day = 2 };
        applicant.ProfilePic = picture;
        applicant.Division = "Open";
        applicant.Flag = "Cyberspace";
        applicant.Why = "Learning about health.";
        applicant.MediaContact = "athlete@example.test";
        if (payment == "free") applicant.FreePass = "fixture";
        return applicant;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "LwcConfirmationTests", Guid.NewGuid().ToString("N"));
        private MemoryCache _cache = new(new MemoryCacheOptions());
        public string DbPath => Path.Combine(_root, "receipts.db");
        public string Responses => Path.Combine(_root, "responses");
        public DatabaseManager Database { get; private set; }
        public SubmissionConfirmationStore Store { get; private set; }
        public ApplicationSubmissionRetryStore Retries { get; private set; }
        public ManualClock Clock { get; } = new();
        public FakeSmtp Smtp { get; } = new();
        public RecordingLog Log { get; } = new();
        public FakeProvider Provider { get; } = new();
        public Config Config { get; } = new()
        {
            EmailFrom = "sender@example.test", EmailTo = "reviewer@example.test", SmtpServer = "smtp.example.test",
            SmtpPort = 587, SmtpUser = "fixture", SmtpPassword = "fixture-only", BTCPayBaseUrl = "https://pay.example.test",
            BTCPayStoreId = "fixture", BTCPayGreenfieldApiKey = "fixture-only"
        };
        public TestEnvironment Environment { get; }

        public Fixture(string? contact = "athlete@example.test")
        {
            Database = new DatabaseManager(dbPath: DbPath);
            Store = new SubmissionConfirmationStore(Database);
            Retries = NewRetries();
            Environment = new TestEnvironment { ContentRootPath = _root, WebRootPath = Path.Combine(_root, "wwwroot") };
            var athlete = Path.Combine(Environment.WebRootPath, "athletes", "applicant_ada");
            Directory.CreateDirectory(athlete);
            File.WriteAllText(Path.Combine(athlete, "athlete.json"), JsonSerializer.Serialize(new { Name = "Applicant Ada", MediaContact = contact }));
        }
        private ApplicationSubmissionRetryStore NewRetries() => new(_cache, Responses, Clock, confirmations: Store);
        public void Restart()
        {
            Database.Dispose();
            _cache.Dispose();
            _cache = new MemoryCache(new MemoryCacheOptions());
            Database = new DatabaseManager(dbPath: DbPath);
            Store = new SubmissionConfirmationStore(Database);
            Retries = NewRetries();
        }
        public void Queue()
        {
            using var message = Message();
            Store.Complete("submission-1", "fingerprint", Response, message, Clock.GetUtcNow());
        }
        public SmtpSubmissionConfirmationSender Sender() => new(Log, () => Smtp);
        public SubmissionConfirmationDispatcher Dispatcher(SubmissionConfirmationStore? store = null)
            => new(store ?? Store, Sender(), Config, Clock, Log);
        public FixtureController Controller(bool archive = false, LabSubmissionStore? labs = null) => new(this, archive, labs)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        public void Dispose() { _cache.Dispose(); Database.Dispose(); Directory.Delete(_root, recursive: true); }
    }

    private sealed class FixtureController(Fixture f, bool archive, LabSubmissionStore? labs) : ApplicationController(f.Environment,
        f.Log, f.Retries, new ApplicationPaymentStore(f.Database), f.Provider, labs: labs, clock: f.Clock)
    {
        public string? AuditBody;
        public string? AttachmentName;
        public byte[]? AttachmentBytes;
        public int AuditAttempts;
        public int Archives;
        public bool CancelSuccessReport;
        public ApplicationSubmissionResponse? ResponseAtSuccessReport;
        public IReadOnlyDictionary<string, object?>? SuccessMetadata;
        internal override Task TrackApplicationEventAsync(string eventName, string component, string step,
            string outcome, string? errorCode, long? durationMs, IReadOnlyDictionary<string, object?>? metadata, CancellationToken ct)
        {
            if (eventName != "application_submit_succeeded") return Task.CompletedTask;
            ResponseAtSuccessReport = f.Store.Get("submission-1")?.Response;
            SuccessMetadata = metadata;
            return CancelSuccessReport
                ? Task.FromException(new OperationCanceledException("optional reporting canceled")) : Task.CompletedTask;
        }

        public Exception? ConfigFailure;
        internal override Task<Config> LoadSubmissionConfigAsync()
            => ConfigFailure is null ? Task.FromResult(f.Config) : Task.FromException<Config>(ConfigFailure);
        internal override Task SendEmailThroughSmtpAsync(Config config, MimeMessage message, CancellationToken ct = default)
        {
            AuditAttempts++;
            AuditBody = message.TextBody;
            var attachment = Assert.IsType<MimePart>(Assert.Single(message.Attachments));
            AttachmentName = attachment.FileName;
            if (archive)
            {
                using var bytes = new MemoryStream();
                attachment.Content!.DecodeTo(bytes);
                AttachmentBytes = bytes.ToArray();
            }
            Assert.Equal("reviewer@example.test", Assert.Single(message.To.Mailboxes).Address);
            return archive ? Task.FromException(new IOException("audit unavailable for private@example.test")) : Task.CompletedTask;
        }
        internal override async Task<string> PersistApplicationSubmissionArchiveAsync(string zipPath, string folderKey, string submissionId, CancellationToken ct)
        {
            Archives++;
            var destination = Path.Combine(f.Environment.ContentRootPath, "saved.zip");
            await System.IO.File.WriteAllBytesAsync(destination, await System.IO.File.ReadAllBytesAsync(zipPath, ct), ct);
            return destination;
        }
    }

    private sealed class FakeProvider : IBtcpayInvoiceClient
    {
        public int CreateCalls;
        public decimal Amount;
        public bool Unavailable;
        public Task<BtcpayInvoiceCreateResult> CreateInvoiceAsync(Config config, BtcpayInvoiceCreateRequest request, CancellationToken ct = default)
        {
            CreateCalls++;
            Amount = request.Amount;
            return Task.FromResult(Unavailable ? new BtcpayInvoiceCreateResult(false, null, null, "offline")
                : new BtcpayInvoiceCreateResult(true, "https://pay.example.test/i/fixture", "fixture-invoice", null));
        }
        public Task<BtcpayInvoiceLookupResult> GetInvoiceAsync(Config config, string invoiceId, CancellationToken ct = default)
        {
            Assert.Equal("fixture-invoice", invoiceId);
            return Task.FromResult(BtcpayInvoiceClient.ParseInvoiceJson(
                """{"status":"New","amount":10,"currency":"USD","checkoutLink":"https://pay.example.test/i/fixture"}"""));
        }
        public Task<BtcpayInvoiceRecoveryResult> FindInvoiceByOrderIdAsync(Config config, string orderId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeSmtp : SmtpClient
    {
        public Exception? ConnectFailure, SendFailure, DisconnectFailure;
        public Func<CancellationToken, Task>? DuringConnect, DuringSend;
        public int ConnectCalls, SendCalls;
        public string? MessageId, TextBody, HtmlBody;
        public TaskCompletionSource Delivered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken cancellationToken = default)
        {
            ConnectCalls++;
            Assert.Equal(SecureSocketOptions.StartTls, options);
            if (DuringConnect is not null) await DuringConnect(cancellationToken);
            if (ConnectFailure is not null) throw ConnectFailure;
        }
        public override Task AuthenticateAsync(Encoding encoding, ICredentials credentials, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public override async Task<SendResult> SendAsync(FormatOptions options, ISendRequest request, CancellationToken cancellationToken = default)
        {
            SendCalls++;
            if (DuringSend is not null) await DuringSend(cancellationToken);
            if (SendFailure is not null) throw SendFailure;
            var message = request.Message;
            MessageId = message.MessageId; TextBody = message.TextBody; HtmlBody = message.HtmlBody;
            Delivered.TrySetResult();
            return new SmtpSendResult(SmtpStatusCode.Ok, "Accepted", message.To.Mailboxes.ToArray(), []);
        }
        public override Task DisconnectAsync(bool quit, CancellationToken cancellationToken = default)
            => DisconnectFailure is null ? Task.CompletedTask : Task.FromException(DisconnectFailure);
        protected override void Dispose(bool disposing) { /* Fixture intentionally reuses the fake across restarts. */ }
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan amount) => _now += amount;
    }
    private sealed class RecordingLog : ILogger<SubmissionConfirmationDispatcher>, ILogger<SmtpSubmissionConfirmationSender>, ILogger<ApplicationController>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Assert.Null(exception);
            Messages.Add(formatter(state, exception));
        }
    }
    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "LongevityWorldCup.Tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
