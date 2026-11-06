import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { XiDachRound, XiDachTable } from './api'
import './baucua.css'
import './sicbo.css'
import './xidach.css'

// Xì Hoàng Gia (gid 422; docs/THIET-KE-XI-HOANG-GIA.md §18): the admin's own cards, tables and labels, light or dark with the system. A set
// result is one table's — the dealer's hand at the end of its turn and its pair (the owner's Q22) — for the table's next deal with a main
// stake: the machine chooses the dealer's two first cards at the deal and the cards it draws at its plan; the players' cards are never
// touched. Auto-lose (the "Auto thua" page) chooses the dealer's draws that leave the house the most. The money shown is the people's.
const POLL_MS = 2000
const TICK_MS = 250
const SUITS = ['♥', '♦', '♣', '♠']
const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
// What a set result may name (Games.XiDach.DealerTarget): kind is Games.XiDach.HandKind. A Xì Bàng is always a pair, a Xì Dách never one.
const TARGETS: ReadonlyArray<{ kind: number; points: number | null; name: string; pair?: boolean }> = [
  { kind: 5, points: null, name: 'Xì Bàng', pair: true },
  { kind: 4, points: null, name: 'Xì Dách', pair: false },
  { kind: 3, points: null, name: 'Ngũ Linh' },
  { kind: 1, points: null, name: 'Quắc' },
  ...[15, 16, 17, 18, 19, 20, 21].map((points) => ({ kind: 0, points, name: `${points} điểm` })),
]
// Identity label → the badge (the player directory's names, as the other boards).
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
const GATES: Record<number, string> = { 1: 'Tụ chính', 2: 'Cái Đôi', 3: 'Con Đôi', 4: 'Đánh biên' }
const HANDS = ['Giữa', 'Trái', 'Phải']
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = XiDachTable['tables'][number]

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}
function signed(n: number): string {
  return n > 0 ? `+${money(n)}` : n < 0 ? `−${money(-n)}` : '0'
}
function tone(n: number): string {
  return n > 0 ? 'pnl-up' : n < 0 ? 'pnl-dn' : ''
}
function short(n: number): string {
  return n >= 1_000_000 ? `${n / 1_000_000}M` : n >= 1_000 ? `${n / 1_000}K` : `${n}`
}
function targetName(kind: number, points: number | null, pair: boolean): string {
  const name = TARGETS.find((t) => t.kind === kind && t.points === points)?.name ?? `kết cục ${kind}`
  return kind === 5 || kind === 4 ? name : `${name} · ${pair ? 'Cái Đôi' : 'không đôi'}`
}
function tableName(table: Table | undefined, id: number): string {
  if (!table) return `Bàn #${id}`
  return table.kind === 2 ? `Bàn riêng · ${table.owner?.username ?? '—'}` : `Bàn ${short(table.stake)} · #${table.id}`
}

function Cards({ cards }: { cards: readonly number[] | null | undefined }): ReactNode {
  if (!cards || cards.length === 0) return <span className="muted-sm">—</span>
  return (
    <span className="xd-cards">
      {cards.map((index) => (
        <span key={index} className={`xd-card${Math.floor(index / 13) < 2 ? ' red' : ''}`}>{RANKS[index % 13]}{SUITS[Math.floor(index / 13)]}</span>
      ))}
    </span>
  )
}

// Where a round stands, from its status and the database's clock: the phase, and when it ends.
function phaseOf(round: XiDachRound | null, nowMs: number): { cls: string; text: string; until: number | null } {
  if (!round) return { cls: 'fail', text: 'Chưa có ván', until: null }
  const at = (iso: string | null): number | null => (iso ? Date.parse(iso) : null)
  switch (round.status) {
    case 1:
      return nowMs < Date.parse(round.bettingAt)
        ? { cls: 'wait', text: 'Chuẩn bị', until: Date.parse(round.bettingAt) }
        : { cls: 'ok', text: 'Đang nhận cược', until: Date.parse(round.closesAt) }
    case 2:
      return { cls: 'wait', text: round.drawAt && nowMs < Date.parse(round.drawAt) ? 'Đang chia' : 'Đang rút', until: at(round.hostAt) }
    case 3:
      return { cls: 'wait', text: round.resultAt && nowMs < Date.parse(round.resultAt) ? 'Nhà cái rút · xét' : 'Kết quả', until: at(round.endsAt) }
    case 4:
      return { cls: '', text: 'Đã trả thưởng', until: null }
    case 5:
      return { cls: '', text: 'Không ai cược', until: null }
    default:
      return { cls: 'fail', text: 'Huỷ – hoàn', until: null }
  }
}

