import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { ago, decimal, when } from './Maintenance'
import './maintenanceschedule.css'

// Hệ thống › Lịch bảo trì (B10, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23, V561; the owner approved the light version on 2026-12-12): a window
// closes ONE game (the worker closes its switch at the start — no new round, a round in play finishes — and opens it again at the end,
// unless someone changed it by hand meanwhile) or THE WHOLE SITE (from its start the sign-in refuses and the worker ends, every 15 s, the
// logins of every real person not on the pass list; bots and crowd names are never touched). The lobby ticker tells a window two hours
// ahead. Every write asks a TOTP code (B6). Times are typed and shown in Vietnam's time, whatever the browser's zone. Classes all
// mw-prefixed: the SPA's CSS is global. Motion is CSS only (CSP), and stops when the machine asks for less.
const POLL_MS = 15000
// A cancel or a removal from the pass list asks a second click within this.
const ARMED_MS = 6000
// Vietnam has one offset all year: a typed wall time is read in it, not in the browser's zone.
const VN_OFFSET_MS = 7 * 3600 * 1000

type Tone = 'ok' | 'muted' | 'busy' | 'bad' | 'warn' | 'info'

const STATES: Record<api.MaintenanceWindowState, { words: string; tone: Tone }> = {
  scheduled: { words: 'Sắp tới', tone: 'info' },
  running: { words: 'Đang diễn ra', tone: 'warn' },
  ending: { words: 'Đang kết thúc', tone: 'busy' },
  ended: { words: 'Đã xong', tone: 'ok' },
  missed: { words: 'Bị lỡ', tone: 'bad' },
  cancelled: { words: 'Đã huỷ', tone: 'muted' },
}

const ERRORS: Record<string, string> = {
  bad_request: 'Thiếu hay sai thông tin, kiểm tra lại các ô.',
  bad_note: 'Ghi chú tối đa 200 ký tự.',
  starts_past: 'Giờ bắt đầu phải sau bây giờ.',
  bad_period: 'Giờ kết thúc phải sau giờ bắt đầu, dài tối đa 7 ngày.',
  no_game: 'Game này không có công tắc đóng mở.',
  request_conflict: 'Mã yêu cầu đã dùng cho một lịch khác. Tải lại trang rồi bấm lại.',
  window_not_found: 'Không có lịch này.',
  player_not_found: 'Không có người chơi thật nào tên này (bot và tên đám đông không thêm được).',
  forbidden: 'Chỉ superadmin được sửa lịch bảo trì.',
  csrf: 'Phiên làm việc đã đổi, tải lại trang rồi thử lại.',
  [api.STEP_UP_REQUIRED]: api.STEP_UP_WORDS,
}

const live = (w: api.MaintenanceWindowLine): boolean => w.state === 'scheduled' || w.state === 'running' || w.state === 'ending'

// "YYYY-MM-DDTHH:mm" of an instant in Vietnam's time (an input's value).
function wall(instant: number): string {
  return new Date(instant + VN_OFFSET_MS).toISOString().slice(0, 16)
}

// The instant of a wall time typed in Vietnam's time; null when it is not one.
function instantOf(value: string): number | null {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(value)) return null
  const at = Date.parse(`${value}:00+07:00`)
  return Number.isNaN(at) ? null : at
}

function span(w: api.MaintenanceWindowLine): string {
  const minutes = Math.round((new Date(w.endsAt).getTime() - new Date(w.startsAt).getTime()) / 60000)
  return minutes < 120 ? `${minutes} phút` : `${decimal(minutes / 60, 1)} giờ`
}

function Pill({ tone, children }: { tone: Tone; children: ReactNode }) {
  return (
    <span className={`mw-pill ${tone}`}>
      <span className="mw-dot" aria-hidden="true" />
      {children}
    </span>
  )
}

