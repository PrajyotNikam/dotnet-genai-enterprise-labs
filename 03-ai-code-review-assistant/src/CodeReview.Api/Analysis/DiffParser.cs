using System.Globalization;
using System.Text.RegularExpressions;

namespace CodeReview.Api.Analysis;

public sealed record DiffLine(int NewLineNumber, string Text);

public sealed record FileDiff(string Path, bool IsNewFile, bool IsDeleted, IReadOnlyList<DiffLine> AddedLines, int RemovedLineCount)
{
    public bool IsCSharp => Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Parses unified diffs (git diff / GitHub PR .diff) into per-file added lines with new-file line numbers.</summary>
public static partial class DiffParser
{
    public static IReadOnlyList<FileDiff> Parse(string diff)
    {
        var files = new List<FileDiff>();
        var lines = diff.Replace("\r\n", "\n").Split('\n');

        string? path = null;
        var isNew = false;
        var isDeleted = false;
        var added = new List<DiffLine>();
        var removed = 0;
        var newLine = 0;
        var inHunk = false;

        void Flush()
        {
            if (path is not null)
            {
                files.Add(new FileDiff(path, isNew, isDeleted, added, removed));
            }

            path = null;
            isNew = isDeleted = inHunk = false;
            added = [];
            removed = 0;
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];

            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Flush();
                var marker = line.LastIndexOf(" b/", StringComparison.Ordinal);
                path = marker >= 0 ? line[(marker + 3)..] : line["diff --git ".Length..];
                continue;
            }

            var isHeaderPair = line.StartsWith("--- ", StringComparison.Ordinal) &&
                               i + 1 < lines.Length && lines[i + 1].StartsWith("+++ ", StringComparison.Ordinal);
            if (isHeaderPair)
            {
                if (inHunk)
                {
                    Flush(); // plain unified diff without "diff --git" separators
                }

                isNew = line[4..].Trim() == "/dev/null";
                var target = lines[i + 1][4..].Trim();
                isDeleted = target == "/dev/null";
                path = isDeleted ? StripPrefix(line[4..].Trim()) : StripPrefix(target);
                i++;
                continue;
            }

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                var match = HunkHeader().Match(line);
                newLine = match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
                inHunk = true;
                continue;
            }

            if (!inHunk || path is null)
            {
                continue;
            }

            if (line.StartsWith('+'))
            {
                added.Add(new DiffLine(newLine, line[1..]));
                newLine++;
            }
            else if (line.StartsWith('-'))
            {
                removed++;
            }
            else if (!line.StartsWith('\\'))
            {
                newLine++;
            }
        }

        Flush();
        return files;
    }

    private static string StripPrefix(string path) =>
        path.StartsWith("a/", StringComparison.Ordinal) || path.StartsWith("b/", StringComparison.Ordinal) ? path[2..] : path;

    [GeneratedRegex(@"^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@")]
    private static partial Regex HunkHeader();
}
