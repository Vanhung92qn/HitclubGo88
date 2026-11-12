import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent, ReactNode } from 'react'
import * as api from './api'
import type { ChanBoard, ChanDay, ChanEvent, ChanPlayer, ChanRoundBody, ChanSettingsInput, ChanStep, ChanTableRow } from './api'
import './chan.css'

// Chắn (gid 408), the admin page's version 2 (docs/THIET-KE-CHAN.md §15.9), in Sun Rồng's version 2 style on the system's own surfaces,
// with Chắn's own things as the accents: the client's red mat with the Đông Sơn drum, its long cards, its porcelain plate for the stock,
// its "Ù" and "Xướng ù" letters, its avatars (public/chan/SOURCES.md). Every card of every round in play is here — the admin sees them all,
// the stock in its order and the card a draw takes next. The levers (docs/TINH-NANG-CHO-PHEP.md): a player's order for its next round
// (Thiên Ù, Ù sớm, Không ù) and the bias by label, both at the dealer's flip; the auto-lose % is set on the "Auto thua" page alone (the
// owner, 2026-11-08). They play only while sign-up is closed.
// As the other boards: the board every 2 s, the day every 15 s and on a new round ended (under the host's 60 requests a minute).
const POLL_MS = 2000
const DAY_POLL_MS = 15000
// How long a round just ended stays on the stage (the client shows its results 12 s; the admin keeps it a little longer).
const RESULT_MS = 30000
const ART = '/chan/'

