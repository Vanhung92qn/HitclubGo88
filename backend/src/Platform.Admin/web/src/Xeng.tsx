import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './xeng.css'

// Chỉnh cầu — Xèng Tài Xỉu (gid 404; docs/THIET-KE-XENG.md §4.11). The live table as the game lays it out — the phases, the result (hidden until the bets close: the board never gives
// it before, V252), the ring of 24 pictures around the ten boxes with the real money on them — beside the set result: a score and/or the picture the light stops on (LUCKY with its
// pictures), laid at the next close, with what each picture and side would leave the house on the money on the table (the game's own rules, XengResultAdmin); then the last rounds and
// the real bettors.
const GID = 404
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const LUCKY = 19
const JACKPOT = 18

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = api.XengTable
type Round = NonNullable<Table['round']>

const STEPS: ReadonlyArray<string> = ['Chuẩn bị', 'Đặt cược', 'Khoá', 'Đèn chạy', 'Trả thưởng']
// name: the grid's column; word: what a score on the side is called (7 loses both: Hoà).
const SIDES: ReadonlyArray<{ name: string; word: string; cls: string; scores: number[] }> = [
  { name: 'Xỉu', word: 'Xỉu', cls: 'xiu', scores: [1, 2, 3, 4, 5, 6] },
  { name: '7', word: 'Hoà', cls: 'tie', scores: [7] },
  { name: 'Tài', word: 'Tài', cls: 'tai', scores: [8, 9, 10, 11, 12, 13] },
]

// The pictures by kind (Games.Xeng.SymbolKind 1..19), as public/xeng/SOURCES.md copied them from the client.
const PICTURE: ReadonlyArray<string> = [
  '', 'mango', 'mango-x3', 'watermelon', 'watermelon-x3', 'apple', 'apple-x3', 'orange', 'orange-x3', 'bell', 'bell-x3',
  'bar-x100', 'bar-x50', 'bar-x25', 'star', 'star-x3', 'seven', 'seven-x3', 'jackpot', 'lucky',
]
// The ten boxes as the client lays them out (two rows), and the picture each box shows: Tài and Xỉu are words.
const BOX_ROWS: ReadonlyArray<ReadonlyArray<number>> = [[5, 6, 1, 8, 9], [3, 4, 2, 10, 7]]
const BOX_PICTURE: Record<number, number> = { 3: 1, 4: 3, 5: 5, 6: 7, 7: 9, 8: 11, 9: 14, 10: 16 }
// Where each of the 24 cells sits on a 9 x 5 frame: the top row left to right (1-9), down the right (10-12), the bottom row right to left (13-21), up the left (22-24).
function cellPlace(cell: number): { col: number; row: number } {
  if (cell <= 9) return { col: cell, row: 1 }
  if (cell <= 12) return { col: 9, row: cell - 8 }
  if (cell <= 21) return { col: 22 - cell, row: 5 }
  return { col: 1, row: 26 - cell }
}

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

function sideOf(score: number): number {
  return score <= 6 ? 0 : score === 7 ? 1 : 2
}

function img(kind: number): string {
  return `/xeng/${PICTURE[kind] ?? 'lucky'}.png`
}

/**
 * Where the round stands at `now` (the database's clock), as the table tells it (XengNarration.Shown): an open round past its close is locked, a closed one lights its result until it
 * is settled; a refunded one stays locked.
 */
function phaseOf(round: Round, now: number): { index: number; from: number; to: number; waiting: boolean; voided: boolean } {
  const times = [round.opensAt, round.bettingAt, round.closesAt, round.revealsAt, round.settlesAt, round.endsAt].map((t) => Date.parse(t))
  if (round.status === 4 || round.status === 5) {
    return { index: 2, from: times[2], to: times[2], waiting: false, voided: true }
  }
  let index = times.findIndex((t, i) => i > 0 && now < t) - 1
  if (index < 0) {
    index = now < times[0] ? 0 : 5
  }
  if (round.status === 1 && index > 2) index = 2
  if (round.status === 2 && index > 3) index = 3
  if (index >= 5) {
    return { index: 4, from: times[5], to: times[5], waiting: true, voided: false }
  }
  return { index, from: times[index], to: times[index + 1], waiting: false, voided: false }
}

