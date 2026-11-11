#!/usr/bin/env node
// Acceptance harness for Cờ Úp (game 402, bundle cc30-co-up-7993; docs/THIET-KE-CO-UP.md §13, step B5): the real web client, twice — two players on two browser
// contexts — against a real game host and database started here (e2e/coup-local.mjs). Each signs up, opens the game from the lobby (its own playGame) and plays through
// the client's own components, never by screen coordinates: a group of the game's lobby (RoomItem7993's click), the board (BoardView.onChessClick on the piece, then
// onSuggestClick on the point the board itself suggested — only once the board lets the player touch it: its turn), "Xin thua" (PopupDrawLose7993.sendLose, then the
// leave-table popup's own confirm button).
//   Both sit in the cheapest 5-minute group; the round opens by itself (the client confirms on its own in the confirming phase); Red's face-down cannon goes from
//   19 to 22 and turns over; Black's from 64 to 67; Red resigns; the round is settled.
// Held against the database and the ledger (ten stakes held from each, then the winner paid ten stakes less the rake, the loser's ten taken) and — 🔴 the hidden
// pieces — against every board the pages received: a piece is shown by its kind only on a square a move went to, every other piece but the generals is code 8.
// Contract: docs/HOP-DONG-CO-UP.md.
//
// Environment:
//   BASE_URL            the site (e2e/coup-local.mjs sets it)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/coup-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_SIGNUP_GRANT    what a new player is given (default 10,000,000, as e2e/coup-local.mjs's default)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import fs from 'node:fs/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { Recorder, attach, psql, shot, waitFor } from './xihoanggia-flow.mjs';

const GAME = 402;
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const STAKE = 1_000;
const GROUP = `G${STAKE}_5`;

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// The page's own helpers, on the client's components.
function pageHelpers() {
  window.__cu = {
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
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    // The game's lobby: its groups as RoomItem7993 holds them (setData: tableId is the group's id), on screen.
    rooms() { return this.all('RoomItem7993').filter((r) => r.node && r.node.activeInHierarchy).map((r) => String(r.tableId)); },
    // A group's own click (RoomItem7993.onItemClicked: JOIN_GROUP_WITH_ID).
    joinRoom(groupId) {
      const room = this.all('RoomItem7993').find((r) => String(r.tableId) === String(groupId) && r.node && r.node.activeInHierarchy);
      if (!room) return false;
      room.node.emit('click', room.node);
      return true;
    },
    board() { return this.component('BoardView'); },
    // Whether the board lets this player touch it (its turn: the prevent layer is off) and holds a piece of its own on <index>.
    canTouch(index) {
      const board = this.board();
      if (!board || board.preventContainer.active) return false;
      return board.chessContainer.children.some((n) => n.getIndexPos && n.getIndexPos() === index);
    },
    // A player's move as its fingers make it: the piece (onChessClick), then the point the board suggests for it (onSuggestClick).
    move(from, to) {
      const board = this.board();
      if (!board || board.preventContainer.active) return 'blocked';
      const piece = board.chessContainer.children.find((n) => n.getIndexPos && n.getIndexPos() === from);
      if (!piece) return 'no piece';
      board.onChessClick(piece);
      const points = [...board.suggestBellowContainer.children, ...board.suggestAboveContainer.children];
      const point = points.find((n) => n.getIndexPos && n.getIndexPos() === to);
      if (!point) return `not suggested (${points.map((n) => n.getIndexPos && n.getIndexPos()).join(',')})`;
      board.onSuggestClick(point);
      return 'moved';
    },
    // "Xin thua": the draw/lose popup's lose (it opens the leave-table popup), then that popup's confirm.
    askToLose() {
      const popup = this.all('PopupDrawLose7993')[0];
      if (!popup) return false;
      popup.sendLose();
      return true;
    },
    confirmLose() {
      const popup = this.component('PopupLeaveTable7993');
      if (!popup || !popup.btnConfirm || !popup.btnConfirm.activeInHierarchy) return false;
      popup.btnConfirm.emit('click', popup.btnConfirm);
      return true;
    },
  };
}

/** Every board string ("code:square;…|code:square;…") a page received, anywhere in a frame, in the order they came. */
function boardsOf(rec) {
  const boards = [];
  const look = (value) => {
    if (!value || typeof value !== 'object') return;
    for (const [key, inner] of Object.entries(value)) {
      if (key === 'bi' && typeof inner === 'string' && inner.includes(':')) boards.push(inner);
      else look(inner);
    }
  };
  for (const m of rec.messages) if (m.direction === 'in') look(m.data);
  return boards;
}

/** Squares on a board shown by their kind that no move went to — what must never be: their pieces are face down (8), the generals (7) aside. */
function leaks(board, movedTo) {
  return board.split('|').flatMap((team) => team.split(';').filter(Boolean)).map((piece) => piece.split(':').map(Number))
    .filter(([code, square]) => code !== 8 && code !== 7 && !movedTo.includes(square));
}

