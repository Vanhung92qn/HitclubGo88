#!/usr/bin/env node
// Drives Tài Xỉu MD5's admin page (2100; M4 step 4, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §12) on the local gen B stack
// (e2e/genb-local.mjs with E2E_PHASES=txmd5-admin: the portal's hosts and its admin host, the game running, nobody playing):
//   1. the switch opened by the worker's game-switch, as the operator opens it; the admin signs in with its password and its TOTP code;
//      "Chỉnh cầu → Tài Xỉu MD5" is in the menu (the portal serves 2100) and opens the page;
//   2. the round taking bets: its number, the md5 its players see — the commitment's own — and no dice (those drawn are never shown);
//   3. the fund filled from the page: "Nạp quỹ", the amount and a note, the inline confirmation, then the step-up's fresh TOTP code — nothing
//      written before it —; the answer that takes it lost on the wire: the page cannot tell, keeps the form and its key, and "Xác nhận"
//      again is the same move; one move, audited once, carried out by the worker; the page shows it done and the fund's new balance;
//   4. a result set on the page for the round taking bets, on the side the round did not draw: its close lays it, the md5 kept — it no
//      longer matches the result string shown (the owner, 14/12: "Set kết quả ván hiện tại chấp nhận khi chỉnh md5 không khớp") —; the page
//      lists the round with those dice;
//   5. auto-lose for 2100 saved and put back from the auto-lose page;
//   6. a portal that does not serve 2100 (the portal-games answer made empty in the browser): no menu entry, no auto-lose row;
//   7. the page at 400 px no wider than the screen; no page error, no 5xx.
// The runner reconciles the books once the phase is over.
//
// Environment (set by e2e/genb-local.mjs):
//   E2E_ADMIN_URL       the admin host's own https origin
//   E2E_ADMIN_USER      the admin the runner bootstrapped, and E2E_ADMIN_PASSWORD its password
//   E2E_ADMIN_OTPAUTH   the otpauth:// URI the bootstrap printed (its secret makes the codes)
//   E2E_PG, E2E_PSQL    the database, as the cluster's admin role: what the page did, read in the rows
//   E2E_WORKER_DLL, E2E_APP_CONNECTION, E2E_PORTAL  the worker's game-switch, as the portal
//   E2E_ARTIFACTS_DIR   where the screenshots and steps go
//   E2E_CHROME          the browser (default the machine's Chrome)
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const GAME = 2100;
const WAIT_MS = 120_000;
const STEP_MS = 30_000;
const FILL = 5_000_000;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const steps = [];
const pageErrors = [];
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} txmd5-admin: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
  return Boolean(ok);
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

