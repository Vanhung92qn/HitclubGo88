// node --test e2e/lieng-rules.test.mjs
// The money module of the Liêng harness against the rule sheet, the owner's decisions and worked examples of the design
// (docs/THIET-KE-LIENG.md §3) — every expected number below is computed by hand from those, none is the module's own —
// and then against the corpus the server's rules settled (testdata/lieng-money.jsonl, kept true by a backend test,
// Games.Lieng.Tests.MoneyCorpusTests): every line replayed step by step, every bet, net, pot, rake and label compared.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { KIND, compare, judge, playRound, settle } from './lieng-rules.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));

// "Qd", "10s", "Ah" — face and suit letter. Code = (face − 1) × 4 + suit; s 0, c 1, d 2, h 3.
const FACES = { A: 1, 2: 2, 3: 3, 4: 4, 5: 5, 6: 6, 7: 7, 8: 8, 9: 9, 10: 10, J: 11, Q: 12, K: 13 };
const SUITS = { s: 0, c: 1, d: 2, h: 3 };
const card = (name) => (FACES[name.slice(0, -1)] - 1) * 4 + SUITS[name.slice(-1)];
const hand = (names) => names.trim().split(/\s+/).map(card);

test('hands are judged as the rule sheet says, J-Q-K a straight as the client labels it (L1)', () => {
  assert.deepEqual(judge(hand('5s 5h 5d')), { kind: KIND.TRIPLE, height: 5, best: judge(hand('5s 5h 5d')).best, label: 12 });   // "Xám 5 bao gồm 5♠ 5♥ 5♦"
  assert.equal(judge(hand('Qd Kd Ad')).height, 12);   // "Liêng cao nhất là Q♦ K♦ A♦"
  assert.equal(judge(hand('Ah 2d 3s')).height, 1);    // "liêng thấp nhất là A♥ 2♦ 3♠"
  assert.equal(judge(hand('Jh Qd Kh')).kind, KIND.STRAIGHT);
  assert.deepEqual([judge(hand('Ks As 2s')).kind, judge(hand('Ks As 2s')).label], [KIND.POINTS, 3]);   // K-A-2: no straight, 0 + 1 + 2
  assert.equal(judge(hand('Jd Js Qc')).label, 10);
  assert.equal(judge(hand('10s 10c Kd')).label, 0);   // a ten is no picture
  assert.equal(judge(hand('4s 5c 9d')).label, 8);
  assert.equal(judge(hand('As Ac 8d')).label, 0);     // a pair counts its points (L2)
});

test('equal kinds go by height then by the best card, suit first (L2)', () => {
  assert.ok(compare(hand('2s 2c 2h'), hand('Qd Kd Ad')) > 0);
  assert.ok(compare(hand('As 2c 3s'), hand('Kd Kh Qd')) > 0);
  assert.ok(compare(hand('Js Jc Qs'), hand('Ad 2d 6d')) > 0);
  assert.ok(compare(hand('As Ac Ah'), hand('Kd Kh Kc')) > 0);
  assert.ok(compare(hand('3d 4s 5s'), hand('3s 4h 5h')) > 0);   // ♦ beats ♥
  assert.ok(compare(hand('3s 4d 5c'), hand('3d 4s 5s')) > 0);   // both ♦: 4 beats 3
  assert.ok(compare(hand('Jd Js Qc'), hand('Kh Kc Qs')) > 0);   // "so tiếp đến chất cao nhất"
  assert.ok(compare(hand('Ah 7c 10s'), hand('2h 3h 3c')) > 0);  // 8 points each: A♥ beats 3♥
});

const WEAK = '2s 3c 7d';
const MIDDLE = 'Qs Ks As';
const STRONG = 'Ad Ah Ac';
const seat = (n, chips, cards) => ({ seat: n, chips, hand: hand(cards) });

test('all ins make side pots, each to the best hand that reached it (worked by hand)', () => {
  // Chips 1,000 / 300 / 600, stake 100, rake 2 %. Seat 0 raises 500 (to 600): what seat 2 could answer; 1 and 2 call all in.
  const round = playRound({ stake: 100, rakeBp: 200, first: 0, seats: [seat(0, 1000, WEAK), seat(1, 300, STRONG), seat(2, 600, MIDDLE)],
    steps: [['open'], ['raise', 0, 500], ['call', 1], ['call', 2]] });
  // Pot 0: 300 × 3 = 900 to seat 1, taken from others 600, rake 12. Pot 1: 300 × 2 = 600 to seat 2, from others 300, rake 6.
  assert.deepEqual(round.pots, [
    { amount: 900, winner: 1, contenders: [0, 1, 2], take: 600, rake: 12 },
    { amount: 600, winner: 2, contenders: [0, 2], take: 300, rake: 6 },
  ]);
  assert.deepEqual([...round.nets], [[0, -600], [1, 588], [2, -6]]);
  assert.equal(round.rake, 18);
});

