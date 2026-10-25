#!/usr/bin/env node
// The end-to-end harness of Tiến Lên Miền Nam (docs/THIET-KE-P6.md §8: V11, V12, V13, V15, V17, V38, V39 on the real
// client; §9, P6.L and P6.7): players, each in a browser context of its own, drive the REAL web client against BASE_URL
// with the card-game socket codec CODEC, on the path a player takes — and every number they are shown is held against
// the rules, computed here from what the pages SAW on the wire (tienlen-rules.mjs: an independent reading of the rule
// sheet, held against the backend's own settlement on a corpus).
//
// Three scenarios (SCENARIO):
//   rounds  V12's first: two players at a table of two — lobby → the GAME BÀI tab → the Tiến Lên icon → the stake's tile
//           (313) → the table; SẴN SÀNG / BẮT ĐẦU; two whole rounds with the real buttons (the seat that leads plays its
//           lowest card, the other passes), one turn left to the machine, one illegal 253 through the page's own socket
//           (cmd 1 and a toast); the result; leaving through the menu.
//   four    a table of four (V38's part): four players tap "Bàn 4/4" before the tile, land at ONE table; three SẴN SÀNG
//           then BẮT ĐẦU; the names of the others hidden until the deal; one round of four seats with a turn left to the
//           machine and a page whose tab is hidden and shown after it passed (V13: its own pS 2); the 300 a fifth player
//           reads at the table list counts the four; all leave.
//   flows   V12's second, at a table of two: a tab hidden and shown on the seat's own turn (rejoin in place, then it
//           plays on), a page reloaded on the seat's turn (the machine moves for it; V39 on the page that came back);
//           a LeaveRoom sent in mid-round through the page's own socket, refused in the client's own words (V17: the page
//           stays and comes back in place); "leave" tapped in mid-round (told it will leave, nothing sent; it leaves by
//           itself once the result is over); the other leaves a table that waits.
// In every scenario: every frame against the contract (tienlen-frames.mjs); all pages told the same; the real buttons'
// own frames; the machine's move only after the bar on every page that draws it (V39); nothing dealt and no page
// reconnecting while the result is shown (V15); every 252 to the coin against the independent money module (V11).
//
// Buttons are pressed with REAL taps (the mouse, at the node's own spot, through the engine's input path): the lobby's
// tab and icon, the list's seat toggle, the tile, SẴN SÀNG, BẮT ĐẦU, a card, ĐÁNH BÀI, BỎ LƯỢT, the menu, its "leave".
// One thing is not: the sign-up form (RegisterPopup.registerAcc, as e2e/login-flow.mjs). A hidden tab is the page's own
// visibilitychange (page-probe.mjs: a Chromium Playwright drives never hides a page). What a page shows is read through
// page-probe.mjs — eyes and ears put on from outside; no file of the client is touched.
//
// What only a real host has is asked of the HOST's books, behind ONE switch — E2E_TIENLEN_HOST_BOOKS=1: the table wallets
// read once in mid-round, card_round / card_round_seat, the main balances, the rake on the house's account, and the
// page's own balance (GameConfigManager.gold) after the 310 a hold and a settlement push. The questions go to
// e2e/run.sh's hooks (tienlen-rounds, tienlen-wallets); the local stub answers the same from its own books.
//
// Environment:
//   BASE_URL              page to open (default https://varder4.online/)
//   CODEC                 msgpack (default) | json (?useWSJson=true&useCardGameWSJson=true)
//   SCENARIO              rounds (default) | four | flows
//   E2E_TIENLEN_STAKE     the tile to tap (default 1000)
//   E2E_TIENLEN_HOST_BOOKS  1 = also ask the host's books (see above); default 0
//   E2E_SIGNUP_GRANT      what a new player holds (default 10000000: Identity__SignupGrant)
//   E2E_ARTIFACTS_DIR     where the artifacts go (default: under the system's temporary directory)
//   E2E_TRUST_SPKI        staging: the keys of the staging CA, the only ones Chromium trusts
//   E2E_TIENLEN_STUB      1 = no stack: the client build (CLIENT_BUILD) served by the local stub and a stand-in host
//                         (stub/tienlen-host.mjs) in this process — the harness's own self-test (tienlen-self-test.mjs).
//                         BASE_URL must then be unset. e2e/run.sh never sets it.
//   STUB_SERVER_MUTATION  with the stub only: the host is wrong in one way (stub/tienlen-host.mjs HOST_MUTATIONS); the
//                         run must FAIL, first at the check that mutation targets — and stops there.
//   STUB_FIRST_ROUND      with the stub only: instant-win = the table's first round is won at the deal (a real host
//                         deals one now and then: the run settles it like any round, and plays one round more)
//   STUB_PUSH_AT          with the stub only: before | after (default) = the stand-in host pushes a seat's balance (310)
//                         just before, or just after, the 250 of the hold and the 252 of the settlement
//   STUB_POLL_ANSWER      with the stub only: before-deal | after-deal = every page polls its balance (cmd 310, through
//                         its own socket) just before the owner's start, and the stand-in host answers with the balance
//                         read then — before the hold — next to the deal: just before the 250 (staging, 2026-10-11: the
//                         page's own poll, asked by itself at the result's end; the host right), or after the 250 and
//                         after its own push (the page left on the balance before the hold: the hold's check fails)
// The run signs its players up (usernames in summary.json: two; five for "four"); they keep what they won or lost, and
// leave their table.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { chromium } from 'playwright';
import { installPageProbe } from './probes/page-probe.mjs';
import { formatMoneyNumber } from './taixiu-rules.mjs';
import { CMD, FrameError, decode, describe, encode, readDeal, readError, readJoin, readLeave, readMoney, readMove, readReady, readResult, readRoomFound,
  readSnapshot, readUserInfo, roomCommand, ZONE } from './tienlen-frames.mjs';
import { APPROVED_RAKE_BP, HOLD_IN_STAKES, settleRound } from './tienlen-rules.mjs';

const STUB = process.env.E2E_TIENLEN_STUB === '1';
const DEFAULT_BASE_URL = 'https://varder4.online/';
const TIEN_LEN = 1;                               // Define.ts GameID.TIENLEN
const POOL_BASE = 2_000_000_000;                  // HOP-DONG-TIEN-LEN §2.3: a pool's number; a room's real number is below it
const RESULT_MS = 5_000;                          // tfeg of every 202 (§4.1; THIET-KE-P6 §12, L6)
const TURN_BAR_MS = 20_000;                       // the bar the client draws for a turn (§8)
const BAD_PLAY = 'Bài đánh không hợp lệ!';        // §12, sentence i
const LEAVE_REFUSED = 'Bạn không thể rời phòng khi đang chơi';     // §12, sentence k: the client compares this very text (TLFS:540)
const WILL_LEAVE = 'Bạn sẽ rời phòng khi kết thúc ván.';           // the client's own words for "leave" in mid-round (COP:113-122)
const BOOT_TIMEOUT_MS = 120_000;                  // a cold load of the client, software GL
const STEP_TIMEOUT_MS = 30_000;                   // a scene to come up, a frame to be answered
const MOVE_TIMEOUT_MS = 15_000;                   // a tap to its 251
const MACHINE_TIMEOUT_MS = 40_000;                // a turn left to run out: 21 s, 23.5 s for a round's first
const TAP_SETTLE_MS = 150;                        // a button is hit-tested where it stands after its own tween
const HIDDEN_MS = 3_000;                          // how long a tab stays hidden
const RMT_TOLERANCE_MS = 1_500;                   // rmT against the bar left as the harness counts it from the turn's frame
const MAX_ROUNDS = 4;                             // the rounds asked for are played out; a hand that wins at the deal is settled, and one more is played

// What each scenario is: the seats of its table, its players (a fifth for "four", at the table list), its rounds.
const SCENARIOS = {
  rounds: { seats: 2, players: 2, played: 2,
    rounds: [{ machine: [2], illegal: 3 }, { machine: [5] }] },
  four: { seats: 4, players: 5, played: 1,
    rounds: [{ machine: [5], at: { 3: { kind: 'tab', who: 'passed' } } }] },
  flows: { seats: 2, players: 2, played: 2,
    rounds: [{ machine: [6], at: { 3: { kind: 'tab', who: 'to act' }, 6: { kind: 'reload', who: 'to act' } } },
      { at: { 2: { kind: 'leave-refused', who: 'to act' }, 4: { kind: 'leave-later', who: 'to act' } } }] },
};

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
const utcStamp = (d) => d.toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
const firstLine = (e) => String(e?.message ?? e).split('\n')[0];
const same = (x, y) => JSON.stringify(x) === JSON.stringify(y);
const LABELS = ['A', 'B', 'C', 'D', 'E'];

