using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.Business;

// The shared HTML frame for every email sent to athletes. Plain-text bodies stay the source of the copy;
// this only arranges the same words. Every message opens the same way: the name with the crest at its far end,
// the greeting, then the news as the headline, all on the dark masthead. The main step follows directly, then
// the details, and the reply prompt closes the card on a quiet band. The name is text, so a client that blocks
// pictures still shows who is writing. Perks keep a coupon's dashed edge; a list of activity is a ruled sheet.
// Clients that run CSS animation (Apple Mail, iOS Mail) play a short arrival when
// the message opens: the bar's bright centre spreads out, the crest settles, the action glows once. Every
// frame of it is a complete email, so a client that stops it early still shows the whole frame. The motion
// sits in its own <style> block, so a client that rejects it keeps the dark-mode and phone rules.
// Table layout and inline styles keep it readable in clients that drop <style>; the <style> block adds
// dark-mode and phone refinements where clients support them.
internal sealed partial class TransactionalEmail
{
    internal const string LogoUrl = "https://longevityworldcup.com/assets/HdLogo_thumb_sm.png";
    internal const string SignOff = "Longevity World Cup";

    private const string FontStack = "Roboto,'Segoe UI',Helvetica,Arial,sans-serif";
    private const string Ink = "#17212b";
    private const string Muted = "#52606d";
    private const string Subtle = Muted;
    private const string OnChromeMuted = "#aebdca";
    private const string Canvas = "#f3f5f7";
    private const string Surface = "#ffffff";
    private const string SurfaceMuted = "#eef2f5";
    private const string SurfaceAccent = "#e7f7f8";
    private const string Border = "#d7e0e6";
    private const string Accent = "#087685";
    private const string AccentBright = "#19c3d1";
    private const string AccentDeep = "#065d68";
    private const string AccentLine = "#9fd8de";
    private const string Chrome = "#101820";
    private const string Warning = "#9a6700";
    private const string WarningSoft = "#fff4d6";

    private readonly string _title;
    // Each block and the space below it; the last one ends on the card's own padding.
    private readonly List<(string Html, int Gap)> _blocks = [];
    private readonly List<string> _footerItems = [];
    private string _greeting = "";
    private string? _headline;
    private string? _closing;

    internal TransactionalEmail(string title) => _title = title;

    internal static string Encode(string text) => WebUtility.HtmlEncode(text);

    // Without CSS, even one long participant name can widen every row of the email.
    // A 320px phone fits nine wide letters in a default h1, twice that in body text.
    [GeneratedRegex(@"[\p{L}\p{N}_]{10,}")]
    private static partial Regex LongWord();

    private static string EncodeWrappable(string text, int columns = 18)
    {
        var html = new StringBuilder();
        var start = 0;
        foreach (var word in LongWord().EnumerateMatches(text))
        {
            for (var i = word.Index + columns; i < word.Index + word.Length; i += columns)
            {
                html.Append(Encode(text[start..i])).Append("<wbr>");
                start = i;
            }
        }
        return html.Append(Encode(text[start..])).ToString();
    }

    // Chromium and WebKit break after the hyphens of 2026-10-20; keep dates on one line.
    private static string KeepDatesWhole(string encoded)
        => IsoDate().Replace(encoded, match => $"<span style=\"white-space:nowrap;\">{match.Value}</span>");

    [GeneratedRegex(@"\b\d{4}-\d{2}-\d{2}\b")]
    private static partial Regex IsoDate();

    // A name that should not break at its hyphens where the line has room for it.
    internal static string Whole(string text)
        => $"<span style=\"display:inline-block;max-width:100%;\">{Encode(text)}</span>";

    internal static string Link(string url, string text)
        => $"<a href=\"{EncodeLinkUrl(url)}\" style=\"color:{Accent};font-weight:700;text-decoration:underline;\" class=\"lwc-email-link\">{Encode(text)}</a>";