export default function XiDach({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<XiDachTable | null>(null)
  const [failed, setFailed] = useState(false)
  const [reload, setReload] = useState(0)
  const [nowMs, setNowMs] = useState(() => Date.now())
  const [tableId, setTableId] = useState<number | null>(null)
  const [target, setTarget] = useState(0)
  const [pair, setPair] = useState(false)
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const skew = useRef(0)
  const toastId = useRef(0)

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const sent = Date.now()
      const result = await api.getXiDachTable()
      if (!live) return
      if (result.ok) {
        skew.current = Date.parse(result.value.now) - (sent + Date.now()) / 2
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

  useEffect(() => {
    const timer = window.setInterval(() => setNowMs(Date.now() + skew.current), TICK_MS)
    return () => window.clearInterval(timer)
  }, [])

  const tables = board?.tables ?? []
  const chosen = tables.find((t) => t.id === tableId) ?? tables[0]
  const picked = TARGETS[target]
  const pairShown = picked.pair ?? pair

  function toast(kind: Toast['kind'], text: string): void {
    const id = ++toastId.current
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4700)
  }

  async function setResult(): Promise<void> {
    if (!chosen) return
    setBusy(true)
    const result = await api.setXiDachResult(chosen.id, picked.kind, picked.points, pairShown, note.trim() === '' ? null : note.trim())
    setBusy(false)
    if (result.ok) {
      toast('ok', `Đã đặt cho ${tableName(chosen, chosen.id)}: nhà cái ${targetName(picked.kind, picked.points, pairShown)} — áp ở lần chia kế tiếp.`)
      setNote('')
      setReload((x) => x + 1)
    } else if (result.status === 401) onExpired()
    else if (result.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (result.error === 'table') toast('err', 'Bàn không còn — tải lại trang.')
    else if (result.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else if (result.error === 'bad_request') toast('err', 'Kết cục không hợp luật.')
    else toast('err', 'Không đặt được.')
  }

  async function clearResult(id: number): Promise<void> {
    setBusy(true)
    const result = await api.clearXiDachResult(id)
    setBusy(false)
    if (result.ok) {
      toast('info', result.value ? 'Đã huỷ lệnh chờ.' : 'Không còn lệnh nào chờ.')
      setReload((x) => x + 1)
    } else if (result.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  const live = tables.filter((t) => t.round && t.round.status <= 3).length
  const bettors = board?.bettors ?? []
  const orders = board?.orders ?? []
  const history = board?.history ?? []
  const byId = (id: number): Table | undefined => tables.find((t) => t.id === id)

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Xì Hoàng Gia — chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Lệnh đặt cho một bàn, áp ở lần chia kế tiếp có tụ chính: máy chọn 2 lá đầu nhà cái lúc chia và các lá nhà cái rút. Lá người chơi
            không đổi. 15–16 điểm chỉ đạt khi mọi tụ còn mở có từ 3 lá (còn tụ 2 lá thì nhà cái ≤ 16 phải rút tiếp).
          </p>
        </div>
      </div>

      <div className="card card-pad reveal d2 xd-top">
        <div><span className="t-label">Công tắc</span><span className={`pill ${board?.open ? 'ok' : 'fail'}`}>{board?.open ? 'Mở' : 'Đóng'}</span></div>
        <div><span className="t-label">Auto thua</span><b className="num">{board ? `${board.autoLosePercent}%` : '—'}</b><span className="muted-sm">chỉnh ở mục Auto thua</span></div>
        <div><span className="t-label">Bàn đang có ván</span><b className="num">{live}</b></div>
        <div><span className="t-label">Người thật đang cược</span><b className="num">{bettors.length}</b></div>
        {failed ? <div className="muted-sm pnl-dn">Không đọc được — đang thử lại.</div> : null}
      </div>

      {/* Đặt kết quả */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Đặt kết quả nhà cái</span>
          <select className="input xd-select" value={chosen?.id ?? ''} onChange={(e) => setTableId(Number(e.target.value))} aria-label="Bàn">
            {tables.map((t) => <option key={t.id} value={t.id}>{tableName(t, t.id)}{t.pending ? ' · có lệnh chờ' : ''}</option>)}
          </select>
        </div>
        <div className="sb-chips" role="radiogroup" aria-label="Kết cục">
          {TARGETS.map((t, i) => (
            <button key={t.name} type="button" role="radio" aria-checked={target === i} className={`chip${target === i ? ' active' : ''}`} onClick={() => setTarget(i)}>{t.name}</button>
          ))}
        </div>
        <div className="sb-chips" role="radiogroup" aria-label="Cái Đôi">
          <span className="t-label">Cái Đôi (2 lá đầu cùng hạng)</span>
          {[false, true].map((value) => (
            <button
              key={String(value)}
              type="button"
              role="radio"
              aria-checked={pairShown === value}
              disabled={picked.pair !== undefined}
              className={`chip${pairShown === value ? ' active' : ''}`}
              onClick={() => setPair(value)}
            >
              {value ? 'Có' : 'Không'}
            </button>
          ))}
        </div>
        <input className="input" placeholder="Ghi chú (không bắt buộc)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
        <div className="sb-actions">
          <button type="button" className="btn primary" disabled={busy || !chosen} onClick={() => void setResult()}>
            Đặt cho {chosen ? tableName(chosen, chosen.id) : '—'}
          </button>
          {chosen?.pending ? <button type="button" className="btn" disabled={busy} onClick={() => void clearResult(chosen.id)}>Huỷ lệnh chờ</button> : null}
        </div>
        <div className={`sb-lever${chosen?.pending ? ' wait' : ''}`}>
          {chosen?.pending
            ? <>Đang chờ ở {tableName(chosen, chosen.id)}: nhà cái <b>{targetName(chosen.pending.kind, chosen.pending.points, chosen.pending.pair)}</b> ({chosen.pending.createdBy}) — áp ở lần chia kế tiếp.</>
            : <>Bàn này chưa có lệnh — lá nhà cái theo RNG{board && board.autoLosePercent > 0 ? ` (auto thua ${board.autoLosePercent}%)` : ''}.</>}
        </div>
      </div>

      {/* Các bàn */}
      <div className="xd-tables" style={{ marginTop: '1rem' }}>
        {tables.map((t) => <TableCard key={t.id} table={t} nowMs={nowMs} busy={busy} onPick={() => setTableId(t.id)} onClear={() => void clearResult(t.id)} />)}
      </div>

      {/* Người chơi thật */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Người chơi thật · ván đang hiện ở các bàn</span>
          <span className="muted-sm">{bettors.length} người · cược {money(bettors.reduce((s, b) => s + b.stake, 0))}</span>
        </div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead>
              <tr><th>Người chơi</th><th>IP</th><th>Bàn</th><th className="num">Số dư</th><th className="num">Cược</th><th className="num">Kết quả ván</th><th className="num">Lãi/lỗ trọn đời</th></tr>
            </thead>
            <tbody>
              {bettors.length === 0 ? <tr><td colSpan={7} className="tbl-empty">Chưa có người thật cược</td></tr> : null}
              {bettors.map((b) => {
                const label = LABELS[b.effLabel] ?? LABELS[1]
                const net = b.returned === null ? null : b.returned - (b.extraPaid ?? 0) - b.stake
                return (
                  <tr key={`${b.tableId}-${b.id}`}>
                    <td>
                      <div className="nmcell"><span className={`tag ${label.cls}`}>{label.name}</span><span className="u">{b.username}</span></div>
                      {b.name && b.name !== b.username ? <div className="muted-sm">{b.name}</div> : null}
                    </td>
                    <td><span className="ipcell">{b.ip ?? '—'}</span></td>
                    <td>{tableName(byId(b.tableId), b.tableId)} · #{b.gn}</td>
                    <td className="num">{money(b.balance)}</td>
                    <td className="num">{money(b.stake)}</td>
                    <td className={`num ${net === null ? '' : tone(net)}`}>{net === null ? <span className="muted-sm">chờ</span> : signed(net)}</td>
                    <td className={`num ${tone(b.pnl)}`}>{signed(b.pnl)}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
        <p className="muted-sm" style={{ margin: '.5rem 0 0' }}>Số dư = ví + két. Kết quả ván = trả về − tiền thua x2 thu thêm − tiền cược (có sau khi trả thưởng).</p>
      </div>

      {/* Lệnh gần nhất */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head"><span className="t-h">Lệnh gần nhất · {orders.length}</span></div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead><tr><th>Lệnh</th><th>Bàn</th><th>Kết cục</th><th>Trạng thái</th><th>Ai đặt</th><th>Giờ</th></tr></thead>
            <tbody>
              {orders.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có lệnh nào.</td></tr> : null}
              {orders.map((o) => (
                <tr key={o.id}>
                  <td className="num" style={{ textAlign: 'left' }}>#{o.id}</td>
                  <td>{tableName(byId(o.tableId), o.tableId)}</td>
                  <td>{targetName(o.kind, o.points, o.pair)}</td>
                  <td>
                    {o.status === 1 ? <span className="pill wait">Chờ lần chia</span>
                      : o.status === 3 ? <><span className="pill">Huỷ</span> <span className="muted-sm">{o.reason}</span></>
                        : o.reached === null ? <span className="pill wait">Đã áp ván #{o.gn ?? '—'} · chờ nhà cái</span>
                          : o.reached ? <span className="pill ok">Đạt · ván #{o.gn ?? '—'}</span>
                            : <><span className="pill fail">Không đạt · ván #{o.gn ?? '—'}</span> <span className="muted-sm">{o.reason}</span></>}
                  </td>
                  <td className="muted-sm">{o.createdBy}{o.note ? ` · ${o.note}` : ''}</td>
                  <td className="muted-sm">{VN_TIME.format(new Date(o.appliedAt ?? o.createdAt))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {/* Lịch sử */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Lịch sử · {history.length} ván gần nhất</span>
          <span className="muted-sm">{history.filter((h) => h.steered).length} ván bị chỉnh</span>
        </div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead>
              <tr><th>Ván</th><th>Giờ</th><th>Bàn</th><th>Nhà cái</th><th className="num">Người</th><th className="num">Thu</th><th className="num">Trả</th><th className="num">Nhà cái ±</th><th>Chỉnh</th></tr>
            </thead>
            <tbody>
              {history.length === 0 ? <tr><td colSpan={9} className="tbl-empty">Chưa có ván nào trả thưởng.</td></tr> : null}
              {history.map((h) => (
                <tr key={h.gn}>
                  <td className="num" style={{ textAlign: 'left' }}>#{h.gn}</td>
                  <td className="muted-sm">{VN_TIME.format(new Date(h.settledAt))}</td>
                  <td>{tableName(byId(h.tableId), h.tableId)}</td>
                  <td><span className="xd-hand"><Cards cards={h.dealer} /> <b>{h.dealerLabel}</b></span></td>
                  <td className="num">{h.players}</td>
                  <td className="num">{money(h.staked + h.extraPaid)}</td>
                  <td className="num">{money(h.returned)}</td>
                  <td className={`num ${tone(h.houseNet)}`}>{signed(h.houseNet)}</td>
                  <td>
                    {h.lever === 'set' && h.order
                      ? <><span className="tag test">SET</span> <span className="muted-sm">{targetName(h.order.kind, h.order.points, h.order.pair)} · {h.order.reached ? 'đạt' : 'không đạt'}</span></>
                      : h.lever === 'auto' ? <span className="tag test">AUTO</span> : <span className="muted-sm">—</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </>
  )
}

// One table: its phase and clock, the dealer's cards and every hand of its newest round, its pending set result.
function TableCard({ table, nowMs, busy, onPick, onClear }: { table: Table; nowMs: number; busy: boolean; onPick: () => void; onClear: () => void }): ReactNode {
  const round = table.round
  const phase = phaseOf(round, nowMs)
  const left = phase.until === null ? null : Math.max(0, Math.ceil((phase.until - nowMs) / 1000))
  const mainOf = (playerId: number, handNo: number): number =>
    round?.bets.find((b) => b.playerId === playerId && b.handNo === handNo && b.gate === 1)?.total ?? 0
  const sideOf = (playerId: number): string[] =>
    (round?.bets ?? []).filter((b) => b.playerId === playerId && b.gate !== 1).map((b) => `${GATES[b.gate] ?? b.gate} ${money(b.total)}`)
  return (
    <div className={`card card-pad xd-table${table.pending ? ' pending' : ''}`}>
      <div className="xd-table-head">
        <b>{tableName(table, table.id)}</b>
        <span className={`pill ${phase.cls}`}>{phase.text}{left !== null ? ` · ${left}s` : ''}</span>
      </div>
      <div className="muted-sm">
        {round ? <>Ván #{round.gn}</> : 'Chưa có ván'} · {table.seated} người ngồi{table.guests ? <> · {table.guests} khách ảo</> : null}
        {round?.steered ? <> · <span className="tag test">{round.lever === 'set' ? 'SET' : 'AUTO'}</span></> : round?.lever === 'set' ? <> · <span className="tag user">SET</span></> : null}
      </div>
      {round && round.status >= 2 && round.status <= 4 ? (
        <>
          <div className="xd-dealer"><span className="t-label">Nhà cái</span><Cards cards={round.dealer} /> <b>{round.dealerLabel ?? ''}</b></div>
          <div className="xd-hands">
            {round.hands.map((h) => (
              <div key={`${h.playerId}-${h.handNo}`} className="xd-hand-row">
                <span className="xd-who">{h.name}{round.solo ? ` · ${HANDS[h.handNo]}` : ''}{h.guestBet != null ? <> <span className="tag bot">khách ảo</span></> : null}</span>
                <Cards cards={h.cards} />
                <b>{h.label ?? ''}</b>
                {h.stood ? <span className="muted-sm">dằn</span> : null}
                <span className="num muted-sm">{h.guestBet != null ? <>{money(h.guestBet)} (hiển thị)</> : money(mainOf(h.playerId, h.handNo))}</span>
              </div>
            ))}
          </div>
        </>
      ) : round && round.status === 1 ? (
        <div className="xd-hands">
          {[...new Set(round.bets.map((b) => b.playerId))].map((playerId) => (
            <div key={playerId} className="xd-hand-row">
              <span className="xd-who">{round.positions.find((p) => p.playerId === playerId)?.name ?? playerId}</span>
              <span className="num">{money(round.bets.filter((b) => b.playerId === playerId && b.gate === 1).reduce((s, b) => s + b.total, 0))}</span>
              {sideOf(playerId).length > 0 ? <span className="muted-sm">{sideOf(playerId).join(' · ')}</span> : null}
            </div>
          ))}
          {round.bets.length === 0 ? <span className="muted-sm">Chưa ai cược</span> : null}
        </div>
      ) : null}
      <div className="xd-table-foot">
        {table.pending
          ? <span className="sb-lever wait">Chờ: <b>{targetName(table.pending.kind, table.pending.points, table.pending.pair)}</b></span>
          : <span className="muted-sm">Không có lệnh</span>}
        <span className="xd-table-actions">
          <button type="button" className="btn sm" onClick={onPick}>Chọn bàn</button>
          {table.pending ? <button type="button" className="btn sm" disabled={busy} onClick={onClear}>Huỷ lệnh</button> : null}
        </span>
      </div>
    </div>
  )
}
