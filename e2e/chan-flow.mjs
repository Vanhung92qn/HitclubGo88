#!/usr/bin/env node
// Acceptance harness for Chắn (game 408, bundle cc30-chan-7992; docs/THIET-KE-CHAN.md §12, step 9): the real web client, two browsers on this machine,
// against a real game host and database started here (e2e/chan-local.mjs). Two players sign up, open the game from the lobby (its own playGame), sit at
// one group's table for two (the game state's own joinGroupWithID: what a room tile's click calls), the second gets ready, the owner starts, the owner
// draws the dealer (DealCard7992's own COMMAND_BOC_CAI: the stock on group 1, then group 2 turned over), and both play the round to its end through the
// client's own commands (Director7992's COMMAND_* events, what the buttons of CommandPlayingHolder7992 fire): draw, pass, discard, return, skip a claim,
// declare a win, call. Through it all the client must never panic — no glt after the table is joined: every frame came on the client's phase path, every
// answer followed by ptu — and the page must throw nothing. The round is paid as the database says, and each seat was told its money (wam).
// With the admin host (e2e/chan-local.mjs under E2E_ADMIN=1; docs/THIET-KE-CHAN.md §15, step 11.4): before the round, the admin signs in on the real
// admin page, opens "Chỉnh cầu → Chắn" and orders a Thiên Ù for the second player; the flip deals it, the client offers that player the win as dealt,
// it declares and calls Thiên Ù, and is paid; the database holds the steer, the order applied; the page says the order was met.
// Contract: docs/HOP-DONG-CHAN.md.
//
// Environment:
//   BASE_URL            the site (e2e/chan-local.mjs sets it)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/chan-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_ADMIN_URL, E2E_ADMIN_USER, E2E_ADMIN_PASSWORD, E2E_ADMIN_OTPAUTH   the admin host and the admin the runner bootstrapped (optional)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { Recorder, psql, attach, waitFor, shot, sleep } from './xihoanggia-flow.mjs';

const CHAN = 408;
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const ROUND_MS = 600_000;

const phaseOf = (data) => Number(String(data?.cs ?? '').split(':')[0]);
const actionsOf = (data) => String(data?.ac ?? '').split(',').filter(Boolean).map(Number);

// The page's own helpers, on the client's components. Two players play from two pages of one headless browser: each page is kept
// "visible", as a player's one open tab is — the client renders nothing while it believes it is hidden (GameDirector7992.renderPlayerState:
// gameDataStore.getHideApp()).
function pageHelpers() {
  Object.defineProperty(document, 'hidden', { configurable: true, get: () => false });
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });
  window.__chan = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    all(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls) : [];
    },
    component(name) { return this.all(name).find((c) => c.node && c.node.activeInHierarchy) || null; },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    lobbyState() {
      const lobby = this.lobby();
      return { ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null };
    },
    director() { return this.all('Director7992')[0] || null; },
    // What a room tile's click calls (RoomItem7992: JOIN_GROUP -> GameState7992.joinGroupWithID).
    joinGroup(groupId) {
      const director = this.director();
      if (!director || !director.gameStateManager) return false;
      director.gameStateManager.joinGroupWithID(String(groupId));
      return true;
    },
    // A command of the game, as its buttons fire it (Director7992.ts:98-175 listens).
    fire(name, data) {
      const director = this.director();
      if (!director) return false;
      director.fireEvent(director.gameConfig.EVENT_CODE[name], data);
      return true;
    },
    hidden() { const d = this.director(); return Boolean(d && d.gameDataStore && d.gameDataStore.getHideApp && d.gameDataStore.getHideApp()); },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
  };
}

/** The table frames a page heard: Chắn's private frames that carry a state (cs). */
function frames(rec, since = 0) {
  return rec.messages.filter((m) => m.direction === 'in' && m.atMs >= since && m.data && typeof m.data === 'object' && !Array.isArray(m.data) && m.data.cs !== undefined && m.data.pi !== undefined);
}

async function next(rec, test, since, timeoutMs = STEP_MS) {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    const found = frames(rec, since).find((m) => test(m));
    if (found) return found;
    await sleep(50);
  }
  return null;
}

