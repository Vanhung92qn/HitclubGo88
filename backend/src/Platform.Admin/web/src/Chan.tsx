import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { ChanBoard, ChanEvent, ChanRoundBody, ChanSettingsInput, ChanTableRow } from './api'
import './baucua.css'
import './sicbo.css'
import './xidach.css'
import './pokeraof.css'

// Chắn (gid 408; docs/THIET-KE-CHAN.md §15): every open table and its live round with every card (the hands, the laid pairs, the spots,
// the stock in its order — the admin sees them all), the levers — the bias by label at the dealer's flip, a player's order for its next
// round (Thiên Ù, Ù sớm, Không ù: the deal and the stock policy), the auto-lose dial (the "Auto thua" page: rounds where bots and people
// play together, the stock feeds the bots and starves the people) —, the bots' switch, the orders, the last rounds and each one in full.
// The levers play only while sign-up is closed.
const POLL_MS = 2000
const RANKS = ['Nhị', 'Tam', 'Tứ', 'Ngũ', 'Lục', 'Thất', 'Bát', 'Cửu']
const SUITS = ['Vạn', 'Văn', 'Sách']
const RED = new Set([6, 7, 22, 23, 24])
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
const KINDS: Record<number, string> = { 1: 'Thiên Ù', 2: 'Ù sớm', 3: 'Không ù' }
const LEVERS: Record<number, string> = { 1: 'Bias', 2: 'Thiên Ù', 3: 'Ù sớm', 4: 'Không ù', 5: 'Auto thua' }
const RULES: Record<number, string> = { 1: 'Tự do', 2: '4-11', 3: 'Suông', 4: '4-7' }
const STAGES: Record<string, string> = {
  DealerDraw: 'Bốc cái', Dealt: 'Đang chia', Opening: 'Nhà cái xét Thiên Ù', Discard: 'Đánh', Turn: 'Ăn hoặc bốc', Drawn: 'Ăn hoặc dưới',
  Window: 'Chờ ù / chíu', OverWin: 'Chờ ù đè', Return: 'Trả cửa', Calling: 'Xướng', Ended: 'Hết ván',
}
const PATTERNS: Record<number, string> = {
  1: 'Suông', 2: 'Thông', 3: 'Trì', 4: 'Thiên Ù', 5: 'Địa Ù', 6: 'Chíu', 7: 'Chíu Ù', 8: 'Bòn', 9: 'Ù Bòn', 10: 'Thiên Khai',
  11: 'Phá Thiên', 12: 'Bạch Thủ', 13: 'Bạch Thủ Chi', 14: 'Thập Thành', 15: 'Bạch Định', 16: 'Tám Đỏ', 18: 'Cá Lội Sân Đình',
  20: 'Kính Tứ Chi', 21: 'Lèo', 22: 'Tôm', 23: 'Hoa Rơi Cửa Phật', 24: 'Ngư Ông Bắt Cá', 25: 'Nhà Lầu Xe Hơi Hoa Rơi Cửa Phật',
}
const WAYS: Record<string, string> = { Drawn: 'lá bốc', ClaimWin: 'chíu ù', AtDeal: 'Thiên Ù' }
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
function faceOf(id: number): number {
  return Math.floor(id / 4)
}
function cardName(id: number): string {
  const face = faceOf(id)
  return face === 24 ? 'Chi Chi' : `${RANKS[face % 8]} ${SUITS[Math.floor(face / 8)]}`
}
function cardsText(ids: readonly number[] | undefined): string {
  return (ids ?? []).map(cardName).join(', ')
}

function Cards({ cards, next }: { cards: readonly number[] | null | undefined; next?: number | null }): ReactNode {
  if (!cards || cards.length === 0) return <span className="muted-sm">—</span>
  return (
    <span className="xd-cards">
      {cards.map((id, i) => (
        <span key={`${id}-${i}`} className={`xd-card${RED.has(faceOf(id)) ? ' red' : ''}`} style={next === i ? { outline: '2px solid currentColor' } : undefined}
          title={next === i ? 'Lá sẽ bốc kế tiếp' : undefined}>
          {cardName(id)}
        </span>
      ))}
    </span>
  )
}

