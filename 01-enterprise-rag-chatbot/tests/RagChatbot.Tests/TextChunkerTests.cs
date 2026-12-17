using RagChatbot.Api.Ingestion;

namespace RagChatbot.Tests;

public class TextChunkerTests
{
    private static string Sentences(int count) =>
        string.Join(' ', Enumerable.Range(1, count).Select(i => $"Sentence number {i} explains policy clause {i} in detail."));

    [Fact]
    public void Short_text_produces_a_single_chunk()
    {
        var chunker = new TextChunker(maxChars: 500, overlapChars: 50);

        var chunks = chunker.Chunk([new PageText(1, "Employees receive 18 days of paid leave.")]);

        var chunk = Assert.Single(chunks);
        Assert.Equal("Employees receive 18 days of paid leave.", chunk.Text);
        Assert.Equal(1, chunk.PageNumber);
    }

    [Fact]
    public void Chunks_never_exceed_the_maximum_size()
    {
        var chunker = new TextChunker(maxChars: 300, overlapChars: 60);

        var chunks = chunker.Chunk([new PageText(1, Sentences(80))]);

        Assert.True(chunks.Count > 5);
        Assert.All(chunks, chunk => Assert.True(chunk.Text.Length <= 300, $"Chunk {chunk.Index} has {chunk.Text.Length} chars"));
    }

    [Fact]
    public void Consecutive_chunks_overlap()
    {
        var chunker = new TextChunker(maxChars: 300, overlapChars: 60);

        var chunks = chunker.Chunk([new PageText(1, Sentences(40))]);

        for (var i = 1; i < chunks.Count; i++)
        {
            var prefix = chunks[i].Text[..20];
            Assert.Contains(prefix, chunks[i - 1].Text);
        }
    }

    [Fact]
    public void Chunks_keep_their_page_numbers_and_sequential_indexes()
    {
        var chunker = new TextChunker(maxChars: 300, overlapChars: 0);

        var chunks = chunker.Chunk([new PageText(3, Sentences(10)), new PageText(4, Sentences(10))]);

        Assert.Contains(chunks, c => c.PageNumber == 3);
        Assert.Contains(chunks, c => c.PageNumber == 4);
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(c => c.Index));
    }

    [Fact]
    public void Very_long_words_are_hard_split()
    {
        var chunker = new TextChunker(maxChars: 200, overlapChars: 20);

        var chunks = chunker.Chunk([new PageText(1, new string('x', 1000))]);

        Assert.All(chunks, chunk => Assert.True(chunk.Text.Length <= 200));
        Assert.True(chunks.Count >= 5);
    }

    [Fact]
    public void Blank_pages_are_ignored()
    {
        var chunker = new TextChunker();

        Assert.Empty(chunker.Chunk([new PageText(1, "   \n\n  ")]));
    }

    [Theory]
    [InlineData(100, 10)]
    [InlineData(1000, 600)]
    [InlineData(1000, -1)]
    public void Invalid_settings_are_rejected(int maxChars, int overlap)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TextChunker(maxChars, overlap));
    }
}
