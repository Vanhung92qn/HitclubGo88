#!/usr/bin/env node
// Acceptance harness for Poker AOF (game 426, bundle cc30-poker-aof-7985; docs/THIET-KE-POKER-AOF.md §12, step F): the real web client, two players on one machine
// (two browser contexts), against a real game host and database started here (e2e/pokeraof-local.mjs). Each signs up, opens the game from the lobby (its own playGame)
// and plays through the client's own components, never by screen coordinates: a table group (TableGroupItem7985's click), "All-in" and "Fold"
// (ButtonActionController7985), "Quay lại" (ButtonManager7985.btnComeback), the cash-out popup (ButtonManager7985.btnCashOut -> PopupCashOut7985's own
// listener), the history popup (ButtonManager7985.btnHistory), leaving (the director's LEAVE_TABLE).
//   1. Both sit at the same two-seat table of level 1 (250/500, 4,000 to sit) — the first waits alone (phase 0) until the second comes.
//   2. A hand all in from both: the showdown turns the rival's cards (never before), the board of five, the hand settled as its rows say.
//   3. A hand the first to act folds: the blinds go to the other, no rake (Q6).
//   4. A hand where a socket drops under its client at the deal: the client comes back by itself (glt -> msp) and plays the hand.
//   5. A hand where the first to act does nothing: the table folds it when its time runs out, sits it out; "Quay lại" brings it back and the next hand is dealt.
//   6. A hand all in from both again; then one more where the first to act times out — the quiet table lets the one with the more chips cash out through the
//      popup, the history popup read its hands, and both leave: each stack back to its wallet.
// The money is held against the database (game.poker_hand, game.poker_hand_seat) and the ledger: each stack is what its hand's rows say after each hand; at the end the
// two wallets and the house's rake hold together what the two players were given. The wire is heard where the page sends and receives it (sicbo-frames.mjs: the
// same cc30). Contract: docs/HOP-DONG-POKER-AOF.md.
//
// Environment:
//   BASE_URL            the site (e2e/pokeraof-local.mjs sets it)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/pokeraof-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_SIGNUP_GRANT    what a new player is given (default 10,000,000, as e2e/pokeraof-local.mjs's default)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { fileURLToPath } from 'node:url';
import { Recorder, attach, psql, shot, waitFor } from './xihoanggia-flow.mjs';

const AOF = 426;
// Two seats, level 1 (PokerAofWire.GroupId: capacity then level): 250/500, 4,000 to sit (V310).
const GROUP = '21';
const MIN_AMOUNT = 4_000;
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const HAND_MS = 90_000;
// A turn's time (AofClock.Turn) and what the driver may take beyond it.
const TURN_MS = 15_000;
const STACK_KIND = 69;
const RAKE_KIND = 30;

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const phaseOf = (data) => Number(String(data?.cs ?? '').split(':')[0]);
// A hand's number as the frames carry it ("#12").
const gnOf = (data) => Number(String(data?.gn ?? '').replace('#', ''));