function readConfig() {
  const codec = process.env.CODEC || 'msgpack';
  const scenario = process.env.SCENARIO || 'rounds';
  const stake = Number(process.env.E2E_TIENLEN_STAKE || 1000);
  const grant = Number(process.env.E2E_SIGNUP_GRANT || 10_000_000);
  const books = process.env.E2E_TIENLEN_HOST_BOOKS || '0';
  const stubMutation = process.env.STUB_SERVER_MUTATION || 'none';
  const stubFirstRound = process.env.STUB_FIRST_ROUND || 'played';
  const stubPollAnswer = process.env.STUB_POLL_ANSWER || 'now';
  const stubPushAt = process.env.STUB_PUSH_AT || 'after';
  if (!['msgpack', 'json'].includes(codec)) return { error: `CODEC must be msgpack or json, not ${codec}` };
  if (!Object.hasOwn(SCENARIOS, scenario)) return { error: `SCENARIO must be one of ${Object.keys(SCENARIOS).join(', ')}, not ${scenario}` };
  if (!Number.isSafeInteger(stake) || stake < 1) return { error: `E2E_TIENLEN_STAKE must be a stake, not ${process.env.E2E_TIENLEN_STAKE}` };
  if (!Number.isSafeInteger(grant) || grant < HOLD_IN_STAKES * stake) return { error: `E2E_SIGNUP_GRANT must cover a hold of ${HOLD_IN_STAKES * stake}` };
  if (!['0', '1'].includes(books)) return { error: `E2E_TIENLEN_HOST_BOOKS must be 0 or 1, not ${books}` };
  if (STUB && process.env.BASE_URL) return { error: 'the local stub (E2E_TIENLEN_STUB=1) serves an address of its own: BASE_URL must not be set' };
  if (!STUB && stubMutation !== 'none') return { error: 'STUB_SERVER_MUTATION is for the local stub (E2E_TIENLEN_STUB=1)' };
  if (!['played', 'instant-win'].includes(stubFirstRound) || (!STUB && stubFirstRound !== 'played')) return { error: 'STUB_FIRST_ROUND is played or instant-win, and for the local stub' };
  if (!['now', 'before-deal', 'after-deal'].includes(stubPollAnswer) || (!STUB && stubPollAnswer !== 'now')) return { error: 'STUB_POLL_ANSWER is now, before-deal or after-deal, and for the local stub' };
  if (!['before', 'after'].includes(stubPushAt) || (!STUB && stubPushAt !== 'after')) return { error: 'STUB_PUSH_AT is before or after, and for the local stub' };
  let url = null;
  if (!STUB) {
    try {
      url = new URL(process.env.BASE_URL || DEFAULT_BASE_URL);
    } catch {
      return { error: `BASE_URL is not a URL: ${process.env.BASE_URL}` };
    }
    if (url.username || url.password) return { error: 'BASE_URL must not carry credentials' };
  }
  const trustSpki = process.env.E2E_TRUST_SPKI || '';
  if (trustSpki && !/^[A-Za-z0-9+/]{43}=(,[A-Za-z0-9+/]{43}=)*$/.test(trustSpki)) return { error: 'E2E_TRUST_SPKI must be base64 SHA-256 public key hashes, comma-separated' };
  // [a-z0-9] only (IdentityRules), e2e + 9 digits as e2e/run.sh's hooks check: the players of a run, never the same.
  const base = Number(`${Date.now()}`.slice(-9));
  const player = (n) => {
    const suffix = String((base + n) % 1_000_000_000).padStart(9, '0');
    return { username: `e2e${suffix}`, displayName: `e2ex${suffix}`, password: `Pw${crypto.randomBytes(5).toString('hex')}9` };
  };
  const plan = SCENARIOS[scenario];
  return { url, codec, scenario, plan, seats: plan.seats, stake, grant, books: books === '1', stubMutation, stubFirstRound, stubPollAnswer, stubPushAt, stub: STUB, mutated: stubMutation !== 'none',
    launchArgs: trustSpki ? [`--ignore-certificate-errors-spki-list=${trustSpki}`] : [],
    players: Array.from({ length: plan.players }, (_, n) => player(n)),
    artifactsDir: path.resolve(process.env.E2E_ARTIFACTS_DIR || path.join(os.tmpdir(), 'tienlen-flow', utcStamp(new Date()))) };
}

// Runs in the page before any of its scripts, after page-probe.mjs: the page's own sockets, kept — an illegal frame is
// sent through the very socket the client plays on — and where a real tap on ONE card of a fanned hand lands.
// SELF-CONTAINED: it goes to the page by its source.
function installTableHands() {
  const Real = window.WebSocket;
  const made = [];
  function Kept(url, protocols) {
    const socket = protocols === undefined ? new Real(url) : new Real(url, protocols);
    made.push(socket);
    return socket;
  }
  Kept.prototype = Real.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) Kept[name] = Real[name];
  window.WebSocket = Kept;
  const tableView = () => {
    const c = window.cc && cc.js && cc.js.getClassByName('TienLenFullScreenGameView');
    const view = c && c.instance;
    return view && view.node && view.node.isValid ? view : null;
  };
  window.__tl = {
    // The newest open socket of the card game: text for the JSON codec, bytes for MessagePack. Its path, or null.
    send(payload) {
      const socket = [...made].reverse().find((one) => one.readyState === 1 && new URL(one.url).pathname.startsWith('/ws/cardgame'));
      if (!socket) return null;
      socket.send(typeof payload === 'string' ? payload : new Uint8Array(payload).buffer);
      return new URL(socket.url).pathname;
    },
    // A point of the screen where this card of my hand is the card on TOP: the cards after it in the hand are drawn over it.
    cardPoint(code) {
      const view = tableView();
      const canvas = document.getElementById('GameCanvas');
      if (!view || !canvas || !view.my_info) return null;
      const hand = view.my_info.cards;
      const at = hand.findIndex((one) => one.getCode() === code);
      if (at < 0) return null;
      const ui = (item) => item.node.getComponent('cc.UITransform');
      const mine = ui(hand[at]);
      const over = hand.slice(at + 1).map(ui);
      const r = canvas.getBoundingClientRect();
      const dpr = window.devicePixelRatio || 1;
      let hits = 0;
      let sx = 0;
      let sy = 0;
      for (let y = r.top + 2; y < r.bottom; y += 4) {
        for (let x = r.left + 2; x < r.right; x += 4) {
          const point = new cc.Vec2((x - r.left) * dpr, (r.bottom - y) * dpr);
          if (mine.hitTest(point) && !over.some((other) => other.hitTest(point))) {
            hits += 1;
            sx += x;
            sy += y;
          }
        }
      }
      return hits === 0 ? null : { x: sx / hits, y: sy / hits };
    },
    // The lobby's tab of card games, and the icon of a game in the list: the nodes a player taps.
    lobbyPoint(what, gameId) {
      const lobby = window.__p6.lobby();
      if (!lobby || !lobby.node) return null;
      if (what === 'tab') {
        const node = ['root', 'filter_game_list_bg', 'content', 'toggles', 'gamebai'].reduce((from, name) => (from ? from.getChildByName(name) : null), lobby.node);
        return node ? window.__p6.screenPoint(node) : null;
      }
      const icon = window.__p6.components('FullScreenGameItemView').find((one) => Number(one.gameID) === gameId);
      return icon && icon.button ? window.__p6.screenPoint(icon.button.node) : null;
    },
    gold() {
      const c = window.__p6.cls('GameConfigManager');
      return c ? { gold: c.gold, uid: String(c.uid) } : null;
    },
    // What the page heard of a turn: when each seat's bar was started (and for how long), when the table view took
    // each play / pass / result. Page time.
    heardOfTurns(since) {
      return window.__p6.calls.filter((c) => c.at >= since && (c.fn === 'GameBaiPlayerView.startCountDown'
        || (c.fn === 'TienLenFullScreenGameView.handleMessage' && (c.cmd === 251 || c.cmd === 252))))
        .map((c) => ({ fn: c.fn.split('.')[1], at: c.at, uid: c.uid ?? null, seconds: c.seconds ?? null, cmd: c.cmd ?? null }));
    },
  };
}

class FirstFailure extends Error {}

class Recorder {
  constructor(cfg) {
    this.cfg = cfg;
    this.startedAt = Date.now();
    this.frames = [];
    this.sockets = 0;
    this.opened = [];                               // {device, at, path}: every card-game socket a page opened
    this.steps = [];
    this.console = [];
    this.pageErrors = [];
    this.foreign = [];
    this.httpErrors = [];
    this.devices = [];
    this.rounds = [];
    this.margins = [];                              // V39: every bar held against a machine's move
    this.stopped = false;
  }

  now() { return Date.now() - this.startedAt; }

