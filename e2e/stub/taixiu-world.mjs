// A stand-in for everything the Tài Xỉu harness (taixiu-flow.mjs) talks to, for its LOCAL self-test only
// (taixiu-self-test.mjs): a browser with Playwright's surface as far as the harness uses it, pages that run a MODEL of
// the client (taixiu-client.mjs) in a realm of their own, a server that plays Tài Xỉu by the contract
// (docs/HOP-DONG-TAI-XIU.md) and settles with the harness's own rules — or wrongly, when a server mutation says so — and
// the host's hooks (e2e/run.sh), answered from that server's state. One process, no network, no staging stack.
// It proves the HARNESS: its steps run, in order, and each mutation fails first at the step named for it. It proves
// nothing about the real client or the real server — staging does (deploy/scripts/stage.sh).
// Used only when taixiu-flow.mjs is started with E2E_TAIXIU_STUB=1, and only for http://taixiu.stub.invalid/: e2e/run.sh
// never passes that variable into the browser container.
// Environment: STUB_SERVER_MUTATION (none | pay-the-loser | rake-doubled | rake-rate | settle-early — the server-side
// mutations of deploy/scripts/taixiu-server-self-test.sh), STUB_MARKING (supported | unsupported: the worker's
// mark-test-account command), STUB_BOARD (usual | full: ten winners of other runs out-earn every player of this one —
// staging's ranking late in a self-test, production's on any day), STUB_BET_MS (a round's betting, scaled down: 16 s for
// 50), STUB_PAY_MS and STUB_SHAKE_MS (the paying time and the shake before a reveal: the real 15 s and 6 s).
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import vm from 'node:vm';
import { rakeOf, resolveRound } from '../taixiu-rules.mjs';
import { msgpackCodec } from './msgpack.mjs';
import { clientModel } from './taixiu-client.mjs';

export const STUB_ORIGIN = 'http://taixiu.stub.invalid';
const SIGNUP_GRANT = 10_000_000;
const BET_MS = Number(process.env.STUB_BET_MS || 16_000);
// The paying time and the shake are the real ones (E3: 15 s; the client's 6 s): what the scenarios do between a reveal
// and the next session — a tab away, a settlement waited for — is timed against them.
const PAY_MS = Number(process.env.STUB_PAY_MS || 15_000);
const SHAKE_MS = Number(process.env.STUB_SHAKE_MS || 6_000);
// The server settles 9 s after the close (RoundDriver.SettleDelay: the client's shake and RevealMargin's 3 s — a page short
// of CPU reveals up to a second late; with the half second the margin was first, a balance moved 0.7 s before a reveal on
// staging, 2026-10-10). settle-early (deploy/scripts/taixiu-server-self-test.sh): 3 s after the close, half-way through
// the shake.
const SETTLE_AFTER_MS = process.env.STUB_SERVER_MUTATION === 'settle-early' ? 3_000 : SHAKE_MS + 3_000;
const RESULT_TEXT_MS = 4_800;                      // "+N" on the window: 0.5 + 4 + 0.3 s (TaiXiuGameView.showResultText)
const PUSH_AFTER_MS = 150;                         // a balance pushed after its transaction (outbox, bus, socket)
const RANKING_FRESH_MS = 3_000;                    // MiniGameRanking.Freshness, scaled down
const SERVER_MUTATION = process.env.STUB_SERVER_MUTATION || 'none';
const HOOK_MUTATION = process.env.MUTATION || 'none';
const codec = msgpackCodec();
// E8 (TaiXiuMessages).
const CLOSED = 'Đã hết thời gian đặt cược.';
const OTHER_SIDE = 'Mỗi phiên chỉ được đặt một cửa.';
const NO_FUNDS = 'Số dư không đủ.';
const BUSY = 'Hệ thống đang bận, vui lòng thử lại.';

const businessDay = (ms) => new Date(ms + 7 * 3_600_000).toISOString().slice(0, 10);   // Asia/Ho_Chi_Minh, no DST

