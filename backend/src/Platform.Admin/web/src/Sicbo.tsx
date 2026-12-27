import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent, ReactNode } from 'react'
import * as api from './api'
import type { SicboBonus, SicboDay, SicboOrder, SicboPeriod, SicboPlayer, SicboPreview, SicboRoundDetail, SicboTable } from './api'
import './taiphu.css'

// Sicbo, the admin page's version 2 — ONE page a version, by the gid it is given (407 Tài Phú, 2407 Dragon, 3407 Super; XiDach.tsx does the same):
// the pictures are the family's (public/sicbo/), the rounds, the money and every lever are the version's alone. (docs/THIET-KE-SICBO-ADMIN.md §10; contract docs/HOP-DONG-SICBO-ADMIN.md): the round on
// the client's own "Tài Phú" hall — its golden dice box breathes while bets are taken, rattles while it is shaken and lifts off at the
// very moment the client opens it (the database's clock) —, the set result for the round taking bets (three dice and a Thiềm Thừ
// bonus on a gate they win, the owner's Q1–Q2), what each result would leave the house over the people's money, the client's table with
// that money, who bet and what each one got, the business day, any span of days, the history and the lever log. The auto-lose % is set
// on the auto-lose page alone (the owner, 2026-11-08). A round's dice reach this page only once its bets are closed (V301/V302): before,
// there is nothing to show. The pictures are the client's own (public/sicbo/SOURCES.md).

// As the other boards: the host allows 60 requests a minute from an address; the board every 2 s, the day every 15 s and on a new
// result, a span of days every 30 s, a preview a moment after the choice changes.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
const PERIOD_MS = 30000
// The set function's own guard (V300): an order needs a second before the close; the page stops offering it a little before.
const LEVER_MARGIN_MS = 1200
// The betting's last seconds, told apart on the stage.
const CLOSING_MS = 5000
const ART = '/sicbo/'
// The pictures: the FAMILY's folder above, with a version's own laid over it where that version has its own
// (public/sicbo-dragon/SOURCES.md: Dragon's dice and its three result words, cut from ktek_rng_3998). Everything else — the
// shaker, the lid, the coins, the rank badges, the avatars — is the family's, and the page keeps the panel's own colours:
// no version wraps it in its game's skin (the owner has said so).
const OWN_FILES: readonly string[] = [
  'dice-1.png', 'dice-2.png', 'dice-3.png', 'dice-4.png', 'dice-5.png', 'dice-6.png',
  'dice3d-1.png', 'dice3d-2.png', 'dice3d-3.png', 'dice3d-4.png', 'dice3d-5.png', 'dice3d-6.png',
  'word-tai.png', 'word-xiu.png', 'word-bao.png',
]
const SKINS: Record<number, { folder: string; own: ReadonlySet<string> }> = {
  2407: { folder: '/sicbo-dragon/', own: new Set(OWN_FILES) },
  // Super's own dice and words, cut from ktek_rng_3932 (public/sicbo-super/SOURCES.md): the same fifteen files as Dragon's.
  3407: { folder: '/sicbo-super/', own: new Set(OWN_FILES) },
}
type Art = (file: string) => string
const FAMILY_ART: Art = (file) => ART + file
function artOf(gameId: number): Art {
  const skin = SKINS[gameId]
  return skin === undefined ? FAMILY_ART : (file) => (skin.own.has(file) ? skin.folder + file : ART + file)
}
// Which version's pictures the tree below draws with: the page puts its own in (one page a version, remounted by key).
const ArtContext = createContext<Art>(FAMILY_ART)
function useArt(): Art {
  return useContext(ArtContext)
}
const MULTIPLES: readonly number[] = [2, 5, 10, 88]
// Games.Sicbo.GateKind of the gates a bonus may fall on (BonusOdds.Approved): Đôi, Cặp số, Tổng.
const BONUS_KINDS: ReadonlySet<number> = new Set([5, 8, 10])
const TYPE_NAMES: Record<number, string> = { 3: 'Tài', 4: 'Xỉu', 11: 'Bão' }
const WORDS: Record<number, string> = { 3: 'word-tai.png', 4: 'word-xiu.png', 11: 'word-bao.png' }
const BEADS: Record<number, string> = { 3: 'chip-tai.png', 4: 'chip-xiu.png', 11: 'chip-bao.png' }
const ORDER_NAMES: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const SINGLE_NAMES = ['MỘT', 'HAI', 'BA', 'BỐN', 'NĂM', 'SÁU']
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
// Three dice: ways to make each total out of 216 (3..18), and how often a total is Tài, Xỉu or a triple.
const TOTAL_WAYS: Record<number, number> = { 3: 1, 4: 3, 5: 6, 6: 10, 7: 15, 8: 21, 9: 25, 10: 27, 11: 27, 12: 25, 13: 21, 14: 15, 15: 10, 16: 6, 17: 3, 18: 1 }
const TYPE_ODDS: Record<number, number> = { 3: 105 / 216, 4: 105 / 216, 11: 6 / 216 }
const VN_DATE = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' })
// What each version is called on its own page (Games.Sicbo.SicboVariants).
const TITLES: Record<number, string> = { 407: 'Sicbo', 2407: 'Sicbo Dragon', 3407: 'Sicbo Super' }

type Gate = SicboTable['gates'][number]
type Round = NonNullable<SicboTable['round']>

// ---------------------------------------------------------------------------------------------------------------------------------
// Numbers and words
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
  if (a >= 1e3) return `${sign}${short(a / 1e3)}k`
  return `${sign}${fmt(a)}`
}
function compactSigned(n: number): string {
  return n > 0 ? `+${compact(n)}` : compact(n)
}
function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
function timeText(at: string | null | undefined): string {
  return at ? new Date(at).toLocaleTimeString('vi-VN') : '—'
}
function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v))
}
function pct(n: number, digits = 1): string {
  return `${(n * 100).toLocaleString('vi-VN', { maximumFractionDigits: digits, minimumFractionDigits: digits })}%`
}
// CSS custom properties, set through the style object (the CSSOM: the admin CSP has no 'unsafe-inline', and this is no attribute).
function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}
// The avatar the game shows a player with: avatar_NN, NN = |id mod 20| + 1 (Platform.GameHost Avatars.UrlFor), cut from the
// client's own sheet.
function avatarOf(playerId: number): string {
  return `${ART}avatars/avatar_${String((Math.abs(playerId) % 20) + 1).padStart(2, '0')}.png`
}
// A round number of steps over a range: 1, 2 or 5 times a power of ten.
function niceStep(range: number, target: number): number {
  const raw = Math.max(range, 1e-9) / target
  const pow = Math.pow(10, Math.floor(Math.log10(raw)))
  const n = raw / pow
  return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10) * pow
}
function vnDay(ms: number): string {
  return VN_DATE.format(new Date(ms))
}
function addDays(day: string, n: number): string {
  const [y, m, d] = day.split('-').map(Number)
  return new Date(Date.UTC(y, m - 1, d + n)).toISOString().slice(0, 10)
}
function dayName(day: string): string {
  return `${day.slice(8, 10)}/${day.slice(5, 7)}`
}
// A pseudo-random number in [0, 1) from an integer: the same scatter on every render (particles), no state.
function scatter(i: number, salt: number): number {
  const x = Math.sin(i * 127.1 + salt * 311.7) * 43758.5453
  return x - Math.floor(x)
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The game's own shapes — what the page only DRAWS (which boxes light, which a bonus may go on). Every number of money comes from the
// server, worked out there by the game's own rules (SicboResultAdmin). Gate ids as Games.Sicbo.Gates: 1 Chẵn, 2 Lẻ, 3 Tài, 4 Xỉu,
// 5–10 Đôi, 11 Bão bất kỳ, 12–17 Bộ ba, 18–32 Cặp số, 33–38 Một mặt, 39–52 Tổng 4–17.
// ---------------------------------------------------------------------------------------------------------------------------------

const PAIRS: ReadonlyArray<[number, number]> = (() => {
  const pairs: Array<[number, number]> = []
  for (let low = 1; low <= 5; low++) for (let high = low + 1; high <= 6; high++) pairs.push([low, high])
  return pairs
})()

function totalOf(dice: readonly number[]): number {
  return dice[0] + dice[1] + dice[2]
}
function isTriple(dice: readonly number[]): boolean {
  return dice[0] === dice[1] && dice[1] === dice[2]
}
function typeOf(dice: readonly number[]): number {
  return isTriple(dice) ? 11 : totalOf(dice) >= 11 ? 3 : 4
}
function lit(gate: number, dice: readonly number[]): boolean {
  const count = (face: number): number => dice.filter((d) => d === face).length
  const total = totalOf(dice)
  const triple = isTriple(dice)
  if (gate === 1) return !triple && total % 2 === 0
  if (gate === 2) return !triple && total % 2 === 1
  if (gate === 3) return !triple && total >= 11
  if (gate === 4) return !triple && total <= 10
  if (gate <= 10) return count(gate - 4) >= 2
  if (gate === 11) return triple
  if (gate <= 17) return triple && dice[0] === gate - 11
  if (gate <= 32) {
    const [low, high] = PAIRS[gate - 18]
    return count(low) > 0 && count(high) > 0
  }
  if (gate <= 38) return count(gate - 32) > 0
  return total === gate - 35
}
function sameRoll(a: readonly number[], b: readonly number[]): boolean {
  const x = [...a].sort((p, q) => p - q)
  const y = [...b].sort((p, q) => p - q)
  return x[0] === y[0] && x[1] === y[1] && x[2] === y[2]
}
// The faces a gate is drawn with on the table (pips), when it has any.
function facesOfGate(gate: number): number[] {
  if (gate >= 5 && gate <= 10) return [gate - 4, gate - 4]
  if (gate >= 12 && gate <= 17) return [gate - 11, gate - 11, gate - 11]
  if (gate >= 18 && gate <= 32) return [...PAIRS[gate - 18]]
  if (gate >= 33 && gate <= 38) return [gate - 32]
  return []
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
  return <span className={`tp-net ${netClass(value)}`}>{signed(shown)}</span>
}

function Faces({ dice, size }: { dice: readonly (number | null)[] | null; size?: 'xs' | 'lg' }): ReactNode {
  const art = useArt()
  return (
    <span className={`tp-faces${size ? ` ${size}` : ''}`}>
      {(dice ?? [null, null, null]).map((face, i) =>
        face === null ? (
          <span key={i} className="tp-face-q" aria-label="chưa biết">
            ?
          </span>
        ) : (
          <img key={i} className="tp-face" src={art(`dice-${face}.png`)} alt={String(face)} />
        ),
      )}
    </span>
  )
}

function TypeTag({ dice }: { dice: readonly number[] }): ReactNode {
  const t = typeOf(dice)
  return (
    <span className={`tp-type t${t}`}>
      {totalOf(dice)} · {TYPE_NAMES[t]}
    </span>
  )
}

function BonusTag({ bonus, nameOf }: { bonus: SicboBonus | null | undefined; nameOf: (gate: number) => string }): ReactNode {
  const art = useArt()
  if (!bonus) return null
  return (
    <span className={`tp-bonus${bonus.multiple >= 10 ? ' hot' : ''}`}>
      <img className="tp-x" src={art(`x${bonus.multiple}.png`)} alt={`×${bonus.multiple}`} />
      {nameOf(bonus.gate)}
    </span>
  )
}

// What the close did: "set" with the dice changed, "auto" (auto-lose), or a set that matched the draw.
function LeverTag({ lever, steered }: { lever: 'set' | 'auto' | null | undefined; steered: boolean | undefined }): ReactNode {
  if (!lever) return null
  if (lever === 'auto') return <span className="tp-lever auto">Auto thua</span>
  return steered ? <span className="tp-lever set">Đã set</span> : <span className="tp-lever same">Set = RNG</span>
}

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? { name: String(label), cls: '' }
  return <span className={`tp-tag ${l.cls}`}>{l.name}</span>
}

