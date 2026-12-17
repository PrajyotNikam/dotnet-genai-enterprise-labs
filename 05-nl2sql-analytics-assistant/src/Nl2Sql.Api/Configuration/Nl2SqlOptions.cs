namespace Nl2Sql.Api.Configuration;

public sealed class Nl2SqlOptions
{
    public const string SectionName = "Nl2Sql";

    internal static readonly string[] DefaultAllowedTables =
    [
        "dbo.Regions", "dbo.Customers", "dbo.Categories", "dbo.Products", "dbo.Orders", "dbo.OrderItems",
    ];

    /// <summary>Only these tables can be queried (schema-qualified). Empty = the sample SalesDemo tables.</summary>
    public string[] AllowedTables { get; set; } = [];

    /// <summary>Hard cap on rows read from SQL Server, regardless of the generated SQL.</summary>
    public int MaxRows { get; set; } = 500;

    public int CommandTimeoutSeconds { get; set; } = 15;

    /// <summary>Generate → validate → execute attempts; failures are fed back to the model.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Business meaning of tables (a light "semantic layer" for the prompt).</summary>
    public Dictionary<string, string> TableDescriptions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Domain rules the model must follow, e.g. how revenue is calculated.</summary>
    public string[] BusinessRules { get; set; } = [];

    public IReadOnlyCollection<string> EffectiveAllowedTables =>
        AllowedTables.Length > 0 ? AllowedTables : DefaultAllowedTables;
}
