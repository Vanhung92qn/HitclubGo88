#!/usr/bin/env node
// Acceptance harness for Ông Đồ (game 418, bundle cc30-ongdo-9932, service "9932"; docs/THIET-KE-SLOT-CC30.md §16.4, step J): the real web client, on a machine of its own,
// against a real game host, worker, admin host and database started here (e2e/ongdo-local.mjs). One player signs up, opens Ông Đồ from the lobby and plays through the client's
// own components, never by screen coordinates: the spin button (SlotButton9932.spinClick), trial play (UIManager.switchMode, TutorialControl9932.skipTutorial), the history
// popups. An admin, in a second browser, signs in to the real admin page and lays the player's next spin from the panel "Slot cc30" of the Mini Slot page.
//   Join     every level's ribbon (ed) and the 16 jackpots; the client shows the ribbon of "10".
//   Spin 1   drawn: the ribbon slides one cell — the frame, the database and the client agree.
//   Spin 2   ordered from the admin page: a free game with Hũ Lộc — a gold sent in unseen if none was to take (cách A), the free game, the network lost as a free spin
//            goes out, Hũ Lộc popping, the level's fresh ribbon after it.
//   Spin 3   ordered: a free game left for the lobby in the middle; the join hands it back with every level's ribbon under normalBonusRolls; played to its end.
//   History  the bet history, a free spin's tab with its ribbon; the jackpot history with Hũ Lộc.
//   Spin 4   the auto-lose at 100% from the admin page: a blank spin whose ribbon slides all the same; put back to 0.
//   Trial    the tutorial skipped: a trial spin of the server's that slides the ribbon the client shows; no money, no ribbon of the player moved; trial play left.
// After every session: its frames one version on each, the session's row, its steps, the wallet in the ledger, the balance pushed (wallet-updated) and shown by the client.
// Contract: docs/HOP-DONG-SLOT-CC30.md §18.
//
// Environment: as e2e/natra-flow.mjs (BASE_URL, E2E_PG, E2E_ADMIN_*, E2E_ARTIFACTS_DIR, E2E_CHROME, E2E_SIGNUP_GRANT).
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const GAME = 418;
const SERVICE = '9932';
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const SESSION_MS = 300_000;
// The client's default bet (Config9932: DEFAULT_BET "1", EXTRA_BETS {0: 1}): 1,000 a spin.
const BET_ID = '10';
const TOTAL_BET = 1_000;
const TIERS = ['MINI', 'MINOR', 'MAJOR', 'GRAND'];
// The seeds of "10" (docs/HOP-DONG-SLOT-CC30.md §18.6): 200 and 2,000 bets.
const SEED = { MAJOR: 200_000, GRAND: 2_000_000 };
// What a level never played shows (DataStore9932.ts:82).
const STARTING = 'X100;T100;T100;U100;U100;U100;U300';
// The client's scenes (CustomEnum.ts SlotSceneType) and modes (GameMode).
const SCENE = { JackpotHistory: 4, BetHistory: 5, IntroBonusGame: 9, ExtraBetPopup: 12 };
const MODE = { Normal: 0, Free: 1, Bonus: 2, TopUp: 3 };
// Ông Đồ's orders (Games.Slots.OngDo.OngDoOrders).
const ORDER = { FreeGame: 1, Nothing: 2 };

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
      // A lost answer: for a moment after the armed request, no event reaches the client (a socket.io event is "42…", a binary one "45…" and its
      // attachment) — its ack ("43…") and engine.io's own packets do: the client knows the request arrived and waits for the answer.
      if (socket.__mutedUntil && Date.now() < socket.__mutedUntil && (typeof event.data !== 'string' || event.data.startsWith('42') || event.data.startsWith('45'))) return;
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
      if (socket.__muteNext && typeof data !== 'string') {
        socket.__muteNext = false;
        socket.__mutedUntil = Date.now() + 1_500;
        window.__nt.mutedAt = Date.now();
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
    mutedAt: null,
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
    components(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls).filter((c) => c.node && c.node.activeInHierarchy) : [];
    },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    lobbyState() {
      const lobby = this.lobby();
      return {
        ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null,
        scene: window.cc && cc.director.getScene() ? cc.director.getScene().name : null,
      };
    },
    dropSocket() { const open = gameSockets(); open.forEach((s) => s.close()); return open.length; },
    armDeafDrop() { const open = gameSockets(); open.forEach((s) => { s.__armed = true; }); return open.length; },
    armLostAnswer() { const open = gameSockets(); open.forEach((s) => { s.__muteNext = true; }); return open.length; },
    main() { return this.anyComponent('Director9932'); },
    gui() { return this.anyComponent('UIManager9932'); },
    normal() { return this.anyComponent('NormalGameDirector9932'); },
    button() { return this.anyComponent('SlotButton9932'); },
    state() {
      const main = this.main();
      const gui = this.gui();
      const normal = this.normal();
      const button = this.button();
      const store = main && main.dataStore;
      return {
        // Ông Đồ's button keeps no join flag: the game is joined once its intro (LoadingTransition9932) is gone.
        joined: Boolean(button) && !this.introShown(),
        extraBetPopup: Boolean(gui && gui.isShowingCutScene(12)),
        mode: store ? store.currentGameMode : null,
        trial: Boolean(store && store.isTrialMode),
        canSpin: Boolean(normal && normal.fsm && normal.fsm.can('actionTrigger') && !normal.isSpinning),
        finished: store && store.playSession ? store.playSession.isFinished : null,
        betKey: store && store.betData ? String(store.betData.betKey) : null,
        extraKey: store && store.betData ? String(store.betData.extraBetKey) : null,
        totalBet: store ? store.getTotalBet() : null,
        dialog: Boolean(gui && gui.isDisplayDialog && gui.isDisplayDialog()),
        tutorial: Boolean(gui && gui.isTutorialShowing && gui.isTutorialShowing()),
      };
    },
    ready() {
      const s = this.state();
      return s.joined && !s.extraBetPopup && s.mode === 0 && s.canSpin && s.finished !== false && !s.dialog;
    },
    spin() {
      if (!this.ready()) return false;
      this.button().spinClick();
      return true;
    },
    // The balance the player looks at: the wallet's shown number of the normal wallet (Wallet.updateWallet: displayValues[NORMAL = 1]).
    wallet() { const w = this.anyComponent('Wallet'); return w && w.displayValues ? w.displayValues[1] ?? null : null; },
    // The intro a join without an open session shows (Director9932.extendJoinGame: SHOW_BUTTON_ENTER), and its "VÀO GAME" button as a person taps it
    // (LoadingTransition9932.enterGame).
    intro() { const t = this.anyComponent('LoadingTransition9932'); return t && t.node && t.node.active ? t : null; },
    introShown() { return Boolean(this.intro()); },
    enterFromIntro() {
      const t = this.intro();
      if (!t || !t.enterGameButton || !t.enterGameButton.active) return false;
      t.enterGame({});
      return true;
    },
    // The ribbon the client shows (MiniTable9932.bonusRoll, CHANGE_MATRIX), written as the wire writes it: "X100;F;…".
    ribbon() {
      // The table the game's director drives (Director9932.miniTable); the history's detail holds another.
      const main = this.main();
      const node = main && main.miniTable;
      // Registered as "MiniTable932", a 9 short (MiniTable9932.ts:21): a name the client looks up by string, kept as it is.
      const table = node && node.getComponent ? node.getComponent('MiniTable932') : null;
      // What it draws, not what it last set: of its nine cells (TOTAL_BORUL_ROLL, Config9932.ts:190), 1 to 7 are the ribbon's seven
      // (MiniTable9932.ts changeMatrix: cell r on node r + 1). The free game's end redraws them (FLIP_SYMBOLS) and leaves bonusRoll as it was.
      const nodes = table && table.symbols;
      if (!nodes || nodes.length !== 9) return null;
      const cells = nodes.slice(1, 8).map((n) => n && n.getComponent && n.getComponent('MiniSymbols9932'));
      return cells.every(Boolean) ? cells.map((c) => `${c.symbolValue}${Number(c.creditValue) ? Number(c.creditValue) : ''}`).join(';') : null;
    },
    // The jackpot's panel counts the pop up and waits for the player's tap to collect it — by itself only in auto-spin (JackpotWin.ts startUpdateWinAmount, onClick).
    jackpotShown() { return Boolean(this.component('JackpotWin9932')); },
    tapJackpot() {
      const panel = this.component('JackpotWin9932');
      if (!panel || !panel.isUpdating || !panel.skippable || panel.speedUp) return false;
      panel.onClick();
      return true;
    },
    showBetHistory() { this.gui().showBetHistory(); return true; },
    showJackpotHistory() { this.gui().showJackpotHistory(); return true; },
    historyRows() {
      return this.components('SlotBetCellHistory').filter((c, i, all) => all.indexOf(c) === i && c.sessionId).map((c) => c.sessionId);
    },
    openHistoryRow() {
      const cell = this.components('SlotBetCellHistory').find((c) => c.sessionId);
      if (!cell) return null;
      cell.onClickDetail();
      return cell.sessionId;
    },
    // A tab of a session's detail, as its button shows it (SlotBetHistoryDetail9932.onShowGameMode: 1 Normal, 2 Free, 4 Bonus, 5 Topup, the first of
    // each): the tab asks its step of the server unless it has it (requestDetail).
    historyTab(mode) {
      const detail = this.component('SlotBetHistoryDetail9932');
      if (!detail) return null;
      if (mode === 2) detail.currentFreeGamePage = 0;
      if (mode === 4) detail.currentBonusGamePage = 0;
      if (mode === 5) detail.currentTopUpGamePage = 0;
      detail.onShowGameMode(null, mode);
      return { normal: detail.normalIndex, free: [...(detail.freeIndexes || [])], bonus: [...(detail.bonusIndexes || [])], topUp: [...(detail.topUpIndexes || [])] };
    },
    hide(type) { this.gui().hideCutScene(type); return true; },
    switchMode() { this.gui().switchMode(); return this.main().dataStore.isTrialMode; },
    skipTutorial() { this.main().skipTutorialMode(); return true; },
    // The tutorial of trial play, skipped as its own control skips it (TutorialControl9932.skipTutorial).
    skipGuide() {
      const guide = this.anyComponent('TutorialControl9932');
      if (!guide) return false;
      guide.skipTutorial();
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
 * Plays a session to its end as a person does: the free option chosen (plan.option), the pick board opened (its first box: the client opens the rest itself), the
 * free spins let run. plan.onFrame(frame, frames) runs as each new step is heard. Returns the session's frames, one per version.
 */
async function playOut(page, rec, first, plan = {}) {
  const id = first.data.id;
  const byVersion = new Map([[Number(first.data.v), first]]);
  const clashes = [];
  const deadline = Date.now() + SESSION_MS;
  for (;;) {
    for (const m of stepFrames(rec).filter((f) => f.data.id === id)) {
      const v = Number(m.data.v);
      const known = byVersion.get(v);
      if (!known) {
        byVersion.set(v, m);
        if (plan.onFrame) await plan.onFrame(m, [...byVersion.values()]);
      } else if (known !== m && (known.data.wat !== m.data.wat || known.data.wa !== m.data.wa || JSON.stringify(known.data.mx) !== JSON.stringify(m.data.mx))) {
        clashes.push({ v, one: known.data, other: m.data });
      }
    }
    const newest = byVersion.get(Math.max(...byVersion.keys()));
    if (newest.data.isF === 'T' || Date.now() > deadline) break;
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
  const sentAt = rec.heard('out', 'ng').concat(rec.heard('out', 'ngt')).find((m) => m.data.cId === frames[0].data.cId)?.atMs ?? frames[0].atMs - 2_000;
  rec.step(`${label}: wallet-updated told the balance`, await rec.next('in', 'wallet-updated', (d) => Number(d.amount) === balance, sentAt, STEP_MS),
    rec.heard('in', 'wallet-updated', sentAt).map((m) => m.data.amount));
  // The label opens again once the client is back in the normal game, idle (SlotDirector: UpdateWalletData): after the win's show, however long.
  rec.step(`${label}: the client is ready to spin again`, await clientIdle(page, rec, 120_000), await page.evaluate(() => window.__nt.state()));
  rec.step(`${label}: the client shows it`, await waitFor(page, (b) => window.__nt.wallet() === b, balance, 30_000), await page.evaluate(() => window.__nt.wallet()));
  return row;
}

// ---- The admin page (a second browser): RFC 6238 with the otpauth URI's own parameters.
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

async function until(test, timeoutMs) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const value = await test();
    if (value) return value;
    await sleep(250);
  }
  return null;
}

