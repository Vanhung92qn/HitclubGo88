// node --test e2e/sicbo-rules.test.mjs — the 52 gates' returns, the bonus, the commitment and the packed amounts, by hand.
import test from 'node:test';
import assert from 'node:assert/strict';
import {
  BONUS_GATES, EVEN, GATES, GATE_NAME, ODD, TAI, XIU, coinsByGate, isBonusOf, md5Of, parseBonus, parseDr, resultTypeOf,
  returnMultiple, returnsOf, sameCoins, winningGates,
} from './sicbo-rules.mjs';

const ROLLS = [];
for (let a = 1; a <= 6; a++) for (let b = 1; b <= 6; b++) for (let c = 1; c <= 6; c++) ROLLS.push([a, b, c]);

test('the gates are the client\'s 52, by kind in its order', () => {
  assert.deepEqual(GATES, Array.from({ length: 52 }, (_, i) => i + 1));
  assert.deepEqual([1, 2, 3, 4, 5, 10, 11, 12, 17, 18, 32, 33, 38, 39, 52].map((gate) => GATE_NAME[gate]),
    ['Chẵn', 'Lẻ', 'Tài', 'Xỉu', 'Đôi 1', 'Đôi 6', 'Bão bất kỳ', 'Bộ ba 1', 'Bộ ba 6', 'Cặp 1-2', 'Cặp 5-6', '1 mặt 1', '1 mặt 6', 'Tổng 4', 'Tổng 17']);
  assert.equal(GATE_NAME[18 + 4], 'Cặp 1-6', 'Cặp 1-2 … 1-6, then 2-3: lexicographic');
  assert.equal(GATE_NAME[23], 'Cặp 2-3');
});

test('what one coin on each gate gets back over the 216 rolls — counted by hand from the rules image', () => {
  // Winning rolls × rate: Tài/Xỉu/Chẵn/Lẻ 105 × 2 (108 less the three triples of each side) · Đôi 15 × 11 (3 places × 5
  // other faces) · Bão bất kỳ 6 × 31 · Bộ ba 1 × 181 · Cặp 30 × 6 (216 − 2 × 125 + 64) · 1 mặt 75 × 2 + 15 × 3 + 1 × 4 ·
  // Tổng: 3, 6, 10, 15, 21, 25, 27 rolls from either end, × 61, 31, 18, 13, 9, 7, 7.
  const want = { 1: 210, 2: 210, 3: 210, 4: 210, 11: 186 };
  for (let gate = 5; gate <= 10; gate++) want[gate] = 165;
  for (let gate = 12; gate <= 17; gate++) want[gate] = 181;
  for (let gate = 18; gate <= 32; gate++) want[gate] = 180;
  for (let gate = 33; gate <= 38; gate++) want[gate] = 199;
  [183, 186, 180, 195, 189, 175, 189, 189, 175, 189, 195, 180, 186, 183].forEach((sum, i) => { want[39 + i] = sum; });
  for (const gate of GATES) {
    assert.equal(ROLLS.reduce((sum, roll) => sum + returnMultiple(gate, roll), 0), want[gate], GATE_NAME[gate]);
  }
});

test('a roll\'s winners: the four even-money gates lose on a triple, a triple\'s total wins, Đôi needs exactly two', () => {
  assert.deepEqual(winningGates([2, 2, 5]).filter((gate) => gate <= 4), [ODD, XIU]);
  assert.deepEqual(winningGates([6, 6, 5]).filter((gate) => gate <= 4), [ODD, TAI]);
  assert.deepEqual(winningGates([4, 4, 4]), [11, 15, 36, 47], 'Bão bất kỳ, Bộ ba 4, 1 mặt 4, Tổng 12');
  assert.deepEqual(winningGates([2, 2, 5]), [ODD, XIU, 6, 25, 34, 37, 44], 'Lẻ, Xỉu, Đôi 2, Cặp 2-5, 1 mặt 2, 1 mặt 5, Tổng 9');
  assert.equal(returnMultiple(6, [2, 2, 5]), 11);
  assert.equal(returnMultiple(6, [2, 2, 2]), 0, 'a triple is no Đôi');
  assert.equal(returnMultiple(34, [2, 2, 2]), 4, 'a face on three dice');
  assert.equal(returnMultiple(TAI, [5, 5, 1]), 2, '11 is Tài');
  assert.equal(returnMultiple(XIU, [5, 4, 1]), 2, '10 is Xỉu');
  assert.equal(returnMultiple(EVEN, [6, 5, 1]), 2);
  assert.throws(() => returnMultiple(53, [1, 2, 3]), /1 to 52/);
  assert.throws(() => returnMultiple(TAI, [0, 2, 3]), /three dice/);
});

