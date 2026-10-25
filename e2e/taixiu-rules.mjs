// The rules of a Tài Xỉu round, written a second time for the end-to-end harness (taixiu-flow.mjs): what a round MUST pay,
// computed from its bets, its dice and its rake alone — never read back from the server. The harness compares the result
// with what the database stored AND with what the client showed, so a server that pays the wrong side, takes the wrong
// rake or refunds the wrong bet is caught even though its own numbers add up (review P5.6, C-3).
// The rules are the owner's (docs/THIET-KE-P5.md §4.1 and §11, E2 and E5; confirmed 2026-10-09: a matched win of 100,000
// pays 198,000). Each is cited at the server line that implements it, so that a change there is a change here too:
//   backend/src/Games.TaiXiu/Dice.cs:27             the winner
//   backend/src/Games.TaiXiu/RoundRules.cs:116-134  balancing
//   backend/src/Games.TaiXiu/RoundRules.cs:142-151  payout
//   backend/src/Games.TaiXiu/RoundRules.cs:167-168  the rake
// Pure: no I/O, no clock. Tested by taixiu-rules.test.mjs (node --test).

/** The rake the owner approved, in basis points of a winner's matched stake (E2; TaiXiuOptions.DefaultRakeBasisPoints). */
export const APPROVED_RAKE_BP = 200;

/** The sides as the wire and the database name them (Side.cs: the client's eid). */
export const TAI = 1;
export const XIU = 2;

/** Dice.cs:27 — Tài when the three dice total more than 10, Xỉu otherwise; no rule for triples. */
export function winnerOf(dice) {
  if (!Array.isArray(dice) || dice.length !== 3 || dice.some((d) => !Number.isInteger(d) || d < 1 || d > 6)) {
    throw new Error(`not three dice: ${JSON.stringify(dice)}`);
  }
  return dice[0] + dice[1] + dice[2] > 10 ? TAI : XIU;
}

/** RoundRules.cs:167-168 — ⌊matched × bp / 10,000⌋, exact for every JavaScript-safe amount (BigInt: the product is not). */
export function rakeOf(matched, rakeBp) {
  return Number((BigInt(matched) * BigInt(rakeBp)) / 10000n);
}

/**
 * A round's outcome from its bets.
 * @param bets   [{id, player, side, amount}] — id orders them by placement (game.bet.id), player is any stable key.
 * @param dice   [d1, d2, d3]
 * @param rakeBp the round's rake, basis points
 * @returns {{winner: number, tai: number, xiu: number, matched: number, refundOf: Map<number, number>,
 *            players: Map<*, {side: number, stake: number, refund: number, matched: number, rake: number, payout: number}>,
 *            totalStake: number, totalReturned: number, totalRake: number}}
 */
export function resolveRound(bets, dice, rakeBp) {
  if (!Number.isInteger(rakeBp) || rakeBp < 0 || rakeBp > 10_000) throw new Error(`not a rake in basis points: ${rakeBp}`);
  const ordered = [...bets].sort((x, y) => x.id - y.id);
  const players = new Map();
  let tai = 0;
  let xiu = 0;
  for (const bet of ordered) {
    if (bet.side !== TAI && bet.side !== XIU) throw new Error(`bet ${bet.id} is on no side: ${bet.side}`);
    if (!Number.isSafeInteger(bet.amount) || bet.amount < 1) throw new Error(`bet ${bet.id} has no amount: ${bet.amount}`);
    const player = players.get(bet.player);
    // One side a player a round (the key of game.round_player): a second side is a defect upstream, never settled here.
    if (player && player.side !== bet.side) throw new Error(`player ${bet.player} bet on both sides`);
    if (player) player.stake += bet.amount;
    else players.set(bet.player, { side: bet.side, stake: bet.amount, refund: 0, matched: 0, rake: 0, payout: 0 });
    if (bet.side === TAI) tai += bet.amount;
    else xiu += bet.amount;
  }

  // Balancing (RoundRules.cs:116-134): each side keeps what the lighter one staked; the heavier side's excess goes back
  // from its LAST bet backwards, the last bet reached in part. A side nobody bet on refunds the other whole.
  const matched = Math.min(tai, xiu);
  const heavier = tai > xiu ? TAI : XIU;
  let excess = Math.abs(tai - xiu);
  const refundOf = new Map(ordered.map((bet) => [bet.id, 0]));
  for (let i = ordered.length - 1; i >= 0 && excess > 0; i--) {
    const bet = ordered[i];
    if (bet.side !== heavier) continue;
    const refund = Math.min(bet.amount, excess);
    excess -= refund;
    refundOf.set(bet.id, refund);
    players.get(bet.player).refund += refund;
  }

  // Payout (RoundRules.cs:142-151): a winner's matched stake m pays 2m − rake; a loser is paid nothing and pays no rake.
  const winner = winnerOf(dice);
  let totalStake = 0;
  let totalReturned = 0;
  let totalRake = 0;
  for (const player of players.values()) {
    player.matched = player.stake - player.refund;
    if (player.side === winner) {
      player.rake = rakeOf(player.matched, rakeBp);
      player.payout = 2 * player.matched - player.rake;
    }
    totalStake += player.stake;
    totalReturned += player.refund + player.payout;
    totalRake += player.rake;
  }
  return { winner, tai, xiu, matched, refundOf, players, totalStake, totalReturned, totalRake };
}

/**
 * What the client prints for an amount in the session detail's rows (StringUtils.formatMoneyNumber,
 * Client/assets/base/_restored_scripts/r003/StringUtils.ts:55-60): 60,000 reads "60K", 1,500,000 "1.5M".
 */
export function formatMoneyNumber(amount) {
  let value = amount;
  let unit = '';
  if (value >= 1e9) {
    value /= 1e9;
    unit = 'B';
  } else if (value >= 1e6) {
    value /= 1e6;
    unit = 'M';
  } else if (value >= 1e3) {
    value /= 1e3;
    unit = 'K';
  }
  return `${Math.round(100 * value) / 100}${unit}`;
}
