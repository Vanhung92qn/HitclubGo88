// A stand-in for the game host at a Blackjack table, for the REAL client (e2e/probes-blackjack): the lobby commands that lead
// to a table, the room frames and the round's frames, in both codecs, shaped as backend BlackjackFrames.cs writes them and
// from the client's own parsers (docs/HOP-DONG-BLACKJACK.md; abbreviations as there).
//
// It exists for the CLIENT's benefit only: the probe decides every card and every amount. It is NOT a design of the server:
// no rules, no money but a number per seat, one table. The dealer's hole card reaches a page only in a 1012 (§8).
// Same shape as e2e/stub/poker-world.mjs, kept apart so that neither game's probes reach into the other's world.
import { startClientFront } from './client-front.mjs';

export const BLACKJACK = 13;                    // Define.ts BLACK_JACK
export const DEALER = '0';                      // backend BlackjackWire.DealerUid
const TURN_MS = 15_000;                         // backend BlackjackClock.Turn
const BETTING_MS = 10_000;                      // backend BlackjackClock.Betting

// MauBinh_CardLib.ts:46-52: code = (face - 1) * 4 + suit, A = face 1.
export const card = (face, suit = 0) => (face - 1) * 4 + suit;

const avatarOf = (id) => `/rs/static/avatar/avatar_${String((Math.abs(id) % 20) + 1).padStart(2, '0')}.png`;

// ---- what the server sends: backend BlackjackFrames.cs, field for field ------------------------------------------------
export const frames = {
  logInAccepted: () => [1, true],
  pong: (id) => [6, id],
  loggedOut: (reason = 0) => [2, true, reason],
  userInfo: (player, lr) => [5, { cmd: 100, As: { gold: player.gold, safe: player.safe }, id: player.id, dn: player.displayName, uid: String(player.id), ph: '',
    a: avatarOf(player.id), vba: 0, ...(lr ? { lr } : {}) }],
  news: () => [5, { cmd: 104, ur: 0, bcm: [], na: 0 }],
  money: (player) => [5, { cmd: 310, As: { gold: player.gold, safe: player.safe } }],
  tableList: (rows) => [5, { cmd: 300, rs: rows }],
  tableRow: (table) => ({ inc: 0, gid: BLACKJACK, rid: table.rid, b: table.stake, sid: table.slot, Mu: table.seats, uC: table.players.length, mM: table.least, mMBI: 0, MMBI: 0 }),
  room: (cmd, table) => [5, { cmd, ri: { rid: table.rid, sid: table.slot, gid: BLACKJACK, b: table.stake, Mu: table.seats } }],
  noRoom: (cmd, mgs) => [5, { cmd, mgs }],
  error: (mgs) => [5, { cmd: 1, mgs }],
  joined: (rid) => [3, true, 0, rid, ''],
  joinRefused: (message) => [3, false, 0, 0, message],
  left: (message = '', reason = 0) => [4, true, 0, 0, reason, message],
  satDown: (seat) => [5, { cmd: 200, t: 1, p: { C: false, a: seat.avatar, m: seat.gold, sit: seat.sit, dn: seat.dn, uid: seat.uid, pid: 0, r: false, As: {}, id: seat.id } }],
  gone: (uid) => [5, { cmd: 200, t: 2, p: { uid } }],
  bettingOpened: (ms) => [5, { cmd: 1000, tfb: ms }],
  bet: (uid, total, gold) => [5, { cmd: 1001, uid, tb: total, m: gold }],
  pair: (uid, target, onTarget, gold, amount) => [5, { cmd: 1002, uid, tar: { uid: target, tbP: onTarget }, m: gold, b: amount }],
  dealt: (up, entries, checkingMs = 7_000) => [5, { cmd: 1003, ps: [{ uid: DEALER, hand: { cs: [up] } }, ...entries], tfch: checkingMs }],
  turn: (last, uid) => [5, { cmd: 1004, ...(last ? { fP: last } : {}), tP: { uid } }],
  evenMoney: (uid, gold, won) => [5, { cmd: 1005, uid, m: gold, mX: won }],
  insurance: (uid, cost, gold) => [5, { cmd: 1006, uid, insrc: cost, m: gold }],
  surrendered: (uid, returned, net, gold) => [5, { cmd: 1007, uid, pS: 8, mX: returned, dpa: net, pr: -1, m: gold }],
  hit: (entry) => [5, { cmd: 1008, ...entry }],
  stoodFirstHand: (uid) => [5, { cmd: 1009, uid, pS: 3 }],
  split: (entry) => [5, { cmd: 1010, ...entry }],
  doubled: (entry) => [5, { cmd: 1011, ...entry }],
  finished: (dealer, entries, last) => [5, { cmd: 1012, ps: [{ uid: DEALER, hand: { cs: dealer } }, ...entries], fP: last ?? {} }],
  dismissed: (message) => [5, { cmd: 7, message, t: 3 }],
};

