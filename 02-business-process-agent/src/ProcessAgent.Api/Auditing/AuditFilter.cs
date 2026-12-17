using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.SemanticKernel;
using ProcessAgent.Api.Approvals;

namespace ProcessAgent.Api.Auditing;

public enum ToolCallOutcome
{
    Executed,
    PendingApproval,
    Failed,
}

public sealed record ToolCallRecord(
    string SessionId,
    string Tool,
    IReadOnlyDictionary<string, string?> Arguments,
    ToolCallOutcome Outcome,
    string ResultPreview,
    double DurationMs,
    DateTimeOffset Timestamp);

/// <summary>Append-only audit trail of every tool the agent invoked.</summary>
public sealed class AuditLog
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<ToolCallRecord>> _bySession = new();

    public void Add(ToolCallRecord record) =>
        _bySession.GetOrAdd(record.SessionId, _ => new ConcurrentQueue<ToolCallRecord>()).Enqueue(record);

    public IReadOnlyList<ToolCallRecord> ForSession(string sessionId) =>
        _bySession.TryGetValue(sessionId, out var queue) ? queue.ToList() : [];
}

/// <summary>Outermost filter: times and records every tool call, including blocked ones.</summary>
public sealed class AuditFilter(AuditLog auditLog) : IFunctionInvocationFilter
{
    private const int PreviewLength = 300;

    public async Task OnFunctionInvocationAsync(FunctionInvocationContext context, Func<FunctionInvocationContext, Task> next)
    {
        var sessionId = context.Kernel.Data.TryGetValue(ApprovalFilter.SessionIdKey, out var value) ? value?.ToString() ?? "unknown" : "unknown";
        var tool = $"{context.Function.PluginName}.{context.Function.Name}";
        var arguments = ApprovalFingerprint.Normalize(context.Arguments);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await next(context);
            var result = context.Result.ToString() ?? string.Empty;
            var outcome = result.StartsWith(ApprovalFilter.PendingMarker, StringComparison.Ordinal)
                ? ToolCallOutcome.PendingApproval
                : ToolCallOutcome.Executed;
            auditLog.Add(new ToolCallRecord(sessionId, tool, arguments, outcome, Preview(result), stopwatch.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));
        }
        catch (Exception ex)
        {
            auditLog.Add(new ToolCallRecord(sessionId, tool, arguments, ToolCallOutcome.Failed, Preview(ex.Message), stopwatch.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));
            throw;
        }
    }

    private static string Preview(string text) => text.Length <= PreviewLength ? text : text[..PreviewLength] + "…";
}
