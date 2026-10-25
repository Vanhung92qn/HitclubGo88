// A stand-in for the card-table server, for the REAL client (e2e/probes): the lobby commands that lead to a Tiến Lên
// table, the room frames and the table frames, in both codecs, shaped from docs/THIET-KE-P6.md §5.8-§5.14 and from the
// client's own parsers — every field below names the client line that reads it. Client sources live under
// Client/assets/; abbreviations as in the design: TLFS tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts ·
// TVC, TLV base-tableview/_restored_scripts/r000/{TableViewController,TableListView}.ts · GPM
// lobby/_restored_scripts/r000/GamePlayManager.ts · LVC lobby/_restored_scripts/r002/LobbyViewController.ts · GNH
// lobby/_restored_scripts/r003/GameNetworkHandler.ts · BGPV base-card-game/_restored_scripts/r000/BaseGameBaiPlayerView.ts.
//
// It exists for the CLIENT's benefit only: it answers what a probe needs answered, it is told what to do at every step
// (a probe may send any frame at any moment, hold a socket's frames, close a socket with a code of its choice, change
// what a slot's path answers), and it is wrong on purpose whenever a probe's control says so. It is NOT a design of the
// server: no money, no rules of the game (a probe plays the other seats itself and decides who wins), one table.
// Hidden cards: a hand goes only to its own seat (250.cs, the receiver's own row of a resume 202); the other seats of a
// round exist here as a COUNT, and get their cards only when a probe ends the round (252).
import { startClientFront } from './client-front.mjs';

export const TIEN_LEN = 1;                       // Define.ts GameID.TIENLEN
export const POOL_BASE = 2_000_000_000;          // §5.8: a pool number, what 313 answers in ri.rid
export const STAKES = [100, 500, 1e3, 2e3, 5e3, 1e4, 2e4, 5e4, 1e5, 2e5, 5e5, 1e6, 2e6, 5e6, 1e7];   // TLV:411
export const LEAVE_REFUSED = 'Bạn không thể rời phòng khi đang chơi';   // TLFS:540: the client compares this very text
const NO_TABLE = 'Chưa có bàn chơi cho game này.';
const BUSY = 'Hệ thống đang bận, vui lòng thử lại.';

// ---- cards (MauBinh_CardLib.ts:46-52: code = (rank - 1) * 4 + suit, A = rank 1; spades 0, clubs 1, diamonds 2, hearts 3) ------
export const card = (rank, suit) => (rank - 1) * 4 + suit;
// Tiến Lên's order: 3 lowest … K, A, 2 highest, then the suit (MBC:50-51) — the client shows a hand in the order it comes.
const strength = (code) => {
  const rank = Math.floor(code / 4) + 1;
  return (rank === 1 ? 14 : rank === 2 ? 15 : rank) * 4 + (code % 4);
};
export const sorted = (codes) => [...codes].sort((x, y) => strength(x) - strength(y));

