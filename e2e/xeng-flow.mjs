#!/usr/bin/env node
// Acceptance harness for Xèng Tài Xỉu (game 404, bundle cc30-xeng-3985; docs/THIET-KE-XENG.md §6–7, step F): the real web client, on a machine of its own, against a real game host
// and database started here (e2e/xeng-local.mjs): one player signs up, opens Xèng from the lobby (its own playGame) and plays the money path through the client's own components,
// never by screen coordinates: a chip on the table's holder, a gate through BettingState3985.onBettingBox.
//   Round 1: bets on five gates (Tài, Xỉu, Chuông twice, BAR, Ngôi sao); nothing of the result before phase 3; the light run to the cells phase 3 tells (RollerSymbols3985.startRoll);
//            the payouts; the money.
//   Round 2: a bet, the socket closed under the client as a lost network closes it, the client back by itself with its stake (glt -> mst), the popups, and a catch-up in phase 4.
// The verdict on the money is CORRECTNESS: what the round must give back is computed here from the stakes, the ring and the rules pages' returns alone, then held against what the
// client was told (pfe wam), the database (game.xeng_round_player) and the balance after. The wire is heard where the page sends and receives it (sicbo-frames.mjs: the same cc30).
// Contract: docs/HOP-DONG-XENG.md.
//
// Environment:
//   BASE_URL            the site (e2e/xeng-local.mjs sets it)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/xeng-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_SIGNUP_GRANT    what a new player is given (default 10,000,000, as e2e/xeng-local.mjs's default): below 26,000 the chat step is held under the old
//                       20K floor of the client's chat (client patch Q8 takes it away)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const XENG = 404;
const TABLE_ID = '3985000001';
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const ROUND_MS = 120_000;
const CHIP = 1_000;

// The ring, cell 1 first (HOP-DONG-XENG §10), and each kind's gate and "1 ăn N" (help_info_Xeng_1.png; 18 JACKPOT, 19 LUCKY pay nothing by themselves).
const RING = [3, 8, 9, 13, 12, 11, 1, 14, 7, 6, 19, 3, 5, 4, 14, 17, 16, 1, 10, 7, 15, 5, 18, 2];
const KIND = {
  1: [3, 15], 2: [3, 3], 3: [4, 20], 4: [4, 3], 5: [5, 10], 6: [5, 3], 7: [6, 20], 8: [6, 3], 9: [7, 30], 10: [7, 3],
  11: [8, 100], 12: [8, 50], 13: [8, 25], 14: [9, 5], 15: [9, 3], 16: [10, 40], 17: [10, 3],
};
const ROUND_ONE = [{ gate: 1, taps: 1 }, { gate: 2, taps: 1 }, { gate: 7, taps: 2 }, { gate: 8, taps: 1 }, { gate: 9, taps: 1 }];
const ROUND_TWO = { gate: 6, taps: 2 };

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const phaseOf = (data) => Number(String(data?.cs ?? '').split(':')[0]);
const hundredths = (text) => Object.fromEntries(String(text ?? '').split(',').filter(Boolean).map((pair) => {
  const [gate, amount] = pair.split(':');
  return [gate, Number(amount) * 100];
}));
const parseResult = (r) => {
  const [head, cells] = String(r).split(':');
  const [score, side] = head.split('|').map(Number);
  return { score, side, cells: cells.split(',').map(Number) };
};

/** What a round returns on these stakes (gate -> coins), by the rules pages alone: lit cells on their gates, JACKPOT ×10 on every gate bet, Tài/Xỉu ×2, 7 loses both. */
function returnsOf(stakes, score, cells) {
  const kindOf = (cell) => RING[cell - 1];
  const stop = kindOf(cells[0]);
  const lit = stop === 19 ? cells.slice(1) : stop === 18 ? [] : [cells[0]];
  let total = 0;
  for (const [gate, stake] of Object.entries(stakes)) {
    let multiple = 0;
    for (const cell of lit) {
      const [onGate, returns] = KIND[kindOf(cell)];
      if (onGate === Number(gate)) multiple += returns;
    }
    if (stop === 18) multiple += 10;
    if ((Number(gate) === 1 && score >= 8) || (Number(gate) === 2 && score <= 6)) multiple += 2;
    total += stake * multiple;
  }
  return total;
}

