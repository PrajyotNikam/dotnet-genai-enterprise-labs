// Intentionally flawed sample used to demo the AI code review assistant.
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Net.Http;
using System.Threading.Tasks;

namespace Contoso.Orders;

public class LegacyOrderService
{
    public string ConnectionString;

    public async void SyncOrders(string customerId)
    {
        var client = new HttpClient();
        var json = client.GetStringAsync("https://erp.contoso.local/orders/" + customerId).Result;
        Console.WriteLine(json);
    }

    public decimal GetCustomerTotal(string customerId)
    {
        using var connection = new SqlConnection(ConnectionString);
        connection.Open();
        var command = new SqlCommand("SELECT SUM(Total) FROM Orders WHERE CustomerId = '" + customerId + "'", connection);
        try
        {
            return (decimal)command.ExecuteScalar();
        }
        catch (Exception)
        {
        }

        return 0;
    }

    public string BuildReport(List<string> lines)
    {
        string report = "";
        foreach (var line in lines)
        {
            report += line + Environment.NewLine;
        }

        return report + DateTime.Now;
    }

    public void Process(string id)
    {
        try
        {
            SaveAsync(id).Wait();
        }
        catch (Exception ex)
        {
            throw ex;
        }
    }

    private Task SaveAsync(string id) => Task.Delay(10);
}
