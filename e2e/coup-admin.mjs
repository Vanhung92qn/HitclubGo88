#!/usr/bin/env node
// Drives the real admin page of Cờ Úp (docs/THIET-KE-CO-UP.md §11.4, step D5) on the local stack (e2e/coup-local.mjs with E2E_ADMIN=1), with two players on
// the real web client (e2e/coup-flow.mjs's own steps): the first sits alone; the admin signs in with its password and the TOTP code of its otpauth URI, opens
// "Chỉnh cầu → Cờ Úp", picks the waiting table and orders, with the page's own buttons, "Mạnh cho" that player; the second sits and the round opens with the
// strongest of the draws for the first player's side (lever 2, the order applied once); the page draws the round on the client's board, the face-down
// pieces with what they really are; Red moves; the admin voids the round with the page's button — both wallets back to what they were, the escrow empty; the
// round replayed in the page's drawer. 🔴 Neither client saw anything of the arrangement: every board they received shows only moved pieces by their kind.
// The page at 1280 and 390 px, no page error, no 5xx, no CSP violation; every write audited.
//
// Environment (set by e2e/coup-local.mjs): BASE_URL, E2E_PG, E2E_PSQL, E2E_ARTIFACTS_DIR, E2E_ADMIN_URL, E2E_ADMIN_USER, E2E_ADMIN_PASSWORD,
// E2E_ADMIN_OTPAUTH, E2E_CHROME. Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { Recorder, attach, psql, shot, waitFor } from './xihoanggia-flow.mjs';
import { GROUP, SIGNUP_GRANT, STAKE, boardsOf, enterGame, leaks, pageHelpers, phase, until } from './coup-flow.mjs';

