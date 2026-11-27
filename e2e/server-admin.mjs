#!/usr/bin/env node
// Drives the real admin page "Hệ thống › Máy chủ" (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15) on the local stack of
// e2e/maintenance-admin-local.mjs, through the whole road a sample takes: files written into the directory the worker reads, as
// deploy/scripts/host-sample.py writes them (production's shape of 2026-11-27, an hour of minutes, the CPU rising and falling), picked up
// by the real worker's HostSampleService into report.host_sample — a file that is not a sample is left out, never written — and read by
// the real admin host as backoffice_app. The admin signs in with its password and TOTP code, opens the page, and it says what the newest
// sample says: six calm tiles, four charts over the hour, a day and a week, the ten running containers by what they are (the five stopped
// apart), the busiest processes by CPU then by memory. The samples moved ten minutes back in the database, the page — read again — turns
// red and greys what it shows; a read that fails says so in red. At 1280 and 1680 px, dark and light, and 400 px: no page error, no 5xx,
// no CSP violation.
//
// Environment (set by e2e/maintenance-admin-local.mjs):
//   E2E_ADMIN_URL       the admin host's own https origin
//   E2E_ADMIN_USER      the admin the runner bootstrapped, and E2E_ADMIN_PASSWORD its password
//   E2E_ADMIN_OTPAUTH   the otpauth:// URI the bootstrap printed (its secret makes the codes)
//   E2E_PG, E2E_PSQL    the database, as the cluster's admin role
//   E2E_SAMPLES         the directory the worker reads the samples from (HostSample:Directory)
//   E2E_ARTIFACTS_DIR   where the screenshots and steps go
//   E2E_CHROME          the browser (default the machine's Chrome)
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const STEP_MS = 30_000;
const MINUTE = 60_000;

const steps = [];
const pageErrors = [];
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} server: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
  return Boolean(ok);
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-v', 'ON_ERROR_STOP=1', '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

function totp(uri, at = Date.now()) {
  const query = new URL(uri).searchParams;
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of query.get('secret').replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => parseInt(byte, 2)));
  const period = Number(query.get('period') ?? 30);
  const digits = Number(query.get('digits') ?? 6);
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 1000 / period)));
  const mac = crypto.createHmac((query.get('algorithm') ?? 'SHA1').toLowerCase(), key).update(counter).digest();
  const offset = mac[mac.length - 1] & 15;
  return String((mac.readUInt32BE(offset) & 0x7fffffff) % 10 ** digits).padStart(digits, '0');
}

const shown = (locator, timeout = STEP_MS) => locator.first().waitFor({ timeout }).then(() => true, () => false);

// Production's machine on 2026-11-27 (host-sample.py --print, read-only): its containers and its busiest processes.
const CONTAINERS = [
  ['ae-sexy', 'running', 403, 2246385664], ['platform-gamehost-blue-1', 'running', 379, 705466368],
  ['platform-postgres-1', 'running', 286, 2290843648], ['sxx-collector', 'running', 47, 568561664], ['live-monitor', 'running', 17, 92372992],
  ['platform-worker-1', 'running', 10, 170184704], ['platform-api-1', 'running', 8, 103997440], ['live-gost', 'running', 5, 15224832],
  ['platform-admin-1', 'running', 2, 120721408], ['platform-caddy-1', 'running', 0, 33267712], ['b52-vnc', 'created', null, null],
  ['hit-keeper', 'created', null, null], ['hit-vnc', 'created', null, null], ['platform-gamehost-green-1', 'exited', null, null],
  ['platform-migrator-1', 'exited', null, null],
].map(([name, state, cpu, memory]) => ({ name, state, cpu_milli: cpu, memory_bytes: memory }));
const TOP = [
  ['chrome', 'ae-sexy', 9, 1453, 253489152], ['postgres', 'platform-postgres-1', 31, 1286, 499941376],
  ['dotnet', 'platform-gamehost-blue-1', 1, 392, 659480576], ['MainThread', 'ae-sexy', 1, 49, 1334583296],
  ['dotnet', 'platform-worker-1', 1, 49, 108556288], ['chrome-headless', 'sxx-collector', 7, 29, 416817152], ['Xvfb', 'ae-sexy', 1, 29, 5406720],
  ['dotnet', 'platform-api-1', 1, 9, 60903424], ['LiveMonitor', 'live-monitor', 1, 9, 56582144], ['gost', 'live-gost', 1, 9, 13877248],
  ['dockerd', null, 1, 0, 144519168], ['dotnet', 'platform-admin-1', 1, 0, 75866112],
].map(([name, container, count, cpu, memory]) => ({ name, container, count, cpu_milli: cpu, memory_bytes: memory }));

