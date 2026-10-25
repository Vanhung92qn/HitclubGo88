// The frames of a Tiến Lên table as the end-to-end harness needs them (tienlen-flow.mjs): read off a socket in either
// codec — JSON text, MessagePack bytes — and READ: each reader takes the body of a frame the server sent and gives the
// harness what it uses, or says which field is not what the contract writes (docs/HOP-DONG-TIEN-LEN.md §2-§6). A frame
// that a reader refuses is a finding of the run: a deal of twelve cards, a pass told as a play of no cards, a result
// that is neither a round played out nor a hand that won at the deal.
// The codec is the stub's own (stub/msgpack.mjs: maps, arrays, strings, booleans, null, integers — what the server
// writes); tienlen-frames.test.mjs holds it against the SERVER's bytes — every golden frame of the backend's tests
// (TienLenFramesTests.cs, TableFramesTests.cs), read where they are written.
// Pure: no I/O. Tested by tienlen-frames.test.mjs (node --test).
import { msgpackCodec } from './stub/msgpack.mjs';

const codec = msgpackCodec();

export const ZONE = 'Simms';

/** The commands of a table (HOP-DONG-TIEN-LEN §2-§6). */
export const CMD = { ERROR: 1, READY: 5, USER_INFO: 100, SEAT: 200, SNAPSHOT: 202, OWNER: 203, DEAL: 250, MOVE: 251, RESULT: 252, PLAY: 253, PASS: 254,
  TABLE_LIST: 300, MONEY: 310, FIND_ROOM: 313 };

/** Frame types the server sends (§1): 3 answers JoinRoom, 4 LeaveRoom, 5 carries {cmd,…}. */
export const TYPE = { LOG_IN: 1, LOG_OUT: 2, JOIN_ROOM: 3, LEAVE_ROOM: 4, EXTENSION: 5, PONG: 6, ROOM_PLUGIN: 5, ZONE_PLUGIN: 6, PING: 7 };

export class FrameError extends Error {}

/** A frame as a socket carried it — text or bytes (a Buffer, a typed array, a list of numbers) — or null when it is no frame. */
export function decode(payload) {
  try {
    const frame = typeof payload === 'string' ? JSON.parse(payload) : codec.decode(payload instanceof ArrayBuffer ? new Uint8Array(payload) : payload);
    return Array.isArray(frame) ? frame : null;
  } catch {
    return null;
  }
}

/** A frame for a socket of this codec: text for 'json', a list of byte values for 'msgpack' (it crosses into a page as it is). */
export function encode(frame, wire) {
  if (wire === 'json') return JSON.stringify(frame);
  if (wire === 'msgpack') return codec.encode(frame);
  throw new Error(`no such codec: ${wire}`);
}

/** What the harness's recorder keeps of a frame: its type, and for [5,{cmd,…}] (received) or [5|6,zone,x,{cmd,…}] (sent) the cmd and the body. */
export function describe(frame, direction) {
  if (!Array.isArray(frame)) return { type: null, cmd: null, body: null };
  const body = direction === 'sent' ? frame[3] : frame[1];
  const has = (frame[0] === 5 || (direction === 'sent' && frame[0] === 6)) && body !== null && typeof body === 'object' && !Array.isArray(body);
  return { type: frame[0], cmd: has && Number.isInteger(body.cmd) ? body.cmd : null, body: has ? body : null };
}

/** What a player sends at a table: [5,"Simms",rid,{cmd,…}] (§1). */
export const roomCommand = (rid, body) => [TYPE.ROOM_PLUGIN, ZONE, rid, body];

// ---- what a field must be ---------------------------------------------------------------------------------------------------------
const fail = (frame, text) => { throw new FrameError(`${frame}: ${text}`); };
const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);
function object(frame, value, name) {
  if (!isObject(value)) fail(frame, `${name} is not an object`);
  return value;
}
function uid(frame, value, name) {
  if (typeof value !== 'string' || value === '') fail(frame, `${name} is not a uid (a string): ${JSON.stringify(value)}`);
  return value;
}
function integer(frame, value, name, { min = Number.MIN_SAFE_INTEGER } = {}) {
  if (!Number.isSafeInteger(value) || value < min) fail(frame, `${name} is not a whole number${min === Number.MIN_SAFE_INTEGER ? '' : ` of ${min} or more`}: ${JSON.stringify(value)}`);
  return value;
}
function cards(frame, value, name, { min = 0, max = 13, exactly = null } = {}) {
  if (!Array.isArray(value)) fail(frame, `${name} is not a list of cards`);
  for (const code of value) if (!Number.isInteger(code) || code < 0 || code > 51) fail(frame, `${name} holds ${JSON.stringify(code)}, which is no card`);
  if (new Set(value).size !== value.length) fail(frame, `${name} holds a card twice: ${JSON.stringify(value)}`);
  if (exactly !== null && value.length !== exactly) fail(frame, `${name} has ${value.length} cards, not ${exactly}`);
  if (value.length < min || value.length > max) fail(frame, `${name} has ${value.length} cards`);
  return [...value];
}
function commandOf(body, cmd, frame) {
  if (!isObject(body) || body.cmd !== cmd) fail(frame, `not a ${cmd}: ${JSON.stringify(body).slice(0, 80)}`);
}

