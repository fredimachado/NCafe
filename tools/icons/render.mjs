// Draws the web UI's icons into src/UI/NCafe.Web/public: favicon.ico (16, 32 and 48 px) and the web app manifest's
// icon-192.png and icon-512.png. The mark is the sidebar's: lucide's Coffee glyph in the theme's primary-foreground
// colour on a primary rounded square (see app-sidebar.tsx and index.css).
//
// From this folder:
//   npm ci
//   npx playwright install chromium
//   npm run render
import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const OUT = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'src', 'UI', 'NCafe.Web', 'public');

// oklch(0.42 0.08 50) and oklch(0.985 0.01 77), the light theme's --primary and --primary-foreground.
const PRIMARY = '#6f3f22';
const PRIMARY_FOREGROUND = '#fef9f3';

// lucide-react 1.85.0, icons/coffee: a 24-unit glyph drawn with 2-unit round strokes.
const COFFEE = [
  'M10 2v2',
  'M14 2v2',
  'M16 8a1 1 0 0 1 1 1v8a4 4 0 0 1-4 4H7a4 4 0 0 1-4-4V9a1 1 0 0 1 1-1h14a4 4 0 1 1 0 8h-1',
  'M6 2v2',
];

// Small icons get a larger, bolder glyph so it stays readable in a browser tab.
function svg(size) {
  const small = size <= 48;
  const glyph = size * (small ? 0.78 : 0.62);
  const offset = (size - glyph) / 2;
  const paths = COFFEE.map(d => `<path d="${d}"/>`).join('');
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 ${size} ${size}">`
    + `<rect width="${size}" height="${size}" rx="${size * 0.25}" fill="${PRIMARY}"/>`
    + `<g transform="translate(${offset} ${offset}) scale(${glyph / 24})" fill="none" stroke="${PRIMARY_FOREGROUND}" `
    + `stroke-width="${small ? 2.25 : 2}" stroke-linecap="round" stroke-linejoin="round">${paths}</g></svg>`;
}

// An ICO file that holds PNG images, which every current browser and Windows reads.
function ico(images) {
  const header = Buffer.alloc(6 + 16 * images.length);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(images.length, 4);
  let offset = header.length;
  images.forEach(({ size, png }, i) => {
    const entry = 6 + 16 * i;
    header.writeUInt8(size, entry);
    header.writeUInt8(size, entry + 1);
    header.writeUInt16LE(1, entry + 4);
    header.writeUInt16LE(32, entry + 6);
    header.writeUInt32LE(png.length, entry + 8);
    header.writeUInt32LE(offset, entry + 12);
    offset += png.length;
  });
  return Buffer.concat([header, ...images.map(image => image.png)]);
}

const browser = await chromium.launch();
try {
  const page = await browser.newPage();
  const render = async size => {
    await page.setViewportSize({ width: size, height: size });
    await page.setContent(`<body style="margin:0">${svg(size)}</body>`);
    return page.screenshot({ omitBackground: true, clip: { x: 0, y: 0, width: size, height: size } });
  };

  const favicon = [];
  for (const size of [16, 32, 48]) {
    favicon.push({ size, png: await render(size) });
  }
  writeFileSync(join(OUT, 'favicon.ico'), ico(favicon));
  for (const size of [192, 512]) {
    writeFileSync(join(OUT, `icon-${size}.png`), await render(size));
  }
} finally {
  await browser.close();
}
