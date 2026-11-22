import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import { BANKS } from './api'
import type { MoneyAdjustment, MoneyRequestSettings } from './api'
import { formatCoins, MOST_AMOUNT } from './MoneyAdjust'
import './money.css'

// The players' money requests (docs/THIET-KE-NAP-RUT.md §4): a player asks from the client's own Nạp / Rút screens; the admin approves
// or refuses here. A withdrawal's coins are held from the moment it is asked; an approval takes them out of circulation, a refusal gives
// them back. The worker moves the coins within a second or two of the decision.

const DECIDE_ERRORS: Record<string, string> = {
  not_awaiting: 'Yêu cầu này đã được xử lý.',
  bad_note: 'Từ chối cần ghi lý do (tối đa 200 ký tự).',
  forbidden: 'Chỉ superadmin được duyệt.',
  csrf: 'Phiên làm việc hết hạn bảo vệ. Hãy tải lại trang.',
}

/** The requests of one direction (1 deposits, -1 withdrawals) awaiting a decision, oldest first, asked again every five seconds. */
export function RequestQueue({ direction, refreshKey, onDecided, onExpired }: {
  direction: 1 | -1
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
      if (result.ok) {
        setRows([...result.value].reverse())
        setError('')
      } else if (result.status === 401) {
        onExpired()
      } else {
        setError('Không tải được yêu cầu chờ duyệt.')
      }
    })
    return () => {
      live = false
    }
  }, [direction, refreshKey, tick, onExpired])

  function decided(): void {
    setTick((x) => x + 1)
    onDecided()
  }

  return (
    <>
      {error ? <div className="mn-error" role="alert">{error}</div> : null}
      {rows && rows.length === 0 ? <div className="muted-sm mn-empty">Không có yêu cầu {direction === 1 ? 'nạp' : 'rút'} nào chờ duyệt.</div> : null}
      {rows === null ? <div className="muted-sm mn-empty">Đang tải…</div> : null}
      <div className="mn-queue">
        {rows?.map((r) => <RequestCard key={r.id} request={r} onDecided={decided} onExpired={onExpired} />)}
      </div>
    </>
  )
}

function RequestCard({ request, onDecided, onExpired }: { request: MoneyAdjustment; onDecided: () => void; onExpired: () => void }): ReactNode {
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
    if (result === null) {
      setError('Mất kết nối. Bấm lại — yêu cầu không bị duyệt hai lần.')
      return
    }
    if (result.ok) {
      onDecided()
      return
    }
    if (result.status === 401) {
      onExpired()
      return
    }
    setError(DECIDE_ERRORS[result.error] ?? 'Không gửi được quyết định.')
    if (result.error === 'not_awaiting') onDecided()
  }

  return (
    <div className={`mn-request ${deposit ? 'add' : 'take'}`}>
      <div className="mn-request-top">
        <span className={`mn-dir ${deposit ? 'add' : 'take'}`}>{deposit ? 'Nạp' : 'Rút'}</span>
        <span className={`mn-request-amount ${deposit ? 'add' : 'take'}`}>{formatCoins(Math.abs(request.amount))} xu</span>
        <span className="muted-sm mn-request-id">#{request.id} · {new Date(request.createdAt).toLocaleString('vi-VN')}</span>
      </div>
      <div className="mn-request-who">
        <b>{request.displayName || request.username}</b> <span className="muted-sm">@{request.username} · #{request.playerId}{request.isTestAccount ? ' · test' : ''}</span>
      </div>
      <dl className="mn-request-facts">
        <div><dt>Ví chính</dt><dd>{request.main != null ? formatCoins(request.main) : '—'}</dd></div>
        {deposit ? null : <div><dt>Đang giữ</dt><dd>{request.held != null ? formatCoins(request.held) : '—'}</dd></div>}
        <div><dt>{deposit ? 'Người gửi' : 'Chủ tài khoản'}</dt><dd>{request.slipName ?? '—'}</dd></div>
        {deposit ? <div><dt>Ghi chú</dt><dd>{request.slipCode ?? '—'}</dd></div> : <div><dt>Số tài khoản</dt><dd>{request.slipNumber ?? '—'}</dd></div>}
      </dl>
      {error ? <p className="mn-error" role="alert">{error}</p> : null}
      {mode === 'idle' ? (
        <div className="mn-actions">
          <button type="button" className="btn sm ghost" onClick={() => setMode('refuse')}>Từ chối</button>
          <button type="button" className="btn sm primary" onClick={() => setMode('approve')}><Icon name="check" /> Duyệt</button>
        </div>
      ) : mode === 'approve' ? (
        <div className="mn-confirm add">
          <p>
            Duyệt: {deposit ? 'cộng' : 'rút'} <b>{formatCoins(Math.abs(request.amount))} xu</b> {deposit ? 'vào ví chính' : '(số xu đang giữ bị huỷ)'} của <b>@{request.username}</b>?
          </p>
          <div className="mn-actions">
            <button type="button" className="btn sm ghost" disabled={busy} onClick={() => setMode('idle')}>Huỷ</button>
            <button type="button" className="btn sm primary" disabled={busy} onClick={() => void decide(true)}>{busy ? 'Đang gửi…' : 'Xác nhận duyệt'}</button>
          </div>
        </div>
      ) : (
        <div className="mn-confirm take">
          <input className="input" maxLength={200} autoFocus disabled={busy} placeholder="Lý do từ chối (người chơi sẽ thấy)" value={note} onChange={(e) => setNote(e.target.value)} />
          {deposit ? null : <p className="muted-sm">Số xu đang giữ sẽ được trả lại ví chính.</p>}
          <div className="mn-actions">
            <button type="button" className="btn sm ghost" disabled={busy} onClick={() => setMode('idle')}>Huỷ</button>
            <button type="button" className="btn sm danger" disabled={busy || note.trim().length === 0} onClick={() => void decide(false)}>{busy ? 'Đang gửi…' : 'Xác nhận từ chối'}</button>
          </div>
        </div>
      )}
    </div>
  )
}

