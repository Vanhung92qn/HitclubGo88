import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './numbergame.css'

// Chỉnh cầu — Number Game 609 (the gen-B portals' Number Game: three balls of 75, Mini 35, over six tables;
// docs/cong/go88/HOP-DONG-NUMBER-GAME.md). One table at a time: its live round — the three windows, their balls, the real money on every
// gate — beside the set result: one, two or three balls the table's NEXT round lays, with what they would leave the house on the money
// now on the table (the version's own rules, worked out by the server: NumberGameResultAdmin), and the draw auto-lose would weigh
// highest. Auto-lose itself is on the Auto thua page; the game's switch is on the Games page.
const GID = 609
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 30
const SEGMENTS = 3

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Board = api.NumberGameTable
type Round = NonNullable<Board['round']>
type Gate = api.NumberGameGate

// The six tables as the books number them (NumberGameTable.All) and as the client's chooser prints them (contract §3.1).
const TABLES: ReadonlyArray<{ id: number; name: string; variant: string; balls: number }> = [
  { id: 1, name: 'Turbo Game', variant: 'Normal', balls: 75 },
  { id: 2, name: 'Live Game', variant: 'Normal', balls: 75 },
  { id: 3, name: 'Supper Game 1', variant: 'Supper', balls: 75 },
  { id: 4, name: 'Supper Game 2', variant: 'Supper', balls: 75 },
  { id: 5, name: 'Mini Game 1', variant: 'Mini', balls: 35 },
  { id: 6, name: 'Mini Game 2', variant: 'Mini', balls: 35 },
]

// A window's status, as game.number_game_segment holds it.
const SEGMENT_STATE: Record<number, string> = { 0: 'Chờ', 1: 'Đang cược', 2: 'Đã khoá', 3: 'Đã trả', 4: 'Hoàn' }

const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

/** A gate's name for a person, from its (kind, index) — never from the wire name, which three kinds share (NumberGameBetTypes). */
function gateName(gate: Gate): string {
  switch (gate.kind) {
    case 1: return `Số ${gate.index}`
    case 2: return `Cột ${gate.index}`
    case 3: return `Hàng ${gate.index}`
    case 4: return `Khối 15 · ${gate.index}`
    case 5: return `Khối 25 · ${gate.index}`
    case 6: return 'Tài'
    case 7: return 'Xỉu'
    case 8: return 'Lẻ'
    case 9: return 'Chẵn'
    case 10: return 'Tài Chẵn'
    case 11: return 'Tài Lẻ'
    case 12: return 'Xỉu Chẵn'
    case 13: return 'Xỉu Lẻ'
    case 14: return 'Next High'
    case 15: return 'Next Low'
    case 16: return 'Blue'
    case 17: return 'Red'
    case 18: return 'Banh thứ 2'
    case 19: return 'Banh thứ 3'
    default: return `#${gate.kind}.${gate.index}`
  }
}

const gateKey = (gate: Gate): string => `${gate.kind}.${gate.index}`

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

/** Which window the round is in at `now` (the database's clock), and how long it has left. */
function windowAt(round: Round, now: number): { index: number; left: number | null } {
  const open = round.segments.find((s) => s.status === 1)
  if (open) return { index: open.segment - 1, left: Math.max(0, Math.ceil((Date.parse(open.closesAt) - now) / 1000)) }
  const waiting = round.segments.find((s) => s.status === 0)
  if (waiting) return { index: waiting.segment - 1, left: null }
  return { index: SEGMENTS - 1, left: null }
}

