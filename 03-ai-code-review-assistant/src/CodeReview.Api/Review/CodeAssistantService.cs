using System.Text;
using CodeReview.Api.Analysis;
using GenAI.Labs.Common;
using Microsoft.Extensions.AI;

namespace CodeReview.Api.Review;

/// <summary>
/// LLM-backed review, test generation and explanation over Microsoft.Extensions.AI <see cref="IChatClient"/>
/// (provider-agnostic; Azure OpenAI in this lab). Roslyn grounds the review and validates generated tests.
/// </summary>
public sealed class CodeAssistantService(IChatClient chatClient, StaticAnalyzer analyzer, ILogger<CodeAssistantService> logger)
{
    private const int MaxDiffCharsForModel = 60_000;

    public async Task<CodeReviewReport> ReviewCodeAsync(string code, string fileName, string? context, CancellationToken ct)
    {
        var analysis = analyzer.Analyze(code, fileName);
        var (review, parsed, usage) = await AskForReviewAsync(Prompts.ReviewRequest(code, context, analysis), ct);
        return new CodeReviewReport([new FileReview(fileName, analysis)], review, usage, parsed);
    }

    public async Task<CodeReviewReport> ReviewDiffAsync(string diff, string? context, CancellationToken ct)
    {
        var files = DiffParser.Parse(diff);
        var fileReviews = files
            .Where(f => f.IsCSharp && !f.IsDeleted && f.AddedLines.Count > 0)
            .Select(f => new FileReview(f.Path, AnalyzeAddedLines(f)))
            .ToList();

        var prompt = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(context))
        {
            prompt.AppendLine($"Context from the author: {context}");
        }

        prompt.AppendLine("Review this pull-request diff. Only comment on added or changed lines; use new-file line numbers.");
        foreach (var review in fileReviews)
        {
            foreach (var issue in review.StaticAnalysis.Issues)
            {
                prompt.AppendLine($"- {review.FileName} line {issue.Line} [{issue.RuleId}] {issue.Message}");
            }
        }

        prompt.AppendLine();
        prompt.AppendLine("```diff");
        prompt.AppendLine(diff.Length > MaxDiffCharsForModel ? diff[..MaxDiffCharsForModel] + "\n… (diff truncated)" : diff);
        prompt.AppendLine("```");

        var (aiReview, parsed, usage) = await AskForReviewAsync(prompt.ToString(), ct);
        return new CodeReviewReport(fileReviews, aiReview, usage, parsed);
    }

    public async Task<TestGenerationResult> GenerateTestsAsync(string code, string? framework, CancellationToken ct)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, Prompts.TestWriter),
            new(ChatRole.User, $"Target framework: {framework ?? "xUnit"} on .NET 10.\n\nCode under test:\n```csharp\n{code}\n```"),
        };

        long input = 0, output = 0;
        GeneratedTests tests = new();
        IReadOnlyList<string> errors = [];
        const int maxAttempts = 2;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var response = await chatClient.GetResponseAsync(messages, JsonOptions(maxTokens: 4000), ct);
            input += response.Usage?.InputTokenCount ?? 0;
            output += response.Usage?.OutputTokenCount ?? 0;

            if (!LlmJson.TryDeserialize<GeneratedTests>(response.Text, out var parsed) || parsed is null || string.IsNullOrWhiteSpace(parsed.TestCode))
            {
                parsed = new GeneratedTests { TestCode = response.Text, Notes = "Model did not return the expected JSON; raw output returned." };
            }

            tests = parsed;
            errors = StaticAnalyzer.SyntaxErrors(tests.TestCode);
            if (errors.Count == 0)
            {
                return new TestGenerationResult(tests, true, errors, attempt, new TokenUsage(input, output));
            }

            logger.LogInformation("Generated tests had {Count} syntax errors on attempt {Attempt}; asking the model to repair", errors.Count, attempt);
            messages.Add(new ChatMessage(ChatRole.Assistant, response.Text));
            messages.Add(new ChatMessage(ChatRole.User,
                "The C# compiler reported these syntax errors. Return the corrected file in the same JSON shape:\n- " + string.Join("\n- ", errors)));
        }

        return new TestGenerationResult(tests, false, errors, maxAttempts, new TokenUsage(input, output));
    }

    public async Task<ExplanationResult> ExplainAsync(string code, string? audience, CancellationToken ct)
    {
        var who = string.IsNullOrWhiteSpace(audience) ? "a developer new to this codebase" : audience;
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, Prompts.Explainer),
            new(ChatRole.User, $"Audience: {who}\n\n```csharp\n{code}\n```"),
        };

        var response = await chatClient.GetResponseAsync(messages, new ChatOptions { Temperature = 0.3f, MaxOutputTokens = 1800 }, ct);
        return new ExplanationResult(response.Text, who, Usage(response));
    }

    internal static AiReview ParseReview(string text, out bool parsed)
    {
        parsed = LlmJson.TryDeserialize<AiReview>(text, out var review) && review is not null;
        return parsed
            ? review!
            : new AiReview { Summary = text.Trim(), RiskLevel = "Unknown" };
    }

    private StaticAnalysisResult AnalyzeAddedLines(FileDiff file)
    {
        // Added lines are analysed as a fragment; syntax errors are expected for partial code, so skip them.
        var fragment = string.Join('\n', file.AddedLines.Select(l => l.Text));
        var result = analyzer.Analyze(fragment, file.Path, includeSyntaxErrors: false);

        // Map fragment line numbers back to the real line numbers in the new file.
        var remapped = result.Issues
            .Select(issue => issue with { Line = issue.Line - 1 < file.AddedLines.Count ? file.AddedLines[issue.Line - 1].NewLineNumber : issue.Line })
            .ToList();
        return result with { Issues = remapped };
    }

    private async Task<(AiReview Review, bool Parsed, TokenUsage Usage)> AskForReviewAsync(string userPrompt, CancellationToken ct)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, Prompts.Reviewer),
            new(ChatRole.User, userPrompt),
        };

        var response = await chatClient.GetResponseAsync(messages, JsonOptions(maxTokens: 3000), ct);
        var review = ParseReview(response.Text, out var parsed);
        if (!parsed)
        {
            logger.LogWarning("Model review was not valid JSON; returning raw text as the summary");
        }

        return (review, parsed, Usage(response));
    }

    private static ChatOptions JsonOptions(int maxTokens) => new()
    {
        Temperature = 0.1f,
        MaxOutputTokens = maxTokens,
        ResponseFormat = ChatResponseFormat.Json,
    };

    private static TokenUsage Usage(ChatResponse response) =>
        new(response.Usage?.InputTokenCount ?? 0, response.Usage?.OutputTokenCount ?? 0);
}
