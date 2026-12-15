import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './baucua.css'
import './xocdia.css'

// The seven gates (Games.XocDia/Gate.cs), by eid; each wins on the white-coin count rt (0..4).
const GATES: ReadonlyArray<{ name: string; wins: (rt: number) => boolean }> = [
  { name: '4 Đỏ', wins: (rt) => rt === 0 },
  { name: '3 Đỏ', wins: (rt) => rt === 1 },
  { name: 'Chẵn', wins: (rt) => rt % 2 === 0 },
  { name: '3 Trắng', wins: (rt) => rt === 3 },
  { name: '4 Trắng', wins: (rt) => rt === 4 },
  { name: 'Lẻ', wins: (rt) => rt % 2 === 1 },
  { name: 'Sấp Đôi', wins: (rt) => rt === 2 },
]
// The five distinct results, by white-coin count rt; the coins are a canonical arrangement (first rt white).
const RESULTS: ReadonlyArray<{ rt: number; name: string; coins: [number, number, number, number] }> = [
  { rt: 0, name: '4 Đỏ', coins: [0, 0, 0, 0] },
  { rt: 1, name: '3 Đỏ · 1 Trắng', coins: [1, 0, 0, 0] },
  { rt: 2, name: '2 Đỏ · 2 Trắng', coins: [1, 1, 0, 0] },
  { rt: 3, name: '1 Đỏ · 3 Trắng', coins: [1, 1, 1, 0] },
  { rt: 4, name: '4 Trắng', coins: [1, 1, 1, 1] },
]
// 2009, the Hitclub/Go88 version of the classic tables (all seven gates, Sấp Đôi among them): its own rooms, set like gid 9's.
const GAMES: Record<number, string> = { 14: 'Xóc Đĩa Tứ Linh', 9: 'Xóc Đĩa thường', 2009: 'Xóc Đĩa 7 cửa (Hitclub/Go88)' }
const GIDS = [14, 9, 2009]
const ROOMS: Record<number, string[]> = {
  14: ['Hoàng Kim Long', 'Hoả Chu Tước', 'Hải Huyền Vũ', 'Phong Bạch Hổ'],
  9: ['Phòng 1', 'Phòng 2', 'Phòng 3', 'Phòng 4', 'Phòng 5', 'Phòng 6'],
  2009: ['Phòng 1', 'Phòng 2', 'Phòng 3', 'Phòng 4', 'Phòng 5', 'Phòng 6'],
}
const JACKPOT_GID = 14
const JACKPOT_ROOM = 0
const POLL_MS = 2000

