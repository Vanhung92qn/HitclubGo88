// A stand-in for the card-table server at a Poker table, for the REAL client (e2e/probes-poker): the lobby commands that
// lead to a table of a buy-in game, the room frames and the table frames, in both codecs, shaped from
// docs/HOP-DONG-POKER.md and from the client's own parsers — every field below names the client line that reads it.
// Client sources live under Client/assets/; abbreviations as in the contract: PMM poker/_restored_scripts/r000/
// AlonePokerMessageManager.ts · BBG …/AlonePokerFullScreenGameView.ts (class BaseBettingGame) · PFS the same file (class
// AlonePokerFullScreenGameView) · PPV …/AlonePokerPlayerView.ts · BRV base-card-game/_restored_scripts/r004/
// AloneBookRoomView.ts · GPM lobby/_restored_scripts/r000/GamePlayManager.ts · TVC, TLV, TIV base-tableview/
// _restored_scripts/r000/{TableViewController,TableListView,TableItemView}.ts.
//
// It exists for the CLIENT's benefit only: it answers what a probe needs answered and is told what to do at every step
// (the probe plays the other seats, decides every bet, every board card and who wins). It is NOT a design of the server: no
// rules, no money but a number per seat, one table. Hidden cards: a hand goes only to its own seat (750.cs, the receiver's
// own row of a resume 202); the other seats' cards reach a page only at the end (752); a board card only once its street
// has come (753.cmc, 202.cmc, 752.cmc carry the cards turned so far).
// Same shape as e2e/stub/lieng-world.mjs, kept apart so that neither game's probes reach into the other's world.
import { startClientFront } from './client-front.mjs';

export const POKER = 6;                                           // AloneConfig.ts GameId.Poker
export const LEAVE_REFUSED = 'Bạn không thể rời phòng khi đang chơi';   // BBG:339: the client compares this very text
const BUSY = 'Hệ thống đang bận, vui lòng thử lại.';
export const TURN_MS = 20_000;                                    // BBG:889 nextTurn → startCountDown(20)

// ---- cards (MauBinh_CardLib.ts:46-52: code = (face - 1) * 4 + suit, A = face 1; spades 0, clubs 1, diamonds 2, hearts 3) ------
export const card = (face, suit) => (face - 1) * 4 + suit;

// backend Avatars.UrlFor: a same-origin image.
const avatarOf = (id) => `/rs/static/avatar/avatar_${String((Math.abs(id) % 20) + 1).padStart(2, '0')}.png`;

// A seat's row as the client reads it in a 202 (PMM:96-117) and in a 200 (PMM:138-148). `As` must be an OBJECT: the client
// hangs rM on it (PMM:114, 147) and reads it back as the seat's real money (PPV:153) — a row without As has no rM.
const row = (seat) => ({ uid: seat.uid, C: seat.owner, a: seat.avatar, id: seat.id, rM: seat.realMoney, m: seat.chips, sit: seat.sit, dn: seat.dn,
  r: seat.ready, pid: 0, As: {} });

