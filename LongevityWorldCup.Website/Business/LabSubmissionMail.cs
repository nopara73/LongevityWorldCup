using System.IO.Compression;
using System.Text.Json;
using LongevityWorldCup.Website.Controllers;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;
using MimeKit;

namespace LongevityWorldCup.Website.Business;

internal sealed class LabSubmissionMail(Config config, SubmissionConfirmationStore confirmations)
{
    private MimeMessage Message(string? recipient, string subject)
    {
        var message = new MimeMessage { Subject = subject };
        message.From.Add(new MailboxAddress("Longevity World Cup", config.EmailFrom!.Trim()));
        message.To.Add(new MailboxAddress("", recipient!.Trim()));
        return message;
    }

    // One self-contained ZIP per email, with global page numbers and no access
    // tokens. Leave headroom for MIME base64, headers and the second body part.
    private static IEnumerable<(int First, int Count)> Batches(IReadOnlyList<ApplicationImage> pages)
    {
        const int limit = 15 * 1024 * 1024;
        int first = 0, size = 0;
        for (var i = 0; i < pages.Count; i++)
        {
            var length = pages[i].Bytes.Length;
            if (i > first && size + length > limit)
            {
                yield return (first, i - first);
                first = i;
                size = 0;
            }
            size += length;
        }
        if (first < pages.Count) yield return (first, pages.Count - first);
    }

