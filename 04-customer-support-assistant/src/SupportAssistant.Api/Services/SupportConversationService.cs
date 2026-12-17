using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SupportAssistant.Api.Ai;
using SupportAssistant.Api.Data;
using SupportAssistant.Api.Escalation;
using SupportAssistant.Api.Hubs;

namespace SupportAssistant.Api.Services;

public sealed class ConversationNotFoundException(Guid id) : Exception($"Conversation {id} was not found.");

/// <summary>
/// Orchestrates a customer turn: persist → analyse (category, sentiment, intent) → apply escalation
/// policy → either hand over to a human or let the virtual agent reply → push updates over SignalR.
/// </summary>
public sealed class SupportConversationService(
    SupportDbContext db,
    ConversationAnalyzer analyzer,
    SupportResponder responder,
    EscalationPolicy escalationPolicy,
    SupportNotifier notifier,
    ILogger<SupportConversationService> logger)
{
    internal const string BotName = "Ava (virtual assistant)";

    public async Task<ConversationDetailsDto> StartAsync(string customerName, string customerEmail, CancellationToken ct)
    {
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(),
            CustomerName = customerName.Trim(),
            CustomerEmail = customerEmail.Trim(),
        };
        db.Conversations.Add(conversation);

        var greeting = AddMessage(conversation, MessageSender.Bot, BotName,
            $"Hi {conversation.CustomerName}, I'm Ava, the virtual assistant. How can I help you today?");
        await db.SaveChangesAsync(ct);

        await notifier.ConversationUpdatedAsync(conversation);
        return new ConversationDetailsDto(ConversationSummaryDto.From(conversation), [MessageDto.From(greeting)]);
    }

    public async Task<ConversationDetailsDto> GetAsync(Guid conversationId, CancellationToken ct)
    {
        var conversation = await LoadAsync(conversationId, ct);
        return new ConversationDetailsDto(
            ConversationSummaryDto.From(conversation),
            conversation.Messages.OrderBy(m => m.SentAt).Select(MessageDto.From).ToList());
    }

    public async Task HandleCustomerMessageAsync(Guid conversationId, string text, CancellationToken ct)
    {
        var conversation = await LoadAsync(conversationId, ct);
        if (conversation.Status == ConversationStatus.Resolved)
        {
            conversation.Status = ConversationStatus.Active; // customer re-opened the conversation
        }

        var customerMessage = AddMessage(conversation, MessageSender.Customer, conversation.CustomerName, text.Trim());
        conversation.CustomerTurns++;
        await db.SaveChangesAsync(ct);
        await notifier.MessageAddedAsync(customerMessage);

        if (conversation.Status == ConversationStatus.Escalated)
        {
            // A human owns this conversation now; just refresh the dashboard.
            await notifier.ConversationUpdatedAsync(conversation);
            return;
        }

        var analysis = await analyzer.AnalyzeAsync(conversation.Messages, ct);
        ApplyAnalysis(conversation, customerMessage, analysis);

        var decision = escalationPolicy.Evaluate(analysis, conversation.ConsecutiveNegativeTurns, conversation.CustomerTurns);
        Message reply;
        if (decision.ShouldEscalate)
        {
            conversation.Status = ConversationStatus.Escalated;
            conversation.Priority = decision.Priority;
            conversation.EscalationReason = decision.Reason;
            reply = AddMessage(conversation, MessageSender.Bot, BotName,
                "I'm sorry for the trouble. I'm connecting you with a member of our support team now. They can see our conversation, so you won't need to repeat yourself.");
            logger.LogInformation("Conversation {Id} escalated ({Priority}): {Reason}", conversation.Id, decision.Priority, decision.Reason);
        }
        else
        {
            var generated = await responder.GenerateReplyAsync(conversation, analysis, ct);
            reply = AddMessage(conversation, MessageSender.Bot, BotName, generated);
            if (analysis.IssueResolved)
            {
                conversation.Status = ConversationStatus.Resolved;
            }
        }

        conversation.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        await notifier.MessageAddedAsync(reply);
        await notifier.ConversationUpdatedAsync(conversation);
        if (decision.ShouldEscalate)
        {
            await notifier.EscalatedAsync(conversation);
        }
    }

    public async Task HandleAgentMessageAsync(Guid conversationId, string agentName, string text, CancellationToken ct)
    {
        var conversation = await LoadAsync(conversationId, ct);
        conversation.AssignedAgent = agentName.Trim();
        conversation.Status = ConversationStatus.Escalated; // human takes over; the bot stops replying
        var message = AddMessage(conversation, MessageSender.Agent, conversation.AssignedAgent, text.Trim());
        conversation.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        await notifier.MessageAddedAsync(message);
        await notifier.ConversationUpdatedAsync(conversation);
    }

    public async Task ResolveAsync(Guid conversationId, string agentName, CancellationToken ct)
    {
        var conversation = await LoadAsync(conversationId, ct);
        conversation.Status = ConversationStatus.Resolved;
        conversation.AssignedAgent ??= agentName;
        var message = AddMessage(conversation, MessageSender.System, "System", $"Conversation marked as resolved by {agentName}.");
        conversation.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        await notifier.MessageAddedAsync(message);
        await notifier.ConversationUpdatedAsync(conversation);
    }

    internal static void ApplyAnalysis(Conversation conversation, Message customerMessage, ConversationAnalysis analysis)
    {
        customerMessage.Category = analysis.Category;
        customerMessage.Sentiment = analysis.Sentiment;
        customerMessage.SentimentScore = analysis.SentimentScore;

        conversation.Category = analysis.Category;
        conversation.LatestSentiment = analysis.Sentiment;
        conversation.LatestSentimentScore = analysis.SentimentScore;
        conversation.ConsecutiveNegativeTurns = EscalationPolicy.NextNegativeStreak(conversation.ConsecutiveNegativeTurns, analysis);
        conversation.Summary = analysis.Summary;
        conversation.SuggestedRepliesJson = JsonSerializer.Serialize(analysis.SuggestedReplies);
    }

    private Message AddMessage(Conversation conversation, MessageSender sender, string senderName, string text)
    {
        var message = new Message
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            Sender = sender,
            SenderName = senderName,
            Text = text,
            SentAt = DateTimeOffset.UtcNow,
        };

        // Add explicitly so EF Core treats it as new (the key is client-generated).
        db.Messages.Add(message);
        if (!conversation.Messages.Contains(message))
        {
            conversation.Messages.Add(message);
        }

        return message;
    }

    private async Task<Conversation> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Conversations.Include(c => c.Messages).FirstOrDefaultAsync(c => c.Id == id, ct)
        ?? throw new ConversationNotFoundException(id);
}
