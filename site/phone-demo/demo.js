// Interactive mock of RevoScope Phone. Sample data only: no network, no PC.
(() => {
if (/[?&]embed\b/.test(location.search)) document.documentElement.classList.add('embed'), document.body.classList.add('embed');
 const $ = (s, e = document) => e.querySelector(s), $$ = (s, e = document) => [...e.querySelectorAll(s)];
const THEMES = { // title, back, panel, text, muted, accent (same values as the app's Theme.kt)
  'event-horizon': ['Event Horizon', '#0a0810', '#191326', '#f6efe8', '#aaa0be', '#ffb45c'],
  'inside-the-chip': ['Inside the Chip', '#090d14', '#151d2d', '#eef4f8', '#8ea0b4', '#60d6de'],
  'reactor': ['Reactor', '#04121a', '#0c2633', '#eafaff', '#82aaba', '#5ce2ff'],
  'night-city': ['Night City', '#090d1e', '#181e39', '#f3f2fb', '#969abc', '#ffce78'],
  'instrument-cluster': ['Instrument Cluster', '#151310', '#2a2622', '#f3efe8', '#aaa092', '#ff8a4f'],
  'retro-terminal': ['Retro Terminal', '#030a05', '#0b1a0f', '#c8ffd0', '#64aa73', '#76ff8c'] };
let theme = 'inside-the-chip', tab = 0, sub = null, game = false, filter = 0;
const motion = !matchMedia('(prefers-reduced-motion: reduce)').matches;
const v = { cpuT: 47, gpuT: 37, cpuLoad: 4, gpuLoad: 21, cpuW: 58, gpuW: 96, cpuClk: 5.55, gpuClk: 1.4, hot: 48, vram: 4.2, mem: 30, memGB: 18.8, stick: 37, fps: 0, cores: Array(16).fill(4) };
const reports = [
  ['Call of Duty HQ', 'Dec 30, 11:34 PM, 1% low 61, 152 stutters', 176, 1],
  ['Call of Duty HQ', 'Dec 30, 11:06 PM, 1% low 59, 210 stutters', 163, 1],
  ['Hunt Showdown 1896', 'Dec 30, 5:40 PM, 1% low 117, 308 stutters', 173, 2]];
function step() {
  const near = (k, goal, jitter) => v[k] += (goal - v[k]) * .25 + (Math.random() - .5) * jitter;
  near('cpuT', game ? 68 : 47, 1.2); near('gpuT', game ? 64 : 37, 1); near('hot', game ? 82 : 48, 1.5);
  near('cpuLoad', game ? 34 : 5, 3); near('gpuLoad', game ? 97 : 20, 4); near('cpuW', game ? 112 : 58, 5);
  near('gpuW', game ? 339 : 96, 8); near('cpuClk', game ? 5.4 : 5.55, .08); near('gpuClk', game ? 2.65 : 1.4, .08);
  near('vram', game ? 11.6 : 4.2, .1); near('mem', game ? 46 : 30, .4); near('memGB', game ? 28.9 : 18.8, .2); near('stick', game ? 45 : 37, .2);
  v.fps = game ? (v.fps || 171) + (171 - (v.fps || 171)) * .2 + (Math.random() - .5) * 14 : 0;
  v.cores = v.cores.map((c, i) => Math.max(0, Math.min(100, c + ((game ? (i < 8 ? 55 : 12) : 5) - c) * .3 + (Math.random() - .5) * (game ? 22 : 5))));
}
const n0 = (k, u) => () => Math.round(v[k]) + u, n1 = (k, u) => () => v[k].toFixed(1) + u;
const fmt = { cpuT: n0('cpuT', '\u00b0'), gpuT: n0('gpuT', '\u00b0'), cpuBusy: n0('cpuLoad', '% busy'),
  gpuBusy: () => `${Math.round(v.gpuLoad)}% busy, hot spot ${Math.round(v.hot)}\u00b0`,
  cpuLoad: n1('cpuLoad', ' %'), gpuLoad: n0('gpuLoad', ' %'), cpuW: n0('cpuW', ' W'), gpuW: n0('gpuW', ' W'),
  cpuClk: () => v.cpuClk.toFixed(2) + ' GHz', gpuClk: () => v.gpuClk.toFixed(2) + ' GHz', hot: n0('hot', ' \u00b0C'),
  vram: n1('vram', ' GB'), mem: n0('mem', ' %'), memGB: n1('memGB', ' GB'), stick: n0('stick', ' \u00b0C'), fps: n0('fps', '') };
const part = { cpuLoad: () => v.cpuLoad, gpuLoad: () => v.gpuLoad, cpuW: () => v.cpuW / 1.7, gpuW: () => v.gpuW / 3.55, cpuClk: () => v.cpuClk / 5.7 * 100, gpuClk: () => v.gpuClk / 2.9 * 100, hot: () => v.hot, vram: () => v.vram / .24, mem: () => v.mem, memGB: () => v.memGB / .64, stick: () => v.stick };
const k = n => `<span data-k="${n}"></span>`;
const card = (html, act = '', cls = '') => `<button class="card ${cls}" ${act}>${html}</button>`;
const history = n => `data-note="${n}|On your own PC, tapping a reading opens its history graph."`;
const wireless = () => `<div class="two">${[['Audeze Maxwell 2', 92], ['Razer Basilisk V3 Pro', 77]].map(([n, p]) => card(`<small>${n}</small><span class="batt"><i style="width:${p}%"></i></span><b>${p} %</b>`, history(n))).join('')}</div>`;
const gameStats = () => `<div class="row">${[['121', '1% low'], ['5.8 ms', 'Frame time'], ['3', 'Stutters']].map(([a, b]) => `<div><b>${a}</b><small>${b}</small></div>`).join('')}</div>`;
const item = (n, s, r, act = '') => `<button class="item" ${act}><span>${n}${s ? `<small>${s}</small>` : ''}</span><b>${r}</b></button>`;
function dash() {
  return wireless() + `<iframe id="scene" src="scene.html" title="Live picture" tabindex="-1"></iframe>` +
    (game ? card(`<div class="row"><div><span class="big" style="font-size:36px">${k('fps')}</span><small>FPS</small></div>${gameStats()}</div>`, history('FPS'), 'fps')
      : card(`<small>Last game</small><div class="row"><b>${reports[0][0]}</b><span class="big">${reports[0][2]} FPS</span></div><small>${reports[0][1]}</small>`, 'data-report="0"'));
}
function live() {
  const dial = (id, label, name) => card(`<svg viewBox="0 0 100 100"><circle cx="50" cy="50" r="42" stroke="var(--line)" stroke-dasharray="198 264" transform="rotate(135 50 50)"/><circle data-a="${id}" cx="50" cy="50" r="42" stroke="var(--accent)" transform="rotate(135 50 50)"/><text x="52" y="60" data-k="${id}"></text></svg><b style="display:block">${label}</b><small>${name}</small>`, history(label + ' temperature'), 'dial');
  const tiles = [['cpuLoad', 'CPU load'], ['gpuLoad', 'GPU load'], ['cpuW', 'CPU power'], ['gpuW', 'GPU power'], ['cpuClk', 'CPU clock'], ['gpuClk', 'GPU clock'], ['hot', 'GPU hot spot'], ['vram', 'GPU memory'], ['mem', 'Memory in use'], ['memGB', 'Memory used'], ['stick', 'Hottest memory stick']];
  return wireless() + (game ? card(`<span class="big" style="font-size:40px">${k('fps')}</span> FPS${gameStats()}`, history('FPS'), 'fps') : '') +
    `<div class="two">${dial('cpuT', 'CPU', 'AMD Ryzen 9 9950X3D')}${dial('gpuT', 'GPU', 'AMD Radeon RX 7900 XTX')}</div><div class="two">${tiles.map(([id, n], i) => card(`<div class="row"><small>${n}</small><b>${k(id)}</b></div><div class="bar"><i data-b="${id}"></i></div>`, history(n) + (i === 10 ? ' style="grid-column:1/-1"' : ''))).join('')}</div>`;
}
function reportsPage() {
  const rows = reports.map((r, i) => [r, i]).filter(([r]) => !filter || r[3] === filter);
  return `<button class="wide" id="capture">${game ? 'Stop Capture' : 'Start Capture'}</button><small style="color:var(--accent)">${game ? 'Recording the demo game.' : 'Start a game on the PC first.'}</small><input class="find" id="find" placeholder="Search" aria-label="Search reports"><div class="chips">${['All', 'Sessions', 'Captures'].map((n, i) => `<button data-filter="${i}" aria-pressed="${filter === i}">${n}</button>`).join('')}</div><small>${rows.length} in total</small>` + rows.map(([r, i]) => item(r[0], r[1], r[2] + ' FPS', `data-report="${i}" data-find`)).join('');
}
const GROUPS = {
  '': [['Unlock', 'go_unlock'], ['Lock', 'go_lock'], ['Sleep', 'go_sleep'], ['Power', 'go_power'], ['Sound', 'go_sound'], ['Display', 'go_display'], ['Mouse', 'go_mouse'], ['Keyboard', 'go_keyboard']],
  Hardware: [['Sensors', 'tab_sensors'], ['CPU Cores', 'go_cores'], ['System', 'go_specs'], ['Storage', 'go_storage'], ['Drivers', 'go_drivers']],
  Performance: [['Tests', 'tab_tests'], ['Game Reports', 'go_reports'], ['Capture', 'go_capture'], ['Graphics & Power', 'go_gaming']],
  Windows: [['Processes', 'go_procs'], ['Services', 'go_svcs'], ['Startup Apps', 'go_boots'], ['Installed Apps', 'go_apps'], ['Disk Cleanup', 'go_clean'], ['Crash History', 'go_crashes']],
  Network: [['Speed Test', 'go_speed'], ['Network Health', 'go_health'], ['Connections', 'go_conns']],
  RevoScope: [['Undo Changes', 'go_undo'], ['Alerts', 'go_alerts'], ['App Updates', 'go_updates']] };
const morePage = () => Object.entries(GROUPS).map(([g, l]) => `${g ? `<h4>${g}</h4>` : ''}<div class="tiles ${g ? 'three' : ''}">${l.map(([n, i]) => `<button data-open="${n}">${ICONS[i] || ''}<span>${n}</span></button>`).join('')}</div>`).join('') + '<small>Tap any reading on Live or Sensors to see its history.</small>';
const slider = (n, val, unit, min = 0, max = 100) => `<div class="card"><div class="row"><span>${n}</span><b><output>${val}</output> ${unit}</b></div><input type="range" min="${min}" max="${max}" value="${val}" aria-label="${n}"></div>`;
const pick = (n, list, on) => `<small>${n}</small><div class="chips">${list.map((x, i) => `<button data-pick aria-pressed="${i === on}">${x}</button>`).join('')}</div>`;
const rows = l => l.map(([a, b, c]) => item(a, b, c)).join('');
const SUBS = {
  'Sound': () => slider('PC volume', 42, '%') + slider('Headset', 70, '%') + slider('Microphone', 85, '%') + pick('Output', ['Headset', 'Speakers', 'Monitor'], 0) + slider('Discord', 60, '%'),
  'Display': () => slider('Brightness', 65, '%') + pick('Refresh rate', ['60 Hz', '144 Hz', '240 Hz'], 2) + pick('HDR', ['Off', 'On'], 1),
  'Mouse': () => slider('DPI', 800, '', 100, 3200) + pick('Polling rate', ['500 Hz', '1000 Hz', '4000 Hz'], 1),
  'Keyboard': () => pick('Polling rate', ['125 Hz', '500 Hz', '1000 Hz'], 2) + pick('Fn-lock', ['Off', 'On'], 0) + slider('Backlight', 50, '%'),
  'Sensors': () => [['CPU temperature', 'cpuT'], ['CPU power', 'cpuW'], ['CPU clock', 'cpuClk'], ['CPU load', 'cpuLoad'], ['GPU temperature', 'gpuT'], ['GPU hot spot', 'hot'], ['GPU power', 'gpuW'], ['GPU clock', 'gpuClk'], ['GPU memory', 'vram'], ['Memory used', 'mem'], ['Hottest memory stick', 'stick']].map(([n, id]) => item(n, '', k(id), history(n))).join(''),
  'CPU Cores': () => `<div class="two">${v.cores.map((c, i) => `<div class="card"><div class="row"><small>Core ${i}</small><b data-c="${i}"></b></div><div class="bar"><i data-cb="${i}"></i></div></div>`).join('')}</div>`,
  'System': () => rows([['Processor', 'AMD Ryzen 9 9950X3D', ''], ['Graphics', 'AMD Radeon RX 7900 XTX', ''], ['Memory', '64 GB DDR5', ''], ['Windows', 'Windows 11', '']]),
  'Storage': () => rows([['System drive (C:)', 'NVMe, sample data', 'Good'], ['Games drive (D:)', 'NVMe, sample data', 'Good']]),
  'Processes': () => rows(game ? [['Demo game', 'CPU 31 %', '9.8 GB'], ['Discord', 'CPU 1 %', '0.4 GB']] : [['Web browser', 'CPU 1 %', '1.3 GB'], ['Discord', 'CPU 1 %', '0.4 GB']]),
  'Game Reports': () => reports.map((r, i) => item(r[0], r[1], r[2] + ' FPS', `data-report="${i}"`)).join(''),
  'Search': () => `<input class="find" id="find" placeholder="Search" aria-label="Search">` + Object.values(GROUPS).flat().map(([n]) => item(n, '', '\u203a', `data-open="${n}" data-find`)).join('') };
const body = $('#body');
function draw(from = 0) {
  const t = THEMES[theme], css = (n, x) => document.documentElement.style.setProperty('--' + n, x);
  ['back', 'panel', 'text', 'muted', 'accent'].forEach((n, i) => css(n, t[i + 1]));
  css('line', `color-mix(in srgb,${t[2]} 75%,${t[4]})`); css('dim', `color-mix(in srgb,${t[2]} 75%,${t[5]})`);
  body.innerHTML = `<div class="page" style="--from:${from * 40}px">${sub ? SUBS[sub]() : [dash, live, reportsPage, morePage][tab]()}</div>`;
  $('#title').textContent = sub || 'DEMO-PC'; $('#back').hidden = !sub; $('#tabs').hidden = !!sub;
  $('#tabs').innerHTML = [['Dashboard', 'tab_dash'], ['Live', 'tab_live'], ['Reports', 'go_reports'], ['More', 'tab_more']].map(([n, i], x) => `<button role="tab" data-tab="${x}" aria-selected="${x === tab}">${ICONS[i] || ''}${n}</button>`).join('');
  $('#game').textContent = game ? 'Stop the demo game' : 'Start a demo game';
  $('#themes').innerHTML = Object.entries(THEMES).map(([key, x]) => `<button data-theme="${key}" aria-pressed="${key === theme}"><i style="background:${x[5]}"></i>${x[0]}</button>`).join('');
  const s = $('#scene'); if (s) s.onload = paint;
  paint();
}
function paint() {
  $$('[data-k]', body).forEach(e => e.textContent = fmt[e.dataset.k]());
  $$('[data-b]', body).forEach(e => e.style.width = Math.min(100, part[e.dataset.b]()) + '%');
  $$('[data-a]', body).forEach(e => e.style.strokeDasharray = `${198 * Math.min(1, v[e.dataset.a] / 100)} 264`);
  $$('[data-c]', body).forEach(e => e.textContent = Math.round(v.cores[e.dataset.c]) + '%');
  $$('[data-cb]', body).forEach(e => e.style.width = v.cores[e.dataset.cb] + '%');
  const s = $('#scene');
  if (s) s.contentWindow.postMessage({ theme, motion, cores: v.cores.slice(), ccd: true, cpu: 'Ryzen 9 9950X3D', gpuName: 'RX 7900 XTX', cpuT: v.cpuT, gpuT: v.gpuT, gpu: v.gpuLoad, hot: v.hot, watts: v.gpuW }, '*');
}
function sheet(title, html) {
  $('#sheet').innerHTML = `<h3>${title}</h3>${html}<button class="ok" data-close>Close</button>`;
  $('#shade').hidden = false; $('#sheet .ok').focus({ preventScroll: true });
}
const close = () => $('#shade').hidden = true;
function go(i) { if (i === tab && !sub) return; const from = i > tab ? 1 : -1; tab = i; sub = null; draw(from); }
function open(name) {
  if (SUBS[name]) { sub = name; return draw(1); }
  if (name === 'Capture') return go(2);
  if (['Lock', 'Sleep', 'Power', 'Unlock'].includes(name)) return sheet(name, '<p>Demo only, so nothing happens. In the real app this is checked with your fingerprint or PIN.</p>');
  sheet(name, '<p>This page needs your own PC. Install RevoScope and pair your phone to use it.</p>');
}
function setGame(on) { game = on; for (let i = 0; i < 8; i++) step(); draw(); }
document.addEventListener('click', e => {
  if (e.target.id === 'shade') return close();
  const b = e.target.closest('button'); if (!b) return;
  const d = b.dataset;
  if ('close' in d) close();
  else if (d.tab) go(+d.tab);
  else if (d.theme) { theme = d.theme; close(); draw(); }
  else if (d.open) open(d.open);
  else if (d.filter) { filter = +d.filter; draw(); }
  else if (d.report) { const r = reports[d.report]; sheet(r[0], `<p>${r[1]}\nAverage ${r[2]} FPS\n\nSample report.</p>`); }
  else if (d.note) { const [t, x] = d.note.split('|'); sheet(t, `<p>${x}</p>`); }
  else if ('pick' in d) $$('[data-pick]', b.parentNode).forEach(x => x.setAttribute('aria-pressed', x === b));
  else if (b.id === 'game' || b.id === 'capture') setGame(!game);
  else if (b.id === 'back') { sub = null; draw(-1); }
  else if (b.id === 'menu') sheet('Theme', Object.entries(THEMES).map(([key, x]) => item(x[0], '', key === theme ? '\u25cf' : '', `data-theme="${key}"`)).join(''));
});
document.addEventListener('input', e => {
  if (e.target.type === 'range') $('output', e.target.parentNode).textContent = e.target.value;
  if (e.target.id === 'find') { const q = e.target.value.toLowerCase(); $$('[data-find]', body).forEach(x => x.hidden = !x.textContent.toLowerCase().includes(q)); }
});
document.addEventListener('keydown', e => { if (e.key === 'Escape') close(); });
let start = null, swiped = false;
body.addEventListener('pointerdown', e => { swiped = false; start = e.target.closest('input') ? null : [e.clientX, e.clientY]; });
body.addEventListener('dragstart', e => e.preventDefault());
addEventListener('pointerup', e => {
  if (!start || sub) return start = null;
  const x = e.clientX - start[0], y = e.clientY - start[1]; start = null;
  if (Math.abs(x) > 60 && Math.abs(x) > Math.abs(y) * 1.5) { swiped = true; const i = tab + (x < 0 ? 1 : -1); if (i >= 0 && i <= 3) go(i); }
});
body.addEventListener('click', e => { if (swiped) { e.stopPropagation(); swiped = false; } }, true);
$$('[data-icon]').forEach(e => e.innerHTML = ICONS[e.dataset.icon] || '');
draw();
setInterval(() => { if (!document.hidden) { step(); paint(); } }, 900);
})();
