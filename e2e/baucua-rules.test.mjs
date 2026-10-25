// node --test e2e/baucua-rules.test.mjs — the gates' returns over the 216 rolls, the winners, the plans' stakes, by hand.
import test from 'node:test';
import assert from 'node:assert/strict';
import { GATES, GATE_NAME, diceOf, returnMultiple, returnedOf, stakesOf, winningGates } from './baucua-rules.mjs';

const ROLLS = [];
for (let a = 0; a <= 5; a++) for (let b = 0; b <= 5; b++) for (let c = 0; c <= 5; c++) ROLLS.push([a, b, c]);

test('the six gates are the client\'s eids, Nai first', () => {
  assert.deepEqual(GATES, [0, 1, 2, 3, 4, 5]);
  assert.deepEqual(GATE_NAME, ['Nai', 'Bầu', 'Gà', 'Cá', 'Cua', 'Tôm']);
});

test('what one coin on a gate gets back over the 216 rolls — counted by hand', () => {
  // One die of its animal: 3 places × 25 rolls × 2 = 150; two: 3 × 5 × 3 = 45; three: 1 × 4 = 4 — 199 a gate.
  for (const gate of GATES) {
    assert.equal(ROLLS.reduce((sum, roll) => sum + returnMultiple(gate, roll), 0), 199, GATE_NAME[gate]);
  }
});

test('2×, 3×, 4× the stake, the stake included, and nothing for a gate no die shows', () => {
  assert.equal(returnMultiple(4, [4, 0, 1]), 2);
  assert.equal(returnMultiple(4, [4, 4, 1]), 3);
  assert.equal(returnMultiple(4, [4, 4, 4]), 4);
  assert.equal(returnMultiple(2, [4, 4, 4]), 0);
  assert.equal(returnedOf({ 0: 10_000, 4: 5_000 }, [4, 4, 1]), 15_000);
  assert.equal(returnedOf({ 1: 10_000, 5: 2_000 }, [4, 4, 1]), 20_000);
  assert.equal(returnedOf({ 2: 1_000 }, [3, 4, 5]), 0);
});

test('the winners are the dice\'s animals, each once, ascending', () => {
  assert.deepEqual(winningGates([5, 0, 5]), [0, 5]);
  assert.deepEqual(winningGates([2, 2, 2]), [2]);
  assert.deepEqual(winningGates([3, 1, 4]), [1, 3, 4]);
});

test('dice and plans as the harness reads them, anything else refused', () => {
  assert.deepEqual(diceOf({ d1: 1, d2: 2, d3: 3, d4: 3 }), [1, 2, 3]);
  assert.throws(() => diceOf({ d1: 1, d2: 2 }));
  assert.throws(() => diceOf({ d1: 1, d2: 6, d3: 0 }));
  assert.throws(() => returnMultiple(6, [0, 1, 2]));
  assert.deepEqual(stakesOf([{ gate: 1, chip: 10_000, taps: 1 }, { gate: 5, chip: 1_000, taps: 2 }, { gate: 1, chip: 5_000, taps: 1 }]),
    { 1: 15_000, 5: 2_000 });
});
