import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './roulette.css'

// Chỉnh cầu — Roulette 3D (gid 427; docs/THIET-KE-ROULETTE.md §4.13). The live table as the game lays it out — the phases, the number (hidden until the bets close: the board never gives
// it before, V192), the felt with the real money on it — beside the set result: one of the 37 numbers, laid at the next close, each with what it would leave the house on the money on the
// table (the game's own rules, RouletteResultAdmin); then the road and the hot and cold numbers as the client shows them, the real bettors.
const GID = 427
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 40

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = api.RouletteTable
type Round = NonNullable<Table['round']>

const STEPS: ReadonlyArray<string> = ['Chuẩn bị', 'Đặt cược', 'Khoá', 'Trả thưởng']

// The outside bets by gate id, as the felt lays them out (GameDefine3959.ts; the id of a number's straight is the number + 1).
const COLUMNS: ReadonlyArray<{ gate: number; name: string }> = [{ gate: 151, name: '2:1' }, { gate: 150, name: '2:1' }, { gate: 149, name: '2:1' }]
const DOZENS: ReadonlyArray<{ gate: number; name: string }> = [{ gate: 152, name: '1 – 12' }, { gate: 153, name: '13 – 24' }, { gate: 154, name: '25 – 36' }]
const EVEN_MONEY: ReadonlyArray<{ gate: number; name: string }> = [
  { gate: 159, name: '1 – 18' }, { gate: 158, name: 'Chẵn' }, { gate: 155, name: 'Đỏ' }, { gate: 156, name: 'Đen' }, { gate: 157, name: 'Lẻ' }, { gate: 160, name: '19 – 36' },
]
const POP_REFUSED: Record<string, string> = {
  closed: 'Không có ván đang nhận cược.',
  wallet: 'Có người thật đang cược đúng số này.',
  forced: 'Đang có số đã đặt: hãy huỷ số chờ trước.',
  standing: 'Ván này đã có lệnh nổ.',
  no_pool: 'Game chưa có hũ.',
  gate: 'Chỉ nổ ở một số.',
}
const IS_OUTSIDE = (gate: number): boolean => gate >= 149
const IS_STRAIGHT = (gate: number): boolean => gate <= 37

const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function signed(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n))
}

/** A compact amount of money on the table: 1,2tr · 340k · 2,1 tỷ. */
function short(a: number): string {
  const fmt = (v: number, digits: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: digits })
  if (a >= 1e9) return `${fmt(a / 1e9, 2)} tỷ`
  if (a >= 1e6) return `${fmt(a / 1e6, a >= 1e8 ? 0 : 1)}tr`
  if (a >= 1e3) return `${fmt(a / 1e3, 0)}k`
  return `${a}`
}

/** A compact gain or loss of the house: +1,2tr · −340k. */
function shortNet(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + short(Math.abs(n))
}

/** Where the round stands at `now` (the database's clock), as the table tells it (RouletteNarration.Shown): closed is locked until it is settled; refunded stays locked. */
function phaseOf(round: Round, now: number): { index: number; from: number; to: number; waiting: boolean; voided: boolean } {
  const times = [round.opensAt, round.bettingAt, round.closesAt, round.settlesAt, round.endsAt].map((t) => Date.parse(t))
  if (round.status === 4 || round.status === 5) {
    return { index: 2, from: times[2], to: times[2], waiting: false, voided: true }
  }
  let index = times.findIndex((t, i) => i > 0 && now < t) - 1
  if (index < 0) {
    index = now < times[0] ? 0 : 4
  }
  if ((round.status === 1 || round.status === 2) && index > 2) index = 2
  if (index >= 4) {
    return { index: 3, from: times[4], to: times[4], waiting: true, voided: false }
  }
  return { index, from: times[index], to: times[index + 1], waiting: false, voided: false }
}

