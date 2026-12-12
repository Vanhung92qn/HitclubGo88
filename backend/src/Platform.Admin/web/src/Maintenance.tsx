import { useEffect, useId, useState, type ReactNode } from 'react'
import * as api from './api'
import './maintenance.css'

// Hệ thống › Bảo trì (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, §7.8, §14; the owner chose this page as the alert channel, Q9): what the VPS's
// nightly maintenance saw (deploy/scripts/maintenance.sh → report.host_check), the database's size, the ledger's compaction (P7b: its
// newest run and its attempts, report.compaction_attempt), and the newest runs of the reconciliation and the data retention — with what
// they warn of. Version 2 (owner, 2026-11-27): the whole width, five big tiles read at a glance, pictures instead of sentences — a ring,
// a bar of what fills the disk, the attempts as bars, two lines of the nights — and the thresholds folded away. The thresholds, like the
// verdict, are the server's (MaintenanceVerdict, handed over in the view): the page draws and words them, it never holds its own. Times in
// Vietnam's, as the schedules are told. Read again every minute; a read that fails says so above everything, and greys what it last read.
// Classes all mt-prefixed: the SPA's CSS is global. Motion is CSS and SVG only (CSP), and stops when the machine asks for less.
const POLL_MS = 60000
const ZONE = 'Asia/Ho_Chi_Minh'

// The retention tables the page has a Vietnamese name for; one it has none for is shown by its own name (the server lists them all).
const FAMILY_NAMES: Record<string, string> = {
  chat_message: 'Chat Tài Xỉu',
  live_round: 'Gương ván Dealer',
  lode_sheet_fetch: 'Nhật ký kết quả Lô Đề',
  host_sample: 'Số đo máy chủ',
}
const FAMILY_KEEPS: Record<string, string> = { chat_message: '7 ngày', live_round: '30 ngày', lode_sheet_fetch: '30 ngày', host_sample: '7 ngày' }
const familyName = (family: string | null): string => (family ? FAMILY_NAMES[family] ?? family : '—')

// The tasks of the page "Tác vụ nền" (§20, V560), as its URLs name them; the operations bot words them the same (OpsAlertWords).
export const TASK_NAMES: Record<string, string> = { compaction: 'Nén sổ cái (P7b)', retention: 'Dọn dữ liệu' }
const taskName = (task: string | null): string => (task ? TASK_NAMES[task] ?? task : '—')

export function when(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString('vi-VN', { hour12: false, timeZone: ZONE }) : '—'
}

export function clock(iso: string): string {
  return new Date(iso).toLocaleTimeString('vi-VN', { hour12: false, hour: '2-digit', minute: '2-digit', timeZone: ZONE })
}

export function day(iso: string): string {
  return new Date(iso).toLocaleDateString('vi-VN', { day: '2-digit', month: '2-digit', timeZone: ZONE })
}

export function decimal(value: number, digits = 2): string {
  return value.toLocaleString('vi-VN', { maximumFractionDigits: digits })
}

export function ago(iso: string | null, now: string): string {
  if (!iso) return 'chưa lần nào'
  const seconds = Math.max(0, Math.round((new Date(now).getTime() - new Date(iso).getTime()) / 1000))
  if (seconds < 90) return `${seconds} giây trước`
  if (seconds < 5400) return `${Math.round(seconds / 60)} phút trước`
  if (seconds < 172800) return `${decimal(seconds / 3600, 1)} giờ trước`
  return when(iso)
}

export function gb(bytes: number | null): string {
  if (bytes === null) return '—'
  return `${(bytes / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: Math.abs(bytes) < 1e10 ? 2 : 1 })} GB`
}

// Up to two decimals: 85,04 % is past 85 and must not read "85,0".
function percent(value: number | null): string {
  return value === null ? '—' : `${value.toLocaleString('vi-VN', { maximumFractionDigits: 2, minimumFractionDigits: 1 })} %`
}

function took(ms: number): string {
  const seconds = Math.round(ms / 1000)
  return seconds < 120 ? `${seconds} giây` : `${Math.round(seconds / 60)} phút`
}

function minutes(from: string, to: string | null): string {
  return to ? took(new Date(to).getTime() - new Date(from).getTime()) : 'chưa xong'
}

const dockerMeasured = (host: api.HostCheckLine | null): boolean => host !== null && !host.unmeasured.includes('docker')

