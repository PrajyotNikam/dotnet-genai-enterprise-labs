using Nl2Sql.Api.Sql;

namespace Nl2Sql.Api.Insights;

/// <summary>
/// Reconciles the model's chart suggestion with the actual result set: columns must exist, values must be
/// numeric, pies need a single series with few slices, and single-number answers become KPI cards.
/// </summary>
public static class ChartSpecNormalizer
{
    private static readonly HashSet<string> KnownTypes = new(StringComparer.OrdinalIgnoreCase) { "bar", "line", "pie", "kpi", "table" };

    public static ChartSpec Normalize(ChartSpec? requested, IReadOnlyList<ResultColumn> columns, int rowCount)
    {
        if (columns.Count == 0 || rowCount == 0)
        {
            return new ChartSpec { Type = "table", Title = requested?.Title };
        }

        var byName = columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var numeric = columns.Where(c => c.IsNumeric).Select(c => c.Name).ToList();

        var label = requested?.LabelColumn is { } requestedLabel && byName.TryGetValue(requestedLabel, out var labelColumn)
            ? labelColumn.Name
            : columns.FirstOrDefault(c => !c.IsNumeric)?.Name;

        var values = (requested?.ValueColumns ?? [])
            .Where(v => byName.TryGetValue(v, out var column) && column.IsNumeric && !string.Equals(column.Name, label, StringComparison.OrdinalIgnoreCase))
            .Select(v => byName[v].Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (values.Count == 0)
        {
            values = numeric.Where(n => !string.Equals(n, label, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (values.Count == 0)
        {
            return new ChartSpec { Type = "table", Title = requested?.Title };
        }

        if (rowCount == 1 && (label is null || values.Count == 1 && columns.Count == 1))
        {
            return new ChartSpec { Type = "kpi", ValueColumns = values, Title = requested?.Title };
        }

        if (label is null)
        {
            return new ChartSpec { Type = "table", Title = requested?.Title };
        }

        var type = requested?.Type is { } t && KnownTypes.Contains(t) ? t.ToLowerInvariant() : InferType(byName[label]);
        if (type == "kpi")
        {
            type = InferType(byName[label]);
        }

        if (type == "pie" && (values.Count > 1 || rowCount > 12))
        {
            type = "bar";
        }

        return new ChartSpec { Type = type, LabelColumn = label, ValueColumns = values, Title = requested?.Title };
    }

    private static string InferType(ResultColumn labelColumn) =>
        labelColumn.IsTemporal || labelColumn.Name.Contains("month", StringComparison.OrdinalIgnoreCase)
                               || labelColumn.Name.Contains("date", StringComparison.OrdinalIgnoreCase)
                               || labelColumn.Name.Contains("year", StringComparison.OrdinalIgnoreCase)
            ? "line"
            : "bar";
}
