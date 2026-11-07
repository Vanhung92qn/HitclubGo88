import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent, ReactNode } from 'react'
import * as api from './api'
import './sunrong.css'

// Sun Rồng (gid 501), the admin page's version 2 (docs/THIET-KE-SUN-RONG.md §9.2): the round running on the client's own wheel, the real
// money on each colour and what the house keeps if it lands, the set-result lever, the jackpot, who bets and what each one won, the
// business day and the history. The auto-lose % is set on the auto-lose page alone (the owner, 2026-11-08). A colour set waits for the
// close of the round taking bets, which lays one of its segments; a round holds no turn before its close (V230), so nothing here can show
// a result earlier. The pictures are the client's own (public/sunrong/SOURCES.md).
const GID = 501
// As the other boards: the host allows 60 requests a minute from an address; the board every 2 s, the day every 15 s and on a new result.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
// The set function's own guard (V232): an order needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300
// The betting's last seconds, told apart on the stage.
const CLOSING_MS = 5000
// Games.SunRong.RoundSchedule: the client lands its wheel half a second before the settlement.
const SETTLE_MARGIN_MS = 500
const ART = '/sunrong/'
// 38 segments of 360/38 degrees; segment k is the k-th clockwise from the pointer (docs/HOP-DONG-SUN-RONG.md §6.1). At rest the client
// turns its wheel 9.4737 × (37 − k) degrees and half a segment more: the pointer sits in the middle of segment k.
const SEGMENT_DEG = 360 / 38

// Games.SunRong.Gem in code order; "1 : N" is the client's own label (the stake back N times, stake included); count: its segments of
// 38 (Games.SunRong.Wheel). Each colour's egg is its place in the client's sheet of seven (public/sunrong/eggs.png, sunrong.css).
type GemInfo = { code: number; name: string; art: string; dot: string; rate: number; count: number }
const GEMS: ReadonlyArray<GemInfo> = [
  { code: 1, name: 'Vàng', art: 'gem_yl.png', dot: 'sc_yellow.png', rate: 36, count: 1 },
  { code: 2, name: 'Hồng', art: 'gem_pin.png', dot: 'sc_pink.png', rate: 36, count: 1 },
  { code: 3, name: 'Đỏ', art: 'gem_red.png', dot: 'sc_red.png', rate: 18, count: 2 },
  { code: 4, name: 'Tím', art: 'gem_pur.png', dot: 'sc_purple.png', rate: 12, count: 3 },
  { code: 5, name: 'Lam', art: 'gem_blu.png', dot: 'sc_blue.png', rate: 9, count: 4 },
  { code: 6, name: 'Lục', art: 'gem_gre.png', dot: 'sc_green.png', rate: 4, count: 9 },
  { code: 7, name: 'Trắng', art: 'gem_whi.png', dot: 'sc_white.png', rate: 2, count: 18 },
]
// Games.SunRong.Wheel's layout: the colour of each segment, 0 to 37.
const LAYOUT: ReadonlyArray<number> = [
  1, 7, 6, 4, 7, 5, 7, 6, 7, 3, 7, 6, 7, 5, 7, 4, 7, 6, 7, 2, 7, 6, 7, 5, 7, 6, 7, 4, 7, 6, 7, 3, 7, 6, 7, 5, 7, 6,
]

const SOURCE_NAMES: Record<number, string> = { 1: 'Bánh xe', 2: 'Chỉnh cầu', 3: 'Auto thua', 4: 'Nổ hũ' }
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

function gemOf(code: number | null | undefined): GemInfo | null {
  return GEMS.find((g) => g.code === code) ?? null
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
function wheelDegrees(segment: number): number {
  return SEGMENT_DEG * (37 - segment) + SEGMENT_DEG / 2
}
// The wheel turned forward from `current` by whole turns and onto `segment`: it never runs backwards.
function landOn(current: number, segment: number, turns: number): number {
  const target = ((wheelDegrees(segment) % 360) + 360) % 360
  const now = ((current % 360) + 360) % 360
  return current + turns * 360 + ((target - now + 360) % 360)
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
  return <span className={`sr-net ${netClass(value)}`}>{signed(shown)}</span>
}

function Dot({ code, big }: { code: number | null | undefined; big?: boolean }): ReactNode {
  const g = gemOf(code)
  return g ? <img className={`sr-dot${big ? ' big' : ''}`} src={`${ART}${g.dot}`} alt={g.name} title={g.name} /> : <span className="sr-dot none" />
}

function Ball({ code, className }: { code: number | null | undefined; className?: string }): ReactNode {
  const g = gemOf(code)
  return g ? <img className={`sr-ball ${className ?? ''}`} src={`${ART}${g.art}`} alt={g.name} /> : null
}

function Egg({ code }: { code: number }): ReactNode {
  return <span className={`sr-egg e${code}`} aria-hidden="true" />
}

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? { name: String(label), cls: '' }
  return <span className={`sr-tag ${l.cls}`}>{l.name}</span>
}

function Who({ id, name, username, label }: { id: number; name: string; username: string | null; label: number }): ReactNode {
  return (
    <div className="sr-who">
      <img className="sr-ava" src={avatarOf(id)} alt="" />
      <div className="sr-who-text">
        <div className="sr-who-name">
          <span>{name}</span>
          <Tag label={label} />
        </div>
        <div className="sr-who-id">{username ?? `#${id}`}</div>
      </div>
    </div>
  )
}

function SourceTag({ source }: { source: number | null | undefined }): ReactNode {
  if (!source) return null
  return <span className={`sr-src s${source}`}>{SOURCE_NAMES[source] ?? source}</span>
}

