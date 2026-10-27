// Phỏm's rules as the end-to-end harness needs them — an INDEPENDENT reading of the owner's rules of 2026-10-26
// (docs/HOP-DONG-PHOM.md §8), written here without the backend's code, so that a flow can hold every number a page is
// shown (855.ps[].mX, 853.fP.mX) and every meld it sees (854, 856) against the rules and not against the server's own
// arithmetic. The backend's settlement is held against this module on the same rounds (phom-rules.test.mjs repeats the
// amounts of backend/tests/Games.Phom.Tests by hand).
// Pure: no I/O. Tested by phom-rules.test.mjs (node --test).

/** A card's code (MauBinh_CardLib.ts:46-52): (face − 1) × 4 + suit, face 1 = A … 13 = K, suit 0 ♠ 1 ♣ 2 ♦ 3 ♥. */
export const faceOf = (code) => Math.floor(code / 4) + 1;
export const suitOf = (code) => code % 4;

/** What a card left in the hand costs at the end: its face (A = 1 … K = 13). */
export const pointsOf = (codes) => codes.reduce((sum, code) => sum + faceOf(code), 0);

/** The client's words for 855.ps[].fT (AlonePhomFullScreenGameView.ts:2200); 13 is never sent in the first release. */
export const PLACE = Object.freeze({ NONE: 0, SECOND: 2, THIRD: 3, LAST: 4, NO_MELD: 5, DRY_WIN: 6, COVERED_WIN: 7, COVERED_FULL_WIN: 8, FULL_WIN: 9,
  WIN: 10, FIRST: 11, COVERS_TABLE: 12 });

/** In stakes: a card eaten, the final card eaten, every seat to a winner, the places of a round played out. */
export const PRICE = Object.freeze({ EAT: 1, FINAL_EAT: 4, WIN: 5, [PLACE.SECOND]: 1, [PLACE.THIRD]: 2, [PLACE.LAST]: 3, [PLACE.NO_MELD]: 4 });

/** The rake of the card games: 2% of what the winner collects at the end, never of eat money. */
export const APPROVED_RAKE_BP = 200;

/** The hold at the deal, in stakes: every other seat eats three of a seat's cards (1 + 1 + 4), then it covers the table. */
export const holdInStakes = (seats) => {
  if (!Number.isInteger(seats) || seats < 2 || seats > 4) throw new Error(`a round has 2 to 4 seats, not ${seats}`);
  return (seats - 1) * (PRICE.EAT + PRICE.EAT + PRICE.FINAL_EAT + PRICE.WIN);
};

/** A meld: three or four cards of one face, or three or more of one suit whose faces follow (A low; never around the king). */
export function isMeld(codes) {
  if (!Array.isArray(codes) || codes.length < 3 || new Set(codes).size !== codes.length) return false;
  if (codes.some((code) => !Number.isInteger(code) || code < 0 || code > 51)) return false;
  const faces = codes.map(faceOf).sort((a, b) => a - b);
  if (codes.length <= 4 && faces.every((face) => face === faces[0])) return true;
  return codes.every((code) => suitOf(code) === suitOf(codes[0])) && faces.every((face, i) => face === faces[0] + i);
}

/**
 * The nets of a finished round, by seat, and the rake. The round as the harness learned it from the frames:
 *   { seats: [uid…], winner, ending: 'played' | 'win', places: {uid: PLACE}, covering: uid | null, eats: [{eater, victim, final}] }
 * Played out: each loser pays the winner its place's price; a win: every other seat pays 5 — or the covering seat
 * alone pays 5 for each other seat. Eat money seat to seat, whoever wins. The rake: ⌊collected × bp / 10,000⌋, paid by
 * the winner from the end-of-round money alone.
 */
export function settleRound(round, stake, rakeBp = APPROVED_RAKE_BP) {
  if (!Number.isSafeInteger(stake) || stake < 1) throw new Error(`a stake of ${stake}`);
  const nets = Object.fromEntries(round.seats.map((seat) => [seat, 0]));
  let collected = 0;
  for (const seat of round.seats) {
    if (seat === round.winner) continue;
    let stakes;
    if (round.ending === 'played') {
      stakes = PRICE[round.places[seat]];
      if (stakes === undefined) throw new Error(`seat ${seat} lost a round played out as place ${round.places[seat]}`);
    } else if (round.covering === null || round.covering === undefined) {
      stakes = PRICE.WIN;
    } else {
      stakes = seat === round.covering ? PRICE.WIN * (round.seats.length - 1) : 0;
    }

    nets[seat] -= stakes * stake;
    collected += stakes * stake;
  }

  const rake = Math.floor((collected * rakeBp) / 10_000);
  nets[round.winner] += collected - rake;
  for (const eat of round.eats) {
    const price = (eat.final ? PRICE.FINAL_EAT : PRICE.EAT) * stake;
    nets[eat.victim] -= price;
    nets[eat.eater] += price;
  }

  return { nets, collected, rake };
}
