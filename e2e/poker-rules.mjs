// The money of a Poker round (Texas Hold'em), for the end-to-end harness: written from the owner's decisions
// (docs/THIET-KE-POKER.md §3) and the contract (docs/HOP-DONG-POKER.md) — NOT from the server's rules (backend/src/Games.Poker).
// It is the harness's second reading: what a 752 must say is computed here from what the table was told, and held against
// what the server settled (testdata/poker-money.jsonl, kept true by a backend test; poker-rules.test.mjs replays every
// line). Where it can, it takes another road than the server: a hand is the best of its fives, each five judged by
// sorting and grouping its ranks (the server reads bit masks of seven cards at once); pots are PEELED — the smallest stake
// still in, again and again — where the server cuts the bets at levels. A difference between the two is a bug in one.
//
// Cards are the client's codes: (face − 1) × 4 + suit, face 1 = A … 13 = K, suit 0 ♠ 1 ♣ 2 ♦ 3 ♥ (MauBinh_CardLib.ts:46-52).

export const APPROVED_RAKE_BP = 200;   // 2 % of what each winner takes from the others (THIET-KE-POKER §3 R17)
export const BIG_BLIND_STAKES = 2;     // the client takes b from the small blind, 2b from the big (AlonePokerFullScreenGameView.ts:2086-2093)

export const faceOf = (code) => Math.floor(code / 4) + 1;
export const suitOf = (code) => code % 4;
const rankOf = (code) => (faceOf(code) === 1 ? 14 : faceOf(code));

// The client's names of the kinds (rh): AlonePokerFullScreenGameView.ts:2116-2120.
export const KIND = { HIGH: 0, PAIR: 1, TWO_PAIR: 2, TRIPLE: 3, STRAIGHT: 4, FLUSH: 5, FULL_HOUSE: 6, FOUR: 7, STRAIGHT_FLUSH: 8, ROYAL: 9 };

/** Five cards judged: their kind (the royal flush as the client names it) and the ranks that decide within it, in order. */
export function judgeFive(cards) {
  if (cards.length !== 5 || new Set(cards).size !== 5) throw new Error(`a hand is five different cards: ${cards}`);
  const ranks = cards.map(rankOf).sort((a, b) => b - a);
  const counts = new Map();
  for (const r of ranks) counts.set(r, (counts.get(r) ?? 0) + 1);
  // Groups: the most cards first, then the higher rank.
  const groups = [...counts].sort((a, b) => b[1] - a[1] || b[0] - a[0]);
  const shape = groups.map((g) => g[1]).join('');
  const flush = cards.every((c) => suitOf(c) === suitOf(cards[0]));
  const distinct = groups.length === 5;
  const wheel = distinct && ranks.join() === '14,5,4,3,2';
  const straight = distinct && (ranks[0] - ranks[4] === 4 || wheel);
  const top = wheel ? 5 : ranks[0];
  if (straight && flush) return { kind: top === 14 ? KIND.ROYAL : KIND.STRAIGHT_FLUSH, order: [top] };
  if (shape === '41') return { kind: KIND.FOUR, order: groups.map((g) => g[0]) };
  if (shape === '32') return { kind: KIND.FULL_HOUSE, order: groups.map((g) => g[0]) };
  if (flush) return { kind: KIND.FLUSH, order: ranks };
  if (straight) return { kind: KIND.STRAIGHT, order: [top] };
  if (shape === '311') return { kind: KIND.TRIPLE, order: groups.map((g) => g[0]) };
  if (shape === '221') return { kind: KIND.TWO_PAIR, order: groups.map((g) => g[0]) };
  if (shape === '2111') return { kind: KIND.PAIR, order: groups.map((g) => g[0]) };
  return { kind: KIND.HIGH, order: ranks };
}

// Above 0 when `a` beats `b`; the royal flush is the straight flush to the ace.
const strength = (j) => (j.kind === KIND.ROYAL ? KIND.STRAIGHT_FLUSH : j.kind);
function compareJudged(a, b) {
  if (strength(a) !== strength(b)) return strength(a) - strength(b);
  for (let i = 0; i < Math.max(a.order.length, b.order.length); i++) {
    const d = (a.order[i] ?? 0) - (b.order[i] ?? 0);
    if (d !== 0) return d;
  }
  return 0;
}

/**
 * The best five of five to seven cards: its kind, deciding ranks, and the five — the first five, in the order the cards are
 * given, that make it (what the client lights up: ph).
 */
