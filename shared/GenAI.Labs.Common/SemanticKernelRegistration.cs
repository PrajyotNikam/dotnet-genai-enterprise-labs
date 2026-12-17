using System.Globalization;
using Azure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;

namespace GenAI.Labs.Common;

public static class SemanticKernelRegistration
{
    /// <summary>
    /// Registers a transient <see cref="Kernel"/> wired to an Azure OpenAI chat deployment.
    /// Returns the <see cref="IKernelBuilder"/> so callers can add plugins and filters.
    /// </summary>
    public static IKernelBuilder AddAzureOpenAIKernel(this IServiceCollection services, AzureOpenAIOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var kernelBuilder = services.AddKernel();
        if (options.UsesApiKey)
        {
            kernelBuilder.AddAzureOpenAIChatCompletion(options.ChatDeployment, options.Endpoint, options.ApiKey!);
        }
        else
        {
            kernelBuilder.AddAzureOpenAIChatCompletion(options.ChatDeployment, options.Endpoint, new DefaultAzureCredential());
        }

        return kernelBuilder;
    }
}

/// <summary>Reads token usage that Semantic Kernel's OpenAI connectors place in message metadata.</summary>
public static class SemanticKernelUsage
{
    public static (long InputTokens, long OutputTokens) Read(IReadOnlyDictionary<string, object?>? metadata)
    {
        if (metadata is null || !metadata.TryGetValue("Usage", out var usage) || usage is null)
        {
            return (0, 0);
        }

        return (ReadNumber(usage, "InputTokenCount"), ReadNumber(usage, "OutputTokenCount"));
    }

    private static long ReadNumber(object source, string propertyName)
    {
        var value = source.GetType().GetProperty(propertyName)?.GetValue(source);
        return value is null ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }
}
