import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  FRAMES, Hero, HouseNet, Kpi, LiveDot, SlotBadge, ScopePicker, clock, compact, inScope, money, percent, rtpOf, slotGame, usePolled,
} from './SlotParts'
import type { Scope } from './SlotParts'

// The Slot section's overview (docs/THIET-KE-ADMIN-SLOT.md §5, V470): the seventeen games' business day of now — the people's money (a bot's
// apart), who plays now, the pools, the levers — the family's strip, and what needs a look (sessions waiting long, X2 left playing, a game
// closed with plays, a pool under its seed, the newest reconciliation's slot violations). Polled every 5 s.
const POLL_MS = 5000

interface Warning {
  tone: 'warn' | 'bad'
  text: string
}

function warningsOf(o: api.SlotOverview, tiles: readonly api.SlotTile[]): Warning[] {
  const out: Warning[] = []
  for (const t of tiles) {
    const name = slotGame(t.gameId)?.name ?? String(t.gameId)
    if (t.waiting && t.waiting.stale > 0) {
      out.push({ tone: 'warn', text: `${name}: ${t.waiting.stale} phiên chờ quá 1 giờ (${money(t.waiting.bet)} cược đang mở ở ${t.waiting.count} phiên).` })
    }
    if (t.gambles && t.gambles.stale > 0) {
      out.push({ tone: 'warn', text: `${name}: ${t.gambles.stale} phiên X2 đứng quá 10 phút (vòng quét thu sau 2 phút).` })
    }
    if (!t.open && (t.people.plays > 0 || t.playing > 0 || (t.waiting?.count ?? 0) > 0)) {
      out.push({ tone: 'warn', text: `${name}: công tắc đang ĐÓNG nhưng có ${t.people.plays} lượt hôm nay / ${t.waiting?.count ?? 0} phiên đang chờ.` })
    }
    if (t.pools.underSeed > 0) {
      out.push({ tone: 'bad', text: `${name}: ${t.pools.underSeed} hũ dưới mầm.` })
    }
  }

  const r = o.reconcile
  if (!r) {
    out.push({ tone: 'warn', text: 'Chưa có lượt đối soát nào được lưu (report.reconcile_run).' })
  } else if (r.failed) {
    out.push({ tone: 'bad', text: `Lượt đối soát lúc ${clock(r.ranAt)} không chạy được (${r.failed}).` })
  } else if (r.violations > 0) {
    for (const line of r.lines) {
      out.push({ tone: 'bad', text: `Đối soát ${clock(r.ranAt)} — ${line.check}: ${line.detail}` })
    }
  }

  return out
}

function Tile({ tile }: { tile: api.SlotTile }): ReactNode {
  const game = slotGame(tile.gameId)
  const p = tile.people
  const house = p.bet - p.paid
  const rtp = rtpOf(p.bet, p.paid)
  return (
    <div className={`sl-tile${tile.open ? '' : ' closed'}${tile.playing > 0 ? ' busy' : ''}`}>
      <div className="sl-tile-head">
        <SlotBadge game={game} size={42} />
        <div className="sl-tile-name">
          <b>{game?.name ?? tile.gameId}</b>
          <span className="sl-sub">gid {tile.gameId} · {FRAMES.find((f) => f.frame === game?.frame)?.name}</span>
        </div>
        <span className={`sl-pill ${tile.open ? 'ok' : 'off'}`}>{tile.open ? 'Mở' : 'Đóng'}</span>
      </div>
      <div className="sl-tile-net">
        <span className="sl-kicker">Nhà cái giữ hôm nay</span>
        <HouseNet value={house} big />
      </div>
      <div className="sl-tile-figs">
        <div><span className="sl-kicker">{tile.family === 'cc30' ? 'Phiên' : 'Lượt'}</span><b>{money(p.plays)}</b></div>
        <div><span className="sl-kicker">Người</span><b>{money(p.players)}</b></div>
        <div><span className="sl-kicker">Cược</span><b>{compact(p.bet)}</b></div>
        <div><span className="sl-kicker">RTP</span><b>{percent(rtp, 1)}</b></div>
        <div><span className="sl-kicker">Đang chơi</span><b className={tile.playing > 0 ? 'sl-hot' : ''}>{tile.playing}</b></div>
        <div><span className="sl-kicker">Hũ lớn nhất</span><b>{tile.pools.top === null ? '—' : compact(tile.pools.top)}</b></div>
      </div>
      <div className="sl-tile-tags">
        {tile.autoLoseBp > 0 ? <span className="sl-pill warn">Auto thua {percent(tile.autoLoseBp / 100, 0)}</span> : null}
        {(tile.gambleLoseBp ?? 0) > 0 ? <span className="sl-pill warn">X2 thua {percent((tile.gambleLoseBp ?? 0) / 100, 0)}</span> : null}
        {tile.ordersWaiting > 0 ? <span className="sl-pill accent">{tile.ordersWaiting} lệnh chờ</span> : null}
        {tile.botsOn ? <span className="sl-pill bot">Bot bật · {money(tile.bots?.plays ?? 0)} lượt</span> : null}
        {(p.pops ?? 0) > 0 ? <span className="sl-pill gold">Nổ hũ ×{p.pops} · {compact(p.popped ?? 0)}</span> : null}
        {tile.waiting && tile.waiting.count > 0 ? <span className="sl-pill">{tile.waiting.count} phiên dở</span> : null}
        {(tile.gambles?.playing ?? 0) > 0 ? <span className="sl-pill">X2 đang chơi {tile.gambles?.playing}</span> : null}
        {(tile.freeSpinsHeld ?? 0) > 0 ? <span className="sl-pill">{money(tile.freeSpinsHeld ?? 0)} lượt miễn phí giữ</span> : null}
      </div>
      <div className="sl-sub sl-tile-rtp">
        RTP thiết kế {percent(game?.rtp ?? null, 1)}{rtp === null ? '' : ` · lệch ${(rtp - (game?.rtp ?? 0)).toFixed(1).replace('.', ',')} điểm`}
      </div>
    </div>
  )
}

