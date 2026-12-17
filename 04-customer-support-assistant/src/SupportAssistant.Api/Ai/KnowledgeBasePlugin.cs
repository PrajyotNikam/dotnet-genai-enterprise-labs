using System.ComponentModel;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.SemanticKernel;
using SupportAssistant.Api.Data;

namespace SupportAssistant.Api.Ai;

/// <summary>Help-centre search exposed to the model as a tool, so answers follow company policy.</summary>
public sealed class KnowledgeBasePlugin(SupportDbContext db)
{
    [KernelFunction, Description("Searches the help-centre knowledge base for policies and troubleshooting steps. Call it before answering policy questions.")]
    public async Task<string> SearchKnowledgeBase(
        [Description("Keywords describing the customer's problem, e.g. 'refund damaged item'")] string query,
        CancellationToken cancellationToken = default)
    {
        var articles = await db.KnowledgeArticles.AsNoTracking().ToListAsync(cancellationToken);
        var matches = Rank(articles, query).Take(3).ToList();
        if (matches.Count == 0)
        {
            return "No matching help-centre article. Do not guess policy; offer to connect the customer with an agent.";
        }

        var result = new StringBuilder();
        foreach (var article in matches)
        {
            result.AppendLine($"### {article.Title} ({article.Category})");
            result.AppendLine(article.Content);
            result.AppendLine();
        }

        return result.ToString();
    }

    internal static IEnumerable<KnowledgeArticle> Rank(IEnumerable<KnowledgeArticle> articles, string query)
    {
        var terms = query
            .Split([' ', ',', '.', '?', '!', '\''], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 2)
            .Select(t => t.ToLowerInvariant())
            .Distinct()
            .ToList();

        return articles
            .Select(article =>
            {
                var haystack = $"{article.Title} {article.Keywords} {article.Category}".ToLowerInvariant();
                var body = article.Content.ToLowerInvariant();
                var score = terms.Sum(term => (haystack.Contains(term) ? 3 : 0) + (body.Contains(term) ? 1 : 0));
                return (article, score);
            })
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .Select(x => x.article);
    }
}
