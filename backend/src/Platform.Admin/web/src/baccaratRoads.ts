// Kim Tài's cards, coups and roads for the chỉnh cầu page. The cards and the payouts are what Games.Baccarat computes on the
// server (Card.cs, Coup.cs, Paytable.cs); the roads are drawn exactly as the client draws them for its players — its popup's
// logicBeadPlate, logicBigRoad, logicScoreRoad, logicSpecialRoad, formatDataBigRoad and formatDataByMaxCloumn
// (PopupAnalytic3971.ts), over its table sizes (Config3971.ts CONFIG_TALBE) — so the page shows the roads a player reads.
// Pure: no I/O, no clock.

/** The client's rs: 1 Con (Player) · 2 Cái (Banker) · 3 Hoà (Tie). */
export type Side = 1 | 2 | 3

export const PLAYER: Side = 1
export const BANKER: Side = 2
export const TIE: Side = 3

/** The five gates, as the client numbers them (Config3971.ts BET_IDS). */
export const GATE_PLAYER = 1
export const GATE_BANKER = 2
export const GATE_TIE = 3
export const GATE_PLAYER_PAIR = 4
export const GATE_BANKER_PAIR = 5

export const RANK_NAMES = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']

/** A card's suit by its number (Card.cs): hearts 0, diamonds 1, clubs 2, spades 3 — the Kim Tài client's order. */
export const SUITS: ReadonlyArray<{ symbol: string; red: boolean; name: string }> = [
  { symbol: '♥', red: true, name: 'cơ' },
  { symbol: '♦', red: true, name: 'rô' },
  { symbol: '♣', red: false, name: 'tép' },
  { symbol: '♠', red: false, name: 'bích' },
]

/** A card's rank by its number (suit × 13 + rank − 1): ace 1 … king 13. */
export function rankOf(card: number): number {
  return (card % 13) + 1
}

export function suitOf(card: number): number {
  return Math.floor(card / 13)
}

/** What a hand counts: its cards' points (ace 1, two to nine their face, ten and faces 0), tens dropped. */
export function pointsOf(cards: readonly number[]): number {
  return cards.reduce((sum, card) => sum + (rankOf(card) >= 10 ? 0 : rankOf(card)), 0) % 10
}

export interface Hand {
  cards: readonly number[]
  twoCardPoints: number
  points: number
  /** Its first two cards of one rank (owner Q2: "cùng hạng"). */
  pair: boolean
}

export interface Outcome {
  winner: Side
  player: Hand
  banker: Hand
  /** Either hand on 8 or 9 with its first two cards (ThirdCardRule.IsNatural). */
  natural: boolean
}

function handOf(cards: readonly number[]): Hand {
  return {
    cards,
    twoCardPoints: pointsOf(cards.slice(0, 2)),
    points: pointsOf(cards),
    pair: cards.length >= 2 && rankOf(cards[0]) === rankOf(cards[1]),
  }
}

export function outcomeOf(playerCards: readonly number[], bankerCards: readonly number[]): Outcome {
  const player = handOf(playerCards)
  const banker = handOf(bankerCards)
  const winner: Side = player.points > banker.points ? PLAYER : player.points < banker.points ? BANKER : TIE
  return { winner, player, banker, natural: player.twoCardPoints >= 8 || banker.twoCardPoints >= 8 }
}

/** A class of coup — what the set result asks for (BaccaratResultAdmin): who wins and whether each hand opens on a pair. */
export interface CoupClass {
  winner: Side
  playerPair: boolean
  bankerPair: boolean
}

/** The twelve classes, winner by winner: no pair, Con đôi, Cái đôi, both. */
export const CLASSES: readonly CoupClass[] = ([PLAYER, TIE, BANKER] as Side[]).flatMap((winner) => [
  { winner, playerPair: false, bankerPair: false },
  { winner, playerPair: true, bankerPair: false },
  { winner, playerPair: false, bankerPair: true },
  { winner, playerPair: true, bankerPair: true },
])

/**
 * What a stake of 10,000 gets back on each gate when it wins (Games.Baccarat.Paytable over Paytable.Unit). 🔴 A VERSION's,
 * never the family's: the same page serves Kim Tài and Classic, and the two differ on the tie and the pairs, so every
 * number the page shows — the odds under a box, the twelve classes' grid, "nhà cái nếu ra cửa này" — is reckoned by the
 * table of the version it is looking at (BaccaratVariants.PaytableOf).
 */
export interface Paytable {
  player: number
  banker: number
  tie: number
  pair: number
}

