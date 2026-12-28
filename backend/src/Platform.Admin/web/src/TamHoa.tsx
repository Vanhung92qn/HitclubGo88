import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './tamhoa.css'

// Chỉnh cầu — Tam Hoa 602 (the gen-B portals' one wheel of three gates; docs/cong/go88/HOP-DONG-TAM-HOA.md), a copy of Bát Môn's page. The round
// running — its phases, the gate shown, where it came from and the jackpot's reels (hidden until the bets close: the board never gives them before,
// and never the result drawn at the open, V792), the real money on each gate and what the virtual table's guests show there (V975, V1131) — beside
// the set result: a gate, laid at the next close (§8.3), with
// what it would leave the house (the game's own rules, worked out by the server: TamHoaResultAdmin); the jackpot and its pop on a gate; the last
// rounds, a round by its number, the real bettors. Auto-lose itself is on the Auto thua page.
const GID = 602
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 60
const TABLE_SHOWN = 20
// The ask function's own guard (V792): an ask needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300

// The gates as the client names them (DHI:105-121; CSV:10-12) by eid 1..3, with the colour of their buttons (Red, Green, Blue; contract §3).
const GATES: Record<number, string> = { 1: 'Ngô', 2: 'Thục', 3: 'Ngụy' }
const GATE_IDS: ReadonlyArray<number> = [1, 2, 3]
const STEPS: ReadonlyArray<string> = ['Đặt cược', 'Quay', 'Trả thưởng']
// Where the result shown came from (game.tamhoa_round.result_source): the draw is no lever.
const SOURCES: Record<number, string> = { 1: 'Rút', 2: 'Chỉnh cầu', 3: 'Auto thua', 4: 'Nổ hũ' }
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
type Table = api.TamHoaTable
type Round = NonNullable<Table['round']>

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
  return n > 0 ? 'th-up' : n < 0 ? 'th-down' : 'th-dim'
}

function gateName(gate: number): string {
  return GATES[gate] ?? `${gate}`
}

/** A lever's mark: the draw is none. */
function steered(source: number | null): boolean {
  return source !== null && source !== 1
}

/** Where the round stands at `now` (the database's clock): betting up to the close, the wheel up to the settlement, the payout up to the end. */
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
function Gate({ gate, named }: { gate: number; named?: boolean }): ReactNode {
  return (
    <span className={`th-gate g${gate}`} title={gateName(gate)}>
      <i />
      {named ? <b>{gateName(gate)}</b> : null}
    </span>
  )
}

/** The jackpot's four reels (1..4 each): the gate's coin on all four only when it popped. */
function Reels({ reels }: { reels: readonly number[] }): ReactNode {
  return <span className="th-reels" title="4 cuộn hũ">{reels.map((s, i) => <b key={i}>{s}</b>)}</span>
}