// What the worker did, or will do, for a window — in a line.
function progress(w: api.MaintenanceWindowLine, games: Map<number, boolean>): string {
  const site = w.gameId === null
  const open = w.gameId === null ? undefined : games.get(w.gameId)
  switch (w.state) {
    case 'scheduled':
      return site
        ? 'Tới giờ: không ai ngoài danh sách được đăng nhập, phiên của họ bị thu hồi.'
        : 'Tới giờ: worker đóng game (ván đang chơi chơi nốt), hết giờ tự mở lại.'
    case 'running':
      if (!w.beganAt) return `Worker chưa nhận lịch (nhận trong vòng ${decimal(15)} giây).`
      if (site) return 'Đang chặn đăng nhập và thu hồi phiên người ngoài danh sách.'
      return w.closedSwitch ? 'Worker đã đóng game.' : 'Game đã đóng sẵn từ trước: hết lịch sẽ KHÔNG tự mở lại.'
    case 'ending':
      return site ? 'Đã thôi chặn đăng nhập; worker ghi kết thúc ở lượt kế.' : 'Worker mở lại game ở lượt kế (nếu chính lịch đã đóng).'
    case 'ended':
      if (site) return 'Đã kết thúc.'
      return `${w.closedSwitch ? 'Lịch đã đóng game.' : 'Game đã đóng sẵn, lịch không đụng.'} Game hiện ${open ? 'đang mở' : 'đang đóng'}.`
    case 'missed':
      return 'Hết giờ mà worker không chạy: lịch không được thực hiện.'
    case 'cancelled':
      return 'Huỷ trước giờ bắt đầu: không làm gì.'
  }
}

function WindowRow({
  w, games, armed, busy, onCancel,
}: {
  w: api.MaintenanceWindowLine
  games: Map<number, boolean>
  armed: string | null
  busy: string | null
  onCancel: (w: api.MaintenanceWindowLine) => void
}) {
  const key = `cancel:${w.id}`
  const cancellable = w.state === 'scheduled' || w.state === 'running'
  return (
    <li className={`mw-window ${STATES[w.state].tone}${w.gameId === null ? ' site' : ''}`} data-window={w.id} data-state={w.state}>
      <div className="mw-window-head">
        <span className="mw-target">{w.target}</span>
        <Pill tone={STATES[w.state].tone}>{STATES[w.state].words}</Pill>
      </div>
      <div className="mw-times">
        <b>{when(w.startsAt)}</b> → <b>{when(w.endsAt)}</b> <span className="mw-dim">({span(w)})</span>
      </div>
      {w.note && <p className="mw-note-line">“{w.note}”</p>}
      <p className="mw-dim">{progress(w, games)}</p>
      <p className="mw-dim">
        #{w.id} · đặt bởi <span className="mw-mono">{w.createdBy}</span> lúc {when(w.createdAt)}
        {w.cancelledAt && (
          <>
            {' '}
            · huỷ bởi <span className="mw-mono">{w.cancelledBy}</span> lúc {when(w.cancelledAt)}
          </>
        )}
      </p>
      {cancellable && (
        <div className="mw-actions">
          <button type="button" className={`btn${armed === key ? ' mw-armed' : ''}`} disabled={busy !== null} onClick={() => onCancel(w)}>
            {busy === key ? 'Đang gửi…' : armed === key ? (w.state === 'running' ? 'Bấm lần nữa để kết thúc ngay' : 'Bấm lần nữa để huỷ') : w.state === 'running' ? 'Kết thúc ngay' : 'Huỷ lịch'}
          </button>
        </div>
      )}
    </li>
  )
}

