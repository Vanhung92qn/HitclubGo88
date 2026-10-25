import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './baucua.css'

// eid 0..5 (Games.BauCua/Gate.cs) with the owner's prepared icons (served from /public/baucua/*).
const ANIMALS: ReadonlyArray<{ name: string; locthu: string; thuong: string }> = [
  { name: 'Nai', locthu: 'icon_nai', thuong: 'sb_deer' },
  { name: 'Bầu', locthu: 'icon_bau', thuong: 'sb_gourd' },
  { name: 'Gà', locthu: 'icon_ga', thuong: 'sb_rooster' },
  { name: 'Cá', locthu: 'icon_ca', thuong: 'sb_fish' },
  { name: 'Cua', locthu: 'icon_cua', thuong: 'sb_crab' },
  { name: 'Tôm', locthu: 'icon_tom', thuong: 'sb_lobster' },
]
const GAMES: Record<number, string> = { 12: 'Bầu Cua thường', 16: 'Bầu Cua Lộc Thú' }
const GIDS = [16, 12]
const POLL_MS = 2000

function iconUrl(gid: number, eid: number): string {
  const a = ANIMALS[eid]
  return gid === 16 ? `/baucua/locthu/${a.locthu}.png` : `/baucua/thuong/${a.thuong}.png`
}
function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}

type Triple = [number, number, number]

