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

    internal void Received(SqliteTransaction tx, LabSubmission lab, DateTimeOffset now)
    {
        using var message = Message(config.EmailTo, $"[LWC26] Labs received · {(lab.Pro ? "Pro" : "Amateur")} · {lab.Id[..8]}");
        message.ReplyTo.Add(new MailboxAddress("", lab.Email));
        message.Body = new TextPart("plain")
        {
            Text = $"""
                Review these {lab.PageCount} private lab pages and send the result within 1–2 days.
                {lab.ReviewLink}

                The applicant can continue to checkout while you review. A result is due even if they stop here.
                Check the draw date and remove private details before clearing proof for publication.
                If anything is missing, reply to the applicant. No result has been sent yet.
                """
        };
        confirmations.QueueLabMessage(tx, lab.Id + ":received", message, now);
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
            TextBody = $"{subject}\n\nView my result\n{link}\n\n{note}\n\n{closing}",
            HtmlBody = new TransactionalEmail(subject).Greeting("Hey there,").Headline("Your result is ready")
                .Action("View my result", link).Paragraph(note).Closing(closing, "").Render()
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

    internal void Application(SqliteTransaction tx, LabSubmission lab, byte[] archive, DateTimeOffset now)
    {
        var application = lab.Application!;
        var data = application.Data;
        var differences = SubmittedAgeDifferenceCalculator.Calculate(lab.Birth, [lab.Panel!], true, lab.Pro);
        var filename = application.FolderKey + ".zip";
        using var message = Message(config.EmailTo, SmtpApplicationPaymentEmailSender.BuildSubject(data.Name));
        message.ReplyTo.Add(new MailboxAddress("", lab.Email));
        var summary = ApplicationController.BuildApplicationAuditEmailBody(data, lab.Email, data.PersonalLink,
            application.FolderKey, filename, [], application.PaymentDue,
            differences.PhenoDifference?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            differences.BortzDifference?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            SubmissionKind.Application, null, lab.PageCount);
        var body = new BodyBuilder
        {
            TextBody = $"{summary}\nLab review and archive: {lab.ReviewLink}\nSubmission ID: {lab.ApplicationId}"
        };
        // Include the usual reviewer ZIP when it fits the mail provider's encoded limit.
        if (archive.Length <= 16 * 1024 * 1024)
            body.Attachments.Add(filename, archive, new ContentType("application", "zip"));
        message.Body = body.ToMessageBody();
        confirmations.QueueLabMessage(tx, lab.Id + ":application", message, now);
    }
}
