// What a Sicbo round must pay, worked out here from its dice alone — never read from what the server says it paid — for
// every one of the 52 gates, in the client's numbering (Config3979.ts:420-473): 1 Chẵn, 2 Lẻ, 3 Tài (11–17), 4 Xỉu (4–10),
// 5–10 Đôi 1..6, 11 Bão bất kỳ, 12–17 Bộ ba 1..6, 18–32 Cặp a-b (a < b, in order), 33–38 1 mặt 1..6, 39–52 Tổng 4..17. The
// rates are the rules image's "Bảng tỉ lệ trả thưởng" ("1 ăn N": N times the stake back, the stake included;
// docs/THIET-KE-SICBO.md §4.1): Chẵn/Lẻ/Tài/Xỉu 2 and all four lost on a triple, Đôi 11 (exactly two dice; a triple loses),
// Bão bất kỳ 31, Bộ ba 181, Cặp 6, 1 mặt 2/3/4 for one/two/three dice, Tổng 61/31/18/13/9/7 from the ends in (a triple's
// total wins). The Thiềm Thừ bonus multiplies one winning gate's return by 2, 5, 10 or 88, and falls on Đôi / Cặp / Tổng only
// (§10 Q1): a round that names another kind, or a gate its dice do not win, fails the run.
// And the commitment: the MD5 shown before the bets is md5(keyR + "|" + key), keyR the dice "d1-d2-d3" (RoundDraw.cs).
// Tested by sicbo-rules.test.mjs (node --test).
import crypto from 'node:crypto';

export const EVEN = 1;
export const ODD = 2;
export const TAI = 3;
export const XIU = 4;

const TOTAL_RETURN = { 4: 61, 5: 31, 6: 18, 7: 13, 8: 9, 9: 7, 10: 7, 11: 7, 12: 7, 13: 9, 14: 13, 15: 18, 16: 31, 17: 61 };

/** The 52 gates by id: { id, kind, face, other, total, name }. */
const TABLE = (() => {
  const gates = [{ kind: 'even', name: 'Chẵn' }, { kind: 'odd', name: 'Lẻ' }, { kind: 'tai', name: 'Tài' }, { kind: 'xiu', name: 'Xỉu' }];
  for (let face = 1; face <= 6; face++) gates.push({ kind: 'double', face, name: `Đôi ${face}` });
  gates.push({ kind: 'anyTriple', name: 'Bão bất kỳ' });
  for (let face = 1; face <= 6; face++) gates.push({ kind: 'triple', face, name: `Bộ ba ${face}` });
  for (let face = 1; face <= 5; face++) {
    for (let other = face + 1; other <= 6; other++) gates.push({ kind: 'pair', face, other, name: `Cặp ${face}-${other}` });
  }
  for (let face = 1; face <= 6; face++) gates.push({ kind: 'single', face, name: `1 mặt ${face}` });
  for (let total = 4; total <= 17; total++) gates.push({ kind: 'total', total, name: `Tổng ${total}` });
  return gates.map((gate, index) => Object.freeze({ id: index + 1, ...gate }));
})();

export const GATES = TABLE.map((gate) => gate.id);
export const GATE_NAME = Object.fromEntries(TABLE.map((gate) => [gate.id, gate.name]));

/** The kinds a bonus falls on (Đôi, Cặp, Tổng): the 35 gates of the harness's bonus net, ascending. */
export const BONUS_GATES = TABLE.filter((gate) => ['double', 'pair', 'total'].includes(gate.kind)).map((gate) => gate.id);
export const BONUS_MULTIPLIERS = [2, 5, 10, 88];

function gateOf(id) {
  const gate = Number.isInteger(Number(id)) ? TABLE[Number(id) - 1] : undefined;
  if (!gate) throw new Error(`a gate is 1 to 52, not ${id}`);
  return gate;
}

