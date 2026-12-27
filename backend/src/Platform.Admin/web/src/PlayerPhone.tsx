import { useCallback, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminPlayer, PlayerPhone, PlayerPhoneEvent } from './api'
import './playerphone.css'

// A player's verified phone, from the Người chơi list (Phase 2, V491; docs/THIET-KE-XAC-MINH-SDT.md §9): the number (in full for a
// superadmin, the owner's choice of 2026-11-25), its Telegram user, its links and unlinks, and the admin's unlink for a player who lost
// their Telegram — a reason required, audited; the worker's bot then tells the number's owner (never the reason). Classes pp-prefixed.
const MOST_REASON = 500

const KIND: Record<number, { name: string; cls: string }> = {
  1: { name: 'Gắn số', cls: 'link' },
  2: { name: 'Người chơi tự hủy', cls: 'self' },
  3: { name: 'Admin gỡ', cls: 'admin' },
}

const NOTICE: Record<number, { name: string; cls: string }> = {
  0: { name: 'Bot đang chờ báo', cls: 'wait' },
  1: { name: 'Bot đã báo chủ số', cls: 'ok' },
  2: { name: 'Bot không báo được', cls: 'bad' },
  3: { name: 'Quá hạn, không báo', cls: 'bad' },
}

const ERRORS: Record<string, string> = {
  bad_reason: `Nhập lý do (1–${MOST_REASON} ký tự).`,
  not_linked: 'Tài khoản này không còn SĐT để gỡ.',
  forbidden: 'Chỉ superadmin được gỡ SĐT.',
  csrf: 'Phiên làm việc đã đổi, hãy tải lại trang.',
}

function when(at: string): string {
  return new Date(at).toLocaleString('vi-VN', { hour12: false })
}