class Admin {
  constructor(page, rec) {
    this.page = page;
    this.rec = rec;
    this.errors = [];
    page.on('pageerror', (e) => this.errors.push(`${e.name}: ${e.message}`.slice(0, 400)));
    page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) this.errors.push(`console: ${m.text()}`.slice(0, 400)); });
    page.on('response', (r) => { if (r.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: r.url(), status: r.status() }); });
  }

  panel() { return this.page.locator('.card', { has: this.page.locator('h2', { hasText: 'Slot cc30' }) }); }

  async signIn() {
    await this.page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
    const status = await this.page.evaluate(async (body) => {
      const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
      return res.status;
    }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
    if (!this.rec.step('admin: signs in with its password and its TOTP code', status === 200, status)) return false;
    await this.page.reload({ waitUntil: 'load' });
    return true;
  }

  /**
   * The Mini Slot page, the panel "Slot cc30" switched to Ông Đồ. Patience: the admin's per-address limit (60 requests a minute) answers
   * 429 for the rest of a minute once spent — the auto-lose page reads one row per game, as it opens and after each save — and the panel
   * reads its versions again until it gets them.
   */
  async openMiniSlot(patience = STEP_MS) {
    const button = () => this.panel().locator('button', { hasText: 'Ông Đồ' });
    // "Chỉnh cầu" opens and closes its list (App.tsx ctrlOpen): clicked only while Mini Slot is not in sight.
    const item = this.page.locator('.nav-item', { hasText: 'Mini Slot' }).first();
    if (!(await item.isVisible())) await this.page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
    await item.click();
    await until(() => button().count().then((n) => n > 0 || null), patience);
    await button().click();
    return until(() => this.panel().locator('tbody tr').count().then(async (n) => {
      if (n === 0) return null;
      const cells = await this.panel().locator('td').allTextContents();
      return cells.some((t) => t.trim() === '1M') ? cells : null;
    }), STEP_MS);
  }

  /** An order for the player's next paid spin, chosen by its name on the panel (Cc30SlotPanel.tsx VERSIONS), as a person does. */
  async order(username, name) {
    const panel = this.panel();
    await panel.locator('input[placeholder="Tên đăng nhập"]').fill(username);
    await panel.locator('select').first().selectOption({ label: name });
    await panel.locator('button', { hasText: 'Đặt lệnh lượt kế' }).click();
  }

  async autoLose(percent) {
    const row = this.page.locator('tr', { has: this.page.locator('.id', { hasText: `#${GAME} · Slot cc30` }) });
    const open = async () => {
      await this.page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
      await row.waitFor({ timeout: STEP_MS });
      return until(async () => (await row.locator('input').isEnabled()) || null, STEP_MS);
    };
    // The page reads one row per game as it opens and after each save: the admin's per-address limit (60 requests a minute) answers 429 for
    // the rest of the minute and the rows stay disabled. A minute later, the page opened again reads them.
    if (!await open()) {
      await sleep(61_000);
      await this.page.locator('.nav-item', { hasText: 'Bảng điều khiển' }).first().click();
      await open();
    }
    await row.locator('input').fill(String(percent));
    await row.locator('button', { hasText: 'Lưu' }).click();
  }
}