/** Kim Tài 420 (Paytable.KimTai): Con 2, Cái 1.95, Hoà 9, mỗi đôi 12. */
export const PAYS_KIM_TAI: Paytable = { player: 20_000, banker: 19_500, tie: 90_000, pair: 120_000 }

/** Baccarat Classic 2420 (Paytable.Classic, the bundle's own rules image): Con 2, Cái 1.95, Hoà 10, mỗi đôi 16. */
export const PAYS_CLASSIC: Paytable = { player: 20_000, banker: 19_500, tie: 100_000, pair: 160_000 }

/** What a stake of 10,000 gets back on a gate in a class; a tie gives Con and Cái their stakes back, whatever the table. */
export function returnUnits(gate: number, cls: CoupClass, pays: Paytable): number {
  switch (gate) {
    case GATE_PLAYER: return cls.winner === PLAYER ? pays.player : cls.winner === TIE ? 10_000 : 0
    case GATE_BANKER: return cls.winner === BANKER ? pays.banker : cls.winner === TIE ? 10_000 : 0
    case GATE_TIE: return cls.winner === TIE ? pays.tie : 0
    case GATE_PLAYER_PAIR: return cls.playerPair ? pays.pair : 0
    case GATE_BANKER_PAIR: return cls.bankerPair ? pays.pair : 0
    default: return 0
  }
}

/** What a gate's stake gets back in a class: whole coins (every stake is a sum of 1,000 chips, so it divides exactly). */
export function returned(gate: number, stake: number, cls: CoupClass, pays: Paytable): number {
  return Math.floor((stake * returnUnits(gate, cls, pays)) / 10_000)
}

/** What the house keeps of the real money on the gates if the round comes out of this class (negative: it pays out more). */
export function houseNet(stakes: ReadonlyMap<number, number>, cls: CoupClass, pays: Paytable): number {
  let net = 0
  for (const [gate, stake] of stakes) {
    net += stake - returned(gate, stake, cls, pays)
  }
  return net
}

export function classOf(outcome: Outcome): CoupClass {
  return { winner: outcome.winner, playerPair: outcome.player.pair, bankerPair: outcome.banker.pair }
}

export function sameClass(a: CoupClass, b: CoupClass): boolean {
  return a.winner === b.winner && a.playerPair === b.playerPair && a.bankerPair === b.bankerPair
}

// ---------------------------------------------------------------------------------------------------------------------
// The roads (PopupAnalytic3971.ts), oldest result first. The client's sizes: CONFIG_TALBE (Config3971.ts:261-290).
// ---------------------------------------------------------------------------------------------------------------------

export const SIZES = {
  bead: { rows: 6, columns: 15 },
  big: { rows: 6, columns: 29 },
  score: { rows: 6, columns: 14 },
  bigEye: { rows: 6, columns: 14 },
  small: { rows: 6, columns: 14 },
  cockroach: { rows: 6, columns: 14 },
} as const

export interface Placed {
  row: number
  column: number
}

export interface BeadCell extends Placed {
  result: Outcome
}

export interface BigCell extends Placed {
  logicalColumn: number
  /** The ties after this result (and, on the first, those before it): a slash over the cell, their count when more than one. */
  ties: Outcome[]
  /** null for the one cell a road of ties alone shows. */
  result: Outcome | null
}

export interface ScoreCell extends Placed {
  logicalColumn: number
  result: Outcome
}

/** A derived road's mark: red when the road repeats itself, blue when it breaks — the client draws red with Cái's art. */
export type Mark = 'red' | 'blue'

export interface MarkCell extends Placed {
  logicalColumn: number
  result: Mark
}

/** logicBeadPlate: the last rows × columns results, column by column, top to bottom. */
export function beadPlate(results: readonly Outcome[], rows = SIZES.bead.rows, columns = SIZES.bead.columns): BeadCell[] {
  const shown = results.slice(-rows * columns)
  return shown.map((result, i) => ({ result, column: Math.floor(i / rows), row: i % rows }))
}

const at = (column: number, row: number): string => `${column}.${row}`

/**
 * logicBigRoad: a column a run of one side, ties marked on the result before them; a run longer than the rows, or one that
 * meets a cell already taken, turns right along its row (the dragon tail).
 */
