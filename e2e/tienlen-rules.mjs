// The MONEY of a round of Tiến Lên Miền Nam, written a second time for the end-to-end harness (tienlen-flow.mjs; check
// V11 of docs/THIET-KE-P6.md §8): what every seat must get, the rake and the base it is taken from, computed from what a
// PAGE SEES on the wire and from nothing else — the plays told to the table (251), the amount on the frame of a chop
// (251.fP.mX), the last play and the cards left of the result (252). The harness compares the answer with what the 252
// says, with what the database stored and with what the client shows: a server that pays the wrong seat, takes another
// rake or forgets a chop is caught even though its own numbers add up.
//
// It is an INDEPENDENT reading of the rules: written from the sheet the player reads (the client's lc_tlmn.png,
// transcribed in docs/soat/p6/recon-tlmn-client.md §10.3), from the owner's decisions where the sheet is silent
// (docs/THIET-KE-P6.md §12: G1-G7; §5.6: "chặt nào tính chặt đó", the price table, the rake) and from the wire contract
// (docs/HOP-DONG-TIEN-LEN.md §6, §9) — NOT from backend/src/Games.TienLen. The two are held against each other on a
// corpus the server's own settlement wrote (testdata/tienlen-money.jsonl; tienlen-rules.test.mjs): a difference is a
// finding in one of the two, never something to align quietly.
//
// The rules, each with the line it comes from:
//   sheet "Mỗi lá bài là 1 lần tiền cược"        a card left costs one stake
//   sheet "Heo Đỏ: phạt 6 lá / Heo Đen: 3 lá"    a two left costs 6 (♦ ♥) or 3 (♠ ♣) more — G1: on top of being a card
//   sheet "Thối Ba Đôi Thông 6 / Tứ quý 10 / Tứ Đôi Thông 10"
//                                                 sets left in a hand — G3: the hand is split into sets so that the
//                                                 penalty is the HIGHEST, a card in one set; G4: four twos are four twos
//                                                 AND a four of a kind (18 + 10)
//   sheet "Thua Cóng: phạt 26 lá và bị kiểm bài" a seat that played no card: 26 IN PLACE of its 13 cards (G5), and its
//                                                 twos and sets on top
//   sheet "Bị Đút 3 Bích: phạt gấp đôi số lá"    the winner went out on the three of spades alone: the COUNT doubles —
//                                                 26 becomes 52 (G6) — the penalties do not (G2)
//   sheet "Ăn trắng: mỗi người bị phạt 26 lá"    a hand that wins at the deal: 26 a seat, nothing inspected (G7)
//   §5.6 points 1-4                               a chop: a set (three pairs in a row, four of a kind, four pairs in a
//                                                 row) played on a two, a pair of twos or another set. The seat whose
//                                                 cards lay there owes the chopper the PRICE of those cards — what they
//                                                 would cost left in a hand — whoever wins; each chop is a bill of its own
//   §5.6 "Phế và gốc tính phế"                    the winner collects the losers' end-of-round bills and pays the rake:
//                                                 ⌊collected × 2 %⌋; no rake on chop money
// Pure: no I/O, no clock. Tested by tienlen-rules.test.mjs (node --test).

/** The rake the owner approved, in basis points of what the winner collects at the end (THIET-KE-P6 §5.6). */
export const APPROVED_RAKE_BP = 200;

/** What a seat is made to keep for a round: 100 stakes, whatever the table's size (§5.6, G8). */
export const HOLD_IN_STAKES = 100;

/** HOP-DONG-TIEN-LEN §6.1: code = (face − 1) × 4 + suit; face 1 = A, 2 = 2, 3 … 13 = 3 … K; suit 0 ♠ 1 ♣ 2 ♦ 3 ♥. */
export const THREE_OF_SPADES = 8;
const TWO = 15;

/** The rank a card is ordered by: 3 … 13 (K), 14 (A), 15 (2). */
export function rankOf(code) {
  if (!Number.isInteger(code) || code < 0 || code > 51) throw new Error(`not a card: ${JSON.stringify(code)}`);
  const face = Math.floor(code / 4) + 1;
  return face === 1 ? 14 : face === 2 ? TWO : face;
}

export const suitOf = (code) => code % 4;
const isTwo = (code) => rankOf(code) === TWO;
const isRed = (code) => suitOf(code) >= 2;

const PRICE = { blackTwo: 3, redTwo: 6, threePairs: 6, fourOfAKind: 10, fourPairs: 10 };
const CONG_CARDS = 26;
const INSTANT_WIN_CARDS = 26;
const HAND = 13;

