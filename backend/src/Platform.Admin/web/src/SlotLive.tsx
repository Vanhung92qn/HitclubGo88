import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  Hero, HouseNet, Kpi, LiveDot, SOURCE_NAMES, ScopePicker, SlotBadge, SpinGrid, Who, ago, compact, inScope, money, slotGame, usePolled,
} from './SlotParts'
import type { Scope } from './SlotParts'
import type { SlotJump } from './SlotHistory'

// The Slot section's "Đang chơi" (docs/THIET-KE-ADMIN-SLOT.md §5, V470): every person who played a slot game in the last five minutes,
// newest first — their business day in that game (what they put in, were paid, their net) and their last spins. Bots are only counted.
// Polled every 5 s.
const POLL_MS = 5000

function LastPlay({ player }: { player: api.SlotNowPlayer }): ReactNode {
  const game = slotGame(player.gameId)
  const last = player.recent?.[0]
  if (!game || !last) {
    return null
  }

  const paid = last.won + last.bonusWon + last.jackpotWon
  return (
    <div className="sl-last">
      <SpinGrid game={game} symbols={last.symbols} />
      <div className="sl-last-cap">
        <span>{last.free ? 'Lượt miễn phí' : `Cược ${money(last.bet)}`}</span>
        <b className={paid > 0 ? 'sl-win' : ''}>{paid > 0 ? `+${money(paid)}` : 'không trúng'}</b>
        {last.jackpotWon > 0 ? <span className="sl-pill gold">Nổ hũ {compact(last.jackpotWon)}</span> : null}
        {last.source !== 1 ? <span className="sl-pill warn">{SOURCE_NAMES[last.source]}</span> : null}
      </div>
      <div className="sl-strip" title="Các lượt hôm nay, mới nhất trước">
        {(player.recent ?? []).map((s) => {
          const won = s.won + s.bonusWon + s.jackpotWon
          return <i key={s.id} className={s.jackpotWon > 0 ? 'pop' : won > s.bet ? 'win' : won > 0 ? 'part' : 'lose'} title={`${money(s.bet)} → ${money(won)}`} />
        })}
      </div>
    </div>
  )
}

export default function SlotLive({ onExpired, onJump }: { onExpired: () => void; onJump: (jump: SlotJump) => void }): ReactNode {
  const load = useCallback(() => api.getSlotLive(), [])
  const { data, error, at } = usePolled(load, POLL_MS, 'live', onExpired)
  const [scope, setScope] = useState<Scope>({ kind: 'all' })
  const players = (data?.live.players ?? []).filter((p) => inScope(scope, p.gameId))
  const bots = Object.entries(data?.live.botsByGame ?? {}).filter(([id]) => inScope(scope, Number(id)))
  const day = players.reduce((s, p) => ({ bet: s.bet + p.day.bet, paid: s.paid + p.day.paid }), { bet: 0, paid: 0 })
  const open = players.filter((p) => p.session?.open).length

  return (
    <div className="sl">
      <Hero kicker={`Ai đang quay trong 5 phút qua · hôm nay ${data?.today ?? ''}`} title="Đang chơi">
        <ScopePicker scope={scope} onPick={setScope} />
        <LiveDot at={at} />
      </Hero>
      {error ? <p className="sl-error">{error}</p> : null}

      <div className="sl-kpis">
        <Kpi label="Người đang chơi" value={money(new Set(players.map((p) => p.playerId)).size)} sub={`${players.length} người × game`} tone={players.length > 0 ? 'live' : undefined} />
        <Kpi label="Họ cược hôm nay" value={money(day.bet)} sub={`trả ${money(day.paid)}`} />
        <Kpi label="Nhà cái giữ với họ" value={<HouseNet value={day.bet - day.paid} big />} tone={day.bet - day.paid >= 0 ? 'up' : 'down'} />
        <Kpi label="Phiên cc30 đang dở" value={money(open)} />
        <Kpi label="Bot đang quay" value={money(bots.reduce((s, [, n]) => s + n, 0))} sub={bots.map(([id, n]) => `${slotGame(Number(id))?.name ?? id} ${n}`).join(' · ') || 'không có'} />
      </div>

      {players.length === 0 ? (
        <section className="sl-card">
          <p className="sl-empty">{data ? 'Không có người thật nào quay trong 5 phút qua.' : 'Đang tải…'}</p>
        </section>
      ) : (
        <div className="sl-players">
          {players.map((p) => {
            const game = slotGame(p.gameId)
            return (
              <div
                key={`${p.playerId}:${p.gameId}`}
                className={`sl-player${p.session?.open ? ' open' : ''}`}
                role="button"
                tabIndex={0}
                title="Mở lịch sử của người này ở game này"
                onClick={() => onJump({ q: p.username, gameId: p.gameId, open: p.recent?.[0] ? { family: 'spin', id: p.recent[0].id } : undefined })}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') onJump({ q: p.username, gameId: p.gameId })
                }}
              >
                <div className="sl-player-head">
                  <SlotBadge game={game} size={34} />
                  <div>
                    <Who username={p.username} displayName={p.displayName} test={p.test} />
                    <div className="sl-sub">
                      {game?.name ?? p.gameId} · {data ? ago(p.lastAt, data.now) : ''}
                    </div>
                  </div>
                  <div className="sl-player-day">
                    <span className="sl-kicker">Hôm nay ở game này</span>
                    <span>
                      {money(p.day.plays)} {p.family === 'cc30' ? 'phiên' : 'lượt'} · cược {compact(p.day.bet)} · trả {compact(p.day.paid)}
                    </span>
                    <span>
                      Nhà cái <HouseNet value={p.day.bet - p.day.paid} />
                    </span>
                  </div>
                </div>
                <LastPlay player={p} />
              </div>
            )
          })}
        </div>
      )}
      <p className="sl-hint">
        Màu theo nhà cái: xanh nhà cái giữ được, đỏ nhà cái mất (người chơi lời).
      </p>
    </div>
  )
}
