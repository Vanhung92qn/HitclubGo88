import { useCallback, useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import * as api from './api'
import './opsalerts.css'

// Hệ thống › Cảnh báo vận hành (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17, V556; the owner, 2026-12-11): the alerts of the Bảo trì and Máy chủ
// pages pushed to the owner's phone by an operations bot of its own (never the players' bot), and the worker's heartbeat to
// healthchecks.io, which raises the alarm when the worker itself goes silent. A token or a ping URL leaves the page with the one request
// that sends it and is never shown again; a binding's link lives in this page's memory only, until the chat is bound. Look of the Bot
// Telegram page (telegrambot.css). Classes all oa-prefixed: the SPA's CSS is global.
const POLL_MS = 15000
// While the worker is about to answer (a token being checked, a binding's link open, a test asked), the page looks again sooner.
const FAST_POLL_MS = 2500

type Tone = 'ok' | 'muted' | 'busy' | 'bad'
const STATUS: Record<string, { label: string; tone: Tone; text: string }> = {
  ok: { label: 'Đang báo', tone: 'ok', text: 'Cảnh báo của hai trang Bảo trì và Máy chủ được đẩy về chat đã gắn.' },
  off: { label: 'Đang tắt', tone: 'muted', text: 'Bot và chat đã sẵn sàng. Bật công tắc để bắt đầu nhận cảnh báo.' },
  'no-chat': { label: 'Chưa gắn chat', tone: 'muted', text: 'Token đã được kiểm. Tạo link gắn rồi mở nó trên điện thoại sẽ nhận cảnh báo.' },
  'no-token': { label: 'Chưa có token', tone: 'muted', text: 'Dán token của bot vận hành: một bot riêng, không phải bot người chơi.' },
  checking: { label: 'Đang kiểm', tone: 'busy', text: 'Worker đang hỏi Telegram token mới thuộc bot nào, thường mất vài giây.' },
  key: {
    label: 'Khoá không mở được token',
    tone: 'bad',
    text: 'Khoá TELEGRAM_BOT_KEY trên máy chủ đã đổi hoặc chưa có. Nhập lại token và URL ping là đủ.',
  },
  unauthorized: { label: 'Token không còn hiệu lực', tone: 'bad', text: 'Telegram nói token này không thuộc bot nào (có thể đã /revoke). Dán token mới.' },
  'not-a-bot': { label: 'Không phải bot', tone: 'bad', text: 'Token không thuộc một bot. Dán token mới từ @BotFather.' },
  'player-bot': { label: 'Trùng bot người chơi', tone: 'bad', text: 'Đây là bot xác minh SĐT của người chơi. Bot vận hành phải là một bot riêng.' },
}

const ERRORS: Record<string, string> = {
  not_a_token: 'Đây không phải token bot. Token có dạng 123456789:AA… (số, dấu hai chấm, chuỗi ký tự).',
  player_bot: 'Token này là của bot người chơi. Tạo một bot riêng ở @BotFather cho cảnh báo vận hành.',
  no_key: 'Máy chủ admin chưa có khoá TELEGRAM_BOT_KEY nên chưa thể lưu. Báo người vận hành thêm khoá.',
  no_token: 'Chưa có token: lưu token trước.',
  not_checked: 'Worker chưa kiểm xong token. Đợi trang hiện tên bot rồi thử lại.',
  no_chat: 'Chưa gắn chat nào: tạo link gắn rồi mở nó trên điện thoại trước.',
  not_a_ping_url: 'Đây không phải URL ping của healthchecks.io. URL có dạng https://hc-ping.com/… (sao chép ở trang của check).',
  bad_hours: 'Giờ phải từ 0 đến 23.',
  bad_request: 'Yêu cầu không hợp lệ, tải lại trang rồi thử lại.',
  forbidden: 'Chỉ superadmin được đổi cảnh báo vận hành.',
  csrf: 'Phiên làm việc đã đổi, tải lại trang rồi thử lại.',
  [api.STEP_UP_REQUIRED]: api.STEP_UP_WORDS,
}

// The worker's words for a failure (OpsAlertService.KindOf, OpsHeartbeat), as the owner reads them.
const FAILURES: Record<string, string> = {
  key: 'khoá của máy chủ không mở được',
  unauthorized: 'token không còn hiệu lực',
  forbidden: 'bot bị chặn trong chat (bấm Bắt đầu lại ở bot)',
  'chat-not-found': 'không tìm thấy chat (gắn lại)',
  'rate-limited': 'Telegram yêu cầu gửi chậm lại',
  'bad-request': 'Telegram từ chối tin',
  unreachable: 'không kết nối được',
  'server-error': 'máy chủ bên kia lỗi',
  conflict: 'có tiến trình khác đang đọc bot này',
  'no-chat': 'chưa gắn chat',
  'no-token': 'chưa có token',
  checking: 'token đang được kiểm',
  'player-bot': 'token trùng bot người chơi',
}

const SOURCES: Record<string, string> = { maintenance: 'Bảo trì', server: 'Máy chủ' }
const PURPOSES: Record<string, string> = { alerts: 'Cảnh báo', test: 'Tin thử', bound: 'Gắn chat' }
const HOURS = Array.from({ length: 24 }, (_, hour) => hour)

function failure(word: string): string {
  return word.startsWith('http-') ? `healthchecks.io trả mã ${word.slice(5)}` : FAILURES[word] ?? word
}

function when(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString('vi-VN', { hour12: false }) : '—'
}

// How long ago, by the database's clock (the bot's now), not the browser's.
function ago(iso: string | null, now: string): string {
  if (!iso) return 'chưa lần nào'
  const seconds = Math.max(0, Math.round((new Date(now).getTime() - new Date(iso).getTime()) / 1000))
  if (seconds < 90) return `${seconds} giây trước`
  if (seconds < 5400) return `${Math.round(seconds / 60)} phút trước`
  if (seconds < 172800) return `${Math.round(seconds / 3600)} giờ trước`
  return when(iso)
}

function hour(h: number): string {
  return `${String(h).padStart(2, '0')}:00`
}

function quietWords(bot: api.OpsBotView): string {
  return bot.quietFrom === bot.quietUntil ? 'Không có' : `${hour(bot.quietFrom)}–${hour(bot.quietUntil)}`
}

function testPending(bot: api.OpsBotView): boolean {
  return bot.testAskedAt !== null && (bot.testDoneAt === null || new Date(bot.testDoneAt) < new Date(bot.testAskedAt))
}

// The token and the bot as Telegram knows it: everything after a check the worker made.
function checked(bot: api.OpsBotView): boolean {
  return bot.status === 'no-chat' || bot.status === 'off' || bot.status === 'ok'
}

function Step({ n, done, title, children }: { n: number; done: boolean; title: string; children: ReactNode }) {
  return (
    <li className={`oa-step${done ? ' done' : ''}`}>
      <span className="oa-step-n" aria-hidden="true">{done ? '✓' : n}</span>
      <div className="oa-step-main">
        <h4>{title}</h4>
        {children}
      </div>
    </li>
  )
}

export default function OpsAlertsPage({ onExpired }: { onExpired: () => void }) {
  const [view, setView] = useState<api.OpsAlertsView | null>(null)
  const [loadError, setLoadError] = useState('')
  const [busy, setBusy] = useState(false)
  const [note, setNote] = useState<{ tone: 'ok' | 'bad'; text: string } | null>(null)
  const [bind, setBind] = useState<api.OpsBindStarted | null>(null)
  const [quiet, setQuiet] = useState<{ from: number; until: number } | null>(null)
  const tokenRef = useRef<HTMLInputElement>(null)
  const pingRef = useRef<HTMLInputElement>(null)

  const load = useCallback(async () => {
    const res = await api.getOpsAlerts()
    if (res.ok) {
      setView(res.value)
      setLoadError('')
    } else if (res.status === 401) {
      onExpired()
    } else {
      setLoadError('Không đọc được trạng thái cảnh báo vận hành.')
    }
  }, [onExpired])

  const bot = view?.bot ?? null
  // A binding's link is dropped once the chat is bound, or once the binding is no longer live.
  const binding = bind && bot && !bot.chatBound && bot.bindExpiresAt !== null && new Date(bot.bindExpiresAt) > new Date(bot.now) ? bind : null
  const fast = bot !== null && (bot.status === 'checking' || binding !== null || testPending(bot))

  useEffect(() => {
    void load()
    const timer = window.setInterval(() => void load(), fast ? FAST_POLL_MS : POLL_MS)
    return () => window.clearInterval(timer)
  }, [load, fast])

  useEffect(() => {
    if (bind && bot?.chatBound) {
      setBind(null)
      setNote({ tone: 'ok', text: 'Đã gắn chat. Gửi một tin thử để chắc điện thoại nhận được.' })
    }
  }, [bind, bot?.chatBound])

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

  async function run(action: () => Promise<api.Result<unknown>>, done: string): Promise<boolean> {
    setBusy(true)
    setNote(null)
    const res = await action()
    setBusy(false)
    if (!res.ok) {
      fail(res)
      return false
    }
    setNote({ tone: 'ok', text: done })
    await load()
    return true
  }

  async function saveToken(event: FormEvent) {
    event.preventDefault()
    const input = tokenRef.current
    const token = input?.value.trim() ?? ''
    if (!token) {
      setNote({ tone: 'bad', text: 'Dán token vào ô trước.' })
      return
    }
    // The token leaves the page with the request: the box is emptied whatever the answer.
    if (input) input.value = ''
    setBind(null)
    await run(() => api.setOpsBotToken(token), 'Đã lưu token mới. Worker đang kiểm, trang tự cập nhật.')
  }

  async function savePing(event: FormEvent) {
    event.preventDefault()
    const input = pingRef.current
    const url = input?.value.trim() ?? ''
    if (!url) {
      setNote({ tone: 'bad', text: 'Dán URL ping vào ô trước.' })
      return
    }
    if (input) input.value = ''
    await run(() => api.setOpsPing(url), 'Đã lưu URL ping. Worker ping ở lượt kế tiếp (tối đa một phút).')
  }

  async function startBind() {
    setBusy(true)
    setNote(null)
    const res = await api.startOpsBotBind()
    setBusy(false)
    if (res.ok) {
      setBind(res.value)
      await load()
    } else {
      fail(res)
    }
  }

  async function copyLink(link: string) {
    try {
      await navigator.clipboard.writeText(link)
      setNote({ tone: 'ok', text: 'Đã sao chép link. Chỉ mở nó trên điện thoại sẽ nhận cảnh báo.' })
    } catch {
      setNote({ tone: 'bad', text: 'Trình duyệt không cho sao chép. Bấm giữ vào nút “Mở Telegram” để sao chép link.' })
    }
  }

  async function saveQuiet(event: FormEvent) {
    event.preventDefault()
    if (!bot) return
    const chosen = quiet ?? { from: bot.quietFrom, until: bot.quietUntil }
    if (await run(() => api.setOpsQuietHours(chosen.from, chosen.until), 'Đã lưu giờ yên lặng.')) setQuiet(null)
  }

  const status = bot ? STATUS[bot.status] ?? { label: bot.status, tone: 'bad' as Tone, text: '' } : null
  const urgent = view?.alerts.filter((a) => a.level === 'urgent').length ?? 0
  const warning = (view?.alerts.length ?? 0) - urgent
  const rules = view?.rules
  const shownQuiet = bot ? quiet ?? { from: bot.quietFrom, until: bot.quietUntil } : null

  return (
    <div className="oa">
      <section className="oa-card oa-hero">
        <div className="oa-ptitle">
          <div>
            <span className="oa-kicker">Hệ thống</span>
            <h2>Cảnh báo vận hành</h2>
          </div>
          {status ? (
            <span className={`oa-pill ${status.tone}`} role="status">
              <span className="oa-pulse" aria-hidden="true" />
              {status.label}
            </span>
          ) : null}
        </div>

        {loadError ? <p className="oa-alert bad">{loadError}</p> : null}
        {!bot ? (
          <p className="oa-dim">Đang tải…</p>
        ) : (
          <>
            <div className="oa-bot">
              <div className="oa-avatar" aria-hidden="true">
                <svg viewBox="0 0 24 24">
                  <path d="M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z" />
                  <path d="M12 9v4M12 17h.01" />
                </svg>
              </div>
              <div className="oa-bot-main">
                {bot.username && checked(bot) ? (
                  <a className="oa-name" href={`https://t.me/${bot.username}`} target="_blank" rel="noreferrer noopener">
                    @{bot.username}
                  </a>
                ) : (
                  <span className="oa-name muted">{bot.hasToken ? 'Chưa biết tên bot' : 'Chưa có bot'}</span>
                )}
                <span className="oa-dim">{status?.text}</span>
              </div>
              <button
                type="button"
                className={`oa-switch${bot.enabled ? ' on' : ''}`}
                role="switch"
                aria-checked={bot.enabled}
                aria-label={bot.enabled ? 'Tắt cảnh báo' : 'Bật cảnh báo'}
                disabled={busy || (!bot.enabled && !(checked(bot) && bot.chatBound))}
                onClick={() =>
                  void run(() => api.setOpsBotEnabled(!bot.enabled), bot.enabled ? 'Đã tắt: bot ngừng gửi cảnh báo.' : 'Đã bật: cảnh báo đang mở sẽ được gửi ở lượt kế tiếp.')
                }
              >
                <span className="oa-knob" />
              </button>
            </div>

            <dl className="oa-facts">
              <div>
                <dt>Chat nhận cảnh báo</dt>
                <dd>{bot.chatBound ? `Đã gắn · ${when(bot.chatBoundAt)}` : 'Chưa gắn'}</dd>
              </div>
              <div>
                <dt>Tin gần nhất</dt>
                <dd>{ago(bot.lastSentAt, bot.now)}</dd>
              </div>
              <div>
                <dt>healthchecks.io</dt>
                <dd>{bot.hasPing ? `Ping ${ago(bot.lastPingAt, bot.now)}` : 'Chưa đặt URL'}</dd>
              </div>
              <div>
                <dt>Giờ yên lặng (giờ VN)</dt>
                <dd>{quietWords(bot)}</dd>
              </div>
            </dl>
            {bot.sendError ? (
              <p className="oa-alert bad">
                Không gửi được tin: {failure(bot.sendError)}
                {bot.sendFailingSince ? ` (từ ${when(bot.sendFailingSince)})` : ''}. Cảnh báo chưa gửi được sẽ gửi lại ở lượt sau.
              </p>
            ) : null}
            {bot.hasPing && bot.pingError ? <p className="oa-alert bad">Ping healthchecks.io lỗi: {failure(bot.pingError)}.</p> : null}
            {!bot.hostHasKey ? <p className="oa-alert bad">{ERRORS.no_key}</p> : null}
          </>
        )}
        {note ? (
          <p className={`oa-alert ${note.tone}`} role="alert">
            {note.text}
          </p>
        ) : null}
      </section>

      {view && bot ? (
        <section className="oa-card">
          <h3 className="oa-h3">
            Đang mở{' '}
            <span className="oa-dim">
              · {urgent} khẩn · {warning} chú ý
            </span>
          </h3>
          {view.alerts.length === 0 ? (
            <p className="oa-dim">Không có cảnh báo nào. Hai trang Bảo trì và Máy chủ đều ổn ở lượt xét gần nhất.</p>
          ) : (
            <ul className="oa-alerts">
              {view.alerts.map((alert) => (
                <li key={`${alert.source}/${alert.kind}/${alert.subject ?? ''}`} className={`oa-line ${alert.level}`}>
                  <span className={`oa-level ${alert.level}`}>{alert.level === 'urgent' ? 'KHẨN' : 'CHÚ Ý'}</span>
                  <div className="oa-line-main">
                    <p>
                      <span className="oa-source">{SOURCES[alert.source] ?? alert.source}</span> {alert.words}
                    </p>
                    <span className="oa-dim">
                      Từ {when(alert.firstSeenAt)} ·{' '}
                      {alert.toldAt
                        ? `đã báo ${ago(alert.toldAt, bot.now)}`
                        : alert.level === 'warning' && rules
                          ? `chưa báo (chú ý chỉ báo khi thấy ${rules.warningSightings} lượt liền)`
                          : 'chưa báo'}
                      {alert.absent > 0 && rules ? ` · không còn thấy ${alert.absent}/${rules.resolveAfter} lượt` : ''}
                    </span>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </section>
      ) : null}

      {bot ? (
        <section className="oa-card">
          <h3 className="oa-h3">Cài đặt từng bước</h3>
          <ol className="oa-steps">
            <Step n={1} done={checked(bot)} title={bot.hasToken ? 'Token bot vận hành (đổi sang token mới)' : 'Token bot vận hành'}>
              <form className="oa-form" onSubmit={(event) => void saveToken(event)} autoComplete="off">
                <label className="field" htmlFor="oa-token">
                  <span className="oa-dim">Token từ @BotFather. Chỉ ghi, không bao giờ hiện lại.</span>
                  <input
                    id="oa-token"
                    ref={tokenRef}
                    className="input oa-mono"
                    type="password"
                    name="oa-token"
                    autoComplete="off"
                    spellCheck={false}
                    placeholder="123456789:AA…"
                  />
                </label>
                <button type="submit" className="btn primary" disabled={busy || !bot.hostHasKey}>
                  Lưu token
                </button>
              </form>
              <p className="oa-hint">Lưu token mới là đổi bot: công tắc tắt và chat đã gắn bị bỏ, phải gắn lại.</p>
            </Step>

            <Step n={2} done={bot.chatBound} title="Gắn chat nhận cảnh báo">
              {bot.chatBound ? (
                <div className="oa-row">
                  <span className="oa-dim">Đã gắn lúc {when(bot.chatBoundAt)}.</span>
                  <button
                    type="button"
                    className="btn"
                    disabled={busy}
                    onClick={() => {
                      if (window.confirm('Gỡ chat đang nhận cảnh báo? Công tắc sẽ tắt theo.')) void run(() => api.unbindOpsBot(), 'Đã gỡ chat. Cảnh báo dừng gửi.')
                    }}
                  >
                    Gỡ chat
                  </button>
                </div>
              ) : binding ? (
                <div className="oa-bind">
                  <p className="oa-dim">
                    Mở link này trên điện thoại sẽ nhận cảnh báo, rồi bấm <b>Bắt đầu</b> (Start). Link dùng được tới {when(binding.expiresAt)}; trang tự cập nhật khi đã gắn.
                  </p>
                  <div className="oa-row">
                    <a className="btn primary" href={binding.link} target="_blank" rel="noreferrer noopener">
                      Mở Telegram
                    </a>
                    <button type="button" className="btn" onClick={() => void copyLink(binding.link)}>
                      Sao chép link
                    </button>
                  </div>
                  <p className="oa-hint">Không gửi link này cho ai: ai mở nó trước sẽ là người nhận cảnh báo.</p>
                </div>
              ) : (
                <div className="oa-row">
                  <span className="oa-dim">{checked(bot) ? 'Tạo một link gắn dùng một lần.' : 'Cần token đã được kiểm.'}</span>
                  <button type="button" className="btn primary" disabled={busy || !checked(bot)} onClick={() => void startBind()}>
                    Tạo link gắn
                  </button>
                </div>
              )}
            </Step>

            <Step n={3} done={bot.testDoneAt !== null && !bot.testError && !testPending(bot)} title="Gửi tin thử">
              <div className="oa-row">
                <span className="oa-dim">
                  {testPending(bot)
                    ? 'Worker đang gửi tin thử…'
                    : bot.testError
                      ? `Lần thử gần nhất không gửi được: ${failure(bot.testError)}.`
                      : bot.testDoneAt
                        ? `Đã gửi lúc ${when(bot.testDoneAt)}. Thấy tin trên điện thoại là được.`
                        : 'Gửi một tin để chắc điện thoại nhận được (có chuông).'}
                </span>
                <button
                  type="button"
                  className="btn"
                  disabled={busy || !bot.chatBound || testPending(bot)}
                  onClick={() => void run(() => api.askOpsTest(), 'Đã yêu cầu tin thử. Worker gửi trong vài giây.')}
                >
                  Gửi tin thử
                </button>
              </div>
            </Step>

            <Step n={4} done={bot.enabled} title="Bật cảnh báo">
              <span className="oa-dim">
                {bot.enabled
                  ? 'Đang bật. Công tắc ở đầu trang.'
                  : 'Bật công tắc ở đầu trang. Cảnh báo đang mở được gửi ngay ở lượt kế tiếp, gộp trong một tin.'}
              </span>
            </Step>

            <Step n={5} done={bot.hasPing && !bot.pingError && bot.lastPingAt !== null} title="healthchecks.io (báo khi chính worker chết)">
              <form className="oa-form" onSubmit={(event) => void savePing(event)} autoComplete="off">
                <label className="field" htmlFor="oa-ping">
                  <span className="oa-dim">
                    {bot.hasPing ? `Đã đặt URL (đổi lúc ${when(bot.pingChangedAt)}). Dán URL mới để thay.` : 'Ping URL của check, dạng https://hc-ping.com/…'}
                  </span>
                  <input
                    id="oa-ping"
                    ref={pingRef}
                    className="input oa-mono"
                    type="password"
                    name="oa-ping"
                    autoComplete="off"
                    spellCheck={false}
                    placeholder="https://hc-ping.com/…"
                  />
                </label>
                <button type="submit" className="btn primary" disabled={busy || !bot.hostHasKey}>
                  Lưu URL
                </button>
                {bot.hasPing ? (
                  <button
                    type="button"
                    className="btn"
                    disabled={busy}
                    onClick={() => {
                      if (window.confirm('Xoá URL ping? healthchecks.io sẽ báo worker im lặng sau thời gian Grace.'))
                        void run(() => api.setOpsPing(''), 'Đã xoá URL ping.')
                    }}
                  >
                    Xoá URL
                  </button>
                ) : null}
              </form>
            </Step>

            <Step n={6} done={bot.quietFrom !== bot.quietUntil} title="Giờ yên lặng (giờ Việt Nam)">
              {shownQuiet ? (
                <form className="oa-form oa-quiet" onSubmit={(event) => void saveQuiet(event)}>
                  <label className="field" htmlFor="oa-quiet-from">
                    <span className="oa-dim">Từ</span>
                    <select
                      id="oa-quiet-from"
                      className="input"
                      value={shownQuiet.from}
                      onChange={(event) => setQuiet({ ...shownQuiet, from: Number(event.target.value) })}
                    >
                      {HOURS.map((h) => (
                        <option key={h} value={h}>
                          {hour(h)}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="field" htmlFor="oa-quiet-until">
                    <span className="oa-dim">Đến</span>
                    <select
                      id="oa-quiet-until"
                      className="input"
                      value={shownQuiet.until}
                      onChange={(event) => setQuiet({ ...shownQuiet, until: Number(event.target.value) })}
                    >
                      {HOURS.map((h) => (
                        <option key={h} value={h}>
                          {hour(h)}
                        </option>
                      ))}
                    </select>
                  </label>
                  <button type="submit" className="btn" disabled={busy || quiet === null}>
                    Lưu giờ
                  </button>
                </form>
              ) : null}
              <p className="oa-hint">
                Trong giờ yên lặng tin vẫn gửi nhưng không chuông, trừ khi có cảnh báo khẩn. Đặt “Từ” bằng “Đến” là không có giờ yên lặng.
              </p>
            </Step>
          </ol>
        </section>
      ) : null}

      {view && bot ? (
        <section className="oa-card">
          <h3 className="oa-h3">Tin đã gửi</h3>
          {view.messages.length === 0 ? (
            <p className="oa-dim">Chưa gửi tin nào.</p>
          ) : (
            <ul className="oa-messages">
              {view.messages.map((message) => (
                <li key={message.id} className="oa-message">
                  <div className="oa-message-head">
                    <span className="oa-tag">{PURPOSES[message.purpose] ?? message.purpose}</span>
                    <span className="oa-dim">
                      {when(message.sentAt)} · {message.loud ? 'có chuông' : 'không chuông'}
                      {message.purpose === 'alerts' ? ` · ${message.alerts} cảnh báo` : ''}
                    </span>
                  </div>
                  <pre className="oa-body">{message.body}</pre>
                </li>
              ))}
            </ul>
          )}
        </section>
      ) : null}

      {rules ? (
        <section className="oa-card">
          <h3 className="oa-h3">Bot báo thế nào</h3>
          <ul className="oa-rules">
            <li>
              Mỗi {Math.round(rules.roundSeconds / 60)} phút worker xét lại hai trang <b>Bảo trì</b> và <b>Máy chủ</b>, đúng như trang hiện.
            </li>
            <li>
              Cảnh báo <b>khẩn</b> báo ngay. Cảnh báo <b>chú ý</b> chỉ báo khi thấy {rules.warningSightings} lượt liền, để không báo vì nhiễu.
            </li>
            <li>
              Còn mở thì nhắc lại: khẩn mỗi {rules.urgentRemindHours} giờ, chú ý mỗi {rules.warningRemindHours} giờ. Chú ý nặng lên thành khẩn thì báo ngay.
            </li>
            <li>Không còn thấy {rules.resolveAfter} lượt liền thì báo “ĐÃ HẾT”.</li>
            <li>Nhiều cảnh báo cùng lúc gộp vào một tin; tối đa {rules.mostMessagesPerHour} tin mỗi giờ.</li>
            <li>
              Mỗi lượt worker ping healthchecks.io. Worker chết, hay không đọc được cơ sở dữ liệu, thì ping dừng và healthchecks.io báo cho bạn qua kênh
              của nó. Bot đang bật mà không gửi được tin 3 lượt liền thì ping báo hỏng.
            </li>
          </ul>
        </section>
      ) : null}

      <section className="oa-card">
        <h3 className="oa-h3">Chuẩn bị</h3>
        <ol className="oa-guide">
          <li>
            Ở <b>@BotFather</b>: <code>/newbot</code> tạo một bot riêng cho vận hành (không dùng bot người chơi), rồi <code>/setjoingroups</code> → chọn bot →{' '}
            <b>Disable</b>.
          </li>
          <li>Dán token ở bước 1, đợi trang hiện tên bot. Tạo link gắn, mở trên điện thoại, bấm Bắt đầu. Gửi tin thử, thấy tin rồi bật công tắc.</li>
          <li>
            Ở <b>healthchecks.io</b>: tạo check tên <code>platform-worker</code>, Period <b>1 phút</b>, Grace <b>5 phút</b>; ở Integrations thêm Telegram
            (@HealthchecksBot) hoặc email; sao chép Ping URL dán vào bước 5.
          </li>
          <li>
            Token hay URL ping từng gửi qua chat hay tin nhắn: lấy token mới bằng <code>/revoke</code> ở @BotFather, tạo URL ping mới ở healthchecks.io, rồi dán lại
            ở đây. Ai có token là điều khiển được bot.
          </li>
        </ol>
      </section>
    </div>
  )
}
