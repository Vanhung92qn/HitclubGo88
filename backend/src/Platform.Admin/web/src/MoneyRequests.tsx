import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { MoneyAdjustment, MoneyRequestSettings } from './api'
import { AdjustmentTable, formatMoney, MOST_AMOUNT } from './MoneyAdjust'
import './money.css'

// The players' money requests (docs/THIET-KE-NAP-RUT.md §8): a deposit page and a withdrawal page apart (the owner, 2026-11-23), each its
// own queue and history; and the rules card on the settings page. Amounts read "tiền" (formatMoney), the player's familiar word.

const DECIDE_ERRORS: Record<string, string> = {
  not_awaiting: 'Yêu cầu này đã được xử lý.',
  bad_note: 'Từ chối cần ghi lý do (tối đa 200 ký tự).',
  forbidden: 'Chỉ superadmin được duyệt.',
  csrf: 'Phiên làm việc hết hạn bảo vệ. Hãy tải lại trang.',
}

/** A bank by name, as a small gold chip (the logo lives on the player site, another origin). */
export function BankChip({ name }: { name: string }): ReactNode {
  return <span className="mn-bankchip" title={name}><span className="mn-bankchip-dot" aria-hidden="true" />{name}</span>
}

/** One deposit (direction 1) or withdrawal (direction -1) page: its queue of awaiting requests and its history. */
export function RequestsPage({ direction, onExpired }: { direction: 1 | -1; onExpired: () => void }): ReactNode {
  const deposit = direction === 1
  const word = deposit ? 'nạp' : 'rút'
  const [refresh, setRefresh] = useState(0)
  const [settings, setSettings] = useState<MoneyRequestSettings | null>(null)

  useEffect(() => {
    let live = true
    const ask = (): void => {
      api.getMoneyRequestSettings().then((result) => {
        if (!live) return
        if (result.ok) setSettings(result.value)
        else if (result.status === 401) onExpired()
      }).catch(() => undefined)
    }
    ask()
    const timer = setInterval(ask, 5_000)
    return () => { live = false; clearInterval(timer) }
  }, [refresh, onExpired])

  const names = new Map((settings?.banks ?? []).map((b) => [b.key, b.name]))
  const waiting = settings ? (deposit ? settings.awaitingDeposits : settings.awaitingWithdrawals) : 0

  return (
    <>
      <div className="page-head mn-head-gold">
        <div>
          <h1 className="page-title reveal">{deposit ? 'Nạp tiền' : 'Rút tiền'}</h1>
          <p className="page-sub reveal d1">
            {deposit
              ? 'Yêu cầu nạp tiền người chơi gửi từ màn Nạp trong game. Duyệt đúng số hoặc từ chối kèm lý do; duyệt xong tiền vào tài khoản và người chơi nhận thư.'
              : 'Yêu cầu rút tiền người chơi gửi từ màn Rút trong game. Tiền đã được tạm giữ từ lúc gửi: duyệt thì tiền ra khỏi lưu thông, từ chối thì tiền về lại tài khoản.'}
          </p>
        </div>
        <div className="mn-head-stat reveal d1">
          <span className="mn-head-stat-n">{waiting}</span>
          <span className="mn-head-stat-l">yêu cầu {word}<br />chờ duyệt</span>
        </div>
      </div>

      {!deposit && settings && settings.held > 0 ? (
        <div className="mn-held-banner reveal d1">
          <Icon name="wallet" /> Đang tạm giữ cho các yêu cầu rút: <b>{formatMoney(settings.held)}</b>
        </div>
      ) : null}

      <div className="card card-pad reveal d1 mn-card-gold" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <Icon name="bell" />
          <h3>Yêu cầu {word} chờ duyệt</h3>
          <span className="sub">Cũ nhất trước · tự làm mới 5 giây</span>
        </div>
        <RequestQueue direction={direction} names={names} refreshKey={refresh} onDecided={() => setRefresh((x) => x + 1)} onExpired={onExpired} />
      </div>

      <div className="card card-pad reveal d2">
        <div className="card-head">
          <Icon name="wallet" />
          <h3>Lịch sử {word} tiền</h3>
          <span className="sub">Mọi yêu cầu {word} của người chơi · mới nhất trước</span>
        </div>
        <AdjustmentTable key={word} source={2} direction={direction} names={names} refreshKey={refresh} onExpired={onExpired} />
      </div>
    </>
  )
}

