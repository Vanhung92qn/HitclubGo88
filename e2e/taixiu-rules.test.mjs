// Tests of taixiu-rules.mjs, the harness's own statement of a round's money: `node --test e2e/taixiu-rules.test.mjs`.
// The worked examples are the server's own (backend/tests/Games.TaiXiu.Tests/RoundRulesTests.cs), computed there by hand:
// the two statements of the rules must agree on them, and a mutation of either turns one of the two suites red.
import assert from 'node:assert/strict';
import test from 'node:test';
import { APPROVED_RAKE_BP, TAI, XIU, formatMoneyNumber, rakeOf, resolveRound, winnerOf } from './taixiu-rules.mjs';

const THIRTEEN = [2, 5, 6];
const NINE = [1, 3, 5];

test('the winner is Tài above 10 and Xỉu at 10 or below, triples included', () => {
  assert.equal(winnerOf([4, 3, 3]), XIU);   // 10
  assert.equal(winnerOf([4, 4, 3]), TAI);   // 11
  assert.equal(winnerOf([1, 1, 1]), XIU);
  assert.equal(winnerOf([6, 6, 6]), TAI);
  assert.throws(() => winnerOf([0, 3, 3]));
  assert.throws(() => winnerOf([3, 3]));
});

test('the owner\'s rule: a matched win of 100,000 pays 198,000', () => {
  const outcome = resolveRound([{ id: 1, player: 'a', side: TAI, amount: 100_000 }, { id: 2, player: 'b', side: XIU, amount: 100_000 }],
    THIRTEEN, APPROVED_RAKE_BP);
  assert.deepEqual(outcome.players.get('a'), { side: TAI, stake: 100_000, refund: 0, matched: 100_000, rake: 2_000, payout: 198_000 });
  assert.deepEqual(outcome.players.get('b'), { side: XIU, stake: 100_000, refund: 0, matched: 100_000, rake: 0, payout: 0 });
});

test('the heavier side is refunded from its last bet, and the winner is paid twice its match less the rake', () => {
  // RoundRulesTests: Tài 100,000 (A) against Xỉu 60,000 (B) + 50,000 (C); 13 is Tài.
  const outcome = resolveRound([
    { id: 1, player: 'a', side: TAI, amount: 100_000 },
    { id: 2, player: 'b', side: XIU, amount: 60_000 },
    { id: 3, player: 'c', side: XIU, amount: 50_000 },
  ], THIRTEEN, 200);
  assert.equal(outcome.winner, TAI);
  assert.equal(outcome.matched, 100_000);
  assert.deepEqual([...outcome.refundOf], [[1, 0], [2, 0], [3, 10_000]]);
  assert.deepEqual(outcome.players.get('a'), { side: TAI, stake: 100_000, refund: 0, matched: 100_000, rake: 2_000, payout: 198_000 });
  assert.deepEqual(outcome.players.get('b'), { side: XIU, stake: 60_000, refund: 0, matched: 60_000, rake: 0, payout: 0 });
  assert.deepEqual(outcome.players.get('c'), { side: XIU, stake: 50_000, refund: 10_000, matched: 40_000, rake: 0, payout: 0 });
  assert.deepEqual([outcome.totalStake, outcome.totalReturned, outcome.totalRake], [210_000, 208_000, 2_000]);
});

test('a refund runs back through several bets and stops part way through one', () => {
  // RoundRulesTests: Xỉu 10 + 20 + 30 against Tài 15, no rake; 9 is Xỉu.
  const outcome = resolveRound([
    { id: 1, player: 'a', side: XIU, amount: 10 },
    { id: 2, player: 'b', side: XIU, amount: 20 },
    { id: 3, player: 'c', side: TAI, amount: 15 },
    { id: 4, player: 'd', side: XIU, amount: 30 },
  ], NINE, 0);
  assert.deepEqual([...outcome.refundOf], [[1, 0], [2, 15], [3, 0], [4, 30]]);
  assert.equal(outcome.matched, 15);
  assert.equal(outcome.players.get('a').payout, 20);
  assert.equal(outcome.players.get('b').payout, 10);
  assert.equal(outcome.players.get('d').refund + outcome.players.get('d').payout, 30);
  assert.equal(outcome.players.get('c').refund + outcome.players.get('c').payout, 0);
});

