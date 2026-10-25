// node --test e2e/tienlen-rules.test.mjs
// The money module of the Tiến Lên harness against the rule sheet, the owner's decisions and the worked examples of the
// design (docs/THIET-KE-P6.md §5.6, §12; docs/HOP-DONG-TIEN-LEN.md §6.6, §9.3) — every expected number below is copied
// from one of those, none is the module's own — and then against the corpus the server's settlement wrote
// (testdata/tienlen-money.jsonl: rounds played by the real game class, kept true by a test of the backend).
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { APPROVED_RAKE_BP, billOf, chopPriceOf, kindOf, penaltyOf, rakeOf, rankOf, setsPenaltyOf, settleRound, twosPenaltyOf } from './tienlen-rules.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));

// "3s", "10h", "Jd", "Ac", "2h" — as the sheet writes cards. Code = (face − 1) × 4 + suit (HOP-DONG-TIEN-LEN §6.1).
const FACES = { A: 1, 2: 2, 3: 3, 4: 4, 5: 5, 6: 6, 7: 7, 8: 8, 9: 9, 10: 10, J: 11, Q: 12, K: 13 };
const SUITS = { s: 0, c: 1, d: 2, h: 3 };
const card = (name) => (FACES[name.slice(0, -1)] - 1) * 4 + SUITS[name.slice(-1)];
const cards = (names) => (names.trim() === '' ? [] : names.trim().split(/\s+/).map(card));

// A whole round for the module, from what matters in it: the cards each seat is LEFT with, and the plays that matter, in
// order — the last one empties the winner's hand. Every other card a seat was dealt is played first, one card at a time
// (a single chops nothing; the twos among them go first, so that none lies on the table when the plays that matter
// begin), so that every seat's cards add up to thirteen.
function round({ left, plays, stake = 1000, rakeBp = APPROVED_RAKE_BP }) {
  const uids = Object.keys(left);
  const winner = plays[plays.length - 1][0];
  const key = new Map(uids.map((uid) => [uid, plays.filter(([who]) => who === uid).flatMap(([, played]) => (played === null ? [] : cards(played)))]));
  const taken = new Set(uids.flatMap((uid) => [...cards(left[uid]), ...key.get(uid)]));
  const spare = [];
  for (let code = 0; code < 52; code++) if (!taken.has(code)) spare.push(code);
  spare.sort((x, y) => rankOf(x) - rankOf(y));
  const moves = [];
  for (const uid of uids) {
    const missing = 13 - cards(left[uid]).length - key.get(uid).length;
    assert.ok(missing >= 0, `${uid} holds more than thirteen cards`);
    for (let i = 0; i < missing; i++) moves.push({ uid, pass: false, cards: [spare.pop()], chop: null });
  }
  for (const [uid, played, told] of plays.slice(0, -1)) moves.push(played === null ? { uid, pass: true } : { uid, pass: false, cards: cards(played), chop: told ?? null });
  return settleRound({ stake, rakeBp, dealt: uids, moves,
    result: { instantWin: false, winner: { uid: winner, lastPlay: cards(plays[plays.length - 1][1]) }, rows: uids.filter((uid) => uid !== winner).map((uid) => ({ uid, cards: cards(left[uid]) })) } });
}
const netsOf = (settled) => Object.fromEntries(settled.nets);

test('a card is ordered 3 … K, A, 2', () => {
  assert.deepEqual(['3s', '10h', 'Jd', 'Kc', 'As', '2h'].map((name) => rankOf(card(name))), [3, 10, 11, 13, 14, 15]);
  assert.equal(card('3s'), 8);
  assert.equal(card('Kh'), 51);
  assert.throws(() => rankOf(52));
});

test('the sheet: a red two left costs 6 cards more, a black one 3', () => {
  assert.equal(twosPenaltyOf(cards('2d')), 6);
  assert.equal(twosPenaltyOf(cards('2h')), 6);
  assert.equal(twosPenaltyOf(cards('2s')), 3);
  assert.equal(twosPenaltyOf(cards('2c')), 3);
  assert.equal(twosPenaltyOf(cards('2s 2c 2d 2h 5s')), 18);
});

