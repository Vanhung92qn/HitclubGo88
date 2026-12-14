import { useCallback, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  FishTable, Hero, Kpi, Net, POT_NAMES, ROOMS, RangeBar, RoomTag, Title, VersionPicker, compact, fmt, percent, stillWhole, useBanCaGame, usePolled,
  versionName, vietnamDay,
} from './BanCaParts'

// Bắn Cá's statistics (docs/THIET-KE-BAN-CA.md §11.2, V349): the business days picked, by the sessions opened then — by day and room, the
// fish caught by kind, the catches by bullet level, the pops. A session's day is its opening's (BusinessCalendar at the open).

export default function BanCaStats({ onExpired }: { onExpired: () => void }): ReactNode {
  const [range, setRange] = useState({ from: vietnamDay(-6), to: vietnamDay(0) })
  const [game, setGame] = useBanCaGame()
  const load = useCallback(() => api.getBanCaStats(game, stillWhole(range)), [game, range])
  const { data, error } = usePolled(load, 60_000, `${game}|${range.from}|${range.to}`, onExpired)

  const totals = useMemo(() => {
    const days = data?.days ?? []
    return {
      sessions: days.reduce((s, d) => s + d.sessions, 0),
      shots: days.reduce((s, d) => s + d.shots, 0),
      staked: days.reduce((s, d) => s + d.staked, 0),
      won: days.reduce((s, d) => s + d.won, 0),
    }
  }, [data])
  const byDay = useMemo(() => {
    const map = new Map<string, Array<api.BanCaStats['days'][number]>>()
    for (const d of data?.days ?? []) {
      map.set(d.day, [...(map.get(d.day) ?? []), d])
    }
    return [...map.entries()].sort((a, b) => b[0].localeCompare(a[0]))
  }, [data])
  const pops = data?.pops ?? []
  const levelWon = (data?.levels ?? []).reduce((s, l) => s + l.won, 0)

  return (
    <div className="bca">
      <Hero kicker={`Bắn Cá · ${versionName(game)} · gid ${game}`} title="Thống kê">
        <VersionPicker game={game} onChange={setGame} />
      </Hero>
      <RangeBar value={range} onChange={setRange} />
      {error ? <p className="bca-error">{error}</p> : null}

      <div className="bca-kpis">
        <Kpi label="Tiền bắn" value={compact(totals.staked)} sub={`${fmt(totals.shots)} phát`} />
        <Kpi label="Tiền trả" value={compact(totals.won)} sub={`trả thực ${percent(totals.won, totals.staked)}`} />
        <Kpi label="Nhà cái + hũ giữ" value={<Net value={totals.staked - totals.won} />} tone={totals.staked - totals.won >= 0 ? 'up' : 'down'} />
        <Kpi label="Người chơi" value={fmt(data?.players ?? 0)} sub={`${fmt(totals.sessions)} phiên`} />
        {pops.map((p) => (
          <Kpi key={p.room} label={POT_NAMES[p.room] ?? `Hũ ${p.room}`} value={`${fmt(p.count)} lần`} sub={compact(p.amount)} tone="gold" />
        ))}
      </div>

      <div className="bca-card">
        <Title kicker="Theo ngày nghiệp vụ">Từng ngày, từng phòng</Title>
        {data && byDay.length === 0 ? <p className="bca-empty">Không có phiên nào trong khoảng này.</p> : (
          <div className="bca-scroll wide">
            <table className="tbl">
              <thead>
                <tr>
                  <th>Ngày</th><th>Phòng</th><th className="bca-right">Phiên</th><th className="bca-right">Người</th><th className="bca-right">Phát</th>
                  <th className="bca-right">Bắn</th><th className="bca-right">Trả</th><th className="bca-right">Trả thực</th><th className="bca-right">Nhà cái + hũ</th>
                </tr>
              </thead>
              <tbody>
                {byDay.map(([day, rows]) =>
                  rows.map((d, i) => (
                    <tr key={`${day}-${d.room}`}>
                      <td>{i === 0 ? <b>{day.split('-').reverse().join('/')}</b> : null}</td>
                      <td><RoomTag room={d.room} /></td>
                      <td className="bca-right bca-num">{fmt(d.sessions)}</td>
                      <td className="bca-right bca-num">{fmt(d.players)}</td>
                      <td className="bca-right bca-num">{fmt(d.shots)}</td>
                      <td className="bca-right bca-num">{fmt(d.staked)}</td>
                      <td className="bca-right bca-num">{fmt(d.won)}</td>
                      <td className="bca-right bca-num">{percent(d.won, d.staked)}</td>
                      <td className="bca-right"><Net value={d.staked - d.won} /></td>
                    </tr>
                  )),
                )}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <div className="bca-grid2">
        <div className="bca-card">
          <Title kicker="Trong khoảng">Cá bị bắt theo loại</Title>
          <FishTable fish={data?.fish ?? []} />
        </div>
        <div className="bca-card">
          <Title kicker="Trong khoảng">Cá bắt theo mức đạn</Title>
          {data && data.levels.length === 0 ? <p className="bca-empty">Chưa có cá nào bị bắt.</p> : (
            <table className="tbl">
              <thead><tr><th>Mức đạn</th><th className="bca-right">Số con</th><th className="bca-right">Đã trả</th><th className="bca-right">Tỉ trọng</th></tr></thead>
              <tbody>
                {data?.levels.map((l) => (
                  <tr key={l.bet}>
                    <td className="bca-num">{fmt(l.bet)}</td>
                    <td className="bca-right bca-num">{fmt(l.caught)}</td>
                    <td className="bca-right bca-num">{fmt(l.won)}</td>
                    <td className="bca-right bca-num">{percent(l.won, levelWon)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="bca-hint">
            Phòng: {Object.values(ROOMS).map((r) => `${r.short} ${r.name}`).join(' · ')}. Thưởng boss và nổ hũ đã nằm trong "Trả".
          </p>
        </div>
      </div>
    </div>
  )
}
