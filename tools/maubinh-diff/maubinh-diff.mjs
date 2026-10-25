#!/usr/bin/env node
// The Mậu Binh differential machine: the client's own rule code (client-rules.mjs) frozen into numbers the C# rules
// (backend/src/Games.MauBinh) must reproduce exactly.
//
// The client scores every row itself — the "Cù Lũ / Thùng / Sảnh…" label over each row is the client's verdict, not the
// server's — and it says "Binh Lủng" and shows BÁO BINH from its own code while the player arranges. A server rule one
// branch off is a label that contradicts the arrow, a hand the client calls sound that the server pays as fouled, a
// button the server refuses: and no error anywhere. So:
//
//   node tools/maubinh-diff/maubinh-diff.mjs freeze --binh <binh.js> --base <base.js> --out <TestData dir>
//       1. scores EVERY row there is — the 2,598,960 five-card and the 22,100 three-card sets, each in ascending code
//          order — and keeps a SHA-256 of the scores (two bytes each, in enumeration order) and their histogram;
//       2. compares rows and lays out hands from a seeded generator the C# tests rebuild bit for bit (mulberry32, see
//          `generator`): pairs of five-card rows, pairs of three-card rows, and thirteen-card hands both shuffled and
//          laid out "nearly sorted" (sorted, then 0…3 swaps), each with the view's three verdicts; a SHA-256 of the
//          answers (one byte each) and their counts;
//       3. builds hands that ARE (or nearly are) a Mậu Binh — six pairs, five pairs and a triple, thirteen of one colour,
//          a dragon, a dragon of one suit, three straights, three flushes, and near misses of each — and writes them with
//          the view's verdicts to client-naturals.txt, which the C# tests judge line by line.
//       Writes client-oracle.json and client-naturals.txt into the TestData directory: CI has neither the client nor Node.
//
//   node tools/maubinh-diff/maubinh-diff.mjs check --binh <binh.js> --base <base.js> --out <TestData dir>
//       freezes again into a temporary directory and compares with the files: same client rules ⇒ same bytes. Run it
//       against a new client build before trusting the frozen numbers again.

import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

import { loadClientRules } from './client-rules.mjs';

const FORMAT = 'maubinh-diff oracle v1';
const SEED = 20261027;
const SIZES = { fivePairs: 400_000, threePairs: 400_000, shuffledHands: 300_000, nearlySortedHands: 300_000, naturalsPerKind: 800 };

// ── the generator the C# tests rebuild: mulberry32, one 32-bit word per call ─────────────────────────────────────────
export function generator(seed) {
  let a = seed | 0;
  const next = () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return (t ^ (t >>> 14)) >>> 0;
  };
  const below = (bound) => next() % bound;
  // Fisher–Yates from the top: bounds 52 down to 2.
  const deck = () => {
    const d = Array.from({ length: 52 }, (_, i) => i);
    for (let last = 51; last > 0; last--) {
      const j = below(last + 1);
      [d[last], d[j]] = [d[j], d[last]];
    }
    return d;
  };
  return { next, below, deck };
}

const rankOf = (code) => (code >> 2) === 0 ? 14 : (code >> 2) + 1; // the client's N: 2..14, A = 14
const ascending = (a, b) => a - b;
const byStrengthDown = (a, b) => rankOf(b) - rankOf(a) || b - a;
// −1, 0, 1 as one byte (0, 1, 2).
const signByte = (v) => (v > 0 ? 2 : v < 0 ? 0 : 1);

function digest() {
  const hash = crypto.createHash('sha256');
  const counts = new Map();
  let total = 0;
  return {
    add(bytes, key) {
      hash.update(bytes);
      counts.set(key, (counts.get(key) ?? 0) + 1);
      total++;
    },
    done: () => ({
      count: total,
      sha256: hash.digest('hex'),
      histogram: Object.fromEntries([...counts.entries()].sort(([a], [b]) => (Number(a) - Number(b)) || String(a).localeCompare(String(b)))),
    }),
  };
}

