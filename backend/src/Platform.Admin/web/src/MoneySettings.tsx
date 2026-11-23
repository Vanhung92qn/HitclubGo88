import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { MoneyRequestSettings } from './api'
import { RulesCard } from './MoneyRequests'
import { BankManager } from './BankManager'
import './money.css'

// "Cài đặt nạp / rút" (docs/THIET-KE-NAP-RUT.md §8): a page of its own — the rules a request is admitted under, and the banks the deposit
// screen shows (the owner, 2026-11-23: a clear settings page apart from the deposit and withdrawal pages).
export default function MoneySettings({ onExpired }: { onExpired: () => void }): ReactNode {
  const [settings, setSettings] = useState<MoneyRequestSettings | null>(null)
  const [error, setError] = useState('')

  const load = (): void => {
    api.getMoneyRequestSettings().then((result) => {
      if (result.ok) { setSettings(result.value); setError('') }
      else if (result.status === 401) onExpired()
      else setError('Không tải được cài đặt.')
    })
  }

  useEffect(load, [onExpired])

  return (
    <>
      <div className="page-head mn-head-gold">
        <div>
          <h1 className="page-title reveal">Cài đặt nạp / rút</h1>
        </div>
      </div>

      {error ? <div className="mn-error" role="alert">{error}</div> : null}
      {settings === null ? <div className="muted-sm">Đang tải…</div> : (
        <>
          <div className="card card-pad reveal d1 mn-card-gold" style={{ marginBottom: '1rem' }}>
            <div className="card-head">
              <Icon name="cog" />
              <h3>Quy định nạp / rút</h3>
            </div>
            <RulesCard settings={settings} onSaved={load} onExpired={onExpired} />
          </div>

          <div className="card card-pad reveal d2">
            <div className="card-head">
              <Icon name="wallet" />
              <h3>Ngân hàng</h3>
              <span className="sub">{settings.banks.filter((b) => b.depositOpen).length} nhận nạp · {settings.banks.filter((b) => b.withdrawOpen).length} nhận rút</span>
            </div>
            <BankManager banks={settings.banks} onSaved={load} onExpired={onExpired} />
          </div>
        </>
      )}
    </>
  )
}
