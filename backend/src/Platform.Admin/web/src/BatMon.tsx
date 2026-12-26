import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { KeyboardEvent as ReactKeyboardEvent, ReactNode } from 'react'
import * as api from './api'
import './batmon.css'

// Chỉnh cầu — Bát Môn 601 (the gen-B portals' eight gates on four wheels; docs/cong/go88/HOP-DONG-BAT-MON.md). The round running is a bagua:
// eight directions are the gates, in the client's order from the top, four rings are the wheels, so a cell is one of the game's 32 — its X2 cells
// lit once the bets close, a ball per ring (the board never gives either before the close: V752). A direction pressed sets the ring being chosen.
// Beside it each gate's money, real and shown by the guests (what the game host told the board: V975, V987), and what the house keeps
// if the gate comes once; the set result laid at the next close under the X2 cells it draws first (§8.3), between no X2 cell under a ball and
// every one (worked out by the server: BatMonResultAdmin); the jackpot and its pop on a gate; the last rounds, a round by its number, the real
// bettors and the guests. Auto-lose itself is on the Auto thua page. Art: public/batmon (SOURCES.md).
const GID = 601
const ART = '/batmon/'
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 40
const LIST_SHOWN = 12
const WHEELS = 4
// The ask function's own guard (V752): an ask needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300
// The balls: the first stops this long after the close, each next one a little later; a round met later than this shows them at rest.
const SPIN_MS = 2600
const SPIN_STEP_MS = 1000

// The gates as the client names its bet entries (T058/DefineEightGate.ts:43-52, the same in both clients: eid = 100 + gate), by their colour.
const GATES: ReadonlyArray<string> = ['Vàng', 'Lục', 'Ngọc', 'Lam', 'Đỏ', 'Hồng', 'Tím', 'Xám']
const WHEEL_NAMES: ReadonlyArray<string> = ['Bánh 1', 'Bánh 2', 'Bánh 3', 'Bánh 4']
const STEPS: ReadonlyArray<string> = ['Đặt cược', 'Quay', 'Trả thưởng']
const LEVERS: Record<number, string> = { 1: 'Chỉnh cầu', 2: 'Auto thua' }
const ASKS: Record<number, string> = { 1: 'Chờ đóng cược', 2: 'Đã nổ', 3: 'Đã huỷ' }
const STATUSES: Record<number, string> = { 1: 'Đang nhận cược', 2: 'Đã khoá cược', 3: 'Đã trả thưởng', 4: 'Đã hoàn tiền', 5: 'Đang hoàn tiền' }
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
// The bagua's figures round the rim, clockwise from the top (Ly, Khôn, Đoài, Càn, Khảm, Cấn, Chấn, Tốn), each its three lines from the inside
// out, whole (1) or broken (0). Ornament.
const TRIGRAMS: ReadonlyArray<ReadonlyArray<0 | 1>> = [
  [1, 0, 1], [0, 0, 0], [1, 1, 0], [1, 1, 1], [0, 1, 0], [0, 0, 1], [1, 0, 0], [0, 1, 1],
]

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = api.BatMonTable
type Round = NonNullable<Table['round']>
type Bettor = Table['bettors'][number]
type Choice = ReadonlyArray<number | null>
const NOTHING_CHOSEN: Choice = [null, null, null, null]

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function signed(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n))
}

/** A compact amount of money on the table: 1,2tr · 340k · 2,1 tỷ. */
function short(a: number): string {
  const fmt = (v: number, digits: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: digits })
  if (a >= 1e9) return `${fmt(a / 1e9, 2)} tỷ`
  if (a >= 1e6) return `${fmt(a / 1e6, a >= 1e8 ? 0 : 1)}tr`
  if (a >= 1e3) return `${fmt(a / 1e3, 0)}k`
  return `${a}`
}

function shortSigned(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + short(Math.abs(n))
}

function netClass(n: number): string {
  return n > 0 ? 'bq-up' : n < 0 ? 'bq-down' : 'bq-dim'
}

function gateName(gate: number): string {
  return GATES[gate] ?? `${gate}`
}

/** Four wheels on one gate: the jackpot's pattern, which only a pop lays (the set result refuses it). */
function isJackpotPattern(gates: readonly number[]): boolean {
  return gates.length === WHEELS && gates.every((g) => g === gates[0])
}

/** The four chosen gates, or null while a wheel has none. */
function fullOf(chosen: Choice): number[] | null {
  return chosen.every((g) => g !== null) ? (chosen as number[]) : null
}

/** Where the round stands at `now` (the database's clock): betting up to the close, the wheels up to the settlement, the payout up to the end. */
function phaseOf(round: Round, now: number): { index: number; to: number; waiting: boolean; voided: boolean } {
  const times = [round.opensAt, round.closesAt, round.settlesAt, round.endsAt].map((t) => Date.parse(t))
  if (round.status === 4 || round.status === 5) {
    return { index: 1, to: times[1], waiting: false, voided: true }
  }
  let index = times.findIndex((t, i) => i > 0 && now < t) - 1
  if (index < 0) index = now < times[0] ? 0 : 3
  if (round.status === 1 && index > 0) index = 0
  if (round.status === 2 && index > 1) index = 1
  if (index >= 3) return { index: 2, to: times[3], waiting: true, voided: false }
  return { index, to: times[index + 1], waiting: false, voided: false }
}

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

