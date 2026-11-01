#!/usr/bin/env node
// Acceptance harness for Roulette 3D (game 427, bundle cc30-roulette-3D-3959; docs/THIET-KE-ROULETTE.md §6, step F): the real web client, on a machine of its own, against a real
// game host and database started here: one player signs up, opens Roulette from the lobby (its own playGame) and plays the money path through the client's own components,
// never by screen coordinates: a chip on the table's holder, a gate through BettingState3959.onBettingBox, a cancel through clickToCancelBet.
//   Round 1: a bet on a gate of each of the ten groups, the whole of it cancelled, bets again on a few, the ball, the money.
//   Round 2: a bet, the socket closed under the client as a lost network closes it, the client back by itself with its stake (glt -> mst), and the four popups.
//   Round 3 (E2E_VIRTUAL=1, the virtual table and the jackpot on in the game host): an operator's ask pops the jackpot on 17: the ball, the Wealth God's gold, the title, the road's framed cell, the history popup.
// The verdict on the money is CORRECTNESS: what the round must give back is computed here from the stakes, the winning gates told and the ten odds alone, then held against what the
// client was told (pfe wam), the database (game.roulette_round_player) and the balance after. The wire is heard where the page sends and receives it (sicbo-frames.mjs: the
// same cc30). Contract: docs/HOP-DONG-ROULETTE.md.
//
// Environment:
//   E2E_CLIENT_ROOT     the web build to serve (e2e/roulette-local.mjs serves it and starts the hosts)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/roulette-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_VIRTUAL         1: the game host runs the virtual table and the jackpot (e2e/roulette-local.mjs sets them)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const ROULETTE = 427;
const TABLE_ID = '3959000001';
const TABLE_NAMESPACE = `/p-${TABLE_ID}`;
const SIGNUP_GRANT = 10_000_000;
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const ROUND_MS = 120_000;

