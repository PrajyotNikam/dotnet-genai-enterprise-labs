using Azure;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.AI;

namespace GenAI.Labs.Common;

/// <summary>
/// Creates provider-agnostic <see cref="IChatClient"/> and <see cref="IEmbeddingGenerator{TInput,TEmbedding}"/>
/// instances (Microsoft.Extensions.AI) backed by Azure OpenAI.
/// </summary>
public static class AiClientFactory
{
    public static AzureOpenAIClient CreateAzureClient(AzureOpenAIOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var endpoint = new Uri(options.Endpoint);
        return options.UsesApiKey
            ? new AzureOpenAIClient(endpoint, new AzureKeyCredential(options.ApiKey!))
            : new AzureOpenAIClient(endpoint, new DefaultAzureCredential());
    }

    public static IChatClient CreateChatClient(AzureOpenAIOptions options, string? deploymentOverride = null) =>
        CreateAzureClient(options)
            .GetChatClient(string.IsNullOrWhiteSpace(deploymentOverride) ? options.ChatDeployment : deploymentOverride)
            .AsIChatClient();

    public static IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(AzureOpenAIOptions options) =>
        CreateAzureClient(options)
            .GetEmbeddingClient(options.EmbeddingDeployment)
            .AsIEmbeddingGenerator();
}
