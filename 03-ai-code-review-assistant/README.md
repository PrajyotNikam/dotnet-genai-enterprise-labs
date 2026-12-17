# 03 · AI-Powered Code Review Assistant

A reviewer for C# code and pull requests that combines **deterministic Roslyn analysis** with
**LLM reasoning**. Roslyn finds the precise, cheap issues: async void, sync-over-async, SQL injection,
swallowed exceptions and so on. Those findings go into the prompt, so the model can spend its tokens
on design, logic and security instead of re-discovering smells. It also writes **xUnit tests**, checks
that they compile syntactically, and explains code for different audiences.

![stack](https://img.shields.io/badge/.NET-10-512BD4) ![roslyn](https://img.shields.io/badge/Roslyn-syntax%20analysis-6a1b9a) ![meai](https://img.shields.io/badge/Microsoft.Extensions.AI-IChatClient-0f6cbd) ![xunit](https://img.shields.io/badge/xUnit-tests-2e7d32)

## What it does

| Requirement | Implementation |
|---|---|
| Upload C# source or Git diffs | `POST /api/review/upload` (`.cs`, `.diff`, `.patch`), `POST /api/review/code`, `POST /api/review/diff` |
| Detect bugs and code smells | `CodeSmellWalker` (Roslyn `CSharpSyntaxWalker`), 12 rules, plus compiler syntax diagnostics |
| Suggest refactoring | LLM review returns JSON findings (severity, category, line, fix) and a refactored version of the riskiest method |
| Generate unit tests | `POST /api/tests/generate`: xUnit file, syntax-validated with Roslyn, auto-repaired once with the compiler errors |
| Explain code | `POST /api/explain` with an audience (junior dev, architect, product owner) |
| GitHub integration | `POST /api/review/pull-request` fetches a PR as a diff via the GitHub REST API and can post the review as a PR comment |

### Built-in Roslyn rules

| Rule | Detects | | Rule | Detects |
|---|---|---|---|---|
| CR001 | `async void` (non event handler) | | CR007 | string `+=` inside loops |
| CR002 | `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` | | CR008 | deep nesting (else-if aware) |
| CR003 | empty `catch` | | CR009 | public mutable fields |
| CR004 | `throw ex;` (stack trace reset) | | CR010 | `new HttpClient()` per call |
| CR005 | long methods | | CR011 | `DateTime.Now` |
| CR006 | too many parameters | | CR012 | SQL built by concatenation or interpolation |

## Architecture

```mermaid
flowchart LR
    In[.cs file / diff / GitHub PR] --> P{Input}
    P -->|diff| D[DiffParser<br/>added lines + new line numbers]
    P -->|code| R
    D --> R[Roslyn StaticAnalyzer<br/>12 rules + syntax errors]
    R --> Pr[Grounded prompt<br/>line-numbered code + findings]
    Pr --> M[IChatClient<br/>Azure OpenAI, JSON mode]
    M --> J[LlmJson parser<br/>fence-tolerant, safe fallback]
    J --> Out[Report JSON / PR comment Markdown]
    M -. tests .-> V[Roslyn syntax check] -. errors .-> M
```

The `IChatClient` pipeline is composed with Microsoft.Extensions.AI middleware: Azure OpenAI → token-usage tracking → logging. Usage is exposed at `GET /api/usage`.

## Run it

```bash
cd 03-ai-code-review-assistant/src/CodeReview.Api
dotnet user-secrets set "AzureOpenAI:Endpoint" "https://<your-resource>.openai.azure.com/"
dotnet user-secrets set "AzureOpenAI:ChatDeployment" "<chat-deployment>"
dotnet user-secrets set "GitHub:Token" "<fine-grained PAT>"   # optional: private repos / posting comments
dotnet run                                                     # http://localhost:5070
```

Try `CodeReview.Api.http`. It reviews `samples/LegacyOrderService.cs`, which is deliberately full of
problems, and `samples/sample.diff`. `POST /api/analyze` runs Roslyn only, needs no Azure resources and
returns instantly.

### Use it in CI

Call `POST /api/review/pull-request` with `postComment: true` from a GitHub Actions job on `pull_request`
events to get an AI review comment on every PR.

## Tests

`tests/CodeReview.Tests` has 30+ tests for every Roslyn rule (positive and negative cases), the sample file,
diff parsing (multi-file, new and deleted files, line mapping), fence-tolerant JSON parsing with fallback,
PR-comment Markdown and prompt line numbering.
