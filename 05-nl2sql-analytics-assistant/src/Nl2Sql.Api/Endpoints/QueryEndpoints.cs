using Nl2Sql.Api.Schema;
using Nl2Sql.Api.Sql;

namespace Nl2Sql.Api.Endpoints;

public sealed record AskRequest(string Question);

public sealed record ValidateRequest(string Sql);

public static class QueryEndpoints
{
    private static readonly string[] SampleQuestions =
    [
        "Show monthly sales for the last 12 months",
        "Top 10 products by revenue this year",
        "Revenue by region for the last quarter",
        "What share of revenue comes from each product category?",
        "How many new customers did we get each month this year?",
        "What is the average order value by customer segment?",
        "Which customers spent the most in the last 6 months?",
        "What was total revenue last month?",
    ];

    public static IEndpointRouteBuilder MapQueryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api").WithTags("Analytics");

        group.MapPost("/query", async Task<IResult> (AskRequest request, Nl2SqlService service, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > 500)
                {
                    return TypedResults.BadRequest(new { error = "Ask a question of up to 500 characters." });
                }

                var response = await service.AskAsync(request.Question.Trim(), ct);
                return response.Success ? TypedResults.Ok(response) : TypedResults.UnprocessableEntity(response);
            })
            .WithSummary("Ask a business question in natural language; returns SQL, rows, chart spec and summary");

        group.MapPost("/validate", (ValidateRequest request, SqlSafetyValidator validator) => TypedResults.Ok(validator.Validate(request.Sql)))
            .WithSummary("Check whether a SQL statement passes the read-only safety validator");

        group.MapGet("/schema", async (ISchemaProvider schema, CancellationToken ct) => TypedResults.Ok(await schema.GetSchemaAsync(ct)))
            .WithSummary("Allow-listed tables, columns and relationships the assistant can query");

        group.MapGet("/samples", () => TypedResults.Ok(SampleQuestions))
            .WithSummary("Example questions");

        return app;
    }
}