test('a raise the seats still in did not call comes back to its seat as a pot of its own, without rake (worked by hand)', () => {
  // Chips 2,000 / 1,000 / 300. Seat 0 raises 900 (what seat 1 could answer); seat 1 folds; seat 2 calls with its 300.
  const round = playRound({ stake: 100, rakeBp: 200, first: 0, seats: [seat(0, 2000, WEAK), seat(1, 1000, MIDDLE), seat(2, 300, STRONG)],
    steps: [['open'], ['raise', 0, 900], ['fold', 1], ['call', 2]] });
  assert.deepEqual(round.pots, [
    { amount: 700, winner: 2, contenders: [0, 2], take: 400, rake: 8 },
    { amount: 700, winner: 0, contenders: [0], take: 0, rake: 0 },
  ]);
  assert.deepEqual([...round.nets], [[0, -300], [1, -100], [2, 392]]);
});

test('a seat left alone takes everything and shows nothing', () => {
  const round = playRound({ stake: 100, rakeBp: 0, first: 0, seats: [seat(0, 1000, STRONG), seat(1, 1000, WEAK), seat(2, 1000, MIDDLE)],
    steps: [['open'], ['raise', 0, 500], ['fold', 1], ['fold', 2]] });
  assert.deepEqual([...round.nets], [[0, 200], [1, -100], [2, -100]]);
  assert.deepEqual(round.shown, []);
});

test('chips a folded seat put in above every seat still in go to the top pot (a state the betting does not reach)', () => {
  const round = settle([{ seat: 0, bet: 1000, folded: true, hand: hand(STRONG) }, { seat: 1, bet: 300, folded: false, hand: hand(WEAK) },
    { seat: 2, bet: 300, folded: false, hand: hand(MIDDLE) }], 0);
  assert.deepEqual(round.pots, [{ amount: 1600, winner: 2, contenders: [1, 2], take: 1300, rake: 0 }]);
  assert.deepEqual([...round.nets], [[0, -1000], [1, -300], [2, 1300]]);
});

test('what the rules refuse, the module refuses', () => {
  const seats = [seat(0, 1000, WEAK), seat(1, 1000, MIDDLE)];
  const play = (steps) => () => playRound({ stake: 100, rakeBp: 0, first: 0, seats, steps });
  assert.throws(play([['open'], ['raise', 0, 100], ['check', 1]]), /below the table's bet/);
  assert.throws(play([['open'], ['raise', 0, 901]]), /outside/);
  assert.throws(play([['open'], ['raise', 0, 99]]), /outside/);
  assert.throws(play([['open'], ['check', 1]]), /turn/);
  assert.throws(play([['open'], ['raise', 0, 100, 'machine']]), /machine/);
  assert.throws(play([['check', 0]]), /turn/);                       // the squeeze: nobody bets
  assert.throws(play([['open'], ['check', 0]]), /end before/);
  assert.throws(play([['open'], ['show', 0, [card('2s'), card('3c'), card('7d')]]]), /show/);
});

const CORPUS = process.env.LIENG_MONEY_CORPUS || path.join(here, 'testdata', 'lieng-money.jsonl');

test('every round the server\'s rules settled, the module settles to the same chip', () => {
  const lines = fs.readFileSync(CORPUS, 'utf8').split('\n').filter((line) => line !== '');
  // A check that read nothing passes nothing: the file holds what it is known to hold.
  assert.equal(lines.length, 1500);
  const rounds = lines.map((line) => JSON.parse(line));
  assert.ok(rounds.filter((r) => r.expected.pots.length >= 3).length >= 100, 'side pots');
  assert.ok(rounds.filter((r) => !r.steps.some((s) => ['check', 'call', 'raise', 'fold'].includes(s[0]))).length >= 100, 'nobody could bet');
  assert.ok(rounds.filter((r) => r.steps.some((s) => s[0] === 'raise' && s[2] < r.stake)).length >= 100, 'raise below the stake');
  assert.ok(rounds.some((r) => r.steps.some((s) => s.at(-1) === 'machine')), 'machine moves');

  const differences = [];
  for (const round of rounds) {
    let got;
    try {
      got = playRound(round);
    } catch (error) {
      differences.push(`round ${round.id}: ${error.message}`);
      continue;
    }
    const seats = round.seats.map((s) => [s.seat, got.bets.get(s.seat), got.nets.get(s.seat)]);
    const want = round.expected;
    const same = JSON.stringify(seats) === JSON.stringify(want.seats) && JSON.stringify(got.pots) === JSON.stringify(want.pots)
      && got.rake === want.rake && got.collected === want.collected && JSON.stringify(got.shown) === JSON.stringify(want.shown);
    if (!same) {
      differences.push(`round ${round.id}: module ${JSON.stringify({ seats, pots: got.pots, rake: got.rake, shown: got.shown })} · server ${JSON.stringify(want)}`);
    }
  }
  assert.equal(differences.length, 0, `${differences.length} rounds differ:\n${differences.slice(0, 10).join('\n')}`);
});
