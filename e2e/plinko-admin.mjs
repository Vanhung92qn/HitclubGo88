#!/usr/bin/env node
// Drives Plinko's levers on its own admin page (608; docs/cong/go88/HOP-DONG-PLINKO.md §15) on the local gen B stack
// (e2e/genb-local.mjs with E2E_PHASES=plinko-admin: the portal's hosts and its admin host, nobody playing):
//   1. 608's switch opened by the worker, as the operator opens it; the admin signs in with its password and its TOTP code;
//      "Chỉnh cầu → Plinko (Hitclub/Go88)" opens the page;
//   2. the five jackpots on the page are the five game.plinko_pool rows, each at its seed, and the page says the game is open;
//   3. an order of bins: ten balls, two in the 150x bin and eight in the 0.2x pair, for the player the runner made — one row waits in
//      game.plinko_force with those ten distances, no pop, no bet level, written by this admin;
//   4. "Huỷ" on the waiting line leaves none waiting;
//   5. a pop ordered at the 500 level over ten balls: the row waits with pop, that level, and ten middle-bin balls — the page says in
//      words that it fires on that player's next drop of that many balls at that level, not now;
//   6. the game's switch closed and opened again from the page, each through the step-up dialog (it is a dangerous write);
//   7. "Auto thua" lists Plinko (#608); 5% saved and put back (game.plinko_lever);
//   8. the page at 390 px no wider than the screen; no page error, no 5xx.
// The runner reconciles the books once the phase is over: nothing here moves money.
//
// Environment (set by e2e/genb-local.mjs): as minislot-admin.mjs's.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const GAME = 608;
const WAIT_MS = 60_000;
const STEP_MS = 30_000;
const PERIOD_MS = 30_000;
// The order laid by hand: eight balls in the 0.2x pair (distance 1) and two in the 150x pair (distance 6), written out as the page
// writes it — bin by bin, nearest the middle first.
const BINS = { 1: 8, 6: 2 };
const ORDERED = '1,1,1,1,1,1,1,1,6,6';
const POP_STAKE = 500;
const POP_BALLS = 10;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const steps = [];
const pageErrors = [];
let boardBody = '';
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} plinko-admin: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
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

const playerId = () => psql(`SELECT id FROM identity.player WHERE username = '${process.env.E2E_USERNAME}'`);
const waiting = () => psql(`SELECT count(*) FROM game.plinko_force WHERE game_id = ${GAME} AND status = 1`);
const open = () => psql(`SELECT open FROM game.game_switch WHERE game_id = ${GAME}`);
const autoLose = () => psql(`SELECT coalesce((SELECT auto_lose_bp::text FROM game.plinko_lever WHERE game_id = ${GAME}), 'none')`);
// The game's newest order: its status, the bins it lays, whether it pops and the level it names.
const newestOrder = () => {
  const row = psql(`SELECT id || '|' || status || '|' || array_to_string(steps, ',') || '|' || (CASE WHEN pop THEN 't' ELSE 'f' END) || '|' || coalesce(stake::text, '')
                      || '|' || player_id || '|' || created_by FROM game.plinko_force WHERE game_id = ${GAME} ORDER BY id DESC LIMIT 1`);
  if (!row) return null;
  const [id, status, bins, pop, stake, player, by] = row.split('|');
  return { id: Number(id), status: Number(status), bins, pop, stake, player, by };
};

async function openPage(page) {
  // "Chỉnh cầu" is a .nav-item of its own that folds the games' pages open (App.tsx): open it, then press Plinko's.
  const item = page.locator('.nav-item', { hasText: 'Plinko (Hitclub/Go88)' }).first();
  if (!(await item.isVisible().catch(() => false))) {
    await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click().catch(() => {});
  }
  await item.click({ timeout: STEP_MS });
}

// The page's own state, read out of the drawing.
const pageState = (page) => page.evaluate(() => ({
  title: document.querySelector('.page-title')?.textContent ?? '',
  pools: [...document.querySelectorAll('.pk-page .tbl tbody tr')]
    .filter((r) => r.querySelector('.pk-pool'))
    .map((r) => `${r.querySelector('td b')?.textContent ?? ''}=${r.querySelector('.pk-pool')?.textContent ?? ''}`),
  switch: document.querySelector('.pk-switch .pill')?.textContent ?? '',
  bins: document.querySelectorAll('.pk-bin').length,
  orders: [...document.querySelectorAll('.pk-page .tbl tbody tr')].filter((r) => r.querySelector('.pill')).length,
  popWords: document.querySelectorAll('.pk-page .pk-hint').length,
}));