export default function BauCua({ onExpired }: { onExpired: () => void }): ReactNode {
  const [gid, setGid] = useState(16)
  const [table, setTable] = useState<api.BauCuaTable | null>(null)
  const [pick, setPick] = useState<Triple>([0, 0, 0])
  const [percent, setPercent] = useState<number | null>(null)
  const [draft, setDraft] = useState('')
  const [popGate, setPopGate] = useState(0)
  const [msg, setMsg] = useState('')
  const [busy, setBusy] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const [reload, setReload] = useState(0)
  const first = useRef(true)

  useEffect(() => {
    let alive = true
    first.current = true
    async function tick(): Promise<void> {
      const [t, pc] = await Promise.all([api.getBauCuaTable(gid), api.getAutoLose(gid)])
      if (!alive) {
        return
      }
      if (t.ok) {
        setTable(t.value)
        if (first.current && t.value.pending) {
          setPick([t.value.pending.die1, t.value.pending.die2, t.value.pending.die3])
        }
      } else if (t.status === 401) {
        onExpired()
        return
      }
      if (pc.ok) {
        setPercent(pc.value)
        if (first.current) {
          setDraft(String(pc.value))
        }
      }
      first.current = false
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [gid, reload, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(h)
  }, [])

  const round = table?.round ?? null
  const open = round?.status === 1
  const closesAt = round ? new Date(round.closesAt).getTime() : 0
  const opensAt = round ? new Date(round.opensAt).getTime() : 0
  const countdown = open ? Math.max(0, Math.ceil((closesAt - now) / 1000)) : null
  const left = open && closesAt > opensAt ? Math.max(0, Math.min(1, (closesAt - now) / (closesAt - opensAt))) : open ? 1 : 0
  const gateStake = (g: number): number => table?.gates.find((x) => x.gate === g)?.stake ?? 0
  const pending = table?.pending ?? null

  async function setCau(): Promise<void> {
    setBusy(true); setMsg('')
    const r = await api.setBauCuaResult(gid, pick[0], pick[1], pick[2], null)
    setBusy(false)
    if (r.ok) { setMsg(`Đã đặt cầu ván tới: ${ANIMALS[pick[0]].name} - ${ANIMALS[pick[1]].name} - ${ANIMALS[pick[2]].name}`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') setMsg('Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') setMsg('Cần quyền Super Admin.')
    else setMsg('Không đặt được cầu.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearBauCuaResult(gid)
    setBusy(false)
    if (r.ok) { setMsg('Đã huỷ cầu chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else setMsg('Không huỷ được.')
  }

  async function savePercent(): Promise<void> {
    const n = Math.round(Number(draft))
    if (!Number.isFinite(n) || n < 0 || n > 100) { setMsg('% phải 0–100.'); return }
    setBusy(true); setMsg('')
    const r = await api.setAutoLose(gid, n)
    setBusy(false)
    if (r.ok) { setMsg(`Đã đặt auto thua ${n}%.`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else setMsg('Không lưu được auto thua.')
  }

  async function pop(): Promise<void> {
    setBusy(true); setMsg('')
    const r = await api.popJackpot(gid, popGate, null)
    setBusy(false)
    if (r.ok) setMsg(r.value === 'asked' ? `Đã hẹn nổ hũ cửa ${ANIMALS[popGate].name} — ván trống kế tiếp sẽ nổ.` : 'Chưa nổ được (chưa có ván mở / đã hẹn).')
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') setMsg('Chỉ nổ được khi đăng ký đóng.')
    else setMsg('Không nổ được hũ.')
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Bầu Cua — chỉnh cầu & hũ</h1>
          <p className="page-sub reveal d1">Ép kết quả ván tới, auto thua %, và nổ hũ. Chỉ áp khi đăng ký đóng.</p>
        </div>
        <div className="page-actions reveal d2">
          <div className="bc-tabs">
            {GIDS.map((g) => (
              <button key={g} type="button" className={`bc-tab${g === gid ? ' on' : ''}`} onClick={() => { setGid(g); setMsg('') }}>
                {GAMES[g]}
              </button>
            ))}
          </div>
        </div>
      </div>

      {/* Phiên + đếm ngược + hũ */}
      <div className="card card-pad reveal d2 bc-top">
        <div className="bc-round">
          <div className="t-label">Phiên</div>
          <div className="bc-gn">#{round?.gn ?? '—'}</div>
          <span className={`pill ${open ? 'ok' : round?.status === 2 ? '' : 'fail'}`}>
            {open ? 'Đang cược' : round?.status === 2 ? 'Đã chốt' : round ? 'Đang xử lý' : '—'}
          </span>
        </div>
        <div className="bc-count">
          <div className="bc-count-num">{countdown !== null ? `${countdown}s` : round?.status === 2 ? 'Mở thưởng' : '—'}</div>
          <div className="bc-progress" aria-hidden><i style={{ width: `${(1 - left) * 100}%` }} /></div>
        </div>
        <div className="bc-jackpot">
          <div className="t-label">🏆 Hũ hiện tại</div>
          <div className="bc-pot">{table?.jackpot ? fmt(table.jackpot.pot) : '—'}</div>
          {table?.jackpot ? <div className="muted-sm">mầm {fmt(table.jackpot.seed)}{table.jackpot.cap ? ` · trần ${fmt(table.jackpot.cap)}` : ''}</div> : null}
        </div>
      </div>

      {/* Kết quả ván (khi đã chốt) + bàn cược */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="t-label">Bàn cược {round?.status === 2 && round.die1 !== null ? '· kết quả ván này:' : ''}</div>
        {round?.status === 2 && round.die1 !== null ? (
          <div className="bc-result">
            {[round.die1, round.die2, round.die3].map((d, i) => (
              <img key={i} className="bc-die" src={iconUrl(gid, d as number)} alt={ANIMALS[d as number].name} />
            ))}
          </div>
        ) : null}
        <div className="bc-board">
          {ANIMALS.map((a, eid) => (
            <div key={eid} className="bc-cell">
              <img className="bc-animal" src={iconUrl(gid, eid)} alt={a.name} />
              <div className="bc-name">{a.name}</div>
              <div className="bc-stake num">{fmt(gateStake(eid))}</div>
            </div>
          ))}
        </div>
      </div>

      {/* Chỉnh cầu */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">🎯 Chỉnh cầu (ép kết quả ván tới)</span>
          <span className="bc-chosen">
            Kết quả chọn:
            {pick.map((d, i) => <img key={i} className="bc-chosen-die" src={iconUrl(gid, d)} alt={ANIMALS[d].name} />)}
          </span>
        </div>
        {[0, 1, 2].map((slot) => (
          <div key={slot} className="bc-pickrow">
            <span className="bc-pick-label">Hạt {slot + 1}</span>
            {ANIMALS.map((a, eid) => (
              <button
                key={eid}
                type="button"
                className={`bc-chip${pick[slot] === eid ? ' on' : ''}`}
                title={a.name}
                onClick={() => setPick((p) => { const t = [...p] as Triple; t[slot] = eid; return t })}
              >
                <img src={iconUrl(gid, eid)} alt={a.name} />
              </button>
            ))}
          </div>
        ))}
        <div style={{ display: 'flex', gap: '.5rem', alignItems: 'center', marginTop: '.6rem', flexWrap: 'wrap' }}>
          <button type="button" className="btn primary" disabled={busy} onClick={setCau}>Đặt cầu</button>
          {pending ? <button type="button" className="btn" disabled={busy} onClick={clearCau}>Huỷ cầu</button> : null}
          <span className="muted-sm">
            {pending ? `Đang chờ: ${ANIMALS[pending.die1].name} - ${ANIMALS[pending.die2].name} - ${ANIMALS[pending.die3].name} (${pending.createdBy})` : 'Không có cầu chờ.'}
          </span>
        </div>
      </div>

      {/* Auto thua + Nổ hũ */}
      <div className="grid-2" style={{ marginTop: '1rem' }}>
        <div className="card card-pad reveal d2">
          <div className="t-h">💸 Auto thua</div>
          <p className="muted-sm" style={{ marginTop: '.3rem' }}>% số ván ép người chơi thua (kết quả về cửa ít tiền nhất). 0 = tắt.</p>
          <div style={{ display: 'flex', gap: '.5rem', alignItems: 'center', marginTop: '.4rem' }}>
            <input className="input" style={{ maxWidth: '5.5rem' }} type="number" min={0} max={100} inputMode="numeric"
              value={draft} onChange={(e) => setDraft(e.target.value)} />
            <span className="muted-sm">%</span>
            <button type="button" className="btn sm primary" disabled={busy} onClick={savePercent}>Lưu</button>
            <span className={`pill ${(percent ?? 0) > 0 ? 'fail' : 'ok'}`}>{(percent ?? 0) > 0 ? `Đang ép ${percent}%` : 'Tắt'}</span>
          </div>
        </div>
        <div className="card card-pad reveal d2">
          <div className="t-h">🎰 Nổ hũ</div>
          <p className="muted-sm" style={{ marginTop: '.3rem' }}>Hẹn nổ hũ trên một cửa; ván trống kế tiếp nổ, chia cho tên ảo.</p>
          <div style={{ display: 'flex', gap: '.5rem', alignItems: 'center', marginTop: '.4rem', flexWrap: 'wrap' }}>
            <span className="muted-sm">Cửa:</span>
            <select className="input" style={{ maxWidth: '7rem' }} value={popGate} onChange={(e) => setPopGate(Number(e.target.value))}>
              {ANIMALS.map((a, eid) => <option key={eid} value={eid}>{a.name}</option>)}
            </select>
            <button type="button" className="btn sm danger" disabled={busy} onClick={pop}>Nổ hũ</button>
          </div>
        </div>
      </div>

      {msg ? <div className="card card-pad reveal" style={{ marginTop: '1rem' }} role="status">{msg}</div> : null}

      {/* Lịch sử */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="t-label">Lịch sử gần đây</div>
        <div className="bc-history">
          {(table?.history ?? []).map((h) => (
            <div key={h.gn} className="bc-hist">
              <div className="bc-hist-gn">#{h.gn}</div>
              <div className="bc-hist-dice">
                <img src={iconUrl(gid, h.die1)} alt="" /><img src={iconUrl(gid, h.die2)} alt="" /><img src={iconUrl(gid, h.die3)} alt="" />
              </div>
            </div>
          ))}
          {(table?.history ?? []).length === 0 ? <span className="muted-sm">Chưa có.</span> : null}
        </div>
      </div>
    </>
  )
}

