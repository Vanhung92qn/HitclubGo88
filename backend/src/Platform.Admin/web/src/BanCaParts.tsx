import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, FormEvent, ReactNode } from 'react'
import type { Result } from './api'
import { BAN_CA_VERSIONS } from './api'
import './banca.css'

// The pieces Bắn Cá's admin section shares (docs/THIET-KE-BAN-CA.md §11.2): its rooms, its fish as the client draws them on its own
// info page (public/banca/fish.png, SOURCES.md), its people, the numbers, the range of business days a page reads, the house's curve,
// the drawer a session opens in, and the read every page polls.

// Thiềm Thừ's (400) rooms; Hải Thần's (2400) as its lobby names them (txtGameMode, LANG:25-29; docs/cong/go88/HOP-DONG-BAN-CA.md §0).
export const ROOMS: Record<number, { name: string; short: string }> = {
  1: { name: 'Khám Phá Đại Dương', short: 'Phòng 1' },
  3: { name: 'Kho Báu Thần Long', short: 'Phòng 3' },
  4: { name: 'Thu Phục Thiềm Thừ', short: 'Phòng 4' },
}
const HAI_THAN_ROOMS: Record<number, { name: string; short: string }> = {
  1: { name: 'Khám Phá Đại Dương', short: 'Phòng 1' },
  3: { name: 'Săn Hũ Rồng Thần', short: 'Phòng 3' },
  4: { name: 'Đón Lộc Thần Tiền', short: 'Phòng 4' },
}
export function roomsOf(game: number): Record<number, { name: string; short: string }> {
  return game === 2400 ? HAI_THAN_ROOMS : ROOMS
}
// A jackpot by room and pot (V605): pot 0 a room's one (room 3 the dragon's; room 4 Thiềm Thừ's in 400), 79 / 39 Hải Thần's gods' in its
// room 4; no pot named (the stats count pops by room): Hải Thần's room 4 is both gods'.
const POT_NAMES: Record<number, string> = { 3: 'Hũ Rồng', 4: 'Hũ Thiềm Thừ' }
const GOD_POTS: Record<number, string> = { 79: 'Hũ Thần Vàng', 39: 'Hũ Thần Bạc' }
export function potName(game: number, room: number, pot?: number): string {
  if (pot !== undefined && pot !== 0) return GOD_POTS[pot] ?? `Hũ ${pot} phòng ${room}`
  if (game === 2400 && room === 4) return pot === undefined ? 'Hũ Thần (vàng + bạc)' : `Hũ phòng ${room}`
  return POT_NAMES[room] ?? `Hũ phòng ${room}`
}
export const CAUSES: Record<number, string> = { 1: 'Ngọc rồng thứ 7', 2: 'Thiềm Thừ giai đoạn cuối', 3: 'Chí mạng', 4: 'Thần Vàng', 5: 'Thần Bạc' }
export const AWARDS: Record<number, string> = { 1: 'Ngọc rồng', 2: 'Xu Thiềm Thừ', 3: 'Giáp Thiềm Thừ', 4: 'Mảnh Trấn Hải Thần', 5: 'Món Thần Vàng' }
export const VIAS: Record<number, string> = { 0: 'Đạn', 1: 'Kéo theo', 2: 'Laser', 3: 'Tiếng gầm', 4: 'Súng cóc' }
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