function Who({ id, name, username, label }: { id: number; name: string; username: string | null; label: number }): ReactNode {
  return (
    <div className="tp-who">
      <img className="tp-ava" src={avatarOf(id)} alt="" />
      <div className="tp-who-text">
        <div className="tp-who-name">
          <span>{name}</span>
          <Tag label={label} />
        </div>
        <div className="tp-who-id">{username ?? `#${id}`}</div>
      </div>
    </div>
  )
}

function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="tp-ptitle">
      <div>
        {kicker ? <span className="tp-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="tp-ptitle-aside">{aside}</div> : null}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage: the hall, the dice box, the countdown, the opening, the Thiềm Thừ bonus
// ---------------------------------------------------------------------------------------------------------------------------------

type Phase = 'idle' | 'waiting' | 'betting' | 'closing' | 'shaking' | 'revealed' | 'void'

function phaseOf(round: Round | null, now: number): Phase {
  if (!round) return 'idle'
  if (round.status === 1) {
    if (now < Date.parse(round.bettingAt)) return 'waiting'
    const left = Date.parse(round.closesAt) - now
    return left <= 0 ? 'shaking' : left <= CLOSING_MS ? 'closing' : 'betting'
  }
  if (round.status === 2) return now >= Date.parse(round.revealsAt) ? 'revealed' : 'shaking'
  return round.status === 3 ? 'revealed' : 'void'
}

const DUST = Array.from({ length: 26 }, (_, i) => ({ x: scatter(i, 1), s: scatter(i, 2), d: scatter(i, 3) * 16 }))
const SPARKS = Array.from({ length: 12 }, (_, i) => ({ x: 0.08 + scatter(i, 4) * 0.84, y: 0.42 + scatter(i, 5) * 0.48, s: scatter(i, 6), d: scatter(i, 7) * 1.6 }))
const COINS = Array.from({ length: 18 }, (_, i) => ({ x: scatter(i, 8), s: scatter(i, 9), d: scatter(i, 10) * 2.4 }))

function Scene({ round, phase, now, nameOf }: { round: Round | null; phase: Phase; now: number; nameOf: (gate: number) => string }): ReactNode {
  const art = useArt()
  const dice = phase === 'revealed' ? (round?.dice ?? null) : null
  const bonus = dice ? (round?.bonus ?? null) : null
  const span = round ? Math.max(1, Date.parse(round.closesAt) - Date.parse(round.bettingAt)) : 1
  const left = round && round.status === 1 ? Math.max(0, Date.parse(round.closesAt) - now) : 0
  const toBetting = round && round.status === 1 ? Math.max(0, Date.parse(round.bettingAt) - now) : 0
  const share = phase === 'betting' || phase === 'closing' ? clamp(left / span, 0, 1) : 0
  const R = 48
  const C = 2 * Math.PI * R
  const t = dice ? typeOf(dice) : 0

  return (
    <div className={`tp-scene ${phase}${bonus ? ' bonus' : ''}`}>
      <img className="tp-spot" src={art('spotlight.png')} alt="" aria-hidden="true" />
      <svg className="tp-ring" viewBox="0 0 100 100" aria-hidden="true">
        <circle className="tp-ring-track" cx="50" cy="50" r={R} />
        <circle className="tp-ring-ticks" cx="50" cy="50" r={R} strokeDasharray={`0.4 ${C / 60 - 0.4}`} />
        <circle className="tp-ring-left" cx="50" cy="50" r={R} strokeDasharray={C} strokeDashoffset={C * (1 - share)} transform="rotate(-90 50 50)" />
      </svg>
      <div className="tp-glow" aria-hidden="true" />
      {dice ? <div key={`rays-${round?.gn}`} className="tp-rays" aria-hidden="true" /> : null}
      <div className="tp-box">
        <img className="tp-plate" src={art('shaker.png')} alt="" draggable={false} />
        {dice ? (
          <div key={`dice-${round?.gn}`} className="tp-dice" aria-label={`Xúc xắc ${dice.join('-')}`}>
            {dice.map((face, i) => (
              <img key={i} className={`tp-die3d p${i}`} src={art(`dice3d-${face}.png`)} alt={String(face)} />
            ))}
          </div>
        ) : null}
        <img key={`lid-${round?.gn ?? 0}-${dice ? 'open' : 'shut'}`} className="tp-lid" src={art('lid.png')} alt="" draggable={false} />
      </div>
      {dice ? (
        <div key={`sparks-${round?.gn}`} className="tp-sparks" aria-hidden="true">
          {SPARKS.map((p, i) => (
            <img key={i} src={art('sparkle.png')} alt="" style={vars({ '--x': p.x, '--y': p.y, '--s': p.s, '--d': p.d })} />
          ))}
        </div>
      ) : null}
      {dice ? (
        <div key={`verdict-${round?.gn}`} className="tp-verdict">
          <img src={art(`${WORDS[t]}`)} alt={TYPE_NAMES[t]} />
        </div>
      ) : null}
      {bonus ? (
        <>
          <div key={`thiem-${round?.gn}`} className="tp-thiem">
            <img className="coin" src={art('coin.png')} alt="" />
            <span>Thiềm Thừ · {nameOf(bonus.gate)}</span>
            <img className="x" src={art(`x${bonus.multiple}.png`)} alt={`×${bonus.multiple}`} />
          </div>
          <div key={`coins-${round?.gn}`} className="tp-coins" aria-hidden="true">
            {COINS.slice(0, bonus.multiple >= 10 ? 18 : 10).map((c, i) => (
              <img key={i} src={art('coin.png')} alt="" style={vars({ '--x': c.x, '--s': c.s, '--d': c.d })} />
            ))}
          </div>
        </>
      ) : null}
      <div className="tp-medal-wrap" aria-live="polite">
        {phase === 'waiting' ? (
          <span className="tp-medal">
            <b>{Math.ceil(toBetting / 1000)}</b>
            <small>chuẩn bị</small>
          </span>
        ) : phase === 'betting' || phase === 'closing' ? (
          <span className={`tp-medal${phase === 'closing' ? ' hot' : ''}`}>
            <b>{Math.ceil(left / 1000)}</b>
            <small>giây cược</small>
          </span>
        ) : phase === 'shaking' ? (
          <span className="tp-medal word">
            <b>LẮC</b>
            <small>đang lắc bát</small>
          </span>
        ) : dice ? (
          <span key={`total-${round?.gn}`} className="tp-medal total">
            <b>{totalOf(dice)}</b>
            <small>{TYPE_NAMES[t]}</small>
          </span>
        ) : (
          <span className="tp-medal word">
            <b>{phase === 'void' ? 'HOÀN' : '—'}</b>
            <small>{phase === 'void' ? 'huỷ ván' : 'chờ ván'}</small>
          </span>
        )}
      </div>
    </div>
  )
}

type StepInfo = { name: string; from: number | null; to: number | null }

function Timeline({ round, now }: { round: Round; now: number }): ReactNode {
  const at = (s: string | null): number | null => (s ? Date.parse(s) : null)
  const steps: StepInfo[] = [
    { name: 'Chuẩn bị', from: at(round.opensAt), to: at(round.bettingAt) },
    { name: 'Nhận cược', from: at(round.bettingAt), to: at(round.closesAt) },
    { name: 'Lắc bát', from: at(round.closesAt), to: at(round.revealsAt) },
    { name: 'Mở bát', from: at(round.revealsAt), to: at(round.settlesAt) },
    { name: 'Trả thưởng', from: at(round.settlesAt), to: at(round.endsAt) },
  ]
  // A round still taking bets has no settle time yet (V301): its last two steps wait. A settled round has done them all once its end passed.
  const current = steps.reduce((k, s, i) => (s.from !== null && now >= s.from ? i : k), 0)
  return (
    <div className="tp-rail" aria-label="Các pha của ván">
      {steps.map((s, i) => {
        const fill = s.from === null ? 0 : s.to === null ? (now >= s.from ? 1 : 0) : clamp((now - s.from) / Math.max(1, s.to - s.from), 0, 1)
        const done = i < current || (s.to !== null && now >= s.to)
        return (
          <div key={s.name} className={`tp-step${done ? ' done' : ''}${i === current && !done ? ' now' : ''}`}>
            <div className="tp-step-bar">
              <i style={{ width: `${(done ? 1 : i === current ? fill : 0) * 100}%` }} />
            </div>
            <span>{s.name}</span>
          </div>
        )
      })}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The client's table: each gate's real money, lit by a result
// ---------------------------------------------------------------------------------------------------------------------------------

function Board({ gates, dice, bonus }: { gates: ReadonlyArray<Gate>; dice: readonly number[] | null; bonus: SicboBonus | null }): ReactNode {
  const art = useArt()
  const most = Math.max(1, ...gates.map((g) => g.stake))
  const gateOf = (id: number): Gate | undefined => gates.find((g) => g.gate === id)
  const cell = (id: number, opts: { cls?: string; place?: CSSProperties; body: ReactNode }): ReactNode => {
    const g = gateOf(id)
    const win = dice ? lit(id, dice) : false
    const hot = bonus?.gate === id
    const heat = g && g.stake > 0 ? Math.sqrt(g.stake / most) : 0
    return (
      <div
        key={id}
        data-gate={id}
        className={`tp-cell ${opts.cls ?? ''}${win ? ' win' : ''}${hot ? ' hot' : ''}${g && g.stake > 0 ? ' staked' : ''}`}
        style={{ ...opts.place, ...vars({ '--h': heat.toFixed(3) }) }}
        title={`${g?.name ?? id} · 1 ăn ${g?.rate ?? '—'} · ${g ? fmt(g.stake) : 0}${g && g.players > 0 ? ` · ${g.players} người` : ''}`}
      >
        {hot && bonus ? <img className="xm" src={art(`x${bonus.multiple}.png`)} alt={`×${bonus.multiple}`} /> : null}
        {g && g.players > 0 ? <span className="who">{g.players}</span> : null}
        {opts.body}
        <span className="rate">1 ăn {g?.rate ?? '—'}</span>
        <span className={`stake${g && g.stake > 0 ? '' : ' zero'}`}>{g && g.stake > 0 ? <StakeText value={g.stake} /> : '·'}</span>
      </div>
    )
  }
  const pips = (id: number, col = false): ReactNode => (
    <span className={`pips${col ? ' col' : ''}`}>
      {facesOfGate(id).map((f, i) => (
        <img key={i} src={art(`dice-${f}.png`)} alt={String(f)} />
      ))}
    </span>
  )
  const word = (file: string, alt: string): ReactNode => <img className="word" src={art(`${file}`)} alt={alt} />
  const at = (column: string, row?: string): CSSProperties => ({ gridColumn: column, gridRow: row })
  const slim = (id: number): ReactNode => {
    const g = gateOf(id)
    const win = dice ? lit(id, dice) : false
    const heat = g && g.stake > 0 ? Math.sqrt(g.stake / most) : 0
    return (
      <div
        key={id}
        data-gate={id}
        className={`tp-cell slim${win ? ' win' : ''}${g && g.stake > 0 ? ' staked' : ''}`}
        style={vars({ '--h': heat.toFixed(3) })}
        title={`${g?.name ?? id} · 1 ăn ${g?.rate ?? '—'} · ${g ? fmt(g.stake) : 0}${g && g.players > 0 ? ` · ${g.players} người` : ''}`}
      >
        {pips(id)}
        <span className={`stake${g && g.stake > 0 ? '' : ' zero'}`}>{g && g.stake > 0 ? <StakeText value={g.stake} /> : '·'}</span>
      </div>
    )
  }

  return (
    <div className={`tp-board${dice ? ' lit' : ''}`}>
      <div className="tp-top">
        {cell(4, { cls: 'big violet', place: at('1', '1 / 3'), body: word('label-xiu.png', 'Xỉu') })}
        {cell(2, { cls: 'head violet', place: at('2 / 5', '1'), body: word('label-le.png', 'Lẻ') })}
        {[5, 6, 7].map((id, i) => cell(id, { place: at(String(2 + i), '2'), body: pips(id, true) }))}
        <div className="stack" style={at('5', '1 / 3')}>
          {[12, 13, 14].map((id) => slim(id))}
        </div>
        {cell(11, { cls: 'any', place: at('6', '1 / 3'), body: <span className="lbl small">Bão bất kỳ</span> })}
        <div className="stack" style={at('7', '1 / 3')}>
          {[15, 16, 17].map((id) => slim(id))}
        </div>
        {cell(1, { cls: 'head violet', place: at('8 / 11', '1'), body: word('label-chan.png', 'Chẵn') })}
        {[8, 9, 10].map((id, i) => cell(id, { place: at(String(8 + i), '2'), body: pips(id, true) }))}
        {cell(3, { cls: 'big violet', place: at('11', '1 / 3'), body: word('label-tai.png', 'Tài') })}
      </div>
      <div className="tp-totals">
        {Array.from({ length: 7 }, (_, i) => cell(39 + i, { body: <span className="lbl num">{4 + i}</span> }))}
        <span aria-hidden="true" />
        {Array.from({ length: 7 }, (_, i) => cell(46 + i, { body: <span className="lbl num">{11 + i}</span> }))}
      </div>
      <div className="tp-pairs">{Array.from({ length: 15 }, (_, i) => cell(18 + i, { body: pips(18 + i, true) }))}</div>
      <div className="tp-singles">
        {Array.from({ length: 6 }, (_, i) =>
          cell(33 + i, {
            body: (
              <span className="pips">
                <span className="lbl small">{SINGLE_NAMES[i]}</span>
                <img src={art(`dice-${i + 1}.png`)} alt={String(i + 1)} />
              </span>
            ),
          }),
        )}
      </div>
    </div>
  )
}

function StakeText({ value }: { value: number }): ReactNode {
  return <>{compact(useTween(value, 600))}</>
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Players: one row a person, its gates inside
// ---------------------------------------------------------------------------------------------------------------------------------

function PlayersTable({
  players,
  settled,
  dice,
  empty,
  nameOf,
  narrow,
}: {
  players: SicboPlayer[]
  settled: boolean
  dice: readonly number[] | null
  empty: string
  nameOf: (gate: number) => string
  narrow?: boolean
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
  const net = returned - stake
  const columns = narrow ? 5 : 8

  return (
    <div className="tp-tablewrap">
      <table className="tp-table">
        <thead>
          <tr>
            <th>Người chơi</th>
            {narrow ? null : <th>IP</th>}
            {narrow ? null : <th className="num">Số dư</th>}
            <th>Cửa đặt</th>
            <th className="num">Tổng cược</th>
            <th className="num">Nhận</th>
            <th className="num">Lãi / lỗ ván</th>
            {narrow ? null : <th className="num">Trọn đời</th>}
          </tr>
        </thead>
        <tbody>
          {players.map((p) => (
            <tr key={p.id} className={grown.has(p.id) ? 'flash' : undefined}>
              <td>
                <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
              </td>
              {narrow ? null : <td className="tp-mono tp-dim">{p.ip ?? '—'}</td>}
              {narrow ? null : <td className="num">{fmt(p.balance)}</td>}
              <td>
                <div className="tp-gchips">
                  {p.gates.map((g) => (
                    <span key={g.gate} className={`tp-gchip${dice ? (lit(g.gate, dice) ? ' won' : ' lost') : ''}`}>
                      <em>{nameOf(g.gate)}</em>
                      {compact(g.stake)}
                    </span>
                  ))}
                </div>
              </td>
              <td className="num">
                <Money value={p.stake} />
                <div className="tp-sub">{p.bets} lượt đặt</div>
              </td>
              <td className="num">{settled && p.returned !== null ? fmt(p.returned) : '—'}</td>
              <td className="num">{settled && p.returned !== null ? <Net value={p.returned - p.stake} /> : <span className="tp-dim">chờ kết quả</span>}</td>
              {narrow ? null : (
                <td className="num">
                  <Net value={p.pnl} />
                </td>
              )}
            </tr>
          ))}
          {players.length === 0 ? (
            <tr>
              <td colSpan={columns} className="tp-empty-row">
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
                  <span className="tp-dim">
                    {' '}
                    · nhà cái <Net value={-net} />
                  </span>
                ) : null}
              </td>
              <td className="num">{fmt(stake)}</td>
              <td className="num">{settled ? fmt(returned) : '—'}</td>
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
// The business day: the house's curve, what the dice showed, the people
// ---------------------------------------------------------------------------------------------------------------------------------

type CurvePoint = SicboDay['rounds'][number] & { net: number; cum: number }

function HouseCurve({ rounds }: { rounds: SicboDay['rounds'] }): ReactNode {
  const [hover, setHover] = useState<number | null>(null)
  const svg = useRef<SVGSVGElement>(null)
  const [box, width] = useWidth(760)
  const series = useMemo<CurvePoint[]>(() => {
    let cum = 0
    return rounds.map((r) => {
      const net = r.stake - r.returned
      cum += net
      return { ...r, net, cum }
    })
  }, [rounds])

  if (series.length < 2) {
    return <p className="tp-empty">Cần ít nhất hai ván có người cược trong ngày để vẽ đường lãi lỗ.</p>
  }

  const W = Math.max(300, width)
  const H = 220
  const L = 62
  const R = 72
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
    <div ref={box} className="tp-curve">
      <svg
        ref={svg}
        className="tp-curve-svg"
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
            <line className={v === 0 ? 'tp-baseline' : 'tp-grid'} x1={L} x2={W - R} y1={y(v)} y2={y(v)} />
            <text className="tp-axis" x={L - 8} y={y(v) + 4} textAnchor="end">
              {compact(v)}
            </text>
          </g>
        ))}
        <path d={area} className="tp-curve-wash" />
        <path d={line} className="tp-curve-line" pathLength={1} />
        <circle cx={x(series.length - 1)} cy={y(last.cum)} r="4.5" className="tp-curve-dot end" />
        <text className="tp-curve-end" x={x(series.length - 1) + 10} y={y(last.cum) + 4}>
          {compactSigned(last.cum)}
        </text>
        {hover !== null && shown ? (
          <g>
            <line className="tp-crosshair" x1={x(hover)} x2={x(hover)} y1={T} y2={H - B} />
            <circle cx={x(hover)} cy={y(shown.cum)} r="4.5" className="tp-curve-dot" />
          </g>
        ) : null}
        <text className="tp-axis" x={L} y={H - 7}>
          #{series[0].gn}
        </text>
        <text className="tp-axis" x={W - R} y={H - 7} textAnchor="end">
          #{last.gn}
        </text>
      </svg>
      {shown && hover !== null ? (
        <div className="tp-tip" style={{ left: `${clamp((x(hover) / W) * 100, 14, 86)}%` }}>
          <b>{signed(shown.cum)}</b>
          <span>cộng dồn tới ván #{shown.gn}</span>
          <span>
            ván này {signed(shown.net)} · {shown.voided ? 'huỷ, hoàn' : shown.dice ? <Faces dice={shown.dice} size="xs" /> : '—'} · {shown.players} người
          </span>
        </div>
      ) : null}
    </div>
  )
}

function TypeSplit({ types }: { types: SicboDay['types'] }): ReactNode {
  const art = useArt()
  const all = types.tai + types.xiu + types.bao
  const parts: Array<{ t: number; n: number }> = [
    { t: 3, n: types.tai },
    { t: 11, n: types.bao },
    { t: 4, n: types.xiu },
  ]
  return (
    <div>
      <div className="tp-split" role="img" aria-label={`Tài ${types.tai}, Bão ${types.bao}, Xỉu ${types.xiu}`}>
        {all === 0 ? (
          <div className="tp-dim" style={{ flexGrow: 1, color: 'var(--text-muted)' }}>
            Chưa có ván
          </div>
        ) : (
          parts.map((p) => (
            <div key={p.t} className={`t${p.t}`} style={{ flexGrow: p.n }} title={`${TYPE_NAMES[p.t]}: ${p.n} ván`}>
              {p.n > 0 && p.n / all >= 0.08 ? (
                <>
                  <img src={art(`${BEADS[p.t]}`)} alt="" />
                  {TYPE_NAMES[p.t]} {pct(p.n / all, 0)}
                </>
              ) : null}
            </div>
          ))
        )}
      </div>
      <div className="tp-split-legend">
        {parts.map((p) => (
          <span key={p.t}>
            {TYPE_NAMES[p.t]}: <b>{fmt(p.n)}</b> ván ({all > 0 ? pct(p.n / all) : '—'} · kỳ vọng {pct(TYPE_ODDS[p.t])})
          </span>
        ))}
      </div>
    </div>
  )
}

function SumsHistogram({ sums, rounds }: { sums: SicboDay['sums']; rounds: number }): ReactNode {
  const [box, width] = useWidth(520)
  const W = Math.max(300, width)
  const H = 170
  const L = 6
  const R = 6
  const T = 16
  const B = 22
  const totals = Array.from({ length: 16 }, (_, i) => 3 + i)
  const count = (t: number): number => sums.find((s) => s.total === t)?.rounds ?? 0
  const expect = (t: number): number => (rounds * TOTAL_WAYS[t]) / 216
  const most = Math.max(1, ...totals.map(count), ...totals.map(expect))
  const band = (W - L - R) / totals.length
  const bar = Math.max(6, band - 6)
  const y = (v: number): number => H - B - (v / most) * (H - T - B)
  const curve = totals.map((t, i) => `${i === 0 ? 'M' : 'L'}${(L + i * band + band / 2).toFixed(1)},${y(expect(t)).toFixed(1)}`).join('')
  return (
    <div ref={box}>
      <svg className="tp-hist" width={W} height={H} viewBox={`0 0 ${W} ${H}`} role="img" aria-label="Số ván theo tổng điểm, so với xác suất">
        {totals.map((t, i) => {
          const n = count(t)
          const h = (n / most) * (H - T - B)
          const cls = t === 3 || t === 18 ? 'edge' : t >= 11 ? 't3' : 't4'
          return (
            <g key={t}>
              {n > 0 ? (
                <rect
                  className={`tp-hist-bar ${cls}`}
                  x={L + i * band + (band - bar) / 2}
                  y={H - B - h}
                  width={bar}
                  height={h}
                  rx={Math.min(4, bar / 3)}
                  style={{ animationDelay: `${i * 30}ms` }}
                >
                  <title>{`Tổng ${t}: ${n} ván · kỳ vọng ${expect(t).toFixed(1)}`}</title>
                </rect>
              ) : null}
              {n > 0 ? (
                <text className="tp-hist-val" x={L + i * band + band / 2} y={H - B - h - 4} textAnchor="middle">
                  {n}
                </text>
              ) : null}
              <text className="tp-hist-label" x={L + i * band + band / 2} y={H - 6} textAnchor="middle">
                {t}
              </text>
            </g>
          )
        })}
        {rounds > 0 ? <path className="tp-hist-expect" d={curve} /> : null}
      </svg>
      <p className="tp-hint">Cột: số ván ra mỗi tổng điểm (xanh Xỉu, đỏ Tài, vàng 3 và 18). Nét đứt: số ván kỳ vọng theo xác suất ba xúc xắc.</p>
    </div>
  )
}

function FaceFrequency({ faces, rounds }: { faces: SicboDay['faces']; rounds: number }): ReactNode {
  const art = useArt()
  const dice = rounds * 3
  const most = Math.max(1 / 6, ...faces.map((f) => (dice > 0 ? f.count / dice : 0))) * 1.25
  return (
    <div className="tp-faces-list">
      {faces.map((f) => {
        const share = dice > 0 ? f.count / dice : 0
        return (
          <div key={f.face} className="tp-facerow">
            <img className="tp-face" src={art(`dice-${f.face}.png`)} alt={String(f.face)} />
            <span className="tp-facebar">
              <i style={{ width: `${clamp(share / most, 0, 1) * 100}%` }} />
              <em style={{ left: `${clamp(1 / 6 / most, 0, 1) * 100}%` }} title="Kỳ vọng 16,7%" />
            </span>
            <span className="tp-facenum">
              <b>{fmt(f.count)}</b> lần · {pct(share)}
            </span>
          </div>
        )
      })}
    </div>
  )
}

type PlayerSort = 'stake' | 'net' | 'returned' | 'rounds'

function PlayersToday({ players }: { players: SicboDay['players'] }): ReactNode {
  const art = useArt()
  const [sort, setSort] = useState<PlayerSort>('stake')
  const [desc, setDesc] = useState(true)
  const rows = useMemo(() => {
    const keyed = players.map((p) => ({ ...p, net: p.returned - p.stake }))
    const key = (p: (typeof keyed)[number]): number => (sort === 'stake' ? p.stake : sort === 'net' ? p.net : sort === 'returned' ? p.returned : p.rounds)
    return keyed.sort((a, b) => (desc ? key(b) - key(a) : key(a) - key(b)) || a.id - b.id)
  }, [players, sort, desc])

  function head(k: PlayerSort, text: string): ReactNode {
    const on = sort === k
    return (
      <th className="num" aria-sort={on ? (desc ? 'descending' : 'ascending') : 'none'}>
        <button
          type="button"
          className={`tp-sort${on ? ' on' : ''}`}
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
    <div className="tp-tablewrap">
      <table className="tp-table">
        <thead>
          <tr>
            <th className="rank">#</th>
            <th>Người chơi</th>
            {head('rounds', 'Ván')}
            <th className="num">Thắng / thua</th>
            {head('stake', 'Tổng cược')}
            {head('returned', 'Nhận')}
            {head('net', 'Lãi / lỗ')}
            <th className="num">Lần cuối</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((p, i) => (
            <tr key={p.id}>
              <td className="rank">{i < 3 ? <img src={art(`rank-${i + 1}.png`)} alt={`Hạng ${i + 1}`} /> : i + 1}</td>
              <td>
                <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
              </td>
              <td className="num">{fmt(p.rounds)}</td>
              <td className="num">
                <span className="tp-wl">
                  <span className="up">{p.wins}</span> / <span className="down">{p.losses}</span>
                </span>
                {p.refunded > 0 ? <div className="tp-sub">hoàn {fmt(p.refunded)}</div> : null}
              </td>
              <td className="num">{fmt(p.stake)}</td>
              <td className="num">{fmt(p.returned)}</td>
              <td className="num">
                <Net value={p.net} />
              </td>
              <td className="num tp-dim">{timeText(p.lastAt)}</td>
            </tr>
          ))}
          {rows.length === 0 ? (
            <tr>
              <td colSpan={8} className="tp-empty-row">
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
// Any span of business days (V301's period): the house's bars day by day, the people
// ---------------------------------------------------------------------------------------------------------------------------------

type PeriodKind = 'today' | 'yesterday' | 'week' | 'month' | 'custom'
const PERIODS: ReadonlyArray<{ kind: PeriodKind; name: string }> = [
  { kind: 'today', name: 'Hôm nay' },
  { kind: 'yesterday', name: 'Hôm qua' },
  { kind: 'week', name: '7 ngày' },
  { kind: 'month', name: 'Tháng này' },
  { kind: 'custom', name: 'Tuỳ chọn' },
]
function spanOf(kind: PeriodKind, today: string, custom: { from: string; to: string }): { from: string; to: string } {
  switch (kind) {
    case 'yesterday':
      return { from: addDays(today, -1), to: addDays(today, -1) }
    case 'week':
      return { from: addDays(today, -6), to: today }
    case 'month':
      return { from: `${today.slice(0, 8)}01`, to: today }
    case 'custom':
      return custom
    default:
      return { from: today, to: today }
  }
}

function Columns({ days, today }: { days: SicboPeriod['days']; today: string }): ReactNode {
  const [hover, setHover] = useState<number | null>(null)
  const [box, width] = useWidth(720)
  const W = Math.max(300, width)
  const H = 170
  const top = 14
  const bottom = 24
  const band = W / Math.max(1, days.length)
  const bar = Math.max(4, Math.min(26, band - 6))
  const most = Math.max(1, ...days.map((d) => Math.abs(d.staked - d.returned)))
  const zero = top + (H - top - bottom) / 2
  const scale = (H - top - bottom) / 2 / most
  const shown = hover !== null ? days[hover] : null
  return (
    <div ref={box} className="tp-cols">
      <svg width={W} height={H} viewBox={`0 0 ${W} ${H}`} role="img" aria-label="Nhà cái lãi lỗ từng ngày">
        <line className="tp-grid" x1={0} x2={W} y1={top} y2={top} />
        <line className="tp-grid" x1={0} x2={W} y1={H - bottom} y2={H - bottom} />
        <line className="tp-baseline" x1={0} x2={W} y1={zero} y2={zero} />
        <text className="tp-col-tick" x={2} y={top - 3}>{`±${compact(most)}`}</text>
        {days.map((d, i) => {
          const v = d.staked - d.returned
          const x = i * band + (band - bar) / 2
          const h = Math.abs(v) * scale
          const tick = days.length <= 16 || i % Math.ceil(days.length / 12) === 0
          return (
            <g key={d.day}>
              {v !== 0 ? (
                <rect className={`tp-col ${v >= 0 ? 'up' : 'down'}${hover === i ? ' on' : ''}`} x={x} y={v >= 0 ? zero - h : zero} width={bar} height={h} rx={Math.min(4, h / 2)}
                  style={{ animationDelay: `${i * 18}ms` }} />
              ) : null}
              {tick ? (
                <text className={`tp-col-tick${d.day === today ? ' now' : ''}`} x={i * band + band / 2} y={H - 7} textAnchor="middle">
                  {dayName(d.day)}
                </text>
              ) : null}
              <rect className="tp-col-hit" x={i * band} y={0} width={band} height={H} tabIndex={0}
                onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)} onFocus={() => setHover(i)} onBlur={() => setHover(null)} />
            </g>
          )
        })}
      </svg>
      <div className="tp-col-read" aria-live="polite">
        {shown ? (
          <>
            <b>{dayName(shown.day)}</b>
            <span>{shown.rounds === null ? `${fmt(shown.plays)} lượt (đã nén)` : `${fmt(shown.rounds)} ván · ${shown.steered ?? 0} bị chỉnh`} · {fmt(shown.players)} người</span>
            <span>
              cược {fmt(shown.staked)} · trả {fmt(shown.returned)}
            </span>
            <span>
              nhà cái <Net value={shown.staked - shown.returned} />
            </span>
          </>
        ) : (
          <span className="tp-dim">Rê chuột hoặc chạm vào một cột để xem số.</span>
        )}
      </div>
    </div>
  )
}

function PeriodSection({ gameId, onExpired, nowMs }: { gameId: number; onExpired: () => void; nowMs: number }): ReactNode {
  const art = useArt()
  const [kind, setKind] = useState<PeriodKind>('week')
  const today = vnDay(nowMs)
  const [custom, setCustom] = useState(() => ({ from: addDays(vnDay(Date.now()), -13), to: vnDay(Date.now()) }))
  const [period, setPeriod] = useState<SicboPeriod | null>(null)
  const [failed, setFailed] = useState(false)
  const span = spanOf(kind, today, custom)

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const result = await api.getSicboPeriod(gameId, span.from, span.to)
      if (!live) return
      if (result.ok) {
        setPeriod(result.value)
        setFailed(false)
      } else if (result.status === 401) onExpired()
      else setFailed(true)
    }
    void load()
    const timer = window.setInterval(() => void load(), PERIOD_MS)
    return () => {
      live = false
      window.clearInterval(timer)
    }
  }, [gameId, onExpired, span.from, span.to])

  const totals = period?.totals
  const net = totals ? totals.staked - totals.returned : 0
  const ranked = period?.players ?? []
  return (
    <section className="tp-card reveal d3">
      <Title
        kicker="Theo ngày nghiệp vụ, giờ Việt Nam · chỉ người thật"
        aside={
          <div className="tp-tabs" role="tablist" aria-label="Khoảng ngày">
            {PERIODS.map((x) => (
              <button key={x.kind} type="button" role="tab" aria-selected={kind === x.kind} className={kind === x.kind ? 'on' : undefined} onClick={() => setKind(x.kind)}>
                {x.name}
              </button>
            ))}
          </div>
        }
      >
        Lãi lỗ nhà cái theo kỳ
      </Title>
      {kind === 'custom' ? (
        <div className="tp-range">
          <label>
            Từ{' '}
            <input type="date" className="input" value={custom.from} max={custom.to} onChange={(e) => e.target.value && setCustom((c) => ({ ...c, from: e.target.value }))} />
          </label>
          <label>
            Đến{' '}
            <input type="date" className="input" value={custom.to} min={custom.from} max={today} onChange={(e) => e.target.value && setCustom((c) => ({ ...c, to: e.target.value }))} />
          </label>
          <span className="tp-dim">Tối đa 92 ngày.</span>
        </div>
      ) : null}
      <p className="tp-dim" style={{ margin: '0 0 .7rem' }}>
        {span.from === span.to ? `Ngày ${dayName(span.from)}` : `Từ ${dayName(span.from)} đến ${dayName(span.to)}`} · tính theo lúc ván trả thưởng.
        {failed ? <span className="tp-net down"> Không đọc được, đang thử lại.</span> : null}
      </p>
      <div className="tp-period-kpis">
        <div>
          <span>Nhà cái</span>
          <b>
            <Net value={net} tween />
          </b>
        </div>
        <div>
          <span>Tiền cược</span>
          <b>
            <Money value={totals?.staked ?? 0} />
          </b>
        </div>
        <div>
          <span>Trả về</span>
          <b>
            <Money value={totals?.returned ?? 0} />
          </b>
        </div>
        <div>
          <span>Ván có người</span>
          <b>
            <Money value={totals?.rounds ?? 0} />
          </b>
        </div>
        <div>
          <span>Người chơi</span>
          <b>
            <Money value={totals?.players ?? 0} />
          </b>
        </div>
        <div>
          <span>Ván bị chỉnh</span>
          <b>
            <Money value={totals?.steered ?? 0} />
          </b>
        </div>
      </div>
      {period && period.days.length > 1 ? <Columns days={period.days} today={today} /> : null}
      <div className="tp-tablewrap">
        <table className="tp-table">
          <thead>
            <tr>
              <th className="rank">#</th>
              <th>Người chơi</th>
              <th className="num">Ngày</th>
              <th className="num">Ván</th>
              <th className="num">Tiền cược</th>
              <th className="num">Trả về</th>
              <th className="num">Người chơi lãi / lỗ</th>
            </tr>
          </thead>
          <tbody>
            {ranked.map((line, i) => (
              <tr key={line.playerId}>
                <td className="rank">{i < 3 ? <img src={art(`rank-${i + 1}.png`)} alt={`Hạng ${i + 1}`} /> : i + 1}</td>
                <td>
                  <Who id={line.playerId} name={line.name} username={line.username} label={line.effLabel} />
                </td>
                <td className="num">{line.days}</td>
                <td className="num">{fmt(line.rounds)}</td>
                <td className="num">{fmt(line.staked)}</td>
                <td className="num">{fmt(line.returned)}</td>
                <td className="num">
                  <Net value={line.returned - line.staked} />
                </td>
              </tr>
            ))}
            {ranked.length === 0 ? (
              <tr>
                <td colSpan={7} className="tp-empty-row">
                  Không có ván nào của người thật trong khoảng này.
                </td>
              </tr>
            ) : null}
          </tbody>
        </table>
      </div>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// A round, opened from the history
// ---------------------------------------------------------------------------------------------------------------------------------

function RoundDrawer({ gameId, gn, onClose, onExpired, nameOf }: { gameId: number; gn: number; onClose: () => void; onExpired: () => void; nameOf: (gate: number) => string }): ReactNode {
  const art = useArt()
  const [detail, setDetail] = useState<SicboRoundDetail | null>(null)
  const [missing, setMissing] = useState(false)
  const closeRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    let alive = true
    setDetail(null)
    setMissing(false)
    void (async () => {
      const r = await api.getSicboRound(gameId, gn)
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

  const r = detail?.round ?? null
  const players = detail?.players ?? []
  const settled = r?.status === 3
  const stake = players.reduce((s, p) => s + p.stake, 0)
  const returned = players.reduce((s, p) => s + (p.returned ?? 0), 0)
  const gates = [...(detail?.gates ?? [])].sort((a, b) => b.stake - a.stake)
  const total = gates.reduce((s, g) => s + g.stake, 0)
  const dice = r?.dice ?? null

  return (
    <div className="tp-drawer-back" role="presentation" onClick={onClose}>
      <aside className="tp-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${gn}`} onClick={(e) => e.stopPropagation()}>
        <header className="tp-drawer-head">
          {dice ? (
            <div className="tp-drawer-dice">
              {dice.map((f, i) => (
                <img key={i} src={art(`dice3d-${f}.png`)} alt={String(f)} />
              ))}
            </div>
          ) : null}
          <div className="t">
            <span className="tp-kicker">Chi tiết ván</span>
            <h3>
              #{gn}
              {dice ? (
                <>
                  <span>· {totalOf(dice)}</span>
                  <img className="word" src={art(`${WORDS[typeOf(dice)]}`)} alt={TYPE_NAMES[typeOf(dice)]} />
                </>
              ) : null}
            </h3>
            <div style={{ display: 'flex', gap: '.4rem', flexWrap: 'wrap' }}>
              <BonusTag bonus={r?.bonus} nameOf={nameOf} />
              <LeverTag lever={r?.lever} steered={r?.steered} />
            </div>
          </div>
          <button ref={closeRef} type="button" className="tp-close" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {missing ? <p className="tp-empty" style={{ padding: '0 1.25rem' }}>Không đọc được ván này (ván cũ có thể đã được nén).</p> : null}
        {!detail && !missing ? <div className="tp-skeleton" aria-label="Đang tải" style={{ margin: '1rem 1.25rem' }} /> : null}
        {detail && r ? (
          <div className="tp-drawer-body">
            <div className="tp-drawer-meta">
              <span>Mở {timeText(r.opensAt)}</span>
              {r.closedAt ? <span>Khoá cược {timeText(r.closedAt)}</span> : null}
              {r.status !== 1 ? <span>Mở bát {timeText(r.revealsAt)}</span> : null}
              {r.settledAt ? <span>Trả thưởng {timeText(r.settledAt)}</span> : null}
              {r.voidedAt ? <span className="tp-lever auto">Huỷ, hoàn cược {timeText(r.voidedAt)}</span> : null}
              {r.status === 1 ? <span className="tp-lever same">Đang nhận cược</span> : null}
            </div>
            {r.drawn ? (
              <div className="tp-pending light">
                <div>
                  <b>
                    Kết quả RNG lúc mở ván: <Faces dice={r.drawn.dice} /> <TypeTag dice={r.drawn.dice} />
                    <BonusTag bonus={r.drawn.bonus} nameOf={nameOf} />
                  </b>
                  <span>Lần khoá cược đã thay bằng kết quả trên. MD5 người chơi thấy lúc cược giữ nguyên (mở bằng kết quả RNG này).</span>
                </div>
              </div>
            ) : null}
            <div className="tp-minis">
              <div>
                <span>Người chơi</span>
                <b>{players.length}</b>
              </div>
              <div>
                <span>Tổng cược</span>
                <b>{fmt(stake)}</b>
              </div>
              <div>
                <span>Trả thưởng</span>
                <b>{settled ? fmt(returned) : '—'}</b>
              </div>
              <div>
                <span>Nhà cái</span>
                <b>{settled ? <Net value={stake - returned} /> : 'chưa kết'}</b>
              </div>
            </div>
            <div className="tp-drawer-block">
              <h4>Tiền thật mỗi cửa</h4>
              {total === 0 ? (
                <p className="tp-dim">Không có tiền thật.</p>
              ) : (
                <div className="tp-gatebars">
                  {gates.map((g) => (
                    <div key={g.gate} className={`tp-gatebar${dice && lit(g.gate, dice) ? ' won' : ''}`}>
                      <span title={nameOf(g.gate)}>{nameOf(g.gate)}</span>
                      <span className="tp-gatebar-track">
                        <i style={{ width: `${(g.stake / total) * 100}%` }} />
                      </span>
                      <b>
                        {fmt(g.stake)} <span className="tp-dim">· {g.players}</span>
                      </b>
                    </div>
                  ))}
                </div>
              )}
            </div>
            <PlayersTable players={players} settled={settled} dice={dice} empty="Ván này không có người thật cược." nameOf={nameOf} narrow />
            <div className="tp-drawer-block">
              <h4>Lệnh chỉnh cầu của ván</h4>
              {detail.levers.length === 0 ? (
                <p className="tp-dim">{r.lever === 'auto' ? 'Không có lệnh: auto thua chọn kết quả lúc khoá.' : 'Không có: kết quả theo RNG.'}</p>
              ) : (
                <ul className="tp-log">
                  {detail.levers.map((l) => (
                    <li key={l.id}>
                      <Faces dice={l.dice} />
                      <div>
                        <b>{ORDER_NAMES[l.status] ?? l.status}</b> · {l.dice.join('-')} <BonusTag bonus={l.bonus} nameOf={nameOf} />
                        <div className="tp-dim">
                          {l.createdBy} · {timeText(l.createdAt)}
                          {l.appliedAt ? ` · áp ${timeText(l.appliedAt)}` : ''}
                          {l.reason ? ` · ${l.reason}` : ''}
                          {l.note ? ` · ghi chú: ${l.note}` : ''}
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
type HistoryFilter = 'all' | 'bets' | 'steered' | 'bonus'
const HISTORY_FILTERS: Array<[HistoryFilter, string]> = [
  ['all', 'Tất cả'],
  ['bets', 'Có người cược'],
  ['steered', 'Có can thiệp'],
  ['bonus', 'Có thưởng'],
]

// gameId: the version shown — a gid of Games.Sicbo.SicboVariants (407 Tài Phú, 2407 Dragon, the gen-B portals' ktrng_3998).
export default function Sicbo({ gameId, onExpired }: { gameId: number; onExpired: () => void }): ReactNode {
  const title = TITLES[gameId] ?? `Sicbo ${gameId}`
  const art = useMemo(() => artOf(gameId), [gameId])
  const [table, setTable] = useState<SicboTable | null>(null)
  const [day, setDay] = useState<SicboDay | null>(null)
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
  const [historyView, setHistoryView] = useState<'road' | 'table'>('road')
  const [boardView, setBoardView] = useState<'round' | 'pick' | null>(null)
  const [pick, setPick] = useState<number[]>([1, 2, 3])
  const [rolls, setRolls] = useState<number[]>([0, 0, 0])
  const [bonus, setBonus] = useState<SicboBonus | null>(null)
  const [note, setNote] = useState('')
  const [preview, setPreview] = useState<SicboPreview | null>(null)
  const toastId = useRef(0)
  const reduced = useReducedMotion()

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getSicboTable(gameId)
      if (!alive) return
      if (t.ok) {
        setTable(t.value)
        setStale(false)
        setSkew(Date.parse(t.value.now) - (sent + Date.now()) / 2)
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
  }, [gameId, reload, onExpired])

  // The day: every 15 s, and again as soon as a new round has been settled.
  const newestSettled = table?.history[0]?.gn ?? null
  useEffect(() => {
    let alive = true
    async function read(): Promise<void> {
      const d = await api.getSicboDay(gameId)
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
  }, [gameId, newestSettled, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(h)
  }, [])

  // The server's preview of the chosen result (its winning gates and money), asked again a moment after the choice changes.
  useEffect(() => {
    let live = true
    const timer = window.setTimeout(async () => {
      const result = await api.getSicboPreview(gameId, pick, bonus)
      if (!live) return
      if (result.ok) setPreview(result.value)
      else if (result.status === 401) onExpired()
      else setPreview(null)
    }, 350)
    return () => {
      live = false
      window.clearTimeout(timer)
    }
  }, [pick, bonus, onExpired])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5500)
  }

  const closeDrawer = useCallback(() => setDrawer(null), [])

  const serverNow = now + skew
  const gates = useMemo(() => table?.gates ?? [], [table])
  const gateOf = (id: number): Gate | undefined => gates.find((g) => g.gate === id)
  const nameOf = useCallback((id: number): string => gates.find((g) => g.gate === id)?.name ?? `cửa ${id}`, [gates])
  const round = table?.round ?? null
  const gn = round?.gn ?? null
  const phase = phaseOf(round, serverNow)
  const leftMs = round?.status === 1 ? Date.parse(round.closesAt) - serverNow : 0
  const settable = round?.status === 1 && leftMs > LEVER_MARGIN_MS
  const pending = table?.pending ?? null
  const lastOrder = table?.lastOrder ?? null
  const orderOfRound = lastOrder && gn !== null && lastOrder.gn === gn ? lastOrder : null
  const bettors = table?.bettors ?? []
  const last = table?.last ?? null
  const history = table?.history ?? []
  const combos = table?.combos ?? []
  const staked = gates.reduce((s, g) => s + g.stake, 0)

  // Whether THIS version has the Thiềm Thừ bonus, as the server says (SicboVariant.HasBonus, the board's hasBonus): Dragon's bundle has
  // no gate bonus at all, so its page draws no picker, no "Có thưởng" filter and no Thiềm Thừ words — and the gate refuses an order
  // carrying one. Before the first board arrives nothing of the bonus is drawn either.
  const hasBonus = table?.hasBonus === true
  // A bonus may go on a winning double, two-dice combination or total of the chosen dice.
  const bonusGates = useMemo(() => (hasBonus ? gates.filter((g) => BONUS_KINDS.has(g.kind) && lit(g.gate, pick)) : []), [hasBonus, gates, pick])
  useEffect(() => {
    if (bonus && !bonusGates.some((g) => g.gate === bonus.gate)) setBonus(null)
  }, [bonus, bonusGates])

  // The house's net on the chosen result over the money on the table NOW: the 56 results' nets come with every read (no bonus); a bonus
  // takes its gate's stake × rate × (multiple − 1) more (a bonus gate pays its listed rate: Đôi, Cặp số, Tổng).
  const combo = combos.find((c) => sameRoll(c.dice, pick)) ?? null
  const bonusCost = bonus ? (gateOf(bonus.gate)?.stake ?? 0) * (gateOf(bonus.gate)?.rate ?? 0) * (bonus.multiple - 1) : 0
  const liveNet = combo ? combo.houseNet - bonusCost : 0
  const previewFresh =
    preview !== null &&
    preview.dice.join() === pick.join() &&
    (preview.bonus?.gate ?? null) === (bonus?.gate ?? null) &&
    (preview.bonus?.multiple ?? null) === (bonus?.multiple ?? null)
  const bestCombo = combos.reduce<(typeof combos)[number] | null>((b, c) => (b === null || c.houseNet > b.houseNet ? c : b), null)
  const worstCombo = combos.reduce<(typeof combos)[number] | null>((b, c) => (b === null || c.houseNet < b.houseNet ? c : b), null)
  const bestAlone = combos.filter((c) => c.houseNet === table?.bestNet).length === 1
  const most = Math.max(1, ...combos.map((c) => Math.abs(c.houseNet)))

  const roundDice = round?.dice ?? null
  const shownBoard = boardView ?? (roundDice ? 'round' : 'pick')
  const boardDice = shownBoard === 'round' ? roundDice : pick
  const boardBonus = shownBoard === 'round' ? (round?.bonus ?? null) : bonus

  const shownHistory = history.filter((h) =>
    filter === 'all' ? true : filter === 'bets' ? h.players > 0 : filter === 'steered' ? h.steered || h.lever !== null : hasBonus && h.bonus !== null,
  )
  const freshGn = useRef<number | null>(null)
  const firstGn = history[0]?.gn ?? null
  const [freshBead, setFreshBead] = useState<number | null>(null)
  useEffect(() => {
    if (firstGn !== null && freshGn.current !== null && firstGn !== freshGn.current) setFreshBead(firstGn)
    freshGn.current = firstGn
  }, [firstGn])

  function choose(slot: number, face: number): void {
    setPick((p) => p.map((x, i) => (i === slot ? face : x)))
    setRolls((r) => r.map((x, i) => (i === slot ? x + 1 : x)))
  }

  function chooseAll(dice: readonly number[]): void {
    setPick([...dice])
    setRolls((r) => r.map((x) => x + 1))
  }

  async function best(): Promise<void> {
    setBusy(true)
    const result = await api.getSicboBest(gameId)
    setBusy(false)
    if (result.ok) {
      chooseAll(result.value.dice)
      setBonus(null)
      toast('info', `Nhà lời nhất lúc này: ${result.value.dice.join('-')}, nhà cái ${signed(result.value.houseNet)}.`)
    } else if (result.status === 401) onExpired()
    else toast('err', 'Không đọc được.')
  }

  async function setResult(): Promise<void> {
    setBusy(true)
    const result = await api.setSicboResult(gameId, pick, bonus, note.trim() === '' ? null : note.trim())
    setBusy(false)
    if (result.ok) {
      toast('ok', `Đã đặt ván #${result.value.gn ?? gn ?? '—'}: ${pick.join('-')}${bonus ? ` · thưởng ${nameOf(bonus.gate)} ×${bonus.multiple}` : ''}. Áp lúc khoá cược.`)
      setNote('')
      setReload((x) => x + 1)
    } else if (result.status === 401) onExpired()
    else if (result.error === 'closed') toast('err', 'Ván đã khoá cược (hoặc còn dưới 1 giây): chờ ván sau mở cược rồi đặt lại.')
    else if (result.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (result.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else if (result.error === 'bad_request') toast('err', 'Kết quả không hợp luật (thưởng phải ở cửa thắng: Đôi, Cặp số, Tổng).')
    else toast('err', 'Không đặt được.')
  }

  async function clearResult(): Promise<void> {
    setBusy(true)
    const result = await api.clearSicboResult(gameId)
    setBusy(false)
    if (result.ok) {
      toast('info', result.value ? 'Đã huỷ lệnh chờ.' : 'Không còn lệnh nào chờ.')
      setReload((x) => x + 1)
    } else if (result.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  if (denied) {
    return (
      <div className="card card-pad" role="alert">
        Trang này cần quyền Super Admin.
      </div>
    )
  }

  const phaseText =
    phase === 'idle'
      ? 'Chờ ván đầu tiên'
      : phase === 'waiting'
        ? 'Chuẩn bị mở cược'
        : phase === 'betting'
          ? 'Đang nhận cược'
          : phase === 'closing'
            ? 'Sắp khoá cược'
            : phase === 'shaking'
              ? 'Đang lắc bát'
              : phase === 'revealed'
                ? round?.status === 3
                  ? 'Đã trả thưởng'
                  : 'Đã mở bát'
                : round?.status === 5
                  ? 'Đang huỷ, hoàn cược'
                  : 'Đã huỷ, đã hoàn cược'
  const count = ((): { label: string; ms: number | null } => {
    if (!round) return { label: 'Chờ ván', ms: null }
    if (phase === 'waiting') return { label: 'Mở cược sau', ms: Date.parse(round.bettingAt) - serverNow }
    if (phase === 'betting' || phase === 'closing') return { label: 'Còn nhận cược', ms: leftMs }
    if (phase === 'shaking') return round.status === 2 ? { label: 'Mở bát sau', ms: Date.parse(round.revealsAt) - serverNow } : { label: 'Đang khoá cược', ms: null }
    if (phase === 'revealed' && round.status === 2 && round.settlesAt) return { label: 'Trả thưởng sau', ms: Date.parse(round.settlesAt) - serverNow }
    if (phase === 'revealed' && round.endsAt) {
      const ms = Date.parse(round.endsAt) - serverNow
      return ms > 0 ? { label: 'Ván mới sau', ms } : { label: 'Chờ ván mới', ms: null }
    }
    return { label: phaseText, ms: null }
  })()
  const shownLast = last ?? (history[0] ? { ...history[0], status: 3, endedAt: history[0].settledAt, players: [] as SicboPlayer[] } : null)
  const day0 = day?.totals ?? null
  const dayHouse = day0 ? day0.stake - day0.returned : 0
  const lastDice = shownLast?.dice ?? null

  return (
    <ArtContext value={art}>
      <div className={`tp${reduced ? ' calm' : ''}`}>
        <div className="tp-head">
          <div className="tp-head-title">
            <img src={art('shaker-icon.png')} alt="" />
            <div>
              <h1 className="page-title reveal">{title} · Chỉnh cầu</h1>
              <p className="page-sub reveal d1">
                Lệnh áp cho <b>ván đang nhận cược</b>, lúc khoá cược, trước khi mở bát; MD5 người chơi thấy lúc cược giữ nguyên. Ván chưa khoá thì chưa có kết
                quả nào để thấy. Tiền ở đây là tiền <b>người thật</b>; % auto thua chỉnh ở mục <b>Auto thua</b>.
              </p>
            </div>
          </div>
          <div className="tp-head-flags">
            <span className={`tp-switch${table && !table.open ? ' off' : ''}`}>
              {/* The version's own switch, never a literal: this page serves 407 and 2407, and 3407 next. */}
              Công tắc {gameId} <b>{table ? (table.open ? 'MỞ' : 'ĐÓNG') : '—'}</b>
            </span>
            <div className={`tp-live${stale ? ' stale' : ''}`} role="status">
              <i aria-hidden="true" />
              {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
              <span className="tp-dim"> · {new Date(serverNow).toLocaleTimeString('vi-VN')}</span>
            </div>
          </div>
        </div>

        {/* The hall */}
        <section className={`tp-stage reveal d1 ${phase}${roundDice && round?.bonus && phase === 'revealed' ? ' bonus' : ''}`}>
          <span className="tp-frame" aria-hidden="true" />
          <div className="tp-dust" aria-hidden="true">
            {DUST.map((p, i) => (
              <i key={i} style={vars({ '--x': p.x, '--s': p.s, '--d': p.d })} />
            ))}
          </div>
          <Scene round={round} phase={phase} now={serverNow} nameOf={nameOf} />
          <div className="tp-stage-info">
            <div className="tp-stage-top">
              <span className="tp-gn">#{gn ?? '—'}</span>
              <span className={`tp-phase ${phase}`}>{phaseText}</span>
              {round?.lever === 'auto' ? (
                <span className="tp-chip auto">Auto thua</span>
              ) : round?.lever === 'set' ? (
                <span className={`tp-chip${round.steered ? '' : ' same'}`}>{round.steered ? 'Đã set' : 'Set = RNG'}</span>
              ) : null}
            </div>
            {round ? <Timeline round={round} now={serverNow} /> : null}
            <div className="tp-countline">
              <span>{count.label}</span>
              {count.ms !== null ? <b className={phase === 'closing' ? 'hot' : undefined}>{Math.max(0, Math.ceil(count.ms / 1000))} giây</b> : null}
            </div>

            <div className={`tp-result${roundDice ? ' lit' : ''}`}>
              {roundDice ? (
                <>
                  <div key={`r-${gn}`} className="tp-result-dice in">
                    {roundDice.map((f, i) => (
                      <img key={i} src={art(`dice3d-${f}.png`)} alt={String(f)} />
                    ))}
                  </div>
                  <div className="tp-result-text">
                    <span className="k">{phase === 'revealed' ? 'Kết quả' : 'Đã chốt lúc khoá cược · người chơi chưa thấy'}</span>
                    <div className="tp-result-main">
                      <span className="tp-total">{totalOf(roundDice)}</span>
                      <img className="word" src={art(`${WORDS[typeOf(roundDice)]}`)} alt={TYPE_NAMES[typeOf(roundDice)]} />
                      <BonusTag bonus={round?.bonus} nameOf={nameOf} />
                    </div>
                    {round?.drawn ? (
                      <span className="tp-drawn">
                        RNG lúc mở: <Faces dice={round.drawn.dice} /> {totalOf(round.drawn.dice)} {TYPE_NAMES[typeOf(round.drawn.dice)]}
                        {round.drawn.bonus ? ` · thưởng ${nameOf(round.drawn.bonus.gate)} ×${round.drawn.bonus.multiple}` : ''}
                      </span>
                    ) : null}
                  </div>
                </>
              ) : lastDice && shownLast ? (
                <>
                  <div className="tp-result-dice dim">
                    {lastDice.map((f, i) => (
                      <img key={i} src={art(`dice3d-${f}.png`)} alt={String(f)} />
                    ))}
                  </div>
                  <div className="tp-result-text">
                    <span className="k">Ván trước #{shownLast.gn}</span>
                    <div className="tp-result-main">
                      <span className="tp-total">{totalOf(lastDice)}</span>
                      <img className="word" src={art(`${WORDS[typeOf(lastDice)]}`)} alt={TYPE_NAMES[typeOf(lastDice)]} />
                      <BonusTag bonus={shownLast.bonus} nameOf={nameOf} />
                      <LeverTag lever={shownLast.lever} steered={shownLast.steered} />
                    </div>
                  </div>
                </>
              ) : (
                <span className="tp-drawn">Chưa có kết quả.</span>
              )}
            </div>

            <div className="tp-kpis">
              <div>
                <span>Người chơi thật</span>
                <b>
                  <Money value={round?.players ?? 0} />
                </b>
              </div>
              <div>
                <span>Tổng cược thật</span>
                <b>
                  <Money value={staked} />
                </b>
              </div>
              <div>
                <span>Nhà cái tốt nhất</span>
                <b>
                  {staked > 0 && bestCombo ? (
                    <>
                      <Faces dice={bestCombo.dice} size="xs" /> <Net value={bestCombo.houseNet} tween />
                    </>
                  ) : (
                    '—'
                  )}
                </b>
              </div>
              <div>
                <span>Nhà cái xấu nhất</span>
                <b>
                  {staked > 0 && worstCombo ? (
                    <>
                      <Faces dice={worstCombo.dice} size="xs" /> <Net value={worstCombo.houseNet} tween />
                    </>
                  ) : (
                    '—'
                  )}
                </b>
              </div>
              {round?.houseNet !== undefined ? (
                <div>
                  <span>Nhà cái ván này</span>
                  <b>
                    <Net value={round.houseNet} tween />
                  </b>
                </div>
              ) : null}
            </div>

            {pending ? (
              <div className="tp-pending">
                <span className="tp-pending-stripes" aria-hidden="true" />
                <div>
                  <b>
                    Lệnh chờ: <Faces dice={pending.dice} /> {pending.dice.join('-')} <BonusTag bonus={pending.bonus} nameOf={nameOf} />
                  </b>
                  <span>
                    cho ván #{pending.gn ?? '—'} · áp lúc khoá cược · {pending.createdBy}
                    {pending.note ? ` · ${pending.note}` : ''}
                  </span>
                </div>
                <button type="button" className="tp-ghost" disabled={busy} onClick={() => void clearResult()}>
                  Huỷ lệnh chờ
                </button>
              </div>
            ) : null}
          </div>
        </section>

        {/* The lever */}
        <section className="tp-card gilded reveal d2">
          <Title
            kicker={settable ? `Đặt kết quả cho ván #${gn} · áp lúc khoá cược` : 'Chỉ đặt được khi ván đang nhận cược và còn hơn 1 giây'}
            aside={
              <button type="button" className="tp-btn" disabled={busy} onClick={() => void best()}>
                ★ Nhà lời nhất
              </button>
            }
          >
            Chỉnh cầu
          </Title>
          <div className="tp-control">
            <div>
              <div className="tp-pick">
                {[0, 1, 2].map((slot) => (
                  <div key={slot} className="tp-pickdie">
                    <span className="t">Xúc xắc {slot + 1}</span>
                    <img key={`${slot}-${rolls[slot]}`} className={rolls[slot] > 0 ? 'roll' : undefined} src={art(`dice3d-${pick[slot]}.png`)} alt={String(pick[slot])} />
                    <div className="tp-facebtns" role="radiogroup" aria-label={`Xúc xắc ${slot + 1}`}>
                      {[1, 2, 3, 4, 5, 6].map((face) => (
                        <button key={face} type="button" role="radio" aria-checked={pick[slot] === face} className="tp-facebtn" onClick={() => choose(slot, face)}>
                          <img src={art(`dice-${face}.png`)} alt={String(face)} />
                        </button>
                      ))}
                    </div>
                  </div>
                ))}
              </div>
              <div className="tp-pickline">
                <span className="tot">{totalOf(pick)}</span>
                <span className={`tp-type t${typeOf(pick)}`}>{TYPE_NAMES[typeOf(pick)]}</span>
                {!hasBonus ? null : bonus ? <BonusTag bonus={bonus} nameOf={nameOf} /> : <span className="tp-dim">không thưởng</span>}
                <span className="tp-dim">· {previewFresh ? `${preview.winning.length} cửa thắng` : '…'}</span>
              </div>
              {hasBonus ? (
              <div className="tp-bonuspick">
                <span className="tp-kicker">Thưởng Thiềm Thừ (tuỳ chọn, chỉ ở cửa thắng Đôi · Cặp số · Tổng)</span>
                <div className="tp-chiprow">
                  <button type="button" className={`tp-chipbtn${bonus === null ? ' on' : ''}`} onClick={() => setBonus(null)}>
                    Không thưởng
                  </button>
                  {bonusGates.map((g) => (
                    <button
                      key={g.gate}
                      type="button"
                      className={`tp-chipbtn${bonus?.gate === g.gate ? ' on' : ''}`}
                      onClick={() => setBonus({ gate: g.gate, multiple: bonus?.multiple ?? 2 })}
                      title={`${g.name} · 1 ăn ${g.rate} · tiền thật ${fmt(g.stake)}`}
                    >
                      {g.name}
                      {g.stake > 0 ? <span className="tp-dim">{compact(g.stake)}</span> : null}
                    </button>
                  ))}
                </div>
                {bonus ? (
                  <div className="tp-chiprow">
                    {MULTIPLES.map((m) => (
                      <button
                        key={m}
                        type="button"
                        className={`tp-mult m${m}${bonus.multiple === m ? ' on' : ''}`}
                        onClick={() => setBonus({ gate: bonus.gate, multiple: m })}
                        aria-pressed={bonus.multiple === m}
                        aria-label={`×${m}`}
                      >
                        <img src={art(`x${m}.png`)} alt={`×${m}`} />
                      </button>
                    ))}
                  </div>
                ) : null}
              </div>
              ) : null}
              <input className="input tp-note" placeholder="Ghi chú (không bắt buộc)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
              <div className="tp-actions">
                <button type="button" className="tp-cta" disabled={busy || !settable} onClick={() => void setResult()}>
                  Đặt cho ván #{gn ?? '—'}
                </button>
                {pending ? (
                  <button type="button" className="tp-btn" disabled={busy} onClick={() => void clearResult()}>
                    Huỷ lệnh chờ
                  </button>
                ) : null}
              </div>
              <div className={`tp-status${pending ? ' wait' : orderOfRound?.status === 2 ? ' done' : orderOfRound?.status === 3 ? ' off' : ''}`}>
                {pending ? (
                  <>
                    Đang chờ: ván #{pending.gn ?? '—'} → <Faces dice={pending.dice} size="xs" /> <b>{pending.dice.join('-')}</b> <BonusTag bonus={pending.bonus} nameOf={nameOf} /> (
                    {pending.createdBy}), áp lúc khoá cược.
                  </>
                ) : orderOfRound?.status === 2 ? (
                  <>
                    Đã áp vào ván #{gn}: <Faces dice={orderOfRound.dice} size="xs" /> <b>{orderOfRound.dice.join('-')}</b> <BonusTag bonus={orderOfRound.bonus} nameOf={nameOf} />
                  </>
                ) : orderOfRound?.status === 3 ? (
                  <>
                    Lệnh của ván #{gn} đã huỷ: {orderOfRound.reason ?? '—'}
                  </>
                ) : (
                  <>Ván #{gn ?? '—'} chưa có lệnh: kết quả theo RNG (hoặc auto thua nếu đang bật).</>
                )}
              </div>
            </div>

            <div className="tp-preview">
              <div className={`tp-house ${netClass(liveNet)}`}>
                <div>
                  <span className="tp-kicker">Nhà cái nếu ra {pick.join('-')}</span>
                  <b className="big">
                    <Net value={liveNet} tween />
                  </b>
                </div>
                <div className="meta">
                  <span>
                    thu {fmt(staked)} · trả {previewFresh ? fmt(preview.returned) : '…'}
                  </span>
                  <span>tốt nhất {table && staked > 0 ? signed(table.bestNet) : '—'}</span>
                </div>
              </div>
              <div className="tp-legend">
                <span className="tp-kicker">56 kết quả · nhà cái (không thưởng) · bấm để chọn</span>
                <span>
                  <i className="up" />
                  nhà lời
                </span>
                <span>
                  <i className="down" />
                  nhà lỗ
                </span>
              </div>
              <div className="tp-combos">
                {combos.map((c) => (
                  <button
                    key={c.dice.join('')}
                    type="button"
                    className={`tp-combo ${netClass(c.houseNet)}${sameRoll(c.dice, pick) ? ' on' : ''}${staked > 0 && bestAlone && c.houseNet === table?.bestNet ? ' best' : ''}`}
                    style={vars({ '--h': (Math.abs(c.houseNet) / most).toFixed(3) })}
                    onClick={() => chooseAll(c.dice)}
                    title={`${c.dice.join('-')} · ${c.total} ${TYPE_NAMES[c.type]} · nhà cái ${signed(c.houseNet)}`}
                  >
                    <Faces dice={c.dice} />
                    <small>{staked > 0 ? compactSigned(c.houseNet) : '0'}</small>
                  </button>
                ))}
              </div>
            </div>
          </div>
        </section>

        {/* The client's table */}
        <section className="tp-felt reveal d2">
          <div className="tp-felt-head">
            <div>
              <span className="tp-kicker">Bàn cược · ván #{gn ?? '—'} · tiền người thật</span>
              <h2>
                52 cửa · <Money value={staked} />
              </h2>
            </div>
            <div className="note">
              <div className="tp-switcher" role="group" aria-label="Tô bàn theo">
                <button type="button" className={shownBoard === 'round' ? 'on' : undefined} disabled={!roundDice} onClick={() => setBoardView('round')}>
                  Kết quả ván
                </button>
                <button type="button" className={shownBoard === 'pick' ? 'on' : undefined} onClick={() => setBoardView('pick')}>
                  Kết quả đang chọn
                </button>
              </div>
              {boardDice ? (
                <span>
                  đang tô theo <Faces dice={boardDice} /> {totalOf(boardDice)} {TYPE_NAMES[typeOf(boardDice)]}
                </span>
              ) : null}
            </div>
          </div>
          <div className="tp-felt-scroll">
            <Board gates={gates} dice={boardDice} bonus={boardBonus} />
          </div>
          <div className="tp-felt-foot">
            <span>
              <i className="win" />
              cửa thắng
            </span>
            <span>
              <i className="heat" />
              càng sáng càng nhiều tiền
            </span>
            {hasBonus ? (
              <span>
                <i className="hot" />
                cửa có thưởng Thiềm Thừ
              </span>
            ) : null}
            <span>Số xanh: số người cược cửa đó</span>
          </div>
        </section>

        {/* Who bets */}
        <section className="tp-card reveal d2">
          <Title
            kicker="Người chơi thật"
            aside={
              <div className="tp-tabs" role="tablist">
                <button type="button" role="tab" aria-selected={tab === 'now'} className={tab === 'now' ? 'on' : undefined} onClick={() => setTab('now')}>
                  Ván này #{gn ?? '—'} <small>{bettors.length}</small>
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
            <PlayersTable
              players={bettors}
              settled={round?.status === 3}
              dice={roundDice}
              empty="Ván này chưa có người thật cược."
              nameOf={nameOf}
            />
          ) : (
            <>
              {last ? (
                <div className="tp-lastline">
                  <Faces dice={last.dice} />
                  <span>
                    Ván #{last.gn}: <b>{last.dice ? `${totalOf(last.dice)} ${TYPE_NAMES[typeOf(last.dice)]}` : 'huỷ, đã hoàn'}</b>
                  </span>
                  <BonusTag bonus={last.bonus} nameOf={nameOf} />
                  <LeverTag lever={last.lever} steered={last.steered} />
                  <span className="tp-dim">· {timeText(last.endedAt)}</span>
                  <button type="button" className="tp-link" onClick={() => setDrawer(last.gn)}>
                    Mở chi tiết
                  </button>
                </div>
              ) : null}
              <PlayersTable players={last?.players ?? []} settled={last?.status === 3} dice={last?.dice ?? null} empty="Ván vừa kết thúc không có người thật cược." nameOf={nameOf} />
            </>
          )}
        </section>

        {/* The business day */}
        <section className="tp-card reveal d3">
          <Title kicker={day ? `Từ 00:00 · ${new Date(day.since).toLocaleDateString('vi-VN')}` : 'Từ 00:00'}>Hôm nay</Title>
          {day0 && day ? (
            <>
              <div className="tp-day-kpis">
                <div className={`tp-day-house ${netClass(dayHouse)}`}>
                  <span>Nhà cái lãi / lỗ</span>
                  <b>
                    <Net value={dayHouse} tween />
                  </b>
                  <small>tiền cược − trả thưởng của người thật</small>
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
                {hasBonus ? (
                  <div>
                    <span>Ván có thưởng</span>
                    <b className="tp-gold">
                      <Money value={day0.bonuses} />
                    </b>
                  </div>
                ) : null}
                <div>
                  <span>Ván can thiệp</span>
                  <b>
                    <Money value={day0.steered} />
                  </b>
                  <small>
                    set {day0.setResults} · auto thua {day0.autoLost}
                  </small>
                </div>
              </div>
              <div className="tp-day-grid">
                <div>
                  <h3 className="tp-h3">Lãi lỗ cộng dồn của nhà cái</h3>
                  <HouseCurve rounds={day.rounds} />
                </div>
                <div>
                  <h3 className="tp-h3">Tài · Bão · Xỉu hôm nay</h3>
                  <TypeSplit types={day.types} />
                  {/* Only where THIS version pays the toad (SicboVariant.HasBonus): on one that banks none the day's four
                      multiples are always zero, and a heading for a bonus the game has not is a lie about the game. */}
                  {hasBonus ? (
                    <>
                      <h3 className="tp-h3">Thưởng Thiềm Thừ đã ra</h3>
                      <div className="tp-bonuses">
                        {MULTIPLES.map((m) => {
                          const n = day.bonuses.find((b) => b.multiple === m)?.rounds ?? 0
                          return (
                            <div key={m} className={n === 0 ? 'zero' : undefined}>
                              <img src={art(`x${m}.png`)} alt={`×${m}`} />
                              <b>{fmt(n)}</b>
                              <span className="tp-dim">ván</span>
                            </div>
                          )
                        })}
                      </div>
                    </>
                  ) : null}
                </div>
              </div>
              <div className="tp-day-grid">
                <div>
                  <h3 className="tp-h3">Tổng điểm đã ra · so với xác suất</h3>
                  <SumsHistogram sums={day.sums} rounds={day0.rounds} />
                </div>
                <div>
                  <h3 className="tp-h3">Mặt xúc xắc đã ra · vạch là kỳ vọng 1/6</h3>
                  <FaceFrequency faces={day.faces} rounds={day0.rounds} />
                </div>
              </div>
              <h3 className="tp-h3">Người chơi hôm nay</h3>
              <PlayersToday players={day.players} />
            </>
          ) : (
            <div className="tp-skeleton" aria-label="Đang tải" />
          )}
        </section>

        <PeriodSection gameId={gameId} onExpired={onExpired} nowMs={serverNow} />

        {/* The history */}
        <section className="tp-card reveal d3">
          <Title
            kicker={`${history.length} ván gần nhất · mới nhất trước`}
            aside={
              <>
                <div className="tp-filters" role="group" aria-label="Lọc lịch sử">
                  {HISTORY_FILTERS.filter(([k]) => hasBonus || k !== 'bonus').map(([k, text]) => (
                    <button key={k} type="button" className={filter === k ? 'on' : undefined} onClick={() => setFilter(k)}>
                      {text}
                    </button>
                  ))}
                </div>
                <div className="tp-tabs" role="tablist" aria-label="Cách xem">
                  <button type="button" role="tab" aria-selected={historyView === 'road'} className={historyView === 'road' ? 'on' : undefined} onClick={() => setHistoryView('road')}>
                    Cầu
                  </button>
                  <button type="button" role="tab" aria-selected={historyView === 'table'} className={historyView === 'table' ? 'on' : undefined} onClick={() => setHistoryView('table')}>
                    Bảng
                  </button>
                </div>
              </>
            }
          >
            Lịch sử ván
          </Title>
          {historyView === 'road' ? (
            <div className="tp-road">
              {shownHistory.map((h) => (
                <button
                  key={h.gn}
                  type="button"
                  className={`tp-bead${h.steered ? ' steered' : ''}${h.bonus ? ' bonus' : ''}${h.players > 0 ? ' bets' : ''}${freshBead === h.gn ? ' fresh' : ''}`}
                  onClick={() => setDrawer(h.gn)}
                  title={`#${h.gn}: ${h.dice.join('-')} = ${h.total} ${TYPE_NAMES[h.type]}${h.bonus ? ` · thưởng ${nameOf(h.bonus.gate)} ×${h.bonus.multiple}` : ''}${h.lever ? ` · ${h.lever === 'auto' ? 'auto thua' : 'set'}` : ''} · ${h.players} người · nhà cái ${signed(h.houseNet)}`}
                >
                  <span className="ball">
                    <img src={art(`${BEADS[h.type]}`)} alt="" />
                    <b>{h.total}</b>
                  </span>
                  <small>{h.gn % 1000}</small>
                </button>
              ))}
              {shownHistory.length === 0 ? <span className="tp-dim tp-road-empty">Không có ván nào khớp bộ lọc.</span> : null}
            </div>
          ) : (
            <div className="tp-tablewrap">
              <table className="tp-table">
                <thead>
                  <tr>
                    <th>Ván</th>
                    <th>Giờ</th>
                    <th>Kết quả</th>
                    <th>Thưởng</th>
                    <th className="num">Người</th>
                    <th className="num">Thu</th>
                    <th className="num">Trả</th>
                    <th className="num">Nhà cái</th>
                    <th>Chỉnh</th>
                  </tr>
                </thead>
                <tbody>
                  {shownHistory.map((h) => (
                    <tr key={h.gn} className="click" onClick={() => setDrawer(h.gn)}>
                      <td className="num">#{h.gn}</td>
                      <td className="tp-dim">{timeText(h.settledAt)}</td>
                      <td>
                        <Faces dice={h.dice} /> <TypeTag dice={h.dice} />
                      </td>
                      <td>{h.bonus ? <BonusTag bonus={h.bonus} nameOf={nameOf} /> : <span className="tp-dim">—</span>}</td>
                      <td className="num">{h.players}</td>
                      <td className="num">{fmt(h.staked)}</td>
                      <td className="num">{fmt(h.returned)}</td>
                      <td className="num">
                        <Net value={h.houseNet} />
                      </td>
                      <td>
                        <LeverTag lever={h.lever} steered={h.steered} />
                        {h.drawn ? (
                          <span className="tp-dim">
                            {' '}
                            RNG <Faces dice={h.drawn.dice} size="xs" />
                          </span>
                        ) : null}
                      </td>
                    </tr>
                  ))}
                  {shownHistory.length === 0 ? (
                    <tr>
                      <td colSpan={9} className="tp-empty-row">
                        Không có ván nào khớp bộ lọc.
                      </td>
                    </tr>
                  ) : null}
                </tbody>
              </table>
            </div>
          )}
          <p className="tp-hint">
            Hạt đỏ Tài, xanh Xỉu, vàng Bão (số là tổng điểm) · viền cam: ván bị chỉnh (set hoặc auto thua)
            {hasBonus ? ' · nền vàng: ván có thưởng Thiềm Thừ' : ''} · chấm xanh: ván có người thật cược. Bấm một ván để xem chi tiết.
          </p>
        </section>

        {/* The lever log */}
        <section className="tp-card reveal d3">
          <Title kicker="30 lệnh gần nhất">Nhật ký chỉnh cầu</Title>
          <ul className="tp-log">
            {(table?.log ?? []).map((l: SicboOrder) => (
              <li key={l.id}>
                <Faces dice={l.dice} />
                <div>
                  {l.gn !== null ? (
                    <button type="button" className="tp-link" onClick={() => setDrawer(l.gn)}>
                      #{l.gn}
                    </button>
                  ) : (
                    <b>#—</b>
                  )}{' '}
                  {l.dice.join('-')} <BonusTag bonus={l.bonus} nameOf={nameOf} /> · <span className={`tp-orderstate s${l.status}`}>{ORDER_NAMES[l.status] ?? l.status}</span>
                  <div className="tp-dim">
                    {l.createdBy} · {timeText(l.createdAt)}
                    {l.appliedAt ? ` · áp ${timeText(l.appliedAt)}` : ''}
                    {l.reason ? ` · ${l.reason}` : ''}
                    {l.note ? ` · ghi chú: ${l.note}` : ''}
                  </div>
                </div>
              </li>
            ))}
            {(table?.log ?? []).length === 0 ? <li className="tp-dim">Chưa có lệnh nào.</li> : null}
          </ul>
        </section>

        {drawer !== null ? <RoundDrawer gameId={gameId} gn={drawer} onClose={closeDrawer} onExpired={onExpired} nameOf={nameOf} /> : null}

        <div className="tp-toasts" role="status">
          {toasts.map((t) => (
            <div key={t.id} className={`tp-toast ${t.kind}`}>
              {t.text}
            </div>
          ))}
        </div>
      </div>
    </ArtContext>
  )
}
