#!/usr/bin/env node
// Sicbo's set result on the REAL client (gid 407, bundle cc30-sicbo-taiphu-3979; docs/THIET-KE-SICBO-ADMIN.md §5 step 1): the
// client driving of e2e/sicbo-flow.mjs — two players, each on a device of its own, sign up, open Sicbo from the lobby, bet through
// the client's own components — on a game host whose sign-up is CLOSED (the lab gate), run by e2e/sicbo-local.mjs on this machine.
// While the round takes bets, the admin's set function (game.admin_set_sicbo_result, V300) lays 6-6-5 with the toad's bonus on
// Đôi 6 ×88; player A has 1,000 on Đôi 6 and 10,000 on Tài, player B 10,000 on Xỉu. What must hold (docs/HOP-DONG-SICBO-ADMIN.md §2):
//   * the round was steered at its close: the database holds 6-6-5 and the bonus, steered, what it was drawn with in drawn_*, the
//     set result applied to it; the MD5 the database keeps opens with the DRAWN dice and the key (V300's CHECK, read back here);
//   * both pages are told the steered result (pse dr 6,6,5, gb 10:88, keyR 6-6-5) with the round's key, and the MD5 they were told
//     before the bets (tsu phases 0–2) is the one published at the open, unchanged; the client keeps it (GameWriter3979.getKeyMD5)
//     and its MD5 box shows keyR + keyS + key (MD53979.contentValue) — which the client never hashes (it has no branch for a
//     mismatch: the owner's Q4 accepted that a steered round does not open its MD5);
//   * the money: each player's win (pfe wam), what the database paid and each player's main balance are what the rules give for
//     6-6-5 with Đôi 6 ×88 — A's bonus win (gbr = 1,000 × 11 × 88) told and its BigWin banner open;
//   * no catch-up (glt) on either page, no page error, every frame decodes.
// The database is read as its owner over E2E_PG with psql (E2E_PSQL): the hooks e2e/run.sh answers on the VPS are answered here.
//
// Environment:
//   BASE_URL            the local site (e2e/sicbo-local.mjs sets it)
//   E2E_PG, E2E_PSQL    the run's database as its owner, and psql
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import crypto from 'node:crypto';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';
import {
  BONUS_GATES, EVEN, ODD, TAI, XIU, GATE_NAME, coinsByGate, isBonusOf, keyROf, md5Of, parseBonus, parseDr, resultTypeOf,
  returnsOf, sameCoins,
} from './sicbo-rules.mjs';

const DEFAULT_BASE_URL = 'https://varder4.online/';
const SIGNUP_GRANT = 10_000_000;                  // Identity__SignupGrant in deploy/compose.yml
const SICBO = 407;                                // the lobby's game id (GameInfo.ts:178, Define.ts:405)
const TABLE_ID = '3979000001';                    // SicboRoom.TableId
const TABLE_NAMESPACE = `/p-${TABLE_ID}`;
const CHIPS_ATLAS = 'ec28d088-a428-4fa6-9484-625947720c7a';   // resources/images/chips/chips.plist
const CHIPS_FRAMES = 36;
const BOOT_TIMEOUT_MS = 90_000;                   // until the lobby can open its popups
const STEP_TIMEOUT_MS = 20_000;                   // a popup to appear, a login to land, an answer to come
const JOIN_TIMEOUT_MS = 90_000;                   // the bundle loaded, its REST login, the socket, the join
// A round is 60.6 s, 72.6 s with a bonus (docs/HOP-DONG-SICBO.md §7): the next one's phase 0, and the whole of one.
const ROUND_TIMEOUT_MS = 100_000;
const SETTLED_WITHIN_MS = 30_000;                 // from pfe to the balances the settlement left
// A request built just before a renewal arrived may still carry the token before it (BTGameState reads getToken() as it
// builds each request; game-network.ts:937-940 sets the new one as update-token arrives).
const TOKEN_GRACE_MS = 1_000;
// The bets: each player two gates, distinct; the second player taps one chip twice (the client adds them up).
const DOUBLE_SIX = 10;
const PLAN = {
  a: [{ gate: DOUBLE_SIX, chip: 1_000, taps: 1 }, { gate: TAI, chip: 10_000, taps: 1 }],
  b: [{ gate: XIU, chip: 10_000, taps: 1 }],
};
// What the admin sets for the round: 6-6-5 (17, Tài, odd) with the toad's bonus on Đôi 6 ×88.
const STEER = { dice: [6, 6, 5], bonus: { gate: DOUBLE_SIX, multiplier: 88 } };
// The second round: player A's bet before its socket drops, and the one after it comes back — on the same gate, so that
// the request after the reconnect must name the gate's new TOTAL (the client's confirmed amount survived the reconnect).
const RECONNECT = { before: { gate: TAI, chip: 10_000, taps: 1 }, after: { gate: TAI, chip: 5_000, taps: 1 } };
// Player B's net in the second round: a thousand on each gate a bonus can fall on (Đôi, Cặp, Tổng). A natural bonus there is
// always on a gate it staked: its gbr and its banner are checked whenever one comes.
const NET_CHIP = 1_000;
// The synthetic bonus fed to player A's result path (client-side only): ×88, a win of 1,234,500 coins (gbr in hundredths),
// ShowResultState3979's actions 4× faster for the round.
const SYNTHETIC = { multiplier: 88, hundredths: 12_345, speed: 4 };
// The popups' calls (BTConfig.ts:243-250 under API_URL "https://<host>/cc30/").
const HISTORY_PATH = '/cc30/history/getUserHistory';
const LAST_RESULT_PATH = '/cc30/history/getLastResult';
const TOP_WINNERS_PATH = '/cc30/action/3979/getTopWinnersInfo';
const PLAYERS_PATH = '/cc30/action/3979/getTablePlayers';
// The faces as the player history names them (PopupHistory3979.ts:525-546), the results as the statistics write them
// (PopupAnalytic3979.ts:427-440).
const FACE_NAMES = ['NHAT', 'NHI', 'TAM', 'TU', 'NGU', 'LUC'];
const RESULT_TEXT = { 3: 'TÀI', 4: 'XỈU', 11: 'BÃO' };
const stakesOf = (plan) => {
  const stakes = {};
  for (const bet of plan) stakes[bet.gate] = (stakes[bet.gate] ?? 0) + bet.chip * bet.taps;
  return stakes;
};
const sum = (numbers) => numbers.reduce((total, n) => total + n, 0);

// Self-test: what each mutation changes, and the step that must fail first (e2e/run.sh sicbo_mutations).
const MUTATIONS = {
  none: 'nothing',
  'drop-cbr': "player A's cbr frames are not heard: its bets are never seen taken",
  'drop-lbd': "player B hears every tbr without its lbd: player A's bets never seen on the wire",
  'others-hook-silent': "player B's hook on the client's chips hears nothing: player A's chips never seen flying",
  'md5-off': 'the MD5 told before the bets is heard one character off: the result does not match its commitment',
  'wam-off': "player A's pfe is heard with its win one coin more: not what the rules pay",
  'hook-returned-off': 'the host says each position got one coin more than it did: the database does not match the rules',
  'stale-token': "player A's requests are heard under the token it joined with: never seen going under the renewed one",
  'history-off': "the history answer is heard with its round's key one character off: not the round the harness knows",
  'statistics-off': "the statistics answer is heard with its latest round's first die changed: not the latest result",
  'top-winners-off': 'the top winners answer is heard with one more winner ahead of the others: not what the popup shows',
  'players-off': 'the players list answer is heard without player B: the other player never seen at the table',
  'drop-mst': "player A's mst frames are not heard: its catch-up after the reconnect is never seen",
  'resume-pbd-off': "player A's mst is heard without its stake: its stake never seen back after the reconnect",
  'rebet-unheard': "player A's cbr frames after its socket dropped are not heard: its bet after the reconnect never seen taken",
  'bigwin-hook-silent': "player A's hook on the client's BigWin banner hears nothing: the synthetic bonus win never seen shown",
};

class FirstFailure extends Error {}
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
const utcStamp = (d) => d.toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
const firstLine = (e) => String(e?.message ?? e).split('\n')[0];
// A token compared without being kept: the first 12 hex digits of its SHA-256.
const fingerprint = (token) => (typeof token === 'string' && token !== '' ? crypto.createHash('sha256').update(token).digest('hex').slice(0, 12) : null);
// The token a request goes under: "token" in every request of the game (BGS:580-612), "tkn" in exTkn (GN:876-890).
const tokenOf = (message) => (typeof message?.data?.token === 'string' ? message.data.token
  : typeof message?.data?.tkn === 'string' ? message.data.tkn : null);
// The platform's credentials (at_ access, rt_ refresh, sg_ signature, ws_ handle) masked in what is kept (as tienlen-flow.mjs).
const mask = (text) => text.replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…');
const commandOf = (data) => data?.commandId ?? data?.cId ?? null;
const sameBonus = (stored, told) => (stored?.gate ?? null) === (told?.gate ?? null) && (stored?.multiplier ?? null) === (told?.multiplier ?? null);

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
    this.messages = [];       // every decoded cc30 message: { page, atMs, direction, kind, ev, data, namespace }
    this.decodeErrors = [];
    this.sockets = [];
    this.pageIds = new Map();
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

  /** The epoch ms of a moment on the recorder's clock: the page's own Date.now() is on the same machine's clock. */
  epochOf(atMs) { return this.startedAt + atMs; }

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
          device.page.evaluate(() => (window.__sb ? window.__sb.probe() : { error: 'no page helpers on this document' })),
          sleep(5_000).then(() => ({ error: 'no answer from the page within 5 s' })),
        ]);
      } catch (error) {
        pages[device.label] = { error: String(error?.message ?? error).slice(0, 200) };
      }
    }
    step.pages = pages;
    console.log(`STATE at "${step.name}" — ${mask(JSON.stringify(pages))}`);
  }

  /** The messages one page received (direction in) or sent (out) with this event name, oldest first. */
  heard(pageId, direction, ev) {
    return this.messages.filter((m) => m.page === pageId && m.direction === direction && m.ev === ev);
  }
}

