export interface DocumentInfo {
  id: string;
  fileName: string;
  pages: number;
  chunks: number;
  uploadedAt: string;
}

export interface Citation {
  number: number;
  documentId: string;
  fileName: string;
  pageNumber: number;
  snippet: string;
  score: number;
}

export interface AskResponse {
  answer: string;
  citations: Citation[];
  retrievedSources: Citation[];
  grounded: boolean;
  inputTokens: number;
  outputTokens: number;
}

export interface ChatTurn {
  role: 'user' | 'assistant';
  content: string;
}

export interface UploadResult {
  documents: DocumentInfo[];
  errors: { file: string; error: string }[];
}

async function handle<T>(response: Response): Promise<T> {
  if (!response.ok) {
    let message = `${response.status} ${response.statusText}`;
    try {
      const body = await response.json();
      message = body.error ?? body.detail ?? body.title ?? message;
    } catch {
      // Body was not JSON; keep the status text.
    }
    throw new Error(message);
  }
  if (response.status === 204) {
    return undefined as T;
  }
  return (await response.json()) as T;
}

export const api = {
  listDocuments: () => fetch('/api/documents').then((r) => handle<DocumentInfo[]>(r)),

  upload: (files: File[]) => {
    const form = new FormData();
    files.forEach((file) => form.append('files', file));
    return fetch('/api/documents', { method: 'POST', body: form }).then((r) => handle<UploadResult>(r));
  },

  remove: (id: string) => fetch(`/api/documents/${id}`, { method: 'DELETE' }).then((r) => handle<void>(r)),

  ask: (question: string, history: ChatTurn[], documentIds: string[]) =>
    fetch('/api/chat', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ question, history, documentIds }),
    }).then((r) => handle<AskResponse>(r)),
};
