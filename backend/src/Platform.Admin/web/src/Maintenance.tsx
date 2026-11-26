import { useEffect, useState } from 'react'
import * as api from './api'
import './maintenance.css'

// Hệ thống › Bảo trì (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, §7.8, step 15; the owner chose this page as the alert channel, Q9): what the
// VPS's nightly maintenance saw (deploy/scripts/maintenance.sh → report.host_check), the database's size, and the newest runs of the
// ledger's compaction (P7b), the reconciliation and the data retention — with what they warn of. The thresholds are the server's
// (MaintenanceVerdict): the page only words them. Read again every minute. Classes all mt-prefixed: the SPA's CSS is global.
const POLL_MS = 60000

const FAMILIES: Record<string, string> = {
  chat_message: 'Chat Tài Xỉu (7 ngày)',
  live_round: 'Gương ván Dealer (30 ngày)',
  lode_sheet_fetch: 'Nhật ký đọc kết quả Lô Đề (30 ngày)',
}

function when(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString('vi-VN', { hour12: false }) : '—'
}

function ago(iso: string | null, now: string): string {
  if (!iso) return 'chưa lần nào'
  const seconds = Math.max(0, Math.round((new Date(now).getTime() - new Date(iso).getTime()) / 1000))
  if (seconds < 90) return `${seconds} giây trước`
  if (seconds < 5400) return `${Math.round(seconds / 60)} phút trước`
  if (seconds < 172800) return `${(seconds / 3600).toFixed(1).replace('.', ',')} giờ trước`
  return when(iso)
}

function gb(bytes: number | null): string {
  if (bytes === null) return '—'
  return `${(bytes / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: bytes < 1e10 ? 2 : 1 })} GB`
}

function percent(value: number | null): string {
  return value === null ? '—' : `${value.toLocaleString('vi-VN', { maximumFractionDigits: 1, minimumFractionDigits: 1 })} %`
}

function minutes(from: string, to: string | null): string {
  if (!to) return 'chưa xong'
  const seconds = Math.max(0, Math.round((new Date(to).getTime() - new Date(from).getTime()) / 1000))
  return seconds < 120 ? `${seconds} giây` : `${Math.round(seconds / 60)} phút`
}

// What an alert says, in the page's words: the server says which (kind, subject) and the number it is told from (amount).
function alertWords(alert: api.MaintenanceAlert): string {
  const amount = alert.amount ?? 0
  switch (alert.kind) {
    case 'disk':
      return `Ổ đĩa đã dùng ${percent(alert.percent)} (đã trừ phần build cache BuildKit lấy lại được) — ${alert.level === 'urgent' ? 'quá 85 %' : 'quá 70 %'}.`
    case 'unmeasured':
      return alert.subject === 'docker'
        ? 'Lần bảo trì gần nhất không đo được Docker (ảnh, volume, build cache): ổ tính cả build cache.'
        : 'Lần bảo trì gần nhất không đo được ổ đĩa.'
    case 'no_report':
      return 'Chưa có báo cáo máy nào: maintenance.sh chưa chạy lần nào (cron chưa cài?).'
    case 'stale_report':
      return `Báo cáo máy gần nhất đã ${amount.toFixed(1).replace('.', ',')} giờ (quá 26 giờ): xem cron của user deploy và worker.`
    case 'compaction_stuck':
      return `Lượt nén sổ cái (P7b) gần nhất đã chạy ${amount.toFixed(1).replace('.', ',')} giờ mà chưa xong.`
    case 'compaction_stale':
      return 'Không có lượt nén sổ cái (P7b) nào bắt đầu trong 26 giờ qua (lịch 04:30).'
    case 'reconcile_dirty':
      return `Lượt đối soát gần nhất không sạch: ${amount} vi phạm.`
    case 'reconcile_failed':
      return `Lượt đối soát gần nhất không chạy được (${alert.subject ?? 'lỗi'}).`
    case 'reconcile_stale':
      return 'Không có lượt đối soát nào trong 15 phút qua.'
    case 'retention_failed':
      return `Lượt dọn "${FAMILIES[alert.subject ?? ''] ?? alert.subject}" gần nhất hỏng.`
    case 'retention_stale':
      return `Không có lượt dọn "${FAMILIES[alert.subject ?? ''] ?? alert.subject}" nào trong 26 giờ qua (lịch 05:15).`
    case 'db_growth':
      return `Cơ sở dữ liệu tăng ${gb(amount)} mỗi ngày (quá 0,5 GB/ngày).`
    default:
      return alert.words
  }
}

function Level({ level }: { level: 'ok' | 'warning' | 'urgent' }) {
  const label = level === 'urgent' ? 'Cần xử lý ngay' : level === 'warning' ? 'Cần xem' : 'Ổn định'
  return (
    <span className={`mt-pill ${level}`}>
      <span className="mt-dot" />
      {label}
    </span>
  )
}

function levelOf(alerts: api.MaintenanceAlert[], kinds?: string[]): 'ok' | 'warning' | 'urgent' {
  const mine = kinds ? alerts.filter((a) => kinds.includes(a.kind)) : alerts
  if (mine.some((a) => a.level === 'urgent')) return 'urgent'
  return mine.length > 0 ? 'warning' : 'ok'
}