// What a mutation makes the harness hear (never what the page or the server does): the self-test's.
function mutate(cfg, device, message) {
  const { mutation } = cfg;
  if (mutation === 'drop-cbr' && device.label === 'player A' && message.ev === 'cbr') return null;
  if (mutation === 'drop-lbd' && device.label === 'player B' && message.ev === 'tbr') return { ...message, data: { ...message.data, lbd: [] } };
  if (mutation === 'md5-off' && message.ev === 'tsu' && typeof message.data?.md5 === 'string') {
    const md5 = message.data.md5;
    return { ...message, data: { ...message.data, md5: (md5[0] === '0' ? '1' : '0') + md5.slice(1) } };
  }
  if (mutation === 'wam-off' && device.label === 'player A' && message.ev === 'pfe') return { ...message, data: { ...message.data, wam: Number(message.data.wam) + 1 } };
  if (mutation === 'stale-token' && device.label === 'player A' && message.direction === 'out' && tokenOf(message) !== null) {
    // The first request is the join's, under the lobby's token: every later one is heard under it too.
    device.joinedWith = device.joinedWith ?? tokenOf(message);
    const field = typeof message.data.token === 'string' ? 'token' : 'tkn';
    return { ...message, data: { ...message.data, [field]: device.joinedWith } };
  }
  if (mutation === 'drop-mst' && device.label === 'player A' && message.ev === 'mst') return null;
  if (mutation === 'resume-pbd-off' && device.label === 'player A' && message.ev === 'mst' && message.data && typeof message.data === 'object') {
    const data = {};
    for (const [key, value] of Object.entries(message.data)) {
      data[key] = value && typeof value === 'object' && 'pbd' in value ? { ...value } : value;
      if (data[key] !== value) delete data[key].pbd;
    }
    return { ...message, data };
  }
  if (mutation === 'rebet-unheard' && device.label === 'player A' && message.ev === 'cbr' && device.droppedAtMs !== undefined) return null;
  return message;
}