  step(name, ok, detail) {
    const passed = ok === true;
    this.steps.push({ name, ok: passed, atMs: this.now(), detail: detail ?? null });
    console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${detail !== undefined && detail !== null ? ` — ${typeof detail === 'string' ? detail : JSON.stringify(detail)}` : ''}`);
    // A mutated run stops at its first failed check: nothing after it is evidence.
    if (!passed && this.cfg.mutated && !this.stopped) {
      this.stopped = true;
      throw new FirstFailure(name);
    }
    return passed;
  }

  // A step that must hold, or the run cannot go on.
  must(name, ok, detail) {
    if (!this.step(name, ok, detail)) throw new FirstFailure(name);
  }

  // The frames of one device's card-game sockets, from index `from` on.
  of(device, direction, from = 0) { return this.frames.filter((f) => f.n >= from && f.device === device.label && f.direction === direction); }

  // The first frame from `from` on that the predicate takes, waited for; null when none came in time.
  async heard(device, predicate, from, timeoutMs = STEP_TIMEOUT_MS, direction = 'received') {
    const until = Date.now() + timeoutMs;
    for (;;) {
      const found = this.frames.find((f) => f.n >= from && f.device === device.label && f.direction === direction && predicate(f));
      if (found) return found;
      if (Date.now() >= until) return null;
      await sleep(25);
    }
  }

  sent(device, predicate, from, timeoutMs = STEP_TIMEOUT_MS) { return this.heard(device, predicate, from, timeoutMs, 'sent'); }
}

// What a reader makes of a frame, or the words of its refusal: {value} | {refused}.
function reading(read, input) {
  try {
    return { value: read(input) };
  } catch (error) {
    if (error instanceof FrameError) return { refused: error.message };
    throw error;
  }
}

async function attach(context, rec, device) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.origin.replace(/^ws/, 'http') !== rec.cfg.origin) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
  });
  context.on('response', (response) => {
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: new URL(response.url()).pathname, status: response.status() });
  });
  context.on('console', (m) => rec.console.push({ atMs: rec.now(), device: device.label, type: m.type(), text: m.text().replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…').slice(0, 400) }));
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), device: device.label, text: `${e.error().name}: ${e.error().message}`.slice(0, 400) }));
  // The client's own switch past its console policy, as e2e/login-flow.mjs sets it.
  await context.addInitScript(() => {
    try {
      localStorage.setItem('debug', '1');
    } catch {
      // Storage blocked: the console stays quiet.
    }
  });
  await context.addInitScript(installPageProbe);
  await context.addInitScript(installTableHands);
  context.on('page', (page) => {
    page.on('dialog', (d) => d.dismiss().catch(() => {}));
    page.on('websocket', (ws) => {
      const socketPath = new URL(ws.url()).pathname;
      if (!socketPath.startsWith('/ws/cardgame')) return;
      rec.sockets += 1;
      const socket = rec.sockets;
      rec.opened.push({ device: device.label, at: Date.now(), path: socketPath, socket });
      const note = (direction) => (wire) => {
        const frame = decode(wire.payload);
        rec.frames.push({ n: rec.frames.length, atMs: rec.now(), at: Date.now(), device: device.label, socket, path: socketPath, direction, binary: typeof wire.payload !== 'string', frame, ...describe(frame, direction) });
      };
      ws.on('framesent', note('sent'));
      ws.on('framereceived', note('received'));
    });
  });
}

// ---- the page: eyes and hands -------------------------------------------------------------------------------------------------------
async function waitFor(page, predicate, arg, timeoutMs = STEP_TIMEOUT_MS) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 50 });
    return true;
  } catch {
    return false;
  }
}
const tableOf = (page) => page.evaluate(() => window.__p6.table());
// Waits until the table view holds this — a predicate over window.__p6.table(), by its source.
function waitTable(page, predicate, arg, timeoutMs = STEP_TIMEOUT_MS) {
  return waitFor(page, ({ source, value }) => {
    const t = window.__p6.table();
    // eslint-disable-next-line no-new-func
    return t !== null && Boolean(new Function('t', 'arg', `return (${source})(t, arg);`)(t, value));
  }, { source: predicate.toString(), value: arg ?? null }, timeoutMs);
}
// The table list on the screen, answered, nothing over it.
function atList(page, timeoutMs = STEP_TIMEOUT_MS) {
  return waitFor(page, () => {
    const look = window.__p6.look();
    const list = window.__p6.component('TableListView');
    return look.scene === 'scene_tableView' && Boolean(list && list.root && list.root.active);
  }, null, timeoutMs);
}
// A REAL tap: the mouse at the node's own spot. False when the node takes no tap where it stands.
async function tapAt(page, point) {
  if (!point) return false;
  await page.mouse.click(point.x, point.y);
  return true;
}
async function tap(page, what, arg) {
  await sleep(TAP_SETTLE_MS);
  return tapAt(page, await page.evaluate(([w, a]) => window.__p6.point(w, a), [what, arg ?? null]));
}
async function tapCard(page, code) {
  await sleep(TAP_SETTLE_MS);
  return tapAt(page, await page.evaluate((c) => window.__tl.cardPoint(c), code));
}
async function shot(rec, device, name) {
  const file = path.join(rec.cfg.artifactsDir, `${device.label}-${name}.png`);
  await device.page.screenshot({ path: file }).catch(() => {});
}

// What only the host can say: its books. The stub's own (in this process), or e2e/run.sh's hooks —
// <artifacts>/hooks/<id>.request (JSON) answered with <id>.done (JSON {ok, …}), both written whole.
async function hostHook(cfg, request, timeoutMs = 30_000) {
  if (cfg.stub) return cfg.stubHost.hook(request);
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

// The balance the HOST pushed to a page's table socket since the move that made it change — the owner's START for the
// hold, the round's last move for the settlement (`since`, an index of the frame log) — told apart from the answers to
// the page's own balance polls. The push may reach the page on either side of the 250 / 252: the table tells the round
// and the gateway pushes the balance, two frames on two paths with no order between them (staging, 2026-10-11: before
// the 250 by 30 ms in one run, after it by 1 ms in another). And a page asks for its balance by itself (cmd 310, on its
// own timers): a poll asked before the change may be answered after it with the balance read before it (staging: B's
// poll at 101825 answered at 101857, beside the 250). Answers to one socket's polls come in the order asked; so, counted
// on the page's table socket: the polls still unanswered at `since` (k), the polls asked after it (m), the 310s
// received after it (n). The host pushed when n > k + m. Every 310 since then carries the balance it must now be
// (`now`) — but at most k + m of them, each the balance before (`before`): answers read before the change.
async function pushedSince(rec, device, since, now, before, timeoutMs = 10_000) {
  const socket = device.tableSocket;
  const count = () => {
    let k = 0;
    for (const f of rec.frames) {
      if (f.n >= since) break;
      if (f.socket !== socket) continue;
      if (f.direction === 'sent' && f.type === 6 && f.cmd === CMD.MONEY) k += 1;
      else if (f.direction === 'received' && f.cmd === CMD.MONEY && k > 0) k -= 1;
    }
    const later = rec.frames.filter((f) => f.n >= since && f.socket === socket);
    const m = later.filter((f) => f.direction === 'sent' && f.type === 6 && f.cmd === CMD.MONEY).length;
    const values = later.filter((f) => f.direction === 'received' && f.cmd === CMD.MONEY).map((f) => reading(readMoney, f.body).value?.gold ?? null);
    return { k, m, values };
  };
  const until = Date.now() + timeoutMs;
  let seen = count();
  while (seen.values.length <= seen.k + seen.m && Date.now() < until) {
    await sleep(50);
    seen = count();
  }
  const other = seen.values.filter((v) => v !== now);
  return { ok: seen.values.length > seen.k + seen.m && seen.values.includes(now) && other.length <= seen.k + seen.m && other.every((v) => v === before),
    page: device.label, socket, pollsBefore: seen.k, pollsAfter: seen.m, told: seen.values, wanted: now };
}

// ---- the way to a seat --------------------------------------------------------------------------------------------------------------
// One player in a browser context of its own: boots, signs up through RegisterPopup (the client logs in at once).
async function arrive(browser, rec, cfg, player, label) {
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
  const device = { label, player, context, page: null, uid: null, rid: null, sit: null, money: null, gold: null, tableSocket: null, present: true, leaving: false };
  rec.devices.push(device);
  await attach(context, rec, device);
  const page = await context.newPage();
  device.page = page;
  const who = `player ${label}`;
  await page.goto(cfg.pageUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
  const up = await waitFor(page, () => {
    const popups = window.__p6 && window.__p6.cls('PopupController');
    return Boolean(window.__p6 && window.__p6.lobby() && popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_TIMEOUT_MS);
  rec.must(`${who}: the lobby is up`, up);
  await page.evaluate(() => {
    const lobby = window.__p6.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  rec.must(`${who}: the sign-up form opened`, await waitFor(page, () => Boolean(window.__p6.component('RegisterPopup'))));
  const from = rec.frames.length;
  await page.evaluate((p) => {
    const r = window.__p6.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  const loggedIn = await waitFor(page, () => {
    const lobby = window.__p6.lobby();
    return Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active);
  });
  rec.must(`${who}: signed up, the lobby logged in`, loggedIn, { username: player.username });
  // The lobby's own cmd 100: who the server says this is, what it holds, and no room to go back to.
  const told = await rec.heard(device, (f) => f.cmd === CMD.USER_INFO, from);
  const info = told ? reading(readUserInfo, told.body) : { refused: 'no cmd 100 on the card-game socket' };
  device.uid = info.value?.uid ?? null;
  device.gold = info.value?.gold ?? null;
  rec.must(`${who}: cmd 100 names the player, its sign-up grant, and no room to go back to`,
    info.value !== undefined && info.value.name === player.displayName && info.value.gold === cfg.grant && info.value.lastRoom === null, info.value ?? info.refused);
  return device;
}

// Lobby → the GAME BÀI tab → the game's icon → the table list, and the list's tab for the table's size.
async function toList(rec, cfg, device) {
  const { page } = device;
  const who = `player ${device.label}`;
  let from = rec.frames.length;
  // The lobby's tabs are tappable once its own entrance is over.
  await waitFor(page, () => window.__tl.lobbyPoint('tab') !== null, null, 15_000);
  await sleep(500);
  const tab = await tapAt(page, await page.evaluate(() => window.__tl.lobbyPoint('tab')));
  const iconUp = tab && await waitFor(page, (gid) => window.__tl.lobbyPoint('icon', gid) !== null, TIEN_LEN, 10_000);
  await sleep(600);                                                     // the list settles after the tab's filter
  const icon = iconUp && await tapAt(page, await page.evaluate((gid) => window.__tl.lobbyPoint('icon', gid), TIEN_LEN));
  const listed = icon && await waitFor(page, () => {
    const list = window.__p6.component('TableListView');
    return Boolean(list && list.root && list.root.active && window.__p6.components('TableItemView').length > 0);
  }, null, BOOT_TIMEOUT_MS);
  const asked = listed ? await rec.sent(device, (f) => f.type === 6 && f.cmd === CMD.TABLE_LIST && f.body.gid === TIEN_LEN, from) : null;
  rec.must(`${who}: lobby → GAME BÀI → the Tiến Lên icon: the table list is up, asked for with cmd 300`, Boolean(listed && asked), { tab, icon: Boolean(icon), listed: Boolean(listed) });
  // The list fades in and its tiles pulse (TableItemView.show): tapped once they stand still. "Bàn Solo" is the list's
  // own default; "Bàn 4/4" is tapped for a table of four, and the list is asked again.
  await sleep(700);
  const four = await page.evaluate(() => window.__p6.component('TableListView').tog_4_mode.isChecked);
  if (four !== (cfg.seats === 4)) {
    from = rec.frames.length;
    const toggled = await tap(page, cfg.seats === 4 ? 'four-seats' : 'solo');
    const again = toggled ? await rec.sent(device, (f) => f.type === 6 && f.cmd === CMD.TABLE_LIST, from, 10_000) : null;
    const on = again !== null && await waitFor(page, (wanted) => window.__p6.component('TableListView').tog_4_mode.isChecked === wanted, cfg.seats === 4, 5_000);
    rec.must(`${who}: the list's "${cfg.seats === 4 ? 'Bàn 4/4' : 'Bàn Solo'}" tab tapped: on, and the list asked again (cmd 300)`, on);
    await sleep(900);
  }
}