export function best(cards) {
  let found = null;
  const n = cards.length;
  for (let a = 0; a < n; a++) for (let b = a + 1; b < n; b++) for (let c = b + 1; c < n; c++) for (let d = c + 1; d < n; d++) for (let e = d + 1; e < n; e++) {
    const five = [cards[a], cards[b], cards[c], cards[d], cards[e]];
    const judged = judgeFive(five);
    if (found === null || compareJudged(judged, found) > 0) found = { ...judged, five };
  }
  return found;
}

/** Above 0 when seven cards `a` beat seven cards `b`, 0 when they tie. */
export const compare = (a, b) => compareJudged(best(a), best(b));

const STREETS = ['preflop', 'flop', 'turn', 'river'];
const TURNED = [0, 3, 4, 5];

/**
 * A whole round from what the table was told, step by step, each step checked against the owner's decisions; then its pots
 * and nets. `seats`: [{seat, chips, hole}]; `board`: five codes; `steps`: ["check"|"call"|"fold", seat, "machine"?],
 * ["raise", seat, extra, "machine"?], ["runout"]. Throws at the first step the rules would refuse, or when the round does
 * not end exactly with the last step.
 */
export function playRound({ stake, rakeBp, button, seats, board, steps }) {
  const order = [...seats].sort((a, b) => a.seat - b.seat);
  const n = order.length;
  const at = (seat) => order.findIndex((x) => x.seat === seat);
  const s = new Map(order.map((x) => [x.seat, { ...x, put: 0, street: 0, folded: false, actedAt: null }]));
  // R5: the small blind after the button — the button itself when two play — the big blind after it.
  const small = order[n === 2 ? at(button) : (at(button) + 1) % n].seat;
  const big = order[(at(small) + 1) % n].seat;
  const post = (seat, amount) => {
    const x = s.get(seat);
    const paid = Math.min(amount, x.chips);
    x.put += paid;
    x.street += paid;
  };
  post(small, stake);
  post(big, stake * BIG_BLIND_STAKES);

  let street = 0;
  let maxBet = stake * BIG_BLIND_STAKES;   // the full big blind, short or not
  let fullBet = maxBet;
  const left = (x) => x.chips - x.put;
  const canBet = (x) => !x.folded && left(x) > 0;
  const owes = (x) => canBet(x) && (x.street < maxBet || (x.actedAt === null && [...s.values()].filter(canBet).length >= 2));
  const nextAfter = (seat) => {
    for (let k = 1; k <= n; k++) {
      const x = s.get(order[(at(seat) + k) % n].seat);
      if (owes(x)) return x.seat;
    }
    return null;
  };
  let turn = nextAfter(big);
  let phase = turn === null ? 'runout' : 'betting';
  let lastMove = null;

  const nextStreet = () => {
    if (street === 3) {
      phase = 'over';
      return;
    }
    street++;
    maxBet = 0;
    fullBet = 0;
    for (const x of s.values()) {
      x.street = 0;
      x.actedAt = null;
    }
    turn = [...s.values()].filter(canBet).length >= 2 ? nextAfter(button) : null;
    phase = turn === null ? 'runout' : 'betting';
  };

  steps.forEach((step, i) => {
    const where = `step ${i} ${JSON.stringify(step)} on the ${STREETS[street]}`;
    if (phase === 'over') throw new Error(`${where}: the round is over`);
    const [kind, seat] = step;
    if (kind === 'runout') {
      if (phase !== 'runout') throw new Error(`${where}: somebody can still bet`);
      nextStreet();
      return;
    }
    if (phase !== 'betting' || turn !== seat) throw new Error(`${where}: not this seat's turn (${turn})`);
    const x = s.get(seat);
    const machine = step.at(-1) === 'machine';
    if (machine && kind !== (x.street === maxBet ? 'check' : 'fold')) throw new Error(`${where}: the machine checks when it can and folds otherwise`);
    const facing = maxBet;
    if (kind === 'check' || (kind === 'call' && x.street >= maxBet)) {
      if (x.street !== maxBet) throw new Error(`${where}: a check below the table's bet`);
    } else if (kind === 'call') {
      const pay = Math.min(maxBet - x.street, left(x));
      x.put += pay;
      x.street += pay;
    } else if (kind === 'fold') {
      x.folded = true;
    } else if (kind === 'raise') {
      const extra = step[2];
      // R10: nobody reopened this seat's raising since it acted? R8: what the richest other seat still in could answer.
      if (x.actedAt !== null && x.actedAt >= fullBet) throw new Error(`${where}: this seat's raising is closed`);
      const answers = [...s.values()].filter((o) => o !== x && !o.folded).map((o) => left(o) - (maxBet - o.street));
      const most = Math.min(left(x) - (maxBet - x.street), Math.max(0, ...answers));
      if (most <= 0 || extra > most || extra < Math.min(stake, most)) throw new Error(`${where}: a raise of ${extra} outside ${Math.min(stake, most)}…${most}`);
      const to = maxBet + extra;
      x.put += to - x.street;
      x.street = to;
      if (extra >= stake) fullBet = to;
      maxBet = to;
    } else throw new Error(`${where}: no such step`);
    x.actedAt = kind === 'raise' ? maxBet : facing;
    lastMove = seat;
    if ([...s.values()].filter((o) => !o.folded).length === 1) {
      phase = 'over';
      return;
    }
    turn = nextAfter(seat);
    if (turn === null) nextStreet();
  });
  if (phase !== 'over') throw new Error('the steps end before the round does');

  const turned = board.slice(0, TURNED[street]);
  return { lastMove, turned, ...settle([...s.values()], rakeBp, button, order.map((x) => x.seat), turned) };
}

