// A stand-in for the card-table server at a Mậu Binh table (gid 4), for the REAL client (e2e/probes/b*.mjs): the lobby
// commands of gid 4, the Binh shape of 202, and the round's frames 600-607, in both codecs — every field shaped from
// docs/HOP-DONG-MAU-BINH.md, which names the client line that reads it. Client sources under Client/assets/;
// abbreviations as in the contract: BV binh/…/AloneBinhFullScreenGameView.ts · BM binh/…/AloneBinhMessageManager.ts ·
// PK poker/…/AlonePokerFullScreenGameView.ts (BaseBettingGame) · TLV / TIV base-tableview/…/{TableListView,TableItemView}.ts.
//
// It extends the Tiến Lên world (tienlen-world.mjs: login, lobby, rooms, sockets, the wire log — untouched) and, like it,
// exists for the CLIENT's benefit only: a probe plays the other seats itself and decides every result. It is not a
// design of the server — no money, no rules; what the server will do is docs/THIET-KE-MAU-BINH.md §4, which these frames
// try out before it is built.
// Hidden cards: a hand goes only to its own seat (600.cs, the receiver's own row of a resume 202); a seat not dealt gets
// `cs: []` (HOP-DONG §5.2); the others' cards appear in a 602 alone.
import { Table, World, frames as tienLenFrames } from './tienlen-world.mjs';
import { startClientFront } from './client-front.mjs';

export const BINH = 4;                                     // Define.ts GameID.BINH
export const POOL_BASE = 2_000_000_000;
export const STAKES = [100, 500, 1e3, 2e3, 5e3, 1e4, 2e4, 5e4, 1e5, 2e5, 5e5, 1e6];   // CreateTablePopup.ts:88 bet_mapping_2
export const ARRANGE_MS = 60_000;                          // BV:690: the client counts 60 s whatever the server says
export const COUNTDOWN_MS = 7_000;                         // 607 T, as measured on Go88's wire

/** The probes' self-test (CLAUDE.md §4): the stub wrong in exactly one way (BINH_STUB_MUTATION), and the probe that must say CHANGED. */
export const STUB_MUTATIONS = {
  'gs3-while-arranging': ['B3', "a 202 of a running round says gS 3 (Tiến Lên's code) instead of 4"],
  'deal-in-client-order': ['B1', 'a 600 carries the hand reversed (the client’s own order, not wire order)'],
  'r1-on-submit': ['B1', 'the echo of Xếp Xong to the seat itself carries r:1'],
  'no-fi': ['B3', 'a 202 of the result phase carries no fi'],
};
const MUTATION = process.env.BINH_STUB_MUTATION || 'none';

// ---- frames of the Binh table, each with the client line that reads it ------------------------------------------------------------
export const frames = {
  ...tienLenFrames,
  // cmd 204 (BM:136-141): no field; a seated client answers cmd 5 (the owner always, the others when "Tự động sẵn sàng").
  promptReady: () => [5, { cmd: 204 }],
  // cmd 607 (BM:136 → PK:677-689): T in ms, the table's countdown before the deal.
  countdown: (ms) => [5, { cmd: 607, T: ms }],
  // cmd 600 (BM:133-135, BV:516-691): cs the receiver's 13 codes in wire order (or [] when not dealt), lpi the uids dealt.
  deal: (cs, dealt) => [5, { cmd: 600, cs, lpi: dealt }],
  // cmd 603 (BM:136, BV:1099-1202, 2300-2336): uid, iar (true: done, false: arranging again), r only to the declarer.
  arranged: (uid, iar, r) => [5, { cmd: 603, uid, iar, ...(r === undefined ? {} : { r }) }],
  // cmd 1 c 600 (BM:142-144): "Báo Binh không thành công!".
  declareRefused: () => [5, { cmd: 1, c: 600 }],
  // cmd 602 (BV:834-1086): hb, hsc, hsh, hsl and ps[{uid, cs, gr[3][{sc, uid}], psh, psl, rp, tp, rr?, mX, m}].
  finished: (body) => [5, { cmd: 602, ...body }],
};

// ---- one Binh table ------------------------------------------------------------------------------------------------------------------
// A seat as the Tiến Lên table's, plus in a round {dealt, cs (a real seat's codes, wire order), submitted, declared (an rr)}.
export class BinhTable extends Table {
  constructor({ rid = 4711, slot = 1, stake = 1000, seats = 4 } = {}) {
    super({ rid, slot, stake, seats });
    this.gid = BINH;
    this.phase = 'waiting';       // 'waiting' | 'arranging' | 'result': gS 1 / 4 / 5
    this.countdownEndsAt = null;  // a 607 running
    this.arrangeEndsAt = null;
    this.resultEndsAt = null;
    this.lastFinish = null;       // the 602's body, for a 202 of the result phase (fi)
  }

  get playing() { return this.phase !== 'waiting'; }

  set playing(value) {
    // The Tiến Lên world writes this flag; a Binh table keeps its own phase.
    if (value === false) this.phase = 'waiting';
  }

