import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { ART, CardHead, Money, Toasts, compact, fmt, timeText, useStill, useToasts } from './taixiuParts'
import './livejackpot.css'

// The jackpots of the two gen-B live tables, Tài Xỉu Live 2305 and Xóc Đĩa Live 2306 (docs/THIET-KE-HU.md §13.10; V811). The result is the
// dealer's, so there is nothing to set: the page shows the pot, the round on the table with its real money, and asks a pop on a gate of the
// round taking bets. The round decides it once the dealer's result is in, just before it is settled; the gate is chosen here, apart from the
// result, as the clients' rules pictures say. Shared by what each name staked on the gate, the guests' names too; the real players' shares
// come from the house's capital. While the table shows HITCLUB's own jackpot (V812) there is nothing to ask: the page shows that pot, its
// pops, and what our table shared of each (V813). The shared parts and their shape: taixiuParts (txp-…); this page's own: livejackpot.css (lj-…).

const POLL_MS = 2000
const TICK_MS = 250
const STALE_MS = 9000
const NOTE_MAX = 500
// The ask function's own guard (V811): an ask needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300
// How long the pop button stays armed after its first tap.
const ARMED_MS = 4000

const STATUS: Record<number, string> = { 1: 'Đang nhận cược', 2: 'Đã khoá, chờ kết quả dealer', 3: 'Đã trả thưởng', 4: 'Đã huỷ, hoàn cược', 5: 'Đang hoàn cược' }
const ASKS: Record<number, string> = { 1: 'Chờ kết quả', 2: 'Đã nổ', 3: 'Đã huỷ' }
const REFUSED: Record<string, string> = {
  closed: 'Không có ván đang nhận cược, hoặc ván sắp khoá. Thử lại ở ván sau.',
  standing: 'Ván này đã có lệnh nổ rồi.',
  gate: 'Cửa không hợp lệ.',
  no_pool: 'Game này không có hũ.',
  source: 'Bàn đang hiện hũ của HITCLUB, trang này không cho nổ được.',
}

// Why a pop of HITCLUB's was not shared at our table.
const UNSHARED: Record<number, string> = {
  1: 'Không chia: ván bên mình đã huỷ và hoàn cược',
  2: 'Không chia: cửa này không có ở bàn mình',
  3: 'Không có người thật ở cửa nổ',
  4: 'Chưa trả: không biết khách trên cửa đã cược bao nhiêu',
  5: 'Không chia: ván đã nổ hũ tự góp',
}

// What came of HITCLUB's pop at our table; bad: money a player is still owed, or an amount told otherwise.
function cameOf(p: api.LiveSourcePop): { text: string; bad?: boolean } | null {
  if (p.shared !== null) {
    if (p.players === 0) return { text: UNSHARED[3] }
    const who = `${p.players} người thật`
    if (p.paidAt === null) return { text: `Chưa trả ${fmt(p.won)} cho ${who}${p.payError ? `, đang thử lại. Lỗi: ${p.payError}` : ''}`, bad: true }
    return { text: `Đã trả ${who} ${fmt(p.won)}` }
  }
  if (p.reason !== null) return { text: UNSHARED[p.reason] ?? 'Không chia', bad: p.reason === 4 }
  return p.due && p.amount !== null ? { text: 'Đang chia' } : null
}

type Gate = { gate: number; name: string; figure: ReactNode; cls: string }