// An attempt the page judges (§14): a dry run, or one refused because another held the lock, is shown, not judged.
const judged = (a: api.CompactionAttemptLine): boolean => !a.dryRun && a.refusal !== 'lock_held'

export type Tone = 'ok' | 'warning' | 'urgent'
type VerdictTone = Tone | 'muted'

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
      return { words: 'xong một phần', tone: 'warning' }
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
      return `Ổ đĩa đã dùng ${percent(alert.percent)} (${dockerMeasured(view.host) ? 'đã trừ build cache lấy lại được' : 'tính cả build cache: không đo được Docker'}) — quá ${decimal(alert.level === 'urgent' ? t.diskUrgentPercent : t.diskWarningPercent)} %.`
    case 'disk_raw':
      return `Ổ thật đã dùng ${percent(alert.percent)} tính cả build cache — quá ${decimal(t.diskRawUrgentPercent)} %: cần một lần build/deploy hoặc dọn cache.`
    case 'unmeasured':
      if (alert.subject === 'containers') return 'Lần bảo trì gần nhất không liệt kê được container chụp có nhãn: không xoá gì.'
      return alert.subject === 'docker'
        ? 'Lần bảo trì gần nhất không đo được Docker: ổ tính cả build cache.'
        : 'Lần bảo trì gần nhất không đo được ổ đĩa.'
    case 'no_report':
      return 'Chưa có báo cáo máy nào: maintenance.sh chưa chạy đêm nào (cron chưa cài?).'
    case 'stale_report':
      return `Báo cáo máy gần nhất đã ${decimal(amount)} giờ (quá ${decimal(t.reportStaleHours)} giờ): xem cron của user deploy và worker.`
    case 'compaction_stuck':
      return `Lượt nén sổ cái (P7b) đã chạy ${decimal(amount)} giờ mà chưa xong, vẫn có phiên giữ khoá nén: đang chạy, hoặc treo.`
    case 'compaction_died':
      // amount: minutes (it is told from 2 minutes on).
      return `Lượt nén sổ cái (P7b) bắt đầu ${amount < 90 ? `${decimal(amount, 0)} phút` : `${decimal(amount / 60, 1)} giờ`} trước, chưa xong, không phiên nào giữ khoá nén: đã chết giữa chừng. Xem log worker.`
    case 'compaction_stale':
      if (alert.amount === null) return 'Nén sổ cái (P7b) chưa chạy lần nào.'
      // Before the first real attempt is written (V514), the server tells the age from the runs, as step 15 did.
      return alert.subject === 'runs'
        ? `Không có lượt nén sổ cái (P7b) nào trong ${decimal(t.compactionStaleHours)} giờ qua (đã ${decimal(amount)} giờ; lịch 04:30).`
        : `Không có lần nén sổ cái (P7b) thật nào trong ${decimal(t.compactionStaleHours)} giờ qua (đã ${decimal(amount)} giờ; lịch 04:30).`
    case 'compaction_not_clean':
      return `Lần nén gần nhất xong, nhưng đối soát sau nó không sạch (${alert.subject ?? '—'}).`
    case 'compaction_refused':
      return `Lần nén gần nhất bị từ chối: sổ không sạch trước khi nén (${alert.subject ?? '—'}).`
    case 'compaction_failed':
      return `Lần nén gần nhất hỏng (${alert.subject ?? 'lỗi'}): xem log worker.`
    case 'compaction_partly':
      return amount >= 2
        ? `Hai lần nén thật liền nhau chỉ xong một phần (${alert.subject ?? '—'}).`
        : `Lần nén gần nhất chỉ xong một phần (${alert.subject ?? '—'}).`
    case 'reconcile_dirty':
      return `Lượt đối soát gần nhất không sạch: ${amount} vi phạm.`
    case 'reconcile_failed':
      return `Lượt đối soát gần nhất không chạy được (${alert.subject ?? 'lỗi'}).`
    case 'reconcile_stale':
      return `Không có lượt đối soát nào trong ${decimal(t.reconcileStaleMinutes)} phút qua.`
    case 'retention_failed':
      return `Lượt dọn "${familyName(alert.subject)}" gần nhất hỏng.`
    case 'retention_stale':
      return `Không có lượt dọn "${familyName(alert.subject)}" thật nào trong ${decimal(t.retentionStaleHours)} giờ qua (lịch 05:15).`
    case 'db_growth':
      return `Cơ sở dữ liệu tăng ${gb(amount)} mỗi ngày (quá ${gb(t.dbGrowthWarningBytesPerDay)}/ngày).`
    case 'order_waiting':
      return `Lệnh "${taskName(alert.subject)}" ở trang Tác vụ nền đã chờ ${decimal(amount)} phút (quá ${decimal(t.orderWaitingMinutes)}): không worker nào nhận lệnh. Xem worker.`
    case 'order_lost':
      return `Lệnh "${taskName(alert.subject)}" ở trang Tác vụ nền mất worker giữa chừng (${decimal(amount)} giờ trước): xem log worker và lần chạy của tác vụ.`
    case 'task_paused':
      return `Lịch "${taskName(alert.subject)}" đang tạm dừng (${decimal(amount)} giờ): không chạy lượt theo lịch nào tới khi bấm Chạy tiếp ở trang Tác vụ nền.`
    default:
      return alert.words
  }
}

