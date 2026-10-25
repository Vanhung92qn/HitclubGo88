#!/usr/bin/env node
// Acceptance harness for Bầu Cua, both versions (docs/THIET-KE-BAU-CUA.md §6, §12 step 7): a real browser drives the real web
// client against BASE_URL — two players, each on a device of its own, sign up once and play one round of each version,
// opened from the lobby the client's own way (LobbyViewController.playGame): Lộc Thú (gid 16, bundle baucualocthu, the Dual
// socket /ws/dual; docs/HOP-DONG-DUAL.md) and then the classic game (gid 12, bundle baucua, its own socket /ws/bc;
// docs/HOP-DONG-BAU-CUA.md §9). The client is driven through its own components (cc.js.getClassByName), never by screen
// coordinates: a chip chosen on its ChipPanel (what a tap on a chip does: currentIndex, selectedChip) and a gate tapped on its
// entry's button (BauCuaBetEntry / BetGameEntry: 'click' → the client's own sendBet). Between the two versions each page is
// loaded again: the client logs back in by itself (login-flow.mjs pins it) — two sign-ups a run.
// The wire is heard where the page sends and receives it (baucua-frames.mjs: JSON text on both sockets).
//
// The verdict on each round's money is CORRECTNESS: what each player must get back is computed here from its stakes and the
// dice alone (baucua-rules.mjs: 2×/3×/4× the stake, the stake included), then compared with what the client was told (the
// payment: Lộc Thú's 908, the classic 1104 — its wm and the gold after), what the database stored and paid (host hook
// baucua-round: the round of the game the run's players bet in) and each player's main balance after (host hook
// taixiu-balances). Each player sees the other's chips: Lộc Thú's 901 tells the chips ADDED, the classic 1103 what each
// bettor holds IN ALL on each gate. The virtual table's guests may be at the table and bet (the compose's tables are on in
// staging too): every gate's total on the wire is at least the players', only the database is exact for the run's players.
// The classic game alone: its room within the client's 5 s join timer (307 → 202), d4 on its result, the leave with rid -1,
// and the next join's soi cầu ending with the round played.
//
// Environment:
//   BASE_URL            page to open (default https://varder4.online/); staging only: the run signs two players up
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/<UTC stamp>)
//   E2E_TRUST_SPKI      staging: the keys of the staging CA, the only ones Chromium trusts
//   MUTATION            none (default) | one of MUTATIONS below — self-test: each MUST fail first at the step it targets.
//                       A mutated run stops at its first failed step: nothing after it is evidence.
// The run creates two players (usernames in summary.json) with the sign-up grant; they keep what they won or lost. The LogIn
// frames' credentials never reach a message (baucua-frames.mjs); tokens are masked in what is kept.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import fs from 'node:fs/promises';
import path from 'node:path';
import crypto from 'node:crypto';
import { chromium } from 'playwright';
import { decodeFrame } from './baucua-frames.mjs';
import { diceOf, returnedOf, stakesOf, winningGates } from './baucua-rules.mjs';

const DEFAULT_BASE_URL = 'https://varder4.online/';
const SIGNUP_GRANT = 10_000_000;                  // Identity__SignupGrant in deploy/compose.yml
const BOOT_TIMEOUT_MS = 90_000;                   // until the lobby can open its popups
const STEP_TIMEOUT_MS = 20_000;                   // a popup to appear, a login to land, an answer to come
const JOIN_TIMEOUT_MS = 90_000;                   // the bundle loaded, its socket, its login, the room
const ROUND_TIMEOUT_MS = 80_000;                  // a round is 32 s (RoundSchedule.Default): the next one's betting, a whole one
const SETTLED_WITHIN_MS = 30_000;                 // from the payment to the database's settled round and the balances
const LEAST_COUNTDOWN = 12;                       // seconds of betting left on both pages before the first chip
const CLASSIC_JOIN_TIMER_MS = 5_000;              // BauCuaFullScreenGameView.ts:307-312: only a 202 stops it
const CHAT_LINE = 'chào cả nhà';                  // words of at most 10 characters (base BubbleChat.ts:94-99)
const LOBBY_BUSY = 'Xin vui lòng đợi game tải xong.'; // the lobby refusing a tap (BundleManager.showWaring)
const RETAP_MS = 2_000;                           // a person seeing that notice taps again a moment later
const LOBBY_SCENE = 'game';                       // the lobby's scene (Define.ts SceneName.lobby)
// The two versions, in the order they are played: what tells each moment, and the client's own objects.
const VERSIONS = [
  {
    key: 'locthu', name: 'Lộc Thú', gid: 16, socket: '/ws/dual', controller: 'BauCuaController', entry: 'BauCuaBetEntry',
    start: 904, answer: 900, others: 901, finish: 907, pay: 908,
  },
  {
    key: 'classic', name: 'Classic', gid: 12, socket: '/ws/bc', controller: 'BauCuaFullScreenGameView', entry: 'BetGameEntry',
    start: 1100, answer: 1101, others: 1103, finish: 1104, pay: 1104, roomId: 2_100_120_000,
  },
];
// The bets: player A two gates, player B two — one chip tapped twice (the client sends one bet a tap).
const PLAN = {
  a: [{ gate: 0, chip: 10_000, taps: 1 }, { gate: 4, chip: 5_000, taps: 1 }],
  b: [{ gate: 1, chip: 10_000, taps: 1 }, { gate: 5, chip: 1_000, taps: 2 }],
};
const sum = (numbers) => numbers.reduce((total, n) => total + n, 0);

