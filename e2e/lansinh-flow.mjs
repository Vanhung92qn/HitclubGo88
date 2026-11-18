#!/usr/bin/env node
// Acceptance harness for Lân Sinh Phú Quý (game 330, bundle cc30-lan-sinhphu-quy-9738, service "9738"; docs/THIET-KE-SLOT-CC30-WAYS.md §7.2, step LJ): the real web client, on a
// machine of its own, against a real game host, worker and database started here (e2e/lansinh-local.mjs). One player signs up, opens Lân Sinh from the lobby and plays through the
// client's own components, never by screen coordinates (SlotButton9738.spinClick; BonusTable9738.autoClick — the client's own auto-open of Lì Xì, which then opens the rest by
// itself); the client plays its free spins by itself, as it does for a person.
//   Join     the ten bets keyed 1 to 9 and "a", the big wins and every level's Lân (ed), the 40 jackpots.
//   Spin 1   drawn: frames, the session's row, the ledger and the client agree.
//   Spin 2   ordered: Lì Xì won with the MAJOR — the envelopes opened, the pool and its two extras, the jackpot's panel tapped, the pool back at its seed.
//   Spin 3   ordered: Lì Xì won with the MINI, and the network dies as the client's first pick goes out: back on a new socket, the pick played once, Lì Xì to its end.
//   Spin 4   ordered: twelve free spins — the Scatter run of four, the client spins them out.
//   Rejoin   back in the lobby and in again: the Lân of "10" told (ed amc) as the database keeps it, and the client keeps its level.
// After every session: its frames one version on each, the session's row, its steps, the wallet in the ledger, the balance pushed (wallet-updated) and shown by the client.
// Contract: docs/HOP-DONG-SLOT-CC30-WAYS.md §2.
//
// Environment: as e2e/ongdo-flow.mjs (BASE_URL, E2E_PG, E2E_ARTIFACTS_DIR, E2E_CHROME, E2E_SIGNUP_GRANT). The admin page is not driven here (the orders are laid as the
// admin host's function lays them, in the database: game.cc30_slot_force); Cc30SlotAdminTests holds the page's orders to the rules.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const GAME = 330;
const SERVICE = '9738';
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const SESSION_MS = 300_000;
// The client's default bet (Config9738: DEFAULT_BET "1", EXTRA_BETS {0: 1}): a coin of 50, 1,000 a spin.
const BET_ID = '10';
const TOTAL_BET = 1_000;
const COIN = 50;
const TIERS = ['MINI', 'MINOR', 'MAJOR', 'GRAND'];
// The pools of "10": seeds of 1,000 · 2,000 · 10,000 · 20,000 coins; an envelope's extra 50 · 100 · 250 · 500 coins.
const SEED = { MINI: 50_000, MINOR: 100_000, MAJOR: 500_000, GRAND: 1_000_000 };
const EXTRA = { MINI: 50, MINOR: 100, MAJOR: 250, GRAND: 500 };
// Lân Sinh's orders (Games.Slots.LanSinh.LanSinhOrders).
const ORDER = { Envelopes: 1, FreeSpins8: 2, FreeSpins12: 3, FreeSpins20: 4, Nothing: 5 };

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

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
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 700)}`}`);
    return Boolean(ok);
  }

  heard(direction, ev, since = 0) { return this.messages.filter((m) => m.direction === direction && m.ev === ev && m.atMs >= since); }

  async next(direction, ev, test, since, timeoutMs = STEP_MS) {
    const until = Date.now() + timeoutMs;
    while (Date.now() < until) {
      const found = this.heard(direction, ev, since).find((m) => !test || test(m.data, m));
      if (found) return found;
      await sleep(50);
    }
    return null;
  }

  async call(pathname, since, timeoutMs = STEP_MS) {
    const until = Date.now() + timeoutMs;
    while (Date.now() < until) {
      const found = this.calls.find((c) => c.atMs >= since && c.path === pathname && c.body !== undefined);
      if (found) return found;
      await sleep(100);
    }
    return this.calls.find((c) => c.atMs >= since && c.path === pathname) ?? null;
  }

  async save() {
    await fs.mkdir(this.dir, { recursive: true });
    const hide = (key, value) => (key === 'token' || key === 'tkn' ? '(token)' : value);
    await fs.writeFile(path.join(this.dir, 'steps.json'), JSON.stringify(this.steps, null, 1));
    await fs.writeFile(path.join(this.dir, 'messages.json'), JSON.stringify(this.messages.map((m) => ({ ...m, data: m.ev === 'update-token' ? '(token)' : m.data })), hide, 0));
    await fs.writeFile(path.join(this.dir, 'calls.json'), JSON.stringify(this.calls, hide, 1));
    await fs.writeFile(path.join(this.dir, 'errors.json'), JSON.stringify({ page: this.pageErrors, http: this.httpErrors, notFound: this.notFound }, null, 1));
  }
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

