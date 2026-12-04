// Records images/ncafe-in-action.gif: a walkthrough of Admin, Cashier, Barista and Pickup in the running app.
//
// Start NCafe with empty data, then from this folder:
//   npm ci
//   npx playwright install chromium
//   npm run record -- <web UI URL> <gateway URL>
// for example `npm run record -- http://localhost:5173 http://localhost:5050`. Under Aspire, take both URLs from
// the dashboard or `aspire describe` (resources `web-ui` and `gateway`). Needs ffmpeg on the PATH for the GIF.
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readdirSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const [spaUrl, gatewayUrl] = process.argv.slice(2).map(u => u?.replace(/\/$/, ''));
if (!spaUrl || !gatewayUrl) {
  console.error('Usage: npm run record -- <web UI URL> <gateway URL>');
  process.exit(1);
}
const gif = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'images', 'ncafe-in-action.gif');
const W = 1280, H = 720;

// The walkthrough creates Flat white and Sam's order, so it needs a menu without them and no orders.
const products = await getJson('/admin/products');
const orders = await getJson('/cashier/orders');
if (products.some(p => p.name === 'Flat white') || orders.length > 0) {
  console.error('Start from empty data: reset KurrentDB, RabbitMQ and Redis together (see https://fredimachado.github.io/NCafe/operations/reset), then run again.');
  process.exit(1);
}
for (const p of [
  { name: 'Latte', description: 'Espresso with plenty of steamed milk', price: 4.5 },
  { name: 'Cappuccino', description: 'Espresso, steamed milk and foam', price: 4.5 },
  { name: 'Long black', description: 'Double espresso over hot water', price: 4.0 },
]) {
  if (products.some(e => e.name === p.name)) continue;
  const r = await fetch(`${gatewayUrl}/admin/products`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(p) });
  if (!r.ok) throw new Error(`Could not create ${p.name}: ${r.status}`);
}
await waitFor(async () => (await getJson('/cashier/products')).length >= 3, 'the Cashier menu to list the seeded products');

const videoDir = mkdtempSync(join(tmpdir(), 'ncafe-demo-'));
const browser = await chromium.launch();
const context = await browser.newContext({
  viewport: { width: W, height: H }, colorScheme: 'light', reducedMotion: 'no-preference',
  recordVideo: { dir: videoDir, size: { width: W, height: H } },
});
await context.addInitScript(drawCursor);
const page = await context.newPage();
let pos = { x: W / 2, y: H / 2 };

try {
  // Admin: create a product, then change a price
  await page.goto(`${spaUrl}/admin`);
  await page.getByRole('cell', { name: 'Long black', exact: true }).waitFor();
  await page.mouse.move(pos.x, pos.y);
  await pause(1200);
  await click(page.getByRole('button', { name: 'New product' }));
  await type(page.locator('#product-name'), 'Flat white');
  await type(page.locator('#product-description'), 'Velvety milk over a double shot');
  await type(page.locator('#product-price'), '4.50');
  await click(page.getByRole('dialog').getByRole('button', { name: 'Create product' }), 1300);
  await click(page.getByRole('button', { name: 'Edit Long black' }));
  await page.locator('#product-price').fill('');
  await type(page.locator('#product-price'), '4.20');
  await click(page.getByRole('dialog').getByRole('button', { name: 'Save changes' }), 1300);

  // Cashier: build a cart, place it for Sam, take payment, see it in Orders
  await click(station('Cashier'), 1000);
  await click(page.getByRole('button', { name: /^Flat white,/ }), 350);
  await click(page.getByRole('button', { name: /^Latte,/ }), 350);
  await click(page.getByRole('button', { name: /^Long black,/ }), 600);
  await click(page.getByRole('button', { name: 'Place order', exact: true }));
  await type(page.locator('#customer-name'), 'Sam');
  await click(page.getByRole('dialog').getByRole('button', { name: 'Place order' }), 900);
  await page.getByRole('dialog').getByText('Take payment').waitFor();
  await pause(800);
  await click(page.getByRole('button', { name: /^Charge / }), 1200);
  await scrollTo(page.getByRole('heading', { name: 'Orders', exact: true }));
  await page.getByRole('button', { name: 'Cancel Sam\'s order' }).waitFor();
  await pause(1800);
  await scrollTo(page.getByRole('heading', { name: 'Cashier', exact: true }));

  // Barista: the ticket arrives live; start it, then complete it
  await click(station('Barista'), 1200);
  await page.getByRole('article').filter({ hasText: 'Sam' }).waitFor();
  await pause(700);
  await click(page.getByRole('button', { name: 'Start' }), 1300);
  await click(page.getByRole('button', { name: 'Complete' }), 1500);

  // Pickup: hand it over by name
  await click(station('Pickup'), 900);
  await page.getByRole('button', { name: 'Hand over to Sam' }).waitFor({ timeout: 15000 });
  await pause(800);
  await click(page.getByRole('button', { name: 'Hand over to Sam' }), 1500);

  // Cashier: the order now shows as handed over
  await click(station('Cashier'), 800);
  await scrollTo(page.getByRole('heading', { name: 'Orders', exact: true }));
  await pause(2800);
} finally {
  await context.close();
  await browser.close();
}