// ---- the readers ------------------------------------------------------------------------------------------------------------------
/**
 * 202 (§4): the table for one receiver. {stake, playing, turnMsLeft, seats, resultMs, players: [{uid, sit, name, money,
 * owner, ready, status, cardsLeft, cards}], resume, onTable}. status / cardsLeft are null in a waiting or watching
 * snapshot; cards is the receiver's own hand in a resume snapshot and null in every other row.
 */
export function readSnapshot(body) {
  const f = '202';
  commandOf(body, CMD.SNAPSHOT, f);
  if (body.gS !== 1 && body.gS !== 3) fail(f, `gS is ${JSON.stringify(body.gS)}, neither 1 (waiting) nor 3 (a round is on)`);
  if (body.Mu !== 2 && body.Mu !== 4) fail(f, `Mu is ${JSON.stringify(body.Mu)}, neither 2 nor 4`);
  if (!Array.isArray(body.ps) || body.ps.length < 1 || body.ps.length > body.Mu) fail(f, 'ps is not the rows of a table');
  const resume = body.re === 1;
  if (body.re !== undefined && !resume) fail(f, `re is ${JSON.stringify(body.re)}`);
  if (resume && body.gS !== 3) fail(f, 're: 1 on a table where no round is on');
  const players = body.ps.map((row, index) => {
    const name = `ps[${index}]`;
    object(f, row, name);
    if (typeof row.dn !== 'string') fail(f, `${name}.dn is not a string`);
    if (typeof row.a !== 'string') fail(f, `${name}.a is not a string`);
    if (typeof row.C !== 'boolean' || typeof row.r !== 'boolean') fail(f, `${name}.C / .r are not booleans`);
    if (!resume && (row.pS !== undefined || row.rmC !== undefined || row.cs !== undefined)) fail(f, `${name} carries pS, rmC or cs and the snapshot resumes nothing`);
    return {
      uid: uid(f, row.uid, `${name}.uid`), sit: integer(f, row.sit, `${name}.sit`, { min: 0 }), name: row.dn, money: integer(f, row.m, `${name}.m`, { min: 0 }),
      owner: row.C, ready: row.r,
      status: resume ? integer(f, row.pS, `${name}.pS`, { min: 0 }) : null,
      cardsLeft: resume ? integer(f, row.rmC, `${name}.rmC`, { min: 0 }) : null,
      cards: row.cs === undefined ? null : cards(f, row.cs, `${name}.cs`, { min: 1 }),
    };
  });
  if (new Set(players.map((p) => p.uid)).size !== players.length || new Set(players.map((p) => p.sit)).size !== players.length) fail(f, 'a uid or a seat twice in ps');
  if (players.some((p) => p.sit >= body.Mu)) fail(f, 'a seat beyond the table');
  if (resume && players.filter((p) => p.cards !== null).length !== 1) fail(f, `a resume snapshot carries ONE hand, not ${players.filter((p) => p.cards !== null).length}`);
  if (players.filter((p) => p.owner).length !== 1) fail(f, `${players.filter((p) => p.owner).length} rows own the table`);
  return { stake: integer(f, body.b, 'b', { min: 1 }), playing: body.gS === 3, turnMsLeft: integer(f, body.rmT, 'rmT', { min: 0 }), seats: body.Mu,
    resultMs: integer(f, body.tfeg, 'tfeg', { min: 1 }), players, resume, onTable: resume ? cards(f, body.ldc, 'ldc') : null };
}

