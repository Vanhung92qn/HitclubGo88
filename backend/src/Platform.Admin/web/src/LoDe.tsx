import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'

// Lô Đề's admin page (docs/THIET-KE-LO-DE.md §20): the board of Lô Đề (302, the state's results) or Lô Đề Nhanh (303) over a
// span of business days, and 303's set result — for a stream's draw on sale, its special prize (every other number drawn at the
// close) or its whole sheet. 302's results are never set (the owner, 2026-10-28).

const GAMES = [
  { id: 302, name: 'Lô Đề' },
  { id: 303, name: 'Lô Đề Nhanh' },
] as const

const STREAMS: Record<string, string> = { '60': '1 phút', '180': '3 phút', '300': '5 phút' }

const SOURCES: Record<number, string> = { 1: 'Máy quay', 2: 'Admin đặt', 3: 'Auto thua', 4: 'Hai nguồn', 5: 'Xác nhận tay' }

const OVERRIDE: Record<number, string> = { 1: 'Chờ áp', 2: 'Đã áp', 3: 'Đã huỷ' }

const POLL_MS = 3000

// The business day (Asia/Ho_Chi_Minh, UTC+7 all year) of an instant, yyyy-MM-dd.
function businessDay(at: number): string {
  return new Date(at + 7 * 3600 * 1000).toISOString().slice(0, 10)
}

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function Net({ value }: { value: number }): ReactNode {
  return <span style={{ color: value >= 0 ? 'var(--success)' : 'var(--danger)' }}>{value >= 0 ? '+' : ''}{money(value)}</span>
}