// ---- frames the server sends, each field with the client line that reads it -------------------------------------------------------
export const frames = {
  logInAccepted: () => [1, true],
  pong: (id) => [6, id],
  loggedOut: (reason = 0) => [2, true, reason],
  // cmd 100 (PMM:76-83, TVC:463-490): As.gold, id, uid, dn, a; lr / lg make a table rejoin itself (BBG:312-320).
  userInfo: (player, lr) => [5, { cmd: 100, As: { gold: player.gold, safe: player.safe }, id: player.id, dn: player.displayName,
    uid: String(player.id), ph: '', a: avatarOf(player.id), vba: 0, ...(lr ? { lr } : {}) }],
  news: () => [5, { cmd: 104, ur: 0, bcm: [], na: 0 }],
  // cmd 310 (PMM:73-75): As.gold.
  money: (player) => [5, { cmd: 310, As: { gold: player.gold, safe: player.safe } }],
  // cmd 300 (TLV:298-312): rs, each row inc, gid, rid, b, sid, Mu, uC, mM, mMBI, MMBI, hpwd, hg. For a buy-in game the
  // client adds a "create a table" row of its own for every stake it is shown (TLV:321-345).
  tableList: (rows) => [5, { cmd: 300, rs: rows }],
  tableRow: (table) => ({ inc: 0, gid: POKER, rid: table.rid, b: table.stake, sid: table.slot, Mu: table.seats, uC: table.players.length,
    mM: table.minBuyIn, mMBI: table.minBuyIn, MMBI: table.maxBuyIn, hpwd: false, hg: false }),
  // cmd 315 (TVC:446-460 → BRV:112-118): tfb ms the offer stands, rid, b, MMBI, mMBI, sid, hpwd.
  booked: (table, tfb = 15_000) => [5, { cmd: 315, tfb, rid: table.rid, b: table.stake, MMBI: table.maxBuyIn, mMBI: table.minBuyIn, sid: table.slot, hpwd: false }],
  // cmd 307 / 308 / 313 (TVC:418-443): ri{rid, sid, gid, MMBI…}; a buy-in game books it first (TVC:425-433).
  room: (cmd, table) => [5, { cmd, ri: { rid: table.rid, sid: table.slot, gid: POKER, b: table.stake, Mu: table.seats, MMBI: table.maxBuyIn, mMBI: table.minBuyIn } }],
  noRoom: (cmd, mgs) => [5, { cmd, mgs }],
  error: (mgs) => [5, { cmd: 1, mgs }],
  // JoinRoom's answer (TVC:496-507): index 1 the outcome, 3 the room's number, 4 the words of a refusal.
  joined: (rid) => [3, true, 0, rid, ''],
  joinRefused: (message) => [3, false, 0, 0, message],
  // LeaveRoom's answer (BBG:321-343): index 1 the outcome, 2 the type, 4 the reason, 5 the words.
  left: (message = '', reason = 0) => [4, true, 0, 0, reason, message],
  leaveRefused: (message = LEAVE_REFUSED) => [4, false, 0, 0, 0, message],
  // cmd 200 (PMM:138-148): t 1 = sat down, p as a 202 row; t 2 = gone, p{uid}.
  satDown: (seat) => [5, { cmd: 200, t: 1, p: row(seat) }],
  gone: (uid) => [5, { cmd: 200, t: 2, p: { uid } }],
  owner: (uid) => [5, { cmd: 203, uid }],
  ready: (uid) => [5, { cmd: 5, uid }],
  // cmd 204 (PMM:194-199): a seated client answers with cmd 5 by itself when it owns the table or readies itself automatically.
  askReady: () => [5, { cmd: 204 }],
  // cmd 754 (PMM:194 → BBG:677-689): T ms of the countdown to the deal; the owner's BẮT ĐẦU comes up.
  countdown: (ms) => [5, { cmd: 754, T: ms }],
  // cmd 699 (PMM:194 → BBG:742-747): uid, m = the seat's chips now.
  chips: (uid, m) => [5, { cmd: 699, uid, m }],
  // cmd 750 (PMM:156-160 → BBG:982-1064, PFS:2181-2313): cs the receiver's 2 codes (none for a seat not dealt in), lpi the uids
  // dealt in, tP{uid} the first to act (absent: nobody), D the dealer's uid (a STRING), sb / bb {uid} (OBJECTS: PMM:159).
  deal: (hand, dealt, { first, dealer, smallBlind, bigBlind }) => [5, { cmd: 750, cs: hand, lpi: dealt, ...(first ? { tP: { uid: first } } : {}),
    D: dealer, sb: { uid: smallBlind }, bb: { uid: bigBlind } }],
  // cmd 751 (PMM:161-168): fP{uid, pS, cb, m} a seat acted (cb its bet of the STREET), tP{uid} acts next, mb the street's bet.
  acted: (fP, next, mb) => [5, { cmd: 751, fP, tP: { uid: next }, mb }],
  // cmd 753 (PMM:185-193 → PFS:2326-2448): fP the move that closed the street (optional), tP the first to act on the new one
  // (absent: nobody — a run-out), cmc EVERY board card turned so far, pots [{id, m}] after the street's bets went in, mb
  // (overwritten to 0 by the client: PFS:2342-2345).
  street: (fP, next, board, pots) => [5, { cmd: 753, ...(fP ? { fP } : {}), ...(next ? { tP: { uid: next } } : {}), cmc: board, pots, mb: 0 }],
  // cmd 752 (PMM:169-184 → BBG:1065-1193): fP the last move AND its seat's result row; ps the result rows of every other seat
  // dealt in {uid, pS, cb, m, mX, rM, rh?, cs?, ph?}; cmc the board (all five at a showdown); pots [{id, m, wns}].
  finished: (fP, rows, board, pots) => [5, { cmd: 752, ...(fP ? { fP } : {}), ps: rows, cmc: board, pots }],
  chat: (uid, mgs) => [5, { cmd: 102, uid, mgs }],
};

