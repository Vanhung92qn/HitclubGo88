import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminPlayer } from './api'
import { AdjustDialog, AdjustmentTable, formatCoins } from './MoneyAdjust'
import './money.css'

// "Nạp / rút" (docs/THIET-KE-NAP-RUT.md): phase 1 — the admin adds coins to a person's main account or takes them back, and the list
// of every such order. A bot or a crowd name is never offered: the server refuses them too.

export default function Cashflow({ onExpired }: { onExpired: () => void }): ReactNode {
  const [search, setSearch] = useState('')
  const [hits, setHits] = useState<AdminPlayer[]>([])
  const [searching, setSearching] = useState(false)
  const [target, setTarget] = useState<AdminPlayer | null>(null)
  const [refresh, setRefresh] = useState(0)

  useEffect(() => {
    const term = search.trim()
    if (term.length < 2) {
      setHits([])
      return
    }
    let live = true
    setSearching(true)
    const t = setTimeout(() => {
      // Kind 1: a person — a test account among them, never a bot.
      api.listPlayers({ search: term, kind: 1, page: 1, size: 8 }).then((result) => {
        if (!live) return
        if (result.ok) {
          setHits(result.value.items)
        } else if (result.status === 401) {
          onExpired()
        }
        setSearching(false)
      })
    }, 300)
    return () => {
      live = false
      clearTimeout(t)
    }
  }, [search, refresh, onExpired])

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Nạp / rút</h1>
          <p className="page-sub reveal d1">Cộng hoặc trừ xu ví chính của người chơi (user, tài khoản thử). Mỗi lệnh đi qua sổ cái, có lý do và nhật ký.</p>
        </div>
      </div>

      <div className="card card-pad reveal d1" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <Icon name="coins" />
          <h3>Cộng / trừ xu</h3>
          <span className="sub">Tìm người chơi theo tên đăng nhập hoặc tên hiển thị</span>
        </div>
        <div className="mn-find">
          <div className="input-ic">
            <Icon name="search" />
            <input className="input" placeholder="Nhập ít nhất 2 ký tự…" value={search} onChange={(e) => setSearch(e.target.value)} />
          </div>
          <div className="mn-hits">
            {hits.map((p) => (
              <div key={p.id} className="mn-hit">
                <div className="grow">
                  <div className="nm">{p.displayName || p.username}</div>
                  <div className="muted-sm">@{p.username} · #{p.id}{p.isTestAccount ? ' · test' : ''}</div>
                </div>
                <div className="bal" title="Ví chính">{formatCoins(p.main)}</div>
                <button type="button" className="btn sm primary" onClick={() => setTarget(p)}>Cộng / trừ</button>
              </div>
            ))}
            {search.trim().length >= 2 && !searching && hits.length === 0 ? <div className="muted-sm">Không có người chơi nào khớp.</div> : null}
          </div>
        </div>
      </div>

      <div className="card card-pad reveal d2">
        <div className="card-head">
          <Icon name="wallet" />
          <h3>Lịch sử cộng / trừ xu</h3>
          <span className="sub">Mới nhất trước</span>
        </div>
        <AdjustmentTable refreshKey={refresh} onExpired={onExpired} />
      </div>

      {target ? (
        <AdjustDialog
          player={target}
          onClose={() => setTarget(null)}
          onAnswered={() => setRefresh((x) => x + 1)}
          onExpired={onExpired}
        />
      ) : null}
    </>
  )
}
