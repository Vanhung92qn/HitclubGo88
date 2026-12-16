import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './keno.css'

// Chỉnh cầu — Keno 2415 (the gen-B portals' Keno: twenty balls of 80, one table "Quick Keno 1"; docs/cong/go88/HOP-DONG-KENO.md). The live round — its phases,
// its twenty balls (hidden until the bets close: the board never gives them before, V691), the nineteen gates with the real money on them — beside the set
// result: twenty balls of the eighty, laid at the next close in an order it draws, with what they would leave the house on the money on the table (the
// version's own rules, worked out by the server: KenoTwentyOfEightyResultAdmin), and the house's best of the fair draws auto-lose weighs; then the last
// rounds and the real bettors. Auto-lose itself is on the Auto thua page.
const GID = 2415
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 40
const TWENTY = 20
const BALLS = 80
const HIGHEST_LOW = 40

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = api.KenoTwentyOfEightyTable
type Round = NonNullable<Table['round']>

const STEPS: ReadonlyArray<string> = ['Đặt cược', 'Quay bi', 'Trả thưởng']

// The gates by the client's bet_type, as the client names them (KenoController getTypeName) and lays them out by group.
const NAMES: Record<string, string> = {
  big: 'Tài', small: 'Xỉu', odd: 'Lẻ', even: 'Chẵn',
  big_odd: 'Tài Lẻ', small_odd: 'Xỉu Lẻ', big_even: 'Tài Chẵn', small_even: 'Xỉu Chẵn',
  dragon: 'Rồng', dt_tie: 'Hoà', tiger: 'Hổ', up: 'Trên', tie: 'Giữa', down: 'Dưới',
  gold: 'Kim', wood: 'Mộc', water: 'Thuỷ', fire: 'Hoả', earth: 'Thổ',
}
const ROWS: ReadonlyArray<{ cls: string; gates: ReadonlyArray<string> }> = [
  { cls: 'four', gates: ['big', 'small', 'odd', 'even'] },
  { cls: 'four', gates: ['big_odd', 'small_odd', 'big_even', 'small_even'] },
  { cls: 'six', gates: ['dragon', 'dt_tie', 'tiger', 'up', 'tie', 'down'] },
  { cls: 'five', gates: ['gold', 'wood', 'water', 'fire', 'earth'] },
]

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

