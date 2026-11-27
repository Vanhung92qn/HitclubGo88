#!/usr/bin/env node
// Drives the real admin page "Hệ thống › Bảo trì" (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15) on the local stack of
// e2e/maintenance-admin-local.mjs: two nights of host reports written by the worker's own host-report, a compaction, a reconciliation and
// a pass of each retention table on time, and two attempts of the compaction by the worker's own ledger-compact (§14: a dry run, a real
// one with nothing due). The admin signs in with its password and the TOTP code of its otpauth URI, opens the page (version 2: five
// tiles, the disk's bar, the attempts as bars, the nights as lines), and it says what the reports say, lists the attempts and says
// nothing is amiss — at 1280 and 1680 px; the newest report moved back 27 hours in the database, the page — read again — turns red and
// says the report is stale. A compaction run left unfinished: while a session holds the compaction's lock it runs,
// once none does it died mid-way — the page reads pg_locks itself. A read that fails — on a fresh page, then on one that has read — never
// leaves it green: the numbers it last read stay, greyed whole. At 1280 and 400 px, no page error, no 5xx, no CSP violation.
//
// Environment (set by e2e/maintenance-admin-local.mjs):
//   E2E_ADMIN_URL       the admin host's own https origin
//   E2E_ADMIN_USER      the admin the runner bootstrapped, and E2E_ADMIN_PASSWORD its password
//   E2E_ADMIN_OTPAUTH   the otpauth:// URI the bootstrap printed (its secret makes the codes)
//   E2E_PG, E2E_PSQL    the database, as the cluster's admin role
//   E2E_ARTIFACTS_DIR   where the screenshots and steps go
//   E2E_CHROME          the browser (default the machine's Chrome)
import { spawn, spawnSync } from 'node:child_process';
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

// The compaction's advisory lock (LedgerCompactor.LockKey, COMPACT1) as pg_locks keeps a bigint key: high half, low half, objsubid 1 — in
// THIS database only: the test cluster is shared, and other databases' compactions hold COMPACT1 in theirs.
const LOCK_KEY = 0x434F4D5041435431n;
const OUR_LOCK = `locktype = 'advisory' AND classid::bigint = ${LOCK_KEY >> 32n} AND objid::bigint = ${LOCK_KEY & 0xFFFFFFFFn} AND objsubid = 1
  AND granted AND database = (SELECT oid FROM pg_catalog.pg_database WHERE datname = current_database())`;
