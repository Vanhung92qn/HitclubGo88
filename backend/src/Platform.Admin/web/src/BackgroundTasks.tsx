import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { TASK_NAMES, ago, decimal, when } from './Maintenance'
import './backgroundtasks.css'

// Hệ thống › Tác vụ nền (docs/THIET-KE-VONG-DOI-DU-LIEU.md §20, V560; the owner approved B7 on 2026-12-12): the two nightly tasks that
// delete data — the ledger's compaction (P7b, 04:30) and the data retention (05:15) — tried, run now and paused from here instead of a
// command typed on the VPS. Each button is an order: the worker claims it within seconds, runs it through the task's own door, and writes
// the admin's name on the run (the session's, never one typed by hand). A run now and a pause ask a TOTP code (B6); a dry run and a resume
// do not. The schedule and its pause are the worker's and the database's: the page shows what they say, it never holds its own. Classes
// all bt-prefixed: the SPA's CSS is global. Motion is CSS only (CSP), and stops when the machine asks for less.
const POLL_MS = 15000
// While an order is waiting or running, the page looks again sooner.
const FAST_POLL_MS = 2500
// A run now or a pause asks a second click within this.
const ARMED_MS = 6000

const TASKS: { task: api.BackgroundTaskName; what: string; keeps: string }[] = [
  {
    task: 'compaction',
    what: 'Gộp thống kê ngày đã qua, nén ván và giao dịch sổ cái cũ hơn 30 ngày (P7b). Đối soát chạy trước và sau mỗi lượt; sổ không sạch thì không nén.',
    keeps: 'Mỗi lượt ghi một dòng "lần thử nén" (trang Bảo trì).',
  },
  {
    task: 'retention',
    what: 'Xoá dữ liệu không đi tiền đã quá hạn giữ: chat, gương ván Dealer, nhật ký kết quả Lô Đề, số đo máy chủ.',
    keeps: 'Mỗi bảng ghi một dòng "lượt dọn" (trang Bảo trì).',
  },
]

const ACTIONS: Record<api.BackgroundActionName, string> = {
  'dry-run': 'Chạy thử',
  run: 'Chạy ngay',
  pause: 'Tạm dừng lịch',
  resume: 'Chạy tiếp lịch',
}

const STATUS: Record<api.BackgroundOrderStatus, { words: string; tone: Tone }> = {
  waiting: { words: 'Đang chờ worker', tone: 'busy' },
  running: { words: 'Đang chạy', tone: 'busy' },
  done: { words: 'Xong', tone: 'ok' },
  failed: { words: 'Hỏng', tone: 'bad' },
  expired: { words: 'Hết hạn', tone: 'muted' },
  lost: { words: 'Mất worker giữa chừng', tone: 'bad' },
  merged: { words: 'Gộp', tone: 'muted' },
  unchanged: { words: 'Không đổi', tone: 'muted' },
}

const ERRORS: Record<string, string> = {
  bad_request: 'Yêu cầu không hợp lệ, tải lại trang rồi thử lại.',
  bad_note: 'Ghi chú tối đa 200 ký tự.',
  task_not_found: 'Không có tác vụ này.',
  action_not_found: 'Không có lệnh này.',
  request_conflict: 'Mã yêu cầu đã dùng cho một lệnh khác. Tải lại trang rồi bấm lại.',
  forbidden: 'Chỉ superadmin được ra lệnh cho tác vụ nền.',
  csrf: 'Phiên làm việc đã đổi, tải lại trang rồi thử lại.',
  [api.STEP_UP_REQUIRED]: api.STEP_UP_WORDS,
}

// The retention tables, as the page Bảo trì names them.
const FAMILY_NAMES: Record<string, string> = {
  chat_message: 'Chat Tài Xỉu',
  live_round: 'Gương ván Dealer',
  lode_sheet_fetch: 'Nhật ký kết quả Lô Đề',
  host_sample: 'Số đo máy chủ',
}

type Tone = 'ok' | 'muted' | 'busy' | 'bad' | 'warn'

const open = (order: api.BackgroundOrderLine): boolean => order.status === 'waiting' || order.status === 'running'
const count = (n: number | undefined): string => (n ?? 0).toLocaleString('vi-VN')

