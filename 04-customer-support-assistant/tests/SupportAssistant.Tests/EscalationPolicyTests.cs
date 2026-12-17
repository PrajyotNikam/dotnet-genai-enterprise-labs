using SupportAssistant.Api.Ai;
using SupportAssistant.Api.Data;
using SupportAssistant.Api.Escalation;

namespace SupportAssistant.Tests;

public class EscalationPolicyTests
{
    private static readonly EscalationPolicy Policy = new(new EscalationOptions());

    private static ConversationAnalysis Analysis(
        string category = "Shipping",
        Sentiment sentiment = Sentiment.Neutral,
        double score = 0,
        bool wantsHuman = false,
        bool resolved = false) =>
        new()
        {
            Category = category,
            Sentiment = sentiment,
            SentimentScore = score,
            CustomerRequestedHuman = wantsHuman,
            IssueResolved = resolved,
        };

    [Fact]
    public void Calm_first_message_is_handled_by_the_bot()
    {
        var decision = Policy.Evaluate(Analysis(), consecutiveNegativeTurns: 0, customerTurns: 1);

        Assert.False(decision.ShouldEscalate);
    }

    [Fact]
    public void Asking_for_a_human_escalates_with_high_priority()
    {
        var decision = Policy.Evaluate(Analysis(wantsHuman: true), 0, 1);

        Assert.True(decision.ShouldEscalate);
        Assert.Equal(EscalationPriority.High, decision.Priority);
    }

    [Theory]
    [InlineData("Fraud & Security")]
    [InlineData("legal")]
    public void Sensitive_categories_escalate_as_urgent(string category)
    {
        var decision = Policy.Evaluate(Analysis(category: category), 0, 1);

        Assert.True(decision.ShouldEscalate);
        Assert.Equal(EscalationPriority.Urgent, decision.Priority);
    }

    [Fact]
    public void Severe_negative_sentiment_escalates_immediately()
    {
        var decision = Policy.Evaluate(Analysis(sentiment: Sentiment.Negative, score: -0.85), 1, 1);

        Assert.True(decision.ShouldEscalate);
        Assert.Contains("-0.85", decision.Reason);
    }

    [Fact]
    public void Mild_negativity_escalates_only_when_it_persists()
    {
        var mild = Analysis(sentiment: Sentiment.Negative, score: -0.4);

        Assert.False(Policy.Evaluate(mild, consecutiveNegativeTurns: 1, customerTurns: 1).ShouldEscalate);
        Assert.True(Policy.Evaluate(mild, consecutiveNegativeTurns: 2, customerTurns: 2).ShouldEscalate);
    }

    [Fact]
    public void Long_unresolved_conversations_escalate()
    {
        Assert.True(Policy.Evaluate(Analysis(), 0, customerTurns: 6).ShouldEscalate);
        Assert.False(Policy.Evaluate(Analysis(resolved: true), 0, customerTurns: 6).ShouldEscalate);
    }

    [Fact]
    public void Negative_streak_resets_on_non_negative_messages()
    {
        var streak = EscalationPolicy.NextNegativeStreak(0, Analysis(sentiment: Sentiment.Negative));
        streak = EscalationPolicy.NextNegativeStreak(streak, Analysis(sentiment: Sentiment.Negative));
        Assert.Equal(2, streak);

        Assert.Equal(0, EscalationPolicy.NextNegativeStreak(streak, Analysis(sentiment: Sentiment.Neutral)));
    }

    [Fact]
    public void Configured_categories_replace_the_defaults()
    {
        var policy = new EscalationPolicy(new EscalationOptions { AlwaysEscalateCategories = ["Billing"] });

        Assert.True(policy.Evaluate(Analysis(category: "Billing"), 0, 1).ShouldEscalate);
        Assert.False(policy.Evaluate(Analysis(category: "Legal"), 0, 1).ShouldEscalate);
    }
}
