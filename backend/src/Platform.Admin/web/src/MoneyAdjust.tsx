import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { MoneyAdjustment } from './api'
import './money.css'

// The admin's money adjustments (docs/THIET-KE-NAP-RUT.md §2): the dialog that orders coins added to or taken from a person's main
// account, and the list of orders. The admin host only writes the order; the worker moves the coins within a second or two, and the
// dialog asks the order until it is answered. One click is one request id: sending it again (a network error, a double click) is the
// same order, never a second one; changing the form starts a new request.

/** The most coins one adjustment moves either way (V475's bound). */
export const MOST_AMOUNT = 1_000_000_000_000

const QUICK: ReadonlyArray<{ label: string; value: number }> = [
  { label: '100K', value: 100_000 },
  { label: '1 Tr', value: 1_000_000 },
  { label: '10 Tr', value: 10_000_000 },
  { label: '100 Tr', value: 100_000_000 },
  { label: '1 Tỷ', value: 1_000_000_000 },
]

const STATUS: Record<number, { text: string; cls: string }> = {
  0: { text: 'Chờ duyệt', cls: 'wait' },
  1: { text: 'Đang xử lý', cls: 'wait' },
  2: { text: 'Thành công', cls: 'ok' },
  3: { text: 'Từ chối', cls: 'fail' },
  4: { text: 'Kẹt', cls: 'fail' },
}

const ERRORS: Record<string, string> = {
  bad_amount: 'Số tiền phải từ 1 tới 1.000.000.000.000.',
  bad_reason: 'Cần ghi lý do (tối đa 200 ký tự).',
  not_found: 'Không tìm thấy người chơi.',
  not_a_person: 'Chỉ cộng/trừ tiền cho người chơi (user, tài khoản thử) — không cho bot.',
  request_conflict: 'Lệnh này đã được gửi với nội dung khác. Hãy mở lại hộp thoại và gửi lại.',
  forbidden: 'Chỉ superadmin được cộng/trừ tiền.',
  csrf: 'Phiên làm việc hết hạn bảo vệ. Hãy tải lại trang.',
  [api.STEP_UP_REQUIRED]: api.STEP_UP_WORDS,
}

export function formatCoins(value: number): string {
  return value.toLocaleString('vi-VN')
}

/** The player-facing money amount: a number with "đ" (the owner, 2026-11-23: "tiền", not "xu" — though the coins are virtual). */
export function formatMoney(value: number): string {
  return value.toLocaleString('vi-VN') + 'đ'
}

function newRequestId(): string {
  return crypto.randomUUID()
}

const sleep = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms))

export interface AdjustTarget {
  id: number
  username: string
  displayName: string
  /** The main account's balance as the list read it — only for the admin's eye: the worker decides on the balance under its lock. */
  main?: number
}

type Phase = 'form' | 'confirm' | 'sending' | 'waiting' | 'answered' | 'timeout'

