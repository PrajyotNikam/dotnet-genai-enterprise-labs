using Microsoft.EntityFrameworkCore;
using SupportAssistant.Api.Data;
using SupportAssistant.Api.Services;

namespace SupportAssistant.Api.Endpoints;

public sealed record CountItem(string Name, int Count);

public sealed record SupportAnalytics(
    int TotalConversations,
    int Active,
    int Escalated,
    int Resolved,
    double? AverageSentiment,
    IReadOnlyList<CountItem> ByCategory,
    IReadOnlyList<CountItem> BySentiment);

public static class SupportEndpoints
{
    public static IEndpointRouteBuilder MapSupportEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api").WithTags("Support");

        group.MapGet("/conversations", async (ConversationStatus? status, SupportDbContext db, CancellationToken ct) =>
            {
                var query = db.Conversations.AsNoTracking();
                if (status is not null)
                {
                    query = query.Where(c => c.Status == status);
                }

                var conversations = await query.OrderByDescending(c => c.UpdatedAt).Take(200).ToListAsync(ct);
                return TypedResults.Ok(conversations.Select(ConversationSummaryDto.From));
            })
            .WithSummary("Conversations for the agent dashboard (newest first)");

        group.MapGet("/conversations/{id:guid}", async Task<IResult> (Guid id, SupportConversationService service, CancellationToken ct) =>
            {
                try
                {
                    return TypedResults.Ok(await service.GetAsync(id, ct));
                }
                catch (ConversationNotFoundException)
                {
                    return TypedResults.NotFound();
                }
            })
            .WithSummary("Conversation with its full message history");

        group.MapGet("/analytics", async (SupportDbContext db, CancellationToken ct) =>
            {
                var rows = await db.Conversations.AsNoTracking()
                    .Select(c => new { c.Status, c.Category, c.LatestSentiment, c.LatestSentimentScore })
                    .ToListAsync(ct);

                var scores = rows.Where(r => r.LatestSentimentScore.HasValue).Select(r => r.LatestSentimentScore!.Value).ToList();
                return TypedResults.Ok(new SupportAnalytics(
                    rows.Count,
                    rows.Count(r => r.Status == ConversationStatus.Active),
                    rows.Count(r => r.Status == ConversationStatus.Escalated),
                    rows.Count(r => r.Status == ConversationStatus.Resolved),
                    scores.Count == 0 ? null : Math.Round(scores.Average(), 2),
                    rows.GroupBy(r => r.Category ?? "Uncategorised").Select(g => new CountItem(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList(),
                    rows.GroupBy(r => r.LatestSentiment?.ToString() ?? "Unknown").Select(g => new CountItem(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList()));
            })
            .WithSummary("Category and sentiment breakdown across conversations");

        return app;
    }
}