/** Runs `work` now, every `ms`, and as the tab comes back; nothing while it is hidden. */
function usePoll(work: () => Promise<void>, ms: number): void {
  useEffect(() => {
    const run = (): void => {
      if (!document.hidden) void work()
    }
    run()
    const h = window.setInterval(run, ms)
    document.addEventListener('visibilitychange', run)
    return () => {
      window.clearInterval(h)
      document.removeEventListener('visibilitychange', run)
    }
  }, [work, ms])
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

/** A gate's gem, its name beside it when asked; ringed in gold when it stood on its X2 cell. */
function Gem({ gate, named, x2 }: { gate: number; named?: boolean; x2?: boolean }): ReactNode {
  return (
    <span className={`bq-gem g${gate}${x2 ? ' x2' : ''}`}>
      <img src={`${ART}gem-${gate}.png`} alt={named ? '' : gateName(gate)} width={24} height={24} draggable={false} />
      {named ? <b>{gateName(gate)}</b> : null}
    </span>
  )
}

/** Four wheels, one under the other's name: the gate each stopped on, and under it the gate its X2 cell was on. */
function Wheels({ gates, bonus, hits }: { gates: readonly number[]; bonus?: readonly number[]; hits?: readonly number[] }): ReactNode {
  return (
    <span className="bq-four">
      {gates.map((g, w) => (
        <span key={w} className="bq-four-one">
          <Gem gate={g} x2={hits?.includes(w)} />
          {bonus ? <small className={hits?.includes(w) ? 'hit' : ''}><i className={`g${bonus[w]}`} />X2</small> : null}
        </span>
      ))}
    </span>
  )
}

function Tags({ lever, jackpot }: { lever: number | null; jackpot: boolean }): ReactNode {
  return (
    <>
      {lever ? <small className="bq-lever">{LEVERS[lever] ?? lever}</small> : null}
      {jackpot ? <small className="bq-jp">Nổ hũ</small> : null}
    </>
  )
}

function RoundMoney({ round }: { round: Round }): ReactNode {
  return (
    <span className="bq-money-line">
      {round.houseNet !== undefined ? <span className={netClass(round.houseNet)}>Nhà cái {signed(round.houseNet)}</span> : null}
      {round.staked !== undefined ? <span className="bq-soft">thu {money(round.staked)} · trả {money(round.paid ?? 0)}</span> : null}
    </span>
  )
}

/** The real bettors: a row each on a wide page, a card each on a phone. */
function Bettors({ rows }: { rows: ReadonlyArray<Bettor> }): ReactNode {
  if (rows.length === 0) return <p className="bq-empty">Chưa có người cược thật trong ván này.</p>
  return (
    <ul className="bq-list bq-bettors">
      {rows.map((b) => (
        <li key={b.id}>
          <div className="bq-who">
            <b>{b.name}</b> <span className={`bq-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
            <small>{b.username}{b.ip ? ` · ${b.ip}` : ''}</small>
          </div>
          <div className="bq-bets">{b.gates.map((g) => <span key={g.gate}><Gem gate={g.gate} /> {short(g.stake)}</span>)}</div>
          <dl className="bq-nums">
            <div><dt>Cược</dt><dd>{money(b.stake)}</dd></div>
            <div><dt>Trả</dt><dd>{b.returned === null ? '—' : money(b.returned)}</dd></div>
            <div><dt>Số dư</dt><dd>{money(b.balance)}</dd></div>
            <div><dt>Lãi/lỗ đời</dt><dd className={netClass(b.pnl)}>{signed(b.pnl)}</dd></div>
          </dl>
        </li>
      ))}
    </ul>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The bagua: 32 cells, a ball a ring, the countdown in the middle
// ---------------------------------------------------------------------------------------------------------------------------------

// In a 200 × 200 box: ring 0 (Bánh 1) outermost; the hub inside, the rim outside.
const RIM = 83.5
const RING = 14
const HUB = 28
const outerOf = (wheel: number): number => RIM - wheel * RING
const middleOf = (wheel: number): number => outerOf(wheel) - (RING - 1) / 2

function at(radius: number, degrees: number): string {
  const a = ((degrees - 90) * Math.PI) / 180
  return `${(100 + radius * Math.cos(a)).toFixed(2)} ${(100 + radius * Math.sin(a)).toFixed(2)}`
}

/** A piece of a ring round gate `gate`: from `inner` to `outer`, `gap` degrees short of its neighbours on each side. */
function sector(gate: number, inner: number, outer: number, gap: number): string {
  const from = gate * 45 - 22.5 + gap
  const to = gate * 45 + 22.5 - gap
  return `M${at(outer, from)}A${outer} ${outer} 0 0 1 ${at(outer, to)}L${at(inner, to)}A${inner} ${inner} 0 0 0 ${at(inner, from)}Z`
}

/** Turned forward from `current` by whole turns and on to `gate`: a ball never runs backwards. */
function landOn(current: number, gate: number, turns: number): number {
  return current + turns * 360 + ((gate * 45 - (current % 360) + 360) % 360)
}

function Bagua({
  round,
  clock,
  left,
  phase,
  chosen,
  active,
  busyGates,
  jackpot,
  onPick,
  onLanded,
}: {
  round: Round | null
  clock: number
  left: number | null
  phase: ReturnType<typeof phaseOf> | null
  chosen: Choice
  active: number
  busyGates: ReadonlySet<number>
  jackpot: number | null
  onPick: (gate: number) => void
  onLanded: (counter: number) => void
}): ReactNode {
  const reduced = useReducedMotion()
  const [angles, setAngles] = useState<readonly number[]>([0, 0, 0, 0])
  const [moving, setMoving] = useState(false)
  const [landed, setLanded] = useState<number | null>(null)
  const spun = useRef<number | null>(null)
  const clockRef = useRef(clock)
  clockRef.current = clock

  const counter = round?.counter ?? null
  const gates = round?.gates ?? null
  const gatesKey = gates?.join(',') ?? null
  const closesAt = round?.closesAt ?? null

  // The round's gates come with its close: each ball runs from where it rests on to its gate, ring after ring. Met late, or asked for less
  // motion, they are simply there.
  useEffect(() => {
    if (counter === null || gatesKey === null || closesAt === null || spun.current === counter) return
    spun.current = counter
    const four = gatesKey.split(',').map(Number)
    const whole = SPIN_MS + SPIN_STEP_MS * (WHEELS - 1)
    const still = reduced || clockRef.current - Date.parse(closesAt) > whole
    setMoving(!still)
    setAngles((a) => a.map((angle, w) => landOn(angle, four[w], still ? 0 : 3 + w)))
    const h = window.setTimeout(() => {
      setMoving(false)
      setLanded(counter)
      onLanded(counter)
    }, still ? 0 : whole + 120)
    return () => {
      window.clearTimeout(h)
      // Left in the middle of a run (another page): the next look starts from the end.
      spun.current = null
    }
  }, [counter, gatesKey, closesAt, reduced, onLanded])

  const shown = gates !== null
  const down = shown && landed === counter
  const bonus = round?.bonusGates
  const hits = round?.hits ?? []
  const popped = down && Boolean(round?.jackpot)
  const span = round ? Date.parse(round.closesAt) - Date.parse(round.opensAt) : 1
  const share = round?.status === 1 ? Math.min(1, Math.max(0, (Date.parse(round.closesAt) - clock) / span)) : 0
  const R = 97.5

  const press = (gate: number) => (e: ReactKeyboardEvent): void => {
    if (e.key === 'Enter' || e.key === ' ') {
      e.preventDefault()
      onPick(gate)
    }
  }

  return (
    <div className={`bq-bagua${moving ? ' moving' : ''}${popped ? ' popped' : ''}`}>
      <svg viewBox="0 0 200 200" className="bq-cells">
        <circle className="bq-time-track" cx="100" cy="100" r={R} />
        <circle className="bq-time" cx="100" cy="100" r={R} pathLength={1} strokeDasharray="1" strokeDashoffset={1 - share} transform="rotate(-90 100 100)" />
        {GATES.map((name, gate) => (
          <g key={name} className={`bq-dir g${gate}${busyGates.has(gate) ? ' has' : ''}${down && gates?.includes(gate) ? ' won' : ''}`}>
            <path className="bq-rim" d={sector(gate, 84.5, 94, 0.8)} />
            {Array.from({ length: WHEELS }, (_, w) => (
              <path
                key={w}
                className={`bq-cell${bonus?.[w] === gate ? ' x2' : ''}${hits.includes(w) && bonus?.[w] === gate && down ? ' hit' : ''}${down && gates?.[w] === gate ? ' on' : ''}${w === active ? ' aim' : ''}`}
                d={sector(gate, outerOf(w) - (RING - 1), outerOf(w), 1 + w * 0.4)}
              />
            ))}
          </g>
        ))}
        {bonus?.map((gate, w) => {
          const [x, y] = at(middleOf(w), gate * 45).split(' ')
          return <text key={w} className="bq-x2-text" x={x} y={y} dy="2.4" textAnchor="middle">X2</text>
        })}
        {chosen.map((gate, w) => {
          if (gate === null) return null
          const [x, y] = at(middleOf(w), gate * 45 + 11).split(' ')
          return <circle key={w} className={`bq-pin g${gate}`} cx={x} cy={y} r="3.6" />
        })}
        {GATES.map((name, gate) => (
          <path
            key={name}
            className={`bq-press g${gate}`}
            d={sector(gate, HUB, 96, 0.4)}
            role="button"
            tabIndex={0}
            aria-label={`${WHEEL_NAMES[active]}: ${name}`}
            aria-pressed={chosen[active] === gate}
            onClick={() => onPick(gate)}
            onKeyDown={press(gate)}
          />
        ))}
      </svg>

      <div className="bq-trigrams" aria-hidden="true">
        {TRIGRAMS.map((lines, gate) => (
          <span key={gate} className={`g${gate}`} style={{ transform: `rotate(${gate * 45}deg)` }}>
            <b>{lines.map((whole, i) => <i key={i} className={whole ? '' : 'broken'} />)}</b>
          </span>
        ))}
      </div>

      {shown
        ? gates.map((gate, w) => (
            <span
              key={w}
              className="bq-orbit"
              style={{
                width: `${middleOf(w)}%`,
                height: `${middleOf(w)}%`,
                transform: `translate(-50%, -50%) rotate(${angles[w]}deg)`,
                transitionDuration: moving ? `${SPIN_MS + SPIN_STEP_MS * w}ms` : '0ms',
              }}
            >
              <img className={`bq-ball${down && hits.includes(w) ? ' x2' : ''}`} src={`${ART}gem-${gate}.png`} alt="" style={{ width: `${(12.5 / (2 * middleOf(w))) * 100}%` }} draggable={false} />
            </span>
          ))
        : null}

      <div className={`bq-hub${left !== null && left <= 5 && phase?.index === 0 ? ' hot' : ''}`}>
        <svg viewBox="0 0 100 100" className="bq-taiji" aria-hidden="true">
          <circle cx="50" cy="50" r="48" className="yang" />
          <path d="M50 2a48 48 0 0 1 0 96a24 24 0 0 1 0 -48a24 24 0 0 0 0 -48Z" className="yin" />
          <circle cx="50" cy="26" r="7" className="yin" />
          <circle cx="50" cy="74" r="7" className="yang" />
        </svg>
        <span className="bq-hub-text" aria-live="off">
          {phase?.voided ? <b className="word">Hoàn</b> : left !== null ? <><b>{left}</b><small>giây</small></> : <b className="word">—</b>}
        </span>
      </div>

      {popped ? (
        <div className="bq-pop-show" aria-live="polite">
          <img className="bq-burst" src={`${ART}burst.webp`} alt="" />
          <span className="bq-dragon" aria-hidden="true"><img src={`${ART}dragon.webp`} alt="" /></span>
          <span className="bq-pop-text">
            <img src={`${ART}jackpot.webp`} alt="Nổ hũ" />
            {jackpot !== null ? <b>{money(jackpot)}</b> : null}
          </span>
        </div>
      ) : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// A past round, opened from the history or by its number
// ---------------------------------------------------------------------------------------------------------------------------------

function RoundDrawer({ looked, onClose }: { looked: Table; onClose: () => void }): ReactNode {
  const closeRef = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    const before = document.activeElement instanceof HTMLElement ? document.activeElement : null
    closeRef.current?.focus()
    const k = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', k)
    return () => {
      window.removeEventListener('keydown', k)
      before?.focus()
    }
  }, [onClose])

  const round = looked.round
  if (!round) return null
  const voided = round.status === 4 || round.status === 5
  return (
    <div className="bq-drawer-back" role="presentation" onClick={onClose}>
      <aside className="bq-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${round.counter}`} onClick={(e) => e.stopPropagation()}>
        <header>
          <div>
            <h3>Ván #{round.counter}</h3>
            <span className="bq-dim">{STATUSES[round.status] ?? round.status} · mở {new Date(round.opensAt).toLocaleTimeString('vi-VN')}</span>
          </div>
          <button ref={closeRef} type="button" className="btn sm" onClick={onClose}>Đóng</button>
        </header>
        <div className="bq-drawer-result">
          {voided ? <b>Ván hoàn tiền</b> : round.gates ? <Wheels gates={round.gates} bonus={round.bonusGates} hits={round.hits} /> : <span className="bq-dim">Kết quả chỉ hiện khi ván đã khoá cược.</span>}
          <Tags lever={round.lever} jackpot={round.jackpot} />
        </div>
        {round.gates && !voided ? <RoundMoney round={round} /> : null}
        {looked.gates.length > 0 ? (
          <div className="bq-bets big">{looked.gates.map((g) => <span key={g.gate}><Gem gate={g.gate} named /> {money(g.stake)} · {g.players} người</span>)}</div>
        ) : null}
        <h4>Người cược thật</h4>
        <Bettors rows={looked.bettors} />
      </aside>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page
// ---------------------------------------------------------------------------------------------------------------------------------

export default function BatMon({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [stale, setStale] = useState(false)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [chosen, setChosen] = useState<Choice>(NOTHING_CHOSEN)
  const [active, setActive] = useState(0)
  const [preview, setPreview] = useState<api.BatMonPreview | null>(null)
  const [note, setNote] = useState('')
  const [popGate, setPopGate] = useState<number | null>(null)
  const [popNote, setPopNote] = useState('')
  const [lookup, setLookup] = useState('')
  const [looked, setLooked] = useState<Table | null>(null)
  const [allRounds, setAllRounds] = useState(false)
  const [landed, setLanded] = useState<number | null>(null)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const picked = useRef(false)

  const readTable = useCallback(async (): Promise<void> => {
    const asked = Date.now()
    const r = await api.getBatMonTable(GID).catch(() => null)
    if (r === null) {
      setStale(true)
    } else if (r.ok) {
      // The database's clock, as the countdowns run on it: its now, half the round trip later.
      setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
      setTable(r.value)
      setStale(false)
      if (!picked.current && r.value.pending) setChosen([...r.value.pending.gates])
      picked.current = true
    } else if (r.status === 401) {
      onExpired()
    } else {
      setStale(true)
    }
  }, [onExpired])
  usePoll(readTable, POLL_MS)

  useEffect(() => {
    const h = window.setInterval(() => {
      if (!document.hidden) setNow(Date.now())
    }, TICK_MS)
    return () => window.clearInterval(h)
  }, [])

  const full = fullOf(chosen)
  const settable = full !== null && !isJackpotPattern(full)
  const chosenCount = chosen.filter((g) => g !== null).length

  // What the chosen gates would do, asked again whenever they, the round or the money on the table change.
  const moneyKey = useMemo(
    () => JSON.stringify([table?.round?.counter, table?.round?.status, table?.gates.map((g) => g.stake)]),
    [table],
  )
  useEffect(() => {
    const four = fullOf(chosen)
    if (four === null || isJackpotPattern(four)) {
      setPreview(null)
      return
    }
    let alive = true
    void api.previewBatMon(GID, four).then((r) => {
      if (!alive) return
      if (r.ok) setPreview(r.value)
      else if (r.status === 401) onExpired()
    })
    return () => { alive = false }
  }, [chosen, moneyKey, onExpired])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  const clock = now + offset
  const round = table?.round ?? null
  const phase = round ? phaseOf(round, clock) : null
  const left = phase && !phase.waiting && !phase.voided ? Math.max(0, Math.ceil((phase.to - clock) / 1000)) : null
  const open = round?.status === 1 && clock < Date.parse(round.closesAt)
  const askable = round?.status === 1 && clock < Date.parse(round.closesAt) - LAST_MS
  const real = useMemo(() => new Map((table?.gates ?? []).map((g) => [g.gate, g])), [table])
  const shown = useMemo(() => new Map((table?.virtual?.gates ?? []).map((g) => [g.gate, g])), [table])
  const shownStake = (table?.virtual?.gates ?? []).reduce((s, g) => s + g.stake, 0)
  const busyGates = useMemo(() => new Set((table?.gates ?? []).filter((g) => g.stake > 0).map((g) => g.gate)), [table])
  const stake = (table?.gates ?? []).reduce((s, g) => s + g.stake, 0)
  const pending = table?.pending ?? null
  const jackpot = table?.jackpot ?? null
  const history = table?.history ?? []
  // A round's result is written out once its balls are down.
  const down = round !== null && (landed === round.counter || phase?.voided === true)
  const popAmount = jackpot?.asks.find((a) => a.gn === round?.counter && a.status === 2)?.amount ?? null

  function pick(gate: number): void {
    const next = chosen.map((g, w) => (w === active ? (g === gate ? null : gate) : g))
    setChosen(next)
    // On to the next ring that has no gate yet; with none left it stays, to be changed again.
    const free = next.indexOf(null)
    if (next[active] !== null && free >= 0) setActive(free)
  }

  async function setCau(): Promise<void> {
    if (!settable || full === null) return
    setBusy(true)
    const r = await api.setBatMonResult(GID, full, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt ${full.map(gateName).join(' · ')} — áp lúc chốt cược ${open ? `ván #${round?.counter}` : 'ván kế'}.`); setNote(''); void readTable() }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearBatMonResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ kết quả chờ.'); void readTable() }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function askPop(gate: number): Promise<void> {
    setBusy(true)
    const r = await api.askBatMonJackpot(GID, gate, popNote.trim() === '' ? null : popNote.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Hũ Bát Môn đang tắt (Jackpot:Games:601:Enabled), hoặc đăng ký đang mở.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.counter ?? '—'}`
    const name = gateName(gate)
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ cửa ${name} ở ${at}: lúc đóng cược, có người cược ${name} thì 4 bánh dừng ở ${name}, hũ chia cho người cược ${name} theo tiền cược.`)
      setPopNote('')
      setPopGate(null)
      void readTable()
      return
    }
    switch (r.value.reason) {
      case 'forced':
        toast('err', `${at} đã có kết quả đặt: huỷ kết quả chờ trước nếu muốn nổ hũ.`)
        break
      case 'standing':
        toast('info', `${at} đã có lệnh nổ.`)
        break
      case 'closed':
        toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.')
        break
      case 'no_pool':
        toast('err', 'Bát Môn chưa có hũ.')
        break
      default:
        toast('err', 'Không hẹn nổ được.')
    }
  }

  async function lookRound(counter: number): Promise<void> {
    if (!Number.isSafeInteger(counter) || counter < 1) {
      toast('err', 'Nhập số ván (từ 1).')
      return
    }
    const r = await api.getBatMonTable(GID, counter)
    if (r.ok) {
      if (r.value.round === null) toast('info', `Không có ván #${counter}.`)
      setLooked(r.value.round === null ? null : r.value)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không đọc được ván.')
  }
  const closeLooked = useCallback(() => setLooked(null), [])

  const verdict = (r: Round | null): ReactNode => {
    if (!r) return <span className="bq-soft">Chưa có ván.</span>
    if (phase?.voided) return <b>Ván hoàn tiền</b>
    if (!r.gates) return <span className="bq-soft">Kết quả và ô X2 chỉ hiện khi ván đã khoá cược.</span>
    if (!down) return <span className="bq-soft">Bốn bánh đang quay…</span>
    return (
      <>
        <Wheels gates={r.gates} bonus={r.bonusGates} hits={r.hits} />
        <RoundMoney round={r} />
        <Tags lever={r.lever} jackpot={r.jackpot} />
      </>
    )
  }

  const forecast = full !== null && !settable ? (
    <span className="bq-down">4 bánh cùng một cửa là mẫu nổ hũ: chỉ lệnh nổ hũ ra được.</span>
  ) : preview ? (
    <>
      <span className="bq-range">
        <span>Nhà cái</span>
        <b className={netClass(preview.leastHouseNet)}>{signed(preview.leastHouseNet)}</b>
        {preview.mostHouseNet !== preview.leastHouseNet ? <><span>đến</span><b className={netClass(preview.mostHouseNet)}>{signed(preview.mostHouseNet)}</b></> : null}
      </span>
      <span className="bq-dim">
        trả {money(preview.leastReturned)}{preview.mostReturned !== preview.leastReturned ? ` – ${money(preview.mostReturned)}` : ''} / thu {money(preview.staked)} · mức sau là khi mọi bánh trúng ô X2
      </span>
      {preview.houseNet !== null ? (
        <span className="bq-dim">với ô X2 của ván: nhà cái <b className={netClass(preview.houseNet)}>{signed(preview.houseNet)}</b></span>
      ) : null}
    </>
  ) : <span className="bq-dim">Chọn một cửa cho mỗi bánh ({chosenCount}/4).</span>

  // Who would share a pop on the gate picked, as the table stands: the real players' part is what leaves the house.
  const popReal = popGate === null ? 0 : (real.get(popGate)?.stake ?? 0)
  const popShown = popGate === null ? 0 : (shown.get(popGate)?.stake ?? 0)

  return (
    <div className="bq-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Bát Môn</h1>
          <p className="page-sub reveal d1">Bốn vành là bốn bánh, tám hướng là tám cửa. Auto thua đặt ở trang Auto thua.</p>
        </div>
        <div className="page-actions reveal d2">
          {stale ? <span className="bq-stale" role="status">Mất kết nối, đang thử lại</span> : null}
          <span className="bq-gn"><small>Phiên</small>#{round?.counter ?? '—'}</span>
        </div>
      </div>

      <div className="bq-top">
        <section className="bq-stage reveal d2" aria-label="Bàn Bát Môn">
          <div className="bq-rail">
            {STEPS.map((name, i) => {
              const state = !phase ? '' : phase.voided ? (i < 1 ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
              return <span key={name} className={`bq-step ${state}`}>{name}</span>
            })}
            <span className="bq-totals">
              <span>Tiền thật <b>{money(stake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người thật</span>
              {table?.virtual ? <span>Tiền ảo <b>{short(shownStake)}</b> · {table.virtual.people} khách ảo</span> : null}
            </span>
          </div>

          <div className="bq-field">
            <div className="bq-centre">
              <Bagua
                round={round}
                clock={clock}
                left={left}
                phase={phase}
                chosen={chosen}
                active={active}
                busyGates={busyGates}
                jackpot={popAmount}
                onPick={pick}
                onLanded={setLanded}
              />
              <div className="bq-choose">
                <span className="bq-soft">Bấm một bánh rồi bấm một hướng trên vòng để đặt cửa cho bánh đó.</span>
                <div className="bq-slots" role="group" aria-label="Bánh đang đặt">
                  {WHEEL_NAMES.map((wheel, w) => (
                    <button
                      type="button"
                      key={wheel}
                      className={`bq-slot${w === active ? ' on' : ''}`}
                      aria-pressed={w === active}
                      onClick={() => setActive(w)}
                    >
                      <small>{wheel}</small>
                      {chosen[w] === null ? <span className="bq-none">chưa chọn</span> : <Gem gate={chosen[w] as number} named />}
                    </button>
                  ))}
                </div>
              </div>
            </div>
            {GATES.map((name, gate) => {
              const g = real.get(gate)
              const v = shown.get(gate)
              const balls = down ? (round?.gates ?? []).filter((x) => x === gate).length : 0
              const house = table?.houseIf?.[gate]
              return (
                <div key={name} className={`bq-gate at${gate} g${gate}${(g?.stake ?? 0) > 0 ? ' has' : ''}${balls > 0 ? ' won' : ''}`}>
                  <div className="bq-gate-head">
                    <Gem gate={gate} named />
                    {balls > 0 ? <em>{balls} bi</em> : null}
                  </div>
                  <strong>{(g?.stake ?? 0) > 0 && g ? money(g.stake) : '—'}</strong>
                  <span className="bq-soft">{g && g.players > 0 ? `${g.players} người thật` : 'chưa có người thật'}</span>
                  <span className="bq-soft">ảo {v && v.stake > 0 ? `${short(v.stake)} · ${v.people} khách` : '—'}</span>
                  {house !== undefined ? <span className="bq-house">Nhà cái <b className={netClass(house)}>{shortSigned(house)}</b></span> : null}
                </div>
              )
            })}
          </div>

          <div className="bq-verdict">{verdict(round)}</div>
          <p className="bq-soft bq-note">“Nhà cái” ở mỗi cửa: nhà giữ được bao nhiêu nếu một bi dừng ở cửa đó, ba bi kia vào cửa không ai cược, chưa tính X2.</p>
        </section>

        <div className="bq-side">
          <section className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt kết quả</h3><span className="sub">áp lúc chốt cược</span></div>
            {pending ? (
              <div className="bq-pending">
                <Wheels gates={pending.gates} />
                <div className="bq-pending-line">
                  <div><b>Đang chờ chốt cược</b><div className="bq-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div></div>
                  <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
                </div>
              </div>
            ) : null}
            <div className="bq-preview">{forecast}</div>
            <input className="input" aria-label="Ghi chú kết quả đặt" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <div className="bq-buttons">
              <button type="button" className="btn" disabled={busy || chosenCount === 0} onClick={() => { setChosen(NOTHING_CHOSEN); setActive(0) }}>Bỏ chọn</button>
              <button type="button" className="btn primary bq-go" disabled={busy || !settable} onClick={() => void setCau()}>
                {full === null ? `Chọn đủ 4 bánh (${chosenCount}/4)` : settable ? 'Đặt kết quả' : 'Không đặt được mẫu nổ'}
              </button>
            </div>
            <p className="bq-hint">Ô X2 vẫn rút ngẫu nhiên lúc chốt cược, nên phần nhà cái giữ nằm giữa hai mức trên.</p>
          </section>

          <section className="card card-pad reveal d3">
            <div className="card-head"><h3>Hũ Bát Môn</h3><span className="sub">nổ = 4 bi cùng một cửa</span></div>
            {jackpot ? (
              <>
                <div className="bq-pot"><b>{money(jackpot.amount)}</b><span className="bq-dim">mầm {short(jackpot.seed)} · góp {jackpot.contributionBps / 100}% tiền cược{jackpot.cap ? ` · trần ${short(jackpot.cap)}` : ''}</span></div>
                <div className="bq-pop" role="group" aria-label="Cửa nổ hũ">
                  {GATES.map((name, gate) => (
                    <button
                      type="button"
                      key={name}
                      className={`bq-pop-gate g${gate}${popGate === gate ? ' on' : ''}`}
                      aria-pressed={popGate === gate}
                      onClick={() => setPopGate(popGate === gate ? null : gate)}
                    >
                      <Gem gate={gate} />
                      <small>{name}</small>
                    </button>
                  ))}
                </div>
                {popGate !== null ? (
                  <div className="bq-pop-ask">
                    <span className="bq-dim">
                      {popReal + popShown === 0
                        ? `Chưa ai cược cửa ${gateName(popGate)}: lúc chốt cược vẫn vậy thì lệnh tự huỷ.`
                        : `Cửa ${gateName(popGate)}: người thật ${short(popReal)}, khách ảo ${short(popShown)}. Nổ lúc này thì người thật nhận khoảng ${money(Math.floor((jackpot.amount * popReal) / (popReal + popShown)))}.`}
                    </span>
                    <input className="input" aria-label="Ghi chú lệnh nổ" placeholder="Ghi chú lệnh nổ (không bắt buộc)" maxLength={NOTE_MAX} value={popNote} onChange={(e) => setPopNote(e.target.value)} />
                    <button type="button" className="btn danger" disabled={busy || !askable} onClick={() => void askPop(popGate)}>
                      {askable ? `Nổ hũ cửa ${gateName(popGate)} ở ván #${round?.counter}` : 'Chờ ván nhận cược'}
                    </button>
                  </div>
                ) : <p className="bq-hint">Chọn cửa để hẹn nổ ở ván đang nhận cược. Hũ không bao giờ tự nổ.</p>}
                <div className="bq-asks">
                  {jackpot.asks.map((a) => (
                    <div key={a.id} className={`bq-ask s${a.status}`}>
                      <Gem gate={a.gate} named />
                      <span>ván #{a.gn}</span>
                      <b>{ASKS[a.status] ?? a.status}</b>
                      {a.amount !== null ? <span>{money(a.amount)} · {a.realShares} người thật nhận {money(a.realPaid)}</span> : null}
                      <span className="bq-dim">{a.askedBy}{a.reason ? ` · ${a.reason}` : ''}{a.note ? ` · ${a.note}` : ''}</span>
                    </div>
                  ))}
                  {jackpot.asks.length === 0 ? <span className="bq-dim">Chưa có lệnh nổ.</span> : null}
                </div>
                <p className="bq-hint">Có kết quả đặt đang chờ thì kết quả đặt đi trước. Công tắc hũ (Jackpot:Games:601:Enabled) tắt thì lệnh bị từ chối.</p>
              </>
            ) : <span className="bq-dim">Bát Môn chưa có hũ.</span>}
          </section>
        </div>
      </div>

      <div className="bq-below">
        <section className="card card-pad reveal d3">
          <div className="card-head"><h3>Người thật trong ván ({table?.bettors.length ?? 0})</h3><span className="sub">{round ? `ván #${round.counter}` : '—'}</span></div>
          <Bettors rows={table?.bettors ?? []} />
        </section>

        <section className="card card-pad reveal d3">
          <div className="card-head"><h3>Đường cầu</h3><span className="sub">{Math.min(ROAD_SHOWN, history.length)} ván, mới nhất bên trái</span></div>
          <div className="bq-road">
            {history.slice(0, ROAD_SHOWN).map((h) => (
              <span key={h.counter} className={`bq-col${h.lever ? ' steered' : ''}${h.jackpot ? ' jp' : ''}`}>
                {h.gates.map((g, w) => <i key={w} className={`g${g}${h.hits.includes(w) ? ' x2' : ''}`} />)}
              </span>
            ))}
          </div>
          <p className="bq-hint">Mỗi cột một ván, bánh 1 ở trên. Bi viền vàng: trúng ô X2. Cột viền vàng: có cần gạt; viền đỏ: nổ hũ.</p>
          <form className="bq-lookup" onSubmit={(e) => { e.preventDefault(); void lookRound(Number.parseInt(lookup.trim(), 10)) }}>
            <input className="input" inputMode="numeric" aria-label="Số ván" placeholder="Tra ván số…" value={lookup} onChange={(e) => setLookup(e.target.value)} />
            <button type="submit" className="btn">Xem</button>
          </form>
          <ul className="bq-list bq-rounds">
            {history.slice(0, allRounds ? history.length : LIST_SHOWN).map((h) => (
              <li key={h.counter}>
                <button type="button" onClick={() => void lookRound(h.counter)} aria-label={`Xem ván #${h.counter}`}>
                  <span className="bq-round-no">#{h.counter}<Tags lever={h.lever} jackpot={h.jackpot} /></span>
                  <Wheels gates={h.gates} bonus={h.bonusGates} hits={h.hits} />
                  <span className="bq-round-money">
                    <b className={netClass(h.stake - h.returned)}>{signed(h.stake - h.returned)}</b>
                    <small>{h.players} người · thu {short(h.stake)} · trả {short(h.returned)}</small>
                  </span>
                </button>
              </li>
            ))}
            {history.length === 0 ? <li className="bq-empty">Chưa có ván đã trả thưởng.</li> : null}
          </ul>
          {history.length > LIST_SHOWN ? (
            <button type="button" className="btn block" onClick={() => setAllRounds((x) => !x)}>{allRounds ? 'Thu gọn' : `Xem đủ ${history.length} ván`}</button>
          ) : null}
        </section>
      </div>

      {chosenCount > 0 ? (
        <div className="bq-bar" role="group" aria-label="Kết quả đang chọn">
          <span className="bq-bar-gems">{chosen.map((g, w) => (g === null ? <i key={w} className="bq-hole" /> : <Gem key={w} gate={g} />))}</span>
          <span className="bq-bar-net">
            {preview && settable ? <><b className={netClass(preview.leastHouseNet)}>{shortSigned(preview.leastHouseNet)}</b>{preview.mostHouseNet !== preview.leastHouseNet ? <b className={netClass(preview.mostHouseNet)}>{shortSigned(preview.mostHouseNet)}</b> : null}</> : <small>{full === null ? `${chosenCount}/4 bánh` : 'mẫu nổ hũ'}</small>}
          </span>
          <button type="button" className="btn primary" disabled={busy || !settable} onClick={() => void setCau()}>Đặt</button>
        </div>
      ) : null}

      {looked ? <RoundDrawer looked={looked} onClose={closeLooked} /> : null}
    </div>
  )
}
