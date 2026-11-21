import { useEffect, useRef, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import type { Result } from './api'
import './slot.css'
import { GAMES as SPIN_GAMES, Symbols as SpinSymbols } from './MiniSlot'
import type { GameKey } from './MiniSlot'
import { VERSIONS } from './Cc30SlotPanel'
import type { Version } from './Cc30SlotPanel'
import { ONG_DO_ATLAS, TAY_DU_ATLAS, TU_THAN_THU_ATLAS } from './slotAtlas'
import type { Atlas } from './slotAtlas'

// The Slot section's shared parts (docs/THIET-KE-ADMIN-SLOT.md): the seventeen games as the pages know them — the server never names one
// (§3) — and how a grid of each is drawn with the client's own images (§8). Spin games (game.slot_spin) draw with the Mini Slot page's
// grids, row by row, row 0 at the bottom; cc30 games (a session's steps) lay a grid by reel, row 0 on top (§4.1, §8.1), their cells the
// version's numeric codes, turned here into the client's codes exactly as the version's Name/Code function does.

export type Frame = 'mini' | 'big' | 'mitek' | 'respin' | 'ways' | 'cascade' | 'slotlib'

export const FRAMES: ReadonlyArray<{ frame: Frame; name: string }> = [
  { frame: 'mini', name: 'Mini Slot' },
  { frame: 'big', name: 'Slot lớn' },
  { frame: 'mitek', name: 'cc30 mitek' },
  { frame: 'respin', name: 'cc30 respin' },
  { frame: 'ways', name: 'cc30 ways' },
  { frame: 'cascade', name: 'cc30 cascade' },
  { frame: 'slotlib', name: 'cc30 slotlib' },
]

export interface SlotGame {
  id: number
  name: string
  frame: Frame
  family: 'spin' | 'cc30'
  // The design return, jackpot included, in percent (§4.1), and where it is written.
  rtp: number
  rtpSource: string
  // A picture of its own for its badge.
  badge: string
  // The Mini Slot page's key (spin games).
  spinKey?: GameKey
  reels: number
  // The cc30 panel's knowledge of a version: its bet levels as its client shows them, its pools, its orders.
  version?: Version
}

const spin = (id: number, frame: Frame, rtp: number, rtpSource: string, badge: string): SlotGame => {
  const game = SPIN_GAMES.find((g) => g.id === id)!
  return { id, name: game.name, frame, family: 'spin', rtp, rtpSource, badge, spinKey: game.key, reels: game.reels }
}

const cc30 = (id: number, frame: Frame, reels: number, rtp: number, rtpSource: string, badge: string): SlotGame => ({
  id, name: VERSIONS[id]?.name ?? String(id), frame, family: 'cc30', rtp, rtpSource, badge, reels, version: VERSIONS[id],
})

export const SLOT_GAMES: readonly SlotGame[] = [
  spin(199, 'mini', 98.0, 'THIET-KE-MINI-SLOT.md:42', '/minislot/lobby/top-jackpot-199-minipoker.png'),
  spin(202, 'mini', 93.5, 'THIET-KE-MINI-SLOT.md:44', '/minislot/lobby/top-jackpot-202-kimcuong.png'),
  spin(219, 'mini', 93.5, 'THIET-KE-MINI-SLOT.md:45', '/minislot/lobby/top-jackpot-219-dragonball.png'),
  spin(204, 'big', 93.577, 'THIET-KE-SLOT-LON.md:91', '/minislot/lobby/top-jackpot-204-thantai.png'),
  spin(205, 'big', 93.5, 'ThuyCungRtpTests.cs:27', '/minislot/lobby/top-jackpot-205-thuycung.png'),
  spin(217, 'big', 93.498, 'THIET-KE-SLOT-LON.md:624', '/minislot/lobby/top-jackpot-217-haitac.png'),
  spin(218, 'big', 93.5, 'AvengerRtpTests.cs:31', '/minislot/lobby/top-jackpot-218-avenger.png'),
  cc30(421, 'mitek', 5, 93.5, 'THIET-KE-SLOT-CC30.md:116', '/natra/A1.png'),
  cc30(418, 'mitek', 5, 93.502, 'THIET-KE-SLOT-CC30.md:573', ''),
  cc30(429, 'respin', 5, 92.99, 'THIET-KE-SLOT-CC30-RESPIN.md:148', '/bingo/9801_2.png'),
  cc30(433, 'respin', 5, 93.57, 'THIET-KE-SLOT-CC30-RESPIN.md:206', '/frankenstein/9765_2.png'),
  cc30(432, 'respin', 6, 93.61, 'THIET-KE-SLOT-CC30-RESPIN.md:252', '/momotaro/9812_K.png'),
  cc30(330, 'ways', 5, 93.51, 'THIET-KE-SLOT-CC30-WAYS.md:53', '/lansinh/9738_2.png'),
  cc30(412, 'ways', 5, 93.41, 'THIET-KE-SLOT-CC30-WAYS.md:91', ''),
  cc30(411, 'cascade', 5, 93.73, 'THIET-KE-SLOT-CC30-CASCADE.md:192', ''),
  cc30(431, 'cascade', 5, 93.27, 'THIET-KE-SLOT-CC30-CASCADE.md:276', '/santa/9780_R1.png'),
  cc30(333, 'slotlib', 5, 93.45, 'THIET-KE-LOC-MA-NHU-Y.md:50', '/locmanhuy/9756_K1.png'),
]

export function slotGame(id: number): SlotGame | undefined {
  return SLOT_GAMES.find((g) => g.id === id)
}

// The atlas versions draw their badge from a frame of the atlas.
const BADGE_FRAME: Record<number, { atlas: Atlas; frame: string }> = {
  418: { atlas: ONG_DO_ATLAS, frame: 'K' },
  412: { atlas: TAY_DU_ATLAS, frame: 'K' },
  411: { atlas: TU_THAN_THU_ATLAS, frame: 'X' },
}

export function SlotBadge({ game, size = 40 }: { game: SlotGame | undefined; size?: number }): ReactNode {
  if (!game) {
    return <span className="sl-badge" style={{ width: size, height: size }} />
  }

  const framed = BADGE_FRAME[game.id]
  return (
    <span className={`sl-badge f-${game.frame}`} style={{ width: size, height: size }} title={game.name}>
      {framed ? <AtlasGlyph atlas={framed.atlas} frame={framed.frame} size={size - 6} /> : <img src={game.badge} alt="" />}
    </span>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// Money and time.
// ---------------------------------------------------------------------------------------------------------------------------
const NUMBER = new Intl.NumberFormat('vi-VN')

export function money(n: number | null | undefined): string {
  return n === null || n === undefined ? '—' : NUMBER.format(n)
}

export function compact(n: number): string {
  const abs = Math.abs(n)
  if (abs >= 1_000_000_000) return `${(n / 1_000_000_000).toFixed(abs >= 10_000_000_000 ? 0 : 1).replace('.', ',')} tỷ`
  if (abs >= 1_000_000) return `${(n / 1_000_000).toFixed(abs >= 10_000_000 ? 0 : 1).replace('.', ',')} tr`
  if (abs >= 1_000) return `${(n / 1_000).toFixed(abs >= 10_000 ? 0 : 1).replace('.', ',')}K`
  return NUMBER.format(n)
}

// What the house kept, coloured as the house sees it: blue up, red down (the Mini Slot page's rule).
export function HouseNet({ value, big = false }: { value: number; big?: boolean }): ReactNode {
  const cls = value > 0 ? 'up' : value < 0 ? 'down' : 'flat'
  return <span className={`sl-net ${cls}${big ? ' big' : ''}`}>{value > 0 ? '+' : ''}{money(value)}</span>
}

export function rtpOf(bet: number, paid: number): number | null {
  return bet > 0 ? (paid / bet) * 100 : null
}

export function percent(value: number | null, digits = 2): string {
  return value === null ? '—' : `${value.toFixed(digits).replace('.', ',')}%`
}

export function ago(iso: string, now: string): string {
  const s = Math.max(0, Math.round((Date.parse(now) - Date.parse(iso)) / 1000))
  if (s < 60) return `${s} giây trước`
  if (s < 3600) return `${Math.floor(s / 60)} phút trước`
  if (s < 86_400) return `${Math.floor(s / 3600)} giờ trước`
  return `${Math.floor(s / 86_400)} ngày trước`
}

export function clock(iso: string): string {
  return new Date(iso).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit', second: '2-digit', timeZone: 'Asia/Ho_Chi_Minh' })
}

export const SOURCE_NAMES: Record<number, string> = { 1: 'Rút', 2: 'Lệnh admin', 3: 'Auto thua' }

// A cc30 session's next command (Games.Slots.Cc30.PlayCommand).
export const COMMAND_NAMES: Record<number, string> = { 1: 'Lượt trả tiền', 2: 'Chọn kiểu miễn phí', 3: 'Lượt miễn phí', 4: 'Mở ô', 5: 'Quay lại' }

// ---------------------------------------------------------------------------------------------------------------------------
// A cc30 cell: the version's numeric code, or {Symbol, Mark} (Bí Ngô) / {Symbol, Value} (Santa).
// ---------------------------------------------------------------------------------------------------------------------------
export type Cc30Cell = number | { Symbol: number; Mark?: number; Value?: number }

interface Look {
  name: string
  src?: string
  atlas?: Atlas
  frame?: string
  word?: string
  overlay?: string
  note?: string
}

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

// Tây Du's free spins draw some symbols in their own skins (SlotSymbol9947.ts:72-92).
const TAY_DU_FREE: Record<string, string> = { '2': 'B', '3': 'C', '4': 'D', '5': 'E', K: 'K_FG' }

export function wireOf(gameId: number, code: number): string {
  return (WIRE[gameId] ?? digit)(code)
}

function lookOf(gameId: number, cell: Cc30Cell, free: boolean): Look {
  const code = typeof cell === 'number' ? cell : cell.Symbol
  const wire = wireOf(gameId, code)
  switch (gameId) {
    case 421:
      return { name: wire, src: `/natra/${wire}.png` }
    case 418:
      return { name: wire, atlas: ONG_DO_ATLAS, frame: wire }
    case 429: {
      const mark = typeof cell === 'number' ? 0 : cell.Mark ?? 0
      if (wire === 'K' && mark >= 2) {
        return { name: `Wild ×${mark}`, src: '/bingo/9801_K.png', overlay: `/bingo/9801_FreeG_Text_x${mark}.png` }
      }
      return { name: mark === 1 && wire === 'A' ? 'Scatter (đẩy trăng)' : wire, src: `/bingo/9801_${wire}.png`, note: mark === 1 && wire === 'A' ? '☾' : undefined }
    }
    case 433:
      return { name: wire === 'A' ? 'Pin Mega' : wire === 'A1' ? 'Pin Mini' : wire, src: `/frankenstein/9765_${wire}.png` }
    case 432:
      return wire === 'JP' ? { name: 'Quỷ Vương', word: 'QV' } : { name: wire, src: `/momotaro/9812_${wire}.png` }
    case 330:
      return { name: wire, src: `/lansinh/9738_${wire}.png` }
    case 412: {
      const frame = free ? TAY_DU_FREE[wire] ?? wire : wire
      return { name: wire, atlas: TAY_DU_ATLAS, frame }
    }
    case 411:
      return { name: wire, atlas: TU_THAN_THU_ATLAS, frame: wire }
    case 431: {
      const value = typeof cell === 'number' ? 0 : cell.Value ?? 0
      return { name: wire, src: `/santa/9780_${wire}.png`, note: value > 0 ? (code === 32 || code === 35 ? `×${value}` : compact(value)) : undefined }
    }
    case 333:
      return wire === 'K' ? { name: 'Wild', word: 'W' } : { name: wire, src: `/locmanhuy/9756_${wire}.png` }
    default:
      return { name: wire, word: wire }
  }
}

// A frame of an atlas drawn in a square of `size` px: the source's box scaled to fit, the trimmed frame put back where the offset says,
// a rotated one turned back a quarter.
export function AtlasGlyph({ atlas, frame, size }: { atlas: Atlas; frame: string; size: number }): ReactNode {
  const f = atlas.frames[frame]
  if (!f) {
    return <span className="sl-word">{frame}</span>
  }

  const scale = size / Math.max(f.sw, f.sh)
  const width = f.rotated ? f.h : f.w
  const height = f.rotated ? f.w : f.h
  const cx = (f.sw / 2 + f.ox) * scale + (size - f.sw * scale) / 2
  const cy = (f.sh / 2 - f.oy) * scale + (size - f.sh * scale) / 2
  const style: CSSProperties = {
    width,
    height,
    left: cx,
    top: cy,
    backgroundImage: `url(${atlas.src})`,
    backgroundPosition: `-${f.x}px -${f.y}px`,
    backgroundSize: `${atlas.width}px ${atlas.height}px`,
    transform: `translate(-50%, -50%) ${f.rotated ? 'rotate(-90deg) ' : ''}scale(${scale})`,
  }
  return (
    <span className="sl-atlas" style={{ width: size, height: size }}>
      <span style={style} />
    </span>
  )
}

// A cell's code as the client's frame writes it (mx): the version's wire code, a Bí Ngô mark after a dash ("K-2", "A-1").
export function wireCodeOf(gameId: number, cell: Cc30Cell): string {
  const code = typeof cell === 'number' ? cell : cell.Symbol
  const mark = typeof cell === 'number' ? 0 : cell.Mark ?? 0
  return gameId === 429 && mark > 0 ? `${wireOf(gameId, code)}-${mark}` : wireOf(gameId, code)
}

export function Cc30Glyph({ gameId, cell, free = false, size = 34 }: { gameId: number; cell: Cc30Cell; free?: boolean; size?: number }): ReactNode {
  const look = lookOf(gameId, cell, free)
  return (
    <span className="sl-cell" style={{ width: size, height: size }} title={look.name} data-code={wireCodeOf(gameId, cell)}>
      {look.atlas && look.frame ? (
        <AtlasGlyph atlas={look.atlas} frame={look.frame} size={size} />
      ) : look.src ? (
        <img src={look.src} alt={look.name} />
      ) : (
        <span className="sl-word">{look.word}</span>
      )}
      {look.overlay ? <img className="sl-overlay" src={look.overlay} alt="" /> : null}
      {look.note ? <span className="sl-note">{look.note}</span> : null}
    </span>
  )
}

// A grid laid by reel (cell = reel × rows + row), row 0 on top: drawn row by row from the top.
export function Cc30Grid({ gameId, cells, reels, free = false, size = 34, marked }: {
  gameId: number
  cells: readonly Cc30Cell[]
  reels: number
  free?: boolean
  size?: number
  // Cells to light (a win, a tumble's cells): by index.
  marked?: ReadonlySet<number>
}): ReactNode {
  const rows = Math.max(1, Math.round(cells.length / reels))
  const order: number[] = []
  for (let row = 0; row < rows; row++) {
    for (let reel = 0; reel < reels; reel++) {
      order.push(reel * rows + row)
    }
  }

  return (
    <div className="sl-grid" style={{ gridTemplateColumns: `repeat(${reels}, ${size}px)` }}>
      {order.map((i) => (
        <span key={i} className={marked?.has(i) ? 'lit' : undefined}>
          {cells[i] === undefined ? <span className="sl-cell" style={{ width: size, height: size }} /> : <Cc30Glyph gameId={gameId} cell={cells[i]} free={free} size={size} />}
        </span>
      ))}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// The grid a cc30 step showed, read from its shown (the version's own JSON: §4.1), or null when the step has none (a pick, an option).
// ---------------------------------------------------------------------------------------------------------------------------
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
  const game = slotGame(gameId)
  const reels = game?.reels ?? 5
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

// Lộc Mã Như Ý's bonus cells (LocMaNhuYSymbols.Code(LocMaNhuYBonus)): 0 E, 1 A, 2 R1, 3 R2, 4 R3, 5 R4.
const LOC_MA_BONUS = ['E', 'A', 'R1', 'R2', 'R3', 'R4']

export function StepGridView({ gameId, grid, size = 34 }: { gameId: number; grid: StepGrid; size?: number }): ReactNode {
  return (
    <div className="sl-stepgrid">
      {grid.bonus ? (
        <div className="sl-bonusrow" style={{ width: grid.reels * (size + 3) }}>
          <img src={`/locmanhuy/9756_${LOC_MA_BONUS[grid.bonus[0]] ?? 'E'}.png`} alt="Ô Bonus trái" title="Ô Bonus trên cuộn 1" style={{ width: size, height: size }} />
          <img src={`/locmanhuy/9756_${LOC_MA_BONUS[grid.bonus[1]] ?? 'E'}.png`} alt="Ô Bonus phải" title="Ô Bonus trên cuộn 5" style={{ width: size, height: size }} />
        </div>
      ) : null}
      <Cc30Grid gameId={gameId} cells={grid.cells} reels={grid.reels} free={grid.free} size={size} />
    </div>
  )
}

// A spin game's grid (the Mini Slot page's drawing).
export function SpinGrid({ game, symbols }: { game: SlotGame; symbols: number[] }): ReactNode {
  return game.spinKey ? <SpinSymbols game={game.spinKey} symbols={symbols} reels={game.reels} /> : null
}

// The section's scope: every game, one frame, or one game.
export type Scope = { kind: 'all' } | { kind: 'frame'; frame: Frame } | { kind: 'game'; id: number }

export function inScope(scope: Scope, gameId: number): boolean {
  if (scope.kind === 'all') return true
  if (scope.kind === 'game') return scope.id === gameId
  return slotGame(gameId)?.frame === scope.frame
}

export function ScopePicker({ scope, onPick }: { scope: Scope; onPick: (scope: Scope) => void }): ReactNode {
  const value = scope.kind === 'all' ? 'all' : scope.kind === 'frame' ? `f:${scope.frame}` : `g:${scope.id}`
  return (
    <select
      className="sl-scope"
      value={value}
      aria-label="Lọc theo game"
      onChange={(e) => {
        const v = e.target.value
        onPick(v === 'all' ? { kind: 'all' } : v.startsWith('f:') ? { kind: 'frame', frame: v.slice(2) as Frame } : { kind: 'game', id: Number(v.slice(2)) })
      }}
    >
      <option value="all">Cả 17 game</option>
      {FRAMES.map((f) => (
        <optgroup key={f.frame} label={f.name}>
          <option value={`f:${f.frame}`}>Cả khung {f.name}</option>
          {SLOT_GAMES.filter((g) => g.frame === f.frame).map((g) => (
            <option key={g.id} value={`g:${g.id}`}>
              {g.name} ({g.id})
            </option>
          ))}
        </optgroup>
      ))}
    </select>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// The pages' frame: a read polled every few seconds (the admin host allows 60 requests a minute from an address), a head, figures.
// ---------------------------------------------------------------------------------------------------------------------------
export function usePolled<T>(load: () => Promise<Result<T>>, ms: number, key: string, onExpired: () => void): { data: T | null; error: string; at: number; reload: () => void } {
  const [data, setData] = useState<T | null>(null)
  const [error, setError] = useState('')
  const [at, setAt] = useState(0)
  const [tick, setTick] = useState(0)
  const loadRef = useRef(load)
  loadRef.current = load
  useEffect(() => {
    setData(null)
  }, [key])
  useEffect(() => {
    let alive = true
    loadRef.current().then((r) => {
      if (!alive) {
        return
      }
      if (r.ok) {
        setData(r.value)
        setError('')
        setAt(Date.now())
      } else if (r.status === 401) {
        onExpired()
      } else {
        setError(r.status === 400 ? 'Yêu cầu không hợp lệ (khoảng ngày, bộ lọc).' : r.status === 404 ? 'Không tìm thấy (có thể đã bị nén sau 30 ngày).' : 'Không tải được dữ liệu.')
      }
    })
    const timer = ms > 0 ? setTimeout(() => setTick((x) => x + 1), ms) : undefined
    return () => {
      alive = false
      if (timer) clearTimeout(timer)
    }
  }, [tick, key, ms, onExpired])
  return { data, error, at, reload: () => setTick((x) => x + 1) }
}

export function Hero({ kicker, title, children }: { kicker: string; title: string; children?: ReactNode }): ReactNode {
  return (
    <header className="sl-hero">
      <div>
        <span className="sl-kicker">{kicker}</span>
        <h1>
          Slot · <span>{title}</span>
        </h1>
      </div>
      {children ? <div className="sl-hero-aside">{children}</div> : null}
      <div className="sl-reels" aria-hidden="true">
        <i />
        <i />
        <i />
      </div>
    </header>
  )
}

export function LiveDot({ at }: { at: number }): ReactNode {
  const old = at > 0 && Date.now() - at > 15_000
  return (
    <span className={`sl-live${old || at === 0 ? ' stale' : ''}`}>
      <i />
      {at === 0 ? 'Đang tải…' : old ? 'Mất kết nối' : `Trực tiếp · ${clock(new Date(at).toISOString())}`}
    </span>
  )
}

export function Kpi({ label, value, sub, tone }: { label: string; value: ReactNode; sub?: ReactNode; tone?: string }): ReactNode {
  return (
    <div className={`sl-kpi${tone ? ` ${tone}` : ''}`}>
      <span className="sl-kicker">{label}</span>
      <b>{value}</b>
      {sub ? <div className="sl-sub">{sub}</div> : null}
    </div>
  )
}

export function Who({ username, displayName, test }: { username: string; displayName: string | null; test: boolean }): ReactNode {
  return (
    <span className="sl-who">
      <b>{displayName || username}</b>
      {displayName && displayName !== username ? <span className="sl-sub">{username}</span> : null}
      {test ? <span className="sl-pill test">TEST</span> : null}
    </span>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// Business days on the page: the browser asks for dates as Asia/Ho_Chi_Minh names them (the server's business calendar decides the instants).
// ---------------------------------------------------------------------------------------------------------------------------
export function vietnamToday(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date())
}

export function addDays(day: string, days: number): string {
  const d = new Date(`${day}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

export type Span = 'today' | 'yesterday' | '7d' | '30d' | 'month' | '90d' | 'year' | 'custom'

export const SPANS: ReadonlyArray<{ span: Span; name: string }> = [
  { span: 'today', name: 'Hôm nay' },
  { span: 'yesterday', name: 'Hôm qua' },
  { span: '7d', name: '7 ngày' },
  { span: '30d', name: '30 ngày' },
  { span: 'month', name: 'Tháng này' },
  { span: '90d', name: '90 ngày' },
  { span: 'year', name: '365 ngày' },
  { span: 'custom', name: 'Tuỳ chọn' },
]

export function spanDays(span: Span, today: string, custom: { from: string; to: string }): { from: string; to: string } {
  switch (span) {
    case 'today':
      return { from: today, to: today }
    case 'yesterday':
      return { from: addDays(today, -1), to: addDays(today, -1) }
    case '7d':
      return { from: addDays(today, -6), to: today }
    case '30d':
      return { from: addDays(today, -29), to: today }
    case 'month':
      return { from: `${today.slice(0, 8)}01`, to: today }
    case '90d':
      return { from: addDays(today, -89), to: today }
    case 'year':
      return { from: addDays(today, -364), to: today }
    default:
      return custom
  }
}

export function SpanPicker({ span, custom, onSpan, onCustom, spans = SPANS }: {
  span: Span
  custom: { from: string; to: string }
  onSpan: (span: Span) => void
  onCustom: (custom: { from: string; to: string }) => void
  spans?: ReadonlyArray<{ span: Span; name: string }>
}): ReactNode {
  return (
    <div className="sl-spans">
      {spans.map((s) => (
        <button key={s.span} type="button" className={s.span === span ? 'on' : undefined} onClick={() => onSpan(s.span)}>
          {s.name}
        </button>
      ))}
      {span === 'custom' ? (
        <span className="sl-custom">
          <input type="date" value={custom.from} onChange={(e) => onCustom({ ...custom, from: e.target.value })} />
          <span>→</span>
          <input type="date" value={custom.to} onChange={(e) => onCustom({ ...custom, to: e.target.value })} />
        </span>
      ) : null}
    </div>
  )
}
