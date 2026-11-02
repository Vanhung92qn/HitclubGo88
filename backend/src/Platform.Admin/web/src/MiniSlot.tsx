import { useCallback, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'

// The mini slots' page (docs/THIET-KE-MINI-SLOT.md §8): one game at a time, its jackpots, what its spins returned with the
// operator's levers kept apart, its auto-lose, and an order for a player's next spin.
const GAMES = [
  { id: 199, name: 'Mini Poker', count: 5 },
  { id: 202, name: 'Kim Cương', count: 9 },
  { id: 219, name: 'Dragon Ball', count: 15 },
] as const

const SOURCE: Record<number, string> = { 1: 'Rút ngẫu nhiên', 2: 'Lệnh ép', 3: 'Auto thua' }
const ORDER_STATUS: Record<number, string> = { 1: 'Chờ áp', 2: 'Đã áp', 3: 'Đã huỷ' }
const POLL_MS = 5000

const money = (n: number): string => n.toLocaleString('en-US')
const percent = (part: number, whole: number): string => (whole > 0 ? `${((100 * part) / whole).toFixed(2)}%` : '—')
const today = (): string => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10)

export default function MiniSlot({ onExpired }: { onExpired: () => void }): ReactNode {
  const [game, setGame] = useState<number>(GAMES[0].id)
  const [from, setFrom] = useState(today())
  const [to, setTo] = useState(today())
  const [board, setBoard] = useState<api.SlotBoard | null>(null)
  const [message, setMessage] = useState<string | null>(null)
  const [username, setUsername] = useState('')
  const [symbols, setSymbols] = useState('')
  const [autoLose, setAutoLose] = useState('0')

  const reload = useCallback(async () => {
    const result = await api.getSlotBoard(game, from, to)
    if (result.ok) {
      setBoard(result.value)
    } else if (result.status === 401) {
      onExpired()
    } else {
      setMessage(`Không đọc được bảng: ${result.error}`)
    }
  }, [game, from, to, onExpired])

  useEffect(() => {
    void reload()
    const timer = setInterval(() => void reload(), POLL_MS)
    return () => clearInterval(timer)
  }, [reload])

  useEffect(() => {
    if (board) setAutoLose(String(board.autoLoseBp / 100))
    // Only when the game changes: the field is the operator's while typing.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [game, board === null])

  const answer = async (done: Promise<api.Result<unknown>>, ok: string): Promise<void> => {
    const result = await done
    if (!result.ok && result.status === 401) {
      onExpired()
      return
    }

    setMessage(result.ok ? ok : `Từ chối: ${result.error}`)
    await reload()
  }

  const count = GAMES.find((g) => g.id === game)?.count ?? 0
  const parsed = symbols.trim() === '' ? null : symbols.split(/[\s,]+/).filter(Boolean).map(Number)
  const symbolsOk = parsed === null || (parsed.length === count && parsed.every((s) => Number.isInteger(s) && s >= 0))
  const sources = board?.bySource ?? []
  const bet = sources.reduce((sum, row) => sum + row.bet, 0)
  const paid = sources.reduce((sum, row) => sum + row.won + row.jackpotWon, 0)

  return (
    <div className="page">
      <h1>Mini Slot</h1>
      <div className="toolbar">
        {GAMES.map((g) => (
          <button key={g.id} className={g.id === game ? 'btn primary' : 'btn'} onClick={() => setGame(g.id)}>
            {g.name}
          </button>
        ))}
        <input type="date" value={from} onChange={(e) => setFrom(e.target.value)} aria-label="Từ ngày" />
        <input type="date" value={to} onChange={(e) => setTo(e.target.value)} aria-label="Đến ngày" />
        <span>{board ? (board.open ? 'Công tắc: MỞ' : 'Công tắc: ĐÓNG') : '…'}</span>
      </div>
      {message && <p role="status">{message}</p>}

      <h2>Hũ</h2>
      <table className="table">
        <thead>
          <tr><th>Mức cược</th><th>Tiền hũ</th><th>Mầm</th><th>Trích</th></tr>
        </thead>
        <tbody>
          {(board?.pools ?? []).map((pool) => (
            <tr key={pool.stake}>
              <td>{money(pool.stake)}</td>
              <td>{money(pool.amount)}</td>
              <td>{money(pool.seed)}</td>
              <td>{(pool.contributionBp / 100).toFixed(2)}%</td>
            </tr>
          ))}
        </tbody>
      </table>

      <h2>Thống kê theo nguồn kết quả</h2>
      <p>
        Tổng: cược {money(bet)}, trả {money(paid)}, RTP {percent(paid, bet)}. RTP thật của game xem ở dòng "Rút ngẫu nhiên". Chỉ tính các
        lượt còn dòng: lượt quá 30 ngày đã được nén.
      </p>
      <table className="table">
        <thead>
          <tr><th>Nguồn</th><th>Lượt</th><th>Cược</th><th>Thưởng dòng</th><th>Nổ</th><th>Tiền hũ trả</th><th>Trích hũ</th><th>Nhà bù hũ</th><th>RTP</th></tr>
        </thead>
        <tbody>
          {sources.map((row) => (
            <tr key={row.source}>
              <td>{SOURCE[row.source] ?? row.source}</td>
              <td>{money(row.spins)}</td>
              <td>{money(row.bet)}</td>
              <td>{money(row.won)}</td>
              <td>{money(row.pops)}</td>
              <td>{money(row.jackpotWon)}</td>
              <td>{money(row.contributed)}</td>
              <td>{money(row.toppedUp)}</td>
              <td>{percent(row.won + row.jackpotWon, row.bet)}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <h2>Auto thua</h2>
      <div className="toolbar">
        <input value={autoLose} onChange={(e) => setAutoLose(e.target.value)} aria-label="Phần trăm lượt auto thua" />
        <span>% lượt của game bị rút lại tới khi không thắng</span>
        <button
          className="btn primary"
          onClick={() => void answer(api.setSlotAutoLose(game, Math.round(Number(autoLose) * 100)), 'Đã đặt auto thua.')}
        >
          Lưu
        </button>
      </div>

      <h2>Lệnh cho lượt kế tiếp của một tài khoản</h2>
      <div className="toolbar">
        <input value={username} onChange={(e) => setUsername(e.target.value)} placeholder="Tên đăng nhập" aria-label="Tên đăng nhập" />
        <input
          value={symbols}
          onChange={(e) => setSymbols(e.target.value)}
          placeholder={`${count} mã ký hiệu cách nhau bằng dấu phẩy; bỏ trống = nổ hũ`}
          aria-label="Mã ký hiệu"
        />
        <button
          className="btn primary"
          disabled={username.trim() === '' || !symbolsOk}
          onClick={() => void answer(api.orderSlotSpin(game, username.trim(), parsed), parsed ? 'Đã đặt lệnh ký hiệu.' : 'Đã đặt lệnh nổ hũ.')}
        >
          Đặt lệnh
        </button>
        <button
          className="btn"
          disabled={username.trim() === ''}
          onClick={() => void answer(api.cancelSlotOrder(game, username.trim()), 'Đã huỷ lệnh.')}
        >
          Huỷ lệnh
        </button>
      </div>
      <table className="table">
        <thead>
          <tr><th>#</th><th>Tài khoản</th><th>Lệnh</th><th>Trạng thái</th><th>Người đặt</th><th>Lượt áp</th></tr>
        </thead>
        <tbody>
          {(board?.orders ?? []).map((order) => (
            <tr key={order.id}>
              <td>{order.id}</td>
              <td>{order.username}</td>
              <td>{order.symbols ? order.symbols.join(',') : 'Nổ hũ'}</td>
              <td>{ORDER_STATUS[order.status] ?? order.status}</td>
              <td>{order.createdBy}</td>
              <td>{order.appliedSpinId ?? '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <h2>Lượt gần đây</h2>
      <table className="table">
        <thead>
          <tr><th>#</th><th>Tài khoản</th><th>Mức</th><th>Cược</th><th>Ký hiệu</th><th>Thắng</th><th>Hũ</th><th>Nguồn</th></tr>
        </thead>
        <tbody>
          {(board?.recent ?? []).map((spin) => (
            <tr key={spin.id}>
              <td>{spin.id}</td>
              <td>{spin.username}</td>
              <td>{money(spin.stake)}</td>
              <td>{money(spin.bet)}</td>
              <td>{spin.symbols.join(',')}</td>
              <td>{money(spin.won)}</td>
              <td>{money(spin.jackpotWon)}</td>
              <td>{SOURCE[spin.source] ?? spin.source}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
