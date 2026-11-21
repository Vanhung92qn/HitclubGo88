// How the Slot section lays a grid (docs/THIET-KE-ADMIN-SLOT.md §4.1, §8.1): pure functions with no import, so that the grid check of the
// frames without an admin runner (e2e/slot-admin-grid-rows.mjs) runs the page's own code under Node.
//   * Spin games (game.slot_spin): `symbols` row by row, row 0 at the BOTTOM of the screen (the client lays a reel's first symbol lowest:
//     KimCuong_SlotMachineCmp.ts:74, DragonBall_SlotMachineCmp.ts:58); Mini Poker is five cards in a row.
//   * cc30 games (a session's steps): a flat grid by reel (cell = reel × rows + row), row 0 on TOP (Games.Slots/Cc30/Ways.cs:32-33,
//     Tumble.cs:4-6; the client's mx, cc-common SlotUtils.ts:110-117), each cell the version's numeric code, turned into the client's code
//     exactly as the version's Name / Code function does.

// A cc30 cell: the version's numeric code, or {Symbol, Mark} (Bí Ngô) / {Symbol, Value} (Santa).
export type Cc30Cell = number | { Symbol: number; Mark?: number; Value?: number }

// The reels of each cc30 version (§4.1).
export const CC30_REELS: Readonly<Record<number, number>> = { 421: 5, 418: 5, 429: 5, 433: 5, 432: 6, 330: 5, 412: 5, 411: 5, 431: 5, 333: 5 }

const digit = (n: number): string => String(n)

// Each version's code → the client's code (its Name / Code / NameOf, Games.Slots.<Version>.<Version>Symbols).
const WIRE: Record<number, (n: number) => string> = {
  // NaTraSymbols.NameOf: Scatter 100 A, Wild 101 K, Spirit 102 A1, the rest their number (gold 33…66 too).
  421: (n) => (n === 100 ? 'A' : n === 101 ? 'K' : n === 102 ? 'A1' : digit(n)),
  // OngDoSymbols.NameOf: Queen 11 B, Jack 12 C, Scatter 100 A, Wild 101 K.
  418: (n) => (n === 100 ? 'A' : n === 101 ? 'K' : n === 11 ? 'B' : n === 12 ? 'C' : digit(n)),
  // BiNgoSymbols.Codes.
  429: (n) => ['', '', '2', '3', '4', '5', '6', '7', '8', '9', 'J', 'Q', 'K', 'A'][n] ?? digit(n),
  // FrankensteinSymbols.Code: Jack 10 J, Wild 11 K, Mini pin 12 A1, Mega pin 13 A.
  433: (n) => (n === 10 ? 'J' : n === 11 ? 'K' : n === 12 ? 'A1' : n === 13 ? 'A' : digit(n)),
  // MomotaroSymbols.Code.
  432: (n) => (n <= 9 ? digit(n) : ['K', 'R1', 'R2', 'R3', 'R4', 'K1', 'K2', 'K3', 'K4', 'JP'][n - 10] ?? digit(n)),
  // LanSinhSymbols.Name: Jack 10 Q, Ten 11 B, Nine 12 C, Scatter 100 A, Wild 101 K, PurpleWild 102 K1, GoldWild 103 KS.
  330: (n) => ({ 10: 'Q', 11: 'B', 12: 'C', 100: 'A', 101: 'K', 102: 'K1', 103: 'KS' } as Record<number, string>)[n] ?? digit(n),
  // TayDuSymbols.Name: Jack 11 J, Queen 12 Q, Wild 100 K, Bonus 101 R.
  412: (n) => ({ 11: 'J', 12: 'Q', 100: 'K', 101: 'R' } as Record<number, string>)[n] ?? digit(n),
  // TuThanThuSymbols.Name: Turtle 10 T, Dragon 11 X, Tiger 12 Y, Phoenix 13 Z, Wild 20 K.
  411: (n) => ({ 10: 'T', 11: 'X', 12: 'Y', 13: 'Z', 20: 'K' } as Record<number, string>)[n] ?? digit(n),
  // SantaSymbols.Name: Jack 11 B, Ten 12 C, Wild 20 K, Scatter 30 A, Santa 31 R1, Elf 32 R2, Coin 33 R3, Reindeer 34 / Multiplier 35 R4, Jackpot 36 JP.
  431: (n) => ({ 11: 'B', 12: 'C', 20: 'K', 30: 'A', 31: 'R1', 32: 'R2', 33: 'R3', 34: 'R4', 35: 'R4', 36: 'JP' } as Record<number, string>)[n] ?? digit(n),
  // LocMaNhuYSymbols.Code: Queen 10 J, Bronze Horse 11 K1, Jade Horse 12 K2, Wild 13 K.
  333: (n) => ({ 10: 'J', 11: 'K1', 12: 'K2', 13: 'K' } as Record<number, string>)[n] ?? digit(n),
}

export function wireOf(gameId: number, code: number): string {
  return (WIRE[gameId] ?? digit)(code)
}

