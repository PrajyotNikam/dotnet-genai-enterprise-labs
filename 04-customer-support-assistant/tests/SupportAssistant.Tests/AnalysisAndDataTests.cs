using Microsoft.EntityFrameworkCore;
using SupportAssistant.Api.Ai;
using SupportAssistant.Api.Data;
using SupportAssistant.Api.Services;

namespace SupportAssistant.Tests;

public class ConversationAnalysisParsingTests
{
    [Fact]
    public void Parses_valid_model_json()
    {
        const string json = """
            {"category":"Returns & Refunds","sentiment":"Negative","sentimentScore":-0.55,"intent":"refund for damaged laptop",
             "customerRequestedHuman":false,"issueResolved":false,"summary":"Laptop arrived cracked.",
             "suggestedReplies":["I'm sorry about that.","Could you share a photo?","We'll arrange a free pickup."]}
            """;

        var analysis = ConversationAnalyzer.Parse(json);

        Assert.Equal("Returns & Refunds", analysis.Category);
        Assert.Equal(Sentiment.Negative, analysis.Sentiment);
        Assert.Equal(-0.55, analysis.SentimentScore);
        Assert.Equal(3, analysis.SuggestedReplies.Count);
    }

    [Fact]
    public void Normalises_category_case_and_unknown_categories()
    {
        Assert.Equal("Billing", ConversationAnalyzer.Parse("""{"category":"billing"}""").Category);
        Assert.Equal("Other", ConversationAnalyzer.Parse("""{"category":"Weather"}""").Category);
    }

    [Fact]
    public void Clamps_scores_and_limits_suggestions()
    {
        var analysis = ConversationAnalyzer.Parse("""{"sentimentScore":-7,"suggestedReplies":["a","","b","c","d"]}""");

        Assert.Equal(-1.0, analysis.SentimentScore);
        Assert.Equal(new[] { "a", "b", "c" }, analysis.SuggestedReplies);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Sorry, I can't help with that.")]
    public void Invalid_output_falls_back_to_a_neutral_analysis(string? output)
    {
        var analysis = ConversationAnalyzer.Parse(output);

        Assert.Equal("Other", analysis.Category);
        Assert.Equal(Sentiment.Neutral, analysis.Sentiment);
        Assert.False(analysis.CustomerRequestedHuman);
    }

    [Fact]
    public void Applying_analysis_updates_message_conversation_and_negative_streak()
    {
        var conversation = new Conversation { Id = Guid.NewGuid(), ConsecutiveNegativeTurns = 1 };
        var message = new Message { Id = Guid.NewGuid(), ConversationId = conversation.Id, Text = "Still broken!" };
        var analysis = new ConversationAnalysis
        {
            Category = "Technical Issue",
            Sentiment = Sentiment.Negative,
            SentimentScore = -0.6,
            Summary = "Device still faulty after restart.",
            SuggestedReplies = ["Let's book a warranty repair."],
        };

        SupportConversationService.ApplyAnalysis(conversation, message, analysis);

        Assert.Equal("Technical Issue", message.Category);
        Assert.Equal(Sentiment.Negative, conversation.LatestSentiment);
        Assert.Equal(2, conversation.ConsecutiveNegativeTurns);
        Assert.Equal(new[] { "Let's book a warranty repair." }, ConversationSummaryDto.From(conversation).SuggestedReplies);
    }
}

public class KnowledgeBaseTests
{
    [Theory]
    [InlineData("I want a refund for a damaged item", "Returns and refunds")]
    [InlineData("my parcel is late and tracking has not updated", "Delivery times and tracking")]
    [InlineData("I was charged twice", "Billing, invoices and double charges")]
    [InlineData("unauthorised orders were placed, I think I was hacked", "Suspicious activity and fraud")]
    public void Ranks_the_most_relevant_article_first(string query, string expectedTitle)
    {
        var top = KnowledgeBasePlugin.Rank(SeedData.KnowledgeArticles, query).First();

        Assert.Equal(expectedTitle, top.Title);
    }

    [Fact]
    public void Unrelated_queries_return_nothing()
    {
        Assert.Empty(KnowledgeBasePlugin.Rank(SeedData.KnowledgeArticles, "xyz qqq"));
    }

    [Fact]
    public async Task Seed_data_is_created_with_the_database()
    {
        var options = new DbContextOptionsBuilder<SupportDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new SupportDbContext(options);

        await db.Database.EnsureCreatedAsync();

        Assert.Equal(SeedData.KnowledgeArticles.Length, await db.KnowledgeArticles.CountAsync());
    }

    [Fact]
    public async Task Plugin_returns_policy_text_from_the_database()
    {
        var options = new DbContextOptionsBuilder<SupportDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new SupportDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var result = await new KnowledgeBasePlugin(db).SearchKnowledgeBase("return damaged item refund");

        Assert.Contains("30 days", result);
    }
}
