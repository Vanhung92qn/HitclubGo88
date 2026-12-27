import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { CardOperations as Operations, ReconcileRunLine } from './api'
import CardRoundView from './CardRoundView'
import { ago, clock, gameName, money, who } from './cardGames'

const REFRESH_MS = 10_000

const HOST_STATE: Readonly<Record<number, { text: string; cls: string }>> = {
  0: { text: 'Dừng', cls: 'fail' },
  1: { text: 'Đang phục vụ', cls: 'ok' },
  2: { text: 'Đang nghỉ dần', cls: 'wait' },
}

const WHY: Readonly<Record<string, string>> = {
  quarantined: 'Bị cách ly — chờ người vận hành',
  in_doubt: 'Đang chơi dưới một bàn đã đóng — worker sẽ tự huỷ-hoàn',
  long: 'Đang chơi rất lâu',
}

// game.card_buy_in.refusal (BuyInRefusal).
const REFUSAL: Readonly<Record<number, string>> = {
  1: 'game đóng',
  2: 'bàn không mở',
  3: 'lần ngồi đã kết thúc',
  4: 'đang trong ván',
  5: 'dưới mức mua tối thiểu',
  6: 'vượt mức mua tối đa',
  7: 'không đủ tiền',
}

type Violation = { check: string; subject: number | null; detail: string }
type Notice = { subject: number | null; detail: string }

function parse<T>(json: string): T[] {
  try {
    const value: unknown = JSON.parse(json)
    return Array.isArray(value) ? (value as T[]) : []
  } catch {
    return []
  }
}

// The card tables' own checks of the reconciliation (R1–R4 and the rounds'): what this section cares about most.
const isCardCheck = (check: string): boolean => check.startsWith('Card')

function Run({ run }: { run: ReconcileRunLine }): ReactNode {
  const violations = parse<Violation>(run.violations)
  const notices = parse<Notice>(run.notices)
  const card = violations.filter((v) => isCardCheck(v.check))
  return (
    <details className="replay-seat" open={!run.clean}>
      <summary style={{ cursor: 'pointer', display: 'flex', gap: '.5rem', alignItems: 'center', flexWrap: 'wrap' }}>
        <span className="num">{clock(run.ranAt)}</span>
        {run.failed ? (
          <span className="pill fail">Không chạy được ({run.failed})</span>
        ) : run.clean ? (
          <span className="pill ok">Sạch</span>
        ) : (
          <span className="pill fail">{violations.length} vi phạm{card.length > 0 ? ` · ${card.length} của game bài` : ''}</span>
        )}
        <span className="muted-sm">{money(run.accounts)} tài khoản · {money(run.transactions)} giao dịch · {money(run.entries)} bút toán</span>
        {notices.length > 0 ? <span className="muted-sm">· {notices.length} ghi chú</span> : null}
      </summary>
      {violations.map((v, i) => (
        <div key={`v${i}`} className="muted-sm" style={{ marginTop: '.25rem', color: isCardCheck(v.check) ? 'var(--danger)' : undefined }}>
          <b>{v.check}</b>{v.subject !== null ? ` (#${v.subject})` : ''}: {v.detail}
        </div>
      ))}
      {notices.map((n, i) => (
        <div key={`n${i}`} className="muted-sm" style={{ marginTop: '.25rem' }}>Ghi chú{n.subject !== null ? ` (#${n.subject})` : ''}: {n.detail}</div>
      ))}
    </details>
  )
}

