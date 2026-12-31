// Live versions of the six RevoScope dashboard styles (ported from src/Chip.cs, Horizon.cs, MoreStyles.cs, LiveStyles.cs).
// The readings are simulated: a web page cannot read your sensors.
(() => {
'use strict';
const cv = document.getElementById('live-scene');
if (!cv) return;
const g = cv.getContext('2d'), TAU = Math.PI * 2;
let W = 1200, H = 600, narrow = false;
const NAMES = { 'inside-the-chip': 'Inside the Chip', 'event-horizon': 'Event Horizon', 'reactor': 'Reactor', 'night-city': 'Night City', 'instrument-cluster': 'Instrument Cluster', 'retro-terminal': 'Retro Terminal' };

// ---- simulated readings ----
const rnd = (a, b) => a + Math.random() * (b - a), clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const cores = Array.from({ length: 16 }, () => ({ u: 10, to: 10 }));
const s = { gpu: 30, gpuTo: 30, t: 0, next: 0, ccd: [0, 0], cpuT: 55, gpuT: 40, hot: 52 };
function step(dt) {
  s.t += dt; s.next -= dt;
  if (s.next <= 0) {
    s.next = 1.1; const busy = Math.random() < .25;
    cores.forEach(c => c.to = Math.random() < (busy ? .5 : .14) ? rnd(55, 100) : rnd(3, 34));
    s.gpuTo = busy ? rnd(75, 99) : rnd(20, 70);
  }
  const k = 1 - Math.exp(-dt * 5);
  cores.forEach(c => c.u += (c.to - c.u) * k);
  s.gpu += (s.gpuTo - s.gpu) * k;
  s.ccd = [0, 1].map(i => cores.slice(i * 8, i * 8 + 8).reduce((a, c) => a + c.u, 0) / 8);
  const all = (s.ccd[0] + s.ccd[1]) / 2;
  s.cpuT += (48 + all * .45 - s.cpuT) * k * .4; s.gpuT += (36 + s.gpu * .22 - s.gpuT) * k * .4; s.hot = s.gpuT + 9 + s.gpu * .08;
}

// ---- drawing helpers ----
const F = '"Segoe UI Variable","Segoe UI",system-ui,sans-serif', M = 'Consolas,"Cascadia Mono",monospace';
function txt(t, x, y, size, color, align = 'left', bold = false, font = F) { g.font = `${bold ? 600 : 400} ${size}px ${font}`; g.fillStyle = color; g.textAlign = align; g.fillText(t, x, y); }
function poly(pts, fill) { g.beginPath(); pts.forEach((p, i) => i ? g.lineTo(p[0], p[1]) : g.moveTo(p[0], p[1])); g.closePath(); g.fillStyle = fill; g.fill(); }
function line(a, b, color, w = 1, cap = 'butt') { g.beginPath(); g.moveTo(a[0], a[1]); g.lineTo(b[0], b[1]); g.strokeStyle = color; g.lineWidth = w; g.lineCap = cap; g.stroke(); }
function oval(x, y, rx, ry, fill, stroke, w = 1) { g.beginPath(); g.ellipse(x, y, rx, ry, 0, 0, TAU); if (fill) { g.fillStyle = fill; g.fill(); } if (stroke) { g.strokeStyle = stroke; g.lineWidth = w; g.stroke(); } }
function glow(x, y, rx, ry, rgb, a) { g.save(); g.translate(x, y); g.scale(1, ry / rx); const r = g.createRadialGradient(0, 0, 0, 0, 0, rx); r.addColorStop(0, `rgba(${rgb},${a})`); r.addColorStop(1, `rgba(${rgb},0)`); g.fillStyle = r; g.beginPath(); g.arc(0, 0, rx, 0, TAU); g.fill(); g.restore(); }
function box(x, y, w, h, fill, r = 0) { g.fillStyle = fill; g.beginPath(); g.roundRect(x, y, w, h, r); g.fill(); }
const mix = (a, b, t) => a.map((v, i) => Math.round(v + (b[i] - v) * clamp(t, 0, 1))), rgb = (c, a = 1) => `rgba(${c[0]},${c[1]},${c[2]},${a})`;
const deg = v => Math.round(v) + '°';
function heads(color, soft) {
  txt('Ryzen 9 9950X3D', 26, 34, 15, soft, 'left', true); txt(deg(s.cpuT), 26, 90, 58, color, 'left', true); txt(Math.round((s.ccd[0] + s.ccd[1]) / 2) + '% busy', 26, 114, 15, soft);
  txt('RX 7900 XTX', W - 26, 34, 15, soft, 'right', true); txt(deg(s.gpuT), W - 26, 90, 58, color, 'right', true); txt(Math.round(s.gpu) + '% busy, hot spot ' + deg(s.hot), W - 26, 114, 15, soft, 'right');
}

// ---- Inside the Chip ----
function iso(U, X, Y) {
  const P = (x, y, z) => [X + (x - y) * U * .866, Y + (x + y) * U * .5 - z * U];
  return {
    U, P,
    top: (x0, y0, x1, y1, z, f) => poly([P(x0, y0, z), P(x1, y0, z), P(x1, y1, z), P(x0, y1, z)], f),
    box(x0, y0, x1, y1, z0, z1, t, l, r) { poly([P(x0, y1, z1), P(x1, y1, z1), P(x1, y1, z0), P(x0, y1, z0)], l); poly([P(x1, y0, z1), P(x1, y1, z1), P(x1, y1, z0), P(x1, y0, z0)], r); this.top(x0, y0, x1, y1, z1, t); },
    edge(x0, y0, x1, y1, z, a) { const c = `rgba(255,255,255,${a})`; line(P(x0, y1, z), P(x1, y1, z), c); line(P(x1, y0, z), P(x1, y1, z), c); }
  };
}
const cpuI = iso(62, 355, 118), gpuI = iso(33, 1010, 190), cpuN = iso(38, 222, 195), gpuN = iso(26, 237, 448);
function board(i, x0, y0, x1, y1) {
  i.box(x0, y0, x1, y1, -.42, -.18, '#154a42', '#0d2b28', '#0a2221'); i.edge(x0, y0, x1, y1, -.18, .28);
  for (let x = x0 + .4; x < x1 - .35; x += .26) i.top(x, y1 - .42, x + .13, y1 - .24, -.18, '#d6ac5c');
  for (let y = y0 + .4; y < y1 - .6; y += .26) i.top(x1 - .42, y, x1 - .24, y + .13, -.18, '#96702f');
  for (let x = x0 + .45; x < x1 - .5; x += .46) i.box(x, y0 + .3, x + .26, y0 + .43, -.18, -.08, '#c4aa84', '#78644a', '#78644a');
}
const silicon = (i, x0, y0, x1, y1, z) => { i.box(x0, y0, x1, y1, -.18, z, '#3b4358', '#2b3142', '#1f2430'); i.edge(x0, y0, x1, y1, z, .4); };
const TINT = [[96, 214, 222], [184, 152, 255]];
function chip() {
  const c = narrow ? cpuN : cpuI; glow(...c.P(3.2, 2.4, 0), 520, 300, '60,120,150', .25);
  board(c, -.75, -.75, 7.25, 5.55);
  const route = (gr, n) => { const y = gr * 2.8 + 2 * (.18 + .16 * n), to = .35 + 4.1 * (.1 + .09 * (gr * 5 + n)), b = 4.36 + (gr ? 4 - n : n) * .09; return [[4.1, y], [b, y], [b, to], [5, to]]; };
  for (let gr = 0; gr < 2; gr++) for (let n = 0; n < 5; n++) {
    const p = route(gr, n); for (let q = 0; q < 3; q++) line(c.P(...p[q], -.18), c.P(...p[q + 1], -.18), '#469688', 1.3);
    const len = p.slice(1).map((v, q) => Math.abs(v[0] - p[q][0]) + Math.abs(v[1] - p[q][1])), sum = len[0] + len[1] + len[2];
    let go = ((s.t * (.22 + s.ccd[gr] / 64) + (gr * 5 + n) * .37) % 1) * sum, q = 0; while (q < 2 && go > len[q]) go -= len[q++];
    const f = len[q] ? go / len[q] : 0; oval(...c.P(p[q][0] + (p[q + 1][0] - p[q][0]) * f, p[q][1] + (p[q + 1][1] - p[q][1]) * f, -.18), 2.4, 1.8, rgb(mix(TINT[gr], [255, 255, 255], .5)));
  }
  silicon(c, 5, .35, 6.5, 4.45, .02);
  g.save(); g.translate(...c.P(5.98, 4.15, .02)); g.transform(.866, -.5, .866, .5, 0, 0); txt('MEMORY + I/O', 0, 0, 12, '#bac6e0', 'left', true); g.restore();
  for (let gr = 0; gr < 2; gr++) silicon(c, -.12, gr * 2.8 - .12, 4.06, gr * 2.8 + 2.06, 0);
  cores.map((co, n) => ({ co, n, x: n % 4, y: (n >> 3) * 2.8 + ((n % 8) >> 2) })).sort((a, b) => a.x + a.y - b.x - b.y).forEach(({ co, n, x, y }) => {
    const v = co.u / 100, base = TINT[n >> 3], col = mix(mix(base, [10, 13, 20], .3 * (1 - Math.min(1, v * 3))), [255, 146, 58], (v - .45) / .55 * .85), h = .12 + v * 1.25;
    glow(...c.P(x + .47, y + .47, 0), 66, 38, col.join(), .12 + v * .6);
    c.box(x + .07, y + .07, x + .87, y + .87, 0, h, rgb(mix(col, [255, 255, 255], .25)), rgb(mix(col, [10, 13, 20], .45)), rgb(mix(col, [10, 13, 20], .65)));
    c.edge(x + .07, y + .07, x + .87, y + .87, h, .75);
    const p = c.P(x + .47, y + .47, h); txt('C' + n, p[0], p[1] - 4, 10, '#090b10', 'center', true); txt(Math.round(co.u) + '%', p[0], p[1] + 9, 13, '#090b10', 'center', true);
  });
  const d = narrow ? gpuN : gpuI; board(d, 0, 0, 6.4, 5.2);
  for (let side = 0; side < 2; side++) for (let n = 0; n < 3; n++) { const x = side ? 4.98 : .62, y = .75 + n * 1.25; d.box(x, y, x + .78, y + .98, -.18, .06, '#2c2e39', '#1e1f28', '#15161d'); d.edge(x, y, x + .78, y + .98, .06, .3); }
  silicon(d, 1.62, 1.02, 4.78, 4.18, -.02); silicon(d, 1.8, 1.2, 4.6, 4, .16);
  const heat = (s.hot - 45) / 50, gc = mix([150, 132, 255], [255, 146, 92], heat); glow(...d.P(3.2, 2.6, .16), 112, 64, gc.join(), .12 + s.gpu / 200);
  const lit = s.gpu / 100 * 36, step6 = 2.6 / 6;
  for (let n = 0; n < 36; n++) { const rank = (n * 17 + 5) % 36, on = clamp(lit - rank, 0, 1), w = on * (.82 + .18 * Math.sin(s.t * 3 + rank * .9)), x = 1.9 + n % 6 * step6, y = 1.3 + (n / 6 | 0) * step6; d.top(x + .03, y + .03, x + step6 - .03, y + step6 - .03, .16 + on * .05, rgb(mix([44, 48, 66], gc, w))); }
  heads('#eef4f8', '#8ea0b4');
  if (narrow) { txt('CCD 0, ' + Math.round(s.ccd[0]) + '%', 20, 626, 18, rgb(TINT[0]), 'left', true); txt('CCD 1, ' + Math.round(s.ccd[1]) + '%', 480, 626, 18, rgb(TINT[1]), 'right', true); return; }
  txt('CCD 0, ' + Math.round(s.ccd[0]) + '% busy', 800, 34, 15, rgb(TINT[0]), 'right', true); txt('3D V-Cache', 800, 54, 13, '#8ea0b4', 'right');
  txt('CCD 1, ' + Math.round(s.ccd[1]) + '% busy', 26, 575, 15, rgb(TINT[1]), 'left', true);
}

// ---- Event Horizon ----
function horizon() {
  for (let i = 0; i < 90; i++) oval(i * 397 % 1213 / 1213 * W, i * 211 % 487 / 487 * H, .9, .9, `rgba(150,140,175,${.25 + i * 37 % 150 / 255})`);
  const cx = 604, cy = 322, fl = narrow ? .75 : .282;
  if (narrow) { g.save(); g.translate(250, 385); g.scale(.58, .58); g.translate(-604, -310); }
  glow(cx, 310, 340, 260, '200,100,30', .45);
  [[586], [456]].forEach(([r]) => oval(cx, cy, r, r * fl, null, '#302746', 1.5));
  const arc = (rx, lower, color, w, dash, off) => { g.beginPath(); g.ellipse(cx, cy, rx, rx * fl, 0, lower ? 0 : Math.PI, lower ? Math.PI : TAU); g.strokeStyle = color; g.lineWidth = w; g.setLineDash(dash || []); g.lineDashOffset = off || 0; g.stroke(); g.setLineDash([]); };
  const bars = back => {
    for (let i = 0; i < 32; i++) {
      const a = (90 + 180 / 32 + i * 360 / 32) * Math.PI / 180; if ((Math.sin(a) < 0) !== back) continue;
      const v = clamp(cores[i >> 1].u * (i % 2 ? .7 : 1), 0, 100), depth = (Math.sin(a) + 1) / 2, tint = i < 16 ? [255, 180, 92] : [181, 139, 255];
      const col = mix(mix(tint, [14, 10, 20], (1 - depth) * .45 + (1 - Math.min(1, v / 25)) * .35), [255, 238, 210], (v - 55) / 45 * .8);
      const x = 318 * Math.cos(a), y = 318 * fl * Math.sin(a) + cy - (cy - 14), far = Math.hypot(x, y); let p0, p1;
      if (Math.sin(a) >= 0 || far >= 196) { p0 = [cx + x, cy + 318 * fl * Math.sin(a)]; const r = 326 + v * (narrow ? 1.1 : 2.2); p1 = [cx + r * Math.cos(a), cy + r * fl * Math.sin(a)]; }
      else { const dx = x / far, dy = y / far, reach = 204 + v * .75; p0 = [cx + 196 * dx, cy - 14 + 196 * dy]; p1 = [cx + reach * dx, cy - 14 + reach * dy]; }
      line(p0, p1, rgb(col), 17 * (.72 + .28 * depth), 'round');
    }
  };
  arc(262, false, '#964e18', 22); arc(264, false, 'rgba(230,150,70,.55)', 3, [9, 14, 3, 11], s.t * 10); bars(true);
  oval(cx, 308, 172, 172, '#d9792b'); oval(cx, 310, 162, 162, '#ffe2b0'); oval(cx, 312, 156.5, 156.5, '#030205');
  arc(262, true, '#ff9d3f', 24); arc(254, true, '#ffe2b0', 4); arc(266, true, 'rgba(255,214,150,.7)', 3, [9, 14, 3, 11], -s.t * 10); bars(false);
  txt(deg(s.cpuT), cx, 296, 88, '#f6efe8', 'center', true); txt('processor', cx, 328, narrow ? 28 : 17, '#d9d1e6', 'center'); txt(Math.round((s.ccd[0] + s.ccd[1]) / 2) + '% busy', cx, 360, narrow ? 28 : 17, '#ffc882', 'center'); if (narrow) g.restore();
  heads('#f6efe8', '#d9d1e6');
}

// ---- Reactor ----
const RT = [[92, 226, 255], [120, 255, 190]];
function reactor() {
  const px = 26, py = 136, pw = 742, ph = 440;
  box(px - 3, py - 3, pw + 6, ph + 6, '#325464', 10); const water = g.createLinearGradient(0, py, 0, py + ph); water.addColorStop(0, '#0a344a'); water.addColorStop(1, '#04121e'); box(px, py, pw, ph, water, 8);
  g.save(); g.beginPath(); g.roundRect(px, py, pw, ph, 8); g.clip();
  for (let x = px + 44; x < px + pw; x += 44) line([x, py], [x, py + ph], '#0e3c52'); for (let y = py + 44; y < py + ph; y += 44) line([px, y], [px + pw, y], '#0e3c52');
  glow(px + pw / 2, py + ph * .7, pw * .62, ph * .75, '40,170,255', .14 + Math.min(1, (s.ccd[0] + s.ccd[1]) / 120) * .5 * (.9 + .1 * Math.sin(s.t * 1.7)));
  cores.forEach((c, i) => {
    const gr = i >> 3, x = px + 40 + i * 42 + gr * 26, y0 = py + 46, y1 = py + ph - 58, w = 26, v = c.u, f = Math.max(w, (y1 - y0 - 8) * v / 100), top = y1 - 4 - f, cx = x + w / 2;
    box(x, y0, w, y1 - y0, 'rgba(2,10,18,.8)', 13); glow(cx, top + f / 2, w * 1.7, f / 2 + w, RT[gr].join(), .15 + .6 * Math.min(1, v / 70));
    const col = mix(RT[gr], [255, 138, 56], (v - 55) / 40), f2 = g.createLinearGradient(x, 0, x + w, 0); f2.addColorStop(0, rgb(mix(col, [4, 20, 34], .35))); f2.addColorStop(.42, rgb(mix(col, [255, 255, 255], .7))); f2.addColorStop(1, rgb(mix(col, [4, 20, 34], .35)));
    box(x + 3, top, w - 6, f, f2, 10); box(x - 2, y1 - 4, w + 4, 9, '#768e9a', 2); box(x - 2, y0 - 5, w + 4, 9, '#768e9a', 2);
    for (let b = 0; b < 1 + v / 18; b++) { const ph2 = (s.t * (.16 + v / 260) + b * .618 + i * .37) % 1; oval(cx + (b % 2 ? -1 : 1) * 18 + Math.sin(s.t * 2 + b * 2 + i) * 3, y1 - ph2 * (y1 - py - 26), 1.6 + b % 3, 1.6 + b % 3, null, `rgba(190,236,255,${.75 * (1 - ph2)})`); }
    txt('C' + i, cx, y1 + 22, 12, '#8ab', 'center', true); txt(Math.round(v) + '%', cx, y1 + 38, 12, '#eafaff', 'center', true);
  });
  g.restore();
  const rx = 985, ry = 360, R = 178, heat = mix([176, 128, 255], [255, 150, 84], (s.hot - 55) / 45);
  oval(rx, ry, R, R, '#081822', '#2c5468', 2); oval(rx, ry, R * .7, R * .7, '#050e16', '#2c5468', 1.5);
  for (let i = 0; i < 60; i++) { const a = -Math.PI / 2 + (i + .5) * TAU / 60, on = i < s.gpu * .6, p = [rx + R * .77 * Math.cos(a), ry + R * .77 * Math.sin(a)], q = [rx + R * .93 * Math.cos(a), ry + R * .93 * Math.sin(a)]; if (on) line(p, q, rgb(heat, .28), R * .13); line(p, q, on ? rgb(mix(heat, [255, 255, 255], .25)) : '#22485c', R * (on ? .07 : .05)); }
  const turn = s.t * (.25 + s.gpu / 45);
  for (let i = 0; i < 3; i++) { const a = turn * (i == 1 ? -.8 : 1) + i * 2.1; g.beginPath(); g.arc(rx, ry, R * (.64 - i * .045), a, a + 1.5 + s.gpu / 100); g.strokeStyle = rgb(heat, .35 + s.gpu / 180); g.lineWidth = 3 - i * .6; g.stroke(); }
  txt(deg(s.gpuT), rx, ry + 18, 74, '#eafaff', 'center', true); txt(Math.round(s.gpu) + '% busy', rx, ry + 54, 18, '#82aaba', 'center');
  txt('Ryzen 9 9950X3D', 26, 34, 15, '#82aaba', 'left', true); txt(deg(s.cpuT), 26, 90, 58, '#eafaff', 'left', true);
  txt('CCD 0  ' + Math.round(s.ccd[0]) + '%', 200, 164, 13, rgb(RT[0]), 'center', true); txt('CCD 1  ' + Math.round(s.ccd[1]) + '%', 560, 164, 13, rgb(RT[1]), 'center', true);
  txt('RX 7900 XTX', rx, 140, 16, '#82aaba', 'center', true); txt('Hot spot ' + deg(s.hot), rx, 570, 14, '#eafaff', 'center', true);
}

// ---- Night City ----
const CT = [[255, 206, 120], [124, 214, 255]], BIG = [206, 160, 255];
let travel = 0, last = 0;
function city() {
  const ground = 500, road = 572, sky = g.createLinearGradient(0, 0, 0, ground); sky.addColorStop(0, '#090d1e'); sky.addColorStop(1, '#3a2c58'); box(0, 0, W, ground, sky);
  for (let i = 0; i < 80; i++) oval(i * 397 % 1213 / 1213 * W, i * 211 % 487 / 487 * ground * .6, .9, .9, `rgba(210,220,255,${.2 + i * 37 % 150 / 255})`);
  glow(768, 64, 90, 90, '220,226,255', .35); oval(768, 64, 24, 24, '#e8eaf6'); oval(761, 59, 6, 6, '#d0d4e6');
  for (let x = -10; x < W;) { const k = x * 7 + 900, w = 34 + k % 41, t = 370 * (.18 + k % 53 / 53 * .32); box(x, ground - t, w, t, '#1c1d3a'); x += w + 3; }
  const tower = (x, w, t, tint, load, cols, rows) => {
    const y = ground - t; box(x, y, w, t, '#181f38'); box(x + w * .84, y, w * .16, t, 'rgba(0,0,0,.35)'); box(x - 2, y - 3, w + 4, 4, rgb(mix(tint, [40, 50, 84], .45)));
    const cw = w / (cols + .5), ch = t / (rows + .8), n = cols * rows, on = Math.ceil(load / 100 * n);
    for (let i = 0; i < n; i++) box(x + cw * (i % cols + .42), y + ch * ((i / cols | 0) + .7), cw * .62, ch * .52, (i * 7919 + 13) % n < on ? rgb(tint) : '#262f4e');
  };
  cores.forEach((c, i) => { const gr = i >> 3, x = 30 + i * 54 + gr * 30, t = 340 * (.62 + i * 37 % 11 / 11 * .38); tower(x, 43, t, CT[gr], c.u, 3, t / 15 | 0); txt('C' + i, x + 21, ground + 18, 12, rgb(CT[gr]), 'center', true); txt(Math.round(c.u) + '%', x + 21, ground - t - 9, 12, '#f3f2fb', 'center', true); });
  tower(985, 150, 335, BIG, s.gpu, 11, 26); box(1058, 145, 3, 20, '#60648c');
  const lamp = mix([120, 230, 160], [255, 84, 72], (s.hot - 50) / 30); oval(1060, 143, 11, 11, rgb(lamp, .25 + .2 * Math.sin(s.t * 2.2))); oval(1060, 143, 3.6, 3.6, rgb(lamp));
  box(0, ground, W, H - ground, '#0c0f1d'); box(0, road - 13, W, 26, '#181c2e'); g.setLineDash([9, 9]); line([0, road], [W, road], '#5c6282', 1.4); g.setLineDash([]);
  travel += (s.t - last) * (40 + (s.ccd[0] + s.ccd[1]) * 2.5); last = s.t;
  for (let i = 0; i < 16; i++) { const right = i % 2 === 0, run = (travel * (.8 + i % 5 * .12) + i * 173) % (W + 80) - 40, x = right ? run : W - run, y = road + (right ? 7 : -7), t = right ? -1 : 1; box(x - 9, y - 3, 18, 6, '#3a4262', 2); box(x - t * 9 - 1.5, y - 2, 3, 4, '#fff0c8'); box(x + t * 9 - 1.5, y - 2, 3, 4, '#ff4646'); box(right ? x + 11 : x - 37, y - 2.5, 26, 5, 'rgba(255,240,200,.16)'); }
  txt('CCD 0, ' + Math.round(s.ccd[0]) + '% busy', 245, 542, 13, '#9a9ebc', 'center'); txt('CCD 1, ' + Math.round(s.ccd[1]) + '% busy', 705, 542, 13, '#9a9ebc', 'center'); txt('GPU ' + Math.round(s.gpu) + '%', 1060, 518, 13, rgb(BIG), 'center', true);
  heads('#f3f2fb', '#b4b6d8');
}

// ---- Instrument Cluster ----
const needle = [55, 52];
function dial(cx, cy, i, value, name, sub, small = 14) {
  const q = .9, ang = t => (150 + (clamp(t, 20, 112) - 20) / 90 * 240) * Math.PI / 180, on = (r, t) => [cx + r * q * Math.cos(ang(t)), cy + r * q * Math.sin(ang(t))];
  oval(cx, cy + 11, 177, 177, 'rgba(0,0,0,.45)'); oval(cx, cy, 180, 180, '#675f55'); oval(cx, cy + 3, 176, 176, '#35312d'); oval(cx, cy, 162, 162, '#080706'); oval(cx, cy + 4, 158, 157, '#151310');
  g.beginPath(); g.arc(cx, cy, 162 * q, ang(95), ang(110)); g.strokeStyle = '#d8452a'; g.lineWidth = 11; g.stroke();
  for (let t = 20; t <= 110; t += 2) line(on(t % 10 ? 156 : 148, t), on(168, t), t % 10 ? '#8d867b' : '#f3efe8', t % 10 ? 1.8 : 3.6);
  [20, 40, 60, 80, 100].forEach(t => { const p = on(124, t); txt(t, p[0], p[1] + 6, 18, '#f3efe8', 'center', true); });
  txt(deg(value), cx, cy + 88, 42, '#f3efe8', 'center', true); txt(name, cx, cy + 112, small, '#cfc8bc', 'center'); txt(sub, cx, cy + 137, small, '#cfc8bc', 'center');
  needle[i] += (value - needle[i]) * .08; const tip = on(140, needle[i]), tail = [cx - (tip[0] - cx) * .21, cy - (tip[1] - cy) * .21];
  line([tail[0], tail[1] + 8], [tip[0], tip[1] + 8], 'rgba(0,0,0,.55)', 8, 'round'); line(tail, tip, '#ff6a2b', 6, 'round'); oval(cx, cy + 6, 29, 29, '#050404'); oval(cx, cy, 29, 29, '#675f55'); oval(cx, cy + 1.5, 27, 27, '#37332e');
}
function cluster() {
  dial(245, 205, 0, s.cpuT, 'Ryzen 9 9950X3D', Math.round((s.ccd[0] + s.ccd[1]) / 2) + '% busy'); dial(955, 205, 1, s.hot, 'RX 7900 XTX hot spot', Math.round(s.gpu) + '% busy');
  box(450, 60, 300, 255, '#544e46', 18); box(450, 58.5, 300, 254, '#000', 18); box(451, 64, 298, 248, '#0c1410', 17);
  txt(Math.round(s.gpu) + '%', 476, 160, 84, '#b9f5cf', 'left', true, M); txt('graphics load', 476, 188, 15, '#b9f5cf', 'left', false, M);
  g.beginPath(); for (let i = 0; i <= 50; i++) { const x = 476 + i * 5, y = 272 - 30 * (.5 + .3 * Math.sin((s.t * 3 + i) / 5) + .2 * Math.sin((s.t * 3 + i) / 2.3)) - s.gpu * .2; i ? g.lineTo(x, y) : g.moveTo(x, y); } g.strokeStyle = '#7fe0a2'; g.lineWidth = 2; g.stroke();
  const tints = ['#ff8a4f', '#e9dcc4'];
  for (let k = 0; k < 2; k++) {
    const x0 = 24 + k * 585, y = 410; box(x0, y + 5, 567, 176, 'rgba(0,0,0,.4)', 16); box(x0, y, 567, 176, '#675f55', 16); box(x0, y + 1.4, 567, 175, '#36322d', 16);
    txt('CCD ' + k, x0 + 18, y + 23, 14, '#f3efe8', 'left', true); txt(Math.round(s.ccd[k]) + '% busy', x0 + 549, y + 23, 14, '#cfc8bc', 'right');
    for (let c = 0; c < 8; c++) { const v = cores[k * 8 + c].u, x = x0 + 18 + c * 67, lit = Math.max(1, Math.round(v / 100 * 12)); box(x, y + 34, 58, 96, '#0c0b0a', 4); for (let n = 0; n < 12; n++) box(x + 8, y + 130 - (n + 1) * 8 + 1.6, 42, 5, n < lit ? tints[k] : '#2b2824'); txt('C' + (k * 8 + c), x + 29, y + 147, 12, tints[k], 'center', true); txt(Math.round(v) + '%', x + 29, y + 164, 13, '#f3efe8', 'center', true); }
  }
}

// ---- Retro Terminal ----
function terminal() {
  const GR = '#76ff8c', AM = '#ffc854', MU = '#64aa73';
  const frame = (x, y, w, h, title) => { g.strokeStyle = '#348042'; g.lineWidth = 1.4; g.strokeRect(x, y, w, h); g.font = `600 14px ${M}`; box(x + 14, y - 9, g.measureText(' ' + title + ' ').width, 18, '#030a05'); txt(' ' + title + ' ', x + 14, y + 5, 14, GR, 'left', true, M); };
  const bar = (x, y, w, h, v, n) => { for (let i = 0; i < n; i++) { const bw = w / n, on = clamp(v / 100 * n - i, i ? 0 : .35, 1); box(x + i * bw, y, bw * .74, h, '#183e20'); if (on > .02) { g.globalAlpha = .25 + .75 * on; box(x + i * bw, y, bw * .74, h, i >= n * .85 ? '#ff705c' : i >= n * .6 ? AM : GR); g.globalAlpha = 1; } } };
  txt('REVOSCOPE  >  live', 20, 26, 15, GR, 'left', true, M); txt(new Date().toTimeString().slice(0, 8), W - 20, 26, 15, MU, 'right', true, M);
  frame(20, 46, 712, 534, 'PROCESSOR  Ryzen 9 9950X3D'); frame(752, 46, 428, 534, 'GRAPHICS  RX 7900 XTX');
  txt(deg(s.cpuT), 40, 122, 60, GR, 'left', true, M); txt(Math.round((s.ccd[0] + s.ccd[1]) / 2) + '%', 712, 122, 60, AM, 'right', true, M); txt('temperature', 40, 146, 14, MU, 'left', false, M); txt('busy', 712, 146, 14, MU, 'right', false, M);
  cores.forEach((c, i) => { const col = i >> 3, r = i % 8, x = 40 + col * 346, y = 196 + r * 46; if (!r) txt('CCD ' + col + '  ' + Math.round(s.ccd[col]) + '%', x, 176, 14, AM, 'left', true, M); txt('C' + i, x, y + 16, 15, GR, 'left', true, M); bar(x + 40, y + 3, 220, 16, c.u, 20); txt(Math.round(c.u) + '%', x + 320, y + 16, 15, '#c8ffd0', 'right', false, M); });
  txt(deg(s.gpuT), 772, 122, 60, GR, 'left', true, M); txt(Math.round(s.gpu) + '%', 1160, 122, 60, AM, 'right', true, M); bar(772, 170, 388, 28, s.gpu, 32);
  [['Hot spot', deg(s.hot)], ['Memory temp', deg(s.gpuT + 7)], ['GPU power', Math.round(60 + s.gpu * 2.9) + ' W'], ['Core clock', Math.round(900 + s.gpu * 17) + ' MHz']].forEach(([n, v], i) => { const y = 248 + i * 34; txt(n + ' ' + '.'.repeat(36 - n.length - v.length), 772, y, 15, MU, 'left', false, M); txt(v, 1160, y, 15, AM, 'right', true, M); });
  for (let y = 1.5; y < H; y += 3) line([0, y], [W, y], 'rgba(0,0,0,.2)');
  const y = s.t * 90 % (H + 160) - 80, b = g.createLinearGradient(0, y, 0, y + 80); b.addColorStop(0, 'rgba(120,255,140,0)'); b.addColorStop(.8, 'rgba(120,255,140,.09)'); b.addColorStop(1, 'rgba(120,255,140,0)'); box(0, y, W, 80, b);
}

// ---- phone versions ----
function reactorN() {
  const px = 14, py = 130, pw = 472, ph = 338;
  box(px - 3, py - 3, pw + 6, ph + 6, '#325464', 10); const water = g.createLinearGradient(0, py, 0, py + ph); water.addColorStop(0, '#0a344a'); water.addColorStop(1, '#04121e'); box(px, py, pw, ph, water, 8);
  glow(250, py + ph * .65, 290, 250, '40,170,255', .2 + Math.min(1, (s.ccd[0] + s.ccd[1]) / 120) * .4);
  cores.forEach((c, i) => {
    const gr = i >> 3, x = px + 20 + (i % 8) * 57, y0 = py + 32 + gr * 164, y1 = y0 + 90, w = 30, v = c.u, f = Math.max(w, (y1 - y0 - 8) * v / 100), top = y1 - 4 - f, cx = x + w / 2, col = mix(RT[gr], [255, 138, 56], (v - 55) / 40);
    box(x, y0, w, y1 - y0, 'rgba(2,10,18,.8)', 15); glow(cx, top + f / 2, w * 1.5, f / 2 + w, RT[gr].join(), .15 + .6 * Math.min(1, v / 70)); box(x + 3, top, w - 6, f, rgb(col), 12);
    box(x - 2, y1 - 4, w + 4, 8, '#768e9a', 2); box(x - 2, y0 - 4, w + 4, 8, '#768e9a', 2);
    const p = (s.t * (.16 + v / 260) + i * .37) % 1; oval(cx + 20, y1 - p * 90, 2.4, 2.4, null, `rgba(190,236,255,${.75 * (1 - p)})`);
    txt('C' + i, cx, y1 + 22, 16, '#8ab', 'center', true); txt(Math.round(v) + '%', cx, y1 + 42, 17, '#eafaff', 'center', true);
  });
  const rx = 250, ry = 556, R = 76, heat = mix([176, 128, 255], [255, 150, 84], (s.hot - 55) / 45);
  oval(rx, ry, R, R, '#081822', '#2c5468', 2);
  for (let i = 0; i < 40; i++) { const a = -Math.PI / 2 + (i + .5) * TAU / 40, on = i < s.gpu * .4; line([rx + 58 * Math.cos(a), ry + 58 * Math.sin(a)], [rx + 72 * Math.cos(a), ry + 72 * Math.sin(a)], on ? rgb(heat) : '#22485c', on ? 6 : 4); }
  txt(deg(s.gpuT), rx, ry + 8, 36, '#eafaff', 'center', true); txt(Math.round(s.gpu) + '%', rx, ry + 32, 17, '#82aaba', 'center');
  txt('CCD 0', 30, ry, 17, rgb(RT[0]), 'left', true); txt(Math.round(s.ccd[0]) + '%', 30, ry + 26, 22, '#eafaff', 'left', true);
  txt('CCD 1', 470, ry, 17, rgb(RT[1]), 'right', true); txt(Math.round(s.ccd[1]) + '%', 470, ry + 26, 22, '#eafaff', 'right', true);
  heads('#eafaff', '#82aaba');
}
function cityN() {
  const low = 558, road = 612, sky = g.createLinearGradient(0, 0, 0, low); sky.addColorStop(0, '#090d1e'); sky.addColorStop(1, '#3a2c58'); box(0, 0, W, low, sky);
  for (let i = 0; i < 60; i++) oval(i * 397 % 1213 / 1213 * W, i * 211 % 487 / 487 * 300, 1, 1, `rgba(210,220,255,${.2 + i * 37 % 150 / 255})`);
  glow(270, 70, 70, 70, '220,226,255', .35); oval(270, 70, 20, 20, '#e8eaf6');
  const tower = (x, ground, w, t, tint, load, cols, rows) => {
    const y = ground - t; box(x, y, w, t, '#181f38'); box(x - 2, y - 3, w + 4, 4, rgb(mix(tint, [40, 50, 84], .45)));
    const cw = w / (cols + .5), ch = t / (rows + .8), n = cols * rows, on = Math.ceil(load / 100 * n);
    for (let i = 0; i < n; i++) box(x + cw * (i % cols + .42), y + ch * ((i / cols | 0) + .7), cw * .62, ch * .52, (i * 7919 + 13) % n < on ? rgb(tint) : '#262f4e');
  };
  [0, 1].forEach(gr => {
    const ground = gr ? low : 340;
    for (let c = 0; c < 8; c++) { const i = gr * 8 + c, x = 14 + c * 45, t = 165 * (.66 + i * 37 % 11 / 11 * .34); tower(x, ground, 36, t, CT[gr], cores[i].u, 3, t / 15 | 0); txt(Math.round(cores[i].u) + '%', x + 18, ground - t - 9, 15, '#f3f2fb', 'center', true); }
    txt('CCD ' + gr + ', ' + Math.round(s.ccd[gr]) + '% busy', 190, ground + 24, 17, rgb(CT[gr]), 'center', true);
  });
  tower(390, low, 96, 385, BIG, s.gpu, 7, 26); txt('GPU ' + Math.round(s.gpu) + '%', 438, low + 24, 17, rgb(BIG), 'center', true);
  const lamp = mix([120, 230, 160], [255, 84, 72], (s.hot - 50) / 30); box(437, 156, 3, 18, '#60648c'); oval(438, 154, 4, 4, rgb(lamp));
  box(0, low + 36, W, H - low - 36, '#0c0f1d'); box(0, road - 11, W, 22, '#181c2e');
  travel += (s.t - last) * (40 + (s.ccd[0] + s.ccd[1]) * 2.5); last = s.t;
  for (let i = 0; i < 9; i++) { const right = i % 2 === 0, run = (travel * (.8 + i % 5 * .12) + i * 173) % (W + 80) - 40, x = right ? run : W - run, y = road + (right ? 5 : -5); box(x - 9, y - 3, 18, 6, '#3a4262', 2); box(x + (right ? 7 : -10), y - 2, 3, 4, '#fff0c8'); }
  heads('#f3f2fb', '#b4b6d8');
}
function clusterN() {
  const small = (x, i, value, name, sub) => { g.save(); g.translate(x, 122); g.scale(.66, .66); dial(0, 0, i, value, name, sub, 22); g.restore(); };
  small(127, 0, s.cpuT, 'CPU', Math.round((s.ccd[0] + s.ccd[1]) / 2) + '% busy'); small(373, 1, s.hot, 'GPU hot spot', Math.round(s.gpu) + '% busy');
  box(14, 254, 472, 100, '#544e46', 16); box(16, 257, 468, 95, '#0c1410', 15);
  txt(Math.round(s.gpu) + '%', 36, 325, 60, '#b9f5cf', 'left', true, M); txt('graphics load', 464, 312, 18, '#b9f5cf', 'right', false, M);
  const tints = ['#ff8a4f', '#e9dcc4'];
  for (let k = 0; k < 2; k++) {
    const y = 368 + k * 136; box(14, y, 472, 128, '#675f55', 14); box(14, y + 1.4, 472, 127, '#36322d', 14);
    txt('CCD ' + k, 28, y + 24, 17, '#f3efe8', 'left', true); txt(Math.round(s.ccd[k]) + '% busy', 472, y + 24, 17, '#cfc8bc', 'right');
    for (let c = 0; c < 8; c++) { const v = cores[k * 8 + c].u, x = 24 + c * 57, lit = Math.max(1, Math.round(v / 100 * 8)); box(x, y + 34, 50, 64, '#0c0b0a', 4); for (let n = 0; n < 8; n++) box(x + 6, y + 98 - (n + 1) * 8 + 1.6, 38, 5, n < lit ? tints[k] : '#2b2824'); txt(Math.round(v) + '%', x + 25, y + 118, 17, '#f3efe8', 'center', true); }
  }
}
function terminalN() {
  const GR = '#76ff8c', AM = '#ffc854', MU = '#64aa73';
  const frame = (y, h, title) => { g.strokeStyle = '#348042'; g.lineWidth = 1.4; g.strokeRect(12, y, 476, h); g.font = `600 17px ${M}`; box(26, y - 10, g.measureText(' ' + title + ' ').width, 20, '#030a05'); txt(' ' + title + ' ', 26, y + 6, 17, GR, 'left', true, M); };
  const bar = (x, y, w, h, v, n) => { for (let i = 0; i < n; i++) { const bw = w / n, on = i < Math.max(1, v / 100 * n); box(x + i * bw, y, bw * .72, h, on ? i >= n * .85 ? '#ff705c' : i >= n * .6 ? AM : GR : '#183e20'); } };
  frame(24, 390, 'PROCESSOR'); frame(440, 188, 'GRAPHICS  RX 7900 XTX');
  txt(deg(s.cpuT), 30, 92, 52, GR, 'left', true, M); txt(Math.round((s.ccd[0] + s.ccd[1]) / 2) + '%', 470, 92, 52, AM, 'right', true, M);
  cores.forEach((c, i) => { const col = i >> 3, x = 28 + col * 232, y = 144 + (i % 8) * 33; if (!(i % 8)) txt('CCD ' + col + '  ' + Math.round(s.ccd[col]) + '%', x, 126, 17, AM, 'left', true, M); txt('C' + i, x, y + 15, 17, GR, 'left', true, M); bar(x + 40, y + 2, 116, 16, c.u, 10); txt(Math.round(c.u) + '%', x + 212, y + 15, 17, '#c8ffd0', 'right', false, M); });
  txt(deg(s.gpuT), 30, 510, 52, GR, 'left', true, M); txt(Math.round(s.gpu) + '%', 470, 510, 52, AM, 'right', true, M); bar(30, 530, 440, 24, s.gpu, 24);
  txt('Hot spot', 30, 590, 18, MU, 'left', false, M); txt(deg(s.hot), 210, 590, 18, AM, 'right', true, M); txt('Power', 290, 590, 18, MU, 'left', false, M); txt(Math.round(60 + s.gpu * 2.9) + ' W', 470, 590, 18, AM, 'right', true, M);
  for (let y = 1.5; y < H; y += 3) line([0, y], [W, y], 'rgba(0,0,0,.18)');
}

// ---- loop, theme switching ----
const SCENES = { 'inside-the-chip': [chip, '#090d14'], 'event-horizon': [horizon, '#0a0810'], 'reactor': [reactor, '#04121a', reactorN], 'night-city': [city, '#090d1e', cityN], 'instrument-cluster': [cluster, '#151310', clusterN], 'retro-terminal': [terminal, '#030a05', terminalN] };
let theme = 'inside-the-chip', running = !matchMedia('(prefers-reduced-motion: reduce)').matches, visible = true, prev = performance.now();
const pause = document.getElementById('scene-pause');
function draw() {
  const dpr = Math.min(2, devicePixelRatio || 1), cw = cv.clientWidth; if (!cw) return;
  narrow = cw < 620; W = narrow ? 500 : 1200; H = narrow ? 640 : 600; cv.style.aspectRatio = W + ' / ' + H;
  const pw = Math.round(cw * dpr), ph = Math.round(pw * H / W); if (cv.width !== pw || cv.height !== ph) { cv.width = pw; cv.height = ph; }
  g.setTransform(pw / W, 0, 0, pw / W, 0, 0); box(0, 0, W, H, SCENES[theme][1]); ((narrow && SCENES[theme][2]) || SCENES[theme][0])();
}
function frame(now) { const dt = Math.min(.1, (now - prev) / 1000); prev = now; if (running && visible && !document.hidden) { step(dt); draw(); } requestAnimationFrame(frame); }
function setTheme(key) {
  if (!SCENES[key]) return; theme = key; document.documentElement.dataset.theme = key;
  document.querySelectorAll('[data-scene]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.scene === key)));
  cv.setAttribute('aria-label', 'Animated demo of the ' + NAMES[key] + ' dashboard style, with simulated readings');
  try { localStorage.setItem('rs-theme', key); } catch (e) { /* private mode */ }
  draw();
}
document.querySelectorAll('[data-scene]').forEach(b => b.addEventListener('click', () => setTheme(b.dataset.scene)));
if (pause) { const label = () => pause.textContent = running ? 'Pause animation' : 'Play animation'; label(); pause.addEventListener('click', () => { running = !running; label(); }); }
new IntersectionObserver(e => visible = e[0].isIntersecting).observe(cv);
addEventListener('resize', draw);
for (let i = 0; i < 40; i++) step(.1);
let saved; try { saved = new URLSearchParams(location.search).get('theme') || localStorage.getItem('rs-theme'); } catch (e) { /* private mode */ }
setTheme(SCENES[saved] ? saved : theme);
requestAnimationFrame(frame);

// ---- "why did it stutter" example strip ----
const strip = document.getElementById('frame-strip');
if (strip) {
  const causes = { 14: ['Storage stall', 'The game was waiting on a drive read when this frame was due.'], 37: ['Background app', 'Another program took processor time in the middle of your game.'], 58: ['Slow driver', 'A driver held the processor longer than it should have.'], 79: ['Nothing found', 'Nothing measured explains this one, so the report says so plainly instead of guessing.'] };
  const title = document.getElementById('cause-title'), body = document.getElementById('cause-body');
  const show = (btn, c) => { strip.querySelectorAll('button').forEach(b => b.setAttribute('aria-pressed', String(b === btn))); title.textContent = c[0]; body.textContent = c[1]; };
  for (let i = 0; i < 92; i++) {
    const c = causes[i], el = document.createElement(c ? 'button' : 'i');
    el.style.height = (c ? 70 + i % 3 * 12 : 18 + (i * 37 % 11)) + '%';
    if (c) { el.type = 'button'; el.setAttribute('aria-label', 'Slow frame: ' + c[0]); el.addEventListener('click', () => show(el, c)); }
    strip.appendChild(el); if (i === 14) show(el, c);
  }
}
const gaming = document.getElementById('tab-gaming'); if (gaming) gaming.click();
})();
