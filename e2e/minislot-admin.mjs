#!/usr/bin/env node
// Drives one big slot's levers on the admin's Mini Slot page (docs/cong/go88/HOP-DONG-SLOT-LON.md §4.1 and §6.10,
// docs/THIET-KE-ADMIN-SLOT.md) on the local gen B stack (e2e/genb-local.mjs with E2E_PHASES=minislot-admin: the portal's hosts and its
// admin host, nobody playing). Which game is E2E_MINISLOT_GAME, 606 (Tây Du Ký) by default or 605 (Mèo Tài Lộc); everything that differs
// between them is in GAMES below, and the steps are the same:
//   1. the game's switch opened by the worker's game-switch, as the operator opens it; the admin signs in with its password and its TOTP
//      code; "Slot → Chỉnh cầu & cài đặt" opens the page and its tabs name every mini slot, this one among them;
//   2. the game picked: its jackpots are the pools in the books, its palette holds the symbols cut from the client's own art
//      (public/minislot/<folder>/symbol-<code>.png), and the stage says the game is open;
//   3. no X2 on either (neither machine has a gamble): the panel has no X2 box and no X2 numbers — Thần Tài, picked beside it, has all three;
//   4. a grid ordered from a preset: a row waiting in game.slot_force with exactly the symbols the preset lays, for that player, so the
//      page's grid is one the machine takes (606: reels 2 and 4 whole; 605: the thirty cells of the opening grid alone);
//   5. a pop ordered, then cancelled: the waiting row carries no symbols, and the cancel leaves none waiting;
//   6. the jackpot bots turned on and off (game.slot_bots), and the virtual jackpot history — on from its own migration — turned off and on
//      (game.slot_virtual_board);
//   7. "Auto thua" lists the game as a big slot; 5% saved and put back (game.slot_lever);
//   8. the page at 400 px no wider than the screen; no page error, no 5xx.
// The runner reconciles the books once the phase is over: nothing here moves money.
//
// Environment (set by e2e/genb-local.mjs):
//   E2E_ADMIN_URL       the admin host's own https origin
//   E2E_ADMIN_USER      the admin the runner bootstrapped, and E2E_ADMIN_PASSWORD its password
//   E2E_ADMIN_OTPAUTH   the otpauth:// URI the bootstrap printed (its secret makes the codes)
//   E2E_USERNAME        the player the runner made: the one the orders are for
//   E2E_PG, E2E_PSQL    the database, as the cluster's admin role: what the page did, read in the rows
//   E2E_WORKER_DLL, E2E_APP_CONNECTION, E2E_PORTAL  the worker's game-switch, as the portal
//   E2E_ARTIFACTS_DIR   where the screenshots and steps go
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_MINISLOT_GAME   which game to drive: 606 (default) or 605
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const THAN_TAI = 2204;
const WAIT_MS = 60_000;
const STEP_MS = 30_000;

// What tells the two big slots apart on this page. `preset` is the button's own text and `lays` the grid that button lays, which is what
// must turn up in game.slot_force; `virtualBy` is the migration that turned the virtual jackpot history on.
const GAMES = {
  606: {
    id: 606, key: 'tayduky', name: 'Tây Du Ký', folder: 'tayduky', symbols: 15, cells: 15, presets: 7,
    pools: '100:1000000,1000:10000000,10000:100000000', shownStakes: '100,1K,10K', shownPools: '1000000,10000000,100000000',
    panel: '🎁 Lượt miễn phí · vòng thưởng', virtualBy: 'V871',
    preset: '5 K dòng 1 (×150)',
    // Five Kings on the middle row, which is line 1 of this version.
    lays: [6, 7, 8, 6, 7, 9, 9, 9, 9, 9, 6, 7, 8, 6, 7],
  },
  605: {
    id: 605, key: 'meotailoc', name: 'Mèo Tài Lộc', folder: 'meotailoc', symbols: 11, cells: 30, presets: 6,
    pools: '100:500000,500:2500000,1000:5000000,5000:25000000,10000:50000000', shownStakes: '100,500,1K,5K,10K',
    shownPools: '500000,2500000,5000000,25000000,50000000',
    // No bonus round either, so the panel counts the free spins alone.
    panel: '🎁 Lượt miễn phí', virtualBy: 'V862',
    preset: '8 J (×0,5 tổng cược)',
    // Eight Jacks and twenty-two cells that reach eight of nothing: the OPENING grid only, which is all an operator lays here —
    // what falls in after the tier is drawn when the spin comes (MeoTaiLocMachine.Complete).
    lays: [
      10, 10, 10, 10, 10, 10,
      10, 10, 2, 3, 4, 5,
      6, 7, 8, 9, 2, 3,
      4, 5, 6, 7, 8, 9,
      2, 3, 4, 5, 6, 7,
    ],
  },
};
const GAME_WORDS = GAMES[process.env.E2E_MINISLOT_GAME ?? '606'];
if (!GAME_WORDS) throw new Error(`E2E_MINISLOT_GAME ${process.env.E2E_MINISLOT_GAME} is no game of this page.`);
const GAME = GAME_WORDS.id;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const steps = [];
const pageErrors = [];
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} minislot-admin ${GAME}: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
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
// The game's newest order: its status, and the symbols it lays (empty for a pop).
const newestOrder = () => {
  const row = psql(`SELECT id || '|' || status || '|' || coalesce(array_to_string(symbols, ','), '') || '|' || player_id || '|' || created_by
                      FROM game.slot_force WHERE game_id = ${GAME} ORDER BY id DESC LIMIT 1`);
  if (!row) return null;
  const [id, status, symbols, player, by] = row.split('|');
  return { id: Number(id), status: Number(status), symbols, player, by };
};