export function bigRoad(results: readonly Outcome[], rows = SIZES.big.rows): BigCell[] {
  let pending: Outcome[] = []
  const grid = new Map<string, BigCell>()
  const cells: BigCell[] = []
  let logical = 0
  let previous: BigCell | null = null
  let turned = false
  for (const result of results) {
    let column = logical
    let row = 0
    let placed = false
    if (result.winner === TIE) {
      if (cells.length > 0) {
        cells[cells.length - 1].ties.push(result)
      } else {
        pending.push(result)
      }
      placed = true
    } else if (previous !== null && previous.result !== null) {
      if (result.winner === previous.result.winner) {
        if (previous.row === 0) {
          turned = false
          logical = previous.column
        }
        column = previous.row >= rows - 1 || turned ? previous.column + 1 : previous.column
        row = previous.row >= rows - 1 || turned ? previous.row : previous.row + 1
      } else {
        turned = false
        logical += 1
        column = logical
      }
    }
    while (!placed) {
      if (grid.has(at(column, row))) {
        turned = true
        column += 1
        row = previous !== null ? previous.row : 0
      } else {
        const cell: BigCell = { row, column, logicalColumn: logical, ties: [...pending], result }
        grid.set(at(column, row), cell)
        cells.push(cell)
        pending = []
        placed = true
      }
    }
    previous = cells.length > 0 ? cells[cells.length - 1] : null
  }
  if (cells.length === 0 && pending.length > 0) {
    cells.push({ ties: pending, column: 0, row: 0, logicalColumn: 0, result: null })
  }
  return cells
}

/**
 * logicScoreRoad: the big road's columns with the ties in them — a tie, or a result of the last side that won, goes down the
 * column; each cell shows the winner's score over the other's.
 */
export function scoreRoad(results: readonly Outcome[], rows = SIZES.score.rows): ScoreCell[] {
  const grid = new Map<string, ScoreCell>()
  const cells: ScoreCell[] = []
  let logical = 0
  let previous: ScoreCell | null = null
  let turned = false
  for (const result of results) {
    let column = logical
    let row = 0
    let placed = false
    if (previous !== null) {
      const lastWon = [...cells].reverse().find((cell) => cell.result.winner !== TIE)
      if (result.winner === previous.result.winner || result.winner === TIE || (lastWon !== undefined && result.winner === lastWon.result.winner)) {
        if (previous.row === 0) {
          turned = false
          logical = previous.column
        }
        column = previous.row >= rows - 1 || turned ? previous.column + 1 : previous.column
        row = previous.row >= rows - 1 || turned ? previous.row : previous.row + 1
      } else {
        turned = false
        logical += 1
        column = logical
      }
    }
    while (!placed) {
      if (grid.has(at(column, row))) {
        turned = true
        column += 1
        row = previous !== null ? previous.row : 0
      } else {
        const cell: ScoreCell = { row, column, logicalColumn: logical, result }
        grid.set(at(column, row), cell)
        cells.push(cell)
        placed = true
      }
    }
    previous = cells[cells.length - 1]
  }
  return cells
}

/** formatDataBigRoad: the big road by its runs — logical column 0, 1, … — each its cells in order. */
export function runsOf(cells: readonly BigCell[]): BigCell[][] {
  const runs: BigCell[][] = []
  for (let a = 0; ; a += 1) {
    const run = cells.filter((cell) => cell.logicalColumn === a)
    if (run.length === 0) {
      return runs
    }
    runs.push(run)
  }
}

/**
 * logicSpecialRoad: the big eye road (k 0), the small road (k 1) and the cockroach road (k 2) — each mark of the big road from
 * its (k + 1)-th column on, red when the road repeats itself (a new run as long as the one k + 1 columns back; a cell with a
 * neighbour k + 1 columns back, or none and none above it), blue when it breaks; a new colour starts a column.
 */
export function specialRoad(runs: readonly BigCell[][], k: 0 | 1 | 2, rows = SIZES.bigEye.rows): MarkCell[] {
  const grid = new Map<string, MarkCell>()
  const cells: MarkCell[] = []
  let logical = 0
  let previous: Mark | null = null
  for (let s = 1 + k; s < runs.length; s += 1) {
    for (let l = 0; l < runs[s].length; l += 1) {
      if (s === 1 + k && l === 0) {
        continue
      }
      let mark: Mark
      if (l === 0) {
        mark = runs[s - 1].length === runs[s - 2 - k].length ? 'red' : 'blue'
      } else {
        const back = runs[s - 1 - k]
        mark = back[l - 1] === undefined ? 'red'
          : back[l] === undefined ? 'blue'
          : back[l].result?.winner === back[l - 1].result?.winner ? 'red' : 'blue'
      }
      if (previous !== null && previous !== mark) {
        logical += 1
      }
      let column = logical
      let row = 0
      for (let placed = false; !placed;) {
        const here = grid.get(at(column, row))
        if (here !== undefined) {
          const below = grid.get(at(column, row + 1))
          const leftBelow = grid.get(at(column - 1, row + 1))
          const left = grid.get(at(column - 1, row))
          if (row + 1 >= rows) {
            column += 1
          } else if (below !== undefined) {
            if (below.result === mark && below.logicalColumn === logical) {
              row += 1
            } else {
              column += 1
            }
          } else if ((leftBelow !== undefined && leftBelow.result === mark) || (left !== undefined && left.result === mark)) {
            column += 1
          } else {
            row += 1
          }
        } else {
          const cell: MarkCell = { row, column, logicalColumn: logical, result: mark }
          grid.set(at(column, row), cell)
          cells.push(cell)
          placed = true
        }
      }
      previous = mark
    }
  }
  return cells
}