export default function LoDe({ onExpired }: { onExpired: () => void }): ReactNode {
  const [game, setGame] = useState<number>(303)
  const [from, setFrom] = useState(() => businessDay(Date.now()))
  const [to, setTo] = useState(() => businessDay(Date.now()))
  const [board, setBoard] = useState<api.LoDeBoard | null>(null)
  const [skew, setSkew] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [reload, setReload] = useState(0)

  useEffect(() => {
    let alive = true
    async function load(): Promise<void> {
      const result = await api.getLoDeBoard(game, from, to)
      if (!alive) {
        return
      }
      if (result.ok) {
        setBoard(result.value)
        setSkew(Date.parse(result.value.now) - Date.now())
        setError('')
      } else if (result.status === 401) {
        onExpired()
      } else {
        setError(result.error === 'bad_request' ? 'Khoảng ngày không hợp lệ (tối đa 62 ngày).' : 'Không tải được bảng Lô Đề.')
      }
    }
    void load()
    const timer = window.setInterval(() => void load(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(timer)
    }
  }, [game, from, to, reload, onExpired])

  useEffect(() => {
    const tick = window.setInterval(() => setNow(Date.now()), 500)
    return () => window.clearInterval(tick)
  }, [])

  const t = board?.totals
  const net = t ? t.cost - t.returned : 0

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Lô Đề</h1>
          <p className="page-sub reveal d1">
            Thống kê vé theo ngày nghiệp vụ (giờ Việt Nam): số kỳ đã quyết toán, vé, tiền cược, tiền trả, phần nhà cái. Lô Đề Nhanh có
            thêm chỉnh kết quả cho kỳ đang bán của mỗi dòng (chỉ áp khi đăng ký đóng; ưu tiên hơn auto thua). Lô Đề thường theo kết quả
            nhà nước — không chỉnh.
          </p>
        </div>
      </div>

      <div className="card card-pad reveal d1" style={{ display: 'flex', gap: '0.75rem', flexWrap: 'wrap', alignItems: 'center', marginBottom: '1rem' }}>
        {GAMES.map((g) => (
          <button key={g.id} type="button" className={g.id === game ? 'btn primary sm' : 'btn ghost sm'} onClick={() => setGame(g.id)}>
            {g.name} #{g.id}
          </button>
        ))}
        <label>Từ <input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></label>
        <label>Đến <input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></label>
      </div>

      {error ? <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div> : null}
      {notice ? <div className="card card-pad reveal" style={{ marginBottom: '1rem' }} role="status">{notice}</div> : null}

      {t ? (
        <div className="card card-pad reveal d2" style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '0.75rem', marginBottom: '1rem' }}>
          <Stat label="Kỳ đã quyết toán" value={money(t.draws)} />
          <Stat label="Vé" value={money(t.tickets)} />
          <Stat label="Người chơi" value={money(t.players)} />
          <Stat label="Tiền cược" value={money(t.cost)} />
          <Stat label="Tiền trả" value={money(t.returned)} />
          <Stat label="Nhà cái" value={<Net value={net} />} />
          <Stat label="Vé đang chờ" value={`${money(t.waitingTickets)} · ${money(t.waitingCost)}`} />
          <Stat label="Vé huỷ-hoàn" value={`${money(t.voidedTickets)} · ${money(t.voidedCost)}`} />
        </div>
      ) : null}

      {game === 303 && board ? (
        <SetResult board={board} now={now + skew} onExpired={onExpired} onDone={(text) => { setNotice(text); setReload((x) => x + 1) }} onError={setError} />
      ) : null}

      {board ? (
        <>
          <Section title="Theo loại cược">
            <table className="tbl">
              <thead><tr><th>Loại</th><th>Vé</th><th>Tiền cược</th><th>Tiền trả</th><th>Nhà cái</th></tr></thead>
              <tbody>
                {board.kinds.map((k) => (
                  <tr key={k.betKind}><td>{k.name ?? `Loại ${k.betKind}`}</td><td>{money(k.tickets)}</td><td>{money(k.cost)}</td><td>{money(k.returned)}</td><td><Net value={k.cost - k.returned} /></td></tr>
                ))}
              </tbody>
            </table>
          </Section>

          <Section title={game === 303 ? 'Theo dòng kỳ' : 'Theo đài'}>
            <table className="tbl">
              <thead><tr><th>{game === 303 ? 'Dòng' : 'Đài'}</th><th>Kỳ</th><th>Vé</th><th>Tiền cược</th><th>Tiền trả</th><th>Nhà cái</th></tr></thead>
              <tbody>
                {board.streams.map((s) => (
                  <tr key={s.stream}><td>{game === 303 ? STREAMS[s.stream] ?? s.stream : s.name ?? s.stream}</td><td>{money(s.draws)}</td><td>{money(s.tickets)}</td><td>{money(s.cost)}</td><td>{money(s.returned)}</td><td><Net value={s.cost - s.returned} /></td></tr>
                ))}
              </tbody>
            </table>
          </Section>

          <Section title="Người chơi thắng / thua nhiều nhất">
            <table className="tbl">
              <thead><tr><th>Người chơi</th><th>Vé</th><th>Tiền cược</th><th>Tiền trả</th><th>Lãi / lỗ</th></tr></thead>
              <tbody>
                {board.players.map((p) => (
                  <tr key={p.id}>
                    <td>{p.name} <span className="id">@{p.username} #{p.id}</span>{p.test ? <span className="pill wait" style={{ marginLeft: 6 }}>TEST</span> : null}{p.label ? <span className="pill" style={{ marginLeft: 6 }}>{p.label}</span> : null}</td>
                    <td>{money(p.tickets)}</td><td>{money(p.cost)}</td><td>{money(p.returned)}</td><td><Net value={p.returned - p.cost} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </Section>

          <Section title="Kỳ quyết toán gần nhất">
            <table className="tbl">
              <thead><tr><th>Kỳ</th><th>{game === 303 ? 'Dòng' : 'Đài'}</th><th>ĐB</th><th>Kết quả từ</th><th>Vé</th><th>Tiền cược</th><th>Tiền trả</th><th>Nhà cái</th></tr></thead>
              <tbody>
                {board.recent.map((r) => (
                  <tr key={`${r.stream}-${r.drawKey}`}>
                    <td>{r.drawKey}</td><td>{game === 303 ? STREAMS[r.stream] ?? r.stream : r.stream}</td><td>{r.special ?? '—'}</td>
                    <td><span className={`pill ${r.from === 2 || r.from === 3 ? 'wait' : 'ok'}`}>{r.from ? SOURCES[r.from] ?? r.from : '—'}</span></td>
                    <td>{money(r.tickets)}</td><td>{money(r.cost)}</td><td>{money(r.returned)}</td><td><Net value={r.cost - r.returned} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </Section>

          {game === 303 ? (
            <Section title="Lệnh chỉnh kết quả gần nhất">
              <table className="tbl">
                <thead><tr><th>Dòng</th><th>Kỳ</th><th>ĐB</th><th>Cả bảng</th><th>Trạng thái</th><th>Người đặt</th><th>Lúc</th><th>Ghi chú / lý do</th></tr></thead>
                <tbody>
                  {board.overrides.map((o, i) => (
                    <tr key={i}>
                      <td>{STREAMS[o.stream] ?? o.stream}</td><td>{o.drawKey}</td><td>{o.special}</td><td>{o.whole ? 'Có' : 'Không'}</td>
                      <td><span className={`pill ${o.status === 2 ? 'ok' : o.status === 1 ? 'wait' : 'fail'}`}>{OVERRIDE[o.status] ?? o.status}</span></td>
                      <td>{o.createdBy}</td><td>{new Date(o.createdAt).toLocaleString('vi-VN')}</td><td>{o.reason ?? o.note ?? ''}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </Section>
          ) : null}
        </>
      ) : null}
    </>
  )
}

function Stat({ label, value }: { label: string; value: ReactNode }): ReactNode {
  return (
    <div>
      <div className="id">{label}</div>
      <div className="nm" style={{ fontSize: '1.25rem' }}>{value}</div>
    </div>
  )
}

function Section({ title, children }: { title: string; children: ReactNode }): ReactNode {
  return (
    <div className="reveal d2" style={{ marginBottom: '1rem' }}>
      <h2 className="page-sub" style={{ margin: '0.5rem 0' }}>{title}</h2>
      <div className="table-wrap">{children}</div>
    </div>
  )
}

// 303's draws on sale, a set result for each: its special prize (five digits), or its whole sheet (the North's 27 numbers,
// the special first, separated by spaces or commas).
function SetResult({ board, now, onExpired, onDone, onError }: {
  board: api.LoDeBoard
  now: number
  onExpired: () => void
  onDone: (text: string) => void
  onError: (text: string) => void
}): ReactNode {
  const [special, setSpecial] = useState<Record<string, string>>({})
  const [whole, setWhole] = useState<Record<string, string>>({})
  const [note, setNote] = useState<Record<string, string>>({})
  const [busy, setBusy] = useState<string | null>(null)

  async function set(stream: string): Promise<void> {
    const sp = (special[stream] ?? '').trim()
    const numbers = (whole[stream] ?? '').trim()
    const sheet = numbers ? numbers.split(/[\s,]+/).filter((n) => n.length > 0) : null
    if (!/^\d{5}$/.test(sp)) {
      onError('ĐB phải là 5 chữ số.')
      return
    }
    if (sheet && (sheet.length !== 27 || sheet[0] !== sp)) {
      onError('Cả bảng phải đủ 27 số của miền Bắc, số đầu là ĐB.')
      return
    }
    setBusy(stream)
    const result = await api.setLoDeResult(stream, sp, sheet, note[stream]?.trim() || null)
    setBusy(null)
    if (result.ok) {
      onError('')
      onDone(`Đã đặt ĐB ${sp} cho kỳ ${result.value.drawKey ?? ''} (dòng ${STREAMS[stream] ?? stream}).`)
    } else if (result.status === 401) {
      onExpired()
    } else if (result.error === 'forbidden') {
      onError('Cần quyền Super Admin để chỉnh kết quả.')
    } else if (result.error === 'closed') {
      onError('Kỳ của dòng này đã/sắp đóng — đặt lại cho kỳ kế.')
    } else if (result.error === 'disabled') {
      onError('Đăng ký công khai đang mở: chỉnh kết quả bị khoá.')
    } else {
      onError('Số không hợp lệ.')
    }
  }

  async function clear(stream: string): Promise<void> {
    setBusy(stream)
    const result = await api.clearLoDeResult(stream)
    setBusy(null)
    if (result.ok) {
      onDone(result.value ? `Đã huỷ lệnh của dòng ${STREAMS[stream] ?? stream}.` : 'Dòng này không có lệnh chờ.')
    } else if (result.status === 401) {
      onExpired()
    } else {
      onError(result.error === 'forbidden' ? 'Cần quyền Super Admin.' : 'Không huỷ được lệnh.')
    }
  }

  return (
    <div className="reveal d2" style={{ marginBottom: '1rem' }}>
      <h2 className="page-sub" style={{ margin: '0.5rem 0' }}>Chỉnh kết quả — kỳ đang bán</h2>
      <div className="table-wrap">
        <table className="tbl">
          <thead><tr><th>Dòng</th><th>Kỳ</th><th>Đóng sau</th><th>Vé · tiền</th><th>Lệnh chờ</th><th>ĐB</th><th>Cả bảng (tuỳ chọn)</th><th>Ghi chú</th><th /></tr></thead>
          <tbody>
            {board.live.map((d) => {
              const left = Math.max(0, Math.round((Date.parse(d.closesAt) - now) / 1000))
              const pending = board.overrides.find((o) => o.stream === d.stream && o.status === 1)
              return (
                <tr key={d.stream}>
                  <td>{STREAMS[d.stream] ?? d.stream}</td>
                  <td>{d.drawKey}</td>
                  <td>{left}s</td>
                  <td>{money(d.tickets)} · {money(d.cost)}</td>
                  <td>{pending ? <span className="pill wait">ĐB {pending.special}{pending.whole ? ' (cả bảng)' : ''} → kỳ {pending.drawKey}</span> : '—'}</td>
                  <td><input inputMode="numeric" maxLength={5} size={6} value={special[d.stream] ?? ''} onChange={(e) => setSpecial({ ...special, [d.stream]: e.target.value })} /></td>
                  <td><input size={24} placeholder="27 số, cách nhau dấu cách" value={whole[d.stream] ?? ''} onChange={(e) => setWhole({ ...whole, [d.stream]: e.target.value })} /></td>
                  <td><input size={12} maxLength={500} value={note[d.stream] ?? ''} onChange={(e) => setNote({ ...note, [d.stream]: e.target.value })} /></td>
                  <td style={{ whiteSpace: 'nowrap' }}>
                    <button type="button" className="btn primary sm" disabled={busy !== null} onClick={() => void set(d.stream)}>Đặt</button>{' '}
                    <button type="button" className="btn ghost sm" disabled={busy !== null || !pending} onClick={() => void clear(d.stream)}>Huỷ</button>
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
    </div>
  )
}
