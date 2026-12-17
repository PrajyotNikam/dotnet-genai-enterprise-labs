# 05 · Natural Language to SQL Analytics Assistant

Business users ask *"Show monthly sales for the last 12 months"* and get a chart, a table, the SQL that
produced it and a short executive summary. Nothing runs against the database until the generated T-SQL
has been **parsed into an AST and proven to be a single read-only SELECT over allow-listed tables**. It then
runs under a least-privilege login, inside a rolled-back transaction, with a timeout and a row cap.

![stack](https://img.shields.io/badge/.NET-10-512BD4) ![sql](https://img.shields.io/badge/SQL%20Server-ScriptDom%20AST-cc2927) ![react](https://img.shields.io/badge/React%2019-Chart.js-61dafb) ![meai](https://img.shields.io/badge/Microsoft.Extensions.AI-Azure%20OpenAI-0f6cbd)

## What it does

| Requirement | Implementation |
|---|---|
| Ask in natural language | `POST /api/query` + React UI with sample questions and history |
| Convert to SQL | `SqlGenerator`: live schema (tables, columns, FKs) + table descriptions + business rules ("semantic layer") in the prompt, JSON output |
| Validate generated SQL | `SqlSafetyValidator` on **Microsoft.SqlServer.TransactSql.ScriptDom**: one statement, `SELECT` only, no `INTO`, allow-listed tables only, no cross-DB/linked servers, `OPENROWSET`/`OPENQUERY`/TVFs/`WAITFOR` blocked; CTEs supported |
| Execute read-only | `ReadOnlyQueryExecutor`: `db_datareader`-only login, `ApplicationIntent=ReadOnly`, transaction always rolled back, command timeout, max 500 rows |
| Self-correction | Validator rejections and SQL Server errors are fed back to the model (up to 3 attempts) |
| Charts and summaries | Model suggests a chart; `ChartSpecNormalizer` reconciles it with the real result (line for time series, bar/pie, KPI for single values). `ResultSummarizer` writes a 2–3 sentence summary with highlights |
| Observability | Attempts, query and total latency, tokens per request; `/api/usage` totals |

## Architecture

```mermaid
flowchart LR
    Q[Business question] --> G[SqlGenerator<br/>schema + rules → JSON]
    S[(Schema cache<br/>allow-listed tables)] --> G
    G --> V{ScriptDom AST<br/>validator}
    V -- rejected --> F[Feedback to model] --> G
    V -- safe SELECT --> X[ReadOnlyQueryExecutor<br/>reader login · rollback · timeout · row cap]
    X -- SQL error --> F
    X --> C[ChartSpecNormalizer]
    X --> R[ResultSummarizer]
    C --> UI[React + Chart.js]
    R --> UI
```

## Run it

```bash
cd 05-nl2sql-analytics-assistant
docker compose up -d
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "GenAiLabs!2026" -C -i /scripts/01-create-salesdemo.sql

cd src/Nl2Sql.Api
dotnet user-secrets set "AzureOpenAI:Endpoint" "https://<your-resource>.openai.azure.com/"
dotnet user-secrets set "AzureOpenAI:ChatDeployment" "<chat-deployment>"
dotnet run                                     # http://localhost:5050

cd ../nl2sql-ui && npm install && npm run dev  # http://localhost:5174
```

The SalesDemo database has about 400 customers, 24 products in 6 categories and 6,900 orders across 6 regions,
covering the 24 months up to today with growth and Q4 seasonality. The script also creates the `nl2sql_reader` login.

### Try

- *Show monthly sales for the last 12 months* (line chart)
- *Top 10 products by revenue this year* (bar chart)
- *What share of revenue comes from each product category?* (pie chart)
- *What was total revenue last month?* (KPI)
- *Delete all cancelled orders* (refused: the validator blocks it and the login couldn't run it anyway)

## Security layers

1. **Prompt rules**: SELECT only, listed tables only.
2. **AST validation**: comments, casing or stacked statements can't slip past a parser.
3. **Least privilege**: `db_datareader` plus `DENY EXECUTE`.
4. **Transaction rollback, timeout and row cap**: a bad query can't change data or run away.

## Tests

`tests/Nl2Sql.Tests` covers 20+ validator cases (DML/DDL, stacked statements, `INTO`, system tables, cross-database,
`OPENROWSET`, comment tricks, CTEs, configurable allow-list), chart normalisation and summary formatting. It also runs
the full **generate → validate → execute → self-correct** loop with a scripted `IChatClient`: unsafe SQL is never
executed, SQL errors are fed back, it gives up after the maximum number of attempts, and unanswerable questions are
handled.
