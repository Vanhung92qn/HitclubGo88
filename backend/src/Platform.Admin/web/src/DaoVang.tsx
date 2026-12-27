import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './daovang.css'

// Chỉnh cầu — Đào Vàng 607 (các cổng đời B, client gid 230; docs/cong/go88/HOP-DONG-DAO-VANG.md §11). Game này KHÔNG có ván chung: một phiên là
// của riêng một người chơi, từ hòn đá đầu tiên tới quả bom hoặc tới nút NHẬN. Nên cần gạt cũng là của riêng một người: một LỆNH nằm chờ phiên kế
// tiếp của họ ("cho ăn k hòn rồi nổ", hoặc "cho ăn trọn bàn"), phiên đầu tiên vừa khớp sẽ lấy. Trang này: ngày đang xem (thống kê, phiên đã kết
// thúc, chi tiết từng phiên), các phiên đang mở, và ô đặt lệnh. Auto thua đặt ở trang Auto thua; công tắc game ở trang Game.
const GID = 607
const POLL_MS = 3000
const TICK_MS = 1000
const NOTE_MAX = 500
const CELLS = 20

const STATUSES: Record<number, string> = { 1: 'Đang chơi', 2: 'Đã nhận', 3: 'Dính bom' }
// game.daovang_session.source: nguồn kết quả của phiên.
const SOURCES: Record<number, string> = { 1: 'Tự nhiên', 2: 'Chỉnh cầu', 3: 'Auto thua' }
const ORDERS: Record<number, string> = { 1: 'Đang chờ phiên', 2: 'Đã áp', 3: 'Đã huỷ' }
const MINE_CHOICES: ReadonlyArray<number> = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15]

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Outcome = 'first' | 'count' | 'clear'

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function signed(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n))
}

function netClass(n: number): string {
  return n > 0 ? 'dv-up' : n < 0 ? 'dv-down' : 'dv-dim'
}

function factorText(f: number): string {
  return `${f.toLocaleString('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}x`
}

function clock(iso: string): string {
  const d = new Date(iso)
  return d.toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit', second: '2-digit' })
}

