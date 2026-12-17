using CodeReview.Api.Analysis;
using CodeReview.Api.GitHub;
using CodeReview.Api.Review;

namespace CodeReview.Api.Endpoints;

public sealed record CodeRequest(string Code, string? FileName, string? Context);

public sealed record DiffRequest(string Diff, string? Context);

public sealed record PullRequestReviewRequest(string Owner, string Repo, int Number, bool PostComment);

public sealed record TestRequest(string Code, string? Framework);

public sealed record ExplainRequest(string Code, string? Audience);

public sealed record PullRequestReviewResult(CodeReviewReport Report, string Markdown, string? CommentUrl);

public static class ReviewEndpoints
{
    private const int MaxInputChars = 150_000;

    public static IEndpointRouteBuilder MapReviewEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api").WithTags("Code review");

        group.MapPost("/analyze", (CodeRequest request, StaticAnalyzer analyzer) =>
                Guard(request.Code) ?? TypedResults.Ok(analyzer.Analyze(request.Code, request.FileName ?? "Snippet.cs")))
            .WithSummary("Roslyn-only static analysis (no LLM call, instant, free)");

        group.MapPost("/review/code", async (CodeRequest request, CodeAssistantService assistant, CancellationToken ct) =>
                Guard(request.Code) ?? TypedResults.Ok(await assistant.ReviewCodeAsync(request.Code, request.FileName ?? "Snippet.cs", request.Context, ct)))
            .WithSummary("Detect bugs and code smells, suggest refactorings");

        group.MapPost("/review/diff", async (DiffRequest request, CodeAssistantService assistant, CancellationToken ct) =>
                Guard(request.Diff) ?? TypedResults.Ok(await assistant.ReviewDiffAsync(request.Diff, request.Context, ct)))
            .WithSummary("Review a unified git diff");

        group.MapPost("/review/upload", UploadAsync)
            .DisableAntiforgery()
            .WithSummary("Upload a .cs file or a .diff/.patch file for review");

        group.MapPost("/review/pull-request", ReviewPullRequestAsync)
            .WithSummary("Fetch a GitHub pull request, review it and optionally post the review as a PR comment");

        group.MapPost("/tests/generate", async (TestRequest request, CodeAssistantService assistant, CancellationToken ct) =>
                Guard(request.Code) ?? TypedResults.Ok(await assistant.GenerateTestsAsync(request.Code, request.Framework, ct)))
            .WithSummary("Generate xUnit tests; output is syntax-checked with Roslyn and auto-repaired once");

        group.MapPost("/explain", async (ExplainRequest request, CodeAssistantService assistant, CancellationToken ct) =>
                Guard(request.Code) ?? TypedResults.Ok(await assistant.ExplainAsync(request.Code, request.Audience, ct)))
            .WithSummary("Explain code for a given audience (junior dev, architect, product owner...)");

        return app;
    }

    private static IResult? Guard(string? input) =>
        string.IsNullOrWhiteSpace(input) ? TypedResults.BadRequest(new { error = "Input is required." })
        : input.Length > MaxInputChars ? TypedResults.BadRequest(new { error = $"Input exceeds {MaxInputChars:N0} characters." })
        : null;

    private static async Task<IResult> UploadAsync(IFormFile file, string? context, CodeAssistantService assistant, CancellationToken ct)
    {
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not (".cs" or ".diff" or ".patch"))
        {
            return TypedResults.BadRequest(new { error = "Upload a .cs, .diff or .patch file." });
        }

        using var reader = new StreamReader(file.OpenReadStream());
        var content = await reader.ReadToEndAsync(ct);
        if (Guard(content) is { } invalid)
        {
            return invalid;
        }

        var report = extension == ".cs"
            ? await assistant.ReviewCodeAsync(content, Path.GetFileName(file.FileName), context, ct)
            : await assistant.ReviewDiffAsync(content, context, ct);
        return TypedResults.Ok(report);
    }

    private static async Task<IResult> ReviewPullRequestAsync(
        PullRequestReviewRequest request,
        GitHubPullRequestClient github,
        CodeAssistantService assistant,
        CancellationToken ct)
    {
        string diff;
        try
        {
            diff = await github.GetPullRequestDiffAsync(request.Owner, request.Repo, request.Number, ct);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.BadRequest(new { error = ex.Message });
        }
        catch (HttpRequestException ex)
        {
            return TypedResults.Problem($"GitHub request failed: {ex.Message}", statusCode: StatusCodes.Status502BadGateway);
        }

        var report = await assistant.ReviewDiffAsync(diff, $"GitHub PR {request.Owner}/{request.Repo}#{request.Number}", ct);
        var markdown = ReviewMarkdownFormatter.Format(report);

        string? commentUrl = null;
        if (request.PostComment)
        {
            commentUrl = await github.PostCommentAsync(request.Owner, request.Repo, request.Number, markdown, ct);
        }

        return TypedResults.Ok(new PullRequestReviewResult(report, markdown, commentUrl));
    }
}