// ---- the server ---------------------------------------------------------------------------------------------------------
class World {
  constructor() {
    this.players = new Map();
    this.sockets = new Set();
    this.rounds = [];
    this.chat = [];
    this.betId = 0;
    this.ranking = null;
    // An upgrade run starts on a server of before Tài Xỉu: it serves the lobby alone, until it is rolled out.
    this.servesTaiXiu = process.env.SCENARIO !== 'upgrade';
    this.timer = setInterval(() => this.tick(), 20);
  }

  stop() { clearInterval(this.timer); }

  get round() { return this.rounds[this.rounds.length - 1] ?? null; }

  // -- identity (REST) --
  rest(method, url, body) {
    if (url.pathname === '/id' && method === 'POST') {
      if (body.command === 'register') {
        if (this.players.has(body.username)) return { status: 200, json: { status: 1, data: { message: 'Tên đăng nhập đã tồn tại.' } } };
        const player = { id: this.players.size + 1, username: body.username, displayName: body.displayName, balance: SIGNUP_GRANT,
          refreshToken: crypto.randomBytes(8).toString('hex'), marked: false };
        this.players.set(player.username, player);
        return { status: 200, json: this.loggedIn(player) };
      }
      if (body.command === 'loginToken') {
        const player = [...this.players.values()].find((p) => p.refreshToken === body.refreshToken);
        return { status: 200, json: player ? this.loggedIn(player) : { status: 401, data: { message: 'Phiên đăng nhập đã hết hạn.' } } };
      }
    }
    if (url.pathname === '/gw' && url.searchParams.get('command') === 'fetch-mini-game-ranking') {
      return { status: 200, json: { status: 0, data: { topAssets: [{ topUsers: this.topWinners() }] } } };
    }
    return { status: 404, json: { status: 404 } };
  }

  loggedIn(player) {
    return { status: 0, data: { signature: `sig:${player.username}`, refreshToken: player.refreshToken, info: { username: player.username, displayName: player.displayName } } };
  }

  // The day's net winners, ten at most, test accounts left out; read at most once every RANKING_FRESH_MS.
  topWinners() {
    const now = Date.now();
    if (this.ranking === null || now - this.ranking.at >= RANKING_FRESH_MS) {
      const today = businessDay(now);
      const others = process.env.STUB_BOARD === 'full'
        ? Array.from({ length: 10 }, (_, i) => ({ displayName: `e2ex9${String(i).padStart(8, '0')}`, total: 5_000_000 + i })) : [];
      const top = [...others, ...[...this.players.values()].filter((p) => !p.marked).map((p) => ({
        displayName: p.displayName,
        total: this.rounds.filter((r) => r.status === 3 && businessDay(r.settledAt) === today && r.positions.has(p.id))
          .reduce((sum, r) => sum + r.positions.get(p.id).refund + r.positions.get(p.id).payout - r.positions.get(p.id).stake, 0),
      }))].filter((row) => row.total > 0).sort((x, y) => y.total - x.total).slice(0, 10);
      this.ranking = { at: now, top };
    }
    return this.ranking.top;
  }

  // -- sockets --
  open(socket) {
    socket.player = null;
    socket.watching = false;
    socket.budget = { tokens: 5, at: Date.now() };
    this.sockets.add(socket);
  }

  closed(socket) { this.sockets.delete(socket); }

  lobbies(player) { return [...this.sockets].filter((s) => s.lobby && s.player === player); }

  watchers() { return [...this.sockets].filter((s) => !s.lobby && s.player !== null && s.watching); }

  pushBalance(player) {
    setTimeout(() => {
      for (const socket of this.lobbies(player)) socket.send([5, { cmd: 310, As: { gold: player.balance } }]);
    }, PUSH_AFTER_MS);
  }

