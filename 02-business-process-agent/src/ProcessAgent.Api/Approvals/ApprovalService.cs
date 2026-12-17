using Microsoft.SemanticKernel;
using ProcessAgent.Api.Agent;

namespace ProcessAgent.Api.Approvals;

/// <summary>Applies a supervisor's decision and, on approval, executes the parked tool call.</summary>
public sealed class ApprovalService(Kernel kernel, ApprovalStore store, ConversationStore conversations, ILogger<ApprovalService> logger)
{
    public async Task<ApprovalRequest> ApproveAsync(string id, string approver, string? comment, CancellationToken cancellationToken)
    {
        var request = store.Grant(id, approver, comment);
        kernel.Data[ApprovalFilter.SessionIdKey] = request.SessionId;

        try
        {
            var arguments = new KernelArguments();
            foreach (var (name, value) in request.Arguments)
            {
                arguments[name] = value;
            }

            var result = await kernel.InvokeAsync(request.PluginName, request.FunctionName, arguments, cancellationToken);
            await conversations.AppendNoteAsync(
                request.SessionId,
                $"Update: approval {request.Id} was granted by {approver}. {request.Action} has been executed. Result: {result}",
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Approved action {ApprovalId} failed", request.Id);
            store.MarkFailed(request.Id, ex.Message);
            await conversations.AppendNoteAsync(
                request.SessionId,
                $"Update: approval {request.Id} was granted but {request.Action} failed: {ex.Message}",
                cancellationToken);
        }

        return store.Get(id)!;
    }

    public async Task<ApprovalRequest> RejectAsync(string id, string approver, string? comment, CancellationToken cancellationToken)
    {
        var request = store.Reject(id, approver, comment);
        await conversations.AppendNoteAsync(
            request.SessionId,
            $"Update: approval {request.Id} for {request.Action} was rejected by {approver}. Comment: {comment ?? "none"}. Explain this to the user and offer alternatives.",
            cancellationToken);
        return request;
    }
}