/** The rules a request is admitted under: the admin's numbers (the owner: not hard coded). */
export function RequestSettingsCard({ refreshKey, onExpired }: { refreshKey: number; onExpired: () => void }): ReactNode {
  const [settings, setSettings] = useState<MoneyRequestSettings | null>(null)
  const [draft, setDraft] = useState<Record<string, string>>({})
  const [open, setOpen] = useState(false)
  const [saving, setSaving] = useState(false)
  const [message, setMessage] = useState('')

  useEffect(() => {
    let live = true
    api.getMoneyRequestSettings().then((result) => {
      if (!live) return
      if (result.ok) {
        setSettings(result.value)
      } else if (result.status === 401) {
        onExpired()
      }
    })
    return () => {
      live = false
    }
  }, [refreshKey, onExpired])

  useEffect(() => {
    if (!settings) return
    setOpen(settings.open)
    setDraft({
      depositLeast: String(settings.depositLeast),
      depositMost: String(settings.depositMost),
      withdrawLeast: String(settings.withdrawLeast),
      withdrawMost: String(settings.withdrawMost),
      pendingMost: String(settings.pendingMost),
      bankKey: settings.bankKey,
      accountName: settings.accountName,
      accountNumber: settings.accountNumber,
      bankBranch: settings.bankBranch,
      bankNote: settings.bankNote,
    })
  }, [settings])

  if (!settings) {
    return <div className="muted-sm">Đang tải…</div>
  }

  const n = (key: string): number => Number((draft[key] ?? '').replace(/\D/g, '') || '0')
  const t = (key: string): string => (draft[key] ?? '').trim()
  const valid =
    n('depositLeast') >= 1 && n('depositLeast') <= n('depositMost') && n('depositMost') <= MOST_AMOUNT &&
    n('withdrawLeast') >= 1 && n('withdrawLeast') <= n('withdrawMost') && n('withdrawMost') <= MOST_AMOUNT &&
    n('pendingMost') >= 1 && n('pendingMost') <= 20 &&
    BANKS.some((b) => b.key === t('bankKey')) &&
    t('accountName').length >= 1 && t('accountName').length <= 60 &&
    t('accountNumber').length >= 1 && t('accountNumber').length <= 40 &&
    t('bankBranch').length <= 60 && t('bankNote').length <= 200

  async function save(): Promise<void> {
    setSaving(true)
    setMessage('')
    const result = await api.setMoneyRequestSettings({
      open,
      depositLeast: n('depositLeast'),
      depositMost: n('depositMost'),
      withdrawLeast: n('withdrawLeast'),
      withdrawMost: n('withdrawMost'),
      pendingMost: n('pendingMost'),
      bankKey: t('bankKey'),
      accountName: t('accountName'),
      accountNumber: t('accountNumber'),
      bankBranch: t('bankBranch'),
      bankNote: t('bankNote'),
    }).catch(() => null)
    setSaving(false)
    if (result?.ok) {
      setMessage('Đã lưu.')
      const fresh = await api.getMoneyRequestSettings()
      if (fresh.ok) setSettings(fresh.value)
    } else if (result?.status === 401) {
      onExpired()
    } else {
      setMessage(result?.error === 'forbidden' ? 'Chỉ superadmin được đổi cài đặt.' : 'Không lưu được: kiểm tra lại các số.')
    }
  }

  const field = (key: string, label: string): ReactNode => (
    <div className="field">
      <label htmlFor={`mn-set-${key}`}>{label}</label>
      <input
        id={`mn-set-${key}`}
        className="input"
        inputMode="numeric"
        value={draft[key] ? formatCoins(n(key)) : ''}
        onChange={(e) => setDraft((d) => ({ ...d, [key]: e.target.value.replace(/\D/g, '').slice(0, 13) }))}
      />
    </div>
  )

  return (
    <div className="mn-settings">
      <label className="mn-switch">
        <input type="checkbox" checked={open} onChange={(e) => setOpen(e.target.checked)} />
        <span>{open ? 'Đang mở: người chơi gửi được yêu cầu nạp/rút' : 'Đang đóng: người chơi không gửi được yêu cầu'}</span>
      </label>
      <div className="mn-settings-grid">
        {field('depositLeast', 'Nạp tối thiểu')}
        {field('depositMost', 'Nạp tối đa')}
        {field('withdrawLeast', 'Rút tối thiểu')}
        {field('withdrawMost', 'Rút tối đa')}
        {field('pendingMost', 'Số yêu cầu chờ tối đa (mỗi loại)')}
      </div>

      <div className="mn-bank">
        <div className="mn-bank-head">Ngân hàng hiển thị cho người chơi khi nạp</div>
        <div className="mn-settings-grid">
          <div className="field">
            <label htmlFor="mn-bank-key">Ngân hàng</label>
            <select id="mn-bank-key" className="input" value={t('bankKey')} onChange={(e) => setDraft((d) => ({ ...d, bankKey: e.target.value }))}>
              {BANKS.map((b) => <option key={b.key} value={b.key}>{b.label}</option>)}
            </select>
          </div>
          <div className="field">
            <label htmlFor="mn-bank-holder">Chủ tài khoản</label>
            <input id="mn-bank-holder" className="input" maxLength={60} value={draft.accountName ?? ''}
              onChange={(e) => setDraft((d) => ({ ...d, accountName: e.target.value }))} />
          </div>
          <div className="field">
            <label htmlFor="mn-bank-number">Số tài khoản</label>
            <input id="mn-bank-number" className="input" maxLength={40} value={draft.accountNumber ?? ''}
              onChange={(e) => setDraft((d) => ({ ...d, accountNumber: e.target.value }))} />
          </div>
          <div className="field">
            <label htmlFor="mn-bank-branch">Chi nhánh <span className="muted-sm">(không bắt buộc)</span></label>
            <input id="mn-bank-branch" className="input" maxLength={60} value={draft.bankBranch ?? ''}
              onChange={(e) => setDraft((d) => ({ ...d, bankBranch: e.target.value }))} />
          </div>
        </div>
        <div className="field">
          <label htmlFor="mn-bank-note">Ghi chú trên màn nạp <span className="muted-sm">({t('bankNote').length}/200)</span></label>
          <input id="mn-bank-note" className="input" maxLength={200} value={draft.bankNote ?? ''}
            onChange={(e) => setDraft((d) => ({ ...d, bankNote: e.target.value }))} />
        </div>
      </div>

      <p className="muted-sm">
        Đang chờ duyệt: {settings.awaitingDeposits} nạp · {settings.awaitingWithdrawals} rút · đang giữ {formatCoins(settings.held)} xu.
        Lần đổi gần nhất: {settings.changedBy.replace(/^admin:/, '')} · {new Date(settings.changedAt).toLocaleString('vi-VN')}.
      </p>
      <div className="mn-actions">
        {message ? <span className="muted-sm">{message}</span> : null}
        <button type="button" className="btn sm primary" disabled={!valid || saving} onClick={() => void save()}>{saving ? 'Đang lưu…' : 'Lưu cài đặt'}</button>
      </div>
    </div>
  )
}
