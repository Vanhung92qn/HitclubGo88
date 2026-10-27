// What the corpus asks the client: card sets to classify, and (table, hand) trials in which every subset of the hand is
// a candidate play. Everything is drawn from a seeded generator, one stream per case, so the same seed and sizes give
// the same corpus on any machine and with any number of workers.
//
// A card is its wire code: (face - 1) * 4 + suit, face 1 = A, 2 = 2, 3..13 = 3..K; suit 0 spades, 1 clubs, 2 diamonds,
// 3 hearts. Ranks below are on the game's scale: 3..13, 14 the ace, 15 the two. A straight is written by VALUES, the
// scale of Sâm's runs: 1 the ace read low, 2 the two, 3..13, 14 the ace read high (Sam_CardLib.ts:191-198).

export const DECK = 52;
export const HAND = 10;

export const code = (rank, suit) => ((rank === 14 ? 1 : rank === 15 ? 2 : rank) - 1) * 4 + suit;
export const rankOf = (c) => { const face = Math.floor(c / 4) + 1; return face === 1 ? 14 : face === 2 ? 15 : face; };
const rankOfValue = (value) => (value === 1 ? 14 : value === 2 ? 15 : value);
const SUITS = [0, 1, 2, 3];

// mulberry32, and a mixer that gives every (seed, stream, index) its own generator.
function mix(a) {
  a = Math.imul(a ^ (a >>> 16), 0x85ebca6b);
  a = Math.imul(a ^ (a >>> 13), 0xc2b2ae35);
  return (a ^ (a >>> 16)) >>> 0;
}

