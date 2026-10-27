// The frames of a Phỏm table as the end-to-end harness needs them (phom-flow.mjs): each reader takes the body of a frame
// the server sent and gives the harness what it uses, or says which field is not what the contract writes
// (docs/HOP-DONG-PHOM.md §4-§7). A frame a reader refuses is a finding of the run: a card in a frame that is no card, a
// discard told as a list (the client would read A♠), a 204 at all (the owner's client would start the round by itself),
// a moved card (cmc: the owner chose no "chuyển bài"), a place the first release never sends.
// The shared frames of a table (202's common part, 200, 203, 5, 102, 310, 100) are tienlen-frames.mjs's: the frame is one.
// Pure: no I/O. Tested by phom-frames.test.mjs (node --test). Until the host is plugged in, the frames of the tests are
// written from the contract; at the plug-in step they are held against the server's golden frames, as Tiến Lên's are.

export const PHOM = 8; // AloneConfig.ts:27

/** The commands of a Phỏm table (AlonePhomMessageCode.ts:16-24; Define.ts:1156-1189 for the shared ones). */
export const CMD = { ERROR: 1, READY: 5, SNAPSHOT: 202, READY_COUNTDOWN: 204, DEAL: 850, TURN: 851, DRAW: 852, EAT: 853, LAY: 854, RESULT: 855,
  SEND: 856, DISCARD: 857, DECLARE: 858 };

/** The client's own words for the error codes of cmd 1 (AlonePhomMessageManager.ts:201). */
export const ERROR_WORDS = { 400: 'Ăn bài không hợp lệ!', 401: 'Ù không hợp lệ!', 402: 'Hạ phỏm không hợp lệ!', 403: 'Gửi bài không hợp lệ!',
  405: 'Đánh bài không hợp lệ!', 406: 'Phải hạ trước khi đánh bài!' };

export class FrameError extends Error {}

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
function card(frame, value, name) {
  if (!Number.isInteger(value) || value < 0 || value > 51) fail(frame, `${name} is not ONE card (0 to 51): ${JSON.stringify(value)}`);
  return value;
}
function cards(frame, value, name, { min = 0, max = 10 } = {}) {
  if (!Array.isArray(value)) fail(frame, `${name} is not a list of cards`);
  value.forEach((code, index) => card(frame, code, `${name}[${index}]`));
  if (new Set(value).size !== value.length) fail(frame, `${name} holds a card twice: ${JSON.stringify(value)}`);
  if (value.length < min || value.length > max) fail(frame, `${name} has ${value.length} cards`);
  return [...value];
}
function integer(frame, value, name, { min = Number.MIN_SAFE_INTEGER } = {}) {
  if (!Number.isSafeInteger(value) || value < min) fail(frame, `${name} is not a whole number of ${min} or more: ${JSON.stringify(value)}`);
  return value;
}
function flag(frame, value, name) {
  if (value !== undefined && typeof value !== 'boolean') fail(frame, `${name} is not a boolean`);
  return value === true;
}
function commandOf(body, cmd, frame) {
  if (!isObject(body) || body.cmd !== cmd) fail(frame, `not a ${cmd}: ${JSON.stringify(body).slice(0, 80)}`);
}
function melds(frame, value, name, { min = 1 } = {}) {
  if (!Array.isArray(value) || value.length < min) fail(frame, `${name} is not a list of melds`);
  return value.map((meld, index) => {
    object(frame, meld, `${name}[${index}]`);
    return { id: meld.meid === undefined ? null : integer(frame, meld.meid, `${name}[${index}].meid`, { min: 1 }), cards: cards(frame, meld.cs, `${name}[${index}].cs`, { min: 3 }) };
  });
}

// ---- the readers ------------------------------------------------------------------------------------------------------------------
/** 204: never. The owner's client answers it with cmd 5 — it would start the round (AlonePhomMessageManager.ts:192-197). */
export function refuseReadyCountdown(body) {
  if (isObject(body) && body.cmd === CMD.READY_COUNTDOWN) fail('204', 'a Phỏm server never sends 204: the owner\'s client would start the round');
}

