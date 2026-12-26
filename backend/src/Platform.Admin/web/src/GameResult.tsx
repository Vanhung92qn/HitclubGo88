import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { TaiXiuBoard, TaiXiuRound } from './api'
import {
  ART, Bettors, CLOSING_MS, CardHead, GateFigures, History, LiveMark, Money, Ratio, RoundDrawer, SIDE_NAMES, SetResult, ThreeDice, Toasts, Today,
  fmt, gateClass, sideOf, statusWords, streakOf, sum, useTaiXiu,
} from './taixiuParts'
import type { RoadRound, Side, TaiXiuPage } from './taixiuParts'
import './gameresult.css'

// Chỉnh cầu — Tài Xỉu (gid 100): the round on the client's own plate, the two gates with the real money, the crowd's and what the house
// keeps if each wins, the set result in two taps, the jackpot's pop, the roads, who bets, the business day and the rounds. A result set and
// a pop asked both wait for the close of the round taking bets; a round holds no dice before its close, so nothing here shows them earlier.
// The auto-lose is set on its own page alone. The pictures are the client's (public/taixiu/SOURCES.md).
const GID = 100

// The virtual jackpot (V577): a pop is asked on a side and lays its pattern when the round closes. No other round pops, whatever its dice.
const POP_DICE: Record<number, string> = { 1: '6-6-6', 2: '1-1-1' }
const ASK_STATUS: Record<number, string> = { 1: 'Chờ khoá ván', 2: 'Đã nổ', 3: 'Đã huỷ' }
const WORDS: Record<number, string> = { 1: 'word-tai.png', 2: 'word-xiu.png' }

export default function GameResultPage({ onExpired }: { onExpired: () => void }): ReactNode {
  const page = useTaiXiu(GID, onExpired)
  const { board, round, open, shown, still, busy, setBusy, toast } = page
  const [asking, setAsking] = useState<{ gate: Side; sid: number } | null>(null)
  const [drawer, setDrawer] = useState<number | null>(null)

  const jackpot = board?.jackpot ?? null
  const armed = jackpot?.asks?.find((a) => a.status === 1 && round !== null && a.gn === round.sid) ?? null
  const popped = jackpot?.asks?.find((a) => a.status === 2 && shown !== null && a.gn === shown.sid) ?? null
  const jackpotGate = (armed ?? popped)?.gate ?? null
  // The confirmation belongs to the round it was opened on.
  const confirming = asking !== null && open && asking.sid === round?.sid ? asking.gate : null

  async function doPop(gate: Side): Promise<void> {
    setBusy(true)
    const r = await api.popJackpot(GID, gate, null)
    setBusy(false)
    setAsking(null)
    if (r.ok) {
      toast(r.value === 'asked' ? 'ok' : 'info', r.value === 'asked'
        ? `Đã hẹn nổ hũ cửa ${SIDE_NAMES[gate]} — ván đang chạy ra ${POP_DICE[gate]} khi khoá.`
        : 'Chưa nổ được (chưa có ván đang cược, đang đặt kết quả, hoặc ván đã có lệnh).')
      void page.reread()
    } else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', api.JACKPOT_OFF_WORDS)
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không nổ được hũ.')
  }

  return (
    <div className={`txr txp${still ? ' calm' : ''}`}>
      <header className="page-head">
        <div>
          <h1 className="page-title">Chỉnh cầu Tài Xỉu <span className="txp-dim">#100</span></h1>
          <p className="page-sub">Kết quả đặt trước và lệnh nổ hũ áp cho <b>ván đang chạy</b>, khi ván khoá cược.</p>
        </div>
        <LiveMark page={page} />
      </header>

      <section className={`txr-stage ${page.phase}${armed ? ' armed' : ''}${popped ? ' popped' : ''}`} aria-label="Ván trên bàn">
        {jackpotGate !== null ? <Glints /> : null}
        <GateCard side={1} page={page} dragon={jackpotGate === 1} />
        <div className="txr-centre">
          <div className="txr-sid num">{shown ? `#${shown.sid}` : '—'}</div>
          <Plate key={shown?.sid ?? 0} page={page} />
          <Verdict page={page} />
        </div>
        <GateCard side={2} page={page} dragon={jackpotGate === 2} />
        <Ratio gates={page.gates} />
        {armed ? (
          <p className="txr-banner"><b>Đã hẹn nổ hũ {SIDE_NAMES[armed.gate]}</b> · ván khoá là ra {POP_DICE[armed.gate]} · bởi {armed.askedBy}</p>
        ) : popped ? (
          <p className="txr-banner"><b>Nổ hũ {SIDE_NAMES[popped.gate]}</b> · {fmt(popped.amount ?? 0)} xu · người thật nhận {fmt(popped.realPaid)}</p>
        ) : null}
      </section>

      <div className="txr-controls">
        <SetResult page={page} hint="Đặt 1-1-1 hoặc 6-6-6 ở đây không làm nổ hũ." />

        <section className="txp-card" aria-label="Hũ">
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
              <div className="txp-two">
                <button type="button" className="btn" disabled={busy} onClick={() => setAsking(null)}>Thôi</button>
                <button type="button" className={`txp-gatebtn ${gateClass(confirming)}`} disabled={busy} autoFocus onClick={() => void doPop(confirming)}>Nổ hũ {SIDE_NAMES[confirming]}</button>
              </div>
            </div>
          ) : (
            <div className="txp-two">
              {([1, 2] as const).map((gate) => (
                <button
                  key={gate}
                  type="button"
                  className={`txp-gatebtn ${gateClass(gate)}`}
                  disabled={busy || !open || jackpot?.on !== true || armed !== null}
                  onClick={() => { if (round) setAsking({ gate, sid: round.sid }) }}
                >
                  Nổ hũ {SIDE_NAMES[gate]}<small>{POP_DICE[gate]}</small>
                </button>
              ))}
            </div>
          )}
          <p className="txp-hint">
            {jackpot !== null && !jackpot.on ? api.JACKPOT_OFF_WORDS : 'Hũ chỉ nổ khi bấm ở đây. Ván tự ra 1-1-1 hoặc 6-6-6 thì hũ không nổ.'}
          </p>
          <Asks asks={jackpot?.asks ?? []} onOpen={setDrawer} />
        </section>
      </div>

      <section className="txp-card" aria-label="Soi cầu">
        <Roads rounds={page.road} onPick={setDrawer} />
      </section>

      <Bettors page={page} after="Ván Tài Xỉu cân cửa: phần cược thừa được hoàn." />
      <Today page={page} jackpot />
      <History page={page} jackpot onOpen={setDrawer} />

      {drawer !== null ? (
        <RoundDrawer key={drawer} gid={GID} sid={drawer} still={still} more={(r) => <JackpotLines round={r} />} onClose={() => setDrawer(null)} onExpired={onExpired} />
      ) : null}
      <Toasts list={page.toasts} />
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage
// ---------------------------------------------------------------------------------------------------------------------------------