test('the sheet: three pairs in a row left cost 6, a four of a kind 10, four pairs in a row 10', () => {
  assert.equal(setsPenaltyOf(cards('3s 3c 4s 4c 5s 5c')), 6);
  assert.equal(setsPenaltyOf(cards('9s 9c 9d 9h')), 10);
  assert.equal(setsPenaltyOf(cards('3s 3c 4s 4c 5s 5c 6s 6c')), 10);
  // Not a set: a pair, three of a kind, a straight, two pairs apart, and — the sheet's own note — KK-AA-22.
  assert.equal(setsPenaltyOf(cards('3s 3c 7s 7c 7d 8s 9s 10s Jc')), 0);
  assert.equal(setsPenaltyOf(cards('Ks Kc As Ac 2s 2c')), 0);
  assert.equal(setsPenaltyOf(cards('Qs Qc Ks Kc As Ac')), 6);
});

test('G3: a hand is split into sets so that the penalty is the highest, a card in one set', () => {
  // Six pairs in a row: two threes (12), not a four and a pair left over (10).
  assert.equal(setsPenaltyOf(cards('3s 3c 4s 4c 5s 5c 6s 6c 7s 7c 8s 8c')), 12);
  // Five pairs in a row: one row of four (10).
  assert.equal(setsPenaltyOf(cards('3s 3c 4s 4c 5s 5c 6s 6c 7s 7c')), 10);
  // Four fives, then 6-7-8 in pairs: the four of a kind AND the row (16), not one row of four pairs (10).
  assert.equal(setsPenaltyOf(cards('5s 5c 5d 5h 6s 6c 7s 7c 8s 8c')), 16);
  // Four fives between two rows: 3-4-5 and 5-6-7 (12) beat the four of a kind alone (10).
  assert.equal(setsPenaltyOf(cards('3s 3c 4s 4c 5s 5c 5d 5h 6s 6c 7s 7c')), 12);
});

test('G4: four twos are four twos and a four of a kind', () => {
  assert.equal(penaltyOf(cards('2s 2c 2d 2h')), 28);
});

test('a bill: the cards, 26 for a hand that played none, the count doubled by a three of spades, the penalties on top', () => {
  assert.deepEqual(billOf(cards('3c 7d Kh')), { counted: 3, penalty: 0, total: 3 });
  // G1: a two is a card and a penalty.
  assert.deepEqual(billOf(cards('2h')), { counted: 1, penalty: 6, total: 7 });
  // G5: thirteen cards are 26, not 13 and not 39.
  assert.equal(billOf(cards('3c 4d 5h 6s 7c 8d 9h 10s Jc Qd Kh As 4c')).total, 26);
  // G2: the three of spades doubles the count and not the penalty.
  assert.deepEqual(billOf(cards('2h 5c'), { threeOfSpadesFinish: true }), { counted: 4, penalty: 6, total: 10 });
  // G6 and the bill no hand can exceed: 52 + four twos (28) + two fours of a kind (20) = 100.
  assert.equal(billOf(cards('2s 2c 2d 2h As Ac Ad Ah Ks Kc Kd Kh 5c'), { threeOfSpadesFinish: true }).total, 100);
  assert.throws(() => billOf([]));
});

test('what a play is, as far as money goes', () => {
  assert.equal(kindOf(cards('2c')), 'two');
  assert.equal(kindOf(cards('2c 2h')), 'twos');
  assert.equal(kindOf(cards('7s 7c 8s 8d 9c 9h')), 'threePairs');
  assert.equal(kindOf(cards('Js Jc Jd Jh')), 'fourOfAKind');
  assert.equal(kindOf(cards('2s 2c 2d 2h')), 'fourOfAKind');
  assert.equal(kindOf(cards('7s 7c 8s 8d 9c 9h 10s 10d')), 'fourPairs');
  for (const other of ['As', 'As Ac', '7s 7c 7d', '3s 4s 5s', '7s 7c 9s 9c', 'Ks Kc As Ac 2s 2c', '7s 7c 8s 8d 10c 10h']) assert.equal(kindOf(cards(other)), null, other);
});

