// The money of Blackjack, a second reading: written from the rules image and the owner's decisions (docs/THIET-KE-BLACKJACK.md §3), not
// from backend/src/Games.Blackjack. From how the hands ended it works out what each player put in and got back; the corpus
// (testdata/blackjack-money.jsonl, kept true by Games.Blackjack.Tests.MoneyCorpusTests) says what the rules settled.

// A card's number on the wire: 0-3 aces, 4-7 twos … 36-39 tens, 40-43 jacks, 44-47 queens, 48-51 kings.
const rankOf = (code) => Math.floor(code / 4) + 1;

/** The best count at most 21 when there is one: count every ace as 1, then raise one of them by 10 when that fits. */
export function count(codes) {
  let total = 0;
  let aces = 0;
  for (const code of codes) {
    const rank = rankOf(code);
    if (rank === 1) aces++;
    total += Math.min(rank, 10);
  }
  return aces > 0 && total + 10 <= 21 ? total + 10 : total;
}

const isNatural = (codes, split) => !split && codes.length === 2 && count(codes) === 21;

/** What a seat's hand brings back against the dealer's final cards: the bet included. */
export function handReturn(hand, split, dealer) {
  const mine = count(hand.cards);
  const theirs = count(dealer);
  const natural = isNatural(hand.cards, split);
  const dealerNatural = isNatural(dealer, false);
  if (mine > 21) return 0;
  if (natural && dealerNatural) return hand.bet;
  if (natural) return hand.bet + Math.floor((hand.bet * 3) / 2); // 3:2, rounded down
  if (dealerNatural) return 0;
  if (theirs > 21 || mine > theirs) return hand.bet * 2; // 1:1
  return mine === theirs ? hand.bet : 0;
}

/** What each player put in and got back in a round of the corpus. Bets on a pair end at the deal: 11:1 on two cards of one rank. */
export function moneyOf(line) {
  const money = new Map(line.seats.map((seat) => [seat.p, { in: seat.bet, back: 0 }]));
  // A pair is judged on the two first cards a seat was dealt: a seat that split shows them as the first card of each hand.
  const firstTwo = new Map(line.seats.map((seat) => [
    seat.p,
    seat.hands.length === 2 ? [seat.hands[0].cards[0], seat.hands[1].cards[0]] : seat.hands[0].cards.slice(0, 2),
  ]));
  for (const pair of line.pairs) {
    const [a, b] = firstTwo.get(pair.on);
    const entry = money.get(pair.by);
    entry.in += pair.amount;
    if (rankOf(a) === rankOf(b)) entry.back += pair.amount * 12;
  }
  for (const seat of line.seats) {
    const entry = money.get(seat.p);
    const split = seat.hands.length === 2;
    entry.in += seat.insurance;
    // A split or a double down each charge once more what the hand stood at.
    const standing = seat.hands.reduce((sum, hand) => sum + hand.bet, 0);
    entry.in += standing - seat.bet;
    if (seat.exit === 1) {
      entry.back += Math.floor(seat.bet / 2); // Surrender: half back.
    } else if (seat.exit === 2) {
      entry.back += seat.bet * 2; // Even money: 1:1, at once.
    } else {
      for (const hand of seat.hands) entry.back += handReturn(hand, split, line.dealer);
      if (seat.insurance > 0 && isNatural(line.dealer, false)) entry.back += seat.insurance * 3; // 2:1
    }
  }
  return money;
}
