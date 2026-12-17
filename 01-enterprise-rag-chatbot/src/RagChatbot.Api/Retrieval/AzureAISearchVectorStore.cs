using System.Text.Json.Serialization;
using Azure;
using Azure.Identity;
using Azure.Search.Documents;
using Azure.Search.Documents.Indexes;
using Azure.Search.Documents.Indexes.Models;
using Azure.Search.Documents.Models;
using RagChatbot.Api.Configuration;

namespace RagChatbot.Api.Retrieval;

/// <summary>
/// Azure AI Search implementation: HNSW vector index + BM25 full-text on the same index,
/// queried together (hybrid search, fused with Reciprocal Rank Fusion by the service).
/// </summary>
public sealed class AzureAISearchVectorStore : IVectorStore
{
    private const string VectorProfile = "rag-vector-profile";
    private const string HnswConfig = "rag-hnsw";

    private readonly SearchIndexClient _indexClient;
    private readonly SearchClient _searchClient;
    private readonly string _indexName;
    private readonly int _dimensions;
    private readonly ILogger<AzureAISearchVectorStore> _logger;

    public AzureAISearchVectorStore(VectorStoreOptions options, int dimensions, ILogger<AzureAISearchVectorStore> logger)
    {
        if (string.IsNullOrWhiteSpace(options.Endpoint))
        {
            throw new InvalidOperationException("Rag:VectorStore:Endpoint is required when Provider is AzureAISearch.");
        }

        var endpoint = new Uri(options.Endpoint);
        _indexClient = string.IsNullOrWhiteSpace(options.ApiKey)
            ? new SearchIndexClient(endpoint, new DefaultAzureCredential())
            : new SearchIndexClient(endpoint, new AzureKeyCredential(options.ApiKey));

        _indexName = options.IndexName;
        _searchClient = _indexClient.GetSearchClient(_indexName);
        _dimensions = dimensions;
        _logger = logger;
    }

    public async Task EnsureReadyAsync(CancellationToken cancellationToken)
    {
        var index = new SearchIndex(_indexName)
        {
            Fields =
            {
                new SimpleField("id", SearchFieldDataType.String) { IsKey = true, IsFilterable = true },
                new SimpleField("documentId", SearchFieldDataType.String) { IsFilterable = true },
                new SearchableField("fileName") { IsFilterable = true },
                new SimpleField("pageNumber", SearchFieldDataType.Int32) { IsFilterable = true },
                new SimpleField("chunkIndex", SearchFieldDataType.Int32) { IsSortable = true },
                new SearchableField("content"),
                new SearchField("contentVector", SearchFieldDataType.Collection(SearchFieldDataType.Single))
                {
                    IsSearchable = true,
                    VectorSearchDimensions = _dimensions,
                    VectorSearchProfileName = VectorProfile,
                },
            },
            VectorSearch = new VectorSearch
            {
                Profiles = { new VectorSearchProfile(VectorProfile, HnswConfig) },
                Algorithms = { new HnswAlgorithmConfiguration(HnswConfig) },
            },
        };

        await _indexClient.CreateOrUpdateIndexAsync(index, cancellationToken: cancellationToken);
        _logger.LogInformation("Azure AI Search index {Index} is ready", _indexName);
    }

    public async Task UpsertAsync(IReadOnlyList<ChunkRecord> chunks, CancellationToken cancellationToken)
    {
        var documents = chunks.Select(chunk => new IndexedChunk
        {
            Id = chunk.Id,
            DocumentId = chunk.DocumentId,
            FileName = chunk.FileName,
            PageNumber = chunk.PageNumber,
            ChunkIndex = chunk.ChunkIndex,
            Content = chunk.Content,
            ContentVector = chunk.Embedding.ToArray(),
        });

        await _searchClient.MergeOrUploadDocumentsAsync(documents, cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(
        string queryText,
        ReadOnlyMemory<float> queryVector,
        int top,
        IReadOnlyCollection<string>? documentIds,
        CancellationToken cancellationToken)
    {
        var options = new SearchOptions
        {
            Size = top,
            VectorSearch = new VectorSearchOptions
            {
                Queries =
                {
                    new VectorizedQuery(queryVector)
                    {
                        KNearestNeighborsCount = top * 3,
                        Fields = { "contentVector" },
                    },
                },
            },
        };

        foreach (var field in new[] { "id", "documentId", "fileName", "pageNumber", "chunkIndex", "content" })
        {
            options.Select.Add(field);
        }

        if (documentIds is { Count: > 0 })
        {
            options.Filter = $"search.in(documentId, '{string.Join(',', documentIds.Select(EscapeODataValue))}', ',')";
        }

        var response = await _searchClient.SearchAsync<IndexedChunk>(queryText, options, cancellationToken);

        var hits = new List<SearchHit>();
        await foreach (var result in response.Value.GetResultsAsync())
        {
            var doc = result.Document;
            hits.Add(new SearchHit(
                new ChunkRecord(doc.Id, doc.DocumentId, doc.FileName, doc.PageNumber, doc.ChunkIndex, doc.Content, ReadOnlyMemory<float>.Empty),
                result.Score ?? 0));
        }

        return hits;
    }

    public async Task DeleteDocumentAsync(string documentId, CancellationToken cancellationToken)
    {
        var options = new SearchOptions
        {
            Filter = $"documentId eq '{EscapeODataValue(documentId)}'",
            Size = 1000,
        };
        options.Select.Add("id");

        var response = await _searchClient.SearchAsync<IndexedChunk>("*", options, cancellationToken);
        var keys = new List<string>();
        await foreach (var result in response.Value.GetResultsAsync())
        {
            keys.Add(result.Document.Id);
        }

        if (keys.Count > 0)
        {
            await _searchClient.DeleteDocumentsAsync("id", keys, cancellationToken: cancellationToken);
        }
    }

    private static string EscapeODataValue(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private sealed class IndexedChunk
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("documentId")]
        public string DocumentId { get; set; } = string.Empty;

        [JsonPropertyName("fileName")]
        public string FileName { get; set; } = string.Empty;

        [JsonPropertyName("pageNumber")]
        public int PageNumber { get; set; }

        [JsonPropertyName("chunkIndex")]
        public int ChunkIndex { get; set; }

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;

        [JsonPropertyName("contentVector")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float[]? ContentVector { get; set; }
    }
}