function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}
function rtOf(c1: number, c2: number, c3: number, c4: number): number {
  return c1 + c2 + c3 + c4
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

function Coins({ rt }: { rt: number }): ReactNode {
  return (
    <span className="xd-coins" aria-label={`${rt} trắng`}>
      {[0, 1, 2, 3].map((i) => <span key={i} className={`xd-coin ${i < rt ? 'white' : 'red'}`} />)}
    </span>
  )
}

export default function XocDia({ onExpired }: { onExpired: () => void }): ReactNode {
  const [gid, setGid] = useState(14)
  const [room, setRoom] = useState(0)
  const [table, setTable] = useState<api.XocDiaTable | null>(null)
  const [pickRt, setPickRt] = useState(-1) // -1 = chưa chọn (ngẫu nhiên, không ép)
  const [popGate, setPopGate] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const [busy, setBusy] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const [reload, setReload] = useState(0)
  const first = useRef(true)

  useEffect(() => {
    let alive = true
    first.current = true
    async function tick(): Promise<void> {
      const t = await api.getXocDiaTable(gid, room)
      if (!alive) {
        return
      }
      if (t.ok) {
        setTable(t.value)
        if (first.current && t.value.pending) {
          setPickRt(rtOf(t.value.pending.coin1, t.value.pending.coin2, t.value.pending.coin3, t.value.pending.coin4))
        }
      } else if (t.status === 401) {
        onExpired()
        return
      }
      first.current = false
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [gid, room, reload, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(h)
  }, [])

  const rooms = ROOMS[gid] ?? []
  const round = table?.round ?? null
  const open = round?.status === 1
  const closesAt = round ? new Date(round.closesAt).getTime() : 0
  const opensAt = round ? new Date(round.opensAt).getTime() : 0
  const countdown = open ? Math.max(0, Math.ceil((closesAt - now) / 1000)) : null
  const leftFrac = open && closesAt > opensAt ? Math.max(0, Math.min(1, (closesAt - now) / (closesAt - opensAt))) : open ? 1 : 0
  const gateStake = (g: number): number => table?.gates.find((x) => x.gate === g)?.stake ?? 0
  const pending = table?.pending ?? null
  const revealed = round?.status === 2 && round.rt !== null ? round.rt : null
  const winners = revealed !== null
    ? new Set<number>(GATES.map((g, eid) => (g.wins(revealed) ? eid : -1)).filter((e) => e >= 0))
    : new Set<number>()
  const showPop = gid === JACKPOT_GID && room === JACKPOT_ROOM

  function changeGid(g: number): void {
    setGid(g)
    setRoom(0)
    setPickRt(-1)
  }
  function changeRoom(r: number): void {
    setRoom(r)
    setPickRt(-1)
  }

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  async function setCau(): Promise<void> {
    if (pickRt < 0) {
      return
    }
    const coins = RESULTS[pickRt].coins
    setBusy(true)
    const r = await api.setXocDiaResult(gid, room, coins[0], coins[1], coins[2], coins[3], null)
    setBusy(false)
    if (r.ok) { toast('ok', `Đã ép cầu ván đang chạy — ${rooms[room]}: ${RESULTS[pickRt].name}`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được cầu.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearXocDiaResult(gid, room)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ cầu chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function pop(): Promise<void> {
    setBusy(true)
    const r = await api.popJackpot(gid, popGate, null, room)
    setBusy(false)
    if (r.ok) toast(r.value === 'asked' ? 'ok' : 'info', r.value === 'asked'
      ? `Đã hẹn nổ hũ cửa ${GATES[popGate].name} — ván đang chạy sẽ nổ khi chốt (nếu không có cược ví).`
      : 'Chưa nổ được (chưa có ván đang chạy / đã hẹn rồi).')
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', api.JACKPOT_OFF_WORDS)
    else toast('err', 'Không nổ được hũ.')
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Xóc Đĩa — chỉnh cầu & hũ</h1>
          <p className="page-sub reveal d1">Ép kết quả ván đang chạy theo từng phòng, và nổ hũ. Chỉ áp khi đăng ký đóng.</p>
        </div>
        <div className="page-actions reveal d2">
          <div className="bc-tabs">
            {GIDS.map((g) => (
              <button key={g} type="button" className={`bc-tab${g === gid ? ' on' : ''}`} onClick={() => changeGid(g)}>
                {GAMES[g]}
              </button>
            ))}
          </div>
        </div>
      </div>

      {/* Phòng */}
      <div className="card card-pad reveal d2" style={{ marginBottom: '1rem' }}>
        <div className="t-label">Phòng</div>
        <div className="xd-rooms">
          {rooms.map((name, r) => (
            <button key={r} type="button" className={`bc-tab${r === room ? ' on' : ''}`} onClick={() => changeRoom(r)}>
              {name}{r === JACKPOT_ROOM && gid === JACKPOT_GID ? ' 🏆' : ''}
            </button>
          ))}
        </div>
      </div>

      {/* Phiên + đếm ngược + hũ */}
      <div className="card card-pad reveal d2 bc-top">
        <div className="bc-round">
          <div className="t-label">Phiên · {rooms[room] ?? `Phòng ${room}`}</div>
          <div className="bc-gn">#{round?.gn ?? '—'}</div>
          <span className={`pill ${open ? 'ok' : round?.status === 2 ? '' : 'fail'}`}>
            {open ? 'Đang cược' : round?.status === 2 ? 'Đang trả thưởng' : round ? 'Đang xử lý' : 'Chờ phiên mới'}
          </span>
        </div>
        <div className="bc-count">
          <div className="bc-count-num">{countdown !== null ? `${countdown}s` : round?.status === 2 ? 'Trả thưởng' : round ? '…' : 'Chờ ván mới'}</div>
          <div className="bc-progress" aria-hidden><i style={{ width: `${(1 - leftFrac) * 100}%` }} /></div>
        </div>
        <div className="bc-jackpot">
          <div className="t-label">🏆 Hũ hiện tại</div>
          <div className="bc-pot">{table?.jackpot ? fmt(table.jackpot.pot) : '—'}</div>
          {table?.jackpot
            ? <div className="muted-sm">mầm {fmt(table.jackpot.seed)}{table.jackpot.cap ? ` · trần ${fmt(table.jackpot.cap)}` : ''}</div>
            : <div className="muted-sm">Phòng này không có hũ</div>}
        </div>
      </div>

      {/* Kết quả ván + bàn cược (7 cửa) */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="t-label">Bàn cược {revealed !== null ? '· kết quả ván này:' : ''}</div>
        {revealed !== null ? (
          <div className="xd-result">
            <Coins rt={revealed} />
            <span className="xd-rt">{revealed} trắng · {4 - revealed} đỏ</span>
          </div>
        ) : null}
        <div className="bc-board xd-board">
          {GATES.map((g, eid) => (
            <div key={eid} className={`bc-cell xd-cell${winners.has(eid) ? ' bc-win' : ''}`}>
              <div className="bc-name">{g.name}</div>
              <div className="bc-stake num">{fmt(gateStake(eid))}</div>
            </div>
          ))}
        </div>
      </div>

      {/* Chỉnh cầu (trái) + Nổ hũ (phải, chỉ phòng hũ) */}
      <div className={showPop ? 'grid-2' : ''} style={{ marginTop: '1rem' }}>
        <div className="card card-pad reveal d2">
          <div className="bc-section-head">
            <span className="t-h">🎯 Chỉnh cầu (ép kết quả ván đang chạy)</span>
            <span className="bc-chosen">
              Kết quả chọn:
              {pickRt < 0 ? <span className="bc-chosen-die bc-q">?</span> : <Coins rt={RESULTS[pickRt].rt} />}
              <span className="muted-sm" style={{ marginLeft: '.3rem' }}>{pickRt < 0 ? '(ngẫu nhiên — chưa ép)' : RESULTS[pickRt].name}</span>
            </span>
          </div>
          <div className="xd-results">
            {RESULTS.map((res) => (
              <button key={res.rt} type="button" className={`xd-res${pickRt === res.rt ? ' on' : ''}`} onClick={() => setPickRt(res.rt)}>
                <Coins rt={res.rt} />
                <span className="xd-res-name">{res.name}</span>
              </button>
            ))}
          </div>
          <div style={{ display: 'flex', gap: '.5rem', alignItems: 'center', marginTop: '.6rem', flexWrap: 'wrap' }}>
            <button type="button" className="btn primary" disabled={busy || pickRt < 0} onClick={setCau}>Đặt cầu</button>
            {pending ? <button type="button" className="btn" disabled={busy} onClick={clearCau}>Huỷ cầu</button> : null}
          </div>
          <div className="muted-sm" style={{ marginTop: '.4rem' }}>
            {pending ? `Đang chờ: ${rtOf(pending.coin1, pending.coin2, pending.coin3, pending.coin4)} trắng (${pending.createdBy})` : 'Không có cầu chờ.'}
          </div>
        </div>

        {showPop ? (
          <div className="card card-pad reveal d2">
            <div className="bc-section-head">
              <span className="t-h">🎰 Nổ hũ</span>
              <span className="bc-chosen">Cửa chọn: {GATES[popGate].name}</span>
            </div>
            <p className="muted-sm">Chọn cửa rồi Nổ hũ; ván trống kế tiếp nổ, chia cho tên ảo. (Chỉ phòng {ROOMS[JACKPOT_GID][JACKPOT_ROOM]}.)</p>
            <div className="xd-gates">
              {GATES.slice(0, 6).map((g, eid) => (
                <button key={eid} type="button" className={`xd-res${popGate === eid ? ' on' : ''}`} onClick={() => setPopGate(eid)}>{g.name}</button>
              ))}
            </div>
            <button type="button" className="btn danger" style={{ marginTop: '.6rem' }} disabled={busy} onClick={pop}>Nổ hũ cửa {GATES[popGate].name}</button>
          </div>
        ) : null}
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      {/* Lịch sử */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="t-label">Lịch sử gần đây</div>
        <div className="bc-history xd-history">
          {(table?.history ?? []).map((h) => (
            <div key={h.gn} className="bc-hist">
              <div className="bc-hist-gn">#{h.gn}</div>
              <Coins rt={h.rt} />
            </div>
          ))}
          {(table?.history ?? []).length === 0 ? <span className="muted-sm">Chưa có.</span> : null}
        </div>
      </div>
    </>
  )
}