// How many cards of each rank: index 3 … 15.
function countsOf(cards) {
  const counts = new Array(16).fill(0);
  for (const code of cards) counts[rankOf(code)] += 1;
  return counts;
}

function distinct(cards, what) {
  if (!Array.isArray(cards)) throw new Error(`${what}: not a list of cards`);
  if (new Set(cards).size !== cards.length) throw new Error(`${what}: a card twice in ${JSON.stringify(cards)}`);
  for (const code of cards) rankOf(code);
  return cards;
}

/** The penalty of the twos in these cards: 6 a red one, 3 a black one. */
export function twosPenaltyOf(cards) {
  let total = 0;
  for (const code of cards) if (isTwo(code)) total += isRed(code) ? PRICE.redTwo : PRICE.blackTwo;
  return total;
}

/**
 * The penalty of the SETS in these cards, the highest any split of them into sets gives (G3): a four of a kind 10, three
 * pairs in a row 6, four pairs in a row 10 — a pair of twos is in no row (the sheet: "KK-AA-22 không phải là Ba Đôi
 * Thông"), four twos are a four of a kind (G4).
 */
export function setsPenaltyOf(cards) {
  const counts = countsOf(distinct(cards, 'a hand'));
  const best = (from) => {
    let most = 0;
    for (let rank = from; rank <= TWO; rank++) {
      if (counts[rank] === 4) {
        counts[rank] -= 4;
        most = Math.max(most, PRICE.fourOfAKind + best(rank));
        counts[rank] += 4;
      }
      for (const [length, price] of [[3, PRICE.threePairs], [4, PRICE.fourPairs]]) {
        // A row of pairs never reaches the twos.
        if (rank + length - 1 >= TWO) continue;
        let whole = true;
        for (let r = rank; r < rank + length; r++) whole = whole && counts[r] >= 2;
        if (!whole) continue;
        for (let r = rank; r < rank + length; r++) counts[r] -= 2;
        most = Math.max(most, price + best(rank));
        for (let r = rank; r < rank + length; r++) counts[r] += 2;
      }
    }
    return most;
  };
  return best(3);
}

/** What a set of cards costs LEFT IN A HAND beyond being cards: its twos and its sets. Also the price of chopping it. */
export const penaltyOf = (cards) => twosPenaltyOf(cards) + setsPenaltyOf(cards);

/**
 * What a play IS, as far as money goes: 'two' (one two), 'twos' (a pair of twos), 'threePairs', 'fourOfAKind',
 * 'fourPairs' — the three sets — or null for anything else (a card, a pair, three of a kind, a straight).
 */
export function kindOf(cards) {
  distinct(cards, 'a play');
  const counts = countsOf(cards);
  if (cards.length === 1) return isTwo(cards[0]) ? 'two' : null;
  if (cards.length === 2) return counts[TWO] === 2 ? 'twos' : null;
  if (cards.length === 4) return counts.some((n) => n === 4) ? 'fourOfAKind' : null;
  if (cards.length !== 6 && cards.length !== 8) return null;
  const lowest = counts.findIndex((n) => n > 0);
  const pairs = cards.length / 2;
  if (lowest + pairs - 1 >= TWO) return null;
  for (let rank = lowest; rank < lowest + pairs; rank++) if (counts[rank] !== 2) return null;
  return pairs === 3 ? 'threePairs' : 'fourPairs';
}

// The sheet's "Chặt hàng": what each set may be played on, a smaller set of its own kind included.
const CHOPS = {
  threePairs: ['two', 'threePairs'],
  fourOfAKind: ['two', 'twos', 'threePairs', 'fourOfAKind'],
  fourPairs: ['two', 'twos', 'threePairs', 'fourOfAKind', 'fourPairs'],
};

/**
 * The price, in cards, of the chop a play makes on what lies on the table — or null when it is no chop: a two beaten by
 * a higher two, a pair by a pair, a set led onto an empty table cost nothing. The price is what the cards chopped would
 * cost left in a hand (§5.6: one table for "thối" and for "chặt"): a black two 3, a red one 6, a pair of twos both of
 * its cards, three pairs 6, a four of a kind 10 — four twos 28 —, four pairs 10.
 */
export function chopPriceOf(play, onTable) {
  if (onTable === null || onTable.length === 0) return null;
  const by = kindOf(play);
  const chopped = kindOf(onTable);
  if (by === null || chopped === null || !Object.hasOwn(CHOPS, by) || !CHOPS[by].includes(chopped)) return null;
  return penaltyOf(onTable);
}

