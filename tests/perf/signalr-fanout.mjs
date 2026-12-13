/**
 * Phase 0.6 — ChartHub concurrent clients (/hubs/chart).
 *
 *   npm install @microsoft/signalr --no-save   (in tests/perf)
 *   node signalr-fanout.mjs -BaseUrl http://127.0.0.1:45211 -Clients 10 -Symbol NIFTY -DurationSec 60
 */
import * as signalR from '@microsoft/signalr';

function arg(name, fallback) {
  const i = process.argv.indexOf(name);
  return i >= 0 && process.argv[i + 1] ? process.argv[i + 1] : fallback;
}

const baseUrl = arg('-BaseUrl', 'http://127.0.0.1:45211');
const symbol = arg('-Symbol', 'NIFTY');
const interval = arg('-Interval', '5minute');
const clients = Number(arg('-Clients', '10'));
const durationSec = Number(arg('-DurationSec', '60'));

const hubUrl = `${baseUrl.replace(/\/$/, '')}/hubs/chart`;
const stats = { connected: 0, failed: 0, messages: 0, disconnects: 0 };
const connections = [];

async function connectOne(id) {
  const conn = new signalR.HubConnectionBuilder()
    .withUrl(hubUrl)
    .withAutomaticReconnect([0, 2000, 5000])
    .build();

  conn.on('CandleUpdated', () => {
    stats.messages += 1;
  });
  conn.onclose(() => {
    stats.disconnects += 1;
  });

  try {
    await conn.start();
    await conn.invoke('Subscribe', symbol, interval);
    stats.connected += 1;
    connections.push(conn);
  } catch (err) {
    stats.failed += 1;
    console.error(`client ${id} failed:`, err.message);
  }
}

console.log(`ChartHub fan-out: ${clients} clients -> ${hubUrl} symbol=${symbol}`);

await Promise.all(Array.from({ length: clients }, (_, i) => connectOne(i + 1)));
console.log(`connected=${stats.connected} failed=${stats.failed}`);

await new Promise((r) => setTimeout(r, durationSec * 1000));

for (const c of connections) {
  try {
    await c.stop();
  } catch {
    /* ignore */
  }
}

const failureRate = clients === 0 ? 0 : stats.failed / clients;
console.log(
  JSON.stringify(
    {
      hubUrl,
      symbol,
      interval,
      clients,
      durationSec,
      connected: stats.connected,
      failed: stats.failed,
      failureRate,
      disconnects: stats.disconnects,
      messages: stats.messages,
      finishedAt: new Date().toISOString(),
    },
    null,
    2,
  ),
);

process.exit(stats.failed > 0 && stats.connected === 0 ? 1 : 0);