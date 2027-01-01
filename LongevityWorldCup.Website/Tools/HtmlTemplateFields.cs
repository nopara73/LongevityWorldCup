using System.Text.RegularExpressions;

namespace LongevityWorldCup.Website.Tools;

// All edits address the original template. The labels, search terms and athlete
// text we insert can never become targets of later edits.
internal sealed partial class HtmlTemplateFields(string html)
{
    private readonly List<(int Index, int Length, string Content)> _edits = [];
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _shown = new(StringComparer.Ordinal);

    public void Set(string id, string content) => _values[id] = content;
    public void Show(string id) => _shown.Add(id);

    public void Replace(string marker, string content)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);
        var index = html.IndexOf(marker, StringComparison.Ordinal);
        while (index >= 0)
        {
            _edits.Add((index, marker.Length, content));
            index = html.IndexOf(marker, index + marker.Length, StringComparison.Ordinal);
        }
    }

    internal static Range? MarkedRegion(string html, string startMarker, string endMarker)
    {
        var start = html.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0) return null;
        start += startMarker.Length;
        var end = html.IndexOf(endMarker, start, StringComparison.Ordinal);
        return end < 0 ? null : start..end;
    }

    public bool SetSection(string marker, string content)
    {
        if (MarkedRegion(html, $"<!--{marker}-START-->", $"<!--{marker}-END-->") is not { } section) return false;
        var (index, length) = section.GetOffsetAndLength(html.Length);
        _edits.Add((index, length, content));
        return true;
    }

    public void Replace(Capture part, string content) => _edits.Add((part.Index, part.Length, content));

    private void CollectElementEdits()
    {
        if (_shown.Count == 0 && _values.Count == 0) return;

        // Most IDs need no changes. Match their text in place and only
        // inspect the rest of the tag for fields we actually populate.
        var shown = _shown.GetAlternateLookup<ReadOnlySpan<char>>();
        var values = _values.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var attribute in TemplateId().EnumerateMatches(html))
        {
            var text = html.AsSpan(attribute.Index, attribute.Length);
            var id = text[(text.IndexOf('"') + 1)..^1];
            if (shown.Contains(id))
            {
                var hidden = HiddenAttribute().Match(html, attribute.Index + attribute.Length);
                if (hidden.Success) Replace(hidden.Groups["hidden"], "");
            }

            if (!values.TryGetValue(id, out var content)) continue;
            var opening = html.LastIndexOf('<', attribute.Index);
            if (opening < 0) continue;
            var body = TemplateElement().Match(html, opening).Groups["body"];
            if (body.Success) Replace(body, content);
        }
    }

    public string Apply()
    {
        CollectElementEdits();
        if (_edits.Count == 0) return html;
        _edits.Sort(static (left, right) => left.Index.CompareTo(right.Index));
        // Skip edits inside a replaced section in both passes.
        var size = html.Length;
        var next = 0;
        foreach (var edit in _edits)
        {
            if (edit.Index < next) continue;
            size += edit.Content.Length - edit.Length;
            next = edit.Index + edit.Length;
        }

        return string.Create(size, (html, _edits), static (output, state) =>
        {
            var offset = 0;
            foreach (var (index, length, content) in state._edits)
            {
                if (index < offset) continue;
                var prefix = state.html.AsSpan(offset, index - offset);
                prefix.CopyTo(output);
                content.AsSpan().CopyTo(output[prefix.Length..]);
                output = output[(prefix.Length + content.Length)..];
                offset = index + length;
            }
            state.html.AsSpan(offset).CopyTo(output);
        });
    }

    [GeneratedRegex(@"\G<(?<tag>[a-z][a-z0-9]*)\b[^>]*>(?<body>.*?)</\k<tag>>", RegexOptions.Singleline)]
    private static partial Regex TemplateElement();

    [GeneratedRegex(@"\sid=""[\w-]+""")]
    private static partial Regex TemplateId();

    [GeneratedRegex(@"\G[^>]*?(?<hidden> hidden)(?=[\s>])")]
    private static partial Regex HiddenAttribute();
}
