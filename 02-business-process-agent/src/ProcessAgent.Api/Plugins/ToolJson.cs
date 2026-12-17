using System.Text.Json;
using ProcessAgent.Api.Erp;

namespace ProcessAgent.Api.Plugins;

internal static class ToolJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static string FromCommand(string action, ErpCommandResult result) =>
        result.Succeeded
            ? $"SUCCESS: {action} completed. ERP response: {result.Body}"
            : $"FAILED: {action} was rejected by the ERP (HTTP {result.StatusCode}). Details: {result.Body}";
}
