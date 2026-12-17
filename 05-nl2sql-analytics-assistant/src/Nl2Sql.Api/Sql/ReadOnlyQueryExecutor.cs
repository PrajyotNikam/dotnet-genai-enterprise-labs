using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Nl2Sql.Api.Configuration;

namespace Nl2Sql.Api.Sql;

public sealed record ResultColumn(string Name, string DataType)
{
    private static readonly HashSet<string> NumericTypes =
        new(StringComparer.Ordinal) { "Byte", "Int16", "Int32", "Int64", "Decimal", "Double", "Single" };

    private static readonly HashSet<string> TemporalTypes =
        new(StringComparer.Ordinal) { "DateTime", "DateTimeOffset", "DateOnly" };

    public bool IsNumeric => NumericTypes.Contains(DataType);

    public bool IsTemporal => TemporalTypes.Contains(DataType);
}

public sealed record QueryResult(IReadOnlyList<ResultColumn> Columns, IReadOnlyList<object?[]> Rows, bool Truncated, double ElapsedMs);

public sealed class QueryExecutionException(string message, Exception innerException) : Exception(message, innerException);

public interface IQueryExecutor
{
    Task<QueryResult> ExecuteAsync(string sql, CancellationToken cancellationToken);
}

/// <summary>
/// Executes validated SQL with defence in depth: read-only application intent, a transaction that is
/// always rolled back, a command timeout and a hard row cap. Pair it with a login that only has db_datareader.
/// </summary>
public sealed class ReadOnlyQueryExecutor(string connectionString, IOptions<Nl2SqlOptions> options) : IQueryExecutor
{
    public async Task<QueryResult> ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var builder = new SqlConnectionStringBuilder(connectionString) { ApplicationIntent = ApplicationIntent.ReadOnly };
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            var columns = new List<ResultColumn>();
            var rows = new List<object?[]>();
            var truncated = false;

            await using (var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = settings.CommandTimeoutSeconds })
            await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult, cancellationToken))
            {
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    columns.Add(new ResultColumn(reader.GetName(i), reader.GetFieldType(i).Name));
                }

                while (await reader.ReadAsync(cancellationToken))
                {
                    if (rows.Count >= settings.MaxRows)
                    {
                        truncated = true;
                        break;
                    }

                    var values = new object?[reader.FieldCount];
                    reader.GetValues(values!);
                    for (var i = 0; i < values.Length; i++)
                    {
                        if (values[i] is DBNull)
                        {
                            values[i] = null;
                        }
                    }

                    rows.Add(values);
                }
            }

            await transaction.RollbackAsync(cancellationToken);
            return new QueryResult(columns, rows, truncated, Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1));
        }
        catch (DbException ex)
        {
            throw new QueryExecutionException(ex.Message, ex);
        }
    }
}