// The table list → the stake's tile → the seat. `listed`: the page is at the table list already.
async function toTable(rec, cfg, device, seated, { listed = false } = {}) {
  const { page } = device;
  const who = `player ${device.label}`;
  if (!listed) await toList(rec, cfg, device);
  const from = rec.frames.length;
  const tapped = await tap(page, 'tile', cfg.stake);
  const sent = tapped ? await rec.sent(device, (f) => f.type === 6 && f.cmd === CMD.FIND_ROOM, from) : null;
  const answered = sent ? await rec.heard(device, (f) => f.cmd === CMD.FIND_ROOM, from) : null;
  const found = answered ? reading(readRoomFound, answered.body) : { refused: 'no answer to cmd 313' };
  rec.must(`${who}: the stake's tile tapped: cmd 313 for (Tiến Lên, ${cfg.stake}, ${cfg.seats} seats) answered with a room of ${cfg.seats} seats on a table server`,
    sent !== null && sent.body.gid === TIEN_LEN && sent.body.b === cfg.stake && sent.body.Mu === cfg.seats
      && found.value !== undefined && found.value.room !== null && found.value.room.gid === TIEN_LEN && found.value.room.sid >= 1 && found.value.room.seats === cfg.seats,
    { sent: sent?.body ?? null, answer: found.value ?? found.refused });

  // The client switches to the table server and joins: [3,true,0,<the room's REAL number>,""], then ONE 202.
  const joined = await rec.heard(device, (f) => f.type === 3 && /^\/ws\/cardgame-s\d/.test(f.path), from);
  const join = joined ? reading(readJoin, joined.frame) : { refused: 'no answer to JoinRoom on a table server' };
  const first = joined ? await rec.heard(device, (f) => f.cmd === CMD.SNAPSHOT && f.socket === joined.socket, joined.n) : null;
  const snapshot = first ? reading(readSnapshot, first.body) : { refused: 'no 202 after the JoinRoom answer' };
  const shown = first !== null && await waitTable(page, (t) => t.shown && t.me !== null && !t.me.empty);
  await waitFor(page, () => {
    const f = window.__p6.look().fade;
    return !f || !f.on;
  });
  await sleep(800);
  const snapshots = joined ? rec.of(device, 'received', joined.n).filter((f) => f.cmd === CMD.SNAPSHOT && f.socket === joined.socket).length : 0;
  const s = snapshot.value;
  const me = s?.players.find((p) => p.uid === device.uid) ?? null;
  const expected = [...seated, device];
  rec.must(`${who}: seated — JoinRoom accepted with the room's real number, then one 202: a waiting table of ${cfg.stake}, everybody on it`,
    join.value !== undefined && join.value.ok && join.value.rid > 0 && join.value.rid < POOL_BASE && join.value.text === '' && seated.every((d) => d.rid === join.value.rid)
      && s !== undefined && snapshots === 1 && !s.playing && !s.resume && s.stake === cfg.stake && s.seats === cfg.seats && s.resultMs === RESULT_MS && s.turnMsLeft === 0
      && me !== null && same(s.players.map((p) => p.uid).sort(), expected.map((d) => d.uid).sort())
      && s.players.every((p) => p.owner === (p.uid === expected[0].uid)) && s.players.every((p) => p.money === expected.find((d) => d.uid === p.uid).gold),
    { join: join.value ?? join.refused, rooms: seated.map((d) => d.rid), snapshots, snapshot: s ?? snapshot.refused });
  device.rid = join.value.rid;
  device.sit = me.sit;
  device.money = me.money;
  device.tableSocket = joined.socket;
  const t = await tableOf(page);
  rec.step(`${who}: the table is on the screen — its stake, its own seat by name with ${formatMoneyNumber(me.money)}, waiting`,
    shown && t.state === 'WAITING' && t.seats === cfg.seats && t.me.uid === device.uid && t.me.name.length > 0 && t.me.money === formatMoneyNumber(me.money)
      && t.me.owner === (seated.length === 0) && t.label.includes(formatMoneyNumber(cfg.stake)),
    { label: t.label, me: t.me });
  for (const other of seated) {
    // The seat already there hears the newcomer (200 t:1) and shows it; the newcomer shows the seat already there.
    const told = await rec.heard(other, (f) => f.cmd === CMD.SEAT && f.body.t === 1 && f.body.p?.uid === device.uid, from);
    const there = await waitTable(other.page, (tt, uid) => tt.others.some((o) => o.shown && !o.empty && o.uid === uid), device.uid, 10_000);
    const here = await waitTable(page, (tt, uid) => tt.others.some((o) => o.shown && !o.empty && o.uid === uid), other.uid, 10_000);
    rec.step(`player ${other.label}: hears player ${device.label} sit down (200) and shows the seat; player ${device.label} shows player ${other.label}'s`,
      told !== null && there && here, { told: told?.body ?? null });
  }
  if (cfg.seats === 4) {
    // A table of four is anonymous until the deal (TLFS:699-700; BGPV setUserInfo): the others' names hidden.
    const hidden = await waitTable(page, (tt) => tt.others.filter((o) => !o.empty).every((o) => o.anonymous), null, 3_000);
    rec.step(`${who}: at a table of four the other seats show no name until the deal`, hidden, (await tableOf(page)).others);
  }
}

// ---- a round ------------------------------------------------------------------------------------------------------------------------
// The state of a round as the pages are told it: who holds what, who passed in the trick on the table, what lies there
// and whose it is, whose turn it is and since when. Rules of the turn order (Games.TienLen.Round, the rule sheet's
// "CÁCH CHƠI"): ascending seat number, around; a seat that passed is out until the table is cleared; when every other
// seat has passed the table is cleared and the seat whose play lies there leads.
class RoundBook {
  constructor(order, hands, first, at) {
    Object.assign(this, { order, hands, passed: new Set(), onTable: null, owner: null, toAct: first, turnBeganAt: at });
    this.history = [];
    this.keep(at);
  }

  keep(at) { this.history.push({ at, state: this.view() }); }

  view() {
    return { hands: new Map([...this.hands].map(([uid, cards]) => [uid, [...cards]])), passed: new Set(this.passed), onTable: this.onTable, toAct: this.toAct, turnBeganAt: this.turnBeganAt };
  }

  // The state as it stood at a time (the pages' own arrival of the frames).
  at(time) { return [...this.history].reverse().find((one) => one.at <= time)?.state ?? this.history[0].state; }

  after(uid) {
    const at = this.order.indexOf(uid);
    for (let step = 1; step < this.order.length; step++) {
      const one = this.order[(at + step) % this.order.length];
      if (!this.passed.has(one) && this.hands.get(one).length > 0) return one;
    }
    return uid;
  }

  // The move the seat to act makes here: its lowest card when it leads, a pass when something lies on the table.
  wanted() {
    if (this.onTable === null) return { uid: this.toAct, pass: false, cards: [this.hands.get(this.toAct)[0]], chop: null };
    return { uid: this.toAct, pass: true };
  }

  // A move taken: what the table is told next.
  apply(move, at) {
    if (move.pass) {
      this.passed.add(move.uid);
      if (this.order.every((one) => one === this.owner || this.passed.has(one) || this.hands.get(one).length === 0)) {
        this.passed.clear();
        this.onTable = null;
        this.toAct = this.owner;
      } else this.toAct = this.after(move.uid);
    } else {
      this.hands.set(move.uid, this.hands.get(move.uid).filter((code) => !move.cards.includes(code)));
      this.onTable = move.cards;
      this.owner = move.uid;
      this.toAct = this.after(move.uid);
    }
    this.turnBeganAt = at;
    this.keep(at);
  }
}

