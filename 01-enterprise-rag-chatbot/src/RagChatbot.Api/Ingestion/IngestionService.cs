using Microsoft.Extensions.AI;
using RagChatbot.Api.Retrieval;

namespace RagChatbot.Api.Ingestion;

public sealed class DocumentIngestionException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Extract → chunk → embed (batched) → index → register in the catalog.</summary>
public sealed class IngestionService(
    TextChunker chunker,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IVectorStore vectorStore,
    IDocumentCatalog catalog,
    ILogger<IngestionService> logger)
{
    private const int EmbeddingBatchSize = 16;

    public async Task<DocumentInfo> IngestAsync(string fileName, Stream content, CancellationToken cancellationToken)
    {
        var safeName = Path.GetFileName(fileName);

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;

        IReadOnlyList<PageText> pages;
        try
        {
            pages = DocumentTextExtractor.Extract(safeName, buffer);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DocumentIngestionException($"Could not read '{safeName}': {ex.Message}", ex);
        }

        var chunks = chunker.Chunk(pages);
        if (chunks.Count == 0)
        {
            throw new DocumentIngestionException(
                $"'{safeName}' has no extractable text. Scanned PDFs need OCR (for example Azure AI Document Intelligence) before indexing.");
        }

        var documentId = Guid.NewGuid().ToString("N");
        var records = new List<ChunkRecord>(chunks.Count);

        foreach (var batch in chunks.Chunk(EmbeddingBatchSize))
        {
            var embeddings = await embeddingGenerator.GenerateAsync(
                batch.Select(chunk => chunk.Text), cancellationToken: cancellationToken);

            for (var i = 0; i < batch.Length; i++)
            {
                var chunk = batch[i];
                records.Add(new ChunkRecord(
                    Id: $"{documentId}_{chunk.Index}",
                    DocumentId: documentId,
                    FileName: safeName,
                    PageNumber: chunk.PageNumber,
                    ChunkIndex: chunk.Index,
                    Content: chunk.Text,
                    Embedding: embeddings[i].Vector));
            }
        }

        await vectorStore.UpsertAsync(records, cancellationToken);

        var info = new DocumentInfo(documentId, safeName, pages.Count, chunks.Count, DateTimeOffset.UtcNow);
        await catalog.AddAsync(info, cancellationToken);

        logger.LogInformation(
            "Indexed {FileName} as {DocumentId}: {Pages} pages, {Chunks} chunks",
            safeName, documentId, pages.Count, chunks.Count);

        return info;
    }

    public async Task<bool> DeleteAsync(string documentId, CancellationToken cancellationToken)
    {
        var existing = await catalog.GetAsync(documentId, cancellationToken);
        if (existing is null)
        {
            return false;
        }

        await vectorStore.DeleteDocumentAsync(documentId, cancellationToken);
        await catalog.RemoveAsync(documentId, cancellationToken);
        return true;
    }
}