test('a side nobody bet on refunds the other entirely and takes no rake', () => {
  // RoundRulesTests: one player, two bets on Tài. The harness's second scenario plays exactly this round.
  const outcome = resolveRound([{ id: 1, player: 'a', side: TAI, amount: 5_000 }, { id: 2, player: 'a', side: TAI, amount: 7_000 }], THIRTEEN, 200);
  assert.equal(outcome.matched, 0);
  assert.deepEqual([...outcome.refundOf], [[1, 5_000], [2, 7_000]]);
  assert.deepEqual(outcome.players.get('a'), { side: TAI, stake: 12_000, refund: 12_000, matched: 0, rake: 0, payout: 0 });
  assert.equal(outcome.totalRake, 0);
});

test('bets are resolved in placement order whatever order they are given in', () => {
  const bets = [{ id: 7, player: 'b', side: TAI, amount: 30_000 }, { id: 5, player: 'a', side: TAI, amount: 30_000 }, { id: 6, player: 'c', side: XIU, amount: 40_000 }];
  const outcome = resolveRound(bets, NINE, 200);
  // Tài is 20,000 heavier: bet 7, the last Tài bet, gives it back; bet 5 keeps its whole match.
  assert.deepEqual([...outcome.refundOf], [[5, 0], [6, 0], [7, 20_000]]);
  assert.equal(outcome.players.get('c').payout, 2 * 40_000 - 800);
});

test('the rake rounds down, and every coin staked comes back or is raked', () => {
  assert.equal(rakeOf(49, 200), 0);          // 0.98
  assert.equal(rakeOf(50, 200), 1);
  assert.equal(rakeOf(149, 200), 2);         // 2.98
  assert.equal(rakeOf(9_007_199_254_740_991, 200), 180_143_985_094_819);   // exact past 2^53 in the product
  let seed = 20261009;
  const next = (n) => {
    seed = (seed * 1103515245 + 12345) % 2147483648;
    return seed % n;
  };
  for (let round = 0; round < 2_000; round++) {
    const sideOf = new Map();
    const bets = Array.from({ length: 1 + next(12) }, (_, i) => {
      const player = next(6);
      if (!sideOf.has(player)) sideOf.set(player, 1 + next(2));
      return { id: i + 1, player, side: sideOf.get(player), amount: 1 + next(500_000) };
    });
    const outcome = resolveRound(bets, [1 + next(6), 1 + next(6), 1 + next(6)], next(2) ? 200 : next(10_001));
    assert.equal(outcome.totalReturned + outcome.totalRake, outcome.totalStake);
    const matchedOf = (side) => [...outcome.players.values()].filter((p) => p.side === side).reduce((sum, p) => sum + p.matched, 0);
    assert.equal(matchedOf(TAI), outcome.matched);
    assert.equal(matchedOf(XIU), outcome.matched);
    assert.equal([...outcome.refundOf.values()].reduce((sum, r) => sum + r, 0), Math.abs(outcome.tai - outcome.xiu));
  }
});

test('a player on both sides, a bet with no amount or a rake out of range are refused', () => {
  assert.throws(() => resolveRound([{ id: 1, player: 'a', side: TAI, amount: 10 }, { id: 2, player: 'a', side: XIU, amount: 10 }], NINE, 200));
  assert.throws(() => resolveRound([{ id: 1, player: 'a', side: TAI, amount: 0 }], NINE, 200));
  assert.throws(() => resolveRound([{ id: 1, player: 'a', side: 3, amount: 10 }], NINE, 200));
  assert.throws(() => resolveRound([], NINE, 10_001));
});

test('amounts print as the client prints them in the session detail', () => {
  assert.equal(formatMoneyNumber(0), '0');
  assert.equal(formatMoneyNumber(999), '999');
  assert.equal(formatMoneyNumber(10_000), '10K');
  assert.equal(formatMoneyNumber(60_000), '60K');
  assert.equal(formatMoneyNumber(19_600), '19.6K');
  assert.equal(formatMoneyNumber(1_500_000), '1.5M');
  assert.equal(formatMoneyNumber(2_000_000_000), '2B');
});
