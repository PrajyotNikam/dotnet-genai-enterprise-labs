using System.Collections.Concurrent;
using System.Text.Json;

namespace RagChatbot.Api.Retrieval;

public sealed record DocumentInfo(string Id, string FileName, int Pages, int Chunks, DateTimeOffset UploadedAt);

/// <summary>Registry of uploaded documents (the vector store only knows chunks).</summary>
public interface IDocumentCatalog
{
    Task AddAsync(DocumentInfo document, CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentInfo>> ListAsync(CancellationToken cancellationToken);

    Task<DocumentInfo?> GetAsync(string id, CancellationToken cancellationToken);

    Task RemoveAsync(string id, CancellationToken cancellationToken);
}

public sealed class InMemoryDocumentCatalog : IDocumentCatalog
{
    private readonly ConcurrentDictionary<string, DocumentInfo> _documents = new();

    public Task AddAsync(DocumentInfo document, CancellationToken cancellationToken)
    {
        _documents[document.Id] = document;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DocumentInfo>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DocumentInfo>>(_documents.Values.OrderByDescending(d => d.UploadedAt).ToList());

    public Task<DocumentInfo?> GetAsync(string id, CancellationToken cancellationToken) =>
        Task.FromResult(_documents.GetValueOrDefault(id));

    public Task RemoveAsync(string id, CancellationToken cancellationToken)
    {
        _documents.TryRemove(id, out _);
        return Task.CompletedTask;
    }
}

/// <summary>Persists the catalog to a JSON file so it survives restarts when chunks live in Azure AI Search.</summary>
public sealed class JsonFileDocumentCatalog(string filePath) : IDocumentCatalog
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task AddAsync(DocumentInfo document, CancellationToken cancellationToken) =>
        await MutateAsync(list => list.Add(document), cancellationToken);

    public async Task<IReadOnlyList<DocumentInfo>> ListAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return (await ReadAsync(cancellationToken)).OrderByDescending(d => d.UploadedAt).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DocumentInfo?> GetAsync(string id, CancellationToken cancellationToken) =>
        (await ListAsync(cancellationToken)).FirstOrDefault(d => d.Id == id);

    public async Task RemoveAsync(string id, CancellationToken cancellationToken) =>
        await MutateAsync(list => list.RemoveAll(d => d.Id == id), cancellationToken);

    private async Task MutateAsync(Action<List<DocumentInfo>> mutation, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var documents = await ReadAsync(cancellationToken);
            mutation(documents);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await using var stream = File.Create(filePath);
            await JsonSerializer.SerializeAsync(stream, documents, SerializerOptions, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<DocumentInfo>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return [];
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<List<DocumentInfo>>(stream, SerializerOptions, cancellationToken) ?? [];
    }
}
