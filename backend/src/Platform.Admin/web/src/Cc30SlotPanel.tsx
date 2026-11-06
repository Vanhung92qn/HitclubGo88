import { useCallback, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'

// The cc30 slot family on the Mini Slot page (docs/THIET-KE-SLOT-CC30.md §9, Q6): one block a version — who plays now, what the house
// kept, the pools and the orders for a player's next paid spin, the players of the span. Its auto-lose is set on the Auto thua page.

// The family's versions by gid, as the page names them (the project's names: the clients have none in text).
const NAMES: Record<number, string> = { 421: 'Na Tra' }

// Na Tra's bet levels as its client shows them (25 … 25,000 a coin, Config9929.ts BETS), and its four fires (IMG 4): 1 MINI … 4 GRAND.
const LEVELS = ['×1', '×5', '×10', '×50', '×100', '×500', '×1000']
const TIERS = ['Xích Hỏa', 'Tử Hỏa', 'Thanh Hỏa', 'Lam Hỏa']

// Na Tra's orders (NaTraOrders): what the player's next paid spin does.
const KINDS: { kind: number; name: string; tier: boolean }[] = [
  { kind: 1, name: 'Thiên Kiếp + hũ trúng', tier: true },
  { kind: 2, name: '≥ 6 Scatter (vào màn chọn)', tier: false },
  { kind: 3, name: '15 Scatter (hũ cao)', tier: false },
  { kind: 4, name: 'Không trúng gì', tier: false },
]

const SOURCES: Record<number, string> = { 1: 'Rút ngẫu nhiên', 2: 'Lệnh admin', 3: 'Auto thua' }
const STATUS: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã hủy' }

type Period = 'today' | 'yesterday' | 'week' | 'month'
const PERIODS: { key: Period; name: string }[] = [
  { key: 'today', name: 'Hôm nay' },
  { key: 'yesterday', name: 'Hôm qua' },
  { key: 'week', name: '7 ngày' },
  { key: 'month', name: '30 ngày' },
]

const POLL_MS = 5000
const money = new Intl.NumberFormat('vi-VN')

function vietnamToday(): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date())
  const part = (type: string): string => parts.find((p) => p.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}`
}

function addDays(day: string, days: number): string {
  const d = new Date(`${day}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

function spanOf(period: Period): { from: string; to: string } {
  const today = vietnamToday()
  switch (period) {
    case 'yesterday':
      return { from: addDays(today, -1), to: addDays(today, -1) }
    case 'week':
      return { from: addDays(today, -6), to: today }
    case 'month':
      return { from: addDays(today, -29), to: today }
    default:
      return { from: today, to: today }
  }
}

function ago(at: string, now: string): string {
  const seconds = Math.max(0, Math.round((Date.parse(now) - Date.parse(at)) / 1000))
  return seconds < 60 ? `${seconds} giây trước` : `${Math.floor(seconds / 60)} phút trước`
}

function signed(n: number): ReactNode {
  return <span style={{ color: n > 0 ? 'var(--ok, #2e7d32)' : n < 0 ? 'var(--danger, #c62828)' : undefined }}>{n > 0 ? '+' : ''}{money.format(n)}</span>
}

function kindName(order: api.Cc30SlotOrder): string {
  const kind = KINDS.find((k) => k.kind === order.kind)?.name ?? `Lệnh ${order.kind}`
  return order.tier ? `${kind} (${TIERS[order.tier - 1] ?? order.tier})` : kind
}