/** 850 (§5.3): {hand — nine or ten —, first, dealt, mayDeclare}. */
export function readDeal(body) {
  const f = '850';
  commandOf(body, CMD.DEAL, f);
  const hand = cards(f, body.cs, 'cs', { min: 9 });
  const first = uid(f, object(f, body.tP, 'tP').uid, 'tP.uid');
  if (!Array.isArray(body.lpi) || body.lpi.length < 2 || body.lpi.length > 4) fail(f, 'lpi is not the two to four seats dealt in');
  const dealt = body.lpi.map((one, index) => uid(f, one, `lpi[${index}]`));
  if (new Set(dealt).size !== dealt.length || !dealt.includes(first)) fail(f, 'lpi has a uid twice or not the first seat');
  // ps (the seats' money) is read by the client when it is there (PFS:772-778); this server leaves it out: the number under
  // a name does not move at the deal.
  if (body.ps !== undefined) fail(f, 'ps: the server sends no money with the deal');
  return { hand, first, dealt, mayDeclare: flag(f, body.cfl, 'cfl') };
}

/** 851 (§5.3): {discarder, card, next, mayEat} — mayEat is null when the frame says nothing of the eat button. */
export function readTurn(body) {
  const f = '851';
  commandOf(body, CMD.TURN, f);
  const from = object(f, body.fP, 'fP');
  return { discarder: uid(f, from.uid, 'fP.uid'), card: card(f, from.dCs, 'fP.dCs'), next: uid(f, object(f, body.tP, 'tP').uid, 'tP.uid'),
    mayEat: body.ssc === undefined ? null : flag(f, body.ssc, 'ssc') };
}

/** 852 (§5.3): {uid, card — the drawer's frame only, else null —, noMeld}. */
export function readDraw(body) {
  const f = '852';
  commandOf(body, CMD.DRAW, f);
  return { uid: uid(f, body.uid, 'uid'), card: body.cs === undefined ? null : card(f, body.cs, 'cs'), noMeld: flag(f, body.mom, 'mom') };
}

/** 853 (§5.3): {eater, victim, amount, card, final}. No card is ever moved: cmc is refused. */
export function readEat(body) {
  const f = '853';
  commandOf(body, CMD.EAT, f);
  if (body.cmc !== undefined) fail(f, 'cmc: no card is moved when one is eaten (no "chuyển bài")');
  const from = object(f, body.fP, 'fP');
  const eater = uid(f, from.uid, 'fP.uid');
  const victim = uid(f, from.puid, 'fP.puid');
  if (eater === victim) fail(f, 'a seat eats its own discard');
  return { eater, victim, amount: integer(f, from.mX, 'fP.mX', { min: 1 }), card: card(f, body.cs, 'cs'), final: flag(f, body.ic, 'ic') };
}

/** 854 (§5.3): {uid, melds: [{id, cards}]}. */
export function readLay(body) {
  const f = '854';
  commandOf(body, CMD.LAY, f);
  const laid = melds(f, body.mes, 'mes');
  if (laid.some((meld) => meld.id === null)) fail(f, 'a meld laid without its meid');
  return { uid: uid(f, body.uid, 'uid'), melds: laid };
}

/** 856 (§5.3): {uid, sends: [{meld, card}]} — each card ONE number. */
export function readSend(body) {
  const f = '856';
  commandOf(body, CMD.SEND, f);
  if (!Array.isArray(body.aMs) || body.aMs.length === 0) fail(f, 'aMs is not the cards sent');
  return { uid: uid(f, body.uid, 'uid'),
    sends: body.aMs.map((one, index) => ({ meld: integer(f, object(f, one, `aMs[${index}]`).meid, `aMs[${index}].meid`, { min: 1 }), card: card(f, one.cs, `aMs[${index}].cs`) })) };
}