    private static string EncodeLinkUrl(string url)
    {
        if (url.Any(char.IsControl) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) || !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("Email links must be absolute HTTP or HTTPS URLs without credentials or control characters.", nameof(url));
        return Encode(url);
    }

    internal TransactionalEmail Greeting(string text)
    {
        _greeting = text;
        return this;
    }

    // What this message is about, in its own first sentence.
    internal TransactionalEmail Headline(string text)
    {
        _headline = text;
        return this;
    }

    private TransactionalEmail Block(string html, int gap)
    {
        _blocks.Add((html, gap));
        return this;
    }

    internal TransactionalEmail Paragraph(string text) => Block(
        $"<p class=\"lwc-email-copy lwc-email-ink\" style=\"margin:0;font-family:{FontStack};font-size:16px;line-height:1.6;color:{Ink};\">{Encode(text)}</p>", 16);

    internal TransactionalEmail Meta(string text) => Block(
        $"<p class=\"lwc-email-meta lwc-email-subtle\" style=\"margin:0;font-family:{FontStack};font-size:14px;line-height:1.5;color:{Subtle};\">{Encode(text)}</p>", 16);

    // Keep the same machine-readable audit in the plain part. Escape the entire
    // report, including athlete-entered text, before preserving its line breaks.
    internal TransactionalEmail Audit(string text) => Block(
        $"<p class=\"lwc-email-meta lwc-email-ink\" style=\"margin:0;font-family:{FontStack};font-size:15px;line-height:1.55;color:{Ink};\">{EncodeWrappable(text.Trim()).ReplaceLineEndings("<br>")}</p>", 16);

    // The message's one main step. A label that is a whole sentence keeps its condition or its details on a
    // smaller line of the same button, so the step itself is what the eye lands on.
    internal TransactionalEmail Action(string label, string url, string? before = null, string? after = null, string? caption = null)
    {
        string Aside(string text) => $"<span class=\"lwc-email-action-aside\" style=\"display:block;font-size:14px;line-height:1.4;font-weight:400;letter-spacing:0;\">{Encode(text)}</span>";
        var captionRow = caption is null ? "" :
            $"<tr><td align=\"center\" class=\"lwc-email-subtle\" style=\"padding-top:12px;font-family:{FontStack};font-size:14px;line-height:1.5;color:{Subtle};\">{Encode(caption)}</td></tr>";
        return Block(
            "<table role=\"presentation\" class=\"lwc-email-action\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"border-collapse:separate;\">" +
            $"<tr><td class=\"lwc-email-action-cell\" align=\"center\" bgcolor=\"{Accent}\" style=\"background:{Accent};border-radius:12px;box-shadow:0 10px 22px -12px rgba(8,118,133,0.75);mso-padding-alt:16px 20px;\">" +
            $"<a href=\"{EncodeLinkUrl(url)}\" class=\"lwc-email-action-link\" style=\"display:block;padding:16px 4%;font-family:{FontStack};font-size:18px;line-height:1.35;font-weight:700;letter-spacing:0.01em;color:#ffffff;text-decoration:none;text-align:center;border-radius:12px;border-bottom:3px solid {AccentDeep};\">" +
            $"<font color=\"#ffffff\">{(before is null ? "" : Aside(before) + " ")}{KeepDatesWhole(Encode(label))}&nbsp;&rarr;{(after is null ? "" : " " + Aside(after))}</font></a></td></tr>{captionRow}</table>", 24);
    }

    internal TransactionalEmail Notice(string text) => Block(
        "<table role=\"presentation\" class=\"lwc-email-notice\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"border-collapse:separate;\">" +
        $"<tr><td class=\"lwc-email-notice-cell\" bgcolor=\"{WarningSoft}\" style=\"background:{WarningSoft};border-left:4px solid {Warning};border-radius:8px;padding:14px 18px;font-family:{FontStack};font-size:16px;line-height:1.5;color:{Ink};\">" +
        $"{Encode(text)}</td></tr></table>", 24);