async function openPage(page) {
  if (!(await page.locator('.nav-item', { hasText: 'Chỉnh cầu & cài đặt' }).first().isVisible().catch(() => false))) {
    await page.locator('.nav-group', { hasText: 'Slot' }).first().click().catch(() => {});
  }
  await page.locator('.nav-item', { hasText: 'Chỉnh cầu & cài đặt' }).first().click();
}

// The page's own state for a game, read out of the drawing.
const pageState = (page) => page.evaluate(() => ({
  title: document.querySelector('.ms-section-title h2')?.textContent ?? '',
  sub: document.querySelector('.ms-section-title small')?.textContent ?? '',
  pools: [...document.querySelectorAll('.ms-pool')].map((p) => ({
    stake: p.querySelector('.ms-pool-stake b')?.textContent ?? '',
    amount: (p.querySelector('.ms-pool-amount')?.textContent ?? '').replaceAll('.', ''),
  })),
  flags: [...document.querySelectorAll('.ms-stage-flags .ms-flag')].map((f) => f.textContent ?? ''),
  palette: [...document.querySelectorAll('.ms-palette img')].map((i) => new URL(i.getAttribute('src'), location.origin).pathname),
  presets: [...document.querySelectorAll('.ms-presets.center button')].map((b) => b.textContent ?? ''),
  cells: document.querySelectorAll('.ms-cell').length,
  panels: [...document.querySelectorAll('.ms-panel.bots .ms-panel-head h2')].map((h) => h.textContent ?? ''),
  kpis: [...document.querySelectorAll('.ms-panel.bots .ms-kpi span')].map((s) => s.textContent ?? ''),
  x2Box: document.querySelectorAll('input[aria-label="Phần trăm lần lật X2 bị ép thua"]').length,
  notes: [...document.querySelectorAll('.ms-panel.bots .ms-note')].map((n) => n.textContent ?? ''),
}));