  frame(socket, frame) {
    if (frame[0] === 1) {
      const signature = frame[4]?.signature ?? '';
      const player = this.players.get(String(signature).replace(/^sig:/, '')) ?? null;
      if (player === null) { socket.send([1, false, 0, '', '', 'Phiên đăng nhập đã hết hạn.']); return; }
      socket.player = player;
      socket.watching = false;
      socket.send([1, true]);
      if (socket.lobby) socket.send([5, { cmd: 100, As: { gold: player.balance }, dn: player.displayName }]);
      return;
    }
    if (frame[0] !== 6 || socket.player === null) return;
    const body = frame[3] ?? {};
    if (socket.lobby) {
      if (body.cmd === 310) socket.send([5, { cmd: 310, As: { gold: socket.player.balance } }]);
      return;
    }
    if (frame[2] !== 'taixiuPlugin' || !this.servesTaiXiu) return;
    if (body.cmd === 1005) {
      socket.watching = true;
      const snapshot = this.snapshot(socket.player);
      if (snapshot !== null) socket.send(snapshot);
    } else if (body.cmd === 1000) {
      socket.send(this.bet(socket.player, body));
    } else if (body.cmd === 1007) {
      const round = this.withinBudget(socket) ? this.rounds.find((r) => r.sid === Number(body.sid) && (r.status === 2 || r.status === 3)) : null;
      socket.send(round
        ? [5, { cmd: 1007, ended: true, sid: round.sid, d1: round.dice[0], d2: round.dice[1], d3: round.dice[2], st: round.opensAt,
          bs: round.bets.map((b) => ({ rf: b.refund, b: b.amount, dn: this.byId(b.player).displayName, eid: b.side, crt: b.placedAt })) }]
        : [5, { cmd: 1007, ended: false }]);
    } else if (body.cmd === 1009) {
      const items = this.withinBudget(socket)
        ? this.rounds.filter((r) => r.status === 3 && r.positions.has(socket.player.id)).reverse().map((r) => {
          const p = r.positions.get(socket.player.id);
          return { sid: r.sid, eid: p.side, d1: r.dice[0], d2: r.dice[1], d3: r.dice[2], b: p.stake, rf: p.refund, po: p.payout, crt: p.placedAt };
        })
        : [];
      socket.send([5, { cmd: 1009, aid: 1, items }]);
    } else if (body.cmd === 1011 && typeof body.mgs === 'string' && body.mgs.trim() !== '') {
      const line = { fu: socket.player.displayName, mgs: body.mgs };
      this.chat.push(line);
      for (const watcher of this.watchers()) watcher.send([5, { cmd: 1011, ...line }]);
    }
  }

  byId(id) { return [...this.players.values()].find((p) => p.id === id); }

  // The session detail and the bet history share a budget: five at once, then one a second (TaiXiuCommands.Queries).
  withinBudget(socket) {
    const now = Date.now();
    socket.budget.tokens = Math.min(5, socket.budget.tokens + (now - socket.budget.at) / 1000);
    socket.budget.at = now;
    if (socket.budget.tokens < 1) return false;
    socket.budget.tokens -= 1;
    return true;
  }

  // -- a bet: taken with its money, or refused with the owner's words --
  bet(player, body) {
    const refuse = (mgs) => [5, { cmd: 1, mgs }];
    const round = this.round;
    const side = Number(body.eid);
    const amount = Number(body.b);
    if (round === null || round.status !== 1 || Date.now() >= round.closesAt || round.sid !== Number(body.sid)) return refuse(CLOSED);
    if (!Number.isSafeInteger(amount) || amount < 1 || (side !== 1 && side !== 2) || Number(body.aid) !== 1) return refuse('Bet không hợp lệ!');
    const position = round.positions.get(player.id);
    if (position && position.side !== side) return refuse(OTHER_SIDE);
    if (amount < 1000) return refuse('Mức cược tối thiểu là 1.000.');
    if (player.balance < amount) return refuse(NO_FUNDS);
    player.balance -= amount;
    round.escrowAccounts = 1;
    round.escrow += amount;
    round.bets.push({ id: ++this.betId, player: player.id, side, amount, refund: null, placedAt: Date.now() });
    if (position) position.stake += amount;
    else round.positions.set(player.id, { side, stake: amount, refund: null, payout: null, rake: null, placedAt: Date.now() });
    this.pushBalance(player);
    const totals = this.totals(round);
    const mine = side === 1 ? totals.tai : totals.xiu;
    return [5, { cmd: 1000, aid: 1, eid: side, tB: round.positions.get(player.id).stake, tEB: mine.stake, tU: mine.players }];
  }