// task: the alerts of the page "Tác vụ nền" about that task count too (a pause, an order waiting or lost).
export function levelOf(alerts: api.MaintenanceAlert[], kinds?: string[], task?: string): Tone {
  const mine = kinds ? alerts.filter((a) => kinds.includes(a.kind) || (task !== undefined && TASK_KINDS.includes(a.kind) && a.subject === task)) : alerts
  if (mine.some((a) => a.level === 'urgent')) return 'urgent'
  return mine.length > 0 ? 'warning' : 'ok'
}

const DISK_KINDS = ['disk', 'disk_raw', 'unmeasured', 'no_report', 'stale_report']
const COMPACTION_KINDS = ['compaction_stuck', 'compaction_died', 'compaction_stale', 'compaction_not_clean', 'compaction_refused', 'compaction_failed', 'compaction_partly']
const RECONCILE_KINDS = ['reconcile_dirty', 'reconcile_failed', 'reconcile_stale']
const RETENTION_KINDS = ['retention_failed', 'retention_stale']
const TASK_KINDS = ['order_waiting', 'order_lost', 'task_paused']

// True from the first frame after mounting: what a CSS transition grows from (a ring, a bar) starts at nothing.
export function useShown(): boolean {
  const [shown, setShown] = useState(false)
  useEffect(() => {
    const frame = window.requestAnimationFrame(() => setShown(true))
    return () => window.cancelAnimationFrame(frame)
  }, [])
  return shown
}

// ---------- icons (strokes of the text's colour) ----------

const ICONS: Record<string, string[]> = {
  tool: ['M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18v3h3l6.3-6.3a4 4 0 0 0 5.4-5.4l-2.6 2.6-2.4-.6-.6-2.4 2.6-2.6z'],
  disk: ['M3 6a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z', 'M3 14h18', 'M7.5 17h.01', 'M11 17h.01'],
  database: ['M4 5c0-1.7 3.6-3 8-3s8 1.3 8 3-3.6 3-8 3-8-1.3-8-3z', 'M4 5v14c0 1.7 3.6 3 8 3s8-1.3 8-3V5', 'M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3'],
  layers: ['M12 3 3 8l9 5 9-5-9-5z', 'm3 13 9 5 9-5'],
  shield: ['M12 3 4 6v6c0 4.4 3.4 8.3 8 9 4.6-.7 8-4.6 8-9V6l-8-3z', 'm8.5 12 2.5 2.5 4.5-5'],
  broom: ['M4 7h16', 'M9 7V4h6v3', 'M6 7l1 13h10l1-13'],
  alert: ['M12 3 2 20h20L12 3z', 'M12 10v4', 'M12 17h.01'],
  check: ['m5 12.5 4.5 4.5L19 7.5'],
  // The page "Máy chủ" (Server.tsx) draws with these too.
  server: ['M3 4h18v7H3z', 'M3 13h18v7H3z', 'M7 7.5h.01', 'M7 16.5h.01'],
  cpu: ['M9 9h6v6H9z', 'M5 5h14v14H5z', 'M9 2v3', 'M15 2v3', 'M9 19v3', 'M15 19v3', 'M2 9h3', 'M2 15h3', 'M19 9h3', 'M19 15h3'],
  memory: ['M2 8h20v8H2z', 'M6 8v8', 'M10 8v8', 'M14 8v8', 'M18 8v8', 'M5 16v3', 'M19 16v3'],
  swap: ['M4 7h13l-3-3', 'M20 17H7l3 3'],
  gauge: ['M12 14l4-4', 'M3.3 19a10 10 0 1 1 17.4 0', 'M12 14h.01'],
  network: ['M7 17V4', 'm3 7 4-4 4 4', 'M17 7v13', 'm13 17 4 4 4-4'],
  box: ['M21 8 12 3 3 8v8l9 5 9-5z', 'M3 8l9 5 9-5', 'M12 13v8'],
  list: ['M8 6h13', 'M8 12h13', 'M8 18h13', 'M3 6h.01', 'M3 12h.01', 'M3 18h.01'],
  chart: ['M3 12h4l3-8 4 16 3-8h4'],
}

