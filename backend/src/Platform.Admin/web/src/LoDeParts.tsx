import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'

// What Lô Đề's two admin pages share (docs/THIET-KE-LO-DE.md §20.6) — Lô Đề (302, LoDeClassic.tsx) and Lô Đề Nhanh (303,
// LoDeSieuToc.tsx): the board read every few seconds, a sheet laid out prize by prize as the clients lay it out, its lô tô,
// the balls a special is drawn on, and the statistics of a span of business days. Each page brings its game's art.

export const POLL_MS = 3000

/** The prizes of a sheet, from the special prize down (Games.LoDe.SheetLayout): how many numbers each draws, of how many digits. */
export interface Tier {
  prize: number
  count: number
  digits: number
}

const NORTH: ReadonlyArray<Tier> = [
  { prize: 0, count: 1, digits: 5 },
  { prize: 1, count: 1, digits: 5 },
  { prize: 2, count: 2, digits: 5 },
  { prize: 3, count: 6, digits: 5 },
  { prize: 4, count: 4, digits: 4 },
  { prize: 5, count: 6, digits: 4 },
  { prize: 6, count: 3, digits: 3 },
  { prize: 7, count: 4, digits: 2 },
]

const CENTRAL_AND_SOUTH: ReadonlyArray<Tier> = [
  { prize: 0, count: 1, digits: 6 },
  { prize: 1, count: 1, digits: 5 },
  { prize: 2, count: 1, digits: 5 },
  { prize: 3, count: 2, digits: 5 },
  { prize: 4, count: 7, digits: 5 },
  { prize: 5, count: 1, digits: 4 },
  { prize: 6, count: 3, digits: 4 },
  { prize: 7, count: 1, digits: 3 },
  { prize: 8, count: 1, digits: 2 },
]

/** A region's layout: the North (and Lô Đề Nhanh) 27 numbers, the Central and South 18. */
export function tiersOf(region: number): ReadonlyArray<Tier> {
  return region === 1 ? NORTH : CENTRAL_AND_SOUTH
}

export const PRIZE_NAMES = ['Đặc biệt', 'Giải nhất', 'Giải nhì', 'Giải ba', 'Giải tư', 'Giải năm', 'Giải sáu', 'Giải bảy', 'Giải tám']

export const REGION_NAMES: Record<number, string> = { 1: 'Miền Bắc', 2: 'Miền Trung', 3: 'Miền Nam' }

/** How a draw's sheet was decided (game.lode_draw.sheet_from). */
export const SOURCES: Record<number, { name: string; cls: string }> = {
  1: { name: 'Máy quay', cls: 'drawn' },
  2: { name: 'Admin đặt', cls: 'set' },
  3: { name: 'Auto thua', cls: 'auto' },
  4: { name: 'Hai nguồn', cls: 'sources' },
  5: { name: 'Xác nhận tay', cls: 'confirmed' },
}

/** Games.LoDe.BetKind, as the catalogs name it — for a kind whose catalog row the board does not name. */
export const KIND_NAMES: Record<number, string> = {
  1: 'Lô 2 số', 2: 'Lô 3 số', 3: 'Xiên 2', 4: 'Xiên 3', 5: 'Xiên 4', 6: 'Trượt 4', 7: 'Trượt 8', 8: 'Trượt 10',
  9: 'Đầu', 10: 'Đuôi', 11: 'Đề đặc biệt', 12: 'Đề đầu', 13: 'Đầu đuôi', 14: '3 càng', 15: '3 càng đầu', 16: '3 càng đầu đuôi',
}

/** identity.player.label (V034), as the player directory tags it. */
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

export function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

export function signed(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n))
}

/** A compact amount: 1,2tr · 340k · 2,1 tỷ. */
export function short(n: number): string {
  const sign = n < 0 ? '−' : ''
  const a = Math.abs(n)
  const fmt = (v: number, digits: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: digits })
  if (a >= 1e9) return `${sign}${fmt(a / 1e9, 2)} tỷ`
  if (a >= 1e6) return `${sign}${fmt(a / 1e6, a >= 1e8 ? 0 : 1)}tr`
  if (a >= 1e3) return `${sign}${fmt(a / 1e3, a >= 1e5 ? 0 : 1)}k`
  return `${sign}${a}`
}