  totals(round) {
    const of = (side) => {
      const positions = [...round.positions.values()].filter((p) => p.side === side);
      return { stake: positions.reduce((sum, p) => sum + p.stake, 0), players: positions.length };
    };
    return { tai: of(1), xiu: of(2) };
  }

  info(round, player) {
    const totals = this.totals(round);
    const settled = round.status === 2 || round.status === 3;
    const stake = (side) => (settled ? round.matched : side.stake);
    const info = { aid: 1, B: { tB: stake(totals.tai), tU: totals.tai.players }, S: { tB: stake(totals.xiu), tU: totals.xiu.players } };
    const own = player ? round.positions.get(player.id) : null;
    if (own) info.b = { eid: own.side, v: settled ? own.stake - own.refund : own.stake };
    return [info];
  }

  // docs/HOP-DONG-TAI-XIU.md §3.1.
  snapshot(player) {
    const round = this.round;
    if (round === null) return null;
    const now = Date.now();
    let phase = 1;
    let remaining = 0;
    if (round.status === 1 && now < round.closesAt) {
      phase = 2;
      remaining = Math.min(round.closesAt - now, BET_MS);
    } else if (round.status === 2 || round.status === 3) {
      phase = 3;
      remaining = Math.min(Math.max(round.closedAt + PAY_MS - now, 0), PAY_MS);
    }
    return [5, { cmd: 1005, sid: round.sid, gS: phase, rmT: Math.floor(remaining), tFB: BET_MS, tFP: PAY_MS,
      htr: this.rounds.filter((r) => r.status === 2 || r.status === 3).slice(-100).map((r) => ({ sid: r.sid, d1: r.dice[0], d2: r.dice[1], d3: r.dice[2] })),
      gi: this.info(round, player), cH: this.chat.slice(-15) }];
  }

  // -- the driver and the narrator --
  tick() {
    if (!this.servesTaiXiu) return;
    const now = Date.now();
    const round = this.round;
    if (round === null || (round.status === 3 && now >= round.closedAt + PAY_MS)) this.openRound(now);
    else if (round.status === 1 && now >= round.closesAt) this.closeRound(round, now);
    else if (round.status === 2 && now >= round.closedAt + SETTLE_AFTER_MS) this.settleRound(round, now);
    else if (round.status === 1 && now - round.toldAt >= 1000) {
      // 1008: at most once a second, when the totals moved.
      const totals = JSON.stringify(this.totals(round));
      if (totals !== round.told) {
        round.told = totals;
        round.toldAt = now;
        for (const watcher of this.watchers()) watcher.send([5, { cmd: 1008, gi: this.info(round, null) }]);
      }
    }
  }

  openRound(now) {
    const round = { id: this.rounds.length + 1, sid: (this.round?.sid ?? 0) + 1, status: 1, opensAt: now, closesAt: now + BET_MS, closedAt: null, settledAt: null,
      rakeBp: SERVER_MUTATION === 'rake-rate' ? 400 : 200, dice: [null, null, null], matched: null, bets: [], positions: new Map(),
      escrowAccounts: 0, escrow: 0, rakeBooked: 0, told: null, toldAt: now };
    round.told = JSON.stringify(this.totals(round));
    this.rounds.push(round);
    // A 1002, and the zero totals that come with it (docs/HOP-DONG-TAI-XIU.md §3.2).
    for (const watcher of this.watchers()) {
      watcher.send([5, { cmd: 1002, sid: round.sid }]);
      watcher.send([5, { cmd: 1008, gi: this.info(round, null) }]);
    }
  }