class Recorder {
  constructor(dir) {
    this.dir = dir;
    this.started = Date.now();
    this.steps = [];
    this.messages = [];
    this.pageErrors = [];
    this.httpErrors = [];
    this.calls = [];
    this.notFound = [];
    this.sockets = 0;
  }

  now() { return Date.now() - this.started; }

  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail });
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
    return Boolean(ok);
  }

  heard(direction, ev, since = 0) { return this.messages.filter((m) => m.direction === direction && m.ev === ev && m.atMs >= since); }

  async next(direction, ev, test, since, timeoutMs = STEP_MS) {
    const until = Date.now() + timeoutMs;
    while (Date.now() < until) {
      const found = this.heard(direction, ev, since).find((m) => !test || test(m.data));
      if (found) return found;
      await sleep(50);
    }
    return null;
  }

  async save() {
    await fs.mkdir(this.dir, { recursive: true });
    await fs.writeFile(path.join(this.dir, 'steps.json'), JSON.stringify(this.steps, null, 1));
    await fs.writeFile(path.join(this.dir, 'messages.json'), JSON.stringify(this.messages.map((m) => ({ ...m, data: m.ev === 'update-token' ? '(token)' : m.data })), (key, value) => (key === 'token' ? '(token)' : value), 0));
    await fs.writeFile(path.join(this.dir, 'errors.json'), JSON.stringify({ page: this.pageErrors, http: this.httpErrors, notFound: this.notFound }, null, 1));
  }
}

