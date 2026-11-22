import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import { AdjustmentTable, formatCoins } from './MoneyAdjust'
import { RequestQueue, RequestSettingsCard } from './MoneyRequests'
import './money.css'

// "Nạp / rút" (docs/THIET-KE-NAP-RUT.md §4): ONLY the players' requests, sent from the client's own Nạp / Rút screens — deposits and
// withdrawals apart, each with its queue and its history — and the rules they are admitted under. The admin's own additions and
// takings are another page ("Cộng / trừ xu", Coins.tsx).

type Tab = 'deposit' | 'withdraw'

const TABS: ReadonlyArray<{ tab: Tab; direction: 1 | -1; label: string; cls: string }> = [
  { tab: 'deposit', direction: 1, label: 'Nạp', cls: 'add' },
  { tab: 'withdraw', direction: -1, label: 'Rút', cls: 'take' },
]

export default function Cashflow({ onExpired }: { onExpired: () => void }): ReactNode {
  const [tab, setTab] = useState<Tab>('deposit')
  const [refresh, setRefresh] = useState(0)
  const [counts, setCounts] = useState<{ deposit: number; withdraw: number; held: number } | null>(null)

  // How many await in each direction, and the coins the withdrawals hold: on the tabs, asked with the queue's own rhythm.
  useEffect(() => {
    let live = true
    const ask = (): void => {
      api.getMoneyRequestSettings().then((result) => {
        if (!live) return
        if (result.ok) {
          setCounts({ deposit: result.value.awaitingDeposits, withdraw: result.value.awaitingWithdrawals, held: result.value.held })
        } else if (result.status === 401) {
          onExpired()
        }
      }).catch(() => undefined)
    }
    ask()
    const timer = setInterval(ask, 5_000)
    return () => {
      live = false
      clearInterval(timer)
    }
  }, [refresh, onExpired])

  const current = TABS.find((t) => t.tab === tab) ?? TABS[0]
  const word = current.label.toLowerCase()

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Nạp / rút</h1>
          <p className="page-sub reveal d1">
            Yêu cầu người chơi gửi từ màn Nạp / Rút trong game. Duyệt đúng số hoặc từ chối kèm lý do. Xu của yêu cầu rút đã được giữ từ lúc gửi:
            duyệt thì xu ra khỏi lưu thông, từ chối thì xu về lại ví.
          </p>
        </div>
      </div>

      <div className="mn-tabs reveal d1" role="tablist" aria-label="Nạp hoặc rút">
        {TABS.map((t) => {
          const waiting = counts ? counts[t.tab] : 0
          return (
            <button
              key={t.tab}
              type="button"
              role="tab"
              aria-selected={tab === t.tab}
              className={`${t.cls}${tab === t.tab ? ' on' : ''}`}
              onClick={() => setTab(t.tab)}
            >
              <span>{t.label}</span>
              {waiting > 0 ? <span className="mn-tab-count" title={`Yêu cầu ${t.label.toLowerCase()} chờ duyệt`}>{waiting}</span> : null}
            </button>
          )
        })}
        {counts && counts.held > 0 ? <span className="mn-tabs-held muted-sm">Đang giữ cho yêu cầu rút: <b>{formatCoins(counts.held)}</b> xu</span> : null}
      </div>

      <div className="card card-pad reveal d1" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <Icon name="bell" />
          <h3>Yêu cầu {word} chờ duyệt</h3>
          <span className="sub">Cũ nhất trước · tự làm mới 5 giây</span>
        </div>
        <RequestQueue key={tab} direction={current.direction} refreshKey={refresh} onDecided={() => setRefresh((x) => x + 1)} onExpired={onExpired} />
      </div>

      <div className="card card-pad reveal d2" style={{ marginBottom: '1rem' }}>
        <div className="card-head">
          <Icon name="wallet" />
          <h3>Lịch sử {word}</h3>
          <span className="sub">Mọi yêu cầu {word} của người chơi · mới nhất trước</span>
        </div>
        <AdjustmentTable key={tab} source={2} direction={current.direction} refreshKey={refresh} onExpired={onExpired} />
      </div>

      <div className="card card-pad reveal d2">
        <div className="card-head">
          <Icon name="cog" />
          <h3>Cài đặt nạp / rút</h3>
          <span className="sub">Áp cho yêu cầu người chơi gửi từ game</span>
        </div>
        <RequestSettingsCard refreshKey={refresh} onExpired={onExpired} />
      </div>
    </>
  )
}
