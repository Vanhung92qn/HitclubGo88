import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import * as api from './api'
import type { PokerAofBoard, PokerAofBotsInput, PokerAofDay, PokerAofHand, PokerAofHandSeat, PokerAofTableRow } from './api'
import './pokeraof.css'

// Poker AOF (gid 426), the admin page's version 2 (docs/THIET-KE-POKER-AOF.md §11.1), in Sun Rồng's version 2 style: every table drawn as
// the client draws it — its felt, its cards, the dealer and blind marks, the players' avatars, the result labels (public/pokeraof/SOURCES.md)
// — with every hole face up (the admin sees them all), the turn's clock running round the player to act, the board turning card by card;
// the levers (set hand at the next deal, the bias by label, set winner at the close) beside it, the bots, the orders, the business day
// (V314) and the last sixty hands, each opened again as its table. The auto-lose % is set on the auto-lose page alone (the owner, 2026-11-08).
const GID = 426
// The admin host allows 60 requests a minute from an address: the board every 2 s, the day every 15 s.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
// Games.Poker.Aof.AofClock.Turn: a seat's time to move.
const TURN_MS = 15000
const HOT_MS = 5000
const ART = '/pokeraof/'
const SUITS = ['♠', '♣', '♦', '♥']
const FACES = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
// game.poker_hand_seat.action: 0 none · 1 all in · 2 fold · 3 folded by the machine.
const ACTIONS = ['', 'Tất tay', 'Bỏ bài', 'Hết giờ']
const WISHES: Record<number, { name: string; icon: string; hint: string }> = {
  1: { name: 'Mạnh nhất', icon: '▲', hint: 'Tay mạnh nhất trong 64 cách chia' },
  2: { name: 'Yếu nhất', icon: '▼', hint: 'Tay yếu nhất trong 64 cách chia' },
  3: { name: 'Đích danh', icon: '★', hint: 'Đúng hai lá chọn dưới đây' },
}
const LEVERS: Record<number, string> = { 1: 'Set bài', 2: 'Bias', 3: 'Set thắng', 4: 'Auto thua' }
const SKILLS: Record<number, string> = { 1: 'Mới tập', 2: 'Mốc', 3: 'Cao thủ' }
// Games.Poker.HandCategory 0..9 and the client's label for each (mainui/table/result_*.png).
const CATEGORIES = ['Mậu thầu', 'Một đôi', 'Thú', 'Sám cô', 'Sảnh', 'Thùng', 'Cù lũ', 'Tứ quý', 'Thùng phá sảnh', 'Thùng phá sảnh chúa']
const RESULT_ART = ['baicao', 'motdoi', 'haidoi', 'samco', 'sanh', 'thung', 'culu', 'tuquy', 'thungphasanh', 'thungphasanhchua']
// Where each place sits round the felt: two seats face each other; four sit round it.
const PLACES: Record<number, string[]> = { 2: ['bottom', 'top'], 4: ['bottom', 'left', 'top', 'right'] }

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }
type TableTab = 'live' | 'people' | 'all'

// ---------------------------------------------------------------------------------------------------------------------------------
// Small helpers
// ---------------------------------------------------------------------------------------------------------------------------------

function fmt(n: number): string {
  return Math.round(n).toLocaleString('vi-VN')
}
function signed(n: number): string {
  return n > 0 ? `+${fmt(n)}` : n < 0 ? `−${fmt(-n)}` : '0'
}
function compact(n: number): string {
  const a = Math.abs(n)
  const sign = n < 0 ? '−' : ''
  if (a >= 1e9) return `${sign}${(a / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: 2 })} tỷ`
  if (a >= 1e6) return `${sign}${(a / 1e6).toLocaleString('vi-VN', { maximumFractionDigits: 2 })}M`
  if (a >= 1e3) return `${sign}${(a / 1e3).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}K`
  return `${sign}${fmt(a)}`
}
function tone(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
function timeText(at: string | null | undefined): string {
  return at ? new Date(at).toLocaleTimeString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false }) : '—'
}
// A Games.Poker.Card code, (face − 1) × 4 + suit (♠ 0 · ♣ 1 · ♦ 2 · ♥ 3), as the client's picture index: suit × 13 + face − 1 with
// ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3 (PokerAofWire.WireCard).
function pictureOf(code: number): number {
  return (3 - (code % 4)) * 13 + Math.floor(code / 4)
}
function cardName(code: number): string {
  return `${FACES[Math.floor(code / 4)]}${SUITS[code % 4]}`
}
// The avatar the game shows a player with: avatar_NN, NN = |id mod 20| + 1 (Platform.GameHost Avatars.UrlFor).
function avatarOf(playerId: number): string {
  return `${ART}avatars/avatar_${String((Math.abs(playerId) % 20) + 1).padStart(2, '0')}.png`
}
function percent(thousandths: number | null | undefined): string {
  return thousandths === null || thousandths === undefined ? '—' : `${(thousandths / 10).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%`
}
// CSS custom properties through the style object (the CSSOM: the admin CSP has no 'unsafe-inline', and this is no attribute).
function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}

