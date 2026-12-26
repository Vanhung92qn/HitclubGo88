import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent, ReactNode } from 'react'
import * as api from './api'
import './aviatorclassic.css'

// Aviator Classic (gid 2506, the Hitclub and Go88 clients' vgmn_221), the admin page, version 2: the round running on the client's
// own art, the crash lever and the jackpot; who bet and what each one won or lost — this round, any past round, the business day.
// Auto-lose is set on the Auto thua page alone (the owner, 2026-11-08).
// Rates are whole hundredths on the wire (1.05 is 105). Money is the real players' alone: the virtual table's guests write no row.
// The art is the Go88 client's own (public/aviatorclassic, SOURCES.md); the rate colours are its history chips' (rateColor).
// Classic's numbers (Games.Aviator.Classic.ClassicRules, docs/cong/go88/HOP-DONG-AVIATOR.md §8): the curve e^(0.06 s) up to ×2,000;
// ordinary rounds held at ×900, the most the lever sets (CrashLevers.IsCrashRate); a jackpot only on the admin's ask, popping as the
// plane passes ×1,000, its bets still open losing.
const GID = 2506
// As the other games' boards: the host allows 60 requests a minute from an address, and a refused poll leaves the board standing still.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
// The server's own lead (CrashLevers.LeastLeadMs); the page adds a little for the way there.
const LEAD_MS = 1000
const WAY_THERE_MS = 300
const ART = '/aviatorclassic/'

const CRASH_PRESETS = [101, 120, 150, 200, 300, 500, 1000, 2000, 5000, 10000, 50000, 90000]
// The lever's ceiling: Classic's ordinary rounds' (ClassicRules.OrdinaryCeiling), ×900. The server refuses above it.
const CEILING = 90000
// An asked round pops its jackpot as the plane passes it (the client's mOdd, ClassicJackpotFlight).
const JACKPOT_RATE = 100000
const ROAD_SHOWN = 24

const KIND_NAMES: Record<number, string> = { 1: 'Đặt trước khi bay', 2: 'Đổi giữa chuyến', 3: 'Auto thua' }
const ORDER_NAMES: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const ASK_NAMES: Record<number, string> = { 1: 'Chờ cất cánh', 2: 'Đã nổ', 3: 'Đã huỷ' }
// The effective label coalesce(label, kind) (V034): the player directory's names.
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  4: { name: 'MKT', cls: 'mkt' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Numbers
// ---------------------------------------------------------------------------------------------------------------------------------

function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}
function signed(n: number): string {
  return n > 0 ? `+${fmt(n)}` : n < 0 ? `−${fmt(-n)}` : '0'
}
function compact(n: number): string {
  const a = Math.abs(n)
  const sign = n < 0 ? '−' : ''
  const short = (v: number) => v.toLocaleString('vi-VN', { maximumFractionDigits: v >= 100 ? 0 : v >= 10 ? 1 : 2 })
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
function rateText(rate: number): string {
  return `×${(rate / 100).toFixed(2)}`
}
// The client's history chips by rate (PopupLSPAviator.setColorLSP: below ×1.5, 3, 5, 8, 15, 50, then above; the chips of
// MainAviator.fire's listColor in that order): grey, blue, violet, green, yellow, orange, red — each the mean colour of its chip's art.
function rateColor(rate: number): string {
  const r = rate / 100
  return r < 1.5 ? '#7d7d7d' : r < 3 ? '#515ec7' : r < 5 ? '#8746bc' : r < 8 ? '#70c508' : r < 15 ? '#d8ba15' : r < 50 ? '#d35e16' : '#c82a1e'
}
// Classic's curve, for the display only (ClassicRules.Curve: e^(0.06 s), no damping, up to ×2,000): what is paid is decided on the server.
function rateAt(ms: number): number {
  if (ms <= 0) return 100
  return Math.min(200000, Math.floor(100 * Math.exp(0.06 * (ms / 1000))))
}
// The same curve unrounded: what the page draws, so a slow climb is a line, not a staircase of hundredths.
function rateSmooth(ms: number): number {
  if (ms <= 0) return 100
  return Math.min(200000, 100 * Math.exp(0.06 * (ms / 1000)))
}
function timeText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}
// "2", "2.5", "2,50" to whole hundredths; null when it is not a crash point.
function parseRate(text: string): number | null {
  const value = Number(text.trim().replace(',', '.'))
  if (!Number.isFinite(value)) return null
  const rate = Math.round(value * 100)
  return rate >= 100 && rate <= CEILING ? rate : null
}
// A round number of steps over a range: 1, 2 or 5 times a power of ten.
function niceStep(range: number, target: number): number {
  const raw = Math.max(range, 1e-9) / target
  const pow = Math.pow(10, Math.floor(Math.log10(raw)))
  const n = raw / pow
  return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10) * pow
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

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

// A player's initial: the page copies no avatar art (the client's are its lobby's, not the game's).
function Initial({ name }: { name: string }): ReactNode {
  return (
    <span className="avc-ava" aria-hidden="true">
      {(name.trim()[0] ?? '?').toUpperCase()}
    </span>
  )
}

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? LABELS[1]
  return <span className={`avc-tag ${l.cls}`}>{l.name}</span>
}

function Who({ playerId, name, username, label }: { playerId: number; name: string; username: string | null; label: number }): ReactNode {
  return (
    <div className="avc-who">
      <Initial name={name} />
      <div className="avc-who-text">
        <div className="avc-who-name">
          <span>{name}</span>
          <Tag label={label} />
        </div>
        <div className="avc-who-id">{username ?? `#${playerId}`}</div>
      </div>
    </div>
  )
}

function RateChip({ rate, jackpot, steered, onClick, title }: { rate: number; jackpot?: boolean; steered?: boolean; onClick?: () => void; title?: string }): ReactNode {
  const cls = `avc-chip${jackpot ? ' jackpot' : ''}${steered ? ' steered' : ''}${onClick ? ' link' : ''}`
  const body = (
    <>
      {jackpot ? (
        <span className="avc-chip-jp" aria-hidden="true">
          ★
        </span>
      ) : null}
      <span>{(rate / 100).toFixed(2)}x</span>
    </>
  )
  // The chip's colour is the client's for the rate: set through the CSSOM (React's style), which the admin CSP allows.
  const paint = { background: rateColor(rate) }
  return onClick ? (
    <button type="button" className={cls} style={paint} onClick={onClick} title={title}>
      {body}
    </button>
  ) : (
    <span className={cls} style={paint} title={title}>
      {body}
    </span>
  )
}

function Net({ value, approx }: { value: number; approx?: boolean }): ReactNode {
  return (
    <span className={`avc-net ${netClass(value)}${approx ? ' approx' : ''}`}>
      {approx ? '≈ ' : ''}
      {signed(value)}
    </span>
  )
}

