/**
 * pw-monitor.mjs  —  WorldDesk speed / stability monitor
 *
 * For each world in the Assets folder:
 *   1. Opens it in Playwright Chromium (WebGPU enabled)
 *   2. Applies the world's auto-start patch if any
 *   3. Runs rAF-based FPS sampling for MEASURE_SECS seconds
 *   4. Reports avg FPS, min FPS, console errors
 *
 * Usage:
 *   node tests/pw-monitor.mjs
 *   node tests/pw-monitor.mjs --secs 30        # shorter run
 *   node tests/pw-monitor.mjs --world abyssal-garden
 *
 * Requirements:  node >= 18,  npx playwright install chromium  (once)
 */

import { chromium }  from 'playwright';
import { readFileSync, readdirSync, existsSync } from 'fs';
import { join, resolve } from 'path';
import { fileURLToPath } from 'url';

// ── Config ────────────────────────────────────────────────────────────────────
const ROOT        = resolve(fileURLToPath(import.meta.url), '..', '..');
const ASSETS_DIR  = join(ROOT, 'src', 'WorldDesk', 'Assets');
const LOAD_SECS   = 8;    // wait for page to settle before measuring
const SAMPLE_HZ   = 10;   // rAF samples per second used for min-FPS window

// ── CLI args ──────────────────────────────────────────────────────────────────
const args = process.argv.slice(2);
const getArg = (flag) => { const i = args.indexOf(flag); return i >= 0 ? args[i+1] : null; };
const MEASURE_SECS  = parseInt(getArg('--secs')  ?? '60', 10);
const FILTER_WORLD  = getArg('--world');
const SKIP_WEBGPU   = args.includes('--skip-webgpu');

// ── Discover worlds ───────────────────────────────────────────────────────────
function discoverWorlds() {
  const worlds = [];
  for (const dir of readdirSync(ASSETS_DIR, { withFileTypes: true })) {
    if (!dir.isDirectory()) continue;
    const folder    = join(ASSETS_DIR, dir.name);
    const jsonPath  = join(folder, 'world.json');
    const meta      = existsSync(jsonPath)
        ? JSON.parse(readFileSync(jsonPath, 'utf8').replace(/^\uFEFF/, ''))
        : {};
    const entry     = meta.entry ?? 'index.html';
    const htmlPath  = join(folder, entry);
    if (!existsSync(htmlPath)) continue;
    worlds.push({
      id:        dir.name,
      name:      meta.name ?? dir.name,
      url:       'file:///' + htmlPath.replace(/\\/g, '/'),
      needsWebGpu: meta.needs?.webgpu ?? false,
      autoStart:   meta.patch?.autoStart ?? null,
      hide:        meta.patch?.hide      ?? [],
    });
  }
  return worlds;
}

// ── FPS injection ─────────────────────────────────────────────────────────────
const FPS_SCRIPT = (sampleHz) => `
(function() {
  window.__wdFps = { samples: [], last: performance.now() };
  let count = 0;
  function raf(now) {
    count++;
    if (now - window.__wdFps.last >= ${1000 / sampleHz}) {
      const elapsed = (now - window.__wdFps.last) / 1000;
      window.__wdFps.samples.push(Math.round(count / elapsed));
      count = 0;
      window.__wdFps.last = now;
    }
    requestAnimationFrame(raf);
  }
  requestAnimationFrame(raf);
})();
`;

const READ_FPS = `
(function() {
  const s = window.__wdFps?.samples ?? [];
  if (!s.length) return { avg: 0, min: 0, count: 0 };
  const avg = Math.round(s.reduce((a,b) => a+b, 0) / s.length);
  const min = Math.min(...s);
  return { avg, min, count: s.length };
})()
`;

