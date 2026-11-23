import { useCallback, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { NewsInView, NewsPostOrder, NewsSchedule, NewsSchedulePlan } from './api'
import './newsmail.css'

// The lobby's news and mail from the admin panel (docs/HOP-DONG-TAI-KHOAN-SANH.md §3, V480): the admin composes a news or a mail and
// the worker carries it out within a second or two — the page submits an order and polls it until answered. News can be published now,
// scheduled once, or repeated daily/weekly; a repeating schedule keeps only one shown copy. Mail goes to one/some usernames or to every
// person (never a bot or a crowd name). One click is one request id: sending it again is the same order, never a second one.

const MAX_TITLE = 200
const MAX_CONTENT = 4000
const MAX_URL = 500

const sleep = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms))

const ERRORS: Record<string, string> = {
  bad_request: 'Dữ liệu không hợp lệ. Kiểm tra lại tiêu đề, nội dung và các lựa chọn.',
  conflict: 'Lệnh này đã được gửi với nội dung khác. Hãy soạn lại và gửi lại.',
  not_active: 'Lịch này đã bị huỷ hoặc đã chạy xong.',
  forbidden: 'Chỉ superadmin được đăng tin / gửi thư.',
  csrf: 'Phiên làm việc hết hạn bảo vệ. Hãy tải lại trang.',
  error: 'Có lỗi xảy ra. Thử lại sau.',
}

function errorText(code: string): string {
  return ERRORS[code] ?? ERRORS.error
}

function when(iso: string | null): string {
  if (!iso) return '—'
  const d = new Date(iso)
  return d.toLocaleString('vi-VN', { hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit', year: 'numeric' })
}

const DAYS = ['Chủ nhật', 'Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7']

function cadenceText(s: NewsSchedule): string {
  const time = s.minuteOfDay != null ? `${String(Math.floor(s.minuteOfDay / 60)).padStart(2, '0')}:${String(s.minuteOfDay % 60).padStart(2, '0')}` : ''
  if (s.cadence === 1) return `Một lần · ${when(s.runAt)}`
  if (s.cadence === 2) return `Hằng ngày · ${time} (giờ VN)`
  return `Hằng tuần · ${DAYS[s.dayOfWeek ?? 0]} ${time} (giờ VN)`
}

export default function NewsMail({ onExpired }: { onExpired: () => void }): ReactNode {
  const [tab, setTab] = useState<'news' | 'mail'>('news')
  const [notice, setNotice] = useState<{ kind: 'ok' | 'fail'; text: string } | null>(null)

  const say = useCallback((kind: 'ok' | 'fail', text: string) => {
    setNotice({ kind, text })
    window.setTimeout(() => setNotice(null), 6000)
  }, [])

  return (
    <div className="nm">
      <header className="nm-head">
        <div>
          <h1>Tin tức &amp; Thư</h1>
          <p>Soạn và gửi tin tức ở sảnh và thư cho người chơi. Hệ thống thực hiện trong vài giây; trạng thái hiện bên dưới.</p>
        </div>
      </header>

      <div className="nm-tabs" role="tablist">
        <button role="tab" aria-selected={tab === 'news'} className={`nm-tab${tab === 'news' ? ' active' : ''}`} onClick={() => setTab('news')}>
          <Icon name="bell" /> Tin tức
        </button>
        <button role="tab" aria-selected={tab === 'mail'} className={`nm-tab${tab === 'mail' ? ' active' : ''}`} onClick={() => setTab('mail')}>
          <Icon name="pencil" /> Thư
        </button>
      </div>

      {notice ? <div className={`nm-notice ${notice.kind}`}>{notice.text}</div> : null}

      {tab === 'news' ? <NewsTab onExpired={onExpired} say={say} /> : <MailTab onExpired={onExpired} say={say} />}
    </div>
  )
}

type Say = (kind: 'ok' | 'fail', text: string) => void

// Submits an order, then polls it until the worker answers (status 2 done / 3 refused) — up to ~15s.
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
      if (order && order.status !== 1) {
        return order
      }

      await sleep(500)
    }

    return null // still processing — the list will show it when it finishes.
  }, [onExpired])
}

// ---------------------------------------------------------------------------------------------------
// News
// ---------------------------------------------------------------------------------------------------

