// Cards for the Mậu Binh probes (MauBinh_CardLib.ts:46-52): code = (face − 1) × 4 + suit, face 1 = A … 13 = K; spades 0,
// clubs 1, diamonds 2, hearts 3.
export { STAKES } from '../stub/maubinh-world.mjs';

export const card = (face, suit) => (face - 1) * 4 + suit;

const FACES = { A: 1, K: 13, Q: 12, J: 11, T: 10 };
const SUITS = { s: 0, c: 1, d: 2, h: 3 };

/** "As Ks Qs Js 9s | Ac Ad Kc Kd 2c | Qh Qd 4s" — back | middle | front — as 13 codes in wire order. */
export function hand(text) {
  const codes = text.split('|').flatMap((row) => row.trim().split(/\s+/)).map((c) => card(FACES[c[0]] ?? Number(c.slice(0, -1)), SUITS[c.at(-1)]));
  if (codes.length !== 13 || new Set(codes).size !== 13 || codes.some((c) => !(c >= 0 && c < 52))) throw new Error(`a bad hand: ${text}`);
  return codes;
}