/** The requests of one direction awaiting a decision, oldest first, asked again every five seconds. */
function RequestQueue({ direction, names, refreshKey, onDecided, onExpired }: {
  direction: 1 | -1
  names: Map<string, string>
  refreshKey: number
  onDecided: () => void
  onExpired: () => void
}): ReactNode {
  const [rows, setRows] = useState<MoneyAdjustment[] | null>(null)
  const [error, setError] = useState('')
  const [tick, setTick] = useState(0)

  useEffect(() => {
    const timer = setInterval(() => setTick((x) => x + 1), 5_000)
    return () => clearInterval(timer)
  }, [])

  useEffect(() => {
    let live = true
    api.listMoneyAdjustments({ source: 2, status: 0, direction, size: 100 }).then((result) => {
      if (!live) return
      if (result.ok) { setRows([...result.value].reverse()); setError('') }
      else if (result.status === 401) onExpired()
      else setError('Không tải được yêu cầu chờ duyệt.')
    })
    return () => { live = false }
  }, [direction, refreshKey, tick, onExpired])

  function decided(): void {
    setTick((x) => x + 1)
    onDecided()
  }

  return (
    <>
      {error ? <div className="mn-error" role="alert">{error}</div> : null}
      {rows && rows.length === 0 ? <div className="muted-sm mn-empty">Không có yêu cầu {direction === 1 ? 'nạp' : 'rút'} nào chờ duyệt. 🎉</div> : null}
      {rows === null ? <div className="muted-sm mn-empty">Đang tải…</div> : null}
      <div className="mn-queue">
        {rows?.map((r) => <RequestCard key={r.id} request={r} bankName={r.bankKey ? names.get(r.bankKey) ?? r.bankKey : null} onDecided={decided} onExpired={onExpired} />)}
      </div>
    </>
  )
}

