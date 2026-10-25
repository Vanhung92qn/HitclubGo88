import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'

// eid 0..5 (Games.BauCua/Gate.cs): 0 nai, 1 bầu, 2 gà, 3 cá, 4 cua, 5 tôm.
const ANIMALS = ['Nai', 'Bầu', 'Gà', 'Cá', 'Cua', 'Tôm']
const GAMES: Record<number, string> = { 12: 'Bầu Cua thường', 16: 'Bầu Cua Lộc Thú' }
const GIDS = [12, 16]

type Triple = [number, number, number]

export default function BauCua({ onExpired }: { onExpired: () => void }): ReactNode {
  const [pending, setPending] = useState<Record<number, api.BauCuaResult | null>>({})
  const [dice, setDice] = useState<Record<number, Triple>>({ 12: [0, 0, 0], 16: [0, 0, 0] })
  const [gate, setGate] = useState<Record<number, number>>({ 12: 0, 16: 0 })
  const [msg, setMsg] = useState<Record<number, string>>({})
  const [busy, setBusy] = useState<string | null>(null)
  const [reload, setReload] = useState(0)

  useEffect(() => {
    let alive = true
    Promise.all(GIDS.map((id) => api.getBauCuaResult(id).then((r) => [id, r] as const))).then((results) => {
      if (!alive) {
        return
      }
      const next: Record<number, api.BauCuaResult | null> = {}
      for (const [id, r] of results) {
        if (r.ok) {
          next[id] = r.value
        } else if (r.status === 401) {
          onExpired()
          return
        }
      }
      setPending(next)
      setDice((d) => {
        const copy = { ...d }
        for (const [id, p] of Object.entries(next)) {
          if (p) {
            copy[Number(id)] = [p.die1, p.die2, p.die3]
          }
        }
        return copy
      })
    })
    return () => {
      alive = false
    }
  }, [reload, onExpired])

  function say(id: number, text: string): void {
    setMsg((m) => ({ ...m, [id]: text }))
  }

  async function setCau(id: number): Promise<void> {
    setBusy(`set:${id}`)
    say(id, '')
    const [a, b, c] = dice[id]
    const r = await api.setBauCuaResult(id, a, b, c, null)
    setBusy(null)
    if (r.ok) {
      say(id, `Đã đặt cầu ván tới: ${ANIMALS[a]} - ${ANIMALS[b]} - ${ANIMALS[c]}`)
      setReload((x) => x + 1)
    } else if (r.status === 401) {
      onExpired()
    } else if (r.error === 'disabled') {
      say(id, 'Chỉ đặt được khi đăng ký đóng.')
    } else if (r.error === 'forbidden') {
      say(id, 'Cần quyền Super Admin.')
    } else {
      say(id, 'Không đặt được cầu.')
    }
  }

  async function clearCau(id: number): Promise<void> {
    setBusy(`clear:${id}`)
    const r = await api.clearBauCuaResult(id)
    setBusy(null)
    if (r.ok) {
      say(id, 'Đã huỷ cầu chờ.')
      setReload((x) => x + 1)
    } else if (r.status === 401) {
      onExpired()
    } else {
      say(id, 'Không huỷ được.')
    }
  }

  async function pop(id: number): Promise<void> {
    setBusy(`pop:${id}`)
    say(id, '')
    const r = await api.popJackpot(id, gate[id], null)
    setBusy(null)
    if (r.ok) {
      say(id, r.value === 'asked'
        ? `Đã hẹn nổ hũ cửa ${ANIMALS[gate[id]]} — ván trống kế tiếp sẽ nổ, chia cho tên ảo.`
        : 'Chưa nổ được (chưa có ván đang mở, hoặc đã hẹn rồi cho ván này).')
    } else if (r.status === 401) {
      onExpired()
    } else if (r.error === 'disabled') {
      say(id, 'Chỉ nổ được khi đăng ký đóng.')
    } else if (r.error === 'forbidden') {
      say(id, 'Cần quyền Super Admin.')
    } else {
      say(id, 'Không nổ được hũ.')
    }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Bầu Cua: chỉnh cầu & nổ hũ</h1>
          <p className="page-sub reveal d1">
            Đặt kết quả 3 con cho ván tới (ưu tiên hơn auto thua), hoặc hẹn nổ hũ (ván trống kế tiếp nổ, chia cho tên ảo).
            Chỉ áp khi đăng ký đóng.
          </p>
        </div>
      </div>

      <div style={{ display: 'grid', gap: '1rem' }}>
        {GIDS.map((id) => {
          const p = pending[id]
          return (
            <div key={id} className="card card-pad reveal d2">
              <h2 className="t-h" style={{ marginTop: 0 }}>{GAMES[id]} <span className="muted-sm">#{id}</span></h2>

              <div className="t-label">Chỉnh cầu (3 con, ván tới)</div>
              <div style={{ display: 'flex', gap: '.5rem', alignItems: 'center', flexWrap: 'wrap', margin: '.4rem 0 .2rem' }}>
                {[0, 1, 2].map((slot) => (
                  <select
                    key={slot}
                    className="input"
                    style={{ maxWidth: '7rem' }}
                    value={dice[id][slot]}
                    onChange={(e) =>
                      setDice((d) => {
                        const t = [...d[id]] as Triple
                        t[slot] = Number(e.target.value)
                        return { ...d, [id]: t }
                      })
                    }
                  >
                    {ANIMALS.map((name, eid) => (
                      <option key={eid} value={eid}>{name}</option>
                    ))}
                  </select>
                ))}
                <button type="button" className="btn sm primary" disabled={busy !== null} onClick={() => setCau(id)}>Đặt cầu</button>
                {p ? <button type="button" className="btn sm" disabled={busy !== null} onClick={() => clearCau(id)}>Huỷ cầu</button> : null}
              </div>
              <div className="muted-sm">
                {p ? `Đang chờ: ${ANIMALS[p.die1]} - ${ANIMALS[p.die2]} - ${ANIMALS[p.die3]} (${p.createdBy})` : 'Không có cầu chờ.'}
              </div>

              <div className="t-label" style={{ marginTop: '1rem' }}>Nổ hũ (chia cho tên ảo)</div>
              <div style={{ display: 'flex', gap: '.5rem', alignItems: 'center', flexWrap: 'wrap', margin: '.4rem 0' }}>
                <span className="muted-sm">Cửa:</span>
                <select
                  className="input"
                  style={{ maxWidth: '7rem' }}
                  value={gate[id]}
                  onChange={(e) => setGate((g) => ({ ...g, [id]: Number(e.target.value) }))}
                >
                  {ANIMALS.map((name, eid) => (
                    <option key={eid} value={eid}>{name}</option>
                  ))}
                </select>
                <button type="button" className="btn sm danger" disabled={busy !== null} onClick={() => pop(id)}>Nổ hũ</button>
              </div>

              {msg[id] ? <div className="muted-sm" style={{ marginTop: '.5rem' }}>{msg[id]}</div> : null}
            </div>
          )
        })}
      </div>
    </>
  )
}
