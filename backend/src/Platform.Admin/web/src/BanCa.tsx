import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { BanCaBoard } from './api'

// Bắn Cá (gid 400) on the admin's own surfaces (docs/THIET-KE-BAN-CA.md §11): the rooms' return ("set %") and their jackpots, an order
// that a player pop room 3's or room 4's jackpot at his next pop (the dragon: his balls drop at every hit, the seventh pops; the
// frog: his next hit pops), the open desks and their seats, the people's day by room, the latest pops. The auto-lose dial is the
// shared one (the "Auto thua" page). Every lever acts only while public sign-up is closed; cancelling an order is a brake.
const POLL_MS = 2000
const ROOMS: Record<number, string> = { 1: 'Phòng 1 · Khám phá đại dương', 3: 'Phòng 3 · Kho báu Thần Long', 4: 'Phòng 4 · Thu phục Thiềm Thừ' }
const CAUSES: Record<number, string> = { 1: 'Ngọc rồng thứ 7', 2: 'Thiềm Thừ giai đoạn cuối', 3: 'Chí mạng' }
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' })

function coins(value: number | null | undefined): string {
  return value === null || value === undefined ? '—' : value.toLocaleString('vi-VN')
}

function percent(bp: number): string {
  return `${(bp / 100).toFixed(2)}%`
}

function at(iso: string | null | undefined): string {
  return iso ? VN_TIME.format(new Date(iso)) : '—'
}

