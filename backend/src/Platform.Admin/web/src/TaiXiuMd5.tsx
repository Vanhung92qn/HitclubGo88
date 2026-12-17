import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { GameTable, Md5Board, Md5Totals } from './api'
import './taixiumd5.css'

// Tài Xỉu MD5 (canonical id 2100; the gen-B clients' gid 101), the admin page of the portals whose hosts serve it — the menu shows it
// only where /api/admin/portal-games names 2100 (docs/cong/README.md §6). It shows
// the round on the table with the md5 its players saw before the bets, the set-result lever on the round running, the real bettors, and
// the house: what it stands to win or lose on each side of the live round, and what it won today and over seven days. The house pays
// MD5 out of its capital — no fund, no cap (the owner, 2026-12-17). The dice drawn for a round still taking bets are never shown (the
// portals' lead, M4 Q2): the admin sees the dice when the round closes, as for Tài Xỉu 100. The auto-lose % is set on the auto-lose
// page alone (the owner, 2026-11-08).
const GID = 2100
// As the other boards: the host allows 60 requests a minute from an address; the round every 2 s, the house's board every 5 s.
const POLL_MS = 2000
const BOARD_POLL_MS = 5000
const STATUS: Record<number, string> = { 1: 'Đang cược', 2: 'Đang trả thưởng', 3: 'Đã trả thưởng', 4: 'Đã huỷ', 5: 'Tạm dừng' }

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

// The house's side of a sum: + it won, − it lost.
function signed(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n))
}

function pnlClass(n: number): string {
  return n >= 0 ? 'pnl-up' : 'pnl-dn'
}

function sideName(total: number): 'Tài' | 'Xỉu' {
  return total > 10 ? 'Tài' : 'Xỉu'
}

function randInt(lo: number, hi: number): number {
  return lo + Math.floor(Math.random() * (hi - lo + 1))
}

// A valid triple summing to total, not three alike (as the Tài Xỉu page draws its quick picks).
function diceForTotal(total: number): [number, number, number] {
  let faces: [number, number, number] = [1, 1, 1]
  for (let i = 0; i < 12; i += 1) {
    const d1 = randInt(Math.max(1, total - 12), Math.min(6, total - 2))
    const rem = total - d1
    const d2 = randInt(Math.max(1, rem - 6), Math.min(6, rem - 1))
    faces = [d1, d2, rem - d2]
    if (!(faces[0] === faces[1] && faces[1] === faces[2])) {
      break
    }
  }
  return faces
}

