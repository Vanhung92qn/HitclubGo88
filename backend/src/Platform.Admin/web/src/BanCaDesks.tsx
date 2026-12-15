import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { SessionDrawer } from './BanCaSessions'
import { Hero, Live, Net, VersionPicker, Who, bp, fmt, lengthText, roomsOf, useBanCaGame, usePolled, versionName } from './BanCaParts'

// Bắn Cá's desks being played (docs/THIET-KE-BAN-CA.md §11, V346's board): each open desk with a real player and its four seats — who
// sits, what the escrow holds, staked and won, the bullets in the air. The guests are no rows: a host's memory alone holds them, so the
// empty seats here may show guests in the game. A seat opens its session. Polled every 2 s.
const POLL_MS = 2000

export default function BanCaDesks({ onExpired }: { onExpired: () => void }): ReactNode {
  const [game, setGame] = useBanCaGame()
  const load = useCallback(() => api.getBanCaBoard(game), [game])
  const { data: board, error, at } = usePolled(load, POLL_MS, `desks|${game}`, onExpired)
  const [open, setOpen] = useState<number | null>(null)
  const [room, setRoom] = useState(0)
  const desks = (board?.desks ?? []).filter((d) => room === 0 || d.room === room)

  return (
    <div className="bca">
      <Hero kicker={`Bắn Cá · ${versionName(game)} · gid ${game} · trực tiếp`} title="Bàn đang chơi">
        <VersionPicker game={game} onChange={(next) => { setGame(next); setOpen(null) }} />
        <Live at={at} />
        <span className="bca-chip">Auto thua {board?.autoLosePercent ?? 0}%</span>
      </Hero>
      {error ? <p className="bca-error">{error}</p> : null}

      <div className="bca-card bca-filters">
        <span className="bca-seg" role="group" aria-label="Phòng">
          {[0, 1, 3, 4].map((r) => (
            <button key={r} type="button" className={room === r ? 'on' : ''} onClick={() => setRoom(r)}>
              {r === 0 ? `Mọi phòng (${board?.desks.length ?? 0})` : `${roomsOf(game)[r].short} (${board?.desks.filter((d) => d.room === r).length ?? 0})`}
            </button>
          ))}
        </span>
        {(board?.rooms ?? []).map((r) => (
          <span key={r.room} className="bca-dim">{roomsOf(game)[r.room]?.short}: RTP {bp(r.rtpBp)}</span>
        ))}
      </div>

      {board && desks.length === 0 ? <div className="bca-card"><p className="bca-empty">Không có bàn nào đang có người thật ngồi.</p></div> : null}
      <div className="bca-desks">
        {desks.map((d) => (
          <div key={d.id} className={`bca-desk r${d.room}`}>
            <div className="bca-desk-head">
              <div>
                <b>Bàn #{d.id}</b>
                <div className="bca-sub">{roomsOf(game)[d.room]?.name ?? `Phòng ${d.room}`} · mở {lengthText(d.openedAt, null)}</div>
              </div>
              <span className="bca-chip">{d.seats.length}/4 người thật</span>
            </div>
            <div className="bca-seats">
              {[0, 1, 2, 3].map((n) => {
                const s = d.seats.find((x) => x.seat === n)
                if (!s) {
                  return <div key={n} className="bca-seat empty">Ghế {n + 1} · trống hoặc khách ảo</div>
                }
                return (
                  <button key={n} type="button" className="bca-seat pick" onClick={() => setOpen(s.sessionId)}>
                    <Who id={s.playerId} name={s.player} label={s.bot ? 2 : undefined} />
                    <div className="bca-seat-figs"><span>Giữ</span><b>{fmt(s.holds)}</b></div>
                    <div className="bca-seat-figs"><span>Bắn</span><b>{fmt(s.staked)}</b></div>
                    <div className="bca-seat-figs"><span>Trúng</span><b>{fmt(s.won)}</b></div>
                    <div className="bca-seat-figs"><span>{s.flying} viên bay</span><Net value={s.holds - s.buyIn} /></div>
                  </button>
                )
              })}
            </div>
          </div>
        ))}
      </div>
      <p className="bca-hint">"Đang giữ" là tiền trong ký quỹ phiên (mua vào − bắn + trúng + hoàn). Ghế trống trên trang có thể đang có khách ảo trong game — khách ảo không có dòng nào trong DB.</p>
      {open !== null ? <SessionDrawer game={game} id={open} onClose={() => setOpen(null)} onExpired={onExpired} /> : null}
    </div>
  )
}