async function playRound(rec, cfg, devices, n, plan) {
  const [owner, ...guests] = devices;
  const byUid = (uid) => devices.find((d) => d.uid === uid);
  const round = `round ${n}`;
  const before = new Map(devices.map((d) => [d.uid, d.money]));
  const goldBefore = new Map(devices.map((d) => [d.uid, d.gold]));

  // Every guest says it is ready with the real button; the owner then has BẮT ĐẦU, and taps it.
  for (const guest of guests) {
    const mark = rec.frames.length;
    const readyUp = await waitTable(guest.page, (t) => t.state === 'WAITING' && t.buttons.ready, null, RESULT_MS + STEP_TIMEOUT_MS);
    const readyTapped = readyUp && await tap(guest.page, 'ready');
    const readySent = readyTapped ? await rec.sent(guest, (f) => f.type === 5 && f.cmd === CMD.READY, mark) : null;
    rec.must(`${round}: player ${guest.label} taps SẴN SÀNG: cmd 5 sent with the room's real number`,
      readySent !== null && readySent.frame[1] === ZONE && readySent.frame[2] === guest.rid, { readyUp, readyTapped, sent: readySent?.frame ?? null });
    const echo = await rec.heard(guest, (f) => f.cmd === CMD.READY && f.body.uid === guest.uid, mark, 10_000);
    const marked = echo !== null && await waitTable(guest.page, (t) => t.me.ready && !t.buttons.ready, null, 5_000);
    rec.must(`${round}: player ${guest.label}'s own page hears the echo of its cmd 5 and shows its ready mark`,
      echo !== null && reading(readReady, echo.body).value === guest.uid && marked, { echo: echo?.body ?? null, marked });
  }
  const startUp = await waitTable(owner.page, (t, uids) => t.buttons.start && uids.every((uid) => t.others.some((o) => o.uid === uid && o.ready)), guests.map((g) => g.uid), 10_000);
  rec.must(`${round}: player ${owner.label} is told every guest's cmd 5, shows each one's mark and has BẮT ĐẦU`, startUp, (await tableOf(owner.page)).others);
  if (cfg.stubPollAnswer !== 'now') {
    // The stub's own case of what staging saw: each page's balance poll asked just before the start.
    for (const d of devices) await d.page.evaluate((payload) => window.__tl.send(payload), encode([6, ZONE, 'channelPlugin', { cmd: CMD.MONEY }], cfg.codec));
    await sleep(150);
  }
  let from = rec.frames.length;
  const startTapped = await tap(owner.page, 'start');
  const startSent = startTapped ? await rec.sent(owner, (f) => f.type === 5 && f.cmd === CMD.READY, from) : null;
  rec.must(`${round}: player ${owner.label} taps BẮT ĐẦU: cmd 5 sent with the room's real number`,
    startSent !== null && startSent.frame[2] === owner.rid, { startTapped, sent: startSent?.frame ?? null });

  // The deal: a 250 to each page with its own thirteen cards — or, for a hand that wins at the deal, one 252 and no 250.
  const opened = await Promise.all(devices.map((d) => rec.heard(d, (f) => f.cmd === CMD.DEAL || f.cmd === CMD.RESULT, from)));
  rec.must(`${round}: every page is told the round began`, opened.every((f) => f !== null));
  if (opened.every((f) => f.cmd === CMD.RESULT)) return wonAtTheDeal(rec, cfg, devices, n, opened, before);
  const deals = opened.map((f) => (f.cmd === CMD.DEAL ? reading(readDeal, f.body) : { refused: 'a 252 where another page was dealt a hand' }));
  const read = deals.map((d) => d.value);
  const all = read.every((d) => d !== undefined) ? read.flatMap((d) => d.cards) : [];
  const dealtRight = read.every((d) => d !== undefined) && read.every((d) => same(d.dealt, read[0].dealt) && d.first === read[0].first)
    && same([...read[0].dealt].sort(), devices.map((d) => d.uid).sort()) && new Set(all).size === all.length && all.length === 13 * devices.length;
  rec.must(`${round}: dealt — each page its own thirteen cards, the same seat to play first, the same seats dealt in`, dealtRight,
    deals.map((d) => d.refused ?? { first: d.value.first, dealt: d.value.dealt, cards: d.value.cards.length }));
  const hands = new Map(devices.map((d, i) => [d.uid, [...read[i].cards]]));
  const fanned = await Promise.all(devices.map((d) => waitTable(d.page, (t) => t.state === 'PLAYING' && t.hand.length === 13, null, 10_000)));
  const tables = await Promise.all(devices.map((d) => tableOf(d.page)));
  rec.step(`${round}: each page plays (PLAYING) and shows its thirteen cards in the order they were sent`,
    fanned.every(Boolean) && devices.every((d, i) => same(tables[i].hand, hands.get(d.uid))), tables.map((t) => ({ state: t.state, hand: t.hand })));
  if (cfg.seats === 4) {
    rec.step(`${round}: at the deal every page shows the other seats by name`,
      tables.every((t) => t.others.filter((o) => !o.empty).length === devices.length - 1 && t.others.filter((o) => !o.empty).every((o) => !o.anonymous && o.name.length > 0)),
      tables.map((t) => t.others.map((o) => ({ uid: o.uid, anonymous: o.anonymous, name: o.name }))));
  }

  const hold = HOLD_IN_STAKES * cfg.stake;
  if (cfg.books) {
    // The hold, seen three ways while the round runs: the page's own balance after the 310 on the table's socket, the
    // wallets in the books (read ONCE, in mid-round), and the round's row.
    const pushed = await Promise.all(devices.map((d) => pushedSince(rec, d, startSent.n, goldBefore.get(d.uid) - hold, goldBefore.get(d.uid))));
    const golds = await Promise.all(devices.map((d) => waitFor(d.page, (want) => window.__tl.gold()?.gold === want, goldBefore.get(d.uid) - hold, 5_000)));
    rec.step(`${round}: the hold — a 310 pushed on the table's socket since the start, and each page's own balance down by ${hold} (100 × the stake)`,
      pushed.every((p) => p.ok) && golds.every(Boolean), pushed);
    const wallets = await hostHook(cfg, { op: 'tienlen-wallets', usernames: devices.map((d) => d.player.username) });
    const rounds = await hostHook(cfg, { op: 'tienlen-rounds', usernames: devices.map((d) => d.player.username) });
    const row = rounds.ok ? rounds.rounds[rounds.rounds.length - 1] : null;
    rec.step(`${round}: the books in mid-round — each table wallet holds ${hold}, each main balance is down by it, the round is playing under the approved rake`,
      wallets.ok === true && devices.every((d) => wallets.wallets[d.player.username]?.stack === hold && wallets.wallets[d.player.username]?.main === goldBefore.get(d.uid) - hold)
        && row !== null && row !== undefined && row.status === 1 && row.stake === cfg.stake && row.hold === hold && row.dealt === cfg.seats && row.rakeBp === APPROVED_RAKE_BP,
      { wallets, round: row });
  }

  // The moves: the seat that leads plays its lowest card, every other one passes. What the plan says happens at a turn
  // happens before the move is made; at a machine turn nobody taps.
  const order = [...devices].sort((x, y) => x.sit - y.sit).map((d) => d.uid);
  const book = new RoundBook(order, hands, read[0].first, Math.max(...opened.map((f) => f.at)));
  const moves = [];
  const problems = { move: null, buttons: null, sent: null };
  let turn = 0;
  let result = null;
  let buttonsSent = 0;
  let firstTurn = true;
  let lastMoveFrom = rec.frames.length;
  while (result === null) {
    turn += 1;
    const device = byUid(book.toAct);
    const others = devices.filter((d) => d !== device);
    const wanted = book.wanted();
    const turnBeganAt = book.turnBeganAt;
    const event = plan.at?.[turn] ?? null;
    const byMachine = (plan.machine ?? []).includes(turn);
    if (turn === plan.illegal) await illegalPlay(rec, cfg, device, others, others[0] && book.hands.get(others[0].uid)[0], round);
    from = rec.frames.length;
    lastMoveFrom = from;
    let away = null;
    if (event !== null) away = await disrupt(rec, cfg, devices, book, event, round, { device, from });
    if (!byMachine) {
      const leading = !wanted.pass;
      const up = await waitTable(device.page, (t, lead) => (lead ? t.buttons.play : t.buttons.pass), leading, MOVE_TIMEOUT_MS);
      const mark = rec.frames.length;
      const tapped = up && (leading ? await tapCard(device.page, wanted.cards[0]) && await tap(device.page, 'play') : await tap(device.page, 'pass'));
      if (!tapped && problems.buttons === null) problems.buttons = { turn, seat: book.toAct, leading, up, table: await tableOf(device.page) };
      const sent = tapped ? await rec.sent(device, (f) => f.type === 5 && (f.cmd === CMD.PLAY || f.cmd === CMD.PASS), mark, 5_000) : null;
      const command = leading ? { cmd: CMD.PLAY, cs: wanted.cards } : { cmd: CMD.PASS };
      if (sent !== null && same(sent.frame, roomCommand(device.rid, command))) buttonsSent += 1;
      else if (problems.sent === null) problems.sent = { turn, seat: book.toAct, wanted: command, sent: sent?.frame ?? null };
    }
    // The move, told to every page that is there: a 251 — or the 252 when it was the seat's last card.
    const there = devices.filter((d) => d.present);
    const heard = await Promise.all(there.map((d) => rec.heard(d, (f) => f.cmd === CMD.MOVE || f.cmd === CMD.RESULT, from, byMachine ? MACHINE_TIMEOUT_MS : MOVE_TIMEOUT_MS)));
    if (heard.some((f) => f === null)) {
      problems.move = { turn, seat: book.toAct, said: 'no 251 and no 252 reached every page' };
      break;
    }
    const movedAt = Math.min(...heard.map((f) => f.at));
    if (heard.every((f) => f.cmd === CMD.RESULT)) {
      result = heard;
      if (away !== null) await away.back(movedAt);
      break;
    }
    const told = heard.map((f) => (f.cmd === CMD.MOVE ? reading(readMove, f.body) : { refused: 'a 252 where another page was told a 251' }));
    const move = told[0].value;
    const actor = book.toAct;
    // Where the table goes after this move, by the rules: the next seat as the frame must name it.
    const after = new RoundBook(book.order, new Map([...book.hands].map(([uid, cards]) => [uid, [...cards]])), book.toAct, 0);
    Object.assign(after, { passed: new Set(book.passed), onTable: book.onTable, owner: book.owner });
    after.apply(wanted, 0);
    if (told.some((r) => r.value === undefined) || told.some((r) => !same(r.value, told[0].value)) || !same(move, { ...wanted, next: after.toAct })) {
      problems.move = { turn, seat: actor, wanted: { ...wanted, next: after.toAct }, told: told.map((r) => r.value ?? r.refused) };
      break;
    }
    moves.push(move);
    book.apply(move, movedAt);
    // A page away during the move (reloading) is back now, and must be in step: what it missed is in its 202.
    if (away !== null) await away.back(movedAt);
    if (byMachine) await machineTurn(rec, devices, round, turn, { device, wanted, movedAt, turnBeganAt, firstTurn });
    firstTurn = false;
  }
  rec.must(`${round}: every move is told to every page as the contract writes it — a play with its cards, a pass with none, the next seat named`, problems.move === null, problems.move ?? { moves: moves.length });
  rec.step(`${round}: the page of the seat to act had its button each time (ĐÁNH BÀI to lead, BỎ LƯỢT to answer)`, problems.buttons === null, problems.buttons);
  rec.step(`${round}: the real buttons sent their own frames — 253 with the one card tapped, 254 — with the room's real number`, problems.sent === null && buttonsSent > 0, problems.sent ?? { frames: buttonsSent });

  // The result: one 252, the same on every page.
  const results = result.map((f) => reading(readResult, f.body));
  rec.must(`${round}: the result is a 252 the contract writes — the seat that went out as fP, a row for every other — the same on every page`,
    results.every((r) => r.value !== undefined) && results.every((r) => same(r.value, results[0].value)) && results[0].value.instantWin === false, results.map((r) => r.value ?? r.refused));
  const settled = await money(rec, cfg, devices, round, { dealt: read[0].dealt, moves, result: results[0].value }, before);
  rec.rounds.push({ n, instantWin: false, moves: moves.length, winner: settled.winner, collected: settled.collected, rake: settled.rake, nets: Object.fromEntries(settled.nets) });
  await afterResult(rec, cfg, devices, round, results[0].value, result, goldBefore, lastMoveFrom);
  return { instantWin: false };
}

// A turn the machine plays (V39): it moves only once the seat's bar is over — on EVERY page that draws that bar, the
// seat's own page among them, and a page that came back in mid-round with a bar of rmT. Read off each page's own calls:
// when it started the seat's bar (startCountDown), for how long, and when its table view took the machine's move.
async function machineTurn(rec, devices, round, turn, { device, wanted, movedAt, turnBeganAt, firstTurn }) {
  const waited = movedAt - turnBeganAt;
  const margins = [];
  for (const d of devices.filter((one) => one.present)) {
    const ok = await waitFor(d.page, (since) => window.__tl.heardOfTurns(since).some((c) => c.fn === 'handleMessage'), turnBeganAt + 300, 5_000);
    const calls = ok ? await d.page.evaluate((since) => window.__tl.heardOfTurns(since - 60_000), turnBeganAt + 300) : [];
    const taken = calls.find((c) => c.fn === 'handleMessage' && c.at >= turnBeganAt + 300) ?? null;
    const bar = taken === null ? null : [...calls].reverse().find((c) => c.fn === 'startCountDown' && c.uid === device.uid && c.at < taken.at) ?? null;
    // A bar that ended before the turn began is another turn's.
    const drawn = bar !== null && bar.at + bar.seconds * 1000 > turnBeganAt;
    margins.push({ page: d.label, heard: taken !== null, drawn, marginMs: drawn ? Math.round(taken.at - (bar.at + bar.seconds * 1000)) : null });
  }
  rec.margins.push({ round, turn, seat: device.label, margins });
  // The seat's own page draws the bar whenever it was there to hear the move (a reloaded page may come back after it).
  const own = margins.find((m) => m.page === device.label) ?? null;
  rec.step(`${round}: a turn left to run out — the machine moves for the seat (${wanted.pass ? 'a pass' : 'its lowest card'}) only once its bar is over on every page that draws it, and every page is told as for any move`,
    waited >= TURN_BAR_MS + (firstTurn ? 2_000 : 0) && waited <= MACHINE_TIMEOUT_MS && margins.every((m) => !m.drawn || m.marginMs > 0) && (own === null || own.drawn || !own.heard),
    { turn, seat: device.label, waitedMs: waited, margins });
}

