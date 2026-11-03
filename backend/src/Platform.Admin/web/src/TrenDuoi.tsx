import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { TrenDuoiBoard, TrenDuoiOpenSession } from './api'

// Trên Dưới (gid 206): the sessions open, a card set for a player's next guess, the five jackpots, the day. The auto-lose bar is on
// the "Auto thua" page with the other games. A card is 4 × (rank − 1) + suit, rank 1 = A (the highest here), suit 0 bích · 1 tép
// · 2 rô · 3 cơ (Games.TrenDuoi.Card). The page never sees the stored next card: the server does not give it (V182).
const POLL_MS = 2000
const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS = ['♠', '♣', '♦', '♥']
const CARDS: ReadonlyArray<{ code: number; name: string }> = RANKS.flatMap((rank, r) =>
  SUITS.map((suit, s) => ({ code: r * 4 + s, name: `${rank}${suit}` })),
)

function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}
function cardName(card: number): string {
  return `${RANKS[Math.floor(card / 4)]}${SUITS[card % 4]}`
}
function clock(ms: number): string {
  const seconds = Math.ceil(ms / 1000)
  return `${String(Math.floor(seconds / 60)).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`
}

export default function TrenDuoi({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<TrenDuoiBoard | null>(null)
  const [error, setError] = useState('')
  const [reload, setReload] = useState(0)
  const [picked, setPicked] = useState<Record<number, number>>({})
  const [amounts, setAmounts] = useState<Record<number, string>>({})
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const result = await api.getTrenDuoiBoard()
      if (!live) {
        return
      }
      if (result.ok) {
        setBoard(result.value)
      } else if (result.status === 401) {
        onExpired()
      } else {
        setError('Không đọc được bảng Trên Dưới.')
      }
    }
    void load()
    const timer = setInterval(() => void load(), POLL_MS)
    return () => {
      live = false
      clearInterval(timer)
    }
  }, [onExpired, reload])

  async function act<T>(run: () => Promise<api.Result<T>>, refused: string): Promise<void> {
    setBusy(true)
    setError('')
    const result = await run()
    setBusy(false)
    if (result.ok) {
      setReload((x) => x + 1)
    } else if (result.status === 401) {
      onExpired()
    } else if (result.error === 'disabled') {
      setError('Đăng ký đang mở: không can thiệp được.')
    } else {
      setError(refused)
    }
  }

  function setCard(session: TrenDuoiOpenSession): void {
    const card = picked[session.playerId] ?? 0
    void act(() => api.setTrenDuoiCard(session.playerId, card, null), 'Không đặt được lá.')
  }

  function setJackpot(stake: number): void {
    const amount = Number(amounts[stake])
    if (!Number.isSafeInteger(amount) || amount < 1) {
      setError('Số tiền hũ phải là số nguyên dương.')
      return
    }
    void act(() => api.setTrenDuoiJackpot(stake, amount), 'Không đặt được tiền hũ.')
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Trên Dưới</h1>
          <p className="page-sub reveal d1">
            Đặt lá cho lần đoán kế tiếp của một người; ba lá A liên tiếp là nổ hũ. Lá kế đã lưu không đổi, bước bị can thiệp được đánh dấu.
            Auto thua: {board?.autoLosePercent ?? 0}% (ở trang Auto thua). Game {board?.open ? 'đang mở' : 'đang đóng'}.
          </p>
        </div>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}

      <h2 className="page-sub">Phiên đang mở</h2>
      <div className="table-wrap reveal d2" style={{ marginBottom: '1.5rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Phiên</th>
              <th>Người chơi</th>
              <th>Cược</th>
              <th>Đang giữ</th>
              <th>Các lá</th>
              <th>Lá A</th>
              <th>Còn</th>
              <th>Đặt lá kế</th>
            </tr>
          </thead>
          <tbody>
            {board?.sessions.length === 0 ? (
              <tr><td colSpan={8} className="muted-sm">Không có phiên nào đang mở.</td></tr>
            ) : null}
            {board?.sessions.map((session) => (
              <tr key={session.sessionId}>
                <td>#{session.sessionId}</td>
                <td>{session.username}</td>
                <td>{fmt(session.stake)}</td>
                <td>{fmt(session.credit)}</td>
                <td>{session.cards.map(cardName).join(' ')}</td>
                <td>{session.aces}</td>
                <td>{clock(session.remainingMs)}</td>
                <td>
                  <select
                    value={picked[session.playerId] ?? 0}
                    onChange={(event) => setPicked({ ...picked, [session.playerId]: Number(event.target.value) })}
                    aria-label="Lá đặt cho lần đoán kế tiếp"
                  >
                    {CARDS.map((card) => <option key={card.code} value={card.code}>{card.name}</option>)}
                  </select>{' '}
                  <button type="button" className="btn" disabled={busy} onClick={() => setCard(session)}>Đặt</button>{' '}
                  {session.pendingCard !== null ? (
                    <>
                      <span className="pill ok">Chờ: {cardName(session.pendingCard)}</span>{' '}
                      <button type="button" className="btn" disabled={busy} onClick={() => void act(() => api.clearTrenDuoiCard(session.playerId), 'Không huỷ được.')}>Huỷ</button>
                    </>
                  ) : null}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h2 className="page-sub">Hũ</h2>
      <div className="table-wrap reveal d2" style={{ marginBottom: '1.5rem' }}>
        <table className="tbl">
          <thead>
            <tr><th>Mức cược</th><th>Tiền hũ</th><th>Mầm</th><th>Góp</th><th>Đặt tiền hũ</th></tr>
          </thead>
          <tbody>
            {board?.pools.map((pool) => (
              <tr key={pool.stake}>
                <td>{fmt(pool.stake)}</td>
                <td>{fmt(pool.amount)}</td>
                <td>{fmt(pool.seed)}</td>
                <td>{pool.contributeBp / 100}%</td>
                <td>
                  <input
                    inputMode="numeric"
                    value={amounts[pool.stake] ?? ''}
                    onChange={(event) => setAmounts({ ...amounts, [pool.stake]: event.target.value })}
                    aria-label={`Tiền hũ mức ${pool.stake}`}
                  />{' '}
                  <button type="button" className="btn" disabled={busy} onClick={() => setJackpot(pool.stake)}>Đặt</button>{' '}
                  {pool.pendingAmount !== null ? <span className="pill ok">Chờ: {fmt(pool.pendingAmount)}</span> : null}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h2 className="page-sub">Hôm nay</h2>
      <div className="card card-pad reveal" style={{ marginBottom: '1.5rem' }}>
        {board ? (
          <span>
            {fmt(board.day.sessions)} phiên · cược {fmt(board.day.staked)} · trả {fmt(board.day.paid)} · dừng {fmt(board.day.stopped)} · thua {fmt(board.day.lost)} · nổ hũ {fmt(board.day.jackpots)} ({fmt(board.day.jackpotPaid)})
          </span>
        ) : null}
      </div>

      <h2 className="page-sub">Phiên vừa kết thúc</h2>
      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr><th>Phiên</th><th>Người chơi</th><th>Cược</th><th>Kết cục</th><th>Lần đoán</th><th>Hũ</th><th>Ghi chú</th></tr>
          </thead>
          <tbody>
            {board?.recent.map((line) => (
              <tr key={line.sessionId}>
                <td>#{line.sessionId}</td>
                <td>{line.username}</td>
                <td>{fmt(line.stake)}</td>
                <td>{line.status === 2 ? `Dừng, trả ${fmt(line.credit)}` : 'Thua'}</td>
                <td>{line.step}</td>
                <td>{line.jackpotWon !== null ? fmt(line.jackpotWon) : ''}</td>
                <td className="muted-sm">{[line.steered ? 'bị can thiệp' : '', line.auto ? 'có lượt máy đoán' : ''].filter(Boolean).join(', ')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  )
}
