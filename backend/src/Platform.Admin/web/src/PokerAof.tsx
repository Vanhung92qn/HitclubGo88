import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { PokerAofBoard, PokerAofBotsInput, PokerAofHand, PokerAofTableRow } from './api'
import './baucua.css'
import './sicbo.css'
import './xidach.css'
import './pokeraof.css'

// Poker AOF (gid 426; docs/THIET-KE-POKER-AOF.md §11): every open table and its hand with every hole (the admin sees them all), the levers —
// the bias by label and a player's set hand at the deal, a hand's set winner at its close (only the board is chosen, after every seat
// decided) —, the auto-lose dial (the "Auto thua" page: where people and bots meet at a showdown, the board that leaves the bots the most),
// the bots' settings, the last hands. The levers play only while sign-up is closed.
const POLL_MS = 2000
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
const ACTIONS = ['—', 'Tất tay', 'Bỏ bài', 'Hết giờ (máy bỏ)']
const WISHES: Record<number, string> = { 1: 'Mạnh nhất', 2: 'Yếu nhất', 3: 'Đích danh' }
const LEVERS: Record<number, string> = { 1: 'Set bài', 2: 'Bias', 3: 'Set thắng', 4: 'Auto thua' }
const SKILLS: Record<number, string> = { 1: 'Mới tập', 2: 'Mốc', 3: 'Cao thủ' }
const STATUS = ['', 'Đang lượt', 'Đã đóng', 'Đã trả thưởng']
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}
function signed(n: number): string {
  return n > 0 ? `+${money(n)}` : n < 0 ? `−${money(-n)}` : '0'
}
function tone(n: number): string {
  return n > 0 ? 'pnl-up' : n < 0 ? 'pnl-dn' : ''
}
function cardName(code: number): string {
  return `${FACES[Math.floor(code / 4)]}${SUITS[code % 4]}`
}

function Cards({ cards }: { cards: readonly number[] | null | undefined }): ReactNode {
  if (!cards || cards.length === 0) return <span className="muted-sm">—</span>
  return (
    <span className="xd-cards">
      {cards.map((code) => <span key={code} className={`xd-card${code % 4 >= 2 ? ' red' : ''}`}>{cardName(code)}</span>)}
    </span>
  )
}

function Who({ label, name, machine }: { label: number; name: string; machine: boolean }): ReactNode {
  const tag = LABELS[label] ?? LABELS[1]
  return (
    <span className="nmcell">
      <span className={`tag ${tag.cls}`}>{machine && tag.name !== 'BOT' ? 'MÁY' : tag.name}</span>
      <span className="u">{name}</span>
    </span>
  )
}

function Levers({ hand }: { hand: PokerAofHand }): ReactNode {
  if (hand.levers.length === 0) return <span className="muted-sm">—</span>
  return (
    <span className="pk-levers">
      {hand.levers.map((l) => <span key={l.lever} className={`pill ${l.reached ? 'ok' : 'fail'}`}>{LEVERS[l.lever] ?? l.lever}{l.reached ? '' : ' · không đạt'}</span>)}
    </span>
  )
}