// Self-test: what each mutation changes, and the step that must fail first (e2e/run.sh baucua_mutations).
const MUTATIONS = {
  none: 'nothing',
  'answer-gold-off': "player A's bet answers are heard with its gold one coin more: not what its bets left it",
  'others-added-off': "player B hears Lộc Thú's 901 with player A's chips doubled: not the chips it put down",
  'others-totals-off': "player B hears the classic 1103 without player A's first gate: not what player A holds in all",
  'dice-off': "player A hears Lộc Thú's result with its first animal changed: not the database's dice",
  'd4-missing': "player A hears the classic result without d4: its third die's gate would never light",
  'wm-off': "player A hears the classic payment with its own win one coin more: not what the rules pay",
  'hook-returned-off': 'the host says each position got one coin more than it did: the database does not match the rules',
  'hook-escrow-missing': "the host looks for the round's escrow under another account kind: none found, not an emptied one",
  'htr-off': "player A hears its next classic join's soi cầu with its last result changed: not the round it played",
  'drop-chat': "player B's chat frames are not heard: player A's line never reaches it",
};

class FirstFailure extends Error {}
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
const utcStamp = (d) => d.toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
const firstLine = (e) => String(e?.message ?? e).split('\n')[0];
// A token compared without being kept: the first 12 hex digits of its SHA-256.
const fingerprint = (token) => (typeof token === 'string' && token !== '' ? crypto.createHash('sha256').update(token).digest('hex').slice(0, 12) : null);
// The platform's credentials (at_ access, rt_ refresh, sg_ signature, ws_ handle) masked in what is kept (as sicbo-flow.mjs).
const mask = (text) => text.replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…');

function readConfig() {
  const baseUrl = process.env.BASE_URL || DEFAULT_BASE_URL;
  const mutation = process.env.MUTATION || 'none';
  let url;
  try {
    url = new URL(baseUrl);
  } catch {
    return { error: `BASE_URL is not a URL: ${baseUrl}` };
  }
  if (url.username || url.password) return { error: 'BASE_URL must not carry credentials' };
  if (!Object.hasOwn(MUTATIONS, mutation)) return { error: `MUTATION must be one of ${Object.keys(MUTATIONS).join(', ')}, not ${mutation}` };
  const trustSpki = process.env.E2E_TRUST_SPKI || '';
  if (trustSpki && !/^[A-Za-z0-9+/]{43}=(,[A-Za-z0-9+/]{43}=)*$/.test(trustSpki)) {
    return { error: 'E2E_TRUST_SPKI must be base64 SHA-256 public key hashes, comma-separated' };
  }
  // [a-z0-9] only (IdentityRules), e2e + 9 digits as e2e/run.sh's hooks check: two players a run, never the same.
  const base = Number(`${Date.now()}`.slice(-9));
  const player = (n) => {
    const suffix = String((base + n) % 1_000_000_000).padStart(9, '0');
    return { username: `e2e${suffix}`, displayName: `e2ex${suffix}`, password: `Pw${crypto.randomBytes(5).toString('hex')}9` };
  };
  return {
    baseUrl: url.href,
    origin: url.origin,
    mutation,
    launchArgs: trustSpki ? [`--ignore-certificate-errors-spki-list=${trustSpki}`] : [],
    a: player(0),
    b: player(1),
    artifactsDir: process.env.E2E_ARTIFACTS_DIR || path.join('e2e-artifacts', utcStamp(new Date())),
  };
}

class Recorder {
  constructor(cfg) {
    this.cfg = cfg;
    this.startedAt = Date.now();
    this.messages = [];       // every decoded frame: { page, atMs, socket, direction, kind, type, cmd, gid, data, items }
    this.decodeErrors = [];
    this.sockets = [];
    this.devices = [];
    this.foreign = [];
    this.httpErrors = [];
    this.pageErrors = [];
    this.steps = [];
    this.stopped = false;
    this.probes = [];
    this.pagesGone = false;
  }

  now() { return Date.now() - this.startedAt; }