export default function TamHoa({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [chosen, setChosen] = useState<number | null>(null)
  const [preview, setPreview] = useState<api.TamHoaPreview | null>(null)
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
      const r = await api.getTamHoaTable(GID)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        if (!picked.current && r.value.pending) setChosen(r.value.pending.result)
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

  // What the chosen gate would do, asked again whenever it, the round or the money on the table change.
  const moneyKey = useMemo(
    () => JSON.stringify([table?.round?.counter, table?.round?.status, table?.gates.map((g) => g.stake)]),
    [table],
  )
  useEffect(() => {
    if (chosen === null) {
      setPreview(null)
      return
    }
    let alive = true
    void api.previewTamHoa(GID, chosen).then((r) => {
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
  const shown = useMemo(() => new Map((table?.virtual?.gates ?? []).map((g) => [g.gate, g])), [table])
  const shownStake = (table?.virtual?.gates ?? []).reduce((s, g) => s + g.stake, 0)
  const pending = table?.pending ?? null
  const jackpot = table?.jackpot ?? null

  async function setCau(): Promise<void> {
    if (chosen === null) return
    setBusy(true)
    const r = await api.setTamHoaResult(GID, chosen, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt ${gateName(chosen)} — áp lúc chốt cược ${open ? `ván #${round?.counter}` : 'ván kế'}.`); setNote(''); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearTamHoaResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ kết quả chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function askPop(gate: number): Promise<void> {
    setBusy(true)
    const r = await api.askTamHoaJackpot(GID, gate, popNote.trim() === '' ? null : popNote.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Hũ Tam Hoa đang tắt (Jackpot:Games:602:Enabled), hoặc đăng ký đang mở.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.counter ?? '—'}`
    const name = gateName(gate)
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ cửa ${name} ở ${at}: lúc đóng cược, kim dừng ở ${name} và 4 cuộn hũ cùng đồng ${name}; hũ chia cho người cược ${name} theo tiền cược.`)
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
        toast('err', 'Tam Hoa chưa có hũ.')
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
    const r = await api.getTamHoaTable(GID, counter)
    if (r.ok) {
      if (r.value.round === null) toast('info', `Không có ván #${counter}.`)
      setLooked(r.value.round === null ? null : r.value)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không đọc được ván.')
  }

  const result = (r: Round | null, voided: boolean): ReactNode => {
    if (!r) return <span className="th-dim">Chưa có ván.</span>
    if (voided) return <span className="th-void">Ván hoàn tiền</span>
    if (r.result === null) return <span className="th-dim">Kết quả chỉ hiện khi ván đã khoá cược.</span>
    return (
      <>
        <div className="th-result-gate">
          <Gate gate={r.result} named />
          {r.reels ? <Reels reels={r.reels} /> : null}
        </div>
        <div className="th-result-line">
          {r.houseNet !== undefined ? <span className={netClass(r.houseNet)}>nhà cái {signed(r.houseNet)}</span> : null}
          {r.staked !== undefined ? <span className="th-dim">thu {money(r.staked)} · trả {money(r.paid ?? 0)}</span> : null}
          {steered(r.source) ? <small className={r.source === 4 ? 'th-jp' : 'th-lever'} title="Cần gạt đã chọn kết quả này">{SOURCES[r.source ?? 0] ?? r.source}</small> : null}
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
                <b>{b.name}</b> <span className={`th-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                <div className="th-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
              </td>
              <td className="num">{money(b.balance)}</td>
              <td>
                <b>{money(b.stake)}</b>
                <div className="th-chips">{b.gates.map((g) => <span key={g.gate} className="th-chip-line"><Gate gate={g.gate} /> {short(g.stake)}</span>)}</div>
              </td>
              <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
              <td className={`num ${netClass(b.pnl)}`}>{signed(b.pnl)}</td>
            </tr>
          ))}
          {rows.length === 0 ? <tr><td colSpan={5} className="th-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
        </tbody>
      </table>
    </div>
  )

  return (
    <div className="th-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Tam Hoa</h1>
          <p className="page-sub reveal d1">
            Tam Hoa một bánh × 3 cửa của cổng Hitclub · Go88. Tiền thật từng cửa; đặt một cửa, áp lúc chốt cược tới. Ván bị cần gạt chọn mang dấu nguồn;
            chuỗi kết quả của nó chỉ khớp mã băm đã công bố khi cửa chọn trùng cửa rút lúc mở. Auto thua đặt ở trang Auto thua.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <span className="th-gn"><small>Phiên</small>#{round?.counter ?? '—'}</span>
        </div>
      </div>

      <div className="th-top">
        <div className="th-left">
          <div className="card card-pad reveal d2">
            <div className="th-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < 1 ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
                return <span key={name} className={`th-step ${state}`}>{name}{state === 'now' && left !== null ? <b> {left}s</b> : null}</span>
              })}
            </div>
            <div className="th-result">{result(round, phase?.voided ?? false)}</div>

            <div className="th-board">
              {GATE_IDS.map((gate) => {
                const g = stakes.get(gate)
                const v = shown.get(gate)
                const has = (g?.stake ?? 0) > 0
                return (
                  <div
                    key={gate}
                    className={`th-box g${gate}${has ? ' has' : ''}${round?.result === gate ? ' won' : ''}${chosen === gate ? ' picked' : ''}`}
                    title={`${g?.players ?? 0} người thật${v ? ` · ${v.people} khách ảo` : ''}`}
                  >
                    <i />
                    <span className="th-box-name">{gateName(gate)}</span>
                    <small>{has && g ? short(g.stake) : '—'}</small>
                    {table?.virtual ? <span className="th-shown">ảo {v && v.stake > 0 ? short(v.stake) : '—'}</span> : null}
                  </div>
                )
              })}
            </div>

            <div className="th-foot">
              <span>Cửa <b>{money(stake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
              {table?.virtual ? <span>Tiền ảo <b>{short(shownStake)}</b> · <b>{table.virtual.people}</b> khách ảo</span> : null}
              {round ? <span className="th-dim">{STATUSES[round.status] ?? round.status}</span> : null}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Các ván trước</h3><span className="sub">{table?.history.length ?? 0} ván gần nhất · viền vàng: cần gạt · viền đỏ: nổ hũ</span></div>
            <div className="th-road">
              {(table?.history ?? []).slice(0, ROAD_SHOWN).map((h) => (
                <span
                  key={h.counter}
                  className={`th-dot g${h.result}${h.source === 4 ? ' jp' : steered(h.source) ? ' steered' : ''}`}
                  title={`Ván #${h.counter}: ${gateName(h.result)}${steered(h.source) ? ` — ${SOURCES[h.source] ?? h.source}` : ''}`}
                >
                  <i />
                </span>
              ))}
            </div>
            <div className="table-wrap th-history">
              <table className="tbl compact">
                <thead>
                  <tr><th>Ván</th><th>Kết quả</th><th>Cuộn hũ</th><th className="num">Người</th><th className="num">Thu</th><th className="num">Trả</th><th className="num">Nhà cái</th></tr>
                </thead>
                <tbody>
                  {(table?.history ?? []).slice(0, TABLE_SHOWN).map((h) => (
                    <tr key={h.counter}>
                      <td>
                        <button type="button" className="th-link" onClick={() => { setLookup(`${h.counter}`); void lookRound(h.counter) }}>
                          #{h.counter}
                        </button>
                        {steered(h.source) ? <small className={h.source === 4 ? 'th-jp' : 'th-lever'}>{SOURCES[h.source] ?? h.source}</small> : null}
                      </td>
                      <td><Gate gate={h.result} named /></td>
                      <td><Reels reels={h.reels} /></td>
                      <td className="num">{h.players}</td>
                      <td className="num">{money(h.stake)}</td>
                      <td className="num">{money(h.returned)}</td>
                      <td className={`num ${netClass(h.stake - h.returned)}`}>{signed(h.stake - h.returned)}</td>
                    </tr>
                  ))}
                  {(table?.history.length ?? 0) === 0 ? <tr><td colSpan={7} className="th-dim">Chưa có ván đã trả thưởng.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người cược thật</h3><span className="sub">{round ? `ván #${round.counter} · ${table?.bettors.length ?? 0} người` : '—'}</span></div>
            {bettors(table?.bettors ?? [])}
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Xem lại một ván</h3><span className="sub">kết quả, nguồn, người cược thật</span></div>
            <form className="th-lookup" onSubmit={(e) => { e.preventDefault(); void lookRound(Number.parseInt(lookup.trim(), 10)) }}>
              <input className="input" inputMode="numeric" placeholder="Số ván" value={lookup} onChange={(e) => setLookup(e.target.value)} />
              <button type="submit" className="btn sm">Xem</button>
              {looked ? <button type="button" className="btn sm" onClick={() => setLooked(null)}>Đóng</button> : null}
            </form>
            {looked?.round ? (
              <div className="th-looked">
                <div className="th-dim">Ván #{looked.round.counter} · {STATUSES[looked.round.status] ?? looked.round.status}</div>
                <div className="th-result">{result(looked.round, looked.round.status === 4 || looked.round.status === 5)}</div>
                {bettors(looked.bettors)}
              </div>
            ) : null}
          </div>
        </div>

        <div className="th-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt kết quả</h3><span className="sub">áp lúc chốt cược</span></div>
            {pending ? (
              <div className="th-pending">
                <Gate gate={pending.result} named />
                <div className="th-pending-line">
                  <div><b>Đang chờ chốt cược</b><div className="th-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div></div>
                  <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
                </div>
              </div>
            ) : null}
            <div className="th-picker">
              {GATE_IDS.map((gate) => (
                <button
                  type="button"
                  key={gate}
                  className={`th-pick g${gate}${chosen === gate ? ' on' : ''}`}
                  title={gateName(gate)}
                  aria-label={gateName(gate)}
                  aria-pressed={chosen === gate}
                  onClick={() => setChosen((g) => (g === gate ? null : gate))}
                >
                  <i />
                  <b>{gateName(gate)}</b>
                </button>
              ))}
            </div>
            <div className="th-preview">
              {preview ? (
                <>
                  <span>Nhà cái <b className={netClass(preview.houseNet)}>{signed(preview.houseNet)}</b></span>
                  <span className="th-dim">trả {money(preview.returned)} / thu {money(preview.staked)}</span>
                </>
              ) : <span className="th-dim">Chọn một cửa.</span>}
            </div>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn th-go" disabled={busy || chosen === null} onClick={() => void setCau()}>
              {chosen === null ? 'Chọn một cửa' : 'Đặt kết quả'}
            </button>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Hũ Tam Hoa</h3><span className="sub">nổ = kim dừng ở cửa và 4 cuộn cùng đồng</span></div>
            {jackpot ? (
              <>
                <div className="th-pot"><b>{money(jackpot.amount)}</b><span className="th-dim">mầm {short(jackpot.seed)} · góp {jackpot.contributionBps / 100}% tiền cược{jackpot.cap ? ` · trần ${short(jackpot.cap)}` : ''}</span></div>
                <div className="th-pop">
                  {GATE_IDS.map((gate) => (
                    <button
                      type="button"
                      key={gate}
                      className={`th-pick g${gate}`}
                      title={`Nổ hũ cửa ${gateName(gate)}`}
                      aria-label={`Nổ hũ cửa ${gateName(gate)}`}
                      disabled={busy || !askable}
                      onClick={() => void askPop(gate)}
                    >
                      <i />
                      <b>{gateName(gate)}</b>
                    </button>
                  ))}
                </div>
                <input className="input" placeholder="Ghi chú lệnh nổ (không bắt buộc)" maxLength={NOTE_MAX} value={popNote} onChange={(e) => setPopNote(e.target.value)} />
                <p className="th-hint">
                  Lệnh áp vào ván đang nhận cược (trước khi khoá cược hơn 1 giây). Có kết quả đặt đang chờ thì kết quả đặt đi trước. Công tắc hũ
                  (Jackpot:Games:602:Enabled) đang tắt thì lệnh bị từ chối.
                </p>
                <div className="th-asks">
                  {jackpot.asks.map((a) => (
                    <div key={a.id} className={`th-ask s${a.status}`}>
                      <Gate gate={a.gate} named />
                      <span>ván #{a.gn}</span>
                      <b>{ASKS[a.status] ?? a.status}</b>
                      {a.amount !== null ? <span>{money(a.amount)} · {a.realShares} người thật nhận {money(a.realPaid)}</span> : null}
                      <span className="th-dim">{a.askedBy}{a.reason ? ` · ${a.reason}` : ''}{a.note ? ` · ${a.note}` : ''}</span>
                    </div>
                  ))}
                  {jackpot.asks.length === 0 ? <span className="th-dim">Chưa có lệnh nổ.</span> : null}
                </div>
              </>
            ) : <span className="th-dim">Tam Hoa chưa có hũ.</span>}
          </div>
        </div>
      </div>
    </div>
  )
}
