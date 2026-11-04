import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { CardLive, CardOpenTable } from './api'
import { ReplayPlayer } from './CardRoundView'
import { clock, gameName, money } from './cardGames'

const ASK_MS = 1500

// A record older than this (on the database's clock) is not being written any more: the host is busy, or the round just ended.
const STALE_MS = 5000

/**
 * A table's round seen live, every hand of it (docs/THIET-KE-ADMIN-GAME-BAI.md §7; the owner chose to see the hole cards).
 * Each ask keeps the table watched: its host writes the round's record so far about once a second while this is open, and
 * stops — deleting it — some seconds after it is closed.
 */
export default function CardLiveView({ table, onClose, onExpired }: { table: CardOpenTable; onClose: () => void; onExpired: () => void }): ReactNode {
  const [live, setLive] = useState<CardLive | null>(null)
  const [error, setError] = useState('')
  const lastRound = useRef<number | null>(null)
  const [ended, setEnded] = useState<number | null>(null)

  useEffect(() => {
    let alive = true
    function ask(): void {
      api.getCardLive(table.tableId).then((r) => {
        if (!alive) {
          return
        }
        if (r.ok) {
          const was = lastRound.current
          if (was !== null && r.value.roundId !== was) {
            setEnded(was)
          }
          if (r.value.roundId !== null) {
            lastRound.current = r.value.roundId
          }
          setLive(r.value)
          setError('')
        } else if (r.status === 401) {
          onExpired()
        } else {
          setError('Không hỏi được bàn.')
        }
      })
    }
    ask()
    const timer = setInterval(ask, ASK_MS)
    return () => {
      alive = false
      clearInterval(timer)
    }
  }, [table.tableId, onExpired])

  const age = live?.writtenAt ? new Date(live.at).getTime() - new Date(live.writtenAt).getTime() : null
  const people = table.players.map((p) => ({ seat: p.seat, displayName: p.displayName, kind: p.kind, label: p.label, net: null }))

  return (
    <div className="card card-pad reveal" style={{ marginBottom: '1rem', borderColor: 'var(--warning)' }}>
      <div style={{ display: 'flex', gap: '.75rem', alignItems: 'baseline', flexWrap: 'wrap', marginBottom: '.5rem' }}>
        <div className="t-h">Xem trực tiếp · bàn #{table.tableId} · {gameName(table.gameId)} · mức cược {money(table.stake)}</div>
        <span className="pill wait">có bài úp</span>
        {live?.roundId ? <span className="muted-sm">ván #{live.roundId}</span> : null}
        <button type="button" className="btn sm" style={{ marginLeft: 'auto' }} onClick={onClose}>Đóng xem</button>
      </div>

      <div className="muted-sm" style={{ marginBottom: '.75rem' }} role="status">
        {error
          ? <span style={{ color: 'var(--danger)' }}>{error}</span>
          : !live
            ? 'Đang hỏi máy chủ bàn…'
            : !live.open
              ? 'Bàn đã đóng.'
              : live.roundId === null
                ? `Bàn không có ván đang chơi${ended ? ` — ván #${ended} vừa kết thúc, xem ở "Lịch sử ván"` : ''}. Máy chủ bàn ghi ván mới ngay khi chia.`
                : age !== null && age > STALE_MS
                  ? `Máy chủ bàn ghi lần cuối lúc ${clock(live.writtenAt)} (${Math.round(age / 1000)} giây trước) — đang bận, hoặc ván vừa xong.`
                  : `Máy chủ bàn ghi lúc ${clock(live.writtenAt)}. Trang hỏi lại mỗi ${ASK_MS / 1000} giây; đóng xem thì máy chủ thôi ghi.`}
      </div>

      {live?.replay && live.gameId !== null && live.roundId !== null ? (
        <>
          {!live.replay.replayed ? <div className="muted-sm" style={{ color: 'var(--danger)', marginBottom: '.5rem' }}>{live.replay.problem}</div> : null}
          <ReplayPlayer key={live.roundId} gameId={live.gameId} replay={live.replay} people={people} live />
        </>
      ) : null}
    </div>
  )
}