test('the price of a chop is what the cards chopped would cost left in a hand (HOP-DONG-TIEN-LEN §9.3)', () => {
  const quad = cards('9s 9c 9d 9h');
  assert.equal(chopPriceOf(quad, cards('2s')), 3);
  assert.equal(chopPriceOf(quad, cards('2c')), 3);
  assert.equal(chopPriceOf(quad, cards('2d')), 6);
  assert.equal(chopPriceOf(quad, cards('2h')), 6);
  assert.equal(chopPriceOf(quad, cards('2s 2c')), 6);
  assert.equal(chopPriceOf(quad, cards('2s 2h')), 9);
  assert.equal(chopPriceOf(quad, cards('2d 2h')), 12);
  assert.equal(chopPriceOf(quad, cards('3s 3c 4s 4c 5s 5c')), 6);
  assert.equal(chopPriceOf(quad, cards('5s 5c 5d 5h')), 10);
  assert.equal(chopPriceOf(cards('3s 3c 4s 4c 5s 5c 6s 6c'), quad), 10);
  assert.equal(chopPriceOf(cards('7s 7c 8s 8c 9s 9c 10s 10c'), cards('3s 3c 4s 4c 5s 5c 6s 6c')), 10);
  assert.equal(chopPriceOf(cards('3s 3c 4s 4c 5s 5c 6s 6c'), cards('2s 2c 2d 2h')), 28);
});

test('the sheet\'s "Chặt hàng": what each set chops, and what is no chop at all', () => {
  const three = cards('7s 7c 8s 8c 9s 9c');
  // Three pairs chop one two or smaller three pairs — not a pair of twos, not a four of a kind.
  assert.equal(chopPriceOf(three, cards('2h')), 6);
  assert.equal(chopPriceOf(three, cards('3s 3c 4s 4c 5s 5c')), 6);
  assert.equal(chopPriceOf(three, cards('2d 2h')), null);
  assert.equal(chopPriceOf(three, cards('5s 5c 5d 5h')), null);
  // A two on a two, a pair of twos on a pair, a set led onto an empty table: nothing.
  assert.equal(chopPriceOf(cards('2h'), cards('2s')), null);
  assert.equal(chopPriceOf(cards('2d 2h'), cards('As Ac')), null);
  assert.equal(chopPriceOf(three, null), null);
  assert.equal(chopPriceOf(three, []), null);
  // A set on an ordinary card or pair is a legal play of no kind the sheet names: it costs nothing.
  assert.equal(chopPriceOf(cards('9s 9c 9d 9h'), cards('As')), null);
});

test('the rake is rounded down, to the coin', () => {
  assert.equal(rakeOf(7_000, 200), 140);
  assert.equal(rakeOf(49, 200), 0);
  assert.equal(rakeOf(15_000, 200), 300);
  assert.equal(rakeOf(9_007_199_254_740_991, 200), 180_143_985_094_819);
});

test('the contract\'s result frames: a round played out, and a hand that wins at the deal', () => {
  // HOP-DONG-TIEN-LEN §6.6 (A): 1002 goes out on J♥; 1001 holds seven cards: −7,000 and +6,860.
  const played = round({ left: { 1001: '3s 4s 5c 6d 7h 9s 10c', 1002: '' }, plays: [['1002', 'Jh']] });
  assert.deepEqual(netsOf(played), { 1001: -7_000, 1002: 6_860 });
  assert.deepEqual([played.collected, played.rake, played.findings], [7_000, 140, []]);
  // (B): −26,000 and +25,480, whatever the loser holds.
  const won = settleRound({ stake: 1000, dealt: ['1001', '1002'], moves: [], result: { instantWin: true, rows: [
    { uid: '1001', cards: cards('3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd As Ac'), kind: null },
    { uid: '1002', cards: cards('4s 5c 6d 7h 8s 9c 10d Jh Qs 2s 2c 2d 2h'), kind: 2 }] } });
  assert.deepEqual(netsOf(won), { 1001: -26_000, 1002: 25_480 });
  assert.deepEqual([won.collected, won.rake, won.winner, won.findings], [26_000, 520, '1002', []]);
});

test('G7: a hand that wins at the deal costs every other seat 26 cards, and nothing is inspected', () => {
  const won = settleRound({ stake: 500, dealt: ['a', 'b', 'c', 'd'], moves: [], result: { instantWin: true, rows: [
    { uid: 'a', cards: cards('2s 2c 2d 3s 3c 4s 4c 5s 5c 6s 6c 7s 7c'), kind: null },
    { uid: 'b', cards: cards('8s 8c 8d 8h 9s 9c 9d 9h 10s 10c 10d 10h Js'), kind: null },
    { uid: 'c', cards: cards('3d 4d 5d 6d 7d Jd Qd Kd Ad 3h 4h 5h 6h'), kind: 9 },
    { uid: 'd', cards: cards('Jc Jh Qs Qc Qh Ks Kc Kh As Ac Ah 7h 2h'), kind: null }] } });
  assert.deepEqual(netsOf(won), { a: -13_000, b: -13_000, c: 39_000 - 780, d: -13_000 });
});

