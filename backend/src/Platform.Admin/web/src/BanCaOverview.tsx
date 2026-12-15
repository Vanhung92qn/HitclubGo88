import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { SessionDrawer } from './BanCaSessions'
import {
  AWARDS, CAUSES, FishTable, Hero, HouseCurve, Kpi, Live, Money, Net, RoomTag, Title, VersionPicker, Who, bp, compact, fmt,
  percent, potName, roomsOf, timeText, useBanCaGame, usePolled, versionName,
} from './BanCaParts'

// Bắn Cá's overview (docs/THIET-KE-BAN-CA.md §11.2, V348): the business day of now as its batches wrote it — the money by room, the
// jackpots (by room and pot, V605), the house's curve every ten minutes, the fish caught, the players who played most, the pops — and the desks seated now.
// Polled every 5 s (the host allows 60 requests a minute from an address).
const POLL_MS = 5000

export default function BanCaOverview({ onExpired }: { onExpired: () => void }): ReactNode {
  const [game, setGame] = useBanCaGame()
  const load = useCallback(() => api.getBanCaDay(game), [game])
  const { data: day, error, at } = usePolled(load, POLL_MS, `day|${game}`, onExpired)
  const [open, setOpen] = useState<number | null>(null)

  const total = (day?.rooms ?? []).reduce(
    (sum, r) => ({ sessions: sum.sessions + r.sessions, players: sum.players + r.players, shots: sum.shots + r.shots, staked: sum.staked + r.staked, won: sum.won + r.won }),
    { sessions: 0, players: 0, shots: 0, staked: 0, won: 0 },
  )
  const seated = (day?.live ?? []).reduce((sum, l) => sum + l.seated, 0)
  const desks = (day?.live ?? []).reduce((sum, l) => sum + l.desks, 0)
  const house = total.staked - total.won

  return (
    <div className="bca">
      <Hero kicker={`Bắn Cá · ${versionName(game)} · gid ${game} · hôm nay`} title="Tổng quan">
        <VersionPicker game={game} onChange={(next) => { setGame(next); setOpen(null) }} />
        <Live at={at} />
        <span className="bca-chip">{desks} bàn · {seated} người đang ngồi</span>
      </Hero>
      {error ? <p className="bca-error">{error}</p> : null}

      <div className="bca-kpis">
        <Kpi label="Tiền bắn hôm nay" value={<Money value={total.staked} />} sub={`${fmt(total.shots)} phát`} />
        <Kpi label="Tiền trả người chơi" value={<Money value={total.won} />} sub={`tỉ lệ trả thực ${percent(total.won, total.staked)}`} />
        <Kpi label="Nhà cái + hũ giữ" value={<Net value={house} />} tone={house >= 0 ? 'up' : 'down'} />
        <Kpi label="Người chơi" value={fmt(total.players)} sub={`${fmt(total.sessions)} phiên mở hôm nay`} />
        <Kpi label="Nổ hũ hôm nay" value={fmt(day?.pops.length ?? 0)} sub={day && day.pops.length > 0 ? compact(day.pops.reduce((s, p) => s + p.amount, 0)) : 'chưa có'} tone="gold" />
      </div>

      <div className="bca-grid3">
        {(day?.rooms ?? []).map((r) => {
          const live = day?.live.find((l) => l.room === r.room)
          return (
            <div key={r.room} className={`bca-room r${r.room}`}>
              <div className="bca-fishrow" style={{ justifyContent: 'space-between' }}>
                <h3>{roomsOf(game)[r.room]?.name ?? `Phòng ${r.room}`}</h3>
                <RoomTag room={r.room} />
              </div>
              <div className="bca-sub">RTP đặt {bp(r.rtpBp)} · đang có {live?.seated ?? 0} người ở {live?.desks ?? 0} bàn</div>
              <div className="bca-room-figs">
                <div><span className="bca-kicker">Bắn</span><b>{compact(r.staked)}</b></div>
                <div><span className="bca-kicker">Trả</span><b>{compact(r.won)}</b></div>
                <div><span className="bca-kicker">Giữ</span><b className={`bca-net ${r.staked - r.won >= 0 ? 'up' : 'down'}`}>{compact(r.staked - r.won)}</b></div>
                <div><span className="bca-kicker">Người</span><b>{fmt(r.players)}</b></div>
                <div><span className="bca-kicker">Phát</span><b>{compact(r.shots)}</b></div>
                <div><span className="bca-kicker">Trả thực</span><b>{percent(r.won, r.staked)}</b></div>
              </div>
            </div>
          )
        })}
      </div>

      <div className="bca-grid2">
        {(day?.jackpots ?? []).map((j) => (
          <div key={`${j.room}-${j.pot}`} className="bca-pot">
            <span className="bca-kicker">{potName(game, j.room, j.pot)} · {roomsOf(game)[j.room]?.name}</span>
            <b><Money value={j.amount ?? j.seed} ms={1200} /></b>
            <div className="bca-sub">mầm {fmt(j.seed)} · góp {bp(j.contributeBp)} mỗi viên đạn{j.fullAt !== null ? ` · đầy ở ${fmt(j.fullAt)}` : ''}</div>
          </div>
        ))}
      </div>

      <div className="bca-card">
        <Title kicker="Theo giờ" aside={<span className="bca-dim">mỗi cột là 10 phút</span>}>Nhà cái + hũ giữ được trong ngày</Title>
        <HouseCurve series={day?.series ?? []} />
      </div>

      <div className="bca-grid2">
        <div className="bca-card">
          <Title kicker="Hôm nay">Cá bị bắt</Title>
          <FishTable fish={day?.fish ?? []} limit={12} />
          {day && day.awards.length > 0 ? (
            <p className="bca-hint">Thưởng boss: {day.awards.map((a) => `${AWARDS[a.kind] ?? a.kind} ${fmt(a.count)} lần (${compact(a.won)})`).join(' · ')}</p>
          ) : null}
        </div>
        <div className="bca-card">
          <Title kicker="Hôm nay">Người chơi nhiều nhất</Title>
          {day && day.top.length === 0 ? <p className="bca-empty">Chưa có ai chơi hôm nay.</p> : (
            <div className="bca-scroll">
              <table className="tbl">
                <thead><tr><th>Người chơi</th><th className="bca-right">Bắn</th><th className="bca-right">Trúng</th><th className="bca-right">Lãi/lỗ</th></tr></thead>
                <tbody>
                  {day?.top.map((t) => (
                    <tr key={t.id}>
                      <td><Who id={t.id} name={t.name} username={t.username} label={t.effLabel} /><div className="bca-sub">{t.sessions} phiên · {fmt(t.shots)} phát</div></td>
                      <td className="bca-right bca-num">{fmt(t.staked)}</td>
                      <td className="bca-right bca-num">{fmt(t.won)}</td>
                      <td className="bca-right"><Net value={t.won - t.staked} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      </div>

      <div className="bca-card">
        <Title kicker="Hôm nay">Nổ hũ</Title>
        {day && day.pops.length === 0 ? <p className="bca-empty">Chưa có lần nổ nào hôm nay.</p> : (
          <div className="bca-scroll wide">
            <table className="tbl">
              <thead><tr><th>Lần nổ</th><th>Hũ</th><th>Cách</th><th>Người trúng</th><th className="bca-right">Mức đạn</th><th className="bca-right">Tiền hũ</th><th>Lúc</th></tr></thead>
              <tbody>
                {day?.pops.map((p) => (
                  <tr key={p.id} className="bca-row" onClick={() => setOpen(p.sessionId)}>
                    <td>#{p.id}{p.ordered ? ' · theo lệnh' : ''}</td>
                    <td>{potName(game, p.room, p.pot)}</td>
                    <td>{CAUSES[p.cause] ?? p.cause}</td>
                    <td><Who id={p.playerId} name={p.player} username={p.username} /></td>
                    <td className="bca-right bca-num">{fmt(p.bet)}</td>
                    <td className="bca-right bca-num"><b>{fmt(p.amount)}</b></td>
                    <td>{timeText(p.at)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      <p className="bca-hint">
        Tiền theo lô đã ghi hôm nay (giờ Việt Nam). "Bắn" đã trừ đạn hoàn; "trả" gồm cá, thưởng boss và nổ hũ; phần người chơi thua là của
        nhà cái và hai hũ. Khách ảo ở bàn không có tiền thật và không có trong số liệu.
      </p>
      {open !== null ? <SessionDrawer game={game} id={open} onClose={() => setOpen(null)} onExpired={onExpired} /> : null}
    </div>
  )
}