export function Icon({ name }: { name: string }) {
  return (
    <svg className="mt-icon" viewBox="0 0 24 24" aria-hidden="true">
      {ICONS[name].map((d) => <path key={d} d={d} />)}
    </svg>
  )
}

// ---------- the five tiles ----------

export function Tile({ tone, icon, label, value, sub, className, children }: {
  tone: Tone
  icon: string
  className?: string
  label: string
  value: string
  sub: string
  children?: ReactNode
}) {
  return (
    <section className={`mt-kpi ${tone} ${className ?? ''}`}>
      <div className="mt-kpi-top">
        <span className="mt-kpi-icon"><Icon name={icon} /></span>
        <span className="mt-kpi-label">{label}</span>
        <span className="mt-kpi-dot" aria-hidden="true" />
      </div>
      <div className="mt-kpi-body">
        {children}
        <div className="mt-kpi-text">
          <div className="mt-kpi-value">{value}</div>
          <div className="mt-kpi-sub">{sub}</div>
        </div>
      </div>
    </section>
  )
}

// The disk as a ring: how full without the build cache BuildKit can give back (the thick arc, the verdict's number), and the disk as df
// says it (the thin one inside).
function Ring({ net, raw, tone }: { net: number | null; raw: number | null; tone: Tone }) {
  const shown = useShown()
  const outer = 2 * Math.PI * 32
  const inner = 2 * Math.PI * 23
  const arc = (value: number | null, length: number) => `${shown && value !== null ? (Math.min(100, value) / 100) * length : 0} ${length}`
  return (
    <svg className={`mt-ring ${tone}`} viewBox="0 0 80 80" role="img" aria-label={`Ổ đã dùng ${percent(net)}`}>
      <circle className="track" cx="40" cy="40" r="32" />
      <circle className="arc" cx="40" cy="40" r="32" transform="rotate(-90 40 40)" style={{ strokeDasharray: arc(net, outer) }} />
      <circle className="track thin" cx="40" cy="40" r="23" />
      <circle className="arc thin" cx="40" cy="40" r="23" transform="rotate(-90 40 40)" style={{ strokeDasharray: arc(raw, inner) }} />
    </svg>
  )
}

// A line of numbers, oldest first: its area, its line drawn in, its newest point.
export function Spark({ points, className }: { points: number[]; className?: string }) {
  const id = useId().replace(/:/g, '')
  if (points.length < 2) return <div className={`mt-spark-empty ${className ?? ''}`}>chưa đủ số</div>
  const width = 300
  const height = 70
  const low = Math.min(...points)
  const high = Math.max(...points)
  const span = high - low || 1
  const xy = points.map((value, i) => [(i * width) / (points.length - 1), high === low ? height / 2 : height - 8 - ((value - low) * (height - 16)) / span] as const)
  const line = xy.map(([x, y], i) => `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)}`).join(' ')
  return (
    <svg className={`mt-spark ${className ?? ''}`} viewBox={`0 0 ${width} ${height}`} preserveAspectRatio="none" aria-hidden="true">
      <defs>
        <linearGradient id={`mt-fill-${id}`} x1="0" y1="0" x2="0" y2="1">
          <stop offset="0" className="stop-top" />
          <stop offset="1" className="stop-bottom" />
        </linearGradient>
      </defs>
      <path className="area" d={`${line} L${width},${height} L0,${height} Z`} fill={`url(#mt-fill-${id})`} />
      <path className="line" d={line} pathLength={1} />
    </svg>
  )
}

