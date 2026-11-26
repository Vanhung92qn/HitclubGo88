import { useCallback, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  COMMAND_NAMES, Hero, HouseNet, Kpi, SPANS, SlotBadge, SpanPicker, Who, addDays, ago, compact, money, slotGame, spanDays, usePolled, vietnamToday,
} from './SlotParts'
import type { Span } from './SlotParts'
import type { SlotJump } from './SlotHistory'

// The Slot section's players (docs/THIET-KE-ADMIN-SLOT.md §5, V473): the people who played any of the seventeen games in a span of up to 31
// business days (the raw rows), the most put in first — their money, best win, pops, last play — and what they hold now (free spins, X2
// playing, sessions waiting). One opens game by game; from there, their history.

const PAGE = 50
const SHORT_SPANS = SPANS.filter((s) => s.span !== '90d' && s.span !== 'year')

function PlayerDrawer({ id, from, to, onClose, onJump, onExpired }: {
  id: number
  from: string
  to: string
  onClose: () => void
  onJump: (jump: SlotJump) => void
  onExpired: () => void
}): ReactNode {
  const [data, setData] = useState<api.SlotPlayerDetail | null>(null)
  const [error, setError] = useState('')
  useEffect(() => {
    let alive = true
    void api.getSlotPlayer(id, from, to).then((r) => {
      if (!alive) return
      if (r.ok) setData(r.value)
      else if (r.status === 401) onExpired()
      else setError('Không tải được.')
    })
    return () => {
      alive = false
    }
  }, [id, from, to, onExpired])

  return (
    <div className="sl-drawer" role="dialog" aria-modal="true" aria-label="Người chơi">
      <button type="button" className="sl-drawer-shade" aria-label="Đóng" onClick={onClose} />
      <aside className="sl-drawer-panel">
        <header className="sl-drawer-head">
          <div>
            <span className="sl-kicker">
              Người chơi #{id} · {from} → {to}
            </span>
            <h2>{data ? <Who username={data.player.username} displayName={data.player.displayName} test={data.player.test} /> : '…'}</h2>
          </div>
          <button type="button" className="sl-close" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {error ? <p className="sl-error">{error}</p> : null}
        {data ? (
          <>
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Game</th>
                  <th className="num">Lượt</th>
                  <th className="num">Cược</th>
                  <th className="num">Trả</th>
                  <th className="num">Nhà cái</th>
                  <th className="num">Thắng lớn nhất</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {data.games.map((g) => {
                  const game = slotGame(g.gameId)
                  return (
                    <tr key={g.gameId} className="sl-row" onClick={() => onJump({ q: data.player.username, gameId: g.gameId })} title="Mở lịch sử ở game này">
                      <td>
                        <span className="sl-game">
                          <SlotBadge game={game} size={24} /> {game?.name ?? g.gameId}
                        </span>
                      </td>
                      <td className="num">{money(g.plays)}</td>
                      <td className="num">{money(g.bet)}</td>
                      <td className="num">{money(g.paid)}</td>
                      <td className="num">
                        <HouseNet value={g.bet - g.paid} />
                      </td>
                      <td className="num">{money(g.best)}</td>
                      <td>
                        {g.pops > 0 ? <span className="sl-pill gold">Nổ {g.pops} · {compact(g.popped)}</span> : null}
                        {g.bonus > 0 ? <span className="sl-pill accent">{g.bonus} vòng thưởng</span> : null}
                        {g.free > 0 ? <span className="sl-pill">{g.free} lượt MP</span> : null}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
            {data.freeSpins.length > 0 ? (
              <p className="sl-callout">
                Lượt miễn phí đang giữ:{' '}
                {data.freeSpins.map((f) => `${slotGame(f.gameId)?.name ?? f.gameId} mức ${money(f.stake)}: ${f.remaining}`).join(' · ')}
              </p>
            ) : null}
            {data.gambles.map((g) => (
              <p key={g.id} className="sl-callout warn">
                X2 #{g.id} đang chơi ở {slotGame(g.gameId)?.name}: gốc {money(g.base)}, đang giữ {money(g.credit)} sau {g.step} lần lật (lượt #{g.spinId}).
              </p>
            ))}
            {data.sessions.map((s) => (
              <p key={s.id} className="sl-callout">
                Phiên #{s.id} {slotGame(s.gameId)?.name} đang dở ở bước {s.version}, chờ {COMMAND_NAMES[s.nextCommand ?? 0]} — cược {money(s.bet)}, đã trả{' '}
                {money(s.won)}.{' '}
                <button type="button" className="sl-link" onClick={() => onJump({ q: data.player.username, gameId: s.gameId, open: { family: 'cc30', id: s.id } })}>
                  Xem phiên
                </button>
              </p>
            ))}
          </>
        ) : !error ? (
          <p className="sl-empty">Đang tải…</p>
        ) : null}
      </aside>
    </div>
  )
}

export default function SlotPlayers({ onExpired, onJump }: { onExpired: () => void; onJump: (jump: SlotJump) => void }): ReactNode {
  const today = vietnamToday()
  const [span, setSpan] = useState<Span>('today')
  const [custom, setCustom] = useState({ from: today, to: today })
  const [q, setQ] = useState('')
  const [offset, setOffset] = useState(0)
  const [open, setOpen] = useState<number | null>(null)
  const { from, to } = spanDays(span, today, custom)
  const key = `${from}:${to}:${q.trim()}:${offset}`
  const load = useCallback(() => api.getSlotPlayers(from, to, q.trim(), offset, PAGE), [key])
  const { data, error } = usePolled(load, 0, key, onExpired)

  const lines = data?.page.lines ?? []
  const sum = lines.reduce((s, l) => ({ bet: s.bet + l.bet, paid: s.paid + l.paid }), { bet: 0, paid: 0 })
  return (
    <div className="sl">
      <Hero kicker={`${from} → ${to} · 30 ngày gần nhất (lượt thô)`} title="Người chơi">
        <input className="sl-scope" type="search" placeholder="Tìm tên, tên hiển thị, số" value={q} maxLength={64} onChange={(e) => { setQ(e.target.value); setOffset(0) }} />
      </Hero>
      <SpanPicker span={span} custom={custom} onSpan={(s) => { setSpan(s); setOffset(0) }} onCustom={setCustom} spans={SHORT_SPANS} min={addDays(today, -30)} />
      {error ? <p className="sl-error">{error}</p> : null}

      <div className="sl-kpis">
        <Kpi label="Người chơi" value={money(data?.page.total ?? 0)} />
        <Kpi label="Cược (trang này)" value={money(sum.bet)} />
        <Kpi label="Nhà cái giữ (trang này)" value={<HouseNet value={sum.bet - sum.paid} big />} />
      </div>

      <section className="sl-card">
        {!data ? (
          <p className="sl-empty">Đang tải…</p>
        ) : lines.length === 0 ? (
          <p className="sl-empty">Không có người chơi nào.</p>
        ) : (
          <div className="sl-table-wrap">
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Người chơi</th>
                  <th>Game</th>
                  <th className="num">Lượt</th>
                  <th className="num">Cược</th>
                  <th className="num">Trả</th>
                  <th className="num">Nhà cái</th>
                  <th className="num">Thắng lớn nhất</th>
                  <th>Đang giữ</th>
                  <th>Lần cuối</th>
                </tr>
              </thead>
              <tbody>
                {lines.map((l) => (
                  <tr key={l.playerId} className="sl-row" onClick={() => setOpen(l.playerId)}>
                    <td>
                      <Who username={l.username} displayName={l.displayName} test={l.test} />
                    </td>
                    <td>
                      <span className="sl-badges">
                        {l.games.map((id) => (
                          <SlotBadge key={id} game={slotGame(id)} size={22} />
                        ))}
                      </span>
                    </td>
                    <td className="num">{money(l.plays)}</td>
                    <td className="num">{money(l.bet)}</td>
                    <td className="num">{money(l.paid)}</td>
                    <td className="num">
                      <HouseNet value={l.bet - l.paid} />
                    </td>
                    <td className="num">
                      {money(l.best)}
                      {l.pops > 0 ? <span className="sl-pill gold">Nổ {l.pops}</span> : null}
                    </td>
                    <td>
                      {l.freeSpinsHeld > 0 ? <span className="sl-pill">{l.freeSpinsHeld} lượt MP</span> : null}
                      {l.gamblesPlaying > 0 ? <span className="sl-pill warn">X2 đang chơi</span> : null}
                      {l.sessionsOpen > 0 ? <span className="sl-pill accent">{l.sessionsOpen} phiên dở</span> : null}
                    </td>
                    <td className="sl-sub">{ago(l.lastAt, new Date().toISOString())}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {data && data.page.total > PAGE ? (
          <div className="sl-pager">
            <button type="button" disabled={offset === 0} onClick={() => setOffset(Math.max(0, offset - PAGE))}>
              ← Trước
            </button>
            <span className="sl-sub">
              {offset + 1}–{Math.min(offset + PAGE, data.page.total)} / {money(data.page.total)}
            </span>
            <button type="button" disabled={offset + PAGE >= data.page.total} onClick={() => setOffset(offset + PAGE)}>
              Sau →
            </button>
          </div>
        ) : null}
      </section>
      {open !== null ? (
        <PlayerDrawer id={open} from={from} to={to} onClose={() => setOpen(null)} onJump={(j) => { setOpen(null); onJump(j) }} onExpired={onExpired} />
      ) : null}
    </div>
  )
}
