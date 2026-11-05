#!/usr/bin/env node
// Drives the real admin page of Xèng (docs/THIET-KE-XENG.md §4.11, step G) while e2e/xeng-flow.mjs plays the real client on the same stack (e2e/xeng-local.mjs with
// E2E_ADMIN=1): the admin signs in with its password and the TOTP code of its otpauth URI, opens "Chỉnh cầu → Xèng", waits for a round with real money on it, lets the page
// choose the result that leaves the house the most and sets it with the page's own buttons — and the database's next close lays exactly that, marked steered; auto-lose saved and
// put back; an order cleared; the page at 1280 and 400 px, no page error, no 5xx.
//
// Environment (set by e2e/xeng-local.mjs):
//   E2E_ADMIN_URL       the admin host's own https origin
//   E2E_ADMIN_USER      the admin the runner bootstrapped, and E2E_ADMIN_PASSWORD its password
//   E2E_ADMIN_OTPAUTH   the otpauth:// URI the bootstrap printed (its secret makes the codes)
//   E2E_PG, E2E_PSQL    the database, as the cluster's admin role: what the page did, read in the rows
//   E2E_ARTIFACTS_DIR   where the screenshots and steps go
//   E2E_CHROME          the browser (default the machine's Chrome)
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const GAME = 404;
const RING = [3, 8, 9, 13, 12, 11, 1, 14, 7, 6, 19, 3, 5, 4, 14, 17, 16, 1, 10, 7, 15, 5, 18, 2];
const WAIT_MS = 240_000;
const STEP_MS = 30_000;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const sideOf = (score) => (score <= 6 ? 0 : score === 7 ? 1 : 2);

const steps = [];
const pageErrors = [];
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} admin: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
  return Boolean(ok);
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

async function until(test, timeoutMs) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const value = await test();
    if (value) return value;
    await sleep(250);
  }
  return null;
}

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise).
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

const board = (page) => page.evaluate(async (gid) => {
  const res = await fetch(`/api/admin/games/${gid}/xeng-table`, { headers: { Accept: 'application/json' } });
  return res.ok ? res.json() : null;
}, GAME);

