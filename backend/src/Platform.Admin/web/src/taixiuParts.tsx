import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'

// What Tài Xỉu 100's page and Tài Xỉu MD5's have truly alike: how a number runs, the dice picker, the two roads. No look of their own: the
// classes (txp-…) are dressed by each page's stylesheet under its own root (gameresult.css, taixiumd5.css).

export type Triple = [number, number, number]
export type Picked = [number | null, number | null, number | null]
export type Side = 1 | 2

export const SIDE_NAMES: Record<number, string> = { 1: 'Tài', 2: 'Xỉu' }

export function sideOf(total: number): Side {
  return total > 10 ? 1 : 2
}

export function tripleOf(r: { die1: number | null; die2: number | null; die3: number | null } | null | undefined): Triple | null {
  return r && r.die1 !== null && r.die2 !== null && r.die3 !== null ? [r.die1, r.die2, r.die3] : null
}

export function sum(dice: Triple): number {
  return dice[0] + dice[1] + dice[2]
}

function randInt(lo: number, hi: number): number {
  return lo + Math.floor(Math.random() * (hi - lo + 1))
}

// A random valid triple of a side, never three alike (those are the jackpot's patterns): Tài 11–17, Xỉu 4–10.
export function diceForSide(side: Side): Triple {
  const total = side === 1 ? randInt(11, 17) : randInt(4, 10)
  let faces: Triple = [1, 1, 1]
  for (let i = 0; i < 12; i += 1) {
    const d1 = randInt(Math.max(1, total - 12), Math.min(6, total - 2))
    const rem = total - d1
    const d2 = randInt(Math.max(1, rem - 6), Math.min(6, rem - 1))
    faces = [d1, d2, rem - d2]
    if (!(faces[0] === faces[1] && faces[1] === faces[2])) break
  }
  return faces
}

// ---- Numbers ----

export function fmt(n: number): string {
  return Math.round(n).toLocaleString('vi-VN')
}

export function signed(n: number): string {
  const r = Math.round(n)
  return r > 0 ? `+${fmt(r)}` : r < 0 ? `−${fmt(-r)}` : '0'
}

export function compact(n: number): string {
  const a = Math.abs(n)
  const sign = n < 0 ? '−' : ''
  const short = (v: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: v >= 100 ? 0 : v >= 10 ? 1 : 2 })
  if (a >= 1e9) return `${sign}${short(a / 1e9)} tỷ`
  if (a >= 1e6) return `${sign}${short(a / 1e6)} tr`
  return `${sign}${fmt(a)}`
}

export function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}

export function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v))
}

export function timeText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}

// ---- Motion ----

const LESS_MOTION = '(prefers-reduced-motion: reduce)'

// Still when the machine asks for less motion, and while the tab is hidden.
export function useStill(): boolean {
  const read = (): boolean => window.matchMedia(LESS_MOTION).matches || document.hidden
  const [still, setStill] = useState(read)
  useEffect(() => {
    const m = window.matchMedia(LESS_MOTION)
    const on = (): void => setStill(read())
    m.addEventListener('change', on)
    document.addEventListener('visibilitychange', on)
    return () => {
      m.removeEventListener('change', on)
      document.removeEventListener('visibilitychange', on)
    }
  }, [])
  return still
}

