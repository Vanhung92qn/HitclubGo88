import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import * as api from './api'

// The step-up dialog (B6, docs/THIET-KE-VONG-DOI-DU-LIEU.md §19). Mounted once inside the signed-in shell, it answers api.guarded: a
// dangerous write the server refused with step_up_required waits here while the admin types the code the authenticator shows now; on a
// good code the write goes again unchanged. The code is held in this dialog's state alone, for as long as it is typed, and sent to
// /api/admin/step-up only.

const ERRORS: Record<string, string> = {
  bad_totp: 'Mã không đúng.',
  totp_used: 'Mã này vừa dùng (lúc đăng nhập hoặc lần trước). Chờ mã mới trên ứng dụng rồi nhập lại.',
  throttled: 'Nhập sai quá nhiều lần. Chờ 15 phút rồi thử lại.',
  bad_request: 'Mã gồm 6 chữ số.',
}

export default function StepUpDialog(): ReactNode {
  const [open, setOpen] = useState(false)
  const [code, setCode] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const answer = useRef<((steppedUp: boolean) => void) | null>(null)
  const input = useRef<HTMLInputElement>(null)

  useEffect(() => {
    api.onStepUp(
      () =>
        new Promise<boolean>((resolve) => {
          answer.current = resolve
          setCode('')
          setError('')
          setBusy(false)
          setOpen(true)
        }),
    )
    return () => {
      api.onStepUp(null)
      answer.current?.(false)
      answer.current = null
    }
  }, [])

  useEffect(() => {
    if (open) {
      input.current?.focus()
    }
  }, [open])

  function close(steppedUp: boolean): void {
    setOpen(false)
    setCode('')
    answer.current?.(steppedUp)
    answer.current = null
  }

  async function submit(event: FormEvent<HTMLFormElement>): Promise<void> {
    event.preventDefault()
    if (busy || code.length !== 6) {
      return
    }
    setBusy(true)
    setError('')
    const result = await api.stepUp(code).catch(() => null)
    setBusy(false)
    setCode('')
    if (result?.ok) {
      close(true)
    } else if (result?.status === 401 || result?.error === 'csrf') {
      // The session is gone: the write's own 403 goes back to its page, and the next read signs the admin out.
      close(false)
    } else {
      setError(result ? (ERRORS[result.error] ?? 'Không xác nhận được mã. Thử lại.') : 'Mất kết nối. Thử lại.')
      input.current?.focus()
    }
  }

  if (!open) {
    return null
  }

  return (
    <div
      className="su-back"
      role="presentation"
      onKeyDown={(e) => {
        if (e.key === 'Escape' && !busy) close(false)
      }}
    >
      <section className="su-card" role="dialog" aria-modal="true" aria-labelledby="su-title" aria-describedby="su-sub">
        <h2 id="su-title" className="su-title">
          Nhập lại mã TOTP
        </h2>
        <p id="su-sub" className="su-sub">
          Thao tác này cần xác nhận lại. Nhập mã đang hiện trên ứng dụng xác thực; sau đó 5 phút không hỏi lại.
        </p>
        <form className="su-form" onSubmit={submit}>
          <input
            ref={input}
            className="otp"
            inputMode="numeric"
            autoComplete="one-time-code"
            aria-label="Mã TOTP"
            maxLength={6}
            placeholder="••••••"
            value={code}
            disabled={busy}
            onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
          />
          {error ? (
            <p className="login-note" role="alert">
              {error}
            </p>
          ) : null}
          <div className="su-actions">
            <button type="button" className="btn ghost" disabled={busy} onClick={() => close(false)}>
              Huỷ
            </button>
            <button type="submit" className="btn primary" disabled={busy || code.length !== 6}>
              {busy ? 'Đang xác nhận…' : 'Xác nhận'}
            </button>
          </div>
        </form>
      </section>
    </div>
  )
}