export default function Roulette({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [number, setNumber] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [autoLose, setAutoLose] = useState<number | null>(null)
  const [autoDraft, setAutoDraft] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const picked = useRef(false)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const asked = Date.now()
      const r = await api.getRouletteTable(GID)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        if (!picked.current && r.value.pending) setNumber(r.value.pending.number)
        picked.current = true
      } else if (r.status === 401) {
        onExpired()
      }
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [reload, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(h)
  }, [])

  useEffect(() => {
    let alive = true
    void api.getAutoLose(GID).then((r) => {
      if (!alive) return
      if (r.ok) { setAutoLose(r.value); setAutoDraft(r.value) }
      else if (r.status === 401) onExpired()
    })
    return () => { alive = false }
  }, [onExpired])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  const clock = now + offset
  const round = table?.round ?? null
  const phase = round ? phaseOf(round, clock) : null
  const left = phase && !phase.waiting && !phase.voided ? Math.max(0, Math.ceil((phase.to - clock) / 1000)) : null
  const open = round?.status === 1 && clock < Date.parse(round.closesAt)
  const stakes = useMemo(() => new Map((table?.gates ?? []).map((g) => [g.gate, g.stake])), [table])
  const totalStake = [...stakes.values()].reduce((s, v) => s + v, 0)
  const numbers = table?.numbers ?? []
  const colorOf = (n: number): string => numbers[n]?.color ?? 'green'
  const insideBets = (table?.gates ?? []).filter((g) => !IS_OUTSIDE(g.gate) && !IS_STRAIGHT(g.gate) && g.stake > 0)
  const bestNet = numbers.length > 0 ? Math.max(...numbers.map((n) => n.houseNet)) : 0
  const pending = table?.pending ?? null

  // The numbers that leave the house the most, one of them at random: auto-lose's own rule (AutoLose.Worst).
  function chooseBest(): void {
    const best = numbers.filter((n) => n.houseNet === bestNet)
    if (best.length > 0) setNumber(best[Math.floor(Math.random() * best.length)].number)
  }

  async function setCau(): Promise<void> {
    if (number === null) return
    setBusy(true)
    const r = await api.setRouletteResult(GID, number, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt số ${number} — áp lúc chốt cược ${open ? `ván #${round?.gn}` : 'ván kế'}.`); setNote(''); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được số.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearRouletteResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ số chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  // The jackpot's ask, of the round running, on the chosen number's gate (number + 1): the admin's own, by the same call as Rồng Hổ's (V193).
  async function popJackpot(): Promise<void> {
    if (number === null) return
    setBusy(true)
    const r = await api.askRongHoJackpot(GID, number + 1, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Chỉ nổ được khi đăng ký đóng.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
    } else if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ số ${number} ở ván #${r.value.gn ?? round?.gn}.`)
      setReload((x) => x + 1)
    } else {
      toast('err', POP_REFUSED[r.value.reason ?? ''] ?? 'Không hẹn nổ được.')
    }
  }

  async function saveAutoLose(): Promise<void> {
    setBusy(true)
    const r = await api.setAutoLose(GID, autoDraft)
    setBusy(false)
    if (r.ok) { setAutoLose(r.value); setAutoDraft(r.value); toast('ok', r.value === 0 ? 'Đã tắt auto thua.' : `Auto thua ${r.value}% ván.`) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không lưu được auto thua.')
  }

  const cell = (gate: number, label: ReactNode, cls: string): ReactNode => {
    const stake = stakes.get(gate) ?? 0
    return (
      <div key={gate} className={`rl-cell ${cls}${stake > 0 ? ' has' : ''}`}>
        <span className="rl-cell-name">{label}</span>
        {stake > 0 ? <span className="rl-chip">{short(stake)}</span> : null}
      </div>
    )
  }

  return (
    <div className="rl-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Roulette</h1>
          <p className="page-sub reveal d1">Bàn đang chạy và tiền thật từng cửa. Đặt một số cho lần chốt cược tới, kèm phần nhà cái giữ được ứng với từng số.</p>
        </div>
        <div className="page-actions reveal d2">
          <span className="rl-gn"><small>Phiên</small>#{round?.gn ?? '—'}</span>
        </div>
      </div>

      <div className="rl-top">
        <div className="rl-left">
          <div className="card card-pad reveal d2">
            <div className="rl-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < 2 ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
                return <span key={name} className={`rl-step ${state}`}>{name}{state === 'now' && left !== null ? <b> {left}s</b> : null}</span>
              })}
              <span className={`rl-result ${round?.result != null ? colorOf(round.result) : phase?.voided ? 'void' : ''}`}>
                {phase?.voided ? 'Hoàn' : round?.result != null ? round.result : '?'}
                {round?.steered ? <small title="Cần gạt đã chọn số này">đã lái</small> : null}
              </span>
            </div>

            <div className="rl-felt">
              {cell(1, '0', 'zero green')}
              <div className="rl-numbers">
                {[2, 1, 0].map((row) => Array.from({ length: 12 }, (_, column) => {
                  const n = column * 3 + row + 1
                  return cell(n + 1, n, colorOf(n))
                }))}
              </div>
              <div className="rl-columns">{COLUMNS.map((c) => cell(c.gate, c.name, 'outside'))}</div>
              <div className="rl-dozens">{DOZENS.map((c) => cell(c.gate, c.name, 'outside'))}</div>
              <div className="rl-even">{EVEN_MONEY.map((c) => cell(c.gate, c.name, 'outside'))}</div>
            </div>

            {insideBets.length > 0 ? (
              <div className="rl-inside">
                <span className="rl-inside-title">Cửa trong</span>
                {insideBets.map((g) => <span key={g.gate} className="rl-inside-bet">{g.name} <b>{short(g.stake)}</b></span>)}
              </div>
            ) : null}

            <div className="rl-foot">
              <span>Tiền thật <b>{money(totalStake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
              <span>Bàn ảo không tính</span>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Cầu</h3><span className="sub">{table?.history.length ?? 0} ván gần nhất</span></div>
            <div className="rl-road">
              {(table?.history ?? []).slice(0, ROAD_SHOWN).map((h) => (
                <span key={h.gn} className={`rl-ball ${colorOf(h.number)}${h.steered ? ' steered' : ''}`} title={`Ván #${h.gn}${h.steered ? ' — đã lái' : ''}`}>{h.number}</span>
              ))}
            </div>
            <div className="rl-marks">
              <span className="rl-mark-title">Nóng</span>
              {(table?.hot ?? []).map((n) => <span key={n} className={`rl-ball ${colorOf(n)}`}>{n}</span>)}
              <span className="rl-mark-title">Lạnh</span>
              {(table?.cold ?? []).map((n) => <span key={n} className={`rl-ball ${colorOf(n)}`}>{n}</span>)}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người cược thật</h3><span className="sub">{round ? `ván #${round.gn} · ${table?.bettors.length ?? 0} người` : '—'}</span></div>
            <div className="table-wrap">
              <table className="tbl compact">
                <thead>
                  <tr><th>Người chơi · IP</th><th className="num">Số dư</th><th>Cược</th><th className="num">Đã huỷ</th><th className="num">Trả</th><th className="num">Lãi/lỗ đời</th></tr>
                </thead>
                <tbody>
                  {(table?.bettors ?? []).map((b) => (
                    <tr key={b.id}>
                      <td>
                        <b>{b.name}</b> <span className={`rl-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                        <div className="rl-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
                      </td>
                      <td className="num">{money(b.balance)}</td>
                      <td>
                        <b>{money(b.stake)}</b>
                        <div className="rl-dim">{b.gates.map((g) => `${table?.gates.find((x) => x.gate === g.gate)?.name ?? g.gate}: ${short(g.stake)}`).join(' · ')}</div>
                      </td>
                      <td className="num">{b.cancelled > 0 ? money(b.cancelled) : '—'}</td>
                      <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
                      <td className={`num ${b.pnl > 0 ? 'rl-up' : b.pnl < 0 ? 'rl-down' : ''}`}>{signed(b.pnl)}</td>
                    </tr>
                  ))}
                  {(table?.bettors.length ?? 0) === 0 ? <tr><td colSpan={6} className="rl-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div className="rl-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt số</h3><span className="sub">áp lúc chốt cược</span></div>
            {pending ? (
              <div className="rl-pending">
                <span className={`rl-ball big ${colorOf(pending.number)}`}>{pending.number}</span>
                <div>
                  <b>Đang chờ chốt cược</b>
                  <div className="rl-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div>
                </div>
                <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
              </div>
            ) : null}
            <div className="rl-picker">
              {numbers.map((n) => (
                <button
                  type="button"
                  key={n.number}
                  className={`rl-pick ${n.color}${number === n.number ? ' on' : ''}${n.houseNet === bestNet && totalStake > 0 ? ' best' : ''}`}
                  onClick={() => setNumber(n.number)}
                  title={`Số ${n.number}: nhà cái ${signed(n.houseNet)}`}
                >
                  <b>{n.number}</b>
                  <small className={n.houseNet > 0 ? 'rl-up' : n.houseNet < 0 ? 'rl-down' : ''}>{n.houseNet === 0 ? '·' : shortNet(n.houseNet)}</small>
                </button>
              ))}
            </div>
            <button type="button" className="btn sm rl-best" disabled={busy || numbers.length === 0} onClick={chooseBest}>Nhà lời nhất</button>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn rl-go" disabled={busy || number === null} onClick={() => void setCau()}>
              {number === null ? 'Chọn một số' : `Đặt số ${number}`}
            </button>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Hũ Thần Tài</h3><span className="sub">{table?.jackpot == null ? 'chưa có hũ' : money(table.jackpot)}</span></div>
            <p className="rl-dim">Nổ ở số đang chọn, cho khách ảo trên số đó, tại lần chốt cược của ván đang chạy. Người thật cược đúng số, hoặc có số đã đặt, thì lệnh bị huỷ.</p>
            <button type="button" className="btn rl-go" disabled={busy || number === null || !open} onClick={() => void popJackpot()}>
              {number === null ? 'Chọn một số' : `Nổ hũ số ${number} · phiên #${round?.gn ?? '—'}`}
            </button>
            {table?.ask ? (
              <p className="rl-dim">
                Lệnh số {table.ask.gate - 1}: {table.ask.status === 1 ? 'đang chờ chốt cược' : table.ask.status === 2 ? `đã nổ ${money(table.ask.amount ?? 0)}` : table.ask.reason ?? 'đã huỷ'}
              </p>
            ) : null}
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Auto thua</h3><span className="sub">{autoLose === null ? '—' : autoLose === 0 ? 'đang tắt' : `đang ${autoLose}% ván`}</span></div>
            <p className="rl-dim">Mỗi ván có cược thật, theo tỉ lệ này chọn số nhà cái giữ nhiều nhất. Số đã đặt được ưu tiên hơn.</p>
            <div className="rl-auto">
              <input type="range" min={0} max={100} value={autoDraft} onChange={(e) => setAutoDraft(Number(e.target.value))} aria-label="Tỉ lệ auto thua" />
              <b>{autoDraft}%</b>
              <button type="button" className="btn sm" disabled={busy || autoDraft === autoLose} onClick={() => void saveAutoLose()}>Lưu</button>
            </div>
          </div>
        </div>
      </div>
    </div>
  )
}