/** The business day (Asia/Ho_Chi_Minh, UTC+7 all year) of an instant, yyyy-MM-dd. */
export function businessDay(at: number): string {
  return new Date(at + 7 * 3600 * 1000).toISOString().slice(0, 10)
}

export function addDays(day: string, days: number): string {
  return new Date(Date.parse(`${day}T00:00:00Z`) + days * 86_400_000).toISOString().slice(0, 10)
}

/** A day as the page tells it: "Thứ năm, 30/10". */
export function dayName(day: string): string {
  return new Date(`${day}T12:00:00+07:00`).toLocaleDateString('vi-VN', { weekday: 'long', day: '2-digit', month: '2-digit', timeZone: 'Asia/Ho_Chi_Minh' })
}

/** An instant's time of day in Việt Nam: "18:00". */
export function clockOf(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Ho_Chi_Minh' })
}

/** A sheet, prize by prize: the numbers of each tier of its region's layout. */
export function prizesOf(sheet: ReadonlyArray<string>, region: number): ReadonlyArray<{ tier: Tier; numbers: string[] }> {
  let at = 0
  return tiersOf(region).map((tier) => {
    const numbers = sheet.slice(at, at + tier.count)
    at += tier.count
    return { tier, numbers }
  })
}

/** A digit string from the browser's cryptographic generator. */
export function randomDigits(length: number): string {
  const bytes = new Uint8Array(length * 2)
  crypto.getRandomValues(bytes)
  let out = ''
  for (let i = 0; out.length < length && i < bytes.length; i++) {
    if (bytes[i] < 250) out += String(bytes[i] % 10)
  }
  return out.length === length ? out : randomDigits(length)
}

// ---------- reading ----------

/** The board of a game over [from, to], read every few seconds; skew is the database's clock less this browser's. */
export function useLoDeBoard(game: number, from: string, to: string, onExpired: () => void): {
  board: api.LoDeBoard | null
  skew: number
  error: string
  reload: () => void
} {
  const [board, setBoard] = useState<api.LoDeBoard | null>(null)
  const [skew, setSkew] = useState(0)
  const [error, setError] = useState('')
  const [tick, setTick] = useState(0)

  useEffect(() => {
    let alive = true
    async function load(): Promise<void> {
      const sent = Date.now()
      // The server answers no day before the oldest the compaction leaves whole (30 before today, Vietnam time). A range picked days
      // ago asks from that day on, so a page left open keeps reading — the live draws with it; the days before it hold nothing.
      const oldest = addDays(businessDay(sent), -30)
      const result = await api.getLoDeBoard(game, from < oldest ? oldest : from, to)
      if (!alive) {
        return
      }
      if (result.ok) {
        setBoard(result.value)
        setSkew(Date.parse(result.value.now) - (sent + Date.now()) / 2)
        setError('')
      } else if (result.status === 401) {
        onExpired()
      } else {
        setError(result.error === 'bad_request' ? 'Khoảng ngày không hợp lệ: chỉ xem được 30 ngày gần nhất.' : 'Không tải được bảng Lô Đề.')
      }
    }
    void load()
    const timer = window.setInterval(() => void load(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(timer)
    }
  }, [game, from, to, tick, onExpired])

  return { board, skew, error, reload: () => setTick((x) => x + 1) }
}

/** This browser's clock, every <paramref name="ms"/>. */
export function useNow(ms: number): number {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), ms)
    return () => window.clearInterval(h)
  }, [ms])
  return now
}

export type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

export function useToasts(): [Toast[], (kind: Toast['kind'], text: string) => void] {
  const [toasts, setToasts] = useState<Toast[]>([])
  const id = useRef(0)
  function toast(kind: Toast['kind'], text: string): void {
    const at = (id.current += 1)
    setToasts((list) => [...list, { id: at, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === at ? { ...t, leaving: true } : t))), 4200)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== at)), 4500)
  }
  return [toasts, toast]
}

