using System.ComponentModel;
using Microsoft.SemanticKernel;
using ProcessAgent.Api.Erp;

namespace ProcessAgent.Api.Plugins;

/// <summary>
/// Order tools. Read operations run immediately; state-changing operations are intercepted by
/// <see cref="Approvals.ApprovalFilter"/> and may require a human decision before they execute.
/// </summary>
public sealed class OrderPlugin(ErpApiClient erp)
{
    [KernelFunction, Description("Gets an order with its lines, status, total, refunded amount, shipping address and history.")]
    public async Task<string> GetOrder(
        [Description("Order id, for example SO-50001")] string orderId,
        CancellationToken cancellationToken = default)
    {
        var order = await erp.GetOrderAsync(orderId, cancellationToken);
        return order is null ? $"No order exists with id '{orderId}'." : ToolJson.Serialize(order);
    }

    [KernelFunction, Description("Lists a customer's orders, newest first.")]
    public async Task<string> ListCustomerOrders(
        [Description("Customer id, for example CUST-1001")] string customerId,
        CancellationToken cancellationToken = default)
    {
        var orders = await erp.GetOrdersForCustomerAsync(customerId, cancellationToken);
        return orders.Count == 0
            ? $"Customer '{customerId}' has no orders."
            : ToolJson.Serialize(orders.Select(o => new { o.Id, o.Status, o.PlacedAt, o.Total, o.RefundedAmount }));
    }

    [KernelFunction, Description("Issues a refund on an order. Refunds above the auto-approval limit are sent to a supervisor for approval.")]
    public async Task<string> IssueRefund(
        [Description("Order id")] string orderId,
        [Description("Refund amount in the order currency, for example 49.99")] decimal amount,
        [Description("Business reason for the refund")] string reason,
        CancellationToken cancellationToken = default)
    {
        var result = await erp.IssueRefundAsync(orderId, amount, reason, cancellationToken);
        return ToolJson.FromCommand($"Refund of {amount:0.00} on {orderId}", result);
    }

    [KernelFunction, Description("Cancels an order that has not shipped yet. Always requires human approval.")]
    public async Task<string> CancelOrder(
        [Description("Order id")] string orderId,
        [Description("Reason given by the customer")] string reason,
        CancellationToken cancellationToken = default)
    {
        var result = await erp.CancelOrderAsync(orderId, reason, cancellationToken);
        return ToolJson.FromCommand($"Cancellation of {orderId}", result);
    }

    [KernelFunction, Description("Changes the shipping address of an order that has not shipped yet. Always requires human approval.")]
    public async Task<string> UpdateShippingAddress(
        [Description("Order id")] string orderId,
        [Description("Street address")] string line1,
        [Description("City")] string city,
        [Description("State or province code")] string state,
        [Description("Postal code")] string postalCode,
        [Description("Two-letter country code")] string country,
        CancellationToken cancellationToken = default)
    {
        var result = await erp.UpdateShippingAddressAsync(orderId, new AddressDto(line1, city, state, postalCode, country), cancellationToken);
        return ToolJson.FromCommand($"Address change on {orderId}", result);
    }
}
