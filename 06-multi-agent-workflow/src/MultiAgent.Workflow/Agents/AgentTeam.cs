using GenAI.Labs.Common;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using MultiAgent.Workflow.Tools;

namespace MultiAgent.Workflow.Agents;

/// <summary>An Agent Framework agent plus the name used for routing, tracking and token accounting.</summary>
public sealed record NamedAgent(string Name, AIAgent Agent);

public sealed record AgentTeam(NamedAgent Supervisor, NamedAgent Researcher, NamedAgent Analyst, NamedAgent Reporter)
{
    public const string SupervisorName = "Supervisor";
    public const string ResearcherName = "Researcher";
    public const string AnalystName = "Analyst";
    public const string ReporterName = "Reporter";

    public static IReadOnlyList<string> AgentNames { get; } = [SupervisorName, ResearcherName, AnalystName, ReporterName];

    /// <summary>
    /// Builds the four agents on Microsoft Agent Framework (<see cref="ChatClientAgent"/>). Each agent gets its own
    /// <see cref="IChatClient"/> pipeline so it can use a different model deployment and its tokens are tracked separately.
    /// </summary>
    public static AgentTeam Create(Func<string, IChatClient> clientFactory, TokenUsageLedger ledger, KnowledgeBaseTool knowledgeBase)
    {
        NamedAgent Build(string name, string instructions, IList<AITool>? tools = null)
        {
            var client = clientFactory(name).WithUsageTracking(ledger, name);
            if (tools is { Count: > 0 })
            {
                client = client.AsBuilder().UseFunctionInvocation().Build();
            }

            var agent = new ChatClientAgent(client, instructions: instructions, name: name, tools: tools);
            return new NamedAgent(name, agent);
        }

        IList<AITool> researchTools =
        [
            AIFunctionFactory.Create(knowledgeBase.Search, name: "search_knowledge_base", description: "Searches internal research documents and returns relevant passages with sources."),
            AIFunctionFactory.Create(knowledgeBase.ListDocuments, name: "list_documents", description: "Lists the internal documents available to search."),
        ];

        return new AgentTeam(
            Build(SupervisorName, AgentPrompts.Supervisor),
            Build(ResearcherName, AgentPrompts.Researcher, researchTools),
            Build(AnalystName, AgentPrompts.Analyst),
            Build(ReporterName, AgentPrompts.Reporter));
    }
}