const RING = 2 * Math.PI * 48

// The plate, the dice on it, the bowl over them while the round takes bets, the countdown on the bowl and round it.
function Plate({ page }: { page: TaiXiuPage }): ReactNode {
  const { phase, dice, leftMs, part } = page
  const closing = phase === 'bet' && leftMs <= CLOSING_MS
  return (
    <div className={`txr-plate ${phase}${closing ? ' closing' : ''}`}>
      {phase === 'result' ? <img className="txr-rays" src={`${ART}rays.png`} alt="" /> : null}
      <img className="txr-dish" src={`${ART}plate.png`} alt="" />
      {phase === 'roll' || phase === 'result' ? <ThreeDice dice={dice} /> : null}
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

function Verdict({ page }: { page: TaiXiuPage }): ReactNode {
  const { dice, winner } = page
  return (
    <div className="txr-verdict">
      {dice && winner !== null ? (
        <>
          <img src={`${ART}${WORDS[winner]}`} alt={SIDE_NAMES[winner]} />
          <span className="num"><b>{sum(dice)}</b><small>{dice.join('-')}</small></span>
        </>
      ) : null}
      <em>{statusWords(page)}</em>
    </div>
  )
}

// dragon: the jackpot pops, or has just popped, on this side.
function GateCard({ side, page, dragon }: { side: Side; page: TaiXiuPage; dragon: boolean }): ReactNode {
  return (
    <article className={`txp-gate ${gateClass(side)}${page.winner === side ? ' won' : ''}`} aria-label={`Cửa ${SIDE_NAMES[side]}`}>
      <img className="txr-word" src={`${ART}${WORDS[side]}`} alt={SIDE_NAMES[side]} />
      {dragon ? <img className="txr-dragon" src={`${ART}dragon.png`} alt="" /> : null}
      <GateFigures side={side} page={page} />
    </article>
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

function Asks({ asks, onOpen }: { asks: NonNullable<TaiXiuBoard['jackpot']['asks']>; onOpen: (sid: number) => void }): ReactNode {
  if (asks.length === 0) return <p className="txp-empty">Chưa có lệnh nổ nào.</p>
  return (
    <ul className="txr-asks" aria-label="Lệnh nổ hũ gần đây">
      {asks.map((a) => (
        <li key={a.id}>
          <button type="button" onClick={() => onOpen(a.gn)}>
            <span className="num">#{a.gn}</span>
            <span className={`txp-chip ${gateClass(a.gate)}`}>{SIDE_NAMES[a.gate] ?? a.gate}</span>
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

// What a round of this game has beside the others': the balancing and the jackpot.
function JackpotLines({ round }: { round: TaiXiuRound }): ReactNode {
  return (
    <>
      {round.matched !== null ? <div><dt>Cân cửa</dt><dd><b className="num">{fmt(round.matched)}</b> mỗi bên · phế {(round.rakeBp / 100).toLocaleString('vi-VN')}%</dd></div> : null}
      <div><dt>Hũ</dt><dd>{round.pop ? <>{round.pop.status === 1 ? 'Đã hẹn nổ' : 'Đã nổ'} cửa {SIDE_NAMES[round.pop.gate]}{round.pop.amount !== null ? <> · <b className="num">{fmt(round.pop.amount)}</b> · người thật nhận {fmt(round.pop.realPaid)}</> : null} · {round.pop.origin === 2 ? 'tự nổ (luật cũ)' : `bởi ${round.pop.by}`}</> : 'Không nổ'}</dd></div>
    </>
  )
}

type Cell = RoadRound & { col: number; row: number }
const ROWS = 6

// The bead plate: every result in its order, down then right.
function beads(rounds: RoadRound[]): Cell[] {
  return rounds.map((r, i) => ({ ...r, col: Math.floor(i / ROWS), row: i % ROWS }))
}

// The big road: a new column at every change of side; a run longer than the plate, or stopped by an older tail, turns right.
function bigRoad(rounds: RoadRound[]): Cell[] {
  const taken = new Set<string>()
  const cells: Cell[] = []
  let start = -1
  for (const r of rounds) {
    const before = cells[cells.length - 1]
    let col: number
    let row: number
    if (before && sideOf(sum(before.dice)) === sideOf(sum(r.dice))) {
      const down = before.row + 1 < ROWS && !taken.has(`${before.col}:${before.row + 1}`)
      col = down ? before.col : before.col + 1
      row = down ? before.row + 1 : before.row
    } else {
      start += 1
      while (taken.has(`${start}:0`)) start += 1
      col = start
      row = 0
    }
    taken.add(`${col}:${row}`)
    cells.push({ ...r, col, row })
  }
  return cells
}

// rounds: oldest first. The newest result is kept in sight.
function Road({ kind, rounds, onPick }: { kind: 'bead' | 'big'; rounds: RoadRound[]; onPick: (sid: number) => void }): ReactNode {
  const box = useRef<HTMLDivElement>(null)
  const cells = kind === 'bead' ? beads(rounds) : bigRoad(rounds)
  const newest = cells[cells.length - 1]?.sid
  useEffect(() => {
    if (box.current) box.current.scrollLeft = box.current.scrollWidth
  }, [newest, cells.length])
  return (
    <div className={`txr-road ${kind}`} ref={box} tabIndex={0} aria-label={kind === 'bead' ? 'Cầu hạt' : 'Cầu to'}>
      <div className="txr-road-grid">
        {cells.map((c) => {
          const total = sum(c.dice)
          return (
            <button
              key={c.sid}
              type="button"
              tabIndex={-1}
              className={`txr-bead ${sideOf(total) === 1 ? 'tai' : 'xiu'}${c.sid === newest ? ' new' : ''}${c.mark ? ` ${c.mark}` : ''}`}
              style={{ gridColumn: c.col + 1, gridRow: c.row + 1 }}
              title={`#${c.sid}: ${c.dice.join('-')} = ${total}, ${SIDE_NAMES[sideOf(total)]}`}
              onClick={() => onPick(c.sid)}
            >
              {kind === 'bead' ? total : ''}
            </button>
          )
        })}
      </div>
    </div>
  )
}

function Roads({ rounds, onPick }: { rounds: RoadRound[]; onPick: (sid: number) => void }): ReactNode {
  const tai = rounds.filter((r) => sideOf(sum(r.dice)) === 1).length
  const streak = streakOf(rounds)
  return (
    <>
      <CardHead
        title="Soi cầu"
        sub={rounds.length > 0 ? <>{rounds.length} ván · Tài {tai} · Xỉu {rounds.length - tai}{streak ? <> · đang <b>{SIDE_NAMES[streak.side]} {streak.length}</b></> : null}</> : null}
      />
      {rounds.length === 0 ? <p className="txp-empty">Chưa có.</p> : (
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

