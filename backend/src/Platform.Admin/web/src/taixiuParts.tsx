import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { GameTable, TaiXiuBoard, TaiXiuDay, TaiXiuGate, TaiXiuPerson, TaiXiuRound } from './api'
import './taixiuParts.css'

// What Tài Xỉu 100's page and Tài Xỉu MD5's have truly alike: the round they read and the lever they pull, how a number runs, the dice
// picker, the bettors, the day, the rounds and one round's drawer. Their shape is taixiuParts.css (txp-…); their colours are the page's
// own, set as custom properties on its root (gameresult.css, taixiumd5.css), as are its stage and its road.

// The dice are one set of pictures for both pages (public/taixiu/SOURCES.md).
export const ART = '/taixiu/'
export const STATUS: Record<number, string> = { 1: 'Đang cược', 2: 'Đang trả thưởng', 3: 'Đã trả thưởng', 4: 'Đã huỷ', 5: 'Tạm dừng' }
export const CLOSING_MS = 5000
// The host allows 60 requests a minute from an address: the board every 2 s, the day every 15 s and on a new result.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
const STALE_MS = 9000

export type Triple = [number, number, number]
export type Picked = [number | null, number | null, number | null]
export type Side = 1 | 2

export const SIDE_NAMES: Record<number, string> = { 1: 'Tài', 2: 'Xỉu' }

export function sideOf(total: number): Side {
  return total > 10 ? 1 : 2
}

export function tripleOf(r: { die1: number | null; die2: number | null; die3: number | null } | null | undefined): Triple | null {
  return r && r.die1 !== null && r.die2 !== null && r.die3 !== null ? [r.die1, r.die2, r.die3] : null
}

export function sum(dice: Triple): number {
  return dice[0] + dice[1] + dice[2]
}

function randInt(lo: number, hi: number): number {
  return lo + Math.floor(Math.random() * (hi - lo + 1))
}

// A random valid triple of a side, never three alike (those are the jackpot's patterns): Tài 11–17, Xỉu 4–10.
export function diceForSide(side: Side): Triple {
  const total = side === 1 ? randInt(11, 17) : randInt(4, 10)
  let faces: Triple = [1, 1, 1]
  for (let i = 0; i < 12; i += 1) {
    const d1 = randInt(Math.max(1, total - 12), Math.min(6, total - 2))
    const rem = total - d1
    const d2 = randInt(Math.max(1, rem - 6), Math.min(6, rem - 1))
    faces = [d1, d2, rem - d2]
    if (!(faces[0] === faces[1] && faces[1] === faces[2])) break
  }
  return faces
}

// ---- Numbers ----

export function fmt(n: number): string {
  return Math.round(n).toLocaleString('vi-VN')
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
  return `${sign}${fmt(a)}`
}

export function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}

export function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v))
}

export function timeText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}

// ---- Motion ----

const LESS_MOTION = '(prefers-reduced-motion: reduce)'

// Still when the machine asks for less motion, and while the tab is hidden.
export function useStill(): boolean {
  const read = (): boolean => window.matchMedia(LESS_MOTION).matches || document.hidden
  const [still, setStill] = useState(read)
  useEffect(() => {
    const m = window.matchMedia(LESS_MOTION)
    const on = (): void => setStill(read())
    m.addEventListener('change', on)
    document.addEventListener('visibilitychange', on)
    return () => {
      m.removeEventListener('change', on)
      document.removeEventListener('visibilitychange', on)
    }
  }, [])
  return still
}