function psql(sql) {
  const pg = process.env.E2E_PSQL ?? 'psql';
  const run = spawnSync(pg, [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

// The page's own helpers, on the client's components.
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
  window.__xg = {
    rolled: [],
    rested: [],
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    anyComponent(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls)[0] || null : null;
    },
    component(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      if (!cls || !scene) return null;
      return scene.getComponentsInChildren(cls).find((c) => c.node && c.node.activeInHierarchy) || null;
    },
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
    // The players' items as the table shows them: the name each was given (BTPlayerItem._updateUI, tempUserName) and the money it shows (updateMoney:
    // _currMoney, the label "$" + it). The player's own item, seat 1, takes its money from the wallet, never from the table's data (BTPlayerItem.ts:241-245).
    items() {
      const scene = window.cc && cc.director.getScene();
      const found = new Set();
      for (const name of ['PlayerItem3985', 'BTPlayerItem']) {
        const cls = this.cls(name);
        if (cls && scene) scene.getComponentsInChildren(cls).forEach((item) => found.add(item));
      }
      return [...found].filter((item) => item.node && item.node.activeInHierarchy).map((item) => ({ name: item.tempUserName ?? null, money: item._currMoney ?? null }));
    },
    myMoney(name) {
      const mine = this.items().filter((item) => item.name === name);
      return mine.length === 1 ? mine[0].money : null;
    },
    director() { return this.anyComponent('GameDirector3985'); },
    table() {
      const compo = this.component('CompoBet3985');
      const holder = this.component('ChipHolder3985') || this.component('BTChipHolder');
      const roller = this.anyComponent('RollerSymbols3985');
      const state = this.anyComponent('BettingState3985');
      return {
        scene: window.cc && cc.director.getScene() ? cc.director.getScene().name : null,
        boxes: compo && compo.listBetBoxes ? compo.listBetBoxes.length : 0,
        chips: holder && Array.isArray(holder.chipsArr) ? holder.chipsArr.map((node) => Number(node.chipValue)) : [],
        ring: Boolean(roller),
        running: Boolean(state && state.isRunning && state.isRunning()),
      };
    },
    // The light: where the client runs it (startRoll, phase 3) and where it sets it still (setResult). RollerSymbols3985._bindProps binds them onto its NODE,
    // and the director calls them there (GameDirector3985.ts:448; ShowResultState3985.ts:45-62): the node's are the ones wrapped.
    hookRoller() {
      const cls = this.cls('RollerSymbols3985');
      const scene = window.cc && cc.director.getScene();
      if (!cls || !scene) return false;
      const self = this;
      const nodes = scene.getComponentsInChildren(cls).map((roller) => roller.node).filter((node) => node && typeof node.startRoll === 'function');
      for (const node of nodes) {
        const startRoll = node.startRoll;
        node.startRoll = function (results, total, left, pin) {
          self.rolled.push({ score: results && results.Score, cells: results && results.Indexs ? [...results.Indexs] : null, pin });
          return startRoll(results, total, left, pin);
        };
        const setResult = node.setResult;
        node.setResult = function (results) {
          self.rested.push({ score: results && results.Score, cells: results && results.Indexs ? [...results.Indexs] : null });
          return setResult(results);
        };
      }
      return nodes.length > 0;
    },
    chooseChip(value) {
      const holder = this.component('ChipHolder3985') || this.component('BTChipHolder');
      const node = holder && Array.isArray(holder.chipsArr) ? holder.chipsArr.find((n) => Number(n.chipValue) === value) : null;
      if (!node) return false;
      holder.activeItem(node.id);
      return Number(holder.getDataStore().getCurrentChipInfo().chipValue) === value;
    },
    tap(gate) {
      const state = this.component('BettingState3985');
      if (!state || !state.isRunning() || state._enableBettingBox !== true) return false;
      state.onBettingBox(gate);
      return true;
    },
    // What the client means the table to hold on a gate, its own taps on their way included (BTBetWriter.makeScriptSelfBetting: predictMapTotalAmountByGates =
    // the table's total + what it is processing). Xèng's writer has no per-player prediction (Roulette's predictMapTotalAmountByGateOfCtxPlayer); at a table of
    // one player it is the player's own, and it never goes down while bets are open.
    meant(gate) {
      const writer = this.director() && this.director().getTableData().betWriter;
      return writer && writer.predictMapTotalAmountByGates ? writer.predictMapTotalAmountByGates[gate] ?? 0 : 0;
    },
    myStakes() {
      const writer = this.director() && this.director().getTableData().betWriter;
      return writer ? { ...writer.mapTotalAmountByGateOfCtxPlayer } : null;
    },
    menu() { return this.anyComponent('MenuOptions3985'); },
    async openFromMenu(button) {
      const menu = this.menu();
      if (!menu || !menu.btnMenu || !menu[button]) return false;
      menu.btnMenu.emit('click', menu.btnMenu);
      await new Promise((resolve) => setTimeout(resolve, 600));
      menu[button].emit('click', menu[button]);
      return true;
    },
    openHistory() { return this.openFromMenu('btnHistory'); },
    openTop() { return this.openFromMenu('btnRanking'); },
    // What the button by the seats calls (GameDirector3985.ts:316).
    openPlayers() { this.director().popupListUser.show(); return true; },
    closePopups() {
      for (const name of ['PopupHistory3985', 'PopupTopWinner3985', 'PopupListUser3985', 'PopupHelp3985']) {
        const popup = this.component(name);
        if (popup && name === 'PopupHelp3985') popup.node.active = false;
        else if (popup && popup.hide) popup.hide();
        else if (popup) popup.node.active = false;
      }
    },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
  };
}

function attach(context, page, rec) {
  page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
  page.on('console', (m) => {
    const text = m.text();
    // The harness closes the client's socket itself (a lost network): the client's sends in flight then meet a closed socket, and say so. That line, in
    // the seconds after a drop the harness made, is the harness's doing; any other error, or that one at another time, is the client's.
    const ofTheDrop = text.includes('WebSocket is already in CLOSING or CLOSED state') && rec.droppedAt !== undefined && rec.now() - rec.droppedAt < 5_000;
    if (m.type() === 'error' && !text.includes('Failed to load resource') && !ofTheDrop) rec.pageErrors.push({ atMs: rec.now(), text: `console: ${text}`.slice(0, 600) });
  });
  page.on('response', (response) => {
    const url = new URL(response.url());
    if (url.pathname.startsWith('/cc30/')) rec.calls.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: url.pathname, status: response.status() });
    if (response.status() === 404) rec.notFound.push(url.pathname);
  });
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    if (url.pathname !== '/socket.io/') return;
    rec.sockets++;
    const decoder = createCc30Decoder();
    const hear = (direction) => (frame) => {
      for (const decoded of decoder.push(direction, frame.payload)) {
        if (decoded.kind !== 'error') rec.messages.push({ atMs: rec.now(), ...decoded });
      }
    };
    ws.on('framesent', hear('out'));
    ws.on('framereceived', hear('in'));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}

