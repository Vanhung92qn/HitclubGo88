// What a Bầu Cua round must pay, worked out here from its three animals alone — never read from what the server says it
// paid. Both versions play the same rule (Games.BauCua Paytable; docs/THIET-KE-BAU-CUA.md §4.1, §12): a gate (eid 0..5 —
// Nai, Bầu, Gà, Cá, Cua, Tôm) gets back its stake times one more than the dice showing its animal when at least one does —
// 2×, 3×, 4× the stake, the stake included — and nothing when none does.
// Tested by baucua-rules.test.mjs (node --test).

export const GATES = [0, 1, 2, 3, 4, 5];
export const GATE_NAME = ['Nai', 'Bầu', 'Gà', 'Cá', 'Cua', 'Tôm'];

const isGate = (value) => Number.isInteger(value) && value >= 0 && value <= 5;

function checkDice(dice) {
  if (!Array.isArray(dice) || dice.length !== 3 || !dice.every(isGate)) {
    throw new Error(`three animals, each a gate 0 to 5, not ${JSON.stringify(dice)}`);
  }
}

/** How many times its stake a bet on <gate> gets back on these dice: 0 when no die shows its animal, else 2, 3 or 4. */
export function returnMultiple(gate, dice) {
  checkDice(dice);
  if (!isGate(gate)) throw new Error(`a gate is 0 to 5, not ${gate}`);
  const shown = dice.filter((die) => die === gate).length;
  return shown === 0 ? 0 : shown + 1;
}

/** What stakes by gate ({gate: amount}) get back on these dice, their stakes included. */
export function returnedOf(stakes, dice) {
  let returned = 0;
  for (const [gate, amount] of Object.entries(stakes)) returned += amount * returnMultiple(Number(gate), dice);
  return returned;
}

/** The gates these dice win, each once, ascending. */
export function winningGates(dice) {
  checkDice(dice);
  return [...new Set(dice)].sort((x, y) => x - y);
}

/** The three animals of a result as both clients are told them: {d1, d2, d3} (the classic adds d4, the third again). */
export function diceOf(rt) {
  const dice = [rt?.d1, rt?.d2, rt?.d3];
  checkDice(dice);
  return dice;
}

/** A plan's stakes by gate: [{gate, chip, taps}] → {gate: chip × taps, summed}. */
export function stakesOf(plan) {
  const stakes = {};
  for (const { gate, chip, taps } of plan) stakes[gate] = (stakes[gate] ?? 0) + chip * taps;
  return stakes;
}
