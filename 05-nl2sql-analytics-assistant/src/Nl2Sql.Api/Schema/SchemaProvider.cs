using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Nl2Sql.Api.Configuration;

namespace Nl2Sql.Api.Schema;

public sealed record ColumnInfo(string Name, string DataType, bool IsNullable);

public sealed record TableInfo(string Schema, string Name, string? Description, IReadOnlyList<ColumnInfo> Columns)
{
    public string FullName => $"{Schema}.{Name}";
}

public sealed record ForeignKeyInfo(string FromTable, string FromColumn, string ToTable, string ToColumn);

public sealed record DatabaseSchema(IReadOnlyList<TableInfo> Tables, IReadOnlyList<ForeignKeyInfo> ForeignKeys)
{
    /// <summary>Compact DDL-like description used as grounding in the prompt.</summary>
    public string ToPromptText()
    {
        var text = new StringBuilder();
        foreach (var table in Tables)
        {
            text.Append("TABLE ").Append(table.FullName);
            if (!string.IsNullOrWhiteSpace(table.Description))
            {
                text.Append("  -- ").Append(table.Description);
            }

            text.AppendLine();
            foreach (var column in table.Columns)
            {
                text.AppendLine($"  {column.Name} {column.DataType}{(column.IsNullable ? " NULL" : string.Empty)}");
            }
        }

        if (ForeignKeys.Count > 0)
        {
            text.AppendLine("RELATIONSHIPS");
            foreach (var fk in ForeignKeys)
            {
                text.AppendLine($"  {fk.FromTable}.{fk.FromColumn} -> {fk.ToTable}.{fk.ToColumn}");
            }
        }

        return text.ToString();
    }
}

public interface ISchemaProvider
{
    Task<DatabaseSchema> GetSchemaAsync(CancellationToken cancellationToken);
}

/// <summary>Reads table/column/foreign-key metadata for the allow-listed tables and caches it.</summary>
public sealed class SqlServerSchemaProvider(string connectionString, IOptions<Nl2SqlOptions> options) : ISchemaProvider
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DatabaseSchema? _cached;
    private DateTimeOffset _cachedAt;

    public async Task<DatabaseSchema> GetSchemaAsync(CancellationToken cancellationToken)
    {
        if (_cached is not null && DateTimeOffset.UtcNow - _cachedAt < CacheDuration)
        {
            return _cached;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cached is null || DateTimeOffset.UtcNow - _cachedAt >= CacheDuration)
            {
                _cached = await LoadAsync(cancellationToken);
                _cachedAt = DateTimeOffset.UtcNow;
            }

            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<DatabaseSchema> LoadAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var allowed = settings.EffectiveAllowedTables.ToHashSet(StringComparer.OrdinalIgnoreCase);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var columns = new Dictionary<string, (string Schema, string Table, List<ColumnInfo> Columns)>(StringComparer.OrdinalIgnoreCase);
        await using (var command = new SqlCommand(
            """
            SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, IS_NULLABLE
            FROM INFORMATION_SCHEMA.COLUMNS
            ORDER BY TABLE_SCHEMA, TABLE_NAME, ORDINAL_POSITION
            """, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var schema = reader.GetString(0);
                var table = reader.GetString(1);
                var fullName = $"{schema}.{table}";
                if (!allowed.Contains(fullName))
                {
                    continue;
                }

                if (!columns.TryGetValue(fullName, out var entry))
                {
                    entry = (schema, table, new List<ColumnInfo>());
                    columns[fullName] = entry;
                }

                entry.Columns.Add(new ColumnInfo(reader.GetString(2), reader.GetString(3), reader.GetString(4) == "YES"));
            }
        }

        var foreignKeys = new List<ForeignKeyInfo>();
        await using (var command = new SqlCommand(
            """
            SELECT OBJECT_SCHEMA_NAME(fk.parent_object_id) + '.' + OBJECT_NAME(fk.parent_object_id), pc.name,
                   OBJECT_SCHEMA_NAME(fk.referenced_object_id) + '.' + OBJECT_NAME(fk.referenced_object_id), rc.name
            FROM sys.foreign_key_columns fk
            JOIN sys.columns pc ON pc.object_id = fk.parent_object_id AND pc.column_id = fk.parent_column_id
            JOIN sys.columns rc ON rc.object_id = fk.referenced_object_id AND rc.column_id = fk.referenced_column_id
            """, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var fk = new ForeignKeyInfo(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3));
                if (allowed.Contains(fk.FromTable) && allowed.Contains(fk.ToTable))
                {
                    foreignKeys.Add(fk);
                }
            }
        }

        var tables = columns.Values
            .OrderBy(t => t.Table, StringComparer.OrdinalIgnoreCase)
            .Select(t => new TableInfo(t.Schema, t.Table, settings.TableDescriptions.GetValueOrDefault($"{t.Schema}.{t.Table}"), t.Columns))
            .ToList();

        if (tables.Count == 0)
        {
            throw new InvalidOperationException("None of the allow-listed tables were found. Run database/01-create-salesdemo.sql or update Nl2Sql:AllowedTables.");
        }

        return new DatabaseSchema(tables, foreignKeys);
    }
}
