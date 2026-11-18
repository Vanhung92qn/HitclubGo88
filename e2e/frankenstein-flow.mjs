#!/usr/bin/env node
// Acceptance harness for Frankenstein (game 433, bundle cc30-frankenstein-9765, service "9765"; docs/THIET-KE-SLOT-CC30-RESPIN.md §10.2, step J): the real web client, on a
// machine of its own, against a real game host, worker and database started here (e2e/frankenstein-local.mjs). The client is the vendor's slot library (eno.Game): one
// player signs up, opens Frankenstein from the lobby and plays through the client's own components, never by screen coordinates (SlotButtonNormal9765.onSpinClick); the
// client plays its free spins and its respins by itself, by the next mode each frame tells (nm), as it does for a person.
//   Join     the ten totals keyed 1 to 9 and "a" (mb), the big wins (ed), no currency (ec), the ten GRANDs.
//   Spin 1   drawn: frames, the session's row, the ledger and the client agree.
//   Spin 2   ordered: eight Mini pins — the instant cash of ×20 the total bet, in the paid spin's own frame.
//   Spin 3   ordered: a free game with the GRAND — ten free spins, every nm 8 answered by an rg framed s 8 with the cells it drew again, the pins held; the network dies
//            as one rg goes out: back on a new socket, that respin played once; the order's chain fills the grid and pops the GRAND of "10", the free game plays on.
//   Spin 4   ordered: a free game with the GRAND, left for the lobby at a respin mid-chain: joined again, the session resumed at its respin, played out by the client.
// After every session: its frames one version on each, the session's row, its steps, the wallet in the ledger, the balance pushed (wallet-updated) and shown by the client.
// E2E_EFFECTS=1 also counts the renderers of the seven materials client patch #56 gives an effect (docs/VA-CLIENT.md #56) and demands each has a pass.
// Contract: docs/HOP-DONG-SLOT-CC30-RESPIN.md §3.
//
// Environment: as e2e/ongdo-flow.mjs (BASE_URL, E2E_PG, E2E_ARTIFACTS_DIR, E2E_CHROME, E2E_SIGNUP_GRANT). The admin page is not driven here (the orders are laid as the
// admin host's function lays them, in the database: game.cc30_slot_force); Cc30SlotAdminTests holds the page's orders to the rules.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const GAME = 433;
const SERVICE = '9765';
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const SESSION_MS = 420_000;
// The client's default bet (DEFAULT_BET "1", CC/r091/GameConfig.ts:29; one extra key, "0"): a total of 1,000, a line bet of 50.
const BET_ID = '10';
const TOTAL_BET = 1_000;
const TIERS = ['MINI', 'MINOR', 'MAJOR', 'GRAND'];
// The GRAND of "10": a seed of 750 total bets.
const SEED = 750_000;
// Frankenstein's orders (Games.Slots.Frankenstein.FrankensteinOrders): kinds 6 to 14 lay that many Mini pins.
const ORDER = { FreeGame: 1, Nothing: 2 };
// The seven materials client patch #56 gives an effect (cc30-frankenstein-9765/data/shaders).
const PATCHED = ['9765_BG', '9765_Loading', '9765_TotalWin', '9765_TransitionFG', '9765_UI_BigWin', '9765_UI_JackpotCharacters', 'FlashLight'];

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
    button() { return this.anyComponent('SlotButtonNormal9765'); },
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
    // The intro the join shows (IntroGame9765): gone once the game is in — at once outside an iframe (joinGameSuccess).
    intro() { const t = this.anyComponent('IntroGame9765'); return t && t.node && t.node.activeInHierarchy ? t : null; },
    introShown() { return Boolean(this.intro()); },
    // The jackpot's cutscene counts the pop up; a tap skips the count (JackpotWin9765.onClick), and it hides itself after its delay.
    jackpotShown() { return Boolean(this.component('JackpotWin9765')); },
    tapJackpot() {
      const panel = this.component('JackpotWin9765');
      if (!panel || !panel._isUpdating || !panel._skippable) return false;
      panel.onClick();
      return true;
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

/** A paid spin and its first frame: mode 1, the bet "10", no path of modes yet. */
async function paid(page, rec, label) {
  const ng = await spin(page, rec);
  const first = ng && await rec.next('in', 'state-updated', (d) => d.cId === ng.data.cId, ng.atMs, STEP_MS);
  rec.step(`${label}: answered (v 1, s 1, bId "${BET_ID}", no fm, no opt)`, first && Number(first.data.v) === 1 && Number(first.data.s) === 1 && first.data.bId === BET_ID
    && first.data.fm === undefined && first.data.opt === undefined && ng.data.bId === BET_ID, first?.data);
  return first;
}

// Every "A" of a grid lies under a Mega pin the frame tells (fBi whole, hBi cut): the client throws on one that does not (FR:r008/SlotTableSoundEffect9765.ts:50-55).
const megaCovered = (frame) => {
  const told = new Set([...(frame.fBi ?? []), ...(frame.hBi ?? [])].flatMap((entry) => String(entry).split(',').map(Number)));
  return frame.mx.every((cell, at) => cell !== 'A' || told.has(at));
};

/** What the client asked for after each frame of a session: an fg after nm 2, an rg after nm 8, nothing after nm 1; every respin framed s 8 by 1:2:8, the pins held. */
function modes(rec, label, played) {
  const frames = played.frames.map((f) => f.data);
  const asked = frames.slice(1).map((f) => rec.heard('out', f.s === 8 || Number(f.s) === 8 ? 'rg' : 'fg').some((m) => m.data.cId === f.cId));
  const expected = frames.slice(0, -1).map((f) => Number(f.nm));
  const sent = frames.slice(1).map((f) => (Number(f.s) === 8 ? 8 : 2));
  rec.step(`${label}: the client sent what each frame's next mode asked (fg after nm 2, rg after nm 8)`, asked.every(Boolean) && expected.every((nm, i) => nm === sent[i]),
    { expected, sent });
  const respun = frames.map((f, i) => [f, frames[i - 1]]).filter(([f]) => Number(f.s) === 8);
  rec.step(`${label}: every respin framed s 8 by "1:2:8", the cells it drew again the frame before's rSi, its pins held, no free spin spent (${respun.length})`,
    respun.length > 0 && respun.every(([f, before]) => f.fm === '1:2:8' && JSON.stringify(f.nIr) === JSON.stringify(before.rSi)
      && before.mx.every((cell, at) => cell !== 'A1' || f.mx[at] === 'A1') && f.fRe === before.fRe),
    respun.slice(0, 3).map(([f, before]) => ({ v: f.v, s: f.s, fm: f.fm, nIr: f.nIr, rSi: before.rSi })));
  rec.step(`${label}: every frame tells its next mode (nm), the last one 1`, frames.every((f) => [1, 2, 8].includes(Number(f.nm))) && Number(frames.at(-1).nm) === 1,
    frames.map((f) => f.nm));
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

  // ---- The game, from the lobby.
  const joinSince = rec.now();
  await page.evaluate((gid) => window.__nt.lobby().playGame(gid), GAME);
  const jg = await rec.next('out', 'jg', null, joinSince, JOIN_MS);
  const joined = jg && await rec.next('in', 'client-join-game-result', (d) => d.cId === jg.data.cId, joinSince, STEP_MS);
  if (!rec.step('Frankenstein opens from the lobby and joins (jg -> client-join-game-result)', joined, { sockets: rec.sockets, jg: jg?.data, errors: rec.pageErrors.slice(-5) })) return;
  const jr = joined.data;
  rec.step('the join: the ten totals keyed 1 to 9 and "a" (mb), no eb, no ec, the big wins (ed)',
    jr.exD?.mb === '1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000' && jr.exD.eb === undefined && jr.exD.ec === undefined
    && jr.exD.ed === 'bw:20;50;80', jr.exD);
  rec.step('the join: the ten GRANDs at their seeds, "9765_a_GRAND" among them, the channel', Object.keys(jr.jp ?? {}).length === 10 && Number(jr.jp['9765_1_GRAND']) === SEED
    && Number(jr.jp['9765_a_GRAND']) === 750_000_000 && jr.gCN === `presence-${SERVICE}-jackpot`, jr.jp);
  rec.step('the client is ready to spin', await clientIdle(page, rec, JOIN_MS), await page.evaluate(() => window.__nt.state()));
  await look();
  await shot(page, rec, 'joined');

  // ---- Spin 1: drawn.
  const first1 = await paid(page, rec, 'spin 1');
  if (!first1) return;
  rec.step('spin 1: every Mega pin of the grid is told (fBi, hBi)', megaCovered(first1.data), first1.data);
  await settle(page, rec, 'spin 1', await playOut(page, rec, first1), ledger, { source: 1 });

  // ---- Spin 2: eight Mini pins ordered — the instant cash, ×20 the total bet, in the paid spin's frame.
  laid(playerId, 8);
  const first2 = await paid(page, rec, 'spin 2');
  if (!first2) return;
  rec.step('spin 2: eight pins pay ×20 the total bet (icAmt 20,000, in wa), the session over (nm 1)', Number(first2.data.icAmt) === 20 * TOTAL_BET
    && Number(first2.data.wa) >= 20 * TOTAL_BET && Number(first2.data.nm) === 1 && first2.data.mx.filter((cell) => cell === 'A1').length === 8, first2.data);
  await shot(page, rec, 'instant-cash');
  await settle(page, rec, 'spin 2', await playOut(page, rec, first2), ledger, { source: 2 });

  // ---- Spin 3: a free game with the GRAND ordered; the network dies as the client's first rg goes out.
  laid(playerId, ORDER.FreeGame, 4);
  const poolBefore = poolBalance(1, 'GRAND');
  const first3 = await paid(page, rec, 'spin 3');
  if (!first3) return;
  rec.step('spin 3: a whole Mega pin opens ten free spins (fg 10, fRe 10, fta 10, nm 2, fBi)', Number(first3.data.fg) === 10 && Number(first3.data.fRe) === 10
    && Number(first3.data.fta) === 10 && Number(first3.data.nm) === 2 && Array.isArray(first3.data.fBi) && megaCovered(first3.data), first3.data);
  const socketsBefore = rec.sockets;
  const dropped = { atMs: null, armed: 0 };
  let jackpotSeen = null;
  const played3 = await playOut(page, rec, first3, {
    onFrame: async (frame) => {
      if (Number(frame.data.nm) === 8 && dropped.atMs === null) {
        dropped.atMs = rec.now();
        dropped.armed = await page.evaluate(() => window.__nt.armDeafDrop());
        rec.droppedAt = dropped.atMs;
      }
      if (Number(frame.data.s) === 8 && Number(frame.data.v) > 1) await shot(page, rec, `respin-${frame.data.v}`);
      if (jackpotSeen === null && Array.isArray(frame.data.jp)) {
        jackpotSeen = await waitFor(page, () => window.__nt.jackpotShown(), null, 45_000);
        if (jackpotSeen) {
          await look();
          await shot(page, rec, 'grand');
        }
      }
    },
  });
  // Armed at the first frame that asks for a respin: the socket dies with the client's next request (that rg, or the one after it if the client was quicker).
  const lost = dropped.atMs === null ? null : rec.messages.find((m) => m.direction === 'out' && (m.ev === 'rg' || m.ev === 'fg') && m.atMs >= dropped.atMs) ?? null;
  rec.step('spin 3: the network died as a step of the free game went out, the client came back on a new socket', dropped.armed >= 1 && lost && rec.sockets > socketsBefore,
    { dropped, lost: lost?.data?.cId, sockets: [socketsBefore, rec.sockets] });
  if (lost) {
    rec.step(`spin 3: the lost ${lost.ev} played once`, Number(psql(`SELECT count(*) FROM game.cc30_slot_step WHERE player_id = ${playerId} AND command_id = '${lost.data.cId}'`)) === 1);
  }
  const frames3 = played3.frames.map((f) => f.data);
  modes(rec, 'spin 3', played3);
  rec.step('spin 3: ten free spins (s 2 by "1:2")', frames3.filter((f) => Number(f.s) === 2).length === 10 && frames3.filter((f) => Number(f.s) === 2).every((f) => f.fm === '1:2'),
    frames3.map((f) => f.s));
  const pop = frames3.find((f) => Array.isArray(f.jp));
  rec.step('spin 3: a respin fills the grid with pins and pops the GRAND of "10", and the free game plays on', pop && Number(pop.s) === 8 && pop.mx.every((cell) => cell === 'A1')
    && String(pop.jp[0]).startsWith('9765_1_GRAND;') && Number(pop.rta) > 0 && pop !== frames3.at(-1), pop);
  rec.step('spin 3: the jackpot\'s cutscene came up', jackpotSeen === true, jackpotSeen);
  await settle(page, rec, 'spin 3', played3, ledger, { source: 2 });
  rec.step('spin 3: the GRAND is back at its seed', poolBalance(1, 'GRAND') === SEED && poolBefore >= SEED, { before: poolBefore, now: poolBalance(1, 'GRAND') });
  await look();

  // ---- Spin 4: a free game with the GRAND ordered (a chain is sure), left for the lobby at a respin's frame mid-chain, then in again: the session resumed at its
  // respin (s 8 by 1:2:8, rRe, rSi to hold the pins again), the client respinning on from it to the session's end.
  laid(playerId, ORDER.FreeGame, 4);
  const first4 = await paid(page, rec, 'spin 4');
  if (!first4) return;
  let left = null;
  let resumed = null;
  const played4 = await playOut(page, rec, first4, {
    onFrame: async (frame) => {
      if (left || Number(frame.data.s) !== 8 || Number(frame.data.nm) !== 8) return;
      left = { v: Number(frame.data.v), nm: Number(frame.data.nm), atMs: rec.now() };
      await page.evaluate(() => window.__nt.backToLobby());
      rec.step('spin 4: back in the lobby mid-chain', await waitFor(page, () => { const s = window.__nt.lobbyState(); return s.loggedIn && s.scene === 'game'; }, null, 60_000));
      let rejoined = null;
      for (let attempt = 0; attempt < 4 && !rejoined; attempt++) {
        await sleep(3_000);
        const since = rec.now();
        await page.evaluate((gid) => window.__nt.lobby().playGame(gid), GAME);
        const again = await rec.next('out', 'jg', null, since, JOIN_MS);
        rejoined = again && await rec.next('in', 'client-join-game-result', (d) => d.cId === again.data.cId, since, STEP_MS);
      }
      resumed = rejoined?.data?.[String(playerId)] ?? null;
      await shot(page, rec, 'resumed-mid-chain');
    },
  });
  const frames4 = played4.frames.map((f) => f.data);
  rec.step('spin 4: joined again, the session resumed where it stood (its id, bId; at a respin: s 8 by "1:2:8", rRe 1, rSi)', left && resumed && resumed.id === first4.data.id
    && resumed.bId === BET_ID && (Number(resumed.nm) !== 8 || (Number(resumed.s) === 8 && resumed.fm === '1:2:8' && Number(resumed.rRe) === 1 && Array.isArray(resumed.rSi))),
    { left, resumed });
  rec.step('spin 4: the client played the resumed session to its end (ten free spins, the GRAND popped)', frames4.filter((f) => Number(f.s) === 2).length === 10
    && frames4.some((f) => Array.isArray(f.jp)), frames4.map((f) => [f.v, f.s, f.nm]));
  modes(rec, 'spin 4', played4);
  await settle(page, rec, 'spin 4', played4, ledger, { source: 2 });
  rec.step('spin 4: the GRAND is back at its seed', poolBalance(1, 'GRAND') === SEED, poolBalance(1, 'GRAND'));
  await look();

  const effects = Object.fromEntries(seen);
  if (process.env.E2E_EFFECTS === '1') {
    rec.step('client patch #56: every renderer of the seven materials found has a pass (the scene\'s and the jackpot cutscene\'s among them)',
      ['9765_BG', '9765_TransitionFG', '9765_UI_JackpotCharacters', 'FlashLight'].every((name) => seen.has(name))
      && [...seen.values()].every((v) => v.withoutPass === 0), effects);
  } else {
    rec.step('the seven materials of client patch #56 as this build has them (no demand without E2E_EFFECTS=1)', true, effects);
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
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `frankenstein-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `frank${suffix}`, password: 'secret123', displayName: `fks${suffix}` };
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
