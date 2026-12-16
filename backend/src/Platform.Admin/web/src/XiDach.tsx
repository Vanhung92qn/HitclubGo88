import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent, ReactNode } from 'react'
import * as api from './api'
import type { XiDachBet, XiDachHand, XiDachPerson, XiDachRound, XiDachTableRow } from './api'
import './xihoanggia.css'

// Xì Hoàng Gia (gid 422), the admin page's version 2 (docs/THIET-KE-XI-HOANG-GIA.md §18.7), in Sun Rồng's version 2 style: the tables as the
// game's lobby shows them; the chosen table on the client's own felt — the dealer's tray, the seats round the curve, the game's card faces and
// its result badges — moving with the round (cards dealt and drawn fly in, the hand to play glows, the dealer's badge and the results pop);
// the set result (the dealer's hand at the end of its turn and its pair, for the table's next deal with a main stake); the four gates' real
// money and what each paid; who bets and what each won; the business day; the history with a drawer; the set results' log. The auto-lose % is
// set on the auto-lose page alone (the owner, 2026-11-08). The pictures are the client's (public/xidach/SOURCES.md).
const ART = '/xidach/'
// As the other boards: the host allows 60 requests a minute from an address; the board every 2 s, the day every 15 s and on a new result.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
const TICK_MS = 250
// The betting's last seconds, told apart on the stage.
const CLOSING_MS = 5000