// What the plan makes happen at a turn, to the seat to act or to the seat that passed before it. Returns null when it is
// over by the time this returns, or {back(movedAt)} for a page still away while the move is made.
async function disrupt(rec, cfg, devices, book, event, round, { device }) {
  const target = event.who === 'to act' ? device : devices.find((d) => d.uid === [...book.order].reverse().find((uid) => book.passed.has(uid)));
  if (!target) throw new Error(`the plan names a seat (${event.who}) the round does not have at this turn`);
  const who = `player ${target.label}`;
  const mark = rec.frames.length;
  if (event.kind === 'tab') {
    // Hidden, then shown: the client closes its socket and opens a new one (TLFS:271, 520-522), then is back in place.
    const shownAt = Date.now();
    await target.page.evaluate(() => window.__p6.hideTab());
    await sleep(HIDDEN_MS);
    await target.page.evaluate(() => window.__p6.showTab());
    await backInPlace(rec, cfg, book, target, round, 'back in place after a hidden tab', mark, { since: shownAt });
    return null;
  }
  if (event.kind === 'leave-refused') {
    // A LeaveRoom in mid-round through the page's own socket: refused in the client's own words — and the client, on
    // reading exactly those words, closes its socket and comes back (TLFS:540). Another text and it would leave its table.
    const sentPath = await target.page.evaluate((payload) => window.__tl.send(payload), encode([4, ZONE, target.rid], cfg.codec));
    const answered = sentPath === null ? null : await rec.heard(target, (f) => f.type === 4, mark, 10_000);
    const answer = answered ? reading(readLeave, answered.frame) : { refused: 'no answer to the LeaveRoom' };
    rec.step(`${round}: a LeaveRoom sent in mid-round through the page's own socket is refused — [4,false,…] in the client's own words, byte for byte`,
      answer.value !== undefined && answer.value.ok === false && answer.value.text === LEAVE_REFUSED, { player: who, socket: sentPath, answer: answer.value ?? answer.refused });
    await backInPlace(rec, cfg, book, target, round, 'back in place after a refused leave', mark, { since: Date.now() });
    return null;
  }
  if (event.kind === 'leave-later') {
    // "Leave" tapped in mid-round: the client says it will leave once the round is over, and sends nothing (COP:110-122).
    const menu = await tap(target.page, 'menu');
    const open = menu && await waitFor(target.page, () => window.__p6.point('leave') !== null, null, 5_000);
    await sleep(400);
    const tapped = open && await tap(target.page, 'leave');
    const toast = tapped && await waitFor(target.page, (text) => {
      const t = window.__p6.toast();
      return Boolean(t && t.on && t.text === text);
    }, WILL_LEAVE, 5_000);
    await sleep(1_500);
    if (await target.page.evaluate(() => window.__p6.point('menu-close') !== null)) await tap(target.page, 'menu-close');
    await sleep(400);
    const sentAny = rec.of(target, 'sent', mark).filter((f) => f.type === 4);
    const t = await tableOf(target.page);
    rec.step(`${round}: "leave" tapped in mid-round — told "${WILL_LEAVE}", nothing is sent, and the seat plays on`,
      toast && sentAny.length === 0 && t.state === 'PLAYING' && t.leaveAfterRound, { player: who, tapped, toast, sent: sentAny.map((f) => f.frame), table: { state: t.state, leaveAfterRound: t.leaveAfterRound } });
    target.leaving = true;
    return null;
  }
  if (event.kind === 'reload') {
    // Reloaded on its own turn: the page boots again, logs in by its stored token, is sent back to its room (lr), and
    // the machine moves for the seat meanwhile — or after it is back, on a bar of rmT (V39).
    target.present = false;
    const reloadedAt = Date.now();
    const loading = target.page.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS }).catch((error) => error);
    return {
      async back(movedAt) {
        await loading;
        await backInPlace(rec, cfg, book, target, round, 'back in place after a reload', mark, { since: reloadedAt, movedAt, reloaded: true });
        target.present = true;
      },
    };
  }
  throw new Error(`no such event: ${event.kind}`);
}

// A page back at its table in mid-round (V13 on the real client): a [1,true] then a cmd 100 naming its room (lr) after
// EVERY login, ONE 202 with re:1 telling the round as it stands for that seat — its own hand, a status and a count for
// every seat, the play on the table, the bar left — and the hand on the screen. A page that came back before a move
// it waited for hears that move too.
async function backInPlace(rec, cfg, book, device, round, what, mark, { since, movedAt = null, reloaded = false }) {
  const resumed = await rec.heard(device, (f) => f.cmd === CMD.SNAPSHOT && f.socket !== device.tableSocket, mark, BOOT_TIMEOUT_MS);
  const received = resumed ? rec.of(device, 'received', mark).filter((f) => f.n < resumed.n) : [];
  const logins = received.filter((f) => f.type === 1 && f.frame[1] === true);
  const infos = received.filter((f) => f.cmd === CMD.USER_INFO).map((f) => reading(readUserInfo, f.body).value ?? null);
  const lrOk = logins.length >= 1 && infos.length === logins.length
    && infos.every((info) => info !== null && info.lastRoom !== null && info.lastRoom.rid === device.rid && info.lastRoom.gid === TIEN_LEN && info.lastRoom.sid >= 1);
  const snapshot = resumed ? reading(readSnapshot, resumed.body) : { refused: 'no 202 on a new socket' };
  const s = snapshot.value;
  // The round as it stood when the 202 arrived; a move made while the page was away is in it, or comes after it.
  const state = resumed ? book.at(resumed.at) : null;
  const left = state ? Math.max(0, Math.min(TURN_BAR_MS, TURN_BAR_MS - (resumed.at - state.turnBeganAt))) : null;
  const rows = s && state ? book.order.map((uid) => s.players.find((p) => p.uid === uid) ?? null) : [];
  const rowsOk = s !== undefined && state !== null && rows.every((row) => row !== null)
    && rows.every((row) => row.status === (row.uid === state.toAct ? 3 : state.passed.has(row.uid) ? 2 : 1) && row.cardsLeft === state.hands.get(row.uid).length)
    && rows.every((row) => (row.uid === device.uid ? same(row.cards, state.hands.get(device.uid)) : row.cards === null));
  const shown = resumed !== null && await waitTable(device.page, (t, hand) => t.shown && t.state === 'PLAYING' && JSON.stringify(t.hand) === JSON.stringify(hand), state.hands.get(device.uid), STEP_TIMEOUT_MS);
  rec.step(`${round}: ${what} — the page is at its table in mid-round again: after each [1,true] a cmd 100 naming its room, then ONE 202 re:1 as the round stands, its hand on the screen`,
    resumed !== null && lrOk && s !== undefined && s.resume && s.playing && rowsOk && same(s.onTable, state.onTable ?? []) && Math.abs(s.turnMsLeft - left) <= RMT_TOLERANCE_MS && shown,
    { player: device.label, awayMs: resumed ? resumed.at - since : null, logins: logins.length, lastRooms: infos.map((info) => info?.lastRoom ?? null), rid: device.rid,
      snapshot: s ? { onTable: s.onTable, turnMsLeft: s.turnMsLeft, rows: rows.map((row) => row && { uid: row.uid, status: row.status, cardsLeft: row.cardsLeft, cards: row.cards }) } : snapshot.refused,
      expected: state ? { toAct: state.toAct, passed: [...state.passed], onTable: state.onTable ?? [], turnMsLeft: left, hand: state.hands.get(device.uid) } : null, reloaded });
  device.tableSocket = resumed?.socket ?? device.tableSocket;
  // Back before the move it waited for: that move reaches it too, on the new socket.
  if (movedAt !== null && resumed !== null && resumed.at < movedAt) {
    const caught = await rec.heard(device, (f) => (f.cmd === CMD.MOVE || f.cmd === CMD.RESULT) && f.n > resumed.n, resumed.n, 5_000);
    rec.step(`${round}: ${what} — back before the move the table waited for, the page hears it`, caught !== null, { player: device.label });
  }
}

// One illegal 253 — a card the seat does not hold — through the page's OWN socket, in its codec: refused with cmd 1 to
// that page alone, the contract's words in its toast, and the round untouched.
async function illegalPlay(rec, cfg, device, others, notHeld, round) {
  const from = rec.frames.length;
  const sentPath = await device.page.evaluate((payload) => window.__tl.send(payload), encode(roomCommand(device.rid, { cmd: CMD.PLAY, cs: [notHeld] }), cfg.codec));
  const refusal = sentPath === null ? null : await rec.heard(device, (f) => f.cmd === CMD.ERROR, from, 5_000);
  const words = refusal ? reading(readError, refusal.body).value : null;
  const toast = refusal !== null && await waitFor(device.page, (text) => {
    const t = window.__p6.toast();
    return Boolean(t && t.on && t.text === text);
  }, BAD_PLAY, 3_000);
  await sleep(300);
  const leaked = rec.frames.filter((f) => f.n >= from && f.direction === 'received' && (f.cmd === CMD.MOVE || f.cmd === CMD.RESULT || (others.some((o) => o.label === f.device) && f.cmd === CMD.ERROR)));
  rec.step(`${round}: an illegal 253 through the page's own socket is refused — cmd 1 "${BAD_PLAY}" to that page alone, shown as a toast — and nothing else is told`,
    sentPath !== null && words === BAD_PLAY && toast && leaked.length === 0, { socket: sentPath, card: notHeld, words, toast, told: leaked.map((f) => [f.device, f.cmd]) });
}