async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

// As a person taps, each tap seen to land: the client drops a tap that comes while it is not ready. Never more than the plan: a tap taken is never repeated.
async function tapGates(page, plan) {
  for (const { gate, taps } of plan) {
    for (let i = 0; i < taps; i++) {
      const before = await page.evaluate((g) => window.__xg.meant(g), gate);
      let taken = false;
      for (let attempt = 0; attempt < 8 && !taken; attempt++) {
        await waitFor(page, () => {
          const state = window.__xg.component('BettingState3985');
          return Boolean(state && state._enableBettingBox === true);
        }, null, STEP_MS);
        await page.evaluate((g) => window.__xg.tap(g), gate);
        taken = await waitFor(page, ({ g, was }) => window.__xg.meant(g) > was, { g: gate, was: before }, 1_000);
      }

      if (!taken) return false;
    }
  }
  return true;
}

function requireNoPanic(rec, label, since) {
  return rec.step(`${label}: no catch-up the test did not cause (glt)`, rec.heard('out', 'glt', since).length === 0, rec.heard('out', 'glt', since).map((m) => m.atMs));
}

async function shot(page, rec, name) {
  await page.evaluate(() => {
    const help = window.__xg.component('PopupHelp3985');
    if (help) help.node.active = false;
  });
  await page.screenshot({ path: path.join(rec.dir, `${name}.png`) });
}