function Tiles({ view }: { view: api.MaintenanceView }) {
  const host = view.host
  const raw = host && host.diskUsedBytes !== null && host.diskFreeBytes !== null
    ? Math.round(((host.diskUsedBytes * 100) / (host.diskUsedBytes + host.diskFreeBytes)) * 100) / 100
    : null
  const net = host?.diskPercent ?? null
  const growth = view.dbGrowthPerDay
  const last = view.lastJudged
  const lastVerdict = last ? verdictOf(last) : null
  const r = view.reconcile
  const runs = view.retentionFamilies.map((family) => view.retention.find((x) => x.family === family))
  const passed = runs.filter((x) => x && !x.failed).length
  const newestPass = runs.reduce<string | null>((newest, x) => (x && (!newest || x.startedAt > newest) ? x.startedAt : newest), null)
  const diskTone = levelOf(view.alerts, DISK_KINDS)
  return (
    <div className="mt-kpis">
      <Tile tone={diskTone} icon="disk" label="Ổ đĩa" value={percent(net)} className="mt-kpi-disk"
        sub={host === null ? 'chưa có báo cáo máy' : `ổ thật ${percent(raw)} · trống ${gb(host.diskFreeBytes)}`}>
        <Ring net={net} raw={raw} tone={diskTone} />
      </Tile>
      <Tile tone={levelOf(view.alerts, ['db_growth'])} icon="database" label="Cơ sở dữ liệu" value={gb(view.dbBytes)}
        sub={growth === null ? 'chưa đủ báo cáo để tính mức tăng' : growth >= 0 ? `+${gb(growth)} mỗi ngày` : `−${gb(-growth)} mỗi ngày`} />
      <Tile tone={levelOf(view.alerts, COMPACTION_KINDS, 'compaction')} icon="layers" label="Nén sổ cái"
        value={lastVerdict ? capital(lastVerdict.words.split(' — ')[0]) : '—'}
        sub={last ? `${ago(last.endedAt, view.now)} · ${took(last.tookMs)}` : 'chưa có lần nén nào được ghi'} />
      <Tile tone={levelOf(view.alerts, RECONCILE_KINDS)} icon="shield" label="Đối soát"
        value={r ? (r.failed ? 'Không chạy được' : r.clean ? 'Sạch' : `${r.violations} vi phạm`) : '—'}
        sub={r ? `${ago(r.ranAt, view.now)} · ${r.notices} thông báo` : 'chưa lần nào'} />
      <Tile tone={levelOf(view.alerts, RETENTION_KINDS, 'retention')} icon="broom" label="Dọn dữ liệu" value={`${passed}/${runs.length}`}
        sub={newestPass ? `bảng xong · ${ago(newestPass, view.now)}` : 'chưa lượt nào'} />
    </div>
  )
}

const capital = (text: string): string => text.charAt(0).toUpperCase() + text.slice(1)

// ---------- the panels ----------

export function Panel({ icon, title, aside, tone, className, children }: {
  icon: string
  title: string
  aside?: ReactNode
  tone?: Tone
  className?: string
  children: ReactNode
}) {
  return (
    <section className={`mt-panel ${tone && tone !== 'ok' ? tone : ''} ${className ?? ''}`}>
      <header className="mt-panel-head">
        <span className="mt-panel-icon"><Icon name={icon} /></span>
        <h3>{title}</h3>
        {aside && <span className="mt-panel-aside">{aside}</span>}
      </header>
      {children}
    </section>
  )
}

