import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'

// Games that support auto-lose today. A new game plugs in by adding its gid here once its close-time logic lands
// (docs/THIET-KE-ADMIN-CAN-THIEP.md §9). gid -> name, as Games.tsx keeps it (game_switch carries no name).
const GAMES: Record<number, string> = {
  100: 'Tài Xỉu',
  12: 'Bầu Cua thường',
  16: 'Bầu Cua Lộc Thú',
  14: 'Xóc Đĩa Tứ Linh',
  9: 'Xóc Đĩa thường',
  507: 'Rồng Hổ',
  420: 'Baccarat Kim Tài',
  427: 'Roulette',
  303: 'Lô Đề Nhanh',
  206: 'Trên Dưới',
  506: 'Aviator',
  501: 'Sun Rồng',
}
const SUPPORTED: readonly number[] = [100, 12, 16, 14, 9, 507, 420, 427, 303, 206, 506, 501]

export default function AutoLose({ onExpired }: { onExpired: () => void }): ReactNode {
  const [percent, setPercent] = useState<Record<number, number> | null>(null)
  const [draft, setDraft] = useState<Record<number, string>>({})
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
      const next: Record<number, number> = {}
      for (const [id, r] of results) {
        if (r.ok) {
          next[id] = r.value
        } else if (r.status === 401) {
          onExpired()
          return
        } else {
          setError('Không tải được % auto thua.')
          setPercent(null)
          setLoading(false)
          return
        }
      }
      setPercent(next)
      setDraft(Object.fromEntries(Object.entries(next).map(([k, v]) => [k, String(v)])))
      setLoading(false)
    })
    return () => {
      alive = false
    }
  }, [reload, onExpired])

  async function save(id: number): Promise<void> {
    const n = Math.round(Number(draft[id]))
    if (!Number.isFinite(n) || n < 0 || n > 100) {
      setError('Nhập số 0–100.')
      return
    }
    setBusy(id)
    setError('')
    const result = await api.setAutoLose(id, n)
    setBusy(null)
    if (result.ok) {
      setReload((x) => x + 1)
    } else if (result.status === 401) {
      onExpired()
    } else if (result.error === 'forbidden') {
      setError('Cần quyền Super Admin để đổi auto thua.')
    } else {
      setError('Không lưu được % auto thua.')
    }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Auto thua</h1>
          <p className="page-sub reveal d1">
            % số ván server cho kết quả về cửa/bên ÍT tiền nhất (người cược to thua). 0 = tắt · 100 = ép mọi ván · ở giữa =
            nhà cái “cắn dần” nhẹ (vd 20 ≈ 1/5 số ván). Chỉ áp khi đăng ký đóng; chỉnh cầu (một ván) được ưu tiên hơn.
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
              <th>% ép thua hiện tại</th>
              <th style={{ textAlign: 'right' }}>Đổi</th>
            </tr>
          </thead>
          <tbody>
            {SUPPORTED.map((id) => {
              const cur = percent?.[id] ?? 0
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
                  <td><span className={`pill ${cur > 0 ? 'fail' : 'ok'}`}>{cur > 0 ? `Đang ép ${cur}%` : 'Tắt (0%)'}</span></td>
                  <td style={{ textAlign: 'right' }}>
                    <span className="row-confirm">
                      <input
                        className="input"
                        style={{ maxWidth: '5rem' }}
                        type="number"
                        min={0}
                        max={100}
                        inputMode="numeric"
                        value={draft[id] ?? ''}
                        disabled={busy === id || percent === null}
                        onChange={(e) => setDraft((d) => ({ ...d, [id]: e.target.value }))}
                      />
                      <span className="muted-sm">%</span>
                      <button type="button" className="btn sm primary" disabled={busy === id || percent === null} onClick={() => save(id)}>
                        {busy === id ? '…' : 'Lưu'}
                      </button>
                    </span>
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
