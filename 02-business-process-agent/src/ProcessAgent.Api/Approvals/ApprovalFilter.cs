using Microsoft.SemanticKernel;

namespace ProcessAgent.Api.Approvals;

/// <summary>
/// Human-in-the-loop guardrail. Runs before every kernel function (including ones the model calls
/// automatically). Sensitive calls are parked as approval requests instead of executing; once a
/// human approves, the exact same call is released exactly once.
/// </summary>
public sealed class ApprovalFilter(ApprovalPolicy policy, ApprovalStore store, ILogger<ApprovalFilter> logger)
    : IFunctionInvocationFilter
{
    public const string SessionIdKey = "sessionId";
    public const string PendingMarker = "PENDING_HUMAN_APPROVAL";

    public async Task OnFunctionInvocationAsync(FunctionInvocationContext context, Func<FunctionInvocationContext, Task> next)
    {
        var pluginName = context.Function.PluginName ?? string.Empty;
        var functionName = context.Function.Name;
        var arguments = ApprovalFingerprint.Normalize(context.Arguments);

        var decision = policy.Evaluate(pluginName, functionName, arguments);
        if (!decision.RequiresApproval)
        {
            await next(context);
            return;
        }

        var fingerprint = ApprovalFingerprint.Create(pluginName, functionName, arguments);
        if (store.TryConsumeGrant(fingerprint, out var approvalId))
        {
            logger.LogInformation("Executing {Plugin}.{Function} under approval {ApprovalId}", pluginName, functionName, approvalId);
            try
            {
                await next(context);
                store.MarkExecuted(approvalId, context.Result.ToString());
            }
            catch (Exception ex)
            {
                store.MarkFailed(approvalId, ex.Message);
                throw;
            }

            return;
        }

        var sessionId = context.Kernel.Data.TryGetValue(SessionIdKey, out var value) && value is not null
            ? value.ToString() ?? "unknown"
            : "unknown";

        var request = store.GetOrCreatePending(sessionId, pluginName, functionName, arguments, decision.Reason, fingerprint);
        logger.LogWarning(
            "Blocked {Plugin}.{Function} pending human approval {ApprovalId}: {Reason}",
            pluginName, functionName, request.Id, decision.Reason);

        context.Result = new FunctionResult(
            context.Function,
            $"{PendingMarker}: {pluginName}.{functionName} was NOT executed. Approval request {request.Id} was sent to a supervisor. " +
            $"Reason: {decision.Reason} Tell the user the action is awaiting approval and share the id {request.Id}. Do not retry this action.");
    }
}
