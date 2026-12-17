using System.ComponentModel;
using Microsoft.SemanticKernel;
using ProcessAgent.Api.Erp;

namespace ProcessAgent.Api.Plugins;

public sealed class CommunicationPlugin(ErpApiClient erp)
{
    [KernelFunction, Description("Sends an e-mail to a customer. Outbound customer communication always requires human approval.")]
    public async Task<string> SendCustomerEmail(
        [Description("Recipient e-mail address")] string to,
        [Description("Subject line")] string subject,
        [Description("Plain-text body, professional tone, signed 'Customer Operations'")] string body,
        CancellationToken cancellationToken = default)
    {
        var result = await erp.SendEmailAsync(to, subject, body, cancellationToken);
        return ToolJson.FromCommand($"E-mail to {to}", result);
    }
}
