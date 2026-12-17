using System.Text;
using RagChatbot.Api.Ingestion;

namespace RagChatbot.Tests;

public class DocumentTextExtractorTests
{
    [Theory]
    [InlineData("handbook.pdf", true)]
    [InlineData("Policy.DOCX", true)]
    [InlineData("notes.md", true)]
    [InlineData("readme.txt", true)]
    [InlineData("image.png", false)]
    [InlineData("legacy.doc", false)]
    public void Recognises_supported_file_types(string fileName, bool expected)
    {
        Assert.Equal(expected, DocumentTextExtractor.IsSupported(fileName));
    }

    [Fact]
    public void Extracts_plain_text_as_a_single_page()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("Line one.\n\nLine two."));

        var pages = DocumentTextExtractor.Extract("notes.txt", stream);

        var page = Assert.Single(pages);
        Assert.Equal(1, page.PageNumber);
        Assert.Contains("Line two.", page.Text);
    }

    [Fact]
    public void Empty_text_file_yields_no_pages()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("   "));

        Assert.Empty(DocumentTextExtractor.Extract("empty.md", stream));
    }

    [Fact]
    public void Unsupported_extension_throws()
    {
        using var stream = new MemoryStream([1, 2, 3]);

        Assert.Throws<NotSupportedException>(() => DocumentTextExtractor.Extract("photo.jpg", stream));
    }
}
