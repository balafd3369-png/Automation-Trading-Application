/**
 * k6 chart load baseline — Phase 0.5 / 0.6
 *
 * Usage:
 *   k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=NIFTY tests/perf/chart-load.js
 *   k6 run -e BASE_URL=http://127.0.0.1:45211 -e VUS=100 tests/perf/chart-load.js
 *
 * Paste summary p50/p95/p99 into docs/PERFORMANCE-BASELINE-PHASE0.5.md
 */
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Trend } from 'k6/metrics';

const chartLoadMs = new Trend('chart_load_ms', true);

export const options = {
  scenarios: {
    chart_load: {
      executor: 'constant-vus',
      vus: Number(__ENV.VUS || 10),
      duration: __ENV.DURATION || '30s',
    },
  },
  thresholds: {
    chart_load_ms: ['p(95)<1000'],
    http_req_failed: ['rate<0.05'],
  },
};

const baseUrl = __ENV.BASE_URL || 'http://127.0.0.1:45211';
const symbol = __ENV.SYMBOL || 'NIFTY';
const interval = __ENV.INTERVAL || '5minute';
const depth = __ENV.DEPTH || 'full';
const authToken = __ENV.AUTH_TOKEN || '';

export default function () {
  const url = `${baseUrl}/api/board/chart/${encodeURIComponent(symbol)}?interval=${interval}&depth=${depth}`;
  const params = {
    headers: {
      Accept: 'application/json',
      'X-Correlation-Id': `k6-${__VU}-${__ITER}`,
      ...(authToken ? { Authorization: `Bearer ${authToken}` } : {}),
    },
    tags: { name: 'GetChart' },
  };

  const start = Date.now();
  const res = http.get(url, params);
  chartLoadMs.add(Date.now() - start);

  check(res, {
    'status 2xx': (r) => r.status >= 200 && r.status < 300,
    'has body': (r) => (r.body || '').length > 0,
  });

  if (res.headers['X-Chart-Source']) {
    check(res, {
      'X-Chart-Source present': () => true,
    });
  }

  sleep(Number(__ENV.SLEEP || 0.2));
}

export function handleSummary(data) {
  const text = [
    `chart-load k6 summary — ${new Date().toISOString()}`,
    `symbol=${symbol} vus=${__ENV.VUS || 10} base=${baseUrl}`,
    '',
    JSON.stringify(data.metrics.chart_load_ms?.values || {}, null, 2),
    '',
    'Copy p50/p95/p99 into docs/PERFORMANCE-BASELINE-PHASE0.5.md',
    '',
  ].join('\n');
  return {
    stdout: text,
    'tests/perf/last-chart-load-summary.txt': text,
  };
}