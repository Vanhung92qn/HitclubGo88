import { useCallback, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { Hero, HouseNet, Kpi, SOURCE_NAMES, ScopePicker, SLOT_GAMES, SlotBadge, addDays, clock, compact, inScope, money, slotGame, vietnamToday } from './SlotParts'
import type { Scope } from './SlotParts'
import { SlotReplay } from './SlotReplay'
import type { ReplayTarget } from './SlotReplay'

// The Slot section's history (docs/THIET-KE-ADMIN-SLOT.md §5, V471): every spin and session of up to 31 business days (what the compaction
// leaves), newest first, by game, player, level, where the outcome came from, bots, pops and what it paid; a line opens its replay.

export interface SlotJump {
  q?: string
  gameId?: number
  open?: ReplayTarget
}

const PAGE = 50

function levelName(line: api.SlotPlayLine): string {
  const game = slotGame(line.gameId)
  if (line.family === 'spin') return money(line.level)
  return game?.version?.levels[line.level - 1] ?? `mức ${line.level}`
}

function Tags({ line }: { line: api.SlotPlayLine }): ReactNode {
  const x = line.extra
  return (
    <span className="sl-tags">
      {x.free ? <span className="sl-pill">Miễn phí</span> : null}
      {(x.freeSpinsWon ?? 0) > 0 ? <span className="sl-pill accent">+{x.freeSpinsWon} lượt MP</span> : null}
      {x.bonus ? <span className="sl-pill accent">Vòng thưởng</span> : null}
      {x.gamble ? <span className="sl-pill">X2</span> : null}
      {line.pops > 0 ? <span className="sl-pill gold">Nổ hũ {compact(line.popped)}</span> : null}
      {line.family === 'cc30' ? <span className="sl-pill">{x.steps} bước</span> : null}
      {x.open ? <span className="sl-pill accent">Đang dở</span> : null}
      {line.source !== 1 ? <span className="sl-pill warn">{SOURCE_NAMES[line.source]}</span> : null}
    </span>
  )
}

export default function SlotHistory({ onExpired, jump }: { onExpired: () => void; jump?: SlotJump | null }): ReactNode {
  const [scope, setScope] = useState<Scope>(jump?.gameId ? { kind: 'game', id: jump.gameId } : { kind: 'all' })
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [q, setQ] = useState(jump?.q ?? '')
  const [level, setLevel] = useState('')
  const [source, setSource] = useState('')
  const [pops, setPops] = useState(false)
  const [least, setLeast] = useState('')
  const [offset, setOffset] = useState(0)
  const [data, setData] = useState<api.SlotPlays | null>(null)
  const [error, setError] = useState('')
  const [open, setOpen] = useState<ReplayTarget | null>(jump?.open ?? null)

  const single = scope.kind === 'game' ? slotGame(scope.id) : undefined
  const games = scope.kind === 'all' ? undefined : SLOT_GAMES.filter((g) => inScope(scope, g.id)).map((g) => g.id)

  const load = useCallback(() => {
    setError('')
    void api
      .getSlotPlays({
        from: from || (to ? to : ''),
        to: to || from,
        games,
        q: q.trim() || undefined,
        level: single && level !== '' ? Number(level) : undefined,
        source: source === '' || source === 'bot' ? undefined : Number(source),
        bots: source === 'bot',
        pops,
        least: least === '' ? undefined : Number(least),
        offset,
        limit: PAGE,
      })
      .then((r) => {
        if (r.ok) {
          setData(r.value)
          if (!from) setFrom(r.value.from)
          if (!to) setTo(r.value.to)
        } else if (r.status === 401) onExpired()
        else setError(r.status === 400 ? 'Bộ lọc không hợp lệ: chỉ xem được 30 ngày gần nhất.' : 'Không tải được.')
      })
  }, [from, to, JSON.stringify(games), q, level, source, pops, least, offset, single?.id, onExpired])

  useEffect(() => {
    load()
  }, [load])

  const page = data?.page
  const sums = page?.sums
  return (
    <div className="sl">
      <Hero kicker="Mọi lượt quay và phiên cc30 · 30 ngày gần nhất (lượt cũ hơn đã nén)" title="Lịch sử lượt / phiên">
        <ScopePicker scope={scope} onPick={(s) => { setScope(s); setLevel(''); setOffset(0) }} />
      </Hero>

      <section className="sl-card sl-filters">
        <label>
          <span className="sl-kicker">Từ ngày</span>
          <input type="date" min={addDays(vietnamToday(), -30)} value={from} onChange={(e) => { setFrom(e.target.value); setOffset(0) }} />
        </label>
        <label>
          <span className="sl-kicker">Đến ngày</span>
          <input type="date" min={addDays(vietnamToday(), -30)} value={to} onChange={(e) => { setTo(e.target.value); setOffset(0) }} />
        </label>
        <label>
          <span className="sl-kicker">Người chơi</span>
          <input type="search" placeholder="tên, tên hiển thị, số" value={q} maxLength={64} onChange={(e) => { setQ(e.target.value); setOffset(0) }} />
        </label>
        <label>
          <span className="sl-kicker">Mức cược</span>
          <select value={level} disabled={!single} onChange={(e) => { setLevel(e.target.value); setOffset(0) }}>
            <option value="">{single ? 'Mọi mức' : 'Chọn một game trước'}</option>
            {single?.family === 'spin'
              ? [100, 1000, 10000].map((s) => (
                  <option key={s} value={s}>
                    {money(s)}
                  </option>
                ))
              : single?.version?.levels.map((name, i) => (
                  <option key={i} value={i + 1}>
                    {name}
                  </option>
                ))}
          </select>
        </label>
        <label>
          <span className="sl-kicker">Nguồn</span>
          <select value={source} onChange={(e) => { setSource(e.target.value); setOffset(0) }}>
            <option value="">Người thật — mọi nguồn</option>
            <option value="1">Rút (RNG)</option>
            <option value="2">Lệnh admin</option>
            <option value="3">Auto thua</option>
            <option value="bot">Bot quay hũ</option>
          </select>
        </label>
        <label>
          <span className="sl-kicker">Trả ít nhất</span>
          <input type="number" min={0} step={1000} value={least} onChange={(e) => { setLeast(e.target.value); setOffset(0) }} />
        </label>
        <label className="sl-check">
          <input type="checkbox" checked={pops} onChange={(e) => { setPops(e.target.checked); setOffset(0) }} />
          Chỉ nổ hũ
        </label>
      </section>
      {error ? <p className="sl-error">{error}</p> : null}

      <div className="sl-kpis">
        <Kpi label="Số dòng" value={money(page?.total ?? 0)} sub={data ? `${data.from} → ${data.to}` : ''} />
        <Kpi label="Cược" value={money(sums?.bet ?? 0)} />
        <Kpi label="Trả" value={money(sums?.paid ?? 0)} />
        <Kpi label="Nhà cái giữ" value={<HouseNet value={(sums?.bet ?? 0) - (sums?.paid ?? 0)} big />} />
        <Kpi label="Nổ hũ" value={money(sums?.pops ?? 0)} tone={(sums?.pops ?? 0) > 0 ? 'gold' : undefined} />
      </div>

      <section className="sl-card">
        {!page ? (
          <p className="sl-empty">Đang tải…</p>
        ) : page.lines.length === 0 ? (
          <p className="sl-empty">Không có lượt / phiên nào khớp bộ lọc.</p>
        ) : (
          <div className="sl-table-wrap">
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Lúc</th>
                  <th>Game</th>
                  <th>Người chơi</th>
                  <th>Mức</th>
                  <th className="num">Cược</th>
                  <th className="num">Trả</th>
                  <th className="num">Nhà cái</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {page.lines.map((line) => {
                  const game = slotGame(line.gameId)
                  return (
                    <tr key={`${line.family}:${line.id}`} className="sl-row" onClick={() => setOpen({ family: line.family, id: line.id })}>
                      <td>
                        <span className="sl-mono">{clock(line.at)}</span>
                        <span className="sl-sub"> {new Date(line.at).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}</span>
                      </td>
                      <td>
                        <span className="sl-game">
                          <SlotBadge game={game} size={24} /> {game?.name ?? line.gameId}
                        </span>
                      </td>
                      <td>
                        <b>{line.displayName || line.username}</b>
                        {line.test ? <span className="sl-pill test">TEST</span> : null}
                        {line.bot ? <span className="sl-pill bot">BOT</span> : null}
                      </td>
                      <td>{levelName(line)}</td>
                      <td className="num">{money(line.bet)}</td>
                      <td className={`num${line.paid > 0 ? ' sl-win' : ''}`}>{money(line.paid)}</td>
                      <td className="num">
                        <HouseNet value={line.bet - line.paid} />
                      </td>
                      <td>
                        <Tags line={line} />
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
        {page && page.total > PAGE ? (
          <div className="sl-pager">
            <button type="button" disabled={offset === 0} onClick={() => setOffset(Math.max(0, offset - PAGE))}>
              ← Trước
            </button>
            <span className="sl-sub">
              {offset + 1}–{Math.min(offset + PAGE, page.total)} / {money(page.total)}
            </span>
            <button type="button" disabled={offset + PAGE >= page.total} onClick={() => setOffset(offset + PAGE)}>
              Sau →
            </button>
          </div>
        ) : null}
      </section>

      {open ? <SlotReplay target={open} onClose={() => setOpen(null)} onOpen={setOpen} onExpired={onExpired} /> : null}
    </div>
  )
}
