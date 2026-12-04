// Generates looping, script-free animated SVGs (SMIL) of NCafe's flows, for the README and the docs site.
// Run: node tools/diagrams/animations.mjs   → rewrites one SVG per scenario in images/
import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const OUT = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'images');
const W = 1200, H = 760;

const C = {
  card: '#0d1424', cardStroke: '#1f2b44', frame: '#111b30', frameStroke: '#283650', node: '#18243b', nodeStroke: '#34435f',
  text: '#e5ebf5', muted: '#8d9bb5', line: '#2b3a58',
  browser: '#38bdf8', cashier: '#60a5fa', barista: '#fbbf24', kurrent: '#a78bfa', rabbit: '#fb923c', redis: '#fb7185',
  gateway: '#2dd4bf', worker: '#cbd5e1', code: '#7dd3fc', err: '#f43f5e',
};
const KIND = { http: '#38bdf8', event: '#a78bfa', msg: '#fb923c', hub: '#4ade80', rm: '#fb7185', err: '#f43f5e' };
const SANS = "'Segoe UI', -apple-system, BlinkMacSystemFont, 'Helvetica Neue', Arial, sans-serif";
const MONO = "ui-monospace, 'SF Mono', 'Cascadia Mono', Consolas, Menlo, monospace";

// Boxes: [x, y, w, h]
const N = {
  browser: [20, 64, 180, 456], pCashier: [32, 92, 156, 108], pPickup: [32, 212, 156, 80], tab1: [32, 330, 156, 86], tab2: [32, 426, 156, 86],
  gateway: [222, 64, 50, 456],
  capi: [296, 92, 200, 198], pay: [308, 240, 176, 36], r1: [296, 330, 200, 80], r2: [296, 430, 200, 80],
  kurrent: [530, 64, 200, 456], esOrder: [542, 92, 176, 198], esBarista: [542, 330, 176, 180],
  cWorker: [766, 92, 180, 140], cRelay: [778, 120, 156, 42], cProj: [778, 176, 156, 42],
  bWorker: [766, 330, 180, 140], bRelay: [778, 358, 156, 42], bProj: [778, 414, 156, 42],
  rabbit: [980, 64, 200, 456], xCashier: [992, 92, 176, 38],
  qPlaced: [996, 142, 172, 24], qCanceled: [996, 172, 172, 24], qRemake: [996, 202, 172, 24],
  qStarted: [996, 344, 172, 24], qPrepared: [996, 374, 172, 24], xBarista: [992, 420, 176, 38],
  redis: [296, 540, 884, 72], bp: [308, 556, 176, 44], rmOrder: [542, 556, 176, 44], rmBarista: [778, 556, 156, 44],
};

// Routes 'from>to': polyline points. Tokens travel along them.
const toR1 = y => [[996, y], [964, y], [964, 304], [420, 304], [420, 330]];
const toR2 = y => [[996, y], [964, y], [964, 304], [508, 304], [508, 470], [496, 470]];
const toCapi = y => [[996, y], [972, y], [972, 318], [460, 318], [460, 290]];
const R = {
  'pCashier>capi': [[188, 146], [296, 146]],
  'pPickup>capi': [[188, 252], [296, 252]],
  'capi>pay': [[396, 182], [396, 240]],
  'capi>esOrder': [[496, 170], [542, 170]],
  'capi>rmOrder': [[496, 276], [516, 276], [516, 526], [600, 526], [600, 556]],
  'esOrder>cRelay': [[718, 141], [778, 141]],
  'esOrder>cProj': [[718, 197], [778, 197]],
  'cProj>rmOrder': [[778, 210], [754, 210], [754, 532], [660, 532], [660, 556]],
  'cRelay>xCashier': [[934, 141], [992, 111]],
  'xCashier>qPlaced': [[1168, 111], [1174, 111], [1174, 154], [1168, 154]],
  'xCashier>qCanceled': [[1168, 111], [1174, 111], [1174, 184], [1168, 184]],
  'xCashier>qRemake': [[1168, 111], [1174, 111], [1174, 214], [1168, 214]],
  'qPlaced>r1': toR1(154), 'qPlaced>r2': toR2(154), 'qCanceled>r2': toR2(184), 'qRemake>r1': toR1(214),
  'r1>esBarista': [[496, 372], [542, 396]],
  'r2>esBarista': [[496, 462], [542, 440]],
  'esBarista>bRelay': [[718, 379], [778, 379]],
  'esBarista>bProj': [[718, 435], [778, 435]],
  'bProj>rmBarista': [[856, 456], [856, 556]],
  'bRelay>xBarista': [[934, 379], [992, 439]],
  'xBarista>qStarted': [[1168, 439], [1174, 439], [1174, 356], [1168, 356]],
  'xBarista>qPrepared': [[1168, 439], [1174, 439], [1174, 386], [1168, 386]],
  'qStarted>capi': toCapi(356), 'qPrepared>capi': toCapi(386),
  'tab1>r1': [[188, 392], [296, 392]],
  'tab2>r2': [[188, 488], [296, 488]],
  'r1>bp': [[296, 402], [284, 402], [284, 570], [308, 570]],
  'r2>bp': [[396, 510], [396, 556]],
  'bp>tab1': [[308, 588], [247, 588], [247, 362], [188, 362]],
  'bp>tab2': [[308, 588], [247, 588], [247, 458], [188, 458]],
};

// ---------- helpers ----------
const esc = s => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
const r2 = n => Math.round(n * 100) / 100;
const box = (id, o = {}) => { const [x, y, w, h] = N[id]; return rect(x, y, w, h, o); };
function rect(x, y, w, h, { rx = 8, fill = C.node, stroke = C.nodeStroke, sw = 1, dash, opacity, extra = '' } = {}) {
  return `<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="${rx}" fill="${fill}" stroke="${stroke}" stroke-width="${sw}"` +
    (dash ? ` stroke-dasharray="${dash}"` : '') + (opacity !== undefined ? ` opacity="${opacity}"` : '') + `${extra}/>`;
}
function text(x, y, s, { size = 13, fill = C.text, weight, anchor, font = SANS, extra = '' } = {}) {
  return `<text x="${x}" y="${y}" font-family="${font}" font-size="${size}" fill="${fill}"` +
    (weight ? ` font-weight="${weight}"` : '') + (anchor ? ` text-anchor="${anchor}"` : '') + `${extra}>${esc(s)}</text>`;
}
const pathD = pts => 'M' + pts.map(p => p.join(' ')).join(' L');
const segLen = (a, b) => Math.hypot(b[0] - a[0], b[1] - a[1]);
const polyLen = pts => pts.slice(1).reduce((s, p, i) => s + segLen(pts[i], p), 0);
function cut(pts, frac) {
  let left = polyLen(pts) * frac; const out = [pts[0]];
  for (let i = 1; i < pts.length; i++) {
    const l = segLen(pts[i - 1], pts[i]);
    if (l >= left) { const k = left / l; out.push([r2(pts[i - 1][0] + (pts[i][0] - pts[i - 1][0]) * k), r2(pts[i - 1][1] + (pts[i][1] - pts[i - 1][1]) * k)]); return out; }
    left -= l; out.push(pts[i]);
  }
  return out;
}
function wrap(s, max) {
  const words = s.split(' '); const lines = ['']; for (const w of words) {
    const cur = lines[lines.length - 1];
    if (cur && (cur + ' ' + w).length > max) lines.push(w); else lines[lines.length - 1] = cur ? cur + ' ' + w : w;
  }
  return lines;
}

