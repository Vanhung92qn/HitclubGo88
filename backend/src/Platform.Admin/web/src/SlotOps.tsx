import { useCallback, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { COMMAND_NAMES, Hero, Kpi, LiveDot, SOURCE_NAMES, SlotBadge, ago, clock, compact, money, slotGame, usePolled } from './SlotParts'
import { AheadView } from './SlotAhead'
import { SlotReplay } from './SlotReplay'
import type { ReplayTarget } from './SlotReplay'

// The Slot section's operations (docs/THIET-KE-ADMIN-SLOT.md §5, §7; V474): the cc30 sessions waiting — each with what the server drew
// ahead and the player has not seen (S3) — the gambles playing, the free spins players hold, the orders waiting (an old one marked), the
// newest reconciliation runs' slot violations and notices, the games' switches and their history.

const POLL_MS = 10_000

export default function SlotOps({ onExpired }: { onExpired: () => void }): ReactNode {
  const load = useCallback(() => api.getSlotOperations(), [])
  const { data, error, at } = usePolled(load, POLL_MS, 'ops', onExpired)
  const [ahead, setAhead] = useState<Record<number, api.SlotAheadLine>>({})
  const [open, setOpen] = useState<ReplayTarget | null>(null)

  const ops = data?.operations
  const ids = (ops?.sessions.lines ?? []).map((s) => s.id)
  const idKey = ids.join(',')
  useEffect(() => {
    if (ids.length === 0) {
      setAhead({})
      return
    }
    let alive = true
    void api.getSlotAhead(ids).then((r) => {
      if (!alive) return
      if (r.ok) setAhead(Object.fromEntries(r.value.map((a) => [a.id, a])))
      else if (r.status === 401) onExpired()
    })
    return () => {
      alive = false
    }
    // The sessions shown decide what to read; their ids are the key.
  }, [idKey, at])

  const now = data?.now ?? new Date().toISOString()
  const slotLines = (lines: { check: string; detail: string }[]): { check: string; detail: string }[] => lines.filter((v) => /slot/i.test(v.check))
  return (
    <div className="sl">
      <Hero kicker="Phiên chờ, X2, lượt miễn phí, lệnh, đối soát, công tắc" title="Vận hành">
        <LiveDot at={at} />
      </Hero>
      {error ? <p className="sl-error">{error}</p> : null}

      <div className="sl-kpis">
        <Kpi label="Phiên cc30 đang dở" value={money(ops?.sessions.open ?? 0)} sub={`${ops?.sessions.waiting ?? 0} chờ quá 1 giờ`} tone={(ops?.sessions.waiting ?? 0) > 0 ? 'down' : undefined} />
        <Kpi label="X2 đang chơi" value={money(ops?.gambles.length ?? 0)} sub={`giữ ${compact((ops?.gambles ?? []).reduce((s, g) => s + g.credit, 0))}`} />
        <Kpi label="Lượt miễn phí người chơi giữ" value={money((ops?.freeSpins.byGame ?? []).reduce((s, g) => s + g.remaining, 0))} sub={`${(ops?.freeSpins.byGame ?? []).reduce((s, g) => s + g.players, 0)} người`} />
        <Kpi label="Lệnh admin đang chờ" value={money(ops?.orders.length ?? 0)} sub={`${(ops?.orders ?? []).filter((o) => o.old).length} lệnh chờ quá 1 ngày`} />
      </div>

      <section className="sl-card">
        <h2 className="sl-h2">Phiên cc30 đang dở</h2>
        {(ops?.sessions.lines ?? []).length === 0 ? (
          <p className="sl-empty">Không có phiên nào đang dở.</p>
        ) : (
          <div className="sl-sessions">
            {ops!.sessions.lines.map((s) => {
              const game = slotGame(s.gameId)
              const old = Date.parse(now) - Date.parse(s.steppedAt) > 3_600_000
              return (
                <div key={s.id} className={`sl-session${old ? ' old' : ''}`}>
                  <div className="sl-player-head">
                    <SlotBadge game={game} size={32} />
                    <div>
                      <b>{game?.name}</b> · phiên #{s.id}{' '}
                      <button type="button" className="sl-link" onClick={() => setOpen({ family: 'cc30', id: s.id })}>
                        xem lại
                      </button>
                      <div className="sl-sub">
                        {s.displayName || s.username} · {game?.version?.levels[s.betLevel - 1] ?? s.betLevel} · cược {money(s.bet)} · đã trả {money(s.won)} · bước {s.version}, chờ{' '}
                        {COMMAND_NAMES[s.nextCommand ?? 0]} · {ago(s.steppedAt, now)}
                        {s.source !== 1 ? ` · ${SOURCE_NAMES[s.source]}` : ''}
                      </div>
                    </div>
                  </div>
                  {ahead[s.id] ? <AheadView gameId={s.gameId} state={ahead[s.id].state} /> : <span className="sl-sub">Đang đọc phần rút sẵn…</span>}
                </div>
              )
            })}
          </div>
        )}
      </section>

      <div className="sl-two">
        <section className="sl-card">
          <h2 className="sl-h2">X2 đang chơi</h2>
          {(ops?.gambles ?? []).length === 0 ? (
            <p className="sl-empty">Không có.</p>
          ) : (
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Game</th>
                  <th>Người chơi</th>
                  <th className="num">Gốc</th>
                  <th className="num">Đang giữ</th>
                  <th className="num">Lần lật</th>
                  <th>Lần cuối</th>
                </tr>
              </thead>
              <tbody>
                {ops!.gambles.map((g) => (
                  <tr key={g.id} className="sl-row" onClick={() => setOpen({ family: 'spin', id: g.spinId })}>
                    <td>{slotGame(g.gameId)?.name}</td>
                    <td>{g.username}</td>
                    <td className="num">{money(g.base)}</td>
                    <td className="num">{money(g.credit)}</td>
                    <td className="num">{g.step}</td>
                    <td className={Date.parse(now) - Date.parse(g.lastStepAt) > 600_000 ? 'sl-off' : 'sl-sub'}>{ago(g.lastStepAt, now)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="sl-card">
          <h2 className="sl-h2">Lượt miễn phí người chơi giữ</h2>
          {(ops?.freeSpins.holders ?? []).length === 0 ? (
            <p className="sl-empty">Không ai giữ lượt miễn phí.</p>
          ) : (
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Người chơi</th>
                  <th>Game</th>
                  <th className="num">Mức</th>
                  <th className="num">Còn</th>
                  <th>Từ</th>
                </tr>
              </thead>
              <tbody>
                {ops!.freeSpins.holders.map((f) => (
                  <tr key={`${f.playerId}:${f.gameId}:${f.stake}`}>
                    <td>{f.username}</td>
                    <td>{slotGame(f.gameId)?.name}</td>
                    <td className="num">{money(f.stake)}</td>
                    <td className="num">{f.remaining}</td>
                    <td className="sl-sub">{ago(f.changedAt, now)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      </div>

      <section className="sl-card">
        <h2 className="sl-h2">Lệnh admin đang chờ</h2>
        {(ops?.orders ?? []).length === 0 ? (
          <p className="sl-empty">Không có lệnh nào đang chờ.</p>
        ) : (
          <table className="sl-table">
            <thead>
              <tr>
                <th>Game</th>
                <th>Người chơi</th>
                <th>Lệnh</th>
                <th>Người đặt</th>
                <th>Đặt lúc</th>
              </tr>
            </thead>
            <tbody>
              {ops!.orders.map((o) => {
                const game = slotGame(o.gameId)
                const option = o.kind !== null ? game?.version?.options.find((x) => x.kind === o.kind && (x.tier === o.tier || x.tier === 'choose' || x.tier === null)) : undefined
                return (
                  <tr key={`${o.family}:${o.id}`} className={o.old ? 'sl-bad' : undefined}>
                    <td>{game?.name}</td>
                    <td>{o.username}</td>
                    <td>
                      {o.what === 'pop' ? 'Nổ hũ' : o.what === 'symbols' ? 'Đặt ký hiệu' : option?.name ?? `loại ${o.kind}`}
                      {o.tier ? ` · ${game?.version?.tiers.find((t) => t.tier === o.tier)?.name ?? o.tier}` : ''}
                    </td>
                    <td>{o.createdBy}</td>
                    <td className="sl-sub">
                      {ago(o.createdAt, now)}
                      {o.old ? <span className="sl-pill warn">quá 1 ngày</span> : null}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        )}
      </section>

      <div className="sl-two">
        <section className="sl-card">
          <h2 className="sl-h2">Đối soát gần nhất (phép kiểm slot)</h2>
          {(data?.reconcile ?? []).length === 0 ? (
            <p className="sl-empty">Chưa có lượt đối soát nào được lưu.</p>
          ) : (
            <ul className="sl-runs">
              {data!.reconcile.map((r) => {
                const lines = slotLines(r.violations)
                const notices = r.notices.filter((n) => /slot/i.test(n.detail))
                return (
                  <li key={r.ranAt} className={r.failed ? 'bad' : lines.length > 0 ? 'bad' : 'ok'}>
                    <b>{clock(r.ranAt)}</b> {new Date(r.ranAt).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })} —{' '}
                    {r.failed ? `không chạy được (${r.failed})` : lines.length > 0 ? `${lines.length} vi phạm slot` : 'slot sạch'}
                    {notices.length > 0 ? ` · ${notices.length} thông báo` : ''}
                    {lines.slice(0, 5).map((v, i) => (
                      <div key={i} className="sl-sub">
                        {v.check}: {v.detail}
                      </div>
                    ))}
                    {notices.slice(0, 3).map((n, i) => (
                      <div key={`n${i}`} className="sl-sub">
                        {n.detail}
                      </div>
                    ))}
                  </li>
                )
              })}
            </ul>
          )}
        </section>
        <section className="sl-card">
          <h2 className="sl-h2">Công tắc 17 game</h2>
          <table className="sl-table">
            <tbody>
              {(ops?.switches ?? []).map((s) => (
                <tr key={s.gameId}>
                  <td>
                    <span className="sl-game">
                      <SlotBadge game={slotGame(s.gameId)} size={22} /> {slotGame(s.gameId)?.name ?? s.gameId}
                    </span>
                  </td>
                  <td>
                    <span className={`sl-pill ${s.open ? 'ok' : 'off'}`}>{s.open ? 'Mở' : 'Đóng'}</span>
                  </td>
                  <td className="sl-sub">
                    {s.changedAt ? `${ago(s.changedAt, now)} · ${s.changedBy ?? ''}` : ''}
                    {s.note ? ` · ${s.note}` : ''}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {(data?.switchLog ?? []).length > 0 ? (
            <>
              <h3 className="sl-h2">Lịch sử bật/tắt từ trang admin</h3>
              <ul className="sl-runs">
                {data!.switchLog.map((e, i) => (
                  <li key={i}>
                    <b>{clock(e.at)}</b> {new Date(e.at).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })} · {e.action} · {slotGame(Number(e.target.split(':')[1]))?.name ?? e.target} ·{' '}
                    {e.actor ?? ''}
                  </li>
                ))}
              </ul>
            </>
          ) : null}
        </section>
      </div>
      {open ? <SlotReplay target={open} onClose={() => setOpen(null)} onOpen={setOpen} onExpired={onExpired} /> : null}
    </div>
  )
}
