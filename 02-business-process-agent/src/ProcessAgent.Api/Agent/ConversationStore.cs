using System.Collections.Concurrent;
using Microsoft.SemanticKernel.ChatCompletion;

namespace ProcessAgent.Api.Agent;

public sealed class Conversation(string id, ChatHistory history)
{
    public string Id { get; } = id;

    public ChatHistory History { get; } = history;

    /// <summary>Serialises turns in a session; ChatHistory is not thread-safe.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);
}

/// <summary>Per-session chat history. Use Redis or Cosmos DB for multi-instance deployments.</summary>
public sealed class ConversationStore
{
    private readonly ConcurrentDictionary<string, Conversation> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public Conversation GetOrCreate(string sessionId) =>
        _sessions.GetOrAdd(sessionId, id => new Conversation(id, new ChatHistory(BusinessProcessAgent.SystemPrompt)));

    public bool Exists(string sessionId) => _sessions.ContainsKey(sessionId);

    /// <summary>Adds an out-of-band system note (for example an approval decision) to a session.</summary>
    public async Task AppendNoteAsync(string sessionId, string note, CancellationToken cancellationToken)
    {
        var conversation = GetOrCreate(sessionId);
        await conversation.Gate.WaitAsync(cancellationToken);
        try
        {
            conversation.History.AddSystemMessage(note);
        }
        finally
        {
            conversation.Gate.Release();
        }
    }
}
