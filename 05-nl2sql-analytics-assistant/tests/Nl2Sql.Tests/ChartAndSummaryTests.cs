using Nl2Sql.Api.Insights;
using Nl2Sql.Api.Sql;

namespace Nl2Sql.Tests;

public class ChartSpecNormalizerTests
{
    private static readonly ResultColumn Month = new("Month", "DateTime");
    private static readonly ResultColumn Region = new("Region", "String");
    private static readonly ResultColumn Revenue = new("Revenue", "Decimal");
    private static readonly ResultColumn Orders = new("Orders", "Int32");

    [Fact]
    public void Keeps_a_valid_model_suggestion()
    {
        var spec = ChartSpecNormalizer.Normalize(
            new ChartSpec { Type = "bar", LabelColumn = "region", ValueColumns = ["revenue"], Title = "Revenue by region" },
            [Region, Revenue], rowCount: 6);

        Assert.Equal("bar", spec.Type);
        Assert.Equal("Region", spec.LabelColumn);
        Assert.Equal(new[] { "Revenue" }, spec.ValueColumns);
        Assert.Equal("Revenue by region", spec.Title);
    }

    [Fact]
    public void Infers_a_line_chart_for_time_series_when_no_suggestion()
    {
        var spec = ChartSpecNormalizer.Normalize(null, [Month, Revenue, Orders], rowCount: 12);

        Assert.Equal("line", spec.Type);
        Assert.Equal("Month", spec.LabelColumn);
        Assert.Equal(new[] { "Revenue", "Orders" }, spec.ValueColumns);
    }

    [Fact]
    public void Drops_unknown_and_non_numeric_value_columns()
    {
        var spec = ChartSpecNormalizer.Normalize(
            new ChartSpec { Type = "bar", LabelColumn = "Region", ValueColumns = ["Profit", "Region", "Orders"] },
            [Region, Revenue, Orders], rowCount: 5);

        Assert.Equal(new[] { "Orders" }, spec.ValueColumns);
    }

    [Fact]
    public void Pie_with_many_slices_or_series_becomes_a_bar_chart()
    {
        var manySlices = ChartSpecNormalizer.Normalize(new ChartSpec { Type = "pie", LabelColumn = "Region" }, [Region, Revenue], rowCount: 20);
        var twoSeries = ChartSpecNormalizer.Normalize(new ChartSpec { Type = "pie", LabelColumn = "Region" }, [Region, Revenue, Orders], rowCount: 4);
        var fine = ChartSpecNormalizer.Normalize(new ChartSpec { Type = "pie", LabelColumn = "Region" }, [Region, Revenue], rowCount: 4);

        Assert.Equal("bar", manySlices.Type);
        Assert.Equal("bar", twoSeries.Type);
        Assert.Equal("pie", fine.Type);
    }

    [Fact]
    public void Single_number_becomes_a_kpi()
    {
        var spec = ChartSpecNormalizer.Normalize(new ChartSpec { Type = "bar" }, [Revenue], rowCount: 1);

        Assert.Equal("kpi", spec.Type);
        Assert.Equal(new[] { "Revenue" }, spec.ValueColumns);
    }

    [Fact]
    public void Text_only_or_empty_results_fall_back_to_a_table()
    {
        Assert.Equal("table", ChartSpecNormalizer.Normalize(null, [Region], rowCount: 3).Type);
        Assert.Equal("table", ChartSpecNormalizer.Normalize(new ChartSpec { Type = "line" }, [Month, Revenue], rowCount: 0).Type);
    }
}

public class ResultSummarizerTests
{
    [Fact]
    public void Formats_results_as_a_compact_table_for_the_prompt()
    {
        var result = new QueryResult(
            [new ResultColumn("Month", "DateTime"), new ResultColumn("Revenue", "Decimal")],
            [[new DateTime(2026, 1, 1), 1234.5m], [new DateTime(2026, 2, 1), null]],
            Truncated: false,
            ElapsedMs: 3);

        var table = ResultSummarizer.ToTable(result);

        Assert.Contains("Month | Revenue", table);
        Assert.Contains("2026-01-01 | 1234.5", table);
        Assert.Contains("2026-02-01 | NULL", table);
    }
}