// ---- frames the server sends, each field with the client line that reads it -------------------------------------------------------
export const frames = {
  // GPM:527-534: index 1, tested for truth.
  logInAccepted: () => [1, true],
  // GPM:732-735: the ping's id at index 1.
  pong: (id) => [6, id],
  // GPM:610-616: index 2 is the reason.
  loggedOut: (reason = 0) => [2, true, reason],
  // cmd 100 (TLFS:590-609, TVC:463-490, LVC:2159-2197): As.gold, id, dn, uid; lr{rid, sid, gid, pwd?} makes the client
  // JoinRoom from the lobby scene and from a table; the table list ignores it.
  userInfo: (player, lr) => [5, { cmd: 100, As: { gold: player.gold, safe: player.safe }, id: player.id, dn: player.displayName,
    uid: String(player.id), ph: '', a: avatarOf(player.id), vba: 0, ...(lr ? { lr } : {}) }],
  // cmd 104 (LVC getMessageAndNews): ur, bcm (an array), na.
  news: () => [5, { cmd: 104, ur: 0, bcm: [], na: 0 }],
  // cmd 310 (TLFS:574-579, TVC:402-410): As.gold and As.safe.
  money: (player) => [5, { cmd: 310, As: { gold: player.gold, safe: player.safe } }],
  // cmd 300 (TVC:397-399, TLV:298-313): rs, each row inc, gid, rid, b, sid, Mu, uC, mM, mMBI, MMBI, hpwd, hg.
  tableList: (rows) => [5, { cmd: 300, rs: rows }],
  tableRow: (gid, rid, stake, slot, seats, seated) => ({ inc: 0, gid, rid, b: stake, sid: slot, Mu: seats, uC: seated, mM: 100 * stake, mMBI: 0, MMBI: 0, hpwd: false, hg: false }),
  // cmd 313 / 308 / 307 (TVC:418-443): ri{rid, sid, gid, pwd?} => JoinRoom(ri.rid, ri.sid, ""); without ri, mgs is shown.
  room: (cmd, ri) => [5, { cmd, ri }],
  noRoom: (cmd, mgs) => [5, { cmd, mgs }],
  // cmd 303 (TLFS:571-573): us, an array.
  invitable: () => [5, { cmd: 303, us: [] }],
  // cmd 1 (TLFS:790-792, TVC:445, LVC:2131-2143): mgs, a string.
  error: (mgs) => [5, { cmd: 1, mgs }],
  // JoinRoom's answer (TVC:496-507, LVC:1992-2006): index 1 the outcome, 3 the room's real number, 4 the words of a refusal.
  joined: (rid) => [3, true, 0, rid, ''],
  joinRefused: (message) => [3, false, 0, 0, message],
  // LeaveRoom's answer and the server's own removal (TLFS:536-544): index 1 the outcome, 4 the reason, 5 the words.
  left: (message = '', reason = 0) => [4, true, 0, 0, reason, message],
  leaveRefused: (message = LEAVE_REFUSED) => [4, false, 0, 0, 0, message],
  // cmd 200 (TLFS:715-737): t 1 = sat down, p{uid, sit, dn, m, C, a, r}; t 2 = gone, p{uid}.
  satDown: (seat) => [5, { cmd: 200, t: 1, p: { uid: seat.uid, sit: seat.sit, dn: seat.dn, m: seat.gold, C: seat.owner, a: seat.avatar, r: seat.ready } }],
  gone: (uid) => [5, { cmd: 200, t: 2, p: { uid } }],
  // cmd 203 (TLFS:568-570, 614-626): uid of the new owner of the table.
  owner: (uid) => [5, { cmd: 203, uid }],
  // cmd 5 (TLFS:565-567, 628-633): uid of the seat that is ready.
  ready: (uid) => [5, { cmd: 5, uid }],
  // cmd 250 (TLFS:738-745, 1178-1234): cs the receiver's 13 codes in the order shown, tP{uid} the first to act, lpi the uids dealt in.
  deal: (hand, first, dealt) => [5, { cmd: 250, cs: hand, tP: { uid: first }, lpi: dealt }],
  // cmd 251 (TLFS:746-770): fP{uid, pS 1, dCs} a play, fP{uid, pS 2} a pass (no dCs); tP{uid} the next to act; mX only with a chop.
  played: (uid, codes, next, chop) => [5, { cmd: 251, fP: { uid, pS: 1, dCs: codes, ...(chop ? { mX: chop } : {}) }, tP: { uid: next } }],
  passed: (uid, next) => [5, { cmd: 251, fP: { uid, pS: 2 }, tP: { uid: next } }],
  // cmd 252 (TLFS:771-789, 885-1004): with fP{uid, dCs, m, mX} a round played out — fP is the last play and the winner's
  // row, ps[] the rows of the others {uid, m, mX, cs}; without fP an instant win — a row for EVERY seat dealt, cs its 13, whR on the winner's.
  finished: (winner, others) => [5, { cmd: 252, fP: winner, ps: others }],
  instantWin: (rows) => [5, { cmd: 252, ps: rows }],
  // cmd 102 (TLFS:560-564): uid, mgs. cmd 106 (TLFS:793-798): mgs.
  chat: (uid, mgs) => [5, { cmd: 102, uid, mgs }],
  reported: (mgs) => [5, { cmd: 106, mgs }],
};

