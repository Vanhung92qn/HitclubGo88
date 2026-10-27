// The money of a Liêng round, for the end-to-end harness: written from the rule sheet (Client/assets/base-tableview/data/
// sprites/luatchoi/lc_lieng.png), the owner's decisions (docs/THIET-KE-LIENG.md §3) and the contract (docs/HOP-DONG-LIENG.md)
// — NOT from the server's rules (backend/src/Games.Lieng). It is the harness's second reading: what a 702 must say is
// computed here from what the table was told, and held against what the server settled (testdata/lieng-money.jsonl, kept
// true by a backend test; lieng-rules.test.mjs replays every line). Where it can, it takes another road than the server:
// straights are a list of the twelve runs, and pots are PEELED — the smallest stake still in, again and again — where the
// server cuts the bets at levels. A difference between the two is a bug in one of them.
//
// Cards are the client's codes: (face − 1) × 4 + suit, face 1 = A … 13 = K, suit 0 ♠ 1 ♣ 2 ♦ 3 ♥ (MauBinh_CardLib.ts:46-52).

export const APPROVED_RAKE_BP = 200;             // 2 % of what a pot's winner takes from the others (THIET-KE-LIENG §3 M3)
export const MOST_SHOWN = 2;                      // "lật" two cards at the most

export const faceOf = (code) => Math.floor(code / 4) + 1;
export const suitOf = (code) => code % 4;
// ♦ > ♥ > ♣ > ♠ ("Chất được tính theo thứ tự sau: ♦ > ♥ > ♣ > ♠").
const SUIT_STRENGTH = [0, 1, 3, 2];
// 2 the lowest, A the highest ("Thứ tự các lá bài bé nhất là 2 và lớn nhất là A").
const rankOf = (code) => (faceOf(code) === 1 ? 14 : faceOf(code));
// A 1, 2 to 9 their face, 10 J Q K nothing.
const pointsOf = (code) => (faceOf(code) < 10 ? faceOf(code) : 0);

// The twelve runs, faces ascending, lowest first: A-2-3, 2-3-4 … J-Q-K, then Q-K-A. K-A-2 is none.
const RUNS = [...Array.from({ length: 11 }, (_, i) => [i + 1, i + 2, i + 3]), [1, 12, 13]];

export const KIND = { POINTS: 0, PICTURES: 1, STRAIGHT: 2, TRIPLE: 3 };

// A card's strength when two are compared: suit first, rank second.
const cardStrength = (code) => SUIT_STRENGTH[suitOf(code)] * 100 + rankOf(code);

/** Three cards judged: kind, what decides within the kind, the best card, and the client's label (rh). */
export function judge(cards) {
  if (cards.length !== 3 || new Set(cards).size !== 3) throw new Error(`a hand is three different cards: ${cards}`);
  const faces = cards.map(faceOf).sort((a, b) => a - b);
  const best = Math.max(...cards.map(cardStrength));
  if (faces[0] === faces[2]) return { kind: KIND.TRIPLE, height: rankOf(cards[0]), best, label: 12 };
  const run = RUNS.findIndex((r) => r[0] === faces[0] && r[1] === faces[1] && r[2] === faces[2]);
  if (run >= 0) return { kind: KIND.STRAIGHT, height: run + 1, best, label: 11 };
  if (faces.every((f) => f >= 11)) return { kind: KIND.PICTURES, height: 0, best, label: 10 };
  const points = cards.reduce((sum, code) => sum + pointsOf(code), 0) % 10;
  return { kind: KIND.POINTS, height: points, best, label: points };
}

/** Above 0 when `a` beats `b`. */
export function compare(a, b) {
  const x = judge(a);
  const y = judge(b);
  return x.kind - y.kind || x.height - y.height || x.best - y.best;
}

/**
 * A whole round from what the table was told, step by step, each step checked against the rules as the sheet and the
 * owner's decisions say them; then its pots and nets. `seats`: [{seat, chips, hand}]; `steps`: ["open"], ["show", seat,
 * [codes]], ["check"|"call"|"fold", seat, "machine"?], ["raise", seat, extra, "machine"?]. Throws at the first step the rules
 * would refuse, or when the round does not end exactly with the last step.
 */
