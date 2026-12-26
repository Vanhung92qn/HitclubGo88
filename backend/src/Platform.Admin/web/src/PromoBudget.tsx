import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminPromoBudget, AdminPromoBudgetBoard, AdminPromoMove } from './api'
import './promobudget.css'

// "Quỹ khuyến mãi" (V775, V842; ticket 06 item 3): the budget the quests' rewards are paid out of — what it holds, what it has paid, and
// the owner filling it or taking coins back. The page writes the move alone; the worker's pass moves the coins and answers it, so the page
// asks the move until it is answered. The same request id is the same move: sent twice, the coins move once.

const ERRORS: Record<string, string> = {
  bad_amount: 'Số tiền phải khác 0 và không quá 9.007.199.254.740.991.',
  bad_note: 'Ghi chú từ 1 đến 500 ký tự.',
  bad_request: 'Dữ liệu gửi lên không hợp lệ.',
  request_conflict: 'Lệnh này đã được gửi với số tiền hoặc ghi chú khác. Tải lại trang rồi nhập lại.',
  try_again: 'Một lệnh cùng mã đang được ghi. Bấm gửi lại — lệnh không bị ghi hai lần.',
  forbidden: 'Chỉ tài khoản superadmin được chuyển quỹ.',
  csrf: 'Phiên đã cũ, tải lại trang rồi thử lại.',
  not_found: 'Không còn lệnh này.',
  [api.STEP_UP_REQUIRED]: api.STEP_UP_WORDS,
}

const money = (n: number): string => n.toLocaleString('vi-VN')
const clock = (at: string): string => new Date(at).toLocaleString('vi-VN')
const sleep = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms))

/** The quick amounts the owner reaches for, in coins. */
const QUICK = [1_000_000, 10_000_000, 100_000_000, 1_000_000_000]

type Phase = 'form' | 'sending' | 'waiting' | 'answered' | 'timeout'