  step(name, ok, detail) {
    const passed = ok === true;
    const step = { name, ok: passed, atMs: this.now(), detail: detail ?? null };
    this.steps.push(step);
    console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${detail !== undefined && detail !== null ? ` — ${typeof detail === 'string' ? detail : mask(JSON.stringify(detail))}` : ''}`);
    if (!passed && !this.pagesGone && this.devices.length > 0) this.probes.push(this.pagesAt(step));
    if (!passed && this.cfg.mutation !== 'none' && !this.stopped) {
      this.stopped = true;
      throw new FirstFailure(name);
    }
    return passed;
  }

  // Every page as it is when a step fails (pageHelpers probe): beside the step in summary.json, and on a STATE line.
  async pagesAt(step) {
    const pages = {};
    for (const device of this.devices) {
      try {
        pages[device.label] = await Promise.race([
          device.page.evaluate(() => (window.__bc ? window.__bc.probe() : { error: 'no page helpers on this document' })),
          sleep(5_000).then(() => ({ error: 'no answer from the page within 5 s' })),
        ]);
      } catch (error) {
        pages[device.label] = { error: String(error?.message ?? error).slice(0, 200) };
      }
    }
    step.pages = pages;
    console.log(`STATE at "${step.name}" — ${mask(JSON.stringify(pages))}`);
  }

  /** The extension frames one page received on a version's socket with this cmd, since a moment, oldest first. */
  heard(device, version, cmd, sinceMs = 0) {
    return this.messages.filter((m) => m.page === device.pageId && m.socket === version.socket && m.direction === 'in'
      && m.kind === 'extension' && m.cmd === cmd && m.atMs >= sinceMs && (version.gid !== 16 || m.gid === 16));
  }

  /** Whether one page sent anything on a version's socket since a moment. */
  sent(device, version, sinceMs) {
    return this.messages.some((m) => m.page === device.pageId && m.socket === version.socket && m.direction === 'out' && m.atMs >= sinceMs);
  }

  /** The frames one page sent or received on a version's socket since a moment, of a kind, oldest first. */
  frames(device, version, direction, kind, sinceMs = 0) {
    return this.messages.filter((m) => m.page === device.pageId && m.socket === version.socket && m.direction === direction
      && m.kind === kind && m.atMs >= sinceMs);
  }
}

// What a mutation makes the harness hear (never what the page or the server does): the self-test's.
function mutate(cfg, device, socket, message) {
  const { mutation } = cfg;
  const data = message.data;
  const a = device.label === 'player A';
  const b = device.label === 'player B';
  if (message.direction !== 'in' || message.kind !== 'extension' || !data) return message;
  const copy = () => ({ ...message, data: structuredClone(data) });
  if (mutation === 'answer-gold-off' && a && (message.cmd === 900 || message.cmd === 1101)) {
    const changed = copy();
    changed.data.m = Number(data.m) + 1;
    return changed;
  }
  if (mutation === 'others-added-off' && b && socket === '/ws/dual' && message.cmd === 901 && Array.isArray(data.ps)) {
    const changed = copy();
    for (const p of changed.data.ps) if (p.dn === cfg.a.displayName) for (const stake of p.b ?? []) stake.v *= 2;
    return changed;
  }
  if (mutation === 'others-totals-off' && b && socket === '/ws/bc' && message.cmd === 1103 && Array.isArray(data.ps)) {
    const changed = copy();
    for (const p of changed.data.ps) if (p.dn === cfg.a.displayName && Array.isArray(p.b)) p.b = p.b.slice(1);
    return changed;
  }
  if (mutation === 'dice-off' && a && socket === '/ws/dual' && message.cmd === 907 && data.rt) {
    const changed = copy();
    changed.data.rt.d1 = (Number(data.rt.d1) + 1) % 6;
    return changed;
  }
  if (mutation === 'd4-missing' && a && socket === '/ws/bc' && message.cmd === 1104 && data.rt) {
    const changed = copy();
    delete changed.data.rt.d4;
    return changed;
  }
  if (mutation === 'wm-off' && a && socket === '/ws/bc' && message.cmd === 1104 && Array.isArray(data.ps)) {
    const changed = copy();
    for (const p of changed.data.ps) if (p.dn === cfg.a.displayName) p.wm = Number(p.wm) + 1;
    return changed;
  }
  if (mutation === 'htr-off' && a && socket === '/ws/bc' && message.cmd === 202 && device.leftClassicAtMs !== undefined
      && Array.isArray(data.htr) && data.htr.length > 0) {
    const changed = copy();
    const last = changed.data.htr[changed.data.htr.length - 1];
    last.d1 = (Number(last.d1) + 1) % 6;
    return changed;
  }
  if (mutation === 'drop-chat' && b && message.cmd === 102) return null;
  return message;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names.
function pageHelpers() {
  window.__bc = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    components(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      if (!cls || !scene) return [];
      return scene.getComponentsInChildren(cls).filter((c) => c.node && c.node.activeInHierarchy);
    },
    component(name) { return this.components(name)[0] || null; },
    label(node) {
      const cls = this.cls('cc.Label');
      const label = node && cls ? node.getComponent(cls) : null;
      return label ? label.string : null;
    },
    digits(text) { const d = String(text ?? '').replace(/\D/g, ''); return d === '' ? null : Number(d); },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    noti() { const c = this.cls('NotiView'); return c && (c.instance || (c.getInstance && c.getInstance())); },
    toast() { const n = this.noti(); return n && n.message ? n.message.string : null; },
    // The notice up now, if one is (NotiView.IsShowing: its box active) — toast() keeps the last one's words after it went.
    notice() { const n = this.noti(); return n && n.IsShowing && n.IsShowing() ? this.toast() : null; },
    // The lobby the scene: the game left is gone with its own teardown (BauCuaFullScreenGameView.onDestroy closes its socket).
    inLobby(scene) { return Boolean(this.lobby() && window.cc && cc.director.getScene() && cc.director.getScene().name === scene); },
    lobbyState() {
      const lobby = this.lobby();
      return {
        ready: Boolean(lobby),
        loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active),
        name: lobby && lobby.lb_name ? lobby.lb_name.string : null,
        gold: lobby && lobby.lb_tien ? this.digits(lobby.lb_tien.string) : null,
      };
    },
    // The lobby's own way into a game (LobbyViewController.playGame: the icon's handler).
    playGame(gid) { this.lobby().playGame(gid); },
    // A version's table as its client holds it: its controller (BauCuaController / BauCuaFullScreenGameView), whether it
    // takes bets now and for how long (IS_START, current_count_down), its chip panel — the one a gate's tap reads: Lộc Thú's
    // controller's (BauCuaController.getBetAmount), the classic entries' (BetGameEntry.sendBet) — and its gates.
    game(version) {
      const cls = this.cls(version.controller);
      const controller = this.component(version.controller);
      const entries = this.components(version.entry);
      const panel = version.key === 'locthu' ? controller && controller.chipPanel : entries[0] && entries[0].chipPanel;
      return {
        scene: window.cc && cc.director.getScene() ? cc.director.getScene().name : null,
        controller: Boolean(controller),
        betting: Boolean(cls && cls.IS_START === true),
        countdown: controller ? Number(controller.current_count_down) : null,
        chips: panel && Array.isArray(panel.values) ? panel.values.map(Number) : [],
        chip: panel ? Number(panel.getSelectedBetValue()) : null,
        gates: entries.map((e) => Number(e.eid)).sort((x, y) => x - y),
      };
    },
    // A chip by its value, as a tap on it chooses it (ChipPanel.initChipPanel's callback: currentIndex, selectedChip).
    chooseChip(version, value) {
      const controller = this.component(version.controller);
      const entries = this.components(version.entry);
      const panel = version.key === 'locthu' ? controller && controller.chipPanel : entries[0] && entries[0].chipPanel;
      const index = panel && Array.isArray(panel.values) ? panel.values.map(Number).indexOf(value) : -1;
      if (index < 0) return false;
      panel.currentIndex = index;
      panel.selectedChip();
      return Number(panel.getSelectedBetValue()) === value;
    },
    // A tap on a gate: its entry's button clicked — the client's own path to its SELF_BET (BauCuaBetEntry → clickBet,
    // BetGameEntry → sendBet).
    tapGate(version, gate) {
      const entry = this.components(version.entry).find((e) => Number(e.eid) === gate);
      if (!entry || !entry.button) return false;
      entry.button.node.emit('click', entry.button);
      return true;
    },
    // A chat line the client's own way: Lộc Thú's network handler (BauCuaUserChatPopup → sendChat), the classic view's.
    sendChat(version, line) {
      if (version.key === 'locthu') {
        const handler = this.cls('BauCuaNetworkHandler');
        const instance = handler && handler.getInstance && handler.getInstance();
        if (!instance) return false;
        instance.sendChat(line);
        return true;
      }
      const view = this.component(version.controller);
      if (!view) return false;
      view.sendChat(line);
      return true;
    },
    // The classic room left as its options popup leaves it once the round has ended (BetGameOptionsPopup.ts:78-80:
    // leaveRoom(false) → [4, "Simms", -1]).
    leaveClassic() {
      const cls = this.cls('BauCuaFullScreenGameView');
      const view = this.component('BauCuaFullScreenGameView');
      if (!view || !cls || cls.IS_END !== true) return false;
      view.leaveRoom(false);
      return true;
    },
    probe() {
      const versions = {};
      for (const [key, controller, entry] of [['locthu', 'BauCuaController', 'BauCuaBetEntry'], ['classic', 'BauCuaFullScreenGameView', 'BetGameEntry']]) {
        if (this.component(controller)) versions[key] = this.game({ key, controller, entry });
      }
      return { lobby: this.lobbyState(), scene: window.cc && cc.director.getScene() ? cc.director.getScene().name : null, versions, toast: this.toast() };
    },
  };
}

async function attach(context, rec, device) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.origin !== rec.cfg.origin
        && url.origin.replace(/^ws/, 'http') !== rec.cfg.origin) {
      rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
    }
  });
  context.on('response', (response) => {
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: new URL(response.url()).pathname, status: response.status() });
  });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.addInitScript(pageHelpers);
  context.on('page', (page) => {
    page.on('websocket', (ws) => {
      const url = new URL(ws.url());
      rec.sockets.push({ page: device.pageId, atMs: rec.now(), path: url.pathname, host: url.host, token: fingerprint(url.searchParams.get('token')) });
      if (!VERSIONS.some((version) => version.socket === url.pathname)) return;
      const hear = (direction) => (frame) => {
        const decoded = decodeFrame(direction, frame.payload);
        if (decoded.kind === 'error') {
          rec.decodeErrors.push({ page: device.pageId, atMs: rec.now(), socket: url.pathname, ...decoded });
          return;
        }
        const message = mutate(rec.cfg, device, url.pathname, decoded);
        if (message) rec.messages.push({ page: device.pageId, atMs: rec.now(), socket: url.pathname, ...message });
      };
      ws.on('framesent', hear('out'));
      ws.on('framereceived', hear('in'));
    });
    page.on('dialog', (d) => d.dismiss().catch(() => {}));
  });
}

async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

async function waitUntil(test, timeoutMs, everyMs = 100) {
  const until = Date.now() + timeoutMs;
  for (;;) {
    const value = test();
    if (value) return value;
    if (Date.now() >= until) return null;
    await sleep(everyMs);
  }
}

// What only the host can do for the harness — the database, out of the browser container's reach: e2e/run.sh answers
// <artifacts>/hooks/<id>.request (JSON) with <id>.done (JSON {ok, …}), both written whole.
async function hostHook(cfg, request, timeoutMs = 30_000) {
  const dir = path.join(cfg.artifactsDir, 'hooks');
  await fs.mkdir(dir, { recursive: true });
  const file = path.join(dir, `${Date.now()}-${crypto.randomBytes(3).toString('hex')}-${request.op}`);
  await fs.writeFile(`${file}.tmp`, JSON.stringify(request));
  await fs.rename(`${file}.tmp`, `${file}.request`);
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    try {
      return JSON.parse(await fs.readFile(`${file}.done`, 'utf8'));
    } catch {
      await sleep(100);
    }
  }
  return { ok: false, error: `no answer from the host within ${timeoutMs} ms (run the harness through e2e/run.sh)` };
}

// One player on a device of its own: boots, signs up through RegisterPopup (the client logs in at once).
async function arrive(browser, rec, cfg, player, label) {
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
  const device = { context, page: null, pageId: rec.devices.length + 1, player, label, gold: SIGNUP_GRANT };
  await attach(context, rec, device);
  device.page = await context.newPage();
  rec.devices.push(device);
  const { page } = device;
  await page.goto(cfg.baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
  if (!rec.step(`${label}: lobby ready, logged out`, await waitFor(page, () => {
    const s = window.__bc && window.__bc.lobbyState();
    const popups = window.__bc && window.__bc.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_TIMEOUT_MS))) return null;

  await page.evaluate(() => {
    const lobby = window.__bc.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step(`${label}: register popup opens`, await waitFor(page, () => Boolean(window.__bc.component('RegisterPopup')), null, STEP_TIMEOUT_MS))) return null;
  await page.evaluate((p) => {
    const r = window.__bc.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step(`${label}: signed up, the lobby shows its name and the sign-up grant`, await waitFor(page, ({ name, grant }) => {
    const s = window.__bc.lobbyState();
    return s.loggedIn && s.name === name && s.gold === grant;
  }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS),
  { ...(await page.evaluate(() => window.__bc.lobbyState())), lastToast: await page.evaluate(() => window.__bc.toast()) })) return null;
  return device;
}

// A version opened from the lobby, the client's own way, and its room joined: the moment it opened, or null.
async function enter(rec, version, device) {
  const { page, label } = device;
  const prefix = `${version.name}: ${label}`;
  const openedAt = rec.now();
  const { room, refused } = await tapIcon(rec, version, device, openedAt);
  if (!rec.step(`${prefix}: opens from the lobby and is given its room (202)`, Boolean(room),
    room ? (refused ? { refusedTaps: refused } : null)
      : { refusedTaps: refused, sockets: rec.sockets.filter((s) => s.page === device.pageId).map((s) => s.path) })) return null;
  if (version.key === 'classic') {
    // Quick play, then the join answered and the room — within the timer only a 202 stops (else the client connects again).
    const quickPlay = rec.frames(device, version, 'out', 'zone', openedAt).find((m) => m.cmd === 307);
    const joined = rec.frames(device, version, 'in', 'frame', openedAt).find((m) => m.type === 3);
    rec.step(`${prefix}: the room comes within the client's 5 s join timer (307 → [3,true,0,${version.roomId},""] → 202)`,
      Boolean(quickPlay) && joined?.items?.[0] === true && joined.items[2] === version.roomId
        && room.atMs - quickPlay.atMs <= CLASSIC_JOIN_TIMER_MS,
      { quickPlayAtMs: quickPlay?.atMs ?? null, joined: joined?.items ?? null, roomAtMs: room.atMs });
  }
  if (!rec.step(`${prefix}: the table's six gates and its chips are on screen`, await waitFor(page, (v) => {
    const g = window.__bc.game(v);
    return g.controller && g.gates.length === 6 && g.chips.length >= 3;
  }, version, STEP_TIMEOUT_MS), await page.evaluate((v) => window.__bc.game(v), version))) return null;
  return openedAt;
}