  closeRound(round, now) {
    round.dice = [crypto.randomInt(1, 7), crypto.randomInt(1, 7), crypto.randomInt(1, 7)];
    const outcome = resolveRound(round.bets, round.dice, round.rakeBp);
    for (const bet of round.bets) bet.refund = outcome.refundOf.get(bet.id);
    for (const [id, position] of round.positions) {
      const p = outcome.players.get(id);
      let { payout, rake } = p;
      // What a server that is wrong does (deploy/scripts/taixiu-server-self-test.sh): its numbers still add up.
      if (SERVER_MUTATION === 'pay-the-loser') {
        rake = p.side === outcome.winner ? 0 : rakeOf(p.matched, round.rakeBp);
        payout = p.side === outcome.winner ? 0 : 2 * p.matched - rake;
      } else if (SERVER_MUTATION === 'rake-doubled' && p.side === outcome.winner) {
        rake = rakeOf(p.matched, round.rakeBp * 2);
        payout = 2 * p.matched - rake;
      }
      Object.assign(position, { refund: p.refund, payout, rake });
    }
    round.matched = outcome.matched;
    round.status = 2;
    round.closedAt = now;
    // The money of each (1004), then the dice (1003).
    for (const watcher of this.watchers()) {
      const p = round.positions.get(watcher.player.id);
      watcher.send([5, p ? { cmd: 1004, G: 0, GX: p.refund + p.payout, gR: p.refund, gB: p.stake, gBB: round.matched } : { cmd: 1004, gBB: round.matched }]);
      watcher.send([5, { cmd: 1003, d1: round.dice[0], d2: round.dice[1], d3: round.dice[2] }]);
    }
  }

  settleRound(round, now) {
    for (const [id, position] of round.positions) {
      const player = this.byId(id);
      player.balance += position.refund + position.payout;
      round.rakeBooked += position.rake;
      this.pushBalance(player);
    }
    round.escrow = 0;
    round.status = 3;
    round.settledAt = now;
  }

  // The rollout of an upgrade run: the new server serves Tài Xỉu, and the gamehost changed colour — its sockets closed
  // with 1012, for the client to open again.
  rollOut() {
    this.servesTaiXiu = true;
    for (const socket of [...this.sockets]) socket.drop(1012);
  }

