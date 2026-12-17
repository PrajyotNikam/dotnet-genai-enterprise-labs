# .NET Generative AI Enterprise Labs

[![CI](https://github.com/PrajyotNikam/dotnet-genai-enterprise-labs/actions/workflows/ci.yml/badge.svg)](https://github.com/PrajyotNikam/dotnet-genai-enterprise-labs/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4) ![Azure OpenAI](https://img.shields.io/badge/Azure-OpenAI%20%7C%20AI%20Search%20%7C%20AI%20Foundry-0078d4) ![Semantic Kernel](https://img.shields.io/badge/Semantic%20Kernel-1.x-0f6cbd) ![Agent Framework](https://img.shields.io/badge/Microsoft%20Agent%20Framework-agents-0f6cbd) ![React](https://img.shields.io/badge/React-19-61dafb)

Six production-style projects that bring **Generative AI and Agentic AI** into the kind of enterprise
applications .NET teams build every day: secure document Q&A, back-office automation with human approval,
code review, customer support, self-service analytics and multi-agent workflows.

The projects deliberately go beyond calling a model. They show the engineering that makes GenAI safe to run
in production: grounding and citations, guardrails and approvals, AST validation of model output,
least-privilege data access, retries, telemetry, token accounting and automated tests that run without a model.

**Author:** Prajyot Nikam, Senior .NET Full-Stack Engineer (C#, ASP.NET Core, React/TypeScript, SQL Server, Azure)

## Projects

| # | Project | What it demonstrates | Key technologies |
|---|---|---|---|
| 01 | [Enterprise Document Chatbot (RAG)](01-enterprise-rag-chatbot) | Upload PDF/Word/text, hybrid vector search, answers with page-level citations | ASP.NET Core, Semantic Kernel, Azure OpenAI embeddings, **Azure AI Search**, React |
| 02 | [AI Agent for Business Process Automation](02-business-process-agent) | Natural-language requests → function calling over REST APIs; **human approval** for sensitive actions; audit trail | Semantic Kernel plugins and filters, Azure OpenAI, `IHttpClientFactory` + resilience |
| 03 | [AI-Powered Code Review Assistant](03-ai-code-review-assistant) | C# / diff / GitHub PR review, bug and smell detection, refactoring, **xUnit test generation**, code explanation | **Roslyn**, Microsoft.Extensions.AI, Azure OpenAI, GitHub REST API, xUnit |
| 04 | [Intelligent Customer Support Assistant](04-customer-support-assistant) | Real-time chat, history-aware categorisation and **sentiment analysis**, suggested replies, escalation to humans | ASP.NET Core, **SignalR**, Semantic Kernel, EF Core + **SQL Server** |
| 05 | [Natural Language to SQL Analytics](05-nl2sql-analytics-assistant) | Question → T-SQL → **AST validation** → read-only execution → charts and summary, with self-correction | Azure OpenAI, **ScriptDom**, SQL Server, React + **Chart.js** |
| 06 | [Multi-Agent AI Workflow](06-multi-agent-workflow) | Supervisor, Research, Analyst and Report agents; retries; execution, error and **token tracking** | **Microsoft Agent Framework**, Azure AI Foundry, Microsoft.Extensions.AI |

## Shared building blocks

[`shared/GenAI.Labs.Common`](shared/GenAI.Labs.Common) holds the plumbing every project reuses:

- `AiClientFactory`: Azure OpenAI `IChatClient` / `IEmbeddingGenerator` with **Entra ID (DefaultAzureCredential) by default**; API keys are optional.
- `AddAzureOpenAIKernel`: one-line Semantic Kernel registration.
- `UsageTrackingChatClient` + `TokenUsageLedger`: Microsoft.Extensions.AI middleware for per-feature or per-agent token accounting.
- `LlmJson`: tolerant parsing of model JSON (code fences, surrounding prose, never throws in `TryDeserialize`).

## Engineering practices shown

| Concern | Where |
|---|---|
| Grounding and citations | 01: numbered sources, citation mapping, "answer only from sources" |
| Prompt-injection awareness | 01: retrieved text treated as untrusted; 05: model output never trusted, AST-validated |
| Human in the loop | 02: approval filter, single-use grants bound to exact arguments; 04: escalation to agents |
| Least privilege | 05: `db_datareader` login, rolled-back transaction, row cap, timeout |
| Deterministic + AI hybrid | 03: Roslyn findings ground the LLM; 04: rule-based escalation on top of model analysis |
| Self-correction loops | 03: compiler errors fed back for generated tests; 05: validator and SQL errors fed back |
| Resilience | 02/03: standard resilience handler; 06: retries with backoff and per-step timeouts |
| Observability and cost | Token usage per request/agent, audit trails, execution traces |
| Testability | 100+ xUnit tests using scripted `IChatClient`s and the real SK filter pipeline, with no model or cloud dependency |

## Getting started

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/download), Node.js 20+ (React UIs),
Docker (SQL Server for 04 and 05), and an Azure OpenAI / Azure AI Foundry resource with a chat deployment
(plus an embedding deployment for 01).

```bash
git clone https://github.com/PrajyotNikam/dotnet-genai-enterprise-labs.git
cd dotnet-genai-enterprise-labs
dotnet build GenAI.Labs.slnx
dotnet test GenAI.Labs.slnx          # no Azure resources needed

# Try the multi-agent workflow offline:
dotnet run --project 06-multi-agent-workflow/src/MultiAgent.Workflow -- --demo
```

Each project folder has its own README with architecture diagrams, configuration and walkthroughs. Secrets are
read from `dotnet user-secrets` or environment variables; nothing sensitive is committed.

## Repository layout

```
GenAI.Labs.slnx                 # one solution, all projects
Directory.Build.props           # net10.0, nullable, analyzers
Directory.Packages.props        # central package management
shared/GenAI.Labs.Common        # AI client factory, SK registration, JSON + token tracking
01-…06-…/src, tests             # each lab: API/app, UI where relevant, xUnit tests
.github/workflows/ci.yml        # build + test .NET, build React UIs
```

## License

MIT
