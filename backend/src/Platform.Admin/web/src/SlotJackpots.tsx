import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  FRAMES, Hero, Kpi, SOURCE_NAMES, ScopePicker, SlotBadge, SpanPicker, addDays, clock, compact, inScope, money, slotGame, spanDays, usePolled, vietnamToday,
} from './SlotParts'
import type { Scope, Span } from './SlotParts'
import { SlotReplay } from './SlotReplay'
import type { ReplayTarget } from './SlotReplay'

// The Slot section's jackpots (docs/THIET-KE-ADMIN-SLOT.md §5, V474): every pool of the seventeen games as the ledger holds it (real money),
// its seed, share and last pop; the real pops of a span (up to 31 days: the raw rows); what each game fed its pools and what the house added
// to bring them back to their seeds. A game's virtual board (pops shown in its history popup that never happened, V350) is said apart.

const POLL_MS = 10_000
const SHORT = [{ span: 'today' as Span, name: 'Hôm nay' }, { span: '7d' as Span, name: '7 ngày' }, { span: '30d' as Span, name: '30 ngày' }, { span: 'custom' as Span, name: 'Tuỳ chọn' }]

function levelName(gameId: number, family: 'spin' | 'cc30', level: number): string {
  return family === 'spin' ? money(level) : slotGame(gameId)?.version?.levels[level - 1] ?? `mức ${level}`
}

function tierName(gameId: number, tier: number | null): string {
  if (tier === null) return 'Hũ'
  return slotGame(gameId)?.version?.tiers.find((t) => t.tier === tier)?.name ?? `tầng ${tier}`
}