/** "1.92" from hundredths of the stake, as the client prints a rate. */
function rate(hundredths: number): string {
  return (hundredths / 100).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

function names(wires: readonly string[] | undefined): string {
  return (wires ?? []).map((w) => NAMES[w] ?? w).join(' · ')
}

/** Where the round stands at `now` (the database's clock): betting up to the close, the balls up to the settlement, the payout up to the end. */
function phaseOf(round: Round, now: number): { index: number; to: number; waiting: boolean; voided: boolean } {
  const times = [round.opensAt, round.closesAt, round.settlesAt, round.endsAt].map((t) => Date.parse(t))
  if (round.status === 4 || round.status === 5) {
    return { index: 1, to: times[1], waiting: false, voided: true }
  }
  let index = times.findIndex((t, i) => i > 0 && now < t) - 1
  if (index < 0) index = now < times[0] ? 0 : 3
  if (round.status === 1 && index > 0) index = 0
  if (round.status === 2 && index > 1) index = 1
  if (index >= 3) return { index: 2, to: times[3], waiting: true, voided: false }
  return { index, to: times[index + 1], waiting: false, voided: false }
}

export default function KenoTwentyOfEighty({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [chosen, setChosen] = useState<number[]>([])
  const [preview, setPreview] = useState<api.KenoTwentyOfEightyPreview | null>(null)
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const picked = useRef(false)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const asked = Date.now()
      const r = await api.getKenoTwentyOfEightyTable(GID)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        if (!picked.current && r.value.pending) setChosen([...r.value.pending.balls].sort((a, b) => a - b))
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

  // What the chosen twenty would do, asked again whenever they or the money on the table change.
  const moneyKey = useMemo(() => JSON.stringify([table?.round?.counter, table?.gates.map((g) => g.stake)]), [table])
  useEffect(() => {
    if (chosen.length !== TWENTY) {
      setPreview(null)
      return
    }
    let alive = true
    void api.previewKenoTwentyOfEighty(GID, chosen).then((r) => {
      if (!alive) return
      if (r.ok) setPreview(r.value)
      else if (r.status === 401) onExpired()
    })
    return () => { alive = false }
  }, [chosen, moneyKey, onExpired])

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
  // A gate's money at every rate it was taken at, as one box.
  const gates = useMemo(() => {
    const by = new Map<string, { stake: number; players: number; paytable: number }>()
    for (const g of table?.gates ?? []) {
      const was = by.get(g.wire)
      by.set(g.wire, { stake: (was?.stake ?? 0) + g.stake, players: Math.max(was?.players ?? 0, g.players), paytable: g.paytable })
    }
    return by
  }, [table])
  const stake = (table?.gates ?? []).reduce((s, g) => s + g.stake, 0)
  const pending = table?.pending ?? null
  const drawn = round?.balls ?? null
  const fell = useMemo(() => new Set(drawn ?? []), [drawn])
  const wins = new Set(preview?.wins ?? [])

  function toggle(ball: number): void {
    setChosen((list) => (list.includes(ball) ? list.filter((b) => b !== ball) : list.length < TWENTY ? [...list, ball].sort((a, b) => a - b) : list))
  }

  async function chooseBest(): Promise<void> {
    setBusy(true)
    const r = await api.bestKenoTwentyOfEighty(GID)
    setBusy(false)
    if (r.ok) { setChosen([...r.value.balls].sort((a, b) => a - b)); setPreview(r.value) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không tìm được bộ bi.')
  }

  async function setCau(): Promise<void> {
    if (chosen.length !== TWENTY) return
    setBusy(true)
    const r = await api.setKenoTwentyOfEightyResult(GID, chosen, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt 20 bi — áp lúc chốt cược ${open ? `ván #${round?.counter}` : 'ván kế'}.`); setNote(''); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được bộ bi.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearKenoTwentyOfEightyResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ bộ bi chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  const box = (wire: string): ReactNode => {
    const g = gates.get(wire)
    const has = (g?.stake ?? 0) > 0
    return (
      <div key={wire} className={`kn-box${has ? ' has' : ''}${wins.has(wire) ? ' won' : ''}`} title={g ? `${g.players} người` : undefined}>
        <span className="kn-box-name">{NAMES[wire] ?? wire}</span>
        <small>{g ? rate(g.paytable) : ''}</small>
        {has && g ? <span className="kn-chip">{short(g.stake)}</span> : null}
      </div>
    )
  }

  return (
    <div className="kn-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Keno 2415</h1>
          <p className="page-sub reveal d1">Keno 20 bi / 80 của cổng Hitclub · Go88. Tiền thật từng cửa; đặt 20 bi cho lần chốt cược tới, kèm phần nhà cái giữ được ứng với bộ bi đó.</p>
        </div>
        <div className="page-actions reveal d2">
          <span className="kn-gn"><small>Phiên</small>#{round?.counter ?? '—'}</span>
        </div>
      </div>

      <div className="kn-top">
        <div className="kn-left">
          <div className="card card-pad reveal d2">
            <div className="kn-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < 1 ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
                return <span key={name} className={`kn-step ${state}`}>{name}{state === 'now' && left !== null ? <b> {left}s</b> : null}</span>
              })}
            </div>
            <div className="kn-result">
              {phase?.voided ? <span className="kn-void">Ván hoàn tiền</span> : drawn ? (
                <>
                  {drawn.map((b) => <span key={b} className={`kn-ball ${b <= HIGHEST_LOW ? 'low' : 'high'}`}>{b}</span>)}
                  <b className="kn-total">{round?.total}</b>
                  {round?.houseNet !== undefined ? <span className={round.houseNet >= 0 ? 'kn-up' : 'kn-down'}>nhà cái {signed(round.houseNet)}</span> : null}
                  {round?.steered ? <small className="kn-steered" title="Cần gạt đã chọn bộ bi này">đã lái</small> : null}
                  <div className="kn-dim">{round?.lowCount} bi 1–40 · thắng: {names(round?.wins)}</div>
                </>
              ) : <span className="kn-dim">Bi chỉ hiện khi ván đã khoá cược.</span>}
            </div>

            <div className="kn-board">
              {ROWS.map((row) => <div key={row.gates.join()} className={`kn-row ${row.cls}`}>{row.gates.map((g) => box(g))}</div>)}
            </div>

            <div className="kn-foot">
              <span>Cửa <b>{money(stake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Các ván trước</h3><span className="sub">{table?.history.length ?? 0} ván gần nhất</span></div>
            <div className="kn-road">
              {(table?.history ?? []).slice(0, ROAD_SHOWN).map((h) => (
                <span
                  key={h.counter}
                  className={`kn-dot ${h.wins.includes('big') ? 'tai' : 'xiu'}${h.steered ? ' steered' : ''}`}
                  title={`Ván #${h.counter}: ${h.balls.join(' ')} · ${names(h.wins)}${h.steered ? ' — đã lái' : ''}`}
                >
                  {h.total}
                </span>
              ))}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người cược thật</h3><span className="sub">{round ? `ván #${round.counter} · ${table?.bettors.length ?? 0} người` : '—'}</span></div>
            <div className="table-wrap">
              <table className="tbl compact">
                <thead>
                  <tr><th>Người chơi · IP</th><th className="num">Số dư</th><th>Cửa</th><th className="num">Trả</th><th className="num">Lãi/lỗ đời</th></tr>
                </thead>
                <tbody>
                  {(table?.bettors ?? []).map((b) => (
                    <tr key={b.id}>
                      <td>
                        <b>{b.name}</b> <span className={`kn-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                        <div className="kn-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
                      </td>
                      <td className="num">{money(b.balance)}</td>
                      <td>
                        <b>{money(b.stake)}</b>
                        <div className="kn-dim">{b.gates.map((g) => `${NAMES[g.wire] ?? g.wire}: ${short(g.stake)}`).join(' · ')}</div>
                      </td>
                      <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
                      <td className={`num ${b.pnl > 0 ? 'kn-up' : b.pnl < 0 ? 'kn-down' : ''}`}>{signed(b.pnl)}</td>
                    </tr>
                  ))}
                  {(table?.bettors.length ?? 0) === 0 ? <tr><td colSpan={5} className="kn-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div className="kn-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt 20 bi</h3><span className="sub">áp lúc chốt cược · thứ tự rơi ngẫu nhiên</span></div>
            {pending ? (
              <div className="kn-pending">
                <div className="kn-pending-balls">{pending.balls.map((b) => <span key={b} className={`kn-ball ${b <= HIGHEST_LOW ? 'low' : 'high'}`}>{b}</span>)}</div>
                <div className="kn-pending-line">
                  <div><b>Đang chờ chốt cược</b><div className="kn-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div></div>
                  <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
                </div>
              </div>
            ) : null}
            <div className="kn-picker">
              {Array.from({ length: BALLS }, (_, i) => i + 1).map((b) => (
                <button
                  type="button"
                  key={b}
                  className={`kn-pick${chosen.includes(b) ? ' on' : ''}${fell.has(b) ? ' fell' : ''}`}
                  onClick={() => toggle(b)}
                  disabled={!chosen.includes(b) && chosen.length >= TWENTY}
                >
                  {b}
                </button>
              ))}
            </div>
            <div className="kn-preview">
              {preview ? (
                <>
                  <span>Tổng <b>{preview.total}</b></span>
                  <span>Nhà cái <b className={preview.houseNet >= 0 ? 'kn-up' : 'kn-down'}>{signed(preview.houseNet)}</b></span>
                  <span className="kn-dim">trả {money(preview.returned)} / thu {money(preview.staked)}</span>
                  <span className="kn-dim">{preview.lowCount} bi 1–40 · thắng: {names(preview.wins)}</span>
                </>
              ) : <span className="kn-dim">Chọn đủ 20 bi ({chosen.length}/20).</span>}
            </div>
            <div className="kn-buttons">
              <button type="button" className="btn sm" disabled={busy} onClick={() => void chooseBest()}>Nhà lời nhất</button>
              <button type="button" className="btn sm" disabled={busy || chosen.length === 0} onClick={() => setChosen([])}>Bỏ chọn</button>
            </div>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn kn-go" disabled={busy || chosen.length !== TWENTY} onClick={() => void setCau()}>
              {chosen.length !== TWENTY ? `Chọn 20 bi (${chosen.length}/20)` : 'Đặt bộ 20 bi'}
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}
