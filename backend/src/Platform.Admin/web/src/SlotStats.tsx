import { useCallback, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  FRAMES, Hero, HouseNet, Kpi, SLOT_GAMES, SOURCE_NAMES, ScopePicker, SlotBadge, SpanPicker, compact, inScope, money, percent, rtpOf, slotGame,
  spanDays, usePolled, vietnamToday,
} from './SlotParts'
import type { Scope, Span } from './SlotParts'

// The Slot section's statistics (docs/THIET-KE-ADMIN-SLOT.md §5, §6; V472–V473): any span up to a year and a day — past the compaction's 30
// days from the daily summary kept for good — the people's money, the return against the design's, by game, by where outcomes came from
// (the drawn ones are the game's own return), by level; features, pops, X2; the bots apart.

const CHART_H = 150

function DayChart({ days }: { days: api.SlotStatsDay[] }): ReactNode {
  const values = days.map((d) => d.people.houseNet)
  const top = Math.max(0, ...values)
  const bottom = Math.min(0, ...values)
  const span = top - bottom || 1
  const zero = (top / span) * CHART_H
  const w = Math.max(4, Math.min(28, Math.floor(860 / Math.max(1, days.length))))
  return (
    <div className="sl-chart">
      <svg viewBox={`0 0 ${days.length * (w + 2)} ${CHART_H}`} preserveAspectRatio="none" role="img" aria-label="Nhà cái giữ mỗi ngày">
        <line x1={0} x2={days.length * (w + 2)} y1={zero} y2={zero} className="sl-axis" />
        {days.map((d, i) => {
          const h = (Math.abs(d.people.houseNet) / span) * CHART_H
          const y = d.people.houseNet >= 0 ? zero - h : zero
          return (
            <rect key={d.day} x={i * (w + 2)} y={y} width={w} height={Math.max(1, h)} className={`${d.people.houseNet >= 0 ? 'up' : 'down'} ${d.kind}`}>
              <title>
                {d.day} · {d.kind === 'net' ? 'chỉ còn lãi lỗ ròng' : d.kind === 'built' ? 'từ bảng tổng hợp' : 'từ lượt thô'} · nhà cái {money(d.people.houseNet)}
              </title>
            </rect>
          )
        })}
      </svg>
      <div className="sl-chart-legend">
        <span>{days[0]?.day}</span>
        <span className="sl-sub">cột mờ: ngày chỉ còn lãi lỗ ròng (đã nén trước khi có bảng tổng hợp)</span>
        <span>{days[days.length - 1]?.day}</span>
      </div>
    </div>
  )
}

// What a game's features came to, in its own words: a spin game's free spins and bonus rounds, a cc30 version's commands.
function features(game: api.SlotStatsGame): string {
  const g = slotGame(game.gameId)
  const parts: string[] = []
  if (g?.family === 'spin') {
    if (game.freeWon > 0 || game.freePlayed > 0) parts.push(`${money(game.freeWon)} lượt MP trúng · ${money(game.freePlayed)} lượt MP quay`)
    if (game.bonusRounds > 0) parts.push(`${money(game.bonusRounds)} vòng thưởng (1/${Math.round(game.plays / game.bonusRounds)}) trả ${compact(game.bonusWon)}`)
  } else {
    const per = (n: number): string => (n > 0 ? ` (1/${Math.round(game.plays / n)})` : '')
    if (game.withOption > 0) parts.push(`${money(game.withOption)} phiên chọn kiểu${per(game.withOption)}`)
    if (game.withFree > 0) parts.push(`${money(game.withFree)} phiên có ${game.gameId === 411 ? 'rơi tầng / thần thú' : 'lượt miễn phí'}${per(game.withFree)} · ${money(game.freeSteps)} bước`)
    if (game.withPick > 0) parts.push(`${money(game.withPick)} phiên mở ô${per(game.withPick)}`)
    if (game.withRespin > 0) parts.push(`${money(game.withRespin)} phiên ${game.gameId === 431 ? 'rơi tầng' : 'respin'}${per(game.withRespin)} · ${money(game.respinSteps)} bước`)
    if (game.openPlays > 0) parts.push(`${game.openPlays} phiên còn dở`)
  }
  return parts.join(' · ') || '—'
}