// The version's icon tapped as a person taps it (LobbyViewController.playGame), and tapped again while the lobby refuses it:
// still busy with the game just left, it shows LOBBY_BUSY and does nothing (BundleManager.showWaring; its run flag is out of
// the page's reach), and a person taps again a moment later. Again only on that notice, the lobby still the scene and
// nothing sent on the version's socket since the first tap. The room's 202, or null by JOIN_TIMEOUT_MS; the refused taps.
async function tapIcon(rec, version, device, openedAt) {
  const { page } = device;
  const until = Date.now() + JOIN_TIMEOUT_MS;
  let tappedAt = Date.now();
  let refused = 0;
  await page.evaluate((gid) => window.__bc.playGame(gid), version.gid);
  for (;;) {
    const room = rec.heard(device, version, 202, openedAt)[0];
    if (room || Date.now() >= until) return { room: room ?? null, refused };
    if (Date.now() - tappedAt >= RETAP_MS && !rec.sent(device, version, openedAt)
      && await page.evaluate(({ busy, scene }) => window.__bc.inLobby(scene) && window.__bc.notice() === busy, { busy: LOBBY_BUSY, scene: LOBBY_SCENE })) {
      refused += 1;
      tappedAt = Date.now();
      await page.evaluate((gid) => window.__bc.playGame(gid), version.gid);
    }
    await sleep(100);
  }
}

