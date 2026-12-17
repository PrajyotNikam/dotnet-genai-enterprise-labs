import { useEffect, useState } from 'react';
import { ask, samples, type QueryResponse } from './api';
import ResultChart, { formatCell } from './ResultChart';

export default function App() {
  const [question, setQuestion] = useState('');
  const [examples, setExamples] = useState<string[]>([]);
  const [result, setResult] = useState<QueryResponse | null>(null);
  const [history, setHistory] = useState<string[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [showSql, setShowSql] = useState(true);

  useEffect(() => {
    samples().then(setExamples).catch(() => setExamples([]));
  }, []);

  async function run(text: string) {
    const trimmed = text.trim();
    if (!trimmed || loading) return;
    setQuestion(trimmed);
    setLoading(true);
    setError(null);
    try {
      const response = await ask(trimmed);
      setResult(response);
      setHistory((h) => [trimmed, ...h.filter((q) => q !== trimmed)].slice(0, 8));
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setLoading(false);
    }
  }

  return (
    <div className="page">
      <header>
        <h1>Ask your data</h1>
        <p className="muted">Natural language → validated, read-only T-SQL → charts and insights · Azure OpenAI + SQL Server</p>
      </header>

      <form
        className="ask"
        onSubmit={(e) => {
          e.preventDefault();
          run(question);
        }}
      >
        <input
          value={question}
          onChange={(e) => setQuestion(e.target.value)}
          placeholder="e.g. Show monthly sales for the last 12 months"
          maxLength={500}
        />
        <button disabled={loading || !question.trim()}>{loading ? 'Thinking…' : 'Ask'}</button>
      </form>

      <div className="chips">
        {examples.map((example) => (
          <button key={example} className="chip" onClick={() => run(example)} disabled={loading}>
            {example}
          </button>
        ))}
      </div>

      {error && <div className="error">{error}</div>}

      {result && !result.success && (
        <div className="card warning">
          <strong>No query was run.</strong>
          <p>{result.explanation}</p>
          {result.errors.length > 0 && (
            <ul>
              {result.errors.map((e, i) => (
                <li key={i}>{e}</li>
              ))}
            </ul>
          )}
        </div>
      )}

      {result && result.success && (
        <div className="results">
          <section className="card summary">
            <h2>{result.question}</h2>
            <p>{result.summary}</p>
            {result.highlights.length > 0 && (
              <ul>
                {result.highlights.map((h, i) => (
                  <li key={i}>{h}</li>
                ))}
              </ul>
            )}
            <p className="meta">
              {result.rows.length} rows{result.truncated ? ' (truncated)' : ''} · query {result.queryMs} ms · total{' '}
              {Math.round(result.totalMs)} ms · {result.inputTokens + result.outputTokens} tokens · {result.attempts}{' '}
              attempt{result.attempts > 1 ? 's' : ''}
            </p>
          </section>

          <section className="card">
            <ResultChart result={result} />
          </section>

          <section className="card">
            <div className="sql-header">
              <h3>Generated SQL</h3>
              <button className="link" onClick={() => setShowSql((s) => !s)}>
                {showSql ? 'Hide' : 'Show'}
              </button>
            </div>
            {showSql && <pre className="sql">{result.sql}</pre>}
            {result.explanation && <p className="muted">{result.explanation}</p>}
            {result.assumptions.length > 0 && (
              <p className="muted">Assumptions: {result.assumptions.join(' · ')}</p>
            )}
          </section>

          <section className="card table-card">
            <table>
              <thead>
                <tr>
                  {result.columns.map((c) => (
                    <th key={c.name} className={c.isNumeric ? 'num' : ''}>
                      {c.name}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {result.rows.slice(0, 200).map((row, i) => (
                  <tr key={i}>
                    {row.map((cell, j) => (
                      <td key={j} className={result.columns[j]?.isNumeric ? 'num' : ''}>
                        {formatCell(cell, result.columns[j]?.dataType)}
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </section>
        </div>
      )}

      {history.length > 1 && (
        <aside className="history">
          <span className="muted">Recent:</span>
          {history.slice(1).map((q) => (
            <button key={q} className="link" onClick={() => run(q)}>
              {q}
            </button>
          ))}
        </aside>
      )}
    </div>
  );
}