// The best five's category out of the hole and the board (Games.Poker.HandCategory), for the label the client shows at a showdown.
function categoryOf(cards: readonly number[]): number {
  if (cards.length < 5) return -1
  const ranks = cards.map((c) => (Math.floor(c / 4) === 0 ? 14 : Math.floor(c / 4) + 1))
  const suits = cards.map((c) => c % 4)
  const counts = new Map<number, number>()
  ranks.forEach((r) => counts.set(r, (counts.get(r) ?? 0) + 1))
  const groups = [...counts.values()].sort((a, b) => b - a)
  const straightTop = (rs: number[]): number => {
    const set = new Set(rs)
    if (set.has(14)) set.add(1)
    for (let top = 14; top >= 5; top--) {
      let run = true
      for (let k = 0; k < 5; k++) if (!set.has(top - k)) { run = false; break }
      if (run) return top
    }
    return 0
  }
  for (let s = 0; s < 4; s++) {
    const rs = ranks.filter((_, i) => suits[i] === s)
    if (rs.length >= 5) {
      const top = straightTop(rs)
      if (top) return top === 14 ? 9 : 8
    }
  }
  if (groups[0] === 4) return 7
  if (groups[0] === 3 && (groups[1] ?? 0) >= 2) return 6
  if ([0, 1, 2, 3].some((s) => suits.filter((x) => x === s).length >= 5)) return 5
  if (straightTop(ranks)) return 4
  if (groups[0] === 3) return 3
  if (groups[0] === 2 && groups[1] === 2) return 2
  if (groups[0] === 2) return 1
  return 0
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Motion
// ---------------------------------------------------------------------------------------------------------------------------------

const LESS_MOTION = '(prefers-reduced-motion: reduce)'

function useReducedMotion(): boolean {
  const [reduced, setReduced] = useState(() => typeof window !== 'undefined' && window.matchMedia(LESS_MOTION).matches)
  useEffect(() => {
    const query = window.matchMedia(LESS_MOTION)
    const change = (): void => setReduced(query.matches)
    query.addEventListener('change', change)
    return () => query.removeEventListener('change', change)
  }, [])
  return reduced
}

// A number that runs to its new value (ease-out) instead of jumping; it jumps when the machine asks for less motion.
function useTween(value: number, ms = 700): number {
  const reduced = useReducedMotion()
  const [shown, setShown] = useState(value)
  const from = useRef(value)
  useEffect(() => {
    if (reduced) {
      from.current = value
      setShown(value)
      return
    }
    const start = performance.now()
    const begin = from.current
    let frame = 0
    const step = (t: number): void => {
      const k = Math.min(1, (t - start) / ms)
      const eased = 1 - (1 - k) ** 3
      const next = begin + (value - begin) * eased
      from.current = next
      setShown(next)
      if (k < 1) frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [value, ms, reduced])
  return shown
}

// The width an element is laid out at, so the chart draws at its own pixels.
function useWidth(fallback: number): [(el: HTMLElement | null) => void, number] {
  const [width, setWidth] = useState(fallback)
  const observer = useRef<ResizeObserver | null>(null)
  const ref = useCallback((el: HTMLElement | null): void => {
    observer.current?.disconnect()
    if (!el) return
    observer.current = new ResizeObserver((entries) => setWidth(Math.max(240, Math.round(entries[0].contentRect.width))))
    observer.current.observe(el)
  }, [])
  return [ref, width]
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

function Money({ value, signedValue }: { value: number; signedValue?: boolean }): ReactNode {
  const shown = useTween(value)
  return <>{signedValue ? signed(Math.round(shown)) : fmt(shown)}</>
}

function Tag({ label, machine }: { label: number; machine?: boolean }): ReactNode {
  const t = LABELS[label] ?? (machine ? LABELS[2] : LABELS[1])
  return <span className={`pa-tag ${t.cls}`}>{t.name}</span>
}

function PlayingCard({ code, back, size = 'md', delay = 0, lit, dim }: {
  code?: number | null
  back?: boolean
  size?: 'xs' | 'sm' | 'md' | 'lg'
  delay?: number
  lit?: boolean
  dim?: boolean
}): ReactNode {
  const picture = back || code === null || code === undefined ? 52 : pictureOf(code)
  return (
    <img
      className={`pa-pc ${size}${lit ? ' lit' : ''}${dim ? ' dim' : ''}`}
      style={vars({ '--d': `${delay}ms` })}
      src={`${ART}cards/${picture}.png`}
      alt={back || code === null || code === undefined ? 'Lá úp' : cardName(code)}
      draggable={false}
    />
  )
}

function LevelBadge({ level, small: little, smallBlind, bigBlind }: { level: number; small?: boolean; smallBlind?: number; bigBlind?: number }): ReactNode {
  return (
    <span className={`pa-level${little ? ' small' : ''}`}>
      <img src={`${ART}levels/info_table${Math.min(8, Math.max(1, level))}.png`} alt={`Mức ${level}`} draggable={false} />
      {smallBlind !== undefined && bigBlind !== undefined && !little ? <b>{compact(smallBlind)}/{compact(bigBlind)}</b> : null}
    </span>
  )
}

// The turn's clock round the avatar of the seat to act: the stroke runs out with the time left; the last seconds blink.
function TurnRing({ left }: { left: number }): ReactNode {
  const r = 46
  const length = 2 * Math.PI * r
  const share = Math.max(0, Math.min(1, left / TURN_MS))
  return (
    <svg className={`pa-ring${left <= HOT_MS ? ' hot' : ''}`} viewBox="0 0 100 100" aria-hidden="true">
      <circle className="pa-ring-track" cx="50" cy="50" r={r} />
      <circle className="pa-ring-left" cx="50" cy="50" r={r} strokeDasharray={length} strokeDashoffset={length * (1 - share)} />
    </svg>
  )
}

function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="pa-ptitle">
      <div>
        {kicker ? <span className="pa-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="pa-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The felt: a table as the client draws it, every hole face up
// ---------------------------------------------------------------------------------------------------------------------------------

type SeatShow = {
  seat: number
  playerId: number
  name: string
  label: number
  machine: boolean
  stack: number | null
  sittingOut: boolean
  leaving: boolean
  gone: boolean
  dealt: PokerAofHandSeat | null
}

function seatsOf(capacity: number, table: PokerAofTableRow | null, hand: PokerAofHand | null): SeatShow[] {
  const shown: SeatShow[] = []
  for (const s of table?.seats ?? []) {
    const dealt = hand?.seats.find((h) => h.seat === s.seat && h.playerId === s.playerId) ?? null
    shown.push({ seat: s.seat, playerId: s.playerId, name: s.name, label: s.label, machine: s.machine, stack: s.stack, sittingOut: s.sittingOut, leaving: s.leaving, gone: false, dealt })
  }
  // A seat of the hand whose player has left the table since: still drawn, marked gone.
  for (const h of hand?.seats ?? []) {
    if (!shown.some((s) => s.seat === h.seat)) {
      shown.push({ seat: h.seat, playerId: h.playerId, name: h.name, label: h.label, machine: h.machine, stack: null, sittingOut: false, leaving: false, gone: table !== null, dealt: h })
    }
  }
  return shown.filter((s) => s.seat >= 1 && s.seat <= capacity).sort((a, b) => a.seat - b.seat)
}

function Felt({
  capacity,
  table,
  hand,
  serverNow,
  pendingWinner,
  pendingHoles,
  busy,
  big,
  onWinner,
  onPick,
}: {
  capacity: number
  table: PokerAofTableRow | null
  hand: PokerAofHand | null
  serverNow: number
  pendingWinner?: api.PokerAofWinnerOrder
  pendingHoles?: Map<number, api.PokerAofHoleOrder>
  busy?: boolean
  big?: boolean
  onWinner?: (hand: PokerAofHand, seat: SeatShow) => void
  onPick?: (seat: SeatShow) => void
}): ReactNode {
  const seats = seatsOf(capacity, table, hand)
  const board = hand?.board ?? []
  const settled = hand?.status === 3
  const acting = hand?.status === 1
  const pot = hand ? hand.seats.reduce((sum, s) => sum + s.committed, 0) : 0
  const potShown = useTween(pot)
  const contenders = hand ? hand.seats.filter((s) => s.action === 0 || s.action === 1) : []
  const showdown = Boolean(hand?.showdown) && board.length === 5
  const places = PLACES[capacity] ?? PLACES[4]
  const steered = Boolean(hand?.steered)
  const leverNames = hand?.levers.map((l) => `${LEVERS[l.lever] ?? l.lever}${l.reached ? '' : ' (không đạt)'}`) ?? []
  return (
    <div className={`pa-felt-wrap${big ? ' big' : ''}${steered ? ' steered' : ''}${pendingWinner ? ' asked' : ''}`}>
      <div className="pa-felt" aria-hidden="true">
        <i className="l" />
        <i className="r" />
      </div>
      {steered ? <div className="pa-ribbon" title={leverNames.join(' · ')}>ĐÃ CHỈNH · {leverNames.join(' · ')}</div> : null}
      {pendingWinner ? (
        <div className="pa-asked">
          <span className="pa-asked-stripes" />
          👑 Chờ đóng ván: <b>{pendingWinner.name}</b> thắng
        </div>
      ) : null}

      {/* The middle: the hand, the pot, the board turning card by card. */}
      <div className="pa-centre">
        {hand ? (
          <>
            <div className="pa-centre-top">
              <span className="pa-gn">#{hand.gn}</span>
              <span className="pa-blinds">{fmt(hand.smallBlind)}/{fmt(hand.bigBlind)}</span>
            </div>
            <div className="pa-board">
              {[0, 1, 2, 3, 4].map((i) =>
                board[i] !== undefined ? (
                  <PlayingCard key={`${hand.id}-${i}`} code={board[i]} size="md" delay={i * 260} lit={showdown && settled} />
                ) : (
                  <span key={i} className="pa-slot" />
                ),
              )}
            </div>
            <div className="pa-pot">
              <i className="pa-chip-icon" />
              <span>Tổng cược</span>
              <b>{fmt(potShown)}</b>
              {settled && hand.rake ? <small>phế {fmt(hand.rake)}</small> : null}
            </div>
          </>
        ) : (
          <div className="pa-centre-idle">Chờ người chơi…</div>
        )}
      </div>

      {seats.map((s) => {
        const place = places[(s.seat - 1) % places.length]
        const d = s.dealt
        const folded = d ? d.action === 2 || d.action === 3 : false
        const allIn = d?.action === 1
        const turn = acting && hand?.turnSeat === s.seat && d !== null
        const left = turn && hand?.turnEndsAt ? Date.parse(hand.turnEndsAt) - serverNow : 0
        const won = settled && d ? d.net !== null && d.net + d.committed > 0 : false
        const category = showdown && d && !folded ? categoryOf([...d.hole, ...board]) : -1
        const mark = hand ? (s.seat === hand.button ? 'dealer' : s.seat === hand.smallBlindSeat ? 'small_blind' : s.seat === hand.bigBlindSeat ? 'big_blind' : null) : null
        const holeOrder = pendingHoles?.get(s.playerId)
        const asked = pendingWinner?.playerId === s.playerId
        return (
          <div
            key={s.seat}
            data-player={s.playerId}
            className={`pa-seat ${place}${folded ? ' folded' : ''}${turn ? ' turn' : ''}${won ? ' won' : ''}${allIn ? ' allin' : ''}${s.gone || s.sittingOut ? ' away' : ''}${asked ? ' asked' : ''}`}
          >
            <div className="pa-seat-who">
              <div className="pa-ava-wrap">
                <img className="pa-ava" src={avatarOf(s.playerId)} alt="" draggable={false} />
                {turn ? <TurnRing left={left} /> : null}
                {mark ? <img className="pa-mark" src={`${ART}${mark}.png`} alt={mark === 'dealer' ? 'D' : mark === 'small_blind' ? 'SB' : 'BB'} /> : null}
                {d && d.action > 0 ? <span className={`pa-act a${d.action}`}>{ACTIONS[d.action]}</span> : null}
                {turn ? <span className="pa-act turn">{Math.max(0, Math.ceil(left / 1000))}s</span> : null}
                {asked ? <span className="pa-crown" title="Lệnh set thắng đang chờ">👑</span> : null}
              </div>
              <div className="pa-plate">
                <span className="pa-plate-name">
                  <Tag label={s.label} machine={s.machine} />
                  <b title={s.name}>{s.name}</b>
                </span>
                <span className="pa-plate-stack">
                  {s.gone ? 'đã rời bàn' : s.stack !== null ? <Money value={s.stack} /> : '—'}
                  {s.sittingOut ? <em>giữ chỗ</em> : null}
                  {s.leaving ? <em>rời sau ván</em> : null}
                </span>
              </div>
              {won && d?.net ? <span className="pa-float up">+{fmt(d.net)}</span> : null}
              {settled && d && d.net !== null && d.net < 0 ? <span className="pa-float down">−{fmt(-d.net)}</span> : null}
            </div>
            {d ? (
              <div className="pa-seat-cards">
                <div className="pa-hole">
                  {d.hole.map((c, i) => (
                    <PlayingCard key={`${hand?.id}-${c}`} code={c} size={big ? 'md' : 'sm'} delay={(s.seat - 1) * 120 + i * 60} dim={folded} />
                  ))}
                </div>
                <span className="pa-odds" title="Khả năng thắng (lúc chia · lúc lật)">
                  {showdown && d.oddsShow !== null ? percent(d.oddsShow) : percent(d.oddsDeal)}
                </span>
                {category >= 0 ? (
                  <img className={`pa-result${won ? ' won' : ''}`} src={`${ART}results/result_${RESULT_ART[category]}.png`} alt={CATEGORIES[category]} />
                ) : null}
              </div>
            ) : null}
            {(onWinner || onPick) && (holeOrder || (onWinner && acting && d && !folded) || (onPick && !s.machine)) ? (
              <div className="pa-seat-tools">
                {holeOrder ? <span className="pa-mini-flag" title="Lệnh set bài đang chờ ván kế">🃏 {WISHES[holeOrder.wish]?.name}</span> : null}
                {onWinner && acting && d && !folded && hand ? (
                  <button type="button" className="pa-tool gold" disabled={busy} onClick={() => onWinner(hand, s)}>Set thắng</button>
                ) : null}
                {onPick && !s.machine ? (
                  <button type="button" className="pa-tool" disabled={busy} onClick={() => onPick(s)}>Set bài</button>
                ) : null}
              </div>
            ) : null}
          </div>
        )
      })}
      {settled && hand && contenders.length <= 1 && !showdown ? <div className="pa-alone">Thắng vì mọi người bỏ bài</div> : null}
    </div>
  )
}

function TableCard({
  table,
  serverNow,
  pendingWinner,
  pendingHoles,
  busy,
  onWinner,
  onPick,
}: {
  table: PokerAofTableRow
  serverNow: number
  pendingWinner?: api.PokerAofWinnerOrder
  pendingHoles: Map<number, api.PokerAofHoleOrder>
  busy: boolean
  onWinner: (hand: PokerAofHand, seat: SeatShow) => void
  onPick: (seat: SeatShow) => void
}): ReactNode {
  const hand = table.hand
  const people = table.seats.filter((s) => !s.machine).length
  const bots = table.seats.length - people
  // pa-s-* never bare "live": index.css's .live (the LIVE chip) is a global inline-flex that would lay the card out in a row.
  const state = !hand ? { cls: 'pa-s-idle', text: people === 0 ? 'Bot chờ người' : 'Chờ người' } : hand.status === 1 ? { cls: 'pa-s-live', text: 'Đang lượt' } : hand.status === 2 ? { cls: 'pa-s-show', text: 'Lật bài' } : { cls: 'pa-s-done', text: 'Xong ván' }
  return (
    <article className={`pa-card pa-table ${state.cls}`} data-table={table.id}>
      <header className="pa-table-head">
        <LevelBadge level={table.level} small />
        <div className="pa-table-title">
          <b>Bàn #{table.id}</b>
          <span>
            {fmt(table.smallBlind)}/{fmt(table.bigBlind)} · {table.capacity} ghế · vào {compact(table.minAmount)}
          </span>
        </div>
        <div className="pa-table-meta">
          <span className={`pa-state ${state.cls}`}>{state.text}</span>
          <span className="pa-count" title="Người · bot">👤 {people} · 🤖 {bots}</span>
        </div>
      </header>
      <Felt
        capacity={table.capacity}
        table={table}
        hand={hand}
        serverNow={serverNow}
        pendingWinner={pendingWinner}
        pendingHoles={pendingHoles}
        busy={busy}
        onWinner={onWinner}
        onPick={onPick}
      />
      <footer className="pa-table-foot">
        <span>{table.dealt} ván đã chia</span>
        {hand ? <span>Ván #{hand.gn} · mở {timeText(hand.openedAt)}</span> : null}
      </footer>
    </article>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The levers: set hand, bias, bots, orders
// ---------------------------------------------------------------------------------------------------------------------------------

function CardPicker({ chosen, onToggle }: { chosen: number[]; onToggle: (code: number) => void }): ReactNode {
  // Rows by suit as the client's deck reads: ♠ ♥ ♦ ♣; A..K across.
  const order = [0, 3, 2, 1]
  return (
    <div className="pa-picker" role="group" aria-label="Chọn hai lá">
      {order.map((suit) => (
        <div key={suit} className="pa-picker-row">
          {FACES.map((_, f) => {
            const code = f * 4 + suit
            const on = chosen.includes(code)
            return (
              <button
                key={code}
                type="button"
                data-card={code}
                aria-label={cardName(code)}
                aria-pressed={on}
                className={`pa-pick${on ? ' on' : ''}`}
                onClick={() => onToggle(code)}
              >
                <img src={`${ART}cards/${pictureOf(code)}.png`} alt="" draggable={false} />
              </button>
            )
          })}
        </div>
      ))}
    </div>
  )
}

function SetHandPanel({
  people,
  player,
  setPlayer,
  busy,
  onSubmit,
  panelRef,
}: {
  people: { playerId: number; name: string; label: number }[]
  player: string
  setPlayer: (v: string) => void
  busy: boolean
  onSubmit: (playerId: number, wish: number, named: number[] | null, note: string | null) => Promise<boolean>
  panelRef: (el: HTMLElement | null) => void
}): ReactNode {
  const [wish, setWish] = useState(1)
  const [named, setNamed] = useState<number[]>([])
  const [note, setNote] = useState('')
  const id = Number(player)
  const who = people.find((p) => p.playerId === id)
  const ready = player !== '' && id > 0 && (wish !== 3 || named.length === 2)
  function toggle(code: number): void {
    setNamed((list) => (list.includes(code) ? list.filter((c) => c !== code) : list.length >= 2 ? [list[1], code] : [...list, code]))
  }
  return (
    <section className="pa-card pa-lever" ref={panelRef}>
      <Title kicker="Lúc chia" aside={<span className="pa-pill accent">ván kế của người đó</span>}>Set bài</Title>
      <label className="pa-field">
        <span>Người chơi</span>
        <select className="input" aria-label="Người chơi" value={people.some((p) => String(p.playerId) === player) ? player : ''} onChange={(e) => setPlayer(e.target.value)}>
          <option value="">— người đang ngồi —</option>
          {people.map((p) => (
            <option key={p.playerId} value={p.playerId}>
              {p.name} · #{p.playerId}
            </option>
          ))}
        </select>
      </label>
      <label className="pa-field">
        <span>hoặc id người chơi</span>
        <input className="input" inputMode="numeric" placeholder="vd. 12345" value={player} onChange={(e) => setPlayer(e.target.value.replace(/\D/g, ''))} />
      </label>
      {who ? (
        <div className="pa-wholine">
          <img className="pa-ava sm" src={avatarOf(who.playerId)} alt="" />
          <Tag label={who.label} />
          <b>{who.name}</b>
        </div>
      ) : null}
      <div className="pa-seg three" role="radiogroup" aria-label="Kiểu">
        {[1, 2, 3].map((w) => (
          <button key={w} type="button" role="radio" aria-checked={wish === w} className={wish === w ? 'on' : ''} onClick={() => setWish(w)} title={WISHES[w].hint}>
            <i>{WISHES[w].icon}</i>
            {WISHES[w].name}
          </button>
        ))}
      </div>
      {wish === 3 ? (
        <>
          <div className="pa-chosen">
            {[0, 1].map((i) => (named[i] !== undefined ? <PlayingCard key={named[i]} code={named[i]} size="lg" /> : <span key={i} className="pa-slot lg" />))}
            <span className="pa-chosen-text">{named.length === 2 ? `${cardName(named[0])} ${cardName(named[1])}` : 'Chọn hai lá'}</span>
          </div>
          <CardPicker chosen={named} onToggle={toggle} />
        </>
      ) : (
        <p className="pa-hint">{WISHES[wish].hint}; các ghế khác chia ngẫu nhiên.</p>
      )}
      <input className="input" placeholder="Ghi chú (không bắt buộc)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      <button
        type="button"
        className="pa-go"
        disabled={busy || !ready}
        onClick={() => {
          void onSubmit(id, wish, wish === 3 ? named : null, note.trim() === '' ? null : note.trim()).then((ok) => {
            if (ok) {
              setNote('')
              setNamed([])
            }
          })
        }}
      >
        Đặt lệnh
      </button>
    </section>
  )
}

function BiasPanel({ board, busy, onSave }: { board: PokerAofBoard | null; busy: boolean; onSave: (percent: number, ranks: number[]) => void }): ReactNode {
  const [percentValue, setPercent] = useState<number | null>(null)
  const [ranks, setRanks] = useState<number[] | null>(null)
  const bias = board?.bias
  const shownPercent = percentValue ?? bias?.percent ?? 0
  const shownRanks = ranks ?? (bias ? [bias.rankTest, bias.rankBot, bias.rankVip, bias.rankOther] : [3, 2, 0, 0])
  const dirty = percentValue !== null || ranks !== null
  const names = [
    { name: 'TEST', cls: 'test' },
    { name: 'BOT', cls: 'bot' },
    { name: 'VIP', cls: 'vip' },
    { name: 'Còn lại', cls: 'user' },
  ]
  return (
    <section className="pa-card pa-lever">
      <Title kicker="Lúc chia" aside={<span className={`pa-pill ${shownPercent > 0 ? 'gold' : ''}`}>{shownPercent > 0 ? `bật ${shownPercent}%` : 'tắt'}</span>}>
        Bias theo nhãn
      </Title>
      <div className="pa-slider">
        <input type="range" min={0} max={100} step={5} value={shownPercent} aria-label="Phần trăm ván" onChange={(e) => setPercent(Number(e.target.value))} style={vars({ '--v': `${shownPercent}%` })} />
        <b>{shownPercent}%</b>
      </div>
      <p className="pa-hint">Ở số ván này, bài mạnh nhất của ván về hạng cao nhất.</p>
      <div className="pa-ranks">
        {names.map((n, i) => (
          <div key={n.name} className="pa-rank">
            <span className={`pa-tag ${n.cls}`}>{n.name}</span>
            <div className="pa-seg five" role="radiogroup" aria-label={`Hạng ${n.name}`}>
              {[0, 1, 2, 3, 4].map((r) => (
                <button key={r} type="button" role="radio" aria-checked={shownRanks[i] === r} className={shownRanks[i] === r ? 'on' : ''} onClick={() => setRanks(shownRanks.map((x, j) => (j === i ? r : x)))}>
                  {r}
                </button>
              ))}
            </div>
          </div>
        ))}
      </div>
      <div className="pa-presets">
        <button type="button" onClick={() => setRanks([3, 2, 0, 0])}>TEST trước</button>
        <button type="button" onClick={() => setRanks([2, 3, 0, 0])}>BOT trước</button>
        <button type="button" onClick={() => setPercent(0)}>Tắt</button>
      </div>
      <button
        type="button"
        className="pa-go"
        disabled={busy || !dirty}
        onClick={() => {
          onSave(shownPercent, shownRanks)
          setPercent(null)
          setRanks(null)
        }}
      >
        Lưu bias
      </button>
    </section>
  )
}

function BotsPanel({ board, busy, onSave }: { board: PokerAofBoard | null; busy: boolean; onSave: (bots: PokerAofBotsInput) => void }): ReactNode {
  const [edit, setEdit] = useState<PokerAofBotsInput | null>(null)
  const saved = board?.bots
  const bots: PokerAofBotsInput | null = edit ?? (saved ? { enabled: saved.enabled, skill: saved.skill, waitingPerGroup: saved.waitingPerGroup, joinMinMs: saved.joinMinMs, joinMaxMs: saved.joinMaxMs, thinkMinMs: saved.thinkMinMs, thinkMaxMs: saved.thinkMaxMs, handsMin: saved.handsMin, handsMax: saved.handsMax } : null)
  const tables = board?.tables ?? []
  const seated = tables.reduce((n, t) => n + t.seats.filter((s) => s.machine).length, 0)
  const waiting = tables.filter((t) => t.seats.length > 0 && t.seats.every((s) => s.machine)).reduce((n, t) => n + t.seats.length, 0)
  if (!bots) return null
  const set = (patch: Partial<PokerAofBotsInput>): void => setEdit({ ...bots, ...patch })
  const seconds = (ms: number): string => (ms / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 1 })
  const fromSeconds = (v: string): number => Math.round(Number(v.replace(',', '.')) * 1000)
  return (
    <section className="pa-card pa-lever">
      <Title kicker="Đối thủ máy" aside={<span className={`pa-pill ${saved?.enabled ? 'ok' : ''}`}>{saved?.enabled ? 'đang bật' : 'đang tắt'}</span>}>Bot</Title>
      <div className="pa-botstats">
        <div><span>Đang ngồi</span><b>{seated}</b></div>
        <div><span>Ngồi chờ</span><b>{waiting}</b></div>
        <div><span>Đang chơi với người</span><b>{seated - waiting}</b></div>
      </div>
      <label className="pa-switch">
        <input type="checkbox" checked={bots.enabled} onChange={(e) => set({ enabled: e.target.checked })} />
        <span />
        <b>{bots.enabled ? 'Bật bot' : 'Tắt bot'}</b>
      </label>
      <div className="pa-seg three" role="radiogroup" aria-label="Sức chơi">
        {[1, 2, 3].map((s) => (
          <button key={s} type="button" role="radio" aria-checked={bots.skill === s} className={bots.skill === s ? 'on' : ''} onClick={() => set({ skill: s })}>
            {SKILLS[s]}
          </button>
        ))}
      </div>
      <div className="pa-grid2">
        <label className="pa-field"><span>Bot chờ mỗi nhóm</span><input className="input" type="number" min={0} max={2} value={bots.waitingPerGroup} onChange={(e) => set({ waitingPerGroup: Number(e.target.value) })} /></label>
        <label className="pa-field"><span>Số ván / lần ngồi</span>
          <span className="pa-range">
            <input className="input" type="number" min={1} value={bots.handsMin} onChange={(e) => set({ handsMin: Number(e.target.value) })} aria-label="Số ván ít nhất" />
            <i>–</i>
            <input className="input" type="number" min={1} value={bots.handsMax} onChange={(e) => set({ handsMax: Number(e.target.value) })} aria-label="Số ván nhiều nhất" />
          </span>
        </label>
        <label className="pa-field"><span>Vào bàn sau (giây)</span>
          <span className="pa-range">
            <input className="input" inputMode="decimal" value={seconds(bots.joinMinMs)} onChange={(e) => set({ joinMinMs: fromSeconds(e.target.value) })} aria-label="Vào bàn sau ít nhất" />
            <i>–</i>
            <input className="input" inputMode="decimal" value={seconds(bots.joinMaxMs)} onChange={(e) => set({ joinMaxMs: fromSeconds(e.target.value) })} aria-label="Vào bàn sau nhiều nhất" />
          </span>
        </label>
        <label className="pa-field"><span>Nghĩ mỗi nước (giây)</span>
          <span className="pa-range">
            <input className="input" inputMode="decimal" value={seconds(bots.thinkMinMs)} onChange={(e) => set({ thinkMinMs: fromSeconds(e.target.value) })} aria-label="Nghĩ ít nhất" />
            <i>–</i>
            <input className="input" inputMode="decimal" value={seconds(bots.thinkMaxMs)} onChange={(e) => set({ thinkMaxMs: fromSeconds(e.target.value) })} aria-label="Nghĩ nhiều nhất" />
          </span>
        </label>
      </div>
      <button
        type="button"
        className="pa-go"
        disabled={busy || !edit}
        onClick={() => {
          onSave(bots)
          setEdit(null)
        }}
      >
        Lưu cài đặt bot
      </button>
    </section>
  )
}

function OrdersPanel({ board, busy, onCancelHole, onCancelWinner }: {
  board: PokerAofBoard | null
  busy: boolean
  onCancelHole: (id: number) => void
  onCancelWinner: (id: number) => void
}): ReactNode {
  const holes = board?.holeOrders ?? []
  const winners = board?.winnerOrders ?? []
  const pending = holes.filter((o) => o.status === 1).length + winners.filter((o) => o.status === 1).length
  type Line = { key: string; at: string; status: number; node: ReactNode; cancel?: () => void; result: ReactNode }
  const lines: Line[] = [
    ...holes.map((o) => ({
      key: `h${o.id}`,
      at: o.appliedAt ?? o.createdAt,
      status: o.status,
      node: (
        <>
          <img className="pa-ava sm" src={avatarOf(o.playerId)} alt="" />
          <div>
            <b>{o.name}</b>
            <small>
              Set bài · {WISHES[o.wish]?.name}
              {o.named ? ` · ${o.named.map(cardName).join(' ')}` : ''}
            </small>
          </div>
          {o.named ? <span className="pa-mini-cards">{o.named.map((c) => <PlayingCard key={c} code={c} size="xs" />)}</span> : null}
        </>
      ),
      cancel: o.status === 1 ? () => onCancelHole(o.id) : undefined,
      result: o.status === 1 ? <span className="pa-st wait">chờ ván kế</span> : o.status === 2 ? <span className="pa-st ok">đã áp · ván {o.handId}</span> : <span className="pa-st off">huỷ</span>,
    })),
    ...winners.map((o) => ({
      key: `w${o.id}`,
      at: o.appliedAt ?? o.createdAt,
      status: o.status,
      node: (
        <>
          <img className="pa-ava sm" src={avatarOf(o.playerId)} alt="" />
          <div>
            <b>{o.name}</b>
            <small>Set thắng · ván #{o.gn}</small>
          </div>
        </>
      ),
      cancel: o.status === 1 ? () => onCancelWinner(o.id) : undefined,
      result:
        o.status === 1 ? <span className="pa-st wait">chờ đóng ván</span> : o.status === 3 ? <span className="pa-st off">huỷ</span> : o.reached ? <span className="pa-st ok">đạt</span> : <span className="pa-st bad" title={o.reason ?? ''}>không đạt</span>,
    })),
  ].sort((a, b) => (a.status === 1) !== (b.status === 1) ? (a.status === 1 ? -1 : 1) : Date.parse(b.at) - Date.parse(a.at))
  return (
    <section className="pa-card pa-lever">
      <Title kicker="Lệnh" aside={pending > 0 ? <span className="pa-pill accent">{pending} đang chờ</span> : <span className="pa-pill">không lệnh chờ</span>}>Lệnh can thiệp</Title>
      {lines.length === 0 ? <p className="pa-empty">Chưa có lệnh nào.</p> : null}
      <ul className="pa-orders">
        {lines.slice(0, 14).map((l) => (
          <li key={l.key} className={l.status === 1 ? 'pending' : ''}>
            {l.status === 1 ? <span className="pa-stripes" /> : null}
            {l.node}
            <span className="pa-order-end">
              {l.result}
              <small>{timeText(l.at)}</small>
              {l.cancel ? <button type="button" className="pa-tool" disabled={busy} onClick={l.cancel}>Huỷ</button> : null}
            </span>
          </li>
        ))}
      </ul>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The business day
// ---------------------------------------------------------------------------------------------------------------------------------

function SeriesChart({ day }: { day: PokerAofDay }): ReactNode {
  const [ref, width] = useWidth(640)
  const [hover, setHover] = useState<number | null>(null)
  const height = 220
  const pad = { l: 56, r: 12, t: 14, b: 26 }
  const series = day.series
  let rake = 0
  let people = 0
  let bots = 0
  const points = series.map((s) => {
    rake += s.rake
    people += s.peopleNet
    bots += s.botsNet
    return { at: Date.parse(s.at), rake, people, bots, hands: s.hands }
  })
  const start = Date.parse(day.since)
  const end = Math.max(Date.parse(day.now), points.length ? points[points.length - 1].at + 600000 : start + 3600000)
  const values = points.flatMap((p) => [p.rake, p.people, p.bots]).concat([0])
  const lo = Math.min(...values)
  const hi = Math.max(...values, 1)
  const x = (t: number): number => pad.l + ((t - start) / Math.max(1, end - start)) * (width - pad.l - pad.r)
  const y = (v: number): number => pad.t + (1 - (v - lo) / Math.max(1, hi - lo)) * (height - pad.t - pad.b)
  const path = (key: 'rake' | 'people' | 'bots'): string => points.map((p, i) => `${i === 0 ? 'M' : 'L'}${x(p.at + 600000).toFixed(1)},${y(p[key]).toFixed(1)}`).join(' ')
  const rakeArea = points.length ? `${path('rake')} L${x(points[points.length - 1].at + 600000).toFixed(1)},${y(0).toFixed(1)} L${x(points[0].at + 600000).toFixed(1)},${y(0).toFixed(1)} Z` : ''
  const ticks = [lo, (lo + hi) / 2, hi]
  const hours: number[] = []
  for (let t = start; t <= end; t += 3 * 3600000) hours.push(t)
  const shown = hover !== null ? points[hover] : points[points.length - 1]
  return (
    <div className="pa-chart" ref={ref}>
      {points.length === 0 ? (
        <p className="pa-empty">Hôm nay chưa có ván nào.</p>
      ) : (
        <>
          <svg
            width={width}
            height={height}
            viewBox={`0 0 ${width} ${height}`}
            role="img"
            aria-label="Phế và lãi lỗ cộng dồn trong ngày"
            onMouseLeave={() => setHover(null)}
            onMouseMove={(e) => {
              const box = (e.currentTarget as SVGSVGElement).getBoundingClientRect()
              const t = start + ((e.clientX - box.left - pad.l) / Math.max(1, width - pad.l - pad.r)) * (end - start)
              let best = 0
              points.forEach((p, i) => { if (Math.abs(p.at - t) < Math.abs(points[best].at - t)) best = i })
              setHover(best)
            }}
          >
            {ticks.map((v) => (
              <g key={v}>
                <line className="pa-grid-line" x1={pad.l} x2={width - pad.r} y1={y(v)} y2={y(v)} />
                <text className="pa-axis" x={pad.l - 6} y={y(v) + 4} textAnchor="end">{compact(v)}</text>
              </g>
            ))}
            {hours.map((t) => (
              <text key={t} className="pa-axis" x={x(t)} y={height - 6} textAnchor="middle">{timeText(new Date(t).toISOString()).slice(0, 5)}</text>
            ))}
            <line className="pa-zero" x1={pad.l} x2={width - pad.r} y1={y(0)} y2={y(0)} />
            <path className="pa-area rake" d={rakeArea} />
            <path className="pa-line rake" d={path('rake')} />
            <path className="pa-line people" d={path('people')} />
            <path className="pa-line bots" d={path('bots')} />
            {shown ? (
              <g>
                <line className="pa-hover" x1={x(shown.at + 600000)} x2={x(shown.at + 600000)} y1={pad.t} y2={height - pad.b} />
                <circle className="pa-dot rake" cx={x(shown.at + 600000)} cy={y(shown.rake)} r={4} />
                <circle className="pa-dot people" cx={x(shown.at + 600000)} cy={y(shown.people)} r={4} />
                <circle className="pa-dot bots" cx={x(shown.at + 600000)} cy={y(shown.bots)} r={4} />
              </g>
            ) : null}
          </svg>
          {shown ? (
            <div className="pa-legend">
              <span className="muted">tới {timeText(new Date(shown.at + 600000).toISOString()).slice(0, 5)}</span>
              <span><i className="rake" />Phế <b>{compact(shown.rake)}</b></span>
              <span><i className="people" />Người <b className={tone(shown.people)}>{compact(shown.people)}</b></span>
              <span><i className="bots" />Bot <b className={tone(shown.bots)}>{compact(shown.bots)}</b></span>
            </div>
          ) : null}
        </>
      )}
    </div>
  )
}

function DayPanel({ day }: { day: PokerAofDay | null }): ReactNode {
  const [tab, setTab] = useState<'people' | 'bots'>('people')
  if (!day) return null
  const players = day.players.filter((p) => (tab === 'bots' ? p.machine : !p.machine))
  return (
    <section className="pa-card pa-day">
      <Title kicker={`Ngày nghiệp vụ · từ ${timeText(day.since).slice(0, 5)}`}>Hôm nay</Title>
      <div className="pa-kpis">
        <div className="pa-kpi-lead gold"><span>Phế — nhà thu</span><b><Money value={day.rake} /></b><small>{day.hands} ván · {day.showdowns} lần so bài</small></div>
        <div><span>Người chơi ±</span><b className={tone(day.peopleNet)}><Money value={day.peopleNet} signedValue /></b><small>{day.withPeople} ván có người</small></div>
        <div><span>Bot ±</span><b className={tone(day.botsNet)}><Money value={day.botsNet} signedValue /></b><small>tiền bot là tiền ví bot thật</small></div>
        <div>
          <span>Ván bị chỉnh</span>
          <b>{day.steered}</b>
          <small>{Object.entries(day.levers).map(([k, n]) => `${LEVERS[Number(k)] ?? k} ${n}`).join(' · ') || 'chưa có'}</small>
        </div>
      </div>
      <div className="pa-day-grid">
        <SeriesChart day={day} />
        <div className="pa-levels">
          <h3 className="pa-h3">Theo mức bàn</h3>
          {day.levels.length === 0 ? <p className="pa-empty">—</p> : null}
          {day.levels.map((l) => (
            <div key={`${l.level}-${l.capacity}`} className="pa-levelrow">
              <LevelBadge level={l.level} small />
              <div>
                <b>{compact(l.bigBlind / 2)}/{compact(l.bigBlind)} · {l.capacity} ghế</b>
                <small>{l.hands} ván{l.steered ? ` · ${l.steered} chỉnh` : ''}</small>
              </div>
              <span className="pa-levelnums">
                <b className="gold">{compact(l.rake)}</b>
                <small className={tone(l.peopleNet)}>người {compact(l.peopleNet)}</small>
              </span>
            </div>
          ))}
        </div>
      </div>
      <div className="pa-ptitle sub">
        <h3 className="pa-h3">Người chơi hôm nay</h3>
        <div className="pa-tabs">
          <button type="button" className={tab === 'people' ? 'on' : ''} onClick={() => setTab('people')}>Người <small>{day.players.filter((p) => !p.machine).length}</small></button>
          <button type="button" className={tab === 'bots' ? 'on' : ''} onClick={() => setTab('bots')}>Bot <small>{day.players.filter((p) => p.machine).length}</small></button>
        </div>
      </div>
      <div className="pa-tablewrap">
        <table className="pa-grid">
          <thead>
            <tr><th>Người chơi</th><th className="num">Ván</th><th className="num">Thắng</th><th className="num">Tất tay</th><th className="num">Phế đã trả</th><th className="num">±</th></tr>
          </thead>
          <tbody>
            {players.length === 0 ? <tr><td colSpan={6} className="pa-empty-row">Chưa có ai.</td></tr> : null}
            {players.map((p) => (
              <tr key={p.playerId}>
                <td>
                  <div className="pa-who">
                    <img className="pa-ava sm" src={avatarOf(p.playerId)} alt="" />
                    <div><b><Tag label={p.label} machine={p.machine} /> {p.name}</b><small>#{p.playerId} · {p.username}</small></div>
                  </div>
                </td>
                <td className="num">{p.hands}</td>
                <td className="num">{p.won} <small>({p.hands ? Math.round((p.won / p.hands) * 100) : 0}%)</small></td>
                <td className="num">{p.allIns}</td>
                <td className="num">{fmt(p.rake)}</td>
                <td className={`num pa-net ${tone(p.net)}`}>{signed(p.net)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The history: the last sixty hands, each opened again as its table
// ---------------------------------------------------------------------------------------------------------------------------------

function HistoryPanel({ hands, onOpen }: { hands: PokerAofHand[]; onOpen: (hand: PokerAofHand) => void }): ReactNode {
  const [filter, setFilter] = useState<'all' | 'steered' | 'showdown' | 'people'>('all')
  const [search, setSearch] = useState('')
  const shown = hands.filter((h) => {
    if (filter === 'steered' && !h.steered) return false
    if (filter === 'showdown' && !h.showdown) return false
    if (filter === 'people' && h.seats.every((s) => s.machine)) return false
    if (search.trim() !== '') {
      const q = search.trim().toLowerCase()
      return String(h.gn).includes(q) || h.seats.some((s) => s.name.toLowerCase().includes(q) || String(s.playerId) === q)
    }
    return true
  })
  const counts = { all: hands.length, steered: hands.filter((h) => h.steered).length, showdown: hands.filter((h) => h.showdown).length, people: hands.filter((h) => h.seats.some((s) => !s.machine)).length }
  return (
    <section className="pa-card">
      <Title
        kicker="60 ván gần nhất"
        aside={
          <>
            <div className="pa-tabs">
              {(['all', 'steered', 'showdown', 'people'] as const).map((f) => (
                <button key={f} type="button" className={filter === f ? 'on' : ''} onClick={() => setFilter(f)}>
                  {{ all: 'Tất cả', steered: 'Bị chỉnh', showdown: 'So bài', people: 'Có người' }[f]} <small>{counts[f]}</small>
                </button>
              ))}
            </div>
            <input className="input pa-search" placeholder="Tìm tên, id, số ván" value={search} onChange={(e) => setSearch(e.target.value)} />
          </>
        }
      >
        Lịch sử ván
      </Title>
      <div className="pa-history">
        {shown.length === 0 ? <p className="pa-empty">Không có ván nào.</p> : null}
        {shown.map((h) => {
          const board = h.board ?? []
          return (
            <button key={h.id} type="button" className={`pa-hrow${h.steered ? ' steered' : ''}`} onClick={() => onOpen(h)}>
              <span className="pa-hrow-id">
                <b>#{h.gn}</b>
                <small>{timeText(h.closedAt ?? h.openedAt)}</small>
                <small>{compact(h.smallBlind)}/{compact(h.bigBlind)}</small>
              </span>
              <span className="pa-hrow-board">
                {h.showdown && board.length === 5 ? board.map((c, i) => <PlayingCard key={i} code={c} size="xs" />) : <em>không so bài</em>}
              </span>
              <span className="pa-hrow-seats">
                {h.seats.map((s) => {
                  const won = s.net !== null && s.net + s.committed > 0
                  return (
                    <span key={s.seat} className={`pa-hseat${won ? ' won' : ''}${s.action >= 2 ? ' folded' : ''}`}>
                      <img className="pa-ava xs" src={avatarOf(s.playerId)} alt="" />
                      <span className="pa-hseat-name"><Tag label={s.label} machine={s.machine} /> {s.name}</span>
                      <span className="pa-hseat-cards">{s.hole.map((c) => <PlayingCard key={c} code={c} size="xs" dim={s.action >= 2} />)}</span>
                      <span className="pa-hseat-act">{ACTIONS[s.action] || '—'}</span>
                      <b className={`pa-net ${tone(s.net ?? 0)}`}>{s.net === null ? '—' : signed(s.net)}</b>
                    </span>
                  )
                })}
              </span>
              <span className="pa-hrow-end">
                <small>phế {fmt(h.rake ?? 0)}</small>
                {h.levers.map((l) => <span key={l.lever} className={`pa-st ${l.reached ? 'gold' : 'bad'}`}>{LEVERS[l.lever]}</span>)}
              </span>
            </button>
          )
        })}
      </div>
    </section>
  )
}

function HandDrawer({ hand, onClose }: { hand: PokerAofHand; onClose: () => void }): ReactNode {
  useEffect(() => {
    const key = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', key)
    return () => window.removeEventListener('keydown', key)
  }, [onClose])
  const capacity = Math.max(2, ...hand.seats.map((s) => s.seat)) > 2 ? 4 : 2
  return (
    <div className="pa-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${hand.gn}`} onClick={onClose}>
      <div className="pa-drawer-body" onClick={(e) => e.stopPropagation()}>
        <header>
          <div>
            <span className="pa-kicker">Bàn #{hand.tableId} · {timeText(hand.openedAt)} → {timeText(hand.closedAt)}</span>
            <h2>Ván #{hand.gn}</h2>
          </div>
          <button type="button" className="pa-close" onClick={onClose} aria-label="Đóng">✕</button>
        </header>
        <Felt capacity={capacity} table={null} hand={hand} serverNow={Date.now()} big />
        <div className="pa-drawer-grid">
          {hand.seats.map((s) => (
            <div key={s.seat} className="pa-drawer-seat">
              <img className="pa-ava sm" src={avatarOf(s.playerId)} alt="" />
              <div>
                <b><Tag label={s.label} machine={s.machine} /> {s.name}</b>
                <small>Ghế {s.seat} · vào ván {fmt(s.chips)} · đặt {fmt(s.committed)} · {ACTIONS[s.action] || 'không hành động'}</small>
                <small>Khả năng thắng lúc chia {percent(s.oddsDeal)}{s.oddsShow !== null ? ` · lúc lật ${percent(s.oddsShow)}` : ''}</small>
              </div>
              <b className={`pa-net ${tone(s.net ?? 0)}`}>{s.net === null ? '—' : signed(s.net)}</b>
            </div>
          ))}
        </div>
        <p className="pa-hint">
          Phế {fmt(hand.rake ?? 0)} · {hand.showdown ? 'so bài' : 'thắng vì mọi người bỏ'}
          {hand.levers.length > 0 ? ` · cần gạt: ${hand.levers.map((l) => `${LEVERS[l.lever]}${l.reached ? '' : ' (không đạt)'}`).join(', ')}` : ' · không cần gạt nào'}
        </p>
      </div>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page
// ---------------------------------------------------------------------------------------------------------------------------------

export default function PokerAof({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<PokerAofBoard | null>(null)
  const [day, setDay] = useState<PokerAofDay | null>(null)
  const [failed, setFailed] = useState(false)
  const [reload, setReload] = useState(0)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [tab, setTab] = useState<TableTab | null>(null)
  const [levelFilter, setLevelFilter] = useState<number | null>(null)
  const [holePlayer, setHolePlayer] = useState('')
  const [opened, setOpened] = useState<PokerAofHand | null>(null)
  const [now, setNow] = useState(() => Date.now())
  const [lastOk, setLastOk] = useState(0)
  const skew = useRef(0)
  const toastId = useRef(0)
  const setHandPanel = useRef<HTMLElement | null>(null)

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const sent = Date.now()
      const result = await api.getPokerAofTable()
      if (!live) return
      if (result.ok) {
        skew.current = Date.parse(result.value.now) - (sent + Date.now()) / 2
        setBoard(result.value)
        setFailed(false)
        setLastOk(Date.now())
      } else if (result.status === 401) onExpired()
      else setFailed(true)
    }
    void load()
    const timer = window.setInterval(() => void load(), POLL_MS)
    return () => {
      live = false
      window.clearInterval(timer)
    }
  }, [onExpired, reload])

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const result = await api.getPokerAofDay()
      if (!live) return
      if (result.ok) setDay(result.value)
      else if (result.status === 401) onExpired()
    }
    void load()
    const timer = window.setInterval(() => void load(), DAY_POLL_MS)
    return () => {
      live = false
      window.clearInterval(timer)
    }
  }, [onExpired, reload])

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(timer)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4600)
  }

  function refused(error: string, status: number): void {
    if (status === 401) onExpired()
    else if (error === 'disabled') toast('err', 'Cần gạt chỉ chạy khi đăng ký đóng.')
    else if (error === 'player') toast('err', 'Không có người chơi này (hoặc đã bỏ bài, không ở ván).')
    else if (error === 'hand') toast('err', 'Ván đã qua lượt hành động.')
    else if (error === 'out_of_bounds') toast('err', 'Giá trị ngoài giới hạn cho phép.')
    else if (error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không thực hiện được.')
  }

  async function run<T>(call: Promise<api.Result<T>>, done: string): Promise<boolean> {
    setBusy(true)
    const result = await call
    setBusy(false)
    if (result.ok) {
      toast('ok', done)
      setReload((x) => x + 1)
      return true
    }
    refused(result.error, result.status)
    return false
  }

  const serverNow = now + skew.current
  const tables = useMemo(() => board?.tables ?? [], [board])
  const pendingWinners = useMemo(() => new Map((board?.winnerOrders ?? []).filter((o) => o.status === 1).map((o) => [o.handId, o])), [board])
  const pendingHoles = useMemo(() => new Map((board?.holeOrders ?? []).filter((o) => o.status === 1).map((o) => [o.playerId, o])), [board])
  const withPeople = tables.filter((t) => t.seats.some((s) => !s.machine))
  const live = tables.filter((t) => t.hand && t.hand.status < 3)
  const shownTab: TableTab = tab ?? (live.length > 0 ? 'live' : withPeople.length > 0 ? 'people' : 'all')
  const levels = [...new Set(tables.map((t) => t.level))].sort((a, b) => a - b)
  const visible = (shownTab === 'live' ? live : shownTab === 'people' ? withPeople : tables.filter((t) => t.seats.length > 0 || t.hand)).filter(
    (t) => levelFilter === null || t.level === levelFilter,
  )
  const people = tables.flatMap((t) => t.seats.filter((s) => !s.machine).map((s) => ({ playerId: s.playerId, name: s.name, label: s.label })))
  const seatedPeople = people.length
  const seatedBots = tables.reduce((n, t) => n + t.seats.filter((s) => s.machine).length, 0)
  const stale = lastOk > 0 && now - lastOk > 8000

  return (
    <div className="pa">
      <div className="pa-head">
        <div>
          <span className="pa-kicker">Chỉnh cầu · gid {GID}</span>
          <h1 className="pa-title">
            <img src={`${ART}cards/39.png`} alt="" className="pa-title-card a" />
            <img src={`${ART}cards/0.png`} alt="" className="pa-title-card b" />
            Poker AOF
            <span className="pa-title-sub">All-in or Fold</span>
          </h1>
        </div>
        <div className="pa-head-aside">
          <span className={`pa-live${stale || failed ? ' stale' : ''}`}><i />{stale || failed ? 'Mất kết nối — đang thử lại' : 'Trực tiếp'}</span>
          <span className={`pa-pill ${board?.open ? 'ok' : 'bad'}`}>Công tắc {board?.open ? 'mở' : 'đóng'}</span>
          <span className="pa-pill" title="Chỉnh ở mục Auto thua">Auto thua {board?.autoLosePercent ?? 0}%</span>
          <span className={`pa-pill ${board?.bots?.enabled ? 'ok' : ''}`}>Bot {board?.bots?.enabled ? 'bật' : 'tắt'}</span>
        </div>
      </div>

      {/* The hero: the room's background, the day in big numbers. */}
      <section className="pa-hero">
        <div className="pa-hero-glow" />
        <div className="pa-hero-kpis">
          <div><span>Bàn đang chơi</span><b>{live.length}</b><small>{tables.length} bàn mở</small></div>
          <div><span>Người đang ngồi</span><b>{seatedPeople}</b><small>{withPeople.length} bàn có người</small></div>
          <div><span>Bot đang ngồi</span><b>{seatedBots}</b><small>{board?.bots?.enabled ? SKILLS[board.bots.skill] : 'đang tắt'}</small></div>
          <div className="gold"><span>Phế hôm nay</span><b><Money value={day?.rake ?? board?.day?.rake ?? 0} /></b><small>{day?.hands ?? board?.day?.hands ?? 0} ván</small></div>
          <div><span>Người ±</span><b className={tone(day?.peopleNet ?? 0)}><Money value={day?.peopleNet ?? board?.day?.peopleNet ?? 0} signedValue /></b><small>hôm nay</small></div>
          <div><span>Ván bị chỉnh</span><b>{day?.steered ?? board?.day?.steered ?? 0}</b><small>{pendingWinners.size + pendingHoles.size} lệnh đang chờ</small></div>
        </div>
      </section>

      <div className="pa-main">
        <div className="pa-tables-col">
          <div className="pa-toolbar">
            <div className="pa-tabs">
              <button type="button" className={shownTab === 'live' ? 'on' : ''} onClick={() => setTab('live')}>Đang chơi <small>{live.length}</small></button>
              <button type="button" className={shownTab === 'people' ? 'on' : ''} onClick={() => setTab('people')}>Có người <small>{withPeople.length}</small></button>
              <button type="button" className={shownTab === 'all' ? 'on' : ''} onClick={() => setTab('all')}>Tất cả <small>{tables.filter((t) => t.seats.length > 0 || t.hand).length}</small></button>
            </div>
            <div className="pa-levelfilter">
              <button type="button" className={levelFilter === null ? 'on' : ''} onClick={() => setLevelFilter(null)}>Mọi mức</button>
              {levels.map((l) => (
                <button key={l} type="button" className={levelFilter === l ? 'on' : ''} onClick={() => setLevelFilter(levelFilter === l ? null : l)} title={`Mức ${l}`}>
                  <LevelBadge level={l} small />
                </button>
              ))}
            </div>
          </div>
          {visible.length === 0 ? (
            <div className="pa-card pa-emptystage">
              <div className="pa-empty-levels">{[1, 3, 5, 8].map((l) => <LevelBadge key={l} level={l} small />)}</div>
              <b>{shownTab === 'live' ? 'Chưa bàn nào đang chơi' : 'Chưa có bàn nào ở đây'}</b>
              <span>Bàn có người ngồi sẽ hiện ở đây, mọi lá bài lật ngửa cho admin.</span>
            </div>
          ) : null}
          <div className="pa-tables">
            {visible.map((t) => (
              <TableCard
                key={t.id}
                table={t}
                serverNow={serverNow}
                pendingWinner={t.hand ? pendingWinners.get(t.hand.id) : undefined}
                pendingHoles={pendingHoles}
                busy={busy}
                onWinner={(hand, seat) => void run(api.setPokerAofWinner(hand.id, seat.playerId, null), `Đã đặt ${seat.name} thắng ván #${hand.gn} — áp lúc đóng ván.`)}
                onPick={(seat) => {
                  setHolePlayer(String(seat.playerId))
                  setHandPanel.current?.scrollIntoView({ behavior: 'smooth', block: 'center' })
                }}
              />
            ))}
          </div>
        </div>
        <aside className="pa-dock">
          <SetHandPanel
            people={people}
            player={holePlayer}
            setPlayer={setHolePlayer}
            busy={busy}
            panelRef={(el) => { setHandPanel.current = el }}
            onSubmit={(playerId, wish, named, note) => run(api.setPokerAofHole(playerId, wish, named, note), 'Đã đặt — áp ở ván kế tiếp của người này.')}
          />
          <OrdersPanel
            board={board}
            busy={busy}
            onCancelHole={(id) => void run(api.cancelPokerAofHole(id), 'Đã huỷ lệnh.')}
            onCancelWinner={(id) => void run(api.cancelPokerAofWinner(id), 'Đã huỷ lệnh.')}
          />
          <BiasPanel board={board} busy={busy} onSave={(p, r) => void run(api.setPokerAofBias(p, r[0], r[1], r[2], r[3]), 'Đã lưu bias.')} />
          <BotsPanel board={board} busy={busy} onSave={(b) => void run(api.setPokerAofBots(b), 'Đã lưu cài đặt bot.')} />
        </aside>
      </div>

      <DayPanel day={day} />
      <HistoryPanel hands={board?.history ?? []} onOpen={setOpened} />
      {opened ? <HandDrawer hand={opened} onClose={() => setOpened(null)} /> : null}

      <div className="pa-toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={`pa-toast ${t.kind}`}>{t.text}</div>
        ))}
      </div>
    </div>
  )
}