// ---- one table ---------------------------------------------------------------------------------------------------------------------
// A seat: {uid, id, dn, sit, chips, realMoney, owner, ready, avatar, real, bound}; in a round also {dealt, hand (a real
// seat's codes), bet (of the street), chipsAtDeal, pS, toAct}.
export class Table {
  constructor({ rid = 4711, slot = 1, stake = 1000, seats = 5, minBuyIn = 40_000, maxBuyIn = 200_000, resultMs = 7000 } = {}) {
    Object.assign(this, { rid, slot, stake, seats, minBuyIn, maxBuyIn, resultMs, gid: POKER });
    this.players = [];
    this.playing = false;
    this.maxBet = 0;
    this.board = [];              // the board cards turned so far
    this.pots = [];
    this.marks = null;            // {dealer, smallBlind, bigBlind} of the round
    this.clockEndsAt = null;      // the turn's end while playing, the countdown's while waiting
  }

  seat(uid) { return this.players.find((p) => p.uid === uid) ?? null; }

  get owner() { return this.players.find((p) => p.owner) ?? null; }

  // Sits someone at the lowest free seat; the first to sit owns the table. A real player sits with no chips: it buys in.
  sit({ uid, dn, chips = 0, realMoney = 10_000_000, real = false, id = 0 }) {
    const taken = new Set(this.players.map((p) => p.sit));
    let sit = 0;
    while (taken.has(sit)) sit += 1;
    if (sit >= this.seats) throw new Error(`the table has ${this.seats} seats, all taken`);
    const seat = { uid, id: id || 900 + sit, dn, sit, chips, realMoney, owner: this.players.length === 0, ready: false, avatar: avatarOf(id || sit + 1), real,
      bound: null, dealt: false, hand: null, bet: 0, chipsAtDeal: 0, pS: 0, toAct: false };
    this.players.push(seat);
    return seat;
  }

  unseat(uid) {
    const seat = this.seat(uid);
    this.players = this.players.filter((p) => p !== seat);
    return seat;
  }