// A number that runs to its new value instead of jumping (ease-out).
export function useTween(value: number, still: boolean, ms = 700): number {
  const [shown, setShown] = useState(value)
  const at = useRef(value)
  useEffect(() => {
    const from = at.current
    if (still || from === value) {
      at.current = value
      setShown(value)
      return
    }
    const start = performance.now()
    let frame = 0
    const step = (t: number): void => {
      const p = clamp((t - start) / ms, 0, 1)
      at.current = from + (value - from) * (1 - Math.pow(1 - p, 3))
      setShown(at.current)
      if (p < 1) frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [value, ms, still])
  return shown
}

export function Money({ value, still }: { value: number; still: boolean }): ReactNode {
  return <>{fmt(useTween(value, still))}</>
}

export function Net({ value, still }: { value: number; still?: boolean }): ReactNode {
  return <span className={`txp-net ${netClass(value)}`}>{signed(useTween(value, still ?? true))}</span>
}

// ---- The dice picker: three dice, one of them being set; a face tapped goes on it and the next one is up ----

export function DicePicker({ value, onChange }: { value: Picked; onChange: (next: Picked) => void }): ReactNode {
  const [at, setAt] = useState(0)
  return (
    <div className="txp-picker">
      <div className="txp-dice">
        {value.map((face, i) => (
          <button
            key={i}
            type="button"
            className={`txp-die${i === at ? ' on' : ''}`}
            aria-pressed={i === at}
            aria-label={`Xúc xắc ${i + 1}: ${face ?? 'chưa chọn'}`}
            onClick={() => setAt(i)}
          >
            {face !== null ? <img key={face} src={`${ART}dice-${face}.png`} alt="" draggable={false} /> : <b>?</b>}
            <small>Viên {i + 1}</small>
          </button>
        ))}
      </div>
      <div className="txp-faces" role="group" aria-label={`Mặt của viên ${at + 1}`}>
        {[1, 2, 3, 4, 5, 6].map((face) => (
          <button
            key={face}
            type="button"
            className={`txp-face${value[at] === face ? ' on' : ''}`}
            aria-label={`Viên ${at + 1} mặt ${face}`}
            onClick={() => {
              onChange(value.map((v, i) => (i === at ? face : v)) as Picked)
              setAt((at + 1) % 3)
            }}
          >
            <img src={`${ART}dice-${face}.png`} alt="" draggable={false} />
          </button>
        ))}
      </div>
    </div>
  )
}

// ---- The results, oldest first ----

export type RoadRound = { sid: number; dice: Triple; mark?: string }

// The run the road ends on.
export function streakOf(rounds: RoadRound[]): { side: Side; length: number } | null {
  const last = rounds[rounds.length - 1]
  if (!last) return null
  const side = sideOf(sum(last.dice))
  let length = 0
  for (let i = rounds.length - 1; i >= 0 && sideOf(sum(rounds[i].dice)) === side; i -= 1) length += 1
  return { side, length }
}

// ---- Who a player is: the owner's own label (the player directory's names), not what they are called ----

const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

export function PersonName({ person }: { person: { name: string; username: string; effLabel: number } }): ReactNode {
  const label = LABELS[person.effLabel] ?? LABELS[1]
  return (
    <span className="txp-who">
      <span className={`tag ${label.cls}`}>{label.name}</span>
      <b>{person.username}</b>
      {person.name !== person.username ? <small>{person.name}</small> : null}
    </span>
  )
}

// ---- Toasts ----

export type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

export function useToasts(): { toasts: Toast[]; toast: (kind: Toast['kind'], text: string) => void } {
  const [toasts, setToasts] = useState<Toast[]>([])
  const ids = useRef(0)
  function toast(kind: Toast['kind'], text: string): void {
    const id = (ids.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }
  return { toasts, toast }
}

export function Toasts({ list }: { list: Toast[] }): ReactNode {
  return (
    <div className="toasts" role="status" aria-live="polite">
      {list.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
    </div>
  )
}

// ---- The page: what both read, and the lever both pull ----

export type Phase = 'wait' | 'bet' | 'roll' | 'result' | 'void' | 'frozen'
const NO_DICE: Picked = [null, null, null]

export interface TaiXiuPage {
  board: TaiXiuBoard | null
  day: TaiXiuDay | null
  // The portal does not serve the game.
  missing: boolean
  stale: boolean
  still: boolean
  round: TaiXiuBoard['round']
  live: TaiXiuBoard['live']
  last: TaiXiuRound | null
  pending: GameTable['pending']
  open: boolean
  // Of the round on the stage: the one on the table or, between a settlement and the next open, the one that has just ended.
  shown: { sid: number; status: number } | null
  phase: Phase
  dice: Triple | null
  winner: Side | null
  gates: TaiXiuGate[] | undefined
  net: number | null
  // Of the round taking bets: what is left, and that part of the whole; of one being paid: what is left before the next.
  leftMs: number
  part: number
  nextMs: number | null
  // Every result known, oldest first.
  road: RoadRound[]
  picked: Picked
  setPicked: (next: Picked) => void
  busy: boolean
  setBusy: (busy: boolean) => void
  set: (dice: Triple) => Promise<void>
  clear: () => Promise<void>
  reread: () => Promise<void>
  toasts: Toast[]
  toast: (kind: Toast['kind'], text: string) => void
}

// aside: what else the page says when a result is set.
export function useTaiXiu(gid: number, onExpired: () => void, aside = ''): TaiXiuPage {
  const [board, setBoard] = useState<TaiXiuBoard | null>(null)
  const [day, setDay] = useState<TaiXiuDay | null>(null)
  const [missing, setMissing] = useState(false)
  const [skew, setSkew] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [heardAt, setHeardAt] = useState(0)
  const [picked, setPicked] = useState<Picked>(NO_DICE)
  const [busy, setBusy] = useState(false)
  const { toasts, toast } = useToasts()
  const still = useStill()

  const reread = useCallback(async (): Promise<void> => {
    const sent = Date.now()
    const r = await api.getTaiXiuBoard(gid).catch(() => null)
    if (r === null) return
    if (r.ok) {
      const got = Date.now()
      setBoard(r.value)
      setSkew(new Date(r.value.now).getTime() - (sent + got) / 2)
      setHeardAt(got)
      setMissing(false)
    } else if (r.status === 401) onExpired()
    else if (r.status === 404) setMissing(true)
  }, [gid, onExpired])

  const readDay = useCallback(async (): Promise<void> => {
    const r = await api.getTaiXiuDay(gid).catch(() => null)
    if (r === null) return
    if (r.ok) setDay(r.value)
    else if (r.status === 401) onExpired()
  }, [gid, onExpired])

  useEffect(() => {
    void reread()
    const h = window.setInterval(() => void reread(), POLL_MS)
    return () => window.clearInterval(h)
  }, [reread])

  const lastSid = board?.last?.sid
  useEffect(() => {
    void readDay()
    const h = window.setInterval(() => void readDay(), DAY_POLL_MS)
    return () => window.clearInterval(h)
  }, [readDay, lastSid])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(h)
  }, [])

  const road = useMemo<RoadRound[]>(() => {
    const all = new Map<number, RoadRound>()
    for (const h of board?.history ?? []) all.set(h.sid, { sid: h.sid, dice: [h.die1, h.die2, h.die3] })
    for (const r of day?.rounds ?? []) {
      const d = tripleOf(r)
      if (d && r.status === 3) all.set(r.sid, { sid: r.sid, dice: d, mark: r.pop ? 'm-pop' : r.set ? 'm-set' : undefined })
    }
    const l = board?.last
    const d = tripleOf(l)
    if (l && d && l.status === 3) all.set(l.sid, { sid: l.sid, dice: d, mark: l.pop?.status === 2 ? 'm-pop' : l.set ? 'm-set' : undefined })
    return [...all.values()].sort((a, b) => a.sid - b.sid).slice(-100)
  }, [board, day])

  async function set(faces: Triple): Promise<void> {
    setBusy(true)
    const r = await api.setGameResult(gid, faces[0], faces[1], faces[2], null)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt ${faces.join('-')} = ${sum(faces)} (${SIDE_NAMES[sideOf(sum(faces))]}) cho ván đang chạy.${aside}`)
      setPicked(NO_DICE)
      void reread()
    } else if (r.status === 401) onExpired()
    else if (r.error === 'real_bettor') toast('err', 'Có USER thật (chưa đánh dấu TEST) đang cược — không đặt được. Đánh dấu tài khoản đó là TEST rồi thử lại.')
    else if (r.error === 'disabled') toast('err', 'Chỉnh cầu chỉ chạy khi đăng ký đang đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clear(): Promise<void> {
    setBusy(true)
    const r = await api.clearGameResult(gid)
    setBusy(false)
    if (r.ok) {
      toast('info', 'Đã huỷ kết quả đặt trước.')
      void reread()
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  const round = board?.round ?? null
  const live = board?.live && round && board.live.sid === round.sid ? board.live : null
  const last = board?.last ?? null
  const open = round?.status === 1
  const serverNow = now + skew
  const leftMs = open ? Math.max(0, new Date(round.closesAt).getTime() - serverNow) : 0
  const lengthMs = open ? Math.max(1, new Date(round.closesAt).getTime() - new Date(round.opensAt).getTime()) : 1
  const shown = round ?? last
  const dice = tripleOf(shown)
  const phase: Phase = !shown ? 'wait'
    : shown.status === 1 ? 'bet'
    : shown.status === 4 ? 'void'
    : shown.status === 5 ? 'frozen'
    : dice ? 'result' : 'roll'
  return {
    board, day, missing, still, round, live, last, open, shown, phase, dice, road, picked, setPicked, busy, setBusy, set, clear, reread, toasts, toast, leftMs,
    stale: heardAt > 0 && now - heardAt > STALE_MS,
    pending: board?.pending ?? null,
    winner: phase === 'result' && dice ? sideOf(sum(dice)) : null,
    gates: round ? live?.gates : last?.gates,
    net: round ? live?.net ?? null : last ? roundNet(last) : null,
    part: clamp(leftMs / lengthMs, 0, 1),
    nextMs: round?.status === 2 && live?.closedAt ? new Date(live.closedAt).getTime() + live.payMs - serverNow : null,
  }
}

// Where the round stands, in words.
export function statusWords(page: TaiXiuPage): string {
  const { phase, shown, round, board, leftMs, nextMs } = page
  const ended = round === null
  switch (phase) {
    case 'wait': return board === null ? 'Đang tải…' : 'Chưa có ván nào'
    case 'bet': return leftMs > CLOSING_MS ? STATUS[1] : leftMs > 0 ? 'Sắp khoá cược' : 'Đang khoá cược'
    case 'roll': return 'Đang mở kết quả'
    case 'result': return ended ? 'Chờ ván mới' : nextMs !== null && nextMs > 0 ? `${STATUS[2]}, còn ${Math.ceil(nextMs / 1000)}s` : STATUS[shown?.status ?? 2]
    default: return `${STATUS[shown?.status ?? 4]}${ended ? ', chờ ván mới' : ''}`
  }
}

export function LiveMark({ page }: { page: TaiXiuPage }): ReactNode {
  return (
    <span className={`txp-live${page.stale ? ' stale' : ''}`} role="status">
      <i />{page.board === null ? 'Đang tải…' : page.stale ? 'Mất kết nối, số liệu cũ' : 'Trực tiếp'}
    </span>
  )
}

// ---- The gates ----

export function gateClass(side: number): string {
  return side === 1 ? 'tai' : 'xiu'
}

export function gateOf(gates: TaiXiuGate[] | undefined, side: Side): TaiXiuGate {
  return gates?.find((g) => g.side === side) ?? { side, realStake: 0, realPlayers: 0, realBets: 0, crowdStake: 0, crowdPlayers: 0 }
}

// What a round left the house of its real players' stakes; the jackpot is its own pool's money and is told apart.
export function roundNet(r: TaiXiuRound): number {
  return r.people.reduce((s, p) => s + p.stake - (p.refund ?? 0) - (p.payout ?? 0), 0)
}

// A gate's money: the real players', the crowd's, both; and the house's — while bets are open, were this side to win; closed, on the side
// that won, what it kept.
export function GateFigures({ side, page }: { side: Side; page: TaiXiuPage }): ReactNode {
  const { still, net } = page
  const gate = gateOf(page.gates, side)
  const house = page.live?.house ? (side === 1 ? page.live.house.tai : page.live.house.xiu) : null
  const won = page.winner === side
  return (
    <>
      <div className="txp-real">
        <small>Tiền thật · {gate.realPlayers} người</small>
        <b className="num"><Money value={gate.realStake} still={still} /></b>
      </div>
      <dl className="txp-crowd">
        <div><dt>Tiền ảo · {fmt(gate.crowdPlayers)}</dt><dd className="num"><Money value={gate.crowdStake} still={still} /></dd></div>
        <div><dt>Cả cửa · {fmt(gate.realPlayers + gate.crowdPlayers)}</dt><dd className="num"><Money value={gate.realStake + gate.crowdStake} still={still} /></dd></div>
      </dl>
      <div className="txp-house">
        <small>{house !== null ? `Nhà cái nếu ra ${SIDE_NAMES[side]}` : won ? 'Nhà cái ván này' : 'Nhà cái'}</small>
        <b className="num">{house !== null ? <Net value={house} still={still} /> : won && net !== null ? <Net value={net} still={still} /> : '—'}</b>
      </div>
    </>
  )
}

export function Ratio({ gates }: { gates: TaiXiuGate[] | undefined }): ReactNode {
  const tai = gateOf(gates, 1)
  const xiu = gateOf(gates, 2)
  const taiAll = tai.realStake + tai.crowdStake
  const all = taiAll + xiu.realStake + xiu.crowdStake
  const part = all > 0 ? taiAll / all : 0.5
  const pct = Math.round(part * 100)
  return (
    <div className="txp-ratio">
      <span className="num">Tài {pct}%</span>
      <span className="txp-bar" role="img" aria-label={`Tài ${pct}%, Xỉu ${100 - pct}% tiền cược`}><i style={{ transform: `scaleX(${part})` }} /></span>
      <span className="num">{100 - pct}% Xỉu</span>
    </div>
  )
}

// Three dice: rolling while the result is on its way, then landing one after the other.
export function ThreeDice({ dice }: { dice: Triple | null }): ReactNode {
  return (
    <div className={`txp-three${dice ? ' landed' : ''}`} role="img" aria-label={dice ? `Xúc xắc ${dice.join(', ')}` : 'Đang lắc'}>
      {[0, 1, 2].map((i) => (
        <span key={i} className={`txp-cube d${i}`}>
          <span className="txp-rolling"><img src={`${ART}dice-roll.png`} alt="" /></span>
          {dice ? <img className="txp-landed" src={`${ART}dice-${dice[i]}.png`} alt="" /> : null}
        </span>
      ))}
    </div>
  )
}

// ---- The lever ----

export function CardHead({ title, sub }: { title: string; sub?: ReactNode }): ReactNode {
  return <div className="txp-head"><h2>{title}</h2>{sub ? <span className="txp-dim">{sub}</span> : null}</div>
}

function MiniDice({ dice }: { dice: Triple }): ReactNode {
  return <span className="txp-mini">{dice.map((face, i) => <img key={i} src={`${ART}dice-${face}.png`} alt={String(face)} />)}</span>
}

// Two taps: a side (which lays random dice of it, never three alike) or each die, then the button that says what it will set.
export function SetResult({ page, hint }: { page: TaiXiuPage; hint: ReactNode }): ReactNode {
  const { picked, setPicked: onPick, busy, open, round, pending } = page
  const ready = picked.every((v) => v !== null)
  const dice = ready ? (picked as Triple) : null
  const total = dice ? sum(dice) : null
  const side = total !== null ? sideOf(total) : null
  return (
    <section className="txp-card" aria-label="Đặt kết quả">
      <CardHead title="Đặt kết quả" sub={open ? `cho ván #${round?.sid}` : 'chờ ván mở'} />
      {pending ? (
        <div className="txp-pending">
          <MiniDice dice={[pending.die1, pending.die2, pending.die3]} />
          <span>
            <b>Đang đặt {pending.die1}-{pending.die2}-{pending.die3} = {pending.die1 + pending.die2 + pending.die3} ({SIDE_NAMES[sideOf(pending.die1 + pending.die2 + pending.die3)]})</b>
            <small>bởi {pending.createdBy} lúc {timeText(pending.createdAt)}{pending.note ? ` · ${pending.note}` : ''}</small>
          </span>
          <button type="button" className="btn sm" disabled={busy} onClick={() => void page.clear()}>Huỷ đặt</button>
        </div>
      ) : null}
      <div className="txp-two">
        {([1, 2] as const).map((s) => (
          <button key={s} type="button" className={`txp-gatebtn ${gateClass(s)}${side === s ? ' on' : ''}`} aria-pressed={side === s} onClick={() => onPick(diceForSide(s))}>
            {SIDE_NAMES[s]}<small>{side === s ? 'bấm lại để đổi số' : s === 1 ? 'ngẫu nhiên 11–17' : 'ngẫu nhiên 4–10'}</small>
          </button>
        ))}
      </div>
      <DicePicker value={picked} onChange={onPick} />
      <button
        type="button"
        className={`txp-gatebtn txp-set ${side !== null ? gateClass(side) : 'none'}`}
        disabled={busy || !open || dice === null}
        onClick={() => { if (dice) void page.set(dice) }}
      >
        {dice === null || side === null ? 'Chọn cửa hoặc đủ ba viên' : `${pending ? 'Đổi sang' : 'Đặt'} ${SIDE_NAMES[side]} ${dice.join('-')} = ${total}`}
      </button>
      <p className="txp-hint">{open || page.board === null ? hint : 'Chỉ đặt được khi có ván đang cược.'}</p>
    </section>
  )
}

// ---- The bettors, the day, the rounds ----

type Line = { id: number; name: string; username: string; effLabel: number; stake: number; more: ReactNode }

// after: what a round of this game does with a bet beside paying it.
export function Bettors({ page, after }: { page: TaiXiuPage; after: string }): ReactNode {
  const { board, last, still } = page
  const [tab, setTab] = useState<'now' | 'last'>('now')
  const nowOf = (side: Side): Line[] => (board?.bettors ?? []).filter((b) => b.side === side).map((b) => ({
    ...b,
    more: <><span>IP {b.ip ?? '—'}</span><span>Số dư {fmt(b.balance)}</span><span>Lỗ lãi <Net value={b.pnl} /></span></>,
  }))
  const lastOf = (side: Side): Line[] => (last?.people ?? []).filter((p) => p.side === side).map((p) => ({ ...p, more: <Outcome person={p} /> }))
  const of = tab === 'now' ? nowOf : lastOf
  return (
    <section className="txp-card" aria-label="Người cược">
      <div className="txp-head">
        <h2>Người cược</h2>
        <div className="txp-tabs" role="group" aria-label="Ván">
          <button type="button" aria-pressed={tab === 'now'} onClick={() => setTab('now')}>Ván này</button>
          <button type="button" aria-pressed={tab === 'last'} onClick={() => setTab('last')}>Ván vừa xong{last ? ` #${last.sid}` : ''}</button>
        </div>
      </div>
      <div className="txp-people">
        {([1, 2] as const).map((side) => <People key={`${tab}-${side}`} side={side} lines={of(side)} still={still} />)}
      </div>
      <p className="txp-hint">Chỉ người chơi thật và tài khoản marketing. {tab === 'now' ? 'Lỗ lãi: trọn đời của tài khoản.' : after}</p>
    </section>
  )
}

function People({ side, lines, still }: { side: Side; lines: Line[]; still: boolean }): ReactNode {
  return (
    <div className={`txp-side ${gateClass(side)}`}>
      <div className="txp-sidehead"><b>{SIDE_NAMES[side]}</b><span>{lines.length} người</span><b className="num"><Money value={lines.reduce((s, l) => s + l.stake, 0)} still={still} /></b></div>
      {lines.length === 0 ? <p className="txp-empty">Không có người chơi</p> : (
        <ul>
          {lines.map((l) => (
            <li key={l.id}>
              <PersonName person={l} />
              <b className="num">{fmt(l.stake)}</b>
              <div className="txp-more">{l.more}</div>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

function Outcome({ person }: { person: TaiXiuPerson }): ReactNode {
  if (person.refund === null || person.payout === null) return <span>Chờ khoá cược</span>
  return (
    <>
      <span>Hoàn {fmt(person.refund)}</span>
      <span>Nhận {fmt(person.payout)}</span>
      {person.jackpot > 0 ? <span className="txp-gold">Hũ {fmt(person.jackpot)}</span> : null}
      <span>Lãi ván <Net value={person.refund + person.payout + person.jackpot - person.stake} /></span>
    </>
  )
}

// jackpot: the game has one.
export function Today({ page, jackpot }: { page: TaiXiuPage; jackpot: boolean }): ReactNode {
  const { still } = page
  const d = page.day?.day
  return (
    <section className="txp-card" aria-label="Hôm nay">
      <CardHead title="Hôm nay" sub="tiền của người chơi thật" />
      {!d ? <p className="txp-empty">Đang tải…</p> : (
        <dl className="txp-kpis">
          <div className="wide"><dt>Nhà cái giữ</dt><dd className="num"><Net value={d.staked - d.returned} still={still} /></dd></div>
          <div><dt>Cược</dt><dd className="num" title={fmt(d.staked)}>{compact(d.staked)}</dd></div>
          <div><dt>Hoàn và trả</dt><dd className="num" title={fmt(d.returned)}>{compact(d.returned)}</dd></div>
          {jackpot ? <div><dt>Hũ trả người thật</dt><dd className="num" title={fmt(d.jackpotPaid)}>{compact(d.jackpotPaid)}</dd></div> : null}
          <div><dt>Người chơi</dt><dd className="num">{fmt(d.players)}</dd></div>
          <div><dt>Ván có người thật</dt><dd className="num">{fmt(d.realRounds)} / {fmt(d.rounds)}</dd></div>
          <div><dt>Tài / Xỉu</dt><dd className="num">{fmt(d.tai)} / {fmt(d.rounds - d.tai)}</dd></div>
          {jackpot
            ? <div><dt>Đặt kết quả / nổ hũ</dt><dd className="num">{fmt(d.set)} / {fmt(d.pops)}</dd></div>
            : <div><dt>Ván đặt kết quả</dt><dd className="num">{fmt(d.set)}</dd></div>}
        </dl>
      )}
    </section>
  )
}

const FILTERS = [
  { key: 'all', name: 'Tất cả' },
  { key: 'real', name: 'Có người cược' },
  { key: 'set', name: 'Đặt kết quả' },
  { key: 'pop', name: 'Nổ hũ' },
] as const
type FilterKey = (typeof FILTERS)[number]['key']
type DayRound = TaiXiuDay['rounds'][number]
const PAGE = 20

function keep(r: DayRound, filter: FilterKey): boolean {
  return filter === 'all' || (filter === 'real' ? r.players > 0 : filter === 'set' ? r.set : r.pop !== null)
}

export function History({ page, jackpot, onOpen }: { page: TaiXiuPage; jackpot: boolean; onOpen: (sid: number) => void }): ReactNode {
  const rounds = page.day?.rounds ?? null
  const [filter, setFilter] = useState<FilterKey>('all')
  const [shown, setShown] = useState(PAGE)
  const kept = (rounds ?? []).filter((r) => keep(r, filter))
  return (
    <section className="txp-card" aria-label="Lịch sử ván">
      <div className="txp-head">
        <h2>Lịch sử ván</h2>
        <div className="txp-tabs" role="group" aria-label="Lọc">
          {FILTERS.filter((f) => jackpot || f.key !== 'pop').map((f) => <button key={f.key} type="button" aria-pressed={filter === f.key} onClick={() => { setFilter(f.key); setShown(PAGE) }}>{f.name}</button>)}
        </div>
      </div>
      {rounds === null ? <p className="txp-empty">Đang tải…</p> : kept.length === 0 ? <p className="txp-empty">Không có ván nào trong 100 ván gần nhất.</p> : (
        <ul className="txp-rounds">
          {kept.slice(0, shown).map((r) => {
            const dice = tripleOf(r)
            const side = dice ? sideOf(sum(dice)) : null
            return (
              <li key={r.sid}>
                <button type="button" onClick={() => onOpen(r.sid)}>
                  <span className={`txp-total num ${side && r.status === 3 ? gateClass(side) : 'none'}`}>{dice && r.status === 3 ? sum(dice) : '–'}</span>
                  <span className="txp-what">
                    <b className="num">#{r.sid}</b>
                    <small>{timeText(r.endedAt)} · {r.status === 4 ? 'Đã huỷ' : dice?.join('-')}</small>
                  </span>
                  <span className="txp-marks">
                    {r.set ? <em className="set">Đặt kết quả</em> : null}
                    {r.pop ? <em className="pop">Nổ hũ {compact(r.pop.amount)}</em> : null}
                  </span>
                  <span className="txp-money">
                    {r.players > 0 ? <><b><Net value={r.stake - r.returned} /></b><small>{r.players} người · cược {compact(r.stake)}</small></> : <small>không có người thật</small>}
                  </span>
                </button>
              </li>
            )
          })}
        </ul>
      )}
      {kept.length > shown ? <button type="button" className="btn block" onClick={() => setShown(shown + PAGE * 2)}>Xem thêm ({kept.length - shown})</button> : null}
    </section>
  )
}

// One round whole. Escape, the back of the drawer or its button closes it; the focus goes back to what opened it.
// more: the lines only this game's rounds have.
export function RoundDrawer({ gid, sid, still, more, onClose, onExpired }: {
  gid: number
  sid: number
  still: boolean
  more: (round: TaiXiuRound) => ReactNode
  onClose: () => void
  onExpired: () => void
}): ReactNode {
  const [round, setRound] = useState<TaiXiuRound | null>(null)
  const [error, setError] = useState('')
  const box = useRef<HTMLDivElement>(null)
  const close = useRef(onClose)
  close.current = onClose

  useEffect(() => {
    let alive = true
    api.getTaiXiuRound(gid, sid).then(
      (r) => {
        if (!alive) return
        if (r.ok) setRound(r.value)
        else if (r.status === 401) onExpired()
        else setError(r.status === 404 ? 'Không tìm thấy ván này.' : 'Không đọc được ván này.')
      },
      () => { if (alive) setError('Không đọc được ván này.') },
    )
    return () => { alive = false }
  }, [gid, sid, onExpired])

  useEffect(() => {
    const before = document.activeElement
    box.current?.focus()
    const key = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') close.current()
      if (e.key !== 'Tab' || !box.current) return
      const stops = [...box.current.querySelectorAll<HTMLElement>('button, [tabindex="0"]')]
      const first = stops[0]
      const end = stops[stops.length - 1]
      const at = document.activeElement
      if (e.shiftKey && (at === first || at === box.current)) { e.preventDefault(); end?.focus() }
      else if (!e.shiftKey && at === end) { e.preventDefault(); first?.focus() }
    }
    document.addEventListener('keydown', key)
    return () => {
      document.removeEventListener('keydown', key)
      if (before instanceof HTMLElement) before.focus()
    }
  }, [])

  const dice = tripleOf(round)
  const side = dice ? sideOf(sum(dice)) : null
  return (
    <div className="txp-back" onClick={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <aside className="txp-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${sid}`} ref={box} tabIndex={-1}>
        <div className="txp-head"><h2>Ván <span className="num">#{sid}</span></h2><button type="button" className="btn sm" onClick={onClose}>Đóng</button></div>
        {round === null ? <p className="txp-empty">{error || 'Đang tải…'}</p> : (
          <>
            <div className={`txp-result ${side ? gateClass(side) : 'none'}`}>
              {dice ? <MiniDice dice={dice} /> : null}
              <b>{side && dice ? `${SIDE_NAMES[side]} ${sum(dice)}` : STATUS[round.status]}</b>
              <small>{STATUS[round.status]} · khoá {timeText(round.closesAt)}{round.endedAt ? ` · xong ${timeText(round.endedAt)}` : ''}</small>
            </div>
            <dl className="txp-facts">
              {([1, 2] as const).map((s) => {
                const g = gateOf(round.gates, s)
                return <div key={s}><dt>{SIDE_NAMES[s]}</dt><dd><b className="num">{fmt(g.realStake)}</b> thật ({g.realPlayers} người)<br />{round.crowdKnown === false ? <span className="txp-dim">tiền ảo không lưu lại</span> : <><span className="txp-dim num">{fmt(g.crowdStake)}</span> <span className="txp-dim">ảo ({fmt(g.crowdPlayers)})</span></>}</dd></div>
              })}
              <div><dt>Nhà cái ván này</dt><dd><Net value={roundNet(round)} /></dd></div>
              <div><dt>Đặt kết quả</dt><dd>{round.set ? <>{round.set.die1}-{round.set.die2}-{round.set.die3} · bởi {round.set.by} lúc {timeText(round.set.at)}{round.set.note ? ` · ${round.set.note}` : ''}</> : 'Không, xúc xắc tự ra'}</dd></div>
              {more(round)}
            </dl>
            <div className="txp-people one">
              {([1, 2] as const).map((s) => <People key={s} side={s} still={still} lines={round.people.filter((p) => p.side === s).map((p) => ({ ...p, more: <Outcome person={p} /> }))} />)}
            </div>
          </>
        )}
      </aside>
    </div>
  )
}
