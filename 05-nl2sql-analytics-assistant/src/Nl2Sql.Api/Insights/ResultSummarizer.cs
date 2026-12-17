using System.Globalization;
using System.Text;
using GenAI.Labs.Common;
using Microsoft.Extensions.AI;
using Nl2Sql.Api.Sql;

namespace Nl2Sql.Api.Insights;

public sealed record ResultSummary
{
    public string Summary { get; init; } = string.Empty;
    public List<string> Highlights { get; init; } = [];
}

/// <summary>Writes a short business narrative of the result set (trend, top items, outliers).</summary>
public sealed class ResultSummarizer(IChatClient chatClient)
{
    private const int MaxRowsForModel = 40;

    private const string SystemPrompt = """
        You are a business analyst. Summarise query results for an executive in plain English.
        Use only the numbers provided; do not invent data. Mention trends, the largest and smallest values,
        and notable changes. Format currency-like values with thousands separators.
        Respond with JSON only: { "summary": "2-3 sentences", "highlights": ["up to 3 short bullet insights"] }
        """;

    public async Task<(ResultSummary Summary, UsageDetails? Usage)> SummarizeAsync(
        string question, QueryResult result, CancellationToken cancellationToken)
    {
        if (result.Rows.Count == 0)
        {
            return (new ResultSummary { Summary = "The query returned no rows for this question." }, null);
        }

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, SystemPrompt),
            new(ChatRole.User, $"Question: {question}\n\nResults ({result.Rows.Count} rows{(result.Truncated ? ", truncated" : string.Empty)}):\n{ToTable(result)}"),
        };

        var response = await chatClient.GetResponseAsync(
            messages,
            new ChatOptions { Temperature = 0.2f, MaxOutputTokens = 400, ResponseFormat = ChatResponseFormat.Json },
            cancellationToken);

        var summary = LlmJson.TryDeserialize<ResultSummary>(response.Text, out var parsed) && parsed is not null && parsed.Summary.Length > 0
            ? parsed
            : new ResultSummary { Summary = $"The query returned {result.Rows.Count} rows." };

        return (summary, response.Usage);
    }

    internal static string ToTable(QueryResult result)
    {
        var table = new StringBuilder();
        table.AppendLine(string.Join(" | ", result.Columns.Select(c => c.Name)));
        foreach (var row in result.Rows.Take(MaxRowsForModel))
        {
            table.AppendLine(string.Join(" | ", row.Select(Format)));
        }

        return table.ToString();
    }

    private static string Format(object? value) => value switch
    {
        null => "NULL",
        DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal number => number.ToString("0.##", CultureInfo.InvariantCulture),
        double number => number.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
