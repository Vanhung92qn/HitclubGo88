import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './russianroulette.css'

// Chỉnh cầu — Cò Quay Nga 611 (the gen-B portals' six-chamber cylinder; docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md), a copy of Tam Hoa's page.
// The round running — its phases, who fired first, who was left standing, which chamber was live, where the outcome came from and the
// jackpot's reels (hidden until the bets close: the board never gives them before, and never the outcome drawn at the open, V932), the real
// money on each of the eight gates — beside the set result: a gunman and a chamber, laid at the next close (§8.3), with what it would leave
// the house (the game's own rules, worked out by the server: RussianRouletteResultAdmin); the jackpot and its pop on a chamber; the last
// rounds, a round by its number, the real bettors. Auto thua itself is on the Auto thua page.
const GID = 611
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 60
const TABLE_SHOWN = 20
// The ask function's own guard (V932): an ask needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300

// The gates as the client names them by eid: the two gunmen (10 green, 11 red) and the six chambers (contract §3).
const GREEN = 10
const RED = 11
const MEN: ReadonlyArray<number> = [GREEN, RED]
const CHAMBERS: ReadonlyArray<number> = [1, 2, 3, 4, 5, 6]
const MAN_NAMES: Record<number, string> = { 10: 'Xanh', 11: 'Đỏ' }
const STEPS: ReadonlyArray<string> = ['Đặt cược', 'Quay ổ đạn', 'Bắn · Trả thưởng']
// Where the outcome shown came from (game.russianroulette_round.result_source): the draw is no lever.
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
type Table = api.RussianRouletteTable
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

/** The same amount, short enough for a phone's grid of twelve: +1,2tr · −340k. */
function shortSigned(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + short(Math.abs(n))
}

function netClass(n: number): string {
  return n > 0 ? 'rr-up' : n < 0 ? 'rr-down' : 'rr-dim'
}

function isMan(gate: number): boolean {
  return gate === GREEN || gate === RED
}

/** A gate's class: the gunmen keep their colour, the chambers the cylinder's brass. */
function gateClass(gate: number): string {
  return isMan(gate) ? `g${gate}` : `c${gate}`
}

function gateName(gate: number): string {
  return MAN_NAMES[gate] ?? `Viên ${gate}`
}

/** A lever's mark: the draw is none. */
function steered(source: number | null): boolean {
  return source !== null && source !== 1
}

/** Where the round stands at `now` (the database's clock): betting up to the close, the cylinder up to the settlement, the show up to the end. */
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

/** A gate's dot — a chamber carries its number —, its name beside it when asked. */
function Gate({ gate, named }: { gate: number; named?: boolean }): ReactNode {
  return (
    <span className={`rr-gate ${gateClass(gate)}`} title={gateName(gate)}>
      <i>{isMan(gate) ? '' : gate}</i>
      {named ? <b>{gateName(gate)}</b> : null}
    </span>
  )
}

/** The jackpot's three reels (a picture 1..12 each): the round's own picture on all three only when it popped. */
function Reels({ reels }: { reels: readonly number[] }): ReactNode {
  return <span className="rr-reels" title="3 cuộn hũ">{reels.map((s, i) => <b key={i}>{s}</b>)}</span>
}

