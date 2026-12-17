using CodeReview.Api.Analysis;

namespace CodeReview.Api.Review;

public sealed record AiFinding
{
    public int Line { get; init; }
    public string Severity { get; init; } = "Suggestion";
    public string Category { get; init; } = "Design";
    public string Title { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public string Suggestion { get; init; } = string.Empty;
}

public sealed record AiReview
{
    public string Summary { get; init; } = string.Empty;
    public string RiskLevel { get; init; } = "Medium";
    public List<AiFinding> Findings { get; init; } = [];
    public string RefactoredCode { get; init; } = string.Empty;
}

public sealed record TokenUsage(long InputTokens, long OutputTokens);

public sealed record FileReview(string FileName, StaticAnalysisResult StaticAnalysis);

public sealed record CodeReviewReport(
    IReadOnlyList<FileReview> Files,
    AiReview Ai,
    TokenUsage Usage,
    bool AiReviewParsed);

public sealed record GeneratedTests
{
    public string FileName { get; init; } = "GeneratedTests.cs";
    public string TestCode { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
}

public sealed record TestGenerationResult(GeneratedTests Tests, bool SyntaxValid, IReadOnlyList<string> SyntaxErrors, int Attempts, TokenUsage Usage);

public sealed record ExplanationResult(string Markdown, string Audience, TokenUsage Usage);
