import { useEffect, useState } from 'react'
import * as api from './api'
import { Icon, Panel, Spark, Tile, ago, clock, day, decimal, gb, levelOf, useShown, when, type Tone } from './Maintenance'
import './maintenance.css'
import './server.css'

// Hệ thống › Máy chủ (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15; the owner, 2026-11-27): what the machine is doing — CPU, memory, swap, load,
// network, disk I/O, every container, the busiest processes — from the sample deploy/scripts/host-sample.py takes every minute
// (report.host_sample), with what they warn of. The look is the page "Bảo trì"'s (its tiles, panels and lines, mt-classes from
// maintenance.css); what is this page's own is sv-prefixed (server.css). The thresholds and the verdict are the server's
// (ServerVerdict): the page draws and words them. Read again every half minute; a read that fails, or a sample gone stale, says so above
// everything and greys what it shows — never green on numbers that are not now.
const POLL_MS = 30000

const RANGES: { key: api.ServerRange; label: string }[] = [
  { key: 'hour', label: '1 giờ' },
  { key: 'day', label: '24 giờ' },
  { key: 'week', label: '7 ngày' },
]

// What each running piece is, in a few words: the containers' names say it only to an engineer.
const SERVICES: [RegExp, string][] = [
  [/^platform-gamehost/, 'Máy chủ game'],
  [/^platform-api/, 'API & đăng nhập'],
  [/^platform-admin/, 'Trang admin'],
  [/^platform-worker/, 'Việc nền (worker)'],
  [/^platform-postgres/, 'Cơ sở dữ liệu'],
  [/^platform-caddy/, 'Cổng web'],
  [/^platform-migrator/, 'Cập nhật cơ sở dữ liệu'],
  [/^live-monitor/, 'Theo dõi Live'],
  [/^live-gost/, 'Proxy Live'],
  [/^(sxx-collector|ae-sexy|b52-vnc|hit-vnc|hit-keeper)/, 'Thu dữ liệu Live'],
]
const serviceOf = (name: string | null): string | null => (name === null ? null : SERVICES.find(([pattern]) => pattern.test(name))?.[1] ?? null)

const RUNNING = new Set(['running', 'restarting', 'paused'])
const STATE_WORDS: Record<string, string> = {
  running: 'đang chạy', restarting: 'khởi động lại', paused: 'tạm dừng', created: 'chưa chạy', exited: 'đã dừng', dead: 'hỏng', removing: 'đang xoá',
}

// ---------- numbers ----------

/** CPU as a share of the whole machine, the way the tile says it. */
function share(milli: number, cores: number): number {
  return (milli * 100) / (cores * 1000)
}

function percentOf(value: number): string {
  return `${value.toLocaleString('vi-VN', { maximumFractionDigits: value < 10 ? 1 : 0 })} %`
}

function rate(bytesPerSecond: number | null): string {
  if (bytesPerSecond === null) return '—'
  if (bytesPerSecond < 1e3) return `${bytesPerSecond} B/s`
  if (bytesPerSecond < 1e6) return `${decimal(bytesPerSecond / 1e3, 1)} KB/s`
  return `${decimal(bytesPerSecond / 1e6, 1)} MB/s`
}

function size(bytes: number | null): string {
  if (bytes === null) return '—'
  return bytes < 1e9 ? `${decimal(bytes / 1e6, 0)} MB` : gb(bytes)
}

function upFor(seconds: number): string {
  if (seconds < 7200) return `${Math.round(seconds / 60)} phút`
  if (seconds < 172800) return `${decimal(seconds / 3600, 0)} giờ`
  return `${decimal(seconds / 86400, 0)} ngày`
}

const loadOf = (hundredths: number): string => decimal(hundredths / 100, 2)

// ---------- what the server warns of, in the owner's words ----------

