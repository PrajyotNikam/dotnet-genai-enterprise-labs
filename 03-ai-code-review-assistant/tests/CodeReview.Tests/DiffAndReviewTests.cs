using CodeReview.Api.Analysis;
using CodeReview.Api.Review;

namespace CodeReview.Tests;

public class DiffParserTests
{
    [Fact]
    public void Parses_git_diff_with_new_file_line_numbers()
    {
        var diff = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "sample.diff"));

        var file = Assert.Single(DiffParser.Parse(diff));

        Assert.Equal("src/Billing/InvoiceService.cs", file.Path);
        Assert.True(file.IsCSharp);
        Assert.Equal(1, file.RemovedLineCount);
        Assert.Equal(9, file.AddedLines.Count);
        Assert.Equal(12, file.AddedLines[0].NewLineNumber);
        Assert.Contains(".Result", file.AddedLines[2].Text);
        Assert.Equal(14, file.AddedLines[2].NewLineNumber);
    }

    [Fact]
    public void Handles_multiple_files_new_and_deleted()
    {
        const string diff = """
            diff --git a/new.cs b/new.cs
            new file mode 100644
            --- /dev/null
            +++ b/new.cs
            @@ -0,0 +1,2 @@
            +public class New { }
            +// end
            diff --git a/old.txt b/old.txt
            deleted file mode 100644
            --- a/old.txt
            +++ /dev/null
            @@ -1 +0,0 @@
            -gone
            """;

        var files = DiffParser.Parse(diff);

        Assert.Equal(2, files.Count);
        Assert.True(files[0].IsNewFile);
        Assert.Equal(2, files[0].AddedLines.Count);
        Assert.Equal(1, files[0].AddedLines[0].NewLineNumber);
        Assert.True(files[1].IsDeleted);
        Assert.Equal("old.txt", files[1].Path);
        Assert.Equal(1, files[1].RemovedLineCount);
    }

    [Fact]
    public void Empty_input_yields_no_files()
    {
        Assert.Empty(DiffParser.Parse(string.Empty));
    }
}

public class ReviewParsingTests
{
    [Fact]
    public void Parses_fenced_json_review()
    {
        const string modelOutput = """
            ```json
            { "summary": "Risky async code.", "riskLevel": "High",
              "findings": [ { "line": 7, "severity": "Critical", "category": "Async", "title": "async void", "explanation": "x", "suggestion": "y" } ],
              "refactoredCode": "" }
            ```
            """;

        var review = CodeAssistantService.ParseReview(modelOutput, out var parsed);

        Assert.True(parsed);
        Assert.Equal("High", review.RiskLevel);
        var finding = Assert.Single(review.Findings);
        Assert.Equal(7, finding.Line);
    }

    [Fact]
    public void Falls_back_to_raw_text_when_output_is_not_json()
    {
        var review = CodeAssistantService.ParseReview("Looks fine to me.", out var parsed);

        Assert.False(parsed);
        Assert.Equal("Looks fine to me.", review.Summary);
        Assert.Equal("Unknown", review.RiskLevel);
    }

    [Fact]
    public void Markdown_comment_lists_findings_by_severity()
    {
        var report = new CodeReviewReport(
            [new FileReview("A.cs", new StaticAnalysisResult("A.cs", new CodeMetrics(10, 1, 1, 5), [new CodeIssue("CR001", "Error", 3, "async | void", "fix")]))],
            new AiReview
            {
                Summary = "Summary text",
                RiskLevel = "High",
                Findings =
                [
                    new AiFinding { Severity = "Minor", Title = "Naming", Line = 9 },
                    new AiFinding { Severity = "Critical", Title = "Deadlock", Line = 3 },
                ],
            },
            new TokenUsage(100, 50),
            AiReviewParsed: true);

        var markdown = ReviewMarkdownFormatter.Format(report);

        Assert.Contains("**Risk:** High", markdown);
        Assert.Contains("async \\| void", markdown);
        Assert.True(markdown.IndexOf("Deadlock", StringComparison.Ordinal) < markdown.IndexOf("Naming", StringComparison.Ordinal));
        Assert.Contains("150 tokens", markdown);
    }

    [Fact]
    public void Line_numbering_is_one_based_and_aligned()
    {
        var numbered = Prompts.WithLineNumbers(string.Join('\n', Enumerable.Range(1, 12).Select(i => $"line{i}")));

        Assert.StartsWith(" 1 | line1", numbered);
        Assert.Contains("12 | line12", numbered);
    }
}
