using System.Globalization;
using SupportAssistant.Api.Ai;
using SupportAssistant.Api.Data;

namespace SupportAssistant.Api.Escalation;

public sealed class EscalationOptions
{
    public const string SectionName = "Escalation";

    internal static readonly string[] DefaultAlwaysEscalate = ["Fraud & Security", "Legal"];

    /// <summary>A single message at or below this score escalates immediately.</summary>
    public double SevereNegativeThreshold { get; set; } = -0.7;

    public int MaxConsecutiveNegativeTurns { get; set; } = 2;

    public int MaxCustomerTurnsWithoutResolution { get; set; } = 6;

    /// <summary>Categories always handled by a human. Empty = use the defaults.</summary>
    public string[] AlwaysEscalateCategories { get; set; } = [];

    public IReadOnlyCollection<string> EffectiveAlwaysEscalate =>
        AlwaysEscalateCategories.Length > 0 ? AlwaysEscalateCategories : DefaultAlwaysEscalate;
}

public sealed record EscalationDecision(bool ShouldEscalate, EscalationPriority Priority, string Reason)
{
    public static EscalationDecision None { get; } = new(false, EscalationPriority.Low, string.Empty);
}

/// <summary>Deterministic, auditable rules on top of the model's analysis. Order matters: most severe first.</summary>
public sealed class EscalationPolicy(EscalationOptions options)
{
    public EscalationDecision Evaluate(ConversationAnalysis analysis, int consecutiveNegativeTurns, int customerTurns)
    {
        if (options.EffectiveAlwaysEscalate.Contains(analysis.Category, StringComparer.OrdinalIgnoreCase))
        {
            return new EscalationDecision(true, EscalationPriority.Urgent, $"'{analysis.Category}' issues are always handled by a specialist.");
        }

        if (analysis.CustomerRequestedHuman)
        {
            return new EscalationDecision(true, EscalationPriority.High, "Customer asked to speak with a person.");
        }

        if (analysis.SentimentScore <= options.SevereNegativeThreshold)
        {
            return new EscalationDecision(
                true,
                EscalationPriority.High,
                $"Severely negative sentiment ({analysis.SentimentScore.ToString("0.00", CultureInfo.InvariantCulture)}).");
        }

        if (consecutiveNegativeTurns >= options.MaxConsecutiveNegativeTurns)
        {
            return new EscalationDecision(true, EscalationPriority.Medium, $"Customer has been negative for {consecutiveNegativeTurns} messages in a row.");
        }

        if (!analysis.IssueResolved && customerTurns >= options.MaxCustomerTurnsWithoutResolution)
        {
            return new EscalationDecision(true, EscalationPriority.Medium, $"Still unresolved after {customerTurns} customer messages.");
        }

        return EscalationDecision.None;
    }

    /// <summary>Running count of consecutive negative customer messages.</summary>
    public static int NextNegativeStreak(int current, ConversationAnalysis analysis) =>
        analysis.Sentiment == Sentiment.Negative ? current + 1 : 0;
}