// What a run came to, in a line: the task's own verdict, as the page Bảo trì words it.
function outcomeWords(order: api.BackgroundOrderLine): { words: string; tone: Tone } {
  const o = order.outcome
  if (order.status === 'failed') {
    return order.error?.startsWith('Stopped:')
      ? { words: 'Dừng giữa chừng: worker tắt (các lô đã xong vẫn giữ nguyên)', tone: 'bad' }
      : { words: `Hỏng: ${order.error ?? 'lỗi'} — xem log worker`, tone: 'bad' }
  }
  if (order.status === 'expired') return { words: 'Không được chạy trong thời hạn chờ: bấm lại nếu vẫn cần', tone: 'muted' }
  if (order.status === 'lost') return { words: 'Worker biến mất khi đang chạy: xem lần chạy của tác vụ và log worker', tone: 'bad' }
  if (order.status === 'merged') return { words: order.mergedInto ? `Gộp vào lệnh #${order.mergedInto} đang chờ` : 'Gộp vào lệnh đang chờ', tone: 'muted' }
  if (order.status === 'unchanged') {
    return { words: order.action === 'pause' ? 'Lịch đã tạm dừng từ trước' : 'Lịch vẫn đang chạy, không có gì để chạy tiếp', tone: 'muted' }
  }
  if (order.action === 'pause') return { words: 'Đã tạm dừng lịch: worker bỏ các lượt đêm tới khi chạy tiếp', tone: 'warn' }
  if (order.action === 'resume') return { words: 'Đã chạy tiếp lịch (lượt đã bỏ không chạy bù)', tone: 'ok' }
  if (!o) return { words: STATUS[order.status].words, tone: STATUS[order.status].tone }
  const dry = order.action === 'dry-run'
  if (order.task === 'compaction') {
    switch (o.verdict) {
      case 'planned':
        return {
          words: `Chạy thử: sẽ gộp ${count(o.days)} ngày, nén ${count(o.rounds)} ván, ${count(o.tables)} bàn, ${count(o.transactions)} giao dịch`,
          tone: 'muted',
        }
      case 'done':
        return o.run === null || o.run === undefined
          ? { words: `Xong: gộp ${count(o.days)} ngày, không có ván nào cần nén`, tone: 'ok' }
          : { words: `Xong: gộp ${count(o.days)} ngày, nén ${count(o.rounds)} ván, ${count(o.tables)} bàn, ${count(o.transactions)} giao dịch`, tone: 'ok' }
      case 'done_partly':
        return { words: `Xong một phần: ${o.why ?? 'một loại ván dừng'}`, tone: 'warn' }
      case 'done_not_clean':
        return { words: `Xong, nhưng sổ không sạch sau đó (${count(o.violationsAfter ?? 0)} vi phạm)`, tone: 'bad' }
      case 'refused':
        return o.refusal === 'lock_held'
          ? { words: 'Từ chối: lượt khác đang giữ khoá nén (lịch đêm hay lệnh khác)', tone: 'muted' }
          : { words: `Từ chối: sổ không sạch trước khi nén (${count(o.violationsBefore ?? 0)} vi phạm)`, tone: 'bad' }
      default:
        return { words: o.verdict, tone: 'muted' }
    }
  }
  switch (o.verdict) {
    case 'done':
      return { words: dry ? `Chạy thử: sẽ xoá ${count(o.rows)} dòng` : `Xong: xoá ${count(o.rows)} dòng`, tone: dry ? 'muted' : 'ok' }
    case 'busy':
      return { words: 'Bận: lượt dọn khác đang giữ khoá', tone: 'muted' }
    default:
      return { words: `Hỏng ở ${(o.families ?? []).filter((f) => f.failed).map((f) => FAMILY_NAMES[f.family] ?? f.family).join(', ') || 'một bảng'}`, tone: 'bad' }
  }
}

function Pill({ tone, children }: { tone: Tone; children: ReactNode }) {
  return (
    <span className={`bt-pill ${tone}`}>
      <span className="bt-dot" aria-hidden="true" />
      {children}
    </span>
  )
}

