using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.SemanticKernel;

namespace ProcessAgent.Api.Approvals;

public enum ApprovalStatus
{
    Pending,
    Approved,
    Rejected,
    Executed,
    Failed,
}

public sealed class ApprovalRequest
{
    public required string Id { get; init; }
    public required string SessionId { get; init; }
    public required string PluginName { get; init; }
    public required string FunctionName { get; init; }
    public required IReadOnlyDictionary<string, string?> Arguments { get; init; }
    public required string Reason { get; init; }
    public required string Fingerprint { get; init; }
    public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public string? DecidedBy { get; set; }
    public string? DecisionComment { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? ExecutionResult { get; set; }

    public string Action => $"{PluginName}.{FunctionName}";
}

/// <summary>
/// Identifies a specific tool call (function + exact arguments) so an approval can only ever
/// release the call that the human actually reviewed.
/// </summary>
public static class ApprovalFingerprint
{
    public static IReadOnlyDictionary<string, string?> Normalize(KernelArguments arguments) =>
        arguments
            .Where(pair => pair.Value is not CancellationToken)
            .ToDictionary(
                pair => pair.Key,
                pair => Convert.ToString(pair.Value, CultureInfo.InvariantCulture),
                StringComparer.OrdinalIgnoreCase);

    public static string Create(string pluginName, string functionName, IReadOnlyDictionary<string, string?> arguments)
    {
        var canonical = string.Join(
            "|",
            arguments
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => $"{pair.Key.ToLowerInvariant()}={pair.Value?.Trim()}"));

        var payload = $"{pluginName}.{functionName}({canonical})".ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

/// <summary>In-memory approval queue. Swap for a database or Durable Functions in production.</summary>
public sealed class ApprovalStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ApprovalRequest> _requests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _grantsByFingerprint = new(StringComparer.Ordinal);

    public ApprovalRequest GetOrCreatePending(
        string sessionId,
        string pluginName,
        string functionName,
        IReadOnlyDictionary<string, string?> arguments,
        string reason,
        string fingerprint)
    {
        lock (_gate)
        {
            var existing = _requests.Values.FirstOrDefault(r =>
                r.Status == ApprovalStatus.Pending && r.Fingerprint == fingerprint && r.SessionId == sessionId);
            if (existing is not null)
            {
                return existing;
            }

            var request = new ApprovalRequest
            {
                Id = $"APR-{_requests.Count + 1:0000}",
                SessionId = sessionId,
                PluginName = pluginName,
                FunctionName = functionName,
                Arguments = arguments,
                Reason = reason,
                Fingerprint = fingerprint,
            };
            _requests[request.Id] = request;
            return request;
        }
    }

    public ApprovalRequest? Get(string id)
    {
        lock (_gate)
        {
            return _requests.GetValueOrDefault(id);
        }
    }

    public IReadOnlyList<ApprovalRequest> List(ApprovalStatus? status = null, string? sessionId = null)
    {
        lock (_gate)
        {
            return _requests.Values
                .Where(r => status is null || r.Status == status)
                .Where(r => sessionId is null || r.SessionId == sessionId)
                .OrderBy(r => r.RequestedAt)
                .ToList();
        }
    }

    public ApprovalRequest Grant(string id, string approver, string? comment)
    {
        lock (_gate)
        {
            var request = RequirePending(id);
            request.Status = ApprovalStatus.Approved;
            request.DecidedBy = approver;
            request.DecisionComment = comment;
            request.DecidedAt = DateTimeOffset.UtcNow;
            _grantsByFingerprint[request.Fingerprint] = request.Id;
            return request;
        }
    }

    public ApprovalRequest Reject(string id, string approver, string? comment)
    {
        lock (_gate)
        {
            var request = RequirePending(id);
            request.Status = ApprovalStatus.Rejected;
            request.DecidedBy = approver;
            request.DecisionComment = comment;
            request.DecidedAt = DateTimeOffset.UtcNow;
            return request;
        }
    }

    /// <summary>Consumes a one-time grant for exactly this call, if a human approved it.</summary>
    public bool TryConsumeGrant(string fingerprint, out string approvalId)
    {
        lock (_gate)
        {
            if (_grantsByFingerprint.Remove(fingerprint, out var id))
            {
                approvalId = id;
                return true;
            }

            approvalId = string.Empty;
            return false;
        }
    }

    public void MarkExecuted(string id, string? result) => Complete(id, ApprovalStatus.Executed, result);

    public void MarkFailed(string id, string error) => Complete(id, ApprovalStatus.Failed, error);

    private void Complete(string id, ApprovalStatus status, string? result)
    {
        lock (_gate)
        {
            if (_requests.TryGetValue(id, out var request))
            {
                request.Status = status;
                request.ExecutionResult = result;
            }
        }
    }

    private ApprovalRequest RequirePending(string id)
    {
        if (!_requests.TryGetValue(id, out var request))
        {
            throw new KeyNotFoundException($"Approval request '{id}' does not exist.");
        }

        if (request.Status != ApprovalStatus.Pending)
        {
            throw new InvalidOperationException($"Approval request '{id}' is already {request.Status}.");
        }

        return request;
    }
}