function NewsTab({ onExpired, say }: { onExpired: () => void; say: Say }): ReactNode {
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

  async function submit(): Promise<void> {
    setBusy(true)
    try {
      const requestId = crypto.randomUUID()
      if (!schedule) {
        const order = await poll(() => api.publishNews(requestId, trimTitle, trimContent, trimUrl || null))
        handleOrder(order, 'Đã đăng tin.')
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
      await refresh()
    }
  }

  function handleOrder(order: NewsPostOrder | 'conflict' | 'error' | null, done: string): void {
    if (order === 'conflict' || order === 'error') {
      say('fail', errorText(order === 'conflict' ? 'conflict' : 'error'))
      return
    }
    if (order === null) {
      say('ok', 'Đã gửi, đang xử lý…')
    } else if (order.status === 2) {
      say('ok', done)
      reset()
    } else {
      say('fail', order.note ?? 'Lệnh bị từ chối.')
    }
  }

  async function retract(news: NewsInView): Promise<void> {
    setBusy(true)
    try {
      const order = await poll(() => api.retractNews(crypto.randomUUID(), news.id))
      handleOrderQuiet(order, 'Đã thu hồi tin.')
    } finally {
      setBusy(false)
      await refresh()
    }
  }

  function handleOrderQuiet(order: NewsPostOrder | 'conflict' | 'error' | null, done: string): void {
    if (order === 'conflict' || order === 'error') say('fail', errorText(order === 'conflict' ? 'conflict' : 'error'))
    else say('ok', done)
  }

  async function cancel(s: NewsSchedule): Promise<void> {
    const r = await api.cancelNewsSchedule(s.id)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      say('fail', errorText(r.error))
    } else {
      say('ok', 'Đã huỷ lịch.')
    }
    await refresh()
  }

  return (
    <div className="nm-grid">
      <section className="nm-card nm-compose">
        <h2>Soạn tin</h2>
        <label className="nm-field">
          <span>Tiêu đề</span>
          <input value={title} maxLength={MAX_TITLE} onChange={(e) => setTitle(e.target.value)} placeholder="VD: GÓC CẢNH BÁO" />
          <small>{trimTitle.length}/{MAX_TITLE}</small>
        </label>
        <label className="nm-field">
          <span>Nội dung</span>
          <textarea value={content} maxLength={MAX_CONTENT} rows={5} onChange={(e) => setContent(e.target.value)} placeholder="Nội dung tin tức…" />
          <small>{trimContent.length}/{MAX_CONTENT}</small>
        </label>
        <label className="nm-field">
          <span>Liên kết (tuỳ chọn)</span>
          <input value={url} maxLength={MAX_URL} onChange={(e) => setUrl(e.target.value)} placeholder="https://…" />
        </label>

        <label className="nm-check">
          <input type="checkbox" checked={schedule} onChange={(e) => setSchedule(e.target.checked)} /> Hẹn giờ / lặp lại
        </label>

        {schedule ? (
          <div className="nm-schedule">
            <div className="nm-seg">
              {([[1, 'Một lần'], [2, 'Hằng ngày'], [3, 'Hằng tuần']] as const).map(([c, lbl]) => (
                <button key={c} className={cadence === c ? 'active' : ''} onClick={() => setCadence(c)}>{lbl}</button>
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
                  <span>Giờ (VN)</span>
                  <input type="time" value={time} onChange={(e) => setTime(e.target.value)} />
                </label>
              </div>
            )}
            <label className="nm-field">
              <span>Ân hạn lỡ giờ (phút)</span>
              <input type="number" min={1} max={1440} value={grace} onChange={(e) => setGrace(Number(e.target.value))} />
              <small>Nếu server nghỉ đúng giờ hẹn: chỉ đăng lần gần nhất trong ân hạn này, không đăng dồn.</small>
            </label>
          </div>
        ) : null}

        <button className="nm-primary" disabled={!canSend} onClick={() => void submit()}>
          {busy ? 'Đang gửi…' : schedule ? 'Tạo lịch' : 'Đăng ngay'}
        </button>
      </section>

      <section className="nm-card">
        <h2>Đang hiển thị ({inView.length}/20)</h2>
        <p className="nm-hint">Popup tin của người chơi hiện 20 tin mới nhất. Tin admin luôn được giữ; tin tự động (thật/ảo) tự thu hồi, dùng chung 20 ô này.</p>
        <ul className="nm-list">
          {inView.length === 0 ? <li className="nm-empty">Chưa có tin nào đang hiển thị.</li> : null}
          {inView.map((n) => (
            <li key={n.id} className="nm-news">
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
        <h2>Lịch đăng tin</h2>
        <ul className="nm-list">
          {schedules.length === 0 ? <li className="nm-empty">Chưa có lịch nào.</li> : null}
          {schedules.map((s) => (
            <li key={s.id} className="nm-news">
              <div>
                <strong>{s.title}</strong>
                <span className="nm-meta">{cadenceText(s)}{!s.active ? ' · đã huỷ' : ''}{s.lastFire?.outcome === 2 ? ' · lần gần nhất bỏ qua (lỡ giờ)' : ''}</span>
              </div>
              {s.active ? <button className="nm-ghost" onClick={() => void cancel(s)}>Huỷ lịch</button> : null}
            </li>
          ))}
        </ul>
      </section>

      <AutoNewsCard onExpired={onExpired} say={say} />

      <section className="nm-card nm-wide">
        <h2>Lệnh gần đây</h2>
        <OrderTable orders={orders} />
      </section>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------
// Automatic news settings
// ---------------------------------------------------------------------------------------------------

function AutoNewsCard({ onExpired, say }: { onExpired: () => void; say: Say }): ReactNode {
  const [settings, setSettings] = useState<api.AutoNewsSettings | null>(null)
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    api.getAutoNewsSettings().then((r) => {
      if (r.ok) setSettings(r.value)
      else if (r.status === 401) onExpired()
    })
  }, [onExpired])

  if (!settings) {
    return (
      <section className="nm-card">
        <h2>Tin tự động</h2>
        <p className="nm-empty">Đang tải…</p>
      </section>
    )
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
      say('fail', 'Lưu không được. Kiểm tra lại giá trị.')
    } else {
      say('ok', 'Đã lưu cài đặt tin tự động.')
    }
  }

  return (
    <section className="nm-card">
      <h2>Tin tự động</h2>
      <p className="nm-hint">Tin nổ hũ và bảng vàng do hệ thống tự đăng. Tin tự động tự thu hồi sau số giờ bên dưới; tin admin luôn được giữ trong 20 ô.</p>

      <label className="nm-check">
        <input type="checkbox" checked={s.jackpotNewsOn} onChange={(e) => patch({ jackpotNewsOn: e.target.checked })} /> Bật tin nổ hũ
      </label>
      <div className="nm-row">
        <label className="nm-field">
          <span>Ngưỡng nổ hũ (xu)</span>
          <input type="number" min={1} value={s.jackpotThreshold} onChange={(e) => patch({ jackpotThreshold: Number(e.target.value) })} />
          <small>≈ {(s.jackpotThreshold / 1_000_000).toLocaleString('vi-VN')} triệu</small>
        </label>
        <label className="nm-field">
          <span>Tối đa mỗi giờ</span>
          <input type="number" min={0} max={60} value={s.jackpotPerHour} onChange={(e) => patch({ jackpotPerHour: Number(e.target.value) })} />
        </label>
      </div>

      <label className="nm-check">
        <input type="checkbox" checked={s.goldenBoardOn} onChange={(e) => patch({ goldenBoardOn: e.target.checked })} /> Bật bảng vàng mỗi ngày
      </label>

      <label className="nm-field">
        <span>Tin tự động tự thu hồi sau (giờ)</span>
        <input type="number" min={1} max={168} value={s.autoRetractHours} onChange={(e) => patch({ autoRetractHours: Number(e.target.value) })} />
      </label>

      <button className="nm-primary" disabled={saving} onClick={() => void save()}>{saving ? 'Đang lưu…' : 'Lưu cài đặt'}</button>
      {s.updatedBy ? <p className="nm-hint">Sửa lần cuối: {when(s.updatedAt)} · {s.updatedBy}</p> : null}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------
// Mail
// ---------------------------------------------------------------------------------------------------

function MailTab({ onExpired, say }: { onExpired: () => void; say: Say }): ReactNode {
  const [title, setTitle] = useState('')
  const [content, setContent] = useState('')
  const [audience, setAudience] = useState<1 | 2>(1)
  const [names, setNames] = useState('')
  const [busy, setBusy] = useState(false)
  const [orders, setOrders] = useState<NewsPostOrder[]>([])
  const poll = usePoll(onExpired)

  const refresh = useCallback(async () => {
    const o = await api.listNewsOrders({ limit: 30 })
    if (o.ok) setOrders(o.value.filter((x) => x.kind === 3))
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

  async function submit(): Promise<void> {
    setBusy(true)
    try {
      const requestId = crypto.randomUUID()
      const order = await poll(() => api.sendMail(requestId, trimTitle, trimContent, audience, audience === 1 ? usernames : null))
      if (order === 'conflict' || order === 'error') {
        say('fail', errorText(order === 'conflict' ? 'conflict' : 'error'))
      } else if (order === null) {
        say('ok', 'Đã gửi, đang gửi tới người nhận…')
        setTitle('')
        setContent('')
        setNames('')
      } else {
        const missing = order.notFound && order.notFound.length > 0 ? ` (${order.notFound.length} tên không tồn tại)` : ''
        say('ok', `Đã gửi ${order.sentCount} thư${missing}.`)
        setTitle('')
        setContent('')
        setNames('')
      }
    } finally {
      setBusy(false)
      await refresh()
    }
  }

  return (
    <div className="nm-grid">
      <section className="nm-card nm-compose">
        <h2>Soạn thư</h2>
        <p className="nm-hint">Thư gửi từ “Hệ thống”, chữ thuần. Gửi tới người thật và tài khoản thử — không gửi cho bot hay tên đám đông.</p>
        <label className="nm-field">
          <span>Tiêu đề</span>
          <input value={title} maxLength={MAX_TITLE} onChange={(e) => setTitle(e.target.value)} placeholder="VD: Thông báo bảo trì" />
          <small>{trimTitle.length}/{MAX_TITLE}</small>
        </label>
        <label className="nm-field">
          <span>Nội dung</span>
          <textarea value={content} maxLength={MAX_CONTENT} rows={6} onChange={(e) => setContent(e.target.value)} placeholder="Nội dung thư…" />
          <small>{trimContent.length}/{MAX_CONTENT}</small>
        </label>

        <div className="nm-seg">
          <button className={audience === 1 ? 'active' : ''} onClick={() => setAudience(1)}>Một người / danh sách</button>
          <button className={audience === 2 ? 'active' : ''} onClick={() => setAudience(2)}>Tất cả người chơi</button>
        </div>

        {audience === 1 ? (
          <label className="nm-field">
            <span>Tên đăng nhập (cách nhau bằng dấu phẩy, khoảng trắng hoặc xuống dòng)</span>
            <textarea value={names} rows={3} onChange={(e) => setNames(e.target.value)} placeholder="user1, user2, …" />
            <small>{usernames.length} tên</small>
          </label>
        ) : (
          <p className="nm-warn">Gửi tới <strong>mọi người chơi thật và tài khoản thử</strong>. Mỗi người nhận đúng một thư.</p>
        )}

        <button className="nm-primary" disabled={!canSend} onClick={() => void submit()}>{busy ? 'Đang gửi…' : 'Gửi thư'}</button>
      </section>

      <section className="nm-card nm-wide">
        <h2>Thư đã gửi</h2>
        <OrderTable orders={orders} />
      </section>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------
// Shared: the orders table
// ---------------------------------------------------------------------------------------------------

function kindText(o: NewsPostOrder): string {
  if (o.kind === 1) return 'Đăng tin'
  if (o.kind === 2) return 'Thu hồi tin'
  return o.audience === 2 ? 'Thư · tất cả' : `Thư · ${o.usernames?.length ?? 0} tên`
}

// The admin-only badge on the preview: an admin item, an automatic real jackpot item, or an automatic virtual one (V482).
function sourceTag(source: number): ReactNode {
  if (source === 2) return <span className="nm-badge virtual">Tự động · ảo</span>
  if (source === 1) return <span className="nm-badge real">Tự động · thật</span>
  return <span className="nm-badge admin">Admin</span>
}

function statusBadge(o: NewsPostOrder): ReactNode {
  if (o.status === 1) return <span className="nm-badge wait">Đang xử lý</span>
  if (o.status === 3) return <span className="nm-badge fail">Từ chối</span>
  return <span className="nm-badge ok">Xong</span>
}

function OrderTable({ orders }: { orders: NewsPostOrder[] }): ReactNode {
  if (orders.length === 0) {
    return <p className="nm-empty">Chưa có lệnh nào.</p>
  }

  return (
    <table className="nm-table">
      <thead>
        <tr><th>Loại</th><th>Tiêu đề</th><th>Kết quả</th><th>Trạng thái</th><th>Lúc</th></tr>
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
          </tr>
        ))}
      </tbody>
    </table>
  )
}
