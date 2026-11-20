#!/usr/bin/env node
// Acceptance harness for Lộc Mã Như Ý (game 333, bundle cc30-gallop-of-prosperity-9756, service "9756"; docs/THIET-KE-LOC-MA-NHU-Y.md §4, step J): the real web client,
// on a machine of its own, against a real game host, worker and database started here (e2e/locmanhuy-local.mjs). The client is the vendor's slot library (eno.Game),
// as Frankenstein's (e2e/frankenstein-flow.mjs, whose page helpers this harness shares): one player signs up, opens the game from the lobby and plays through the
// client's own components (SlotButtonNormal9756.onSpinClick); the client plays its free spins by itself, by the next mode each frame tells (nm).
//   Join     the ten totals (mb), the big wins and after "#" the boards the levels carry (ed, Q7: a board laid in the database before the join, read by the client
//            into its board of level "10"), the ten GRANDs.
//   Spin 1   ordered "Không trúng gì": the Drum of the carried board walks its Horses two reels — the Bronze one leaves and drops, the Jade one stands on reel 2 ×5.
//   Spin 2   drawn: the Jade Horse walks on to reel 1 ×6 — the client's board of the level, the frame's and the database's agree.
//   Spin 3   ordered "Mã Đáo Thành Công": two Scatters, eight free spins and more, the network dies as one fg goes out (played once), the eighth leaving Horse pops the
//            GRAND of "10" alone; the level's board stays as the paid spin left it.
//   Spin 4   ordered free game, left for the lobby mid-game: joined again, the session resumed on its free board (fMx, mWr, sSm), played out by the client.
// After every session: its frames one version on each, the session's row, its steps, the wallet in the ledger, the balance pushed and shown by the client.
// E2E_EFFECTS=1 also demands every renderer of the three materials client patch #59 gives an effect has a pass (docs/VA-CLIENT.md #59).
// Contract: docs/HOP-DONG-LOC-MA-NHU-Y.md.
//
// Environment: as e2e/frankenstein-flow.mjs (BASE_URL, E2E_PG, E2E_ARTIFACTS_DIR, E2E_CHROME, E2E_SIGNUP_GRANT). The orders are laid as the admin host's function lays
// them, in the database (game.cc30_slot_force); Cc30SlotAdminTests holds the page's orders to the rules.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const GAME = 333;
const SERVICE = '9756';
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const SESSION_MS = 420_000;
// The client's default bet (DEFAULT_BET "1", CC/r091/GameConfig.ts:29; one extra key, "0"): a total of 1,000, a line bet of 50.
const BET_ID = '10';
const TOTAL_BET = 1_000;
const TIERS = ['MINI', 'MINOR', 'MAJOR', 'GRAND'];
// The GRAND of "10": a seed of 500 total bets (Q3).
const SEED = 500_000;
// Lộc Mã Như Ý's orders (Games.Slots.LocMaNhuY.LocMaNhuYOrders).
const ORDER = { FreeGame: 1, Nothing: 2 };
// The three materials client patch #59 gives an effect (cc30-gallop-of-prosperity-9756/data/shaders/9756_JPG_Mask.effect).
const PATCHED = ['9756_JackpotWin', '9756_Popup_BigWin', 'JPG_Atlas'];
// The board laid for level "10" before the join (LocMaNhuYBoard as the rules write it: A K Q a reel, a Bronze Horse on reel 2, a Jade on reel 4, the Drum).
const BOARD = { Matrix: [8, 9, 10, 11, 11, 11, 8, 9, 10, 12, 12, 12, 8, 9, 10], Left: 2, Right: 0 };
const BOARD_TOLD = '10@m:8,9,J,K1,K1,K1,8,9,J,K2,K2,K2,8,9,J@w:0,1,0,3,0@s:R1,E';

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
    // The vendor's slot library (eno.Game): the normal spin button emits NORMAL_SPIN_CLICKED (CC/r101/SlotButtonNormal.ts:120-122), its state the library's
    // (eno.SPIN_BUTTON.BUTTON_STATE: NORMAL when a spin may start), and it stops listening while the client switches modes (isSwitchingMode).
    // Two of them: the scene's and NormalSpinButton9756.prefab's — the one on screen is the one a person taps.
    button() { return this.component('SlotButtonNormal9756') || this.anyComponent('SlotButtonNormal9756'); },
    state() {
      const button = this.button();
      const states = window.eno && eno.SPIN_BUTTON ? eno.SPIN_BUTTON.BUTTON_STATE : null;
      return {
        joined: Boolean(button && button.node && button.node.activeInHierarchy) && !this.introShown(),
        button: button ? button.state : null,
        normal: states ? states.NORMAL : null,
        switching: Boolean(button && button._isSwitchingMode),
        jackpot: this.jackpotShown(),
      };
    },
    ready() {
      const s = this.state();
      return s.joined && s.normal !== null && s.button === s.normal && !s.switching && !s.jackpot;
    },
    spin() {
      if (!this.ready()) return false;
      this.button().onSpinClick();
      return true;
    },
    // The balance the player looks at: the game's wallet label (CC/r103/WalletLabel.ts), its digits.
    wallet() {
      const labels = this.components('WalletLabel').filter((w) => w.label && typeof w.label.string === 'string');
      const text = labels.length > 0 ? labels[0].label.string : null;
      return text === null ? null : Number(text.replace(/[^0-9]/g, ''));
    },
    // No intro component: the welcome moment plays on the board itself (NormalGameDirectorModule9756.playWelcomeMoment).
    introShown() { return false; },
    // The jackpot's cutscene counts the pop up; a tap skips the count (JackpotWinModule9756.onClick), and it hides itself after its delay. The total win and the
    // big win take a tap too (TotalWinModule9756, WinEffectModule9756): a person taps them on.
    jackpotShown() { return Boolean(this.component('JackpotWinModule9756')); },
    tapJackpot() {
      let tapped = false;
      for (const name of ['JackpotWinModule9756', 'TotalWinModule9756', 'WinEffectModule9756']) {
        const panel = this.component(name);
        if (panel && panel._isUpdating && panel._skippable) {
          panel.onClick();
          tapped = true;
        }
      }
      return tapped;
    },
    // Every renderer of the scene that wears one of these materials, and how many passes its material has: a material whose effect is missing has none and draws nothing.
    effects(names) {
      const scene = cc.director.getScene();
      const out = [];
      for (const type of ['sp.Skeleton', 'cc.Sprite']) {
        const cls = cc.js.getClassByName(type);
        if (!cls || !scene) continue;
        for (const renderer of scene.getComponentsInChildren(cls)) {
          const material = renderer.customMaterial;
          if (material && names.includes(material.name)) {
            out.push({ name: material.name, type, active: renderer.node.activeInHierarchy, passes: material.passes ? material.passes.length : 0, effect: material.effectAsset ? material.effectAsset.name : null });
          }
        }
      }
      return out;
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

// The board the client keeps of a level (GameDataStore9756.saveMatrixByBet): what it draws when the level is chosen again.
const clientBoard = (page, betId) => page.evaluate((b) => {
  const director = window.__nt.anyComponent('NormalGameDirectorModule9756');
  const saved = director && director.dataStore ? director.dataStore.getSavedMatrixByBet(b, 1) : null;
  return saved ? { matrix: [...saved.matrix].map(String), mul: [...saved.mul].map(Number), sub: [...saved.subMatrix].map(String) } : null;
}, betId);
const dbBoard = (playerId, level) => psql(`SELECT state::text FROM game.cc30_slot_carry WHERE player_id = ${playerId} AND game_id = ${GAME} AND bet_level = ${level}`);
const CODES = { 2: '2', 3: '3', 4: '4', 5: '5', 6: '6', 7: '7', 8: '8', 9: '9', 10: 'J', 11: 'K1', 12: 'K2' };
const BONUS = ['E', 'A', 'R1', 'R2', 'R3', 'R4'];
// A carry row as the frame tells a board: its cells' codes, its two bonus cells.
const boardOf = (state) => {
  const b = JSON.parse(state);
  return { matrix: b.Matrix.map((s) => CODES[s]), sub: [BONUS[b.Left], BONUS[b.Right]] };
};

/** A paid spin and its first frame: mode 1, the bet "10", the path "1", no opt. */
async function paid(page, rec, label) {
  const ng = await spin(page, rec);
  const first = ng && await rec.next('in', 'state-updated', (d) => d.cId === ng.data.cId, ng.atMs, STEP_MS);
  rec.step(`${label}: answered (v 1, s 1, bId "${BET_ID}", fm "1", mWr and sSm, no opt)`, first && Number(first.data.v) === 1 && Number(first.data.s) === 1
    && first.data.bId === BET_ID && first.data.fm === '1' && first.data.opt === undefined && Array.isArray(first.data.mWr) && Array.isArray(first.data.sSm)
    && ng.data.bId === BET_ID, first?.data);
  if (first) rec.language = ng.data.l;
  return first;
}

/** What the client asked for after each frame of a session: an fg after nm 2, nothing after nm 1; every free spin framed s 2 by "1". */
function modes(rec, label, played) {
  const frames = played.frames.map((f) => f.data);
  const asked = frames.slice(1).map((f) => rec.heard('out', 'fg').some((m) => m.data.cId === f.cId));
  rec.step(`${label}: the client sent an fg after every frame that asked for one (nm 2), the last frame nm 1`, asked.every(Boolean)
    && frames.slice(0, -1).every((f) => Number(f.nm) === 2) && Number(frames.at(-1).nm) === 1, frames.map((f) => f.nm));
  rec.step(`${label}: every free spin framed s 2 by "1", its board told (mWr, sSm)`, frames.slice(1).every((f) => Number(f.s) === 2 && f.fm === '1'
    && Array.isArray(f.mWr) && f.mWr.length === 5 && Array.isArray(f.sSm) && f.sSm.length === 2), frames.slice(1, 4).map((f) => [f.v, f.s, f.fm]));
  // A Horse that came onto reel 5 shows the grid before it (mx0), and only then.
  rec.step(`${label}: mx0 exactly where a Horse came (R3, R4)`, frames.every((f) => (f.mx0 !== undefined) === ['R3', 'R4'].includes(f.sSm[1])),
    frames.map((f) => [f.v, f.sSm, f.mx0 !== undefined]));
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
  const seen = new Map();
  const look = async () => {
    for (const r of await page.evaluate((names) => window.__nt.effects(names), PATCHED)) {
      const was = seen.get(r.name) ?? { renderers: 0, withoutPass: 0 };
      seen.set(r.name, { renderers: was.renderers + 1, withoutPass: was.withoutPass + (r.passes > 0 ? 0 : 1) });
    }
  };

  // ---- A board for level "10" before the join, as a session of it would have left it (game.cc30_slot_carry).
  psql(`INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES (${playerId}, ${GAME}, 1, '${JSON.stringify(BOARD)}'::jsonb)`);

  // ---- The game, from the lobby.
  const joinSince = rec.now();
  await page.evaluate((gid) => window.__nt.lobby().playGame(gid), GAME);
  const jg = await rec.next('out', 'jg', null, joinSince, JOIN_MS);
  const joined = jg && await rec.next('in', 'client-join-game-result', (d) => d.cId === jg.data.cId, joinSince, STEP_MS);
  if (!rec.step('Lộc Mã Như Ý opens from the lobby and joins (jg -> client-join-game-result)', joined, { sockets: rec.sockets, jg: jg?.data, errors: rec.pageErrors.slice(-5) })) return;
  const jr = joined.data;
  rec.step('the join: the ten totals keyed 1 to 9 and "a" (mb), no eb, no ec, the big wins and level 10\'s board after "#nmx" (ed)',
    jr.exD?.mb === '1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000' && jr.exD.eb === undefined && jr.exD.ec === undefined
    && jr.exD.ed === `bw:20;50;80#nmx${BOARD_TOLD}`, jr.exD);
  rec.step('the join: the ten GRANDs at their seeds, "9756_a_GRAND" among them, the channel', Object.keys(jr.jp ?? {}).length === 10 && Number(jr.jp['9756_1_GRAND']) === SEED
    && Number(jr.jp['9756_a_GRAND']) === 500_000_000 && jr.gCN === `presence-${SERVICE}-jackpot`, jr.jp);
  rec.step('the client is ready to spin', await clientIdle(page, rec, JOIN_MS), await page.evaluate(() => window.__nt.state()));
  rec.step('the client read level 10\'s board from the join (its cells, multipliers, bonus cells)', JSON.stringify(await clientBoard(page, BET_ID))
    === JSON.stringify({ matrix: ['8', '9', 'J', 'K1', 'K1', 'K1', '8', '9', 'J', 'K2', 'K2', 'K2', '8', '9', 'J'], mul: [0, 1, 0, 3, 0], sub: ['R1', 'E'] }),
    await clientBoard(page, BET_ID));
  await look();
  await shot(page, rec, 'joined');

  // ---- Spin 1: "Không trúng gì" on the carried board: the Drum walks the Horses two reels.
  laid(playerId, ORDER.Nothing);
  const first1 = await paid(page, rec, 'spin 1');
  if (!first1) return;
  rec.step('spin 1: the Bronze Horse left and dropped (hpT), the Jade one stands on reel 2 ×5, the bonus cells empty', JSON.stringify(first1.data.mWr) === '[0,5,0,0,0]'
    && typeof first1.data.hpT === 'string' && JSON.stringify(first1.data.sSm) === '["E","E"]' && first1.data.mx.slice(3, 6).every((c) => c === 'K2'), first1.data);
  await settle(page, rec, 'spin 1', await playOut(page, rec, first1), ledger, { source: 2 });
  await shot(page, rec, 'spin-1');

  // ---- Spin 2: drawn — the Jade Horse walks on to reel 1 ×6; the client's board, the frame's and the database's agree.
  const first2 = await paid(page, rec, 'spin 2');
  if (!first2) return;
  rec.step('spin 2: the Jade Horse stands on reel 1 ×6', first2.data.mWr[0] === 6 && first2.data.mx.slice(0, 3).every((c) => c === 'K2'), first2.data.mWr);
  const played2 = await playOut(page, rec, first2);
  await settle(page, rec, 'spin 2', played2, ledger, { source: 1 });
  const db2 = boardOf(dbBoard(playerId, 1));
  const client2 = await clientBoard(page, BET_ID);
  rec.step('spin 2: the level\'s board in the database is the frame\'s, and the client keeps the same', JSON.stringify(db2.matrix) === JSON.stringify(first2.data.mx)
    && JSON.stringify(db2.sub) === JSON.stringify(first2.data.sSm) && JSON.stringify(client2?.matrix) === JSON.stringify(first2.data.mx),
    { db: db2, client: client2, frame: [first2.data.mx, first2.data.sSm] });

  // ---- Spin 3: "Mã Đáo Thành Công"; the network dies as one fg goes out.
  laid(playerId, ORDER.FreeGame, 4);
  const poolBefore = poolBalance(1, 'GRAND');
  const first3 = await paid(page, rec, 'spin 3');
  if (!first3) return;
  rec.step('spin 3: two Scatters open eight free spins (fg 8, fRe 8, fta 8, nm 2, sSm A A)', Number(first3.data.fg) === 8 && Number(first3.data.fRe) === 8
    && Number(first3.data.fta) === 8 && Number(first3.data.nm) === 2 && JSON.stringify(first3.data.sSm) === '["A","A"]', first3.data);
  const paidBoard3 = { matrix: first3.data.mx, sub: first3.data.sSm };
  const socketsBefore = rec.sockets;
  const dropped = { atMs: null, armed: 0 };
  let jackpotSeen = null;
  const played3 = await playOut(page, rec, first3, {
    onFrame: async (frame) => {
      if (Number(frame.data.v) === 4 && dropped.atMs === null) {
        dropped.atMs = rec.now();
        dropped.armed = await page.evaluate(() => window.__nt.armDeafDrop());
        rec.droppedAt = dropped.atMs;
      }
      if (Number(frame.data.v) === 6) await shot(page, rec, 'free-horses');
      if (jackpotSeen === null && Array.isArray(frame.data.jp)) {
        jackpotSeen = await waitFor(page, () => window.__nt.jackpotShown(), null, 45_000);
        if (jackpotSeen) {
          await look();
          await shot(page, rec, 'grand');
        }
      }
    },
  });
  const lost = dropped.atMs === null ? null : rec.messages.find((m) => m.direction === 'out' && m.ev === 'fg' && m.atMs >= dropped.atMs) ?? null;
  rec.step('spin 3: the network died as a free spin went out, the client came back on a new socket', dropped.armed >= 1 && lost && rec.sockets > socketsBefore,
    { dropped, lost: lost?.data?.cId, sockets: [socketsBefore, rec.sockets] });
  if (lost) {
    rec.step('spin 3: the lost fg played once', Number(psql(`SELECT count(*) FROM game.cc30_slot_step WHERE player_id = ${playerId} AND command_id = '${lost.data.cId}'`)) === 1);
  }
  const frames3 = played3.frames.map((f) => f.data);
  modes(rec, 'spin 3', played3);
  const pop = frames3.at(-1);
  rec.step('spin 3: every free spin a Bronze Horse and the Drum; the eighth leaving Horse pops the GRAND of "10" alone (jPr 8, no wa), the game over',
    frames3.slice(1).every((f) => JSON.stringify(f.sSm) === '["R1","R3"]') && Array.isArray(pop.jp) && String(pop.jp[0]).startsWith('9756_1_GRAND;')
    && Number(pop.jPr) === 8 && pop.wa === undefined && frames3.filter((f) => Array.isArray(f.jp)).length === 1, frames3.map((f) => [f.v, f.jPr, f.wa, f.jp]));
  rec.step('spin 3: the jackpot\'s cutscene came up', jackpotSeen === true, jackpotSeen);
  await settle(page, rec, 'spin 3', played3, ledger, { source: 2 });
  rec.step('spin 3: the GRAND is back at its seed', poolBalance(1, 'GRAND') === SEED && poolBefore >= SEED, { before: poolBefore, now: poolBalance(1, 'GRAND') });
  const db3 = boardOf(dbBoard(playerId, 1));
  const client3 = await clientBoard(page, BET_ID);
  rec.step('spin 3: the level\'s board is the paid spin\'s, the free game left it (database and client)', JSON.stringify(db3) === JSON.stringify(paidBoard3)
    && (client3 === null || JSON.stringify(client3.matrix) === JSON.stringify(paidBoard3.matrix)), { db: db3, client: client3 });
  await look();

  // ---- Spin 4: a free game ordered, left for the lobby at its fourth step, then in again: resumed on its free board.
  laid(playerId, ORDER.FreeGame);
  const first4 = await paid(page, rec, 'spin 4');
  if (!first4) return;
  let left = null;
  let resumed = null;
  const played4 = await playOut(page, rec, first4, {
    onFrame: async (frame) => {
      if (left || Number(frame.data.v) !== 4 || frame.data.isF === 'T') return;
      left = { v: Number(frame.data.v), atMs: rec.now() };
      await page.evaluate(() => window.__nt.backToLobby());
      rec.step('spin 4: back in the lobby mid-game', await waitFor(page, () => { const s = window.__nt.lobbyState(); return s.loggedIn && s.scene === 'game'; }, null, 60_000));
      let rejoined = null;
      for (let attempt = 0; attempt < 4 && !rejoined; attempt++) {
        await sleep(3_000);
        const since = rec.now();
        await page.evaluate((gid) => window.__nt.lobby().playGame(gid), GAME);
        const again = await rec.next('out', 'jg', null, since, JOIN_MS);
        rejoined = again && await rec.next('in', 'client-join-game-result', (d) => d.cId === again.data.cId, since, STEP_MS);
      }
      resumed = rejoined?.data?.[String(playerId)] ?? null;
      rec.resumedJoin = rejoined?.data ?? null;
      await shot(page, rec, 'resumed');
    },
  });
  const frames4 = played4.frames.map((f) => f.data);
  rec.step('spin 4: joined again, the session resumed on its free board (its id, bId, s 2 by "1", nm 2, fMx, nMx, mWr, sSm)', left && resumed && resumed.id === first4.data.id
    && resumed.bId === BET_ID && Number(resumed.s) === 2 && resumed.fm === '1' && Number(resumed.nm) === 2 && Array.isArray(resumed.fMx) && Array.isArray(resumed.nMx)
    && Array.isArray(resumed.mWr) && Array.isArray(resumed.sSm), { left, resumed });
  const told = String(rec.resumedJoin?.exD?.ed ?? '');
  rec.step('spin 4: the join told level 10\'s board with its two Scatters', told.includes('#nmx10@') && told.endsWith('@s:A,A'), rec.resumedJoin?.exD);
  rec.step('spin 4: the client played the resumed session to its end', frames4.at(-1).isF === 'T' && frames4.length >= 9, frames4.map((f) => [f.v, f.s, f.nm]));
  modes(rec, 'spin 4', played4);
  await settle(page, rec, 'spin 4', played4, ledger, { source: 2 });
  await look();

  const effects = Object.fromEntries(seen);
  if (process.env.E2E_EFFECTS === '1') {
    rec.step('client patch #59: the big win popup material is seen and every renderer of the three materials found has a pass (in VI the jackpot cutscene drops its own)',
      seen.has('9756_Popup_BigWin') && [...seen.values()].every((v) => v.withoutPass === 0), effects);
  } else {
    rec.step('the three materials of client patch #59 as this build has them (no demand without E2E_EFFECTS=1)', true, effects);
  }
  rec.step(`the language the client asks in (ng's l): ${rec.language}`, true, rec.language);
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
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `locmanhuy-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `locma${suffix}`, password: 'secret123', displayName: `lmn${suffix}` };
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