test('the design\'s example: a red two chopped by a four of a kind, and another seat goes out (§5.6 a)', () => {
  // An plays 2♥, Bình chops with four nines (251 of Bình: mX 6,000), Chi goes out; An holds 3 cards, Bình 5, Dũng 7.
  const four = round({ left: { An: '3c 7d Kh', Binh: '4c 6d 8h 10s Qc', Chi: '', Dung: '3d 5h 6s 8c 10d Jh Ks' },
    plays: [['An', '2h'], ['Binh', '9s 9c 9d 9h', 6_000], ['Chi', 'As']] });
  assert.deepEqual(netsOf(four), { An: -9_000, Binh: 1_000, Chi: 14_700, Dung: -7_000 });
  assert.deepEqual([four.collected, four.rake, four.findings], [15_000, 300, []]);
  assert.deepEqual(four.chops.map((chop) => [chop.chopper, chop.chopped, chop.price, chop.amount, chop.endsRound]), [['Binh', 'An', 6, 6_000, false]]);
  // The same round without Dũng.
  const three = round({ left: { An: '3c 7d Kh', Binh: '4c 6d 8h 10s Qc', Chi: '' }, plays: [['An', '2h'], ['Binh', '9s 9c 9d 9h', 6_000], ['Chi', 'As']] });
  assert.deepEqual(netsOf(three), { An: -9_000, Binh: 1_000, Chi: 7_840 });
  assert.deepEqual([three.collected, three.rake], [8_000, 160]);
});

test('"chặt nào tính chặt đó": a chain of chops is a bill each, and none cancels another (§5.6 b)', () => {
  // An plays 2♥; Bình chops with three pairs; Chi chops those with a four of a kind: An owes Bình 6, Bình owes Chi 6.
  const chain = round({ left: { An: '3c', Binh: '4c', Chi: '', Dung: '5c' },
    plays: [['An', '2h'], ['Binh', '7s 7c 8s 8c 9s 9c', 6_000], ['Chi', 'Js Jc Jd Jh', 6_000], ['Chi', 'As']] });
  assert.deepEqual(chain.chops.map((chop) => [chop.chopper, chop.chopped, chop.amount]), [['Binh', 'An', 6_000], ['Chi', 'Binh', 6_000]]);
  assert.deepEqual(netsOf(chain), { An: -1_000 - 6_000, Binh: -1_000 + 6_000 - 6_000, Chi: 3_000 - 60 + 6_000, Dung: -1_000 });
  assert.deepEqual(chain.findings, []);
});

test('the chop that ENDS a round has no 251: it is read off the last play of the 252', () => {
  // 1001 plays a pair of red twos; 1002 goes out on four fives: 12 cards for the pair, and no frame said so.
  const ended = round({ left: { 1001: '3c 4d', 1002: '' }, plays: [['1001', '2d 2h'], ['1002', '5s 5c 5d 5h']] });
  assert.deepEqual(ended.chops.map((chop) => [chop.chopper, chop.chopped, chop.price, chop.endsRound, chop.told]), [['1002', '1001', 12, true, null]]);
  assert.deepEqual(netsOf(ended), { 1001: -2_000 - 12_000, 1002: 2_000 - 40 + 12_000 });
  assert.deepEqual(ended.findings, []);
  // The same last play on the seat's OWN lead chops nothing: the others had passed.
  const led = round({ left: { 1001: '3c 4d', 1002: '' }, plays: [['1001', '2d 2h'], ['1002', '6s 6c 6d 6h', 12_000], ['1001', null], ['1002', '5s 5c 5d 5h']] });
  assert.equal(led.chops.length, 1);
  assert.deepEqual(netsOf(led), { 1001: -2_000 - 12_000, 1002: 2_000 - 40 + 12_000 });
});

test('a seat that goes out can end below zero, and a seat that does not above it', () => {
  // The winner's pair of red twos was chopped (12 cards); it collects one card.
  const below = round({ left: { W: '', X: '3c' }, plays: [['W', '2d 2h'], ['X', '9s 9c 9d 9h', 12_000], ['W', null], ['X', '4c'], ['W', '5c']] });
  assert.deepEqual(netsOf(below), { W: 1_000 - 20 - 12_000, X: -1_000 + 12_000 });
  assert.equal(below.rake, 20);
  assert.deepEqual(below.findings, []);
});

