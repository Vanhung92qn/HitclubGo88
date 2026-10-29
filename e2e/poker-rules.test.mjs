// node --test e2e/poker-rules.test.mjs
// The money module of the Poker harness against the owner's decisions and worked examples (docs/THIET-KE-POKER.md §3) —
// every expected number below is computed by hand from those, none is the module's own — and then against the corpus the
// server's rules settled (testdata/poker-money.jsonl, kept true by a backend test, Games.Poker.Tests.MoneyCorpusTests):
// every line replayed step by step, every bet, net, pot, share, rake, label and best five compared.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { KIND, best, compare, judgeFive, playRound } from './poker-rules.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));

// "Qd", "10s", "Ah" — face and suit letter. Code = (face − 1) × 4 + suit; s 0, c 1, d 2, h 3.
const FACES = { A: 1, 2: 2, 3: 3, 4: 4, 5: 5, 6: 6, 7: 7, 8: 8, 9: 9, 10: 10, J: 11, Q: 12, K: 13 };
const SUITS = { s: 0, c: 1, d: 2, h: 3 };
const card = (name) => (FACES[name.slice(0, -1)] - 1) * 4 + SUITS[name.slice(-1)];
const cards = (names) => names.trim().split(/\s+/).map(card);
const seat = (n, chips, hole) => ({ seat: n, chips, hole: cards(hole) });

test('fives are judged as poker ranks them; the ace ends the lowest straight, never turns the corner', () => {
  assert.equal(judgeFive(cards('As 2d 3c 4h 5s')).kind, KIND.STRAIGHT);
  assert.deepEqual(judgeFive(cards('As 2d 3c 4h 5s')).order, [5]);
  assert.equal(judgeFive(cards('Ks Ad 2c 3h 4s')).kind, KIND.HIGH);
  assert.equal(judgeFive(cards('10h Jh Qh Kh Ah')).kind, KIND.ROYAL);
  assert.equal(judgeFive(cards('9s 10s Js Qs Ks')).kind, KIND.STRAIGHT_FLUSH);
  assert.ok(compare(cards('2c 2d 2h 2s 3c 7d 8h'), cards('9s 8s 7s 6s 5s 2d 3h')) < 0);   // four of a kind below a straight flush
  assert.ok(compare(cards('As Ad 9c 8h 7s 2d 3c'), cards('Ac Ah 10c 2h 3s 4d 6c')) < 0);   // the kicker decides
  assert.equal(compare(cards('As Kd Qc Jh 9s 2c 3d'), cards('Ac Kh Qs Jd 9d 2h 3s')), 0); // suits never compared
  // Two pairs out of three: the third pair is no part of it, its rank may be the kicker.
  assert.deepEqual(best(cards('As Ad Kc Kh 2s 2d Qs')).order, [14, 13, 12]);
  // The best five are the first five, in the order given, that make the hand: the board's straight.
  assert.deepEqual(best(cards('2c 3d 10s Jd Qc Kh As')).five, cards('10s Jd Qc Kh As'));
});

test('all ins make side pots, each to the best hand that reached it (worked by hand)', () => {
  // Stake 100, button 0: small blind seat 1, big blind seat 2. Chips 1,000 / 300 / 600. Seat 0 raises 400 (to 600: what
  // seat 2 could answer); seats 1 and 2 call all in — the last call turns the flop, the turn and the river run out, then
  // the hands are shown. Aces (seat 1) beat kings (seat 2) beat seven high.
  const round = playRound({ stake: 100, rakeBp: 200, button: 0, board: cards('3h 8c 9d Js 4c'),
    seats: [seat(0, 1000, '7c 2d'), seat(1, 300, 'As Ad'), seat(2, 600, 'Ks Kd')],
    steps: [['raise', 0, 400], ['call', 1], ['call', 2], ['runout'], ['runout'], ['runout']] });
  // Pot 0: 300 × 3 = 900 to seat 1, taken from others 600, rake 12. Pot 1: 300 × 2 = 600 to seat 2, from others 300, rake 6.
  assert.deepEqual(round.pots, [
    { amount: 900, contenders: [0, 1, 2], shares: [[1, 900, 600, 12]] },
    { amount: 600, contenders: [0, 2], shares: [[2, 600, 300, 6]] },
  ]);
  assert.deepEqual([...round.nets], [[0, -600], [1, 588], [2, -6]]);
  assert.deepEqual(round.shown.map(([s, kind]) => [s, kind]), [[0, KIND.HIGH], [1, KIND.PAIR], [2, KIND.PAIR]]);
});