// The details of a run: the kinds of round it compacted (or would), or each table's rows.
function OutcomeDetails({ order }: { order: api.BackgroundOrderLine }) {
  const o = order.outcome
  if (!o) return null
  return (
    <div className="bt-details">
      {o.seconds !== undefined && <span className="bt-dim">Thời gian: {decimal(o.seconds, 1)} giây.</span>}
      {o.listDropped && <span className="bt-dim">Danh sách quá dài nên không giữ; xem log worker.</span>}
      {o.kinds && o.kinds.length > 0 && (
        <ul className="bt-list">
          {o.kinds.map((k) => (
            <li key={k.game} className={k.failed ? 'bad' : ''}>
              <span className="bt-mono">{k.game}</span> {count(k.rounds)} ván{k.failed ? ` — dừng: ${k.failed}` : ''}
            </li>
          ))}
        </ul>
      )}
      {o.families && o.families.length > 0 && (
        <ul className="bt-list">
          {o.families.map((f) => (
            <li key={f.family} className={f.failed ? 'bad' : ''}>
              {FAMILY_NAMES[f.family] ?? f.family}: {count(f.rows)} dòng{f.batches > 0 ? ` (${f.batches} lô)` : ''}
              {f.failed ? ` — hỏng: ${f.failed}` : ''}
            </li>
          ))}
        </ul>
      )}
      {o.why && order.task === 'compaction' && o.verdict !== 'done' && <span className="bt-dim">{o.why}</span>}
    </div>
  )
}

function Schedule({ line, now }: { line: api.BackgroundTaskLine; now: string }) {
  if (line.scheduleOn === null) {
    return <p className="bt-dim">Chưa worker nào báo lịch (worker chưa chạy bản có trang này).</p>
  }
  return (
    <p className="bt-dim">
      {line.scheduleOn ? (
        <>
          Lịch {line.scheduleAt} hằng ngày (giờ Việt Nam) · lượt kế <b>{when(line.nextRunAt)}</b>
        </>
      ) : (
        <>Lịch đêm đang tắt trong cấu hình worker{line.scheduleAt ? ` (giờ đặt ${line.scheduleAt})` : ''}.</>
      )}{' '}
      · worker báo {ago(line.saidAt, now)}
    </p>
  )
}

function LastDone({ task, view }: { task: api.BackgroundTaskName; view: api.BackgroundTasksView }) {
  if (task === 'compaction') {
    const last = view.attempts[0]
    if (!last) return <p className="bt-dim">Chưa có lần nén nào.</p>
    return (
      <p className="bt-dim">
        Lần gần nhất: <b>{last.dryRun ? 'chạy thử' : last.verdict}</b> lúc {when(last.endedAt)} · bởi <span className="bt-mono">{last.askedBy}</span>
      </p>
    )
  }
  if (view.passes.length === 0) return <p className="bt-dim">Chưa có lượt dọn nào.</p>
  return (
    <ul className="bt-list">
      {view.passes.map((p) => (
        <li key={p.family} className={p.failed ? 'bad' : ''}>
          {FAMILY_NAMES[p.family] ?? p.family}: {p.dryRun ? 'chạy thử, sẽ xoá' : 'xoá'} {count(p.rows)} dòng · {ago(p.startedAt, view.now)} ·{' '}
          <span className="bt-mono">{p.ranBy}</span>
          {p.failed ? ` — hỏng: ${p.failed}` : ''}
        </li>
      ))}
    </ul>
  )
}

