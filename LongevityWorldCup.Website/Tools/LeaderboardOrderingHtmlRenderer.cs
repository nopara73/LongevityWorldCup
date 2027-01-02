using System.Net;
using System.Text.Json;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

public static class LeaderboardOrderingHtmlRenderer
{
    // The order fields are fixed. Only the as-of date varies with the published field.
    private static readonly JsonElement Groups = JsonSerializer.SerializeToElement(
        LeaderboardOrdering.Fields.GroupBy(field => field.Group).Select(group => new
        {
            label = group.Key,
            fields = group.Select(CatalogEntry)
        }));

    internal static string ApplyCatalog(string html, DateTime asOf) =>
        html.Replace("<!--ORDER-CATALOG-->", JsonSerializer.Serialize(new
        {
            asOf = asOf.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            groups = Groups
        }), StringComparison.Ordinal);

    internal static void ApplyControls(HtmlTemplateFields fields, PublicLeaderboardSelection selection)
    {
        var state = selection.Ordering;
        var display = selection.DisplayOrdering;
        fields.SetSection("ORDER-PRIMARY", SelectedOption(state.Sort, selection.MetricLabel));
        fields.SetSection("ORDER-SECONDARY", SelectedOption(state.Then, selection.MetricLabel));
        fields.SetSection("ORDER-RANK-HEADER", Header("rank", "Rank", display));
        fields.SetSection("ORDER-NAME-HEADER", Header("name", "Athlete", display));
        fields.SetSection("ORDER-METRIC-HEADER", Header("metric", selection.MetricLabel, display));
        fields.Replace("<!--ORDER-EXTRA-HEADERS-->", string.Concat(display.Columns.Select(field => Header(field.Key, field.Label, display, field.Unit))));
        if (display.IsCustom)
        {
            fields.Replace("class=\"leaderboard\"", $"class=\"leaderboard leaderboard--ordered\" data-order-columns=\"{display.Columns.Count()}\" data-order-metric=\"{Level(display, "metric")}\"");
            fields.Replace("class=\"leaderboard-order-toggle\"", "class=\"leaderboard-order-toggle is-active\"");
            fields.Replace("id=\"leaderboardOrderReset\" hidden disabled", "id=\"leaderboardOrderReset\" disabled");
        }
        if (selection.ByFlag) fields.Replace("class=\"leaderboard-order-tools\"", "class=\"leaderboard-order-tools\" hidden");
    }

    // Wire row: key, label, unit, source key, decimals, direction, kind.
    // Null and omitted values use the same defaults as the browser decoder.
    private static object?[] CatalogEntry(LeaderboardOrderField field)
    {
        object?[] values =
        [
            field.Key, field.Label, field.Unit.Length == 0 ? null : field.Unit, field.SourceKey,
            field.Decimals == 1 ? null : field.Decimals,
            field.Direction == "asc" ? null : field.Direction,
            field.Kind == "number" ? null : field.Kind
        ];
        return values[..(Array.FindLastIndex(values, value => value is not null) + 1)];
    }

    private static int Level(LeaderboardOrderState state, string key) =>
        state.IsCustom && state.Sort == key ? 1 : state.Then == key ? 2 : 0;

    public static string Header(string key, string label, LeaderboardOrderState state, string unit = "")
    {
        var level = Level(state, key);
        var direction = level == 2 ? state.ThenDirection : state.Direction;
        var accessibleUnit = LeaderboardOrdering.Find(key)?.Unit ?? unit;
        var accessibleLabel = label + (accessibleUnit.Length > 0 ? $" ({accessibleUnit})" : "");
        var action = key == "rank" ? "Restore official ranking" : level > 0
            ? $"{accessibleLabel}, {(level == 1 ? "order by" : "then by")}, {(direction == "asc" ? "ascending" : "descending")}; reverse order"
            : $"Order by {accessibleLabel}";
        var attributes = level > 0 ? $" data-order-level=\"{level}\" data-order-direction=\"{direction}\"" : "";
        if (level == 1) attributes += $" aria-sort=\"{(direction == "asc" ? "ascending" : "descending")}\"";
        var extra = key is not "rank" and not "name" and not "metric" ? " class=\"leaderboard-order-column\"" : "";
        var content = key == "metric" ? $"<span id=\"leaderboardMetricHeader\" class=\"order-heading-label\">{E(label)}</span>" : $"<span class=\"order-heading-label\">{E(label)}</span>";
        if (unit.Length > 0) content += $"<small>{E(unit)}</small>";
        const string arrow = "<svg viewBox=\"0 0 20 20\"><path d=\"M10 4v12m-4-4 4 4 4-4\" /></svg>";
        content = $"<span class=\"order-heading\">{content}</span><span class=\"order-indicator\" aria-hidden=\"true\">{(level == 0 ? "" : arrow)}</span>";
        var button = $"<button type=\"button\" class=\"leaderboard-column-order\" aria-label=\"{E(action)}\">{content}</button>";
        if (key == "metric") button = "<span class=\"leaderboard-metric-heading\">" + button +
            "<a href=\"/ruleset#point-system-ranking\" class=\"leaderboard-metric-link leaderboard-rules-link\" aria-label=\"How competition rankings work\" title=\"How competition rankings work\"><i class=\"fa-regular fa-circle-question\" aria-hidden=\"true\"></i></a></span>";
        return $"<th scope=\"col\" data-order-key=\"{key}\"{extra}{attributes}>" + button + "</th>";
    }

    // leadPlace is set on the figure the board is ordered by: its place in that
    // order, or 0 where the athlete has no value. The first three wear medals.
    public static string Cell(LeaderboardSnapshotRow row, LeaderboardOrderField field, int? leadPlace = null)
    {
        var value = LeaderboardOrdering.Value(row, field.Key);
        var description = $"{field.Label}: {LeaderboardOrdering.Format(value, field)} {field.Unit}. Tested {value.TestDate}";
        var title = value.TestDate is null ? "" : $" data-order-tested=\"{E(value.TestDate)}\" title=\"{E(description)}\" aria-label=\"{E(description)}\"";
        var content = value.IsMissing ? "<span class=\"order-missing\" role=\"img\" aria-label=\"Not available\">—</span>"
            : $"<span class=\"order-value\">{E(LeaderboardOrdering.Format(value, field))}</span>";
        var lead = leadPlace is null ? "" : leadPlace is >= 1 and <= 3 ? $" data-order-lead data-order-place=\"{leadPlace}\"" : " data-order-lead";
        return $"<td class=\"leaderboard-order-value\" data-order-key=\"{field.Key}\"{lead} data-label=\"{E(field.Label + (field.Unit.Length > 0 ? " (" + field.Unit + ")" : ""))}\"{title}>{content}</td>";
    }

    // Controls stay disabled until hydration; the first paint only needs the selected label.
    private static string SelectedOption(string? selected, string metricLabel)
    {
        var field = LeaderboardOrdering.Find(selected);
        var label = field is null ? "None" : field.Key == "metric" ? metricLabel : field.Label + (field.Unit == "%" ? " (%)" : "");
        return $"<option value=\"{E(selected ?? "")}\" selected>{E(label)}</option>";
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);
}
