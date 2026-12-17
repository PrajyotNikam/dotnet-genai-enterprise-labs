using RagChatbot.Api.Chat;

namespace RagChatbot.Api.Endpoints;

public static class ChatEndpoints
{
    private const int MaxQuestionLength = 2000;

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/chat", async Task<IResult> (AskRequest request, RagChatService chat, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(request.Question))
                {
                    return TypedResults.BadRequest(new { error = "Question is required." });
                }

                if (request.Question.Length > MaxQuestionLength)
                {
                    return TypedResults.BadRequest(new { error = $"Question must be {MaxQuestionLength} characters or fewer." });
                }

                return TypedResults.Ok(await chat.AskAsync(request, ct));
            })
            .WithTags("Chat")
            .WithSummary("Ask a question about the uploaded documents; the answer includes citations");

        return app;
    }
}
