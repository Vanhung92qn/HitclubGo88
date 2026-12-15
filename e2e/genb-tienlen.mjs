// Tiến Lên at a gen B card table, for the e2e seats that play it without a browser (genb-tienlen-wire.mjs, genb-cards-places.mjs; the
// second seat of genb-flow.mjs's cards phase): the two games by the client's gid, the cards as the wire codes them, and the one way these
// seats play — singles only, the lowest card that does — which is a player's legal play, not a good one.
//
// The card code (HOP-DONG-BAN-CHOI.md §9; backend/src/Games.TienLen/Card.cs): code = (face − 1)·4 + suit, face 1 the ace, 2 the two,
// 3..13 three to king; suit ♠0 ♣1 ♦2 ♥3. Strength is the rank 3 < … < K < A (14) < 2 (15), then the suit.

/** The games by the client's gid: the game in the books (V583, V584) and what a seat is held at the deal, in stakes. */
export const TIEN_LEN = {
  1: { book: 2001, name: 'Đếm Lá', holdStakes: 112 },
  11: { book: 3001, name: 'Miền Nam', holdStakes: 16 },
};

/** Commands of Tiến Lên on the wire (TienLenWire.cs; T735/TLDLRequestHandler.ts:28-40). */
export const DEAL = 250;
export const MOVE = 251;
export const FINISH = 252;
export const PLAY = 253;
export const PASS = 254;
/** 251's tP.pS: the seat is to act (TLDL:29-34, DANG_CO_LUOT). */
export const TO_ACT = 3;

export const rankOf = (code) => {
  const face = Math.floor(code / 4) + 1;
  return face === 1 ? 14 : face === 2 ? 15 : face;
};
export const suitOf = (code) => code % 4;
/** The strength of a single card: rank, then suit. */
export const orderOf = (code) => ((rankOf(code) - 3) * 4) + suitOf(code);
export const isTwo = (code) => rankOf(code) === 15;

/** Four of a kind in a hand, if it holds one: the bomb that chops a single two in both games. */
export function fourOfAKind(hand) {
  const byRank = new Map();
  for (const card of hand) byRank.set(rankOf(card), [...(byRank.get(rankOf(card)) ?? []), card]);
  return [...byRank.entries()].filter(([rank, cards]) => rank !== 15 && cards.length === 4).map(([, cards]) => cards)[0] ?? null;
}

/**
 * The move of a seat to act: on a free trick its lowest single; on a single, the lowest single above it — or, when the single is a two
 * and the seat holds four of a kind, the four (a chop); on anything else, a pass. `free` is the caller's: what the client would read.
 * The body of the room frame — {cmd:253, cs} or {cmd:254} — and the cards it plays.
 */
export function chooseMove(hand, onTable, free) {
  const byOrder = [...hand].sort((a, b) => orderOf(a) - orderOf(b));
  if (free || !onTable || onTable.length === 0) return { cmd: PLAY, cs: [byOrder[0]] };
  if (onTable.length === 1) {
    const four = isTwo(onTable[0]) ? fourOfAKind(hand) : null;
    if (four) return { cmd: PLAY, cs: four };
    const above = byOrder.find((card) => orderOf(card) > orderOf(onTable[0]));
    if (above !== undefined) return { cmd: PLAY, cs: [above] };
  }
  return { cmd: PASS };
}

/** Every object of a frame, at any depth, that holds cards in a cs. */
export function holders(node, out = []) {
  if (Array.isArray(node)) node.forEach((n) => holders(n, out));
  else if (node && typeof node === 'object') {
    if (Array.isArray(node.cs)) out.push(node);
    Object.values(node).forEach((n) => holders(n, out));
  }
  return out;
}

/** A cs as a set, for comparison. */
export const sameCards = (a, b) => JSON.stringify([...(a ?? [])].sort((x, y) => x - y)) === JSON.stringify([...(b ?? [])].sort((x, y) => x - y));
