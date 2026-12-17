using System.Text;
using GenAI.Labs.Common;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.AzureOpenAI;
using SupportAssistant.Api.Data;

namespace SupportAssistant.Api.Ai;

public sealed record ConversationAnalysis
{
    public string Category { get; init; } = "Other";
    public Sentiment Sentiment { get; init; } = Sentiment.Neutral;

    /// <summary>-1 (very negative) to +1 (very positive).</summary>
    public double SentimentScore { get; init; }

    public string Intent { get; init; } = string.Empty;
    public bool CustomerRequestedHuman { get; init; }
    public bool IssueResolved { get; init; }
    public string Summary { get; init; } = string.Empty;
    public List<string> SuggestedReplies { get; init; } = [];
}

/// <summary>
/// One structured LLM call per customer turn: complaint category, sentiment, intent, resolution state,
/// a running summary and suggested replies for human agents. It reads the whole conversation history.
/// </summary>
public sealed class ConversationAnalyzer(Kernel kernel, ILogger<ConversationAnalyzer> logger)
{
    public static readonly string[] Categories =
    [
        "Shipping", "Returns & Refunds", "Billing", "Account & Login", "Technical Issue",
        "Product Inquiry", "Fraud & Security", "Complaint", "Legal", "Other",
    ];

    private static readonly string SystemPrompt = $$"""
        You analyse customer-support conversations for a consumer electronics retailer.
        Read the entire conversation and return JSON only:
        {
          "category": one of [{{string.Join(", ", Categories.Select(c => $"\"{c}\""))}}],
          "sentiment": "Positive" | "Neutral" | "Negative",
          "sentimentScore": number from -1.0 (furious) to 1.0 (delighted) for the customer's LATEST message,
          "intent": short description of what the customer wants,
          "customerRequestedHuman": true if the customer asks for a person, agent, manager or supervisor,
          "issueResolved": true only if the customer confirms the problem is solved,
          "summary": one or two sentences summarising the whole conversation so far,
          "suggestedReplies": two or three short, empathetic replies a human agent could send next
        }
        """;

    public async Task<ConversationAnalysis> AnalyzeAsync(IReadOnlyList<Message> messages, CancellationToken cancellationToken)
    {
        var transcript = new StringBuilder();
        foreach (var message in messages.OrderBy(m => m.SentAt).TakeLast(30))
        {
            transcript.AppendLine($"{message.Sender}: {message.Text}");
        }

        var history = new ChatHistory(SystemPrompt);
        history.AddUserMessage($"Conversation:\n{transcript}");

        var settings = new AzureOpenAIPromptExecutionSettings
        {
            Temperature = 0,
            MaxTokens = 600,
            ResponseFormat = "json_object",
        };

        var chat = kernel.GetRequiredService<IChatCompletionService>();
        var result = await chat.GetChatMessageContentAsync(history, settings, kernel, cancellationToken);
        var analysis = Parse(result.Content);
        logger.LogInformation(
            "Analysis: {Category}, {Sentiment} ({Score:0.00}), human requested: {Human}",
            analysis.Category, analysis.Sentiment, analysis.SentimentScore, analysis.CustomerRequestedHuman);
        return analysis;
    }

    /// <summary>Parses and sanitises the model output; never throws.</summary>
    internal static ConversationAnalysis Parse(string? json)
    {
        if (!LlmJson.TryDeserialize<ConversationAnalysis>(json, out var analysis) || analysis is null)
        {
            return new ConversationAnalysis { Summary = "Analysis unavailable." };
        }

        var category = Categories.FirstOrDefault(c => c.Equals(analysis.Category?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Other";
        var score = double.IsFinite(analysis.SentimentScore) ? Math.Clamp(analysis.SentimentScore, -1, 1) : 0;

        return analysis with
        {
            Category = category,
            SentimentScore = Math.Round(score, 2),
            SuggestedReplies = (analysis.SuggestedReplies ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Take(3).ToList(),
        };
    }
}
