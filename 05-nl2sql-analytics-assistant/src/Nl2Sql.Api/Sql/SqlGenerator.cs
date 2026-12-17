using System.Globalization;
using System.Text;
using GenAI.Labs.Common;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Nl2Sql.Api.Configuration;
using Nl2Sql.Api.Schema;

namespace Nl2Sql.Api.Sql;

public sealed record ChartSpec
{
    /// <summary>bar | line | pie | kpi | table</summary>
    public string Type { get; init; } = "table";
    public string? LabelColumn { get; init; }
    public List<string> ValueColumns { get; init; } = [];
    public string? Title { get; init; }
}

public sealed record GeneratedSql
{
    public string Sql { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public ChartSpec Chart { get; init; } = new();
    public List<string> Assumptions { get; init; } = [];

    /// <summary>True when the question cannot be answered from the schema (or asks to change data).</summary>
    public bool CannotAnswer { get; init; }
}

/// <summary>Turns a business question into T-SQL grounded in the live schema, with self-correction feedback.</summary>
public sealed class SqlGenerator(IChatClient chatClient, IOptions<Nl2SqlOptions> options, TimeProvider timeProvider)
{
    public async Task<(GeneratedSql Result, UsageDetails? Usage)> GenerateAsync(
        string question,
        DatabaseSchema schema,
        IReadOnlyList<string> feedback,
        CancellationToken cancellationToken)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, BuildSystemPrompt(schema)),
            new(ChatRole.User, question),
        };

        if (feedback.Count > 0)
        {
            messages.Add(new ChatMessage(ChatRole.User,
                "Your previous attempt failed. Fix it and return the full JSON again:\n- " + string.Join("\n- ", feedback)));
        }

        var response = await chatClient.GetResponseAsync(
            messages,
            new ChatOptions { Temperature = 0f, MaxOutputTokens = 1200, ResponseFormat = ChatResponseFormat.Json },
            cancellationToken);

        var generated = LlmJson.TryDeserialize<GeneratedSql>(response.Text, out var parsed) && parsed is not null
            ? parsed
            : new GeneratedSql { Explanation = "The model did not return valid JSON." };

        return (generated with { Sql = (generated.Sql ?? string.Empty).Trim().TrimEnd(';').Trim() }, response.Usage);
    }

    internal string BuildSystemPrompt(DatabaseSchema schema)
    {
        var today = timeProvider.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var prompt = new StringBuilder();
        prompt.AppendLine($$"""
            You are an expert T-SQL analyst for Microsoft SQL Server. Convert the user's business question into ONE read-only query.
            Today's date is {{today}}.

            Rules:
            - Output a single SELECT statement (CTEs allowed). Never modify data or schema; never use temp tables, EXEC or system tables.
            - Use only the tables and columns listed below, with schema-qualified names (dbo.Orders) and short aliases.
            - Always alias computed columns with readable names, e.g. SUM(oi.Quantity * oi.UnitPrice) AS Revenue.
            - For "last N months" use full calendar months ending with the current month; group dates with DATEFROMPARTS(YEAR(x), MONTH(x), 1) AS [Month].
            - Order results meaningfully (time ascending for trends, values descending for rankings). Use TOP (n) for "top"/"best" questions, otherwise TOP (200).
            - If the question cannot be answered with this schema, or asks to change data, set "cannotAnswer": true, leave "sql" empty and explain why.

            Respond with JSON only:
            {
              "sql": "SELECT ...",
              "explanation": "one or two sentences in business language",
              "chart": { "type": "bar | line | pie | kpi | table", "labelColumn": "column for the x-axis / slices", "valueColumns": ["numeric columns"], "title": "chart title" },
              "assumptions": ["any interpretation you made"],
              "cannotAnswer": false
            }
            """);

        var rules = options.Value.BusinessRules;
        if (rules.Length > 0)
        {
            prompt.AppendLine();
            prompt.AppendLine("Business rules:");
            foreach (var rule in rules)
            {
                prompt.AppendLine($"- {rule}");
            }
        }

        prompt.AppendLine();
        prompt.AppendLine("Schema:");
        prompt.Append(schema.ToPromptText());
        return prompt.ToString();
    }
}
