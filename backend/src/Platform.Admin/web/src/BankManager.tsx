import { useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { MoneyBank } from './api'
import './money.css'

// The banks the deposit screen shows (docs/THIET-KE-NAP-RUT.md §8): a grid of the catalog's banks, each a card the admin opens to say
// whether it takes deposits (with an account the player transfers to, and a VietQR made from it) and withdrawals. Logos live on the
// player site (another origin); here a bank is a gold name chip.

const ERRORS: Record<string, string> = {
  bad_bank: 'Thông tin ngân hàng chưa hợp lệ. Kiểm tra lại số tài khoản (chỉ chữ số).',
  bad_request: 'Dữ liệu không hợp lệ.',
  forbidden: 'Chỉ superadmin được đổi ngân hàng.',
  csrf: 'Phiên làm việc hết hạn bảo vệ. Hãy tải lại trang.',
}

export function BankManager({ banks, onSaved, onExpired }: { banks: MoneyBank[]; onSaved: () => void; onExpired: () => void }): ReactNode {
  const [editing, setEditing] = useState<MoneyBank | null>(null)
  const deposits = banks.filter((b) => b.depositOpen).length
  const configured = banks.filter((b) => b.configured).length

  return (
    <div className="mn-banks">
      <p className="mn-hint">
        Người chơi chọn ngân hàng ở màn nạp. Mỗi ngân hàng bật <b>nhận nạp</b> (kèm số tài khoản + mã QR) hay <b>nhận rút</b> tuỳ ý —
        hiện có <b>{deposits}</b> ngân hàng nhận nạp, <b>{configured}</b>/{banks.length} đã cấu hình.
      </p>
      <p className="mn-hint mn-warn-hint">
        <Icon name="shield" /> Mã QR là <b>VietQR chuẩn</b>: app ngân hàng thật quét được và sẽ điền một lệnh chuyển tới số tài khoản bạn nhập.
        Sandbox chỉ chạy xu ảo (xu vào ví khi admin duyệt), nên <b>nên nhập số tài khoản giả</b> để không phát sinh chuyển khoản thật.
      </p>
      <div className="mn-bankgrid">
        {banks.map((bank, i) => (
          <button key={bank.key} type="button"
            className={`mn-bankcard${bank.configured ? ' on' : ''}`}
            style={{ animationDelay: `${Math.min(i, 24) * 22}ms` }}
            onClick={() => setEditing(bank)}>
            <span className="mn-bankcard-name"><span className="mn-bankchip-dot" aria-hidden="true" />{bank.name}</span>
            <span className="mn-bankcard-tags">
              <span className={`mn-tag ${bank.depositOpen ? 'on' : ''}`}>Nạp</span>
              <span className={`mn-tag take ${bank.withdrawOpen ? 'on' : ''}`}>Rút</span>
            </span>
            {bank.depositOpen ? <span className="mn-bankcard-acc">{bank.accountNumber}</span> : <span className="mn-bankcard-acc muted-sm">chưa nhận nạp</span>}
          </button>
        ))}
      </div>
      {editing ? <BankEditor bank={editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); onSaved() }} onExpired={onExpired} /> : null}
    </div>
  )
}

