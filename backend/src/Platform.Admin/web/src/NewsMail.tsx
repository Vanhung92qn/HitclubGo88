import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { NewsInView, NewsPostOrder, NewsSchedule, NewsSchedulePlan, NotifyBoard, NotifyLine } from './api'
import './newsmail.css'

// The lobby's news, mail and ticker from the admin panel (docs/HOP-DONG-TAI-KHOAN-SANH.md §3; V480–V483). Four parts:
//   · Thông báo — the ticker's lines ("Notify", V483): the admin's own announcements, DOMAIN.COM put as the site's host. The game hosts
//     read them within seconds and push them to every lobby; the client shows them one by one, ~5 s each (LobbyViewController.ts:1942).
//   · Tin tức — a news published now, scheduled once or repeated; the ≤ 20 a player's list shows, with the source of each (admin /
//     automatic real / automatic virtual — admin only).
//   · Thư — a mail to some usernames or to every person (never a bot or a crowd name).
//   · Tự động — the automatic news's switches.
// Writes are orders the worker carries out (news, mail) or direct configuration (ticker, automatic news); one click is one request id.

const MAX_TITLE = 200
const MAX_CONTENT = 4000
const MAX_URL = 500
const TICK_MS = 5000 // the client's: each line fades in, stands, fades out (FloatStringCmp.ts:78-85)

const sleep = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms))

const ERRORS: Record<string, string> = {
  bad_request: 'Dữ liệu không hợp lệ. Kiểm tra lại các ô đã nhập.',
  conflict: 'Lệnh này đã được gửi với nội dung khác. Hãy soạn lại và gửi lại.',
  not_active: 'Lịch này đã bị huỷ hoặc đã chạy xong.',
  not_found: 'Câu này không còn nữa (có thể vừa bị xoá ở nơi khác).',
  full: 'Đã đủ 10 câu thông báo. Xoá bớt hoặc sửa câu cũ.',
  empty: 'Câu thông báo đang trống.',
  not_plain: 'Không dùng emoji, xuống dòng hay ký tự điều khiển — client có thể hiện ô vuông.',
  too_long: 'Câu quá dài (tính cả tên miền sau khi thay).',
  no_domain: 'Chưa cấu hình tên miền (Platform:PublicOrigin) nên chưa dùng được DOMAIN.COM.',
  forbidden: 'Chỉ superadmin được thay đổi.',
  csrf: 'Phiên làm việc hết hạn bảo vệ. Hãy tải lại trang.',
  error: 'Có lỗi xảy ra. Thử lại sau.',
}

const errorText = (code: string): string => ERRORS[code] ?? ERRORS.error