// The run's bets of one player, chip by chip as a person taps them: each answered taken, its gold after it.
async function bet(rec, version, device, plan) {
  const { page, label } = device;
  const answers = [];
  for (const { gate, chip, taps } of plan) {
    const chosen = await page.evaluate(({ v, value }) => window.__bc.chooseChip(v, value), { v: version, value: chip });
    for (let i = 0; i < taps && chosen; i++) {
      const before = rec.heard(device, version, version.answer).length;
      if (!(await page.evaluate(({ v, g }) => window.__bc.tapGate(v, g), { v: version, g: gate }))) break;
      const answer = await waitUntil(() => rec.heard(device, version, version.answer)[before], STEP_TIMEOUT_MS);
      if (!answer) break;
      device.gold -= chip;
      answers.push({ gate, chip, answer: answer.data, gold: device.gold });
    }
  }
  const taken = answers.length === sum(plan.map((p) => p.taps))
    && answers.every((x) => x.answer.eid === x.gate && x.answer.b === x.chip && x.answer.m === x.gold);
  return rec.step(`${version.name}: ${label}: its bets are taken, its gold after each (${version.answer})`, taken,
    answers.map((x) => ({ gate: x.gate, chip: x.chip, eid: x.answer.eid, b: x.answer.b, m: x.answer.m, expected: x.gold })));
}

