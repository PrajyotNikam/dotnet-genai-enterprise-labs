namespace SupportAssistant.Api.Data;

public enum ConversationStatus
{
    Active,
    Escalated,
    Resolved,
}

public enum Sentiment
{
    Positive,
    Neutral,
    Negative,
}

public enum MessageSender
{
    Customer,
    Bot,
    Agent,
    System,
}

public enum EscalationPriority
{
    Low,
    Medium,
    High,
    Urgent,
}

public class Conversation
{
    public Guid Id { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public ConversationStatus Status { get; set; } = ConversationStatus.Active;
    public string? Category { get; set; }
    public Sentiment? LatestSentiment { get; set; }
    public double? LatestSentimentScore { get; set; }
    public int ConsecutiveNegativeTurns { get; set; }
    public int CustomerTurns { get; set; }
    public string? Summary { get; set; }
    public string? SuggestedRepliesJson { get; set; }
    public EscalationPriority? Priority { get; set; }
    public string? EscalationReason { get; set; }
    public string? AssignedAgent { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<Message> Messages { get; set; } = [];
}

public class Message
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public MessageSender Sender { get; set; }
    public string SenderName { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public DateTimeOffset SentAt { get; set; } = DateTimeOffset.UtcNow;
    public string? Category { get; set; }
    public Sentiment? Sentiment { get; set; }
    public double? SentimentScore { get; set; }
}

public class KnowledgeArticle
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string Keywords { get; set; } = string.Empty;
}
