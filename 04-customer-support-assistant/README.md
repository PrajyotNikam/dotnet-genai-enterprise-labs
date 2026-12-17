# 04 · Intelligent Customer Support Assistant

A real-time support desk with a GenAI virtual agent ("Ava") and a live **agent dashboard**. Each customer
message is analysed in context: category, sentiment score, intent, whether the customer wants a human,
and whether the issue is resolved. Ava answers from the help-centre knowledge base. Deterministic
escalation rules decide when a person must take over, and agents get an AI summary and suggested replies.

![stack](https://img.shields.io/badge/.NET-10-512BD4) ![signalr](https://img.shields.io/badge/SignalR-real%20time-0f6cbd) ![ef](https://img.shields.io/badge/EF%20Core-SQL%20Server-cc2927) ![sk](https://img.shields.io/badge/Semantic%20Kernel-Azure%20OpenAI-0f6cbd)

## What it does

| Requirement | Implementation |
|---|---|
| Conversational customer support | SignalR hub (`/hubs/support`) and a customer chat page; Ava replies via Semantic Kernel |
| Understand conversation history | Full transcript (persisted in SQL Server) is sent to the analyzer and the last 20 turns to the responder |
| Categorise complaints | 10 categories (Shipping, Billing, Returns & Refunds, Fraud & Security…), normalised and validated |
| Sentiment analysis | Positive / Neutral / Negative plus a −1…+1 score per message and a running negative streak |
| Recommend responses | 2–3 suggested replies per turn for human agents; Ava's own reply is grounded through a `KnowledgeBase` tool |
| Escalate unresolved issues | `EscalationPolicy`: human requested, Fraud/Legal, severe negativity, persistent negativity, too many unresolved turns |
| Agent workflow | Dashboard with live list, priority, AI summary, one-click suggested replies, take-over and resolve |
| Persistence | EF Core 10 on SQL Server (`docker-compose.yml`), or InMemory for a zero-setup demo |

## Architecture

```mermaid
flowchart LR
    C[Customer browser] <-- SignalR --> H[SupportHub]
    A[Agent dashboard] <-- SignalR --> H
    H --> S[SupportConversationService]
    S --> DB[(SQL Server<br/>EF Core)]
    S --> AN[ConversationAnalyzer<br/>category · sentiment · intent · summary · suggestions]
    AN --> P{EscalationPolicy}
    P -- escalate --> N[Notify agents group<br/>priority + reason]
    P -- bot continues --> R[SupportResponder<br/>Semantic Kernel + KnowledgeBase tool]
    R --> DB
```

Once a conversation is escalated, or an agent sends a message, the bot stops replying and the human owns
the thread. The customer sees the hand-over in real time.

## Run it

```bash
cd 04-customer-support-assistant
docker compose up -d                                   # SQL Server 2022 on localhost:1433

cd src/SupportAssistant.Api
dotnet user-secrets set "AzureOpenAI:Endpoint" "https://<your-resource>.openai.azure.com/"
dotnet user-secrets set "AzureOpenAI:ChatDeployment" "<chat-deployment>"
dotnet run                                             # http://localhost:5060
# No Docker? dotnet run --launch-profile http-inmemory
```

Open `http://localhost:5060` (customer) and `http://localhost:5060/agent.html` (agent) side by side, then try:

1. *"My parcel hasn't moved for 4 days"*: Ava answers from the delivery policy.
2. *"This is ridiculous, it's the third time I'm asking!"*: sentiment drops and the conversation escalates.
3. *"Someone placed orders on my account"*: Fraud & Security goes straight to an agent as **Urgent**.

## API

| Endpoint | Purpose |
|---|---|
| Hub `StartConversation`, `SendCustomerMessage`, `JoinConversation` | Customer side |
| Hub `JoinAgentDashboard`, `SendAgentMessage`, `ResolveConversation` | Agent side |
| Hub events `messageAdded`, `conversationUpdated`, `conversationEscalated` | Server push |
| `GET /api/conversations?status=Escalated` | Dashboard list |
| `GET /api/conversations/{id}` | Conversation + transcript |
| `GET /api/analytics` | Totals, average sentiment, category and sentiment breakdown |

## Tests

`tests/SupportAssistant.Tests` covers every escalation rule (including ordering and config overrides), negative-streak
tracking, analysis parsing (normalisation, clamping, invalid output fallback), knowledge-base ranking, EF Core seeding
and the KB plugin against an in-memory database.
