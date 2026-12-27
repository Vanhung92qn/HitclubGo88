import { useCallback, useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import * as api from './api'
import './telegrambot.css'

// Hệ thống › Bot Telegram (docs/THIET-KE-XAC-MINH-SDT.md §9; the owner, 2026-11-24): the players' bot that sends the phone codes — its
// token pasted here (sealed by the admin host, never shown again), its switch, and what the worker learned of it. The page never holds
// the token longer than the request that sends it. Its look: cards, a status pill, motion
// that stops when the machine asks for less. Classes all tg-prefixed: the SPA's CSS is global.
const POLL_MS = 15000
// While a new token is being checked (the worker asks Telegram within seconds), the page looks again sooner.
const CHECKING_POLL_MS = 2500

type Tone = 'ok' | 'muted' | 'busy' | 'bad'
const STATUS: Record<string, { label: string; tone: Tone; text: string }> = {
  ok: { label: 'Đang chạy', tone: 'ok', text: 'Bot đang nhận tin. Người chơi kích hoạt và hủy SĐT qua bot.' },
  off: {
    label: 'Đang tắt',
    tone: 'muted',
    text: 'Token đã được kiểm. Bật công tắc để người chơi kích hoạt SĐT qua bot; đang tắt thì mã kích hoạt gửi vào Hộp thư của họ.',
  },
  'no-token': { label: 'Chưa có token', tone: 'muted', text: 'Dán token lấy từ @BotFather vào ô bên dưới.' },
  checking: { label: 'Đang kiểm', tone: 'busy', text: 'Worker đang hỏi Telegram token mới thuộc bot nào — thường vài giây.' },
  key: {
    label: 'Khoá không mở được token',
    tone: 'bad',
    text: 'Khoá TELEGRAM_BOT_KEY trên máy chủ đã đổi hoặc chưa có. Nhập lại token là đủ — không mất dữ liệu nào khác.',
  },
  unauthorized: { label: 'Token không còn hiệu lực', tone: 'bad', text: 'Telegram nói token này không thuộc bot nào (có thể đã /revoke). Dán token mới.' },
  'not-a-bot': { label: 'Không phải bot', tone: 'bad', text: 'Token không thuộc một bot. Dán token mới từ @BotFather.' },
}

const ERRORS: Record<string, string> = {
  not_a_token: 'Đây không phải token bot. Token có dạng 123456789:AA… (số, dấu hai chấm, chuỗi ký tự).',
  no_key: 'Máy chủ admin chưa có khoá TELEGRAM_BOT_KEY nên chưa thể lưu token. Báo người vận hành thêm khoá.',
  no_token: 'Chưa có token: lưu token trước rồi mới bật được.',
  forbidden: 'Chỉ superadmin được đổi bot.',
  csrf: 'Phiên làm việc đã đổi, tải lại trang rồi thử lại.',
  [api.STEP_UP_REQUIRED]: api.STEP_UP_WORDS,
}

function when(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString('vi-VN', { hour12: false }) : '—'
}

function ago(iso: string | null): string {
  if (!iso) return 'chưa lần nào'
  const seconds = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 1000))
  if (seconds < 90) return `${seconds} giây trước`
  if (seconds < 5400) return `${Math.round(seconds / 60)} phút trước`
  return when(iso)
}

// What the bot and the players did today (Phase 2, V491): the codes by how they ended, the links made and removed — the business day of
// Vietnam (BusinessCalendar on the server), read again with the page.
function TodayCard({ onExpired }: { onExpired: () => void }) {
  const [today, setToday] = useState<api.TelegramBotToday | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let alive = true
    const read = async (): Promise<void> => {
      const res = await api.getTelegramBotToday()
      if (!alive) return
      if (res.ok) {
        setToday(res.value)
        setFailed(false)
      } else if (res.status === 401) {
        onExpired()
      } else {
        setFailed(true)
      }
    }
    void read()
    const timer = window.setInterval(() => void read(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(timer)
    }
  }, [onExpired])

  const day = today ? today.day.split('-').reverse().join('/') : ''
  return (
    <section className="tg-card">
      <h3 className="tg-h3">
        Hôm nay {day ? <span className="tg-dim">· {day} (giờ Việt Nam)</span> : null}
      </h3>
      {failed ? <p className="tg-dim">Không đọc được số liệu hôm nay.</p> : null}
      {today ? (
        <dl className="tg-facts">
          <div><dt>Mã gắn đã phát</dt><dd>{today.linkCodes} <span className="tg-dim">· dùng {today.linkCodesUsed}</span></dd></div>
          <div><dt>Mã hủy đã phát</dt><dd>{today.unlinkCodes} <span className="tg-dim">· dùng {today.unlinkCodesUsed}</span></dd></div>
          <div><dt>Mã chết vì nhập sai</dt><dd>{today.codesDead}</dd></div>
          <div><dt>Mã không gửi được</dt><dd>{today.codesUndelivered}</dd></div>
          <div><dt>Gắn số</dt><dd>{today.links}</dd></div>
          <div><dt>Người chơi tự hủy</dt><dd>{today.playerUnlinks}</dd></div>
          <div><dt>Admin gỡ hộ</dt><dd>{today.adminUnlinks}</dd></div>
        </dl>
      ) : null}
    </section>
  )
}

