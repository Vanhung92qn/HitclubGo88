import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { HouseNet, Kpi, SPANS, SpanPicker, compact, money, percent, rtpOf, spanDays, vietnamToday } from './SlotParts'
import type { Span } from './SlotParts'
// The Slot section's own sheet: its stat bar (.sl-kpis) and its money colours are this page's too (the lead, 27/12). Its Hero is
// not: that one writes "Slot ·" before the title, so this page keeps the shell's own page-head.
import './slot.css'
import './plinko.css'

// Chỉnh cầu — Plinko 608 (the Hitclub and Go88 vgs_270; docs/cong/go88/HOP-DONG-PLINKO.md). One page, the shape of the Slot section's
// (its stat bar, its span picker and its money colours come from SlotParts):
//   * what the game kept over a span of business days, day by day, and who played it;
//   * the five jackpots - one per bet level - what each holds and who last emptied it;
//   * đặt kết quả: where every ball of ONE named player's next drop falls, by how many balls go in each bin;
//   * nổ hũ: the same order, made to pop ONE bet level's pool - every ball in the middle bin, which fills the Spin Bonus bar;
//   * the game's switch.
// Auto thua is the Auto thua page's (AutoLose.tsx), with every other game's.
// 🔴 An order is not a button that fires: it lies in game.plinko_force until that player drops exactly that many balls (at that bet
// level, where one is named). The page says so wherever it takes one.
const GID = 608
const POLL_MS = 5000
const PLINKO_SPANS = SPANS.filter((s) => s.span !== 'year' && s.span !== '90d')

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

/** 1 drawn · 2 an operator's order · 3 the auto thua. */
const SOURCES: Record<number, string> = { 2: 'Lệnh admin', 3: 'Auto thua' }

function when(iso: string): string {
  return new Date(iso).toLocaleString('vi-VN', { hour12: false })
}

/** What an order of these bins pays on one drop, by the board's own multipliers. */
function paysOf(counts: readonly number[], multipliers: readonly number[], stake: number): number {
  return counts.reduce((sum, count, bin) => sum + count * Math.round(stake * (multipliers[bin] ?? 0)), 0)
}