// backend Avatars.UrlFor: a same-origin image (BGPV:202 loads it remotely).
const avatarOf = (id) => `/rs/static/avatar/avatar_${String((Math.abs(id) % 20) + 1).padStart(2, '0')}.png`;

// ---- one table ---------------------------------------------------------------------------------------------------------------------
// A seat: {uid, dn, sit, gold, owner, ready, avatar, real}; in a round also {dealt, hand (a real seat's codes) or left (a
// count), passed, toAct}. `bound` is the socket a real seat's frames go to: one seat, one socket; the newest JoinRoom wins.
export class Table {
  constructor({ rid = 4711, slot = 1, stake = 1000, seats = 2, resultMs = 5000 } = {}) {
    Object.assign(this, { rid, slot, stake, seats, resultMs, gid: TIEN_LEN });
    this.players = [];
    this.playing = false;        // a round is running: gS 3 in a 202
    this.onTable = [];           // the play lying on the table: ldc
    this.seen = [];              // every card played in the round so far
    this.turnEndsAt = null;
  }

  seat(uid) { return this.players.find((p) => p.uid === uid) ?? null; }

  get owner() { return this.players.find((p) => p.owner) ?? null; }

  // Sits someone at the lowest free seat (§5.10); the first to sit owns the table.
  sit({ uid, dn, gold = 10_000_000, real = false, id = 0 }) {
    const taken = new Set(this.players.map((p) => p.sit));
    let sit = 0;
    while (taken.has(sit)) sit += 1;
    if (sit >= this.seats) throw new Error(`the table has ${this.seats} seats, all taken`);
    const seat = { uid, dn, sit, gold, owner: this.players.length === 0, ready: false, avatar: avatarOf(id || sit + 1), real, bound: null,
      dealt: false, hand: null, left: 0, passed: false, toAct: false };
    this.players.push(seat);
    return seat;
  }

  unseat(uid) {
    const seat = this.seat(uid);
    this.players = this.players.filter((p) => p !== seat);
    return seat;
  }

  // The table handed to another seat: the flags as §5.10 leaves them (an owner is never "ready").
  handTo(uid) {
    for (const p of this.players) p.owner = p.uid === uid;
    this.seat(uid).ready = false;
  }

  // cmd 202 for ONE receiver (TLFS:658-714). b, gS (3 or 4 = a round is running), rmT ms left of the turn, aid, Mu, hpwd,
  // tfeg ms of the result phase, ps[]: uid, sit, dn, m, C (owns the table), a, r, pS (3 = to act, 2 = passed, 1 = in the
  // round, 0 = not dealt: §5.11), rmC cards left. A receiver dealt into the running round also gets re:1, ldc and — in ITS
  // row alone — cs (TLFS:701-712, 805-883); one not dealt in gets gS 3 without re: it watches.
  snapshot(forUid, { resume = true, phase = null } = {}) {
    const me = this.seat(forUid);
    const running = phase === null ? this.playing : phase === 'playing';
    const resumed = running && resume && me !== null && me.dealt;
    const rows = this.players.map((p) => ({
      uid: p.uid, sit: p.sit, dn: p.dn, m: p.gold, C: p.owner, a: p.avatar, r: p.ready,
      pS: !running || !p.dealt ? 0 : p.toAct ? 3 : p.passed ? 2 : 1,
      rmC: running && p.dealt ? (p.hand ? p.hand.length : p.left) : 0,
      ...(resumed && p === me ? { cs: [...me.hand] } : {}),
    }));
    const left = running && this.turnEndsAt !== null ? Math.max(0, Math.min(20_000, this.turnEndsAt - Date.now())) : 0;
    return [5, { cmd: 202, b: this.stake, gS: running ? 3 : 1, rmT: left, aid: 1, Mu: this.seats, hpwd: false, tfeg: this.resultMs, ps: rows,
      ...(resumed ? { re: 1, ldc: [...this.onTable] } : {}) }];
  }
}

