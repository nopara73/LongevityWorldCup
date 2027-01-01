using System.Text;

namespace LongevityWorldCup.Website.Business;

internal sealed record SubmissionConfirmationEmail(string Subject, string Text, string Html)
{
    private const string DefaultCommunitySlackInviteUrl = "https://join.slack.com/t/tumblebit/shared_invite/zt-2wzmjg6tg-PRup8nbL7GxViJzofNoBFQ";
    private const string CommunitySlackInvitationText = "Want to hang out with other longevity athletes? Join the #longevity-world-cup room on the TumbleBit Slack!";
    private const string ProMerchCouponCode = "TR784DS7";
    private const string ProMerchStoreUrl = "https://merch.longevityworldcup.com/";
    private const string ProMerchCouponHeading = "Your Pro athlete perk: 10% off all merch";
    private const string ProMerchCouponText = ProMerchCouponHeading + "\n\n" +
        "Use " + ProMerchCouponCode + " at checkout in the Longevity World Cup merch store (" + ProMerchStoreUrl + "). The code doesn’t expire.\n\n" +
        "Thanks to Klaus Townsend for making this possible!";

    internal static SubmissionConfirmationEmail Create(
        SubmissionKind kind,
        string? applicantName,
        string? checkoutLink = null,
        bool paymentUnavailable = false,
        bool isPro = false,
        string? slackInviteUrl = null,
        string? labId = null)
    {
        var (subject, first, second) = kind switch
        {
            SubmissionKind.Application => (
                "Your Longevity World Cup application was received",
                "Application received",
                "We'll review it and email you in 1–2 days."),
            SubmissionKind.ResultUpload => (
                "Your Longevity World Cup result upload was received",
                "We received your Longevity World Cup result upload and proof.",
                "We'll review it and update your athlete profile if the result is accepted."),
            SubmissionKind.EditRequest => (
                "Your Longevity World Cup change request was received",
                "We received your Longevity World Cup profile change request.",
                "We'll review it and update your athlete profile if the changes are accepted."),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        var name = string.IsNullOrWhiteSpace(applicantName) ? "there" : applicantName.Trim();
        var greeting = $"Hey {name},";
        var text = new StringBuilder().AppendLine(greeting).AppendLine().AppendLine(first).AppendLine(second);
        var html = new TransactionalEmail(subject).Greeting(greeting).Headline(first).Paragraph(second);

        if (kind != SubmissionKind.EditRequest)
        {
            if (paymentUnavailable)
            {
                const string notice = "Your payment link is unavailable. We'll email you the next step.";
                text.AppendLine().AppendLine(notice);
                html.Notice(notice);
            }
            else if (!string.IsNullOrWhiteSpace(checkoutLink))
            {
                var url = checkoutLink.Trim();
                if (kind == SubmissionKind.Application)
                {
                    const string action = "Complete payment";
                    const string note = "Already paid? You're all set.";
                    text.AppendLine().AppendLine(action).AppendLine(url).AppendLine(note);
                    html.Action(action, url, caption: note);
                }
                else
                {
                    text.AppendLine().AppendLine("If you haven't paid yet, complete your payment here:").AppendLine(url);
                    html.Action("complete your payment here", url, before: "If you haven't paid yet,");
                }
            }
        }

        if (isPro)
        {
            text.AppendLine().AppendLine(ProMerchCouponText);
            html.Panel(ProMerchCouponHeading,
                TransactionalEmail.PanelParagraph(
                    $"Use {TransactionalEmail.Code(ProMerchCouponCode)} at checkout in the " +
                    $"{TransactionalEmail.Link(ProMerchStoreUrl, "Longevity World Cup merch store")}. The code doesn’t expire.") +
                TransactionalEmail.PanelParagraph("Thanks to Klaus Townsend for making this possible!", muted: true));
        }

        const string closing = "Questions, concerns, or signs of aging? Reply to this email.";
        var slack = string.IsNullOrWhiteSpace(slackInviteUrl) ? DefaultCommunitySlackInviteUrl : slackInviteUrl.Trim();
        text.AppendLine().AppendLine(closing)
            .AppendLine()
            .AppendLine(CommunitySlackInvitationText)
            .AppendLine(slack)
            .AppendLine()
            .AppendLine("Longevity World Cup");

        var linkedSlackInvitation =
            $"Want to hang out with other longevity athletes? Join the {TransactionalEmail.Whole("#longevity-world-cup")} room on the " +
            $"{TransactionalEmail.Link(slack, "TumbleBit Slack")}!";

        html.Closing(closing, linkedSlackInvitation);
        if (labId is not null)
        {
            var reference = $"Lab ID: {labId}";
            text.AppendLine(reference);
            html.FooterText(reference);
        }

        return new(subject, text.ToString(), html.Render());
    }
}