function* combinations(n, k) {
  const c = Array.from({ length: k }, (_, i) => i);
  for (;;) {
    yield c;
    let i = k - 1;
    while (i >= 0 && c[i] === n - k + i) i--;
    if (i < 0) return;
    c[i]++;
    for (let j = i + 1; j < k; j++) c[j] = c[j - 1] + 1;
  }
}

function markDigest(rules, size) {
  const d = digest();
  const two = Buffer.alloc(2);
  for (const set of combinations(52, size)) {
    const mark = rules.mark([...set]);
    two.writeInt16LE(mark);
    d.add(two, mark);
  }
  return d.done();
}

function pairDigest(rules, size, trials, compare, rnd) {
  const d = digest();
  for (let i = 0; i < trials; i++) {
    const deck = rnd.deck();
    const a = deck.slice(0, size).sort(ascending);
    const b = deck.slice(size, 2 * size).sort(ascending);
    const v = signByte(compare(a, b));
    d.add(Buffer.of(v), v);
  }
  return d.done();
}

// One byte per hand: natural code (0, 10..16 → 0..7), then the two comparisons.
const NATURAL_INDEX = { 0: 0, 10: 1, 11: 2, 12: 3, 13: 4, 14: 5, 15: 6, 16: 7 };
function handByte(verdict) {
  const natural = NATURAL_INDEX[verdict.natural];
  if (natural === undefined) throw new Error(`Unknown natural ${verdict.natural}.`);
  return (natural * 9) + (signByte(verdict.middleOverFront) * 3) + signByte(verdict.backOverMiddle);
}

function handDigest(rules, trials, layout, rnd) {
  const d = digest();
  for (let i = 0; i < trials; i++) {
    const cs = layout(rnd);
    const v = handByte(rules.hand(cs));
    d.add(Buffer.of(v), v);
  }
  return d.done();
}

const shuffledHand = (rnd) => rnd.deck().slice(0, 13);

// Sorted strongest first (the client's N, then code), then 0…3 swaps of two positions.
function nearlySortedHand(rnd) {
  const cs = rnd.deck().slice(0, 13).sort(byStrengthDown);
  const swaps = rnd.below(4);
  for (let s = 0; s < swaps; s++) {
    const i = rnd.below(13);
    const j = rnd.below(13);
    [cs[i], cs[j]] = [cs[j], cs[i]];
  }
  return cs;
}

// ── hands that are, or nearly are, a Mậu Binh (only for the naturals corpus; the C# side reads the file) ───────────
const code = (rank, suit) => ((rank === 14 ? 1 : rank) - 1) * 4 + suit;
const RANKS = [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14];

function pick(rnd, array, count) {
  const a = [...array];
  for (let last = a.length - 1; last > 0; last--) {
    const j = rnd.below(last + 1);
    [a[last], a[j]] = [a[j], a[last]];
  }
  return a.slice(0, count);
}

function shuffled(rnd, array) {
  return pick(rnd, array, array.length);
}

// Fills a hand to thirteen with cards outside `used`, never adding a card of a rank in `avoidRanks`.
function fill(rnd, cards, avoidRanks = new Set()) {
  const used = new Set(cards);
  const rest = shuffled(rnd, [...Array(52).keys()].filter((c) => !used.has(c) && !avoidRanks.has(rankOf(c))));
  return [...cards, ...rest.slice(0, 13 - cards.length)];
}

function pairsHand(rnd, pairs, triples, near) {
  const ranks = pick(rnd, RANKS, pairs + triples + 1);
  const cards = [];
  ranks.slice(0, pairs).forEach((r) => pick(rnd, [0, 1, 2, 3], 2).forEach((s) => cards.push(code(r, s))));
  ranks.slice(pairs, pairs + triples).forEach((r) => pick(rnd, [0, 1, 2, 3], 3).forEach((s) => cards.push(code(r, s))));
  if (cards.length < 13) {
    const single = ranks[pairs + triples];
    cards.push(code(single, rnd.below(4)));
  }

  return near ? fill(rnd, cards.slice(0, 11)) : fill(rnd, cards);
}

function colourHand(rnd, near) {
  const red = rnd.below(2) === 1;
  const suits = red ? [2, 3] : [0, 1];
  const pool = RANKS.flatMap((r) => suits.map((s) => code(r, s)));
  const cards = pick(rnd, pool, near ? 12 : 13);
  return near ? fill(rnd, cards) : cards;
}

