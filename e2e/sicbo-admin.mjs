#!/usr/bin/env node
// Drives the real admin page of Sicbo (docs/THIET-KE-SICBO-ADMIN.md §3.7, step 3) on the local stack (e2e/sicbo-local.mjs with E2E_ADMIN=1,
// E2E_FLOW=0: the game runs, nobody plays): the admin signs in with its password and the TOTP code of its otpauth URI, opens "Chỉnh cầu →
// Sicbo", chooses 6-6-5 and the toad's bonus on Đôi 6 ×88 with the page's own buttons and sets it for the round taking bets — the database's
// close lays exactly that, marked steered, and the page shows it with what was drawn; "Nhà lời nhất" answers; an order cleared from its box;
// every write audited; Sicbo on the auto-lose page; the page at 1280 and 400 px, no page error, no 5xx.
//
// Environment (set by e2e/sicbo-local.mjs):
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

const GAME = 407;
const WAIT_MS = 240_000;
const STEP_MS = 30_000;
// 6-6-5 wins Lẻ (2), Tài (3), Đôi 6 (10), Cặp 5-6 (32), one face 5 (37), one face 6 (38), Tổng 17 (52).
const WINNING = [2, 3, 10, 32, 37, 38, 52];
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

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

async function until(test, timeoutMs, everyMs = 250) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const value = await test();
    if (value) return value;
    await sleep(everyMs);
  }
  return null;
}

// The admin host takes 60 requests a minute from an address (AdminAuthEndpoints, a flood brake), the page's own polls included
// (about 35 a minute): the harness reads the board no oftener than every 3 s, or it throttles the page it watches.
const BOARD_EVERY_MS = 3_000;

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
  const res = await fetch(`/api/admin/games/${gid}/sicbo-table`, { headers: { Accept: 'application/json' } });
  return res.ok ? res.json() : null;
}, GAME);

