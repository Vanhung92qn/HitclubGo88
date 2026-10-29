import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'

// Baccarat set-result (chỉnh cầu): a CLASS of coup, not cards — who wins (1 Con · 2 Cái · 3 Hoà) and whether each hand opens
// on a pair. The game host deals fresh shoes at the next close until a coup of that class comes up (always one the tableau
// deals), and the round's MD5 no longer opens with it (docs/THIET-KE-BACCARAT.md §4.11). gid -> name, as Games.tsx keeps it.
const GAMES: Record<number, string> = { 420: 'Baccarat Kim Tài' }
const GIDS = [420]
const WINNERS: ReadonlyArray<{ id: number; name: string }> = [
  { id: 1, name: 'Con' },
  { id: 2, name: 'Cái' },
  { id: 3, name: 'Hoà' },
]
const POLL_MS = 2000

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

function describe(winner: number, playerPair: boolean, bankerPair: boolean): string {
  const name = WINNERS.find((w) => w.id === winner)?.name ?? `?${winner}`
  return [name, playerPair ? 'Con đôi' : null, bankerPair ? 'Cái đôi' : null].filter(Boolean).join(' + ')
}

export default function Baccarat({ onExpired }: { onExpired: () => void }): ReactNode {
  const [gid, setGid] = useState(420)
  const [pending, setPending] = useState<api.BaccaratResult | null>(null)
  const [winner, setWinner] = useState(0) // 0 = chưa chọn
  const [playerPair, setPlayerPair] = useState(false)
  const [bankerPair, setBankerPair] = useState(false)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const r = await api.getBaccaratResult(gid)
      if (!alive) {
        return
      }
      if (r.ok) {
        setPending(r.value)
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
  }, [gid, reload, onExpired])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  async function setCau(): Promise<void> {
    setBusy(true)
    const r = await api.setBaccaratResult(gid, winner, playerPair, bankerPair, null)
    setBusy(false)
    if (r.ok) { toast('ok', `Đã ép ván kế tiếp: ${describe(winner, playerPair, bankerPair)}`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được cầu.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearBaccaratResult(gid)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ cầu chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Baccarat — chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Ép kết quả ván kế tiếp khi chốt cược: chọn bên thắng và đôi; bài vẫn chia đúng luật. Mã MD5 của ván bị ép sẽ không khớp. Chỉ áp khi đăng ký đóng.
          </p>
        </div>
        <div className="page-actions reveal d2">
          {GIDS.map((g) => (
            <button key={g} type="button" className={`btn${g === gid ? ' primary' : ''}`} onClick={() => setGid(g)}>
              {GAMES[g]}
            </button>
          ))}
        </div>
      </div>

      <div className="card card-pad reveal d2">
        <div className="t-h">🎯 Kết quả ván kế tiếp</div>
        <div style={{ display: 'flex', gap: '.5rem', marginTop: '.8rem', flexWrap: 'wrap' }}>
          {WINNERS.map((w) => (
            <button key={w.id} type="button" className={`btn${winner === w.id ? ' primary' : ''}`} onClick={() => setWinner(w.id)}>
              {w.name} thắng
            </button>
          ))}
        </div>
        <div style={{ display: 'flex', gap: '1.2rem', marginTop: '.8rem', flexWrap: 'wrap' }}>
          <label><input type="checkbox" checked={playerPair} onChange={(e) => setPlayerPair(e.target.checked)} /> Con đôi</label>
          <label><input type="checkbox" checked={bankerPair} onChange={(e) => setBankerPair(e.target.checked)} /> Cái đôi</label>
        </div>
        <div style={{ display: 'flex', gap: '.5rem', alignItems: 'center', marginTop: '.8rem', flexWrap: 'wrap' }}>
          <button type="button" className="btn primary" disabled={busy || winner === 0} onClick={setCau}>Đặt cầu</button>
          {pending ? <button type="button" className="btn" disabled={busy} onClick={clearCau}>Huỷ cầu</button> : null}
        </div>
        <div className="muted-sm" style={{ marginTop: '.5rem' }}>
          {pending ? `Đang chờ: ${describe(pending.winner, pending.playerPair, pending.bankerPair)} (${pending.createdBy})` : 'Không có cầu chờ.'}
        </div>
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </>
  )
}
