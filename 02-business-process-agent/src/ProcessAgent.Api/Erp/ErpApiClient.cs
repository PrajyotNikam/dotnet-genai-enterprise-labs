using System.Net;
using System.Text.Json;

namespace ProcessAgent.Api.Erp;

public sealed record AddressDto(string Line1, string City, string State, string PostalCode, string Country);

public sealed record CustomerDto(string Id, string Name, string Email, string Tier, DateOnly CustomerSince, decimal LifetimeValue);

public sealed record OrderLineDto(string Sku, string Description, int Quantity, decimal UnitPrice);

public sealed record OrderDto(
    string Id,
    string CustomerId,
    string Status,
    DateTimeOffset PlacedAt,
    IReadOnlyList<OrderLineDto> Lines,
    decimal Total,
    decimal RefundedAmount,
    AddressDto ShippingAddress,
    IReadOnlyList<string> History);

/// <summary>Outcome of a state-changing ERP call, passed back to the model verbatim.</summary>
public sealed record ErpCommandResult(bool Succeeded, int StatusCode, string Body);

/// <summary>Typed REST client for the ERP/CRM system. Resilience (retries, circuit breaker, timeouts) is added in DI.</summary>
public sealed class ErpApiClient(IHttpClientFactory httpClientFactory)
{
    public const string HttpClientName = "erp";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<CustomerDto?> GetCustomerAsync(string customerId, CancellationToken ct) =>
        GetOrDefaultAsync<CustomerDto>($"customers/{Uri.EscapeDataString(customerId)}", ct);

    public Task<CustomerDto?> FindCustomerByEmailAsync(string email, CancellationToken ct) =>
        GetOrDefaultAsync<CustomerDto>($"customers?email={Uri.EscapeDataString(email)}", ct);

    public async Task<IReadOnlyList<OrderDto>> GetOrdersForCustomerAsync(string customerId, CancellationToken ct) =>
        await GetOrDefaultAsync<List<OrderDto>>($"customers/{Uri.EscapeDataString(customerId)}/orders", ct) ?? [];

    public Task<OrderDto?> GetOrderAsync(string orderId, CancellationToken ct) =>
        GetOrDefaultAsync<OrderDto>($"orders/{Uri.EscapeDataString(orderId)}", ct);

    public Task<ErpCommandResult> IssueRefundAsync(string orderId, decimal amount, string reason, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, $"orders/{Uri.EscapeDataString(orderId)}/refunds", new { amount, reason }, ct);

    public Task<ErpCommandResult> CancelOrderAsync(string orderId, string reason, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, $"orders/{Uri.EscapeDataString(orderId)}/cancellation", new { reason }, ct);

    public Task<ErpCommandResult> UpdateShippingAddressAsync(string orderId, AddressDto address, CancellationToken ct) =>
        SendAsync(HttpMethod.Put, $"orders/{Uri.EscapeDataString(orderId)}/shipping-address", address, ct);

    public Task<ErpCommandResult> SendEmailAsync(string to, string subject, string body, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, "emails", new { to, subject, body }, ct);

    private async Task<T?> GetOrDefaultAsync<T>(string path, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.GetAsync(path, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct);
    }

    private async Task<ErpCommandResult> SendAsync<TBody>(HttpMethod method, string path, TBody body, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body, options: JsonOptions),
        };
        using var response = await client.SendAsync(request, ct);
        var content = await response.Content.ReadAsStringAsync(ct);
        return new ErpCommandResult(response.IsSuccessStatusCode, (int)response.StatusCode, content);
    }
}