  // -- the host's hooks (e2e/run.sh), answered from this server's state --
  hook(request) {
    if (request.op === 'taixiu-round') {
      const round = this.rounds.find((r) => r.sid === Number(request.sid));
      if (!round) return { ok: false, error: 'no such session' };
      // What a hook mutation makes the host SAY of the database (e2e/run.sh hook_taixiu_round).
      const missing = HOOK_MUTATION === 'hook-escrow-missing' || (HOOK_MUTATION === 'hook-escrow-missing-settled' && round.status === 3);
      const named = (id) => ({ player: id, username: this.byId(id).username, displayName: this.byId(id).displayName });
      const totals = this.totals(round);
      return {
        ok: true, sid: round.sid, status: round.status, matched: round.matched, dice: round.dice,
        rakeBp: round.rakeBp + (HOOK_MUTATION === 'hook-rake-bp' ? 200 : 0), minStake: 1000, betMs: BET_MS, payMs: PAY_MS,
        settledDay: round.settledAt === null ? null : businessDay(round.settledAt), today: businessDay(Date.now()),
        escrowAccounts: missing ? 0 : round.escrowAccounts, escrow: missing || round.escrowAccounts === 0 ? null : round.escrow, rakeBooked: round.rakeBooked,
        sides: Object.fromEntries(Object.entries(totals).filter(([, side]) => side.players > 0)),
        bets: round.bets.map((b) => ({ id: b.id, ...named(b.player), side: b.side, amount: b.amount, refund: b.refund })),
        positions: [...round.positions].map(([id, p]) => ({ ...named(id), side: p.side, stake: p.stake, refund: p.refund,
          payout: HOOK_MUTATION === 'hook-payout-off' && p.payout > 0 ? p.payout + 1 : p.payout, rake: p.rake })),
      };
    }
    if (request.op === 'taixiu-balances') {
      return { ok: true, balances: Object.fromEntries((request.usernames ?? []).filter((u) => this.players.has(u)).map((u) => [u, this.players.get(u).balance])) };
    }
    if (request.op === 'mark-test-account') {
      const player = this.players.get(request.username);
      if (!player) return { ok: false, error: 'not a player of the harness' };
      if (HOOK_MUTATION === 'hook-mark-noop') return { ok: true, marked: false, selfTest: 'nothing was marked' };
      if (HOOK_MUTATION === 'rank-lists-own') return { ok: true, marked: true, selfTest: 'stood in for: nothing was marked' };
      if (process.env.STUB_MARKING === 'unsupported') return { ok: false, error: 'not supported' };
      player.marked = true;
      return { ok: true, marked: true };
    }
    if (request.op === 'upgrade-rollout') {
      if (process.env.SCENARIO !== 'upgrade') return { ok: false, error: 'not an upgrade run (stage.sh --upgrade-from)' };
      this.rollOut();
      return { ok: true, switched: true };
    }
    return { ok: false, error: 'unknown operation' };
  }
}

// The hooks, as e2e/run.sh serves them: <artifacts>/hooks/<id>.request answered by <id>.done, written whole.
function serveHooks(world, dir) {
  let busy = false;
  return setInterval(async () => {
    if (busy) return;
    busy = true;
    try {
      const names = await fs.readdir(dir).catch(() => []);
      for (const name of names.filter((n) => n.endsWith('.request'))) {
        const id = path.join(dir, name.slice(0, -'.request'.length));
        const request = JSON.parse(await fs.readFile(`${id}.request`, 'utf8'));
        await fs.writeFile(`${id}.tmp`, `${JSON.stringify(world.hook(request))}\n`);
        await fs.rename(`${id}.tmp`, `${id}.done`);
        await fs.rm(`${id}.request`);
      }
    } finally {
      busy = false;
    }
  }, 50);
}

// ---- the browser: Playwright's surface, as far as taixiu-flow.mjs uses it ------------------------------------------------
// What every page defines before its scripts: the socket and the event the client is written against, in the page's realm.
const PAGE_PLATFORM = `
window.MessageEvent = class MessageEvent { constructor(type, init) { this.type = type; this.data = init ? init.data : undefined; } };
window.WebSocket = class WebSocket {
  static CONNECTING = 0; static OPEN = 1; static CLOSING = 2; static CLOSED = 3;
  constructor(url) {
    this.url = String(url);
    this.readyState = 0;
    this.binaryType = 'blob';
    this.onopen = null;
    this.onclose = null;
    this.onerror = null;
    this.__handler = null;
    this.__id = __host.socketOpen(this.url, (type, payload) => this.__event(type, payload));
  }
  get onmessage() { return this.__handler; }
  set onmessage(handler) { this.__handler = handler; }
  send(data) { if (this.readyState === 1) __host.socketSend(this.__id, typeof data === 'string' ? data : Array.from(new Uint8Array(data))); }
  close() { if (this.readyState < 2) { this.readyState = 3; __host.socketClose(this.__id); } }
  __event(type, payload) {
    if (type === 'open') { this.readyState = 1; if (this.onopen) this.onopen({}); }
    else if (type === 'message') { if (this.__handler) this.__handler.call(this, new MessageEvent('message', { data: typeof payload === 'string' ? payload : new Uint8Array(payload).buffer })); }
    else if (type === 'close' && this.readyState !== 3) { this.readyState = 3; if (this.onclose) this.onclose.call(this, { code: payload }); }
  }
};
window.__stubCodec = (${msgpackCodec.toString()})();
`;
// A 1 × 1 PNG: what a screenshot of a model is worth.
const PIXEL = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==', 'base64');