// What the database keeps of a level's ribbon (game.cc30_slot_carry, Games.Slots.OngDo.OngDoCarry): null for a level never played.
const carried = (playerId, level) => {
  const state = psql(`SELECT coalesce((SELECT state::text FROM game.cc30_slot_carry WHERE player_id = ${playerId} AND game_id = ${GAME} AND bet_level = ${level}), '')`);
  return state ? JSON.parse(state).Roll : null;
};
// The player's order of the version still waiting (game.cc30_slot_force, status 1): what the admin panel shows, and may cancel.
const waiting = (playerId) => psql(`SELECT count(*) FROM game.cc30_slot_force WHERE game_id = ${GAME} AND player_id = ${playerId} AND status = 1`) === '1';
// The order applied to the session of this public id (status 2).
const appliedTo = (playerId, publicId) => psql(`SELECT count(*) FROM game.cc30_slot_force AS f JOIN game.cc30_slot_session AS s ON s.id = f.applied_session_id
  WHERE f.game_id = ${GAME} AND f.player_id = ${playerId} AND f.status = 2 AND s.public_id = '${publicId}'`) === '1';
const slid = (before, after) => Boolean(before && after) && before.split(';').slice(1).join(';') === after.split(';').slice(0, 6).join(';');

/** Spins until a paid spin opens the free game an order laid (at once, or at the level's next spin): every spin settled on the way. */
async function freeGame(page, rec, ledger, label) {
  for (let attempt = 1; attempt <= 2; attempt++) {
    const ng = await spin(page, rec);
    const first = ng && await rec.next('in', 'state-updated', (d) => d.cId === ng.data.cId, ng.atMs, STEP_MS);
    if (!rec.step(`${label}: paid spin ${attempt} answered`, first, ng?.data?.cId)) return null;
    if (first.data.fg !== undefined) {
      rec.step(`${label}: the order is applied to the session that opened the free game`, appliedTo(ledger.playerId, first.data.id) && !waiting(ledger.playerId), first.data.id);
      return { ng, first };
    }
    // No gold to take: the order sent one in, unseen at cell 6, and waits for the next spin, where the admin panel shows it.
    rec.step(`${label}: the order sent a gold in at cell 6, unseen — no cell the player saw changed — and still waits`, attempt === 1 && 'FGH'.includes(first.data.bro.split(';')[6])
      && waiting(ledger.playerId), { bro: first.data.bro, waiting: waiting(ledger.playerId) });
    await settle(page, rec, `${label} (gold sent in)`, await playOut(page, rec, first), ledger, { source: 2 });
  }
  return null;
}

