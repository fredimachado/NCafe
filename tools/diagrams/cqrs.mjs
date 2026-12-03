// Static diagram of NCafe's CQRS + Event Sourcing, in the same style as the README animations.
// Run: node tools/diagrams/cqrs.mjs   → rewrites images/ncafe-cqrs-event-sourcing.svg
import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const OUT = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'images');
const W = 1200, H = 680;
const C = {
  card: '#0d1424', cardStroke: '#1f2b44', frame: '#111b30', frameStroke: '#283650', node: '#18243b', nodeStroke: '#34435f',
  text: '#e5ebf5', muted: '#8d9bb5', browser: '#38bdf8', cashier: '#60a5fa', barista: '#fbbf24', kurrent: '#a78bfa',
  rabbit: '#fb923c', redis: '#fb7185', worker: '#cbd5e1', note: '#7dd3fc',
};
const KIND = { http: '#38bdf8', event: '#a78bfa', rm: '#fb7185', msg: '#fb923c' };
const SANS = "'Segoe UI', -apple-system, BlinkMacSystemFont, 'Helvetica Neue', Arial, sans-serif";
const MONO = "ui-monospace, 'SF Mono', 'Cascadia Mono', Consolas, Menlo, monospace";

const esc = s => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
const rect = (x, y, w, h, { rx = 10, fill = C.node, stroke = C.nodeStroke, sw = 1, dash } = {}) =>
  `<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="${rx}" fill="${fill}" stroke="${stroke}" stroke-width="${sw}"${dash ? ` stroke-dasharray="${dash}"` : ''}/>`;
const text = (x, y, s, { size = 13, fill = C.text, weight, anchor, font = SANS } = {}) =>
  `<text x="${x}" y="${y}" font-family="${font}" font-size="${size}" fill="${fill}"${weight ? ` font-weight="${weight}"` : ''}${anchor ? ` text-anchor="${anchor}"` : ''}>${esc(s)}</text>`;
const arrow = (pts, kind, { dash } = {}) =>
  `<path d="M${pts.map(p => p.join(' ')).join(' L')}" fill="none" stroke="${KIND[kind]}" stroke-width="2" stroke-linejoin="round"${dash ? ` stroke-dasharray="${dash}"` : ''} marker-end="url(#a-${kind})"/>`;

// A box with a coloured title and muted lines (a line starting with '`' is monospace).
function node(x, y, w, h, title, color, lines = [], { frame = false } = {}) {
  let s = frame ? rect(x, y, w, h, { rx: 12, fill: C.frame, stroke: C.frameStroke }) : rect(x, y, w, h);
  s += text(x + 14, y + 24, title, { size: 15, fill: color, weight: 700 });
  lines.forEach((l, i) => {
    const mono = l.startsWith('`');
    s += text(x + 14, y + 46 + i * 19, mono ? l.slice(1) : l, { size: mono ? 12 : 12.5, fill: mono ? C.text : C.muted, font: mono ? MONO : SANS });
  });
  return s;
}

