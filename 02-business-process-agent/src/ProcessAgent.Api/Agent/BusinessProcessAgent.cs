using GenAI.Labs.Common;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.AzureOpenAI;
using ProcessAgent.Api.Approvals;
using ProcessAgent.Api.Auditing;

namespace ProcessAgent.Api.Agent;

public sealed record AgentReply(
    string SessionId,
    string Reply,
    IReadOnlyList<ToolCallRecord> ToolCalls,
    IReadOnlyList<ApprovalRequest> PendingApprovals,
    long InputTokens,
    long OutputTokens);

/// <summary>
/// Turns a natural-language business request into tool calls (function calling), lets the model
/// chain them as needed, and returns a business-ready answer. Guardrails live in kernel filters.
/// </summary>
public sealed class BusinessProcessAgent(
    Kernel kernel,
    ConversationStore conversations,
    ApprovalStore approvals,
    AuditLog auditLog,
    ILogger<BusinessProcessAgent> logger)
{
    internal const string SystemPrompt = """
        You are an operations agent for an online electronics retailer. You help staff resolve customer
        requests by calling the available tools for customers, orders, refunds, cancellations, address
        changes and e-mail.

        Rules:
        - Always look data up with tools. Never invent customer, order or refund details.
        - Identify the customer (by id or email) and the order before any state-changing action.
        - Check order status and refundable balance before proposing a refund, cancellation or address change.
        - If a tool result starts with PENDING_HUMAN_APPROVAL, the action did NOT happen. Say it is awaiting
          supervisor approval and quote the approval id. Never claim it is done.
        - If a tool result starts with FAILED, explain the business reason and suggest the next best option.
        - Finish with a short business response: what you found, what you did, what is pending, next steps.
        """;

    public async Task<AgentReply> HandleAsync(string sessionId, string message, CancellationToken cancellationToken)
    {
        var conversation = conversations.GetOrCreate(sessionId);
        await conversation.Gate.WaitAsync(cancellationToken);
        try
        {
            var toolCallsBefore = auditLog.ForSession(sessionId).Count;
            conversation.History.AddUserMessage(message);

            kernel.Data[ApprovalFilter.SessionIdKey] = sessionId;
            var settings = new AzureOpenAIPromptExecutionSettings
            {
                FunctionChoiceBehavior = FunctionChoiceBehavior.Auto(),
                Temperature = 0.1,
            };

            var chat = kernel.GetRequiredService<IChatCompletionService>();
            var reply = await chat.GetChatMessageContentAsync(conversation.History, settings, kernel, cancellationToken);
            conversation.History.Add(reply);

            var toolCalls = auditLog.ForSession(sessionId).Skip(toolCallsBefore).ToList();
            var (inputTokens, outputTokens) = SemanticKernelUsage.Read(reply.Metadata);
            logger.LogInformation(
                "Session {SessionId}: {ToolCalls} tool calls, {Pending} pending approvals",
                sessionId, toolCalls.Count, toolCalls.Count(t => t.Outcome == ToolCallOutcome.PendingApproval));

            return new AgentReply(
                sessionId,
                reply.Content ?? string.Empty,
                toolCalls,
                approvals.List(ApprovalStatus.Pending, sessionId),
                inputTokens,
                outputTokens);
        }
        finally
        {
            conversation.Gate.Release();
        }
    }
}
