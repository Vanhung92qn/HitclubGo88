import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { CAUSES, Hero, Live, Money, POT_NAMES, ROOMS, RoomTag, Title, bp, compact, fmt, timeText, usePolled, whenText } from './BanCaParts'

// Bắn Cá (gid 400), its jackpots and levers (docs/THIET-KE-BAN-CA.md §11, §12.2, §12.3): the two jackpots, each room's return ("set %"),
// the virtual pops of the jackpot history, the guests and how many a desk, an order that a player pop room 3's or room 4's jackpot at
// his next pop (the dragon: his balls drop at every hit, the seventh pops; the frog: his next hit pops), the latest pops. The auto-lose
// dial is the shared one (the "Auto thua" page). Every lever acts only while public sign-up is closed; cancelling an order, turning
// the virtual pops or the guests off, are brakes.
const POLL_MS = 2000

export default function BanCa({ onExpired }: { onExpired: () => void }): ReactNode {
  const load = useCallback(() => api.getBanCaBoard(), [])
  const { data: board, error: readError, at, reload } = usePolled(load, POLL_MS, 'board', onExpired)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [rtpDraft, setRtpDraft] = useState<Record<number, string>>({})
  const [order, setOrder] = useState<{ room: number; playerId: string; note: string }>({ room: 3, playerId: '', note: '' })

  async function write(run: () => Promise<api.Result<boolean>>, done: string): Promise<void> {
    setBusy(true)
    setNotice('')
    setError('')
    const result = await run()
    setBusy(false)
    if (result.ok) {
      setNotice(done)
      reload()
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
    void write(() => api.setBanCaRtp(room, value), `Đã đặt RTP ${ROOMS[room]?.short ?? room} = ${bp(value)}.`)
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
  const bots = board?.bots ?? null

  return (
    <div className="bca">
      <Hero kicker="Bắn Cá · gid 400 · cần gạt" title="Hũ & cài đặt">
        <Live at={at} />
        <span className={`bca-chip ${board?.leversOn ? 'on' : 'off'}`}>Cần gạt {board ? (board.leversOn ? 'BẬT' : 'TẮT (đăng ký đang mở)') : '…'}</span>
      </Hero>
      {readError ? <p className="bca-error">{readError}</p> : null}
      {error ? <div className="bca-card bca-error" role="alert">{error}</div> : null}
      {notice ? <div className="bca-card" role="status">{notice}</div> : null}

      <div className="bca-grid2">
        {(board?.rooms ?? []).filter((r) => r.seed !== null).map((r) => (
          <div key={r.room} className="bca-pot">
            <span className="bca-kicker">{POT_NAMES[r.room] ?? `Hũ phòng ${r.room}`} · {ROOMS[r.room]?.name}</span>
            <b><Money value={r.jackpot ?? r.seed ?? 0} ms={1200} /></b>
            <div className="bca-sub">mầm {fmt(r.seed)} · nổ thì trả cả hũ rồi nạp lại mầm</div>
          </div>
        ))}
      </div>

      <div className="bca-card">
        <Title kicker="Từng phòng" aside={<span className="bca-dim">Auto thua: trang “Auto thua” (đang {board?.autoLosePercent ?? 0}%)</span>}>RTP và lịch sử hũ ảo</Title>
        <div className="bca-scroll wide">
          <table className="tbl">
            <thead>
              <tr><th>Phòng</th><th>Mức đạn</th><th>RTP</th><th>Đổi RTP</th><th>Lịch sử hũ ảo</th></tr>
            </thead>
            <tbody>
              {board?.rooms.map((room) => {
                const shown = board.virtual?.find((v) => v.room === room.room)
                return (
                  <tr key={room.room}>
                    <td><RoomTag room={room.room} /><div className="bca-sub">{ROOMS[room.room]?.name}</div></td>
                    <td className="bca-dim" title={room.bets.map(fmt).join(' · ')}>{room.bets.map(compact).join(' · ')}</td>
                    <td><b>{bp(room.rtpBp)}</b></td>
                    <td>
                      <span className="row-confirm">
                        <input
                          className="input"
                          style={{ maxWidth: '6rem' }}
                          type="number"
                          min={50}
                          max={100}
                          step={0.01}
                          value={rtpDraft[room.room] ?? ''}
                          placeholder={String(room.rtpBp / 100)}
                          disabled={busy}
                          onChange={(e) => setRtpDraft((d) => ({ ...d, [room.room]: e.target.value }))}
                        />
                        <span className="bca-dim">%</span>
                        <button type="button" className="btn sm primary" disabled={busy} onClick={() => saveRtp(room.room)}>Lưu</button>
                      </span>
                    </td>
                    <td>
                      {shown ? (
                        <span className="bca-fishrow">
                          <button
                            type="button"
                            className={`bca-switch${shown.enabled ? ' on' : ''}`}
                            role="switch"
                            aria-checked={shown.enabled}
                            aria-label={`Lịch sử hũ ảo ${ROOMS[room.room]?.short}`}
                            disabled={busy}
                            onClick={() => void write(() => api.setBanCaVirtual(room.room, !shown.enabled), shown.enabled ? 'Đã tắt lịch sử hũ ảo.' : 'Đã bật lịch sử hũ ảo.')}
                          />
                          <span className="bca-sub">{shown.enabled ? 'Bật' : 'Tắt'} · {whenText(shown.changedAt)} · {shown.changedBy}</span>
                        </span>
                      ) : <span className="bca-dim">— (phòng không có hũ)</span>}
                    </td>
                  </tr>
                )
              }) ?? <tr><td colSpan={5} className="tbl-empty">Đang tải…</td></tr>}
            </tbody>
          </table>
        </div>
        <p className="bca-hint">
          RTP áp cho phát trúng kế tiếp (mọi host đọc lại sau ≤ 10 s). Lịch sử hũ ảo: ~1–2 lần nổ ảo mỗi ngày mỗi hũ, chỉ hiện trong popup
          “Lịch sử hũ” của game, tên là khách của phòng — không tiền, không thông báo, số hũ thật không đổi. Tắt thì hết hiện trong ≤ 30 s.
        </p>
      </div>

      <div className="bca-card">
        <Title kicker="Khách ảo ngồi ghế">Khách ảo</Title>
        <div className="bca-setting">
          <div>
            <b>Cho khách ảo ngồi bàn</b>
            <div className="bca-sub">
              Khách là tên đám đông, tiền ảo trong bộ nhớ host, không dòng DB. Chỉ ngồi khi có người thật ở bàn; số khách theo giờ trong ngày,
              tối đa như dưới đây. Host đọc lại sau ≤ 30 s{bots ? ` · đổi lúc ${whenText(bots.changedAt)} · ${bots.changedBy}` : ''}.
            </div>
          </div>
          <button
            type="button"
            className={`bca-switch${bots?.enabled ? ' on' : ''}`}
            role="switch"
            aria-checked={bots?.enabled ?? false}
            aria-label="Khách ảo"
            disabled={busy || !bots}
            onClick={() => bots && void write(() => api.setBanCaBots(!bots.enabled, bots.mostPerDesk), bots.enabled ? 'Đã tắt khách ảo.' : 'Đã bật khách ảo.')}
          />
        </div>
        <div className="bca-setting">
          <div>
            <b>Tối đa mỗi bàn</b>
            <div className="bca-sub">Bàn 4 ghế: 3 là đầy bàn khi có một người thật. Giảm thì khách dư rời dần từng người.</div>
          </div>
          <span className="bca-seg" role="group" aria-label="Tối đa mỗi bàn">
            {[1, 2, 3].map((n) => (
              <button
                key={n}
                type="button"
                className={bots?.mostPerDesk === n ? 'on' : ''}
                disabled={busy || !bots}
                onClick={() => bots && bots.mostPerDesk !== n && void write(() => api.setBanCaBots(bots.enabled, n), `Khách ảo tối đa ${n} mỗi bàn.`)}
              >
                {n}
              </button>
            ))}
          </span>
        </div>
      </div>

      <div className="bca-card">
        <Title kicker="Cho một người">Lệnh nổ hũ</Title>
        <div className="bca-filters">
          <select className="input" value={order.room} disabled={busy} onChange={(e) => setOrder((o) => ({ ...o, room: Number(e.target.value) }))}>
            <option value={3}>{POT_NAMES[3]} · {ROOMS[3].short}</option>
            <option value={4}>{POT_NAMES[4]} · {ROOMS[4].short}</option>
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
        <div className="bca-scroll wide" style={{ marginTop: '.75rem' }}>
          <table className="tbl">
            <thead>
              <tr><th>#</th><th>Hũ</th><th>Người chơi</th><th>Trạng thái</th><th>Người đặt</th><th>Lúc đặt</th><th>Xong</th><th /></tr>
            </thead>
            <tbody>
              {board?.orders.map((o) => (
                <tr key={o.id}>
                  <td>{o.id}</td>
                  <td>{POT_NAMES[o.room] ?? o.room}</td>
                  <td>{o.player} (#{o.playerId})</td>
                  <td><span className={`pill ${o.status === 1 ? 'fail' : 'ok'}`}>{o.status === 1 ? 'Đang chờ' : o.status === 2 ? 'Đã nổ' : 'Đã huỷ'}</span></td>
                  <td className="bca-dim">{o.createdBy}{o.note ? ` · ${o.note}` : ''}</td>
                  <td>{whenText(o.createdAt)}</td>
                  <td>{o.doneAt ? whenText(o.doneAt) : '—'}</td>
                  <td className="bca-right">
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
      </div>

      <div className="bca-card">
        <Title kicker="Gần nhất">Lần nổ hũ thật</Title>
        <div className="bca-scroll wide">
          <table className="tbl">
            <thead>
              <tr><th>Lần nổ</th><th>Hũ</th><th>Cách</th><th>Người trúng</th><th className="bca-right">Mức đạn</th><th className="bca-right">Tiền hũ</th><th>Lúc</th></tr>
            </thead>
            <tbody>
              {board?.pops.map((p) => (
                <tr key={p.id}>
                  <td>#{p.id}{p.ordered ? ' · theo lệnh' : ''}</td>
                  <td>{POT_NAMES[p.room] ?? p.room}</td>
                  <td>{CAUSES[p.cause] ?? p.cause}</td>
                  <td>{p.player}</td>
                  <td className="bca-right bca-num">{fmt(p.bet)}</td>
                  <td className="bca-right bca-num"><b>{fmt(p.amount)}</b></td>
                  <td>{timeText(p.at)}</td>
                </tr>
              ))}
              {board && board.pops.length === 0 ? <tr><td colSpan={7} className="tbl-empty">Chưa có lần nổ nào.</td></tr> : null}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  )
}
