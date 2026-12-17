using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.AzureOpenAI;
using SupportAssistant.Api.Data;

namespace SupportAssistant.Api.Ai;

/// <summary>Generates the virtual agent's reply, grounded in the knowledge base via automatic function calling.</summary>
public sealed class SupportResponder(Kernel kernel, SupportDbContext db)
{
    private const string PluginName = "KnowledgeBase";

    private const string SystemPrompt = """
        You are "Ava", the virtual support assistant for a consumer electronics retailer.
        - Be warm, concise (max 120 words) and specific. Acknowledge feelings when the customer is upset.
        - Use the KnowledgeBase tool for any policy, delivery, refund, billing or troubleshooting question.
          Only state policies that the tool returned. Never promise refunds, credits or exceptions yourself.
        - Ask one clarifying question when key details (such as an order number) are missing.
        - You cannot see orders or accounts. If the customer needs account changes, say a specialist will help.
        - Never ask for passwords, full card numbers or one-time codes.
        """;

    public async Task<string> GenerateReplyAsync(Conversation conversation, ConversationAnalysis analysis, CancellationToken cancellationToken)
    {
        if (!kernel.Plugins.Contains(PluginName))
        {
            kernel.Plugins.AddFromObject(new KnowledgeBasePlugin(db), PluginName);
        }

        var history = new ChatHistory(SystemPrompt);
        history.AddSystemMessage(
            $"Customer name: {conversation.CustomerName}. Detected category: {analysis.Category}. " +
            $"Sentiment: {analysis.Sentiment} ({analysis.SentimentScore:0.00}). Intent: {analysis.Intent}.");

        foreach (var message in conversation.Messages.OrderBy(m => m.SentAt).TakeLast(20))
        {
            switch (message.Sender)
            {
                case MessageSender.Customer:
                    history.AddUserMessage(message.Text);
                    break;
                case MessageSender.Bot:
                case MessageSender.Agent:
                    history.AddAssistantMessage(message.Text);
                    break;
            }
        }

        var settings = new AzureOpenAIPromptExecutionSettings
        {
            FunctionChoiceBehavior = FunctionChoiceBehavior.Auto(),
            Temperature = 0.3,
            MaxTokens = 400,
        };

        var chat = kernel.GetRequiredService<IChatCompletionService>();
        var reply = await chat.GetChatMessageContentAsync(history, settings, kernel, cancellationToken);
        var text = reply.Content?.Trim();
        return string.IsNullOrEmpty(text)
            ? "Thanks for your patience. I'm checking this for you; could you share your order number?"
            : text;
    }
}