// ---- one table -----------------------------------------------------------------------------------------------------------
// A seat: {uid, id, dn, sit, gold, avatar, bound}; in a round also {bet, hand, second, insurance, pairs: [{uid, m}], state, exit}.
export class Table {
  constructor({ rid = 2_100_130_000, slot = 1, stake = 1000, seats = 5 } = {}) {
    Object.assign(this, { rid, slot, stake, seats, least: 10 * stake, most: 100 * stake, gid: BLACKJACK });
    this.players = [];
    this.phase = 1;                // gS: 1 waiting, 4 betting, 5 checking, 6 playing, 7 finished (BFS:37-42)
    this.clockEndsAt = null;
    this.up = null;                // the dealer's up card once dealt: never the hole card
    this.turn = null;
  }

  seat(uid) { return this.players.find((p) => p.uid === uid) ?? null; }

  sit({ uid, dn, gold = 1_000_000, id = 0 }) {
    const taken = new Set(this.players.map((p) => p.sit));
    let sit = 0;
    while (taken.has(sit)) sit += 1;
    if (sit >= this.seats) throw new Error(`the table has ${this.seats} seats, all taken`);
    const seat = { uid, id: id || 900 + sit, dn, sit, gold, avatar: avatarOf(id || sit + 1), bound: null, ...Table.clean() };
    this.players.push(seat);
    return seat;
  }

  static clean() { return { bet: 0, hand: null, second: null, insurance: 0, pairs: [], state: 0, exit: false }; }

  // What a socket is shown as it comes: backend BlackjackNarration.Snapshot — the 202 and, while bets are taken, the 1000 and the bets (Q10).
  snapshotFrames(forUid) {
    const left = this.clockEndsAt === null ? 0 : Math.max(0, this.clockEndsAt - Date.now());
    const me = this.seat(forUid);
    const row = (p) => {
      const inRound = p.bet > 0 && !p.exit;
      return {
        C: false, m: p.gold, pS: p.uid === this.turn ? 1 : p.state, sit: p.sit, dn: p.dn, uid: p.uid, r: inRound, pi: inRound, pid: 0, As: {}, a: p.avatar, id: p.id,
        ...(p.hand ? { hand: p.hand } : p.bet > 0 ? { hand: { cs: [], bH: p.bet, iSt: false } } : {}),
        ...(p.second ? { '2hand': p.second } : {}),
        ...(p.insurance > 0 ? { insrc: p.insurance } : {}),
        ...(p.pairs.length > 0 ? { bpes: p.pairs } : {}),
      };
    };
    const body = { cmd: 202, b: this.stake, gS: this.phase, rmT: left, aid: 1, Mu: this.seats, MB: this.most, tft: TURN_MS,
      ps: [...(this.up === null ? [] : [{ C: true, uid: DEALER, hand: { cs: [this.up] } }]), ...this.players.map(row)],
      ...(me && me.bet > 0 && !me.exit ? { re: 1 } : {}) };
    const shown = [[5, body]];
    if (this.phase === 4 && left >= 500) {
      shown.push(frames.bettingOpened(left));
      for (const p of this.players) if (p.bet > 0) shown.push(frames.bet(p.uid, p.bet, p.gold));
      for (const p of this.players) {
        for (const pair of p.pairs) {
          const onTarget = this.players.reduce((sum, o) => sum + o.pairs.filter((x) => x.uid === pair.uid).reduce((s, x) => s + x.m, 0), 0);
          shown.push(frames.pair(p.uid, pair.uid, onTarget, p.gold, pair.m));
        }
      }
    }
    return shown;
  }
}

// ---- the world -----------------------------------------------------------------------------------------------------------
export class World {
  constructor() {
    this.front = null;
    this.table = new Table();
    this.zones = new Set();
    this.waiting = [];
    this.script = {};
    // A 1001 / 1002 of a seat while bets are taken: its total grows, told to the table. A probe turns it off to answer itself.
    this.auto = { bets: true, quietMs: 600 };
  }

  // ---- the front's side ----
  tableServers() { return [1, 2]; }

  slotOf(pathname) {
    const m = /^\/ws\/cardgame(?:-s(\d))?(?:-json)?$/.exec(pathname);
    return m ? Number(m[1] ?? 0) : null;
  }

  socketOpening() { return 'serve'; }

  socketOpened(connection) {
    const slot = this.slotOf(connection.path);
    connection.mini = slot === null;
    connection.slot = slot ?? 0;
    connection.player = null;
    connection.onFrame = (frame) => this.frame(connection, frame);
    connection.onClosed = () => this.socketClosed(connection);
    if (!connection.mini) this.zones.add(connection);
  }

