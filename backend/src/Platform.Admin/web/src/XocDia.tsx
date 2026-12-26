import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { Money, compact, fmt, signed, vars } from './BanCaParts'
import './xocdia.css'

// Xóc Đĩa 2009's chỉnh cầu page, version 2 (docs/cong/go88/HOP-DONG-XOC-DIA.md §21): the room's bowl as the round plays it, the four coins
// the admin lays, what each of the seven gates holds (real money, the virtual table's, people), the road, and Hũ Phụng in the Phoenix room.
// One read every 2 s for everything (the admin host allows 60 requests a minute from an address). The auto-lose % is set on its own page.
// Pictures: public/xocdia/SOURCES.md.

// The seven gates (Games.XocDia/Gate.cs), by eid: each wins on the white-coin count rt (0..4) and gives back `bps` ten-thousandths of the
// stake, the stake included (Games.XocDia's round rules).
type Gate = { name: string; bps: number; coins: ReadonlyArray<number>; wins: (rt: number) => boolean }
const GATES: ReadonlyArray<Gate> = [
  { name: '4 Đỏ', bps: 158_400, coins: [0, 0, 0, 0], wins: (rt) => rt === 0 },
  { name: '3 Đỏ', bps: 39_600, coins: [0, 0, 0, 1], wins: (rt) => rt === 1 },
  { name: 'Chẵn', bps: 19_800, coins: [], wins: (rt) => rt % 2 === 0 },
  { name: '3 Trắng', bps: 39_600, coins: [1, 1, 1, 0], wins: (rt) => rt === 3 },
  { name: '4 Trắng', bps: 158_400, coins: [1, 1, 1, 1], wins: (rt) => rt === 4 },
  { name: 'Lẻ', bps: 19_800, coins: [], wins: (rt) => rt % 2 === 1 },
  { name: 'Sấp Đôi', bps: 26_400, coins: [0, 0, 1, 1], wins: (rt) => rt === 2 },
]
// As they lie on the table: the two sides and the pair, then the four exact ones.
const GATE_ORDER = [2, 6, 5, 0, 1, 3, 4]

// The five results by white-coin count; the coins are a canonical arrangement (the first rt white).
type Coins4 = [number, number, number, number]
const RESULTS: ReadonlyArray<{ rt: number; name: string; coins: Coins4 }> = [
  { rt: 0, name: '4 Đỏ', coins: [0, 0, 0, 0] },
  { rt: 1, name: '3 Đỏ · 1 Trắng', coins: [1, 0, 0, 0] },
  { rt: 2, name: '2 Đỏ · 2 Trắng', coins: [1, 1, 0, 0] },
  { rt: 3, name: '1 Đỏ · 3 Trắng', coins: [1, 1, 1, 0] },
  { rt: 4, name: '4 Trắng', coins: [1, 1, 1, 1] },
]
// A gate asked for by a click: the result it lays, the likeliest first; another click on the same gate lays the next that wins it.
const GATE_RESULTS: ReadonlyArray<ReadonlyArray<number>> = [[0], [1], [2, 0, 4], [3], [4], [1, 3], [2]]

// 2009, the Hitclub/Go88 Xóc Đĩa: its ten rooms by index — the six tables of nine seats by their stake, then the four house rooms
// (XocDiaSevenGatesOptions.For; V800).
const GAMES: Record<number, string> = { 2009: 'Xóc Đĩa 7 cửa (Hitclub/Go88)' }
const GIDS = [2009]
type RoomInfo = { name: string; skin: string; art: string | null; note: string }
const ROOMS: Record<number, ReadonlyArray<RoomInfo>> = {
  2009: [
    ...['100', '1K', '5K', '10K', '50K', '100K'].map((stake) => ({ name: `Bàn ${stake}`, skin: 'table', art: null, note: '' })),
    { name: 'Long', skin: 'long', art: 'long.webp', note: 'Phòng nhà cái' },
    { name: 'Hổ', skin: 'ho', art: 'ho.webp', note: 'Có MD5' },
    { name: 'Sư', skin: 'su', art: 'su.webp', note: 'Có MD5' },
    { name: 'Phụng', skin: 'phung', art: 'phung.webp', note: 'Có MD5 và hũ' },
  ],
}
const POLL_MS = 2000
const CLOSING_MS = 5000
// "Hũ Phụng" (V803): 2009's Phoenix room keeps the jackpot. Its asks are written on gate 7, "the bowl's gate".
const PHOENIX = { gid: 2009, room: 9 }
const ASK_STATUS: Record<number, string> = { 1: 'Chờ khoá ván', 2: 'Đã nổ', 3: 'Đã huỷ' }
const GATE_NAME = (gate: number): string => (gate === 7 ? 'Theo bát' : GATES[gate]?.name ?? String(gate))
const ART = '/xocdia/'
const ROAD_ROWS = 6

