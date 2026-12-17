using RagChatbot.Api.Chat;
using RagChatbot.Api.Retrieval;

namespace RagChatbot.Tests;

public class InMemoryVectorStoreTests
{
    private static ChunkRecord Chunk(string id, string documentId, string content, params float[] vector) =>
        new(id, documentId, $"{documentId}.pdf", 1, 0, content, vector);

    [Fact]
    public async Task Search_ranks_the_most_similar_chunk_first()
    {
        var store = new InMemoryVectorStore();
        await store.UpsertAsync(
        [
            Chunk("a", "doc1", "Paid leave policy", 1f, 0f, 0f),
            Chunk("b", "doc1", "Travel expenses", 0f, 1f, 0f),
            Chunk("c", "doc2", "Security rules", 0f, 0f, 1f),
        ], CancellationToken.None);

        var hits = await store.SearchAsync("leave", new float[] { 0.9f, 0.1f, 0f }, top: 2, documentIds: null, CancellationToken.None);

        Assert.Equal(2, hits.Count);
        Assert.Equal("a", hits[0].Chunk.Id);
    }

    [Fact]
    public async Task Search_can_be_filtered_by_document()
    {
        var store = new InMemoryVectorStore();
        await store.UpsertAsync(
        [
            Chunk("a", "doc1", "Paid leave policy", 1f, 0f),
            Chunk("b", "doc2", "Paid leave in another handbook", 1f, 0f),
        ], CancellationToken.None);

        var hits = await store.SearchAsync("leave", new float[] { 1f, 0f }, top: 5, documentIds: ["doc2"], CancellationToken.None);

        var hit = Assert.Single(hits);
        Assert.Equal("doc2", hit.Chunk.DocumentId);
    }

    [Fact]
    public async Task Deleting_a_document_removes_all_of_its_chunks()
    {
        var store = new InMemoryVectorStore();
        await store.UpsertAsync(
        [
            Chunk("a", "doc1", "one", 1f, 0f),
            Chunk("b", "doc1", "two", 0f, 1f),
            Chunk("c", "doc2", "three", 1f, 1f),
        ], CancellationToken.None);

        await store.DeleteDocumentAsync("doc1", CancellationToken.None);

        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Cosine_similarity_handles_identical_orthogonal_and_mismatched_vectors()
    {
        Assert.Equal(1.0, InMemoryVectorStore.CosineSimilarity([1f, 2f, 3f], [1f, 2f, 3f]), precision: 5);
        Assert.Equal(0.0, InMemoryVectorStore.CosineSimilarity([1f, 0f], [0f, 1f]), precision: 5);
        Assert.Equal(0.0, InMemoryVectorStore.CosineSimilarity([1f, 0f], [1f, 0f, 0f]));
    }
}

public class CitationParserTests
{
    [Theory]
    [InlineData("Leave is 18 days [1]. Carry-over is 5 days [3][2].", new[] { 1, 2, 3 })]
    [InlineData("See [1, 4] and again [4].", new[] { 1, 4 })]
    [InlineData("No citations here.", new int[0])]
    public void Extracts_distinct_sorted_source_numbers(string answer, int[] expected)
    {
        Assert.Equal(expected, CitationParser.ExtractNumbers(answer));
    }

    [Fact]
    public void Grounded_prompt_numbers_sources_and_includes_the_question()
    {
        var hits = new List<SearchHit>
        {
            new(new ChunkRecord("x_0", "x", "handbook.pdf", 7, 0, "Employees receive 18 days.", ReadOnlyMemory<float>.Empty), 0.9),
        };

        var prompt = RagChatService.BuildGroundedPrompt("How many leave days?", hits);

        Assert.Contains("[1] handbook.pdf, page 7", prompt);
        Assert.Contains("Employees receive 18 days.", prompt);
        Assert.Contains("Question: How many leave days?", prompt);
    }
}
