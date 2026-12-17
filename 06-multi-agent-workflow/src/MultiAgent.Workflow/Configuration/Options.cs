using GenAI.Labs.Common;

namespace MultiAgent.Workflow.Configuration;

/// <summary>Azure AI Foundry project connection. Models are deployed in the Foundry project and reached via its Azure OpenAI endpoint.</summary>
public sealed class FoundryOptions
{
    public const string SectionName = "AzureAIFoundry";

    /// <summary>e.g. https://my-foundry-resource.openai.azure.com/ (Foundry project → Models + endpoints).</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Optional key; leave empty to use Microsoft Entra ID (az login / managed identity).</summary>
    public string? ApiKey { get; set; }

    public string DefaultDeployment { get; set; } = "gpt-4.1-mini";

    /// <summary>Per-agent model routing, e.g. a larger model for the Reporter, a cheaper one for the Supervisor.</summary>
    public Dictionary<string, string> AgentDeployments { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string DeploymentFor(string agentName) =>
        AgentDeployments.TryGetValue(agentName, out var deployment) && !string.IsNullOrWhiteSpace(deployment)
            ? deployment
            : DefaultDeployment;

    public AzureOpenAIOptions ToAzureOpenAIOptions() => new()
    {
        Endpoint = Endpoint,
        ApiKey = ApiKey,
        ChatDeployment = DefaultDeployment,
    };
}

public sealed class WorkflowOptions
{
    public const string SectionName = "Workflow";

    /// <summary>Research → analysis rounds before the report is written regardless.</summary>
    public int MaxIterations { get; set; } = 2;

    /// <summary>Retries per agent step for transient failures (throttling, timeouts).</summary>
    public int MaxRetries { get; set; } = 2;

    public int StepTimeoutSeconds { get; set; } = 120;

    public int RetryBaseDelayMs { get; set; } = 500;

    public string OutputDirectory { get; set; } = "reports";
}