async function enterGame(page, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__cu && window.__cu.lobbyState();
    const popups = window.__cu && window.__cu.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return null;

  await page.evaluate(() => {
    const lobby = window.__cu.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__cu.component('RegisterPopup')), null, STEP_MS))) return null;
  await page.evaluate((p) => {
    const r = window.__cu.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => {
    const s = window.__cu.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => [window.__cu.lobbyState(), window.__cu.toast()]))) return null;
  const playerId = Number(psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`));

  await page.evaluate((gid) => window.__cu.lobby().playGame(gid), GAME);
  const joined = await rec.next('in', 'client-join-game-result', null, 0, JOIN_MS);
  if (!rec.step('Cờ Úp opens from the lobby (client-join-game-result)', joined, { sockets: rec.sockets, errors: rec.pageErrors.slice(-5) })) return null;
  if (!rec.step('the 20 groups are on screen (RoomItem7993)', await waitFor(page, (n) => window.__cu.rooms().length >= n, 20, JOIN_MS),
    await page.evaluate(() => window.__cu.rooms()))) return null;
  await shot(page, rec, 'lobby');
  return playerId;
}

/** Polls the database until <query> returns <want> (or a test of what it returns passes). */
async function until(query, want, timeoutMs = STEP_MS) {
  const ends = Date.now() + timeoutMs;
  let last = '';
  while (Date.now() < ends) {
    last = psql(query);
    if (typeof want === 'function' ? want(last) : last === want) return last;
    await sleep(250);
  }
  return null;
}

async function play(a, b) {
  const [idA, idB] = await Promise.all([enterGame(a.page, a.rec, a.player), enterGame(b.page, b.rec, b.player)]);
  if (!idA || !idB) return;
  a.id = idA;
  b.id = idB;

  // ---- Both sit in the cheapest 5-minute group, one after the other.
  for (const side of [a, b]) {
    const since = side.rec.now();
    side.rec.step(`${side.name}: the group ${GROUP} clicked`, await side.page.evaluate((g) => window.__cu.joinRoom(g), GROUP));
    side.rec.step(`${side.name}: asks to sit (client-join-table-by-group-info)`, await side.rec.next('out', 'client-join-table-by-group-info', null, since, STEP_MS));
    side.rec.step(`${side.name}: is answered (client-join-table-result)`, await side.rec.next('in', 'client-join-table-result', null, since, JOIN_MS));
    await sleep(1_500);
  }

  // ---- The round opens by itself: both confirm on their own (confirm-ready), the driver opens it and holds ten stakes of each.
  const round = await until('SELECT coalesce((SELECT id || \':\' || red_player || \':\' || black_player FROM game.coup_round ORDER BY id DESC LIMIT 1), \'\')', (r) => r !== '', 60_000);
  if (!a.rec.step('the round opened', round)) return;
  const [roundId, redId] = round.split(':').map(Number);
  const red = redId === a.id ? a : b;
  const black = red === a ? b : a;
  a.rec.step('both confirmed by themselves (confirm-ready)', a.rec.heard('out', 'confirm-ready').length > 0 && b.rec.heard('out', 'confirm-ready').length > 0);
  a.rec.step('ten stakes of each held in the escrow',
    await until(`SELECT balance FROM ledger.account WHERE kind = 71 AND owner_id = ${roundId}`, String(20 * STAKE)));

  // ---- Red's face-down cannon 19 -> 22; Black's 64 -> 67 — each once its own board lets it.
  const moves = [];
  // The board is set up (and its prevent layer lifted) already in the preparing phase (cs 7, GameDirector7993._setupBoard), under the versus animation that a
  // person's taps meet; the turn is the playing phase's (cs 1, PlayingState7993 passTurn). A move before it is refused (drs) and the client puts the piece back.
  for (const side of [red, black]) {
    side.rec.step(`${side.name}: told the playing phase (cs 1)`, await phase(side.rec, 1, 60_000));
  }
  for (const [side, from, to] of [[red, 19, 22], [black, 64, 67]]) {
    if (!side.rec.step(`${side.name}: its board lets it touch ${from}`, await waitFor(side.page, (i) => window.__cu.canTouch(i), from, 60_000))) return;
    const since = side.rec.now();
    const done = await side.page.evaluate(([f, t]) => window.__cu.move(f, t), [from, to]);
    side.rec.step(`${side.name}: ${from} -> ${to} through the board`, done === 'moved', done);
    side.rec.step(`${side.name}: the move is sent (client-down-chess-request)`, await side.rec.next('out', 'client-down-chess-request', null, since, STEP_MS));
    moves.push(to);
    side.rec.step(`${side.name}: the database played it`, await until(`SELECT ply FROM game.coup_round WHERE id = ${roundId}`, String(moves.length)));
    await sleep(1_500);
  }
  await shot(red.page, red.rec, 'red-after-two-moves');
  await shot(black.page, black.rec, 'black-after-two-moves');

  // ---- Red resigns through "Xin thua".
  const loseSince = red.rec.now();
  red.rec.step('red: "Xin thua" asked', await red.page.evaluate(() => window.__cu.askToLose()));
  red.rec.step('red: confirmed on the leave-table popup', await waitFor(red.page, () => window.__cu.confirmLose(), null, STEP_MS));
  red.rec.step('red: the resignation is sent (client-xin-thua-request)', await red.rec.next('out', 'client-xin-thua-request', null, loseSince, STEP_MS));
  const settled = await until(`SELECT status || ':' || reason || ':' || coalesce(gainer, 0) || ':' || amount || ':' || rake FROM game.coup_round WHERE id = ${roundId}`,
    (r) => r.startsWith('3:'), 60_000);
  if (!red.rec.step('the round is settled (status 3, reason resign)', settled && settled.split(':')[1] === '3', settled)) return;
  const [, , gainer, amount, rake] = settled.split(':').map(Number);
  red.rec.step('black gains ten stakes, less the rake', gainer === 2 && amount === 10 * STAKE && rake === Math.floor(amount * 2 / 100), settled);
  const wallet = (id) => Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${id}`));
  red.rec.step('the wallets moved by exactly that', wallet(red.id) === SIGNUP_GRANT - amount && wallet(black.id) === SIGNUP_GRANT + amount - rake,
    { red: wallet(red.id), black: wallet(black.id) });
  red.rec.step('the escrow is empty', psql(`SELECT balance FROM ledger.account WHERE kind = 71 AND owner_id = ${roundId}`) === '0');
  await sleep(3_000);
  await shot(red.page, red.rec, 'red-result');
  await shot(black.page, black.rec, 'black-result');

  // ---- The result each page was told: wp names the winner first and the receiver's own team last.
  for (const [side, team] of [[red, 1], [black, 2]]) {
    const result = boardsAndResult(side.rec);
    side.rec.step(`${side.name}: told the result (wp ...:${team}, ld XT)`, result.some((r) => String(r.wp).endsWith(`:${team}`) && String(r.wp).startsWith(`${black.id};${red.id}`) && r.ld === 'XT'), result);
  }

  // ---- 🔴 The hidden pieces: on every board either page received, only the squares a move went to show a kind.
  for (const side of [red, black]) {
    const boards = boardsOf(side.rec);
    const shown = boards.flatMap((board) => leaks(board, moves));
    side.rec.step(`${side.name}: ${boards.length} boards received, none shows a face-down piece's kind`, boards.length > 0 && shown.length === 0, shown.slice(0, 10));
  }

  for (const side of [a, b]) {
    side.rec.step(`${side.name}: no 5xx`, side.rec.httpErrors.length === 0, side.rec.httpErrors);
    side.rec.step(`${side.name}: no page error`, side.rec.pageErrors.length === 0, side.rec.pageErrors.slice(0, 8));
  }
}