function dragonHand(rnd, oneSuit, near) {
  const suit = rnd.below(4);
  const ranks = near ? pick(rnd, RANKS, 12) : RANKS;
  const cards = ranks.map((r) => code(r, oneSuit ? suit : rnd.below(4)));
  return near ? fill(rnd, cards) : cards;
}

// A five-card straight starting at `low` (1 = A-2-3-4-5), suits random but not all one unless `suit` is given.
function straight(rnd, low, used, suit) {
  const ranks = low === 1 ? [14, 2, 3, 4, 5] : [low, low + 1, low + 2, low + 3, low + 4];
  const out = [];
  for (const r of ranks) {
    const free = [0, 1, 2, 3].filter((s) => !used.has(code(r, s)) && (suit === undefined || s === suit));
    if (free.length === 0) return null;
    const c = code(r, free[rnd.below(free.length)]);
    used.add(c);
    out.push(c);
  }

  return out;
}

function threeStraightsHand(rnd, near) {
  for (;;) {
    const used = new Set();
    const back = straight(rnd, 1 + rnd.below(10), used);
    const middle = back && straight(rnd, 1 + rnd.below(10), used);
    if (!middle) continue;
    // Three-card row: Q-K-A, A-2-3 or three in a row (AloneBinh…:2548).
    const lows = [0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]; // 0 stands for A-2-3
    const low = lows[rnd.below(lows.length)];
    const ranks = low === 0 ? [14, 2, 3] : [low, low + 1, low + 2];
    const front = [];
    for (const r of ranks) {
      const free = [0, 1, 2, 3].filter((s) => !used.has(code(r, s)));
      if (free.length === 0) break;
      const c = code(r, free[rnd.below(free.length)]);
      used.add(c);
      front.push(c);
    }

    if (front.length !== 3) continue;
    if (near) front[rnd.below(3)] = [...Array(52).keys()].find((c) => !used.has(c) && !ranks.includes(rankOf(c)));
    return [...back, ...middle, ...front];
  }
}

function threeFlushesHand(rnd, near) {
  const suits = pick(rnd, [0, 1, 2, 3], 3);
  const [back, middle] = [suits[0], suits[1]].map((s) => pick(rnd, RANKS, 5).map((r) => code(r, s)));
  const frontSuit = rnd.below(2) === 0 ? suits[2] : suits[0];
  const usedBack = new Set(back);
  const front = pick(rnd, RANKS.map((r) => code(r, frontSuit)).filter((c) => !usedBack.has(c)), 3);
  if (near) front[rnd.below(3)] = code(RANKS[rnd.below(13)], suits[1] === frontSuit ? suits[0] : suits[1]);
  const all = [...back, ...middle, ...front];
  return new Set(all).size === 13 ? all : threeFlushesHand(rnd, near);
}

// A row laid out as built, then the same cards shuffled within rows, then across rows.
function* layouts(rnd, cs) {
  yield cs;
  yield [...shuffled(rnd, cs.slice(0, 5)), ...shuffled(rnd, cs.slice(5, 10)), ...shuffled(rnd, cs.slice(10))];
  yield shuffled(rnd, cs);
}

const KINDS = {
  random: (rnd) => rnd.deck().slice(0, 13),
  sixPairs: (rnd) => pairsHand(rnd, 6, 0, false),
  fivePairsAndTriple: (rnd) => pairsHand(rnd, 5, 1, false),
  fourPairsAndTriple: (rnd) => pairsHand(rnd, 4, 1, false),
  sixPairsNear: (rnd) => pairsHand(rnd, 6, 0, true),
  oneColour: (rnd) => colourHand(rnd, false),
  oneColourNear: (rnd) => colourHand(rnd, true),
  dragon: (rnd) => dragonHand(rnd, false, false),
  dragonNear: (rnd) => dragonHand(rnd, false, true),
  dragonOneSuit: (rnd) => dragonHand(rnd, true, false),
  threeStraights: (rnd) => threeStraightsHand(rnd, false),
  threeStraightsNear: (rnd) => threeStraightsHand(rnd, true),
  threeFlushes: (rnd) => threeFlushesHand(rnd, false),
  threeFlushesNear: (rnd) => threeFlushesHand(rnd, true),
};