const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// Polls a test of the page (not the database: coup-flow's until reads rows) until it gives something.
async function poll(test, timeoutMs, everyMs = 300) {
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

async function sit(side) {
  const since = side.rec.now();
  side.rec.step(`${side.name}: the group ${GROUP} clicked`, await side.page.evaluate((g) => window.__cu.joinRoom(g), GROUP));
  return side.rec.step(`${side.name}: is answered (client-join-table-result)`, await side.rec.next('in', 'client-join-table-result', null, since, JOIN_MS));
}

async function run(a, b, admin, rec) {
  const [idA, idB] = await Promise.all([enterGame(a.page, a.rec, a.player), enterGame(b.page, b.rec, b.player)]);
  if (!idA || !idB) return;
  a.id = idA;
  b.id = idB;
  if (!await sit(a)) return;
  const table = Number(await until(`SELECT coalesce((SELECT table_id FROM game.coup_seat WHERE player_id = ${a.id} AND left_at IS NULL), 0)`, (t) => t !== '0'));

  // ---- The admin signs in and opens "Chỉnh cầu → Cờ Úp".
  const page = admin;
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  await page.locator('.nav-item', { hasText: 'Cờ Úp' }).first().click();
  const card = page.locator('.cu-tablecard', { hasText: a.player.displayName });
  if (!rec.step('"Chỉnh cầu → Cờ Úp" lists the table where the first player waits', await card.first().waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return;
  await card.first().click();
  rec.step('the stage shows its seat', await page.locator('.cu-seat', { hasText: a.player.displayName }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false));

  // ---- "Đặt thế xếp ván kế" → "Mạnh cho" the first player → "Đặt lệnh", with the page's buttons.
  await page.locator('.cu-actions .btn', { hasText: 'Đặt thế xếp ván kế' }).click();
  await page.locator('.cu-order .cu-seg button', { hasText: 'Mạnh cho' }).click();
  await page.locator('.cu-order .cu-pill', { hasText: a.player.displayName }).click();
  await page.screenshot({ path: path.join(rec.dir, 'admin-order.png'), fullPage: true });
  await page.locator('.cu-order .btn.primary', { hasText: 'Đặt lệnh' }).click();
  rec.step('"Đặt lệnh" is taken', await page.locator('.cu-toast.ok').first().waitFor({ timeout: STEP_MS }).then(() => true, () => false));
  const order = psql(`SELECT id || ' ' || kind || ' ' || player_id || ' ' || status || ' ' || created_by FROM game.coup_arrangement_order WHERE player_id = ${a.id}`).split(' ');
  rec.step('the order waits: strong for the first player, by this admin', order[1] === '1' && Number(order[2]) === a.id && order[3] === '1' && order[4] === `admin:${process.env.E2E_ADMIN_USER}`, order);
  rec.step('the page shows it waiting', await page.locator('.cu-pending', { hasText: 'Mạnh cho' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false));

  // ---- The second sits: the round opens with the order applied — the strongest of the draws for the first player's side.
  if (!await sit(b)) return;
  const round = await until(`SELECT coalesce((SELECT id || ':' || gn || ':' || red_player FROM game.coup_round WHERE table_id = ${table} ORDER BY id DESC LIMIT 1), '')`, (r) => r !== '', 60_000);
  if (!rec.step('the round opened', round)) return;
  const [roundId, gn, redId] = round.split(':').map(Number);
  const rigging = psql(`SELECT lever || ' ' || order_id || ' ' || player_id || ' ' || edge FROM game.coup_rigging WHERE round_id = ${roundId}`).split(' ');
  const forRed = redId === a.id;
  rec.step('the round started with the order: lever 2 for the first player, its side the stronger',
    rigging[0] === '2' && rigging[1] === order[0] && Number(rigging[2]) === a.id && (forRed ? Number(rigging[3]) > 0 : Number(rigging[3]) < 0), { rigging, forRed });
  rec.step('the order was applied to that round, once', psql(`SELECT status || ' ' || round_id FROM game.coup_arrangement_order WHERE id = ${order[0]}`) === `2 ${roundId}`);

  // ---- The page draws the round: the client's board and pieces, every face-down piece with what it really is.
  const drawn = await poll(async () => {
    const d = await page.evaluate(async () => {
      const imgs = [...document.querySelectorAll('.cu-stage .cu-board .cu-piece img')];
      await Promise.all(imgs.map((img) => (img.complete ? null : new Promise((resolve) => { img.onload = resolve; img.onerror = resolve; }))));
      return {
        gn: document.querySelector('.cu-stage .cu-gn')?.textContent ?? '',
        pieces: imgs.length,
        broken: imgs.filter((img) => img.naturalWidth === 0).map((img) => img.getAttribute('src')),
        truths: document.querySelectorAll('.cu-stage .cu-truth').length,
        lever: document.querySelector('.cu-stage .cu-lever.strong')?.textContent ?? '',
        board: document.querySelector('.cu-stage .cu-board-img')?.naturalWidth ?? 0,
      };
    });
    return d.gn === `#${gn}` && d.pieces === 32 ? d : null;
  }, STEP_MS);
  rec.step('the stage draws round #gn: 32 pieces of the client\'s, 30 face down each with its real kind, the lever "Mạnh"',
    drawn && drawn.broken.length === 0 && drawn.truths === 30 && drawn.lever === 'Mạnh' && drawn.board > 0, drawn);
  await page.screenshot({ path: path.join(rec.dir, 'admin-1280.png'), fullPage: true });
  await page.setViewportSize({ width: 390, height: 844 });
  await sleep(600);
  const narrow = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, width: window.innerWidth }));
  rec.step('at 390 px nothing runs off the side', narrow.scroll <= narrow.width + 1, narrow);
  await page.screenshot({ path: path.join(rec.dir, 'admin-390.png'), fullPage: true });
  await page.setViewportSize({ width: 1280, height: 900 });

  // ---- Red moves its face-down cannon 19 -> 22 through its board; the page shows it.
  const red = forRed ? a : b;
  for (const side of [a, b]) side.rec.step(`${side.name}: told the playing phase (cs 1)`, await phase(side.rec, 1, 60_000));
  if (!red.rec.step(`${red.name}: its board lets it touch 19`, await waitFor(red.page, (i) => window.__cu.canTouch(i), 19, 60_000))) return;
  const moved = await red.page.evaluate(() => window.__cu.move(19, 22));
  red.rec.step(`${red.name}: 19 -> 22 through the board`, moved === 'moved', moved);
  rec.step('the database played it', await until(`SELECT ply FROM game.coup_round WHERE id = ${roundId}`, '1'));
  rec.step('the page shows the move landed', await page.locator('.cu-stage .cu-piece.moved').first().waitFor({ timeout: STEP_MS }).then(() => true, () => false));
  await page.screenshot({ path: path.join(rec.dir, 'admin-moved.png'), fullPage: true });

  // ---- "Huỷ – hoàn ván", confirmed in the page's dialog: the host that drives the tables voids it; both wallets back, the escrow empty.
  await page.locator('.cu-actions .btn.danger', { hasText: 'Huỷ – hoàn ván' }).click();
  await page.locator('.cu-confirm .btn.danger', { hasText: 'Huỷ – hoàn' }).click();
  rec.step('the void is asked', await page.locator('.cu-toast.ok', { hasText: 'huỷ – hoàn' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false));
  rec.step('the round is voided', await until(`SELECT status FROM game.coup_round WHERE id = ${roundId}`, '4', STEP_MS));
  const wallet = (id) => Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${id}`));
  // The two stay seated: the table's next round may open before this reads, each holding ten stakes in its escrow. A wallet is then whole
  // with that hold added back (one per newer round being played with the player) — no more, no less; read in one statement (one snapshot).
  const whole = (id) => Number(psql(`SELECT (SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${id})
      + ${10 * STAKE} * (SELECT count(*) FROM game.coup_round WHERE id > ${roundId} AND status IN (1, 2) AND ${id} IN (red_player, black_player))`));
  rec.step('both wallets are what they were, the escrow empty', whole(a.id) === SIGNUP_GRANT && whole(b.id) === SIGNUP_GRANT
    && psql(`SELECT balance FROM ledger.account WHERE kind = 71 AND owner_id = ${roundId}`) === '0', { a: wallet(a.id), b: wallet(b.id) });
  rec.step('the void order is done', psql(`SELECT status FROM game.coup_void_order WHERE round_id = ${roundId}`) === '2');
  rec.step('one refund, ten stakes each', psql(`SELECT count(*) || ' ' || coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0) FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id WHERE t.reference_kind = 29 AND t.reference_id = ${roundId} AND t.kind = 22`) === `3 ${20 * STAKE}`);

  // ---- The round in the history, replayed in the drawer.
  const row = page.locator('.cu-table tr.click', { hasText: `#${gn}` });
  if (!rec.step('the round is in the history', await row.first().waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return;
  await row.first().click();
  const replay = await poll(() => page.evaluate(() => ({
    steps: document.querySelectorAll('.cu-drawer .cu-lines.all li').length,
    board: document.querySelectorAll('.cu-drawer .cu-board .cu-piece').length,
    badge: document.querySelector('.cu-drawer .cu-badge')?.textContent ?? '',
  })).then((d) => (d.steps === 1 && d.board === 32 ? d : null)), STEP_MS);
  rec.step('the drawer replays it: one move, the board, "Đã huỷ – hoàn"', replay && replay.badge.includes('huỷ'), replay);
  await page.locator('.cu-drawer .cu-replay .btn', { hasText: '⏮' }).click();
  rec.step('back to the opening: every piece face down but the generals', await poll(() => page.evaluate(() => document.querySelectorAll('.cu-drawer .cu-truth').length).then((n) => (n === 30 ? n : null)), STEP_MS));
  await page.screenshot({ path: path.join(rec.dir, 'admin-replay.png'), fullPage: true });
  await page.keyboard.press('Escape');

  // ---- Audited; and 🔴 nothing of the arrangement reached a client.
  rec.step('both writes audited', psql(`SELECT count(*) FROM audit.event WHERE action IN ('coup.order.set', 'coup.void.ask')`) === '2');
  for (const side of [a, b]) {
    const boards = boardsOf(side.rec);
    const shown = boards.flatMap((board) => leaks(board, [22]));
    side.rec.step(`${side.name}: ${boards.length} boards received, none shows a face-down piece's kind`, boards.length > 0 && shown.length === 0, shown.slice(0, 10));
  }
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'admin-flow') : path.join('e2e-artifacts', `coup-admin-${stamp}`);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  const sides = [];
  const rec = new Recorder(path.join(dir, 'admin'));
  await fs.mkdir(rec.dir, { recursive: true });
  let adminPage = null;
  const csp = [];
  try {
    for (const name of ['a', 'b']) {
      const side = new Recorder(path.join(dir, name));
      await fs.mkdir(side.dir, { recursive: true });
      const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
      await context.addInitScript(pageHelpers);
      const page = await context.newPage();
      attach(page, side);
      sides.push({ name, rec: side, page, player: { username: `cuad${name}${suffix}`, password: 'secret123', displayName: `cd${name}${suffix}` } });
    }

    const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, ignoreHTTPSErrors: true });
    adminPage = await context.newPage();
    await adminPage.exposeFunction('__cspViolation', (v) => csp.push(v));
    await context.addInitScript(() => document.addEventListener('securitypolicyviolation', (e) => window.__cspViolation({ directive: e.violatedDirective, blocked: e.blockedURI })));
    adminPage.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
    adminPage.on('response', (response) => {
      if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: new URL(response.url()).pathname, status: response.status() });
    });

    await run(sides[0], sides[1], adminPage, rec);
    rec.step('admin page: no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
    rec.step('admin page: no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
    rec.step('admin page: no CSP violation', csp.length === 0, csp.slice(0, 8));
    for (const side of sides) {
      side.rec.step(`${side.name}: no 5xx`, side.rec.httpErrors.length === 0, side.rec.httpErrors);
      side.rec.step(`${side.name}: no page error`, side.rec.pageErrors.length === 0, side.rec.pageErrors.slice(0, 8));
    }
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    if (rec.steps.some((s) => !s.ok) && adminPage) await adminPage.screenshot({ path: path.join(rec.dir, 'at-failure.png'), fullPage: true }).catch(() => {});
    for (const side of sides) {
      if (side.rec.steps.some((s) => !s.ok)) await shot(side.page, side.rec, 'at-failure').catch(() => {});
      await side.rec.save().catch(() => {});
    }
    await rec.save().catch(() => {});
    await browser.close();
  }
  const steps = [rec, ...sides.map((s) => s.rec)].flatMap((r) => r.steps);
  const failed = steps.length === 0 || steps.some((s) => !s.ok);
  console.log(`${failed ? 'FAIL' : 'PASS'} ${steps.filter((s) => s.ok).length}/${steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
