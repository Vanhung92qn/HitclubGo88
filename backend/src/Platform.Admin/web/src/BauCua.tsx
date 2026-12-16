import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './baucua.css'

// eid 0..5 (Games.BauCua/Gate.cs) with the owner's prepared icons (served from /public/baucua/{locthu,thuong}/).
// Both variants share the icon_* file names; only the folder (artwork) differs. The Hitclub/Go88 version (2012) shows the classic's.
// The admin speaks the family's gates on every version: the generation-B client's own eid order never reaches this page.
const ANIMALS: ReadonlyArray<{ name: string; file: string }> = [
  { name: 'Nai', file: 'icon_nai' },
  { name: 'Bầu', file: 'icon_bau' },
  { name: 'Gà', file: 'icon_ga' },
  { name: 'Cá', file: 'icon_ca' },
  { name: 'Cua', file: 'icon_cua' },
  { name: 'Tôm', file: 'icon_tom' },
]
const GAMES: Record<number, string> = { 12: 'Bầu Cua thường', 16: 'Bầu Cua Lộc Thú', 2012: 'Bầu Cua 4 ô (Hitclub/Go88)', 3012: 'Bầu Cua Bonus' }
// 2012 is built on every portal's hosts, its switch closed where unused (docs/cong/README.md §6): always a tab, as 16 and 12.
const GIDS = [16, 12, 2012]
// The versions only some portals serve (docs/cong/README.md §6): a tab only where /api/admin/portal-games names it.
const PORTAL_GIDS: readonly number[] = [3012]
// The versions without a jackpot (Bầu Cua Bonus: docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §1, "Hũ"): no pot, no pop.
const NO_JACKPOT: readonly number[] = [3012]
// 2012's jackpot (docs/THIET-KE-HU.md, model A version 2): a pop lays its four cells alike and shares among the real players on the
// gate — bets do not cancel it, nobody on the gate does.
const SHARES_WITH_PLAYERS = 2012
const POLL_MS = 2000

function iconUrl(gid: number, eid: number): string {
  return `/baucua/${gid === 16 ? 'locthu' : 'thuong'}/${ANIMALS[eid].file}.png`
}
function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}

type Triple = [number, number, number]
type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