function naturalsCorpus(rules, rnd, perKind) {
  const lines = [`# ${FORMAT} naturals: kind|cs (wire order, 13 codes)|getMarkMauBinh|sosanhChi2vsChi1(middle, front)|sosanhChi3vsChi2(back, middle)`];
  for (const [kind, make] of Object.entries(KINDS)) {
    for (let i = 0; i < perKind; i++) {
      const built = make(rnd);
      if (new Set(built).size !== 13 || built.some((c) => !(c >= 0 && c < 52))) throw new Error(`${kind} built a bad hand ${built}.`);
      for (const cs of layouts(rnd, built)) {
        const v = rules.hand(cs);
        lines.push(`${kind}|${cs.join(',')}|${v.natural}|${v.middleOverFront}|${v.backOverMiddle}`);
      }
    }
  }

  return lines.join('\n') + '\n';
}

function freeze(binh, base) {
  const rules = loadClientRules(binh, base);
  const started = Date.now();
  const log = (what) => process.stderr.write(`${((Date.now() - started) / 1000).toFixed(1)} s  ${what}\n`);

  const oracle = { format: FORMAT, seed: SEED, sizes: SIZES, modules: rules.modules, methods: rules.methods };
  oracle.fiveCardMarks = markDigest(rules, 5);
  log('five-card rows');
  oracle.threeCardMarks = markDigest(rules, 3);
  log('three-card rows');

  // One generator, consumed in this order — the C# tests consume theirs the same way.
  const rnd = generator(SEED);
  oracle.fivePairs = pairDigest(rules, 5, SIZES.fivePairs, rules.compareFive, rnd);
  log('pairs of five-card rows');
  oracle.threePairs = pairDigest(rules, 3, SIZES.threePairs, rules.compareThree, rnd);
  log('pairs of three-card rows');
  oracle.shuffledHands = handDigest(rules, SIZES.shuffledHands, shuffledHand, rnd);
  log('shuffled hands');
  oracle.nearlySortedHands = handDigest(rules, SIZES.nearlySortedHands, nearlySortedHand, rnd);
  log('nearly sorted hands');

  const naturals = naturalsCorpus(rules, generator(SEED + 1), SIZES.naturalsPerKind);
  log('naturals');
  return { oracle: JSON.stringify(oracle, null, 2) + '\n', naturals };
}

function main(argv) {
  const [command, ...rest] = argv;
  const option = (name) => {
    const i = rest.indexOf(`--${name}`);
    if (i < 0 || i + 1 >= rest.length) throw new Error(`--${name} is required.`);
    return rest[i + 1];
  };

  if (command !== 'freeze' && command !== 'check') {
    process.stderr.write('usage: maubinh-diff.mjs freeze|check --binh <binh.js> --base <base.js> --out <TestData dir>\n');
    return 2;
  }

  const out = option('out');
  const { oracle, naturals } = freeze(option('binh'), option('base'));
  if (command === 'freeze') {
    fs.mkdirSync(out, { recursive: true });
    fs.writeFileSync(path.join(out, 'client-oracle.json'), oracle);
    fs.writeFileSync(path.join(out, 'client-naturals.txt'), naturals);
    process.stdout.write(`frozen into ${out}\n`);
    return 0;
  }

  const temporary = fs.mkdtempSync(path.join(os.tmpdir(), 'maubinh-diff-'));
  let same = true;
  for (const [name, text] of [['client-oracle.json', oracle], ['client-naturals.txt', naturals]]) {
    fs.writeFileSync(path.join(temporary, name), text);
    const frozen = fs.readFileSync(path.join(out, name), 'utf8');
    const equal = frozen === text;
    same &&= equal;
    process.stdout.write(`${name}: ${equal ? 'same bytes' : `DIFFERENT (fresh copy in ${temporary})`}\n`);
  }

  return same ? 0 : 1;
}

process.exitCode = main(process.argv.slice(2));