export default function PokerAof({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<PokerAofBoard | null>(null)
  const [failed, setFailed] = useState(false)
  const [reload, setReload] = useState(0)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [bias, setBias] = useState<{ percent: number; ranks: number[] } | null>(null)
  const [bots, setBots] = useState<PokerAofBotsInput | null>(null)
  const [holePlayer, setHolePlayer] = useState('')
  const [wish, setWish] = useState(1)
  const [named, setNamed] = useState<[number, number]>([0, 3])
  const [note, setNote] = useState('')
  const toastId = useRef(0)

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const result = await api.getPokerAofTable()
      if (!live) return
      if (result.ok) {
        setBoard(result.value)
        setFailed(false)
      } else if (result.status === 401) {
        onExpired()
      } else {
        setFailed(true)
      }
    }
    void load()
    const timer = window.setInterval(() => void load(), POLL_MS)
    return () => {
      live = false
      window.clearInterval(timer)
    }
  }, [onExpired, reload])

  // The forms start from what the board says, once; a save reloads them.
  useEffect(() => {
    if (!board) return
    if (!bias && board.bias) setBias({ percent: board.bias.percent, ranks: [board.bias.rankTest, board.bias.rankBot, board.bias.rankVip, board.bias.rankOther] })
    if (!bots && board.bots) {
      const { changedBy: _by, changedAt: _at, ...input } = board.bots
      setBots(input)
    }
  }, [board, bias, bots])

  function toast(kind: Toast['kind'], text: string): void {
    const id = ++toastId.current
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4700)
  }

  function refused(error: string, status: number): void {
    if (status === 401) onExpired()
    else if (error === 'disabled') toast('err', 'Chỉ dùng được khi đăng ký đóng.')
    else if (error === 'player') toast('err', 'Không có người chơi này (hoặc đã bỏ bài, không ở ván).')
    else if (error === 'hand') toast('err', 'Ván không còn ở lượt hành động.')
    else if (error === 'out_of_bounds') toast('err', 'Giá trị ngoài giới hạn.')
    else if (error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không thực hiện được.')
  }

  async function run<T>(call: Promise<api.Result<T>>, done: string): Promise<void> {
    setBusy(true)
    const result = await call
    setBusy(false)
    if (result.ok) {
      toast('ok', done)
      setReload((x) => x + 1)
    } else refused(result.error, result.status)
  }

  const tables = board?.tables ?? []
  const playing = tables.filter((t) => t.hand && t.hand.status < 3)
  const day = board?.day
  const people = tables.flatMap((t) => t.seats.filter((s) => !s.machine))

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Poker AOF — chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Set bài (2 lá của một người ở ván kế tiếp) và bias theo nhãn chọn lá lúc chia; set thắng và auto thua chỉ chọn 5 lá chung lúc đóng —
            sau khi mọi người đã tất tay hay bỏ. Chỉ chạy khi đăng ký đóng.
          </p>
        </div>
      </div>

      <div className="card card-pad reveal d2 xd-top">
        <div><span className="t-label">Công tắc</span><span className={`pill ${board?.open ? 'ok' : 'fail'}`}>{board?.open ? 'Mở' : 'Đóng'}</span></div>
        <div><span className="t-label">Auto thua</span><b className="num">{board ? `${board.autoLosePercent}%` : '—'}</b><span className="muted-sm">chỉnh ở mục Auto thua</span></div>
        <div><span className="t-label">Bàn đang có ván</span><b className="num">{playing.length}</b></div>
        <div><span className="t-label">Hôm nay</span><b className="num">{day ? `${day.hands} ván` : '—'}</b></div>
        <div><span className="t-label">Phế</span><b className="num">{day ? money(day.rake) : '—'}</b></div>
        <div><span className="t-label">Người ±</span><b className={`num ${tone(day?.peopleNet ?? 0)}`}>{day ? signed(day.peopleNet) : '—'}</b></div>
        <div><span className="t-label">Bot ±</span><b className={`num ${tone(day?.botsNet ?? 0)}`}>{day ? signed(day.botsNet) : '—'}</b></div>
        <div><span className="t-label">Ván bị chỉnh</span><b className="num">{day?.steered ?? '—'}</b></div>
        {failed ? <div className="muted-sm pnl-dn">Không đọc được — đang thử lại.</div> : null}
      </div>

      <div className="pk-grid" style={{ marginTop: '1rem' }}>
        {/* Set bài */}
        <div className="card card-pad reveal d2 pk-form">
          <div className="bc-section-head"><span className="t-h">Set bài (ván kế tiếp của người chơi)</span></div>
          <select className="input" value={holePlayer} onChange={(e) => setHolePlayer(e.target.value)} aria-label="Người chơi">
            <option value="">— chọn người đang ngồi —</option>
            {people.map((s) => <option key={s.playerId} value={s.playerId}>{s.name} (#{s.playerId})</option>)}
          </select>
          <input className="input" inputMode="numeric" placeholder="hoặc id người chơi" value={holePlayer} onChange={(e) => setHolePlayer(e.target.value.replace(/\D/g, ''))} />
          <div className="sb-chips" role="radiogroup" aria-label="Kiểu">
            {[1, 2, 3].map((w) => (
              <button key={w} type="button" role="radio" aria-checked={wish === w} className={`chip${wish === w ? ' active' : ''}`} onClick={() => setWish(w)}>{WISHES[w]}</button>
            ))}
          </div>
          {wish === 3 ? (
            <div className="pk-named">
              {[0, 1].map((i) => (
                <select key={i} className="input" value={named[i]} aria-label={`Lá ${i + 1}`}
                  onChange={(e) => setNamed((n) => (i === 0 ? [Number(e.target.value), n[1]] : [n[0], Number(e.target.value)]))}>
                  {Array.from({ length: 52 }, (_, code) => <option key={code} value={code}>{cardName(code)}</option>)}
                </select>
              ))}
            </div>
          ) : null}
          <input className="input" placeholder="Ghi chú (không bắt buộc)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
          <div className="sb-actions">
            <button type="button" className="btn primary" disabled={busy || holePlayer === '' || (wish === 3 && named[0] === named[1])}
              onClick={() => void run(api.setPokerAofHole(Number(holePlayer), wish, wish === 3 ? named : null, note.trim() === '' ? null : note.trim()), 'Đã đặt — áp ở ván kế tiếp của người này.')}>
              Đặt
            </button>
          </div>
        </div>

        {/* Bias */}
        <div className="card card-pad reveal d2 pk-form">
          <div className="bc-section-head"><span className="t-h">Bias theo nhãn (lúc chia)</span></div>
          {bias ? (
            <>
              <label className="pk-field"><span className="t-label">Phần trăm ván</span>
                <input className="input" type="number" min={0} max={100} value={bias.percent} onChange={(e) => setBias({ ...bias, percent: Number(e.target.value) })} />
              </label>
              <div className="pk-ranks">
                {['TEST', 'BOT', 'VIP', 'Còn lại'].map((name, i) => (
                  <label key={name} className="pk-field"><span className="t-label">Hạng {name}</span>
                    <select className="input" value={bias.ranks[i]} onChange={(e) => setBias({ ...bias, ranks: bias.ranks.map((r, j) => (j === i ? Number(e.target.value) : r)) })}>
                      {[0, 1, 2, 3, 4].map((r) => <option key={r} value={r}>{r}</option>)}
                    </select>
                  </label>
                ))}
              </div>
              <p className="muted-sm">Ở số ván này, bài mạnh nhất của ván về hạng cao nhất. 0 % = tắt.</p>
              <div className="sb-actions">
                <button type="button" className="btn primary" disabled={busy}
                  onClick={() => void run(api.setPokerAofBias(bias.percent, bias.ranks[0], bias.ranks[1], bias.ranks[2], bias.ranks[3]), 'Đã lưu bias.')}>Lưu</button>
              </div>
            </>
          ) : <span className="muted-sm">—</span>}
        </div>

        {/* Bot */}
        <div className="card card-pad reveal d2 pk-form">
          <div className="bc-section-head"><span className="t-h">Bot</span></div>
          {bots ? (
            <>
              <div className="sb-chips">
                {[true, false].map((on) => (
                  <button key={String(on)} type="button" className={`chip${bots.enabled === on ? ' active' : ''}`} onClick={() => setBots({ ...bots, enabled: on })}>{on ? 'Bật' : 'Tắt'}</button>
                ))}
                {[1, 2, 3].map((s) => (
                  <button key={s} type="button" className={`chip${bots.skill === s ? ' active' : ''}`} onClick={() => setBots({ ...bots, skill: s })}>{SKILLS[s]}</button>
                ))}
              </div>
              <div className="pk-ranks">
                {([
                  ['waitingPerGroup', 'Bot chờ mỗi nhóm'], ['joinMinMs', 'Vào bàn từ (ms)'], ['joinMaxMs', 'đến (ms)'], ['thinkMinMs', 'Nghĩ từ (ms)'],
                  ['thinkMaxMs', 'đến (ms)'], ['handsMin', 'Số ván từ'], ['handsMax', 'đến'],
                ] as const).map(([key, name]) => (
                  <label key={key} className="pk-field"><span className="t-label">{name}</span>
                    <input className="input" type="number" value={bots[key]} onChange={(e) => setBots({ ...bots, [key]: Number(e.target.value) })} />
                  </label>
                ))}
              </div>
              <div className="sb-actions">
                <button type="button" className="btn primary" disabled={busy} onClick={() => void run(api.setPokerAofBots(bots), 'Đã lưu cài đặt bot.')}>Lưu</button>
              </div>
            </>
          ) : <span className="muted-sm">—</span>}
        </div>
      </div>

      {/* Các bàn */}
      <div className="xd-tables" style={{ marginTop: '1rem' }}>
        {tables.filter((t) => t.seats.length > 0).map((t) => (
          <TableCard key={t.id} table={t} busy={busy}
            onWinner={(hand, player, name) => void run(api.setPokerAofWinner(hand, player, null), `Đã đặt ${name} thắng — áp lúc đóng ván.`)}
            onPick={(player) => setHolePlayer(String(player))} />
        ))}
      </div>

      {/* Lệnh */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head"><span className="t-h">Lệnh set bài · {board?.holeOrders.length ?? 0}</span></div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead><tr><th>Lệnh</th><th>Người chơi</th><th>Kiểu</th><th>Trạng thái</th><th>Ai đặt</th><th>Giờ</th><th /></tr></thead>
            <tbody>
              {(board?.holeOrders ?? []).length === 0 ? <tr><td colSpan={7} className="tbl-empty">Chưa có lệnh nào.</td></tr> : null}
              {(board?.holeOrders ?? []).map((o) => (
                <tr key={o.id}>
                  <td>#{o.id}</td>
                  <td>{o.name} <span className="muted-sm">#{o.playerId}</span></td>
                  <td>{WISHES[o.wish]} {o.named ? <Cards cards={o.named} /> : null}</td>
                  <td>{o.status === 1 ? <span className="pill wait">Chờ ván kế</span> : o.status === 2 ? <span className="pill ok">Đã áp · ván {o.handId}</span> : <><span className="pill">Huỷ</span> <span className="muted-sm">{o.reason}</span></>}</td>
                  <td className="muted-sm">{o.createdBy}{o.note ? ` · ${o.note}` : ''}</td>
                  <td className="muted-sm">{VN_TIME.format(new Date(o.appliedAt ?? o.createdAt))}</td>
                  <td>{o.status === 1 ? <button type="button" className="btn" disabled={busy} onClick={() => void run(api.cancelPokerAofHole(o.id), 'Đã huỷ lệnh.')}>Huỷ</button> : null}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div className="bc-section-head" style={{ marginTop: '1rem' }}><span className="t-h">Lệnh set thắng · {board?.winnerOrders.length ?? 0}</span></div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead><tr><th>Lệnh</th><th>Ván</th><th>Người thắng</th><th>Trạng thái</th><th>Ai đặt</th><th>Giờ</th><th /></tr></thead>
            <tbody>
              {(board?.winnerOrders ?? []).length === 0 ? <tr><td colSpan={7} className="tbl-empty">Chưa có lệnh nào.</td></tr> : null}
              {(board?.winnerOrders ?? []).map((o) => (
                <tr key={o.id}>
                  <td>#{o.id}</td>
                  <td>#{o.gn}</td>
                  <td>{o.name}</td>
                  <td>
                    {o.status === 1 ? <span className="pill wait">Chờ đóng ván</span>
                      : o.status === 3 ? <><span className="pill">Huỷ</span> <span className="muted-sm">{o.reason}</span></>
                        : o.reached ? <span className="pill ok">Đạt</span> : <><span className="pill fail">Không đạt</span> <span className="muted-sm">{o.reason}</span></>}
                  </td>
                  <td className="muted-sm">{o.createdBy}{o.note ? ` · ${o.note}` : ''}</td>
                  <td className="muted-sm">{VN_TIME.format(new Date(o.appliedAt ?? o.createdAt))}</td>
                  <td>{o.status === 1 ? <button type="button" className="btn" disabled={busy} onClick={() => void run(api.cancelPokerAofWinner(o.id), 'Đã huỷ lệnh.')}>Huỷ</button> : null}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {/* Lịch sử */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Lịch sử · {board?.history.length ?? 0} ván gần nhất</span>
          <span className="muted-sm">{(board?.history ?? []).filter((h) => h.steered).length} ván bị chỉnh</span>
        </div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead><tr><th>Ván</th><th>Giờ</th><th>Mù</th><th>Bảng</th><th>Ghế</th><th className="num">Phế</th><th>Chỉnh</th></tr></thead>
            <tbody>
              {(board?.history ?? []).length === 0 ? <tr><td colSpan={7} className="tbl-empty">Chưa có ván nào.</td></tr> : null}
              {(board?.history ?? []).map((h) => (
                <tr key={h.id}>
                  <td>#{h.gn}</td>
                  <td className="muted-sm">{h.closedAt ? VN_TIME.format(new Date(h.closedAt)) : '—'}</td>
                  <td className="muted-sm">{money(h.smallBlind)}/{money(h.bigBlind)}</td>
                  <td>{h.showdown ? <Cards cards={h.board} /> : <span className="muted-sm">không so</span>}</td>
                  <td>
                    <div className="pk-seats">
                      {h.seats.map((s) => (
                        <div key={s.seat} className="pk-seat-line">
                          <Who label={s.label} name={s.name} machine={s.machine} /> <Cards cards={s.hole} />
                          <span className="muted-sm">{ACTIONS[s.action]}</span>
                          <b className={`num ${tone(s.net ?? 0)}`}>{s.net === null ? '—' : signed(s.net)}</b>
                        </div>
                      ))}
                    </div>
                  </td>
                  <td className="num">{h.rake === null ? '—' : money(h.rake)}</td>
                  <td><Levers hand={h} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <div className="toasts" aria-live="polite">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </>
  )
}

function TableCard({ table, busy, onWinner, onPick }: {
  table: PokerAofTableRow
  busy: boolean
  onWinner: (hand: number, player: number, name: string) => void
  onPick: (player: number) => void
}): ReactNode {
  const hand = table.hand
  const live = hand !== null && hand.status < 3
  return (
    <div className={`card card-pad xd-table${hand?.steered && live ? ' pending' : ''}`}>
      <div className="xd-table-head">
        <b>Bàn #{table.id} · {money(table.smallBlind)}/{money(table.bigBlind)} · {table.capacity} ghế</b>
        {hand ? <span className={`pill ${live ? 'wait' : ''}`}>#{hand.gn} · {STATUS[hand.status]}</span> : <span className="pill">Chưa có ván</span>}
      </div>
      {live && hand ? (
        <>
          <div className="xd-dealer"><span className="t-label">Bảng</span>{hand.board ? <Cards cards={hand.board} /> : <span className="muted-sm">chưa lật</span>}<Levers hand={hand} /></div>
          <div className="xd-hands">
            {hand.seats.map((s) => (
              <div key={s.seat} className="xd-hand-row">
                <span className="muted-sm">{s.seat === hand.button ? 'D' : s.seat === hand.smallBlindSeat ? 'SB' : s.seat === hand.bigBlindSeat ? 'BB' : `G${s.seat}`}</span>
                <span className="xd-who"><Who label={s.label} name={s.name} machine={s.machine} /></span>
                <Cards cards={s.hole} />
                <span className="muted-sm">{hand.turnSeat === s.seat ? 'đến lượt' : ACTIONS[s.action]}{s.oddsDeal !== null ? ` · ${(s.oddsDeal / 10).toFixed(1)}%` : ''}</span>
                {hand.status === 1 && s.action <= 1 ? (
                  <button type="button" className="btn" disabled={busy} onClick={() => onWinner(hand.id, s.playerId, s.name)}>Set thắng</button>
                ) : null}
              </div>
            ))}
          </div>
        </>
      ) : null}
      <div className="xd-hands">
        {table.seats.map((s) => (
          <div key={s.seat} className="xd-hand-row">
            <span className="muted-sm">Ghế {s.seat}</span>
            <span className="xd-who"><Who label={s.label} name={s.name} machine={s.machine} /></span>
            <span className="num">{money(s.stack)}</span>
            {s.sittingOut ? <span className="pill">Giữ chỗ</span> : null}
            {s.leaving ? <span className="pill">Rời sau ván</span> : null}
            {!s.machine ? <button type="button" className="btn" disabled={busy} onClick={() => onPick(s.playerId)}>Set bài</button> : null}
          </div>
        ))}
      </div>
    </div>
  )
}