export function generator(seed, stream, index) {
  let state = mix(mix(mix(seed >>> 0) ^ stream) ^ index);
  const next = () => {
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
  const below = (n) => Math.floor(next() * n);
  const shuffle = (items) => {
    for (let i = items.length - 1; i > 0; i--) {
      const j = below(i + 1);
      [items[i], items[j]] = [items[j], items[i]];
    }

    return items;
  };
  const suits = (count) => shuffle(SUITS.slice()).slice(0, count);
  const pick = (weights) => {
    let roll = next() * weights.reduce((sum, w) => sum + w, 0);
    for (let i = 0; i < weights.length; i++) {
      roll -= weights[i];
      if (roll < 0) return i;
    }

    return weights.length - 1;
  };
  return { next, below, shuffle, suits, pick };
}

const STREAM = { STRAIGHT: 1, NEAR_STRAIGHT: 2, FOURS: 3, RANDOM_SET: 4, RANK_SET: 5, TRIAL: 6, HAND_ORDER: 7 };
export const HAND_ORDER_STREAM = STREAM.HAND_ORDER;

export const SIZES = {
  // The corpus kept in the repository for the offline test.
  frozen: { straightSuits: 6, nearStraights: 1500, fours: 600, randomSets: 12000, rankSets: 8000, trials: 6000 },
  // The corpus of a run of the machine.
  full: { straightSuits: 40, nearStraights: 20000, fours: 6000, randomSets: 200000, rankSets: 120000, trials: 60000 },
};

/** Every k-subset of 0..51, in the order of its ascending codes: the corpus stores one label per subset, in this order. */
export function* subsetsOfDeck(k) {
  const chosen = Array.from({ length: k }, (_, i) => i);
  for (;;) {
    yield chosen.slice();
    let i = k - 1;
    while (i >= 0 && chosen[i] === DECK - k + i) i--;
    if (i < 0) return;
    chosen[i]++;
    for (let j = i + 1; j < k; j++) chosen[j] = chosen[j - 1] + 1;
  }
}

// A run of `length` values from `lowest` (1 to 14 - length + 1), one card a value.
const run = (rng, lowest, length) => Array.from({ length }, (_, i) => code(rankOfValue(lowest + i), rng.below(4)));

/** The card sets of five or more cards (and the structured smaller ones) whose shape the client is asked for. */
export function* cardSets(seed, sizes) {
  // Runs: every length from 3 to 10 and every lowest value, the ones that start with the ace read low included.
  let n = 0;
  for (let length = 3; length <= HAND; length++) {
    for (let lowest = 1; lowest + length - 1 <= 14; lowest++) {
      for (let rep = 0; rep < sizes.straightSuits; rep++) {
        yield run(generator(seed, STREAM.STRAIGHT, n++), lowest, length);
      }
    }
  }

  // Runs spoilt in one place: a gap, a value twice, a card far away, a wrap through K-A-2, an ace at both ends.
  for (let i = 0; i < sizes.nearStraights; i++) {
    const rng = generator(seed, STREAM.NEAR_STRAIGHT, i);
    const length = 3 + rng.below(6);
    const lowest = 1 + rng.below(15 - length);
    const cards = run(rng, lowest, length);
    const kind = rng.below(6);
    if (kind === 0) cards[rng.below(length)] = code(rankOfValue(Math.min(14, lowest + length + 1 + rng.below(2))), rng.below(4));
    if (kind === 1) { const at = rng.below(length); cards.push(code(rankOf(cards[at]), (cards[at] % 4 + 1 + rng.below(3)) % 4)); }
    if (kind === 2) cards.push(code(3 + rng.below(13), rng.below(4)));
    if (kind === 3) { cards.length = 0; for (const rank of [12, 13, 14, 15, 3, 4].slice(rng.below(3), 3 + rng.below(4))) cards.push(code(rank, rng.below(4))); }
    if (kind === 4) cards.splice(1 + rng.below(length - 1), 1);
    if (kind === 5) { cards.length = 0; for (const rank of [14, 15, 3, 4, 12, 13]) if (rng.below(3) > 0) cards.push(code(rank, rng.below(4))); }
    yield [...new Set(cards)];
  }

  // Fours of a kind: two of them, with up to two cards more, and one with up to four more.
  for (let i = 0; i < sizes.fours; i++) {
    const rng = generator(seed, STREAM.FOURS, i);
    const ranks = rng.shuffle(Array.from({ length: 13 }, (_, r) => 3 + r));
    const cards = SUITS.map((s) => code(ranks[0], s));
    if (rng.below(3) > 0) SUITS.forEach((s) => cards.push(code(ranks[1], s)));
    const more = rng.below(cards.length > 4 ? 3 : 5);
    for (let k = 0; k < more; k++) cards.push(code(ranks[2 + k], rng.below(4)));
    if (cards.length >= 5) yield cards;
  }

  // Five to ten cards of the whole deck.
  for (let i = 0; i < sizes.randomSets; i++) {
    const rng = generator(seed, STREAM.RANDOM_SET, i);
    yield rng.shuffle(Array.from({ length: DECK }, (_, c) => c)).slice(0, 5 + rng.below(6));
  }

  // One to four cards of each of two to six neighbouring ranks: what a hand's near-combinations look like.
  for (let i = 0; i < sizes.rankSets; i++) {
    const rng = generator(seed, STREAM.RANK_SET, i);
    const ranks = 2 + rng.below(5);
    const lowest = 3 + rng.below(14 - ranks);
    const cards = [];
    for (let k = 0; k < ranks; k++) {
      rng.suits(1 + rng.pick([4, 5, 1, 1])).forEach((suit) => cards.push(code(lowest + k, suit)));
    }

    if (cards.length >= 5 && cards.length <= HAND) yield cards;
    else yield rng.shuffle(Array.from({ length: DECK }, (_, c) => c)).slice(0, 5 + rng.below(6));
  }
}

// What may lie on the table: nothing, or a shape a seat can play — twos, the highest and lowest of each, on purpose; two
// fours of a kind now and then (what chopped a pair of twos).
function table(rng) {
  const kind = rng.pick([7, 10, 10, 9, 7, 7, 2, 7, 16, 2]);
  switch (kind) {
    case 0: return [];
    case 1: return [code(3 + rng.below(12), rng.below(4))];
    case 2: return [code(15, rng.below(4))];
    case 3: { const r = 3 + rng.below(12); return rng.suits(2).map((s) => code(r, s)); }
    case 4: return rng.suits(2).map((s) => code(15, s));
    case 5: { const r = 3 + rng.below(12); return rng.suits(3).map((s) => code(r, s)); }
    case 6: return rng.suits(3).map((s) => code(15, s));
    case 7: { const r = 3 + rng.below(12); return SUITS.map((s) => code(r, s)); }
    case 8: { const length = 3 + rng.below(7); return run(rng, 1 + rng.below(15 - length), length); }
    default: { const r = 3 + rng.below(11); const other = r + 1 + rng.below(14 - r); return [...SUITS.map((s) => code(r, s)), ...SUITS.map((s) => code(other, s))]; }
  }
}

// A hand that cannot hold the table's cards, built so that the interesting things happen: the table's own ranks (ties),
// fours of a kind and two of them (chops of twos), twos, aces with twos and threes (low straights), long runs.
function hand(rng, onTable) {
  const used = new Set(onTable);
  const free = [];
  for (let c = 0; c < DECK; c++) if (!used.has(c)) free.push(c);
  const size = rng.below(4) === 0 ? 1 + rng.below(HAND) : HAND;
  const cards = [];
  const take = (c) => {
    const at = free.indexOf(c);
    if (at >= 0 && cards.length < size) { free.splice(at, 1); cards.push(c); }
  };

  const mode = rng.pick([8, 10, 6, 5, 4, 5, 5, 6]);
  if (mode === 1) for (const c of onTable) for (const s of rng.suits(4)) take(code(rankOf(c), s));
  if (mode === 2) { const r = 3 + rng.below(13); for (const s of SUITS) take(code(r, s)); }
  if (mode === 3) { const r = 3 + rng.below(11); for (const rank of [r, r + 1 + rng.below(13 - r)]) for (const s of SUITS) take(code(rank, s)); }
  if (mode === 4) for (const s of rng.suits(1 + rng.below(3))) take(code(15, s));
  if (mode === 5) for (const rank of [14, 15, 3, 4, 5]) for (const s of rng.suits(1 + rng.below(2))) take(code(rank, s));
  if (mode === 6) { const lowest = 1 + rng.below(6); for (let k = 0; k < 8; k++) for (const s of rng.suits(1 + rng.below(2))) take(code(rankOfValue(lowest + k), s)); }
  if (mode === 7) for (const rank of [11, 12, 13, 14]) for (const s of rng.suits(1 + rng.below(2))) take(code(rank, s));
  rng.shuffle(free);
  while (cards.length < size) cards.push(free.pop());
  return cards.sort((a, b) => a - b);
}

/** Trial number `index`: the cards on the table and a hand, both as ascending codes. */
export function trial(seed, index) {
  const rng = generator(seed, STREAM.TRIAL, index);
  const onTable = table(rng).sort((a, b) => a - b);
  const cards = hand(rng, onTable);
  // A card twice would be two different things to the client and to the server's set of cards: never.
  if (new Set([...onTable, ...cards]).size !== onTable.length + cards.length) throw new Error(`Trial ${index} holds a card twice.`);
  return { table: onTable, hand: cards };
}
