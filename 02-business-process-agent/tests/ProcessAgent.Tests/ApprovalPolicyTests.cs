using Microsoft.Extensions.Options;
using ProcessAgent.Api.Approvals;

namespace ProcessAgent.Tests;

public class ApprovalPolicyTests
{
    private static ApprovalPolicy Policy(decimal limit = 50m) =>
        new(Options.Create(new ApprovalOptions { RefundAutoApproveLimit = limit }));

    private static Dictionary<string, string?> Args(params (string Key, string? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Read_only_tools_never_need_approval()
    {
        var decision = Policy().Evaluate("Orders", "GetOrder", Args(("orderId", "SO-1")));

        Assert.False(decision.RequiresApproval);
    }

    [Theory]
    [InlineData("10")]
    [InlineData("50")]
    [InlineData("49.99")]
    public void Refunds_up_to_the_limit_are_auto_approved(string amount)
    {
        var decision = Policy().Evaluate("Orders", "IssueRefund", Args(("orderId", "SO-1"), ("amount", amount)));

        Assert.False(decision.RequiresApproval);
    }

    [Theory]
    [InlineData("50.01")]
    [InlineData("1149")]
    public void Refunds_above_the_limit_require_approval(string amount)
    {
        var decision = Policy().Evaluate("Orders", "IssueRefund", Args(("orderId", "SO-1"), ("amount", amount)));

        Assert.True(decision.RequiresApproval);
        Assert.Contains("exceeds the auto-approval limit", decision.Reason);
    }

    [Fact]
    public void Refund_with_unparseable_amount_requires_approval()
    {
        var decision = Policy().Evaluate("Orders", "IssueRefund", Args(("amount", "a lot")));

        Assert.True(decision.RequiresApproval);
    }

    [Theory]
    [InlineData("Orders", "CancelOrder")]
    [InlineData("orders", "updateshippingaddress")]
    [InlineData("Communications", "SendCustomerEmail")]
    public void Sensitive_actions_always_require_approval(string plugin, string function)
    {
        Assert.True(Policy().Evaluate(plugin, function, Args()).RequiresApproval);
    }

    [Fact]
    public void Configured_list_replaces_the_defaults()
    {
        var policy = new ApprovalPolicy(Options.Create(new ApprovalOptions { AlwaysRequireApproval = ["Customers.GetCustomer"] }));

        Assert.True(policy.Evaluate("Customers", "GetCustomer", Args()).RequiresApproval);
        Assert.False(policy.Evaluate("Orders", "CancelOrder", Args()).RequiresApproval);
    }
}