    // A perk: a tinted coupon whose heading is the perk's existing first line.
    internal TransactionalEmail Panel(string heading, string bodyHtml) => Block(
        "<table role=\"presentation\" class=\"lwc-email-panel\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"border-collapse:separate;\">" +
        $"<tr><td class=\"lwc-email-panel-cell\" bgcolor=\"{SurfaceAccent}\" style=\"background:{SurfaceAccent};border:2px dashed {AccentLine};border-radius:14px;padding:18px 4% 20px;font-family:{FontStack};font-size:15px;line-height:1.55;color:{Ink};\">" +
        $"<p class=\"lwc-email-panel-title lwc-email-ink\" style=\"margin:0 0 10px;font-size:16px;line-height:1.4;font-weight:700;color:{Ink};\">{Encode(heading)}</p>" +
        $"{bodyHtml}</td></tr></table>", 24);

    internal static string PanelParagraph(string html, bool muted = false)
        => muted
            ? $"<p class=\"lwc-email-subtle\" style=\"margin:10px 0 0;font-size:14px;color:{Subtle};\">{html}</p>"
            : $"<p class=\"lwc-email-ink\" style=\"margin:0;color:{Ink};\">{html}</p>";

    internal static string Code(string code)
        => $"<span class=\"lwc-email-code\" style=\"display:inline-block;padding:3px 10px;border:1px dashed {Accent};border-radius:4px;background:{Surface};font-family:'SFMono-Regular',Consolas,'Liberation Mono',monospace;font-size:15px;font-weight:700;letter-spacing:0.12em;color:{Ink};white-space:nowrap;\">{Encode(code)}</span>";

    // A list under its own heading strip, like the result sheets on the site: one ruled row per item, then a note.
    internal TransactionalEmail Sheet(string heading, IEnumerable<string> items, string note)
    {
        var rows = items.Select(item =>
            $"<tr><td class=\"lwc-email-list-row\" style=\"padding:12px 4%;border-bottom:1px solid {Border};font-family:{FontStack};font-size:15px;line-height:1.5;color:{Ink};\">{KeepDatesWhole(EncodeWrappable(item))}</td></tr>");
        return Block(
            $"<table role=\"presentation\" class=\"lwc-email-sheet\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"border-collapse:separate;border:1px solid {Border};border-radius:12px;\">" +
            $"<tr><td class=\"lwc-email-sheet-title\" bgcolor=\"{SurfaceAccent}\" style=\"background:{SurfaceAccent};border-bottom:1px solid {Border};border-radius:11px 11px 0 0;padding:12px 4%;font-family:{FontStack};font-size:15px;line-height:1.4;font-weight:700;color:{Ink};\">{Encode(heading)}</td></tr>" +
            string.Concat(rows) +
            $"<tr><td class=\"lwc-email-subtle\" style=\"padding:12px 4%;font-family:{FontStack};font-size:14px;line-height:1.5;color:{Subtle};\">{Encode(note)}</td></tr></table>", 24);
    }

    // The closing band: the reply prompt beside its mark, with the community invite under it on the same edge.
    internal TransactionalEmail Closing(string replyPrompt, string communityHtml)
    {
        _closing =
            "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"><tr>" +
            $"<td aria-hidden=\"true\" class=\"lwc-email-reply-mark\" width=\"1\" valign=\"top\" style=\"padding:0 11px 0 0;font-family:{FontStack};font-size:17px;line-height:1.41;color:{Accent};\">&#9993;&#xFE0E;</td>" +
            $"<td valign=\"top\"><p class=\"lwc-email-reply lwc-email-ink\" style=\"margin:0;font-family:{FontStack};font-size:16px;line-height:1.5;font-weight:700;color:{Ink};\">{Encode(replyPrompt)}</p>" +
            $"<p class=\"lwc-email-community lwc-email-muted\" style=\"margin:8px 0 0;font-family:{FontStack};font-size:15px;line-height:1.55;color:{Muted};\">{communityHtml}</p></td></tr></table>";
        return this;
    }

