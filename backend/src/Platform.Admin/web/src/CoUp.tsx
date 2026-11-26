import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent, ReactNode } from 'react'
import * as api from './api'
import type { CoUpBoard, CoUpDay, CoUpLine, CoUpPlayer, CoUpRoundBody, CoUpSeatRow, CoUpTableRow, CoUpView } from './api'
import './coup.css'

// Cờ Úp (gid 402), the admin page's version 2 (docs/THIET-KE-CO-UP.md §11.5; the owner, 2026-11-11: "mang chất riêng của Cờ Úp, hiện đại,
// animation, đầy đủ thông tin, dễ nhìn dễ sử dụng"), in Sun Rồng's version 2 style on the system's own surfaces, with Cờ Úp's own things
// as the accents: the client's moonlit night behind the board, its board and pieces, its marks of the last move, its "Chiếu Tướng", "Bí",
// "Ép", "Thắng", "Thua", "Hòa" brush letters, its avatars and their frame (public/coup/SOURCES.md). The page header stays slim (no picture,
// no caption — the owner on Chắn's, 2026-11-11). Every face-down piece is shown as what it really is (Q18 — this page only; no frame of the
// client ever carries it), or as the players see it with one switch. The levers (docs/TINH-NANG-CHO-PHEP.md): the arrangement orders for
// a round to come (strong or weak for a player, the exact thirty digits for a table), the bias by label, the bots (Siêu cao thủ, the give
// percent); and the void of a round being played. They play only while sign-up is closed. No auto-lose control: a round of chess has no
// result to set, and the auto-lose page is the one place for that dial (the owner, 2026-11-08).
// As the other boards: the board every 2 s, the day every 15 s and on a new round ended (under the host's 60 requests a minute).
const POLL_MS = 2000
const DAY_POLL_MS = 15000
// How long a round just ended stays on the stage with its result (the client shows its result a few seconds; the admin a little longer).
const RESULT_MS = 30000
const ART = '/coup/'

// Where the client's board picture puts its points (public/coup/SOURCES.md): x of file 0..8, y of row 0..9 from the top, in its 694 × 789.
const BOARD_W = 694
const BOARD_H = 789
const X0 = 50
const DX = 74.125
const Y0 = 48
const DY = 74.2

// The view's letters (CoUpAdmin) to the client's piece codes (1 Tốt … 7 Tướng, 8 face down) and their Vietnamese names.
const CODES: Record<string, number> = { P: 1, A: 2, E: 3, H: 4, C: 5, R: 6, K: 7 }
const LETTERS: Record<number, string> = { 1: 'P', 2: 'A', 3: 'E', 4: 'H', 5: 'C', 6: 'R', 7: 'K' }
const KIND_NAMES: Record<number, string> = { 1: 'Tốt', 2: 'Sĩ', 3: 'Tượng', 4: 'Mã', 5: 'Pháo', 6: 'Xe', 7: 'Tướng' }

// The kind each starting square holds (Games.CoUp.Squares' layout, the client's XiangqiBoard), by square — 0 where nothing starts.
const LAYOUT: ReadonlyArray<number> = [
  6, 4, 3, 2, 7, 2, 3, 4, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5, 0, 0, 0, 0, 0, 5, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0,
  0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 5, 0, 0, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 6, 4, 3, 2, 7, 2, 3, 4, 6,
]
// A side's fifteen face-down starting squares in the order of an arrangement's digits (Squares.HiddenOrigins): Red's, then Black's.
const RED_HIDDEN = LAYOUT.map((k, s) => (k > 0 && k !== 7 && s < 45 ? s : -1)).filter((s) => s >= 0)
const BLACK_HIDDEN = LAYOUT.map((k, s) => (k > 0 && k !== 7 && s >= 45 ? s : -1)).filter((s) => s >= 0)
const HIDDEN_ORDER = [...RED_HIDDEN, ...BLACK_HIDDEN]
const STANDARD = HIDDEN_ORDER.map((s) => String(LAYOUT[s])).join('')
// How many of each kind a side hides (5 Tốt, 2 of every other), in the editor's order.
const SET: ReadonlyArray<[number, number]> = [
  [6, 2],
  [5, 2],
  [4, 2],
  [3, 2],
  [2, 2],
  [1, 5],
]

// The arrangement's strength, as the levers measure it (Games.CoUp.ArrangementLevers): Σ how early the piece on each square moves (per
// mille of rounds, by the square's kind) × what the piece really is worth.
const EARLY: Record<number, number> = { 6: 491, 4: 419, 3: 368, 2: 228, 5: 948, 1: 278 }
const WORTH: Record<number, number> = { 1: 100, 2: 250, 3: 250, 4: 400, 5: 450, 6: 900 }
// What taking a piece is worth, in basis points of the stake (Games.CoUp.Rates.CaptureBp), and the cap of the capture money (4 stakes).
const CAPTURE_BP: Record<number, number> = { 6: 7500, 5: 3000, 4: 3000, 2: 2000, 3: 2000, 1: 1000 }
const CAPTURE_CAP_BP = 40000

const PHASES: Record<number, { name: string; cls: string }> = {
  0: { name: 'Chờ người', cls: 'wait' },
  9: { name: 'Xác nhận', cls: 'wait' },
  7: { name: 'Chuẩn bị', cls: 'prep' },
  1: { name: 'Đang chơi', cls: 'play' },
  5: { name: 'Kết quả', cls: 'done' },
  6: { name: 'Chờ ván sau', cls: 'wait' },
}
const REASONS: Record<number, string> = { 1: 'Chiếu bí', 2: 'Ép bí (hết nước)', 3: 'Xin thua', 4: 'Hết giờ', 5: 'Bỏ đấu', 6: 'Hoà thoả thuận', 7: 'Hoà 60 nước' }
const LEVERS: Record<number, { name: string; cls: string; line: string }> = {
  1: { name: 'Bias', cls: 'bias', line: 'Thế xếp mạnh nhất trong 64 thế rút cho bên hạng nhãn cao hơn' },
  2: { name: 'Mạnh', cls: 'strong', line: 'Lệnh "Mạnh cho": thế mạnh nhất trong 64 thế rút cho bên của người được chọn' },
  3: { name: 'Yếu', cls: 'weak', line: 'Lệnh "Yếu cho": thế yếu nhất trong 64 thế rút cho bên của người được chọn' },
  4: { name: 'Nguyên văn', cls: 'exact', line: 'Lệnh "Nguyên văn": ván mở với đúng thế xếp admin soạn' },
  5: { name: 'Nhả', cls: 'give', line: 'Bot chơi để thua ván này, nước vẫn tự nhiên' },
}
const ORDER_KINDS: Record<number, string> = { 1: 'Mạnh cho', 2: 'Yếu cho', 3: 'Nguyên văn' }
const ORDER_STATUS: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const VOID_STATUS: Record<number, string> = { 1: 'Chờ người lái', 2: 'Đã huỷ – hoàn', 3: 'Không huỷ được' }
const SKILLS: ReadonlyArray<{ skill: number; name: string; note: string; piece: number }> = [
  { skill: 1, name: 'Mới tập', note: 'Nước ngẫu nhiên, hay ăn quân an toàn', piece: 1 },
  { skill: 2, name: 'Mốc', note: 'Tìm kiếm alpha-beta, không đoán quân úp', piece: 4 },
  { skill: 3, name: 'Cao thủ', note: 'Rút thử nhiều thế xếp, chọn nước tốt trung bình', piece: 6 },
  { skill: 4, name: 'Siêu cao thủ', note: 'Nhìn được quân úp thật (chỉ khi đăng ký đóng)', piece: 7 },
]
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }
type OrderInput = { kind: number; playerId: number | null; tableId: number | null; arrangement: string | null; note: string | null }
type HistoryFilter = 'all' | 'people' | 'steered' | 'given' | 'voided'
const HISTORY_FILTERS: ReadonlyArray<[HistoryFilter, string]> = [
  ['all', 'Tất cả'],
  ['people', 'Có người thật'],
  ['steered', 'Có can thiệp'],
  ['given', 'Bot nhả'],
  ['voided', 'Huỷ – hoàn'],
]

// ---------------------------------------------------------------------------------------------------------------------------------
// Small helpers
// ---------------------------------------------------------------------------------------------------------------------------------

function fmt(n: number): string {
  return Math.round(n).toLocaleString('vi-VN')
}
function signed(n: number): string {
  const r = Math.round(n)
  return r > 0 ? `+${fmt(r)}` : r < 0 ? `−${fmt(-r)}` : '0'
}
function compact(n: number): string {
  const a = Math.abs(n)
  const s = n < 0 ? '−' : ''
  if (a >= 1e9) return `${s}${(a / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: 2 })} tỷ`
  if (a >= 1e6) return `${s}${(a / 1e6).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} tr`
  if (a >= 1e3) return `${s}${(a / 1e3).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} k`
  return `${s}${fmt(a)}`
}
function compactSigned(n: number): string {
  return n > 0 ? `+${compact(n)}` : compact(n)
}
function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
function clock(ms: number): string {
  const s = Math.max(0, Math.ceil(ms / 1000))
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}
function minutesText(ms: number): string {
  const s = Math.max(0, Math.round(ms / 1000))
  return s >= 60 ? `${Math.floor(s / 60)} phút ${s % 60 > 0 ? `${s % 60} giây` : ''}`.trim() : `${s} giây`
}
function timeText(at: string | null | undefined): string {
  return at ? VN_TIME.format(new Date(at)) : '—'
}
function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v))
}
function niceStep(range: number, target: number): number {
  const raw = range / target
  const pow = Math.pow(10, Math.floor(Math.log10(raw || 1)))
  const n = raw / pow
  return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10) * pow
}
// CSS custom properties through the style object (the CSSOM: the admin CSP has no 'unsafe-inline', and this is no attribute).
function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}
function pointOf(square: number): { x: number; y: number } {
  const file = square % 9
  const row = 9 - Math.floor(square / 9)
  return { x: ((X0 + DX * file) / BOARD_W) * 100, y: ((Y0 + DY * row) / BOARD_H) * 100 }
}
function pointStyle(square: number, extra?: Record<string, string | number>): CSSProperties {
  const p = pointOf(square)
  return vars({ '--x': `${p.x}%`, '--y': `${p.y}%`, ...extra })
}
// The avatar the game shows a player with: avatar_NN, NN = |id mod 20| + 1 (Platform.GameHost Avatars.UrlFor, Cc30Rest.AvatarOf; the
// client's atlas Images/avatar).
function avatarOf(playerId: number): string {
  return `${ART}avatars/avatar_${String(Math.abs(playerId % 20) + 1).padStart(2, '0')}.webp`
}
function pieceArt(red: boolean, code: number): string {
  return `${ART}${red ? 'r' : 'b'}${code}.png`
}
function sideName(side: number | null | undefined): string {
  return side === 1 ? 'Đỏ' : side === 2 ? 'Đen' : ''
}
function endedAt(round: CoUpRoundBody): number | null {
  const at = round.voidedAt ?? round.settledAt ?? round.endedAt
  return at ? new Date(at).getTime() : null
}