// What one page was told of another player's stakes on a version, by gate: Lộc Thú's 901 tells the chips ADDED (summed
// here over every telling), the classic 1103 what the bettor holds IN ALL (its last telling).
function toldStakes(rec, version, device, other, sinceMs) {
  const frames = rec.heard(device, version, version.others, sinceMs);
  const entries = frames.flatMap((m) => (Array.isArray(m.data.ps) ? m.data.ps : [])).filter((p) => p.dn === other.player.displayName);
  const stakes = {};
  if (version.key === 'locthu') {
    for (const entry of entries) for (const { eid, v } of entry.b ?? []) stakes[eid] = (stakes[eid] ?? 0) + Number(v);
  } else if (entries.length > 0) {
    for (const { eid, v } of entries[entries.length - 1].b ?? []) stakes[eid] = Number(v);
  }
  return { stakes, uid: entries[0]?.uid ?? null };
}

const sameStakes = (x, y) => JSON.stringify(Object.entries(x).sort()) === JSON.stringify(Object.entries(y).sort());

async function playRound(rec, cfg, version, devices, facts) {
  const [a, b] = devices;
  const plans = new Map([[a, PLAN.a], [b, PLAN.b]]);
  const roundFacts = { version: version.key };
  facts[version.key] = roundFacts;

  // Both pages counting the same round down, with time for every chip.
  const ready = await Promise.all(devices.map((device) => waitFor(device.page, ({ v, least }) => {
    const g = window.__bc.game(v);
    return g.betting && g.countdown >= least;
  }, { v: version, least: LEAST_COUNTDOWN }, ROUND_TIMEOUT_MS)));
  if (!rec.step(`${version.name}: both players' tables take bets, ${LEAST_COUNTDOWN} s or more left`, ready.every(Boolean),
    await Promise.all(devices.map((device) => device.page.evaluate((v) => window.__bc.game(v), version))))) return false;
  const betsFrom = rec.now();
  const goldBefore = new Map(devices.map((device) => [device, device.gold]));

  for (const device of devices) {
    if (!(await bet(rec, version, device, plans.get(device)))) return false;
  }

  // Each sees the other's chips, as its version tells them; every gate's total counts the players' (guests may add theirs).
  const uids = new Map();
  for (const [device, other] of [[b, a], [a, b]]) {
    const want = stakesOf(plans.get(other));
    const told = await waitUntil(() => {
      const t = toldStakes(rec, version, device, other, betsFrom);
      return sameStakes(t.stakes, want) ? t : null;
    }, STEP_TIMEOUT_MS);
    const seen = told ?? toldStakes(rec, version, device, other, betsFrom);
    if (seen.uid) uids.set(other, String(seen.uid));
    if (!rec.step(`${version.name}: ${device.label} sees ${other.label}'s chips (${version.others}: ${version.key === 'locthu' ? 'the chips added' : 'what it holds in all'})`,
      Boolean(told), { told: seen.stakes, want })) return false;
  }
  const players = {};
  for (const device of devices) for (const [gate, amount] of Object.entries(stakesOf(plans.get(device)))) players[gate] = (players[gate] ?? 0) + amount;
  const lastTotals = rec.heard(a, version, version.others, betsFrom).filter((m) => Array.isArray(m.data.ets)).pop();
  const totals = Object.fromEntries((lastTotals?.data.ets ?? []).map(({ eid, v }) => [eid, Number(v)]));
  rec.step(`${version.name}: every gate's total counts the players' bets (ets ≥ theirs; the table's guests may add)`,
    Object.entries(players).every(([gate, amount]) => (totals[gate] ?? 0) >= amount), { totals, players });

  // A chat line of player A's, heard by both, under its uid.
  const chatFrom = rec.now();
  const sent = await a.page.evaluate(({ v, line }) => window.__bc.sendChat(v, line), { v: version, line: CHAT_LINE });
  const heardChat = sent && await waitUntil(() => devices.every((device) => rec.heard(device, version, 102, chatFrom)
    .some((m) => m.data.mgs === CHAT_LINE && String(m.data.uid) === uids.get(a))), STEP_TIMEOUT_MS);
  rec.step(`${version.name}: both players hear player A's chat line (102)`, Boolean(heardChat),
    devices.map((device) => rec.heard(device, version, 102, chatFrom).map((m) => m.data)));

  // The result and the payment: Lộc Thú's 907 then 908, the classic 1104 both at once.
  const finishes = await Promise.all(devices.map(async (device) => {
    const finish = await waitUntil(() => rec.heard(device, version, version.finish, betsFrom)[0], ROUND_TIMEOUT_MS);
    const pay = finish && await waitUntil(() => rec.heard(device, version, version.pay, finish.atMs)[0], ROUND_TIMEOUT_MS);
    return { device, finish, pay };
  }));
  const resultFrames = version.pay === version.finish ? String(version.finish) : `${version.finish} then ${version.pay}`;
  if (!rec.step(`${version.name}: both players are told the result and the payment (${resultFrames})`,
    finishes.every((x) => x.finish && x.pay))) return false;
  if (version.key === 'classic') {
    rec.step(`${version.name}: the result carries d4, the third die again (1104 rt)`,
      finishes.every(({ finish }) => finish.data.rt && finish.data.rt.d4 === finish.data.rt.d3), finishes.map(({ finish }) => finish.data.rt));
  }

  // The database: the round settled, its dice, the players' bets and what it paid, its escrow emptied.
  const usernames = devices.map((device) => device.player.username);
  let round = null;
  const settledBy = Date.now() + SETTLED_WITHIN_MS;
  while (Date.now() < settledBy) {
    round = await hostHook(cfg, { op: 'baucua-round', gid: version.gid, usernames });
    if (round.ok && round.status === 3) break;
    await sleep(500);
  }
  roundFacts.round = round;
  if (!rec.step(`${version.name}: the round the players bet in is settled in the database`, round?.ok === true && round.status === 3, round)) return false;
  const dice = round.dice;
  const toldDice = finishes.map(({ finish }) => {
    try {
      return diceOf(finish.data.rt);
    } catch {
      return null;
    }
  });
  if (!rec.step(`${version.name}: the result is the database's dice (${version.finish} rt)`,
    toldDice.every((told) => JSON.stringify(told) === JSON.stringify(dice)), { database: dice, told: toldDice })) return false;
  roundFacts.dice = dice;

  for (const { device, pay } of finishes) {
    const stakes = stakesOf(plans.get(device));
    const returned = returnedOf(stakes, dice);
    device.gold = goldBefore.get(device) - sum(Object.values(stakes)) + returned;
    const own = (pay.data.ps ?? []).find((p) => p.dn === device.player.displayName);
    rec.step(`${version.name}: ${device.label}: it is paid what the rules give, its gold after (${version.pay} wm, m)`,
      Boolean(own) && Number(own.wm) === returned && Number(own.m) === device.gold, { told: own ?? null, returned, gold: device.gold });
  }

  // The gates that won, each with the uids of the players who held it: their chips fly back to them.
  const winners = winningGates(dice);
  const ewOk = finishes.every(({ pay }) => {
    const ew = Array.isArray(pay.data.ew) ? pay.data.ew : [];
    if (JSON.stringify(ew.map((g) => g.eid).sort((x, y) => x - y)) !== JSON.stringify(winners)) return false;
    return devices.every((device) => Object.keys(stakesOf(plans.get(device))).map(Number).filter((gate) => winners.includes(gate))
      .every((gate) => (ew.find((g) => g.eid === gate)?.wns ?? []).map(String).includes(uids.get(device))));
  });
  rec.step(`${version.name}: the winning gates fly their holders' chips back (${version.pay} ew)`, ewOk,
    { winners, told: finishes.map(({ pay }) => pay.data.ew) });

  const dbOk = round.escrowAccounts === 1 && Number(round.escrow) === 0 && devices.every((device) => {
    const stakes = stakesOf(plans.get(device));
    const position = (round.players ?? []).find((p) => p.username === device.player.username);
    return position && Number(position.stake) === sum(Object.values(stakes)) && Number(position.returned) === returnedOf(stakes, dice)
      && sameStakes(Object.fromEntries(Object.entries(position.bets ?? {}).map(([gate, amount]) => [gate, Number(amount)])), stakes);
  });
  if (!rec.step(`${version.name}: the database holds the bets and paid what the rules give`, dbOk, round)) return false;

  const balances = await hostHook(cfg, { op: 'taixiu-balances', usernames });
  const balancesOk = balances.ok === true && devices.every((device) => Number(balances.balances?.[device.player.username]) === device.gold);
  rec.step(`${version.name}: each player's balance is what its rounds left it`, balancesOk,
    { balances: balances.balances ?? balances, expected: Object.fromEntries(devices.map((device) => [device.player.username, device.gold])) });
  return true;
}