// A gate of each group (GameDefine3959.ts MapGateInfo): straight, split, street, corner, line, column, dozen, red, odd, low. With the group's odds "1:N" (the win, the stake not counted).
const GROUPS = [
  { group: 1, gate: 18, odds: 35 }, { group: 2, gate: 39, odds: 17 }, { group: 3, gate: 99, odds: 11 }, { group: 4, gate: 115, odds: 8 }, { group: 5, gate: 138, odds: 5 },
  { group: 6, gate: 149, odds: 2 }, { group: 7, gate: 152, odds: 2 }, { group: 8, gate: 155, odds: 1 }, { group: 9, gate: 157, odds: 1 }, { group: 10, gate: 159, odds: 1 },
];
const GATES_OF_GROUP = (id) => (id <= 37 ? 35 : id <= 98 ? 17 : id <= 113 ? 11 : id <= 137 ? 8 : id <= 148 ? 5 : id <= 154 ? 2 : 1);
const CHIP = 1_000;
const AGAIN = [{ gate: 155, taps: 3 }, { gate: 158, taps: 2 }, { gate: 18, taps: 1 }];
const SECOND_ROUND = { gate: 156, taps: 2 };
const VIRTUAL = process.env.E2E_VIRTUAL === '1';

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const phaseOf = (data) => Number(String(data?.cs ?? '').split(':')[0]);
const thousands = (text) => Object.fromEntries(String(text ?? '').split(',').filter(Boolean).map((pair) => {
  const [gate, amount] = pair.split(':');
  return [gate, Number(amount) * 1000];
}));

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
  window.__rl = {
    fired: [],
    panics: 0,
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
    director() { return this.anyComponent('GameDirector3959'); },
    table() {
      const compo = this.component('CompoBet3959');
      const holder = this.component('ChipHolder3959') || this.component('BTChipHolder');
      const manager = this.anyComponent('TableManager3959');
      const state = this.anyComponent('BettingState3959');
      return {
        scene: window.cc && cc.director.getScene() ? cc.director.getScene().name : null,
        boxes: compo && compo.listBetBoxes ? compo.listBetBoxes.length : 0,
        chips: holder && Array.isArray(holder.chipsArr) ? holder.chipsArr.map((node) => Number(node.chipValue)) : [],
        wheel: Boolean(manager),
        running: Boolean(state && state.isRunning && state.isRunning()),
        ballPhase: manager ? manager.phase : null,
        ball: manager && manager.ball ? manager.ball.active : null,
      };
    },
    hookWheel() {
      const cls = this.cls('TableManager3959');
      if (!cls) return false;
      const fire = cls.prototype.fire;
      const self = this;
      cls.prototype.fire = function (number, shot) {
        self.fired.push(number);
        return fire.call(this, number, shot);
      };
      return true;
    },
    chooseChip(value) {
      const holder = this.component('ChipHolder3959') || this.component('BTChipHolder');
      const node = holder && Array.isArray(holder.chipsArr) ? holder.chipsArr.find((n) => Number(n.chipValue) === value) : null;
      if (!node) return false;
      holder.activeItem(node.id);
      return Number(holder.getDataStore().getCurrentChipInfo().chipValue) === value;
    },
    tap(gate) {
      const state = this.component('BettingState3959');
      if (!state || !state.isRunning() || state._enableBettingBox !== true) return false;
      state.onBettingBox(gate);
      return true;
    },
    // What the client means to hold on a gate: confirmed and on its way (BetWriter3959.makeScriptSelfBetting).
    meant(gate) {
      const writer = this.director() && this.director().getTableData().betWriter;
      return writer ? writer.predictMapTotalAmountByGateOfCtxPlayer[gate] ?? 0 : 0;
    },
    canCancel() {
      const data = this.director() && this.director().getTableData();
      return Boolean(data && data.canCancelBet() && data.canActionCancelBet() && !data.getIsWaitingCancelBet());
    },
    cancel() {
      const state = this.component('BettingState3959');
      if (!state) return false;
      state.clickToCancelBet();
      return true;
    },
    wallet() {
      const store = this.director() && this.director().getDataStore();
      return store && store.getCurrentWallet ? store.getCurrentWallet() : null;
    },
    myStakes() {
      const writer = this.director() && this.director().getTableData().betWriter;
      return writer ? { ...writer.mapTotalAmountByGateOfCtxPlayer } : null;
    },
    tableMoney() {
      const writer = this.director() && this.director().getTableData().betWriter;
      return writer ? { ...writer.mapTotalAmountByGates } : null;
    },
    // What the client read from gg (GameWriter3959.ts:83: betWriter.updateMapMaxBet): one limit for each gate of its table.
    limits() { const writer = this.director() && this.director().getTableData().betWriter; return writer ? writer._mapMaxBet ?? {} : {}; },
    async openHistory() {
      const menu = this.anyComponent('MenuOptions3959');
      if (!menu || !menu.btnMenu || !menu.btnHistory) return false;
      menu.btnMenu.emit('click', menu.btnMenu);
      await new Promise((resolve) => setTimeout(resolve, 600));
      menu.btnHistory.emit('click', menu.btnHistory);
      return true;
    },
    openStatistics() { this.director().showAnalyticPopup(); return true; },
    openTop() { this.director().fireEvent('SHOW_TOP_WINNERS'); return true; },
    // What the button by the seats calls (GameDirector3959.ts:725-726, clickShowPopupListUser).
    openPlayers() { this.director().popupListUserComp.show(); return true; },
    openJackpotHistory() { this.director().fireEvent('SHOW_JP_HISTORY_POPUP'); return true; },
    popupOn(name) { return Boolean(this.component(name)); },
    closePopups() {
      for (const name of ['PopupHistory3959', 'PopupAnalytic3959', 'PopupTopWinner3959', 'PopupListUser3959', 'PopupHelp3959']) {
        const popup = this.component(name);
        if (popup && name === 'PopupHelp3959') popup.node.active = false;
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
    if (m.type() === 'error' && !text.includes('Failed to load resource')) rec.pageErrors.push({ atMs: rec.now(), text: `console: ${text}`.slice(0, 600) });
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

// As a person taps, each tap seen to land: the client drops a tap that comes while it is not ready, and at the frame rate of a machine with no GPU that is often. Once the table is
// ready for it; again if the client did not take it. Never more than the plan: a tap taken is never repeated.
async function tapGates(page, plan) {
  for (const { gate, taps } of plan) {
    for (let i = 0; i < taps; i++) {
      const before = await page.evaluate((g) => window.__rl.meant(g), gate);
      let taken = false;
      for (let attempt = 0; attempt < 8 && !taken; attempt++) {
        await waitFor(page, () => {
          const state = window.__rl.component('BettingState3959');
          return Boolean(state && state._enableBettingBox === true);
        }, null, STEP_MS);
        await page.evaluate((g) => window.__rl.tap(g), gate);
        taken = await waitFor(page, ({ g, was }) => window.__rl.meant(g) > was, { g: gate, was: before }, 1_000);
      }

      if (!taken) return false;
    }
  }
  return true;
}

function requireNoPanic(rec, label, since) {
  return rec.step(`${label}: no catch-up the test did not cause (glt)`, rec.heard('out', 'glt', since).length === 0, rec.heard('out', 'glt', since).map((m) => m.atMs));
}

// A picture of the table as a player has it: the guide the client shows a new player closed first.
async function shot(page, rec, name) {
  await page.evaluate(() => {
    const help = window.__rl.component('PopupHelp3959');
    if (help) help.node.active = false;
  });
  await page.screenshot({ path: path.join(rec.dir, `${name}.png`) });
}

async function waitForPhase(rec, phase, gnNot, timeoutMs = ROUND_MS) {
  return rec.next('in', 'tsu', (d) => phaseOf(d) === phase && d.gn !== gnNot, rec.now(), timeoutMs);
}

async function run(page, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__rl && window.__rl.lobbyState();
    const popups = window.__rl && window.__rl.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;

  await page.evaluate(() => {
    const lobby = window.__rl.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__rl.component('RegisterPopup')), null, STEP_MS))) return;
  await page.evaluate((p) => {
    const r = window.__rl.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => {
    const s = window.__rl.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => [window.__rl.lobbyState(), window.__rl.toast()]))) return;
  const playerId = psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`);

  await page.evaluate((gid) => window.__rl.lobby().playGame(gid), ROULETTE);
  const joined = await rec.next('in', 'nlr', null, 0, JOIN_MS);
  if (!rec.step('Roulette opens from the lobby and joins the table (nlr)', joined, { sockets: rec.sockets, errors: rec.pageErrors.slice(-5) })) return;
  const table = joined.data[TABLE_ID];
  rec.step('nlr: the ten groups, the ten chips in thousands', table.gg === '1:35:50,2:17:100,3:11:150,4:8:200,5:5:300,6:2:500,7:2:500,8:1:1000,9:1:1000,10:1:1000' && table.rob === '1,5,10,50,100,500,1000,5000,10000,50000', { gg: table.gg, rob: table.rob });
  if (!rec.step('the table is on screen: 3D wheel, gates, chips', await waitFor(page, () => {
    const t = window.__rl.table();
    return t.wheel && t.boxes > 0 && t.chips.length === 10;
  }, null, JOIN_MS), await page.evaluate(() => window.__rl.table()))) return;
  rec.step('the client built its 157 gates from gg, each with its limit in millions', await page.evaluate(() => {
    const limits = window.__rl.limits();
    return Object.keys(limits).length === 157 && limits[18] === 50_000_000 && limits[155] === 1_000_000_000;
  }), await page.evaluate(() => {
    const limits = window.__rl.limits();
    return [Object.keys(limits).length, limits[18], limits[155]];
  }));
  rec.step('the harness hears the wheel (hook on TableManager3959.fire)', await page.evaluate(() => window.__rl.hookWheel()));
  // The client shows a new player its guide over the table ("Không hiện lại"): as the player does, closed.
  await waitFor(page, () => Boolean(window.__rl.component('PopupHelp3959')), null, 8_000);
  await page.evaluate(() => window.__rl.closePopups());
  await page.screenshot({ path: path.join(rec.dir, 'joined.png') });

  // ---- Round 1, from its betting phase.
  const betting = await waitForPhase(rec, 1, null);
  if (!rec.step('round 1: bets open', betting)) return;
  const gn = betting.data.gn;
  const roundSince = rec.now();
  rec.step('a chip of 1K chosen on the table', await page.evaluate((c) => window.__rl.chooseChip(c), CHIP));
  if (!rec.step('a gate of each of the ten groups tapped', await tapGates(page, GROUPS.map(({ gate }) => ({ gate, taps: 1 }))))) return;
  const allIn = await waitFor(page, (n) => Object.values(window.__rl.myStakes() ?? {}).filter((a) => a > 0).length === n, GROUPS.length, STEP_MS);
  rec.step('every one of the ten confirmed by the server, as the client holds them', allIn, await page.evaluate(() => window.__rl.myStakes()));
  rec.step('no bet refused', rec.heard('in', 'ep', roundSince).length === 0, rec.heard('in', 'ep', roundSince).map((m) => m.data));
  const lastCbr = rec.heard('in', 'cbr', roundSince).at(-1);
  const staked = GROUPS.length * CHIP;
  rec.step('cbr: thousands on each gate, the total and the wallet whole', lastCbr && lastCbr.data.ttb === staked && lastCbr.data.mn === SIGNUP_GRANT - staked && Object.keys(thousands(lastCbr.data.pbd)).length === GROUPS.length, lastCbr?.data);
  rec.step('the database took it', psql(`SELECT coalesce(sum(p.stake), 0) FROM game.roulette_round_player AS p WHERE p.player_id = ${playerId}`) === String(staked));
  await shot(page, rec, 'bets');

  // The cancel: the client's own button.
  await waitFor(page, () => window.__rl.canCancel(), null, STEP_MS);
  const cancelSince = rec.now();
  rec.step('the cancel is the client\'s to send', await page.evaluate(() => window.__rl.canCancel() && window.__rl.cancel()));
  const sent = await rec.next('out', 'cancel-bet', null, cancelSince);
  const cbs = await rec.next('in', 'cbs', null, cancelSince);
  if (!rec.step('cancel-bet -> cbs under its command, with all ten back', sent && cbs && (cbs.data.cId === sent.commandId || cbs.data.cId === sent.data?.commandId) && Object.keys(thousands(cbs.data.cbd)).length === GROUPS.length && cbs.data.ttb === 0, { sent: sent?.data, cbs: cbs?.data })) return;
  const cleared = await waitFor(page, () => Object.values(window.__rl.myStakes() ?? {}).every((a) => !a), null, STEP_MS);
  rec.step('the client took its stakes back', cleared, await page.evaluate(() => window.__rl.myStakes()));
  rec.step('the money is back: the database', psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`) === String(SIGNUP_GRANT));
  if (VIRTUAL) {
    // The crowd's money stays on the table: what the database holds of the wallets' is what went to nothing.
    rec.step('the gates of the wallets are at zero in the database', psql(`SELECT coalesce(sum(g.stake), -1) FROM game.roulette_round_gate AS g JOIN game.roulette_round AS r ON r.id = g.round_id WHERE r.gn = ${gn.slice(1)}`) === '0');
  } else {
    const zeroed = await rec.next('in', 'tbr', (d) => thousands(d.tbd)['155'] === 0, cancelSince);
    rec.step('the table hears the gates at zero (tbr "155:0"), and the client shows nothing on them', zeroed && await waitFor(page, () => !(window.__rl.tableMoney() ?? {})['155'], null, STEP_MS), zeroed?.data);
  }

  rec.step('no toast of a failed cancel', (await page.evaluate(() => window.__rl.toast())) !== 'Huỷ cược thất bại', await page.evaluate(() => window.__rl.toast()));
  await sleep(700);
  await shot(page, rec, 'cancelled');

  // Bets again, in the same round: from nothing, the client numbering on.
  const againSince = rec.now();
  if (!rec.step('bets again in the same round', await tapGates(page, AGAIN))) return;
  const expected = Object.fromEntries(AGAIN.map(({ gate, taps }) => [gate, taps * CHIP]));
  const total = AGAIN.reduce((sum, { taps }) => sum + (taps * CHIP), 0);
  rec.step('the second bets confirmed from nothing, the client as the server', await waitFor(page, (e) => {
    const mine = window.__rl.myStakes() ?? {};
    return Object.keys(e).every((gate) => mine[gate] === e[gate]) && Object.values(mine).filter((a) => a > 0).length === Object.keys(e).length;
  }, expected, STEP_MS), await page.evaluate(() => window.__rl.myStakes()));
  rec.step('no bet refused after the cancel', rec.heard('in', 'ep', againSince).length === 0, rec.heard('in', 'ep', againSince).map((m) => m.data));
  const idxs = rec.heard('out', 'client-betting-request', roundSince).map((m) => m.data.idx);
  rec.step('the client numbered on (idx increasing across the cancel)', idxs.every((idx, i) => i === 0 || idx > idxs[i - 1]), idxs);

  // The lock, then the ball.
  const locked = await rec.next('in', 'tsu', (d) => d.gn === gn && phaseOf(d) === 2, rec.now(), ROUND_MS);
  rec.step('the lock: no number on it', locked && locked.data.dr === undefined && locked.data.gwr === undefined, locked?.data);
  const pfe = await rec.next('in', 'pfe', (d) => d.gn === gn, roundSince, ROUND_MS);
  if (!rec.step('pfe comes, after the settlement', pfe)) return;
  const number = pfe.data.dr;
  const winning = String(pfe.data.gwr).split(',').map(Number);
  rec.step('dr is a number of the wheel, its straight among the winning gates', number >= 0 && number <= 36 && winning.includes(number + 1), pfe.data);
  const returns = AGAIN.reduce((sum, { gate, taps }) => sum + (winning.includes(gate) ? taps * CHIP * (GATES_OF_GROUP(gate) + 1) : 0), 0);
  rec.step('pfe wam = what the harness computes from the stakes and the winning gates', pfe.data.wam === returns, { wam: pfe.data.wam, returns, number });
  const balance = SIGNUP_GRANT - total + returns;
  rec.step('pfe mn = the wallet after the settlement', pfe.data.mn === balance, pfe.data.mn);
  rec.step('the balance in the database', psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`) === String(balance));
  const row = psql(`SELECT p.stake || ' ' || p.cancelled || ' ' || coalesce(p.returned, -1) || ' ' || r.result FROM game.roulette_round_player AS p JOIN game.roulette_round AS r ON r.id = p.round_id WHERE p.player_id = ${playerId} AND r.gn = ${gn.slice(1)}`);
  rec.step('the round\'s row: stake, cancelled, returned, number', row === `${total} ${staked} ${returns} ${number}`, row);
  rec.step('the money of the cancelled gates was not paid', (pfe.data.pbr ?? '').split(',').filter(Boolean).every((pair) => Object.keys(expected).includes(pair.split(':')[0])), pfe.data.pbr);
  const fired = await waitFor(page, (n) => window.__rl.fired.at(-1) === n, number, 60_000);
  rec.step('the client throws the ball at the number it was told (TableManager3959.fire)', fired, await page.evaluate(() => window.__rl.fired));
  await waitFor(page, () => window.__rl.table().ballPhase === 2, null, 30_000);
  await shot(page, rec, `ball-on-${number}`);
  requireNoPanic(rec, 'round 1', roundSince);

  // ---- Round 2: a lost network in the middle of the bets.
  const start2 = await rec.next('in', 'tsu', (d) => phaseOf(d) === 0 && d.gn !== gn, rec.now(), ROUND_MS);
  rec.step('round 2 opens with the last number first on the road', start2 && String(start2.data.rh).split(',')[0].split(':')[0] === String(number), start2?.data?.rh);
  const betting2 = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1 && d.gn !== gn, rec.now(), ROUND_MS);
  if (!rec.step('round 2: bets open', betting2)) return;
  await waitFor(page, () => { const s = window.__rl.component('BettingState3959'); return s && s.isRunning(); }, null, STEP_MS);
  rec.step('a bet of round 2', await tapGates(page, [SECOND_ROUND]));
  await rec.next('in', 'cbr', null, betting2.atMs);
  await waitFor(page, (g) => (window.__rl.myStakes() ?? {})[g] === 2 * 1000, SECOND_ROUND.gate, STEP_MS);
  const dropped = rec.now();
  rec.step('the socket closed under the client', await page.evaluate(() => window.__rl.dropSocket()) >= 1);
  const mst = await rec.next('in', 'mst', null, dropped, 60_000);
  if (!rec.step('the client comes back by itself (glt -> mst)', mst)) return;
  const myRow = mst.data[playerId];
  rec.step('mst: its stake, no number yet', thousands(myRow?.pbd)[SECOND_ROUND.gate] === 2_000 && myRow?.dr === undefined, myRow);
  rec.step('the client holds its stake again', await waitFor(page, (g) => (window.__rl.myStakes() ?? {})[g] === 2 * 1000, SECOND_ROUND.gate, STEP_MS), await page.evaluate(() => window.__rl.myStakes()));

  // The popups, while the round's bets last.
  const opened = [
    ['History', 'openHistory', 'history/getUserHistory'],
    ['Statistics', 'openStatistics', 'history/getStatisticHistoryFull'],
    ['Top winners', 'openTop', 'action/3959/getTopWinnersInfo'],
    ['Players', 'openPlayers', 'action/3959/getTablePlayers'],
  ];
  for (const [name, open, pathname] of opened) {
    const since = rec.now();
    await page.evaluate((o) => window.__rl[o](), open);
    let call = null;
    for (let i = 0; i < 100 && !call; i++) {
      call = rec.calls.find((c) => c.atMs >= since && c.path === `/cc30/${pathname}`);
      await sleep(100);
    }
    rec.step(`${name}: the popup asks ${pathname}, answered 200`, call?.status === 200, call);
    await sleep(1_000);
    await page.screenshot({ path: path.join(rec.dir, `popup-${name.replace(' ', '-').toLowerCase()}.png`) });
    await page.evaluate(() => window.__rl.closePopups());
    await sleep(400);
  }

  // The catch-up in phase 4: the row with its number, the ball thrown again.
  const pfe2 = await rec.next('in', 'pfe', (d) => d.gn === betting2.data.gn, dropped, ROUND_MS);
  rec.step('round 2 ends after the reconnection', pfe2, rec.heard('in', 'tsu', dropped).map((m) => m.data.cs));
  if (pfe2) {
    const dropped2 = rec.now();
    await page.evaluate(() => window.__rl.dropSocket());
    const mst2 = await rec.next('in', 'mst', null, dropped2, 60_000);
    rec.step('a catch-up in phase 4 has the number and the phase', mst2 && mst2.data[playerId]?.dr === pfe2.data.dr && phaseOf(mst2.data[playerId]) === 4, mst2?.data?.[playerId]);
  }

  if (VIRTUAL) await jackpotRound(page, rec, pfe2?.data?.gn);

  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
  rec.step('the books reconcile: escrow of ended rounds is empty', psql('SELECT count(*) FROM game.roulette_round AS r JOIN ledger.account AS a ON a.kind = 60 AND a.owner_id = r.id WHERE r.status IN (3, 4) AND a.balance <> 0') === '0');
}

// The virtual table on screen and the jackpot popped by an operator, as the worker's jackpot-pop asks it: on 17, in a round the player holds nothing on it.
async function jackpotRound(page, rec, lastGn) {
  const betting = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1 && d.gn !== lastGn, rec.now(), ROUND_MS);
  if (!rec.step('round 3: bets open, the table at its count', betting && betting.data.cp > 7, betting?.data?.cp)) return;
  const answer = psql("SELECT game.admin_ask_roulette_jackpot(427::smallint, 18::smallint, 'admin:e2e', NULL)::text");
  rec.step('the operator asks the jackpot on 17', answer.includes('"id"'), answer);
  await sleep(6_000);
  rec.step('the table shows the crowd\'s chips', rec.heard('in', 'tbr', betting.atMs).some((m) => (m.data.lbd ?? []).some((entry) => entry.a)), rec.heard('in', 'tbr', betting.atMs).length);
  await shot(page, rec, 'virtual-table');
  const pfe = await rec.next('in', 'pfe', (d) => d.gn === betting.data.gn, betting.atMs, ROUND_MS);
  if (!rec.step('the round pops: the ball on 17, the gold on it, the title', pfe && pfe.data.dr === 17 && pfe.data.nw === '17' && pfe.data.jp > 0 && pfe.data.jaw === 50_000_000, pfe?.data)) return;
  rec.step('the client throws the ball at it', await waitFor(page, () => window.__rl.fired.at(-1) === 17, null, 60_000), await page.evaluate(() => window.__rl.fired));
  await sleep(4_000);
  await shot(page, rec, 'wealth-god');
  await waitFor(page, () => window.__rl.table().ballPhase === 2, null, 30_000);
  await sleep(3_000);
  await shot(page, rec, 'jackpot-on-17');
  const next = await rec.next('in', 'tsu', (d) => phaseOf(d) === 0 && d.gn !== betting.data.gn, rec.now(), ROUND_MS);
  rec.step('the next round: the road\'s cell framed, the meter at its seed', next && String(next.data.rh).startsWith('17:5:1') && next.data.ja === 50_000_000, next && { rh: next.data.rh, ja: next.data.ja });
  const since = rec.now();
  await page.evaluate(() => window.__rl.openJackpotHistory());
  let call = null;
  for (let i = 0; i < 100 && !call; i++) {
    call = rec.calls.find((c) => c.atMs >= since && c.path === '/cc30/jackpothistory/rng');
    await sleep(100);
  }
  rec.step('the jackpot\'s history popup asks, answered 200', call?.status === 200, call);
  await sleep(1_500);
  await shot(page, rec, 'jackpot-history');
  rec.step('no 5xx after it', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error after it', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `roulette-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `roul${suffix}`, password: 'secret123', displayName: `rls${suffix}` };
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
