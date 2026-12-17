# 02 · AI Agent for Business Process Automation

An operations agent that takes natural-language requests (*"Refund Asha's cracked laptop and cancel
her monitor order"*), works out which back-office APIs to call, chains them with **function calling**,
and replies with a business-ready summary. **Sensitive actions are never executed autonomously.**
They are parked for a human supervisor and released only after approval.

![stack](https://img.shields.io/badge/.NET-10-512BD4) ![sk](https://img.shields.io/badge/Semantic%20Kernel-function%20calling-0f6cbd) ![hitl](https://img.shields.io/badge/guardrail-human%20in%20the%20loop-b42318)

## What it does

| Requirement | Implementation |
|---|---|
| Accept natural-language business requests | `POST /api/agent/chat` with per-session `ChatHistory` |
| Call APIs and execute predefined tools | Semantic Kernel plugins (`Customers`, `Orders`, `Communications`) wrapping a REST ERP client (`IHttpClientFactory` + standard resilience handler) |
| Retrieve customer / order information | `GetCustomer`, `FindCustomerByEmail`, `GetOrder`, `ListCustomerOrders` |
| Generate a business response | System prompt with a fixed structure: found / done / pending / next steps |
| Human approval for sensitive actions | `ApprovalFilter : IFunctionInvocationFilter` + policy + approval queue + approve/reject API |
| Auditability | `AuditFilter` records every tool call (args, outcome, latency) per session |

### Approval policy (configurable in `appsettings.json`)

- Refunds up to **50.00** run automatically; anything larger needs approval.
- `CancelOrder`, `UpdateShippingAddress` and `SendCustomerEmail` **always** need approval.
- An approval releases **only the exact call that was reviewed**: it is matched on a SHA-256 fingerprint of the function and its arguments, and the grant can be used once. A different amount or a second attempt is parked again.

## Architecture

```mermaid
sequenceDiagram
    actor Staff
    participant API as Agent API
    participant SK as Semantic Kernel<br/>(Azure OpenAI)
    participant F as Filters<br/>Audit → Approval
    participant ERP as ERP REST API
    actor Sup as Supervisor

    Staff->>API: "Refund 1,149 on SO-50001 and email her"
    API->>SK: chat history + tools (auto function calling)
    SK->>F: Orders.GetOrder(SO-50001)
    F->>ERP: GET /orders/SO-50001
    ERP-->>SK: order JSON
    SK->>F: Orders.IssueRefund(SO-50001, 1149)
    F-->>SK: PENDING_HUMAN_APPROVAL (APR-0001)
    SK-->>API: "Refund is awaiting approval APR-0001…"
    API-->>Staff: reply + tool calls + pending approvals
    Sup->>API: POST /api/approvals/APR-0001/approve
    API->>F: re-invoke exact call (grant consumed once)
    F->>ERP: POST /orders/SO-50001/refunds
    API->>API: system note appended to the session
```

## Run it

```bash
# Terminal 1: the stand-in ERP (customers, orders, refunds, e-mail outbox)
cd 02-business-process-agent/src/ProcessAgent.MockErp && dotnet run      # http://localhost:5100

# Terminal 2: the agent
cd 02-business-process-agent/src/ProcessAgent.Api
dotnet user-secrets set "AzureOpenAI:Endpoint" "https://<your-resource>.openai.azure.com/"
dotnet user-secrets set "AzureOpenAI:ChatDeployment" "<chat-deployment>"
dotnet run                                                                 # http://localhost:5090
```

Then step through `ProcessAgent.Api.http` (VS / VS Code REST Client / Rider). It walks through a lookup,
an auto-approved refund, a parked refund and cancellation, the supervisor approval and the audit trail.

## API

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/agent/chat` | `{ sessionId?, message }` → `{ reply, toolCalls[], pendingApprovals[], inputTokens, outputTokens }` |
| `GET` | `/api/approvals?status=Pending` | Supervisor queue |
| `POST` | `/api/approvals/{id}/approve` | `{ approver, comment }`: executes the parked call |
| `POST` | `/api/approvals/{id}/reject` | `{ approver, comment }`: the agent is told and offers alternatives |
| `GET` | `/api/sessions/{id}/audit` | Every tool call with arguments, outcome and latency |

## Tests

`tests/ProcessAgent.Tests` drives the **real Semantic Kernel filter pipeline** without a model by invoking
kernel functions directly. It covers auto-approval limits, parking, approval re-execution, single-use grants,
argument tampering (a different amount isn't released), rejection notes and fingerprint stability.

## Production notes

Persist approvals and sessions (SQL / Cosmos DB / Durable Functions for long waits), authenticate approvers
with Entra ID roles, push approval notifications to Teams, and add OpenTelemetry tracing on the filters.