    internal TransactionalEmail FooterText(string text)
    {
        _footerItems.Add($"<span style=\"overflow-wrap:anywhere;word-break:break-word;\">{Encode(text)}</span>");
        return this;
    }

    internal TransactionalEmail FooterLink(string url, string text)
    {
        _footerItems.Add($"<a href=\"{EncodeLinkUrl(url)}\" class=\"lwc-email-foot-link\" style=\"display:inline-block;padding:12px 0;line-height:1.6;color:{Muted};text-decoration:underline;\">{Encode(text)}</a>");
        return this;
    }

    // A message without news of its own (a link the athlete asked for) greets in the headline's place.
    private string Opening()
    {
        const string heading = "font-weight:700;letter-spacing:-0.01em;color:#ffffff;";
        var size = (_headline ?? _greeting).Length <= 36 ? 30 : 24;
        var title = _headline is null ? EncodeWrappable(_greeting, 9) : Encode(_headline);
        return
            (_headline is null ? "" : $"<p class=\"lwc-email-greeting\" style=\"margin:22px 0 0;font-family:{FontStack};font-size:16px;line-height:1.5;color:{OnChromeMuted};\"><font color=\"{OnChromeMuted}\">{EncodeWrappable(_greeting)}</font></p>") +
            $"<h1 class=\"lwc-email-headline{(_headline is null ? " lwc-email-greeting" : "")}\" style=\"margin:{(_headline is null ? 22 : 6)}px 0 0;font-family:{FontStack};font-size:{size}px;line-height:1.28;{heading}\"><font color=\"#ffffff\">{title}</font></h1>";
    }

