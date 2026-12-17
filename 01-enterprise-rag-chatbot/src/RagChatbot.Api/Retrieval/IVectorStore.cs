namespace RagChatbot.Api.Retrieval;

public sealed record ChunkRecord(
    string Id,
    string DocumentId,
    string FileName,
    int PageNumber,
    int ChunkIndex,
    string Content,
    ReadOnlyMemory<float> Embedding);

public sealed record SearchHit(ChunkRecord Chunk, double Score);

/// <summary>Vector store abstraction so the same pipeline runs on Azure AI Search or in memory.</summary>
public interface IVectorStore
{
    Task EnsureReadyAsync(CancellationToken cancellationToken);

    Task UpsertAsync(IReadOnlyList<ChunkRecord> chunks, CancellationToken cancellationToken);

    /// <summary>Hybrid search: vector similarity plus keyword relevance on <paramref name="queryText"/>.</summary>
    Task<IReadOnlyList<SearchHit>> SearchAsync(
        string queryText,
        ReadOnlyMemory<float> queryVector,
        int top,
        IReadOnlyCollection<string>? documentIds,
        CancellationToken cancellationToken);

    Task DeleteDocumentAsync(string documentId, CancellationToken cancellationToken);
}