/** Today in Vietnam, "yyyy-MM-dd": the day the board opens on, as the server's business calendar has it. */
function vietnamToday(): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date())
  const part = (type: string): string => parts.find((p) => p.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}`
}

/** What an order asks for, in words: the page says the same thing the server does. */
function orderText(mines: number | null, stake: number | null, gold: number | null): string {
  const what = gold === null ? 'cho ăn trọn bàn' : gold === 0 ? 'nổ ngay hòn đầu' : `cho ăn ${gold} hòn rồi nổ`
  const when = [mines === null ? null : `bàn ${mines} bom`, stake === null ? null : `cược ${money(stake)}`].filter((w) => w !== null)
  return when.length === 0 ? what : `${what} · chỉ khi ${when.join(' · ')}`
}

/**
 * Lưới 4×5 của game: hòn đá chưa đập, cục vàng đã đập (kèm thứ tự đập), quả bom. `bombs` chỉ có ở chi tiết ván — bom chưa lộ vẽ mờ, và
 * trang admin mới thấy nó: server không bao giờ gửi hòn chưa đập cho người chơi (CLAUDE.md rule 17).
 */
function BoardGrid({ opened, bombs, big }: { opened: readonly number[]; bombs?: readonly number[]; big?: boolean }): ReactNode {
  const order = new Map<number, number>()
  opened.forEach((cell, at) => order.set(cell, at + 1))
  const mined = new Set(bombs ?? [])
  return (
    <div className={`dv-grid${big ? ' big' : ''}`} aria-label="Bàn 20 hòn">
      {Array.from({ length: CELLS }, (_, cell) => {
        const at = order.get(cell)
        const bomb = mined.has(cell)
        const cls = at === undefined ? (bombs && bomb ? 'dv-cell mine' : 'dv-cell rock') : bomb ? 'dv-cell boom' : 'dv-cell gold'
        return (
          <span key={cell} className={cls} title={`Hòn ${cell}`}>
            {at === undefined ? null : <b>{at}</b>}
          </span>
        )
      })}
    </div>
  )
}

/** Một con số của ngày. */
function Tile({ label, value, tone }: { label: string; value: string; tone?: string }): ReactNode {
  return (
    <div className="dv-tile">
      <small>{label}</small>
      <b className={tone}>{value}</b>
    </div>
  )
}

export default function DaoVang({ onExpired }: { onExpired: () => void }): ReactNode {
  const [day, setDay] = useState(() => vietnamToday())
  const [board, setBoard] = useState<api.DaoVangBoard | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [detail, setDetail] = useState<api.DaoVangSessionDetail | null>(null)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const detailRef = useRef<HTMLDivElement>(null)

  // Ô đặt lệnh.
  const [who, setWho] = useState<number | null>(null)
  const [mines, setMines] = useState<string>('')
  const [stake, setStake] = useState<string>('')
  const [outcome, setOutcome] = useState<Outcome>('first')
  const [count, setCount] = useState<string>('3')
  const [note, setNote] = useState('')

  const toast = useCallback((kind: Toast['kind'], text: string): void => {
    const id = ++toastId.current
    setToasts((all) => [...all, { id, kind, text }])
    window.setTimeout(() => setToasts((all) => all.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3200)
    window.setTimeout(() => setToasts((all) => all.filter((t) => t.id !== id)), 3600)
  }, [])

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const r = await api.getDaoVangBoard(GID, day)
      if (!alive) return
      if (r.ok) {
        setBoard(r.value)
        setOffset(Date.parse(r.value.now) - Date.now())
      } else if (r.status === 401) {
        onExpired()
        return
      }
      if (alive) window.setTimeout(() => { if (alive) void tick() }, POLL_MS)
    }
    void tick()
    return () => { alive = false }
  }, [day, reload, onExpired])

  useEffect(() => {
    const id = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(id)
  }, [])

  // The round detail opens below a long page: bring it where the eye is.
  useEffect(() => {
    if (detail !== null) detailRef.current?.scrollIntoView({ block: 'start', behavior: 'smooth' })
  }, [detail])

  // Người chơi được chọn sẵn: người đầu tiên của danh sách, một lần, khi bảng về.
  useEffect(() => {
    setWho((chosen) => (chosen !== null ? chosen : (board?.players[0]?.id ?? null)))
  }, [board])

  const totals = board?.totals ?? null
  const rtp = useMemo(() => (totals && totals.staked > 0 ? (totals.paid * 100) / totals.staked : null), [totals])
  const serverNow = now + offset

  async function openDetail(sessionId: number): Promise<void> {
    const r = await api.getDaoVangSession(GID, sessionId)
    if (r.ok) setDetail(r.value)
    else if (r.status === 401) onExpired()
    else toast('err', 'Không đọc được phiên.')
  }

  async function place(): Promise<void> {
    if (who === null) {
      toast('err', 'Chọn người chơi đã.')
      return
    }
    const goldAsked = outcome === 'clear' ? null : outcome === 'first' ? 0 : Number(count)
    if (outcome === 'count' && (!Number.isSafeInteger(goldAsked) || goldAsked === null || goldAsked < 1 || goldAsked > 19)) {
      toast('err', 'Số hòn vàng phải từ 1 đến 19.')
      return
    }
    const minesAsked = mines === '' ? null : Number(mines)
    const stakeAsked = stake === '' ? null : Number(stake.replace(/[^\d]/g, ''))
    if (stakeAsked !== null && (!Number.isSafeInteger(stakeAsked) || stakeAsked < 1000 || stakeAsked > 100_000_000)) {
      toast('err', 'Mức cược phải từ 1.000 đến 100.000.000.')
      return
    }
    if (goldAsked !== null && minesAsked !== null && goldAsked > CELLS - minesAsked) {
      toast('err', `Bàn ${minesAsked} bom chỉ có ${CELLS - minesAsked} hòn vàng.`)
      return
    }
    setBusy(true)
    const r = await api.setDaoVangOrder(GID, {
      playerId: who,
      mines: minesAsked,
      stake: stakeAsked,
      gold: goldAsked,
      note: note.trim() === '' ? null : note.trim(),
    })
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt lệnh #${r.value}: ${orderText(minesAsked, stakeAsked, goldAsked)}.`)
      setNote('')
      setReload((n) => n + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Cần gạt tắt khi đăng ký công khai đang mở.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền superadmin.')
    else if (r.status === 404) toast('err', 'Không có người chơi này.')
    else toast('err', 'Không đặt được lệnh.')
  }

  async function cancel(playerId: number): Promise<void> {
    setBusy(true)
    const r = await api.clearDaoVangOrder(GID, playerId)
    setBusy(false)
    if (r.ok) {
      toast(r.value ? 'ok' : 'info', r.value ? 'Đã huỷ lệnh.' : 'Không có lệnh nào đang chờ.')
      setReload((n) => n + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'forbidden') toast('err', 'Cần quyền superadmin.')
    else toast('err', 'Không huỷ được lệnh.')
  }

  const waiting = board?.orders.filter((o) => o.status === 1) ?? []
  const past = board?.orders.filter((o) => o.status !== 1).slice(0, 20) ?? []

  return (
    <div className="dv-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Đào Vàng</h1>
          <p className="page-sub reveal d1">
            Đào Vàng của cổng Hitclub · Go88: bàn 20 hòn, người chơi chọn 1–15 quả bom rồi đập từng hòn tới khi NHẬN hoặc dính bom. Không có ván
            chung, nên cần gạt là một <b>lệnh chờ phiên kế tiếp</b> của một người chơi — phiên đầu tiên khớp số bom và mức cược của lệnh sẽ lấy.
            Phiên bị cần gạt vẫn tính vào thống kê tiền, đếm riêng. Auto thua đặt ở trang Auto thua.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <label className="dv-day">
            <span>Ngày</span>
            <input type="date" value={day} onChange={(e) => { setDay(e.target.value); setDetail(null) }} />
          </label>
        </div>
      </div>

      <div className="dv-chips reveal d2">
        <span className={`dv-chip ${board?.switchOpen ? 'on' : 'off'}`}>Công tắc game: {board?.switchOpen ? 'đang mở' : 'đang đóng'}</span>
        <span className={`dv-chip ${board && board.autoLosePercent > 0 ? 'warn' : ''}`}>Auto thua: {board?.autoLosePercent ?? 0}% số phiên</span>
        <span className="dv-chip">Đang mở: {board?.open.length ?? 0} phiên</span>
      </div>

      <div className="dv-top">
        <div className="dv-left">
          <div className="card card-pad reveal d2">
            <h2 className="card-title">Đang chơi</h2>
            {board === null ? <p className="dv-dim">Đang đọc…</p> : board.open.length === 0 ? (
              <p className="dv-dim">Không có phiên nào đang mở.</p>
            ) : (
              <div className="dv-opens">
                {board.open.map((s) => {
                  const left = Math.max(0, Math.round((Date.parse(s.deadlineAt) - serverNow) / 1000))
                  return (
                    <div key={s.id} className="dv-open">
                      <BoardGrid opened={s.opened} />
                      <div className="dv-open-body">
                        <div className="dv-open-head">
                          <b>{s.name}</b> <span className="dv-dim">{s.username}</span>
                          {s.source !== 1 ? <small className="dv-lever">{SOURCES[s.source] ?? s.source}{s.rigGold === null ? '' : ` · ${s.rigGold} hòn`}</small> : null}
                          {s.auto ? <small className="dv-auto">Tự động</small> : null}
                        </div>
                        <div className="dv-open-line">
                          <span>cược <b>{money(s.stake)}</b></span>
                          <span>{s.mines} bom</span>
                          <span>{s.gold} hòn vàng</span>
                          <span className="dv-up">{factorText(s.factor)}</span>
                          <span>đang giữ <b>{money(s.held)}</b></span>
                          <span className="dv-dim">còn {Math.floor(left / 60)}:{String(left % 60).padStart(2, '0')}</span>
                        </div>
                      </div>
                      <button type="button" className="btn ghost" onClick={() => void openDetail(s.id)}>Chi tiết</button>
                    </div>
                  )
                })}
              </div>
            )}
            <p className="dv-hint">Lưới trên là những hòn người chơi đã đập; bấm “Chi tiết” để xem cả những quả bom chưa lộ.</p>
          </div>

          <div className="card card-pad reveal d3">
            <h2 className="card-title">Ngày {day}</h2>
            {totals === null ? <p className="dv-dim">Đang đọc…</p> : (
              <>
                <div className="dv-tiles">
                  <Tile label="Phiên" value={money(totals.sessions)} />
                  <Tile label="Người chơi" value={money(totals.players)} />
                  <Tile label="Thu" value={money(totals.staked)} />
                  <Tile label="Trả" value={money(totals.paid)} />
                  <Tile label="Nhà cái" value={signed(totals.houseNet)} tone={netClass(totals.houseNet)} />
                  <Tile label="RTP thực" value={rtp === null ? '—' : `${rtp.toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%`} />
                  <Tile label="Dính bom" value={money(totals.blown)} />
                  <Tile label="Đã nhận" value={money(totals.taken)} />
                  <Tile label="Hết giờ" value={money(totals.autoTaken)} />
                  <Tile label="Tự động" value={money(totals.auto)} />
                  <Tile label="Chỉnh cầu" value={money(totals.ordered)} tone={totals.ordered > 0 ? 'dv-lever-text' : undefined} />
                  <Tile label="Auto thua" value={money(totals.autoLost)} tone={totals.autoLost > 0 ? 'dv-lever-text' : undefined} />
                </div>
                {totals.ordered + totals.autoLost > 0 ? (
                  <p className="dv-hint">
                    Phiên do cần gạt: <b>{money(totals.ordered + totals.autoLost)}</b> phiên, nhà cái <b className={netClass(totals.riggedNet)}>{signed(totals.riggedNet)}</b> —
                    đã nằm trong các ô trên, đây chỉ là phần tách riêng.
                  </p>
                ) : null}
                <div className="table-wrap dv-mines">
                  <table className="tbl compact">
                    <thead><tr><th>Bàn</th><th className="num">Phiên</th><th className="num">Thu</th><th className="num">Trả</th><th className="num">Nhà cái</th><th className="num">Dính bom</th></tr></thead>
                    <tbody>
                      {board?.mines.map((m) => (
                        <tr key={m.mines}>
                          <td>{m.mines} bom</td>
                          <td className="num">{money(m.sessions)}</td>
                          <td className="num">{money(m.staked)}</td>
                          <td className="num">{money(m.paid)}</td>
                          <td className={`num ${netClass(m.staked - m.paid)}`}>{signed(m.staked - m.paid)}</td>
                          <td className="num">{money(m.blown)}</td>
                        </tr>
                      ))}
                      {board && board.mines.length === 0 ? <tr><td colSpan={6} className="dv-dim">Ngày này chưa có phiên nào.</td></tr> : null}
                    </tbody>
                  </table>
                </div>
              </>
            )}
          </div>

          <div className="card card-pad reveal d3">
            <h2 className="card-title">Phiên đã kết thúc</h2>
            <div className="table-wrap">
              <table className="tbl compact">
                <thead>
                  <tr><th>#</th><th>Người chơi</th><th className="num">Cược</th><th>Bàn</th><th className="num">Hệ số</th><th className="num">Trả</th><th>Kết</th><th>Giờ</th></tr>
                </thead>
                <tbody>
                  {board?.sessions.map((s) => (
                    <tr key={s.id} className="dv-row" onClick={() => void openDetail(s.id)}>
                      <td><button type="button" className="dv-link">{s.id}</button></td>
                      <td>
                        <b>{s.name}</b>
                        <div className="dv-dim">{s.username}</div>
                      </td>
                      <td className="num">{money(s.stake)}</td>
                      <td>{s.mines} bom · {s.gold} vàng{s.auto ? ' · tự động' : ''}</td>
                      <td className={`num ${s.status === 3 ? 'dv-down' : 'dv-up'}`}>{s.status === 3 ? '—' : factorText(s.factor)}</td>
                      <td className="num">{money(s.paid)}</td>
                      <td>
                        <span className={s.status === 3 ? 'dv-down' : 'dv-up'}>{STATUSES[s.status] ?? s.status}</span>
                        {s.autoTaken ? <small className="dv-auto">Hết giờ</small> : null}
                        {s.source !== 1 ? <small className="dv-lever">{SOURCES[s.source] ?? s.source}</small> : null}
                      </td>
                      <td className="dv-dim">{clock(s.endedAt)}</td>
                    </tr>
                  ))}
                  {board && board.sessions.length === 0 ? <tr><td colSpan={8} className="dv-dim">Ngày này chưa có phiên nào kết thúc.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div className="dv-right">
          <div className="card card-pad reveal d2">
            <h2 className="card-title">Đặt lệnh</h2>
            <label className="dv-field">
              <span>Người chơi</span>
              <select value={who ?? ''} onChange={(e) => setWho(e.target.value === '' ? null : Number(e.target.value))}>
                {board?.players.map((p) => (
                  <option key={p.id} value={p.id}>{p.name} ({p.username}){p.waiting ? ' — đang có lệnh' : ''}</option>
                ))}
              </select>
            </label>

            <fieldset className="dv-pick">
              <legend>Kết quả phiên tới</legend>
              <label><input type="radio" name="dv-outcome" checked={outcome === 'first'} onChange={() => setOutcome('first')} /> Nổ ngay hòn đầu</label>
              <label className="dv-pick-count">
                <input type="radio" name="dv-outcome" checked={outcome === 'count'} onChange={() => setOutcome('count')} />
                Cho ăn
                <input type="number" min={1} max={19} value={count} onChange={(e) => { setCount(e.target.value); setOutcome('count') }} />
                hòn rồi nổ
              </label>
              <label><input type="radio" name="dv-outcome" checked={outcome === 'clear'} onChange={() => setOutcome('clear')} /> Cho ăn trọn bàn (không có bom)</label>
            </fieldset>

            <label className="dv-field">
              <span>Chỉ khi bàn có</span>
              <select value={mines} onChange={(e) => setMines(e.target.value)}>
                <option value="">bao nhiêu bom cũng được</option>
                {MINE_CHOICES.map((m) => <option key={m} value={m}>{m} bom</option>)}
              </select>
            </label>

            <label className="dv-field">
              <span>Chỉ khi cược đúng</span>
              <input type="text" inputMode="numeric" placeholder="để trống: mức nào cũng được" value={stake} onChange={(e) => setStake(e.target.value)} />
            </label>

            <label className="dv-field">
              <span>Ghi chú</span>
              <input type="text" maxLength={NOTE_MAX} placeholder="không bắt buộc" value={note} onChange={(e) => setNote(e.target.value)} />
            </label>

            <button type="button" className="btn primary dv-place" disabled={busy || who === null} onClick={() => void place()}>Đặt lệnh</button>
            <p className="dv-hint">
              Lệnh nằm chờ tới khi người chơi mở một phiên khớp nó; lệnh mới thay lệnh cũ. Lệnh chỉ được <b>một phiên</b> dùng, rồi tự đóng.
              Bàn đã đập tới đâu giữ nguyên tới đó — server chỉ chia lại những hòn CHƯA đập, nên người chơi không thấy gì khác thường.
            </p>
          </div>

          <div className="card card-pad reveal d3">
            <h2 className="card-title">Lệnh đang chờ</h2>
            {waiting.length === 0 ? <p className="dv-dim">Không có lệnh nào đang chờ.</p> : (
              <div className="dv-orders">
                {waiting.map((o) => (
                  <div key={o.id} className="dv-order">
                    <div>
                      <b>{o.name}</b> <span className="dv-dim">{o.username}</span>
                      <div>{orderText(o.mines, o.stake, o.gold)}</div>
                      <div className="dv-dim">#{o.id} · {o.createdBy} · {clock(o.createdAt)}{o.note ? ` · ${o.note}` : ''}</div>
                    </div>
                    <button type="button" className="btn ghost" disabled={busy} onClick={() => void cancel(o.playerId)}>Huỷ</button>
                  </div>
                ))}
              </div>
            )}
            {past.length > 0 ? (
              <div className="table-wrap dv-past">
                <table className="tbl compact">
                  <thead><tr><th>#</th><th>Người chơi</th><th>Lệnh</th><th>Kết</th></tr></thead>
                  <tbody>
                    {past.map((o) => (
                      <tr key={o.id}>
                        <td>{o.id}</td>
                        <td>{o.name}</td>
                        <td>{orderText(o.mines, o.stake, o.gold)}</td>
                        <td>
                          {ORDERS[o.status] ?? o.status}
                          {o.appliedSessionId === null ? null : (
                            <> · <button type="button" className="dv-link" onClick={() => void openDetail(o.appliedSessionId!)}>phiên {o.appliedSessionId}</button></>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : null}
          </div>
        </div>
      </div>

      {detail === null ? null : (
        <div className="card card-pad dv-detail" ref={detailRef}>
          <div className="dv-detail-head">
            <h2 className="card-title">Chi tiết phiên #{detail.id}</h2>
            <button type="button" className="btn ghost" onClick={() => setDetail(null)}>Đóng</button>
          </div>
          <div className="dv-detail-body">
            <div>
              <BoardGrid opened={detail.opened} bombs={detail.bombs} big />
              <p className="dv-hint">
                Số trên hòn là thứ tự đập. Hòn mờ là bom chưa lộ — chỉ trang admin thấy; người chơi không bao giờ nhận hòn chưa đập.
              </p>
            </div>
            <div className="dv-detail-facts">
              <div><span>Người chơi</span><b>{detail.name} <small className="dv-dim">{detail.username}</small></b></div>
              <div><span>Số dư hiện tại</span><b>{money(detail.balance)}</b></div>
              <div><span>Cược</span><b>{money(detail.stake)}</b></div>
              <div><span>Bàn</span><b>{detail.mines} bom · {detail.gold} hòn vàng{detail.auto ? ' · lượt tự động' : ''}</b></div>
              <div><span>Hệ số</span><b className={detail.status === 3 ? 'dv-down' : 'dv-up'}>{detail.status === 3 ? '—' : factorText(detail.factor)}</b></div>
              <div><span>Trả</span><b>{money(detail.paid)}</b></div>
              <div><span>Nhà cái</span><b className={netClass(detail.stake - detail.paid)}>{signed(detail.stake - detail.paid)}</b></div>
              <div><span>Kết</span><b className={detail.status === 3 ? 'dv-down' : 'dv-up'}>{STATUSES[detail.status] ?? detail.status}{detail.autoTaken ? ' (hết giờ)' : ''}</b></div>
              <div><span>Nguồn kết quả</span><b className={detail.source === 1 ? '' : 'dv-lever-text'}>{SOURCES[detail.source] ?? detail.source}{detail.rigGold === null ? '' : ` · ${detail.rigGold} hòn vàng rồi nổ`}</b></div>
              <div><span>Bắt đầu</span><b>{clock(detail.startedAt)}</b></div>
              <div><span>Kết thúc</span><b>{detail.endedAt === null ? 'còn đang chơi' : clock(detail.endedAt)}</b></div>
              {detail.order === null ? null : (
                <div><span>Lệnh</span><b>#{detail.order.id} · {orderText(detail.order.mines, detail.order.stake, detail.order.gold)} · {detail.order.createdBy}{detail.order.note ? ` · ${detail.order.note}` : ''}</b></div>
              )}
            </div>
          </div>
          <div className="table-wrap dv-ladder">
            <table className="tbl compact">
              <thead><tr><th>Hòn vàng</th><th className="num">Hệ số</th><th className="num">Nhận được</th></tr></thead>
              <tbody>
                {detail.ladder.map((step) => (
                  <tr key={step.gold} className={step.gold === detail.gold ? 'dv-at' : undefined}>
                    <td>{step.gold}</td>
                    <td className="num">{factorText(step.factor)}</td>
                    <td className="num">{money(step.paid)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </div>
  )
}