  // cmd 202 for ONE receiver (PMM:89-137). gS 4 = a round is running (the client then VIEWS: PMM:90); rmT ms left of the clock
  // (the turn's while playing — the row in turn has pS 6, PPV:155 —, the countdown's while waiting); tfeg ms of the result;
  // mMBI / MMBI the buy-in's least and most (PMM:94-95).
  //   - A seat dealt into the running round gets it back (re 1, PMM:120-132): the board turned so far (cmc), the marks as
  //     STRINGS (PMM:120), the street's bet (mb), the pots, each dealt row with its street bet (cb) and state, its own row
  //     with its two cards (cs).
  //   - Anyone else gets what the frame can tell a watcher (docs/HOP-DONG-POKER.md §4.3 — the seam's Snapshot does not see the
  //     round): gS 4 with no cmc, marks or pots; a dealt row shows cb 0, pS 0 and the chips it had at the deal.
  snapshot(forUid, { resume = true } = {}) {
    const me = this.seat(forUid);
    const resumed = this.playing && resume && me !== null && me.dealt;
    const left = this.clockEndsAt === null ? 0 : Math.max(0, this.clockEndsAt - Date.now());
    const rows = this.players.map((p) => {
      const inRound = this.playing && p.dealt;
      return {
        ...row(p),
        ...(inRound && !resumed ? { m: p.chipsAtDeal } : {}),
        pS: inRound && resumed ? (p.toAct ? 6 : p.pS) : 0,
        cb: inRound && resumed ? p.bet : 0,
        pi: inRound,
        ...(resumed && p === me ? { cs: [...me.hand] } : {}),
      };
    });
    return [5, { cmd: 202, b: this.stake, gS: this.playing ? 4 : 1, rmT: left, aid: 1, Mu: this.seats, hpwd: false, tfeg: this.resultMs,
      mMBI: this.minBuyIn, MMBI: this.maxBuyIn, ps: rows,
      ...(resumed ? { cmc: [...this.board], D: this.marks.dealer, sb: this.marks.smallBlind, bb: this.marks.bigBlind, mb: this.maxBet, pots: this.pots, re: 1 } : {}) }];
  }
}

// ---- the world -----------------------------------------------------------------------------------------------------------------------
export class World {
  constructor() {
    this.front = null;
    this.table = new Table();
    this.zones = new Set();
    this.waiting = [];
    this.books = [];                   // every 315 seen: {rid, at}
    // What a probe answers itself, in the world's place: onLogIn(connection, frame), onLobbyCommand(connection, body),
    // onJoinRoom(connection, rid, pwd), onLeaveRoom(connection, rid), onRoomCommand(connection, rid, body). Returning true
    // means "handled": the world then does nothing of its own for that frame.
    this.script = {};
    // Things the world does by itself that a probe's control turns off, to be wrong on purpose.
    this.auto = {
      buyIn: true,                     // a 699 {m} of a seat with no bet in a round: its chips grow by m, told to the table
      readyEcho: true,                 // a cmd 5 of a seat that does not own the table: told to the table
    };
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
      else if (type === 3) this.joinRoom(connection, frame[2], frame[3]);
      else if (type === 4) this.leaveRoom(connection, frame[2]);
      else if (type === 5) this.roomCommand(connection, frame[2], frame[3] ?? {});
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
    if (this.script.onLogIn && this.script.onLogIn(connection, frame) === true) return;
    connection.send(frames.logInAccepted());
    connection.send(frames.userInfo(login.player, this.lrFor(connection)));
    connection.send(frames.news());
  }

  // lr when the player holds a seat of the table.
  lrFor(connection) {
    return this.seatOf(connection) === null ? null : { rid: this.table.rid, sid: this.table.slot, gid: POKER };
  }

  // [6,"Simms","channelPlugin",{cmd,…}] (GPM:44-92, 161-203).
  lobbyCommand(connection, body) {
    if (this.script.onLobbyCommand && this.script.onLobbyCommand(connection, body) === true) return;
    const table = this.table;
    if (body.cmd === 310) connection.send(frames.money(connection.player));
    else if (body.cmd === 300) connection.send(frames.tableList(body.gid === POKER ? [frames.tableRow(table)] : []));
    else if (body.cmd === 315) {
      this.books.push({ rid: body.rid, slot: connection.slot, at: Date.now() });
      if (body.rid === table.rid && connection.slot === table.slot) connection.send(frames.booked(table));
      else connection.send(frames.error('Bàn đã đóng.'));
    } else if (body.cmd === 307 || body.cmd === 308 || body.cmd === 313) {
      connection.send(body.gid === POKER ? frames.room(body.cmd, table) : frames.noRoom(body.cmd, 'Chưa có bàn chơi cho game này.'));
    }
  }