    private static byte[] PrivateLabs(LabSubmission lab, IReadOnlyList<ApplicationImage> pages, int first, int count)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var json = zip.CreateEntry("case.json").Open())
                JsonSerializer.Serialize(json, new
                {
                    lab.Id, lab.Clock, lab.Birth, lab.DrawDate, lab.Email, lab.ReceivedAt, lab.PageCount
                }, JsonSerializerOptions.Web);
            for (var i = first; i < first + count; i++)
            {
                var page = pages[i];
                using var stream = zip.CreateEntry($"proof_{i + 1}.{page.Extension}", CompressionLevel.NoCompression).Open();
                stream.Write(page.Bytes);
            }
        }
        return output.ToArray();
    }

    internal void Staff(SqliteTransaction tx, LabSubmission lab, DateTimeOffset now,
        IReadOnlyList<ApplicationImage>? originals = null, byte[]? archive = null)
    {
        if (originals is not null && (originals.Count != lab.PageCount || lab.Panel is not null))
            throw new InvalidOperationException("Invalid private lab attachment.");
        var application = lab.Application;
        var track = lab.IsProEntry(now) ? "Pro" : lab.IsBortz ? "All-time · bortz" : "Amateur";
        var subject = application is null ? $"[LWC26] Labs received · {track} · {lab.Id[..8]}"
            : SmtpApplicationPaymentEmailSender.BuildSubject(application.Data.Name);
        var notice = application is null ? "received" : archive is null ? "pending" : "application";
        var headline = application is null ? "Labs received" : archive is null ? "Application received" : "Application files ready";
        var pages = lab.PageCount == 1 ? "1 page" : $"{lab.PageCount} pages";
        var contact = $"Account email: {lab.Email}";
        var reference = $"Lab ID: {lab.Id}";
        var attachArchive = archive is { Length: <= 16 * 1024 * 1024 };
        var filename = attachArchive ? application!.FolderKey + ".zip" : null;
        var summary = application is null ? null : Audit(lab, application, filename);
        var batches = originals is null ? [(First: 0, Count: 0)] : Batches(originals).ToArray();

        for (int i = 0; i < batches.Length; i++)
        {
            var part = batches.Length == 1 ? "" : $" · Part {i + 1} of {batches.Length}";
            using var message = Message(config.EmailTo, subject + part);
            message.ReplyTo.Add(new MailboxAddress("", lab.Email));
            var html = new TransactionalEmail(subject).Greeting($"{track} · {application?.Data.Name ?? pages}{part}")
                .Headline(headline).Paragraph(contact).Meta(reference);
            var text = new System.Text.StringBuilder().AppendLine(headline + part).AppendLine(contact).AppendLine(reference);
            var body = new BodyBuilder();

            if (originals is not null)
            {
                var suffix = batches.Length == 1 ? "" : $"-{i + 1}-of-{batches.Length}";
                var (first, count) = batches[i];
                var zip = PrivateLabs(lab, originals, first, count);
                body.Attachments.Add($"private-labs-{lab.Id}{suffix}.zip", zip, new ContentType("application", "zip"));
                var range = batches.Length == 1 ? pages : count == 1
                    ? $"page {first + 1} of {lab.PageCount}" : $"pages {first + 1}–{first + count} of {lab.PageCount}";
                var attached = $"Private lab report attached ({range}). Blood draw: {lab.DrawDate}.";
                text.AppendLine(attached);
                html.Paragraph(attached);
            }
            if (application is null)
            {
                const string due = "Send the private result within 1–2 days, even if the athlete doesn't apply or pay.";
                const string reply = "If anything is missing, reply to the athlete.";
                text.AppendLine(due).AppendLine(reply);
                html.Paragraph(due).Closing(reply, "");
            }
            else
            {
                var status = archive is null ? "The athlete ZIP will follow once the results are ready."
                    : attachArchive ? "The athlete ZIP is attached." : "The ZIP is too large for email. Retrieve it with Athlete Processor.";
                text.AppendLine(status).AppendLine().AppendLine(summary);
                html.Paragraph(status).Audit(summary!);
                if (attachArchive)
                    body.Attachments.Add(filename!, archive!, new ContentType("application", "zip"));
            }
            body.TextBody = text.ToString();
            body.HtmlBody = html.Render();
            message.Body = body.ToMessageBody();
            var key = $"{lab.Id}:{notice}" + (i == 0 ? "" : $":{i + 1}");
            confirmations.QueueLabMessage(tx, key, message, now, discardAfterSend: originals is not null);
        }
    }

    private static string Audit(LabSubmission lab, LabApplication application, string? filename)
    {
        var data = application.Data;
        var differences = lab.Panel is null ? default : SubmittedAgeDifferenceCalculator.Calculate(lab.Birth, [lab.Panel], true, lab.IsBortz);
        return ApplicationController.BuildApplicationAuditEmailBody(data, lab.Email, data.PersonalLink,
            application.FolderKey, filename, [], application.PaymentDue,
            differences.PhenoDifference?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            differences.BortzDifference?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            SubmissionKind.Application, null, lab.PageCount, application.SubmittedAtUtc);
    }

    internal void Result(SqliteTransaction tx, LabSubmission lab, string token, DateTimeOffset now)
    {
        // A fragment keeps the private key out of web server logs and referrers.
        var link = $"{SitemapService.SiteBaseUrl}/lab-result#{token}";
        const string subject = "Your Longevity World Cup result is ready";
        const string note = "This private link is valid for 30 days. Please keep it to yourself.";
        const string closing = "Questions, concerns, or signs of aging? Reply to this email.";
        using var message = Message(lab.Email, subject);
        message.Body = new BodyBuilder
        {
            TextBody = $"{subject}\n\nView my result\n{link}\n\n{note}\n\nLab ID: {lab.Id}\n\n{closing}",
            HtmlBody = new TransactionalEmail(subject).Greeting("Hey there,").Headline("Your result is ready")
                .Action("View my result", link).Paragraph(note).Meta($"Lab ID: {lab.Id}").Closing(closing, "").Render()
        }.ToMessageBody();
        confirmations.QueueLabMessage(tx, lab.Id + ":result", message, now);
    }

    internal static byte[] Archive(LabSubmission lab, Func<int, ApplicationImage> image)
    {
        var application = lab.Application!;
        var data = application.Data;
        data.Biomarkers = [lab.Panel!];
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var json = archive.CreateEntry("athlete.json").Open())
                JsonSerializer.Serialize(json, ApplicationController.PublicApplication(data, data.DisplayName, data.PersonalLink));
            for (var i = 0; i <= lab.PageCount; i++)
            {
                var file = image(i);
                var name = i == 0 ? application.FolderKey : $"proof_{i}";
                using var stream = archive.CreateEntry($"{name}.{file.Extension}", CompressionLevel.NoCompression).Open();
                stream.Write(file.Bytes);
            }
        }
        return output.ToArray();
    }
}