const LOCK_HELD = `SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_locks WHERE ${OUR_LOCK})`;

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
  step('nothing is amiss: the pill says so, no alert, and every tile is calm', await shown(page.locator('.mt-hero .mt-pill.ok', { hasText: 'Ổn định' }))
    && (await page.locator('.mt-alert').count()) === 0 && (await page.locator('.mt-kpi.ok').count()) === 5
    && (await page.locator('.mt-kpi.warning, .mt-kpi.urgent').count()) === 0);
  const diskTile = page.locator('.mt-kpi', { hasText: 'Ổ đĩa' });
  step('the disk as production measured it on 26/11: 44,5 % once the build cache BuildKit can give back is not counted, 79,75 % by the numbers df gave',
    await shown(diskTile.locator('.mt-kpi-value', { hasText: '44,5 %' })) && await shown(diskTile.locator('.mt-kpi-sub', { hasText: '79,75 %' }))
      && await shown(diskTile.locator('.mt-ring')));
  step('what fills the disk is one bar, its parts named with their sizes', (await page.locator('.mt-stack .mt-seg').count()) >= 4
    && await shown(page.locator('.mt-legend li', { hasText: 'Cache dọn được' })));
  step('the two nights are drawn, the newest with the container it removed', await shown(page.locator('.mt-nights .mt-panel-aside', { hasText: '2 báo cáo' }))
    && (await page.locator('.mt-nights .mt-spark').count()) === 2 && await shown(page.locator('.mt-removed', { hasText: 'sport-cap' })));
  // The size the card shows is the database's own, in its two decimals of a GB (it grows by bytes between the two reads, not by 10 MB).
  const dbBytes = Number(psql('SELECT pg_database_size(current_database())'));
  const expected = `${(dbBytes / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: 2 })} GB`;
  const shownDb = (await page.locator('.mt-kpi', { hasText: 'Cơ sở dữ liệu' }).locator('.mt-kpi-value').first().textContent()) ?? '';
  step('the database tile says the database\'s own size', dbBytes > 0 && shownDb.startsWith(expected), { shownDb, expected });
  step('every retention table\'s newest pass is listed as done, and the tile says 3/3',
    (await page.locator('.mt-ret-row .mt-badge.ok', { hasText: 'xong' }).count()) === 3
      && await shown(page.locator('.mt-kpi', { hasText: 'Dọn dữ liệu' }).locator('.mt-kpi-value', { hasText: '3/3' })));
  // The compaction's attempts, written by the worker's ledger-compact: the real one with nothing due, newest first, then the dry run.
  const attemptRows = await page.locator('.mt-attempt').allTextContents();
  step('the compaction\'s two attempts are listed, newest first: done with nothing to compact, then the dry run (not judged)',
    attemptRows.length === 2 && attemptRows[0].includes('xong — không có gì để nén') && attemptRows[1].includes('chạy thử')
      && attemptRows[1].includes('không xét') && attemptRows.every((row) => row.includes('e2e')), attemptRows);
  const compaction = page.locator('.mt-panel', { hasText: 'Nén sổ cái' });
  step('the compaction tells the newest real attempt — on its tile too —, its two attempts as bars, and the lock free',
    await shown(compaction.locator('.mt-facts dd', { hasText: 'xong — không có gì để nén' }))
      && await shown(page.locator('.mt-kpi', { hasText: 'Nén sổ cái' }).locator('.mt-kpi-value', { hasText: 'Xong' }))
      && (await compaction.locator('.mt-bar').count()) === 2 && await shown(compaction.locator('.mt-lock', { hasText: 'không ai giữ' })));
  await page.setViewportSize({ width: 1680, height: 1000 });
  await page.waitForTimeout(1500);
  const wide = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 1680 px the page fills the width and no wider', wide.page <= wide.screen, wide);
  await page.screenshot({ path: path.join(dir, 'maintenance-calm-1680.png'), fullPage: true });
  // The dark theme, for a person to look at: the page keeps to the system's tokens.
  await page.evaluate(() => document.documentElement.setAttribute('data-theme', 'dark'));
  await page.waitForTimeout(400);
  await page.screenshot({ path: path.join(dir, 'maintenance-calm-1680-dark.png'), fullPage: true });
  await page.evaluate(() => document.documentElement.removeAttribute('data-theme'));
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.screenshot({ path: path.join(dir, 'maintenance-calm-1280.png'), fullPage: true });

  // ---- The newest report 27 hours old: the page, read again, turns red.
  psql("UPDATE report.host_check SET checked_at = clock_timestamp() - interval '27 hours' WHERE id = (SELECT max(id) FROM report.host_check)");
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  step('a host report 27 hours old turns the page red', await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Cần xử lý ngay' })));
  step('and says the report is stale, by how long', await shown(page.locator('.mt-alert.urgent', { hasText: 'Báo cáo máy gần nhất đã 27' })));
  await page.screenshot({ path: path.join(dir, 'maintenance-stale-1280.png'), fullPage: true });

  // ---- A compaction run started 10 minutes ago, not finished. A session holds the compaction's lock (a psql of its own, for 60 s): it
  // runs — nothing said of it yet. The session gone: it died mid-way, and the page says so.
  psql("INSERT INTO ledger.compaction_run (started_at, started_by, cutoff) VALUES (clock_timestamp() - interval '10 minutes', 'scheduled', clock_timestamp() - interval '30 days')");
  const holder = spawn(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', `SELECT pg_advisory_lock(${LOCK_KEY}); SELECT pg_sleep(60)`], { stdio: 'ignore' });
  let held = false;
  for (let i = 0; i < 40 && !held; i++) {
    held = psql(LOCK_HELD) === 't';
    if (!held) await new Promise((resolve) => setTimeout(resolve, 250));
  }
  try {
    await page.reload({ waitUntil: 'load' });
    await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
    const runs = page.locator('.mt-panel', { hasText: 'Nén sổ cái' });
    step('while a session holds the compaction\'s lock, the run not finished runs: the page says the lock is held, and nothing of a death',
      held && await shown(runs.locator('.mt-lock.held', { hasText: 'đang có phiên giữ' })) && (await page.locator('.mt-alert', { hasText: 'đã chết giữa chừng' }).count()) === 0,
      { held });
  } finally {
    // A backend in pg_sleep does not notice its client gone: ended from the server's side, its session lets go of the lock at once.
    psql(`SELECT count(pg_terminate_backend(pid)) FROM pg_catalog.pg_locks WHERE ${OUR_LOCK}`);
    holder.kill();
  }
  for (let i = 0; i < 40 && psql(LOCK_HELD) === 't'; i++) await new Promise((resolve) => setTimeout(resolve, 250));
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  step('once no session holds it, the run not finished died mid-way — urgent',
    await shown(page.locator('.mt-alert.urgent', { hasText: 'đã chết giữa chừng' }))
      && await shown(page.locator('.mt-panel', { hasText: 'Nén sổ cái' }).locator('.mt-lock', { hasText: 'không ai giữ' }))
      && await shown(page.locator('.mt-kpi.urgent', { hasText: 'Nén sổ cái' })));
  await page.screenshot({ path: path.join(dir, 'maintenance-died-1280.png'), fullPage: true });

  // ---- A read that fails — the server's 500, then no network at all — never leaves the page green: it says it cannot read. The 500s
  // made here on purpose are not the page's 5xx.
  const madeOnPurpose = httpErrors.length;
  for (const [how, fail] of [['a 500', (route) => route.fulfill({ status: 500, body: '' })], ['no network', (route) => route.abort()]]) {
    await page.route('**/api/admin/maintenance', fail);
    await page.locator('.nav-item', { hasText: 'Bot Telegram' }).first().click();
    await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
    step(`a fresh page whose read fails (${how}) says so in red, never green`,
      await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Không đọc được' })) && (await page.locator('.mt-pill.ok').count()) === 0
        && await shown(page.locator('.mt.mt-stale')));
    await page.unroute('**/api/admin/maintenance');
  }
  httpErrors.splice(madeOnPurpose);
  await page.locator('.nav-item', { hasText: 'Bot Telegram' }).first().click();
  await page.locator('.nav-item', { hasText: 'Bảo trì' }).first().click();
  await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Cần xử lý ngay' }));

  // ---- A read that fails once the page has read: what it read stays, greyed whole — nothing of it green — and says it may be old. The
  // page reads again on its own minute; the 500s made here on purpose are not the page's 5xx.
  const madeOnPurposeLater = httpErrors.length;
  await page.route('**/api/admin/maintenance', (route) => route.fulfill({ status: 500, body: '' }));
  const greyed = await page.waitForFunction(() => {
    const tiles = document.querySelector('.mt.mt-stale .mt-kpis');
    const panels = document.querySelector('.mt.mt-stale .mt-panels');
    return !!tiles && !!panels && getComputedStyle(tiles).filter === 'grayscale(1)' && getComputedStyle(panels).filter === 'grayscale(1)';
  }, null, { timeout: 75_000, polling: 500 }).then(() => true, () => false);
  const kept = await page.locator('.mt-kpi').count();
  step('a read that fails after a good one keeps the numbers, greyed whole, and says they may be old',
    greyed && kept === 5 && await shown(page.locator('.mt-hero .mt-pill.urgent', { hasText: 'Không đọc được' }))
      && await shown(page.locator('.mt-alert.urgent', { hasText: 'số bên dưới là của lần đọc lúc' })), { greyed, kept });
  await page.screenshot({ path: path.join(dir, 'maintenance-stale-1280.png'), fullPage: true });
  await page.unroute('**/api/admin/maintenance');
  for (let i = httpErrors.length - 1; i >= madeOnPurposeLater; i--) {
    if (httpErrors[i].includes('/api/admin/maintenance')) httpErrors.splice(i, 1);
  }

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