// ---- the world -----------------------------------------------------------------------------------------------------------------------
// Slot modes — what a socket opened on /ws/cardgame-s<N> is answered (§5.9):
//   'serve'       LogIn answered
//   'close-1012'  accepted, then closed 1012 at once, before the wsToken is looked at
//   'refuse-503'  the handshake answered 503
//   'hold-login'  accepted; a LogIn waits, unanswered, until the mode changes to 'serve' (pings are answered meanwhile)
export class World {
  constructor() {
    this.front = null;
    this.slots = new Map([[1, 'serve'], [2, 'serve']]);
    this.servingSlot = 1;             // what 313 answers in ri.sid
    this.table = new Table();
    this.zones = new Set();           // sockets of the card game, logged in or not
    this.notices = new Map();         // uid -> texts waiting for the player's next LOBBY login (§5.8)
    this.waiting = [];                // until(): predicates over what the client sends
    this.heldLogIns = [];             // 'hold-login': [connection, frame]
    // Two things the world does by itself that a probe's control turns off, to be wrong on purpose.
    this.auto = {
      readyReplay: true,              // after a 202 at a waiting table: a cmd 5 for every ready seat (§5.10)
      closeUnboundCommand: true,      // §5.9: a room command from a seated player's socket that is not the bound one => 1012
    };
    // What a probe answers itself, in the world's place: onLogIn(connection, frame), onLobbyCommand(connection, body),
    // onJoinRoom(connection, rid, pwd), onLeaveRoom(connection, rid), onRoomCommand(connection, rid, body). Returning true
    // means "handled": the world then does nothing of its own for that frame.
    this.script = {};
  }

  // ---- the front's side ----
  tableServers() { return [...this.slots.keys()]; }

  slotOf(pathname) {
    const m = /^\/ws\/cardgame(?:-s(\d))?(?:-json)?$/.exec(pathname);
    return m ? Number(m[1] ?? 0) : null;
  }

  socketOpening({ path }) {
    const slot = this.slotOf(path);
    if (!slot) return 'serve';
    const mode = this.slots.get(slot) ?? 'refuse-503';
    if (mode === 'close-1012') return { close: 1012 };
    if (mode === 'refuse-503') return { status: 503 };
    return 'serve';
  }

  socketOpened(connection) {
    const slot = this.slotOf(connection.path);
    connection.mini = slot === null;
    connection.slot = slot ?? 0;
    connection.player = null;
    connection.onFrame = (frame) => this.frame(connection, frame);
    connection.onClosed = () => this.socketClosed(connection);
    if (!connection.mini) this.zones.add(connection);
  }

  // A socket gone: its seat stays (§5.12), unbound — and the seat's ready flag goes with the socket that set it (§5.9).
  socketClosed(connection) {
    this.zones.delete(connection);
    for (const seat of this.table.players) {
      if (seat.bound !== connection) continue;
      seat.bound = null;
      seat.ready = false;
    }
    this.check();
  }

