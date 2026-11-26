import { useEffect, useState } from 'react'
import * as api from './api'
import './maintenance.css'

// Hệ thống › Bảo trì (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, §7.8, step 15; the owner chose this page as the alert channel, Q9): what the
// VPS's nightly maintenance saw (deploy/scripts/maintenance.sh → report.host_check), the database's size, the ledger's compaction (P7b:
// its newest run and its attempts, report.compaction_attempt — §14), and the newest runs of the reconciliation and the data retention —
// with what they warn of. The thresholds, like the verdict, are the
// server's (MaintenanceVerdict, handed over in the view): the page draws and words them, it never holds its own. Times in Vietnam's, as
// the schedules are told. Read again every minute; a read that fails says so above everything. Classes all mt-prefixed: the SPA's CSS is
// global.
const POLL_MS = 60000
const ZONE = 'Asia/Ho_Chi_Minh'

// The retention tables the page has a Vietnamese name for; one it has none for is shown by its own name (the server lists them all).
const FAMILY_NAMES: Record<string, string> = {
  chat_message: 'Chat Tài Xỉu (7 ngày)',
  live_round: 'Gương ván Dealer (30 ngày)',
  lode_sheet_fetch: 'Nhật ký đọc kết quả Lô Đề (30 ngày)',
}
const familyName = (family: string | null): string => (family ? FAMILY_NAMES[family] ?? family : '—')

function when(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString('vi-VN', { hour12: false, timeZone: ZONE }) : '—'
}

function decimal(value: number, digits = 2): string {
  return value.toLocaleString('vi-VN', { maximumFractionDigits: digits })
}

function ago(iso: string | null, now: string): string {
  if (!iso) return 'chưa lần nào'
  const seconds = Math.max(0, Math.round((new Date(now).getTime() - new Date(iso).getTime()) / 1000))
  if (seconds < 90) return `${seconds} giây trước`
  if (seconds < 5400) return `${Math.round(seconds / 60)} phút trước`
  if (seconds < 172800) return `${decimal(seconds / 3600, 1)} giờ trước`
  return when(iso)
}

function gb(bytes: number | null): string {
  if (bytes === null) return '—'
  return `${(bytes / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: Math.abs(bytes) < 1e10 ? 2 : 1 })} GB`
}

// Up to two decimals: 85,04 % is past 85 and must not read "85,0".
function percent(value: number | null): string {
  return value === null ? '—' : `${value.toLocaleString('vi-VN', { maximumFractionDigits: 2, minimumFractionDigits: 1 })} %`
}

function minutes(from: string, to: string | null): string {
  if (!to) return 'chưa xong'
  const seconds = Math.max(0, Math.round((new Date(to).getTime() - new Date(from).getTime()) / 1000))
  return seconds < 120 ? `${seconds} giây` : `${Math.round(seconds / 60)} phút`
}

const dockerMeasured = (host: api.HostCheckLine | null): boolean => host !== null && !host.unmeasured.includes('docker')

function took(ms: number): string {
  const seconds = Math.round(ms / 1000)
  return seconds < 120 ? `${seconds} giây` : `${Math.round(seconds / 60)} phút`
}

// An attempt the page judges (§14): a dry run, or one refused because another held the lock, is shown, not judged.
const judged = (a: api.CompactionAttemptLine): boolean => !a.dryRun && a.refusal !== 'lock_held'

type VerdictTone = 'ok' | 'warning' | 'urgent' | 'muted'

// What an attempt ended with, in the page's words, and how loud it is (as the server judges it: done partly is a warning).
function verdictOf(a: api.CompactionAttemptLine): { words: string; tone: VerdictTone } {
  switch (a.verdict) {
    case 'done':
      return { words: a.runId === null ? 'xong — không có gì để nén' : 'xong', tone: 'ok' }
    case 'done_not_clean':
      return { words: 'xong, sổ không sạch sau đó', tone: 'urgent' }
    case 'refused':
      return a.refusal === 'lock_held'
        ? { words: 'từ chối — lượt khác đang giữ khoá', tone: 'muted' }
        : { words: 'từ chối — sổ không sạch trước đó', tone: 'urgent' }
    case 'done_partly':
      return { words: 'xong một phần — họ bàn bài dừng', tone: 'warning' }
    case 'planned':
      return { words: 'chạy thử', tone: 'muted' }
    case 'failed':
      return { words: 'hỏng', tone: 'urgent' }
    default:
      return { words: a.verdict, tone: 'muted' }
  }
}