// Opacity over the loop: visible during each [a, b] interval, with short fades.
function opacityAnim(intervals, T, fi = 0.25, fo = 0.2) {
  const pts = [];
  for (const [a, b] of intervals) {
    if (a <= 0.001) pts.push([0, 1]); else { pts.push([a, 0]); pts.push([Math.min(a + fi, b), 1]); }
    if (b >= T - 0.001) pts.push([T, 1]); else { pts.push([Math.max(b - fo, a + fi), 1]); pts.push([b, 0]); }
  }
  if (pts[0][0] > 0) pts.unshift([0, 0]);
  if (pts[pts.length - 1][0] < T) pts.push([T, 0]);
  let last = 0; const kt = [], vs = [];
  for (const [t, v] of pts) { const k = Math.max(last, Math.min(1, t / T)); last = k; kt.push(k.toFixed(5)); vs.push(v); }
  kt[0] = '0'; kt[kt.length - 1] = '1';
  return { initial: pts[0][1], anim: `<animate attributeName="opacity" dur="${r2(T)}s" repeatCount="indefinite" calcMode="linear" keyTimes="${kt.join(';')}" values="${vs.join(';')}"/>` };
}
const timed = (intervals, T, inner, extra = '') => {
  const { initial, anim } = opacityAnim(intervals, T);
  return `<g opacity="${initial}"${extra}>${anim}${inner}</g>`;
};

// ---------- static architecture ----------
function frame(id, label, color, sub) {
  const [x, y, w] = N[id];
  return box(id, { rx: 12, fill: C.frame, stroke: C.frameStroke }) + text(x + 12, y + 19, label, { size: 13, fill: color, weight: 700 }) +
    (sub ? text(x + w - 10, y + 19, sub, { size: 11, fill: C.muted, anchor: 'end' }) : '');
}
function labelled(id, label, color, { size = 12.5, font = SANS, weight = 600, dy } = {}) {
  const [x, y, w, h] = N[id];
  return box(id) + text(x + w / 2, y + (dy ?? h / 2 + size * 0.36), label, { size, fill: color, weight, anchor: 'middle', font });
}
function framesLayer() {
  const s = [];
  s.push(frame('browser', 'Browser', C.browser, 'React SPA'));
  s.push(box('gateway', { rx: 10, fill: C.frame, stroke: C.frameStroke }));
  s.push(frame('kurrent', 'KurrentDB', C.kurrent, 'event store'));
  s.push(frame('rabbit', 'RabbitMQ', C.rabbit));
  s.push(frame('redis', '', C.redis));
  for (const w of ['cWorker', 'bWorker']) s.push(box(w, { rx: 10, fill: C.frame, stroke: C.frameStroke }));
  return s.join('\n');
}
function staticLayer() {
  const s = [];
  s.push(box('pCashier') + text(44, 110, 'Cashier', { size: 12, fill: C.cashier, weight: 700 }));
  s.push(box('pPickup') + text(44, 230, 'Pickup', { size: 12, fill: C.cashier, weight: 700 }));
  s.push(box('tab1') + text(44, 348, 'Barista · tab 1', { size: 12, fill: C.barista, weight: 700 }));
  s.push(box('tab2') + text(44, 444, 'Barista · tab 2', { size: 12, fill: C.barista, weight: 700 }));
  s.push(
    text(252, 306, 'Gateway · YARP', { size: 13, fill: C.gateway, weight: 700, anchor: 'middle', extra: ' transform="rotate(-90 252 306)"' }));
  s.push(box('capi') + text(308, 114, 'Cashier API', { size: 14, fill: C.cashier, weight: 700 }) +
    text(308, 134, 'commands → events', { size: 11, fill: C.muted }));
  s.push(labelled('pay', 'Fake payment gateway', C.muted, { size: 11.5, weight: 500 }));
  for (const [id, n] of [['r1', 1], ['r2', 2]]) {
    const [x, y] = N[id];
    s.push(box(id) + text(x + 12, y + 24, 'Barista API', { size: 14, fill: C.barista, weight: 700 }) + text(x + 12, y + 44, `replica ${n}`, { size: 11, fill: C.muted }));
  }
  s.push(box('esOrder') + text(552, 110, 'order-{id}', { size: 11.5, fill: C.kurrent, font: MONO, weight: 600 }));
  s.push(box('esBarista') + text(552, 348, 'baristaOrder-{id}', { size: 11.5, fill: C.kurrent, font: MONO, weight: 600 }));
  for (const [w, label] of [['cWorker', 'cashier-worker'], ['bWorker', 'barista-worker']]) {
    const [x, y] = N[w];
    s.push(text(x + 12, y + 18, label, { size: 12, fill: C.worker, weight: 700 }));
  }
  s.push(labelled('cRelay', 'Outbox relay', C.text) + labelled('cProj', 'Projection', C.text));
  s.push(labelled('bRelay', 'Outbox relay', C.text) + labelled('bProj', 'Projection', C.text));
  s.push(labelled('xCashier', 'cashier exchange', C.rabbit, { size: 12 }) + labelled('xBarista', 'barista exchange', C.rabbit, { size: 12 }));
  for (const [q, name] of [['qPlaced', 'order_placed'], ['qCanceled', 'order_canceled'], ['qRemake', 'order_remake_requested'],
    ['qStarted', 'order_preparation_started'], ['qPrepared', 'order_prepared']]) {
    const [x, y, w, h] = N[q];
    s.push(rect(x, y, w, h, { rx: 12, fill: '#1d2236', stroke: '#4a3a33' }) + text(x + w / 2, y + 16, name, { size: 10.5, fill: '#fdba74', font: MONO, anchor: 'middle' }));
  }
  s.push(text(1000, 572, 'Redis', { size: 13, fill: C.redis, weight: 700 }) +
    text(1000, 592, 'read models · backplane', { size: 11, fill: C.muted }));
  s.push(labelled('bp', 'SignalR backplane', C.text, { size: 12 }));
  s.push(box('rmOrder') + text(552, 572, 'cashier:order', { size: 11, fill: C.redis, font: MONO }));
  s.push(box('rmBarista') + text(788, 572, 'barista:baristaOrder', { size: 11, fill: C.redis, font: MONO }));
  return s.join('\n');
}
function routesLayer() {
  return Object.values(R).map(p => `<path d="${pathD(p)}" fill="none" stroke="${C.line}" stroke-width="1.5" stroke-linejoin="round"/>`).join('\n');
}