function BankEditor({ bank, onClose, onSaved, onExpired }: { bank: MoneyBank; onClose: () => void; onSaved: () => void; onExpired: () => void }): ReactNode {
  const [depositOpen, setDepositOpen] = useState(bank.depositOpen)
  const [withdrawOpen, setWithdrawOpen] = useState(bank.withdrawOpen)
  const [accountName, setAccountName] = useState(bank.accountName)
  const [accountNumber, setAccountNumber] = useState(bank.accountNumber)
  const [bankBranch, setBankBranch] = useState(bank.bankBranch)
  const [bankNote, setBankNote] = useState(bank.bankNote)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    function onKey(e: KeyboardEvent): void { if (e.key === 'Escape' && !saving) onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [saving, onClose])

  const digits = accountNumber.replace(/\D/g, '').slice(0, 19)
  const accountOk = digits.length >= 6 && accountName.trim().length >= 1
  const valid = !depositOpen || accountOk
  // The QR preview (same-origin PNG, so the admin CSP allows it); only when the account can make one.
  const qr = useMemo(() => (digits.length >= 6 ? `${api.QR_PATH}?key=${bank.key}&account=${digits}` : null), [bank.key, digits])

  async function save(): Promise<void> {
    setSaving(true)
    setError('')
    const result = await api.setMoneyRequestBank({
      key: bank.key, depositOpen, withdrawOpen, accountName: accountName.trim(),
      accountNumber: digits, bankBranch: bankBranch.trim(), bankNote: bankNote.trim(), sortOrder: bank.sortOrder,
    }).catch(() => null)
    setSaving(false)
    if (result?.ok) { onSaved(); return }
    if (result?.status === 401) { onExpired(); return }
    setError(ERRORS[result?.error ?? ''] ?? 'Không lưu được ngân hàng.')
  }

  return (
    <div className="mn-back" role="presentation" onMouseDown={(e) => { if (e.target === e.currentTarget && !saving) onClose() }}>
      <div className="mn-modal mn-bankmodal" role="dialog" aria-modal="true" aria-labelledby="mn-bank-title">
        <div className="mn-head">
          <span className="mn-badge add"><Icon name="wallet" /></span>
          <div>
            <h3 id="mn-bank-title">{bank.name}</h3>
            <div className="mn-who">Ngân hàng hiển thị cho người chơi khi nạp / rút</div>
          </div>
          <button type="button" className="icon-btn mn-x" aria-label="Đóng" disabled={saving} onClick={onClose}><span aria-hidden="true">×</span></button>
        </div>

        <div className="mn-bankmodal-body">
          <div className="mn-bankmodal-form">
            <div className="mn-toggles">
              <label className={`mn-toggle ${depositOpen ? 'on' : ''}`}>
                <input type="checkbox" checked={depositOpen} onChange={(e) => setDepositOpen(e.target.checked)} /> Nhận nạp
              </label>
              <label className={`mn-toggle take ${withdrawOpen ? 'on' : ''}`}>
                <input type="checkbox" checked={withdrawOpen} onChange={(e) => setWithdrawOpen(e.target.checked)} /> Nhận rút
              </label>
            </div>

            <div className="field">
              <label htmlFor="mn-bk-name">Chủ tài khoản {depositOpen ? <span className="mn-req">*</span> : null}</label>
              <input id="mn-bk-name" className="input" maxLength={60} placeholder="VD. NGUYEN VAN A" value={accountName} onChange={(e) => setAccountName(e.target.value)} />
            </div>
            <div className="mn-settings-grid">
              <div className="field">
                <label htmlFor="mn-bk-num">Số tài khoản {depositOpen ? <span className="mn-req">*</span> : null}</label>
                <input id="mn-bk-num" className="input" inputMode="numeric" maxLength={19} placeholder="Chỉ chữ số" value={digits}
                  onChange={(e) => setAccountNumber(e.target.value.replace(/\D/g, '').slice(0, 19))} />
              </div>
              <div className="field">
                <label htmlFor="mn-bk-branch">Chi nhánh</label>
                <input id="mn-bk-branch" className="input" maxLength={60} placeholder="(không bắt buộc)" value={bankBranch} onChange={(e) => setBankBranch(e.target.value)} />
              </div>
            </div>
            <div className="field">
              <label htmlFor="mn-bk-note">Ghi chú trên màn nạp <span className="muted-sm">({bankNote.length}/200)</span></label>
              <input id="mn-bk-note" className="input" maxLength={200} value={bankNote} onChange={(e) => setBankNote(e.target.value)} />
            </div>
            {depositOpen && !accountOk ? <p className="muted-sm mn-req">Ngân hàng nhận nạp cần chủ tài khoản và số tài khoản (ít nhất 6 chữ số).</p> : null}
            {error ? <p className="mn-error" role="alert">{error}</p> : null}
          </div>

          <div className="mn-qr">
            <div className="mn-qr-label">Mã QR người chơi thấy</div>
            {depositOpen && qr ? (
              <img className="mn-qr-img" src={qr} alt={`QR ${bank.name}`} width={180} height={180} />
            ) : (
              <div className="mn-qr-empty">{depositOpen ? 'Nhập số tài khoản để xem QR' : 'Bật “Nhận nạp” để có QR'}</div>
            )}
            <div className="mn-qr-cap">VietQR · {bank.name}</div>
          </div>
        </div>

        <div className="mn-actions">
          <button type="button" className="btn ghost" disabled={saving} onClick={onClose}>Đóng</button>
          <button type="button" className="btn primary mn-gold-btn" disabled={!valid || saving} onClick={() => void save()}>{saving ? 'Đang lưu…' : 'Lưu ngân hàng'}</button>
        </div>
      </div>
    </div>
  )
}
