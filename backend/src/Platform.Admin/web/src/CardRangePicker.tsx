import { useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import type { CardRange } from './api'
import { CARD_GAMES } from './cardGames'

// Today's business day in Vietnam, "yyyy-MM-dd", for the quick ranges only: the server counts the days itself (BusinessCalendar).
function vietnamDay(offsetDays: number): string {
  const at = new Date(Date.now() + offsetDays * 86_400_000)
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(at)
  const part = (type: string): string => parts.find((p) => p.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}`
}

/** The range and game a page of the section reads: two business days and a game, applied on "Xem" or a quick range. */
export default function CardRangePicker({ value, onChange, children }: { value: CardRange; onChange: (range: CardRange) => void; children?: ReactNode }): ReactNode {
  const [from, setFrom] = useState(value.from ?? '')
  const [to, setTo] = useState(value.to ?? '')
  const [game, setGame] = useState(value.game ?? 0)

  function apply(e: FormEvent): void {
    e.preventDefault()
    onChange({ from: from || undefined, to: to || undefined, game: game || undefined })
  }

  function quick(days: number): void {
    const range = { from: vietnamDay(1 - days), to: vietnamDay(0) }
    setFrom(range.from)
    setTo(range.to)
    onChange({ ...range, game: game || undefined })
  }

  return (
    <form className="card card-pad reveal d1" style={{ marginBottom: '1rem', display: 'flex', gap: '.75rem', flexWrap: 'wrap', alignItems: 'center' }} onSubmit={apply}>
      <label className="row-confirm">
        Từ
        <input className="input" type="date" min={vietnamDay(-30)} value={from} onChange={(e) => setFrom(e.target.value)} />
      </label>
      <label className="row-confirm">
        Đến
        <input className="input" type="date" min={vietnamDay(-30)} value={to} onChange={(e) => setTo(e.target.value)} />
      </label>
      <label className="row-confirm">
        Game
        <select className="input" value={game} onChange={(e) => setGame(Number(e.target.value))}>
          <option value={0}>Mọi game</option>
          {Object.entries(CARD_GAMES).map(([id, name]) => <option key={id} value={id}>{name}</option>)}
        </select>
      </label>
      {children}
      <button type="submit" className="btn sm primary">Xem</button>
      <span className="theme-toggle" role="group" aria-label="Khoảng nhanh" style={{ position: 'static' }}>
        <button type="button" className="btn sm" onClick={() => quick(1)}>Hôm nay</button>
        <button type="button" className="btn sm" onClick={() => quick(7)}>7 ngày</button>
        <button type="button" className="btn sm" onClick={() => quick(30)}>30 ngày</button>
      </span>
    </form>
  )
}