/**
 * The bill, in cards, of a seat that did not go out in a round that was played: its cards — 26 for a hand of thirteen
 * that played none —, doubled when the winner went out on the three of spades, and on top the twos and the sets it holds.
 */
export function billOf(cards, { threeOfSpadesFinish = false } = {}) {
  distinct(cards, 'the cards left of a seat');
  if (cards.length < 1 || cards.length > HAND) throw new Error(`a seat that did not go out holds 1 to 13 cards, not ${cards.length}`);
  const counted = (cards.length === HAND ? CONG_CARDS : cards.length) * (threeOfSpadesFinish ? 2 : 1);
  return { counted, penalty: penaltyOf(cards), total: counted + penaltyOf(cards) };
}

/** ⌊amount × bp / 10,000⌋, exact for every JavaScript-safe amount (BigInt: the product is not). */
export function rakeOf(collected, rakeBp) {
  if (!Number.isSafeInteger(collected) || collected < 0) throw new Error(`not an amount: ${collected}`);
  if (!Number.isInteger(rakeBp) || rakeBp < 0 || rakeBp > 10_000) throw new Error(`not a rake in basis points: ${rakeBp}`);
  return Number((BigInt(collected) * BigInt(rakeBp)) / 10000n);
}

/**
 * A round's money from what a page saw of it.
 * @param stake   the table's stake (202.b)
 * @param rakeBp  the rake, basis points
 * @param dealt   the uids dealt in, as the 250 named them (lpi) — or the rows of an instant win
 * @param moves   every 251 of the round in the order told: {uid, pass: true} or {uid, pass: false, cards, chop} where chop
 *                is the frame's fP.mX, or null
 * @param result  the 252: {instantWin: false, winner: {uid, lastPlay}, rows: [{uid, cards}]} — the rows of the seats
 *                that did not go out — or {instantWin: true, rows: [{uid, cards, kind}]} with a kind on the winner's row
 * @returns {{instantWin: boolean, winner: string, threeOfSpadesFinish: boolean, collected: number, rake: number,
 *            bills: Map<string, {cards: number, counted: number, penalty: number, amount: number}>,
 *            chops: Array<{chopper: string, chopped: string, cards: number[], price: number, amount: number, told: number|null, endsRound: boolean}>,
 *            nets: Map<string, number>, findings: string[]}}
 *   nets: what each seat must get, signed, the rake taken — their sum is −rake. chops: every chop of the round, the one
 *   that ends it included (no 251 tells that one: it is read off the 252's last play). findings: where the frames do not
 *   agree with each other or with the price table — a chop told with another amount, an amount on a play that chops
 *   nothing, a card seen twice, a seat whose cards do not add up to thirteen. Empty for a round told right.
 */