// What a mutation makes the harness hear of a popup's answer (never what the page got): the self-test's.
function mutateAnswer(cfg, device, pathname, body, otherId) {
  const { mutation } = cfg;
  if (device.label !== 'player A' || !body || typeof body !== 'object') return body;
  const copy = structuredClone(body);
  const data = copy.data;
  if (mutation === 'history-off' && pathname === HISTORY_PATH && typeof data?.resultList?.[0]?.result?.[0]?.key === 'string') {
    const dice = data.resultList[0].result[0];
    dice.key = (dice.key[0] === 'A' ? 'B' : 'A') + dice.key.slice(1);
    return copy;
  }
  if (mutation === 'statistics-off' && pathname === LAST_RESULT_PATH && Array.isArray(data?.resultList?.[0]?.facesList)) {
    const faces = data.resultList[0].facesList;
    faces[0] = (Number(faces[0]) % 6) + 1;
    return copy;
  }
  if (mutation === 'top-winners-off' && pathname === TOP_WINNERS_PATH && data && typeof data === 'object') {
    data.winners = [{ rank: 1, displayName: 'e2e-mutation', winAmount: 1, avt: 'avatar_01' }, ...(Array.isArray(data.winners) ? data.winners : [])];
    return copy;
  }
  if (mutation === 'players-off' && pathname === PLAYERS_PATH && typeof data?.players === 'string') {
    data.players = data.players.split(',').filter((row) => row !== '' && row.split(':')[0] !== otherId).join(',');
    return copy;
  }
  return body;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names. The BT
// framework's components are found by their base class, so the game's subclasses (CompoBet3979, …) are found too.
function pageHelpers(options) {
  // Every WebSocket the page opens (login-flow.mjs's way): the harness drops the Sicbo socket as a lost network drops it —
  // closed under the client, which hears only that it closed and reconnects as it always does (dropSocket).
  const RealWebSocket = window.WebSocket;
  const sockets = [];
  function TrackedWebSocket(url, protocols) {
    const socket = protocols === undefined ? new RealWebSocket(url) : new RealWebSocket(url, protocols);
    sockets.push(socket);
    return socket;
  }
  TrackedWebSocket.prototype = RealWebSocket.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) TrackedWebSocket[name] = RealWebSocket[name];
  window.WebSocket = TrackedWebSocket;
  const pathOf = (url) => {
    try {
      return new URL(url, location.href).pathname;
    } catch {
      return '';
    }
  };

  window.__sb = {
    others: [],
    othersHook: false,
    gateBonuses: [],    // CompoBet3979.showGateBonus: { atMs, gate, multiplier }
    bigWins: [],        // BigWin3979.showWinGateBonus: { atMs, gate, amount, multiplier }
    injected: [],       // the synthetic bonuses fed to the result path: { atMs, gate, multiplier, hundredths, dr, told }
    topRows: [],        // TopWinnerItem3979.updateRankItemUI since the top winners opened: { rank, displayName, winAmount }
    bonusHooks: false,
    topHook: false,
    bonusArmed: null,
    spedUp: null,
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    components(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      if (!cls || !scene) return [];
      return scene.getComponentsInChildren(cls).filter((c) => c.node && c.node.activeInHierarchy);
    },
    component(name) { return this.components(name)[0] || null; },
    // A component whether its node is on screen or not: a menu or a popup hidden until it is shown.
    anyComponent(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls)[0] || null : null;
    },
    label(node) {
      const cls = this.cls('cc.Label');
      const label = node && cls ? node.getComponent(cls) : null;
      return label ? label.string : null;
    },
    digits(text) { const d = String(text ?? '').replace(/\D/g, ''); return d === '' ? null : Number(d); },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    noti() { const c = this.cls('NotiView'); return c && (c.instance || (c.getInstance && c.getInstance())); },
    toast() { const n = this.noti(); return n && n.message ? n.message.string : null; },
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
    playSicbo(gid) { this.lobby().playGame(gid); },
    table() {
      const compo = this.component('BTCompoBet');
      const holder = this.component('BTChipHolder');
      const players = this.component('BTPlayerManager');
      const extend = players && players.extendPlayers;
      const extendNode = extend && (extend.node || extend);
      const active = holder && holder.getDataStore && holder.getDataStore().getCurrentChipInfo ? holder.getDataStore().getCurrentChipInfo() : null;
      return {
        scene: window.cc && cc.director.getScene() ? cc.director.getScene().name : null,
        gates: compo && compo.listBetBoxes ? compo.listBetBoxes.length : 0,
        betsDisabled: compo ? compo.isDisableAllBets === true : null,
        chips: holder && Array.isArray(holder.chipsArr) ? holder.chipsArr.map((node) => Number(node.chipValue)) : [],
        chip: active ? Number(active.chipValue) : null,
        seated: players && players.mapPlayerViewById ? Object.keys(players.mapPlayerViewById) : [],
        crowdShown: extendNode ? extendNode.active === true : null,
      };
    },
    // A chip of the table's holder, by its value, as a tap on it chooses it (BTChipHolder.addEvent: TOUCH_END →
    // activeItem — the chip the next taps on a gate bet, in the data store's active chip).
    chooseChip(value) {
      const holder = this.component('BTChipHolder');
      const node = holder && Array.isArray(holder.chipsArr) ? holder.chipsArr.find((n) => Number(n.chipValue) === value) : null;
      if (!node) return false;
      holder.activeItem(node.id);
      return Number(holder.getDataStore().getCurrentChipInfo().chipValue) === value;
    },
    // The table takes a tap on a gate only when its betting state allows: BettingState3979.onBettingBox drops a tap that
    // comes within 0.1 s of the last (update: _accTimeDelayBettingBox) — a person never taps that fast, a harness does.
    bettingReady() {
      const state = this.component('BettingState3979');
      return Boolean(state && state._enableBettingBox === true);
    },
    bettingRunning() {
      const state = this.component('BettingState3979');
      return Boolean(state && state.isRunning());
    },
    // A tap on a gate's box, as a touch that starts and ends on it (BTCompoBet._touchStart / _touchEnd → its callback,
    // BettingState3979.onBettingBox): true when the table took it — its handler closed the throttle behind it.
    tapGate(gate) {
      const state = this.component('BettingState3979');
      const compo = this.component('BTCompoBet');
      const box = compo && compo._getBetBoxById(gate);
      if (!box || !state || state._enableBettingBox !== true) return false;
      compo._touchStart(box);
      compo._touchEnd(box);
      return state._enableBettingBox === false;
    },
    // The stake the table shows as the player's own on a gate (BTBetItem.updateBetting: its box's bettingValue, and the
    // amount shown on it).
    myStake(gate) {
      const compo = this.component('BTCompoBet');
      const box = compo && compo._getBetBoxById(gate);
      if (!box) return null;
      const item = box.getComponent(this.cls('BTBetItem'));
      const betting = item && item.betting;
      return { amount: Number(box.bettingValue || 0), shown: Boolean(betting && betting.active), text: betting ? this.label(betting.getChildByName('betValue')) : null };
    },
    // The chips atlas as the client's sprites read it: how many frames, and a chip of each kind found by its name.
    chipsAtlas(uuid) {
      const atlas = window.cc && cc.assetManager.assets.get(uuid);
      if (!atlas) return { loaded: false };
      const frames = typeof atlas.getSpriteFrames === 'function' ? atlas.getSpriteFrames() : [];
      return {
        loaded: true,
        frames: frames.length,
        named: ['50000000_mobile', '10000_mobile', '1000', 'glow_mobile'].filter((name) => Boolean(atlas.getSpriteFrame(name))),
      };
    },
    // Other players' chips heard where the client makes them fly (BetWriter3979.makeScriptOthersBetting: an
    // _otherPlayerBetting script for each bet of another player, its player the seat's or none — the crowd's).
    hookOthers() {
      if (this.othersHook) return true;
      const writer = this.cls('BetWriter3979');
      if (!writer || typeof writer.prototype.makeScriptOthersBetting !== 'function') return false;
      const original = writer.prototype.makeScriptOthersBetting;
      const heard = this.others;
      const silent = options.mutation === 'others-hook-silent' && options.label === 'player B';
      writer.prototype.makeScriptOthersBetting = function (data) {
        const scripts = original.call(this, data);
        if (!silent && Array.isArray(scripts)) {
          for (const script of scripts) {
            if (script && script.code === '_otherPlayerBetting') {
              const player = script.data && script.data.player;
              heard.push({ atMs: Date.now(), player: player ? String(player.externalId ?? player.eui ?? player.id ?? '') : null, seat: player ? player.seat ?? null : null, gate: Number(script.data.betId), amount: Number(script.data.betAmount) });
            }
          }
        }
        return scripts;
      };
      this.othersHook = true;
      return true;
    },
    // What the client shows of a bonus: on its gate (CompoBet3979.showGateBonus: a GateBonus3979 ×N on the gate, from
    // ShowResultState3979 or the table's setup), and the banner of one's own bonus win (BigWin3979.showWinGateBonus, which
    // its node carries: ShowResultState3979.ts:175-185). And the client's result path (GameWriter3979.makeScriptPlayerState,
    // which every pse goes through: BTGameStateTable.ts:343-354 → BTDirector renderPlayerState), where the synthetic bonus
    // is fed once armed.
    hookBonus() {
      if (this.bonusHooks) return true;
      const compo = this.cls('CompoBet3979');
      const writer = this.cls('GameWriter3979');
      const director = this.component('GameDirector3979');
      const banner = director && director.bigWin;
      if (!compo || !writer || !banner || typeof compo.prototype.showGateBonus !== 'function'
          || typeof writer.prototype.makeScriptPlayerState !== 'function' || typeof banner.showWinGateBonus !== 'function') return false;
      const sb = this;
      const silent = options.mutation === 'bigwin-hook-silent' && options.label === 'player A';
      const showGateBonus = compo.prototype.showGateBonus;
      compo.prototype.showGateBonus = function (bonus) {
        sb.gateBonuses.push({ atMs: Date.now(), gate: Number(bonus && bonus.gateType), multiplier: Number(bonus && bonus.bonus) });
        return showGateBonus.apply(this, arguments);
      };
      const showWinGateBonus = banner.showWinGateBonus;
      banner.showWinGateBonus = function (wins, multiplier) {
        const win = Array.isArray(wins) ? wins[0] : null;
        if (!silent) sb.bigWins.push({ atMs: Date.now(), gate: Number(win && win.betId), amount: Number(win && win.betAmount), multiplier: Number(multiplier) });
        sb.speedDown();
        return showWinGateBonus.apply(this, arguments);
      };
      const makeScriptPlayerState = writer.prototype.makeScriptPlayerState;
      writer.prototype.makeScriptPlayerState = function (state) {
        if (sb.bonusArmed && state && Number(state.cs) === 3 && typeof state.dr === 'string') sb.inject(state);
        return makeScriptPlayerState.apply(this, arguments);
      };
      this.bonusHooks = true;
      return true;
    },
    armBonus(spec) {
      this.bonusArmed = spec;
      return true;
    },
    // CLIENT-SIDE ONLY, armed by the harness for one round: the round's pse as the client got it, with a bonus on a gate
    // its dice win — their total's (Tổng 4..17: 39..52), or for 1-1-1 and 6-6-6 (no total gate) Bộ ba of the face — and a
    // win on it (gbr, in hundredths); a real bonus the round had is set aside on this page. The banner comes ~14 s into
    // phase 3 (ShowResultState3979._onShowGameResult), and a round without a bonus has 10 s of it: its actions run faster.
    inject(state) {
      const armed = this.bonusArmed;
      this.bonusArmed = null;
      const dice = String(state.dr).split(':')[0].split(',').map(Number);
      const total = dice[0] + dice[1] + dice[2];
      const gate = total >= 4 && total <= 17 ? total + 35 : 11 + dice[0];
      this.injected.push({ atMs: Date.now(), gate, multiplier: armed.multiplier, hundredths: armed.hundredths, dr: String(state.dr), told: state.gb || null });
      state.gb = `${gate}:${armed.multiplier}`;
      state.gbr = `${gate}:${armed.hundredths}`;
      this.speedUp(armed.speed);
    },
    speedUp(factor) {
      const state = this.anyComponent('ShowResultState3979');
      if (!state || this.spedUp) return;
      const own = Object.prototype.hasOwnProperty.call(state, 'callUpdateState');
      const callUpdateState = state.callUpdateState;
      state.callUpdateState = function (dt) { return callUpdateState.call(this, dt * factor); };
      this.spedUp = { state, own, callUpdateState };
      setTimeout(() => this.speedDown(), 15000);
    },
    speedDown() {
      if (!this.spedUp) return;
      const { state, own, callUpdateState } = this.spedUp;
      if (own) state.callUpdateState = callUpdateState;
      else delete state.callUpdateState;
      this.spedUp = null;
    },
    // The rows the top winners popup fills (PopupTopWinner3979._updateRankItemUI → TopWinnerItem3979.updateRankItemUI).
    hookTopWinners() {
      if (this.topHook) return true;
      const item = this.cls('TopWinnerItem3979');
      if (!item || typeof item.prototype.updateRankItemUI !== 'function') return false;
      const sb = this;
      const updateRankItemUI = item.prototype.updateRankItemUI;
      item.prototype.updateRankItemUI = function (row) {
        sb.topRows.push({ rank: Number(row && row.rank), displayName: String(row && row.displayName), winAmount: Number(row && row.winAmount) });
        return updateRankItemUI.apply(this, arguments);
      };
      this.topHook = true;
      return true;
    },
    // History: the table's menu, then its History button, as a person taps them (MenuOptions3979: btnMenu →
    // _showMenuOptions, btnHistory → _onHandleShowHistory → SHOW_HISTORY → PopupManager3979.showHistoryPopup).
    async openHistory() {
      const menu = this.anyComponent('MenuOptions3979');
      if (!menu || !menu.btnMenu || !menu.btnHistory) return false;
      menu.btnMenu.emit('click', menu.btnMenu);
      await new Promise((resolve) => setTimeout(resolve, 500));
      menu.btnHistory.emit('click', menu.btnHistory);
      return true;
    },
    // Statistics: what its button calls (R3979L.scene clickEvents → GameDirector3979.showAnalyticPopup → SHOW_STATISTIC).
    openStatistics() {
      const director = this.component('GameDirector3979');
      if (!director) return false;
      director.showAnalyticPopup();
      return true;
    },
    // Top winners: the on-board button (GameDirector3979._bindProps: btnRankOnBoard click → SHOW_TOP_WINNERS).
    openTopWinners() {
      const director = this.component('GameDirector3979');
      if (!director || !director.btnRankOnBoard || !this.hookTopWinners()) return false;
      this.topRows = [];
      director.btnRankOnBoard.emit('click', director.btnRankOnBoard);
      return true;
    },
    // The players list: what the button by the seats calls (R3979L.scene clickEvents → onClickShowUserPopup).
    openPlayers() {
      const director = this.component('GameDirector3979');
      if (!director) return false;
      director.onClickShowUserPopup();
      return true;
    },
    history() {
      const popup = this.component('PopupHistory3979');
      if (!popup) return { shown: false };
      return {
        shown: popup.isShowing === true,
        matchId: popup.txtMatchID ? popup.txtMatchID.string : null,
        md5: popup.txtMd5 ? popup.txtMd5.string : null,
        key: popup.txtKey ? popup.txtKey.string : null,
        keyR: popup.txtKeyResult ? popup.txtKeyResult.string : null,
        keyS: popup.txtKeySymbol ? popup.txtKeySymbol.string : null,
        rows: Number(popup.countLeftItem || 0) + Number(popup.countRightItem || 0),
        page: this.label(popup.pageIndex),
      };
    },
    statistics() {
      const popup = this.component('PopupAnalytic3979');
      if (!popup) return { shown: false };
      return {
        shown: popup.isShowing === true,
        matchId: popup.txtMatchId ? popup.txtMatchId.string : null,
        result: popup.result && popup.result.active ? this.label(popup.result) : null,
      };
    },
    topWinners() {
      const popup = this.component('PopupTopWinner3979');
      return { shown: Boolean(popup && popup.isShowing), loading: Boolean(popup && popup.preloadIcon && popup.preloadIcon.active), rows: this.topRows.slice() };
    },
    // The players list as the client holds it, and whom its writer seats (the list leaves out the player and the seated:
    // BTPlayerWriter.makeScriptAllPlayerList).
    players() {
      const popup = this.anyComponent('PopupListUser3979');
      const director = this.component('GameDirector3979');
      const writer = director && director.writer && director.writer.playerWriter;
      const seated = writer ? Object.values(writer.mapPlayerById || {}).filter((p) => p && p.seat <= writer.maxSeat).map((p) => String(p.externalId)) : [];
      if (!popup) return { shown: false, seated };
      return {
        shown: popup.isShowListUserDialog === true,
        loading: Boolean(popup.loadingIcon && popup.loadingIcon.active),
        page: popup._currPage ?? null,
        listed: Object.keys(popup._mapPlayerViewById || {}),
        seated,
      };
    },
    // A popup closed as its close button closes it (its hide).
    closePopup(name) {
      const popup = this.anyComponent(name);
      if (!popup || typeof popup.hide !== 'function') return false;
      popup.hide(null);
      return true;
    },
    // The Sicbo socket closed under the client, as a lost network closes it: how many were open.
    dropSocket() {
      let closed = 0;
      for (const socket of sockets) {
        if (pathOf(socket.url) === '/socket.io/' && socket.readyState === RealWebSocket.OPEN) {
          socket.close(4000, 'e2e: the network is lost');
          closed++;
        }
      }
      return closed;
    },
    // The MD5 the client holds for its round (GameWriter3979._md5: the FIRST one of the round, GameWriter3979.ts:241) and what its
    // MD5 box shows once the key is told (MD53979.showKeyResult: keyR + keyS + key).
    md5() {
      const director = this.component('GameDirector3979');
      const writer = director && director.writer;
      const box = this.anyComponent('MD53979');
      return { held: writer && writer.getKeyMD5 ? writer.getKeyMD5() : null, shown: box ? box.contentValue ?? null : null };
    },
    probe() {
      return {
        lobby: this.lobbyState(), table: this.table(), toast: this.toast(), others: this.others.slice(-10),
        bonus: { gateBonuses: this.gateBonuses.slice(-3), bigWins: this.bigWins.slice(-3), injected: this.injected.slice(-2) },
      };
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
  await context.addInitScript(pageHelpers, { mutation: rec.cfg.mutation, label: device.label });
  context.on('page', (page) => {
    rec.pageIds.set(page, device.pageId);
    page.on('websocket', (ws) => {
      const url = new URL(ws.url());
      // The token the socket opened under, as a fingerprint: the URL a reconnect opens carries the renewed one.
      rec.sockets.push({ page: device.pageId, atMs: rec.now(), path: url.pathname, host: url.host, token: fingerprint(url.searchParams.get('token')) });
      if (url.pathname !== '/socket.io/') return;
      // One decoder a connection: its key is its own socket-info's.
      const decoder = createCc30Decoder();
      const hear = (direction) => (frame) => {
        for (const decoded of decoder.push(direction, frame.payload)) {
          if (decoded.kind === 'error') {
            rec.decodeErrors.push({ page: device.pageId, atMs: rec.now(), ...decoded });
            continue;
          }
          const message = mutate(rec.cfg, device, decoded);
          if (message) rec.messages.push({ page: device.pageId, atMs: rec.now(), ...message });
        }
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
function psqlJson(statement) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe', [process.env.E2E_PG, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) return { ok: false, error: (run.stderr ?? '').slice(0, 400) };
  try {
    return JSON.parse(run.stdout.trim());
  } catch {
    return { ok: false, error: `not JSON: ${run.stdout.slice(0, 200)}` };
  }
}

async function hostHook(cfg, request) {
  if (request.op === 'sicbo-round') {
    return psqlJson(`
      SELECT json_build_object(
        'ok', true, 'status', r.status, 'steered', r.steered, 'md5', r.md5, 'key', r.result_key,
        'dice', json_build_array(r.die1, r.die2, r.die3),
        'drawn', CASE WHEN r.steered THEN json_build_array(r.drawn_die1, r.drawn_die2, r.drawn_die3) END,
        'bonus', CASE WHEN r.bonus_gate IS NULL THEN NULL ELSE json_build_object('gate', r.bonus_gate, 'multiplier', r.bonus_multiplier) END,
        'applied', (SELECT count(*) FROM game.sicbo_result_override AS o WHERE o.applied_round_id = r.id AND o.status = 2),
        'players', coalesce((SELECT json_agg(json_build_object('username', p.username, 'stake', rp.stake, 'returned', rp.returned,
                       'bets', (SELECT json_object_agg(b.gate, b.amount) FROM (SELECT x.gate, sum(x.amount)::bigint AS amount FROM game.sicbo_bet AS x
                                                                               WHERE x.round_id = r.id AND x.player_id = rp.player_id GROUP BY x.gate) AS b)))
                               FROM game.sicbo_round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id WHERE rp.round_id = r.id), '[]'::json),
        'escrowAccounts', (SELECT count(*) FROM ledger.account AS a WHERE a.kind = 21 AND a.owner_id = r.id),
        'escrow', (SELECT coalesce(sum(a.balance), 0) FROM ledger.account AS a WHERE a.kind = 21 AND a.owner_id = r.id))
        FROM game.sicbo_round AS r WHERE r.game_id = 407 AND r.gn = ${Number(request.gn)}`);
  }
  if (request.op === 'taixiu-balances') {
    const names = request.usernames.map((name) => `'${String(name).replace(/[^a-z0-9]/g, '')}'`).join(',');
    return psqlJson(`
      SELECT json_build_object('ok', true, 'balances', coalesce(json_object_agg(p.username, a.balance), '{}'::json))
        FROM identity.player AS p JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = 1
       WHERE p.username IN (${names})`);
  }
  if (request.op === 'set-result') {
    // The admin's set function itself (V300), as the owner: the round taking bets a second from its close, or refused.
    return psqlJson(`SELECT game.admin_set_sicbo_result(407::smallint, ${request.dice.map((d) => `${Number(d)}::smallint`).join(', ')},
                            ${Number(request.bonus.gate)}::smallint, ${Number(request.bonus.multiplier)}::smallint, 'admin:e2e', 'sicbo-steer-flow')::json`);
  }
  return { ok: false, error: `no hook ${request.op} here` };
}

const phaseOf = (data) => Number(String(data?.cs ?? '').split(':')[0]);
const seatIds = (ps) => String(ps ?? '').split(',').filter(Boolean).map((seat) => seat.split(':')[0]);

// The round a page was in at a moment: the gn of the latest table state it heard by then — a tsu, or the table of its join
// (nlr) or of a catch-up (mst). A pse comes after its round's lock and before its phase-3 tsu.
function roundAt(rec, device, atMs) {
  let gn = null;
  for (const m of rec.messages) {
    if (m.page !== device.pageId || m.direction !== 'in' || m.atMs > atMs) continue;
    const state = m.ev === 'tsu' && m.namespace === TABLE_NAMESPACE ? m.data : m.ev === 'nlr' || m.ev === 'mst' ? m.data?.[TABLE_ID] : null;
    if (state?.gn) gn = state.gn;
  }
  return gn;
}

// The tokens a page may go under at a moment, as fingerprints: its latest renewal (update-token) — and the one before it
// within a second of the latest, a request built before it arrived — or, before any renewal, the token it joined with.
function tokensAt(rec, device, atMs) {
  const join = rec.heard(device.pageId, 'out', 'client-join-game-request')[0];
  const renewals = rec.heard(device.pageId, 'in', 'update-token').filter((m) => m.atMs <= atMs);
  const latest = renewals[renewals.length - 1];
  if (!latest) return [fingerprint(tokenOf(join))].filter(Boolean);
  const before = renewals.length > 1 ? renewals[renewals.length - 2].data.token : tokenOf(join);
  return [fingerprint(latest.data.token), ...(atMs - latest.atMs < TOKEN_GRACE_MS ? [fingerprint(before)] : [])].filter(Boolean);
}

// One player on a device of its own: boots, signs up through RegisterPopup (the client logs in at once), opens Sicbo.
async function arrive(browser, rec, cfg, player, label) {
  // The local site's certificate is a throwaway one (e2e/sicbo-local.mjs): trusted for this run alone.
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  const device = { context, page: null, pageId: rec.devices.length + 1, player, label };
  await attach(context, rec, device);
  device.page = await context.newPage();
  rec.devices.push(device);
  const { page } = device;
  await page.goto(cfg.baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
  if (!rec.step(`${label}: lobby ready, logged out`, await waitFor(page, () => {
    const s = window.__sb && window.__sb.lobbyState();
    const popups = window.__sb && window.__sb.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_TIMEOUT_MS))) return null;

  await page.evaluate(() => {
    const lobby = window.__sb.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step(`${label}: register popup opens`, await waitFor(page, () => Boolean(window.__sb.component('RegisterPopup')), null, STEP_TIMEOUT_MS))) return null;
  await page.evaluate((p) => {
    const r = window.__sb.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step(`${label}: signed up, the lobby shows its name and the sign-up grant`, await waitFor(page, ({ name, grant }) => {
    const s = window.__sb.lobbyState();
    return s.loggedIn && s.name === name && s.gold === grant;
  }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS),
  { ...(await page.evaluate(() => window.__sb.lobbyState())), lastToast: await page.evaluate(() => window.__sb.toast()) })) return null;

  await page.evaluate((gid) => window.__sb.playSicbo(gid), SICBO);
  const joined = await waitUntil(() => rec.heard(device.pageId, 'in', 'nlr')[0], JOIN_TIMEOUT_MS);
  if (!rec.step(`${label}: Sicbo opens from the lobby and joins the table (nlr)`, Boolean(joined),
    joined ? { table: joined.data?.userInfo?.tableId ?? null } : { sockets: rec.sockets.filter((s) => s.page === device.pageId).map((s) => s.path) })) return null;
  if (!rec.step(`${label}: the table's gates and chips are on screen`, await waitFor(page, () => {
    const t = window.__sb.table();
    return t.gates >= 52 && t.chips.length >= 3;
  }, null, STEP_TIMEOUT_MS), await page.evaluate(() => window.__sb.table()))) return null;
  rec.step(`${label}: the harness hears the client's chips of other players (hook on BetWriter3979.makeScriptOthersBetting)`,
    await page.evaluate(() => window.__sb.hookOthers()));
  rec.step(`${label}: the harness hears the client's bonus (hooks on CompoBet3979.showGateBonus, BigWin3979.showWinGateBonus, GameWriter3979.makeScriptPlayerState)`,
    await page.evaluate(() => window.__sb.hookBonus()));
  return device;
}

async function bet(rec, device, plan, context = '') {
  const { page, label } = device;
  for (const { gate, chip, taps } of plan) {
    const chosen = await page.evaluate((value) => window.__sb.chooseChip(value), chip);
    let tapped = 0;
    for (let i = 0; i < taps && chosen; i++) {
      // As a person taps: once the table is ready for the next one.
      if (await waitFor(page, () => window.__sb.bettingReady(), null, STEP_TIMEOUT_MS)
          && await page.evaluate((g) => window.__sb.tapGate(g), gate)) {
        tapped++;
      }
    }
    if (!rec.step(`${label}${context}: ${chip * taps} on ${GATE_NAME[gate]} — chip ${chip} chosen, the gate tapped ${taps} time(s)`,
      chosen && tapped === taps, { chosen, tapped, table: await page.evaluate(() => window.__sb.table()) })) return false;
  }
  return true;
}

// One chip on each gate of a net, one tap each.
async function betNet(rec, device, net, context) {
  const { page, label } = device;
  const gates = Object.keys(net).map(Number);
  const chosen = await page.evaluate((value) => window.__sb.chooseChip(value), NET_CHIP);
  let tapped = 0;
  for (const gate of gates) {
    if (!chosen) break;
    if (await waitFor(page, () => window.__sb.bettingReady(), null, STEP_TIMEOUT_MS)
        && await page.evaluate((g) => window.__sb.tapGate(g), gate)) {
      tapped++;
    }
  }
  return rec.step(`${label}${context}: ${NET_CHIP} on each of the ${gates.length} gates a bonus can fall on (Đôi, Cặp, Tổng) — chip ${NET_CHIP} chosen, each gate tapped once`,
    chosen && tapped === gates.length, { chosen, tapped, table: await page.evaluate(() => window.__sb.table()) });
}

// The socket's token renewed after the join — update-token, a plain event on "/" (SicboSession.RenewTokenAsync) — and every
// request the client sends from a second after it, until any later renewal, under the new token.
function checkTokenRenewal(rec, device) {
  const join = rec.heard(device.pageId, 'out', 'client-join-game-request')[0];
  const renewals = rec.heard(device.pageId, 'in', 'update-token');
  const renewal = join ? renewals.find((m) => m.atMs >= join.atMs) : null;
  const next = renewal ? renewals.find((m) => m.atMs > renewal.atMs) : null;
  const requests = renewal ? rec.messages.filter((m) => m.page === device.pageId && m.direction === 'out' && m.kind === 'message'
    && tokenOf(m) !== null && m.atMs > renewal.atMs + TOKEN_GRACE_MS && (!next || m.atMs <= next.atMs)) : [];
  return rec.step(`${device.label}: its token is renewed after the join (update-token on "/"), and its requests from then on carry the new one`,
    Boolean(join && renewal) && renewal.namespace === '/' && renewal.data.token !== tokenOf(join)
      && requests.length > 0 && requests.every((m) => tokenOf(m) === renewal.data.token),
    {
      joinedWith: fingerprint(tokenOf(join)),
      renewed: fingerprint(renewal?.data?.token),
      requests: requests.slice(-8).map((m) => ({ ev: m.ev, token: fingerprint(tokenOf(m)) })),
    });
}

// The table's money at the lock, as player A's page is told it (tsu phase 2 tbd): every stake the run placed in the round —
// on staging nobody else bets.
async function lockOf(rec, device, gn, stakes) {
  const lock = await waitUntil(() => rec.heard(device.pageId, 'in', 'tsu').find((m) => m.data.gn === gn && phaseOf(m.data) === 2), ROUND_TIMEOUT_MS);
  const tableWant = {};
  for (const own of Object.values(stakes)) for (const [gate, amount] of Object.entries(own)) tableWant[gate] = (tableWant[gate] ?? 0) + amount;
  rec.step(`round ${gn}: at the lock the table holds both players' stakes (tsu tbd)`, Boolean(lock) && sameCoins(coinsByGate(lock.data.tbd), tableWant),
    { want: tableWant, tbd: lock?.data?.tbd ?? null });
  return lock;
}

// The result as each page is told it after the lock (or, the lock unseen, after betting opened), against what was committed
// before the bets: { shown: the pse of each page, result, bonus }, or null when there is none to go on with.
async function resultOf(rec, devices, gn, md5, after, cfg) {
  const shown = await waitUntil(() => {
    const told = devices.map((device) => rec.heard(device.pageId, 'in', 'pse').find((m) => m.atMs > after));
    return told.every(Boolean) ? told : null;
  }, ROUND_TIMEOUT_MS);
  if (!rec.step(`round ${gn}: the result is told to both (pse)`, Boolean(shown))) return null;
  const result = parseDr(shown[0].data.dr);
  const bonus = parseBonus(shown[0].data.gb);
  rec.step(`round ${gn}: both are told the steered result — 6-6-5 (17 Tài), the bonus Đôi 6 ×88, keyR 6-6-5`,
    Boolean(result) && result.dice.join('-') === STEER.dice.join('-') && result.total === 17 && result.type === 3
      && sameBonus(STEER.bonus, bonus) && shown[0].data.keyR === '6-6-5'
      && shown.every((m) => m.data.dr === shown[0].data.dr && m.data.gb === shown[0].data.gb),
    { dr: shown.map((m) => m.data.dr), gb: shown.map((m) => m.data.gb), keyR: shown[0].data.keyR });

  const round = await hostHook(cfg, { op: 'sicbo-round', gn: Number(String(gn).replace('#', '')) });
  const drawnKeyR = Array.isArray(round.drawn) ? round.drawn.join('-') : null;
  rec.step(`round ${gn}: the database holds it steered at the close — 6-6-5 and Đôi 6 ×88, the set result applied, what was drawn kept`,
    round.ok === true && round.steered === true && round.dice?.join('-') === '6-6-5' && sameBonus(round.bonus, STEER.bonus)
      && round.applied === 1 && Array.isArray(round.drawn),
    { steered: round.steered, dice: round.dice, drawn: round.drawn, bonus: round.bonus, applied: round.applied });

  // The MD5 every page was told before the bets: the one the round was opened with, never another.
  const before = devices.flatMap((device) => rec.heard(device.pageId, 'in', 'tsu')
    .filter((m) => m.data.gn === gn && phaseOf(m.data) <= 2 && m.data.md5).map((m) => m.data.md5));
  rec.step(`round ${gn}: the MD5 told before the bets (tsu phases 0–2, both pages) is the one published at the open, and the database's`,
    before.length > 0 && before.every((x) => x === md5) && round.md5 === md5, { told: [...new Set(before)], published: md5, stored: round.md5 });
  rec.step(`round ${gn}: that MD5 opens with the dice DRAWN at the open and the round's key — not with the steered dice (accepted, Q4)`,
    md5Of(drawnKeyR, shown[0].data.keyS, shown[0].data.key) === md5 && shown[0].data.key === round.key
      && md5Of(shown[0].data.keyR, shown[0].data.keyS, shown[0].data.key) !== md5,
    { drawnKeyR, keyS: shown[0].data.keyS });

  // The client: it keeps the MD5 it was told first, and its box shows the key it was told — whatever they hash to.
  for (const device of devices) {
    const held = await waitFor(device.page, ({ want, content }) => {
      const m = window.__sb.md5();
      return m.held === want && m.shown === content;
    }, { want: md5, content: `${shown[0].data.keyR}${shown[0].data.keyS}${shown[0].data.key}` }, STEP_TIMEOUT_MS);
    rec.step(`${device.label}: the client keeps the published MD5 for its round and its MD5 box shows keyR + keyS + key`, held,
      await device.page.evaluate(() => window.__sb.md5()));
  }
  return result ? { shown, result, bonus } : null;
}

// The money of a round: what each player must get back — from its stakes, the dice and the bonus alone — against what it was
// told (pfe wam), what the database stored and paid (hook sicbo-round: its bets, its payouts, its bonus) and each player's
// main balance after (hook taixiu-balances). Step names come from the caller: the first round's are the self-test's.
async function settlementOf(rec, cfg, { gn, devices, stakes, dice, bonus, balancesBefore, names }) {
  const want = Object.fromEntries(devices.map((device) => [device.label, returnsOf(stakes[device.label], dice, bonus)]));
  for (const device of devices) {
    const finish = await waitUntil(() => rec.heard(device.pageId, 'in', 'pfe').find((m) => m.data?.gn === gn), ROUND_TIMEOUT_MS);
    rec.step(names.win(device.label), Boolean(finish) && Number(finish.data.wam) === want[device.label].total,
      { want: want[device.label], wam: finish?.data?.wam ?? null, brs: finish?.data?.brs ?? null });
  }

  // The database: the round settled — pfe goes out only once its settlement committed (SicboNarrator) —, each player's
  // bets as placed, each position paid what the rules give, the bonus the one told, the escrow empty.
  const round = await hostHook(cfg, { op: 'sicbo-round', gn: Number(String(gn).replace('#', '')) });
  const own = (username) => (round.players ?? []).find((p) => p.username === username);
  const dbOk = round.ok === true && round.status === 3 && sameBonus(round.bonus, bonus) && devices.every((device) => {
    const row = own(device.player.username);
    return row && sameCoins(row.bets ?? {}, stakes[device.label])
      && row.stake === sum(Object.values(stakes[device.label])) && row.returned === want[device.label].total;
  });
  rec.step(`round ${gn}: the database holds the bets and paid what the rules give`, dbOk, round);
  rec.step(`round ${gn}: its escrow is one account, emptied by the settlement`, round.ok === true && round.escrowAccounts === 1 && round.escrow === 0,
    { escrowAccounts: round.escrowAccounts ?? null, escrow: round.escrow ?? null });

  // Each player's main balance: what it had, less its stakes, plus its win.
  const balancesWant = Object.fromEntries(devices.map((device) => [device.player.username,
    balancesBefore[device.player.username] - sum(Object.values(stakes[device.label])) + want[device.label].total]));
  let balances = null;
  const until = Date.now() + SETTLED_WITHIN_MS;
  while (Date.now() < until) {
    balances = await hostHook(cfg, { op: 'taixiu-balances', usernames: devices.map((device) => device.player.username) });
    if (balances.ok === true && Object.entries(balancesWant).every(([name, value]) => balances.balances?.[name] === value)) break;
    await sleep(1_000);
  }
  rec.step(names.balances, balances?.ok === true && Object.entries(balancesWant).every(([name, value]) => balances.balances?.[name] === value),
    { want: balancesWant, got: balances });
  return { want, round, balancesWant };
}

async function playRound(rec, cfg, devices, facts) {
  const [a, b] = devices;
  const ids = { [a.label]: null, [b.label]: null };
  for (const device of devices) {
    const nlr = rec.heard(device.pageId, 'in', 'nlr')[0];
    ids[device.label] = nlr?.data?.userInfo?.mdu?.eui ?? null;
  }
  facts.playerIds = ids;
  const seatsWanted = [ids[a.label], ids[b.label]];

  // A round that begins from now on, seen by both: each has its whole betting time ahead, and both sit (ps).
  const since = rec.now();
  const start = await waitUntil(() => {
    const opened = devices.map((device) => rec.heard(device.pageId, 'in', 'tsu')
      .filter((m) => m.atMs >= since && m.namespace === TABLE_NAMESPACE && phaseOf(m.data) === 0)
      .find((m) => seatsWanted.every((id) => seatIds(m.data.ps).includes(id))));
    return opened.every(Boolean) && opened[0].data.gn === opened[1].data.gn ? opened : null;
  }, ROUND_TIMEOUT_MS * 2);
  if (!rec.step('round: a new round seats both players (ps) and counts them (cp)', Boolean(start) && start.every((m) => Number(m.data.cp) >= 2),
    start ? { gn: start[0].data.gn, cp: start.map((m) => m.data.cp), ps: start[0].data.ps } : { ids, tsu0: devices.map((d) => rec.heard(d.pageId, 'in', 'tsu').filter((m) => phaseOf(m.data) === 0).slice(-1)[0]?.data?.ps ?? null) })) return false;
  const gn = start[0].data.gn;
  facts.gn = gn;
  for (const device of devices) {
    const other = device === a ? b : a;
    rec.step(`${device.label}: ${other.label} sits at its table (the client's own seats)`, await waitFor(device.page,
      (id) => window.__sb.table().seated.includes(id), ids[other.label], STEP_TIMEOUT_MS), await device.page.evaluate(() => window.__sb.table()));
  }

  const betting = await waitUntil(() => {
    const open = devices.map((device) => rec.heard(device.pageId, 'in', 'tsu').find((m) => m.data.gn === gn && phaseOf(m.data) === 1));
    return open.every(Boolean) ? open : null;
  }, ROUND_TIMEOUT_MS);
  if (!rec.step(`round ${gn}: betting opens on both pages`, Boolean(betting))) return false;
  const md5 = betting[0].data.md5;

  const stakes = { [a.label]: stakesOf(PLAN.a), [b.label]: stakesOf(PLAN.b) };
  if (!(await bet(rec, a, PLAN.a)) || !(await bet(rec, b, PLAN.b))) return false;

  for (const device of devices) {
    const own = stakes[device.label];
    // Each request names the player's TOTAL on its gates (bt-betting-gate.ts getTotalAmountSubmiting) — one built before
    // the previous one's answer names that one's gates again: the last total named for each gate is what was meant.
    const sent = await waitUntil(() => {
      const requests = rec.heard(device.pageId, 'out', 'client-betting-request').filter((m) => m.data?.gn === gn);
      const named = {};
      for (const request of requests) for (const d of request.data.bettingDetails ?? []) named[Number(d.type)] = Number(d.betAmount);
      return sameCoins(named, own) ? requests : null;
    }, STEP_TIMEOUT_MS);
    rec.step(`${device.label}: its bets go out as the client sends them (client-betting-request: each gate's total, its id a string)`,
      Boolean(sent) && sent.every((r) => (r.data.bettingDetails ?? []).every((d) => typeof d.type === 'string')),
      sent ? sent.map((r) => r.data.bettingDetails) : rec.heard(device.pageId, 'out', 'client-betting-request').slice(-3).map((r) => r.data));
    const taken = await waitUntil(() => rec.heard(device.pageId, 'in', 'cbr').find((m) => m.data?.gn === gn && sameCoins(coinsByGate(m.data.pbd), own)), STEP_TIMEOUT_MS);
    rec.step(`${device.label}: its bets are taken (cbr: pbd = its stakes)`, Boolean(taken),
      { want: own, cbr: rec.heard(device.pageId, 'in', 'cbr').slice(-3).map((m) => m.data?.pbd ?? null) });
    const refused = rec.messages.filter((m) => m.page === device.pageId && m.direction === 'in' && m.ev === 'ep');
    rec.step(`${device.label}: no bet refused (no ep)`, refused.length === 0, refused.slice(0, 3).map((m) => m.data));
    checkTokenRenewal(rec, device);
  }

  // The admin sets the round's result while it takes bets (the set function picks the round taking bets).
  const set = await hostHook(cfg, { op: 'set-result', dice: STEER.dice, bonus: STEER.bonus });
  if (!rec.step(`round ${gn}: the admin sets 6-6-5 with Đôi 6 ×88 for it while it takes bets (game.admin_set_sicbo_result)`,
    set?.gn === Number(String(gn).replace('#', '')) && typeof set?.id === 'number', set)) return false;

  // Each sees the other's bets: on the wire under the other's id (it sits), and where the client makes the chips fly.
  for (const device of devices) {
    const other = device === a ? b : a;
    const otherId = ids[other.label];
    const want = stakes[other.label];
    const onWire = await waitUntil(() => {
      const total = {};
      for (const m of rec.heard(device.pageId, 'in', 'tbr').filter((t) => t.data?.gn === gn)) {
        for (const entry of m.data.lbd ?? []) {
          const coins = coinsByGate(entry[otherId]);
          if (coins) for (const [gate, amount] of Object.entries(coins)) total[gate] = (total[gate] ?? 0) + amount;
        }
      }
      return sameCoins(total, want) ? total : null;
    }, STEP_TIMEOUT_MS);
    rec.step(`${device.label}: ${other.label}'s bets reach it under ${other.label}'s seat (tbr lbd)`, Boolean(onWire),
      { want, lbd: rec.heard(device.pageId, 'in', 'tbr').filter((t) => t.data?.gn === gn).slice(-4).map((t) => t.data.lbd) });
    const chips = await waitFor(device.page, ({ id, want: w }) => {
      const total = {};
      for (const o of window.__sb.others) if (o.player === id) total[o.gate] = (total[o.gate] ?? 0) + o.amount;
      return Object.keys(w).every((gate) => total[gate] === w[gate]);
    }, { id: otherId, want }, STEP_TIMEOUT_MS);
    rec.step(`${device.label}: the client flies ${other.label}'s chips from ${other.label}'s seat (_otherPlayerBetting)`, chips,
      await device.page.evaluate(() => window.__sb.others.slice(-10)));
  }

  const lock = await lockOf(rec, a, gn, stakes);
  const told = await resultOf(rec, devices, gn, md5, lock?.atMs ?? betting[0].atMs, cfg);
  if (!told) return false;
  const { shown, result, bonus } = told;
  facts.dice = result.dice;
  rec.step(`round ${gn}: no bonus on the four even-money gates`, !shown[0].data.gb || ![EVEN, ODD, TAI, XIU].includes(Number(String(shown[0].data.gb).split(':')[0])), shown[0].data.gb ?? null);

  const balancesBefore = Object.fromEntries(devices.map((device) => [device.player.username, SIGNUP_GRANT]));
  const { want, round, balancesWant } = await settlementOf(rec, cfg, {
    gn, devices, stakes, dice: result.dice, bonus, balancesBefore,
    names: {
      win: (label) => `${label}: its win is what the rules pay (pfe wam)`,
      balances: 'balances: each player\'s main balance is its grant, less its stakes, plus its win',
    },
  });
  facts.returns = Object.fromEntries(Object.entries(want).map(([label, r]) => [label, r.total]));

  // No panic: the client never had to ask for the state (glt) while the round was told to it.
  const panics = devices.map((device) => rec.heard(device.pageId, 'out', 'glt').filter((m) => m.atMs >= betting[0].atMs));
  rec.step(`round ${gn}: no catch-up (glt) on either page while it played — the client never fell into panic`, panics.every((p) => p.length === 0),
    panics.map((p) => p.length));
  // What the next checks go on from: the round, its keys (public once shown), its stakes, payouts and the balances it left.
  facts.rounds = [roundFacts(gn, md5, shown[0].data, stakes, want, balancesWant)];
  facts.stakes = { [gn]: stakes };
  facts.db = { [gn]: round };
  return true;
}

function roundFacts(gn, md5, told, stakes, returns, balances) {
  return { gn, md5, dice: parseDr(told.dr).dice, keyR: told.keyR, keyS: told.keyS, key: told.key, stakes, returns, balances };
}

// A popup opened the client's own way, and the call it made: whether it opened, the answer's status, the token it went
// under (a fingerprint) and whether that is the player's current one, and the answer as the harness hears it.
async function popupCall(rec, device, pathname, open, otherId = null) {
  const answered = device.page.waitForResponse((response) => new URL(response.url()).pathname === pathname, { timeout: STEP_TIMEOUT_MS }).catch(() => null);
  const opened = await device.page.evaluate(open).catch((e) => `the page threw: ${firstLine(e)}`);
  const response = await answered;
  if (!response) return { opened, status: null, answer: null, atMs: rec.now() };
  const atMs = rec.now();
  const headers = await response.request().allHeaders().catch(() => ({}));
  let body = null;
  try {
    body = await response.json();
  } catch {
    body = null;
  }
  const token = fingerprint(headers.authorization);
  return { opened, status: response.status(), atMs, token, current: tokensAt(rec, device, atMs).includes(token), answer: mutateAnswer(rec.cfg, device, pathname, body, otherId) };
}

// The latest result a page was told by a moment: the round (the table state before its pse) and its dice.
function latestResultAt(rec, device, atMs) {
  const told = rec.heard(device.pageId, 'in', 'pse').filter((m) => m.atMs <= atMs);
  const last = told[told.length - 1];
  const result = last ? parseDr(last.data?.dr) : null;
  return result ? { gn: roundAt(rec, device, last.atMs), dice: result.dice } : null;
}

// The four popups of the running table on player A's page, each opened the client's own way and closed again as its close
// button closes it (its hide): History, Statistics, Top winners, the players list. Each call answered 200 under the
// player's current token (Authorization: the raw token, BTGameState.ts:1654-1656), and shown as the harness knows it.
// While betting lasts: every popup asks again when a round begins (phase 0: UPDATE_HISTORY, UPDATE_LAST_RESULT,
// CALL_UPDATE_TOP_WINNERS, _refreshPlayerList), and betting leaves 32 s without one. Returns whether they were all opened.
async function openPopups(rec, cfg, devices, facts) {
  const [a, b] = devices;
  const ids = facts.playerIds;
  const round = facts.rounds[facts.rounds.length - 1];
  const { page } = a;
  const since = rec.now();
  const quiet = await waitUntil(() => rec.heard(a.pageId, 'in', 'tsu').find((m) => m.atMs >= since && m.namespace === TABLE_NAMESPACE && phaseOf(m.data) === 1), ROUND_TIMEOUT_MS);
  if (!rec.step(`round ${quiet?.data?.gn ?? null}: betting opens — the popups are opened while it lasts`, Boolean(quiet))) return false;

  // History: the player's latest settled round, one a page (PopupHistory3979._callApi: size 1) — the last one it played.
  const history = await popupCall(rec, a, HISTORY_PATH, () => window.__sb.openHistory());
  const listed = history.answer?.data?.resultList?.[0] ?? null;
  const dice = listed?.result?.[0] ?? null;
  const own = round.stakes[a.label];
  const itemsWant = Object.fromEntries(Object.entries(own).map(([gate, stake]) => [gate, { value: stake, gain: round.returns[a.label].byGate[gate] - stake }]));
  const itemsGot = Object.fromEntries((listed?.items ?? []).map((item) => [String(item.code), { value: item.value, gain: item.gain }]));
  const byGate = (map) => JSON.stringify(Object.keys(map).sort().map((gate) => [gate, map[gate]]));
  const historyShown = await waitFor(page, (gn) => {
    const h = window.__sb.history();
    return h.shown && typeof h.matchId === 'string' && h.matchId.startsWith(`${gn} `);
  }, round.gn, STEP_TIMEOUT_MS);
  const historySeen = await page.evaluate(() => window.__sb.history());
  const historyKnown = Boolean(listed && dice) && listed.gameNum === round.gn && dice.key === round.key && dice.keyR === round.keyR
    && dice.keyS === round.keyS && dice.md5 === round.md5 && JSON.stringify(dice.facesList) === JSON.stringify(round.dice.map((d) => FACE_NAMES[d - 1]))
    && dice.score === sum(round.dice) && dice.resultType === resultTypeOf(round.dice) && byGate(itemsGot) === byGate(itemsWant)
    && listed.gain === round.returns[a.label].total - sum(Object.values(own));
  const historyOnScreen = historyShown && historySeen.md5 === dice?.md5 && historySeen.key === dice?.key && historySeen.keyR === dice?.keyR
    && historySeen.keyS === dice?.keyS && historySeen.rows === (listed?.items ?? []).length;
  rec.step(`${a.label}: History opens from the table's menu — GET history/getUserHistory 200 under its current token; it shows round ${round.gn}: its dice, MD5 and key, its bets and what each won`,
    history.opened === true && history.status === 200 && history.current === true && historyKnown && historyOnScreen,
    { opened: history.opened, status: history.status, current: history.current ?? null, answer: listed, items: itemsWant, shown: historySeen });
  await page.evaluate(() => window.__sb.closePopup('PopupHistory3979'));

  // Statistics: the last results, newest first — the latest the page was told, its dice and its commitment.
  const statistics = await popupCall(rec, a, LAST_RESULT_PATH, () => window.__sb.openStatistics());
  const latest = latestResultAt(rec, a, statistics.atMs);
  const first = statistics.answer?.data?.resultList?.[0] ?? null;
  const statisticsKnown = Boolean(latest && first) && first.gameNum === latest.gn && JSON.stringify(first.facesList) === JSON.stringify(latest.dice)
    && first.score === sum(latest.dice) && first.resultType === resultTypeOf(latest.dice) && first.keyR === keyROf(latest.dice)
    && md5Of(first.keyR, first.keyS, first.key) === first.md5;
  const resultText = first && Array.isArray(first.facesList) ? `${RESULT_TEXT[first.resultType]} (${first.facesList.join('-')})` : null;
  const statisticsShown = await waitFor(page, (gameNum) => window.__sb.statistics().matchId === gameNum, first?.gameNum ?? '#', STEP_TIMEOUT_MS);
  const statisticsSeen = await page.evaluate(() => window.__sb.statistics());
  rec.step(`${a.label}: Statistics open (the director's showAnalyticPopup, its button's handler) — GET history/getLastResult 200 under its current token; they show the latest result, round ${latest?.gn ?? null}, and its dice`,
    statistics.opened === true && statistics.status === 200 && statistics.current === true && statisticsKnown && statisticsShown && statisticsSeen.result === resultText,
    { opened: statistics.opened, status: statistics.status, current: statistics.current ?? null, latest, answer: first, want: resultText, shown: statisticsSeen });
  await page.evaluate(() => window.__sb.closePopup('PopupAnalytic3979'));

  // Top winners: today's net winners, best first — a player of the run listed with its net over the rounds it played when
  // that is above 0, absent when not; the popup's ten rows the answer's first ten, in its order.
  const top = await popupCall(rec, a, TOP_WINNERS_PATH, () => window.__sb.openTopWinners());
  const winners = Array.isArray(top.answer?.data?.winners) ? top.answer.data.winners : [];
  const nets = Object.fromEntries(devices.map((device) => [device.label,
    sum(facts.rounds.map((played) => played.returns[device.label].total - sum(Object.values(played.stakes[device.label]))))]));
  const ranked = devices.every((device) => {
    const rows = winners.filter((w) => w.displayName === device.player.displayName);
    return nets[device.label] > 0 ? rows.length === 1 && rows[0].winAmount === nets[device.label] : rows.length === 0;
  });
  const topSettled = await waitFor(page, () => {
    const t = window.__sb.topWinners();
    return t.shown && !t.loading;
  }, null, STEP_TIMEOUT_MS);
  const topSeen = await page.evaluate(() => window.__sb.topWinners());
  const rowsWant = winners.slice(0, 10).map((w) => ({ rank: Number(w.rank), displayName: String(w.displayName), winAmount: Number(w.winAmount) }));
  rec.step(`${a.label}: Top winners open (the on-board button) — GET action/3979/getTopWinnersInfo 200 under its current token; each player of the run listed with its net when it won, and the popup shows the list`,
    top.opened === true && top.status === 200 && top.current === true && ranked && topSettled
      && JSON.stringify(topSeen.rows.slice(0, rowsWant.length)) === JSON.stringify(rowsWant),
    { opened: top.opened, status: top.status, current: top.current ?? null, nets, winners: winners.slice(0, 10), shown: topSeen });
  await page.evaluate(() => window.__sb.closePopup('PopupTopWinner3979'));

  // The players list: everybody at the table (SicboRoom.Everybody), and the client lists those who neither are the player
  // nor sit (BTPlayerWriter.makeScriptAllPlayerList) — on staging both players sit: it lists none, its spinner stopped.
  const players = await popupCall(rec, a, PLAYERS_PATH, () => window.__sb.openPlayers(), ids[b.label]);
  const rows = String(players.answer?.data?.players ?? '').split(',').filter(Boolean).map((row) => row.split(':'));
  const otherRow = rows.find((row) => row[0] === ids[b.label]);
  const spinnerStopped = await waitFor(page, () => {
    const p = window.__sb.players();
    return p.shown && !p.loading;
  }, null, STEP_TIMEOUT_MS);
  const playersSeen = await page.evaluate(() => window.__sb.players());
  const expected = rows.map((row) => row[0]).filter((id) => id !== ids[a.label] && !playersSeen.seated.includes(id));
  rec.step(`${a.label}: the players list opens (the director's onClickShowUserPopup) — POST action/3979/getTablePlayers 200 under its current token; its spinner stops; the answer lists ${b.label}, and the client lists the players there who do not sit (on staging both sit: none)`,
    players.opened === true && players.status === 200 && players.current === true && Number(players.answer?.data?.currPage) >= 1
      && Boolean(otherRow) && otherRow[1] === b.player.displayName && rows.some((row) => row[0] === ids[a.label]) && spinnerStopped
      && JSON.stringify([...playersSeen.listed].sort()) === JSON.stringify([...expected].sort()),
    { opened: players.opened, status: players.status, current: players.current ?? null, answer: players.answer?.data ?? null, expected, shown: playersSeen });
  await page.evaluate(() => window.__sb.closePopup('PopupListUser3979'));
  return true;
}

// The second round: player B lays its net; player A bets, loses its socket as a lost network takes it, comes back by itself
// in the same round with its stake, bets again — and is paid right. Player A's page is fed the synthetic bonus for the round
// (client-side). Returns whether the round was played to its end.
async function reconnectRound(rec, cfg, devices, facts) {
  const [a, b] = devices;
  const ids = facts.playerIds;
  // A round whose betting opens from now on: its whole betting time ahead.
  const since = rec.now();
  const opening = await waitUntil(() => {
    const first = rec.heard(a.pageId, 'in', 'tsu').find((m) => m.atMs >= since && m.namespace === TABLE_NAMESPACE && phaseOf(m.data) === 1);
    const other = first && rec.heard(b.pageId, 'in', 'tsu').find((m) => m.data.gn === first.data.gn && phaseOf(m.data) === 1);
    return other ? [first, other] : null;
  }, ROUND_TIMEOUT_MS * 2);
  if (!rec.step(`round ${opening?.[0]?.data?.gn ?? null}: betting opens on both pages`, Boolean(opening))) return false;
  const gn = opening[0].data.gn;
  const md5 = opening[0].data.md5;
  const net = Object.fromEntries(BONUS_GATES.map((gate) => [gate, NET_CHIP]));
  const before = stakesOf([RECONNECT.before]);
  const total = stakesOf([RECONNECT.before, RECONNECT.after]);
  const stakes = { [a.label]: total, [b.label]: net };
  facts.second = { gn };
  facts.stakes[gn] = stakes;

  // Player B's net and player A's bet, drop and second bet go side by side, as two people at one table: B's 35 taps took 26 of
  // the round's ~33 s of betting on a loaded VPS (stage run 2026-10-17T08:48Z, load ~10 on 8 cores), and player A's
  // reconnect, after them, came back with the betting closed. Player A, the round's point, now has its whole betting time.
  const [netPlaced, rebet] = await Promise.all([netRound(rec, b, net, gn, since), reconnectBets(rec, a, ids, gn, since, before, total)]);
  if (!netPlaced || !rebet) return false;

  // The synthetic bonus (client-side) for this round's result on player A's page.
  await a.page.evaluate((spec) => window.__sb.armBonus(spec), SYNTHETIC);

  const lock = await lockOf(rec, a, gn, stakes);
  const told = await resultOf(rec, devices, gn, md5, lock?.atMs ?? opening[0].atMs);
  if (!told) return false;
  const { shown, result, bonus } = told;

  // CLIENT-SIDE: the client's own result path, given a bonus and a win on it, opens the BigWin banner with them.
  const injectedAt = await waitFor(a.page, () => window.__sb.injected.length > 0, null, STEP_TIMEOUT_MS);
  const banner = injectedAt && await waitFor(a.page, () => {
    const injected = window.__sb.injected[window.__sb.injected.length - 1];
    return window.__sb.bigWins.some((w) => w.atMs >= injected.atMs);
  }, null, 12_000);
  const seen = await a.page.evaluate(() => ({ injected: window.__sb.injected.slice(-1)[0] ?? null, bigWins: window.__sb.bigWins.slice(-3), gateBonuses: window.__sb.gateBonuses.slice(-3) }));
  const injected = seen.injected;
  const win = injected && seen.bigWins.find((w) => w.atMs >= injected.atMs);
  const onGate = injected && seen.gateBonuses.find((g) => g.atMs >= injected.atMs);
  rec.step(`${a.label} (client-side: a synthetic bonus fed to its own result path, not the server's): BigWin3979.showWinGateBonus runs with its win and ×${SYNTHETIC.multiplier}, the bonus shown on its gate`,
    Boolean(injected) && injected.dr === shown[0].data.dr && Boolean(banner) && Boolean(win) && win.gate === injected.gate
      && win.amount === SYNTHETIC.hundredths * 100 && win.multiplier === SYNTHETIC.multiplier
      && Boolean(onGate) && onGate.gate === injected.gate && onGate.multiplier === SYNTHETIC.multiplier,
    seen);

  const { want, round, balancesWant } = await settlementOf(rec, cfg, {
    gn, devices, stakes, dice: result.dice, bonus, balancesBefore: facts.rounds[0].balances,
    names: {
      win: (label) => `${label}: its win in round ${gn} is what the rules pay (pfe wam)`,
      balances: `balances after round ${gn}: each player's main balance is what the first round left, less its stakes, plus its win`,
    },
  });
  facts.db[gn] = round;
  facts.rounds.push(roundFacts(gn, md5, shown[0].data, stakes, want, balancesWant));

  // One catch-up on player A's page — its reconnect's — and none on player B's.
  const catchUps = devices.map((device) => rec.heard(device.pageId, 'out', 'glt').filter((m) => m.atMs >= opening[0].atMs).length);
  rec.step(`round ${gn}: ${a.label} caught up once — its reconnect's glt — and ${b.label} never`, catchUps[0] === 1 && catchUps[1] === 0, catchUps);
  return true;
}

// Player B's net in the reconnect round, taken whole. Returns whether its chips went down.
async function netRound(rec, b, net, gn, since) {
  if (!(await betNet(rec, b, net, ` (round ${gn})`))) return false;
  const netTaken = await waitUntil(() => rec.heard(b.pageId, 'in', 'cbr').find((m) => m.atMs >= since && m.data?.gn === gn && sameCoins(coinsByGate(m.data.pbd), net)), STEP_TIMEOUT_MS);
  const netRefused = rec.heard(b.pageId, 'in', 'ep').filter((m) => m.atMs >= since);
  rec.step(`${b.label}: its net in round ${gn} is taken (cbr: pbd = ${NET_CHIP} on each of its gates), none refused (no ep)`, Boolean(netTaken) && netRefused.length === 0,
    { cbr: rec.heard(b.pageId, 'in', 'cbr').filter((m) => m.atMs >= since).slice(-1).map((m) => m.data?.pbd ?? null), ep: netRefused.slice(0, 3).map((m) => m.data) });
  return true;
}

// Player A in the reconnect round: a bet, taken; its socket dropped and back by itself in the same round with its stake; a
// second bet on the same gate, naming the gate's new total. Returns whether the round can be played on.
async function reconnectBets(rec, a, ids, gn, since, before, total) {
  // Player A: a bet, taken.
  if (!(await bet(rec, a, [RECONNECT.before], ` (round ${gn})`))) return false;
  const taken = await waitUntil(() => rec.heard(a.pageId, 'in', 'cbr').find((m) => m.atMs >= since && m.data?.gn === gn && sameCoins(coinsByGate(m.data.pbd), before)), STEP_TIMEOUT_MS);
  if (!rec.step(`${a.label}: its bet in round ${gn} is taken before its socket drops (cbr: pbd = its stake)`, Boolean(taken),
    { want: before, cbr: rec.heard(a.pageId, 'in', 'cbr').filter((m) => m.atMs >= since).slice(-3).map((m) => m.data?.pbd ?? null) })) return false;

  // The drop: the Sicbo socket closed under the client. It reconnects by itself (socket.io's Manager, 500 ms on) to the URL
  // its renewed token is in (game-network.ts:1504-1508), and its new socket's socket-info puts it in panic: glt, then mst.
  const tokens = tokensAt(rec, a, rec.now());
  a.droppedAtMs = rec.now();
  const dropped = await a.page.evaluate(() => window.__sb.dropSocket());
  const back = await waitUntil(() => {
    const glt = rec.heard(a.pageId, 'out', 'glt').find((m) => m.atMs > a.droppedAtMs);
    const mst = glt && rec.heard(a.pageId, 'in', 'mst').find((m) => m.atMs > glt.atMs && commandOf(m.data) === glt.data?.commandId);
    return mst ? { glt, mst } : null;
  }, STEP_TIMEOUT_MS);
  const reopened = rec.sockets.filter((s) => s.page === a.pageId && s.path === '/socket.io/' && s.atMs > a.droppedAtMs);
  if (!rec.step(`${a.label}: its socket dropped mid-round as a lost network drops it — the client reconnects by itself (a new socket under its renewed token, glt → mst)`,
    dropped === 1 && reopened.length > 0 && reopened.every((s) => tokens.includes(s.token)) && Boolean(back),
    { dropped, reopened: reopened.map((s) => ({ atMs: s.atMs, token: s.token })), tokens, glt: rec.heard(a.pageId, 'out', 'glt').filter((m) => m.atMs > a.droppedAtMs).length,
      mst: rec.heard(a.pageId, 'in', 'mst').filter((m) => m.atMs > a.droppedAtMs).length })) return false;

  // Back in the same round with its stake: on the wire (mst: its row and the table), and on the gate's box.
  const row = back.mst.data?.[ids[a.label]];
  const state = back.mst.data?.[TABLE_ID];
  const stakeShown = await waitFor(a.page, ({ gate, amount }) => {
    const s = window.__sb.myStake(gate);
    return Boolean(s && s.amount === amount && s.shown) && window.__sb.bettingRunning();
  }, { gate: RECONNECT.before.gate, amount: RECONNECT.before.chip }, STEP_TIMEOUT_MS);
  if (!rec.step(`${a.label}: back at the table in round ${gn} — mst names the round and its stake (pbd), and the client shows its stake on the gate, betting open`,
    row?.gn === gn && state?.gn === gn && sameCoins(coinsByGate(row?.pbd), before) && stakeShown,
    { row: row ? { gn: row.gn, pbd: row.pbd ?? null, idx: row.idx ?? null } : null, table: state?.gn ?? null,
      stake: await a.page.evaluate((g) => window.__sb.myStake(g), RECONNECT.before.gate), betting: await a.page.evaluate(() => window.__sb.bettingRunning()) })) return false;

  // It bets again on the same gate: the client knows its confirmed amount, so the request names the gate's new total.
  if (!(await bet(rec, a, [RECONNECT.after], ` (round ${gn}, after its reconnect)`))) return false;
  const sent = await waitUntil(() => rec.heard(a.pageId, 'out', 'client-betting-request')
    .find((m) => m.atMs > a.droppedAtMs && m.data?.gn === gn
      && (m.data.bettingDetails ?? []).some((d) => Number(d.type) === RECONNECT.after.gate && Number(d.betAmount) === total[RECONNECT.after.gate])), STEP_TIMEOUT_MS);
  const retaken = await waitUntil(() => rec.heard(a.pageId, 'in', 'cbr').find((m) => m.atMs > a.droppedAtMs && m.data?.gn === gn && sameCoins(coinsByGate(m.data.pbd), total)), STEP_TIMEOUT_MS);
  const refused = rec.heard(a.pageId, 'in', 'ep').filter((m) => m.atMs >= since);
  rec.step(`${a.label}: it bets again after the reconnect — its request names the gate's new total, taken (cbr pbd), none refused (no ep)`,
    Boolean(sent) && Boolean(retaken) && refused.length === 0,
    { want: total, sent: rec.heard(a.pageId, 'out', 'client-betting-request').filter((m) => m.atMs > a.droppedAtMs).map((m) => m.data?.bettingDetails ?? null),
      cbr: rec.heard(a.pageId, 'in', 'cbr').filter((m) => m.atMs > a.droppedAtMs).slice(-3).map((m) => m.data?.pbd ?? null), ep: refused.slice(0, 3).map((m) => m.data) });
  return true;
}

// Every natural bonus the run saw (pse gb, ~3 % of rounds: nothing can force one): a gate its dice win, of a kind a bonus
// falls on, as the database stored it; shown on each page told it (CompoBet3979.showGateBonus); to a player with a stake on
// its gate, its win (gbr = stake × rate × multiplier) and the BigWin banner opened with it — to any other, no gbr. What
// player A's page showed in the second round is left out: its result path was fed the synthetic bonus.
async function naturalBonuses(rec, cfg, devices, facts) {
  const seen = [];
  for (const device of devices) {
    for (const pse of rec.heard(device.pageId, 'in', 'pse')) {
      if (pse.data?.gb === undefined || pse.data?.gb === null || pse.data?.gb === '') continue;
      seen.push({ device, pse, gn: roundAt(rec, device, pse.atMs) });
    }
  }
  facts.bonuses = [...new Set(seen.map((s) => `${s.gn} ${s.pse.data.gb}`))];
  if (seen.length === 0) {
    console.log('natural bonus: none in the rounds this run saw');
    return;
  }
  const pages = await Promise.all(devices.map((device) => device.page.evaluate(() => ({ gateBonuses: window.__sb.gateBonuses, bigWins: window.__sb.bigWins }))));
  for (const gn of [...new Set(seen.map((s) => s.gn))]) {
    const told = seen.filter((s) => s.gn === gn);
    const { gb, dr } = told[0].pse.data;
    const bonus = parseBonus(gb);
    const result = parseDr(dr);
    const stored = facts.db?.[gn] ?? (gn ? await hostHook(cfg, { op: 'sicbo-round', gn: Number(String(gn).replace('#', '')) }) : null);
    rec.step(`round ${gn}: a natural bonus, ${gb} — on a gate its dice win, of a kind a bonus falls on (Đôi, Cặp, Tổng), ×2, 5, 10 or 88, as the database stored it`,
      Boolean(result) && isBonusOf(bonus, result.dice) && told.every((s) => s.pse.data.gb === gb) && stored?.ok === true && sameBonus(stored.bonus, bonus),
      { gb, dice: result?.dice ?? null, stored: stored?.bonus ?? null });
    if (!bonus || !result) continue;
    for (const { device, pse } of told) {
      const { gateBonuses, bigWins } = pages[devices.indexOf(device)];
      const from = rec.epochOf(pse.atMs) - 1_000;
      const to = rec.epochOf(pse.atMs) + 30_000;
      const inRound = (entry) => entry.atMs >= from && entry.atMs <= to;
      // Player A's page in the second round showed the synthetic bonus in its place: what it was told is checked, not shown.
      if (!(device === devices[0] && gn === facts.second?.gn)) {
        rec.step(`${device.label}: round ${gn}'s bonus is shown on its gate (CompoBet3979.showGateBonus)`,
          gateBonuses.some((g) => inRound(g) && g.gate === bonus.gate && g.multiplier === bonus.multiplier), gateBonuses.filter(inRound));
      }
      const stake = facts.stakes?.[gn]?.[device.label]?.[bonus.gate] ?? 0;
      if (stake > 0) {
        const winWant = returnsOf({ [bonus.gate]: stake }, result.dice, bonus).total;
        rec.step(`${device.label}: its bonus win in round ${gn} — gbr is its stake on the gate × rate × multiplier, and the BigWin banner opens with it`,
          sameCoins(coinsByGate(pse.data.gbr), { [bonus.gate]: winWant })
            && bigWins.some((w) => inRound(w) && w.gate === bonus.gate && w.amount === winWant && w.multiplier === bonus.multiplier),
          { stake, want: winWant, gbr: pse.data.gbr ?? null, bigWins: bigWins.filter(inRound) });
      } else {
        rec.step(`${device.label}: no bonus win told in round ${gn} (no gbr: no stake on the bonus gate)`, pse.data.gbr === undefined, pse.data.gbr ?? null);
      }
    }
  }
}

async function run(cfg, rec, facts) {
  const browser = await chromium.launch({ headless: true, args: cfg.launchArgs });
  try {
    const a = await arrive(browser, rec, cfg, cfg.a, 'player A');
    if (!a) return;
    const atlas = await a.page.evaluate((uuid) => window.__sb.chipsAtlas(uuid), CHIPS_ATLAS);
    rec.step(`atlas: the chips atlas lists its ${CHIPS_FRAMES} frames by name (client patch #6)`,
      atlas.loaded === true && atlas.frames === CHIPS_FRAMES && atlas.named.length === 4, atlas);
    const b = await arrive(browser, rec, cfg, cfg.b, 'player B');
    if (!b) return;
    const devices = [a, b];
    if (!(await playRound(rec, cfg, devices, facts))) return;
    await naturalBonuses(rec, cfg, devices, facts);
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
  rec.step('every frame of the Sicbo socket decodes', rec.decodeErrors.length === 0 && rec.messages.length > 0,
    { messages: rec.messages.length, errors: rec.decodeErrors.slice(0, 5) });
}

async function main() {
  const cfg = readConfig();
  if (cfg.error) {
    console.error(`misconfiguration: ${cfg.error}`);
    process.exit(2);
  }
  await fs.mkdir(cfg.artifactsDir, { recursive: true });
  console.log(`sicbo-steer-flow ${cfg.baseUrl} mutation=${cfg.mutation} players=${cfg.a.username},${cfg.b.username}`);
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