async function run(page, dir) {
  // 1. The switch, the sign-in, the menu.
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-minislot', '--note', 'minislot-admin']));
  if (!step(`${GAME}'s switch opened by the worker`, Boolean(switched), switched)) return;
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });
  await openPage(page);
  const tabs = await until(() => page.evaluate(() => [...document.querySelectorAll('.ms-scope-tab')].map((t) => ({
    key: [...t.classList].find((c) => c !== 'ms-scope-tab' && c !== 'on') ?? '', name: t.querySelector('b')?.childNodes[0]?.textContent ?? '',
  }))).then((t) => (t.length > 1 ? t : null)), STEP_MS);
  if (!step(`the Mini Slot page opens with a tab for every game, ${GAME_WORDS.name} among them`,
    tabs && tabs.some((t) => t.key === GAME_WORDS.key && t.name === GAME_WORDS.name) && tabs.some((t) => t.key === 'thantai'), tabs)) return;

  // 2. The game: its pools, its symbols, its stage.
  await page.locator(`.ms-scope-tab.${GAME_WORDS.key}`).click();
  // The order panel opens on "Nổ hũ"; the grid editor, its palette and its presets belong to "Đặt ký hiệu".
  await page.locator('.ms-panel.order .ms-modes button', { hasText: 'Đặt ký hiệu' }).click();
  const wantPools = GAME_WORDS.pools.split(',').length;
  const mine = await until(
    () => pageState(page).then((s) => (s.title.includes(GAME_WORDS.name) && s.pools.length === wantPools && s.cells === GAME_WORDS.cells ? s : null)),
    STEP_MS);
  if (!step(`its page opens with its ${wantPools} jackpots and its grid editor`, mine, null)) return;
  const pools = psql(`SELECT string_agg(stake || ':' || seed, ',' ORDER BY stake) FROM game.slot_pool WHERE game_id = ${GAME}`);
  step('the jackpots are the pools in the books', pools === GAME_WORDS.pools
    && mine.pools.map((p) => p.amount).join(',') === GAME_WORDS.shownPools
    && mine.pools.map((p) => p.stake).join(',') === GAME_WORDS.shownStakes, { pools, shown: mine.pools });
  step(`the palette holds the ${GAME_WORDS.symbols} symbols cut from the client's own art`,
    mine.palette.length === GAME_WORDS.symbols && mine.cells === GAME_WORDS.cells
    && mine.palette.every((src, code) => src === `/minislot/${GAME_WORDS.folder}/symbol-${code}.png`), { palette: mine.palette.slice(0, 3), cells: mine.cells });
  step('the stage says the game is open', mine.flags.includes('Game đang mở'), mine.flags);
  step(`its presets are the ${GAME_WORDS.presets} the page offers`,
    mine.presets.length === GAME_WORDS.presets && mine.presets.includes(GAME_WORDS.preset), mine.presets);
  await page.screenshot({ path: path.join(dir, `minislot-admin-${GAME_WORDS.key}.png`), fullPage: true });

  // 3. No X2 on this game; Thần Tài has it.
  step(`no X2 on ${GAME}: no box, no X2 numbers, no X2 word in its notes, and the panel says so`,
    mine.x2Box === 0 && mine.panels.includes(GAME_WORDS.panel) && !mine.panels.some((p) => p.includes('X2'))
    && !mine.kpis.some((k) => k.startsWith('X2')) && !mine.sub.includes('X2') && !mine.notes.some((n) => n.includes('X2 thua %')),
    { panels: mine.panels, x2Box: mine.x2Box, sub: mine.sub, notes: mine.notes });
  await page.locator('.ms-scope-tab.thantai').click();
  const thanTai = await until(() => pageState(page).then((s) => (s.title.includes('Thần Tài') ? s : null)), STEP_MS);
  step('Thần Tài, beside it, has the X2 box, its heading, its numbers and its note',
    thanTai && thanTai.x2Box === 1 && thanTai.panels.includes('🃏 X2 · lượt miễn phí · vòng thưởng')
    && thanTai.kpis.some((k) => k.startsWith('X2')) && thanTai.sub.includes('X2 thua %') && thanTai.notes.some((n) => n.includes('X2 thua %')),
    { panels: thanTai?.panels, x2Box: thanTai?.x2Box, sub: thanTai?.sub });
  await page.locator(`.ms-scope-tab.${GAME_WORDS.key}`).click();
  await page.locator('.ms-panel.order .ms-modes button', { hasText: 'Đặt ký hiệu' }).click();
  await until(() => pageState(page).then((s) => s.title.includes(GAME_WORDS.name) && s.cells === GAME_WORDS.cells), STEP_MS);

  // 4. A grid ordered from the preset.
  const before = newestOrder();
  await page.locator('input[aria-label="Tên đăng nhập"]').fill(process.env.E2E_USERNAME);
  await page.locator('.ms-presets.center button', { hasText: GAME_WORDS.preset }).click();
  await page.locator('.ms-panel.order button.btn.primary', { hasText: 'Đặt lệnh' }).click();
  const laid = await until(() => {
    const row = newestOrder();
    return row && row.id !== (before?.id ?? 0) ? row : null;
  }, WAIT_MS, 500);
  step('the grid of the preset waits in the books, for that player, by this admin',
    laid && laid.status === 1 && laid.symbols === GAME_WORDS.lays.join(',') && laid.player === playerId() && laid.by === `admin:${process.env.E2E_ADMIN_USER}`,
    { laid, want: GAME_WORDS.lays.join(',') });
  const listed = await until(() => page.evaluate(() => document.querySelector('.ms-panel.orders .ms-line .ms-line-id')?.textContent ?? null), STEP_MS);
  step('the page lists it waiting', listed === `#${laid?.id}`, { listed, id: laid?.id });

  // 5. A pop ordered, then cancelled.
  await page.locator('.ms-panel.order .ms-modes button', { hasText: 'Nổ hũ' }).click();
  await page.locator('.ms-panel.order button.btn.primary', { hasText: 'Đặt lệnh' }).click();
  const pop = await until(() => {
    const row = newestOrder();
    return row && row.id !== laid?.id ? row : null;
  }, WAIT_MS, 500);
  step('a pop waits, with no symbols', pop && pop.status === 1 && pop.symbols === '', pop);
  await page.locator('.ms-panel.order button.btn', { hasText: 'Huỷ lệnh chờ' }).click();
  const none = await until(() => {
    const waiting = psql(`SELECT count(*) FROM game.slot_force WHERE game_id = ${GAME} AND status = 1`);
    return waiting === '0' ? waiting : null;
  }, WAIT_MS, 500);
  step('"Huỷ lệnh chờ" leaves none waiting', none === '0', { none, rows: psql(`SELECT string_agg(id || ':' || status, ',' ORDER BY id) FROM game.slot_force WHERE game_id = ${GAME}`) });

  // 6. The bots and the virtual jackpot history.
  const botsSwitch = page.locator('.ms-panel.bots', { hasText: 'Bot quay hũ' }).locator('button.ms-switch');
  const virtualSwitch = page.locator('.ms-panel.bots', { hasText: 'Lịch sử nổ hũ ảo' }).locator('button.ms-switch');
  const bots = () => psql(`SELECT coalesce((SELECT enabled::text FROM game.slot_bots WHERE game_id = ${GAME}), 'none')`);
  const virtual = () => psql(`SELECT coalesce((SELECT enabled::text FROM game.slot_virtual_board WHERE game_id = ${GAME}), 'none')`);
  step('the jackpot bots have no row yet, which is off', bots() === 'none', bots());
  step(`the virtual jackpot history is on from ${GAME_WORDS.virtualBy}`, virtual() === 'true'
    && psql(`SELECT changed_by FROM game.slot_virtual_board WHERE game_id = ${GAME}`) === GAME_WORDS.virtualBy, virtual());
  for (const [want, label] of [['true', 'on'], ['false', 'off']]) {
    await botsSwitch.click();
    const got = await until(() => (bots() === want ? want : null), WAIT_MS, 500);
    step(`the jackpot bots turned ${label}`, got === want, { got, want });
  }
  for (const [want, label] of [['false', 'off'], ['true', 'on']]) {
    await virtualSwitch.click();
    const got = await until(() => (virtual() === want ? want : null), WAIT_MS, 500);
    step(`the virtual jackpot history turned ${label}`, got === want, { got, want });
  }
  step('the switches are this admin\'s, in both books',
    psql(`SELECT changed_by FROM game.slot_bots WHERE game_id = ${GAME}`) === `admin:${process.env.E2E_ADMIN_USER}`
    && psql(`SELECT changed_by FROM game.slot_virtual_board WHERE game_id = ${GAME}`) === `admin:${process.env.E2E_ADMIN_USER}`, null);
  await page.screenshot({ path: path.join(dir, `minislot-admin-${GAME_WORDS.key}-levers.png`), fullPage: true });

  // 7. Auto-lose for this game, from the auto-lose page.
  await page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  const row = page.locator('.tbl tbody tr', { hasText: `#${GAME}` }).first();
  const rowShown = await row.waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  const rowText = rowShown ? await row.textContent() : '';
  if (!step(`the auto-lose page lists ${GAME_WORDS.name} (#${GAME}) as a big slot`,
    rowShown && rowText.includes(GAME_WORDS.name) && rowText.includes('Slot lớn (cả lượt miễn phí)'), rowText)) return;
  for (const percent of [5, 0]) {
    await row.locator('input.input').fill(String(percent));
    await row.locator('button', { hasText: 'Lưu' }).click();
    const want = percent > 0 ? `Đang ép ${percent}%` : 'Tắt (0%)';
    const pill = await until(() => row.locator('.pill').textContent().then((t) => (t === want ? t : null)), STEP_MS);
    const stored = await until(() => {
      const got = psql(`SELECT coalesce((SELECT auto_lose_bp::text FROM game.slot_lever WHERE game_id = ${GAME}), 'none')`);
      return got === String(percent * 100) ? got : null;
    }, WAIT_MS, 500);
    step(`auto-lose ${percent}% saved for ${GAME}`, pill === want && stored === String(percent * 100), { pill, stored });
  }

  // 8. On a phone.
  await openPage(page);
  await page.locator(`.ms-scope-tab.${GAME_WORDS.key}`).click();
  await page.setViewportSize({ width: 400, height: 860 });
  const back = await until(() => pageState(page).then((s) => s.title.includes(GAME_WORDS.name) && s.pools.length === wantPools), STEP_MS, 500);
  step('back on the page, it reads its jackpots again', back, null);
  const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 400 px the page is no wider than the screen', narrow.page <= narrow.screen, narrow);
  await page.screenshot({ path: path.join(dir, `minislot-admin-${GAME_WORDS.key}-phone.png`), fullPage: true });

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
    await fs.writeFile(path.join(dir, `minislot-admin-${GAME_WORDS.key}-steps.json`), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} minislot-admin ${GAME} ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
