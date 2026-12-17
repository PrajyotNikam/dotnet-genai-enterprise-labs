using ProcessAgent.MockErp;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<ErpDataStore>();
builder.Services.AddOpenApi();

var app = builder.Build();
app.MapOpenApi();

app.MapGet("/customers/{id}", (string id, ErpDataStore erp) =>
    erp.FindCustomer(id) is { } customer ? Results.Ok(customer) : Results.NotFound());

app.MapGet("/customers", (string? email, ErpDataStore erp) =>
    string.IsNullOrWhiteSpace(email)
        ? Results.Ok(erp.Customers())
        : erp.FindCustomerByEmail(email) is { } customer ? Results.Ok(customer) : Results.NotFound());

app.MapGet("/customers/{id}/orders", (string id, ErpDataStore erp) => Results.Ok(erp.OrdersForCustomer(id)));

app.MapGet("/orders/{id}", (string id, ErpDataStore erp) =>
    erp.FindOrder(id) is { } order ? Results.Ok(order) : Results.NotFound());

app.MapPost("/orders/{id}/refunds", (string id, RefundRequest request, ErpDataStore erp) => erp.IssueRefund(id, request));

app.MapPost("/orders/{id}/cancellation", (string id, CancelRequest request, ErpDataStore erp) => erp.CancelOrder(id, request));

app.MapPut("/orders/{id}/shipping-address", (string id, Address address, ErpDataStore erp) => erp.UpdateShippingAddress(id, address));

app.MapPost("/emails", (EmailRequest request, ErpDataStore erp) => erp.QueueEmail(request));

app.MapGet("/emails", (ErpDataStore erp) => Results.Ok(erp.Outbox()));

app.Run();