function worker(args) {
  const dll = process.env.E2E_WORKER_DLL;
  const run = spawnSync('dotnet', [dll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(dll),
    env: { ...process.env, ConnectionStrings__Platform: process.env.E2E_APP_CONNECTION, Platform__Portal: process.env.E2E_PORTAL, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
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

// The round on the table, read in the rows (the harness never polls the admin host: its 60 requests a minute are the page's).
// left: milliseconds of bets left; drawn: the dice the commitment holds; shown: game.round's (none while bets are taken).
function latestRound() {
  const row = psql(`SELECT r.id, r.sid, r.status, floor(extract(epoch FROM r.closes_at - clock_timestamp()) * 1000)::bigint, c.md5,
                           c.die1 || '-' || c.die2 || '-' || c.die3, coalesce(r.die1 || '-' || r.die2 || '-' || r.die3, '')
                      FROM game.round AS r JOIN game.taixiu_md5_round AS c ON c.round_id = r.id
                     WHERE r.game_id = ${GAME} ORDER BY r.id DESC LIMIT 1`);
  if (!row) return null;
  const [id, sid, status, left, md5, drawn, shown] = row.split('|');
  return { id: Number(id), sid: Number(sid), status: Number(status), left: Number(left), md5, drawn, shown };
}
const takingBets = (moreThanMs) => until(() => {
  const r = latestRound();
  return r && r.status === 1 && r.left > moreThanMs ? r : null;
}, WAIT_MS, 500);
const fund = () => Number(psql(`SELECT a.balance FROM game.house_fund AS f JOIN ledger.account AS a ON a.id = f.account_id WHERE f.game_id = ${GAME}`));
const digits = (text) => (text ?? '').replace(/\D/g, '');

async function openPage(page) {
  if (!(await page.locator('.nav-item', { hasText: 'Tài Xỉu MD5' }).first().isVisible())) {
    await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  }
  await page.locator('.nav-item', { hasText: 'Tài Xỉu MD5' }).first().click();
}

async function run(page, dir) {
  // 1. The switch, the sign-in, the menu.
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-txmd5', '--note', 'txmd5-admin']));
  if (!step('the switch opened by the worker', Boolean(switched), switched)) return;
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  const listed = await page.locator('.nav-item', { hasText: 'Tài Xỉu MD5' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  if (!step('"Chỉnh cầu" lists "Tài Xỉu MD5" on a portal that serves it', listed, null)) return;
  await openPage(page);
  const title = await until(() => page.evaluate(() => document.querySelector('.tm .page-title')?.textContent ?? null), STEP_MS);
  if (!step('the page opens', title && title.includes('Tài Xỉu MD5'), title)) return;

  // 2. The round taking bets: its number, its md5, no dice.
  const live = await takingBets(6_000);
  if (!step('a round taking bets', live, null)) return;
  const board = await until(() => page.evaluate(() => ({
    sid: document.querySelector('.xphien')?.textContent ?? '',
    md5: document.querySelector('.tm-md5 .tm-mono')?.textContent ?? '',
    dice: document.querySelectorAll('.xdice .xdie').length,
    words: document.querySelector('.tm .page-sub')?.textContent ?? '',
  })).then((b) => (b.sid === `#${live.sid}` && /^[0-9a-f]{32}$/.test(b.md5) ? b : null)), STEP_MS);
  step('the page shows the round taking bets with the md5 its players see — the commitment\'s — and no dice', board && board.md5 === live.md5 && board.dice === 0
    && live.shown === '', { board, live: { sid: live.sid, md5: live.md5, shown: live.shown } });
  step('the page says a result set leaves the round\'s md5 unmatched (the owner, 14/12)', board?.words.includes('md5 của ván đó sẽ không khớp'), board?.words);
  await page.screenshot({ path: path.join(dir, 'txmd5-admin-round.png'), fullPage: true });

  // 3. The fund filled from the page, through the step-up.
  const before = fund();
  await page.locator('.tm-card button', { hasText: 'Nạp quỹ' }).click();
  await page.locator('#tm-amount').fill(String(FILL));
  await page.locator('#tm-note').fill('e2e: nạp quỹ từ trang');
  await page.locator('.tm-form button[type="submit"]', { hasText: 'Gửi lệnh' }).click();
  const confirm = await until(() => page.evaluate(() => document.querySelector('.tm-confirm')?.textContent ?? null), STEP_MS);
  step('"Gửi lệnh" asks to confirm, the amount grouped', confirm && confirm.includes('5.000.000'), confirm);
  // The first answer that takes the move is lost on its way back (the server wrote it; the page never hears so).
  let lost = 0;
  await page.route('**/house-fund/moves', async (route) => {
    const answer = await route.fetch();
    if (answer.status() === 202 && lost === 0) {
      lost += 1;
      await route.abort('connectionreset');
      return;
    }
    await route.fulfill({ response: answer });
  });
  const key = await page.locator('.tm-key').textContent();
  await page.locator('.tm-confirm button', { hasText: 'Xác nhận' }).click();
  // A fund move is a dangerous write (B6, AdminStepUp.Always): a fresh TOTP code first — the next step's, the login spent this one.
  const stepUp = page.locator('.su-card', { hasText: 'Nhập lại mã TOTP' }).first();
  const asked = await stepUp.waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  if (!step('the move first asks a fresh TOTP code, nothing written yet (step-up)',
    asked && psql(`SELECT count(*) FROM game.house_fund_move WHERE game_id = ${GAME}`) === '0', { asked })) return;
  await stepUp.locator('input.otp').fill(totp(process.env.E2E_ADMIN_OTPAUTH, Date.now() + 30_000));
  await stepUp.locator('button[type="submit"]', { hasText: 'Xác nhận' }).click();
  const unsure = await until(() => page.evaluate(() => document.querySelector('.tm-toast.err')?.textContent ?? null), STEP_MS);
  const written = psql(`SELECT count(*) FROM game.house_fund_move WHERE game_id = ${GAME}`);
  step('the answer lost: the move is written, the page says it cannot tell and keeps the form and its key',
    lost === 1 && written === '1' && unsure?.startsWith('Không nhận được trả lời') && (await page.locator('.tm-key').textContent()) === key
    && await page.locator('.tm-confirm button', { hasText: 'Xác nhận' }).isEnabled(), { lost, written, unsure });
  // Sent again: the same key (the step-up still open), the same move.
  await page.locator('.tm-confirm button', { hasText: 'Xác nhận' }).click();
  const sent = await until(() => page.evaluate(() => document.querySelector('.tm-toast.ok')?.textContent ?? null), STEP_MS);
  await page.unroute('**/house-fund/moves');
  const move = psql(`SELECT id || '|' || amount || '|' || requested_by || '|' || note FROM game.house_fund_move WHERE game_id = ${GAME}`).split(/\r?\n/);
  step('"Xác nhận" again answers with the move written, and it stays one move — asked by this admin, with the amount and the note typed',
    sent === `Đã gửi lệnh #${move[0].split('|')[0]}. Worker thực hiện trong vài giây; kết quả hiện ở bảng lệnh.`
    && move.length === 1 && move[0].split('|').slice(1).join('|') === `${FILL}|admin:${process.env.E2E_ADMIN_USER}|e2e: nạp quỹ từ trang`, { sent, move });
  const moveId = Number(move[0].split('|')[0]);
  const audited = psql(`SELECT count(*) || '|' || coalesce(min(target), '') FROM audit.event WHERE action = 'game.fund.move.request'`);
  step('the move is audited once', audited === `1|game:${GAME}`, audited);
  const done = await until(() => {
    const row = psql(`SELECT status || '|' || coalesce(fund_after::text, '') FROM game.house_fund_move WHERE id = ${moveId}`);
    return row.startsWith('1|') ? row : null;
  }, STEP_MS, 500);
  step('the worker carries it out: done, the fund grown by it', done === `1|${before + FILL}` && fund() === before + FILL, { done, before, now: fund() });
  const shownDone = await until(() => page.evaluate(() => ({
    row: document.querySelector('.tm-table tbody tr')?.textContent ?? '',
    balance: document.querySelector('.tm-kpis b')?.textContent ?? '',
  })).then((d) => (d.row.includes('Xong') ? d : null)), STEP_MS);
  step('the page shows the move done and the fund\'s new balance', shownDone && shownDone.row.includes('+5.000.000')
    && digits(shownDone.balance) === String(before + FILL), shownDone);
  await page.screenshot({ path: path.join(dir, 'txmd5-admin-fund.png'), fullPage: true });

  // 4. A result set for the round taking bets, on the side it did not draw.
  const target = await takingBets(8_000);
  if (!step('a round taking bets for a while yet', target, null)) return;
  const drawnTotal = target.drawn.split('-').map(Number).reduce((a, b) => a + b, 0);
  const set = drawnTotal > 10 ? [1, 2, 3] : [6, 5, 4];
  const inputs = page.locator('.xset-dice input');
  for (let i = 0; i < 3; i += 1) await inputs.nth(i).fill(String(set[i]));
  await page.locator('.xsetactions .btn.primary', { hasText: 'Đặt kết quả' }).click();
  const setToast = await until(() => page.evaluate(() => [...document.querySelectorAll('.tm-toast.ok')].map((t) => t.textContent ?? '').find((t) => t.startsWith('Đã đặt')) ?? null), STEP_MS);
  step('"Đặt kết quả" is taken', setToast && setToast.includes(set.join('-')), setToast);
  const order = psql(`SELECT id || '|' || status || '|' || die1 || '-' || die2 || '-' || die3 || '|' || created_by FROM game.taixiu_result_override WHERE game_id = ${GAME} ORDER BY id DESC LIMIT 1`).split('|');
  step('the order waits, with the dice chosen, by this admin', order[1] === '1' && order[2] === set.join('-') && order[3] === `admin:${process.env.E2E_ADMIN_USER}`, order);
  const pending = await until(() => page.evaluate(() => document.querySelector('.tm-pending')?.textContent ?? null), STEP_MS);
  step('the page shows it waiting', pending && pending.includes(set.join('-')), pending);
  const applied = await until(() => {
    const row = psql(`SELECT status || '|' || coalesce(applied_round_id::text, '') FROM game.taixiu_result_override WHERE id = ${Number(order[0])}`);
    return row.startsWith('2|') ? row : null;
  }, WAIT_MS, 1_000);
  if (!step('its round\'s close applies it', applied === `2|${target.id}`, { applied, round: target.id })) return;
  const laid = psql(`SELECT r.die1 || '-' || r.die2 || '-' || r.die3 || '|' || c.die1 || '-' || c.die2 || '-' || c.die3 || '|' || c.md5
                            || '|' || (c.md5 = md5('#' || c.sid || '{' || c.die1 || '-' || c.die2 || '-' || c.die3 || '}' || c.key))::text
                            || '|' || (c.md5 = md5('#' || c.sid || '{' || r.die1 || '-' || r.die2 || '-' || r.die3 || '}' || c.key))::text
                       FROM game.round AS r JOIN game.taixiu_md5_round AS c ON c.round_id = r.id WHERE r.id = ${target.id}`);
  step('the round shows the dice set; its md5 is the one shown before the bets, the drawn dice\'s, and does not match the result shown',
    laid === `${set.join('-')}|${target.drawn}|${target.md5}|true|false`, laid);
  const history = await until(() => page.evaluate((sid) => document.querySelector(`.soistrip .soi[title^="#${sid}:"]`)?.getAttribute('title') ?? null, target.sid), WAIT_MS, 1_000);
  step('the page lists the round with the dice set', history === `#${target.sid}: ${set.join('-')} = ${set[0] + set[1] + set[2]}`, history);
  await page.screenshot({ path: path.join(dir, 'txmd5-admin-set.png'), fullPage: true });

  // 5. Auto-lose for 2100, from the auto-lose page.
  await page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  const row = page.locator('.tbl tbody tr', { hasText: '#2100' }).first();
  const rowShown = await row.waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  if (!step('the auto-lose page lists Tài Xỉu MD5 (#2100)', rowShown && (await row.textContent()).includes('Tài Xỉu MD5'), null)) return;
  for (const percent of [30, 0]) {
    await row.locator('input.input').fill(String(percent));
    await row.locator('button', { hasText: 'Lưu' }).click();
    const want = percent > 0 ? `Đang ép ${percent}%` : 'Tắt (0%)';
    const pill = await until(() => row.locator('.pill').textContent().then((t) => (t === want ? t : null)), STEP_MS);
    const stored = psql(`SELECT auto_lose_percent FROM game.result_control WHERE game_id = ${GAME}`);
    step(`auto-lose ${percent}% saved for 2100`, pill === want && stored === String(percent), { pill, stored });
  }

  // 6. A portal that does not serve 2100: its page and its auto-lose row are not there.
  await page.route('**/api/admin/portal-games', (route) => route.fulfill({ status: 200, contentType: 'application/json', body: '{"games":[]}' }));
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  await page.locator('.nav-item', { hasText: 'Sicbo' }).first().waitFor({ timeout: STEP_MS });
  const hidden = await page.locator('.nav-item', { hasText: 'Tài Xỉu MD5' }).count();
  await page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  await page.locator('.tbl tbody tr', { hasText: '#100' }).first().waitFor({ timeout: STEP_MS });
  const noRow = await page.locator('.tbl tbody tr', { hasText: '#2100' }).count();
  step('a portal that does not serve 2100 has no menu entry and no auto-lose row for it', hidden === 0 && noRow === 0, { hidden, noRow });
  await page.unroute('**/api/admin/portal-games');
  await page.reload({ waitUntil: 'load' });
  await openPage(page);

  // 7. On a phone.
  await page.setViewportSize({ width: 400, height: 860 });
  const back = await until(() => page.evaluate(() => /^#\d+$/.test(document.querySelector('.xphien')?.textContent ?? '')), STEP_MS, 1_000);
  step('back on the page, it reads the round again', back, null);
  const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 400 px the page is no wider than the screen', narrow.page <= narrow.screen, narrow);
  await page.screenshot({ path: path.join(dir, 'txmd5-admin-phone.png'), fullPage: true });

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
    await fs.writeFile(path.join(dir, 'txmd5-admin-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} txmd5-admin ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