const o = [];
o.push(`<?xml version="1.0" encoding="UTF-8"?>`);
o.push(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${W} ${H}" width="${W}" height="${H}" role="img" aria-labelledby="t d">`);
o.push(`<title id="t">NCafe: CQRS and Event Sourcing</title>`);
o.push(`<desc id="d">Write side: a command handler loads the aggregate at the version the screen saw; the repository rebuilds it from its events in KurrentDB, the aggregate raises new events, and the repository appends them at that version or the API answers 409. Read side: the worker's projection subscribes to the category stream after its checkpoint and writes read models and the checkpoint to Redis together; query handlers read Redis only. The worker's outbox relay publishes integration messages from stored events to RabbitMQ.</desc>`);
o.push('<defs>' + Object.entries(KIND).map(([k, c]) =>
  `<marker id="a-${k}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0 0 L10 5 L0 10 z" fill="${c}"/></marker>`).join('') + '</defs>');
o.push(rect(0.5, 0.5, W - 1, H - 1, { rx: 18, fill: C.card, stroke: C.cardStroke }));

// Header and legend
o.push(text(24, 42, 'NCafe', { size: 22, fill: '#f8fafc', weight: 800 }) + text(98, 42, '·  CQRS + Event Sourcing', { size: 18, fill: C.muted, weight: 600 }));
let lx = W - 24;
for (const [k, l] of [['msg', 'Message'], ['rm', 'Read model'], ['event', 'Event'], ['http', 'HTTP']]) {
  o.push(text(lx, 40, l, { size: 12, fill: C.muted, anchor: 'end' }));
  lx -= l.length * 6.6 + 14; o.push(`<circle cx="${lx + 4}" cy="36" r="5" fill="${KIND[k]}"/>`); lx -= 18;
}

// Lanes
o.push(text(40, 180, 'WRITE SIDE · commands', { size: 12, fill: C.cashier, weight: 700 }));
o.push(text(1160, 180, 'READ SIDE · queries', { size: 12, fill: C.redis, weight: 700, anchor: 'end' }));

// Arrows first, so boxes sit on top of their ends.
o.push(arrow([[470, 103], [220, 103], [220, 194]], 'http'));
o.push(text(345, 94, 'POST command + version', { size: 12, fill: KIND.http, font: MONO, anchor: 'middle' }));
o.push(text(345, 122, '202 { version } · 409 if it changed', { size: 11.5, fill: C.muted, anchor: 'middle' }));
o.push(arrow([[730, 103], [980, 103], [980, 194]], 'http'));
o.push(text(855, 94, 'GET query', { size: 12, fill: KIND.http, font: MONO, anchor: 'middle' }));
o.push(text(855, 122, 'views, each with its version', { size: 11.5, fill: C.muted, anchor: 'middle' }));

o.push(arrow([[220, 272], [220, 316]], 'http'));
o.push(text(232, 299, 'load at version, call PlaceOrder()', { size: 12, fill: C.muted }));
o.push(arrow([[300, 402], [300, 446]], 'event'));
o.push(text(312, 429, 'new events', { size: 12, fill: KIND.event }));
o.push(arrow([[120, 446], [120, 402]], 'event', { dash: '5 4' }));
o.push(text(132, 429, 'rebuilt from past events', { size: 12, fill: C.muted }));

o.push(arrow([[400, 470], [468, 470]], 'event'));
o.push(text(434, 461, 'append', { size: 11.5, fill: KIND.event, anchor: 'middle' }));
o.push(arrow([[468, 500], [400, 500]], 'event', { dash: '5 4' }));
o.push(text(434, 518, 'read', { size: 11.5, fill: C.muted, anchor: 'middle' }));

o.push(arrow([[732, 498], [814, 498]], 'event'));
o.push(text(773, 489, 'subscribe', { size: 11.5, fill: KIND.event, anchor: 'middle' }));
o.push(arrow([[732, 597], [814, 597]], 'event'));
o.push(text(773, 588, 'subscribe', { size: 11.5, fill: KIND.event, anchor: 'middle' }));
o.push(arrow([[1000, 460], [1000, 404]], 'rm'));
o.push(text(988, 421, 'view + $checkpoint, one script', { size: 12, fill: C.muted, anchor: 'end' }));
o.push(arrow([[980, 316], [980, 274]], 'rm'));
o.push(text(992, 299, 'IReadModelRepository<T>, read-only', { size: 12, fill: C.muted }));
o.push(arrow([[1024, 597], [1060, 597]], 'msg'));

// Client
o.push(node(470, 70, 260, 66, 'Client', C.browser, ['React SPA, through the Gateway']));

// Write side
o.push(node(40, 196, 360, 76, 'Command handler', C.cashier, ['One per command, for example', '`PlaceOrderHandler']));
o.push(node(40, 318, 360, 84, 'Aggregate (domain model)', C.barista, ['Order: its state is the sum of its events.', 'PlaceOrder() checks the rules, raises OrderPlaced']));
o.push(node(40, 448, 360, 84, 'Repository', C.kurrent, ['`GetById(id, version): read and replay', '`Save(): append the new events']));

// Event store
o.push(node(470, 430, 260, 220, 'KurrentDB', C.kurrent, [], { frame: true }));
o.push(text(716, 454, 'source of truth', { size: 11, fill: C.muted, anchor: 'end' }));
o.push(rect(484, 466, 232, 140));
o.push(text(496, 486, 'order-{id}', { size: 12, fill: C.kurrent, font: MONO, weight: 600 }));
['OrderCreated', 'OrderItemAdded', 'OrderPlaced'].forEach((e, i) => {
  const newest = i === 2;
  o.push(text(496, 512 + i * 22, `${i + 1}  ${e}`, { size: 12, fill: newest ? '#ddd6fe' : C.muted, font: MONO, weight: newest ? 700 : 400 }));
});
o.push(text(704, 556, '← appended', { size: 11, fill: KIND.event, anchor: 'end' }));
o.push(text(496, 594, 'one stream per aggregate', { size: 11.5, fill: C.muted }));
o.push(text(484, 632, '$ce-order: all order streams', { size: 11.5, fill: C.muted, font: MONO }));

// Notes
o.push(rect(470, 196, 260, 98, { fill: '#0f1a2e', stroke: '#2d4066', dash: '4 4' }));
o.push(text(486, 220, 'Versions keep writes safe', { size: 13.5, fill: C.note, weight: 700 }));
['A command carries the version its screen', 'saw. If the stream moved on since, the', 'append fails and the API answers 409.']
  .forEach((l, i) => o.push(text(486, 242 + i * 18, l, { size: 12, fill: C.text })));
o.push(rect(470, 306, 260, 98, { fill: '#0f1a2e', stroke: '#2d4066', dash: '4 4' }));
o.push(text(486, 330, 'Reads catch up a moment later', { size: 13.5, fill: C.note, weight: 700 }));
['The projection applies each event after', 'it is stored, so a GET can briefly miss', 'a write the screen has already made.']
  .forEach((l, i) => o.push(text(486, 352 + i * 18, l, { size: 12, fill: C.text })));

// Read side
o.push(node(800, 196, 360, 76, 'Query handler', C.redis, ['Reads Redis only, for example', '`GetOrdersHandler']));
o.push(node(800, 318, 360, 84, 'Redis read models', C.redis, ['`cashier:order: one view per order', 'Each hash also holds the projection’s $checkpoint']));
o.push(node(800, 430, 240, 220, 'cashier-worker', C.worker, [], { frame: true }));
o.push(node(816, 462, 208, 86, 'Projection', C.text, ['Resumes after its', 'checkpoint, applies events']));
o.push(node(816, 560, 208, 78, 'Outbox relay', C.text, ['Turns stored events into', 'integration messages']));
o.push(node(1060, 560, 116, 78, 'RabbitMQ', C.rabbit, ['to the other', 'services']));

o.push('</svg>');
writeFileSync(join(OUT, 'ncafe-cqrs-event-sourcing.svg'), o.join('\n'));
console.log('ncafe-cqrs-event-sourcing.svg written');
