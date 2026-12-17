using System.Globalization;
using System.Text.RegularExpressions;

namespace RagChatbot.Api.Chat;

/// <summary>Finds source references such as [1], [2][3] or [1, 4] in a model answer.</summary>
public static partial class CitationParser
{
    public static IReadOnlyList<int> ExtractNumbers(string answer)
    {
        if (string.IsNullOrEmpty(answer))
        {
            return [];
        }

        return CitationPattern()
            .Matches(answer)
            .SelectMany(match => match.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(value => int.Parse(value, CultureInfo.InvariantCulture))
            .Distinct()
            .Order()
            .ToList();
    }

    [GeneratedRegex(@"\[(\d{1,3}(?:\s*,\s*\d{1,3})*)\]")]
    private static partial Regex CitationPattern();
}
