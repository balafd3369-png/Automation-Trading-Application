/**
 * Phase 0.6 — multi-symbol chart load (NIFTY / BANKNIFTY / FINNIFTY rotation).
 *
 * Usage:
 *   k6 run -e BASE_URL=http://127.0.0.1:45211 -e VUS=100 -e DURATION=60s tests/perf/chart-load-scenarios.js
 *
 * Warm Redis before run (see DAY-0.6-AGENT-B-BRIEF.md).
 */
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Trend } from 'k6/metrics';

const chartLoadMs = new Trend('chart_load_ms', true);

const symbols = (__ENV.SYMBOLS || 'NIFTY,BANKNIFTY,FINNIFTY').split(',').map((s) => s.trim());

export const options = {
  scenarios: {
    chart_load_matrix: {
      executor: 'constant-vus',
      vus: Number(__ENV.VUS || 10),
      duration: __ENV.DURATION || '30s',
    },
  },
  thresholds: {
    chart_load_ms: ['p(95)<1000', 'p(99)<2000'],
    http_req_failed: ['rate<0.01'],
  },
};

const baseUrl = __ENV.BASE_URL || 'http://127.0.0.1:45211';
const interval = __ENV.INTERVAL || '5minute';
const depth = __ENV.DEPTH || 'full';
const authToken = __ENV.AUTH_TOKEN || '';

export default function () {
  const symbol = symbols[__ITER % symbols.length];
  const url = `${baseUrl}/api/board/chart/${encodeURIComponent(symbol)}?interval=${interval}&depth=${depth}`;
  const params = {
    headers: {
      Accept: 'application/json',
      'X-Correlation-Id': `k6-${__VU}-${__ITER}`,
      ...(authToken ? { Authorization: `Bearer ${authToken}` } : {}),
    },
    tags: { name: 'GetChart', symbol },
  };

  const start = Date.now();
  const res = http.get(url, params);
  chartLoadMs.add(Date.now() - start);

  check(res, {
    'status 2xx': (r) => r.status >= 200 && r.status < 300,
    'has body': (r) => (r.body || '').length > 0,
  });

  sleep(Number(__ENV.SLEEP || 0.2));
}

export function handleSummary(data) {
  const vus = __ENV.VUS || 10;
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const text = [
    `chart-load-scenarios k6 summary — ${new Date().toISOString()}`,
    `vus=${vus} duration=${__ENV.DURATION || '30s'} symbols=${symbols.join(',')}`,
    `base=${baseUrl}`,
    '',
    'chart_load_ms:',
    JSON.stringify(data.metrics.chart_load_ms?.values || {}, null, 2),
    '',
    'http_req_failed:',
    JSON.stringify(data.metrics.http_req_failed?.values || {}, null, 2),
    '',
    'http_reqs:',
    JSON.stringify(data.metrics.http_reqs?.values || {}, null, 2),
    '',
  ].join('\n');

  const outDir = __ENV.SUMMARY_DIR || 'docs/phase0.6/k6';
  const fileName = `${outDir}/vus-${vus}-${stamp}.txt`;

  return {
    stdout: text,
    [fileName]: text,
    'tests/perf/last-chart-load-summary.txt': text,
  };
}