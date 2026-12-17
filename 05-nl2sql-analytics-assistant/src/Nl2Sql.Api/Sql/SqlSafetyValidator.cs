using Microsoft.Extensions.Options;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using Nl2Sql.Api.Configuration;

namespace Nl2Sql.Api.Sql;

public sealed record SqlValidationResult(bool IsValid, IReadOnlyList<string> Errors, IReadOnlyList<string> ReferencedTables)
{
    public static SqlValidationResult Fail(params string[] errors) => new(false, errors, []);
}

/// <summary>
/// Parses model-generated T-SQL into an AST (ScriptDom, the parser used by SQL Server tooling) and only
/// allows a single read-only SELECT over allow-listed tables. String matching is not used for safety:
/// comments, casing and whitespace tricks cannot bypass an AST check.
/// </summary>
public sealed class SqlSafetyValidator(IOptions<Nl2SqlOptions> options)
{
    public SqlValidationResult Validate(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return SqlValidationResult.Fail("The query is empty.");
        }

        var parser = new TSql160Parser(true);
        TSqlFragment fragment;
        using (var reader = new StringReader(sql))
        {
            fragment = parser.Parse(reader, out var parseErrors);
            if (parseErrors.Count > 0)
            {
                return SqlValidationResult.Fail(parseErrors.Select(e => $"Syntax error at line {e.Line}: {e.Message}").ToArray());
            }
        }

        if (fragment is not TSqlScript script)
        {
            return SqlValidationResult.Fail("Could not parse the query.");
        }

        var statements = script.Batches.SelectMany(batch => batch.Statements).ToList();
        if (statements.Count != 1)
        {
            return SqlValidationResult.Fail($"Exactly one statement is allowed; found {statements.Count}.");
        }

        if (statements[0] is not SelectStatement select)
        {
            return SqlValidationResult.Fail($"Only SELECT queries are allowed; found {statements[0].GetType().Name.Replace("Statement", string.Empty)}.");
        }

        if (select.Into is not null)
        {
            return SqlValidationResult.Fail("SELECT ... INTO creates a table and is not allowed.");
        }

        var cteNames = select.WithCtesAndXmlNamespaces?.CommonTableExpressions
            .Select(cte => cte.ExpressionName.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var visitor = new SafetyVisitor(cteNames);
        fragment.Accept(visitor);

        var allowed = options.Value.EffectiveAllowedTables.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>(visitor.Violations);
        foreach (var table in visitor.Tables.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!allowed.Contains(table))
            {
                errors.Add($"Table '{table}' is not in the allow-list.");
            }
        }

        return errors.Count == 0
            ? new SqlValidationResult(true, [], visitor.Tables.Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            : new SqlValidationResult(false, errors.Distinct().ToList(), visitor.Tables);
    }

    private sealed class SafetyVisitor(HashSet<string> cteNames) : TSqlFragmentVisitor
    {
        public List<string> Tables { get; } = [];

        public List<string> Violations { get; } = [];

        public override void Visit(NamedTableReference node)
        {
            var name = node.SchemaObject;
            if (name.ServerIdentifier is not null || name.DatabaseIdentifier is not null)
            {
                Violations.Add("Cross-database and linked-server references are not allowed.");
            }

            var baseName = name.BaseIdentifier.Value;
            if (name.SchemaIdentifier is null && cteNames.Contains(baseName))
            {
                return; // reference to a common table expression defined in this query
            }

            Tables.Add($"{name.SchemaIdentifier?.Value ?? "dbo"}.{baseName}");
            base.Visit(node);
        }

        public override void Visit(OpenRowsetTableReference node) => Violations.Add("OPENROWSET is not allowed.");

        public override void Visit(BulkOpenRowset node) => Violations.Add("OPENROWSET(BULK) is not allowed.");

        public override void Visit(OpenQueryTableReference node) => Violations.Add("OPENQUERY is not allowed.");

        public override void Visit(AdHocTableReference node) => Violations.Add("OPENDATASOURCE is not allowed.");

        public override void Visit(OpenXmlTableReference node) => Violations.Add("OPENXML is not allowed.");

        public override void Visit(SchemaObjectFunctionTableReference node) => Violations.Add("Table-valued functions are not allowed.");

        public override void Visit(WaitForStatement node) => Violations.Add("WAITFOR is not allowed.");
    }
}