// What an alert says, in the page's words: the server says which (kind, subject), the number it is told from (percent, amount), and the
// thresholds; the page only words them.
function alertWords(alert: api.MaintenanceAlert, view: api.MaintenanceView): string {
  const t = view.thresholds
  const amount = alert.amount ?? 0
  switch (alert.kind) {
    case 'disk':
      return `Ổ đĩa đã dùng ${percent(alert.percent)} (${dockerMeasured(view.host) ? 'đã trừ phần build cache BuildKit lấy lại được' : 'tính cả build cache: không đo được Docker'}) — quá ${decimal(alert.level === 'urgent' ? t.diskUrgentPercent : t.diskWarningPercent)} %.`
    case 'disk_raw':
      return `Ổ thật đã dùng ${percent(alert.percent)} tính cả build cache — quá ${decimal(t.diskRawUrgentPercent)} %: BuildKit chỉ dọn cache quanh lần build; cần một lần build/deploy hoặc dọn cache.`
    case 'unmeasured':
      if (alert.subject === 'containers') return 'Lần bảo trì gần nhất không liệt kê được container chụp có nhãn: không xoá gì, và không biết có container nào quá hạn.'
      return alert.subject === 'docker'
        ? 'Lần bảo trì gần nhất không đo được Docker (ảnh, volume, build cache): ổ tính cả build cache.'
        : 'Lần bảo trì gần nhất không đo được ổ đĩa.'
    case 'no_report':
      return 'Chưa có báo cáo máy nào (không tính lượt chạy thử): maintenance.sh chưa chạy đêm nào (cron chưa cài?).'
    case 'stale_report':
      return `Báo cáo máy gần nhất đã ${decimal(amount)} giờ (quá ${decimal(t.reportStaleHours)} giờ; không tính lượt chạy thử): xem cron của user deploy và worker.`
    case 'compaction_stuck':
      return `Lượt nén sổ cái (P7b) gần nhất đã chạy ${decimal(amount)} giờ mà chưa xong, và vẫn có phiên giữ khoá nén: đang chạy, hoặc treo.`
    case 'compaction_died':
      // amount: minutes (it is told from 2 minutes on).
      return `Lượt nén sổ cái (P7b) gần nhất bắt đầu ${amount < 90 ? `${decimal(amount, 0)} phút` : `${decimal(amount / 60, 1)} giờ`} trước, chưa xong, và không phiên nào giữ khoá nén: đã chết giữa chừng. Xem log worker; lượt nén sau mở lượt mới.`
    case 'compaction_stale':
      if (alert.amount === null) return 'Nén sổ cái (P7b) chưa chạy lần nào.'
      // Before the first real attempt is written (V514), the server tells the age from the runs, as step 15 did.
      return alert.subject === 'runs'
        ? `Không có lượt nén sổ cái (P7b) nào bắt đầu trong ${decimal(t.compactionStaleHours)} giờ qua (đã ${decimal(amount)} giờ; lịch 04:30). Chưa có lần nén thật nào được ghi: đêm không có gì để nén cũng không mở lượt.`
        : `Không có lần nén sổ cái (P7b) thật nào trong ${decimal(t.compactionStaleHours)} giờ qua (đã ${decimal(amount)} giờ; lịch 04:30). Lần chạy thử và lần bị từ chối vì lượt khác đang giữ khoá không tính.`
    case 'compaction_not_clean':
      return `Lần nén gần nhất xong, nhưng đối soát sau nó không sạch: xem ngay mục đối soát và log worker (${alert.subject ?? '—'}).`
    case 'compaction_refused':
      return `Lần nén gần nhất bị từ chối vì sổ không sạch trước khi nén (không nén gì): xem mục đối soát (${alert.subject ?? '—'}).`
    case 'compaction_failed':
      return `Lần nén gần nhất hỏng (${alert.subject ?? 'lỗi'}): xem log worker.`
    case 'compaction_partly':
      return amount >= 2
        ? `Hai lần nén thật gần nhất đều chỉ xong một phần: họ bàn bài dừng cả hai lần (${alert.subject ?? '—'}).`
        : `Lần nén gần nhất chỉ xong một phần: họ bàn bài dừng (${alert.subject ?? '—'}). Lần thật sau cũng vậy thì thành cần xử lý ngay.`
    case 'reconcile_dirty':
      return `Lượt đối soát gần nhất không sạch: ${amount} vi phạm.`
    case 'reconcile_failed':
      return `Lượt đối soát gần nhất không chạy được (${alert.subject ?? 'lỗi'}).`
    case 'reconcile_stale':
      return `Không có lượt đối soát nào trong ${decimal(t.reconcileStaleMinutes)} phút qua.`
    case 'retention_failed':
      return `Lượt dọn "${familyName(alert.subject)}" gần nhất hỏng.`
    case 'retention_stale':
      return `Không có lượt dọn "${familyName(alert.subject)}" thật nào trong ${decimal(t.retentionStaleHours)} giờ qua (lịch 05:15; lượt chạy thử không tính).`
    case 'db_growth':
      return `Cơ sở dữ liệu tăng ${gb(amount)} mỗi ngày (quá ${gb(t.dbGrowthWarningBytesPerDay)}/ngày).`
    default:
      return alert.words
  }
}