// What fills the disk, as one bar: Docker's parts (the build cache split by what BuildKit can give back), the rest of what is used, and
// the free space as the bar's own ground. Docker's sizes are its own accounting: should they add up to more than df's used, they are
// drawn to scale within it.
function DiskPanel({ view }: { view: api.MaintenanceView }) {
  const shown = useShown()
  const host = view.host
  if (host === null || host.diskBytes === null || host.diskUsedBytes === null) {
    return (
      <Panel icon="disk" title="Ổ đĩa" tone={levelOf(view.alerts, DISK_KINDS)}>
        <p className="mt-empty">Chưa có báo cáo máy nào (không tính lượt chạy thử).</p>
      </Panel>
    )
  }

  const total = host.diskBytes
  const cache = host.buildCacheBytes ?? 0
  const reclaimable = Math.min(cache, host.buildCacheReclaimableBytes ?? 0)
  const docker = [
    { key: 'images', label: 'Ảnh', bytes: host.imagesBytes ?? 0 },
    { key: 'volumes', label: 'Volume', bytes: host.volumesBytes ?? 0 },
    { key: 'cache', label: 'Build cache', bytes: cache - reclaimable },
    { key: 'reclaim', label: 'Cache dọn được', bytes: reclaimable },
    { key: 'containers', label: 'Container', bytes: host.containersBytes ?? 0 },
  ]
  const dockerSum = docker.reduce((sum, part) => sum + part.bytes, 0)
  const scale = dockerSum > host.diskUsedBytes ? host.diskUsedBytes / dockerSum : 1
  const parts = [...docker.map((part) => ({ ...part, bytes: part.bytes * scale })), { key: 'other', label: 'Khác', bytes: Math.max(0, host.diskUsedBytes - dockerSum * scale) }]
  return (
    <Panel icon="disk" title="Ổ đĩa" tone={levelOf(view.alerts, DISK_KINDS)}
      aside={<>{gb(host.diskUsedBytes)} / {gb(total)}</>}>
      <div className="mt-stack" role="img" aria-label={`Ổ ${gb(host.diskUsedBytes)} đã dùng trên ${gb(total)}`}>
        {parts.filter((part) => part.bytes > 0).map((part) => (
          <span key={part.key} className={`mt-seg ${part.key}`} title={`${part.label}: ${gb(part.bytes)}`}
            style={{ width: `${shown ? (part.bytes * 100) / total : 0}%` }} />
        ))}
      </div>
      <ul className="mt-legend">
        {parts.map((part) => (
          <li key={part.key}><span className={`mt-swatch ${part.key}`} />{part.label}<b>{gb(part.bytes)}</b></li>
        ))}
        <li><span className="mt-swatch free" />Còn trống<b>{gb(host.diskFreeBytes)}</b></li>
      </ul>
      <div className="mt-chips">
        <span className="mt-chip">Đo {clock(host.checkedAt)} · {ago(host.checkedAt, view.now)}</span>
        {host.removed.length > 0 && <span className="mt-chip mt-removed" title={host.removed.join(', ')}>Đã dọn: {host.removed.join(', ')}</span>}
        {host.unmeasured.length > 0 && <span className="mt-chip warning">Không đo được: {host.unmeasured.join(', ')}</span>}
      </div>
    </Panel>
  )
}

// How the newest run ended: its length once finished; ended partly (V557: the kinds of round that stopped) or abandoned (left open by an
// attempt that died, found by the next) — never "not finished" for a run that is over.
function runEnd(c: NonNullable<api.MaintenanceView['compaction']>): string {
  if (c.endedAs === 'partly') return `một phần (${c.failedKinds.join(', ')} dừng) · ${minutes(c.startedAt, c.endedAt)}`
  if (c.endedAs === 'abandoned') return 'bỏ dở (lần chạy đã chết)'
  return minutes(c.startedAt, c.finishedAt)
}

