using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeReview.Api.Analysis;

/// <summary>Syntax-level rules for common .NET bugs and code smells.</summary>
internal sealed partial class CodeSmellWalker(StaticAnalysisOptions options) : CSharpSyntaxWalker
{
    private const string Error = "Error";
    private const string Warning = "Warning";
    private const string Info = "Info";

    private int _loopDepth;

    public List<CodeIssue> Issues { get; } = [];

    public static int LineCount(SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        return span.EndLinePosition.Line - span.StartLinePosition.Line + 1;
    }

    public override void VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        var isAsync = node.Modifiers.Any(SyntaxKind.AsyncKeyword);
        var returnsVoid = node.ReturnType is PredefinedTypeSyntax predefined && predefined.Keyword.IsKind(SyntaxKind.VoidKeyword);
        if (isAsync && returnsVoid && !IsEventHandler(node))
        {
            Add("CR001", Error, node.Identifier,
                $"'async void {node.Identifier.Text}' cannot be awaited and its exceptions crash the process.",
                "Return Task instead of void (async void is only acceptable for event handlers).");
        }

        var lines = LineCount(node);
        if (lines > options.MaxMethodLines)
        {
            Add("CR005", Warning, node.Identifier,
                $"Method '{node.Identifier.Text}' is {lines} lines long (limit {options.MaxMethodLines}).",
                "Extract cohesive blocks into well-named private methods.");
        }

        var parameters = node.ParameterList.Parameters.Count;
        if (parameters > options.MaxParameters)
        {
            Add("CR006", Warning, node.Identifier,
                $"Method '{node.Identifier.Text}' has {parameters} parameters (limit {options.MaxParameters}).",
                "Group related parameters into a request/options object.");
        }

        var depth = MaxNestingDepth(node);
        if (depth > options.MaxNestingDepth)
        {
            Add("CR008", Warning, node.Identifier,
                $"Method '{node.Identifier.Text}' nests control flow {depth} levels deep.",
                "Use guard clauses / early returns or extract methods to flatten the logic.");
        }