// ── Run one world ─────────────────────────────────────────────────────────────
async function runWorld(browser, world) {
  const errors  = [];
  const context = await browser.newContext();
  const page    = await context.newPage();

  page.on('console', msg => {
    if (msg.type() === 'error') errors.push(msg.text().slice(0, 120));
  });
  page.on('pageerror', err => errors.push(err.message.slice(0, 120)));

  // Hide selectors and start FPS sampling before page scripts run
  await page.addInitScript(FPS_SCRIPT(SAMPLE_HZ));
  if (world.hide.length) {
    const css = world.hide.map(s => `${s}{display:none!important}`).join('\n');
    await page.addStyleTag({ content: css });
  }

  await page.goto(world.url, { waitUntil: 'domcontentloaded', timeout: 30_000 });

  // Auto-start
  if (world.autoStart?.click) {
    try {
      await page.waitForSelector(world.autoStart.click, { timeout: 5_000 });
      await page.click(world.autoStart.click);
    } catch { /* selector not found — world may not need it */ }
  }
  if (world.autoStart?.js) {
    await page.evaluate(world.autoStart.js).catch(() => {});
  }

  // Let it settle
  await page.waitForTimeout(LOAD_SECS * 1_000);

  // Clear samples collected during load
  await page.evaluate(`window.__wdFps.samples = []; window.__wdFps.last = performance.now();`);

  // Measure
  await page.waitForTimeout(MEASURE_SECS * 1_000);
  const fps = await page.evaluate(READ_FPS);

  await context.close();
  return { fps, errors };
}

// ── Main ──────────────────────────────────────────────────────────────────────
async function main() {
  const allWorlds = discoverWorlds();
  const worlds    = (FILTER_WORLD
      ? allWorlds.filter(w => w.id === FILTER_WORLD || w.name === FILTER_WORLD)
      : allWorlds)
      .filter(w => !(SKIP_WEBGPU && w.needsWebGpu));

  if (!worlds.length) {
    if (SKIP_WEBGPU && allWorlds.every(w => w.needsWebGpu)) {
      console.log('All worlds require WebGPU — skipped in headless mode.');
      process.exit(0);
    }
    console.error(`No worlds found in ${ASSETS_DIR}`);
    process.exit(1);
  }

  console.log(`\nWorldDesk Speed Monitor  |  ${MEASURE_SECS}s per world\n`);
  console.log(`${'World'.padEnd(24)} ${'Avg FPS'.padStart(8)} ${'Min FPS'.padStart(8)} ${'Errors'.padStart(7)}`);
  console.log('─'.repeat(52));

  const browser = await chromium.launch({
    headless: !args.includes('--headed'),
    args: [
      '--enable-unsafe-webgpu',
      '--enable-features=Vulkan',
      '--use-angle=vulkan',
      '--disable-web-security',
    ],
  });

  let allPassed = true;
  for (const world of worlds) {
    process.stdout.write(`  ${world.name.padEnd(22)} `);
    try {
      const { fps, errors } = await runWorld(browser, world);
      // Filter out known headless-only errors (no real GPU).
      const realErrors = errors.filter(e =>
        !(world.needsWebGpu && (e.includes('WebGPU') || e.includes('webgpu') || /^\s+at /.test(e))));
      const pass = fps.avg >= 55 && realErrors.length === 0;
      if (!pass) allPassed = false;
      const mark = pass ? '✓' : '✗';
      const gpuNote = world.needsWebGpu && !args.includes('--headed') ? ' [WebGPU:headless]' : '';
      console.log(
        `${String(fps.avg).padStart(7)} ${String(fps.min).padStart(8)}  ${String(realErrors.length).padStart(5)}  ${mark}${gpuNote}`
      );
      if (realErrors.length) realErrors.slice(0, 3).forEach(e => console.log(`    ⚠ ${e}`));
    } catch (err) {
      allPassed = false;
      console.log(`  ERROR: ${err.message}`);
    }
  }

  await browser.close();
  console.log('\n' + (allPassed ? '✓ All worlds passed.' : '✗ Some worlds failed.'));
  process.exit(allPassed ? 0 : 1);
}

main().catch(err => { console.error(err); process.exit(1); });
