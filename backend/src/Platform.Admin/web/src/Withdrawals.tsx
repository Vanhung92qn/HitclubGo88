import type { ReactNode } from 'react'
import { RequestsPage } from './MoneyRequests'

// "Rút tiền" (docs/THIET-KE-NAP-RUT.md §8): a page of its own for the players' withdrawal requests — queue and history.
export default function Withdrawals({ onExpired }: { onExpired: () => void }): ReactNode {
  return <RequestsPage direction={-1} onExpired={onExpired} />
}