        base.VisitMethodDeclaration(node);
    }

    public override void VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        if (node.Expression is MemberAccessExpressionSyntax access)
        {
            var name = access.Name.Identifier.Text;
            if (name == "Wait" && node.ArgumentList.Arguments.Count == 0)
            {
                Add("CR002", Warning, node,
                    "Blocking on a task with .Wait() can deadlock and wastes thread-pool threads.",
                    "Use 'await' all the way up the call chain.");
            }
            else if (name == "GetResult" &&
                     access.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "GetAwaiter" } })
            {
                Add("CR002", Warning, node,
                    "Blocking on a task with .GetAwaiter().GetResult() (sync-over-async).",
                    "Use 'await' all the way up the call chain.");
            }
        }

        base.VisitInvocationExpression(node);
    }

    public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
    {
        var name = node.Name.Identifier.Text;
        if (name == "Result" && node.Expression is InvocationExpressionSyntax invocation && LooksAsync(invocation))
        {
            Add("CR002", Warning, node,
                "Reading .Result on an async call blocks the thread (sync-over-async).",
                "Await the task instead of reading .Result.");
        }
        else if (name == "Now" && node.Expression is IdentifierNameSyntax { Identifier.Text: "DateTime" })
        {
            Add("CR011", Info, node,
                "DateTime.Now depends on the server time zone and makes code hard to test.",
                "Use DateTimeOffset.UtcNow or inject TimeProvider.");
        }

        base.VisitMemberAccessExpression(node);
    }

    public override void VisitCatchClause(CatchClauseSyntax node)
    {
        if (node.Block.Statements.Count == 0)
        {
            Add("CR003", Error, node.CatchKeyword,
                "Empty catch block silently swallows exceptions.",
                "Log the exception, handle a specific exception type, or let it propagate.");
        }

        var variable = node.Declaration?.Identifier.Text;
        if (!string.IsNullOrEmpty(variable))
        {
            foreach (var rethrow in node.Block.DescendantNodes().OfType<ThrowStatementSyntax>())
            {
                if (rethrow.Expression is IdentifierNameSyntax identifier && identifier.Identifier.Text == variable)
                {
                    Add("CR004", Warning, rethrow,
                        $"'throw {variable};' resets the stack trace.",
                        "Use 'throw;' to rethrow, or wrap it: throw new XyzException(\"...\", ex).");
                }
            }
        }

        base.VisitCatchClause(node);
    }

    public override void VisitFieldDeclaration(FieldDeclarationSyntax node)
    {
        var modifiers = node.Modifiers;
        if (modifiers.Any(SyntaxKind.PublicKeyword) && !modifiers.Any(SyntaxKind.ConstKeyword) && !modifiers.Any(SyntaxKind.ReadOnlyKeyword))
        {
            foreach (var variable in node.Declaration.Variables)
            {
                Add("CR009", Warning, variable.Identifier,
                    $"Public mutable field '{variable.Identifier.Text}' breaks encapsulation.",
                    "Expose a property (with a private setter or init accessor) instead.");
            }
        }

        base.VisitFieldDeclaration(node);
    }

    public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
    {
        var typeName = node.Type.ToString();
        if (typeName is "HttpClient" or "System.Net.Http.HttpClient")
        {
            Add("CR010", Warning, node,
                "Creating HttpClient per call can exhaust sockets and ignores DNS changes.",
                "Inject IHttpClientFactory or a typed client.");
        }

        base.VisitObjectCreationExpression(node);
    }

    public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
    {
        if (_loopDepth > 0 && node.IsKind(SyntaxKind.AddAssignmentExpression) && (IsStringExpression(node.Right) || TargetIsStringVariable(node)))
        {
            Add("CR007", Warning, node,
                "String concatenation inside a loop allocates a new string on every iteration.",
                "Use StringBuilder or string.Join.");
        }

        base.VisitAssignmentExpression(node);
    }

    public override void VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        // Report only on the outermost '+' chain.
        if (node.IsKind(SyntaxKind.AddExpression) && node.Parent is not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression })
        {
            var parts = FlattenAdd(node).ToList();
            var hasSql = parts.OfType<LiteralExpressionSyntax>().Any(l => LooksLikeSql(l.Token.ValueText));
            var hasNonLiteral = parts.Any(p => p is not LiteralExpressionSyntax);
            if (hasSql && hasNonLiteral)
            {
                Add("CR012", Error, node,
                    "SQL statement built with string concatenation is vulnerable to SQL injection.",
                    "Use parameterised commands (SqlParameter / Dapper parameters / EF Core).");
            }
        }

        base.VisitBinaryExpression(node);
    }

    public override void VisitInterpolatedStringExpression(InterpolatedStringExpressionSyntax node)
    {
        var text = string.Concat(node.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText));
        if (node.Contents.OfType<InterpolationSyntax>().Any() && LooksLikeSql(text) && !IsInsideLoggingCall(node))
        {
            Add("CR012", Error, node,
                "SQL statement built with string interpolation is vulnerable to SQL injection.",
                "Use parameterised commands (SqlParameter / Dapper parameters / EF Core FromSql with FormattableString).");
        }

        base.VisitInterpolatedStringExpression(node);
    }

    public override void VisitForStatement(ForStatementSyntax node) => VisitLoop(() => base.VisitForStatement(node));

    public override void VisitForEachStatement(ForEachStatementSyntax node) => VisitLoop(() => base.VisitForEachStatement(node));

    public override void VisitWhileStatement(WhileStatementSyntax node) => VisitLoop(() => base.VisitWhileStatement(node));

    public override void VisitDoStatement(DoStatementSyntax node) => VisitLoop(() => base.VisitDoStatement(node));

    private void VisitLoop(Action visitChildren)
    {
        _loopDepth++;
        try
        {
            visitChildren();
        }
        finally
        {
            _loopDepth--;
        }
    }

    private void Add(string ruleId, string severity, SyntaxToken token, string message, string suggestion) =>
        Issues.Add(new CodeIssue(ruleId, severity, token.GetLocation().GetLineSpan().StartLinePosition.Line + 1, message, suggestion));

    private void Add(string ruleId, string severity, SyntaxNode node, string message, string suggestion) =>
        Issues.Add(new CodeIssue(ruleId, severity, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1, message, suggestion));

    private static bool IsEventHandler(MethodDeclarationSyntax method)
    {
        var parameters = method.ParameterList.Parameters;
        return parameters.Count == 2 && (parameters[1].Type?.ToString().EndsWith("EventArgs", StringComparison.Ordinal) ?? false);
    }

    private static bool LooksAsync(InvocationExpressionSyntax invocation)
    {
        var name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            GenericNameSyntax generic => generic.Identifier.Text,
            _ => string.Empty,
        };
        return name.EndsWith("Async", StringComparison.Ordinal) || name is "Run" or "WhenAll" or "WhenAny";
    }

    private static bool IsStringExpression(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => literal.IsKind(SyntaxKind.StringLiteralExpression),
        InterpolatedStringExpressionSyntax => true,
        BinaryExpressionSyntax binary => IsStringExpression(binary.Left) || IsStringExpression(binary.Right),
        _ => false,
    };

    private static bool TargetIsStringVariable(AssignmentExpressionSyntax assignment)
    {
        if (assignment.Left is not IdentifierNameSyntax target)
        {
            return false;
        }

        var scope = (SyntaxNode?)assignment.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault() ?? assignment.SyntaxTree.GetRoot();
        foreach (var declaration in scope.DescendantNodes().OfType<VariableDeclarationSyntax>())
        {
            var variable = declaration.Variables.FirstOrDefault(v => v.Identifier.Text == target.Identifier.Text);
            if (variable is null)
            {
                continue;
            }

            var declaredAsString = declaration.Type is PredefinedTypeSyntax predefined && predefined.Keyword.IsKind(SyntaxKind.StringKeyword);
            var initialisedWithString = variable.Initializer?.Value is { } initial && IsStringExpression(initial);
            return declaredAsString || initialisedWithString;
        }

        return false;
    }

    private static IEnumerable<ExpressionSyntax> FlattenAdd(ExpressionSyntax expression)
    {
        if (expression is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.AddExpression))
        {
            return FlattenAdd(binary.Left).Concat(FlattenAdd(binary.Right));
        }

        return [expression];
    }

    private static bool IsInsideLoggingCall(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault()?.Expression is MemberAccessExpressionSyntax member &&
        member.Name.Identifier.Text.StartsWith("Log", StringComparison.Ordinal);

    private static int MaxNestingDepth(MethodDeclarationSyntax method)
    {
        var body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
        if (body is null)
        {
            return 0;
        }

        return body.DescendantNodesAndSelf()
            .Where(IsNestingNode)
            .Select(node => node.AncestorsAndSelf().TakeWhile(a => a != body).Count(IsNestingNode))
            .DefaultIfEmpty(0)
            .Max();
    }

    private static bool IsNestingNode(SyntaxNode node) => node switch
    {
        IfStatementSyntax ifStatement => ifStatement.Parent is not ElseClauseSyntax,
        ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax => true,
        SwitchStatementSyntax or TryStatementSyntax or UsingStatementSyntax or LockStatementSyntax => true,
        _ => false,
    };

    private static bool LooksLikeSql(string text) => SqlKeywords().IsMatch(text);

    [GeneratedRegex(@"\b(SELECT\s+.+\s+FROM|INSERT\s+INTO|UPDATE\s+\w+\s+SET|DELETE\s+FROM|WHERE\s+\w+\s*=)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SqlKeywords();
}