export default function Xeng({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [score, setScore] = useState<number | null>(null)
  const [stop, setStop] = useState<number | null>(null)
  const [picks, setPicks] = useState<number[]>([])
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
      const r = await api.getXengTable(GID)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        if (!picked.current && r.value.pending) {
          setScore(r.value.pending.score)
          setStop(r.value.pending.stopSymbol)
          setPicks(r.value.pending.luckySymbols)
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
  const stakes = useMemo(() => new Map((table?.gates ?? []).map((g) => [g.gate, g])), [table])
  const totalStake = (table?.gates ?? []).reduce((s, g) => s + g.stake, 0)
  const ring = table?.ring ?? []
  const pictures = table?.pictures ?? []
  const nameOf = (kind: number): string => pictures.find((p) => p.kind === kind)?.name ?? String(kind)
  const bestNet = table?.bestNet ?? 0
  const pending = table?.pending ?? null
  const lit = round?.cells ?? []
  const ordinary = pictures.filter((p) => p.kind !== LUCKY && p.kind !== JACKPOT)
  const orderOk = (score !== null || stop !== null) && (stop === LUCKY ? picks.length === 0 || picks.length === 2 || picks.length === 3 : picks.length === 0)

  // A line of the grid chosen: its picture, and a score on its side unless the chosen one is already there; LUCKY's line brings its best pictures for that side.
  function choose(kind: number, side: number): void {
    setStop(kind)
    setPicks(kind === LUCKY ? pictures.find((p) => p.kind === LUCKY)?.picks?.[side] ?? [] : [])
    if (score === null || sideOf(score) !== side) {
      const scores = SIDES[side].scores
      setScore(scores[Math.floor(Math.random() * scores.length)])
    }
  }

  // The lines that leave the house the most, one of them at random: auto-lose's own measure (AutoLose.Worst). A plain picture always reaches it: LUCKY pays at least one picture.
  function chooseBest(): void {
    const best: Array<[number, number]> = []
    for (const p of pictures) {
      if (p.kind === LUCKY) continue
      p.houseNet.forEach((net, side) => { if (net === bestNet) best.push([p.kind, side]) })
    }
    if (best.length > 0) {
      const [kind, side] = best[Math.floor(Math.random() * best.length)]
      choose(kind, side)
    }
  }

  function togglePick(kind: number): void {
    setPicks((list) => (list.includes(kind) ? list.filter((k) => k !== kind) : list.length >= 3 ? list : [...list, kind]))
  }

  function describe(s: number | null, k: number | null, ps: number[]): string {
    const scorePart = s === null ? 'điểm ngẫu nhiên' : `${s} ${SIDES[sideOf(s)].word}`
    const stopPart = k === null ? 'ô ngẫu nhiên' : k === LUCKY ? `LUCKY${ps.length > 0 ? ` (${ps.map(nameOf).join(', ')})` : ''}` : nameOf(k)
    return `${scorePart} · ${stopPart}`
  }

  async function setCau(): Promise<void> {
    if (!orderOk) return
    setBusy(true)
    const r = await api.setXengResult(GID, score, stop, stop === LUCKY ? picks : [], note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt ${describe(score, stop, picks)} — áp lúc chốt cược ${open ? `ván #${round?.gn}` : 'ván kế'}.`); setNote(''); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearXengResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ kết quả chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function saveAutoLose(): Promise<void> {
    setBusy(true)
    const r = await api.setAutoLose(GID, autoDraft)
    setBusy(false)
    if (r.ok) { setAutoLose(r.value); setAutoDraft(r.value); toast('ok', r.value === 0 ? 'Đã tắt auto thua.' : `Auto thua ${r.value}% ván.`) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không lưu được auto thua.')
  }

  const box = (gate: number): ReactNode => {
    const facts = table?.boxes.find((b) => b.gate === gate)
    const onBox = stakes.get(gate)
    const picture = BOX_PICTURE[gate]
    return (
      <div key={gate} className={`xg-box${onBox ? ' has' : ''}${gate === 1 ? ' tai' : gate === 2 ? ' xiu' : ''}`}>
        <span className="xg-rate">x{facts?.rate ?? '?'}</span>
        {picture ? <img src={img(picture)} alt={facts?.name ?? ''} /> : <b className="xg-word">{facts?.name}</b>}
        {onBox ? <span className="xg-chip">{short(onBox.stake)} · {onBox.players} người</span> : null}
      </div>
    )
  }

  return (
    <div className="xg-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Xèng Tài Xỉu</h1>
          <p className="page-sub reveal d1">Bàn đang chạy và tiền thật từng cửa. Đặt điểm và ô đèn dừng cho lần chốt cược tới, kèm phần nhà cái giữ được ứng với từng hình và mặt điểm.</p>
        </div>
        <div className="page-actions reveal d2">
          <span className="xg-gn"><small>Phiên</small>#{round?.gn ?? '—'}</span>
        </div>
      </div>

      <div className="xg-top">
        <div className="xg-left">
          <div className="card card-pad reveal d2">
            <div className="xg-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < 2 ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
                return <span key={name} className={`xg-step ${state}`}>{name}{state === 'now' && left !== null ? <b> {left}s</b> : null}</span>
              })}
              <span className={`xg-result ${round?.score != null ? SIDES[sideOf(round.score)].cls : phase?.voided ? 'void' : ''}`}>
                {phase?.voided ? 'Hoàn' : round?.score != null ? `${round.score} ${SIDES[sideOf(round.score)].word}` : '?'}
                {round?.steered ? <small title="Cần gạt đã chọn kết quả này">đã lái</small> : null}
              </span>
            </div>

            <div className="xg-ring">
              {ring.map((kind, i) => {
                const cell = i + 1
                const place = cellPlace(cell)
                const at = lit.indexOf(cell)
                const cls = at === 0 ? ' stop' : at > 0 ? ' pick' : ''
                return (
                  <div key={cell} className={`xg-cell${cls}`} style={{ gridColumn: place.col, gridRow: place.row }} title={`Ô ${cell}: ${nameOf(kind)}`}>
                    <img src={img(kind)} alt={nameOf(kind)} />
                  </div>
                )
              })}
              <div className="xg-boxes">
                {BOX_ROWS.map((row, r) => <div key={r} className="xg-box-row">{row.map(box)}</div>)}
              </div>
            </div>

            <div className="xg-foot">
              <span>Tiền thật <b>{money(totalStake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
              <span>Bàn ảo không tính</span>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Cầu</h3><span className="sub">{table?.history.length ?? 0} ván gần nhất</span></div>
            <div className="xg-road">
              {(table?.history ?? []).map((h) => (
                <span key={h.gn} className={`xg-ball ${SIDES[sideOf(h.score)].cls}${h.steered ? ' steered' : ''}`} title={`Ván #${h.gn}: ${h.score} ${SIDES[sideOf(h.score)].word}${h.steered ? ' — đã lái' : ''}`}>
                  <img src={img(ring[h.cells[0] - 1] ?? LUCKY)} alt="" />
                  <b>{h.score}</b>
                </span>
              ))}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người cược thật</h3><span className="sub">{round ? `ván #${round.gn} · ${table?.bettors.length ?? 0} người` : '—'}</span></div>
            <div className="table-wrap">
              <table className="tbl compact">
                <thead>
                  <tr><th>Người chơi · IP</th><th className="num">Số dư</th><th>Cược</th><th className="num">Trả</th><th className="num">Lãi/lỗ đời</th></tr>
                </thead>
                <tbody>
                  {(table?.bettors ?? []).map((b) => (
                    <tr key={b.id}>
                      <td>
                        <b>{b.name}</b> <span className={`xg-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                        <div className="xg-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
                      </td>
                      <td className="num">{money(b.balance)}</td>
                      <td>
                        <b>{money(b.stake)}</b>
                        <div className="xg-dim">{b.gates.map((g) => `${table?.boxes.find((x) => x.gate === g.gate)?.name ?? g.gate}: ${short(g.stake)}`).join(' · ')}</div>
                      </td>
                      <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
                      <td className={`num ${b.pnl > 0 ? 'xg-up' : b.pnl < 0 ? 'xg-down' : ''}`}>{signed(b.pnl)}</td>
                    </tr>
                  ))}
                  {(table?.bettors.length ?? 0) === 0 ? <tr><td colSpan={5} className="xg-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div className="xg-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt kết quả</h3><span className="sub">áp lúc chốt cược</span></div>
            {pending ? (
              <div className="xg-pending">
                {pending.stopSymbol !== null ? <img src={img(pending.stopSymbol)} alt="" /> : <span className="xg-any">?</span>}
                <div>
                  <b>{describe(pending.score, pending.stopSymbol, pending.luckySymbols)}</b>
                  <div className="xg-dim">Đang chờ chốt cược · {pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div>
                </div>
                <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
              </div>
            ) : null}

            <div className="xg-sub">Điểm</div>
            <div className="xg-scores">
              {Array.from({ length: 13 }, (_, i) => i + 1).map((s) => (
                <button type="button" key={s} className={`xg-score ${SIDES[sideOf(s)].cls}${score === s ? ' on' : ''}`} onClick={() => setScore(s)}>{s}</button>
              ))}
              <button type="button" className={`xg-score any${score === null ? ' on' : ''}`} onClick={() => setScore(null)}>Ngẫu nhiên</button>
            </div>

            <div className="xg-sub">Ô đèn dừng — nhà cái giữ được theo mặt điểm</div>
            <div className="xg-grid">
              <span className="xg-grid-head" />
              {SIDES.map((s) => <span key={s.name} className={`xg-grid-head ${s.cls}`}>{s.name}</span>)}
              {pictures.map((p) => (
                <div key={p.kind} className={`xg-line${stop === p.kind ? ' on' : ''}`}>
                  <span className="xg-line-name" title={p.name}><img src={img(p.kind)} alt="" />{p.kind === LUCKY ? 'tốt nhất' : ''}</span>
                  {p.houseNet.map((net, side) => {
                    const chosen = stop === p.kind && score !== null && sideOf(score) === side
                    const best = net === bestNet && totalStake > 0 && p.kind !== LUCKY
                    return (
                      <button
                        type="button"
                        key={side}
                        className={`xg-net${net > 0 ? ' xg-up' : net < 0 ? ' xg-down' : ''}${chosen ? ' on' : ''}${best ? ' best' : ''}`}
                        onClick={() => choose(p.kind, side)}
                        title={`${p.name}, ${SIDES[side].word}: nhà cái ${signed(net)}`}
                      >
                        {net === 0 ? '·' : shortNet(net)}
                      </button>
                    )
                  })}
                </div>
              ))}
            </div>
            <button type="button" className={`btn sm xg-anycell${stop === null ? ' on' : ''}`} onClick={() => { setStop(null); setPicks([]) }}>Ô ngẫu nhiên</button>

            {stop === LUCKY ? (
              <>
                <div className="xg-sub">LUCKY sáng thêm (2 hoặc 3 hình khác nhau, theo thứ tự chọn; không chọn = ngẫu nhiên)</div>
                <div className="xg-picks">
                  {ordinary.map((p) => {
                    const at = picks.indexOf(p.kind)
                    return (
                      <button type="button" key={p.kind} className={`xg-pickbtn${at >= 0 ? ' on' : ''}`} onClick={() => togglePick(p.kind)} title={p.name}>
                        <img src={img(p.kind)} alt={p.name} />
                        {at >= 0 ? <b>{at + 1}</b> : null}
                      </button>
                    )
                  })}
                </div>
              </>
            ) : null}

            <button type="button" className="btn sm xg-best" disabled={busy || pictures.length === 0} onClick={chooseBest}>Nhà lời nhất</button>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn xg-go" disabled={busy || !orderOk} onClick={() => void setCau()}>
              {orderOk ? `Đặt ${describe(score, stop, stop === LUCKY ? picks : [])}` : stop === LUCKY ? 'LUCKY cần 2 hoặc 3 hình' : 'Chọn điểm hoặc ô'}
            </button>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Auto thua</h3><span className="sub">{autoLose === null ? '—' : autoLose === 0 ? 'đang tắt' : `đang ${autoLose}% ván`}</span></div>
            <p className="xg-dim">Mỗi ván có cược thật, theo tỉ lệ này chọn kết quả nhà cái giữ nhiều nhất. Kết quả đã đặt được ưu tiên hơn.</p>
            <div className="xg-auto">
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