function Who({ label, name }: { label: number; name: string }): ReactNode {
  const tag = LABELS[label] ?? LABELS[1]
  return (
    <span className="nmcell">
      <span className={`tag ${tag.cls}`}>{tag.name}</span>
      <span className="u">{name}</span>
    </span>
  )
}

// One event of a round, as words.
function said(e: ChanEvent, names: readonly string[]): string {
  const who = (seat?: number): string => (seat === undefined ? '' : names[seat] ?? `Ghế ${seat}`)
  const card = cardsText(e.cards)
  switch (e.type) {
    case 'StockChosen': return `${who(e.seat)} chọn nhóm ${e.group} làm nọc`
    case 'DealerFound': return `Lật ${card}: ${who(e.seat)} cầm cái`
    case 'Opened': return `Chia xong — ${who(e.seat)} đi trước`
    case 'Discarded': return `${who(e.seat)} đánh ${card}`
    case 'Drew': return `${who(e.seat)} bốc ${card}`
    case 'Passed': return `${who(e.seat)} dưới ${card}`
    case 'Ate': return `${who(e.seat)} ăn ${cardName(e.cards![1])} của ${who(e.from)} bằng ${cardName(e.cards![0])}`
    case 'WindowOpened': return `Chờ ${(e.seats ?? []).map((s) => who(s)).join(', ')} quyết với ${card}`
    case 'Claimed': return `${who(e.seat)} chíu ${card}`
    case 'SkippedClaim': return `${who(e.seat)} bỏ chíu`
    case 'Returned': return `${who(e.seat)} trả cửa ${card} cho ${who(e.to)}`
    case 'WinDeclared': return `${who(e.seat)} báo ù${e.byClaim ? ' (chíu ù)' : ''}`
    case 'SkippedWin': return `${who(e.seat)} bỏ ù`
    case 'Faulted': return `${who(e.seat)} phạm lỗi ${String(e.fault).padStart(4, '0')} (${card})`
    case 'Flagged': return `${who(e.seat)} bị báo`
    case 'Won': return `${who(e.seat)} ù — ${WAYS[e.way ?? ''] ?? e.way}`
    case 'Called': return `${who(e.seat)} xướng ${(e.called ?? []).map((p) => PATTERNS[p] ?? p).join(', ') || '(không xướng)'} — ${e.outcome === 'Right' ? 'đúng' : 'sai'}, ${e.points} điểm`
    case 'Drawn': return `Hoà cả làng (${e.reason === 'StockOut' ? 'hết nọc' : 'mọi ghế bị báo'})`
    case 'MachinePlayed': return `Máy đánh hộ ${who(e.seat)}: ${e.move}`
    default: return e.type
  }
}