export default function Plinko({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<api.PlinkoBoard | null>(null)
  const [error, setError] = useState('')
  const [reload, setReload] = useState(0)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)

  const today = vietnamToday()
  const [span, setSpan] = useState<Span>('7d')
  const [custom, setCustom] = useState({ from: today, to: today })
  const { from, to } = spanDays(span, today, custom)

  // Đặt kết quả: the player, the bet level the order is for (0 = any), how many balls, and how many of them in each bin.
  const [who, setWho] = useState('')
  const [level, setLevel] = useState(0)
  const [balls, setBalls] = useState(10)
  const [bins, setBins] = useState<number[]>([])
  // Nổ hũ: its own player, pool and ball count, so neither form can be set off by the other.
  const [popWho, setPopWho] = useState('')
  const [popStake, setPopStake] = useState(0)
  const [popBalls, setPopBalls] = useState(10)

  const load = useCallback(async (): Promise<void> => {
    const r = await api.getPlinkoBoard(GID, from, to)
    if (r.ok) {
      setBoard(r.value)
      setError('')
    } else if (r.status === 401) {
      onExpired()
    } else {
      setError('Không tải được bảng Plinko.')
    }
  }, [from, to, onExpired])

  useEffect(() => {
    let alive = true
    void load()
    const timer = window.setInterval(() => { if (alive) void load() }, POLL_MS)
    return () => { alive = false; window.clearInterval(timer) }
  }, [load, reload])

  // The bins start empty and are as long as the board has distances; the ball count sets how many may be placed.
  useEffect(() => {
    if (board && bins.length !== board.bins) {
      setBins(Array.from({ length: board.bins }, () => 0))
    }
  }, [board, bins.length])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 5400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5700)
  }

  function refused(result: { error: string; status: number }, fallback: string): void {
    if (result.status === 401) onExpired()
    else if (result.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else if (result.error === 'csrf') toast('err', 'Phiên bảo vệ đã cũ, tải lại trang rồi thử lại.')
    else if (result.error === 'disabled') toast('err', 'Cần gạt chỉ chạy khi đăng ký công khai đang đóng (chế độ lab).')
    else if (result.error === 'no_such_player') toast('err', 'Không có tài khoản này.')
    else toast('err', fallback)
  }

  const multipliers = board?.multipliers ?? []
  const placed = bins.reduce((sum, n) => sum + n, 0)
  const bar = board ? board.bars[board.ballCounts.indexOf(balls)] ?? 0 : 0
  const stakeOf = (value: number): number => (value > 0 ? value : board?.betLevels[0] ?? 0)
  const pays = paysOf(bins, multipliers, stakeOf(level))
  const middle = bins[0] ?? 0

  async function order(): Promise<void> {
    if (who.trim() === '') { toast('err', 'Nhập tài khoản người chơi.'); return }
    if (placed !== balls) { toast('err', `Đã xếp ${placed}/${balls} bi: xếp đủ số bi rồi đặt.`); return }
    const steps = bins.flatMap((count, bin) => Array.from({ length: count }, () => bin))
    setBusy(true)
    const r = await api.orderPlinkoDrop(GID, who.trim(), steps, level > 0 ? level : null)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt: lần thả ${balls} bi kế tiếp của ${who.trim()}${level > 0 ? ` ở mức ${money(level)}` : ''} sẽ rơi đúng các ô này. Lệnh nằm chờ tới đúng lần thả đó.`)
      setReload((x) => x + 1)
    } else {
      refused(r, 'Không đặt được kết quả.')
    }
  }

  async function pop(): Promise<void> {
    if (popWho.trim() === '') { toast('err', 'Nhập tài khoản người chơi.'); return }
    const stake = popStake > 0 ? popStake : board?.betLevels[0] ?? 0
    setBusy(true)
    const r = await api.popPlinkoJackpot(GID, popWho.trim(), stake, popBalls)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã hẹn nổ hũ ${money(stake)}: lần thả ${popBalls} bi kế tiếp của ${popWho.trim()} ở mức ${money(stake)} sẽ nổ. Người đó phải thả đúng ${popBalls} bi ở đúng mức này — thả khác thì lệnh vẫn nằm chờ.`)
      setReload((x) => x + 1)
    } else {
      refused(r, 'Không hẹn nổ hũ được.')
    }
  }

  async function cancel(username: string): Promise<void> {
    setBusy(true)
    const r = await api.cancelPlinkoOrder(GID, username)
    setBusy(false)
    if (r.ok) { toast('info', `Đã huỷ lệnh của ${username}.`); setReload((x) => x + 1) }
    else refused(r, 'Không huỷ được lệnh.')
  }

  async function toggle(): Promise<void> {
    if (!board) return
    setBusy(true)
    const r = await api.setGameSwitch(GID, !board.open, board.open ? 'Plinko đóng từ trang chỉnh cầu' : 'Plinko mở từ trang chỉnh cầu')
    setBusy(false)
    if (r.ok) { toast('ok', board.open ? 'Đã đóng Plinko.' : 'Đã mở Plinko.'); setReload((x) => x + 1) }
    else if (r.error === 'step_up_required') toast('err', 'Cần nhập mã xác thực để bật/tắt game.')
    else refused(r, 'Không đổi được công tắc.')
  }

  const period = board?.period
  const rtp = period ? rtpOf(period.totalBet, period.paid) : null

  return (
    <div className="pk-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Plinko</h1>
          <p className="page-sub reveal d1">
            Plinko (gid 608, client gọi <code>vgs_270</code>) của cổng Hitclub · Go88. Mỗi lần thả là 10 / 30 / 60 bi, mỗi bi cược một mức;
            bi vào ô giữa nạp thanh Lượt Quay, thanh đầy thì được quay vòng may mắn, lát BONUS mở mini game — hũ nằm trong mini game.
            Mỗi mức cược MỘT hũ riêng. Auto thua đặt ở trang <b>Auto thua</b>.
          </p>
        </div>
      </div>

      {error ? <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div> : null}

      <div className="pk-bar reveal d1">
        <SpanPicker span={span} custom={custom} onSpan={setSpan} onCustom={setCustom} spans={PLINKO_SPANS} />
        <div className="pk-switch">
          <span className={`pill ${board?.open ? 'ok' : 'fail'}`}>{board === null ? '…' : board.open ? 'Đang mở' : 'Đang đóng'}</span>
          <button type="button" className="btn sm" disabled={busy || board === null} onClick={() => void toggle()}>
            {board?.open ? 'Đóng game' : 'Mở game'}
          </button>
          <span className={`pill ${(board?.autoLoseBp ?? 0) > 0 ? 'fail' : 'ok'}`}>
            Auto thua {((board?.autoLoseBp ?? 0) / 100).toFixed(0)}%
          </span>
        </div>
      </div>

      <div className="sl-kpis reveal d1">
        <Kpi label="Lượt thả" value={compact(period?.spins ?? 0)} sub={`${compact(period?.minis ?? 0)} mini game · ${compact(period?.players ?? 0)} người`} />
        <Kpi label="Tổng cược" value={money(period?.totalBet ?? 0)} />
        <Kpi label="Trả người chơi" value={money(period?.paid ?? 0)} sub={`hũ ${money(period?.jackpotWon ?? 0)}`} />
        <Kpi label="Nhà cái giữ" value={<HouseNet value={period?.houseNet ?? 0} big />} />
        <Kpi label="Trả về (RTP)" value={rtp === null ? '—' : percent(rtp)} sub="mục tiêu 95%" />
      </div>

      <div className="pk-top">
        <div className="pk-left">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Hũ theo mức cược</h3><span className="sub">mỗi mức một hũ · 1% tiền cược vào hũ · nổ xong nhà cái nạp lại hạt giống</span></div>
            <div className="table-wrap">
              <table className="tbl compact">
                <thead>
                  <tr><th>Mức cược</th><th className="num">Hũ hiện tại</th><th className="num">Hạt giống</th><th className="num">Đã nổ</th><th>Lần nổ gần nhất</th></tr>
                </thead>
                <tbody>
                  {(board?.pools ?? []).map((pool) => (
                    <tr key={pool.stake}>
                      <td><b>{money(pool.stake)}</b><div className="pk-dim">góp {(pool.contributionBp / 100).toFixed(2)}%</div></td>
                      <td className="num pk-pool">{money(pool.amount)}</td>
                      <td className="num pk-dim">{money(pool.seed)}</td>
                      <td className="num">{pool.pops}</td>
                      <td>
                        {pool.lastPopAt === null
                          ? <span className="pk-dim">Chưa nổ lần nào.</span>
                          : <><b>{money(pool.lastPopWon)}</b> <span className="pk-dim">· {pool.lastPopName ?? '—'} · {when(pool.lastPopAt)}</span></>}
                      </td>
                    </tr>
                  ))}
                  {board === null ? <tr><td colSpan={5} className="tbl-empty">Đang tải…</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt kết quả</h3><span className="sub">áp cho LẦN THẢ BI KẾ TIẾP của đúng người chơi này</span></div>
            <p className="pk-hint">
              Xếp đủ số bi vào các ô; lệnh nằm chờ trong <code>game.plinko_force</code> cho tới khi người đó thả đúng số bi đã đặt
              {level > 0 ? ' ở đúng mức cược đã chọn' : ' (mức cược nào cũng hợp)'} — thả khác thì lệnh vẫn nằm chờ, không mất.
            </p>
            <div className="pk-form">
              <label className="pk-field">
                <span>Người chơi</span>
                <input className="input" value={who} placeholder="tài khoản" onChange={(e) => setWho(e.target.value)} />
              </label>
              <label className="pk-field">
                <span>Mức cược</span>
                <select className="input" value={level} onChange={(e) => setLevel(Number(e.target.value))}>
                  <option value={0}>Mức nào cũng được</option>
                  {(board?.betLevels ?? []).map((value) => <option key={value} value={value}>{money(value)}</option>)}
                </select>
              </label>
              <label className="pk-field">
                <span>Số bi</span>
                <select className="input" value={balls} onChange={(e) => setBalls(Number(e.target.value))}>
                  {(board?.ballCounts ?? []).map((count) => <option key={count} value={count}>{count} bi</option>)}
                </select>
              </label>
            </div>

            <div className="pk-bins">
              {multipliers.map((multiplier, bin) => (
                <div key={bin} className={`pk-bin${bin === 0 ? ' mid' : ''}${(bins[bin] ?? 0) > 0 ? ' has' : ''}`}>
                  <span className="pk-bin-name">{bin === 0 ? 'Ô giữa' : `${multiplier}×`}</span>
                  <input
                    className="input"
                    type="number"
                    min={0}
                    max={balls}
                    inputMode="numeric"
                    value={bins[bin] ?? 0}
                    onChange={(e) => setBins((list) => list.map((n, i) => (i === bin ? Math.max(0, Math.min(balls, Math.round(Number(e.target.value) || 0))) : n)))}
                  />
                  <small>{bin === 0 ? 'nạp thanh' : `×${multiplier}`}</small>
                </div>
              ))}
            </div>

            <div className="pk-sum">
              <span className={placed === balls ? 'pk-ok' : 'pk-warn'}>Đã xếp {placed}/{balls} bi</span>
              <span>Trả <b>{money(pays)}</b> trên tiền cược {money(stakeOf(level) * balls)}</span>
              <span className={middle >= bar ? 'pk-ok' : 'pk-dim'}>
                {middle >= bar ? `Đủ ${bar} bi ô giữa: thanh đầy, có vòng quay (quay ngẫu nhiên)` : `Thanh Lượt Quay cần ${bar} bi ô giữa (đang ${middle})`}
              </span>
            </div>

            <div className="pk-actions">
              <button type="button" className="btn sm" disabled={busy || board === null} onClick={() => setBins((list) => list.map((_, i) => (i === 1 ? balls : 0)))}>
                Thua sạch (0.2×)
              </button>
              <button type="button" className="btn sm" disabled={busy || board === null} onClick={() => setBins((list) => list.map(() => 0))}>Xoá</button>
              <button type="button" className="btn sm primary" disabled={busy || board === null} onClick={() => void order()}>Đặt kết quả</button>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Nổ hũ</h3><span className="sub">chọn đúng hạng hũ: mỗi mức cược một hũ riêng</span></div>
            <p className="pk-hint">
              🔴 Nút này <b>không nổ ngay</b>. Nó đặt một lệnh: <b>lần thả bi kế tiếp của người chơi đã chọn ở đúng mức cược đã chọn sẽ nổ hũ</b>,
              và người đó <b>phải thả đúng số bi đã đặt</b> — thả số bi khác hoặc mức khác thì lệnh vẫn nằm chờ. Lệnh xếp mọi bi vào ô giữa để
              thanh Lượt Quay đầy, vòng quay dừng ở BONUS, mini game mở và nổ hũ: người chơi thấy đúng một lần nổ bình thường.
            </p>
            <div className="pk-form">
              <label className="pk-field">
                <span>Người chơi</span>
                <input className="input" value={popWho} placeholder="tài khoản" onChange={(e) => setPopWho(e.target.value)} />
              </label>
              <label className="pk-field">
                <span>Hũ (mức cược)</span>
                <select className="input" value={popStake} onChange={(e) => setPopStake(Number(e.target.value))}>
                  {(board?.pools ?? []).map((pool) => (
                    <option key={pool.stake} value={pool.stake}>{money(pool.stake)} — hũ {money(pool.amount)}</option>
                  ))}
                </select>
              </label>
              <label className="pk-field">
                <span>Số bi</span>
                <select className="input" value={popBalls} onChange={(e) => setPopBalls(Number(e.target.value))}>
                  {(board?.ballCounts ?? []).map((count) => <option key={count} value={count}>{count} bi</option>)}
                </select>
              </label>
            </div>
            <div className="pk-actions">
              <button type="button" className="btn sm danger" disabled={busy || board === null} onClick={() => void pop()}>Hẹn nổ hũ</button>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Lệnh đang chờ</h3><span className="sub">{board?.orders.length ?? 0} lệnh · mỗi người chơi nhiều nhất một lệnh</span></div>
            <div className="table-wrap">
              <table className="tbl compact">
                <thead>
                  <tr><th>Người chơi</th><th>Lệnh</th><th>Mức cược</th><th>Đặt bởi</th><th style={{ textAlign: 'right' }}>Huỷ</th></tr>
                </thead>
                <tbody>
                  {(board?.orders ?? []).map((line) => (
                    <tr key={line.id}>
                      <td><b>{line.displayName}</b><div className="pk-dim">{line.username}</div></td>
                      <td>
                        {line.pop ? <span className="pill fail">NỔ HŨ</span> : <span className="pill">Đặt bi</span>}
                        <div className="pk-dim">
                          {line.steps.length} bi · {line.steps.map((bin) => (bin === 0 ? 'giữa' : `${multipliers[bin] ?? bin}×`)).join(', ')}
                        </div>
                      </td>
                      <td>{line.stake === null ? <span className="pk-dim">mức nào cũng hợp</span> : money(line.stake)}</td>
                      <td>{line.createdBy}<div className="pk-dim">{when(line.createdAt)}</div></td>
                      <td style={{ textAlign: 'right' }}>
                        <button type="button" className="btn sm" disabled={busy} onClick={() => void cancel(line.username)}>Huỷ</button>
                      </td>
                    </tr>
                  ))}
                  {(board?.orders.length ?? 0) === 0 ? <tr><td colSpan={5} className="tbl-empty">Không có lệnh nào đang chờ.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div className="pk-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Lượt thả gần nhất</h3><span className="sub">{board?.spins.length ?? 0} lượt</span></div>
            <div className="table-wrap pk-scroll">
              <table className="tbl compact">
                <thead>
                  <tr><th>Người chơi</th><th className="num">Cược</th><th className="num">Trả</th><th>Lúc</th></tr>
                </thead>
                <tbody>
                  {(board?.spins ?? []).map((spin) => (
                    <tr key={spin.id}>
                      <td>
                        <b>{spin.displayName}</b>{spin.test ? <small className="pk-tag">TEST</small> : null}
                        <div className="pk-dim">
                          {spin.kind === 2 ? 'Thử Vận May' : `${spin.balls} bi × ${money(spin.stake)}`}
                          {SOURCES[spin.outcomeFrom] ? <b className="pk-lever"> · {SOURCES[spin.outcomeFrom]}</b> : null}
                        </div>
                      </td>
                      <td className="num">{spin.totalBet === 0 ? '—' : money(spin.totalBet)}</td>
                      <td className="num">
                        {money(spin.paid)}
                        {spin.jackpotWon > 0 ? <div className="pk-jp">hũ {money(spin.jackpotWon)}</div> : null}
                      </td>
                      <td className="pk-dim">{when(spin.at)}</td>
                    </tr>
                  ))}
                  {(board?.spins.length ?? 0) === 0 ? <tr><td colSpan={4} className="tbl-empty">Chưa có lượt thả nào.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người chơi trong kỳ</h3><span className="sub">{from} → {to}</span></div>
            <div className="table-wrap pk-scroll">
              <table className="tbl compact">
                <thead>
                  <tr><th>Người chơi</th><th className="num">Cược</th><th className="num">Nhà cái</th></tr>
                </thead>
                <tbody>
                  {(board?.players ?? []).map((player) => (
                    <tr key={player.username}>
                      <td><b>{player.displayName}</b>{player.test ? <small className="pk-tag">TEST</small> : null}<div className="pk-dim">{player.username} · {player.spins} lượt</div></td>
                      <td className="num">{money(player.totalBet)}</td>
                      <td className="num"><HouseNet value={player.houseNet} /></td>
                    </tr>
                  ))}
                  {(board?.players.length ?? 0) === 0 ? <tr><td colSpan={3} className="tbl-empty">Chưa ai chơi trong kỳ này.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Từng ngày</h3><span className="sub">ngày nghiệp vụ, giờ Việt Nam</span></div>
            <div className="table-wrap pk-scroll">
              <table className="tbl compact">
                <thead>
                  <tr><th>Ngày</th><th className="num">Lượt</th><th className="num">Cược</th><th className="num">Nhà cái</th></tr>
                </thead>
                <tbody>
                  {[...(board?.days ?? [])].reverse().map((day) => (
                    <tr key={day.day ?? ''}>
                      <td>{day.day}</td>
                      <td className="num">{day.spins}</td>
                      <td className="num">{compact(day.totalBet)}</td>
                      <td className="num"><HouseNet value={day.houseNet} /></td>
                    </tr>
                  ))}
                  {(board?.days.length ?? 0) === 0 ? <tr><td colSpan={4} className="tbl-empty">Đang tải…</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      </div>
    </div>
  )
}