  // ---- what the client sent ----
  frame(connection, frame) {
    const type = frame[0];
    // A ping is answered logged in or not (backend SocketConnection.ReadFrame).
    if (type === 7) {
      connection.send(frames.pong(frame[2] ?? 0));
      this.check();
      return;
    }
    if (connection.mini) {
      // The minigame socket: logged in, and nothing served on it (no Tài Xỉu here).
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

  // [1,"Simms","","",{info, signature, pid, subi}] (GNH:116-130): the signature alone says who.
  logIn(connection, frame) {
    const login = this.front.identity.bySignature(frame[4]?.signature);
    if (!login) {
      connection.send([1, false, 0, '', '', 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.']);
      return;
    }
    if (connection.slot !== 0 && this.slots.get(connection.slot) === 'hold-login') {
      this.heldLogIns.push([connection, frame]);
      return;
    }
    connection.player = login.player;
    if (this.script.onLogIn && this.script.onLogIn(connection, frame) === true) return;
    connection.send(frames.logInAccepted());
    connection.send(frames.userInfo(login.player, this.lrFor(connection)));
    connection.send(frames.news());
    // §5.8: a notice is handed over on the LOBBY's path alone, after 100 and 104.
    if (connection.slot === 0) {
      const uid = String(login.player.id);
      for (const text of this.notices.get(uid) ?? []) connection.send(frames.error(text));
      this.notices.delete(uid);
    }
  }

  // §5.8: lr when and only when the player holds a seat that can be entered again.
  lrFor(connection) {
    const seat = this.seatOf(connection);
    if (seat === null || this.slots.get(this.table.slot) !== 'serve') return null;
    return { rid: this.table.rid, sid: this.table.slot, gid: this.table.gid };
  }

  // A slot's mode: its sockets are untouched; the LogIns it kept waiting are answered once it serves.
  setSlot(slot, mode) {
    this.slots.set(slot, mode);
    if (mode !== 'serve') return;
    const waiting = this.heldLogIns.filter(([connection]) => connection.slot === slot);
    this.heldLogIns = this.heldLogIns.filter(([connection]) => connection.slot !== slot);
    for (const [connection, frame] of waiting) if (connection.open) this.logIn(connection, frame);
  }

  // [6,"Simms","channelPlugin",{cmd,…}] (GPM:161-203, 465-523).
  lobbyCommand(connection, body) {
    if (this.script.onLobbyCommand && this.script.onLobbyCommand(connection, body) === true) return;
    const table = this.table;
    if (body.cmd === 310) connection.send(frames.money(connection.player));
    else if (body.cmd === 300) {
      // §5.8: a row is a pool with people in it, and carries the gid asked for (TLV:305).
      const rows = body.gid === TIEN_LEN && table.players.length > 0
        ? [frames.tableRow(TIEN_LEN, this.poolOf(table.stake, table.seats), table.stake, this.servingSlot, table.seats, table.players.length)] : [];
      connection.send(frames.tableList(rows));
    } else if (body.cmd === 313) {
      if (body.gid !== TIEN_LEN || !STAKES.includes(body.b)) connection.send(frames.noRoom(313, NO_TABLE));
      else connection.send(frames.room(313, { rid: this.poolOf(body.b, body.Mu), sid: this.servingSlot, gid: TIEN_LEN, b: body.b, Mu: body.Mu }));
    } else if (body.cmd === 308 || body.cmd === 307) connection.send(frames.noRoom(body.cmd, NO_TABLE));
    else if (body.cmd === 303) connection.send(frames.invitable());
  }

  // §5.8 "Số bể": a number of its own range that says (stake, seats). The client only hands it back in JoinRoom.
  poolOf(stake, seats) { return POOL_BASE + STAKES.indexOf(stake) * 10 + (seats === 4 ? 4 : 2); }

  // [3,"Simms",rid,pwd] (GPM:94-102, 216-219).
  joinRoom(connection, rid, pwd) {
    if (this.script.onJoinRoom && this.script.onJoinRoom(connection, rid, pwd) === true) return;
    const table = this.table;
    const uid = String(connection.player.id);
    if (connection.slot !== table.slot) {
      connection.send(frames.joinRefused(BUSY));
      return;
    }
    let seat = table.seat(uid);
    if (rid >= POOL_BASE) {
      // A pool number: sat at the table (a seat already held is entered again — one table an account).
      if (seat === null) {
        seat = table.sit({ uid, dn: connection.player.displayName, gold: connection.player.gold, real: true, id: connection.player.id });
        this.toTable(frames.satDown(seat), seat);
      }
    } else if (rid !== table.rid || seat === null) {
      connection.send(frames.joinRefused('Bàn đã đóng.'));
      return;
    }
    this.bind(connection, seat);
    connection.send(frames.joined(table.rid));
    this.snapshotTo(seat);
  }

  // One seat, one socket: the newest wins, and the one replaced is told nothing (§5.9). The seat's ready flag goes with
  // the socket that set it.
  bind(connection, seat) {
    if (seat.bound !== null && seat.bound !== connection) seat.ready = false;
    seat.bound = connection;
  }

  // A 202 to a real seat and, at a waiting table, the cmd 5 of every seat that is ready (§5.10).
  snapshotTo(seat, options) {
    if (seat.bound === null) return;
    seat.bound.send(this.table.snapshot(seat.uid, options));
    if (this.auto.readyReplay && !this.table.playing) {
      for (const p of this.table.players) if (p.ready) seat.bound.send(frames.ready(p.uid));
    }
  }

  // [4,"Simms",rid] (GPM:221-227), by §5.12.
  leaveRoom(connection, rid) {
    if (this.script.onLeaveRoom && this.script.onLeaveRoom(connection, rid) === true) return;
    const table = this.table;
    const seat = this.seatOf(connection);
    if (seat === null || (seat.bound !== null && seat.bound !== connection)) {
      // No seat, or the seat is another socket's: this client goes back to the table list; the seat is not touched.
      connection.send(frames.left());
      return;
    }
    if (table.playing && seat.dealt) {
      connection.send(frames.leaveRefused());
      return;
    }
    // The seat's own socket, or — the seat having none — a socket of the player that has not entered again yet (§5.12):
    // the seat goes, and the one that asked is answered.
    const unbound = seat.bound === null;
    this.remove(seat.uid, '');
    if (unbound) connection.send(frames.left());
  }

  // A seat taken away (§5.12): unbound first, then ONE [4,true,0,0,0,text] to the socket it had, 200 t=2 to the others,
  // and the table handed on when it was the owner's.
  remove(uid, text = '') {
    const table = this.table;
    const seat = table.unseat(uid);
    if (seat === null) return;
    const socket = seat.bound;
    seat.bound = null;
    if (socket !== null) socket.send(frames.left(text));
    this.toTable(frames.gone(uid));
    if (seat.owner && table.players.length > 0) this.changeOwner(table.players[0].uid);
  }

  // §5.10: 203 to every seat, then a NEW 202, then the cmd 5 replays.
  changeOwner(uid, { snapshot = true } = {}) {
    this.table.handTo(uid);
    this.toTable(frames.owner(uid));
    if (snapshot) for (const seat of this.table.players) this.snapshotTo(seat);
  }

  // [5,"Simms",rid,{cmd,…}] (GPM:257-264, 329-360).
  roomCommand(connection, rid, body) {
    const seat = this.seatOf(connection);
    if (seat !== null && seat.bound !== connection && this.auto.closeUnboundCommand) {
      // §5.9: this player's seat is another socket's; this one is closed, to come back through the reconnect.
      connection.close(1012);
      return;
    }
    if (this.script.onRoomCommand && this.script.onRoomCommand(connection, rid, body) === true) return;
    if (seat === null || seat.bound !== connection) return;
    if (body.cmd === 5) {
      if (seat.owner || this.table.playing) return;       // the owner's cmd 5 is "start": the probe deals
      seat.ready = true;
      this.toTable(frames.ready(seat.uid));
    } else if (body.cmd === 102) {
      if (typeof body.mgs === 'string' && body.mgs.trim() !== '') this.toTable(frames.chat(seat.uid, body.mgs));
    } else if (body.cmd === 106) connection.send(frames.reported('Cảm ơn bạn. Thông tin đã được ghi nhận để kiểm tra.'));
  }

  // ---- what a probe makes happen ----
  // A frame to every real seat's socket but `except`.
  toTable(frame, except = null) {
    for (const seat of this.table.players) if (seat !== except && seat.bound !== null) seat.bound.send(frame);
  }

  toSeat(uid, frame) {
    const seat = this.table.seat(uid);
    return seat !== null && seat.bound !== null && seat.bound.send(frame);
  }

  // Another player sits down (a seat the probe plays itself).
  join({ uid, dn, gold }) {
    const seat = this.table.sit({ uid, dn, gold });
    this.toTable(frames.satDown(seat), seat);
    return seat;
  }

  setReady(uid) {
    this.table.seat(uid).ready = true;
    this.toTable(frames.ready(uid));
  }

  // A round dealt (§5.10): the owner and every ready seat are in; a real seat dealt in gets its 250, one not dealt in a
  // 202 gS:3 (it watches). `hands` gives a real seat's 13 codes by uid; the others hold 13 as a count.
  deal({ first, hands = {}, watchersSnapshot = true } = {}) {
    const table = this.table;
    table.playing = true;
    table.onTable = [];
    table.seen = [];
    for (const p of table.players) {
      p.dealt = p.owner || p.ready;
      p.ready = false;
      p.passed = false;
      p.toAct = p.uid === first;
      p.hand = p.dealt && hands[p.uid] ? sorted(hands[p.uid]) : null;
      p.left = p.dealt ? 13 : 0;
    }
    table.turnEndsAt = Date.now() + 20_000;
    const dealt = table.players.filter((p) => p.dealt).map((p) => p.uid);
    for (const p of table.players) {
      if (p.bound === null) continue;
      if (p.dealt) p.bound.send(frames.deal(p.hand, first, dealt));
      else if (watchersSnapshot) p.bound.send(table.snapshot(p.uid));
    }
    return dealt;
  }

  turn(next) {
    for (const p of this.table.players) p.toAct = p.uid === next;
    this.table.turnEndsAt = Date.now() + 20_000;
  }

  // A play and a pass, told to the table (the probe decides what is legal).
  play(uid, codes, next) {
    const seat = this.table.seat(uid);
    if (seat.hand) seat.hand = seat.hand.filter((code) => !codes.includes(code));
    seat.left -= codes.length;
    this.table.onTable = [...codes];
    this.table.seen.push(...codes);
    this.turn(next);
    this.toTable(frames.played(uid, codes, next));
  }

  pass(uid, next, { newTrick = false } = {}) {
    this.table.seat(uid).passed = true;
    if (newTrick) {
      this.table.onTable = [];
      for (const p of this.table.players) p.passed = false;
    }
    this.turn(next);
    this.toTable(frames.passed(uid, next));
  }

  // The round over, in the server's books: the 252 itself is the probe's to build and send.
  endRound() {
    const table = this.table;
    table.playing = false;
    table.onTable = [];
    table.seen = [];
    table.turnEndsAt = null;
    for (const p of table.players) Object.assign(p, { dealt: false, hand: null, left: 0, passed: false, toAct: false });
  }

  notice(uid, text) { this.notices.set(uid, [...(this.notices.get(uid) ?? []), text]); }

  // A new, empty table in the old one's place (the old one's sockets are told nothing).
  resetTable(options = {}) {
    this.table = new Table({ rid: this.table.rid + 1, slot: this.table.slot, ...options });
    return this.table;
  }

  // ---- waiting for the client ----
  // Resolves with the first frame of the wire log, from index `from` on, that the predicate takes; rejects after timeoutMs.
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

  // The card-game sockets open now, by slot (0 = the lobby's path).
  sockets(slot = null) { return [...this.zones].filter((z) => slot === null || z.slot === slot); }
}

export async function startTienLenWorld({ buildDir, port = 0 } = {}) {
  const world = new World();
  world.front = await startClientFront({ ...(buildDir ? { buildDir } : {}), port, world });
  // A closing is something the client did too: until() looks at it.
  const push = world.front.wire.push.bind(world.front.wire);
  world.front.wire.push = (...entries) => {
    const length = push(...entries);
    queueMicrotask(() => world.check());
    return length;
  };
  return world;
}
