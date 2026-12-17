using Microsoft.AspNetCore.SignalR;
using SupportAssistant.Api.Data;
using SupportAssistant.Api.Services;

namespace SupportAssistant.Api.Hubs;

/// <summary>
/// Real-time channel for customers (one group per conversation) and human agents (the "agents" group).
/// </summary>
public sealed class SupportHub(SupportConversationService service) : Hub
{
    public const string AgentsGroup = "agents";
    private const int MaxMessageLength = 2000;

    public static string ConversationGroup(Guid conversationId) => $"conversation-{conversationId:N}";

    public async Task<ConversationDetailsDto> StartConversation(string customerName, string customerEmail)
    {
        if (string.IsNullOrWhiteSpace(customerName) || string.IsNullOrWhiteSpace(customerEmail) || !customerEmail.Contains('@'))
        {
            throw new HubException("Please provide your name and a valid e-mail address.");
        }

        var details = await service.StartAsync(customerName, customerEmail, Context.ConnectionAborted);
        await Groups.AddToGroupAsync(Context.ConnectionId, ConversationGroup(details.Conversation.Id));
        return details;
    }

    public async Task<ConversationDetailsDto> JoinConversation(Guid conversationId)
    {
        var details = await Run(() => service.GetAsync(conversationId, Context.ConnectionAborted));
        await Groups.AddToGroupAsync(Context.ConnectionId, ConversationGroup(conversationId));
        return details;
    }

    public Task SendCustomerMessage(Guid conversationId, string text) =>
        Run(() => service.HandleCustomerMessageAsync(conversationId, Validate(text), Context.ConnectionAborted));

    public Task JoinAgentDashboard() => Groups.AddToGroupAsync(Context.ConnectionId, AgentsGroup);

    public Task SendAgentMessage(Guid conversationId, string agentName, string text) =>
        Run(() => service.HandleAgentMessageAsync(conversationId, string.IsNullOrWhiteSpace(agentName) ? "Support agent" : agentName, Validate(text), Context.ConnectionAborted));

    public Task ResolveConversation(Guid conversationId, string agentName) =>
        Run(() => service.ResolveAsync(conversationId, string.IsNullOrWhiteSpace(agentName) ? "Support agent" : agentName, Context.ConnectionAborted));

    private static string Validate(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new HubException("Message cannot be empty.");
        }

        if (text.Length > MaxMessageLength)
        {
            throw new HubException($"Messages are limited to {MaxMessageLength} characters.");
        }

        return text;
    }

    private static async Task<T> Run<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (ConversationNotFoundException ex)
        {
            throw new HubException(ex.Message);
        }
    }

    private static async Task Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (ConversationNotFoundException ex)
        {
            throw new HubException(ex.Message);
        }
    }
}

/// <summary>Pushes server-side events to connected clients without depending on a hub instance.</summary>
public sealed class SupportNotifier(IHubContext<SupportHub> hub)
{
    public Task MessageAddedAsync(Message message)
    {
        var dto = MessageDto.From(message);
        return Task.WhenAll(
            hub.Clients.Group(SupportHub.ConversationGroup(message.ConversationId)).SendAsync("messageAdded", dto),
            hub.Clients.Group(SupportHub.AgentsGroup).SendAsync("messageAdded", dto));
    }

    public Task ConversationUpdatedAsync(Conversation conversation) =>
        hub.Clients.Group(SupportHub.AgentsGroup).SendAsync("conversationUpdated", ConversationSummaryDto.From(conversation));

    public Task EscalatedAsync(Conversation conversation) =>
        hub.Clients.Group(SupportHub.AgentsGroup).SendAsync("conversationEscalated", ConversationSummaryDto.From(conversation));
}