// The page's own helpers, on the client's components (class names as their @ccclass registers them).
function pageHelpers() {
  const RealWebSocket = window.WebSocket;
  const sockets = [];
  function Tracked(url, protocols) {
    const socket = protocols === undefined ? new RealWebSocket(url) : new RealWebSocket(url, protocols);
    sockets.push(socket);
    return socket;
  }
  Tracked.prototype = RealWebSocket.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) Tracked[name] = RealWebSocket[name];
  window.WebSocket = Tracked;
  window.__aof = {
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
    dropSocket() {
      const open = sockets.filter((s) => s.readyState === RealWebSocket.OPEN && new URL(s.url, location.href).pathname === '/socket.io/');
      open.forEach((s) => s.close());
      return open.length;
    },
    // The game's lobby: its groups as TableGroupItem7985 holds them (setupRoom: groupId).
    groups() { return this.all('TableGroupItem7985').filter((g) => g._groupIdItem !== undefined).map((g) => ({ id: String(g._groupIdItem), shown: g.node.activeInHierarchy })); },
    // A group's own click (TableGroupItem7985.onLoad: JOIN_TABLE with its tableGroupId).
    joinGroup(id) {
      const items = this.all('TableGroupItem7985').filter((g) => String(g._groupIdItem) === String(id));
      const item = items.find((g) => g.node.activeInHierarchy) || items[0];
      if (!item) return false;
      item.nodeClick.emit('click', item.nodeClick);
      return true;
    },
    actions() { return this.all('ButtonActionController7985').find((b) => b.node && b.node.activeInHierarchy && b.btnAllIn && b.btnAllIn.activeInHierarchy) || null; },
    canAct() { return Boolean(this.actions()); },
    allIn() { const b = this.actions(); if (!b) return false; b.onBtnAllInClicked(); return true; },
    fold() { const b = this.actions(); if (!b || !b.btnFold.activeInHierarchy) return false; b.onBtnFoldClicked(); return true; },
    buttons() { return this.all('ButtonManager7985')[0] || null; },
    comebackShown() { const b = this.buttons(); return Boolean(b && b.btnComeback && b.btnComeback.activeInHierarchy); },
    comeback() { const b = this.buttons(); if (!b || !b.btnComeback.activeInHierarchy) return false; b.btnComeback.emit('click', b.btnComeback); return true; },
    openCashOut() { const b = this.buttons(); if (!b || !b.btnCashOut || !b.btnCashOut.activeInHierarchy) return false; b.btnCashOut.emit('click', b.btnCashOut); return true; },
    cashOutPopup() {
      const popup = this.component('PopupCashOut7985');
      const control = popup && popup.cashOutControlCmp;
      return popup ? { shown: true, cashAmount: control ? control.cashAmount : null, stack: control && control.lblCurrentStackCmp ? control.lblCurrentStackCmp.string : null } : { shown: false };
    },
    // The popup's own way out (PopupCashOut7985.setListener: onCashOut fires USER_WANT_CASH_OUT with the amount, then hides).
    cashOut(amount) {
      const popup = this.component('PopupCashOut7985');
      const listener = popup && popup.cashOutControlCmp && popup.cashOutControlCmp._listener;
      if (!listener || !listener.onCashOut) return false;
      listener.onCashOut(amount);
      return true;
    },
    openHistory() { const b = this.buttons(); if (!b || !b.btnHistory || !b.btnHistory.activeInHierarchy) return false; b.btnHistory.emit('click', b.btnHistory); return true; },
    historyShown() { return Boolean(this.component('PopupGameHistory7985')); },
    closePopups() {
      for (const name of ['PopupGameHistory7985', 'PopupCashOut7985', 'PopupHelp7985', 'PopupTutorial7985', 'PopupPlayerInfo7985', 'PopupCardHand7985']) {
        const popup = this.component(name);
        if (popup && popup.hide) popup.hide(true);
        else if (popup) popup.node.active = false;
      }
    },
    // Leaving as the menu's "Rời bàn" does (MenuOptions7985 fires LEAVE_TABLE; GameDirector7985.checkLeaveTable).
    leave() { const d = this.all('GameDirector7985')[0]; if (!d) return false; d.fireEvent('LEAVE_TABLE'); return true; },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
  };
}

class Player {
  constructor(name, page, rec) {
    this.name = name;
    this.page = page;
    this.rec = rec;
  }

  money() {
    return {
      main: Number(psql(`SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${this.id}), 0)`)),
      stack: Number(psql(`SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = ${STACK_KIND} AND owner_id = ${this.id}), 0)`)),
    };
  }
}

