import { Fragment, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { CardPlayers as Players, CardPlayerStat, CardRange, CardRoundLine } from './api'
import CardRangePicker from './CardRangePicker'
import CardRoundView from './CardRoundView'
import { clock, gameName, money, ROUND_STATUS, signed, who } from './cardGames'

function share(part: number, whole: number): string {
  return whole > 0 ? `${((100 * part) / whole).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%` : '—'
}

function day(d: string): string {
  const [y, m, dd] = d.split('-')
  return `${dd}/${m}/${y}`
}

// A player opened: their games over the range, and their latest rounds (any day), each one opening in full.
function PlayerDetail({ player, onExpired }: { player: CardPlayerStat; onExpired: () => void }): ReactNode {
  const [rounds, setRounds] = useState<CardRoundLine[] | null>(null)
  const [open, setOpen] = useState<number | null>(null)

  useEffect(() => {
    let alive = true
    api.getCardRounds({ player: String(player.playerId) }).then((r) => {
      if (!alive) {
        return
      }
      if (r.ok) {
        setRounds(r.value.rounds)
      } else if (r.status === 401) {
        onExpired()
      } else {
        setRounds([])
      }
    })
    return () => {
      alive = false
    }
  }, [player.playerId, onExpired])

  return (
    <div style={{ padding: '.5rem .25rem' }}>
      <div className="phand gap" style={{ marginBottom: '.5rem' }}>
        {player.games.map((g) => (
          <span key={g.gameId} className="pill wait">
            {gameName(g.gameId)}: {money(g.rounds)} ván · thắng {share(g.won, g.rounds)} · {signed(g.net)}
          </span>
        ))}
      </div>
      {open !== null ? <CardRoundView roundId={open} onClose={() => setOpen(null)} onExpired={onExpired} /> : null}
      <div className="muted-sm" style={{ marginBottom: '.25rem' }}>50 ván gần nhất (mọi ngày) — bấm một ván để xem bài và phát lại:</div>
      {rounds === null ? (
        <div className="muted-sm">Đang tải…</div>
      ) : (
        <table className="tbl">
          <tbody>
            {rounds.map((r) => {
              const mine = r.seats.find((s) => s.playerId === player.playerId)
              const st = ROUND_STATUS[r.status] ?? { text: String(r.status), cls: 'wait' }
              return (
                <tr key={r.roundId} onClick={() => setOpen(r.roundId)} style={{ cursor: 'pointer' }}>
                  <td className="num">#{r.roundId}</td>
                  <td className="muted-sm">{clock(r.heldAt)}</td>
                  <td>{gameName(r.gameId)}</td>
                  <td className="num" style={{ textAlign: 'right' }}>{money(r.stake)}</td>
                  <td className="muted-sm">{r.seats.length} ghế · {r.seats.filter((s) => s.kind === 2).length} bot</td>
                  <td className="num" style={{ textAlign: 'right', color: mine?.net == null ? undefined : mine.net > 0 ? 'var(--success)' : mine.net < 0 ? 'var(--danger)' : undefined }}>
                    {mine?.net == null ? '—' : signed(mine.net)}
                  </td>
                  <td><span className={`pill ${st.cls}`}>{st.text}</span></td>
                </tr>
              )
            })}
            {rounds.length === 0 ? <tr><td className="tbl-empty">Chưa có ván nào.</td></tr> : null}
          </tbody>
        </table>
      )}
    </div>
  )
}

export default function CardPlayers({ onExpired }: { onExpired: () => void }): ReactNode {
  const [range, setRange] = useState<CardRange>({})
  const [search, setSearch] = useState('')
  const [bots, setBots] = useState(false)
  const [asked, setAsked] = useState<{ search: string; bots: boolean }>({ search: '', bots: false })
  const [page, setPage] = useState<Players | null>(null)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)
  const [open, setOpen] = useState<number | null>(null)

  useEffect(() => {
    let alive = true
    setLoading(true)
    api.getCardPlayers({ ...range, ...asked }).then((r) => {
      if (!alive) {
        return
      }
      setLoading(false)
      if (r.ok) {
        setPage(r.value)
        setError('')
      } else if (r.status === 401) {
        onExpired()
      } else {
        setError(r.status === 400 ? 'Khoảng ngày không hợp lệ: chỉ xem được 30 ngày gần nhất, "Đến" không trước "Từ".' : 'Không tải được danh sách người chơi.')
      }
    })
    return () => {
      alive = false
    }
  }, [range, asked, onExpired])

  const players = page?.players ?? []

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Game bài · Người chơi</h1>
          <p className="page-sub reveal d1">
            Ai chơi game bài trong khoảng ngày, nhiều ván nhất trước (tối đa 300 người): số ván, thắng thua, ròng sau phế, phế đã trả,
            phần lượt máy đánh hộ, số dư ví và bàn đang ngồi. Bấm một người để xem từng game và các ván gần nhất.
            {page ? ` Đang xem ${day(page.from)} – ${day(page.to)}.` : ''}
          </p>
        </div>
        <div className="page-actions reveal d2">{loading ? <span className="muted-sm">Đang tải…</span> : <span className="pill ok">{money(players.length)} người</span>}</div>
      </div>

      <CardRangePicker value={range} onChange={(r) => { setRange(r); setAsked({ search, bots }) }}>
        <label className="row-confirm">
          Tìm
          <input className="input" style={{ width: '11rem' }} placeholder="tên đăng nhập, tên hiện, id" value={search} onChange={(e) => setSearch(e.target.value)} />
        </label>
        <label className="row-confirm">
          <input type="checkbox" checked={bots} onChange={(e) => setBots(e.target.checked)} /> Gồm cả bot
        </label>
      </CardRangePicker>

      {error ? <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div> : null}

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr>
              <th>Người chơi</th>
              <th>Loại</th>
              <th style={{ textAlign: 'right' }}>Ván</th>
              <th style={{ textAlign: 'right' }}>Thắng / thua</th>
              <th style={{ textAlign: 'right' }}>Ròng sau phế</th>
              <th style={{ textAlign: 'right' }}>Phế đã trả</th>
              <th style={{ textAlign: 'right' }}>Máy đánh hộ</th>
              <th>Lần cuối</th>
              <th style={{ textAlign: 'right' }}>Số dư ví</th>
              <th>Đang ngồi</th>
            </tr>
          </thead>
          <tbody>
            {players.map((p) => {
              const tag = who(p.kind, p.label)
              return (
                <Fragment key={p.playerId}>
                  <tr onClick={() => setOpen(open === p.playerId ? null : p.playerId)} style={{ cursor: 'pointer' }} aria-expanded={open === p.playerId}>
                    <td>
                      <div className="nm">{open === p.playerId ? '▾' : '▸'} {p.displayName}</div>
                      <div className="id">{p.username} · #{p.playerId}</div>
                    </td>
                    <td><span className={`tag ${tag.cls}`}>{tag.text}</span></td>
                    <td style={{ textAlign: 'right' }} className="num">{money(p.rounds)}</td>
                    <td style={{ textAlign: 'right' }} className="num">{money(p.won)} / {money(p.lost)} <span className="muted-sm">({share(p.won, p.rounds)})</span></td>
                    <td style={{ textAlign: 'right', color: p.net > 0 ? 'var(--success)' : p.net < 0 ? 'var(--danger)' : undefined }} className="num">{signed(p.net)}</td>
                    <td style={{ textAlign: 'right' }} className="num">{money(p.rake)}</td>
                    <td style={{ textAlign: 'right' }} className="num">{share(p.machineTurns, p.turns)}</td>
                    <td><span className="muted-sm">{clock(p.lastPlayed)}</span></td>
                    <td style={{ textAlign: 'right' }} className="num">{money(p.balance)}</td>
                    <td>{p.seatedGame !== null ? <span className="pill wait">{gameName(p.seatedGame)} · bàn #{p.seatedTable}</span> : <span className="muted-sm">—</span>}</td>
                  </tr>
                  {open === p.playerId ? (
                    <tr>
                      <td colSpan={10} style={{ background: 'var(--surface-2, transparent)' }}>
                        <PlayerDetail player={p} onExpired={onExpired} />
                      </td>
                    </tr>
                  ) : null}
                </Fragment>
              )
            })}
            {page && players.length === 0 ? <tr><td colSpan={10} className="tbl-empty">Không ai chơi game bài trong khoảng này.</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}