  socketClosed(connection) {
    this.zones.delete(connection);
    for (const seat of this.table.players) if (seat.bound === connection) seat.bound = null;
    this.check();
  }

  // ---- what the client sent ----
  frame(connection, frame) {
    const type = frame[0];
    if (type === 7) {
      connection.send(frames.pong(frame[2] ?? 0));
      this.check();
      return;
    }
    if (connection.mini) {
      if (type === 1) connection.send(frames.logInAccepted());
      if (type === 2) connection.send(frames.loggedOut());
      return;
    }
    if (type === 1) this.logIn(connection, frame);
    else if (type === 2) {
      connection.player = null;
      connection.send(frames.loggedOut());
    } else if (connection.player !== null) {
      if (type === 6) this.lobbyCommand(connection, frame[3] ?? {});
      else if (type === 3) this.joinRoom(connection, frame[2]);
      else if (type === 4) this.leaveRoom(connection);
      else if (type === 5) this.roomCommand(connection, frame[3] ?? {});
    }
    this.check();
  }

  seatOf(connection) { return connection.player ? this.table.seat(String(connection.player.id)) : null; }

  logIn(connection, frame) {
    const login = this.front.identity.bySignature(frame[4]?.signature);
    if (!login) {
      connection.send([1, false, 0, '', '', 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.']);
      return;
    }
    connection.player = login.player;
    connection.send(frames.logInAccepted());
    const seated = this.seatOf(connection);
    connection.send(frames.userInfo(login.player, seated === null ? null : { rid: this.table.rid, sid: this.table.slot, gid: BLACKJACK }));
    connection.send(frames.news());
  }

  lobbyCommand(connection, body) {
    const table = this.table;
    if (body.cmd === 310) connection.send(frames.money(connection.player));
    else if (body.cmd === 300) connection.send(frames.tableList(body.gid === BLACKJACK ? [frames.tableRow(table)] : []));
    else if (body.cmd === 307 || body.cmd === 308) connection.send(body.gid === BLACKJACK ? frames.room(body.cmd, table) : frames.noRoom(body.cmd, 'Chưa có bàn chơi cho game này.'));
  }

  joinRoom(connection, rid) {
    const table = this.table;
    if (connection.slot !== table.slot || rid !== table.rid) {
      connection.send(frames.joinRefused('Bàn đã đóng.'));
      return;
    }
    const uid = String(connection.player.id);
    let seat = table.seat(uid);
    if (seat === null) {
      seat = table.sit({ uid, dn: connection.player.displayName, gold: connection.player.gold, id: connection.player.id });
      this.toTable(frames.satDown(seat), seat);
    }
    seat.bound = connection;
    connection.send(frames.joined(table.rid));
    const [shown] = table.snapshotFrames(uid);
    connection.send(shown);
    // The silence of backend BlackjackWatcher.SnapshotQuiet, then what lets it bet (Q10).
    setTimeout(() => {
      if (seat.bound !== connection) return;
      for (const frame of table.snapshotFrames(uid).slice(1)) connection.send(frame);
    }, this.auto.quietMs);
  }

  leaveRoom(connection) {
    const seat = this.seatOf(connection);
    if (seat === null) {
      connection.send(frames.left());
      return;
    }
    this.table.players = this.table.players.filter((p) => p !== seat);
    connection.send(frames.left());
    this.toTable(frames.gone(seat.uid));
  }

  roomCommand(connection, body) {
    const seat = this.seatOf(connection);
    if (seat === null || seat.bound !== connection || !this.auto.bets || this.table.phase !== 4) return;
    if (body.cmd === 1001) this.placeBet(seat.uid, body.b);
    else if (body.cmd === 1002) this.placePair(seat.uid, body.uid, body.b);
  }

  // ---- what a probe makes happen ----
  toTable(frame, except = null) {
    for (const seat of this.table.players) if (seat !== except && seat.bound !== null) seat.bound.send(frame);
  }

  toSeat(uid, frame) {
    const seat = this.table.seat(uid);
    return seat !== null && seat.bound !== null && seat.bound.send(frame);
  }

  // Another player sits down (a seat the probe plays itself).
  join({ uid, dn, gold = 1_000_000 }) {
    const seat = this.table.sit({ uid, dn, gold });
    this.toTable(frames.satDown(seat), seat);
    return seat;
  }

  openBetting(ms = BETTING_MS) {
    const table = this.table;
    table.phase = 4;
    table.up = null;
    table.turn = null;
    table.clockEndsAt = Date.now() + ms;
    for (const p of table.players) Object.assign(p, Table.clean());
    this.toTable(frames.bettingOpened(ms));
  }

  placeBet(uid, amount) {
    const seat = this.table.seat(uid);
    seat.bet += amount;
    seat.gold -= amount;
    this.toTable(frames.bet(uid, seat.bet, seat.gold));
  }

  placePair(uid, target, amount) {
    const seat = this.table.seat(uid);
    const known = seat.pairs.find((p) => p.uid === target);
    if (known) known.m += amount;
    else seat.pairs.push({ uid: target, m: amount });
    seat.gold -= amount;
    const onTarget = this.table.players.reduce((sum, p) => sum + p.pairs.filter((x) => x.uid === target).reduce((s, x) => s + x.m, 0), 0);
    this.toTable(frames.pair(uid, target, onTarget, seat.gold, amount));
  }

  // The deal, each seat with a bet in the order of the table. `hands` {uid: [a, b]}; `pairs` {uid: {on: [uid…], won}} what its pair bets won: its gold grows by it (m has it).
  deal({ up, hands, pairs = {} }) {
    const table = this.table;
    table.phase = 5;
    table.up = up;
    table.clockEndsAt = Date.now() + 7_000;
    const entries = [];
    for (const p of table.players) {
      if (p.bet === 0) continue;
      p.hand = { cs: hands[p.uid], bH: p.bet, iSt: false };
      const won = pairs[p.uid];
      if (won) p.gold += won.won;
      entries.push({ uid: p.uid, m: p.gold, hand: { cs: p.hand.cs, bH: p.bet }, ...(won ? { wbpe: won.on.map((uid) => ({ uid })), wbpm: won.won } : {}) });
    }
    this.toTable(frames.dealt(up, entries));
    return entries;
  }

  // The seat on its turn, what the one before did with it.
  nextTurn(uid, last = null) {
    const table = this.table;
    table.phase = 6;
    table.turn = uid;
    table.clockEndsAt = Date.now() + TURN_MS;
    this.toTable(frames.turn(last, uid));
  }

  // An entry of a seat as it stands, plus `more`.
  entry(uid, more = {}) {
    const p = this.table.seat(uid);
    return { uid, ...(p.hand ? { hand: p.hand } : {}), ...(p.second ? { '2hand': p.second } : {}), m: p.gold, ...more };
  }

  // The end of a round: `dealer` every card; `results` {uid: {returned, net, result}} the gold grows by returned, result the sign of its hands (backend: not of its money); `last` the uid of the last move with its state, in fP and in no entry of ps.
  finish({ dealer, results = {}, last = null, lastState = 3 }) {
    const table = this.table;
    const rowOf = (uid, more = {}) => {
      const p = table.seat(uid);
      const { returned = 0, net = returned - p.bet, result = Math.sign(net) } = results[uid] ?? {};
      p.gold += returned;
      return this.entry(uid, { mX: returned, dpa: net, pr: result, ...more });
    };
    const entries = table.players.filter((p) => p.bet > 0 && !p.exit && p.uid !== last).map((p) => rowOf(p.uid));
    const fP = last === null ? null : rowOf(last, { pS: lastState });
    table.phase = 7;
    table.turn = null;
    table.up = null;
    table.clockEndsAt = null;
    const frame = frames.finished(dealer, entries, fP);
    this.toTable(frame);
    return frame;
  }

  // ---- waiting for the client ----
  until(predicate, timeoutMs, what = 'a frame', from = this.front.wire.length) {
    return new Promise((resolve, reject) => {
      const entry = { predicate, from, resolve, timer: null };
      entry.timer = setTimeout(() => {
        this.waiting = this.waiting.filter((w) => w !== entry);
        reject(new Error(`the stub did not see ${what} within ${timeoutMs} ms`));
      }, timeoutMs);
      this.waiting.push(entry);
      this.check();
    });
  }

  check() {
    const wire = this.front.wire;
    for (const entry of [...this.waiting]) {
      for (let i = entry.from; i < wire.length; i++) {
        if (entry.predicate(wire[i])) {
          clearTimeout(entry.timer);
          this.waiting = this.waiting.filter((w) => w !== entry);
          entry.resolve({ index: i, ...wire[i] });
          break;
        }
      }
      entry.from = Math.max(entry.from, wire.length);
    }
  }

  // A room command the client sent, from wire index `from` on: [5,"Simms",rid,{cmd…}].
  sentRoom(cmd, timeoutMs, from) {
    return this.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd === cmd, timeoutMs, `room command ${cmd}`, from);
  }
}

export async function startBlackjackWorld({ buildDir, port = 0 } = {}) {
  const world = new World();
  world.front = await startClientFront({ ...(buildDir ? { buildDir } : {}), port, world });
  const push = world.front.wire.push.bind(world.front.wire);
  world.front.wire.push = (...entries) => {
    const length = push(...entries);
    queueMicrotask(() => world.check());
    return length;
  };
  return world;
}
