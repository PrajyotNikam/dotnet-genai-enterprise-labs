using System.ComponentModel;
using System.Text;

namespace MultiAgent.Workflow.Tools;

public sealed record KnowledgePassage(string Source, string Heading, string Text);

/// <summary>
/// Searchable corpus of internal markdown documents, exposed to the Research agent as a function tool.
/// In production this would be Azure AI Search or a Foundry knowledge source; the contract stays the same.
/// </summary>
public sealed class KnowledgeBaseTool(IReadOnlyList<KnowledgePassage> passages)
{
    public IReadOnlyList<KnowledgePassage> Passages { get; } = passages;

    public static KnowledgeBaseTool FromDirectory(string directory)
    {
        var passages = new List<KnowledgePassage>();
        if (Directory.Exists(directory))
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.md").Order(StringComparer.Ordinal))
            {
                passages.AddRange(Split(Path.GetFileName(file), File.ReadAllText(file)));
            }
        }

        return new KnowledgeBaseTool(passages);
    }

    internal static IEnumerable<KnowledgePassage> Split(string source, string markdown)
    {
        var heading = Path.GetFileNameWithoutExtension(source);
        var buffer = new StringBuilder();
        foreach (var line in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (buffer.ToString().Trim().Length > 0)
                {
                    yield return new KnowledgePassage(source, heading, buffer.ToString().Trim());
                }

                heading = line[3..].Trim();
                buffer.Clear();
            }
            else if (!line.StartsWith("# ", StringComparison.Ordinal))
            {
                buffer.AppendLine(line);
            }
        }

        if (buffer.ToString().Trim().Length > 0)
        {
            yield return new KnowledgePassage(source, heading, buffer.ToString().Trim());
        }
    }

    [Description("Searches internal research documents and returns the most relevant passages with their source file.")]
    public string Search(
        [Description("What to look for, in a few keywords")] string query,
        [Description("Maximum passages to return (1-6)")] int maxResults = 4)
    {
        var hits = Rank(query).Take(Math.Clamp(maxResults, 1, 6)).ToList();
        if (hits.Count == 0)
        {
            return "No internal documents matched. State this gap explicitly instead of guessing.";
        }

        var result = new StringBuilder();
        foreach (var passage in hits)
        {
            result.AppendLine($"[source: {passage.Source} › {passage.Heading}]");
            result.AppendLine(passage.Text);
            result.AppendLine();
        }

        return result.ToString().TrimEnd();
    }

    [Description("Lists the internal documents available to search.")]
    public string ListDocuments() =>
        string.Join('\n', Passages.GroupBy(p => p.Source).Select(g => $"{g.Key}: {string.Join("; ", g.Select(p => p.Heading))}"));

    internal IEnumerable<KnowledgePassage> Rank(string query)
    {
        var terms = query
            .ToLowerInvariant()
            .Split([' ', ',', '.', '?', '!', ';', ':', '(', ')', '"', '\'', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 3)
            .Distinct()
            .ToList();

        return Passages
            .Select(p =>
            {
                var heading = p.Heading.ToLowerInvariant();
                var text = p.Text.ToLowerInvariant();
                var score = terms.Sum(t => (heading.Contains(t) ? 3 : 0) + (text.Contains(t) ? 1 : 0));
                return (Passage: p, Score: score);
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Passage);
    }
}