/** 250 (§6.2): {cards — the receiver's thirteen —, first, dealt}. */
export function readDeal(body) {
  const f = '250';
  commandOf(body, CMD.DEAL, f);
  const hand = cards(f, body.cs, 'cs', { exactly: 13 });
  const first = uid(f, object(f, body.tP, 'tP').uid, 'tP.uid');
  if (!Array.isArray(body.lpi) || body.lpi.length < 2 || body.lpi.length > 4) fail(f, 'lpi is not the two to four seats dealt in');
  const dealt = body.lpi.map((one, index) => uid(f, one, `lpi[${index}]`));
  if (new Set(dealt).size !== dealt.length) fail(f, 'a uid twice in lpi');
  if (!dealt.includes(first)) fail(f, `tP.uid ${first} was not dealt in`);
  return { cards: hand, first, dealt };
}

/**
 * 251 (§6.3): a play {uid, pass: false, cards, chop, next} — chop is fP.mX, the amount on the frame of a chop, or null —
 * or a pass {uid, pass: true, next}. A pass is pS 2 and carries no cards at all: "a play of no cards" is refused.
 */
export function readMove(body) {
  const f = '251';
  commandOf(body, CMD.MOVE, f);
  const from = object(f, body.fP, 'fP');
  const who = uid(f, from.uid, 'fP.uid');
  const next = uid(f, object(f, body.tP, 'tP').uid, 'tP.uid');
  if (from.pS === 2) {
    if (from.dCs !== undefined) fail(f, 'a pass (pS 2) carries dCs');
    if (from.mX !== undefined) fail(f, 'a pass (pS 2) carries mX');
    return { uid: who, pass: true, next };
  }
  if (from.pS !== 1) fail(f, `fP.pS is ${JSON.stringify(from.pS)}, neither 1 (a play) nor 2 (a pass)`);
  const played = cards(f, from.dCs, 'fP.dCs');
  if (played.length === 0) fail(f, 'a play (pS 1) of no cards: a pass is pS 2 and has no dCs');
  for (const never of ['lm', 'rfu']) if (from[never] !== undefined) fail(f, `fP.${never} is never sent`);
  return { uid: who, pass: false, cards: played, chop: from.mX === undefined ? null : integer(f, from.mX, 'fP.mX', { min: 1 }), next };
}

/**
 * 252 (§6.6). With fP — a round played out: {instantWin: false, winner: {uid, lastPlay, money, net}, rows: [{uid, money,
 * net, cards}]}, the rows of the seats that did not go out. Without fP — a hand that won at the deal: {instantWin: true,
 * rows: [{uid, money, net, cards, kind}]}, a row for EVERY seat with its thirteen cards, kind (whR) on the winner's alone.
 */
export function readResult(body) {
  const f = '252';
  commandOf(body, CMD.RESULT, f);
  if (!Array.isArray(body.ps) || body.ps.length < 1 || body.ps.length > 4) fail(f, 'ps is not the rows of a result');
  if (body.sm !== undefined) fail(f, 'sm is never sent');
  const played = body.fP !== undefined;
  const rows = body.ps.map((row, index) => {
    const name = `ps[${index}]`;
    object(f, row, name);
    if (row.sm !== undefined) fail(f, `${name}.sm is never sent`);
    return { uid: uid(f, row.uid, `${name}.uid`), money: integer(f, row.m, `${name}.m`, { min: 0 }), net: integer(f, row.mX, `${name}.mX`),
      cards: cards(f, row.cs, `${name}.cs`, played ? { min: 1 } : {}),
      ...(played ? {} : { kind: row.whR === undefined ? null : integer(f, row.whR, `${name}.whR`, { min: 1 }) }) };
  });
  if (new Set(rows.map((row) => row.uid)).size !== rows.length) fail(f, 'a uid twice in ps');
  if (played) {
    const last = object(f, body.fP, 'fP');
    const winner = { uid: uid(f, last.uid, 'fP.uid'), lastPlay: cards(f, last.dCs, 'fP.dCs', { min: 1 }), money: integer(f, last.m, 'fP.m', { min: 0 }), net: integer(f, last.mX, 'fP.mX') };
    if (rows.some((row) => row.uid === winner.uid)) fail(f, `the seat that went out, ${winner.uid}, has a row in ps as well`);
    if (body.ps.some((row) => row.whR !== undefined)) fail(f, 'whR in a round that was played out');
    return { instantWin: false, winner, rows };
  }
  // No fP: the client deals the cards of its own row and shows the result — which only a hand won at the deal is.
  if (rows.length < 2) fail(f, 'no fP, and one row: neither a round played out nor a hand that won at the deal');
  const short = rows.find((row) => row.cards.length !== 13);
  if (short) fail(f, `no fP, and the row of ${short.uid} has ${short.cards.length} cards: neither a round played out (its fP is missing) nor a hand that won at the deal (thirteen cards a row)`);
  if (rows.filter((row) => row.kind !== null).length !== 1) fail(f, `no fP, and ${rows.filter((row) => row.kind !== null).length} rows carry whR: a hand that won at the deal names its one winner`);
  return { instantWin: true, rows };
}