export default function TelegramBotPage({ onExpired }: { onExpired: () => void }) {
  const [view, setView] = useState<api.TelegramBotView | null>(null)
  const [loadError, setLoadError] = useState('')
  const [busy, setBusy] = useState(false)
  const [note, setNote] = useState<{ tone: 'ok' | 'bad'; text: string } | null>(null)
  const tokenRef = useRef<HTMLInputElement>(null)

  const load = useCallback(async () => {
    const res = await api.getTelegramBot()
    if (res.ok) {
      setView(res.value)
      setLoadError('')
    } else if (res.status === 401) {
      onExpired()
    } else {
      setLoadError('Không đọc được trạng thái bot.')
    }
  }, [onExpired])

  useEffect(() => {
    void load()
    const timer = window.setInterval(() => void load(), view?.status === 'checking' ? CHECKING_POLL_MS : POLL_MS)
    return () => window.clearInterval(timer)
  }, [load, view?.status])

  const fail = useCallback(
    (res: { error: string; status: number }) => {
      if (res.status === 401) {
        onExpired()
        return
      }
      setNote({ tone: 'bad', text: ERRORS[res.error] ?? 'Không lưu được, vui lòng thử lại.' })
    },
    [onExpired],
  )

  async function saveToken(event: FormEvent) {
    event.preventDefault()
    const input = tokenRef.current
    const token = input?.value.trim() ?? ''
    if (!token) {
      setNote({ tone: 'bad', text: 'Dán token vào ô trước.' })
      return
    }
    setBusy(true)
    setNote(null)
    const res = await api.setTelegramBotToken(token)
    // The token leaves the page with the request: the box is emptied whatever the answer.
    if (input) input.value = ''
    setBusy(false)
    if (res.ok) {
      setNote({ tone: 'ok', text: 'Đã lưu token mới. Worker đang kiểm — trang tự cập nhật.' })
      await load()
    } else {
      fail(res)
    }
  }

  async function toggle() {
    if (!view) return
    setBusy(true)
    setNote(null)
    const res = await api.setTelegramBotEnabled(!view.enabled)
    setBusy(false)
    if (res.ok) {
      setNote({
        tone: 'ok',
        text: view.enabled ? 'Đã tắt bot: trong vài giây, mã kích hoạt quay về Hộp thư của người chơi.' : 'Đã bật bot.',
      })
      await load()
    } else {
      fail(res)
    }
  }

  const status = view ? STATUS[view.status] ?? { label: view.status, tone: 'bad' as Tone, text: '' } : null

  return (
    <div className="tg">
      <section className="tg-card tg-hero">
        <div className="tg-ptitle">
          <div>
            <span className="tg-kicker">Hệ thống</span>
            <h2>Bot Telegram xác minh SĐT</h2>
          </div>
          {status ? (
            <span className={`tg-pill ${status.tone}`} role="status">
              <span className="tg-pulse" aria-hidden="true" />
              {status.label}
            </span>
          ) : null}
        </div>

        {loadError ? <p className="tg-alert bad">{loadError}</p> : null}
        {!view ? (
          <p className="tg-dim">Đang tải…</p>
        ) : (
          <>
            <div className="tg-bot">
              <div className="tg-avatar" aria-hidden="true">
                <svg viewBox="0 0 24 24">
                  <path d="M21.5 4.5 2.9 11.6c-1.2.5-1.2 1.2-.2 1.5l4.8 1.5 1.8 5.6c.2.6.4.8.9.8.4 0 .6-.2.9-.5l2.3-2.2 4.8 3.5c.9.5 1.5.2 1.7-.8l3.1-14.7c.3-1.3-.5-1.9-1.5-1.4z" />
                </svg>
              </div>
              <div className="tg-bot-main">
                {view.username ? (
                  <a className="tg-name" href={`https://t.me/${view.username}`} target="_blank" rel="noreferrer noopener">
                    @{view.username}
                  </a>
                ) : (
                  <span className="tg-name muted">{view.hasToken ? 'Chưa biết tên bot' : 'Chưa có bot'}</span>
                )}
                <span className="tg-dim">{status?.text}</span>
              </div>
              <button
                type="button"
                className={`tg-switch${view.enabled ? ' on' : ''}`}
                role="switch"
                aria-checked={view.enabled}
                aria-label={view.enabled ? 'Tắt bot' : 'Bật bot'}
                disabled={busy || !view.hasToken}
                onClick={() => void toggle()}
              >
                <span className="tg-knob" />
              </button>
            </div>

            <dl className="tg-facts">
              <div>
                <dt>Telegram trả lời gần nhất</dt>
                <dd>{ago(view.lastPollAt)}</dd>
              </div>
              <div>
                <dt>Kiểm token lúc</dt>
                <dd>{when(view.checkedAt)}</dd>
              </div>
              <div>
                <dt>Đổi lần cuối</dt>
                <dd>{when(view.changedAt)}</dd>
              </div>
              <div>
                <dt>Phiên bản token · ID bot</dt>
                <dd className="tg-mono">
                  v{view.version} · {view.botId ?? '—'}
                </dd>
              </div>
            </dl>
            {view.pollError ? <p className="tg-alert bad">Lỗi gần nhất khi hỏi Telegram: {view.pollError}</p> : null}
            {!view.hostHasKey ? <p className="tg-alert bad">{ERRORS.no_key}</p> : null}
          </>
        )}
        {note ? (
          <p className={`tg-alert ${note.tone}`} role="alert">
            {note.text}
          </p>
        ) : null}
      </section>

      <TodayCard onExpired={onExpired} />

      <section className="tg-card">
        <h3 className="tg-h3">{view?.hasToken ? 'Đổi sang token mới' : 'Nhập token bot'}</h3>
        <form className="tg-form" onSubmit={(event) => void saveToken(event)} autoComplete="off">
          <label className="field" htmlFor="tg-token">
            <span className="tg-dim">Token từ @BotFather — chỉ ghi, không bao giờ hiện lại</span>
            <input
              id="tg-token"
              ref={tokenRef}
              className="input tg-mono"
              type="password"
              name="tg-token"
              autoComplete="off"
              spellCheck={false}
              placeholder="123456789:AA…"
            />
          </label>
          <button type="submit" className="btn primary" disabled={busy || view?.hostHasKey === false}>
            Lưu token
          </button>
        </form>
        <p className="tg-hint">
          Lưu token mới là thay bot: worker kiểm token rồi mới mở lại kích hoạt qua bot. Người chơi đã liên kết vẫn giữ số, nhưng phải bấm{' '}
          <b>Bắt đầu</b> ở bot mới thì mới nhận được mã hủy.
        </p>
      </section>

      <section className="tg-card">
        <h3 className="tg-h3">Lấy hoặc đổi token</h3>
        <ol className="tg-steps">
          <li>
            Mở Telegram, nhắn <b>@BotFather</b>: <code>/newbot</code> để tạo bot mới, hoặc <code>/revoke</code> để lấy token mới cho bot cũ (token cũ hết
            hiệu lực ngay).
          </li>
          <li>
            Ở @BotFather: <code>/setjoingroups</code> → chọn bot → <b>Disable</b> (không cho thêm bot vào nhóm).
          </li>
          <li>Dán token vào ô ở trên rồi bấm Lưu token. Đợi trạng thái chuyển từ “Đang kiểm” sang tên bot, rồi bật công tắc.</li>
          <li>Không gửi token qua chat hay tin nhắn cho ai: ai có token là điều khiển được bot.</li>
        </ol>
      </section>
    </div>
  )
}