function CompactionPanel({ view }: { view: api.MaintenanceView }) {
  const shown = useShown()
  const c = view.compaction
  const last = view.lastJudged
  // Oldest first, as the bars are read; each as tall as it took, against the longest of them.
  const bars = [...view.attempts].reverse()
  const longest = Math.max(1, ...bars.map((a) => a.tookMs))
  return (
    <Panel icon="layers" title="Nén sổ cái (P7b)" tone={levelOf(view.alerts, COMPACTION_KINDS, 'compaction')}
      aside={<span className={`mt-lock ${view.compactionLockHeld ? 'held' : ''}`}>{view.compactionLockHeld ? 'đang có phiên giữ' : 'không ai giữ'}</span>}>
      <dl className="mt-facts">
        <div><dt>Lần thật gần nhất</dt><dd>{last ? `${verdictOf(last).words} · ${ago(last.endedAt, view.now)}` : 'chưa lần nào'}</dd></div>
        <div><dt>Lượt gần nhất</dt><dd>{c ? `${ago(c.startedAt, view.now)} · ${runEnd(c)}` : 'chưa lần nào'}</dd></div>
        <div><dt>Mốc nén</dt><dd>{c ? day(c.cutoff) : '—'}</dd></div>
      </dl>
      {bars.length === 0 ? (
        <p className="mt-empty">Chưa có lần nén nào được ghi.</p>
      ) : (
        <>
          <div className="mt-bars" aria-label={`${bars.length} lần nén gần nhất`}>
            {bars.map((a) => {
              const verdict = verdictOf(a)
              const tone: VerdictTone = judged(a) ? verdict.tone : 'muted'
              return (
                <span key={a.id} className={`mt-bar ${tone}${a.dryRun ? ' dry' : ''}`}
                  title={`${when(a.endedAt)} · ${verdict.words} · ${took(a.tookMs)} · ${a.askedBy}`}
                  style={{ height: `${shown ? 18 + (82 * a.tookMs) / longest : 4}%` }} />
              )
            })}
          </div>
          <ul className="mt-attempts">
            {view.attempts.slice(0, 6).map((a) => {
              const verdict = verdictOf(a)
              // One the page does not judge is never coloured as if it were: a dry run that failed is not red.
              const tone: VerdictTone = judged(a) ? verdict.tone : 'muted'
              const note = [a.dryRun ? 'chạy thử' : '', judged(a) ? '' : 'không xét', a.why ?? ''].filter(Boolean).join(' · ')
              return (
                <li key={a.id} className="mt-attempt">
                  <span className={`mt-badge ${tone}`}>{verdict.words}</span>
                  <span className="mt-attempt-when">{day(a.endedAt)} {clock(a.endedAt)}</span>
                  <span className="mt-attempt-took">{took(a.tookMs)}</span>
                  <span className="mt-attempt-by">{a.askedBy}</span>
                  {note && <span className="mt-attempt-note" title={a.why ?? undefined}>{note}</span>}
                </li>
              )
            })}
          </ul>
        </>
      )}
    </Panel>
  )
}

function NightsPanel({ view }: { view: api.MaintenanceView }) {
  // Oldest first, as a line is read.
  const nights = [...view.hosts].reverse()
  const disk = nights.map((h) => h.diskPercent).filter((value): value is number => value !== null)
  const db = nights.map((h) => h.dbBytes)
  return (
    <Panel icon="tool" title="Các đêm gần đây" className="mt-nights" aside={<>{view.hosts.length} báo cáo</>}>
      <div className="mt-trends">
        <div className="mt-trend">
          <div className="mt-trend-head"><span>Ổ đĩa (trừ cache)</span><b>{percent(disk.length ? disk[disk.length - 1] : null)}</b></div>
          <Spark points={disk} className="disk" />
        </div>
        <div className="mt-trend">
          <div className="mt-trend-head"><span>Cơ sở dữ liệu</span><b>{gb(db.length ? db[db.length - 1] : null)}</b></div>
          <Spark points={db} className="db" />
        </div>
      </div>
      {nights.length > 0 && (
        <div className="mt-axis"><span>{day(nights[0].checkedAt)}</span><span>{day(nights[nights.length - 1].checkedAt)}</span></div>
      )}
    </Panel>
  )
}

function RetentionPanel({ view }: { view: api.MaintenanceView }) {
  return (
    <Panel icon="broom" title="Dọn dữ liệu không tiền" tone={levelOf(view.alerts, RETENTION_KINDS, 'retention')} aside={<>lịch 05:15</>}>
      <ul className="mt-rets">
        {view.retentionFamilies.map((family) => {
          const run = view.retention.find((r) => r.family === family)
          // As the server judges a table: a pass that failed, or none within its time, is worth a look.
          const tone: Tone = !run || run.failed ? 'warning' : 'ok'
          return (
            <li key={family} className="mt-ret-row">
              <span className={`mt-ret-dot ${tone}`} aria-hidden="true" />
              <span className="mt-ret-name">{familyName(family)}<small>{FAMILY_KEEPS[family] ?? ''}</small></span>
              <span className="mt-ret-meta">
                <span>{run ? `${run.rows.toLocaleString('vi-VN')} dòng` : '—'}</span>
                <span>{run ? ago(run.startedAt, view.now) : 'chưa lần nào'}</span>
              </span>
              <span className={`mt-badge ${run ? (run.failed ? 'warning' : 'ok') : 'muted'}`}>{run ? (run.failed ? 'hỏng' : 'xong') : '—'}</span>
            </li>
          )
        })}
      </ul>
    </Panel>
  )
}