// A hand that won at the deal: one 252 without fP on every page, settled like any round.
async function wonAtTheDeal(rec, cfg, devices, n, heard, before) {
  const round = `round ${n}`;
  const results = heard.map((f) => reading(readResult, f.body));
  rec.must(`${round}: a hand won at the deal — one 252 with thirteen cards a row and its winner named, the same on every page`,
    results.every((r) => r.value !== undefined) && results.every((r) => same(r.value, results[0].value)) && results[0].value.instantWin === true, results.map((r) => r.value ?? r.refused));
  const result = results[0].value;
  const settled = await money(rec, cfg, devices, round, { dealt: result.rows.map((row) => row.uid), moves: [], result }, before);
  rec.rounds.push({ n, instantWin: true, moves: 0, winner: settled.winner, collected: settled.collected, rake: settled.rake, nets: Object.fromEntries(settled.nets) });
  // The client deals the hand itself, THEN shows the result, for tfeg + 2 s (HOP-DONG-TIEN-LEN §6.6 B).
  await resultShown(rec, devices, round, result.rows, 10_000);
  const waiting = await Promise.all(devices.map((d) => waitTable(d.page, (t) => t.state === 'WAITING' && t.hand.length === 0, null, RESULT_MS + 15_000)));
  rec.step(`${round}: after the result of a hand won at the deal every page waits again`, waiting.every(Boolean));
  return { instantWin: true };
}

// What each page shows of a result: the signed amount at every seat, and the new money under each name.
async function resultShown(rec, devices, round, rows, withinMs) {
  const amount = (net) => `${net > 0 ? '+' : '-'}${formatMoneyNumber(Math.abs(net))}`;
  // The amounts stay up for half the result's time (BaseGameBaiPlayerView): read as soon as they are there.
  const shown = await Promise.all(devices.map((d) => waitTable(d.page, (t, count) => t.me.amount !== null && t.others.filter((o) => o.amount !== null).length >= count, rows.length - 1, withinMs)));
  const tables = await Promise.all(devices.map((d) => tableOf(d.page)));
  const seatOf = (t, uid) => (t.me.uid === uid ? t.me : t.others.find((o) => o.uid === uid));
  rec.step(`${round}: each page shows the result — "+N" at a seat whose net is above zero, "-N" at the others, the new money under each name`,
    shown.every(Boolean) && tables.every((t) => rows.every((row) => seatOf(t, row.uid)?.amount === amount(row.net) && seatOf(t, row.uid)?.money === formatMoneyNumber(row.money))),
    tables.map((t) => rows.map((row) => ({ uid: row.uid, wanted: [amount(row.net), formatMoneyNumber(row.money)], shown: [seatOf(t, row.uid)?.amount ?? null, seatOf(t, row.uid)?.money ?? null] }))));
}

// The money of a round: what the 252 says each seat got against what the rules pay, computed from the frames alone.
async function money(rec, cfg, devices, round, seen, before) {
  const settled = settleRound({ stake: cfg.stake, rakeBp: APPROVED_RAKE_BP, ...seen });
  const rows = seen.result.instantWin ? seen.result.rows : [seen.result.winner, ...seen.result.rows];
  const total = rows.reduce((sum, row) => sum + row.net, 0);
  rec.step(`${round}: the 252 pays what the rules pay — every seat's net to the coin, and their sum is minus the ${APPROVED_RAKE_BP / 100} % rake (independent money module)`,
    rows.length === seen.dealt.length && rows.every((row) => row.net === settled.nets.get(row.uid)) && total === -settled.rake && settled.findings.length === 0,
    { told: Object.fromEntries(rows.map((row) => [row.uid, row.net])), rules: Object.fromEntries(settled.nets), collected: settled.collected, rake: settled.rake, findings: settled.findings });
  rec.step(`${round}: the 252's balances are each seat's money before the round plus its net`,
    rows.every((row) => row.money === before.get(row.uid) + row.net), Object.fromEntries(rows.map((row) => [row.uid, { before: before.get(row.uid), net: row.net, told: row.money }])));
  // What every seat holds once the round is over, a hand won at the deal included: the 252's m — its main balance
  // (`gold`, what the next round's hold is taken from) and the money at its seat alike.
  for (const d of devices) {
    const row = rows.find((one) => one.uid === d.uid);
    if (row) [d.money, d.gold] = [row.money, row.money];
  }
  settled.rows = rows;
  return settled;
}

// What each page shows of a result, the time it is shown for, the books once it is settled, and then the table again —
// or, for a seat that asked to leave in mid-round, the table list.
async function afterResult(rec, cfg, devices, round, result, heard, goldBefore, lastMoveFrom) {
  const rows = [result.winner, ...result.rows];
  const resultAt = Math.min(...heard.map((f) => f.at));
  const resultIndex = Math.min(...heard.map((f) => f.n));
  await resultShown(rec, devices, round, rows, 3_000);

  // V15: while the client shows the result (tfeg) it is PLAYING, and a 250 then makes it reconnect (TLFS:739): nothing
  // is dealt in that time, and no page opens a new socket.
  await sleep(resultAt + RESULT_MS - 300 - Date.now());
  const until = resultAt + RESULT_MS - 300;
  const early = rec.frames.filter((f) => f.n > resultIndex && f.at < until && f.direction === 'received' && f.cmd === CMD.DEAL);
  const reopened = rec.opened.filter((o) => o.at > resultAt && o.at < until && devices.some((d) => d.label === o.device));
  rec.step(`${round}: nothing is dealt while the result is shown (${RESULT_MS / 1000} s), and no page opens a new socket`, early.length === 0 && reopened.length === 0,
    { deals: early.map((f) => [f.device, f.at - resultAt]), sockets: reopened.map((o) => [o.device, o.at - resultAt, o.path]) });

  if (cfg.books) {
    const names = devices.map((d) => d.player.username);
    const rounds = await hostHook(cfg, { op: 'tienlen-rounds', usernames: names });
    const wallets = await hostHook(cfg, { op: 'tienlen-wallets', usernames: names });
    const row = rounds.ok ? rounds.rounds[rounds.rounds.length - 1] : null;
    const last = rec.rounds[rec.rounds.length - 1];
    const seatRow = (d) => row?.seats?.find((seat) => seat.username === d.player.username) ?? null;
    const told = (d) => rows.find((one) => one.uid === d.uid);
    rec.step(`${round}: the books stored what the rules give — the round settled, its base (collected) and its rake, each seat's net, its rake, its balance after`,
      row !== null && row !== undefined && row.status === 2 && row.collected === last.collected && row.rake === last.rake && row.rakeBooked === last.rake
        && devices.every((d) => seatRow(d) !== null && seatRow(d).net === last.nets[d.uid] && seatRow(d).rake === (d.uid === last.winner ? last.rake : 0) && seatRow(d).balanceAfter === told(d).money),
      { round: row, rules: last });
    rec.step(`${round}: to the coin — each main balance is what it was plus the seat's net and is the 252's m, every table wallet is empty`,
      wallets.ok === true && devices.every((d) => wallets.wallets[d.player.username]?.main === goldBefore.get(d.uid) + last.nets[d.uid]
        && wallets.wallets[d.player.username]?.main === told(d).money && wallets.wallets[d.player.username]?.stack === 0),
      { wallets, nets: last.nets });
    // The settlement's own 310 on the table's socket: the page's balance is the ledger's again.
    const hold = HOLD_IN_STAKES * cfg.stake;
    const pushed = await Promise.all(devices.map((d) => pushedSince(rec, d, lastMoveFrom, told(d).money, goldBefore.get(d.uid) - hold)));
    const golds = await Promise.all(devices.map((d) => waitFor(d.page, (want) => window.__tl.gold()?.gold === want, told(d).money, 10_000)));
    const read = await Promise.all(devices.map((d) => d.page.evaluate(() => window.__tl.gold())));
    rec.step(`${round}: each page's own balance is right again after the settlement (a 310 pushed on the table's socket since the last move)`,
      pushed.every((p) => p.ok) && golds.every(Boolean), { pushed, read });
    for (const d of devices) d.gold = told(d).money;
  }

  // tfeg after the 252 the client waits again — or leaves, when "leave" was tapped in mid-round (TLFS:1002).
  const staying = devices.filter((d) => !d.leaving);
  for (const d of devices.filter((one) => one.leaving)) {
    await leftTable(rec, cfg, d, staying, resultIndex, `player ${d.label}: leaves by itself once the result is over`);
    d.seated = false;
  }
  const waiting = await Promise.all(staying.map((d) => waitTable(d.page, (t) => t.state === 'WAITING' && t.hand.length === 0, null, RESULT_MS + 10_000)));
  const elapsed = Date.now() - resultAt;
  rec.step(`${round}: after the result (${RESULT_MS / 1000} s) every page at the table waits again`, waiting.every(Boolean) && elapsed >= RESULT_MS - 500, { elapsedMs: elapsed });
}

// ---- leaving ------------------------------------------------------------------------------------------------------------------------
// A page leaves its table: LeaveRoom sent with the room's real number, [4,true,0,0,0,""], the table list, and — back
// on the lobby's path — a cmd 100 with no room to go back to; every seat still there hears 200 t=2 and shows it empty.
async function leftTable(rec, cfg, device, staying, from, what) {
  const { page } = device;
  const sent = await rec.sent(device, (f) => f.type === 4, from, STEP_TIMEOUT_MS);
  const answered = sent ? await rec.heard(device, (f) => f.type === 4, sent.n, 10_000) : null;
  const answer = answered ? reading(readLeave, answered.frame) : { refused: 'no answer to LeaveRoom' };
  const back = answered !== null && await atList(page);
  const again = back ? await rec.heard(device, (f) => f.cmd === CMD.USER_INFO && !/^\/ws\/cardgame-s\d/.test(f.path), answered.n, STEP_TIMEOUT_MS) : null;
  const info = again ? reading(readUserInfo, again.body) : { refused: 'no cmd 100 on the lobby path after leaving' };
  rec.step(`${what} — LeaveRoom sent with the room's real number, accepted, the table list back, and no room to go back to (cmd 100)`,
    sent !== null && same(sent.frame, [4, ZONE, device.rid]) && answer.value !== undefined && answer.value.ok && answer.value.text === '' && back
      && info.value !== undefined && info.value.lastRoom === null && info.value.gold === device.money,
    { sent: sent?.frame ?? null, answer: answer.value ?? answer.refused, back, info: info.value ?? info.refused });
  for (const other of staying.filter((d) => d !== device)) {
    const told = await rec.heard(other, (f) => f.cmd === CMD.SEAT && f.body.t === 2 && f.body.p?.uid === device.uid, from, 10_000);
    const empty = await waitTable(other.page, (t, uid) => !t.others.some((o) => !o.empty && o.uid === uid), device.uid, 10_000);
    rec.step(`player ${other.label}: hears player ${device.label} leave (200) and shows the seat empty`, told !== null && empty);
  }
}