/** Signs up from the lobby and opens Chắn: the player's id and the lobby's room, or null. */
async function enterGame(page, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step(`${player.label}: the lobby is ready, logged out`, await waitFor(page, () => {
    const s = window.__chan && window.__chan.lobbyState();
    const popups = window.__chan && window.__chan.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return null;

  await page.evaluate(() => {
    const lobby = window.__chan.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step(`${player.label}: the register popup opens`, await waitFor(page, () => Boolean(window.__chan.component('RegisterPopup')), null, STEP_MS))) return null;
  await page.evaluate((p) => {
    const r = window.__chan.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step(`${player.label}: signed up, logged in`, await waitFor(page, (name) => {
    const s = window.__chan.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => [window.__chan.lobbyState(), window.__chan.toast()]))) return null;
  const playerId = psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`);

  await page.evaluate((gid) => window.__chan.lobby().playGame(gid), CHAN);
  const joined = await rec.next('in', 'client-join-game-result', null, 0, JOIN_MS);
  if (!rec.step(`${player.label}: Chắn opens from the lobby (client-join-game-result)`, joined, { sockets: rec.sockets, errors: rec.pageErrors.slice(-5) })) return null;
  const room = joined.data?.['7992'] ?? {};
  rec.step(`${player.label}: the lobby lists 6 hall entries and 90 groups`, String(room.rln ?? '').split(',').length === 6 && String(room.grn ?? '').split(',').length === 90, room);
  if (!rec.step(`${player.label}: the game's director is on the scene`, await waitFor(page, () => Boolean(window.__chan.director()), null, JOIN_MS))) return null;
  await sleep(2_000);
  return { playerId, room };
}

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise) — e2e/pokeraof-steer.mjs's.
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

/** The admin signs in and opens "Chỉnh cầu → Chắn"; true when its levers show. */
async function signIn(admin, rec) {
  await admin.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const status = await admin.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('admin: signs in with its password and its TOTP code', status === 200, status)) return false;
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  await admin.locator('.nav-item', { hasText: 'Chắn' }).first().click();
  const drawn = await waitFor(admin, () => (document.querySelector('.page-title')?.textContent ?? '').includes('Chắn')
    && document.querySelectorAll('[aria-label="Loại lệnh"] .chip').length === 3, null, STEP_MS);
  return rec.step('admin: "Chỉnh cầu → Chắn" shows its levers', drawn, await admin.evaluate(() => document.querySelector('.page-title')?.textContent));
}

/** One move for a seat from the actions its last frame allows; null when it has nothing to do. */
function choose(data, playerId, calls = [1]) {
  const ac = actionsOf(data);
  const hand = String(data.hc ?? '').split('|')[0].split(';').filter(Boolean).map(Number);
  if (ac.includes(11)) return ['COMMAND_BOC_CAI', { nocIndex: 1 }];
  if (ac.includes(4)) return ['COMMAND_BAO_U'];
  if (ac.includes(14)) return ['COMMAND_CHIU_U'];
  if (ac.includes(13)) return ['COMMAND_SKIP_CHIU'];
  if (ac.includes(16)) return ['COMMAND_SKIP_U'];
  if (ac.includes(15)) return ['COMMAND_SKIP_CHIU_U'];
  if (ac.includes(6)) return ['COMMAND_DRAW_CARD'];
  if (ac.includes(3)) return ['COMMAND_SKIP_TURN'];
  if (ac.includes(1) && hand.length > 0) return ['COMMAND_PLAY_CARD', { cardId: hand[hand.length - 1] }];
  if (ac.includes(7) && hand.length > 0) return ['COMMAND_TRA_CUA', { cardId: hand[hand.length - 1] }];
  if (phaseOf(data) === 9 && String(data.ap ?? '').split(':')[0] === String(playerId)) return ['COMMAND_XUONG', { id: calls }];
  return null;
}

async function run(browser, recs, players) {
  const pages = [];
  for (let i = 0; i < 2; i++) {
    const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
    await context.addInitScript(pageHelpers);
    const page = await context.newPage();
    attach(page, recs[i]);
    // The stack too: the client's own bundles name the function that threw.
    const rec = recs[i];
    page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `stack: ${String(e.stack ?? '').slice(0, 2_500)}` }));
    pages.push(page);
  }

  const entered = [];
  for (let i = 0; i < 2; i++) {
    const at = await enterGame(pages[i], recs[i], players[i]);
    if (!at) return;
    entered.push(at);
  }
  await shot(pages[0], recs[0], 'lobby');

  // A group of Nhà tranh with đền làng, Tự do, a table for two at 1,000 (grn: group:rule:seats:stake/1000:…:đền làng).
  const group = String(entered[0].room.grn).split(',').map((g) => g.split(':'))
    .find((g) => g[1] === '1' && g[6] === '2' && g[3] === '1' && g[10] === '1');
  if (!recs[0].step('a group for two at 1,000 is listed', group, entered[0].room.grn)) return;
  const joinedAt = [];
  for (let i = 0; i < 2; i++) {
    const since = recs[i].now();
    recs[i].step(`${players[i].label}: joins group ${group[0]}`, await pages[i].evaluate((g) => window.__chan.joinGroup(g), group[0]));
    const jtr = await recs[i].next('in', 'jtr', null, since, JOIN_MS);
    if (!recs[i].step(`${players[i].label}: jtr — at the table`, jtr && jtr.data?.groupId, jtr?.data)) return;
    joinedAt.push(recs[i].now());
    await sleep(1_500);
  }
  await shot(pages[1], recs[1], 'table-waiting');
  for (let i = 0; i < 2; i++) recs[i].step(`${players[i].label}: the client renders (not hidden)`, !await pages[i].evaluate(() => window.__chan.hidden()));

  // The admin orders a Thiên Ù for the other on the real page (the other is seated: the page lists it), before the round starts.
  const steer = Boolean(process.env.E2E_ADMIN_URL);
  let admin = null;
  if (steer) {
    const context = await browser.newContext({ viewport: { width: 1400, height: 900 }, ignoreHTTPSErrors: true });
    admin = await context.newPage();
    if (!await signIn(admin, recs[0])) return;
    const listed = await waitFor(admin, (id) => [...document.querySelectorAll('select[aria-label="Người chơi"] option')].some((o) => o.value === String(id)),
      entered[1].playerId, STEP_MS);
    if (!recs[0].step('admin: the page lists the seated other', listed)) return;
    await admin.locator('select[aria-label="Người chơi"]').selectOption(String(entered[1].playerId));
    await admin.locator('[aria-label="Loại lệnh"] .chip', { hasText: 'Thiên Ù' }).click();
    await admin.locator('.pk-form', { hasText: 'Lệnh một người' }).locator('.btn.primary').click();
    recs[0].step('admin: "Thiên Ù" ordered for the other', await waitFor(admin, () => [...document.querySelectorAll('.toast.ok')].some((t) => t.textContent.includes('ván kế tiếp')), null, STEP_MS),
      await admin.evaluate(() => [...document.querySelectorAll('.toast')].map((t) => t.textContent)));
    recs[0].step('the order waits in the database', psql(`SELECT count(*) FROM game.chan_hand_order WHERE player_id = ${entered[1].playerId} AND kind = 1 AND status = 1`) === '1');
    await shot(admin, recs[0], 'admin-ordered');
  }

  // The other gets ready; the owner may start (ac 10), and does: the client's path 0 → 1 → 2 → 3 → 4.
  recs[1].step('the other: ready', await pages[1].evaluate(() => window.__chan.fire('COMMAND_PLAYER_READY')));
  const startable = await next(recs[0], (m) => actionsOf(m.data).includes(10), joinedAt[0], STEP_MS);
  if (!recs[0].step('the owner may start (ac 10)', startable)) return;
  recs[0].step('the owner: start', await pages[0].evaluate(() => window.__chan.fire('COMMAND_HOST_START')));
  const drawing = await next(recs[0], (m) => phaseOf(m.data) === 4 && actionsOf(m.data).includes(11), joinedAt[0], STEP_MS);
  if (!recs[0].step('phase 4: the owner draws the dealer (ac 11)', drawing)) return;
  await sleep(1_500);
  await shot(pages[0], recs[0], 'dealer-draw');
  const roundStart = recs.map((r) => r.now());

  // Both play until the results show. Each acts once on each frame that lets it act, the client's own commands only.
  const acted = [new Set(), new Set()];
  let flipped = false;
  const until = Date.now() + ROUND_MS;
  const shots = new Set();
  while (Date.now() < until) {
    let done = 0;
    for (let i = 0; i < 2; i++) {
      const heard = frames(recs[i], roundStart[i]);
      const last = heard.at(-1);
      if (!last) continue;
      const phase = phaseOf(last.data);
      for (const [p, name] of [[5, 'deal'], [6, 'playing'], [9, 'call'], [12, 'finish']]) {
        if (phase === p && !shots.has(`${i}:${name}`) && (i === 0 || p !== 6)) {
          shots.add(`${i}:${name}`);
          await sleep(800);
          await shot(pages[i], recs[i], `${name}-${players[i].label}`);
        }
      }

      if (phase >= 11 || phase === 0) {
        done++;
        continue;
      }

      const key = `${heard.length}:${last.data.ac}`;
      if (acted[i].has(key)) continue;
      let move = choose(last.data, entered[i].playerId, steer && i === 1 ? [4] : [1]);
      if (move && move[0] === 'COMMAND_BOC_CAI' && flipped) continue;
      if (move && move[0] === 'COMMAND_BOC_CAI' && last.data.ni !== undefined) {
        move = ['COMMAND_BOC_CAI', { index: 2, nocIndex: 1 }];
        flipped = true;
      }
      if (!move) continue;
      acted[i].add(key);
      await sleep(400);
      await pages[i].evaluate(([name, data]) => window.__chan.fire(name, data), move);
    }

    if (done === 2) break;
    await sleep(250);
  }

  const results = await Promise.all(recs.map((r, i) => next(r, (m) => phaseOf(m.data) >= 11 && m.data.wam !== undefined, roundStart[i], 60_000)));
  for (let i = 0; i < 2; i++) recs[i].step(`${players[i].label}: the results show its money (wam)`, results[i], frames(recs[i]).slice(-3).map((m) => m.data.cs));
  if (!results.every(Boolean)) return;

  // The round in the database: settled, each seat's net what its frame said, each wallet moved by exactly it.
  let settled = '';
  for (let i = 0; i < 40 && settled !== '2'; i++) {
    settled = psql('SELECT status FROM game.chan_round ORDER BY id DESC LIMIT 1');
    await sleep(250);
  }
  recs[0].step('the round is settled in the database', settled === '2');
  for (let i = 0; i < 2; i++) {
    const net = Number(psql(`SELECT s.net FROM game.chan_round_seat AS s JOIN game.chan_round AS r ON r.id = s.round_id WHERE s.player_id = ${entered[i].playerId} ORDER BY r.id DESC LIMIT 1`));
    const balance = Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${entered[i].playerId}`));
    recs[i].step(`${players[i].label}: told ${results[i].data.wam}, the database's net ${net}, the wallet ${balance}`,
      Number(results[i].data.wam) === net && balance === Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000) + net);
  }

  // The client never panicked (no glt after the table), the page threw nothing, no request was refused but a round's own refusal.
  for (let i = 0; i < 2; i++) {
    const panics = recs[i].messages.filter((m) => m.direction === 'out' && m.ev === 'glt' && m.atMs >= joinedAt[i]);
    recs[i].step(`${players[i].label}: never panicked (no glt at the table)`, panics.length === 0, panics.map((m) => m.atMs));
    recs[i].step(`${players[i].label}: no page error`, recs[i].pageErrors.length === 0, recs[i].pageErrors.slice(0, 8));
    const errors = recs[i].heard('in', 'ep').map((m) => m.data);
    recs[i].step(`${players[i].label}: no request refused (ep)`, errors.length === 0, errors);
    recs[i].step(`${players[i].label}: no 5xx`, recs[i].httpErrors.length === 0, recs[i].httpErrors);
  }

  if (steer) {
    // The flip dealt the other a heaven win: the steer is written, the order applied, the other won and was paid; the page says it was met.
    const round = psql('SELECT id FROM game.chan_round ORDER BY id DESC LIMIT 1');
    recs[0].step('the round was steered: a Thiên Ù for the other', psql(`SELECT count(*) FROM game.chan_steer WHERE round_id = ${round} AND lever = 2 AND target_player = ${entered[1].playerId}`) === '1');
    recs[0].step('the order is applied to that round', psql(`SELECT round_id FROM game.chan_hand_order WHERE player_id = ${entered[1].playerId} AND kind = 1 AND status = 2`) === round);
    recs[1].step('the other won (its money up)', Number(results[1].data.wam) > 0, results[1].data.wam);
    const met = await waitFor(admin, () => [...document.querySelectorAll('tr')].some((r) => r.textContent.includes('Thiên Ù') && r.textContent.includes('Đạt')), null, STEP_MS);
    recs[0].step('admin: the page says the order was met (Đạt) and the round was steered', met);
    await admin.locator('tr', { hasText: 'Thiên Ù' }).locator('button', { hasText: 'Xem' }).first().click().catch(() => {});
    await sleep(1_500);
    await shot(admin, recs[0], 'admin-after');
  }

  recs[0].step('the books: no ended round\'s escrow holds money', psql('SELECT count(*) FROM game.chan_round AS r JOIN ledger.account AS a ON a.kind = 70 AND a.owner_id = r.id WHERE r.status IN (2, 3) AND a.balance <> 0') === '0');
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `chan-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const recs = [new Recorder(path.join(dir, 'owner')), new Recorder(path.join(dir, 'other'))];
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const players = [
    { label: 'owner', username: `chana${suffix}`, password: 'secret123', displayName: `cna${suffix}` },
    { label: 'other', username: `chanb${suffix}`, password: 'secret123', displayName: `cnb${suffix}` },
  ];
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  try {
    await run(browser, recs, players);
  } catch (error) {
    recs[0].step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = recs.some((r) => r.steps.some((s) => !s.ok)) || recs[0].steps.length === 0;
    for (const [i, context] of browser.contexts().entries()) {
      if (failed) await context.pages()[0]?.screenshot({ path: path.join(recs[i]?.dir ?? dir, 'at-failure.png') }).catch(() => {});
    }
    await Promise.all(recs.map((r) => r.save().catch(() => {})));
    await browser.close();
  }
  const steps = recs.flatMap((r) => r.steps);
  console.log(`${failed ? 'FAIL' : 'PASS'} ${steps.filter((s) => s.ok).length}/${steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