function DiskCard({ view }: { view: api.MaintenanceView }) {
  const host = view.host
  const level = levelOf(view.alerts, ['disk', 'unmeasured', 'no_report', 'stale_report'])
  const raw = host && host.diskBytes !== null && host.diskUsedBytes !== null && host.diskFreeBytes !== null
    ? (host.diskUsedBytes * 100) / (host.diskUsedBytes + host.diskFreeBytes)
    : null
  const net = host?.diskPercent ?? null
  return (
    <section className={`mt-card ${level === 'ok' ? '' : level}`}>
      <h3 className="mt-h3">
        Ổ đĩa (nơi Docker giữ dữ liệu)
        <Level level={level} />
      </h3>
      {host === null ? (
        <p className="mt-dim">Chưa có báo cáo máy nào.</p>
      ) : (
        <>
          <div className="mt-big">
            {percent(net)}
            <small>đã trừ build cache lấy lại được · theo df {percent(raw)}</small>
          </div>
          <div className="mt-gauge" role="img" aria-label={`Ổ đã dùng ${percent(net)}`}>
            {raw !== null && <span className="mt-gauge-raw" style={{ width: `${Math.min(100, raw)}%` }} />}
            {net !== null && <span className={`mt-gauge-net ${net > 85 ? 'urgent' : net > 70 ? 'warning' : ''}`} style={{ width: `${Math.min(100, net)}%` }} />}
            <span className="mt-mark" style={{ left: '70%' }} />
            <span className="mt-mark" style={{ left: '85%' }} />
          </div>
          <div className="mt-scale">
            <span>0</span>
            <span>70 % · 85 %</span>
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
            Đo lúc {when(host.checkedAt)} ({ago(host.checkedAt, view.now)}){host.dryRun ? ' — lượt chạy thử, không xoá gì' : ''}.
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
  return (
    <section className={`mt-card ${level === 'ok' ? '' : level}`}>
      <h3 className="mt-h3">
        Cơ sở dữ liệu
        <Level level={level} />
      </h3>
      <div className="mt-big">
        {gb(view.dbBytes)}
        <small>{view.dbGrowthPerDay === null ? 'chưa đủ báo cáo để tính mức tăng' : `tăng ${gb(view.dbGrowthPerDay)}/ngày`}</small>
      </div>
      <Spark points={points} />
      <p className="mt-hint">Cỡ đọc bằng pg_database_size() lúc mở trang; đường là cỡ lúc mỗi báo cáo máy (tối đa 14 đêm).</p>
    </section>
  )
}

function RunsCard({ view }: { view: api.MaintenanceView }) {
  const c = view.compaction
  const r = view.reconcile
  const level = levelOf(view.alerts, ['compaction_stuck', 'compaction_stale', 'reconcile_dirty', 'reconcile_failed', 'reconcile_stale'])
  return (
    <section className={`mt-card ${level === 'ok' ? '' : level}`}>
      <h3 className="mt-h3">
        Nén sổ cái và đối soát
        <Level level={level} />
      </h3>
      <dl className="mt-facts">
        <div><dt>Nén P7b gần nhất</dt><dd>{c ? ago(c.startedAt, view.now) : 'chưa lần nào'}</dd></div>
        <div><dt>Thời gian</dt><dd>{c ? minutes(c.startedAt, c.finishedAt) : '—'}</dd></div>
        <div><dt>Mốc nén</dt><dd>{c ? when(c.cutoff) : '—'}</dd></div>
        <div><dt>Người chạy</dt><dd className="mt-mono">{c ? c.startedBy : '—'}</dd></div>
        <div><dt>Đối soát gần nhất</dt><dd>{r ? ago(r.ranAt, view.now) : 'chưa lần nào'}</dd></div>
        <div><dt>Kết quả</dt><dd>{r ? (r.failed ? `không chạy được (${r.failed})` : r.clean ? 'sạch' : `${r.violations} vi phạm`) : '—'}</dd></div>
        <div><dt>Thông báo</dt><dd>{r ? r.notices : '—'}</dd></div>
      </dl>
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
              <th>Lượt gần nhất</th>
              <th className="num">Dòng</th>
              <th>Kết quả</th>
            </tr>
          </thead>
          <tbody>
            {Object.keys(FAMILIES).map((family) => {
              const run = view.retention.find((r) => r.family === family)
              return (
                <tr key={family}>
                  <td>{FAMILIES[family]}</td>
                  <td>{run ? ago(run.startedAt, view.now) : 'chưa lần nào'}</td>
                  <td className="num">{run ? run.rows.toLocaleString('vi-VN') : '—'}</td>
                  <td>{run ? (run.failed ? `hỏng (${run.failed})` : run.dryRun ? 'chạy thử' : 'xong') : '—'}</td>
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
      <h3 className="mt-h3">Báo cáo máy gần đây</h3>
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
      const res = await api.getMaintenance()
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

  const level = view ? levelOf(view.alerts) : 'ok'
  return (
    <div className="mt">
      <section className={`mt-card mt-hero ${level === 'ok' ? '' : level}`}>
        <div className="mt-ptitle">
          <div>
            <span className="mt-kicker">Hệ thống</span>
            <h2>Bảo trì</h2>
          </div>
          {view && <Level level={level} />}
        </div>
        {failed && <p className="mt-dim">Không đọc được trang bảo trì — thử lại sau một phút.</p>}
        {view === null ? (
          !failed && <p className="mt-dim">Đang đọc…</p>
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
                <span>{alertWords(alert)}</span>
              </li>
            ))}
          </ul>
        )}
        {view && (
          <p className="mt-hint">
            Bảo trì chạy mỗi đêm 04:00 (giờ VN) trên máy chủ: đo ổ và Docker, dọn container chụp có nhãn platform.scratch=1 quá 7 ngày, không
            đụng build cache và ảnh. Ngưỡng: ổ quá 70 % là cần xem, quá 85 % là cần xử lý; báo cáo máy cũ hơn 26 giờ, đối soát bẩn hay cũ hơn
            15 phút là cần xử lý.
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
          <HostsCard view={view} />
        </>
      )}
    </div>
  )
}
