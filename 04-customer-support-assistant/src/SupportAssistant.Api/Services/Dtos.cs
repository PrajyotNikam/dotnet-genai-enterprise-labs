using System.Text.Json;
using SupportAssistant.Api.Data;

namespace SupportAssistant.Api.Services;

public sealed record MessageDto(Guid Id, Guid ConversationId, MessageSender Sender, string SenderName, string Text, DateTimeOffset SentAt, Sentiment? Sentiment, double? SentimentScore)
{
    public static MessageDto From(Message m) => new(m.Id, m.ConversationId, m.Sender, m.SenderName, m.Text, m.SentAt, m.Sentiment, m.SentimentScore);
}

public sealed record ConversationSummaryDto(
    Guid Id,
    string CustomerName,
    string CustomerEmail,
    ConversationStatus Status,
    string? Category,
    Sentiment? LatestSentiment,
    double? LatestSentimentScore,
    EscalationPriority? Priority,
    string? EscalationReason,
    string? AssignedAgent,
    string? Summary,
    IReadOnlyList<string> SuggestedReplies,
    int CustomerTurns,
    DateTimeOffset UpdatedAt)
{
    public static ConversationSummaryDto From(Conversation c) => new(
        c.Id, c.CustomerName, c.CustomerEmail, c.Status, c.Category, c.LatestSentiment, c.LatestSentimentScore,
        c.Priority, c.EscalationReason, c.AssignedAgent, c.Summary, ParseReplies(c.SuggestedRepliesJson), c.CustomerTurns, c.UpdatedAt);

    private static IReadOnlyList<string> ParseReplies(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

public sealed record ConversationDetailsDto(ConversationSummaryDto Conversation, IReadOnlyList<MessageDto> Messages);