// A number that runs to its new value instead of jumping (ease-out).
export function useTween(value: number, still: boolean, ms = 700): number {
  const [shown, setShown] = useState(value)
  const at = useRef(value)
  useEffect(() => {
    const from = at.current
    if (still || from === value) {
      at.current = value
      setShown(value)
      return
    }
    const start = performance.now()
    let frame = 0
    const step = (t: number): void => {
      const p = clamp((t - start) / ms, 0, 1)
      at.current = from + (value - from) * (1 - Math.pow(1 - p, 3))
      setShown(at.current)
      if (p < 1) frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [value, ms, still])
  return shown
}

export function Money({ value, still }: { value: number; still: boolean }): ReactNode {
  return <>{fmt(useTween(value, still))}</>
}

export function Net({ value, still }: { value: number; still?: boolean }): ReactNode {
  return <span className={`txp-net ${netClass(value)}`}>{signed(useTween(value, still ?? true))}</span>
}

// ---- The dice picker: three dice, one of them being set; a face tapped goes on it and the next one is up ----

export function DicePicker({ value, art, onChange }: { value: Picked; art: string; onChange: (next: Picked) => void }): ReactNode {
  const [at, setAt] = useState(0)
  return (
    <div className="txp-picker">
      <div className="txp-dice">
        {value.map((face, i) => (
          <button
            key={i}
            type="button"
            className={`txp-die${i === at ? ' on' : ''}`}
            aria-pressed={i === at}
            aria-label={`Xúc xắc ${i + 1}: ${face ?? 'chưa chọn'}`}
            onClick={() => setAt(i)}
          >
            {face !== null ? <img key={face} src={`${art}dice-${face}.png`} alt="" draggable={false} /> : <b>?</b>}
            <small>Viên {i + 1}</small>
          </button>
        ))}
      </div>
      <div className="txp-faces" role="group" aria-label={`Mặt của viên ${at + 1}`}>
        {[1, 2, 3, 4, 5, 6].map((face) => (
          <button
            key={face}
            type="button"
            className={`txp-face${value[at] === face ? ' on' : ''}`}
            aria-label={`Viên ${at + 1} mặt ${face}`}
            onClick={() => {
              onChange(value.map((v, i) => (i === at ? face : v)) as Picked)
              setAt((at + 1) % 3)
            }}
          >
            <img src={`${art}dice-${face}.png`} alt="" draggable={false} />
          </button>
        ))}
      </div>
    </div>
  )
}

// ---- The roads ----

export type RoadRound = { sid: number; dice: Triple; mark?: string }
type Cell = RoadRound & { col: number; row: number }
const ROWS = 6

// The bead plate: every result in its order, down then right.
function beads(rounds: RoadRound[]): Cell[] {
  return rounds.map((r, i) => ({ ...r, col: Math.floor(i / ROWS), row: i % ROWS }))
}

// The big road: a new column at every change of side; a run longer than the plate, or stopped by an older tail, turns right.
function bigRoad(rounds: RoadRound[]): Cell[] {
  const taken = new Set<string>()
  const cells: Cell[] = []
  let start = -1
  for (const r of rounds) {
    const before = cells[cells.length - 1]
    let col: number
    let row: number
    if (before && sideOf(sum(before.dice)) === sideOf(sum(r.dice))) {
      const down = before.row + 1 < ROWS && !taken.has(`${before.col}:${before.row + 1}`)
      col = down ? before.col : before.col + 1
      row = down ? before.row + 1 : before.row
    } else {
      start += 1
      while (taken.has(`${start}:0`)) start += 1
      col = start
      row = 0
    }
    taken.add(`${col}:${row}`)
    cells.push({ ...r, col, row })
  }
  return cells
}

// rounds: oldest first. The newest result is kept in sight.
export function Road({ kind, rounds, onPick }: { kind: 'bead' | 'big'; rounds: RoadRound[]; onPick: (sid: number) => void }): ReactNode {
  const box = useRef<HTMLDivElement>(null)
  const cells = kind === 'bead' ? beads(rounds) : bigRoad(rounds)
  const newest = cells[cells.length - 1]?.sid
  useEffect(() => {
    if (box.current) box.current.scrollLeft = box.current.scrollWidth
  }, [newest, cells.length])
  return (
    <div className={`txp-road ${kind}`} ref={box} tabIndex={0} aria-label={kind === 'bead' ? 'Cầu hạt' : 'Cầu to'}>
      <div className="txp-road-grid">
        {cells.map((c) => {
          const total = sum(c.dice)
          return (
            <button
              key={c.sid}
              type="button"
              className={`txp-bead ${sideOf(total) === 1 ? 'tai' : 'xiu'}${c.sid === newest ? ' new' : ''}${c.mark ? ` ${c.mark}` : ''}`}
              style={{ gridColumn: c.col + 1, gridRow: c.row + 1 }}
              title={`#${c.sid}: ${c.dice.join('-')} = ${total}, ${SIDE_NAMES[sideOf(total)]}`}
              onClick={() => onPick(c.sid)}
            >
              {kind === 'bead' ? total : ''}
            </button>
          )
        })}
      </div>
    </div>
  )
}

// The run the road ends on.
export function streakOf(rounds: RoadRound[]): { side: Side; length: number } | null {
  const last = rounds[rounds.length - 1]
  if (!last) return null
  const side = sideOf(sum(last.dice))
  let length = 0
  for (let i = rounds.length - 1; i >= 0 && sideOf(sum(rounds[i].dice)) === side; i -= 1) length += 1
  return { side, length }
}

// ---- Who a player is: the owner's own label (the player directory's names), not what they are called ----

const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

export function PersonName({ person }: { person: { name: string; username: string; effLabel: number } }): ReactNode {
  const label = LABELS[person.effLabel] ?? LABELS[1]
  return (
    <span className="txp-who">
      <span className={`tag ${label.cls}`}>{label.name}</span>
      <b>{person.username}</b>
      {person.name !== person.username ? <small>{person.name}</small> : null}
    </span>
  )
}

// ---- Toasts ----

export type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

export function useToasts(): { toasts: Toast[]; toast: (kind: Toast['kind'], text: string) => void } {
  const [toasts, setToasts] = useState<Toast[]>([])
  const ids = useRef(0)
  function toast(kind: Toast['kind'], text: string): void {
    const id = (ids.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }
  return { toasts, toast }
}

export function Toasts({ list }: { list: Toast[] }): ReactNode {
  return (
    <div className="toasts" role="status" aria-live="polite">
      {list.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
    </div>
  )
}