/** Waits until a page has received a frame whose phase (cs "<phase>:start:end", anywhere in it) is <want>. */
async function phase(rec, want, timeoutMs) {
  const has = (value) => value && typeof value === 'object'
    && (Object.entries(value).some(([key, inner]) => key === 'cs' && typeof inner === 'string' && inner.split(':')[0] === String(want)) || Object.values(value).some(has));
  const ends = Date.now() + timeoutMs;
  while (Date.now() < ends) {
    if (rec.messages.some((m) => m.direction === 'in' && has(m.data))) return true;
    await sleep(100);
  }
  return false;
}

/** The result blocks (an object holding wp) a page received. */
function boardsAndResult(rec) {
  const found = [];
  const look = (value) => {
    if (!value || typeof value !== 'object') return;
    if (typeof value.wp === 'string') found.push({ wp: value.wp, ld: value.ld, rs: value.rs, fam: value.fam });
    for (const inner of Object.values(value)) look(inner);
  };
  for (const m of rec.messages) if (m.direction === 'in') look(m.data);
  return found;
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `coup-${stamp}`);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  const sides = [];
  try {
    for (const name of ['a', 'b']) {
      const rec = new Recorder(path.join(dir, name));
      await fs.mkdir(rec.dir, { recursive: true });
      const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
      await context.addInitScript(pageHelpers);
      const page = await context.newPage();
      attach(page, rec);
      sides.push({ name, rec, page, player: { username: `coup${name}${suffix}`, password: 'secret123', displayName: `cu${name}${suffix}` } });
    }

    await play(sides[0], sides[1]);
  } catch (error) {
    (sides[0]?.rec ?? new Recorder(dir)).step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    for (const side of sides) {
      if (side.rec.steps.some((s) => !s.ok)) await side.page.screenshot({ path: path.join(side.rec.dir, 'at-failure.png') }).catch(() => {});
      await side.rec.save().catch(() => {});
    }
    await browser.close();
  }
  const steps = sides.flatMap((s) => s.rec.steps);
  const failed = steps.length === 0 || steps.some((s) => !s.ok);
  console.log(`${failed ? 'FAIL' : 'PASS'} ${steps.filter((s) => s.ok).length}/${steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

// The helpers e2e/coup-admin.mjs plays its two players with; the flow itself runs only when this file is the program.
export { GROUP, SIGNUP_GRANT, STAKE, boardsOf, enterGame, leaks, pageHelpers, phase, until };

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  await main();
}
