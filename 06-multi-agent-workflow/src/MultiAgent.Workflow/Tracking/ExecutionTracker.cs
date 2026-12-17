using System.Diagnostics;
using System.Text.Json.Serialization;

namespace MultiAgent.Workflow.Tracking;

public enum StepStatus
{
    Running,
    Succeeded,
    Failed,
}

public sealed class ExecutionStep
{
    public int Sequence { get; init; }
    public required string Agent { get; init; }
    public required string Step { get; init; }
    public int Attempt { get; init; }
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
    public StepStatus Status { get; set; } = StepStatus.Running;
    public double DurationMs { get; set; }
    public int PromptChars { get; init; }
    public int ResponseChars { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public string? Error { get; set; }
    public string? Note { get; set; }

    [JsonIgnore]
    internal long StartTimestamp { get; init; } = Stopwatch.GetTimestamp();
}

/// <summary>Records every agent invocation (including failed attempts) with timing, size and token usage.</summary>
public sealed class ExecutionTracker
{
    private readonly Lock _gate = new();
    private readonly List<ExecutionStep> _steps = [];

    public IReadOnlyList<ExecutionStep> Steps
    {
        get
        {
            lock (_gate)
            {
                return _steps.ToList();
            }
        }
    }

    public int FailedAttempts => Steps.Count(s => s.Status == StepStatus.Failed);

    public ExecutionStep Start(string agent, string step, int attempt, int promptChars)
    {
        lock (_gate)
        {
            var record = new ExecutionStep
            {
                Sequence = _steps.Count + 1,
                Agent = agent,
                Step = step,
                Attempt = attempt,
                PromptChars = promptChars,
            };
            _steps.Add(record);
            return record;
        }
    }

    public void Succeed(ExecutionStep step, int responseChars, long inputTokens, long outputTokens, string? note = null)
    {
        lock (_gate)
        {
            step.Status = StepStatus.Succeeded;
            step.DurationMs = Math.Round(Stopwatch.GetElapsedTime(step.StartTimestamp).TotalMilliseconds, 1);
            step.ResponseChars = responseChars;
            step.InputTokens = inputTokens;
            step.OutputTokens = outputTokens;
            step.Note = note;
        }
    }

    public void Fail(ExecutionStep step, Exception exception)
    {
        lock (_gate)
        {
            step.Status = StepStatus.Failed;
            step.DurationMs = Math.Round(Stopwatch.GetElapsedTime(step.StartTimestamp).TotalMilliseconds, 1);
            step.Error = $"{exception.GetType().Name}: {exception.Message}";
        }
    }

    public void Annotate(ExecutionStep step, string note)
    {
        lock (_gate)
        {
            step.Note = note;
        }
    }
}
