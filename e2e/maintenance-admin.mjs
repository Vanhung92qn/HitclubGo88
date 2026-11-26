#!/usr/bin/env node
// Drives the real admin page "Hệ thống › Bảo trì" (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15) on the local stack of
// e2e/maintenance-admin-local.mjs: two nights of host reports written by the worker's own host-report, a compaction, a reconciliation and
// a pass of each retention table on time. The admin signs in with its password and the TOTP code of its otpauth URI, opens the page, and
// it says what the reports say and that nothing is amiss; the newest report moved back 27 hours in the database, the page — read again —
// turns red and says the report is stale. At 1280 and 400 px, no page error, no 5xx, no CSP violation.
//
// Environment (set by e2e/maintenance-admin-local.mjs):
//   E2E_ADMIN_URL       the admin host's own https origin
//   E2E_ADMIN_USER      the admin the runner bootstrapped, and E2E_ADMIN_PASSWORD its password
//   E2E_ADMIN_OTPAUTH   the otpauth:// URI the bootstrap printed (its secret makes the codes)
//   E2E_PG, E2E_PSQL    the database, as the cluster's admin role
//   E2E_ARTIFACTS_DIR   where the screenshots and steps go
//   E2E_CHROME          the browser (default the machine's Chrome)
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const STEP_MS = 30_000;

const steps = [];
const pageErrors = [];
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} maintenance: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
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

async function run(page, dir) {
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

  // ---- The page, calm: what the two nights' reports say.
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  if (!step('Hệ thống › Bảo trì opens', await shown(page.locator('.mt-hero h2', { hasText: 'Bảo trì' })))) return;
  step('nothing is amiss: the pill says so, and the calm line', await shown(page.locator('.mt-hero .mt-pill.ok', { hasText: 'Ổn định' }))
    && await shown(page.locator('.mt-calm')));
  step('the disk as production measured it on 26/11: 44,5 % once the build cache BuildKit can give back is not counted, 79,75 % by the numbers df gave',
    await shown(page.locator('.mt-big', { hasText: '44,5 %' })) && await shown(page.locator('.mt-big small', { hasText: '79,75 %' })));
  const reports = await page.locator('.mt-table').last().locator('tbody tr').count();
  step('the two nights are listed, the newest with the container it removed', reports === 2 && await shown(page.locator('.mt-table td', { hasText: 'sport-cap' })), { reports });
  // The size the card shows is the database's own, in its two decimals of a GB (it grows by bytes between the two reads, not by 10 MB).
  const dbBytes = Number(psql('SELECT pg_database_size(current_database())'));
  const expected = `${(dbBytes / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: 2 })} GB`;
  const shownDb = (await page.locator('.mt-card', { hasText: 'Cơ sở dữ liệu' }).locator('.mt-big').first().textContent()) ?? '';
  step('the database card says the database\'s own size', dbBytes > 0 && shownDb.startsWith(expected), { shownDb, expected });
  step('every retention table\'s newest pass is listed as done', (await page.locator('.mt-card', { hasText: 'Dọn dữ liệu không tiền' }).locator('td', { hasText: 'xong' }).count()) === 3);
  await page.screenshot({ path: path.join(dir, 'maintenance-calm-1280.png'), fullPage: true });

  // ---- The newest report 27 hours old: the page, read again, turns red.
  psql("UPDATE report.host_check SET checked_at = clock_timestamp() - interval '27 hours' WHERE id = (SELECT max(id) FROM report.host_check)");
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  step('a host report 27 hours old turns the page red', await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Cần xử lý ngay' })));
  step('and says the report is stale, by how long', await shown(page.locator('.mt-alert.urgent', { hasText: 'Báo cáo máy gần nhất đã 27' })));
  await page.screenshot({ path: path.join(dir, 'maintenance-stale-1280.png'), fullPage: true });

  // ---- A read that fails — the server's 500, then no network at all — never leaves the page green: it says it cannot read. The 500s
  // made here on purpose are not the page's 5xx.
  const madeOnPurpose = httpErrors.length;
  for (const [how, fail] of [['a 500', (route) => route.fulfill({ status: 500, body: '' })], ['no network', (route) => route.abort()]]) {
    await page.route('**/api/admin/maintenance', fail);
    await page.locator('.nav-item', { hasText: 'Bot Telegram' }).first().click();
    await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
    step(`a read that fails (${how}) says so in red, never green`,
      await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Không đọc được' })) && (await page.locator('.mt-pill.ok').count()) === 0);
    await page.unroute('**/api/admin/maintenance');
  }
  httpErrors.splice(madeOnPurpose);
  await page.locator('.nav-item', { hasText: 'Bot Telegram' }).first().click();
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Cần xử lý ngay' }));

  // ---- A phone's width.
  await page.setViewportSize({ width: 400, height: 860 });
  await page.waitForTimeout(400);
  const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 400 px the page is no wider than the screen', narrow.page <= narrow.screen, narrow);
  await page.screenshot({ path: path.join(dir, 'maintenance-phone.png'), fullPage: true });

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
    await fs.writeFile(path.join(dir, 'maintenance-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} maintenance ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