  // cmd 202 for ONE receiver (BM:64-104; HOP-DONG §2): gS 1 waiting (rmT ms left of a 607, or 0), 4 arranging (rmT ms
  // left of the 60 s), 5 result (rmT ms left of the result phase, fi its 602). A receiver dealt into the round being
  // ARRANGED gets re:true and — in ITS row alone — cs and rr; the result phase's 202 is the table's, the same for every
  // seat, with no re (as the server tells it: MauBinhFrames.TableSnapshot). Rows: uid, sit, dn, m, C, a, r (SHOWN by this client: PPV:150-152), pi
  // (dealt into the running round, BM:83), pS (2 arranging, 3 done; BV:396-401).
  snapshot(forUid, { resume = true } = {}) {
    const me = this.seat(forUid);
    const now = Date.now();
    const resumed = this.phase === 'arranging' && resume && me !== null && me.dealt;
    const rows = this.players.map((p) => ({
      uid: p.uid, sit: p.sit, dn: p.dn, m: p.gold, C: p.owner, a: p.avatar, r: p.ready,
      pi: this.playing && p.dealt, pS: this.playing && p.dealt ? (p.submitted ? 3 : 2) : 0,
      ...(resumed && p === me ? { cs: [...me.cs], ...(me.declared ? { rr: me.declared } : {}) } : {}),
    }));
    const left = (until) => (until === null ? 0 : Math.max(0, until - now));
    const gS = this.phase === 'arranging' ? (MUTATION === 'gs3-while-arranging' ? 3 : 4) : this.phase === 'result' ? 5 : 1;
    const rmT = this.phase === 'arranging' ? left(this.arrangeEndsAt) : this.phase === 'result' ? left(this.resultEndsAt) : left(this.countdownEndsAt);
    return [5, { cmd: 202, b: this.stake, gS, rmT, aid: 1, Mu: this.seats, hpwd: false, ps: rows,
      ...(resumed ? { re: true } : {}), ...(this.phase === 'result' && this.lastFinish && MUTATION !== 'no-fi' ? { fi: this.lastFinish } : {}) }];
  }
}

export class MauBinhWorld extends World {
  constructor() {
    super();
    this.table = new BinhTable();
    // What the world does by itself, each a probe's control may turn off.
    this.auto = {
      ...this.auto,
      echoArrange: true,        // 603 / 604 echoed as 603 to the table (HOP-DONG §5.4)
      countdownWhenTwoReady: false, // a 607 once two seats are ready (THIET-KE §4.1, item 4)
    };
    // 605's answer: the rr the probe says the hand is, or null to refuse it (the stub knows no rules).
    this.declareAs = null;
    // What the client sent in the room, as {at, uid, cmd, body}, for a probe to read.
    this.roomLog = [];
  }

  // [6,"Simms","channelPlugin",{cmd,…}] for gid 4: one row a stake (TLV:390-412 draws only what comes), 313 with Mu 0.
  lobbyCommand(connection, body) {
    if (this.script.onLobbyCommand && this.script.onLobbyCommand(connection, body) === true) return;
    const table = this.table;
    if (body.cmd === 300 && body.gid === BINH) {
      const rows = STAKES.map((stake) => tienLenFrames.tableRow(BINH, this.poolOf(stake), stake, this.servingSlot, 4,
        stake === table.stake ? table.players.length : 0));
      connection.send(frames.tableList(rows));
    } else if (body.cmd === 313 && body.gid === BINH) {
      if (!STAKES.includes(body.b) || !(body.Mu === 0 || body.Mu === 4 || body.Mu === undefined)) connection.send(frames.noRoom(313, 'Mức cược này chưa mở.'));
      else connection.send(frames.room(313, { rid: this.poolOf(body.b), sid: this.servingSlot, gid: BINH, b: body.b, Mu: 4 }));
    } else super.lobbyCommand(connection, body);
  }

  poolOf(stake) { return POOL_BASE + STAKES.indexOf(stake) * 10 + 4; }

  // A 202 to a real seat and, at a waiting table, the cmd 5 of every seat that is ready (as Tiến Lên; harmless here).
  snapshotTo(seat, options) {
    if (seat.bound === null) return;
    seat.bound.send(this.table.snapshot(seat.uid, options));
    if (this.auto.readyReplay && !this.table.playing) {
      for (const p of this.table.players) if (p.ready) seat.bound.send(frames.ready(p.uid));
    }
  }