// The classic game alone: player A leaves the room the client's own way once the round has ended — rid -1, answered left —
// and is back in the lobby; its next join's soi cầu ends with the round it played.
async function classicRejoin(rec, version, device, facts) {
  const { page, label } = device;
  const ended = await waitFor(page, () => {
    const cls = window.__bc.cls('BauCuaFullScreenGameView');
    return Boolean(cls && cls.IS_END === true);
  }, null, STEP_TIMEOUT_MS);
  const leftAt = rec.now();
  const asked = ended && await page.evaluate(() => window.__bc.leaveClassic());
  const answered = asked && await waitUntil(() => rec.frames(device, version, 'in', 'frame', leftAt).find((m) => m.type === 4), STEP_TIMEOUT_MS);
  const leave = rec.frames(device, version, 'out', 'frame', leftAt).find((m) => m.type === 4);
  // Back in the lobby: its scene up — the client's ping watcher may log the left room's socket in again until the game's
  // scene is gone (GameNetworkBauCuaReconnectHandler.checkConnection: closed, it reconnects 3 s after a ping it could not send).
  // The lobby's own time, not STEP_TIMEOUT_MS: its scene loads again (BundleManager.runLobby), 10-16 s after the answer on a
  // quiet staging host (16-17/10, six runs) and past 20 s at load 10 (17/10, still on scene_baucua when the wait gave up).
  const lobby = answered && await waitFor(page, (scene) => window.__bc.inLobby(scene) && window.__bc.lobbyState().loggedIn
    && !window.__bc.component('BauCuaFullScreenGameView'), LOBBY_SCENE, BOOT_TIMEOUT_MS);
  if (!rec.step(`${version.name}: ${label}: leaves the room ([4,"Simms",-1] → [4,true,0,0,0,""]) and is back in the lobby`,
    Boolean(lobby) && JSON.stringify(leave?.items) === JSON.stringify(['Simms', -1])
      && JSON.stringify(answered.items) === JSON.stringify([true, 0, 0, 0, '']),
    { sent: leave?.items ?? null, answered: answered?.items ?? null })) return false;
  device.leftClassicAtMs = leftAt;
  const openedAt = await enter(rec, version, device);
  if (openedAt === null) return false;
  const room = rec.heard(device, version, 202, openedAt)[0];
  const htr = Array.isArray(room?.data.htr) ? room.data.htr : [];
  const last = htr[htr.length - 1];
  const dice = facts.classic?.dice;
  return rec.step(`${version.name}: ${label}'s next join shows the round last in its soi cầu (202 htr)`,
    Boolean(last && dice) && JSON.stringify([last.d1, last.d2, last.d3]) === JSON.stringify(dice), { last: last ?? null, dice: dice ?? null, results: htr.length });
}