export default function NumberGame({ onExpired }: { onExpired: () => void }): ReactNode {
  const [tableId, setTableId] = useState(TABLES[0].id)
  const [board, setBoard] = useState<Board | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [chosen, setChosen] = useState<number[]>([])
  const [preview, setPreview] = useState<api.NumberGamePreview | null>(null)
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const picked = useRef(false)

  const spec = TABLES.find((t) => t.id === tableId) ?? TABLES[0]
  const balls = board?.board ?? spec.balls

  // A table of one's own: the board, the chosen balls and the preview all start again.
  useEffect(() => {
    picked.current = false
    setBoard(null)
    setChosen([])
    setPreview(null)
  }, [tableId])

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const asked = Date.now()
      const r = await api.getNumberGameTable(GID, tableId)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setBoard(r.value)
        if (!picked.current && r.value.pending) setChosen([...r.value.pending.balls])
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
  }, [reload, tableId, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(h)
  }, [])

  // What the chosen balls would do, asked again whenever they or the money on the table change.
  const moneyKey = useMemo(() => JSON.stringify([board?.round?.counter, board?.gates.map((g) => g.stake)]), [board])
  useEffect(() => {
    if (chosen.length === 0) {
      setPreview(null)
      return
    }
    let alive = true
    void api.previewNumberGame(GID, tableId, chosen).then((r) => {
      if (!alive) return
      if (r.ok) setPreview(r.value)
      else if (r.status === 401) onExpired()
    })
    return () => { alive = false }
  }, [chosen, tableId, moneyKey, onExpired])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  const clock = now + offset
  const round = board?.round ?? null
  const live = round ? windowAt(round, clock) : null
  const pending = board?.pending ?? null
  const out = useMemo(
    () => new Set((round?.segments ?? []).map((s) => s.ball).filter((b): b is number => b !== null)),
    [round],
  )
  const won = useMemo(() => new Set((preview?.segments ?? []).flatMap((s) => s.wins).map(gateKey)), [preview])

  // Every gate's money, each settling window apart: the window that pays it is the one a draw is weighed on.
  const byWindow = useMemo(() => {
    const windows = new Map<number, Array<{ gate: Gate; stake: number; players: number; rate: number }>>()
    for (const g of board?.gates ?? []) {
      const list = windows.get(g.settles) ?? []
      const was = list.find((x) => x.gate.kind === g.kind && x.gate.index === g.index)
      if (was) {
        was.stake += g.stake
        was.players = Math.max(was.players, g.players)
      } else {
        list.push({ gate: { kind: g.kind, index: g.index }, stake: g.stake, players: g.players, rate: g.rate })
      }
      windows.set(g.settles, list)
    }
    for (const list of windows.values()) list.sort((a, b) => b.stake - a.stake)
    return windows
  }, [board])
  const stake = (board?.gates ?? []).reduce((s, g) => s + g.stake, 0)

  function toggle(ball: number): void {
    setChosen((list) => (list.includes(ball) ? list.filter((b) => b !== ball) : list.length < SEGMENTS ? [...list, ball] : list))
  }

  async function chooseBest(): Promise<void> {
    setBusy(true)
    const r = await api.bestNumberGame(GID, tableId)
    setBusy(false)
    if (r.ok) { setChosen([...r.value.balls]); setPreview(r.value) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không tìm được bộ banh.')
  }

  async function setCau(): Promise<void> {
    if (chosen.length === 0) return
    setBusy(true)
    const r = await api.setNumberGameResult(GID, tableId, chosen, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt ${chosen.length} banh cho ván kế của ${spec.name}.`); setNote(''); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được bộ banh.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearNumberGameResult(GID, tableId)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ bộ banh chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  const gateBox = (item: { gate: Gate; stake: number; players: number; rate: number }): ReactNode => (
    <div
      key={gateKey(item.gate)}
      className={`ng-box has${won.has(gateKey(item.gate)) ? ' won' : ''}`}
      title={`${item.players} người · tỉ lệ ${rate(item.rate)}`}
    >
      <span className="ng-box-name">{gateName(item.gate)}</span>
      <small>{rate(item.rate)}</small>
      <span className="ng-chip">{short(item.stake)}</span>
    </div>
  )

  return (
    <div className="ng-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Number Game 609</h1>
          <p className="page-sub reveal d1">
            Number Game của cổng Hitclub · Go88: sáu bàn, mỗi ván ba banh, mỗi banh một cửa sổ cược. Tiền thật từng cửa; đặt một đến ba
            banh cho <b>ván kế</b> của bàn, kèm phần nhà cái giữ được ứng với bộ banh đó. Auto thua ở trang “Auto thua”, công tắc game ở
            trang “Games”.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <span className="ng-gn"><small>Ván</small>#{round?.counter ?? '—'}</span>
        </div>
      </div>

      <div className="ng-tabs reveal d1">
        {TABLES.map((t) => (
          <button
            type="button"
            key={t.id}
            className={`ng-tab${t.id === tableId ? ' on' : ''}`}
            onClick={() => setTableId(t.id)}
          >
            {t.name}
            <small>{t.variant} · {t.balls} banh</small>
          </button>
        ))}
      </div>

      <div className="ng-top">
        <div className="ng-left">
          <div className="card card-pad reveal d2">
            <div className="ng-rail" aria-label="Ba cửa sổ của ván">
              {(round?.segments ?? []).map((s) => {
                const state = s.status === 1 ? 'now' : s.status >= 2 ? 'done' : ''
                return (
                  <span key={s.segment} className={`ng-step ${state}`}>
                    Banh {s.segment}
                    <b>{s.ball ?? '?'}</b>
                    <small>
                      {SEGMENT_STATE[s.status] ?? s.status}
                      {s.status === 1 && live?.left !== null && live?.index === s.segment - 1 ? ` · ${live.left}s` : ''}
                      {s.steered ? ' · đã lái' : ''}
                    </small>
                  </span>
                )
              })}
              {round === null ? <span className="ng-dim">Bàn chưa mở ván nào.</span> : null}
            </div>
            <div className="ng-result">
              {round?.status === 4 ? <span className="ng-void">Ván hoàn tiền</span> : null}
              {round?.houseNet !== undefined ? (
                <>
                  <span className={round.houseNet >= 0 ? 'ng-up' : 'ng-down'}>nhà cái {signed(round.houseNet)}</span>
                  <span className="ng-dim">trả {money(round.returned ?? 0)} / thu {money(round.staked ?? 0)} trên các banh đã ra</span>
                </>
              ) : <span className="ng-dim">Chưa có banh nào ra trong ván này.</span>}
            </div>

            <div className="ng-board">
              {Array.from({ length: SEGMENTS }, (_, i) => i + 1).map((segment) => {
                const list = byWindow.get(segment) ?? []
                return (
                  <div key={segment} className="ng-window">
                    <div className="ng-window-head">
                      Cửa sổ {segment}
                      <small>{segment === SEGMENTS ? 'trả cả Banh thứ 2/3 của cửa sổ 1' : 'trả ngay khi banh ra'}</small>
                      <b>{short(list.reduce((s, g) => s + g.stake, 0))}</b>
                    </div>
                    <div className="ng-row">
                      {list.length > 0 ? list.map(gateBox) : <span className="ng-dim">Chưa có tiền.</span>}
                    </div>
                  </div>
                )
              })}
            </div>

            <div className="ng-foot">
              <span>Cửa <b>{money(stake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Các ván trước</h3><span className="sub">{board?.history.length ?? 0} ván gần nhất</span></div>
            <div className="ng-road">
              {(board?.history ?? []).slice(0, ROAD_SHOWN).map((h) => (
                <span
                  key={h.counter}
                  className={`ng-dot${h.steered ? ' steered' : ''}`}
                  title={`Ván #${h.counter}: ${(h.balls ?? []).join(' ')}${h.steered ? ' — đã lái' : ''}`}
                >
                  {(h.balls ?? []).join(' ')}
                </span>
              ))}
              {(board?.history.length ?? 0) === 0 ? <span className="ng-dim">Chưa có ván nào trả xong.</span> : null}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người cược thật</h3><span className="sub">{round ? `ván #${round.counter} · ${board?.bettors.length ?? 0} người` : '—'}</span></div>
            <div className="table-wrap">
              <table className="tbl compact">
                <thead>
                  <tr><th>Người chơi · IP</th><th className="num">Số dư</th><th>Cửa</th><th className="num">Trả</th><th className="num">Lãi/lỗ đời</th></tr>
                </thead>
                <tbody>
                  {(board?.bettors ?? []).map((b) => (
                    <tr key={b.id}>
                      <td>
                        <b>{b.name}</b> <span className={`ng-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                        <div className="ng-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
                      </td>
                      <td className="num">{money(b.balance)}</td>
                      <td>
                        <b>{money(b.stake)}</b>
                        <div className="ng-dim">{b.gates.map((g) => `B${g.segment} ${gateName(g)}: ${short(g.stake)}`).join(' · ')}</div>
                      </td>
                      <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
                      <td className={`num ${b.pnl > 0 ? 'ng-up' : b.pnl < 0 ? 'ng-down' : ''}`}>{signed(b.pnl)}</td>
                    </tr>
                  ))}
                  {(board?.bettors.length ?? 0) === 0 ? <tr><td colSpan={5} className="ng-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div className="ng-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt banh</h3><span className="sub">{spec.name} · áp cho ván kế</span></div>
            {pending ? (
              <div className="ng-pending">
                <div className="ng-pending-balls">{pending.balls.map((b, i) => <span key={b} className="ng-ball">{i + 1}: {b}</span>)}</div>
                <div className="ng-pending-line">
                  <div><b>Đang chờ ván kế</b><div className="ng-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div></div>
                  <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
                </div>
              </div>
            ) : null}
            <div className="ng-chosen">
              {Array.from({ length: SEGMENTS }, (_, i) => (
                <span key={i} className={`ng-slot${chosen[i] !== undefined ? ' on' : ''}`}>
                  <small>Banh {i + 1}</small>{chosen[i] ?? '—'}
                </span>
              ))}
            </div>
            <div className="ng-picker">
              {Array.from({ length: balls }, (_, i) => i + 1).map((b) => (
                <button
                  type="button"
                  key={b}
                  className={`ng-pick${chosen.includes(b) ? ' on' : ''}${out.has(b) ? ' fell' : ''}`}
                  onClick={() => toggle(b)}
                  disabled={!chosen.includes(b) && chosen.length >= SEGMENTS}
                >
                  {b}
                </button>
              ))}
            </div>
            <div className="ng-preview">
              {preview ? (
                <>
                  <span>Nhà cái <b className={preview.houseNet >= 0 ? 'ng-up' : 'ng-down'}>{signed(preview.houseNet)}</b></span>
                  <span className="ng-dim">trả {money(preview.returned)} / thu {money(preview.staked)}</span>
                  {preview.segments.map((s) => (
                    <span key={s.segment} className="ng-dim">
                      Banh {s.segment} = {s.ball}: nhà cái {signed(s.houseNet)}
                      {s.wins.length > 0 ? ` · thắng: ${s.wins.map(gateName).join(' · ')}` : ' · không cửa nào thắng'}
                    </span>
                  ))}
                  <span className="ng-dim">Tính trên tiền của ván đang chạy — bộ banh rơi vào ván kế.</span>
                </>
              ) : <span className="ng-dim">Chọn 1–3 banh ({chosen.length}/3).</span>}
            </div>
            <div className="ng-buttons">
              <button type="button" className="btn sm" disabled={busy} onClick={() => void chooseBest()}>Nhà lời nhất</button>
              <button type="button" className="btn sm" disabled={busy || chosen.length === 0} onClick={() => setChosen([])}>Bỏ chọn</button>
            </div>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn ng-go" disabled={busy || chosen.length === 0} onClick={() => void setCau()}>
              {chosen.length === 0 ? 'Chọn 1–3 banh' : `Đặt ${chosen.length} banh cho ván kế`}
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}