export default function Chan({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<ChanBoard | null>(null)
  const [failed, setFailed] = useState(false)
  const [reload, setReload] = useState(0)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [settings, setSettings] = useState<ChanSettingsInput | null>(null)
  const [player, setPlayer] = useState('')
  const [kind, setKind] = useState(1)
  const [note, setNote] = useState('')
  const [detail, setDetail] = useState<ChanRoundBody | null>(null)
  const toastId = useRef(0)

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const result = await api.getChanTable()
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

  // The form starts from what the board says, once; a save reloads it.
  useEffect(() => {
    if (!board?.settings || settings) return
    const { updatedBy: _by, updatedAt: _at, ...input } = board.settings
    setSettings(input)
  }, [board, settings])

  function toast(type: Toast['kind'], text: string): void {
    const id = ++toastId.current
    setToasts((list) => [...list, { id, kind: type, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4700)
  }

  function refused(error: string, status: number): void {
    if (status === 401) onExpired()
    else if (error === 'disabled') toast('err', 'Chỉ dùng được khi đăng ký đóng.')
    else if (error === 'player') toast('err', 'Không có người chơi này.')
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

  async function open(round: number): Promise<void> {
    const result = await api.getChanRound(round)
    if (result.ok) setDetail(result.value)
    else refused(result.error, result.status)
  }

  const tables = board?.tables ?? []
  const playing = tables.filter((t) => t.round)
  const day = board?.day
  const people = tables.flatMap((t) => t.seats.filter((s) => s.kind !== 2))

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chắn — chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Mọi cần gạt chạy lúc lật cái (trước đó chưa ai thấy lá nào): chọn lại bộ bài, và đặt cách bốc nọc cho cả ván — nọc "nuôi" một ghế
            (lá nó chờ lên trước) hoặc "chặn" một ghế (lá nó chờ xuống đáy). Chắn ù gần như chỉ bằng lá nọc, nên đây là cần gạt thắng thua. Chỉ chạy
            khi đăng ký đóng.
          </p>
        </div>
      </div>

      <div className="card card-pad reveal d2 xd-top">
        <div><span className="t-label">Công tắc</span><span className={`pill ${board?.open ? 'ok' : 'fail'}`}>{board?.open ? 'Mở' : 'Đóng'}</span></div>
        <div><span className="t-label">Auto thua</span><b className="num">{board ? `${board.autoLosePercent}%` : '—'}</b><span className="muted-sm">chỉnh ở mục Auto thua</span></div>
        <div><span className="t-label">Bàn đang có ván</span><b className="num">{playing.length}</b></div>
        <div><span className="t-label">Hôm nay</span><b className="num">{day ? `${day.rounds} ván · ${day.wins} ù · ${day.draws} hoà` : '—'}</b></div>
        <div><span className="t-label">Phế</span><b className="num">{day ? money(day.rake) : '—'}</b></div>
        <div><span className="t-label">Người ±</span><b className={`num ${tone(day?.peopleNet ?? 0)}`}>{day ? signed(day.peopleNet) : '—'}</b></div>
        <div><span className="t-label">Bot ±</span><b className={`num ${tone(day?.botsNet ?? 0)}`}>{day ? signed(day.botsNet) : '—'}</b></div>
        <div><span className="t-label">Ván bị chỉnh</span><b className="num">{day?.steered ?? '—'}</b></div>
        {failed ? <div className="muted-sm pnl-dn">Không đọc được — đang thử lại.</div> : null}
      </div>

      <div className="pk-grid" style={{ marginTop: '1rem' }}>
        {/* Lệnh một người */}
        <div className="card card-pad reveal d2 pk-form">
          <div className="bc-section-head"><span className="t-h">Lệnh một người (ván kế tiếp của người đó)</span></div>
          <select className="input" value={player} onChange={(e) => setPlayer(e.target.value)} aria-label="Người chơi">
            <option value="">— chọn người đang ngồi —</option>
            {people.map((s) => <option key={s.playerId} value={s.playerId}>{s.name} (#{s.playerId})</option>)}
          </select>
          <input className="input" inputMode="numeric" placeholder="hoặc id người chơi (cả bot)" value={player} onChange={(e) => setPlayer(e.target.value.replace(/\D/g, ''))} />
          <div className="sb-chips" role="radiogroup" aria-label="Loại lệnh">
            {[1, 2, 3].map((k) => (
              <button key={k} type="button" role="radio" aria-checked={kind === k} className={`chip${kind === k ? ' active' : ''}`} onClick={() => setKind(k)}>{KINDS[k]}</button>
            ))}
          </div>
          <p className="muted-sm">
            {kind === 1 ? 'Người đó cầm cái, 20 lá đã tròn bài (≥ 6 chắn): bấm Ù là thắng.'
              : kind === 2 ? 'Bài mạnh nhất trong 64 cách chia; vừa chờ ù thì lần bốc kế ra đúng lá cần; ghế khác không ù được bằng nọc.'
                : 'Bài yếu nhất trong 64 cách chia; lá người đó chờ bị đẩy xuống đáy nọc.'}
          </p>
          <input className="input" placeholder="Ghi chú (không bắt buộc)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
          <div className="sb-actions">
            <button type="button" className="btn primary" disabled={busy || player === ''}
              onClick={() => void run(api.setChanOrder(Number(player), kind, note.trim() === '' ? null : note.trim()), 'Đã đặt — áp lúc lật cái ván kế tiếp của người này.')}>
              Đặt
            </button>
          </div>
        </div>

        {/* Cài đặt */}
        <div className="card card-pad reveal d2 pk-form">
          <div className="bc-section-head"><span className="t-h">Bias theo nhãn · bot</span></div>
          {settings ? (
            <>
              <label className="pk-field"><span className="t-label">Bias: phần trăm ván</span>
                <input className="input" type="number" min={0} max={100} value={settings.biasPercent} onChange={(e) => setSettings({ ...settings, biasPercent: Number(e.target.value) })} />
              </label>
              <div className="pk-ranks">
                {([['rankTest', 'TEST'], ['rankBot', 'BOT'], ['rankVip', 'VIP'], ['rankOther', 'Còn lại']] as const).map(([key, name]) => (
                  <label key={key} className="pk-field"><span className="t-label">Hạng {name}</span>
                    <select className="input" value={settings[key]} onChange={(e) => setSettings({ ...settings, [key]: Number(e.target.value) })}>
                      {[0, 1, 2, 3, 4].map((r) => <option key={r} value={r}>{r}</option>)}
                    </select>
                  </label>
                ))}
              </div>
              <p className="muted-sm">Ở số ván này, bài mạnh nhất về hạng cao nhất (chọn trong 64 cách chia). 0 % = tắt.</p>
              <div className="sb-chips" role="radiogroup" aria-label="Bot">
                <span className="t-label">Bot ngồi cùng người</span>
                {[true, false].map((on) => (
                  <button key={String(on)} type="button" role="radio" aria-checked={settings.bots === on} className={`chip${settings.bots === on ? ' active' : ''}`}
                    onClick={() => setSettings({ ...settings, bots: on })}>{on ? 'Bật' : 'Tắt'}</button>
                ))}
              </div>
              <div className="sb-actions">
                <button type="button" className="btn primary" disabled={busy} onClick={() => void run(api.setChanSettings(settings), 'Đã lưu.')}>Lưu</button>
              </div>
            </>
          ) : <span className="muted-sm">—</span>}
        </div>
      </div>

      {/* Các bàn */}
      <div className="xd-tables" style={{ marginTop: '1rem' }}>
        {tables.filter((t) => t.seats.length > 0).map((t) => <TableCard key={t.id} table={t} onPick={(id) => setPlayer(String(id))} />)}
      </div>

      {/* Lệnh */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head"><span className="t-h">Lệnh · {board?.orders.length ?? 0}</span></div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead><tr><th>Lệnh</th><th>Người chơi</th><th>Loại</th><th>Trạng thái</th><th>Ai đặt</th><th>Giờ</th><th /></tr></thead>
            <tbody>
              {(board?.orders ?? []).length === 0 ? <tr><td colSpan={7} className="tbl-empty">Chưa có lệnh nào.</td></tr> : null}
              {(board?.orders ?? []).map((o) => {
                const reached = o.won === null ? null : o.kind === 3 ? !o.won : o.won
                return (
                  <tr key={o.id}>
                    <td>#{o.id}</td>
                    <td>{o.name} <span className="muted-sm">#{o.playerId}</span></td>
                    <td>{KINDS[o.kind]}</td>
                    <td>
                      {o.status === 1 ? <span className="pill wait">Chờ ván kế</span>
                        : o.status === 3 ? <><span className="pill">Huỷ</span> <span className="muted-sm">{o.reason}</span></>
                          : <>
                            <span className="pill">Đã áp · ván #{o.gn ?? o.roundId}</span>{' '}
                            {reached === null ? <span className="pill wait">{o.roundStatus === 3 ? 'Ván huỷ' : 'Đang chơi'}</span>
                              : <span className={`pill ${reached ? 'ok' : 'fail'}`}>{reached ? 'Đạt' : 'Không đạt'}</span>}
                          </>}
                    </td>
                    <td className="muted-sm">{o.createdBy}{o.note ? ` · ${o.note}` : ''}</td>
                    <td className="muted-sm">{VN_TIME.format(new Date(o.appliedAt ?? o.createdAt))}</td>
                    <td>{o.status === 1 ? <button type="button" className="btn" disabled={busy} onClick={() => void run(api.cancelChanOrder(o.id), 'Đã huỷ lệnh.')}>Huỷ</button> : null}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </div>

      {/* Lịch sử */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Lịch sử · {board?.history.length ?? 0} ván gần nhất</span>
          <span className="muted-sm">{(board?.history ?? []).filter((h) => h.lever !== null).length} ván bị chỉnh</span>
        </div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead><tr><th>Ván</th><th>Giờ</th><th>Bàn</th><th>Kết quả</th><th>Ghế</th><th className="num">Phế</th><th>Chỉnh</th><th /></tr></thead>
            <tbody>
              {(board?.history ?? []).length === 0 ? <tr><td colSpan={8} className="tbl-empty">Chưa có ván nào.</td></tr> : null}
              {(board?.history ?? []).map((h) => (
                <tr key={h.id}>
                  <td>#{h.gn}</td>
                  <td className="muted-sm">{VN_TIME.format(new Date(h.endedAt))}</td>
                  <td className="muted-sm">{money(h.stake)} · {RULES[h.rule]}</td>
                  <td>{h.status === 3 ? <span className="pill">Huỷ, hoàn tiền</span> : h.winner === null ? <span className="pill">Hoà</span> : <b>{h.names[h.winner]} ù</b>}</td>
                  <td>
                    <div className="pk-seats">
                      {h.names.map((name, i) => (
                        <div key={i} className="pk-seat-line">
                          <span className="u">{name}</span> <b className={`num ${tone(h.nets?.[i] ?? 0)}`}>{h.nets ? signed(h.nets[i]) : '—'}</b>
                        </div>
                      ))}
                    </div>
                  </td>
                  <td className="num">{h.rakes ? money(h.rakes.reduce((a, b) => a + b, 0)) : '—'}</td>
                  <td>{h.lever ? <span className="pill wait">{LEVERS[h.lever]}</span> : <span className="muted-sm">—</span>}</td>
                  <td><button type="button" className="btn" onClick={() => void open(h.id)}>Xem</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {detail ? <RoundDetail round={detail} onClose={() => setDetail(null)} /> : null}

      <div className="toasts" aria-live="polite">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </>
  )
}

function Policy({ round }: { round: ChanRoundBody }): ReactNode {
  const policy = round.view.policy
  const lever = round.steer ? LEVERS[round.steer.lever] : null
  if (!lever && !policy) return <span className="muted-sm">không chỉnh</span>
  return (
    <span className="pk-levers">
      {lever ? <span className="pill wait">{lever}</span> : null}
      {policy?.fed.length ? <span className="pill ok">nuôi: {policy.fed.map((p) => round.names[p]).join(', ')}</span> : null}
      {policy?.starved.length ? <span className="pill fail">chặn: {policy.starved.map((p) => round.names[p]).join(', ')}</span> : null}
    </span>
  )
}

function TableCard({ table, onPick }: { table: ChanTableRow; onPick: (player: number) => void }): ReactNode {
  const round = table.round
  const view = round?.view
  return (
    <div className={`card card-pad xd-table${round?.steer ? ' pending' : ''}`}>
      <div className="xd-table-head">
        <b>Bàn #{table.id}{table.code ? ` · mã ${table.code}` : ''} · {money(table.stake)} · {RULES[table.rule]}{table.denLang === 1 ? ' · đền làng' : ''} · {table.capacity} ghế</b>
        {round && view ? <span className="pill wait">#{round.gn} · {STAGES[view.stage] ?? view.stage}</span> : <span className="pill">Chưa có ván</span>}
      </div>
      {round && view ? (
        <>
          <div className="xd-dealer">
            <span className="t-label">Nọc {view.stock.length} lá</span>
            <Cards cards={view.stock} next={view.next} />
          </div>
          <div className="xd-dealer"><span className="t-label">Chỉnh</span><Policy round={round} />
            {view.flipped !== null ? <span className="muted-sm">lá lật cái: {cardName(view.flipped)}</span> : null}
            {view.exposure !== null ? <span className="muted-sm">lá đang hỏi: {cardName(view.exposure)}</span> : null}
            {view.offered !== null ? <span className="muted-sm">lá đang nằm: {cardName(view.offered)}</span> : null}
          </div>
          <div className="xd-hands">
            {view.seats.map((s) => (
              <div key={s.place} className="xd-hand-row" style={{ flexWrap: 'wrap' }}>
                <span className="muted-sm">{s.place === view.dealer ? 'Cái' : `G${s.place}`}{view.actor === s.place ? ' · đến lượt' : ''}</span>
                <span className="xd-who"><Who label={round.labels[s.place]} name={round.names[s.place]} /></span>
                <Cards cards={s.hand} />
                {s.laid.length > 0 ? <span className="muted-sm">hạ: {s.laid.map((l) => cardsText(l.cards)).join(' | ')}</span> : null}
                {s.spot.length > 0 ? <span className="muted-sm">cửa trì: {cardsText(s.spot)}</span> : null}
                {s.flagged ? <span className="pill fail">Bị báo</span> : null}
                {s.faults.length > 0 ? <span className="pill fail">lỗi {s.faults.map((f) => String(f).padStart(4, '0')).join(', ')}</span> : null}
              </div>
            ))}
          </div>
        </>
      ) : null}
      <div className="xd-hands">
        {table.seats.map((s) => (
          <div key={s.seatNo} className="xd-hand-row">
            <span className="muted-sm">Ghế {s.seatNo}</span>
            <span className="xd-who"><Who label={s.label} name={s.name} /></span>
            <span className="num">{money(s.wallet)}</span>
            {s.ready ? <span className="pill ok">Sẵn sàng</span> : null}
            <button type="button" className="btn" onClick={() => onPick(s.playerId)}>Lệnh</button>
          </div>
        ))}
      </div>
    </div>
  )
}

function RoundDetail({ round, onClose }: { round: ChanRoundBody; onClose: () => void }): ReactNode {
  const view = round.view
  return (
    <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
      <div className="bc-section-head">
        <span className="t-h">Ván #{round.gn} · bàn #{round.tableId} · {money(round.stake)} · {RULES[round.rule]}</span>
        <button type="button" className="btn" onClick={onClose}>Đóng</button>
      </div>
      <div className="xd-dealer"><span className="t-label">Chỉnh</span><Policy round={round} /></div>
      <div className="bc-section-head"><span className="t-h">Bài chia</span></div>
      <div className="xd-hands">
        {(round.dealt ?? []).map((hand, place) => (
          <div key={place} className="xd-hand-row" style={{ flexWrap: 'wrap' }}>
            <span className="xd-who"><Who label={round.labels[place]} name={round.names[place]} /></span>
            <Cards cards={hand} />
            <b className={`num ${tone(round.nets?.[place] ?? 0)}`}>{round.nets ? signed(round.nets[place]) : '—'}</b>
          </div>
        ))}
      </div>
      <div className="bc-section-head"><span className="t-h">Diễn biến · {round.lines?.length ?? 0} nước</span></div>
      <div className="table-wrap">
        <table className="tbl compact">
          <tbody>
            {(round.lines ?? []).flatMap((line, i) => line.events.map((e, j) => (
              <tr key={`${i}-${j}`}>
                <td className="muted-sm">{j === 0 ? VN_TIME.format(new Date(line.atMs)) : ''}</td>
                <td className="muted-sm">{j === 0 && line.byClock ? 'hết giờ' : ''}</td>
                <td>{said(e, round.names)}</td>
              </tr>
            )))}
          </tbody>
        </table>
      </div>
      <div className="bc-section-head"><span className="t-h">Cuối ván</span></div>
      <div className="xd-dealer"><span className="t-label">Nọc còn</span><Cards cards={view.stock} /></div>
      {view.verdict ? (
        <p className="muted-sm">
          Xướng: {view.verdict.called.map((p) => PATTERNS[p] ?? p).join(', ') || '(không xướng)'} — {view.verdict.outcome === 'Right' ? 'đúng' : 'sai'}, {view.verdict.points} điểm
        </p>
      ) : null}
    </div>
  )
}
