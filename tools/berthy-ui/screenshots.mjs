// Screenshots of Berthy's terminal UI for the "Deploy with Berthy" page.
// Run: node tools/berthy-ui/screenshots.mjs [environment]   → rewrites images/berthy-ui-{apps,logs,server}.png
//
// It needs VHS (https://github.com/charmbracelet/vhs) with ttyd and ffmpeg on the PATH, the berthy CLI with a context
// for the environment (dev by default), and every app of that environment running. VHS types into a real terminal, so
// the pictures show the environment as it is at that moment.
import { execFileSync } from 'node:child_process';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const OUT = join(ROOT, 'images');
const MANIFEST = join(ROOT, '.berthy');
const env = process.argv[2] ?? 'dev';
if (!/^[a-z0-9-]+$/.test(env)) throw new Error(`Usage: node tools/berthy-ui/screenshots.mjs [environment]`);

// VHS takes paths with forward slashes on every platform.
const slash = (p) => p.replaceAll('\\', '/');
const work = mkdtempSync(join(tmpdir(), 'berthy-ui-'));
const shot = (name) => slash(join(work, `${name}.png`));

// About 105 columns by 24 rows: wide enough for the Apps table, narrow enough to stay readable on a book page, and
// short enough that a picture and the paragraph before it fit on one page of the book.
// The Logs tab lists the apps in alphabetical order, so three steps down is barista, the app with two replicas. Never
// point it at aspire-dashboard: its log holds the dashboard's login link, token included.
const tape = `
Output "${slash(join(work, 'session.gif'))}"
Set Shell "${process.platform === 'win32' ? 'pwsh' : 'bash'}"
Set FontSize 16
Set Width 1120
Set Height 560
Set Padding 14
Hide
Type "cd '${slash(MANIFEST)}'"
Enter
Type "clear"
Enter
Sleep 1s
Type "berthy ui -e ${env}"
Enter
Sleep 7s
Show
Sleep 500ms
Screenshot "${shot('apps')}"
Type "2"
Sleep 1500ms
Down 3
Sleep 500ms
Enter
Sleep 5s
Screenshot "${shot('logs')}"
Type "3"
Sleep 22s
Screenshot "${shot('server')}"
Type "q"
Sleep 1s
`;

try {
  writeFileSync(join(work, 'screenshots.tape'), tape);
  execFileSync('vhs', ['screenshots.tape'], { cwd: work, stdio: 'inherit' });
  // A terminal has few colours, so a 256-colour palette without dithering keeps every pixel and halves the file.
  for (const name of ['apps', 'logs', 'server']) {
    const file = join(OUT, `berthy-ui-${name}.png`);
    execFileSync('ffmpeg', ['-loglevel', 'error', '-y', '-i', join(work, `${name}.png`), '-vf',
      'split[a][b];[a]palettegen=max_colors=256:stats_mode=full[p];[b][p]paletteuse=dither=none', file]);
    console.log(`Wrote ${file}`);
  }
} finally {
  rmSync(work, { recursive: true, force: true });
}