const SUITS = ['♥', '♦', '♣', '♠']
const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
// A solo table's hands (Games.XiDach.HandKey: 0 Giữa · 1 Trái · 2 Phải).
const HANDS = ['Giữa', 'Trái', 'Phải']
// The four gates (Games.XiDach.BetGate) and what each pays (Games.XiDach.Paytable).
const GATES: ReadonlyArray<{ code: number; name: string; rate: string; art: string | null }> = [
  { code: 1, name: 'Tụ chính', rate: '1 ăn 1 · Xì Bàng, Ngũ Linh 1 ăn 2', art: null },
  { code: 2, name: 'Cái Đôi', rate: '2 lá đầu nhà cái cùng hạng · 1 ăn 15', art: 'caidoi.png' },
  { code: 3, name: 'Con Đôi', rate: '2 lá đầu của tụ cùng hạng · 1 ăn 15', art: 'condoi.png' },
  { code: 4, name: 'Đánh biên', rate: '2 lá đầu tụ người khác cùng hạng · 1 ăn 15', art: null },
]
// A hand's result (Games.XiDach.HandResult).
const RESULTS: Record<number, { name: string; cls: string }> = {
  2: { name: 'Thắng x2', cls: 'win2' },
  1: { name: 'Thắng', cls: 'win' },
  0: { name: 'Hoà', cls: 'tie' },
  [-1]: { name: 'Thua', cls: 'lose' },
  [-2]: { name: 'Thua x2', cls: 'lose2' },
}
// The client's result badges, by the label the rules give a hand (XiDachResultAdmin).
const BADGES: Record<string, string> = { 'Xì Bàng': 'xibang.png', 'Xì Dách': 'xidach.png', 'Ngũ Linh': 'ngulinh.png', Quắc: 'quac.png' }
// What a set result may name (Games.XiDach.DealerTarget): kind is Games.XiDach.HandKind. A Xì Bàng is always a pair, a Xì Dách never one.
type Target = { kind: number; points: number | null; name: string; art: string | null; pair?: boolean; hint: string }
const TARGETS: ReadonlyArray<Target> = [
  { kind: 5, points: null, name: 'Xì Bàng', art: 'xibang.png', pair: true, hint: 'Hai lá A: thắng mọi tụ, ăn x2 (Xì Bàng của người chơi thì hoà).' },
  { kind: 4, points: null, name: 'Xì Dách', art: 'xidach.png', pair: false, hint: 'A + một lá 10/J/Q/K: thắng mọi tụ trừ Xì Bàng; Xì Dách thì hoà.' },
  { kind: 3, points: null, name: 'Ngũ Linh', art: 'ngulinh.png', hint: '5 lá không quá 21: thắng x2, trừ tụ Ngũ Linh nhỏ điểm hơn.' },
  { kind: 1, points: null, name: 'Quắc', art: 'quac.png', hint: 'Nhà cái quá 21: thua mọi tụ còn lại chưa quắc.' },
  ...[15, 16, 17, 18, 19, 20, 21].map((points) => ({
    kind: 0,
    points,
    name: `${points} điểm`,
    art: null,
    hint: points <= 16 ? 'Chỉ đạt khi mọi tụ còn mở có từ 3 lá (còn tụ 2 lá thì nhà cái ≤ 16 phải rút tiếp).' : `Nhà cái dừng ở ${points} điểm.`,
  })),
]
// The day's dealer outcomes (XiDachResultAdmin.Outcomes), in its order.
const OUTCOMES: ReadonlyArray<{ key: string; name: string; art: string | null }> = [
  { key: 'xibang', name: 'Xì Bàng', art: 'xibang.png' },
  { key: 'xidach', name: 'Xì Dách', art: 'xidach.png' },
  { key: 'ngulinh', name: 'Ngũ Linh', art: 'ngulinh.png' },
  { key: 'quac', name: 'Quắc', art: 'quac.png' },
  ...['15', '16', '17', '18', '19', '20', '21'].map((key) => ({ key, name: `${key} điểm`, art: null })),
  { key: 'non', name: 'Non', art: null },
]
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
// Where the seats sit on the felt, in % of it: a public table's five round the curve, a solo table's three hands (Trái · Giữa · Phải).
const PUBLIC_SEATS: ReadonlyArray<[number, number]> = [
  [11, 42],
  [27, 70],
  [50, 80],
  [73, 70],
  [89, 42],
]
const SOLO_SEATS: Record<number, [number, number]> = { 1: [22, 66], 0: [50, 78], 2: [78, 66] }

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
function timeText(at: string | null | undefined): string {
  return at ? new Date(at).toLocaleTimeString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour12: false }) : '—'
}
function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v))
}
function ms(at: string | null | undefined): number | null {
  return at ? Date.parse(at) : null
}
function cardName(index: number): string {
  return `${RANKS[index % 13]}${SUITS[Math.floor(index / 13)]}`
}
// The avatar the game shows a player with: avatar_NN, NN = |id mod 20| + 1 (Platform.GameHost Avatars.UrlFor).
function avatarOf(playerId: number): string {
  return `${ART}avatars/avatar_${String((Math.abs(playerId) % 20) + 1).padStart(2, '0')}.webp`
}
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
function targetOf(kind: number, points: number | null): Target | undefined {
  return TARGETS.find((t) => t.kind === kind && t.points === points)
}
function targetName(kind: number, points: number | null, pair: boolean): string {
  const name = targetOf(kind, points)?.name ?? `kết cục ${kind}`
  return kind === 5 || kind === 4 ? name : `${name} · ${pair ? 'Cái Đôi' : 'không đôi'}`
}
type Named = { kind: number; stake: number; id: number; owner?: { username: string } | null }
function tableName(table: Named | undefined, id: number): string {
  if (!table) return `Bàn #${id}`
  return table.kind === 2 ? `Bàn riêng · ${table.owner?.username ?? '—'}` : `Bàn ${compact(table.stake)} · #${table.id}`
}
// A round's house net: what the gates took less what they paid, once every gate's result is known; null before.
function houseOf(round: XiDachRound | null | undefined): number | null {
  const gates = round?.gates ?? []
  if (gates.length === 0 || gates.some((g) => g.returned === null)) return null
  return gates.reduce((s, g) => s + g.stake + (g.extra ?? 0) - (g.returned ?? 0), 0)
}
// A hand is done once it stood, was checked, busted, holds five cards or is a natural.
function handDone(h: XiDachHand): boolean {
  return h.stood || h.dealerCount !== null || (h.total ?? 0) > 21 || h.cards.length >= 5 || h.label === 'Xì Bàng' || h.label === 'Xì Dách'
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
function useTween(value: number, duration = 700): number {
  const reduced = useReducedMotion()
  const [shown, setShown] = useState(value)
  const shownRef = useRef(value)
  useEffect(() => {
    const from = shownRef.current
    if (reduced || duration <= 0 || from === value) {
      shownRef.current = value
      setShown(value)
      return
    }
    const start = performance.now()
    let frame = 0
    const step = (t: number): void => {
      const p = Math.min(1, (t - start) / duration)
      const v = from + (value - from) * (1 - Math.pow(1 - p, 3))
      shownRef.current = v
      setShown(v)
      if (p < 1) frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [value, duration, reduced])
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

function Money({ value }: { value: number }): ReactNode {
  return <>{fmt(useTween(value))}</>
}

function Net({ value, tween }: { value: number; tween?: boolean }): ReactNode {
  const shown = useTween(value, tween ? 700 : 0)
  return <span className={`xh-net ${netClass(value)}`}>{signed(shown)}</span>
}

function Tag({ label, guest }: { label?: number; guest?: boolean }): ReactNode {
  if (guest) return <span className="xh-tag guest">KHÁCH ẢO</span>
  const l = LABELS[label ?? 1] ?? { name: String(label), cls: '' }
  return <span className={`xh-tag ${l.cls}`}>{l.name}</span>
}

function Who({ id, name, username, label, guest }: { id: number; name: string; username?: string | null; label?: number; guest?: boolean }): ReactNode {
  return (
    <div className="xh-who">
      <img className="xh-ava" src={avatarOf(id)} alt="" />
      <div className="xh-who-text">
        <div className="xh-who-name">
          <span>{name}</span>
          <Tag label={label} guest={guest} />
        </div>
        <div className="xh-who-id">{guest ? 'không ví · không tiền' : (username ?? `#${id}`)}</div>
      </div>
    </div>
  )
}

function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="xh-ptitle">
      <div>
        {kicker ? <span className="xh-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="xh-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

// A card from the game's own faces (public/xidach/cards.webp, 13 × 5 cells; 52 is the back). `peek`: a card the players have not seen yet.
function Card({ index, size, delay, peek }: { index: number | null; size?: 'sm' | 'md' | 'lg'; delay?: number; peek?: boolean }): ReactNode {
  const face = index ?? 52
  return (
    <span
      className={`xh-pc ${size ?? 'md'}${peek ? ' peek' : ''}${index === null ? ' down' : ''}`}
      style={vars({ '--col': face % 13, '--row': Math.floor(face / 13), '--d': `${delay ?? 0}ms` })}
      role="img"
      aria-label={index === null ? 'Lá úp' : cardName(index)}
      title={index === null ? 'Lá úp' : `${cardName(index)}${peek ? ' — người chơi chưa thấy' : ''}`}
    >
      <i className="xh-pc-face" />
      <i className="xh-pc-back" />
    </span>
  )
}

function Cards({ cards, size, peekFrom }: { cards: readonly number[] | null | undefined; size?: 'sm' | 'md' | 'lg'; peekFrom?: number }): ReactNode {
  if (!cards || cards.length === 0) return <span className="xh-dim">—</span>
  return (
    <span className={`xh-pcs ${size ?? 'md'}`}>
      {cards.map((c, i) => (
        <Card key={`${i}-${c}`} index={c} size={size} delay={i * 90} peek={peekFrom !== undefined && i >= peekFrom} />
      ))}
    </span>
  )
}

// What the rules call a hand: the client's badge for a natural or a bust, its count in the client's score frame otherwise.
function HandBadge({ label, total, small }: { label?: string; total?: number; small?: boolean }): ReactNode {
  if (!label) return null
  const art = BADGES[label]
  if (art) return <img className={`xh-badge-art${small ? ' sm' : ''}`} src={`${ART}${art}`} alt={label} title={label} />
  const non = label.startsWith('Non')
  return (
    <span className={`xh-score${small ? ' sm' : ''}${non ? ' non' : ''}`} title={label}>
      {non ? <small>Non</small> : null}
      <b>{total ?? label}</b>
    </span>
  )
}

function ResultChip({ result, faint }: { result: number | undefined; faint?: boolean }): ReactNode {
  if (result === undefined) return null
  const r = RESULTS[result]
  if (!r) return null
  return (
    <span className={`xh-res ${r.cls}${faint ? ' faint' : ''}`} title={faint ? 'Đã định, chờ nhà cái xét' : r.name}>
      {result === 2 ? <img src={`${ART}x2.png`} alt="" /> : result === -2 ? <img src={`${ART}minus_x2.png`} alt="" /> : null}
      {r.name}
    </span>
  )
}

function LeverTag({ lever }: { lever: 'set' | 'auto' | null | undefined }): ReactNode {
  if (lever === 'set') return <span className="xh-lever set">CHỈNH CẦU</span>
  if (lever === 'auto') return <span className="xh-lever auto">AUTO THUA</span>
  return null
}

function TargetArt({ kind, points, small }: { kind: number; points: number | null; small?: boolean }): ReactNode {
  const art = targetOf(kind, points)?.art
  if (art) return <img className={`xh-badge-art${small ? ' sm' : ''}`} src={`${ART}${art}`} alt="" />
  return (
    <span className={`xh-score${small ? ' sm' : ''}`}>
      <b>{points ?? '?'}</b>
    </span>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The round's phases, from its times and the database's clock
// ---------------------------------------------------------------------------------------------------------------------------------

type Phase = { key: string; name: string; from: number | null; until: number | null }

function phaseOf(round: XiDachRound | null, now: number): Phase {
  if (!round) return { key: 'idle', name: 'Chưa có ván', from: null, until: null }
  switch (round.status) {
    case 1: {
      const betting = Date.parse(round.bettingAt)
      const closes = Date.parse(round.closesAt)
      if (now < betting) return { key: 'start', name: 'Ván mới', from: Date.parse(round.opensAt), until: betting }
      return { key: closes - now <= CLOSING_MS ? 'closing' : 'betting', name: 'Đang nhận cược', from: betting, until: closes }
    }
    case 2: {
      const draw = ms(round.drawAt)
      if (draw !== null && now < draw) return { key: 'deal', name: 'Đang chia bài', from: ms(round.dealtAt) ?? Date.parse(round.closesAt), until: draw }
      if (round.solo) {
        const hand = round.turnHand
        return { key: 'turn', name: hand === null ? 'Người chơi rút bài' : `Lượt tụ ${HANDS[hand] ?? hand}`, from: draw, until: ms(round.turnEndsAt) ?? ms(round.hostAt) }
      }
      const auto = ms(round.autoDrawAt)
      if (auto !== null && now >= auto) return { key: 'auto', name: 'Chống non', from: auto, until: ms(round.hostAt) }
      return { key: 'draw', name: 'Người chơi rút bài', from: draw, until: ms(round.hostAt) }
    }
    case 3: {
      const result = ms(round.resultAt)
      if (result !== null && now < result) return { key: 'dealer', name: 'Nhà cái rút · xét bài', from: ms(round.hostAt), until: result }
      return { key: 'result', name: 'Kết quả', from: result, until: ms(round.endsAt) }
    }
    case 4:
      return { key: 'settled', name: 'Đã trả thưởng', from: null, until: null }
    case 5:
      return { key: 'empty', name: 'Không ai cược', from: null, until: null }
    default:
      return { key: 'void', name: 'Huỷ · hoàn cược', from: null, until: null }
  }
}

// The round's steps as the client plays them, each with how far along it is.
function stepsOf(round: XiDachRound | null, now: number): Array<{ name: string; fill: number; on: boolean }> {
  if (!round) return []
  const span = (from: number | null, until: number | null): number =>
    from === null || until === null ? 0 : now >= until ? 1 : now <= from ? 0 : (now - from) / Math.max(1, until - from)
  const done = round.status >= 4
  const steps: Array<[string, number | null, number | null]> = [
    ['Cược', Date.parse(round.bettingAt), Date.parse(round.closesAt)],
    ['Chia bài', Date.parse(round.closesAt), ms(round.drawAt)],
    [round.solo ? 'Lượt từng tụ' : 'Rút bài', ms(round.drawAt), ms(round.hostAt)],
    ['Nhà cái', ms(round.hostAt), ms(round.resultAt)],
    ['Kết quả', ms(round.resultAt), ms(round.endsAt)],
  ]
  return steps.map(([name, from, until]) => {
    const fill = done ? 1 : span(from, until)
    return { name, fill, on: !done && from !== null && now >= from && (until === null || now < until) }
  })
}

function phaseFraction(phase: Phase, now: number): number {
  return phase.until !== null && phase.from !== null ? clamp((phase.until - now) / Math.max(1, phase.until - phase.from), 0, 1) : 0
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The lobby: every table, as the game's own lobby lists them
// ---------------------------------------------------------------------------------------------------------------------------------

function TableTile({ table, now, chosen, onPick }: { table: XiDachTableRow; now: number; chosen: boolean; onPick: () => void }): ReactNode {
  const round = table.round
  const phase = phaseOf(round, now)
  const left = phase.until === null ? null : Math.max(0, phase.until - now)
  const money = (round?.positions ?? []).reduce((s, p) => s + p.stake, 0)
  const seats = table.kind === 2 ? 3 : table.capacity
  const people = table.kind === 2 ? 3 : Math.min(table.capacity, table.seated)
  const taken = table.kind === 2 ? 3 : Math.min(table.capacity, table.seated + table.guests)
  return (
    <button type="button" className={`xh-tile${chosen ? ' on' : ''}${table.pending ? ' pending' : ''}${money > 0 ? ' money' : ''}`} onClick={onPick} aria-pressed={chosen}>
      <span className="xh-tile-head">
        <span className={`xh-tile-kind k${table.kind}`}>{table.kind === 2 ? 'Bàn riêng' : 'Bàn chung'}</span>
        {table.alwaysOn ? <span className="xh-tile-flag">luôn chạy</span> : null}
        {table.pending ? (
          <span className="xh-tile-flag gold" title="Có lệnh chỉnh cầu đang chờ">
            lệnh chờ
          </span>
        ) : null}
      </span>
      <span className="xh-tile-main">
        <span className={`xh-ring ${phase.key}`} style={vars({ '--f': phaseFraction(phase, now) })} aria-hidden="true">
          <svg viewBox="0 0 36 36">
            <circle className="track" cx="18" cy="18" r="15.5" />
            <circle className="left" cx="18" cy="18" r="15.5" pathLength={1} />
          </svg>
          <b>{left === null ? '·' : Math.ceil(left / 1000)}</b>
        </span>
        <span className="xh-tile-text">
          <b>{table.kind === 2 ? (table.owner?.username ?? '—') : `Cược ${compact(table.stake)}`}</b>
          <small>
            {table.kind === 2 ? `Cược ${compact(table.stake)}` : `Vào bàn ${compact(table.entry)}`} · #{table.id}
            {round ? ` · ván #${round.gn}` : ''}
          </small>
          <span className={`xh-tile-phase ${phase.key}`}>{phase.name}</span>
        </span>
      </span>
      <span className="xh-tile-foot">
        <span className="xh-tile-seats" aria-label={table.kind === 2 ? 'Ba tụ' : `${table.seated} người, ${table.guests} khách / ${seats} ghế`}>
          {Array.from({ length: seats }, (_, i) => (
            <i key={i} className={i < people ? 'person' : i < taken ? 'guest' : ''} />
          ))}
        </span>
        <span className="xh-tile-money">{money > 0 ? compact(money) : <span className="xh-dim">không tiền thật</span>}</span>
      </span>
    </button>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage: the chosen table on the client's felt
// ---------------------------------------------------------------------------------------------------------------------------------

type Seat = {
  key: string
  playerId: number
  name: string
  label?: number
  guest: boolean
  hand: XiDachHand | null
  handNo: number
  main: number
  sides: Array<{ gate: number; total: number; returned?: number }>
}

// Who sits where: a solo table's three hands; a public table's people and guests in the order they came, then whoever holds a hand
// without a seat any more (left in the round).
function seatsOf(table: XiDachTableRow, round: XiDachRound | null, labels: Map<number, number>): Seat[] {
  const hands = round?.hands ?? []
  const bets = round?.bets ?? []
  const mainOf = (playerId: number, handNo: number): number =>
    bets.filter((b) => b.playerId === playerId && b.handNo === handNo && b.gate === 1).reduce((s, b) => s + b.total, 0)
  const sidesOf = (playerId: number, handNo: number): Seat['sides'] =>
    bets
      .filter((b) => b.playerId === playerId && b.gate !== 1 && (b.gate === 3 ? b.handNo === handNo : handNo === 0))
      .map((b) => ({ gate: b.gate, total: b.total, returned: b.returned }))
  if (table.kind === 2) {
    const owner = table.owner
    if (!owner) return []
    return [1, 0, 2].map((handNo) => ({
      key: `h${handNo}`,
      playerId: owner.id,
      name: HANDS[handNo],
      label: owner.effLabel,
      guest: false,
      hand: hands.find((h) => h.handNo === handNo) ?? null,
      handNo,
      main: mainOf(owner.id, handNo),
      sides: sidesOf(owner.id, handNo),
    }))
  }
  const order = [
    ...table.seats.map((s) => ({ id: s.playerId, name: s.name, at: s.joinedAt, guest: false })),
    ...table.guestSeats.map((g) => ({ id: g.playerId, name: g.name, at: g.joinedAt, guest: true })),
  ].sort((a, b) => a.at.localeCompare(b.at) || a.id - b.id)
  for (const h of hands) {
    if (!order.some((o) => o.id === h.playerId)) order.push({ id: h.playerId, name: h.name, at: '', guest: h.guestBet != null })
  }
  return order.slice(0, PUBLIC_SEATS.length).map((o) => {
    const hand = hands.find((h) => h.playerId === o.id && h.handNo === 0) ?? null
    return {
      key: `p${o.id}`,
      playerId: o.id,
      name: o.name,
      label: labels.get(o.id),
      guest: o.guest || hand?.guestBet != null,
      hand,
      handNo: 0,
      main: hand?.guestBet ?? mainOf(o.id, 0),
      sides: sidesOf(o.id, 0),
    }
  })
}

function SeatView({ seat, round, phase, at, solo, reduced }: { seat: Seat; round: XiDachRound | null; phase: Phase; at: [number, number]; solo: boolean; reduced: boolean }): ReactNode {
  const hand = seat.hand
  const live = round?.status === 2
  const shown = phase.key === 'result' || phase.key === 'settled'
  const turn = live && hand !== null && !handDone(hand) && (solo ? round?.turnHand === seat.handNo : phase.key === 'draw' || phase.key === 'auto')
  const won = shown && (hand?.result ?? 0) > 0
  const lost = shown && (hand?.result ?? 0) < 0
  const idle = seat.main === 0 && !hand
  return (
    <div className={`xh-seat${turn ? ' turn' : ''}${won ? ' won' : ''}${lost ? ' lost' : ''}${seat.guest ? ' guest' : ''}${idle ? ' idle' : ''}`} style={vars({ '--x': at[0], '--y': at[1] })}>
      <div className="xh-seat-cards">
        {won && !reduced ? <img className="xh-seat-light" src={`${ART}win_light.png`} alt="" /> : null}
        {hand ? <Cards cards={hand.cards} size="md" /> : null}
        {hand?.label && (round?.status ?? 0) >= 2 ? (
          <span key={hand.label} className="xh-seat-badge">
            <HandBadge label={hand.label} total={hand.total} small />
          </span>
        ) : null}
      </div>
      <div className="xh-seat-ava">
        {turn ? <img className="xh-seat-ring turn" src={`${ART}ring_turn.png`} alt="" /> : null}
        {won ? <img className="xh-seat-ring win" src={`${ART}ring_win.png`} alt="" /> : null}
        <img className="xh-seat-photo" src={avatarOf(seat.playerId)} alt="" />
        <span className="xh-seat-name" title={seat.name}>
          {seat.name}
        </span>
      </div>
      <div className="xh-seat-meta">
        {seat.guest ? <Tag guest /> : solo ? <span className="xh-tag hand">TỤ {seat.name.toUpperCase()}</span> : <Tag label={seat.label} />}
        {seat.main > 0 ? (
          <span className={`xh-seat-bet${seat.guest ? ' shown' : ''}`} title={seat.guest ? 'Cược hiển thị của khách ảo — không có tiền' : 'Tụ chính'}>
            {compact(seat.main)}
          </span>
        ) : null}
        {seat.sides.map((s, i) => (
          <span
            key={i}
            className={`xh-seat-side g${s.gate}${s.returned !== undefined ? (s.returned > 0 ? ' paid' : ' lost') : ''}`}
            title={GATES.find((g) => g.code === s.gate)?.name}
          >
            {s.gate === 2 ? 'CĐ' : s.gate === 3 ? 'ĐÔI' : 'BIÊN'} {compact(s.total)}
          </span>
        ))}
        {hand?.autoDrawn ? <span className="xh-chip warn">chống non</span> : null}
        {hand?.stood && live ? <span className="xh-chip">dằn</span> : null}
        {turn ? <span className="xh-chip hot">đang rút</span> : null}
      </div>
      {hand?.result !== undefined && (round?.status ?? 0) >= 2 ? (
        <div key={`${shown}`} className={`xh-seat-res${shown ? ' in' : ''}`}>
          <ResultChip result={hand.result} faint={!shown} />
        </div>
      ) : null}
    </div>
  )
}

function Stage({
  table,
  round,
  last,
  now,
  labels,
  reduced,
  onOpen,
}: {
  table: XiDachTableRow
  round: XiDachRound | null
  last: XiDachTableRow['last']
  now: number
  labels: Map<number, number>
  reduced: boolean
  onOpen: (gn: number) => void
}): ReactNode {
  const solo = table.kind === 2
  const phase = phaseOf(round, now)
  const left = phase.until === null ? null : Math.max(0, phase.until - now)
  const seats = seatsOf(table, round, labels)
  const dealer = round && round.status >= 2 && round.status <= 4 ? round.dealer : null
  // While the players draw, the dealer's second card lies face down on the client; the admin sees it, marked.
  const peekFrom = round?.status === 2 ? 1 : undefined
  const steps = stepsOf(round, now)
  const house = houseOf(round)
  const money = (round?.positions ?? []).reduce((s, p) => s + p.stake, 0)
  const guestHands = (round?.hands ?? []).filter((h) => h.guestBet != null).length
  const shown = phase.key === 'result' || phase.key === 'settled'
  const lastHouse = houseOf(last)

  return (
    <section className={`xh-stage ${phase.key}${solo ? ' solo' : ''}`}>
      <div className="xh-stage-top">
        <div className="xh-stage-id">
          <span className="xh-kicker">{tableName(table, table.id)}</span>
          <b className="xh-gn">#{round?.gn ?? '—'}</b>
          <LeverTag lever={round?.lever} />
        </div>
        <div className="xh-stage-phase">
          <span className={`xh-phase ${phase.key}`}>{phase.name}</span>
          <small>
            Cược {compact(table.stake)}–{compact(round?.mainMost ?? table.mainMost)} · cửa phụ {compact(table.sideLeast)}–{compact(table.sideMost)}
          </small>
        </div>
        <span className={`xh-ring big ${phase.key}`} style={vars({ '--f': phaseFraction(phase, now) })} aria-label={left === null ? phase.name : `${Math.ceil(left / 1000)} giây`}>
          <svg viewBox="0 0 36 36" aria-hidden="true">
            <circle className="track" cx="18" cy="18" r="15.5" />
            <circle className="left" cx="18" cy="18" r="15.5" pathLength={1} />
          </svg>
          <b>{left === null ? '—' : Math.ceil(left / 1000)}</b>
        </span>
      </div>

      <div className="xh-felt">
        <img className="xh-felt-bg" src={`${ART}${solo ? 'table_solo.webp' : 'table.webp'}`} alt="" />
        <img className="xh-felt-rules" src={`${ART}rules_line.png`} alt="" />
        <div className="xh-dealer">
          <img className="xh-dealer-tray" src={`${ART}tray.png`} alt="" />
          <div className="xh-dealer-cards">
            {dealer ? <Cards cards={dealer} size="lg" peekFrom={peekFrom} /> : <span className="xh-dealer-wait">{round?.status === 1 ? 'Chờ chia bài' : 'Nhà cái'}</span>}
          </div>
          {dealer && round?.dealerLabel ? (
            <div key={`${round.gn}-${round.dealerLabel}`} className={`xh-dealer-badge${round.status >= 3 ? ' in' : ''}`}>
              <HandBadge label={round.dealerLabel} total={round.dealerTotal} />
              {round.status === 2 ? <small>2 lá đầu</small> : null}
              {round.dealerPair ? <img className="xh-dealer-pair" src={`${ART}caidoi.png`} alt="Cái Đôi" /> : null}
            </div>
          ) : null}
        </div>
        {seats.map((seat, i) => (
          <SeatView
            key={seat.key}
            seat={seat}
            round={round}
            phase={phase}
            at={solo ? (SOLO_SEATS[seat.handNo] ?? [50, 78]) : (PUBLIC_SEATS[i] ?? [50, 80])}
            solo={solo}
            reduced={reduced}
          />
        ))}
        {seats.length === 0 ? <div className="xh-felt-empty">Bàn trống</div> : null}
        {shown && house !== null && money > 0 ? (
          <div key={`h-${round?.gn}`} className={`xh-felt-house ${netClass(house)}`}>
            <small>Nhà cái ván này</small>
            <b>{signed(house)}</b>
          </div>
        ) : null}
      </div>

      <div className="xh-steps" aria-label="Các pha của ván">
        {steps.map((s) => (
          <div key={s.name} className={`xh-step${s.on ? ' on' : ''}${s.fill >= 1 ? ' done' : ''}`}>
            <span className="xh-step-bar">
              <i style={vars({ '--f': s.fill })} />
            </span>
            <small>{s.name}</small>
          </div>
        ))}
      </div>

      <div className="xh-stage-kpis">
        <div>
          <span>Tiền thật ván này</span>
          <b>
            <Money value={money} />
          </b>
        </div>
        <div>
          <span>Người thật</span>
          <b>
            <Money value={(round?.positions ?? []).length} />
          </b>
        </div>
        <div>
          <span>Khách ảo có bài</span>
          <b>{guestHands}</b>
        </div>
        <div>
          <span>Nhà cái ván này</span>
          <b>{house !== null && money > 0 ? <Net value={house} tween /> : <span className="xh-dim">{round && round.status >= 2 && money > 0 ? 'chờ xét' : '—'}</span>}</b>
        </div>
      </div>

      {last ? (
        <button type="button" className="xh-lastline" onClick={() => onOpen(last.gn)}>
          <span className="xh-kicker">Ván vừa xong #{last.gn}</span>
          <Cards cards={last.dealer} size="sm" />
          <HandBadge label={last.dealerLabel} total={last.dealerTotal} small />
          <span className="xh-lastline-hands">
            {last.hands.slice(0, 6).map((h) => (
              <span key={`${h.playerId}-${h.handNo}`} className={`xh-mini ${h.result !== undefined ? RESULTS[h.result]?.cls : ''}`} title={`${h.name}: ${h.label ?? ''}`}>
                {last.solo ? HANDS[h.handNo] : h.name}
              </span>
            ))}
          </span>
          {lastHouse !== null && last.positions.length > 0 ? <Net value={lastHouse} /> : <span className="xh-dim">không tiền thật</span>}
          <span className="xh-lastline-go">Chi tiết →</span>
        </button>
      ) : null}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The set result: the dealer's hand at the end of its turn, for the chosen table's next deal with a main stake
// ---------------------------------------------------------------------------------------------------------------------------------

function SetPanel({
  table,
  open,
  autoLose,
  busy,
  onSet,
  onClear,
}: {
  table: XiDachTableRow
  open: boolean
  autoLose: number
  busy: boolean
  onSet: (target: Target, pair: boolean, note: string | null) => Promise<boolean>
  onClear: () => void
}): ReactNode {
  const [pick, setPick] = useState(0)
  const [pair, setPair] = useState(false)
  const [note, setNote] = useState('')
  const target = TARGETS[pick]
  const pairShown = target.pair ?? pair
  const pending = table.pending

  return (
    <section className="xh-card xh-set">
      <Title kicker="Chỉnh cầu" aside={<span className={`xh-switch-pill ${open ? 'on' : 'off'}`}>Game {open ? 'đang mở' : 'đang đóng'}</span>}>
        Đặt kết quả nhà cái
      </Title>
      <p className="xh-hint first">
        Cho <b>{tableName(table, table.id)}</b>, áp ở <b>lần chia kế tiếp có tụ chính</b>: máy chọn 2 lá đầu nhà cái lúc chia và các lá nhà cái rút.
        Lá người chơi không đổi.
      </p>
      <div className="xh-targets" role="radiogroup" aria-label="Kết cục của nhà cái">
        {TARGETS.map((t, i) => (
          <button
            key={t.name}
            type="button"
            role="radio"
            aria-checked={pick === i}
            className={`xh-target${pick === i ? ' on' : ''}${t.art ? ' art' : ' points'}`}
            onClick={() => setPick(i)}
            title={t.hint}
          >
            {t.art ? (
              <img src={`${ART}${t.art}`} alt={t.name} />
            ) : (
              <span className="xh-score">
                <b>{t.points}</b>
              </span>
            )}
            {t.art ? null : <small>điểm</small>}
          </button>
        ))}
      </div>
      <p className="xh-hint">{target.hint}</p>
      <label className={`xh-switch${target.pair !== undefined ? ' fixed' : ''}`}>
        <input type="checkbox" checked={pairShown} disabled={busy || target.pair !== undefined} onChange={(e) => setPair(e.target.checked)} />
        <span aria-hidden="true" />
        <img src={`${ART}caidoi.png`} alt="Cái Đôi" />
        <small>
          {target.pair === true ? 'Xì Bàng luôn là đôi' : target.pair === false ? 'Xì Dách không bao giờ là đôi' : '2 lá đầu nhà cái cùng hạng (cửa Cái Đôi ăn 1 ăn 15)'}
        </small>
      </label>
      <input className="input xh-note" placeholder="Ghi chú (không bắt buộc)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      <button
        type="button"
        className="xh-go"
        disabled={busy}
        onClick={() =>
          void onSet(target, pairShown, note.trim() === '' ? null : note.trim()).then((ok) => {
            if (ok) setNote('')
          })
        }
      >
        <span>Đặt {targetName(target.kind, target.points, pairShown)}</span>
        <small>cho {tableName(table, table.id)}</small>
      </button>
      {pending ? (
        <div className="xh-pending">
          <span className="xh-pending-stripes" aria-hidden="true" />
          <TargetArt kind={pending.kind} points={pending.points} small />
          <div>
            <b>Lệnh chờ: {targetName(pending.kind, pending.points, pending.pair)}</b>
            <span>
              {pending.createdBy} · {timeText(pending.createdAt)} · áp ở lần chia kế tiếp có tụ chính{pending.note ? ` · ${pending.note}` : ''}
            </span>
          </div>
          <button type="button" className="btn sm" disabled={busy} onClick={onClear}>
            Huỷ lệnh
          </button>
        </div>
      ) : (
        <div className="xh-norder">Bàn này chưa có lệnh: lá nhà cái theo RNG mật mã{autoLose > 0 ? ` (auto thua ${autoLose}%)` : ''}.</div>
      )}
      <p className="xh-hint">
        Auto thua của game: <b>{autoLose}%</b>, chỉnh ở mục <b>Auto thua</b>. Lệnh không đạt (vd. 15–16 điểm khi còn tụ 2 lá) ghi lý do ở nhật ký lệnh.
      </p>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The four gates of the round
// ---------------------------------------------------------------------------------------------------------------------------------

function GateCards({ round }: { round: XiDachRound | null }): ReactNode {
  const gates = round?.gates ?? []
  const total = gates.reduce((s, g) => s + g.stake, 0)
  return (
    <div className="xh-gates">
      {GATES.map((g) => {
        const m = gates.find((x) => x.gate === g.code)
        const stake = m?.stake ?? 0
        const known = m !== undefined && m.returned !== null
        const house = known ? stake + (m.extra ?? 0) - (m.returned ?? 0) : null
        const paid = known && (m.returned ?? 0) > 0
        return (
          <div key={g.code} className={`xh-gate g${g.code}${paid ? ' paid' : ''}${stake > 0 ? ' staked' : ''}`}>
            <span className="xh-gate-glow" aria-hidden="true" />
            <div className="xh-gate-name">{g.art ? <img src={`${ART}${g.art}`} alt={g.name} /> : <b>{g.name}</b>}</div>
            <small className="xh-gate-rate">{g.rate}</small>
            <div className="xh-gate-stake">
              <Money value={stake} />
            </div>
            <span className="xh-gate-bar">
              <i style={vars({ '--f': total > 0 ? stake / total : 0 })} />
            </span>
            <small className="xh-gate-meta">{m ? `${m.bettors} người cược` : 'chưa ai cược'}</small>
            <div className="xh-gate-house">
              <small>Nhà cái cửa này</small>
              {house !== null ? <Net value={house} tween /> : <span className="xh-dim">{stake > 0 ? 'chờ kết quả' : '—'}</span>}
            </div>
          </div>
        )
      })}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The people of a round: one row a person, its hands and gates inside
// ---------------------------------------------------------------------------------------------------------------------------------

type PersonRow = {
  id: number
  name: string
  username: string
  effLabel: number
  ip: string | null
  balance: number | null
  pnl: number | null
  stake: number
  net: number | null
  extraShort: number
  tableId: number
}

function GateChips({ bets, round }: { bets: XiDachBet[]; round: XiDachRound }): ReactNode {
  const nameOf = (id: number | null): string =>
    round.hands.find((h) => h.playerId === id)?.name ?? round.positions.find((p) => p.playerId === id)?.name ?? `#${id ?? '—'}`
  return (
    <span className="xh-gchips">
      {bets.map((b, i) => {
        const net = b.returned === undefined ? null : b.returned - (b.extra ?? 0) - b.total
        return (
          <span
            key={i}
            className={`xh-gchip g${b.gate}${net === null ? '' : net > 0 ? ' won' : net < 0 ? ' lost' : ' even'}`}
            title={net === null ? 'chờ kết quả' : `${signed(net)}`}
          >
            <em>
              {GATES.find((g) => g.code === b.gate)?.name}
              {round.solo && (b.gate === 1 || b.gate === 3) ? ` ${HANDS[b.handNo]}` : ''}
              {b.gate === 4 ? ` → ${nameOf(b.targetId)}` : ''}
            </em>
            {fmt(b.total)}
          </span>
        )
      })}
    </span>
  )
}

function PeopleTable({ rows, round, empty, compactView }: { rows: PersonRow[]; round: XiDachRound | null; empty: string; compactView?: boolean }): ReactNode {
  return (
    <div className="xh-tablewrap">
      <table className="xh-table">
        <thead>
          <tr>
            <th>Người chơi</th>
            {compactView ? null : <th>IP</th>}
            {compactView ? null : <th className="num">Số dư</th>}
            <th>Bài</th>
            <th>Cửa đã cược</th>
            <th className="num">Cược</th>
            <th className="num">Kết quả ván</th>
            {compactView ? null : <th className="num">Lãi/lỗ trọn đời</th>}
          </tr>
        </thead>
        <tbody>
          {rows.map((p) => {
            const hands = (round?.hands ?? []).filter((h) => h.playerId === p.id)
            const bets = (round?.bets ?? []).filter((b) => b.playerId === p.id)
            return (
              <tr key={`${p.tableId}-${p.id}`}>
                <td>
                  <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
                </td>
                {compactView ? null : (
                  <td>
                    <span className="xh-mono">{p.ip ?? '—'}</span>
                  </td>
                )}
                {compactView ? null : <td className="num">{p.balance === null ? '—' : fmt(p.balance)}</td>}
                <td>
                  <div className="xh-handcells">
                    {hands.length === 0 ? <span className="xh-dim">chưa chia</span> : null}
                    {hands.map((h) => (
                      <span key={h.handNo} className="xh-handcell">
                        {round?.solo ? <small>{HANDS[h.handNo]}</small> : null}
                        <Cards cards={h.cards} size="sm" />
                        <HandBadge label={h.label} total={h.total} small />
                        <ResultChip result={h.result} />
                      </span>
                    ))}
                  </div>
                </td>
                <td>{round && bets.length > 0 ? <GateChips bets={bets} round={round} /> : <span className="xh-dim">—</span>}</td>
                <td className="num">{fmt(p.stake)}</td>
                <td className="num">
                  {p.net === null ? <span className="xh-dim">chờ</span> : <Net value={p.net} />}
                  {p.extraShort > 0 ? <div className="xh-sub warn">thu thiếu {fmt(p.extraShort)}</div> : null}
                </td>
                {compactView ? null : <td className="num">{p.pnl === null ? '—' : <Net value={p.pnl} />}</td>}
              </tr>
            )
          })}
          {rows.length === 0 ? (
            <tr>
              <td colSpan={compactView ? 5 : 8} className="xh-empty-row">
                {empty}
              </td>
            </tr>
          ) : null}
        </tbody>
      </table>
    </div>
  )
}

function personRows(people: XiDachPerson[], tableId: number): PersonRow[] {
  return people.map((p) => ({
    id: p.id,
    name: p.name,
    username: p.username,
    effLabel: p.effLabel,
    ip: p.ip,
    balance: p.balance,
    pnl: p.pnl,
    stake: p.stake,
    net: p.returned === null ? null : p.returned - (p.extraPaid ?? 0) - p.stake,
    extraShort: (p.extraDue ?? 0) - (p.extraPaid ?? 0),
    tableId,
  }))
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The business day
// ---------------------------------------------------------------------------------------------------------------------------------

type CurvePoint = api.XiDachDay['rounds'][number] & { cum: number }

function HouseCurve({ rounds }: { rounds: api.XiDachDay['rounds'] }): ReactNode {
  const [hover, setHover] = useState<number | null>(null)
  const svg = useRef<SVGSVGElement>(null)
  const [box, width] = useWidth(760)
  const series = useMemo<CurvePoint[]>(() => {
    let cum = 0
    return rounds.map((r) => {
      cum += r.voided ? 0 : r.houseNet
      return { ...r, cum }
    })
  }, [rounds])

  if (series.length < 2) {
    return <p className="xh-empty">Cần ít nhất hai ván có người thật trong ngày để vẽ đường lãi lỗ.</p>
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
    <div ref={box} className="xh-curve">
      <svg
        ref={svg}
        className={`xh-curve-svg ${netClass(last.cum)}`}
        width={W}
        height={H}
        viewBox={`0 0 ${W} ${H}`}
        role="img"
        tabIndex={0}
        aria-label={`Lãi lỗ cộng dồn của nhà cái qua ${series.length} ván có người thật: ${signed(last.cum)}`}
        onPointerMove={pick}
        onPointerLeave={() => setHover(null)}
        onFocus={() => setHover(series.length - 1)}
        onBlur={() => setHover(null)}
        onKeyDown={keys}
      >
        {ticks.map((v) => (
          <g key={v}>
            <line className={v === 0 ? 'xh-baseline' : 'xh-grid'} x1={L} x2={W - R} y1={y(v)} y2={y(v)} />
            <text className="xh-axis" x={L - 8} y={y(v) + 4} textAnchor="end">
              {compact(v)}
            </text>
          </g>
        ))}
        <path d={area} className="xh-curve-wash" />
        <path d={line} className="xh-curve-line" pathLength={1} />
        <circle cx={x(series.length - 1)} cy={y(last.cum)} r="4.5" className="xh-curve-dot" />
        <text className="xh-curve-end" x={x(series.length - 1) + 10} y={y(last.cum) + 4}>
          {compactSigned(last.cum)}
        </text>
        {hover !== null && shown ? (
          <g>
            <line className="xh-crosshair" x1={x(hover)} x2={x(hover)} y1={T} y2={H - B} />
            <circle cx={x(hover)} cy={y(shown.cum)} r="4.5" className="xh-curve-dot" />
          </g>
        ) : null}
        <text className="xh-axis" x={L} y={H - 7}>
          #{series[0].gn}
        </text>
        <text className="xh-axis" x={W - R} y={H - 7} textAnchor="end">
          #{last.gn}
        </text>
      </svg>
      {shown && hover !== null ? (
        <div className="xh-tip" style={vars({ '--tx': `${clamp((x(hover) / W) * 100, 18, 82)}%` })}>
          <b>{signed(shown.cum)}</b>
          <span>cộng dồn tới ván #{shown.gn}</span>
          <span>
            ván này {shown.voided ? 'huỷ, hoàn cược' : signed(shown.houseNet)} · nhà cái {shown.dealerLabel ?? '—'} · {shown.players} người
          </span>
        </div>
      ) : null}
    </div>
  )
}

function OutcomeBars({ outcomes }: { outcomes: api.XiDachDay['outcomes'] }): ReactNode {
  const total = outcomes.reduce((s, o) => s + o.rounds, 0)
  const most = Math.max(1, ...outcomes.map((o) => o.rounds))
  if (total === 0) return <p className="xh-empty">Hôm nay chưa có ván nào có người thật đã xét bài.</p>
  return (
    <div className="xh-outcomes">
      {OUTCOMES.map((o) => {
        const row = outcomes.find((x) => x.key === o.key)
        const n = row?.rounds ?? 0
        return (
          <div key={o.key} className={`xh-outcome${n === 0 ? ' none' : ''}`}>
            <span className="xh-outcome-name">
              {o.art ? (
                <img src={`${ART}${o.art}`} alt={o.name} />
              ) : (
                <span className={`xh-score sm${o.key === 'non' ? ' non' : ''}`}>
                  <b>{o.key === 'non' ? 'Non' : o.key}</b>
                </span>
              )}
            </span>
            <span className="xh-outcome-bar">
              <i style={vars({ '--f': n / most })} />
            </span>
            <span className="xh-outcome-num">
              <b>{fmt(n)}</b> · {((n / total) * 100).toFixed(1)}%
            </span>
            <span className="xh-outcome-net">{n > 0 ? <Net value={row?.houseNet ?? 0} /> : <span className="xh-dim">—</span>}</span>
          </div>
        )
      })}
    </div>
  )
}

type PlayerSort = 'stake' | 'net' | 'returned' | 'rounds'

function PlayersToday({ players }: { players: api.XiDachDay['players'] }): ReactNode {
  const [sort, setSort] = useState<PlayerSort>('stake')
  const [desc, setDesc] = useState(true)
  const rows = useMemo(() => {
    const keyed = players.map((p) => ({ ...p, net: p.returned - p.extraPaid - p.stake }))
    const key = (p: (typeof keyed)[number]): number => (sort === 'stake' ? p.stake : sort === 'net' ? p.net : sort === 'returned' ? p.returned : p.rounds)
    return keyed.sort((a, b) => (desc ? key(b) - key(a) : key(a) - key(b)) || a.id - b.id)
  }, [players, sort, desc])

  function head(k: PlayerSort, text: string): ReactNode {
    const on = sort === k
    return (
      <th className="num" aria-sort={on ? (desc ? 'descending' : 'ascending') : 'none'}>
        <button
          type="button"
          className={`xh-sort${on ? ' on' : ''}`}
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
    <div className="xh-tablewrap">
      <table className="xh-table">
        <thead>
          <tr>
            <th className="rank">#</th>
            <th>Người chơi</th>
            {head('rounds', 'Ván')}
            <th className="num">Thắng / thua</th>
            {head('stake', 'Tổng cược')}
            {head('returned', 'Nhận về')}
            <th className="num">Thua x2 thu</th>
            {head('net', 'Lãi / lỗ')}
            <th className="num">Lần cuối</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((p, i) => (
            <tr key={p.id}>
              <td className="rank">{i < 3 ? <span className={`xh-medal m${i + 1}`}>{i + 1}</span> : i + 1}</td>
              <td>
                <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
              </td>
              <td className="num">{fmt(p.rounds)}</td>
              <td className="num">
                <span className="xh-wl">
                  <span className="up">{p.wins}</span> / <span className="down">{p.losses}</span>
                </span>
                {p.refunded > 0 ? <div className="xh-sub">hoàn {fmt(p.refunded)}</div> : null}
              </td>
              <td className="num">{fmt(p.stake)}</td>
              <td className="num">{fmt(p.returned)}</td>
              <td className="num">{p.extraPaid > 0 ? fmt(p.extraPaid) : '—'}</td>
              <td className="num">
                <Net value={p.net} />
              </td>
              <td className="num xh-dim">{timeText(p.lastAt)}</td>
            </tr>
          ))}
          {rows.length === 0 ? (
            <tr>
              <td colSpan={9} className="xh-empty-row">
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
// A round, opened from the history, the stage or the log
// ---------------------------------------------------------------------------------------------------------------------------------

function RoundDrawer({
  gameId,
  gn,
  onClose,
  onExpired,
}: {
  gameId: number
  gn: number
  onClose: () => void
  onExpired: () => void
}): ReactNode {
  const [detail, setDetail] = useState<api.XiDachRoundDetail | null>(null)
  const [missing, setMissing] = useState(false)
  const closeRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    let alive = true
    setDetail(null)
    setMissing(false)
    void (async () => {
      const r = await api.getXiDachRound(gameId, gn)
      if (!alive) return
      if (r.ok) setDetail(r.value)
      else if (r.status === 401) onExpired()
      else setMissing(true)
    })()
    return () => {
      alive = false
    }
  }, [gameId, gn, onExpired])

  useEffect(() => {
    closeRef.current?.focus()
    const k = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', k)
    return () => window.removeEventListener('keydown', k)
  }, [onClose])

  const r = detail
  const stake = (r?.players ?? []).reduce((s, p) => s + p.stake, 0)
  const returned = (r?.players ?? []).reduce((s, p) => s + (p.returned ?? 0), 0)
  const extra = (r?.players ?? []).reduce((s, p) => s + (p.extraPaid ?? 0), 0)
  const settled = r?.status === 4
  const art = r?.dealerLabel ? BADGES[r.dealerLabel] : undefined

  return (
    <div className="xh-drawer-back" role="presentation" onClick={onClose}>
      <aside className="xh-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${gn}`} onClick={(e) => e.stopPropagation()}>
        <header className="xh-drawer-head">
          {art ? <img className="xh-drawer-art" src={`${ART}${art}`} alt="" /> : r?.dealerLabel ? <HandBadge label={r.dealerLabel} total={r.dealerTotal} /> : null}
          <div>
            <span className="xh-kicker">Chi tiết ván · {r ? tableName({ kind: r.table.kind, stake: r.stake, id: r.table.id, owner: r.table.owner }, r.table.id) : '…'}</span>
            <h3>
              #{gn} {r?.dealerLabel ? <span className="xh-drawer-name">nhà cái {r.dealerLabel}</span> : null}
            </h3>
            <LeverTag lever={r?.lever} />
          </div>
          <button ref={closeRef} type="button" className="xh-x" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {missing ? <p className="xh-empty">Không đọc được ván này (ván cũ có thể đã được nén).</p> : null}
        {!detail && !missing ? <div className="xh-skeleton" aria-label="Đang tải" /> : null}
        {r ? (
          <div className="xh-drawer-body">
            <div className="xh-drawer-meta">
              <span>Mở {timeText(r.opensAt)}</span>
              <span>Đóng cược {timeText(r.closesAt)}</span>
              {r.dealtAt ? <span>Chia {timeText(r.dealtAt)}</span> : null}
              {r.hostAt ? <span>Nhà cái {timeText(r.hostAt)}</span> : null}
              {r.settledAt ? <span>Trả thưởng {timeText(r.settledAt)}</span> : null}
              {r.voidedAt ? <span className="xh-badge refund">Huỷ, hoàn cược {timeText(r.voidedAt)}</span> : null}
              {r.status <= 3 ? <span className="xh-badge live">Đang chơi</span> : null}
            </div>
            <div className="xh-minis">
              <div>
                <span>Tiền cược thật</span>
                <b>{fmt(stake)}</b>
              </div>
              <div>
                <span>Trả về</span>
                <b>{settled ? fmt(returned) : '—'}</b>
              </div>
              <div>
                <span>Thua x2 thu thêm</span>
                <b>{settled ? fmt(extra) : '—'}</b>
              </div>
              <div>
                <span>Nhà cái</span>
                <b>{settled && stake > 0 ? <Net value={stake + extra - returned} /> : settled ? 'không tiền thật' : 'chưa kết'}</b>
              </div>
            </div>

            <div className="xh-drawer-table">
              <div className="xh-drawer-dealer">
                <span className="xh-kicker">Nhà cái</span>
                <Cards cards={r.dealer} size="md" />
                <HandBadge label={r.dealerLabel} total={r.dealerTotal} small />
                {r.dealerPair ? <img className="xh-inline-art" src={`${ART}caidoi.png`} alt="Cái Đôi" /> : null}
              </div>
              {r.hands.map((h) => {
                const person = r.players.find((p) => p.id === h.playerId)
                const main = r.bets.filter((b) => b.playerId === h.playerId && b.handNo === h.handNo && b.gate === 1).reduce((s, b) => s + b.total, 0)
                return (
                  <div key={`${h.playerId}-${h.handNo}`} className={`xh-drawer-hand ${h.result !== undefined ? RESULTS[h.result]?.cls : ''}`}>
                    <Who
                      id={h.playerId}
                      name={r.solo ? `${h.name} · ${HANDS[h.handNo]}` : h.name}
                      username={person?.username}
                      label={person?.effLabel}
                      guest={h.guestBet != null}
                    />
                    <Cards cards={h.cards} size="sm" />
                    <HandBadge label={h.label} total={h.total} small />
                    <span className="xh-drawer-handmeta">
                      {h.autoDrawn ? <span className="xh-chip warn">chống non</span> : null}
                      {h.dealerCount !== null ? <span className="xh-dim">xét khi nhà cái {h.dealerCount} lá</span> : null}
                    </span>
                    <span className="num">{h.guestBet != null ? <span className="xh-dim">{fmt(h.guestBet)} (hiển thị)</span> : fmt(main)}</span>
                    <ResultChip result={h.result} />
                  </div>
                )
              })}
              {r.hands.length === 0 ? <p className="xh-dim">Ván chưa chia bài.</p> : null}
            </div>

            <div className="xh-drawer-block">
              <h4>Tiền mỗi cửa</h4>
              <GateCards round={r} />
            </div>

            <div className="xh-drawer-block">
              <h4>Người thật</h4>
              <PeopleTable rows={personRows(r.players, r.table.id)} round={r} empty="Ván này không có người thật cược." compactView />
            </div>

            <div className="xh-drawer-block">
              <h4>Diễn biến</h4>
              {r.moves.length === 0 ? (
                <p className="xh-dim">Không có lệnh rút / dằn nào được gửi (chỉ chống non, hoặc không ai rút).</p>
              ) : (
                <ul className="xh-log">
                  {r.moves.map((m, i) => (
                    <li key={i}>
                      <span className={`xh-move k${m.kind}`}>{m.kind === 1 ? 'RÚT' : 'DẰN'}</span>
                      <div>
                        <b>{m.name}</b>
                        {r.solo ? ` · tụ ${HANDS[m.handNo]}` : ''}
                        <div className="xh-dim">{timeText(m.madeAt)}</div>
                      </div>
                    </li>
                  ))}
                </ul>
              )}
            </div>

            <div className="xh-drawer-block">
              <h4>Cần gạt của ván</h4>
              {r.order ? (
                <div className={`xh-orderline ${r.order.reached === null ? 'wait' : r.order.reached ? 'ok' : 'miss'}`}>
                  <TargetArt kind={r.order.kind} points={r.order.points} small />
                  <div>
                    <b>Chỉnh cầu: {targetName(r.order.kind, r.order.points, r.order.pair)}</b>
                    <span>
                      {r.order.reached === null ? 'chờ nhà cái' : r.order.reached ? 'đạt' : `không đạt${r.order.reason ? ` — ${r.order.reason}` : ''}`} · {r.order.createdBy}
                      {r.order.note ? ` · ${r.order.note}` : ''}
                    </span>
                  </div>
                </div>
              ) : r.lever === 'auto' ? (
                <div className="xh-orderline auto">
                  <div>
                    <b>Auto thua</b>
                    <span>máy chọn lá nhà cái rút để nhà cái giữ nhiều nhất</span>
                  </div>
                </div>
              ) : (
                <p className="xh-dim">Không có: lá nhà cái theo RNG mật mã.</p>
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
type HistoryFilter = 'all' | 'steered' | 'houseUp' | 'houseDown'
const HISTORY_FILTERS: Array<[HistoryFilter, string]> = [
  ['all', 'Tất cả'],
  ['steered', 'Bị chỉnh'],
  ['houseUp', 'Nhà cái thắng'],
  ['houseDown', 'Nhà cái thua'],
]
const ORDER_STATES: Record<number, string> = { 1: 'Chờ lần chia', 2: 'Đã áp', 3: 'Đã huỷ' }

// The versions' names on the page (Games.XiDach.XiDachVariants): Xì Hoàng Gia's art is its own client's, so the gen-B version shows none.
const VERSIONS: Record<number, { title: string; logo: boolean }> = {
  422: { title: 'Xì Hoàng Gia', logo: true },
  2422: { title: 'Xì Dách (Hitclub/Go88)', logo: false },
}

// gameId: the version shown — a gid of Games.XiDach.XiDachVariants (422 Xì Hoàng Gia, 2422 the gen-B portals' Xì Dách).
export default function XiDach({ gameId, onExpired }: { gameId: number; onExpired: () => void }): ReactNode {
  const version = VERSIONS[gameId] ?? { title: `Xì Dách ${gameId}`, logo: false }
  const [board, setBoard] = useState<api.XiDachTable | null>(null)
  const [day, setDay] = useState<api.XiDachDay | null>(null)
  const [stale, setStale] = useState(false)
  const [denied, setDenied] = useState(false)
  const [skew, setSkew] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [reload, setReload] = useState(0)
  const [busy, setBusy] = useState(false)
  const [tableId, setTableId] = useState<number | null>(null)
  const [tab, setTab] = useState<'now' | 'last' | 'all'>('now')
  const [filter, setFilter] = useState<HistoryFilter>('all')
  const [historyTable, setHistoryTable] = useState(0)
  const [drawer, setDrawer] = useState<number | null>(null)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const reduced = useReducedMotion()

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const r = await api.getXiDachTable(gameId)
      if (!alive) return
      if (r.ok) {
        setBoard(r.value)
        setStale(false)
        setSkew(Date.parse(r.value.now) - (sent + Date.now()) / 2)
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
  }, [gameId, reload, onExpired])

  // The day: every 15 s, and again as soon as a new round has been paid.
  const newestEnded = board?.history[0]?.gn ?? null
  useEffect(() => {
    let alive = true
    async function read(): Promise<void> {
      const d = await api.getXiDachDay(gameId)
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
  }, [gameId, newestEnded, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5500)
  }

  const closeDrawer = useCallback(() => setDrawer(null), [])
  const serverNow = now + skew
  const tables = useMemo(() => board?.tables ?? [], [board])
  // The table shown: the one picked, else the first with real money in its round, else the first with someone seated, else the first.
  const chosen =
    tables.find((t) => t.id === tableId) ??
    tables.find((t) => (t.round?.positions.length ?? 0) > 0) ??
    tables.find((t) => t.seated > 0) ??
    tables[0] ??
    null
  const labels = useMemo(() => {
    const m = new Map<number, number>()
    for (const t of tables) {
      for (const s of t.seats) m.set(s.playerId, s.effLabel)
      if (t.owner) m.set(t.owner.id, t.owner.effLabel)
      for (const p of t.last?.players ?? []) m.set(p.id, p.effLabel)
    }
    for (const b of board?.bettors ?? []) m.set(b.id, b.effLabel)
    return m
  }, [tables, board])

  async function setResult(target: Target, pair: boolean, note: string | null): Promise<boolean> {
    if (!chosen) return false
    setBusy(true)
    const r = await api.setXiDachResult(gameId, chosen.id, target.kind, target.points, pair, note)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt cho ${tableName(chosen, chosen.id)}: nhà cái ${targetName(target.kind, target.points, pair)} — áp ở lần chia kế tiếp có tụ chính.`)
      setReload((x) => x + 1)
      return true
    }
    if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'table') toast('err', 'Bàn không còn — tải lại trang.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else if (r.error === 'bad_request') toast('err', 'Kết cục không hợp luật.')
    else toast('err', 'Không đặt được.')
    return false
  }

  async function clearResult(id: number): Promise<void> {
    setBusy(true)
    const r = await api.clearXiDachResult(gameId, id)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? 'Đã huỷ lệnh chờ.' : 'Không còn lệnh nào chờ.')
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

  const byId = (id: number): XiDachTableRow | undefined => tables.find((t) => t.id === id)
  const live = tables.filter((t) => t.round && t.round.status <= 3).length
  const bettors = board?.bettors ?? []
  const realMoney = tables.reduce((s, t) => s + (t.round && t.round.status <= 3 ? t.round.positions.reduce((a, p) => a + p.stake, 0) : 0), 0)
  const pendingCount = tables.filter((t) => t.pending).length
  const day0 = day?.totals ?? null
  const dayHouse = day0 ? day0.stake + day0.extraPaid - day0.returned : 0
  const history = (board?.history ?? []).filter(
    (h) =>
      (historyTable === 0 || h.tableId === historyTable) &&
      (filter === 'all' ? true : filter === 'steered' ? h.lever !== null : filter === 'houseUp' ? h.houseNet > 0 : h.houseNet < 0),
  )
  const round = chosen?.round ?? null
  const last = chosen?.last ?? null
  const fromBettor = (b: api.XiDachTable['bettors'][number]): PersonRow => {
    const pos = b.tableId === chosen?.id ? round?.positions.find((p) => p.playerId === b.id) : undefined
    return {
      id: b.id,
      name: b.name,
      username: b.username,
      effLabel: b.effLabel,
      ip: b.ip,
      balance: b.balance,
      pnl: b.pnl,
      stake: b.stake,
      net: b.returned === null ? null : b.returned - (b.extraPaid ?? 0) - b.stake,
      extraShort: (pos?.extraDue ?? 0) - (pos?.extraPaid ?? 0),
      tableId: b.tableId,
    }
  }
  const nowRows = chosen ? bettors.filter((b) => b.tableId === chosen.id).map(fromBettor) : []
  const lastRows = chosen && last ? personRows(last.players, chosen.id) : []
  const allRows = bettors.map(fromBettor)
  const publicTables = tables.filter((t) => t.kind === 1)
  const soloTables = tables.filter((t) => t.kind === 2)
  const dayGateTotal = (day?.gates ?? []).reduce((s, g) => s + g.stake, 0)

  return (
    <div className={`xh${reduced ? ' calm' : ''}`}>
      <header className="xh-hero">
        {version.logo ? <img className="xh-hero-logo" src={`${ART}logo.png`} alt="Xì Dách Hoàng Gia" /> : null}
        <div className="xh-hero-text">
          <h1 className="page-title">{version.title} · Chỉnh cầu</h1>
          <p className="page-sub">
            Lệnh đặt cho <b>một bàn</b>, áp ở lần chia kế tiếp có tụ chính: máy chọn 2 lá đầu nhà cái và các lá nhà cái rút để nhà cái kết thúc đúng
            kết cục đã chọn. Lá người chơi không đổi. Tiền ở đây là tiền <b>người thật</b>; khách ảo cầm bài thật nhưng không có tiền.
          </p>
        </div>
        <div className={`xh-live${stale ? ' stale' : ''}`} role="status">
          <i aria-hidden="true" />
          {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
          <span className="xh-dim"> · {new Date(serverNow).toLocaleTimeString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour12: false })}</span>
        </div>
      </header>

      <div className="xh-kpis">
        <div className={board ? (board.open ? 'ok' : 'off') : ''}>
          <span>Công tắc game</span>
          <b>{board ? (board.open ? 'Đang mở' : 'Đang đóng') : '—'}</b>
        </div>
        <div>
          <span>Bàn đang có ván</span>
          <b>
            <Money value={live} />
            <small> / {tables.length}</small>
          </b>
        </div>
        <div>
          <span>Người thật đang cược</span>
          <b>
            <Money value={bettors.length} />
          </b>
        </div>
        <div>
          <span>Tiền thật trên bàn</span>
          <b>
            <Money value={realMoney} />
          </b>
        </div>
        <div className={`house ${netClass(dayHouse)}`}>
          <span>Nhà cái hôm nay</span>
          <b>{day0 ? <Net value={dayHouse} tween /> : '—'}</b>
        </div>
        <div className={pendingCount > 0 ? 'gold' : ''}>
          <span>Lệnh đang chờ</span>
          <b>{pendingCount}</b>
        </div>
        <div>
          <span>Auto thua</span>
          <b>
            {board ? `${board.autoLosePercent}%` : '—'}
            <small> · chỉnh ở mục Auto thua</small>
          </b>
        </div>
      </div>

      <section className="xh-lobby">
        {publicTables.length > 0 ? (
          <div className="xh-lobby-group">
            <span className="xh-kicker">Bàn chung · {publicTables.length}</span>
            <div className="xh-tiles">
              {publicTables.map((t) => (
                <TableTile key={t.id} table={t} now={serverNow} chosen={chosen?.id === t.id} onPick={() => setTableId(t.id)} />
              ))}
            </div>
          </div>
        ) : null}
        {soloTables.length > 0 ? (
          <div className="xh-lobby-group">
            <span className="xh-kicker">Bàn riêng đang dùng · {soloTables.length}</span>
            <div className="xh-tiles">
              {soloTables.map((t) => (
                <TableTile key={t.id} table={t} now={serverNow} chosen={chosen?.id === t.id} onPick={() => setTableId(t.id)} />
              ))}
            </div>
          </div>
        ) : null}
        {!board ? <div className="xh-skeleton short" aria-label="Đang tải" /> : null}
      </section>

      {chosen ? (
        <div className="xh-main">
          <Stage table={chosen} round={round} last={last} now={serverNow} labels={labels} reduced={reduced} onOpen={setDrawer} />
          <SetPanel
            key={chosen.id}
            table={chosen}
            open={board?.open ?? false}
            autoLose={board?.autoLosePercent ?? 0}
            busy={busy}
            onSet={setResult}
            onClear={() => void clearResult(chosen.id)}
          />
        </div>
      ) : null}

      {chosen ? (
        <section className="xh-card">
          <Title kicker={`Ván #${round?.gn ?? '—'} · ${tableName(chosen, chosen.id)}`}>Tiền thật mỗi cửa</Title>
          <GateCards round={round} />
        </section>
      ) : null}

      <section className="xh-card">
        <Title
          kicker="Người thật"
          aside={
            <div className="xh-tabs" role="tablist">
              <button type="button" role="tab" aria-selected={tab === 'now'} className={tab === 'now' ? 'on' : ''} onClick={() => setTab('now')}>
                Ván này<small>{nowRows.length}</small>
              </button>
              <button type="button" role="tab" aria-selected={tab === 'last'} className={tab === 'last' ? 'on' : ''} onClick={() => setTab('last')}>
                Ván vừa xong<small>{lastRows.length}</small>
              </button>
              <button type="button" role="tab" aria-selected={tab === 'all'} className={tab === 'all' ? 'on' : ''} onClick={() => setTab('all')}>
                Mọi bàn<small>{allRows.length}</small>
              </button>
            </div>
          }
        >
          {tab === 'now' ? `Ván #${round?.gn ?? '—'}` : tab === 'last' ? `Ván #${last?.gn ?? '—'}` : 'Ván đang hiện ở mọi bàn'}
        </Title>
        {tab === 'now' ? (
          <PeopleTable rows={nowRows} round={round} empty="Chưa có người thật cược ở ván này." />
        ) : tab === 'last' ? (
          <PeopleTable rows={lastRows} round={last} empty="Ván vừa xong không có người thật." />
        ) : (
          <div className="xh-tablewrap">
            <table className="xh-table">
              <thead>
                <tr>
                  <th>Người chơi</th>
                  <th>IP</th>
                  <th>Bàn</th>
                  <th className="num">Số dư</th>
                  <th className="num">Cược</th>
                  <th className="num">Kết quả ván</th>
                  <th className="num">Lãi/lỗ trọn đời</th>
                </tr>
              </thead>
              <tbody>
                {allRows.map((p) => (
                  <tr key={`${p.tableId}-${p.id}`}>
                    <td>
                      <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
                    </td>
                    <td>
                      <span className="xh-mono">{p.ip ?? '—'}</span>
                    </td>
                    <td>
                      <button type="button" className="xh-link" onClick={() => setTableId(p.tableId)}>
                        {tableName(byId(p.tableId), p.tableId)}
                      </button>
                    </td>
                    <td className="num">{p.balance === null ? '—' : fmt(p.balance)}</td>
                    <td className="num">{fmt(p.stake)}</td>
                    <td className="num">{p.net === null ? <span className="xh-dim">chờ</span> : <Net value={p.net} />}</td>
                    <td className="num">{p.pnl === null ? '—' : <Net value={p.pnl} />}</td>
                  </tr>
                ))}
                {allRows.length === 0 ? (
                  <tr>
                    <td colSpan={7} className="xh-empty-row">
                      Chưa có người thật cược ở bàn nào.
                    </td>
                  </tr>
                ) : null}
              </tbody>
            </table>
          </div>
        )}
        <p className="xh-hint">Số dư = ví + két. Kết quả ván = trả về − thua x2 thu thêm − tiền cược (có sau khi trả thưởng). Cửa: xanh thắng, đỏ thua.</p>
      </section>

      <section className="xh-card">
        <Title kicker={day ? `Từ ${timeText(day.since)} (giờ Việt Nam)` : 'Ngày nghiệp vụ'}>Hôm nay</Title>
        {day0 ? (
          <>
            <div className="xh-day-kpis">
              <div className={`xh-day-house ${netClass(dayHouse)}`}>
                <span>Nhà cái lãi / lỗ</span>
                <b>
                  <Net value={dayHouse} tween />
                </b>
                <small>
                  thu {fmt(day0.stake + day0.extraPaid)} · trả {fmt(day0.returned)}
                </small>
              </div>
              <div>
                <span>Ván có người thật</span>
                <b>
                  <Money value={day0.rounds} />
                </b>
                <small>
                  {day0.voided > 0 ? `${day0.voided} ván huỷ hoàn · ` : ''}
                  {fmt(day0.guestRounds)} ván chỉ khách · {fmt(day0.emptyRounds)} ván trống
                </small>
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
              </div>
              <div>
                <span>Thua x2 thu thêm</span>
                <b>
                  <Money value={day0.extraPaid} />
                </b>
              </div>
              <div>
                <span>Lệnh chỉnh cầu đạt</span>
                <b>
                  {day0.reached}
                  <small> / {day0.set}</small>
                </b>
              </div>
              <div>
                <span>Ván auto thua</span>
                <b>{day0.auto}</b>
              </div>
            </div>
            <div className="xh-day-grid">
              <div>
                <h3 className="xh-h3">Lãi lỗ cộng dồn của nhà cái</h3>
                <HouseCurve rounds={day?.rounds ?? []} />
                <h3 className="xh-h3">Tiền cược theo cửa</h3>
                <div className="xh-gatebars">
                  {GATES.map((g) => {
                    const m = day?.gates.find((x) => x.gate === g.code)
                    return (
                      <div key={g.code} className={`xh-gatebar g${g.code}`}>
                        <span>{g.name}</span>
                        <span className="xh-gatebar-track">
                          <i style={vars({ '--f': dayGateTotal > 0 ? (m?.stake ?? 0) / dayGateTotal : 0 })} />
                        </span>
                        <b>{fmt(m?.stake ?? 0)}</b>
                        <small>{m ? `${m.bettors} người` : '—'}</small>
                      </div>
                    )
                  })}
                </div>
              </div>
              <div>
                <h3 className="xh-h3">Nhà cái kết thúc ở</h3>
                <OutcomeBars outcomes={day?.outcomes ?? []} />
              </div>
            </div>
            <h3 className="xh-h3">Người chơi hôm nay</h3>
            <PlayersToday players={day?.players ?? []} />
          </>
        ) : (
          <div className="xh-skeleton" aria-label="Đang tải" />
        )}
      </section>

      <section className="xh-card">
        <Title
          kicker="Lịch sử"
          aside={
            <>
              <select className="input xh-select" value={historyTable} onChange={(e) => setHistoryTable(Number(e.target.value))} aria-label="Lọc theo bàn">
                <option value={0}>Mọi bàn</option>
                {tables.map((t) => (
                  <option key={t.id} value={t.id}>
                    {tableName(t, t.id)}
                  </option>
                ))}
              </select>
              <div className="xh-filters">
                {HISTORY_FILTERS.map(([k, text]) => (
                  <button key={k} type="button" className={filter === k ? 'on' : ''} onClick={() => setFilter(k)}>
                    {text}
                  </button>
                ))}
              </div>
            </>
          }
        >
          {history.length} ván có người thật gần nhất
        </Title>
        <div className="xh-road" aria-label="Cầu nhà cái: cũ bên trái, mới bên phải">
          {[...history].reverse().map((h) => (
            <button
              key={h.gn}
              type="button"
              className={`xh-road-cell ${netClass(h.houseNet)}${h.lever ? ' steered' : ''}`}
              onClick={() => setDrawer(h.gn)}
              title={`#${h.gn} · nhà cái ${h.dealerLabel} · ${signed(h.houseNet)}`}
            >
              <b>
                {BADGES[h.dealerLabel]
                  ? h.dealerLabel
                      .split(' ')
                      .map((w) => w[0])
                      .join('')
                  : h.dealerTotal}
              </b>
              <small>{compactSigned(h.houseNet)}</small>
            </button>
          ))}
        </div>
        <div className="xh-tablewrap tall">
          <table className="xh-table">
            <thead>
              <tr>
                <th>Ván</th>
                <th>Giờ</th>
                <th>Bàn</th>
                <th>Nhà cái</th>
                <th className="num">Người · khách</th>
                <th className="num">Thu</th>
                <th className="num">Trả</th>
                <th className="num">Nhà cái ±</th>
                <th>Cần gạt</th>
              </tr>
            </thead>
            <tbody>
              {history.map((h) => (
                <tr key={h.gn} className="xh-click" onClick={() => setDrawer(h.gn)}>
                  <td>
                    <span className="xh-link">#{h.gn}</span>
                  </td>
                  <td className="xh-dim">{timeText(h.settledAt)}</td>
                  <td>{tableName(byId(h.tableId) ?? { kind: h.solo ? 2 : 1, stake: h.stake, id: h.tableId }, h.tableId)}</td>
                  <td>
                    <span className="xh-handcell">
                      <Cards cards={h.dealer} size="sm" />
                      <HandBadge label={h.dealerLabel} total={h.dealerTotal} small />
                    </span>
                  </td>
                  <td className="num">
                    {h.players} · <span className="xh-dim">{h.guests}</span>
                  </td>
                  <td className="num">{fmt(h.staked + h.extraPaid)}</td>
                  <td className="num">{fmt(h.returned)}</td>
                  <td className="num">
                    <Net value={h.houseNet} />
                  </td>
                  <td>
                    <LeverTag lever={h.lever} />
                    {h.lever === 'set' && h.order ? (
                      <div className="xh-sub">
                        {targetName(h.order.kind, h.order.points, h.order.pair)} · {h.order.reached ? 'đạt' : 'không đạt'}
                      </div>
                    ) : null}
                  </td>
                </tr>
              ))}
              {history.length === 0 ? (
                <tr>
                  <td colSpan={9} className="xh-empty-row">
                    Chưa có ván nào có người thật được trả thưởng{filter !== 'all' || historyTable !== 0 ? ' khớp bộ lọc' : ''}.
                  </td>
                </tr>
              ) : null}
            </tbody>
          </table>
        </div>
      </section>

      <section className="xh-card">
        <Title kicker="Nhật ký">Lệnh chỉnh cầu gần nhất · {(board?.orders ?? []).length}</Title>
        <ul className="xh-log">
          {(board?.orders ?? []).map((o) => {
            const state = o.status === 1 ? 'wait' : o.status === 3 ? 'off' : o.reached === null ? 'wait' : o.reached ? 'ok' : 'miss'
            return (
              <li key={o.id}>
                <TargetArt kind={o.kind} points={o.points} small />
                <div>
                  <b>{targetName(o.kind, o.points, o.pair)}</b> · {tableName(byId(o.tableId), o.tableId)}
                  {o.gn !== null ? (
                    <>
                      {' · '}
                      <button type="button" className="xh-link" onClick={() => setDrawer(o.gn)}>
                        ván #{o.gn}
                      </button>
                    </>
                  ) : null}
                  <div className="xh-dim">
                    #{o.id} · {o.createdBy} · {timeText(o.appliedAt ?? o.createdAt)}
                    {o.note ? ` · ${o.note}` : ''}
                    {o.reason ? ` · ${o.reason}` : ''}
                  </div>
                </div>
                <span className={`xh-state ${state}`}>
                  {o.status === 2 ? (o.reached === null ? 'Đã áp · chờ nhà cái' : o.reached ? 'Đạt' : 'Không đạt') : (ORDER_STATES[o.status] ?? o.status)}
                </span>
              </li>
            )
          })}
          {(board?.orders ?? []).length === 0 ? <li className="xh-dim">Chưa có lệnh nào.</li> : null}
        </ul>
      </section>

      {drawer !== null ? <RoundDrawer gameId={gameId} gn={drawer} onClose={closeDrawer} onExpired={onExpired} /> : null}

      <div className="xh-toasts" aria-live="polite">
        {toasts.map((t) => (
          <div key={t.id} className={`xh-toast ${t.kind}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
