import { describe, expect, it } from 'vitest';
import { nonZeroRejections, overallHealth, provenanceLabel, scoreLabel, type Candidate } from './api';

describe('provenance labels', () => {
  it('never presents synthetic or simulated data as observed', () => {
    expect(provenanceLabel('Synthetic')).toContain('not market data');
    expect(provenanceLabel('Simulated')).toContain('not a fill');
    expect(provenanceLabel('Estimated')).toContain('ESTIMATED');
  });
});

describe('rejection summary', () => {
  it('drops zero counts and sorts descending then by name', () => {
    expect(nonZeroRejections({ A: 0, SpreadTooWide: 2, DeltaOutOfRange: 5, B: 2 })).toEqual([
      ['DeltaOutOfRange', 5], ['B', 2], ['SpreadTooWide', 2],
    ]);
  });
});

describe('overall health', () => {
  const h = (status: 'HEALTHY' | 'UNHEALTHY' | 'NO_DATA_YET') => ({ status, lastSuccess: null, consecutiveFailures: 0, lastError: null });
  it('reports the worst stream', () => {
    expect(overallHealth({})).toBe('NO_DATA_YET');
    expect(overallHealth({ chain: h('HEALTHY'), bars1m: h('UNHEALTHY') })).toBe('UNHEALTHY');
    expect(overallHealth({ chain: h('HEALTHY'), index: h('HEALTHY') })).toBe('HEALTHY');
  });
});

describe('score label', () => {
  const c = (status: Candidate['score']['status'], score: number | null): Candidate =>
    ({ strategy: 'OpeningRangeBreakout', direction: 'Call', decisionAt: '', rationale: [], score: { status, score, probability: null, note: null } });
  it('shows a number only for calibrated models', () => {
    expect(scoreLabel(c('Calibrated', 62))).toBe('62/100');
    expect(scoreLabel(c('Uncalibrated', null))).toBe('no score (UNCALIBRATED)');
    expect(scoreLabel(c('Calibrated', null))).toBe('no score (CALIBRATED)');
  });
});