    internal string Render()
    {
        // Proportional side padding also leaves room for the date and coupon when media queries are stripped.
        var footer = _footerItems.Count == 0
            ? ""
            : $"<tr><td class=\"lwc-email-foot\" align=\"center\" style=\"padding:16px 5.7% 0;font-family:{FontStack};font-size:13px;line-height:1.5;color:{Subtle};\">{string.Join(" &middot; ", _footerItems)}</td></tr>";
        var blocks = string.Concat(_blocks.Select((block, index) =>
            $"<tr><td style=\"padding:0 0 {(index == _blocks.Count - 1 ? 0 : block.Gap)}px;\">{block.Html}</td></tr>"));
        // The last part of the card carries its rounded foot and its shadow.
        const string foot = "border-radius:0 0 14px 14px;box-shadow:0 18px 40px -28px rgba(15,23,42,0.35);";
        var closing = _closing is null
            ? ""
            : $"<tr><td class=\"lwc-email-closing\" bgcolor=\"{SurfaceMuted}\" style=\"background:{SurfaceMuted};border:1px solid {Border};border-top:0;{foot}padding:20px 5.7% 22px;overflow-wrap:anywhere;word-break:break-word;\">{_closing}</td></tr>";

        return
            "<!DOCTYPE html><html lang=\"en\" xmlns=\"http://www.w3.org/1999/xhtml\"><head>" +
            "<meta charset=\"utf-8\" /><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />" +
            "<meta name=\"color-scheme\" content=\"light dark\" /><meta name=\"supported-color-schemes\" content=\"light dark\" />" +
            $"<title>{Encode(_title)}</title>" +
            "<style>" +
            ":root{color-scheme:light dark;supported-color-schemes:light dark;}" +
            "body{margin:0;padding:0;-webkit-text-size-adjust:100%;}" +
            ".lwc-email-link{word-break:break-word;}" +
            ".lwc-email-headline,.lwc-email-action-link,.lwc-email-sheet-title,.lwc-email-panel-title{text-wrap:balance;}" +
            ".lwc-email-action-link:hover{background:#065d68;}" +
            $".lwc-email-action-link:focus-visible,.lwc-email-link:focus-visible,.lwc-email-foot-link:focus-visible{{outline:3px solid {Ink};outline-offset:3px;}}" +
            "@media (min-width:601px){" +
            ".lwc-email-masthead,.lwc-email-card,.lwc-email-closing,.lwc-email-foot{padding-left:32px !important;padding-right:32px !important;}" +
            "}" +
            "@media (max-width:600px){" +
            ".lwc-email-pad{padding:12px 8px !important;}" +
            ".lwc-email-masthead,.lwc-email-card,.lwc-email-closing,.lwc-email-foot{padding-left:20px !important;padding-right:20px !important;}" +
            ".lwc-email-masthead{padding-top:16px !important;padding-bottom:22px !important;}" +
            ".lwc-email-card{padding-top:20px !important;padding-bottom:24px !important;}" +
            ".lwc-email-panel-cell{padding:16px 16px !important;}" +
            "}" +
            "@media (max-width:360px){" +
            ".lwc-email-pad{padding-left:4px !important;padding-right:4px !important;}" +
            ".lwc-email-masthead,.lwc-email-card,.lwc-email-closing,.lwc-email-foot{padding-left:12px !important;padding-right:12px !important;}" +
            ".lwc-email-panel-cell{padding:14px 10px !important;}" +
            ".lwc-email-code{padding:3px 4px !important;letter-spacing:0.04em !important;}" +
            ".lwc-email-action-link{padding-left:10px !important;padding-right:10px !important;}" +
            "}" +
            "@media (prefers-color-scheme:dark){" +
            ".lwc-email-reply-mark{color:#5bd5dd !important;}" +
            ".lwc-email-action-link{border-bottom-color:#04434b !important;}" +
            ".lwc-email-body,.lwc-email-canvas{background:#0d141b !important;}" +
            ".lwc-email-masthead{border:1px solid #42515e !important;border-bottom:0 !important;}" +
            ".lwc-email-card{background:#17212b !important;border-color:#42515e !important;}" +
            ".lwc-email-ink,.lwc-email-list-row,.lwc-email-notice-cell,.lwc-email-panel-cell,.lwc-email-sheet-title{color:#e6edf3 !important;}" +
            ".lwc-email-muted{color:#aebdca !important;}" +
            ".lwc-email-subtle,.lwc-email-foot{color:#91a3b2 !important;}" +
            ".lwc-email-foot-link{color:#aebdca !important;}" +
            ".lwc-email-link{color:#5bd5dd !important;}" +
            ".lwc-email-panel-cell{background:#18353c !important;border-color:#2f6f77 !important;}" +
            ".lwc-email-closing{background:#202d38 !important;border-color:#42515e !important;}" +
            ".lwc-email-sheet{border-color:#42515e !important;}" +
            ".lwc-email-sheet-title{background:#18353c !important;border-bottom-color:#42515e !important;}" +
            ".lwc-email-notice-cell{background:#3d3218 !important;border-left-color:#e9bd61 !important;}" +
            ".lwc-email-list-row{border-bottom-color:#42515e !important;}" +
            ".lwc-email-code{background:#17212b !important;color:#e6edf3 !important;border-color:#5bd5dd !important;}" +
            ".lwc-email-action-link:focus-visible,.lwc-email-link:focus-visible,.lwc-email-foot-link:focus-visible{outline-color:#5bd5dd !important;}" +
            "}" +
            "</style>" +
            // The arrival starts from the still frame: the bar's gradient grows out from the centre over its
            // solid colour, the crest is visible throughout, and the glow begins and ends at the resting shadow.
            "<style>" +
            "@media (prefers-reduced-motion:no-preference){" +
            ".lwc-email-accent{animation:lwc-email-bar 900ms cubic-bezier(.2,.8,.2,1) both;background-repeat:no-repeat !important;background-position:50% 0 !important;}" +
            ".lwc-email-crest{animation:lwc-email-crest 700ms cubic-bezier(.2,.9,.3,1.2) 120ms both;}" +
            ".lwc-email-action-cell{animation:lwc-email-glow 1600ms ease-out 700ms both;}" +
            "@keyframes lwc-email-bar{from{background-size:0% 100%;}to{background-size:100% 100%;}}" +
            "@keyframes lwc-email-crest{from{transform:translateY(6px) scale(.92);}to{transform:none;}}" +
            "@keyframes lwc-email-glow{0%{box-shadow:0 10px 22px -12px rgba(8,118,133,.75);}35%{box-shadow:0 0 0 6px rgba(25,195,209,.28),0 10px 22px -12px rgba(8,118,133,.75);}100%{box-shadow:0 10px 22px -12px rgba(8,118,133,.75);}}" +
            "}" +
            "</style></head>" +
            $"<body class=\"lwc-email-body\" bgcolor=\"{Canvas}\" text=\"{Ink}\" link=\"{Accent}\" vlink=\"{Accent}\" alink=\"{Accent}\" style=\"margin:0;padding:0;background:{Canvas};\">" +
            $"<table role=\"presentation\" class=\"lwc-email-canvas\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"{Canvas}\" style=\"background:{Canvas};\">" +
            "<tr><td class=\"lwc-email-pad\" align=\"center\" style=\"padding:32px 2%;\">" +
            "<!--[if mso]><table role=\"presentation\" width=\"560\" align=\"center\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:560px;mso-table-lspace:0pt;mso-table-rspace:0pt;\"><tr><td><![endif]-->" +
            "<table role=\"presentation\" class=\"lwc-email-shell\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;max-width:560px;table-layout:fixed;border-collapse:separate;mso-table-lspace:0pt;mso-table-rspace:0pt;\">" +
            $"<tr><td class=\"lwc-email-masthead\" bgcolor=\"{Chrome}\" style=\"background:{Chrome};background-image:radial-gradient(ellipse 60% 120% at 100% 0%,rgba(25,195,209,0.22),rgba(25,195,209,0) 70%);border-radius:14px 14px 0 0;padding:20px 5.7% 28px;overflow-wrap:anywhere;word-break:break-word;\">" +
            "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"><tr>" +
            $"<td class=\"lwc-email-signoff\" valign=\"middle\" style=\"font-family:{FontStack};font-size:15px;line-height:1.4;font-weight:700;color:#ffffff;\"><font color=\"#ffffff\">{SignOff}</font></td>" +
            // Keep the crest inline. With display:block, WebKit draws a broken-image icon even with an empty alt.
            $"<td width=\"44\" align=\"right\" valign=\"middle\" style=\"width:44px;\"><img class=\"lwc-email-crest\" src=\"{LogoUrl}\" width=\"44\" alt=\"\" style=\"display:inline;vertical-align:middle;width:44px;height:auto;border:0;border-radius:11px;\" /></td></tr></table>" +
            Opening() + "</td></tr>" +
            $"<tr><td class=\"lwc-email-accent\" bgcolor=\"{AccentBright}\" style=\"background:{AccentBright};background-image:linear-gradient(90deg,{Accent} 0%,{AccentBright} 35%,#8be6eb 50%,{AccentBright} 65%,{Accent} 100%);height:4px;line-height:4px;font-size:0;\">&nbsp;</td></tr>" +
            $"<tr><td class=\"lwc-email-card\" bgcolor=\"{Surface}\" style=\"background:{Surface};border:1px solid {Border};border-top:0;{(_closing is null ? foot : "")}padding:26px 5.7% 28px;overflow-wrap:anywhere;word-break:break-word;\">" +
            $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\">{blocks}</table></td></tr>" +
            closing + footer +
            "</table><!--[if mso]></td></tr></table><![endif]--></td></tr></table></body></html>";
    }
}