function rtOf(coins: ReadonlyArray<number>): number {
  return coins.reduce((sum, coin) => sum + coin, 0)
}
function rateText(bps: number): string {
  return `x${(bps / 10_000).toLocaleString('vi-VN', { maximumFractionDigits: 2 })}`
}
function winnersOf(rt: number): number[] {
  return GATES.flatMap((gate, eid) => (gate.wins(rt) ? [eid] : []))
}
function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
// What the house keeps of the real money if the bowl shows rt: every stake less what the winning gates give back.
function houseIf(rt: number, stakes: ReadonlyArray<number>): { taken: number; paid: number; net: number } {
  const taken = stakes.reduce((sum, stake) => sum + stake, 0)
  const paid = winnersOf(rt).reduce((sum, eid) => sum + Math.floor((stakes[eid] * GATES[eid].bps) / 10_000), 0)
  return { taken, paid, net: taken - paid }
}

type Phase = 'idle' | 'shaking' | 'betting' | 'closing' | 'waiting' | 'open' | 'void'
const PHASE_TEXT: Record<Phase, string> = {
  idle: 'Chờ phiên mới', shaking: 'Đang xóc', betting: 'Đang cược', closing: 'Sắp khoá', waiting: 'Đang xử lý', open: 'Đang trả thưởng', void: 'Đang hoàn cược',
}
function phaseOf(round: api.XocDiaTable['round'], now: number): Phase {
  if (!round) return 'idle'
  if (round.status === 2) return 'open'
  if (round.status !== 1) return 'void'
  if (now < Date.parse(round.bettingAt)) return 'shaking'
  const left = Date.parse(round.closesAt) - now
  return left <= 0 ? 'waiting' : left <= CLOSING_MS ? 'closing' : 'betting'
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

function Coins({ rt }: { rt: number }): ReactNode {
  return (
    <span className="xd-coins" role="img" aria-label={`${rt} trắng, ${4 - rt} đỏ`}>
      {[0, 1, 2, 3].map((i) => <i key={i} className={`xd-coin ${i < rt ? 'white' : 'red'}`} />)}
    </span>
  )
}

// The mini slot's four cells: each a figure (white coins); the ones like the bowl lit — three or four of them pop the jackpot.
function Slot({ cells, rt }: { cells: ReadonlyArray<number>; rt: number | null }): ReactNode {
  return (
    <span className="xd-slot" role="img" aria-label={`Ô hũ ${cells.join('-')}`}>
      {cells.map((cell, i) => <i key={i} className={cell === rt ? 'hit' : ''} title={RESULTS[cell]?.name}>{cell}</i>)}
    </span>
  )
}

function Net({ value }: { value: number }): ReactNode {
  return <b className={`xd-net ${netClass(value)}`}>{signed(value)}</b>
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The room
// ---------------------------------------------------------------------------------------------------------------------------------

function RoomPicker({ gid, room, onRoom }: { gid: number; room: number; onRoom: (room: number) => void }): ReactNode {
  const rooms = ROOMS[gid] ?? []
  return (
    <div className="xd-rooms" role="group" aria-label="Phòng">
      <div className="xd-houses">
        {rooms.map((info, r) => (info.art ? (
          <button key={r} type="button" className={`xd-house r-${info.skin}${r === room ? ' on' : ''}`} aria-pressed={r === room} onClick={() => onRoom(r)}>
            <img src={`${ART}${info.art}`} alt="" loading="lazy" />
            <span className="xd-house-text"><b>{info.name}</b><small>{info.note}</small></span>
          </button>
        ) : null))}
      </div>
      <div className="xd-tables">
        {rooms.map((info, r) => (info.art ? null : (
          <button key={r} type="button" className={`xd-chip${r === room ? ' on' : ''}`} aria-pressed={r === room} onClick={() => onRoom(r)}>{info.name}</button>
        )))}
      </div>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage: the mat, the plate, the bowl over it; four coins rolling out to the result as the bowl is lifted
// ---------------------------------------------------------------------------------------------------------------------------------

// The porcelain plate from above, drawn (the client's is 119 pixels wide): its gold rim and the room's ring.
function Plate(): ReactNode {
  return (
    <svg className="xd-plate" viewBox="0 0 200 200" aria-hidden="true">
      <defs>
        <radialGradient id="xd-porcelain" cx="42%" cy="36%" r="70%">
          <stop offset="0" stopColor="#ffffff" />
          <stop offset=".62" stopColor="#f3efe6" />
          <stop offset="1" stopColor="#cfc6b4" />
        </radialGradient>
        <radialGradient id="xd-well" cx="50%" cy="46%" r="55%">
          <stop offset="0" stopColor="#fffdf8" />
          <stop offset=".8" stopColor="#efe9dc" />
          <stop offset="1" stopColor="#d8cfbd" />
        </radialGradient>
      </defs>
      <circle cx="100" cy="100" r="98" fill="url(#xd-porcelain)" />
      <circle cx="100" cy="100" r="96.4" fill="none" stroke="#b98a2f" strokeWidth="2.2" />
      <circle cx="100" cy="100" r="86" fill="none" stroke="#c89b3c" strokeWidth="11" strokeDasharray="7 3.6 2 3.6" opacity=".85" />
      <circle cx="100" cy="100" r="92.6" fill="none" stroke="#b98a2f" strokeWidth=".9" />
      <circle cx="100" cy="100" r="79.4" fill="none" stroke="#b98a2f" strokeWidth=".9" />
      <circle className="xd-plate-ring" cx="100" cy="100" r="72" fill="url(#xd-well)" strokeWidth="2" />
    </svg>
  )
}

// Where the four coins come to rest: the way each went from the middle, in hundredths of the plate's width, and its turn. A round takes one
// of the lays by its number.
const LAYS: ReadonlyArray<ReadonlyArray<[number, number, number]>> = [
  [[-15, -13, -24], [13, -17, 38], [-11, 15, 70], [17, 11, -50]],
  [[-18, 2, 12], [1, -19, -64], [18, -3, 41], [2, 17, 95]],
  [[-13, -17, 55], [17, -11, -18], [-18, 12, -75], [10, 17, 28]],
]

function Bowl({ round, phase, now, rest }: { round: api.XocDiaTable['round']; phase: Phase; now: number; rest: api.XocDiaTable['history'][number] | null }): ReactNode {
  const revealed = phase === 'open' && round && round.coin1 !== null
  // Between two rounds the plate still shows the last result.
  const faces = revealed ? [round.coin1, round.coin2, round.coin3, round.coin4] : phase === 'idle' && rest ? RESULTS[rest.rt].coins : null
  const gn = revealed ? round.gn : rest?.gn ?? 0
  const lay = LAYS[gn % LAYS.length]
  const taking = phase === 'betting' || phase === 'closing'
  const left = round && taking ? Math.max(0, Date.parse(round.closesAt) - now) : 0
  const span = round ? Math.max(1, Date.parse(round.closesAt) - Date.parse(round.bettingAt)) : 1
  const R = 48.4
  const C = 2 * Math.PI * R
  return (
    <div className={`xd-dish ${phase}${faces ? ' up' : ''}`}>
      <svg className="xd-ring" viewBox="0 0 100 100" aria-hidden="true">
        <circle className="track" cx="50" cy="50" r={R} />
        {taking ? <circle className="left" cx="50" cy="50" r={R} strokeDasharray={C} strokeDashoffset={C * (1 - Math.min(1, left / span))} transform="rotate(-90 50 50)" /> : null}
      </svg>
      <Plate />
      {faces ? (
        <div className="xd-roll" key={`${gn}-${revealed ? 'r' : 'l'}`}>
          {faces.map((face, i) => (
            <span key={i} className={`xd-piece${revealed ? ' rolls' : ''}`} style={vars({ '--x': `${lay[i][0]}%`, '--y': `${lay[i][1]}%`, '--r': `${lay[i][2]}deg`, '--i': i })}>
              <i className={`xd-coin ${face === 1 ? 'white' : 'red'}`} />
            </span>
          ))}
        </div>
      ) : null}
      <div className="xd-bowl"><img src={`${ART}bowl.webp`} alt="" draggable={false} /></div>
      <div className="xd-count" role="timer">
        {taking ? <b>{Math.ceil(left / 1000)}</b> : phase === 'shaking' ? <small>xóc</small> : phase === 'waiting' ? <small>khoá</small> : phase === 'void' ? <small>hoàn</small> : null}
      </div>
    </div>
  )
}

function Stage({ info, table, skew, stale, stakes }: { info: RoomInfo; table: api.XocDiaTable | null; skew: number; stale: boolean; stakes: ReadonlyArray<number> }): ReactNode {
  // The stage's own clock, on the server's time: the rest of the page does not draw again four times a second.
  const [now, setNow] = useState(() => Date.now() + skew)
  useEffect(() => {
    setNow(Date.now() + skew)
    const timer = window.setInterval(() => { if (!document.hidden) setNow(Date.now() + skew) }, 250)
    return () => window.clearInterval(timer)
  }, [skew])

  const round = table?.round ?? null
  const rest = table?.history[0] ?? null
  const phase = phaseOf(round, now)
  const rt = phase === 'open' ? round?.rt ?? null : null
  const pop = round && rt !== null ? table?.jackpot?.asks.find((ask) => ask.gn === round.gn && ask.status === 2) ?? null : null
  const shown = table?.virtual ?? null
  const virtualMoney = shown?.gates.reduce((sum, gate) => sum + gate.stake, 0) ?? 0
  const real = stakes.reduce((sum, stake) => sum + stake, 0)

  return (
    <section className={`card xd-stage r-${info.skin}${pop ? ' popped' : ''}`}>
      <div className={`xd-mat${info.art ? '' : ' plain'}`}>
        {info.art ? <img className="xd-mascot" src={`${ART}${info.art}`} alt="" /> : null}
        {pop ? <><img className="xd-flame a" src={`${ART}flame.webp`} alt="" /><img className="xd-flame b" src={`${ART}flame.webp`} alt="" /></> : null}
        <Bowl round={round} phase={phase} now={now} rest={rest} />
        {table?.jackpot && !pop ? <div className="xd-meter">Hũ <b><Money value={table.jackpot.pot} /></b></div> : null}
        {pop ? <div className="xd-banner"><span>NỔ HŨ</span><b><Money value={pop.amount ?? 0} ms={1400} /></b></div> : null}
      </div>
      <div className="xd-info">
        <div className="xd-info-head">
          <div>
            <span className="xd-kicker">Phiên · {info.name}</span>
            <strong className="xd-gn">{round ? `#${round.gn}` : 'Chưa có ván'}</strong>
          </div>
          <span className={`xd-phase ${phase}`}>{PHASE_TEXT[phase]}</span>
          {stale ? <span className="xd-phase void">Mất kết nối, đang thử lại</span> : null}
        </div>
        <div className="xd-result" aria-live="polite">
          {rt !== null ? (
            <>
              <Coins rt={rt} />
              <b>{rt} trắng · {4 - rt} đỏ</b>
              {round?.slots ? <span className="xd-with">ô hũ <Slot cells={round.slots} rt={rt} /></span> : null}
              <span className="xd-with">nhà cái <Net value={houseIf(rt, stakes).net} /></span>
            </>
          ) : phase === 'idle' && rest ? (
            <><Coins rt={rest.rt} /><b>{RESULTS[rest.rt].name}</b><span className="xd-with">ván #{rest.gn}</span></>
          ) : <span className="xd-dim">Bát đang úp. Kết quả có khi ván khoá cược.</span>}
        </div>
        <dl className="xd-stats">
          <div className="real"><dt>Tiền thật</dt><dd><Money value={real} /></dd></div>
          <div className="real"><dt>Người thật cược</dt><dd>{fmt(table?.bettors ?? 0)}</dd></div>
          <div className="virtual"><dt>Tiền ảo</dt><dd>{shown ? <Money value={virtualMoney} /> : '—'}</dd></div>
          <div className="virtual"><dt>Khách ảo trong phòng</dt><dd>{shown ? fmt(shown.people) : '—'}</dd></div>
        </dl>
      </div>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Set the result: coin by coin, by a gate, or one of the five; what the house keeps of the real money at once
// ---------------------------------------------------------------------------------------------------------------------------------

function SetResult({
  pick, stakes, pending, open, busy, onPick, onSet, onClear,
}: {
  pick: Coins4 | null
  stakes: ReadonlyArray<number>
  pending: api.XocDiaTable['pending']
  open: boolean
  busy: boolean
  onPick: (coins: Coins4 | null) => void
  onSet: () => void
  onClear: () => void
}): ReactNode {
  const rt = pick ? rtOf(pick) : null
  const house = rt !== null ? houseIf(rt, stakes) : null
  const waiting = pending ? rtOf([pending.coin1, pending.coin2, pending.coin3, pending.coin4]) : null
  function flip(i: number): void {
    const next: Coins4 = pick ? [...pick] : [0, 0, 0, 0]
    next[i] = next[i] === 1 ? 0 : 1
    onPick(next)
  }
  return (
    <section className="card card-pad xd-set">
      <div className="xd-head">
        <h2>Chỉnh cầu</h2>
        <span className="xd-dim">{open ? 'Áp khi ván đang cược khoá' : 'Áp ở ván kế tiếp'}</span>
      </div>
      <div className="xd-pick" role="group" aria-label="Bốn quân vị">
        {[0, 1, 2, 3].map((i) => (
          <button key={i} type="button" className={`xd-flip${pick ? '' : ' unset'}`} onClick={() => flip(i)}
            aria-label={`Quân ${i + 1}: ${pick ? (pick[i] === 1 ? 'Trắng' : 'Đỏ') : 'chưa chọn'}. Bấm để lật.`}>
            <i key={pick ? pick[i] : 'q'} className={`xd-coin ${pick ? (pick[i] === 1 ? 'white' : 'red') : 'none'}`}>{pick ? null : '?'}</i>
          </button>
        ))}
      </div>
      <div className="xd-chosen">
        {rt !== null && house ? (
          <>
            <div><b>{RESULTS[rt].name}</b><span>ăn {winnersOf(rt).map((eid) => `${GATES[eid].name} ${rateText(GATES[eid].bps)}`).join(', ')}</span></div>
            <div><span>Nhà cái</span><Net value={house.net} /><small className="xd-dim">thu {fmt(house.taken)}, trả {fmt(house.paid)}</small></div>
          </>
        ) : <span className="xd-dim">Chưa chọn: ván ra ngẫu nhiên. Bấm từng quân để lật, bấm một trong bảy cửa, hoặc chọn bộ có sẵn.</span>}
      </div>
      <div className="xd-five">
        {RESULTS.map((result) => {
          const net = houseIf(result.rt, stakes).net
          return (
            <button key={result.rt} type="button" className={`xd-res${rt === result.rt ? ' on' : ''}`} aria-pressed={rt === result.rt} onClick={() => onPick(result.coins)}>
              <Coins rt={result.rt} />
              <span>{result.name}</span>
              <b className={`xd-net ${netClass(net)}`} title={signed(net)}>{net > 0 ? '+' : ''}{compact(net)}</b>
            </button>
          )
        })}
      </div>
      <p className="xd-note">Số bên phải là lãi hoặc lỗ của nhà cái nếu ra bộ đó, chỉ tính tiền thật đang đặt.</p>
      <div className="xd-actions">
        <button type="button" className="btn primary" disabled={busy || !pick} onClick={onSet}>Đặt cầu</button>
        {pick ? <button type="button" className="btn" disabled={busy} onClick={() => onPick(null)}>Bỏ chọn</button> : null}
        {pending ? <button type="button" className="btn xd-cancel" disabled={busy} onClick={onClear}>Huỷ cầu</button> : null}
      </div>
      <div className={`xd-pending${pending ? ' on' : ''}`}>
        {pending && waiting !== null ? (
          <><Coins rt={waiting} /><span>Đang chờ: {RESULTS[waiting].name}. {pending.createdBy}, {new Date(pending.createdAt).toLocaleTimeString('vi-VN')}</span></>
        ) : 'Không có cầu chờ.'}
      </div>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The seven gates
// ---------------------------------------------------------------------------------------------------------------------------------

function GateBoard({
  table, revealed, picked, onGate,
}: { table: api.XocDiaTable | null; revealed: number | null; picked: number | null; onGate: (eid: number) => void }): ReactNode {
  const real = new Map(table?.gates.map((gate) => [gate.gate, gate]))
  const shown = new Map(table?.virtual?.gates.map((gate) => [gate.gate, gate]))
  return (
    <section className="card card-pad">
      <div className="xd-head">
        <h2>Bảy cửa</h2>
        <span className="xd-legend"><i className="real" />Tiền thật<i className="virtual" />Tiền ảo</span>
      </div>
      <div className="xd-gates">
        {GATE_ORDER.map((eid) => {
          const gate = GATES[eid]
          const money = real.get(eid)
          const virtual = shown.get(eid)
          const won = revealed !== null && gate.wins(revealed)
          const would = revealed === null && picked !== null && gate.wins(picked)
          return (
            <button key={eid} type="button" className={`xd-gate g${eid}${won ? ' won' : ''}${would ? ' would' : ''}`} onClick={() => onGate(eid)}
              title={GATE_RESULTS[eid].length > 1 ? 'Bấm lại để đổi sang bộ khác cũng ăn cửa này' : 'Bấm để chọn kết quả của cửa này'}>
              <span className="xd-gate-top"><b>{gate.name}</b><em>{rateText(gate.bps)}</em></span>
              {gate.coins.length > 0
                ? <span className="xd-coins" aria-hidden="true">{gate.coins.map((coin, i) => <i key={i} className={`xd-coin ${coin === 1 ? 'white' : 'red'}`} />)}</span>
                : <span className="xd-gate-sub">{eid === 2 ? '0, 2 hoặc 4 trắng' : '1 hoặc 3 trắng'}</span>}
              <span className="xd-gate-real"><Money value={money?.stake ?? 0} /><small>{fmt(money?.people ?? 0)} người</small></span>
              <span className="xd-gate-virtual">{table?.virtual ? <><Money value={virtual?.stake ?? 0} /><small>{fmt(virtual?.people ?? 0)} khách</small></> : <small>Không có bàn ảo</small>}</span>
              {won || would ? <span className="xd-gate-flag">{won ? 'Thắng' : 'Sẽ ăn'}</span> : null}
            </button>
          )
        })}
      </div>
      {table?.virtual ? <p className="xd-note">Tiền ảo gồm khách ngồi ghế và đám đông đứng. Đám đông không có tên nên chỉ đếm khách ngồi ghế.</p> : null}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The road and the last rounds
// ---------------------------------------------------------------------------------------------------------------------------------

function Road({ history }: { history: api.XocDiaTable['history'] }): ReactNode {
  const scroller = useRef<HTMLDivElement | null>(null)
  const rounds = useMemo(() => [...history].reverse(), [history])
  const newest = history[0]?.gn ?? null
  const even = history.filter((round) => round.rt % 2 === 0).length
  const side = newest === null ? null : history[0].rt % 2
  const change = history.findIndex((round) => round.rt % 2 !== side)
  const streak = change < 0 ? history.length : change
  // A new round comes in at the right end: keep it in sight.
  useEffect(() => {
    if (scroller.current) scroller.current.scrollLeft = scroller.current.scrollWidth
  }, [newest])
  // A cell's row and column by the round's own number, so a new round adds a cell and moves none.
  const first = rounds.length > 0 ? Math.floor(rounds[0].gn / ROAD_ROWS) : 0
  return (
    <section className="card card-pad xd-road-card">
      <div className="xd-head">
        <h2>Đường cầu</h2>
        <span className="xd-legend"><i className="even" />Chẵn {even}<i className="odd" />Lẻ {history.length - even}{streak > 1 ? <b>Đang bệt {side === 0 ? 'Chẵn' : 'Lẻ'} {streak}</b> : null}</span>
      </div>
      {rounds.length === 0 ? <p className="xd-dim">Chưa có ván nào.</p> : (
        <div className="xd-road" ref={scroller} tabIndex={0} role="img" aria-label={`${rounds.length} ván gần nhất, mới nhất ở cuối bên phải`}>
          <div className="xd-road-grid">
            {rounds.map((round) => (
              <i key={round.gn} className={`${round.rt % 2 === 0 ? 'even' : 'odd'}${round.gn === newest ? ' new' : ''}`}
                style={{ gridColumn: Math.floor(round.gn / ROAD_ROWS) - first + 1, gridRow: (round.gn % ROAD_ROWS) + 1 }}
                title={`#${round.gn}: ${RESULTS[round.rt].name}`}>{round.rt}</i>
            ))}
          </div>
        </div>
      )}
      <p className="xd-note">Số trong chấm là số quân trắng. Đọc từ trên xuống, trái sang phải; ván mới nhất ở bên phải.</p>
    </section>
  )
}

function LastRounds({ history }: { history: api.XocDiaTable['history'] }): ReactNode {
  return (
    <section className="card card-pad">
      <div className="xd-head"><h2>Lịch sử gần đây</h2><span className="xd-dim">20 ván</span></div>
      <div className="xd-history">
        {history.slice(0, 20).map((round) => (
          <div key={round.gn} className="xd-hist">
            <small>#{round.gn}</small>
            <Coins rt={round.rt} />
            {round.slots ? <Slot cells={round.slots} rt={round.rt} /> : null}
          </div>
        ))}
        {history.length === 0 ? <span className="xd-dim">Chưa có.</span> : null}
      </div>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Hũ Phụng: the meter, the pop asked for the round on the table, the newest asks and pops
// ---------------------------------------------------------------------------------------------------------------------------------

function Jackpot({ jackpot, open, busy, gn, onPop }: { jackpot: NonNullable<api.XocDiaTable['jackpot']>; open: boolean; busy: boolean; gn: number | null; onPop: () => void }): ReactNode {
  const standing = jackpot.asks.find((ask) => ask.status === 1) ?? null
  return (
    <section className="card card-pad xd-jackpot r-phung">
      <img className="xd-jackpot-art" src={`${ART}phung.webp`} alt="" loading="lazy" />
      <div className="xd-jackpot-main">
        <span className="xd-kicker">Hũ Phụng hiện tại</span>
        <strong><Money value={jackpot.pot} /></strong>
        <small className="xd-dim">Mầm {fmt(jackpot.seed)}{jackpot.cap ? `, trần ${fmt(jackpot.cap)}` : ''}. Chỉ nổ khi admin đặt.</small>
      </div>
      <div className="xd-jackpot-act">
        <button type="button" className="btn xd-pop" disabled={busy || !open} onClick={onPop}>Nổ hũ ván này</button>
        <small className={standing ? 'xd-standing' : 'xd-dim'}>
          {standing ? `Đã hẹn nổ ván #${standing.gn} (${standing.askedBy})` : open ? `Ván #${gn ?? '—'} đang nhận cược` : 'Chờ ván mới mở cược'}
        </small>
      </div>
    </section>
  )
}

function JackpotAsks({ asks }: { asks: NonNullable<api.XocDiaTable['jackpot']>['asks'] }): ReactNode {
  return (
    <section className="card card-pad">
      <div className="xd-head"><h2>Hũ Phụng: lệnh và lần nổ</h2><span className="xd-dim">10 gần nhất</span></div>
      {asks.length === 0 ? <span className="xd-dim">Chưa có.</span> : (
        <div className="table-wrap">
          <table className="tbl compact">
            <thead>
              <tr><th>Ván</th><th>Cửa</th><th>Trạng thái</th><th className="num">Tiền hũ</th><th className="num">Người thật</th><th>Bởi</th></tr>
            </thead>
            <tbody>
              {asks.map((ask) => (
                <tr key={ask.id} title={ask.reason ?? undefined}>
                  <td>#{ask.gn}</td>
                  <td>{GATE_NAME(ask.gate)}</td>
                  <td><span className={`xd-ask s${ask.status}`}>{ASK_STATUS[ask.status] ?? ask.status}</span>{ask.status === 3 && ask.reason ? <span className="xd-dim"> {ask.reason}</span> : null}</td>
                  <td className="num">{ask.amount != null ? fmt(ask.amount) : '—'}</td>
                  <td className="num">{ask.realShares > 0 ? `${ask.realShares} · ${fmt(ask.realPaid)}` : '—'}</td>
                  <td>{ask.origin === 2 ? 'Tự nổ (luật)' : ask.askedBy}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page
// ---------------------------------------------------------------------------------------------------------------------------------

export default function XocDia({ onExpired }: { onExpired: () => void }): ReactNode {
  const [gid, setGid] = useState(2009)
  // The Phoenix room first: it has the guests, the jackpot, and the road the lobby shows.
  const [room, setRoom] = useState(PHOENIX.room)
  const [table, setTable] = useState<api.XocDiaTable | null>(null)
  const [skew, setSkew] = useState(0)
  const [stale, setStale] = useState(false)
  const [pick, setPick] = useState<Coins4 | null>(null) // null = chưa chọn (ngẫu nhiên, không ép)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  // The room whose order waiting was shown as the choice already: once a room, never over what the admin chose since.
  const adopted = useRef('')

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      if (document.hidden) {
        return
      }
      let t: Awaited<ReturnType<typeof api.getXocDiaTable>>
      try {
        t = await api.getXocDiaTable(gid, room)
      } catch {
        if (alive) setStale(true)
        return
      }
      if (!alive) {
        return
      }
      if (t.ok) {
        const { now, pending } = t.value
        setTable(t.value)
        setSkew(Date.parse(now) - Date.now())
        setStale(false)
        if (adopted.current !== `${gid}/${room}`) {
          adopted.current = `${gid}/${room}`
          if (pending) setPick([pending.coin1, pending.coin2, pending.coin3, pending.coin4])
        }
      } else if (t.status === 401) {
        onExpired()
      } else {
        setStale(true)
      }
    }
    const wake = (): void => void tick()
    wake()
    const timer = window.setInterval(wake, POLL_MS)
    document.addEventListener('visibilitychange', wake)
    return () => {
      alive = false
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', wake)
    }
  }, [gid, room, reload, onExpired])

  const rooms = ROOMS[gid] ?? []
  const info = rooms[room] ?? { name: `Phòng ${room}`, skin: 'table', art: null, note: '' }
  const phoenix = gid === PHOENIX.gid && room === PHOENIX.room
  const round = table?.round ?? null
  const open = round?.status === 1
  const revealed = round?.status === 2 ? round.rt : null
  const pending = table?.pending ?? null
  const gates = table?.gates
  const stakes = useMemo(() => GATES.map((_, eid) => gates?.find((gate) => gate.gate === eid)?.stake ?? 0), [gates])
  const history = useMemo(() => table?.history ?? [], [table])

  function show(nextGid: number, nextRoom: number): void {
    if (nextGid === gid && nextRoom === room) {
      return
    }
    adopted.current = ''
    setGid(nextGid)
    setRoom(nextRoom)
    setTable(null)
    setPick(null)
  }
  function pickGate(eid: number): void {
    const results = GATE_RESULTS[eid]
    const at = pick ? results.indexOf(rtOf(pick)) : -1
    setPick(RESULTS[results[(at + 1) % results.length]].coins)
  }

  const toast = useCallback((kind: Toast['kind'], text: string): void => {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }, [])

  async function setCau(): Promise<void> {
    if (!pick) {
      return
    }
    setBusy(true)
    const r = await api.setXocDiaResult(gid, room, pick[0], pick[1], pick[2], pick[3], null)
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt cầu ${info.name}: ${RESULTS[rtOf(pick)].name}, áp khi ${open ? 'ván đang cược' : 'ván kế tiếp'} khoá.`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được cầu.')
  }

  async function popPhoenix(): Promise<void> {
    setBusy(true)
    const r = await api.askXocDiaPhoenixJackpot(gid, room, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', api.JACKPOT_OFF_WORDS)
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.gn ?? '—'}`
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ ở ${at}: khi khoá, ít nhất 3 ô hũ giống bát, hũ chia cho mọi người cược cửa của bát theo tiền cược.`)
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'standing':
        toast('info', `${at} đã có lệnh nổ.`)
        break
      case 'closed':
        toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.')
        break
      case 'no_pool':
        toast('err', 'Xóc Đĩa 2009 chưa có hũ.')
        break
      case 'room':
      case 'gate':
        toast('err', 'Chỉ phòng Phụng có hũ.')
        break
      default:
        toast('err', 'Không hẹn nổ được.')
    }
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearXocDiaResult(gid, room)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ cầu chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  return (
    <div className="xd">
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Xóc Đĩa: chỉnh cầu</h1>
          <p className="page-sub reveal d1">Đặt kết quả theo từng phòng. Chỉ áp khi đăng ký đóng.</p>
        </div>
        <div className="page-actions reveal d2">
          {GIDS.map((g) => (
            <button key={g} type="button" className={`xd-chip${g === gid ? ' on' : ''}`} aria-pressed={g === gid} onClick={() => show(g, g === gid ? room : 0)}>{GAMES[g]}</button>
          ))}
        </div>
      </div>

      <RoomPicker gid={gid} room={room} onRoom={(next) => show(gid, next)} />

      <div className="xd-top">
        <Stage key={`${gid}-${room}`} info={info} table={table} skew={skew} stale={stale} stakes={stakes} />
        <SetResult pick={pick} stakes={stakes} pending={pending} open={open} busy={busy} onPick={setPick} onSet={() => void setCau()} onClear={() => void clearCau()} />
      </div>

      {phoenix && table?.jackpot ? <Jackpot jackpot={table.jackpot} open={open} busy={busy} gn={round?.gn ?? null} onPop={() => void popPhoenix()} /> : null}
      <GateBoard table={table} revealed={revealed} picked={pick ? rtOf(pick) : null} onGate={pickGate} />
      <Road history={history} />
      <LastRounds history={history} />
      {phoenix && table?.jackpot ? <JackpotAsks asks={table.jackpot.asks} /> : null}

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </div>
  )
}