/** formatDataByMaxCloumn: the last `columns` columns of a road, moved to start at column 0. */
export function lastColumns<T extends Placed>(cells: readonly T[], columns: number): T[] {
  const most = cells.reduce((max, cell) => Math.max(max, cell.column), 0)
  if (most <= columns - 1) {
    return [...cells]
  }
  const shift = most - (columns - 1)
  return cells.filter((cell) => cell.column >= shift).map((cell) => ({ ...cell, column: cell.column - shift }))
}

export interface Roads {
  bead: BeadCell[]
  big: BigCell[]
  score: ScoreCell[]
  bigEye: MarkCell[]
  small: MarkCell[]
  cockroach: MarkCell[]
}

/** Every road of the popup, each cut to its table's columns as the client shows it. */
export function roadsOf(results: readonly Outcome[]): Roads {
  const big = bigRoad(results)
  const runs = runsOf(big)
  return {
    bead: beadPlate(results),
    big: lastColumns(big, SIZES.big.columns),
    score: lastColumns(scoreRoad(results), SIZES.score.columns),
    bigEye: lastColumns(specialRoad(runs, 0, SIZES.bigEye.rows), SIZES.bigEye.columns),
    small: lastColumns(specialRoad(runs, 1, SIZES.small.rows), SIZES.small.columns),
    cockroach: lastColumns(specialRoad(runs, 2, SIZES.cockroach.rows), SIZES.cockroach.columns),
  }
}

/**
 * "Hỏi Con / Hỏi Cái": the mark each derived road would add if the next result went to `side` — none where that road would
 * add nothing (too few columns yet).
 */
export function askNext(results: readonly Outcome[], side: typeof PLAYER | typeof BANKER): { bigEye: Mark | null; small: Mark | null; cockroach: Mark | null } {
  // A result of that side: only its winner moves the roads.
  const next: Outcome = { winner: side, player: handOf([]), banker: handOf([]), natural: false }
  const runsBefore = runsOf(bigRoad(results))
  const runsAfter = runsOf(bigRoad([...results, next]))
  const added = (k: 0 | 1 | 2): Mark | null => {
    const before = specialRoad(runsBefore, k)
    const after = specialRoad(runsAfter, k)
    return after.length > before.length ? after[after.length - 1].result : null
  }
  return { bigEye: added(0), small: added(1), cockroach: added(2) }
}

export interface Statistics {
  rounds: number
  player: number
  banker: number
  tie: number
  playerPair: number
  bankerPair: number
  natural: number
  /** The current run of one side, ties skipped: its side and length (null before any). */
  streak: { side: Side; length: number } | null
  /** The longest run of one side in the window, ties skipped. */
  longest: { side: Side; length: number } | null
}

export function statisticsOf(results: readonly Outcome[]): Statistics {
  let streak: Statistics['streak'] = null
  let longest: Statistics['longest'] = null
  for (const result of results) {
    if (result.winner === TIE) {
      continue
    }
    streak = streak !== null && streak.side === result.winner ? { side: streak.side, length: streak.length + 1 } : { side: result.winner, length: 1 }
    if (longest === null || streak.length > longest.length) {
      longest = streak
    }
  }
  return {
    rounds: results.length,
    player: results.filter((r) => r.winner === PLAYER).length,
    banker: results.filter((r) => r.winner === BANKER).length,
    tie: results.filter((r) => r.winner === TIE).length,
    playerPair: results.filter((r) => r.player.pair).length,
    bankerPair: results.filter((r) => r.banker.pair).length,
    natural: results.filter((r) => r.natural).length,
    streak,
    longest,
  }
}