function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="sr-ptitle">
      <div>
        {kicker ? <span className="sr-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="sr-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage: the client's wheel, its pointer and lights, the countdown, the landing, the jackpot
// ---------------------------------------------------------------------------------------------------------------------------------

type Phase = 'idle' | 'betting' | 'closing' | 'spinning' | 'landed' | 'void'

function phaseOf(round: api.SunRongRound | null, serverNow: number): Phase {
  if (!round) return 'idle'
  if (round.status === 1) {
    const left = new Date(round.closesAt).getTime() - serverNow
    return left <= 0 ? 'spinning' : left <= CLOSING_MS ? 'closing' : 'betting'
  }
  if (round.status === 2) {
    return serverNow >= new Date(round.settlesAt).getTime() - SETTLE_MARGIN_MS ? 'landed' : 'spinning'
  }
  return round.status === 3 ? 'landed' : 'void'
}

function Wheel({
  round,
  rest,
  phase,
  serverNow,
  reduced,
  amount,
}: {
  round: api.SunRongRound | null
  rest: number | null
  phase: Phase
  serverNow: number
  reduced: boolean
  amount: number | null
}): ReactNode {
  const [rotation, setRotation] = useState(() => wheelDegrees(rest ?? 0))
  const [duration, setDuration] = useState(0)
  const spunFor = useRef<number | null>(null)
  const nowRef = useRef(serverNow)
  nowRef.current = serverNow
  const gn = round?.gn ?? null
  const status = round?.status ?? null
  const segment = round?.segment ?? null
  const settlesAt = round?.settlesAt ?? null

  // A round's turn arrives at its close: turn from where the wheel rests onto its segment, over the time the client turns its own.
  useEffect(() => {
    if (gn === null || segment === null || status === null || status < 2 || settlesAt === null || spunFor.current === gn) return
    spunFor.current = gn
    const left = new Date(settlesAt).getTime() - SETTLE_MARGIN_MS - nowRef.current
    if (reduced || status !== 2 || left < 1500) {
      setDuration(0)
      setRotation((r) => landOn(r, segment, 0))
      return
    }
    setDuration(left)
    setRotation((r) => landOn(r, segment, clamp(Math.round(left / 2600), 3, 10)))
  }, [gn, status, segment, settlesAt, reduced])

  // Opened in the middle of nothing (no turn yet): rest on the last result.
  useEffect(() => {
    if (spunFor.current === null && rest !== null) setRotation((r) => landOn(r, rest, 0))
  }, [rest])

  const betting = round?.status === 1
  const span = round ? new Date(round.closesAt).getTime() - new Date(round.opensAt).getTime() : 1
  const left = round && betting ? Math.max(0, new Date(round.closesAt).getTime() - serverNow) : 0
  const share = betting ? clamp(left / Math.max(span, 1), 0, 1) : 0
  const spinLeft = round && round.status === 2 ? Math.max(0, new Date(round.settlesAt).getTime() - SETTLE_MARGIN_MS - serverNow) : 0
  const landed = phase === 'landed'
  const won = landed ? (round?.gem ?? null) : null
  const jackpot = Boolean(round?.jackpot) && (phase === 'spinning' || landed)
  const R = 47
  const C = 2 * Math.PI * R

  return (
    <div className={`sr-wheel ${phase}${jackpot ? ' jackpot' : ''}`}>
      <div className="sr-aura" aria-hidden="true" />
      <svg className="sr-ring" viewBox="0 0 100 100" aria-hidden="true">
        <circle className="sr-ring-track" cx="50" cy="50" r={R} />
        <circle className="sr-ring-left" cx="50" cy="50" r={R} strokeDasharray={C} strokeDashoffset={C * (1 - share)} transform="rotate(-90 50 50)" />
      </svg>
      <div className="sr-disc" style={{ transform: `rotate(${rotation}deg)`, transitionDuration: `${duration}ms` }}>
        <img className="sr-wheel-img" src={`${ART}wheel.png`} alt="" draggable={false} />
        {LAYOUT.map((code, k) => (
          <span key={k} className={`sr-light g${code}${won !== null && code === won ? ' win' : ''}`} style={vars({ '--k': k })} />
        ))}
      </div>
      <img className={`sr-pointer${phase === 'spinning' ? ' ticking' : ''}${landed ? ' landed' : ''}`} src={`${ART}pointer.png`} alt="" />
      <div className="sr-hub" aria-live="polite">
        {betting && phase !== 'spinning' ? (
          <span className={`sr-hub-count${phase === 'closing' ? ' hot' : ''}`}>
            <b>{Math.ceil(left / 1000)}</b>
            <small>giây</small>
          </span>
        ) : phase === 'spinning' ? (
          <span className="sr-hub-spin">
            <b>{round?.status === 2 ? Math.ceil(spinLeft / 1000) : '…'}</b>
            <small>{round?.status === 2 ? 'đang quay' : 'chờ đóng'}</small>
          </span>
        ) : landed && won !== null ? (
          <Ball key={`hub-${round?.gn}`} code={won} className="sr-hub-gem" />
        ) : (
          <span className="sr-hub-idle">{phase === 'void' ? 'Hoàn' : '—'}</span>
        )}
      </div>
      {landed && !reduced ? (
        <div key={`burst-${round?.gn}`} className={`sr-burst g${won ?? 7}`} aria-hidden="true">
          {Array.from({ length: 18 }, (_, i) => (
            <i key={i} style={vars({ '--i': i })} />
          ))}
        </div>
      ) : null}
      {jackpot ? (
        <>
          <div className="sr-sparks" aria-hidden="true">
            {Array.from({ length: 22 }, (_, i) => (
              <i key={i} style={vars({ '--i': i, '--x': ((i * 37) % 100) / 100, '--d': ((i * 53) % 17) / 10 })} />
            ))}
          </div>
          {landed ? (
            <div className="sr-jp-banner">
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
// The colours: real money, players, what the house keeps if it lands; a click sets it for the round taking bets
// ---------------------------------------------------------------------------------------------------------------------------------

function GateCard({
  gem,
  stake,
  players,
  total,
  house,
  best,
  chosen,
  asked,
  won,
  disabled,
  onSet,
}: {
  gem: GemInfo
  stake: number
  players: number
  total: number
  house: number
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
      className={`sr-gate g${gem.code}${chosen ? ' chosen' : ''}${asked ? ' asked' : ''}${won ? ' won' : ''}${best && total > 0 ? ' best' : ''}`}
      disabled={disabled}
      onClick={onSet}
      title={disabled ? 'Chỉ đặt được khi ván đang nhận cược và còn hơn 1 giây.' : `Đặt ${gem.name} cho ván này`}
    >
      <span className="sr-gate-glow" aria-hidden="true" />
      {best && total > 0 ? <span className="sr-gate-crown">Nhà lời nhất</span> : null}
      {chosen ? <span className="sr-gate-flag">Đã đặt</span> : asked ? <span className="sr-gate-flag gold">Hẹn nổ hũ</span> : null}
      <Egg code={gem.code} />
      <span className="sr-gate-name">{gem.name}</span>
      <span className="sr-gate-rate">
        1 : {gem.rate} · {gem.count}/38 ô
      </span>
      <span className="sr-gate-stake">
        <Money value={stake} />
      </span>
      <span className="sr-gate-bar" aria-hidden="true">
        <i style={{ width: `${width}%` }} />
      </span>
      <span className="sr-gate-meta">{players > 0 ? `${players} người · ${Math.round(share * 100)}%` : 'chưa ai cược'}</span>
      <span className="sr-gate-house">
        <small>Nhà cái nếu ra</small>
        <Net value={house} tween />
      </span>
    </button>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Players: one row a real player, its colours inside
// ---------------------------------------------------------------------------------------------------------------------------------

// compact: the drawer's narrower table, without the player's IP, balance now and lifetime net (a past round's money only).
function PlayersTable({
  players,
  settled,
  empty,
  compact: narrow,
}: {
  players: api.SunRongPlayer[]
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
    <div className="sr-tablewrap">
      <table className="sr-table">
        <thead>
          <tr>
            <th>Người chơi</th>
            {narrow ? null : <th>IP</th>}
            {narrow ? null : <th className="num">Số dư</th>}
            <th>Cược theo màu</th>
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
                {narrow ? null : <td className="sr-mono sr-dim">{p.ip ?? '—'}</td>}
                {narrow ? null : <td className="num">{fmt(p.balance)}</td>}
                <td>
                  <div className="sr-chips">
                    {p.gates.map((g) => (
                      <span key={g.gem} className={`sr-chip g${g.gem}`}>
                        <Dot code={g.gem} />
                        {compact(g.stake)}
                      </span>
                    ))}
                  </div>
                </td>
                <td className="num">
                  <Money value={p.stake} />
                  <div className="sr-sub">{p.bets} lệnh</div>
                </td>
                <td className="num">{settled && p.returned !== null ? fmt(p.returned) : '—'}</td>
                <td className="num">{p.jackpot ? <span className="sr-gold">{fmt(p.jackpot)}</span> : '—'}</td>
                <td className="num">{settled && p.returned !== null ? <Net value={own} /> : <span className="sr-dim">chờ kết quả</span>}</td>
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
              <td colSpan={narrow ? 6 : 9} className="sr-empty-row">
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
                  <span className="sr-dim">
                    {' '}
                    · nhà cái <Net value={-net} />
                  </span>
                ) : null}
              </td>
              <td className="num">{fmt(stake)}</td>
              <td className="num">{settled ? fmt(returned) : '—'}</td>
              <td className="num">{jackpot > 0 ? <span className="sr-gold">{fmt(jackpot)}</span> : '—'}</td>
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
// The business day: the house's curve, the colours landed, the players
// ---------------------------------------------------------------------------------------------------------------------------------

type CurvePoint = api.SunRongDay['rounds'][number] & { net: number; cum: number }

function HouseCurve({ rounds }: { rounds: api.SunRongDay['rounds'] }): ReactNode {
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
    return <p className="sr-empty">Cần ít nhất hai ván có người cược trong ngày để vẽ đường lãi lỗ.</p>
  }

  const W = Math.max(320, width)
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
    <div ref={box} className="sr-curve">
      <svg
        ref={svg}
        className="sr-curve-svg"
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
            <line className={v === 0 ? 'sr-baseline' : 'sr-grid'} x1={L} x2={W - R} y1={y(v)} y2={y(v)} />
            <text className="sr-axis" x={L - 8} y={y(v) + 4} textAnchor="end">
              {compact(v)}
            </text>
          </g>
        ))}
        <path d={area} className="sr-curve-wash" />
        <path d={line} className="sr-curve-line" pathLength={1} />
        <circle cx={x(series.length - 1)} cy={y(last.cum)} r="4.5" className="sr-curve-dot" />
        <text className="sr-curve-end" x={x(series.length - 1) + 10} y={y(last.cum) + 4}>
          {compactSigned(last.cum)}
        </text>
        {hover !== null && shown ? (
          <g>
            <line className="sr-crosshair" x1={x(hover)} x2={x(hover)} y1={T} y2={H - B} />
            <circle cx={x(hover)} cy={y(shown.cum)} r="4.5" className="sr-curve-dot" />
          </g>
        ) : null}
        <text className="sr-axis" x={L} y={H - 7}>
          #{series[0].gn}
        </text>
        <text className="sr-axis" x={W - R} y={H - 7} textAnchor="end">
          #{last.gn}
        </text>
      </svg>
      {shown && hover !== null ? (
        <div className="sr-tip" style={{ left: `${(x(hover) / W) * 100}%` }}>
          <b>{signed(shown.cum)}</b>
          <span>cộng dồn tới ván #{shown.gn}</span>
          <span>
            ván này {signed(shown.net)} · {shown.voided ? 'huỷ, hoàn' : (gemOf(shown.gem)?.name ?? '—')} · {shown.players} người
          </span>
        </div>
      ) : null}
    </div>
  )
}

function ColourFrequency({ gems, rounds }: { gems: api.SunRongDay['gems']; rounds: number }): ReactNode {
  return (
    <div className="sr-freq">
      {GEMS.map((g) => {
        const n = gems.find((x) => x.gem === g.code)?.rounds ?? 0
        const share = rounds > 0 ? n / rounds : 0
        const expected = g.count / 38
        return (
          <div key={g.code} className={`sr-freq-row g${g.code}`}>
            <span className="sr-freq-name">
              <Dot code={g.code} />
              {g.name}
            </span>
            <span className="sr-freq-bar">
              <i style={{ width: `${clamp(share / 0.5, 0, 1) * 100}%` }} />
              <em style={{ left: `${clamp(expected / 0.5, 0, 1) * 100}%` }} title={`Tỷ lệ của bánh xe ${(expected * 100).toFixed(1)}%`} />
            </span>
            <span className="sr-freq-num">
              <b>{fmt(n)}</b> ván · {(share * 100).toFixed(1)}%<small> / {(expected * 100).toFixed(1)}%</small>
            </span>
          </div>
        )
      })}
    </div>
  )
}

type PlayerSort = 'stake' | 'net' | 'returned' | 'rounds' | 'jackpot'

function PlayersToday({ players }: { players: api.SunRongDay['players'] }): ReactNode {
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
          className={`sr-sort${on ? ' on' : ''}`}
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
    <div className="sr-tablewrap">
      <table className="sr-table">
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
              <td className="rank">{i < 3 ? <img src={`${ART}rank-${i + 1}.png`} alt={`Hạng ${i + 1}`} /> : i + 1}</td>
              <td>
                <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
              </td>
              <td className="num">{fmt(p.rounds)}</td>
              <td className="num">
                <span className="sr-wl">
                  <span className="up">{p.wins}</span> / <span className="down">{p.losses}</span>
                </span>
                {p.refunded > 0 ? <div className="sr-sub">hoàn {fmt(p.refunded)}</div> : null}
              </td>
              <td className="num">{fmt(p.stake)}</td>
              <td className="num">{fmt(p.returned)}</td>
              <td className="num">{p.jackpot > 0 ? <span className="sr-gold">{fmt(p.jackpot)}</span> : '—'}</td>
              <td className="num">
                <Net value={p.net} />
              </td>
              <td className="num sr-dim">{timeText(p.lastAt)}</td>
            </tr>
          ))}
          {rows.length === 0 ? (
            <tr>
              <td colSpan={9} className="sr-empty-row">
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
  const [detail, setDetail] = useState<api.SunRongRoundDetail | null>(null)
  const [missing, setMissing] = useState(false)
  const closeRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    let alive = true
    setDetail(null)
    setMissing(false)
    void (async () => {
      const r = await api.getSunRongRound(GID, gn)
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
  const won = gemOf(r?.gem)

  return (
    <div className="sr-drawer-back" role="presentation" onClick={onClose}>
      <aside className="sr-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${gn}`} onClick={(e) => e.stopPropagation()}>
        <header className={`sr-drawer-head${won ? ` g${won.code}` : ''}`}>
          {won ? <Ball code={won.code} className="sr-drawer-gem" /> : <span className="sr-drawer-gem none" />}
          <div>
            <span className="sr-kicker">Chi tiết ván</span>
            <h3>
              #{gn} {won ? <span className="sr-drawer-name">{won.name}</span> : null}
            </h3>
            <SourceTag source={r?.source} />
          </div>
          <button ref={closeRef} type="button" className="sr-x" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {missing ? <p className="sr-empty">Không đọc được ván này (ván cũ có thể đã được nén).</p> : null}
        {!detail && !missing ? <div className="sr-skeleton" aria-label="Đang tải" /> : null}
        {detail && r ? (
          <div className="sr-drawer-body">
            <div className="sr-drawer-meta">
              <span>Mở {timeText(r.opensAt)}</span>
              {r.closedAt ? <span>Đóng {timeText(r.closedAt)}</span> : null}
              {r.settledAt ? <span>Kết thúc {timeText(r.settledAt)}</span> : null}
              {r.voidedAt ? <span className="sr-badge refund">Huỷ, hoàn cược {timeText(r.voidedAt)}</span> : null}
              {r.jackpot ? <span className="sr-badge jackpot">Nổ hũ</span> : null}
              {r.status === 1 ? <span className="sr-badge live">Đang nhận cược</span> : null}
            </div>
            {r.gem1 !== null ? (
              <div className={`sr-slot in small${r.jackpot ? ' triple' : ''}`}>
                <Ball code={r.gem1} />
                <Ball code={r.gem2} />
                <Ball code={r.gem3} />
              </div>
            ) : null}
            <div className="sr-minis">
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
                <b className="sr-gold">{fmt(jackpot)}</b>
              </div>
              <div>
                <span>Nhà cái</span>
                <b>{settled ? <Net value={stake - returned - jackpot} /> : 'chưa kết'}</b>
              </div>
            </div>
            <div className="sr-drawer-block">
              <h4>Tiền thật mỗi màu</h4>
              {total === 0 ? (
                <p className="sr-dim">Không có tiền thật.</p>
              ) : (
                <div className="sr-gatebars">
                  {GEMS.map((g) => {
                    const s = detail.gates.find((x) => x.gem === g.code)?.stake ?? 0
                    return s > 0 ? (
                      <div key={g.code} className={`sr-gatebar g${g.code}${r.gem === g.code ? ' won' : ''}`}>
                        <span>
                          <Dot code={g.code} /> {g.name}
                        </span>
                        <span className="sr-gatebar-track">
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
              <div className="sr-drawer-block">
                <h4>Hũ</h4>
                <ul className="sr-log">
                  {detail.asks.map((a) => (
                    <li key={a.id}>
                      <Dot code={a.gem} />
                      <div>
                        <b>{ASK_NAMES[a.status] ?? a.status}</b> · màu {gemOf(a.gem)?.name ?? a.gem}
                        {a.status === 2 && a.amount !== null ? (
                          <>
                            {' '}
                            · <span className="sr-gold">{fmt(a.amount)}</span> chia {a.shares} người, người thật {a.realShares} ({fmt(a.realPaid)})
                          </>
                        ) : null}
                        <div className="sr-dim">
                          {a.askedBy} · {timeText(a.askedAt)}
                          {a.reason ? ` · ${a.reason}` : ''}
                        </div>
                      </div>
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
            <div className="sr-drawer-block">
              <h4>Cần gạt của ván</h4>
              {detail.levers.length === 0 ? (
                <p className="sr-dim">Không có: bánh xe dừng ngẫu nhiên.</p>
              ) : (
                <ul className="sr-log">
                  {detail.levers.map((l) => (
                    <li key={l.id}>
                      <Dot code={l.gem} />
                      <div>
                        <b>{KIND_NAMES[l.kind] ?? l.kind}</b> {l.fromGem !== null ? `${gemOf(l.fromGem)?.name ?? l.fromGem} → ` : ''}
                        {gemOf(l.gem)?.name ?? l.gem} · {ORDER_NAMES[l.status] ?? l.status}
                        <div className="sr-dim">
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

export default function SunRong({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.SunRongTable | null>(null)
  const [day, setDay] = useState<api.SunRongDay | null>(null)
  const [denied, setDenied] = useState(false)
  const [stale, setStale] = useState(false)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [now, setNow] = useState(() => Date.now())
  const [busy, setBusy] = useState(false)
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
      const t = await api.getSunRongTable(GID)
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
      const d = await api.getSunRongDay(GID)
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
  const standing = jackpot?.asks.find((a) => a.gn === round?.gn && a.status === 1) ?? null
  const popped = jackpot?.asks.find((a) => a.gn === round?.gn && a.status === 2) ?? null
  const restSegment = round && round.status >= 2 && round.segment !== null ? round.segment : (history[0]?.segment ?? null)

  const stakeOn = (code: number): number => table?.gates.find((g) => g.gem === code)?.stake ?? 0
  const total = (table?.gates ?? []).reduce((sum, g) => sum + g.stake, 0)
  const playersOn = (code: number): number => players.filter((p) => p.gates.some((g) => g.gem === code)).length
  // What the house keeps if the colour lands: every real stake, less the colour's stake back N times (the jackpot's real shares apart).
  const houseIf = (g: GemInfo): number => total - stakeOn(g.code) * g.rate
  const houses = GEMS.map((g) => houseIf(g))
  const bestHouse = Math.max(...houses)
  // The badge marks one colour; when several leave the house the same, none of them stands out.
  const bestAlone = houses.filter((h) => h === bestHouse).length === 1
  const worstHouse = Math.min(...houses)
  const bestGem = GEMS[houses.indexOf(bestHouse)]
  const worstGem = GEMS[houses.indexOf(worstHouse)]

  const shownHistory = history.filter((h) =>
    filter === 'all' ? true : filter === 'bets' ? h.players > 0 : filter === 'steered' ? h.source === 2 || h.source === 3 : h.jackpot,
  )

  async function setColour(code: number): Promise<void> {
    setBusy(true)
    const r = await api.setSunRongResult(GID, code, null)
    setBusy(false)
    const colour = gemOf(code)?.name ?? code
    if (r.ok) {
      toast('ok', `Đã đặt màu ${colour} cho ván #${r.value.gn ?? '—'}: áp lúc đóng cược.`)
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'closed') toast('err', 'Không có ván nào nhận lệnh lúc này (hoặc còn dưới 1 giây): chờ ván mới rồi đặt lại.')
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được màu.')
  }

  async function askJackpot(code: number): Promise<void> {
    setBusy(true)
    const r = await api.askSunRongJackpot(GID, code, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Chỉ nổ được khi đăng ký đóng.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.gn ?? '—'}`
    const colour = gemOf(code)?.name ?? code
    if (r.value.status === 'asked') {
      toast(
        'ok',
        `Đã hẹn nổ hũ màu ${colour} ở ${at}: lúc đóng cược, có người cược ${colour} thì bánh xe dừng ở ô ${colour}, ba viên ${colour}, hũ chia cho người cược ${colour} theo tiền cược.`,
      )
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced':
        toast('err', `${at} đã đặt màu: huỷ lệnh chờ trước nếu muốn nổ hũ.`)
        break
      case 'standing':
        toast('info', `${at} đã có lệnh nổ.`)
        break
      case 'closed':
        toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.')
        break
      case 'no_pool':
        toast('err', 'Sun Rồng chưa có hũ.')
        break
      default:
        toast('err', 'Không hẹn nổ được.')
    }
  }

  async function clearOrder(): Promise<void> {
    setBusy(true)
    const r = await api.clearSunRongResult(GID)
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
    : round.status === 1
      ? leftMs > 0
        ? 'Đang nhận cược'
        : 'Hết giờ cược, chờ đóng'
      : round.status === 2
        ? landed
          ? 'Đã dừng, chờ trả thưởng'
          : 'Bánh xe đang quay'
        : round.status === 3
          ? 'Đã có kết quả'
          : round.status === 5
            ? 'Đang huỷ, hoàn cược'
            : 'Đã huỷ, đã hoàn cược'
  const turnGem = round && round.status >= 2 ? gemOf(round.gem) : null
  const lastGem = gemOf(last?.gem ?? history[0]?.gem)
  const day0 = day?.totals ?? null
  const dayHouse = day0 ? day0.stake - day0.returned - day0.jackpotPaid : 0
  const intervened = day0 ? day0.steered + day0.autoLost : 0
  const span = round ? Math.max(1, new Date(round.closesAt).getTime() - new Date(round.opensAt).getTime()) : 1

  return (
    <div className={`sr${reduced ? ' calm' : ''}`}>
      <div className="sr-head">
        <div>
          <h1 className="page-title reveal">Sun Rồng · Chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Lệnh áp cho <b>ván đang nhận cược</b>, lúc đóng cược: bánh xe dừng ở một ô của màu đã chọn. Ván chưa đóng thì chưa có kết quả, nên trang này
            cũng không thấy trước được. Tiền ở đây là tiền <b>người thật</b>; % auto thua chỉnh ở mục <b>Auto thua</b>.
          </p>
        </div>
        <div className={`sr-live${stale ? ' stale' : ''}`} role="status">
          <i aria-hidden="true" />
          {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
          <span className="sr-dim"> · {new Date(serverNow).toLocaleTimeString('vi-VN')}</span>
        </div>
      </div>

      <section className={`sr-stage reveal d1 ${phase}${round?.jackpot && round.status >= 2 ? ' jackpot' : ''}`}>
        <Wheel round={round} rest={restSegment} phase={phase} serverNow={serverNow} reduced={reduced} amount={popped?.amount ?? null} />
        <div className="sr-stage-info">
          <div className="sr-stage-top">
            <span className="sr-gn">#{round?.gn ?? '—'}</span>
            <span className={`sr-phase ${phase}`}>{phaseText}</span>
            {lever && lever.status === 2 ? (
              <span className="sr-applied">
                {KIND_NAMES[lever.kind]}
                {lever.fromGem !== null ? (
                  <>
                    : <Dot code={lever.fromGem} /> → <Dot code={lever.gem} />
                  </>
                ) : null}
              </span>
            ) : null}
          </div>

          {round?.status === 1 ? (
            <div className={`sr-countdown${phase === 'closing' ? ' hot' : ''}`}>
              <div className="sr-countdown-text">
                <span>Còn nhận cược</span>
                <b>{Math.max(0, Math.ceil(leftMs / 1000))} giây</b>
              </div>
              <div className="sr-countdown-track">
                <i style={{ width: `${clamp(leftMs / span, 0, 1) * 100}%` }} />
              </div>
            </div>
          ) : null}

          <div className={`sr-result${turnGem ? ` g${turnGem.code}` : ''}`}>
            {turnGem ? (
              <>
                <Ball key={`r-${round?.gn}`} code={turnGem.code} className={`sr-result-gem${landed ? ' in' : ''}`} />
                <div>
                  <span className="sr-kicker">{landed ? 'Kết quả' : 'Đã chốt lúc đóng cược'}</span>
                  <b className="sr-result-name">{turnGem.name}</b>
                  <SourceTag source={round?.source} />
                </div>
              </>
            ) : lastGem ? (
              <>
                <Ball code={lastGem.code} className="sr-result-gem dim" />
                <div>
                  <span className="sr-kicker">Ván trước #{last?.gn ?? history[0]?.gn}</span>
                  <b className="sr-result-name">{lastGem.name}</b>
                  <SourceTag source={last?.source ?? history[0]?.source} />
                </div>
              </>
            ) : (
              <span className="sr-dim">Chưa có kết quả</span>
            )}
          </div>

          {round && round.status >= 2 && round.gem1 !== null ? (
            landed ? (
              <div className={`sr-slot in${round.jackpot ? ' triple' : ''}`} aria-label="Máy hũ ba viên">
                <Ball code={round.gem1} />
                <Ball code={round.gem2} />
                <Ball code={round.gem3} />
              </div>
            ) : (
              <div className="sr-slot rolling" aria-label="Máy hũ đang quay">
                <i />
                <i />
                <i />
              </div>
            )
          ) : null}

          <div className="sr-kpis">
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
              <span>Nhà cái tốt nhất</span>
              <b className="sr-kpi-gem">
                {total > 0 ? (
                  <>
                    <Dot code={bestGem.code} /> <Net value={bestHouse} tween />
                  </>
                ) : (
                  '—'
                )}
              </b>
            </div>
            <div>
              <span>Nhà cái xấu nhất</span>
              <b className="sr-kpi-gem">
                {total > 0 ? (
                  <>
                    <Dot code={worstGem.code} /> <Net value={worstHouse} tween />
                  </>
                ) : (
                  '—'
                )}
              </b>
            </div>
          </div>

          {pending ? (
            <div className={`sr-pending g${pending.gem}`}>
              <span className="sr-pending-stripes" aria-hidden="true" />
              <Dot code={pending.gem} big />
              <div>
                <b>Lệnh chờ: {gemOf(pending.gem)?.name ?? pending.gem}</b>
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
            <div className="sr-pending gold">
              <span className="sr-pending-stripes" aria-hidden="true" />
              <Dot code={standing.gem} big />
              <div>
                <b>Hẹn nổ hũ màu {gemOf(standing.gem)?.name ?? standing.gem}</b>
                <span>ván #{standing.gn} · quyết lúc đóng cược (không ai cược màu đó thì lệnh bị huỷ)</span>
              </div>
            </div>
          ) : null}
        </div>
      </section>

      <section className="sr-card reveal d2">
        <Title
          kicker="Bấm một màu để đặt kết quả ván này"
          aside={
            <span className="sr-dim">
              {settable
                ? pending
                  ? 'Bấm màu khác để thay lệnh.'
                  : 'Không đặt gì thì bánh xe dừng ngẫu nhiên.'
                : 'Chỉ đặt được khi ván đang nhận cược và còn hơn 1 giây.'}
            </span>
          }
        >
          Bảy màu · tiền thật
        </Title>
        <div className="sr-gates">
          {GEMS.map((g) => (
            <GateCard
              key={g.code}
              gem={g}
              stake={stakeOn(g.code)}
              players={playersOn(g.code)}
              total={total}
              house={houseIf(g)}
              best={bestAlone && houseIf(g) === bestHouse}
              chosen={pending?.gem === g.code && (pending.gn ?? null) === (round?.gn ?? null)}
              asked={standing?.gem === g.code}
              won={landed && round?.gem === g.code}
              disabled={busy || !settable}
              onSet={() => void setColour(g.code)}
            />
          ))}
        </div>
      </section>

      {jackpot ? (
        <section className={`sr-card sr-jackpot reveal d2${popped && landed ? ' popping' : ''}`}>
          <div className="sr-jp-main">
            <div className="sr-jp-orbs" aria-hidden="true">
              <img src={`${ART}gem_yl.png`} alt="" />
              <img src={`${ART}gem_red.png`} alt="" />
              <img src={`${ART}gem_blu.png`} alt="" />
            </div>
            <div>
              <span className="sr-kicker">Hũ Sun Rồng</span>
              <div className="sr-jp-amount">
                <Money value={jackpot.amount} ms={1200} />
              </div>
              <p className="sr-dim">
                Mầm {fmt(jackpot.seed)} · góp {(jackpot.contributionBps / 100).toLocaleString('vi-VN')}% tổng cược mỗi ván ·{' '}
                {jackpot.cap === null ? 'không trần' : `trần ${fmt(jackpot.cap)}`}
              </p>
            </div>
          </div>
          <div className="sr-jp-ask">
            <span className="sr-kicker">Hẹn nổ cho ván #{round?.gn ?? '—'}</span>
            <div className="sr-jp-gems">
              {GEMS.map((g) => (
                <button
                  key={g.code}
                  type="button"
                  className={`sr-jp-gem g${g.code}${standing?.gem === g.code ? ' on' : ''}`}
                  disabled={busy || !settable || standing !== null}
                  onClick={() => void askJackpot(g.code)}
                  title={`Nổ hũ màu ${g.name} ở ván #${round?.gn ?? '—'}`}
                >
                  <img src={`${ART}${g.art}`} alt="" />
                  <span>{g.name}</span>
                  <small>{stakeOn(g.code) > 0 ? compact(stakeOn(g.code)) : '—'}</small>
                </button>
              ))}
            </div>
            <p className="sr-hint">
              Quyết lúc đóng cược: có người cược màu đó thì bánh xe dừng ở một ô của màu đó, máy hiện ba viên cùng màu, hũ chia cho mọi người cược màu đó
              theo tiền cược (người thật nhận tiền thật), rồi về mầm. Không ai cược màu đó thì lệnh bị huỷ; đặt màu cho ván đó thì lệnh nổ bị huỷ.
            </p>
          </div>
          <div className="sr-jp-list">
            <span className="sr-kicker">Các lần hẹn nổ gần nhất</span>
            <ul className="sr-log">
              {jackpot.asks.map((a) => (
                <li key={a.id}>
                  <Dot code={a.gem} />
                  <div>
                    <button type="button" className="sr-link" onClick={() => setDrawer(a.gn)}>
                      #{a.gn}
                    </button>{' '}
                    <span className={`sr-askstate s${a.status}`}>{ASK_NAMES[a.status] ?? a.status}</span>
                    {a.status === 2 && a.amount !== null ? (
                      <>
                        {' '}
                        <span className="sr-gold">{fmt(a.amount)}</span> · {a.shares} người, người thật {a.realShares} ({fmt(a.realPaid)})
                      </>
                    ) : null}
                    <div className="sr-dim">
                      {a.askedBy} · {timeText(a.askedAt)}
                      {a.reason ? ` · ${a.reason}` : ''}
                    </div>
                  </div>
                </li>
              ))}
              {jackpot.asks.length === 0 ? <li className="sr-dim">Chưa có lệnh nổ nào.</li> : null}
            </ul>
          </div>
        </section>
      ) : null}

      <section className="sr-card reveal d2">
        <Title
          kicker="Người chơi thật"
          aside={
            <div className={`sr-tabs ${tab}`} role="tablist">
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
              <div className="sr-lastline">
                <Dot code={last.gem} big />
                <span>
                  Ván #{last.gn}: <b>{gemOf(last.gem)?.name ?? (last.status === 4 ? 'huỷ, đã hoàn' : '—')}</b>
                </span>
                <SourceTag source={last.source} />
                {last.jackpot ? <span className="sr-badge jackpot">Nổ hũ</span> : null}
                {last.endedAt ? <span className="sr-dim">· {timeText(last.endedAt)}</span> : null}
                <button type="button" className="sr-link" onClick={() => setDrawer(last.gn)}>
                  Mở chi tiết
                </button>
              </div>
            ) : null}
            <PlayersTable players={last?.players ?? []} settled={last?.status === 3} empty="Ván vừa kết thúc không có người thật cược." />
          </>
        )}
      </section>

      <section className="sr-card reveal d3">
        <Title kicker={day ? `Từ 00:00 · ${new Date(day.since).toLocaleDateString('vi-VN')}` : 'Từ 00:00'}>Hôm nay</Title>
        {day0 ? (
          <>
            <div className="sr-day-kpis">
              <div className={`sr-day-house ${netClass(dayHouse)}`}>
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
                <b className="sr-gold">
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
                  đặt màu {day0.steered} · auto thua {day0.autoLost}
                </small>
              </div>
            </div>
            <div className="sr-day-grid">
              <div>
                <h3 className="sr-h3">Lãi lỗ cộng dồn của nhà cái</h3>
                <HouseCurve rounds={day?.rounds ?? []} />
              </div>
              <div>
                <h3 className="sr-h3">Màu đã ra hôm nay · so với tỷ lệ của bánh xe</h3>
                <ColourFrequency gems={day?.gems ?? []} rounds={day0.rounds} />
              </div>
            </div>
            <h3 className="sr-h3">Người chơi hôm nay</h3>
            <PlayersToday players={day?.players ?? []} />
          </>
        ) : (
          <div className="sr-skeleton" aria-label="Đang tải" />
        )}
      </section>

      <section className="sr-card reveal d3">
        <Title
          kicker={`${history.length} ván gần nhất · mới nhất bên trái`}
          aside={
            <div className="sr-filters" role="group" aria-label="Lọc lịch sử">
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
        <div className="sr-road">
          {shownHistory.map((h) => (
            <button
              key={h.gn}
              type="button"
              className={`sr-road-cell g${h.gem}${h.source === 2 || h.source === 3 ? ' steered' : ''}${h.jackpot ? ' jackpot' : ''}${h.players > 0 ? ' bets' : ''}`}
              onClick={() => setDrawer(h.gn)}
              title={`#${h.gn}: ${gemOf(h.gem)?.name ?? '—'} (${SOURCE_NAMES[h.source] ?? '—'}) · ${h.players} người · cược ${fmt(h.stake)}, trả ${fmt(h.returned)}${h.jackpotPaid > 0 ? `, hũ ${fmt(h.jackpotPaid)}` : ''}`}
            >
              <img src={`${ART}${gemOf(h.gem)?.dot ?? 'sc_white.png'}`} alt={gemOf(h.gem)?.name ?? ''} />
              <small>{h.gn % 1000}</small>
            </button>
          ))}
          {shownHistory.length === 0 ? <span className="sr-dim">Không có ván nào khớp bộ lọc.</span> : null}
        </div>
        <p className="sr-hint">
          Viền cam: ván có can thiệp (đặt màu hoặc auto thua) · nền vàng: ván nổ hũ · chấm xanh: ván có người thật cược. Bấm một ván để xem chi tiết.
        </p>
      </section>

      <section className="sr-card reveal d3">
        <Title kicker="30 lệnh gần nhất">Nhật ký cần gạt</Title>
        <ul className="sr-log">
          {(table?.log ?? []).map((l) => (
            <li key={l.id}>
              <Dot code={l.gem} />
              <div>
                {l.gn !== null ? (
                  <button type="button" className="sr-link" onClick={() => setDrawer(l.gn)}>
                    #{l.gn}
                  </button>
                ) : (
                  <b>#—</b>
                )}{' '}
                {KIND_NAMES[l.kind] ?? l.kind}: {l.fromGem !== null ? `${gemOf(l.fromGem)?.name ?? l.fromGem} → ` : ''}
                {gemOf(l.gem)?.name ?? l.gem} · <span className={`sr-orderstate s${l.status}`}>{ORDER_NAMES[l.status] ?? l.status}</span>
                <div className="sr-dim">
                  {l.createdBy} · {timeText(l.createdAt)}
                  {l.reason ? ` · ${l.reason}` : ''}
                </div>
              </div>
            </li>
          ))}
          {(table?.log ?? []).length === 0 ? <li className="sr-dim">Chưa có lệnh nào.</li> : null}
        </ul>
      </section>

      {drawer !== null ? <RoundDrawer gn={drawer} onClose={closeDrawer} onExpired={onExpired} /> : null}

      <div className="sr-toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={`sr-toast ${t.kind}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
