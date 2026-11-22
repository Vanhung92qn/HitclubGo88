import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminPlayer } from './api'
import { AdjustDialog, AdjustmentTable, formatMoney } from './MoneyAdjust'
import './money.css'

// "Cộng / trừ xu" (docs/THIET-KE-NAP-RUT.md §3): the admin adding coins to a person's main account or taking them back, one step, with
// a reason, and the list of those orders — apart from the players' own requests ("Nạp / rút", Cashflow.tsx). Two tabs, Cộng and Trừ
// (the owner, 2026-11-23): each opens the dialog on its side and lists its own orders. A bot or a crowd name is never offered; the server
// refuses them too. Adding coins mails the player "bạn đã được cộng tiền" (the worker); taking coins mails nothing.

type Tab = 'add' | 'take'

const TABS: ReadonlyArray<{ tab: Tab; direction: 1 | -1; label: string; cls: string }> = [
  { tab: 'add', direction: 1, label: 'Cộng', cls: 'add' },
  { tab: 'take', direction: -1, label: 'Trừ', cls: 'take' },
]

export default function Coins({ onExpired }: { onExpired: () => void }): ReactNode {
  const [search, setSearch] = useState('')
  const [hits, setHits] = useState<AdminPlayer[]>([])
  const [searching, setSearching] = useState(false)
  const [target, setTarget] = useState<AdminPlayer | null>(null)
  const [refresh, setRefresh] = useState(0)
  const [tab, setTab] = useState<Tab>('add')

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

  const current = TABS.find((x) => x.tab === tab) ?? TABS[0]
  const word = current.label.toLowerCase()

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Cộng / trừ tiền</h1>
          <p className="page-sub reveal d1">
            Admin tự cộng hoặc trừ tiền trong tài khoản của người chơi (user, tài khoản thử — không bot). Một bước, bắt buộc lý do, có nhật ký; tiền
            đi qua sổ cái trong một hai giây. Cộng tiền thì người chơi nhận được thư báo. Yêu cầu người chơi tự gửi nằm ở mục Nạp / Rút.
          </p>
        </div>
      </div>

      <div className="mn-tabs reveal d1" role="tablist" aria-label="Cộng hoặc trừ">
        {TABS.map((x) => (
          <button
            key={x.tab}
            type="button"
            role="tab"
            aria-selected={tab === x.tab}
            className={`${x.cls}${tab === x.tab ? ' on' : ''}`}
            onClick={() => setTab(x.tab)}
          >
            <span>{x.label} tiền</span>
          </button>
        ))}
      </div>

      <div className="card card-pad reveal d1" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <Icon name="coins" />
          <h3>Chọn người chơi để {word} tiền</h3>
          <span className="sub">Tìm theo tên đăng nhập hoặc tên hiển thị</span>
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
                <div className="bal" title="Số dư">{formatMoney(p.main)}</div>
                <button type="button" className={`btn sm ${current.cls === 'add' ? 'primary' : 'danger'}`} onClick={() => setTarget(p)}>{current.label}</button>
              </div>
            ))}
            {search.trim().length >= 2 && !searching && hits.length === 0 ? <div className="muted-sm">Không có người chơi nào khớp.</div> : null}
          </div>
        </div>
      </div>

      <div className="card card-pad reveal d2">
        <div className="card-head">
          <Icon name="wallet" />
          <h3>Lịch sử {word} tiền</h3>
          <span className="sub">Lệnh admin tự {word} tiền · mới nhất trước</span>
        </div>
        <AdjustmentTable key={tab} source={1} direction={current.direction} refreshKey={refresh} onExpired={onExpired} />
      </div>

      {target ? (
        <AdjustDialog
          player={target}
          initialMode={tab}
          onClose={() => setTarget(null)}
          onAnswered={() => setRefresh((x) => x + 1)}
          onExpired={onExpired}
        />
      ) : null}
    </>
  )
}