function alertWords(alert: api.MaintenanceAlert, view: api.ServerView): string {
  const t = view.thresholds
  const p = alert.percent ?? 0
  const amount = alert.amount ?? 0
  switch (alert.kind) {
    case 'no_sample':
      return 'Chưa có số đo nào của máy: lịch chạy host-sample.py chưa cài, hoặc worker chưa nhặt được.'
    case 'sample_stale':
      return `Số đo mới nhất đã cũ ${decimal(amount, 1)} phút (quá ${decimal(t.staleMinutes)}): lịch chạy, script hoặc worker đã dừng.`
    case 'cpu_high':
      return `CPU trung bình ${percentOf(p)} trong ${decimal(t.cpuWindowMinutes)} phút qua (ngưỡng ${decimal(t.cpuWarningPercent)} % · ${decimal(t.cpuUrgentPercent)} %).`
    case 'memory_low':
      return `RAM chỉ còn trống ${percentOf(p)} (ngưỡng ${decimal(t.memoryWarningPercent)} % · ${decimal(t.memoryUrgentPercent)} %).`
    case 'swap_high':
      return `Swap đã dùng ${percentOf(p)} (quá ${decimal(t.swapWarningPercent)} %): máy đang thiếu RAM.`
    case 'load_high':
      return `Tải 15 phút ${decimal(amount)} trên ${view.latest?.cores ?? '?'} nhân (quá ${decimal(t.loadWarningPerCore)} lần số nhân).`
    case 'zombies':
      return `${decimal(amount, 0)} tiến trình zombie (từ ${t.zombiesWarning} là cảnh báo): có container không dọn tiến trình con.`
    case 'container_restarting':
      return `${alert.subject ?? 'Một container'} (${serviceOf(alert.subject) ?? 'container'}) đang khởi động lại liên tục.`
    case 'containers_unmeasured':
      return 'Docker không trả lời lần đo: chưa thấy từng container.'
    case 'unmeasured':
      return alert.subject === 'network' ? 'Không đo được mạng (card của default route).'
        : alert.subject === 'disk_io' ? 'Không đo được đĩa đọc/ghi.'
          : 'Không đọc được CPU/RAM của container đang chạy (cgroup).'
    case 'clock_ahead':
      return `Có số đo ghi giờ trước đồng hồ cơ sở dữ liệu ${decimal(amount, 1)} phút (đồng hồ máy vừa bị chỉnh lùi?): trang bỏ qua chúng.`
    default:
      return alert.words
  }
}

// The tone of what one alert or another is of: urgent above warning above calm.
function toneOf(alerts: api.MaintenanceAlert[], mine: (alert: api.MaintenanceAlert) => boolean): Tone {
  const found = alerts.filter(mine)
  return found.some((a) => a.level === 'urgent') ? 'urgent' : found.length > 0 ? 'warning' : 'ok'
}

const unmeasured = (subject: string) => (alert: api.MaintenanceAlert): boolean => alert.kind === 'unmeasured' && alert.subject === subject

// ---------- the pieces ----------

// One arc: how full, of a hundred.
function Gauge({ value, tone, label }: { value: number | null; tone: Tone; label: string }) {
  const shown = useShown()
  const length = 2 * Math.PI * 32
  const arc = `${shown && value !== null ? (Math.min(100, Math.max(0, value)) / 100) * length : 0} ${length}`
  return (
    <svg className={`mt-ring ${tone}`} viewBox="0 0 80 80" role="img" aria-label={label}>
      <circle className="track" cx="40" cy="40" r="32" />
      <circle className="arc" cx="40" cy="40" r="32" transform="rotate(-90 40 40)" style={{ strokeDasharray: arc }} />
    </svg>
  )
}