// Through the table's menu, as a player leaves a table that waits.
async function leave(rec, cfg, device, staying) {
  const { page } = device;
  await waitTable(page, (t) => t.state === 'WAITING', null, RESULT_MS + 10_000);
  const from = rec.frames.length;
  const menu = await tap(page, 'menu');
  const open = menu && await waitFor(page, () => window.__p6.point('leave') !== null, null, 5_000);
  await sleep(400);
  if (open) await tap(page, 'leave');
  await leftTable(rec, cfg, device, staying, from, `player ${device.label}: leaves through the table's menu`);
}

// The books once the players have left: every table wallet empty, every main balance what the last 252 said.
async function booksAfterLeaving(rec, cfg, devices) {
  if (!cfg.books) return;
  const wallets = await hostHook(cfg, { op: 'tienlen-wallets', usernames: devices.map((d) => d.player.username) });
  rec.step('after leaving: every table wallet is empty and every main balance is what the last result said',
    wallets.ok === true && devices.every((d) => wallets.wallets[d.player.username]?.stack === 0 && wallets.wallets[d.player.username]?.main === d.money), { wallets });
}

// A player at the table list while the table of four is full: the 300 it is answered counts the four in the row of
// (stake, 4 seats). It has been at the list since before anyone sat; the list is asked again the way a player asks it —
// "Bàn Solo", then "Bàn 4/4".
async function countedAtTheList(rec, cfg, observer, seated) {
  const from = rec.frames.length;
  for (const what of ['solo', 'four-seats']) {
    const mark = rec.frames.length;
    const tapped = await tap(observer.page, what);
    if (tapped) await rec.heard(observer, (f) => f.cmd === CMD.TABLE_LIST, mark, 10_000);
    await sleep(700);
  }
  const lists = rec.of(observer, 'received', from).filter((f) => f.cmd === CMD.TABLE_LIST);
  const rows = lists.length > 0 ? (lists[lists.length - 1].body.rs ?? []) : [];
  const row = rows.find((one) => one.gid === TIEN_LEN && one.b === cfg.stake && one.Mu === 4) ?? null;
  rec.step(`player ${observer.label} at the table list: the 300 counts the four seated in the row of (${cfg.stake}, 4 seats)`, row !== null && row.uC === seated.length, { rows });
  await shot(rec, observer, 'list');
  await observer.context.close();
  rec.devices = rec.devices.filter((d) => d !== observer);
}

async function run(cfg, rec) {
  const browser = await chromium.launch({ args: cfg.launchArgs });
  try {
    const devices = [];
    for (let i = 0; i < cfg.seats; i++) devices.push(await arrive(browser, rec, cfg, cfg.players[i], LABELS[i]));
    if (cfg.scenario === 'four') {
      // The table's rules for a seat that sits idle (THIET-KE-P6 §5.10): a guest not ready within 60 s of sitting is sent
      // away; an owner who does not start within 15 s of a guest being ready hands the table on. So every page goes to
      // the table list FIRST — the slow part of the way, and the observer's too — and then the four sit one after the
      // other, the observer reads the count, the guests say ready and the owner starts: all inside the minute.
      const observer = await arrive(browser, rec, cfg, cfg.players[cfg.seats], LABELS[cfg.seats]);
      for (const d of [...devices, observer]) await toList(rec, cfg, d);
      for (let i = 0; i < devices.length; i++) await toTable(rec, cfg, devices[i], devices.slice(0, i), { listed: true });
      await countedAtTheList(rec, cfg, observer, devices);
    } else {
      for (let i = 0; i < devices.length; i++) await toTable(rec, cfg, devices[i], devices.slice(0, i));
    }
    for (const d of devices) d.seated = true;
    let played = 0;
    for (let n = 1; n <= MAX_ROUNDS && played < cfg.plan.played; n++) {
      played += (await playRound(rec, cfg, devices.filter((d) => d.seated), n, cfg.plan.rounds[played] ?? {})).instantWin ? 0 : 1;
    }
    rec.step(`${cfg.plan.played} round(s) played out`, played === cfg.plan.played, { rounds: rec.rounds.length, played });
    // The others leave a table that waits: the last to sit first, the owner last.
    const left = devices.filter((d) => d.seated);
    for (let i = left.length - 1; i >= 0; i--) await leave(rec, cfg, left[i], left.slice(0, i));
    await booksAfterLeaving(rec, cfg, devices);
    finalChecks(cfg, rec, await Promise.all(rec.devices.map((d) => d.page.evaluate(() => window.__p6.thrown).catch(() => []))));
  } catch (error) {
    if (!(error instanceof FirstFailure)) throw error;
  } finally {
    for (const device of rec.devices) if (device.page && !device.page.isClosed()) await shot(rec, device, 'end');
    await browser.close().catch(() => {});
  }
}

function finalChecks(cfg, rec, thrown) {
  rec.step('no uncaught error on a page, none caught by the engine', rec.pageErrors.length === 0 && thrown.every((list) => list.length === 0), { uncaught: rec.pageErrors.slice(0, 3), caught: thrown.flat().slice(0, 3) });
  rec.step('every request stayed on the origin of the page', rec.foreign.length === 0, rec.foreign.slice(0, 5));
  rec.step('no 5xx answered a request of a page', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5));
}

async function main() {
  const cfg = readConfig();
  if (cfg.error) {
    console.error(`tienlen-flow: ${cfg.error}`);
    return 2;
  }
  await fs.mkdir(cfg.artifactsDir, { recursive: true });
  let world = null;
  if (cfg.stub) {
    // No stack: the client build served by the stub, and a stand-in host that plays by the rules — in this process.
    const { startTienLenWorld } = await import('./stub/tienlen-world.mjs');
    const { HOST_MUTATIONS, installTienLenHost } = await import('./stub/tienlen-host.mjs');
    if (!Object.hasOwn(HOST_MUTATIONS, cfg.stubMutation)) {
      console.error(`tienlen-flow: STUB_SERVER_MUTATION must be one of ${Object.keys(HOST_MUTATIONS).join(', ')}, not ${cfg.stubMutation}`);
      return 2;
    }
    world = await startTienLenWorld({ buildDir: process.env.CLIENT_BUILD || undefined });
    world.table.stake = cfg.stake;
    world.table.seats = cfg.seats;
    cfg.stubHost = installTienLenHost(world, { mutation: cfg.stubMutation, firstRound: cfg.stubFirstRound, pollAnswer: cfg.stubPollAnswer, pushAt: cfg.stubPushAt });
    cfg.url = new URL(world.front.origin);
  }
  const pageUrl = new URL(cfg.url);
  if (cfg.codec === 'json') {
    pageUrl.searchParams.set('useWSJson', 'true');
    pageUrl.searchParams.set('useCardGameWSJson', 'true');
  }
  cfg.pageUrl = pageUrl.href;
  cfg.origin = cfg.url.origin;
  const rec = new Recorder(cfg);
  console.log(`tienlen-flow: ${cfg.scenario} — ${cfg.stub ? `the local stub (${cfg.origin})${cfg.mutated ? `, the host mutated: ${cfg.stubMutation}` : ''}` : cfg.origin} codec=${cfg.codec} stake=${cfg.stake}`
    + ` books=${cfg.books ? 'asked' : 'not asked'}; artifacts in ${cfg.artifactsDir}`);
  let harnessError = null;
  try {
    await run(cfg, rec);
  } catch (error) {
    harnessError = String(error?.stack ?? error).split('\n').slice(0, 6).join(' | ');
    console.error(`tienlen-flow: the harness stopped: ${firstLine(error)}`);
  }
  if (world !== null) {
    cfg.stubHost.stop();
    await world.front.close().catch(() => {});
  }
  const failed = rec.steps.filter((s) => !s.ok).map((s) => s.name);
  const verdict = harnessError === null && failed.length === 0 && rec.steps.length > 0 ? 'PASS' : 'FAIL';
  // A LogIn carries the socket signature, a live credential: masked in what is kept.
  const mask = (text) => text.replace(/("signature":")[^"]*"/g, '$1…"').replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…');
  await fs.writeFile(path.join(cfg.artifactsDir, 'frames.jsonl'),
    `${rec.frames.map((f) => mask(JSON.stringify({ atMs: f.atMs, device: f.device, socket: f.socket, path: f.path, direction: f.direction, binary: f.binary, frame: f.frame }))).join('\n')}\n`);
  await fs.writeFile(path.join(cfg.artifactsDir, 'console.txt'), `${rec.console.map((c) => `${String(c.atMs).padStart(7)} ${c.device} [${c.type}] ${c.text}`).join('\n')}\n`);
  await fs.writeFile(path.join(cfg.artifactsDir, 'summary.json'), `${JSON.stringify({ verdict, stub: cfg.stub, scenario: cfg.scenario, codec: cfg.codec, stake: cfg.stake, books: cfg.books,
    mutation: cfg.stubMutation, origin: cfg.origin, usernames: cfg.players.map((p) => p.username), rounds: rec.rounds, margins: rec.margins, steps: rec.steps,
    failedSteps: failed, harnessError, seconds: Math.round((Date.now() - rec.startedAt) / 1000) }, null, 1)}\n`);
  console.log(`TIENLEN FLOW: ${verdict} (${rec.steps.length - failed.length} of ${rec.steps.length} checks${failed.length > 0 ? `; first failed: ${failed[0]}` : ''})`);
  return verdict === 'PASS' ? 0 : 1;
}

process.exitCode = await main();
