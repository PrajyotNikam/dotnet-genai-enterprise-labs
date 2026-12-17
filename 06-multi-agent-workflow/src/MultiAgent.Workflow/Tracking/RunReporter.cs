using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GenAI.Labs.Common;
using MultiAgent.Workflow.Orchestration;

namespace MultiAgent.Workflow.Tracking;

/// <summary>Persists the report and an execution trace, and prints a run summary to the console.</summary>
public static partial class RunReporter
{
    private static readonly JsonSerializerOptions TraceOptions = new(LlmJson.Options) { WriteIndented = true };

    public static async Task<string> WriteAsync(WorkflowResult result, string outputRoot, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(outputRoot, $"{DateTimeOffset.Now:yyyyMMdd-HHmmss}-{Slug(result.Topic)}");
        Directory.CreateDirectory(folder);

        if (result.Succeeded)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "report.md"), result.Report, cancellationToken);
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "research-notes.md"), result.ResearchNotes, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "trace.json"), JsonSerializer.Serialize(result with { Report = "(see report.md)" }, TraceOptions), cancellationToken);
        return Path.GetFullPath(folder);
    }

    public static string Summarize(WorkflowResult result, string? outputFolder = null)
    {
        var text = new StringBuilder();
        text.AppendLine();
        text.AppendLine($"Topic      : {result.Topic}");
        text.AppendLine($"Status     : {(result.Succeeded ? "Succeeded" : "Failed: " + result.Error)}");
        text.AppendLine($"Iterations : {result.Iterations}    Duration: {result.DurationMs / 1000:0.0}s");
        text.AppendLine();
        text.AppendLine($"{"#",-3} {"Agent",-11} {"Step",-12} {"Try",3} {"Status",-10} {"ms",8} {"In tok",8} {"Out tok",8}");
        text.AppendLine(new string('-', 70));
        foreach (var step in result.Steps)
        {
            text.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{step.Sequence,-3} {step.Agent,-11} {step.Step,-12} {step.Attempt,3} {step.Status,-10} {step.DurationMs,8:0} {step.InputTokens,8} {step.OutputTokens,8}"));
            if (step.Error is not null)
            {
                text.AppendLine($"    ! {step.Error}");
            }
        }

        text.AppendLine(new string('-', 70));
        foreach (var usage in result.TokenUsage)
        {
            text.AppendLine($"{usage.Scope,-11} calls {usage.Calls,3}   input {usage.InputTokens,8}   output {usage.OutputTokens,8}");
        }

        text.AppendLine($"{"Total",-11} calls {result.TokenUsage.Sum(u => u.Calls),3}   input {result.TokenUsage.Sum(u => u.InputTokens),8}   output {result.TokenUsage.Sum(u => u.OutputTokens),8}");
        text.AppendLine($"Errors (failed attempts): {result.Steps.Count(s => s.Status == StepStatus.Failed)}");
        if (outputFolder is not null)
        {
            text.AppendLine($"Output     : {outputFolder}");
        }

        return text.ToString();
    }

    internal static string Slug(string topic)
    {
        var slug = NonAlphanumeric().Replace(topic.ToLowerInvariant(), "-").Trim('-');
        return slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();
}