/** cmd 5 (§5.3): the uid of the seat that is ready. */
export function readReady(body) {
  commandOf(body, CMD.READY, 'cmd 5');
  return uid('cmd 5', body.uid, 'uid');
}

/** cmd 1 (§12): the words. */
export function readError(body) {
  commandOf(body, CMD.ERROR, 'cmd 1');
  if (typeof body.mgs !== 'string') fail('cmd 1', 'mgs is not a string');
  return body.mgs;
}

/** cmd 100 (§2.5): {gold, safe, id, uid, name, lastRoom: {rid, sid, gid} | null}. */
export function readUserInfo(body) {
  const f = 'cmd 100';
  commandOf(body, CMD.USER_INFO, f);
  const wallet = object(f, body.As, 'As');
  if (typeof body.dn !== 'string') fail(f, 'dn is not a string');
  const lr = body.lr === undefined ? null : object(f, body.lr, 'lr');
  if (body.lg !== undefined) fail(f, 'lg is never sent');
  return { gold: integer(f, wallet.gold, 'As.gold', { min: 0 }), safe: integer(f, wallet.safe, 'As.safe', { min: 0 }), id: integer(f, body.id, 'id', { min: 1 }),
    uid: uid(f, body.uid, 'uid'), name: body.dn,
    lastRoom: lr === null ? null : { rid: integer(f, lr.rid, 'lr.rid', { min: 1 }), sid: integer(f, lr.sid, 'lr.sid', { min: 1 }), gid: integer(f, lr.gid, 'lr.gid', { min: 1 }) } };
}

/** cmd 310 (§2.5): {gold, safe}. */
export function readMoney(body) {
  const f = 'cmd 310';
  commandOf(body, CMD.MONEY, f);
  const wallet = object(f, body.As, 'As');
  return { gold: integer(f, wallet.gold, 'As.gold', { min: 0 }), safe: integer(f, wallet.safe, 'As.safe', { min: 0 }) };
}

/** cmd 313 (§2.3): {room: {rid, sid, gid, stake, seats}} — where to JoinRoom — or {message}: no room, and why. */
export function readRoomFound(body) {
  const f = 'cmd 313';
  commandOf(body, CMD.FIND_ROOM, f);
  if (body.ri === undefined) {
    if (typeof body.mgs !== 'string' || body.mgs === '') fail(f, 'neither ri nor words (mgs)');
    return { room: null, message: body.mgs };
  }
  const ri = object(f, body.ri, 'ri');
  if (typeof ri.gid !== 'number') fail(f, 'ri.gid is not a number: the client compares it with ===');
  return { message: null, room: { rid: integer(f, ri.rid, 'ri.rid', { min: 1 }), sid: integer(f, ri.sid, 'ri.sid', { min: 1 }), gid: integer(f, ri.gid, 'ri.gid', { min: 1 }),
    stake: integer(f, ri.b, 'ri.b', { min: 1 }), seats: integer(f, ri.Mu, 'ri.Mu', { min: 2 }) } };
}

/** JoinRoom's answer [3,ok,0,rid,text] (§3.1): {ok, rid, text}. */
export function readJoin(frame) {
  if (!Array.isArray(frame) || frame[0] !== TYPE.JOIN_ROOM || typeof frame[1] !== 'boolean' || frame.length !== 5) fail('[3]', `not a JoinRoom answer of five: ${JSON.stringify(frame).slice(0, 80)}`);
  if (typeof frame[4] !== 'string') fail('[3]', 'index 4 is not a string');
  return { ok: frame[1], rid: integer('[3]', frame[3], 'index 3', { min: 0 }), text: frame[4] };
}

/** LeaveRoom's answer, or the server's own removal, [4,ok,0,0,reason,text] (§3.2): {ok, reason, text} — always six, index 5 a string. */
export function readLeave(frame) {
  if (!Array.isArray(frame) || frame[0] !== TYPE.LEAVE_ROOM || typeof frame[1] !== 'boolean' || frame.length !== 6) fail('[4]', `not a LeaveRoom answer of six: ${JSON.stringify(frame).slice(0, 80)}`);
  if (typeof frame[5] !== 'string') fail('[4]', 'index 5 is not a string');
  return { ok: frame[1], reason: integer('[4]', frame[4], 'index 4', { min: 0 }), text: frame[5] };
}