function Thresholds({ t }: { t: api.MaintenanceThresholds }) {
  return (
    <details className="mt-thresholds">
      <summary>Ngưỡng cảnh báo</summary>
      <div className="mt-thresholds-body">
        <div>
          <h4 className="urgent">Cần xử lý ngay</h4>
          <ul>
            <li>Ổ (trừ cache) &gt; {decimal(t.diskUrgentPercent)} % · ổ thật &gt; {decimal(t.diskRawUrgentPercent)} %</li>
            <li>Báo cáo máy cũ hơn {decimal(t.reportStaleHours)} giờ</li>
            <li>Nén hỏng · sổ bẩn · hai lần liền xong một phần · {decimal(t.compactionStaleHours)} giờ không nén</li>
            <li>Lượt nén chết (&gt; {decimal(t.compactionDeadAfterMinutes)} phút không ai giữ khoá) hay treo &gt; {decimal(t.compactionStuckHours)} giờ</li>
            <li>Đối soát bẩn hay cũ hơn {decimal(t.reconcileStaleMinutes)} phút</li>
          </ul>
        </div>
        <div>
          <h4 className="warning">Cần xem</h4>
          <ul>
            <li>Ổ (trừ cache) &gt; {decimal(t.diskWarningPercent)} %</li>
            <li>Lần nén gần nhất chỉ xong một phần</li>
            <li>Lượt dọn hỏng hay cũ hơn {decimal(t.retentionStaleHours)} giờ</li>
            <li>CSDL tăng &gt; {gb(t.dbGrowthWarningBytesPerDay)}/ngày</li>
          </ul>
        </div>
      </div>
      <p className="mt-thresholds-note">Lịch (giờ VN): bảo trì máy 04:00 · nén 04:30 · dọn 05:15. Lượt chạy thử và lần nén bị từ chối vì khoá: liệt kê, không xét.</p>
    </details>
  )
}

export default function MaintenancePage({ onExpired }: { onExpired: () => void }) {
  const [view, setView] = useState<api.MaintenanceView | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let alive = true
    // Only the newest read asked is applied: an older one that comes back late never turns a red page green again.
    let asked = 0
    const read = async (): Promise<void> => {
      const mine = ++asked
      let res: Awaited<ReturnType<typeof api.getMaintenance>>
      try {
        res = await api.getMaintenance()
      } catch {
        // The network itself: no answer at all.
        if (alive && mine === asked) setFailed(true)
        return
      }
      if (!alive || mine !== asked) return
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
  const label = failed ? 'Không đọc được' : level === 'urgent' ? 'Cần xử lý ngay' : level === 'warning' ? 'Cần xem' : 'Ổn định'
  return (
    <div className={`mt ${failed ? 'mt-stale' : ''}`}>
      <section className={`mt-hero ${level}`}>
        <div className="mt-hero-mark"><Icon name="tool" /></div>
        <div className="mt-hero-title">
          <span className="mt-kicker">Hệ thống</span>
          <h2>Bảo trì</h2>
          <span className="mt-hero-sub">{view ? `Cập nhật ${clock(view.now)} · tự làm mới mỗi phút` : 'Đang đọc…'}</span>
        </div>
        {(view || failed) && (
          <span className={`mt-pill ${level}`}>
            <span className="mt-dot" />
            {label}
          </span>
        )}
      </section>

      {failed && (
        <p className="mt-alert urgent">
          <Icon name="alert" />
          <span>Không đọc được trang bảo trì{view ? ` — số bên dưới là của lần đọc lúc ${when(view.now)}, có thể đã cũ` : ''}. Trang thử lại mỗi phút.</span>
        </p>
      )}
      {view && !failed && view.alerts.length > 0 && (
        <ul className="mt-alerts">
          {view.alerts.map((alert, i) => (
            <li key={`${alert.kind}-${alert.subject ?? ''}-${i}`} className={`mt-alert ${alert.level}`}>
              <Icon name="alert" />
              <span>{alertWords(alert, view)}</span>
            </li>
          ))}
        </ul>
      )}

      {view && (
        <>
          <Tiles view={view} />
          <div className="mt-panels">
            <DiskPanel view={view} />
            <CompactionPanel view={view} />
            <NightsPanel view={view} />
            <RetentionPanel view={view} />
          </div>
          <Thresholds t={view.thresholds} />
        </>
      )}
    </div>
  )
}