class Emitter {
  constructor() { this.handlers = {}; }
  on(type, handler) { (this.handlers[type] = this.handlers[type] || []).push(handler); }
  emit(type, value) { for (const handler of this.handlers[type] || []) handler(value); }
}

class Page extends Emitter {
  constructor(context) {
    super();
    this.context = context;
    this.session = new Map();
    this.timers = new Set();
    this.sockets = new Map();
    this.realm = null;
    this.url = null;
  }

  async goto(url) {
    this.url = String(url);
    this.load();
  }

  async reload() { this.load(); }

  unload() {
    for (const timer of this.timers) clearTimeout(timer);
    this.timers.clear();
    for (const socket of this.sockets.values()) socket.end();
    this.sockets.clear();
  }

  // A fresh realm: the platform, the harness's init scripts in the order they were added, then the client.
  load() {
    this.unload();
    const page = this;
    const world = this.context.browser.world;
    const guarded = (fn) => (...args) => {
      try {
        return fn(...args);
      } catch (error) {
        page.context.emit('weberror', { error: () => error });
        return undefined;
      }
    };
    const storage = (map) => ({ getItem: (key) => (map.has(key) ? map.get(key) : null), setItem: (key, value) => { map.set(key, String(value)); }, removeItem: (key) => { map.delete(key); } });
    const location = new URL(this.url);
    const json = location.searchParams.get('useWSJson') === 'true';
    let socketId = 0;
    const sandbox = {
      console,
      URL,
      performance: { now: () => performance.now() },
      location: { href: location.href, origin: location.origin, host: location.host, pathname: location.pathname },
      localStorage: storage(this.context.storage),
      sessionStorage: storage(this.session),
      setTimeout: (fn, ms) => { const t = setTimeout(guarded(() => { page.timers.delete(t); fn(); }), ms); page.timers.add(t); return t; },
      setInterval: (fn, ms) => { const t = setInterval(guarded(fn), ms); page.timers.add(t); return t; },
      clearTimeout: (t) => { clearTimeout(t); page.timers.delete(t); },
      clearInterval: (t) => { clearInterval(t); page.timers.delete(t); },
      __host: {
        // A REST call of the page: through the routes the harness set, then the server; seen by the context either way.
        http: async (method, target, body) => {
          const url = new URL(target, location.origin);
          page.context.emit('request', { url: () => url.href });
          const fetched = () => world.rest(method, url, body);
          let answer = null;
          for (const route of page.context.routes) {
            if (!route.matches(url)) continue;
            await route.handler({
              fetch: async () => { const response = fetched(); return { json: async () => structuredClone(response.json), status: () => response.status, raw: response }; },
              fulfill: async ({ response, json: changed, status, body: text }) => {
                answer = { status: status ?? response?.raw?.status ?? 200, json: changed ?? response?.raw?.json ?? null, text };
              },
            });
            break;
          }
          if (answer === null) answer = fetched();
          await new Promise((resolve) => setTimeout(resolve, 5));
          page.context.emit('response', { url: () => url.href, status: () => answer.status });
          return { status: answer.status, text: answer.text ?? JSON.stringify(answer.json) };
        },
        socketOpen: (target, onEvent) => {
          const url = new URL(target);
          const id = ++socketId;
          const wire = new Emitter();
          const event = guarded(onEvent);
          const socket = {
            lobby: url.pathname.startsWith('/ws/cardgame'),
            open: true,
            // The server's frame: on the wire first — where Playwright sees it — then handed to the page.
            send(frame) {
              if (!socket.open) return;
              const payload = json ? JSON.stringify(frame) : Buffer.from(codec.encode(frame));
              setTimeout(() => {
                if (!socket.open) return;
                wire.emit('framereceived', { payload });
                event('message', json ? payload : [...payload]);
              }, 2);
            },
            drop(code) {
              if (!socket.open) return;
              socket.end();
              event('close', code);
            },
            end() {
              socket.open = false;
              world.closed(socket);
            },
          };
          page.sockets.set(id, socket);
          world.open(socket);
          page.emit('websocket', { url: () => url.href, on: (type, handler) => wire.on(type, handler) });
          const opened = setTimeout(() => { page.timers.delete(opened); if (socket.open) event('open'); }, 5);
          page.timers.add(opened);
          socket.wire = wire;
          return id;
        },
        socketSend: (id, data) => {
          const socket = page.sockets.get(id);
          if (!socket || !socket.open) return;
          const payload = typeof data === 'string' ? data : Buffer.from(data);
          socket.wire.emit('framesent', { payload });
          const frame = typeof payload === 'string' ? JSON.parse(payload) : codec.decode([...payload]);
          setTimeout(() => { if (socket.open) world.frame(socket, frame); }, 2);
        },
        socketClose: (id) => {
          const socket = page.sockets.get(id);
          if (socket) socket.end();
        },
      },
    };
    sandbox.window = sandbox;
    this.realm = vm.createContext(sandbox);
    vm.runInContext(PAGE_PLATFORM, this.realm);
    for (const script of this.context.initScripts) vm.runInContext(script, this.realm);
    const boot = { codec: json ? 'json' : 'msgpack', wsOrigin: location.origin.replace(/^http/, 'ws'), shakeMs: SHAKE_MS, resultTextMs: RESULT_TEXT_MS };
    vm.runInContext(`(${clientModel.toString()})(${JSON.stringify(boot)})`, this.realm);
  }