export function AdjustDialog({
  player,
  onClose,
  onAnswered,
  onExpired,
  initialMode = 'add',
}: {
  player: AdjustTarget
  onClose: () => void
  onAnswered: () => void
  onExpired: () => void
  /** Which side the dialog opens on — the page's "Cộng" or "Trừ" tab; the admin may still switch inside it. */
  initialMode?: 'add' | 'take'
}): ReactNode {
  const [mode, setMode] = useState<'add' | 'take'>(initialMode)
  const [digits, setDigits] = useState('')
  const [reason, setReason] = useState('')
  const [phase, setPhase] = useState<Phase>('form')
  const [error, setError] = useState('')
  const [order, setOrder] = useState<MoneyAdjustment | null>(null)
  const requestId = useRef<string | null>(null)
  const alive = useRef(true)

  useEffect(() => {
    alive.current = true
    return () => {
      alive.current = false
    }
  }, [])

  useEffect(() => {
    function onKey(e: KeyboardEvent): void {
      if (e.key === 'Escape' && phase !== 'sending' && phase !== 'waiting') {
        onClose()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [phase, onClose])

  const amount = digits === '' ? 0 : Number(digits)
  const signed = mode === 'add' ? amount : -amount
  const trimmed = reason.trim()
  const valid = amount >= 1 && amount <= MOST_AMOUNT && trimmed.length >= 1 && trimmed.length <= 200
  const busy = phase === 'sending' || phase === 'waiting'

  // Any change of what is asked is another request.
  function changed(): void {
    requestId.current = null
    setError('')
    if (phase === 'confirm') {
      setPhase('form')
    }
  }

  async function send(): Promise<void> {
    requestId.current ??= newRequestId()
    setPhase('sending')
    setError('')
    let sent: api.Result<{ orderId: number }>
    try {
      sent = await api.adjustPlayerMoney(player.id, requestId.current, signed, trimmed)
    } catch {
      // The order may or may not be written: sending again carries the same request id, so it is never written twice.
      setPhase('confirm')
      setError('Mất kết nối khi gửi lệnh. Bấm gửi lại — lệnh không bị ghi hai lần.')
      return
    }

    if (!alive.current) {
      return
    }

    if (!sent.ok) {
      if (sent.status === 401) {
        onExpired()
        return
      }
      setPhase('form')
      setError(ERRORS[sent.error] ?? 'Không gửi được lệnh.')
      return
    }

    setPhase('waiting')
    for (let attempt = 0; attempt < 30 && alive.current; attempt++) {
      await sleep(attempt === 0 ? 400 : 1_000)
      const read = await api.listMoneyAdjustments({ id: sent.value.orderId, size: 1 }).catch(() => null)
      if (!alive.current) {
        return
      }
      const row = read && read.ok ? read.value[0] : undefined
      if (row && row.status >= 2) {
        setOrder(row)
        setPhase('answered')
        onAnswered()
        return
      }
    }

    if (alive.current) {
      setPhase('timeout')
      onAnswered()
    }
  }

  return (
    <div className="mn-back" role="presentation" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy) onClose() }}>
      <div className="mn-modal" role="dialog" aria-modal="true" aria-labelledby="mn-title">
        <div className="mn-head">
          <span className={`mn-badge ${mode}`}><Icon name="coins" /></span>
          <div>
            <h3 id="mn-title">Cộng / trừ tiền</h3>
            <div className="mn-who">{player.displayName || player.username} · @{player.username} · #{player.id}</div>
          </div>
          <button type="button" className="icon-btn mn-x" aria-label="Đóng" disabled={busy} onClick={onClose}><span aria-hidden="true">×</span></button>
        </div>

        {phase === 'answered' && order ? (
          <Answer order={order} onClose={onClose} />
        ) : phase === 'timeout' ? (
          <div className="mn-answer wait">
            <p>Lệnh đã ghi nhận nhưng worker chưa trả lời sau 30 giây. Xem trạng thái ở lịch sử bên dưới.</p>
            <button type="button" className="btn" onClick={onClose}>Đóng</button>
          </div>
        ) : (
          <>
            <div className="mn-seg" role="tablist" aria-label="Chiều">
              <button type="button" role="tab" aria-selected={mode === 'add'} className={mode === 'add' ? 'on add' : ''} disabled={busy}
                onClick={() => { setMode('add'); changed() }}>+ Cộng tiền</button>
              <button type="button" role="tab" aria-selected={mode === 'take'} className={mode === 'take' ? 'on take' : ''} disabled={busy}
                onClick={() => { setMode('take'); changed() }}>− Trừ tiền</button>
            </div>

            {player.main != null ? (
              <div className="mn-balance">Số dư hiện tại <b>{formatMoney(player.main)}</b></div>
            ) : null}

            <div className="field">
              <label htmlFor="mn-amount">Số tiền</label>
              <input
                id="mn-amount"
                className={`input mn-amount ${mode}`}
                inputMode="numeric"
                autoComplete="off"
                autoFocus
                disabled={busy}
                placeholder="0"
                value={digits === '' ? '' : formatCoins(amount)}
                onChange={(e) => {
                  const next = e.target.value.replace(/\D/g, '').replace(/^0+/, '').slice(0, 13)
                  setDigits(next)
                  changed()
                }}
              />
              <div className="mn-quick">
                {QUICK.map((q) => (
                  <button key={q.label} type="button" className="chip" disabled={busy}
                    onClick={() => { setDigits(String(Math.min(MOST_AMOUNT, amount + q.value))); changed() }}>+{q.label}</button>
                ))}
                <button type="button" className="chip" disabled={busy || digits === ''} onClick={() => { setDigits(''); changed() }}>Xoá</button>
              </div>
            </div>

            <div className="field">
              <label htmlFor="mn-reason">Lý do <span className="muted-sm">({trimmed.length}/200)</span></label>
              <input id="mn-reason" className="input" maxLength={200} disabled={busy} placeholder="Vd. thưởng sự kiện, hoàn tiền lỗi…"
                value={reason} onChange={(e) => { setReason(e.target.value); changed() }} />
            </div>

            {amount > MOST_AMOUNT ? <p className="mn-error">Tối đa 1.000.000.000.000 một lần.</p> : null}
            {error ? <p className="mn-error" role="alert">{error}</p> : null}

            {phase === 'confirm' || phase === 'sending' ? (
              <div className={`mn-confirm ${mode}`}>
                <p>
                  {mode === 'add' ? 'Cộng' : 'Trừ'} <b>{formatMoney(amount)}</b> {mode === 'add' ? 'vào' : 'khỏi'} tài khoản của <b>@{player.username}</b>?
                </p>
                <div className="mn-actions">
                  <button type="button" className="btn ghost" disabled={busy} onClick={() => setPhase('form')}>Sửa lại</button>
                  <button type="button" className={`btn ${mode === 'add' ? 'primary' : 'danger'}`} disabled={busy} onClick={() => void send()}>
                    {phase === 'sending' ? 'Đang gửi…' : 'Xác nhận'}
                  </button>
                </div>
              </div>
            ) : phase === 'waiting' ? (
              <div className="mn-confirm wait"><span className="mn-spin" aria-hidden="true" /> Worker đang thực hiện lệnh…</div>
            ) : (
              <div className="mn-actions">
                <button type="button" className="btn ghost" onClick={onClose}>Huỷ</button>
                <button type="button" className={`btn ${mode === 'add' ? 'primary' : 'danger'}`} disabled={!valid} onClick={() => setPhase('confirm')}>
                  {mode === 'add' ? 'Cộng' : 'Trừ'} {amount > 0 ? formatMoney(amount) : ''}
                </button>
              </div>
            )}
          </>
        )}
      </div>
    </div>
  )
}

