using System.Globalization;
using Microsoft.Extensions.Options;

namespace ProcessAgent.Api.Approvals;

public sealed class ApprovalOptions
{
    public const string SectionName = "Approval";

    internal static readonly string[] DefaultSensitiveActions =
    [
        "Orders.CancelOrder",
        "Orders.UpdateShippingAddress",
        "Communications.SendCustomerEmail",
    ];

    /// <summary>Refunds up to this amount execute automatically; larger refunds need a human.</summary>
    public decimal RefundAutoApproveLimit { get; set; } = 50m;

    /// <summary>Tools (Plugin.Function) that always require approval. Empty = use the defaults.</summary>
    public string[] AlwaysRequireApproval { get; set; } = [];

    public IReadOnlyCollection<string> SensitiveActions =>
        AlwaysRequireApproval.Length > 0 ? AlwaysRequireApproval : DefaultSensitiveActions;
}

public sealed record ApprovalDecision(bool RequiresApproval, string Reason)
{
    public static ApprovalDecision NotRequired { get; } = new(false, string.Empty);
}

/// <summary>Business rules that decide which tool calls a human must approve before execution.</summary>
public sealed class ApprovalPolicy(IOptions<ApprovalOptions> options)
{
    public ApprovalDecision Evaluate(string pluginName, string functionName, IReadOnlyDictionary<string, string?> arguments)
    {
        var settings = options.Value;
        var action = $"{pluginName}.{functionName}";

        if (settings.SensitiveActions.Contains(action, StringComparer.OrdinalIgnoreCase))
        {
            return new ApprovalDecision(true, $"{action} is a sensitive action that always requires human approval.");
        }

        if (action.Equals("Orders.IssueRefund", StringComparison.OrdinalIgnoreCase))
        {
            if (!arguments.TryGetValue("amount", out var raw) ||
                !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            {
                return new ApprovalDecision(true, "The refund amount could not be verified, so a human must approve it.");
            }

            if (amount > settings.RefundAutoApproveLimit)
            {
                return new ApprovalDecision(
                    true,
                    $"Refund of {amount.ToString("0.00", CultureInfo.InvariantCulture)} exceeds the auto-approval limit of {settings.RefundAutoApproveLimit.ToString("0.00", CultureInfo.InvariantCulture)}.");
            }
        }

        return ApprovalDecision.NotRequired;
    }
}
