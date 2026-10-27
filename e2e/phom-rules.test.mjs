// node --test e2e/phom-rules.test.mjs — the melds, the hold and the money of docs/HOP-DONG-PHOM.md §8, by hand; the
// amounts are those of backend/tests/Games.Phom.Tests (SettlementTests, RoundTests, MaximumLossTests), so the two readings
// of the rules agree on them.
import test from 'node:test';
import assert from 'node:assert/strict';
import { APPROVED_RAKE_BP, PLACE, faceOf, holdInStakes, isMeld, pointsOf, settleRound, suitOf } from './phom-rules.mjs';

// "As" → 0, "Kh" → 51, as the backend's tests write cards.
const C = (text) => {
  const face = { A: 1, J: 11, Q: 12, K: 13 }[text.slice(0, -1)] ?? Number(text.slice(0, -1));
  return (face - 1) * 4 + 'scdh'.indexOf(text.at(-1));
};
const S = (text) => text.split(' ').map(C);

test('a code is the client\'s: face and suit, and a card left costs its face', () => {
  assert.deepEqual([C('As'), C('2s'), C('Kh')], [0, 4, 51]);
  assert.deepEqual([faceOf(42), suitOf(42)], [11, 2]);
  assert.equal(pointsOf(S('Ah 10s Kc')), 24);
});

test('sets of three or four, runs of one suit with the ace low — nothing else', () => {
  for (const meld of ['5s 5c 5d', '5s 5c 5d 5h', 'As 2s 3s', 'Jh Qh Kh', '3d 4d 5d 6d 7d 8d']) assert.ok(isMeld(S(meld)), meld);
  for (const not of ['5s 5c', 'Qh Kh Ah', 'Kh Ah 2h', '3d 4d 5c', '3d 4d 6d', '5s 5c 6c']) assert.ok(!isMeld(S(not)), not);
  assert.ok(!isMeld([0, 0, 4]));
  assert.ok(!isMeld([0, 4, 52]));
});

test('the hold is eleven stakes for every other seat', () => {
  assert.deepEqual([2, 3, 4].map(holdInStakes), [11, 22, 33]);
  assert.throws(() => holdInStakes(5));
});

test('a round played out: one, two, three to the first, and the rake on that alone', () => {
  const round = { seats: ['a', 'b', 'c', 'd'], winner: 'a', ending: 'played', covering: null, eats: [],
    places: { a: PLACE.FIRST, b: PLACE.SECOND, c: PLACE.THIRD, d: PLACE.LAST } };
  assert.deepEqual(settleRound(round, 10_000), { nets: { a: 58_800, b: -10_000, c: -20_000, d: -30_000 }, collected: 60_000, rake: 1_200 });
});

test('a seat that never laid pays four wherever it comes', () => {
  const round = { seats: ['a', 'b', 'c', 'd'], winner: 'c', ending: 'played', covering: null, eats: [],
    places: { a: PLACE.NO_MELD, b: PLACE.SECOND, c: PLACE.FIRST, d: PLACE.NO_MELD } };
  assert.deepEqual(settleRound(round, 10_000, 0).nets, { a: -40_000, b: -10_000, c: 90_000, d: -40_000 });
});

test('a win: five from every seat, or all fifteen from the seat that covers', () => {
  const plain = { seats: ['a', 'b', 'c', 'd'], winner: 'b', ending: 'win', covering: null, eats: [], places: {} };
  assert.deepEqual(settleRound(plain, 10_000, 0).nets, { a: -50_000, b: 150_000, c: -50_000, d: -50_000 });
  const covered = { ...plain, covering: 'd' };
  assert.deepEqual(settleRound(covered, 10_000, APPROVED_RAKE_BP), { nets: { a: 0, b: 147_000, c: 0, d: -150_000 }, collected: 150_000, rake: 3_000 });
});

test('eat money goes seat to seat whoever wins, and pays no rake', () => {
  const round = { seats: ['a', 'b'], winner: 'a', ending: 'played', covering: null, places: { a: PLACE.FIRST, b: PLACE.SECOND },
    eats: [{ eater: 'b', victim: 'a', final: false }, { eater: 'b', victim: 'a', final: true }, { eater: 'a', victim: 'b', final: false }] };
  assert.deepEqual(settleRound(round, 10_000), { nets: { a: -30_200, b: 30_000 }, collected: 10_000, rake: 200 });
});

test('the round of RoundTests: two cards eaten, one of them final, and second place', () => {
  const round = { seats: ['0', '1'], winner: '1', ending: 'played', covering: null, places: { 0: PLACE.SECOND, 1: PLACE.FIRST },
    eats: [{ eater: '1', victim: '0', final: false }, { eater: '1', victim: '0', final: true }] };
  assert.deepEqual(settleRound(round, 1_000).nets, { 0: -6_000, 1: 5_980 });
});

test('the round of MaximumLossTests: three cards eaten by the winner, the seat covers — the whole hold', () => {
  const round = { seats: ['0', '1'], winner: '1', ending: 'win', covering: '0', places: {},
    eats: [{ eater: '1', victim: '0', final: false }, { eater: '1', victim: '0', final: false }, { eater: '1', victim: '0', final: true }] };
  assert.equal(settleRound(round, 1, 0).nets[0], -holdInStakes(2));
});
