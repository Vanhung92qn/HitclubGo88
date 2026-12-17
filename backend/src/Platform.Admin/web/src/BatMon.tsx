import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './batmon.css'

// Chỉnh cầu — Bát Môn 601 (the gen-B portals' eight gates on four wheels; docs/cong/go88/HOP-DONG-BAT-MON.md). The round running — its phases, the
// gate each wheel stops on and the wheels' X2 cells (hidden until the bets close: the board never gives them before, V752), the real money on each
// gate — beside the set result: a gate per wheel, laid at the next close under the X2 cells it draws first (§8.3), with what it would leave the
// house between no X2 cell under a ball and every one (the game's own rules, worked out by the server: BatMonResultAdmin); the jackpot and its pop
// on a gate; the last rounds, a round by its number, the real bettors. Auto-lose itself is on the Auto thua page.
const GID = 601
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 40
const TABLE_SHOWN = 20
const WHEELS = 4
// The ask function's own guard (V752): an ask needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300

// The gates as the client names its bet entries (T058/DefineEightGate.ts:43-52, the same in both clients: eid = 100 + gate), by their colour.
const GATES: ReadonlyArray<string> = ['Vàng', 'Lục', 'Ngọc', 'Lam', 'Đỏ', 'Hồng', 'Tím', 'Xám']
const WHEEL_NAMES: ReadonlyArray<string> = ['Bánh 1', 'Bánh 2', 'Bánh 3', 'Bánh 4']
const STEPS: ReadonlyArray<string> = ['Đặt cược', 'Quay', 'Trả thưởng']
const LEVERS: Record<number, string> = { 1: 'Chỉnh cầu', 2: 'Auto thua' }
const ASKS: Record<number, string> = { 1: 'Chờ đóng cược', 2: 'Đã nổ', 3: 'Đã huỷ' }
const STATUSES: Record<number, string> = { 1: 'Đang nhận cược', 2: 'Đã khoá cược', 3: 'Đã trả thưởng', 4: 'Đã hoàn tiền', 5: 'Đang hoàn tiền' }
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = api.BatMonTable
type Round = NonNullable<Table['round']>
type Choice = ReadonlyArray<number | null>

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

function netClass(n: number): string {
  return n > 0 ? 'bm-up' : n < 0 ? 'bm-down' : 'bm-dim'
}

function gateName(gate: number): string {
  return GATES[gate] ?? `${gate}`
}

/** Four wheels on one gate: the jackpot's pattern, which only a pop lays (the set result refuses it). */
function isJackpotPattern(gates: readonly number[]): boolean {
  return gates.length === WHEELS && gates.every((g) => g === gates[0])
}

/** The four chosen gates, or null while a wheel has none. */
function fullOf(chosen: Choice): number[] | null {
  return chosen.every((g) => g !== null) ? (chosen as number[]) : null
}

/** Where the round stands at `now` (the database's clock): betting up to the close, the wheels up to the settlement, the payout up to the end. */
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

/** A gate's colour dot, its name beside it when asked. */
function Gate({ gate, named, x2 }: { gate: number; named?: boolean; x2?: boolean }): ReactNode {
  return (
    <span className={`bm-gate g${gate}${x2 ? ' x2' : ''}`} title={x2 ? `${gateName(gate)} — trên ô X2` : gateName(gate)}>
      <i />
      {named ? <b>{gateName(gate)}</b> : null}
    </span>
  )
}

/** The four wheels of a round: the gate each stopped on, its X2 cell, whether the ball sat on it. */
function Wheels({ gates, bonus, hits }: { gates: readonly number[]; bonus?: readonly number[]; hits?: readonly number[] }): ReactNode {
  return (
    <div className="bm-wheels">
      {gates.map((g, w) => (
        <div key={w} className={`bm-wheel${hits?.includes(w) ? ' hit' : ''}`}>
          <span className="bm-wheel-name">{WHEEL_NAMES[w]}</span>
          <Gate gate={g} named x2={hits?.includes(w)} />
          {bonus ? <small className="bm-dim">X2: {gateName(bonus[w])}</small> : null}
        </div>
      ))}
    </div>
  )
}

