// Cards and rounds the Sâm probes deal. A code is (face - 1) * 4 + suit, face 1 = A (MauBinh_CardLib.ts:46-52).
import { card } from '../stub/tienlen-world.mjs';
import { samFrames } from '../stub/sam-world.mjs';
import { sleep } from './lib.mjs';

// The real seat's ten cards, weakest first; no win at the deal (no four twos, no five pairs, no three triples, both
// colours, no run of ten).
export const MY_HAND = [card(3, 0), card(4, 1), card(5, 2), card(6, 3), card(8, 0), card(9, 1), card(11, 2), card(12, 3), card(13, 0), card(1, 1)];
// What a stub seat holds when a result shows its cards: none of MY_HAND's.
export const OTHER_HAND = [card(3, 3), card(4, 3), card(5, 1), card(6, 1), card(7, 2), card(8, 3), card(10, 0), card(11, 1), card(12, 0), card(2, 2)];
export const TWO_OF_SPADES = card(2, 0);

/** A result row of the 701 (SFS:985-1114): what the client reads of a seat. */
export const row = (uid, { m = 1_000_000, mX = 0, cs = [], lt = 0, wcr } = {}) => ({ uid, m, mX, cs, lt, ...(wcr === undefined ? {} : { wcr }) });

/**
 * The round over: the stub's books cleared, a 701 sent, and the page back to WAITING once the client's result time is
 * over (tfeg, and 2 s more after a win at the deal: SFS:1099). Returns when the page waits again.
 */
export async function endWith(s, page, frame, { instant = false } = {}) {
  const seq = await s.samSeq(page);
  s.world.endRound();
  s.world.toTable(frame);
  // The result's end is the client's own: prepareNewGame once tfeg (+ 2 s after a win at the deal) is over (SFS:1096-1106).
  // A win at the deal sets WAITING at once (SFS:823), so the state alone does not say the result is over.
  const shown = await s.samCall(page, 'SamFullScreenGameView.finishThisGame', seq, () => true, instant ? 20_000 : 15_000);
  const back = shown === null ? null : await s.samCall(page, 'SamFullScreenGameView.prepareNewGame', shown.seq, () => true, 15_000);
  if (back === null || !(await s.waitSam(page, (t) => t.state === 'WAITING' && !t.buttons.play))) throw new Error('the page did not come back to waiting after the result');
  await sleep(300);
}

/** The quickest end of a round for the next case: the stub seat `winner` went out on a card nobody holds. */
export function plainEnd(s, winner, me, { meHand = MY_HAND } = {}) {
  return samFrames.finished({ ...row(winner, { mX: 10_000, m: 1_010_000 }), dCs: [card(7, 0)] }, [row(me, { mX: -10_000, cs: meHand, m: 990_000 })]);
}