// A round taking bets for a while yet: a set made now is for it, and no close takes it in between.
const takingBets = (page) => until(async () => {
  const b = await board(page);
  return b?.round?.status === 1 && Date.parse(b.round.closesAt) - Date.parse(b.now) > 8_000 && Date.parse(b.now) >= Date.parse(b.round.bettingAt) ? b : null;
}, WAIT_MS, BOARD_EVERY_MS);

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
  await page.locator('.nav-item', { hasText: 'Sicbo' }).first().click();
  const drawn = await until(() => page.evaluate(() => ({
    cells: document.querySelectorAll('.sb-cell').length,
    combos: document.querySelectorAll('.sb-combo').length,
    faces: document.querySelectorAll('.sb-face').length,
    title: document.querySelector('.page-title')?.textContent ?? '',
  })).then((d) => (d.cells === 52 && d.combos === 56 && d.faces === 18 ? d : null)), STEP_MS);
  if (!step('"Chỉnh cầu → Sicbo": the 52 gates, the 56 results, three dice of six faces', drawn, drawn)) return;
  const pictures = await page.evaluate(async () => {
    const all = [...document.querySelectorAll('img.sb-die')];
    await Promise.all(all.map((img) => (img.complete ? null : new Promise((resolve) => { img.onload = resolve; img.onerror = resolve; }))));
    return { count: all.length, broken: all.filter((img) => img.naturalWidth === 0).map((img) => img.getAttribute('src')) };
  });
  step('every die face loads (the client\'s)', pictures.count > 0 && pictures.broken.length === 0, pictures);

  // Choose 6-6-5 and the bonus on Đôi 6 ×88, with the page's buttons.
  const live = await takingBets(page);
  if (!step('a round taking bets', live, null)) return;
  for (const [slot, face] of [[0, 6], [1, 6], [2, 5]]) {
    await page.locator('.sb-pick-die').nth(slot).locator('.sb-face').nth(face - 1).click();
  }
  await page.locator('.sb-bonus-pick .chip', { hasText: 'Đôi(6)' }).click();
  await page.locator('.sb-bonus-pick .chip', { hasText: '×88' }).click();
  // The boxes are laid out as the client's table, not by gate id: each carries its gate. The server's preview comes a moment after the choice.
  const lit = await until(() => page.evaluate(() => ({
    win: [...document.querySelectorAll('.sb-cell.win')].map((c) => Number(c.dataset.gate)).sort((x, y) => x - y),
    hot: [...document.querySelectorAll('.sb-cell.hot')].map((c) => Number(c.dataset.gate)),
    head: document.querySelector('.sb-preview')?.textContent ?? '',
    money: document.querySelector('.sb-preview-money')?.textContent ?? '',
  })).then((d) => (d.head.includes('17') && d.head.includes('Tài') && d.money.includes('cửa thắng') ? d : null)), STEP_MS);
  step('the table lights the gates 6-6-5 wins and the bonus gate; the preview says 17 · Tài and its 7 winning gates',
    lit && JSON.stringify(lit.win) === JSON.stringify(WINNING) && JSON.stringify(lit.hot) === '[10]' && lit.money.startsWith('7 cửa thắng'), lit);
  await page.screenshot({ path: path.join(dir, 'admin-choose.png'), fullPage: true });
  await page.locator('.sb-actions .btn.primary').click();
  const toast = await until(() => page.evaluate(() => document.querySelector('.toast.ok')?.textContent ?? null), STEP_MS);
  step('"Đặt cho ván" is taken', toast, toast);
  const order = psql(`SELECT o.id || ' ' || o.round_id || ' ' || o.die1 || o.die2 || o.die3 || ' ' || o.bonus_gate || 'x' || o.bonus_multiplier || ' ' || o.created_by
                        FROM game.sicbo_result_override AS o WHERE o.game_id = ${GAME} AND o.status = 1`).split(' ');
  const roundId = Number(psql(`SELECT id FROM game.sicbo_round WHERE game_id = ${GAME} AND gn = ${live.round.gn}`));
  step('the order waits for the round taking bets: 6-6-5, Đôi 6 ×88, by this admin',
    order.length === 5 && Number(order[1]) === roundId && order[2] === '665' && order[3] === '10x88' && order[4] === `admin:${process.env.E2E_ADMIN_USER}`, order);
  const pendingShown = await until(() => page.evaluate(() => document.querySelector('.sb-lever.wait')?.textContent ?? null), STEP_MS);
  step('the page shows it waiting', pendingShown && pendingShown.includes(`#${live.round.gn}`), pendingShown);

  // The close lays it, steered, with what was drawn kept; the page shows it.
  const applied = await until(() => (psql(`SELECT status FROM game.sicbo_result_override WHERE id = ${Number(order[0])}`) === '2' ? true : null), WAIT_MS, 1_000);
  if (!step('its round\'s close applies it', applied, null)) return;
  const laid = psql(`SELECT die1 || '-' || die2 || '-' || die3 || ' ' || bonus_gate || 'x' || bonus_multiplier || ' ' || steered::text || ' ' || (drawn_die1 IS NOT NULL)::text
                       FROM game.sicbo_round WHERE id = ${roundId}`);
  step('the round lays 6-6-5 and Đôi 6 ×88, marked steered, what was drawn kept', laid === '6-6-5 10x88 true true', laid);
  const shown = await until(() => page.evaluate(() => ({
    outcome: document.querySelector('.sb-outcome')?.textContent ?? '',
    dice: [...document.querySelectorAll('.sb-outcome img.sb-die')].map((img) => img.getAttribute('src')),
  })).then((d) => (d.outcome.includes('ĐÃ SET') && d.dice.length === 3 ? d : null)), STEP_MS);
  step('the page shows the laid dice once the bets are closed, "ĐÃ SET" and the RNG result', shown
    && JSON.stringify(shown.dice) === JSON.stringify(['/sicbo/dice-6.png', '/sicbo/dice-6.png', '/sicbo/dice-5.png']) && shown.outcome.includes('RNG lúc mở'), shown);
  await page.screenshot({ path: path.join(dir, 'admin-locked.png'), fullPage: true });
  const history = await until(() => page.evaluate((gn) => [...document.querySelectorAll('.sb-history tbody tr')]
    .map((tr) => tr.textContent ?? '').find((text) => text.startsWith(`#${gn}`)) ?? null, live.round.gn), WAIT_MS);
  step('once settled, the history lists the round with "SET" and its RNG result', history && history.includes('SET') && history.includes('RNG'), history);

  // "Nhà lời nhất": a result the house keeps the most on, chosen on the page.
  await page.locator('button', { hasText: 'Nhà lời nhất' }).click();
  const best = await until(() => page.evaluate(() => document.querySelector('.toast.info')?.textContent ?? null), STEP_MS);
  step('"Nhà lời nhất" answers with a result', best && best.startsWith('Nhà lời nhất lúc này'), best);

  // An order set, then cleared from its box.
  await takingBets(page);
  await page.locator('.sb-combos .sb-combo').first().click();
  await page.locator('.sb-actions .btn.primary').click();
  const second = await until(() => psql(`SELECT coalesce((SELECT id FROM game.sicbo_result_override WHERE game_id = ${GAME} AND status = 1), 0)`).replace(/^0$/, '') || null, STEP_MS);
  await until(() => page.locator('.sb-actions .btn', { hasText: 'Huỷ lệnh chờ' }).count(), STEP_MS);
  await page.locator('.sb-actions .btn', { hasText: 'Huỷ lệnh chờ' }).click();
  const cleared = await until(() => (psql(`SELECT status || ' ' || reason FROM game.sicbo_result_override WHERE id = ${Number(second)}`) === '3 Admin huỷ lệnh.' ? true : null), STEP_MS);
  step('an order cleared from its box is cancelled', second && cleared, { second });
  const audit = psql("SELECT string_agg(action, ',' ORDER BY id) FROM audit.event WHERE action LIKE 'sicbo.result.%'");
  step('every set and clear is audited', audit === 'sicbo.result.set,sicbo.result.set,sicbo.result.clear', audit);

  // Sicbo on the auto-lose page.
  await page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  const autoLose = await until(() => page.evaluate(() => (document.body.textContent ?? '').includes('Sicbo')), STEP_MS);
  step('the auto-lose page lists Sicbo', autoLose, null);
  // Back to Sicbo: its group in the menu may still be open (a click on it would fold it).
  if (!(await page.locator('.nav-item', { hasText: 'Sicbo' }).first().isVisible())) await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  await page.locator('.nav-item', { hasText: 'Sicbo' }).first().click();

  // On a phone: no page wider than the screen.
  await page.setViewportSize({ width: 400, height: 860 });
  const back = await until(() => page.evaluate(() => /#\d+/.test(document.querySelector('.bc-gn')?.textContent ?? '')), STEP_MS, 1_000);
  step('back on the page, it reads the board again (the number of the round shown)', back, null);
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