const RANKS = ['Nhị', 'Tam', 'Tứ', 'Ngũ', 'Lục', 'Thất', 'Bát', 'Cửu']
const SUITS = ['Vạn', 'Văn', 'Sách']
const RED = new Set([6, 7, 22, 23, 24])
// The fan beside the page's name: Chắn's red cards (Bát Vạn, Cửu Vạn, Cửu Sách, Chi Chi) and the tilt of each; sparks rise from it.
const HERO_FAN = [
  { id: 24, tilt: -14 },
  { id: 28, tilt: -5 },
  { id: 92, tilt: 6 },
  { id: 96, tilt: 14 },
]
const HERO_SPARKS = [
  { x: '12%', d: '0s' },
  { x: '30%', d: '1.1s' },
  { x: '48%', d: '.5s' },
  { x: '66%', d: '1.9s' },
  { x: '82%', d: '.8s' },
  { x: '94%', d: '2.5s' },
]
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
const KINDS: Record<number, { name: string; cls: string; line: string; rate: string; face: number }> = {
  1: { name: 'Thiên Ù', cls: 'heaven', line: 'Cầm cái, 20 lá đã tròn bài (≥ 6 chắn). Bấm Ù là thắng.', rate: 'chắc thắng', face: 24 },
  2: { name: 'Ù sớm', cls: 'early', line: 'Bài mạnh nhất trong 64 cách chia; nọc nuôi người này (chờ ù là bốc ra lá cần), chặn ghế khác.', rate: '≈ 74 % số ván ù', face: 16 },
  3: { name: 'Không ù', cls: 'never', line: 'Bài yếu nhất trong 64 cách chia; lá cần để ù bị đẩy xuống đáy nọc.', rate: 'còn ù ≈ 5 %', face: 0 },
}
const LEVERS: Record<number, { name: string; cls: string }> = {
  1: { name: 'Bias', cls: 'bias' },
  2: { name: 'Thiên Ù', cls: 'heaven' },
  3: { name: 'Ù sớm', cls: 'early' },
  4: { name: 'Không ù', cls: 'never' },
  5: { name: 'Auto thua', cls: 'auto' },
}
const RULES: Record<number, string> = { 1: 'Tự do', 2: '4-11', 3: 'Suông', 4: '4-7' }
const HALLS: Record<number, string> = { 1: 'Nhà tranh', 2: 'Mái ngói', 3: 'Biệt phủ' }
const STAGES: Record<string, string> = {
  DealerDraw: 'Bốc cái', Dealt: 'Đang chia bài', Opening: 'Nhà cái xét Thiên Ù', Discard: 'Đánh bài', Turn: 'Ăn hay bốc', Drawn: 'Ăn hay dưới',
  Window: 'Chờ ù / chíu', OverWin: 'Chờ ù đè', Return: 'Trả cửa', Calling: 'Xướng cước', Ended: 'Hết ván',
}
const OPTIONS: [string, string][] = [
  ['ChooseDealer', 'bốc cái'], ['Discard', 'đánh'], ['Eat', 'ăn'], ['Draw', 'bốc'], ['Pass', 'dưới'], ['Claim', 'chíu'], ['ReturnCard', 'trả cửa'],
  ['DeclareWin', 'ù'], ['ClaimWin', 'chíu ù'], ['Call', 'xướng'],
]
const PATTERNS: Record<number, string> = {
  1: 'Suông', 2: 'Thông', 3: 'Trì', 4: 'Thiên Ù', 5: 'Địa Ù', 6: 'Chíu', 7: 'Chíu Ù', 8: 'Bòn', 9: 'Ù Bòn', 10: 'Thiên Khai',
  11: 'Phá Thiên', 12: 'Bạch Thủ', 13: 'Bạch Thủ Chi', 14: 'Thập Thành', 15: 'Bạch Định', 16: 'Tám Đỏ', 18: 'Cá Lội Sân Đình',
  20: 'Kính Tứ Chi', 21: 'Lèo', 22: 'Tôm', 23: 'Hoa Rơi Cửa Phật', 24: 'Ngư Ông Bắt Cá', 25: 'Nhà Lầu Xe Hơi Hoa Rơi Cửa Phật',
}
const FAULTS: Record<number, string> = {
  101: 'ăn rồi đánh đúng quân đó', 102: 'ăn cạ đánh quân cùng hàng', 104: 'đánh cả chắn', 105: 'bỏ chắn đánh chắn', 106: 'ăn cạ chuyển chờ',
  107: 'ăn chọn cạ', 108: 'ăn cạ rồi ăn/chíu cùng hàng', 109: 'ăn treo tranh', 110: 'bỏ cạ ăn cạ', 111: 'bỏ chắn ăn cạ', 112: 'bỏ chắn ăn chắn',
  113: 'chíu được nhưng ăn thường', 114: 'có chắn cấu cạ', 115: 'ăn cạ đánh cạ', 116: 'đánh rồi ăn cạ cùng hàng', 117: 'đánh rồi ăn đúng quân đó',
  131: 'bỏ ù rồi ù',
}
const WAYS: Record<string, string> = { Drawn: 'ù lá bốc', ClaimWin: 'chíu ù', AtDeal: 'Thiên Ù' }
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }
type HistoryFilter = 'all' | 'people' | 'steered' | 'won' | 'draw'
const HISTORY_FILTERS: [HistoryFilter, string][] = [
  ['all', 'Tất cả'],
  ['people', 'Có người thật'],
  ['steered', 'Bị chỉnh'],
  ['won', 'Có người ù'],
  ['draw', 'Hoà / huỷ'],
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
function timeText(at: string | null | undefined): string {
  return at ? VN_TIME.format(new Date(at)) : '—'
}
function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v))
}
function faceOf(id: number): number {
  return Math.floor(id / 4)
}
function cardName(id: number): string {
  const face = faceOf(id)
  return face === 24 ? 'Chi Chi' : `${RANKS[face % 8]} ${SUITS[Math.floor(face / 8)]}`
}
function cardsText(ids: readonly number[] | undefined): string {
  return (ids ?? []).map(cardName).join(', ')
}
// The avatar the game shows a player with: avatar_NN, NN = |id mod 20| + 1 (Platform.GameHost Avatars.UrlFor; the Chắn client's atlas).
function avatarOf(playerId: number): string {
  return `${ART}avatars/avatar_${String((Math.abs(playerId) % 20) + 1).padStart(2, '0')}.webp`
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
function optionsText(options: string): string {
  const words = OPTIONS.filter(([flag]) => options.split(', ').includes(flag)).map(([, word]) => word)
  return words.length > 0 ? words.join(' / ') : options
}
function clockOf(options: string): number {
  return options.includes('DeclareWin') || options.includes('ClaimWin') ? 12000 : options.includes('Claim') ? 5000 : options.includes('Call') ? 20000 : 10000
}
function calledOf(call: string | null | undefined): number[] {
  return call && call.startsWith('call:') && call.length > 5 ? call.slice(5).split(',').map(Number) : []
}
function endedAt(round: ChanRoundBody): number | null {
  const at = round.voidedAt ?? round.settledAt ?? round.endedAt
  return at ? new Date(at).getTime() : null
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

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

function Money({ value, ms }: { value: number; ms?: number }): ReactNode {
  return <>{fmt(useTween(value, ms))}</>
}

function Net({ value, tween }: { value: number; tween?: boolean }): ReactNode {
  const shown = useTween(value, tween ? 700 : 0)
  return <span className={`cn-net ${netClass(value)}`}>{signed(shown)}</span>
}

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? { name: String(label), cls: '' }
  return <span className={`cn-tag ${l.cls}`}>{l.name}</span>
}

function Who({ id, name, username, label }: { id: number; name: string; username?: string | null; label: number }): ReactNode {
  return (
    <div className="cn-who">
      <img className="cn-ava" src={avatarOf(id)} alt="" />
      <div className="cn-who-text">
        <div className="cn-who-name">
          <span>{name}</span>
          <Tag label={label} />
        </div>
        <div className="cn-who-id">{username ?? `#${id}`}</div>
      </div>
    </div>
  )
}

function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="cn-ptitle">
      <div>
        {kicker ? <span className="cn-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="cn-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

// A card as the client draws it: its face (id / 4), long and narrow. `fresh` plays the deal; `glow` marks it.
function Card({ id, size = 'md', fresh, glow, tilt, title }: { id: number; size?: 'xs' | 'sm' | 'md' | 'lg'; fresh?: boolean; glow?: string; tilt?: number; title?: string }): ReactNode {
  return (
    <span
      className={`cn-pc ${size}${RED.has(faceOf(id)) ? ' red' : ''}${fresh ? ' fresh' : ''}${glow ? ` glow ${glow}` : ''}`}
      style={tilt !== undefined ? vars({ '--tilt': `${tilt}deg` }) : undefined}
      title={title ?? cardName(id)}
    >
      <img src={`${ART}cards/${faceOf(id)}.png`} alt={cardName(id)} draggable={false} />
    </span>
  )
}

function Back({ size = 'md' }: { size?: 'xs' | 'sm' | 'md' | 'lg' }): ReactNode {
  return (
    <span className={`cn-pc back ${size}`}>
      <img src={`${ART}cards/cover.png`} alt="" draggable={false} />
    </span>
  )
}

function LeverPill({ lever }: { lever: number | null | undefined }): ReactNode {
  if (!lever) return null
  const l = LEVERS[lever]
  return <span className={`cn-lever ${l?.cls ?? ''}`}>{l?.name ?? lever}</span>
}

// A burst of particles from a point: pure CSS, each with its angle and reach.
function Burst({ count = 18, gold }: { count?: number; gold?: boolean }): ReactNode {
  return (
    <span className={`cn-burst${gold ? ' gold' : ''}`} aria-hidden="true">
      {Array.from({ length: count }, (_, i) => (
        <i key={i} style={vars({ '--a': `${(360 / count) * i + (i % 3) * 7}deg`, '--r': `${70 + ((i * 37) % 60)}px`, '--d': `${(i % 5) * 40}ms` })} />
      ))}
    </span>
  )
}

// A countdown ring around an avatar: the share of the clock left.
function Ring({ left, total }: { left: number; total: number }): ReactNode {
  const share = clamp(left / total, 0, 1)
  const c = 2 * Math.PI * 46
  return (
    <svg className={`cn-ring${share < 0.3 ? ' hot' : ''}`} viewBox="0 0 100 100" aria-hidden="true">
      <circle cx="50" cy="50" r="46" className="cn-ring-track" />
      <circle cx="50" cy="50" r="46" className="cn-ring-run" strokeDasharray={c} strokeDashoffset={c * (1 - share)} />
    </svg>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage: a table's round on the client's mat — every hand, the laid pairs, the spots, the stock on its plate, the card in play
// ---------------------------------------------------------------------------------------------------------------------------------

// Where each place sits around the mat: the first at the bottom, then the way play goes.
function positionsOf(seats: number): string[] {
  return seats === 2 ? ['bottom', 'top'] : seats === 3 ? ['bottom', 'right', 'left'] : ['bottom', 'right', 'top', 'left']
}

function SeatZone({
  round,
  place,
  position,
  player,
  serverNow,
  ended,
  onPick,
}: {
  round: ChanRoundBody
  place: number
  position: string
  player: ChanPlayer | undefined
  serverNow: number
  ended: boolean
  onPick: (id: number) => void
}): ReactNode {
  const view = round.view
  const seat = view.seats[place]
  const id = round.playerIds[place]
  const awaited = view.awaited.find((a) => a.seat === place)
  const left = awaited ? awaited.deadline - serverNow : 0
  const fed = view.policy?.fed.includes(place) ?? false
  const starved = view.policy?.starved.includes(place) ?? false
  const winner = view.winner === place
  const target = round.steer?.targetPlayer === id
  const label = round.labels[place] ?? 1
  const known = useRef<Set<number>>(new Set(seat.hand))
  const fresh = new Set(seat.hand.filter((c) => !known.current.has(c)))
  useEffect(() => {
    known.current = new Set(seat.hand)
  }, [seat.hand])
  const net = round.nets?.[place] ?? null
  const spread = Math.min(seat.hand.length, 20)

  return (
    <div className={`cn-seat ${position}${awaited ? ' acting' : ''}${winner ? ' winner' : ''}${seat.flagged ? ' flagged' : ''}${place === view.dealer ? ' dealer' : ''}`}>
      <div className="cn-seat-head">
        <button type="button" className="cn-seat-ava" onClick={() => onPick(id)} title="Đặt lệnh cho người này">
          {awaited && !ended ? <Ring left={left} total={clockOf(awaited.options)} /> : null}
          <img src={avatarOf(id)} alt="" />
          {place === view.dealer ? <span className="cn-dealer-chip">Cái</span> : null}
        </button>
        <div className="cn-seat-text">
          <div className="cn-seat-name">
            <b>{round.names[place]}</b>
            <Tag label={label} />
          </div>
          <div className="cn-seat-money">
            <span>Ví {compact(player?.wallet ?? 0)}</span>
            <span>Giữ {compact(round.holds[place] ?? 0)}</span>
          </div>
          <div className="cn-seat-flags">
            {awaited && !ended ? <span className="cn-flag acting">{optionsText(awaited.options)} · {Math.max(0, Math.ceil(left / 1000))}s</span> : null}
            {fed ? <span className="cn-flag fed">Nuôi nọc</span> : null}
            {starved ? <span className="cn-flag starved">Chặn nọc</span> : null}
            {target && round.steer ? <span className={`cn-flag ${LEVERS[round.steer.lever]?.cls ?? ''}`}>{LEVERS[round.steer.lever]?.name}</span> : null}
            {seat.hanging ? <span className="cn-flag warn">Treo tranh</span> : null}
            {seat.faults.length > 0 ? (
              <span className="cn-flag warn" title={seat.faults.map((f) => `${String(f).padStart(4, '0')} ${FAULTS[f] ?? ''}`).join('\n')}>
                lỗi {seat.faults.map((f) => String(f).padStart(4, '0')).join(', ')}
              </span>
            ) : null}
            {ended && net !== null ? <Net value={net} /> : null}
          </div>
        </div>
      </div>
      <div className="cn-hand" style={vars({ '--n': spread })} aria-label={`Bài trên tay: ${cardsText(seat.hand)}`}>
        {seat.hand.map((c, i) => (
          <Card key={c} id={c} size="sm" fresh={fresh.has(c)} tilt={((i - (seat.hand.length - 1) / 2) * 34) / Math.max(seat.hand.length, 6)} />
        ))}
        {seat.hand.length === 0 ? <span className="cn-dim">không còn lá trên tay</span> : null}
      </div>
      {seat.spot.length > 0 ? (
        <div className="cn-spot" title="Cửa trì: những lá ghế này đã đánh, đã dưới hoặc được trả">
          <span className="cn-spot-word">Cửa trì</span>
          {seat.spot.map((c, i) => (
            <Card key={c} id={c} size="xs" glow={i === seat.spot.length - 1 && c === view.offered ? 'blue' : undefined} />
          ))}
        </div>
      ) : null}
      {seat.laid.length > 0 ? (
        <div className="cn-laid" title="Bài đã hạ (ăn, chíu)">
          {seat.laid.map((set, i) => (
            <span key={i} className={`cn-pair ${set.kind === 'Claimed' ? 'claim' : ''}`}>
              {set.cards.map((c) => (
                <Card key={c} id={c} size="xs" />
              ))}
            </span>
          ))}
        </div>
      ) : null}
      {seat.flagged ? <span className="cn-stamp flag">Bị báo</span> : null}
    </div>
  )
}

function Mat({
  table,
  round,
  ended,
  serverNow,
  reduced,
  onPick,
}: {
  table: ChanTableRow
  round: ChanRoundBody | null
  ended: boolean
  serverNow: number
  reduced: boolean
  onPick: (id: number) => void
}): ReactNode {
  const players = new Map((table.players ?? []).map((p) => [p.id, p]))
  if (!round) {
    // A waiting table: who sits, who is ready.
    const positions = positionsOf(table.capacity)
    return (
      <div className={`cn-mat waiting seats-${table.capacity}`}>
        <div className="cn-mat-bg" aria-hidden="true" />
        <div className="cn-centre">
          <img className="cn-plate" src={`${ART}plate.png`} alt="" />
          <span className="cn-wait-word">{table.seats.length < 2 ? 'Chờ người vào bàn' : 'Chờ chủ bàn bắt đầu'}</span>
        </div>
        {Array.from({ length: table.capacity }, (_, i) => {
          const s = table.seats[i]
          return (
            <div key={i} className={`cn-seat ${positions[i]} empty${s ? '' : ' none'}`}>
              {s ? (
                <div className="cn-seat-head">
                  <button type="button" className="cn-seat-ava" onClick={() => onPick(s.playerId)} title="Đặt lệnh cho người này">
                    <img src={avatarOf(s.playerId)} alt="" />
                  </button>
                  <div className="cn-seat-text">
                    <div className="cn-seat-name">
                      <b>{s.name}</b>
                      <Tag label={s.label} />
                    </div>
                    <div className="cn-seat-money">
                      <span>Ví {compact(s.wallet)}</span>
                    </div>
                    <div className="cn-seat-flags">{s.ready ? <span className="cn-flag ready">Sẵn sàng</span> : <span className="cn-flag">Chưa sẵn sàng</span>}</div>
                  </div>
                </div>
              ) : (
                <span className="cn-seat-free">Ghế trống</span>
              )}
            </div>
          )
        })}
      </div>
    )
  }

  const view = round.view
  const positions = positionsOf(round.playerIds.length)
  const centre = view.exposure ?? view.offered
  const centreWord =
    view.exposure !== null
      ? view.stage === 'Window' || view.stage === 'OverWin'
        ? 'Lá đang hỏi'
        : view.stage === 'Drawn'
          ? 'Lá vừa bốc'
          : 'Lá vừa ra'
      : view.offered !== null
        ? 'Lá đang nằm'
        : null
  const nextCard = view.next !== null && view.stock.length > 0 ? view.stock[view.next] : null
  const winWay = round.way ?? null
  const won = ended && view.winner !== null
  const drawn = ended && view.winner === null

  return (
    <div className={`cn-mat seats-${round.playerIds.length}${ended ? ' ended' : ''}${won ? ' won' : ''}${round.steer ? ' steered' : ''}`}>
      <div className="cn-mat-bg" aria-hidden="true" />
      <div className="cn-centre">
        <div className="cn-stock" title={`Nọc còn ${view.stock.length} lá`}>
          <img className="cn-plate" src={`${ART}plate.png`} alt="" />
          <span className="cn-stock-pile">
            {view.stock.length > 0 ? <Back size="sm" /> : null}
            {view.stock.length > 1 ? <Back size="sm" /> : null}
            {view.stock.length > 2 ? <Back size="sm" /> : null}
          </span>
          <span className="cn-stock-count">
            <b>{view.stock.length}</b> lá nọc
          </span>
        </div>
        {nextCard !== null && !ended ? (
          <div className="cn-next" title="Lá một lần bốc lấy bây giờ (theo chính sách nọc nếu ván bị chỉnh) — chỉ admin thấy">
            <Card id={nextCard} size="sm" glow="gold" />
            <span>Bốc tiếp</span>
          </div>
        ) : null}
        {centre !== null && !ended ? (
          <div key={centre} className="cn-play">
            <span className="cn-play-ring" aria-hidden="true" />
            <Card id={centre} size="lg" fresh />
            <span className="cn-play-word">{centreWord}</span>
          </div>
        ) : null}
        {view.flipped !== null && view.stage === 'Dealt' ? (
          <div className="cn-play">
            <Card id={view.flipped} size="lg" fresh />
            <span className="cn-play-word">Lá lật cái</span>
          </div>
        ) : null}
        {view.stage === 'Calling' && !ended ? <img className="cn-banner" src={`${ART}text_xuong_u.png`} alt="Xướng ù" /> : null}
        {won ? (
          <div className="cn-win">
            {!reduced ? <Burst count={22} gold /> : null}
            <img className="cn-win-word" src={`${ART}${winWay === 'ClaimWin' ? 'text_chiu_u.png' : 'text_u.png'}`} alt="Ù" />
            <span className="cn-win-who">
              {round.names[view.winner!]} · {WAYS[winWay ?? ''] ?? 'ù'}
              {view.verdict ? ` · ${view.verdict.points} điểm${view.verdict.outcome === 'Right' ? '' : ' (xướng sai)'}` : ''}
            </span>
          </div>
        ) : null}
        {drawn ? (
          <div className="cn-win draw">
            <span className="cn-draw-word">{round.status === 3 ? 'Huỷ ván · hoàn tiền' : 'Hoà cả làng'}</span>
          </div>
        ) : null}
      </div>
      {round.playerIds.map((_, place) => (
        <SeatZone
          key={place}
          round={round}
          place={place}
          position={positions[place]}
          player={players.get(round.playerIds[place])}
          serverNow={serverNow}
          ended={ended}
          onPick={onPick}
        />
      ))}
    </div>
  )
}

// The stock in its order: the card a draw takes now marked (a steered round's policy may take one below the top).
function StockStrip({ round }: { round: ChanRoundBody }): ReactNode {
  const view = round.view
  const [open, setOpen] = useState(false)
  if (view.stock.length === 0) return null
  const shown = open ? view.stock : view.stock.slice(0, 14)
  return (
    <div className="cn-stockstrip">
      <div className="cn-stockstrip-head">
        <span className="cn-kicker">Nọc theo thứ tự · {view.stock.length} lá · chỉ admin thấy</span>
        <button type="button" className="cn-link" onClick={() => setOpen(!open)}>
          {open ? 'Thu gọn' : 'Xem cả nọc'}
        </button>
      </div>
      <div className="cn-stockstrip-cards">
        {shown.map((c, i) => (
          <span key={c} className={`cn-stockslot${i === view.next ? ' next' : ''}`}>
            <Card id={c} size="xs" glow={i === view.next ? 'gold' : undefined} />
            <small>{i + 1}</small>
          </span>
        ))}
        {!open && view.stock.length > shown.length ? <span className="cn-dim">… còn {view.stock.length - shown.length} lá</span> : null}
      </div>
      {view.policy ? (
        <p className="cn-hint">
          Ván bị chỉnh: nọc{view.policy.fed.length > 0 ? ` nuôi ${view.policy.fed.map((p) => round.names[p]).join(', ')}` : ''}
          {view.policy.starved.length > 0 ? ` · chặn ${view.policy.starved.map((p) => round.names[p]).join(', ')}` : ''}. Lá viền vàng là lá lần bốc kế tiếp
          sẽ lấy; lá bị bỏ qua xuống đáy nọc.
        </p>
      ) : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Players of a table
// ---------------------------------------------------------------------------------------------------------------------------------

function PlayersTable({ table, round, ended }: { table: ChanTableRow; round: ChanRoundBody | null; ended: boolean }): ReactNode {
  const players = table.players ?? []
  const placeOf = (id: number): number => round?.playerIds.indexOf(id) ?? -1
  return (
    <div className="cn-tablewrap">
      <table className="cn-table">
        <thead>
          <tr>
            <th>Người chơi</th>
            <th>IP</th>
            <th className="num">Ví</th>
            <th className="num">Ví + két</th>
            <th className="num">Giữ ván này</th>
            <th className="num">Ván này</th>
            <th className="num">Chắn trọn đời</th>
            <th className="num">Mọi game</th>
          </tr>
        </thead>
        <tbody>
          {players.map((p) => {
            const place = placeOf(p.id)
            const net = place >= 0 && ended ? (round?.nets?.[place] ?? null) : null
            return (
              <tr key={p.id}>
                <td>
                  <Who id={p.id} name={p.name} username={p.username} label={p.label} />
                </td>
                <td className="cn-mono cn-dim">{p.ip ?? '—'}</td>
                <td className="num">
                  <Money value={p.wallet} />
                </td>
                <td className="num">{fmt(p.balance)}</td>
                <td className="num">{place >= 0 ? fmt(round!.holds[place]) : '—'}</td>
                <td className="num">{net !== null ? <Net value={net} /> : <span className="cn-dim">{place >= 0 ? 'đang chơi' : '—'}</span>}</td>
                <td className="num">
                  <Net value={p.chanNet} />
                  <div className="cn-sub">{fmt(p.chanRounds)} ván</div>
                </td>
                <td className="num">
                  <Net value={p.pnl} />
                </td>
              </tr>
            )
          })}
          {players.length === 0 ? (
            <tr>
              <td colSpan={8} className="cn-empty-row">
                Bàn chưa có ai ngồi.
              </td>
            </tr>
          ) : null}
        </tbody>
      </table>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The day
// ---------------------------------------------------------------------------------------------------------------------------------

type CurvePoint = ChanDay['rounds'][number] & { rakeSum: number; peopleSum: number }

function DayCurve({ rounds }: { rounds: ChanDay['rounds'] }): ReactNode {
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
    return <p className="cn-empty">Cần ít nhất hai ván đã kết thúc trong ngày để vẽ đường.</p>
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
    <div ref={box} className="cn-curve">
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
            <line className={v === 0 ? 'cn-baseline' : 'cn-grid'} x1={L} x2={W - R} y1={y(v)} y2={y(v)} />
            <text className="cn-axis" x={L - 8} y={y(v) + 4} textAnchor="end">
              {compact(v)}
            </text>
          </g>
        ))}
        <path d={area} className="cn-curve-wash" />
        <path d={peopleLine} className="cn-curve-people" pathLength={1} />
        <path d={rakeLine} className="cn-curve-rake" pathLength={1} />
        <circle cx={x(series.length - 1)} cy={y(last.rakeSum)} r="4.5" className="cn-curve-dot rake" />
        <circle cx={x(series.length - 1)} cy={y(last.peopleSum)} r="4" className="cn-curve-dot people" />
        <text className="cn-curve-end rake" x={x(series.length - 1) + 10} y={y(last.rakeSum) + 4}>
          {compactSigned(last.rakeSum)}
        </text>
        <text className="cn-curve-end people" x={x(series.length - 1) + 10} y={y(last.peopleSum) + 4}>
          {compactSigned(last.peopleSum)}
        </text>
        {hover !== null && shown ? (
          <g>
            <line className="cn-crosshair" x1={x(hover)} x2={x(hover)} y1={T} y2={H - B} />
            <circle cx={x(hover)} cy={y(shown.rakeSum)} r="4.5" className="cn-curve-dot rake" />
            <circle cx={x(hover)} cy={y(shown.peopleSum)} r="4" className="cn-curve-dot people" />
          </g>
        ) : null}
        <text className="cn-axis" x={L} y={H - 7}>
          #{series[0].gn}
        </text>
        <text className="cn-axis" x={W - R} y={H - 7} textAnchor="end">
          #{last.gn}
        </text>
      </svg>
      <div className="cn-legend">
        <span className="rake">Phế nhà cái cộng dồn</span>
        <span className="people">Người thật lãi / lỗ cộng dồn</span>
      </div>
      {shown && hover !== null ? (
        <div className="cn-tip" style={vars({ left: `${clamp((x(hover) / W) * 100, 18, 82)}%` })}>
          <b>Ván #{shown.gn}</b>
          <span>
            phế {fmt(shown.rake)} · cộng dồn {fmt(shown.rakeSum)}
          </span>
          <span>
            người thật {signed(shown.peopleNet)} · cộng dồn {signed(shown.peopleSum)}
          </span>
          <span>
            {shown.status === 3 ? 'huỷ, hoàn tiền' : shown.winner === null ? 'hoà' : `ù · ${shown.called.map((p) => PATTERNS[p] ?? p).join(', ') || 'không xướng'}`}
            {shown.lever ? ` · ${LEVERS[shown.lever]?.name}` : ''}
          </span>
        </div>
      ) : null}
    </div>
  )
}

function Outcomes({ totals }: { totals: ChanDay['totals'] }): ReactNode {
  const parts = [
    { key: 'won', name: 'Có người ù', value: totals.wins },
    { key: 'draw', name: 'Hoà cả làng', value: totals.draws },
    { key: 'void', name: 'Huỷ, hoàn', value: totals.voided },
  ]
  const total = Math.max(1, parts.reduce((s, p) => s + p.value, 0))
  const c = 2 * Math.PI * 40
  let at = 0
  return (
    <div className="cn-donut-wrap">
      <svg className="cn-donut" viewBox="0 0 100 100" role="img" aria-label="Kết cục các ván hôm nay">
        <circle cx="50" cy="50" r="40" className="cn-donut-track" />
        {parts.map((p) => {
          const len = (p.value / total) * c
          const el = <circle key={p.key} cx="50" cy="50" r="40" className={`cn-donut-part ${p.key}`} strokeDasharray={`${len} ${c - len}`} strokeDashoffset={-at} />
          at += len
          return el
        })}
        <text x="50" y="48" textAnchor="middle" className="cn-donut-num">
          {totals.rounds}
        </text>
        <text x="50" y="62" textAnchor="middle" className="cn-donut-word">
          ván
        </text>
      </svg>
      <ul className="cn-donut-legend">
        {parts.map((p) => (
          <li key={p.key} className={p.key}>
            <i />
            {p.name} <b>{p.value}</b>
            <span className="cn-dim"> · {Math.round((p.value / total) * 100)}%</span>
          </li>
        ))}
      </ul>
    </div>
  )
}

function PatternBars({ patterns, wins }: { patterns: ChanDay['patterns']; wins: number }): ReactNode {
  const rows = [...patterns].sort((a, b) => b.count - a.count || a.id - b.id)
  const most = Math.max(1, ...rows.map((r) => r.count))
  if (rows.length === 0) return <p className="cn-empty">Chưa có ván ù nào hôm nay.</p>
  return (
    <ul className="cn-bars">
      {rows.map((r) => (
        <li key={r.id}>
          <span className="cn-bar-name">{PATTERNS[r.id] ?? `Cước ${r.id}`}</span>
          <span className="cn-bar-track">
            <i style={vars({ '--w': `${(r.count / most) * 100}%` })} />
          </span>
          <b>{r.count}</b>
          <span className="cn-dim">{wins > 0 ? `${Math.round((r.count / wins) * 100)}%` : ''}</span>
        </li>
      ))}
    </ul>
  )
}

type PlayerSort = 'net' | 'rounds' | 'wins' | 'rake'

function PlayersToday({ players }: { players: ChanDay['players'] }): ReactNode {
  const [sort, setSort] = useState<PlayerSort>('net')
  const [desc, setDesc] = useState(true)
  const rows = useMemo(() => {
    const key = (p: ChanDay['players'][number]): number => (sort === 'net' ? p.net : sort === 'rounds' ? p.rounds : sort === 'wins' ? p.wins : p.rake)
    return [...players].sort((a, b) => (desc ? key(b) - key(a) : key(a) - key(b)) || a.id - b.id)
  }, [players, sort, desc])

  function head(k: PlayerSort, text: string): ReactNode {
    const on = sort === k
    return (
      <th className="num" aria-sort={on ? (desc ? 'descending' : 'ascending') : 'none'}>
        <button
          type="button"
          className={`cn-sort${on ? ' on' : ''}`}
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
    <div className="cn-tablewrap">
      <table className="cn-table">
        <thead>
          <tr>
            <th className="rank">#</th>
            <th>Người chơi</th>
            {head('rounds', 'Ván')}
            {head('wins', 'Ù')}
            <th className="num">Tiền giữ</th>
            {head('rake', 'Phế đã trả')}
            {head('net', 'Lãi / lỗ')}
          </tr>
        </thead>
        <tbody>
          {rows.map((p, i) => (
            <tr key={p.id}>
              <td className="rank">{i < 3 ? <span className={`cn-medal m${i + 1}`}>{i + 1}</span> : i + 1}</td>
              <td>
                <Who id={p.id} name={p.name} username={p.username} label={p.label} />
              </td>
              <td className="num">{fmt(p.rounds)}</td>
              <td className="num">
                {p.wins > 0 ? <span className="cn-wins">{p.wins}</span> : <span className="cn-dim">0</span>}
                <div className="cn-sub">{p.rounds > 0 ? `${Math.round((p.wins / p.rounds) * 100)}%` : ''}</div>
              </td>
              <td className="num">{compact(p.held)}</td>
              <td className="num">{fmt(p.rake)}</td>
              <td className="num">
                <Net value={p.net} />
              </td>
            </tr>
          ))}
          {rows.length === 0 ? (
            <tr>
              <td colSpan={7} className="cn-empty-row">
                Hôm nay chưa có ván nào đã kết thúc.
              </td>
            </tr>
          ) : null}
        </tbody>
      </table>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// A past round, opened from the history: the deal, every move replayed on a small mat, the call
// ---------------------------------------------------------------------------------------------------------------------------------

// One event of a round, as words.
function said(e: ChanEvent, names: readonly string[]): string {
  const who = (seat?: number): string => (seat === undefined ? '' : (names[seat] ?? `Ghế ${seat}`))
  const card = cardsText(e.cards)
  switch (e.type) {
    case 'StockChosen':
      return `${who(e.seat)} chọn nhóm ${e.group} làm nọc`
    case 'DealerFound':
      return `Lật ${card}: ${who(e.seat)} cầm cái`
    case 'Opened':
      return `Chia xong — ${who(e.seat)} đi trước`
    case 'Discarded':
      return `${who(e.seat)} đánh ${card}`
    case 'Drew':
      return `${who(e.seat)} bốc ${card}`
    case 'Passed':
      return `${who(e.seat)} dưới ${card}`
    case 'Ate':
      // A seat may eat the card it has just drawn itself: then it comes from the stock, not from another seat.
      return `${who(e.seat)} ăn ${cardName(e.cards![1])} ${e.from === e.seat ? 'vừa bốc' : `của ${who(e.from)}`} bằng ${cardName(e.cards![0])}`
    case 'WindowOpened':
      return `Chờ ${(e.seats ?? []).map((s) => who(s)).join(', ')} quyết với ${card}`
    case 'Claimed':
      return `${who(e.seat)} chíu ${card}`
    case 'SkippedClaim':
      return `${who(e.seat)} bỏ chíu`
    case 'Returned':
      return `${who(e.seat)} trả cửa ${card} cho ${who(e.to)}`
    case 'WinDeclared':
      return `${who(e.seat)} báo ù${e.byClaim ? ' (chíu ù)' : ''}`
    case 'SkippedWin':
      return `${who(e.seat)} bỏ ù`
    case 'Faulted':
      return `${who(e.seat)} phạm lỗi ${String(e.fault).padStart(4, '0')} ${FAULTS[e.fault ?? 0] ?? ''} (${card})`
    case 'Flagged':
      return `${who(e.seat)} bị báo`
    case 'Won':
      return `${who(e.seat)} ù — ${WAYS[e.way ?? ''] ?? e.way}`
    case 'Called':
      return `${who(e.seat)} xướng ${(e.called ?? []).map((p) => PATTERNS[p] ?? p).join(', ') || '(không xướng)'} — ${e.outcome === 'Right' ? 'đúng' : 'sai'}, ${e.points} điểm`
    case 'Drawn':
      return `Hoà cả làng (${e.reason === 'StockOut' ? 'hết nọc' : 'mọi ghế bị báo'})`
    case 'MachinePlayed':
      return `Máy đánh hộ ${who(e.seat)}: ${e.move}`
    default:
      return e.type
  }
}

function eventIcon(type: string): string {
  return (
    {
      Drew: 'draw', Passed: 'pass', Discarded: 'discard', Ate: 'eat', Claimed: 'claim', Returned: 'return', Won: 'win', WinDeclared: 'win', Called: 'call',
      Faulted: 'fault', Flagged: 'fault', DealerFound: 'deal', Opened: 'deal', StockChosen: 'deal', Drawn: 'draw-end', MachinePlayed: 'machine',
    }[type] ?? 'other'
  )
}

function MiniMat({ step, round }: { step: ChanStep; round: ChanRoundBody }): ReactNode {
  const positions = positionsOf(step.seats.length)
  const centre = step.exposure ?? step.offered
  return (
    <div className={`cn-minimat seats-${step.seats.length}`}>
      <div className="cn-mat-bg" aria-hidden="true" />
      <div className="cn-centre">
        <div className="cn-stock small">
          <img className="cn-plate" src={`${ART}plate.png`} alt="" />
          <span className="cn-stock-count">
            <b>{step.stock}</b> nọc
          </span>
        </div>
        {centre !== null ? (
          <div key={centre} className="cn-play small">
            <Card id={centre} size="sm" fresh />
          </div>
        ) : null}
      </div>
      {step.seats.map((s, place) => (
        <div key={place} className={`cn-miniseat ${positions[place]}${step.actor === place ? ' acting' : ''}${step.winner === place ? ' winner' : ''}`}>
          <div className="cn-miniseat-name">
            <img src={avatarOf(round.playerIds[place])} alt="" />
            <b>{round.names[place]}</b>
            {step.dealer === place ? <span className="cn-dealer-chip small">Cái</span> : null}
            {s.flagged ? <span className="cn-flag warn">bị báo</span> : null}
          </div>
          <div className="cn-minihand">
            {s.hand.map((c) => (
              <Card key={c} id={c} size="xs" />
            ))}
          </div>
          {s.laid.length > 0 ? (
            <div className="cn-laid small">
              {s.laid.map((set, i) => (
                <span key={i} className="cn-pair">
                  {set.map((c) => (
                    <Card key={c} id={c} size="xs" />
                  ))}
                </span>
              ))}
            </div>
          ) : null}
          {s.spot.length > 0 ? (
            <div className="cn-minispot">
              {s.spot.slice(-6).map((c) => (
                <Card key={c} id={c} size="xs" />
              ))}
            </div>
          ) : null}
        </div>
      ))}
    </div>
  )
}

function RoundDrawer({ id, onClose, onExpired }: { id: number; onClose: () => void; onExpired: () => void }): ReactNode {
  const [round, setRound] = useState<ChanRoundBody | null>(null)
  const [missing, setMissing] = useState(false)
  const [at, setAt] = useState(0)
  const [playing, setPlaying] = useState(false)
  const closeRef = useRef<HTMLButtonElement>(null)
  const reduced = useReducedMotion()
  const listRef = useRef<HTMLOListElement>(null)

  useEffect(() => {
    let alive = true
    setRound(null)
    setMissing(false)
    void (async () => {
      const r = await api.getChanRound(id)
      if (!alive) return
      if (r.ok) {
        setRound(r.value)
        setAt(0)
      } else if (r.status === 401) onExpired()
      else setMissing(true)
    })()
    return () => {
      alive = false
    }
  }, [id, onExpired])

  useEffect(() => {
    closeRef.current?.focus()
    const k = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', k)
    return () => window.removeEventListener('keydown', k)
  }, [onClose])

  const lines = round?.lines ?? []
  useEffect(() => {
    if (!playing || lines.length === 0) return
    const h = window.setInterval(() => setAt((a) => (a + 1 < lines.length ? a + 1 : (setPlaying(false), a))), reduced ? 900 : 650)
    return () => window.clearInterval(h)
  }, [playing, lines.length, reduced])

  useEffect(() => {
    listRef.current?.querySelector('.on')?.scrollIntoView({ block: 'nearest' })
  }, [at])

  const step = lines[at]?.state ?? null
  const view = round?.view
  const won = view && view.winner !== null
  const steps = lines.length

  return (
    <div className="cn-drawer-back" role="presentation" onClick={onClose}>
      <aside className="cn-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${round?.gn ?? ''}`} onClick={(e) => e.stopPropagation()}>
        <header className={`cn-drawer-head${won ? ' won' : ''}`}>
          {won ? <img className="cn-drawer-u" src={`${ART}${round?.way === 'ClaimWin' ? 'text_chiu_u.png' : 'text_u.png'}`} alt="Ù" /> : <span className="cn-drawer-draw">{round?.status === 3 ? 'Huỷ' : 'Hoà'}</span>}
          <div>
            <span className="cn-kicker">Chi tiết ván</span>
            <h3>
              #{round?.gn ?? '…'} {round ? <span className="cn-dim">· bàn #{round.tableId} · {fmt(round.stake)} · {RULES[round.rule]}</span> : null}
            </h3>
            {round ? (
              <div className="cn-drawer-tags">
                <LeverPill lever={round.steer?.lever} />
                {won && view ? (
                  <span className="cn-badge win">
                    {round.names[view.winner!]} {WAYS[round.way ?? ''] ?? 'ù'}
                  </span>
                ) : null}
                {view?.verdict ? (
                  <span className={`cn-badge ${view.verdict.outcome === 'Right' ? 'right' : 'wrong'}`}>
                    {view.verdict.called.map((p) => PATTERNS[p] ?? p).join(', ') || 'không xướng'} · {view.verdict.points} điểm
                  </span>
                ) : null}
              </div>
            ) : null}
          </div>
          <button ref={closeRef} type="button" className="cn-x" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {missing ? <p className="cn-empty">Không đọc được ván này (ván cũ có thể đã được nén).</p> : null}
        {!round && !missing ? <div className="cn-skeleton" aria-label="Đang tải" /> : null}
        {round && view ? (
          <div className="cn-drawer-body">
            <div className="cn-drawer-meta">
              <span>Bắt đầu {timeText(round.startedAt)}</span>
              <span>Kết thúc {timeText(round.endedAt)}</span>
              <span>{steps} nước</span>
              <span>Trần {fmt(round.cap)}</span>
            </div>

            <h4 className="cn-h3">Kết quả</h4>
            <div className="cn-result-rows">
              {round.playerIds.map((pid, place) => (
                <div key={pid} className={`cn-result-row${view.winner === place ? ' winner' : ''}`}>
                  <Who id={pid} name={round.names[place]} username={round.usernames?.[place]} label={round.labels[place] ?? 1} />
                  <span className="cn-dim">giữ {fmt(round.holds[place])}</span>
                  <span className="cn-dim">phế {fmt(round.rakes?.[place] ?? 0)}</span>
                  <Net value={round.nets?.[place] ?? 0} />
                </div>
              ))}
            </div>

            {round.dealt ? (
              <>
                <h4 className="cn-h3">Bài chia</h4>
                <div className="cn-dealt">
                  {round.dealt.map((hand, place) => (
                    <div key={place} className="cn-dealt-row">
                      <span className="cn-dealt-name">
                        {round.names[place]}
                        {view.dealer === place ? <span className="cn-dealer-chip small">Cái</span> : null}
                      </span>
                      <div className="cn-dealt-cards">
                        {hand.map((c) => (
                          <Card key={c} id={c} size="xs" />
                        ))}
                      </div>
                    </div>
                  ))}
                </div>
              </>
            ) : null}

            {steps > 0 ? (
              <>
                <h4 className="cn-h3">Phát lại · nước {at + 1}/{steps}</h4>
                {step ? <MiniMat step={step} round={round} /> : null}
                <div className="cn-replay-bar">
                  <button type="button" className="cn-rbtn" onClick={() => setAt(0)} aria-label="Về đầu">
                    ⏮
                  </button>
                  <button type="button" className="cn-rbtn" onClick={() => setAt((a) => Math.max(0, a - 1))} aria-label="Lùi một nước">
                    ◀
                  </button>
                  <button type="button" className="cn-rbtn play" onClick={() => setPlaying(!playing)} aria-label={playing ? 'Dừng' : 'Chạy'}>
                    {playing ? '❚❚' : '▶'}
                  </button>
                  <button type="button" className="cn-rbtn" onClick={() => setAt((a) => Math.min(steps - 1, a + 1))} aria-label="Tới một nước">
                    ▶
                  </button>
                  <button type="button" className="cn-rbtn" onClick={() => setAt(steps - 1)} aria-label="Về cuối">
                    ⏭
                  </button>
                  <input type="range" min={0} max={steps - 1} value={at} onChange={(e) => setAt(Number(e.target.value))} aria-label="Nước" />
                </div>
                <ol ref={listRef} className="cn-timeline">
                  {lines.map((line, i) => (
                    <li key={i} className={i === at ? 'on' : i < at ? 'past' : undefined}>
                      <button type="button" onClick={() => setAt(i)}>
                        <span className="cn-tl-time">{timeText(new Date(line.atMs).toISOString())}</span>
                        <span className="cn-tl-events">
                          {line.events
                            .filter((e) => e.type !== 'WindowOpened')
                            .map((e, j) => (
                              <span key={j} className={`cn-tl-ev ${eventIcon(e.type)}`}>
                                <i aria-hidden="true" />
                                {said(e, round.names)}
                                {e.cards && e.cards.length > 0 && e.type !== 'Faulted' ? (
                                  <span className="cn-tl-cards">
                                    {e.cards.map((c) => (
                                      <Card key={c} id={c} size="xs" />
                                    ))}
                                  </span>
                                ) : null}
                              </span>
                            ))}
                          {line.byClock ? <small className="cn-dim">hết giờ</small> : null}
                        </span>
                      </button>
                    </li>
                  ))}
                </ol>
              </>
            ) : null}
          </div>
        ) : null}
      </aside>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page
// ---------------------------------------------------------------------------------------------------------------------------------

export default function Chan({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<ChanBoard | null>(null)
  const [day, setDay] = useState<ChanDay | null>(null)
  const [stale, setStale] = useState(false)
  const [denied, setDenied] = useState(false)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [now, setNow] = useState(() => Date.now())
  const [reload, setReload] = useState(0)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [selected, setSelected] = useState<number | null>(null)
  const [settings, setSettings] = useState<ChanSettingsInput | null>(null)
  const [player, setPlayer] = useState('')
  const [kind, setKind] = useState(1)
  const [note, setNote] = useState('')
  const [drawer, setDrawer] = useState<number | null>(null)
  const [filter, setFilter] = useState<HistoryFilter>('all')
  const toastId = useRef(0)
  const formRef = useRef<HTMLElement>(null)
  const reduced = useReducedMotion()

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const r = await api.getChanTable()
      if (!alive) return
      if (r.ok) {
        setBoard(r.value)
        setStale(false)
        setSkew(r.value.nowMs - (sent + Date.now()) / 2)
      } else if (r.status === 401) onExpired()
      else if (r.status === 403) setDenied(true)
      else setStale(true)
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [onExpired, reload])

  // The day: every 15 s, and again as soon as a new round has ended.
  const newest = board?.history[0]?.id ?? null
  useEffect(() => {
    let alive = true
    async function read(): Promise<void> {
      const d = await api.getChanDay()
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
  }, [newest, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(h)
  }, [])

  // The form starts from what the board says, once; a save reloads it.
  useEffect(() => {
    if (!board?.settings || settings) return
    const { updatedBy: _by, updatedAt: _at, ...input } = board.settings
    setSettings(input)
  }, [board, settings])

  const serverNow = now + skew
  const tables = board?.tables ?? []
  // A round shown on a table: the one in play, else the one just ended while it is fresh.
  const shownOf = useCallback(
    (t: ChanTableRow): { round: ChanRoundBody | null; ended: boolean } => {
      if (t.round) return { round: t.round, ended: t.round.view.stage === 'Ended' }
      if (t.last) {
        const at = endedAt(t.last)
        if (at !== null && serverNow - at < RESULT_MS) return { round: t.last, ended: true }
      }
      return { round: null, ended: false }
    },
    [serverNow],
  )
  const playing = tables.filter((t) => t.round)
  useEffect(() => {
    if (tables.length === 0) return
    if (selected === null || !tables.some((t) => t.id === selected)) setSelected((playing[0] ?? tables[0]).id)
  }, [tables, playing, selected])
  const table = tables.find((t) => t.id === selected) ?? null
  const shown = table ? shownOf(table) : { round: null, ended: false }
  const people = tables.flatMap((t) => (t.players ?? []).filter((p) => p.kind !== 2))
  const day0 = board?.day ?? null

  function toast(k: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind: k, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5500)
  }

  function refused(error: string, status: number): void {
    if (status === 401) onExpired()
    else if (error === 'disabled') toast('err', 'Chỉ dùng được khi đăng ký đóng.')
    else if (error === 'player') toast('err', 'Không có người chơi này.')
    else if (error === 'out_of_bounds') toast('err', 'Giá trị ngoài giới hạn.')
    else if (error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không thực hiện được.')
  }

  async function run<T>(call: Promise<api.Result<T>>, done: string): Promise<void> {
    setBusy(true)
    const r = await call
    setBusy(false)
    if (r.ok) {
      toast('ok', done)
      setReload((x) => x + 1)
    } else refused(r.error, r.status)
  }

  function pick(id: number): void {
    setPlayer(String(id))
    formRef.current?.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'center' })
  }

  const history = board?.history ?? []
  const shownHistory = history.filter((h) => {
    const persons = (h.kinds ?? []).filter((k) => k !== 2).length
    return filter === 'all'
      ? true
      : filter === 'people'
        ? persons > 0
        : filter === 'steered'
          ? h.lever !== null
          : filter === 'won'
            ? h.status === 2 && h.winner !== null
            : h.status === 3 || h.winner === null
  })
  const pending = (board?.orders ?? []).filter((o) => o.status === 1)
  const done = (board?.orders ?? []).filter((o) => o.status !== 1)
  const chosen = people.find((p) => String(p.id) === player) ?? null

  if (denied) {
    return (
      <div className="card card-pad" role="alert">
        Trang này cần quyền Super Admin.
      </div>
    )
  }

  return (
    <div className={`cn${reduced ? ' calm' : ''}`}>
      <header className="cn-hero reveal">
        <div className="cn-hero-fan" aria-hidden="true">
          {HERO_FAN.map((c) => (
            <Card key={c.id} id={c.id} size="sm" tilt={c.tilt} title="" />
          ))}
          <span className="cn-hero-sparks">
            {HERO_SPARKS.map((p) => (
              <i key={p.x} style={vars({ '--x': p.x, '--d': p.d })} />
            ))}
          </span>
        </div>
        <div className="cn-hero-text">
          <span className="cn-kicker">Chỉnh cầu · gid 408</span>
          <h1>Chắn</h1>
        </div>
        <div className="cn-hero-side">
          <div className={`cn-live${stale ? ' stale' : ''}`} role="status">
            <i aria-hidden="true" />
            {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
            <span> · {new Date(serverNow).toLocaleTimeString('vi-VN')}</span>
          </div>
          <span className={`cn-chip ${board?.open ? 'ok' : 'off'}`}>Công tắc {board?.open ? 'mở' : 'đóng'}</span>
          <span className={`cn-chip ${board?.settings?.bots ? 'ok' : 'off'}`}>Bot {board?.settings?.bots ? 'bật' : 'tắt'}</span>
          <span className="cn-chip">Bias {board?.settings?.biasPercent ?? 0}%</span>
        </div>
      </header>

      <section className="cn-kpis reveal d1">
        <div>
          <span>Bàn đang chơi</span>
          <b>
            <Money value={playing.length} />
            <small> / {tables.length}</small>
          </b>
        </div>
        <div>
          <span>Ván hôm nay</span>
          <b>
            <Money value={day0?.rounds ?? 0} />
          </b>
          <small>
            {day0 ? `${day0.wins} ù · ${day0.draws} hoà${day0.voided ? ` · ${day0.voided} huỷ` : ''}` : '—'}
          </small>
        </div>
        <div className="gold">
          <span>Phế nhà cái thu</span>
          <b>
            <Money value={day0?.rake ?? 0} />
          </b>
          <small>2 % phần lãi mỗi ván</small>
        </div>
        <div>
          <span>Người thật</span>
          <b>
            <Net value={day0?.peopleNet ?? 0} tween />
          </b>
          <small>lãi / lỗ hôm nay</small>
        </div>
        <div>
          <span>Bot</span>
          <b>
            <Net value={day0?.botsNet ?? 0} tween />
          </b>
          <small>lãi / lỗ hôm nay</small>
        </div>
        <div>
          <span>Ván bị chỉnh</span>
          <b>
            <Money value={day0?.steered ?? 0} />
          </b>
          <small>{pending.length} lệnh đang chờ</small>
        </div>
      </section>

      <section className="cn-card cn-stagecard reveal d1">
        <Title
          kicker={`${tables.length} bàn đang mở · bấm một bàn để xem`}
          aside={
            shown.round ? (
              <span className="cn-dim">
                Ván #{shown.round.gn} · {STAGES[shown.round.view.stage] ?? shown.round.view.stage}
                {shown.round.moveCount ? ` · ${shown.round.moveCount} nước` : ''}
              </span>
            ) : null
          }
        >
          Chiếu bạc
        </Title>
        <div className="cn-tabletabs" role="tablist">
          {tables.map((t) => {
            const s = shownOf(t)
            return (
              <button
                key={t.id}
                type="button"
                role="tab"
                aria-selected={t.id === selected}
                className={`cn-tabletab${t.id === selected ? ' on' : ''}${t.round ? ' is-live' : s.ended ? ' is-just' : ''}`}
                onClick={() => setSelected(t.id)}
              >
                <span className="cn-tabletab-top">
                  <b>Bàn #{t.id}</b>
                  {t.code ? <small>mã {t.code}</small> : null}
                  {t.round?.steer ? <LeverPill lever={t.round.steer.lever} /> : null}
                </span>
                <span className="cn-tabletab-mid">
                  {fmt(t.stake)} · {RULES[t.rule]}
                  {t.denLang === 1 ? ' · đền làng' : ''} · {HALLS[t.hallType] ?? ''}
                </span>
                <span className="cn-tabletab-seats">
                  {Array.from({ length: t.capacity }, (_, i) => {
                    const st = t.seats[i]
                    return st ? <img key={i} src={avatarOf(st.playerId)} alt="" title={st.name} /> : <i key={i} />
                  })}
                  <em>{t.round ? STAGES[t.round.view.stage] ?? 'Đang chơi' : s.ended ? 'Vừa xong' : 'Đang chờ'}</em>
                </span>
              </button>
            )
          })}
          {tables.length === 0 ? <p className="cn-empty">Chưa có bàn nào mở.</p> : null}
        </div>
        {table ? (
          <>
            <Mat table={table} round={shown.round} ended={shown.ended} serverNow={serverNow} reduced={reduced} onPick={pick} />
            {shown.round && !shown.ended ? <StockStrip round={shown.round} /> : null}
            <h3 className="cn-h3">Người ngồi bàn #{table.id}</h3>
            <PlayersTable table={table} round={shown.round} ended={shown.ended} />
          </>
        ) : null}
      </section>

      <div className="cn-controls">
        <section ref={formRef} className="cn-card reveal d2">
          <Title kicker="Áp ở lúc lật cái ván kế tiếp của người đó">Lệnh một người</Title>
          <div className="cn-kinds" role="radiogroup" aria-label="Loại lệnh">
            {[1, 2, 3].map((k) => {
              const K = KINDS[k]
              return (
                <button key={k} type="button" role="radio" aria-checked={kind === k} className={`cn-kind ${K.cls}${kind === k ? ' on' : ''}`} onClick={() => setKind(k)}>
                  <span className="cn-kind-art" aria-hidden="true">
                    <img src={`${ART}cards/${K.face}.png`} alt="" />
                  </span>
                  <span className="cn-kind-text">
                    <b>{K.name}</b>
                    <small>{K.line}</small>
                    <em>{K.rate}</em>
                  </span>
                </button>
              )
            })}
          </div>
          <div className="cn-pick">
            <span className="cn-kicker">Người đang ngồi (bấm để chọn)</span>
            <div className="cn-pick-list">
              {people.map((p) => (
                <button key={p.id} type="button" className={`cn-pick-one${String(p.id) === player ? ' on' : ''}`} onClick={() => setPlayer(String(p.id))}>
                  <img src={avatarOf(p.id)} alt="" />
                  <span>{p.name}</span>
                  <Tag label={p.label} />
                </button>
              ))}
              {people.length === 0 ? <span className="cn-dim">Không có người thật nào đang ngồi — gõ id bên dưới.</span> : null}
            </div>
            <div className="cn-pick-row">
              <input className="input" inputMode="numeric" placeholder="hoặc id người chơi (cả bot)" value={player} onChange={(e) => setPlayer(e.target.value.replace(/\D/g, ''))} aria-label="Id người chơi" />
              <input className="input" placeholder="Ghi chú (không bắt buộc)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} aria-label="Ghi chú" />
            </div>
            <button
              type="button"
              className={`cn-go ${KINDS[kind].cls}`}
              disabled={busy || player === ''}
              onClick={() =>
                void run(api.setChanOrder(Number(player), kind, note.trim() === '' ? null : note.trim()), `Đã đặt ${KINDS[kind].name} — áp lúc lật cái ván kế tiếp của người này.`)
              }
            >
              <span>
                Đặt {KINDS[kind].name}
                {chosen ? ` cho ${chosen.name}` : player ? ` cho #${player}` : ''}
              </span>
            </button>
          </div>
          <h3 className="cn-h3">Lệnh đang chờ · {pending.length}</h3>
          <ul className="cn-orders">
            {pending.map((o) => (
              <li key={o.id} className={`cn-order ${KINDS[o.kind]?.cls ?? ''} pending`}>
                <span className="cn-order-stripes" aria-hidden="true" />
                <img src={avatarOf(o.playerId)} alt="" />
                <div>
                  <b>
                    {KINDS[o.kind]?.name} · {o.name}
                  </b>
                  <span className="cn-dim">
                    #{o.id} · {o.createdBy} · {timeText(o.createdAt)}
                    {o.note ? ` · ${o.note}` : ''}
                  </span>
                </div>
                <button type="button" className="btn sm" disabled={busy} onClick={() => void run(api.cancelChanOrder(o.id), 'Đã huỷ lệnh.')}>
                  Huỷ
                </button>
              </li>
            ))}
            {pending.length === 0 ? <li className="cn-dim">Không có lệnh nào đang chờ.</li> : null}
          </ul>
        </section>

        <section className="cn-card reveal d2">
          <Title kicker="Lúc lật cái, ở mọi bàn">Bias theo nhãn · bot</Title>
          {settings ? (
            <>
              <div className="cn-bias">
                <div className="cn-bias-top">
                  <span>Phần trăm ván được bias</span>
                  <b>{settings.biasPercent}%</b>
                </div>
                <input
                  type="range"
                  min={0}
                  max={100}
                  value={settings.biasPercent}
                  className="cn-range"
                  style={vars({ '--v': `${settings.biasPercent}%` })}
                  onChange={(e) => setSettings({ ...settings, biasPercent: Number(e.target.value) })}
                  aria-label="Phần trăm ván được bias"
                />
                <p className="cn-hint">Ở số ván này, bài mạnh nhất (nhiều cặp nhất) về hạng cao nhất, chọn trong 64 cách chia. 0 % = tắt.</p>
              </div>
              <div className="cn-ranks">
                {(
                  [
                    ['rankTest', 'TEST', 'test'],
                    ['rankBot', 'BOT', 'bot'],
                    ['rankVip', 'VIP', 'vip'],
                    ['rankOther', 'Còn lại', 'user'],
                  ] as const
                ).map(([key, name, cls]) => (
                  <div key={key} className="cn-rank">
                    <span className={`cn-tag ${cls}`}>{name}</span>
                    <div className="cn-seg" role="radiogroup" aria-label={`Hạng ${name}`}>
                      {[0, 1, 2, 3, 4].map((r) => (
                        <button key={r} type="button" role="radio" aria-checked={settings[key] === r} className={settings[key] === r ? 'on' : undefined} onClick={() => setSettings({ ...settings, [key]: r })}>
                          {r}
                        </button>
                      ))}
                    </div>
                  </div>
                ))}
              </div>
              <label className="cn-switch">
                <input type="checkbox" checked={settings.bots} onChange={(e) => setSettings({ ...settings, bots: e.target.checked })} />
                <span aria-hidden="true" />
                <span>
                  <b>Bot ngồi cùng người</b>
                  <small>Người ngồi một mình ở bàn công khai ~4 giây thì một bot vào chơi. Tắt: bot không vào mới, bot ở bàn chờ rời bàn.</small>
                </span>
              </label>
              <div className="cn-actions">
                <button type="button" className="btn primary" disabled={busy} onClick={() => void run(api.setChanSettings(settings), 'Đã lưu.')}>
                  Lưu
                </button>
                {board?.settings ? (
                  <span className="cn-dim">
                    Lần đổi cuối: {board.settings.updatedBy} · {timeText(board.settings.updatedAt)}
                  </span>
                ) : null}
              </div>
            </>
          ) : (
            <div className="cn-skeleton" aria-label="Đang tải" />
          )}
        </section>
      </div>

      <section className="cn-card reveal d3">
        <Title kicker={day ? `Từ 00:00 · ${new Date(day.since).toLocaleDateString('vi-VN')}` : 'Từ 00:00'}>Hôm nay</Title>
        {day ? (
          <>
            <div className="cn-day-kpis">
              <div className="gold">
                <span>Phế nhà cái</span>
                <b>
                  <Money value={day.money.rake} />
                </b>
              </div>
              <div>
                <span>Người thật</span>
                <b>
                  <Net value={day.money.peopleNet} tween />
                </b>
                <small>{day.money.people} người</small>
              </div>
              <div>
                <span>Bot</span>
                <b>
                  <Net value={day.money.botsNet} tween />
                </b>
                <small>{day.money.bots} bot</small>
              </div>
              <div>
                <span>Tiền giữ qua ký quỹ</span>
                <b>
                  <Money value={day.money.held} />
                </b>
              </div>
              <div>
                <span>Bàn đã chơi</span>
                <b>
                  <Money value={day.totals.tables} />
                </b>
              </div>
              <div>
                <span>Ván bị chỉnh</span>
                <b>
                  <Money value={day.totals.steered} />
                </b>
              </div>
            </div>
            <div className="cn-day-grid">
              <div>
                <h3 className="cn-h3">Phế nhà cái và người thật · cộng dồn qua từng ván</h3>
                <DayCurve rounds={day.rounds} />
              </div>
              <div>
                <h3 className="cn-h3">Kết cục các ván</h3>
                <Outcomes totals={day.totals} />
                <h3 className="cn-h3">Cước đã xướng</h3>
                <PatternBars patterns={day.patterns} wins={day.totals.wins} />
              </div>
            </div>
            <h3 className="cn-h3">Người chơi hôm nay</h3>
            <PlayersToday players={day.players} />
          </>
        ) : (
          <div className="cn-skeleton" aria-label="Đang tải" />
        )}
      </section>

      <section className="cn-card reveal d3">
        <Title
          kicker={`${history.length} ván gần nhất · bấm một ván để xem và phát lại`}
          aside={
            <div className="cn-filters" role="group" aria-label="Lọc lịch sử">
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
        <div className="cn-history">
          {shownHistory.map((h, i) => {
            const called = calledOf(h.call)
            const won = h.status === 2 && h.winner !== null
            return (
              <button key={h.id} type="button" className={`cn-hcard${won ? ' won' : ''}${h.lever ? ' steered' : ''}`} style={vars({ '--i': Math.min(i, 20) })} onClick={() => setDrawer(h.id)}>
                <span className="cn-hcard-top">
                  <b>#{h.gn}</b>
                  <span className="cn-dim">{timeText(h.endedAt)}</span>
                  <LeverPill lever={h.lever} />
                </span>
                <span className="cn-hcard-result">
                  {won ? (
                    <>
                      <img src={avatarOf(h.playerIds[h.winner!])} alt="" />
                      <span>
                        <span>
                          <b>{h.names[h.winner!]}</b> ù
                        </span>
                        <small>{called.map((p) => PATTERNS[p] ?? p).join(' · ') || 'không xướng'}</small>
                      </span>
                    </>
                  ) : (
                    <span className="cn-hcard-draw">{h.status === 3 ? 'Huỷ, hoàn tiền' : 'Hoà cả làng'}</span>
                  )}
                </span>
                <span className="cn-hcard-seats">
                  {h.names.map((n, p) => (
                    <span key={p} className={(h.kinds?.[p] ?? 1) === 2 ? 'bot' : undefined}>
                      {n} <Net value={h.nets?.[p] ?? 0} />
                    </span>
                  ))}
                </span>
                <span className="cn-hcard-foot">
                  bàn #{h.tableId} · {fmt(h.stake)} · {RULES[h.rule]} · phế {fmt((h.rakes ?? []).reduce((a, b) => a + b, 0))}
                </span>
              </button>
            )
          })}
          {shownHistory.length === 0 ? <p className="cn-empty">Không có ván nào khớp bộ lọc.</p> : null}
        </div>
      </section>

      <section className="cn-card reveal d3">
        <Title kicker={`${done.length} lệnh gần nhất`}>Nhật ký lệnh</Title>
        <ul className="cn-log">
          {done.map((o) => {
            const reached = o.won === null || o.won === undefined ? null : o.kind === 3 ? !o.won : o.won
            return (
              <li key={o.id} className={KINDS[o.kind]?.cls}>
                <img src={avatarOf(o.playerId)} alt="" />
                <div>
                  <b>
                    {KINDS[o.kind]?.name} · {o.name}
                  </b>{' '}
                  {o.status === 3 ? (
                    <span className="cn-state cancelled">Huỷ</span>
                  ) : reached === null ? (
                    <span className="cn-state wait">{o.roundStatus === 3 ? 'Ván huỷ' : 'Đang chơi'}</span>
                  ) : (
                    <span className={`cn-state ${reached ? 'ok' : 'fail'}`}>{reached ? 'Đạt' : 'Không đạt'}</span>
                  )}
                  <div className="cn-dim">
                    #{o.id} · {o.createdBy} · {timeText(o.appliedAt ?? o.createdAt)}
                    {o.roundId ? (
                      <>
                        {' '}
                        ·{' '}
                        <button type="button" className="cn-link" onClick={() => setDrawer(o.roundId!)}>
                          ván #{o.gn ?? o.roundId}
                        </button>
                      </>
                    ) : null}
                    {o.reason ? ` · ${o.reason}` : ''}
                    {o.note ? ` · ${o.note}` : ''}
                  </div>
                </div>
              </li>
            )
          })}
          {done.length === 0 ? <li className="cn-dim">Chưa có lệnh nào.</li> : null}
        </ul>
      </section>

      {drawer !== null ? <RoundDrawer id={drawer} onClose={() => setDrawer(null)} onExpired={onExpired} /> : null}

      <div className="cn-toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={`cn-toast ${t.kind}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
