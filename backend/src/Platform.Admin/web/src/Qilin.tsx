import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent, ReactNode } from 'react'
import * as api from './api'
import './qilin.css'

// Kỳ Lân (gid 508), the admin page's version 2 (docs/THIET-KE-QILIN.md §10.1), in Sun Rồng's version 2 style: the round running on the
// client's own ring of 32 tiles, the dice, the qilin walking tile by tile, the real money on each gate and what the house keeps if it
// wins, the set-result lever (a tile, three alike or not), the jackpot, who bets and what each one won, the business day and the history.
// The auto-lose % is set on the auto-lose page alone (the owner, 2026-11-08). An order waits for the close of the round taking bets,
// which throws dice that stop the qilin there; a round holds no throw before its close (V290), so nothing here can show one earlier.
// The board, the qilin, the dice and the gems are drawn here; the pictures are the client's avatars (public/qilin/SOURCES.md).
const GID = 508
// As the other boards: the host allows 60 requests a minute from an address; the board every 2 s, the day every 15 s and on a new result.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
// The set function's own guard (V292): an order needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300
// The betting's last seconds, told apart on the stage.
const CLOSING_MS = 5000
// After the close (Games.Qilin.RoundSchedule: 13.5 s to the settlement) the dice roll first, then the qilin walks a tile at a time.
const DICE_MS = 2600
const STEP_MS = 520
const ART = '/qilin/'

// Games.Qilin.Gate in code order (eid 0..6); "1 : N" is the client's own label (Games.Qilin.Paytable: the stake back N times, stake
// included; three alike × 1.5, rounded down); tiles: how many of the 32 win it (Games.Qilin.Board).
type GateInfo = { code: number; name: string; rate: number; tiles: number }
const GATES: ReadonlyArray<GateInfo> = [
  { code: 0, name: 'Chẵn', rate: 2, tiles: 16 },
  { code: 1, name: 'Lẻ', rate: 2, tiles: 16 },
  { code: 2, name: 'Vàng', rate: 10, tiles: 3 },
  { code: 3, name: 'Hồng', rate: 10, tiles: 3 },
  { code: 4, name: 'Đỏ', rate: 5, tiles: 6 },
  { code: 5, name: 'Tím', rate: 3, tiles: 10 },
  { code: 6, name: 'Lam', rate: 3, tiles: 10 },
]
// Games.Qilin.Board: tile 1..32's colour (QilinTileConfig.ts). Y Vàng, P Hồng, R Đỏ, U Tím, B Lam. A tile's parity is its number's.
const BOARD = 'YBURBPBURBYUBRUBPURUBYURUBPBURUB'
const COLOUR_OF: Record<string, number> = { Y: 2, P: 3, R: 4, U: 5, B: 6 }
const TILES: ReadonlyArray<number> = Array.from({ length: 32 }, (_, i) => i + 1)

const SOURCE_NAMES: Record<number, string> = { 1: 'Xúc xắc', 2: 'Chỉnh cầu', 3: 'Auto thua', 4: 'Nổ hũ' }
const KIND_NAMES: Record<number, string> = { 1: 'Chỉnh cầu', 2: 'Auto thua' }
const ORDER_NAMES: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const ASK_NAMES: Record<number, string> = { 1: 'Chờ đóng cược', 2: 'Đã nổ', 3: 'Đã huỷ' }
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
// A die's pips on a 3 × 3 grid, cells 0..8.
const PIPS: Record<number, number[]> = { 1: [4], 2: [2, 6], 3: [2, 4, 6], 4: [0, 2, 6, 8], 5: [0, 2, 4, 6, 8], 6: [0, 2, 3, 5, 6, 8] }

function gateOf(code: number | null | undefined): GateInfo | null {
  return GATES.find((g) => g.code === code) ?? null
}
function colourOf(tile: number): number {
  return COLOUR_OF[BOARD[tile - 1]] ?? 6
}
function parityOf(tile: number): number {
  return tile % 2 === 0 ? 0 : 1
}
function wins(gate: number, tile: number): boolean {
  return gate === parityOf(tile) || gate === colourOf(tile)
}
// How many steps the tile is ahead of the start on the ring: 0..31.
function stepsTo(start: number, tile: number): number {
  return (((tile - start) % 32) + 32) % 32
}
// Games.Qilin.Steering.CanStopOn: three alike walk 3, 6, 9, 12, 15 or 18 steps; any other throw 4..17.
function canStop(start: number, tile: number, triple: boolean): boolean {
  const steps = stepsTo(start, tile)
  return triple ? steps >= 3 && steps <= 18 && steps % 3 === 0 : steps >= 4 && steps <= 17
}
function wrap(tile: number): number {
  return ((((tile - 1) % 32) + 32) % 32) + 1
}
function isTriple(d1: number | null, d2: number | null, d3: number | null): boolean {
  return d1 !== null && d1 === d2 && d2 === d3
}
function tileName(tile: number, triple = false): string {
  return `ô ${tile} (${gateOf(colourOf(tile))?.name}, ${gateOf(parityOf(tile))?.name}${triple ? ', bộ ba' : ''})`
}
// The ring on a 9 × 9 grid, clockwise from the top left as the client draws it: 9 along the top, 8 down the right, 8 back along the
// bottom, 7 up the left.
function cellOf(tile: number): { row: number; col: number } {
  if (tile <= 9) return { row: 1, col: tile }
  if (tile <= 17) return { row: tile - 8, col: 9 }
  if (tile <= 25) return { row: 9, col: 26 - tile }
  return { row: 34 - tile, col: 1 }
}
// A tile's middle, in % of the board.
function centreOf(tile: number): { x: number; y: number } {
  const c = cellOf(tile)
  return { x: ((c.col - 0.5) / 9) * 100, y: ((c.row - 0.5) / 9) * 100 }
}
// What the house keeps if the qilin stops on the tile: every real stake, less the tile's two winning gates paid back (Games.Qilin.Paytable;
// the jackpot's real shares apart; on three alike each return × 1.5 rounded down, here on the gate's total: a coin or two off at most).
function houseIf(tile: number, triple: boolean, stakeOn: (code: number) => number, total: number): number {
  const back = (code: number): number => {
    const plain = stakeOn(code) * (gateOf(code)?.rate ?? 0)
    return triple ? Math.floor((plain * 3) / 2) : plain
  }
  return total - back(parityOf(tile)) - back(colourOf(tile))
}

function fmt(n: number): string {
  return Math.round(n).toLocaleString('vi-VN')
}
function signed(n: number): string {
  const r = Math.round(n)
  return r > 0 ? `+${fmt(r)}` : r < 0 ? `−${fmt(-r)}` : '0'
}
function compact(n: number): string {
  const a = Math.abs(n)
  const sign = n < 0 ? '−' : ''
  const short = (v: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: v >= 100 ? 0 : v >= 10 ? 1 : 2 })
  if (a >= 1e9) return `${sign}${short(a / 1e9)} tỷ`
  if (a >= 1e6) return `${sign}${short(a / 1e6)} tr`
  if (a >= 1e3) return `${sign}${short(a / 1e3)} k`
  return `${sign}${fmt(a)}`
}
function compactSigned(n: number): string {
  return n > 0 ? `+${compact(n)}` : compact(n)
}
function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
function timeText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}
function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v))
}
// The avatar the game shows a player with: avatar_NN, NN = |id mod 20| + 1 (Platform.GameHost Avatars.UrlFor).
function avatarOf(playerId: number): string {
  return `${ART}avatars/avatar_${String((Math.abs(playerId) % 20) + 1).padStart(2, '0')}.png`
}
// A round number of steps over a range: 1, 2 or 5 times a power of ten.
function niceStep(range: number, target: number): number {
  const raw = Math.max(range, 1e-9) / target
  const pow = Math.pow(10, Math.floor(Math.log10(raw)))
  const n = raw / pow
  return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10) * pow
}
// CSS custom properties, set through the style object (the CSSOM: the admin CSP has no 'unsafe-inline', and this is no attribute).
function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Motion
// ---------------------------------------------------------------------------------------------------------------------------------

const LESS_MOTION = '(prefers-reduced-motion: reduce)'

function useReducedMotion(): boolean {
  const [reduced, setReduced] = useState(() => window.matchMedia(LESS_MOTION).matches)
  useEffect(() => {
    const m = window.matchMedia(LESS_MOTION)
    const on = (): void => setReduced(m.matches)
    m.addEventListener('change', on)
    return () => m.removeEventListener('change', on)
  }, [])
  return reduced
}

