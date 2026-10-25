import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'

// Games that support auto-lose today. A new game plugs in by adding its gid here once its close-time logic lands
// (docs/THIET-KE-ADMIN-CAN-THIEP.md §9). gid -> name, as Games.tsx keeps it (game_switch carries no name).
const GAMES: Record<number, string> = {
  100: 'Tài Xỉu',
}
const SUPPORTED: readonly number[] = [100]

export default function AutoLose({ onExpired }: { onExpired: () => void }): ReactNode {
  const [state, setState] = useState<Record<number, boolean> | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState<number | null>(null)
  const [reload, setReload] = useState(0)

  useEffect(() => {
    let alive = true
    setLoading(true)
    setError('')
    Promise.all(SUPPORTED.map((id) => api.getAutoLose(id).then((r) => [id, r] as const))).then((results) => {
      if (!alive) {
        return
      }
      const next: Record<number, boolean> = {}
      for (const [id, r] of results) {
        if (r.ok) {
          next[id] = r.value
        } else if (r.status === 401) {
          onExpired()
          return
        } else {
          setError('Không tải được trạng thái auto thua.')
          setState(null)
          setLoading(false)
          return
        }
      }
      setState(next)
      setLoading(false)
    })
    return () => {
      alive = false
    }
  }, [reload, onExpired])

  async function flip(id: number, on: boolean): Promise<void> {
    setBusy(id)
    setError('')
    const result = await api.setAutoLose(id, on)
    setBusy(null)
    if (result.ok) {
      setReload((x) => x + 1)
    } else if (result.status === 401) {
      onExpired()
    } else if (result.error === 'forbidden') {
      setError('Cần quyền Super Admin để đổi auto thua.')
    } else {
      setError('Không đổi được trạng thái auto thua.')
    }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Auto thua</h1>
          <p className="page-sub reveal d1">
            Bật: mỗi ván server cho kết quả về cửa/bên ÍT tiền nhất — người cược to thua. Chỉ áp khi đăng ký đóng; nếu có
            “chỉnh cầu” chờ cho ván đó thì chỉnh cầu được ưu tiên.
          </p>
        </div>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Auto thua</th>
              <th style={{ textAlign: 'right' }}>Thao tác</th>
            </tr>
          </thead>
          <tbody>
            {SUPPORTED.map((id) => {
              const on = state?.[id] ?? false
              return (
                <tr key={id}>
                  <td>
                    <div className="acct">
                      <span className="av"><Icon name="dice" /></span>
                      <div>
                        <div className="nm">{GAMES[id] ?? `Game ${id}`}</div>
                        <div className="id">#{id}</div>
                      </div>
                    </div>
                  </td>
                  <td><span className={`pill ${on ? 'fail' : 'ok'}`}>{on ? 'Đang bật (ép thua)' : 'Tắt'}</span></td>
                  <td style={{ textAlign: 'right' }}>
                    <button
                      type="button"
                      className={`btn sm ${on ? '' : 'danger'}`}
                      disabled={busy === id || state === null}
                      onClick={() => flip(id, !on)}
                    >
                      {busy === id ? '…' : on ? 'Tắt' : 'Bật ép thua'}
                    </button>
                  </td>
                </tr>
              )
            })}
            {loading ? <tr><td colSpan={3} className="tbl-empty">Đang tải…</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}
