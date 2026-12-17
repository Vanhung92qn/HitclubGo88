import { useCallback, useEffect, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import * as api from './api'
import type { CardRoundFilter, CardRoundLine, CardVoidOrder } from './api'
import CardRoundView from './CardRoundView'
import { ago, CARD_GAMES, clock, gameName, money, ROUND_STATUS, signed, VOID_REASON, who } from './cardGames'

const STATUSES: ReadonlyArray<{ id: number; label: string }> = [
  { id: 0, label: 'Mọi trạng thái' },
  { id: 2, label: 'Đã quyết toán' },
  { id: 1, label: 'Đang chơi' },
  { id: 3, label: 'Huỷ-hoàn' },
  { id: 4, label: 'Cách ly' },
]

const ORDER_STATUS: Readonly<Record<number, { text: string; cls: string }>> = {
  0: { text: 'Đang chờ worker', cls: 'wait' },
  1: { text: 'Đã huỷ-hoàn', cls: 'ok' },
  2: { text: 'Bị từ chối', cls: 'fail' },
}

// The admin's void orders and what the worker answered: read again every 5 s while one waits.
function VoidOrders({ onOpen, onExpired }: { onOpen: (roundId: number) => void; onExpired: () => void }): ReactNode {
  const [orders, setOrders] = useState<CardVoidOrder[] | null>(null)

  useEffect(() => {
    let alive = true
    let timer: ReturnType<typeof setTimeout> | undefined
    function load(): void {
      api.getCardVoidOrders().then((r) => {
        if (!alive) {
          return
        }
        if (r.ok) {
          setOrders(r.value)
          if (r.value.some((o) => o.status === 0)) {
            timer = setTimeout(load, 5000)
          }
        } else if (r.status === 401) {
          onExpired()
        }
      })
    }
    load()
    return () => {
      alive = false
      if (timer) {
        clearTimeout(timer)
      }
    }
  }, [onExpired])

  if (!orders || orders.length === 0) {
    return null
  }

  return (
    <details className="card card-pad reveal" style={{ marginBottom: '1rem' }} open={orders.some((o) => o.status === 0)}>
      <summary className="t-h" style={{ cursor: 'pointer' }}>Lệnh huỷ ván ({orders.length}{orders.some((o) => o.status === 0) ? `, ${orders.filter((o) => o.status === 0).length} đang chờ` : ''})</summary>
      <table className="tbl" style={{ marginTop: '.5rem' }}>
        <thead>
          <tr>
            <th>Ván</th>
            <th>Ai đặt · lý do</th>
            <th>Trạng thái</th>
            <th>Câu trả lời</th>
            <th>Lúc</th>
          </tr>
        </thead>
        <tbody>
          {orders.map((o) => {
            const st = ORDER_STATUS[o.status] ?? { text: String(o.status), cls: 'wait' }
            return (
              <tr key={o.roundId} onClick={() => onOpen(o.roundId)} style={{ cursor: 'pointer' }}>
                <td>
                  <div className="nm">#{o.roundId}</div>
                  <div className="id">{o.gameId ? gameName(o.gameId) : '—'}{o.tableId ? ` · bàn #${o.tableId}` : ''}</div>
                </td>
                <td><div>{o.askedBy}</div><div className="id">{o.note}</div></td>
                <td><span className={`pill ${st.cls}`}>{st.text}</span>{o.tries > 1 ? <div className="id">{o.tries} lượt thử</div> : null}</td>
                <td><span className="muted-sm">{o.answer ?? '—'}</span></td>
                <td><span className="muted-sm">{clock(o.askedAt)}{o.answeredAt ? ` → ${clock(o.answeredAt)}` : ''}</span></td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </details>
  )
}

export default function CardRounds({ onExpired }: { onExpired: () => void }): ReactNode {
  // What the form holds, and what the list was last read with (the form applies on "Tìm").
  const [game, setGame] = useState(0)
  const [status, setStatus] = useState(0)
  const [player, setPlayer] = useState('')
  const [table, setTable] = useState('')
  const [people, setPeople] = useState(false)
  const [filter, setFilter] = useState<CardRoundFilter>({})

  const [rounds, setRounds] = useState<CardRoundLine[]>([])
  const [next, setNext] = useState<number | null>(null)
  const [at, setAt] = useState('')
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState('')
  const [open, setOpen] = useState<number | null>(null)
  const [lookup, setLookup] = useState('')

  const load = useCallback(
    (wanted: CardRoundFilter, append: boolean) => {
      setLoading(true)
      api.getCardRounds(wanted).then((r) => {
        setLoading(false)
        if (r.ok) {
          setRounds((was) => (append ? [...was, ...r.value.rounds] : r.value.rounds))
          setNext(r.value.next)
          setAt(r.value.at)
          setError('')
        } else if (r.status === 401) {
          onExpired()
        } else {
          setError('Không tải được lịch sử ván.')
        }
      })
    },
    [onExpired],
  )

  useEffect(() => {
    load(filter, false)
  }, [filter, load])

  function search(e: FormEvent): void {
    e.preventDefault()
    const tableId = Number(table)
    setFilter({
      game: game || undefined,
      status: status || undefined,
      player: player.trim() || undefined,
      table: Number.isInteger(tableId) && tableId > 0 ? tableId : undefined,
      people,
    })
  }

  function openRound(e: FormEvent): void {
    e.preventDefault()
    const id = Number(lookup)
    if (Number.isInteger(id) && id > 0) {
      setOpen(id)
    }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Game bài · Lịch sử ván</h1>
          <p className="page-sub reveal d1">
            Mọi ván của các game bài, mới nhất trước: ai ngồi, ai thắng thua bao nhiêu, phế. Bấm một ván để xem bài chia của mọi ghế và
            chơi lại từng nước (đọc từ bản chép ván lưu lúc quyết toán).
          </p>
        </div>
        <form className="page-actions reveal d2" onSubmit={openRound} style={{ display: 'flex', gap: '.4rem' }}>
          <input className="input" style={{ width: '8rem' }} inputMode="numeric" placeholder="Mã ván" value={lookup} onChange={(e) => setLookup(e.target.value)} aria-label="Mã ván" />
          <button type="submit" className="btn sm">Mở ván</button>
        </form>
      </div>

      {open !== null ? <CardRoundView roundId={open} onClose={() => setOpen(null)} onExpired={onExpired} /> : null}

      <VoidOrders key={open ?? 0} onOpen={(id) => { setOpen(id); window.scrollTo({ top: 0, behavior: 'smooth' }) }} onExpired={onExpired} />

      <form className="card card-pad reveal d1" style={{ marginBottom: '1rem', display: 'flex', gap: '.75rem', flexWrap: 'wrap', alignItems: 'center' }} onSubmit={search}>
        <label className="row-confirm">
          Game
          <select className="input" value={game} onChange={(e) => setGame(Number(e.target.value))}>
            <option value={0}>Mọi game</option>
            {Object.entries(CARD_GAMES).map(([id, name]) => <option key={id} value={id}>{name}</option>)}
          </select>
        </label>
        <label className="row-confirm">
          Trạng thái
          <select className="input" value={status} onChange={(e) => setStatus(Number(e.target.value))}>
            {STATUSES.map((s) => <option key={s.id} value={s.id}>{s.label}</option>)}
          </select>
        </label>
        <label className="row-confirm">
          Người chơi
          <input className="input" style={{ width: '11rem' }} placeholder="tên đăng nhập, tên hiện, hoặc id" value={player} onChange={(e) => setPlayer(e.target.value)} />
        </label>
        <label className="row-confirm">
          Bàn
          <input className="input" style={{ width: '6rem' }} inputMode="numeric" placeholder="mã bàn" value={table} onChange={(e) => setTable(e.target.value)} />
        </label>
        <label className="row-confirm">
          <input type="checkbox" checked={people} onChange={(e) => setPeople(e.target.checked)} /> Chỉ ván có người
        </label>
        <button type="submit" className="btn sm primary">Tìm</button>
        <span className="muted-sm">{loading ? 'Đang tải…' : `${money(rounds.length)} ván${next ? ' (còn nữa)' : ''}`}</span>
      </form>

      {error ? <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div> : null}

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr>
              <th>Ván</th>
              <th>Game</th>
              <th>Bàn</th>
              <th style={{ textAlign: 'right' }}>Mức cược</th>
              <th>Ghế · thắng / thua</th>
              <th style={{ textAlign: 'right' }}>Phế</th>
              <th>Trạng thái</th>
              <th>Thời gian</th>
            </tr>
          </thead>
          <tbody>
            {rounds.map((r) => {
              const st = ROUND_STATUS[r.status] ?? { text: String(r.status), cls: 'wait' }
              return (
                <tr key={r.roundId} onClick={() => { setOpen(r.roundId); window.scrollTo({ top: 0, behavior: 'smooth' }) }} style={{ cursor: 'pointer' }} aria-selected={open === r.roundId}>
                  <td>
                    <div className="nm">#{r.roundId}</div>
                    <div className="id">{clock(r.heldAt)}</div>
                  </td>
                  <td>{gameName(r.gameId)}</td>
                  <td className="num">#{r.tableId}</td>
                  <td style={{ textAlign: 'right' }} className="num">{money(r.stake)}</td>
                  <td>
                    <div style={{ display: 'flex', flexDirection: 'column', gap: '.1rem' }}>
                      {r.seats.map((s) => {
                        const tag = who(s.kind, s.label)
                        return (
                          <span key={s.seat} className="muted-sm" style={{ display: 'flex', gap: '.35rem', alignItems: 'center' }}>
                            <span className={`tag ${tag.cls}`}>{tag.text}</span>
                            <span>{s.displayName}</span>
                            {s.net !== null ? (
                              <span className="num" style={{ color: s.net > 0 ? 'var(--success)' : s.net < 0 ? 'var(--danger)' : undefined }}>{signed(s.net)}</span>
                            ) : null}
                          </span>
                        )
                      })}
                    </div>
                  </td>
                  <td style={{ textAlign: 'right' }} className="num">{r.rake === null ? '—' : money(r.rake)}</td>
                  <td>
                    <span className={`pill ${st.cls}`}>{st.text}</span>
                    {r.status === 3 && r.voidReason ? <div className="id">{VOID_REASON[r.voidReason] ?? r.voidReason}</div> : null}
                  </td>
                  <td><span className="muted-sm">{r.endedAt ? ago(r.heldAt, r.endedAt) : at ? `đã ${ago(r.heldAt, at)}` : ''}</span></td>
                </tr>
              )
            })}
            {!loading && rounds.length === 0 && !error ? <tr><td colSpan={8} className="tbl-empty">Không có ván nào khớp bộ lọc.</td></tr> : null}
          </tbody>
        </table>
      </div>
      {next ? (
        <div style={{ marginTop: '.75rem', textAlign: 'center' }}>
          <button type="button" className="btn sm" disabled={loading} onClick={() => load({ ...filter, before: next }, true)}>Xem thêm 50 ván cũ hơn</button>
        </div>
      ) : null}
    </>
  )
}