// Back to the lobby between the versions: the page loaded again, the client logged back in by itself, its gold what the
// rounds left it.
async function backToLobby(rec, cfg, device) {
  const { page, label } = device;
  await page.goto(cfg.baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
  return rec.step(`${label}: the page loaded again logs in by itself, the lobby showing what its rounds left it`, await waitFor(page, ({ name, gold }) => {
    const s = window.__bc && window.__bc.lobbyState();
    return Boolean(s && s.loggedIn && s.name === name && s.gold === gold);
  }, { name: device.player.displayName, gold: device.gold }, BOOT_TIMEOUT_MS), await page.evaluate(() => window.__bc && window.__bc.lobbyState()));
}

async function run(cfg, rec, facts) {
  const browser = await chromium.launch({ headless: true, args: cfg.launchArgs });
  try {
    const a = await arrive(browser, rec, cfg, cfg.a, 'player A');
    if (!a) return;
    const b = await arrive(browser, rec, cfg, cfg.b, 'player B');
    if (!b) return;
    const devices = [a, b];
    for (const [index, version] of VERSIONS.entries()) {
      if (index > 0) {
        for (const device of devices) if (!(await backToLobby(rec, cfg, device))) return;
      }
      for (const device of devices) if ((await enter(rec, version, device)) === null) return;
      if (!(await playRound(rec, cfg, version, devices, facts))) return;
      if (version.key === 'classic' && !(await classicRejoin(rec, version, a, facts))) return;
    }
    facts.reachedEnd = true;
  } finally {
    await Promise.allSettled(rec.probes);
    rec.pagesGone = true;
    await browser.close();
  }
}

function finalChecks(cfg, rec) {
  const pageHost = new URL(cfg.baseUrl).host;
  const foreignSockets = rec.sockets.filter((socket) => socket.host !== pageHost);
  rec.step('one origin only', rec.foreign.length === 0 && foreignSockets.length === 0, [...rec.foreign, ...foreignSockets].slice(0, 5));
  rec.step('no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5));
  rec.step('no uncaught page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 5));
  rec.step('every frame of the Bầu Cua sockets decodes', rec.decodeErrors.length === 0 && rec.messages.length > 0,
    { messages: rec.messages.length, errors: rec.decodeErrors.slice(0, 5) });
}

async function main() {
  const cfg = readConfig();
  if (cfg.error) {
    console.error(`misconfiguration: ${cfg.error}`);
    process.exit(2);
  }
  await fs.mkdir(cfg.artifactsDir, { recursive: true });
  console.log(`baucua-flow ${cfg.baseUrl} mutation=${cfg.mutation} players=${cfg.a.username},${cfg.b.username}`);
  const rec = new Recorder(cfg);
  const facts = {};
  let harnessError = null;
  try {
    await run(cfg, rec, facts);
  } catch (e) {
    if (!(e instanceof FirstFailure)) {
      harnessError = firstLine(e);
      rec.step('harness ran to the end', false, harnessError);
    }
  }
  if (!rec.stopped) {
    rec.step('the run reached its last step', facts.reachedEnd === true, facts.reachedEnd ? null : 'returned before it');
    finalChecks(cfg, rec);
  }
  const passed = rec.steps.length > 0 && rec.steps.every((st) => st.ok);
  const summary = {
    verdict: passed ? 'PASS' : 'FAIL', baseUrl: cfg.baseUrl, mutation: cfg.mutation, usernames: [cfg.a.username, cfg.b.username],
    steps: rec.steps, sockets: rec.sockets, failedSteps: rec.steps.filter((st) => !st.ok).map((st) => st.name), harnessError, facts,
  };
  const lines = (items) => items.map((x) => mask(JSON.stringify(x))).join('\n') + '\n';
  await fs.writeFile(path.join(cfg.artifactsDir, 'summary.json'), `${mask(JSON.stringify(summary, null, 2))}\n`);
  await fs.writeFile(path.join(cfg.artifactsDir, 'messages.jsonl'), lines(rec.messages));
  console.log(`${summary.verdict}: ${rec.steps.filter((st) => st.ok).length}/${rec.steps.length} checks · players ${cfg.a.username}, ${cfg.b.username} · artifacts ${cfg.artifactsDir}`);
  process.exit(passed ? 0 : 1);
}

main();