function when(iso: string | null): string {
  if (!iso) return '—'
  return new Date(iso).toLocaleString('vi-VN', { hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit', year: 'numeric' })
}

const DAYS = ['Chủ nhật', 'Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7']

function cadenceText(s: NewsSchedule): string {
  const time = s.minuteOfDay != null ? `${String(Math.floor(s.minuteOfDay / 60)).padStart(2, '0')}:${String(s.minuteOfDay % 60).padStart(2, '0')}` : ''
  if (s.cadence === 1) return `Một lần · ${when(s.runAt)}`
  if (s.cadence === 2) return `Hằng ngày · ${time}`
  return `Hằng tuần · ${DAYS[s.dayOfWeek ?? 0]} ${time}`
}

// The ticker's rule for one line, as the game hosts apply it (LobbyTickerLines.RefusalOf / Render): trimmed of spaces; no control
// character, nothing outside the BMP; at most `most` characters as written and as shown; DOMAIN.COM (any case) put as the domain.
function renderLine(text: string, board: NotifyBoard): { shown: string | null; refusal: string | null } {
  const line = text.replace(/^ +| +$/g, '')
  if (line.length === 0) return { shown: null, refusal: 'empty' }
  if (/[\u0000-\u001f\u007f-\u009f\ud800-\udfff]/.test(line)) return { shown: null, refusal: 'not_plain' }
  if (line.length > board.mostLength) return { shown: null, refusal: 'too_long' }
  let shown = line
  if (line.toUpperCase().includes(board.token.toUpperCase())) {
    if (!board.domain) return { shown: null, refusal: 'no_domain' }
    shown = line.replace(new RegExp(board.token.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'gi'), board.domain)
  }
  return shown.length > board.mostLength ? { shown: null, refusal: 'too_long' } : { shown, refusal: null }
}

const shownLines = (board: NotifyBoard | null): string[] =>
  board ? board.lines.filter((l) => l.enabled).map((l) => renderLine(l.text, board).shown).filter((s): s is string => s !== null) : []

type Tab = 'notify' | 'news' | 'mail' | 'auto'
type Say = (kind: 'ok' | 'fail', text: string) => void
type Toast = { id: number; kind: 'ok' | 'fail'; text: string }

const TABS: { key: Tab; label: string; icon: string }[] = [
  { key: 'notify', label: 'Thông báo', icon: 'bolt' },
  { key: 'news', label: 'Tin tức', icon: 'bell' },
  { key: 'mail', label: 'Thư', icon: 'pencil' },
  { key: 'auto', label: 'Tự động', icon: 'cog' },
]

export default function NewsMail({ onExpired }: { onExpired: () => void }): ReactNode {
  const [tab, setTab] = useState<Tab>('notify')
  const [toasts, setToasts] = useState<Toast[]>([])
  const [version, setVersion] = useState(0)
  const nextToast = useRef(1)

  const say = useCallback<Say>((kind, text) => {
    const id = nextToast.current++
    setToasts((all) => [...all, { id, kind, text }])
    window.setTimeout(() => setToasts((all) => all.filter((t) => t.id !== id)), 5200)
  }, [])
  const bump = useCallback(() => setVersion((v) => v + 1), [])
  const index = TABS.findIndex((t) => t.key === tab)

  return (
    <div className="nm-page">
      <Hero version={version} onExpired={onExpired} />

      <nav className="nm-tabs" role="tablist" style={{ ['--i' as string]: index }}>
        <span className="nm-tabs-glide" aria-hidden="true" />
        {TABS.map((t) => (
          <button key={t.key} role="tab" aria-selected={tab === t.key} className={`nm-tab${tab === t.key ? ' active' : ''}`} onClick={() => setTab(t.key)}>
            <Icon name={t.icon} /> <span>{t.label}</span>
          </button>
        ))}
      </nav>

      <div key={tab} className="nm-pane">
        {tab === 'notify' ? <NotifyTab onExpired={onExpired} say={say} bump={bump} /> : null}
        {tab === 'news' ? <NewsTab onExpired={onExpired} say={say} bump={bump} /> : null}
        {tab === 'mail' ? <MailTab onExpired={onExpired} say={say} /> : null}
        {tab === 'auto' ? <AutoTab onExpired={onExpired} say={say} bump={bump} /> : null}
      </div>

      <div className="nm-toasts" aria-live="polite">
        {toasts.map((t) => (
          <div key={t.id} className={`nm-toast ${t.kind}`}>
            <span className="nm-toast-dot" aria-hidden="true" />
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------
// The hero: what the lobby shows now — the ticker as a player sees it, and the counts
// ---------------------------------------------------------------------------------------------------

function Hero({ version, onExpired }: { version: number; onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<NotifyBoard | null>(null)
  const [inView, setInView] = useState<NewsInView[] | null>(null)
  const [schedules, setSchedules] = useState<NewsSchedule[] | null>(null)
  const [auto, setAuto] = useState<api.AutoNewsSettings | null>(null)
  const [at, setAt] = useState(0)

  useEffect(() => {
    void Promise.all([api.getNotify(), api.newsInView(), api.listNewsSchedules({ limit: 50 }), api.getAutoNewsSettings()]).then(([n, v, s, a]) => {
      if ([n, v, s, a].some((r) => !r.ok && r.status === 401)) onExpired()
      if (n.ok) setBoard(n.value)
      if (v.ok) setInView(v.value)
      if (s.ok) setSchedules(s.value)
      if (a.ok) setAuto(a.value)
    })
  }, [version, onExpired])

  const lines = shownLines(board)
  useEffect(() => {
    setAt(0)
    if (lines.length < 2) return undefined
    const timer = window.setInterval(() => setAt((i) => i + 1), TICK_MS)
    return () => window.clearInterval(timer)
  }, [lines.length])

  const current = lines.length > 0 ? lines[at % lines.length] : null
  const activeSchedules = schedules?.filter((s) => s.active).length ?? null
  const autoOn = auto ? auto.jackpotNewsOn || auto.goldenBoardOn : null

  return (
    <header className="nm-hero">
      <div className="nm-hero-text">
        <span className="nm-kicker">Sảnh · hộp thư · chữ chạy</span>
        <h1>Tin tức &amp; Thư</h1>
        <p>Soạn thông báo chạy ở sảnh, đăng tin tức và gửi thư cho người chơi. Mọi thay đổi tới sảnh trong vài giây.</p>
      </div>

      <div className="nm-ticker" aria-label="Chữ chạy người chơi đang thấy">
        <span className="nm-ticker-badge">
          <i aria-hidden="true" /> Đang chạy ở sảnh
        </span>
        <div className="nm-ticker-bar">
          {current ? (
            <span key={`${at}-${current}`} className={`nm-ticker-line${lines.length > 1 ? ' cycle' : ''}`}>{current}</span>
          ) : (
            <span className="nm-ticker-empty">{board ? 'Chưa có câu thông báo nào đang bật — thanh chữ chạy để trống.' : 'Đang tải…'}</span>
          )}
        </div>
        {lines.length > 1 ? (
          <div className="nm-ticker-dots" aria-hidden="true">
            {lines.map((_, i) => <span key={i} className={i === at % lines.length ? 'on' : ''} />)}
          </div>
        ) : null}
      </div>

      <div className="nm-kpis">
        <Kpi label="Câu thông báo bật" value={board ? `${lines.length}/${board.mostLines}` : '…'} tone="gold" />
        <Kpi label="Tin đang hiện" value={inView ? `${inView.length}/20` : '…'} tone="accent" />
        <Kpi label="Lịch đang chạy" value={activeSchedules ?? '…'} tone="accent" />
        <Kpi label="Tin tự động" value={autoOn == null ? '…' : autoOn ? 'BẬT' : 'TẮT'} tone={autoOn ? 'ok' : 'muted'} />
      </div>
    </header>
  )
}

function Kpi({ label, value, tone }: { label: string; value: ReactNode; tone: 'gold' | 'accent' | 'ok' | 'muted' }): ReactNode {
  return (
    <div className={`nm-kpi ${tone}`}>
      <strong>{value}</strong>
      <span>{label}</span>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------
// Thông báo — the ticker's lines (V483)
// ---------------------------------------------------------------------------------------------------

const SUGGESTIONS = ['Xu ảo, bảo mật tối đa tại DOMAIN.COM', 'Trải nghiệm và xem trực tiếp bóng đá tại DOMAIN.COM']

function NotifyTab({ onExpired, say, bump }: { onExpired: () => void; say: Say; bump: () => void }): ReactNode {
  const [board, setBoard] = useState<NotifyBoard | null>(null)
  const [draft, setDraft] = useState('')
  const [editing, setEditing] = useState<{ id: number; text: string } | null>(null)
  const [confirming, setConfirming] = useState<number | null>(null)
  const [busy, setBusy] = useState(false)
  const input = useRef<HTMLInputElement>(null)
  // One change at a time, held at once: `busy` disables the buttons only after React renders, so a double click could send twice.
  const inFlight = useRef(false)

  const load = useCallback(async () => {
    const r = await api.getNotify()
    if (r.ok) setBoard(r.value)
    else if (r.status === 401) onExpired()
  }, [onExpired])

  useEffect(() => {
    void load()
  }, [load])

  async function act(run: () => Promise<api.Result<{ id: number }>>, done: string): Promise<boolean> {
    if (inFlight.current) return false
    inFlight.current = true
    setBusy(true)
    try {
      const r = await run()
      if (!r.ok) {
        if (r.status === 401) onExpired()
        say('fail', errorText(r.error))
        return false
      }
      say('ok', done)
      bump()
      return true
    } finally {
      inFlight.current = false
      setBusy(false)
      await load()
    }
  }

  if (!board) {
    return <section className="nm-card"><p className="nm-empty">Đang tải…</p></section>
  }

  const draftCheck = renderLine(draft, board)
  const full = board.lines.length >= board.mostLines

  function insertToken(): void {
    const el = input.current
    const start = el?.selectionStart ?? draft.length
    const end = el?.selectionEnd ?? draft.length
    const next = draft.slice(0, start) + board!.token + draft.slice(end)
    setDraft(next)
    window.requestAnimationFrame(() => {
      el?.focus()
      el?.setSelectionRange(start + board!.token.length, start + board!.token.length)
    })
  }

  async function add(): Promise<void> {
    if (await act(() => api.addNotify(draft), 'Đã thêm câu thông báo.')) setDraft('')
  }

  async function saveEdit(line: NotifyLine): Promise<void> {
    if (editing && (await act(() => api.updateNotify(line.id, editing.text, line.enabled), 'Đã sửa câu.'))) setEditing(null)
  }

  return (
    <div className="nm-grid">
      <section className="nm-card nm-compose">
        <div className="nm-ctitle">
          <span className="nm-kicker">Chữ chạy ở sảnh</span>
          <h2>Thêm câu thông báo</h2>
        </div>

        <label className="nm-field">
          <span>Câu thông báo</span>
          <input
            ref={input}
            value={draft}
            maxLength={board.mostLength + 20}
            onChange={(e) => setDraft(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && !draftCheck.refusal && !full && !busy) void add()
            }}
            placeholder="VD: Xu ảo, bảo mật tối đa tại DOMAIN.COM"
          />
        </label>

        <div className="nm-tools">
          <button type="button" className="nm-chip token" onClick={insertToken}>+ {board.token}</button>
          <Meter used={draftCheck.shown?.length ?? draft.replace(/^ +| +$/g, '').length} most={board.mostLength} />
        </div>

        <div className={`nm-preview${draftCheck.refusal && draft.trim() ? ' bad' : ''}`}>
          <span className="nm-preview-label">Người chơi sẽ thấy</span>
          <span className="nm-preview-line">
            {draft.trim() === '' ? <em>Gõ câu ở trên…</em> : draftCheck.shown ?? errorText(draftCheck.refusal ?? 'error')}
          </span>
        </div>

        <p className="nm-hint">
          Viết <code>{board.token}</code> ở chỗ muốn hiện tên miền — hệ thống thay bằng{' '}
          <strong>{board.domain ?? 'tên miền (chưa cấu hình)'}</strong>, viết hoa. Tối đa {board.mostLines} câu, mỗi câu {board.mostLength} ký tự, không emoji.
        </p>

        <button className="nm-primary" disabled={busy || full || draftCheck.refusal !== null} onClick={() => void add()}>
          {busy ? <span className="nm-spin" aria-hidden="true" /> : <Icon name="bolt" />} {full ? 'Đã đủ 10 câu' : 'Thêm vào chữ chạy'}
        </button>

        <div className="nm-suggest">
          <span>Gợi ý:</span>
          {SUGGESTIONS.map((s) => (
            <button key={s} type="button" className="nm-chip" onClick={() => setDraft(s)}>{s}</button>
          ))}
        </div>
      </section>

      <section className="nm-card nm-lines-card">
        <div className="nm-ctitle row">
          <div>
            <span className="nm-kicker">Lần lượt từng câu, mỗi câu ~10 giây</span>
            <h2>Các câu đang có ({board.lines.length}/{board.mostLines})</h2>
          </div>
          <div className="nm-meterbar" aria-hidden="true"><i style={{ ['--w' as string]: `${(board.lines.length / board.mostLines) * 100}%` }} /></div>
        </div>

        <p className="nm-hint">
          Chữ chạy hiện ở sảnh và khi mở mini game; trong bàn game bài không có thanh này. Người đang ngồi ở sảnh thấy danh sách mới
          trong vài giây, ở thanh chạy lớn. Thanh thông báo cố định dưới tiêu đề sảnh đọc danh sách một lần lúc tải trang, nên thêm,
          tắt, sửa hay đổi thứ tự chỉ đổi thanh đó từ lần tải trang sau.
        </p>

        {board.lines.length === 0 ? (
          <div className="nm-void">
            <span className="nm-void-orb"><Icon name="bolt" /></span>
            <strong>Chưa có câu thông báo nào</strong>
            <span>Thanh chữ chạy ở sảnh đang để trống. Thêm câu đầu tiên ở bên trái.</span>
          </div>
        ) : (
          <ol className="nm-lines">
            {board.lines.map((line, i) => {
              const view = renderLine(line.text, board)
              const isEditing = editing?.id === line.id
              const editCheck = isEditing ? renderLine(editing.text, board) : null
              return (
                <li key={line.id} className={`nm-line${line.enabled ? '' : ' off'}${view.refusal ? ' warn' : ''}`}>
                  <span className="nm-line-no">{i + 1}</span>

                  {isEditing ? (
                    <div className="nm-line-edit">
                      <input
                        autoFocus
                        value={editing.text}
                        onChange={(e) => setEditing({ id: line.id, text: e.target.value })}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter' && !editCheck?.refusal) void saveEdit(line)
                          if (e.key === 'Escape') setEditing(null)
                        }}
                      />
                      <span className={`nm-line-raw${editCheck?.refusal ? ' bad' : ''}`}>
                        {editCheck?.shown ?? errorText(editCheck?.refusal ?? 'error')}
                      </span>
                    </div>
                  ) : (
                    <div className="nm-line-text">
                      <strong>{view.shown ?? line.text}</strong>
                      {view.refusal ? (
                        <span className="nm-line-raw bad">Không hiện: {errorText(view.refusal)}</span>
                      ) : view.shown !== line.text ? (
                        <span className="nm-line-raw">{line.text}</span>
                      ) : null}
                    </div>
                  )}

                  <div className="nm-line-actions">
                    {isEditing ? (
                      <>
                        <button className="nm-icon-btn ok" title="Lưu" disabled={busy || editCheck?.refusal != null} onClick={() => void saveEdit(line)}>
                          <Icon name="check" />
                        </button>
                        <button className="nm-icon-btn" title="Huỷ" onClick={() => setEditing(null)}>✕</button>
                      </>
                    ) : confirming === line.id ? (
                      <span className="nm-confirm">
                        Xoá câu này?
                        <button className="nm-ghost danger" disabled={busy} onClick={() => void act(() => api.deleteNotify(line.id), 'Đã xoá câu.').then(() => setConfirming(null))}>
                          Xoá
                        </button>
                        <button className="nm-ghost" onClick={() => setConfirming(null)}>Không</button>
                      </span>
                    ) : (
                      <>
                        <button
                          className={`nm-switch${line.enabled ? ' on' : ''}`}
                          role="switch"
                          aria-checked={line.enabled}
                          title={line.enabled ? 'Đang bật — bấm để tắt' : 'Đang tắt — bấm để bật'}
                          disabled={busy}
                          onClick={() => void act(() => api.updateNotify(line.id, line.text, !line.enabled), line.enabled ? 'Đã tắt câu.' : 'Đã bật câu.')}
                        >
                          <i />
                        </button>
                        <button className="nm-icon-btn" title="Lên" disabled={busy || i === 0} onClick={() => void act(() => api.moveNotify(line.id, true), 'Đã đổi thứ tự.')}>↑</button>
                        <button
                          className="nm-icon-btn"
                          title="Xuống"
                          disabled={busy || i === board.lines.length - 1}
                          onClick={() => void act(() => api.moveNotify(line.id, false), 'Đã đổi thứ tự.')}
                        >
                          ↓
                        </button>
                        <button className="nm-icon-btn" title="Sửa" onClick={() => setEditing({ id: line.id, text: line.text })}><Icon name="pencil" /></button>
                        <button className="nm-icon-btn danger" title="Xoá" onClick={() => setConfirming(line.id)}>✕</button>
                      </>
                    )}
                  </div>
                </li>
              )
            })}
          </ol>
        )}
      </section>
    </div>
  )
}

function Meter({ used, most }: { used: number; most: number }): ReactNode {
  const tone = used > most ? 'bad' : used > most * 0.9 ? 'warn' : ''
  return <span className={`nm-count ${tone}`}>{used}/{most}</span>
}

// ---------------------------------------------------------------------------------------------------
// Tin tức — orders the worker carries out, and the shown list
// ---------------------------------------------------------------------------------------------------

// Submits an order, then polls it until the worker answers (status 2 done / 3 refused) — up to ~15 s.
function usePoll(onExpired: () => void): (submit: () => Promise<api.Result<{ orderId: number }>>) => Promise<NewsPostOrder | 'conflict' | 'error' | null> {
  return useCallback(async (submit) => {
    const r = await submit()
    if (!r.ok) {
      if (r.status === 401) onExpired()
      return r.error === 'conflict' ? 'conflict' : 'error'
    }

    for (let i = 0; i < 30; i++) {
      const list = await api.listNewsOrders({ id: r.value.orderId })
      if (!list.ok) {
        if (list.status === 401) onExpired()
        return 'error'
      }

      const order = list.value[0]
      if (order && order.status !== 1) return order
      await sleep(500)
    }

    return null // still processing — the list shows it when it finishes.
  }, [onExpired])
}

function NewsTab({ onExpired, say, bump }: { onExpired: () => void; say: Say; bump: () => void }): ReactNode {
  const [title, setTitle] = useState('')
  const [content, setContent] = useState('')
  const [url, setUrl] = useState('')
  const [schedule, setSchedule] = useState(false)
  const [cadence, setCadence] = useState<1 | 2 | 3>(2)
  const [runAt, setRunAt] = useState('')
  const [time, setTime] = useState('09:00')
  const [dow, setDow] = useState(1)
  const [grace, setGrace] = useState(30)
  const [busy, setBusy] = useState(false)

  const [inView, setInView] = useState<NewsInView[]>([])
  const [orders, setOrders] = useState<NewsPostOrder[]>([])
  const [schedules, setSchedules] = useState<NewsSchedule[]>([])
  const poll = usePoll(onExpired)

  const refresh = useCallback(async () => {
    const [v, o, s] = await Promise.all([api.newsInView(), api.listNewsOrders({ limit: 30 }), api.listNewsSchedules({ limit: 30 })])
    if (v.ok) setInView(v.value)
    else if (v.status === 401) onExpired()
    if (o.ok) setOrders(o.value.filter((x) => x.kind !== 3))
    if (s.ok) setSchedules(s.value)
  }, [onExpired])

  useEffect(() => {
    void refresh()
  }, [refresh])

  const trimTitle = title.trim()
  const trimContent = content.trim()
  const trimUrl = url.trim()
  const validText = trimTitle.length >= 1 && trimTitle.length <= MAX_TITLE && trimContent.length >= 1 && trimContent.length <= MAX_CONTENT && trimUrl.length <= MAX_URL
  const minuteOfDay = Number(time.slice(0, 2)) * 60 + Number(time.slice(3, 5))
  const validSchedule = !schedule || (cadence === 1 ? runAt !== '' : grace >= 1 && grace <= 1440)
  const canSend = validText && validSchedule && !busy

  function reset(): void {
    setTitle('')
    setContent('')
    setUrl('')
    setSchedule(false)
  }

  function said(order: NewsPostOrder | 'conflict' | 'error' | null, done: string, clear: boolean): void {
    if (order === 'conflict' || order === 'error') {
      say('fail', errorText(order))
    } else if (order === null) {
      say('ok', 'Đã gửi, đang xử lý…')
    } else if (order.status === 2) {
      say('ok', done)
      if (clear) reset()
    } else {
      say('fail', order.note ?? 'Lệnh bị từ chối.')
    }
  }

  async function submit(): Promise<void> {
    setBusy(true)
    try {
      const requestId = crypto.randomUUID()
      if (!schedule) {
        said(await poll(() => api.publishNews(requestId, trimTitle, trimContent, trimUrl || null)), 'Đã đăng tin.', true)
      } else {
        const plan: NewsSchedulePlan = {
          title: trimTitle,
          content: trimContent,
          url: trimUrl || null,
          cadence,
          runAt: cadence === 1 ? new Date(runAt).toISOString() : null,
          minuteOfDay: cadence === 1 ? null : minuteOfDay,
          dayOfWeek: cadence === 3 ? dow : null,
          graceMinutes: grace,
        }
        const r = await api.createNewsSchedule(requestId, plan)
        if (!r.ok) {
          if (r.status === 401) onExpired()
          say('fail', errorText(r.error))
        } else {
          say('ok', 'Đã tạo lịch đăng tin.')
          reset()
        }
      }
    } finally {
      setBusy(false)
      bump()
      await refresh()
    }
  }

  async function retract(news: NewsInView): Promise<void> {
    setBusy(true)
    try {
      said(await poll(() => api.retractNews(crypto.randomUUID(), news.id)), 'Đã thu hồi tin.', false)
    } finally {
      setBusy(false)
      bump()
      await refresh()
    }
  }

  async function cancel(s: NewsSchedule): Promise<void> {
    const r = await api.cancelNewsSchedule(s.id)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      say('fail', errorText(r.error))
    } else {
      say('ok', 'Đã huỷ lịch.')
    }
    bump()
    await refresh()
  }

  return (
    <div className="nm-grid">
      <section className="nm-card nm-compose">
        <div className="nm-ctitle">
          <span className="nm-kicker">Tin tức trong hộp thư</span>
          <h2>Soạn tin</h2>
          <p className="nm-hint">
            Tin đăng ở đây tới hộp thư của mọi người chơi, kể cả người lập tài khoản sau khi đăng, và nằm trên các thư riêng. Chuông tăng
            ngay khi đăng; mở ra là tin được đánh dấu đã đọc, xoá thì chỉ ẩn với người xoá. Nút "Tin tức" ở đầu sảnh của hai cổng này luôn
            báo "Tính năng sắp ra mắt !" nên không dùng được; tin có ảnh thì đăng ở trang "Banner sảnh", mục Popup sự kiện.
          </p>
        </div>
        <label className="nm-field">
          <span>Tiêu đề <Meter used={trimTitle.length} most={MAX_TITLE} /></span>
          <input value={title} maxLength={MAX_TITLE} onChange={(e) => setTitle(e.target.value)} placeholder="VD: GÓC CẢNH BÁO" />
        </label>
        <label className="nm-field">
          <span>Nội dung <Meter used={trimContent.length} most={MAX_CONTENT} /></span>
          <textarea value={content} maxLength={MAX_CONTENT} rows={6} onChange={(e) => setContent(e.target.value)} placeholder="Nội dung tin tức…" />
        </label>
        <label className="nm-field">
          <span>Liên kết (tuỳ chọn)</span>
          <input value={url} maxLength={MAX_URL} onChange={(e) => setUrl(e.target.value)} placeholder="https://…" />
          <small>Hiện thành một dòng xanh cuối tin; chạm vào là mở địa chỉ.</small>
        </label>

        <label className="nm-toggle">
          <button type="button" role="switch" aria-checked={schedule} className={`nm-switch${schedule ? ' on' : ''}`} onClick={() => setSchedule(!schedule)}>
            <i />
          </button>
          Hẹn giờ / lặp lại
        </label>

        {schedule ? (
          <div className="nm-schedule">
            <div className="nm-seg">
              {([[1, 'Một lần'], [2, 'Hằng ngày'], [3, 'Hằng tuần']] as const).map(([c, label]) => (
                <button key={c} type="button" className={cadence === c ? 'active' : ''} onClick={() => setCadence(c)}>{label}</button>
              ))}
            </div>
            {cadence === 1 ? (
              <label className="nm-field">
                <span>Thời điểm đăng</span>
                <input type="datetime-local" value={runAt} onChange={(e) => setRunAt(e.target.value)} />
              </label>
            ) : (
              <div className="nm-row">
                {cadence === 3 ? (
                  <label className="nm-field">
                    <span>Thứ</span>
                    <select value={dow} onChange={(e) => setDow(Number(e.target.value))}>
                      {DAYS.map((d, i) => <option key={i} value={i}>{d}</option>)}
                    </select>
                  </label>
                ) : null}
                <label className="nm-field">
                  <span>Giờ (giờ Việt Nam)</span>
                  <input type="time" value={time} onChange={(e) => setTime(e.target.value)} />
                </label>
              </div>
            )}
            <label className="nm-field">
              <span>Ân hạn lỡ giờ (phút)</span>
              <input type="number" min={1} max={1440} value={grace} onChange={(e) => setGrace(Number(e.target.value))} />
              <small>Nếu hệ thống nghỉ đúng giờ hẹn: chỉ đăng lần gần nhất trong ân hạn này, không đăng dồn.</small>
            </label>
          </div>
        ) : null}

        <button className="nm-primary" disabled={!canSend} onClick={() => void submit()}>
          {busy ? <span className="nm-spin" aria-hidden="true" /> : <Icon name="bell" />} {schedule ? 'Tạo lịch' : 'Đăng ngay'}
        </button>
      </section>

      <div className="nm-stack">
        <section className="nm-card">
          <div className="nm-ctitle row">
            <div>
              <span className="nm-kicker">Tin admin luôn được giữ · tin tự động tự thu hồi</span>
              <h2>Đang hiển thị ({inView.length}/20)</h2>
            </div>
            <div className="nm-meterbar" aria-hidden="true"><i style={{ ['--w' as string]: `${(inView.length / 20) * 100}%` }} /></div>
          </div>
          <ul className="nm-list">
            {inView.length === 0 ? <li className="nm-empty">Chưa có tin nào đang hiển thị.</li> : null}
            {inView.map((n) => (
              <li key={n.id} className="nm-item">
                <div>
                  <strong>{n.title}</strong>
                  <span className="nm-meta">{when(n.publishedAt)} · {n.publishedBy}</span>
                </div>
                {sourceTag(n.source)}
                <button className="nm-ghost" disabled={busy} onClick={() => void retract(n)}>Thu hồi</button>
              </li>
            ))}
          </ul>
        </section>

        <section className="nm-card">
          <div className="nm-ctitle">
            <span className="nm-kicker">Giờ Việt Nam</span>
            <h2>Lịch đăng tin</h2>
          </div>
          <ul className="nm-list">
            {schedules.length === 0 ? <li className="nm-empty">Chưa có lịch nào.</li> : null}
            {schedules.map((s) => (
              <li key={s.id} className={`nm-item${s.active ? '' : ' off'}`}>
                <div>
                  <strong>{s.title}</strong>
                  <span className="nm-meta">
                    {cadenceText(s)}
                    {!s.active ? ' · đã huỷ' : ''}
                    {s.lastFire?.outcome === 2 ? ' · lần gần nhất bỏ qua (lỡ giờ)' : ''}
                  </span>
                </div>
                {s.active ? <span className="nm-badge live">Đang chạy</span> : null}
                {s.active ? <button className="nm-ghost" onClick={() => void cancel(s)}>Huỷ lịch</button> : null}
              </li>
            ))}
          </ul>
        </section>
      </div>

      <details className="nm-card nm-wide nm-fold">
        <summary>
          <h2>Lệnh gần đây</h2>
          <span className="nm-chev" aria-hidden="true" />
        </summary>
        <OrderTable orders={orders} />
      </details>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------
// Tự động — the automatic news's switches (V481, V482)
// ---------------------------------------------------------------------------------------------------

function AutoTab({ onExpired, say, bump }: { onExpired: () => void; say: Say; bump: () => void }): ReactNode {
  const [settings, setSettings] = useState<api.AutoNewsSettings | null>(null)
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    void api.getAutoNewsSettings().then((r) => {
      if (r.ok) setSettings(r.value)
      else if (r.status === 401) onExpired()
    })
  }, [onExpired])

  if (!settings) {
    return <section className="nm-card"><p className="nm-empty">Đang tải…</p></section>
  }

  const s = settings
  const patch = (p: Partial<api.AutoNewsSettings>): void => setSettings({ ...s, ...p })

  async function save(): Promise<void> {
    setSaving(true)
    const r = await api.setAutoNewsSettings({
      jackpotOn: s.jackpotNewsOn,
      threshold: s.jackpotThreshold,
      perHour: s.jackpotPerHour,
      goldenOn: s.goldenBoardOn,
      retractHours: s.autoRetractHours,
    })
    setSaving(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      say('fail', 'Lưu không được. Kiểm tra lại các giá trị.')
    } else {
      say('ok', 'Đã lưu cài đặt tin tự động.')
      bump()
    }
  }

  return (
    <div className="nm-grid">
      <section className={`nm-card nm-feature${s.jackpotNewsOn ? ' lit' : ''}`}>
        <div className="nm-feature-head">
          <span className="nm-feature-orb gold"><Icon name="trophy" /></span>
          <div>
            <h2>Tin nổ hũ</h2>
            <p>Lần nổ thật, và lần nổ ảo lấy đúng từ lịch sử hũ của từng game (người chơi mở lịch sử hũ thấy khớp).</p>
          </div>
          <button type="button" role="switch" aria-checked={s.jackpotNewsOn} className={`nm-switch big${s.jackpotNewsOn ? ' on' : ''}`} onClick={() => patch({ jackpotNewsOn: !s.jackpotNewsOn })}>
            <i />
          </button>
        </div>
        <div className="nm-row">
          <label className="nm-field">
            <span>Ngưỡng nổ hũ</span>
            <input type="number" min={1} value={s.jackpotThreshold} onChange={(e) => patch({ jackpotThreshold: Number(e.target.value) })} />
            <small>≈ {(s.jackpotThreshold / 1_000_000).toLocaleString('vi-VN')} triệu</small>
          </label>
          <label className="nm-field">
            <span>Tối đa mỗi giờ</span>
            <input type="number" min={0} max={60} value={s.jackpotPerHour} onChange={(e) => patch({ jackpotPerHour: Number(e.target.value) })} />
            <small>Tính chung tin thật và tin ảo.</small>
          </label>
        </div>
      </section>

      <section className={`nm-card nm-feature${s.goldenBoardOn ? ' lit' : ''}`}>
        <div className="nm-feature-head">
          <span className="nm-feature-orb accent"><Icon name="chart" /></span>
          <div>
            <h2>Bảng vàng mỗi ngày</h2>
            <p>00:05 mỗi ngày: một tin về những người thắng lớn nhất hôm trước — bảng xếp hạng Tài Xỉu và người chơi thật ở mọi game. Ở tới bảng hôm sau.</p>
          </div>
          <button type="button" role="switch" aria-checked={s.goldenBoardOn} className={`nm-switch big${s.goldenBoardOn ? ' on' : ''}`} onClick={() => patch({ goldenBoardOn: !s.goldenBoardOn })}>
            <i />
          </button>
        </div>
        <label className="nm-field">
          <span>Tin tự động tự thu hồi sau (giờ)</span>
          <input type="number" min={1} max={168} value={s.autoRetractHours} onChange={(e) => patch({ autoRetractHours: Number(e.target.value) })} />
          <small>Tin admin không bao giờ tự thu hồi và luôn được giữ trong 20 ô.</small>
        </label>
      </section>

      <div className="nm-wide nm-savebar">
        <span className="nm-hint">{s.updatedBy ? `Sửa lần cuối: ${when(s.updatedAt)} · ${s.updatedBy}` : 'Chưa sửa lần nào — mặc định tắt.'}</span>
        <button className="nm-primary" disabled={saving} onClick={() => void save()}>
          {saving ? <span className="nm-spin" aria-hidden="true" /> : <Icon name="check" />} Lưu cài đặt
        </button>
      </div>

      <AutoMailSection onExpired={onExpired} say={say} />
    </div>
  )
}

// The automatic mails (V487): a welcome, a paid jackpot share, a big win — each on its own switch; a switch mails only what happens from
// the moment it is turned on (turned off and on again, nothing of the time it was off).
function AutoMailSection({ onExpired, say }: { onExpired: () => void; say: Say }): ReactNode {
  const [mail, setMail] = useState<api.AutoMailSettings | null>(null)
  const [saving, setSaving] = useState(false)

  const load = useCallback(async () => {
    const r = await api.getAutoMailSettings()
    if (r.ok) setMail(r.value)
    else if (r.status === 401) onExpired()
  }, [onExpired])

  useEffect(() => {
    void load()
  }, [load])

  if (!mail) {
    return <section className="nm-card nm-wide"><p className="nm-empty">Đang tải thư tự động…</p></section>
  }

  const m = mail
  const patch = (p: Partial<api.AutoMailSettings>): void => setMail({ ...m, ...p })
  const since = (on: boolean, at: string | null, sent: number): string =>
    on ? (at ? `Bật từ ${when(at)} · đã gửi ${sent.toLocaleString('vi-VN')} thư` : 'Bật khi lưu — chỉ gửi cho việc xảy ra từ lúc đó.') : `Đang tắt · đã gửi ${sent.toLocaleString('vi-VN')} thư`

  async function save(): Promise<void> {
    setSaving(true)
    const r = await api.setAutoMailSettings({ welcomeOn: m.welcomeOn, jackpotOn: m.jackpotMailOn, bigWinOn: m.bigWinOn, threshold: m.bigWinThreshold })
    setSaving(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      say('fail', 'Lưu không được. Kiểm tra lại ngưỡng thắng lớn.')
    } else {
      say('ok', 'Đã lưu cài đặt thư tự động.')
      void load()
    }
  }

  const cards: { key: 'welcomeOn' | 'jackpotMailOn' | 'bigWinOn'; icon: string; orb: string; title: string; text: string; at: string | null; sent: number }[] = [
    { key: 'welcomeOn', icon: 'user', orb: 'accent', title: 'Thư chào mừng', text: 'Tài khoản mới, lần đầu đăng nhập: một thư chào mừng có tên miền của web.', at: m.welcomeSince, sent: m.welcomeSent },
    { key: 'jackpotMailOn', icon: 'coins', orb: 'gold', title: 'Thư trúng hũ', text: 'Người chơi thật nhận phần hũ: một thư sau khi tiền đã vào tài khoản.', at: m.jackpotMailSince, sent: m.jackpotSent },
    { key: 'bigWinOn', icon: 'trophy', orb: 'gold', title: 'Thư thắng lớn', text: 'Một ván thắng từ ngưỡng trở lên: một thư mỗi ván (phần hũ đã có thư riêng).', at: m.bigWinSince, sent: m.bigWinSent },
  ]

  return (
    <>
      <span className="nm-wide nm-kicker nm-section">Thư tự động · gửi vào hộp thư người chơi</span>
      {cards.map((c) => (
        <section key={c.key} className={`nm-card nm-feature${m[c.key] ? ' lit' : ''}`}>
          <div className="nm-feature-head">
            <span className={`nm-feature-orb ${c.orb}`}><Icon name={c.icon} /></span>
            <div>
              <h2>{c.title}</h2>
              <p>{c.text}</p>
            </div>
            <button type="button" role="switch" aria-checked={m[c.key]} className={`nm-switch big${m[c.key] ? ' on' : ''}`} onClick={() => patch({ [c.key]: !m[c.key] })}>
              <i />
            </button>
          </div>
          <small className="nm-hint">{since(m[c.key], c.at, c.sent)}</small>
          {c.key === 'bigWinOn' && (
            <label className="nm-field">
              <span>Ngưỡng thắng lớn (ròng một ván)</span>
              <input type="number" min={1} value={m.bigWinThreshold} onChange={(e) => patch({ bigWinThreshold: Number(e.target.value) })} />
              <small>≈ {(m.bigWinThreshold / 1_000_000).toLocaleString('vi-VN')} triệu</small>
            </label>
          )}
        </section>
      ))}
      <div className="nm-wide nm-savebar">
        <span className="nm-hint">{m.updatedBy ? `Sửa lần cuối: ${when(m.updatedAt)} · ${m.updatedBy}` : 'Chưa sửa lần nào — mặc định tắt.'}</span>
        <button className="nm-primary" disabled={saving} onClick={() => void save()}>
          {saving ? <span className="nm-spin" aria-hidden="true" /> : <Icon name="check" />} Lưu thư tự động
        </button>
      </div>
    </>
  )
}

// ---------------------------------------------------------------------------------------------------
// Thư
// ---------------------------------------------------------------------------------------------------

function MailTab({ onExpired, say }: { onExpired: () => void; say: Say }): ReactNode {
  const [title, setTitle] = useState('')
  const [content, setContent] = useState('')
  const [audience, setAudience] = useState<1 | 2>(1)
  const [names, setNames] = useState('')
  const [busy, setBusy] = useState(false)
  const [recalling, setRecalling] = useState<number | null>(null)
  const [orders, setOrders] = useState<NewsPostOrder[]>([])
  const body = useRef<HTMLTextAreaElement>(null)
  const poll = usePoll(onExpired)

  const refresh = useCallback(async () => {
    const o = await api.listNewsOrders({ limit: 60 })
    if (o.ok) setOrders(o.value.filter((x) => x.kind === 3 || x.kind === 4))
    else if (o.status === 401) onExpired()
  }, [onExpired])

  useEffect(() => {
    void refresh()
  }, [refresh])

  const usernames = names.split(/[\s,;]+/).map((n) => n.trim()).filter((n) => n.length > 0)
  const trimTitle = title.trim()
  const trimContent = content.trim()
  const validText = trimTitle.length >= 1 && trimTitle.length <= MAX_TITLE && trimContent.length >= 1 && trimContent.length <= MAX_CONTENT
  const validAudience = audience === 2 || (usernames.length >= 1 && usernames.length <= 5000)
  const canSend = validText && validAudience && !busy
  const sends = orders.filter((o) => o.kind === 3)
  // A send's recall order, if one was given: the row shows it instead of the button (one recall of a send is enough).
  const recallOf = new Map(orders.filter((o) => o.kind === 4 && o.targetOrderId !== null).map((o) => [o.targetOrderId!, o]))

  // <gc>MÃ</gc>: the client colours it green and copies it on a tap (T621/PopupMail.ts:259-263). The code itself is made at
  // Giftcode — this only wraps it, and checks nothing.
  function insertGiftcode(): void {
    const el = body.current
    const start = el?.selectionStart ?? content.length
    const end = el?.selectionEnd ?? content.length
    const picked = content.slice(start, end).trim()
    const wrapped = `<gc>${picked === '' ? 'MÃ' : picked}</gc>`
    setContent(content.slice(0, start) + wrapped + content.slice(end))
    window.requestAnimationFrame(() => {
      el?.focus()
      // The code itself selected, ready to be typed over.
      el?.setSelectionRange(start + 4, start + wrapped.length - 5)
    })
  }

  async function recall(send: NewsPostOrder): Promise<void> {
    setRecalling(send.id)
    try {
      const order = await poll(() => api.recallMail(crypto.randomUUID(), send.id))
      if (order === 'conflict' || order === 'error') {
        say('fail', errorText(order))
        return
      }
      say('ok', order === null ? 'Đang thu hồi…' : `Đã thu hồi thư của lệnh #${send.id}.`)
    } finally {
      setRecalling(null)
      await refresh()
    }
  }

  async function submit(): Promise<void> {
    setBusy(true)
    try {
      const order = await poll(() => api.sendMail(crypto.randomUUID(), trimTitle, trimContent, audience, audience === 1 ? usernames : null))
      if (order === 'conflict' || order === 'error') {
        say('fail', errorText(order))
        return
      }
      if (order === null) {
        say('ok', 'Đã gửi, đang chuyển tới người nhận…')
      } else {
        const missing = order.notFound && order.notFound.length > 0 ? ` (${order.notFound.length} tên không tồn tại)` : ''
        say('ok', `Đã gửi ${order.sentCount} thư${missing}.`)
      }
      setTitle('')
      setContent('')
      setNames('')
    } finally {
      setBusy(false)
      await refresh()
    }
  }

  return (
    <div className="nm-grid">
      <section className="nm-card nm-compose">
        <div className="nm-ctitle">
          <span className="nm-kicker">Từ “Hệ thống” · chữ thuần</span>
          <h2>Soạn thư</h2>
        </div>
        <label className="nm-field">
          <span>Tiêu đề <Meter used={trimTitle.length} most={MAX_TITLE} /></span>
          <input value={title} maxLength={MAX_TITLE} onChange={(e) => setTitle(e.target.value)} placeholder="VD: Thông báo bảo trì" />
        </label>
        <label className="nm-field">
          <span>Nội dung <Meter used={trimContent.length} most={MAX_CONTENT} /></span>
          <textarea
            ref={body}
            value={content}
            maxLength={MAX_CONTENT}
            rows={7}
            onChange={(e) => setContent(e.target.value)}
            placeholder="Nội dung thư…"
          />
        </label>

        <div className="nm-tools">
          <button type="button" className="nm-chip token" onClick={insertGiftcode}>+ Chèn giftcode</button>
          <span className="nm-hint">Mã hiện màu xanh, người chơi chạm vào là chép được. Tạo mã ở mục <strong>Giftcode</strong>.</span>
        </div>

        <div className="nm-seg">
          <button type="button" className={audience === 1 ? 'active' : ''} onClick={() => setAudience(1)}>Một người / danh sách</button>
          <button type="button" className={audience === 2 ? 'active' : ''} onClick={() => setAudience(2)}>Tất cả người chơi</button>
        </div>

        {audience === 1 ? (
          <label className="nm-field">
            <span>Tên đăng nhập <span className="nm-count">{usernames.length} tên</span></span>
            <textarea value={names} rows={3} onChange={(e) => setNames(e.target.value)} placeholder="user1, user2 … (dấu phẩy, khoảng trắng hoặc xuống dòng)" />
          </label>
        ) : (
          <p className="nm-warn">Gửi tới <strong>mọi người chơi thật và tài khoản thử</strong> — không gửi cho bot hay tên đám đông. Mỗi người nhận đúng một thư.</p>
        )}

        <button className="nm-primary" disabled={!canSend} onClick={() => void submit()}>
          {busy ? <span className="nm-spin" aria-hidden="true" /> : <Icon name="pencil" />} Gửi thư
        </button>
      </section>

      <section className="nm-card">
        <div className="nm-ctitle">
          <span className="nm-kicker">Thu hồi là ẩn thư khỏi hộp thư người nhận</span>
          <h2>Thư đã gửi</h2>
        </div>
        <OrderTable orders={sends} recallOf={recallOf} recalling={recalling} onRecall={(o) => void recall(o)} />
      </section>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------
// Shared
// ---------------------------------------------------------------------------------------------------

function kindText(o: NewsPostOrder): string {
  if (o.kind === 1) return 'Đăng tin'
  if (o.kind === 2) return 'Thu hồi tin'
  if (o.kind === 4) return `Thu hồi thư #${o.targetOrderId}`
  return o.audience === 2 ? 'Thư · tất cả' : `Thư · ${o.usernames?.length ?? 0} tên`
}

// The admin-only badge on the preview: an admin item, an automatic real jackpot item, or an automatic virtual one (V482).
function sourceTag(source: number): ReactNode {
  if (source === 3) return <span className="nm-badge gold">Bảng vàng</span>
  if (source === 2) return <span className="nm-badge virtual">Tự động · ảo</span>
  if (source === 1) return <span className="nm-badge real">Tự động · thật</span>
  return <span className="nm-badge admin">Admin</span>
}

function statusBadge(o: NewsPostOrder): ReactNode {
  if (o.status === 1) return <span className="nm-badge wait">Đang xử lý</span>
  if (o.status === 3) return <span className="nm-badge fail">Từ chối</span>
  return <span className="nm-badge ok">Xong</span>
}

function OrderTable({ orders, recallOf, recalling, onRecall }: {
  orders: NewsPostOrder[]
  recallOf?: Map<number, NewsPostOrder>
  recalling?: number | null
  onRecall?: (order: NewsPostOrder) => void
}): ReactNode {
  if (orders.length === 0) {
    return <p className="nm-empty">Chưa có lệnh nào.</p>
  }

  return (
    <div className="nm-tablewrap">
      <table className="nm-table">
        <thead>
          <tr>
            <th>Loại</th><th>Tiêu đề</th><th>Kết quả</th><th>Trạng thái</th><th>Lúc</th>
            {onRecall ? <th>Thu hồi</th> : null}
          </tr>
        </thead>
        <tbody>
          {orders.map((o) => (
            <tr key={o.id}>
              <td>{kindText(o)}</td>
              <td className="nm-ellipsis">{o.title ?? (o.kind === 2 ? `#${o.targetNewsId}` : '—')}</td>
              <td>
                {o.kind === 3 ? `${o.sentCount} thư${o.notFound && o.notFound.length ? ` · ${o.notFound.length} không thấy` : ''}` : o.note ? o.note : o.newsId ? `#${o.newsId}` : '—'}
              </td>
              <td>{statusBadge(o)}</td>
              <td>{when(o.doneAt ?? o.createdAt)}</td>
              {onRecall ? <td>{recallCell(o, recallOf?.get(o.id), recalling === o.id, onRecall)}</td> : null}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/** A send's recall: what came of one already given, or the button that gives it. A send with no mail out has nothing to take back. */
function recallCell(send: NewsPostOrder, given: NewsPostOrder | undefined, busy: boolean, onRecall: (order: NewsPostOrder) => void): ReactNode {
  if (send.recalledCount > 0) {
    return <span className="nm-badge ok">Đã thu hồi {send.recalledCount}</span>
  }

  if (given) {
    return <span className="nm-badge wait">{given.status === 1 ? 'Đang thu hồi…' : given.note ?? 'Không có thư nào'}</span>
  }

  if (send.status === 1 || send.sentCount === 0) {
    return <span className="nm-none">—</span>
  }

  return (
    <button type="button" className="nm-ghost danger nm-recall" disabled={busy} onClick={() => onRecall(send)}>
      {busy ? <span className="nm-spin" aria-hidden="true" /> : null} Thu hồi
    </button>
  )
}
