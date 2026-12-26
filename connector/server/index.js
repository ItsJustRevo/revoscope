// MCP connector for PCSensorHub. No dependencies. Read-only.
'use strict';
const net = require('net');
const readline = require('readline');
const PIPE = '\\\\.\\pipe\\PCSensorHub';
const UNITS = { Temperature: '°C', Voltage: 'V', Current: 'A', Power: 'W', Clock: 'MHz', Load: '%', Fan: 'RPM', Control: '%',
  Level: '%', Data: 'GB', SmallData: 'MB', Throughput: 'B/s', Frequency: 'Hz', Energy: 'mWh', Timing: 'ns', TimeSpan: 's', Flow: 'L/h', Noise: 'dBA', Humidity: '%' };
const sleep = ms => new Promise(r => setTimeout(r, ms));

function snapshot() {
  return new Promise((resolve, reject) => {
    const s = net.connect(PIPE); const parts = []; let done = false;
    const fail = m => { if (!done) { done = true; clearTimeout(t); s.destroy(); reject(new Error(m)); } };
    const t = setTimeout(() => fail('PCSensorHub did not answer within 5 seconds.'), 5000);
    s.on('data', d => {
      parts.push(d);
      if (d[d.length - 1] !== 10) return;
      try { const j = JSON.parse(Buffer.concat(parts).toString('utf8')); done = true; clearTimeout(t); s.destroy(); resolve(j); }
      catch (e) { fail('Bad data from PCSensorHub: ' + e.message); }
    });
    s.on('error', e => fail(e.code === 'ENOENT'
      ? 'PCSensorHub is not running. Start it from an elevated PowerShell: Start-Service PCSensorHub' : 'Pipe error: ' + e.message));
    s.on('close', () => fail('PCSensorHub closed the connection early.'));
  });
}
async function ready() {
  for (let i = 0; i < 8; i++) { const j = await snapshot(); if (j.ready) return j; await sleep(1000); }
  throw new Error('PCSensorHub is still starting. Try again in a few seconds.');
}
const age = j => (Date.now() - j.updated_ms) / 1000;
const has = (v, q) => !q || v.toLowerCase().includes(String(q).toLowerCase());
const meta = j => ({ last_update: new Date(j.updated_ms).toISOString(), stale: age(j) > 15 });
function pick(j, a) {
  const out = [];
  for (const h of j.hardware) {
    if (!has(h.name, a.sensor) && !has(h.type, a.sensor)) continue;
    for (const r of h.readings)
      if (r.value !== null && has(r.label, a.label) && (!a.type || r.type.toLowerCase() === String(a.type).toLowerCase())) out.push({ h, r });
  }
  return out;
}
const fmt = (r, stats) => Object.assign({ label: r.label, type: r.type, value: r.value, unit: UNITS[r.type] || '' },
  stats ? { min: r.min, max: r.max, avg: r.avg } : {});
function group(rows, f) {
  const m = new Map();
  for (const x of rows) { if (!m.has(x.h.id)) m.set(x.h.id, { sensor: x.h.name, readings: [] }); m.get(x.h.id).readings.push(f(x)); }
  return [...m.values()];
}