export default function SlotJackpots({ onExpired }: { onExpired: () => void }): ReactNode {
  const today = vietnamToday()
  const [span, setSpan] = useState<Span>('7d')
  const [custom, setCustom] = useState({ from: today, to: today })
  const [scope, setScope] = useState<Scope>({ kind: 'all' })
  const [open, setOpen] = useState<ReplayTarget | null>(null)
  const { from, to } = spanDays(span, today, custom)
  // A custom range picked days ago asks from the oldest day the compaction leaves whole (30 before today) at the earliest — the server
  // answers no day before it — so the page keeps reading when left open; the quick spans move with today already.
  const load = useCallback(() => {
    const oldest = addDays(vietnamToday(), -30)
    return api.getSlotJackpots(from < oldest ? oldest : from, to)
  }, [from, to])
  const { data, error } = usePolled(load, POLL_MS, `${from}:${to}`, onExpired)

  const j = data?.jackpots
  const pools = (j?.pools ?? []).filter((p) => inScope(scope, p.gameId))
  const pops = (j?.pops ?? []).filter((p) => inScope(scope, p.gameId))
  const feeds = (j?.feeds ?? []).filter((f) => inScope(scope, f.gameId))
  const held = pools.reduce((s, p) => s + p.amount, 0)
  const fed = feeds.reduce((s, f) => s + f.contribution, 0)
  const topUp = feeds.reduce((s, f) => s + f.topUp, 0)
  const popped = pops.filter((p) => !p.bot).reduce((s, p) => s + p.amount + p.boost, 0)
  const under = pools.filter((p) => p.balance !== null && p.balance < p.seed).length
  const games = [...new Set(pools.map((p) => p.gameId))]

  return (
    <div className="sl">
      <Hero kicker={`Hũ thật của 17 game · nổ hũ ${from} → ${to}`} title="Hũ">
        <ScopePicker scope={scope} onPick={setScope} />
      </Hero>
      <SpanPicker span={span} custom={custom} onSpan={setSpan} onCustom={setCustom} spans={SHORT} min={addDays(today, -30)} />
      {error ? <p className="sl-error">{error}</p> : null}

      <div className="sl-kpis">
        <Kpi label="Các hũ đang giữ" value={compact(held)} sub={`${pools.length} hũ · ${under > 0 ? `${under} dưới mầm` : 'không hũ nào dưới mầm'}`} tone={under > 0 ? 'down' : 'gold'} />
        <Kpi label="Người thật trúng hũ" value={compact(popped)} sub={`${pops.filter((p) => !p.bot).length} lần nổ trong kỳ`} tone={popped > 0 ? 'gold' : undefined} />
        <Kpi label="Lượt góp vào hũ" value={compact(fed)} sub="phần trích từ tiền cược" />
        <Kpi label="Nhà cái bù hũ" value={compact(topUp)} sub="đưa hũ về mầm sau khi nổ" />
      </div>

      {FRAMES.map((f) => {
        const ids = games.filter((id) => slotGame(id)?.frame === f.frame)
        if (ids.length === 0) return null
        return (
          <section key={f.frame} className="sl-card">
            <h2 className="sl-h2">{f.name}</h2>
            <div className="sl-pools">
              {ids.map((id) => {
                const game = slotGame(id)
                const mine = pools.filter((p) => p.gameId === id)
                return (
                  <div key={id} className="sl-poolgame">
                    <div className="sl-game">
                      <SlotBadge game={game} size={30} />
                      <b>{game?.name}</b>
                      {j?.virtual[String(id)] ? <span className="sl-pill accent">Lịch sử hũ ảo BẬT</span> : null}
                    </div>
                    <table className="sl-table">
                      <thead>
                        <tr>
                          <th>Mức</th>
                          <th>Hũ</th>
                          <th className="num">Đang giữ</th>
                          <th className="num">Mầm</th>
                          <th className="num">Góp</th>
                          <th>Lần nổ gần nhất</th>
                        </tr>
                      </thead>
                      <tbody>
                        {mine.map((p) => (
                          <tr key={`${p.level}:${p.tier ?? 0}`} className={p.balance !== null && p.balance < p.seed ? 'sl-bad' : undefined}>
                            <td>{levelName(id, p.family, p.level)}</td>
                            <td>{tierName(id, p.tier)}</td>
                            <td className="num sl-goldtext">{money(p.amount)}</td>
                            <td className="num">{money(p.seed)}</td>
                            <td className="num">{(p.contributionBp / 100).toFixed(2).replace('.', ',')}%</td>
                            <td className="sl-sub">{p.lastPopAt ? `${clock(p.lastPopAt)} ${new Date(p.lastPopAt).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })} · ${compact(p.lastPopAmount ?? 0)}` : 'chưa nổ (trong 30 ngày)'}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )
              })}
            </div>
          </section>
        )
      })}

      <section className="sl-card">
        <div className="sl-ptitle">
          <h2>Lịch sử nổ hũ (thật)</h2>
          <span className="sl-sub">Nổ hũ ảo (bảng ảo) chỉ hiện trong popup lịch sử của game, không có tiền, không nằm ở đây.</span>
        </div>
        {pops.length === 0 ? (
          <p className="sl-empty">{data ? 'Không có lần nổ nào trong kỳ.' : 'Đang tải…'}</p>
        ) : (
          <div className="sl-table-wrap">
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Lúc</th>
                  <th>Game</th>
                  <th>Người chơi</th>
                  <th>Mức · hũ</th>
                  <th className="num">Tiền hũ</th>
                  <th className="num">Thưởng Thêm</th>
                  <th>Nguồn</th>
                </tr>
              </thead>
              <tbody>
                {pops.map((p) => (
                  <tr key={`${p.family}:${p.id}:${p.tier ?? 0}:${p.at}`} className="sl-row" onClick={() => setOpen({ family: p.family, id: p.id })}>
                    <td className="sl-mono">
                      {clock(p.at)} <span className="sl-sub">{new Date(p.at).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}</span>
                    </td>
                    <td>
                      <span className="sl-game">
                        <SlotBadge game={slotGame(p.gameId)} size={22} /> {slotGame(p.gameId)?.name}
                      </span>
                    </td>
                    <td>
                      <b>{p.displayName || p.username}</b>
                      {p.bot ? <span className="sl-pill bot">BOT</span> : null}
                      {p.test ? <span className="sl-pill test">TEST</span> : null}
                    </td>
                    <td>
                      {levelName(p.gameId, p.family, p.level)} · {tierName(p.gameId, p.tier)}
                    </td>
                    <td className="num sl-goldtext">{money(p.amount)}</td>
                    <td className="num">{p.boost > 0 ? money(p.boost) : '—'}</td>
                    <td>
                      <span className={`sl-pill${p.source === 1 ? '' : ' warn'}`}>{SOURCE_NAMES[p.source]}</span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
      {open ? <SlotReplay target={open} onClose={() => setOpen(null)} onOpen={setOpen} onExpired={onExpired} /> : null}
    </div>
  )
}
