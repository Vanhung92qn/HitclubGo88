import type { ReactNode } from 'react'
import { RequestsPage } from './MoneyRequests'

// "Nạp tiền" (docs/THIET-KE-NAP-RUT.md §8): a page of its own for the players' deposit requests — queue and history.
export default function Deposits({ onExpired }: { onExpired: () => void }): ReactNode {
  return <RequestsPage direction={1} onExpired={onExpired} />
}