export default function CardOperations({ onExpired }: { onExpired: () => void }): ReactNode {
  const [page, setPage] = useState<Operations | null>(null)
  const [error, setError] = useState('')
  const [open, setOpen] = useState<number | null>(null)

  useEffect(() => {
    let alive = true
    function load(): void {
      api.getCardOperations().then((r) => {
        if (!alive) {
          return
        }
        if (r.ok) {
          setPage(r.value)
          setError('')
        } else if (r.status === 401) {
          onExpired()
        } else {
          setError('Không tải được trang vận hành.')
        }
      })
    }
    load()
    const timer = setInterval(load, REFRESH_MS)
    return () => {
      alive = false
      clearInterval(timer)
    }
  }, [onExpired])

  const at = page?.at ?? ''
  const stranded = (page?.stacks ?? []).filter((s) => s.leftAt !== null)

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Game bài · Vận hành</h1>
          <p className="page-sub reveal d1">
            Máy chủ bàn, ván cần xem (cách ly, kẹt dưới bàn đã đóng, chơi quá lâu), đối soát sổ cái gần nhất, ví bàn đang giữ chip, mua
            chip, báo quây, lịch sử chuyển máy chủ và nhật ký thao tác. Tự làm mới mỗi 10 giây.
          </p>
        </div>
        <div className="page-actions reveal d2">{page ? <span className="live"><span className="live-dot" />Đọc lúc {clock(page.at)}</span> : null}</div>
      </div>

      {error ? <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div> : null}
      {open !== null ? <CardRoundView roundId={open} onClose={() => setOpen(null)} onExpired={onExpired} /> : null}

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Máy chủ bàn</div>
      <div className="table-wrap reveal d1" style={{ marginBottom: '1.25rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Máy chủ</th>
              <th>Trạng thái</th>
              <th style={{ textAlign: 'right' }}>Epoch</th>
              <th>Nhịp tim gần nhất</th>
              <th>Sẵn sàng từ</th>
              <th>Nghỉ dần trước</th>
              <th style={{ textAlign: 'right' }}>Bàn mở</th>
              <th style={{ textAlign: 'right' }}>Ván đang chơi</th>
            </tr>
          </thead>
          <tbody>
            {(page?.hosts ?? []).map((h) => {
              const st = HOST_STATE[h.state] ?? { text: String(h.state), cls: 'wait' }
              return (
                <tr key={h.slot}>
                  <td className="nm">#{h.slot}</td>
                  <td>
                    <span className={`pill ${st.cls}`}>{st.text}</span>
                    {h.suspectAt ? <div className="id">bị nghi chết từ {clock(h.suspectAt)}</div> : null}
                  </td>
                  <td style={{ textAlign: 'right' }} className="num">{h.epoch}</td>
                  <td><span className="muted-sm">{h.heartbeatAt ? `${ago(h.heartbeatAt, at)} trước` : 'chưa từng'}</span></td>
                  <td><span className="muted-sm">{clock(h.readyAt)}</span></td>
                  <td><span className="muted-sm">{h.retireBy ? clock(h.retireBy) : '—'}</span></td>
                  <td style={{ textAlign: 'right' }} className="num">{money(h.openTables)}</td>
                  <td style={{ textAlign: 'right' }} className="num">{money(h.roundsInPlay)}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Ván cần xem ({page?.stuck.length ?? 0})</div>
      <div className="table-wrap reveal d1" style={{ marginBottom: '1.25rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Ván</th>
              <th>Game · bàn</th>
              <th>Vì sao</th>
              <th>Chia lúc</th>
              <th style={{ textAlign: 'right' }}>Ghế</th>
              <th>Máy chủ</th>
            </tr>
          </thead>
          <tbody>
            {(page?.stuck ?? []).map((r) => (
              <tr key={r.roundId} onClick={() => { setOpen(r.roundId); window.scrollTo({ top: 0, behavior: 'smooth' }) }} style={{ cursor: 'pointer' }}>
                <td className="nm">#{r.roundId}</td>
                <td>{gameName(r.gameId)} · bàn #{r.tableId} · {money(r.stake)}</td>
                <td><span className={`pill ${r.why === 'quarantined' ? 'fail' : 'wait'}`}>{WHY[r.why] ?? r.why}</span></td>
                <td><span className="muted-sm">{clock(r.heldAt)} ({ago(r.heldAt, at)})</span></td>
                <td style={{ textAlign: 'right' }} className="num">{r.dealt}</td>
                <td className="num">#{r.hostSlot}</td>
              </tr>
            ))}
            {page && page.stuck.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Không có ván nào cần xem.</td></tr> : null}
          </tbody>
        </table>
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Đối soát sổ cái gần nhất</div>
      <div className="reveal d1" style={{ marginBottom: '1.25rem' }}>
        {(page?.runs ?? []).map((run) => <Run key={run.id} run={run} />)}
        {page && page.runs.length === 0 ? <div className="muted-sm">Chưa có lượt đối soát nào được lưu (worker lưu từ bản có V212; 30 phút một lượt).</div> : null}
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>
        Ví bàn đang giữ chip ({page?.stacks.length ?? 0}{stranded.length > 0 ? `, ${stranded.length} không còn ghế` : ''})
      </div>
      <div className="table-wrap reveal d1" style={{ marginBottom: '1.25rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Người chơi</th>
              <th>Loại</th>
              <th style={{ textAlign: 'right' }}>Chip</th>
              <th>Lần ngồi gần nhất</th>
              <th>Tình trạng</th>
            </tr>
          </thead>
          <tbody>
            {(page?.stacks ?? []).map((s) => {
              const tag = who(s.kind, null)
              return (
                <tr key={s.playerId}>
                  <td><div className="nm">{s.displayName}</div><div className="id">{s.username} · #{s.playerId}</div></td>
                  <td><span className={`tag ${tag.cls}`}>{tag.text}</span></td>
                  <td style={{ textAlign: 'right' }} className="num">{money(s.balance)}</td>
                  <td><span className="muted-sm">{s.gameId ? `${gameName(s.gameId)} · bàn #${s.tableId}` : '—'}{s.seatedAt ? ` · từ ${clock(s.seatedAt)}` : ''}</span></td>
                  <td>
                    {s.leftAt === null
                      ? <span className="pill ok">Đang ngồi</span>
                      : <span className="pill fail">Không còn ghế ({ago(s.leftAt, at)}) — worker trả về ví chính</span>}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Mua chip gần đây</div>
      <div className="table-wrap reveal d1" style={{ marginBottom: '1.25rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Lúc</th>
              <th>Người chơi</th>
              <th>Bàn</th>
              <th style={{ textAlign: 'right' }}>Lần</th>
              <th>Kết quả</th>
            </tr>
          </thead>
          <tbody>
            {(page?.buyIns ?? []).map((b) => {
              const tag = who(b.kind, null)
              return (
                <tr key={`${b.seatRowId}-${b.n}`}>
                  <td><span className="muted-sm">{clock(b.answeredAt)}</span></td>
                  <td><span className={`tag ${tag.cls}`}>{tag.text}</span> {b.displayName}</td>
                  <td>{gameName(b.gameId)} · bàn #{b.tableId} · {money(b.stake)}</td>
                  <td style={{ textAlign: 'right' }} className="num">{b.n}</td>
                  <td>{b.applied ? <span className="pill ok">Đã mua</span> : <span className="pill fail">Từ chối: {REFUSAL[b.refusal ?? 0] ?? b.refusal}</span>}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Báo quây ({page?.reports.length ?? 0})</div>
      <div className="table-wrap reveal d1" style={{ marginBottom: '1.25rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Lúc</th>
              <th>Người báo</th>
              <th>Bàn · ván</th>
              <th>Ai ngồi đâu lúc đó</th>
            </tr>
          </thead>
          <tbody>
            {(page?.reports ?? []).map((r) => (
              <tr key={r.id} onClick={() => { if (r.roundId) { setOpen(r.roundId); window.scrollTo({ top: 0, behavior: 'smooth' }) } }} style={{ cursor: r.roundId ? 'pointer' : undefined }}>
                <td><span className="muted-sm">{clock(r.createdAt)}</span></td>
                <td>{r.reporter} <span className="id">#{r.reporterId}</span></td>
                <td>{gameName(r.gameId)} · bàn #{r.tableId}{r.roundId ? ` · ván #${r.roundId}` : ''}</td>
                <td><code className="muted-sm" style={{ wordBreak: 'break-all' }}>{r.seated}</code></td>
              </tr>
            ))}
            {page && page.reports.length === 0 ? <tr><td colSpan={4} className="tbl-empty">Chưa có báo quây nào.</td></tr> : null}
          </tbody>
        </table>
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Lịch sử chuyển máy chủ bàn</div>
      <div className="table-wrap reveal d1" style={{ marginBottom: '1.25rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Lúc</th>
              <th>Từ → sang</th>
              <th>Hạn nghỉ dần</th>
              <th>Ai chuyển</th>
              <th>Máy chủ dừng</th>
            </tr>
          </thead>
          <tbody>
            {(page?.switches ?? []).map((s) => (
              <tr key={s.id}>
                <td><span className="muted-sm">{clock(s.switchedAt)}</span></td>
                <td className="num">{s.fromSlot === null ? '—' : `#${s.fromSlot}`} → #{s.toSlot}</td>
                <td><span className="muted-sm">{Math.round(s.retireLimitMs / 60000)} phút{s.retireBy ? ` (trước ${clock(s.retireBy)})` : ''}</span></td>
                <td>{s.switchedBy}</td>
                <td className="num">{s.stopped.length > 0 ? s.stopped.map((x) => `#${x}`).join(', ') : '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Nhật ký thao tác game bài</div>
      <div className="table-wrap reveal d1">
        <table className="tbl">
          <thead>
            <tr>
              <th>Lúc</th>
              <th>Ai</th>
              <th>Thao tác</th>
              <th>Đối tượng</th>
              <th>Chi tiết</th>
            </tr>
          </thead>
          <tbody>
            {(page?.audit ?? []).map((e) => (
              <tr key={e.id}>
                <td><span className="muted-sm">{clock(e.occurredAt)}</span></td>
                <td>{e.actor ?? '—'}</td>
                <td><code>{e.action}</code></td>
                <td><span className="muted-sm">{e.target ?? '—'}</span></td>
                <td><code className="muted-sm" style={{ wordBreak: 'break-all' }}>{e.detail ?? ''}</code></td>
              </tr>
            ))}
            {page && page.audit.length === 0 ? <tr><td colSpan={5} className="tbl-empty">Chưa có thao tác nào.</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}