// The minute i of the hour: CPU between 25 % and 55 % of eight cores, memory a little up and down.
function sampleAt(ms, i) {
  return {
    taken_at_ms: ms, window_ms: 60_012, cores: 8, cpu_milli: Math.round(3200 + 1200 * Math.sin(i / 7)),
    memory_bytes: 16768798720, memory_available_bytes: 9886326784 - Math.round(200e6 * Math.sin(i / 11)),
    swap_bytes: 4294963200, swap_free_bytes: 3547971584, load_hundredths: [216, 272, 320], uptime_seconds: 2795279 + i * 60,
    processes: 259, zombies: 22, network: { interface: 'eth0', rx_bytes_per_second: 40000 + 500 * i, tx_bytes_per_second: 27000 },
    disk_io: { read_bytes_per_second: 0, write_bytes_per_second: 6953007 - 50000 * i }, containers: CONTAINERS, top: TOP,
  };
}

// As the script writes: under a dot name, then renamed — the worker never reads half a sample.
async function leave(directory, sample) {
  const name = `sample-${String(sample.taken_at_ms).padStart(13, '0')}.json`;
  const temporary = path.join(directory, `.${name}.tmp`);
  await fs.writeFile(temporary, JSON.stringify(sample));
  await fs.rename(temporary, path.join(directory, name));
}