export function PhoneDrawer({
  player,
  onClose,
  onChanged,
  onExpired,
}: {
  player: AdminPlayer
  onClose: () => void
  onChanged: () => void
  onExpired: () => void
}): ReactNode {
  const [view, setView] = useState<PlayerPhone | null>(null)
  const [error, setError] = useState('')
  const [reason, setReason] = useState('')
  const [confirming, setConfirming] = useState(false)
  const [busy, setBusy] = useState(false)
  const [done, setDone] = useState('')

  const load = useCallback(async (): Promise<void> => {
    const result = await api.getPlayerPhone(player.id)
    if (result.ok) {
      setView(result.value)
    } else if (result.status === 401) {
      onExpired()
    } else {
      setError('Không tải được SĐT của tài khoản.')
    }
  }, [player.id, onExpired])

  useEffect(() => {
    void load()
  }, [load])

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if (e.key === 'Escape' && !busy) onClose()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [busy, onClose])

  const trimmed = reason.trim()

  async function unlink(): Promise<void> {
    setBusy(true)
    setError('')
    const result = await api.unlinkPlayerPhone(player.id, trimmed)
    setBusy(false)
    setConfirming(false)
    if (result.ok) {
      setReason('')
      setDone(
        view?.link?.telegramUserId != null
          ? `Đã gỡ số ${result.value.phone}. Bot sẽ báo vào Telegram của chủ số trong ít phút.`
          : `Đã gỡ số ${result.value.phone}. Số này kích hoạt qua Hộp thư nên bot không có chỗ để báo.`,
      )
      onChanged()
      await load()
    } else if (result.status === 401) {
      onExpired()
    } else {
      setError(ERRORS[result.error] ?? 'Không gỡ được SĐT.')
      if (result.error === 'not_linked') await load()
    }
  }

  return (
    <div className="pp-back" role="presentation" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy) onClose() }}>
      <aside className="pp-drawer" role="dialog" aria-modal="true" aria-labelledby="pp-title">
        <header className="pp-head">
          <span className="pp-icon"><Icon name="phone" /></span>
          <div>
            <h3 id="pp-title">Số điện thoại</h3>
            <div className="pp-who">{player.displayName || player.username} · @{player.username} · #{player.id}</div>
          </div>
          <button type="button" className="pp-close" aria-label="Đóng" onClick={onClose} disabled={busy}>×</button>
        </header>

        {view === null && !error ? <p className="pp-dim">Đang tải…</p> : null}

        {view ? (
          <>
            {view.link ? (
              <section className="pp-card pp-linked">
                <span className="pp-kicker">Đã kích hoạt</span>
                <div className="pp-number">{view.link.phone}</div>
                <div className="pp-facts">
                  {view.link.telegramUserId != null
                    ? <span>Telegram ID <b className="pp-mono">{view.link.telegramUserId}</b></span>
                    : <span>Kích hoạt <b>qua Hộp thư</b></span>}
                  <span>Gắn lúc <b>{when(view.link.linkedAt)}</b></span>
                </div>
              </section>
            ) : (
              <section className="pp-card pp-none">
                <span className="pp-kicker">Chưa kích hoạt</span>
                <p className="pp-dim">Tài khoản này không có số điện thoại nào được xác minh.</p>
              </section>
            )}

            {!view.full ? (
              <p className="pp-note">Chỉ superadmin xem được số đầy đủ và gỡ SĐT hộ người chơi.</p>
            ) : null}

            {done ? <p className="pp-done" role="status">{done}</p> : null}

            {view.full && view.link ? (
              <section className="pp-card pp-unlink">
                <h4>Gỡ SĐT hộ người chơi</h4>
                <p className="pp-dim">
                  Dùng khi người chơi mất Telegram. Liên kết bị xoá, số được giải phóng;{' '}
                  {view.link.telegramUserId != null
                    ? 'bot báo vào Telegram của chủ số (không kèm lý do).'
                    : 'số này kích hoạt qua Hộp thư nên bot không có chỗ để báo.'}
                </p>
                <label className="pp-label" htmlFor="pp-reason">Lý do (bắt buộc, lưu vào nhật ký)</label>
                <textarea
                  id="pp-reason"
                  className="pp-reason"
                  rows={3}
                  maxLength={MOST_REASON}
                  value={reason}
                  disabled={busy}
                  onChange={(e) => { setReason(e.target.value); setError('') }}
                  placeholder="Ví dụ: người chơi mất Telegram, đã xác nhận qua hỗ trợ."
                />
                <div className="pp-count">{reason.length}/{MOST_REASON}</div>
                {confirming ? (
                  <div className="pp-confirm" role="alertdialog" aria-label="Xác nhận gỡ SĐT">
                    <p>Gỡ số <b>{view.link.phone}</b> khỏi tài khoản <b>@{player.username}</b>?</p>
                    <div className="pp-actions">
                      <button type="button" className="btn sm" onClick={() => setConfirming(false)} disabled={busy}>Huỷ</button>
                      <button type="button" className="btn sm pp-danger" onClick={() => void unlink()} disabled={busy}>
                        {busy ? 'Đang gỡ…' : 'Gỡ SĐT'}
                      </button>
                    </div>
                  </div>
                ) : (
                  <div className="pp-actions">
                    <button
                      type="button"
                      className="btn sm pp-danger"
                      disabled={trimmed.length === 0 || busy}
                      onClick={() => { setDone(''); setConfirming(true) }}
                    >
                      Gỡ SĐT…
                    </button>
                  </div>
                )}
              </section>
            ) : null}

            {error ? <p className="pp-error" role="alert">{error}</p> : null}

            <section className="pp-history">
              <h4>Nhật ký gắn / gỡ</h4>
              {view.events.length === 0 ? <p className="pp-dim">Chưa có lần gắn hay gỡ nào.</p> : (
                <ol className="pp-events">
                  {view.events.map((e) => <EventLine key={e.id} event={e} />)}
                </ol>
              )}
            </section>
          </>
        ) : null}
        {!view && error ? <p className="pp-error" role="alert">{error}</p> : null}
      </aside>
    </div>
  )
}

function EventLine({ event }: { event: PlayerPhoneEvent }): ReactNode {
  const kind = KIND[event.kind] ?? { name: `Loại ${event.kind}`, cls: 'link' }
  const notice = event.notice != null ? NOTICE[event.notice] : null
  return (
    <li className={`pp-event ${kind.cls}`}>
      <span className="pp-dot" aria-hidden="true" />
      <div>
        <div className="pp-event-head">
          <b>{kind.name}</b>
          <span className="pp-mono">{event.phone}</span>
          <span className="pp-dim">{when(event.at)}</span>
        </div>
        {event.kind === 3 ? (
          <div className="pp-event-more">
            {event.reason ? <div className="pp-reason-text">“{event.reason}”</div> : null}
            <div className="pp-dim">
              Admin #{event.adminId}
              {notice ? <> · <span className={`pp-notice ${notice.cls}`}>{notice.name}</span></> : null}
            </div>
          </div>
        ) : null}
      </div>
    </li>
  )
}