export default function MaintenanceSchedulePage({ onExpired }: { onExpired: () => void }) {
  const [view, setView] = useState<api.MaintenanceScheduleView | null>(null)
  const [loadError, setLoadError] = useState('')
  const [busy, setBusy] = useState<string | null>(null)
  const [armed, setArmed] = useState<string | null>(null)
  const [note, setNote] = useState<{ tone: 'ok' | 'bad'; text: string } | null>(null)
  const [target, setTarget] = useState('site')
  const [starts, setStarts] = useState('')
  const [ends, setEnds] = useState('')
  const [why, setWhy] = useState('')
  const [username, setUsername] = useState('')
  const [passNote, setPassNote] = useState('')
  // One request id per window being made: kept while the click is sent again (a code asked, the network lost), dropped once answered.
  const pending = useRef<string | null>(null)

  const load = useCallback(async () => {
    const res = await api.getMaintenanceSchedule()
    if (res.ok) {
      setView(res.value)
      setLoadError('')
    } else if (res.status === 401) {
      onExpired()
    } else {
      setLoadError('Không đọc được lịch bảo trì.')
    }
  }, [onExpired])

  useEffect(() => {
    void load()
    const timer = window.setInterval(() => void load(), POLL_MS)
    return () => window.clearInterval(timer)
  }, [load])

  useEffect(() => {
    if (armed === null) return
    const timer = window.setTimeout(() => setArmed(null), ARMED_MS)
    return () => window.clearTimeout(timer)
  }, [armed])

  // The form starts at the next full hour, for an hour, in Vietnam's time.
  useEffect(() => {
    if (view === null || starts !== '') return
    const now = new Date(view.now).getTime()
    const next = Math.ceil((now + 60000) / 3600000) * 3600000
    setStarts(wall(next))
    setEnds(wall(next + 3600000))
  }, [view, starts])

  const games = useMemo(() => new Map((view?.games ?? []).map((g) => [g.gameId, g.open])), [view])

  function failed(res: { error: string; status: number; overlapping?: number | null }): void {
    if (res.status === 401) {
      onExpired()
      return
    }
    setNote({
      tone: 'bad',
      text: res.error === 'overlaps'
        ? `Trùng giờ với lịch ${res.overlapping ? `#${res.overlapping}` : 'khác'} của cùng mục tiêu (toàn hệ thống, hay cùng game).`
        : ERRORS[res.error] ?? 'Không gửi được, vui lòng thử lại.',
    })
  }

  async function create() {
    if (!view) return
    const from = instantOf(starts)
    const to = instantOf(ends)
    const now = new Date(view.now).getTime()
    if (from === null || to === null) {
      setNote({ tone: 'bad', text: 'Chọn đủ giờ bắt đầu và giờ kết thúc.' })
      return
    }
    if (from <= now) {
      setNote({ tone: 'bad', text: ERRORS.starts_past })
      return
    }
    if (to <= from || to - from > view.limits.mostDays * 86400000) {
      setNote({ tone: 'bad', text: ERRORS.bad_period })
      return
    }
    setBusy('create')
    setNote(null)
    const requestId = (pending.current ??= crypto.randomUUID())
    const text = why.trim()
    const res = await api.createMaintenanceWindow({
      requestId,
      gameId: target === 'site' ? null : Number(target),
      startsAt: new Date(from).toISOString(),
      endsAt: new Date(to).toISOString(),
      note: text === '' ? null : text,
    })
    setBusy(null)
    if (!res.ok) {
      // A code not given: nothing was written, the same click may go again with the same id.
      if (res.error !== api.STEP_UP_REQUIRED) pending.current = null
      failed(res)
      return
    }
    pending.current = null
    setWhy('')
    const w = res.value.window
    setNote({
      tone: 'ok',
      text: res.value.replayed
        ? `Lịch #${w.id} đã được nhận từ trước.`
        : `Đã đặt lịch #${w.id}: ${w.target}, ${when(w.startsAt)} → ${when(w.endsAt)}. Chữ chạy sảnh báo trước ${decimal(view.limits.noticeLeadHours)} giờ.`,
    })
    await load()
  }

  async function cancel(w: api.MaintenanceWindowLine) {
    const key = `cancel:${w.id}`
    if (armed !== key) {
      setArmed(key)
      return
    }
    setArmed(null)
    setBusy(key)
    setNote(null)
    const res = await api.cancelMaintenanceWindow(w.id)
    setBusy(null)
    if (!res.ok) {
      failed(res)
      return
    }
    setNote({
      tone: 'ok',
      text: res.value.outcome === 'cancelled'
        ? w.state === 'running'
          ? `Đã kết thúc lịch #${w.id}: ${w.gameId === null ? 'đăng nhập mở lại ngay' : 'worker mở lại game trong vài giây (nếu chính lịch đã đóng)'}.`
          : `Đã huỷ lịch #${w.id}.`
        : res.value.outcome === 'already_cancelled'
          ? `Lịch #${w.id} đã huỷ từ trước.`
          : `Lịch #${w.id} đã hết giờ từ trước.`,
    })
    await load()
  }

  async function addPass(name: string, text: string) {
    setBusy(`add:${name}`)
    setNote(null)
    const res = await api.addMaintenancePass(name, text === '' ? null : text)
    setBusy(null)
    if (!res.ok) {
      failed(res)
      return
    }
    setUsername('')
    setPassNote('')
    setNote({ tone: 'ok', text: res.value.outcome === 'added' ? `Đã thêm ${name} vào danh sách được vào.` : `${name} đã có trong danh sách.` })
    await load()
  }

  async function removePass(p: api.MaintenancePassLine) {
    const key = `remove:${p.playerId}`
    if (armed !== key) {
      setArmed(key)
      return
    }
    setArmed(null)
    setBusy(key)
    setNote(null)
    const res = await api.removeMaintenancePass(p.playerId)
    setBusy(null)
    if (!res.ok) {
      failed(res)
      return
    }
    setNote({ tone: 'ok', text: res.value.outcome === 'removed' ? `Đã bỏ ${p.username} khỏi danh sách.` : `${p.username} không còn trong danh sách.` })
    await load()
  }

  if (!view) {
    return (
      <div className="mw">
        <section className="mw-card">{loadError ? <p className="mw-error">{loadError}</p> : <p className="mw-dim">Đang đọc…</p>}</section>
      </div>
    )
  }

  const current = view.windows.filter(live).sort((a, b) => a.startsAt.localeCompare(b.startsAt))
  const past = view.windows.filter((w) => !live(w))
  const siteRunning = current.some((w) => w.gameId === null && w.state === 'running')

  return (
    <div className="mw">
      <section className="mw-card mw-hero">
        <div className="mw-ptitle">
          <div>
            <span className="mw-kicker">Hệ thống</span>
            <h2>Lịch bảo trì</h2>
          </div>
          <span className="mw-dim">Đồng hồ máy chủ: {when(view.now)} (giờ Việt Nam)</span>
        </div>
        <p className="mw-dim">
          Lịch <b>một game</b>: tới giờ worker đóng game (không mở ván mới, ván đang chơi chơi nốt), hết giờ tự mở lại — trừ khi có người
          đổi công tắc bằng tay trong lúc đó. Lịch <b>toàn hệ thống</b>: tới giờ, ai không có trong danh sách bên dưới thì không đăng nhập được
          và bị thu hồi phiên (mỗi {decimal(view.limits.periodSeconds)} giây); bot và tên đám đông không bị đụng. Chữ chạy sảnh báo trước{' '}
          {decimal(view.limits.noticeLeadHours)} giờ. Mọi thao tác hỏi lại mã TOTP.
        </p>
        {siteRunning && <p className="mw-alert">Đang bảo trì toàn hệ thống: chỉ những người trong danh sách được vào.</p>}
        {loadError && <p className="mw-error">{loadError} Đang hiện lần đọc trước.</p>}
        {note && <p className={`mw-note ${note.tone}`}>{note.text}</p>}
      </section>

      <div className="mw-grid">
        <section className="mw-card">
          <div className="mw-ptitle">
            <h3>Đang diễn ra và sắp tới</h3>
            <span className="mw-dim">{current.length} lịch</span>
          </div>
          {current.length === 0 ? (
            <p className="mw-dim">Không có lịch nào.</p>
          ) : (
            <ul className="mw-windows">
              {current.map((w) => (
                <WindowRow key={w.id} w={w} games={games} armed={armed} busy={busy} onCancel={(x) => void cancel(x)} />
              ))}
            </ul>
          )}
        </section>

        <section className="mw-card mw-form">
          <div className="mw-ptitle">
            <h3>Đặt lịch mới</h3>
          </div>
          <label className="field">
            <span>Bảo trì cái gì</span>
            <select className="input" value={target} onChange={(e) => setTarget(e.target.value)}>
              <option value="site">Toàn hệ thống (chặn đăng nhập)</option>
              {view.games.map((g) => (
                <option key={g.gameId} value={String(g.gameId)}>
                  {g.name} (#{g.gameId}){g.open ? '' : ' — đang đóng'}
                </option>
              ))}
            </select>
          </label>
          <div className="mw-pair">
            <label className="field">
              <span>Bắt đầu (giờ Việt Nam)</span>
              <input className="input" type="datetime-local" value={starts} onChange={(e) => setStarts(e.target.value)} />
            </label>
            <label className="field">
              <span>Kết thúc (giờ Việt Nam)</span>
              <input className="input" type="datetime-local" value={ends} onChange={(e) => setEnds(e.target.value)} />
            </label>
          </div>
          <label className="field">
            <span>Ghi chú (tuỳ chọn, chỉ admin thấy)</span>
            <input className="input" maxLength={view.limits.mostNote} value={why} onChange={(e) => setWhy(e.target.value)} placeholder="Vì sao bảo trì" />
          </label>
          {target === 'site' && (
            <p className="mw-warn">
              Lịch toàn hệ thống thu hồi phiên của <b>{view.othersCount.toLocaleString('vi-VN')}</b> người thật không có trong danh sách
              được vào.
            </p>
          )}
          <div className="mw-actions">
            <button type="button" className="btn primary" disabled={busy !== null} onClick={() => void create()}>
              {busy === 'create' ? 'Đang gửi…' : 'Đặt lịch'}
            </button>
          </div>
        </section>
      </div>

      <section className="mw-card">
        <div className="mw-ptitle">
          <h3>Được vào khi bảo trì toàn hệ thống</h3>
          <span className="mw-dim">{view.passes.length} người</span>
        </div>
        {view.passes.length === 0 ? (
          <p className="mw-dim">Danh sách trống: lịch toàn hệ thống sẽ chặn mọi người thật, kể cả tài khoản của bạn.</p>
        ) : (
          <div className="mw-table-wrap">
            <table className="mw-table">
              <thead>
                <tr>
                  <th>Tài khoản</th>
                  <th>Tên hiển thị</th>
                  <th>Thêm bởi</th>
                  <th>Lúc</th>
                  <th>Ghi chú</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {view.passes.map((p) => {
                  const key = `remove:${p.playerId}`
                  return (
                    <tr key={p.playerId} data-pass={p.playerId}>
                      <td className="mw-mono">
                        {p.username}
                        {p.testAccount && <span className="mw-tag">TK thử</span>}
                      </td>
                      <td>{p.displayName}</td>
                      <td className="mw-mono">{p.addedBy}</td>
                      <td>{ago(p.addedAt, view.now)}</td>
                      <td className="mw-dim">{p.note ?? '—'}</td>
                      <td>
                        <button type="button" className={`btn${armed === key ? ' mw-armed' : ''}`} disabled={busy !== null} onClick={() => void removePass(p)}>
                          {busy === key ? 'Đang gửi…' : armed === key ? 'Bấm lần nữa để bỏ' : 'Bỏ'}
                        </button>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
        <div className="mw-add">
          <label className="field">
            <span>Thêm theo tên đăng nhập</span>
            <input className="input" maxLength={64} value={username} onChange={(e) => setUsername(e.target.value)} placeholder="vd. leadqa01" />
          </label>
          <label className="field">
            <span>Ghi chú (tuỳ chọn)</span>
            <input className="input" maxLength={view.limits.mostNote} value={passNote} onChange={(e) => setPassNote(e.target.value)} />
          </label>
          <button
            type="button"
            className="btn primary"
            disabled={busy !== null || username.trim() === ''}
            onClick={() => void addPass(username.trim(), passNote.trim())}
          >
            {busy === `add:${username.trim()}` ? 'Đang gửi…' : 'Thêm'}
          </button>
        </div>
        <p className="mw-dim">
          <b>{view.othersCount.toLocaleString('vi-VN')}</b> người thật KHÔNG có trong danh sách (lúc bảo trì toàn hệ thống không vào được)
          {view.othersCount > view.others.length ? `, đây là ${view.others.length} người đầu` : ''}:
        </p>
        <div className="mw-chips">
          {view.others.map((o) => (
            <span key={o.playerId} className="mw-chip" data-other={o.playerId}>
              <span className="mw-mono">{o.username}</span>
              {o.testAccount && <span className="mw-tag">TK thử</span>}
              <button type="button" className="mw-chip-add" disabled={busy !== null} onClick={() => void addPass(o.username, '')} title="Thêm vào danh sách">
                +
              </button>
            </span>
          ))}
        </div>
      </section>

      <section className="mw-card">
        <div className="mw-ptitle">
          <h3>Lịch đã qua (30 ngày)</h3>
          <span className="mw-dim">{past.length} lịch</span>
        </div>
        {past.length === 0 ? (
          <p className="mw-dim">Chưa có lịch nào.</p>
        ) : (
          <ul className="mw-windows past">
            {past.map((w) => (
              <WindowRow key={w.id} w={w} games={games} armed={armed} busy={busy} onCancel={(x) => void cancel(x)} />
            ))}
          </ul>
        )}
      </section>
    </div>
  )
}
