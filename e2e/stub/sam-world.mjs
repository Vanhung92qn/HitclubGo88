// A stand-in for the card-table server at a SÂM LỐC table (gid 2), for the REAL client (e2e/sam-probes): the world of
// tienlen-world.mjs — its lobby, its room frames, its sockets in both codecs — with what is Sâm's put in Tiến Lên's place,
// every field naming the client line that reads it (docs/HOP-DONG-SAM-LOC.md; SFS = Client/assets/sam/_restored_scripts/
// r000/SamFullScreenGameView.ts, TLV = base-tableview/_restored_scripts/r000/TableListView.ts).
//
// Like its parent it exists for the CLIENT's benefit only: it answers what a probe needs answered and is told what to send
// at every step; it is NOT a design of the server: no money, no rules (a probe plays the other seats itself), one table.
// Hidden cards: a hand goes only to its own seat (700.cs, the receiver's own row of a resume 202); the other seats of a
// round exist here as a COUNT, and get their cards only when a probe ends the round (701).
import { startClientFront } from './client-front.mjs';
import { POOL_BASE, STAKES, Table, World, frames, sorted } from './tienlen-world.mjs';

export const SAM = 2;                      // Define.ts:355 GameID.SAM
export const HAND = 10;                    // SFS:1310: the declaring starts when the tenth card has landed
export const TFBS_MS = 10_000;             // what the server tells (docs/HOP-DONG-SAM-LOC.md §3.1)
const NO_TABLE = 'Chưa có bàn chơi cho game này.';

// ---- Sâm's frames, each field with the client line that reads it ---------------------------------------------------------------
export const samFrames = {
  // SFS:772-779: cs — the receiver's ten codes, drawn in the order given; lpi — every uid dealt in. No tP: who leads is told
  // by the 703 that opens the play.
  deal: (hand, dealt) => [5, { cmd: 700, cs: [...hand], lpi: [...dealt] }],
  // SFS:831-834: a seat said "Không Sâm".
  declined: (uid) => [5, { cmd: 702, uid }],
  // SFS:784-791: no fP — the asking is over, tP.uid leads; tP.ib PRESENT (whatever its value) shows "Báo Sâm" at that seat.
  opened: (uid, ib = undefined) => [5, { cmd: 703, tP: { uid, ...(ib === undefined ? {} : { ib }) } }],
  // SFS:792-805: fP.pS 1, dCs, mX above 0 = a chop's +/- effect; tP.uid acts next.
  played: (uid, cards, next, mX = null) => [5, { cmd: 703, fP: { uid, pS: 1, dCs: [...cards], ...(mX === null ? {} : { mX }) }, tP: { uid: next } }],
  // SFS:806-810: fP.pS 2.
  passed: (uid, next) => [5, { cmd: 703, fP: { uid, pS: 2 }, tP: { uid: next } }],
  // SFS:812-830, 985-1114: fP = the seat whose play ended the round (its dCs is drawn as a play, then it is the first result
  // row); ps = every other seat dealt in. A row: uid, m, mX, cs, lt, wcr.
  finished: (fP, rows) => [5, { cmd: 701, fP, ps: rows }],
  // No fP: a win at the deal — the client deals from its own row's cs, then shows the result.
  instantWin: (rows) => [5, { cmd: 701, ps: rows }],
};

// ---- one Sâm table ------------------------------------------------------------------------------------------------------------------
// A seat as the parent's, and in a round also its answer to "Báo Sâm?" ('none' | 'declined' | 'declared').
export class SamTable extends Table {
  constructor({ tfbs = TFBS_MS, seats = 2, ...options } = {}) {
    super({ seats, ...options });
    this.gid = SAM;
    this.tfbs = tfbs;              // null: the 202s carry no tfbs at all (probe P2)
    this.phase = 'waiting';        // 'declaring' | 'playing'
    this.declarer = null;
    this.declaringEndsAt = null;
  }

  // cmd 202 for ONE receiver (SFS:674-748): the parent's fields, tfbs (SFS:691-693), and — for a seat dealt into the round
  // that resumes it — gS 3 while the seats are asked (with icbs on a row that declined: SFS:858-880), gS 4 while they play
  // (with ib on the declarer's row: SFS:731-746). A seat not dealt in gets gS 3 without re: it watches.
  snapshot(forUid, { resume = true } = {}) {
    const me = this.seat(forUid);
    const running = this.phase !== 'waiting';
    const resumed = running && resume && me !== null && me.dealt;
    const declaring = this.phase === 'declaring';
    const rows = this.players.map((p) => ({
      uid: p.uid, sit: p.sit, dn: p.dn, m: p.gold, C: p.owner, a: p.avatar, r: p.ready,
      pS: !running || !p.dealt || declaring ? (running && p.dealt ? 1 : 0) : p.toAct ? 3 : p.passed ? 2 : 1,
      rmC: running && p.dealt ? (p.hand ? p.hand.length : p.left) : 0,
      ...(resumed && p === me ? { cs: [...me.hand] } : {}),
      ...(resumed && declaring && p.answer === 'declined' ? { icbs: true } : {}),
      ...(resumed && !declaring && p.uid === this.declarer ? { ib: true } : {}),
    }));
    const endsAt = declaring ? this.declaringEndsAt : this.turnEndsAt;
    const left = running && endsAt !== null ? Math.max(0, Math.min(20_000, endsAt - Date.now())) : 0;
    return [5, { cmd: 202, b: this.stake, gS: !running ? 1 : resumed && !declaring ? 4 : 3, rmT: resumed ? left : 0, aid: 1, Mu: this.seats, hpwd: false,
      tfeg: this.resultMs, ...(this.tfbs === null ? {} : { tfbs: this.tfbs }), ps: rows, ...(resumed ? { re: 1, ldc: [...this.onTable] } : {}) }];
  }
}