export default function Cc30SlotPanel({ onExpired }: { onExpired: () => void }): ReactNode {
  const [games, setGames] = useState<api.Cc30SlotGame[]>([])
  const [gameId, setGameId] = useState<number | null>(null)
  const [period, setPeriod] = useState<Period>('today')
  const [page, setPage] = useState<api.Cc30SlotBoardPage | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [username, setUsername] = useState('')
  const [kind, setKind] = useState(4)
  const [tier, setTier] = useState(1)

  useEffect(() => {
    let alive = true
    api.getCc30SlotGames().then((r) => {
      if (!alive) return
      if (r.ok) {
        setGames(r.value)
        setGameId((id) => id ?? r.value[0]?.gameId ?? null)
      } else if (r.status === 401) {
        onExpired()
      } else {
        setError('Không tải được danh sách slot cc30.')
      }
    })
    return () => {
      alive = false
    }
  }, [onExpired])

  // A read that fails says so until one succeeds; the board is polled like the rest of the page.
  const load = useCallback(async () => {
    if (gameId === null) return
    const span = spanOf(period)
    const r = await api.getCc30SlotBoard(gameId, span.from, span.to)
    if (r.ok) {
      setPage(r.value)
      setError('')
    } else if (r.status === 401) {
      onExpired()
    } else {
      setError('Không tải được bảng slot cc30 — đang thử lại.')
    }
  }, [gameId, period, onExpired])

  useEffect(() => {
    void load()
    const timer = window.setInterval(() => void load(), POLL_MS)
    return () => window.clearInterval(timer)
  }, [load])

  function said(r: api.Result<null>, done: string): void {
    if (r.ok) {
      setNotice(done)
      void load()
    } else if (r.status === 401) {
      onExpired()
    } else {
      setNotice(
        r.error === 'disabled' ? 'Chỉ chạy khi đăng ký công khai đang đóng (chế độ lab).'
          : r.error === 'no_such_player' ? 'Không có người chơi này (hoặc là bot).'
            : r.error === 'forbidden' ? 'Cần quyền Super Admin.'
              : r.error === 'csrf' ? 'Phiên bảo vệ đã cũ, tải lại trang rồi thử lại.'
                : r.error === 'not_found' ? 'Không có lệnh nào đang chờ.'
                  : 'Lệnh này không hợp với game.')
    }
  }

  async function order(): Promise<void> {
    if (gameId === null || !username.trim()) {
      setNotice('Nhập tên đăng nhập người chơi.')
      return
    }
    setBusy(true)
    const chosen = KINDS.find((k) => k.kind === kind)
    said(await api.orderCc30SlotSpin(gameId, username.trim(), kind, chosen?.tier ? tier : null), `Đã đặt lệnh cho ${username.trim()}: lượt quay kế áp lệnh.`)
    setBusy(false)
  }

  async function cancel(name: string): Promise<void> {
    if (gameId === null) return
    setBusy(true)
    said(await api.cancelCc30SlotOrder(gameId, name), `Đã hủy lệnh đang chờ của ${name}.`)
    setBusy(false)
  }

  if (games.length === 0 && !error) return null
  const board = page?.board
  const bet = board?.days.reduce((s, d) => s + d.bet, 0) ?? 0
  const won = board?.days.reduce((s, d) => s + d.won, 0) ?? 0
  const sessions = board?.days.reduce((s, d) => s + d.sessions, 0) ?? 0

  return (
    <div className="card card-pad" style={{ marginTop: '1.5rem' }}>
      <div className="page-head" style={{ marginBottom: '0.75rem' }}>
        <div>
          <h2 className="page-title" style={{ fontSize: '1.25rem' }}>Slot cc30</h2>
          <p className="page-sub">Phiên chơi của họ slot cc30 (mỗi phiên: lượt quay trả tiền và các bước miễn phí sau nó). Tiền "trả" gồm cả hũ nổ và Thưởng Thêm.</p>
        </div>
        <span className="row-confirm">
          {games.map((g) => (
            <button key={g.gameId} type="button" className={`btn sm${g.gameId === gameId ? ' primary' : ''}`} onClick={() => setGameId(g.gameId)}>
              {NAMES[g.gameId] ?? `Game ${g.gameId}`}
            </button>
          ))}
        </span>
      </div>

      {error ? <div style={{ color: 'var(--danger)', marginBottom: '0.75rem' }} role="alert">{error}</div> : null}
      {notice ? <div className="muted-sm" style={{ marginBottom: '0.75rem' }} role="status">{notice}</div> : null}

      {board && page ? (
        <>
          <div className="row-confirm" style={{ marginBottom: '1rem', flexWrap: 'wrap', gap: '0.5rem' }}>
            <span className={`pill ${board.open ? 'ok' : 'fail'}`}>{board.open ? 'Đang mở' : 'Đang đóng (công tắc)'}</span>
            <span className={`pill ${board.autoLoseBp > 0 ? 'fail' : 'ok'}`}>{board.autoLoseBp > 0 ? `Auto thua ${board.autoLoseBp / 100}%` : 'Auto thua tắt'}</span>
            <span className="muted-sm">#{gameId} · cập nhật {new Date(page.now).toLocaleTimeString('vi-VN')}</span>
          </div>

          <h3 className="page-sub" style={{ fontWeight: 600 }}>Đang chơi ({board.live.length})</h3>
          <div className="table-wrap" style={{ marginBottom: '1rem' }}>
            <table className="tbl">
              <thead><tr><th>Người chơi</th><th>Bước gần nhất</th><th>Phiên đang dở</th></tr></thead>
              <tbody>
                {board.live.map((p) => (
                  <tr key={p.username}><td>{p.username}</td><td>{ago(p.lastAt, page.now)}</td><td>{p.waiting ? 'Có' : '—'}</td></tr>
                ))}
                {board.live.length === 0 ? <tr><td colSpan={3} className="tbl-empty">Không ai chơi trong 5 phút qua.</td></tr> : null}
              </tbody>
            </table>
          </div>

          <h3 className="page-sub" style={{ fontWeight: 600 }}>Lãi lỗ</h3>
          <div className="row-confirm" style={{ marginBottom: '0.5rem' }}>
            {PERIODS.map((p) => (
              <button key={p.key} type="button" className={`btn sm${p.key === period ? ' primary' : ''}`} onClick={() => setPeriod(p.key)}>{p.name}</button>
            ))}
            <span className="muted-sm">{sessions} phiên · cược {money.format(bet)} · trả {money.format(won)} · nhà cái {signed(bet - won)}</span>
          </div>
          <div className="table-wrap" style={{ marginBottom: '0.5rem' }}>
            <table className="tbl">
              <thead><tr><th>Ngày</th><th>Phiên</th><th>Người</th><th>Cược</th><th>Trả</th><th>Nhà cái</th></tr></thead>
              <tbody>
                {board.days.map((d) => (
                  <tr key={d.day}><td>{d.day}</td><td>{d.sessions}</td><td>{d.players}</td><td>{money.format(d.bet)}</td><td>{money.format(d.won)}</td><td>{signed(d.bet - d.won)}</td></tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="table-wrap" style={{ marginBottom: '1rem' }}>
            <table className="tbl">
              <thead><tr><th>Nguồn kết quả</th><th>Phiên</th><th>Cược</th><th>Trả</th><th>Hũ nổ</th><th>Tiền hũ</th></tr></thead>
              <tbody>
                {board.bySource.map((s) => (
                  <tr key={s.source}><td>{SOURCES[s.source] ?? s.source}</td><td>{s.sessions}</td><td>{money.format(s.bet)}</td><td>{money.format(s.won)}</td><td>{s.pops}</td><td>{money.format(s.jackpotWon)}</td></tr>
                ))}
                {board.bySource.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có phiên nào trong khoảng này.</td></tr> : null}
              </tbody>
            </table>
          </div>

          <h3 className="page-sub" style={{ fontWeight: 600 }}>Chỉnh cầu</h3>
          <div className="table-wrap" style={{ marginBottom: '0.5rem' }}>
            <table className="tbl">
              <thead><tr><th>Mức cược</th>{TIERS.map((t) => <th key={t}>{t}</th>)}</tr></thead>
              <tbody>
                {LEVELS.map((name, i) => (
                  <tr key={name}>
                    <td>{name}</td>
                    {[1, 2, 3, 4].map((t) => {
                      const pool = board.pools.find((p) => p.betLevel === i + 1 && p.tier === t)
                      return <td key={t}>{pool ? money.format(pool.amount) : '—'}</td>
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="row-confirm" style={{ marginBottom: '0.5rem', flexWrap: 'wrap', gap: '0.5rem' }}>
            <input className="input" style={{ maxWidth: '12rem' }} placeholder="Tên đăng nhập" value={username} onChange={(e) => setUsername(e.target.value)} disabled={busy} />
            <select className="input" style={{ maxWidth: '16rem' }} value={kind} onChange={(e) => setKind(Number(e.target.value))} disabled={busy}>
              {KINDS.map((k) => <option key={k.kind} value={k.kind}>{k.name}</option>)}
            </select>
            {KINDS.find((k) => k.kind === kind)?.tier ? (
              <select className="input" style={{ maxWidth: '10rem' }} value={tier} onChange={(e) => setTier(Number(e.target.value))} disabled={busy}>
                {TIERS.map((t, i) => <option key={t} value={i + 1}>{t}</option>)}
              </select>
            ) : null}
            <button type="button" className="btn sm primary" onClick={() => void order()} disabled={busy}>{busy ? '…' : 'Đặt lệnh lượt kế'}</button>
          </div>
          <p className="muted-sm" style={{ marginBottom: '0.5rem' }}>
            Lệnh áp cho đúng một lượt quay trả tiền kế của người đó; lệnh mới thay lệnh đang chờ. Thanh Hỏa, Lam Hỏa chỉ trúng ở mức nâng cấp 38 trở lên —
            lệnh chờ tới lượt hợp. Không bao giờ áp cho bot.
          </p>
          <div className="table-wrap" style={{ marginBottom: '1rem' }}>
            <table className="tbl">
              <thead><tr><th>Người chơi</th><th>Lệnh</th><th>Trạng thái</th><th>Đặt bởi</th><th>Lúc</th><th></th></tr></thead>
              <tbody>
                {board.orders.map((o) => (
                  <tr key={o.id}>
                    <td>{o.username}</td>
                    <td>{kindName(o)}</td>
                    <td><span className={`pill ${o.status === 1 ? 'fail' : 'ok'}`}>{STATUS[o.status] ?? o.status}{o.appliedSessionId ? ` · phiên #${o.appliedSessionId}` : ''}</span></td>
                    <td>{o.createdBy}</td>
                    <td>{ago(o.createdAt, page.now)}</td>
                    <td style={{ textAlign: 'right' }}>
                      {o.status === 1 ? <button type="button" className="btn sm" onClick={() => void cancel(o.username)} disabled={busy}>Hủy</button> : null}
                    </td>
                  </tr>
                ))}
                {board.orders.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có lệnh nào.</td></tr> : null}
              </tbody>
            </table>
          </div>

          <h3 className="page-sub" style={{ fontWeight: 600 }}>Người chơi trong kỳ ({board.players.length})</h3>
          <div className="table-wrap">
            <table className="tbl">
              <thead><tr><th>Người chơi</th><th>Phiên</th><th>Cược</th><th>Nhận</th><th>Người chơi lãi/lỗ</th><th>Lần cuối</th></tr></thead>
              <tbody>
                {board.players.map((p) => (
                  <tr key={p.username}>
                    <td>{p.username}</td><td>{p.sessions}</td><td>{money.format(p.bet)}</td><td>{money.format(p.won)}</td><td>{signed(p.won - p.bet)}</td><td>{ago(p.lastAt, page.now)}</td>
                  </tr>
                ))}
                {board.players.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có ai chơi trong khoảng này.</td></tr> : null}
              </tbody>
            </table>
          </div>
        </>
      ) : (
        <div className="muted-sm">Đang tải…</div>
      )}
    </div>
  )
}
