using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeReview.Api.Analysis;

public sealed record CodeIssue(string RuleId, string Severity, int Line, string Message, string Suggestion);

public sealed record CodeMetrics(int Lines, int Types, int Methods, int MaxMethodLines);

public sealed record StaticAnalysisResult(string FileName, CodeMetrics Metrics, IReadOnlyList<CodeIssue> Issues)
{
    public bool HasSyntaxErrors => Issues.Any(i => i.RuleId.StartsWith("CS", StringComparison.Ordinal));
}

public sealed class StaticAnalysisOptions
{
    public int MaxMethodLines { get; set; } = 60;
    public int MaxParameters { get; set; } = 5;
    public int MaxNestingDepth { get; set; } = 4;
}

/// <summary>
/// Deterministic Roslyn analysis that runs before the LLM. Its findings are cheap, precise and are
/// fed into the prompt so the model focuses on design and logic instead of re-discovering smells.
/// </summary>
public sealed class StaticAnalyzer(StaticAnalysisOptions? options = null)
{
    private readonly StaticAnalysisOptions _options = options ?? new StaticAnalysisOptions();

    public StaticAnalysisResult Analyze(string code, string fileName = "Snippet.cs", bool includeSyntaxErrors = true)
    {
        var tree = CSharpSyntaxTree.ParseText(code, path: fileName);
        var root = tree.GetRoot();
        var issues = new List<CodeIssue>();

        if (includeSyntaxErrors)
        {
            issues.AddRange(tree.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Take(20)
                .Select(d => new CodeIssue(
                    d.Id,
                    "Error",
                    d.Location.GetLineSpan().StartLinePosition.Line + 1,
                    d.GetMessage(CultureInfo.InvariantCulture),
                    "Fix the syntax error so the code compiles.")));
        }

        var walker = new CodeSmellWalker(_options);
        walker.Visit(root);
        issues.AddRange(walker.Issues);

        var methods = root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>().ToList();
        var metrics = new CodeMetrics(
            Lines: tree.GetText().Lines.Count,
            Types: root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Count(),
            Methods: methods.Count,
            MaxMethodLines: methods.Count == 0 ? 0 : methods.Max(method => CodeSmellWalker.LineCount(method)));

        var distinct = issues
            .GroupBy(i => (i.RuleId, i.Line))
            .Select(g => g.First())
            .OrderBy(i => i.Line)
            .ThenBy(i => i.RuleId, StringComparer.Ordinal)
            .ToList();

        return new StaticAnalysisResult(fileName, metrics, distinct);
    }

    /// <summary>Returns syntax errors only. Used to verify generated unit tests parse.</summary>
    public static IReadOnlyList<string> SyntaxErrors(string code) =>
        CSharpSyntaxTree.ParseText(code)
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => $"line {d.Location.GetLineSpan().StartLinePosition.Line + 1}: {d.GetMessage(CultureInfo.InvariantCulture)}")
            .ToList();
}
