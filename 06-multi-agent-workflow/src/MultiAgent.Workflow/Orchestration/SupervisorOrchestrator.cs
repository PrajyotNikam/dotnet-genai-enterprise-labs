using System.Diagnostics;
using System.Text;
using GenAI.Labs.Common;
using Microsoft.Extensions.Logging;
using MultiAgent.Workflow.Agents;
using MultiAgent.Workflow.Configuration;
using MultiAgent.Workflow.Tracking;

namespace MultiAgent.Workflow.Orchestration;

/// <summary>
/// Supervisor pattern: the Supervisor agent plans, the Research and Analyst agents iterate until the Supervisor
/// approves (or the iteration budget is spent), then the Report agent writes the deliverable.
/// Every call is retried on transient errors, time-boxed, and tracked with tokens and latency.
/// </summary>
public sealed class SupervisorOrchestrator(
    AgentTeam team,
    ExecutionTracker tracker,
    TokenUsageLedger ledger,
    WorkflowOptions options,
    ILogger<SupervisorOrchestrator> logger)
{
    public async Task<WorkflowResult> RunAsync(string topic, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var plan = ResearchPlan.Default(topic);
        var research = new StringBuilder();
        var analysis = new AnalysisResult();
        var iterations = 0;

        try
        {
            // 1. Supervisor plans the work.
            var planText = await RunAgentAsync(team.Supervisor, "plan", AgentPrompts.PlanTask(topic), cancellationToken);
            if (LlmJson.TryDeserialize<ResearchPlan>(planText, out var parsedPlan) && parsedPlan is { ResearchQuestions.Count: > 0 })
            {
                plan = parsedPlan;
            }
            else
            {
                logger.LogWarning("Supervisor plan was not valid JSON; using the default plan");
            }

            IReadOnlyList<string> questions = plan.ResearchQuestions;
            string? feedback = null;

            // 2. Research ⇄ analysis loop, reviewed by the supervisor.
            while (true)
            {
                iterations++;
                var notes = await RunAgentAsync(team.Researcher, $"research-{iterations}", AgentPrompts.ResearchTask(topic, questions, feedback), cancellationToken);
                research.AppendLine($"## Research round {iterations}").AppendLine(notes).AppendLine();

                var analysisText = await RunAgentAsync(team.Analyst, $"analyze-{iterations}", AgentPrompts.AnalysisTask(topic, plan, research.ToString()), cancellationToken);
                analysis = LlmJson.TryDeserialize<AnalysisResult>(analysisText, out var parsedAnalysis) && parsedAnalysis is not null
                    ? parsedAnalysis
                    : new AnalysisResult { KeyFindings = [analysisText.Trim()], Confidence = 0.5 };

                if (iterations >= Math.Max(1, options.MaxIterations))
                {
                    logger.LogInformation("Iteration budget reached after {Iterations} round(s)", iterations);
                    break;
                }

                var reviewText = await RunAgentAsync(team.Supervisor, $"review-{iterations}", AgentPrompts.ReviewTask(topic, plan, analysis), cancellationToken);
                var decision = LlmJson.TryDeserialize<SupervisorDecision>(reviewText, out var parsedDecision) && parsedDecision is not null
                    ? parsedDecision
                    : new SupervisorDecision();

                if (decision.IsApproved || decision.AdditionalQuestions.Count == 0)
                {
                    logger.LogInformation("Supervisor approved the analysis after {Iterations} round(s)", iterations);
                    break;
                }

                logger.LogInformation("Supervisor requested another round: {Feedback}", decision.Feedback);
                questions = decision.AdditionalQuestions;
                feedback = decision.Feedback;
            }

            // 3. Report.
            var report = await RunAgentAsync(team.Reporter, "report", AgentPrompts.ReportTask(topic, plan, research.ToString(), analysis), cancellationToken);
            return Result(topic, true, null, plan, research, analysis, report.Trim(), iterations, stopwatch);
        }
        catch (WorkflowStepException ex)
        {
            logger.LogError(ex, "Workflow failed at step {Step}", ex.Step);
            return Result(topic, false, ex.Message, plan, research, analysis, string.Empty, iterations, stopwatch);
        }
    }

    private async Task<string> RunAgentAsync(NamedAgent agent, string stepName, string prompt, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var step = tracker.Start(agent.Name, stepName, attempt, prompt.Length);
            var before = ledger.Get(agent.Name);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, options.StepTimeoutSeconds)));

                var response = await agent.Agent.RunAsync(prompt, cancellationToken: timeout.Token);
                var text = response.Text ?? string.Empty;
                var after = ledger.Get(agent.Name);
                tracker.Succeed(step, text.Length, after.InputTokens - before.InputTokens, after.OutputTokens - before.OutputTokens);
                logger.LogInformation("{Agent} finished {Step} ({Chars} chars)", agent.Name, stepName, text.Length);
                return text;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                tracker.Fail(step, ex);
                if (attempt > options.MaxRetries)
                {
                    throw new WorkflowStepException(stepName, ex);
                }

                var delay = TimeSpan.FromMilliseconds(options.RetryBaseDelayMs * Math.Pow(2, attempt - 1));
                logger.LogWarning("{Agent} failed {Step} (attempt {Attempt}): {Error}. Retrying in {Delay} ms", agent.Name, stepName, attempt, ex.Message, delay.TotalMilliseconds);
                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    private WorkflowResult Result(
        string topic, bool succeeded, string? error, ResearchPlan plan, StringBuilder research,
        AnalysisResult analysis, string report, int iterations, Stopwatch stopwatch) =>
        new(topic, succeeded, error, plan, research.ToString().Trim(), analysis, report, iterations,
            tracker.Steps, ledger.Snapshot(), Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1));
}
