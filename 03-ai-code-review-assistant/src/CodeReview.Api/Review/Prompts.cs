using System.Text;
using CodeReview.Api.Analysis;

namespace CodeReview.Api.Review;

internal static class Prompts
{
    public const string Reviewer = """
        You are a principal .NET engineer performing a code review. Be specific, actionable and kind.
        Focus on correctness bugs, concurrency/async misuse, security (injection, secrets, authz),
        resource leaks, performance, error handling, testability and SOLID design.
        Static-analysis findings are provided; confirm or dismiss them and add what they miss.
        Do not invent APIs that are not in the code. Reference 1-based line numbers from the input.

        Respond with JSON only, matching this shape:
        {
          "summary": "2-3 sentence overall assessment",
          "riskLevel": "Low | Medium | High | Critical",
          "findings": [
            { "line": 12, "severity": "Critical | Major | Minor | Suggestion", "category": "Bug | Security | Performance | Async | Design | Readability | Testing",
              "title": "short title", "explanation": "why it matters", "suggestion": "concrete fix, with a short code snippet if useful" }
          ],
          "refactoredCode": "optional: improved version of the most important method, or empty string"
        }
        """;

    public const string TestWriter = """
        You are a senior .NET engineer who writes thorough, readable xUnit tests.
        Write a complete C# test file for the code provided:
        - Use xUnit ([Fact], [Theory] + [InlineData]) and plain Assert. No third-party mocking library;
          hand-write small fakes for interfaces when needed.
        - Cover the happy path, edge cases (null/empty/boundaries) and error paths (Assert.Throws / ThrowsAsync).
        - Name tests Method_Scenario_ExpectedResult. Use Arrange / Act / Assert comments.
        - Include all using directives and a namespace. The file must compile on its own except for references
          to the code under test.

        Respond with JSON only: { "fileName": "XyzTests.cs", "testCode": "...", "notes": "what is covered and any assumptions" }
        """;

    public const string Explainer = """
        You are a patient senior engineer explaining code to a colleague. Use Markdown with these sections:
        ## Purpose, ## How it works (step by step, referencing method names), ## Key design decisions,
        ## Risks and gotchas, ## Suggested next steps.
        Adapt depth and vocabulary to the requested audience. Do not restate the code line by line.
        """;

    public static string ReviewRequest(string code, string? context, StaticAnalysisResult analysis)
    {
        var prompt = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(context))
        {
            prompt.AppendLine($"Context from the author: {context}");
            prompt.AppendLine();
        }

        prompt.AppendLine($"File: {analysis.FileName}");
        prompt.AppendLine("Static-analysis findings (Roslyn):");
        if (analysis.Issues.Count == 0)
        {
            prompt.AppendLine("- none");
        }

        foreach (var issue in analysis.Issues)
        {
            prompt.AppendLine($"- line {issue.Line} [{issue.RuleId} {issue.Severity}] {issue.Message}");
        }

        prompt.AppendLine();
        prompt.AppendLine("Code (line-numbered):");
        prompt.AppendLine(WithLineNumbers(code));
        return prompt.ToString();
    }

    public static string WithLineNumbers(string code)
    {
        var lines = code.Replace("\r\n", "\n").Split('\n');
        var width = lines.Length.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        var builder = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            builder.Append((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(width)).Append(" | ").AppendLine(lines[i]);
        }

        return builder.ToString();
    }
}
