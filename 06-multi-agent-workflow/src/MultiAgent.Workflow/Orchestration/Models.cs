using GenAI.Labs.Common;
using MultiAgent.Workflow.Tracking;

namespace MultiAgent.Workflow.Orchestration;

public sealed record ResearchPlan
{
    public string Objective { get; init; } = string.Empty;
    public List<string> ResearchQuestions { get; init; } = [];
    public List<string> SuccessCriteria { get; init; } = [];

    public static ResearchPlan Default(string topic) => new()
    {
        Objective = $"Produce a decision-ready briefing on: {topic}",
        ResearchQuestions =
        [
            $"What is the current state and key facts about {topic}?",
            $"What are the main benefits and use cases related to {topic}?",
            $"What risks, costs and constraints apply to {topic}?",
        ],
        SuccessCriteria = ["Findings are sourced", "Risks have mitigations", "Recommendations are actionable"],
    };
}

public sealed record AnalysisResult
{
    public List<string> KeyFindings { get; init; } = [];
    public List<string> Risks { get; init; } = [];
    public List<string> Opportunities { get; init; } = [];
    public List<string> Gaps { get; init; } = [];
    public double Confidence { get; init; }
}

public sealed record SupervisorDecision
{
    public string Decision { get; init; } = "approve";
    public string Feedback { get; init; } = string.Empty;
    public List<string> AdditionalQuestions { get; init; } = [];

    public bool IsApproved => !string.Equals(Decision, "revise", StringComparison.OrdinalIgnoreCase);
}

public sealed record WorkflowResult(
    string Topic,
    bool Succeeded,
    string? Error,
    ResearchPlan Plan,
    string ResearchNotes,
    AnalysisResult Analysis,
    string Report,
    int Iterations,
    IReadOnlyList<ExecutionStep> Steps,
    IReadOnlyList<TokenUsageSnapshot> TokenUsage,
    double DurationMs);

public sealed class WorkflowStepException(string step, Exception innerException)
    : Exception($"Workflow step '{step}' failed after all retries: {innerException.Message}", innerException)
{
    public string Step { get; } = step;
}