export default function BackgroundTasksPage({ onExpired }: { onExpired: () => void }) {
  const [view, setView] = useState<api.BackgroundTasksView | null>(null)
  const [loadError, setLoadError] = useState('')
  const [busy, setBusy] = useState<string | null>(null)
  const [note, setNote] = useState<{ tone: 'ok' | 'bad'; text: string } | null>(null)
  const [notes, setNotes] = useState<Record<string, string>>({})
  const [armed, setArmed] = useState<string | null>(null)
  const [shown, setShown] = useState<number | null>(null)
  // One request id per click: kept while the click is sent again (a code asked, the network lost), dropped once answered.
  const pending = useRef<Record<string, string>>({})

  const load = useCallback(async () => {
    const res = await api.getBackgroundTasks()
    if (res.ok) {
      setView(res.value)
      setLoadError('')
    } else if (res.status === 401) {
      onExpired()
    } else {
      setLoadError('Không đọc được tác vụ nền.')
    }
  }, [onExpired])

  const fast = view !== null && view.orders.some(open)

  useEffect(() => {
    void load()
    const timer = window.setInterval(() => void load(), fast ? FAST_POLL_MS : POLL_MS)
    return () => window.clearInterval(timer)
  }, [load, fast])

  useEffect(() => {
    if (armed === null) return
    const timer = window.setTimeout(() => setArmed(null), ARMED_MS)
    return () => window.clearTimeout(timer)
  }, [armed])

  async function order(task: api.BackgroundTaskName, action: api.BackgroundActionName) {
    const key = `${task}:${action}`
    if ((action === 'run' || action === 'pause') && armed !== key) {
      setArmed(key)
      return
    }
    setArmed(null)
    setBusy(key)
    setNote(null)
    const requestId = (pending.current[key] ??= crypto.randomUUID())
    const text = (notes[task] ?? '').trim()
    const res = await api.orderBackground(task, action, requestId, text === '' ? null : text)
    setBusy(null)
    if (!res.ok) {
      if (res.status === 401) {
        onExpired()
        return
      }
      // A code not given: nothing was written, the same click may go again with the same id.
      if (res.error !== api.STEP_UP_REQUIRED) delete pending.current[key]
      setNote({ tone: 'bad', text: ERRORS[res.error] ?? 'Không gửi được lệnh, vui lòng thử lại.' })
      return
    }
    delete pending.current[key]
    setNotes((n) => ({ ...n, [task]: '' }))
    const sent = res.value.order
    setShown(sent.id)
    setNote({
      tone: 'ok',
      text: res.value.replayed
        ? `Lệnh #${sent.id} đã được nhận từ trước.`
        : sent.status === 'merged'
          ? `Đã có một lệnh "${ACTIONS[action]}" đang chờ: gộp vào lệnh #${sent.mergedInto}.`
          : action === 'pause' || action === 'resume'
            ? outcomeWords(sent).words + '.'
            : `Đã gửi lệnh #${sent.id}: worker nhận trong vài giây, kết quả hiện ở thẻ và danh sách bên dưới.`,
    })
    await load()
  }

  if (!view) {
    return (
      <div className="bt">
        <section className="bt-card">{loadError ? <p className="bt-error">{loadError}</p> : <p className="bt-dim">Đang đọc…</p>}</section>
      </div>
    )
  }

  return (
    <div className="bt">
      <section className="bt-card bt-hero">
        <div className="bt-ptitle">
          <div>
            <span className="bt-kicker">Hệ thống</span>
            <h2>Tác vụ nền</h2>
          </div>
          <span className="bt-dim">Đồng hồ máy chủ: {when(view.now)}</span>
        </div>
        <p className="bt-dim">
          Hai tác vụ đêm xoá dữ liệu. Mỗi nút là một lệnh: worker nhận trong vài giây, chạy đúng cửa của tác vụ (khoá riêng, mỗi lúc một lượt)
          và ghi tên bạn vào lần chạy. <b>Chạy thử</b> không đổi gì. <b>Chạy ngay</b> và <b>Tạm dừng lịch</b> hỏi lại mã TOTP. Tạm dừng chỉ
          dừng các lượt đêm, không cắt lượt đang chạy; <b>Chạy tiếp</b> không chạy bù lượt đã bỏ. Lệnh không được chạy trong{' '}
          {decimal(view.limits.waitLimitMinutes)} phút thì hết hạn; lịch sử giữ {decimal(view.limits.keptDays)} ngày.
        </p>
        {loadError && <p className="bt-error">{loadError} Đang hiện lần đọc trước.</p>}
        {note && <p className={`bt-note ${note.tone}`}>{note.text}</p>}
      </section>

      <div className="bt-grid">
        {TASKS.map(({ task, what, keeps }) => {
          const line = view.tasks.find((t) => t.task === task)
          if (!line) return null
          const running = view.orders.find((o) => o.task === task && o.status === 'running')
          const waiting = view.orders.filter((o) => o.task === task && o.status === 'waiting')
          const latest = view.orders.find((o) => o.task === task && (o.action === 'run' || o.action === 'dry-run'))
          const state: { words: string; tone: Tone } = line.lockHeld || running
            ? { words: 'Đang chạy', tone: 'busy' }
            : line.pausedAt
              ? { words: 'Lịch tạm dừng', tone: 'warn' }
              : line.scheduleOn === null
                ? { words: 'Chưa báo lịch', tone: 'muted' }
                : line.scheduleOn
                  ? { words: 'Lịch đang bật', tone: 'ok' }
                  : { words: 'Lịch tắt (cấu hình)', tone: 'muted' }
          return (
            <section key={task} className={`bt-card bt-task ${state.tone}`} data-task={task}>
              <div className="bt-ptitle">
                <h3>{TASK_NAMES[task]}</h3>
                <Pill tone={state.tone}>{state.words}</Pill>
              </div>
              <p className="bt-what">{what}</p>
              <Schedule line={line} now={view.now} />
              {line.pausedAt && (
                <p className="bt-paused">
                  Tạm dừng từ {when(line.pausedAt)} bởi <span className="bt-mono">{line.pausedBy ?? '—'}</span>
                  {line.pauseNote ? ` — "${line.pauseNote}"` : ''}
                </p>
              )}
              <LastDone task={task} view={view} />
              <p className="bt-dim">{keeps}</p>
              {(running || waiting.length > 0) && (
                <p className="bt-live">
                  {running ? `Lệnh #${running.id} (${ACTIONS[running.action]}) đang chạy từ ${ago(running.claimedAt, view.now)}` : ''}
                  {running && waiting.length > 0 ? ' · ' : ''}
                  {waiting.length > 0 ? `${waiting.length} lệnh đang chờ worker` : ''}
                </p>
              )}
              {latest && !open(latest) && (
                <p className={`bt-result ${outcomeWords(latest).tone}`}>
                  Lệnh #{latest.id} ({ACTIONS[latest.action]}, {latest.orderedBy}): {outcomeWords(latest).words}
                </p>
              )}
              <label className="field bt-notefield">
                <span>Ghi chú cho lệnh kế (tuỳ chọn)</span>
                <input
                  className="input"
                  maxLength={200}
                  value={notes[task] ?? ''}
                  onChange={(e) => setNotes((n) => ({ ...n, [task]: e.target.value }))}
                  placeholder="Vì sao chạy hay dừng"
                />
              </label>
              <div className="bt-actions">
                <button type="button" className="btn" disabled={busy !== null} onClick={() => void order(task, 'dry-run')}>
                  {busy === `${task}:dry-run` ? 'Đang gửi…' : ACTIONS['dry-run']}
                </button>
                <button
                  type="button"
                  className={`btn primary${armed === `${task}:run` ? ' bt-armed' : ''}`}
                  disabled={busy !== null}
                  onClick={() => void order(task, 'run')}
                >
                  {busy === `${task}:run` ? 'Đang gửi…' : armed === `${task}:run` ? 'Bấm lần nữa để chạy' : ACTIONS.run}
                </button>
                {line.pausedAt ? (
                  <button type="button" className="btn" disabled={busy !== null} onClick={() => void order(task, 'resume')}>
                    {busy === `${task}:resume` ? 'Đang gửi…' : ACTIONS.resume}
                  </button>
                ) : (
                  <button
                    type="button"
                    className={`btn${armed === `${task}:pause` ? ' bt-armed' : ''}`}
                    disabled={busy !== null}
                    onClick={() => void order(task, 'pause')}
                  >
                    {busy === `${task}:pause` ? 'Đang gửi…' : armed === `${task}:pause` ? 'Bấm lần nữa để dừng' : ACTIONS.pause}
                  </button>
                )}
              </div>
            </section>
          )
        })}
      </div>

      <section className="bt-card">
        <div className="bt-ptitle">
          <h3>Lệnh {decimal(view.limits.keptDays)} ngày qua</h3>
          <span className="bt-dim">{view.orders.length} lệnh</span>
        </div>
        {view.orders.length === 0 ? (
          <p className="bt-dim">Chưa có lệnh nào.</p>
        ) : (
          <div className="bt-table-wrap">
            <table className="bt-table">
              <thead>
                <tr>
                  <th>#</th>
                  <th>Tác vụ</th>
                  <th>Lệnh</th>
                  <th>Người</th>
                  <th>Lúc</th>
                  <th>Trạng thái</th>
                  <th>Kết quả</th>
                </tr>
              </thead>
              <tbody>
                {view.orders.map((o) => {
                  const result = outcomeWords(o)
                  const expanded = shown === o.id
                  return (
                    <tr
                      key={o.id}
                      className={expanded ? 'open' : ''}
                      onClick={() => setShown(expanded ? null : o.id)}
                      data-order={o.id}
                      data-status={o.status}
                    >
                      <td className="bt-mono">{o.id}</td>
                      <td>{TASK_NAMES[o.task] ?? o.task}</td>
                      <td>{ACTIONS[o.action]}</td>
                      <td className="bt-mono">{o.orderedBy}</td>
                      <td title={o.finishedAt ? `Xong lúc ${when(o.finishedAt)}` : undefined}>{when(o.orderedAt)}</td>
                      <td>
                        <Pill tone={STATUS[o.status].tone}>{STATUS[o.status].words}</Pill>
                      </td>
                      <td className={`bt-res ${result.tone}`}>
                        {open(o) ? (o.status === 'running' ? `chạy từ ${ago(o.claimedAt, view.now)}` : 'chờ worker…') : result.words}
                        {o.note ? <span className="bt-dim"> · “{o.note}”</span> : null}
                        {expanded && <OutcomeDetails order={o} />}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  )
}