function RequestCard({ request, bankName, onDecided, onExpired }: { request: MoneyAdjustment; bankName: string | null; onDecided: () => void; onExpired: () => void }): ReactNode {
  const deposit = request.amount > 0
  const [mode, setMode] = useState<'idle' | 'approve' | 'refuse'>('idle')
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function decide(approve: boolean): Promise<void> {
    setBusy(true)
    setError('')
    const result = await api.decideMoneyRequest(request.id, approve, note.trim()).catch(() => null)
    setBusy(false)
    if (result === null) { setError('Mất kết nối. Bấm lại — yêu cầu không bị duyệt hai lần.'); return }
    if (result.ok) { onDecided(); return }
    if (result.status === 401) { onExpired(); return }
    setError(DECIDE_ERRORS[result.error] ?? 'Không gửi được quyết định.')
    if (result.error === 'not_awaiting') onDecided()
  }

  return (
    <div className={`mn-request ${deposit ? 'add' : 'take'}`}>
      <div className="mn-request-top">
        <span className={`mn-dir ${deposit ? 'add' : 'take'}`}>{deposit ? 'Nạp tiền' : 'Rút tiền'}</span>
        <span className={`mn-request-amount ${deposit ? 'add' : 'take'}`}>{formatMoney(Math.abs(request.amount))}</span>
        <span className="muted-sm mn-request-id">#{request.id} · {new Date(request.createdAt).toLocaleString('vi-VN')}</span>
      </div>
      <div className="mn-request-who">
        <b>{request.displayName || request.username}</b> <span className="muted-sm">@{request.username} · #{request.playerId}{request.isTestAccount ? ' · test' : ''}</span>
        {bankName ? <BankChip name={bankName} /> : null}
      </div>
      <dl className="mn-request-facts">
        <div><dt>Số dư hiện tại</dt><dd>{request.main != null ? formatMoney(request.main) : '—'}</dd></div>
        {deposit ? null : <div><dt>Đang giữ</dt><dd>{request.held != null ? formatMoney(request.held) : '—'}</dd></div>}
        <div><dt>{deposit ? 'Người gửi' : 'Chủ tài khoản'}</dt><dd>{request.slipName ?? '—'}</dd></div>
        {deposit ? <div><dt>Ghi chú</dt><dd>{request.slipCode ?? '—'}</dd></div> : <div><dt>Số tài khoản</dt><dd>{request.slipNumber ?? '—'}</dd></div>}
      </dl>
      {error ? <p className="mn-error" role="alert">{error}</p> : null}
      {mode === 'idle' ? (
        <div className="mn-actions">
          <button type="button" className="btn sm ghost" onClick={() => setMode('refuse')}>Từ chối</button>
          <button type="button" className="btn sm primary mn-gold-btn" onClick={() => setMode('approve')}><Icon name="check" /> Duyệt</button>
        </div>
      ) : mode === 'approve' ? (
        <div className="mn-confirm add">
          <p>Duyệt: {deposit ? 'cộng' : 'rút'} <b>{formatMoney(Math.abs(request.amount))}</b> {deposit ? 'vào tài khoản' : '(số tiền đang giữ bị huỷ)'} của <b>@{request.username}</b>?</p>
          <div className="mn-actions">
            <button type="button" className="btn sm ghost" disabled={busy} onClick={() => setMode('idle')}>Huỷ</button>
            <button type="button" className="btn sm primary mn-gold-btn" disabled={busy} onClick={() => void decide(true)}>{busy ? 'Đang gửi…' : 'Xác nhận duyệt'}</button>
          </div>
        </div>
      ) : (
        <div className="mn-confirm take">
          <input className="input" maxLength={200} autoFocus disabled={busy} placeholder="Lý do từ chối (người chơi sẽ thấy)" value={note} onChange={(e) => setNote(e.target.value)} />
          {deposit ? null : <p className="muted-sm">Số tiền đang giữ sẽ được trả lại tài khoản.</p>}
          <div className="mn-actions">
            <button type="button" className="btn sm ghost" disabled={busy} onClick={() => setMode('idle')}>Huỷ</button>
            <button type="button" className="btn sm danger" disabled={busy || note.trim().length === 0} onClick={() => void decide(false)}>{busy ? 'Đang gửi…' : 'Xác nhận từ chối'}</button>
          </div>
        </div>
      )}
    </div>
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
        <span className={open ? 'mn-on' : 'mn-off'}>{open ? 'Đang mở: người chơi gửi được yêu cầu nạp/rút' : 'Đang đóng: người chơi không gửi được yêu cầu'}</span>
      </label>
      <div className="mn-settings-grid">
        {field('depositLeast', 'Nạp tối thiểu')}
        {field('depositMost', 'Nạp tối đa')}
        {field('withdrawLeast', 'Rút tối thiểu')}
        {field('withdrawMost', 'Rút tối đa')}
        {field('pendingMost', 'Số yêu cầu chờ tối đa (mỗi loại)', false)}
      </div>
      <p className="muted-sm">
        Đang chờ duyệt: {settings.awaitingDeposits} nạp · {settings.awaitingWithdrawals} rút · đang giữ {formatMoney(settings.held)}.
        Lần đổi gần nhất: {settings.changedBy.replace(/^admin:/, '')} · {new Date(settings.changedAt).toLocaleString('vi-VN')}.
      </p>
      <div className="mn-actions">
        {message ? <span className="muted-sm">{message}</span> : null}
        <button type="button" className="btn sm primary mn-gold-btn" disabled={!valid || saving} onClick={() => void save()}>{saving ? 'Đang lưu…' : 'Lưu cài đặt'}</button>
      </div>
    </div>
  )
}