function Tiles({ view, sample }: { view: api.ServerView; sample: api.HostSample }) {
  const cpu = share(sample.cpuMilli, sample.cores)
  const recent = view.recentCpuMilli === null ? null : share(view.recentCpuMilli, sample.cores)
  const used = sample.memoryBytes - sample.memoryAvailableBytes
  const usedPercent = (used * 100) / sample.memoryBytes
  const swapUsed = sample.swapBytes - sample.swapFreeBytes
  const cpuTone = levelOf(view.alerts, ['cpu_high'])
  const memoryTone = levelOf(view.alerts, ['memory_low'])
  return (
    <div className="mt-kpis sv-kpis">
      <Tile tone={cpuTone} icon="cpu" label="CPU" value={percentOf(cpu)}
        sub={recent === null ? 'cả máy, phút vừa qua' : `TB ${decimal(view.thresholds.cpuWindowMinutes)} phút ${percentOf(recent)}`}>
        <Gauge value={cpu} tone={cpuTone} label={`CPU ${percentOf(cpu)}`} />
      </Tile>
      <Tile tone={memoryTone} icon="memory" label="RAM" value={percentOf(usedPercent)}
        sub={`${gb(used)} / ${gb(sample.memoryBytes)}`}>
        <Gauge value={usedPercent} tone={memoryTone} label={`RAM đã dùng ${percentOf(usedPercent)}`} />
      </Tile>
      <Tile tone={levelOf(view.alerts, ['swap_high'])} icon="swap" label="Swap" value={size(swapUsed)}
        sub={sample.swapBytes === 0 ? 'không có swap' : `trên ${gb(sample.swapBytes)} · ${percentOf((swapUsed * 100) / sample.swapBytes)}`} />
      <Tile tone={levelOf(view.alerts, ['load_high'])} icon="gauge" label="Tải máy" value={loadOf(sample.load1Hundredths)}
        sub={`15 phút: ${loadOf(sample.load15Hundredths)}`} />
      <Tile tone={toneOf(view.alerts, unmeasured('network'))} icon="network" label="Mạng vào" value={rate(sample.network?.rxBytesPerSecond ?? null)}
        sub={sample.network ? `ra ${rate(sample.network.txBytesPerSecond)} · ${sample.network.interface}` : 'không đo được'} />
      <Tile tone={toneOf(view.alerts, unmeasured('disk_io'))} icon="disk" label="Đĩa ghi" value={rate(sample.diskIo?.writeBytesPerSecond ?? null)}
        sub={sample.diskIo ? `đọc ${rate(sample.diskIo.readBytesPerSecond)}` : 'không đo được'} />
    </div>
  )
}

// A chart of the range: its newest value large, its line, its start and end.
function Chart({ title, now, most, points, className, from, to }: {
  title: string
  now: string
  most?: string
  points: number[]
  className: string
  from: string
  to: string
}) {
  return (
    <div className="mt-trend sv-chart">
      <div className="mt-trend-head">
        <span>{title}</span>
        <b>{now}</b>
      </div>
      {most && <div className="sv-chart-most">{most}</div>}
      <Spark points={points} className={className} />
      <div className="mt-axis"><span>{from}</span><span>{to}</span></div>
    </div>
  )
}

function ChartsPanel({ view, range, onRange, loading }: {
  view: api.ServerView
  range: api.ServerRange
  onRange: (range: api.ServerRange) => void
  loading: boolean
}) {
  const sample = view.latest!
  const points = view.series
  const at = (iso: string) => (range === 'week' ? `${day(iso)} ${clock(iso)}` : clock(iso))
  const from = points.length > 0 ? at(points[0].at) : '—'
  const to = points.length > 0 ? at(points[points.length - 1].at) : '—'
  const cpuMost = points.length > 0 ? Math.max(...points.map((p) => p.cpuMostMilli)) : null
  const known = (values: (number | null)[]) => values.filter((v): v is number => v !== null)
  return (
    <Panel icon="chart" title="Diễn biến" className="sv-wide"
      aside={(
        <span className={`sv-range ${loading ? 'loading' : ''}`} role="group" aria-label="Khoảng thời gian">
          {RANGES.map((r) => (
            <button key={r.key} type="button" className={r.key === range ? 'on' : ''} aria-pressed={r.key === range} onClick={() => onRange(r.key)}>
              {r.label}
            </button>
          ))}
        </span>
      )}>
      <div className="sv-charts">
        <Chart title="CPU" className="sv-cpu" now={percentOf(share(sample.cpuMilli, sample.cores))}
          most={cpuMost === null ? undefined : `cao nhất ${percentOf(share(cpuMost, sample.cores))}`}
          points={points.map((p) => share(p.cpuMilli, sample.cores))} from={from} to={to} />
        <Chart title="RAM đã dùng" className="sv-memory" now={gb(sample.memoryBytes - sample.memoryAvailableBytes)}
          points={points.map((p) => p.memoryUsedBytes)} from={from} to={to} />
        <Chart title="Mạng vào" className="sv-network" now={rate(sample.network?.rxBytesPerSecond ?? null)}
          points={known(points.map((p) => p.netRxBytesPerSecond))} from={from} to={to} />
        <Chart title="Đĩa ghi" className="sv-disk" now={rate(sample.diskIo?.writeBytesPerSecond ?? null)}
          points={known(points.map((p) => p.diskWriteBytesPerSecond))} from={from} to={to} />
      </div>
    </Panel>
  )
}