async function samplesWritten(count) {
  for (let i = 0; i < 60; i++) {
    if (Number(psql('SELECT count(*) FROM report.host_sample')) >= count) return true;
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  return false;
}

async function run(page, dir) {
  // ---- An hour of samples, the newest now, and a file that is not one: through the real worker.
  const directory = process.env.E2E_SAMPLES;
  const now = Date.now();
  for (let i = 59; i >= 0; i--) await leave(directory, sampleAt(now - i * MINUTE, 59 - i));
  const forged = { ...sampleAt(now - 30 * MINUTE + 500, 0), cmdline: 'postgres -c password=SECRET' };
  await fs.writeFile(path.join(directory, `sample-${String(forged.taken_at_ms).padStart(13, '0')}.json`), JSON.stringify(forged));
  const written = await samplesWritten(60);
  await new Promise((resolve) => setTimeout(resolve, 4000));
  const rows = Number(psql('SELECT count(*) FROM report.host_sample'));
  step('the worker writes every sample left in its directory, and not the file that is not one', written && rows === 60
    && psql("SELECT count(*) FROM report.host_sample WHERE top::text LIKE '%SECRET%'") === '0', { rows });

  await page.addInitScript(() => {
    window.__csp = [];
    document.addEventListener('securitypolicyviolation', (e) => window.__csp.push(`${e.violatedDirective} ${e.blockedURI}`));
  });
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });

  // ---- Calm: what the newest sample says.
  await page.locator('.nav-item', { hasText: 'Máy chủ' }).first().click();
  step('Hệ thống › Máy chủ opens', await shown(page.locator('.mt.sv .mt-hero', { hasText: 'Máy chủ' })));
  step('nothing is amiss: the pill says so, no alert, and the six tiles are calm', await shown(page.locator('.mt-hero .mt-pill.ok', { hasText: 'Ổn định' }))
    && (await page.locator('.mt-alert').count()) === 0 && (await page.locator('.sv .mt-kpi').count()) === 6
    && (await page.locator('.sv .mt-kpi.ok').count()) === 6);
  const newest = sampleAt(now, 59);
  const cpu = `${Math.round((newest.cpu_milli * 100) / 8000)} %`;
  const ram = `${Math.round(((newest.memory_bytes - newest.memory_available_bytes) * 100) / newest.memory_bytes)} %`;
  step('the CPU and RAM tiles say the newest sample, each with its ring',
    await shown(page.locator('.mt-kpi', { hasText: 'CPU' }).locator('.mt-kpi-value', { hasText: cpu }))
      && await shown(page.locator('.mt-kpi', { hasText: 'RAM' }).locator('.mt-kpi-value', { hasText: ram }))
      && (await page.locator('.sv .mt-kpi .mt-ring').count()) === 2, { cpu, ram });
  step('swap, load, network and disk say theirs', await shown(page.locator('.mt-kpi', { hasText: 'Tải máy' }).locator('.mt-kpi-value', { hasText: '2,16' }))
    && await shown(page.locator('.mt-kpi', { hasText: 'Mạng' }).locator('.mt-kpi-sub', { hasText: 'eth0' }))
    && await shown(page.locator('.mt-kpi', { hasText: 'Swap' }).locator('.mt-kpi-value', { hasText: '747 MB' })));
  step('four charts over the hour, each a line', (await page.locator('.sv-chart').count()) === 4 && (await page.locator('.sv-chart .mt-spark').count()) === 4);

  // The range: a day, a week, the hour again — each a read of its own.
  for (const [label, range] of [['24 giờ', 'day'], ['7 ngày', 'week'], ['1 giờ', 'hour']]) {
    const asked = page.waitForResponse((r) => r.url().includes(`/api/admin/server?range=${range}`) && r.status() === 200, { timeout: STEP_MS });
    await page.locator('.sv-range button', { hasText: label }).click();
    const answered = await asked.then(() => true, () => false);
    step(`the charts over ${label}`, answered && await shown(page.locator('.sv-range button.on', { hasText: label }))
      && (await page.locator('.sv-chart .mt-spark').count()) === 4);
  }

  const rowsShown = await page.locator('.sv-row').count();
  step('the ten running containers, by what they are, the five stopped apart', rowsShown === 10
    && await shown(page.locator('.sv-row', { hasText: 'Cơ sở dữ liệu' }).locator('small', { hasText: 'platform-postgres-1' }))
    && (await page.locator('.sv-stopped').count()) === 5, { rowsShown });
  const firstByCpu = (await page.locator('.sv-proc').first().textContent()) ?? '';
  await page.locator('.sv-range button', { hasText: 'RAM' }).click();
  const firstByMemory = (await page.locator('.sv-proc').first().textContent()) ?? '';
  step('the busiest processes: chrome ×9 first by CPU, MainThread first by memory', (await page.locator('.sv-proc').count()) === 10
    && firstByCpu.startsWith('chrome×9') && firstByMemory.startsWith('MainThread'), { firstByCpu, firstByMemory });
  await page.screenshot({ path: path.join(dir, 'server-calm-1280.png'), fullPage: true });

  await page.setViewportSize({ width: 1680, height: 1000 });
  await page.waitForTimeout(1500);
  const wide = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 1680 px the page fills the width and no wider, the six tiles on one row', wide.page <= wide.screen
    && await page.evaluate(() => new Set([...document.querySelectorAll('.sv .mt-kpi')].map((tile) => Math.round(tile.getBoundingClientRect().top))).size === 1), wide);
  await page.screenshot({ path: path.join(dir, 'server-calm-1680.png'), fullPage: true });
  await page.evaluate(() => document.documentElement.setAttribute('data-theme', 'dark'));
  await page.waitForTimeout(600);
  await page.screenshot({ path: path.join(dir, 'server-calm-1680-dark.png'), fullPage: true });
  await page.evaluate(() => document.documentElement.removeAttribute('data-theme'));
  await page.setViewportSize({ width: 1280, height: 900 });

  // ---- The samples ten minutes old: read again, red, and what it shows greyed whole.
  // Ten minutes and a second: the samples are a minute apart, and a key moved onto another's would be refused.
  psql("UPDATE report.host_sample SET taken_at = taken_at - interval '10 minutes 1 second'");
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  await page.locator('.nav-item', { hasText: 'Máy chủ' }).first().click();
  const greyed = await page.waitForFunction(() => {
    const tiles = document.querySelector('.mt.sv.mt-stale .mt-kpis');
    return !!tiles && getComputedStyle(tiles).filter === 'grayscale(1)';
  }, null, { timeout: STEP_MS, polling: 250 }).then(() => true, () => false);
  step('a sample ten minutes old turns the page red, says how old, and greys what it shows', greyed
    && await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Cần xử lý ngay' }))
    && await shown(page.locator('.mt-alert.urgent', { hasText: 'Số đo mới nhất đã cũ' })));
  await page.screenshot({ path: path.join(dir, 'server-stale-1280.png'), fullPage: true });

  // ---- A read that fails: red, never green. The 500s made here on purpose are not the page's 5xx.
  const madeOnPurpose = httpErrors.length;
  await page.route('**/api/admin/server**', (route) => route.fulfill({ status: 500, body: '' }));
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  await page.locator('.nav-item', { hasText: 'Máy chủ' }).first().click();
  step('a read that fails says so in red, never green', await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Không đọc được' }))
    && (await page.locator('.mt-pill.ok').count()) === 0);
  await page.unroute('**/api/admin/server**');
  httpErrors.splice(madeOnPurpose);

  // ---- A phone's width.
  psql("UPDATE report.host_sample SET taken_at = taken_at + interval '10 minutes 1 second'");
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  await page.locator('.nav-item', { hasText: 'Máy chủ' }).first().click();
  await shown(page.locator('.mt-hero .mt-pill.ok', { hasText: 'Ổn định' }));
  await page.setViewportSize({ width: 400, height: 860 });
  await page.waitForTimeout(600);
  const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 400 px the page is no wider than the screen', narrow.page <= narrow.screen, narrow);
  await page.screenshot({ path: path.join(dir, 'server-phone.png'), fullPage: true });

  const csp = await page.evaluate(() => window.__csp ?? []);
  step('no CSP violation', csp.length === 0, csp.slice(0, 6));
  step('no page error', pageErrors.length === 0, pageErrors.slice(0, 6));
  step('no 5xx', httpErrors.length === 0, httpErrors.slice(0, 6));
}

async function main() {
  const dir = process.env.E2E_ARTIFACTS_DIR;
  await fs.mkdir(dir, { recursive: true });
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
  });
  let failed = false;
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    page.on('pageerror', (e) => pageErrors.push(`${e.name}: ${e.message}`.slice(0, 400)));
    page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) pageErrors.push(`console: ${m.text()}`.slice(0, 400)); });
    page.on('response', (r) => { if (r.status() >= 500) httpErrors.push(`${r.status()} ${r.url()}`); });
    await run(page, dir);
  } catch (error) {
    step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = steps.some((s) => !s.ok) || steps.length === 0;
    await fs.writeFile(path.join(dir, 'server-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} server ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