export default function PromoBudget({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<AdminPromoBudgetBoard | null>(null)
  const [moves, setMoves] = useState<AdminPromoMove[]>([])
  const [ended, setEnded] = useState(false)
  const [phase, setPhase] = useState<Phase>('form')
  const [answered, setAnswered] = useState<AdminPromoMove | null>(null)
  const [error, setError] = useState('')
  const [into, setInto] = useState(true)
  const [amount, setAmount] = useState('')
  const [note, setNote] = useState('')
  // The move's key: kept until the move is answered, so a retry — a lost connection, a TOTP code — is the SAME move, never a second one.
  const requestId = useRef<string | null>(null)
  const alive = useRef(true)

  useEffect(() => {
    alive.current = true
    return () => {
      alive.current = false
    }
  }, [])

  const load = useCallback(async () => {
    const r = await api.getPromoBudget()
    if (!alive.current) return
    if (r.ok) {
      setBoard(r.value)
      setMoves(r.value.moves)
      setEnded(r.value.moves.length < 25)
    } else if (r.status === 401) {
      onExpired()
    }
  }, [onExpired])

  useEffect(() => {
    void load()
  }, [load])

  const coins = Number(amount.replace(/[^\d]/g, ''))
  const trimmed = note.trim()
  const valid = coins >= 1 && coins <= (board?.mostMove ?? 0) && trimmed.length >= 1 && trimmed.length <= 500
  const busy = phase === 'sending' || phase === 'waiting'

  // Anything the owner changes is another move.
  function changed(): void {
    requestId.current = null
    setError('')
    setAnswered(null)
    if (phase === 'answered' || phase === 'timeout') setPhase('form')
  }

  async function send(): Promise<void> {
    if (!valid || busy) return
    requestId.current ??= crypto.randomUUID()
    setPhase('sending')
    setError('')
    setAnswered(null)

    let sent: api.Result<{ id: number }>
    try {
      sent = await api.movePromoBudget(requestId.current, into ? coins : -coins, trimmed)
    } catch {
      // The move may or may not be written: sending again carries the same request id, so it is never written twice.
      if (alive.current) {
        setPhase('form')
        setError('Mất kết nối khi gửi lệnh. Bấm gửi lại — lệnh không bị ghi hai lần.')
      }
      return
    }

    if (!alive.current) return
    if (!sent.ok) {
      if (sent.status === 401) {
        onExpired()
        return
      }
      setPhase('form')
      setError(ERRORS[sent.error] ?? `Không gửi được lệnh: ${sent.error}`)
      return
    }

    setPhase('waiting')
    for (let attempt = 0; attempt < 30 && alive.current; attempt++) {
      await sleep(attempt === 0 ? 400 : 1_000)
      const read = await api.getPromoMove(sent.value.id).catch(() => null)
      if (!alive.current) return
      if (read && read.ok && read.value.status !== 0) {
        setAnswered(read.value)
        setPhase('answered')
        requestId.current = null
        setAmount('')
        setNote('')
        await load()
        return
      }
    }

    if (alive.current) {
      setPhase('timeout')
      await load()
    }
  }

  async function more(): Promise<void> {
    const last = moves[moves.length - 1]
    const r = await api.getPromoMoves(last ? last.id : null, 25)
    if (!alive.current || !r.ok) return
    setMoves((rows) => [...rows, ...r.value])
    if (r.value.length < 25) setEnded(true)
  }

  if (!board) {
    return (
      <div className="pb">
        <section className="pb-card"><p className="pb-empty">Đang tải…</p></section>
      </div>
    )
  }

  return (
    <div className="pb">
      <Hero board={board.board} />

      <section className="pb-card">
        <div className="pb-ctitle">
          <div>
            <span className="pb-kicker">Trang ghi lệnh, worker chuyển xu — thường xong trong một giây</span>
            <h2>Nạp / rút quỹ</h2>
          </div>
        </div>

        <div className="pb-way" role="group" aria-label="Hướng chuyển">
          <button type="button" className={`pb-tab${into ? ' on' : ''}`} disabled={busy} onClick={() => { setInto(true); changed() }}>
            <Icon name="coins" /> Nạp vào quỹ
          </button>
          <button type="button" className={`pb-tab${into ? '' : ' on out'}`} disabled={busy} onClick={() => { setInto(false); changed() }}>
            <Icon name="wallet" /> Rút khỏi quỹ
          </button>
        </div>

        <label className="pb-field">
          <span>Số xu</span>
          <input
            type="text"
            inputMode="numeric"
            value={amount}
            disabled={busy}
            placeholder="0"
            onChange={(e) => { setAmount(e.target.value.replace(/[^\d]/g, '')); changed() }}
          />
        </label>
        <div className="pb-quick">
          {QUICK.map((q) => (
            <button type="button" key={q} className="pb-chip" disabled={busy} onClick={() => { setAmount(String(q)); changed() }}>
              {money(q)}
            </button>
          ))}
        </div>

        <label className="pb-field">
          <span>Ghi chú ({trimmed.length}/500)</span>
          <input
            type="text"
            value={note}
            disabled={busy}
            placeholder="Vì sao chuyển — dòng này nằm lại trong lịch sử"
            onChange={(e) => { setNote(e.target.value); changed() }}
          />
        </label>

        <p className="pb-after">
          {coins >= 1
            ? <>Quỹ sau lệnh: <strong>{money(into ? board.board.budget + coins : board.board.budget - coins)}</strong> xu{!into && coins > board.board.budget ? ' — quỹ không đủ, lệnh sẽ bị từ chối' : ''}</>
            : 'Nhập số xu để xem quỹ sau lệnh.'}
        </p>

        <div className="pb-actions">
          <button type="button" className="pb-btn primary" disabled={!valid || busy} onClick={() => void send()}>
            <Icon name={busy ? 'bolt' : 'check'} /> {phase === 'sending' ? 'Đang gửi…' : phase === 'waiting' ? 'Đang chờ worker…' : into ? 'Nạp vào quỹ' : 'Rút khỏi quỹ'}
          </button>
          {error && <span className="pb-bad">{error}</span>}
        </div>

        {phase === 'answered' && answered && (
          <p className={`pb-said${answered.status === 1 ? ' ok' : ' bad'}`}>
            {answered.status === 1
              ? <>Xong. Quỹ còn <strong>{money(answered.budgetAfter ?? 0)}</strong> xu.</>
              : <>{answered.answer}</>}
          </p>
        )}
        {phase === 'timeout' && (
          <p className="pb-said bad">
            Worker chưa trả lời sau 30 giây. Lệnh vẫn đang chờ và sẽ được chuyển đúng một lần — xem dòng đầu của lịch sử bên dưới.
          </p>
        )}
      </section>

      <section className="pb-card">
        <div className="pb-ctitle">
          <div>
            <span className="pb-kicker">Mỗi dòng là một bút toán giữa xu phát hành và quỹ</span>
            <h2>Lịch sử nạp / rút</h2>
          </div>
        </div>
        {moves.length === 0 ? (
          <p className="pb-empty">Chưa có lệnh nào.</p>
        ) : (
          <>
            <div className="pb-table">
              <table>
                <thead>
                  <tr>
                    <th>Lúc</th>
                    <th>Người</th>
                    <th className="pb-num">Số xu</th>
                    <th>Ghi chú</th>
                    <th>Trạng thái</th>
                    <th className="pb-num">Quỹ sau</th>
                  </tr>
                </thead>
                <tbody>
                  {moves.map((move) => (
                    <Row key={move.id} move={move} />
                  ))}
                </tbody>
              </table>
            </div>
            {!ended && (
              <div className="pb-actions">
                <button type="button" className="pb-btn" onClick={() => void more()}>Xem thêm</button>
              </div>
            )}
          </>
        )}
      </section>
    </div>
  )
}

function Hero({ board }: { board: AdminPromoBudget }): ReactNode {
  return (
    <header className="pb-hero">
      <div>
        <span className="pb-kicker">Sảnh game</span>
        <h1>Quỹ khuyến mãi</h1>
        <p className="pb-hint">
          Thưởng của popup "Nhiệm vụ" trả từ quỹ này (xu phát hành ⇄ quỹ, như giftcode). Quỹ ít hơn thưởng thì người chơi bấm "Nhận" thấy
          "Quỹ nhiệm vụ tạm hết" và nhiệm vụ vẫn giữ "Hoàn thành" — nạp quỹ là nhận được ngay.
        </p>
      </div>
      <div className="pb-kpis">
        <div className="pb-kpi good"><strong>{money(board.budget)}</strong><span>xu quỹ đang có</span></div>
        <div className="pb-kpi"><strong>{money(board.paid)}</strong><span>xu đã trả ({board.claims} lượt)</span></div>
        <div className="pb-kpi"><strong>{money(board.paidToday)}</strong><span>xu đã trả hôm nay</span></div>
        <div className={`pb-kpi${board.waiting > 0 ? ' wait' : ''}`}><strong>{board.waiting}</strong><span>lệnh đang chờ</span></div>
      </div>
    </header>
  )
}

function Row({ move }: { move: AdminPromoMove }): ReactNode {
  const status = move.status === 0 ? 'Đang chờ' : move.status === 1 ? 'Xong' : 'Từ chối'
  const tone = move.status === 0 ? 'wait' : move.status === 1 ? 'ok' : 'bad'
  return (
    <tr>
      <td data-label="Lúc">{clock(move.requestedAt)}</td>
      <td data-label="Người">{move.requestedBy}</td>
      <td data-label="Số xu" className={`pb-num ${move.amount > 0 ? 'pb-in' : 'pb-out'}`}>
        {move.amount > 0 ? '+' : '−'}{money(Math.abs(move.amount))}
      </td>
      <td data-label="Ghi chú">{move.note}</td>
      <td data-label="Trạng thái" className="pb-state">
        <span className={`pb-tag ${tone}`}>{status}</span>
        {move.status === 2 && move.answer && <span className="pb-why">{move.answer}</span>}
      </td>
      <td data-label="Quỹ sau" className="pb-num">{move.budgetAfter == null ? '—' : money(move.budgetAfter)}</td>
    </tr>
  )
}