test('a bonus falls on Đôi, Cặp or Tổng — the 35 gates of the net — ×2, 5, 10 or 88, on a gate the dice win', () => {
  assert.equal(BONUS_GATES.length, 35);
  assert.deepEqual(BONUS_GATES.map((gate) => GATE_NAME[gate].split(' ')[0]).filter((kind, i, all) => all.indexOf(kind) === i), ['Đôi', 'Cặp', 'Tổng']);
  assert.deepEqual(parseBonus('44:88'), { gate: 44, multiplier: 88 });
  for (const text of ['44:3', '53:2', '44', '', undefined]) assert.equal(parseBonus(text), null, String(text));
  assert.ok(isBonusOf({ gate: 44, multiplier: 10 }, [2, 2, 5]), 'Tổng 9 on 2-2-5');
  assert.ok(isBonusOf({ gate: 6, multiplier: 2 }, [2, 2, 5]), 'Đôi 2 on 2-2-5');
  assert.ok(!isBonusOf({ gate: 45, multiplier: 10 }, [2, 2, 5]), 'Tổng 10 loses on 2-2-5');
  assert.ok(!isBonusOf({ gate: XIU, multiplier: 10 }, [2, 2, 5]), 'Xỉu wins, but a bonus never falls on it');
  assert.ok(!isBonusOf({ gate: 34, multiplier: 10 }, [2, 2, 5]), '1 mặt 2 wins, but a bonus never falls on it');
});

test('a player\'s stakes are paid gate by gate, the bonus gate × its multiplier', () => {
  assert.deepEqual(returnsOf({ [TAI]: 10_000, [ODD]: 5_000 }, [6, 6, 5]), { byGate: { [TAI]: 20_000, [ODD]: 10_000 }, total: 30_000 });
  assert.deepEqual(returnsOf({ [XIU]: 10_000, [EVEN]: 2_000 }, [6, 6, 5]), { byGate: { [XIU]: 0, [EVEN]: 0 }, total: 0 });
  // Tổng 9 pays 7, × 10: 1,000 → 70,000; Đôi 2 pays 11; Xỉu is not the bonus's.
  assert.deepEqual(returnsOf({ 44: 1_000, 6: 1_000, [XIU]: 1_000 }, [2, 2, 5], { gate: 44, multiplier: 10 }),
    { byGate: { 44: 70_000, 6: 11_000, [XIU]: 2_000 }, total: 83_000 });
  assert.equal(returnsOf({ 45: 1_000 }, [2, 2, 5], { gate: 44, multiplier: 88 }).total, 0, 'a losing gate stays lost');
});

test('the commitment is md5 of keyR | key, as the server published it', () => {
  // Round #667 on production (2026-10-12), settled: its dice, key and the MD5 shown before its bets (game.sicbo_round).
  const key = 'C[aS9NlaQ2-LP=+lUH73!3Rmk2K}]#YST;{in';
  assert.equal(md5Of('4-3-4', '|', key), '1827532048fc791f864987710655d6f0');
  assert.notEqual(md5Of('4-4-3', '|', key), '1827532048fc791f864987710655d6f0', 'the dice in their order');
});

test('dr, the result type and the packed amounts read as the client reads them', () => {
  assert.deepEqual(parseDr('6,6,5:17:3'), { dice: [6, 6, 5], total: 17, type: 3 });
  assert.equal(parseDr('6,6:12:3'), null);
  assert.equal(resultTypeOf([6, 6, 5]), 3);
  assert.equal(resultTypeOf([2, 2, 5]), 4);
  assert.equal(resultTypeOf([3, 3, 3]), 11);
  assert.deepEqual(coinsByGate('1:50,3:100'), { 1: 5_000, 3: 10_000 });
  assert.deepEqual(coinsByGate('77:581009.8'), { 77: 58_100_980 });
  assert.deepEqual(coinsByGate('44:700'), { 44: 70_000 }, 'gbr: the bonus gate\'s return in hundredths');
  assert.deepEqual(coinsByGate(''), {});
  assert.equal(coinsByGate('3:abc'), null);
  assert.ok(sameCoins({ 3: 10_000, 4: 0 }, { 3: 10_000 }));
  assert.ok(!sameCoins({ 3: 10_000 }, { 3: 10_001 }));
});
