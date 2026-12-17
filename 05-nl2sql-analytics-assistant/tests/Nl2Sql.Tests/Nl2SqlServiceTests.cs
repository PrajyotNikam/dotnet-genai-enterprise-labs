using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Nl2Sql.Api;
using Nl2Sql.Api.Configuration;
using Nl2Sql.Api.Insights;
using Nl2Sql.Api.Schema;
using Nl2Sql.Api.Sql;

namespace Nl2Sql.Tests;

/// <summary>Scripted IChatClient: returns queued responses in order and records the prompts it received.</summary>
internal sealed class ScriptedChatClient(params string[] responses) : IChatClient
{
    private readonly Queue<string> _responses = new(responses);

    public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls.Add(messages.ToList());
        var text = _responses.Count > 0 ? _responses.Dequeue() : "{}";
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20 },
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}

internal sealed class FakeSchemaProvider : ISchemaProvider
{
    public Task<DatabaseSchema> GetSchemaAsync(CancellationToken cancellationToken) => Task.FromResult(new DatabaseSchema(
        [
            new TableInfo("dbo", "Orders", "Orders", [new ColumnInfo("OrderId", "int", false), new ColumnInfo("OrderDate", "date", false)]),
            new TableInfo("dbo", "OrderItems", "Lines", [new ColumnInfo("OrderId", "int", false), new ColumnInfo("Quantity", "int", false)]),
        ],
        [new ForeignKeyInfo("dbo.OrderItems", "OrderId", "dbo.Orders", "OrderId")]));
}

internal sealed class FakeExecutor(Func<string, QueryResult> execute) : IQueryExecutor
{
    public List<string> Executed { get; } = [];

    public Task<QueryResult> ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        Executed.Add(sql);
        return Task.FromResult(execute(sql));
    }
}

public class Nl2SqlServiceTests
{
    private const string MonthlySalesJson = """
        {"sql":"SELECT DATEFROMPARTS(YEAR(o.OrderDate), MONTH(o.OrderDate), 1) AS [Month], COUNT(*) AS Orders FROM dbo.Orders o GROUP BY DATEFROMPARTS(YEAR(o.OrderDate), MONTH(o.OrderDate), 1);",
         "explanation":"Orders per month.","chart":{"type":"line","labelColumn":"Month","valueColumns":["Orders"]},"assumptions":[]}
        """;

    private const string SummaryJson = """{"summary":"Orders grew steadily.","highlights":["Peak in March"]}""";

    private static readonly QueryResult MonthlyResult = new(
        [new ResultColumn("Month", "DateTime"), new ResultColumn("Orders", "Int32")],
        [[new DateTime(2026, 1, 1), 10], [new DateTime(2026, 2, 1), 12], [new DateTime(2026, 3, 1), 20]],
        false,
        4);

    private static (Nl2SqlService Service, ScriptedChatClient Chat, FakeExecutor Executor) Create(Func<string, QueryResult> execute, params string[] modelResponses)
    {
        var options = Options.Create(new Nl2SqlOptions { MaxAttempts = 3 });
        var chat = new ScriptedChatClient(modelResponses);
        var executor = new FakeExecutor(execute);
        var service = new Nl2SqlService(
            new FakeSchemaProvider(),
            new SqlGenerator(chat, options, TimeProvider.System),
            new SqlSafetyValidator(options),
            executor,
            new ResultSummarizer(chat),
            options,
            NullLogger<Nl2SqlService>.Instance);
        return (service, chat, executor);
    }

    [Fact]
    public async Task Happy_path_returns_sql_rows_chart_and_summary()
    {
        var (service, _, executor) = Create(_ => MonthlyResult, MonthlySalesJson, SummaryJson);

        var response = await service.AskAsync("Show monthly orders", CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal(1, response.Attempts);
        Assert.False(response.Sql!.EndsWith(';'));
        Assert.Single(executor.Executed);
        Assert.Equal("line", response.Chart.Type);
        Assert.Equal(3, response.Rows.Count);
        Assert.Equal("Orders grew steadily.", response.Summary);
        Assert.Equal(240, response.InputTokens + response.OutputTokens);
    }

    [Fact]
    public async Task Unsafe_sql_is_never_executed_and_the_model_is_asked_to_fix_it()
    {
        const string unsafeJson = """{"sql":"DELETE FROM dbo.Orders","explanation":"x","chart":{"type":"table"}}""";
        var (service, chat, executor) = Create(_ => MonthlyResult, unsafeJson, MonthlySalesJson, SummaryJson);

        var response = await service.AskAsync("Show monthly orders", CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal(2, response.Attempts);
        Assert.DoesNotContain(executor.Executed, sql => sql.Contains("DELETE", StringComparison.OrdinalIgnoreCase));
        var correction = chat.Calls[1].Last().Text;
        Assert.Contains("rejected by the safety validator", correction);
    }

    [Fact]
    public async Task Sql_server_errors_are_fed_back_for_self_correction()
    {
        var calls = 0;
        var (service, chat, _) = Create(
            sql => ++calls == 1 ? throw new QueryExecutionException("Invalid column name 'Revenue'.", new InvalidOperationException()) : MonthlyResult,
            MonthlySalesJson, MonthlySalesJson, SummaryJson);

        var response = await service.AskAsync("Show monthly orders", CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal(2, response.Attempts);
        Assert.Contains("Invalid column name", chat.Calls[1].Last().Text);
    }

    [Fact]
    public async Task Gives_up_after_max_attempts_without_running_anything()
    {
        const string dropJson = """{"sql":"DROP TABLE dbo.Orders"}""";
        var (service, _, executor) = Create(_ => MonthlyResult, dropJson, dropJson, dropJson);

        var response = await service.AskAsync("Remove the orders table", CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal(3, response.Attempts);
        Assert.Empty(executor.Executed);
        Assert.Equal(3, response.Errors.Count);
    }

    [Fact]
    public async Task Unanswerable_questions_return_the_models_explanation()
    {
        const string cannot = """{"sql":"","explanation":"There is no employee data in this database.","cannotAnswer":true}""";
        var (service, _, executor) = Create(_ => MonthlyResult, cannot);

        var response = await service.AskAsync("What is the average employee salary?", CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal("There is no employee data in this database.", response.Explanation);
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public void System_prompt_contains_schema_relationships_and_business_rules()
    {
        var options = Options.Create(new Nl2SqlOptions { BusinessRules = ["Revenue = Quantity * UnitPrice"] });
        var generator = new SqlGenerator(new ScriptedChatClient(), options, TimeProvider.System);

        var prompt = generator.BuildSystemPrompt(new FakeSchemaProvider().GetSchemaAsync(CancellationToken.None).Result);

        Assert.Contains("TABLE dbo.Orders", prompt);
        Assert.Contains("dbo.OrderItems.OrderId -> dbo.Orders.OrderId", prompt);
        Assert.Contains("Revenue = Quantity * UnitPrice", prompt);
    }
}