// The page's own helpers, on the client's components.
function pageHelpers() {
  const RealWebSocket = window.WebSocket;
  const sockets = [];
  // A socket that can go deaf: armed, the next binary frame it sends (a request's attachment) is its last — nothing it receives after it reaches the client, and it
  // closes. The client has sent a request and heard nothing, not even the ack: a network lost at the worst moment.
  function Tracked(url, protocols) {
    const socket = protocols === undefined ? new RealWebSocket(url) : new RealWebSocket(url, protocols);
    sockets.push(socket);
    let handler = null;
    Object.defineProperty(socket, 'onmessage', { configurable: true, get() { return handler; }, set(fn) { handler = fn; } });
    RealWebSocket.prototype.addEventListener.call(socket, 'message', (event) => {
      if (socket.__deaf) return;
      if (handler) handler.call(socket, event);
    });
    const send = RealWebSocket.prototype.send;
    socket.send = function (data) {
      const sent = send.call(socket, data);
      if (socket.__armed && typeof data !== 'string') {
        socket.__armed = false;
        socket.__deaf = true;
        window.__nt.deafAt = Date.now();
        setTimeout(() => socket.close(), 300);
      }
      return sent;
    };
    return socket;
  }
  Tracked.prototype = RealWebSocket.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) Tracked[name] = RealWebSocket[name];
  window.WebSocket = Tracked;
  const gameSockets = () => sockets.filter((s) => s.readyState === RealWebSocket.OPEN && new URL(s.url, location.href).pathname === '/socket.io/');
  window.__nt = {
    deafAt: null,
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
      return {
        ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null,
        scene: window.cc && cc.director.getScene() ? cc.director.getScene().name : null,
      };
    },
    armDeafDrop() { const open = gameSockets(); open.forEach((s) => { s.__armed = true; }); return open.length; },
    main() { return this.anyComponent('Director9738'); },
    gui() { return this.anyComponent('UIManager9738'); },
    normal() { return this.anyComponent('MainGameDirector9738'); },
    button() { return this.anyComponent('SlotButton9738'); },
    state() {
      const main = this.main();
      const gui = this.gui();
      const normal = this.normal();
      const button = this.button();
      const store = main && main.dataStore;
      return {
        // The bundle's loading screen (Loading9738) is gone once the game is in.
        joined: Boolean(button) && Boolean(store) && !this.component('Loading9738'),
        mode: store ? store.currentGameMode : null,
        trial: Boolean(store && store.isTrialMode),
        canSpin: Boolean(normal && normal.fsm && normal.fsm.can('actionTrigger') && !normal.isSpinning),
        finished: store && store.playSession ? store.playSession.isFinished : null,
        betKey: store && store.betData ? String(store.betData.betKey) : null,
        totalBet: store ? store.getTotalBet() : null,
        dialog: Boolean(gui && gui.isDisplayDialog && gui.isDisplayDialog()),
      };
    },
    ready() {
      const s = this.state();
      return s.joined && s.mode === 0 && s.canSpin && s.finished !== false && !s.dialog;
    },
    spin() {
      if (!this.ready()) return false;
      this.button().spinClick();
      return true;
    },
    // Lì Xì's board: its first envelope opened as the client's own auto-open does (MiniTable.autoClick; it opens the rest by itself, half a second apart).
    pick() {
      const main = this.main();
      const gui = this.gui();
      const table = this.component('BonusTable9738');
      const director = this.anyComponent('BonusDirector9738');
      if (!main || !table || !director || director.isWaitingResult || (gui && gui.isShowingCutScene(9)) || main.dataStore.currentGameMode !== 2) return false;
      if (!(main.dataStore.playSession.bonusGame > 0)) return false;
      table.autoClick();
      return true;
    },
    // The Lân's level the client keeps of a bet id (DataStore9738.getDataJPLevel).
    lion(betId) { const main = this.main(); return main && main.dataStore ? main.dataStore.getDataJPLevel(betId) : null; },
    // The balance the player looks at: the wallet's shown number of the normal wallet (Wallet.updateWallet: displayValues[NORMAL = 1]).
    wallet() { const w = this.anyComponent('Wallet'); return w && w.displayValues ? w.displayValues[1] ?? null : null; },
    // The jackpot's panel counts the pop up and waits for the player's tap to collect it — by itself only in auto-spin (JackpotWin.ts startUpdateWinAmount, onClick).
    jackpotShown() { return Boolean(this.component('JackpotWin9738')); },
    tapJackpot() {
      const panel = this.component('JackpotWin9738');
      if (!panel || !panel.isUpdating || !panel.skippable || panel.speedUp) return false;
      panel.onClick();
      return true;
    },
    backToLobby() { cc.director.emit('INTEGRATION_BACK_TO_LOBBY'); return true; },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
  };
}