// What stands on the board, by side: the real material (the face-down ones as what they are; the generals left out), and the capture money
// as the result screen would count it now (each side's takings, the difference capped at four stakes).
function materialOf(view: CoUpView): { red: number; black: number } {
  let red = 0
  let black = 0
  for (const letter of view.board) {
    if (letter === '.') continue
    const code = CODES[letter.toUpperCase()] ?? 0
    const worth = WORTH[code] ?? 0
    if (letter === letter.toUpperCase()) red += worth
    else black += worth
  }
  return { red, black }
}
function captureNetOf(view: CoUpView, stake: number): number {
  const bp = view.captures.reduce((sum, c) => sum + (c.by === 1 ? 1 : -1) * (CAPTURE_BP[c.kind] ?? 0), 0)
  const capped = clamp(bp, -CAPTURE_CAP_BP, CAPTURE_CAP_BP)
  return Math.sign(capped) * Math.floor((stake * Math.abs(capped)) / 10000)
}
// Moves in a row without a capture (the round is drawn at 60), from the move list the board carries.
function quietPlies(lines: readonly CoUpLine[] | undefined, ply: number): number | null {
  if (!lines || lines.length === 0) return ply === 0 ? 0 : null
  for (let i = lines.length - 1; i >= 0; i--) {
    if (lines[i].captured !== null && lines[i].captured !== undefined) return ply - lines[i].ply
  }
  return lines[0].ply === 1 ? ply : null
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The arrangement: its strength, its editor's presets
// ---------------------------------------------------------------------------------------------------------------------------------

function strengthOf(digits: string, side: 1 | 2): number {
  const squares = side === 1 ? RED_HIDDEN : BLACK_HIDDEN
  const offset = side === 1 ? 0 : 15
  return squares.reduce((sum, square, i) => sum + (EARLY[LAYOUT[square]] ?? 0) * (WORTH[Number(digits[offset + i])] ?? 0), 0)
}
// A side's fifteen digits with the most (or least) worth on the squares that move earliest — the extremes a lever's 64 draws approach.
function extremeFor(side: 1 | 2, strongest: boolean): string {
  const squares = side === 1 ? RED_HIDDEN : BLACK_HIDDEN
  const order = squares.map((s, i) => ({ i, early: EARLY[LAYOUT[s]] ?? 0 })).sort((a, b) => b.early - a.early || a.i - b.i)
  const kinds = SET.flatMap(([kind, count]) => Array<number>(count).fill(kind)).sort((a, b) => (strongest ? WORTH[b] - WORTH[a] : WORTH[a] - WORTH[b]))
  const digits = new Array<string>(15)
  order.forEach((o, n) => {
    digits[o.i] = String(kinds[n])
  })
  return digits.join('')
}
function shuffled(digits: string): string {
  const side = (part: string): string => {
    const a = part.split('')
    for (let i = a.length - 1; i > 0; i--) {
      const j = Math.floor(Math.random() * (i + 1))
      ;[a[i], a[j]] = [a[j], a[i]]
    }
    return a.join('')
  }
  return side(digits.slice(0, 15)) + side(digits.slice(15))
}
function validArrangement(digits: string): boolean {
  if (!/^[1-6]{30}$/.test(digits)) return false
  return [digits.slice(0, 15), digits.slice(15)].every((part) => SET.every(([kind, count]) => part.split(String(kind)).length - 1 === count))
}
function arrangementView(digits: string): CoUpView {
  const board = new Array<string>(90).fill('.')
  const hidden = new Array<string>(90).fill('0')
  HIDDEN_ORDER.forEach((square, i) => {
    const l = LETTERS[Number(digits[i])] ?? 'P'
    board[square] = i < 15 ? l : l.toLowerCase()
    hidden[square] = '1'
  })
  board[4] = 'K'
  board[85] = 'k'
  return { board: board.join(''), hidden: hidden.join(''), toMove: 1, inCheck: false, captures: [] }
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

// The width an element is laid out at, so a chart draws at its own pixels rather than scaled.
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

// The page's "admin's eyes" switch, kept for this viewer only (a convenience: nothing breaks without it).
function useTruth(): [boolean, (on: boolean) => void] {
  const [truth, setTruth] = useState(() => {
    try {
      return window.localStorage.getItem('coup.admin.truth') !== '0'
    } catch {
      return true
    }
  })
  const set = useCallback((on: boolean) => {
    setTruth(on)
    try {
      window.localStorage.setItem('coup.admin.truth', on ? '1' : '0')
    } catch {
      // Private window or blocked storage: the switch still works for this visit.
    }
  }, [])
  return [truth, set]
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

function Net({ value, tween }: { value: number; tween?: boolean }): ReactNode {
  const shown = useTween(value, tween ? 700 : 0)
  return <span className={`cu-net ${netClass(value)}`}>{signed(shown)}</span>
}

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? { name: `#${label}`, cls: 'user' }
  return <span className={`cu-tag ${l.cls}`}>{l.name}</span>
}

function Who({ id, name, username, label, side, mark }: { id: number; name: string; username?: string | null; label: number; side?: number; mark?: ReactNode }): ReactNode {
  return (
    <div className={`cu-who${side === 1 ? ' red' : side === 2 ? ' black' : ''}`}>
      <span className="cu-who-ava">
        <img src={avatarOf(id)} alt="" draggable={false} />
        {side ? <img className="cu-who-side" src={pieceArt(side === 1, 7)} alt={sideName(side)} draggable={false} /> : null}
      </span>
      <div className="cu-who-text">
        <div className="cu-who-name">
          <span>{name}</span>
          <Tag label={label} />
          {mark}
        </div>
        <div className="cu-who-id">{username ?? `#${id}`}</div>
      </div>
    </div>
  )
}

function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="cu-ptitle">
      <div>
        {kicker ? <span className="cu-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="cu-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

function LeverChips({ levers, empty }: { levers: number[]; empty?: boolean }): ReactNode {
  if (levers.length === 0) return empty ? <span className="cu-dim">—</span> : null
  return (
    <span className="cu-chips">
      {levers.map((l) => (
        <span key={l} className={`cu-lever ${LEVERS[l]?.cls ?? ''}`} title={LEVERS[l]?.line}>
          {LEVERS[l]?.name ?? l}
        </span>
      ))}
    </span>
  )
}

// A burst of particles from the middle: pure CSS, each with its angle and reach.
function Burst({ count = 18, gold }: { count?: number; gold?: boolean }): ReactNode {
  return (
    <span className={`cu-burst${gold ? ' gold' : ''}`} aria-hidden="true">
      {Array.from({ length: count }, (_, i) => (
        <i key={i} style={vars({ '--a': `${(360 / count) * i + (i % 3) * 7}deg`, '--r': `${80 + ((i * 37) % 70)}px`, '--d': `${(i % 5) * 40}ms` })} />
      ))}
    </span>
  )
}

// A countdown ring: the share of a clock left, hot under 30 %.
function Ring({ left, total, over }: { left: number; total: number; over?: boolean }): ReactNode {
  const share = total > 0 ? clamp(left / total, 0, 1) : 0
  const c = 2 * Math.PI * 46
  return (
    <svg className={`cu-ring${share < 0.3 || over ? ' hot' : ''}`} viewBox="0 0 100 100" aria-hidden="true">
      <circle cx="50" cy="50" r="46" className="cu-ring-track" />
      <circle cx="50" cy="50" r="46" className="cu-ring-run" strokeDasharray={c} strokeDashoffset={c * (1 - (over ? 1 : share))} />
    </svg>
  )
}

function ResultMark({ won, draw }: { won: boolean | null; draw?: boolean }): ReactNode {
  if (draw) return <img className="cu-mini" src={`${ART}mini-hoa.png`} alt="Hòa" draggable={false} />
  if (won === null) return null
  return <img className="cu-mini" src={`${ART}mini-${won ? 'thang' : 'thua'}.png`} alt={won ? 'Thắng' : 'Thua'} draggable={false} />
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The board: the client's picture and pieces, the last move's marks, the move landing (a face-down piece turning over), a capture's ink,
// the check. A face-down piece is drawn as what it really is (with its seal) when `truth`, else face down as the players see it.
// ---------------------------------------------------------------------------------------------------------------------------------

function Board({
  view,
  last,
  truth,
  size = 'lg',
  animate,
  picked,
  onPick,
  overlay,
  dim,
}: {
  view: CoUpView
  last?: CoUpLine | null
  truth: boolean
  size?: 'lg' | 'md' | 'sm'
  animate?: boolean
  picked?: number | null
  onPick?: (square: number) => void
  overlay?: ReactNode
  dim?: boolean
}): ReactNode {
  const pieces: ReactNode[] = []
  const toMove = view.toMove
  const general = view.inCheck ? view.board.indexOf(toMove === 1 ? 'K' : 'k') : -1
  const pickedRed = picked !== null && picked !== undefined ? view.board[picked] === view.board[picked]?.toUpperCase() : null
  for (let square = 0; square < 90; square++) {
    const letter = view.board[square]
    if (letter === '.' || letter === undefined) continue
    const red = letter === letter.toUpperCase()
    const code = CODES[letter.toUpperCase()] ?? 1
    const hidden = view.hidden[square] === '1'
    const origin = LAYOUT[square]
    const arrived = last && last.to === square
    const from = arrived ? pointOf(last.from) : null
    const cls = [
      'cu-piece',
      red ? 'red' : 'black',
      hidden ? 'hidden' : '',
      hidden && !truth ? 'down' : '',
      arrived ? 'moved' : '',
      arrived && animate ? 'arrive' : '',
      arrived && animate && last.flipped ? 'flip' : '',
      square === general ? 'checked' : '',
      square === picked ? 'picked' : '',
      onPick && hidden ? 'pickable' : '',
      onPick && hidden && picked !== null && picked !== undefined && picked !== square && pickedRed === red ? 'target' : '',
    ]
      .filter(Boolean)
      .join(' ')
    const title = hidden
      ? truth
        ? `${red ? 'Đỏ' : 'Đen'} ${KIND_NAMES[code]} — đang úp ở ô ${KIND_NAMES[origin] ?? '?'} (đi như ${KIND_NAMES[origin] ?? '?'})`
        : `${red ? 'Đỏ' : 'Đen'} — quân úp ở ô ${KIND_NAMES[origin] ?? '?'}`
      : `${red ? 'Đỏ' : 'Đen'} ${KIND_NAMES[code]}`
    const style = pointStyle(square, from ? { '--fx': `${from.x}%`, '--fy': `${from.y}%` } : undefined)
    const body = (
      <>
        <img src={pieceArt(red, hidden && !truth ? 8 : code)} alt="" draggable={false} />
        {hidden && truth ? <b className={`cu-truth ${red ? 'red' : 'black'}`}>úp</b> : null}
      </>
    )
    pieces.push(
      onPick && hidden ? (
        <button key={square} type="button" className={cls} style={style} title={title} aria-label={title} onClick={() => onPick(square)}>
          {body}
        </button>
      ) : (
        <span key={arrived ? `${square}-${last.ply}` : square} className={cls} style={style} title={title}>
          {body}
        </span>
      ),
    )
  }
  const taken = animate && last && last.captured !== null && last.captured !== undefined ? last : null
  const checkShown = animate && last && last.status === 1 && view.inCheck
  return (
    <div className={`cu-board ${size}${dim ? ' dim' : ''}`}>
      <img className="cu-board-img" src={`${ART}board.png`} alt="Bàn cờ" draggable={false} />
      {last ? (
        <>
          <img className="cu-mark from" src={`${ART}last-${last.side === 1 ? 'red' : 'black'}.png`} style={pointStyle(last.from)} alt="" aria-hidden="true" draggable={false} />
          <img className="cu-mark to" src={`${ART}current.png`} style={pointStyle(last.to)} alt="" aria-hidden="true" draggable={false} />
        </>
      ) : null}
      {pieces}
      {taken ? (
        <span key={`taken-${taken.ply}`} className="cu-ghost" style={pointStyle(taken.to)} aria-hidden="true">
          <img className="cu-ghost-ink" src={`${ART}fx/ink.webp`} alt="" draggable={false} />
          <img className="cu-ghost-piece" src={pieceArt(taken.side !== 1, taken.captured ?? 1)} alt="" draggable={false} />
        </span>
      ) : null}
      {checkShown ? (
        <span key={`check-${last.ply}`} className="cu-fx-check" aria-hidden="true">
          <img className="ink" src={`${ART}fx/ink.webp`} alt="" draggable={false} />
          <img className="w1" src={`${ART}fx/chieu.webp`} alt="" draggable={false} />
          <img className="w2" src={`${ART}fx/tuong.webp`} alt="" draggable={false} />
        </span>
      ) : null}
      {view.inCheck && !checkShown ? <span className="cu-check-pill">Chiếu!</span> : null}
      {overlay}
    </div>
  )
}

// The real material on the board, Red's share from the bottom (Red plays from below).
function EvalBar({ view }: { view: CoUpView }): ReactNode {
  const m = materialOf(view)
  const total = Math.max(1, m.red + m.black)
  const red = m.red / total
  return (
    <div className="cu-eval" title={`Quân thật trên bàn (trừ tướng): Đỏ ${fmt(m.red)} · Đen ${fmt(m.black)} — Xe 900, Pháo 450, Mã 400, Sĩ/Tượng 250, Tốt 100`}>
      <span className="cu-eval-num black">{fmt(m.black)}</span>
      <div className="cu-eval-track">
        <i style={vars({ '--h': `${red * 100}%` })} />
        <span className="mid" aria-hidden="true" />
      </div>
      <span className="cu-eval-num red">{fmt(m.red)}</span>
    </div>
  )
}

// The pieces a side took, with what they are worth at this table (the capture money's parts).
function Takings({ view, side, stake }: { view: CoUpView; side: number; stake: number }): ReactNode {
  const taken = view.captures.filter((c) => c.by === side)
  const worth = taken.reduce((sum, c) => sum + (CAPTURE_BP[c.kind] ?? 0), 0)
  return (
    <div className="cu-takings">
      <div className="cu-takings-row">
        {taken.length === 0 ? <span className="cu-dim">Chưa ăn quân nào</span> : null}
        {taken.map((c) => (
          <span key={c.ply} className={`cu-taken${c.hidden ? ' was-hidden' : ''}`} title={`${KIND_NAMES[c.kind]}${c.hidden ? ' (ăn lúc còn úp)' : ''} · nước ${c.ply}`}>
            <img src={pieceArt(side !== 1, c.kind)} alt={KIND_NAMES[c.kind]} draggable={false} />
          </span>
        ))}
      </div>
      {taken.length > 0 ? <span className="cu-takings-sum">{compact(Math.floor((stake * worth) / 10000))}</span> : null}
    </div>
  )
}

// How much stronger Red's arrangement starts than Black's (ArrangementLevers: how early each square's piece moves × what it is).
function EdgeBar({ red, black, label = 'Sức thế xếp' }: { red: number; black: number; label?: string }): ReactNode {
  const total = Math.max(1, red + black)
  const share = red / total
  const edge = red - black
  return (
    <div className="cu-edge" title="Sức thế xếp: Σ độ đi sớm của ô gốc × giá trị quân thật (như cần gạt bias / mạnh / yếu đo)">
      <div className="cu-edge-text">
        <span>{label}</span>
        <b className={netClass(edge)}>
          {edge === 0 ? 'Cân bằng' : `${edge > 0 ? 'Đỏ' : 'Đen'} trội ${fmt(Math.abs(edge) / 1000)}k`}
        </b>
      </div>
      <div className="cu-edge-track">
        <i className="red" style={vars({ '--w': `${share * 100}%` })} />
        <span className="mid" aria-hidden="true" />
      </div>
      <div className="cu-edge-ends">
        <span>Đỏ {fmt(red / 1000)}k</span>
        <span>Đen {fmt(black / 1000)}k</span>
      </div>
    </div>
  )
}

// The moves of a round, Red's and Black's side by side; a capture shows what it took, a turn-over what came up.
function MoveList({ lines, ply, onPick, all }: { lines: readonly CoUpLine[]; ply?: number; onPick?: (ply: number) => void; all?: boolean }): ReactNode {
  const box = useRef<HTMLOListElement>(null)
  const lastPly = lines.length > 0 ? lines[lines.length - 1].ply : 0
  useEffect(() => {
    const el = box.current
    if (!el) return
    const on = el.querySelector('li.on') as HTMLElement | null
    if (on) on.scrollIntoView({ block: 'nearest' })
    else el.scrollTop = el.scrollHeight
  }, [lastPly, ply])
  if (lines.length === 0) return <p className="cu-empty">Chưa có nước nào.</p>
  return (
    <ol ref={box} className={`cu-lines${all ? ' all' : ''}`}>
      {lines.map((l) => {
        const on = ply === l.ply
        const body = (
          <>
            <span className="cu-line-n">{l.ply}.</span>
            <img className="cu-line-pc" src={pieceArt(l.side === 1, l.kind)} alt="" draggable={false} />
            <b>{l.notation}</b>
            {l.flipped ? (
              <span className="cu-line-tag flip" title={`Lật: đi như ${KIND_NAMES[l.movedAs]}, hoá ra ${KIND_NAMES[l.kind]}`}>
                lật
              </span>
            ) : null}
            {l.captured ? (
              <span className="cu-line-tag take" title={`Ăn ${KIND_NAMES[l.captured]}${l.capturedHidden ? ' (đang úp)' : ''}`}>
                ✕ <img src={pieceArt(l.side !== 1, l.captured)} alt={KIND_NAMES[l.captured]} draggable={false} />
              </span>
            ) : null}
            {l.status === 1 ? <span className="cu-line-tag check">chiếu</span> : null}
            {l.status === 2 ? <span className="cu-line-tag mate">bí</span> : null}
            {l.status === 3 ? <span className="cu-line-tag mate">ép</span> : null}
            <span className="cu-line-t">{(l.spentMs / 1000).toFixed(1)}s</span>
          </>
        )
        return (
          <li key={l.ply} className={`${l.side === 1 ? 'red' : 'black'}${on ? ' on' : ''}${onPick ? '' : ' plain'}`}>
            {onPick ? (
              <button type="button" className="cu-line-btn" onClick={() => onPick(l.ply)}>
                {body}
              </button>
            ) : (
              body
            )}
          </li>
        )
      })}
    </ol>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// A seat on the stage: the player as the page knows them, their side, clocks and takings
// ---------------------------------------------------------------------------------------------------------------------------------

type SeatInfo = {
  playerId: number
  name: string
  username: string | null
  label: number
  seat: CoUpSeatRow | null
  player: CoUpPlayer | null
}

function seatsOf(table: CoUpTableRow, round: CoUpRoundBody | null): { top: SeatInfo | null; bottom: SeatInfo | null } {
  const info = (playerId: number, name: string, username: string | null, label: number): SeatInfo => ({
    playerId,
    name,
    username,
    label,
    seat: table.seats.find((s) => s.playerId === playerId) ?? null,
    player: table.players?.find((p) => p.id === playerId) ?? null,
  })
  if (round) {
    return {
      top: info(round.blackPlayer, round.blackName, round.blackUsername ?? null, round.blackLabel),
      bottom: info(round.redPlayer, round.redName, round.redUsername ?? null, round.redLabel),
    }
  }
  const seated = table.seats.map((s) => info(s.playerId, s.name, table.players?.find((p) => p.id === s.playerId)?.username ?? null, s.label))
  return { top: seated[1] ?? null, bottom: seated[0] ?? null }
}

function SeatCard({
  who,
  side,
  round,
  serverNow,
  result,
  orders,
}: {
  who: SeatInfo | null
  side: number | null
  round: CoUpRoundBody | null
  serverNow: number
  result: 'won' | 'lost' | 'draw' | null
  orders: api.CoUpOrderRow[]
}): ReactNode {
  const wallet = useTween(who?.player?.wallet ?? who?.seat?.wallet ?? 0)
  if (!who) {
    return (
      <div className="cu-seat none">
        <span className="cu-seat-free">Ghế trống — chờ đối thủ…</span>
      </div>
    )
  }
  const live = round !== null && round.status === 1
  const toMove = live && side !== null && round.view.toMove === side
  const elapsed = toMove ? Math.max(0, serverNow - new Date(round.turnAt).getTime()) : 0
  const over = toMove && elapsed > round.turnMs
  const bankStart = round ? (side === 1 ? round.redBankMs : round.blackBankMs) : 0
  const bank = round ? bankStart - (over ? (elapsed - round.turnMs) * round.speedRate : 0) : 0
  const turnLeft = toMove ? Math.max(0, round.turnMs - elapsed) : 0
  const levers = round ? round.rigging.filter((r) => r.playerId === who.playerId).map((r) => r.lever) : []
  const pending = orders.filter((o) => o.status === 1 && o.playerId === who.playerId)
  const p = who.player
  // The win rate over the rounds still in detail (the last 30 days): a win is no column of the lifetime statistics (V510).
  const winRate = p && p.coupRounds30 > 0 ? Math.round((p.coupWins / p.coupRounds30) * 100) : null
  const cls = ['cu-seat', side === 1 ? 'red' : side === 2 ? 'black' : 'neutral', toMove ? 'turn' : '', result ? result : ''].filter(Boolean).join(' ')
  return (
    <div className={cls}>
      <div className="cu-seat-head">
        <div className="cu-seat-ava">
          <img className="face" src={avatarOf(who.playerId)} alt="" draggable={false} />
          <img className="frame" src={`${ART}frame.png`} alt="" draggable={false} />
          {toMove ? <Ring left={turnLeft} total={round.turnMs} over={over} /> : null}
          {side ? <img className="side" src={pieceArt(side === 1, 7)} alt={sideName(side)} draggable={false} /> : null}
        </div>
        <div className="cu-seat-text">
          <div className="cu-seat-name">
            <b>{who.name}</b>
            <Tag label={who.label} />
            {who.seat?.host ? <span className="cu-flag host">Chủ bàn</span> : null}
            {result ? <ResultMark won={result === 'draw' ? null : result === 'won'} draw={result === 'draw'} /> : null}
          </div>
          <div className="cu-seat-id">
            <span>{who.username ?? `#${who.playerId}`}</span>
            {p?.ip ? <span className="cu-mono">{p.ip}</span> : null}
          </div>
          <div className="cu-seat-flags">
            {side ? <span className={`cu-flag side${side === 1 ? ' red' : ' black'}`}>Cầm {sideName(side)}</span> : null}
            {!round && who.seat ? <span className={`cu-flag${who.seat.ready ? ' ok' : ''}`}>{who.seat.ready ? 'Sẵn sàng' : 'Chưa sẵn sàng'}</span> : null}
            {!round && who.seat?.confirmed ? <span className="cu-flag ok">Đã xác nhận</span> : null}
            {levers.map((l) => (
              <span key={l} className={`cu-flag lever ${LEVERS[l]?.cls ?? ''}`} title={LEVERS[l]?.line}>
                {LEVERS[l]?.name}
              </span>
            ))}
            {pending.map((o) => (
              <span key={o.id} className={`cu-flag pending k${o.kind}`} title="Áp lúc ván kế của người này mở">
                Chờ: {ORDER_KINDS[o.kind]}
              </span>
            ))}
          </div>
        </div>
        {round ? (
          <div className={`cu-seat-clock${toMove ? ' on' : ''}${over ? ' over' : ''}`}>
            <span>Quỹ giờ</span>
            <b>{clock(bank)}</b>
            {toMove ? (
              <em>
                {over ? `trừ ×${round.speedRate}` : `lượt ${clock(turnLeft)}`}
              </em>
            ) : null}
          </div>
        ) : null}
      </div>
      <div className="cu-seat-money">
        <div>
          <span>Ví</span>
          <b>{fmt(wallet)}</b>
        </div>
        <div>
          <span>Ví + két</span>
          <b>{p ? compact(p.balance) : '—'}</b>
        </div>
        <div>
          <span>Cờ Úp trọn đời</span>
          <b>{p ? <Net value={p.coupNet} /> : '—'}</b>
          <small>{p ? `${fmt(p.coupRounds)} ván${winRate !== null ? ` · thắng ${winRate}% (30 ngày)` : ''}` : ''}</small>
        </div>
        <div>
          <span>Mọi game</span>
          <b>{p ? <Net value={p.pnl} /> : '—'}</b>
        </div>
      </div>
      {round && side ? <Takings view={round.view} side={side} stake={round.stake} /> : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage: a table's live round (or the round it just ended, or its waiting seats) on the client's night and board
// ---------------------------------------------------------------------------------------------------------------------------------

function ResultOverlay({ round }: { round: CoUpRoundBody }): ReactNode {
  const voided = round.status === 4
  const draw = !voided && round.winner === null
  const word = voided ? null : draw ? 'hoa' : 'thang'
  const winnerName = round.winner === 1 ? round.redName : round.winner === 2 ? round.blackName : ''
  return (
    <div className={`cu-result${voided ? ' void' : draw ? ' draw' : round.winner === 1 ? ' red' : ' black'}`} role="status">
      {voided ? null : <img className="cu-result-ray" src={`${ART}fx/ray.webp`} alt="" draggable={false} />}
      {word ? <img className="cu-result-word" src={`${ART}fx/${word}.webp`} alt={draw ? 'Hòa' : 'Thắng'} draggable={false} /> : <b className="cu-result-void">Đã huỷ – hoàn</b>}
      {round.reason === 1 ? <img className="cu-result-seal" src={`${ART}fx/bi.webp`} alt="Bí" draggable={false} /> : null}
      {round.reason === 2 ? <img className="cu-result-seal" src={`${ART}fx/ep.webp`} alt="Ép" draggable={false} /> : null}
      <span className="cu-result-line">
        {voided ? `Mỗi người nhận lại ${compact(10 * round.stake)}` : draw ? (REASONS[round.reason ?? 0] ?? 'Hoà') : `${sideName(round.winner)} · ${winnerName} · ${REASONS[round.reason ?? 0] ?? ''}`}
      </span>
      {!voided && round.amount !== null && round.amount > 0 ? (
        <span className="cu-result-money">
          <b>
            {sideName(round.gainer)} +{fmt(round.amount - (round.rake ?? 0))}
          </b>
          <small>
            {round.tableMoney ? `bàn ${compact(round.tableMoney)}` : ''}
            {round.captureMoney ? ` · ăn quân ${compact(round.captureMoney)}` : ''}
            {round.checkMoney ? ` · chiếu ${compact(round.checkMoney)}` : ''} · phế {compact(round.rake ?? 0)}
          </small>
        </span>
      ) : null}
      {voided ? null : <Burst count={22} gold />}
    </div>
  )
}

function WaitingOverlay({ table }: { table: CoUpTableRow }): ReactNode {
  const [a, b] = table.seats
  return (
    <div className="cu-waiting">
      <div className="cu-waiting-vs">
        <span className="cu-waiting-ava">{a ? <img src={avatarOf(a.playerId)} alt={a.name} draggable={false} /> : <i>?</i>}</span>
        <span className="cu-waiting-letters" aria-hidden="true">
          <img src={`${ART}fx/v.webp`} alt="" draggable={false} />
          <img src={`${ART}fx/s.webp`} alt="" draggable={false} />
        </span>
        <span className="cu-waiting-ava">{b ? <img src={avatarOf(b.playerId)} alt={b.name} draggable={false} /> : <i>?</i>}</span>
      </div>
      <b>{PHASES[table.phase]?.name ?? 'Chờ'}</b>
      <span>{table.seats.length < 2 ? 'Một người đang ngồi chờ đối thủ' : 'Hai người đã ngồi, chờ vào ván'}</span>
    </div>
  )
}

function PhaseClock({ table, serverNow }: { table: CoUpTableRow; serverNow: number }): ReactNode {
  const phase = PHASES[table.phase] ?? { name: String(table.phase), cls: 'wait' }
  const until = table.phaseUntil ? new Date(table.phaseUntil).getTime() - serverNow : null
  return (
    <span className={`cu-phase ${phase.cls}`}>
      <i aria-hidden="true" />
      {phase.name}
      {until !== null && until > 0 ? <em>{clock(until)}</em> : null}
    </span>
  )
}

function Stage({
  table,
  serverNow,
  busy,
  orders,
  truth,
  onTruth,
  onOrder,
  onVoid,
  onRound,
  reduced,
}: {
  table: CoUpTableRow
  serverNow: number
  busy: boolean
  orders: api.CoUpOrderRow[]
  truth: boolean
  onTruth: (on: boolean) => void
  onOrder: () => void
  onVoid: (round: CoUpRoundBody) => void
  onRound: (id: number) => void
  reduced: boolean
}): ReactNode {
  const live = table.round
  const lastEnded = table.last && endedAt(table.last) !== null && serverNow - (endedAt(table.last) ?? 0) < RESULT_MS ? table.last : null
  const round = live ?? lastEnded ?? null
  const lines = round?.lines ?? []
  const last = lines.length > 0 ? lines[lines.length - 1] : null
  // A move animates when the stage saw the move before it of the same round (not on the first draw, nor when switching tables); the choice
  // holds until the next move, through the clock's re-renders, so the landing plays to its end. Decided before paint (no flash).
  const seen = useRef<{ id: number; ply: number } | null>(null)
  const [animated, setAnimated] = useState<string | null>(null)
  const roundId = round?.id ?? null
  const lastPly = last?.ply ?? 0
  useLayoutEffect(() => {
    const prev = seen.current
    if (roundId !== null && prev !== null && prev.id === roundId && lastPly === prev.ply + 1) setAnimated(`${roundId}:${lastPly}`)
    seen.current = roundId === null ? null : { id: roundId, ply: lastPly }
  }, [roundId, lastPly])
  const animate = !reduced && roundId !== null && animated === `${roundId}:${lastPly}`
  const { top, bottom } = seatsOf(table, round)
  const ended = round !== null && round.status !== 1 && round.status !== 2 ? round : null
  const resultOf = (side: number): 'won' | 'lost' | 'draw' | null => {
    if (!ended || ended.status === 4) return null
    if (ended.winner === null) return 'draw'
    return ended.winner === side ? 'won' : 'lost'
  }
  const pending = orders.filter((o) => o.status === 1 && (o.tableId === table.id || table.seats.some((s) => s.playerId === o.playerId)))
  const quiet = round ? quietPlies(lines, round.ply) : null
  const captureNet = round ? captureNetOf(round.view, round.stake) : 0
  const startedAt = round ? new Date(round.startedAt).getTime() : 0
  const playedMs = round ? (endedAt(round) ?? serverNow) - startedAt : 0
  const overlay = !round ? <WaitingOverlay table={table} /> : ended ? <ResultOverlay key={ended.id} round={ended} /> : null

  return (
    <section className={`cu-stage reveal d1${ended ? ' is-ended' : ''}${live ? ' is-live' : ''}`}>
      <div className="cu-stage-night" aria-hidden="true" />
      <div className="cu-stage-board">
        <div className="cu-stage-boardrow">
          {round ? <EvalBar view={round.view} /> : null}
          <Board view={round?.view ?? arrangementView(STANDARD)} last={round ? last : null} truth={round ? truth : false} animate={animate} overlay={overlay} dim={!round} />
        </div>
        <div className="cu-truth-switch" role="radiogroup" aria-label="Cách hiện quân úp">
          <button type="button" role="radio" aria-checked={truth} className={truth ? 'on' : ''} onClick={() => onTruth(true)}>
            Mắt admin · quân thật
          </button>
          <button type="button" role="radio" aria-checked={!truth} className={!truth ? 'on' : ''} onClick={() => onTruth(false)}>
            Như người chơi thấy
          </button>
        </div>
      </div>

      <div className="cu-stage-side">
        <div className="cu-stage-top">
          <span className="cu-gn">{round ? `#${round.gn}` : `Bàn #${table.id}`}</span>
          <PhaseClock table={table} serverNow={serverNow} />
          <span className="cu-stage-meta">
            {compact(table.stake)} · {table.minutes} phút · {table.kind === 2 ? `bàn riêng ${table.code ?? ''}` : 'bàn thường'}
          </span>
          {round ? <LeverChips levers={round.rigging.map((r) => r.lever)} /> : null}
        </div>

        <SeatCard who={top} side={round ? 2 : null} round={round} serverNow={serverNow} result={resultOf(2)} orders={orders} />

        {round ? (
          <div className="cu-round">
            <div className="cu-round-kpis">
              <div>
                <span>Nước</span>
                <b>{round.ply}</b>
                <small>{minutesText(playedMs)}</small>
              </div>
              <div>
                <span>Ký quỹ</span>
                <b>{compact(20 * round.stake)}</b>
                <small>10 lần tiền bàn mỗi bên</small>
              </div>
              <div>
                <span>Ăn quân (tạm)</span>
                <b className={netClass(captureNet)}>{captureNet === 0 ? '0' : `${captureNet > 0 ? 'Đỏ' : 'Đen'} +${compact(Math.abs(captureNet))}`}</b>
                <small>trần 4 lần tiền bàn</small>
              </div>
              <div title="Hoà khi 60 nước liên tiếp không ăn quân">
                <span>Không ăn quân</span>
                <b>{quiet === null ? '—' : `${quiet}/60`}</b>
                <i className="cu-meter" style={vars({ '--w': `${clamp(((quiet ?? 0) / 60) * 100, 0, 100)}%` })} />
              </div>
            </div>
            <EdgeBar red={round.edges.red} black={round.edges.black} />
            <MoveList lines={lines} onPick={() => onRound(round.id)} />
          </div>
        ) : null}

        <SeatCard who={bottom} side={round ? 1 : null} round={round} serverNow={serverNow} result={resultOf(1)} orders={orders} />

        {pending.map((o) => (
          <div key={o.id} className={`cu-pending k${o.kind}`}>
            <span className="cu-pending-stripes" aria-hidden="true" />
            <div>
              <b>
                Lệnh chờ: {ORDER_KINDS[o.kind]} {o.kind === 3 ? `bàn #${o.tableId}` : o.name}
              </b>
              <span>áp lúc ván kế mở · {o.createdBy}</span>
            </div>
          </div>
        ))}

        <div className="cu-actions">
          <button type="button" className="btn primary sm" disabled={busy} onClick={onOrder}>
            Đặt thế xếp ván kế
          </button>
          {live && (live.status === 1 || live.status === 2) ? (
            <button type="button" className="btn danger sm" disabled={busy} onClick={() => onVoid(live)}>
              Huỷ – hoàn ván
            </button>
          ) : null}
          {round ? (
            <button type="button" className="btn sm" onClick={() => onRound(round.id)}>
              Xem từng nước
            </button>
          ) : null}
        </div>
      </div>
    </section>
  )
}

// The open tables, each a card: the two players face to face, the stake, the move, its levers.
function TableTabs({ tables, current, serverNow, onPick }: { tables: CoUpTableRow[]; current: number | null; serverNow: number; onPick: (id: number) => void }): ReactNode {
  if (tables.length === 0) return <p className="cu-empty">Chưa có bàn nào mở.</p>
  return (
    <div className="cu-tables" role="tablist" aria-label="Bàn đang mở">
      {tables.map((t) => {
        const just = !t.round && t.last && serverNow - (endedAt(t.last) ?? 0) < RESULT_MS
        const r = t.round ?? (just ? t.last : null)
        const red = r ? { id: r.redPlayer, name: r.redName } : t.seats[0] ? { id: t.seats[0].playerId, name: t.seats[0].name } : null
        const black = r ? { id: r.blackPlayer, name: r.blackName } : t.seats[1] ? { id: t.seats[1].playerId, name: t.seats[1].name } : null
        return (
          <button
            key={t.id}
            type="button"
            role="tab"
            aria-selected={current === t.id}
            className={`cu-tablecard${current === t.id ? ' on' : ''}${t.round ? ' is-live' : ''}${just ? ' just' : ''}`}
            onClick={() => onPick(t.id)}
          >
            <span className="cu-tc-top">
              <b>{t.round ? `#${t.round.gn}` : `Bàn ${t.id}`}</b>
              <span className={`cu-dot ${PHASES[t.phase]?.cls ?? 'wait'}`} />
              <small>{PHASES[t.phase]?.name ?? t.phase}</small>
            </span>
            <span className="cu-tc-vs">
              <span className="cu-tc-ava red">{red ? <img src={avatarOf(red.id)} alt="" draggable={false} /> : <i />}</span>
              <em>VS</em>
              <span className="cu-tc-ava black">{black ? <img src={avatarOf(black.id)} alt="" draggable={false} /> : <i />}</span>
            </span>
            <span className="cu-tc-names">
              <span>{red?.name ?? '—'}</span>
              <span>{black?.name ?? 'chờ…'}</span>
            </span>
            <span className="cu-tc-meta">
              {compact(t.stake)} · {t.minutes}'{t.round ? ` · nước ${t.round.ply}` : ''}
              {just && t.last ? ` · ${t.last.status === 4 ? 'đã huỷ' : t.last.winner ? `${sideName(t.last.winner)} thắng` : 'hoà'}` : ''}
            </span>
            {t.round && t.round.rigging.length > 0 ? <LeverChips levers={t.round.rigging.map((g) => g.lever)} /> : null}
          </button>
        )
      })}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The order composer and the void's confirmation (dialogs)
// ---------------------------------------------------------------------------------------------------------------------------------

function Modal({ title, kicker, onClose, children, wide }: { title: string; kicker?: string; onClose: () => void; children: ReactNode; wide?: boolean }): ReactNode {
  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])
  return (
    <div className="cu-modal-back" role="presentation" onClick={onClose}>
      <div className={`cu-modal${wide ? ' wide' : ''}`} role="dialog" aria-modal="true" aria-label={title} onClick={(e) => e.stopPropagation()}>
        <div className="cu-modal-head">
          <div>
            {kicker ? <span className="cu-kicker">{kicker}</span> : null}
            <h2>{title}</h2>
          </div>
          <button type="button" className="cu-x" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </div>
        {children}
      </div>
    </div>
  )
}

function OrderComposer({ table, busy, onOrder, onClose }: { table: CoUpTableRow; busy: boolean; onOrder: (o: OrderInput) => void; onClose: () => void }): ReactNode {
  const [kind, setKind] = useState(1)
  const [player, setPlayer] = useState<number | null>(table.seats[0]?.playerId ?? null)
  const [digits, setDigits] = useState(STANDARD)
  const [picked, setPicked] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const valid = validArrangement(digits)
  const red = valid ? strengthOf(digits, 1) : 0
  const black = valid ? strengthOf(digits, 2) : 0

  function pick(square: number): void {
    if (picked === null) {
      setPicked(square)
      return
    }
    const a = HIDDEN_ORDER.indexOf(picked)
    const b = HIDDEN_ORDER.indexOf(square)
    if (a >= 0 && b >= 0 && a !== b && a < 15 === b < 15) {
      const d = digits.split('')
      ;[d[a], d[b]] = [d[b], d[a]]
      setDigits(d.join(''))
    }
    setPicked(null)
  }

  const counts = (side: 1 | 2): ReactNode => {
    const part = side === 1 ? digits.slice(0, 15) : digits.slice(15)
    return (
      <div className={`cu-set ${side === 1 ? 'red' : 'black'}`}>
        {SET.map(([k, want]) => {
          const n = part.split(String(k)).length - 1
          return (
            <span key={k} className={n === want ? '' : 'bad'} title={`${KIND_NAMES[k]}: ${n}/${want}`}>
              <img src={pieceArt(side === 1, k)} alt={KIND_NAMES[k]} draggable={false} />
              <b>{n}</b>
            </span>
          )
        })}
      </div>
    )
  }

  return (
    <div className="cu-order">
      <div className="cu-seg" role="radiogroup" aria-label="Loại lệnh">
        {[1, 2, 3].map((k) => (
          <button key={k} type="button" role="radio" aria-checked={kind === k} className={kind === k ? 'on' : ''} onClick={() => setKind(k)}>
            {k === 3 ? 'Nguyên văn (cả bàn)' : ORDER_KINDS[k]}
          </button>
        ))}
      </div>
      {kind !== 3 ? (
        <div className="cu-order-who">
          <span className="cu-dim">Ván kế của người:</span>
          <div className="cu-order-pills">
            {table.seats.map((s) => (
              <button key={s.playerId} type="button" className={`cu-pill${player === s.playerId ? ' on' : ''}`} onClick={() => setPlayer(s.playerId)}>
                <img src={avatarOf(s.playerId)} alt="" draggable={false} />
                <span>{s.name}</span>
                <Tag label={s.label} />
              </button>
            ))}
          </div>
          <p className="cu-hint">
            Lúc ván kế của người này mở (ở bàn nào cũng được), server rút 64 thế xếp và giữ thế <b>{kind === 1 ? 'mạnh' : 'yếu'} nhất</b> cho bên của họ:
            quân giá trị cao {kind === 1 ? 'nằm' : 'không nằm'} ở các ô hay được đi sớm (ô Pháo, Xe, Mã). Không có "thắng chắc" — vẫn là cờ.
          </p>
        </div>
      ) : (
        <div className="cu-order-exact">
          <div className="cu-order-board">
            <Board view={arrangementView(digits)} truth picked={picked} onPick={pick} size="md" />
          </div>
          <div className="cu-order-panel">
            <p className="cu-hint">
              Ván kế của <b>bàn #{table.id}</b> mở với đúng thế xếp này. Bấm hai quân úp <b>cùng màu</b> để đổi chỗ; quân hiện đúng loại thật, ô gốc quyết
              định quân đi như gì lúc còn úp.
            </p>
            {valid ? <EdgeBar red={red} black={black} label="Sức thế xếp đang soạn" /> : null}
            {counts(2)}
            {counts(1)}
            <div className="cu-presets">
              <button type="button" className="btn sm" onClick={() => setDigits(STANDARD)}>
                Như cờ tướng
              </button>
              <button type="button" className="btn sm" onClick={() => setDigits(shuffled(digits))}>
                Xáo ngẫu nhiên
              </button>
              <button type="button" className="btn sm" onClick={() => setDigits(extremeFor(1, true) + extremeFor(2, false))}>
                Đỏ trội nhất
              </button>
              <button type="button" className="btn sm" onClick={() => setDigits(extremeFor(1, false) + extremeFor(2, true))}>
                Đen trội nhất
              </button>
            </div>
            <label className="cu-field">
              <span>30 chữ số (15 Đỏ rồi 15 Đen)</span>
              <input className="cu-digits" value={digits} maxLength={30} spellCheck={false} aria-label="30 chữ số thế xếp" onChange={(e) => setDigits(e.target.value.trim())} />
            </label>
            {valid ? null : <span className="cu-bad">Mỗi bên phải đủ 5 Tốt và 2 mỗi loại khác</span>}
          </div>
        </div>
      )}
      <div className="cu-order-foot">
        <input className="cu-note" value={note} maxLength={500} placeholder="Ghi chú (không bắt buộc)" onChange={(e) => setNote(e.target.value)} />
        <button type="button" className="btn sm" onClick={onClose}>
          Đóng
        </button>
        <button
          type="button"
          className="btn primary sm"
          disabled={busy || (kind === 3 ? !valid : player === null)}
          onClick={() =>
            onOrder({
              kind,
              playerId: kind === 3 ? null : player,
              tableId: kind === 3 ? table.id : null,
              arrangement: kind === 3 ? digits : null,
              note: note.trim() === '' ? null : note.trim(),
            })
          }
        >
          Đặt lệnh
        </button>
      </div>
    </div>
  )
}

function VoidConfirm({ round, busy, onYes, onClose }: { round: CoUpRoundBody; busy: boolean; onYes: () => void; onClose: () => void }): ReactNode {
  return (
    <Modal title={`Huỷ – hoàn ván #${round.gn}?`} kicker="Ván đang chơi" onClose={onClose}>
      <div className="cu-confirm">
        <div className="cu-confirm-who">
          <Who id={round.redPlayer} name={round.redName} username={round.redUsername} label={round.redLabel} side={1} />
          <Who id={round.blackPlayer} name={round.blackName} username={round.blackUsername} label={round.blackLabel} side={2} />
        </div>
        <p>
          Ván dừng ngay, không ai thắng. Mỗi người nhận lại đủ <b>{fmt(10 * round.stake)}</b> đã ký quỹ (một giao dịch hoàn). Người lái bàn làm việc này
          trong vài trăm mili giây; nếu ván kịp kết thúc trước thì đơn ghi "Không huỷ được".
        </p>
        <div className="cu-confirm-foot">
          <button type="button" className="btn sm" onClick={onClose}>
            Thôi
          </button>
          <button type="button" className="btn danger sm" disabled={busy} onClick={onYes}>
            Huỷ – hoàn
          </button>
        </div>
      </div>
    </Modal>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The levers: the bias by label and the bots
// ---------------------------------------------------------------------------------------------------------------------------------

function BiasCard({ bias, busy, onSave }: { bias: api.CoUpBias | null; busy: boolean; onSave: (b: api.CoUpBiasInput) => void }): ReactNode {
  const [draft, setDraft] = useState<api.CoUpBiasInput | null>(null)
  const value: api.CoUpBiasInput = draft ?? (bias ? { ...bias } : { biasPercent: 0, rankTest: 3, rankBot: 2, rankVip: 0, rankOther: 0 })
  const set = (k: keyof api.CoUpBiasInput, v: number): void => setDraft({ ...value, [k]: v })
  const rows = [
    ['rankTest', 'TEST', 'test'],
    ['rankBot', 'BOT', 'bot'],
    ['rankVip', 'VIP', 'vip'],
    ['rankOther', 'Còn lại', 'user'],
  ] as const
  const order = [...rows].sort((a, b) => value[b[0]] - value[a[0]])
  const preview = order.map((r, i) => `${r[1]}${i < order.length - 1 ? (value[r[0]] > value[order[i + 1][0]] ? ' > ' : ' = ') : ''}`).join('')
  return (
    <section className="cu-card cu-lever-card reveal d2">
      <Title kicker="Thế xếp lúc mở ván" aside={bias ? <span className="cu-dim">{bias.updatedBy} · {timeText(bias.updatedAt)}</span> : null}>
        Bias theo nhãn
      </Title>
      <div className="cu-big-slider">
        <b className={value.biasPercent > 0 ? 'on' : ''}>{value.biasPercent}%</b>
        <span>số ván hai người khác hạng được bias</span>
        <input
          type="range"
          min={0}
          max={100}
          value={value.biasPercent}
          style={vars({ '--p': `${value.biasPercent}%` })}
          aria-label="Phần trăm ván được bias"
          onChange={(e) => set('biasPercent', Number(e.target.value))}
        />
      </div>
      <div className="cu-ranks">
        {rows.map(([k, name, cls]) => (
          <div key={k} className="cu-rank-row">
            <span className={`cu-tag ${cls}`}>{name}</span>
            <div className="cu-rank-steps" role="radiogroup" aria-label={`Hạng của ${name}`}>
              {[0, 1, 2, 3, 4].map((r) => (
                <button key={r} type="button" role="radio" aria-checked={value[k] === r} className={value[k] === r ? 'on' : ''} onClick={() => set(k, r)}>
                  {r}
                </button>
              ))}
            </div>
          </div>
        ))}
      </div>
      <p className="cu-hint">
        Thứ tự: <b>{preview}</b>. Bên hạng cao hơn được thế mạnh nhất trong 64 thế rút; hai bên cùng hạng thì không bias.
      </p>
      <div className="cu-card-foot">
        {draft ? (
          <button type="button" className="btn sm" onClick={() => setDraft(null)}>
            Bỏ thay đổi
          </button>
        ) : null}
        <button type="button" className="btn primary sm" disabled={busy || draft === null} onClick={() => (onSave(value), setDraft(null))}>
          Lưu bias
        </button>
      </div>
    </section>
  )
}

function BotsCard({ bots, busy, onSave }: { bots: api.CoUpBots | null; busy: boolean; onSave: (b: api.CoUpBotsInput) => void }): ReactNode {
  const [draft, setDraft] = useState<api.CoUpBotsInput | null>(null)
  const base: api.CoUpBotsInput = bots
    ? { ...bots }
    : { enabled: false, skill: 2, joinMinMs: 3000, joinMaxMs: 10000, roundsMin: 1, roundsMax: 5, rematchPercent: 70, stakeMax: null, givePercent: 0 }
  const value = draft ?? base
  const set = <K extends keyof api.CoUpBotsInput>(k: K, v: api.CoUpBotsInput[K]): void => setDraft({ ...value, [k]: v })
  return (
    <section className="cu-card cu-lever-card reveal d2">
      <Title
        kicker="Bot ngồi vào bàn người chờ"
        aside={
          <label className={`cu-switch${value.enabled ? ' on' : ''}`}>
            <input type="checkbox" checked={value.enabled} onChange={(e) => set('enabled', e.target.checked)} />
            <i aria-hidden="true" />
            {value.enabled ? 'Đang bật' : 'Đang tắt'}
          </label>
        }
      >
        Bot Cờ Úp
      </Title>
      <div className="cu-skills" role="radiogroup" aria-label="Sức chơi">
        {SKILLS.map((s) => (
          <button
            key={s.skill}
            type="button"
            role="radio"
            aria-checked={value.skill === s.skill}
            className={`cu-skill${value.skill === s.skill ? ' on' : ''}${s.skill === 4 ? ' super' : ''}`}
            onClick={() => set('skill', s.skill)}
          >
            <img src={pieceArt(s.skill !== 4, s.piece)} alt="" draggable={false} />
            <b>{s.name}</b>
            <span>{s.note}</span>
          </button>
        ))}
      </div>
      <div className="cu-big-slider give">
        <b className={value.givePercent > 0 ? 'on' : ''}>{value.givePercent}%</b>
        <span>ván bot – người bot nhả (chơi để thua, nước vẫn tự nhiên)</span>
        <input
          type="range"
          min={0}
          max={100}
          value={value.givePercent}
          style={vars({ '--p': `${value.givePercent}%` })}
          aria-label="Phần trăm ván bot nhả"
          onChange={(e) => set('givePercent', Number(e.target.value))}
        />
      </div>
      <div className="cu-grid">
        <label>
          <span>Vào bàn sau (giây)</span>
          <span className="cu-pair">
            <input type="number" min={0} max={600} value={value.joinMinMs / 1000} onChange={(e) => set('joinMinMs', Math.round(Number(e.target.value) * 1000))} />
            <i>–</i>
            <input type="number" min={0} max={600} value={value.joinMaxMs / 1000} onChange={(e) => set('joinMaxMs', Math.round(Number(e.target.value) * 1000))} />
          </span>
        </label>
        <label>
          <span>Số ván rồi rời</span>
          <span className="cu-pair">
            <input type="number" min={1} max={100} value={value.roundsMin} onChange={(e) => set('roundsMin', Number(e.target.value))} />
            <i>–</i>
            <input type="number" min={1} max={100} value={value.roundsMax} onChange={(e) => set('roundsMax', Number(e.target.value))} />
          </span>
        </label>
        <label>
          <span>Tái đấu (%)</span>
          <input type="number" min={0} max={100} value={value.rematchPercent} onChange={(e) => set('rematchPercent', Number(e.target.value))} />
        </label>
        <label>
          <span>Trần mức cược</span>
          <input
            type="number"
            min={1000}
            placeholder="không giới hạn"
            value={value.stakeMax ?? ''}
            onChange={(e) => set('stakeMax', e.target.value === '' ? null : Number(e.target.value))}
          />
        </label>
      </div>
      <div className="cu-card-foot">
        {bots ? <span className="cu-dim">đổi lúc {timeText(bots.changedAt)}</span> : null}
        {draft ? (
          <button type="button" className="btn sm" onClick={() => setDraft(null)}>
            Bỏ thay đổi
          </button>
        ) : null}
        <button type="button" className="btn primary sm" disabled={busy || draft === null} onClick={() => (onSave(value), setDraft(null))}>
          Lưu cài đặt bot
        </button>
      </div>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The orders and the voids
// ---------------------------------------------------------------------------------------------------------------------------------

function OrdersCard({ orders, voids, busy, onCancel, onRound }: { orders: api.CoUpOrderRow[]; voids: api.CoUpVoidRow[]; busy: boolean; onCancel: (id: number) => void; onRound: (id: number) => void }): ReactNode {
  const waiting = orders.filter((o) => o.status === 1).length
  return (
    <section className="cu-card reveal d2">
      <Title kicker="Thế xếp ván kế · huỷ – hoàn" aside={<span className="cu-dim">{waiting > 0 ? `${waiting} lệnh đang chờ` : '30 lệnh gần nhất'}</span>}>
        Lệnh của admin
      </Title>
      {orders.length === 0 ? <p className="cu-empty">Chưa có lệnh nào.</p> : null}
      <ul className="cu-orders">
        {orders.map((o) => {
          const won = o.side && o.winner ? o.winner === o.side : null
          return (
            <li key={o.id} className={`s${o.status}`}>
              <span className={`cu-lever ${LEVERS[o.kind + 1]?.cls ?? ''}`}>{ORDER_KINDS[o.kind]}</span>
              <div className="cu-orders-who">
                {o.kind === 3 ? (
                  <b>Bàn #{o.tableId}</b>
                ) : (
                  <Who id={o.playerId ?? 0} name={o.name ?? `#${o.playerId}`} username={o.username} label={o.label ?? 1} />
                )}
              </div>
              <div className="cu-orders-state">
                <span className={`cu-status s${o.status}`}>{ORDER_STATUS[o.status]}</span>
                {o.gn && o.roundId ? (
                  <button type="button" className="cu-link" onClick={() => onRound(o.roundId!)}>
                    ván #{o.gn}
                  </button>
                ) : null}
                {won !== null ? <ResultMark won={won} /> : o.roundStatus === 3 && o.winner === null && o.gn ? <ResultMark won={null} draw /> : null}
              </div>
              <span className="cu-orders-by">
                {o.createdBy} · {timeText(o.createdAt)}
                {o.note ? ` · ${o.note}` : ''}
              </span>
              {o.status === 1 ? (
                <button type="button" className="btn sm" disabled={busy} onClick={() => onCancel(o.id)}>
                  Huỷ lệnh
                </button>
              ) : (
                <span />
              )}
            </li>
          )
        })}
      </ul>
      {voids.length > 0 ? (
        <>
          <h3 className="cu-h3">Đơn huỷ – hoàn</h3>
          <ul className="cu-voids">
            {voids.map((v) => (
              <li key={v.id}>
                <span className={`cu-status v${v.status}`}>{VOID_STATUS[v.status]}</span>
                <button type="button" className="cu-link" onClick={() => onRound(v.roundId)}>
                  ván id {v.roundId}
                </button>
                <span className="cu-dim">
                  {v.createdBy} · {timeText(v.createdAt)}
                  {v.reason ? ` · ${v.reason === 'settled before the void' ? 'ván đã quyết toán trước' : v.reason}` : ''}
                </span>
              </li>
            ))}
          </ul>
        </>
      ) : null}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The day
// ---------------------------------------------------------------------------------------------------------------------------------

type CurvePoint = CoUpDay['rounds'][number] & { rakeSum: number; peopleSum: number }

function DayCurve({ rounds }: { rounds: CoUpDay['rounds'] }): ReactNode {
  const [hover, setHover] = useState<number | null>(null)
  const svg = useRef<SVGSVGElement>(null)
  const [box, width] = useWidth(760)
  const series = useMemo<CurvePoint[]>(() => {
    let rake = 0
    let people = 0
    return rounds.map((r) => {
      rake += r.rake
      people += r.peopleNet
      return { ...r, rakeSum: rake, peopleSum: people }
    })
  }, [rounds])

  if (series.length < 2) {
    return <p className="cu-empty">Cần ít nhất hai ván đã kết thúc trong ngày để vẽ đường.</p>
  }

  const W = Math.max(300, width)
  const H = 230
  const L = 62
  const R = 84
  const T = 14
  const B = 26
  const values = series.flatMap((p) => [p.rakeSum, p.peopleSum])
  const lo = Math.min(0, ...values)
  const hi = Math.max(0, ...values)
  const step = niceStep(hi - lo || 1, 4)
  const bottom = Math.floor(lo / step) * step
  const top = Math.ceil(hi / step) * step || step
  const x = (i: number): number => L + (i / (series.length - 1)) * (W - L - R)
  const y = (v: number): number => H - B - ((v - bottom) / (top - bottom)) * (H - T - B)
  const ticks: number[] = []
  for (let v = bottom; v <= top + step / 2; v += step) ticks.push(v)
  const path = (pick: (p: CurvePoint) => number): string => series.map((p, i) => `${i === 0 ? 'M' : 'L'}${x(i).toFixed(1)},${y(pick(p)).toFixed(1)}`).join('')
  const rakeLine = path((p) => p.rakeSum)
  const peopleLine = path((p) => p.peopleSum)
  const area = `${rakeLine}L${x(series.length - 1).toFixed(1)},${y(0).toFixed(1)}L${x(0).toFixed(1)},${y(0).toFixed(1)}Z`
  const last = series[series.length - 1]
  const shown = hover !== null ? series[hover] : null

  function pick(e: ReactPointerEvent<SVGSVGElement>): void {
    const r = svg.current?.getBoundingClientRect()
    if (!r) return
    const px = ((e.clientX - r.left) / r.width) * W
    setHover(clamp(Math.round(((px - L) / (W - L - R)) * (series.length - 1)), 0, series.length - 1))
  }
  function keys(e: ReactKeyboardEvent<SVGSVGElement>): void {
    if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
      e.preventDefault()
      const d = e.key === 'ArrowLeft' ? -1 : 1
      setHover((h) => clamp((h ?? series.length - 1) + d, 0, series.length - 1))
    }
  }

  return (
    <div ref={box} className="cu-curve">
      <svg
        ref={svg}
        width={W}
        height={H}
        viewBox={`0 0 ${W} ${H}`}
        role="img"
        tabIndex={0}
        aria-label={`Phế nhà cái cộng dồn ${signed(last.rakeSum)}, người thật cộng dồn ${signed(last.peopleSum)} qua ${series.length} ván`}
        onPointerMove={pick}
        onPointerLeave={() => setHover(null)}
        onFocus={() => setHover(series.length - 1)}
        onBlur={() => setHover(null)}
        onKeyDown={keys}
      >
        {ticks.map((v) => (
          <g key={v}>
            <line className={v === 0 ? 'cu-baseline' : 'cu-grid-line'} x1={L} x2={W - R} y1={y(v)} y2={y(v)} />
            <text className="cu-axis" x={L - 8} y={y(v) + 4} textAnchor="end">
              {compact(v)}
            </text>
          </g>
        ))}
        <path d={area} className="cu-curve-wash" />
        <path d={peopleLine} className="cu-curve-people" pathLength={1} />
        <path d={rakeLine} className="cu-curve-rake" pathLength={1} />
        <circle cx={x(series.length - 1)} cy={y(last.rakeSum)} r="4.5" className="cu-curve-dot rake" />
        <circle cx={x(series.length - 1)} cy={y(last.peopleSum)} r="4" className="cu-curve-dot people" />
        <text className="cu-curve-end rake" x={x(series.length - 1) + 10} y={y(last.rakeSum) + 4}>
          {compactSigned(last.rakeSum)}
        </text>
        <text className="cu-curve-end people" x={x(series.length - 1) + 10} y={y(last.peopleSum) + 4}>
          {compactSigned(last.peopleSum)}
        </text>
        {hover !== null && shown ? (
          <g>
            <line className="cu-crosshair" x1={x(hover)} x2={x(hover)} y1={T} y2={H - B} />
            <circle cx={x(hover)} cy={y(shown.rakeSum)} r="4.5" className="cu-curve-dot rake" />
            <circle cx={x(hover)} cy={y(shown.peopleSum)} r="4" className="cu-curve-dot people" />
          </g>
        ) : null}
        <text className="cu-axis" x={L} y={H - 7}>
          #{series[0].gn}
        </text>
        <text className="cu-axis" x={W - R} y={H - 7} textAnchor="end">
          #{last.gn}
        </text>
      </svg>
      <div className="cu-legend">
        <span className="rake">Phế nhà cái cộng dồn</span>
        <span className="people">Người thật lãi / lỗ cộng dồn</span>
      </div>
      {shown && hover !== null ? (
        <div className="cu-tip" style={vars({ left: `${clamp((x(hover) / W) * 100, 18, 82)}%` })}>
          <b>Ván #{shown.gn}</b>
          <span>
            phế {fmt(shown.rake)} · cộng dồn {fmt(shown.rakeSum)}
          </span>
          <span>
            người thật {signed(shown.peopleNet)} · cộng dồn {signed(shown.peopleSum)}
          </span>
          <span>
            {shown.status === 4 ? 'huỷ, hoàn tiền' : shown.winner === null ? 'hoà' : `${sideName(shown.winner)} thắng · ${REASONS[shown.reason ?? 0] ?? ''}`}
            {shown.levers.length > 0 ? ` · ${shown.levers.map((l) => LEVERS[l.lever]?.name).join(', ')}` : ''}
          </span>
        </div>
      ) : null}
    </div>
  )
}

function Outcomes({ totals }: { totals: CoUpDay['totals'] }): ReactNode {
  const parts = [
    { key: 'red', name: 'Đỏ thắng', value: totals.redWins },
    { key: 'black', name: 'Đen thắng', value: totals.blackWins },
    { key: 'draw', name: 'Hoà', value: totals.draws },
    { key: 'void', name: 'Huỷ – hoàn', value: totals.voided },
  ]
  const total = Math.max(1, parts.reduce((s, p) => s + p.value, 0))
  const c = 2 * Math.PI * 40
  let at = 0
  return (
    <div className="cu-donut-wrap">
      <svg className="cu-donut" viewBox="0 0 100 100" role="img" aria-label="Kết cục các ván hôm nay">
        <circle cx="50" cy="50" r="40" className="cu-donut-track" />
        {parts.map((p) => {
          const len = (p.value / total) * c
          const el = <circle key={p.key} cx="50" cy="50" r="40" className={`cu-donut-part ${p.key}`} strokeDasharray={`${len} ${c - len}`} strokeDashoffset={-at} />
          at += len
          return el
        })}
        <text x="50" y="48" textAnchor="middle" className="cu-donut-num">
          {totals.rounds}
        </text>
        <text x="50" y="62" textAnchor="middle" className="cu-donut-word">
          ván
        </text>
      </svg>
      <ul className="cu-donut-legend">
        {parts.map((p) => (
          <li key={p.key} className={p.key}>
            <i />
            {p.name} <b>{p.value}</b>
            <span className="cu-dim"> · {Math.round((p.value / total) * 100)}%</span>
          </li>
        ))}
      </ul>
    </div>
  )
}

function ReasonBars({ reasons, settled }: { reasons: CoUpDay['reasons']; settled: number }): ReactNode {
  const rows = [...reasons].sort((a, b) => b.count - a.count || a.reason - b.reason)
  const most = Math.max(1, ...rows.map((r) => r.count))
  if (rows.length === 0) return <p className="cu-empty">Chưa có ván nào kết thúc hôm nay.</p>
  return (
    <ul className="cu-bars">
      {rows.map((r) => (
        <li key={r.reason} className={`r${r.reason}`}>
          <span className="cu-bar-name">{REASONS[r.reason] ?? `Lý do ${r.reason}`}</span>
          <span className="cu-bar-track">
            <i style={vars({ '--w': `${(r.count / most) * 100}%` })} />
          </span>
          <b>{r.count}</b>
          <span className="cu-dim">{settled > 0 ? `${Math.round((r.count / settled) * 100)}%` : ''}</span>
        </li>
      ))}
    </ul>
  )
}

// What the levers did today: of the rounds a lever played on, how often its side came out as it was meant to.
function LeverResults({ rounds }: { rounds: CoUpDay['rounds'] }): ReactNode {
  const rows = [1, 2, 3, 4, 5].map((lever) => {
    const played = rounds.filter((r) => r.status === 3 && r.levers.some((l) => l.lever === lever))
    const meant = played.filter((r) => {
      const l = r.levers.find((x) => x.lever === lever)
      if (!l || l.side === null || r.winner === null) return false
      // Bias and strong are for their side; weak and give are against it (the weak player, the giving bot should lose).
      return lever === 1 || lever === 2 ? r.winner === l.side : r.winner !== l.side
    }).length
    const draws = played.filter((r) => r.winner === null).length
    return { lever, played: played.length, meant, draws }
  })
  return (
    <div className="cu-lever-results">
      {rows.map((r) => (
        <div key={r.lever} className={`cu-lr ${LEVERS[r.lever].cls}`}>
          <span className={`cu-lever ${LEVERS[r.lever].cls}`}>{LEVERS[r.lever].name}</span>
          <b>{r.played}</b>
          <small>ván</small>
          {r.lever === 4 ? (
            <em>soạn tay</em>
          ) : (
            <em>
              {r.played > 0 ? `${Math.round((r.meant / r.played) * 100)}%` : '—'}{' '}
              {r.lever === 1 || r.lever === 2 ? 'bên được giúp thắng' : r.lever === 3 ? 'người bị yếu thua' : 'bot thua'}
              {r.draws > 0 ? ` · ${r.draws} hoà` : ''}
            </em>
          )}
        </div>
      ))}
    </div>
  )
}

type PlayerSort = 'net' | 'rounds' | 'wins' | 'rake'

function PlayersToday({ players }: { players: CoUpDay['players'] }): ReactNode {
  const [sort, setSort] = useState<PlayerSort>('net')
  const [desc, setDesc] = useState(true)
  const rows = useMemo(() => {
    const key = (p: CoUpDay['players'][number]): number => (sort === 'net' ? p.net : sort === 'rounds' ? p.rounds : sort === 'wins' ? p.wins : p.rake)
    return [...players].sort((a, b) => (desc ? key(b) - key(a) : key(a) - key(b)) || a.id - b.id)
  }, [players, sort, desc])

  function head(k: PlayerSort, text: string): ReactNode {
    const on = sort === k
    return (
      <th className="num" aria-sort={on ? (desc ? 'descending' : 'ascending') : 'none'}>
        <button
          type="button"
          className={`cu-sort${on ? ' on' : ''}`}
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
    <div className="cu-tablewrap">
      <table className="cu-table">
        <thead>
          <tr>
            <th className="rank">#</th>
            <th>Người chơi</th>
            {head('rounds', 'Ván')}
            {head('wins', 'Thắng · thua · hoà')}
            <th className="num">Cầm Đỏ</th>
            {head('rake', 'Phế đã trả')}
            {head('net', 'Lãi / lỗ')}
          </tr>
        </thead>
        <tbody>
          {rows.map((p, i) => (
            <tr key={p.id}>
              <td className="rank">{i < 3 ? <span className={`cu-medal m${i + 1}`}>{i + 1}</span> : i + 1}</td>
              <td>
                <Who id={p.id} name={p.name} username={p.username} label={p.label} />
              </td>
              <td className="num">{fmt(p.rounds)}</td>
              <td className="num">
                <span className="cu-wins">{p.wins}</span> · {p.losses} · {p.draws}
                <div className="cu-sub">{p.rounds > 0 ? `thắng ${Math.round((p.wins / p.rounds) * 100)}%` : ''}</div>
              </td>
              <td className="num">{p.red}</td>
              <td className="num">{fmt(p.rake)}</td>
              <td className="num">
                <Net value={p.net} />
              </td>
            </tr>
          ))}
          {rows.length === 0 ? (
            <tr>
              <td colSpan={7} className="cu-empty-row">
                Hôm nay chưa có ván nào đã kết thúc.
              </td>
            </tr>
          ) : null}
        </tbody>
      </table>
    </div>
  )
}

function DaySection({ day, fallback }: { day: CoUpDay | null; fallback: CoUpBoard['day'] }): ReactNode {
  const totals = day?.totals
  const money = day?.money
  const settled = totals ? totals.rounds - totals.voided : 0
  const rake = useTween(money?.rake ?? fallback?.rake ?? 0)
  return (
    <section className="cu-card reveal d3">
      <Title kicker="Ngày nghiệp vụ · từ 00:00 (giờ Việt Nam)" aside={day ? <span className="cu-dim">từ {new Date(day.since).toLocaleString('vi-VN')}</span> : null}>
        Hôm nay
      </Title>
      <div className="cu-day-kpis">
        <div>
          <span>Ván đã kết thúc</span>
          <b>{totals?.rounds ?? fallback?.rounds ?? 0}</b>
          <small>{totals ? `${totals.tables} bàn · ${money?.people ?? 0} người · ${money?.bots ?? 0} bot` : ''}</small>
        </div>
        <div>
          <span>Đỏ · Đen · Hoà · Huỷ</span>
          <b>{totals ? `${totals.redWins} · ${totals.blackWins} · ${totals.draws} · ${totals.voided}` : `${fallback?.wins ?? 0} · ${fallback?.draws ?? 0} · ${fallback?.voided ?? 0}`}</b>
        </div>
        <div className="gold">
          <span>Phế nhà cái</span>
          <b>{fmt(rake)}</b>
          <small>{money ? `trên ${compact(money.moved)} đã chuyển` : ''}</small>
        </div>
        <div>
          <span>Ròng người thật</span>
          <b>
            <Net value={money?.peopleNet ?? fallback?.peopleNet ?? 0} tween />
          </b>
        </div>
        <div>
          <span>Ròng bot</span>
          <b>
            <Net value={money?.botsNet ?? fallback?.botsNet ?? 0} tween />
          </b>
        </div>
        <div>
          <span>Can thiệp · nhả</span>
          <b>
            {totals?.steered ?? fallback?.steered ?? 0} · {totals?.given ?? fallback?.given ?? 0}
          </b>
        </div>
        <div>
          <span>Một ván trung bình</span>
          <b>{settled > 0 && totals ? `${Math.round(totals.plies / settled)} nước` : '—'}</b>
          <small>{settled > 0 && totals ? minutesText(totals.playedMs / settled) : ''}</small>
        </div>
        <div>
          <span>Tiền bàn · ăn quân · chiếu</span>
          <b className="cu-small-b">{money ? `${compact(money.tableMoney)} · ${compact(money.captureMoney)} · ${compact(money.checkMoney)}` : '—'}</b>
        </div>
      </div>
      {day ? (
        <>
          <div className="cu-day-grid">
            <div className="cu-day-curve">
              <h3 className="cu-h3">Nhà cái và người thật qua từng ván</h3>
              <DayCurve rounds={day.rounds} />
            </div>
            <div className="cu-day-side">
              <h3 className="cu-h3">Kết cục</h3>
              {totals ? <Outcomes totals={totals} /> : null}
              <h3 className="cu-h3">Ván kết thúc vì</h3>
              <ReasonBars reasons={day.reasons} settled={settled} />
            </div>
          </div>
          <h3 className="cu-h3">Cần gạt hôm nay đã làm gì</h3>
          <LeverResults rounds={day.rounds} />
          <h3 className="cu-h3">Người chơi hôm nay</h3>
          <PlayersToday players={day.players} />
        </>
      ) : (
        <p className="cu-empty">Đang đọc ngày nghiệp vụ…</p>
      )}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The history and one round replayed
// ---------------------------------------------------------------------------------------------------------------------------------

// Rows the history shows at a time (the board carries sixty).
const HISTORY_PAGE = 12

function HistoryCard({ history, onRound }: { history: api.CoUpHistoryRow[]; onRound: (id: number) => void }): ReactNode {
  const [filter, setFilter] = useState<HistoryFilter>('all')
  const [count, setCount] = useState(HISTORY_PAGE)
  const matching = history.filter((h) =>
    filter === 'all'
      ? true
      : filter === 'people'
        ? h.redKind !== 2 || h.blackKind !== 2
        : filter === 'steered'
          ? h.levers.some((l) => l <= 4)
          : filter === 'given'
            ? h.levers.includes(5)
            : h.status === 4,
  )
  const shown = matching.slice(0, count)
  const resultOf = (h: api.CoUpHistoryRow, side: number): ReactNode =>
    h.status === 4 ? null : h.winner === null ? <ResultMark won={null} draw /> : <ResultMark won={h.winner === side} />
  return (
    <section className="cu-card reveal d3">
      <Title
        kicker="60 ván gần nhất"
        aside={
          <span className="cu-seg" role="radiogroup" aria-label="Lọc">
            {HISTORY_FILTERS.map(([f, name]) => (
              <button key={f} type="button" role="radio" aria-checked={filter === f} className={filter === f ? 'on' : ''} onClick={() => (setFilter(f), setCount(HISTORY_PAGE))}>
                {name}
              </button>
            ))}
          </span>
        }
      >
        Lịch sử ván
      </Title>
      {shown.length === 0 ? <p className="cu-empty">Không có ván nào.</p> : null}
      <div className="cu-tablewrap">
        <table className="cu-table cu-history">
          <thead>
            <tr>
              <th>Ván</th>
              <th>Đỏ</th>
              <th>Đen</th>
              <th>Kết quả</th>
              <th className="num">Tiền</th>
              <th>Cần gạt</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((h) => (
              <tr key={h.id} className="click" onClick={() => onRound(h.id)}>
                <td>
                  <button type="button" className="cu-link" onClick={() => onRound(h.id)}>
                    #{h.gn}
                  </button>
                  <div className="cu-sub">
                    {timeText(h.endedAt)} · bàn {h.tableId}
                  </div>
                </td>
                <td>
                  <Who id={h.redPlayer} name={h.redName} username={h.redUsername} label={h.redLabel} side={1} mark={resultOf(h, 1)} />
                </td>
                <td>
                  <Who id={h.blackPlayer} name={h.blackName} username={h.blackUsername} label={h.blackLabel} side={2} mark={resultOf(h, 2)} />
                </td>
                <td>
                  {h.status === 4 ? (
                    <span className="cu-badge void">Huỷ – hoàn</span>
                  ) : (
                    <span className={`cu-badge ${h.winner === 1 ? 'red' : h.winner === 2 ? 'black' : 'draw'}`}>
                      {h.winner ? `${sideName(h.winner)} thắng` : 'Hoà'}
                    </span>
                  )}
                  <div className="cu-sub">
                    {h.reason ? REASONS[h.reason] : ''} · {h.ply} nước · {minutesText(new Date(h.endedAt).getTime() - new Date(h.startedAt).getTime())}
                  </div>
                </td>
                <td className="num">
                  {h.amount ? compact(h.amount) : '—'}
                  <div className="cu-sub">
                    {compact(h.stake)} · {h.minutes}'{h.rake ? ` · phế ${compact(h.rake)}` : ''}
                  </div>
                </td>
                <td>
                  <LeverChips levers={h.levers} empty />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {matching.length > HISTORY_PAGE ? (
        <div className="cu-more">
          <span className="cu-dim">
            {shown.length}/{matching.length} ván
          </span>
          {shown.length < matching.length ? (
            <button type="button" className="btn sm" onClick={() => setCount((c) => c + HISTORY_PAGE)}>
              Xem thêm {Math.min(HISTORY_PAGE, matching.length - shown.length)} ván
            </button>
          ) : (
            <button type="button" className="btn sm" onClick={() => setCount(HISTORY_PAGE)}>
              Thu gọn
            </button>
          )}
        </div>
      ) : null}
    </section>
  )
}

const SPEEDS = [1, 2, 4] as const

function RoundDrawer({ id, onClose, onExpired, truth, onTruth }: { id: number; onClose: () => void; onExpired: () => void; truth: boolean; onTruth: (on: boolean) => void }): ReactNode {
  const [round, setRound] = useState<CoUpRoundBody | null>(null)
  const [failed, setFailed] = useState(false)
  const [step, setStep] = useState(0)
  const [playing, setPlaying] = useState(false)
  const [speed, setSpeed] = useState<(typeof SPEEDS)[number]>(1)
  const reduced = useReducedMotion()
  const prev = useRef(0)
  const [animated, setAnimated] = useState<number | null>(null)

  useEffect(() => {
    let alive = true
    void api.getCoUpRound(id).then((r) => {
      if (!alive) return
      if (r.ok) {
        setRound(r.value)
        setStep(r.value.steps?.length ?? 0)
      } else if (r.status === 401) onExpired()
      else setFailed(true)
    })
    return () => {
      alive = false
    }
  }, [id, onExpired])

  const steps = round?.steps ?? []
  useEffect(() => {
    if (!playing) return
    if (step >= steps.length) {
      setPlaying(false)
      return
    }
    const h = window.setTimeout(() => setStep((s) => s + 1), (reduced ? 300 : 1000) / speed)
    return () => window.clearTimeout(h)
  }, [playing, step, steps.length, reduced, speed])

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
      if (e.key === 'ArrowRight') setStep((s) => Math.min(steps.length, s + 1))
      if (e.key === 'ArrowLeft') setStep((s) => Math.max(0, s - 1))
      if (e.key === 'Home') setStep(0)
      if (e.key === 'End') setStep(steps.length)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose, steps.length])

  // One step forward animates (playing, ▶, →); a jump does not. Held through re-renders until the step changes, decided before paint.
  useLayoutEffect(() => {
    setAnimated(step === prev.current + 1 ? step : null)
    prev.current = step
  }, [step])
  const animate = !reduced && step > 0 && animated === step

  const shown = step === 0 ? round?.opening : steps[step - 1]?.view
  const line = step > 0 ? steps[step - 1] : null
  const atEnd = round !== null && step === steps.length && round.status !== 1 && round.status !== 2
  const sideResult = (side: number): ReactNode =>
    !round || round.status === 4 || round.status === 1 || round.status === 2 ? null : round.winner === null ? <ResultMark won={null} draw /> : <ResultMark won={round.winner === side} />

  return (
    <div className="cu-drawer-back" role="presentation" onClick={onClose}>
      <aside className="cu-drawer" role="dialog" aria-modal="true" aria-label={`Ván ${round?.gn ?? ''}`} onClick={(e) => e.stopPropagation()}>
        <div className="cu-drawer-head">
          <div>
            <span className="cu-kicker">Xem lại ván · bàn {round?.tableId ?? '…'}</span>
            <h2>#{round?.gn ?? '…'}</h2>
          </div>
          <button type="button" className="cu-x" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </div>
        {failed ? <p className="cu-empty">Không đọc được ván này.</p> : null}
        {round && shown ? (
          <>
            <div className="cu-drawer-who">
              <Who id={round.redPlayer} name={round.redName} username={round.redUsername} label={round.redLabel} side={1} mark={sideResult(1)} />
              <span className="cu-vs" aria-hidden="true">
                VS
              </span>
              <Who id={round.blackPlayer} name={round.blackName} username={round.blackUsername} label={round.blackLabel} side={2} mark={sideResult(2)} />
            </div>
            <div className="cu-drawer-result">
              {round.status === 4 ? (
                <span className="cu-badge void">Đã huỷ – hoàn</span>
              ) : round.status === 3 && round.winner ? (
                <span className={`cu-badge ${round.winner === 1 ? 'red' : 'black'}`}>{sideName(round.winner)} thắng</span>
              ) : round.status === 3 ? (
                <span className="cu-badge draw">Hoà</span>
              ) : (
                <span className="cu-badge play">Đang chơi</span>
              )}
              {round.reason ? <span>{REASONS[round.reason] ?? round.reason}</span> : null}
              <span className="cu-dim">
                {compact(round.stake)} · {Math.round(round.bankMs / 60000)} phút · {timeText(round.startedAt)}
              </span>
              <LeverChips levers={round.rigging.map((r) => r.lever)} />
            </div>
            {round.amount !== null && round.amount > 0 ? (
              <div className="cu-money-break">
                <span>
                  Tiền bàn <b>{fmt(round.tableMoney ?? 0)}</b>
                </span>
                <span>
                  Ăn quân <b>{fmt(round.captureMoney ?? 0)}</b>
                </span>
                <span>
                  Tiền chiếu <b>{fmt(round.checkMoney ?? 0)}</b>
                  {round.checkDetail ? <small> {round.checkDetail}</small> : null}
                </span>
                <span>
                  Phế <b>{fmt(round.rake ?? 0)}</b>
                </span>
                <span className="total">
                  {sideName(round.gainer)} nhận <b>{fmt(round.amount - (round.rake ?? 0))}</b>
                </span>
                {round.protected ? <span className="cu-dim">luật bảo vệ người thắng: không trả tiền ăn quân</span> : null}
              </div>
            ) : null}
            <div className="cu-drawer-body">
              <div className="cu-drawer-board">
                <div className="cu-stage-boardrow">
                  <EvalBar view={shown} />
                  <Board view={shown} last={line} truth={truth} animate={animate} size="md" overlay={atEnd && round ? <ResultOverlay round={round} /> : null} />
                </div>
                <div className="cu-truth-switch" role="radiogroup" aria-label="Cách hiện quân úp">
                  <button type="button" role="radio" aria-checked={truth} className={truth ? 'on' : ''} onClick={() => onTruth(true)}>
                    Quân thật
                  </button>
                  <button type="button" role="radio" aria-checked={!truth} className={!truth ? 'on' : ''} onClick={() => onTruth(false)}>
                    Như người chơi
                  </button>
                </div>
              </div>
              <div className="cu-drawer-side">
                <EdgeBar red={round.edges.red} black={round.edges.black} />
                <div className="cu-drawer-takes">
                  <span className="cu-dim">Đen ăn</span>
                  <Takings view={shown} side={2} stake={round.stake} />
                  <span className="cu-dim">Đỏ ăn</span>
                  <Takings view={shown} side={1} stake={round.stake} />
                </div>
                <MoveList lines={steps} ply={step} onPick={(p) => setStep(p)} all />
              </div>
            </div>
            <div className="cu-replay">
              <div className="cu-replay-marks" aria-hidden="true">
                {steps.map((s, i) =>
                  s.captured || s.status > 0 ? (
                    <i
                      key={s.ply}
                      className={`${s.status > 0 ? 'check' : s.side === 1 ? 'red' : 'black'}`}
                      style={vars({ '--at': `${steps.length > 0 ? ((i + 1) / steps.length) * 100 : 0}%` })}
                    />
                  ) : null,
                )}
              </div>
              <div className="cu-replay-row">
                <button type="button" className="btn sm" disabled={step === 0} onClick={() => setStep(0)} aria-label="Về đầu">
                  ⏮
                </button>
                <button type="button" className="btn sm" disabled={step === 0} onClick={() => setStep((s) => s - 1)} aria-label="Lùi">
                  ◀
                </button>
                <button type="button" className="btn primary sm" disabled={steps.length === 0} onClick={() => (step >= steps.length ? (setStep(0), setPlaying(true)) : setPlaying((p) => !p))}>
                  {playing ? 'Dừng' : 'Chạy'}
                </button>
                <button type="button" className="btn sm" disabled={step >= steps.length} onClick={() => setStep((s) => s + 1)} aria-label="Tiến">
                  ▶
                </button>
                <button type="button" className="btn sm" disabled={step >= steps.length} onClick={() => setStep(steps.length)} aria-label="Về cuối">
                  ⏭
                </button>
                <button type="button" className="btn sm cu-speed" onClick={() => setSpeed((s) => SPEEDS[(SPEEDS.indexOf(s) + 1) % SPEEDS.length])} aria-label="Tốc độ">
                  ×{speed}
                </button>
                <input type="range" min={0} max={steps.length} value={step} onChange={(e) => setStep(Number(e.target.value))} aria-label="Nước" />
                <span className="cu-dim cu-replay-n">
                  {step}/{steps.length}
                </span>
              </div>
            </div>
          </>
        ) : null}
      </aside>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page.
// ---------------------------------------------------------------------------------------------------------------------------------

export default function CoUp({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<CoUpBoard | null>(null)
  const [day, setDay] = useState<CoUpDay | null>(null)
  const [denied, setDenied] = useState(false)
  const [stale, setStale] = useState(false)
  const [skew, setSkew] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [selected, setSelected] = useState<number | null>(null)
  const [drawer, setDrawer] = useState<number | null>(null)
  const [ordering, setOrdering] = useState<number | null>(null)
  const [voiding, setVoiding] = useState<CoUpRoundBody | null>(null)
  const [truth, setTruth] = useTruth()
  const toastId = useRef(0)
  const reduced = useReducedMotion()
  const lastEnded = board?.history[0]?.id ?? null

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getCoUpTable()
      if (!alive) return
      if (t.ok) {
        setBoard(t.value)
        setStale(false)
        setSkew(new Date(t.value.now).getTime() - (sent + Date.now()) / 2)
      } else if (t.status === 401) onExpired()
      else if (t.status === 403) setDenied(true)
      else setStale(true)
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [reload, onExpired])

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const d = await api.getCoUpDay()
      if (!alive) return
      if (d.ok) setDay(d.value)
      else if (d.status === 401) onExpired()
    }
    void tick()
    const h = window.setInterval(() => void tick(), DAY_POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [lastEnded, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 500)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5500)
  }

  function refused(r: { error: string; status: number }, what: string): void {
    if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', `${what}: chỉ được khi đăng ký đóng.`)
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else if (r.error === 'out_of_bounds') toast('err', `${what}: giá trị ngoài giới hạn.`)
    else if (r.error === 'not_found') toast('err', `${what}: không có người / bàn này.`)
    else if (r.error === 'not_live') toast('err', 'Ván không còn đang chơi.')
    else toast('err', `${what}: không được (${r.error}).`)
  }

  async function order(o: OrderInput): Promise<void> {
    setBusy(true)
    const r = await api.setCoUpOrder(o)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt lệnh ${ORDER_KINDS[o.kind]}${o.kind === 3 ? ` cho bàn #${o.tableId}` : ''}: áp lúc ván kế mở.`)
      setOrdering(null)
      setReload((x) => x + 1)
    } else refused(r, 'Đặt lệnh')
  }

  async function cancel(id: number): Promise<void> {
    setBusy(true)
    const r = await api.cancelCoUpOrder(id)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? 'Đã huỷ lệnh.' : 'Lệnh không còn chờ.')
      setReload((x) => x + 1)
    } else refused(r, 'Huỷ lệnh')
  }

  async function voidRound(round: CoUpRoundBody): Promise<void> {
    setBusy(true)
    const r = await api.voidCoUpRound(round.id, null)
    setBusy(false)
    setVoiding(null)
    if (r.ok) {
      toast('ok', `Đã xin huỷ – hoàn ván #${round.gn}: người lái thực hiện trong vài trăm mili giây.`)
      setReload((x) => x + 1)
    } else refused(r, 'Huỷ – hoàn')
  }

  async function saveBias(b: api.CoUpBiasInput): Promise<void> {
    setBusy(true)
    const r = await api.setCoUpBias(b)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã lưu bias ${b.biasPercent}%.`)
      setReload((x) => x + 1)
    } else refused(r, 'Lưu bias')
  }

  async function saveBots(b: api.CoUpBotsInput): Promise<void> {
    setBusy(true)
    const r = await api.setCoUpBots(b)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã lưu cài đặt bot (${SKILLS.find((s) => s.skill === b.skill)?.name}, nhả ${b.givePercent}%).`)
      setReload((x) => x + 1)
    } else refused(r, 'Lưu bot')
  }

  const closeDrawer = useCallback(() => setDrawer(null), [])
  const closeOrder = useCallback(() => setOrdering(null), [])
  const closeVoid = useCallback(() => setVoiding(null), [])
  const tables = useMemo(() => board?.tables ?? [], [board])
  const serverNow = now + skew
  const current = tables.find((t) => t.id === selected) ?? tables.find((t) => t.round) ?? tables[0] ?? null
  const ordered = tables.find((t) => t.id === ordering) ?? null
  const live = tables.filter((t) => t.round).length
  const seatedPeople = tables.reduce((n, t) => n + t.seats.filter((s) => s.kind !== 2).length, 0)
  const seatedBots = tables.reduce((n, t) => n + t.seats.filter((s) => s.kind === 2).length, 0)
  const waiting = (board?.orders ?? []).filter((o) => o.status === 1).length
  const dayRake = useTween(day?.money.rake ?? board?.day?.rake ?? 0)

  if (denied) {
    return (
      <div className="card card-pad" role="alert">
        Trang này cần quyền Super Admin.
      </div>
    )
  }

  return (
    <div className={`cu${reduced ? ' calm' : ''}`}>
      <header className="cu-hero reveal">
        <div className="cu-hero-shine" aria-hidden="true" />
        <div className="cu-hero-text">
          <span className="cu-kicker light">Chỉnh cầu · gid 402</span>
          <h1>Cờ Úp</h1>
        </div>
        <div className="cu-hero-side">
          <div className={`cu-live${stale ? ' stale' : ''}`} role="status">
            <i aria-hidden="true" />
            {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
            <span> · {VN_TIME.format(new Date(serverNow))}</span>
          </div>
          <span className={`cu-chip ${board?.open ? 'ok' : 'off'}`}>Công tắc {board?.open ? 'mở' : 'đóng'}</span>
          <span className={`cu-chip ${board?.bots?.enabled ? 'ok' : 'off'}`}>
            Bot {board?.bots?.enabled ? `bật · ${SKILLS.find((s) => s.skill === board.bots?.skill)?.name ?? ''}` : 'tắt'}
          </span>
          <span className="cu-chip">Bias {board?.bias?.biasPercent ?? 0}%</span>
          {waiting > 0 ? <span className="cu-chip warn">{waiting} lệnh chờ</span> : null}
        </div>
      </header>

      <div className="cu-kpis reveal d1">
        <div>
          <span>Bàn đang mở</span>
          <b>{tables.length}</b>
          <small>{live} ván đang chơi</small>
        </div>
        <div>
          <span>Đang ngồi</span>
          <b>
            {seatedPeople} <small>người</small>
          </b>
          <small>{seatedBots} bot</small>
        </div>
        <div>
          <span>Ván hôm nay</span>
          <b>{day?.totals.rounds ?? board?.day?.rounds ?? 0}</b>
          <small>{day ? `${day.totals.redWins} Đỏ · ${day.totals.blackWins} Đen · ${day.totals.draws} hoà` : ''}</small>
        </div>
        <div className="gold">
          <span>Phế hôm nay</span>
          <b>{fmt(dayRake)}</b>
        </div>
        <div>
          <span>Người thật hôm nay</span>
          <b>
            <Net value={day?.money.peopleNet ?? board?.day?.peopleNet ?? 0} tween />
          </b>
        </div>
        <div>
          <span>Can thiệp · nhả</span>
          <b>
            {day?.totals.steered ?? board?.day?.steered ?? 0} · {day?.totals.given ?? board?.day?.given ?? 0}
          </b>
        </div>
      </div>

      <TableTabs tables={tables} current={current?.id ?? null} serverNow={serverNow} onPick={setSelected} />

      {current ? (
        <Stage
          key={current.id}
          table={current}
          serverNow={serverNow}
          busy={busy}
          orders={board?.orders ?? []}
          truth={truth}
          onTruth={setTruth}
          onOrder={() => setOrdering(current.id)}
          onVoid={(r) => setVoiding(r)}
          onRound={setDrawer}
          reduced={reduced}
        />
      ) : (
        <section className="cu-stage empty reveal d1">
          <div className="cu-stage-night" aria-hidden="true" />
          <div className="cu-stage-empty">
            <img src={`${ART}vs-table.png`} alt="" draggable={false} />
            <b>Chưa có bàn nào mở</b>
            <span>Khi có người ngồi vào bàn, ván của họ hiện ở đây, mọi quân úp đều thấy loại thật.</span>
          </div>
        </section>
      )}

      <div className="cu-two">
        <BiasCard bias={board?.bias ?? null} busy={busy} onSave={(b) => void saveBias(b)} />
        <BotsCard bots={board?.bots ?? null} busy={busy} onSave={(b) => void saveBots(b)} />
      </div>

      <OrdersCard orders={board?.orders ?? []} voids={board?.voids ?? []} busy={busy} onCancel={(id) => void cancel(id)} onRound={setDrawer} />

      <DaySection day={day} fallback={board?.day ?? null} />

      <HistoryCard history={board?.history ?? []} onRound={setDrawer} />

      {ordered ? (
        <Modal title={`Thế xếp ván kế · bàn #${ordered.id}`} kicker="Lệnh của admin" onClose={closeOrder} wide>
          <OrderComposer table={ordered} busy={busy} onOrder={(o) => void order(o)} onClose={closeOrder} />
        </Modal>
      ) : null}
      {voiding ? <VoidConfirm round={voiding} busy={busy} onYes={() => void voidRound(voiding)} onClose={closeVoid} /> : null}
      {drawer !== null ? <RoundDrawer id={drawer} onClose={closeDrawer} onExpired={onExpired} truth={truth} onTruth={setTruth} /> : null}

      <div className="cu-toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={`cu-toast ${t.kind}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