  // [5,"Simms",rid,{cmd,…}] at a Binh table.
  roomCommand(connection, rid, body) {
    const seat = this.seatOf(connection);
    if (seat !== null && seat.bound !== connection && this.auto.closeUnboundCommand) {
      connection.close(1012);
      return;
    }
    if (seat !== null) this.roomLog.push({ at: Date.now(), uid: seat.uid, cmd: body.cmd, body });
    if (this.script.onRoomCommand && this.script.onRoomCommand(connection, rid, body) === true) return;
    if (seat === null || seat.bound !== connection) return;
    const table = this.table;
    if (body.cmd === 5) {
      // BMS:43-45: the SAME command from every seat, the owner's included — here it is "ready", never "start".
      if (table.playing) return;
      if (seat.ready) {
        connection.send(frames.ready(seat.uid));
        return;
      }
      seat.ready = true;
      this.toTable(frames.ready(seat.uid));
      if (this.auto.countdownWhenTwoReady && table.countdownEndsAt === null && table.players.filter((p) => p.ready).length >= 2) this.countdown();
    } else if (body.cmd === 698) {
      // PK:1943-1959: the owner's BẮT ĐẦU. What it starts is the probe's to decide (script.onRoomCommand).
    } else if (body.cmd === 606) {
      if (table.phase === 'arranging' && seat.dealt && !seat.submitted && Array.isArray(body.cs)) seat.cs = [...body.cs];
    } else if (body.cmd === 603) {
      if (table.phase !== 'arranging' || !seat.dealt || seat.submitted) return;
      if (Array.isArray(body.cs)) seat.cs = [...body.cs];
      seat.submitted = true;
      if (this.auto.echoArrange && MUTATION === 'r1-on-submit') {
        connection.send(frames.arranged(seat.uid, true, 1));
        this.toTable(frames.arranged(seat.uid, true), seat);
      } else if (this.auto.echoArrange) this.toTable(frames.arranged(seat.uid, true));
    } else if (body.cmd === 604) {
      if (table.phase !== 'arranging' || !seat.submitted || seat.declared) return;
      seat.submitted = false;
      if (this.auto.echoArrange) this.toTable(frames.arranged(seat.uid, false));
    } else if (body.cmd === 605) {
      if (table.phase !== 'arranging' || !seat.dealt || seat.submitted) return;
      if (this.declareAs === null) {
        connection.send(frames.declareRefused());
        return;
      }
      seat.cs = [...body.cs];
      seat.submitted = true;
      seat.declared = this.declareAs;
      // r to the declarer alone; the others learn only that the seat is done (HOP-DONG §5.4).
      connection.send(frames.arranged(seat.uid, true, this.declareAs));
      this.toTable(frames.arranged(seat.uid, true), seat);
    } else if (body.cmd === 102) {
      if (typeof body.mgs === 'string' && body.mgs.trim() !== '') this.toTable(frames.chat(seat.uid, body.mgs));
    }
  }

  // ---- what a probe makes happen ----
  promptReady() { this.toTable(frames.promptReady()); }

  countdown(ms = COUNTDOWN_MS) {
    this.table.countdownEndsAt = Date.now() + ms;
    this.toTable(frames.countdown(ms));
  }

  // A round dealt: the ready seats are in (the owner too when ready). A real seat dealt in gets its 600 with its cs; a
  // real seat left out gets cs []. `hands` gives a real seat's 13 codes by uid (wire order).
  deal({ hands = {}, also = [] } = {}) {
    const table = this.table;
    table.phase = 'arranging';
    table.countdownEndsAt = null;
    table.arrangeEndsAt = Date.now() + ARRANGE_MS;
    for (const p of table.players) {
      p.dealt = p.ready || also.includes(p.uid);
      p.ready = false;
      p.submitted = false;
      p.declared = null;
      p.cs = p.dealt && hands[p.uid] ? [...hands[p.uid]] : null;
    }
    const dealt = table.players.filter((p) => p.dealt).map((p) => p.uid);
    for (const p of table.players) {
      const cs = p.dealt && p.cs ? (MUTATION === 'deal-in-client-order' ? [...p.cs].reverse() : p.cs) : [];
      if (p.bound !== null) p.bound.send(frames.deal(cs, dealt));
    }
    return dealt;
  }

  // The round's result: the 602 to every real seat, and the result phase on the table's clock. Every seat's money is
  // the 602's m from now on — as the server's rows are what its settlement wrote (MauBinhTableTests: the 202 of the
  // result phase carries m = the 602's m).
  finish(body, resultMs) {
    const table = this.table;
    table.phase = 'result';
    table.lastFinish = body;
    table.resultEndsAt = Date.now() + resultMs;
    for (const row of body.ps) {
      const seat = table.seat(row.uid);
      if (seat !== null) seat.gold = row.m;
    }
    this.toTable(frames.finished(body));
  }

  endRound() {
    const table = this.table;
    table.phase = 'waiting';
    table.lastFinish = null;
    table.arrangeEndsAt = null;
    table.resultEndsAt = null;
    for (const p of table.players) Object.assign(p, { dealt: false, cs: null, submitted: false, declared: null });
  }

  resetTable(options = {}) {
    this.table = new BinhTable({ rid: this.table.rid + 1, slot: this.table.slot, ...options });
    return this.table;
  }
}

export async function startMauBinhWorld({ buildDir, port = 0 } = {}) {
  const world = new MauBinhWorld();
  world.front = await startClientFront({ ...(buildDir ? { buildDir } : {}), port, world });
  const push = world.front.wire.push.bind(world.front.wire);
  world.front.wire.push = (...entries) => {
    const length = push(...entries);
    queueMicrotask(() => world.check());
    return length;
  };
  return world;
}
