import { Fragment, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { MoneyAdjustment, MoneyRequestSettings } from './api'
import { AdjustmentTable, formatMoney, MOST_AMOUNT } from './MoneyAdjust'
import './money.css'

// The players' money requests (docs/THIET-KE-NAP-RUT.md §8–§9): a deposit page and a withdrawal page apart, each its queue — a table that
// stays readable at hundreds of requests (the owner, 2026-11-23) — and its history; the rules card lives on the settings page. Nothing
// is reloaded by hand: the queue reads itself every few seconds, a decision leaves it at once, and the history follows the decided
// requests until the worker has carried them out. The admin host allows 60 requests a minute per address, so the pages poll sparingly.

const DECIDE_ERRORS: Record<string, string> = {
  not_awaiting: 'Yêu cầu này đã được xử lý.',
  bad_note: 'Từ chối cần ghi lý do (tối đa 200 ký tự).',
  forbidden: 'Chỉ superadmin được duyệt.',
  csrf: 'Phiên làm việc hết hạn bảo vệ. Hãy tải lại trang.',
  [api.STEP_UP_REQUIRED]: api.STEP_UP_WORDS,
}

/** How often the queue reads itself, and the settings (the held total, both counts, the banks' names). */
const QUEUE_EVERY = 5_000
const SETTINGS_EVERY = 20_000

/** Read at most this many awaiting requests (pages of 200, newest first). */
const QUEUE_MOST = 1_000

/** A bank by name, as a small gold chip (the logo lives on the player site, another origin). */
export function BankChip({ name }: { name: string }): ReactNode {
  return <span className="mn-bankchip" title={name}><span className="mn-bankchip-dot" aria-hidden="true" />{name}</span>
}

/** One deposit (direction 1) or withdrawal (direction -1) page: its queue of awaiting requests and its history. */
export function RequestsPage({ direction, onExpired }: { direction: 1 | -1; onExpired: () => void }): ReactNode {
  const deposit = direction === 1
  const word = deposit ? 'nạp' : 'rút'
  const [settings, setSettings] = useState<MoneyRequestSettings | null>(null)
  const [settingsTick, setSettingsTick] = useState(0)
  const [waiting, setWaiting] = useState<number | null>(null)
  const [arrivals, setArrivals] = useState(0)
  const [decided, setDecided] = useState<{ id: number; n: number } | null>(null)

  useEffect(() => {
    let live = true
    const ask = (): void => {
      api.getMoneyRequestSettings().then((result) => {
        if (!live) return
        if (result.ok) {
          setSettings(result.value)
          api.tellAwaiting({ deposits: result.value.awaitingDeposits, withdrawals: result.value.awaitingWithdrawals })
        } else if (result.status === 401) onExpired()
      }).catch(() => undefined)
    }
    ask()
    const timer = setInterval(ask, SETTINGS_EVERY)
    return () => { live = false; clearInterval(timer) }
  }, [settingsTick, onExpired])

  const names = useMemo(() => new Map((settings?.banks ?? []).map((b) => [b.key, b.name])), [settings])

  // The queue's own count is the page's and the nav's at once; the held total and the other direction come with the settings.
  function counted(n: number): void {
    setWaiting(n)
    api.tellAwaiting(deposit ? { deposits: n } : { withdrawals: n })
  }

  // A decision: the history follows the request until it ends, then the settings are read again (the held total, the counts).
  function onDecided(id: number): void {
    setDecided((d) => ({ id, n: (d?.n ?? 0) + 1 }))
  }

  return (
    <>
      <div className="page-head mn-head-gold">
        <div>
          <h1 className="page-title reveal">{deposit ? 'Nạp tiền' : 'Rút tiền'}</h1>
        </div>
        <div className="mn-head-stats reveal d1">
          <div className="mn-head-stat">
            <span key={waiting ?? -1} className="mn-head-stat-n">{waiting ?? '—'}</span>
            <span className="mn-head-stat-l">yêu cầu {word}<br />chờ duyệt</span>
          </div>
          {!deposit && settings ? (
            <div className="mn-head-stat take">
              <span className="mn-head-stat-n sm">{formatMoney(settings.held)}</span>
              <span className="mn-head-stat-l">đang<br />tạm giữ</span>
            </div>
          ) : null}
        </div>
      </div>

      <div className="card card-pad reveal d1 mn-card-gold mn-qbox" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <Icon name="bell" />
          <h3>Yêu cầu {word} chờ duyệt</h3>
        </div>
        <RequestQueue direction={direction} names={names} onCount={counted} onArrivals={() => setArrivals((x) => x + 1)}
          onDecided={onDecided} onExpired={onExpired} />
      </div>

      <div className="card card-pad reveal d2">
        <div className="card-head">
          <Icon name="wallet" />
          <h3>Lịch sử {word} tiền</h3>
        </div>
        <AdjustmentTable key={word} source={2} direction={direction} names={names} refreshKey={arrivals} decided={decided}
          onFollowed={() => setSettingsTick((x) => x + 1)} onExpired={onExpired} />
      </div>
    </>
  )
}

type Sort = 'old' | 'new' | 'big'

/** The awaiting requests of one direction, newest first, up to QUEUE_MOST (pages of 200 — the list function's most). */
async function readAwaiting(direction: 1 | -1): Promise<api.Result<MoneyAdjustment[]>> {
  const all: MoneyAdjustment[] = []
  let before: number | undefined
  while (all.length < QUEUE_MOST) {
    const result = await api.listMoneyAdjustments({ source: 2, status: 0, direction, size: 200, before })
    if (!result.ok) return result
    all.push(...result.value)
    if (result.value.length < 200) break
    before = result.value[result.value.length - 1].id
  }
  return { ok: true, value: all }
}

/** How long a request has waited, and how loud to say it (a quarter of an hour warm, an hour late). */
function waited(createdAt: string, now: number): { text: string; cls: string } {
  const minutes = Math.max(0, Math.floor((now - new Date(createdAt).getTime()) / 60_000))
  const text = minutes < 1 ? 'vừa xong' : minutes < 60 ? `${minutes} phút` : minutes < 1_440 ? `${Math.floor(minutes / 60)} giờ` : `${Math.floor(minutes / 1_440)} ngày`
  return { text, cls: minutes >= 60 ? 'late' : minutes >= 15 ? 'warm' : '' }
}

function RequestQueue({ direction, names, onCount, onArrivals, onDecided, onExpired }: {
  direction: 1 | -1
  names: Map<string, string>
  onCount: (n: number) => void
  onArrivals: () => void
  onDecided: (id: number) => void
  onExpired: () => void
}): ReactNode {
  const deposit = direction === 1
  const word = deposit ? 'nạp' : 'rút'
  const [rows, setRows] = useState<MoneyAdjustment[] | null>(null)
  const [error, setError] = useState('')
  const [tick, setTick] = useState(0)
  const [search, setSearch] = useState('')
  const [sort, setSort] = useState<Sort>('old')
  const [open, setOpen] = useState<{ id: number; mode: 'approve' | 'refuse' } | null>(null)
  const [leaving, setLeaving] = useState<ReadonlyMap<number, 'ok' | 'no'>>(new Map())
  const [fresh, setFresh] = useState<ReadonlySet<number>>(new Set())
  const seen = useRef<Set<number> | null>(null)
  // Requests decided here: a read that left before the decision may still list them — they stay out of the queue for a minute.
  const gone = useRef(new Map<number, number>())
  const callbacks = useRef({ onCount, onArrivals, onExpired })
  callbacks.current = { onCount, onArrivals, onExpired }

  useEffect(() => {
    const timer = setInterval(() => setTick((x) => x + 1), QUEUE_EVERY)
    return () => clearInterval(timer)
  }, [])

  useEffect(() => {
    let live = true
    readAwaiting(direction).then((result) => {
      if (!live) return
      if (!result.ok) {
        if (result.status === 401) callbacks.current.onExpired()
        else setError((e) => e || 'Không tải được yêu cầu chờ duyệt.')
        return
      }
      const now = Date.now()
      for (const [id, at] of gone.current) if (now - at > 60_000) gone.current.delete(id)
      const list = result.value.filter((r) => !gone.current.has(r.id))
      // A request that was not there at the last read glows a moment (never on the first read).
      if (seen.current) {
        const arrived = list.filter((r) => !seen.current!.has(r.id)).map((r) => r.id)
        if (arrived.length > 0) {
          setFresh(new Set(arrived))
          callbacks.current.onArrivals()
        }
      }
      seen.current = new Set(list.map((r) => r.id))
      setRows(list)
      setError('')
      callbacks.current.onCount(list.length)
    }).catch(() => { if (live) setError((e) => e || 'Mất kết nối, đang thử lại…') })
    return () => { live = false }
  }, [direction, tick])

  const shown = useMemo(() => {
    const term = search.trim().toLowerCase()
    const list = (rows ?? []).filter((r) => {
      if (!term) return true
      const bank = r.bankKey ? names.get(r.bankKey) ?? r.bankKey : ''
      return [r.code, `#${r.id}`, r.username, r.displayName, String(r.playerId), r.slipName, r.slipNumber, r.slipCode, bank]
        .some((field) => (field ?? '').toLowerCase().includes(term))
    })
    return list.sort((a, b) => sort === 'big' ? Math.abs(b.amount) - Math.abs(a.amount) || a.id - b.id : sort === 'new' ? b.id - a.id : a.id - b.id)
  }, [rows, search, sort, names])

  const total = shown.reduce((sum, r) => sum + Math.abs(r.amount), 0)
  const now = Date.now()

  function ended(id: number, approved: boolean): void {
    gone.current.set(id, Date.now())
    setOpen(null)
    setLeaving((m) => new Map(m).set(id, approved ? 'ok' : 'no'))
    onDecided(id)
    window.setTimeout(() => {
      setRows((list) => {
        const next = list ? list.filter((x) => x.id !== id) : list
        if (next) callbacks.current.onCount(next.length)
        return next
      })
      setLeaving((m) => { const n = new Map(m); n.delete(id); return n })
    }, 650)
  }

  return (
    <>
      <div className="mn-qbar">
        <div className="input-ic mn-qsearch">
          <Icon name="search" />
          <input className="input" placeholder="Tìm mã giao dịch, tài khoản, tên, số tài khoản…" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        <select className="select mn-qsort" aria-label="Sắp xếp" value={sort} onChange={(e) => setSort(e.target.value as Sort)}>
          <option value="old">Cũ nhất trước</option>
          <option value="new">Mới nhất trước</option>
          <option value="big">Số tiền lớn nhất</option>
        </select>
        <div className="mn-qsum">
          <span><b>{shown.length}</b> yêu cầu</span>
          <span className={`mn-qsum-total ${deposit ? 'add' : 'take'}`}>{formatMoney(total)}</span>
        </div>
      </div>
      {error ? <div className="mn-error" role="alert">{error}</div> : null}
      <div className="table-wrap mn-qwrap">
        <table className="tbl mn-qtable">
          <thead>
            <tr>
              <th>Mã GD</th>
              <th>Thời gian</th>
              <th>Người chơi</th>
              <th>Ngân hàng</th>
              <th>{deposit ? 'Người gửi · ghi chú' : 'Chủ tài khoản · số TK'}</th>
              <th className="num">Số dư</th>
              <th className="num">Số tiền</th>
              <th aria-label="Thao tác" />
            </tr>
          </thead>
          <tbody>
            {shown.map((r) => (
              <QueueRow key={r.id} request={r} bank={r.bankKey ? names.get(r.bankKey) ?? r.bankKey : null} now={now}
                mode={open?.id === r.id ? open.mode : null} leaving={leaving.get(r.id) ?? null} fresh={fresh.has(r.id)}
                onOpen={(mode) => setOpen({ id: r.id, mode })} onClose={() => setOpen(null)}
                onEnded={(approved) => ended(r.id, approved)} onGone={() => { gone.current.set(r.id, Date.now()); setTick((x) => x + 1) }}
                onExpired={onExpired} />
            ))}
            {rows !== null && shown.length === 0 ? (
              <tr><td colSpan={8} className="tbl-empty">{search.trim() ? 'Không có yêu cầu nào khớp.' : `Không có yêu cầu ${word} nào chờ duyệt.`}</td></tr>
            ) : null}
            {rows === null && !error ? <tr><td colSpan={8} className="tbl-empty">Đang tải…</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}

function QueueRow({ request, bank, now, mode, leaving, fresh, onOpen, onClose, onEnded, onGone, onExpired }: {
  request: MoneyAdjustment
  bank: string | null
  now: number
  mode: 'approve' | 'refuse' | null
  leaving: 'ok' | 'no' | null
  fresh: boolean
  onOpen: (mode: 'approve' | 'refuse') => void
  onClose: () => void
  onEnded: (approved: boolean) => void
  onGone: () => void
  onExpired: () => void
}): ReactNode {
  const deposit = request.amount > 0
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const age = waited(request.createdAt, now)
  const at = new Date(request.createdAt)

  async function decide(approve: boolean): Promise<void> {
    setBusy(true)
    setError('')
    const result = await api.decideMoneyRequest(request.id, approve, note.trim()).catch(() => null)
    setBusy(false)
    if (result === null) { setError('Mất kết nối. Bấm lại — yêu cầu không bị xử lý hai lần.'); return }
    if (result.ok) { onEnded(approve); return }
    if (result.status === 401) { onExpired(); return }
    setError(DECIDE_ERRORS[result.error] ?? 'Không gửi được quyết định.')
    if (result.error === 'not_awaiting') onGone()
  }

  const rowClass = ['mn-qrow', deposit ? 'add' : 'take', mode ? 'open' : '', leaving ? `gone ${leaving}` : '', fresh ? 'fresh' : ''].filter(Boolean).join(' ')
  return (
    <Fragment>
      <tr className={rowClass} data-id={request.id} data-code={request.code}>
        <td>
          <span className="mn-code" title="Mã giao dịch người chơi thấy">{request.code}</span>
          <div className="muted-sm mn-id">#{request.id}</div>
        </td>
        <td className="mn-when">
          <div className="mn-time">{at.toLocaleTimeString('vi-VN')}</div>
          <div className="muted-sm">{String(at.getDate()).padStart(2, '0')}/{String(at.getMonth() + 1).padStart(2, '0')} · <span className={`mn-age ${age.cls}`}>{age.text}</span></div>
        </td>
        <td>
          <div className="nm">{request.displayName || request.username}</div>
          <div className="muted-sm">@{request.username} · #{request.playerId}{request.isTestAccount ? <span className="mn-test">TEST</span> : null}</div>
        </td>
        <td>{bank ? <BankChip name={bank} /> : <span className="muted-sm">—</span>}</td>
        <td className="mn-slip">
          <div className="mn-slip-main" title={request.slipName ?? undefined}>{request.slipName ?? '—'}</div>
          <div className="muted-sm mn-slip-sub" title={(deposit ? request.slipCode : request.slipNumber) ?? undefined}>{(deposit ? request.slipCode : request.slipNumber) ?? '—'}</div>
        </td>
        <td className="num">{request.main != null ? formatMoney(request.main) : '—'}</td>
        <td className={`num mn-qamount ${deposit ? 'add' : 'take'}`}>{deposit ? '+' : '−'}{formatMoney(Math.abs(request.amount))}</td>
        <td className="mn-qactions">
          {leaving ? (
            <span className={`mn-qdone ${leaving}`}>{leaving === 'ok' ? <Icon name="check" /> : <span aria-hidden="true">✕</span>} {leaving === 'ok' ? 'Đã duyệt' : 'Đã từ chối'}</span>
          ) : (
            <>
              <button type="button" className="btn sm primary mn-gold-btn" disabled={busy} onClick={() => onOpen('approve')}><Icon name="check" /> Duyệt</button>
              <button type="button" className="btn sm ghost" disabled={busy} onClick={() => onOpen('refuse')}>Từ chối</button>
            </>
          )}
        </td>
      </tr>
      {mode && !leaving ? (
        <tr className={`mn-qconfirm ${mode === 'approve' ? 'add' : 'take'}`}>
          <td colSpan={8}>
            {mode === 'approve' ? (
              <div className="mn-qconfirm-in">
                <span>Duyệt {deposit ? 'nạp' : 'rút'} <b>{formatMoney(Math.abs(request.amount))}</b> cho <b>@{request.username}</b> · mã <b>{request.code}</b>?</span>
                <div className="mn-actions">
                  <button type="button" className="btn sm ghost" disabled={busy} onClick={onClose}>Huỷ</button>
                  <button type="button" className="btn sm primary mn-gold-btn" disabled={busy} autoFocus onClick={() => void decide(true)}>{busy ? 'Đang gửi…' : 'Xác nhận duyệt'}</button>
                </div>
              </div>
            ) : (
              <div className="mn-qconfirm-in">
                <input className="input" maxLength={200} autoFocus disabled={busy} placeholder="Lý do từ chối (người chơi thấy)" value={note}
                  onChange={(e) => setNote(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter' && note.trim()) void decide(false)
                    if (e.key === 'Escape') onClose()
                  }} />
                <div className="mn-actions">
                  <button type="button" className="btn sm ghost" disabled={busy} onClick={onClose}>Huỷ</button>
                  <button type="button" className="btn sm danger" disabled={busy || note.trim().length === 0} onClick={() => void decide(false)}>{busy ? 'Đang gửi…' : 'Xác nhận từ chối'}</button>
                </div>
              </div>
            )}
            {error ? <p className="mn-error" role="alert">{error}</p> : null}
          </td>
        </tr>
      ) : error ? (
        <tr className="mn-qconfirm take"><td colSpan={8}><p className="mn-error" role="alert">{error}</p></td></tr>
      ) : null}
    </Fragment>
  )
}

/** The rules a request is admitted under (the admin's numbers, not hard coded). */
export function RulesCard({ settings, onSaved, onExpired }: { settings: MoneyRequestSettings; onSaved: () => void; onExpired: () => void }): ReactNode {
  const [draft, setDraft] = useState<Record<string, string>>({})
  const [open, setOpen] = useState(false)
  const [saving, setSaving] = useState(false)
  const [message, setMessage] = useState('')

  useEffect(() => {
    setOpen(settings.open)
    setDraft({
      depositLeast: String(settings.depositLeast),
      depositMost: String(settings.depositMost),
      withdrawLeast: String(settings.withdrawLeast),
      withdrawMost: String(settings.withdrawMost),
      pendingMost: String(settings.pendingMost),
    })
  }, [settings])

  const n = (key: string): number => Number((draft[key] ?? '').replace(/\D/g, '') || '0')
  const valid =
    n('depositLeast') >= 1 && n('depositLeast') <= n('depositMost') && n('depositMost') <= MOST_AMOUNT &&
    n('withdrawLeast') >= 1 && n('withdrawLeast') <= n('withdrawMost') && n('withdrawMost') <= MOST_AMOUNT &&
    n('pendingMost') >= 1 && n('pendingMost') <= 20

  async function save(): Promise<void> {
    setSaving(true)
    setMessage('')
    const result = await api.setMoneyRequestSettings({
      open, depositLeast: n('depositLeast'), depositMost: n('depositMost'),
      withdrawLeast: n('withdrawLeast'), withdrawMost: n('withdrawMost'), pendingMost: n('pendingMost'),
    }).catch(() => null)
    setSaving(false)
    if (result?.ok) { setMessage('Đã lưu.'); onSaved() }
    else if (result?.status === 401) onExpired()
    else if (result?.error === api.STEP_UP_REQUIRED) setMessage(api.STEP_UP_WORDS)
    else setMessage(result?.error === 'forbidden' ? 'Chỉ superadmin được đổi cài đặt.' : 'Không lưu được: kiểm tra lại các số.')
  }

  const field = (key: string, label: string, money = true): ReactNode => (
    <div className="field">
      <label htmlFor={`mn-set-${key}`}>{label}</label>
      <input id={`mn-set-${key}`} className="input" inputMode="numeric"
        value={draft[key] ? (money ? formatMoney(n(key)) : String(n(key))) : ''}
        onChange={(e) => setDraft((d) => ({ ...d, [key]: e.target.value.replace(/\D/g, '').slice(0, money ? 13 : 2) }))} />
    </div>
  )

  return (
    <div className="mn-settings">
      <label className="mn-switch">
        <input type="checkbox" checked={open} onChange={(e) => setOpen(e.target.checked)} />
        <span className={open ? 'mn-on' : 'mn-off'}>{open ? 'Đang mở' : 'Đang đóng'}</span>
      </label>
      <div className="mn-settings-grid">
        {field('depositLeast', 'Nạp tối thiểu')}
        {field('depositMost', 'Nạp tối đa')}
        {field('withdrawLeast', 'Rút tối thiểu')}
        {field('withdrawMost', 'Rút tối đa')}
        {field('pendingMost', 'Yêu cầu chờ tối đa (mỗi loại)', false)}
      </div>
      <div className="mn-actions">
        <span className="muted-sm mn-changed">{message || `Đổi lần cuối: ${settings.changedBy.replace(/^admin:/, '')} · ${new Date(settings.changedAt).toLocaleString('vi-VN')}`}</span>
        <button type="button" className="btn sm primary mn-gold-btn" disabled={!valid || saving} onClick={() => void save()}>{saving ? 'Đang lưu…' : 'Lưu cài đặt'}</button>
      </div>
    </div>
  )
}