// ---------- dynamic state rendering ----------
const SLOT = {
  pCashier: v => v.map((l, i) => text(44, 134 + i * 20, l, { size: 12, fill: i === 0 ? C.text : C.muted, weight: i === 0 ? 600 : 400 })).join(''),
  pPickup: v => v.map((l, i) => text(44, 254 + i * 20, l, { size: 12, fill: i === 0 ? C.text : C.muted, weight: i === 0 ? 600 : 400 })).join(''),
  tab1: v => ticket(N.tab1, v), tab2: v => ticket(N.tab2, v),
  esOrder: v => events(N.esOrder, v, 7), esBarista: v => events(N.esBarista, v, 6),
  rmOrder: v => text(552, 591, v, { size: 12, fill: C.text, weight: 600 }),
  rmBarista: v => text(788, 591, v, { size: 12, fill: C.text, weight: 600 }),
};
function ticket([x, y], v) {
  if (!v) return text(x + 78, y + 52, 'No open orders', { size: 11.5, fill: C.muted, anchor: 'middle' });
  const tone = { err: C.err, remake: '#c084fc' }[v.tone] ?? C.barista;
  return rect(x + 8, y + 26, 140, 50, { rx: 7, fill: '#2a2414', stroke: tone, sw: 1.2 }) +
    text(x + 16, y + 46, v.n ?? 'Sam · 1 × Flat white', { size: 12, fill: C.text, weight: 600 }) +
    text(x + 16, y + 65, v.s, { size: 11, fill: tone, weight: 600 });
}
function events([x, y], list, max) {
  const shown = list.slice(-max); const hidden = list.length - shown.length;
  let s = hidden ? text(x + 166, y + 18, `+${hidden} earlier`, { size: 10.5, fill: C.muted, anchor: 'end' }) : '';
  shown.forEach((e, i) => {
    const newest = i === shown.length - 1;
    s += text(x + 10, y + 42 + i * 22, `${list.length - shown.length + i + 1}  ${e}`, { size: 11, fill: newest ? '#ddd6fe' : C.muted, font: MONO, weight: newest ? 700 : 400 });
  });
  return s;
}
function badge(id, label) {
  const [x, y, w, h] = N[id];
  const big = id === 'rabbit';
  const pillW = label.length * 7 + 18;
  return (big ? rect(x, y, w, h, { rx: 12, fill: 'rgba(244,63,94,0.14)', stroke: C.err, sw: 2, dash: '6 5' }) : rect(x, y, w, h, { fill: 'rgba(244,63,94,0.10)', stroke: C.err, sw: 1.5, dash: '5 4' })) +
    rect(x + w - pillW - 6, y + 6, pillW, 20, { rx: 10, fill: label === 'ack · no change' ? '#1e3a2f' : '#4c1d2a', stroke: label === 'ack · no change' ? '#4ade80' : C.err }) +
    text(x + w - 6 - pillW / 2, y + 20, label, { size: 11, fill: label === 'ack · no change' ? '#bbf7d0' : '#fecdd3', weight: 700, anchor: 'middle' });
}
function note(id, label) { // a non-error note pill on a node
  const [x, y, w] = N[id]; const pillW = label.length * 6.6 + 18;
  return rect(x + w - pillW - 6, y + 6, pillW, 20, { rx: 10, fill: '#123326', stroke: '#4ade80' }) +
    text(x + w - 6 - pillW / 2, y + 20, label, { size: 11, fill: '#bbf7d0', weight: 700, anchor: 'middle' });
}

// ---------- compile a scenario into a timeline ----------
const SPEED = 430; // px per second
function compile(sc) {
  let t = 0;
  const steps = [], changes = [], tokens = [], pulses = [], crosses = [];
  for (const st of sc.steps) {
    const s0 = t;
    for (const [k, v] of Object.entries(st.set ?? {})) changes.push({ t: s0 + 0.05, k, v });
    let cursor = s0 + 0.7, prevStart = cursor;
    for (const f of st.flows ?? []) {
      let pts = R[f.r]; if (!pts) throw new Error('no route ' + f.r);
      const [from, to] = f.r.split('>');
      if (f.rev) pts = [...pts].reverse();
      if (f.fail) pts = cut(pts, 0.62);
      const d = Math.min(1.5, Math.max(0.55, polyLen(pts) / SPEED));
      const start = f.par ? prevStart : cursor, end = start + d;
      tokens.push({ pts, kind: f.k, label: f.l ?? '', t0: start, t1: end });
      if (f.fail) crosses.push({ at: pts[pts.length - 1], t0: end, t1: end + 1.1 });
      else pulses.push({ node: f.rev ? from : to, kind: f.k, t: end });
      for (const [k, v] of Object.entries(f.then ?? {})) changes.push({ t: end, k, v });
      prevStart = start; cursor = Math.max(cursor, end + (f.fail ? 1.0 : 0.15));
    }
    const dur = Math.max(st.min ?? 5.5, cursor - s0 + 3.2);
    steps.push({ ...st, t0: s0, t1: s0 + dur }); t = s0 + dur;
  }
  const T = t + 0.6;
  // Slot timelines → intervals per distinct value.
  const keys = new Set([...Object.keys(sc.init), ...changes.map(c => c.k.replace(/^\+/, ''))]);
  const slots = {};
  for (const k of keys) {
    let cur = sc.init[k] ?? (k.startsWith('badge:') || k.startsWith('note:') ? null : undefined);
    const segs = [{ t: 0, v: cur }];
    for (const c of changes.filter(c => c.k.replace(/^\+/, '') === k).sort((a, b) => a.t - b.t)) {
      cur = c.k.startsWith('+') ? [...(cur ?? []), ...[].concat(c.v)] : c.v;
      segs.push({ t: c.t, v: cur });
    }
    segs.push({ t: T - 0.45, v: sc.init[k] ?? null }); // back to the start before the loop restarts
    const byVal = new Map();
    segs.forEach((sg, i) => {
      const end = i + 1 < segs.length ? segs[i + 1].t : T;
      if (end - sg.t < 0.01) return;
      const key = JSON.stringify(sg.v ?? null);
      const list = byVal.get(key) ?? []; const prev = list[list.length - 1];
      if (prev && Math.abs(prev[1] - sg.t) < 0.01) prev[1] = end; else list.push([sg.t, end]);
      byVal.set(key, list);
    });
    slots[k] = byVal;
  }
  return { T, steps, tokens, pulses, crosses, slots };
}

