#!/usr/bin/env node
// Acceptance harness for Na Tra (game 421, bundle cc30-natra-9929, service "9929"; docs/THIET-KE-SLOT-CC30.md §11, step J): the real web client, on a machine of its own, against
// a real game host, worker, admin host and database started here (e2e/natra-local.mjs). One player signs up, opens Na Tra from the lobby (its own playGame) and plays through the
// client's own components, never by screen coordinates: the spin button (SlotButton9929.spinClick), the free option (FreespinOption9929.optionClick), the pick board
// (MiniTable9929.autoClick — the client's own auto-open, which then opens the rest by itself), trial play (UIManager.switchMode), the history popups (showBetHistory,
// showJackpotHistory). An admin, in a second browser, signs in to the real admin page and lays the player's next spin from the panel "Slot cc30" of the Mini Slot page.
//   Spin 1   drawn: whatever it opens is played out as a person would.
//   Spin 2   ordered from the admin page: Thiên Kiếp with Lam Hỏa (GRAND) won — the pick board, the pop, the pool back at its seed, the jackpot history.
//   Spin 3   ordered: six Scatters, Đại Chiến chosen; the network lost under the client just as it sends a free spin (it hears nothing more on that socket): the
//            client comes back by itself (its resend, or glt -> state-pushed) and plays on, every step once.
//   Spin 4   drawn, on the socket the client came back on: the jackpots still move on its screen (jud).
//   Spin 5   ordered: six Scatters, Luyện Công chosen; the player leaves for the lobby in the middle and opens Na Tra again: the join hands back the open session
//            and the client plays it to its end.
//   Spin 6   the auto-lose at 100% from the admin page: a blank spin, from the auto-lose; put back to 0.
//   Trial    the tutorial skipped: a trial spin asked of the server (ngt), answered in trial mode, no money moved; trial play left (lgt -> lgtr).
// After every session: its frames one version on each, the session's row, its steps, the wallet in the ledger, the balance pushed (wallet-updated) and shown by the client.
// Contract: docs/HOP-DONG-SLOT-CC30.md.
//
// Environment:
//   BASE_URL            the site (e2e/natra-local.mjs sets it)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_ADMIN_URL       the admin host's own https origin; E2E_ADMIN_USER, E2E_ADMIN_PASSWORD, E2E_ADMIN_OTPAUTH its admin (unset: the orders go in by psql, no admin page)
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/natra-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_SIGNUP_GRANT    what a new player is given (default 10,000,000, as e2e/natra-local.mjs's default)
//   E2E_HSV             1: client patch #33's checks (docs/VA-CLIENT.md #33). Where the sprites wearing HSV_sprite.mtl show — the extra-bet popup, the Thiên
//                       Kiếp board (the mini game), the jackpot panel — the scene is paused (it still draws), every such sprite must have a material with a
//                       pass, and the graphics device must count more triangles with them on than off; a shot with them on and one with them off. Needs a
//                       client with #33 (E2E_CLIENT_ROOT of e2e/natra-local.mjs); without it the effect is lost, the material has no pass and nothing is drawn.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const NATRA = 421;
const SERVICE = '9929';
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const HSV = process.env.E2E_HSV === '1';
const JOIN_MS = 180_000;
const SESSION_MS = 300_000;
// The client's defaults (Config9929: DEFAULT_BET "1", DEFAULT_EXTRA_BET "5"): 25 a coin, 88 coins.
const BET_ID = '15';
const TOTAL_BET = 25 * 88;
const TIERS = ['MINI', 'MINOR', 'MAJOR', 'GRAND'];
// The seeds at ×1 (docs/HOP-DONG-SLOT-CC30.md §10): 200, 2,000, 20,000, 200,000 coins of 25.
const SEED = { MINI: 5_000, MINOR: 50_000, MAJOR: 500_000, GRAND: 5_000_000 };
// The client's scenes (CustomEnum.ts SlotSceneType) and modes (GameMode).
const SCENE = { JackpotHistory: 4, BetHistory: 5, IntroBonusGame: 9, ExtraBetPopup: 12 };
const MODE = { Normal: 0, Free: 1, Bonus: 2, TopUp: 3 };
// Na Tra's orders (Games.Slots.NaTra.NaTraOrders), and their names on the admin page.
const ORDER = { JackpotPick: 1, FreeOption: 2 };
const ORDER_NAMES = { 1: 'Thiên Kiếp + hũ trúng', 2: '≥ 6 Scatter (vào màn chọn)', 3: '15 Scatter (hũ cao)', 4: 'Không trúng gì' };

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
    main() { return this.anyComponent('Director9929'); },
    gui() { return this.anyComponent('UIManager9929'); },
    // ---- Client patch #33: the sprites wearing HSV_sprite.mtl (uuid 5eb25688-…), whose effect (b0e039eb-…) the restored client had lost.
    hsvSprites() {
      const kind = this.cls('cc.Sprite');
      const scene = window.cc && cc.director.getScene();
      if (!kind || !scene) return [];
      return scene.getComponentsInChildren(kind).filter((s) => s.enabled && s.node.activeInHierarchy && s.customMaterial
        && (s.customMaterial._uuid === '5eb25688-3811-42ce-b82a-6e12489a421e' || s.customMaterial.name === 'HSV_sprite'));
    },
    // Resolves once n more frames have been drawn.
    frames(n) {
      return new Promise((resolve) => {
        let left = n;
        const drawn = () => {
          left -= 1;
          if (left <= 0) resolve();
          else cc.director.once(cc.Director.EVENT_AFTER_DRAW, drawn);
        };
        cc.director.once(cc.Director.EVENT_AFTER_DRAW, drawn);
      });
    },
    // The last frame as the graphics device counted it.
    counted() {
      const device = cc.director.root.device;
      return { triangles: device.numTris, drawCalls: device.numDrawCalls };
    },
    // The scene stops moving and still draws: the frame with the sprites on, and what they are drawn with.
    async hsvFreeze() {
      cc.director.pause();
      await this.frames(3);
      const sprites = this.hsvSprites();
      const material = (s) => (s.getMaterialInstance ? s.getMaterialInstance(0) : null) || s.customMaterial;
      return {
        ...this.counted(),
        sprites: sprites.length,
        // A material without a pass (its effect lost) draws nothing: the cause patch #33 removes.
        withPasses: sprites.filter((s) => { const m = material(s); return Boolean(m && m.passes && m.passes.length > 0); }).length,
        nodes: [...new Set(sprites.map((s) => s.node.name))].slice(0, 16),
      };
    },
    // The same frame with them off.
    async hsvHide() {
      this.hsvHidden = this.hsvSprites();
      for (const s of this.hsvHidden) s.enabled = false;
      await this.frames(3);
      return this.counted();
    },
    // Back on, and the scene moving again.
    async hsvThaw() {
      for (const s of this.hsvHidden || []) s.enabled = true;
      this.hsvHidden = null;
      await this.frames(1);
      if (cc.director.isPaused()) cc.director.resume();
      return true;
    },
    showExtraBet() { this.gui().showCutScene(12, true); return true; },
    hideExtraBet() { this.gui().hideCutScene(12, null, true); return true; },
    normal() { return this.anyComponent('SlotDirector9929'); },
    button() { return this.anyComponent('SlotButton9929'); },
    state() {
      const main = this.main();
      const gui = this.gui();
      const normal = this.normal();
      const button = this.button();
      const store = main && main.dataStore;
      return {
        joined: Boolean(button && button.isJoinGameSuccess),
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
    option(n) {
      const o = this.component('FreespinOption9929');
      const child = o && o.options ? o.options.children[n - 1] : null;
      const button = child ? child.getComponent('cc.Button') : null;
      if (!button || !button.interactable) return false;
      o.optionClick(null, n);
      return true;
    },
    pick() {
      const main = this.main();
      const gui = this.gui();
      const table = this.component('MiniTable9929');
      const director = this.anyComponent('MiniDirector9929');
      if (!main || !table || !director || director.isWaitingResult || gui.isShowingCutScene(9) || main.dataStore.currentGameMode !== 2) return false;
      if (!(main.dataStore.playSession.bonusGameRemain > 0)) return false;
      table.autoClick();
      return true;
    },
    // The jackpot's panel counts the pop up and waits for the player's tap to collect it — by itself only in auto-spin (JackpotWin.ts startUpdateWinAmount, onClick).
    jackpotShown() { return Boolean(this.component('JackpotWin9929')); },
    tapJackpot() {
      const panel = this.component('JackpotWin9929');
      if (!panel || !panel.isUpdating || !panel.skippable || panel.speedUp) return false;
      panel.onClick();
      return true;
    },
    showBetHistory() { this.gui().showBetHistory(); return true; },
    showJackpotHistory() { this.gui().showJackpotHistory(); return true; },
    historyRows() {
      return this.components('SlotBetCellHistory9929').concat(this.components('SlotBetCellHistory')).filter((c, i, all) => all.indexOf(c) === i && c.sessionId).map((c) => c.sessionId);
    },
    openHistoryRow() {
      const cell = this.components('SlotBetCellHistory9929').concat(this.components('SlotBetCellHistory')).find((c) => c.sessionId);
      if (!cell) return null;
      cell.onClickDetail();
      return cell.sessionId;
    },
    // A tab of a session's detail, as its button shows it (SlotBetHistoryDetail9929.onShowGameMode: 1 Normal, 2 Free, 4 Bonus, 5 Topup, the first of
    // each): the tab asks its step of the server unless it has it (requestDetail).
    historyTab(mode) {
      const detail = this.component('SlotBetHistoryDetail9929');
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
    // The guide of trial play as a person leaves it: its own "BỎ QUA HƯỚNG DẪN" once it shows (TutorialMgr9929.buttonSkip; skipTutorial:
    // the popup of the symbols it opened closed, the recorded sessions skipped, the guide hidden — TutorialMgr.ts:376-390).
    guide() { return this.component('TutorialMgr9929') || this.anyComponent('TutorialMgr9929'); },
    guideShown() { const guide = this.guide(); return Boolean(guide && guide.buttonSkip && guide.buttonSkip.active); },
    skipGuide() {
      const guide = this.guide();
      if (!guide || !guide.buttonSkip || !guide.buttonSkip.active) return false;
      guide.skipTutorial();
      return true;
    },
    backToLobby() { cc.director.emit('INTEGRATION_BACK_TO_LOBBY'); return true; },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
  };
}

function attach(page, rec) {
  page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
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

/**
 * Client patch #33, where the sprites wearing HSV_sprite show: the scene paused, the device's triangles with them on and off, a shot of each.
 * Their material must have a pass and they must draw (more triangles on than off).
 */
async function hsvLook(page, rec, label, name) {
  const on = await page.evaluate(() => window.__nt.hsvFreeze());
  await shot(page, rec, `hsv-${name}-on`);
  const off = await page.evaluate(() => window.__nt.hsvHide());
  await shot(page, rec, `hsv-${name}-off`);
  await page.evaluate(() => window.__nt.hsvThaw());
  const look = { ...on, trianglesOff: off.triangles, hsvTriangles: on.triangles - off.triangles };
  rec.step(`#33 ${label}: ${on.sprites} sprites wear HSV_sprite, each with a material that has a pass`, on.sprites > 0 && on.withPasses === on.sprites, look);
  rec.step(`#33 ${label}: they draw — the device counts more triangles with them on than off`, look.hsvTriangles > 0, look);
  return look;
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
  let chose = false;
  let lastNewAt = Date.now();
  let lastPickAt = 0;
  const deadline = Date.now() + SESSION_MS;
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
    if (!chose && Array.isArray(newest.data.fso)) chose = await page.evaluate((n) => window.__nt.option(n), plan.option ?? 1);
    // The pick board: its first box opened as the client's own auto-open does (it opens the rest itself, half a second apart); again only if nothing moves.
    if ((Number(newest.data.s) === 4 || String(newest.data.bg) === '1') && Date.now() - lastPickAt > 10_000 && Date.now() - lastNewAt > (lastPickAt === 0 ? 0 : 10_000)) {
      if (await page.evaluate(() => window.__nt.pick())) lastPickAt = Date.now();
    }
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
    WHERE p.game_id = ${NATRA} AND p.bet_level = ${betLevel} AND p.tier = ${TIERS.indexOf(tier) + 1}`));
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
  rec.step(`${label}: wallet-updated told the balance`, await rec.next('in', 'wallet-updated', (d) => Number(d.amount) === balance, frames[0].atMs - 2_000, STEP_MS),
    rec.heard('in', 'wallet-updated', frames[0].atMs - 2_000).map((m) => m.data.amount));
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

  async openMiniSlot() {
    // "Chỉnh cầu" opens and closes its list (App.tsx ctrlOpen): clicked only while Mini Slot is not in sight.
    const item = this.page.locator('.nav-item', { hasText: 'Mini Slot' }).first();
    if (!(await item.isVisible())) await this.page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
    await item.click();
    return until(() => this.panel().locator('tbody tr').count().then(async (n) => {
      if (n === 0) return null;
      const cells = await this.panel().locator('td').allTextContents();
      return cells.some((t) => t.trim() === '×1000') ? cells : null;
    }), STEP_MS);
  }

  async order(username, kind, tier) {
    const panel = this.panel();
    await panel.locator('input[placeholder="Tên đăng nhập"]').fill(username);
    // The panel names each order (Cc30SlotPanel.tsx VERSIONS): chosen by its name, as a person does.
    await panel.locator('select').first().selectOption({ label: ORDER_NAMES[kind] });
    if (tier) await panel.locator('select').nth(1).selectOption(String(tier));
    await panel.locator('button', { hasText: 'Đặt lệnh lượt kế' }).click();
  }

  async autoLose(percent) {
    const row = this.page.locator('tr', { has: this.page.locator('.id', { hasText: `#${NATRA} · Slot cc30` }) });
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
    rec.step('admin: "Chỉnh cầu → Mini Slot" shows the panel "Slot cc30" with Na Tra\'s 28 jackpots', cells && cells.filter((t) => /^[0-9.]+$/.test(t.trim())).length >= 28, cells?.slice(0, 12));
    await admin.page.screenshot({ path: path.join(rec.dir, 'admin-panel.png'), fullPage: true });
  }

  // ---- The game, from the lobby.
  const joinSince = rec.now();
  await page.evaluate((gid) => window.__nt.lobby().playGame(gid), NATRA);
  const jg = await rec.next('out', 'jg', null, joinSince, JOIN_MS);
  const joined = jg && await rec.next('in', 'client-join-game-result', (d) => d.cId === jg.data.cId, joinSince, STEP_MS);
  if (!rec.step('Na Tra opens from the lobby and joins (jg -> client-join-game-result)', joined, { sockets: rec.sockets, jg: jg?.data, errors: rec.pageErrors.slice(-5) })) return;
  rec.step('jg: the service, a command id, the short keys', jg.data.sId === SERVICE && typeof jg.data.cId === 'string' && jg.data.tkn && jg.data.token === undefined && jg.data.serviceId === undefined,
    { ...jg.data, tkn: jg.data.tkn ? '(token)' : jg.data.tkn });
  const jr = joined.data;
  const keys = Object.keys(jr.jp ?? {});
  rec.step('the join: the bets, the extra bets, 28 jackpots, the channel, no open session', jr.exD?.mb === '1;25,2;125,3;250,4;1250,5;2500,6;12500,7;25000'
    && jr.exD?.eb === '1;8,2;18,3;38,4;68,5;88' && keys.length === 28 && keys.every((k) => /^9929_[1-7]_(MINI|MINOR|MAJOR|GRAND)$/.test(k))
    && jr.gCN === 'presence-9929-jackpot' && jr[String(playerId)] === undefined, { exD: jr.exD, keys: keys.length, gCN: jr.gCN });
  // A pool is shown as what it pays: what its account holds, its seed before its first spin brings it there (Cc30SlotPoolReader).
  rec.step('the join: each jackpot as it would pay — what the ledger holds, the seed before the first spin', TIERS.every((tier) => Number(jr.jp[poolKey(1, tier)]) === Math.max(SEED[tier], poolBalance(1, tier))),
    TIERS.map((tier) => [jr.jp[poolKey(1, tier)], poolBalance(1, tier)]));
  if (!rec.step('the game is on screen, ready to spin (the extra-bet popup gone by itself)', await waitFor(page, () => window.__nt.ready(), null, JOIN_MS), await page.evaluate(() => window.__nt.state()))) return;
  if (HSV) {
    // The popup as the client opens it at a join (Director9929.ts:49: guiMgr.showCutScene(ExtraBetPopup, true)), its opening played.
    await page.evaluate(() => window.__nt.showExtraBet());
    await waitFor(page, () => window.__nt.state().extraBetPopup, null, STEP_MS);
    await sleep(2_500);
    await hsvLook(page, rec, 'the extra-bet popup', 'extra-bet');
    await page.evaluate(() => window.__nt.hideExtraBet());
    rec.step('#33 the extra-bet popup closed again, the game ready to spin', await waitFor(page, () => window.__nt.ready(), null, STEP_MS), await page.evaluate(() => window.__nt.state()));
  }
  const state = await page.evaluate(() => window.__nt.state());
  rec.step(`the client's bet: ×1, extra 88 — ${TOTAL_BET} a spin`, state.betKey === '1' && state.extraKey === '5' && state.totalBet === TOTAL_BET, state);
  rec.step('the client shows the grant', await waitFor(page, (b) => window.__nt.wallet() === b, SIGNUP_GRANT, STEP_MS), await page.evaluate(() => window.__nt.wallet()));
  await shot(page, rec, 'joined');

  // ---- Spin 1: drawn.
  const ng1 = await spin(page, rec);
  if (!rec.step('spin 1: the button sends ng with the bet id', ng1 && ng1.data.bId === BET_ID && ng1.data.sId === SERVICE && typeof ng1.data.cId === 'string', ng1?.data && { ...ng1.data, tkn: '(token)' })) return;
  const first1 = await rec.next('in', 'state-updated', (d) => d.cId === ng1.data.cId, ng1.atMs, STEP_MS);
  if (!rec.step('spin 1: answered for its command, version 1 of a new session, 15 symbols', first1 && Number(first1.data.v) === 1 && Number(first1.data.s) === 1
    && Array.isArray(first1.data.mx) && first1.data.mx.length === 15 && /^[0-9a-f-]{36}$/.test(first1.data.id), first1?.data)) return;
  await sleep(1_500);
  await shot(page, rec, 'spin-1');
  const played1 = await playOut(page, rec, first1);
  await settle(page, rec, 'spin 1', played1, ledger, { source: 1 });
  const jud1 = await rec.next('in', 'jud', (d) => d && typeof d === 'object' && poolKey(1, 'MINI') in d, ng1.atMs, 15_000);
  rec.step('the jackpots move on screen after a paid spin (jud on the channel)', jud1 && Number(jud1.data[poolKey(1, 'MINI')]) === poolBalance(1, 'MINI'), { jud: jud1?.data, ledger: poolBalance(1, 'MINI') });

  // ---- Spin 2: Thiên Kiếp with Lam Hỏa, ordered from the admin page.
  const grandBefore = poolBalance(1, 'GRAND');
  if (admin) {
    await admin.openMiniSlot();
    await admin.order(player.username, ORDER.JackpotPick, 4);
    const waiting = await until(() => psql(`SELECT kind || ' ' || coalesce(tier, 0) || ' ' || created_by FROM game.cc30_slot_force WHERE game_id = ${NATRA} AND player_id = ${playerId} AND status = 1`) || null, STEP_MS);
    rec.step('admin: "Đặt lệnh lượt kế" — Thiên Kiếp + Lam Hỏa waits for the player\'s next spin, by this admin', waiting === `1 4 admin:${process.env.E2E_ADMIN_USER}`, waiting);
  } else {
    psql(`INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${NATRA}, ${playerId}, ${ORDER.JackpotPick}, 4, 'e2e')`);
  }
  const ng2 = await spin(page, rec);
  const first2 = ng2 && await rec.next('in', 'state-updated', (d) => d.cId === ng2.data.cId, ng2.atMs, STEP_MS);
  if (!rec.step('spin 2: Thiên Kiếp opens (bg 1, bRe 1)', first2 && String(first2.data.bg) === '1' && Number(first2.data.bRe) === 1, first2?.data)) return;
  let boardShot = false;
  const played2 = await playOut(page, rec, first2, {
    onFrame: async (frame) => {
      if (!boardShot && Number(frame.data.s) === 4) {
        boardShot = true;
        await sleep(400);
        await shot(page, rec, 'thien-kiep-board');
        if (HSV) await hsvLook(page, rec, 'the Thiên Kiếp board (the mini game)', 'mini-game');
      }
    },
  });
  const picks = played2.frames.slice(1);
  rec.step('spin 2: every pick a box of its own (mg cOp), answered as Thiên Kiếp (s 4)', picks.length >= 3 && picks.every((f) => Number(f.data.s) === 4)
    && new Set(rec.heard('out', 'mg', ng2.atMs).map((m) => m.data.cOp)).size === rec.heard('out', 'mg', ng2.atMs).length, picks.map((f) => [f.data.v, f.data.bv]));
  const pop = played2.frames.at(-1).data;
  const popEntry = Array.isArray(pop.jp) ? String(pop.jp.at(-1)) : '';
  const [popKey, popAmount] = popEntry.split(';');
  await sleep(2_000);
  await shot(page, rec, 'thien-kiep-end');
  rec.step('spin 2: the panel of the jackpot comes up, counting the pop', await waitFor(page, () => window.__nt.jackpotShown(), null, 60_000));
  await sleep(4_000);
  await shot(page, rec, 'thien-kiep-won');
  if (HSV) await hsvLook(page, rec, 'the jackpot panel (the cutscene, its fires in Lam Hỏa\'s colours)', 'jackpot');
  const row2 = await settle(page, rec, 'spin 2', played2, ledger, { source: 2 });
  const popStep = psql(`SELECT jackpot_tier || ' ' || jackpot_won || ' ' || boost FROM game.cc30_slot_step WHERE session_id = ${row2.id} AND jackpot_tier IS NOT NULL`).split(' ').map(Number);
  rec.step('spin 2: Lam Hỏa popped — the frame\'s jp is what the pool held and the house added on top', popKey === poolKey(1, 'GRAND') && popStep[0] === 4
    && Math.round(Number(popAmount)) === popStep[1] + popStep[2] && popStep[1] >= grandBefore, { popEntry, popStep, grandBefore });
  rec.step('spin 2: the order was the session\'s', psql(`SELECT status || ' ' || applied_session_id FROM game.cc30_slot_force WHERE game_id = ${NATRA} AND player_id = ${playerId} AND kind = 1`) === `2 ${row2.id}`);
  rec.step('spin 2: the pool is back at its seed', poolBalance(1, 'GRAND') === SEED.GRAND, poolBalance(1, 'GRAND'));
  const jud2 = await rec.next('in', 'jud', (d) => d && Number(d[poolKey(1, 'GRAND')]) === SEED.GRAND, ng2.atMs, 15_000);
  rec.step('spin 2: the channel tells the pool back at its seed (jud)', jud2, rec.heard('in', 'jud', ng2.atMs).map((m) => m.data[poolKey(1, 'GRAND')]));
  if (admin) {
    const applied = await until(() => admin.panel().locator('.pill', { hasText: `Đã áp · phiên #${row2.id}` }).count().then((n) => n > 0 || null), STEP_MS);
    rec.step('admin: the order shows applied to the session', applied);
  }
  // The jackpot history: the pop, under the player's name.
  const jhSince = rec.now();
  await page.evaluate(() => window.__nt.showJackpotHistory());
  const jh = await rec.call('/cc30/jackpothistory/slot', jhSince);
  const jhRow = jh?.body?.data?.find?.((r) => r.dn === player.displayName);
  rec.step('the jackpot history asks jackpothistory/slot (kts_9929) and lists the pop under the player\'s name', jh?.status === 200 && jh.query.serviceId === `kts_${SERVICE}`
    && jhRow && jhRow.jpType === 'GRAND' && jhRow.jpAmt === popStep[1] + popStep[2] && jhRow.betAmt === TOTAL_BET && typeof jhRow.time === 'number', { status: jh?.status, query: jh?.query, row: jhRow });
  await sleep(1_500);
  await shot(page, rec, 'popup-jackpot-history');
  await page.evaluate((t) => window.__nt.hide(t), SCENE.JackpotHistory);
  await sleep(800);

  // ---- Spin 3: Đại Chiến, the network lost as a free spin goes out.
  psql(`INSERT INTO game.cc30_slot_force (game_id, player_id, kind, created_by) VALUES (${NATRA}, ${playerId}, ${ORDER.FreeOption}, 'e2e')`);
  const ng3 = await spin(page, rec);
  const first3 = ng3 && await rec.next('in', 'state-updated', (d) => d.cId === ng3.data.cId, ng3.atMs, STEP_MS);
  if (!rec.step('spin 3: six Scatters or more — the free option (fso [1, 2])', first3 && JSON.stringify(first3.data.fso) === '[1,2]', first3?.data)) return;
  let dropped = null;
  const socketsBefore = rec.sockets;
  const played3 = await playOut(page, rec, first3, {
    option: 1,
    onFrame: async (frame) => {
      if (Number(frame.data.v) === 2) await shot(page, rec, 'dai-chien-chosen');
      // After the first free spin's answer: the next free spin is the one that goes out into a dead network.
      if (!dropped && Number(frame.data.v) === 3) {
        dropped = { atMs: rec.now(), armed: await page.evaluate(() => window.__nt.armDeafDrop()) };
        rec.droppedAt = dropped.atMs;
      }
    },
  });
  rec.step('spin 3: Đại Chiến — fo opt 1, then free spins (fg, s 2 opt 1)', rec.heard('out', 'fo', ng3.atMs).some((m) => Number(m.data.opt) === 1)
    && played3.frames.length >= 4 && played3.frames.slice(2).every((f) => Number(f.data.s) === 2), played3.frames.map((f) => [f.data.v, f.data.s, f.data.opt]));
  const deafAt = await page.evaluate(() => window.__nt.deafAt);
  const lost = dropped && rec.heard('out', 'fg', dropped.atMs)[0];
  rec.step('spin 3: the network died as a free spin went out (nothing more reached the client on that socket)', dropped?.armed >= 1 && deafAt && lost, { dropped, deafAt, lost: lost?.data?.cId });
  rec.step('spin 3: the client came back on a new socket', rec.sockets > socketsBefore, { before: socketsBefore, after: rec.sockets });
  if (lost) {
    const resent = rec.heard('out', 'fg', lost.atMs + 1).filter((m) => m.data.cId === lost.data.cId && m.socket !== lost.socket);
    const asked = rec.heard('out', 'glt', lost.atMs);
    const pushed = rec.heard('in', 'state-pushed', lost.atMs).filter((m) => m.data.cIdt === lost.data.cId);
    rec.step('spin 3: the client asked again for what it never heard — the same command resent, or glt answered by state-pushed for it', resent.length > 0 || pushed.length > 0,
      { resent: resent.length, glt: asked.length, pushed: pushed.length });
    rec.step('spin 3: the lost free spin played once', Number(psql(`SELECT count(*) FROM game.cc30_slot_step WHERE player_id = ${playerId} AND command_id = '${lost.data.cId}'`)) === 1);
  }
  await sleep(1_500);
  await shot(page, rec, 'dai-chien-end');
  await settle(page, rec, 'spin 3', played3, ledger, { source: 2 });

  // ---- Spin 4: drawn, on the socket the client came back on: the channel still reaches it.
  const ng4 = await spin(page, rec);
  const first4 = ng4 && await rec.next('in', 'state-updated', (d) => d.cId === ng4.data.cId, ng4.atMs, STEP_MS);
  if (!rec.step('spin 4: a spin on the new socket', first4, ng4?.data?.cId)) return;
  const played4 = await playOut(page, rec, first4);
  await settle(page, rec, 'spin 4', played4, ledger, { source: 1 });
  const jud4 = await rec.next('in', 'jud', (d) => d && typeof d === 'object' && poolKey(1, 'MINI') in d, ng4.atMs, 15_000);
  rec.step('spin 4: the jackpots still move on screen after the reconnection (jud)', jud4 && jud4.socket === ng4.socket, { jud: jud4?.data, socket: jud4?.socket, spinSocket: ng4.socket });

  // ---- Spin 5: Luyện Công, left for the lobby in the middle, played to its end after coming back.
  psql(`INSERT INTO game.cc30_slot_force (game_id, player_id, kind, created_by) VALUES (${NATRA}, ${playerId}, ${ORDER.FreeOption}, 'e2e')`);
  const ng5 = await spin(page, rec);
  const first5 = ng5 && await rec.next('in', 'state-updated', (d) => d.cId === ng5.data.cId, ng5.atMs, STEP_MS);
  if (!rec.step('spin 5: the free option again', first5 && JSON.stringify(first5.data.fso) === '[1,2]', first5?.data)) return;
  let left = null;
  let muted = null;
  const played5 = await playOut(page, rec, first5, {
    option: 2,
    onFrame: async (frame) => {
      // The option chosen: the answer to the first Luyện Công spin is lost on its way, its ack not — the client waits it out (5 s), then asks (glt).
      if (!muted && Number(frame.data.v) === 2) {
        muted = { atMs: rec.now(), armed: await page.evaluate(() => window.__nt.armLostAnswer()) };
        return;
      }
      if (left || Number(frame.data.v) !== 4) return;
      // Two Luyện Công spins played: the player leaves for the lobby before the client asks for the next.
      await shot(page, rec, 'luyen-cong');
      left = { atMs: rec.now(), version: 4 };
      rec.droppedAt = left.atMs;
      await page.evaluate(() => window.__nt.backToLobby());
      left.lobby = await waitFor(page, () => {
        const s = window.__nt.lobbyState();
        // The lobby's scene is "game" (Define.ts SceneName.lobby).
        return s.loggedIn && s.scene === 'game';
      }, null, 60_000);
      left.open = psql(`SELECT status || ' ' || version || ' ' || next_command FROM game.cc30_slot_session WHERE public_id = '${frame.data.id}'`);
      await sleep(2_000);
      left.rejoinSince = rec.now();
      await page.evaluate((gid) => window.__nt.lobby().playGame(gid), NATRA);
      const again = await rec.next('out', 'jg', null, left.rejoinSince, JOIN_MS);
      left.join = again && await rec.next('in', 'client-join-game-result', (d) => d.cId === again.data.cId, left.rejoinSince, STEP_MS);
    },
  });
  rec.step('spin 5: Luyện Công — fo opt 2, then its spins (fg, s 2 opt 2)', rec.heard('out', 'fo', ng5.atMs).some((m) => Number(m.data.opt) === 2)
    && played5.frames.slice(2).every((f) => Number(f.data.s) === 2 && Number(f.data.opt) === 2), played5.frames.map((f) => [f.data.v, f.data.s, f.data.opt]));
  const lostFg = muted && rec.heard('out', 'fg', muted.atMs)[0];
  const glt = lostFg && rec.heard('out', 'glt', lostFg.atMs)[0];
  const pushed = glt && rec.heard('in', 'state-pushed', glt.atMs).find((m) => m.data.cIdt === lostFg.data.cId);
  rec.step('spin 5: an answer lost (its ack heard): the client waits, asks glt, and takes the state-pushed for its command', muted?.armed >= 1 && await page.evaluate(() => window.__nt.mutedAt)
    && glt && glt.data.stateType === SERVICE && pushed && Number(pushed.data.v) === 3 && glt.atMs - lostFg.atMs >= 4_000,
  { muted, lost: lostFg?.data?.cId, gltAfterMs: glt && lostFg ? glt.atMs - lostFg.atMs : null, glt: glt?.data && { ...glt.data, tkn: '(token)' }, pushed: pushed?.data?.v });
  rec.step('spin 5: the lost spin played once, never resent', lostFg && rec.heard('out', 'fg', lostFg.atMs + 1).every((m) => m.data.cId !== lostFg.data.cId)
    && Number(psql(`SELECT count(*) FROM game.cc30_slot_step WHERE player_id = ${playerId} AND command_id = '${lostFg.data.cId}'`)) === 1);
  rec.step('spin 5: the player was back in the lobby, the session open (status 1, version 4, waiting for fg)', left?.lobby && left.open === '1 4 3', left && { lobby: left.lobby, open: left.open });
  const resume = left?.join?.data?.[String(playerId)];
  rec.step('spin 5: the join hands back the open session (isF "F")', resume && resume.isF === 'F', resume);
  rec.step('spin 5: the client played it on after coming back', played5.frames.at(-1).data.isF === 'T' && played5.frames.filter((f) => f.atMs > (left?.rejoinSince ?? Infinity)).length >= 1,
    played5.frames.map((f) => [f.data.v, f.socket]));
  await sleep(1_500);
  await shot(page, rec, 'luyen-cong-end');
  await settle(page, rec, 'spin 5', played5, ledger, { source: 2 });

  // ---- The bet history: every session, one opened.
  const bhSince = rec.now();
  await page.evaluate(() => window.__nt.showBetHistory());
  const bh = await rec.call('/cc30/history/getHistoryUserSpins', bhSince);
  rec.step('the bet history asks getHistoryUserSpins and has the five sessions', bh?.status === 200 && bh.query.serviceId === SERVICE && bh.body?.data?.total === 5
    && bh.body.data.resultList.length === 5, { status: bh?.status, query: bh?.query, total: bh?.body?.data?.total });
  rec.step('the popup lists them', await waitFor(page, () => window.__nt.historyRows().length >= 5, null, STEP_MS), await page.evaluate(() => window.__nt.historyRows()));
  await sleep(1_000);
  await shot(page, rec, 'popup-bet-history');
  const detailSince = rec.now();
  const opened = await page.evaluate(() => window.__nt.openHistoryRow());
  const summary = await rec.call('/cc30/history/getHistoryUserSpinSummary', detailSince);
  rec.step('a row opened: its summary (psId)', opened && summary?.status === 200 && summary.query.psId === opened && Array.isArray(summary.body?.data?.scroll), { opened, status: summary?.status, query: summary?.query });
  await sleep(1_500);
  const normalSince = rec.now();
  const tabs = await page.evaluate(() => window.__nt.historyTab(1));
  const details = await rec.call('/cc30/history/getHistoryUserSpinDetails', normalSince);
  rec.step('…its Normal tab asks the paid spin (getHistoryUserSpinDetails)', tabs && details?.status === 200 && details.query.psId === opened && Number(details.query.from) === tabs.normal
    && details.body?.data?.resultList?.length === 1, { tabs, status: details?.status, query: details?.query });
  await sleep(1_500);
  await shot(page, rec, 'popup-bet-detail');
  if (tabs?.topUp?.length) {
    const topUpSince = rec.now();
    await page.evaluate(() => window.__nt.historyTab(5));
    const topUp = await rec.call('/cc30/history/getHistoryUserSpinDetails', topUpSince);
    rec.step('…its first Topup tab asks that step', topUp?.status === 200 && Number(topUp.query.from) === tabs.topUp[0] && topUp.body?.data?.resultList?.length === 1,
      { status: topUp?.status, query: topUp?.query });
    await sleep(1_500);
    await shot(page, rec, 'popup-bet-detail-topup');
  }
  await page.evaluate((t) => window.__nt.hide(t), SCENE.BetHistory);
  await sleep(800);

  // ---- Spin 6: the auto-lose at 100%, from the admin page.
  if (admin) {
    await admin.autoLose(100);
    rec.step('admin: auto-lose saved at 100%', await until(() => (psql(`SELECT coalesce((SELECT auto_lose_bp FROM game.cc30_slot_lever WHERE game_id = ${NATRA}), -1)`) === '10000' ? true : null), STEP_MS));
    const ng6 = await spin(page, rec);
    const first6 = ng6 && await rec.next('in', 'state-updated', (d) => d.cId === ng6.data.cId, ng6.atMs, STEP_MS);
    if (rec.step('spin 6: a spin under the auto-lose', first6, ng6?.data?.cId)) {
      const played6 = await playOut(page, rec, first6);
      const row6 = await settle(page, rec, 'spin 6', played6, ledger, { source: 3 });
      rec.step('spin 6: blank — nothing won, nothing opened', row6.won === 0 && row6.version === 1, row6);
    }
    await admin.autoLose(0);
    rec.step('admin: auto-lose put back to 0', await until(() => (psql(`SELECT coalesce((SELECT auto_lose_bp FROM game.cc30_slot_lever WHERE game_id = ${NATRA}), -1)`) === '0' ? true : null), STEP_MS));
  }

  // ---- Trial play: the tutorial skipped, a trial spin of the server's.
  const sessionsBefore = psql(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId}`);
  const balanceBefore = mainBalance(playerId);
  // The recorded sessions skipped in the same breath as the switch: the tutorial starts after a delay (TutorialControl.activeTutorial,
  // delayToStart) and may spin by itself — once skipped, that spin asks the server too, and is the one awaited; else the button's.
  const trialSince = rec.now();
  rec.step('trial: the client switches to trial play', await page.evaluate(() => {
    const on = window.__nt.switchMode();
    window.__nt.skipTutorial();
    return on;
  }) === true);
  // The guide starts after its delay (TutorialControl.activeTutorial, delayToStart) and opens its first lesson over the game: skipped as a
  // person skips it, with its own button.
  const guided = await waitFor(page, () => window.__nt.guideShown(), null, 20_000);
  await shot(page, rec, 'trial-guide');
  rec.step('trial: the guide shows, and is skipped with its own button (BỎ QUA HƯỚNG DẪN)', guided && await page.evaluate(() => window.__nt.skipGuide())
    && await waitFor(page, () => !window.__nt.guideShown() && !window.__nt.state().extraBetPopup, null, STEP_MS), await page.evaluate(() => window.__nt.state()));
  await sleep(1_000);
  await shot(page, rec, 'trial');
  const ngt = await rec.next('out', 'ngt', null, trialSince, 2_000) ?? await spin(page, rec, 'ngt');
  const firstT = ngt && await rec.next('in', 'state-updated', (d) => d.cId === ngt.data.cId, ngt.atMs, STEP_MS);
  rec.step('trial: the spin asks the server (ngt) and is answered in trial mode', firstT && firstT.data.isTrialMode === true && Array.isArray(firstT.data.wallet)
    && Object.keys(firstT.data.trialJpl ?? {}).length === 28 && Number(firstT.data.v) === 1, firstT?.data);
  if (firstT) {
    const playedT = await playOut(page, rec, firstT, { option: 1 });
    rec.step('trial: the trial session plays to its end, every step in trial mode', playedT.frames.at(-1).data.isF === 'T' && playedT.frames.every((f) => f.data.isTrialMode === true),
      playedT.frames.map((f) => [f.data.v, f.data.s, f.data.isTrialMode]));
    await clientIdle(page, rec, 90_000);
  }
  await shot(page, rec, 'trial-spun');
  rec.step('trial: no session, no money', psql(`SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId}`) === sessionsBefore && mainBalance(playerId) === balanceBefore);
  const leaveSince = rec.now();
  rec.step('trial: back to real play', await page.evaluate(() => window.__nt.switchMode()) === false);
  const lgt = await rec.next('out', 'lgt', null, leaveSince, STEP_MS);
  rec.step('trial: left (lgt -> lgtr status "0")', lgt && await rec.next('in', 'lgtr', (d) => d.status === '0', leaveSince, STEP_MS), lgt?.data && { ...lgt.data, tkn: '(token)' });
  rec.step('trial: the client shows the real balance again', await waitFor(page, (b) => window.__nt.wallet() === b, balanceBefore, STEP_MS), await page.evaluate(() => window.__nt.wallet()));

  // ---- The admin page after it all.
  if (admin) {
    await admin.openMiniSlot();
    await sleep(6_000);
    const text = await admin.panel().textContent();
    const sessions = Number(psql(`SELECT count(*) FROM game.cc30_slot_session WHERE game_id = ${NATRA}`));
    rec.step('admin: the panel counts every session of the day, the player among those who played, the auto-lose off', text.includes(`${sessions} phiên`) && text.includes(player.username)
      && text.includes('Auto thua tắt'), text.slice(0, 600));
    await admin.page.screenshot({ path: path.join(rec.dir, 'admin-after.png'), fullPage: true });
    rec.step('admin: every order and lever change audited', psql("SELECT string_agg(action, ',' ORDER BY id) FROM audit.event WHERE action LIKE 'cc30slot.%'")
      === 'cc30slot.order.set,cc30slot.autolose.set,cc30slot.autolose.set', psql("SELECT string_agg(action, ',' ORDER BY id) FROM audit.event WHERE action LIKE 'cc30slot.%'"));
    await admin.page.setViewportSize({ width: 400, height: 860 });
    await sleep(800);
    const narrow = await admin.page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
    rec.step('admin: at 400 px the page is no wider than the screen', narrow.page <= narrow.screen, narrow);
    await admin.page.screenshot({ path: path.join(rec.dir, 'admin-phone.png'), fullPage: true });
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
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `natra-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `natra${suffix}`, password: 'secret123', displayName: `nts${suffix}` };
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
    if (failed && page) await page.screenshot({ path: path.join(dir, 'at-failure.png') }).catch(() => {});
    await rec.save().catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