// ---- the world ------------------------------------------------------------------------------------------------------------------------
export class SamWorld extends World {
  constructor() {
    super();
    this.table = new SamTable();
  }

  // [6,"Simms","channelPlugin",{cmd,…}]: the parent's, with Sâm's gid and its tables of two and five seats (TLV:285-290).
  lobbyCommand(connection, body) {
    if (this.script.onLobbyCommand && this.script.onLobbyCommand(connection, body) === true) return;
    const table = this.table;
    if (body.cmd === 300) {
      const rows = body.gid === SAM && table.players.length > 0
        ? [frames.tableRow(SAM, this.poolOf(table.stake, table.seats), table.stake, this.servingSlot, table.seats, table.players.length)] : [];
      connection.send(frames.tableList(rows));
    } else if (body.cmd === 313) {
      if (body.gid !== SAM || !STAKES.includes(body.b)) connection.send(frames.noRoom(313, NO_TABLE));
      else connection.send(frames.room(313, { rid: this.poolOf(body.b, body.Mu), sid: this.servingSlot, gid: SAM, b: body.b, Mu: body.Mu }));
    } else {
      super.lobbyCommand(connection, body);
    }
  }

  poolOf(stake, seats) { return POOL_BASE + STAKES.indexOf(stake) * 10 + seats; }

  resetTable(options = {}) {
    this.table = new SamTable({ rid: this.table.rid + 1, slot: this.table.slot, tfbs: this.table.tfbs, ...options });
    return this.table;
  }

  // A round dealt: the owner and every ready seat are in; a real seat dealt in gets its 700, one not dealt in a 202 gS 3
  // (it watches). `hands` gives a real seat's ten codes by uid; the others hold ten as a count. The seats are asked.
  deal({ hands = {}, declaringMs = 13_500, watchersSnapshot = true } = {}) {
    const table = this.table;
    table.playing = true;
    table.phase = 'declaring';
    table.declarer = null;
    table.onTable = [];
    table.seen = [];
    table.declaringEndsAt = Date.now() + declaringMs;
    table.turnEndsAt = null;
    for (const p of table.players) {
      p.dealt = p.owner || p.ready;
      p.ready = false;
      p.passed = false;
      p.toAct = false;
      p.answer = 'none';
      p.hand = p.dealt && hands[p.uid] ? sorted(hands[p.uid]) : null;
      p.left = p.dealt ? HAND : 0;
    }
    const dealt = table.players.filter((p) => p.dealt).map((p) => p.uid);
    for (const p of table.players) {
      if (p.bound === null) continue;
      if (p.dealt) p.bound.send(samFrames.deal(p.hand, dealt));
      else if (watchersSnapshot) p.bound.send(table.snapshot(p.uid));
    }
    return dealt;
  }

  // A seat says "Không Sâm": 702 to the table.
  decline(uid) {
    this.table.seat(uid).answer = 'declined';
    this.toTable(samFrames.declined(uid));
  }

  // The asking over: `leader` leads, and is the declarer when `declared`.
  open(leader, { declared = false } = {}) {
    const table = this.table;
    table.phase = 'playing';
    table.declarer = declared ? leader : null;
    if (declared) table.seat(leader).answer = 'declared';
    this.turn(leader);
    this.toTable(samFrames.opened(leader, declared ? true : undefined));
  }

  play(uid, codes, next, mX = null) {
    const seat = this.table.seat(uid);
    if (seat.hand) seat.hand = seat.hand.filter((code) => !codes.includes(code));
    seat.left -= codes.length;
    this.table.onTable = [...codes];
    this.table.seen.push(...codes);
    this.turn(next);
    this.toTable(samFrames.played(uid, codes, next, mX));
  }

  pass(uid, next, { newTrick = false } = {}) {
    this.table.seat(uid).passed = true;
    if (newTrick) {
      this.table.onTable = [];
      for (const p of this.table.players) p.passed = false;
    }
    this.turn(next);
    this.toTable(samFrames.passed(uid, next));
  }

  endRound() {
    super.endRound();
    this.table.phase = 'waiting';
    this.table.declarer = null;
    this.table.declaringEndsAt = null;
  }
}

export async function startSamWorld({ buildDir, port = 0 } = {}) {
  const world = new SamWorld();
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