const filters = {
  sensor: { type: 'string', description: 'Part of the hardware name or type, e.g. 9950X3D, 7900 XTX, Storage' },
  label: { type: 'string', description: 'Part of the reading name, e.g. Tctl, Hot Spot' },
  type: { type: 'string', description: 'Exact type: ' + Object.keys(UNITS).join(', ') }
};
const tools = {
  sensors_status: {
    d: 'Report whether PCSensorHub is running, how fresh its data is, the driver version, and any sensor errors.', p: {},
    run: async () => {
      const j = await ready();
      return { running: true, age_seconds: +age(j).toFixed(1), stale: age(j) > 15, started: new Date(j.started_ms).toISOString(), polling_ms: j.polling_ms,
        poll_cost_ms: j.poll_cost_ms, library: j.library, pawnio_driver: j.pawnio, hardware: j.hardware.length,
        readings: j.hardware.reduce((n, h) => n + h.readings.filter(r => r.value !== null).length, 0), errors: j.errors };
    }
  },
  list_sensors: {
    d: 'List the hardware being monitored, with the number of readings of each type.', p: {},
    run: async () => {
      const j = await ready();
      return Object.assign(meta(j), { sensors: j.hardware.map(h => {
        const types = {}; for (const r of h.readings) if (r.value !== null) types[r.type] = (types[r.type] || 0) + 1;
        return { sensor: h.name, hardware_type: h.type, types };
      }) });
    }
  },
  get_readings: {
    d: 'Current readings grouped by hardware. Filter by sensor, label and type to keep the answer small.',
    p: Object.assign({ stats: { type: 'boolean', description: 'Include min, max and average since the service started' } }, filters),
    run: async a => {
      const j = await ready(); const rows = pick(j, a);
      return Object.assign(meta(j), { matches: rows.length, truncated: rows.length > 300, sensors: group(rows.slice(0, 300), x => fmt(x.r, a.stats)) });
    }
  },
  sample_readings: {
    d: 'Watch readings for up to 30 seconds and report the lowest, highest and mean of each. Needs at least one filter.',
    p: Object.assign({ seconds: { type: 'number', description: '2 to 30, default 10' } }, filters),
    run: async a => {
      if (!a.sensor && !a.label && !a.type) throw new Error('Pass at least one of sensor, label or type.');
      const secs = Math.min(30, Math.max(2, Number(a.seconds) || 10)); const end = Date.now() + secs * 1000;
      const acc = new Map(); let last = 0, samples = 0;
      do {
        const j = await ready();
        if (j.updated_ms !== last) {
          last = j.updated_ms; samples++;
          for (const x of pick(j, a)) {
            const s = acc.get(x.r.id) || { h: x.h, r: x.r, min: Infinity, max: -Infinity, sum: 0, n: 0 };
            s.min = Math.min(s.min, x.r.value); s.max = Math.max(s.max, x.r.value); s.sum += x.r.value; s.n++; acc.set(x.r.id, s);
          }
        }
        await sleep(500);
      } while (Date.now() < end);
      const rows = [...acc.values()];
      return { seconds: secs, samples, matches: rows.length, truncated: rows.length > 200,
        sensors: group(rows.slice(0, 200), s => ({ label: s.r.label, unit: UNITS[s.r.type] || '', min: s.min, max: s.max, mean: +(s.sum / s.n).toFixed(2) })) };
    }
  },
  thermal_overview: {
    d: 'Summarise temperatures, power draw and fans for the CPU, GPUs, board, memory and drives, with min, max and average since the service started.', p: {},
    run: async () => {
      const j = await ready();
      const want = r => ['Temperature', 'Fan'].includes(r.type) || (r.type === 'Power' && /package|total|board|ppt/i.test(r.label));
      const rows = pick(j, {}).filter(x => x.h.type !== 'Network' && want(x.r) && !(x.r.type === 'Temperature' && x.r.value <= 0)
        && !/warning|critical|limit|resolution/i.test(x.r.label));
      return Object.assign(meta(j), { since: new Date(j.started_ms).toISOString(), sensors: group(rows, x => fmt(x.r, true)) });
    }
  }
};

const send = m => process.stdout.write(JSON.stringify(Object.assign({ jsonrpc: '2.0' }, m)) + '\n');
async function handle(m) {
  if (m.id === undefined) return;
  const ok = result => send({ id: m.id, result });
  switch (m.method) {
    case 'initialize': return ok({ protocolVersion: (m.params && m.params.protocolVersion) || '2025-06-18', capabilities: { tools: {} }, serverInfo: { name: 'pc-sensors', version: '1.0.0' } });
    case 'ping': return ok({});
    case 'tools/list': return ok({ tools: Object.entries(tools).map(([name, t]) => ({ name, description: t.d,
      inputSchema: { type: 'object', properties: t.p }, annotations: { readOnlyHint: true, openWorldHint: false } })) });
    case 'tools/call': {
      const t = Object.prototype.hasOwnProperty.call(tools, m.params.name) ? tools[m.params.name] : null;
      if (!t) return send({ id: m.id, error: { code: -32602, message: 'Unknown tool' } });
      try { return ok({ content: [{ type: 'text', text: JSON.stringify(await t.run(m.params.arguments || {})) }] }); }
      catch (e) { return ok({ isError: true, content: [{ type: 'text', text: e.message }] }); }
    }
    default: return send({ id: m.id, error: { code: -32601, message: 'Method not found' } });
  }
}
let pending = 0, closed = false;
const rl = readline.createInterface({ input: process.stdin });
rl.on('line', async l => {
  let m; try { m = JSON.parse(l); } catch { return; }
  pending++; try { await handle(m); } catch (e) { process.stderr.write(String(e) + '\n'); }
  pending--; if (closed && !pending) process.exit(0);
});
rl.on('close', () => { closed = true; if (!pending) process.exit(0); });
