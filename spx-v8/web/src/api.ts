export type Provenance = 'Observed' | 'Estimated' | 'Simulated' | 'Synthetic';

export interface SystemInfo {
  name: string; version: string; execution: 'PAPER_ONLY'; liveOrderCapability: false;
  dataSource: 'Replay' | 'TradierReadOnly'; dataProvenance: Provenance; clockUtc: string; clockIsReplay: boolean;
}

export interface Selection {
  evaluatedAt: string; expiration: string; right: string; entryWindowOpen: boolean; entryWindowReason: string;
  quoteProvenance: Provenance; riskProvenance: Provenance; received: number; eligibleCount: number; summary: string;
  auditSequence: number; note: string;
  selected: null | { symbol: string; strike: number; bid: number; ask: number; spread: number; risk: { plannedLoss: number; worstCaseLoss: number } };
  rejectionCounts: Record<string, number>;
  greeksSource?: string;
  estimatedGreeksCount?: number;
}

export interface Candidate {
  strategy: string; direction: 'Call' | 'Put'; decisionAt: string; rationale: string[];
  score: { status: 'Calibrated' | 'Uncalibrated' | 'Unavailable'; score: number | null; probability: number | null; note: string | null };
}
export interface Signals {
  evaluatedAt: string; regime: string; regimeRationale: string[]; noTrade: string[]; actionable: boolean;
  candidates: Candidate[]; vetoed: Candidate[];
}

/** Score text never invents a number: uncalibrated strategies show why there is no score. */
export function scoreLabel(c: Candidate): string {
  return c.score.status === 'Calibrated' && c.score.score !== null ? `${c.score.score}/100` : `no score (${c.score.status.toUpperCase()})`;
}

export interface StreamHealth { status: 'HEALTHY' | 'UNHEALTHY' | 'NO_DATA_YET'; lastSuccess: string | null; consecutiveFailures: number; lastError: string | null }
export interface MarketHealth { dataSource: string; evaluatedAt: string; streams: Record<string, StreamHealth>; recorder: { enabled: boolean } }

/** API key lives only in memory for this page; never in localStorage, URLs or source. */
export class ApiClient {
  constructor(private readonly key: string, private readonly base = '') {}

  private async request<T>(path: string, init?: RequestInit): Promise<T> {
    const r = await fetch(this.base + path, {
      ...init,
      headers: { 'X-Api-Key': this.key, 'Content-Type': 'application/json', ...(init?.headers ?? {}) },
    });
    if (!r.ok) throw new Error(`${path}: HTTP ${r.status}`);
    return (await r.json()) as T;
  }

  system = () => this.request<SystemInfo>('/api/v8/system');
  /** Returns null when the server has no bar source (HTTP 503), which is normal in synthetic replay. */
  signals = async (): Promise<Signals | null> => {
    try { return await this.request<Signals>('/api/v8/signals/current'); }
    catch (e) { if (String(e).includes('HTTP 503')) return null; throw e; }
  };
  health = () => this.request<MarketHealth>('/api/v8/market/health');
  select = (right: 'CALL' | 'PUT') => this.request<Selection>('/api/v8/options/select', { method: 'POST', body: JSON.stringify({ right }) });
}

/** Human label shown next to every number. Acceptance criterion 10. */
export function provenanceLabel(p: Provenance): string {
  switch (p) {
    case 'Observed': return 'OBSERVED (vendor data, unverified)';
    case 'Estimated': return 'ESTIMATED (model/assumption)';
    case 'Simulated': return 'SIMULATED (paper, not a fill)';
    case 'Synthetic': return 'SYNTHETIC (test data, not market data)';
  }
}

export function nonZeroRejections(counts: Record<string, number>): [string, number][] {
  return Object.entries(counts).filter(([, n]) => n > 0).sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]));
}

/** Worst stream status wins; an empty stream map means nothing has been fetched yet. */
export function overallHealth(streams: Record<string, StreamHealth>): StreamHealth['status'] {
  const values = Object.values(streams).map((s) => s.status);
  if (values.length === 0) return 'NO_DATA_YET';
  if (values.includes('UNHEALTHY')) return 'UNHEALTHY';
  return values.every((v) => v === 'HEALTHY') ? 'HEALTHY' : 'NO_DATA_YET';
}