function attach(page, rec) {
  page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600), stack: String(e.stack ?? '').slice(0, 1_500) }));
  page.on('console', (m) => {
    const text = m.text();
    // The harness closes the client's socket itself (a lost network): the client's sends in flight then meet a closed socket, and say so. That line, in the seconds
    // after a drop the harness made, is the harness's doing; any other error, or that one at another time, is the client's.
    const ofTheDrop = text.includes('WebSocket is already in CLOSING or CLOSED state') && rec.droppedAt !== undefined && rec.now() - rec.droppedAt < 8_000;
    if (m.type() === 'error' && !text.includes('Failed to load resource') && !ofTheDrop) rec.pageErrors.push({ atMs: rec.now(), text: `console: ${text}`.slice(0, 600) });
  });
  page.on('response', async (response) => {
    const url = new URL(response.url());
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: url.pathname, status: response.status() });
    if (response.status() === 404) rec.notFound.push(url.pathname);
    if (url.pathname.startsWith('/cc30/')) {
      const call = { atMs: rec.now(), path: url.pathname, query: Object.fromEntries(url.searchParams), status: response.status() };
      rec.calls.push(call);
      try {
        call.body = await response.json();
      } catch {
        call.body = null;
      }
    }
  });
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    if (url.pathname !== '/socket.io/') return;
    rec.sockets++;
    const socket = rec.sockets;
    const decoder = createCc30Decoder();
    const hear = (direction) => (frame) => {
      for (const decoded of decoder.push(direction, frame.payload)) {
        if (decoded.kind !== 'error') rec.messages.push({ atMs: rec.now(), socket, ...decoded });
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

async function shot(page, rec, name) {
  await page.screenshot({ path: path.join(rec.dir, `${name}.png`) }).catch(() => {});
}

const stepFrames = (rec) => rec.messages.filter((m) => m.direction === 'in' && (m.ev === 'state-updated' || m.ev === 'state-pushed') && m.data && typeof m.data === 'object' && !Array.isArray(m.data));

// The client back in the normal game, idle — a jackpot's panel collected with a tap on the way, as a person does.
async function clientIdle(page, rec, timeoutMs) {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    if (await page.evaluate(() => window.__nt.ready())) return true;
    if (await page.evaluate(() => window.__nt.tapJackpot())) rec.taps = (rec.taps ?? 0) + 1;
    await sleep(500);
  }
  return false;
}

// A spin as a person makes it: the button, once the client is ready for it; another tap only if the first sent nothing.
async function spin(page, rec, request = 'ng') {
  for (let attempt = 0; attempt < 6; attempt++) {
    if (!await clientIdle(page, rec, 60_000)) return null;
    const since = rec.now();
    await page.evaluate(() => window.__nt.spin());
    const sent = await rec.next('out', request, null, since, 3_000);
    if (sent) return sent;
  }
  return null;
}

/**
 * Plays a session to its end as a person does: Lì Xì's board opened (its first envelope: the client opens the rest itself), the free spins let run. plan.onFrame(frame,
 * frames) runs as each new step is heard. Returns the session's frames, one per version.
 */
async function playOut(page, rec, first, plan = {}) {
  const id = first.data.id;
  const byVersion = new Map([[Number(first.data.v), first]]);
  const clashes = [];
  const deadline = Date.now() + SESSION_MS;
  let lastPickAt = 0;
  let lastNewAt = Date.now();
  for (;;) {
    for (const m of stepFrames(rec).filter((f) => f.data.id === id)) {
      const v = Number(m.data.v);
      const known = byVersion.get(v);
      if (!known) {
        byVersion.set(v, m);
        lastNewAt = Date.now();
        if (plan.onFrame) await plan.onFrame(m, [...byVersion.values()]);
      } else if (known !== m && (known.data.wat !== m.data.wat || known.data.wa !== m.data.wa || JSON.stringify(known.data.mx) !== JSON.stringify(m.data.mx))) {
        clashes.push({ v, one: known.data, other: m.data });
      }
    }
    const newest = byVersion.get(Math.max(...byVersion.keys()));
    if (newest.data.isF === 'T' || Date.now() > deadline) break;
    // Lì Xì waits (bRe): its first envelope opened as the client's own auto-open does; again only if nothing moves.
    if (newest.data.bRe !== undefined && Date.now() - lastPickAt > 10_000 && Date.now() - lastNewAt > (lastPickAt === 0 ? 0 : 10_000)) {
      if (await page.evaluate(() => window.__nt.pick())) lastPickAt = Date.now();
    }
    if (await page.evaluate(() => window.__nt.tapJackpot())) rec.taps = (rec.taps ?? 0) + 1;
    await sleep(200);
  }
  const frames = [...byVersion.keys()].sort((a, b) => a - b).map((v) => byVersion.get(v));
  return { id, frames, clashes };
}

const sessionRow = (publicId) => {
  const [id, bet, won, status, version, source, steps, paid] = psql(`SELECT s.id, s.total_bet, s.won, s.status, s.version, s.outcome_from, count(t.*), coalesce(sum(t.won + t.jackpot_won + t.boost), 0)
      FROM game.cc30_slot_session AS s LEFT JOIN game.cc30_slot_step AS t ON t.session_id = s.id WHERE s.public_id = '${publicId}' GROUP BY s.id`).split('|');
  return { id: Number(id), bet: Number(bet), won: Number(won), status: Number(status), version: Number(version), source: Number(source), steps: Number(steps), paid: Number(paid) };
};
const mainBalance = (playerId) => Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`));
const poolBalance = (betLevel, tier) => Number(psql(`SELECT a.balance FROM game.cc30_slot_pool AS p JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
    WHERE p.game_id = ${GAME} AND p.bet_level = ${betLevel} AND p.tier = ${TIERS.indexOf(tier) + 1}`));
const poolKey = (betLevel, tier) => `${SERVICE}_${betLevel}_${tier}`;

/** What every session must show: its frames, its row and steps, the wallet in the ledger, the balance pushed and shown. Returns the session's row. */
async function settle(page, rec, label, played, ledger, expect = {}) {
  const { frames, clashes } = played;
  const versions = frames.map((f) => Number(f.data.v));
  rec.step(`${label}: every step one version on (v 1…${versions.at(-1)})`, versions.every((v, i) => v === i + 1), versions);
  rec.step(`${label}: no version told two ways`, clashes.length === 0, clashes.slice(0, 2));
  const last = frames.at(-1).data;
  rec.step(`${label}: the last step finishes the session (isF), none before it`, last.isF === 'T' && frames.slice(0, -1).every((f) => f.data.isF === 'F'), frames.map((f) => f.data.isF));
  rec.step(`${label}: every step in real play (isT "F", no isTrialMode)`, frames.every((f) => f.data.isT === 'F' && f.data.isTrialMode === undefined), frames.map((f) => [f.data.isT, f.data.isTrialMode]));
  const row = sessionRow(played.id);
  rec.step(`${label}: the session's row — finished at version ${versions.at(-1)}, ${row.steps} steps, the bet ${TOTAL_BET}`, row.status === 2 && row.version === versions.at(-1)
    && row.steps === versions.at(-1) && row.bet === TOTAL_BET, row);
  // wat is left out while the session has won nothing (NaTraFrames: the recorded frames' shape).
  rec.step(`${label}: what it won = what its steps paid = the last frame's wat`, row.won === row.paid && row.won === Number(last.wat ?? 0), { row, wat: last.wat ?? null });
  if (expect.source !== undefined) rec.step(`${label}: its paid spin came from ${['', 'the draw', 'the order', 'the auto-lose'][expect.source]}`, row.source === expect.source, row.source);
  ledger.bet += row.bet;
  ledger.won += row.won;
  const balance = SIGNUP_GRANT - ledger.bet + ledger.won;
  rec.step(`${label}: the wallet in the ledger = the grant − every bet + every win (${balance})`, mainBalance(ledger.playerId) === balance, mainBalance(ledger.playerId));
  // The client keeps the label paused through the session and opens it at isF (docs/HOP-DONG-SLOT-CC30.md §11.4); the balance comes by wallet-updated.
  // The worker pushes it once the spin committed, which may come before the spin's answer: looked for from the moment the spin went out.
  const sentAt = rec.heard('out', 'ng').find((m) => m.data.cId === frames[0].data.cId)?.atMs ?? frames[0].atMs - 2_000;
  rec.step(`${label}: wallet-updated told the balance`, await rec.next('in', 'wallet-updated', (d) => Number(d.amount) === balance, sentAt, STEP_MS),
    rec.heard('in', 'wallet-updated', sentAt).map((m) => m.data.amount));
  // The label opens again once the client is back in the normal game, idle (SlotDirector: UpdateWalletData): after the win's show, however long.
  rec.step(`${label}: the client is ready to spin again`, await clientIdle(page, rec, 120_000), await page.evaluate(() => window.__nt.state()));
  rec.step(`${label}: the client shows it`, await waitFor(page, (b) => window.__nt.wallet() === b, balance, 30_000), await page.evaluate(() => window.__nt.wallet()));
  return row;
}