function Answer({ order, onClose }: { order: MoneyAdjustment; onClose: () => void }): ReactNode {
  const done = order.status === 2
  return (
    <div className={`mn-answer ${done ? 'ok' : 'fail'}`}>
      <div className="mn-answer-big">
        {done ? `${order.amount > 0 ? '+' : '−'}${formatMoney(Math.abs(order.amount))}` : 'Không thực hiện'}
      </div>
      {done ? (
        <p>Số dư sau lệnh: <b>{formatMoney(order.balanceAfter ?? 0)}</b> · mã <b>{order.code}</b> · #{order.id}</p>
      ) : (
        <p>{order.note ?? 'Lệnh bị từ chối.'} · mã {order.code} · #{order.id}</p>
      )}
      <button type="button" className="btn" onClick={onClose}>Đóng</button>
    </div>
  )
}

/** The history's status chips: all, done, refused (the awaiting ones are the queue's). */
type HistoryStatus = 'all' | 2 | 3

const STATUS_CHIPS: ReadonlyArray<{ key: HistoryStatus; label: string }> = [
  { key: 'all', label: 'Tất cả' },
  { key: 2, label: 'Thành công' },
  { key: 3, label: 'Từ chối' },
]

/** What the admin looks for: a transaction code, an order by its id, or a player. */
type Find = { kind: 'code'; code: string } | { kind: 'order'; id: number } | { kind: 'player'; id: number; label: string }

