import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminPlayer } from './api'
import { AdjustDialog, AdjustmentTable, formatCoins } from './MoneyAdjust'
import { RequestQueue, RequestSettingsCard } from './MoneyRequests'
import './money.css'

// "Nạp / rút" (docs/THIET-KE-NAP-RUT.md): the players' requests awaiting a decision (§4), the admin adding coins to a person's main
// account or taking them back (§2), the rules of the requests, and the list of every order and request. A bot or a crowd name is never
// offered: the server refuses them too.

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
          <p className="page-sub reveal d1">Duyệt yêu cầu nạp/rút người chơi gửi từ game, hoặc tự cộng/trừ xu ví chính (user, tài khoản thử). Mỗi lệnh đi qua sổ cái, có lý do và nhật ký.</p>
        </div>
      </div>

      <div className="card card-pad reveal d1" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <Icon name="bell" />
          <h3>Yêu cầu chờ duyệt</h3>
          <span className="sub">Cũ nhất trước · tự làm mới 5 giây</span>
        </div>
        <RequestQueue refreshKey={refresh} onDecided={() => setRefresh((x) => x + 1)} onExpired={onExpired} />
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

      <div className="card card-pad reveal d2" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <Icon name="wallet" />
          <h3>Lịch sử nạp / rút</h3>
          <span className="sub">Lệnh của admin và yêu cầu của người chơi · mới nhất trước</span>
        </div>
        <AdjustmentTable refreshKey={refresh} onExpired={onExpired} />
      </div>

      <div className="card card-pad reveal d2">
        <div className="card-head">
          <Icon name="cog" />
          <h3>Cài đặt yêu cầu nạp/rút</h3>
          <span className="sub">Áp cho yêu cầu người chơi gửi từ game</span>
        </div>
        <RequestSettingsCard refreshKey={refresh} onExpired={onExpired} />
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
