using System.ComponentModel;
using Microsoft.SemanticKernel;
using ProcessAgent.Api.Erp;

namespace ProcessAgent.Api.Plugins;

/// <summary>Read-only customer lookups exposed to the model as tools.</summary>
public sealed class CustomerPlugin(ErpApiClient erp)
{
    [KernelFunction, Description("Gets a customer's profile (name, email, tier, lifetime value) by customer id, for example CUST-1001.")]
    public async Task<string> GetCustomer(
        [Description("Customer id, for example CUST-1001")] string customerId,
        CancellationToken cancellationToken = default)
    {
        var customer = await erp.GetCustomerAsync(customerId, cancellationToken);
        return customer is null ? $"No customer exists with id '{customerId}'." : ToolJson.Serialize(customer);
    }

    [KernelFunction, Description("Finds a customer by email address. Use this to identify the customer before any account action.")]
    public async Task<string> FindCustomerByEmail(
        [Description("Customer email address")] string email,
        CancellationToken cancellationToken = default)
    {
        var customer = await erp.FindCustomerByEmailAsync(email, cancellationToken);
        return customer is null ? $"No customer is registered with email '{email}'." : ToolJson.Serialize(customer);
    }
}