/**
 * The pots of a finished round, PEELED: take the smallest stake still in among the seats still in that have something left,
 * make a pot of that much from every seat (what the folded put in included), share it among the best hands of the seats
 * still in that reached it — equal parts, the chips left over one by one to the winners in the order of the table after
 * the button; until the seats still in have nothing left — the last pot takes whatever is left. Then the rake of each share
 * on what its winner takes from the others, rounded down, and each seat's net.
 */
export function settle(seats, rakeBp, button, tableOrder, turned) {
  const left = new Map(seats.map((x) => [x.seat, x.put]));
  const stillIn = seats.filter((x) => !x.folded);
  const showdown = stillIn.length >= 2;
  if (showdown && turned.length !== 5) throw new Error('hands are shown with the whole board');
  const hands = new Map(stillIn.map((x) => [x.seat, showdown ? best([...x.hole, ...turned]) : null]));
  const afterButton = (seat) => (tableOrder.indexOf(seat) - tableOrder.indexOf(button) - 1 + tableOrder.length) % tableOrder.length;
  const pots = [];
  while (stillIn.some((x) => left.get(x.seat) > 0)) {
    const reaching = stillIn.filter((x) => left.get(x.seat) > 0);
    const step = Math.min(...reaching.map((x) => left.get(x.seat)));
    const last = reaching.every((x) => left.get(x.seat) === step);
    let amount = 0;
    const putIn = new Map();
    for (const x of seats) {
      const part = last ? left.get(x.seat) : Math.min(left.get(x.seat), step);
      putIn.set(x.seat, part);
      amount += part;
      left.set(x.seat, left.get(x.seat) - part);
    }
    let winners = reaching;
    if (showdown) {
      const top = reaching.reduce((a, b) => (compareJudged(hands.get(b.seat), hands.get(a.seat)) > 0 ? b : a));
      winners = reaching.filter((x) => compareJudged(hands.get(x.seat), hands.get(top.seat)) === 0);
    }
    winners = [...winners].sort((a, b) => afterButton(a.seat) - afterButton(b.seat));
    const each = Math.floor(amount / winners.length);
    let odd = amount - each * winners.length;
    const shares = winners.map((w) => {
      const share = each + (odd-- > 0 ? 1 : 0);
      const take = share - putIn.get(w.seat);
      if (!Number.isSafeInteger(take * rakeBp)) throw new Error('the rake is past what a number holds exactly');
      return [w.seat, share, take, Math.floor((take * rakeBp) / 10_000)];
    });
    pots.push({ amount, contenders: reaching.map((x) => x.seat).sort((a, b) => a - b), shares });
  }
  const nets = new Map(seats.map((x) => [x.seat, 0 - x.put]));
  for (const pot of pots) for (const [seat, share, , rake] of pot.shares) nets.set(seat, nets.get(seat) + share - rake);
  const shown = showdown ? stillIn.map((x) => [x.seat, hands.get(x.seat).kind, hands.get(x.seat).five]).sort((a, b) => a[0] - b[0]) : [];
  const all = pots.flatMap((p) => p.shares);
  return {
    puts: new Map(seats.map((x) => [x.seat, x.put])),
    pots,
    nets,
    rake: all.reduce((sum, sh) => sum + sh[3], 0),
    collected: all.reduce((sum, sh) => sum + sh[2], 0),
    shown,
  };
}
