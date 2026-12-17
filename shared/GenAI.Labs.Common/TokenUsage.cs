using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace GenAI.Labs.Common;

public sealed record TokenUsageSnapshot(string Scope, int Calls, long InputTokens, long OutputTokens)
{
    public long TotalTokens => InputTokens + OutputTokens;
}

/// <summary>Thread-safe running totals of model calls and tokens, grouped by scope (agent, feature, tenant...).</summary>
public sealed class TokenUsageLedger
{
    private readonly ConcurrentDictionary<string, Counter> _counters = new(StringComparer.OrdinalIgnoreCase);

    public void Record(string scope, long? inputTokens, long? outputTokens)
    {
        var counter = _counters.GetOrAdd(scope, _ => new Counter());
        Interlocked.Increment(ref counter.Calls);
        Interlocked.Add(ref counter.InputTokens, inputTokens ?? 0);
        Interlocked.Add(ref counter.OutputTokens, outputTokens ?? 0);
    }

    public void Record(string scope, UsageDetails? usage) =>
        Record(scope, usage?.InputTokenCount, usage?.OutputTokenCount);

    public TokenUsageSnapshot Get(string scope) =>
        _counters.TryGetValue(scope, out var counter)
            ? new TokenUsageSnapshot(
                scope,
                Volatile.Read(ref counter.Calls),
                Interlocked.Read(ref counter.InputTokens),
                Interlocked.Read(ref counter.OutputTokens))
            : new TokenUsageSnapshot(scope, 0, 0, 0);

    public IReadOnlyList<TokenUsageSnapshot> Snapshot() =>
        _counters.Keys.Order(StringComparer.OrdinalIgnoreCase).Select(Get).ToList();

    public TokenUsageSnapshot Total()
    {
        var all = Snapshot();
        return new TokenUsageSnapshot("total", all.Sum(s => s.Calls), all.Sum(s => s.InputTokens), all.Sum(s => s.OutputTokens));
    }

    private sealed class Counter
    {
        public int Calls;
        public long InputTokens;
        public long OutputTokens;
    }
}

/// <summary>
/// Microsoft.Extensions.AI middleware that records token usage for every call passing through it.
/// Because it wraps <see cref="IChatClient"/>, it works for Semantic Kernel, Agent Framework and raw clients alike.
/// </summary>
public sealed class UsageTrackingChatClient(IChatClient innerClient, TokenUsageLedger ledger, string scope)
    : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        ledger.Record(scope, response.Usage);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            foreach (var content in update.Contents)
            {
                if (content is UsageContent usage)
                {
                    ledger.Record(scope, usage.Details);
                }
            }

            yield return update;
        }
    }
}

public static class UsageTrackingExtensions
{
    public static IChatClient WithUsageTracking(this IChatClient client, TokenUsageLedger ledger, string scope) =>
        new UsageTrackingChatClient(client, ledger, scope);
}