function PanelTitle({ children, aside }: { children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="avc-ptitle">
      <h2>
        <span>{children}</span>
      </h2>
      {aside ? <div className="avc-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Bettors: one row a player, its two panels inside
// ---------------------------------------------------------------------------------------------------------------------------------

type Group = {
  playerId: number
  name: string
  username: string | null
  label: number
  bets: api.AviatorBet[]
  staked: number // every bet not refunded: the money the round took
  won: number // what cashed-out bets paid
  refunded: number
  share: number // its share of the round's pop, paid by the house
  open: number // bets still on the plane
  potential: number // what those would pay at the live rate
}

function groupsOf(bets: api.AviatorBet[], shares: api.AviatorShare[], liveRate: number | null): Group[] {
  const byPlayer = new Map<number, Group>()
  for (const b of bets) {
    let g = byPlayer.get(b.playerId)
    if (!g) {
      g = { playerId: b.playerId, name: b.name, username: b.username, label: b.label, bets: [], staked: 0, won: 0, refunded: 0, share: 0, open: 0, potential: 0 }
      byPlayer.set(b.playerId, g)
    }
    g.bets.push(b)
    if (b.status === 4) {
      g.refunded += b.stake
    } else {
      g.staked += b.stake
    }
    if (b.status === 2) g.won += b.won ?? 0
    if (b.status === 1) {
      g.open += 1
      if (liveRate !== null) g.potential += Math.floor((b.stake * liveRate) / 100)
    }
  }
  for (const s of shares) {
    const g = byPlayer.get(s.playerId)
    if (g) g.share += s.won
  }
  return [...byPlayer.values()].sort((a, b) => b.staked - a.staked || a.playerId - b.playerId)
}

// One panel's bet as a line: its stake, how it was to leave, what became of it.
function BetLine({ bet, phase, liveRate }: { bet: api.AviatorBet; phase: 'betting' | 'flying' | 'over'; liveRate: number | null }): ReactNode {
  let state: ReactNode
  let cls: string
  if (bet.status === 2) {
    cls = bet.jackpot ? 'jackpot' : 'won'
    state = (
      <>
        {bet.jackpot ? 'Thắng nhờ hũ' : bet.auto ? 'Tự chốt' : 'Chốt tay'} <b style={{ color: rateColor(bet.cashRate ?? 100) }}>{rateText(bet.cashRate ?? 100)}</b> → {fmt(bet.won ?? 0)}
      </>
    )
  } else if (bet.status === 3) {
    cls = 'lost'
    state = <>Thua</>
  } else if (bet.status === 4) {
    cls = 'refund'
    state = <>Hoàn cược</>
  } else if (phase === 'betting') {
    cls = 'placed'
    state = <>Đã đặt</>
  } else if (phase === 'flying' && liveRate !== null) {
    cls = 'flying'
    state = <>Đang bay · chốt lúc này được {fmt(Math.floor((bet.stake * liveRate) / 100))}</>
  } else {
    cls = 'placed'
    state = <>Chờ chốt</>
  }
  return (
    <div className={`avc-bet ${cls}`}>
      <span className="avc-bet-panel">Ô {bet.panel}</span>
      <span className="avc-bet-stake">{fmt(bet.stake)}</span>
      <span className="avc-bet-auto">{bet.autoRate !== null ? `tự chốt ${rateText(bet.autoRate)}` : 'chốt tay'}</span>
      <span className="avc-bet-state">{state}</span>
    </div>
  )
}

function Bettors({
  bets,
  shares,
  liveRate,
  phase,
  empty,
}: {
  bets: api.AviatorBet[]
  shares: api.AviatorShare[]
  liveRate: number | null
  phase: 'betting' | 'flying' | 'over'
  empty: string
}): ReactNode {
  const groups = useMemo(() => groupsOf(bets, shares, liveRate), [bets, shares, liveRate])
  const total = groups.reduce(
    (t, g) => ({ staked: t.staked + g.staked, won: t.won + g.won, share: t.share + g.share }),
    { staked: 0, won: 0, share: 0 },
  )
  const anyOpen = groups.some((g) => g.open > 0)
  return (
    <div className="avc-tablewrap">
      <table className="avc-table">
        <thead>
          <tr>
            <th>Người chơi</th>
            <th>Lệnh cược (Ô 1 · Ô 2)</th>
            <th className="num">Tổng cược</th>
            <th className="num">Nhận</th>
            <th className="num">Hũ</th>
            <th className="num">Lãi / lỗ</th>
          </tr>
        </thead>
        <tbody>
          {groups.map((g) => {
            const approx = g.open > 0
            const net = approx ? (liveRate !== null ? g.won + g.share + g.potential - g.staked : null) : g.won + g.share - g.staked
            return (
              <tr key={g.playerId}>
                <td>
                  <Who playerId={g.playerId} name={g.name} username={g.username} label={g.label} />
                </td>
                <td>
                  <div className="avc-bets">
                    {g.bets.map((b) => (
                      <BetLine key={b.id} bet={b} phase={phase} liveRate={liveRate} />
                    ))}
                  </div>
                </td>
                <td className="num">
                  {fmt(g.staked)}
                  {g.refunded > 0 ? <div className="avc-sub">hoàn {fmt(g.refunded)}</div> : null}
                </td>
                <td className="num">{g.won > 0 ? fmt(g.won) : '—'}</td>
                <td className="num">{g.share > 0 ? <span className="avc-gold">{fmt(g.share)}</span> : '—'}</td>
                <td className="num">
                  {net === null ? <span className="avc-net flat">đang chờ</span> : <Net value={net} approx={approx} />}
                  {approx ? <div className="avc-sub">còn {g.open} lệnh trên máy bay</div> : null}
                </td>
              </tr>
            )
          })}
          {groups.length === 0 ? (
            <tr>
              <td colSpan={6} className="avc-empty-row">
                {empty}
              </td>
            </tr>
          ) : null}
        </tbody>
        {groups.length > 0 ? (
          <tfoot>
            <tr>
              <td>
                {groups.length} người chơi · {bets.length} lệnh
              </td>
              <td />
              <td className="num">{fmt(total.staked)}</td>
              <td className="num">{fmt(total.won)}</td>
              <td className="num">{total.share > 0 ? fmt(total.share) : '—'}</td>
              <td className="num">{anyOpen ? <span className="avc-net flat">đang bay</span> : <Net value={total.won + total.share - total.staked} />}</td>
            </tr>
          </tfoot>
        ) : null}
      </table>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The flight: the round's curve as the admin sees it — with the crash the players do not know
// ---------------------------------------------------------------------------------------------------------------------------------

function FlightChart({ round, serverNow }: { round: NonNullable<api.AviatorTable['round']>; serverNow: number }): ReactNode {
  const [box, width] = useWidth(680)
  const W = Math.max(320, width)
  const H = 260
  const L = 46
  const R = 18
  const T = 16
  const B = 28
  const flyingAt = round.flyingAt ? Date.parse(round.flyingAt) : null
  const crashAt = round.crashAt ? Date.parse(round.crashAt) : null

  if (flyingAt === null) {
    const opens = Date.parse(round.opensAt)
    const closes = Date.parse(round.closesAt)
    const left = Math.max(0, closes - serverNow)
    const part = round.status === 1 && closes > opens ? Math.min(1, Math.max(0, (serverNow - opens) / (closes - opens))) : 1
    return (
      <div ref={box} className="avc-flight">
      <div className="avc-flight-wait">
        <img className="avc-flight-wait-plane" src={`${ART}plane.png`} alt="" />
        <div className="avc-flight-wait-text">
          {round.status === 1 ? (
            <>
              <span className="avc-kicker">Đang nhận cược</span>
              <b>Cất cánh sau {Math.ceil(left / 1000)} giây</b>
            </>
          ) : round.status === 2 ? (
            <>
              <span className="avc-kicker">Đã khoá cược</span>
              <b>Máy bay đang cất cánh…</b>
            </>
          ) : (
            <>
              <span className="avc-kicker">Ván bị huỷ</span>
              <b>Hoàn cược cho mọi người</b>
            </>
          )}
        </div>
        <div className="avc-meter" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(part * 100)} aria-label="Thời gian nhận cược">
          <span style={{ width: `${part * 100}%` }} />
        </div>
      </div>
      </div>
    )
  }

  const crashed = round.status === 3 || (crashAt !== null && crashAt <= serverNow)
  const tNow = crashed ? (round.crashMs ?? Math.max(0, serverNow - flyingAt)) : Math.max(0, serverNow - flyingAt)
  const rNow = crashed && round.crashRate !== null ? round.crashRate : rateAt(tNow)
  const tMax = Math.max(8000, tNow * 1.16)
  const rTop = Math.max(200, Math.ceil(rNow * 1.22))
  const x = (t: number) => L + (t / tMax) * (W - L - R)
  const y = (r: number) => H - B - ((r - 100) / (rTop - 100)) * (H - T - B)

  const steps = 72
  const pts: Array<[number, number]> = []
  for (let i = 0; i <= steps; i++) {
    const t = (tNow * i) / steps
    pts.push([x(t), y(i === steps ? rNow : rateSmooth(t))])
  }
  const line = pts.map(([px, py], i) => `${i === 0 ? 'M' : 'L'}${px.toFixed(1)},${py.toFixed(1)}`).join('')
  const area = `${line}L${pts[pts.length - 1][0].toFixed(1)},${(H - B).toFixed(1)}L${L},${H - B}Z`

  const yStep = niceStep((rTop - 100) / 100, 4)
  const yTicks: number[] = []
  for (let v = Math.ceil(1 / yStep) * yStep; v <= rTop / 100 + 1e-9; v += yStep) yTicks.push(Math.round(v * 100) / 100)
  const xStep = niceStep(tMax / 1000, 5)
  const xTicks: number[] = []
  for (let s = 0; s <= tMax / 1000 + 1e-9; s += xStep) xTicks.push(Math.round(s * 10) / 10)

  const [tx, ty] = pts[pts.length - 1]
  const [px, py] = pts[Math.max(0, pts.length - 4)]
  const angle = (Math.atan2(ty - py, tx - px) * 180) / Math.PI
  // The crash the server holds for this flight: what the admin sees and the players do not.
  const crashRate = !crashed ? round.crashRate : null
  const crashInView = crashRate !== null && crashRate <= rTop
  // An asked round's pop, as the plane passes ×1,000: shown while it flies, once the chart reaches it.
  const jackpotInView = round.jackpot && !crashed && JACKPOT_RATE <= rTop

  return (
    <div ref={box} className="avc-flight">
    <svg className="avc-flight-svg" width={W} height={H} viewBox={`0 0 ${W} ${H}`} role="img" aria-label={crashed ? `Đã nổ ở ${rateText(rNow)}` : `Đang bay ${rateText(rNow)}`}>
      <defs>
        <linearGradient id="avcFlightWash" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0" stopColor={rateColor(rNow)} stopOpacity=".28" />
          <stop offset="1" stopColor={rateColor(rNow)} stopOpacity="0" />
        </linearGradient>
      </defs>
      {yTicks.map((v) => (
        <g key={`y${v}`}>
          <line className="avc-grid" x1={L} x2={W - R} y1={y(v * 100)} y2={y(v * 100)} />
          <text className="avc-axis" x={L - 8} y={y(v * 100) + 4} textAnchor="end">
            {v.toLocaleString('vi-VN', { maximumFractionDigits: 2 })}x
          </text>
        </g>
      ))}
      {xTicks.map((s) => (
        <text key={`x${s}`} className="avc-axis" x={x(s * 1000)} y={H - 8} textAnchor="middle">
          {s}s
        </text>
      ))}
      <line className="avc-baseline" x1={L} x2={W - R} y1={H - B} y2={H - B} />
      <path d={area} fill="url(#avcFlightWash)" />
      <path d={line} className="avc-flight-line" stroke={rateColor(rNow)} />
      {crashInView && crashRate !== null ? (
        <g className="avc-crashline">
          <line x1={L} x2={W - R} y1={y(crashRate)} y2={y(crashRate)} />
          <text x={W - R - 4} y={y(crashRate) - 6} textAnchor="end">
            Nổ ở {rateText(crashRate)}
          </text>
        </g>
      ) : null}
      {crashRate !== null && !crashInView ? (
        <text className="avc-crashnote" x={W - R - 4} y={T + 12} textAnchor="end">
          Nổ ở {rateText(crashRate)} ↑
        </text>
      ) : null}
      {jackpotInView ? (
        <g className="avc-jpline">
          <line x1={L} x2={W - R} y1={y(JACKPOT_RATE)} y2={y(JACKPOT_RATE)} />
          <text x={L + 6} y={y(JACKPOT_RATE) - 6}>
            Nổ hũ ở {rateText(JACKPOT_RATE)}
          </text>
        </g>
      ) : null}
      {crashed ? (
        <g className="avc-burst">
          <circle cx={tx} cy={ty} r="15" />
          <circle cx={tx} cy={ty} r="6" />
        </g>
      ) : (
        <image href={`${ART}plane.png`} x={tx - 52} y={ty - 17} width="64" height="34" transform={`rotate(${angle.toFixed(1)} ${tx.toFixed(1)} ${ty.toFixed(1)})`} />
      )}
    </svg>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The house over the business day: one line, cumulative, against zero
// ---------------------------------------------------------------------------------------------------------------------------------

type CurvePoint = api.AviatorDay['rounds'][number] & { net: number; cum: number }

function HouseCurve({ rounds }: { rounds: api.AviatorDay['rounds'] }): ReactNode {
  const [hover, setHover] = useState<number | null>(null)
  const svg = useRef<SVGSVGElement>(null)
  const [box, width] = useWidth(760)
  const series = useMemo<CurvePoint[]>(() => {
    let cum = 0
    return rounds.map((r) => {
      const net = r.stake - r.won - r.jackpotPaid
      cum += net
      return { ...r, net, cum }
    })
  }, [rounds])

  if (series.length < 2) {
    return <p className="avc-empty">Cần ít nhất hai ván có người cược trong ngày để vẽ đường lãi lỗ.</p>
  }

  const W = Math.max(360, width)
  const H = 240
  const L = 66
  const R = 86
  const T = 14
  const B = 26
  const values = series.map((p) => p.cum)
  const lo = Math.min(0, ...values)
  const hi = Math.max(0, ...values)
  const step = niceStep(hi - lo || 1, 4)
  const bottom = Math.floor(lo / step) * step
  const top = Math.ceil(hi / step) * step || step
  const x = (i: number) => L + (i / (series.length - 1)) * (W - L - R)
  const y = (v: number) => H - B - ((v - bottom) / (top - bottom)) * (H - T - B)
  const ticks: number[] = []
  for (let v = bottom; v <= top + step / 2; v += step) ticks.push(v)
  const line = series.map((p, i) => `${i === 0 ? 'M' : 'L'}${x(i).toFixed(1)},${y(p.cum).toFixed(1)}`).join('')
  const area = `${line}L${x(series.length - 1).toFixed(1)},${y(0).toFixed(1)}L${x(0).toFixed(1)},${y(0).toFixed(1)}Z`
  const last = series[series.length - 1]
  const shown = hover !== null ? series[hover] : null

  function pick(e: ReactPointerEvent<SVGSVGElement>): void {
    const box = svg.current?.getBoundingClientRect()
    if (!box) return
    const px = ((e.clientX - box.left) / box.width) * W
    const i = Math.round(((px - L) / (W - L - R)) * (series.length - 1))
    setHover(Math.max(0, Math.min(series.length - 1, i)))
  }
  function keys(e: ReactKeyboardEvent<SVGSVGElement>): void {
    if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
      e.preventDefault()
      const d = e.key === 'ArrowLeft' ? -1 : 1
      setHover((h) => Math.max(0, Math.min(series.length - 1, (h ?? series.length - 1) + d)))
    }
  }

  return (
    <div ref={box} className="avc-curve">
      <svg
        ref={svg}
        className="avc-curve-svg"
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
            <line className={v === 0 ? 'avc-baseline' : 'avc-grid'} x1={L} x2={W - R} y1={y(v)} y2={y(v)} />
            <text className="avc-axis" x={L - 8} y={y(v) + 4} textAnchor="end">
              {compact(v)}
            </text>
          </g>
        ))}
        <path d={area} className="avc-curve-wash" />
        <path d={line} className="avc-curve-line" />
        <circle cx={x(series.length - 1)} cy={y(last.cum)} r="4.5" className="avc-curve-dot" />
        <text className="avc-curve-end" x={x(series.length - 1) + 10} y={y(last.cum) + 4}>
          {compactSigned(last.cum)}
        </text>
        {hover !== null && shown ? (
          <g>
            <line className="avc-crosshair" x1={x(hover)} x2={x(hover)} y1={T} y2={H - B} />
            <circle cx={x(hover)} cy={y(shown.cum)} r="4.5" className="avc-curve-dot" />
          </g>
        ) : null}
        <text className="avc-axis" x={L} y={H - 7}>
          #{series[0].gn}
        </text>
        <text className="avc-axis" x={W - R} y={H - 7} textAnchor="end">
          #{last.gn}
        </text>
      </svg>
      {shown && hover !== null ? (
        <div className="avc-tip" style={{ left: `${(x(hover) / W) * 100}%` }}>
          <b>{signed(shown.cum)}</b>
          <span>cộng dồn tới ván #{shown.gn}</span>
          <span>
            ván này {signed(shown.net)} · {shown.crashRate !== null ? rateText(shown.crashRate) : 'huỷ'} · {shown.players} người
          </span>
        </div>
      ) : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The business day's players
// ---------------------------------------------------------------------------------------------------------------------------------

type PlayerSort = 'stake' | 'net' | 'won' | 'rounds' | 'jackpot'

function PlayersToday({ players }: { players: api.AviatorDay['players'] }): ReactNode {
  const [sort, setSort] = useState<PlayerSort>('stake')
  const [desc, setDesc] = useState(true)
  const rows = useMemo(() => {
    const keyed = players.map((p) => ({ ...p, net: p.won + p.jackpot - p.stake }))
    const key = (p: (typeof keyed)[number]) =>
      sort === 'stake' ? p.stake : sort === 'net' ? p.net : sort === 'won' ? p.won : sort === 'rounds' ? p.rounds : p.jackpot
    return keyed.sort((a, b) => (desc ? key(b) - key(a) : key(a) - key(b)) || a.playerId - b.playerId)
  }, [players, sort, desc])

  function head(k: PlayerSort, text: string): ReactNode {
    const on = sort === k
    return (
      <th className="num" aria-sort={on ? (desc ? 'descending' : 'ascending') : 'none'}>
        <button
          type="button"
          className={`avc-sort${on ? ' on' : ''}`}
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
    <div className="avc-tablewrap">
      <table className="avc-table">
        <thead>
          <tr>
            <th className="rank">#</th>
            <th>Người chơi</th>
            {head('rounds', 'Ván')}
            <th className="num">Thắng / thua</th>
            {head('stake', 'Tổng cược')}
            {head('won', 'Nhận')}
            {head('jackpot', 'Hũ')}
            {head('net', 'Lãi / lỗ')}
            <th className="num">Chốt cao nhất</th>
            <th className="num">Lần cuối</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((p, i) => (
            <tr key={p.playerId}>
              <td className="rank">{i < 3 ? <span className={`avc-medal m${i + 1}`}>{i + 1}</span> : i + 1}</td>
              <td>
                <Who playerId={p.playerId} name={p.name} username={p.username} label={p.label} />
              </td>
              <td className="num">{fmt(p.rounds)}</td>
              <td className="num">
                <span className="avc-wl">
                  <span className="up">{p.wins}</span> / <span className="down">{p.losses}</span>
                </span>
                {p.refunded > 0 ? <div className="avc-sub">hoàn {fmt(p.refunded)}</div> : null}
              </td>
              <td className="num">{fmt(p.stake)}</td>
              <td className="num">{fmt(p.won)}</td>
              <td className="num">{p.jackpot > 0 ? <span className="avc-gold">{fmt(p.jackpot)}</span> : '—'}</td>
              <td className="num">
                <Net value={p.net} />
              </td>
              <td className="num">{p.bestRate !== null ? <RateChip rate={p.bestRate} /> : '—'}</td>
              <td className="num avc-dim">{timeText(p.lastAt)}</td>
            </tr>
          ))}
          {rows.length === 0 ? (
            <tr>
              <td colSpan={10} className="avc-empty-row">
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
  const [detail, setDetail] = useState<api.AviatorRoundDetail | null>(null)
  const [missing, setMissing] = useState(false)
  const closeRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    let alive = true
    setDetail(null)
    setMissing(false)
    void (async () => {
      const r = await api.getAviatorRound(GID, gn)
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
    const k = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', k)
    return () => window.removeEventListener('keydown', k)
  }, [onClose])

  const r = detail?.round ?? null
  const stake = (detail?.bets ?? []).filter((b) => b.status !== 4).reduce((s, b) => s + b.stake, 0)
  const won = (detail?.bets ?? []).reduce((s, b) => s + (b.status === 2 ? (b.won ?? 0) : 0), 0)
  const shares = (detail?.shares ?? []).reduce((s, x) => s + x.won, 0)
  const settled = r?.status === 3 || r?.status === 4

  return (
    <div className="avc-drawer-back" role="presentation" onClick={onClose}>
      <aside className="avc-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${gn}`} onClick={(e) => e.stopPropagation()}>
        <header className="avc-drawer-head">
          <div>
            <span className="avc-kicker">Chi tiết ván</span>
            <h3>#{gn}</h3>
          </div>
          {r?.crashRate != null ? <RateChip rate={r.crashRate} jackpot={r.jackpot} /> : null}
          <button ref={closeRef} type="button" className="avc-x" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {missing ? <p className="avc-empty">Không đọc được ván này (ván cũ có thể đã được nén).</p> : null}
        {!detail && !missing ? <p className="avc-empty">Đang tải…</p> : null}
        {detail && r ? (
          <>
            <div className="avc-drawer-meta">
              <span>{r.flyingAt ? `Cất cánh ${timeText(r.flyingAt)}` : `Mở ${timeText(r.opensAt)}`}</span>
              {r.settledAt ? <span>Kết thúc {timeText(r.settledAt)}</span> : null}
              {r.voidedAt ? <span className="avc-badge refund">Huỷ, hoàn cược {timeText(r.voidedAt)}</span> : null}
              {r.jackpot ? <span className="avc-badge jackpot">Nổ hũ</span> : null}
              {detail.levers.some((l) => l.status === 2) ? <span className="avc-badge steered">Có can thiệp</span> : null}
            </div>
            <div className="avc-minis">
              <div>
                <span>Tổng cược</span>
                <b>{fmt(stake)}</b>
              </div>
              <div>
                <span>Trả thưởng</span>
                <b>{fmt(won)}</b>
              </div>
              <div>
                <span>Hũ trả người thật</span>
                <b className="avc-gold">{fmt(shares)}</b>
              </div>
              <div>
                <span>Nhà cái</span>
                <b>{settled ? <Net value={stake - won - shares} /> : 'chưa kết'}</b>
              </div>
            </div>
            <Bettors bets={detail.bets} shares={detail.shares} liveRate={null} phase={settled ? 'over' : 'flying'} empty="Ván này không có người thật cược." />
            {detail.pop ? (
              <div className="avc-drawer-block">
                <h4>Nổ hũ</h4>
                <p>
                  Hũ <b className="avc-gold">{fmt(detail.pop.amount)}</b> chia cho {fmt(detail.pop.shares)} người cược (người thật {fmt(detail.pop.realShares)}), hẹn bởi{' '}
                  {detail.pop.askedBy} lúc {timeText(detail.pop.askedAt)}.
                </p>
              </div>
            ) : null}
            <div className="avc-drawer-block">
              <h4>Cần gạt của ván</h4>
              {detail.levers.length === 0 ? (
                <p className="avc-dim">Không có: điểm nổ rút ngẫu nhiên.</p>
              ) : (
                <ul className="avc-log">
                  {detail.levers.map((l) => (
                    <li key={l.id}>
                      <span className={`avc-dot k${l.kind}`} aria-hidden="true" />
                      <div>
                        <b>{KIND_NAMES[l.kind]}</b> {l.fromRate !== null ? `${rateText(l.fromRate)} → ` : ''}
                        {rateText(l.crashRate)} · {ORDER_NAMES[l.status]}
                        <div className="avc-dim">
                          {l.createdBy} · {timeText(l.createdAt)}
                          {l.reason ? ` · ${l.reason}` : ''}
                        </div>
                      </div>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </>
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

export default function AviatorClassic({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.AviatorTable | null>(null)
  const [day, setDay] = useState<api.AviatorDay | null>(null)
  const [denied, setDenied] = useState(false)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [now, setNow] = useState(() => Date.now())
  const [rateDraft, setRateDraft] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [opened, setOpened] = useState<number | null>(null)
  const [curveTable, setCurveTable] = useState(false)
  const [shown, setShown] = useState<HistoryFilter>('all')
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  // Stable: the drawer's effects hang on it, and the page renders ten times a second.
  const closeDrawer = useCallback(() => setOpened(null), [])

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getAviatorTable(GID)
      if (!alive) return
      if (t.ok) {
        setTable(t.value)
        setSkew(new Date(t.value.now).getTime() - (sent + Date.now()) / 2)
      } else if (t.status === 401) {
        onExpired()
      } else if (t.status === 403) {
        setDenied(true)
      }
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [reload, onExpired])

  // The day again when a round settles, and every DAY_POLL_MS besides.
  const newestGn = table?.history[0]?.gn ?? null
  useEffect(() => {
    let alive = true
    async function load(): Promise<void> {
      const d = await api.getAviatorDay(GID)
      if (!alive) return
      if (d.ok) setDay(d.value)
      else if (d.status === 401) onExpired()
    }
    void load()
    const h = window.setInterval(() => void load(), DAY_POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [newestGn, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 100)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 6000)
  }

  const serverNow = now + skew
  const round = table?.round ?? null
  const bets = table?.bets ?? []
  const shares = table?.shares ?? []
  const pending = table?.pending ?? null
  const lever = table?.lever ?? null
  const history = table?.history ?? []
  const jackpot = table?.jackpot ?? null
  const flying = round?.status === 2 && round.flyingAt !== null && round.crashAt !== null && new Date(round.crashAt).getTime() > serverNow
  const flownMs = flying && round?.flyingAt ? serverNow - new Date(round.flyingAt).getTime() : 0
  const liveRate = flying ? rateAt(flownMs) : null
  const leastRate = flying ? rateAt(flownMs + LEAD_MS + WAY_THERE_MS) + 1 : null
  const crashed = round?.status === 3 || (round?.status === 2 && round.crashAt !== null && new Date(round.crashAt).getTime() <= serverNow)
  const live = round !== null && (round.status === 1 || (round.status === 2 && !crashed))
  const betting = round?.status === 1 && new Date(round.closesAt).getTime() > serverNow + 1000
  const phase: 'betting' | 'flying' | 'over' = round?.status === 1 ? 'betting' : flying ? 'flying' : 'over'

  const staked = bets.filter((b) => b.status !== 4).reduce((sum, b) => sum + b.stake, 0)
  const paid = bets.reduce((sum, b) => sum + (b.status === 2 ? (b.won ?? 0) : 0), 0)
  const shared = shares.reduce((sum, s) => sum + s.won, 0)
  const openBets = bets.filter((b) => b.status === 1)
  const inTheAir = openBets.reduce((sum, b) => sum + b.stake, 0)
  const players = new Set(bets.map((b) => b.playerId)).size
  const lowestAuto = openBets.reduce<number | null>((low, b) => (b.autoRate !== null && (low === null || b.autoRate < low) ? b.autoRate : low), null)
  const houseRound = staked - paid - shared

  const state = !round
    ? { cls: 'idle', text: 'Chờ ván đầu tiên' }
    : round.status === 1
      ? { cls: 'betting', text: 'Đang nhận cược' }
      : flying
        ? { cls: 'flying', text: 'Đang bay' }
        : crashed
          ? { cls: 'crashed', text: round.status === 3 ? 'Đã nổ · đã trả' : 'Đã nổ' }
          : round.status === 2
            ? { cls: 'betting', text: 'Đang cất cánh' }
            : { cls: 'idle', text: 'Đang huỷ, hoàn cược' }

  const bigRate = flying && liveRate !== null ? liveRate : crashed && round?.crashRate != null ? round.crashRate : null
  const chosen = parseRate(rateDraft)

  const dayTotals = day?.totals ?? null
  const dayHouse = dayTotals ? dayTotals.stake - dayTotals.won - dayTotals.jackpotPaid : 0
  const dayCurve = day?.rounds ?? []

  async function setCrash(): Promise<void> {
    if (chosen === null) {
      toast('err', 'Nhập hệ số từ 1.00 đến 900.00.')
      return
    }
    setBusy(true)
    const r = await api.setAviatorCrash(GID, chosen, null)
    setBusy(false)
    if (r.ok) {
      toast(
        'ok',
        r.value.phase === 'flight'
          ? `Đã đổi điểm nổ ván #${r.value.gn ?? '—'}: ${r.value.fromRate !== null ? rateText(r.value.fromRate) : '—'} thành ${rateText(chosen)}.`
          : `Đã đặt điểm nổ ván #${r.value.gn ?? '—'}: ${rateText(chosen)}, áp lúc cất cánh.`,
      )
      setRateDraft('')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'soon') toast('err', 'Mốc đó quá sát máy bay: phải cách hiện tại ít nhất 1 giây.')
    else if (r.error === 'closed') toast('err', 'Không có ván nào nhận lệnh lúc này: chờ ván mới rồi đặt lại.')
    else if (r.error === 'jackpot') toast('err', 'Ván này đang nổ hũ: không đổi điểm nổ giữa chuyến được.')
    else if (r.error === 'rate') toast('err', 'DB từ chối mức này: trần điểm nổ của game trong DB khác trần của trang quản trị.')
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được điểm nổ.')
  }

  async function crashNow(): Promise<void> {
    setBusy(true)
    const r = await api.crashAviatorNow(GID)
    setBusy(false)
    if (r.ok) {
      toast(
        r.value.fromRate !== null ? 'ok' : 'info',
        r.value.fromRate !== null
          ? `Ván #${r.value.gn} nổ ở ${rateText(r.value.crashRate)} (điểm nổ cũ ${rateText(r.value.fromRate)}).`
          : `Ván #${r.value.gn} đang tới điểm nổ của nó, ${rateText(r.value.crashRate)}: để nguyên.`,
      )
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'closed') toast('err', 'Máy bay không còn bay: không có gì để nổ.')
    else if (r.error === 'jackpot') toast('err', 'Ván này đang nổ hũ: không cho nổ sớm được.')
    else if (r.error === 'soon') toast('err', 'Lệnh tới máy chủ quá chậm: bấm lại.')
    else if (r.error === 'disabled') toast('err', 'Chỉ dùng được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không cho nổ được.')
  }

  async function clearOrder(): Promise<void> {
    setBusy(true)
    const r = await api.clearAviatorCrash(GID)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? 'Đã huỷ lệnh đang chờ.' : 'Không có lệnh nào đang chờ.')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function popJackpot(): Promise<void> {
    setBusy(true)
    const r = await api.askAviatorJackpot(GID, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', api.JACKPOT_OFF_WORDS)
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.gn ?? '—'}`
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ ở ${at}: máy bay qua ×1.000 là nổ, lệnh chưa chốt thua, hũ chia cho mọi người cược theo tiền cược.`)
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced':
        toast('err', `${at} đã đặt điểm nổ: huỷ lệnh chờ trước nếu muốn nổ hũ.`)
        break
      case 'standing':
        toast('info', `${at} đã có lệnh nổ.`)
        break
      case 'closed':
        toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.')
        break
      case 'no_pool':
        toast('err', 'Aviator 2506 chưa có hũ.')
        break
      default:
        toast('err', 'Không hẹn nổ được.')
    }
  }

  if (denied) {
    return (
      <div className="card card-pad" role="alert">
        Trang này cần quyền Super Admin.
      </div>
    )
  }

  const askWaiting = jackpot?.asks.find((a) => a.status === 1 && a.gn === round?.gn) ?? null
  const listed = history.filter((h) => (shown === 'bets' ? h.stake > 0 : shown === 'steered' ? h.steered : shown === 'jackpot' ? h.jackpot : true))

  return (
    <div className="avc">
      {/* ------------------------------------------------------------ the stage */}
      <section className="avc-stage reveal d1" aria-label="Ván đang chạy">
        <div className="avc-sky" aria-hidden="true">
          <img className="avc-sky-plane" src={`${ART}plane.png`} alt="" />
        </div>

        <div className="avc-stage-grid">
          <div className="avc-stage-side">
            <div className="avc-brand">
              <span className="avc-kicker">Aviator · Hitclub / Go88</span>
              <h1>Chỉnh cầu</h1>
            </div>
            <div className="avc-round">
              <span className="avc-kicker">Ván đang chạy</span>
              <b>#{round?.gn ?? '—'}</b>
              <div className="avc-round-tags">
                <span className={`avc-state ${state.cls}`}>{state.text}</span>
                {round?.jackpot ? <span className="avc-badge jackpot">Ván nổ hũ</span> : null}
                {askWaiting ? <span className="avc-badge jackpot soft">Đã hẹn nổ hũ</span> : null}
              </div>
            </div>
            <div className="avc-hero" aria-live="off">
              <span className="avc-hero-rate" style={bigRate !== null ? { color: rateColor(bigRate) } : undefined}>
                {bigRate !== null ? `${(bigRate / 100).toFixed(2)}x` : '—'}
              </span>
              <span className="avc-hero-sub">
                {flying && round?.crashRate != null
                  ? `Điểm nổ ván này: ${rateText(round.crashRate)} (người chơi không thấy)`
                  : crashed
                    ? 'Hệ số lúc nổ'
                    : pending
                      ? `Lệnh chờ: nổ ở ${rateText(pending.crashRate)}`
                      : round?.status === 1
                        ? 'Điểm nổ rút ngẫu nhiên lúc cất cánh'
                        : ' '}
              </span>
            </div>
          </div>
          <div className="avc-stage-chart">{round ? <FlightChart round={round} serverNow={serverNow} /> : <div className="avc-flight-wait">Chờ ván đầu tiên…</div>}</div>
        </div>

        <div className="avc-kpis">
          <div className="avc-kpi">
            <div>
              <span>Người chơi</span>
              <b>{fmt(players)}</b>
            </div>
          </div>
          <div className="avc-kpi">
            <div>
              <span>Tổng cược</span>
              <b title={fmt(staked)}>{compact(staked)}</b>
            </div>
          </div>
          <div className="avc-kpi">
            <div>
              <span>Còn trên máy bay</span>
              <b title={fmt(inTheAir)}>{compact(inTheAir)}</b>
            </div>
          </div>
          <div className="avc-kpi">
            <div>
              <span>Đã trả</span>
              <b title={fmt(paid + shared)}>{compact(paid + shared)}</b>
            </div>
          </div>
          <div className="avc-kpi">
            <div>
              <span>{round?.status === 3 ? 'Nhà cái ván này' : 'Nhà cái nếu nổ ngay'}</span>
              <b className={`avc-net ${netClass(houseRound)}`} title={signed(houseRound)}>
                {compactSigned(houseRound)}
              </b>
            </div>
          </div>
          <div className="avc-kpi">
            <div>
              <span>Tự chốt thấp nhất</span>
              <b>{lowestAuto !== null ? rateText(lowestAuto) : '—'}</b>
            </div>
          </div>
        </div>

        <div className="avc-road" aria-label={`${Math.min(ROAD_SHOWN, history.length)} ván gần nhất`}>
          <span className="avc-road-label">Cầu</span>
          <div className="avc-road-chips">
            {history.slice(0, ROAD_SHOWN).map((h) => (
              <RateChip
                key={h.gn}
                rate={h.crashRate}
                jackpot={h.jackpot}
                steered={h.steered}
                onClick={() => setOpened(h.gn)}
                title={`Ván #${h.gn}: ${h.players} người, cược ${fmt(h.stake)}, trả ${fmt(h.won)}${h.steered ? ', có can thiệp' : ''}${h.jackpot ? ', nổ hũ' : ''}`}
              />
            ))}
            {history.length === 0 ? <span className="avc-dim">Chưa có ván nào.</span> : null}
          </div>
        </div>
      </section>

      {/* ------------------------------------------------------------ crash now: on a phone, fixed at the bottom of the screen */}
      <section className="avc-now" aria-label="Nổ ngay">
        <button type="button" className="avc-now-btn" disabled={busy || !flying || round?.jackpot} onClick={() => void crashNow()}>
          <b>NỔ NGAY</b>
          <span>{flying && liveRate !== null ? `đang bay ${rateText(liveRate)}` : 'chờ máy bay cất cánh'}</span>
        </button>
        <p>
          {round?.jackpot && flying
            ? 'Ván này đang nổ hũ: không cho nổ sớm được.'
            : flying
              ? `Bấm một lần, máy bay rơi sau khoảng 1,3 giây. ${openBets.length > 0 ? `${fmt(openBets.length)} lệnh thật chưa chốt (${compact(inTheAir)}) sẽ thua; ai chốt rồi vẫn được trả.` : 'Không còn lệnh thật nào trên máy bay.'}`
              : 'Chỉ bấm được lúc máy bay đang bay.'}
        </p>
      </section>

      {/* ------------------------------------------------------------ the levers */}
      <section className="avc-levers">
        <div className="avc-panel reveal d2">
          <PanelTitle aside={<span className={`avc-state ${flying ? 'flying' : 'betting'}`}>{flying ? 'Giữa chuyến' : 'Trước khi bay'}</span>}>
            {flying ? 'Đổi điểm nổ' : 'Đặt điểm nổ'}
          </PanelTitle>
          <div className="avc-presets" role="group" aria-label="Chọn nhanh điểm nổ">
            {CRASH_PRESETS.map((p) => (
              <button
                key={p}
                type="button"
                className={`avc-preset${chosen === p ? ' on' : ''}`}
                disabled={busy || !live || (leastRate !== null && p < leastRate)}
                onClick={() => setRateDraft((p / 100).toFixed(2))}
              >
                <span style={{ color: rateColor(p) }}>{(p / 100).toFixed(2)}x</span>
              </button>
            ))}
          </div>
          <div className="avc-inputrow">
            <label className="avc-field">
              <span>×</span>
              <input
                inputMode="decimal"
                placeholder="2.50"
                aria-label="Điểm nổ"
                value={rateDraft}
                disabled={busy}
                onChange={(e) => setRateDraft(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && chosen !== null && live && !busy) void setCrash()
                }}
              />
            </label>
            <button type="button" className="avc-btn primary" disabled={busy || !live || chosen === null} onClick={() => void setCrash()}>
              {flying ? 'Đổi ngay' : 'Đặt điểm nổ'}
            </button>
            {pending ? (
              <button type="button" className="avc-btn ghost" disabled={busy} onClick={() => void clearOrder()}>
                Huỷ lệnh chờ
              </button>
            ) : null}
          </div>
          <p className="avc-hint">
            {flying && leastRate !== null
              ? `Thấp nhất đặt được lúc này khoảng ${rateText(leastRate)}. Kéo dài hay rút ngắn đều được.`
              : pending
                ? `Đang chờ ${rateText(pending.crashRate)} cho ván #${pending.gn ?? '—'}, do ${pending.createdBy}.`
                : 'Không đặt gì thì điểm nổ được rút ngẫu nhiên lúc cất cánh. Ván thường dừng tối đa ×900: đặt được từ ×1.00 đến ×900.00.'}
          </p>
          {lever ? (
            <p className="avc-hint">
              Lệnh gần nhất của ván: {KIND_NAMES[lever.kind]}, {rateText(lever.crashRate)}
              {lever.fromRate !== null ? ` (trước đó ${rateText(lever.fromRate)})` : ''}, {ORDER_NAMES[lever.status]}.
              {lever.reason ? ` ${lever.reason}` : ''}
            </p>
          ) : null}
        </div>

        <div className="avc-panel avc-jackpot reveal d2">
          <PanelTitle aside={jackpot ? <span className="avc-dim">{jackpot.on ? 'đang bật' : 'đang tắt'} · mầm {compact(jackpot.seed)} · góp {(jackpot.contributionBps / 100).toFixed(2)}%</span> : null}>Hũ Aviator</PanelTitle>
          {jackpot ? (
            <>
              <div className="avc-jp-bar">
                <div className="avc-jp-amount">{fmt(jackpot.amount)}</div>
              </div>
              <p className="avc-jp-rule">
                Ván có lệnh nổ: máy bay qua <b>{rateText(JACKPOT_RATE)}</b> là nổ hũ
              </p>
              <div className={`avc-jp-state${round?.jackpot ? ' on' : ''}`}>{round?.jackpot ? 'Ván này nổ hũ' : 'Ván này không nổ hũ'}</div>
              <button
                type="button"
                className="avc-btn gold"
                disabled={busy || !jackpot.on || !betting || askWaiting !== null}
                title={jackpot.on ? undefined : api.JACKPOT_OFF_WORDS}
                onClick={() => void popJackpot()}
              >
                {askWaiting ? `Đã hẹn nổ ván #${askWaiting.gn}` : 'Nổ hũ ván này'}
              </button>
              <p className="avc-hint">
                Hẹn cho ván đang nhận cược, quyết lúc cất cánh: máy bay qua ×1.000 là nổ hũ, rơi ở điểm nổ không dưới ×1.197,27; lệnh chưa chốt thì thua.
                Hũ chia theo tổng cược cho mọi người cược ván đó (người thật nhận tiền thật do nhà cái trả), rồi về mầm. Đặt điểm nổ cho ván
                đó thì lệnh nổ bị huỷ.
              </p>
            </>
          ) : (
            <p className="avc-empty">Aviator 2506 chưa có hũ.</p>
          )}
        </div>
      </section>

      {/* ------------------------------------------------------------ this round's bettors */}
      <section className="avc-panel reveal d3">
        <PanelTitle aside={<span className="avc-dim">Ván #{round?.gn ?? '—'} · chỉ người thật; khách ảo không có trong sổ</span>}>
          Người cược ván này
        </PanelTitle>
        <Bettors bets={bets} shares={shares} liveRate={liveRate} phase={phase} empty="Ván này chưa có người thật cược." />
      </section>

      {/* ------------------------------------------------------------ the business day */}
      <section className="avc-panel reveal d3">
        <PanelTitle aside={day ? <span className="avc-dim">từ {new Date(day.since).toLocaleString('vi-VN')} · cập nhật mỗi 15 giây</span> : null}>Hôm nay</PanelTitle>
        {dayTotals ? (
          <>
            <div className="avc-daygrid">
              <div className="avc-dayhero">
                <span>Nhà cái lãi / lỗ hôm nay</span>
                <b className={`avc-net ${netClass(dayHouse)}`}>{signed(dayHouse)}</b>
                <small>
                  cược {fmt(dayTotals.stake)} − trả {fmt(dayTotals.won)} − hũ {fmt(dayTotals.jackpotPaid)}
                </small>
              </div>
              <div className="avc-stats">
                <div>
                  <span>Ván đã chạy</span>
                  <b>{fmt(dayTotals.rounds)}</b>
                  <small>{fmt(dayTotals.roundsWithBets)} ván có người cược</small>
                </div>
                <div>
                  <span>Người chơi</span>
                  <b>{fmt(dayTotals.players)}</b>
                  <small>{fmt(dayTotals.bets)} lệnh</small>
                </div>
                <div>
                  <span>Thắng / thua</span>
                  <b>
                    <span className="avc-net up">{fmt(dayTotals.wins)}</span> / <span className="avc-net down">{fmt(dayTotals.losses)}</span>
                  </b>
                  <small>lệnh</small>
                </div>
                <div>
                  <span>Tổng cược</span>
                  <b title={fmt(dayTotals.stake)}>{compact(dayTotals.stake)}</b>
                  <small>hoàn {compact(dayTotals.refunded)}</small>
                </div>
                <div>
                  <span>Trả thưởng</span>
                  <b title={fmt(dayTotals.won)}>{compact(dayTotals.won)}</b>
                  <small>chưa gồm hũ</small>
                </div>
                <div>
                  <span>Hũ trả người thật</span>
                  <b className="avc-gold" title={fmt(dayTotals.jackpotPaid)}>
                    {compact(dayTotals.jackpotPaid)}
                  </b>
                  <small>{fmt(dayTotals.pops)} lần nổ</small>
                </div>
                <div>
                  <span>Can thiệp</span>
                  <b>{fmt(dayTotals.crashSet)}</b>
                  <small>ván đặt điểm nổ</small>
                </div>
                <div>
                  <span>Auto thua</span>
                  <b>{fmt(dayTotals.autoLost)}</b>
                  <small>ván đã áp · huỷ {fmt(dayTotals.voided)}</small>
                </div>
              </div>
            </div>

            <div className="avc-subhead">
              <h3>Lãi lỗ cộng dồn của nhà cái qua từng ván có người cược</h3>
              <button type="button" className="avc-link" onClick={() => setCurveTable(!curveTable)} aria-expanded={curveTable}>
                {curveTable ? 'Ẩn bảng số' : 'Xem dạng bảng'}
              </button>
            </div>
            <HouseCurve rounds={dayCurve} />
            {curveTable ? (
              <div className="avc-tablewrap">
                <table className="avc-table compact">
                  <thead>
                    <tr>
                      <th>Ván</th>
                      <th>Điểm nổ</th>
                      <th className="num">Người</th>
                      <th className="num">Cược</th>
                      <th className="num">Trả</th>
                      <th className="num">Hũ</th>
                      <th className="num">Nhà cái</th>
                    </tr>
                  </thead>
                  <tbody>
                    {[...dayCurve].reverse().map((r) => (
                      <tr key={r.gn} className="clickable" tabIndex={0} onClick={() => setOpened(r.gn)} onKeyDown={(e) => (e.key === 'Enter' ? setOpened(r.gn) : undefined)}>
                        <td>#{r.gn}</td>
                        <td>{r.crashRate !== null ? <RateChip rate={r.crashRate} jackpot={r.jackpot} steered={r.steered} /> : <span className="avc-dim">huỷ</span>}</td>
                        <td className="num">{r.players}</td>
                        <td className="num">{fmt(r.stake)}</td>
                        <td className="num">{fmt(r.won)}</td>
                        <td className="num">{r.jackpotPaid > 0 ? fmt(r.jackpotPaid) : '—'}</td>
                        <td className="num">
                          <Net value={r.stake - r.won - r.jackpotPaid} />
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : null}

            <div className="avc-subhead">
              <h3>Người chơi hôm nay</h3>
              <span className="avc-dim">Lãi / lỗ của người chơi = nhận + hũ − cược. Bấm tiêu đề cột để sắp xếp.</span>
            </div>
            <PlayersToday players={day?.players ?? []} />
          </>
        ) : (
          <p className="avc-empty">Đang tải số liệu hôm nay…</p>
        )}
      </section>

      {/* ------------------------------------------------------------ the rounds */}
      <section className="avc-panel reveal d4">
        <PanelTitle aside={<span className="avc-dim">60 ván gần nhất · bấm một ván để xem ai cược, lãi lỗ</span>}>
          Lịch sử ván
        </PanelTitle>
        <div className="avc-presets avc-filter" role="group" aria-label="Lọc ván">
          {HISTORY_FILTERS.map(([key, text]) => (
            <button key={key} type="button" className={`avc-preset${shown === key ? ' on' : ''}`} aria-pressed={shown === key} onClick={() => setShown(key)}>
              {text}
              <span className="avc-count">
                {key === 'all' ? history.length : key === 'bets' ? history.filter((h) => h.stake > 0).length : key === 'steered' ? history.filter((h) => h.steered).length : history.filter((h) => h.jackpot).length}
              </span>
            </button>
          ))}
        </div>
        <div className="avc-tablewrap tall">
          <table className="avc-table compact">
            <thead>
              <tr>
                <th>Ván</th>
                <th>Điểm nổ</th>
                <th className="num">Người</th>
                <th className="num">Cược</th>
                <th className="num">Trả</th>
                <th className="num">Hũ</th>
                <th className="num">Nhà cái</th>
                <th>Dấu</th>
                <th className="num">Lúc</th>
              </tr>
            </thead>
            <tbody>
              {listed.map((h) => (
                <tr key={h.gn} className="clickable" tabIndex={0} onClick={() => setOpened(h.gn)} onKeyDown={(e) => (e.key === 'Enter' ? setOpened(h.gn) : undefined)}>
                  <td>#{h.gn}</td>
                  <td>
                    <RateChip rate={h.crashRate} jackpot={h.jackpot} steered={h.steered} />
                  </td>
                  <td className="num">{h.players > 0 ? h.players : <span className="avc-dim">0</span>}</td>
                  <td className="num">{h.stake > 0 ? fmt(h.stake) : <span className="avc-dim">—</span>}</td>
                  <td className="num">{h.won > 0 ? fmt(h.won) : <span className="avc-dim">—</span>}</td>
                  <td className="num">{h.jackpotPaid > 0 ? <span className="avc-gold">{fmt(h.jackpotPaid)}</span> : <span className="avc-dim">—</span>}</td>
                  <td className="num">{h.stake > 0 ? <Net value={h.stake - h.won - h.jackpotPaid} /> : <span className="avc-dim">—</span>}</td>
                  <td>
                    {h.steered ? <span className="avc-badge steered">Can thiệp</span> : null}
                    {h.jackpot ? <span className="avc-badge jackpot">Nổ hũ</span> : null}
                  </td>
                  <td className="num avc-dim">{timeText(h.endedAt)}</td>
                </tr>
              ))}
              {listed.length === 0 ? (
                <tr>
                  <td colSpan={9} className="avc-empty-row">
                    {history.length === 0 ? 'Chưa có ván nào.' : 'Không có ván nào khớp bộ lọc.'}
                  </td>
                </tr>
              ) : null}
            </tbody>
          </table>
        </div>
      </section>

      {/* ------------------------------------------------------------ the logs */}
      <section className="avc-levers two">
        <div className="avc-panel reveal d4">
          <PanelTitle>Nhật ký cần gạt</PanelTitle>
          <ul className="avc-log">
            {(table?.log ?? []).map((l) => (
              <li key={l.id}>
                <span className={`avc-dot k${l.kind}`} aria-hidden="true" />
                <div>
                  <b>
                    {l.gn !== null ? (
                      <button type="button" className="avc-link" onClick={() => l.gn !== null && setOpened(l.gn)}>
                        #{l.gn}
                      </button>
                    ) : (
                      '#—'
                    )}{' '}
                    {KIND_NAMES[l.kind]}
                  </b>{' '}
                  {l.fromRate !== null ? `${rateText(l.fromRate)} → ` : ''}
                  {rateText(l.crashRate)}
                  <div className="avc-dim">
                    {ORDER_NAMES[l.status]} · {l.createdBy} · {timeText(l.createdAt)}
                    {l.reason ? ` · ${l.reason}` : ''}
                  </div>
                </div>
              </li>
            ))}
            {(table?.log ?? []).length === 0 ? <li className="avc-dim">Chưa có lệnh nào.</li> : null}
          </ul>
        </div>
        <div className="avc-panel reveal d4">
          <PanelTitle>Các lần hẹn nổ hũ</PanelTitle>
          <ul className="avc-log">
            {(jackpot?.asks ?? []).map((a) => (
              <li key={a.id}>
                <span className={`avc-dot ask${a.status}`} aria-hidden="true" />
                <div>
                  <b>
                    <button type="button" className="avc-link" onClick={() => setOpened(a.gn)}>
                      #{a.gn}
                    </button>{' '}
                    {ASK_NAMES[a.status] ?? a.status}
                  </b>
                  {a.status === 2 && a.amount !== null ? (
                    <>
                      {' '}
                      · <span className="avc-gold">{fmt(a.amount)}</span> chia {fmt(a.shares)} người, người thật {fmt(a.realShares)} nhận {fmt(a.realPaid)}
                    </>
                  ) : null}
                  <div className="avc-dim">
                    {a.askedBy} · {timeText(a.askedAt)}
                    {a.reason ? ` · ${a.reason}` : ''}
                  </div>
                </div>
              </li>
            ))}
            {(jackpot?.asks ?? []).length === 0 ? <li className="avc-dim">Chưa có lần hẹn nổ nào.</li> : null}
          </ul>
        </div>
      </section>

      {opened !== null ? <RoundDrawer gn={opened} onClose={closeDrawer} onExpired={onExpired} /> : null}

      <div className="avc-toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={`avc-toast ${t.kind}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
