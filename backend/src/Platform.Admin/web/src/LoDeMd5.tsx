import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import * as api from './api'
import { addDays, businessDay, KIND_NAMES, money, PRIZE_NAMES, short, signed, tiersOf } from './LoDeParts'
import './lodemd5.css'

// Lô Đề Siêu Tốc MD5 (gid 2303), the admin's page (docs/cong/go88/HOP-DONG-LO-DE.md §7.1): each stream's draw on sale in a ball cage that turns
// with its clock, its md5 and the sheet it is committed to; the money on 00 to 99 and what the house keeps if the special ends in each; the
// set result of the stream's NEXT draw; who bets; the day; the last draws. A sheet is drawn and committed to when its draw opens, so the draw
// on sale is only watched: a set waits for the next opening (V680). This game has no auto-lose. Pictures: public/lodemd5/SOURCES.md.
const GID = 2303
// As the other boards: the host allows 60 requests a minute from an address; the board every 2 s, the day every 15 s and on a paid draw.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
// The sale's last seconds, told apart on the stage.
const CLOSING_MS = 10000
const ART = '/lodemd5/'
const MEDALS = ['/lode/rank_1.png', '/lode/rank_2.png', '/lode/rank_3.png']
const NORTH = 1
const SPECIAL_DIGITS = 5
const FEWEST_DIGITS = 2
const NUMBERS = Array.from({ length: 100 }, (_, n) => String(n).padStart(2, '0'))
// How many digits each number of the sheet has, the special first.
const DIGITS = tiersOf(NORTH).flatMap((tier) => Array.from({ length: tier.count }, () => tier.digits))
const EMPTY_SHEET: ReadonlyArray<string> = DIGITS.map(() => '')