/**
 * 855 (§5.3): {last: {uid, kind: 'win', melds} | {uid, kind: 'discard', card}, seats: [{uid, net, place, money, points, cards}]}.
 * The two forms of fP this server sends; pS 2, 3 and 7 the client knows are never sent, nor the place 13.
 */
export function readResult(body) {
  const f = '855';
  commandOf(body, CMD.RESULT, f);
  const from = object(f, body.fP, 'fP');
  const who = uid(f, from.uid, 'fP.uid');
  let last;
  if (from.pS === 6) last = { uid: who, kind: 'win', melds: melds(f, from.lCs, 'fP.lCs', { min: 0 }) };
  else if (from.pS === 4) last = { uid: who, kind: 'discard', card: card(f, from.cs, 'fP.cs') };
  else fail(f, `fP.pS is ${JSON.stringify(from.pS)}: this server ends a round with a declaration (6) or the last discard (4)`);
  if (!Array.isArray(body.ps) || body.ps.length < 2 || body.ps.length > 4) fail(f, 'ps is not the seats dealt in');
  const seats = body.ps.map((row, index) => {
    const name = `ps[${index}]`;
    object(f, row, name);
    const place = integer(f, row.fT, `${name}.fT`, { min: 0 });
    if (![0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12].includes(place)) fail(f, `${name}.fT is ${place}: not a place this server sends`);
    return { uid: uid(f, row.uid, `${name}.uid`), net: integer(f, row.mX, `${name}.mX`), place, money: integer(f, row.m, `${name}.m`, { min: 0 }),
      points: integer(f, row.pt, `${name}.pt`, { min: 0 }), cards: cards(f, row.cs, `${name}.cs`) };
  });
  if (new Set(seats.map((s) => s.uid)).size !== seats.length || !seats.some((s) => s.uid === who)) fail(f, 'ps has a uid twice, or not the seat of fP');
  return { last, seats };
}

/** cmd 1 (§7): {code, words} — the client's own words for 400…406, the server's mgs for any other code. */
export function readError(body) {
  const f = '1';
  commandOf(body, CMD.ERROR, f);
  const code = integer(f, body.c, 'c', { min: 0 });
  const words = ERROR_WORDS[code] ?? (typeof body.mgs === 'string' && body.mgs !== '' ? body.mgs : fail(f, `code ${code} has no words of the client and no mgs`));
  return { code, words };
}

/**
 * 202, Phỏm's part of a resume snapshot (§4): {turn, stockLeft, melds: [{uid, id, cards}], rows: {uid: {discards, eaten,
 * cardsLeft, playing}}}. The common part is tienlen-frames.mjs readSnapshot's.
 */
export function readPhomSnapshot(body) {
  const f = '202';
  commandOf(body, CMD.SNAPSHOT, f);
  if (body.re !== 1) return null;
  const table = Array.isArray(body.mes) ? body.mes.map((meld, index) => ({ uid: uid(f, object(f, meld, `mes[${index}]`).uid, `mes[${index}].uid`),
    id: integer(f, meld.meid, `mes[${index}].meid`, { min: 1 }), cards: cards(f, meld.cs, `mes[${index}].cs`, { min: 3 }) })) : fail(f, 'mes is not the melds on the table');
  const rows = Object.fromEntries(body.ps.map((row, index) => [uid(f, row.uid, `ps[${index}].uid`), {
    // A dealt seat without pi is not drawn at all (PMM:84, 95).
    playing: row.pS !== 0 && row.pi !== true ? fail(f, `ps[${index}] is dealt in (pS ${row.pS}) and has no pi`) : flag(f, row.pi, `ps[${index}].pi`),
    discards: cards(f, row.dCs ?? [], `ps[${index}].dCs`, { max: 4 }),
    eaten: cards(f, row.sCs ?? [], `ps[${index}].sCs`, { max: 3 }),
    cardsLeft: row.rmC === undefined ? null : integer(f, row.rmC, `ps[${index}].rmC`, { min: 0 }),
  }]));
  return { turn: uid(f, body.cP, 'cP'), stockLeft: integer(f, body.ns, 'ns', { min: 0 }), melds: table, rows };
}