async function run(page, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__xg && window.__xg.lobbyState();
    const popups = window.__xg && window.__xg.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;

  await page.evaluate(() => {
    const lobby = window.__xg.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__xg.component('RegisterPopup')), null, STEP_MS))) return;
  await page.evaluate((p) => {
    const r = window.__xg.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => {
    const s = window.__xg.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => [window.__xg.lobbyState(), window.__xg.toast()]))) return;
  const playerId = psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`);

  await page.evaluate((gid) => window.__xg.lobby().playGame(gid), XENG);
  const joined = await rec.next('in', 'nlr', null, 0, JOIN_MS);
  if (!rec.step('Xèng opens from the lobby and joins the table (nlr)', joined, { sockets: rec.sockets, errors: rec.pageErrors.slice(-5) })) return;
  const table = joined.data[TABLE_ID];
  rec.step('nlr: the eleven chips, the ten limits, the ring, the JACKPOT rate', table
    && table.rob === '1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000'
    && String(table.mxa).split(',').length === 10 && String(table.s).split(',').length === 24 && table.j === '1:10',
  { rob: table?.rob, mxa: table?.mxa, s: table?.s, j: table?.j });
  if (!rec.step('the table is on screen: the ring, the ten boxes, the chips', await waitFor(page, () => {
    const t = window.__xg.table();
    return t.ring && t.boxes === 10 && t.chips.length > 0;
  }, null, JOIN_MS), await page.evaluate(() => window.__xg.table()))) return;
  rec.step('the harness hears the light (hook on RollerSymbols3985)', await page.evaluate(() => window.__xg.hookRoller()));
  // The client shows a new player its guide over the table: as the player does, closed.
  await waitFor(page, () => Boolean(window.__xg.component('PopupHelp3985')), null, 8_000);
  await page.evaluate(() => window.__xg.closePopups());
  await page.screenshot({ path: path.join(rec.dir, 'joined.png') });

  // ---- Round 1, from its betting phase.
  const betting = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1, rec.now(), ROUND_MS);
  if (!rec.step('round 1: bets open', betting)) return;
  const gn = betting.data.gn;
  const roundSince = rec.now();
  rec.step('a chip of 1K chosen on the table', await page.evaluate((c) => window.__xg.chooseChip(c), CHIP));
  if (!rec.step('five gates tapped: Tài, Xỉu, Chuông twice, BAR, Ngôi sao', await tapGates(page, ROUND_ONE))) return;
  const stakes = Object.fromEntries(ROUND_ONE.map(({ gate, taps }) => [gate, taps * CHIP]));
  const staked = Object.values(stakes).reduce((a, b) => a + b, 0);
  rec.step('every bet confirmed by the server, as the client holds them', await waitFor(page, (e) => {
    const mine = window.__xg.myStakes() ?? {};
    return Object.keys(e).every((gate) => mine[gate] === e[gate]);
  }, stakes, STEP_MS), await page.evaluate(() => window.__xg.myStakes()));
  rec.step('no bet refused', rec.heard('in', 'ep', roundSince).length === 0, rec.heard('in', 'ep', roundSince).map((m) => m.data));
  const sentBets = rec.heard('out', 'client-betting-request', roundSince);
  rec.step('the client sends no idx and no remains, a command id each', sentBets.length > 0 && sentBets.every((m) => m.data.idx === undefined && m.data.remains === undefined && (m.commandId || m.data.commandId)), sentBets.map((m) => m.data));
  const lastCbr = rec.heard('in', 'cbr', roundSince).at(-1);
  rec.step('cbr: hundredths on each gate, the total and the wallet whole', lastCbr && lastCbr.data.ttb === staked && lastCbr.data.mn === SIGNUP_GRANT - staked
    && Object.entries(stakes).every(([gate, amount]) => hundredths(lastCbr.data.pbd)[gate] === amount), lastCbr?.data);
  rec.step('the database took it', psql(`SELECT coalesce(sum(p.stake), 0) FROM game.xeng_round_player AS p WHERE p.player_id = ${playerId}`) === String(staked));
  // The wallet the player looks at: the ledger's outbox tells the bus, the host tells the socket (wallet-updated), the player's own item shows it.
  const afterBets = SIGNUP_GRANT - staked;
  rec.step('wallet-updated: the balance after the bets', await rec.next('in', 'wallet-updated', (d) => d.amount === afterBets, roundSince),
    rec.heard('in', 'wallet-updated', roundSince).map((m) => m.data.amount));
  rec.step('the player\'s own item shows it', await waitFor(page, (p) => window.__xg.myMoney(p.name) === p.amount, { name: player.displayName, amount: afterBets }, STEP_MS),
    await page.evaluate(() => window.__xg.items()));
  // Chat, at the least the player holds this round: the popup opens (ChatPopup3985.show), the line goes out (sendChat, the same floor) and the table tells it
  // back under the player's id (XengRoom.Tell). The client's own floor was 20K (cc-common BTConfig.ts:260) until patch Q8 made it any balance.
  const chatSince = rec.now();
  const opened = await page.evaluate(() => { const chat = window.__xg.anyComponent('ChatPopup3985'); if (!chat) return false; chat.show(); return true; });
  const said = opened && await page.evaluate(() => window.__xg.anyComponent('ChatPopup3985').sendChat('Tài'));
  const echoed = await rec.next('in', 'chat-message', (d) => String(d?.content ?? '') === `${playerId}:::Tài`, chatSince, STEP_MS);
  rec.step(`chat at a balance of ${afterBets}: the line goes out and the table tells it back`, said === true && echoed,
    { opened, said, toast: await page.evaluate(() => window.__xg.toast()) });
  await page.evaluate(() => window.__xg.closePopups());
  await shot(page, rec, 'bets');

  // The lock: nothing of the result. Then the light: the result, where it stands, and the client runs it there.
  const locked = await rec.next('in', 'tsu', (d) => d.gn === gn && phaseOf(d) === 2, roundSince, ROUND_MS);
  rec.step('the lock: no r, no p, no gwr', locked && locked.data.r === undefined && locked.data.p === undefined && locked.data.gwr === undefined, locked?.data);
  const before3 = rec.heard('in', 'tsu', roundSince).filter((m) => m.data.gn === gn && phaseOf(m.data) < 3);
  rec.step('no frame before phase 3 named the result', before3.every((m) => m.data.r === undefined) && rec.heard('in', 'cbr', roundSince).every((m) => m.data.r === undefined), before3.map((m) => m.data.cs));
  const lit = await rec.next('in', 'tsu', (d) => d.gn === gn && phaseOf(d) === 3, roundSince, ROUND_MS);
  if (!rec.step('phase 3 tells the result and where the light stands', lit && lit.data.r && lit.data.p >= 1, lit?.data)) return;
  const result = parseResult(lit.data.r);
  rec.step('the result is of the ring: a score 1–13, its side, 1 to 4 cells', result.score >= 1 && result.score <= 13 && result.side === (result.score <= 6 ? 20 : result.score === 7 ? 21 : 22)
    && result.cells.length >= 1 && result.cells.length <= 4 && result.cells.every((c) => c >= 1 && c <= 24), result);
  rec.step('the client runs the light to the cells it was told (RollerSymbols3985.startRoll)', await waitFor(page, (cells) => {
    const last = window.__xg.rolled.at(-1) || window.__xg.rested.at(-1);
    return Boolean(last && last.cells && last.cells.join(',') === cells.join(','));
  }, result.cells, 30_000), await page.evaluate(() => ({ rolled: window.__xg.rolled, rested: window.__xg.rested })));
  await sleep(2_000);
  await shot(page, rec, `light-${result.cells.join('-')}`);

  const pfe = await rec.next('in', 'pfe', (d) => d.gn === gn, roundSince, ROUND_MS);
  if (!rec.step('pfe comes, after the settlement', pfe)) return;
  const returns = returnsOf(stakes, result.score, result.cells);
  rec.step('pfe wam = what the harness computes from the stakes, the ring and the rules pages', pfe.data.wam === returns, { wam: pfe.data.wam, returns, result });
  const balance = SIGNUP_GRANT - staked + returns;
  rec.step('the balance in the database', psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`) === String(balance));
  const row = psql(`SELECT p.stake || ' ' || coalesce(p.returned, -1) || ' ' || r.score || ' ' || array_to_string(r.cells, ',') FROM game.xeng_round_player AS p JOIN game.xeng_round AS r ON r.id = p.round_id WHERE p.player_id = ${playerId} AND r.gn = ${Number(gn.slice(1))}`);
  rec.step('the round\'s row: stake, returned, score, cells', row === `${staked} ${returns} ${result.score} ${result.cells.join(',')}`, row);
  const finished = rec.heard('in', 'tsu', roundSince).find((m) => m.data.gn === gn && phaseOf(m.data) === 4);
  rec.step('phase 4 puts the round first on the history strip', finished && String(finished.data.rh).split(',')[0] === `${result.side}:${RING[result.cells[0] - 1]}`, finished?.data?.rh);
  // The payout's balance: from the bus or after the pfe, whichever comes first (a socket is told a balance once); nothing new when the round paid nothing.
  if (returns > 0) {
    rec.step('wallet-updated: the balance after the payout', await rec.next('in', 'wallet-updated', (d) => d.amount === balance, lit.atMs),
      rec.heard('in', 'wallet-updated', lit.atMs).map((m) => m.data.amount));
  }
  rec.step('the player\'s own item shows the balance after the payout', await waitFor(page, (p) => window.__xg.myMoney(p.name) === p.amount, { name: player.displayName, amount: balance }, STEP_MS),
    await page.evaluate(() => window.__xg.items()));
  await shot(page, rec, 'payouts');
  requireNoPanic(rec, 'round 1', roundSince);

  // The virtual table (E2E_VIRTUAL=1, step H): crowd names seated beside the player, the crowd's chips under "a" in the round's tbr, a guest talking at the table.
  if (process.env.E2E_VIRTUAL === '1') {
    const seated = rec.heard('in', 'tsu', roundSince).map((m) => m.data.ps).find((ps) => typeof ps === 'string');
    const seatIds = String(seated ?? '').split(',').map((seat) => seat.split(':')[0]).filter(Boolean);
    rec.step('the virtual table: seven seats, crowd names among them', seatIds.length === 7 && seatIds.some((id) => id !== playerId), seatIds);
    rec.step('the virtual table: the crowd\'s chips under "a"', rec.heard('in', 'tbr', roundSince).some((m) => (m.data.lbd ?? []).some((entry) => entry && 'a' in entry)));
    const guestLine = await rec.next('in', 'chat-message', (d) => !String(d?.content ?? '').startsWith(`${playerId}:::`), 0, 60_000);
    rec.step('the virtual table: a guest talks at the table', guestLine, null);
    await shot(page, rec, 'virtual-table');
  }

  // ---- Round 2: a lost network in the middle of the bets.
  const betting2 = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1 && d.gn !== gn, pfe.atMs, ROUND_MS);
  if (!rec.step('round 2: bets open', betting2)) return;
  await waitFor(page, () => { const s = window.__xg.component('BettingState3985'); return s && s.isRunning(); }, null, STEP_MS);
  rec.step('a bet of round 2', await tapGates(page, [ROUND_TWO]));
  await rec.next('in', 'cbr', null, betting2.atMs);
  await waitFor(page, (g) => (window.__xg.myStakes() ?? {})[g] === 2 * 1000, ROUND_TWO.gate, STEP_MS);
  const dropped = rec.now();
  rec.droppedAt = dropped;
  rec.step('the socket closed under the client', await page.evaluate(() => window.__xg.dropSocket()) >= 1);
  const mst = await rec.next('in', 'mst', null, dropped, 60_000);
  if (!rec.step('the client comes back by itself (glt -> mst)', mst)) return;
  const myRow = mst.data[playerId];
  rec.step('mst: its stake, no result yet', hundredths(myRow?.pbd)[ROUND_TWO.gate] === 2_000 && mst.data[TABLE_ID]?.r === undefined, { row: myRow, table: mst.data[TABLE_ID]?.cs });
  rec.step('the client holds its stake again', await waitFor(page, (g) => (window.__xg.myStakes() ?? {})[g] === 2 * 1000, ROUND_TWO.gate, STEP_MS), await page.evaluate(() => window.__xg.myStakes()));

  // The popups, while the round's bets last.
  for (const [name, open, pathname] of [
    ['History', 'openHistory', 'history/getUserHistory'],
    ['Top winners', 'openTop', 'action/3985/getTopWinnersInfo'],
    ['Players', 'openPlayers', 'action/3985/getTablePlayers'],
  ]) {
    const since = rec.now();
    await page.evaluate((o) => window.__xg[o](), open);
    let call = null;
    for (let i = 0; i < 100 && !call; i++) {
      call = rec.calls.find((c) => c.atMs >= since && c.path === `/cc30/${pathname}`);
      await sleep(100);
    }
    rec.step(`${name}: the popup asks ${pathname}, answered 200`, call?.status === 200, call);
    await sleep(1_000);
    await page.screenshot({ path: path.join(rec.dir, `popup-${name.replace(' ', '-').toLowerCase()}.png`) });
    await page.evaluate(() => window.__xg.closePopups());
    await sleep(400);
  }

  // The catch-up in phase 4: the table with its result, the row with the payouts.
  const pfe2 = await rec.next('in', 'pfe', (d) => d.gn === betting2.data.gn, dropped, ROUND_MS);
  rec.step('round 2 ends after the reconnection', pfe2, rec.heard('in', 'tsu', dropped).map((m) => m.data.cs));
  if (pfe2) {
    const dropped2 = rec.now();
    rec.droppedAt = dropped2;
    await page.evaluate(() => window.__xg.dropSocket());
    const mst2 = await rec.next('in', 'mst', null, dropped2, 60_000);
    rec.step('a catch-up in phase 4 has the result, the phase and the payouts', mst2 && mst2.data[TABLE_ID]?.r && phaseOf(mst2.data[playerId]) === 4 && mst2.data[playerId]?.wam === pfe2.data.wam,
      { table: mst2?.data?.[TABLE_ID], row: mst2?.data?.[playerId] });
  }

  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
  rec.step('the books reconcile: escrow of ended rounds is empty', psql('SELECT count(*) FROM game.xeng_round AS r JOIN ledger.account AS a ON a.kind = 65 AND a.owner_id = r.id WHERE r.status IN (3, 4) AND a.balance <> 0') === '0');
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `xeng-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `xeng${suffix}`, password: 'secret123', displayName: `xgs${suffix}` };
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  try {
    const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
    await context.addInitScript(pageHelpers);
    const page = await context.newPage();
    attach(context, page, rec);
    await run(page, rec, player);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    if (failed) await browser.contexts()[0]?.pages()[0]?.screenshot({ path: path.join(dir, 'at-failure.png') }).catch(() => {});
    await rec.save().catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