export default function BanCa({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<BanCaBoard | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [rtpDraft, setRtpDraft] = useState<Record<number, string>>({})
  const [order, setOrder] = useState<{ room: number; playerId: string; note: string }>({ room: 3, playerId: '', note: '' })
  const [tick, setTick] = useState(0)

  useEffect(() => {
    let alive = true
    api.getBanCaBoard().then((r) => {
      if (!alive) {
        return
      }
      if (r.ok) {
        setBoard(r.value)
        setError('')
      } else if (r.status === 401) {
        onExpired()
      } else {
        setError('Không tải được bảng Bắn Cá.')
      }
    })
    const timer = setTimeout(() => setTick((x) => x + 1), POLL_MS)
    return () => {
      alive = false
      clearTimeout(timer)
    }
  }, [tick, onExpired])

  async function write(run: () => Promise<api.Result<boolean>>, done: string): Promise<void> {
    setBusy(true)
    setNotice('')
    const result = await run()
    setBusy(false)
    if (result.ok) {
      setNotice(done)
      setTick((x) => x + 1)
    } else if (result.status === 401) {
      onExpired()
    } else if (result.error === 'forbidden') {
      setError('Cần quyền Super Admin.')
    } else if (result.error === 'disabled') {
      setError('Cần gạt chỉ chạy khi đăng ký công khai đang đóng (chế độ lab).')
    } else if (result.error === 'csrf') {
      setError('Phiên bảo vệ đã cũ, tải lại trang rồi thử lại.')
    } else if (result.error === 'nothing') {
      setError('Không có gì để làm: phòng đã có lệnh đang chờ, hoặc không còn lệnh để huỷ.')
    } else {
      setError('Không lưu được.')
    }
  }

  function saveRtp(room: number): void {
    const value = Math.round(Number(rtpDraft[room]) * 100)
    if (!Number.isFinite(value) || value < 5000 || value > 10000) {
      setError('RTP phải trong khoảng 50% – 100%.')
      return
    }
    void write(() => api.setBanCaRtp(room, value), `Đã đặt RTP ${ROOMS[room]} = ${percent(value)}.`)
  }

  function orderPop(): void {
    const playerId = Number(order.playerId)
    if (!Number.isInteger(playerId) || playerId <= 0) {
      setError('Chọn người chơi.')
      return
    }
    void write(() => api.orderBanCaPop(order.room, playerId, order.note.trim() || null), 'Đã đặt lệnh nổ hũ.')
  }

  const seated = board?.desks.flatMap((desk) => desk.seats.filter((seat) => !seat.bot).map((seat) => ({ ...seat, room: desk.room }))) ?? []

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Bắn Cá</h1>
          <p className="page-sub reveal d1">
            RTP từng phòng (áp cho phát trúng kế tiếp, mọi host đọc lại sau ≤ 10 s) · lệnh nổ hũ phòng 3/4 cho một người · lịch sử
            hũ ảo (chỉ hiện trong popup “Lịch sử hũ”, ~1–2 lần/ngày mỗi hũ, không tiền) · bàn đang chạy · tiền người thật hôm nay.
            Auto thua: trang “Auto thua” (game 400). Cần gạt chỉ chạy khi đăng ký đóng
            {board ? (board.leversOn ? ' — đang BẬT.' : ' — đang TẮT (đăng ký đang mở).') : '.'}
          </p>
        </div>
      </div>

      {error ? <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div> : null}
      {notice ? <div className="card card-pad reveal" style={{ marginBottom: '1rem' }} role="status">{notice}</div> : null}

      <div className="table-wrap reveal d2" style={{ marginBottom: '1rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Phòng</th>
              <th>Mức đạn</th>
              <th>Hũ (mầm)</th>
              <th>RTP</th>
              <th>Lịch sử hũ ảo</th>
              <th style={{ textAlign: 'right' }}>Đổi RTP</th>
            </tr>
          </thead>
          <tbody>
            {board?.rooms.map((room) => (
              <tr key={room.room}>
                <td>{ROOMS[room.room] ?? `Phòng ${room.room}`}</td>
                <td className="muted-sm">{room.bets.map(coins).join(' · ')}</td>
                <td>{room.jackpot === null ? '—' : `${coins(room.jackpot)} (${coins(room.seed)})`}</td>
                <td><span className="pill ok">{percent(room.rtpBp)}</span></td>
                <td>
                  {(() => {
                    const shown = board?.virtual?.find((v) => v.room === room.room)
                    if (!shown) {
                      return <span className="muted-sm">—</span>
                    }
                    return (
                      <span className="row-confirm">
                        <span className={`pill ${shown.enabled ? 'ok' : 'fail'}`}>{shown.enabled ? 'Bật' : 'Tắt'}</span>
                        <button
                          type="button"
                          className="btn sm"
                          disabled={busy}
                          title={`Đổi lúc ${at(shown.changedAt)} · ${shown.changedBy}`}
                          onClick={() => void write(() => api.setBanCaVirtual(room.room, !shown.enabled), shown.enabled ? 'Đã tắt lịch sử hũ ảo.' : 'Đã bật lịch sử hũ ảo.')}
                        >
                          {shown.enabled ? 'Tắt' : 'Bật'}
                        </button>
                      </span>
                    )
                  })()}
                </td>
                <td style={{ textAlign: 'right' }}>
                  <span className="row-confirm">
                    <input
                      className="input"
                      style={{ maxWidth: '6rem' }}
                      type="number"
                      min={50}
                      max={100}
                      step={0.01}
                      value={rtpDraft[room.room] ?? ''}
                      disabled={busy}
                      onChange={(e) => setRtpDraft((d) => ({ ...d, [room.room]: e.target.value }))}
                    />
                    <span className="muted-sm">%</span>
                    <button type="button" className="btn sm primary" disabled={busy} onClick={() => saveRtp(room.room)}>Lưu</button>
                  </span>
                </td>
              </tr>
            )) ?? <tr><td colSpan={6} className="tbl-empty">Đang tải…</td></tr>}
          </tbody>
        </table>
      </div>

      <div className="card card-pad reveal d2" style={{ marginBottom: '1rem' }}>
        <div className="row-confirm" style={{ flexWrap: 'wrap', gap: '0.5rem' }}>
          <strong>Lệnh nổ hũ</strong>
          <select className="input" value={order.room} disabled={busy} onChange={(e) => setOrder((o) => ({ ...o, room: Number(e.target.value) }))}>
            <option value={3}>{ROOMS[3]}</option>
            <option value={4}>{ROOMS[4]}</option>
          </select>
          <select className="input" value={order.playerId} disabled={busy} onChange={(e) => setOrder((o) => ({ ...o, playerId: e.target.value }))}>
            <option value="">— người đang ngồi —</option>
            {seated.filter((seat) => seat.room === order.room).map((seat) => (
              <option key={seat.sessionId} value={seat.playerId}>{seat.player} (#{seat.playerId})</option>
            ))}
          </select>
          <input className="input" placeholder="hoặc mã người chơi" style={{ maxWidth: '9rem' }} value={order.playerId} disabled={busy}
            onChange={(e) => setOrder((o) => ({ ...o, playerId: e.target.value.replace(/[^0-9]/g, '') }))} />
          <input className="input" placeholder="ghi chú" style={{ maxWidth: '14rem' }} value={order.note} disabled={busy}
            onChange={(e) => setOrder((o) => ({ ...o, note: e.target.value.slice(0, 200) }))} />
          <button type="button" className="btn sm primary" disabled={busy} onClick={orderPop}>Đặt lệnh</button>
        </div>
        <table className="tbl" style={{ marginTop: '0.75rem' }}>
          <thead>
            <tr><th>#</th><th>Phòng</th><th>Người chơi</th><th>Trạng thái</th><th>Người đặt</th><th>Lúc đặt</th><th>Xong</th><th /></tr>
          </thead>
          <tbody>
            {board?.orders.map((o) => (
              <tr key={o.id}>
                <td>{o.id}</td>
                <td>{o.room}</td>
                <td>{o.player} (#{o.playerId})</td>
                <td><span className={`pill ${o.status === 1 ? 'fail' : 'ok'}`}>{o.status === 1 ? 'Đang chờ' : o.status === 2 ? 'Đã nổ' : 'Đã huỷ'}</span></td>
                <td className="muted-sm">{o.createdBy}{o.note ? ` · ${o.note}` : ''}</td>
                <td>{at(o.createdAt)}</td>
                <td>{at(o.doneAt)}</td>
                <td style={{ textAlign: 'right' }}>
                  {o.status === 1 ? (
                    <button type="button" className="btn sm" disabled={busy} onClick={() => void write(() => api.cancelBanCaPop(o.room), 'Đã huỷ lệnh.')}>Huỷ</button>
                  ) : null}
                </td>
              </tr>
            ))}
            {board && board.orders.length === 0 ? <tr><td colSpan={8} className="tbl-empty">Chưa có lệnh.</td></tr> : null}
          </tbody>
        </table>
      </div>

      <div className="table-wrap reveal d2" style={{ marginBottom: '1rem' }}>
        <table className="tbl">
          <thead>
            <tr><th>Bàn</th><th>Ghế</th><th>Người chơi</th><th>Ký quỹ đang giữ</th><th>Mua vào</th><th>Đã bắn</th><th>Đã trúng</th><th>Đạn đang bay</th><th>Vào lúc</th></tr>
          </thead>
          <tbody>
            {board?.desks.flatMap((desk) => desk.seats.map((seat) => (
              <tr key={seat.sessionId}>
                <td>#{desk.id} · P{desk.room}</td>
                <td>{seat.seat}</td>
                <td>{seat.player}{seat.bot ? ' · BOT' : ''} (#{seat.playerId})</td>
                <td>{coins(seat.holds)}</td>
                <td>{coins(seat.buyIn)}</td>
                <td>{coins(seat.staked)}</td>
                <td>{coins(seat.won)}</td>
                <td>{seat.flying}</td>
                <td>{at(seat.openedAt)}</td>
              </tr>
            )))}
            {board && board.desks.length === 0 ? <tr><td colSpan={9} className="tbl-empty">Không có bàn nào đang chơi.</td></tr> : null}
          </tbody>
        </table>
      </div>

      <div className="table-wrap reveal d2" style={{ marginBottom: '1rem' }}>
        <table className="tbl">
          <thead>
            <tr><th>Hôm nay ({board?.day ?? '…'})</th><th>Phiên</th><th>Người</th><th>Tiền bắn</th><th>Tiền trả</th><th>Nhà cái giữ</th></tr>
          </thead>
          <tbody>
            {board?.today.map((t) => (
              <tr key={t.room}>
                <td>{ROOMS[t.room] ?? `Phòng ${t.room}`}</td>
                <td>{t.sessions}</td>
                <td>{t.players}</td>
                <td>{coins(t.staked)}</td>
                <td>{coins(t.won)}</td>
                <td><span className={`pill ${t.houseNet >= 0 ? 'ok' : 'fail'}`}>{coins(t.houseNet)}</span></td>
              </tr>
            ))}
            {board && board.today.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có phiên nào hôm nay.</td></tr> : null}
          </tbody>
        </table>
      </div>

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr><th>Lần nổ</th><th>Phòng</th><th>Cách</th><th>Người trúng</th><th>Mức đạn</th><th>Tiền hũ</th><th>Lúc</th></tr>
          </thead>
          <tbody>
            {board?.pops.map((p) => (
              <tr key={p.id}>
                <td>#{p.id}{p.ordered ? ' · theo lệnh' : ''}</td>
                <td>{p.room}</td>
                <td>{CAUSES[p.cause] ?? p.cause}</td>
                <td>{p.player}</td>
                <td>{coins(p.bet)}</td>
                <td>{coins(p.amount)}</td>
                <td>{at(p.at)}</td>
              </tr>
            ))}
            {board && board.pops.length === 0 ? <tr><td colSpan={7} className="tbl-empty">Chưa có lần nổ nào.</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}