/** A code has a letter (an all-digit text is a player's id; "#" and digits an order's id). */
const CODE = /^(?=.*[a-z])[2-9a-hj-np-z]{6}$/i

/** The admin's text read as a find: a code, #an order, a player's id, or a name looked up in the players' list. */
async function findOf(text: string): Promise<Find | 'none' | null> {
  const term = text.trim()
  if (!term) return null
  if (CODE.test(term)) return { kind: 'code', code: term.toUpperCase() }
  if (/^#\d+$/.test(term)) return { kind: 'order', id: Number(term.slice(1)) }
  if (/^\d+$/.test(term)) return { kind: 'player', id: Number(term), label: `#${term}` }
  const name = term.replace(/^@/, '')
  const found = await api.listPlayers({ search: name, page: 1, size: 5 }).catch(() => null)
  if (!found || !found.ok) return 'none'
  const player = found.value.items.find((p) => p.username.toLowerCase() === name.toLowerCase()) ?? found.value.items[0]
  return player ? { kind: 'player', id: player.id, label: `@${player.username}` } : 'none'
}

const SIZE = 20

/**
 * The list of one source, newest first: the admin's own orders (source 1, "Cộng / trừ tiền") or the players' requests (source 2, "Nạp
 * tiền" / "Rút tiền"), of one direction when given (1 coins in, -1 coins out). Each row shows its transaction code — what the player reads —
 * and its id. A request shows the slip its player typed; an order, the admin's reason. It reads itself again every half minute, when
 * refreshKey changes, and — after a decision on the page (decided) — every two seconds until the decided requests have ended.
 */
export function AdjustmentTable({ source, direction, refreshKey, onExpired, names, decided, onFollowed }: {
  source: 1 | 2
  direction?: 1 | -1
  refreshKey: number
  onExpired: () => void
  /** Bank key → name, for a request's bank column (source 2). */
  names?: Map<string, string>
  /** The latest request decided on the page: followed until the worker has carried it out. */
  decided?: { id: number; n: number } | null
  /** Every followed request has ended (the page reads what they changed: the held total, the counts). */
  onFollowed?: () => void
}): ReactNode {
  const [rows, setRows] = useState<MoneyAdjustment[]>([])
  const [more, setMore] = useState(false)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [status, setStatus] = useState<HistoryStatus>('all')
  const [term, setTerm] = useState('')
  const [find, setFind] = useState<Find | null>(null)
  const [findNote, setFindNote] = useState('')
  const [tick, setTick] = useState(0)
  const [flipped, setFlipped] = useState<ReadonlySet<number>>(new Set())
  const open = useRef(SIZE)
  const following = useRef(new Set<number>())
  const statuses = useRef(new Map<number, number>())
  const asked = useRef('')
  const followedRef = useRef(onFollowed)
  followedRef.current = onFollowed
  const requests = source === 2

  const queryKey = JSON.stringify([source, direction, status, find])
  const query = (): Parameters<typeof api.listMoneyAdjustments>[0] => ({
    source,
    direction,
    status: status === 'all' ? undefined : status,
    ...(find?.kind === 'code' ? { code: find.code } : find?.kind === 'order' ? { id: find.id } : find?.kind === 'player' ? { player: find.id } : {}),
  })

  useEffect(() => {
    const timer = setInterval(() => setTick((x) => x + 1), 30_000)
    return () => clearInterval(timer)
  }, [])

  useEffect(() => {
    let live = true
    // Another query: back to its first page, and say it is loading; the same query again: read as many rows as are open, quietly.
    if (asked.current !== queryKey) {
      asked.current = queryKey
      open.current = SIZE
      statuses.current = new Map()
      setRows([])
      setLoading(true)
    }
    const size = Math.min(200, open.current)
    api.listMoneyAdjustments({ ...query(), size }).then((result) => {
      if (!live) return
      if (result.ok) {
        const changed = result.value.filter((r) => statuses.current.has(r.id) && statuses.current.get(r.id) !== r.status).map((r) => r.id)
        statuses.current = new Map(result.value.map((r) => [r.id, r.status]))
        if (changed.length > 0) setFlipped(new Set(changed))
        const followed = following.current.size
        for (const id of following.current) {
          const row = result.value.find((r) => r.id === id)
          if (!row || row.status >= 2) following.current.delete(id)
        }
        if (followed > 0 && following.current.size === 0) followedRef.current?.()
        setRows(result.value)
        setMore(result.value.length === size)
        setError('')
      } else if (result.status === 401) {
        onExpired()
      } else {
        setError((e) => e || (requests ? 'Không tải được lịch sử yêu cầu.' : 'Không tải được lịch sử cộng/trừ tiền.'))
      }
      setLoading(false)
    }).catch(() => { if (live) setLoading(false) })
    return () => { live = false }
  }, [queryKey, refreshKey, tick, onExpired])

  // A decision on the page: read again in a moment, then every two seconds while a decided request has not ended (eight reads at most).
  useEffect(() => {
    if (!decided) return
    following.current.add(decided.id)
    let reads = 0
    let timer = 0
    const step = (): void => {
      reads++
      setTick((x) => x + 1)
      if (following.current.size > 0 && reads < 8) timer = window.setTimeout(step, 2_000)
    }
    timer = window.setTimeout(step, 1_500)
    return () => window.clearTimeout(timer)
  }, [decided])

  async function loadMore(): Promise<void> {
    const last = rows[rows.length - 1]
    if (!last) return
    const result = await api.listMoneyAdjustments({ ...query(), before: last.id, size: SIZE })
    if (result.ok) {
      setRows((x) => [...x, ...result.value])
      setMore(result.value.length === SIZE)
      open.current = rows.length + result.value.length
      for (const r of result.value) statuses.current.set(r.id, r.status)
    } else if (result.status === 401) {
      onExpired()
    }
  }

  async function search(): Promise<void> {
    setFindNote('')
    const found = await findOf(term)
    if (found === 'none') {
      setFindNote('Không tìm thấy.')
      return
    }
    setFind(found)
  }

  const empty = find
    ? 'Không có kết quả.'
    : requests
      ? direction === 1 ? 'Chưa có yêu cầu nạp nào.' : direction === -1 ? 'Chưa có yêu cầu rút nào.' : 'Chưa có yêu cầu nào.'
      : direction === 1 ? 'Chưa có lệnh cộng tiền nào.' : direction === -1 ? 'Chưa có lệnh trừ tiền nào.' : 'Chưa có lệnh cộng/trừ tiền nào.'
  const cols = 8
  const findLabel = find ? (find.kind === 'code' ? `Mã ${find.code}` : find.kind === 'order' ? `Lệnh #${find.id}` : `Người chơi ${find.label}`) : ''

  return (
    <>
      <div className="mn-hbar">
        <form className="input-ic mn-hsearch" onSubmit={(e) => { e.preventDefault(); void search() }}>
          <Icon name="search" />
          <input className="input" placeholder="Mã giao dịch, #số lệnh, ID hoặc tên tài khoản — Enter" value={term}
            onChange={(e) => {
              setTerm(e.target.value)
              if (!e.target.value.trim()) { setFind(null); setFindNote('') }
            }} />
        </form>
        <div className="chips">
          {STATUS_CHIPS.map((c) => (
            <button key={c.key} type="button" className={`chip${status === c.key ? ' active' : ''}`} onClick={() => setStatus(c.key)}>{c.label}</button>
          ))}
        </div>
        {find ? <button type="button" className="chip active mn-findchip" title="Bỏ tìm" onClick={() => { setFind(null); setTerm('') }}>{findLabel} ✕</button> : null}
        {findNote ? <span className="muted-sm">{findNote}</span> : null}
      </div>
      {error ? <div className="mn-error" role="alert">{error}</div> : null}
      <div className="table-wrap">
        <table className="tbl mn-htable">
          <thead>
            <tr>
              <th>Mã GD</th>
              <th>Loại</th>
              <th>Người chơi</th>
              <th style={{ textAlign: 'right' }}>Số tiền</th>
              {requests ? <th>Ngân hàng · phiếu</th> : <th>Lý do</th>}
              <th>Trạng thái</th>
              <th style={{ textAlign: 'right' }}>Số dư sau</th>
              <th>{requests ? 'Người duyệt · lúc' : 'Người làm · lúc'}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((o) => {
              const s = STATUS[o.status] ?? { text: String(o.status), cls: 'wait' }
              const into = o.amount > 0
              const slip = [o.slipName, o.slipNumber, o.slipCode].filter((x) => x).join(' · ')
              const bank = o.bankKey ? names?.get(o.bankKey) ?? o.bankKey : null
              const by = o.status === 0 ? '—' : (o.decidedBy ?? o.createdBy).replace(/^admin:/, '').replace(/^player:\d+$/, 'người chơi')
              return (
                <tr key={o.id} className="mn-hrow" data-id={o.id} data-code={o.code}>
                  <td><span className="mn-code sm">{o.code}</span><div className="muted-sm mn-id">#{o.id}</div></td>
                  <td>
                    <span className={`mn-dir ${into ? 'add' : 'take'}`}>{requests ? (into ? 'Nạp' : 'Rút') : (into ? 'Cộng' : 'Trừ')}</span>
                  </td>
                  <td>
                    <div className="nm">{o.displayName || o.username}</div>
                    <div className="muted-sm">@{o.username} · #{o.playerId}{o.isTestAccount ? <span className="mn-test">TEST</span> : null}</div>
                  </td>
                  <td className={`num mn-delta ${into ? 'add' : 'take'}`}>{into ? '+' : '−'}{formatMoney(Math.abs(o.amount))}</td>
                  {requests
                    ? <td>{bank ? <span className="mn-bankchip sm" title={bank}><span className="mn-bankchip-dot" aria-hidden="true" />{bank}</span> : null}<div className="muted-sm mn-reason" title={slip}>{slip || '—'}</div></td>
                    : <td><span className="mn-reason" title={o.reason}>{o.reason}</span></td>}
                  <td>
                    <span className={`pill ${s.cls}${flipped.has(o.id) ? ' mn-flip' : ''}`} title={o.note ?? undefined}>{s.text}</span>
                    {o.note && o.status !== 2 ? <div className="muted-sm mn-note">{o.note}</div> : null}
                  </td>
                  <td className="num">{o.balanceAfter != null ? formatMoney(o.balanceAfter) : '—'}</td>
                  <td><span className="muted-sm">{by}{o.status === 0 ? '' : ` · ${new Date(o.decidedAt ?? o.createdAt).toLocaleString('vi-VN')}`}</span></td>
                </tr>
              )
            })}
            {!loading && rows.length === 0 ? <tr><td colSpan={cols} className="tbl-empty">{empty}</td></tr> : null}
            {loading && rows.length === 0 ? <tr><td colSpan={cols} className="tbl-empty">Đang tải…</td></tr> : null}
          </tbody>
        </table>
      </div>
      {more ? (
        <div className="tbl-foot"><span /><button type="button" className="btn sm" onClick={() => void loadMore()}>Xem thêm</button></div>
      ) : null}
    </>
  )
}