// A moment of another day than today's, perhaps.
function dayTimeText(at: string): string {
  return new Date(at).toLocaleString('vi-VN', { hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit' })
}

type Game = { title: string; eyebrow: string; gates: ReadonlyArray<Gate>; result: (raw: string) => ReactNode }

function Dice({ faces }: { faces: ReadonlyArray<number> }): ReactNode {
  return <span className="lj-dice">{faces.map((face, i) => <img key={i} src={`${ART}dice-${face}.png`} alt="" />)}</span>
}

// Four coins, the red ones first.
function Coins({ reds }: { reds: number }): ReactNode {
  return <span className="lj-coins">{[0, 1, 2, 3].map((i) => <i key={i} className={i < reds ? 'red' : 'white'} />)}</span>
}

// The gates as the rules number them: Games.TaiXiu.LiveBigSmall, and XocDiaLiveSevenGate (Games.XocDia/LiveSevenGates).
const GAMES: Record<number, Game> = {
  2305: {
    title: 'Hũ Tài Xỉu Live',
    eyebrow: 'Tài Xỉu Live',
    gates: [
      { gate: 1, name: 'Tài', figure: <Dice faces={[4, 5, 6]} />, cls: 'red' },
      { gate: 2, name: 'Xỉu', figure: <Dice faces={[1, 2, 3]} />, cls: 'white' },
    ],
    result: (raw) => {
      const faces = [...raw].map(Number)
      const total = faces.reduce((a, b) => a + b, 0)
      return <><Dice faces={faces} /><b>{total} {total > 10 ? 'Tài' : 'Xỉu'}</b></>
    },
  },
  2306: {
    title: 'Hũ Xóc Đĩa Live',
    eyebrow: 'Xóc Đĩa Live',
    gates: [
      { gate: 1, name: 'Chẵn', figure: <span className="lj-word">CHẴN</span>, cls: 'white wide' },
      { gate: 2, name: 'Lẻ', figure: <span className="lj-word">LẺ</span>, cls: 'red wide' },
      { gate: 3, name: '4 Đỏ', figure: <Coins reds={4} />, cls: 'red' },
      { gate: 5, name: '3 Đỏ 1 Trắng', figure: <Coins reds={3} />, cls: 'red' },
      { gate: 7, name: '2 Đỏ 2 Trắng', figure: <Coins reds={2} />, cls: 'white' },
      { gate: 6, name: '1 Đỏ 3 Trắng', figure: <Coins reds={1} />, cls: 'white' },
      { gate: 4, name: '4 Trắng', figure: <Coins reds={0} />, cls: 'white' },
    ],
    // The feed keeps the red faces.
    result: (raw) => {
      const reds = Number(raw)
      return <><Coins reds={reds} /><b>{reds} đỏ {4 - reds} trắng, {reds % 2 === 0 ? 'Chẵn' : 'Lẻ'}</b></>
    },
  },
}

export default function LiveJackpotPage({ gid, onExpired }: { gid: 2305 | 2306; onExpired: () => void }): ReactNode {
  const game = GAMES[gid]
  const still = useStill()
  const { toasts, toast } = useToasts()
  const [table, setTable] = useState<api.LiveJackpotTable | null>(null)
  const [readAt, setReadAt] = useState(0)
  // The server's clock less this machine's, as the last board said it.
  const [skew, setSkew] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [chosen, setChosen] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const [armed, setArmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const alive = useRef(true)

  const read = useCallback(async (): Promise<void> => {
    const r = await api.getLiveJackpotTable(gid).catch(() => null)
    if (!alive.current || r === null) return
    if (r.ok) {
      setTable(r.value)
      setReadAt(Date.now())
      setSkew(new Date(r.value.now).getTime() - Date.now())
    } else if (r.status === 401) onExpired()
  }, [gid, onExpired])

  useEffect(() => {
    alive.current = true
    void read()
    const poll = window.setInterval(() => void read(), POLL_MS)
    const tick = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => {
      alive.current = false
      window.clearInterval(poll)
      window.clearInterval(tick)
    }
  }, [read])

  useEffect(() => {
    if (!armed) return
    const h = window.setTimeout(() => setArmed(false), ARMED_MS)
    return () => window.clearTimeout(h)
  }, [armed])

  const round = table?.round ?? null
  const pot = table?.jackpot ?? null
  const source = table?.source ?? null
  const leftMs = round && round.status === 1 ? Math.max(0, new Date(round.closesAt).getTime() - (now + skew)) : 0
  const windowMs = round ? Math.max(1, new Date(round.closesAt).getTime() - new Date(round.opensAt).getTime()) : 1
  const standing = round ? pot?.asks.find((a) => a.gn === round.gn && a.status !== 3) ?? null : null
  const takes = round !== null && round.status === 1 && leftMs > LAST_MS
  const stale = table !== null && now - readAt > STALE_MS
  const gateName = (gate: number): string => game.gates.find((g) => g.gate === gate)?.name ?? `cửa ${gate}`

  function choose(gate: number): void {
    setChosen(gate)
    setArmed(false)
  }

  async function pop(): Promise<void> {
    if (chosen === null || busy) return
    if (!armed) {
      setArmed(true)
      return
    }
    setArmed(false)
    setBusy(true)
    const r = await api.askLiveJackpot(gid, chosen, note.trim() === '' ? null : note.trim()).catch(() => null)
    setBusy(false)
    if (r === null) toast('err', 'Mất kết nối. Xem danh sách lệnh bên dưới trước khi bấm lại.')
    else if (r.ok && r.value.status === 'asked') {
      toast('ok', `Đã đặt: ván #${r.value.gn ?? '?'} nổ hũ cửa ${gateName(chosen)}.`)
      setChosen(null)
      setNote('')
    } else if (r.ok) toast('err', REFUSED[r.value.reason ?? ''] ?? 'Không đặt được lệnh nổ.')
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Hũ của game này đang tắt trong cấu hình.')
    else if (r.error === 'forbidden') toast('err', 'Chỉ superadmin được nổ hũ.')
    else toast('err', `Không đặt được lệnh nổ (${r.error}).`)
    void read()
  }

  const why = round === null ? 'Chưa có ván nào.'
    : standing ? `Ván #${round.gn} đã có lệnh nổ cửa ${gateName(standing.gate)}.`
    : !takes ? 'Chờ ván sau mở cược.'
    : chosen === null ? 'Chọn một cửa trên bàn.' : null

  return (
    <div className={`lj txp${still ? ' calm' : ''}`}>
      <header className="page-head">
        <div>
          <h1 className="page-title">{game.title} <span className="txp-dim">#{gid}</span></h1>
          {source ? (
            <p className="page-sub">
              Bàn đang hiện <b>hũ thật của HITCLUB</b>, nổ khi bên đó nổ. Trang này chỉ để xem.{' '}
              {source.paidSince === null ? 'Bàn mới hiện số hũ, chưa trả hũ này cho người chơi.'
                : <>Người thật ở cửa nổ được chia theo phần cược của mình trên cửa, vốn nhà cái trả, tính từ ván mở lúc <b className="num">{dayTimeText(source.paidSince)}</b>.</>}
            </p>
          ) : (
            <p className="page-sub">
              Kết quả ván là của dealer nên trang này không chỉnh kết quả. Hũ tự góp theo tiền cược mỗi ván và <b>chỉ nổ khi bạn đặt</b>, ở cửa bạn chọn,
              không theo cửa dealer ra.
            </p>
          )}
        </div>
        <span className={`txp-live${stale ? ' stale' : ''}`} role="status"><i />{table === null ? 'Đang tải…' : stale ? 'Mất kết nối, số liệu cũ' : 'Trực tiếp'}</span>
      </header>

      <section className="lj-stage" aria-label="Hũ và ván trên bàn">
        <div className="lj-pot">
          <span className="lj-eyebrow">Hũ {game.eyebrow}{source ? ' của HITCLUB' : ''}</span>
          <b className="lj-amount num">{source ?? pot ? <Money value={(source ?? pot)!.amount} still={still} /> : '—'}</b>
          <span className="lj-sub">{source ? 'Cập nhật theo từng ván của dealer' : pot ? `Góp ${(pot.contributionBps / 100).toLocaleString('vi-VN')}% tiền cược, nổ xong về ${fmt(pot.seed)}` : ' '}</span>
        </div>

        <div className="lj-round">
          <b className="num">{round ? `#${round.gn}` : '—'}</b>
          <span>{round ? STATUS[round.status] ?? '' : table === null ? 'Đang tải…' : 'Chưa có ván nào'}</span>
          {round?.status === 1 ? <span className="lj-left num" role="timer">{Math.ceil(leftMs / 1000)}s</span> : null}
          {round?.result ? <span className="lj-result">{game.result(round.result)}</span> : null}
        </div>
        <div className="lj-time" aria-hidden="true"><i ref={(el) => { if (el) el.style.transform = `scaleX(${round?.status === 1 ? Math.min(1, leftMs / windowMs) : 0})` }} /></div>

        <div className={`lj-gates g${game.gates.length}`} role={source ? 'group' : 'radiogroup'} aria-label={source ? 'Tiền thật từng cửa' : 'Cửa nổ hũ'}>
          {game.gates.map((g) => {
            const money = table?.gates.find((x) => x.gate === g.gate)
            const popped = standing?.gate === g.gate
            const face = (
              <>
                {g.figure}
                <span className="lj-name">{g.name}</span>
                <span className="lj-real num">{money ? compact(money.stake) : '0'}<small>{money ? `${money.players} người thật` : 'chưa có người thật'}</small></span>
                {popped ? <em>{standing.status === 2 ? 'Đã nổ' : 'Sẽ nổ'}</em> : null}
              </>
            )
            return source ? <div key={g.gate} className={`lj-gate shown ${g.cls}${popped ? ' popped' : ''}`}>{face}</div> : (
              <button key={g.gate} type="button" role="radio" aria-checked={chosen === g.gate}
                className={`lj-gate ${g.cls}${chosen === g.gate ? ' on' : ''}${popped ? ' popped' : ''}`} onClick={() => choose(g.gate)}>
                {face}
              </button>
            )
          })}
        </div>
      </section>

      <div className="lj-cols">
        {source ? <section className="txp-card" aria-label="HITCLUB nổ hũ">
          <CardHead title="HITCLUB nổ hũ" sub="mới nhất trước" />
          {source.pops.length === 0 ? <p className="txp-empty">Chưa ghi được lần nổ nào.</p> : (
            <ul className="lj-list pops">
              {source.pops.map((p) => {
                const came = cameOf(p)
                return <li key={p.gn}>
                  <span className="lj-who"><b className="num">#{p.gn}</b><small>{p.eid === null ? 'chưa rõ cửa' : p.gate === null ? `cửa lạ (số ${p.eid})` : gateName(p.gate)}</small></span>
                  <span className="lj-came">{p.amount ?? p.shared ? <b className="num">{fmt((p.amount ?? p.shared)!)}</b> : <small>Vừa nổ, chờ HITCLUB báo số tiền</small>}
                    {came ? <small className={came.bad ? 'bad' : undefined}>{came.text}</small> : null}
                    {p.shared !== null && p.amount !== null && p.shared !== p.amount ? <small className="bad">Bàn mình đã chia {fmt(p.shared)}, HITCLUB báo {fmt(p.amount)}</small> : null}
                    {p.otherEid !== null || p.otherAmount !== null ? <small>HITCLUB báo lại khác: {p.otherEid === null ? '' : `cửa số ${p.otherEid}`}{p.otherEid !== null && p.otherAmount !== null ? ', ' : ''}{p.otherAmount === null ? '' : fmt(p.otherAmount)}. Đang giữ lần báo đầu.</small> : null}</span>
                  <small className="lj-by">{p.at ?? timeText(p.recordedAt)}</small>
                </li>
              })}
            </ul>
          )}
        </section> : <section className="txp-card" aria-label="Nổ hũ">
          <CardHead title="Nổ hũ" sub={chosen === null ? null : <>cửa <b>{gateName(chosen)}</b></>} />
          <label className="lj-note">
            <span>Ghi chú (không bắt buộc)</span>
            <input className="input" value={note} maxLength={NOTE_MAX} onChange={(e) => setNote(e.target.value)} />
          </label>
          <button type="button" className={`btn block ${armed ? 'danger' : 'primary'} lj-go`} disabled={why !== null || busy} onClick={() => void pop()}>
            {busy ? 'Đang đặt…' : armed && chosen !== null ? `Bấm lần nữa để nổ cửa ${gateName(chosen)}` : 'Nổ hũ ở ván này'}
          </button>
          <p className="lj-why" role="status">{why ?? ' '}</p>
          <p className="txp-hint">
            Hũ nổ khi có kết quả dealer, ngay trước lúc trả thưởng, và chia theo tiền cược trên cửa cho mọi người cược cửa đó, kể cả tên khách
            trên bàn. Phần của người thật do vốn nhà cái trả. Cửa không có ai cược, hoặc ván bị huỷ, thì lệnh tự huỷ.
          </p>
        </section>}

        <section className="txp-card" aria-label="Người thật trong ván">
          <CardHead title="Người thật trong ván" sub={table ? `${table.bettors.length} người` : null} />
          {!table || table.bettors.length === 0 ? <p className="txp-empty">Chưa có người thật cược ván này.</p> : (
            <ul className="lj-list">
              {table.bettors.map((b) => (
                <li key={b.id}>
                  <span className="lj-who"><b>{b.username}</b>{b.name !== b.username ? <small>{b.name}</small> : null}</span>
                  <span className="lj-chips">{b.gates.map((x) => <span key={x.gate} className="num">{gateName(x.gate)} {compact(x.stake)}</span>)}</span>
                  <span className="num">{b.returned === null ? fmt(b.stake) : `trả ${fmt(b.returned)}`}</span>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>

      {source && pot?.asks.length === 0 ? null : <section className="txp-card" aria-label="Lệnh nổ gần nhất">
        <CardHead title={source ? 'Lệnh nổ của hũ tự góp trước đây' : 'Lệnh nổ gần nhất'} sub="mới nhất trước" />
        {!pot || pot.asks.length === 0 ? <p className="txp-empty">Chưa có lệnh nào.</p> : (
          <ul className="lj-list">
            {pot.asks.map((a) => (
              <li key={a.id} className={`s${a.status}`}>
                <span className="lj-who"><b className="num">#{a.gn}</b><small>{gateName(a.gate)}</small></span>
                <span className="lj-state">{ASKS[a.status] ?? a.status}</span>
                <span className="lj-came">
                  {a.status === 2 && a.amount !== null ? <><b className="num">{fmt(a.amount)}</b><small>{a.realShares > 0 ? `${a.realShares} người thật nhận ${fmt(a.realPaid)}` : 'không có người thật trên cửa'}</small></>
                    : a.reason ? <small>{a.reason}</small> : null}
                </span>
                <small className="lj-by">{a.askedBy.replace(/^admin:/, '')}, {timeText(a.askedAt)}{a.note ? `, “${a.note}”` : ''}</small>
              </li>
            ))}
          </ul>
        )}
      </section>}
      <Toasts list={toasts} />
    </div>
  )
}