  // [3,"Simms",rid,pwd] (GPM:94-136).
  joinRoom(connection, rid, pwd) {
    if (this.script.onJoinRoom && this.script.onJoinRoom(connection, rid, pwd) === true) return;
    const table = this.table;
    const uid = String(connection.player.id);
    if (connection.slot !== table.slot) {
      connection.send(frames.joinRefused(BUSY));
      return;
    }
    if (rid !== table.rid) {
      connection.send(frames.joinRefused('Bàn đã đóng.'));
      return;
    }
    let seat = table.seat(uid);
    if (seat === null) {
      seat = table.sit({ uid, dn: connection.player.displayName, realMoney: connection.player.gold, real: true, id: connection.player.id });
      this.toTable(frames.satDown(seat), seat);
    }
    seat.bound = connection;
    connection.send(frames.joined(table.rid));
    connection.send(table.snapshot(uid));
  }

  // [4,"Simms",rid] (GPM:221-227).
  leaveRoom(connection, rid) {
    if (this.script.onLeaveRoom && this.script.onLeaveRoom(connection, rid) === true) return;
    const seat = this.seatOf(connection);
    if (seat === null) {
      connection.send(frames.left());
      return;
    }
    if (this.table.playing && seat.dealt) {
      connection.send(frames.leaveRefused());
      return;
    }
    this.remove(seat.uid);
  }

  // A seat taken away: ONE [4,true,…] to its socket, 200 t=2 to the others, the table handed on when it was the owner's.
  remove(uid, text = '') {
    const table = this.table;
    const seat = table.unseat(uid);
    if (seat === null) return;
    if (seat.bound !== null) seat.bound.send(frames.left(text));
    seat.bound = null;
    this.toTable(frames.gone(uid));
    if (seat.owner && table.players.length > 0) {
      table.players[0].owner = true;
      this.toTable(frames.owner(table.players[0].uid));
    }
  }

  // [5,"Simms",rid,{cmd,…}] (BaseMessageClass.ts:26-34).
  roomCommand(connection, rid, body) {
    if (this.script.onRoomCommand && this.script.onRoomCommand(connection, rid, body) === true) return;
    const seat = this.seatOf(connection);
    if (seat === null || seat.bound !== connection) return;
    if (body.cmd === 5 && this.auto.readyEcho && !seat.owner && !this.table.playing) {
      seat.ready = true;
      this.toTable(frames.ready(seat.uid));
    } else if (body.cmd === 699 && this.auto.buyIn && !(this.table.playing && seat.dealt) && Number.isFinite(body.m) && body.m > 0) {
      seat.chips += body.m;
      seat.realMoney -= body.m;
      this.toTable(frames.chips(seat.uid, seat.chips));
    } else if (body.cmd === 102 && typeof body.mgs === 'string' && body.mgs.trim() !== '') this.toTable(frames.chat(seat.uid, body.mgs));
  }

  // ---- what a probe makes happen ----
  toTable(frame, except = null) {
    for (const seat of this.table.players) if (seat !== except && seat.bound !== null) seat.bound.send(frame);
  }

  toSeat(uid, frame) {
    const seat = this.table.seat(uid);
    return seat !== null && seat.bound !== null && seat.bound.send(frame);
  }

  // Another player sits down (a seat the probe plays itself), with chips already bought.
  join({ uid, dn, chips = 100_000 }) {
    const seat = this.table.sit({ uid, dn, chips });
    this.toTable(frames.satDown(seat), seat);
    return seat;
  }

  setReady(uid) {
    this.table.seat(uid).ready = true;
    this.toTable(frames.ready(uid));
  }

  // A seat's chips set and told to the table — what a buy-in's answer looks like (699 {uid, m}).
  setChips(uid, chips) {
    this.table.seat(uid).chips = chips;
    this.toTable(frames.chips(uid, chips));
  }

  // The countdown to the deal (754), and the 204 that asks the seated to be ready.
  askReady() { this.toTable(frames.askReady()); }

  countdown(ms) {
    this.table.clockEndsAt = Date.now() + ms;
    this.toTable(frames.countdown(ms));
  }

