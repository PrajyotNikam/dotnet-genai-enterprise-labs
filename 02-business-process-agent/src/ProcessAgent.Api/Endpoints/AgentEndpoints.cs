using Microsoft.AspNetCore.Http.HttpResults;
using ProcessAgent.Api.Agent;
using ProcessAgent.Api.Approvals;
using ProcessAgent.Api.Auditing;

namespace ProcessAgent.Api.Endpoints;

public sealed record ChatRequest(string? SessionId, string Message);

public sealed record DecisionRequest(string Approver, string? Comment);

public static class AgentEndpoints
{
    public static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/agent/chat", async Task<IResult> (ChatRequest request, BusinessProcessAgent agent, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 4000)
                {
                    return TypedResults.BadRequest(new { error = "Message is required (max 4000 characters)." });
                }

                var sessionId = string.IsNullOrWhiteSpace(request.SessionId) ? Guid.NewGuid().ToString("N") : request.SessionId;
                return TypedResults.Ok(await agent.HandleAsync(sessionId, request.Message, ct));
            })
            .WithTags("Agent")
            .WithSummary("Send a natural-language business request to the agent");

        app.MapGet("/api/sessions/{sessionId}/audit", (string sessionId, AuditLog audit) => TypedResults.Ok(audit.ForSession(sessionId)))
            .WithTags("Agent")
            .WithSummary("Tool-call audit trail for a session");

        var approvals = app.MapGroup("/api/approvals").WithTags("Approvals");

        approvals.MapGet("", (ApprovalStatus? status, ApprovalStore store) => TypedResults.Ok(store.List(status)))
            .WithSummary("List approval requests (filter with ?status=Pending)");

        approvals.MapGet("/{id}", Results<Ok<ApprovalRequest>, NotFound> (string id, ApprovalStore store) =>
            store.Get(id) is { } request ? TypedResults.Ok(request) : TypedResults.NotFound());

        approvals.MapPost("/{id}/approve", (string id, DecisionRequest decision, ApprovalService service, CancellationToken ct) =>
                DecideAsync(() => service.ApproveAsync(id, decision.Approver, decision.Comment, ct), decision))
            .WithSummary("Approve and execute the parked action");

        approvals.MapPost("/{id}/reject", (string id, DecisionRequest decision, ApprovalService service, CancellationToken ct) =>
                DecideAsync(() => service.RejectAsync(id, decision.Approver, decision.Comment, ct), decision))
            .WithSummary("Reject the parked action");

        return app;
    }

    private static async Task<IResult> DecideAsync(Func<Task<ApprovalRequest>> decide, DecisionRequest decision)
    {
        if (string.IsNullOrWhiteSpace(decision.Approver))
        {
            return TypedResults.BadRequest(new { error = "Approver is required." });
        }

        try
        {
            return TypedResults.Ok(await decide());
        }
        catch (KeyNotFoundException ex)
        {
            return TypedResults.NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Conflict(new { error = ex.Message });
        }
    }
}
