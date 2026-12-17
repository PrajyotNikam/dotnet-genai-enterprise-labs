export type CellValue = string | number | boolean | null;

export interface ChartSpec {
  type: 'bar' | 'line' | 'pie' | 'kpi' | 'table';
  labelColumn?: string | null;
  valueColumns: string[];
  title?: string | null;
}

export interface ResultColumn {
  name: string;
  dataType: string;
  isNumeric: boolean;
  isTemporal: boolean;
}

export interface QueryResponse {
  question: string;
  success: boolean;
  sql?: string | null;
  explanation?: string | null;
  assumptions: string[];
  chart: ChartSpec;
  columns: ResultColumn[];
  rows: CellValue[][];
  truncated: boolean;
  summary?: string | null;
  highlights: string[];
  attempts: number;
  errors: string[];
  inputTokens: number;
  outputTokens: number;
  queryMs: number;
  totalMs: number;
}

export async function ask(question: string): Promise<QueryResponse> {
  const response = await fetch('/api/query', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ question }),
  });

  // 422 still carries a QueryResponse explaining why no query ran.
  if (response.ok || response.status === 422) {
    return (await response.json()) as QueryResponse;
  }

  let message = `${response.status} ${response.statusText}`;
  try {
    const body = await response.json();
    message = body.error ?? body.detail ?? body.title ?? message;
  } catch {
    // not JSON
  }
  throw new Error(message);
}

export async function samples(): Promise<string[]> {
  const response = await fetch('/api/samples');
  return response.ok ? ((await response.json()) as string[]) : [];
}
