# 06 · Multi-Agent AI Workflow

Four cooperating agents built on **Microsoft Agent Framework**: a **Supervisor** plans and reviews, a
**Research** agent gathers sourced facts with a tool, an **Analyst** evaluates them, and a **Report** agent
writes the executive deliverable. The orchestrator handles retries, timeouts and per-step tracking of
errors, latency and **token usage per agent**. It runs against Azure AI Foundry model deployments, or
fully offline with `--demo`.

![stack](https://img.shields.io/badge/.NET-10-512BD4) ![maf](https://img.shields.io/badge/Microsoft%20Agent%20Framework-ChatClientAgent-0f6cbd) ![foundry](https://img.shields.io/badge/Azure%20AI%20Foundry-model%20routing-0078d4)

## What it does

| Requirement | Implementation |
|---|---|
| Research agent gathers information | `ChatClientAgent` with `search_knowledge_base` / `list_documents` function tools (`AIFunctionFactory`) over internal documents; every bullet cites its source |
| Analyst agent evaluates | Structured JSON: key findings, risks, opportunities, gaps, confidence |
| Report agent generates the report | Markdown executive report (summary, findings, risks and mitigations, recommendations, open questions, sources) |
| Supervisor coordinates | Plans research questions and success criteria, reviews each analysis, and approves or sends the researcher back with feedback and new questions |
| Track execution | `ExecutionTracker`: every attempt with agent, step, status, duration, prompt/response size |
| Track errors | Failed attempts are recorded; transient errors are retried with exponential backoff; each step is time-boxed |
| Track token usage | `UsageTrackingChatClient` middleware per agent feeds a `TokenUsageLedger`; per-step token deltas are stored in the trace |
| Azure AI Foundry | Agents call model deployments in a Foundry project; `AgentDeployments` routes agents to different models (e.g. a larger model for the Reporter) |

## Architecture

```mermaid
flowchart TD
    T[Topic] --> S1[Supervisor<br/>plan: questions + success criteria]
    S1 --> R[Research agent<br/>tool: search_knowledge_base]
    R --> A[Analyst agent<br/>findings · risks · gaps · confidence]
    A --> S2{Supervisor review}
    S2 -- revise + new questions --> R
    S2 -- approve / budget reached --> W[Report agent<br/>executive Markdown]
    W --> O[(reports/…/report.md<br/>trace.json · research-notes.md)]
    subgraph Cross-cutting
        X[ExecutionTracker · retries · timeouts]
        U[Per-agent IChatClient pipeline<br/>usage tracking → Azure AI Foundry deployment]
    end
```

## Run it

```bash
cd 06-multi-agent-workflow/src/MultiAgent.Workflow

# Offline demo: no Azure needed (deterministic stand-in model, real knowledge base)
dotnet run -- --demo

# Azure AI Foundry
dotnet user-secrets set "AzureAIFoundry:Endpoint" "https://<foundry-resource>.openai.azure.com/"
dotnet user-secrets set "AzureAIFoundry:DefaultDeployment" "<model deployment>"
dotnet run -- "How should a mid-size insurer adopt generative AI for claims processing?"
```

Console summary layout (illustrative; timings and token counts vary per run):

```
#   Agent       Step         Try Status          ms   In tok  Out tok
----------------------------------------------------------------------
1   Supervisor  plan           1 Succeeded        2       93      116
2   Researcher  research-1     1 Succeeded        3      120      402
3   Analyst     analyze-1      1 Succeeded        1      533      229
4   Supervisor  review-1       1 Succeeded        0      157       64
5   Researcher  research-2     1 Succeeded        1       84      190
6   Analyst     analyze-2      1 Succeeded        0      711      221
7   Reporter    report         1 Succeeded        0      901      402
```

Each run writes `report.md`, `research-notes.md` and `trace.json` (plan, analysis, every step, token usage) to `reports/<timestamp>-<topic>/`.

## Tests

`tests/MultiAgent.Tests` drives the real Agent Framework agents with scripted `IChatClient`s: the approve path,
the supervisor revise loop (new questions and feedback reach the researcher), retry after a transient failure
(both attempts tracked), workflow failure after the retry budget, fallbacks for non-JSON model output, an
end-to-end demo run, and knowledge-base search.

## Production notes

Add OpenTelemetry (`UseOpenTelemetry()` on the chat client pipeline) to export spans to Application Insights,
persist traces, put Azure AI Search behind the research tool, and add an evaluation step (groundedness) before
the report is released.