test('tied hands split the pot and the chip left over goes to the first winner after the button (worked by hand)', () => {
  // Stake 101, button 0: small blind seat 1 (101), big blind seat 2 (202). Seat 0 calls 202, seat 1 folds, the rest
  // checks to the river. The board's straight plays for both: 202 + 202 + 101 = 505, 252 each and one chip left — to
  // seat 2, the first winner after the button. Takes 51 and 50, rake 1 each at 2 %.
  const round = playRound({ stake: 101, rakeBp: 200, button: 0, board: cards('As Kd Qc Jh 10s'),
    seats: [seat(0, 5000, '2c 3d'), seat(1, 5000, '6c 7d'), seat(2, 5000, '4c 5d')],
    steps: [['call', 0], ['fold', 1], ['check', 2], ['check', 2], ['check', 0], ['check', 2], ['check', 0], ['check', 2], ['check', 0]] });
  assert.deepEqual(round.pots, [{ amount: 505, contenders: [0, 2], shares: [[2, 253, 51, 1], [0, 252, 50, 1]] }]);
  assert.deepEqual([...round.nets], [[0, 49], [1, -101], [2, 50]]);
  assert.equal(round.rake, 2);
});

test('an all-in short of a full raise leaves the raising open to the seats that acted, as the client does', () => {
  // Stake 100, button 0. Seat 1 has 250 left on the flop; seat 2 bets 200, seat 0 calls, seat 1 goes all in for 50 more —
  // and seat 2, which acted, raises again (R10, the owner's choice of 2026-10-29). Checked down: aces win both pots.
  const setup = { stake: 100, rakeBp: 0, button: 0, board: cards('2c 7d 9h Js 4c'), seats: [seat(0, 10_000, 'As Ad'), seat(1, 450, 'Ks Kd'), seat(2, 10_000, 'Qs Qd')] };
  const flop = [['call', 0], ['call', 1], ['check', 2], ['check', 1], ['raise', 2, 200], ['call', 0], ['raise', 1, 50]];
  const round = playRound({ ...setup, steps: [...flop, ['raise', 2, 100], ['call', 0], ['check', 2], ['check', 0], ['check', 2], ['check', 0]] });
  assert.deepEqual([...round.puts].sort((a, b) => a[0] - b[0]), [[0, 550], [1, 450], [2, 550]]);
  assert.deepEqual(round.pots.map((pot) => [pot.amount, pot.contenders]), [[1_350, [0, 1, 2]], [200, [0, 2]]]);
  assert.deepEqual([...round.nets].sort((a, b) => a[0] - b[0]), [[0, 1_000], [1, -450], [2, -550]]);
  // A raise above what the other seat still able to answer has stays refused.
  assert.throws(() => playRound({ ...setup, steps: [...flop, ['raise', 2, 9_551]] }), /outside 100…9550/);
});

test('the machine checks when it may and folds otherwise; a seat left alone takes everything and shows nothing', () => {
  const setup = { stake: 100, rakeBp: 200, button: 0, board: cards('2c 7d 9h Js 4c'), seats: [seat(0, 10_000, 'As Ad'), seat(1, 10_000, 'Ks Kd'), seat(2, 10_000, 'Qs Qd')] };
  assert.throws(() => playRound({ ...setup, steps: [['check', 0, 'machine']] }), /machine/);
  const round = playRound({ ...setup, steps: [['fold', 0, 'machine'], ['fold', 1]] });
  assert.deepEqual([...round.nets], [[0, 0], [1, -100], [2, 98]]);
  assert.deepEqual(round.shown, []);
  assert.deepEqual(round.turned, []);
});

test('every round the server settled settles the same here, chip for chip', () => {
  const lines = fs.readFileSync(path.join(here, 'testdata', 'poker-money.jsonl'), 'utf8').split('\n').filter(Boolean);
  assert.ok(lines.length >= 1_600, `the corpus has ${lines.length} rounds`);
  const kinds = new Set();
  for (const line of lines) {
    const round = JSON.parse(line);
    const where = `round ${round.id}`;
    const got = playRound(round);
    const { expected } = round;
    assert.deepEqual(expected.seats.map(([s, put]) => [s, put]), [...got.puts].sort((a, b) => a[0] - b[0]), `${where}: bets`);
    assert.deepEqual(expected.seats.map(([s, , net]) => [s, net]), [...got.nets].sort((a, b) => a[0] - b[0]), `${where}: nets`);
    assert.deepEqual(expected.pots, got.pots, `${where}: pots`);
    assert.equal(expected.rake, got.rake, `${where}: rake`);
    assert.equal(expected.collected, got.collected, `${where}: the rake's base`);
    assert.deepEqual(expected.shown, got.shown, `${where}: hands shown`);
    assert.deepEqual(expected.board, got.turned, `${where}: the board turned`);
    if (got.pots.some((p) => p.shares.length > 1)) kinds.add('split');
    if (got.pots.length >= 3) kinds.add('side pots');
    if (round.steps[0]?.[0] === 'runout') kinds.add('run out from the deal');
    if (got.shown.some(([, kind]) => kind >= KIND.STRAIGHT_FLUSH)) kinds.add('straight flush');
  }
  // The replay met what it is meant to meet (the corpus searched for it).
  for (const kind of ['split', 'side pots', 'run out from the deal']) assert.ok(kinds.has(kind), `no round with ${kind}`);
});
