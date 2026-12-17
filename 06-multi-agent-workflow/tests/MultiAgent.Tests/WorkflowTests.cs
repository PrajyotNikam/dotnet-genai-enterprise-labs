using System.Runtime.CompilerServices;
using GenAI.Labs.Common;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using MultiAgent.Workflow.Agents;
using MultiAgent.Workflow.Configuration;
using MultiAgent.Workflow.Demo;
using MultiAgent.Workflow.Orchestration;
using MultiAgent.Workflow.Tools;
using MultiAgent.Workflow.Tracking;

namespace MultiAgent.Tests;

/// <summary>Scripted model: each queued item is either a response string or an exception to throw.</summary>
internal sealed class ScriptedChatClient(params object[] script) : IChatClient
{
    private readonly Queue<object> _script = new(script);

    public List<string> Prompts { get; } = [];

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Prompts.Add(messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty);
        var next = _script.Count > 0 ? _script.Dequeue() : "{}";
        if (next is Exception exception)
        {
            throw exception;
        }

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, (string)next))
        {
            Usage = new UsageDetails { InputTokenCount = 50, OutputTokenCount = 10 },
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

public class SupervisorOrchestratorTests
{
    private const string PlanJson = """{"objective":"Decide","researchQuestions":["Q1","Q2"],"successCriteria":["Sourced"]}""";
    private const string AnalysisJson = """{"keyFindings":["F1"],"risks":["R1"],"opportunities":["O1"],"gaps":[],"confidence":0.9}""";
    private const string Approve = """{"decision":"approve","feedback":"ok","additionalQuestions":[]}""";
    private const string Revise = """{"decision":"revise","feedback":"need costs","additionalQuestions":["What does it cost?"]}""";

    private static readonly KnowledgeBaseTool EmptyKnowledge = new([]);

    private static (SupervisorOrchestrator Orchestrator, TokenUsageLedger Ledger, Dictionary<string, ScriptedChatClient> Clients) Create(
        ScriptedChatClient supervisor, ScriptedChatClient researcher, ScriptedChatClient analyst, ScriptedChatClient reporter, int maxIterations = 2)
    {
        var clients = new Dictionary<string, ScriptedChatClient>
        {
            [AgentTeam.SupervisorName] = supervisor,
            [AgentTeam.ResearcherName] = researcher,
            [AgentTeam.AnalystName] = analyst,
            [AgentTeam.ReporterName] = reporter,
        };
        var ledger = new TokenUsageLedger();
        var team = AgentTeam.Create(name => clients[name], ledger, EmptyKnowledge);
        var options = new WorkflowOptions { MaxIterations = maxIterations, MaxRetries = 1, RetryBaseDelayMs = 1, StepTimeoutSeconds = 30 };
        var orchestrator = new SupervisorOrchestrator(team, new ExecutionTracker(), ledger, options, NullLogger<SupervisorOrchestrator>.Instance);
        return (orchestrator, ledger, clients);
    }

    [Fact]
    public async Task Approved_first_round_runs_plan_research_analysis_review_and_report()
    {
        var (orchestrator, ledger, _) = Create(
            new ScriptedChatClient(PlanJson, Approve),
            new ScriptedChatClient("### Q1\n- fact (source: a.md › x)"),
            new ScriptedChatClient(AnalysisJson),
            new ScriptedChatClient("# Report"));

        var result = await orchestrator.RunAsync("AI in claims", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("# Report", result.Report);
        Assert.Equal(1, result.Iterations);
        Assert.Equal(new[] { "plan", "research-1", "analyze-1", "review-1", "report" }, result.Steps.Select(s => s.Step));
        Assert.All(result.Steps, s => Assert.Equal(StepStatus.Succeeded, s.Status));
        Assert.Equal(new[] { "F1" }, result.Analysis.KeyFindings);
        Assert.Equal(4, ledger.Snapshot().Count);
        Assert.Equal(5 * 60, ledger.Total().TotalTokens);
        Assert.All(result.Steps, s => Assert.Equal(60, s.InputTokens + s.OutputTokens));
    }

    [Fact]
    public async Task Supervisor_can_request_another_research_round_with_new_questions()
    {
        var researcher = new ScriptedChatClient("round 1 notes", "round 2 notes");
        var (orchestrator, _, _) = Create(
            new ScriptedChatClient(PlanJson, Revise),
            researcher,
            new ScriptedChatClient(AnalysisJson, AnalysisJson),
            new ScriptedChatClient("# Report"),
            maxIterations: 2);

        var result = await orchestrator.RunAsync("AI in claims", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Iterations);
        Assert.Contains("What does it cost?", researcher.Prompts[1]);
        Assert.Contains("need costs", researcher.Prompts[1]);
        Assert.Contains("round 2 notes", result.ResearchNotes);
        Assert.Equal(new[] { "plan", "research-1", "analyze-1", "review-1", "research-2", "analyze-2", "report" }, result.Steps.Select(s => s.Step));
    }

    [Fact]
    public async Task Transient_failures_are_retried_and_tracked()
    {
        var (orchestrator, _, _) = Create(
            new ScriptedChatClient(PlanJson, Approve),
            new ScriptedChatClient(new HttpRequestException("429 Too Many Requests"), "notes"),
            new ScriptedChatClient(AnalysisJson),
            new ScriptedChatClient("# Report"));

        var result = await orchestrator.RunAsync("AI in claims", CancellationToken.None);

        Assert.True(result.Succeeded);
        var research = result.Steps.Where(s => s.Step == "research-1").ToList();
        Assert.Equal(2, research.Count);
        Assert.Equal(StepStatus.Failed, research[0].Status);
        Assert.Contains("429", research[0].Error);
        Assert.Equal(StepStatus.Succeeded, research[1].Status);
        Assert.Equal(2, research[1].Attempt);
    }

    [Fact]
    public async Task Persistent_failure_stops_the_workflow_with_an_error()
    {
        var (orchestrator, _, _) = Create(
            new ScriptedChatClient(PlanJson, Approve),
            new ScriptedChatClient(new InvalidOperationException("boom"), new InvalidOperationException("boom again")),
            new ScriptedChatClient(AnalysisJson),
            new ScriptedChatClient("# Report"));

        var result = await orchestrator.RunAsync("AI in claims", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("research-1", result.Error);
        Assert.Equal(string.Empty, result.Report);
        Assert.Equal(2, result.Steps.Count(s => s.Status == StepStatus.Failed));
    }

    [Fact]
    public async Task Invalid_json_falls_back_to_safe_defaults()
    {
        var researcher = new ScriptedChatClient("notes");
        var (orchestrator, _, _) = Create(
            new ScriptedChatClient("I think we should research things.", "sure"),
            researcher,
            new ScriptedChatClient("Findings are good."),
            new ScriptedChatClient("# Report"));

        var result = await orchestrator.RunAsync("AI in claims", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.Plan.ResearchQuestions.Count);
        Assert.Equal(new[] { "Findings are good." }, result.Analysis.KeyFindings);
        Assert.Contains("QUESTIONS:", researcher.Prompts[0]);
    }

    [Fact]
    public async Task Demo_mode_runs_end_to_end_with_the_real_knowledge_base()
    {
        var knowledge = KnowledgeBaseTool.FromDirectory(Path.Combine(AppContext.BaseDirectory, "knowledge"));
        var ledger = new TokenUsageLedger();
        var team = AgentTeam.Create(name => new DemoChatClient(name, knowledge), ledger, knowledge);
        var orchestrator = new SupervisorOrchestrator(team, new ExecutionTracker(), ledger, new WorkflowOptions(), NullLogger<SupervisorOrchestrator>.Instance);

        var result = await orchestrator.RunAsync("Generative AI for insurance claims", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Iterations);
        Assert.Contains("# Generative AI for insurance claims", result.Report);
        Assert.Contains("(source:", result.ResearchNotes);
        Assert.NotEmpty(result.Analysis.KeyFindings);
        Assert.True(ledger.Total().TotalTokens > 0);

        var summary = RunReporter.Summarize(result);
        Assert.Contains("Supervisor", summary);
        Assert.Contains("Succeeded", summary);
    }
}

public class KnowledgeBaseToolTests
{
    private static readonly KnowledgeBaseTool Knowledge = new(KnowledgeBaseTool.Split("notes.md", """
        # Title
        ## Token costs
        Run cost is driven by input and output tokens.
        ## Human oversight
        Claims decisions require human review.
        """).ToList());

    [Fact]
    public void Splits_markdown_into_passages_by_heading()
    {
        Assert.Equal(new[] { "Token costs", "Human oversight" }, Knowledge.Passages.Select(p => p.Heading));
    }

    [Fact]
    public void Search_returns_the_best_passage_with_its_source()
    {
        var result = Knowledge.Search("how much do tokens cost", 1);

        Assert.StartsWith("[source: notes.md › Token costs]", result);
        Assert.DoesNotContain("Human oversight", result);
    }

    [Fact]
    public void Search_without_matches_reports_the_gap()
    {
        Assert.Contains("No internal documents matched", Knowledge.Search("quantum"));
    }

    [Fact]
    public void Shipped_knowledge_base_is_loaded()
    {
        var knowledge = KnowledgeBaseTool.FromDirectory(Path.Combine(AppContext.BaseDirectory, "knowledge"));

        Assert.True(knowledge.Passages.Count >= 12);
        Assert.Contains("claims-automation.md", knowledge.ListDocuments());
    }

    [Fact]
    public void Slugs_are_file_system_safe()
    {
        Assert.Equal("how-should-we-adopt-genai", RunReporter.Slug("How should we adopt GenAI?"));
    }
}