export default function SlotStats({ onExpired }: { onExpired: () => void }): ReactNode {
  const today = vietnamToday()
  const [span, setSpan] = useState<Span>('7d')
  const [custom, setCustom] = useState({ from: today, to: today })
  const [scope, setScope] = useState<Scope>({ kind: 'all' })
  const { from, to } = spanDays(span, today, custom)
  const games = scope.kind === 'all' ? undefined : SLOT_GAMES.filter((g) => inScope(scope, g.id)).map((g) => g.id)
  const key = `${from}:${to}:${games?.join(',') ?? ''}`
  const load = useCallback(() => api.getSlotStats(from, to, games), [key])
  const { data, error } = usePolled(load, 0, key, onExpired)

  const stats = data?.stats
  const people = useMemo(() => (stats?.games ?? []).filter((g) => !g.bot), [stats])
  const bots = useMemo(() => (stats?.games ?? []).filter((g) => g.bot), [stats])
  const sum = people.reduce(
    (s, g) => ({ plays: s.plays + g.plays, bet: s.bet + g.bet, paid: s.paid + g.paid, pops: s.pops + g.pops, popped: s.popped + g.popped,
      x2: s.x2 + g.gambleStaked - g.gamblePaid, net: s.net + g.netOnly, topUp: s.topUp + g.topUp, contribution: s.contribution + g.contribution }),
    { plays: 0, bet: 0, paid: 0, pops: 0, popped: 0, x2: 0, net: 0, topUp: 0, contribution: 0 },
  )
  const botSum = bots.reduce((s, g) => ({ plays: s.plays + g.plays, bet: s.bet + g.bet, paid: s.paid + g.paid }), { plays: 0, bet: 0, paid: 0 })
  const drawn = (gameId: number): number | null => {
    const s = stats?.sources.find((x) => x.gameId === gameId && x.source === 1)
    return s ? rtpOf(s.bet, s.paid) : null
  }
  const netDays = (stats?.days ?? []).filter((d) => d.kind === 'net').length
  const single = scope.kind === 'game' ? slotGame(scope.id) : undefined

  return (
    <div className="sl">
      <Hero kicker={`${from} → ${to} · quá 30 ngày đọc từ bảng tổng hợp ngày`} title="Thống kê">
        <ScopePicker scope={scope} onPick={setScope} />
      </Hero>
      <SpanPicker span={span} custom={custom} onSpan={setSpan} onCustom={setCustom} />
      {error ? <p className="sl-error">{error}</p> : null}

      <div className="sl-kpis">
        <Kpi label="Nhà cái giữ (người thật)" value={<HouseNet value={sum.bet - sum.paid + sum.net} big />} tone={sum.bet - sum.paid + sum.net >= 0 ? 'up' : 'down'}
          sub={netDays > 0 ? `gồm ${netDays} ngày chỉ còn ròng (${money(sum.net)})` : `X2: ${money(sum.x2)}`} />
        <Kpi label="Tiền cược" value={money(sum.bet)} sub={`${money(sum.plays)} lượt / phiên`} />
        <Kpi label="Tiền trả" value={money(sum.paid)} sub={`RTP thực ${percent(rtpOf(sum.bet, sum.paid))}`} />
        <Kpi label="Nổ hũ" value={money(sum.pops)} sub={`trả ${compact(sum.popped)} · góp ${compact(sum.contribution)} · nhà cái bù ${compact(sum.topUp)}`} tone={sum.pops > 0 ? 'gold' : undefined} />
        <Kpi label="Bot quay hũ" value={money(botSum.plays)} sub={`cược ${compact(botSum.bet)} · trả ${compact(botSum.paid)}`} />
      </div>

      <section className="sl-card">
        <div className="sl-ptitle">
          <h2>Nhà cái giữ mỗi ngày</h2>
          <span className="sl-sub">{stats?.compactedUntil ? `Đã nén tới ${new Date(stats.compactedUntil).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}` : 'Chưa có lượt nén nào'}</span>
        </div>
        {stats && stats.days.length > 0 ? <DayChart days={stats.days} /> : <p className="sl-empty">{data ? 'Không có ngày nào.' : 'Đang tải…'}</p>}
      </section>

      <section className="sl-card">
        <div className="sl-ptitle">
          <h2>Theo game</h2>
          <span className="sl-sub">RTP rút = chỉ lượt do RNG (không lệnh admin, không auto thua) — so với RTP thiết kế</span>
        </div>
        <div className="sl-table-wrap">
          <table className="sl-table">
            <thead>
              <tr>
                <th>Game</th>
                <th className="num">Lượt</th>
                <th className="num">Người-ngày</th>
                <th className="num">Cược</th>
                <th className="num">Trả</th>
                <th className="num">Nhà cái</th>
                <th className="num">RTP thực</th>
                <th className="num">RTP rút</th>
                <th className="num">Thiết kế</th>
                <th className="num">Nổ hũ</th>
                <th>Tính năng</th>
              </tr>
            </thead>
            <tbody>
              {FRAMES.flatMap((f) =>
                people
                  .filter((g) => slotGame(g.gameId)?.frame === f.frame)
                  .map((g) => {
                    const meta = slotGame(g.gameId)
                    const rtp = drawn(g.gameId)
                    const off = rtp !== null && meta ? rtp - meta.rtp : null
                    return (
                      <tr key={g.gameId}>
                        <td>
                          <span className="sl-game">
                            <SlotBadge game={meta} size={24} /> {meta?.name ?? g.gameId}
                          </span>
                        </td>
                        <td className="num">{money(g.plays)}</td>
                        <td className="num">{money(g.playerDays)}</td>
                        <td className="num">{money(g.bet)}</td>
                        <td className="num">{money(g.paid)}</td>
                        <td className="num">
                          <HouseNet value={g.bet - g.paid + g.netOnly} />
                          {g.gambles > 0 ? <span className="sl-sub"> · X2 {money(g.gambleStaked - g.gamblePaid)}</span> : null}
                        </td>
                        <td className="num">{percent(rtpOf(g.bet, g.paid))}</td>
                        <td className={`num${off !== null && Math.abs(off) > 3 ? ' sl-off' : ''}`}>{percent(rtp)}</td>
                        <td className="num" title={meta?.rtpSource}>{percent(meta?.rtp ?? null)}</td>
                        <td className="num">{g.pops > 0 ? `${g.pops} · ${compact(g.popped)}` : '—'}</td>
                        <td className="sl-small">{features(g)}</td>
                      </tr>
                    )
                  }),
              )}
            </tbody>
          </table>
        </div>
        {people.length === 0 ? <p className="sl-empty">Không có lượt nào trong kỳ.</p> : null}
      </section>

      <div className="sl-two">
        <section className="sl-card">
          <h2 className="sl-h2">Theo nguồn kết quả</h2>
          <table className="sl-table">
            <thead>
              <tr>
                <th>Game</th>
                <th>Nguồn</th>
                <th className="num">Lượt</th>
                <th className="num">Cược</th>
                <th className="num">Trả</th>
                <th className="num">RTP</th>
              </tr>
            </thead>
            <tbody>
              {(stats?.sources ?? []).map((s) => (
                <tr key={`${s.gameId}:${s.source}`}>
                  <td>{slotGame(s.gameId)?.name ?? s.gameId}</td>
                  <td>
                    <span className={`sl-pill${s.source === 1 ? '' : ' warn'}`}>{SOURCE_NAMES[s.source]}</span>
                  </td>
                  <td className="num">{money(s.plays)}</td>
                  <td className="num">{money(s.bet)}</td>
                  <td className="num">{money(s.paid)}</td>
                  <td className="num">{percent(rtpOf(s.bet, s.paid))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        <section className="sl-card">
          <h2 className="sl-h2">Theo mức cược{single ? ` — ${single.name}` : ''}</h2>
          <table className="sl-table">
            <thead>
              <tr>
                <th>Game</th>
                <th>Mức</th>
                <th className="num">Lượt</th>
                <th className="num">Cược</th>
                <th className="num">Trả</th>
                <th className="num">RTP</th>
                <th className="num">Nổ</th>
              </tr>
            </thead>
            <tbody>
              {(stats?.levels ?? []).map((l) => {
                const g = slotGame(l.gameId)
                const name = g?.family === 'spin' ? money(l.level) : `${g?.version?.levels[l.level - 1] ?? l.level}${l.extraLevel > 1 ? ` · nâng ${l.extraLevel}` : ''}`
                return (
                  <tr key={`${l.gameId}:${l.level}:${l.extraLevel}`}>
                    <td>{g?.name ?? l.gameId}</td>
                    <td>{name}</td>
                    <td className="num">{money(l.plays)}</td>
                    <td className="num">{money(l.bet)}</td>
                    <td className="num">{money(l.paid)}</td>
                    <td className="num">{percent(rtpOf(l.bet, l.paid))}</td>
                    <td className="num">{l.pops > 0 ? `${l.pops} · ${compact(l.popped)}` : '—'}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </section>
      </div>
      <p className="sl-hint">
        Ngày đã kết được đọc từ bảng tổng hợp ngày (worker dựng lại mỗi giờ, giữ mãi); hôm nay và ngày chưa dựng đọc thẳng từ lượt thô. Ngày đã nén
        trước khi có bảng tổng hợp chỉ còn lãi lỗ ròng (không có cược/trả). Phiên cc30 tính theo ngày mở phiên. "Người-ngày" là tổng số người
        mỗi ngày (một người chơi 3 ngày tính 3).
      </p>
    </div>
  )
}