// ---------- render ----------
function render(sc) {
  const { T, steps, tokens, pulses, crosses, slots } = compile(sc);
  const o = [];
  o.push(`<?xml version="1.0" encoding="UTF-8"?>`);
  o.push(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${W} ${H}" width="${W}" height="${H}" role="img" aria-labelledby="t d">`);
  o.push(`<title id="t">NCafe: ${esc(sc.title)}</title>`);
  o.push(`<desc id="d">${esc(sc.steps.map((s, i) => `${i + 1}. ${s.title}: ${s.text}`).join(' '))}</desc>`);
  o.push(rect(0.5, 0.5, W - 1, H - 1, { rx: 18, fill: C.card, stroke: C.cardStroke }));
  // Header
  o.push(text(24, 42, 'NCafe', { size: 22, fill: '#f8fafc', weight: 800 }) + text(98, 42, '·  ' + sc.title, { size: 18, fill: C.muted, weight: 600 }));
  const legend = [['http', 'HTTP'], ['event', 'Event'], ['msg', 'Message'], ['hub', 'Hub push'], ['rm', 'Read model']];
  let lx = W - 24;
  for (const [k, l] of [...legend].reverse()) {
    o.push(text(lx, 40, l, { size: 12, fill: C.muted, anchor: 'end' }));
    lx -= l.length * 6.6 + 14; o.push(`<circle cx="${lx + 4}" cy="36" r="5" fill="${KIND[k]}"/>`); lx -= 18;
  }
  o.push(framesLayer());
  o.push(routesLayer());
  o.push(staticLayer());
  // State slots
  for (const [k, byVal] of Object.entries(slots)) {
    for (const [key, intervals] of byVal) {
      const v = JSON.parse(key);
      let inner;
      if (k.startsWith('badge:')) { if (!v) continue; inner = badge(k.slice(6), v); }
      else if (k.startsWith('note:')) { if (!v) continue; inner = note(k.slice(5), v); }
      else { if (v === null || v === undefined) { if (k !== 'tab1' && k !== 'tab2') continue; } inner = SLOT[k](v); }
      o.push(timed(intervals, T, inner));
    }
  }
  // Arrival pulses
  const byNode = new Map();
  for (const p of pulses) { const key = p.node + '|' + p.kind; const l = byNode.get(key) ?? []; l.push([p.t, p.t + 0.75]); byNode.set(key, l); }
  for (const [key, list] of byNode) {
    const [node, kind] = key.split('|'); const [x, y, w, h] = N[node];
    list.sort((a, b) => a[0] - b[0]);
    const merged = []; for (const iv of list) { const m = merged[merged.length - 1]; if (m && iv[0] <= m[1] + 0.05) m[1] = Math.max(m[1], iv[1]); else merged.push([...iv]); }
    const { initial, anim } = opacityAnim(merged, T, 0.12, 0.5);
    o.push(`<rect x="${x - 2}" y="${y - 2}" width="${w + 4}" height="${h + 4}" rx="10" fill="none" stroke="${KIND[kind]}" stroke-width="2.5" opacity="${initial}">${anim}</rect>`);
  }
  // Tokens
  for (const tk of tokens) {
    const color = KIND[tk.kind];
    const xs = tk.pts.map(p => p[0]);
    const anchor = Math.max(...xs) > 1060 ? 'end' : Math.min(...xs) < 210 ? 'start' : 'middle';
    const lw = tk.label.length * 6.9 + 14;
    const lx0 = anchor === 'end' ? -lw + 8 : anchor === 'start' ? -8 : -lw / 2;
    const label = tk.label ? rect(r2(lx0), -31, r2(lw), 20, { rx: 10, fill: '#0b1220', stroke: color, opacity: 0.95 }) +
      text(r2(lx0 + lw / 2), -17, tk.label, { size: 11.5, fill: color, font: MONO, weight: 600, anchor: 'middle' }) : '';
    const motion = `<animateMotion dur="${r2(T)}s" repeatCount="indefinite" calcMode="linear" path="${pathD(tk.pts)}" keyPoints="0;0;1;1" keyTimes="0;${(tk.t0 / T).toFixed(5)};${(tk.t1 / T).toFixed(5)};1"/>`;
    const { initial, anim } = opacityAnim([[tk.t0 - 0.05, tk.t1 + 0.25]], T, 0.12, 0.2);
    o.push(`<g opacity="${initial}">${anim}<g>${motion}<circle r="11" fill="${color}" opacity="0.25"/><circle r="6" fill="${color}"/>${label}</g></g>`);
  }
  for (const c of crosses) {
    const [x, y] = c.at;
    o.push(timed([[c.t0, c.t1]], T, `<g stroke="${C.err}" stroke-width="3.5" stroke-linecap="round"><path d="M${x - 9} ${y - 9} L${x + 9} ${y + 9} M${x + 9} ${y - 9} L${x - 9} ${y + 9}"/></g>`));
  }
  // Captions + progress
  o.push(rect(20, 628, W - 40, 116, { rx: 12, fill: '#0a1020', stroke: C.frameStroke }));
  o.push(rect(20, 628, W - 40, 3, { rx: 1.5, fill: '#1b2741', stroke: 'none' }));
  o.push(`<rect x="20" y="628" width="0" height="3" rx="1.5" fill="${C.code}"><animate attributeName="width" dur="${r2(T)}s" repeatCount="indefinite" values="0;${W - 40}" keyTimes="0;1"/></rect>`);
  steps.forEach((st, i) => {
    const counter = `${i + 1} / ${steps.length}`;
    const cw = counter.length * 7.4 + 18;
    let inner = rect(36, 642, cw, 24, { rx: 12, fill: '#16233b', stroke: '#2d4066' }) + text(36 + cw / 2, 659, counter, { size: 12, fill: C.code, weight: 700, anchor: 'middle' }) +
      text(48 + cw, 661, st.title, { size: 19, fill: '#f8fafc', weight: 700 });
    wrap(st.text, 128).forEach((l, j) => { inner += text(36, 690 + j * 21, l, { size: 15.5, fill: C.text }); });
    if (st.code) inner += text(36, 732, st.code, { size: 13, fill: C.code, font: MONO });
    o.push(timed([[i === 0 ? 0 : st.t0, st.t1]], T, inner));
  });
  o.push('</svg>');
  return { svg: o.join('\n'), T };
}

// ---------- scenarios ----------
const SAM = 'Sam · 1 × Flat white';
const tk = (s, tone) => ({ n: SAM, s, tone });
const EMPTY = { pCashier: ['Cart: 1 × Flat white', 'Customer: Sam'], pPickup: ['No orders ready'], tab1: null, tab2: null, rmOrder: '—', rmBarista: '—', esBarista: [] };

const happy = {
  file: 'ncafe-order-to-pickup.svg', title: 'From order to pickup',
  init: { ...EMPTY, esOrder: ['OrderCreated', 'OrderItemAdded'] },
  steps: [
    { title: 'Place the order', text: 'The cashier places Sam’s cart. Cashier API appends OrderPlaced to the order’s own stream in KurrentDB.',
      code: 'POST /cashier/orders/place → PlaceOrder → OrderPlaced',
      flows: [{ r: 'pCashier>capi', k: 'http', l: 'POST /orders/place' },
        { r: 'capi>esOrder', k: 'event', l: 'OrderPlaced', then: { '+esOrder': 'OrderPlaced', pCashier: ['Take payment · $4.50', 'Placed'] } }] },
    { title: 'Take payment', text: 'The fake payment gateway approves the card, and OrderChargeRequested and OrderPaid are stored.',
      code: 'POST /cashier/orders/pay → IPaymentGateway.Charge → OrderPaid',
      flows: [{ r: 'pCashier>capi', k: 'http', l: 'POST /orders/pay' }, { r: 'capi>pay', k: 'http', l: 'Charge $4.50' },
        { r: 'capi>esOrder', k: 'event', l: 'OrderPaid', then: { '+esOrder': ['OrderChargeRequested', 'OrderPaid'], pCashier: ['Orders: Sam', 'Placed · Paid'] } }] },
    { title: 'Cashier’s read model', text: 'cashier-worker’s projection follows the stream and writes Sam’s order view to Redis, where the Orders list reads it.',
      code: 'Projection → cashier:order',
      flows: [{ r: 'esOrder>cProj', k: 'event', l: 'OrderPaid' }, { r: 'cProj>rmOrder', k: 'rm', l: 'Placed · Paid', then: { rmOrder: 'Sam · Placed · Paid' } }] },
    { title: 'The outbox relay publishes', text: 'cashier-worker’s relay turns the stored OrderPlaced into a message, and RabbitMQ routes it to the order_placed queue.',
      code: 'OrderPlaced → OrderPlacedMessage → cashier exchange',
      flows: [{ r: 'esOrder>cRelay', k: 'event', l: 'OrderPlaced' }, { r: 'cRelay>xCashier', k: 'msg', l: 'OrderPlacedMessage' }, { r: 'xCashier>qPlaced', k: 'msg' }] },
    { title: 'Barista takes the order', text: 'Replica 1 consumes the message and appends OrderPlaced to the ticket’s own stream. A redelivered copy would change nothing.',
      code: 'Competing consumers on one durable queue · idempotent receiver',
      flows: [{ r: 'qPlaced>r1', k: 'msg', l: 'OrderPlacedMessage' }, { r: 'r1>esBarista', k: 'event', l: 'OrderPlaced', then: { '+esBarista': 'OrderPlaced' } }] },
    { title: 'Every Barista tab gets the ticket', text: 'The replica pushes ReceiveOrder through the Redis backplane, so tabs connected to either replica show it.',
      code: 'SignalR hub · ReceiveOrder',
      flows: [{ r: 'r1>bp', k: 'hub', l: 'ReceiveOrder' }, { r: 'bp>tab1', k: 'hub', then: { tab1: tk('New') } }, { r: 'bp>tab2', k: 'hub', par: true, then: { tab2: tk('New') } }] },
    { title: 'Barista’s read model', text: 'barista-worker projects the ticket into Redis, so GET /barista/orders lists it after a reload.',
      code: 'Projection → barista:baristaOrder',
      flows: [{ r: 'esBarista>bProj', k: 'event', l: 'OrderPlaced' }, { r: 'bProj>rmBarista', k: 'rm', l: 'open', then: { rmBarista: 'Sam · open' } }] },
    { title: 'Start the drink', text: 'In tab 2 the barista clicks Start. Replica 2 stores OrderPreparationStarted and every tab shows Preparing.',
      code: 'POST /barista/orders/started → OrderPreparationStarted · hub OrderStarted',
      flows: [{ r: 'tab2>r2', k: 'http', l: 'POST /orders/started' }, { r: 'r2>esBarista', k: 'event', l: 'OrderPreparationStarted', then: { '+esBarista': 'OrderPreparationStarted' } },
        { r: 'r2>bp', k: 'hub', l: 'OrderStarted' }, { r: 'esBarista>bProj', k: 'event', par: true },
        { r: 'bp>tab1', k: 'hub', then: { tab1: tk('Preparing') } }, { r: 'bp>tab2', k: 'hub', par: true, then: { tab2: tk('Preparing') } },
        { r: 'bProj>rmBarista', k: 'rm', par: true, then: { rmBarista: 'Sam · started' } }] },
    { title: 'Cashier hears about it', text: 'barista-worker’s relay publishes the progress. Cashier API records it, and its projection moves Sam to Preparing.',
      code: 'OrderPreparationStartedMessage → OrderPreparationStarted',
      flows: [{ r: 'esBarista>bRelay', k: 'event', l: 'OrderPreparationStarted' }, { r: 'bRelay>xBarista', k: 'msg', l: 'OrderPreparationStartedMessage' }, { r: 'xBarista>qStarted', k: 'msg' },
        { r: 'qStarted>capi', k: 'msg', l: 'OrderPreparationStartedMessage' }, { r: 'capi>esOrder', k: 'event', l: 'OrderPreparationStarted', then: { '+esOrder': 'OrderPreparationStarted' } },
        { r: 'esOrder>cProj', k: 'event' }, { r: 'cProj>rmOrder', k: 'rm', l: 'Preparing', then: { rmOrder: 'Sam · Preparing · Paid', pCashier: ['Orders: Sam', 'Preparing · Paid'] } }] },
    { title: 'Complete the drink', text: 'Complete stores OrderPrepared, and the OrderCompleted push takes the ticket off every tab.',
      code: 'POST /barista/orders/prepared → OrderPrepared · hub OrderCompleted',
      flows: [{ r: 'tab2>r2', k: 'http', l: 'POST /orders/prepared' }, { r: 'r2>esBarista', k: 'event', l: 'OrderPrepared', then: { '+esBarista': 'OrderPrepared' } },
        { r: 'r2>bp', k: 'hub', l: 'OrderCompleted' }, { r: 'esBarista>bProj', k: 'event', par: true },
        { r: 'bp>tab1', k: 'hub', then: { tab1: null } }, { r: 'bp>tab2', k: 'hub', par: true, then: { tab2: null } },
        { r: 'bProj>rmBarista', k: 'rm', par: true, then: { rmBarista: 'Sam · completed' } }] },
    { title: 'Ready for pickup', text: 'The relay publishes OrderPreparedMessage. Cashier API records OrderCompleted, and the projection marks Sam Completed.',
      code: 'OrderPreparedMessage → OrderCompleted',
      flows: [{ r: 'esBarista>bRelay', k: 'event', l: 'OrderPrepared' }, { r: 'bRelay>xBarista', k: 'msg', l: 'OrderPreparedMessage' }, { r: 'xBarista>qPrepared', k: 'msg' },
        { r: 'qPrepared>capi', k: 'msg', l: 'OrderPreparedMessage' }, { r: 'capi>esOrder', k: 'event', l: 'OrderCompleted', then: { '+esOrder': 'OrderCompleted' } },
        { r: 'esOrder>cProj', k: 'event' }, { r: 'cProj>rmOrder', k: 'rm', l: 'Completed', then: { rmOrder: 'Sam · Completed · Paid', pCashier: ['Orders: Sam', 'Completed · Paid'] } }] },
    { title: 'Hand it over', text: 'Pickup lists ready orders from the read model. Hand over stores OrderHandedOver, and Sam leaves with the drink.',
      code: 'GET /cashier/orders/ready · POST /cashier/orders/hand-over → OrderHandedOver',
      flows: [{ r: 'pPickup>capi', k: 'http', l: 'GET /orders/ready' }, { r: 'capi>rmOrder', k: 'rm', l: 'read', then: { pPickup: [SAM, 'Hand over'] } },
        { r: 'pPickup>capi', k: 'http', l: 'POST /orders/hand-over' },
        { r: 'capi>esOrder', k: 'event', l: 'OrderHandedOver', then: { '+esOrder': 'OrderHandedOver', pPickup: ['No orders ready'], pCashier: ['Orders: Sam', 'Handed over · Paid'] } },
        { r: 'esOrder>cProj', k: 'event' }, { r: 'cProj>rmOrder', k: 'rm', l: 'HandedOver', then: { rmOrder: 'Sam · HandedOver · Paid' } }] },
  ],
};

const PAID_STARTED = ['OrderCreated', 'OrderItemAdded', 'OrderPlaced', 'OrderChargeRequested', 'OrderPaid', 'OrderPreparationStarted'];
const cancel = {
  file: 'ncafe-cancel-and-refund.svg', title: 'Cancel and refund',
  init: { ...EMPTY, pCashier: ['Orders: Sam', 'Preparing · Paid'], esOrder: PAID_STARTED, esBarista: ['OrderPlaced', 'OrderPreparationStarted'],
    rmOrder: 'Sam · Preparing · Paid', rmBarista: 'Sam · started', tab1: tk('Preparing'), tab2: tk('Preparing') },
  steps: [
    { title: 'Sam changes their mind', text: 'Sam has paid, and a barista has already started the drink.', code: 'order: Preparing · Paid', min: 4 },
    { title: 'Cancel at the counter', text: 'The cashier cancels Sam’s order, and Cashier API appends OrderCanceled. Only the cashier cancels; Barista never does.',
      code: 'POST /cashier/orders/cancel → CancelOrder → OrderCanceled',
      flows: [{ r: 'pCashier>capi', k: 'http', l: 'POST /orders/cancel' }, { r: 'capi>esOrder', k: 'event', l: 'OrderCanceled', then: { '+esOrder': 'OrderCanceled' } }] },
    { title: 'Refund in the same request', text: 'Sam had paid, so the same request refunds the card through the fake gateway and stores OrderRefunded.',
      code: 'IPaymentGateway.Refund · idempotency key {orderId}-refund-1 → OrderRefunded',
      flows: [{ r: 'capi>pay', k: 'http', l: 'Refund $4.50' },
        { r: 'capi>esOrder', k: 'event', l: 'OrderRefunded', then: { '+esOrder': 'OrderRefunded', pCashier: ['Orders: Sam', 'Canceled · Refunded'] } }] },
    { title: 'Projection and relay', text: 'The projection marks Sam Canceled and Refunded. The relay publishes OrderCanceledMessage; refund events stay private.',
      code: 'OrderCanceled → OrderCanceledMessage → order_canceled',
      flows: [{ r: 'esOrder>cProj', k: 'event', l: 'OrderRefunded' }, { r: 'cProj>rmOrder', k: 'rm', l: 'Canceled', then: { rmOrder: 'Sam · Canceled · Refunded' } },
        { r: 'esOrder>cRelay', k: 'event', l: 'OrderCanceled' }, { r: 'cRelay>xCashier', k: 'msg', l: 'OrderCanceledMessage' }, { r: 'xCashier>qCanceled', k: 'msg' }] },
    { title: 'Barista records the cancel', text: 'Replica 2 takes the message from the cancel queue and appends OrderCanceled to the ticket’s own stream.',
      code: 'CancelOrder at the latest revision, retried on a conflict',
      flows: [{ r: 'qCanceled>r2', k: 'msg', l: 'OrderCanceledMessage' }, { r: 'r2>esBarista', k: 'event', l: 'OrderCanceled', then: { '+esBarista': 'OrderCanceled' } }] },
    { title: 'Every tab drops the ticket', text: 'The OrderCanceled push goes through the Redis backplane, and each Barista tab says to stop preparing it.',
      code: 'Hub method OrderCanceled { id }',
      flows: [{ r: 'r2>bp', k: 'hub', l: 'OrderCanceled' }, { r: 'bp>tab1', k: 'hub', then: { tab1: tk('Canceled · stop preparing', 'err') } },
        { r: 'bp>tab2', k: 'hub', par: true, then: { tab2: tk('Canceled · stop preparing', 'err') } }] },
    { title: 'Barista’s read model', text: 'barista-worker drops the ticket from GET /barista/orders. Its relay ignores OrderCanceled, so nothing goes back to Cashier.',
      code: 'BaristaOutboxMapper ignores OrderCanceled',
      set: { tab1: null, tab2: null },
      flows: [{ r: 'esBarista>bProj', k: 'event', l: 'OrderCanceled' }, { r: 'bProj>rmBarista', k: 'rm', l: 'canceled', then: { rmBarista: 'Sam · canceled' } },
        { r: 'esBarista>bRelay', k: 'event', l: 'OrderCanceled', then: { 'note:bRelay': 'ignored' } }] },
    { title: 'A late click is refused', text: 'A tab that missed the push and still clicks Complete gets 409 Conflict, so nothing is prepared.',
      code: 'CannotPrepareCanceledOrderException → 409 Conflict',
      set: { 'note:bRelay': null, tab2: tk('Preparing · out of date') },
      flows: [{ r: 'tab2>r2', k: 'http', l: 'POST /orders/prepared' }, { r: 'tab2>r2', k: 'err', l: '409 Conflict', rev: true, then: { tab2: null } }] },
  ],
};

const HANDED_OVER = [...PAID_STARTED, 'OrderCompleted', 'OrderHandedOver'];
const remake = {
  file: 'ncafe-remake.svg', title: 'Remake at no charge',
  init: { ...EMPTY, pCashier: ['Orders: Sam', 'Handed over · Paid'], esOrder: HANDED_OVER, esBarista: ['OrderPlaced', 'OrderPreparationStarted', 'OrderPrepared'],
    rmOrder: 'Sam · HandedOver · Paid', rmBarista: 'Sam · completed' },
  steps: [
    { title: 'The drink came out wrong', text: 'Sam brings the drink back, so the cashier has it made again at no charge instead of canceling.',
      code: 'A remake is allowed once an order is Completed or Handed over', min: 4.5 },
    { title: 'Request the remake', text: 'Cashier API stores OrderRemakeRequested with remake 1 and puts the order back to Placed. The payment stays Paid.',
      code: 'POST /cashier/orders/remake → OrderRemakeRequested · 202 { version, remake: 1 }',
      flows: [{ r: 'pCashier>capi', k: 'http', l: 'POST /orders/remake' },
        { r: 'capi>esOrder', k: 'event', l: 'OrderRemakeRequested', then: { '+esOrder': 'OrderRemakeRequested', pCashier: ['Orders: Sam · Remake', 'Placed · Paid'] } }] },
    { title: 'Back to Barista', text: 'The projection sets Sam back to Placed, and the relay publishes OrderRemakeRequestedMessage.',
      code: 'OrderRemakeRequested → OrderRemakeRequestedMessage → order_remake_requested',
      flows: [{ r: 'esOrder>cProj', k: 'event', l: 'OrderRemakeRequested' }, { r: 'cProj>rmOrder', k: 'rm', l: 'Placed', then: { rmOrder: 'Sam · Placed · remake 1' } },
        { r: 'esOrder>cRelay', k: 'event', l: 'OrderRemakeRequested' }, { r: 'cRelay>xCashier', k: 'msg', l: 'OrderRemakeRequestedMessage' }, { r: 'xCashier>qRemake', k: 'msg' }] },
    { title: 'Barista reopens the ticket', text: 'Replica 1 records OrderRemakeRequested. The ticket is open again: not started and not completed.',
      code: 'RemakeOrder → Reopened',
      flows: [{ r: 'qRemake>r1', k: 'msg', l: 'OrderRemakeRequestedMessage' }, { r: 'r1>esBarista', k: 'event', l: 'OrderRemakeRequested', then: { '+esBarista': 'OrderRemakeRequested' } },
        { r: 'esBarista>bProj', k: 'event' }, { r: 'bProj>rmBarista', k: 'rm', l: 'open', then: { rmBarista: 'Sam · open · remake 1' } }] },
    { title: 'Announced as a remake', text: 'ReceiveOrder goes out again with remake 1, so every tab shows the ticket with a Remake badge.',
      code: 'Hub method ReceiveOrder { version, remake: 1 }',
      flows: [{ r: 'r1>bp', k: 'hub', l: 'ReceiveOrder' }, { r: 'bp>tab1', k: 'hub', then: { tab1: tk('Remake 1 · New', 'remake') } },
        { r: 'bp>tab2', k: 'hub', par: true, then: { tab2: tk('Remake 1 · New', 'remake') } }] },
    { title: 'Make it again', text: 'The barista starts and completes the drink. Both events, and the messages sent to Cashier, carry remake 1.',
      code: 'OrderPreparationStarted · OrderPrepared (Remake 1)',
      flows: [{ r: 'tab2>r2', k: 'http', l: 'POST /orders/started' }, { r: 'r2>esBarista', k: 'event', l: 'OrderPreparationStarted', then: { '+esBarista': 'OrderPreparationStarted' } },
        { r: 'r2>bp', k: 'hub', l: 'OrderStarted' }, { r: 'bp>tab1', k: 'hub', then: { tab1: tk('Remake 1 · Preparing', 'remake') } },
        { r: 'bp>tab2', k: 'hub', par: true, then: { tab2: tk('Remake 1 · Preparing', 'remake') } },
        { r: 'tab2>r2', k: 'http', l: 'POST /orders/prepared' }, { r: 'r2>esBarista', k: 'event', l: 'OrderPrepared', then: { '+esBarista': 'OrderPrepared' } },
        { r: 'r2>bp', k: 'hub', l: 'OrderCompleted' }, { r: 'esBarista>bProj', k: 'event', par: true },
        { r: 'bp>tab1', k: 'hub', then: { tab1: null } }, { r: 'bp>tab2', k: 'hub', par: true, then: { tab2: null } },
        { r: 'bProj>rmBarista', k: 'rm', par: true, then: { rmBarista: 'Sam · completed' } }] },
    { title: 'Completed again', text: 'OrderPreparedMessage with Remake 1 makes Cashier record OrderCompleted. Sam is Completed and still Paid.',
      code: 'OrderPreparedMessage { Remake: 1 } → OrderCompleted',
      flows: [{ r: 'esBarista>bRelay', k: 'event', l: 'OrderPrepared' }, { r: 'bRelay>xBarista', k: 'msg', l: 'OrderPreparedMessage' }, { r: 'xBarista>qPrepared', k: 'msg' },
        { r: 'qPrepared>capi', k: 'msg', l: 'OrderPreparedMessage { Remake: 1 }' },
        { r: 'capi>esOrder', k: 'event', l: 'OrderCompleted', then: { '+esOrder': 'OrderCompleted', pCashier: ['Orders: Sam · Remake', 'Completed · Paid'] } },
        { r: 'esOrder>cProj', k: 'event' }, { r: 'cProj>rmOrder', k: 'rm', l: 'Completed', then: { rmOrder: 'Sam · Completed · Paid', pPickup: [SAM, 'Hand over'] } }] },
    { title: 'Stale progress is ignored', text: 'A late OrderPreparedMessage from the first drink (Remake 0) is acknowledged without changing the order.',
      code: 'Remake below the order’s current remake → ack, no change',
      flows: [{ r: 'qPrepared>capi', k: 'msg', l: 'OrderPreparedMessage { Remake: 0 }', then: { 'note:capi': 'ack · no change' } }] },
    { title: 'Hand it over again', text: 'Hand over stores OrderHandedOver once more. Sam got two drinks and was charged once.',
      code: 'POST /cashier/orders/hand-over → OrderHandedOver',
      set: { 'note:capi': null },
      flows: [{ r: 'pPickup>capi', k: 'http', l: 'POST /orders/hand-over' },
        { r: 'capi>esOrder', k: 'event', l: 'OrderHandedOver', then: { '+esOrder': 'OrderHandedOver', pPickup: ['No orders ready'], pCashier: ['Orders: Sam · Remake', 'Handed over · Paid'] } },
        { r: 'esOrder>cProj', k: 'event' }, { r: 'cProj>rmOrder', k: 'rm', l: 'HandedOver', then: { rmOrder: 'Sam · HandedOver · Paid' } }] },
  ],
};

const resilience = {
  file: 'ncafe-when-things-fail.svg', title: 'When RabbitMQ or a replica fails',
  init: { ...EMPTY, esOrder: ['OrderCreated', 'OrderItemAdded'] },
  steps: [
    { title: 'RabbitMQ goes down', text: 'The broker stops. The APIs keep answering, because no request handler publishes to RabbitMQ.',
      code: 'Commands write to KurrentDB only', set: { 'badge:rabbit': 'DOWN' }, min: 4.5 },
    { title: 'Placing and paying still work', text: 'The cashier places and charges Sam’s order as usual, and the events are stored in KurrentDB.',
      code: 'PlaceOrder · PayForOrder (no broker in the request)',
      flows: [{ r: 'pCashier>capi', k: 'http', l: 'POST /orders/place' }, { r: 'capi>esOrder', k: 'event', l: 'OrderPlaced', then: { '+esOrder': 'OrderPlaced' } },
        { r: 'pCashier>capi', k: 'http', l: 'POST /orders/pay' }, { r: 'capi>pay', k: 'http', l: 'Charge $4.50' },
        { r: 'capi>esOrder', k: 'event', l: 'OrderPaid', then: { '+esOrder': ['OrderChargeRequested', 'OrderPaid'], pCashier: ['Orders: Sam', 'Placed · Paid'] } }] },
    { title: 'The relay cannot publish', text: 'cashier-worker’s relay reads OrderPlaced, but the publish fails, so it logs a warning and does not acknowledge the event.',
      code: 'EventStoreOutboxRelay: publish failed → Warning',
      flows: [{ r: 'esOrder>cRelay', k: 'event', l: 'OrderPlaced' }, { r: 'cRelay>xCashier', k: 'msg', l: 'OrderPlacedMessage', fail: true }] },
    { title: 'KurrentDB keeps the event', text: 'The relay waits 1, 2, 4, 8 and 16 s, then 30 s between tries, and KurrentDB redelivers the event each time.',
      code: 'Persistent subscription group cashier-outbox-relay',
      flows: [{ r: 'esOrder>cRelay', k: 'event', l: 'redelivery' }, { r: 'cRelay>xCashier', k: 'msg', fail: true },
        { r: 'esOrder>cRelay', k: 'event', l: 'redelivery' }, { r: 'cRelay>xCashier', k: 'msg', fail: true }] },
    { title: 'RabbitMQ is back', text: 'On the next delivery RabbitMQ confirms the publish, and only then does the relay acknowledge the event.',
      code: 'Confirmed publish → ack · MessageId = the stored event’s id', set: { 'badge:rabbit': null },
      flows: [{ r: 'esOrder>cRelay', k: 'event', l: 'redelivery' }, { r: 'cRelay>xCashier', k: 'msg', l: 'OrderPlacedMessage' }, { r: 'xCashier>qPlaced', k: 'msg' }] },
    { title: 'A replica crashes mid-delivery', text: 'Replica 1 stores OrderPlaced, then crashes before it pushes to the tabs or acknowledges the message.',
      code: 'An unacknowledged delivery returns to the queue when its channel closes',
      flows: [{ r: 'qPlaced>r1', k: 'msg', l: 'OrderPlacedMessage' }, { r: 'r1>esBarista', k: 'event', l: 'OrderPlaced', then: { '+esBarista': 'OrderPlaced', 'badge:r1': 'crashed' } }] },
    { title: 'Redelivered to replica 2', text: 'Replica 2 finds the ticket already placed, writes nothing, announces it to every tab, and acknowledges.',
      code: 'PlaceOrder → AlreadyPlaced · ReceiveOrder again · ack',
      flows: [{ r: 'qPlaced>r2', k: 'msg', l: 'OrderPlacedMessage (again)' }, { r: 'r2>bp', k: 'hub', l: 'ReceiveOrder' },
        { r: 'bp>tab1', k: 'hub', then: { tab1: tk('New') } }, { r: 'bp>tab2', k: 'hub', par: true, then: { tab2: tk('New') } }] },
  ],
};

for (const sc of [happy, cancel, remake, resilience]) {
  const { svg, T } = render(sc);
  writeFileSync(join(OUT, sc.file), svg);
  console.log(`${sc.file}: ${sc.steps.length} steps, loop ${T.toFixed(1)} s, ${(svg.length / 1024).toFixed(0)} KB`);
}