export default function TaiXiuMd5Page({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<GameTable | null>(null)
  const [board, setBoard] = useState<Md5Board | null>(null)
  const [loaded, setLoaded] = useState(false)
  const [stale, setStale] = useState(false)
  const [missing, setMissing] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const [d1, setD1] = useState(1)
  const [d2, setD2] = useState(1)
  const [d3, setD3] = useState(1)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)

  const toast = useCallback((kind: Toast['kind'], text: string): void => {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4200)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4500)
  }, [])

  const readTable = useCallback(async (): Promise<boolean> => {
    const r = await api.getGameTable(GID)
    if (r.ok) {
      setTable(r.value)
      setLoaded(true)
      setStale(false)
    } else if (r.status === 401) {
      onExpired()
      return false
    } else {
      setStale(true)
    }
    return true
  }, [onExpired])

  const readBoard = useCallback(async (): Promise<boolean> => {
    const r = await api.getTaiXiuMd5Board(GID)
    if (r.ok) {
      setBoard(r.value)
      setMissing(false)
    } else if (r.status === 401) {
      onExpired()
      return false
    } else if (r.status === 404) {
      setMissing(true)
    }
    return true
  }, [onExpired])

  useEffect(() => {
    let alive = true
    const tick = (): void => {
      void readTable().then((go) => {
        if (!go) alive = false
      })
    }
    tick()
    const h = window.setInterval(() => alive && tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [readTable])

  useEffect(() => {
    let alive = true
    const tick = (): void => {
      void readBoard().then((go) => {
        if (!go) alive = false
      })
    }
    tick()
    const h = window.setInterval(() => alive && tick(), BOARD_POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [readBoard])

  // A new round on the table: its md5 at once, not at the board's next poll.
  const sid = table?.round?.sid
  useEffect(() => {
    if (sid !== undefined) {
      void readBoard()
    }
  }, [sid, readBoard])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(h)
  }, [])

  // ---- The set-result lever (V037, the endpoint every Tài Xỉu uses) ----

  async function doSet(a: number, b: number, c: number, quick?: string): Promise<void> {
    setBusy(true)
    const r = await api.setGameResult(GID, a, b, c, null)
    setBusy(false)
    if (r.ok) {
      setD1(a)
      setD2(b)
      setD3(c)
      toast('ok', `${quick ? `Đặt nhanh ${quick}: ` : 'Đã đặt '}${a}-${b}-${c} = ${a + b + c} (${sideName(a + b + c)}) cho ván đang chạy. md5 của ván này sẽ không khớp rs.`)
      void readTable()
    } else if (r.status === 401) {
      onExpired()
    } else if (r.error === 'real_bettor') {
      toast('err', 'Có USER thật (chưa đánh dấu TEST) đang cược — không đặt được. Đánh dấu tài khoản đó là TEST rồi thử lại.')
    } else if (r.error === 'disabled') {
      toast('err', 'Chỉnh cầu chỉ chạy khi đăng ký đang đóng.')
    } else if (r.error === 'forbidden') {
      toast('err', 'Cần quyền Super Admin.')
    } else {
      toast('err', 'Không đặt được kết quả.')
    }
  }

  async function doClear(): Promise<void> {
    setBusy(true)
    const r = await api.clearGameResult(GID)
    setBusy(false)
    if (r.ok) {
      toast('info', 'Đã huỷ kết quả đặt trước.')
      void readTable()
    } else if (r.status === 401) {
      onExpired()
    } else {
      toast('err', 'Không huỷ được.')
    }
  }

  const round = table?.round ?? null
  const open = round?.status === 1
  const pending = table?.pending ?? null
  const total = d1 + d2 + d3
  const countdown = round && open ? Math.max(0, Math.ceil((new Date(round.closesAt).getTime() - now) / 1000)) : null
  const bettors = table?.bettors ?? []
  const taiStake = round?.taiStake ?? 0
  const xiuStake = round?.xiuStake ?? 0
  const pot = taiStake + xiuStake
  const taiPct = pot > 0 ? Math.round((taiStake / pot) * 100) : 50
  // game.round's dice: none while the round takes bets (the commitment holds them, and this page never reads it), the dice shown once closed.
  const diceFaces = round && round.die1 != null ? [round.die1, round.die2 as number, round.die3 as number] : null
  const dieSum = diceFaces ? diceFaces[0] + diceFaces[1] + diceFaces[2] : null
  const ballCls = open ? 'live' : dieSum != null ? '' : 'wait'
  const winSide = dieSum != null ? (dieSum > 10 ? 'tai' : 'xiu') : null
  // The md5 beside the round on the table only when the house's board names the same round (its poll is slower): never an older round's.
  const md5Round = board?.round != null && round != null && board.round.sid === round.sid ? board.round : null
  const bookRound = board?.round ?? null

  return (
    <div className="tm">
      <div className="tm-head">
        <div>
          <h1 className="page-title reveal">Tài Xỉu MD5 · Chỉnh cầu &amp; nhà cái</h1>
          <p className="page-sub reveal d1">
            Kết quả đặt áp cho <b>ván đang chạy</b> lúc đóng; md5 của ván đó sẽ <b>không khớp</b> rs (chủ chấp nhận 14/12). Nhà cái trả thưởng
            thẳng từ <b>vốn nhà cái</b>, không quỹ riêng, không trần (chủ dự án 17/12). % auto thua chỉnh ở mục <b>Auto thua</b>.
          </p>
        </div>
        <div className={`tm-live${stale ? ' stale' : ''}`} role="status">
          <i aria-hidden="true" />
          {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
        </div>
      </div>

      {/* The round, laid out like the game table */}
      <section className="tm-card reveal d1">
        <div className="tm-ptitle">
          <div>
            <span className="tm-kicker">Ván đang chạy</span>
            <h2>Phiên #{round?.sid ?? '—'}</h2>
          </div>
          <span className={`pill ${open ? 'ok' : 'wait'}`}>{round ? STATUS[round.status] ?? '—' : loaded ? 'Chờ phiên mới' : 'Đang tải…'}</span>
        </div>

        <div className="xb">
          <div className={`xside tai${winSide === 'tai' ? ' win' : ''}`}>
            <div className="xside-name">TÀI</div>
            <div className="xside-total num">{money(taiStake)}</div>
            <div className="xside-people">{round?.taiPlayers ?? 0} người</div>
          </div>
          <div className="xcentre">
            <div className="xphien">#{round?.sid ?? '—'}</div>
            <div className={`xball ${ballCls}`}>{dieSum ?? countdown ?? (round ? '…' : 'Chờ')}</div>
            {diceFaces ? <div className="xdice">{diceFaces.map((f, i) => <span key={i} className="xdie">{f}</span>)}</div> : null}
            {countdown !== null ? <span className="muted-sm num">còn {countdown}s</span> : null}
          </div>
          <div className={`xside xiu${winSide === 'xiu' ? ' win' : ''}`}>
            <div className="xside-name">XỈU</div>
            <div className="xside-total num">{money(xiuStake)}</div>
            <div className="xside-people">{round?.xiuPlayers ?? 0} người</div>
          </div>
        </div>

        <div className="xratio">
          <i className="tai" style={{ width: `${taiPct}%` }} />
          <i className="xiu" style={{ width: `${100 - taiPct}%` }} />
        </div>
        <div className="xratio-legend">
          <span>Tài {taiPct}%</span>
          <span>{100 - taiPct}% Xỉu</span>
        </div>

        <div className="tm-md5">
          <b>md5</b>
          <span className="tm-mono">{md5Round?.md5 ?? '—'}</span>
          <span className="tm-dim">người chơi thấy trước khi cược; xúc xắc rút lúc mở ván không hiện ở đây</span>
        </div>

        <div style={{ marginTop: '1rem' }}>
          <div className="muted-sm" style={{ marginBottom: '.3rem' }}>Lịch sử (soi cầu)</div>
          <div className="soistrip">
            {(table?.history ?? []).map((h) => {
              const t = h.die1 + h.die2 + h.die3
              return (
                <span key={h.sid} className={`soi ${t > 10 ? 'tai' : 'xiu'}`} title={`#${h.sid}: ${h.die1}-${h.die2}-${h.die3} = ${t}`}>
                  {t > 10 ? 'T' : 'X'}
                </span>
              )
            })}
            {(table?.history ?? []).length === 0 ? <span className="muted-sm">Chưa có.</span> : null}
          </div>
        </div>
      </section>

      <div className="tm-grid">
        {/* The set-result lever */}
        <section className="tm-card reveal d2">
          <div className="tm-ptitle">
            <div>
              <span className="tm-kicker">Chỉnh cầu</span>
              <h2>Đặt kết quả</h2>
            </div>
            <span className="tm-dim">{open ? `cho ván #${round?.sid}` : 'chờ ván mở'}</span>
          </div>

          {pending ? (
            <div className="tm-pending">
              <div>
                <b>Đang đặt: {pending.die1}-{pending.die2}-{pending.die3} = {pending.die1 + pending.die2 + pending.die3} ({sideName(pending.die1 + pending.die2 + pending.die3)})</b>
                <span>áp lúc đóng ván · {pending.createdBy}</span>
              </div>
              <button type="button" className="btn sm" disabled={busy} onClick={doClear}>Huỷ đặt</button>
            </div>
          ) : (
            <p className="tm-dim" style={{ margin: 0 }}>Chưa đặt kết quả nào cho ván này.</p>
          )}

          <div className="xsetquick" style={{ margin: '.9rem 0' }}>
            <button type="button" className="btn sm" style={{ borderColor: 'var(--tai)', color: 'var(--tai)' }} disabled={busy || !open}
              onClick={() => { const [a, b, c] = diceForTotal(randInt(11, 17)); void doSet(a, b, c, 'TÀI') }}>
              <span className="sheen" />Đặt nhanh TÀI
            </button>
            <button type="button" className="btn sm" style={{ borderColor: 'var(--danger)', color: 'var(--danger)' }} disabled={busy || !open}
              onClick={() => { const [a, b, c] = diceForTotal(randInt(4, 10)); void doSet(a, b, c, 'XỈU') }}>
              <span className="sheen" />Đặt nhanh XỈU
            </button>
          </div>

          <div className="xset-dice">
            <DieInput label="Xúc xắc 1" value={d1} onChange={setD1} />
            <DieInput label="Xúc xắc 2" value={d2} onChange={setD2} />
            <DieInput label="Xúc xắc 3" value={d3} onChange={setD3} />
          </div>

          <div className="xsetactions">
            <span className="xtotal-hint">Tổng <b className="num">{total}</b> → <b className={sideName(total) === 'Tài' ? 'tai' : 'xiu'}>{sideName(total)}</b></span>
            <button type="button" className="btn sm primary" disabled={busy || !open} onClick={() => doSet(d1, d2, d3)}>
              <span className="sheen" />Đặt kết quả
            </button>
          </div>

          <p className="tm-warn">
            Kết quả đặt (và auto thua) đổi xúc xắc của ván đang chạy lúc đóng: rs hiện cho người chơi mang xúc xắc mới nên <b>md5 không khớp</b>.
            Chủ dự án đã chấp nhận đánh đổi này (14/12).
          </p>
          {!open && loaded ? <p className="tm-hint">Chỉ đặt được khi có ván đang cược.</p> : null}
        </section>

        {/* The house: what it stands to win or lose on the live round, and what it won */}
        <section className="tm-card reveal d2">
          <div className="tm-ptitle">
            <div>
              <span className="tm-kicker">Nhà cái</span>
              <h2>Lãi / lỗ của nhà cái</h2>
            </div>
            <span className="tm-dim">trả từ vốn nhà cái</span>
          </div>

          {missing ? (
            <p className="tm-dim">Cổng này không chạy Tài Xỉu MD5.</p>
          ) : (
            <>
              <div className="tm-kpis">
                <Totals label="Hôm nay" totals={board?.day ?? null} />
                <Totals label="7 ngày" totals={board?.week ?? null} />
              </div>

              <div className="tm-kpis" style={{ marginTop: '.9rem' }}>
                <div>
                  <span>Tài thắng</span>
                  <b className={`num ${bookRound ? pnlClass(bookRound.staked - bookRound.returnTai) : ''}`}>
                    {bookRound ? `nhà cái ${signed(bookRound.staked - bookRound.returnTai)}` : '—'}
                  </b>
                  <small>ván #{bookRound?.sid ?? '—'}: trả {bookRound ? money(bookRound.returnTai) : '—'} trên {bookRound ? money(bookRound.staked) : '—'} cược</small>
                </div>
                <div>
                  <span>Xỉu thắng</span>
                  <b className={`num ${bookRound ? pnlClass(bookRound.staked - bookRound.returnXiu) : ''}`}>
                    {bookRound ? `nhà cái ${signed(bookRound.staked - bookRound.returnXiu)}` : '—'}
                  </b>
                  <small>ván #{bookRound?.sid ?? '—'}: trả {bookRound ? money(bookRound.returnXiu) : '—'} trên {bookRound ? money(bookRound.staked) : '—'} cược</small>
                </div>
              </div>
              <p className="tm-hint">
                Phần thưởng vượt tiền cược ({bookRound ? money(bookRound.reserve) : '—'}) đã chuyển từ vốn nhà cái vào ký quỹ của ván; ván huỷ thì trả lại.
              </p>
            </>
          )}
        </section>
      </div>

      {/* The real bettors of the round (bots and the crowd are not listed) */}
      <section className="tm-card reveal d3">
        <div className="tm-ptitle">
          <div>
            <span className="tm-kicker">Người chơi thật</span>
            <h2>Đang cược ván #{round?.sid ?? '—'}</h2>
          </div>
          <span className="tm-dim">{bettors.length} người</span>
        </div>
        <div className="tm-tablewrap">
          <table className="tm-table">
            <thead>
              <tr><th>Tên đăng nhập</th><th>Cửa</th><th className="num">Cược</th><th className="num">Số dư</th><th className="num">Lỗ lãi</th><th>IP</th></tr>
            </thead>
            <tbody>
              {bettors.length === 0 ? (
                <tr><td colSpan={6} className="tm-empty-row">Không có người chơi thật.</td></tr>
              ) : (
                bettors.map((b) => (
                  <tr key={`${b.id}-${b.side}`}>
                    <td title={b.name}>{b.username}</td>
                    <td><span className={`tm-side ${b.side === 1 ? 'tai' : 'xiu'}`}>{b.side === 1 ? 'TÀI' : 'XỈU'}</span></td>
                    <td className="num">{money(b.stake)}</td>
                    <td className="num">{money(b.balance)}</td>
                    <td className={`num ${b.pnl >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{(b.pnl > 0 ? '+' : '') + money(b.pnl)}</td>
                    <td className="tm-dim">{b.ip ?? '—'}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </section>

      <div className="tm-toasts">
        {toasts.map((t) => <div key={t.id} className={`tm-toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </div>
  )
}

function Totals({ label, totals }: { label: string; totals: Md5Totals | null }): ReactNode {
  return (
    <div>
      <span>{label}</span>
      <b className={`num ${totals ? pnlClass(totals.net) : ''}`}>{totals ? signed(totals.net) : '—'}</b>
      <small>{totals ? `${totals.rounds} ván · cược ${money(totals.staked)} · trả ${money(totals.paid)}` : '—'}</small>
    </div>
  )
}

function DieInput({ label, value, onChange }: { label: string; value: number; onChange: (n: number) => void }): ReactNode {
  return (
    <div className="field" style={{ maxWidth: '5rem' }}>
      <label>{label}</label>
      <input className="input" type="number" min={1} max={6} value={value}
        onChange={(e) => onChange(Math.max(1, Math.min(6, Number(e.target.value) || 1)))} />
    </div>
  )
}
