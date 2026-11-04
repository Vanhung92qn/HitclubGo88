import { Fragment, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { CardOpenTable, CardTables as Tables } from './api'
import CardLiveView from './CardLiveView'
import { ago, CARD_GAMES, clock, gameName, money, who } from './cardGames'

const REFRESH_MS = 5000

type Show = 'all' | 'playing' | 'people' | 'bots'

const SHOWS: ReadonlyArray<{ id: Show; label: string }> = [
  { id: 'all', label: 'Mọi bàn' },
  { id: 'playing', label: 'Đang có ván (bàn dở)' },
  { id: 'people', label: 'Có người ngồi' },
  { id: 'bots', label: 'Chỉ có bot' },
]

const people = (t: CardOpenTable): number => t.players.filter((p) => p.kind !== 2).length
const bots = (t: CardOpenTable): number => t.players.filter((p) => p.kind === 2).length

export default function CardTables({ onExpired }: { onExpired: () => void }): ReactNode {
  const [page, setPage] = useState<Tables | null>(null)
  const [error, setError] = useState('')
  const [game, setGame] = useState<number>(0)
  const [show, setShow] = useState<Show>('all')
  const [open, setOpen] = useState<ReadonlySet<number>>(new Set())
  const [watching, setWatching] = useState<CardOpenTable | null>(null)
  const [said, setSaid] = useState('')

  useEffect(() => {
    let alive = true
    function load(): void {
      api.getCardTables().then((r) => {
        if (!alive) {
          return
        }
        if (r.ok) {
          setPage(r.value)
          setError('')
        } else if (r.status === 401) {
          onExpired()
        } else {
          setError('Không tải được danh sách bàn.')
        }
      })
    }
    load()
    const timer = setInterval(load, REFRESH_MS)
    return () => {
      alive = false
      clearInterval(timer)
    }
  }, [onExpired])

  function toggle(tableId: number): void {
    setOpen((was) => {
      const next = new Set(was)
      if (next.has(tableId)) {
        next.delete(tableId)
      } else {
        next.add(tableId)
      }
      return next
    })
  }

  const all = page?.tables ?? []
  // The table watched live, as the latest read has it (its seats move): the last one known once it is gone.
  const watched = watching ? all.find((t) => t.tableId === watching.tableId) ?? watching : null

  function close(t: CardOpenTable): void {
    const note = window.prompt(
      `Đóng bàn #${t.tableId} (${gameName(t.gameId)}, mức ${money(t.stake)})?\n` +
        (t.round ? `Ván #${t.round.roundId} đang chơi sẽ bị huỷ và hoàn tiền giữ cho mọi ghế. ` : '') +
        'Người ngồi được đưa ra khỏi bàn.\n\nLý do (không bắt buộc):',
      '',
    )
    if (note === null) {
      return
    }
    api.closeCardTable(t.tableId, note).then((r) => {
      if (r.ok) {
        setSaid(
          r.value === 'asking'
            ? `Đã yêu cầu máy chủ bàn đóng bàn #${t.tableId}: nó đóng ở nhịp kế (vài giây).`
            : r.value === 'asked'
              ? `Bàn #${t.tableId} đã được yêu cầu đóng từ trước, đang chờ máy chủ bàn.`
              : `Bàn #${t.tableId} đã đóng.`,
        )
      } else if (r.status === 401) {
        onExpired()
      } else {
        setSaid(r.status === 403 ? 'Cần quyền superadmin để đóng bàn.' : `Không đóng được bàn #${t.tableId} (${r.error}).`)
      }
    })
  }
  const tables = all.filter((t) =>
    (game === 0 || t.gameId === game)
    && (show === 'all' || (show === 'playing' && t.round !== null) || (show === 'people' && people(t) > 0) || (show === 'bots' && people(t) === 0)))
  const playing = all.filter((t) => t.round !== null).length

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Game bài · Bàn &amp; ván dở</h1>
          <p className="page-sub reveal d1">
            Mọi bàn đang mở: ai ngồi ghế nào, bàn nào đang có ván (bàn dở), ván đó chạy bao lâu. Bấm một dòng để xem từng ghế. Tự làm mới
            mỗi 5 giây.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <span className="pill ok">{money(all.length)} bàn mở · {money(playing)} bàn dở</span>
        </div>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}
      {said ? (
        <div className="card card-pad reveal" style={{ marginBottom: '1rem' }} role="status">
          {said} <button type="button" className="btn sm" onClick={() => setSaid('')}>OK</button>
        </div>
      ) : null}

      {watched ? <CardLiveView table={watched} onClose={() => setWatching(null)} onExpired={onExpired} /> : null}

      <div className="card card-pad reveal d1" style={{ marginBottom: '1rem', display: 'flex', gap: '.75rem', flexWrap: 'wrap', alignItems: 'center' }}>
        <label className="row-confirm">
          Game
          <select className="input" value={game} onChange={(e) => setGame(Number(e.target.value))}>
            <option value={0}>Mọi game</option>
            {Object.entries(CARD_GAMES).map(([id, name]) => (
              <option key={id} value={id}>{name}</option>
            ))}
          </select>
        </label>
        <div className="theme-toggle" role="group" aria-label="Lọc bàn" style={{ position: 'static' }}>
          {SHOWS.map((s) => (
            <button key={s.id} type="button" className={`btn sm${show === s.id ? ' primary' : ''}`} onClick={() => setShow(s.id)}>{s.label}</button>
          ))}
        </div>
        <span className="muted-sm">{money(tables.length)} bàn khớp bộ lọc</span>
      </div>

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr>
              <th>Bàn</th>
              <th>Game</th>
              <th style={{ textAlign: 'right' }}>Mức cược</th>
              <th>Ghế</th>
              <th>Trạng thái</th>
              <th style={{ textAlign: 'right' }}>Ván đã chơi</th>
              <th>Ván gần nhất xong</th>
              <th>Mở từ</th>
            </tr>
          </thead>
          <tbody>
            {tables.map((t) => (
              <Fragment key={t.tableId}>
                <tr onClick={() => toggle(t.tableId)} style={{ cursor: 'pointer' }} aria-expanded={open.has(t.tableId)}>
                  <td>
                    <div className="nm">{open.has(t.tableId) ? '▾' : '▸'} #{t.tableId}</div>
                    <div className="id">máy chủ {t.hostSlot}{t.closeRequestedAt ? ' · đang đóng' : ''}</div>
                  </td>
                  <td>{gameName(t.gameId)}</td>
                  <td style={{ textAlign: 'right' }} className="num">{money(t.stake)}</td>
                  <td>
                    <span className="num">{t.players.length}/{t.seats}</span>
                    <span className="muted-sm"> · {people(t)} người, {bots(t)} bot</span>
                  </td>
                  <td>
                    {t.round && page ? (
                      <span className="pill wait" title={`Chia lúc ${clock(t.round.heldAt)}`}>
                        Đang chơi ván #{t.round.roundId} · {ago(t.round.heldAt, page.at)} · {t.round.dealt} ghế
                      </span>
                    ) : (
                      <span className="pill ok">Chờ ván</span>
                    )}
                  </td>
                  <td style={{ textAlign: 'right' }} className="num">{money(t.roundsSettled)}</td>
                  <td><span className="muted-sm">{page && t.lastRoundEnded ? `${ago(t.lastRoundEnded, page.at)} trước` : '—'}</span></td>
                  <td><span className="muted-sm">{clock(t.openedAt)}</span></td>
                </tr>
                {open.has(t.tableId) ? (
                  <tr>
                    <td colSpan={8} style={{ background: 'var(--surface-2, transparent)' }}>
                      <div style={{ display: 'flex', gap: '.5rem', flexWrap: 'wrap', margin: '.35rem 0' }}>
                        <button type="button" className="btn sm primary" onClick={() => { setWatching(t); window.scrollTo({ top: 0, behavior: 'smooth' }) }}>
                          Xem trực tiếp (có bài úp)
                        </button>
                        <button type="button" className="btn sm" disabled={t.closeRequestedAt !== null} onClick={() => close(t)}>
                          {t.closeRequestedAt ? 'Đang đóng…' : 'Đóng bàn'}
                        </button>
                      </div>
                      <table className="tbl" style={{ margin: '.25rem 0' }}>
                        <thead>
                          <tr>
                            <th>Ghế</th>
                            <th>Người chơi</th>
                            <th>Loại</th>
                            <th>Trong ván</th>
                            <th style={{ textAlign: 'right' }}>Số dư ví</th>
                            <th>Ngồi từ</th>
                          </tr>
                        </thead>
                        <tbody>
                          {t.players.map((p) => {
                            const tag = who(p.kind, p.label)
                            return (
                              <tr key={p.seat}>
                                <td className="num">{p.seat + 1}</td>
                                <td>
                                  <div className="nm">{p.displayName}</div>
                                  <div className="id">{p.username} · #{p.playerId}</div>
                                </td>
                                <td><span className={`tag ${tag.cls}`}>{tag.text}</span></td>
                                <td>{t.round ? (p.dealt ? <span className="pill wait">Được chia</span> : <span className="muted-sm">Ngồi xem</span>) : '—'}</td>
                                <td style={{ textAlign: 'right' }} className="num">{money(p.balance)}</td>
                                <td><span className="muted-sm">{page ? `${ago(p.seatedAt, page.at)} trước` : ''}</span></td>
                              </tr>
                            )
                          })}
                          {t.players.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Không ai ngồi.</td></tr> : null}
                        </tbody>
                      </table>
                    </td>
                  </tr>
                ) : null}
              </Fragment>
            ))}
            {page && tables.length === 0 ? <tr><td colSpan={8} className="tbl-empty">Không có bàn nào khớp bộ lọc.</td></tr> : null}
            {!page && !error ? <tr><td colSpan={8} className="tbl-empty">Đang tải…</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}
