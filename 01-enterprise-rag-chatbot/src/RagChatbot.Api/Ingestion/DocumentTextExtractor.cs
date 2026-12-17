using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;
using Word = DocumentFormat.OpenXml.Wordprocessing;

namespace RagChatbot.Api.Ingestion;

public sealed record PageText(int PageNumber, string Text);

/// <summary>Extracts text per page so answers can cite the exact page they came from.</summary>
public static class DocumentTextExtractor
{
    public static IReadOnlyCollection<string> SupportedExtensions { get; } = [".pdf", ".docx", ".txt", ".md"];

    public static bool IsSupported(string fileName) =>
        SupportedExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<PageText> Extract(string fileName, Stream content)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
        {
            ".pdf" => ExtractPdf(content),
            ".docx" => ExtractWord(content),
            ".txt" or ".md" => ExtractPlainText(content),
            _ => throw new NotSupportedException(
                $"File type '{extension}' is not supported. Supported types: {string.Join(", ", SupportedExtensions)}."),
        };
    }

    private static List<PageText> ExtractPdf(Stream content)
    {
        var pages = new List<PageText>();
        using var pdf = PdfDocument.Open(content);
        foreach (var page in pdf.GetPages())
        {
            var text = string.Join(' ', page.GetWords().Select(word => word.Text));
            if (!string.IsNullOrWhiteSpace(text))
            {
                pages.Add(new PageText(page.Number, text));
            }
        }

        return pages;
    }

    private static List<PageText> ExtractWord(Stream content)
    {
        using var document = WordprocessingDocument.Open(content, false);
        var body = document.MainDocumentPart?.Document?.Body;
        if (body is null)
        {
            return [];
        }

        // Word files have no fixed pages; paragraphs (including table cells) are kept as one logical page.
        var paragraphs = body
            .Descendants<Word.Paragraph>()
            .Select(paragraph => paragraph.InnerText.Trim())
            .Where(text => text.Length > 0);

        var fullText = string.Join("\n\n", paragraphs);
        if (string.IsNullOrWhiteSpace(fullText))
        {
            return [];
        }

        return [new PageText(1, fullText)];
    }

    private static List<PageText> ExtractPlainText(Stream content)
    {
        using var reader = new StreamReader(content, leaveOpen: true);
        var text = reader.ReadToEnd();
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return [new PageText(1, text)];
    }
}
