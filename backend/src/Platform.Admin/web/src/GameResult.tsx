import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { TaiXiuBoard, TaiXiuDay, TaiXiuGate, TaiXiuPerson, TaiXiuRound } from './api'
import {
  DicePicker, Money, Net, PersonName, Road, SIDE_NAMES, Toasts,
  clamp, compact, diceForSide, fmt, sideOf, streakOf, sum, timeText, tripleOf, useStill, useToasts,
} from './taixiuParts'
import type { Picked, RoadRound, Side, Triple } from './taixiuParts'
import './gameresult.css'

// Chỉnh cầu — Tài Xỉu (gid 100): the round on the client's own plate, the two gates with the real money, the crowd's and what the house
// keeps if each wins, the set result in two taps, the jackpot's pop, the roads, who bets, the business day and the rounds. A result set and
// a pop asked both wait for the close of the round taking bets; a round holds no dice before its close, so nothing here shows them earlier.
// The auto-lose is set on its own page alone. The pictures are the client's (public/taixiu/SOURCES.md).
const GID = 100
// The host allows 60 requests a minute from an address: the board every 2 s, the day every 15 s and on a new result.
const POLL_MS = 2000
const DAY_POLL_MS = 15000
const STALE_MS = 9000
const CLOSING_MS = 5000
const ART = '/taixiu/'

const STATUS: Record<number, string> = { 1: 'Đang cược', 2: 'Đang trả thưởng', 3: 'Đã trả thưởng', 4: 'Đã huỷ', 5: 'Tạm dừng' }
// The virtual jackpot (V577): a pop is asked on a side and lays its pattern when the round closes. No other round pops, whatever its dice.
const POP_DICE: Record<number, string> = { 1: '6-6-6', 2: '1-1-1' }
const ASK_STATUS: Record<number, string> = { 1: 'Chờ khoá ván', 2: 'Đã nổ', 3: 'Đã huỷ' }
const WORDS: Record<number, string> = { 1: 'word-tai.png', 2: 'word-xiu.png' }

const FILTERS = [
  { key: 'all', name: 'Tất cả' },
  { key: 'real', name: 'Có người cược' },
  { key: 'set', name: 'Đặt kết quả' },
  { key: 'pop', name: 'Nổ hũ' },
] as const
type FilterKey = (typeof FILTERS)[number]['key']
type DayRound = TaiXiuDay['rounds'][number]
type Phase = 'wait' | 'bet' | 'roll' | 'result' | 'void' | 'frozen'

const NO_DICE: Picked = [null, null, null]

function gateClass(side: number): string {
  return side === 1 ? 'tai' : 'xiu'
}

function gateOf(gates: TaiXiuGate[] | undefined, side: Side): TaiXiuGate {
  return gates?.find((g) => g.side === side) ?? { side, realStake: 0, realPlayers: 0, realBets: 0, crowdStake: 0, crowdPlayers: 0 }
}

// What a round left the house of its real players' stakes; the jackpot is its own pool's money and is told apart.
function roundNet(r: TaiXiuRound): number {
  return r.people.reduce((s, p) => s + p.stake - (p.refund ?? 0) - (p.payout ?? 0), 0)
}