function ContainersPanel({ view, sample }: { view: api.ServerView; sample: api.HostSample }) {
  const shown = useShown()
  const tone = toneOf(view.alerts, (a) => a.kind === 'container_restarting' || a.kind === 'containers_unmeasured' || unmeasured('cgroup')(a))
  if (sample.containers === null) {
    return (
      <Panel icon="box" title="Dịch vụ (container)" tone={tone}>
        <p className="mt-empty">Docker không trả lời lần đo này: chưa thấy từng container.</p>
      </Panel>
    )
  }

  const running = sample.containers.filter((c) => RUNNING.has(c.state))
  const stopped = sample.containers.filter((c) => !RUNNING.has(c.state))
  const busiest = Math.max(1, ...running.map((c) => c.cpuMilli ?? 0))
  return (
    <Panel icon="box" title="Dịch vụ (container)" tone={tone} aside={<>{running.length} đang chạy</>}>
      <ul className="sv-rows">
        {running.map((c) => {
          const cpu = c.cpuMilli === null ? null : share(c.cpuMilli, sample.cores)
          return (
            <li key={c.name} className={`sv-row ${c.state === 'running' ? 'ok' : c.state === 'restarting' ? 'urgent' : 'warning'}`}>
              <span className="sv-dot" aria-hidden="true" />
              <span className="sv-name">
                {serviceOf(c.name) ?? c.name}
                <small>{c.name}{c.state !== 'running' ? ` · ${STATE_WORDS[c.state] ?? c.state}` : ''}</small>
              </span>
              <span className="sv-meter" title="CPU, phần của cả máy">
                <span className="sv-bar"><span className="sv-fill cpu" style={{ width: `${shown && c.cpuMilli !== null ? (c.cpuMilli * 100) / busiest : 0}%` }} /></span>
                <b>{cpu === null ? '—' : percentOf(cpu)}</b>
              </span>
              <span className="sv-meter" title="RAM, phần của cả máy">
                <span className="sv-bar"><span className="sv-fill memory" style={{ width: `${shown && c.memoryBytes !== null ? (c.memoryBytes * 100) / sample.memoryBytes : 0}%` }} /></span>
                <b>{size(c.memoryBytes)}</b>
              </span>
            </li>
          )
        })}
      </ul>
      {stopped.length > 0 && (
        <div className="mt-chips">
          {stopped.map((c) => <span key={c.name} className="mt-chip sv-stopped" title={STATE_WORDS[c.state] ?? c.state}>{c.name}</span>)}
        </div>
      )}
    </Panel>
  )
}

function ProcessesPanel({ view, sample }: { view: api.ServerView; sample: api.HostSample }) {
  const [by, setBy] = useState<'cpu' | 'memory'>('cpu')
  const rows = [...sample.top]
    .sort((a, b) => (by === 'cpu' ? b.cpuMilli - a.cpuMilli || b.memoryBytes - a.memoryBytes : b.memoryBytes - a.memoryBytes || b.cpuMilli - a.cpuMilli))
    .slice(0, 10)
  return (
    <Panel icon="list" title="Tiến trình ăn nhiều nhất" tone={levelOf(view.alerts, ['zombies'])}
      aside={(
        <span className="sv-range" role="group" aria-label="Xếp theo">
          <button type="button" className={by === 'cpu' ? 'on' : ''} aria-pressed={by === 'cpu'} onClick={() => setBy('cpu')}>CPU</button>
          <button type="button" className={by === 'memory' ? 'on' : ''} aria-pressed={by === 'memory'} onClick={() => setBy('memory')}>RAM</button>
        </span>
      )}>
      <ul className="sv-procs">
        {rows.map((p) => (
          <li key={`${p.name}|${p.container ?? ''}`} className="sv-proc">
            <span className="sv-proc-name">
              {p.name}{p.count > 1 && <em>×{p.count}</em>}
              <small>{p.container === null ? 'trên máy' : serviceOf(p.container) ?? p.container}</small>
            </span>
            <span className={`sv-proc-cpu ${by === 'cpu' ? 'lead' : ''}`}>{percentOf(share(p.cpuMilli, sample.cores))}</span>
            <span className={`sv-proc-mem ${by === 'memory' ? 'lead' : ''}`}>{size(p.memoryBytes)}</span>
          </li>
        ))}
      </ul>
      <p className="sv-proc-foot">{sample.processes} tiến trình · {sample.zombies} zombie · CPU tính theo phần của cả máy ({sample.cores} nhân)</p>
    </Panel>
  )
}