type Tone = 'ok' | 'warning' | 'urgent'

function Level({ level }: { level: Tone }) {
  const label = level === 'urgent' ? 'Cần xử lý ngay' : level === 'warning' ? 'Cần xem' : 'Ổn định'
  return (
    <span className={`mt-pill ${level}`}>
      <span className="mt-dot" />
      {label}
    </span>
  )
}

function levelOf(alerts: api.MaintenanceAlert[], kinds?: string[]): Tone {
  const mine = kinds ? alerts.filter((a) => kinds.includes(a.kind)) : alerts
  if (mine.some((a) => a.level === 'urgent')) return 'urgent'
  return mine.length > 0 ? 'warning' : 'ok'
}

function DiskCard({ view }: { view: api.MaintenanceView }) {
  const host = view.host
  const t = view.thresholds
  const level = levelOf(view.alerts, ['disk', 'disk_raw', 'unmeasured', 'no_report', 'stale_report'])
  const raw = host && host.diskBytes !== null && host.diskUsedBytes !== null && host.diskFreeBytes !== null
    ? Math.round(((host.diskUsedBytes * 100) / (host.diskUsedBytes + host.diskFreeBytes)) * 100) / 100
    : null
  const net = host?.diskPercent ?? null
  const measured = dockerMeasured(host)
  return (
    <section className={`mt-card ${level === 'ok' ? '' : level}`}>
      <h3 className="mt-h3">
        Ổ đĩa (nơi Docker giữ dữ liệu)
        <Level level={level} />
      </h3>
      {host === null ? (
        <p className="mt-dim">Chưa có báo cáo máy nào (không tính lượt chạy thử).</p>
      ) : (
        <>
          <div className="mt-big">
            {percent(net)}
            <small>{measured ? 'đã trừ build cache lấy lại được' : 'tính cả build cache (không đo được Docker)'} · ổ thật {percent(raw)}</small>
          </div>
          <div className="mt-gauge" role="img" aria-label={`Ổ đã dùng ${percent(net)}`}>
            {raw !== null && <span className="mt-gauge-raw" style={{ width: `${Math.min(100, raw)}%` }} />}
            {net !== null && (
              <span className={`mt-gauge-net ${net > t.diskUrgentPercent ? 'urgent' : net > t.diskWarningPercent ? 'warning' : ''}`} style={{ width: `${Math.min(100, net)}%` }} />
            )}
            <span className="mt-mark" style={{ left: `${t.diskWarningPercent}%` }} />
            <span className="mt-mark" style={{ left: `${t.diskUrgentPercent}%` }} />
            <span className="mt-mark raw" style={{ left: `${t.diskRawUrgentPercent}%` }} />
          </div>
          <div className="mt-scale">
            <span>0</span>
            <span>{decimal(t.diskWarningPercent)} % · {decimal(t.diskUrgentPercent)} % · ổ thật {decimal(t.diskRawUrgentPercent)} %</span>
            <span>100 %</span>
          </div>
          <dl className="mt-facts">
            <div><dt>Tổng</dt><dd>{gb(host.diskBytes)}</dd></div>
            <div><dt>Đã dùng</dt><dd>{gb(host.diskUsedBytes)}</dd></div>
            <div><dt>Còn trống</dt><dd>{gb(host.diskFreeBytes)}</dd></div>
            <div><dt>Build cache</dt><dd>{gb(host.buildCacheBytes)}</dd></div>
            <div><dt>Lấy lại được</dt><dd>{gb(host.buildCacheReclaimableBytes)}</dd></div>
            <div><dt>Ảnh</dt><dd>{gb(host.imagesBytes)}</dd></div>
            <div><dt>Volume</dt><dd>{gb(host.volumesBytes)}</dd></div>
            <div><dt>Lớp ghi container</dt><dd>{gb(host.containersBytes)}</dd></div>
          </dl>
          <p className="mt-hint">
            Đo lúc {when(host.checkedAt)} ({ago(host.checkedAt, view.now)}).
            {host.unmeasured.length > 0 ? ` Không đo được: ${host.unmeasured.join(', ')}.` : ''}
          </p>
        </>
      )}
    </section>
  )
}