// Games.BanCa.FishKinds as the client's info page shows them: each tile's top-left on the sheet (786 × 1360, tiles 128 × 102),
// measured on the image itself; the special fish and the bosses have no tile there.
type FishInfo = { label: string; group: string; tile?: [number, number]; mark?: string }
export const FISH: Record<number, FishInfo> = {
  0: { label: '×2', group: 'Cá nhỏ', tile: [41, 65] },
  1: { label: '×3', group: 'Cá nhỏ', tile: [186, 65] },
  2: { label: '×4', group: 'Cá nhỏ', tile: [331, 65] },
  3: { label: '×5', group: 'Cá nhỏ', tile: [477, 65] },
  4: { label: '×6', group: 'Cá nhỏ', tile: [623, 65] },
  5: { label: '×7', group: 'Cá nhỏ', tile: [114, 179] },
  6: { label: '×8', group: 'Cá nhỏ', tile: [259, 179] },
  7: { label: '×9', group: 'Cá nhỏ', tile: [405, 179] },
  8: { label: '×10', group: 'Cá nhỏ', tile: [551, 179] },
  9: { label: '×12', group: 'Cá vừa', tile: [41, 368] },
  10: { label: '×15', group: 'Cá vừa', tile: [186, 368] },
  11: { label: '×18', group: 'Cá vừa', tile: [331, 368] },
  12: { label: '×20', group: 'Cá vừa', tile: [477, 368] },
  13: { label: '×25', group: 'Cá vừa', tile: [623, 368] },
  14: { label: '×30', group: 'Cá vừa', tile: [186, 483] },
  16: { label: '×50', group: 'Cá vừa', tile: [331, 483] },
  18: { label: '×80', group: 'Cá vừa', tile: [477, 483] },
  19: { label: '×100', group: 'Cá to', tile: [41, 671] },
  21: { label: '×150', group: 'Cá to', tile: [187, 671] },
  22: { label: '×180', group: 'Cá to', tile: [332, 671] },
  23: { label: '×220', group: 'Cá to', tile: [478, 671] },
  25: { label: '×300', group: 'Cá to', tile: [623, 671] },
  15: { label: '×20~60', group: 'Cá ngẫu nhiên', tile: [113, 858] },
  17: { label: '×30~100', group: 'Cá ngẫu nhiên', tile: [258, 858] },
  20: { label: '×60~200', group: 'Cá ngẫu nhiên', tile: [404, 858] },
  24: { label: '×100~500', group: 'Cá ngẫu nhiên', tile: [549, 858] },
  30: { label: '×100~500', group: 'Cá ngẫu nhiên', tile: [258, 973] },
  31: { label: '×100~500', group: 'Cá ngẫu nhiên', tile: [404, 973] },
  90: { label: '×4', group: 'Cá đầu đàn', tile: [41, 1167] },
  91: { label: '×6', group: 'Cá đầu đàn', tile: [187, 1167] },
  92: { label: '×8', group: 'Cá đầu đàn', tile: [332, 1167] },
  96: { label: '×16', group: 'Cá đầu đàn', tile: [478, 1167] },
  910: { label: '×30', group: 'Cá đầu đàn', tile: [623, 1167] },
  27: { label: 'Mực Laser', group: 'Cá đặc biệt', mark: 'L' },
  43: { label: 'Cá Bom', group: 'Cá đặc biệt', mark: 'B' },
  911: { label: 'Vua Cá', group: 'Cá đặc biệt', mark: 'V' },
  32: { label: 'Rồng', group: 'Boss', mark: 'R' },
  64: { label: 'Thiềm Thừ', group: 'Boss', mark: 'T' },
}