// A cell's code as the client's frame writes it (mx): the version's wire code, a Bí Ngô mark after a dash ("K-2", "A-1").
export function wireCodeOf(gameId: number, cell: Cc30Cell): string {
  const code = typeof cell === 'number' ? cell : cell.Symbol
  const mark = typeof cell === 'number' ? 0 : cell.Mark ?? 0
  return gameId === 429 && mark > 0 ? `${wireOf(gameId, code)}-${mark}` : wireOf(gameId, code)
}

// A cc30 grid's cells in screen order, row by row from the top: indices of a grid laid by reel.
export function cc30ScreenOrder(cells: number, reels: number): number[] {
  const rows = Math.max(1, Math.round(cells / reels))
  const order: number[] = []
  for (let row = 0; row < rows; row++) {
    for (let reel = 0; reel < reels; reel++) {
      order.push(reel * rows + row)
    }
  }
  return order
}

// A spin game's cells in screen order, row by row from the top: rows 2, 1, 0 of a grid laid row by row.
export function spinScreenOrder(reels: number): number[] {
  const cells: number[] = []
  for (const row of [2, 1, 0]) {
    for (let reel = 0; reel < reels; reel++) {
      cells.push(row * reels + reel)
    }
  }
  return cells
}

// The grid a cc30 step showed, read from its shown (the version's own JSON: §4.1), or null when the step has none (a pick, an option).
export interface StepGrid {
  cells: Cc30Cell[]
  reels: number
  free: boolean
  // Lộc Mã Như Ý's two bonus cells, over reel 1 and over reel 5.
  bonus?: [number, number]
}

type Json = Record<string, unknown>

const arr = (v: unknown): Cc30Cell[] | null => (Array.isArray(v) ? (v as Cc30Cell[]) : null)
const obj = (v: unknown): Json | null => (v && typeof v === 'object' && !Array.isArray(v) ? (v as Json) : null)

// Tây Du's paid spin stops 30 cells (5 × 6) and shows the bottom rows: three, one more from reel 2 on for each run of Kim Đan (Wild 100)
// in the rows shown so far (TayDuSpin.RowsOf).
export function tayDuRows(stopped: readonly number[]): number {
  let rows = 3
  for (const reel of [1, 2, 3]) {
    const top = 6 - rows
    let found = false
    for (let row = top; row < 6; row++) {
      if (stopped[reel * 6 + row] === 100) found = true
    }
    if (!found) break
    rows++
  }
  return rows
}

export function stepGrid(gameId: number, shown: unknown): StepGrid | null {
  const s = obj(shown)
  if (!s) return null
  const reels = CC30_REELS[gameId] ?? 5
  switch (gameId) {
    case 421: {
      const spin = obj(s.Spin)
      const free = obj(s.Free)
      const cells = arr(spin?.Matrix) ?? arr(free?.Matrix)
      return cells ? { cells, reels, free: !!free } : null
    }
    case 418:
    case 330: {
      const spin = obj(s.Spin)
      const cells = arr(spin?.Matrix)
      return cells ? { cells, reels, free: spin?.Free === true } : null
    }
    case 429: {
      const cells = arr(obj(s.Spin)?.Matrix)
      return cells ? { cells, reels, free: s.Command === 3 } : null
    }
    case 433: {
      const cells = arr(s.Matrix)
      return cells ? { cells, reels, free: s.Command === 3 } : null
    }
    case 432: {
      const cells = arr(obj(s.Deeds)?.Grid)
      return cells ? { cells, reels, free: s.Command === 3 } : null
    }
    case 412: {
      const spin = obj(s.Spin)
      const stopped = spin ? (arr(spin.Stopped) as number[] | null) : null
      if (stopped && stopped.length === 30) {
        const rows = tayDuRows(stopped)
        const cells: Cc30Cell[] = []
        for (let reel = 0; reel < 5; reel++) {
          for (let row = 6 - rows; row < 6; row++) cells.push(stopped[reel * 6 + row])
        }
        return { cells, reels, free: false }
      }
      const freeCells = arr(obj(s.FreeSpin)?.Matrix)
      return freeCells ? { cells: freeCells, reels, free: true } : null
    }
    case 411:
    case 431: {
      const cells = arr(s.Grid)
      return cells ? { cells, reels, free: s.Command === 3 } : null
    }
    case 333: {
      const play = obj(s.Play)
      const cells = arr(play?.Matrix)
      return cells ? { cells, reels, free: s.Command === 3, bonus: [Number(play?.Left ?? 0), Number(play?.Right ?? 0)] } : null
    }
    default:
      return null
  }
}

// A step's grid as the page draws it, row by row from the top: each cell's client code (the data-code the page writes).
export function stepGridCodes(gameId: number, grid: StepGrid): string[] {
  return cc30ScreenOrder(grid.cells.length, grid.reels).map((i) => wireCodeOf(gameId, grid.cells[i]))
}
