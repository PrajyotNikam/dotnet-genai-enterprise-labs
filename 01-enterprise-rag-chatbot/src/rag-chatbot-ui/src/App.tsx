import { useEffect, useRef, useState } from 'react';
import { api, type AskResponse, type ChatTurn, type Citation, type DocumentInfo } from './api';

interface Message {
  role: 'user' | 'assistant';
  content: string;
  response?: AskResponse;
  error?: boolean;
}

const ACCEPTED = '.pdf,.docx,.txt,.md';

export default function App() {
  const [documents, setDocuments] = useState<DocumentInfo[]>([]);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [messages, setMessages] = useState<Message[]>([]);
  const [question, setQuestion] = useState('');
  const [busy, setBusy] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const fileInput = useRef<HTMLInputElement>(null);
  const endOfChat = useRef<HTMLDivElement>(null);

  useEffect(() => {
    api.listDocuments().then(setDocuments).catch((e: Error) => setNotice(e.message));
  }, []);

  useEffect(() => {
    endOfChat.current?.scrollIntoView({ behavior: 'smooth' });
  }, [messages]);

  async function upload(files: FileList | null) {
    if (!files || files.length === 0) return;
    setUploading(true);
    setNotice(null);
    try {
      const result = await api.upload(Array.from(files));
      setDocuments(await api.listDocuments());
      const failed = result.errors.map((e) => `${e.file}: ${e.error}`);
      setNotice(
        failed.length > 0
          ? `Indexed ${result.documents.length} file(s). Skipped — ${failed.join('; ')}`
          : `Indexed ${result.documents.length} file(s).`,
      );
    } catch (e) {
      setNotice((e as Error).message);
    } finally {
      setUploading(false);
      if (fileInput.current) fileInput.current.value = '';
    }
  }

  async function remove(id: string) {
    await api.remove(id);
    setDocuments((docs) => docs.filter((d) => d.id !== id));
    setSelected((current) => {
      const next = new Set(current);
      next.delete(id);
      return next;
    });
  }

  function toggle(id: string) {
    setSelected((current) => {
      const next = new Set(current);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  async function ask(event: React.FormEvent) {
    event.preventDefault();
    const text = question.trim();
    if (!text || busy) return;

    const history: ChatTurn[] = messages
      .filter((m) => !m.error)
      .map((m) => ({ role: m.role, content: m.content }));

    setMessages((current) => [...current, { role: 'user', content: text }]);
    setQuestion('');
    setBusy(true);
    try {
      const response = await api.ask(text, history, Array.from(selected));
      setMessages((current) => [...current, { role: 'assistant', content: response.answer, response }]);
    } catch (e) {
      setMessages((current) => [...current, { role: 'assistant', content: (e as Error).message, error: true }]);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="layout">
      <aside className="sidebar">
        <h1>Document Chatbot</h1>
        <p className="muted">RAG on Azure OpenAI · Semantic Kernel · Azure AI Search</p>

        <button className="primary" disabled={uploading} onClick={() => fileInput.current?.click()}>
          {uploading ? 'Indexing…' : 'Upload documents'}
        </button>
        <input
          ref={fileInput}
          type="file"
          multiple
          accept={ACCEPTED}
          hidden
          onChange={(e) => upload(e.target.files)}
        />
        <p className="hint">PDF, Word (.docx), .txt or .md</p>
        {notice && <p className="notice">{notice}</p>}

        <h2>Knowledge base</h2>
        {documents.length === 0 && <p className="muted">No documents yet.</p>}
        <ul className="documents">
          {documents.map((doc) => (
            <li key={doc.id} className={selected.has(doc.id) ? 'selected' : ''}>
              <label>
                <input type="checkbox" checked={selected.has(doc.id)} onChange={() => toggle(doc.id)} />
                <span className="name" title={doc.fileName}>
                  {doc.fileName}
                </span>
              </label>
              <span className="meta">
                {doc.pages} pages · {doc.chunks} chunks
              </span>
              <button className="link" onClick={() => remove(doc.id)} aria-label={`Remove ${doc.fileName}`}>
                Remove
              </button>
            </li>
          ))}
        </ul>
        <p className="hint">
          {selected.size === 0 ? 'Searching all documents.' : `Searching ${selected.size} selected document(s).`}
        </p>
      </aside>

      <main className="chat">
        <div className="messages">
          {messages.length === 0 && (
            <div className="empty">
              <h2>Ask anything about your documents</h2>
              <p>Answers are grounded in the uploaded files and cite the page they came from.</p>
            </div>
          )}
          {messages.map((message, i) => (
            <div key={i} className={`message ${message.role}${message.error ? ' error' : ''}`}>
              {message.response ? <Answer response={message.response} /> : <p>{message.content}</p>}
            </div>
          ))}
          {busy && <div className="message assistant typing">Searching documents and drafting an answer…</div>}
          <div ref={endOfChat} />
        </div>

        <form className="composer" onSubmit={ask}>
          <input
            value={question}
            onChange={(e) => setQuestion(e.target.value)}
            placeholder="e.g. How many days of leave can I carry over?"
            maxLength={2000}
          />
          <button className="primary" disabled={busy || !question.trim()}>
            Ask
          </button>
        </form>
      </main>
    </div>
  );
}

function Answer({ response }: { response: AskResponse }) {
  const [open, setOpen] = useState<number | null>(null);
  const byNumber = new Map(response.retrievedSources.map((c) => [c.number, c]));
  const parts = response.answer.split(/(\[\d+(?:\s*,\s*\d+)*\])/g);

  return (
    <div>
      <p className="answer">
        {parts.map((part, i) => {
          const match = part.match(/^\[(.+)\]$/);
          if (!match) return <span key={i}>{part}</span>;
          return match[1].split(',').map((n) => {
            const number = Number(n.trim());
            return byNumber.has(number) ? (
              <button key={`${i}-${number}`} className="cite" onClick={() => setOpen(open === number ? null : number)}>
                {number}
              </button>
            ) : (
              <span key={`${i}-${number}`}>[{number}]</span>
            );
          });
        })}
      </p>
      {open !== null && byNumber.has(open) && <SourceCard citation={byNumber.get(open)!} />}
      {response.citations.length > 0 && (
        <div className="sources">
          <span className="muted">Sources:</span>
          {response.citations.map((c) => (
            <button key={c.number} className="chip" onClick={() => setOpen(open === c.number ? null : c.number)}>
              [{c.number}] {c.fileName} · p.{c.pageNumber}
            </button>
          ))}
        </div>
      )}
      <p className="usage">
        {response.grounded ? 'Grounded answer' : 'No citations returned'} · {response.inputTokens + response.outputTokens}{' '}
        tokens
      </p>
    </div>
  );
}

function SourceCard({ citation }: { citation: Citation }) {
  return (
    <blockquote className="source">
      <strong>
        [{citation.number}] {citation.fileName}, page {citation.pageNumber}
      </strong>
      <p>{citation.snippet}</p>
      <span className="muted">relevance {citation.score}</span>
    </blockquote>
  );
}