function Spark({ points }: { points: number[] }) {
  if (points.length < 2) return null
  const width = 300
  const height = 64
  const low = Math.min(...points)
  const high = Math.max(...points)
  const span = high - low || 1
  const xy = points.map((value, i) => [(i * width) / (points.length - 1), height - 6 - ((value - low) * (height - 12)) / span] as const)
  const line = xy.map(([x, y], i) => `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)}`).join(' ')
  const [lastX, lastY] = xy[xy.length - 1]
  return (
    <svg className="mt-spark" viewBox={`0 0 ${width} ${height}`} preserveAspectRatio="none" aria-hidden="true">
      <path className="area" d={`${line} L${width},${height} L0,${height} Z`} />
      <path className="line" d={line} />
      <circle cx={lastX} cy={lastY} r="3" />
    </svg>
  )
}

function DatabaseCard({ view }: { view: api.MaintenanceView }) {
  const level = levelOf(view.alerts, ['db_growth'])
  // Oldest first, as a line is read.
  const points = [...view.hosts].reverse().map((h) => h.dbBytes)
  const growth = view.dbGrowthPerDay
  return (
    <section className={`mt-card ${level === 'ok' ? '' : level}`}>
      <h3 className="mt-h3">
        Cơ sở dữ liệu
        <Level level={level} />
      </h3>
      <div className="mt-big">
        {gb(view.dbBytes)}
        <small>
          {growth === null ? 'chưa đủ báo cáo để tính mức tăng' : growth >= 0 ? `tăng ${gb(growth)}/ngày` : `giảm ${gb(-growth)}/ngày`}
        </small>
      </div>
      <Spark points={points} />
      <p className="mt-hint">
        Cỡ đọc bằng pg_database_size() lúc mở trang. Mức tăng: báo cáo mới nhất so với báo cáo gần nhất cách nó ít nhất{' '}
        {decimal(view.thresholds.growthLeastHours)} giờ (khoảng một ngày). Đường: cỡ lúc mỗi báo cáo trong {view.hosts.length} báo cáo gần nhất.
      </p>
    </section>
  )
}

const COMPACTION_KINDS = [
  'compaction_stuck',
  'compaction_died',
  'compaction_stale',
  'compaction_not_clean',
  'compaction_refused',
  'compaction_failed',
  'compaction_partly',
]

function RunsCard({ view }: { view: api.MaintenanceView }) {
  const c = view.compaction
  const r = view.reconcile
  const last = view.lastJudged
  const level = levelOf(view.alerts, [...COMPACTION_KINDS, 'reconcile_dirty', 'reconcile_failed', 'reconcile_stale'])
  return (
    <section className={`mt-card ${level === 'ok' ? '' : level}`}>
      <h3 className="mt-h3">
        Nén sổ cái và đối soát
        <Level level={level} />
      </h3>
      <dl className="mt-facts">
        <div><dt>Lần nén thật gần nhất</dt><dd>{last ? `${verdictOf(last).words} · ${ago(last.endedAt, view.now)}` : 'chưa lần nào'}</dd></div>
        <div><dt>Lượt nén gần nhất</dt><dd>{c ? ago(c.startedAt, view.now) : 'chưa lần nào'}</dd></div>
        <div><dt>Thời gian</dt><dd>{c ? minutes(c.startedAt, c.finishedAt) : '—'}</dd></div>
        <div><dt>Mốc nén</dt><dd>{c ? when(c.cutoff) : '—'}</dd></div>
        <div><dt>Khoá nén</dt><dd>{view.compactionLockHeld ? 'đang có phiên giữ' : 'không ai giữ'}</dd></div>
        <div><dt>Đối soát gần nhất</dt><dd>{r ? ago(r.ranAt, view.now) : 'chưa lần nào'}</dd></div>
        <div><dt>Kết quả</dt><dd>{r ? (r.failed ? `không chạy được (${r.failed})` : r.clean ? 'sạch' : `${r.violations} vi phạm`) : '—'}</dd></div>
        <div><dt>Thông báo</dt><dd>{r ? r.notices : '—'}</dd></div>
      </dl>
      <p className="mt-hint">
        Một lượt chỉ mở khi có gì để nén; mọi lần nén — kể cả đêm không có gì để nén, lần bị từ chối, lần hỏng — đều ghi một lần thử (bảng
        bên dưới).
      </p>
    </section>
  )
}