export function fishName(kind: number): string {
  const f = FISH[kind]
  return f ? (f.mark ? f.label : `${f.group} ${f.label}`) : `Loại ${kind}`
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Numbers and times
// ---------------------------------------------------------------------------------------------------------------------------------

export function fmt(n: number | null | undefined): string {
  return n === null || n === undefined ? '—' : Math.round(n).toLocaleString('vi-VN')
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
  if (a >= 1e3) return `${sign}${short(a / 1e3)} k`
  return `${sign}${fmt(a)}`
}
export function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
export function percent(part: number, whole: number): string {
  return whole > 0 ? `${((part / whole) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 2 })}%` : '—'
}
export function bp(value: number): string {
  return `${(value / 100).toLocaleString('vi-VN', { maximumFractionDigits: 2 })}%`
}
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' })
const VN_DATE_TIME = new Intl.DateTimeFormat('vi-VN', {
  timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
})
export function timeText(at: string | null | undefined): string {
  return at ? VN_TIME.format(new Date(at)) : '—'
}
export function whenText(at: string | null | undefined): string {
  return at ? VN_DATE_TIME.format(new Date(at)) : '—'
}
export function lengthText(from: string, to: string | null): string {
  const ms = (to ? new Date(to).getTime() : Date.now()) - new Date(from).getTime()
  const minutes = Math.max(0, Math.round(ms / 60_000))
  return minutes < 60 ? `${minutes} phút` : `${Math.floor(minutes / 60)} giờ ${minutes % 60} phút`
}

// Today's business day in Vietnam, "yyyy-MM-dd", for the quick ranges only: the server counts the days itself (BusinessCalendar).
export function vietnamDay(offsetDays: number): string {
  const at = new Date(Date.now() + offsetDays * 86_400_000)
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(at)
  const part = (type: string): string => parts.find((p) => p.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}`
}

// A range as a polled page asks it now: from the oldest day the compaction leaves whole (30 before today) at the earliest — the server
// answers no day before it — so a page left open across midnights keeps reading; the days before it hold nothing.
export function stillWhole(range: { from: string; to: string }): { from: string; to: string } {
  const oldest = vietnamDay(-30)
  return range.from < oldest ? { from: oldest, to: range.to } : range
}

// CSS custom properties, set through the style object (the CSSOM: the admin CSP has no 'unsafe-inline', and this is no attribute).
export function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}

// The avatar the game shows a player with: avatar_NN, NN = |id mod 20| + 1 (Platform.GameHost Avatars.UrlFor; public/banca/SOURCES.md).
function avatarOf(playerId: number): string {
  return `/banca/avatars/avatar_${String((Math.abs(playerId) % 20) + 1).padStart(2, '0')}.png`
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Motion and reads
// ---------------------------------------------------------------------------------------------------------------------------------

const LESS_MOTION = '(prefers-reduced-motion: reduce)'

// A number that runs to its new value instead of jumping (ease-out), or jumps when the machine asks for less motion.
export function useTween(value: number, ms = 700): number {
  const [shown, setShown] = useState(value)
  const shownRef = useRef(value)
  useEffect(() => {
    const from = shownRef.current
    if (window.matchMedia(LESS_MOTION).matches || ms <= 0 || from === value) {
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
  }, [value, ms])
  return shown
}

// The width an element is laid out at, so a chart draws at its own pixels (text and marks keep their sizes) rather than scaled.
export function useWidth(fallback: number): [(el: HTMLElement | null) => void, number] {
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

/**
 * A read the page polls every `ms` (0: once), again whenever `key` changes: its last value, the error a failed read left, and when
 * it was read. A 401 hands the session back (onExpired).
 */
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
        setError(r.status === 400 ? 'Khoảng ngày không hợp lệ: chỉ xem được 30 ngày gần nhất.' : 'Không tải được dữ liệu.')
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

// ---------------------------------------------------------------------------------------------------------------------------------
// The version (V591): every page of the section reads and sets ONE version — Thiềm Thừ (400, Sunwin's) or Hải Thần (2400, the gen-B
// portals'). One choice for the whole section, kept in this browser so the pages agree as the admin moves between them; the page
// shows it in its header. The server takes no default: every call names it.
// ---------------------------------------------------------------------------------------------------------------------------------

const GAME_KEY = 'banca.admin.game'

export function useBanCaGame(): [number, (game: number) => void] {
  const [game, setGame] = useState<number>(() => {
    const kept = Number(window.localStorage.getItem(GAME_KEY))
    return BAN_CA_VERSIONS.some((v) => v.game === kept) ? kept : BAN_CA_VERSIONS[0].game
  })
  const choose = useCallback((next: number) => {
    window.localStorage.setItem(GAME_KEY, String(next))
    setGame(next)
  }, [])
  return [game, choose]
}

export function versionName(game: number): string {
  return BAN_CA_VERSIONS.find((v) => v.game === game)?.name ?? `gid ${game}`
}

export function VersionPicker({ game, onChange, disabled }: { game: number; onChange: (game: number) => void; disabled?: boolean }): ReactNode {
  return (
    <span className="bca-versions" role="group" aria-label="Bản Bắn Cá">
      {BAN_CA_VERSIONS.map((v) => (
        <button
          key={v.game}
          type="button"
          className={`bca-version${v.game === game ? ' on' : ''}`}
          aria-pressed={v.game === game}
          disabled={disabled}
          onClick={() => onChange(v.game)}
        >
          {v.name} <span className="bca-version-gid">{v.game}</span>
        </button>
      ))}
    </span>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

export function Money({ value, ms }: { value: number; ms?: number }): ReactNode {
  return <>{fmt(useTween(value, ms))}</>
}

export function Net({ value }: { value: number }): ReactNode {
  return <span className={`bca-net ${netClass(value)}`}>{signed(value)}</span>
}

export function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? { name: String(label), cls: '' }
  return <span className={`bca-tag ${l.cls}`}>{l.name}</span>
}

export function Who({ id, name, username, label, onOpen }: { id: number; name: string; username?: string | null; label?: number; onOpen?: () => void }): ReactNode {
  const text = (
    <div className="bca-who">
      <img className="bca-ava" src={avatarOf(id)} alt="" />
      <div style={{ minWidth: 0 }}>
        <div className="bca-who-name">
          <span>{name}</span>
          {label !== undefined ? <Tag label={label} /> : null}
        </div>
        <div className="bca-who-id">{username ? `${username} · #${id}` : `#${id}`}</div>
      </div>
    </div>
  )
  return onOpen ? <button type="button" className="bca-link" onClick={onOpen}>{text}</button> : text
}