async function run(page, rec, player, admin) {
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

  if (admin) {
    if (!await admin.signIn()) return;
    const cells = await admin.openMiniSlot();
    rec.step('admin: the panel "Slot cc30" shows Ông Đồ\'s 16 jackpots, eight levels of Hũ Lộc and Hũ Tài', cells && cells.filter((t) => /^[0-9.]+$/.test(t.trim())).length >= 16
      && cells.some((t) => t.trim() === '1M'), cells?.slice(0, 12));
    await admin.page.screenshot({ path: path.join(rec.dir, 'admin-panel.png'), fullPage: true });
  }

  // ---- The game, from the lobby: the join tells every level's ribbon.
  const joinSince = rec.now();
  await page.evaluate((gid) => window.__nt.lobby().playGame(gid), GAME);
  const jg = await rec.next('out', 'jg', null, joinSince, JOIN_MS);
  const joined = jg && await rec.next('in', 'client-join-game-result', (d) => d.cId === jg.data.cId, joinSince, STEP_MS);
  if (!rec.step('Ông Đồ opens from the lobby and joins (jg -> client-join-game-result)', joined, { sockets: rec.sockets, jg: jg?.data, errors: rec.pageErrors.slice(-5) })) return;
  const jr = joined.data;
  rec.step('the join: the totals (mb), no eb, every level\'s ribbon as a level never played (ed)', jr.exD?.mb === '1;1000,2;5000,3;10000,4;25000,5;50000,6;100000,7;250000,8;1000000'
    && jr.exD.eb === undefined && jr.exD.ed === [1, 2, 3, 4, 5, 6, 7, 8].map((l) => `${l}0:${STARTING}`).join(','), jr.exD);
  rec.step('the join: the 16 jackpots at their seeds, the channel', Object.keys(jr.jp ?? {}).length === 16 && Number(jr.jp[poolKey(1, 'GRAND')]) === SEED.GRAND
    && Number(jr.jp[poolKey(8, 'MAJOR')]) === 200_000_000 && jr.gCN === `presence-${SERVICE}-jackpot`, jr.jp);
  rec.step('the intro shows its "VÀO GAME" button, and the player taps it', await waitFor(page, () => {
    const t = window.__nt.intro();
    return Boolean(t && t.enterGameButton && t.enterGameButton.active);
  }, null, JOIN_MS) && await page.evaluate(() => window.__nt.enterFromIntro()));
  rec.step('the client is ready, bet "10"', await clientIdle(page, rec, JOIN_MS) && await page.evaluate(() => window.__nt.state().betKey === '1'), await page.evaluate(() => window.__nt.state()));
  await shot(page, rec, 'joined');
  rec.step('the client shows the ribbon the join told', await waitFor(page, (r) => window.__nt.ribbon() === r, STARTING, STEP_MS), await page.evaluate(() => window.__nt.ribbon()));

  // ---- Spin 1: drawn. Its level's ribbon slides one cell; the frame, the database and the client agree.
  const ng1 = await spin(page, rec);
  const first1 = ng1 && await rec.next('in', 'state-updated', (d) => d.cId === ng1.data.cId, ng1.atMs, STEP_MS);
  if (!rec.step('spin 1: answered (v 1, s 1, bId "10")', first1 && Number(first1.data.v) === 1 && Number(first1.data.s) === 1 && first1.data.bId === BET_ID, first1?.data)) return;
  rec.step('spin 1: the ribbon slid one cell (bro), and abro tells it for "10"', slid(STARTING, first1.data.bro) && first1.data.abro.startsWith(`10:${first1.data.bro},20:${STARTING}`),
    { bro: first1.data.bro, abro: first1.data.abro });
  const played1 = await playOut(page, rec, first1);
  await settle(page, rec, 'spin 1', played1, ledger, { source: 1 });
  const after1 = played1.frames.at(-1).data.nxbro ?? first1.data.bro;
  rec.step('spin 1: the database keeps the level\'s ribbon, and the client shows it', carried(playerId, 1) === after1
    && await waitFor(page, (r) => window.__nt.ribbon() === r, after1, STEP_MS), { db: carried(playerId, 1), client: await page.evaluate(() => window.__nt.ribbon()) });

  // ---- Spin 2: an order from the admin page — a free game with Hũ Lộc. The network dies as a free spin goes out.
  if (admin) {
    await admin.order(player.username, 'Vòng miễn phí + Hũ Lộc');
    rec.step('admin: the order waits for the player', await until(() => (psql(`SELECT count(*) FROM game.cc30_slot_force WHERE game_id = ${GAME} AND player_id = ${playerId} AND status = 1`) === '1' ? true : null), STEP_MS));
  } else {
    psql(`INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${GAME}, ${playerId}, ${ORDER.FreeGame}, 3, 'e2e')`);
  }

  const majorBefore = poolBalance(1, 'MAJOR');
  const opened2 = await freeGame(page, rec, ledger, 'spin 2');
  if (!opened2) return;
  rec.step('spin 2: the free game opens (fg ≥ 10), its fresh ribbon in nxbro, the paid one in bro', Number(opened2.first.data.fg) >= 10 && opened2.first.data.nxbro?.split(';').length === 7,
    { fg: opened2.first.data.fg, nxbro: opened2.first.data.nxbro, bro: opened2.first.data.bro });
  let dropped = null;
  let jackpotSeen = null;
  const socketsBefore = rec.sockets;
  const played2 = await playOut(page, rec, opened2.first, {
    onFrame: async (frame) => {
      if (Number(frame.data.v) === 2) await shot(page, rec, 'free-game');
      // The pop's panel shows as its spin ends, in the middle of the free game, and goes by itself (auto-spin): looked for then.
      if (jackpotSeen === null && Array.isArray(frame.data.jp)) {
        jackpotSeen = await waitFor(page, () => window.__nt.jackpotShown(), null, 45_000);
        if (jackpotSeen) await shot(page, rec, 'hu-loc-won');
      }
      // After the first free spin's answer: the next free spin is the one that goes out into a dead network.
      if (!dropped && Number(frame.data.v) === 2) {
        dropped = { atMs: rec.now(), armed: await page.evaluate(() => window.__nt.armDeafDrop()) };
        rec.droppedAt = dropped.atMs;
      }
    },
  });
  const free2 = played2.frames.slice(1);
  rec.step('spin 2: the free spins (fg, s 2), each sliding the free ribbon one cell', free2.length >= 10 && free2.every((f) => Number(f.data.s) === 2)
    && free2.every((f, i) => slid(i === 0 ? opened2.first.data.nxbro : free2[i - 1].data.bro, f.data.bro)), free2.map((f) => [f.data.v, f.data.bro]));
  const lost = dropped && rec.heard('out', 'fg', dropped.atMs)[0];
  rec.step('spin 2: the network died as a free spin went out, the client came back on a new socket', dropped?.armed >= 1 && lost && rec.sockets > socketsBefore,
    { dropped, lost: lost?.data?.cId, sockets: [socketsBefore, rec.sockets] });
  if (lost) {
    rec.step('spin 2: the lost free spin played once', Number(psql(`SELECT count(*) FROM game.cc30_slot_step WHERE player_id = ${playerId} AND command_id = '${lost.data.cId}'`)) === 1);
  }
  const pops2 = played2.frames.filter((f) => Array.isArray(f.data.jp)).map((f) => String(f.data.jp.at(-1)));
  rec.step('spin 2: Hũ Lộc of "10" pops in the free game', pops2.some((p) => p.startsWith(`${poolKey(1, 'MAJOR')};`)), pops2);
  rec.step('spin 2: the panel of the jackpot came up as Hũ Lộc popped', jackpotSeen === true, jackpotSeen);
  const row2 = await settle(page, rec, 'spin 2', played2, ledger, { source: 2 });
  rec.step('spin 2: Hũ Lộc is back at its seed', poolBalance(1, 'MAJOR') === SEED.MAJOR && majorBefore >= SEED.MAJOR, { before: majorBefore, now: poolBalance(1, 'MAJOR') });
  const fresh2 = played2.frames.at(-1).data.nxbro;
  rec.step('spin 2: the last free spin leaves the level a fresh ribbon: the frame, the database, the client', fresh2 && played2.frames.at(-1).data.abro.startsWith(`10:${fresh2},`)
    && carried(playerId, 1) === fresh2 && await waitFor(page, (r) => window.__nt.ribbon() === r, fresh2, STEP_MS),
  { nxbro: fresh2, db: carried(playerId, 1), client: await page.evaluate(() => window.__nt.ribbon()) });
  if (admin) {
    const applied = await until(() => admin.panel().locator('.pill', { hasText: 'Đã áp' }).count().then((n) => n > 0 || null), STEP_MS);
    rec.step('admin: the order shows applied', applied);
  }

  // ---- Spin 3: a free game left for the lobby in the middle, played to its end after coming back.
  psql(`INSERT INTO game.cc30_slot_force (game_id, player_id, kind, created_by) VALUES (${GAME}, ${playerId}, ${ORDER.FreeGame}, 'e2e')`);
  const opened3 = await freeGame(page, rec, ledger, 'spin 3');
  if (!opened3) return;
  let left = null;
  const played3 = await playOut(page, rec, opened3.first, {
    onFrame: async (frame) => {
      if (left || Number(frame.data.v) !== 3) return;
      // Two free spins played: the player leaves for the lobby before the client asks for the next.
      left = { atMs: rec.now() };
      rec.droppedAt = left.atMs;
      await page.evaluate(() => window.__nt.backToLobby());
      left.lobby = await waitFor(page, () => {
        const s = window.__nt.lobbyState();
        return s.loggedIn && s.scene === 'game';
      }, null, 60_000);
      left.open = psql(`SELECT status || ' ' || version || ' ' || next_command FROM game.cc30_slot_session WHERE public_id = '${frame.data.id}'`);
      await sleep(2_000);
      left.rejoinSince = rec.now();
      await page.evaluate((gid) => window.__nt.lobby().playGame(gid), GAME);
      const again = await rec.next('out', 'jg', null, left.rejoinSince, JOIN_MS);
      left.join = again && await rec.next('in', 'client-join-game-result', (d) => d.cId === again.data.cId, left.rejoinSince, STEP_MS);
    },
  });
  const resume = left?.join?.data?.[String(playerId)];
  rec.step('spin 3: the player was back in the lobby, the session open (status 1, version 3, waiting for fg)', left?.lobby && left.open === '1 3 3', left && { lobby: left.lobby, open: left.open });
  rec.step('spin 3: the join hands back the free game (s 2, fRe, the free ribbon) and every level\'s paid ribbon under normalBonusRolls', resume && resume.isF === 'F'
    && Number(resume.s) === 2 && Number(resume.fRe) >= 1 && resume.bro === played3.frames.find((f) => Number(f.data.v) === 3)?.data.bro
    && resume.normalBonusRolls === resume.abro && resume.normalBonusRolls.startsWith(`10:${opened3.first.data.bro},`), resume);
  rec.step('spin 3: the client played it on after coming back', played3.frames.at(-1).data.isF === 'T' && played3.frames.filter((f) => f.atMs > (left?.rejoinSince ?? Infinity)).length >= 1,
    played3.frames.map((f) => [f.data.v, f.socket]));
  await sleep(1_500);
  await shot(page, rec, 'free-game-resumed-end');
  await settle(page, rec, 'spin 3', played3, ledger, { source: 2 });
  const fresh3 = played3.frames.at(-1).data.nxbro;
  rec.step('spin 3: the level\'s fresh ribbon in the database and on the client', carried(playerId, 1) === fresh3 && await waitFor(page, (r) => window.__nt.ribbon() === r, fresh3, STEP_MS),
    { db: carried(playerId, 1), client: await page.evaluate(() => window.__nt.ribbon()) });

  // ---- The bet history: the free game opened, its first free spin's tab with its ribbon.
  const bhSince = rec.now();
  await page.evaluate(() => window.__nt.showBetHistory());
  const spins = await rec.call('/cc30/history/getHistoryUserSpins', bhSince);
  rec.step('the bet history asks getHistoryUserSpins (9932) and lists the sessions newest first', spins?.status === 200 && spins.query.serviceId === SERVICE
    && spins.body?.data?.resultList?.[0]?.sessionId === played3.id, { status: spins?.status, query: spins?.query, first: spins?.body?.data?.resultList?.[0] });
  await sleep(1_500);
  await shot(page, rec, 'popup-bet-history');
  const opened = await until(() => page.evaluate(() => window.__nt.openHistoryRow()), STEP_MS);
  const summary = await rec.call('/cc30/history/getHistoryUserSpinSummary', bhSince);
  rec.step('…a session opened asks its summary', opened && summary?.status === 200 && summary.body?.data?.resultList?.length === 1, { opened, status: summary?.status });
  await sleep(1_500);
  const freeSince = rec.now();
  const tabs = await page.evaluate(() => window.__nt.historyTab(2));
  const detail = await rec.call('/cc30/history/getHistoryUserSpinDetails', freeSince);
  const item = detail?.body?.data?.resultList?.[0];
  rec.step('…its Free tab asks a free spin: mode "free", its ribbon, its credits at a coin of "10"', tabs?.free?.length >= 1 && detail?.status === 200 && item?.mode === 'free'
    && item.result?.bonusRoll?.split(';').length === 7 && item.betDenom === 20, { tabs, item });
  await sleep(1_500);
  await shot(page, rec, 'popup-bet-detail-free');
  await page.evaluate((t) => window.__nt.hide(t), SCENE.BetHistory);
  await sleep(800);

  // ---- The jackpot history: Hũ Lộc under the player's name.
  const jhSince = rec.now();
  await page.evaluate(() => window.__nt.showJackpotHistory());
  const jh = await rec.call('/cc30/jackpothistory/slot', jhSince);
  const jhRow = jh?.body?.data?.find?.((r) => r.dn === player.displayName);
  rec.step('the jackpot history asks kts_9932 and lists Hũ Lộc under the player\'s name', jh?.status === 200 && jh.query.serviceId === `kts_${SERVICE}` && jhRow?.jpType === 'MAJOR'
    && jhRow.betAmt === TOTAL_BET, { status: jh?.status, query: jh?.query, row: jhRow });
  await sleep(1_500);
  await shot(page, rec, 'popup-jackpot-history');
  await page.evaluate((t) => window.__nt.hide(t), SCENE.JackpotHistory);
  await sleep(800);

  // ---- Spin 4: the auto-lose at 100%, from the admin page.
  if (admin) {
    await admin.autoLose(100);
    rec.step('admin: auto-lose saved at 100%', await until(() => (psql(`SELECT coalesce((SELECT auto_lose_bp FROM game.cc30_slot_lever WHERE game_id = ${GAME}), -1)`) === '10000' ? true : null), STEP_MS));
    const before4 = carried(playerId, 1);
    const ng4 = await spin(page, rec);
    const first4 = ng4 && await rec.next('in', 'state-updated', (d) => d.cId === ng4.data.cId, ng4.atMs, STEP_MS);
    if (rec.step('spin 4: a spin under the auto-lose', first4, ng4?.data?.cId)) {
      const played4 = await playOut(page, rec, first4);
      const row4 = await settle(page, rec, 'spin 4', played4, ledger, { source: 3 });
      rec.step('spin 4: blank — nothing won, nothing taken, the ribbon slid all the same', row4.won === 0 && row4.version === 1 && first4.data.ma === undefined && slid(before4, first4.data.bro),
        { row4, bro: first4.data.bro, before4 });
    }
    await admin.autoLose(0);
    rec.step('admin: auto-lose put back to 0', await until(() => (psql(`SELECT coalesce((SELECT auto_lose_bp FROM game.cc30_slot_lever WHERE game_id = ${GAME}), -1)`) === '0' ? true : null), STEP_MS));
  }

  // ---- Trial play: the client's trial ribbons, a trial spin of the server's that slides the one it shows.
  const sessionsBefore = psql(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId}`);
  const balanceBefore = mainBalance(playerId);
  const trialSince = rec.now();
  rec.step('trial: the client switches to trial play', await page.evaluate(() => window.__nt.switchMode()) === true);
  // The tutorial starts after its delay and may spin by itself: skipped as soon as it shows.
  await sleep(4_000);
  await page.evaluate(() => window.__nt.skipGuide());
  await sleep(1_500);
  await shot(page, rec, 'trial');
  const shownTrial = await page.evaluate(() => window.__nt.ribbon());
  const ngt = await rec.next('out', 'ngt', null, trialSince, 2_000) ?? await spin(page, rec, 'ngt');
  const firstT = ngt && await rec.next('in', 'state-updated', (d) => d.cId === ngt.data.cId, ngt.atMs, STEP_MS);
  rec.step('trial: the spin asks the server (ngt), answered in trial mode with 16 trial jackpots', firstT && firstT.data.isTrialMode === true
    && Object.keys(firstT.data.trialJpl ?? {}).length === 16 && Number(firstT.data.v) === 1, firstT?.data);
  if (firstT) {
    rec.step('trial: the server slides the ribbon the client showed (no cell flips)', slid(shownTrial, firstT.data.bro), { shown: shownTrial, bro: firstT.data.bro, bId: firstT.data.bId });
    const playedT = await playOut(page, rec, firstT);
    rec.step('trial: the trial session plays to its end, every step in trial mode', playedT.frames.at(-1).data.isF === 'T' && playedT.frames.every((f) => f.data.isTrialMode === true),
      playedT.frames.map((f) => [f.data.v, f.data.s, f.data.isTrialMode]));
    await clientIdle(page, rec, 90_000);
  }
  await shot(page, rec, 'trial-spun');
  rec.step('trial: no session, no money, no ribbon of the player moved', psql(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId}`) === sessionsBefore
    && mainBalance(playerId) === balanceBefore && carried(playerId, 7) === null);
  const leaveSince = rec.now();
  rec.step('trial: back to real play', await page.evaluate(() => window.__nt.switchMode()) === false);
  const lgt = await rec.next('out', 'lgt', null, leaveSince, STEP_MS);
  rec.step('trial: left (lgt -> lgtr status "0")', lgt && await rec.next('in', 'lgtr', (d) => d.status === '0', leaveSince, STEP_MS), lgt?.data && { ...lgt.data, tkn: '(token)' });
  rec.step('trial: the client shows the real ribbon of "10" again', await waitFor(page, (r) => window.__nt.ribbon() === r, carried(playerId, 1), STEP_MS),
    { db: carried(playerId, 1), client: await page.evaluate(() => window.__nt.ribbon()) });

  // ---- The admin page after it all. Its per-address limit may still be spent by the auto-lose page's saves: up to a minute of 429s,
  // which the panel rides out by reading again.
  if (admin) {
    await admin.openMiniSlot(90_000);
    await sleep(6_000);
    const text = await admin.panel().textContent();
    const sessions = Number(psql(`SELECT count(*) FROM game.cc30_slot_session WHERE game_id = ${GAME}`));
    rec.step('admin: the panel counts every session of the day, the player among those who played, the auto-lose off', text.includes(`${sessions} phiên`) && text.includes(player.username)
      && text.includes('Auto thua tắt'), text.slice(0, 600));
    await admin.page.screenshot({ path: path.join(rec.dir, 'admin-after.png'), fullPage: true });
    rec.step('admin: no page error', admin.errors.length === 0, admin.errors.slice(0, 6));
  }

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
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `ongdo-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `ongdo${suffix}`, password: 'secret123', displayName: `ods${suffix}` };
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
    let admin = null;
    if (process.env.E2E_ADMIN_URL) {
      const adminContext = await browser.newContext({ viewport: { width: 1280, height: 900 }, ignoreHTTPSErrors: true });
      admin = new Admin(await adminContext.newPage(), rec);
    }
    await run(page, rec, player, admin);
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
