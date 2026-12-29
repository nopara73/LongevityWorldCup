using System.Globalization;
using System.Net;
using System.Text;
using System.Xml;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

internal sealed class EventSyndication(IReadOnlyList<EventItem> items)
{
    internal const int ItemLimit = 100;
    internal const string RssPath = "/feeds/events.rss";
    internal const string AtomPath = "/feeds/events.atom";
    private const string Origin = "https://longevityworldcup.com";
    private const string AtomNamespace = "http://www.w3.org/2005/Atom";
    private const string Title = "Longevity World Cup — Highlights";
    private const string Description = "Athlete milestones, leaderboard moves, and competition updates from Longevity World Cup.";
    // An empty feed keeps the date its definition was introduced, never the request clock.
    private static readonly DateTime IntroducedAtUtc = new(2026, 10, 7, 0, 0, 0, DateTimeKind.Utc);

    internal sealed record Document(byte[] Content, string ETag);

    // One pair of documents per published Event list. An athlete's display
    // name and a linked page's artwork can change without an Event write.
    private readonly object _gate = new();
    private readonly Dictionary<CustomEventArtwork, string> _images = [];
    private Func<string, string>? _names;
    private Document? _atom;
    private Document? _rss;

    internal Document Get(Func<string, string> athleteName, bool atom, AssetVersionProvider versions)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_names, athleteName) || ArtworkChanged(versions))
            {
                _names = athleteName;
                _atom = _rss = null;
                _images.Clear();
            }
            var current = atom ? _atom : _rss;
            if (current is not null) return current;

            string ImageUrl(CustomEventArtwork artwork) =>
                _images.TryGetValue(artwork, out var url) ? url : _images[artwork] = artwork.PublicUrl(versions);

            var xml = Build(items, athleteName, atom, ImageUrl);
            var document = new Document(xml, PublicGetCacheHeaders.BuildWeakContentETag(xml));
            if (atom) _atom = document;
            else _rss = document;
            return document;
        }
    }

    private bool ArtworkChanged(AssetVersionProvider versions)
    {
        foreach (var (artwork, url) in _images)
            if (artwork.PublicUrl(versions) != url) return true;
        return false;
    }

    internal static byte[] Build(IEnumerable<EventItem> events, Func<string, string> athleteName, bool atom, Func<CustomEventArtwork, string>? artworkUrl = null)
    {
        var entries = events.Where(e => e.VisibleOnWebsite && !string.IsNullOrWhiteSpace(e.Id))
            .Where(e => e.Type is not (EventType.TestResultAccepted or EventType.SeasonFinalResult))
            .OrderByDescending(e => e.OccurredAtUtc).ThenBy(e => e.Id, StringComparer.Ordinal)
            .Select(e => (Event: e, Text: EventFeedText.Describe(e, athleteName)))
            .Where(e => !string.IsNullOrWhiteSpace(e.Text)).DistinctBy(e => e.Event.Id)
            .Take(ItemLimit).ToArray();
        var updated = entries.Length == 0 ? IntroducedAtUtc : Utc(entries[0].Event.OccurredAtUtc);
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement(atom ? "feed" : "rss", atom ? AtomNamespace : "");
            if (atom)
            {
                writer.WriteAttributeString("xml", "lang", null, "en");
                AtomText("id", Origin + AtomPath);
                AtomText("title", Title);
                AtomText("subtitle", Description);
                AtomText("updated", AtomDate(updated));
                writer.WriteStartElement("author", AtomNamespace);
                AtomText("name", "Longevity World Cup");
                AtomText("uri", Origin + "/");
                writer.WriteEndElement();
                AtomLink("self", Origin + AtomPath, "application/atom+xml");
                AtomLink("alternate", Origin + "/events", "text/html");
            }
            else
            {
                writer.WriteAttributeString("version", "2.0");
                writer.WriteAttributeString("xmlns", "atom", null, AtomNamespace);
                writer.WriteStartElement("channel");
                writer.WriteElementString("title", Title);
                writer.WriteElementString("link", Origin + "/events");
                writer.WriteElementString("description", Description);
                writer.WriteElementString("language", "en");
                writer.WriteElementString("ttl", "5");
                writer.WriteStartElement("atom", "link", AtomNamespace);
                writer.WriteAttributeString("href", Origin + RssPath);
                writer.WriteAttributeString("rel", "self");
                writer.WriteAttributeString("type", "application/rss+xml");
                writer.WriteEndElement();
            }

            foreach (var (item, text) in entries)
            {
                var url = Origin + "/events?event=" + Uri.EscapeDataString(item.Id);
                var source = item.MediaUrl;
                var destination = source ?? url;
                var plain = XmlText(text!);
                var firstNewline = plain.IndexOf('\n');
                var title = (firstNewline < 0 ? plain : plain[..firstNewline]).Trim();
                if (title.Length == 0) title = "Longevity World Cup update";
                var html = "<p>" + WebUtility.HtmlEncode(plain).Replace("\n", "<br />", StringComparison.Ordinal) + "</p>";
                if (item.Type is EventType.CustomEvent or EventType.General)
                {
                    if (item.Type == EventType.CustomEvent && CustomEventArtwork.ForLinkedPage(item.Text) is { } artwork)
                        html += $"<p><img src=\"{WebUtility.HtmlEncode(artworkUrl?.Invoke(artwork) ?? artwork.PublicUrl(null))}\" alt=\"{WebUtility.HtmlEncode(artwork.AltText)}\" /></p>";
                    foreach (var link in CustomEventMarkup.GetHyperlinks(item.Text).Distinct(StringComparer.Ordinal))
                    {
                        var encoded = WebUtility.HtmlEncode(XmlText(link));
                        html += $"<p><a href=\"{encoded}\">{encoded}</a></p>";
                    }
                }
                if (source is null)
                    html += $"<p><a href=\"{WebUtility.HtmlEncode(url)}\">View on Longevity World Cup</a></p>";
                writer.WriteStartElement(atom ? "entry" : "item", atom ? AtomNamespace : "");
                if (atom)
                {
                    AtomText("id", url);
                    AtomText("title", title);
                    AtomText("updated", AtomDate(Utc(item.OccurredAtUtc)));
                    AtomLink("alternate", destination, "text/html");
                    writer.WriteStartElement("content", AtomNamespace);
                    writer.WriteAttributeString("type", "html");
                    writer.WriteString(html);
                    writer.WriteEndElement();
                }
                else
                {
                    writer.WriteElementString("title", title);
                    writer.WriteElementString("link", destination);
                    writer.WriteStartElement("guid");
                    writer.WriteAttributeString("isPermaLink", "true");
                    writer.WriteString(url);
                    writer.WriteEndElement();
                    writer.WriteElementString("pubDate", Utc(item.OccurredAtUtc).ToString("R", CultureInfo.InvariantCulture));
                    writer.WriteElementString("description", html);
                }
                writer.WriteEndElement();
            }
            if (!atom) writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndDocument();

            void AtomText(string element, string value) => writer.WriteElementString(element, AtomNamespace, XmlText(value));
            void AtomLink(string rel, string href, string type)
            {
                writer.WriteStartElement("link", AtomNamespace);
                writer.WriteAttributeString("rel", rel);
                writer.WriteAttributeString("href", href);
                writer.WriteAttributeString("type", type);
                writer.WriteEndElement();
            }
        }
        return output.ToArray();
    }

    private static DateTime Utc(DateTime date) => date.Kind == DateTimeKind.Local
        ? date.ToUniversalTime() : DateTime.SpecifyKind(date, DateTimeKind.Utc);
    private static string AtomDate(DateTime date) => date.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
    private static string XmlText(string text)
    {
        text = CustomEventMarkup.NormalizeNewlines(text);
        StringBuilder? result = null;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i])) continue;
            if (char.IsSurrogatePair(text, i))
            {
                i++;
                continue;
            }

            result ??= new StringBuilder(text.Length);
            result.Append(text, start, i - start);
            if (char.IsSurrogate(text[i])) result.Append('\uFFFD');
            start = i + 1;
        }
        return result is null ? text : result.Append(text, start, text.Length - start).ToString();
    }
}
