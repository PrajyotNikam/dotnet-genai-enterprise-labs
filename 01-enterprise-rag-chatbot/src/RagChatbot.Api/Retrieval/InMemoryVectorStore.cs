using System.Collections.Concurrent;

namespace RagChatbot.Api.Retrieval;

/// <summary>
/// Zero-infrastructure vector store for local development and tests.
/// Scores with cosine similarity blended with a small keyword-overlap boost (a simple hybrid search).
/// </summary>
public sealed class InMemoryVectorStore : IVectorStore
{
    private const double VectorWeight = 0.85;
    private const double KeywordWeight = 0.15;

    private readonly ConcurrentDictionary<string, ChunkRecord> _chunks = new();

    public int Count => _chunks.Count;

    public Task EnsureReadyAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task UpsertAsync(IReadOnlyList<ChunkRecord> chunks, CancellationToken cancellationToken)
    {
        foreach (var chunk in chunks)
        {
            _chunks[chunk.Id] = chunk;
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SearchHit>> SearchAsync(
        string queryText,
        ReadOnlyMemory<float> queryVector,
        int top,
        IReadOnlyCollection<string>? documentIds,
        CancellationToken cancellationToken)
    {
        var terms = Tokenize(queryText);
        var filterByDocument = documentIds is { Count: > 0 };

        IReadOnlyList<SearchHit> hits = _chunks.Values
            .Where(chunk => !filterByDocument || documentIds!.Contains(chunk.DocumentId))
            .Select(chunk => new SearchHit(chunk, Score(chunk, queryVector, terms)))
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => hit.Chunk.ChunkIndex)
            .Take(top)
            .ToList();

        return Task.FromResult(hits);
    }

    public Task DeleteDocumentAsync(string documentId, CancellationToken cancellationToken)
    {
        foreach (var key in _chunks.Where(pair => pair.Value.DocumentId == documentId).Select(pair => pair.Key).ToList())
        {
            _chunks.TryRemove(key, out _);
        }

        return Task.CompletedTask;
    }

    internal static double CosineSimilarity(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        if (left.Length == 0 || left.Length != right.Length)
        {
            return 0;
        }

        double dot = 0, leftNorm = 0, rightNorm = 0;
        for (var i = 0; i < left.Length; i++)
        {
            dot += left[i] * right[i];
            leftNorm += left[i] * left[i];
            rightNorm += right[i] * right[i];
        }

        return leftNorm == 0 || rightNorm == 0 ? 0 : dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm));
    }

    private static double Score(ChunkRecord chunk, ReadOnlyMemory<float> queryVector, HashSet<string> terms)
    {
        var vectorScore = CosineSimilarity(chunk.Embedding.Span, queryVector.Span);
        if (terms.Count == 0)
        {
            return vectorScore;
        }

        var chunkTerms = Tokenize(chunk.Content);
        var keywordScore = terms.Count(chunkTerms.Contains) / (double)terms.Count;
        return (VectorWeight * vectorScore) + (KeywordWeight * keywordScore);
    }

    private static HashSet<string> Tokenize(string text) =>
        text.Split([' ', '\n', '\t', ',', '.', ';', ':', '?', '!', '(', ')', '"', '\''], StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length > 2)
            .Select(token => token.ToLowerInvariant())
            .ToHashSet();
}