/** How many times its stake a bet on a gate gets back on these dice, before any bonus; 0 when it loses. */
export function returnMultiple(id, dice) {
  if (!Array.isArray(dice) || dice.length !== 3 || !dice.every((d) => Number.isInteger(d) && d >= 1 && d <= 6)) {
    throw new Error(`three dice from 1 to 6, not ${JSON.stringify(dice)}`);
  }
  const gate = gateOf(id);
  const total = dice[0] + dice[1] + dice[2];
  const triple = dice[0] === dice[1] && dice[1] === dice[2];
  const count = (face) => dice.filter((d) => d === face).length;
  switch (gate.kind) {
    case 'even': return !triple && total % 2 === 0 ? 2 : 0;
    case 'odd': return !triple && total % 2 === 1 ? 2 : 0;
    case 'tai': return !triple && total >= 11 ? 2 : 0;
    case 'xiu': return !triple && total <= 10 ? 2 : 0;
    case 'double': return count(gate.face) === 2 ? 11 : 0;
    case 'anyTriple': return triple ? 31 : 0;
    case 'triple': return triple && dice[0] === gate.face ? 181 : 0;
    case 'pair': return count(gate.face) > 0 && count(gate.other) > 0 ? 6 : 0;
    case 'single': return [0, 2, 3, 4][count(gate.face)];
    default: return total === gate.total ? TOTAL_RETURN[total] : 0;
  }
}

/** gb "gate:multiplier" (GameWriter3979.ts:108-118) as { gate, multiplier }; null when it is not a gate and a multiplier. */
export function parseBonus(text) {
  const m = /^([0-9]{1,2}):([0-9]{1,2})$/.exec(String(text ?? ''));
  if (!m) return null;
  const gate = Number(m[1]);
  const multiplier = Number(m[2]);
  return gate >= 1 && gate <= 52 && BONUS_MULTIPLIERS.includes(multiplier) ? { gate, multiplier } : null;
}

/** Whether a bonus is one the rules give on these dice: a gate they win, of a kind a bonus falls on. */
export function isBonusOf(bonus, dice) {
  return Boolean(bonus) && BONUS_GATES.includes(bonus.gate) && BONUS_MULTIPLIERS.includes(bonus.multiplier)
    && returnMultiple(bonus.gate, dice) > 0;
}

/** What a player's stakes ({gate: coins}) get back on these dice and this bonus (or none), gate by gate and in all. */
export function returnsOf(stakes, dice, bonus = null) {
  const byGate = {};
  let total = 0;
  for (const [gate, amount] of Object.entries(stakes)) {
    const multiplier = bonus && Number(gate) === bonus.gate ? bonus.multiplier : 1;
    const returned = amount * returnMultiple(Number(gate), dice) * multiplier;
    byGate[gate] = returned;
    total += returned;
  }
  return { byGate, total };
}

/** The gates these dice win, ascending. */
export function winningGates(dice) {
  return GATES.filter((gate) => returnMultiple(gate, dice) > 0);
}

export const keyROf = (dice) => `${dice[0]}-${dice[1]}-${dice[2]}`;

/** The commitment of a round: md5 of keyR + "|" + key, lower-case hex. */
export function md5Of(keyR, separator, key) {
  return crypto.createHash('md5').update(`${keyR}${separator}${key}`, 'utf8').digest('hex');
}

/** dr "d1,d2,d3:total:type" (GameWriter3979.ts:89-106) as dice, total and type; null when it is not that. */
export function parseDr(text) {
  const m = /^([1-6]),([1-6]),([1-6]):([0-9]+):([0-9]+)$/.exec(String(text ?? ''));
  return m ? { dice: [Number(m[1]), Number(m[2]), Number(m[3])], total: Number(m[4]), type: Number(m[5]) } : null;
}

/** The result type the client draws: 11 a triple, 3 Tài (11–17), 4 Xỉu (4–10). */
export function resultTypeOf(dice) {
  return dice[0] === dice[1] && dice[1] === dice[2] ? 11 : dice[0] + dice[1] + dice[2] >= 11 ? 3 : 4;
}

/** "gate:hundredths,…" (tbd, pbd, gbr, an lbd entry) as whole coins per gate; null when it is not that. "" is no money. */
export function coinsByGate(text) {
  if (text === '' || text === undefined || text === null) return {};
  const out = {};
  for (const part of String(text).split(',')) {
    const m = /^([0-9]{1,2}):([0-9]+(?:\.[0-9]{1,2})?)$/.exec(part);
    if (!m) return null;
    out[Number(m[1])] = Math.round(Number(m[2]) * 100);
  }
  return out;
}

/** Two {gate: coins} maps hold the same money, gate by gate (a gate with 0 is the same as none). */
export function sameCoins(a, b) {
  const keys = new Set([...Object.keys(a || {}), ...Object.keys(b || {})]);
  for (const k of keys) {
    if ((a?.[k] ?? 0) !== (b?.[k] ?? 0)) return false;
  }
  return true;
}