const laid = (playerId, kind, tier = null) =>
  psql(`INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e')`);
const lionOf = (playerId, level) => {
  const state = psql(`SELECT coalesce((SELECT state::text FROM game.cc30_slot_carry WHERE player_id = ${playerId} AND game_id = ${GAME} AND bet_level = ${level}), '')`);
  return state ? JSON.parse(state).Wilds : 0;
};
const levelOf = (wilds) => [30, 100, 250].filter((at) => wilds >= at).length;

/** A paid spin and its first frame. */
async function paid(page, rec, label) {
  const ng = await spin(page, rec);
  const first = ng && await rec.next('in', 'state-updated', (d) => d.cId === ng.data.cId, ng.atMs, STEP_MS);
  rec.step(`${label}: answered (v 1, s 1, bId "${BET_ID}", 20 cells, the Lân)`, first && Number(first.data.v) === 1 && Number(first.data.s) === 1 && first.data.bId === BET_ID
    && first.data.mx.length === 20 && /^[0-3]:[0-9]+$/.test(first.data.ami), first?.data);
  return first;
}

/** Lì Xì as the client played it: twelve envelopes closed at its opening, one more open each pick, the last the third of the tier ordered. */
function envelopes(rec, label, played, tier) {
  const frames = played.frames.map((f) => f.data);
  const opening = frames.find((f) => Number(f.bg) === 1);
  rec.step(`${label}: the spin opens Lì Xì (bg 1, bRe 1, bTa 1, bpRe 11, twelve closed, the Lân emptied)`, opening && Number(opening.bRe) === 1 && Number(opening.bTa) === 1
    && Number(opening.bpRe) === 11 && opening.lrea.length === 12 && opening.ami.endsWith(':0'), opening);
  const picks = frames.filter((f) => Number(f.s) === 4);
  rec.step(`${label}: each pick one envelope more (lreu), the closed ones one fewer (lrea)`, picks.length >= 3
    && picks.every((f, i) => f.lreu.length === i + 1 && f.lrea.length === 11 - i), picks.map((f) => [f.lreu.length, f.lrea.length]));
  const pop = picks.find((f) => Array.isArray(f.jp));
  const pool = pop ? Number(pop.jpAmt) : null;
  rec.step(`${label}: the last pick is the third ${tier}: its pool (jp, jpAmt) and two extras (wa)`, pop && pop === picks.at(-1) && String(pop.jp[0]).startsWith(`${SERVICE}_1_${tier};`)
    && pool >= SEED[tier] && Number(pop.wa) === pool + (2 * EXTRA[tier] * COIN) && pop.bRe === undefined
    && pop.lreu.filter((cell) => cell.endsWith(`:${tier}`)).length === 3, pop);
  return pop;
}

