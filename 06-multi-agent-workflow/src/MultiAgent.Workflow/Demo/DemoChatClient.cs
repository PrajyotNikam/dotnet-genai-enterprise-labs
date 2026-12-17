using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using MultiAgent.Workflow.Agents;
using MultiAgent.Workflow.Tools;

namespace MultiAgent.Workflow.Demo;

/// <summary>
/// Offline stand-in for a model so the whole workflow (agents, tracking, retries, reports) can be run and
/// demonstrated with <c>--demo</c>, without Azure credentials. Responses are deterministic and use the real
/// knowledge base for research. Token counts are estimated at ~4 characters per token.
/// </summary>
public sealed class DemoChatClient(string agentName, KnowledgeBaseTool knowledgeBase) : IChatClient
{
    private int _reviews;

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        var prompt = list.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        var topic = Field(prompt, "TOPIC:") ?? "the topic";

        var text = agentName switch
        {
            AgentTeam.SupervisorName when prompt.Contains("TASK: PLAN", StringComparison.Ordinal) => Plan(topic),
            AgentTeam.SupervisorName => Review(),
            AgentTeam.ResearcherName => Research(prompt),
            AgentTeam.AnalystName => Analyze(prompt),
            _ => Report(topic, prompt),
        };

        var inputChars = list.Sum(m => m.Text?.Length ?? 0);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            Usage = new UsageDetails { InputTokenCount = inputChars / 4, OutputTokenCount = text.Length / 4 },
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

    private static string Plan(string topic) => JsonSerializer.Serialize(new
    {
        objective = $"Give leadership a sourced recommendation on: {topic}",
        researchQuestions = new[]
        {
            "Which claims processing steps benefit most from generative AI automation?",
            "What governance, privacy and regulatory controls are required?",
            "What does it cost to run and how is ROI measured?",
            "Which Azure AI platform capabilities support the solution?",
        },
        successCriteria = new[] { "Every finding cites an internal source", "Top risks have mitigations", "A phased roadmap is proposed" },
    });

    private string Review()
    {
        // First review asks for one more round to demonstrate the supervisor feedback loop.
        if (Interlocked.Increment(ref _reviews) == 1)
        {
            return JsonSerializer.Serialize(new
            {
                decision = "revise",
                feedback = "Cost evidence is thin; quantify run costs and the evaluation approach before reporting.",
                additionalQuestions = new[] { "How are token costs controlled and monitored?", "How is model quality evaluated before release?" },
            });
        }

        return JsonSerializer.Serialize(new { decision = "approve", feedback = "Sufficient for an executive decision.", additionalQuestions = Array.Empty<string>() });
    }

    private string Research(string prompt)
    {
        var notes = new StringBuilder();
        foreach (var question in Bullets(prompt, "QUESTIONS:"))
        {
            notes.AppendLine($"### {question}");
            var passages = knowledgeBase.Rank(question).Take(2).ToList();
            if (passages.Count == 0)
            {
                notes.AppendLine("- No internal source found for this question.");
            }

            foreach (var passage in passages)
            {
                var firstSentence = passage.Text.Split(". ", 2)[0].TrimEnd('.').Replace('\n', ' ');
                notes.AppendLine($"- {firstSentence}. (source: {passage.Source} › {passage.Heading})");
            }

            notes.AppendLine();
        }

        return notes.ToString().TrimEnd();
    }

    private static string Analyze(string prompt)
    {
        var findings = prompt.Split('\n')
            .Where(line => line.StartsWith("- ", StringComparison.Ordinal) && line.Contains("(source:", StringComparison.Ordinal))
            .Select(line => line[2..].Trim())
            .Distinct()
            .Take(6)
            .ToArray();
        var secondRound = prompt.Contains("Research round 2", StringComparison.Ordinal);

        return JsonSerializer.Serialize(new
        {
            keyFindings = findings,
            risks = new[]
            {
                "Hallucinated or unsupported statements in customer-facing claim decisions",
                "Personal data exposure if prompts or logs are not governed",
                "Run-cost growth as usage scales",
            },
            opportunities = new[] { "Faster first notice of loss intake", "Adjuster time freed from document summarisation" },
            gaps = secondRound ? Array.Empty<string>() : new[] { "Run-cost figures", "Evaluation approach" },
            confidence = secondRound ? 0.82 : 0.6,
        });
    }

    private static string Report(string topic, string prompt)
    {
        var report = new StringBuilder();
        report.AppendLine($"# {topic}");
        report.AppendLine();
        report.AppendLine("## Executive summary");
        report.AppendLine("Generative AI can shorten claims cycle times by automating intake, document summarisation and correspondence, provided it runs inside a governed platform with human review of decisions. A phased rollout, starting with low-risk internal assistance, is recommended.");
        report.AppendLine();
        Section(report, "Key findings", Bullets(prompt, "KEY FINDINGS:"));
        Section(report, "Risks and mitigations", Bullets(prompt, "RISKS:"));
        report.AppendLine("## Recommendations");
        report.AppendLine("1. Start with an adjuster copilot for document summarisation (human in the loop).");
        report.AppendLine("2. Stand up governance: data classification, prompt/response logging with PII redaction, evaluation gates.");
        report.AppendLine("3. Track cost per claim and quality metrics from day one; scale only after targets are met.");
        report.AppendLine();
        Section(report, "Open questions", Bullets(prompt, "GAPS:"));
        report.AppendLine("## Sources");
        report.AppendLine("Internal knowledge base (see citations in the research notes).");
        report.AppendLine();
        report.AppendLine("_Generated in --demo mode with an offline model stand-in._");
        return report.ToString();
    }

    private static void Section(StringBuilder report, string title, IReadOnlyList<string> items)
    {
        report.AppendLine($"## {title}");
        foreach (var item in items.DefaultIfEmpty("(none)"))
        {
            report.AppendLine($"- {item}");
        }

        report.AppendLine();
    }

    private static string? Field(string prompt, string label) =>
        prompt.Split('\n').FirstOrDefault(line => line.StartsWith(label, StringComparison.Ordinal)) is { } line
            ? line[label.Length..].Trim()
            : null;

    private static IReadOnlyList<string> Bullets(string prompt, string header)
    {
        var lines = prompt.Split('\n');
        var start = Array.FindIndex(lines, line => line.Trim() == header);
        if (start < 0)
        {
            return [];
        }

        return lines
            .Skip(start + 1)
            .TakeWhile(line => line.StartsWith("- ", StringComparison.Ordinal))
            .Select(line => line[2..].Trim())
            .Where(line => line != "(none)")
            .ToList();
    }
}
