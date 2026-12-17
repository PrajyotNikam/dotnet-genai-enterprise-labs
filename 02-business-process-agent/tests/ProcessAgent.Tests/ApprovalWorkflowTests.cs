using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using ProcessAgent.Api.Agent;
using ProcessAgent.Api.Approvals;
using ProcessAgent.Api.Auditing;

namespace ProcessAgent.Tests;

/// <summary>
/// Exercises the real Semantic Kernel filter pipeline without a model: invoking a kernel function
/// directly runs the same IFunctionInvocationFilter chain that automatic function calling uses.
/// </summary>
public class ApprovalWorkflowTests
{
    public sealed class FakeOrders
    {
        public int RefundsExecuted { get; private set; }

        public int CancellationsExecuted { get; private set; }

        [KernelFunction, Description("Refund")]
        public string IssueRefund(string orderId, decimal amount, string reason)
        {
            RefundsExecuted++;
            return $"refunded {amount} on {orderId}";
        }

        [KernelFunction, Description("Cancel")]
        public string CancelOrder(string orderId, string reason)
        {
            CancellationsExecuted++;
            return $"cancelled {orderId}";
        }
    }

    private sealed record Harness(Kernel Kernel, FakeOrders Orders, ApprovalStore Store, AuditLog Audit, ConversationStore Conversations);

    private static Harness CreateHarness()
    {
        var orders = new FakeOrders();
        var store = new ApprovalStore();
        var audit = new AuditLog();
        var policy = new ApprovalPolicy(Options.Create(new ApprovalOptions { RefundAutoApproveLimit = 50m }));

        var builder = Kernel.CreateBuilder();
        builder.Services.AddSingleton<IFunctionInvocationFilter>(new AuditFilter(audit));
        builder.Services.AddSingleton<IFunctionInvocationFilter>(new ApprovalFilter(policy, store, NullLogger<ApprovalFilter>.Instance));
        builder.Plugins.AddFromObject(orders, "Orders");

        var kernel = builder.Build();
        kernel.Data[ApprovalFilter.SessionIdKey] = "session-1";
        return new Harness(kernel, orders, store, audit, new ConversationStore());
    }

    private static KernelArguments Refund(string amount) => new()
    {
        ["orderId"] = "SO-50001",
        ["amount"] = amount,
        ["reason"] = "damaged",
    };

    [Fact]
    public async Task Small_refund_executes_immediately()
    {
        var h = CreateHarness();

        var result = await h.Kernel.InvokeAsync("Orders", "IssueRefund", Refund("20"));

        Assert.Equal(1, h.Orders.RefundsExecuted);
        Assert.StartsWith("refunded", result.ToString());
        Assert.Empty(h.Store.List(ApprovalStatus.Pending));
    }

    [Fact]
    public async Task Large_refund_is_parked_and_not_executed()
    {
        var h = CreateHarness();

        var result = await h.Kernel.InvokeAsync("Orders", "IssueRefund", Refund("500"));

        Assert.Equal(0, h.Orders.RefundsExecuted);
        Assert.StartsWith(ApprovalFilter.PendingMarker, result.ToString());
        var pending = Assert.Single(h.Store.List(ApprovalStatus.Pending));
        Assert.Equal("session-1", pending.SessionId);
        Assert.Equal("Orders.IssueRefund", pending.Action);

        var audit = Assert.Single(h.Audit.ForSession("session-1"));
        Assert.Equal(ToolCallOutcome.PendingApproval, audit.Outcome);
    }

    [Fact]
    public async Task Repeated_attempts_reuse_the_same_pending_request()
    {
        var h = CreateHarness();

        await h.Kernel.InvokeAsync("Orders", "IssueRefund", Refund("500"));
        await h.Kernel.InvokeAsync("Orders", "IssueRefund", Refund("500"));

        Assert.Single(h.Store.List(ApprovalStatus.Pending));
    }

    [Fact]
    public async Task Approval_executes_the_exact_parked_call_once()
    {
        var h = CreateHarness();
        await h.Kernel.InvokeAsync("Orders", "IssueRefund", Refund("500"));
        var pending = Assert.Single(h.Store.List(ApprovalStatus.Pending));
        var service = new ApprovalService(h.Kernel, h.Store, h.Conversations, NullLogger<ApprovalService>.Instance);

        var approved = await service.ApproveAsync(pending.Id, "supervisor@contoso.com", "verified", CancellationToken.None);

        Assert.Equal(ApprovalStatus.Executed, approved.Status);
        Assert.Equal(1, h.Orders.RefundsExecuted);
        Assert.Contains("refunded 500", approved.ExecutionResult);

        // The grant is single-use: the same call is parked again rather than silently executed.
        await h.Kernel.InvokeAsync("Orders", "IssueRefund", Refund("500"));
        Assert.Equal(1, h.Orders.RefundsExecuted);
    }

    [Fact]
    public async Task Approval_for_one_amount_does_not_release_a_different_amount()
    {
        var h = CreateHarness();
        await h.Kernel.InvokeAsync("Orders", "IssueRefund", Refund("500"));
        var pending = Assert.Single(h.Store.List(ApprovalStatus.Pending));
        h.Store.Grant(pending.Id, "supervisor", null);

        await h.Kernel.InvokeAsync("Orders", "IssueRefund", Refund("900"));

        Assert.Equal(0, h.Orders.RefundsExecuted);
    }

    [Fact]
    public async Task Rejection_leaves_the_action_unexecuted_and_notifies_the_session()
    {
        var h = CreateHarness();
        await h.Kernel.InvokeAsync("Orders", "CancelOrder", new KernelArguments { ["orderId"] = "SO-50002", ["reason"] = "changed mind" });
        var pending = Assert.Single(h.Store.List(ApprovalStatus.Pending));
        var service = new ApprovalService(h.Kernel, h.Store, h.Conversations, NullLogger<ApprovalService>.Instance);

        var rejected = await service.RejectAsync(pending.Id, "supervisor", "Order already picked", CancellationToken.None);

        Assert.Equal(ApprovalStatus.Rejected, rejected.Status);
        Assert.Equal(0, h.Orders.CancellationsExecuted);
        Assert.Contains(h.Conversations.GetOrCreate("session-1").History, m => (m.Content ?? string.Empty).Contains("rejected"));
    }

    [Fact]
    public void Deciding_twice_is_rejected()
    {
        var store = new ApprovalStore();
        var request = store.GetOrCreatePending("s", "Orders", "CancelOrder", new Dictionary<string, string?>(), "reason", "fp");
        store.Reject(request.Id, "a", null);

        Assert.Throws<InvalidOperationException>(() => store.Grant(request.Id, "b", null));
        Assert.Throws<KeyNotFoundException>(() => store.Grant("APR-9999", "b", null));
    }

    [Fact]
    public void Fingerprint_ignores_argument_order_and_case_but_not_values()
    {
        var a = ApprovalFingerprint.Create("Orders", "IssueRefund", new Dictionary<string, string?> { ["orderId"] = "SO-1", ["amount"] = "10" });
        var b = ApprovalFingerprint.Create("orders", "issuerefund", new Dictionary<string, string?> { ["Amount"] = "10", ["OrderId"] = "SO-1" });
        var c = ApprovalFingerprint.Create("Orders", "IssueRefund", new Dictionary<string, string?> { ["orderId"] = "SO-1", ["amount"] = "11" });

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }
}
