// What the corpus asks the client: card sets to classify, and (table, hand) trials in which every subset of the hand is
// a candidate play. Everything is drawn from a seeded generator, one stream per case, so the same seed and sizes give
// the same corpus on any machine and with any number of workers.
//
// A card is its wire code: (face - 1) * 4 + suit, face 1 = A, 2 = 2, 3..13 = 3..K; suit 0 spades, 1 clubs, 2 diamonds,
// 3 hearts. Ranks below are on the game's scale: 3..13, 14 the ace, 15 the two.

export const DECK = 52;
export const HAND = 13;

export const code = (rank, suit) => ((rank === 14 ? 1 : rank === 15 ? 2 : rank) - 1) * 4 + suit;
export const rankOf = (c) => { const face = Math.floor(c / 4) + 1; return face === 1 ? 14 : face === 2 ? 15 : face; };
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

const STREAM = { STRAIGHT: 1, NEAR_STRAIGHT: 2, PAIR_RUN: 3, NEAR_PAIR_RUN: 4, RANDOM_SET: 5, RANK_SET: 6, TRIAL: 7, HAND_ORDER: 8 };
export const HAND_ORDER_STREAM = STREAM.HAND_ORDER;

export const SIZES = {
  // The corpus kept in the repository for the offline test: a few megabytes.
  frozen: { straightSuits: 8, nearStraights: 1500, pairRunSamples: 300, nearPairRuns: 1500, randomSets: 20000, rankSets: 12000, trials: 10000 },
  // The corpus of a run of the machine: hundreds of thousands of card sets, hundreds of millions of candidate plays.
  full: { straightSuits: 40, nearStraights: 20000, pairRunSamples: 3000, nearPairRuns: 20000, randomSets: 300000, rankSets: 150000, trials: 40000 },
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

function* cartesian(lists) {
  const index = lists.map(() => 0);
  for (;;) {
    yield lists.map((list, i) => list[index[i]]);
    let i = lists.length - 1;
    while (i >= 0 && index[i] === lists[i].length - 1) index[i--] = 0;
    if (i < 0) return;
    index[i]++;
  }
}

const PAIRS_OF_SUITS = [[0, 1], [0, 2], [0, 3], [1, 2], [1, 3], [2, 3]];

/** The card sets of five or more cards (and the structured smaller ones) whose shape the client is asked for. */
export function* cardSets(seed, sizes) {
  // Runs of single cards: every length from 3 to 13 and every lowest rank, the ones that reach the two included.
  let n = 0;
  for (let length = 3; length <= 13; length++) {
    for (let lowest = 3; lowest + length - 1 <= 15; lowest++) {
      for (let rep = 0; rep < sizes.straightSuits; rep++) {
        const rng = generator(seed, STREAM.STRAIGHT, n++);
        yield Array.from({ length }, (_, i) => code(lowest + i, rng.below(4)));
      }
    }
  }

  // Runs spoilt in one place: a gap, a rank twice, a card far away, a wrap from the ace or the two to the three.
  for (let i = 0; i < sizes.nearStraights; i++) {
    const rng = generator(seed, STREAM.NEAR_STRAIGHT, i);
    const length = 3 + rng.below(8);
    const lowest = 3 + rng.below(13 - length);
    const run = Array.from({ length }, (_, k) => code(lowest + k, rng.below(4)));
    const kind = rng.below(5);
    if (kind === 0) run[rng.below(length)] = code(Math.min(15, lowest + length + 1 + rng.below(2)), rng.below(4));
    if (kind === 1) { const at = rng.below(length); run.push(code(lowest + at, (run[at] % 4 + 1 + rng.below(3)) % 4)); }
    if (kind === 2) run.push(code(3 + rng.below(13), rng.below(4)));
    if (kind === 3) { run.length = 0; for (const rank of [14, 15, 3, 4, 5].slice(rng.below(2), 3 + rng.below(3))) run.push(code(rank, rng.below(4))); }
    if (kind === 4) run.splice(1 + rng.below(length - 1), 1);
    yield [...new Set(run)];
  }

  // Runs of pairs: two, three and four pairs with every choice of suits and every lowest rank, the ones that reach the
  // twos included; five and six pairs sampled.
  for (const pairs of [2, 3, 4]) {
    for (let lowest = 3; lowest + pairs - 1 <= 15; lowest++) {
      for (const choice of cartesian(Array.from({ length: pairs }, () => PAIRS_OF_SUITS))) {
        yield choice.flatMap((suits, i) => suits.map((suit) => code(lowest + i, suit)));
      }
    }
  }

  n = 0;
  for (const pairs of [5, 6]) {
    for (let lowest = 3; lowest + pairs - 1 <= 15; lowest++) {
      for (let rep = 0; rep < sizes.pairRunSamples / 10; rep++) {
        const rng = generator(seed, STREAM.PAIR_RUN, n++);
        yield Array.from({ length: pairs }, (_, i) => rng.suits(2).map((suit) => code(lowest + i, suit))).flat();
      }
    }
  }

  // Runs of pairs spoilt in one place: a pair that is a triple or a four, a single card, a pair two ranks further.
  for (let i = 0; i < sizes.nearPairRuns; i++) {
    const rng = generator(seed, STREAM.NEAR_PAIR_RUN, i);
    const pairs = 2 + rng.below(4);
    const lowest = 3 + rng.below(14 - pairs);
    const counts = Array.from({ length: pairs }, () => 2);
    const kind = rng.below(4);
    const at = rng.below(pairs);
    if (kind === 0) counts[at] = 3;
    if (kind === 1) counts[at] = 4;
    if (kind === 2) counts[at] = 1;
    const cards = counts.flatMap((count, k) => rng.suits(count).map((suit) => code(lowest + k, suit)));
    if (kind === 3) rng.suits(2).forEach((suit) => cards.push(code(Math.min(15, lowest + pairs + 1), suit)));
    yield [...new Set(cards)];
  }

  // Five to thirteen cards of the whole deck.
  for (let i = 0; i < sizes.randomSets; i++) {
    const rng = generator(seed, STREAM.RANDOM_SET, i);
    yield rng.shuffle(Array.from({ length: DECK }, (_, c) => c)).slice(0, 5 + rng.below(9));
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
    else yield rng.shuffle(Array.from({ length: DECK }, (_, c) => c)).slice(0, 5 + rng.below(9));
  }
}

// What may lie on the table: nothing, or one of the seven shapes — twos, and the highest and lowest of each, on purpose.
function table(rng) {
  const kind = rng.pick([6, 9, 14, 9, 11, 6, 2, 9, 1, 11, 14, 12]);
  switch (kind) {
    case 0: return [];
    case 1: return [code(3 + rng.below(12), rng.below(4))];
    case 2: return [code(15, rng.below(4))];
    case 3: { const r = 3 + rng.below(12); return rng.suits(2).map((s) => code(r, s)); }
    case 4: return rng.suits(2).map((s) => code(15, s));
    case 5: { const r = 3 + rng.below(12); return rng.suits(3).map((s) => code(r, s)); }
    case 6: return rng.suits(3).map((s) => code(15, s));
    case 7: { const r = 3 + rng.below(12); return SUITS.map((s) => code(r, s)); }
    case 8: return SUITS.map((s) => code(15, s));
    case 9: { const length = 3 + rng.below(10); const lowest = 3 + rng.below(13 - length); return Array.from({ length }, (_, i) => code(lowest + i, rng.below(4))); }
    default: {
      const pairs = kind === 10 ? 3 : 4;
      const lowest = 3 + rng.below(13 - pairs);
      return Array.from({ length: pairs }, (_, i) => rng.suits(2).map((s) => code(lowest + i, s))).flat();
    }
  }
}

// A hand that cannot hold the table's cards, built so that the interesting things happen: the table's own ranks (ties),
// pairs and fours of neighbouring ranks (bombs), twos, the pairs from the queen to the two, long runs.
function hand(rng, onTable) {
  const used = new Set(onTable);
  const free = [];
  for (let c = 0; c < DECK; c++) if (!used.has(c)) free.push(c);
  const size = rng.below(4) === 0 ? 1 + rng.below(12) : HAND;
  const cards = [];
  const take = (c) => {
    const at = free.indexOf(c);
    if (at >= 0 && cards.length < size) { free.splice(at, 1); cards.push(c); }
  };

  const mode = rng.pick([8, 10, 8, 4, 5, 4, 5]);
  if (mode === 1) for (const c of onTable) for (const s of rng.suits(4)) take(code(rankOf(c), s));
  if (mode === 2) { const lowest = 3 + rng.below(10); for (let k = 0; k < 4; k++) for (const s of rng.suits(2 + rng.below(3))) take(code(Math.min(15, lowest + k), s)); }
  if (mode === 3) { const r = 3 + rng.below(13); for (const s of SUITS) take(code(r, s)); }
  if (mode === 4) for (const r of [12, 13, 14, 15]) for (const s of rng.suits(2 + rng.below(2))) take(code(r, s));
  if (mode === 5) for (const s of rng.suits(2 + rng.below(3))) take(code(15, s));
  if (mode === 6) { const lowest = 3 + rng.below(6); for (let k = 0; k < 8; k++) for (const s of rng.suits(1 + rng.below(2))) take(code(lowest + k, s)); }
  rng.shuffle(free);
  while (cards.length < size) cards.push(free.pop());
  return cards.sort((a, b) => a - b);
}

/** Trial number `index`: the cards on the table and a hand, both as ascending codes. */
export function trial(seed, index) {
  const rng = generator(seed, STREAM.TRIAL, index);
  const onTable = table(rng).sort((a, b) => a - b);
  return { table: onTable, hand: hand(rng, onTable) };
}
