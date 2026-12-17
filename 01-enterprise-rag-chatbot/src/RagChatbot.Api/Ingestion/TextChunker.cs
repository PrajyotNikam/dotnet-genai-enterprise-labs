using System.Text;
using System.Text.RegularExpressions;

namespace RagChatbot.Api.Ingestion;

public sealed record TextChunk(int Index, int PageNumber, string Text);

/// <summary>
/// Paragraph- and sentence-aware chunker with overlap. Chunks never cross page boundaries,
/// so every chunk maps to a single citable page.
/// </summary>
public sealed partial class TextChunker
{
    private readonly int _maxChars;
    private readonly int _overlapChars;

    public TextChunker(int maxChars = 1500, int overlapChars = 200)
    {
        if (maxChars < 200)
        {
            throw new ArgumentOutOfRangeException(nameof(maxChars), "Chunks must be at least 200 characters.");
        }

        if (overlapChars < 0 || overlapChars >= maxChars / 2)
        {
            throw new ArgumentOutOfRangeException(nameof(overlapChars), "Overlap must be between 0 and half the chunk size.");
        }

        _maxChars = maxChars;
        _overlapChars = overlapChars;
    }

    public IReadOnlyList<TextChunk> Chunk(IEnumerable<PageText> pages)
    {
        var chunks = new List<TextChunk>();

        foreach (var page in pages)
        {
            var buffer = new StringBuilder();
            var hasNewContent = false;

            foreach (var unit in SplitIntoUnits(page.Text))
            {
                if (hasNewContent && buffer.Length + 1 + unit.Length > _maxChars)
                {
                    var text = buffer.ToString().Trim();
                    chunks.Add(new TextChunk(chunks.Count, page.PageNumber, text));
                    buffer.Clear().Append(TakeOverlap(text));
                    hasNewContent = false;
                }

                if (buffer.Length > 0)
                {
                    buffer.Append(' ');
                }

                buffer.Append(unit);
                hasNewContent = true;
            }

            if (hasNewContent)
            {
                chunks.Add(new TextChunk(chunks.Count, page.PageNumber, buffer.ToString().Trim()));
            }
        }

        return chunks;
    }

    /// <summary>Breaks text into paragraphs, then sentences, then hard slices so every unit fits in a chunk.</summary>
    private IEnumerable<string> SplitIntoUnits(string text)
    {
        // Leave room for the overlap prefix and the joining space.
        var limit = _maxChars - _overlapChars - 1;
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');

        foreach (var rawParagraph in ParagraphBreak().Split(normalized))
        {
            var paragraph = Whitespace().Replace(rawParagraph, " ").Trim();
            if (paragraph.Length == 0)
            {
                continue;
            }

            if (paragraph.Length <= limit)
            {
                yield return paragraph;
                continue;
            }

            foreach (var rawSentence in SentenceBreak().Split(paragraph))
            {
                var sentence = rawSentence.Trim();
                if (sentence.Length == 0)
                {
                    continue;
                }

                if (sentence.Length <= limit)
                {
                    yield return sentence;
                    continue;
                }

                for (var offset = 0; offset < sentence.Length; offset += limit)
                {
                    yield return sentence.Substring(offset, Math.Min(limit, sentence.Length - offset));
                }
            }
        }
    }

    private string TakeOverlap(string text)
    {
        if (_overlapChars == 0)
        {
            return string.Empty;
        }

        if (text.Length <= _overlapChars)
        {
            return text;
        }

        var tail = text[^_overlapChars..];
        var firstSpace = tail.IndexOf(' ');
        return firstSpace >= 0 && firstSpace < tail.Length - 1 ? tail[(firstSpace + 1)..] : tail;
    }

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex ParagraphBreak();

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