function AttemptsCard({ view }: { view: api.MaintenanceView }) {
  return (
    <section className="mt-card">
      <h3 className="mt-h3">Các lần nén gần đây ({view.attempts.length} lần mới nhất, kể cả chạy thử và chạy tay)</h3>
      {view.attempts.length === 0 ? (
        <p className="mt-dim">Chưa có lần nén nào được ghi (bảng có từ V514).</p>
      ) : (
        <div className="mt-scroll">
          <table className="mt-table">
            <thead>
              <tr>
                <th>Kết thúc</th>
                <th>Kết cục</th>
                <th className="num">Thời gian</th>
                <th>Người chạy</th>
                <th className="num">Lượt</th>
                <th>Ghi chú</th>
              </tr>
            </thead>
            <tbody>
              {view.attempts.map((a) => {
                const verdict = verdictOf(a)
                // One the page does not judge is never coloured as if it were: a dry run that failed is not red.
                const tone: VerdictTone = judged(a) ? verdict.tone : 'muted'
                const note = [a.dryRun ? 'chạy thử' : '', judged(a) ? '' : 'không xét', a.why ?? ''].filter(Boolean).join(' · ')
                return (
                  <tr key={a.id}>
                    <td>{when(a.endedAt)}</td>
                    <td><span className={`mt-verdict ${tone}`}>{verdict.words}</span></td>
                    <td className="num">{took(a.tookMs)}</td>
                    <td className="mt-mono">{a.askedBy}</td>
                    <td className="num">{a.runId ?? '—'}</td>
                    <td className="mt-dim mt-why" title={a.why ?? undefined}>{note || '—'}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

function RetentionCard({ view }: { view: api.MaintenanceView }) {
  const level = levelOf(view.alerts, ['retention_failed', 'retention_stale'])
  return (
    <section className={`mt-card ${level === 'ok' ? '' : level}`}>
      <h3 className="mt-h3">
        Dọn dữ liệu không tiền
        <Level level={level} />
      </h3>
      <div className="mt-scroll">
        <table className="mt-table">
          <thead>
            <tr>
              <th>Bảng</th>
              <th>Lượt thật gần nhất</th>
              <th className="num">Dòng</th>
              <th>Kết quả</th>
            </tr>
          </thead>
          <tbody>
            {view.retentionFamilies.map((family) => {
              const run = view.retention.find((r) => r.family === family)
              return (
                <tr key={family}>
                  <td>{familyName(family)}</td>
                  <td>{run ? ago(run.startedAt, view.now) : 'chưa lần nào'}</td>
                  <td className="num">{run ? run.rows.toLocaleString('vi-VN') : '—'}</td>
                  <td>{run ? (run.failed ? `hỏng (${run.failed})` : 'xong') : '—'}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
    </section>
  )
}

function HostsCard({ view }: { view: api.MaintenanceView }) {
  return (
    <section className="mt-card">
      <h3 className="mt-h3">Báo cáo máy gần đây ({view.hosts.length} báo cáo mới nhất, kể cả lượt chạy thử)</h3>
      {view.hosts.length === 0 ? (
        <p className="mt-dim">Chưa có báo cáo nào.</p>
      ) : (
        <div className="mt-scroll">
          <table className="mt-table">
            <thead>
              <tr>
                <th>Lúc</th>
                <th className="num">Ổ (trừ cache)</th>
                <th className="num">Build cache</th>
                <th className="num">CSDL</th>
                <th>Đã xoá</th>
                <th>Ghi chú</th>
              </tr>
            </thead>
            <tbody>
              {view.hosts.map((h) => (
                <tr key={h.id}>
                  <td>{when(h.checkedAt)}</td>
                  <td className="num">{percent(h.diskPercent)}</td>
                  <td className="num">{gb(h.buildCacheBytes)}</td>
                  <td className="num">{gb(h.dbBytes)}</td>
                  <td>{h.removed.length === 0 ? '—' : h.removed.join(', ')}</td>
                  <td className="mt-dim">
                    {[h.dryRun ? 'chạy thử' : '', h.unmeasured.length > 0 ? `không đo được: ${h.unmeasured.join(', ')}` : '', h.revision ? h.revision.slice(0, 8) : '']
                      .filter(Boolean)
                      .join(' · ')}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

export default function MaintenancePage({ onExpired }: { onExpired: () => void }) {
  const [view, setView] = useState<api.MaintenanceView | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let alive = true
    const read = async (): Promise<void> => {
      let res: Awaited<ReturnType<typeof api.getMaintenance>>
      try {
        res = await api.getMaintenance()
      } catch {
        // The network itself: no answer at all.
        if (alive) setFailed(true)
        return
      }
      if (!alive) return
      if (res.ok) {
        setView(res.value)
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

  // A read that failed outweighs whatever the last good one said: the page never stays green while it cannot read.
  const level: Tone = failed ? 'urgent' : view ? levelOf(view.alerts) : 'ok'
  const t = view?.thresholds
  return (
    <div className="mt">
      <section className={`mt-card mt-hero ${level === 'ok' ? '' : level}`}>
        <div className="mt-ptitle">
          <div>
            <span className="mt-kicker">Hệ thống</span>
            <h2>Bảo trì</h2>
          </div>
          {failed ? (
            <span className="mt-pill urgent">
              <span className="mt-dot" />
              Không đọc được
            </span>
          ) : (
            view && <Level level={level} />
          )}
        </div>
        {failed ? (
          <p className="mt-alert urgent">
            <span className="mt-dot" />
            <span>
              Không đọc được trang bảo trì{view ? ` — số bên dưới là của lần đọc lúc ${when(view.now)}, có thể đã cũ` : ''}. Trang thử lại mỗi phút.
            </span>
          </p>
        ) : view === null ? (
          <p className="mt-dim">Đang đọc…</p>
        ) : view.alerts.length === 0 ? (
          <p className="mt-calm">
            <span className="mt-dot" />
            Không có gì cần xem: ổ, cơ sở dữ liệu, nén sổ cái, đối soát và dọn dữ liệu đều trong ngưỡng.
          </p>
        ) : (
          <ul className="mt-alerts">
            {view.alerts.map((alert, i) => (
              <li key={`${alert.kind}-${alert.subject ?? ''}-${i}`} className={`mt-alert ${alert.level}`}>
                <span className="mt-dot" />
                <span>{alertWords(alert, view)}</span>
              </li>
            ))}
          </ul>
        )}
        {t && (
          <p className="mt-hint">
            Bảo trì chạy mỗi đêm 04:00 (giờ VN) trên máy chủ: đo ổ và Docker, dọn container chụp có nhãn platform.scratch=1 quá 7 ngày (tối
            đa 10 mỗi đêm), không đụng build cache và ảnh. Cần xử lý ngay: ổ (trừ build cache lấy lại được) quá {decimal(t.diskUrgentPercent)} %
            hay ổ thật quá {decimal(t.diskRawUrgentPercent)} %; báo cáo máy cũ hơn {decimal(t.reportStaleHours)} giờ; lượt nén chưa xong sau{' '}
            {decimal(t.compactionStuckHours)} giờ, hay đã chết (chưa xong, không ai giữ khoá nén, quá {decimal(t.compactionDeadAfterMinutes)}{' '}
            phút); lần nén thật gần nhất hỏng, bị từ chối vì sổ bẩn, hay xong mà sổ không sạch; hai lần nén thật liền nhau chỉ xong một phần;
            không có lần nén thật nào trong {decimal(t.compactionStaleHours)} giờ; đối soát bẩn hay cũ hơn {decimal(t.reconcileStaleMinutes)}{' '}
            phút. Cần xem: ổ quá {decimal(t.diskWarningPercent)} %; lần nén thật gần nhất chỉ xong một phần (họ bàn bài dừng); một lượt dọn
            hỏng hay cũ hơn {decimal(t.retentionStaleHours)} giờ; CSDL tăng quá {gb(t.dbGrowthWarningBytesPerDay)}/ngày. Lượt chạy thử, và lần
            nén bị từ chối vì một lượt khác đang giữ khoá, được liệt kê, không được xét.
          </p>
        )}
      </section>
      {view && (
        <>
          <div className="mt-grid">
            <DiskCard view={view} />
            <DatabaseCard view={view} />
            <RunsCard view={view} />
            <RetentionCard view={view} />
          </div>
          <AttemptsCard view={view} />
          <HostsCard view={view} />
        </>
      )}
    </div>
  )
}
