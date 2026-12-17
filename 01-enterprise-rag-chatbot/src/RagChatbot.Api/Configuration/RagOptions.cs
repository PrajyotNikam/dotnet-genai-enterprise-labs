namespace RagChatbot.Api.Configuration;

public sealed class RagOptions
{
    public const string SectionName = "Rag";

    /// <summary>Maximum characters per chunk (roughly 4 characters per token).</summary>
    public int MaxChunkChars { get; set; } = 1500;

    /// <summary>Characters carried over from the previous chunk so context is not cut mid-thought.</summary>
    public int ChunkOverlapChars { get; set; } = 200;

    /// <summary>Number of chunks retrieved and sent to the model as grounding sources.</summary>
    public int TopK { get; set; } = 5;

    public int MaxUploadMegabytes { get; set; } = 25;

    public VectorStoreOptions VectorStore { get; set; } = new();
}

public sealed class VectorStoreOptions
{
    /// <summary><c>InMemory</c> (local demo) or <c>AzureAISearch</c> (production).</summary>
    public string Provider { get; set; } = "InMemory";

    public string? Endpoint { get; set; }

    /// <summary>Optional admin key. Leave empty to use Microsoft Entra ID.</summary>
    public string? ApiKey { get; set; }

    public string IndexName { get; set; } = "enterprise-documents";

    public bool UseAzureAISearch => string.Equals(Provider, "AzureAISearch", StringComparison.OrdinalIgnoreCase);
}