async function run(page, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__nt && window.__nt.lobbyState();
    const popups = window.__nt && window.__nt.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;

  await page.evaluate(() => {
    const lobby = window.__nt.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__nt.component('RegisterPopup')), null, STEP_MS))) return;
  await page.evaluate((p) => {
    const r = window.__nt.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => {
    const s = window.__nt.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => [window.__nt.lobbyState(), window.__nt.toast()]))) return;
  const playerId = Number(psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`));
  const ledger = { playerId, bet: 0, won: 0 };

  // ---- The game, from the lobby.
  const joinSince = rec.now();
  await page.evaluate((gid) => window.__nt.lobby().playGame(gid), GAME);
  const jg = await rec.next('out', 'jg', null, joinSince, JOIN_MS);
  const joined = jg && await rec.next('in', 'client-join-game-result', (d) => d.cId === jg.data.cId, joinSince, STEP_MS);
  if (!rec.step('Lân Sinh opens from the lobby and joins (jg -> client-join-game-result)', joined, { sockets: rec.sockets, jg: jg?.data, errors: rec.pageErrors.slice(-5) })) return;
  const jr = joined.data;
  rec.step('the join: the ten totals keyed 1 to 9 and "a" (mb), no eb, the big wins and every Lân at 0 (ed)',
    jr.exD?.mb === '1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000' && jr.exD.eb === undefined
    && jr.exD.ed === 'bw:10;20;30#amc:10-0-0;20-0-0;30-0-0;40-0-0;50-0-0;60-0-0;70-0-0;80-0-0;90-0-0;a0-0-0', jr.exD);
  rec.step('the join: the 40 jackpots at their seeds, "9738_a_GRAND" among them, the channel', Object.keys(jr.jp ?? {}).length === 40 && Number(jr.jp['9738_1_MINI']) === SEED.MINI
    && Number(jr.jp['9738_a_GRAND']) === 1_000_000_000 && jr.gCN === `presence-${SERVICE}-jackpot`, jr.jp);
  rec.step('the client is ready, bet "10"', await clientIdle(page, rec, JOIN_MS) && await page.evaluate(() => window.__nt.state().betKey === '1'), await page.evaluate(() => window.__nt.state()));
  await shot(page, rec, 'joined');

  // ---- Spin 1: drawn.
  const first1 = await paid(page, rec, 'spin 1');
  if (!first1) return;
  await settle(page, rec, 'spin 1', await playOut(page, rec, first1), ledger, { source: 1 });

  // ---- Spin 2: Lì Xì with the MAJOR, as ordered.
  laid(playerId, ORDER.Envelopes, 3);
  const first2 = await paid(page, rec, 'spin 2');
  if (!first2) return;
  let panelSeen = null;
  const played2 = await playOut(page, rec, first2, {
    onFrame: async (frame) => {
      if (Number(frame.data.bg) === 1) await shot(page, rec, 'li-xi-opens');
      if (panelSeen === null && Array.isArray(frame.data.jp)) {
        panelSeen = await waitFor(page, () => window.__nt.jackpotShown(), null, 45_000);
        if (panelSeen) await shot(page, rec, 'major');
      }
    },
  });
  envelopes(rec, 'spin 2', played2, 'MAJOR');
  rec.step('spin 2: the panel of the jackpot came up', panelSeen === true, panelSeen);
  await settle(page, rec, 'spin 2', played2, ledger, { source: 2 });
  rec.step('spin 2: the MAJOR of "10" is back at its seed', poolBalance(1, 'MAJOR') === SEED.MAJOR, poolBalance(1, 'MAJOR'));

  // ---- Spin 3: Lì Xì with the MINI, and the network dies as the client's first pick goes out.
  laid(playerId, ORDER.Envelopes, 1);
  const first3 = await paid(page, rec, 'spin 3');
  if (!first3) return;
  const socketsBefore = rec.sockets;
  const dropped = { atMs: rec.now(), armed: await page.evaluate(() => window.__nt.armDeafDrop()) };
  rec.droppedAt = dropped.atMs;
  const played3 = await playOut(page, rec, first3);
  const lost = rec.heard('out', 'mg', dropped.atMs)[0];
  rec.step('spin 3: the network died as a pick went out, the client came back on a new socket', dropped.armed >= 1 && lost && rec.sockets > socketsBefore,
    { dropped, lost: lost?.data?.cId, sockets: [socketsBefore, rec.sockets] });
  if (lost) {
    rec.step('spin 3: the lost pick played once', Number(psql(`SELECT count(*) FROM game.cc30_slot_step WHERE player_id = ${playerId} AND command_id = '${lost.data.cId}'`)) === 1);
  }
  envelopes(rec, 'spin 3', played3, 'MINI');
  await settle(page, rec, 'spin 3', played3, ledger, { source: 2 });

  // ---- Spin 4: twelve free spins, as ordered.
  laid(playerId, ORDER.FreeSpins12);
  const first4 = await paid(page, rec, 'spin 4');
  if (!first4) return;
  rec.step('spin 4: a Scatter run of four opens twelve free spins (fg 12, fRe 12, fta 12, an "A" line of four reels)', Number(first4.data.fg) === 12 && Number(first4.data.fRe) === 12
    && Number(first4.data.fta) === 12 && (first4.data.pl ?? []).some((line) => line.startsWith('A;') && line.split(';')[2] === '4'), first4.data);
  const played4 = await playOut(page, rec, first4, { onFrame: async (frame) => { if (Number(frame.data.v) === 2) await shot(page, rec, 'free-spin'); } });
  const free = played4.frames.map((f) => f.data).filter((f) => Number(f.s) === 2);
  rec.step('spin 4: every free spin counted down (fRe), fta the twelve and any five added', free.length >= 12 && free.every((f) => Number(f.fta) >= 12 && (f.fRe === undefined || Number(f.fRe) >= 0)),
    free.map((f) => [f.v, f.fRe, f.fta]));
  await settle(page, rec, 'spin 4', played4, ledger, { source: 2 });

  // ---- Back in the lobby and in again: the Lân of "10" as the database keeps it.
  await page.evaluate(() => window.__nt.backToLobby());
  rec.step('back in the lobby', await waitFor(page, () => { const s = window.__nt.lobbyState(); return s.loggedIn && s.scene === 'game'; }, null, 60_000));
  await sleep(3_000);
  const wilds = lionOf(playerId, 1);
  const rejoinSince = rec.now();
  let again = null;
  for (let attempt = 0; attempt < 4 && !again; attempt++) {
    await page.evaluate((gid) => window.__nt.lobby().playGame(gid), GAME);
    again = await rec.next('out', 'jg', null, rejoinSince, 45_000);
  }
  const rejoined = again && await rec.next('in', 'client-join-game-result', (d) => d.cId === again.data.cId, rejoinSince, STEP_MS);
  rec.step(`joined again: the Lân of "10" told at ${wilds} Wilds, level ${levelOf(wilds)}`, rejoined && rejoined.data.exD.ed.includes(`#amc:10-${wilds}-${levelOf(wilds)};`), rejoined?.data?.exD);
  rec.step('the client keeps the Lân of "10" at its level', await clientIdle(page, rec, JOIN_MS) && await waitFor(page, (level) => window.__nt.lion('10') === level, levelOf(wilds), STEP_MS),
    await page.evaluate(() => window.__nt.lion('10')));

  rec.step('no error-pushed', rec.heard('in', 'error-pushed').length === 0, rec.heard('in', 'error-pushed').map((m) => m.data));
  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `lansinh-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `lansinh${suffix}`, password: 'secret123', displayName: `lss${suffix}` };
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  let page = null;
  try {
    const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
    await context.addInitScript(pageHelpers);
    page = await context.newPage();
    attach(page, rec);
    await run(page, rec, player);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    if (failed && page && !page.isClosed()) await page.screenshot({ path: path.join(dir, 'at-failure.png') }).catch(() => {});
    await rec.save().catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