export function playRound({ stake, rakeBp, first, seats, steps }) {
  const order = [...seats].sort((a, b) => a.seat - b.seat);
  const s = new Map(order.map((x) => [x.seat, { ...x, bet: stake, folded: false, acted: false, shown: [] }]));
  for (const x of s.values()) if (x.chips < stake) throw new Error(`seat ${x.seat} cannot pay the ante`);
  let maxBet = stake;
  let phase = 'squeeze';
  let turn = null;
  let lastMove = null;
  const canBet = (x) => !x.folded && x.bet < x.chips;
  const owes = (x) => canBet(x) && (x.bet < maxBet || (!x.acted && [...s.values()].filter(canBet).length >= 2));
  const nextFrom = (seat, inclusive) => {
    const at = order.findIndex((x) => x.seat === seat);
    for (let k = inclusive ? 0 : 1; k <= order.length; k++) {
      const x = s.get(order[(at + k) % order.length].seat);
      if (owes(x)) return x.seat;
    }
    return null;
  };

  steps.forEach((step, i) => {
    const where = `step ${i} ${JSON.stringify(step)}`;
    if (phase === 'over') throw new Error(`${where}: the round is over`);
    const [kind, seat] = step;
    if (kind === 'show') {
      const x = s.get(seat);
      const cards = step[2];
      if (!x || x.folded || cards.length < 1 || x.shown.length + cards.length > MOST_SHOWN
        || cards.some((c) => !x.hand.includes(c) || x.shown.includes(c)) || new Set(cards).size !== cards.length) throw new Error(`${where}: not a show the rules take`);
      x.shown.push(...cards);
      return;
    }
    if (kind === 'open') {
      if (phase !== 'squeeze') throw new Error(`${where}: the betting opens once`);
      phase = 'betting';
      turn = nextFrom(first, true);
      if (turn === null) phase = 'over';
      return;
    }
    if (phase !== 'betting' || turn !== seat) throw new Error(`${where}: not this seat's turn (${turn})`);
    const x = s.get(seat);
    const machine = step.at(-1) === 'machine';
    if (machine && kind !== (x.bet === maxBet ? 'check' : 'fold')) throw new Error(`${where}: the machine checks when it can and folds otherwise`);
    if (kind === 'check') {
      if (x.bet !== maxBet) throw new Error(`${where}: a check below the table's bet`);
    } else if (kind === 'call') {
      x.bet = Math.min(maxBet, x.chips);
    } else if (kind === 'fold') {
      x.folded = true;
    } else if (kind === 'raise') {
      const extra = step[2];
      const others = [...s.values()].filter((o) => o !== x && !o.folded).map((o) => o.chips - maxBet);
      const most = Math.min(x.chips - maxBet, Math.max(0, ...others));
      if (most <= 0 || extra > most || extra < Math.min(stake, most)) throw new Error(`${where}: a raise of ${extra} outside ${Math.min(stake, most)}…${most}`);
      x.bet = maxBet + extra;
      maxBet = x.bet;
    } else throw new Error(`${where}: no such step`);
    x.acted = true;
    lastMove = seat;
    turn = nextFrom(seat, false);
    if (turn === null) phase = 'over';
  });
  if (phase !== 'over') throw new Error('the steps end before the round does');

  return { bets: new Map([...s.values()].map((x) => [x.seat, x.bet])), lastMove, ...settle([...s.values()], rakeBp) };
}

/**
 * The pots of a finished round, PEELED: take the smallest stake still in among the seats still in that have something
 * left, make a pot of that much from every seat (what the folded put in included), give it to the best hand among the
 * seats still in that reached it; until the seats still in have nothing left — the last pot takes whatever is left. Then
 * the rake of each pot on what its winner takes from the others, rounded down, and each seat's net.
 */
export function settle(seats, rakeBp) {
  const left = new Map(seats.map((x) => [x.seat, x.bet]));
  const inRound = seats.filter((x) => !x.folded);
  const best = (list) => list.reduce((a, b) => (compare(b.hand, a.hand) > 0 ? b : a));
  const pots = [];
  while (inRound.some((x) => left.get(x.seat) > 0)) {
    const reaching = inRound.filter((x) => left.get(x.seat) > 0);
    const step = Math.min(...reaching.map((x) => left.get(x.seat)));
    const last = reaching.every((x) => left.get(x.seat) === step);
    let amount = 0;
    const shares = new Map();
    for (const x of seats) {
      const share = last ? left.get(x.seat) : Math.min(left.get(x.seat), step);
      shares.set(x.seat, share);
      amount += share;
      left.set(x.seat, left.get(x.seat) - share);
    }
    const winner = best(reaching);
    const take = amount - shares.get(winner.seat);
    const rake = Math.floor((take * rakeBp) / 10_000);
    if (!Number.isSafeInteger(take * rakeBp)) throw new Error('the rake is past what a number holds exactly');
    pots.push({ amount, winner: winner.seat, contenders: reaching.map((x) => x.seat).sort((a, b) => a - b), take, rake });
  }
  const nets = new Map(seats.map((x) => [x.seat, -x.bet]));
  for (const pot of pots) nets.set(pot.winner, nets.get(pot.winner) + pot.amount - pot.rake);
  const shown = inRound.length >= 2 ? inRound.map((x) => [x.seat, judge(x.hand).label]).sort((a, b) => a[0] - b[0]) : [];
  return { pots, nets, rake: pots.reduce((sum, p) => sum + p.rake, 0), collected: pots.reduce((sum, p) => sum + p.take, 0), shown };
}
