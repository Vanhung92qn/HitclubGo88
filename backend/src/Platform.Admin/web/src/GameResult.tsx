import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { GameTable } from './api'

// Chỉnh cầu — Tài Xỉu (gid 100). The game-table layout: a TÀI/XỈU header with the whole-round stake + head-count + ratio
// and a centre dice ball, then two bettor tables (real players only — bots and the crowd are hidden
// by the V040 read) and the set controls. Set targets the CURRENT running round (it applies when that round closes).
// Quick TÀI/XỈU pick a RANDOM valid result in range (Xỉu 3–10, Tài 11–18). Feedback is shown as toasts.
const GID = 100
const POLL_MS = 2000
const STATUS: Record<number, string> = { 1: 'Đang cược', 2: 'Đang trả thưởng', 3: 'Đã trả thưởng', 4: 'Đã huỷ', 5: 'Tạm dừng' }
// The virtual jackpot (V577): a pop is asked on a side and lays its pattern when the round closes.
const POP_GATES: Record<number, { name: string; dice: string }> = { 1: { name: 'Tài', dice: '6-6-6' }, 2: { name: 'Xỉu', dice: '1-1-1' } }
const ASK_STATUS: Record<number, string> = { 1: 'Chờ khoá ván', 2: 'Đã nổ', 3: 'Đã huỷ' }

type Bettor = GameTable['bettors'][number]
type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function signed(n: number): string {
  return (n > 0 ? '+' : '') + money(n)
}

function sideName(total: number): 'Tài' | 'Xỉu' {
  return total > 10 ? 'Tài' : 'Xỉu'
}

function randInt(lo: number, hi: number): number {
  return lo + Math.floor(Math.random() * (hi - lo + 1))
}

// A random valid triple (each die 1..6) summing to total: pick d1 so the remaining two dice can still reach it, and
// avoid three-of-a-kind (bão) by retrying — every total 4..17 has a non-triple combination.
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

// Identity label → the badge shown in the list (same names as the player directory). The list only carries real users
// (kind 1); map them all so a relabelled account (TEST, VIP, …) still reads right.
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

function labelName(l: number): string {
  return LABELS[l]?.name ?? 'USER'
}

function labelClass(l: number): string {
  return LABELS[l]?.cls ?? 'user'
}