export function Toasts({ list }: { list: Toast[] }): ReactNode {
  return (
    <div className="toasts">
      {list.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
    </div>
  )
}

// ---------- the game's pieces ----------

/** A number on balls, a digit each; a digit not known yet is an empty ball. */
export function Balls({ digits, length, size, hot }: { digits: string; length?: number; size?: 'sm' | 'lg'; hot?: boolean }): ReactNode {
  const shown = (length ?? digits.length) || digits.length
  return (
    <span className={`ld-balls${size ? ` ${size}` : ''}${hot ? ' hot' : ''}`} aria-label={digits || 'chưa có'}>
      {Array.from({ length: shown }, (_, i) => {
        const d = digits[i]
        return <span key={i} className={`ld-ball${d === undefined ? ' empty' : ''}`}>{d ?? ''}</span>
      })}
    </span>
  )
}

/**
 * A sheet as the clients' result panels lay it out: the lowest prize at the top, the special at the foot. label: a prize's
 * lettering (the game's art), or its name as text.
 */
export function SheetView({ sheet, region, label }: { sheet: ReadonlyArray<string>; region: number; label?: (prize: number) => ReactNode }): ReactNode {
  const prizes = [...prizesOf(sheet, region)].reverse()
  return (
    <div className="ld-sheet">
      {prizes.map(({ tier, numbers }) => (
        <div key={tier.prize} className={`ld-prize${tier.prize === 0 ? ' special' : ''}`}>
          <span className="ld-prize-name">{label ? label(tier.prize) : PRIZE_NAMES[tier.prize]}</span>
          <span className={`ld-prize-numbers n${tier.count === 6 ? 3 : Math.min(tier.count, 4)}`}>
            {numbers.map((n, i) => <b key={i}>{n}</b>)}
          </span>
        </div>
      ))}
    </div>
  )
}

/** A sheet's lô tô: for each tens digit, the units of every number's last two digits; the special's in its colour. */
export function LoTo({ sheet }: { sheet: ReadonlyArray<string> }): ReactNode {
  const special = sheet[0]?.slice(-2) ?? ''
  const tails = sheet.map((n) => n.slice(-2))
  return (
    <div className="ld-loto" aria-label="Lô tô">
      <span className="h">Đầu</span>
      <span className="h">Lô tô</span>
      {Array.from({ length: 10 }, (_, head) => {
        const units = tails.filter((t) => t[0] === String(head)).sort()
        return (
          <span key={head} style={{ display: 'contents' }}>
            <span className="head">{head}</span>
            <span className="units">
              {units.length === 0 ? <i>—</i> : units.map((t, i) => <b key={i} className={t === special ? 'special' : ''}>{t[1]}</b>)}
            </span>
          </span>
        )
      })}
    </div>
  )
}

export function SourcePill({ from }: { from: number | null }): ReactNode {
  const s = from ? SOURCES[from] : null
  return <span className={`ld-src ${s?.cls ?? ''}`}>{s?.name ?? '—'}</span>
}

export function DayRange({ from, to, today, onChange }: { from: string; to: string; today: string; onChange: (from: string, to: string) => void }): ReactNode {
  return (
    <div className="ld-range">
      <div className="ld-range-quick">
        <button type="button" className={from === today && to === today ? 'on' : ''} onClick={() => onChange(today, today)}>Hôm nay</button>
        <button type="button" className={from === addDays(today, -6) && to === today ? 'on' : ''} onClick={() => onChange(addDays(today, -6), today)}>7 ngày</button>
        <button type="button" className={from === addDays(today, -29) && to === today ? 'on' : ''} onClick={() => onChange(addDays(today, -29), today)}>30 ngày</button>
      </div>
      <label>Từ <input className="input" type="date" min={addDays(today, -30)} value={from} onChange={(e) => onChange(e.target.value, to)} /></label>
      <label>Đến <input className="input" type="date" min={addDays(today, -30)} value={to} onChange={(e) => onChange(from, e.target.value)} /></label>
    </div>
  )
}

// ---------- the statistics of a span ----------

export function Kpis({ totals }: { totals: api.LoDeTotals }): ReactNode {
  const net = totals.cost - totals.returned
  const margin = totals.cost > 0 ? Math.round((net / totals.cost) * 1000) / 10 : 0
  return (
    <div className="ld-kpis">
      <Kpi label="Kỳ đã trả" value={money(totals.draws)} />
      <Kpi label="Vé" value={money(totals.tickets)} />
      <Kpi label="Người chơi" value={money(totals.players)} />
      <Kpi label="Tiền cược" value={money(totals.cost)} />
      <Kpi label="Tiền trả" value={money(totals.returned)} />
      <Kpi label="Nhà cái" value={<span className={net >= 0 ? 'up' : 'dn'}>{signed(net)}</span>} foot={totals.cost > 0 ? `${margin}% tiền cược` : undefined} accent />
      <Kpi label="Vé đang chờ" value={money(totals.waitingTickets)} foot={money(totals.waitingCost)} />
      <Kpi label="Vé huỷ – hoàn" value={money(totals.voidedTickets)} foot={money(totals.voidedCost)} />
    </div>
  )
}

function Kpi({ label, value, foot, accent }: { label: string; value: ReactNode; foot?: string; accent?: boolean }): ReactNode {
  return (
    <div className={`ld-kpi${accent ? ' accent' : ''}`}>
      <span className="l">{label}</span>
      <span className="v num">{value}</span>
      {foot ? <span className="f num">{foot}</span> : null}
    </div>
  )
}

/** Rows of a span with a share of its money: each kind, stream or station. */
export function Bars({ rows }: { rows: ReadonlyArray<{ key: string; name: ReactNode; tickets: number; cost: number; returned: number; draws?: number }> }): ReactNode {
  const most = Math.max(1, ...rows.map((r) => r.cost))
  if (rows.length === 0) return <div className="ld-empty">Chưa có vé nào đã trả trong khoảng này.</div>
  return (
    <div className="ld-bars">
      {rows.map((r) => {
        const net = r.cost - r.returned
        return (
          <div key={r.key} className="ld-bar">
            <span className="n">{r.name}</span>
            <span className="track"><i style={{ width: `${Math.max(2, Math.round((r.cost / most) * 100))}%` }} /></span>
            <span className="m num">{r.draws !== undefined ? `${money(r.draws)} kỳ · ` : ''}{money(r.tickets)} vé · {short(r.cost)}</span>
            <span className={`net num ${net >= 0 ? 'up' : 'dn'}`}>{signed(net)}</span>
          </div>
        )
      })}
    </div>
  )
}

export function kindRows(kinds: ReadonlyArray<api.LoDeKindRow>): ReadonlyArray<{ key: string; name: ReactNode; tickets: number; cost: number; returned: number }> {
  return kinds.map((k) => ({ key: String(k.betKind), name: k.name ?? KIND_NAMES[k.betKind] ?? `Loại ${k.betKind}`, tickets: k.tickets, cost: k.cost, returned: k.returned }))
}

/** The players who won or lost most, the three first with the game's medals. */
export function TopPlayers({ players, medals }: { players: ReadonlyArray<api.LoDePlayerRow>; medals: ReadonlyArray<string> }): ReactNode {
  if (players.length === 0) return <div className="ld-empty">Chưa có người chơi nào trong khoảng này.</div>
  const ranked = [...players].sort((a, b) => (b.returned - b.cost) - (a.returned - a.cost))
  return (
    <div className="table-wrap">
      <table className="tbl compact ld-top">
        <thead><tr><th>#</th><th>Người chơi</th><th className="num">Vé</th><th className="num">Tiền cược</th><th className="num">Tiền trả</th><th className="num">Lãi / lỗ</th></tr></thead>
        <tbody>
          {ranked.map((p, i) => {
            const net = p.returned - p.cost
            const tag = p.test ? LABELS[6] : p.label !== null ? LABELS[p.label] : undefined
            return (
              <tr key={p.id}>
                <td className="rank">{i < 3 && net > 0 ? <img src={medals[i]} alt={`Hạng ${i + 1}`} /> : <span>{i + 1}</span>}</td>
                <td>
                  <div className="nmcell">
                    <span className={`tag ${tag?.cls ?? 'user'}`}>{tag?.name ?? 'USER'}</span>
                    <span className="u" title={p.name}>{p.name}</span>
                  </div>
                  <span className="muted-sm">@{p.username} · #{p.id}</span>
                </td>
                <td className="num">{money(p.tickets)}</td>
                <td className="num">{money(p.cost)}</td>
                <td className="num">{money(p.returned)}</td>
                <td className={`num ${net >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{signed(net)}</td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