async function run(page, dir) {
  const base = process.env.E2E_ADMIN_URL;
  await page.goto(base, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  await page.locator('.nav-item', { hasText: 'Xèng' }).first().click();
  const drawn = await until(() => page.evaluate(() => ({
    cells: document.querySelectorAll('.xg-cell img').length,
    boxes: document.querySelectorAll('.xg-box').length,
    lines: document.querySelectorAll('.xg-line').length,
    title: document.querySelector('.page-title')?.textContent ?? '',
  })).then((d) => (d.cells === 24 && d.boxes === 10 && d.lines === 19 ? d : null)), STEP_MS);
  if (!step('"Chỉnh cầu → Xèng": the ring of 24, the ten boxes, the 19 lines of the house\'s net', drawn, drawn)) return;
  const ringShown = await page.evaluate(() => [...document.querySelectorAll('.xg-cell img')].map((img) => img.getAttribute('src')));
  const names = ['', 'mango', 'mango-x3', 'watermelon', 'watermelon-x3', 'apple', 'apple-x3', 'orange', 'orange-x3', 'bell', 'bell-x3', 'bar-x100', 'bar-x50', 'bar-x25', 'star', 'star-x3', 'seven', 'seven-x3', 'jackpot', 'lucky'];
  step('the ring shows the client\'s pictures cell by cell', ringShown.every((src, i) => src === `/xeng/${names[RING[i]]}.png`), ringShown.slice(0, 4));
  const pictures = await page.evaluate(async () => {
    const all = [...document.querySelectorAll('.xg-cell img, .xg-box img, .xg-line img')];
    await Promise.all(all.map((img) => (img.complete ? null : new Promise((resolve) => { img.onload = resolve; img.onerror = resolve; }))));
    return all.filter((img) => img.naturalWidth === 0).map((img) => img.getAttribute('src'));
  });
  step('every picture loads', pictures.length === 0, pictures);

  // A round with the client's real money on it, betting open for a while yet.
  const live = await until(async () => {
    const b = await board(page);
    if (!b || !b.round || b.round.status !== 1 || b.gates.length === 0) return null;
    return Date.parse(b.round.closesAt) - Date.parse(b.now) > 6_000 ? b : null;
  }, WAIT_MS);
  if (!step('a round with real money on it, betting open', live, null)) return;
  await sleep(1_500);
  await page.screenshot({ path: path.join(dir, 'admin-board.png'), fullPage: true });

  await page.locator('.xg-best').click();
  const chosen = await page.evaluate(() => {
    const cell = document.querySelector('.xg-net.on');
    return cell ? { title: cell.getAttribute('title'), best: cell.classList.contains('best') } : null;
  });
  step('"Nhà lời nhất" picks a line the house keeps the most on', chosen?.best, chosen);
  await page.locator('.xg-go').click();
  const toast = await until(() => page.evaluate(() => document.querySelector('.toast.ok')?.textContent ?? null), STEP_MS);
  step('"Đặt" is taken', toast, toast);
  const order = psql(`SELECT id || ' ' || coalesce(score, 0) || ' ' || coalesce(stop_symbol, 0) || ' ' || cardinality(lucky_symbols) || ' ' || created_by FROM game.xeng_result_override WHERE game_id = ${GAME} AND status = 1`).split(' ');
  const [orderId, score, stop] = order.map(Number);
  const after = await board(page);
  const line = after?.pictures.find((p) => p.kind === stop);
  step('the order waits: the score and the picture the page chose, by this admin', order.length === 5 && score >= 1 && stop >= 1 && order[4] === `admin:${process.env.E2E_ADMIN_USER}`, order);
  step('it is a line the house keeps the most on', line && line.houseNet[sideOf(score)] === after.bestNet, { line, bestNet: after?.bestNet, score });

  // The next close lays it: that score, a cell of that picture, steered.
  const applied = await until(() => {
    const row = psql(`SELECT status || ' ' || coalesce(applied_round_id, 0) FROM game.xeng_result_override WHERE id = ${orderId}`);
    return row.startsWith('2 ') ? Number(row.split(' ')[1]) : null;
  }, WAIT_MS);
  if (!step('the next close applies it', applied, null)) return;
  const laid = psql(`SELECT score || ' ' || cells[1] || ' ' || steered FROM game.xeng_round WHERE id = ${applied}`).split(' ');
  // A boolean joined into text reads 'true' (not psql's 't' of a boolean column).
  step('the round lays that score and a cell of that picture, marked steered', Number(laid[0]) === score && RING[Number(laid[1]) - 1] === stop && laid[2] === 'true', { laid, score, stop });
  const shown = await until(() => page.evaluate(() => ({ result: document.querySelector('.xg-result')?.textContent ?? '', stop: document.querySelectorAll('.xg-cell.stop').length }))
    .then((d) => (d.stop === 1 && d.result.startsWith(`${score} `) ? d : null)), STEP_MS);
  step('the board shows the result once the bets are closed, the stop lit', shown, shown);
  await page.screenshot({ path: path.join(dir, 'admin-locked.png'), fullPage: true });

  // Auto-lose: saved, read back by the database, put back.
  for (const percent of [100, 0]) {
    await page.locator('.xg-auto input[type=range]').fill(String(percent));
    await page.locator('.xg-auto button').click();
    const saved = await until(() => {
      const value = psql(`SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = ${GAME}), -1)`);
      return value === String(percent) ? value : null;
    }, STEP_MS);
    step(`auto-lose saved at ${percent}%`, saved, null);
  }

  // An order set, then cleared from its own box — while bets are open for a while yet, so that no close takes it in between.
  await until(async () => {
    const b = await board(page);
    return b?.round?.status === 1 && Date.parse(b.round.closesAt) - Date.parse(b.now) > 6_000;
  }, WAIT_MS);
  await page.locator('.xg-line').first().locator('.xg-net').nth(2).click();
  await page.locator('.xg-go').click();
  const second = await until(() => psql(`SELECT coalesce((SELECT id FROM game.xeng_result_override WHERE game_id = ${GAME} AND status = 1), 0)`).replace(/^0$/, '') || null, STEP_MS);
  await until(() => page.evaluate(() => Boolean(document.querySelector('.xg-pending button'))), STEP_MS);
  await page.locator('.xg-pending button').click();
  const cleared = await until(() => (psql(`SELECT status FROM game.xeng_result_override WHERE id = ${Number(second)}`) === '3' ? true : null), STEP_MS);
  step('an order cleared from its box is cancelled', second && cleared, { second });
  step('every set and clear is audited',
    psql("SELECT string_agg(action, ',' ORDER BY id) FROM audit.event WHERE action LIKE 'xeng.result.%'") === 'xeng.result.set,xeng.result.set,xeng.result.clear',
    psql("SELECT string_agg(action, ',' ORDER BY id) FROM audit.event WHERE action LIKE 'xeng.result.%'"));

  // On a phone: no page wider than the screen; the ring scrolls in its own frame.
  await page.setViewportSize({ width: 400, height: 860 });
  await sleep(800);
  const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 400 px the page is no wider than the screen', narrow.page <= narrow.screen, narrow);
  await page.screenshot({ path: path.join(dir, 'admin-phone.png'), fullPage: true });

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
    await fs.writeFile(path.join(dir, 'admin-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} admin ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