export default function GameResultPage({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<TaiXiuBoard | null>(null)
  const [day, setDay] = useState<TaiXiuDay | null>(null)
  const [skew, setSkew] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [heardAt, setHeardAt] = useState(0)
  const [picked, setPicked] = useState<Picked>(NO_DICE)
  const [busy, setBusy] = useState(false)
  const [asking, setAsking] = useState<{ gate: Side; sid: number } | null>(null)
  const [drawer, setDrawer] = useState<number | null>(null)
  const { toasts, toast } = useToasts()
  const still = useStill()

  const readBoard = useCallback(async (): Promise<void> => {
    const sent = Date.now()
    const r = await api.getTaiXiuBoard(GID).catch(() => null)
    if (r === null) return
    if (r.ok) {
      const got = Date.now()
      setBoard(r.value)
      setSkew(new Date(r.value.now).getTime() - (sent + got) / 2)
      setHeardAt(got)
    } else if (r.status === 401) onExpired()
  }, [onExpired])

  const readDay = useCallback(async (): Promise<void> => {
    const r = await api.getTaiXiuDay(GID).catch(() => null)
    if (r === null) return
    if (r.ok) setDay(r.value)
    else if (r.status === 401) onExpired()
  }, [onExpired])

  useEffect(() => {
    void readBoard()
    const h = window.setInterval(() => void readBoard(), POLL_MS)
    return () => window.clearInterval(h)
  }, [readBoard])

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

  const round = board?.round ?? null
  const live = board?.live && round && board.live.sid === round.sid ? board.live : null
  const last = board?.last ?? null
  const jackpot = board?.jackpot ?? null
  const pending = board?.pending ?? null
  const open = round?.status === 1
  const serverNow = now + skew
  const leftMs = open ? Math.max(0, new Date(round.closesAt).getTime() - serverNow) : 0
  const lengthMs = open ? Math.max(1, new Date(round.closesAt).getTime() - new Date(round.opensAt).getTime()) : 1
  const nextMs = round?.status === 2 && live?.closedAt ? new Date(live.closedAt).getTime() + live.payMs - serverNow : null
  const stale = heardAt > 0 && now - heardAt > STALE_MS

  // Between a settlement and the next open the table is empty: the stage keeps the round that has just ended.
  const shown = round ?? last
  const dice = tripleOf(shown)
  const phase: Phase = !shown ? 'wait'
    : shown.status === 1 ? 'bet'
    : shown.status === 4 ? 'void'
    : shown.status === 5 ? 'frozen'
    : dice ? 'result' : 'roll'
  const gates = round ? live?.gates : last?.gates
  const net = round ? live?.net ?? null : last ? roundNet(last) : null
  const armed = jackpot?.asks?.find((a) => a.status === 1 && round !== null && a.gn === round.sid) ?? null
  const popped = jackpot?.asks?.find((a) => a.status === 2 && shown !== null && a.gn === shown.sid) ?? null
  const jackpotGate = (armed ?? popped)?.gate ?? null
  // The confirmation belongs to the round it was opened on.
  const confirming = asking !== null && open && asking.sid === round.sid ? asking.gate : null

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

  async function doSet(faces: Triple): Promise<void> {
    setBusy(true)
    const r = await api.setGameResult(GID, faces[0], faces[1], faces[2], null)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt ${faces.join('-')} = ${sum(faces)} (${SIDE_NAMES[sideOf(sum(faces))]}) cho ván đang chạy.`)
      setPicked(NO_DICE)
      void readBoard()
    } else if (r.status === 401) onExpired()
    else if (r.error === 'real_bettor') toast('err', 'Có USER thật (chưa đánh dấu TEST) đang cược — không đặt được. Đánh dấu tài khoản đó là TEST rồi thử lại.')
    else if (r.error === 'disabled') toast('err', 'Chỉnh cầu chỉ chạy khi đăng ký đang đóng.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function doClear(): Promise<void> {
    setBusy(true)
    const r = await api.clearGameResult(GID)
    setBusy(false)
    if (r.ok) {
      toast('info', 'Đã huỷ kết quả đặt trước.')
      void readBoard()
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function doPop(gate: Side): Promise<void> {
    setBusy(true)
    const r = await api.popJackpot(GID, gate, null)
    setBusy(false)
    setAsking(null)
    if (r.ok) {
      toast(r.value === 'asked' ? 'ok' : 'info', r.value === 'asked'
        ? `Đã hẹn nổ hũ cửa ${SIDE_NAMES[gate]} — ván đang chạy ra ${POP_DICE[gate]} khi khoá.`
        : 'Chưa nổ được (chưa có ván đang cược, đang đặt kết quả, hoặc ván đã có lệnh).')
      void readBoard()
    } else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', api.JACKPOT_OFF_WORDS)
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không nổ được hũ.')
  }

  return (
    <div className={`txr${still ? ' calm' : ''}`}>
      <header className="page-head">
        <div>
          <h1 className="page-title">Chỉnh cầu Tài Xỉu <span className="txr-dim">#100</span></h1>
          <p className="page-sub">Kết quả đặt trước và lệnh nổ hũ áp cho <b>ván đang chạy</b>, khi ván khoá cược.</p>
        </div>
        <span className={`txr-live${stale ? ' stale' : ''}`} role="status">
          <i />{board === null ? 'Đang tải…' : stale ? 'Mất kết nối, số liệu cũ' : 'Trực tiếp'}
        </span>
      </header>

      <section className={`txr-stage ${phase}${armed ? ' armed' : ''}${popped ? ' popped' : ''}`} aria-label="Ván trên bàn">
        {jackpotGate !== null ? <Glints /> : null}
        <GateCard side={1} gate={gateOf(gates, 1)} house={live?.house?.tai ?? null} net={net} won={phase === 'result' && dice !== null && sideOf(sum(dice)) === 1} dragon={jackpotGate === 1} still={still} />
        <div className="txr-centre">
          <div className="txr-sid num">{shown ? `#${shown.sid}` : '—'}</div>
          <Plate key={shown?.sid ?? 0} phase={phase} dice={dice} leftMs={leftMs} part={clamp(leftMs / lengthMs, 0, 1)} />
          <Verdict phase={phase} dice={dice} status={shown?.status ?? null} loaded={board !== null} leftMs={leftMs} nextMs={nextMs} ended={round === null && last !== null} />
        </div>
        <GateCard side={2} gate={gateOf(gates, 2)} house={live?.house?.xiu ?? null} net={net} won={phase === 'result' && dice !== null && sideOf(sum(dice)) === 2} dragon={jackpotGate === 2} still={still} />
        <Ratio gates={gates} />
        {armed ? (
          <p className="txr-banner"><b>Đã hẹn nổ hũ {SIDE_NAMES[armed.gate]}</b> · ván khoá là ra {POP_DICE[armed.gate]} · bởi {armed.askedBy}</p>
        ) : popped ? (
          <p className="txr-banner"><b>Nổ hũ {SIDE_NAMES[popped.gate]}</b> · {fmt(popped.amount ?? 0)} xu · người thật nhận {fmt(popped.realPaid)}</p>
        ) : null}
      </section>

      <div className="txr-controls">
        <section className="txr-card" aria-label="Đặt kết quả">
          <CardHead title="Đặt kết quả" sub={open ? `cho ván #${round.sid}` : 'chờ ván mở'} />
          {pending ? (
            <div className="txr-pending">
              <span className="txr-mini">{[pending.die1, pending.die2, pending.die3].map((f, i) => <img key={i} src={`${ART}dice-${f}.png`} alt={String(f)} />)}</span>
              <span>
                <b>Đang đặt {pending.die1}-{pending.die2}-{pending.die3} = {pending.die1 + pending.die2 + pending.die3} ({SIDE_NAMES[sideOf(pending.die1 + pending.die2 + pending.die3)]})</b>
                <small>bởi {pending.createdBy} lúc {timeText(pending.createdAt)}{pending.note ? ` · ${pending.note}` : ''}</small>
              </span>
              <button type="button" className="btn sm" disabled={busy} onClick={() => void doClear()}>Huỷ đặt</button>
            </div>
          ) : null}
          <SetResult picked={picked} busy={busy} open={open} replaces={pending !== null} onPick={setPicked} onSet={(d) => void doSet(d)} />
        </section>

        <section className="txr-card" aria-label="Hũ">
          <CardHead title="Hũ" sub={jackpot === null ? '' : jackpot.on ? <span className="pill ok">Đang chạy</span> : <span className="pill wait">Tắt</span>} />
          <div className="txr-pool">
            <img src={`${ART}gold.png`} alt="" />
            <div>
              <small>Quỹ hũ</small>
              <b className="num">{jackpot?.amount != null ? <Money value={jackpot.amount} still={still} /> : '—'}</b>
              {jackpot?.seed != null ? <small>mầm {fmt(jackpot.seed)}</small> : null}
            </div>
          </div>
          {confirming !== null ? (
            <div className="txr-confirm" role="alertdialog" aria-label="Xác nhận nổ hũ">
              <p><b>Nổ hũ cửa {SIDE_NAMES[confirming]} ở ván #{round?.sid}?</b> Ván ra {POP_DICE[confirming]} khi khoá, hũ chia cho người cược cửa {SIDE_NAMES[confirming]}.</p>
              <div className="txr-two">
                <button type="button" className="btn" disabled={busy} onClick={() => setAsking(null)}>Thôi</button>
                <button type="button" className={`txr-gatebtn ${gateClass(confirming)}`} disabled={busy} autoFocus onClick={() => void doPop(confirming)}>Nổ hũ {SIDE_NAMES[confirming]}</button>
              </div>
            </div>
          ) : (
            <div className="txr-two">
              {([1, 2] as const).map((gate) => (
                <button
                  key={gate}
                  type="button"
                  className={`txr-gatebtn ${gateClass(gate)}`}
                  disabled={busy || !open || jackpot?.on !== true || armed !== null}
                  onClick={() => { if (round) setAsking({ gate, sid: round.sid }) }}
                >
                  Nổ hũ {SIDE_NAMES[gate]}<small>{POP_DICE[gate]}</small>
                </button>
              ))}
            </div>
          )}
          <p className="txr-hint">
            {jackpot !== null && !jackpot.on ? api.JACKPOT_OFF_WORDS : 'Hũ chỉ nổ khi bấm ở đây. Ván tự ra 1-1-1 hoặc 6-6-6 thì hũ không nổ.'}
          </p>
          <Asks asks={jackpot?.asks ?? []} onOpen={setDrawer} />
        </section>
      </div>

      <section className="txr-card" aria-label="Soi cầu">
        <Roads rounds={road} onPick={setDrawer} />
      </section>

      <Bettors board={board} last={last} still={still} />
      <Today day={day} still={still} />
      <History rounds={day?.rounds ?? null} onOpen={setDrawer} />

      {drawer !== null ? <RoundDrawer key={drawer} sid={drawer} still={still} onClose={() => setDrawer(null)} onExpired={onExpired} /> : null}
      <Toasts list={toasts} />
    </div>
  )
}

function CardHead({ title, sub }: { title: string; sub?: ReactNode }): ReactNode {
  return <div className="txr-head"><h2>{title}</h2>{sub ? <span className="txr-dim">{sub}</span> : null}</div>
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage
// ---------------------------------------------------------------------------------------------------------------------------------

const RING = 2 * Math.PI * 48

// The plate, the dice on it, the bowl over them while the round takes bets, the countdown on the bowl and round it.
function Plate({ phase, dice, leftMs, part }: { phase: Phase; dice: Triple | null; leftMs: number; part: number }): ReactNode {
  const closing = phase === 'bet' && leftMs <= CLOSING_MS
  return (
    <div className={`txr-plate ${phase}${closing ? ' closing' : ''}`}>
      {phase === 'result' ? <img className="txr-rays" src={`${ART}rays.png`} alt="" /> : null}
      <img className="txr-dish" src={`${ART}plate.png`} alt="" />
      {phase === 'roll' || phase === 'result' ? (
        <div className="txr-dice" role="img" aria-label={dice ? `Xúc xắc ${dice.join(', ')}` : 'Đang lắc'}>
          {[0, 1, 2].map((i) => (
            <span key={i} className={`txr-die d${i}`}>
              <span className="txr-rolling"><img src={`${ART}dice-roll.png`} alt="" /></span>
              {dice ? <img className="txr-landed" src={`${ART}dice-${dice[i]}.png`} alt="" /> : null}
            </span>
          ))}
        </div>
      ) : null}
      <img className="txr-bowl" src={`${ART}bowl.png`} alt="" />
      {phase === 'bet' ? (
        <>
          <svg className="txr-ring" viewBox="0 0 100 100" aria-hidden="true">
            <circle className="track" cx="50" cy="50" r="48" />
            <circle className="left" cx="50" cy="50" r="48" strokeDasharray={RING} strokeDashoffset={RING * (1 - part)} transform="rotate(-90 50 50)" />
          </svg>
          <div className="txr-count num" role="timer" aria-label={`Còn ${Math.ceil(leftMs / 1000)} giây`}><b>{Math.ceil(leftMs / 1000)}</b><small>giây</small></div>
        </>
      ) : null}
    </div>
  )
}

function Verdict({ phase, dice, status, loaded, leftMs, nextMs, ended }: {
  phase: Phase
  dice: Triple | null
  status: number | null
  loaded: boolean
  leftMs: number
  nextMs: number | null
  ended: boolean
}): ReactNode {
  if (phase === 'result' && dice) {
    const total = sum(dice)
    const side = sideOf(total)
    return (
      <div className="txr-verdict">
        <img src={`${ART}${WORDS[side]}`} alt={SIDE_NAMES[side]} />
        <span className="num"><b>{total}</b><small>{dice.join('-')}</small></span>
        <em>{ended ? 'Chờ ván mới' : nextMs !== null && nextMs > 0 ? `${STATUS[2]}, còn ${Math.ceil(nextMs / 1000)}s` : STATUS[status ?? 2]}</em>
      </div>
    )
  }
  return (
    <div className="txr-verdict">
      <em>
        {!loaded ? 'Đang tải…'
          : phase === 'wait' ? 'Chưa có ván nào'
          : phase === 'bet' ? (leftMs > CLOSING_MS ? STATUS[1] : leftMs > 0 ? 'Sắp khoá cược' : 'Đang khoá cược')
          : phase === 'roll' ? 'Đang mở bát'
          : `${STATUS[status ?? 4]}${ended ? ', chờ ván mới' : ''}`}
      </em>
    </div>
  )
}

function GateCard({ side, gate, house, net, won, dragon, still }: {
  side: Side
  gate: TaiXiuGate
  house: number | null
  net: number | null
  won: boolean
  // The jackpot pops, or has just popped, on this side.
  dragon: boolean
  still: boolean
}): ReactNode {
  return (
    <article className={`txr-gate ${gateClass(side)}${won ? ' won' : ''}`} aria-label={`Cửa ${SIDE_NAMES[side]}`}>
      <img className="txr-word" src={`${ART}${WORDS[side]}`} alt={SIDE_NAMES[side]} />
      {dragon ? <img className="txr-dragon" src={`${ART}dragon.png`} alt="" /> : null}
      <div className="txr-real">
        <small>Tiền thật · {gate.realPlayers} người</small>
        <b className="num"><Money value={gate.realStake} still={still} /></b>
      </div>
      <dl>
        <div><dt>Tiền ảo · {fmt(gate.crowdPlayers)}</dt><dd className="num"><Money value={gate.crowdStake} still={still} /></dd></div>
        <div><dt>Cả cửa · {fmt(gate.realPlayers + gate.crowdPlayers)}</dt><dd className="num"><Money value={gate.realStake + gate.crowdStake} still={still} /></dd></div>
      </dl>
      <div className="txr-house">
        <small>{house !== null ? `Nhà cái nếu ra ${SIDE_NAMES[side]}` : won ? 'Nhà cái ván này' : 'Nhà cái'}</small>
        <b className="num">{house !== null ? <Net value={house} still={still} /> : won && net !== null ? <Net value={net} still={still} /> : '—'}</b>
      </div>
    </article>
  )
}

function Ratio({ gates }: { gates: TaiXiuGate[] | undefined }): ReactNode {
  const tai = gateOf(gates, 1)
  const xiu = gateOf(gates, 2)
  const taiAll = tai.realStake + tai.crowdStake
  const all = taiAll + xiu.realStake + xiu.crowdStake
  const part = all > 0 ? taiAll / all : 0.5
  const pct = Math.round(part * 100)
  return (
    <div className="txr-ratio">
      <span className="num">Tài {pct}%</span>
      <span className="txr-bar" role="img" aria-label={`Tài ${pct}%, Xỉu ${100 - pct}% tiền cược`}><i style={{ transform: `scaleX(${part})` }} /></span>
      <span className="num">{100 - pct}% Xỉu</span>
    </div>
  )
}

// Gold rising over the stage while a pop is asked or has just been had.
function Glints(): ReactNode {
  return (
    <div className="txr-glints" aria-hidden="true">
      {Array.from({ length: 14 }, (_, i) => <img key={i} className={`txr-glint g${i}`} src={`${ART}glint.png`} alt="" />)}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The controls
// ---------------------------------------------------------------------------------------------------------------------------------

// Two taps: a side (which lays random dice of it, never three alike) or each die, then the button that says what it will set.
function SetResult({ picked, busy, open, replaces, onPick, onSet }: {
  picked: Picked
  busy: boolean
  open: boolean
  replaces: boolean
  onPick: (next: Picked) => void
  onSet: (dice: Triple) => void
}): ReactNode {
  const ready = picked.every((v) => v !== null)
  const dice = ready ? (picked as Triple) : null
  const total = dice ? sum(dice) : null
  const side = total !== null ? sideOf(total) : null
  return (
    <>
      <div className="txr-two">
        {([1, 2] as const).map((s) => (
          <button key={s} type="button" className={`txr-gatebtn ${gateClass(s)}${side === s ? ' on' : ''}`} aria-pressed={side === s} onClick={() => onPick(diceForSide(s))}>
            {SIDE_NAMES[s]}<small>{side === s ? 'bấm lại để đổi số' : s === 1 ? 'ngẫu nhiên 11–17' : 'ngẫu nhiên 4–10'}</small>
          </button>
        ))}
      </div>
      <DicePicker value={picked} art={ART} onChange={onPick} />
      <button
        type="button"
        className={`txr-gatebtn txr-set ${side !== null ? gateClass(side) : 'none'}`}
        disabled={busy || !open || dice === null}
        onClick={() => { if (dice) onSet(dice) }}
      >
        {dice === null || side === null ? 'Chọn cửa hoặc đủ ba viên' : `${replaces ? 'Đổi sang' : 'Đặt'} ${SIDE_NAMES[side]} ${dice.join('-')} = ${total}`}
      </button>
      <p className="txr-hint">{open ? 'Đặt 1-1-1 hoặc 6-6-6 ở đây không làm nổ hũ.' : 'Chỉ đặt được khi có ván đang cược.'}</p>
    </>
  )
}

function Asks({ asks, onOpen }: { asks: NonNullable<TaiXiuBoard['jackpot']['asks']>; onOpen: (sid: number) => void }): ReactNode {
  if (asks.length === 0) return <p className="txr-empty">Chưa có lệnh nổ nào.</p>
  return (
    <ul className="txr-asks" aria-label="Lệnh nổ hũ gần đây">
      {asks.map((a) => (
        <li key={a.id}>
          <button type="button" onClick={() => onOpen(a.gn)}>
            <span className="num">#{a.gn}</span>
            <span className={`txr-chip ${gateClass(a.gate)}`}>{SIDE_NAMES[a.gate] ?? a.gate}</span>
            <b className="num">{a.amount != null ? fmt(a.amount) : '—'}</b>
            <small>
              {ASK_STATUS[a.status] ?? a.status}{a.status === 3 && a.reason ? `: ${a.reason}` : ''}
              {a.realShares > 0 ? ` · ${a.realShares} người thật nhận ${fmt(a.realPaid)}` : ''}
              {' · '}{a.origin === 2 ? 'Tự nổ (luật cũ)' : `bởi ${a.askedBy}`}
            </small>
          </button>
        </li>
      ))}
    </ul>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The roads, the bettors, the day, the rounds
// ---------------------------------------------------------------------------------------------------------------------------------

function Roads({ rounds, onPick }: { rounds: RoadRound[]; onPick: (sid: number) => void }): ReactNode {
  const tai = rounds.filter((r) => sideOf(sum(r.dice)) === 1).length
  const streak = streakOf(rounds)
  return (
    <>
      <CardHead
        title="Soi cầu"
        sub={rounds.length > 0 ? <>{rounds.length} ván · Tài {tai} · Xỉu {rounds.length - tai}{streak ? <> · đang <b>{SIDE_NAMES[streak.side]} {streak.length}</b></> : null}</> : null}
      />
      {rounds.length === 0 ? <p className="txr-empty">Chưa có.</p> : (
        <div className="txr-roads">
          <div><h3>Cầu to</h3><Road kind="big" rounds={rounds} onPick={onPick} /></div>
          <div><h3>Cầu hạt</h3><Road kind="bead" rounds={rounds} onPick={onPick} /></div>
        </div>
      )}
      <p className="txr-legend">
        <span><i className="tai" />Tài</span><span><i className="xiu" />Xỉu</span><span><i className="set" />Đặt kết quả</span><span><i className="pop" />Nổ hũ</span>
      </p>
    </>
  )
}

type Line = { id: number; name: string; username: string; effLabel: number; stake: number; more: ReactNode }

function Bettors({ board, last, still }: { board: TaiXiuBoard | null; last: TaiXiuRound | null; still: boolean }): ReactNode {
  const [tab, setTab] = useState<'now' | 'last'>('now')
  const nowOf = (side: Side): Line[] => (board?.bettors ?? []).filter((b) => b.side === side).map((b) => ({
    ...b,
    more: <><span>IP {b.ip ?? '—'}</span><span>Số dư {fmt(b.balance)}</span><span>Lỗ lãi <Net value={b.pnl} /></span></>,
  }))
  const lastOf = (side: Side): Line[] => (last?.people ?? []).filter((p) => p.side === side).map((p) => ({ ...p, more: <Outcome person={p} /> }))
  const of = tab === 'now' ? nowOf : lastOf
  return (
    <section className="txr-card" aria-label="Người cược">
      <div className="txr-head">
        <h2>Người cược</h2>
        <div className="txr-tabs" role="group" aria-label="Ván">
          <button type="button" aria-pressed={tab === 'now'} onClick={() => setTab('now')}>Ván này</button>
          <button type="button" aria-pressed={tab === 'last'} onClick={() => setTab('last')}>Ván vừa xong{last ? ` #${last.sid}` : ''}</button>
        </div>
      </div>
      <div className="txr-people">
        {([1, 2] as const).map((side) => <People key={`${tab}-${side}`} side={side} lines={of(side)} still={still} />)}
      </div>
      <p className="txr-hint">Chỉ người chơi thật và tài khoản marketing. {tab === 'now' ? 'Lỗ lãi: trọn đời của tài khoản.' : 'Ván Tài Xỉu cân cửa: phần cược thừa được hoàn.'}</p>
    </section>
  )
}

function People({ side, lines, still }: { side: Side; lines: Line[]; still: boolean }): ReactNode {
  return (
    <div className={`txr-side ${gateClass(side)}`}>
      <div className="txr-sidehead"><b>{SIDE_NAMES[side]}</b><span>{lines.length} người</span><b className="num"><Money value={lines.reduce((s, l) => s + l.stake, 0)} still={still} /></b></div>
      {lines.length === 0 ? <p className="txr-empty">Không có người chơi</p> : (
        <ul>
          {lines.map((l) => (
            <li key={l.id}>
              <PersonName person={l} />
              <b className="num">{fmt(l.stake)}</b>
              <div className="txr-more">{l.more}</div>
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
      {person.jackpot > 0 ? <span className="txr-gold">Hũ {fmt(person.jackpot)}</span> : null}
      <span>Lãi ván <Net value={person.refund + person.payout + person.jackpot - person.stake} /></span>
    </>
  )
}

function Today({ day, still }: { day: TaiXiuDay | null; still: boolean }): ReactNode {
  const d = day?.day
  return (
    <section className="txr-card" aria-label="Hôm nay">
      <CardHead title="Hôm nay" sub="tiền của người chơi thật" />
      {!d ? <p className="txr-empty">Đang tải…</p> : (
        <dl className="txr-kpis">
          <div className="wide"><dt>Nhà cái giữ</dt><dd className="num"><Net value={d.staked - d.returned} still={still} /></dd></div>
          <div><dt>Cược</dt><dd className="num" title={fmt(d.staked)}>{compact(d.staked)}</dd></div>
          <div><dt>Hoàn và trả</dt><dd className="num" title={fmt(d.returned)}>{compact(d.returned)}</dd></div>
          <div><dt>Hũ trả người thật</dt><dd className="num" title={fmt(d.jackpotPaid)}>{compact(d.jackpotPaid)}</dd></div>
          <div><dt>Người chơi</dt><dd className="num">{fmt(d.players)}</dd></div>
          <div><dt>Ván có người thật</dt><dd className="num">{fmt(d.realRounds)} / {fmt(d.rounds)}</dd></div>
          <div><dt>Tài / Xỉu</dt><dd className="num">{fmt(d.tai)} / {fmt(d.rounds - d.tai)}</dd></div>
          <div><dt>Đặt kết quả / nổ hũ</dt><dd className="num">{fmt(d.set)} / {fmt(d.pops)}</dd></div>
        </dl>
      )}
    </section>
  )
}

function keep(r: DayRound, filter: FilterKey): boolean {
  return filter === 'all' || (filter === 'real' ? r.players > 0 : filter === 'set' ? r.set : r.pop !== null)
}

const PAGE = 20

function History({ rounds, onOpen }: { rounds: DayRound[] | null; onOpen: (sid: number) => void }): ReactNode {
  const [filter, setFilter] = useState<FilterKey>('all')
  const [shown, setShown] = useState(PAGE)
  const kept = (rounds ?? []).filter((r) => keep(r, filter))
  return (
    <section className="txr-card" aria-label="Lịch sử ván">
      <div className="txr-head">
        <h2>Lịch sử ván</h2>
        <div className="txr-tabs" role="group" aria-label="Lọc">
          {FILTERS.map((f) => <button key={f.key} type="button" aria-pressed={filter === f.key} onClick={() => { setFilter(f.key); setShown(PAGE) }}>{f.name}</button>)}
        </div>
      </div>
      {rounds === null ? <p className="txr-empty">Đang tải…</p> : kept.length === 0 ? <p className="txr-empty">Không có ván nào trong 100 ván gần nhất.</p> : (
        <ul className="txr-rounds">
          {kept.slice(0, shown).map((r) => {
            const dice = tripleOf(r)
            const side = dice ? sideOf(sum(dice)) : null
            return (
              <li key={r.sid}>
                <button type="button" onClick={() => onOpen(r.sid)}>
                  <span className={`txr-total num ${side && r.status === 3 ? gateClass(side) : 'none'}`}>{dice && r.status === 3 ? sum(dice) : '–'}</span>
                  <span className="txr-what">
                    <b className="num">#{r.sid}</b>
                    <small>{timeText(r.endedAt)} · {r.status === 4 ? 'Đã huỷ' : dice?.join('-')}</small>
                  </span>
                  <span className="txr-marks">
                    {r.set ? <em className="set">Đặt kết quả</em> : null}
                    {r.pop ? <em className="pop">Nổ hũ {compact(r.pop.amount)}</em> : null}
                  </span>
                  <span className="txr-money">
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
function RoundDrawer({ sid, still, onClose, onExpired }: { sid: number; still: boolean; onClose: () => void; onExpired: () => void }): ReactNode {
  const [round, setRound] = useState<TaiXiuRound | null>(null)
  const [error, setError] = useState('')
  const box = useRef<HTMLDivElement>(null)
  const close = useRef(onClose)
  close.current = onClose

  useEffect(() => {
    let alive = true
    api.getTaiXiuRound(GID, sid).then(
      (r) => {
        if (!alive) return
        if (r.ok) setRound(r.value)
        else if (r.status === 401) onExpired()
        else setError(r.status === 404 ? 'Không tìm thấy ván này.' : 'Không đọc được ván này.')
      },
      () => { if (alive) setError('Không đọc được ván này.') },
    )
    return () => { alive = false }
  }, [sid, onExpired])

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
    <div className="txr-back" onClick={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <aside className="txr-drawer" role="dialog" aria-modal="true" aria-label={`Ván #${sid}`} ref={box} tabIndex={-1}>
        <div className="txr-head"><h2>Ván <span className="num">#{sid}</span></h2><button type="button" className="btn sm" onClick={onClose}>Đóng</button></div>
        {round === null ? <p className="txr-empty">{error || 'Đang tải…'}</p> : (
          <>
            <div className={`txr-result ${side ? gateClass(side) : 'none'}`}>
              {dice ? <span className="txr-mini">{dice.map((f, i) => <img key={i} src={`${ART}dice-${f}.png`} alt={String(f)} />)}</span> : null}
              <b>{side && dice ? `${SIDE_NAMES[side]} ${sum(dice)}` : STATUS[round.status]}</b>
              <small>{STATUS[round.status]} · khoá {timeText(round.closesAt)}{round.endedAt ? ` · xong ${timeText(round.endedAt)}` : ''}</small>
            </div>
            <dl className="txr-facts">
              {([1, 2] as const).map((s) => {
                const g = gateOf(round.gates, s)
                return <div key={s}><dt>{SIDE_NAMES[s]}</dt><dd><b className="num">{fmt(g.realStake)}</b> thật ({g.realPlayers} người)<br /><span className="txr-dim num">{fmt(g.crowdStake)}</span> <span className="txr-dim">ảo ({fmt(g.crowdPlayers)})</span></dd></div>
              })}
              {round.matched !== null ? <div><dt>Cân cửa</dt><dd><b className="num">{fmt(round.matched)}</b> mỗi bên · phế {(round.rakeBp / 100).toLocaleString('vi-VN')}%</dd></div> : null}
              <div><dt>Nhà cái ván này</dt><dd><Net value={roundNet(round)} /></dd></div>
              <div><dt>Đặt kết quả</dt><dd>{round.set ? <>{round.set.die1}-{round.set.die2}-{round.set.die3} · bởi {round.set.by} lúc {timeText(round.set.at)}{round.set.note ? ` · ${round.set.note}` : ''}</> : 'Không, xúc xắc tự ra'}</dd></div>
              <div><dt>Hũ</dt><dd>{round.pop ? <>{round.pop.status === 1 ? 'Đã hẹn nổ' : 'Đã nổ'} cửa {SIDE_NAMES[round.pop.gate]}{round.pop.amount !== null ? <> · <b className="num">{fmt(round.pop.amount)}</b> · người thật nhận {fmt(round.pop.realPaid)}</> : null} · {round.pop.origin === 2 ? 'tự nổ (luật cũ)' : `bởi ${round.pop.by}`}</> : 'Không nổ'}</dd></div>
            </dl>
            <div className="txr-people one">
              {([1, 2] as const).map((s) => <People key={s} side={s} still={still} lines={round.people.filter((p) => p.side === s).map((p) => ({ ...p, more: <Outcome person={p} /> }))} />)}
            </div>
          </>
        )}
      </aside>
    </div>
  )
}
