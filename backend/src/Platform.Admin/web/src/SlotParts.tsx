import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import type { Result } from './api'
import './slot.css'
import { GAMES as SPIN_GAMES, Symbols as SpinSymbols } from './MiniSlot'
import type { GameKey } from './MiniSlot'
import { CC30_SLOTS } from './cc30Slots'

// The Slot section's shared parts (docs/THIET-KE-ADMIN-SLOT.md): the slot games as the pages know them — the server never names one
// (§3) — and how a spin of each is drawn with the client's own images (§8), as the Mini Slot page draws it.

export type Frame = 'mini' | 'cc30'

export const FRAMES: ReadonlyArray<{ frame: Frame; name: string }> = [
  { frame: 'mini', name: 'Mini Slot' },
  { frame: 'cc30', name: 'Slot cc30 (Ktek)' },
]

export interface SlotGame {
  id: number
  name: string
  frame: Frame
  family: 'spin' | 'cc30'
  // The design return, jackpot included, in percent (§4.1), and where it is written.
  rtp: number
  rtpSource: string
  // A picture of its own for its badge; none: the badge draws its initials.
  badge?: string
  // The Mini Slot page's key (spin games).
  spinKey?: GameKey
}

const spin = (id: number, frame: Frame, rtp: number, rtpSource: string, badge: string): SlotGame => {
  const game = SPIN_GAMES.find((g) => g.id === id)!
  return { id, name: game.name, frame, family: 'spin', rtp, rtpSource, badge, spinKey: game.key }
}

export const SLOT_GAMES: readonly SlotGame[] = [
  spin(199, 'mini', 98.0, 'THIET-KE-MINI-SLOT.md:42', '/minislot/lobby/top-jackpot-199-minipoker.png'),
  spin(2202, 'mini', 93.498, 'KimCuongAnyTwoRtpTests', '/minislot/kimcuong/symbol-2.png'),
  spin(2204, 'mini', 93.582, 'ThanTaiWildPopsRtpTests', '/minislot/thantai/symbol-1.png'),
  spin(606, 'mini', 94.567, 'TayDuKyRtpTests', '/minislot/tayduky/symbol-0.png'),
  spin(605, 'mini', 94.904, 'MeoTaiLocRtpTests', '/minislot/meotailoc/symbol-0.png'),
  // The cc30 family from its one table (cc30Slots.ts): the Slot pages have read cc30 sessions since V470, so a version joins them
  // with the entry that gives it its page, and no line here.
  ...Object.entries(CC30_SLOTS).map(([id, slot]): SlotGame => ({
    id: Number(id),
    name: slot.name,
    frame: 'cc30',
    family: 'cc30',
    rtp: slot.rtp,
    rtpSource: slot.rtpSource,
    badge: slot.badge,
  })),
]

export function slotGame(id: number): SlotGame | undefined {
  return SLOT_GAMES.find((g) => g.id === id)
}

export function SlotBadge({ game, size = 40 }: { game: SlotGame | undefined; size?: number }): ReactNode {
  if (!game) {
    return <span className="sl-badge" style={{ width: size, height: size }} />
  }

  return (
    <span className={`sl-badge f-${game.frame}`} style={{ width: size, height: size }} title={game.name}>
      {game.badge ? <img src={game.badge} alt="" /> : <b style={{ fontSize: `${Math.round(size * 0.4)}px` }}>{initials(game.name)}</b>}
    </span>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// Money and time.
// ---------------------------------------------------------------------------------------------------------------------------
// A game with no picture: the first letters of its name, two at the most.
function initials(name: string): string {
  return name.split(/[\s(]+/u).filter((word) => word.length > 0).slice(0, 2).map((word) => word[0]!.toUpperCase()).join('')
}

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

// A spin's symbols (the Mini Slot page's drawing).
export function SpinGrid({ game, symbols }: { game: SlotGame; symbols: number[] }): ReactNode {
  const spun = SPIN_GAMES.find((g) => g.key === game.spinKey)
  return spun ? <SpinSymbols game={spun} symbols={symbols} /> : null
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
      <option value="all">Mọi game</option>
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

// min: the oldest day a custom span may start on — a page of raw rows gives the oldest the compaction leaves whole (30 days back).
export function SpanPicker({ span, custom, onSpan, onCustom, spans = SPANS, min }: {
  span: Span
  custom: { from: string; to: string }
  onSpan: (span: Span) => void
  onCustom: (custom: { from: string; to: string }) => void
  spans?: ReadonlyArray<{ span: Span; name: string }>
  min?: string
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
          <input type="date" min={min} value={custom.from} onChange={(e) => onCustom({ ...custom, from: e.target.value })} />
          <span>→</span>
          <input type="date" min={min} value={custom.to} onChange={(e) => onCustom({ ...custom, to: e.target.value })} />
        </span>
      ) : null}
    </div>
  )
}
