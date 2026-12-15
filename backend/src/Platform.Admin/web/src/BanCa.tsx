import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { CAUSES, Hero, Live, Money, RoomTag, Title, VersionPicker, bp, compact, fmt, potName, roomsOf, timeText, useBanCaGame, usePolled, versionName, whenText } from './BanCaParts'

// Bắn Cá — the version chosen at the top (V591: 400 Thiềm Thừ, 2400 Hải Thần), each its own rooms and levers —, its jackpots and levers (docs/THIET-KE-BAN-CA.md §11, §12.2, §12.3): the two jackpots, each room's return ("set %"),
// the virtual pops of the jackpot history, the guests and how many a desk, an order that a player pop room 3's or room 4's jackpot at
// his next pop (the dragon: his balls drop at every hit, the seventh pops; the frog: his next hit pops; Hải Thần's gods, V605: his next
// hit on that god pops its jackpot — each god's jackpot its own order and virtual pops, its ceiling shown), the latest pops. The auto-lose
// dial is the shared one (the "Auto thua" page). Every lever acts only while public sign-up is closed; cancelling an order, turning
// the virtual pops or the guests off, are brakes.
const POLL_MS = 2000

export default function BanCa({ onExpired }: { onExpired: () => void }): ReactNode {
  const [game, setGame] = useBanCaGame()
  const load = useCallback(() => api.getBanCaBoard(game), [game])
  const { data: board, error: readError, at, reload } = usePolled(load, POLL_MS, `board|${game}`, onExpired)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [rtpDraft, setRtpDraft] = useState<Record<number, string>>({})
  const [order, setOrder] = useState<{ room: number; pot: number; playerId: string; note: string }>({ room: 3, pot: 0, playerId: '', note: '' })
  const rooms = roomsOf(game)
  const pots = (board?.rooms ?? []).flatMap((r) => (r.pots ?? []).map((p) => ({ room: r.room, ...p })))

  // Another version: its own rooms and orders — nothing typed for the last one carries over.
  function chooseGame(next: number): void {
    setGame(next)
    setOrder({ room: 3, pot: 0, playerId: '', note: '' })
    setRtpDraft({})
    setNotice('')
    setError('')
  }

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
    } else if (result.error === 'no_room') {
      setError(`Phòng này không có ở bản ${versionName(game)}.`)
    } else if (result.error === 'nothing') {
      setError('Không có gì để làm: hũ đã có lệnh đang chờ, hoặc không còn lệnh để huỷ.')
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
    void write(() => api.setBanCaRtp(game, room, value), `Đã đặt RTP ${rooms[room]?.short ?? room} = ${bp(value)}.`)
  }

  function orderPop(): void {
    const playerId = Number(order.playerId)
    if (!Number.isInteger(playerId) || playerId <= 0) {
      setError('Chọn người chơi.')
      return
    }
    void write(() => api.orderBanCaPop(game, order.room, order.pot, playerId, order.note.trim() || null), `Đã đặt lệnh nổ ${potName(game, order.room, order.pot)}.`)
  }

  const seated = board?.desks.flatMap((desk) => desk.seats.filter((seat) => !seat.bot).map((seat) => ({ ...seat, room: desk.room }))) ?? []

  return (
    <div className="bca">
      <Hero kicker={`Bắn Cá · ${versionName(game)} · gid ${game} · cần gạt`} title="Hũ & cài đặt">
        <VersionPicker game={game} onChange={chooseGame} disabled={busy} />
        <Live at={at} />
        <span className={`bca-chip ${board?.leversOn ? 'on' : 'off'}`}>Cần gạt {board ? (board.leversOn ? 'BẬT' : 'TẮT (đăng ký đang mở)') : '…'}</span>
      </Hero>
      {readError ? <p className="bca-error">{readError}</p> : null}
      {error ? <div className="bca-card bca-error" role="alert">{error}</div> : null}
      {notice ? <div className="bca-card" role="status">{notice}</div> : null}

      <div className="bca-grid2">
        {pots.map((p) => (
          <div key={`${p.room}-${p.pot}`} className="bca-pot">
            <span className="bca-kicker">{potName(game, p.room, p.pot)} · {rooms[p.room]?.name}</span>
            <b><Money value={p.jackpot ?? p.seed} ms={1200} /></b>
            <div className="bca-sub">
              mầm {fmt(p.seed)}{p.fullAt !== null ? ` · đầy ở ${fmt(p.fullAt)} (đầy thì ngừng góp)` : ''} · nổ thì trả cả hũ rồi nạp lại mầm
            </div>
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
                const shown = (board.virtual ?? []).filter((v) => v.room === room.room)
                return (
                  <tr key={room.room}>
                    <td><RoomTag room={room.room} /><div className="bca-sub">{rooms[room.room]?.name}</div></td>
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
                      {shown.length > 0 ? shown.map((v) => (
                        <span key={v.pot} className="bca-fishrow">
                          <button
                            type="button"
                            className={`bca-switch${v.enabled ? ' on' : ''}`}
                            role="switch"
                            aria-checked={v.enabled}
                            aria-label={`Lịch sử hũ ảo ${potName(game, v.room, v.pot)} ${rooms[room.room]?.short}`}
                            disabled={busy}
                            onClick={() => void write(
                              () => api.setBanCaVirtual(game, v.room, v.pot, !v.enabled),
                              `Đã ${v.enabled ? 'tắt' : 'bật'} lịch sử hũ ảo ${potName(game, v.room, v.pot)}.`)}
                          />
                          <span className="bca-sub">{v.pot !== 0 ? `${potName(game, v.room, v.pot)} · ` : ''}{v.enabled ? 'Bật' : 'Tắt'} · {whenText(v.changedAt)} · {v.changedBy}</span>
                        </span>
                      )) : <span className="bca-dim">— (phòng không có hũ)</span>}
                    </td>
                  </tr>
                )
              }) ?? <tr><td colSpan={5} className="tbl-empty">Đang tải…</td></tr>}
            </tbody>
          </table>
        </div>
        <p className="bca-hint">
          RTP áp cho phát trúng kế tiếp (mọi host đọc lại sau ≤ 10 s). Lịch sử hũ ảo: ~1–2 lần nổ ảo mỗi ngày mỗi hũ, chỉ hiện trong popup
          “Lịch sử hũ” của game, tên là khách của phòng — không tiền, không thông báo, số hũ thật không đổi; hũ có trần thì số ảo không vượt
          trần. Tắt thì hết hiện trong ≤ 30 s.
        </p>
      </div>

      <div className="bca-card">
        <Title kicker="Khách ảo ngồi ghế">Khách ảo</Title>
        <p className="bca-hint">
          Khách là tên đám đông, tiền ảo trong bộ nhớ host, không dòng DB; chỉ ngồi khi có người thật ở bàn, số khách theo giờ trong ngày.
          Hiện/ẩn, tối đa mỗi bàn và đường giờ của Bắn Cá giờ chỉnh ở <b>Hệ thống › Bot &amp; bàn ảo</b> (một nguồn cho mọi game).
        </p>
      </div>

      <div className="bca-card">
        <Title kicker="Cho một người">Lệnh nổ hũ</Title>
        <div className="bca-filters">
          <select
            className="input"
            value={`${order.room}:${order.pot}`}
            disabled={busy}
            onChange={(e) => {
              const [room, pot] = e.target.value.split(':').map(Number)
              setOrder((o) => ({ ...o, room, pot }))
            }}
          >
            {pots.some((p) => p.room === order.room && p.pot === order.pot) ? null : <option value={`${order.room}:${order.pot}`}>— chọn hũ —</option>}
            {pots.map((p) => (
              <option key={`${p.room}-${p.pot}`} value={`${p.room}:${p.pot}`}>{potName(game, p.room, p.pot)} · {rooms[p.room]?.short ?? `Phòng ${p.room}`}</option>
            ))}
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
                  <td>{potName(game, o.room, o.pot)}</td>
                  <td>{o.player} (#{o.playerId})</td>
                  <td><span className={`pill ${o.status === 1 ? 'fail' : 'ok'}`}>{o.status === 1 ? 'Đang chờ' : o.status === 2 ? 'Đã nổ' : 'Đã huỷ'}</span></td>
                  <td className="bca-dim">{o.createdBy}{o.note ? ` · ${o.note}` : ''}</td>
                  <td>{whenText(o.createdAt)}</td>
                  <td>{o.doneAt ? whenText(o.doneAt) : '—'}</td>
                  <td className="bca-right">
                    {o.status === 1 ? (
                      <button type="button" className="btn sm" disabled={busy} onClick={() => void write(() => api.cancelBanCaPop(game, o.room, o.pot), 'Đã huỷ lệnh.')}>Huỷ</button>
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
                  <td>{potName(game, p.room, p.pot)}</td>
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