// A number that runs to its new value instead of jumping (ease-out), or jumps when the machine asks for less motion.
function useTween(value: number, ms = 700): number {
  const reduced = useReducedMotion()
  const [shown, setShown] = useState(value)
  const shownRef = useRef(value)
  useEffect(() => {
    const from = shownRef.current
    if (reduced || ms <= 0 || from === value) {
      shownRef.current = value
      setShown(value)
      return
    }
    const start = performance.now()
    let frame = 0
    const step = (t: number): void => {
      const p = Math.min(1, (t - start) / ms)
      const v = from + (value - from) * (1 - Math.pow(1 - p, 3))
      shownRef.current = v
      setShown(v)
      if (p < 1) frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [value, ms, reduced])
  return shown
}

// The width an element is laid out at, so a chart draws at its own pixels (text and marks keep their sizes) rather than scaled.
function useWidth(fallback: number): [(el: HTMLElement | null) => void, number] {
  const [width, setWidth] = useState(fallback)
  const observer = useRef<ResizeObserver | null>(null)
  const ref = useCallback((el: HTMLElement | null) => {
    observer.current?.disconnect()
    observer.current = null
    if (el) {
      const o = new ResizeObserver((entries) => {
        const w = Math.round(entries[0]?.contentRect.width ?? 0)
        if (w > 0) setWidth(w)
      })
      o.observe(el)
      observer.current = o
    }
  }, [])
  return [ref, width]
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

function Money({ value, ms }: { value: number; ms?: number }): ReactNode {
  return <>{fmt(useTween(value, ms))}</>
}

function Net({ value, tween }: { value: number; tween?: boolean }): ReactNode {
  const shown = useTween(value, tween ? 700 : 0)
  return <span className={`ql-net ${netClass(value)}`}>{signed(shown)}</span>
}

function Dot({ code, big }: { code: number | null | undefined; big?: boolean }): ReactNode {
  const g = gateOf(code)
  return g ? (
    <span className={`ql-dot q${g.code}${big ? ' big' : ''}`} title={g.name} role="img" aria-label={g.name} />
  ) : (
    <span className="ql-dot none" />
  )
}

// A tile as a small square of its colour with its number; `words` adds its colour and parity.
function TileChip({ tile, triple, words, big }: { tile: number; triple?: boolean; words?: boolean; big?: boolean }): ReactNode {
  return (
    <span className={`ql-tilechip q${colourOf(tile)}${big ? ' big' : ''}`} title={tileName(tile, triple)}>
      <b>{tile}</b>
      {words ? (
        <span>
          {gateOf(colourOf(tile))?.name} · {gateOf(parityOf(tile))?.name}
          {triple ? ' · bộ ba' : ''}
        </span>
      ) : null}
    </span>
  )
}

// A die; rolling, it tumbles through faces (a picture only: the throw is the database's) until the throw arrives.
function Die({ value, rolling, reduced }: { value: number | null; rolling: boolean; reduced: boolean }): ReactNode {
  const [face, setFace] = useState(() => 1 + Math.floor(Math.random() * 6))
  useEffect(() => {
    if (!rolling || reduced) return
    const h = window.setInterval(() => setFace(1 + Math.floor(Math.random() * 6)), 110)
    return () => window.clearInterval(h)
  }, [rolling, reduced])
  const shown = rolling ? face : (value ?? 1)
  return (
    <span
      className={`ql-die${rolling ? ' rolling' : ''}${value === null && !rolling ? ' blank' : ''}`}
      role="img"
      aria-label={rolling ? 'Đang gieo' : `${value ?? '—'}`}
    >
      {rolling || value !== null ? (PIPS[shown] ?? []).map((p) => <i key={p} className={`p${p}`} />) : null}
    </span>
  )
}

function Gem({ code }: { code: number | null | undefined }): ReactNode {
  const g = gateOf(code)
  return <span className={`ql-gem${g ? ` q${g.code}` : ''}`} title={g?.name} />
}

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? { name: String(label), cls: '' }
  return <span className={`ql-tag ${l.cls}`}>{l.name}</span>
}

function Who({ id, name, username, label }: { id: number; name: string; username: string | null; label: number }): ReactNode {
  return (
    <div className="ql-who">
      <img className="ql-ava" src={avatarOf(id)} alt="" />
      <div className="ql-who-text">
        <div className="ql-who-name">
          <span>{name}</span>
          <Tag label={label} />
        </div>
        <div className="ql-who-id">{username ?? `#${id}`}</div>
      </div>
    </div>
  )
}

function SourceTag({ source }: { source: number | null | undefined }): ReactNode {
  if (!source) return null
  return <span className={`ql-src s${source}`}>{SOURCE_NAMES[source] ?? source}</span>
}

function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="ql-ptitle">
      <div>
        {kicker ? <span className="ql-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="ql-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage: the client's ring of 32 tiles, the dice, the qilin walking, the countdown, the landing, the jackpot
// ---------------------------------------------------------------------------------------------------------------------------------

type Phase = 'idle' | 'betting' | 'closing' | 'sealed' | 'rolling' | 'walking' | 'landed' | 'void'

// When the qilin walks: the dice roll from the close, then a step every STEP_MS, squeezed when the settlement comes first.
type WalkPlan = { steps: number; walkStart: number; stepMs: number; walkEnd: number }

function walkPlan(round: api.QilinRound): WalkPlan | null {
  if (round.end === null) return null
  const closed = new Date(round.closedAt ?? round.closesAt).getTime()
  const settles = new Date(round.settlesAt).getTime()
  const steps = stepsTo(round.start, round.end)
  const walkStart = closed + DICE_MS
  const stepMs = steps > 0 ? clamp((settles - 400 - walkStart) / steps, 120, STEP_MS) : STEP_MS
  return { steps, walkStart, stepMs, walkEnd: walkStart + steps * stepMs }
}

function phaseOf(round: api.QilinRound | null, serverNow: number): Phase {
  if (!round) return 'idle'
  if (round.status === 1) {
    const left = new Date(round.closesAt).getTime() - serverNow
    return left <= 0 ? 'sealed' : left <= CLOSING_MS ? 'closing' : 'betting'
  }
  if (round.status === 2) {
    const plan = walkPlan(round)
    if (!plan) return 'sealed'
    return serverNow < plan.walkStart ? 'rolling' : serverNow < plan.walkEnd ? 'walking' : 'landed'
  }
  return round.status === 3 ? 'landed' : 'void'
}

// Where the qilin stands at a moment: whole steps walked from the start, and its place (with the hop of the step under way).
function qilinAt(round: api.QilinRound | null, rest: number, t: number, reduced: boolean): { walked: number; x: number; y: number; hop: number } {
  const plan = round ? walkPlan(round) : null
  if (!round || !plan) {
    const c = centreOf(round ? round.start : rest)
    return { walked: 0, x: c.x, y: c.y, hop: 0 }
  }
  const raw = t < plan.walkStart ? 0 : reduced ? plan.steps : Math.min(plan.steps, (t - plan.walkStart) / plan.stepMs)
  const whole = Math.floor(raw)
  const part = raw - whole
  const from = wrap(round.start + whole)
  const a = centreOf(from)
  if (whole >= plan.steps) return { walked: whole, x: a.x, y: a.y, hop: 0 }
  const b = centreOf(wrap(from + 1))
  const ease = part < 0.5 ? 2 * part * part : 1 - Math.pow(-2 * part + 2, 2) / 2
  return { walked: whole, x: a.x + (b.x - a.x) * ease, y: a.y + (b.y - a.y) * ease, hop: Math.sin(part * Math.PI) }
}

// The qilin: a drawn token (the client's own is a spine animation, no still picture to copy).
function QilinToken(): ReactNode {
  return (
    <svg viewBox="0 0 48 48" className="ql-token-svg" aria-hidden="true">
      <ellipse className="ql-token-shadow" cx="24" cy="45" rx="12" ry="2.6" />
      <path className="ql-token-mane" d="M8 30c-3-7 0-17 8-20 2 3 2 6 1 9 3-4 7-6 12-5-2 2-3 4-3 7 4-2 10-1 13 3-3 1-5 3-5 6 3 0 5 1 6 3" />
      <circle className="ql-token-face" cx="24" cy="28" r="12" />
      <path className="ql-token-horn" d="M24 3c2.2 4.2 3 8.6 2 13.5h-4c-1-4.9-.2-9.3 2-13.5z" />
      <circle className="ql-token-eye" cx="19.5" cy="26.5" r="1.9" />
      <circle className="ql-token-eye" cx="28.5" cy="26.5" r="1.9" />
      <path className="ql-token-mouth" d="M20 33c2.5 2 5.5 2 8 0" />
    </svg>
  )
}

function Board({
  round,
  rest,
  phase,
  skew,
  reduced,
  amount,
  reach,
  best,
  nets,
  chosen,
  triple,
  settable,
  busy,
  onSet,
}: {
  round: api.QilinRound | null
  rest: number
  phase: Phase
  skew: number
  reduced: boolean
  amount: number | null
  reach: ReadonlySet<number>
  best: number | null
  nets: ReadonlyMap<number, number>
  chosen: number | null
  triple: boolean
  settable: boolean
  busy: boolean
  onSet: (tile: number) => void
}): ReactNode {
  const token = useRef<HTMLDivElement>(null)
  const [walked, setWalked] = useState(0)
  const walkedRef = useRef(0)
  const roundRef = useRef(round)
  roundRef.current = round

  // The token's place is written straight to its custom properties (CSSOM), not through React: a frame each, while it walks.
  const place = useCallback(
    (t: number): void => {
      const at = qilinAt(roundRef.current, rest, t, reduced)
      const el = token.current
      if (el) {
        el.style.setProperty('--x', at.x.toFixed(3))
        el.style.setProperty('--y', at.y.toFixed(3))
        el.style.setProperty('--h', at.hop.toFixed(3))
      }
      if (at.walked !== walkedRef.current) {
        walkedRef.current = at.walked
        setWalked(at.walked)
      }
    },
    [rest, reduced],
  )

  // Still: placed on every render. Walking: every frame, from the server's clock, so a page opened midway shows the qilin midway.
  const moving = phase === 'rolling' || phase === 'walking'
  useLayoutEffect(() => {
    if (!moving) place(Date.now() + skew)
  })
  useEffect(() => {
    if (!moving) return
    let frame = 0
    const step = (): void => {
      place(Date.now() + skew)
      frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [moving, skew, place])

  const betting = round?.status === 1
  const span = round ? Math.max(1, new Date(round.closesAt).getTime() - new Date(round.opensAt).getTime()) : 1
  const serverNow = Date.now() + skew
  const left = round && betting ? Math.max(0, new Date(round.closesAt).getTime() - serverNow) : 0
  const share = betting ? clamp(left / span, 0, 1) : 0
  const landed = phase === 'landed'
  const thrown = round !== null && round.status >= 2 && round.end !== null
  const triple3 = round ? isTriple(round.d1, round.d2, round.d3) : false
  const steps = thrown && round && round.end !== null ? stepsTo(round.start, round.end) : 0
  const jackpot = Boolean(round?.jackpot) && thrown && round?.status !== 4 && round?.status !== 5
  const R = 29
  const C = 2 * Math.PI * R

  return (
    <div className={`ql-board ${phase}${jackpot ? ' jackpot' : ''}`} role="group" aria-label="Bàn cờ 32 ô">
      <div className="ql-board-aura" aria-hidden="true" />
      {TILES.map((tile) => {
        const cell = cellOf(tile)
        const ahead = round ? stepsTo(round.start, tile) : 0
        const onPath = thrown && ahead >= 1 && ahead <= steps
        const canSet = settable && reach.has(tile)
        const net = nets.get(tile)
        const classes = [
          'ql-tile',
          `q${colourOf(tile)}`,
          round && tile === round.start && (thrown || betting) ? 'from' : '',
          onPath && (landed || ahead <= walked) ? 'trail' : '',
          landed && round?.end === tile ? 'win' : '',
          chosen === tile ? 'chosen' : '',
          canSet ? 'reach' : '',
          canSet && best === tile ? 'best' : '',
        ]
          .filter(Boolean)
          .join(' ')
        return (
          <button
            key={tile}
            type="button"
            className={classes}
            style={vars({ gridRow: cell.row, gridColumn: cell.col, '--a': ahead })}
            disabled={busy || !canSet}
            onClick={() => onSet(tile)}
            title={
              canSet
                ? `Đặt ${tileName(tile, triple)} cho ván #${round?.gn ?? '—'}${net !== undefined ? ` · nhà cái ${signed(net)}` : ''}`
                : tileName(tile)
            }
          >
            <span className="ql-tile-no">{tile}</span>
            {canSet && net !== undefined && net !== 0 ? <span className={`ql-tile-net ${netClass(net)}`}>{compactSigned(net)}</span> : null}
          </button>
        )
      })}

      <div className="ql-centre">
        {betting && phase !== 'sealed' ? (
          <div className={`ql-clock${phase === 'closing' ? ' hot' : ''}`} aria-live="polite">
            <svg viewBox="0 0 64 64" aria-hidden="true">
              <circle className="ql-clock-track" cx="32" cy="32" r={R} />
              <circle
                className="ql-clock-left"
                cx="32"
                cy="32"
                r={R}
                strokeDasharray={C}
                strokeDashoffset={C * (1 - share)}
                transform="rotate(-90 32 32)"
              />
            </svg>
            <b>{Math.ceil(left / 1000)}</b>
            <small>giây</small>
          </div>
        ) : phase === 'sealed' ? (
          <div className="ql-clock wait">
            <b>…</b>
            <small>chờ đóng</small>
          </div>
        ) : null}

        {thrown && round ? (
          <div className="ql-throw">
            <div className={`ql-dice${phase === 'rolling' ? ' rolling' : ''}${triple3 && phase !== 'rolling' ? ' triple' : ''}`}>
              <Die value={round.d1} rolling={phase === 'rolling'} reduced={reduced} />
              <Die value={round.d2} rolling={phase === 'rolling'} reduced={reduced} />
              <Die value={round.d3} rolling={phase === 'rolling'} reduced={reduced} />
            </div>
            {phase === 'rolling' ? (
              <span className="ql-throw-text">Đang gieo…</span>
            ) : (
              <span className="ql-throw-text">
                {steps} bước{triple3 ? <b className="ql-x15"> ×1,5</b> : null}
              </span>
            )}
            {landed && round.end !== null ? (
              <span key={`land-${round.gn}`} className="ql-throw-tile">
                <TileChip tile={round.end} triple={triple3} words big />
              </span>
            ) : null}
          </div>
        ) : !betting && phase !== 'sealed' ? (
          <span className="ql-centre-idle">{phase === 'void' ? 'Huỷ, hoàn cược' : 'Chờ ván'}</span>
        ) : null}
      </div>

      <div ref={token} className={`ql-token${phase === 'walking' ? ' walking' : ''}${landed ? ' landed' : ''}`} role="img" aria-label="Kỳ lân">
        <QilinToken />
      </div>

      {landed && !reduced && round?.end ? (
        <div
          key={`burst-${round.gn}`}
          className={`ql-burst q${colourOf(round.end)}`}
          style={vars({ '--x': centreOf(round.end).x, '--y': centreOf(round.end).y })}
          aria-hidden="true"
        >
          {Array.from({ length: 16 }, (_, i) => (
            <i key={i} style={vars({ '--i': i })} />
          ))}
        </div>
      ) : null}
      {jackpot ? (
        <>
          <div className="ql-sparks" aria-hidden="true">
            {Array.from({ length: 22 }, (_, i) => (
              <i key={i} style={vars({ '--i': i, '--x': ((i * 37) % 100) / 100, '--d': ((i * 53) % 17) / 10 })} />
            ))}
          </div>
          {landed ? (
            <div className="ql-jp-banner">
              <span>NỔ HŨ</span>
              {amount !== null ? (
                <b>
                  <Money value={amount} ms={1400} />
                </b>
              ) : null}
            </div>
          ) : null}
        </>
      ) : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The gates: real money, players, what the house keeps if it wins; a click sets the house's best reachable tile for it
// ---------------------------------------------------------------------------------------------------------------------------------

function GateCard({
  gate,
  stake,
  players,
  total,
  house,
  houseTile,
  houseWord,
  best,
  chosen,
  asked,
  won,
  disabled,
  onSet,
}: {
  gate: GateInfo
  stake: number
  players: number
  total: number
  house: number | null
  houseTile: number | null
  houseWord: string
  best: boolean
  chosen: boolean
  asked: boolean
  won: boolean
  disabled: boolean
  onSet: () => void
}): ReactNode {
  const share = total > 0 ? stake / total : 0
  const width = useTween(share * 100, 600)
  return (
    <button
      type="button"
      className={`ql-gate q${gate.code}${chosen ? ' chosen' : ''}${asked ? ' asked' : ''}${won ? ' won' : ''}${best ? ' best' : ''}`}
      disabled={disabled}
      onClick={onSet}
      title={
        disabled
          ? 'Chỉ đặt được khi ván đang nhận cược, còn hơn 1 giây và kỳ lân tới được một ô của cửa này.'
          : `Đặt ô ${houseTile ?? '—'} (nhà cái lời nhất trong các ô thắng ${gate.name}) cho ván này`
      }
    >
      <span className="ql-gate-glow" aria-hidden="true" />
      {best ? <span className="ql-gate-crown">Nhà lời nhất</span> : null}
      {chosen ? <span className="ql-gate-flag">Đã đặt</span> : asked ? <span className="ql-gate-flag gold">Hẹn nổ hũ</span> : null}
      <span className="ql-gate-orb" aria-hidden="true" />
      <span className="ql-gate-name">{gate.name}</span>
      <span className="ql-gate-rate">
        1 : {gate.rate} · {gate.tiles}/32 ô
      </span>
      <span className="ql-gate-stake">
        <Money value={stake} />
      </span>
      <span className="ql-gate-bar" aria-hidden="true">
        <i style={{ width: `${width}%` }} />
      </span>
      <span className="ql-gate-meta">{players > 0 ? `${players} người · ${Math.round(share * 100)}%` : 'chưa ai cược'}</span>
      <span className="ql-gate-house">
        <small>
          {houseWord}
          {houseTile !== null ? ` · ô ${houseTile}` : ''}
        </small>
        {house !== null ? <Net value={house} tween /> : <span className="ql-net flat">—</span>}
      </span>
    </button>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Players: one row a real player, its gates inside
// ---------------------------------------------------------------------------------------------------------------------------------

// compact: the drawer's narrower table, without the player's IP, balance now and lifetime net (a past round's money only).
function PlayersTable({
  players,
  settled,
  empty,
  compact: narrow,
}: {
  players: api.QilinPlayer[]
  settled: boolean
  empty: string
  compact?: boolean
}): ReactNode {
  const before = useRef(new Map<number, number>())
  const grown = new Set<number>()
  for (const p of players) {
    const b = before.current.get(p.id)
    if (b !== undefined && p.stake > b) grown.add(p.id)
  }
  useEffect(() => {
    before.current = new Map(players.map((p) => [p.id, p.stake]))
  }, [players])

  const stake = players.reduce((s, p) => s + p.stake, 0)
  const returned = players.reduce((s, p) => s + (p.returned ?? 0), 0)
  const jackpot = players.reduce((s, p) => s + (p.jackpot ?? 0), 0)
  const net = returned + jackpot - stake

  return (
    <div className="ql-tablewrap">
      <table className="ql-table">
        <thead>
          <tr>
            <th>Người chơi</th>
            {narrow ? null : <th>IP</th>}
            {narrow ? null : <th className="num">Số dư</th>}
            <th>Cược theo cửa</th>
            <th className="num">Tổng cược</th>
            <th className="num">Nhận</th>
            <th className="num">Hũ</th>
            <th className="num">Lãi / lỗ ván</th>
            {narrow ? null : <th className="num">Trọn đời</th>}
          </tr>
        </thead>
        <tbody>
          {players.map((p) => {
            const own = (p.returned ?? 0) + (p.jackpot ?? 0) - p.stake
            return (
              <tr key={p.id} className={grown.has(p.id) ? 'flash' : undefined}>
                <td>
                  <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
                </td>
                {narrow ? null : <td className="ql-mono ql-dim">{p.ip ?? '—'}</td>}
                {narrow ? null : <td className="num">{fmt(p.balance)}</td>}
                <td>
                  <div className="ql-chips">
                    {p.gates.map((g) => (
                      <span key={g.gate} className={`ql-chip q${g.gate}`}>
                        <Dot code={g.gate} />
                        {gateOf(g.gate)?.name} {compact(g.stake)}
                      </span>
                    ))}
                  </div>
                </td>
                <td className="num">
                  <Money value={p.stake} />
                  <div className="ql-sub">{p.bets} lệnh</div>
                </td>
                <td className="num">{settled && p.returned !== null ? fmt(p.returned) : '—'}</td>
                <td className="num">{p.jackpot ? <span className="ql-gold">{fmt(p.jackpot)}</span> : '—'}</td>
                <td className="num">{settled && p.returned !== null ? <Net value={own} /> : <span className="ql-dim">chờ kết quả</span>}</td>
                {narrow ? null : (
                  <td className="num">
                    <Net value={p.pnl} />
                  </td>
                )}
              </tr>
            )
          })}
          {players.length === 0 ? (
            <tr>
              <td colSpan={narrow ? 6 : 9} className="ql-empty-row">
                {empty}
              </td>
            </tr>
          ) : null}
        </tbody>
        {players.length > 0 ? (
          <tfoot>
            <tr>
              <td colSpan={narrow ? 2 : 4}>
                <b>{players.length} người chơi</b>
                {settled ? (
                  <span className="ql-dim">
                    {' '}
                    · nhà cái <Net value={-net} />
                  </span>
                ) : null}
              </td>
              <td className="num">{fmt(stake)}</td>
              <td className="num">{settled ? fmt(returned) : '—'}</td>
              <td className="num">{jackpot > 0 ? <span className="ql-gold">{fmt(jackpot)}</span> : '—'}</td>
              <td className="num">{settled ? <Net value={net} /> : '—'}</td>
              {narrow ? null : <td />}
            </tr>
          </tfoot>
        ) : null}
      </table>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The business day: the house's curve, the gates won, the tiles landed, the players
// ---------------------------------------------------------------------------------------------------------------------------------

type CurvePoint = api.QilinDay['rounds'][number] & { net: number; cum: number }

function HouseCurve({ rounds }: { rounds: api.QilinDay['rounds'] }): ReactNode {
  const [hover, setHover] = useState<number | null>(null)
  const svg = useRef<SVGSVGElement>(null)
  const [box, width] = useWidth(760)
  const series = useMemo<CurvePoint[]>(() => {
    let cum = 0
    return rounds.map((r) => {
      const net = r.stake - r.returned - r.jackpotPaid
      cum += net
      return { ...r, net, cum }
    })
  }, [rounds])

  if (series.length < 2) {
    return <p className="ql-empty">Cần ít nhất hai ván có người cược trong ngày để vẽ đường lãi lỗ.</p>
  }

  const W = Math.max(300, width)
  const H = 220
  const L = 62
  const R = 78
  const T = 14
  const B = 26
  const values = series.map((p) => p.cum)
  const lo = Math.min(0, ...values)
  const hi = Math.max(0, ...values)
  const step = niceStep(hi - lo || 1, 4)
  const bottom = Math.floor(lo / step) * step
  const top = Math.ceil(hi / step) * step || step
  const x = (i: number): number => L + (i / (series.length - 1)) * (W - L - R)
  const y = (v: number): number => H - B - ((v - bottom) / (top - bottom)) * (H - T - B)
  const ticks: number[] = []
  for (let v = bottom; v <= top + step / 2; v += step) ticks.push(v)
  const line = series.map((p, i) => `${i === 0 ? 'M' : 'L'}${x(i).toFixed(1)},${y(p.cum).toFixed(1)}`).join('')
  const area = `${line}L${x(series.length - 1).toFixed(1)},${y(0).toFixed(1)}L${x(0).toFixed(1)},${y(0).toFixed(1)}Z`
  const last = series[series.length - 1]
  const shown = hover !== null ? series[hover] : null

  function pick(e: ReactPointerEvent<SVGSVGElement>): void {
    const r = svg.current?.getBoundingClientRect()
    if (!r) return
    const px = ((e.clientX - r.left) / r.width) * W
    const i = Math.round(((px - L) / (W - L - R)) * (series.length - 1))
    setHover(clamp(i, 0, series.length - 1))
  }
  function keys(e: ReactKeyboardEvent<SVGSVGElement>): void {
    if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
      e.preventDefault()
      const d = e.key === 'ArrowLeft' ? -1 : 1
      setHover((h) => clamp((h ?? series.length - 1) + d, 0, series.length - 1))
    }
  }

  return (
    <div ref={box} className="ql-curve">
      <svg
        ref={svg}
        className="ql-curve-svg"
        width={W}
        height={H}
        viewBox={`0 0 ${W} ${H}`}
        role="img"
        tabIndex={0}
        aria-label={`Lãi lỗ cộng dồn của nhà cái qua ${series.length} ván có người cược: ${signed(last.cum)}`}
        onPointerMove={pick}
        onPointerLeave={() => setHover(null)}
        onFocus={() => setHover(series.length - 1)}
        onBlur={() => setHover(null)}
        onKeyDown={keys}
      >
        {ticks.map((v) => (
          <g key={v}>
            <line className={v === 0 ? 'ql-baseline' : 'ql-grid'} x1={L} x2={W - R} y1={y(v)} y2={y(v)} />
            <text className="ql-axis" x={L - 8} y={y(v) + 4} textAnchor="end">
              {compact(v)}
            </text>
          </g>
        ))}
        <path d={area} className="ql-curve-wash" />
        <path d={line} className="ql-curve-line" pathLength={1} />
        <circle cx={x(series.length - 1)} cy={y(last.cum)} r="4.5" className="ql-curve-dot" />
        <text className="ql-curve-end" x={x(series.length - 1) + 10} y={y(last.cum) + 4}>
          {compactSigned(last.cum)}
        </text>
        {hover !== null && shown ? (
          <g>
            <line className="ql-crosshair" x1={x(hover)} x2={x(hover)} y1={T} y2={H - B} />
            <circle cx={x(hover)} cy={y(shown.cum)} r="4.5" className="ql-curve-dot" />
          </g>
        ) : null}
        <text className="ql-axis" x={L} y={H - 7}>
          #{series[0].gn}
        </text>
        <text className="ql-axis" x={W - R} y={H - 7} textAnchor="end">
          #{last.gn}
        </text>
      </svg>
      {shown && hover !== null ? (
        <div className="ql-tip" style={{ left: `${clamp((x(hover) / W) * 100, 18, 82)}%` }}>
          <b>{signed(shown.cum)}</b>
          <span>cộng dồn tới ván #{shown.gn}</span>
          <span>
            ván này {signed(shown.net)} · {shown.voided ? 'huỷ, hoàn' : shown.end !== null ? tileName(shown.end) : '—'} · {shown.players} người
          </span>
        </div>
      ) : null}
    </div>
  )
}

// How often each gate won today against its share of the board (every round's stop wins its parity and its colour).
function GateFrequency({ tiles, rounds }: { tiles: api.QilinDay['tiles']; rounds: number }): ReactNode {
  return (
    <div className="ql-freq">
      {GATES.map((g) => {
        const n = tiles.filter((t) => wins(g.code, t.tile)).reduce((s, t) => s + t.rounds, 0)
        const share = rounds > 0 ? n / rounds : 0
        const expected = g.tiles / 32
        return (
          <div key={g.code} className={`ql-freq-row q${g.code}`}>
            <span className="ql-freq-name">
              <Dot code={g.code} />
              {g.name}
            </span>
            <span className="ql-freq-bar">
              <i style={{ width: `${clamp(share / 0.6, 0, 1) * 100}%` }} />
              <em style={{ left: `${clamp(expected / 0.6, 0, 1) * 100}%` }} title={`Tỷ lệ ô trên bàn ${(expected * 100).toFixed(1)}%`} />
            </span>
            <span className="ql-freq-num">
              <b>{fmt(n)}</b> ván · {(share * 100).toFixed(1)}%<small> / {(expected * 100).toFixed(1)}%</small>
            </span>
          </div>
        )
      })}
    </div>
  )
}

// The 32 tiles in walking order, each a bar as high as how often the qilin stopped there today.
function TileStrip({ tiles }: { tiles: api.QilinDay['tiles'] }): ReactNode {
  const most = Math.max(1, ...tiles.map((t) => t.rounds))
  return (
    <div className="ql-strip" role="img" aria-label="Số lần kỳ lân dừng ở mỗi ô hôm nay">
      {TILES.map((tile) => {
        const n = tiles.find((t) => t.tile === tile)?.rounds ?? 0
        return (
          <span key={tile} className={`ql-strip-col q${colourOf(tile)}`} title={`${tileName(tile)}: ${n} lần`}>
            <span className="ql-strip-bar">
              <i style={vars({ '--v': n / most })} />
            </span>
            <small>{tile}</small>
          </span>
        )
      })}
    </div>
  )
}

type PlayerSort = 'stake' | 'net' | 'returned' | 'rounds' | 'jackpot'

function PlayersToday({ players }: { players: api.QilinDay['players'] }): ReactNode {
  const [sort, setSort] = useState<PlayerSort>('stake')
  const [desc, setDesc] = useState(true)
  const rows = useMemo(() => {
    const keyed = players.map((p) => ({ ...p, net: p.returned + p.jackpot - p.stake }))
    const key = (p: (typeof keyed)[number]): number =>
      sort === 'stake' ? p.stake : sort === 'net' ? p.net : sort === 'returned' ? p.returned : sort === 'rounds' ? p.rounds : p.jackpot
    return keyed.sort((a, b) => (desc ? key(b) - key(a) : key(a) - key(b)) || a.id - b.id)
  }, [players, sort, desc])

  function head(k: PlayerSort, text: string): ReactNode {
    const on = sort === k
    return (
      <th className="num" aria-sort={on ? (desc ? 'descending' : 'ascending') : 'none'}>
        <button
          type="button"
          className={`ql-sort${on ? ' on' : ''}`}
          onClick={() => {
            if (on) setDesc(!desc)
            else {
              setSort(k)
              setDesc(true)
            }
          }}
        >
          {text}
          <span aria-hidden="true">{on ? (desc ? ' ▼' : ' ▲') : ''}</span>
        </button>
      </th>
    )
  }

  return (
    <div className="ql-tablewrap">
      <table className="ql-table">
        <thead>
          <tr>
            <th className="rank">#</th>
            <th>Người chơi</th>
            {head('rounds', 'Ván')}
            <th className="num">Thắng / thua</th>
            {head('stake', 'Tổng cược')}
            {head('returned', 'Nhận')}
            {head('jackpot', 'Hũ')}
            {head('net', 'Lãi / lỗ')}
            <th className="num">Lần cuối</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((p, i) => (
            <tr key={p.id}>
              <td className="rank">{i < 3 ? <span className={`ql-medal m${i + 1}`}>{i + 1}</span> : i + 1}</td>
              <td>
                <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
              </td>
              <td className="num">{fmt(p.rounds)}</td>
              <td className="num">
                <span className="ql-wl">
                  <span className="up">{p.wins}</span> / <span className="down">{p.losses}</span>
                </span>
                {p.refunded > 0 ? <div className="ql-sub">hoàn {fmt(p.refunded)}</div> : null}
              </td>
              <td className="num">{fmt(p.stake)}</td>
              <td className="num">{fmt(p.returned)}</td>
              <td className="num">{p.jackpot > 0 ? <span className="ql-gold">{fmt(p.jackpot)}</span> : '—'}</td>
              <td className="num">
                <Net value={p.net} />
              </td>
              <td className="num ql-dim">{timeText(p.lastAt)}</td>
            </tr>
          ))}
          {rows.length === 0 ? (
            <tr>
              <td colSpan={9} className="ql-empty-row">
                Hôm nay chưa có người thật cược ván nào đã kết thúc.
              </td>
            </tr>
          ) : null}
        </tbody>
      </table>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// A past round, opened from the history
// ---------------------------------------------------------------------------------------------------------------------------------

function RoundDrawer({ gn, onClose, onExpired }: { gn: number; onClose: () => void; onExpired: () => void }): ReactNode {
  const [detail, setDetail] = useState<api.QilinRoundDetail | null>(null)
  const [missing, setMissing] = useState(false)
  const closeRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    let alive = true
    setDetail(null)
    setMissing(false)
    void (async () => {
      const r = await api.getQilinRound(GID, gn)
      if (!alive) return
      if (r.ok) setDetail(r.value)
      else if (r.status === 401) onExpired()
      else setMissing(true)
    })()
    return () => {
      alive = false
    }
  }, [gn, onExpired])

  useEffect(() => {
    closeRef.current?.focus()
    const k = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', k)
    return () => window.removeEventListener('keydown', k)
  }, [onClose])

  const r = detail?.round ?? null
  const players = detail?.players ?? []
  const settled = r?.status === 3
  const stake = players.reduce((s, p) => s + p.stake, 0)
  const returned = players.reduce((s, p) => s + (p.returned ?? 0), 0)
  const jackpot = players.reduce((s, p) => s + (p.jackpot ?? 0), 0)
  const total = (detail?.gates ?? []).reduce((s, g) => s + g.stake, 0)
  const end = r && r.status >= 2 ? r.end : null
  const triple3 = r ? isTriple(r.d1, r.d2, r.d3) : false

  return (
    <div className="ql-drawer-back" role="presentation" onClick={onClose}>
      <aside className="ql-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${gn}`} onClick={(e) => e.stopPropagation()}>
        <header className={`ql-drawer-head${end !== null ? ` q${colourOf(end)}` : ''}`}>
          {end !== null ? <TileChip tile={end} big /> : <span className="ql-tilechip none big" />}
          <div>
            <span className="ql-kicker">Chi tiết ván</span>
            <h3>
              #{gn} {end !== null ? <span className="ql-drawer-name">{tileName(end, triple3)}</span> : null}
            </h3>
            <SourceTag source={r?.source} />
          </div>
          <button ref={closeRef} type="button" className="ql-x" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {missing ? <p className="ql-empty">Không đọc được ván này (ván cũ có thể đã được nén).</p> : null}
        {!detail && !missing ? <div className="ql-skeleton" aria-label="Đang tải" /> : null}
        {detail && r ? (
          <div className="ql-drawer-body">
            <div className="ql-drawer-meta">
              <span>Mở {timeText(r.opensAt)}</span>
              {r.closedAt ? <span>Đóng {timeText(r.closedAt)}</span> : null}
              {r.settledAt ? <span>Kết thúc {timeText(r.settledAt)}</span> : null}
              {r.voidedAt ? <span className="ql-badge refund">Huỷ, hoàn cược {timeText(r.voidedAt)}</span> : null}
              {r.jackpot ? <span className="ql-badge jackpot">Nổ hũ</span> : null}
              {r.status === 1 ? <span className="ql-badge live">Đang nhận cược</span> : null}
            </div>
            {r.d1 !== null ? (
              <div className="ql-drawer-throw">
                <span>Từ ô {r.start}</span>
                <span className={`ql-dice small${triple3 ? ' triple' : ''}`}>
                  <Die value={r.d1} rolling={false} reduced />
                  <Die value={r.d2} rolling={false} reduced />
                  <Die value={r.d3} rolling={false} reduced />
                </span>
                {r.end !== null ? (
                  <span>
                    {stepsTo(r.start, r.end)} bước → <TileChip tile={r.end} />
                  </span>
                ) : null}
                {r.gem1 !== null ? (
                  <span className={`ql-gems small${r.jackpot ? ' triple' : ''}`}>
                    <Gem code={r.gem1} />
                    <Gem code={r.gem2} />
                    <Gem code={r.gem3} />
                  </span>
                ) : null}
              </div>
            ) : null}
            <div className="ql-minis">
              <div>
                <span>Tổng cược</span>
                <b>{fmt(stake)}</b>
              </div>
              <div>
                <span>Trả thưởng</span>
                <b>{settled ? fmt(returned) : '—'}</b>
              </div>
              <div>
                <span>Hũ trả người thật</span>
                <b className="ql-gold">{fmt(jackpot)}</b>
              </div>
              <div>
                <span>Nhà cái</span>
                <b>{settled ? <Net value={stake - returned - jackpot} /> : 'chưa kết'}</b>
              </div>
            </div>
            <div className="ql-drawer-block">
              <h4>Tiền thật mỗi cửa</h4>
              {total === 0 ? (
                <p className="ql-dim">Không có tiền thật.</p>
              ) : (
                <div className="ql-gatebars">
                  {GATES.map((g) => {
                    const s = detail.gates.find((x) => x.gate === g.code)?.stake ?? 0
                    return s > 0 ? (
                      <div key={g.code} className={`ql-gatebar q${g.code}${end !== null && wins(g.code, end) ? ' won' : ''}`}>
                        <span>
                          <Dot code={g.code} /> {g.name}
                        </span>
                        <span className="ql-gatebar-track">
                          <i style={{ width: `${(s / total) * 100}%` }} />
                        </span>
                        <b>{fmt(s)}</b>
                      </div>
                    ) : null
                  })}
                </div>
              )}
            </div>
            <PlayersTable players={players} settled={settled} empty="Ván này không có người thật cược." compact />
            {detail.asks.length > 0 ? (
              <div className="ql-drawer-block">
                <h4>Hũ</h4>
                <ul className="ql-log">
                  {detail.asks.map((a) => (
                    <li key={a.id}>
                      <Dot code={a.gate} />
                      <div>
                        <b>{ASK_NAMES[a.status] ?? a.status}</b> · cửa {gateOf(a.gate)?.name ?? a.gate}
                        {a.status === 2 && a.amount !== null ? (
                          <>
                            {' '}
                            · <span className="ql-gold">{fmt(a.amount)}</span> chia {a.shares} người, người thật {a.realShares} ({fmt(a.realPaid)})
                          </>
                        ) : null}
                        <div className="ql-dim">
                          {a.askedBy} · {timeText(a.askedAt)}
                          {a.reason ? ` · ${a.reason}` : ''}
                        </div>
                      </div>
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
            <div className="ql-drawer-block">
              <h4>Cần gạt của ván</h4>
              {detail.levers.length === 0 ? (
                <p className="ql-dim">Không có: xúc xắc gieo ngẫu nhiên.</p>
              ) : (
                <ul className="ql-log">
                  {detail.levers.map((l) => (
                    <li key={l.id}>
                      <TileChip tile={l.tile} />
                      <div>
                        <b>{KIND_NAMES[l.kind] ?? l.kind}</b> {l.fromTile !== null ? `ô ${l.fromTile} → ` : ''}
                        {tileName(l.tile, l.triple)} · {ORDER_NAMES[l.status] ?? l.status}
                        <div className="ql-dim">
                          {l.createdBy} · {timeText(l.createdAt)}
                          {l.reason ? ` · ${l.reason}` : ''}
                        </div>
                      </div>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </div>
        ) : null}
      </aside>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page
// ---------------------------------------------------------------------------------------------------------------------------------

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }
type HistoryFilter = 'all' | 'bets' | 'steered' | 'jackpot'
const HISTORY_FILTERS: Array<[HistoryFilter, string]> = [
  ['all', 'Tất cả'],
  ['bets', 'Có người cược'],
  ['steered', 'Có can thiệp'],
  ['jackpot', 'Nổ hũ'],
]

export default function Qilin({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.QilinTable | null>(null)
  const [day, setDay] = useState<api.QilinDay | null>(null)
  const [denied, setDenied] = useState(false)
  const [stale, setStale] = useState(false)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [now, setNow] = useState(() => Date.now())
  const [busy, setBusy] = useState(false)
  const [triple, setTriple] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [drawer, setDrawer] = useState<number | null>(null)
  const [tab, setTab] = useState<'now' | 'last'>('now')
  const [filter, setFilter] = useState<HistoryFilter>('all')
  const toastId = useRef(0)
  const reduced = useReducedMotion()

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getQilinTable(GID)
      if (!alive) return
      if (t.ok) {
        setTable(t.value)
        setStale(false)
        setSkew(new Date(t.value.now).getTime() - (sent + Date.now()) / 2)
      } else if (t.status === 401) {
        onExpired()
      } else if (t.status === 403) {
        setDenied(true)
      } else {
        setStale(true)
      }
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [reload, onExpired])

  // The day: every 15 s, and again as soon as a new round has ended.
  const newestEnded = table?.history[0]?.gn ?? null
  useEffect(() => {
    let alive = true
    async function read(): Promise<void> {
      const d = await api.getQilinDay(GID)
      if (!alive) return
      if (d.ok) setDay(d.value)
      else if (d.status === 401) onExpired()
    }
    void read()
    const h = window.setInterval(() => void read(), DAY_POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [newestEnded, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5500)
  }

  const closeDrawer = useCallback(() => setDrawer(null), [])

  const serverNow = now + skew
  const round = table?.round ?? null
  const pending = table?.pending ?? null
  const lever = table?.lever ?? null
  const history = table?.history ?? []
  const players = table?.players ?? []
  const last = table?.last ?? null
  const jackpot = table?.jackpot ?? null
  const phase = phaseOf(round, serverNow)
  const leftMs = round?.status === 1 ? new Date(round.closesAt).getTime() - serverNow : 0
  const settable = round?.status === 1 && leftMs > LAST_MS
  const landed = phase === 'landed'
  const thrown = round !== null && round.status >= 2 && round.end !== null
  const walkedOn = thrown && (phase === 'walking' || landed)
  const standing = jackpot?.asks.find((a) => a.gn === round?.gn && a.status === 1) ?? null
  const popped = jackpot?.asks.find((a) => a.gn === round?.gn && a.status === 2) ?? null
  const restTile = last?.end ?? history[0]?.end ?? 1
  const roundTriple = round ? isTriple(round.d1, round.d2, round.d3) : false

  const gates = table?.gates
  const stakeOn = useCallback((code: number): number => gates?.find((g) => g.gate === code)?.stake ?? 0, [gates])
  const total = (gates ?? []).reduce((sum, g) => sum + g.stake, 0)
  const playersOn = (code: number): number => players.filter((p) => p.gates.some((g) => g.gate === code)).length

  // The tiles the order can name this round (from where the qilin stands, three alike or not), and what each leaves the house.
  const start = round?.status === 1 ? round.start : null
  const nets = useMemo(() => {
    const m = new Map<number, number>()
    if (start === null) return m
    for (const t of TILES) if (canStop(start, t, triple)) m.set(t, houseIf(t, triple, stakeOn, total))
    return m
  }, [start, triple, stakeOn, total])
  const reach = useMemo(() => new Set(nets.keys()), [nets])
  const ranked = [...nets.entries()].sort((a, b) => b[1] - a[1] || a[0] - b[0])
  const bestTile = ranked.length > 0 ? ranked[0] : null
  const worstTile = ranked.length > 0 ? ranked[ranked.length - 1] : null
  // The best tile is marked when it stands alone; several tiles leaving the house the same are none of them "the" best.
  const bestAlone = bestTile !== null && total > 0 && ranked.filter((e) => e[1] === bestTile[1]).length === 1
  const gateBest = GATES.map((g) => {
    let best: [number, number] | null = null
    for (const [t, n] of ranked) if (wins(g.code, t) && (best === null || n > best[1])) best = [t, n]
    return best
  })
  const landedNet = thrown && round && round.end !== null ? houseIf(round.end, roundTriple, stakeOn, total) : null

  const shownHistory = history.filter((h) =>
    filter === 'all' ? true : filter === 'bets' ? h.players > 0 : filter === 'steered' ? h.source === 2 || h.source === 3 : h.jackpot,
  )

  async function setTile(tile: number): Promise<void> {
    setBusy(true)
    const r = await api.setQilinResult(GID, tile, triple, null)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt ${tileName(tile, triple)} cho ván #${r.value.gn ?? '—'}: áp lúc đóng cược.`)
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'closed') toast('err', 'Không có ván nào nhận lệnh lúc này (hoặc còn dưới 1 giây): chờ ván mới rồi đặt lại.')
    else if (r.error === 'unreachable') toast('err', `Kỳ lân không tới được ${tileName(tile)} từ ô xuất phát${triple ? ' bằng bộ ba' : ''}.`)
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được ô.')
  }

  async function askJackpot(code: number): Promise<void> {
    setBusy(true)
    const r = await api.askQilinJackpot(GID, code, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Chỉ nổ được khi đăng ký đóng.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.gn ?? '—'}`
    const gate = gateOf(code)?.name ?? code
    if (r.value.status === 'asked') {
      toast(
        'ok',
        `Đã hẹn nổ hũ cửa ${gate} ở ${at}: lúc đóng cược, có người cược ${gate} thì kỳ lân dừng ở một ô thắng ${gate}, ba viên ${gate}, hũ chia cho người cược ${gate} theo tiền cược.`,
      )
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced':
        toast('err', `${at} đã đặt ô: huỷ lệnh chờ trước nếu muốn nổ hũ.`)
        break
      case 'standing':
        toast('info', `${at} đã có lệnh nổ.`)
        break
      case 'closed':
        toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.')
        break
      case 'no_pool':
        toast('err', 'Kỳ Lân chưa có hũ.')
        break
      default:
        toast('err', 'Không hẹn nổ được.')
    }
  }

  async function clearOrder(): Promise<void> {
    setBusy(true)
    const r = await api.clearQilinResult(GID)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? 'Đã huỷ lệnh đang chờ.' : 'Không có lệnh nào đang chờ.')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  if (denied) {
    return (
      <div className="card card-pad" role="alert">
        Trang này cần quyền Super Admin.
      </div>
    )
  }

  const phaseText = !round
    ? 'Chờ ván đầu tiên'
    : phase === 'betting' || phase === 'closing'
      ? 'Đang nhận cược'
      : phase === 'sealed'
        ? 'Hết giờ cược, chờ đóng'
        : phase === 'rolling'
          ? 'Đang gieo xúc xắc'
          : phase === 'walking'
            ? 'Kỳ lân đang đi'
            : phase === 'landed'
              ? round.status === 3
                ? 'Đã có kết quả'
                : 'Đã dừng, chờ trả thưởng'
              : round.status === 5
                ? 'Đang huỷ, hoàn cược'
                : 'Đã huỷ, đã hoàn cược'
  const lastEnd = last?.end ?? history[0]?.end ?? null
  const day0 = day?.totals ?? null
  const dayHouse = day0 ? day0.stake - day0.returned - day0.jackpotPaid : 0
  const intervened = day0 ? day0.steered + day0.autoLost : 0
  const span = round ? Math.max(1, new Date(round.closesAt).getTime() - new Date(round.opensAt).getTime()) : 1
  const chosenTile = pending && (pending.gn ?? null) === (round?.gn ?? null) ? pending.tile : null

  return (
    <div className={`ql${reduced ? ' calm' : ''}`}>
      <div className="ql-head">
        <div>
          <h1 className="page-title reveal">Kỳ Lân · Chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Lệnh áp cho <b>ván đang nhận cược</b>, lúc đóng cược: xúc xắc ra một cách gieo đưa kỳ lân tới đúng ô đã chọn. Ván chưa đóng thì chưa có kết
            quả, nên trang này cũng không thấy trước được. Tiền ở đây là tiền <b>người thật</b>; % auto thua chỉnh ở mục <b>Auto thua</b>.
          </p>
        </div>
        <div className={`ql-live${stale ? ' stale' : ''}`} role="status">
          <i aria-hidden="true" />
          {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
          <span className="ql-dim"> · {new Date(serverNow).toLocaleTimeString('vi-VN')}</span>
        </div>
      </div>

      <section className={`ql-stage reveal d1 ${phase}${round?.jackpot && thrown ? ' jackpot' : ''}`}>
        <Board
          round={round}
          rest={restTile}
          phase={phase}
          skew={skew}
          reduced={reduced}
          amount={popped?.amount ?? null}
          reach={reach}
          best={bestAlone && bestTile ? bestTile[0] : null}
          nets={nets}
          chosen={chosenTile}
          triple={triple}
          settable={settable}
          busy={busy}
          onSet={(tile) => void setTile(tile)}
        />
        <div className="ql-stage-info">
          <div className="ql-stage-top">
            <span className="ql-gn">#{round?.gn ?? '—'}</span>
            <span className={`ql-phase ${phase}`}>{phaseText}</span>
            {lever && lever.status === 2 ? (
              <span className="ql-applied">
                {KIND_NAMES[lever.kind]}
                {lever.fromTile !== null ? (
                  <>
                    : <TileChip tile={lever.fromTile} /> → <TileChip tile={lever.tile} triple={lever.triple} />
                  </>
                ) : null}
              </span>
            ) : null}
          </div>

          {round?.status === 1 ? (
            <div className={`ql-countdown${phase === 'closing' ? ' hot' : ''}`}>
              <div className="ql-countdown-text">
                <span>Còn nhận cược · kỳ lân đứng ở ô {round.start}</span>
                <b>{Math.max(0, Math.ceil(leftMs / 1000))} giây</b>
              </div>
              <div className="ql-countdown-track">
                <i style={{ width: `${clamp(leftMs / span, 0, 1) * 100}%` }} />
              </div>
            </div>
          ) : null}

          <div className={`ql-result${walkedOn && round?.end ? ` q${colourOf(round.end)}` : ''}`}>
            {walkedOn && round && round.end !== null ? (
              <>
                <span key={`r-${round.gn}`} className={`ql-result-tile${landed ? ' in' : ''}`}>
                  <TileChip tile={round.end} big />
                </span>
                <div>
                  <span className="ql-kicker">{landed ? 'Kết quả' : 'Kỳ lân đang đi tới'}</span>
                  <b className="ql-result-name">
                    {gateOf(colourOf(round.end))?.name} · {gateOf(parityOf(round.end))?.name}
                    {roundTriple ? <span className="ql-x15"> ×1,5</span> : null}
                  </b>
                  <SourceTag source={round.source} />
                </div>
              </>
            ) : thrown && round ? (
              <>
                <span className="ql-result-tile">
                  <span className="ql-tilechip none big" />
                </span>
                <div>
                  <span className="ql-kicker">Đã chốt lúc đóng cược</span>
                  <b className="ql-result-name">Xúc xắc đang lăn…</b>
                </div>
              </>
            ) : lastEnd !== null ? (
              <>
                <span className="ql-result-tile dim">
                  <TileChip tile={lastEnd} big />
                </span>
                <div>
                  <span className="ql-kicker">Ván trước #{last?.gn ?? history[0]?.gn}</span>
                  <b className="ql-result-name">
                    {gateOf(colourOf(lastEnd))?.name} · {gateOf(parityOf(lastEnd))?.name}
                  </b>
                  <SourceTag source={last?.source ?? history[0]?.source} />
                </div>
              </>
            ) : (
              <span className="ql-dim">Chưa có kết quả</span>
            )}
          </div>

          {thrown && round && round.gem1 !== null ? (
            landed ? (
              <div className={`ql-gems in${round.jackpot ? ' triple' : ''}`} aria-label="Máy hũ ba viên">
                <Gem code={round.gem1} />
                <Gem code={round.gem2} />
                <Gem code={round.gem3} />
              </div>
            ) : (
              <div className="ql-gems rolling" aria-label="Máy hũ đang quay">
                <i />
                <i />
                <i />
              </div>
            )
          ) : null}

          <div className="ql-kpis">
            <div>
              <span>Người chơi</span>
              <b>
                <Money value={players.length} />
              </b>
            </div>
            <div>
              <span>Tổng cược thật</span>
              <b>
                <Money value={total} />
              </b>
            </div>
            <div>
              <span>{start !== null ? 'Ô nhà cái lời nhất' : 'Nhà cái ván này'}</span>
              <b className="ql-kpi-tile">
                {start !== null && bestTile && total > 0 ? (
                  <>
                    <TileChip tile={bestTile[0]} /> <Net value={bestTile[1]} tween />
                  </>
                ) : start === null && landedNet !== null && landed ? (
                  <Net value={landedNet} tween />
                ) : (
                  '—'
                )}
              </b>
            </div>
            <div>
              <span>{start !== null ? 'Ô nhà cái lỗ nhất' : 'Trả người thật'}</span>
              <b className="ql-kpi-tile">
                {start !== null && worstTile && total > 0 ? (
                  <>
                    <TileChip tile={worstTile[0]} /> <Net value={worstTile[1]} tween />
                  </>
                ) : start === null && landedNet !== null && landed ? (
                  <Money value={total - landedNet} />
                ) : (
                  '—'
                )}
              </b>
            </div>
          </div>

          <div className={`ql-lever${settable ? ' on' : ''}`}>
            <label className="ql-switch">
              <input type="checkbox" checked={triple} disabled={busy} onChange={(e) => setTriple(e.target.checked)} />
              <span aria-hidden="true" />
              Bộ ba <small>(ba xúc xắc giống nhau, cửa thắng ×1,5)</small>
            </label>
            <span className="ql-dim">
              {settable
                ? `Bấm một ô sáng trên bàn để đặt đúng ô đó (${triple ? 'bộ ba: cách 3, 6, 9, 12, 15 hoặc 18 ô' : 'cách 4 đến 17 ô'}), hoặc bấm một cửa bên dưới để đặt ô nhà cái lời nhất của cửa đó.`
                : 'Chỉ đặt được khi ván đang nhận cược và còn hơn 1 giây.'}
            </span>
          </div>

          {pending ? (
            <div className={`ql-pending q${colourOf(pending.tile)}`}>
              <span className="ql-pending-stripes" aria-hidden="true" />
              <TileChip tile={pending.tile} big />
              <div>
                <b>Lệnh chờ: {tileName(pending.tile, pending.triple)}</b>
                <span>
                  cho ván #{pending.gn ?? '—'} · áp lúc đóng cược · {pending.createdBy}
                </span>
              </div>
              <button type="button" className="btn sm" disabled={busy} onClick={() => void clearOrder()}>
                Huỷ lệnh chờ
              </button>
            </div>
          ) : null}
          {standing ? (
            <div className="ql-pending gold">
              <span className="ql-pending-stripes" aria-hidden="true" />
              <Dot code={standing.gate} big />
              <div>
                <b>Hẹn nổ hũ cửa {gateOf(standing.gate)?.name ?? standing.gate}</b>
                <span>ván #{standing.gn} · quyết lúc đóng cược (không ai cược cửa đó thì lệnh bị huỷ)</span>
              </div>
            </div>
          ) : null}
        </div>
      </section>

      <section className="ql-card reveal d2">
        <Title
          kicker="Bấm một cửa để đặt ô nhà cái lời nhất của cửa đó cho ván này"
          aside={
            <span className="ql-dim">
              {settable
                ? pending
                  ? 'Bấm cửa khác để thay lệnh.'
                  : 'Không đặt gì thì xúc xắc gieo ngẫu nhiên.'
                : 'Chỉ đặt được khi ván đang nhận cược và còn hơn 1 giây.'}
            </span>
          }
        >
          Bảy cửa · tiền thật
        </Title>
        <div className="ql-gates">
          {GATES.map((g, i) => {
            const best = gateBest[i]
            const won = landed && round !== null && round.end !== null && wins(g.code, round.end)
            return (
              <GateCard
                key={g.code}
                gate={g}
                stake={stakeOn(g.code)}
                players={playersOn(g.code)}
                total={total}
                house={start !== null ? (best?.[1] ?? null) : won ? landedNet : null}
                houseTile={start !== null ? (best?.[0] ?? null) : null}
                houseWord={start === null && won ? 'Nhà cái ván này' : 'Nhà cái nếu ra'}
                best={bestAlone && bestTile !== null && best !== null && best[0] === bestTile[0]}
                chosen={chosenTile !== null && wins(g.code, chosenTile)}
                asked={standing?.gate === g.code}
                won={won}
                disabled={busy || !settable || best === null}
                onSet={() => {
                  if (best) void setTile(best[0])
                }}
              />
            )
          })}
        </div>
      </section>

      {jackpot ? (
        <section className={`ql-card ql-jackpot reveal d2${popped && landed ? ' popping' : ''}`}>
          <div className="ql-jp-main">
            <div className="ql-jp-orbs" aria-hidden="true">
              <span className="ql-gem q2" />
              <span className="ql-gem q4" />
              <span className="ql-gem q6" />
            </div>
            <div>
              <span className="ql-kicker">Hũ Kỳ Lân</span>
              <div className="ql-jp-amount">
                <Money value={jackpot.amount} ms={1200} />
              </div>
              <p className="ql-dim">
                Mầm {fmt(jackpot.seed)} · góp {(jackpot.contributionBps / 100).toLocaleString('vi-VN')}% tổng cược mỗi ván ·{' '}
                {jackpot.cap === null ? 'không trần' : `trần ${fmt(jackpot.cap)}`}
              </p>
            </div>
          </div>
          <div className="ql-jp-ask">
            <span className="ql-kicker">Hẹn nổ cho ván #{round?.gn ?? '—'}</span>
            <div className="ql-jp-gates">
              {GATES.map((g) => (
                <button
                  key={g.code}
                  type="button"
                  className={`ql-jp-gate q${g.code}${standing?.gate === g.code ? ' on' : ''}`}
                  disabled={busy || !settable || standing !== null}
                  onClick={() => void askJackpot(g.code)}
                  title={`Nổ hũ cửa ${g.name} ở ván #${round?.gn ?? '—'}`}
                >
                  <span className={`ql-gem q${g.code}`} />
                  <span>{g.name}</span>
                  <small>{stakeOn(g.code) > 0 ? compact(stakeOn(g.code)) : '—'}</small>
                </button>
              ))}
            </div>
            <p className="ql-hint">
              Quyết lúc đóng cược: có người cược cửa đó thì kỳ lân dừng ở một ô thắng cửa đó (rút ngẫu nhiên trong các cách gieo), máy hiện ba viên của
              cửa đó, hũ chia cho mọi người cược cửa đó theo tiền cược (người thật nhận tiền thật), rồi về mầm. Không ai cược cửa đó thì lệnh bị huỷ; đặt ô
              cho ván đó thì lệnh nổ bị huỷ.
            </p>
          </div>
          <div className="ql-jp-list">
            <span className="ql-kicker">Các lần hẹn nổ gần nhất</span>
            <ul className="ql-log">
              {jackpot.asks.map((a) => (
                <li key={a.id}>
                  <Dot code={a.gate} />
                  <div>
                    <button type="button" className="ql-link" onClick={() => setDrawer(a.gn)}>
                      #{a.gn}
                    </button>{' '}
                    <span className={`ql-askstate s${a.status}`}>{ASK_NAMES[a.status] ?? a.status}</span> · cửa {gateOf(a.gate)?.name ?? a.gate}
                    {a.status === 2 && a.amount !== null ? (
                      <>
                        {' '}
                        <span className="ql-gold">{fmt(a.amount)}</span> · {a.shares} người, người thật {a.realShares} ({fmt(a.realPaid)})
                      </>
                    ) : null}
                    <div className="ql-dim">
                      {a.askedBy} · {timeText(a.askedAt)}
                      {a.reason ? ` · ${a.reason}` : ''}
                    </div>
                  </div>
                </li>
              ))}
              {jackpot.asks.length === 0 ? <li className="ql-dim">Chưa có lệnh nổ nào.</li> : null}
            </ul>
          </div>
        </section>
      ) : null}

      <section className="ql-card reveal d2">
        <Title
          kicker="Người chơi thật"
          aside={
            <div className={`ql-tabs ${tab}`} role="tablist">
              <button type="button" role="tab" aria-selected={tab === 'now'} className={tab === 'now' ? 'on' : undefined} onClick={() => setTab('now')}>
                Ván này #{round?.gn ?? '—'} <small>{players.length}</small>
              </button>
              <button type="button" role="tab" aria-selected={tab === 'last'} className={tab === 'last' ? 'on' : undefined} onClick={() => setTab('last')}>
                Ván vừa kết thúc #{last?.gn ?? '—'} <small>{last?.players.length ?? 0}</small>
              </button>
            </div>
          }
        >
          Người cược
        </Title>
        {tab === 'now' ? (
          <PlayersTable players={players} settled={round?.status === 3} empty="Ván này chưa có người thật cược." />
        ) : (
          <>
            {last ? (
              <div className="ql-lastline">
                {last.end !== null && last.status === 3 ? <TileChip tile={last.end} triple={isTriple(last.d1, last.d2, last.d3)} words /> : null}
                <span>
                  Ván #{last.gn}
                  {last.status === 4 ? (
                    <b> huỷ, đã hoàn</b>
                  ) : last.d1 !== null ? (
                    <span className="ql-dim">
                      {' '}
                      · xúc xắc {last.d1}-{last.d2}-{last.d3} từ ô {last.start}
                    </span>
                  ) : null}
                </span>
                <SourceTag source={last.source} />
                {last.jackpot ? <span className="ql-badge jackpot">Nổ hũ</span> : null}
                {last.endedAt ? <span className="ql-dim">· {timeText(last.endedAt)}</span> : null}
                <button type="button" className="ql-link" onClick={() => setDrawer(last.gn)}>
                  Mở chi tiết
                </button>
              </div>
            ) : null}
            <PlayersTable players={last?.players ?? []} settled={last?.status === 3} empty="Ván vừa kết thúc không có người thật cược." />
          </>
        )}
      </section>

      <section className="ql-card reveal d3">
        <Title kicker={day ? `Từ 00:00 · ${new Date(day.since).toLocaleDateString('vi-VN')}` : 'Từ 00:00'}>Hôm nay</Title>
        {day0 ? (
          <>
            <div className="ql-day-kpis">
              <div className={`ql-day-house ${netClass(dayHouse)}`}>
                <span>Nhà cái lãi / lỗ</span>
                <b>
                  <Net value={dayHouse} tween />
                </b>
                <small>cược − trả thưởng − hũ người thật</small>
              </div>
              <div>
                <span>Ván đã chạy</span>
                <b>
                  <Money value={day0.rounds} />
                </b>
                {day0.voided > 0 ? <small>huỷ {day0.voided}</small> : null}
              </div>
              <div>
                <span>Ván có người cược</span>
                <b>
                  <Money value={day0.roundsWithBets} />
                </b>
              </div>
              <div>
                <span>Người chơi</span>
                <b>
                  <Money value={day0.players} />
                </b>
              </div>
              <div>
                <span>Tổng cược</span>
                <b>
                  <Money value={day0.stake} />
                </b>
                {day0.refunded > 0 ? <small>hoàn {fmt(day0.refunded)}</small> : null}
              </div>
              <div>
                <span>Trả thưởng</span>
                <b>
                  <Money value={day0.returned} />
                </b>
              </div>
              <div>
                <span>Hũ trả người thật</span>
                <b className="ql-gold">
                  <Money value={day0.jackpotPaid} />
                </b>
                <small>{day0.pops} lần nổ</small>
              </div>
              <div>
                <span>Ván can thiệp</span>
                <b>
                  <Money value={intervened} />
                </b>
                <small>
                  đặt ô {day0.steered} · auto thua {day0.autoLost}
                </small>
              </div>
            </div>
            <div className="ql-day-grid">
              <div>
                <h3 className="ql-h3">Lãi lỗ cộng dồn của nhà cái</h3>
                <HouseCurve rounds={day?.rounds ?? []} />
              </div>
              <div>
                <h3 className="ql-h3">Cửa đã thắng hôm nay · so với tỷ lệ ô trên bàn</h3>
                <GateFrequency tiles={day?.tiles ?? []} rounds={day0.rounds} />
              </div>
            </div>
            <h3 className="ql-h3">Ô kỳ lân dừng hôm nay</h3>
            <TileStrip tiles={day?.tiles ?? []} />
            <h3 className="ql-h3">Người chơi hôm nay</h3>
            <PlayersToday players={day?.players ?? []} />
          </>
        ) : (
          <div className="ql-skeleton" aria-label="Đang tải" />
        )}
      </section>

      <section className="ql-card reveal d3">
        <Title
          kicker={`${history.length} ván gần nhất · mới nhất bên trái`}
          aside={
            <div className="ql-filters" role="group" aria-label="Lọc lịch sử">
              {HISTORY_FILTERS.map(([k, text]) => (
                <button key={k} type="button" className={filter === k ? 'on' : undefined} onClick={() => setFilter(k)}>
                  {text}
                </button>
              ))}
            </div>
          }
        >
          Lịch sử ván
        </Title>
        <div className="ql-road">
          {shownHistory.map((h) => (
            <button
              key={h.gn}
              type="button"
              className={`ql-road-cell q${colourOf(h.end)}${h.source === 2 || h.source === 3 ? ' steered' : ''}${h.jackpot ? ' jackpot' : ''}${h.players > 0 ? ' bets' : ''}`}
              onClick={() => setDrawer(h.gn)}
              title={`#${h.gn}: ${h.d1}-${h.d2}-${h.d3}, ô ${h.start} → ${tileName(h.end, isTriple(h.d1, h.d2, h.d3))} (${SOURCE_NAMES[h.source] ?? '—'}) · ${h.players} người · cược ${fmt(h.stake)}, trả ${fmt(h.returned)}${h.jackpotPaid > 0 ? `, hũ ${fmt(h.jackpotPaid)}` : ''}`}
            >
              <b>{h.end}</b>
              <small>{gateOf(parityOf(h.end))?.name}</small>
            </button>
          ))}
          {shownHistory.length === 0 ? <span className="ql-dim">Không có ván nào khớp bộ lọc.</span> : null}
        </div>
        <p className="ql-hint">
          Số là ô kỳ lân dừng, màu là màu ô · viền cam: ván có can thiệp (đặt ô hoặc auto thua) · nền vàng: ván nổ hũ · chấm xanh: ván có người thật
          cược. Bấm một ván để xem chi tiết.
        </p>
      </section>

      <section className="ql-card reveal d3">
        <Title kicker="30 lệnh gần nhất">Nhật ký cần gạt</Title>
        <ul className="ql-log">
          {(table?.log ?? []).map((l) => (
            <li key={l.id}>
              <TileChip tile={l.tile} />
              <div>
                {l.gn !== null ? (
                  <button type="button" className="ql-link" onClick={() => setDrawer(l.gn)}>
                    #{l.gn}
                  </button>
                ) : (
                  <b>#—</b>
                )}{' '}
                {KIND_NAMES[l.kind] ?? l.kind}: {l.fromTile !== null ? `ô ${l.fromTile} → ` : ''}
                {tileName(l.tile, l.triple)} · <span className={`ql-orderstate s${l.status}`}>{ORDER_NAMES[l.status] ?? l.status}</span>
                <div className="ql-dim">
                  {l.createdBy} · {timeText(l.createdAt)}
                  {l.reason ? ` · ${l.reason}` : ''}
                </div>
              </div>
            </li>
          ))}
          {(table?.log ?? []).length === 0 ? <li className="ql-dim">Chưa có lệnh nào.</li> : null}
        </ul>
      </section>

      {drawer !== null ? <RoundDrawer gn={drawer} onClose={closeDrawer} onExpired={onExpired} /> : null}

      <div className="ql-toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={`ql-toast ${t.kind}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