const [video] = readdirSync(videoDir).filter(f => f.endsWith('.webm'));
execFileSync('ffmpeg', ['-v', 'error', '-y', '-i', join(videoDir, video), '-vf',
  'fps=8,scale=960:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=32:stats_mode=diff[p];[b][p]paletteuse=dither=none:diff_mode=rectangle',
  gif], { stdio: 'inherit' });
rmSync(videoDir, { recursive: true, force: true });
console.log(`Wrote ${gif}`);

async function getJson(path) {
  const r = await fetch(`${gatewayUrl}${path}`);
  if (!r.ok) throw new Error(`GET ${path} failed: ${r.status}`);
  return r.json();
}
async function waitFor(check, what) {
  for (let i = 0; i < 60; i++) { if (await check()) return; await new Promise(r => setTimeout(r, 500)); }
  throw new Error(`Timed out waiting for ${what}`);
}
function pause(ms) { return page.waitForTimeout(ms); }
function station(name) { return page.getByRole('link', { name, exact: true }).first(); }
async function moveTo(locator) {
  await locator.waitFor({ state: 'visible' });
  await locator.scrollIntoViewIfNeeded();
  const b = await locator.boundingBox();
  const target = { x: b.x + b.width / 2, y: b.y + b.height / 2 };
  await page.mouse.move(target.x, target.y, { steps: Math.max(8, Math.round(Math.hypot(target.x - pos.x, target.y - pos.y) / 18)) });
  pos = target;
}
async function click(locator, wait = 450) {
  await moveTo(locator);
  await pause(180);
  await page.mouse.down();
  await page.mouse.up();
  await pause(wait);
}
async function type(locator, text) {
  await click(locator, 150);
  await locator.pressSequentially(text, { delay: 70 });
  await pause(250);
}
// Scrolls the page smoothly until the element is near the top, as a person would with the wheel.
async function scrollTo(locator) {
  await locator.waitFor();
  const content = { x: W * 0.6, y: H * 0.6 };
  await page.mouse.move(content.x, content.y, { steps: 10 });
  pos = content;
  for (let i = 0; i < 40; i++) {
    const { y } = await locator.boundingBox();
    const dy = y - 90;
    if (Math.abs(dy) < 12) break;
    await page.mouse.wheel(0, Math.sign(dy) * Math.min(Math.abs(dy), 45));
    await pause(25);
  }
  await pause(300);
}
// Runs in the page: the video does not show the real pointer, so draw one, with a ring on each click.
function drawCursor() {
  addEventListener('DOMContentLoaded', () => {
    const cursor = document.createElement('div');
    cursor.innerHTML = '<svg width="22" height="22" viewBox="0 0 24 24"><path d="M4 2 L4 20 L9 15 L12.5 22 L15.5 20.5 L12 14 L19 14 Z" fill="#111" stroke="#fff" stroke-width="1.6" stroke-linejoin="round"/></svg>';
    Object.assign(cursor.style, { position: 'fixed', left: '0', top: '0', zIndex: '2147483647', pointerEvents: 'none' });
    const ring = document.createElement('div');
    Object.assign(ring.style, { position: 'fixed', width: '28px', height: '28px', borderRadius: '50%', border: '3px solid rgba(180,83,9,.8)', zIndex: '2147483646', pointerEvents: 'none', opacity: '0' });
    document.body.append(cursor, ring);
    addEventListener('mousemove', e => { cursor.style.transform = `translate(${e.clientX}px, ${e.clientY}px)`; }, true);
    addEventListener('mousedown', e => {
      ring.style.transition = 'none';
      Object.assign(ring.style, { left: `${e.clientX - 14}px`, top: `${e.clientY - 14}px`, opacity: '1', transform: 'scale(.6)' });
      requestAnimationFrame(() => {
        ring.style.transition = 'opacity .45s, transform .45s';
        Object.assign(ring.style, { opacity: '0', transform: 'scale(1.4)' });
      });
    }, true);
  });
}