const SOURCE_NAMES: Record<number, string> = { 1: 'Máy quay', 2: 'Admin đặt' }
const SET_NAMES: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v))
}
function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
/** "20261226-0123" as the page tells it: #0123. */
function tail(drawKey: string | null | undefined): string {
  return drawKey ? `#${drawKey.slice(9)}` : '#—'
}
function timeText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })
}
/** What is left, "4:07". */
function leftText(ms: number): string {
  const s = Math.max(0, Math.ceil(ms / 1000))
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}
function onlyDigits(text: string, most: number): string {
  return text.replace(/[^0-9]/g, '').slice(0, most)
}
function randomDigits(count: number): string {
  // 250 is the largest multiple of ten in a byte: a digit each, equally likely.
  const out: string[] = []
  while (out.length < count) {
    for (const byte of crypto.getRandomValues(new Uint8Array(count * 2))) {
      if (byte < 250 && out.length < count) out.push(String(byte % 10))
    }
  }
  return out.join('')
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
    if (reduced || document.hidden || from === value) {
      shownRef.current = value
      setShown(value)
      return
    }
    const start = performance.now()
    let frame = 0
    const step = (t: number): void => {
      const p = clamp((t - start) / ms, 0, 1)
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

function Money({ value }: { value: number }): ReactNode {
  return <>{money(Math.round(useTween(value)))}</>
}

function Net({ value }: { value: number }): ReactNode {
  return <span className={`lmd-net ${netClass(value)}`}>{signed(Math.round(useTween(value)))}</span>
}

/** A text typed out letter by letter when it changes: the md5 of a draw as it opens. */
function Typed({ text }: { text: string }): ReactNode {
  const reduced = useReducedMotion()
  const [count, setCount] = useState(text.length)
  const seen = useRef(text)
  useEffect(() => {
    if (seen.current === text) return
    seen.current = text
    if (reduced || document.hidden) {
      setCount(text.length)
      return
    }
    setCount(0)
    const h = window.setInterval(() => {
      setCount((n) => {
        if (n + 1 >= text.length) window.clearInterval(h)
        return n + 1
      })
    }, 34)
    return () => {
      window.clearInterval(h)
      setCount(text.length)
    }
  }, [text, reduced])
  const typing = count < text.length
  return (
    <span className={`lmd-typed${typing ? ' typing' : ''}`} aria-label={text}>
      <span aria-hidden="true">{text.slice(0, count)}</span>
    </span>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="lmd-ptitle">
      <div>
        {kicker ? <span className="lmd-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="lmd-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

function Tabs<T extends string>({ value, options, onChange, label }: { value: T; options: ReadonlyArray<[T, ReactNode]>; onChange: (v: T) => void; label: string }): ReactNode {
  return (
    <div className="lmd-tabs" role="group" aria-label={label}>
      {options.map(([key, text]) => (
        <button key={key} type="button" aria-pressed={value === key} className={value === key ? 'on' : undefined} onClick={() => onChange(key)}>
          {text}
        </button>
      ))}
    </div>
  )
}

/** A number on balls, a digit each; a digit the machine will draw is an empty ball. */
function Balls({ digits, length, big }: { digits: string; length?: number; big?: boolean }): ReactNode {
  const all = (length ?? digits.length) || SPECIAL_DIGITS
  const padded = digits.padStart(all, ' ')
  return (
    <span className={`lmd-balls${big ? ' big' : ''}`} role="img" aria-label={digits || 'chưa có số'}>
      {[...padded].map((d, i) => (
        <i key={i} className={`${d === ' ' ? 'empty' : ''}${i >= all - 2 ? ' tail' : ''}`} style={vars({ '--i': i })}>
          {d === ' ' ? '?' : d}
        </i>
      ))}
    </span>
  )
}

function Source({ source }: { source: number | null | undefined }): ReactNode {
  return source ? <span className={`lmd-src s${source}`}>{SOURCE_NAMES[source] ?? source}</span> : null
}

function Who({ name, username, label, test }: { name: string; username: string; label: number | null; test: boolean }): ReactNode {
  const tag = LABELS[test ? 6 : (label ?? 1)] ?? LABELS[1]
  return (
    <div className="lmd-who">
      <span className="lmd-who-name">
        <b title={name}>{name}</b>
        <span className={`tag ${tag.cls}`}>{tag.name}</span>
      </span>
      <small>@{username}</small>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The ball cage: balls blown about inside a turning cage, faster as the draw closes; the ring around it is the time left
// ---------------------------------------------------------------------------------------------------------------------------------

type Phase = 'idle' | 'selling' | 'closing' | 'paying'

const CAGE_BALLS = 18
// Of the cage's radius.
const BALL_RADIUS = 0.135
const WIND: Record<Phase, number> = { idle: 0.25, selling: 0.8, closing: 1.7, paying: 2.3 }

function Cage({ phase, share, reduced, children }: { phase: Phase; share: number; reduced: boolean; children: ReactNode }): ReactNode {
  const balls = useRef<Array<HTMLElement | null>>([])
  const wind = useRef(WIND[phase])
  wind.current = WIND[phase]

  // A small simulation in the unit circle: gravity, a draught from below, a swirl, the wall, and balls that push each other apart. Only
  // each ball's transform is written, and no frame runs while the tab is hidden (requestAnimationFrame).
  useEffect(() => {
    const at = Array.from({ length: CAGE_BALLS }, (_, i) => {
      const angle = i * 2.4
      const r = 0.25 + 0.5 * ((i * 7) % CAGE_BALLS) / CAGE_BALLS
      return { x: Math.cos(angle) * r, y: Math.sin(angle) * r, vx: 0, vy: 0, turn: i * 40 }
    })
    const reach = 1 - BALL_RADIUS
    const draw = (): void => {
      at.forEach((b, i) => {
        const el = balls.current[i]
        // A ball is 2 × BALL_RADIUS wide where the cage is 2: a shift of one radius of the cage is 50 % / BALL_RADIUS of the ball.
        if (el) el.style.transform = `translate(${((b.x * 50) / BALL_RADIUS).toFixed(1)}%, ${((b.y * 50) / BALL_RADIUS).toFixed(1)}%) rotate(${b.turn.toFixed(0)}deg)`
      })
    }
    const move = (dt: number, power: number): void => {
      for (const b of at) {
        b.vy += 2.6 * dt
        if (b.y > 0.35) {
          b.vy -= (3.4 + Math.random() * 7) * power * dt
          b.vx += (Math.random() - 0.5) * 9 * power * dt
        }
        b.vx += -b.y * 1.3 * power * dt
        b.vy += b.x * 1.3 * power * dt
        const drag = Math.pow(0.55, dt)
        b.vx *= drag
        b.vy *= drag
        b.x += b.vx * dt
        b.y += b.vy * dt
        b.turn += b.vx * 160 * dt
      }
      for (let i = 0; i < at.length; i++) {
        for (let j = i + 1; j < at.length; j++) {
          const dx = at[j].x - at[i].x
          const dy = at[j].y - at[i].y
          const d = Math.hypot(dx, dy) || 0.001
          const overlap = 2 * BALL_RADIUS - d
          if (overlap <= 0) continue
          const nx = dx / d
          const ny = dy / d
          at[i].x -= (nx * overlap) / 2
          at[i].y -= (ny * overlap) / 2
          at[j].x += (nx * overlap) / 2
          at[j].y += (ny * overlap) / 2
          const along = (at[j].vx - at[i].vx) * nx + (at[j].vy - at[i].vy) * ny
          if (along < 0) {
            at[i].vx += along * nx * 0.9
            at[i].vy += along * ny * 0.9
            at[j].vx -= along * nx * 0.9
            at[j].vy -= along * ny * 0.9
          }
        }
      }
      for (const b of at) {
        const r = Math.hypot(b.x, b.y)
        if (r <= reach) continue
        const nx = b.x / r
        const ny = b.y / r
        b.x = nx * reach
        b.y = ny * reach
        const out = b.vx * nx + b.vy * ny
        if (out > 0) {
          b.vx -= 1.75 * out * nx
          b.vy -= 1.75 * out * ny
        }
      }
    }
    // Settled at the bottom to begin with; that is also how the still picture looks.
    for (let k = 0; k < 160; k++) move(0.02, 0)
    draw()
    if (reduced) return
    let frame = 0
    let last = performance.now()
    const step = (t: number): void => {
      move(clamp((t - last) / 1000, 0, 0.032), wind.current)
      last = t
      draw()
      frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [reduced])

  const R = 48.4
  const C = 2 * Math.PI * R
  return (
    <div className={`lmd-cage ${phase}`}>
      <svg className="lmd-ring" viewBox="0 0 100 100" aria-hidden="true">
        <circle className="track" cx="50" cy="50" r={R} />
        <circle className="left" cx="50" cy="50" r={R} strokeDasharray={C} strokeDashoffset={C * (1 - share)} transform="rotate(-90 50 50)" />
      </svg>
      <div className="lmd-globe" aria-hidden="true">
        {Array.from({ length: CAGE_BALLS }, (_, i) => (
          <i key={i} ref={(el) => { balls.current[i] = el }} className={`c${i % 6}`}>
            <b>{i % 10}</b>
          </i>
        ))}
        <svg className="lmd-wires" viewBox="0 0 100 100">
          <g>
            <circle cx="50" cy="50" r="49" />
            <ellipse cx="50" cy="50" rx="49" ry="17" />
            <ellipse cx="50" cy="50" rx="49" ry="34" />
            <ellipse cx="50" cy="50" rx="17" ry="49" />
            <ellipse cx="50" cy="50" rx="34" ry="49" />
          </g>
        </svg>
      </div>
      <div className="lmd-chute" aria-hidden="true" />
      <div className="lmd-clock">{children}</div>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The next draw's set result
// ---------------------------------------------------------------------------------------------------------------------------------

function SetPanel({
  streamName,
  next,
  serverNow,
  pending,
  ending,
  onEnding,
  sheet,
  onSheet,
  busy,
  onSet,
  onClear,
}: {
  streamName: string
  next: api.LoDeMd5Board['streams'][number]['next'] | null
  serverNow: number
  pending: api.LoDeMd5Pending | null
  ending: string
  onEnding: (digits: string) => void
  sheet: ReadonlyArray<string> | null
  onSheet: (sheet: ReadonlyArray<string> | null) => void
  busy: boolean
  onSet: (note: string) => void
  onClear: () => void
}): ReactNode {
  const [note, setNote] = useState('')
  // An empty number is the machine's; one begun and not finished is neither.
  const unfinished = sheet ? sheet.findIndex((number, i) => i > 0 && number.length !== 0 && number.length !== DIGITS[i]) : -1
  const ready = ending.length >= FEWEST_DIGITS && unfinished < 0
  const typed = sheet ? sheet.filter((number, i) => i > 0 && number !== '').length : 0
  const opensIn = next ? Date.parse(next.opensAt) - serverNow : 0

  return (
    <section className="lmd-card lmd-set reveal d1">
      <Title
        kicker={`Dòng ${streamName} · kỳ kế ${tail(next?.drawKey)}`}
        aside={next ? <span className="lmd-chip">{opensIn > 0 ? `Mở sau ${leftText(opensIn)}` : 'Sắp mở'}</span> : undefined}
      >
        Đặt kết quả kỳ kế
      </Title>

      {pending ? (
        <div className="lmd-pending">
          <div>
            <b>Lệnh đang chờ</b>
            <span>
              {pending.createdBy} · {timeText(pending.createdAt)} · {pending.numbers ? 'cả 27 số' : 'giải đặc biệt, máy quay các giải khác'}
              {pending.note ? ` · ${pending.note}` : ''}
            </span>
          </div>
          <Balls digits={pending.special} />
          <button type="button" className="btn" disabled={busy} onClick={onClear}>
            Huỷ lệnh
          </button>
          {pending.numbers ? <Sheet sheet={pending.numbers} /> : null}
        </div>
      ) : null}

      <form
        onSubmit={(e) => {
          e.preventDefault()
          if (ready && !busy) onSet(note.trim())
        }}
      >
        <label className="lmd-field" htmlFor="lmd-ending">
          Giải đặc biệt: gõ 2 số cuối, hoặc đủ 5 số
        </label>
        <div className="lmd-ending">
          <input
            id="lmd-ending"
            className="input num"
            inputMode="numeric"
            autoComplete="off"
            placeholder="68"
            value={ending}
            maxLength={SPECIAL_DIGITS}
            onChange={(e) => onEnding(onlyDigits(e.target.value, SPECIAL_DIGITS))}
          />
          <button type="button" className="btn lmd-random" onClick={() => onEnding(randomDigits(SPECIAL_DIGITS))} aria-label="Lấy năm số ngẫu nhiên" title="Lấy năm số ngẫu nhiên">
            <img src={`${ART}random.png`} alt="" />
          </button>
          <Balls key={ending} digits={ending} length={SPECIAL_DIGITS} />
        </div>
        <p className="lmd-hint">Ô có dấu ? do máy sinh. Các giải khác cũng do máy quay, trừ khi bạn chỉnh từng giải.</p>

        <button type="button" className="lmd-link" aria-expanded={sheet !== null} onClick={() => onSheet(sheet ? null : EMPTY_SHEET)}>
          {sheet ? 'Thôi chỉnh từng giải' : 'Chỉnh từng giải'}
        </button>
        {sheet ? (
          <div className="lmd-prizes">
            {tiersOf(NORTH).slice(1).map((tier) => {
              const from = tiersOf(NORTH).slice(0, tier.prize).reduce((sum, each) => sum + each.count, 0)
              return (
                <fieldset key={tier.prize} className={tier.count === 4 ? 'four' : undefined}>
                  <legend>{PRIZE_NAMES[tier.prize]}</legend>
                  {Array.from({ length: tier.count }, (_, k) => {
                    const at = from + k
                    return (
                      <input
                        key={at}
                        className={`input num${unfinished === at ? ' bad' : ''}`}
                        inputMode="numeric"
                        autoComplete="off"
                        aria-label={`${PRIZE_NAMES[tier.prize]}, số thứ ${k + 1}, ${tier.digits} chữ số`}
                        placeholder={'?'.repeat(tier.digits)}
                        value={sheet[at]}
                        maxLength={tier.digits}
                        onChange={(e) => onSheet(sheet.map((number, i) => (i === at ? onlyDigits(e.target.value, tier.digits) : number)))}
                      />
                    )
                  })}
                </fieldset>
              )
            })}
            <p className="lmd-hint">
              Đã gõ {typed}/26 số. Ô trống do máy sinh ngay lúc đặt.
              {unfinished > 0 ? <b className="lmd-bad"> Có số chưa đủ {DIGITS[unfinished]} chữ số.</b> : null}
            </p>
          </div>
        ) : null}

        <label className="lmd-field" htmlFor="lmd-note">
          Ghi chú (không bắt buộc)
        </label>
        <input id="lmd-note" className="input" value={note} maxLength={200} onChange={(e) => setNote(e.target.value)} />

        <div className="lmd-go">
          <button type="submit" className="btn primary" disabled={!ready || busy}>
            {pending ? 'Thay lệnh cho kỳ kế' : 'Đặt cho kỳ kế'}
          </button>
          <p>
            Kỳ đang bán đã quay và khoá bằng MD5 lúc mở, nên lệnh chỉ áp cho <b>kỳ kế chưa mở</b>. Game này không có auto thua.
          </p>
        </div>
      </form>
    </section>
  )
}

/** A sheet prize by prize, the special first. */
function Sheet({ sheet }: { sheet: ReadonlyArray<string> }): ReactNode {
  let at = 0
  return (
    <div className="lmd-sheet">
      {tiersOf(NORTH).map((tier) => {
        const numbers = sheet.slice(at, at + tier.count)
        at += tier.count
        return (
          <div key={tier.prize} className={tier.prize === 0 ? 'special' : undefined}>
            <span>{PRIZE_NAMES[tier.prize]}</span>
            <span className={`n${tier.count === 6 ? 3 : tier.count}`}>
              {numbers.map((number, i) => (
                <b key={i}>
                  {number.slice(0, -2)}
                  <em>{number.slice(-2)}</em>
                </b>
              ))}
            </span>
          </div>
        )
      })}
    </div>
  )
}

const SETS_SHOWN = 5

/** The newest set results of the three streams, and what came of each. */
function SetLog({ sets, onOpen }: { sets: ReadonlyArray<api.LoDeMd5Set>; onOpen: (stream: string, drawKey: string) => void }): ReactNode {
  const [all, setAll] = useState(false)
  return (
    <section className="lmd-card reveal d2">
      <Title kicker="Cả ba dòng">Lệnh đã đặt</Title>
      {sets.length === 0 ? <p className="lmd-empty">Chưa có lệnh nào.</p> : null}
      <ul className="lmd-log">
        {(all ? sets : sets.slice(0, SETS_SHOWN)).map((s) => {
          const key = s.drawKey
          return (
            <li key={s.id}>
              <Balls digits={s.special} />
              <span className={`lmd-state s${s.status}`}>{SET_NAMES[s.status] ?? s.status}</span>
              <div>
                <b>Dòng {s.stream} phút</b>
                {key ? (
                  <button type="button" className="lmd-link" onClick={() => onOpen(s.stream, key)}>
                    kỳ {tail(key)}
                  </button>
                ) : null}
                <span>
                  {s.whole ? 'cả 27 số' : 'giải đặc biệt'} · {s.createdBy} · {timeText(s.createdAt)}
                  {s.note ? ` · ${s.note}` : ''}
                  {s.reason ? ` · ${s.reason}` : ''}
                </span>
              </div>
            </li>
          )
        })}
      </ul>
      {sets.length > SETS_SHOWN ? (
        <button type="button" className="lmd-link" aria-expanded={all} onClick={() => setAll(!all)}>
          {all ? 'Thu gọn' : `Xem ${sets.length} lệnh gần nhất`}
        </button>
      ) : null}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The map of 00 to 99
// ---------------------------------------------------------------------------------------------------------------------------------

type MapMode = 'special' | 'lo'
type MapDraw = 'open' | 'next'

interface Cell {
  number: string
  staked: number
  pays: number
  /** What the house keeps of the đầu, đuôi and đề tickets if the special ends in it. */
  house: number
  lo: number
  loPays: number
}

function cellsOf(exposure: api.LoDeMd5Exposure | undefined): Cell[] {
  const known = new Map((exposure?.numbers ?? []).map((each) => [each.number, each]))
  return NUMBERS.map((number) => {
    const each = known.get(number)
    const pays = each?.paysIfSpecial ?? 0
    return { number, staked: each?.staked ?? 0, pays, house: (exposure?.specialCost ?? 0) - pays, lo: each?.loStaked ?? 0, loPays: each?.loPaysPerMatch ?? 0 }
  })
}

function NumberMap({
  open,
  next,
  nextKey,
  picked,
  onPick,
}: {
  open: api.LoDeMd5LiveDraw | null
  next: api.LoDeMd5LiveDraw | null
  nextKey: string | null
  picked: string | null
  onPick: (number: string) => void
}): ReactNode {
  const [which, setWhich] = useState<MapDraw>('open')
  const [mode, setMode] = useState<MapMode>('special')
  const [all, setAll] = useState(false)
  const draw = which === 'open' ? open : next
  const exposure = draw?.exposure
  const cells = useMemo(() => cellsOf(exposure), [exposure])
  const most = Math.max(1, ...cells.map((c) => (mode === 'special' ? Math.abs(c.house) : c.lo)))
  const bets = mode === 'special' ? (exposure?.specialCost ?? 0) > 0 : cells.some((c) => c.lo > 0)
  // The numbers that would cost the house most: what the admin looks for first.
  const worst = useMemo(
    () => [...cells].filter((c) => (mode === 'special' ? c.pays > 0 : c.lo > 0)).sort((a, b) => (mode === 'special' ? a.house - b.house : b.loPays - a.loPays)).slice(0, 6),
    [cells, mode],
  )
  const chosen = picked ? cells[Number(picked)] : null
  const sheetTail = draw?.sheet?.[0]?.slice(-2) ?? null

  return (
    <section className="lmd-card lmd-map reveal d1">
      <Title
        kicker={which === 'open' ? `Kỳ đang bán ${tail(open?.drawKey)} · chỉ xem` : `Kỳ kế ${tail(nextKey)} · vé nuôi số đã mua trước`}
        aside={
          <Tabs
            label="Kỳ"
            value={which}
            options={[
              ['open', <>Đang bán <small>{open?.tickets ?? 0}</small></>],
              ['next', <>Kỳ kế <small>{next?.tickets ?? 0}</small></>],
            ]}
            onChange={setWhich}
          />
        }
      >
        Tiền trên từng số
      </Title>
      <Tabs
        label="Loại cược"
        value={mode}
        options={[
          ['special', 'Đề · đầu · đuôi'],
          ['lo', 'Lô 2 số'],
        ]}
        onChange={setMode}
      />
      <p className="lmd-hint">
        {mode === 'special'
          ? 'Mỗi ô: nhà cái được hay mất bao nhiêu nếu giải đặc biệt về hai số cuối đó, tính trên vé đề, đầu và đuôi.'
          : 'Mỗi ô: tiền lô đặt vào số đó. Lô trả theo số lần về trong cả 27 giải, nên đặt giải đặc biệt chỉ thêm một lần về.'}{' '}
        Bấm một số để lấy làm hai số cuối cho kỳ kế.{sheetTail ? ' Viền vàng là số đã khoá của kỳ này.' : ''}
      </p>

      {worst.length > 0 ? (
        <div className="lmd-worst">
          <span>{mode === 'special' ? 'Nhà cái mất nhiều nhất nếu về' : 'Trả nhiều nhất mỗi lần về'}</span>
          {worst.map((c) => (
            <button key={c.number} type="button" className={picked === c.number ? 'on' : undefined} onClick={() => onPick(c.number)}>
              <b>{c.number}</b>
              {mode === 'special' ? <Net value={c.house} /> : <span className="num">{short(c.loPays)}</span>}
            </button>
          ))}
        </div>
      ) : null}

      <button type="button" className="btn lmd-map-more" aria-expanded={all} onClick={() => setAll(!all)}>
        {all ? 'Thu gọn bảng số' : 'Xem đủ 100 số'}
      </button>
      <div className={`lmd-heat${all ? ' all' : ''}${bets ? '' : ' quiet'}`}>
        {cells.map((c) => {
          const value = mode === 'special' ? c.house : c.lo
          const text = mode === 'special' ? (c.pays > 0 || c.staked > 0 ? `${value > 0 ? '+' : ''}${short(value)}` : '') : c.lo > 0 ? short(c.lo) : ''
          const cls = !bets ? 'flat' : mode === 'lo' ? (c.lo > 0 ? 'lo' : 'flat') : netClass(value)
          return (
            <button
              key={c.number}
              type="button"
              className={`${cls}${picked === c.number ? ' on' : ''}${sheetTail === c.number ? ' drawn' : ''}`}
              style={vars({ '--a': bets ? (0.12 + 0.55 * Math.sqrt(Math.abs(value) / most)).toFixed(3) : 0 })}
              onClick={() => onPick(c.number)}
              aria-label={
                mode === 'special'
                  ? `Số ${c.number}: đề đặt ${money(c.staked)}, nếu về nhà cái ${signed(c.house)}`
                  : `Số ${c.number}: lô đặt ${money(c.lo)}, mỗi lần về trả ${money(c.loPays)}`
              }
            >
              <b>{c.number}</b>
              <small>{text}</small>
            </button>
          )
        })}
      </div>

      {chosen ? (
        <div className="lmd-picked" aria-live="polite">
          <Balls digits={chosen.number} length={2} />
          <dl>
            <div><dt>Đề đặt</dt><dd>{money(chosen.staked)}</dd></div>
            <div><dt>Trả nếu về đặc biệt</dt><dd>{money(chosen.pays)}</dd></div>
            <div><dt>Nhà cái nếu về</dt><dd><Net value={chosen.house} /></dd></div>
            <div><dt>Lô đặt</dt><dd>{money(chosen.lo)}</dd></div>
            <div><dt>Lô trả mỗi lần về</dt><dd>{money(chosen.loPays)}</dd></div>
          </dl>
        </div>
      ) : null}

      <div className="lmd-split">
        <div>
          <h3>Vé theo loại cược</h3>
          <Bars rows={(exposure?.kinds ?? []).map((k) => ({ key: k.kind, name: KIND_NAMES[k.kind] ?? `Loại ${k.kind}`, tickets: k.tickets, cost: k.cost }))} empty="Kỳ này chưa có vé." />
        </div>
        <div>
          <h3>3 càng nặng nhất</h3>
          {exposure && exposure.triples.length > 0 ? (
            <ul className="lmd-triples">
              {exposure.triples.slice(0, 5).map((t) => (
                <li key={t.number}>
                  <b>{t.number}</b>
                  <span>đặt {short(t.staked)}</span>
                  <Net value={exposure.tripleCost - t.paysIfSpecial} />
                </li>
              ))}
            </ul>
          ) : (
            <p className="lmd-empty">Chưa có vé 3 càng.</p>
          )}
        </div>
      </div>
    </section>
  )
}

function Bars({ rows, empty }: { rows: ReadonlyArray<{ key: string | number; name: ReactNode; tickets: number; cost: number; net?: number }>; empty: string }): ReactNode {
  const most = Math.max(1, ...rows.map((r) => r.cost))
  if (rows.length === 0) return <p className="lmd-empty">{empty}</p>
  return (
    <ul className="lmd-bars">
      {rows.map((r) => (
        <li key={r.key}>
          <span className="n">{r.name}</span>
          <span className="m">{money(r.tickets)} vé · {short(r.cost)}</span>
          <span className="track"><i style={{ transform: `scaleX(${clamp(r.cost / most, 0.01, 1)})` }} /></span>
          {r.net !== undefined ? <span className={`lmd-net ${netClass(r.net)}`}>{signed(r.net)}</span> : null}
        </li>
      ))}
    </ul>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Who bets, who was paid
// ---------------------------------------------------------------------------------------------------------------------------------

interface BettorRow {
  player: api.LoDeMd5Player
  tickets: number
  cost: number
  returned: number | null
}

function rowsOf(draw: api.LoDeMd5Draw): BettorRow[] {
  const own = new Map<number, BettorRow>()
  for (const t of draw.rows) {
    const row = own.get(t.playerId) ?? { player: { id: t.playerId, name: t.name, username: t.username, label: t.label, test: t.test }, tickets: 0, cost: 0, returned: 0 }
    row.tickets += 1
    row.cost += t.cost
    row.returned = t.returned === null || row.returned === null ? null : row.returned + t.returned
    own.set(t.playerId, row)
  }
  return [...own.values()]
}

function Bettors({ rows, returnedName, empty, medals }: { rows: ReadonlyArray<BettorRow>; returnedName: string; empty: string; medals?: boolean }): ReactNode {
  if (rows.length === 0) return <p className="lmd-empty">{empty}</p>
  const net = (r: BettorRow): number => (r.returned ?? 0) - r.cost
  const sorted = [...rows].sort((a, b) => (medals ? net(b) - net(a) : b.cost - a.cost) || a.player.id - b.player.id)
  return (
    <table className="lmd-table">
      <thead>
        <tr>
          <th>Người chơi</th>
          <th className="num">Vé</th>
          <th className="num">Tiền cược</th>
          <th className="num">{returnedName}</th>
          <th className="num">Người chơi lãi / lỗ</th>
        </tr>
      </thead>
      <tbody>
        {sorted.map((r, i) => (
          <tr key={r.player.id}>
            <td className="who">
              <div>
                {medals && i < 3 && net(r) > 0 ? <img src={MEDALS[i]} alt={`Hạng ${i + 1}`} /> : null}
                <Who {...r.player} />
              </div>
            </td>
            <td className="num" data-label="Vé">{money(r.tickets)}</td>
            <td className="num" data-label="Tiền cược">{money(r.cost)}</td>
            <td className="num" data-label={returnedName}>{r.returned === null ? '—' : money(r.returned)}</td>
            <td className="num" data-label="Lãi / lỗ">{r.returned === null ? '—' : <Net value={net(r)} />}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// A draw, opened from the history
// ---------------------------------------------------------------------------------------------------------------------------------

function DrawDrawer({ stream, drawKey, onClose, onExpired }: { stream: string; drawKey: string; onClose: () => void; onExpired: () => void }): ReactNode {
  const [draw, setDraw] = useState<api.LoDeMd5Draw | null>(null)
  const [missing, setMissing] = useState(false)
  const closeRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    let alive = true
    void (async () => {
      const r = await api.getLoDeMd5Draw(GID, stream, drawKey)
      if (!alive) return
      if (r.ok) setDraw(r.value)
      else if (r.status === 401) onExpired()
      else setMissing(true)
    })()
    return () => {
      alive = false
    }
  }, [stream, drawKey, onExpired])

  useEffect(() => {
    const before = document.activeElement
    closeRef.current?.focus()
    const k = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', k)
    return () => {
      window.removeEventListener('keydown', k)
      if (before instanceof HTMLElement) before.focus()
    }
  }, [onClose])

  const paid = draw?.status === 3
  return (
    <div className="lmd-drawer-back" role="presentation" onClick={onClose}>
      <aside className="lmd-drawer" role="dialog" aria-modal="true" aria-label={`Kỳ ${drawKey}`} onClick={(e) => e.stopPropagation()}>
        <header>
          <div>
            <span className="lmd-kicker">Dòng {stream} phút</span>
            <h3>Kỳ {drawKey}</h3>
          </div>
          <Source source={draw?.source} />
          <button ref={closeRef} type="button" className="lmd-x" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {missing ? <p className="lmd-empty">Không đọc được kỳ này. Kỳ cũ có thể đã được dọn khỏi máy chủ.</p> : null}
        {!draw && !missing ? <div className="lmd-skeleton" aria-label="Đang tải" /> : null}
        {draw ? (
          <div className="lmd-drawer-body">
            <p className="lmd-hint">
              Mở {timeText(draw.opensAt)} · đóng {timeText(draw.closesAt)}
              {draw.settledAt ? ` · trả thưởng ${timeText(draw.settledAt)}` : ''}
              {draw.voidedAt ? ` · huỷ và hoàn vé ${timeText(draw.voidedAt)}` : ''}
            </p>
            {draw.set ? (
              <p className="lmd-chip wide">
                {draw.set.createdBy} đặt {draw.set.whole ? 'cả bảng' : `đặc biệt ${draw.set.special}`} lúc {timeText(draw.set.createdAt)}
                {draw.set.note ? ` · ${draw.set.note}` : ''}
              </p>
            ) : null}
            <div className="lmd-tiles two">
              <div><span>Vé</span><b>{money(draw.tickets)}</b></div>
              <div><span>Tiền cược</span><b>{money(draw.cost)}</b></div>
              <div><span>Tiền trả</span><b>{paid ? money(draw.returned) : '—'}</b></div>
              <div><span>Nhà cái</span><b>{paid ? <Net value={draw.cost - draw.returned} /> : '—'}</b></div>
            </div>
            {draw.sheet ? <Sheet sheet={draw.sheet} /> : <p className="lmd-empty">Kỳ này chưa quay số.</p>}
            {draw.md5 ? (
              <div className="lmd-commit">
                <span className="lmd-kicker">MD5 công bố lúc mở kỳ</span>
                <code>{draw.md5}</code>
                <span className="lmd-kicker">Chuỗi gốc</span>
                {draw.origin ? <code>{draw.origin}</code> : <p className="lmd-hint">Chỉ hiện sau khi kỳ trả thưởng.</p>}
              </div>
            ) : null}
            <h4>Vé của kỳ{draw.tickets > draw.rows.length ? ` · ${draw.rows.length} vé mới nhất` : ''}</h4>
            {draw.rows.length === 0 ? <p className="lmd-empty">Kỳ này không có vé.</p> : null}
            <ul className="lmd-tickets">
              {draw.rows.map((t) => (
                <li key={t.id}>
                  <Who name={t.name} username={t.username} label={t.label} test={t.test} />
                  <span className="m">
                    <b>{t.kindName ?? KIND_NAMES[t.kind] ?? t.kind}</b> {t.numbers.join(' ')}
                    <small>
                      {timeText(t.placedAt)} · cược {money(t.cost)}
                      {t.hits !== null ? ` · trúng ${t.hits}` : ''}
                    </small>
                  </span>
                  {t.returned === null ? <span className="lmd-net flat">chờ</span> : <Net value={t.returned - t.cost} />}
                </li>
              ))}
            </ul>
          </div>
        ) : null}
      </aside>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The day, or a span of days
// ---------------------------------------------------------------------------------------------------------------------------------

type Span = 'today' | 'week' | 'month'
const SPAN_DAYS: Record<Span, number> = { today: 0, week: 6, month: 29 }

function Statistics({ today, paidKey, onExpired }: { today: string; paidKey: string; onExpired: () => void }): ReactNode {
  const [span, setSpan] = useState<Span>('today')
  const [board, setBoard] = useState<{ span: Span; value: api.LoDeBoard } | null>(null)
  const [failed, setFailed] = useState(false)
  const from = addDays(today, -SPAN_DAYS[span])
  // Today is read again every 15 s and as a draw is paid; a week or a month is days of tickets: read once, when it is asked for.
  const fresh = span === 'today' ? paidKey : ''

  useEffect(() => {
    let alive = true
    async function read(): Promise<void> {
      const r = await api.getLoDeBoard(GID, from, today)
      if (!alive) return
      if (r.ok) {
        setBoard({ span, value: r.value })
        setFailed(false)
      } else if (r.status === 401) onExpired()
      else setFailed(true)
    }
    void read()
    const h = span === 'today' ? window.setInterval(() => void read(), DAY_POLL_MS) : 0
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [span, from, today, fresh, onExpired])

  const value = board?.span === span ? board.value : null
  const t = value?.totals
  const net = t ? t.cost - t.returned : 0
  return (
    <section className="lmd-card reveal d2">
      <Title
        kicker="Cả ba dòng 1, 3 và 5 phút"
        aside={<Tabs label="Khoảng ngày" value={span} options={[['today', 'Hôm nay'], ['week', '7 ngày'], ['month', '30 ngày']]} onChange={setSpan} />}
      >
        Thống kê
      </Title>
      {failed ? <p className="lmd-bad">Chưa đọc được thống kê. Trang sẽ thử lại.</p> : null}
      {t && value ? (
        <>
          <div className="lmd-tiles day">
            <div className="lead"><span>Nhà cái lãi / lỗ</span><b><Net value={net} /></b><small>{t.cost > 0 ? `${((net / t.cost) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}% tiền cược` : 'chưa có vé trả thưởng'}</small></div>
            <div><span>Tiền cược</span><b><Money value={t.cost} /></b></div>
            <div><span>Tiền trả</span><b><Money value={t.returned} /></b></div>
            <div><span>Vé · người chơi</span><b><Money value={t.tickets} /> · <Money value={t.players} /></b></div>
            <div><span>Kỳ đã trả thưởng</span><b><Money value={t.draws} /></b></div>
            <div><span>Vé đang chờ</span><b><Money value={t.waitingTickets} /></b><small>{money(t.waitingCost)}</small></div>
            <div><span>Vé huỷ, đã hoàn</span><b><Money value={t.voidedTickets} /></b><small>{money(t.voidedCost)}</small></div>
          </div>
          <div className="lmd-split">
            <div>
              <h3>Theo loại cược</h3>
              <Bars rows={value.kinds.map((k) => ({ key: k.betKind, name: k.name ?? KIND_NAMES[k.betKind] ?? k.betKind, tickets: k.tickets, cost: k.cost, net: k.cost - k.returned }))} empty="Chưa có vé nào đã trả thưởng." />
            </div>
            <div>
              <h3>Theo dòng</h3>
              <Bars rows={value.streams.filter((s) => s.tickets > 0).map((s) => ({ key: s.stream, name: `${s.stream} phút`, tickets: s.tickets, cost: s.cost, net: s.cost - s.returned }))} empty="Chưa có vé nào đã trả thưởng." />
            </div>
          </div>
          <h3>Người chơi, lãi nhiều nhất trước</h3>
          <Bettors
            medals
            returnedName="Tiền trả"
            empty="Chưa có người chơi trong khoảng này."
            rows={value.players.map((p) => ({ player: p, tickets: p.tickets, cost: p.cost, returned: p.returned }))}
          />
        </>
      ) : failed ? null : (
        <div className="lmd-skeleton" aria-label="Đang tải" />
      )}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page
// ---------------------------------------------------------------------------------------------------------------------------------

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }
type HistoryFilter = 'all' | 'bets' | 'set'

export default function LoDeMd5({ onExpired }: { onExpired: () => void }): ReactNode {
  const [stream, setStream] = useState('1')
  const [board, setBoard] = useState<{ history: string; value: api.LoDeMd5Board } | null>(null)
  const [refused, setRefused] = useState<string | null>(null)
  const [stale, setStale] = useState(false)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [now, setNow] = useState(() => Date.now())
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [ending, setEnding] = useState('')
  const [sheet, setSheet] = useState<ReadonlyArray<string> | null>(null)
  const [who, setWho] = useState<'now' | 'last'>('now')
  const [paid, setPaid] = useState<api.LoDeMd5Draw | null>(null)
  const [filter, setFilter] = useState<HistoryFilter>('all')
  const [drawer, setDrawer] = useState<{ stream: string; drawKey: string } | null>(null)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const reduced = useReducedMotion()

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      // A hidden tab asks nothing; it catches up as it is shown again.
      if (document.hidden) return
      const sent = Date.now()
      const r = await api.getLoDeMd5Board(GID, stream)
      if (!alive) return
      if (r.ok) {
        setBoard({ history: stream, value: r.value })
        setStale(false)
        setSkew(Date.parse(r.value.now) - (sent + Date.now()) / 2)
      } else if (r.status === 401) onExpired()
      else if (r.status === 403) setRefused('Trang này cần quyền Super Admin.')
      else if (r.status === 404) setRefused('Cổng này không mở Lô Đề Siêu Tốc MD5.')
      else setStale(true)
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    const shown = (): void => void tick()
    document.addEventListener('visibilitychange', shown)
    return () => {
      alive = false
      window.clearInterval(h)
      document.removeEventListener('visibilitychange', shown)
    }
  }, [stream, reload, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(h)
  }, [])

  const last = board?.value.last.find((d) => d.stream === stream) ?? null
  const lastKey = last?.drawKey ?? null
  // The draw just paid, read whole when its bettors are looked at.
  useEffect(() => {
    if (who !== 'last' || lastKey === null) return
    let alive = true
    void (async () => {
      const r = await api.getLoDeMd5Draw(GID, stream, lastKey)
      if (!alive) return
      if (r.ok) setPaid(r.value)
      else if (r.status === 401) onExpired()
    })()
    return () => {
      alive = false
    }
  }, [who, stream, lastKey, onExpired])

  const closeDrawer = useCallback(() => setDrawer(null), [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 6000)
  }

  async function set(note: string): Promise<void> {
    setBusy(true)
    const r = await api.setLoDeMd5Result(GID, stream, ending, sheet ? sheet.map((number, i) => (i === 0 ? '' : number)) : null, note || null)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt giải đặc biệt ${r.value.special} cho kỳ kế của dòng ${stream} phút.`)
      setEnding('')
      setSheet(null)
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chưa đặt được: chỉ đặt kết quả khi đăng ký đang đóng.')
    else if (r.status === 403) toast('err', 'Cần quyền Super Admin.')
    else if (r.status === 400) toast('err', 'Số chưa hợp lệ: kiểm lại số chữ số của từng giải.')
    else toast('err', 'Chưa đặt được. Thử lại sau vài giây.')
  }

  async function clear(): Promise<void> {
    setBusy(true)
    const r = await api.clearLoDeMd5Result(GID, stream)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? `Đã huỷ lệnh: kỳ kế của dòng ${stream} phút do máy quay.` : 'Không còn lệnh nào chờ: kỳ vừa mở đã dùng lệnh đó.')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Chưa huỷ được. Thử lại sau vài giây.')
  }

  // Clicking a number of the map keeps the digits typed before the last two.
  const pick = useCallback((number: string) => setEnding((typed) => (typed.length > 2 ? typed.slice(0, -2) : '') + number), [])

  if (refused) {
    return (
      <div className="card card-pad" role="alert">
        {refused}
      </div>
    )
  }

  const value = board?.value ?? null
  const serverNow = now + skew
  const live = value?.live ?? []
  const openOf = (s: string): api.LoDeMd5LiveDraw | null => live.find((d) => d.stream === s && d.status !== 0) ?? null
  const nextOf = (s: string): api.LoDeMd5Board['streams'][number]['next'] | null => value?.streams.find((each) => each.stream === s)?.next ?? null
  const pendingOf = (s: string): api.LoDeMd5Pending | null => value?.pending.find((p) => p.stream === s) ?? null
  const leftOf = (d: api.LoDeMd5LiveDraw | null): number => (d ? Date.parse(d.closesAt) - serverNow : 0)
  const spanOf = (d: api.LoDeMd5LiveDraw | null): number => (d ? Math.max(1, Date.parse(d.closesAt) - Date.parse(d.opensAt)) : 1)

  const open = openOf(stream)
  const next = nextOf(stream)
  const ahead = live.find((d) => d.stream === stream && d.status === 0 && d.drawKey === next?.drawKey) ?? null
  const left = leftOf(open)
  const phase: Phase = !open ? 'idle' : open.status === 2 || left <= 0 ? 'paying' : left <= CLOSING_MS ? 'closing' : 'selling'
  const special = open?.sheet?.[0] ?? null
  const players = new Map((value?.players ?? []).map((p) => [p.id, p]))
  const bettors: BettorRow[] = (open?.bettors ?? []).flatMap((b) => {
    const player = players.get(b.playerId)
    return player ? [{ player, tickets: b.tickets, cost: b.cost, returned: b.returned }] : []
  })
  const recent = board?.history === stream ? board.value.recent : []
  const shown = recent.filter((d) => (filter === 'all' ? true : filter === 'bets' ? d.tickets > 0 : d.source === 2))
  const paidNow = paid && paid.stream === stream && paid.drawKey === lastKey ? paid : null

  return (
    <div className={`lmd${reduced ? ' calm' : ''}`}>
      <div className="lmd-head">
        <div>
          <h1 className="page-title reveal">Lô Đề Siêu Tốc MD5 · Chỉnh cầu</h1>
          <p className="page-sub reveal d1">Xem kỳ đang bán của từng dòng và đặt kết quả cho kỳ kế. Giải đặc biệt của kỳ đang bán chỉ admin thấy.</p>
        </div>
        <div className={`lmd-live${stale ? ' stale' : ''}`} role="status">
          <i aria-hidden="true" />
          {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
        </div>
      </div>

      <div className="lmd-streams" role="group" aria-label="Dòng">
        {(value?.streams ?? [{ stream: '1' }, { stream: '3' }, { stream: '5' }]).map(({ stream: s }) => {
          const d = openOf(s)
          return (
            <button key={s} type="button" aria-pressed={s === stream} className={s === stream ? 'on' : undefined} onClick={() => setStream(s)}>
              <b>{s} phút</b>
              <span className="num">{d ? leftText(leftOf(d)) : '—'}</span>
              <small>
                {tail(d?.drawKey)} · {d?.tickets ?? 0} vé{pendingOf(s) ? ' · có lệnh chờ' : ''}
              </small>
              <i aria-hidden="true" style={{ transform: `scaleX(${clamp(leftOf(d) / spanOf(d), 0, 1)})` }} />
            </button>
          )
        })}
      </div>

      <section className={`lmd-stage reveal d1 ${phase}`}>
        <Cage phase={phase} share={open ? clamp(left / spanOf(open), 0, 1) : 0} reduced={reduced}>
          {phase === 'idle' ? <small>chưa mở kỳ</small> : phase === 'paying' ? <small>trả thưởng</small> : <b>{leftText(left)}</b>}
        </Cage>
        <div className="lmd-stage-info">
          <div className="lmd-stage-top">
            <img src={`${ART}title.png`} alt="Siêu tốc" width={185} height={47} />
            <span className="lmd-key">{tail(open?.drawKey)}</span>
            <span className={`lmd-phase ${phase}`}>
              {phase === 'idle' ? 'Chưa có kỳ nào đang bán' : phase === 'paying' ? 'Hết giờ, đang trả thưởng' : phase === 'closing' ? 'Sắp đóng' : 'Đang bán vé'}
            </span>
          </div>
          <div className="lmd-result">
            <span className="lmd-kicker">{open ? 'Giải đặc biệt kỳ này · đã khoá' : 'Kỳ vừa xong'}</span>
            <div>
              {special ? <Balls key={open?.drawKey} digits={special} big /> : last ? <Balls key={last.drawKey} digits={last.sheet[0]} big /> : <Balls digits="" big />}
              <Source source={open ? open.source : last?.source} />
            </div>
          </div>
          <div className="lmd-md5">
            <img src={`${ART}md5.png`} alt="MD5" width={67} height={44} />
            <code>{open?.md5 ? <Typed text={open.md5} /> : '—'}</code>
          </div>
          <div className="lmd-tiles">
            <div><span>Vé</span><b><Money value={open?.tickets ?? 0} /></b></div>
            <div><span>Tiền cược</span><b><Money value={open?.cost ?? 0} /></b></div>
            <div><span>Phải trả kỳ này</span><b><Money value={open?.returned ?? 0} /></b></div>
            <div><span>Nhà cái lúc này</span><b><Net value={(open?.cost ?? 0) - (open?.returned ?? 0)} /></b></div>
          </div>
          {open ? (
            <button type="button" className="btn lmd-open" onClick={() => setDrawer({ stream, drawKey: open.drawKey })}>
              Xem cả bảng số và vé kỳ này
            </button>
          ) : (
            <p>Kỳ mới mở khi game đang mở và máy chủ game đang chạy.</p>
          )}
        </div>
      </section>

      <div className="lmd-work">
        <div className="lmd-side">
          <SetPanel
            key={stream}
            streamName={`${stream} phút`}
            next={next}
            serverNow={serverNow}
            pending={pendingOf(stream)}
            ending={ending}
            onEnding={setEnding}
            sheet={sheet}
            onSheet={setSheet}
            busy={busy}
            onSet={(note) => void set(note)}
            onClear={() => void clear()}
          />
          <SetLog sets={value?.sets ?? []} onOpen={(of, drawKey) => setDrawer({ stream: of, drawKey })} />
        </div>
        <NumberMap open={open} next={ahead} nextKey={next?.drawKey ?? null} picked={ending.length >= 2 ? ending.slice(-2) : null} onPick={pick} />
      </div>

      <section className="lmd-card reveal d2">
        <Title
          kicker={`Dòng ${stream} phút`}
          aside={
            <Tabs
              label="Người cược của"
              value={who}
              options={[
                ['now', <>Kỳ đang bán <small>{bettors.length}</small></>],
                ['last', <>Kỳ vừa xong {tail(lastKey)}</>],
              ]}
              onChange={setWho}
            />
          }
        >
          Người cược
        </Title>
        {who === 'now' ? (
          <Bettors rows={bettors} returnedName="Sẽ nhận" empty="Kỳ này chưa có ai mua vé." />
        ) : paidNow ? (
          <Bettors rows={rowsOf(paidNow)} returnedName="Đã nhận" empty="Kỳ vừa xong không có ai mua vé." />
        ) : lastKey ? (
          <div className="lmd-skeleton" aria-label="Đang tải" />
        ) : (
          <p className="lmd-empty">Chưa có kỳ nào trả thưởng.</p>
        )}
      </section>

      <section className="lmd-card reveal d2">
        <Title
          kicker={`Dòng ${stream} phút · mới nhất trước`}
          aside={<Tabs label="Lọc lịch sử" value={filter} options={[['all', 'Tất cả'], ['bets', 'Có vé'], ['set', 'Admin đặt']]} onChange={setFilter} />}
        >
          60 kỳ gần nhất
        </Title>
        <div className="lmd-road">
          {shown.map((d) => (
            <button
              key={d.drawKey}
              type="button"
              className={`${d.source === 2 ? 'set' : ''}${d.tickets > 0 ? ' bets' : ''}${d.status === 4 ? ' void' : ''}`}
              onClick={() => setDrawer({ stream, drawKey: d.drawKey })}
              aria-label={`Kỳ ${d.drawKey}: ${d.status === 4 ? 'huỷ, đã hoàn vé' : `đặc biệt ${d.special ?? '—'}`}, ${d.tickets} vé, nhà cái ${signed(d.cost - d.returned)}`}
            >
              <span>
                {d.special?.slice(0, -2) ?? ''}
                <b>{d.special?.slice(-2) ?? '—'}</b>
              </span>
              <small>{d.status === 4 ? 'huỷ' : d.tickets > 0 ? `${d.cost - d.returned > 0 ? '+' : ''}${short(d.cost - d.returned)}` : tail(d.drawKey)}</small>
            </button>
          ))}
          {shown.length === 0 ? <p className="lmd-empty">{recent.length === 0 ? 'Chưa có kỳ nào xong.' : 'Không có kỳ nào khớp bộ lọc.'}</p> : null}
        </div>
        <p className="lmd-hint">Viền màu: admin đặt. Ô có tiền: nhà cái lãi hay lỗ ở kỳ đó. Bấm một kỳ để xem bảng số, chuỗi MD5 và vé.</p>
      </section>

      <Statistics today={businessDay(serverNow)} paidKey={(value?.last ?? []).map((d) => d.drawKey).join()} onExpired={onExpired} />

      {drawer ? <DrawDrawer key={`${drawer.stream}/${drawer.drawKey}`} stream={drawer.stream} drawKey={drawer.drawKey} onClose={closeDrawer} onExpired={onExpired} /> : null}

      <div className="lmd-toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={t.kind}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