export function RoomTag({ room }: { room: number }): ReactNode {
  return <span className={`bca-tag-room r${room}`}>{ROOMS[room]?.short ?? `Phòng ${room}`}</span>
}

export function FishIcon({ kind, size }: { kind: number; size?: 'sm' | 'lg' }): ReactNode {
  const f = FISH[kind]
  const cls = `bca-fish${size ? ` ${size}` : ''}`
  if (f?.tile) {
    return <span className={cls} style={vars({ '--fx': f.tile[0], '--fy': f.tile[1] })} role="img" aria-label={fishName(kind)} title={fishName(kind)} />
  }
  return <span className={`${cls} none k${kind}`} role="img" aria-label={fishName(kind)} title={fishName(kind)}>{f?.mark ?? '?'}</span>
}

export function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="bca-ptitle">
      <div>
        {kicker ? <span className="bca-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="bca-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

export function Hero({ kicker, title, children }: { kicker: string; title: string; children?: ReactNode }): ReactNode {
  return (
    <header className="bca-hero reveal">
      <div>
        <span className="bca-kicker">{kicker}</span>
        <h1>
          Bắn Cá · <span>{title}</span>
        </h1>
      </div>
      {children ? <div className="bca-hero-aside">{children}</div> : null}
      <div className="bca-waves" aria-hidden="true">
        <span />
        <span />
      </div>
    </header>
  )
}

export function Live({ at, stale }: { at: number; stale?: boolean }): ReactNode {
  const old = stale ?? (at > 0 && Date.now() - at > 15_000)
  return (
    <span className={`bca-live${old || at === 0 ? ' stale' : ''}`}>
      <i />
      {at === 0 ? 'Đang tải…' : old ? 'Mất kết nối' : `Trực tiếp · ${timeText(new Date(at).toISOString())}`}
    </span>
  )
}

export function Kpi({ label, value, sub, tone }: { label: string; value: ReactNode; sub?: ReactNode; tone?: string }): ReactNode {
  return (
    <div className={`bca-kpi${tone ? ` ${tone}` : ''}`}>
      <span className="bca-kicker">{label}</span>
      <b>{value}</b>
      {sub ? <div className="bca-sub">{sub}</div> : null}
    </div>
  )
}

export function Bar({ part, whole }: { part: number; whole: number }): ReactNode {
  const w = whole > 0 ? Math.max(2, Math.min(100, (part / whole) * 100)) : 0
  return (
    <span className="bca-bar" aria-hidden="true">
      <i style={vars({ '--w': `${w}%` })} />
    </span>
  )
}

/** The fish caught, by kind: icon, name, count, what they paid and its share. */
export function FishTable({ fish, limit }: { fish: Array<{ kind: number; caught: number; won: number; best: number }>; limit?: number }): ReactNode {
  const shown = limit ? fish.slice(0, limit) : fish
  const total = fish.reduce((sum, f) => sum + f.won, 0)
  if (fish.length === 0) {
    return <p className="bca-empty">Chưa có cá nào bị bắt.</p>
  }
  return (
    <div className="bca-scroll">
      <table className="tbl">
        <thead>
          <tr>
            <th>Cá</th>
            <th className="bca-right">Số con</th>
            <th className="bca-right">Đã trả</th>
            <th>Tỉ trọng</th>
            <th className="bca-right">Hệ số cao nhất</th>
          </tr>
        </thead>
        <tbody>
          {shown.map((f) => (
            <tr key={f.kind}>
              <td>
                <span className="bca-fishrow">
                  <FishIcon kind={f.kind} size="sm" />
                  <span>
                    {FISH[f.kind]?.label ?? `Loại ${f.kind}`}
                    <div className="bca-sub">{FISH[f.kind]?.group ?? `#${f.kind}`}</div>
                  </span>
                </span>
              </td>
              <td className="bca-right bca-num">{fmt(f.caught)}</td>
              <td className="bca-right bca-num">{fmt(f.won)}</td>
              <td>
                <span className="bca-fishrow">
                  <Bar part={f.won} whole={total} />
                  <span className="bca-dim">{percent(f.won, total)}</span>
                </span>
              </td>
              <td className="bca-right bca-num">×{fmt(f.best)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/** The business days a page reads: two dates, applied on "Xem", or a quick range. */
export function RangeBar({ value, onChange, children }: { value: { from: string; to: string }; onChange: (range: { from: string; to: string }) => void; children?: ReactNode }): ReactNode {
  const [from, setFrom] = useState(value.from)
  const [to, setTo] = useState(value.to)
  useEffect(() => {
    setFrom(value.from)
    setTo(value.to)
  }, [value.from, value.to])

  function apply(e: FormEvent): void {
    e.preventDefault()
    onChange({ from, to })
  }

  function quick(days: number): void {
    onChange({ from: vietnamDay(1 - days), to: vietnamDay(0) })
  }

  const days = Math.round((new Date(value.to).getTime() - new Date(value.from).getTime()) / 86_400_000) + 1
  return (
    <form className="bca-card bca-filters" onSubmit={apply}>
      <label>
        Từ
        <input className="input" type="date" min={vietnamDay(-30)} value={from} onChange={(e) => setFrom(e.target.value)} />
      </label>
      <label>
        Đến
        <input className="input" type="date" min={vietnamDay(-30)} value={to} onChange={(e) => setTo(e.target.value)} />
      </label>
      {children}
      <button type="submit" className="btn sm primary">Xem</button>
      <span className="bca-seg" role="group" aria-label="Khoảng nhanh">
        {[1, 7, 30].map((n) => (
          <button key={n} type="button" className={value.to === vietnamDay(0) && days === n ? 'on' : ''} onClick={() => quick(n)}>
            {n === 1 ? 'Hôm nay' : `${n} ngày`}
          </button>
        ))}
      </span>
    </form>
  )
}

/** A drawer over the page: the shade closes it, and so does Escape. */
export function Drawer({ title, kicker, onClose, children }: { title: ReactNode; kicker?: string; onClose: () => void; children: ReactNode }): ReactNode {
  useEffect(() => {
    const key = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', key)
    return () => window.removeEventListener('keydown', key)
  }, [onClose])
  return (
    <>
      <div className="bca-shade" onClick={onClose} aria-hidden="true" />
      <aside className="bca-drawer" role="dialog" aria-modal="true">
        <div className="bca-drawer-head">
          <div>
            {kicker ? <span className="bca-kicker">{kicker}</span> : null}
            <h2>{title}</h2>
          </div>
          <button type="button" className="btn sm" onClick={onClose}>Đóng</button>
        </div>
        {children}
      </aside>
    </>
  )
}

/**
 * The house's curve over a day: the players' loss (staked − won) added up bucket by bucket, over the bars of what was staked in each.
 * Drawn at its own width (useWidth), a gradient under the line.
 */
export function HouseCurve({ series }: { series: Array<{ at: string; staked: number; won: number }> }): ReactNode {
  const [ref, width] = useWidth(640)
  const height = 176
  const pad = { l: 8, r: 8, t: 12, b: 20 }
  const points = useMemo(() => {
    let net = 0
    return series.map((s) => {
      net += s.staked - s.won
      return { at: new Date(s.at).getTime(), net, staked: s.staked }
    })
  }, [series])
  if (points.length === 0) {
    return <p className="bca-empty">Chưa có phát bắn nào trong ngày.</p>
  }
  const t0 = points[0].at
  const t1 = Math.max(points[points.length - 1].at, t0 + 600_000)
  const lo = Math.min(0, ...points.map((p) => p.net))
  const hi = Math.max(0, ...points.map((p) => p.net))
  const span = Math.max(1, hi - lo)
  const most = Math.max(1, ...points.map((p) => p.staked))
  const x = (t: number): number => pad.l + ((t - t0) / (t1 - t0)) * (width - pad.l - pad.r)
  const y = (v: number): number => pad.t + (1 - (v - lo) / span) * (height - pad.t - pad.b)
  const line = points.map((p, i) => `${i ? 'L' : 'M'}${x(p.at).toFixed(1)},${y(p.net).toFixed(1)}`).join(' ')
  const area = `${line} L${x(points[points.length - 1].at).toFixed(1)},${y(lo).toFixed(1)} L${x(t0).toFixed(1)},${y(lo).toFixed(1)} Z`
  const barW = Math.max(2, ((width - pad.l - pad.r) * 600_000) / (t1 - t0) - 2)
  const last = points[points.length - 1]
  return (
    <div ref={ref}>
      <svg className="bca-curve" width={width} height={height} viewBox={`0 0 ${width} ${height}`} role="img" aria-label="Nhà cái giữ được theo giờ">
        <defs>
          <linearGradient id="bca-sea-fill" x1="0" x2="0" y1="0" y2="1">
            <stop offset="0%" stopColor="rgb(8, 145, 178)" stopOpacity="0.35" />
            <stop offset="100%" stopColor="rgb(8, 145, 178)" stopOpacity="0" />
          </linearGradient>
        </defs>
        <g className="bars">
          {points.map((p) => (
            <rect key={p.at} x={x(p.at) - barW / 2} width={barW} y={height - pad.b - (p.staked / most) * (height - pad.t - pad.b) * 0.45} height={(p.staked / most) * (height - pad.t - pad.b) * 0.45} />
          ))}
        </g>
        <line className="zero" x1={pad.l} x2={width - pad.r} y1={y(0)} y2={y(0)} />
        <path className="area" d={area} />
        <path className="line" d={line} />
        <line className="axis" x1={pad.l} x2={width - pad.r} y1={height - pad.b} y2={height - pad.b} />
        <text x={pad.l} y={height - 6}>{timeText(new Date(t0).toISOString()).slice(0, 5)}</text>
        <text x={width - pad.r} y={height - 6} textAnchor="end">{timeText(new Date(last.at).toISOString()).slice(0, 5)}</text>
      </svg>
      <div className="bca-legend">
        <span><i className="sea" />Nhà cái + hũ giữ được, cộng dồn: <b className={`bca-net ${netClass(last.net)}`}>{signed(last.net)}</b></span>
        <span><i className="deep" />Tiền bắn mỗi 10 phút</span>
      </div>
    </div>
  )
}
