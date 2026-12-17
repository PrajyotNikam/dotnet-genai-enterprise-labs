using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Nl2Sql.Api.Configuration;
using Nl2Sql.Api.Insights;
using Nl2Sql.Api.Schema;
using Nl2Sql.Api.Sql;

namespace Nl2Sql.Api;

public sealed record QueryResponse
{
    public required string Question { get; init; }
    public bool Success { get; init; }
    public string? Sql { get; init; }
    public string? Explanation { get; init; }
    public IReadOnlyList<string> Assumptions { get; init; } = [];
    public ChartSpec Chart { get; init; } = new();
    public IReadOnlyList<ResultColumn> Columns { get; init; } = [];
    public IReadOnlyList<object?[]> Rows { get; init; } = [];
    public bool Truncated { get; init; }
    public string? Summary { get; init; }
    public IReadOnlyList<string> Highlights { get; init; } = [];
    public int Attempts { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
    public long InputTokens { get; init; }
    public long OutputTokens { get; init; }
    public double QueryMs { get; init; }
    public double TotalMs { get; init; }
}

/// <summary>
/// Generate → validate (AST) → execute (read-only) → chart + summarise, with up to N self-correction
/// rounds where validation or SQL Server errors are fed back to the model.
/// </summary>
public sealed class Nl2SqlService(
    ISchemaProvider schemaProvider,
    SqlGenerator generator,
    SqlSafetyValidator validator,
    IQueryExecutor executor,
    ResultSummarizer summarizer,
    IOptions<Nl2SqlOptions> options,
    ILogger<Nl2SqlService> logger)
{
    public async Task<QueryResponse> AskAsync(string question, CancellationToken cancellationToken)
    {
        var total = Stopwatch.StartNew();
        var schema = await schemaProvider.GetSchemaAsync(cancellationToken);
        var feedback = new List<string>();
        long inputTokens = 0, outputTokens = 0;

        void Track(UsageDetails? usage)
        {
            inputTokens += usage?.InputTokenCount ?? 0;
            outputTokens += usage?.OutputTokenCount ?? 0;
        }

        var maxAttempts = Math.Max(1, options.Value.MaxAttempts);
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var (generated, usage) = await generator.GenerateAsync(question, schema, feedback, cancellationToken);
            Track(usage);

            if (generated.CannotAnswer)
            {
                return new QueryResponse
                {
                    Question = question,
                    Success = false,
                    Explanation = generated.Explanation,
                    Attempts = attempt,
                    Errors = ["The question cannot be answered from the available data."],
                    InputTokens = inputTokens,
                    OutputTokens = outputTokens,
                    TotalMs = total.Elapsed.TotalMilliseconds,
                };
            }

            var validation = validator.Validate(generated.Sql);
            if (!validation.IsValid)
            {
                logger.LogWarning("Attempt {Attempt}: generated SQL rejected: {Errors}", attempt, string.Join("; ", validation.Errors));
                feedback.Add($"The SQL was rejected by the safety validator ({string.Join("; ", validation.Errors)}). SQL was: {generated.Sql}");
                continue;
            }

            QueryResult result;
            try
            {
                result = await executor.ExecuteAsync(generated.Sql, cancellationToken);
            }
            catch (QueryExecutionException ex)
            {
                logger.LogWarning("Attempt {Attempt}: SQL Server error: {Error}", attempt, ex.Message);
                feedback.Add($"SQL Server returned an error: {ex.Message}. SQL was: {generated.Sql}");
                continue;
            }

            var chart = ChartSpecNormalizer.Normalize(generated.Chart, result.Columns, result.Rows.Count);
            var (summary, summaryUsage) = await summarizer.SummarizeAsync(question, result, cancellationToken);
            Track(summaryUsage);

            return new QueryResponse
            {
                Question = question,
                Success = true,
                Sql = generated.Sql,
                Explanation = generated.Explanation,
                Assumptions = generated.Assumptions,
                Chart = chart,
                Columns = result.Columns,
                Rows = result.Rows,
                Truncated = result.Truncated,
                Summary = summary.Summary,
                Highlights = summary.Highlights,
                Attempts = attempt,
                Errors = feedback,
                InputTokens = inputTokens,
                OutputTokens = outputTokens,
                QueryMs = result.ElapsedMs,
                TotalMs = Math.Round(total.Elapsed.TotalMilliseconds, 1),
            };
        }

        return new QueryResponse
        {
            Question = question,
            Success = false,
            Explanation = "I couldn't produce a safe, valid query for this question. Try rephrasing it.",
            Attempts = maxAttempts,
            Errors = feedback,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            TotalMs = Math.Round(total.Elapsed.TotalMilliseconds, 1),
        };
    }
}