/** Signs up from the lobby and opens Poker AOF: the player's id and eid, or false. */
async function enterGame(rec, p, user) {
  await p.page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step(`${p.name}: the lobby is ready, logged out`, await waitFor(p.page, () => {
    const s = window.__aof && window.__aof.lobbyState();
    const popups = window.__aof && window.__aof.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return false;

  await p.page.evaluate(() => {
    const lobby = window.__aof.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step(`${p.name}: the register popup opens`, await waitFor(p.page, () => Boolean(window.__aof.component('RegisterPopup')), null, STEP_MS))) return false;
  await p.page.evaluate((u) => {
    const r = window.__aof.component('RegisterPopup');
    r.edtBox_username.string = u.username;
    r.edtBox_password.string = u.password;
    r.edtBox_retype_password.string = u.password;
    r.edtBox_displayname.string = u.displayName;
    r.registerAcc();
  }, user);
  const loggedIn = (name) => {
    const s = window.__aof.lobbyState();
    return s.loggedIn && s.name === name;
  };
  let signedUp = await waitFor(p.page, loggedIn, user.displayName, STEP_MS);
  // On a loaded machine the sign-up (a password hash, a cold API) can answer after the client gave up and said it failed, the account made
  // all the same: the page is opened again and the player logs in with the lobby's own login popup (LoginPopup.loginAcc).
  if (!signedUp && psql(`SELECT count(*) FROM identity.player WHERE username = '${user.username}'`) === '1') {
    rec.step(`${p.name}: the sign-up answered after the client gave up; the account is there — logging in`, true);
    await p.page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
    await waitFor(p.page, () => { const s = window.__aof && window.__aof.lobbyState(); return s && s.ready && !s.loggedIn; }, null, BOOT_MS);
    await p.page.evaluate(() => { const lobby = window.__aof.lobby(); lobby.btn_login.node.emit('click', lobby.btn_login); });
    await waitFor(p.page, () => Boolean(window.__aof.component('LoginPopup')), null, STEP_MS);
    await p.page.evaluate((u) => {
      const l = window.__aof.component('LoginPopup');
      l.edtBox_username.string = u.username;
      l.edtBox_password.string = u.password;
      l.loginAcc();
    }, user);
    signedUp = await waitFor(p.page, loggedIn, user.displayName, STEP_MS);
  }
  if (!rec.step(`${p.name}: signed up, logged in`, signedUp, await p.page.evaluate(() => [window.__aof.lobbyState(), window.__aof.toast()]))) return false;
  p.id = Number(psql(`SELECT id FROM identity.player WHERE username = '${user.username}'`));

  await p.page.evaluate((gid) => window.__aof.lobby().playGame(gid), AOF);
  const jg = await p.rec.next('in', 'jg', null, 0, JOIN_MS);
  if (!rec.step(`${p.name}: Poker AOF opens from the lobby (jg)`, jg, { sockets: p.rec.sockets, errors: p.rec.pageErrors.slice(-5) })) return false;
  p.eid = String(jg.data?.extendData?.mdu?.eui ?? '');
  const groups = String(jg.data?.['7985']?.tg ?? '').split(',').filter(Boolean);
  rec.step(`${p.name}: sixteen table groups listed (tg), its own eid (eui)`, groups.length === 16 && p.eid !== '', { groups: groups.length, eid: p.eid });
  if (!rec.step(`${p.name}: the groups are on screen (TableGroupItem7985)`, await waitFor(p.page, (id) => window.__aof.groups().some((g) => g.id === id), GROUP, JOIN_MS),
    await p.page.evaluate(() => window.__aof.groups()))) return false;
  await shot(p.page, rec, `${p.name}-lobby`);
  return true;
}

/** Clicks the two-seat level-1 group: the table it was sat at (jt), or null. */
async function joinTable(rec, p) {
  const since = p.rec.now();
  rec.step(`${p.name}: the group ${GROUP} clicked`, await p.page.evaluate((g) => window.__aof.joinGroup(g), GROUP));
  const jt = await p.rec.next('in', 'jt', null, since, JOIN_MS);
  const refused = p.rec.heard('in', 'ep', since).map((m) => m.data);
  if (!rec.step(`${p.name}: jt — seated at a table`, jt && refused.length === 0, { jt: jt?.data, refused })) return null;
  const tableId = Object.keys(jt.data).find((k) => /^7985\d{6}$/.test(k));
  const own = String(jt.data?.[p.eid]?.pi ?? '').split(':');
  // pi: eid:name:avatar:stack:env:seat:status:totalBet:seatOut — sat at a place, its stack the level's 4,000 (Q7: bought in with 8 BB).
  rec.step(`${p.name}: bought in with 4,000 at a place (pi)`, Number(own[3]) === MIN_AMOUNT && Number(own[5]) > 0, { pi: own.join(':') });
  return tableId;
}

/**
 * The latest turn the table told (cp: "eid:start:end"), as heard by <p> since <since>: in pse, in ptu, or riding a frame that answers a move (the mover's pai or
 * pf carries the next turn: PokerAofFrames.Between joins the deltas into the answer).
 */
function latestTurn(p, since) {
  const turns = p.rec.messages.filter((m) => m.direction === 'in' && m.atMs >= since && m.data?.cp);
  const last = turns.at(-1);
  return last ? { key: `${last.data.cp}`, eid: String(last.data.cp).split(':')[0] } : null;
}

// id:status:rake:showdown ('t' or 'f'; '-' before the hand closes) — concat_ws, so a NULL leaves its place, never the whole line.
const handRow = (gn) => psql(`SELECT concat_ws(':', id, status, coalesce(rake, 0), coalesce(CASE WHEN showdown THEN 't' ELSE 'f' END, '-')) FROM game.poker_hand WHERE table_id = ${gn.table} AND gn = ${gn.gn}`).split(':');
const seatRows = (handId) => psql(`SELECT string_agg(player_id || ':' || action || ':' || chips || ':' || committed || ':' || coalesce(net, 0) || ':' || coalesce(rake, 0) || ':' || coalesce(chips_after, -1), ',' ORDER BY seat_no)
                                     FROM game.poker_hand_seat WHERE hand_id = ${handId}`).split(',').map((r) => r.split(':').map(Number));

/**
 * One hand from its deal to its end at the players' table: <plan> says what each move is, in the order the table asks them ('allin', 'fold', 'wait': let the time
 * run out). drop: the first player's socket closed under its client at the deal. The hand's id on success, else null.
 */
async function playHand(rec, players, tableId, label, plan, { drop = false, from = null } = {}) {
  const [first] = players;
  // from: a deal already heard (its pse at or after that instant) — a hand the harness let begin before it plays it.
  const since = from ?? first.rec.now();
  const sinceOf = new Map(players.map((p) => [p, from ?? p.rec.now()]));
  const dealt = await first.rec.next('in', 'pse', null, since, HAND_MS);
  if (!rec.step(`${label}: the hand is dealt (pse)`, dealt, { last: first.rec.messages.slice(-3).map((m) => m.ev) })) return null;
  const gn = gnOf(dealt.data);
  const table = Number(tableId.slice(4));
  const [handId] = handRow({ table, gn });

  // Each player's own two cards (mhc), every other's face down (ohc "-1|-1").
  for (const p of players) {
    const deal = await p.rec.next('in', 'dpse', null, sinceOf.get(p), STEP_MS) ?? p.rec.heard('in', 'pse', sinceOf.get(p)).find((m) => m.data?.mhc);
    const mine = String(deal?.data?.mhc ?? '').split(':');
    const cards = (mine[1] ?? '').split('|').map(Number);
    const others = String(deal?.data?.ohc ?? '').split(',').filter(Boolean);
    rec.step(`${label}: ${p.name} sees its two cards, the other's face down`,
      mine[0] === p.eid && cards.length === 2 && cards.every((c) => c >= 0 && c < 52) && others.length > 0 && others.every((o) => o.split(':')[1] === '-1|-1'),
      { mhc: deal?.data?.mhc, ohc: deal?.data?.ohc });
  }

  if (drop) {
    const dropped = first.rec.now();
    first.rec.droppedAt = dropped;
    rec.step(`${label}: ${first.name}'s socket closed under its client`, (await first.page.evaluate(() => window.__aof.dropSocket())) > 0);
    rec.step(`${label}: ${first.name}'s client back by itself asks the table (glt)`, await first.rec.next('out', 'glt', null, dropped, 60_000));
    const told = await first.rec.next('in', 'msp', null, dropped, 60_000);
    rec.step(`${label}: and is told it (msp), the hand still on`, told && JSON.stringify(told.data).includes(`"gn":"#${gn}"`), told?.data && JSON.stringify(told.data).slice(0, 400));
  }

  await sleep(500);
  await shot(first.page, rec, `${label}-dealt`);
  const decided = new Set();
  const moves = [];
  const until = Date.now() + HAND_MS;
  while (Date.now() < until && first.rec.heard('in', 'fsr', sinceOf.get(first)).length === 0) {
    const turn = latestTurn(first, sinceOf.get(first));
    const actor = turn && !decided.has(turn.key) ? players.find((p) => p.eid === turn.eid) : null;
    if (actor && await actor.page.evaluate(() => window.__aof.canAct())) {
      decided.add(turn.key);
      const move = plan[moves.length] ?? 'fold';
      moves.push({ player: actor.name, move });
      if (move === 'wait') {
        rec.step(`${label}: ${actor.name} lets its time run out`, true);
      } else {
        const sent = actor.rec.now();
        const pressed = await actor.page.evaluate((m) => (m === 'allin' ? window.__aof.allIn() : window.__aof.fold()), move);
        const request = await actor.rec.next('out', move === 'allin' ? 'player-allin' : 'player-fold', null, sent, STEP_MS);
        const answer = await actor.rec.next('in', move === 'allin' ? 'pai' : 'pf', (d) => d?.cId !== undefined && d.cId === request?.data?.commandId, sent, STEP_MS);
        rec.step(`${label}: ${actor.name} ${move === 'allin' ? 'goes all in' : 'folds'} (its button, the answer ${move === 'allin' ? 'pai' : 'pf'})`, pressed && request && answer,
          { pressed, request: request?.data, answer: answer?.data, refused: actor.rec.heard('in', 'ep', sent).map((m) => m.data) });
      }
    }
    await sleep(150);
  }

  const finished = await first.rec.next('in', 'fsr', null, sinceOf.get(first), HAND_MS);
  if (!rec.step(`${label}: the hand finishes (fsr)`, finished, { moves })) return null;
  // Phase 5 comes either way (sse: the chips gathered, THIET-KE §7.3); the cards turn and the board is dealt only at a showdown.
  const [, status, rake, wasShowdown] = handRow({ table, gn });
  const faces = (m) => String(m?.data?.ohc ?? '').split(',').filter(Boolean).map((o) => o.split(':')[1]);
  for (const p of players) {
    const turned = p.rec.heard('in', 'sse', sinceOf.get(p)).at(-1);
    const early = p.rec.messages.filter((m) => m.direction === 'in' && m.atMs >= sinceOf.get(p) && m.atMs < (turned?.atMs ?? Infinity) && m.data?.ohc);
    rec.step(`${label}: ${p.name} never saw the rival's cards before phase 5`, early.every((m) => faces(m).every((f) => f === '-1|-1')), early.map((m) => m.data.ohc));
    if (wasShowdown === 't') {
      rec.step(`${label}: ${p.name} sees the rival's real cards at the showdown`, faces(turned).length > 0 && faces(turned).every((f) => f.split('|').every((c) => Number(c) >= 0)), { ohc: turned?.data?.ohc });
    } else {
      const after = p.rec.messages.filter((m) => m.direction === 'in' && m.atMs >= sinceOf.get(p) && (m.data?.ohc || m.data?.cc));
      rec.step(`${label}: ${p.name} never sees a folded or unseen card, nor a board`, after.every((m) => !m.data.cc && faces(m).every((f) => f === '-1|-1')), after.map((m) => m.data.ohc ?? m.data.cc));
    }
  }
  if (wasShowdown === 't') {
    const board = first.rec.heard('in', 'sre', sinceOf.get(first)).at(-1);
    rec.step(`${label}: the board of five (sre cc)`, String(board?.data?.cc ?? '').split(':').length === 5, { cc: board?.data?.cc });
  }
  const expectShowdown = plan.filter((m) => m === 'allin').length >= 2;
  rec.step(`${label}: ${expectShowdown ? 'a showdown' : 'no showdown'}, as the moves made it`, (wasShowdown === 't') === expectShowdown, { db: wasShowdown, moves });
  await sleep(1_200);
  await shot(first.page, rec, `${label}-finished`);

  // Settled: the seats net to the rake, no rake without a showdown, each stack what its row says.
  const rows = seatRows(handId);
  const net = rows.reduce((sum, r) => sum + r[4], 0);
  rec.step(`${label}: settled, its seats net to its rake${wasShowdown === 't' ? '' : ' (none: no showdown)'}`,
    status === '3' && net + Number(rake) === 0 && (wasShowdown === 't' || Number(rake) === 0), { status, rake, rows });
  for (const p of players) {
    const row = rows.find((r) => r[0] === p.id);
    const stack = p.money().stack;
    // A later top-up (the next hand's) may already be in: a stack below the minimum is filled to it before the deal.
    rec.step(`${label}: ${p.name}'s stack is what its row says (${row?.[6]})`, row && (stack === row[6] || (row[6] < MIN_AMOUNT && stack === MIN_AMOUNT)), { stack, row });
  }

  const expected = plan.filter((m) => m !== 'wait').length;
  rec.step(`${label}: the moves the plan made`, moves.length >= Math.min(plan.length, 1) && moves.filter((m) => m.move !== 'wait').length <= expected, { moves, plan });
  return { handId: Number(handId), gn, moves, rows };
}

async function run(rec, a, b) {
  const stamp = Date.now().toString(36).slice(-6);
  const users = [a, b].map((p, i) => ({ username: `aofu${stamp}${i}`, password: 'secret123', displayName: `aof${stamp}${i}` }));
  if (!await enterGame(rec, a, users[0]) || !await enterGame(rec, b, users[1])) return;
  const players = [a, b];

  // ---- 1. Both at the same two-seat table: the first alone waits (phase 0).
  const tableA = await joinTable(rec, a);
  if (!tableA) return;
  await sleep(1_500);
  // jt: the table's state under the player's eid (PokerAofFrames.Table), its phase first in cs.
  const alone = a.rec.heard('in', 'jt').at(-1)?.data?.[a.eid];
  rec.step('alone at the table, the first waits (phase 0)', alone && phaseOf(alone) === 0 && alone.cps === 1, alone && { cs: alone.cs, cps: alone.cps });
  await a.page.evaluate(() => window.__aof.closePopups());
  const tableB = await joinTable(rec, b);
  if (!rec.step('both sat at the same table', tableB === tableA, { tableA, tableB })) return;
  await b.page.evaluate(() => window.__aof.closePopups());
  const grantFlow = { a: a.money(), b: b.money() };
  rec.step('each bought in with 4,000 from its wallet', [grantFlow.a, grantFlow.b].every((m) => m.stack === MIN_AMOUNT && m.main === SIGNUP_GRANT - MIN_AMOUNT), grantFlow);

  // ---- 2. All in from both.
  if (!await playHand(rec, players, tableA, 'hand 1 (all in, all in)', ['allin', 'allin'])) return;
  // ---- 3. The first to act folds.
  const folded = await playHand(rec, players, tableA, 'hand 2 (fold)', ['fold']);
  if (!folded) return;
  rec.step('hand 2: the folder lost only its blind', folded.rows.every((r) => r[1] !== 2 || (r[4] === -r[3] && r[3] <= 500)), folded.rows);
  // ---- 4. A socket dropped at the deal; the client comes back and the hand is played.
  if (!await playHand(rec, players, tableA, 'hand 3 (dropped, all in, fold)', ['allin', 'fold'], { drop: true })) return;
  // ---- 5. The first to act times out: folded by the table, sat out; "Quay lại".
  const timed = await playHand(rec, players, tableA, 'hand 4 (time out)', ['wait']);
  if (!timed) return;
  const outRow = timed.rows.find((r) => r[1] === 3);
  const sleeper = players.find((p) => p.id === outRow?.[0]);
  if (!rec.step('hand 4: the table folded the one whose time ran out (action 3)', sleeper, timed.rows)) return;
  rec.step(`hand 4: ${sleeper.name} sits out`, psql(`SELECT count(*) FROM game.poker_seat WHERE player_id = ${sleeper.id} AND left_at IS NULL AND sitting_out_since IS NOT NULL`) === '1');
  if (!rec.step(`hand 4: ${sleeper.name} is shown "Quay lại"`, await waitFor(sleeper.page, () => window.__aof.comebackShown(), null, STEP_MS))) return;
  await shot(sleeper.page, rec, 'sat-out');
  const backSince = sleeper.rec.now();
  rec.step(`${sleeper.name} presses "Quay lại"`, await sleeper.page.evaluate(() => window.__aof.comeback()));
  rec.step(`${sleeper.name}: player-return-seat answered (prs)`, await sleeper.rec.next('out', 'player-return-seat', null, backSince, STEP_MS) && await sleeper.rec.next('in', 'prs', null, backSince, STEP_MS));
  rec.step(`${sleeper.name} is back in`, psql(`SELECT count(*) FROM game.poker_seat WHERE player_id = ${sleeper.id} AND left_at IS NULL AND sitting_out_since IS NULL`) === '1');

  // ---- 6. All in from both again, then a time out for a quiet table.
  if (!await playHand(rec, players, tableA, 'hand 5 (all in, all in)', ['allin', 'allin'])) return;
  if (!await playHand(rec, players, tableA, 'hand 6 (time out)', ['wait'])) return;
  await sleep(2_000);
  rec.step('the table is quiet: no hand dealt while one sits out', psql(`SELECT count(*) FROM game.poker_hand WHERE table_id = ${Number(tableA.slice(4))} AND status < 3`) === '0');

  // ---- The cash-out popup: the one with the more chips takes out half of what it may (what is over 4,000).
  const [richer] = [...players].sort((x, y) => y.money().stack - x.money().stack);
  const before = richer.money();
  const amount = Math.max(1, Math.floor((before.stack - MIN_AMOUNT) / 2));
  await richer.page.evaluate(() => window.__aof.closePopups());
  rec.step(`${richer.name}: the cash-out popup opens (btnCashOut)`, await richer.page.evaluate(() => window.__aof.openCashOut())
    && await waitFor(richer.page, () => window.__aof.cashOutPopup().shown, null, STEP_MS), await richer.page.evaluate(() => window.__aof.cashOutPopup()));
  await sleep(800);
  await shot(richer.page, rec, 'cash-out');
  const cashSince = richer.rec.now();
  rec.step(`${richer.name}: ${amount} cashed out through the popup`, await richer.page.evaluate((x) => window.__aof.cashOut(x), amount));
  const cashRequest = await richer.rec.next('out', 'player-cash-out', null, cashSince, STEP_MS);
  const cashAnswer = await richer.rec.next('in', 'co', null, cashSince, STEP_MS);
  rec.step(`${richer.name}: player-cash-out answered (co)`, cashRequest && Number(cashRequest.data?.amount) === amount && cashAnswer,
    { request: cashRequest?.data, answer: cashAnswer?.data, refused: richer.rec.heard('in', 'ep', cashSince).map((m) => m.data) });
  await sleep(500);
  const after = richer.money();
  rec.step(`${richer.name}: the stack gave ${amount} to the wallet`, after.stack === before.stack - amount && after.main === before.main + amount, { before, after });

  // ---- The history popup: the table's hands, from history/getPokerHandSummary.
  const historySince = richer.rec.now();
  rec.step(`${richer.name}: the history popup opens (btnHistory)`, await richer.page.evaluate(() => window.__aof.openHistory()));
  const historyCall = await (async () => {
    for (let i = 0; i < 120; i++) {
      const call = richer.rec.calls.find((c) => c.atMs >= historySince && c.path === '/cc30/history/getPokerHandSummary');
      if (call) return call;
      await sleep(250);
    }
    return null;
  })();
  rec.step('history/getPokerHandSummary answered 200', historyCall && historyCall.status === 200, { historyCall, calls: richer.rec.calls.slice(-5) });
  await sleep(1_500);
  await shot(richer.page, rec, 'history');
  await richer.page.evaluate(() => window.__aof.closePopups());

  // ---- Both leave: each stack back to its wallet, the sittings ended.
  for (const p of players) {
    const leaveSince = p.rec.now();
    rec.step(`${p.name} leaves the table (LEAVE_TABLE)`, await p.page.evaluate(() => window.__aof.leave()));
    rec.step(`${p.name}: client-leave-table-request answered (lt)`, await p.rec.next('out', 'client-leave-table-request', null, leaveSince, STEP_MS) && await p.rec.next('in', 'lt', null, leaveSince, STEP_MS),
      p.rec.messages.filter((m) => m.atMs >= leaveSince).map((m) => `${m.direction}:${m.ev}`));
  }
  await sleep(1_000);
  const end = { a: a.money(), b: b.money() };
  rec.step('both sittings ended, both stacks empty', psql(`SELECT count(*) FROM game.poker_seat WHERE player_id IN (${a.id}, ${b.id}) AND left_at IS NULL`) === '0' && end.a.stack === 0 && end.b.stack === 0, end);
  const rakeTaken = Number(psql(`SELECT coalesce(sum(rake), 0) FROM game.poker_hand WHERE table_id = ${Number(tableA.slice(4))}`));
  const house = Number(psql(`SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = ${RAKE_KIND} AND owner_id IS NULL), 0)`));
  rec.step('the two wallets and the rake hold what the two were given', end.a.main + end.b.main + rakeTaken === 2 * SIGNUP_GRANT && house >= rakeTaken,
    { a: end.a.main, b: end.b.main, rakeTaken, house });

  for (const p of players) {
    rec.step(`${p.name}: no 5xx`, p.rec.httpErrors.length === 0, p.rec.httpErrors);
    rec.step(`${p.name}: no page error`, p.rec.pageErrors.length === 0, p.rec.pageErrors.slice(0, 8));
    rec.step(`${p.name}: no file missing (404)`, p.rec.notFound.length === 0, p.rec.notFound.slice(0, 10));
  }
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `pokeraof-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  const players = [];
  try {
    for (const name of ['an', 'binh']) {
      const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
      await context.addInitScript(pageHelpers);
      const page = await context.newPage();
      const heard = new Recorder(path.join(dir, name));
      heard.started = rec.started;
      attach(page, heard);
      players.push(new Player(name, page, heard));
    }
    await run(rec, ...players);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  }
  const failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
  for (const p of players) {
    if (failed) await p.page.screenshot({ path: path.join(dir, `${p.name}-at-failure.png`) }).catch(() => {});
    await p.rec.save().catch(() => {});
  }
  await rec.save().catch(() => {});
  await browser.close();
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

// Run as a script; imported (e2e/pokeraof-steer.mjs), it only lends its pieces.
if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) await main();

export { Player, pageHelpers, enterGame, joinTable, playHand, gnOf, sleep, MIN_AMOUNT, STEP_MS, HAND_MS };