// A dangerous write asks a fresh TOTP code in the shell's own dialog (StepUp.tsx).
async function stepUp(page, uri) {
  const dialog = page.locator('.su-card');
  if (!(await dialog.isVisible().catch(() => false))) return false;
  await dialog.locator('input.otp').fill(totp(uri, Date.now() + PERIOD_MS));
  await dialog.locator('button[type="submit"]').click();
  return true;
}

async function run(page, dir) {
  const uri = process.env.E2E_ADMIN_OTPAUTH;

  // 1. The switch, the sign-in, the page.
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-plinko', '--note', 'plinko-admin']));
  if (!step('608\'s switch opened by the worker', Boolean(switched), switched)) return;
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(uri) });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });
  await openPage(page);

  // 2. The five jackpots and the switch.
  const mine = await until(() => pageState(page).then((s) => (s.title.includes('Plinko') && s.pools.length === 5 ? s : null)), STEP_MS);
  if (!mine) {
    await page.screenshot({ path: path.join(dir, 'plinko-admin-nopage.png'), fullPage: true }).catch(() => {});
    const seen = await page.evaluate(() => ({
      url: location.href,
      html: document.documentElement.outerHTML.length,
      root: document.getElementById('root')?.innerHTML.length ?? -1,
      nav: [...document.querySelectorAll('.nav-item')].map((n) => n.textContent?.trim() ?? '').slice(0, 40),
      text: (document.body.innerText ?? '').slice(0, 400),
    }));
    step('the Plinko page opens with its five jackpots', false, { state: await pageState(page), seen, errors: pageErrors.slice(0, 6), board: boardBody.slice(0, 1200) });
    return;
  }
  if (!step('the Plinko page opens with its five jackpots', mine, null)) return;
  const pools = psql(`SELECT string_agg(stake || ':' || seed, ',' ORDER BY stake) FROM game.plinko_pool WHERE game_id = ${GAME}`);
  step('the five jackpots are the pools in the books, each at its seed',
    pools === '100:500000,500:2500000,1000:5000000,5000:25000000,10000:50000000'
    && mine.pools.join(',') === '100=500.000,500=2.500.000,1.000=5.000.000,5.000=25.000.000,10.000=50.000.000',
    { pools, shown: mine.pools });
  step('the page says the game is open, and offers a bin counter for every distance the board has', mine.switch === 'Đang mở' && mine.bins === 8, mine);
  await page.screenshot({ path: path.join(dir, 'plinko-admin-board.png'), fullPage: true });

  // 3. An order of bins for that player.
  const before = newestOrder();
  const order = page.locator('.card', { hasText: 'Đặt kết quả' }).first();
  await order.locator('input.input[placeholder="tài khoản"]').fill(process.env.E2E_USERNAME);
  for (const [bin, count] of Object.entries(BINS)) {
    await order.locator('.pk-bin').nth(Number(bin)).locator('input.input').fill(String(count));
  }
  await order.locator('button', { hasText: 'Đặt kết quả' }).click();
  const laid = await until(() => {
    const row = newestOrder();
    return row && row.id !== (before?.id ?? 0) ? row : null;
  }, WAIT_MS, 500);
  step('the ten bins wait in the books, for that player, by this admin, with no pop and no bet level',
    laid && laid.status === 1 && laid.bins === ORDERED && laid.pop === 'f' && laid.stake === ''
    && laid.player === playerId() && laid.by === `admin:${process.env.E2E_ADMIN_USER}`,
    { laid, want: ORDERED });

  // 4. Cancelled from the page.
  await page.locator('.card', { hasText: 'Lệnh đang chờ' }).first().locator('button', { hasText: 'Huỷ' }).first().click();
  const none = await until(() => (waiting() === '0' ? '0' : null), WAIT_MS, 500);
  step('"Huỷ" leaves none waiting', none === '0', { waiting: waiting() });

  // 5. A pop ordered at one bet level.
  const pop = page.locator('.card', { hasText: 'Nổ hũ' }).first();
  await pop.locator('input.input[placeholder="tài khoản"]').fill(process.env.E2E_USERNAME);
  await pop.locator('select.input').first().selectOption(String(POP_STAKE));
  await pop.locator('select.input').nth(1).selectOption(String(POP_BALLS));
  await pop.locator('button', { hasText: 'Hẹn nổ hũ' }).click();
  const popped = await until(() => {
    const row = newestOrder();
    return row && row.id !== laid?.id && row.pop === 't' ? row : null;
  }, WAIT_MS, 500);
  step('the pop waits for that level, with every ball in the middle bin',
    popped && popped.status === 1 && popped.stake === String(POP_STAKE) && popped.bins === Array.from({ length: POP_BALLS }, () => 0).join(','),
    popped);
  const words = await pop.textContent();
  step('the page says in words that the pop is not now but on that player\'s next drop of that many balls at that level',
    words.includes('không nổ ngay') && words.includes('lần thả bi kế tiếp') && words.includes('phải thả đúng số bi đã đặt'),
    words?.slice(0, 300));
  await page.screenshot({ path: path.join(dir, 'plinko-admin-orders.png'), fullPage: true });

  // 6. The game's switch, from the page. The first dangerous write of the session asks a fresh TOTP code; the second rides the
  // step-up that one opened (StepUp.Lifetime, five minutes), so only the first is made to show the dialog.
  for (const [label, want, mustAsk] of [['Đóng game', 'f', true], ['Mở game', 't', false]]) {
    await page.locator('.pk-switch button', { hasText: label }).click();
    const asked = await until(() => page.locator('.su-card').isVisible().catch(() => false), mustAsk ? STEP_MS : 2000, 250);
    if (mustAsk) step(`"${label}" asks a fresh TOTP code first (a dangerous write)`, asked === true, { open: open() });
    if (asked) await stepUp(page, uri);
    const got = await until(() => (open() === want ? want : null), WAIT_MS, 500);
    step(`"${label}" went through: the switch is ${want === 't' ? 'open' : 'closed'} in the books`, got === want, { got, want, asked });
  }

  // 7. Auto-lose for 608, from the auto-lose page.
  await page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  const row = page.locator('.tbl tbody tr', { hasText: '#608' }).first();
  const rowShown = await row.waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  const rowText = rowShown ? await row.textContent() : '';
  if (!step('the auto-lose page lists Plinko (#608) with its own note', rowShown && rowText.includes('Plinko') && rowText.includes('ô giữa và 0.2×'), rowText)) return;
  for (const percent of [5, 0]) {
    await row.locator('input.input').fill(String(percent));
    await row.locator('button', { hasText: 'Lưu' }).click();
    const want = percent > 0 ? `Đang ép ${percent}%` : 'Tắt (0%)';
    const pill = await until(() => row.locator('.pill').textContent().then((t) => (t === want ? t : null)), STEP_MS);
    const stored = await until(() => (autoLose() === String(percent * 100) ? autoLose() : null), WAIT_MS, 500);
    step(`auto-lose ${percent}% saved for 608`, pill === want && stored === String(percent * 100), { pill, stored });
  }

  step('the dial is this admin\'s in the books', psql(`SELECT changed_by FROM game.plinko_lever WHERE game_id = ${GAME}`) === `admin:${process.env.E2E_ADMIN_USER}`, null);

  // 8. On a phone.
  await openPage(page);
  await page.setViewportSize({ width: 390, height: 844 });
  const back = await until(() => pageState(page).then((s) => (s.title.includes('Plinko') && s.pools.length === 5 ? s : null)), STEP_MS, 500);
  step('back on the page, it reads its jackpots again', Boolean(back), null);
  const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 390 px the page is no wider than the screen', narrow.page <= narrow.screen, narrow);
  await page.screenshot({ path: path.join(dir, 'plinko-admin-phone.png'), fullPage: true });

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
    const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    page.on('pageerror', (e) => pageErrors.push(`${e.name}: ${e.message} | ${(e.stack ?? '').split('\n').slice(0, 3).join(' <- ')}`.slice(0, 700)));
    page.on('response', (r) => { if (r.url().includes('plinko-board')) void r.text().then((b) => { boardBody = `${r.status()} ${b}`; }).catch(() => {}); });
    page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) pageErrors.push(`console: ${m.text()}`.slice(0, 400)); });
    page.on('response', (r) => { if (r.status() >= 500) httpErrors.push(`${r.status()} ${r.url()}`); });
    await run(page, dir);
  } catch (error) {
    step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = steps.some((s) => !s.ok) || steps.length === 0;
    await fs.writeFile(path.join(dir, 'plinko-admin-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} plinko-admin ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