export default function RussianRoulette({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [starter, setStarter] = useState<number | null>(null)
  const [chamber, setChamber] = useState<number | null>(null)
  const [preview, setPreview] = useState<api.RussianRoulettePreview | null>(null)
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
      // A hidden tab reads nothing: the board is only worth money while somebody is looking at it.
      if (document.hidden) return
      const asked = Date.now()
      const r = await api.getRussianRouletteTable(GID)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        if (!picked.current && r.value.pending) {
          setStarter(r.value.pending.starter)
          setChamber(r.value.pending.chamber)
        }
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

  // What the chosen outcome would do, asked again whenever it, the round or the money on the table change.
  const moneyKey = useMemo(
    () => JSON.stringify([table?.round?.counter, table?.round?.status, table?.gates.map((g) => g.stake)]),
    [table],
  )
  useEffect(() => {
    if (starter === null || chamber === null) {
      setPreview(null)
      return
    }
    let alive = true
    void api.previewRussianRoulette(GID, starter, chamber).then((r) => {
      if (!alive) return
      if (r.ok) setPreview(r.value)
      else if (r.status === 401) onExpired()
    })
    return () => { alive = false }
  }, [starter, chamber, moneyKey, onExpired])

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
  // Both gates the outcome pays: the gunman left standing and the live chamber.
  const paidGates = useMemo(() => {
    const won = round?.winner ?? null
    const live = round?.chamber ?? null
    return new Set<number>(won !== null && live !== null ? [won, live] : [])
  }, [round])
  // The worst of the twelve for the house, to mark it on the grid.
  const worst = useMemo(
    () => (table?.houseIf ?? []).reduce((low, c) => Math.min(low, c.houseNet), Number.POSITIVE_INFINITY),
    [table],
  )

  async function setCau(): Promise<void> {
    if (starter === null || chamber === null) return
    setBusy(true)
    const r = await api.setRussianRouletteResult(GID, starter, chamber, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt ${gateName(starter)} bắn trước, viên ${chamber} có đạn — ${gateName(r.value.winner)} sống — áp lúc chốt cược ${open ? `ván #${round?.counter}` : 'ván kế'}.`)
      setNote('')
      setReload((x) => x + 1)
    }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearRussianRouletteResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ kết quả chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function askPop(gate: number): Promise<void> {
    setBusy(true)
    const r = await api.askRussianRouletteJackpot(GID, gate, popNote.trim() === '' ? null : popNote.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Hũ Cò Quay Nga đang tắt (Jackpot:Games:611:Enabled), hoặc đăng ký đang mở.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.counter ?? '—'}`
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ viên ${gate} ở ${at}: lúc đóng cược viên ${gate} có đạn, người bắn trước vẫn là người đã rút, 3 cuộn hũ cùng một hình; hũ chia cho người cược viên ${gate} theo tiền cược.`)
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
        toast('err', 'Cò Quay Nga chưa có hũ.')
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
    const r = await api.getRussianRouletteTable(GID, counter)
    if (r.ok) {
      if (r.value.round === null) toast('info', `Không có ván #${counter}.`)
      setLooked(r.value.round === null ? null : r.value)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không đọc được ván.')
  }

  const result = (r: Round | null, voided: boolean): ReactNode => {
    if (!r) return <span className="rr-dim">Chưa có ván.</span>
    if (voided) return <span className="rr-void">Ván hoàn tiền</span>
    if (r.starter === null || r.winner === null || r.chamber === null) {
      return <span className="rr-dim">Kết quả chỉ hiện khi ván đã khoá cược.</span>
    }
    return (
      <>
        <div className="rr-result-gate">
          <span><span className="rr-dim">bắn trước</span> <Gate gate={r.starter} named /></span>
          <span className="rr-shot"><span className="rr-dim">sống</span> <Gate gate={r.winner} named /></span>
          <span><span className="rr-dim">viên có đạn</span> <Gate gate={r.chamber} named /></span>
          {r.reels ? <Reels reels={r.reels} /> : null}
        </div>
        <div className="rr-result-line">
          {r.houseNet !== undefined ? <span className={netClass(r.houseNet)}>nhà cái {signed(r.houseNet)}</span> : null}
          {r.staked !== undefined ? <span className="rr-dim">thu {money(r.staked)} · trả {money(r.paid ?? 0)}</span> : null}
          {steered(r.source) ? <small className={r.source === 4 ? 'rr-jp' : 'rr-lever'} title="Cần gạt đã chọn kết quả này">{SOURCES[r.source ?? 0] ?? r.source}</small> : null}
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
                <b>{b.name}</b> <span className={`rr-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                <div className="rr-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
              </td>
              <td className="num">{money(b.balance)}</td>
              <td>
                <b>{money(b.stake)}</b>
                <div className="rr-chips">{b.gates.map((g) => <span key={g.gate} className="rr-chip-line"><Gate gate={g.gate} /> {short(g.stake)}</span>)}</div>
              </td>
              <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
              <td className={`num ${netClass(b.pnl)}`}>{signed(b.pnl)}</td>
            </tr>
          ))}
          {rows.length === 0 ? <tr><td colSpan={5} className="rr-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
        </tbody>
      </table>
    </div>
  )

  const box = (gate: number): ReactNode => {
    const g = stakes.get(gate)
    const has = (g?.stake ?? 0) > 0
    const chosen = isMan(gate) ? starter === gate : chamber === gate
    return (
      <div
        key={gate}
        className={`rr-box ${gateClass(gate)}${isMan(gate) ? ' man' : ''}${has ? ' has' : ''}${paidGates.has(gate) ? ' won' : ''}${chosen ? ' picked' : ''}`}
        title={g ? `${g.players} người` : undefined}
      >
        <i>{isMan(gate) ? '' : gate}</i>
        <span className="rr-box-name">{gateName(gate)}</span>
        <small>{has && g ? short(g.stake) : '—'}</small>
      </div>
    )
  }

  return (
    <div className="rr-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Cò Quay Nga</h1>
          <p className="page-sub reveal d1">
            Cò Quay Nga 6 viên × 2 tay súng của cổng Hitclub · Go88. Tiền thật từng cửa; đặt ai bắn trước và viên nào có đạn, áp lúc chốt cược tới.
            Người sống theo đúng luật: viên chẵn thì người bắn trước sống, viên lẻ thì người kia. Ván bị cần gạt chọn mang dấu nguồn;
            chuỗi kết quả của nó chỉ khớp mã băm đã công bố khi trùng kết quả rút lúc mở. Auto thua đặt ở trang Auto thua.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <span className="rr-gn"><small>Phiên</small>#{round?.counter ?? '—'}</span>
        </div>
      </div>

      <div className="rr-top">
        <div className="rr-left">
          <div className="card card-pad reveal d2">
            <div className="rr-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < 1 ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
                return <span key={name} className={`rr-step ${state}`}>{name}{state === 'now' && left !== null ? <b> {left}s</b> : null}</span>
              })}
            </div>
            <div className="rr-result">{result(round, phase?.voided ?? false)}</div>

            <div className="rr-board">
              {MEN.map(box)}
              {CHAMBERS.map(box)}
            </div>

            <div className="rr-ifs" aria-label="Nhà cái ăn/thua theo từng kết quả">
              <span className="rr-ifs-head" />
              {CHAMBERS.map((c) => <span key={c} className="rr-ifs-head">viên {c}</span>)}
              {MEN.map((man) => (
                <Row key={man} man={man} cells={table?.houseIf ?? []} worst={worst} />
              ))}
            </div>

            <div className="rr-foot">
              <span>Cửa <b>{money(stake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
              {round ? <span className="rr-dim">{STATUSES[round.status] ?? round.status}</span> : null}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Các ván trước</h3><span className="sub">{table?.history.length ?? 0} ván gần nhất · màu = người sống, số = viên có đạn (ai bắn trước hiện khi rê chuột) · viền vàng: cần gạt · viền đỏ: nổ hũ</span></div>
            <div className="rr-road">
              {(table?.history ?? []).slice(0, ROAD_SHOWN).map((h) => (
                <span
                  key={h.counter}
                  className={`rr-dot ${gateClass(h.winner)}${h.source === 4 ? ' jp' : steered(h.source) ? ' steered' : ''}`}
                  title={`Ván #${h.counter}: ${gateName(h.starter)} bắn trước, viên ${h.chamber} có đạn, ${gateName(h.winner)} sống${steered(h.source) ? ` — ${SOURCES[h.source] ?? h.source}` : ''}`}
                >
                  <i>{h.chamber}</i>
                </span>
              ))}
            </div>
            <div className="table-wrap rr-history">
              <table className="tbl compact">
                <thead>
                  <tr>
                    <th>Ván</th><th>Sống</th><th>Viên</th>
                    <th className="rr-wide">Cuộn hũ</th><th className="num rr-wide">Người</th><th className="num rr-wide">Thu</th>
                    <th className="num rr-wide">Trả</th><th className="num">Nhà cái</th>
                  </tr>
                </thead>
                <tbody>
                  {(table?.history ?? []).slice(0, TABLE_SHOWN).map((h) => (
                    <tr key={h.counter}>
                      <td>
                        <button type="button" className="rr-link" onClick={() => { setLookup(`${h.counter}`); void lookRound(h.counter) }}>
                          #{h.counter}
                        </button>
                        {steered(h.source) ? <small className={h.source === 4 ? 'rr-jp' : 'rr-lever'}>{SOURCES[h.source] ?? h.source}</small> : null}
                      </td>
                      <td><Gate gate={h.winner} named /></td>
                      <td><Gate gate={h.chamber} /></td>
                      <td className="rr-wide"><Reels reels={h.reels} /></td>
                      <td className="num rr-wide">{h.players}</td>
                      <td className="num rr-wide">{money(h.stake)}</td>
                      <td className="num rr-wide">{money(h.returned)}</td>
                      <td className={`num ${netClass(h.stake - h.returned)}`}>{signed(h.stake - h.returned)}</td>
                    </tr>
                  ))}
                  {(table?.history.length ?? 0) === 0 ? <tr><td colSpan={8} className="rr-dim">Chưa có ván đã trả thưởng.</td></tr> : null}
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
            <form className="rr-lookup" onSubmit={(e) => { e.preventDefault(); void lookRound(Number.parseInt(lookup.trim(), 10)) }}>
              <input className="input" inputMode="numeric" placeholder="Số ván" value={lookup} onChange={(e) => setLookup(e.target.value)} />
              <button type="submit" className="btn sm">Xem</button>
              {looked ? <button type="button" className="btn sm" onClick={() => setLooked(null)}>Đóng</button> : null}
            </form>
            {looked?.round ? (
              <div className="rr-looked">
                <div className="rr-dim">Ván #{looked.round.counter} · {STATUSES[looked.round.status] ?? looked.round.status}</div>
                <div className="rr-result">{result(looked.round, looked.round.status === 4 || looked.round.status === 5)}</div>
                {bettors(looked.bettors)}
              </div>
            ) : null}
          </div>
        </div>

        <div className="rr-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt kết quả</h3><span className="sub">áp lúc chốt cược</span></div>
            {pending ? (
              <div className="rr-pending">
                <div className="rr-result-gate">
                  <span><span className="rr-dim">bắn trước</span> <Gate gate={pending.starter} named /></span>
                  <span><span className="rr-dim">sống</span> <Gate gate={pending.winner} named /></span>
                  <span><span className="rr-dim">viên</span> <Gate gate={pending.chamber} named /></span>
                </div>
                <div className="rr-pending-line">
                  <div><b>Đang chờ chốt cược</b><div className="rr-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div></div>
                  <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
                </div>
              </div>
            ) : null}
            <p className="rr-pick-label">Ai bắn trước</p>
            <div className="rr-picker">
              {MEN.map((man) => (
                <button
                  type="button"
                  key={man}
                  className={`rr-pick ${gateClass(man)}${starter === man ? ' on' : ''}`}
                  title={gateName(man)}
                  aria-label={`${gateName(man)} bắn trước`}
                  aria-pressed={starter === man}
                  onClick={() => setStarter((g) => (g === man ? null : man))}
                >
                  <i />
                  <b>{gateName(man)}</b>
                </button>
              ))}
            </div>
            <p className="rr-pick-label">Viên có đạn</p>
            <div className="rr-picker six">
              {CHAMBERS.map((c) => (
                <button
                  type="button"
                  key={c}
                  className={`rr-pick ${gateClass(c)}${chamber === c ? ' on' : ''}`}
                  title={`Viên ${c}`}
                  aria-label={`Viên ${c} có đạn`}
                  aria-pressed={chamber === c}
                  onClick={() => setChamber((g) => (g === c ? null : c))}
                >
                  <b>{c}</b>
                </button>
              ))}
            </div>
            <div className="rr-preview">
              {preview ? (
                <>
                  <span><Gate gate={preview.winner} named /> sống · nhà cái <b className={netClass(preview.houseNet)}>{signed(preview.houseNet)}</b></span>
                  <span className="rr-dim">trả {money(preview.returned)} / thu {money(preview.staked)}</span>
                </>
              ) : <span className="rr-dim">Chọn một tay súng và một viên.</span>}
            </div>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn rr-go" disabled={busy || starter === null || chamber === null} onClick={() => void setCau()}>
              {starter === null || chamber === null ? 'Chọn tay súng và viên' : 'Đặt kết quả'}
            </button>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Hũ Cò Quay Nga</h3><span className="sub">nổ = viên đó có đạn và 3 cuộn cùng hình</span></div>
            {jackpot ? (
              <>
                <div className="rr-pot"><b>{money(jackpot.amount)}</b><span className="rr-dim">mầm {short(jackpot.seed)} · góp {jackpot.contributionBps / 100}% tiền cược{jackpot.cap ? ` · trần ${short(jackpot.cap)}` : ''}</span></div>
                <div className="rr-pop">
                  {CHAMBERS.map((c) => (
                    <button
                      type="button"
                      key={c}
                      className={`rr-pick ${gateClass(c)}`}
                      title={`Nổ hũ viên ${c}`}
                      aria-label={`Nổ hũ viên ${c}`}
                      disabled={busy || !askable}
                      onClick={() => void askPop(c)}
                    >
                      <b>{c}</b>
                    </button>
                  ))}
                </div>
                <input className="input" placeholder="Ghi chú lệnh nổ (không bắt buộc)" maxLength={NOTE_MAX} value={popNote} onChange={(e) => setPopNote(e.target.value)} />
                <p className="rr-hint">
                  Lệnh áp vào ván đang nhận cược (trước khi khoá cược hơn 1 giây) và chỉ nổ được trên một viên — tay súng vẫn là người rút lúc mở. Có kết quả
                  đặt đang chờ thì kết quả đặt đi trước. Công tắc hũ (Jackpot:Games:611:Enabled) đang tắt thì lệnh bị từ chối.
                </p>
                <div className="rr-asks">
                  {jackpot.asks.map((a) => (
                    <div key={a.id} className={`rr-ask s${a.status}`}>
                      <Gate gate={a.gate} named />
                      <span>ván #{a.gn}</span>
                      <b>{ASKS[a.status] ?? a.status}</b>
                      {a.amount !== null ? <span>{money(a.amount)} · {a.realShares} người thật nhận {money(a.realPaid)}</span> : null}
                      <span className="rr-dim">{a.askedBy}{a.reason ? ` · ${a.reason}` : ''}{a.note ? ` · ${a.note}` : ''}</span>
                    </div>
                  ))}
                  {jackpot.asks.length === 0 ? <span className="rr-dim">Chưa có lệnh nổ.</span> : null}
                </div>
              </>
            ) : <span className="rr-dim">Cò Quay Nga chưa có hũ.</span>}
          </div>
        </div>
      </div>
    </div>
  )
}

/** One row of the twelve: a gunman firing first, a cell per chamber with what the round's money would leave the house. */
function Row({ man, cells, worst }: { man: number; cells: Table['houseIf']; worst: number }): ReactNode {
  return (
    <>
      <span className="rr-ifs-head"><Gate gate={man} named /></span>
      {CHAMBERS.map((c) => {
        const cell = cells.find((x) => x.starter === man && x.chamber === c)
        if (!cell) return <span key={c} className="rr-if rr-dim">—</span>
        return (
          <span
            key={c}
            className={`rr-if${cell.houseNet === worst && cells.length > 0 ? ' worst' : ''} ${netClass(cell.houseNet)}`}
            title={`${gateName(man)} bắn trước, viên ${c} có đạn — ${gateName(cell.winner)} sống`}
          >
            <b className="rr-if-full">{signed(cell.houseNet)}</b>
            <b className="rr-if-short">{shortSigned(cell.houseNet)}</b>
          </span>
        )
      })}
    </>
  )
}
