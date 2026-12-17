using Microsoft.Extensions.Options;
using Nl2Sql.Api.Configuration;
using Nl2Sql.Api.Sql;

namespace Nl2Sql.Tests;

public class SqlSafetyValidatorTests
{
    private static readonly SqlSafetyValidator Validator = new(Options.Create(new Nl2SqlOptions()));

    [Theory]
    [InlineData("SELECT TOP (10) p.Name, SUM(oi.Quantity) AS Units FROM dbo.OrderItems oi JOIN dbo.Products p ON p.ProductId = oi.ProductId GROUP BY p.Name ORDER BY Units DESC")]
    [InlineData("select count(*) from Orders")]
    [InlineData("WITH Monthly AS (SELECT DATEFROMPARTS(YEAR(OrderDate), MONTH(OrderDate), 1) AS [Month], COUNT(*) AS Orders FROM dbo.Orders GROUP BY DATEFROMPARTS(YEAR(OrderDate), MONTH(OrderDate), 1)) SELECT * FROM Monthly ORDER BY [Month]")]
    [InlineData("SELECT c.Name FROM dbo.Customers c WHERE c.CustomerId IN (SELECT o.CustomerId FROM dbo.Orders o WHERE o.Status = 'Completed')")]
    public void Accepts_read_only_selects_over_allowed_tables(string sql)
    {
        var result = Validator.Validate(sql);

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Theory]
    [InlineData("DELETE FROM dbo.Orders WHERE Status = 'Cancelled'", "Only SELECT")]
    [InlineData("UPDATE dbo.Products SET ListPrice = 0", "Only SELECT")]
    [InlineData("DROP TABLE dbo.Orders", "Only SELECT")]
    [InlineData("EXEC sp_who", "Only SELECT")]
    [InlineData("SELECT * FROM dbo.Orders; DROP TABLE dbo.Orders", "Exactly one statement")]
    [InlineData("SELECT * INTO dbo.OrdersCopy FROM dbo.Orders", "INTO")]
    [InlineData("SELECT name FROM sys.tables", "not in the allow-list")]
    [InlineData("SELECT * FROM INFORMATION_SCHEMA.COLUMNS", "not in the allow-list")]
    [InlineData("SELECT * FROM OtherDb.dbo.Orders", "Cross-database")]
    [InlineData("SELECT * FROM OPENROWSET('SQLNCLI', 'Server=x;Trusted_Connection=yes;', 'SELECT 1')", "OPENROWSET")]
    [InlineData("SELECT * FROM dbo.Salaries", "not in the allow-list")]
    [InlineData("SELEC * FROM dbo.Orders", "Syntax error")]
    [InlineData("", "empty")]
    public void Rejects_unsafe_or_invalid_sql(string sql, string expectedError)
    {
        var result = Validator.Validate(sql);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains(expectedError, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Comment_tricks_do_not_bypass_the_ast_check()
    {
        var result = Validator.Validate("SELECT 1 /* harmless */; -- \n DELETE FROM dbo.Orders");

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Reports_referenced_tables_with_default_schema()
    {
        var result = Validator.Validate("SELECT o.OrderId FROM Orders o JOIN dbo.Customers c ON c.CustomerId = o.CustomerId");

        Assert.True(result.IsValid);
        Assert.Contains("dbo.Orders", result.ReferencedTables, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("dbo.Customers", result.ReferencedTables, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Allow_list_is_configurable()
    {
        var validator = new SqlSafetyValidator(Options.Create(new Nl2SqlOptions { AllowedTables = ["sales.Invoices"] }));

        Assert.True(validator.Validate("SELECT * FROM sales.Invoices").IsValid);
        Assert.False(validator.Validate("SELECT * FROM dbo.Orders").IsValid);
    }
}