export function settleRound({ stake, rakeBp = APPROVED_RAKE_BP, dealt, moves, result }) {
  if (!Number.isSafeInteger(stake) || stake < 1) throw new Error(`not a stake: ${stake}`);
  if (!Array.isArray(dealt) || dealt.length < 2 || dealt.length > 4 || new Set(dealt).size !== dealt.length) throw new Error(`not the seats of a round: ${JSON.stringify(dealt)}`);
  const findings = [];
  const nets = new Map(dealt.map((uid) => [uid, 0]));
  const bills = new Map();
  const chops = [];
  const rowUids = result.rows.map((row) => row.uid);

  if (result.instantWin) {
    const winners = result.rows.filter((row) => row.kind !== null && row.kind !== undefined);
    if (winners.length !== 1) throw new Error(`an instant win names one winner, not ${winners.length}`);
    if (moves.length > 0) findings.push(`${moves.length} move(s) told in a round won at the deal`);
    if (rowUids.length !== dealt.length || dealt.some((uid) => !rowUids.includes(uid))) findings.push(`the result's rows ${JSON.stringify(rowUids)} are not the seats dealt in ${JSON.stringify(dealt)}`);
    const seen = new Set();
    for (const row of result.rows) {
      if (row.cards.length !== HAND) findings.push(`seat ${row.uid} shows ${row.cards.length} cards after an instant win, not 13`);
      for (const code of row.cards) {
        if (seen.has(code)) findings.push(`card ${code} is in two hands`);
        seen.add(code);
      }
    }
    const winner = winners[0].uid;
    let collected = 0;
    for (const uid of dealt) {
      if (uid === winner) continue;
      const amount = INSTANT_WIN_CARDS * stake;
      bills.set(uid, { cards: HAND, counted: INSTANT_WIN_CARDS, penalty: 0, amount });
      nets.set(uid, -amount);
      collected += amount;
    }
    const rake = rakeOf(collected, rakeBp);
    nets.set(winner, collected - rake);
    return { instantWin: true, winner, threeOfSpadesFinish: false, collected, rake, bills, chops, nets, findings };
  }

  const winner = result.winner.uid;
  if (!dealt.includes(winner)) throw new Error(`the seat that went out, ${winner}, was not dealt in`);
  const others = dealt.filter((uid) => uid !== winner);
  if (rowUids.length !== others.length || others.some((uid) => !rowUids.includes(uid))) findings.push(`the result's rows ${JSON.stringify(rowUids)} are not the seats that did not go out ${JSON.stringify(others)}`);

  // The table, as a page follows it: the last play and whose it is. A seat that plays on its OWN last play leads a new
  // trick — the turn only comes back to it when every other seat has passed — so nothing lies there for it to chop.
  const played = new Map(dealt.map((uid) => [uid, []]));
  let onTable = null;
  let owner = null;
  const lay = (uid, cards, told, index, endsRound) => {
    const where = endsRound ? 'the play that ends the round' : `move ${index + 1}`;
    if (!played.has(uid)) {
      findings.push(`${where}: seat ${uid} was not dealt in`);
      return;
    }
    const price = owner === uid ? null : chopPriceOf(cards, onTable);
    if (price !== null) {
      const amount = price * stake;
      chops.push({ chopper: uid, chopped: owner, cards: [...onTable], price, amount, told: endsRound ? null : told, endsRound });
      nets.set(uid, nets.get(uid) + amount);
      nets.set(owner, nets.get(owner) - amount);
      if (!endsRound && told !== amount) findings.push(`${where}: seat ${uid} chops ${JSON.stringify(onTable)} of seat ${owner} — ${price} card(s), ${amount} at this stake — and the frame says ${told === null ? 'nothing' : told}`);
    } else if (!endsRound && told !== null) {
      findings.push(`${where}: the frame carries a chop amount (${told}) and the play ${JSON.stringify(cards)} on ${JSON.stringify(onTable)} is no chop`);
    }
    played.get(uid).push(...cards);
    onTable = cards;
    owner = uid;
  };
  moves.forEach((move, index) => {
    if (move.pass) {
      if (!played.has(move.uid)) findings.push(`move ${index + 1}: seat ${move.uid} was not dealt in`);
      return;
    }
    lay(move.uid, distinct(move.cards, `move ${index + 1}`), move.chop ?? null, index, false);
  });
  lay(winner, distinct(result.winner.lastPlay, 'the last play'), null, moves.length, true);

  // Every card once, and thirteen a seat: what was played and what is left.
  const seen = new Map();
  const account = (uid, cards, what) => {
    for (const code of cards) {
      if (seen.has(code)) findings.push(`card ${code} is ${what} of seat ${uid} and ${seen.get(code)}`);
      else seen.set(code, `${what} of seat ${uid}`);
    }
  };
  for (const uid of dealt) account(uid, played.get(uid), 'played');
  if (played.get(winner).length !== HAND) findings.push(`the seat that went out, ${winner}, played ${played.get(winner).length} cards, not 13`);

  const threeOfSpadesFinish = result.winner.lastPlay.length === 1 && result.winner.lastPlay[0] === THREE_OF_SPADES;
  let collected = 0;
  for (const row of result.rows) {
    if (!nets.has(row.uid) || row.uid === winner) continue;
    account(row.uid, row.cards, 'left');
    if (played.get(row.uid).length + row.cards.length !== HAND) findings.push(`seat ${row.uid} played ${played.get(row.uid).length} card(s) and holds ${row.cards.length}: not 13`);
    const bill = billOf(row.cards, { threeOfSpadesFinish });
    const amount = bill.total * stake;
    bills.set(row.uid, { cards: row.cards.length, counted: bill.counted, penalty: bill.penalty, amount });
    nets.set(row.uid, nets.get(row.uid) - amount);
    collected += amount;
  }
  const rake = rakeOf(collected, rakeBp);
  nets.set(winner, nets.get(winner) + collected - rake);
  return { instantWin: false, winner, threeOfSpadesFinish, collected, rake, bills, chops, nets, findings };
}