  // As Playwright does: the function goes over by its source, its argument and its answer as JSON.
  async evaluate(fn, arg) {
    let value = vm.runInContext(`(${fn.toString()})(${arg === undefined ? '' : JSON.stringify(arg)})`, this.realm);
    if (value && typeof value.then === 'function') value = await value;
    return value === undefined ? undefined : JSON.parse(JSON.stringify(value));
  }

  async waitForFunction(fn, arg, { timeout, polling }) {
    const until = Date.now() + timeout;
    for (;;) {
      // A predicate that throws rejects the wait, as Playwright's does: the harness must not lean on a retry.
      if (await this.evaluate(fn, arg === null ? undefined : arg)) return;
      if (Date.now() >= until) throw new Error(`Timeout ${timeout}ms exceeded`);
      await new Promise((resolve) => setTimeout(resolve, polling));
    }
  }

  async screenshot({ path: file }) { await fs.writeFile(file, PIXEL); }
}

class Context extends Emitter {
  constructor(browser) {
    super();
    this.browser = browser;
    this.storage = new Map();
    this.initScripts = [];
    this.routes = [];
    this.pages = [];
  }

  async addInitScript(script, arg) {
    this.initScripts.push(typeof script === 'string' ? script : `(${script.toString()})(${arg === undefined ? '' : JSON.stringify(arg)})`);
  }

  async route(matches, handler) { this.routes.push({ matches, handler }); }

  async newPage() {
    const page = new Page(this);
    this.pages.push(page);
    this.emit('page', page);
    return page;
  }
}

class Browser {
  constructor() {
    if (!process.env.E2E_ARTIFACTS_DIR) throw new Error('the stub answers the host hooks in E2E_ARTIFACTS_DIR: set it');
    this.world = new World();
    this.contexts = [];
    this.hooks = serveHooks(this.world, path.join(process.env.E2E_ARTIFACTS_DIR, 'hooks'));
  }

  async newContext() {
    const context = new Context(this);
    this.contexts.push(context);
    return context;
  }

  async close() {
    for (const context of this.contexts) for (const page of context.pages) page.unload();
    this.world.stop();
    clearInterval(this.hooks);
  }
}

export const chromium = { launch: async () => new Browser() };