export default function SlotOverview({ onExpired }: { onExpired: () => void }): ReactNode {
  const load = useCallback(() => api.getSlotOverview(), [])
  const { data, error, at } = usePolled(load, POLL_MS, 'overview', onExpired)
  const [scope, setScope] = useState<Scope>({ kind: 'all' })

  const tiles = (data?.games ?? []).filter((t) => inScope(scope, t.gameId))
  const sum = tiles.reduce(
    (s, t) => ({
      plays: s.plays + t.people.plays,
      bet: s.bet + t.people.bet,
      paid: s.paid + t.people.paid,
      playing: s.playing + t.playing,
      pops: s.pops + (t.people.pops ?? 0),
      popped: s.popped + (t.people.popped ?? 0),
      x2: s.x2 + ((t.gambles?.staked ?? 0) - (t.gambles?.paid ?? 0)),
      botBet: s.botBet + (t.bots?.bet ?? 0),
      botPaid: s.botPaid + (t.bots?.paid ?? 0),
      botPlays: s.botPlays + (t.bots?.plays ?? 0),
      open: s.open + (t.open ? 1 : 0),
    }),
    { plays: 0, bet: 0, paid: 0, playing: 0, pops: 0, popped: 0, x2: 0, botBet: 0, botPaid: 0, botPlays: 0, open: 0 },
  )
  const warnings = data ? warningsOf(data, tiles) : []

  return (
    <div className="sl">
      <Hero kicker={`17 game slot · hôm nay ${data?.today ?? ''}`} title="Tổng quan">
        <ScopePicker scope={scope} onPick={setScope} />
        <LiveDot at={at} />
      </Hero>
      {error ? <p className="sl-error">{error}</p> : null}

      <div className="sl-kpis">
        <Kpi label="Nhà cái giữ (người thật)" value={<HouseNet value={sum.bet - sum.paid} big />} tone={sum.bet - sum.paid >= 0 ? 'up' : 'down'} sub={`X2: ${money(sum.x2)}`} />
        <Kpi label="Tiền cược" value={money(sum.bet)} sub={`${money(sum.plays)} lượt / phiên`} />
        <Kpi label="Tiền trả" value={money(sum.paid)} sub={`RTP thực ${percent(rtpOf(sum.bet, sum.paid))}`} />
        <Kpi label="Đang chơi" value={money(sum.playing)} sub={`trong ${data?.playingWithinMinutes ?? 5} phút qua · ${sum.open}/${tiles.length} game mở`} tone={sum.playing > 0 ? 'live' : undefined} />
        <Kpi label="Nổ hũ (người thật)" value={money(sum.pops)} sub={sum.pops > 0 ? compact(sum.popped) : 'chưa có'} tone={sum.pops > 0 ? 'gold' : undefined} />
        <Kpi label="Bot quay hũ" value={money(sum.botPlays)} sub={`bot cược ${compact(sum.botBet)} · trả ${compact(sum.botPaid)}`} />
      </div>

      <section className="sl-card">
        <div className="sl-ptitle">
          <h2>Cần xem</h2>
          <span className="sl-sub">
            {data?.reconcile ? `Đối soát gần nhất ${clock(data.reconcile.ranAt)} — ${data.reconcile.clean ? 'sạch' : data.reconcile.failed ? 'không chạy được' : `${data.reconcile.violations} vi phạm slot`}` : ''}
          </span>
        </div>
        {warnings.length === 0 ? (
          <p className="sl-empty">Không có gì bất thường.</p>
        ) : (
          <ul className="sl-warnings">
            {warnings.map((w, i) => (
              <li key={i} className={w.tone}>
                {w.text}
              </li>
            ))}
          </ul>
        )}
      </section>

      {FRAMES.filter((f) => tiles.some((t) => slotGame(t.gameId)?.frame === f.frame)).map((f) => (
        <section key={f.frame}>
          <h2 className="sl-h2">{f.name}</h2>
          <div className="sl-tiles">
            {tiles
              .filter((t) => slotGame(t.gameId)?.frame === f.frame)
              .map((t) => (
                <Tile key={t.gameId} tile={t} />
              ))}
          </div>
        </section>
      ))}
      <p className="sl-hint">
        Số tiền là của người thật (bot quay hũ tính riêng). Phiên cc30 tính theo ngày mở phiên; tiền trả của phiên còn dở sẽ tăng khi phiên đi
        tiếp. X2 tính khi phiên X2 kết thúc. RTP thực trên cả nguồn kết quả (rút, lệnh admin, auto thua) — trang Thống kê tách theo nguồn.
      </p>
    </div>
  )
}