test('a three of spades that ends the round doubles the count of every hand, a hand of thirteen included', () => {
  const doubled = round({ left: { a: '', b: '2h 5c', c: '4c 5d 6h 7s 8c 9d 10h Js Qc Kd As Ac 6d' }, plays: [['a', '3s']] });
  assert.equal(doubled.threeOfSpadesFinish, true);
  assert.deepEqual(netsOf(doubled), { a: 62_000 - 1_240, b: -(4 + 6) * 1_000, c: -52_000 });
  // A pair of threes with the three of spades in it is not "the three of spades": nothing doubles.
  const pair = round({ left: { a: '', b: '2h 5c' }, plays: [['a', '3s 3c']] });
  assert.equal(pair.threeOfSpadesFinish, false);
  assert.deepEqual(netsOf(pair), { a: 8_000 - 160, b: -8_000 });
});

test('the nets of a round add up to minus its rake, whatever was chopped', () => {
  const settled = round({ left: { a: '2s 3c', b: '', c: '4c 4d 5c 5d 6c 6d 9h', d: 'Kc' }, stake: 2_000,
    plays: [['d', '2c'], ['a', '7s 7c 8s 8c 9s 9c', 6_000], ['c', 'Js Jc Jd Jh', 12_000], ['b', 'Qs Qc Qd Qh', 20_000], ['b', 'As']] });
  const total = [...settled.nets.values()].reduce((sum, net) => sum + net, 0);
  assert.equal(total, -settled.rake);
  assert.deepEqual(settled.chops.map((chop) => chop.price), [3, 6, 10]);
  assert.deepEqual(settled.findings, []);
});

test('what does not agree is said: a chop told with another amount, or not told, an amount on a play that chops nothing', () => {
  const wrong = round({ left: { a: '3c', b: '' }, plays: [['a', '2s'], ['b', '9s 9c 9d 9h', 6_000], ['b', '4c']] });
  assert.match(wrong.findings.join('\n'), /chops \[4\] of seat a — 3 card\(s\), 3000 at this stake — and the frame says 6000/);
  // The money is the price table's all the same: 3 cards.
  assert.deepEqual(netsOf(wrong), { a: -1_000 - 3_000, b: 1_000 - 20 + 3_000 });
  const silent = round({ left: { a: '3c', b: '' }, plays: [['a', '2s'], ['b', '9s 9c 9d 9h'], ['b', '4c']] });
  assert.match(silent.findings.join('\n'), /and the frame says nothing/);
  const invented = round({ left: { a: '3c', b: '' }, plays: [['a', 'As'], ['b', '2h', 5_000], ['b', '4c']] });
  assert.match(invented.findings.join('\n'), /carries a chop amount \(5000\) and the play \[7\] on \[0\] is no chop/);
});

