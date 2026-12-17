using GenAI.Labs.Common;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MultiAgent.Workflow.Agents;
using MultiAgent.Workflow.Configuration;
using MultiAgent.Workflow.Demo;
using MultiAgent.Workflow.Orchestration;
using MultiAgent.Workflow.Tools;
using MultiAgent.Workflow.Tracking;

const string DefaultTopic = "How should a mid-size insurer adopt generative AI for claims processing?";

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("""
        Multi-agent research workflow (Supervisor → Research ⇄ Analyst → Report)

        Usage:
          dotnet run -- [--demo] ["topic"]

          --demo    Run offline with a deterministic stand-in model (no Azure needed)
          topic     Research topic (default: generative AI for insurance claims)

        Configure Azure AI Foundry with user secrets:
          dotnet user-secrets set "AzureAIFoundry:Endpoint" "https://<resource>.openai.azure.com/"
          dotnet user-secrets set "AzureAIFoundry:DefaultDeployment" "<model deployment>"
        """);
    return 0;
}

var demo = args.Contains("--demo");
var topic = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? DefaultTopic;

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddUserSecrets<Program>(optional: true)
    .AddEnvironmentVariables()
    .Build();

var foundry = configuration.GetSection(FoundryOptions.SectionName).Get<FoundryOptions>() ?? new FoundryOptions();
var workflow = configuration.GetSection(WorkflowOptions.SectionName).Get<WorkflowOptions>() ?? new WorkflowOptions();

using var loggerFactory = LoggerFactory.Create(logging => logging
    .AddSimpleConsole(console =>
    {
        console.SingleLine = true;
        console.TimestampFormat = "HH:mm:ss ";
    })
    .SetMinimumLevel(LogLevel.Information)
    .AddFilter("Microsoft", LogLevel.Warning)
    .AddFilter("System", LogLevel.Warning));

var knowledgeBase = KnowledgeBaseTool.FromDirectory(Path.Combine(AppContext.BaseDirectory, "knowledge"));
var ledger = new TokenUsageLedger();

Func<string, IChatClient> clientFactory = demo
    ? agentName => new DemoChatClient(agentName, knowledgeBase)
    : agentName => AiClientFactory.CreateChatClient(foundry.ToAzureOpenAIOptions(), foundry.DeploymentFor(agentName));

var team = AgentTeam.Create(clientFactory, ledger, knowledgeBase);
var tracker = new ExecutionTracker();
var orchestrator = new SupervisorOrchestrator(team, tracker, ledger, workflow, loggerFactory.CreateLogger<SupervisorOrchestrator>());

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

Console.WriteLine($"{(demo ? "[demo mode] " : string.Empty)}Researching: {topic}");
var result = await orchestrator.RunAsync(topic, cancellation.Token);
var outputFolder = await RunReporter.WriteAsync(result, workflow.OutputDirectory, CancellationToken.None);

Console.WriteLine(RunReporter.Summarize(result, outputFolder));
if (result.Succeeded)
{
    Console.WriteLine(result.Report);
}

return result.Succeeded ? 0 : 1;