export default function GameResultPage({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<GameTable | null>(null)
  const [loaded, setLoaded] = useState(false)
  const [d1, setD1] = useState(1)
  const [d2, setD2] = useState(1)
  const [d3, setD3] = useState(1)
  const [busy, setBusy] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const r = await api.getGameTable(GID)
      if (!alive) {
        return
      }
      if (r.ok) {
        setTable(r.value)
        setLoaded(true)
      } else if (r.status === 401) {
        onExpired()
      }
    }
    tick()
    const h = window.setInterval(tick, POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(h)
  }, [])

  async function refresh(): Promise<void> {
    const r = await api.getGameTable(GID)
    if (r.ok) {
      setTable(r.value)
    }
  }

  async function doSet(a: number, b: number, c: number, quick?: string): Promise<void> {
    setBusy(true)
    const r = await api.setGameResult(GID, a, b, c, null)
    setBusy(false)
    if (r.ok) {
      setD1(a)
      setD2(b)
      setD3(c)
      toast('ok', `${quick ? `Đặt nhanh ${quick}: ` : 'Đã đặt '}${a}-${b}-${c} = ${a + b + c} (${sideName(a + b + c)}) cho ván đang chạy.`)
      void refresh()
    } else if (r.status === 401) {
      onExpired()
    } else if (r.error === 'real_bettor') {
      toast('err', 'Có USER thật (chưa đánh dấu TEST) đang cược — không đặt được. Đánh dấu tài khoản đó là TEST rồi thử lại.')
    } else if (r.error === 'disabled') {
      toast('err', 'Chỉnh cầu chỉ chạy khi đăng ký đang đóng.')
    } else {
      toast('err', 'Không đặt được kết quả.')
    }
  }

  async function doPop(gate: number): Promise<void> {
    setBusy(true)
    const r = await api.popJackpot(GID, gate, null)
    setBusy(false)
    if (r.ok) {
      toast(r.value === 'asked' ? 'ok' : 'info', r.value === 'asked'
        ? `Đã hẹn nổ hũ cửa ${POP_GATES[gate].name} — ván đang chạy ra ${POP_GATES[gate].dice} khi khoá.`
        : 'Chưa nổ được (chưa có ván đang cược, đang đặt kết quả, hoặc ván đã có lệnh).')
      void refresh()
    } else if (r.status === 401) {
      onExpired()
    } else if (r.error === 'disabled') {
      toast('err', api.JACKPOT_OFF_WORDS)
    } else if (r.error === 'forbidden') {
      toast('err', 'Cần quyền Super Admin.')
    } else {
      toast('err', 'Không nổ được hũ.')
    }
  }

  async function doClear(): Promise<void> {
    setBusy(true)
    const r = await api.clearGameResult(GID)
    setBusy(false)
    if (r.ok) {
      toast('info', 'Đã huỷ kết quả đặt trước.')
      void refresh()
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
  const tai = bettors.filter((b) => b.side === 1)
  const xiu = bettors.filter((b) => b.side === 2)
  const taiStake = round?.taiStake ?? 0
  const xiuStake = round?.xiuStake ?? 0
  const pot = taiStake + xiuStake
  const taiPct = pot > 0 ? Math.round((taiStake / pot) * 100) : 50
  const diceFaces = round && round.die1 != null ? [round.die1, round.die2 as number, round.die3 as number] : null
  const dieSum = diceFaces ? diceFaces[0] + diceFaces[1] + diceFaces[2] : null
  const ballCls = open ? 'live' : dieSum != null ? '' : 'wait'
  const winSide = dieSum != null ? (dieSum > 10 ? 'tai' : 'xiu') : null
  const jackpot = table?.jackpot ?? null
  const jackpotOn = jackpot?.on === true
  // Lab (V043): while public sign-up is closed, every kind-1 account is the owner's own, so nothing blocks a set-result.
  // The server is the authority (game.round_has_blocking_stake is constant false); the page no longer pre-blocks.

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Đặt trước kết quả cho <b>ván đang chạy</b> (áp khi ván đóng). Danh sách bên dưới chỉ hiện người chơi thật và tài khoản marketing.
          </p>
        </div>
      </div>

      {/* The live board, laid out like the game table */}
      <div className="card card-pad reveal d2" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <h3>Tài Xỉu <span className="muted-sm">#100</span></h3>
          <span className="sub">
            {open ? (
              <span className="live"><span className="live-dot" />LIVE</span>
            ) : loaded ? (
              round ? STATUS[round.status] ?? '' : 'Chưa có ván nào đang chạy'
            ) : (
              'Đang tải…'
            )}
          </span>
        </div>

        <div className="xb">
          <div className={`xside tai${winSide === 'tai' ? ' win' : ''}`}>
            <div className="xside-name">TÀI</div>
            <div className="xside-total num">{money(taiStake)}</div>
            <div className="xside-people"><PeopleIcon /> {round?.taiPlayers ?? 0} người</div>
          </div>

          <div className="xcentre">
            <div className="xphien">#{round?.sid ?? '—'}</div>
            <div className={`xball ${ballCls}`}>{dieSum ?? countdown ?? (round ? '…' : 'Chờ')}</div>
            {diceFaces ? (
              <div className="xdice">{diceFaces.map((f, i) => <span key={i} className="xdie">{f}</span>)}</div>
            ) : null}
            <span className={`pill ${open ? 'ok' : 'wait'}`}>{round ? STATUS[round.status] ?? '—' : 'Chờ phiên mới'}</span>
            {countdown !== null ? <span className="muted-sm num">còn {countdown}s</span> : null}
          </div>

          <div className={`xside xiu${winSide === 'xiu' ? ' win' : ''}`}>
            <div className="xside-name">XỈU</div>
            <div className="xside-total num">{money(xiuStake)}</div>
            <div className="xside-people"><PeopleIcon /> {round?.xiuPlayers ?? 0} người</div>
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

        <div style={{ marginTop: '1rem' }}>
          <div className="muted-sm" style={{ marginBottom: '.3rem' }}>Lịch sử (soi cầu)</div>
          <div className="soistrip">
            {(table?.history ?? []).map((h) => {
              const t = h.die1 + h.die2 + h.die3
              const isTai = t > 10
              return (
                <span key={h.sid} className={`soi ${isTai ? 'tai' : 'xiu'}`} title={`#${h.sid}: ${h.die1}-${h.die2}-${h.die3} = ${t}`}>
                  {isTai ? 'T' : 'X'}
                </span>
              )
            })}
            {(table?.history ?? []).length === 0 ? <span className="muted-sm">Chưa có.</span> : null}
          </div>
        </div>
      </div>

      {/* The two bettor tables (real players only) */}
      <div className="xtables reveal d3" style={{ marginBottom: '1rem' }}>
        <BettorTable side="tai" bettors={tai} />
        <BettorTable side="xiu" bettors={xiu} />
      </div>

      {/* The set controls */}
      <div className="card card-pad reveal d4">
        <div className="card-head">
          <h3>Đặt kết quả</h3>
          <span className="sub">{open ? `cho ván đang chạy #${round?.sid}` : 'chờ ván mở'}</span>
        </div>

        <div className="xsetbody">
          {pending ? (
            <div className="xpending">
              <span>Đang đặt: <b>{pending.die1}-{pending.die2}-{pending.die3}</b> = {pending.die1 + pending.die2 + pending.die3} ({sideName(pending.die1 + pending.die2 + pending.die3)})</span>
              <span className="muted-sm">bởi {pending.createdBy}</span>
            </div>
          ) : (
            <p className="muted-sm" style={{ margin: '0', textAlign: 'center' }}>Chưa đặt kết quả nào cho ván này.</p>
          )}

          <div className="xsetquick" style={{ margin: '.9rem 0' }}>
            <button
              type="button"
              className="btn sm"
              style={{ borderColor: 'var(--tai)', color: 'var(--tai)' }}
              disabled={busy || !open}
              onClick={() => { const [a, b, c] = diceForTotal(randInt(11, 17)); void doSet(a, b, c, 'TÀI') }}
            >
              <span className="sheen" />Đặt nhanh TÀI
            </button>
            <button
              type="button"
              className="btn sm"
              style={{ borderColor: 'var(--danger)', color: 'var(--danger)' }}
              disabled={busy || !open}
              onClick={() => { const [a, b, c] = diceForTotal(randInt(4, 10)); void doSet(a, b, c, 'XỈU') }}
            >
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
            {pending ? <button type="button" className="btn sm" disabled={busy} onClick={doClear}>Huỷ đặt</button> : null}
            <button type="button" className="btn sm primary" disabled={busy || !open} onClick={() => doSet(d1, d2, d3)}>
              <span className="sheen" />Đặt kết quả
            </button>
          </div>

          {!open && loaded ? <p className="muted-sm" style={{ marginTop: '.6rem', textAlign: 'center' }}>Chỉ đặt được khi có ván đang cược.</p> : null}
        </div>
      </div>

      {/* The virtual jackpot: off (Sunwin), it says so and its buttons are locked */}
      <div className="card card-pad reveal d4" style={{ marginTop: '1rem' }}>
        <div className="card-head">
          <h3>Hũ</h3>
          <span className="sub">
            {jackpotOn ? <span className="pill ok">Đang chạy</span> : <span className="pill wait">Tắt</span>}
          </span>
        </div>
        <div className="xsetbody">
          <p style={{ margin: '0', textAlign: 'center' }}>
            <span className="muted-sm">Quỹ hũ </span>
            <b className="num">{jackpot?.amount != null ? money(jackpot.amount) : '—'}</b>
            {jackpot?.seed != null ? <span className="muted-sm"> · mầm {money(jackpot.seed)}</span> : null}
          </p>
          <div className="xsetquick" style={{ margin: '.9rem 0' }}>
            {[1, 2].map((gate) => (
              <button
                key={gate}
                type="button"
                className="btn sm"
                style={gate === 1 ? { borderColor: 'var(--tai)', color: 'var(--tai)' } : { borderColor: 'var(--danger)', color: 'var(--danger)' }}
                disabled={busy || !open || !jackpotOn}
                onClick={() => void doPop(gate)}
              >
                <span className="sheen" />Nổ hũ {POP_GATES[gate].name.toUpperCase()} ({POP_GATES[gate].dice})
              </button>
            ))}
          </div>
          {!jackpotOn ? <p className="muted-sm" style={{ margin: '0', textAlign: 'center' }}>{api.JACKPOT_OFF_WORDS}</p> : null}
          {(jackpot?.asks ?? []).length > 0 ? (
            <div className="table-wrap" style={{ marginTop: '.6rem' }}>
              <table className="tbl compact">
                <thead>
                  <tr><th>Ván</th><th>Cửa</th><th>Trạng thái</th><th className="num">Tiền hũ</th><th className="num">Người thật</th><th>Bởi</th></tr>
                </thead>
                <tbody>
                  {(jackpot?.asks ?? []).map((a) => (
                    <tr key={a.id} title={a.reason ?? undefined}>
                      <td className="num">#{a.gn}</td>
                      <td>{POP_GATES[a.gate]?.name ?? a.gate}</td>
                      <td>{ASK_STATUS[a.status] ?? a.status}{a.status === 3 && a.reason ? <span className="muted-sm"> — {a.reason}</span> : null}</td>
                      <td className="num">{a.amount != null ? money(a.amount) : '—'}</td>
                      <td className="num">{a.realShares > 0 ? `${a.realShares} · ${money(a.realPaid)}` : '—'}</td>
                      <td>{a.origin === 2 ? 'Tự nổ (luật)' : a.askedBy}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : null}
        </div>
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </>
  )
}

function BettorTable({ side, bettors }: { side: 'tai' | 'xiu'; bettors: Bettor[] }): ReactNode {
  const sum = bettors.reduce((s, b) => s + b.stake, 0)
  return (
    <div className="xtcol">
      <div className={`xthead ${side}`}>
        <span className="nm">Tổng đặt {side === 'tai' ? 'tài' : 'xỉu'}</span>
        <span className="muted-sm">{bettors.length} thật/MKT</span>
        <span className="tot num">{money(sum)}</span>
      </div>
      <div className="table-wrap">
        <table className="tbl compact">
          <thead>
            <tr>
              <th>IP</th>
              <th className="num">Số dư</th>
              <th>Tên đăng nhập</th>
              <th className="num">Cược</th>
              <th className="num">Lỗ lãi</th>
            </tr>
          </thead>
          <tbody>
            {bettors.length === 0 ? (
              <tr><td colSpan={5} className="tbl-empty">Không có người chơi</td></tr>
            ) : (
              bettors.map((b) => (
                <tr key={b.id}>
                  <td><span className="ipcell">{b.ip ?? '—'}</span></td>
                  <td className="num">{money(b.balance)}</td>
                  <td>
                    <div className="nmcell">
                      <span className={`tag ${labelClass(b.effLabel)}`}>{labelName(b.effLabel)}</span>
                      <span className="u" title={b.name}>{b.username}</span>
                    </div>
                  </td>
                  <td className="num">{money(b.stake)}</td>
                  <td className={`num ${b.pnl >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{signed(b.pnl)}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </div>
  )
}

function DieInput({ label, value, onChange }: { label: string; value: number; onChange: (n: number) => void }): ReactNode {
  return (
    <div className="field" style={{ maxWidth: '5rem' }}>
      <label>{label}</label>
      <input
        className="input"
        type="number"
        min={1}
        max={6}
        value={value}
        onChange={(e) => onChange(Math.max(1, Math.min(6, Number(e.target.value) || 1)))}
      />
    </div>
  )
}

function PeopleIcon(): ReactNode {
  return (
    <svg viewBox="0 0 24 24" aria-hidden="true">
      <path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2" />
      <circle cx="9" cy="7" r="4" />
      <path d="M23 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75" />
    </svg>
  )
}