test('what does not add up is said: a card seen twice, a hand that is not thirteen, a row that is missing', () => {
  const base = { stake: 1000, dealt: ['a', 'b'] };
  const all = cards('3s 3c 3d 3h 4s 4c 4d 4h 5s 5c 5d 5h 6s');
  const moves = all.slice(0, 12).map((code) => ({ uid: 'a', pass: false, cards: [code], chop: null }));
  const twice = settleRound({ ...base, moves, result: { instantWin: false, winner: { uid: 'a', lastPlay: [all[12]] }, rows: [{ uid: 'b', cards: [all[0], ...cards('7s 7c')] }] } });
  assert.match(twice.findings.join('\n'), /card 8 is left of seat b and played of seat a/);
  assert.match(twice.findings.join('\n'), /seat b played 0 card\(s\) and holds 3: not 13/);
  const short = settleRound({ ...base, moves: moves.slice(0, 11), result: { instantWin: false, winner: { uid: 'a', lastPlay: [all[12]] }, rows: [{ uid: 'b', cards: cards('7s 7c 8s 8c 9s 9c 10s 10c Js Jc Qs Qc Ks') }] } });
  assert.match(short.findings.join('\n'), /the seat that went out, a, played 12 cards, not 13/);
  const missing = settleRound({ ...base, dealt: ['a', 'b', 'c'], moves, result: { instantWin: false, winner: { uid: 'a', lastPlay: [all[12]] }, rows: [{ uid: 'b', cards: cards('7s 7c 8s 8c 9s 9c 10s 10c Js Jc Qs Qc Ks') }] } });
  assert.match(missing.findings.join('\n'), /the result's rows \["b"\] are not the seats that did not go out \["b","c"\]/);
});

// ---- the corpus the server wrote --------------------------------------------------------------------------------------------------
// One round a line, played by the real game class (backend/tests/Platform.GameHost.Tests/TienLen/TienLenMoneyCorpusTests.cs
// writes the file and keeps it true): what the table was TOLD — every play with the chop amount of its frame, the result's
// last play and cards left — and what the server's settlement answered. Nothing a page never sees is in a line: no hand
// as it was dealt, no list of the chops.
// TLMN_MONEY_CORPUS names another file of the same format: a larger one, fresh from the backend (the same test writes it).
const CORPUS = process.env.TLMN_MONEY_CORPUS || path.join(here, 'testdata', 'tienlen-money.jsonl');

function fromCorpus(line) {
  const uids = line.uids;
  const moves = line.plays.map(([seat, played, told]) => (played === undefined || played === null
    ? { uid: uids[seat], pass: true } : { uid: uids[seat], pass: false, cards: played, chop: told ?? null }));
  const result = line.result.fP
    ? { instantWin: false, winner: { uid: line.result.fP.uid, lastPlay: line.result.fP.dCs }, rows: line.result.ps.map((row) => ({ uid: row.uid, cards: row.cs })) }
    : { instantWin: true, rows: line.result.ps.map((row) => ({ uid: row.uid, cards: row.cs, kind: row.whR ?? null })) };
  return { stake: line.stake, rakeBp: line.rakeBp, dealt: uids, moves, result };
}

test('the corpus: every round the server settled is settled the same here, to the coin', () => {
  const lines = fs.readFileSync(CORPUS, 'utf8').split('\n').filter((text) => text !== '').map((text) => JSON.parse(text));
  const seen = { rounds: 0, chops: 0, endingChops: 0, instantWins: 0, winnersBelowZero: 0, losersAboveZero: 0, threeOfSpades: 0, neverPlayed: 0, seats: { 2: 0, 3: 0, 4: 0 } };
  const differences = [];
  for (const line of lines) {
    const settled = settleRound(fromCorpus(line));
    const nets = line.uids.map((uid) => settled.nets.get(uid));
    const told = [...(line.result.fP ? [line.result.fP] : []), ...line.result.ps];
    const said = [];
    if (settled.findings.length > 0) said.push(`findings: ${settled.findings.join('; ')}`);
    if (JSON.stringify(nets) !== JSON.stringify(line.expected.nets)) said.push(`nets ${JSON.stringify(nets)}, the server ${JSON.stringify(line.expected.nets)}`);
    if (settled.collected !== line.expected.collected) said.push(`collected ${settled.collected}, the server ${line.expected.collected}`);
    if (settled.rake !== line.expected.rake) said.push(`rake ${settled.rake}, the server ${line.expected.rake}`);
    // And the 252 of the line tells the same nets: mX of every row.
    for (const row of told) if (row.mX !== settled.nets.get(row.uid)) said.push(`252 row ${row.uid}: mX ${row.mX}, here ${settled.nets.get(row.uid)}`);
    if (said.length > 0) differences.push(`round ${line.id}: ${said.join(' | ')}`);
    seen.rounds += 1;
    seen.seats[line.uids.length] += 1;
    seen.chops += settled.chops.length;
    seen.endingChops += settled.chops.filter((chop) => chop.endsRound).length;
    seen.instantWins += settled.instantWin ? 1 : 0;
    seen.winnersBelowZero += settled.nets.get(settled.winner) < 0 ? 1 : 0;
    seen.losersAboveZero += [...settled.nets].some(([uid, net]) => uid !== settled.winner && net > 0) ? 1 : 0;
    seen.threeOfSpades += settled.threeOfSpadesFinish ? 1 : 0;
    seen.neverPlayed += [...settled.bills.values()].some((bill) => !settled.instantWin && bill.cards === 13) ? 1 : 0;
  }
  assert.deepEqual(differences.slice(0, 10), [], `${differences.length} of ${lines.length} rounds differ`);
  // A corpus that looked at nothing proves nothing: the cases the module exists for are in it, each many times.
  assert.ok(seen.rounds >= 1_500 && seen.seats[2] > 200 && seen.seats[3] > 200 && seen.seats[4] > 200, JSON.stringify(seen));
  assert.ok(seen.chops > 500 && seen.endingChops >= 50 && seen.instantWins >= 100 && seen.winnersBelowZero >= 100 && seen.losersAboveZero >= 100, JSON.stringify(seen));
  assert.ok(seen.threeOfSpades >= 20 && seen.neverPlayed >= 40, JSON.stringify(seen));
});