export default function BauCua({ onExpired }: { onExpired: () => void }): ReactNode {
  const [gid, setGid] = useState(16)
  const [table, setTable] = useState<api.BauCuaTable | null>(null)
  const [pick, setPick] = useState<Triple>([-1, -1, -1]) // -1 = chưa chọn (ngẫu nhiên, không ép)
  const [popGate, setPopGate] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const [busy, setBusy] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const [reload, setReload] = useState(0)
  const first = useRef(true)
  const [served, setServed] = useState<readonly number[]>([])
  const tabs: readonly number[] = [...GIDS, ...served]
  const jackpot = !NO_JACKPOT.includes(gid)

  useEffect(() => {
    let alive = true
    api.getPortalGames().then((portal) => {
      if (alive && portal.ok) setServed(PORTAL_GIDS.filter((id) => portal.value.includes(id)))
    }).catch(() => undefined)
    return () => {
      alive = false
    }
  }, [])

  useEffect(() => {
    let alive = true
    first.current = true
    async function tick(): Promise<void> {
      const t = await api.getBauCuaTable(gid)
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
  // Gates the revealed result landed on — their frames blink so the admin sees the winners at a glance.
  const winners = round?.status === 2 && round.die1 !== null
    ? new Set<number>([round.die1, round.die2 ?? round.die1, round.die3 ?? round.die1])
    : new Set<number>()

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  async function setCau(): Promise<void> {
    setBusy(true)
    const r = await api.setBauCuaResult(gid, pick[0], pick[1], pick[2], null)
    setBusy(false)
    if (r.ok) { toast('ok', `Đã ép cầu ván đang chạy: ${ANIMALS[pick[0]].name} · ${ANIMALS[pick[1]].name} · ${ANIMALS[pick[2]].name}`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được cầu.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearBauCuaResult(gid)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ cầu chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function pop(): Promise<void> {
    setBusy(true)
    const r = await api.popJackpot(gid, popGate, null)
    setBusy(false)
    if (r.ok) toast(r.value === 'asked' ? 'ok' : 'info', r.value === 'asked'
      ? gid === SHARES_WITH_PLAYERS
        ? `Đã hẹn nổ hũ cửa ${ANIMALS[popGate].name} — khi chốt, bốn ô cùng con này, chia cho người cược cửa này (không ai cược thì huỷ hẹn).`
        : `Đã hẹn nổ hũ cửa ${ANIMALS[popGate].name} — ván đang chạy sẽ nổ khi chốt (nếu không có cược ví).`
      : 'Chưa nổ được (chưa có ván đang chạy / đã hẹn rồi).')
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', api.JACKPOT_OFF_WORDS)
    else toast('err', 'Không nổ được hũ.')
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Bầu Cua — chỉnh cầu & hũ</h1>
          <p className="page-sub reveal d1">Ép kết quả ván đang chạy và nổ hũ. Chỉ áp khi đăng ký đóng.</p>
        </div>
        <div className="page-actions reveal d2">
          <div className="bc-tabs">
            {tabs.map((g) => (
              <button key={g} type="button" className={`bc-tab${g === gid ? ' on' : ''}`} onClick={() => setGid(g)}>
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
            {open ? 'Đang cược' : round?.status === 2 ? 'Đang trả thưởng' : round ? 'Đang xử lý' : 'Chờ phiên mới'}
          </span>
        </div>
        <div className="bc-count">
          <div className="bc-count-num">{countdown !== null ? `${countdown}s` : round?.status === 2 ? 'Trả thưởng' : round ? '…' : 'Chờ ván mới'}</div>
          <div className="bc-progress" aria-hidden><i style={{ width: `${(1 - left) * 100}%` }} /></div>
        </div>
        {jackpot ? (
          <div className="bc-jackpot">
            <div className="t-label">🏆 Hũ hiện tại</div>
            <div className="bc-pot">{table?.jackpot ? fmt(table.jackpot.pot) : '—'}</div>
            {table?.jackpot ? <div className="muted-sm">mầm {fmt(table.jackpot.seed)}{table.jackpot.cap ? ` · trần ${fmt(table.jackpot.cap)}` : ''}</div> : null}
          </div>
        ) : null}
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
        {round?.status === 2 && round.reels ? (
          <div className="bc-pickrow">
            <span className="muted-sm">Ô slot:</span>
            {round.reels.map((c, i) => (
              <img key={i} className="bc-chosen-die" src={iconUrl(gid, c)} alt={ANIMALS[c].name} />
            ))}
          </div>
        ) : null}
        <div className="bc-board">
          {ANIMALS.map((a, eid) => (
            <div key={eid} className={`bc-cell${winners.has(eid) ? ' bc-win' : ''}`}>
              <img className="bc-animal" src={iconUrl(gid, eid)} alt={a.name} />
              <div className="bc-name">{a.name}</div>
              <div className="bc-stake num">{fmt(gateStake(eid))}</div>
            </div>
          ))}
        </div>
      </div>

      {/* Chỉnh cầu (trái) + Nổ hũ (phải) */}
      <div className="grid-2" style={{ marginTop: '1rem' }}>
      <div className="card card-pad reveal d2">
        <div className="bc-section-head">
          <span className="t-h">🎯 Chỉnh cầu (ép kết quả ván đang chạy)</span>
          <span className="bc-chosen">
            Kết quả chọn:
            {pick.map((d, i) => d < 0
              ? <span key={i} className="bc-chosen-die bc-q">?</span>
              : <img key={i} className="bc-chosen-die" src={iconUrl(gid, d)} alt={ANIMALS[d].name} />)}
            {pick.some((d) => d < 0) ? <span className="muted-sm" style={{ marginLeft: '.3rem' }}>(ngẫu nhiên — chưa ép)</span> : null}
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
          <button type="button" className="btn primary" disabled={busy || pick.some((d) => d < 0)} onClick={setCau}>Đặt cầu</button>
          {pending ? <button type="button" className="btn" disabled={busy} onClick={clearCau}>Huỷ cầu</button> : null}
        </div>
        <div className="muted-sm" style={{ marginTop: '.4rem' }}>
          {pending ? `Đang chờ: ${ANIMALS[pending.die1].name} - ${ANIMALS[pending.die2].name} - ${ANIMALS[pending.die3].name} (${pending.createdBy})` : 'Không có cầu chờ.'}
        </div>
      </div>

      {jackpot ? (
      <div className="card card-pad reveal d2">
        <div className="bc-section-head">
          <span className="t-h">🎰 Nổ hũ</span>
          <span className="bc-chosen">Cửa chọn: <img className="bc-chosen-die" src={iconUrl(gid, popGate)} alt={ANIMALS[popGate].name} /> {ANIMALS[popGate].name}</span>
        </div>
        <p className="muted-sm">
          {gid === SHARES_WITH_PLAYERS
            ? 'Chọn cửa (bấm con) rồi Nổ hũ; ván đang chạy nổ khi chốt: bốn ô cùng con đó, chia cho người cược cửa đó.'
            : 'Chọn cửa (bấm con) rồi Nổ hũ; ván trống kế tiếp nổ, chia cho tên ảo.'}
        </p>
        <div className="bc-pickrow" style={{ marginTop: '.3rem' }}>
          {ANIMALS.map((a, eid) => (
            <button key={eid} type="button" className={`bc-chip${popGate === eid ? ' on' : ''}`} title={a.name} onClick={() => setPopGate(eid)}>
              <img src={iconUrl(gid, eid)} alt={a.name} />
            </button>
          ))}
        </div>
        <button type="button" className="btn danger" style={{ marginTop: '.6rem' }} disabled={busy} onClick={pop}>Nổ hũ cửa {ANIMALS[popGate].name}</button>
      </div>
      ) : (
      <div className="card card-pad reveal d2">
        <div className="bc-section-head"><span className="t-h">🎁 Ô thưởng</span></div>
        <p className="muted-sm">Bản này không có hũ. Ô thưởng rút lúc chốt ván, từ bảng đã duyệt; admin không đặt ô (cầu đặt ở bên trái vẫn áp, ô vẫn rút).</p>
      </div>
      )}
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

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
              {h.reels ? (
                <div className="bc-hist-dice" title="Ô slot">
                  {h.reels.map((c, i) => <img key={i} src={iconUrl(gid, c)} alt="" style={{ width: 16, height: 16 }} />)}
                </div>
              ) : null}
            </div>
          ))}
          {(table?.history ?? []).length === 0 ? <span className="muted-sm">Chưa có.</span> : null}
        </div>
      </div>
    </>
  )
}

