namespace ProcessAgent.MockErp;

public sealed record Address(string Line1, string City, string State, string PostalCode, string Country);

public sealed record Customer(string Id, string Name, string Email, string Tier, DateOnly CustomerSince, decimal LifetimeValue);

public sealed record OrderLine(string Sku, string Description, int Quantity, decimal UnitPrice);

public sealed record Order(
    string Id,
    string CustomerId,
    string Status,
    DateTimeOffset PlacedAt,
    IReadOnlyList<OrderLine> Lines,
    decimal Total,
    decimal RefundedAmount,
    Address ShippingAddress,
    IReadOnlyList<string> History);

public sealed record RefundRequest(decimal Amount, string Reason);

public sealed record CancelRequest(string Reason);

public sealed record EmailRequest(string To, string Subject, string Body);

public sealed record EmailMessage(string Id, string To, string Subject, string Body, DateTimeOffset QueuedAt);

/// <summary>In-memory ERP with realistic business rules (refund caps, cancellable statuses).</summary>
public sealed class ErpDataStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Customer> _customers;
    private readonly Dictionary<string, Order> _orders;
    private readonly List<EmailMessage> _outbox = [];

    public ErpDataStore()
    {
        var now = DateTimeOffset.UtcNow;
        var seattle = new Address("400 Pine St", "Seattle", "WA", "98101", "US");
        var austin = new Address("901 Congress Ave", "Austin", "TX", "78701", "US");
        var pune = new Address("Baner Road 12", "Pune", "MH", "411045", "IN");

        _customers = new[]
        {
            new Customer("CUST-1001", "Asha Kulkarni", "asha.kulkarni@example.com", "Gold", new DateOnly(2019, 4, 12), 18_450m),
            new Customer("CUST-1002", "Daniel Moore", "daniel.moore@example.com", "Standard", new DateOnly(2023, 1, 30), 1_290m),
            new Customer("CUST-1003", "Mei Chen", "mei.chen@example.com", "Platinum", new DateOnly(2016, 9, 2), 64_800m),
        }.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        _orders = new[]
        {
            NewOrder("SO-50001", "CUST-1001", "Delivered", now.AddDays(-20), pune, ("LAP-14", "14\" business laptop", 1, 1_149m), ("DOCK-USB", "USB-C dock", 1, 189m)),
            NewOrder("SO-50002", "CUST-1001", "Processing", now.AddDays(-1), pune, ("MON-27", "27\" 4K monitor", 2, 329m)),
            NewOrder("SO-50003", "CUST-1002", "Shipped", now.AddDays(-4), austin, ("HDP-NC", "Noise-cancelling headphones", 1, 249m)),
            NewOrder("SO-50004", "CUST-1002", "Delivered", now.AddDays(-45), austin, ("KB-MECH", "Mechanical keyboard", 1, 119m), ("MS-ERG", "Ergonomic mouse", 1, 39m)),
            NewOrder("SO-50005", "CUST-1003", "Pending", now.AddHours(-3), seattle, ("SRV-RACK", "Rack server", 1, 7_800m)),
            NewOrder("SO-50006", "CUST-1003", "Delivered", now.AddDays(-10), seattle, ("CBL-CAT6", "Cat6 cable 3m", 20, 6.5m)),
        }.ToDictionary(o => o.Id, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<Customer> Customers()
    {
        lock (_gate)
        {
            return _customers.Values.ToList();
        }
    }

    public Customer? FindCustomer(string id)
    {
        lock (_gate)
        {
            return _customers.GetValueOrDefault(id);
        }
    }

    public Customer? FindCustomerByEmail(string email)
    {
        lock (_gate)
        {
            return _customers.Values.FirstOrDefault(c => c.Email.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }

    public IReadOnlyList<Order> OrdersForCustomer(string customerId)
    {
        lock (_gate)
        {
            return _orders.Values
                .Where(o => o.CustomerId.Equals(customerId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(o => o.PlacedAt)
                .ToList();
        }
    }

    public Order? FindOrder(string id)
    {
        lock (_gate)
        {
            return _orders.GetValueOrDefault(id);
        }
    }

    public IResult IssueRefund(string orderId, RefundRequest request)
    {
        lock (_gate)
        {
            if (!_orders.TryGetValue(orderId, out var order))
            {
                return Results.NotFound(new { error = $"Order {orderId} not found." });
            }

            var refundable = order.Total - order.RefundedAmount;
            if (request.Amount <= 0 || request.Amount > refundable)
            {
                return Results.UnprocessableEntity(new { error = $"Refund must be between 0.01 and the refundable balance of {refundable:0.00}." });
            }

            var updated = order with
            {
                RefundedAmount = order.RefundedAmount + request.Amount,
                History = [.. order.History, $"{DateTimeOffset.UtcNow:u} Refund {request.Amount:0.00}: {request.Reason}"],
            };
            _orders[order.Id] = updated;
            return Results.Ok(new { refundId = $"RF-{Random.Shared.Next(100000, 999999)}", order = updated });
        }
    }

    public IResult CancelOrder(string orderId, CancelRequest request)
    {
        lock (_gate)
        {
            if (!_orders.TryGetValue(orderId, out var order))
            {
                return Results.NotFound(new { error = $"Order {orderId} not found." });
            }

            if (order.Status is not ("Pending" or "Processing"))
            {
                return Results.Conflict(new { error = $"Order {orderId} is {order.Status} and can no longer be cancelled. Offer a return instead." });
            }

            var updated = order with
            {
                Status = "Cancelled",
                History = [.. order.History, $"{DateTimeOffset.UtcNow:u} Cancelled: {request.Reason}"],
            };
            _orders[order.Id] = updated;
            return Results.Ok(updated);
        }
    }

    public IResult UpdateShippingAddress(string orderId, Address address)
    {
        lock (_gate)
        {
            if (!_orders.TryGetValue(orderId, out var order))
            {
                return Results.NotFound(new { error = $"Order {orderId} not found." });
            }

            if (order.Status is "Shipped" or "Delivered" or "Cancelled")
            {
                return Results.Conflict(new { error = $"Order {orderId} is {order.Status}; the address can no longer be changed." });
            }

            var updated = order with
            {
                ShippingAddress = address,
                History = [.. order.History, $"{DateTimeOffset.UtcNow:u} Shipping address changed to {address.City}, {address.Country}"],
            };
            _orders[order.Id] = updated;
            return Results.Ok(updated);
        }
    }

    public IResult QueueEmail(EmailRequest request)
    {
        lock (_gate)
        {
            var message = new EmailMessage($"EM-{_outbox.Count + 1:0000}", request.To, request.Subject, request.Body, DateTimeOffset.UtcNow);
            _outbox.Add(message);
            return Results.Accepted($"/emails/{message.Id}", message);
        }
    }

    public IReadOnlyList<EmailMessage> Outbox()
    {
        lock (_gate)
        {
            return _outbox.ToList();
        }
    }

    private static Order NewOrder(
        string id,
        string customerId,
        string status,
        DateTimeOffset placedAt,
        Address address,
        params (string Sku, string Description, int Quantity, decimal UnitPrice)[] lines)
    {
        var orderLines = lines.Select(l => new OrderLine(l.Sku, l.Description, l.Quantity, l.UnitPrice)).ToList();
        return new Order(
            id,
            customerId,
            status,
            placedAt,
            orderLines,
            orderLines.Sum(l => l.Quantity * l.UnitPrice),
            0m,
            address,
            [$"{placedAt:u} Order placed"]);
    }
}
