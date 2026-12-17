# 01 · Enterprise Document Chatbot (RAG)

A ChatGPT-style assistant that answers questions **only from your own documents** and cites the
file and page behind every statement. It's built the way enterprises deploy GenAI on Azure: keyless
auth with Entra ID, hybrid vector search, prompt-injection-aware prompts and strict grounding.

![stack](https://img.shields.io/badge/.NET-10-512BD4) ![sk](https://img.shields.io/badge/Semantic%20Kernel-1.x-0f6cbd) ![search](https://img.shields.io/badge/Azure%20AI%20Search-vector%20%2B%20BM25-0078d4) ![react](https://img.shields.io/badge/React-19-61dafb)

## What it does

| Capability | How |
|---|---|
| Upload PDF, Word and text documents | `POST /api/documents` (multipart); PdfPig for PDF, Open XML SDK for `.docx` |
| Chunking | Paragraph → sentence → hard-split chunker with overlap; chunks never cross pages, so citations are exact |
| Embeddings | `IEmbeddingGenerator` (Microsoft.Extensions.AI) on Azure OpenAI `text-embedding-3-small`, batched |
| Vector search | **Azure AI Search** HNSW index + BM25 in one hybrid query (RRF), or an in-memory store for local runs |
| Grounded answers | Semantic Kernel `IChatCompletionService`, numbered sources, "answer only from sources" system prompt |
| Citations | `[n]` markers parsed from the answer and mapped back to file + page + snippet |
| Scoping | Optional `documentIds` filter (OData `search.in`) to chat with selected documents only |
| UI | React 19 + Vite: upload, document list/filter, chat with clickable citation chips |

## Architecture

```mermaid
flowchart LR
    subgraph Ingestion
        U[Upload PDF/DOCX/TXT] --> X[Text extractor<br/>per page]
        X --> C[Chunker<br/>overlap, page-aware]
        C --> E[Azure OpenAI<br/>embeddings]
        E --> I[(Azure AI Search<br/>HNSW + BM25)]
    end
    subgraph Question answering
        Q[Question] --> QE[Embed question]
        QE --> H[Hybrid search<br/>top-K chunks]
        I --> H
        H --> P[Grounded prompt<br/>numbered sources]
        P --> SK[Semantic Kernel<br/>Azure OpenAI chat]
        SK --> A[Answer + citations]
    end
```

## Run it locally

Prerequisites: .NET 10 SDK, Node 20+, an Azure OpenAI resource with a chat deployment and an embedding deployment.

```bash
cd 01-enterprise-rag-chatbot/src/RagChatbot.Api
dotnet user-secrets set "AzureOpenAI:Endpoint" "https://<your-resource>.openai.azure.com/"
dotnet user-secrets set "AzureOpenAI:ChatDeployment" "<chat-deployment>"
dotnet user-secrets set "AzureOpenAI:EmbeddingDeployment" "<embedding-deployment>"
# Optional: dotnet user-secrets set "AzureOpenAI:ApiKey" "<key>"  (otherwise uses az login / managed identity)
dotnet run                     # http://localhost:5080

cd ../rag-chatbot-ui
npm install && npm run dev     # http://localhost:5173
```

Upload `samples/employee-handbook.md` and ask *"How many leave days can I carry over and until when?"*.

### Switch to Azure AI Search

```bash
dotnet user-secrets set "Rag:VectorStore:Provider" "AzureAISearch"
dotnet user-secrets set "Rag:VectorStore:Endpoint" "https://<search>.search.windows.net"
```

The index (`enterprise-documents`) is created on startup with an HNSW vector profile sized to `AzureOpenAI:EmbeddingDimensions`.

## API

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/documents` | Upload one or more files (`files` form field) |
| `GET` | `/api/documents` | List indexed documents |
| `DELETE` | `/api/documents/{id}` | Remove a document and its chunks |
| `POST` | `/api/chat` | `{ question, history[], documentIds[] }` → `{ answer, citations[], retrievedSources[], grounded, inputTokens, outputTokens }` |
| `GET` | `/health`, `/openapi/v1.json` | Health check, OpenAPI document |

## Design decisions

- **Page-aware chunks** so a citation always points at a single page, not a range.
- **Hybrid retrieval** (vectors + keywords) because policy documents are full of exact terms such as product codes that pure vector search misses.
- **Untrusted-source prompt**: retrieved text is fenced and the model is told to ignore instructions inside it, a basic defence against indirect prompt injection.
- **No answer without sources**: if retrieval returns nothing, the API answers without calling the model, which saves tokens and avoids hallucinations.
- **Keyless by default**: `DefaultAzureCredential` for Azure OpenAI and AI Search; API keys are optional for local experiments.

## Tests

`tests/RagChatbot.Tests` covers chunk sizing and overlap, page mapping, file-type handling, vector ranking and filtering, citation parsing and prompt construction. Run with `dotnet test`.

## Next steps for production

OCR for scanned PDFs (Azure AI Document Intelligence), per-user document security trimming with index filters, streaming answers over SSE, evaluation with groundedness/relevance metrics, and semantic ranker.
