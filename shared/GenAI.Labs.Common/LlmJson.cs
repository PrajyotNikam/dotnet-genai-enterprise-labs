using System.Text.Json;
using System.Text.Json.Serialization;

namespace GenAI.Labs.Common;

/// <summary>
/// Defensive JSON parsing for model output: strips markdown code fences and surrounding prose
/// before deserializing, and never throws on malformed output when using <see cref="TryDeserialize{T}"/>.
/// </summary>
public static class LlmJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static string ExtractJson(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = trimmed.IndexOf('\n');
            var closingFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewLine >= 0 && closingFence > firstNewLine)
            {
                trimmed = trimmed[(firstNewLine + 1)..closingFence].Trim();
            }
        }

        var start = trimmed.IndexOfAny(['{', '[']);
        if (start < 0)
        {
            return trimmed;
        }

        var closing = trimmed[start] == '{' ? '}' : ']';
        var end = trimmed.LastIndexOf(closing);
        return end > start ? trimmed[start..(end + 1)] : trimmed[start..];
    }

    public static T? Deserialize<T>(string text) => JsonSerializer.Deserialize<T>(ExtractJson(text), Options);

    public static bool TryDeserialize<T>(string? text, out T? value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            value = Deserialize<T>(text);
            return value is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
