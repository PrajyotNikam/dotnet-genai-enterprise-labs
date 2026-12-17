namespace GenAI.Labs.Common;

/// <summary>
/// Connection settings for an Azure OpenAI (or Azure AI Foundry) resource.
/// When <see cref="ApiKey"/> is empty the apps authenticate with <c>DefaultAzureCredential</c>
/// (managed identity in Azure, your developer login locally), which is the recommended enterprise setup.
/// </summary>
public sealed class AzureOpenAIOptions
{
    public const string SectionName = "AzureOpenAI";

    /// <summary>Resource endpoint, e.g. https://my-resource.openai.azure.com/</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Optional API key. Leave empty to use Microsoft Entra ID (DefaultAzureCredential).</summary>
    public string? ApiKey { get; set; }

    /// <summary>Name of the chat model deployment (e.g. a gpt-4.1-mini deployment).</summary>
    public string ChatDeployment { get; set; } = "gpt-4.1-mini";

    /// <summary>Name of the embedding model deployment.</summary>
    public string EmbeddingDeployment { get; set; } = "text-embedding-3-small";

    /// <summary>Vector size produced by <see cref="EmbeddingDeployment"/>.</summary>
    public int EmbeddingDimensions { get; set; } = 1536;

    public bool UsesApiKey => !string.IsNullOrWhiteSpace(ApiKey);

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Endpoint) || !Uri.TryCreate(Endpoint, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException(
                "AzureOpenAI:Endpoint is not configured. Run: dotnet user-secrets set \"AzureOpenAI:Endpoint\" \"https://<resource>.openai.azure.com/\"");
        }

        if (string.IsNullOrWhiteSpace(ChatDeployment))
        {
            throw new InvalidOperationException("AzureOpenAI:ChatDeployment is not configured.");
        }
    }
}