  // A round dealt to `seats` (default: the owner and every ready seat). The blinds go in on the stub's books — small blind
  // b, big blind 2b, each at most the seat's chips — but the CLIENT takes them off the chips it shows itself (PFS:2086-2093);
  // a real seat dealt in gets its 2 codes, every other seat a 750 with none. `first` absent: nobody acts.
  deal({ hands = {}, seats = null, dealer, smallBlind, bigBlind, first = null }) {
    const table = this.table;
    table.playing = true;
    table.board = [];
    table.pots = [];
    table.marks = { dealer, smallBlind, bigBlind };
    table.clockEndsAt = null;
    for (const p of table.players) {
      p.dealt = seats === null ? p.owner || p.ready : seats.includes(p.uid);
      p.ready = false;
      p.pS = 0;
      p.toAct = false;
      p.hand = p.dealt && hands[p.uid] ? [...hands[p.uid]] : null;
      p.chipsAtDeal = p.chips;
      const blind = !p.dealt ? 0 : p.uid === bigBlind ? 2 * table.stake : p.uid === smallBlind ? table.stake : 0;
      p.bet = Math.min(blind, p.chips);
      p.chips -= p.bet;
    }
    table.maxBet = 2 * table.stake;
    const dealt = table.players.filter((p) => p.dealt).map((p) => p.uid);
    if (first !== null) this.turn(first);
    for (const p of table.players) {
      if (p.bound !== null) p.bound.send(frames.deal(p.dealt && p.hand ? p.hand : [], dealt, { first, dealer, smallBlind, bigBlind }));
    }
    return dealt;
  }

  turn(uid) {
    for (const p of this.table.players) p.toAct = p.uid === uid;
    this.table.clockEndsAt = uid === null ? null : Date.now() + TURN_MS;
  }

  // A seat's move on the stub's books: pS (1 fold, 2 call, 3 check, 4 raise, 5 all in) and its bet of the street now.
  move(uid, pS, bet) {
    const table = this.table;
    const seat = table.seat(uid);
    seat.chips -= bet - seat.bet;
    seat.bet = bet;
    seat.pS = pS;
    table.maxBet = Math.max(table.maxBet, bet);
    return { uid, pS, cb: bet, m: seat.chips };
  }

  // A seat's move, told to the table (751), `next` to act.
  act(uid, pS, bet, next) {
    const fP = this.move(uid, pS, bet);
    this.turn(next);
    const frame = frames.acted(fP, next, this.table.maxBet);
    this.toTable(frame);
    return frame;
  }

  // A street turned (753): `closing` {uid, pS, bet} the move that closed the last one (null: none), `cards` the new board
  // cards, `next` the first to act (null: a run-out), `pots` the pots after the bets went in [{id, m}]. Every bet of the
  // street goes back to 0 — and a seat's state too, but for a fold or an all in.
  street({ closing = null, cards, next = null, pots }) {
    const table = this.table;
    const fP = closing === null ? null : this.move(closing.uid, closing.pS, closing.bet);
    table.board.push(...cards);
    table.pots = pots;
    table.maxBet = 0;
    for (const p of table.players) {
      p.bet = 0;
      if (p.pS !== 1 && p.pS !== 5) p.pS = 0;
    }
    this.turn(next);
    const frame = frames.street(fP, next, [...table.board], pots);
    this.toTable(frame);
    return frame;
  }

  // The round over, in the stub's books: the 752 itself is the probe's to build and send.
  endRound() {
    const table = this.table;
    table.playing = false;
    table.maxBet = 0;
    table.board = [];
    table.pots = [];
    table.marks = null;
    table.clockEndsAt = null;
    for (const p of table.players) Object.assign(p, { dealt: false, hand: null, bet: 0, pS: 0, toAct: false });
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

  sockets(slot = null) { return [...this.zones].filter((z) => slot === null || z.slot === slot); }
}

export async function startPokerWorld({ buildDir, port = 0 } = {}) {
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