function Thresholds({ t }: { t: api.ServerThresholds }) {
  return (
    <details className="mt-thresholds">
      <summary>Ngưỡng cảnh báo</summary>
      <div className="mt-thresholds-body">
        <div>
          <h4 className="urgent">Cần xử lý ngay</h4>
          <ul>
            <li>Không có số đo mới trong {decimal(t.staleMinutes)} phút</li>
            <li>CPU trung bình {decimal(t.cpuWindowMinutes)} phút quá {decimal(t.cpuUrgentPercent)} %</li>
            <li>RAM trống dưới {decimal(t.memoryUrgentPercent)} %</li>
            <li>Container khởi động lại liên tục</li>
          </ul>
        </div>
        <div>
          <h4 className="warning">Cần xem</h4>
          <ul>
            <li>CPU trung bình {decimal(t.cpuWindowMinutes)} phút quá {decimal(t.cpuWarningPercent)} %</li>
            <li>RAM trống dưới {decimal(t.memoryWarningPercent)} % · swap dùng quá {decimal(t.swapWarningPercent)} %</li>
            <li>Tải 15 phút quá {decimal(t.loadWarningPerCore)} lần số nhân · từ {t.zombiesWarning} zombie</li>
            <li>Docker không trả lời lần đo</li>
          </ul>
        </div>
      </div>
      <p className="mt-thresholds-note">Số đo mỗi phút (script trên máy, cron), giữ 7 ngày. CPU tính trung bình cả phút, không phải một khoảnh khắc.</p>
    </details>
  )
}

export default function ServerPage({ onExpired }: { onExpired: () => void }) {
  const [range, setRange] = useState<api.ServerRange>('hour')
  const [view, setView] = useState<api.ServerView | null>(null)
  const [failed, setFailed] = useState(false)
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    let alive = true
    // Only the newest read asked is applied: an older one that comes back late never turns a red page green again.
    let asked = 0
    const read = async (): Promise<void> => {
      const mine = ++asked
      let res: Awaited<ReturnType<typeof api.getServer>>
      try {
        res = await api.getServer(range)
      } catch {
        if (alive && mine === asked) setFailed(true)
        return
      } finally {
        if (alive && mine === asked) setLoading(false)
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
    setLoading(true)
    void read()
    const timer = window.setInterval(() => void read(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(timer)
    }
  }, [range, onExpired])

  const sample = view?.latest ?? null
  // Numbers that are not now are never shown green: a read that failed, or a sample gone stale.
  const stale = failed || (view?.alerts.some((a) => a.kind === 'sample_stale') ?? false)
  const level: Tone = failed ? 'urgent' : view ? levelOf(view.alerts) : 'ok'
  const label = failed ? 'Không đọc được' : level === 'urgent' ? 'Cần xử lý ngay' : level === 'warning' ? 'Cần xem' : 'Ổn định'
  return (
    <div className={`mt sv ${stale ? 'mt-stale' : ''}`}>
      <section className={`mt-hero ${level}`}>
        <div className="mt-hero-mark"><Icon name="server" /></div>
        <div className="mt-hero-title">
          <span className="mt-kicker">Hệ thống</span>
          <h2>Máy chủ</h2>
          <span className="mt-hero-sub">
            {sample && view
              ? `Số đo lúc ${clock(sample.takenAt)} (${ago(sample.takenAt, view.now)}) · ${sample.cores} nhân · ${gb(sample.memoryBytes)} RAM · chạy ${upFor(sample.uptimeSeconds)}`
              : view ? 'Chưa có số đo' : 'Đang đọc…'}
          </span>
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
          <span>Không đọc được số đo máy chủ{view ? ` — số bên dưới là của lần đọc lúc ${when(view.now)}, có thể đã cũ` : ''}. Trang thử lại mỗi nửa phút.</span>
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

      {view && sample && (
        <>
          <Tiles view={view} sample={sample} />
          <div className="mt-panels">
            <ChartsPanel view={view} range={range} onRange={setRange} loading={loading} />
            <ContainersPanel view={view} sample={sample} />
            <ProcessesPanel view={view} sample={sample} />
          </div>
          <Thresholds t={view.thresholds} />
        </>
      )}
    </div>
  )
}