export default function BatMon({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [chosen, setChosen] = useState<Choice>([null, null, null, null])
  const [preview, setPreview] = useState<api.BatMonPreview | null>(null)
  const [note, setNote] = useState('')
  const [popNote, setPopNote] = useState('')
  const [lookup, setLookup] = useState('')
  const [looked, setLooked] = useState<Table | null>(null)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const picked = useRef(false)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const asked = Date.now()
      const r = await api.getBatMonTable(GID)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        if (!picked.current && r.value.pending) setChosen([...r.value.pending.gates])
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

  const full = fullOf(chosen)
  const settable = full !== null && !isJackpotPattern(full)

  // What the chosen gates would do, asked again whenever they, the round or the money on the table change.
  const moneyKey = useMemo(
    () => JSON.stringify([table?.round?.counter, table?.round?.status, table?.gates.map((g) => g.stake)]),
    [table],
  )
  useEffect(() => {
    const four = fullOf(chosen)
    if (four === null || isJackpotPattern(four)) {
      setPreview(null)
      return
    }
    let alive = true
    void api.previewBatMon(GID, four).then((r) => {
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
  const askable = round?.status === 1 && clock < Date.parse(round.closesAt) - LAST_MS
  const stakes = useMemo(() => new Map((table?.gates ?? []).map((g) => [g.gate, g])), [table])
  const stake = (table?.gates ?? []).reduce((s, g) => s + g.stake, 0)
  const pending = table?.pending ?? null
  const jackpot = table?.jackpot ?? null
  const stopped = new Set(round?.gates ?? [])
  const picked4 = new Set(full ?? [])

  function choose(wheel: number, gate: number): void {
    setChosen((list) => list.map((g, w) => (w === wheel ? (g === gate ? null : gate) : g)))
  }

  async function setCau(): Promise<void> {
    if (!settable || full === null) return
    setBusy(true)
    const r = await api.setBatMonResult(GID, full, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt ${full.map(gateName).join(' · ')} — áp lúc chốt cược ${open ? `ván #${round?.counter}` : 'ván kế'}.`); setNote(''); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearBatMonResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ kết quả chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function askPop(gate: number): Promise<void> {
    setBusy(true)
    const r = await api.askBatMonJackpot(GID, gate, popNote.trim() === '' ? null : popNote.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Hũ Bát Môn đang tắt (Jackpot:Games:601:Enabled), hoặc đăng ký đang mở.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.counter ?? '—'}`
    const name = gateName(gate)
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ cửa ${name} ở ${at}: lúc đóng cược, có người cược ${name} thì 4 bánh dừng ở ${name}, hũ chia cho người cược ${name} theo tiền cược.`)
      setPopNote('')
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced':
        toast('err', `${at} đã có kết quả đặt: huỷ kết quả chờ trước nếu muốn nổ hũ.`)
        break
      case 'standing':
        toast('info', `${at} đã có lệnh nổ.`)
        break
      case 'closed':
        toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.')
        break
      case 'no_pool':
        toast('err', 'Bát Môn chưa có hũ.')
        break
      default:
        toast('err', 'Không hẹn nổ được.')
    }
  }

  async function lookRound(counter: number): Promise<void> {
    if (!Number.isSafeInteger(counter) || counter < 1) {
      toast('err', 'Nhập số ván (từ 1).')
      return
    }
    const r = await api.getBatMonTable(GID, counter)
    if (r.ok) {
      if (r.value.round === null) toast('info', `Không có ván #${counter}.`)
      setLooked(r.value.round === null ? null : r.value)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không đọc được ván.')
  }

  const result = (r: Round | null, voided: boolean): ReactNode => {
    if (!r) return <span className="bm-dim">Chưa có ván.</span>
    if (voided) return <span className="bm-void">Ván hoàn tiền</span>
    if (!r.gates) return <span className="bm-dim">Kết quả và ô X2 chỉ hiện khi ván đã khoá cược.</span>
    return (
      <>
        <Wheels gates={r.gates} bonus={r.bonusGates} hits={r.hits} />
        <div className="bm-result-line">
          {r.houseNet !== undefined ? <span className={netClass(r.houseNet)}>nhà cái {signed(r.houseNet)}</span> : null}
          {r.staked !== undefined ? <span className="bm-dim">thu {money(r.staked)} · trả {money(r.paid ?? 0)}</span> : null}
          {r.lever ? <small className="bm-lever" title="Cần gạt đã chọn kết quả này">{LEVERS[r.lever] ?? r.lever}</small> : null}
          {r.jackpot ? <small className="bm-jp">Nổ hũ</small> : null}
        </div>
      </>
    )
  }

  const bettors = (rows: Table['bettors']): ReactNode => (
    <div className="table-wrap">
      <table className="tbl compact">
        <thead>
          <tr><th>Người chơi · IP</th><th className="num">Số dư</th><th>Cửa</th><th className="num">Trả</th><th className="num">Lãi/lỗ đời</th></tr>
        </thead>
        <tbody>
          {rows.map((b) => (
            <tr key={b.id}>
              <td>
                <b>{b.name}</b> <span className={`bm-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                <div className="bm-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
              </td>
              <td className="num">{money(b.balance)}</td>
              <td>
                <b>{money(b.stake)}</b>
                <div className="bm-chips">{b.gates.map((g) => <span key={g.gate} className="bm-chip-line"><Gate gate={g.gate} /> {short(g.stake)}</span>)}</div>
              </td>
              <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
              <td className={`num ${netClass(b.pnl)}`}>{signed(b.pnl)}</td>
            </tr>
          ))}
          {rows.length === 0 ? <tr><td colSpan={5} className="bm-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
        </tbody>
      </table>
    </div>
  )

  return (
    <div className="bm-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Bát Môn</h1>
          <p className="page-sub reveal d1">
            Bát Môn 4 bánh × 8 cửa của cổng Hitclub · Go88. Tiền thật từng cửa; đặt một cửa cho mỗi bánh, áp lúc chốt cược tới — ô X2 vẫn rút ngẫu nhiên
            nên phần nhà cái giữ nằm giữa hai mức. Auto thua đặt ở trang Auto thua.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <span className="bm-gn"><small>Phiên</small>#{round?.counter ?? '—'}</span>
        </div>
      </div>

      <div className="bm-top">
        <div className="bm-left">
          <div className="card card-pad reveal d2">
            <div className="bm-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < 1 ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
                return <span key={name} className={`bm-step ${state}`}>{name}{state === 'now' && left !== null ? <b> {left}s</b> : null}</span>
              })}
            </div>
            <div className="bm-result">{result(round, phase?.voided ?? false)}</div>

            <div className="bm-board">
              {GATES.map((name, gate) => {
                const g = stakes.get(gate)
                const has = (g?.stake ?? 0) > 0
                return (
                  <div
                    key={name}
                    className={`bm-box g${gate}${has ? ' has' : ''}${stopped.has(gate) ? ' won' : ''}${picked4.has(gate) ? ' picked' : ''}`}
                    title={g ? `${g.players} người` : undefined}
                  >
                    <i />
                    <span className="bm-box-name">{name}</span>
                    <small>{has && g ? short(g.stake) : '—'}</small>
                  </div>
                )
              })}
            </div>

            <div className="bm-foot">
              <span>Cửa <b>{money(stake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
              {round ? <span className="bm-dim">{STATUSES[round.status] ?? round.status}</span> : null}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Các ván trước</h3><span className="sub">{table?.history.length ?? 0} ván gần nhất · viền vàng: cần gạt</span></div>
            <div className="bm-road">
              {(table?.history ?? []).slice(0, ROAD_SHOWN).map((h) => (
                <span
                  key={h.counter}
                  className={`bm-dot${h.lever ? ' steered' : ''}${h.jackpot ? ' jp' : ''}`}
                  title={`Ván #${h.counter}: ${h.gates.map(gateName).join(' · ')}${h.hits.length ? ` · X2 trúng bánh ${h.hits.map((w) => w + 1).join(', ')}` : ''}${h.lever ? ` — ${LEVERS[h.lever] ?? h.lever}` : ''}${h.jackpot ? ' — nổ hũ' : ''}`}
                >
                  {h.gates.map((g, w) => <i key={w} className={`g${g}${h.hits.includes(w) ? ' x2' : ''}`} />)}
                </span>
              ))}
            </div>
            <div className="table-wrap bm-history">
              <table className="tbl compact">
                <thead>
                  <tr><th>Ván</th><th>Kết quả</th><th>X2</th><th className="num">Người</th><th className="num">Thu</th><th className="num">Trả</th><th className="num">Nhà cái</th></tr>
                </thead>
                <tbody>
                  {(table?.history ?? []).slice(0, TABLE_SHOWN).map((h) => (
                    <tr key={h.counter}>
                      <td>
                        <button type="button" className="bm-link" onClick={() => { setLookup(`${h.counter}`); void lookRound(h.counter) }}>
                          #{h.counter}
                        </button>
                        {h.lever ? <small className="bm-lever">{LEVERS[h.lever] ?? h.lever}</small> : null}
                        {h.jackpot ? <small className="bm-jp">Nổ hũ</small> : null}
                      </td>
                      <td>{h.gates.map((g, w) => <Gate key={w} gate={g} x2={h.hits.includes(w)} />)}</td>
                      <td>{h.bonusGates.map((g, w) => <Gate key={w} gate={g} />)}</td>
                      <td className="num">{h.players}</td>
                      <td className="num">{money(h.stake)}</td>
                      <td className="num">{money(h.returned)}</td>
                      <td className={`num ${netClass(h.stake - h.returned)}`}>{signed(h.stake - h.returned)}</td>
                    </tr>
                  ))}
                  {(table?.history.length ?? 0) === 0 ? <tr><td colSpan={7} className="bm-dim">Chưa có ván đã trả thưởng.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người cược thật</h3><span className="sub">{round ? `ván #${round.counter} · ${table?.bettors.length ?? 0} người` : '—'}</span></div>
            {bettors(table?.bettors ?? [])}
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Xem lại một ván</h3><span className="sub">kết quả, ô X2, người cược thật</span></div>
            <form className="bm-lookup" onSubmit={(e) => { e.preventDefault(); void lookRound(Number.parseInt(lookup.trim(), 10)) }}>
              <input className="input" inputMode="numeric" placeholder="Số ván" value={lookup} onChange={(e) => setLookup(e.target.value)} />
              <button type="submit" className="btn sm">Xem</button>
              {looked ? <button type="button" className="btn sm" onClick={() => setLooked(null)}>Đóng</button> : null}
            </form>
            {looked?.round ? (
              <div className="bm-looked">
                <div className="bm-dim">Ván #{looked.round.counter} · {STATUSES[looked.round.status] ?? looked.round.status}</div>
                <div className="bm-result">{result(looked.round, looked.round.status === 4 || looked.round.status === 5)}</div>
                {bettors(looked.bettors)}
              </div>
            ) : null}
          </div>
        </div>

        <div className="bm-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt kết quả</h3><span className="sub">áp lúc chốt cược · ô X2 vẫn rút ngẫu nhiên</span></div>
            {pending ? (
              <div className="bm-pending">
                <div className="bm-pending-gates">{pending.gates.map((g, w) => <Gate key={w} gate={g} named />)}</div>
                <div className="bm-pending-line">
                  <div><b>Đang chờ chốt cược</b><div className="bm-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div></div>
                  <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
                </div>
              </div>
            ) : null}
            <div className="bm-picker">
              {WHEEL_NAMES.map((wheel, w) => (
                <div key={wheel} className="bm-pick-row">
                  <span className="bm-pick-wheel">{wheel}</span>
                  {GATES.map((name, gate) => (
                    <button
                      type="button"
                      key={name}
                      className={`bm-pick g${gate}${chosen[w] === gate ? ' on' : ''}`}
                      title={name}
                      aria-label={`${wheel}: ${name}`}
                      aria-pressed={chosen[w] === gate}
                      onClick={() => choose(w, gate)}
                    >
                      <i />
                    </button>
                  ))}
                </div>
              ))}
            </div>
            <div className="bm-preview">
              {full !== null && !settable ? (
                <span className="bm-down">4 bánh cùng một cửa là mẫu nổ hũ: chỉ lệnh nổ hũ ra được.</span>
              ) : preview ? (
                <>
                  <span>Nhà cái <b className={netClass(preview.leastHouseNet)}>{signed(preview.leastHouseNet)}</b> đến <b className={netClass(preview.mostHouseNet)}>{signed(preview.mostHouseNet)}</b></span>
                  <span className="bm-dim">trả {money(preview.leastReturned)} – {money(preview.mostReturned)} / thu {money(preview.staked)}</span>
                  {preview.houseNet !== null ? (
                    <span className="bm-dim">với ô X2 của ván: nhà cái <b className={netClass(preview.houseNet)}>{signed(preview.houseNet)}</b></span>
                  ) : null}
                </>
              ) : <span className="bm-dim">Chọn một cửa cho mỗi bánh ({chosen.filter((g) => g !== null).length}/4).</span>}
            </div>
            <div className="bm-buttons">
              <button type="button" className="btn sm" disabled={busy || chosen.every((g) => g === null)} onClick={() => setChosen([null, null, null, null])}>Bỏ chọn</button>
            </div>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn bm-go" disabled={busy || !settable} onClick={() => void setCau()}>
              {full === null ? `Chọn đủ 4 bánh (${chosen.filter((g) => g !== null).length}/4)` : settable ? 'Đặt kết quả' : 'Không đặt được mẫu nổ'}
            </button>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Hũ Bát Môn</h3><span className="sub">nổ = 4 bánh cùng một cửa</span></div>
            {jackpot ? (
              <>
                <div className="bm-pot"><b>{money(jackpot.amount)}</b><span className="bm-dim">mầm {short(jackpot.seed)} · góp {jackpot.contributionBps / 100}% tiền cược{jackpot.cap ? ` · trần ${short(jackpot.cap)}` : ''}</span></div>
                <div className="bm-pop">
                  {GATES.map((name, gate) => (
                    <button
                      type="button"
                      key={name}
                      className={`bm-pick g${gate}`}
                      title={`Nổ hũ cửa ${name}`}
                      aria-label={`Nổ hũ cửa ${name}`}
                      disabled={busy || !askable}
                      onClick={() => void askPop(gate)}
                    >
                      <i />
                    </button>
                  ))}
                </div>
                <input className="input" placeholder="Ghi chú lệnh nổ (không bắt buộc)" maxLength={NOTE_MAX} value={popNote} onChange={(e) => setPopNote(e.target.value)} />
                <p className="bm-hint">
                  Lệnh áp vào ván đang nhận cược (trước khi khoá cược hơn 1 giây). Có kết quả đặt đang chờ thì kết quả đặt đi trước; không ai cược cửa đó
                  thì lệnh huỷ. Công tắc hũ (Jackpot:Games:601:Enabled) đang tắt thì lệnh bị từ chối.
                </p>
                <div className="bm-asks">
                  {jackpot.asks.map((a) => (
                    <div key={a.id} className={`bm-ask s${a.status}`}>
                      <Gate gate={a.gate} named />
                      <span>ván #{a.gn}</span>
                      <b>{ASKS[a.status] ?? a.status}</b>
                      {a.amount !== null ? <span>{money(a.amount)} · {a.realShares} người thật nhận {money(a.realPaid)}</span> : null}
                      <span className="bm-dim">{a.askedBy}{a.reason ? ` · ${a.reason}` : ''}{a.note ? ` · ${a.note}` : ''}</span>
                    </div>
                  ))}
                  {jackpot.asks.length === 0 ? <span className="bm-dim">Chưa có lệnh nổ.</span> : null}
                </div>
              </>
            ) : <span className="bm-dim">Bát Môn chưa có hũ.</span>}
          </div>
        </div>
      </div>
    </div>
  )
}
